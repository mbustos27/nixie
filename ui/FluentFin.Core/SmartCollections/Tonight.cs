using System.Globalization;
using FluentFin.Core.SmartCollections.Anchors;
using FluentFin.Core.SmartCollections.Builders;

namespace FluentFin.Core.SmartCollections;

/// <summary>A title Tonight's pick can offer, and why (a plain fact).</summary>
public sealed record TonightCandidate(IndexEntry Title, string Reason);

/// <summary>One row of titles to play, above the collections.</summary>
public sealed record TonightRow(string Key, string Title, IReadOnlyList<IndexEntry> Titles);

/// <summary>
/// Nixie 1.16: the top of the Collections page: Tonight's pick and three rows of titles to play, made from the library index
/// (no server read). Only titles not watched, the day's choice of the best of them (the same all day, another the next day),
/// and each title once (<see cref="ShownSet"/>). Pure.
/// </summary>
/// <param name="Picks">The day's picks in the order "Another" goes through them; none of them is in a row.</param>
public sealed record Tonight(IReadOnlyList<TonightCandidate> Picks, IReadOnlyList<TonightRow> Rows, IndexEntry? Anchor)
{
	public static Tonight None { get; } = new([], [], null);

	public const int RowLength = 12;

	/// <summary>How many rows of titles show at most.</summary>
	public const int RowsMost = 3;

	/// <summary>The best unwatched titles a day's row is drawn from.</summary>
	public const int PoolSize = 48;

	public const string MoviesTitle = "Movies you haven't watched";

	public const string ShowsTitle = "Shows to start";

	public const string AddedTitle = "Added lately, not watched yet";

	public static string RewatchTitle(string show) => $"You keep going back to {show}. Try these.";

	public static Tonight Make(IndexSnapshot index, DateTimeOffset now)
	{
		var titles = SmartCollectionCatalog.CollapsedOf(index);
		var context = new BuildContext(index, now, new HashSet<string>()) { Collapsed = titles };
		var data = AnchoredSlots.DataOf(context, IndexAnchorSource.For(context));
		var leftOut = NotInterestedTitles.LeftOut(index);
		var disliked = RatedTitles.Disliked(index);
		var unwatched = titles.Entries
			.Where(x => x is not null && x.PrimaryTag is not null && !string.IsNullOrWhiteSpace(x.Name) && !leftOut.Contains(x.Id) && !disliked.Contains(x.Id) && !data.Started(x))
			.ToList();
		if (unwatched.Count == 0)
		{
			return None;
		}

		var day = DateOnly.FromDateTime(now.Date).DayNumber;
		var scores = unwatched.ToDictionary(x => x.Id, data.ScoreOf);
		List<IndexEntry> Today(IEnumerable<IndexEntry> pool) => [.. pool.OrderBy(x => Mix(x.Id, day))];
		List<IndexEntry> Best(IEnumerable<IndexEntry> from) => [.. from.OrderByDescending(x => scores[x.Id]).ThenBy(x => x.Id).Take(PoolSize)];

		var anchor = RewatchAnchor(titles, index.SeriesPlays, now);
		var alike = new List<IndexEntry>();
		if (anchor is not null)
		{
			var open = unwatched.Select(x => x.Id).ToHashSet();
			var franchise = anchor.TmdbCollection;
			alike = [.. data.LikeOf(anchor).Where(x => open.Contains(x.Title.Id))
				.OrderByDescending(x => x.Similarity * scores[x.Title.Id]).ThenBy(x => x.Title.Id).Select(x => x.Title).Take(PoolSize / 2)];
			if (alike.Count < ShownSet.LeastCards)
			{
				// too little to be alike by (few features): the best of its genres
				alike = Best(unwatched.Where(x => x.Genres.Intersect(anchor.Genres, StringComparer.OrdinalIgnoreCase).Any()));
			}
		}

		var likeness = alike.Select(x => x.Id).ToHashSet();
		var added = unwatched.Where(x => x.Added is not null).OrderByDescending(x => x.Added).ThenBy(x => x.Id).Take(PoolSize).ToList();

		// the day's first pick is taken before the rows, so no row has it
		var picks = Today(alike.Take(12).Concat(Best(unwatched).Take(24)).DistinctBy(x => x.Id));
		var shown = new ShownSet();
		shown.Add([picks[0].Id]);

		var rows = new List<TonightRow>();
		var byId = unwatched.ToDictionary(x => x.Id);
		void Row(string key, string title, IEnumerable<IndexEntry> pool)
		{
			if (rows.Count >= RowsMost)
			{
				return;
			}

			var ids = shown.Take([.. Today(pool).Select(x => x.Id)], RowLength);
			if (ids.Count > 0)
			{
				rows.Add(new TonightRow(key, title, [.. ids.Select(x => byId[x])]));
			}
		}

		if (anchor is not null)
		{
			Row("rewatch", RewatchTitle(anchor.Name), alike);
		}

		Row("movies", MoviesTitle, Best(unwatched.Where(x => x.Kind == IndexKind.Movie)));
		Row("shows", ShowsTitle, Best(unwatched.Where(x => x.Kind == IndexKind.Series)));
		Row("added", AddedTitle, added);

		// "Another" goes through the day's picks, then the rest of the best: never a title a row shows
		var inRows = rows.SelectMany(x => x.Titles).Select(x => x.Id).ToHashSet();
		var candidates = picks.Concat(Today(Best(unwatched))).DistinctBy(x => x.Id).Where(x => !inRows.Contains(x.Id))
			.Select(x => new TonightCandidate(x, Reason(x, likeness.Contains(x.Id) ? anchor : null, data, now))).ToList();
		return new Tonight(candidates, rows, anchor);
	}

