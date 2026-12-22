using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.10 (silo, B1): one read of Silo's native catalog into the index (<see cref="SiloIndex"/>), through the kept native session
/// (<see cref="SiloSessions.GetAsync"/>: refreshed quietly, the profile's headers sent).
/// <list type="bullet">
/// <item><see cref="WholeAsync"/>: every film and show (<c>GET /api/v2/catalog?type=video</c>, 200 a page, newest first, by the cursor
/// Silo gives: one page at a time). At most once a day per server and user (<see cref="LibraryIndex"/> decides).</item>
/// <item><see cref="DeltaAsync"/>: what changed. Silo's API has no change feed for the catalog (no "changed since" in its OpenAPI), so the
/// cheapest safe read is the titles added since the last read, newest first (<c>sort=-added_at</c>) down to the newest one the index had
/// (less <see cref="DeltaMargin"/>), at most <see cref="DeltaPagesMost"/> pages. A title whose keywords or scores change in place waits for
/// the day's whole read (at most a day).</item>
/// <item><see cref="BoxSetsAsync"/>: films' box sets (<c>/catalog/items/{id}/box-set</c>), which no list carries: at most
/// <see cref="BoxSetLookupsPerDay"/> a day, the films played first, each answer naming all its films at once; none when Silo says box sets
/// are off in every library the profile sees (<c>GET /api/v2/user/libraries</c>, <c>box_sets_enabled</c>).</item>
/// </list>
/// The account's one request budget (<see cref="SiloBudget"/>) holds every request: a pause asked of either side waits, and a read stops
/// for the hour once the account's reads pass <see cref="SiloBudget.HourlyMost"/>. What came before a read stopped is kept.
/// </summary>
internal sealed class SiloCatalogRead(Func<string, CancellationToken, Task<JsonDocument>> get, SiloBudget budget, TimeProvider time, ILogger? log)
{
	/// <summary>The most Silo gives a page (listCatalogItems' limit).</summary>
	public const int PageSize = 200;

	/// <summary>A whole read's most pages: 400,000 titles.</summary>
	public const int WholePagesMost = 2000;

	/// <summary>A read of what changed: at most this many pages of titles added since (more: the day's whole read brings them).</summary>
	public const int DeltaPagesMost = 10;

	/// <summary>A read of what changed reads down to this long before the newest title the index had (titles saved out of order).</summary>
	public static readonly TimeSpan DeltaMargin = TimeSpan.FromHours(6);

	/// <summary>Films whose box set is asked a day (the films played first).</summary>
	public const int BoxSetLookupsPerDay = 300;

	/// <summary>A film whose box set was asked is asked again after this.</summary>
	public static readonly TimeSpan BoxSetAskedFor = TimeSpan.FromDays(30);

	/// <summary>Tries of one request (a busy server's pause waited out, else a short pause) before the read stops.</summary>
	public const int Tries = 3;

	/// <summary>The requests this read made (every try).</summary>
	public int Requests { get; private set; }

	/// <summary>How a short pause between tries is waited (tests shorten it).</summary>
	internal Func<TimeSpan, CancellationToken, Task> Pause { get; init; } = Task.Delay;

