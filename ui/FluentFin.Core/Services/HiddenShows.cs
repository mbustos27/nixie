using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 (b)): a show hidden from Home's Continue watching and Next up (Silo's home dismissal, from
/// "Hide show from Continue watching and Next up"), as this PC keeps it: the show (<paramref name="Series"/>), the server and the profile's
/// user it was hidden as, when, and what the dismissal named (the card's episode and its row), so the same <c>DELETE</c> as its Undo's shows
/// it again.
/// </summary>
public sealed record HiddenShow(Guid Series, string Server, Guid User, DateTimeOffset At, Guid Episode, HomeSurface Surface, string Show);

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 (b)): each profile's hidden shows, kept on this PC. Silo has no read of a profile's dismissals
/// (its OpenAPI has none), so once the notice's Undo was gone nothing could show a hidden show again until an episode of it was played. A
/// hide Silo took is noted here (<see cref="Hid"/>), an Undo forgets it, and a hidden show's page offers "Show in Continue watching and
/// Next up again" (<see cref="ShowAgainAsync"/>: the dismissal's <c>DELETE</c>, then the note forgotten). Silo only: only a Silo sign-in has
/// dismissals (<see cref="HomeDismissals.Of"/>). One file a profile (<see cref="HomeCache.FileKey"/>: nothing readable in its name), gone
/// with the profile's sign-out as its saved Home is.
/// </summary>
public sealed class HiddenShows
{
	/// <summary>The app's (the title menu asks it; null in tests that give none).</summary>
	public static HiddenShows? App { get; set; }

	/// <summary>The series page's entry (and a show's card's): what it does, in its words.</summary>
	public const string ShowAgainText = "Show in Continue watching and Next up again";

	private static readonly JsonSerializerOptions s_json = new() { WriteIndented = false };

	private readonly string _folder;
	private readonly IJellyfinClient? _client;
	private readonly HomeCache? _homeCache;
	private readonly TimeProvider _time;
	private readonly ILogger? _logger;
	private readonly object _lock = new();
	private readonly Dictionary<string, List<HiddenShow>> _profiles = new(StringComparer.Ordinal);

	public HiddenShows(KnownFolders folders, IJellyfinClient client, HomeCache homeCache, ILogger<HiddenShows> logger)
		: this(FolderIn(folders.ApplicationData), client, homeCache, null, logger)
	{
	}

	internal HiddenShows(string folder, IJellyfinClient? client, HomeCache? homeCache, TimeProvider? time = null, ILogger? logger = null)
	{
		_folder = folder;
		_client = client;
		_homeCache = homeCache;
		_time = time ?? TimeProvider.System;
		_logger = logger;
		if (homeCache is not null)
		{
			homeCache.Forgetting += (url, user) => ForgetProfile(url, user); // a sign-out: the profile's notes go, as its saved Home does
		}
	}

	/// <summary>The folder the notes live in, under the app's data folder.</summary>
	public static string FolderIn(string applicationData) => Path.Combine(applicationData, "HiddenShows");

	/// <summary>Something was noted or forgotten (the menus are made again each time they open; this is for the tests and the logs).</summary>
	public event Action? Changed;

	/// <summary>A hide Silo took: noted (a show hidden again replaces its note).</summary>
	public void Hid(string server, Guid user, Guid series, Guid episode, HomeSurface surface, string show)
	{
		var key = HomeCache.FileKey(server, user);
		lock (_lock)
		{
			var list = Load(key);
			list.RemoveAll(x => x.Series == series);
			list.Add(new HiddenShow(series, server, user, _time.GetUtcNow(), episode, surface, show));
			Save(key, list);
		}

		Changed?.Invoke();
	}

	/// <summary>The show is shown again (an Undo, or <see cref="ShowAgainAsync"/>): its note goes. True when there was one.</summary>
	public bool Forget(string server, Guid user, Guid series)
	{
		var key = HomeCache.FileKey(server, user);
		bool gone;
		lock (_lock)
		{
			var list = Load(key);
			gone = list.RemoveAll(x => x.Series == series) > 0;
			if (gone)
			{
				Save(key, list);
			}
		}

		if (gone)
		{
			Changed?.Invoke();
		}

		return gone;
	}

	/// <summary>
	/// 1.25.3 (Nixie TV's SiloHidden): a show watched again after its hide is hidden no longer (Silo ends the hide then), so its note goes.
	/// <paramref name="watched"/>: when an episode of a show was last finished, null when that isn't known.
	/// </summary>
	public void WatchedAgain(string server, Guid user, Func<Guid, DateTimeOffset?> watched)
	{
		var key = HomeCache.FileKey(server, user);
		lock (_lock)
		{
			var list = Load(key);
			if (list.RemoveAll(x => watched(x.Series) > x.At) == 0)
			{
				return;
			}

			Save(key, list);
		}

		Changed?.Invoke();
	}

