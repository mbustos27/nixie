using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections.Builders;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.SmartCollections;

// Nixie 1.10 (silo, B2): Silo's recommendations as candidates Nixie re-ranks (briefs/silo-plan.md, Phase 2b, B2). Read into the index
// beside B1's facts (SiloIndex.Recs), at most once a local day, through the kept native session and the account's one budget; the
// builders read them from the index (no read per page draw). A server that isn't Silo, or a read that fails, leaves today's Nixie.

/// <summary>
/// Nixie 1.10 (silo, B2): what Silo recommends to the signed-in profile, tied to the index's titles (by provider ids, <see cref="SiloIdMap"/>):
/// each played title's "because you watched" and "similar" cards (More like's extra candidates), the "For you" rows (one per taste cluster:
/// the taste clusters, <see cref="Builders.TasteClusterBuilder"/>), and the titles the profile marked Not interested. Saved with the index
/// under short names; an index of a server that isn't Silo has none.
/// </summary>
public sealed record SiloRecs
{
	public static SiloRecs Empty { get; } = new();

	/// <summary>When the last read that finished began: the next is due on another local day.</summary>
	[JsonPropertyName("at")]
	public DateTimeOffset ReadAt { get; init; }

	/// <summary>When the last read began, done or not: the next waits <see cref="LibraryIndex.NativeDeltaEvery"/> from it.</summary>
	[JsonPropertyName("tried")]
	public DateTimeOffset TriedAt { get; init; }

	/// <summary>Each anchor's cards (the index's title id of the played title asked about).</summary>
	[JsonPropertyName("like")]
	public IReadOnlyDictionary<Guid, SiloLikes> Likes { get; init => field = value ?? new Dictionary<Guid, SiloLikes>(); } = new Dictionary<Guid, SiloLikes>();

	/// <summary>The "For you" rows, one per taste cluster, in Silo's order.</summary>
	[JsonPropertyName("rows")]
	public IReadOnlyList<SiloTasteRow> Rows { get; init => field = value ?? []; } = [];

	/// <summary>The titles the profile marked Not interested (the index's title ids), newest mark first.</summary>
	[JsonPropertyName("no")]
	public IReadOnlyList<Guid> NotInterested { get; init => field = value ?? []; } = [];

	/// <summary>Whether the profile may mark titles Not interested (Silo's capability); null when not known.</summary>
	[JsonPropertyName("nok")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public bool? MayMarkNotInterested { get; init; }

	/// <summary>Whether two reads hold the same cards (the times aside): a read that brought nothing new publishes nothing.</summary>
	public bool SameCards(SiloRecs? other) =>
		other is not null && MayMarkNotInterested == other.MayMarkNotInterested && NotInterested.SequenceEqual(other.NotInterested)
		&& Rows.Count == other.Rows.Count && Rows.Zip(other.Rows).All(x => x.First.Same(x.Second))
		&& Likes.Count == other.Likes.Count && Likes.All(x => other.Likes.TryGetValue(x.Key, out var o) && x.Value.Same(o));
}

/// <summary>Nixie 1.10 (silo, B2): one played title's cards: because the profile watched it, and similar to it (embeddings and co-watch), in Silo's order.</summary>
public sealed record SiloLikes
{
	[JsonPropertyName("b")]
	public Guid[] Because { get; init => field = value ?? []; } = [];

	[JsonPropertyName("s")]
	public Guid[] Similar { get; init => field = value ?? []; } = [];

	/// <summary>When they were asked.</summary>
	[JsonPropertyName("at")]
	public DateTimeOffset AskedAt { get; init; }

	public bool Same(SiloLikes other) => Because.SequenceEqual(other.Because) && Similar.SequenceEqual(other.Similar);
}

/// <summary>
/// Nixie 1.10 (silo, B2): one "For you" row of Silo's (a taste cluster): its key (the cluster's index), Silo's own label ("Because you enjoy
/// Crime": kept for the log and tests, never shown alone) and its cards, in Silo's order.
/// </summary>
public sealed record SiloTasteRow
{
	[JsonPropertyName("k")]
	public string Key { get; init; } = "";

