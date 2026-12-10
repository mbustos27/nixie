using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

// Nixie 1.13 (silo2): more of Silo's own features on a native Silo sign-in (briefs\qol-pass-2026-12-07.md, section 5; docs\SILO-NATIVE.md,
// "Silo, used more (1.13)"). The data each feature needs, found through the router as the watchlist is (Watchlists.Of): on a Jellyfin server,
// or before a native sign-in, none of it is offered and nothing is asked.

/// <summary>Nixie 1.13 (silo2, #2 and #7): a row Silo makes for the profile that Home shows (Silo's own lists, never built on this PC).</summary>
public enum SiloShelfKind
{
	/// <summary><c>/recommendations/watch-tonight</c>: under way, next episodes and taste picks, best first.</summary>
	WatchTonight,

	/// <summary><c>/recommendations/popular</c>: the server's most played over 30 days, less what the profile watched or marked Not interested.</summary>
	Popular,

	/// <summary><c>/recommendations/recently-added</c>: added over 14 days, less what the profile watched or marked Not interested.</summary>
	RecentlyAdded,

	/// <summary><c>/favorites</c>: the profile's favorites, newest first. Home shows it only where the profile put a Favorites row on Silo's Home.</summary>
	Favorites,
}

/// <summary>Nixie 1.13 (silo2): one of Silo's rows as read: its cards in Silo's order (each title once).</summary>
public sealed record SiloShelf(SiloShelfKind Kind, IReadOnlyList<BaseItemDto> Items)
{
	/// <summary>Watch tonight only: Silo knows nothing of the profile's taste yet, so the list is its general fallback.</summary>
	public bool Cold { get; init; }

	/// <summary>The row's title (<see cref="SiloShelfWords.Title"/>).</summary>
	public string Title => SiloShelfWords.Title(Kind);
}

/// <summary>Nixie 1.13 (silo2): the words of Silo's rows. Each says Silo made it (the kicker), never "Jellyfin" or "your server".</summary>
public static class SiloShelfWords
{
	/// <summary>The small kicker over each row (Made by Nixie's place): the row is Silo's pick, not Nixie's.</summary>
	public const string Kicker = "From Silo";

	public static string Title(SiloShelfKind kind) => kind switch
	{
		SiloShelfKind.WatchTonight => "Watch tonight",
		SiloShelfKind.Popular => "Popular",
		SiloShelfKind.RecentlyAdded => "Recently added",
		SiloShelfKind.Favorites => "Your favorites",
		_ => kind.ToString(),
	};

	/// <summary>What the row holds, for its tooltip and Narrator's help text.</summary>
	public static string Detail(SiloShelfKind kind) => kind switch
	{
		SiloShelfKind.WatchTonight => "Silo's picks for tonight: what you're watching, what's next, and titles like the ones you watch.",
		SiloShelfKind.Popular => "What's played most on this server lately, less what you've watched or marked Not interested.",
		SiloShelfKind.RecentlyAdded => "Added in the last two weeks, less what you've watched or marked Not interested.",
		SiloShelfKind.Favorites => "Your favorites on Silo, newest first.",
		_ => "",
	};
}

/// <summary>
/// Nixie 1.13 (silo2, #18): one of Home's rows as Silo's profile sections can place or hide it. The rows Nixie has of its own (Made by Nixie,
/// Unfinished series) have no key: Silo's sections never move or hide them.
/// </summary>
public enum HomeRowKey
{
	ContinueWatching,
	NextUp,
	Watchlist,
	Favorites,

	/// <summary>"New in" a film library (and D1's New films).</summary>
	NewMovies,

	/// <summary>"New in" a show library (and D1's New shows).</summary>
	NewShows,

	WatchTonight,
	Popular,
	RecentlyAdded,

	/// <summary>For foryou's D2 and home's D1: Silo's Because you watched (<see cref="ISiloShelves.BecauseWatchedAsync"/>).</summary>
	BecauseYouWatched,

	/// <summary>Silo's Recommended for you (Nixie's taste rows read it: <c>SiloRecs.Rows</c>).</summary>
	ForYou,
}

/// <summary>
/// Nixie 1.13 (silo2, #18): one of the profile's Home rows as Silo sees it (<c>GET /profile/sections/settings?scope=home</c>'s
/// <c>ProfileSectionSetting</c>): its recipe, its place, whether the profile hid it, and for a Recently Added row which kind it holds.
/// </summary>
public sealed record SiloSectionSetting(string Id, string Type, string Title, int Position, bool Hidden, string? MediaScope = null);