	/// <summary>
	/// Every film and show of the native catalog, tied to the index's titles (<see cref="SiloIdMap"/>): the facts replace the index's
	/// (box sets kept, which no list carries). Stopped part way (a page failed every try, the hour's budget spent): what came, laid over
	/// what the index had, with the whole read's time unchanged, and why.
	/// </summary>
	public async Task<(SiloIndex Silo, bool Complete, string Why, int Changed)> WholeAsync(IndexSnapshot index, CancellationToken cancellationToken)
	{
		var began = time.GetUtcNow();
		var watch = Stopwatch.StartNew();
		var had = index.Silo ?? SiloIndex.Empty;
		var map = new SiloIdMap(index.Entries);
		var facts = new Dictionary<Guid, SiloFacts>(Math.Max(16, had.Facts.Count));
		var newest = default(DateTimeOffset);
		var seen = 0;
		var untied = 0;
		var bare = 0; // 1.22: the cards with no keyword (KeepKnown)
		string? cursor = null;
		string why = "";
		var complete = false;
		for (var page = 0; page < WholePagesMost; page++)
		{
			if (budget.Spent)
			{
				why = $"the account's reads this hour passed {SiloBudget.HourlyMost}";
				break;
			}

			// the review's Minor 7: the count only with the first page (the log's); the pages after it skip it (Silo's own work)
			var path = $"/api/v2/catalog?type=video&limit={PageSize}&sort=-added_at" + (cursor is null ? "" : "&skip_total=true&cursor=" + Uri.EscapeDataString(cursor));
			var (doc, _) = await Ask(path, cancellationToken).ConfigureAwait(false);
			using var _1 = doc;
			if (doc is null)
			{
				why = $"page {page + 1} couldn't be read";
				break;
			}

			var (items, next) = Page(doc.RootElement);
			foreach (var item in items)
			{
				seen++;
				bare += item.Facts.KeywordCount == 0 ? 1 : 0;
				if (item.Added is { } added && added > newest)
				{
					newest = added; // the catalog's newest, tied or not: what the next read of what changed reads down to
				}

				if (Facts(item, map, had) is not { } tied)
				{
					untied += item.Type is IndexKind ? 1 : 0;
					continue;
				}

				foreach (var id in tied.Ids)
				{
					facts.TryAdd(id, tied.Facts); // two cards tied to one title (the same TMDb id twice): the newest's
				}
			}

			if (next is null)
			{
				complete = true;
				break;
			}

			cursor = next;
		}

		if (!complete && why.Length == 0)
		{
			why = $"more than {WholePagesMost} pages";
		}

		facts = new Dictionary<Guid, SiloFacts>(SummaryKeywords.KeepKnown(had with { Facts = facts }, had, (seen, bare)).Facts); // 1.22: a server that stopped sending keywords takes none away
		log?.LogInformation("Library index: Silo's catalog read whole{Part}: {Seen} titles, {Tied} index titles with its facts, {Untied} tied to none, {Requests} requests, {Seconds:0.0} s",
			complete ? "" : " (stopped: " + why + ")", seen, facts.Count, untied, Requests, watch.Elapsed.TotalSeconds);
		if (complete)
		{
			return (had with
			{
				Facts = facts,
				WholeAt = began,
				DeltaAt = began,
				NewestAdded = newest == default ? had.NewestAdded : newest,
				Untied = untied,
				WholeDue = false,
				DeltaTriedAt = began,
			}, true, "", facts.Count);
		}

		if (facts.Count == 0)
		{
			return (had, false, why, 0); // nothing came: the index's as it was
		}

		// what came is kept, over what the index had; the whole read's time stays (the next one comes after the day)
		var merged = new Dictionary<Guid, SiloFacts>(had.Facts);
		foreach (var (id, f) in facts)
		{
			merged[id] = f;
		}

		return (had with { Facts = merged }, false, why, facts.Count); // its newest stays: what came isn't all that was added
	}