	[JsonPropertyName("t")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? Label { get; init; }

	[JsonPropertyName("ids")]
	public Guid[] Titles { get; init => field = value ?? []; } = [];

	public bool Same(SiloTasteRow other) => Key == other.Key && Label == other.Label && Titles.SequenceEqual(other.Titles);
}

/// <summary>
/// Nixie 1.10 (silo, B2): one read of Silo's recommendations for the index (<see cref="SiloRecs"/>), through the kept native session:
/// <list type="bullet">
/// <item>the "For you" rows (<c>GET /api/v2/recommendations/for-you/rows</c>, one request, <see cref="CardsMost"/> cards a row);</item>
/// <item>for each anchor (the played titles, newest first, at most <see cref="AnchorsMost"/>, <see cref="AnchorsOf"/>): "because you
/// watched" and "similar" (<c>/recommendations/because-watched/{id}</c>, <c>/recommendations/similar/{id}</c>, by the title's content id);</item>
/// <item>whether the profile may mark Not interested, and its marks (<c>/capabilities/not-interested</c>, <c>/not-interested</c>).</item>
/// </list>
/// One request at a time, each tried <see cref="SiloCatalogRead.Tries"/> times; a busy server's pause is waited out by the account's
/// budget; a refused session stops the read; what came before a stop is kept, over what the index had. A 404 (an id Silo doesn't know, a
/// route a server doesn't serve) or a 403 (one the profile may not use) is "none" for that part: the read finishes, and waits a day.
/// </summary>
internal sealed class SiloRecsRead(Func<string, CancellationToken, Task<JsonDocument>> get, SiloBudget budget, TimeProvider time, ILogger? log)
{
	/// <summary>The played titles asked about, the newest first.</summary>
	public const int AnchorsMost = 8;

	/// <summary>Cards asked of each list (the contract's most).</summary>
	public const int CardsMost = 50;

	/// <summary>Pages of the Not interested list read at most (200 a page).</summary>
	public const int NotInterestedPagesMost = 5;

	/// <summary>Nixie 1.12 (silo, B4): pages of the profile's ratings read at most (200 a page), as the Journal's sync reads them.</summary>
	public const int RatingsPagesMost = Services.SiloClient.RatingsPagesMost;

	/// <summary>The requests this read made (every try).</summary>
	public int Requests { get; private set; }

	/// <summary>Whether the read is still wanted (Settings: More like or For fans of on); checked before each request (rule 9).</summary>
	internal Func<bool> Wanted { get; init; } = () => true;

	/// <summary>How a short pause between tries is waited (tests shorten it).</summary>
	internal Func<TimeSpan, CancellationToken, Task> Pause { get; init; } = Task.Delay;

