using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.ViewModels;

// Nixie 1.13 (D2, the fewer-clicks research: "A For you view on Movies and Shows"): a Movies or Shows library shows its whole grid
// (All) or For you: rows made on this PC from the saved library index (never a server read on the way): the library's genres as
// tiles, largest first, each opening the grid of that genre with Unwatched on and the newest first; New in this library; Because you
// watched; three to five of Nixie's categories of the library's kind; and the library's franchises. The view is kept per server,
// user and library across restarts (KeptChoices), and Back, Forward and R keep it (LibraryPlace). This reverses 1.8's "no Browse by"
// and 1.9's categories kept out of the library.

/// <summary>Nixie 1.13 (D2): how a Movies or Shows library is shown.</summary>
public enum LibraryMode
{
	/// <summary>Every title, in the grid (the presets, the filters, the sort, the A to Z): the default.</summary>
	All,

	/// <summary>Rows made from the library index: genres, new titles, Because you watched, categories, franchises.</summary>
	ForYou,
}

/// <summary>
/// Nixie 1.13 (D2): each library's view, kept on this PC per server, user and library (<see cref="KeptChoices"/>, as its sort and, since
/// 1.13's qol stream, its filters): "foryou", or nothing kept for All (the default). Kept from the user's pick only, never from a load,
/// Back or R.
/// </summary>
public static class LibraryModes
{
	public const string ForYouValue = "foryou";

	public static string ViewOf(Guid library) => $"library:{library:N}:view";

	/// <summary>Whether a library offers For you: a Movies or Shows library (not a playlist, a box set or a mixed or music library).</summary>
	public static bool Offers(BaseItemDto? library) =>
		library is { Id: not null } && library.Type != BaseItemDto_Type.Playlist && library.Type != BaseItemDto_Type.BoxSet
		&& library.CollectionType is BaseItemDto_CollectionType.Movies or BaseItemDto_CollectionType.Tvshows;

	/// <summary>The kind of title a library that offers For you holds.</summary>
	public static IndexKind KindOf(BaseItemDto library) => library.CollectionType == BaseItemDto_CollectionType.Tvshows ? IndexKind.Series : IndexKind.Movie;

	public static LibraryMode Read(ILocalSettingsService? settings, string? serverUrl, Guid user, Guid library) =>
		KeptChoices.Read(settings, serverUrl, user, ViewOf(library)) == ForYouValue ? LibraryMode.ForYou : LibraryMode.All;

	/// <summary>Keeps the view; All forgets it (the default again).</summary>
	public static void Save(ILocalSettingsService? settings, string? serverUrl, Guid user, Guid library, LibraryMode mode) =>
		KeptChoices.Save(settings, serverUrl, user, ViewOf(library), mode == LibraryMode.ForYou ? ForYouValue : null);
}

/// <summary>
/// Nixie 1.13 (D2): a genre tile's page: one genre across a library, in the library's own grid (its sort, filters, view and keys), opened
/// with Unwatched on (<paramref name="Unwatched"/>: off for a genre with none unwatched, so it never opens on "No unwatched movies") and
/// the newest first. A page of its own (Back returns to For you, the top bar keeps the library lit); it never reads
/// or keeps the library's sort, filters or view, and Back and R keep its own place (<see cref="PlaceKey"/>).
/// </summary>
public sealed record LibraryGenre(BaseItemDto Library, string Genre, bool Unwatched = true)
{
	/// <summary>Where Back and R keep this page's place (<see cref="LibraryPlaces"/>): its own, never the library's.</summary>
	public Guid PlaceKey
	{
		get
		{
			var text = $"{Library.Id:N}|genre|{Genre}";
			var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
			return new Guid(hash.AsSpan(0, 16));
		}
	}

	// a refresh (R) and the navigation's own checks compare parameters: the same library and genre are the same page
	public bool Equals(LibraryGenre? other) => other is not null && other.Library.Id == Library.Id && string.Equals(other.Genre, Genre, StringComparison.Ordinal);

	public override int GetHashCode() => HashCode.Combine(Library.Id, Genre);
}

