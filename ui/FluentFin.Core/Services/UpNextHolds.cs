using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.26 (Nixie TV 1.5.6's UpNextHold): the episode Next up has for a show that was started over on Silo. Silo's own row goes by the
/// episode watched last: a season started over stayed on the episode far behind it, and a whole show left the row, while the show's page played
/// the first one. It is over, and goes, once an episode of the show is finished after <paramref name="Since"/> or this one is watched
/// (<see cref="SiloClient"/>, one rule for Home and the show's page).
/// </summary>
/// <param name="Series">Silo's content id, as <paramref name="Episode"/>'s is.</param>
/// <param name="Since">Silo's own date of the title finished last before the reset (Unix ms).</param>
/// <param name="Again">After the Undo of a reset in the middle of a rewatch: the rewatch's episode. The Undo dates every mark anew, so where it
/// was can't be read from Silo any more.</param>
/// <param name="Made">When, by this PC's clock (Unix ms); the reset is sent after it.</param>
public sealed record UpNextHold(string Series, string Episode, long Since, bool Again = false, long Made = 0);

/// <summary>What Next up had for a show before it was started over; no hold: Silo's own.</summary>
public sealed record UpNextBefore(string Series, UpNextHold? Hold);

/// <summary>Each profile's <see cref="UpNextHold"/>s, one file a profile (nothing readable in its name), gone with its sign-out.</summary>
public sealed class UpNextHolds
{
	/// <summary>The app's (null in tests that give none).</summary>
	public static UpNextHolds? App { get; set; }

	/// <summary>The most shows held, the newest first: one started over and never begun would stay for good.</summary>
	internal const int Most = 20;

	private readonly ProfileNotes<UpNextHold> _notes;

	public UpNextHolds(KnownFolders folders, HomeCache homeCache, ILogger<UpNextHolds> logger)
		: this(Path.Combine(folders.ApplicationData, "UpNextHolds"), homeCache, logger)
	{
	}

	internal UpNextHolds(string folder, HomeCache? homeCache = null, ILogger? logger = null)
	{
		_notes = new(folder, Most, x => x is { Series.Length: > 0, Episode.Length: > 0 }, "The note of the shows started over", logger);
		if (homeCache is not null)
		{
			homeCache.Forgetting += (url, user) => _notes.Change(HomeCache.FileKey(url, user), list => list.RemoveAll(_ => true) > 0);
		}
	}

	public IReadOnlyList<UpNextHold> All(string server, Guid user) => _notes.All(HomeCache.FileKey(server, user));

	/// <summary><paramref name="hold"/> for its show, in place of any before; null: none for <paramref name="series"/>.</summary>
	public void Set(string server, Guid user, string series, UpNextHold? hold) => _notes.Change(HomeCache.FileKey(server, user), list =>
	{
		var had = list.RemoveAll(x => x.Series == series) > 0;
		if (hold is null)
		{
			return had;
		}

		list.Insert(0, hold);
		return true;
	});

	/// <summary>This one is over (not one made since for the same show).</summary>
	public void End(string server, Guid user, UpNextHold hold) => _notes.Change(HomeCache.FileKey(server, user), list => list.Remove(hold));
}