	/// <summary>
	/// The anchors of <paramref name="index"/> Silo is asked about: its played titles (copies are one; <see cref="LineupData.PlayedOf"/>:
	/// a show with an episode played, a film played to its end) that the native catalog knows (a content id), those More like is made of
	/// first (played lately, a film finished or a show of three episodes), each part the latest played first; at most <see cref="AnchorsMost"/>.
	/// <paramref name="silo"/>: the native facts (their content ids), apart from the index so its titles' collapse is the one the pages made.
	/// The 1.12 review (Minor): the profile's own ratings (<paramref name="silo"/>'s), as Made by Nixie's anchors read them (<see cref="RatedTitles"/>):
	/// a title rated <see cref="RatedTitles.DislikedTo"/> or under anchors nothing; one rated <see cref="RatedTitles.LikedFrom"/> or more anchors,
	/// played or not, as a finished one does, dated by its rating when that is later than its last play; within the same
	/// <see cref="AnchorsMost"/>.
	/// </summary>
	public static IReadOnlyList<Guid> AnchorsOf(IndexSnapshot index, SiloIndex? silo, DateTimeOffset now)
	{
		if (silo is not { Facts.Count: > 0 })
		{
			return [];
		}

		var titles = SmartCollectionCatalog.CollapsedOf(index);
		var played = LineupData.PlayedOf(titles, index.SeriesPlays);
		var scores = silo.Ratings?.Scores ?? new Dictionary<Guid, int>();
		var ratedAt = silo.Ratings?.At ?? new Dictionary<Guid, DateTimeOffset>();

		// a title's rating: its own id's, else any copy's (every copy shares it)
		(int Rating, DateTimeOffset? At)? Rated(Guid id)
		{
			foreach (var copy in titles.CopyIds(id).Prepend(id))
			{
				if (scores.TryGetValue(copy, out var rating))
				{
					return (rating, ratedAt.TryGetValue(copy, out var at) ? at : null);
				}
			}

			return null;
		}

		var anchors = new Dictionary<Guid, (DateTimeOffset? When, bool Liked)>();
		foreach (var (id, when) in played)
		{
			switch (Rated(id))
			{
				case { Rating: <= RatedTitles.DislikedTo }:
					continue; // disliked: never asked "because you watched" of it
				case { Rating: >= RatedTitles.LikedFrom, At: var at }:
					anchors[id] = (at is { } rated && (when is null || rated > when) ? rated : when, true);
					break;
				default:
					anchors[id] = (when, false);
					break;
			}
		}

		foreach (var id in scores.Where(x => x.Value >= RatedTitles.LikedFrom).Select(x => x.Key))
		{
			// liked, never played: an anchor too (by the title, once for its copies)
			if (titles.TitleOf(id) is { } title && !anchors.ContainsKey(title.Id) && Rated(title.Id) is { Rating: >= RatedTitles.LikedFrom, At: var at })
			{
				anchors[title.Id] = (at, true);
			}
		}

		return [.. anchors
			.Where(x => silo.Facts.TryGetValue(x.Key, out var f) && f.ContentId.Length > 0 && titles.TitleOf(x.Key) is not null)
			.Select(x => (Id: x.Key, x.Value.When, x.Value.Liked, Title: titles.TitleOf(x.Key)!))
			.OrderByDescending(x => Anchors.AnchoredSlots.Lately(x.When, now) && (x.Liked || Anchors.AnchoredSlots.AnchorsMoreLike(x.Title, titles, index.SeriesPlays)))
			.ThenBy(x => x.When is null)
			.ThenByDescending(x => x.When ?? DateTimeOffset.MinValue)
			.ThenBy(x => x.Id)
			.Take(AnchorsMost)
			.Select(x => x.Id)];
	}

	/// <summary>
	/// The read: its recommendations laid over what the index had (<see cref="SiloIndex.Recs"/>), whether it finished, and why not.
	/// <see cref="SiloRecs.TriedAt"/> is when it began, done or not; <see cref="SiloRecs.ReadAt"/> only when it finished.
	/// </summary>
	public async Task<(SiloRecs Recs, bool Complete, string Why)> ReadAsync(IndexSnapshot index, IReadOnlyList<Guid> anchors, CancellationToken cancellationToken)
	{
		var began = time.GetUtcNow();
		var watch = Stopwatch.StartNew();
		var silo = index.Silo ?? SiloIndex.Empty;
		var had = silo.Recs ?? SiloRecs.Empty;
		var map = new SiloIdMap(index.Entries);
		var why = "";

		// the "For you" rows: one request
		IReadOnlyList<SiloTasteRow>? rows = null;
		var (doc, missing) = await Ask($"/api/v2/recommendations/for-you/rows?limit={CardsMost}", cancellationToken).ConfigureAwait(false);
		using (doc)
		{
			rows = missing ? [] : doc is null ? null : Rows(doc.RootElement, map);
			why = rows is null ? "the For you rows couldn't be read" : why;
		}

		// each anchor's because-watched and similar, by its content id
		var likes = new Dictionary<Guid, SiloLikes>(had.Likes);
		var asked = 0;
		foreach (var anchor in anchors)
		{
			if (why.Length > 0 || !silo.Facts.TryGetValue(anchor, out var facts) || facts.ContentId.Length == 0)
			{
				continue;
			}

			var id = Uri.EscapeDataString(facts.ContentId);
			var because = await Cards($"/api/v2/recommendations/because-watched/{id}?limit={CardsMost}", map, anchor, cancellationToken).ConfigureAwait(false);
			var similar = because is null ? null : await Cards($"/api/v2/recommendations/similar/{id}?limit={CardsMost}", map, anchor, cancellationToken).ConfigureAwait(false);
			if (because is null || similar is null)
			{
				why = "an anchor's cards couldn't be read";
				break;
			}

			likes[anchor] = new SiloLikes { Because = because, Similar = similar, AskedAt = began };
			asked++;
		}

		// the anchors asked now replace the rest: an anchor no longer among them goes (its title played long ago)
		if (why.Length == 0)
		{
			foreach (var gone in likes.Keys.Where(x => !anchors.Contains(x)).ToList())
			{
				likes.Remove(gone);
			}
		}

		// Not interested: whether the profile may mark, then its marks
		bool? may = had.MayMarkNotInterested;
		IReadOnlyList<Guid>? marks = null;
		if (why.Length == 0)
		{
			var (capability, none) = await Ask("/api/v2/capabilities/not-interested", cancellationToken).ConfigureAwait(false);
			using (capability)
			{
				may = none ? false : capability is null ? may : Text(capability.RootElement, "state") == "available" && Flag(capability.RootElement, "allowed");
				why = capability is null && !none ? "Not interested couldn't be read" : why;
			}

			if (why.Length == 0)
			{
				marks = may == true ? await NotInterested(map, cancellationToken).ConfigureAwait(false) : [];
				why = marks is null ? "the Not interested marks couldn't be read" : why;
			}
		}

		var complete = why.Length == 0;
		var recs = had with
		{
			TriedAt = began,
			ReadAt = complete ? began : had.ReadAt,
			Rows = rows ?? had.Rows,
			Likes = likes,
			NotInterested = marks ?? had.NotInterested,
			MayMarkNotInterested = may,
		};
		log?.LogInformation("Library index: Silo's recommendations{Part}: {Rows} For you rows ({Cards} titles tied), {Anchors} played titles asked about, {Marks} marked Not interested, {Requests} requests, {Seconds:0.0} s",
			complete ? "" : " (stopped: " + why + ")", recs.Rows.Count, recs.Rows.Sum(x => x.Titles.Length), asked, recs.NotInterested.Count, Requests, watch.Elapsed.TotalSeconds);
		return (recs, complete, why);
	}