/// <summary>Nixie 1.13 (D2): one genre of a library, as its tile shows it.</summary>
/// <param name="Count">
/// The library's titles of the genre (each title once, as the Filter menu counts them). 1.14 (the review's Minor 4): but those marked Not
/// interested, which its page leaves out too (the tile says what the page shows).
/// </param>
/// <param name="Unwatched">Of those, the ones not watched.</param>
/// <param name="Cover">The tile's picture: the newest unwatched title of the genre with a poster (else the newest with one); null for none.</param>
public sealed record ForYouGenre(string Name, int Count, int Unwatched, IndexEntry? Cover);

/// <summary>Nixie 1.13 (D2): the rows made from the index at once (a pass over the library's titles): its genres and its newest titles.</summary>
/// <param name="Titles">1.14 (the review's Minor 6): the library's titles of its kind (New's See all shows when there are more than New).</param>
public sealed record ForYouShelves(IReadOnlyList<ForYouGenre> Genres, IReadOnlyList<IndexEntry> New, int Titles = 0)
{
	public static ForYouShelves None { get; } = new([], []);
}

/// <summary>Nixie 1.13 (D2): the rows made by Nixie's builders from the library's titles, after the first ones.</summary>
/// <param name="Entries">
/// 1.14 (the review's Minor 6): the index's entries of the titles these rows hold, by id, made with them off the window's thread (the
/// window made them from the whole index each visit).
/// </param>
public sealed record ForYouPicks(IReadOnlyList<SmartCollection> BecauseYouWatched, IReadOnlyList<SmartCollection> Categories, IReadOnlyList<SmartCollection> Franchises,
	IReadOnlyDictionary<Guid, IndexEntry>? Entries = null)
{
	public static ForYouPicks None { get; } = new([], [], []);

	/// <summary>The index's entry of a title of these rows; null for one it hasn't.</summary>
	public IndexEntry? EntryOf(Guid id) => Entries?.GetValueOrDefault(id);
}

/// <summary>
/// Nixie 1.13 (D2): For you's rows, made from the library index, pure (tests) and off the window's thread (the page). Nothing here asks the
/// server; the titles a profile marked Not interested on Silo (and rated low) stay out of every row.
/// </summary>
public static class ForYouBuild
{
	/// <summary>How many genre tiles the Genres row shows, the largest first.</summary>
	public const int GenresMost = 30;

	/// <summary>How many titles New in this library shows.</summary>
	public const int NewMost = 20;

	/// <summary>How many titles a row of a collection shows (See all opens the rest).</summary>
	public const int RowMost = 20;

	/// <summary>How many Because you watched rows, the latest played first.</summary>
	public const int BecauseMost = 2;

	/// <summary>The categories: at least this many when the library has them, at most <see cref="CategoriesMost"/>.</summary>
	public const int CategoriesLeast = 3, CategoriesMost = 5;

	/// <summary>How many franchise tiles, the most relevant first.</summary>
	public const int FranchisesMost = 20;

	/// <summary>The library's titles of its own kind (a title the server lists in two libraries is in both).</summary>
	public static List<IndexEntry> TitlesOf(IndexSnapshot index, Guid library, IndexKind kind) =>
		[.. index.Entries.Where(x => x is not null && x.Kind == kind && x.InLibrary(library))];

	/// <summary>The Genres row and New in this library, from one pass over the library's titles.</summary>
	public static ForYouShelves Quick(IndexSnapshot index, Guid library, IndexKind kind)
	{
		var titles = TitlesOf(index, library, kind);
		if (titles.Count == 0)
		{
			return ForYouShelves.None;
		}

		var leftOut = NotInterestedTitles.LeftOut(index);
		var genres = new Dictionary<string, (int Count, int Unwatched, IndexEntry? Cover, IndexEntry? Seen)>(StringComparer.OrdinalIgnoreCase);
		var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var title in titles)
		{
			if (leftOut.Contains(title.Id))
			{
				continue; // 1.14 (the review's Minor 4): its genre's page leaves it out, so its tile doesn't count it
			}

			foreach (var raw in title.Genres.Distinct(StringComparer.OrdinalIgnoreCase))
			{
				if (string.IsNullOrWhiteSpace(raw))
				{
					continue;
				}

				var genre = raw.Trim();
				names.TryAdd(genre, genre);
				var (count, unwatched, cover, seen) = genres.GetValueOrDefault(genre);
				count++;
				if (!title.Played)
				{
					unwatched++;
				}

				if (title.PrimaryTag is not null)
				{
					if (!title.Played && Newer(title, cover))
					{
						cover = title;
					}
					else if (title.Played && Newer(title, seen))
					{
						seen = title;
					}
				}

				genres[genre] = (count, unwatched, cover, seen);
			}
		}

