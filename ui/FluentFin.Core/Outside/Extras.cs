using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Outside;

/// <summary>Nixie 1.19 (social, extras): the three opt-in sites. Each is off until its switch is on; nothing is contacted while it is off.</summary>
public enum ExtraSource { TvMaze, AniList, MdbList }

/// <summary>One title of an extra list, by the ids the site gives (matched to the library on this PC), with a short line for the card.</summary>
public sealed record ExtraTitle(string Title, OutsideRef Ref, string? Detail = null);

/// <summary>One site's list as read: its name on screen, when, and its titles in its order.</summary>
public sealed record ExtraList(ExtraSource Source, string Name, DateTimeOffset ReadAt, IReadOnlyList<ExtraTitle> Titles);

/// <summary>What the settings page says for each site, in plain words: what it contacts, from this PC, and what is sent.</summary>
public static class ExtraText
{
	public static string Header(ExtraSource s) => s switch
	{
		ExtraSource.TvMaze => "Airing this week (TVmaze)",
		ExtraSource.AniList => "Trending anime (AniList)",
		_ => "Your MDBList list",
	};

	public static string Line(ExtraSource s) => s switch
	{
		ExtraSource.TvMaze => "Contacts api.tvmaze.com from this PC, once a day, for what airs this week. Nothing about you or the server is sent. Off by default.",
		ExtraSource.AniList => "Contacts graphql.anilist.co and raw.githubusercontent.com from this PC, once a day, for trending anime. Nothing about you or the server is sent. Off by default.",
		_ => "Contacts api.mdblist.com from this PC, once a day, for the list you choose, with your own MDBList key. Nothing about the server is sent. Off by default.",
	};

	public const string MdbListNeedsKey = "Add your MDBList key and list in Settings.";

	/// <summary>1.21: the same on the card itself, where the key and the list are.</summary>
	public const string MdbListNeedsKeyHere = "Add your list and your key here first.";

	public const string MdbListForm = "Enter the list as user/list-name.";

	/// <summary>"user/list-name" of what was entered, a pasted https://mdblist.com/lists/user/list-name too, or a list's number, which was always taken; null when it is none of them.</summary>
	public static string? MdbListOf(string entered)
	{
		var m = System.Text.RegularExpressions.Regex.Match(entered.Trim(), @"^(?:(?:https?://)?(?:www\.)?mdblist\.com/lists/)?([A-Za-z0-9_-]+/[A-Za-z0-9_-]+|[0-9]+)/?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
		return m.Success ? m.Groups[1].Value : null;
	}
}

/// <summary>The sites' answers, read into <see cref="ExtraTitle"/>s. Pure functions over the text; never throw on a bad answer.</summary>
public static class ExtraParsers
{
	public const int MaxTitles = 30;