	/// <summary>
	/// Nixie 1.12 (silo, B4; the review's 4): a read of the profile's ratings on its own (<see cref="SiloIndex.Ratings"/>), whatever More like
	/// and For fans of say: one cursor-paged read of <c>GET /api/v2/ratings</c> (<see cref="Ratings"/>) laid over what the index had.
	/// <see cref="SiloRatings.TriedAt"/> is when it began, done or not; <see cref="SiloRatings.ReadAt"/> only when it finished. Construct it
	/// with no <see cref="Wanted"/> of its own: the ratings are read while the native session is the profile's.
	/// </summary>
	public async Task<(SiloRatings Ratings, bool Complete)> RatingsAsync(IndexSnapshot index, CancellationToken cancellationToken)
	{
		var began = time.GetUtcNow();
		var watch = Stopwatch.StartNew();
		var silo = index.Silo ?? SiloIndex.Empty;
		var had = silo.Ratings ?? SiloRatings.Empty;
		var read = await Ratings(silo, new SiloIdMap(index.Entries), cancellationToken).ConfigureAwait(false);
		var ratings = had with
		{
			TriedAt = began,
			ReadAt = read is null ? had.ReadAt : began,
			Scores = read?.Scores ?? had.Scores,
			At = read?.At ?? had.At,
		};
		log?.LogInformation("Library index: Silo's ratings{Part}: {Rated} titles rated, {Requests} requests, {Seconds:0.0} s",
			read is null ? " (stopped: the ratings couldn't be read)" : "", ratings.Scores.Count, Requests, watch.Elapsed.TotalSeconds);
		return (ratings, read is not null);
	}