		var tiles = genres.Select(x => new ForYouGenre(names[x.Key], x.Value.Count, x.Value.Unwatched, x.Value.Cover ?? x.Value.Seen))
			.OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Take(GenresMost).ToList();

		// the newest added first; copies of a title (two files the server lists apart) once
		var seenTitles = new HashSet<(string, int?)>();
		var fresh = titles.Where(x => !leftOut.Contains(x.Id))
			.OrderByDescending(x => x.Added ?? DateTimeOffset.MinValue).ThenBy(x => x.OrderName, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Id)
			.Where(x => seenTitles.Add((x.Name.Trim().ToUpperInvariant(), x.Year))).Take(NewMost).ToList();
		return new ForYouShelves(tiles, fresh, titles.Count);
	}

	private static readonly ConditionalWeakTable<IndexSnapshot, Dictionary<string, Task<ForYouShelves>>> s_quick = new();

	/// <summary>
	/// 1.14 (the review's Minor 6): <see cref="Quick"/> off the calling thread, made once an index, library and kind (the next visit, Back, R
	/// or another theme gets the same at once).
	/// </summary>
	public static Task<ForYouShelves> QuickAsync(IndexSnapshot index, Guid library, IndexKind kind)
	{
		var key = string.Create(CultureInfo.InvariantCulture, $"{library:N}|{kind}");
		var cache = s_quick.GetValue(index, _ => []);
		lock (cache)
		{
			if (cache.TryGetValue(key, out var made) && !made.IsFaulted && !made.IsCanceled)
			{
				return made;
			}

			var task = Task.Run(() => Quick(index, library, kind));
			cache[key] = task;
			return task;
		}
	}

	/// <summary>
	/// 1.14 (the review's Major 1): a genre page's titles, from the library index on this PC: the library's titles of its kind with the genre
	/// (any case), but those marked Not interested (the review's Minor 4). Null when the index doesn't hold the library yet, or is a first
	/// read still on its way (the page then reads the server's pages).
	/// </summary>
	public static List<IndexEntry>? GenreTitles(IndexSnapshot index, Guid library, IndexKind kind, string genre)
	{
		if (index.Reading is not null || !index.Libraries.Any(x => x.Id == library) && !index.Entries.Any(x => x is not null && x.InLibrary(library)))
		{
			return null;
		}

		var leftOut = NotInterestedTitles.LeftOut(index);
		var wanted = genre.Trim();
		return [.. index.Entries.Where(x => x is not null && x.Kind == kind && x.InLibrary(library) && !leftOut.Contains(x.Id)
			&& x.Genres.Any(g => string.Equals(g?.Trim(), wanted, StringComparison.OrdinalIgnoreCase)))];
	}

	/// <summary>
	/// 1.14 (the review's Major 1): a genre page's card record for a title of the index: <see cref="IndexEntry.ToDto"/> and what the grid's
	/// sorts and filters read (when it was added and released, the critics' rating, the plays, the countries and the tags the index keeps).
	/// 1.14.1 (BH-1141-m3): a title under way (<paramref name="resume"/>, the server's resume list by id) shows how far in it is (its bar, its
	/// "n% watched"), as the library's grid does: the index keeps no position.
	/// </summary>
	public static BaseItemDto GridDto(IndexEntry entry, IReadOnlyDictionary<Guid, UserItemDataDto>? resume = null)
	{
		var dto = entry.ToDto();
		dto.DateCreated = entry.Added;
		dto.PremiereDate = DateTimeOffset.TryParseExact(entry.PremiereDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var premiere) ? premiere : null;
		dto.CriticRating = entry.Critic;
		dto.Tags = [.. entry.Tags];
		dto.ProductionLocations = [.. entry.Countries];
		if (dto.UserData is { } data)
		{
			data.PlayCount = entry.PlayCount;
			data.LastPlayedDate = entry.LastPlayed;
			if (resume is not null && resume.TryGetValue(entry.Id, out var underWay))
			{
				data.PlaybackPositionTicks = underWay.PlaybackPositionTicks;
				data.PlayedPercentage = underWay.PlayedPercentage;
				data.LastPlayedDate = underWay.LastPlayedDate ?? data.LastPlayedDate;
			}
		}

		return dto;
	}

	private static bool Newer(IndexEntry title, IndexEntry? than) =>
		than is null || (title.Added ?? DateTimeOffset.MinValue) > (than.Added ?? DateTimeOffset.MinValue);

	/// <summary>The kinds For you's later rows are made of (each has its Settings switch: one turned off leaves its rows out).</summary>
	public static IReadOnlySet<SmartCollectionKind> PickKinds { get; } = new HashSet<SmartCollectionKind>
	{
		SmartCollectionKind.MoreLike, SmartCollectionKind.MicroGenre, SmartCollectionKind.Franchise,
	};

	/// <summary>
	/// Because you watched (More like a title of the library played lately), three to five categories of the library's kind (the ones what
	/// the user watched lifts first, then the week's, then the largest), and the library's franchises (the most relevant first): made by
	/// Nixie's own builders from the library's titles only. The week's categories are read (<paramref name="history"/>) and never written:
	/// the Collections page keeps the week.
	/// </summary>
	public static ForYouPicks Picks(IndexSnapshot index, Guid library, IndexKind kind, DateTimeOffset now, IReadOnlySet<string>? boxed = null,
		IReadOnlySet<SmartCollectionKind>? kindsOff = null, IReadOnlyDictionary<string, CategoryWeek>? history = null, ILogger? log = null)
	{
		var kinds = PickKinds.Where(x => kindsOff?.Contains(x) != true).ToHashSet();
		var titles = TitlesOf(index, library, kind);
		if (kinds.Count == 0 || titles.Count == 0)
		{
			return ForYouPicks.None;
		}

		var own = index with { Entries = titles, Reading = null };
		var builders = SmartCollectionCatalog.PublishedBuilders.Where(x => kinds.Contains(x.Kind)).ToList();
		var made = SmartCollectionCatalog.BuildAll(builders, own, now, boxed, kindsOff, Outside.OutsideListsSnapshot.Shared, log, titles: SmartCollectionCatalog.CollapsedOf(own), publishing: true)
			.Where(x => kinds.Contains(x.Kind) && x.ItemIds.Count > 0).ToList();

		Lineup lineup = Lineup.Empty;
		LineupData? data = null;
		try
		{
			data = LineupData.Of(own, Outside.OutsideListsSnapshot.Shared, now, history);
			lineup = CollectionLineup.Assemble(CollectionLineup.Candidates(made), data, now);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// the order is extra: the rows still come, by their own order
			log?.LogWarning("For you: the rows' order couldn't be made ({Error})", ex.GetType().Name);
		}

		var likes = made.Where(x => x.Kind == SmartCollectionKind.MoreLike).ToList();
		var because = InOrder(likes, lineup.MoreLike).Concat(likes.OrderByDescending(x => x.AnchoredAt ?? DateTimeOffset.MinValue).ThenBy(x => x.Id, StringComparer.Ordinal))
			.DistinctBy(x => x.Id).Take(BecauseMost).ToList();

		var categories = made.Where(x => x.Kind == SmartCollectionKind.MicroGenre && OfKind(x, kind, own)).ToList();
		var picked = InOrder(categories, lineup.CategoryRanking).Concat(InOrder(categories, [.. lineup.Categories.Select(x => x.Id)]))
			.DistinctBy(x => x.Id).Take(CategoriesMost).ToList();
		if (picked.Count < CategoriesLeast)
		{
			// too few the lineup chose: the largest of the rest (their unwatched titles), so the row group isn't one row
			picked.AddRange(categories.Where(x => !picked.Any(p => p.Id == x.Id)).OrderByDescending(x => x.ItemIds.Count).ThenBy(x => x.Id, StringComparer.Ordinal)
				.Take(CategoriesLeast - picked.Count));
		}

		var franchises = made.Where(x => x.Kind == SmartCollectionKind.Franchise && x.ItemIds.Count >= 2).ToList();
		IReadOnlyDictionary<string, int> rank = new Dictionary<string, int>();
		try
		{
			data ??= LineupData.Of(own, Outside.OutsideListsSnapshot.Shared, now, history);
			rank = FranchiseRelevance.Rank(franchises, data.Titles, data.Quality);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			log?.LogWarning("For you: the franchises couldn't be put in order ({Error}); they show A to Z", ex.GetType().Name);
		}

		var ordered = franchises.OrderBy(x => rank.TryGetValue(x.Id, out var r) ? r : int.MaxValue).ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
			.Take(FranchisesMost).ToList();

		// 1.14 (the review's Minor 6): the entries the rows show, by id, here (off the window's thread)
		var shown = because.Concat(picked).SelectMany(x => x.ItemIds).Concat(ordered.SelectMany(x => x.ItemIds.Take(1).Concat(x.Cover.Select(c => c.Id)))).ToHashSet();
		var entries = new Dictionary<Guid, IndexEntry>();
		foreach (var title in titles)
		{
			if (shown.Contains(title.Id))
			{
				entries.TryAdd(title.Id, title);
			}
		}

		return new ForYouPicks(because, picked, ordered, entries);
	}

	// a category of the library's kind: its own word, else most of its titles
	private static bool OfKind(SmartCollection category, IndexKind kind, IndexSnapshot own)
	{
		if (category.Only is { } only)
		{
			return only == kind;
		}

		var ids = own.Entries.Where(x => x.Kind == kind).Select(x => x.Id).ToHashSet();
		return category.ItemIds.Count(ids.Contains) * 2 > category.ItemIds.Count;
	}

	private static IEnumerable<SmartCollection> InOrder(List<SmartCollection> all, IReadOnlyList<string> ids)
	{
		var byId = all.GroupBy(x => x.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
		foreach (var id in ids)
		{
			if (byId.TryGetValue(id, out var found))
			{
				yield return found;
			}
		}
	}

	/// <summary>A More like's row title in For you: "Because you watched Heat" ("More like Heat" is its Collections page name).</summary>
	public static string BecauseTitle(SmartCollection like) =>
		like.Title.StartsWith(MoreLikePrefix, StringComparison.Ordinal) ? $"Because you watched {like.Title[MoreLikePrefix.Length..]}" : like.Title;

	private const string MoreLikePrefix = "More like ";

	// ---- made once an index, a library, a day and the switches (a visit with the same reuses them: no build on Back or R) --------------

	private static readonly ConditionalWeakTable<IndexSnapshot, Dictionary<string, Task<ForYouPicks>>> s_made = new();

	/// <summary>
	/// <see cref="Picks"/> off the calling thread, made once an index, library, day and set of Settings switches (the next visit, Back, R or
	/// another theme gets the same at once). The week's categories are read, never kept. Never throws: what couldn't be made is no rows.
	/// </summary>
	public static Task<ForYouPicks> PicksAsync(IndexSnapshot index, Guid library, IndexKind kind, DateTimeOffset now, IReadOnlySet<SmartCollectionKind>? kindsOff,
		Func<Task<IReadOnlySet<string>?>>? boxed = null, ICategoryWeeks? weeks = null, ILogger? log = null)
	{
		var key = string.Create(CultureInfo.InvariantCulture, $"{library:N}|{kind}|{now:yyyy-MM-dd}|{string.Join(",", (kindsOff ?? new HashSet<SmartCollectionKind>()).Order())}");
		var cache = s_made.GetValue(index, _ => []);
		lock (cache)
		{
			if (cache.TryGetValue(key, out var made) && !made.IsFaulted && !made.IsCanceled)
			{
				return made;
			}

			var task = Task.Run(async () =>
			{
				try
				{
					var set = boxed is null ? null : await boxed().ConfigureAwait(false);
					IReadOnlyDictionary<string, CategoryWeek>? history = null;
					if (weeks is not null && index.Key is not null)
					{
						try
						{
							history = await weeks.CategoryWeeksAsync(index.Key).ConfigureAwait(false);
						}
						catch (Exception ex) when (ex is not OutOfMemoryException)
						{
							log?.LogWarning("For you: the categories' weeks couldn't be read ({Error})", ex.GetType().Name);
						}
					}

					return Picks(index, library, kind, now, set, kindsOff, history, log);
				}
				catch (Exception ex) when (ex is not OutOfMemoryException)
				{
					log?.LogWarning("For you: Nixie's rows couldn't be made ({Error}); the genres and new titles still show", ex.GetType().Name);
					return ForYouPicks.None;
				}
			});
			cache[key] = task;
			return task;
		}
	}
}