/// <summary>
/// Nixie 1.13 (silo2, #18): the profile's Home rows on Silo, in its order, mapped onto Home's own (<see cref="HomeRowKey"/>). A row Nixie
/// shows is hidden only when the profile lists its section and hid every one of them; a row the profile has no section for keeps its own
/// place and is shown (Silo's Home has no watchlist row by default, Nixie's has one). Only the rows Home can place move: Silo's own rows
/// among themselves today, the rest when the home stream (D1) orders the page (<see cref="Order"/>).
/// </summary>
public sealed record SiloHomeLayout(IReadOnlyList<SiloSectionSetting> Sections)
{
	public static SiloHomeLayout None { get; } = new([]);

	/// <summary>The Home rows a section of <paramref name="setting"/>'s recipe stands for (none: a row Nixie has no counterpart of).</summary>
	public static IReadOnlyList<HomeRowKey> KeysOf(SiloSectionSetting setting) => setting.Type switch
	{
		"continue_watching" => [HomeRowKey.ContinueWatching],
		"next_up" or "next_in_series" => [HomeRowKey.NextUp],
		"watchlist" => [HomeRowKey.Watchlist],
		"favorites" => [HomeRowKey.Favorites],
		"recently_added" or "new_to_library" => setting.MediaScope switch
		{
			"movie" or "movies" => [HomeRowKey.NewMovies, HomeRowKey.RecentlyAdded],
			"series" or "tv" or "show" or "shows" => [HomeRowKey.NewShows, HomeRowKey.RecentlyAdded],
			_ => [HomeRowKey.NewMovies, HomeRowKey.NewShows, HomeRowKey.RecentlyAdded],
		},
		"most_watched" or "trending_on_server" => [HomeRowKey.Popular],
		"because_you_watched" => [HomeRowKey.BecauseYouWatched],
		"recommended_for_you" or "taste_match" => [HomeRowKey.ForYou],
		_ => [],
	};

	/// <summary>Whether the profile hid <paramref name="key"/> on Silo: it lists sections for it, and every one of them is hidden.</summary>
	public bool Hides(HomeRowKey key)
	{
		var of = Sections.Where(x => KeysOf(x).Contains(key)).ToList();
		return of.Count > 0 && of.All(x => x.Hidden);
	}

	/// <summary>Where the profile placed <paramref name="key"/>: its first shown section's position; null when it has none (its own place).</summary>
	public int? PositionOf(HomeRowKey key) =>
		Sections.Where(x => !x.Hidden && KeysOf(x).Contains(key)).Select(x => (int?)x.Position).Min();

	/// <summary>
	/// <paramref name="rows"/> (in Home's own order) less those the profile hid, in the profile's order: each row Silo places goes where its
	/// section is, and a row it doesn't place keeps its place after the row before it (stable). With no sections: <paramref name="rows"/> as given.
	/// </summary>
	public IReadOnlyList<HomeRowKey> Order(IEnumerable<HomeRowKey> rows)
	{
		var shown = rows.Where(x => !Hides(x)).ToList();
		if (Sections.Count == 0)
		{
			return shown;
		}

		// each row's sort key: its own position, or the last placed position before it (an unplaced row follows its neighbor)
		var keys = new List<(HomeRowKey Key, double Sort, int Index)>();
		double last = -1;
		for (var i = 0; i < shown.Count; i++)
		{
			if (PositionOf(shown[i]) is { } position)
			{
				last = position;
				keys.Add((shown[i], position, i));
			}
			else
			{
				keys.Add((shown[i], last + 0.5, i));
			}
		}

		return [.. keys.OrderBy(x => x.Sort).ThenBy(x => x.Index).Select(x => x.Key)];
	}

	/// <summary>The layout of a <c>ProfileSectionSettingCollection</c> (its <c>items</c>), in the profile's order.</summary>
	public static SiloHomeLayout Of(JsonElement root)
	{
		List<SiloSectionSetting> sections = [];
		if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
		{
			foreach (var item in items.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object || Text(item, "section_type") is not { } type)
				{
					continue;
				}

				var position = item.TryGetProperty("position", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : sections.Count;
				var hidden = item.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True;
				var scope = item.TryGetProperty("config", out var config) && config.ValueKind == JsonValueKind.Object ? Text(config, "media_scope") : null;
				sections.Add(new SiloSectionSetting(Text(item, "id") ?? "", type, Text(item, "title") ?? "", position, hidden, scope));
			}
		}

		return new SiloHomeLayout([.. sections.OrderBy(x => x.Position)]);
	}