	/// <summary>
	/// Nixie 1.12 (silo, B4): the profile's ratings (<c>GET /api/v2/ratings</c>, page by page, at most <see cref="RatingsPagesMost"/>), each tied
	/// to the index's titles (every copy) by its content id: the native facts' own first, else its provider id. Null when a page couldn't be
	/// read; none for a 404 (a server without them) or a 403. The 1.12 review (Minor): the list read on this local day when there is one
	/// (<see cref="RatingsDay"/>: the Journal's at sign-in, with Nixie's own changes since), or the Journal's read under way; what is read here
	/// is kept for the day for the Journal (never a 404's or a 403's "none").
	/// </summary>
	private async Task<(IReadOnlyDictionary<Guid, int> Scores, IReadOnlyDictionary<Guid, DateTimeOffset> At)?> Ratings(SiloIndex silo, SiloIdMap map, CancellationToken cancellationToken)
	{
		var byContent = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
		foreach (var (id, facts) in silo.Facts)
		{
			if (facts.ContentId.Length > 0)
			{
				if (!byContent.TryGetValue(facts.ContentId, out var ids))
				{
					byContent[facts.ContentId] = ids = [];
				}

				ids.Add(id);
			}
		}

		SiloRatingsList? none = null;
		async Task<SiloRatingsList?> Read(CancellationToken ct)
		{
			var (list, missing) = await RatingsList(ct).ConfigureAwait(false);
			if (missing)
			{
				none = list; // what came before a 404 or a 403: used here, never kept for the Journal (it would take it as Silo's whole list)
				return null;
			}

			return list;
		}

		var read = RatingsDay is { } day
			? await day.GetAsync(RatingsKey, Read, fresh: false, RatingsStillSame, cancellationToken).ConfigureAwait(false)
			: await Read(cancellationToken).ConfigureAwait(false);
		if ((read ?? none) is not { } list)
		{
			return null;
		}

		var ratings = new Dictionary<Guid, int>();
		var ratedAt = new Dictionary<Guid, DateTimeOffset>();
		foreach (var entry in list.Items)
		{
			IReadOnlyList<Guid> ids = byContent.TryGetValue(entry.ContentId, out var own) ? own
				: map.Find(entry.ContentId.StartsWith("series-", StringComparison.Ordinal) ? IndexKind.Series : IndexKind.Movie, null, null, null, entry.ContentId);
			foreach (var id in ids)
			{
				if (ratings.TryAdd(id, entry.Rating) && entry.RatedAt is { } set) // the list is newest first: a title's latest score
				{
					ratedAt[id] = set;
				}
			}
		}

		return (ratings, ratedAt);
	}

	// 1.12 review (Minor)
	/// <summary>The profile's ratings list shared with the Journal, read once a local day (the app's Silo client's); null: this read's own.</summary>
	internal SiloRatingsDay? RatingsDay { get; init; }

	/// <summary>The profile's key in <see cref="RatingsDay"/> (the index's: <see cref="HomeCache.FileKey"/>).</summary>
	internal string RatingsKey { get; init; } = "";

	/// <summary>Whether what this read brought is still the profile's (not kept for the day otherwise).</summary>
	internal Func<bool>? RatingsStillSame { get; init; }

	// the list, page by page: null when a page couldn't be read; Missing for a 404 or a 403 (with what came before it)
	private async Task<(SiloRatingsList? List, bool Missing)> RatingsList(CancellationToken cancellationToken)
	{
		var began = time.GetUtcNow();
		var entries = new List<SiloRatingEntry>();
		string? cursor = null;
		for (var page = 0; page < RatingsPagesMost; page++)
		{
			var (doc, missing) = await Ask($"/api/v2/ratings?limit={Services.SiloClient.RatingsPage}" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), cancellationToken).ConfigureAwait(false);
			using (doc)
			{
				if (missing)
				{
					return (new SiloRatingsList(entries, Whole: false, began), true);
				}

				if (doc is null)
				{
					return (null, false);
				}

				if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
				{
					foreach (var item in items.EnumerateArray())
					{
						if (SiloRatingEntry.Of(item) is { } entry)
						{
							entries.Add(entry);
						}
					}
				}

				cursor = doc.RootElement.TryGetProperty("page", out var p) && p.ValueKind == JsonValueKind.Object && Flag(p, "has_more") && Text(p, "next_cursor") is { Length: > 0 } next ? next : null;
			}

			if (cursor is null)
			{
				return (new SiloRatingsList(entries, Whole: true, began), false);
			}
		}

		return (new SiloRatingsList(entries, Whole: false, began), false);
	}
	// end 1.12 review

	// a card list's titles (the index's ids, tied by provider ids, the anchor itself left out); null when it couldn't be read; a 404 is none
	private async Task<Guid[]?> Cards(string path, SiloIdMap map, Guid anchor, CancellationToken cancellationToken)
	{
		var (doc, missing) = await Ask(path, cancellationToken).ConfigureAwait(false);
		using (doc)
		{
			if (missing)
			{
				return [];
			}

			if (doc is null)
			{
				return null;
			}

			return [.. Tied(doc.RootElement, map).Where(x => x != anchor)];
		}
	}