	/// <summary>
	/// The titles added to the native catalog since the index's newest (less <see cref="DeltaMargin"/>), newest first, at most
	/// <see cref="DeltaPagesMost"/> pages: their facts, laid into the index's. Complete when it read down to the index's newest.
	/// </summary>
	public async Task<(SiloIndex Silo, bool Complete, string Why, int Changed)> DeltaAsync(IndexSnapshot index, CancellationToken cancellationToken)
	{
		var began = time.GetUtcNow();
		var watch = Stopwatch.StartNew();
		var had = index.Silo ?? SiloIndex.Empty;
		var down = had.NewestAdded == default ? (DateTimeOffset?)null : had.NewestAdded - DeltaMargin;
		var map = new SiloIdMap(index.Entries);
		var facts = new Dictionary<Guid, SiloFacts>(had.Facts);
		var newest = had.NewestAdded;
		var changed = 0;
		var read = new HashSet<Guid>();
		var (cards, bare) = (0, 0); // 1.22: the cards read, and those with no keyword (KeepKnown)
		string? cursor = null;
		var why = "";
		var complete = false;
		for (var page = 0; page < DeltaPagesMost && !complete; page++)
		{
			if (budget.Spent)
			{
				why = $"the account's reads this hour passed {SiloBudget.HourlyMost}";
				break;
			}

			var path = $"/api/v2/catalog?type=video&limit={PageSize}&sort=-added_at&skip_total=true" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
			var (doc, _) = await Ask(path, cancellationToken).ConfigureAwait(false);
			using var _1 = doc;
			if (doc is null)
			{
				why = $"page {page + 1} couldn't be read";
				break;
			}

			var (items, next) = Page(doc.RootElement);
			foreach (var item in items)
			{
				if (down is { } floor && item.Added is { } added && added < floor)
				{
					complete = true; // older than what the index had: what follows is older still
					break;
				}

				if (item.Added is { } at && at > newest)
				{
					newest = at;
				}

				cards++;
				bare += item.Facts.KeywordCount == 0 ? 1 : 0;

				if (Facts(item, map, had) is { } tied)
				{
					foreach (var id in tied.Ids)
					{
						if (!read.Add(id))
						{
							continue; // two cards tied to one title: the newest's
						}

						if (!facts.TryGetValue(id, out var was) || !was.Same(tied.Facts))
						{
							facts[id] = tied.Facts;
							changed++;
						}
					}
				}
			}

			if (next is null)
			{
				complete = true;
			}

			cursor = next;
		}

		// 1.22: a server that stopped sending keywords takes none away; a title whose facts are then as they were hasn't changed
		if (SummaryKeywords.KeepKnown(had with { Facts = facts }, had, (cards, bare)).Facts is var known && !ReferenceEquals(known, facts))
		{
			changed -= facts.Count(x => had.Facts.TryGetValue(x.Key, out var was) && !ReferenceEquals(was, x.Value) && ReferenceEquals(known[x.Key], was));
			facts = new Dictionary<Guid, SiloFacts>(known);
		}

		// the review's Major 2: more added since than its pages read (none failed): the whole read comes forward (WholeDue), not one read
		// of what was added after another at each visit
		var tooMany = !complete && why.Length == 0;
		if (tooMany)
		{
			why = $"more titles added since than {DeltaPagesMost} pages: the whole read comes forward";
		}

		log?.LogInformation("Library index: Silo's catalog, the titles added since: {Changed} index titles with new facts, {Requests} requests, {Seconds:0.0} s{Why}",
			changed, Requests, watch.Elapsed.TotalSeconds, complete ? "" : " (" + why + ")");
		// DeltaTriedAt: when this one began, done or not (the next waits NativeDeltaEvery from it); DeltaAt and the newest only when done
		return (had with
		{
			Facts = facts,
			DeltaAt = complete ? began : had.DeltaAt,
			DeltaTriedAt = began,
			NewestAdded = complete ? newest : had.NewestAdded,
			WholeDue = had.WholeDue || tooMany,
		}, complete, why, changed);
	}