	private static string? Text(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}

/// <summary>
/// Nixie 1.13 (silo2): Silo's own rows and Home layout for the signed-in profile (#2, #7, #10, #18). Every read goes through S4's Home session
/// (the account's budget, a short pause waited out, nothing sent while a long one holds); a failure answers null and Home keeps what it shows.
/// </summary>
public interface ISiloShelves
{
	/// <summary>One of Silo's rows, in Silo's order; null when it couldn't be read.</summary>
	Task<SiloShelf?> ReadShelfAsync(SiloShelfKind kind, CancellationToken cancellationToken = default);

	/// <summary>The profile's Home rows on Silo (#18); null when they couldn't be read (Home then keeps its own order).</summary>
	Task<SiloHomeLayout?> ReadHomeLayoutAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// #10: Silo's Because you watched cards for a title the profile watched (<c>/recommendations/because-watched/{id}</c>), less what it marked
	/// Not interested; null when they couldn't be read, empty when Silo has none.
	/// </summary>
	Task<IReadOnlyList<BaseItemDto>?> BecauseWatchedAsync(BaseItemDto watched, CancellationToken cancellationToken = default);

	/// <summary>#1: whether the profile marked the title Not interested since its row was read (a card's, a mark Silo took, a live update).</summary>
	bool MarkedNotInterested(Guid id);
}

/// <summary>Nixie 1.13 (silo2): the Silo rows of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloShelves
{
	/// <summary>The app's client (the router); null in tests that give none.</summary>
	public static IJellyfinClient? App { get; set; }

	public static ISiloShelves? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null, // a native session only
		ISiloShelves own => own, // tests' own
		_ => null,
	};

	/// <summary>
	/// Nixie 1.14 (1.13's known issue): whether a film or show is marked Not interested now: the card's own mark on a native sign-in (Silo's), or
	/// the title menu's (the library index's, every copy). A See all grid leaves it out each time it opens, so a title marked there doesn't come
	/// back on Back. Never on a Jellyfin server.
	/// </summary>
	public static bool MarkedNotInterested(IJellyfinClient? client, BaseItemDto? item) =>
		item?.Id is { } id && item.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Series
		&& (Of(client)?.MarkedNotInterested(id) == true || SmartCollections.SiloNotInterested.App?.StateOf(id, item.Type) == true);

	/// <summary>The rows Home shows of Silo's, in Home's own order (the profile's layout may hide or reorder them).</summary>
	public static IReadOnlyList<SiloShelfKind> HomeKinds { get; } = [SiloShelfKind.WatchTonight, SiloShelfKind.Favorites, SiloShelfKind.Popular, SiloShelfKind.RecentlyAdded];

	/// <summary>The Home row a Silo row is (<see cref="SiloHomeLayout"/>).</summary>
	public static HomeRowKey KeyOf(SiloShelfKind kind) => kind switch
	{
		SiloShelfKind.WatchTonight => HomeRowKey.WatchTonight,
		SiloShelfKind.Popular => HomeRowKey.Popular,
		SiloShelfKind.RecentlyAdded => HomeRowKey.RecentlyAdded,
		_ => HomeRowKey.Favorites,
	};

	/// <summary>
	/// Which of Silo's rows Home shows, in order, under <paramref name="layout"/>: the profile's hidden ones left out, Favorites only where the
	/// profile put a Favorites row on Silo's Home (Nixie never adds one of its own), the rest in the profile's order.
	/// </summary>
	public static IReadOnlyList<SiloShelfKind> Shown(SiloHomeLayout? layout)
	{
		layout ??= SiloHomeLayout.None;
		var wanted = HomeKinds.Where(x => x != SiloShelfKind.Favorites || layout.PositionOf(HomeRowKey.Favorites) is not null).ToList();
		var order = layout.Order(wanted.Select(KeyOf));
		return [.. order.Select(key => wanted.First(x => KeyOf(x) == key))];
	}
}