	// the Not interested marks, page by page; null when a page couldn't be read
	private async Task<IReadOnlyList<Guid>?> NotInterested(SiloIdMap map, CancellationToken cancellationToken)
	{
		var marks = new List<Guid>();
		string? cursor = null;
		for (var page = 0; page < NotInterestedPagesMost; page++)
		{
			var (doc, missing) = await Ask("/api/v2/not-interested?limit=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), cancellationToken).ConfigureAwait(false);
			using (doc)
			{
				if (missing)
				{
					return marks;
				}

				if (doc is null)
				{
					return null;
				}

				foreach (var id in Tied(doc.RootElement, map, allCopies: true))
				{
					if (!marks.Contains(id))
					{
						marks.Add(id);
					}
				}

				cursor = doc.RootElement.TryGetProperty("page", out var p) && p.ValueKind == JsonValueKind.Object && Flag(p, "has_more") && Text(p, "next_cursor") is { Length: > 0 } next ? next : null;
			}

			if (cursor is null)
			{
				break;
			}
		}

		return marks;
	}

	// the rows of a RecommendationRowCollection: the taste clusters (type "cluster"; a row with no type is taken as one), their cards tied
	private static List<SiloTasteRow> Rows(JsonElement root, SiloIdMap map)
	{
		var rows = new List<SiloTasteRow>();
		if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			return rows;
		}

		var at = 0;
		foreach (var row in items.EnumerateArray())
		{
			at++;
			if (row.ValueKind != JsonValueKind.Object || Text(row, "type") is { } type && type != "cluster")
			{
				continue;
			}

			var titles = Tied(row, map).ToArray();
			if (titles.Length > 0)
			{
				rows.Add(new SiloTasteRow { Key = Text(row, "key") ?? at.ToString(CultureInfo.InvariantCulture), Label = Text(row, "title"), Titles = titles });
			}
		}

		return rows;
	}

	// the index titles an "items" array's cards tie to, in their order, each once: the first copy of each (every copy with allCopies)
	private static IEnumerable<Guid> Tied(JsonElement root, SiloIdMap map, bool allCopies = false)
	{
		if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			yield break;
		}

		var seen = new HashSet<Guid>();
		foreach (var item in items.EnumerateArray())
		{
			if (SiloCatalogRead.Card(item) is not { Type: { } kind } card)
			{
				continue;
			}

			var ids = map.Find(kind, card.Tmdb, card.Tvdb, card.Imdb, card.ContentId);
			foreach (var id in allCopies ? ids : ids.Take(1))
			{
				if (seen.Add(id))
				{
					yield return id;
				}
			}
		}
	}