	/// <summary>The note of <paramref name="series"/> for that profile, or null.</summary>
	public HiddenShow? Of(string server, Guid user, Guid series)
	{
		lock (_lock)
		{
			return Load(HomeCache.FileKey(server, user)).FirstOrDefault(x => x.Series == series);
		}
	}

	/// <summary>That profile's hidden shows, oldest first.</summary>
	public IReadOnlyList<HiddenShow> All(string server, Guid user)
	{
		lock (_lock)
		{
			return [.. Load(HomeCache.FileKey(server, user)).OrderBy(x => x.At)];
		}
	}

	/// <summary>
	/// Whether a show's menu offers <see cref="ShowAgainText"/>: a show this profile hid on this PC, while signed in to a server that keeps
	/// Home's hides (Silo; a Jellyfin server never has one).
	/// </summary>
	public bool Offers(BaseItemDto? dto) =>
		dto is { Type: BaseItemDto_Type.Series, Id: { } id } && _client is { } client && HomeDismissals.Of(client) is not null
			&& Of(client.BaseUrl ?? "", client.UserId, id) is not null;

	/// <summary>
	/// The show back in Continue watching and Next up: Silo's dismissal undone (the hide's own <c>DELETE</c>, as its Undo sends), then its note
	/// forgotten, and the window's notice says so; Home asks the server again on its next visit. What Silo didn't take keeps the note and says
	/// why in the window's notice, in Home's words for a hide (<see cref="HomeViewModel.NotDone"/>). True when Silo took it.
	/// </summary>
	public async Task<bool> ShowAgainAsync(BaseItemDto? series)
	{
		if (series?.Id is not { } id || _client is not { } client || Of(client.BaseUrl ?? "", client.UserId, id) is not { } hidden)
		{
			return false;
		}

		var what = $"Couldn't show {hidden.Show} in Continue watching and Next up again";
		var trace = AnswerTrace.Begin();
		bool ok;
		if (HomeDismissals.Of(client) is not { } dismissals)
		{
			trace.Withhold(AnswerWithheld.SignedOut); // the Silo sign-in ended since the menu opened
			ok = false;
		}
		else
		{
			try
			{
				ok = await dismissals.UndismissAsync(new BaseItemDto { Id = hidden.Episode, Type = BaseItemDto_Type.Episode, SeriesId = id }, hidden.Surface);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				ok = false; // the client logs its own failures
			}
		}

		if (!ok)
		{
			// Show again is Silo's only (HomeDismissals): Silo's words; a sign-in that ended is the Withheld arm's
			ItemUserData.SayRefused(LoadMessages.ActionFailed(what, HomeViewModel.NotDone(what, trace, silo: true)));
			return false;
		}

		Forget(hidden.Server, hidden.User, id);
		_homeCache?.MarkStale(); // Home asks again: the show's cards come back where Silo puts them
		ItemUserData.Say(ShownAgainText(hidden.Show));
		_logger?.LogInformation("A hidden show was shown in Continue watching and Next up again");
		return true;
	}

	/// <summary>What the window's notice says once Silo took it.</summary>
	public static string ShownAgainText(string show) =>
		$"{(show == "the show" ? "The show" : show)} is no longer hidden from Continue watching and Next up.";

	// ---- the files ----

	// under _lock
	private List<HiddenShow> Load(string key)
	{
		if (_profiles.TryGetValue(key, out var list))
		{
			return list;
		}

		list = [];
		var path = PathOf(key);
		try
		{
			if (File.Exists(path))
			{
				list = JsonSerializer.Deserialize<List<HiddenShow>>(File.ReadAllText(path), s_json) ?? [];
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
		{
			_logger?.LogWarning("The hidden shows' note couldn't be read ({Error}): none are offered again for this profile", ex.GetType().Name);
			list = [];
		}

		_profiles[key] = list;
		return list;
	}

	// under _lock; written whole (a temporary file moved over it), so a crash leaves the old note or the new one
	private void Save(string key, List<HiddenShow> list)
	{
		var path = PathOf(key);
		var temp = path + ".tmp";
		try
		{
			Directory.CreateDirectory(_folder);
			if (list.Count == 0)
			{
				File.Delete(path);
				return;
			}

			File.WriteAllText(temp, JsonSerializer.Serialize(list, s_json));
			File.Move(temp, path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger?.LogWarning("The hidden shows' note couldn't be saved ({Error})", ex.GetType().Name);
		}
	}

	private void ForgetProfile(string server, Guid user)
	{
		var key = HomeCache.FileKey(server, user);
		lock (_lock)
		{
			_profiles.Remove(key);
			try
			{
				File.Delete(PathOf(key));
			}
			catch (DirectoryNotFoundException)
			{
				// 1.12.1: no notes' folder (this PC never hid a show) is no note: already removed, nothing to warn of
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				_logger?.LogWarning("The hidden shows' note couldn't be removed ({Error})", ex.GetType().Name);
			}
		}

		Changed?.Invoke();
	}

	private string PathOf(string key) => Path.Combine(_folder, key + ".json");
}