	/// <summary>
	/// The show the user keeps going back to: one with a replay in the data (episodes finished, a replay counting three times),
	/// the ones played lately first; a film watched twice or more when no show is. Null when nothing shows repeat watching.
	/// </summary>
	public static IndexEntry? RewatchAnchor(CanonicalTitles titles, IReadOnlyDictionary<Guid, SeriesPlays> plays, DateTimeOffset now)
	{
		static double Lately(DateTimeOffset? last, DateTimeOffset now) =>
			last is not { } at ? 1 : (now - at).TotalDays <= 30 ? 3 : (now - at).TotalDays <= 180 ? 1.5 : 1;

		IndexEntry? best = null;
		var most = 0.0;
		foreach (var title in titles.Entries)
		{
			if (title is not { Kind: IndexKind.Series } || string.IsNullOrWhiteSpace(title.Name))
			{
				continue;
			}

			var mine = titles.CopyIds(title.Id).DefaultIfEmpty(title.Id).Select(x => plays.GetValueOrDefault(x)).OfType<SeriesPlays>().ToList();
			if (mine.Count == 0)
			{
				continue;
			}

			var episodes = mine.Max(x => x.Played);
			var replays = mine.Max(x => x.Replays);
			if (replays == 0)
			{
				// "keep going back" needs a rewatch in the data: three episodes seen once is not one (Silo keeps no play
				// counts, so there the row stays away rather than say something untrue)
				continue;
			}

			var score = (episodes + (3 * replays)) * Lately(mine.Max(x => x.LastPlayed), now);
			if (score > most || (score == most && best is not null && title.Id.CompareTo(best.Id) < 0))
			{
				(best, most) = (title, score);
			}
		}

		return best ?? titles.Entries.Where(x => x is { Kind: IndexKind.Movie, PlayCount: >= 2 } && !string.IsNullOrWhiteSpace(x.Name))
			.OrderByDescending(x => x.PlayCount * Lately(x.LastPlayed, now)).ThenBy(x => x.Id).FirstOrDefault();
	}

	private static string Reason(IndexEntry title, IndexEntry? anchor, AnchorData data, DateTimeOffset now)
	{
		if (anchor is not null)
		{
			var shared = data.Similarity.Shared(anchor, [title], 2).Select(x => x.Label).ToList();
			return shared.Count > 0
				? $"Like {anchor.Name}, which you keep going back to: shares {AnchoredSlots.Listed(shared)}."
				: $"Like {anchor.Name}, which you keep going back to.";
		}

		if (title.Added is { } added && (now - added).TotalDays is >= 0 and <= 14)
		{
			return "New in the library, and you haven't watched it.";
		}

		return title.Rating is { } rating and >= 6
			? $"Rated {rating.ToString("0.0", CultureInfo.CurrentCulture)}, and you haven't watched it."
			: "You haven't watched it yet.";
	}

	// a stable shuffle of the day (GetHashCode differs from run to run)
	private static ulong Mix(Guid id, int day)
	{
		Span<byte> bytes = stackalloc byte[16];
		id.TryWriteBytes(bytes);
		var hash = 14695981039346656037UL ^ (ulong)day;
		foreach (var b in bytes)
		{
			hash = (hash ^ b) * 1099511628211UL;
		}

		// (a second round: days next to each other land far apart)
		hash ^= hash >> 33;
		hash *= 0xff51afd7ed558ccdUL;
		return hash ^ (hash >> 33);
	}
}