	// one request, tried again after a pause (the budget waits out a busy server's); (null, false) when every try failed, the session
	// was refused or the read is no longer wanted; (null, true) for a 404 (none)
	private async Task<(JsonDocument? Doc, bool Missing)> Ask(string path, CancellationToken cancellationToken)
	{
		for (var tried = 1; ; tried++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!Wanted() || budget.Spent)
			{
				return (null, false);
			}

			try
			{
				Requests++;
				return (await get(path, cancellationToken).ConfigureAwait(false), false);
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Other && ex.Status is 403 or 404)
			{
				// none: an id Silo doesn't know, a route it doesn't serve, or one the profile may not use (asked again on another day, not
				// at each half hour)
				return (null, true);
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Refused || ex.Failure == SiloFailure.Other && ex.Status is 400 or 422)
			{
				log?.LogInformation("Library index: Silo refused a recommendations read ({Status} {Code}): the read stops", ex.Status, ex.Code ?? "");
				return (null, false);
			}
			catch (SiloException ex) when (tried < SiloCatalogRead.Tries)
			{
				log?.LogInformation("Library index: a recommendations read didn't come ({Failure} {Status}), try {Try} of {Tries}", ex.Failure, ex.Status, tried, SiloCatalogRead.Tries);
				if (ex.Failure != SiloFailure.Busy)
				{
					await Pause(TimeSpan.FromSeconds(tried), cancellationToken).ConfigureAwait(false);
				}
			}
			catch (SiloException ex)
			{
				log?.LogInformation("Library index: a recommendations read didn't come after {Tries} tries ({Failure} {Status})", SiloCatalogRead.Tries, ex.Failure, ex.Status);
				return (null, false);
			}
		}
	}

	private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static bool Flag(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>
/// Nixie 1.10 (silo, B2; the review's Minor 4 and its nit): the titles marked Not interested on Silo, by every copy's id, and Made by Nixie's
/// collections without them: every kind the pages publish (the categories, More like and the taste clusters leave them out as they choose
/// their titles; the others, Acclaimed, More from, the Spotlight, Next in, Under 90 minutes, In season, the keywords, the franchises and
/// Trending, here), so This week and Home's rows, made of them, are without them too. A server that isn't Silo has none.
/// </summary>
public static class NotInterestedTitles
{
	private static readonly IReadOnlySet<Guid> s_none = new HashSet<Guid>();
	private static readonly ConditionalWeakTable<IndexSnapshot, IReadOnlySet<Guid>> s_ids = new();

	/// <summary>Every id (each copy's) of the titles <paramref name="index"/> marks Not interested; empty for none. Made once an index.</summary>
	public static IReadOnlySet<Guid> Of(IndexSnapshot index)
	{
		if (index.Silo?.Recs is not { NotInterested.Count: > 0 } recs)
		{
			return s_none;
		}

		return s_ids.GetValue(index, x =>
		{
			var titles = SmartCollectionCatalog.CollapsedOf(x);
			var ids = new HashSet<Guid>();
			foreach (var id in recs.NotInterested)
			{
				foreach (var copy in CopiesOf(titles, id))
				{
					ids.Add(copy);
				}
			}

			return ids;
		});
	}

	/// <summary>The ids of the title <paramref name="id"/> is (copies are one title): its own first, then the others'.</summary>
	public static IReadOnlyList<Guid> CopiesOf(IndexSnapshot index, Guid id) => CopiesOf(SmartCollectionCatalog.CollapsedOf(index), id);

	private static readonly ConditionalWeakTable<IndexSnapshot, IReadOnlySet<Guid>> s_left = new();

	/// <summary>
	/// Nixie 1.12 (silo, B4): every id Made by Nixie leaves out: the titles marked Not interested (<see cref="Of"/>) and those rated low
	/// (<see cref="RatedTitles.Disliked"/>), each copy. Made once an index.
	/// </summary>
	public static IReadOnlySet<Guid> LeftOut(IndexSnapshot index)
	{
		var marked = Of(index);
		var disliked = RatedTitles.Disliked(index);
		if (disliked.Count == 0)
		{
			return marked;
		}

		return s_left.GetValue(index, _ => marked.Concat(disliked).ToHashSet());
	}

	private static List<Guid> CopiesOf(CanonicalTitles titles, Guid id)
	{
		List<Guid> ids = [id];
		if (titles.TitleOf(id) is { } title)
		{
			foreach (var copy in titles.CopyIds(title.Id).Append(title.Id))
			{
				if (!ids.Contains(copy))
				{
					ids.Add(copy);
				}
			}
		}

		return ids;
	}

	/// <summary>
	/// <paramref name="collections"/> without the titles <paramref name="index"/> marks Not interested (none left: the collection goes). Nixie
	/// 1.12 (silo, B4): nor those the profile rated low (<see cref="RatedTitles.Disliked"/>).
	/// </summary>
	public static IReadOnlyList<SmartCollection> Without(IReadOnlyList<SmartCollection> collections, IndexSnapshot index)
	{
		var ids = LeftOut(index);
		if (ids.Count == 0)
		{
			return collections;
		}

		var titles = SmartCollectionCatalog.CollapsedOf(index);
		return [.. collections.Select(x => Without(x, ids, titles)).Where(x => x.ItemIds.Count > 0)];
	}

	/// <summary>One collection without <paramref name="ids"/>: its titles, its cover and its reason's count (the same collection when it has none of them).</summary>
	internal static SmartCollection Without(SmartCollection collection, IReadOnlySet<Guid> ids, CanonicalTitles titles)
	{
		if (!collection.ItemIds.Any(ids.Contains))
		{
			return collection;
		}

		var kept = collection.ItemIds.Where(x => !ids.Contains(x)).ToList();
		var removed = collection.ItemIds.Count - kept.Count;
		var unwatched = collection.ItemIds.Count(x => ids.Contains(x) && titles.TitleOf(x) is not { Played: true });
		var entries = kept.Select(titles.TitleOf).OfType<IndexEntry>().ToList();
		return collection with
		{
			ItemIds = kept,
			Cover = [.. entries.Where(x => x.PrimaryTag is not null).Concat(entries.Where(x => x.PrimaryTag is null)).Take(4)],
			Reason = collection.Reason is { } reason ? reason with { Count = Less(reason.Count, removed, unwatched) } : null,
		};
	}

	private static ReasonCount Less(ReasonCount count, int removed, int unwatched) => count.Form == ReasonCountForm.Watched
		? count with { Whole = Math.Max(0, count.Whole - removed) }
		: count with { Count = Math.Max(0, count.Count - removed), Unwatched = count.Unwatched is { } left ? Math.Max(0, left - unwatched) : null };
}

/// <summary>
/// Nixie 1.10 (silo, B2): what the builders read of <see cref="SiloRecs"/>, as titles (copies are one, <see cref="CanonicalTitles"/>): an
/// anchor's Silo cards and the titles marked Not interested. Made once a build context; empty for an index that has none (a server that
/// isn't Silo, or one whose recommendations weren't read: today's Nixie-only rows).
/// </summary>
internal static class SiloSuggestions
{
	private sealed class Made(BuildContext context)
	{
		public SiloRecs? Recs { get; } = context.Index.Silo?.Recs;

		public Lazy<HashSet<Guid>> NotInterested { get; } = new(() =>
		{
			var set = new HashSet<Guid>();
			// 1.12 (silo, B4): a title rated low is left out as one marked Not interested is
			foreach (var id in (context.Index.Silo?.Recs?.NotInterested ?? []).Concat(RatedTitles.Disliked(context.Index)))
			{
				if (context.Titles.TitleOf(id) is { } title)
				{
					set.Add(title.Id);
				}
			}

			return set;
		});
	}

	private static readonly ConditionalWeakTable<BuildContext, Made> s_made = new();

	private static Made Of(BuildContext context) => s_made.GetValue(context, x => new Made(x));

	/// <summary>Whether the index has Silo's recommendations.</summary>
	public static bool Any(BuildContext context) => Of(context).Recs is { } recs && (recs.Rows.Count > 0 || recs.Likes.Count > 0);

	/// <summary>
	/// The titles (canonical ids) marked Not interested on Silo, and (1.12, B4) those the profile rated low: Made by Nixie's suggestions leave
	/// them out.
	/// </summary>
	public static IReadOnlySet<Guid> NotInterested(BuildContext context) => Of(context).NotInterested.Value;

	/// <summary>The "For you" rows.</summary>
	public static IReadOnlyList<SiloTasteRow> Rows(BuildContext context) => Of(context).Recs?.Rows ?? [];

	/// <summary>
	/// <paramref name="anchor"/>'s Silo cards as titles, each once, with how strongly Silo backs it: 2 when both lists hold it, else 1, and
	/// its best place in them (0 first); none when Silo was not asked about it.
	/// </summary>
	public static IReadOnlyList<(IndexEntry Title, int Lists, int Place)> LikesOf(BuildContext context, IndexEntry anchor)
	{
		if (Of(context).Recs is not { } recs)
		{
			return [];
		}

		SiloLikes? likes = null;
		foreach (var id in context.Titles.CopyIds(anchor.Id).DefaultIfEmpty(anchor.Id))
		{
			if (recs.Likes.TryGetValue(id, out likes))
			{
				break;
			}
		}

		if (likes is null)
		{
			return [];
		}

		var found = new Dictionary<Guid, (IndexEntry Title, int Lists, int Place)>();
		foreach (var list in new[] { likes.Because, likes.Similar })
		{
			var inThis = new HashSet<Guid>();
			for (var i = 0; i < list.Length; i++)
			{
				if (context.Titles.TitleOf(list[i]) is not { } title || title.Id == anchor.Id || !inThis.Add(title.Id))
				{
					continue;
				}

				found[title.Id] = found.TryGetValue(title.Id, out var was) ? (title, was.Lists + 1, Math.Min(was.Place, i)) : (title, 1, i);
			}
		}

		return [.. found.Values.OrderByDescending(x => x.Lists).ThenBy(x => x.Place).ThenBy(x => x.Title.Id)];
	}
}