	/// <summary>
	/// The box sets of up to <see cref="BoxSetLookupsPerDay"/> films not asked lately (the played ones first, then favourites, then the
	/// best rated): each answer's box set (its TMDb collection id and name) on all of its films. Whether box sets are on is Silo's to say
	/// (<see cref="BoxSetsOn"/>): none asked when it says they are off in every library the profile sees. A run of films in no box set
	/// is what most libraries are (most films are in none): it never turns them off. 1.10's release candidate took 25 in a row as "off
	/// for a week" (<see cref="SiloIndex.BoxSetsOffUntil"/>, no longer read or set).
	/// </summary>
	public async Task<SiloIndex> BoxSetsAsync(IndexSnapshot index, SiloIndex silo, CancellationToken cancellationToken)
	{
		var now = time.GetUtcNow();
		var watch = Stopwatch.StartNew();
		var requestsBefore = Requests; // this step's own, in the log
		var (libraries, _) = await Ask("/api/v2/user/libraries", cancellationToken).ConfigureAwait(false);
		bool? on;
		using (libraries)
		{
			on = libraries is null ? null : BoxSetsOn(libraries.RootElement); // no answer (an older Silo, a refusal): not known, asked
		}

		if (on is false)
		{
			log?.LogInformation("Library index: Silo's box sets are off in every library this profile sees (box_sets_enabled): none asked, {Requests} request",
				Requests - requestsBefore);
			return silo.BoxSetsOffUntil is null ? silo : silo with { BoxSetsOffUntil = null };
		}

		var map = new SiloIdMap(index.Entries);
		var facts = new Dictionary<Guid, SiloFacts>(silo.Facts);
		// the review's nit: only the films the index has, asked within the month, are kept
		var present = index.Entries.Select(x => x.Id).ToHashSet();
		var asked = silo.BoxSetAsked.Where(x => present.Contains(x.Key) && now - x.Value < BoxSetAskedFor && x.Value <= now).ToDictionary(x => x.Key, x => x.Value);
		var names = new Dictionary<string, string>(silo.BoxSetNames, StringComparer.Ordinal);
		var films = index.Entries
			.Where(x => x is { Kind: IndexKind.Movie } && facts.TryGetValue(x.Id, out var f) && f.ContentId.Length > 0 && f.BoxSet is null
				&& !(asked.TryGetValue(x.Id, out var when) && now - when < BoxSetAskedFor && when <= now))
			.OrderByDescending(x => x.Played || x.PlayCount > 0 || x.LastPlayed is not null)
			.ThenByDescending(x => x.LastPlayed ?? DateTimeOffset.MinValue)
			.ThenByDescending(x => x.Favorite)
			.ThenByDescending(x => x.Rating ?? 0)
			.Take(BoxSetLookupsPerDay)
			.ToList();
		int lookups = 0, found = 0, unknown = 0;
		foreach (var film in films)
		{
			if (asked.ContainsKey(film.Id) && asked[film.Id] == now)
			{
				continue; // named by a box set asked earlier in this read
			}

			if (budget.Spent)
			{
				break;
			}

			lookups++;
			// getCatalogItemBoxSet: {id} is the movie's content id; the box set's id is its TMDb collection id
			var (doc, notFound) = await Ask($"/api/v2/catalog/items/{Uri.EscapeDataString(facts[film.Id].ContentId)}/box-set", cancellationToken, notFoundIsMissing: true).ConfigureAwait(false);
			using var _1 = doc;
			if (notFound)
			{
				// the review: a 404 is an id Silo doesn't know (missing, hidden, not a catalog title), not "in no box set": asked (not again
				// for a month), but no sign that box sets are off
				asked[film.Id] = now;
				unknown++;
				continue;
			}

			if (doc is null)
			{
				break; // refused, or no answer after its tries: the rest wait for the next day's read (nothing taken as "none")
			}

			asked[film.Id] = now;
			if (!doc.RootElement.TryGetProperty("box_set", out var set) || set.ValueKind != JsonValueKind.Object || Text(set, "id") is not { Length: > 0 } setId)
			{
				continue; // in no box set (most films): asked again in a month
			}

			found++;
			if (Text(set, "title") is { Length: > 0 } title)
			{
				names[setId] = title;
			}

			facts[film.Id] = facts[film.Id] with { BoxSet = setId };
			if (set.TryGetProperty("items", out var members) && members.ValueKind == JsonValueKind.Array)
			{
				foreach (var member in members.EnumerateArray())
				{
					if (Card(member) is not { Type: IndexKind.Movie } card)
					{
						continue;
					}

					foreach (var id in map.Find(IndexKind.Movie, card.Tmdb, card.Tvdb, card.Imdb, card.ContentId))
					{
						facts[id] = (facts.TryGetValue(id, out var f) ? f : new SiloFacts { ContentId = card.ContentId }) with { BoxSet = setId };
						asked[id] = now;
					}
				}
			}
		}

		log?.LogInformation("Library index: Silo's box sets: {Lookups} films asked, {Found} in a box set, {Unknown} ids Silo didn't know, {Sets} box sets known, {Requests} requests, {Seconds:0.0} s{Known}",
			lookups, found, unknown, names.Count, Requests - requestsBefore, watch.Elapsed.TotalSeconds, on is null ? " (whether box sets are on wasn't known: asked)" : "");
		return silo with { Facts = facts, BoxSetAsked = asked, BoxSetNames = names, BoxSetsOffUntil = null };
	}