	/// <summary>TVmaze's <c>/schedule/full</c>: the next episode of each show airing from <paramref name="now"/> for <paramref name="days"/> days, soonest first.</summary>
	public static IReadOnlyList<ExtraTitle> TvMaze(string? json, DateTimeOffset now, int days = 7)
	{
		var result = new Dictionary<string, (DateTimeOffset At, ExtraTitle Title)>(StringComparer.Ordinal);
		try
		{
			using var doc = JsonDocument.Parse(json ?? "");
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return [];
			}

			foreach (var e in doc.RootElement.EnumerateArray())
			{
				if (!e.TryGetProperty("airstamp", out var stamp) || stamp.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(stamp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
					|| at < now || at > now.AddDays(days) || !e.TryGetProperty("_embedded", out var emb) || !emb.TryGetProperty("show", out var show))
				{
					continue;
				}

				var name = Str(show, "name");
				var ext = show.TryGetProperty("externals", out var x) && x.ValueKind == JsonValueKind.Object ? x : default;
				var imdb = ext.ValueKind == JsonValueKind.Object ? Str(ext, "imdb") : null;
				var tvdb = ext.ValueKind == JsonValueKind.Object ? Num(ext, "thetvdb") : null;
				if (string.IsNullOrEmpty(name) || (imdb is null && tvdb is null) || (result.TryGetValue(imdb ?? tvdb!, out var sooner) && sooner.At <= at))
				{
					continue;
				}

				var code = e.TryGetProperty("season", out var s) && s.TryGetInt32(out var season) && season is >= 0 and <= 999 && e.TryGetProperty("number", out var n) && n.TryGetInt32(out var number) && number is >= 0 and <= 9999
					? $"S{season} E{number} · " : "";
				result[imdb ?? tvdb!] = (at, new ExtraTitle(name, new OutsideRef(Imdb: imdb, Tvdb: tvdb, Kind: IndexKind.Series), $"{code}{at.ToLocalTime():ddd h:mm tt}"));
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
		{
			return [];
		}

		// 1.20.1: every show, not the first 30: this is the whole world's week, and the library's own shows are picked out of it after
		return [.. result.Values.OrderBy(r => r.At).Select(r => r.Title)];
	}

	/// <summary>The one GraphQL question: trending anime, nothing about the user.</summary>
	public static string AniListQuery() => JsonSerializer.Serialize(new { query = "query { Page(page: 1, perPage: 30) { media(type: ANIME, sort: TRENDING_DESC) { id title { romaji english } } } }" });

	/// <summary>AniList's answer: (AniList id, title) in trending order.</summary>
	public static IReadOnlyList<(string Id, string Title)> AniList(string? json)
	{
		var list = new List<(string, string)>();
		try
		{
			using var doc = JsonDocument.Parse(json ?? "");
			if (doc.RootElement.TryGetProperty("data", out var d) && d.TryGetProperty("Page", out var p) && p.TryGetProperty("media", out var media) && media.ValueKind == JsonValueKind.Array)
			{
				foreach (var m in media.EnumerateArray())
				{
					var title = m.TryGetProperty("title", out var t) ? Str(t, "english") ?? Str(t, "romaji") : null;
					if (Num(m, "id") is { } id && !string.IsNullOrEmpty(title))
					{
						list.Add((id, title));
					}
				}
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
		{
			return [];
		}

		return list;
	}

	/// <summary>Kometa's <c>anime_ids.json</c> (MIT), matched on this PC: AniList id to TheTVDB, IMDb and TMDb ids. Titles it has no ids for are left out.</summary>
	public static IReadOnlyList<ExtraTitle> AnimeWithIds(IReadOnlyList<(string Id, string Title)> trending, string? idMapJson)
	{
		var result = new List<ExtraTitle>();
		try
		{
			using var doc = JsonDocument.Parse(idMapJson ?? "");
			foreach (var (id, title) in trending)
			{
				if (!doc.RootElement.TryGetProperty(id, out var m) || m.ValueKind != JsonValueKind.Object)
				{
					continue;
				}

				var tvdb = Num(m, "tvdb_id");
				var imdb = Str(m, "imdb_id");
				var show = Num(m, "tmdb_show_id");
				var movie = Num(m, "tmdb_movie_id");
				var tmdb = show ?? movie;
				if (tvdb is null && imdb is null && tmdb is null)
				{
					continue;
				}

				result.Add(new ExtraTitle(title, new OutsideRef(Tmdb: tmdb, Imdb: imdb, Tvdb: show is not null || movie is null ? tvdb : null, Kind: show is not null ? IndexKind.Series : movie is not null ? IndexKind.Movie : null)));
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
		{
			return [];
		}

		return [.. result.Take(MaxTitles)];
	}

	/// <summary>MDBList's list items: <c>movies</c> and <c>shows</c> arrays, read by the ids each item has.</summary>
	public static IReadOnlyList<ExtraTitle> MdbList(string? json)
	{
		var result = new List<ExtraTitle>();
		try
		{
			using var doc = JsonDocument.Parse(json ?? "");
			foreach (var (group, kind) in new[] { ("movies", IndexKind.Movie), ("shows", IndexKind.Series) })
			{
				if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(group, out var items) || items.ValueKind != JsonValueKind.Array)
				{
					continue;
				}

				foreach (var i in items.EnumerateArray())
				{
					var title = Str(i, "title");
					var imdb = Str(i, "imdb_id");
					var tvdb = kind == IndexKind.Series ? Num(i, "tvdb_id") : null;
					var tmdb = Num(i, "tmdb_id") ?? Num(i, "id");
					if (string.IsNullOrEmpty(title) || (imdb is null && tvdb is null && tmdb is null))
					{
						continue;
					}

					result.Add(new ExtraTitle(title, new OutsideRef(Tmdb: tmdb, Imdb: imdb, Tvdb: tvdb, Kind: kind), Str(i, "release_year") ?? Num(i, "release_year")));
				}
			}
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
		{
			return [];
		}

		return [.. result.Take(MaxTitles * 4)];
	}

	private static string? Str(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 300 } s ? s : null;

	private static string? Num(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
			? v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0 ? n.ToString(CultureInfo.InvariantCulture)
			: v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var m) && m > 0 ? m.ToString(CultureInfo.InvariantCulture) : null
			: null;
}

/// <summary>The MDBList key goes in the address (<c>apikey=</c>, its own rule): so any text that might hold an address is cleaned before it is logged or shown.</summary>
public static partial class ExtraRedaction
{
	[GeneratedRegex(@"(?i)(apikey|api_key)=[^&\s""']*")]
	private static partial Regex KeyInAddress();

	public static string Redact(string? text) => KeyInAddress().Replace(text ?? "", "$1=***");
}

/// <summary>
/// Reads the three sites, from this PC, once a day each (kept in memory; a failed read keeps what was read before), and only while each is
/// on: the switch is checked before the request and again when the answer comes, so a switch turned off stops the work (nothing is kept).
/// Every refusal is Nixie's own words (<see cref="Problem"/>), never the site's page.
/// </summary>
public sealed class ExtraSources(Func<HttpClient> http, Func<ExtraSource, bool> isOn, Func<string?> mdbKey, Func<string?> mdbList, string version, TimeProvider? clock = null)
{
	public const string TvMazeUrl = "https://api.tvmaze.com/schedule/full";
	public const string AniListUrl = "https://graphql.anilist.co";
	public const string AnimeIdsUrl = "https://raw.githubusercontent.com/Kometa-Team/Anime-IDs/master/anime_ids.json";
	public const string MdbListBase = "https://api.mdblist.com/lists";
	/// <summary>The most of an answer that is read (a test lowers it).</summary>
	internal static long MaxBytes { get; set; } = 64L * 1024 * 1024;

	private readonly TimeProvider _clock = clock ?? TimeProvider.System;
	private readonly ConcurrentDictionary<ExtraSource, ExtraList> _kept = [];
	private readonly ConcurrentDictionary<ExtraSource, DateTimeOffset> _failedAt = [];
	private readonly Dictionary<ExtraSource, Task<ExtraList?>> _reading = []; // under its own lock
	private (string? Key, string? List) _mdbAsked;

	/// <summary>The words for each site that could not be read at the last try (null: none).</summary>
	public ConcurrentDictionary<ExtraSource, string> Problem { get; } = [];

	public static readonly TimeSpan Fresh = TimeSpan.FromHours(24);
	public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromHours(1);

	/// <summary>What was read last (kept in memory), whatever the switch says now: nothing is shown for an off site (the caller asks <c>isOn</c>).</summary>
	public ExtraList? Kept(ExtraSource s) => isOn(s) ? _kept.GetValueOrDefault(s) : null;

	/// <summary>Reads <paramref name="s"/> when it is on and its copy is a day old. Null: off, fresh, not set up, or the read failed (<see cref="Problem"/> says why).</summary>
	public async Task<ExtraList?> LoadAsync(ExtraSource s, CancellationToken cancel = default)
	{
		Task<ExtraList?> read;
		lock (_reading)
		{
			if (!isOn(s))
			{
				Forget(s);
				return null;
			}

			if (s == ExtraSource.MdbList && _mdbAsked != (mdbKey(), mdbList()))
			{
				_mdbAsked = (mdbKey(), mdbList());
				Forget(s); // 1.20.1: another list or key: the old one's copy (a day) and refusal (an hour) are not its own
			}

			var now = _clock.GetUtcNow();
			if (_kept.TryGetValue(s, out var have) && now - have.ReadAt < Fresh)
			{
				return have;
			}

			if (_failedAt.TryGetValue(s, out var failed) && now - failed < RetryAfterFailure)
			{
				return _kept.GetValueOrDefault(s);
			}

			// 1.20.1: one read of a site at a time, whoever asks (Home asks at each of its fills), and off the caller's thread: TVmaze's week is megabytes to parse
			if (!_reading.TryGetValue(s, out read!) || read.IsCompleted)
			{
				_reading[s] = read = Task.Run(() => ReadAsync(s, now), CancellationToken.None);
			}
		}

		try
		{
			return await read.WaitAsync(cancel).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancel.IsCancellationRequested)
		{
			return null;
		}
	}

	private void Forget(ExtraSource s)
	{
		_kept.TryRemove(s, out _);
		_failedAt.TryRemove(s, out _);
		Problem.TryRemove(s, out _);
		_reading.Remove(s);
	}

	private async Task<ExtraList?> ReadAsync(ExtraSource s, DateTimeOffset now)
	{
		var cancel = CancellationToken.None; // the sites' own time limit ends it (GetAsync); one caller leaving does not end another's read
		var asked = _mdbAsked;
		try
		{
			var list = s switch
			{
				ExtraSource.TvMaze => new ExtraList(s, ExtraText.Header(s), now, ExtraParsers.TvMaze(await GetAsync(TvMazeUrl, null, s, cancel), now)),
				ExtraSource.AniList => await ReadAniList(now, cancel),
				_ => await ReadMdbList(now, cancel),
			};
			if (!isOn(s) || (s == ExtraSource.MdbList && asked != _mdbAsked))
			{
				return null; // turned off (or another list chosen) while the site was being asked: nothing is kept
			}

			_kept[s] = list;
			_failedAt.TryRemove(s, out _);
			Problem.TryRemove(s, out _);
			return list;
		}
		catch (Exception) when (!isOn(s) || (s == ExtraSource.MdbList && asked != _mdbAsked))
		{
			return null; // 1.21: turned off (or another list chosen) meanwhile: its refusal isn't kept either, so turning it on again asks again
		}
		catch (ExtraRefused ex)
		{
			_failedAt[s] = now;
			Problem[s] = ex.Message;
			return _kept.GetValueOrDefault(s);
		}
		catch (Exception)
		{
			// HttpRequestException, a timeout, a cut stream, an answer that parses to nothing we expected: the site "didn't answer"
			_failedAt[s] = now;
			Problem[s] = $"{Name(s)} didn't answer. Nixie keeps what it had and tries again later.";
			return _kept.GetValueOrDefault(s);
		}
	}

	private async Task<ExtraList> ReadAniList(DateTimeOffset now, CancellationToken cancel)
	{
		var trending = ExtraParsers.AniList(await GetAsync(AniListUrl, ExtraParsers.AniListQuery(), ExtraSource.AniList, cancel));
		var ids = await GetAsync(AnimeIdsUrl, null, ExtraSource.AniList, cancel);
		return new ExtraList(ExtraSource.AniList, ExtraText.Header(ExtraSource.AniList), now, ExtraParsers.AnimeWithIds(trending, ids));
	}

	private async Task<ExtraList> ReadMdbList(DateTimeOffset now, CancellationToken cancel)
	{
		if (mdbKey() is not { Length: > 0 } key || mdbList() is not { Length: > 0 } entered)
		{
			throw new ExtraRefused(ExtraText.MdbListNeedsKey);
		}

		if (ExtraText.MdbListOf(entered) is not { } list)
		{
			throw new ExtraRefused(ExtraText.MdbListForm);
		}

		var text = await GetAsync($"{MdbListBase}/{list}/items?limit=100&apikey={Uri.EscapeDataString(key)}", null, ExtraSource.MdbList, cancel);
		return new ExtraList(ExtraSource.MdbList, ExtraText.Header(ExtraSource.MdbList), now, ExtraParsers.MdbList(text));
	}

	private static string Name(ExtraSource s) => s switch { ExtraSource.TvMaze => "TVmaze", ExtraSource.AniList => "AniList", _ => "MDBList" };

	private async Task<string> GetAsync(string url, string? postBody, ExtraSource s, CancellationToken cancel)
	{
		using var request = new HttpRequestMessage(postBody is null ? HttpMethod.Get : HttpMethod.Post, url);
		request.Headers.UserAgent.ParseAdd(OutsideSources.UserAgent(version));
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
		if (postBody is not null)
		{
			request.Content = new StringContent(postBody, Encoding.UTF8, "application/json");
		}

		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		timeout.CancelAfter(TimeSpan.FromSeconds(60));
		using var response = await http().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			throw new ExtraRefused(response.StatusCode switch
			{
				HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden when s == ExtraSource.MdbList => "MDBList refused the key. Check the key in Settings.",
				HttpStatusCode.NotFound when s == ExtraSource.MdbList => "MDBList has no list with that name. Check the list in Settings.",
				HttpStatusCode.TooManyRequests => $"{Name(s)} says to wait. Nixie tries again later.",
				_ => $"{Name(s)} didn't give a list ({(int)response.StatusCode}). Nixie keeps what it had and tries again later.",
			});
		}

		if (response.Content.Headers.ContentLength > MaxBytes)
		{
			throw new ExtraRefused($"{Name(s)}'s answer was too big to read.");
		}

		// the cap holds with no Content-Length too (a chunked answer): read at most MaxBytes + 1, and refuse when it goes past
		await using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
		using var memory = new MemoryStream();
		var buffer = new byte[81920];
		int read;
		while ((read = await body.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
		{
			memory.Write(buffer, 0, read);
			if (memory.Length > MaxBytes)
			{
				throw new ExtraRefused($"{Name(s)}'s answer was too big to read.");
			}
		}

		return System.Text.Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
	}

	private sealed class ExtraRefused(string message) : Exception(message);
}