/// <summary>Nixie 1.13 (D2): what a row of For you is.</summary>
public enum ForYouRowKind
{
	Genres,
	New,
	BecauseYouWatched,
	Category,
	Franchises,
}

/// <summary>
/// Nixie 1.13 (D2): a tile of For you's Genres or Franchises row: its words, what Narrator reads, its picture, and what it opens (the
/// genre's page, or the franchise's collection).
/// </summary>
public sealed record ForYouTile(string Title, string Detail, string AutomationName, BaseItemDto? Cover, string? Genre = null, SmartCollection? Collection = null,
	bool HasUnwatched = true)
{
	/// <summary>The tile has a picture (else its words alone).</summary>
	public bool HasCover => Cover is not null;
}

/// <summary>Nixie 1.13 (D2): one row of For you: its title (the heading), its cards or tiles, and whether See all shows.</summary>
public sealed partial class ForYouRow : ObservableObject
{
	public ForYouRow(string key, ForYouRowKind kind, string title)
	{
		Key = key;
		Kind = kind;
		Title = title;
	}

	/// <summary>Stable across builds ("genres", "new", "like:…", "micro:…", "franchises"): a row made again with the same key keeps its place.</summary>
	public string Key { get; }

	public ForYouRowKind Kind { get; }

	[ObservableProperty]
	public partial string Title { get; set; }