	/// <summary>
	/// Whether Silo has box sets on for this profile: listUserLibraries' <c>box_sets_enabled</c>, a library's own setting (movie and mixed
	/// libraries). True when any library has them on; false when every library it lists says off (none listed: none to ask); null when
	/// the answer doesn't say (no <c>items</c>, a library without the flag): not known, so asked as before.
	/// </summary>
	internal static bool? BoxSetsOn(JsonElement root)
	{
		if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			return null;
		}

		var known = true;
		foreach (var library in items.EnumerateArray())
		{
			if (library.ValueKind != JsonValueKind.Object || !library.TryGetProperty("box_sets_enabled", out var enabled) || enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
			{
				known = false;
				continue;
			}

			if (enabled.ValueKind == JsonValueKind.True)
			{
				return true;
			}
		}

		return known ? false : null;
	}

	// one request, tried again after a busy server's pause (the budget waits it out) or a short one; null when every try failed or the
	// session ended (a 401 the refresh couldn't mend). With notFoundIsMissing, a 404 is said apart (NotFound): the id Silo doesn't know
	private async Task<(JsonDocument? Doc, bool NotFound)> Ask(string path, CancellationToken cancellationToken, bool notFoundIsMissing = false)
	{
		for (var tried = 1; ; tried++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			try
			{
				Requests++;
				return (await get(path, cancellationToken).ConfigureAwait(false), false);
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Other && ex.Status == 404 && notFoundIsMissing)
			{
				return (null, true);
			}
			catch (SiloException ex) when (ex.Failure == SiloFailure.Refused || ex.Failure == SiloFailure.Other && ex.Status is 403 or 404 or 422)
			{
				log?.LogInformation("Library index: Silo's catalog refused a read ({Status} {Code}): the read stops", ex.Status, ex.Code ?? "");
				return (null, false);
			}
			catch (SiloException ex) when (tried < Tries)
			{
				// busy (the budget holds every read for the pause asked), not reached, or a malformed answer: once more after a pause
				log?.LogInformation("Library index: Silo's catalog read didn't come ({Failure} {Status}), try {Try} of {Tries}", ex.Failure, ex.Status, tried, Tries);
				if (ex.Failure != SiloFailure.Busy)
				{
					await Pause(TimeSpan.FromSeconds(tried), cancellationToken).ConfigureAwait(false);
				}
			}
			catch (SiloException ex)
			{
				log?.LogInformation("Library index: Silo's catalog read didn't come after {Tries} tries ({Failure} {Status})", Tries, ex.Failure, ex.Status);
				return (null, false);
			}
		}
	}

	internal sealed record CardFacts(IndexKind? Type, string ContentId, string? Tmdb, string? Tvdb, string? Imdb, DateTimeOffset? Added, SiloFacts Facts);