	/// <summary>Made by Nixie (Because you watched, a category, the franchises), not the library's own (its genres, its newest).</summary>
	public bool IsNixie => Kind is ForYouRowKind.BecauseYouWatched or ForYouRowKind.Category or ForYouRowKind.Franchises;

	/// <summary>Tiles (the genres, the franchises) rather than title cards.</summary>
	public bool IsTiles => Kind is ForYouRowKind.Genres or ForYouRowKind.Franchises;

	/// <summary>The collection a Nixie row is (its See all opens it); null for the library's own rows.</summary>
	[ObservableProperty]
	public partial SmartCollection? Collection { get; set; }

	/// <summary>The row holds more than it shows: See all.</summary>
	[ObservableProperty]
	public partial bool HasSeeAll { get; set; }

	public ObservableCollection<BaseItemViewModel> Items { get; } = [];

	public ObservableCollection<ForYouTile> Tiles { get; } = [];
}

/// <summary>Nixie 1.13 (D2): what For you shows while its rows aren't there.</summary>
public enum ForYouState
{
	/// <summary>Not shown (All), or nothing asked yet.</summary>
	Idle,

	/// <summary>The index is read for the first time (no saved copy): the line says so; All shows every title meanwhile.</summary>
	Reading,

	/// <summary>The rows are made (a moment): the placeholders.</summary>
	Making,

	/// <summary>Rows show.</summary>
	Shown,

	/// <summary>Nothing to show: the index has none of this library's titles, or it couldn't be read.</summary>
	Empty,

	/// <summary>1.14 (the review's Minor 5): the first read of the library for these rows failed: the line says why, with Try again.</summary>
	Failed,
}

/// <summary>Nixie 1.13 (D2): For you's words (facts, never coaching; "the server", never "your server").</summary>
public static class ForYouWords
{
	public const string GenresTitle = "Genres";

	public const string FranchisesTitle = "Franchises";

	public const string ReadingText = "Nixie is reading this library to make these rows. All shows every title meanwhile.";

	public const string EmptyText = "Nixie has nothing to show here yet: it makes these rows from what it has read of this library. All shows every title.";

	/// <summary>1.14 (the review's Minor 5): the first read of the library for these rows failed: "Couldn't read this library for these rows. " and why.</summary>
	public static string Failed(string reason) => $"Couldn't read this library for these rows. {reason}";

	/// <summary>"New in Movies".</summary>
	public static string NewTitle(string library) => $"New in {library}";

	/// <summary>A genre tile's count: "312 films", "1 show".</summary>
	public static string Count(int count, IndexKind kind) =>
		$"{count.ToString("N0", CultureInfo.CurrentCulture)} {(kind == IndexKind.Series ? count == 1 ? "show" : "shows" : count == 1 ? "film" : "films")}";