	private static (List<CardFacts> Items, string? Next) Page(JsonElement root)
	{
		var items = new List<CardFacts>();
		if (root.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array)
		{
			foreach (var item in list.EnumerateArray())
			{
				if (Card(item) is { } card)
				{
					items.Add(card);
				}
			}
		}

		string? next = null;
		if (root.TryGetProperty("page", out var page) && page.ValueKind == JsonValueKind.Object && Flag(page, "has_more") && Text(page, "next_cursor") is { Length: > 0 } cursor)
		{
			next = cursor;
		}

		return (items, next);
	}

	// a catalog card's facts; null when it is not one (no content id)
	internal static CardFacts? Card(JsonElement item)
	{
		if (item.ValueKind != JsonValueKind.Object || Text(item, "content_id") is not { Length: > 0 } contentId)
		{
			return null;
		}

		IndexKind? type = Text(item, "type") switch
		{
			"movie" => IndexKind.Movie,
			"series" => IndexKind.Series,
			_ => null,
		};
		var keywords = Strings(item, "keywords");
		var facts = new SiloFacts
		{
			ContentId = contentId,
			Keywords = Intern(SmartCollections.Keywords.Kept(keywords)) is { Length: > 0 } kept ? kept : null,
			Guessed = keywords.Length == 0 && SummaryKeywords.Of(Text(item, "overview"), Strings(item, "genres")) is { Length: > 0 } said ? Intern(said) : null, // 1.22: a card with none: what its summary says
			KeywordCount = keywords.Length,
			Networks = Strings(item, "networks") is { Length: > 0 } networks ? networks : null,
			Critic = Score(item, "rating_rt_critic"),
			Audience = Score(item, "rating_rt_audience"),
			Tmdb = Rating(item, "rating_tmdb"),
			Imdb = Rating(item, "rating_imdb"),
			ContentRating = Text(item, "content_rating") is { Length: > 0 } rated ? rated : null,
			Runtime = item.TryGetProperty("runtime", out var runtime) && runtime.ValueKind == JsonValueKind.Number && runtime.TryGetInt32(out var minutes) && minutes > 0 ? minutes : null,
		};
		var added = Text(item, "added_at") is { } at && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : (DateTimeOffset?)null;
		return new CardFacts(type, contentId, Text(item, "tmdb_id"), Text(item, "tvdb_id"), Text(item, "imdb_id"), added, facts);
	}

	// a card's facts, for the index titles it ties to; null when it ties to none (or is no film or show). Its box set is the one the
	// index had for the first of them (no list carries it)
	private static (IReadOnlyList<Guid> Ids, SiloFacts Facts)? Facts(CardFacts card, SiloIdMap map, SiloIndex had)
	{
		if (card.Type is not { } kind || map.Find(kind, card.Tmdb, card.Tvdb, card.Imdb, card.ContentId) is not { Count: > 0 } ids)
		{
			return null;
		}

		var facts = card.Facts;
		foreach (var id in ids)
		{
			if (had.Facts.TryGetValue(id, out var before) && before.BoxSet is { } set)
			{
				facts = facts with { BoxSet = set };
				break;
			}
		}

		return (ids, facts);
	}

	// keywords are a few hundred words over many titles: one string each
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_words = new(StringComparer.Ordinal);

	private static string[] Intern(string[] words)
	{
		for (var i = 0; i < words.Length; i++)
		{
			words[i] = s_words.GetOrAdd(words[i], words[i]);
		}

		return words;
	}

	private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

	private static string[] Strings(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
			? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0)]
			: [];

	// a 0-100 score (an RT one); null for none or out of range (0 is a score: every review bad)
	private static float? Score(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && n is >= 0 and <= 100 ? (float)n : null; // the review's nit: an RT 0 is a real 0

	// a 0-10 rating; null for none (0 is "none" on some servers) or out of range
	private static double? Rating(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && n is > 0 and <= 10 ? Math.Round(n, 2) : null;
}