	/// <summary>A genre tile's Narrator name: "Comedy, 312 films, 120 unwatched".</summary>
	public static string GenreName(ForYouGenre genre, IndexKind kind) =>
		$"{genre.Name}, {Count(genre.Count, kind)}, {genre.Unwatched.ToString("N0", CultureInfo.CurrentCulture)} unwatched";

	/// <summary>A franchise tile's Narrator name: "The Mummy, franchise, 4 films".</summary>
	public static string FranchiseName(SmartCollection franchise) => $"{franchise.Title}, franchise, {franchise.CountText}";
}

/// <summary>Nixie 1.13 (D2): what For you reads of the library index (the app's <see cref="LibraryIndex"/>; tests give their own).</summary>
public interface IForYouIndex
{
	/// <summary>The index in memory for the signed-in user; null until it is read.</summary>
	IndexSnapshot? Current { get; }

	/// <summary>The index in memory, else the one saved on this PC (never the server); null for none.</summary>
	Task<IndexSnapshot?> SavedAsync();

	/// <summary>The index, read from the server when there is none on this PC.</summary>
	Task<IndexSnapshot?> GetAsync(CancellationToken cancellationToken = default);

	/// <summary>A new index came in (off the window's thread).</summary>
	event EventHandler<IndexSnapshot>? Changed;
}

/// <summary>Nixie 1.13 (D2): the app's library index, as For you reads it.</summary>
public sealed class ForYouIndex(LibraryIndex index) : IForYouIndex
{
	private static readonly ConditionalWeakTable<LibraryIndex, ForYouIndex> s_of = new();

	public static ForYouIndex? Of(LibraryIndex? index) => index is null ? null : s_of.GetValue(index, x => new ForYouIndex(x));

	public IndexSnapshot? Current => index.Current;

	public Task<IndexSnapshot?> SavedAsync() => index.SavedAsync();

	public Task<IndexSnapshot?> GetAsync(CancellationToken cancellationToken = default) => index.GetAsync(cancellationToken);

	public event EventHandler<IndexSnapshot>? Changed
	{
		add => index.Changed += value;
		remove => index.Changed -= value;
	}
}

/// <summary>
/// Nixie 1.13 (D2): where For you's rows come from besides the index. <see cref="SiloBecauseWatched"/>: on a native Silo profile, Silo's own
/// Because you watched for a title (the silo2 stream's <c>SiloShelves.Of(client)?.BecauseWatchedAsync</c>; set where both streams meet). Null,
/// or an answer of null: Nixie's own More like row.
/// </summary>
public static class ForYouSources
{
	public static Func<IJellyfinClient, BaseItemDto, CancellationToken, Task<IReadOnlyList<BaseItemDto>?>>? SiloBecauseWatched { get; set; }

	/// <summary>The library's title played last (a show by its last episode played), the one Silo's Because you watched is asked about.</summary>
	public static IndexEntry? LastPlayed(IndexSnapshot index, Guid library, IndexKind kind)
	{
		IndexEntry? best = null;
		DateTimeOffset bestAt = DateTimeOffset.MinValue;
		foreach (var entry in ForYouBuild.TitlesOf(index, library, kind))
		{
			var at = entry.LastPlayed ?? (index.SeriesPlays.TryGetValue(entry.Id, out var plays) ? plays.LastPlayed : (DateTimeOffset?)null);
			if (at is { } when && when > bestAt)
			{
				best = entry;
				bestAt = when;
			}
		}

		return best;
	}

	/// <summary>Durations only, under detailed logging (rule 10): never a title or a name.</summary>
	internal static void Said(ILogger? log, string what, Stopwatch watch, int rows) =>
		log?.LogDebug("[library] For you: {Rows} rows {What} in {Ms} ms", rows, what, watch.ElapsedMilliseconds);
}
