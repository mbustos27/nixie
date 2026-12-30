using System.Text.Json;
using FluentFin.Core.Journal;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S3): the library index's 14 reads and the Journal's played episodes, on Silo's own API (docs\SILO-NATIVE.md "The
/// library index"). Each answers as <see cref="JellyfinClient"/>'s does: null (or empty) on a failure, <see cref="IndexRefusedException"/>
/// where the Jellyfin one throws it for a 401 or 403, and <see cref="IndexBusyException"/> from a busy page (429, 503). The reads, the
/// paging and the caps are <see cref="SiloIndexReads"/>'.
/// </summary>
public sealed partial class SiloClient : ISiloCardPictures, ISiloTitleCheck
{
	// ---- S3's seams: the session and the item mapper are S2's catalog session (BeginCatalog); tests give their own ----

	/// <summary>
	/// An authenticated read of Silo's own API as the signed-in profile (<c>/api/v2/...</c>): the catalog session's (S1 begins it), which
	/// refreshes, counts each request on the account's budget and waits out a short pause asked for once. "no_session" before one.
	/// </summary>
	internal Func<string, CancellationToken, Task<JsonDocument>> IndexTransport { get => field ??= SessionRead(); set; }

	/// <summary>A catalog card or a title's own page as the item the pages read, read in a library (its Guid) or none: S2's mapper.</summary>
	internal Func<JsonElement, Guid?, BaseItemDto?> IndexMap { get => field ??= SessionMap(); set; }

	/// <summary>
	/// The native id of a Guid of a kind (a library's, a title's content id): the catalog session's id map (a number or a packed id decodes
	/// from the Guid alone; the map knows the name-based rest). Ids are opaque: a library's isn't always a number.
	/// </summary>
	internal Func<Guid, SiloIdKind, string?> IndexNativeId { get => field ??= SessionIds(); set; }

	// the seams' defaults: the catalog session's reads, mapper and ids (S2's)
	private Func<string, CancellationToken, Task<JsonDocument>> SessionRead() => (path, cancellationToken) =>
		_catalog is { } session ? Read(session, path, cancellationToken) : throw new SiloException(SiloFailure.Refused, 0, code: "no_session");

	private Func<JsonElement, Guid?, BaseItemDto?> SessionMap() => (card, library) => CatalogMap is { } map ? SiloCatalogMap.Item(card, map, library) : null;

	private Func<Guid, SiloIdKind, string?> SessionIds() => (id, kind) =>
		CatalogMap is { } map ? map.Ids.ToNative(id, kind) : SiloIds.Decode(id) is { } found && found.Kind == kind ? found.NativeId : null;

	/// <summary>
	/// The library index's own titles, by id (set by <see cref="LibraryIndex"/>): what a card read by id is answered from first, with no
	/// request (Silo has no batch read by ids).
	/// </summary>
	internal Func<IReadOnlyCollection<Guid>, IReadOnlyDictionary<Guid, IndexEntry>>? IndexLookup { get; set; }

	/// <summary>Tests: the sign-in's address and profile's user with no sign-in (no session, nothing of <see cref="SessionInfo"/>); then <see cref="BeginCatalog"/> gives the reads.</summary>
	internal void SignedInForTests(string baseUrl, Guid userId) => (BaseUrl, UserId) = (baseUrl, userId);

	/// <summary>Tests: the clock of the caps.</summary>
	internal TimeProvider IndexTime { get; set; } = TimeProvider.System;

	private (string Key, object? Session, SiloIndexReads Reads)? _indexReads;
	private readonly Lock _indexReadsLock = new();

	/// <summary>
	/// The index's native reads of the signed-in server, profile and session: another sign-in gets its own (a list's cursors, the finished
	/// items kept for a marks pass and the hour's detail reads are one account's and profile's). The budget is the session's.
	/// </summary>
	internal SiloIndexReads IndexReads
	{
		get
		{
			var key = HomeCache.FileKey(BaseUrl, UserId);
			var session = _catalog;
			lock (_indexReadsLock)
			{
				if (_indexReads is not { } reads || reads.Key != key || !ReferenceEquals(reads.Session, session))
				{
					var budget = session?.Budget;
					_indexReads = reads = (key, session, new SiloIndexReads((path, cancellationToken) => IndexTransport(path, cancellationToken),
						() => budget ?? SiloBudget.ForClient(this), IndexTime, _logger));
				}

				return reads.Reads;
			}
		}
	}

	/// <summary>The code of a title's own read the hour's cap of detail reads left for later.</summary>
	internal const string DetailCapCode = "detail_cap";

	/// <summary>
	/// The read of Silo's own API the index's other native steps use (box sets, recommendations). The review's item 8: a film's box set
	/// (<c>catalog/items/{id}/box-set</c>, B1's lookups behind a whole read) is one title's own read, so it counts under the detail reads' cap:
	/// past it, a busy answer with no wait (the box-set step stops there; the rest wait for the next day's read).
	/// </summary>
	internal Task<JsonDocument> IndexGetAsync(string pathAndQuery, CancellationToken cancellationToken) =>
		pathAndQuery.EndsWith("/box-set", StringComparison.Ordinal) && !IndexReads.TakeDetail()
			? Task.FromException<JsonDocument>(new SiloException(SiloFailure.Busy, 429, code: DetailCapCode))
			: IndexReads.AskAsync(pathAndQuery, cancellationToken);

	// ---- the lists ----

	// a library's films or shows, newest added first (the order a read of what was added stops in); null for a library the index skips
	private string? LibraryQuery(BaseItemDto? library)
	{
		if (library?.Id is not { } id || IndexNativeId(id, SiloIdKind.Library) is not { Length: > 0 } native || JellyfinClient.IndexKinds(library) is not [var kind])
		{
			return null;
		}

		var type = kind == BaseItemKind.Movie ? "movie" : "series";
		return $"/api/v2/catalog?library_id={Uri.EscapeDataString(native)}&type={type}&sort=-added_at";
	}

	private const string FavoritesQuery = "/api/v2/catalog?source=favorites&type=video&sort=title";

	private const string NewestQuery = "/api/v2/catalog?type=video&sort=-added_at";

	private const string ShowsHistoryQuery = "/api/v2/catalog?source=history&type=series";

	private const string EpisodesHistoryQuery = "/api/v2/catalog?source=history&type=episode";

	public Task<BaseItemDtoQueryResult?> GetLibraryIndexPage(BaseItemDto library, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		IndexPage("Index page", library, startIndex, limit, withTotal, facts: true, cancellationToken);

	/// <summary>
	/// The people pass's page: Silo's lists carry no cast (only a title's own page does), so a page is answered with none and no request.
	/// The index asks people by id on Silo (<see cref="GetPeopleByIds"/>, capped detail reads), never every library's.
	/// </summary>
	public Task<BaseItemDtoQueryResult?> GetLibraryPeoplePage(BaseItemDto library, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		Task.FromResult<BaseItemDtoQueryResult?>(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0, StartIndex = startIndex });

	/// <summary>The summaries' pass's page: the library's cards (each carries its overview).</summary>
	public Task<BaseItemDtoQueryResult?> GetLibraryTextPage(BaseItemDto library, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		IndexPage("Summaries page", library, startIndex, limit, withTotal, facts: false, cancellationToken);

	private Task<BaseItemDtoQueryResult?> IndexPage(string what, BaseItemDto library, int startIndex, int limit, bool withTotal, bool facts, CancellationToken cancellationToken) =>
		Guarded(what, async token =>
		{
			if (LibraryQuery(library) is not { } query)
			{
				return null;
			}

			// the cards are copied as they come and mapped after: the mapping overlaps the next page's read (the index reads two ranges at
			// once, and a list's pager reads one page at a time); mapped inside the read, 190,968 titles took 40 s, not 25
			var collector = facts ? IndexReads.Facts : null;
			var range = await IndexReads.RangeAsync(query, startIndex, limit, withTotal, token).ConfigureAwait(false);
			var map = Mapped(library.Id, collector);
			return new BaseItemDtoQueryResult { Items = [.. range.Items.Select(map).OfType<BaseItemDto>()], TotalRecordCount = range.Total, StartIndex = startIndex };
		}, cancellationToken, busy: true);

	/// <summary>
	/// The titles added to a library since <paramref name="since"/>, newest first (Silo keeps no save date and has no change feed: a title
	/// changed in place waits for the day's whole read). With its count: read on to the first title older than it, at most
	/// <see cref="IndexRead.SavedSinceMostTitles"/> and one.
	/// </summary>
	public Task<BaseItemDtoQueryResult?> GetLibraryIndexPageSavedSince(BaseItemDto library, DateTimeOffset since, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		Guarded("Index page saved since", async token =>
		{
			if (LibraryQuery(library) is not { } query)
			{
				return null;
			}

			bool Older(JsonElement card) => SiloIndexReads.Instant(card, "added_at") is { } added && added < since;
			var collector = IndexReads.Facts;
			if (!withTotal)
			{
				var range = await IndexReads.RangeAsync(query, startIndex, limit, false, Mapped(library.Id, collector), token, Older).ConfigureAwait(false);
				return new BaseItemDtoQueryResult { Items = [.. range.Items], StartIndex = startIndex };
			}

			// the count: on to the first title older than since (a page at a time, each by the cursor the last one gave), at most the most a
			// read of what changed reads and one. The page asked is mapped; the rest of the count gives its facts (its pages come again as asked)
			var counted = 0;
			var kept = new List<BaseItemDto>(Math.Min(limit, 4 * SiloIndexReads.PageSize));
			var map = Mapped(library.Id, collector);
			_ = await IndexReads.RangeAsync(query, 0, IndexRead.SavedSinceMostTitles + 1, false, card =>
			{
				if (counted++ >= startIndex && kept.Count < limit)
				{
					if (map(card) is { } item)
					{
						kept.Add(item);
					}
				}
				else
				{
					collector?.Note(card);
				}

				return (object?)null;
			}, token, Older).ConfigureAwait(false);
			return new BaseItemDtoQueryResult { Items = kept, TotalRecordCount = counted, StartIndex = startIndex };
		}, cancellationToken, busy: true);

	// a card as the index reads it (read in this library), its facts noted on the way when a titles pass collects them
	private Func<JsonElement, BaseItemDto?> Mapped(Guid? library, SiloIndexFacts? facts) => card =>
	{
		facts?.Note(card);
		return IndexMap(card, library);
	};

	/// <summary>A library's films or shows, as the index reads it: one request of one title, its count.</summary>
	public Task<int?> GetLibraryTitleCount(BaseItemDto library, CancellationToken cancellationToken) =>
		Guarded("A library's count", async token =>
		{
			if (LibraryQuery(library) is not { } query)
			{
				return null;
			}

			using var doc = await IndexReads.AskAsync(query + "&limit=1", token).ConfigureAwait(false);
			return Total(doc.RootElement);
		}, cancellationToken, refusals: false);

	/// <summary>The index's check: every film and show (<c>type=video</c>), and the newest added, in one request of one title ("count:id").</summary>
	public Task<string?> GetIndexCheck(CancellationToken cancellationToken) =>
		Guarded("Library index check", async token =>
		{
			using var doc = await IndexReads.AskAsync(NewestQuery + "&limit=1", token).ConfigureAwait(false);
			var root = doc.RootElement;
			if (Total(root) is not { } total)
			{
				return null;
			}

			var newest = root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
				&& SiloIndexReads.Text(items[0], "content_id") is { Length: > 0 } id ? SiloIds.Compat(SiloIdKind.Item, id).ToString("N") : "-";
			return $"{total}:{newest}";
		}, cancellationToken, refusals: false);

	private static int? Total(JsonElement root) =>
		root.TryGetProperty("total", out var total) && total.ValueKind == JsonValueKind.Number && total.TryGetInt32(out var n)
		&& (n > 0 || !(root.TryGetProperty("total_exact", out var exact) && exact.ValueKind == JsonValueKind.False)) ? n : null;

	// ---- the user's marks ----

	/// <summary>
	/// The films and episodes the profile finished, newest first (<c>progress?status=completed</c>): the id, the type, an episode's show,
	/// played and when, and the play count the index knows (at least one: Silo keeps none). The review's item 6: only the pages the ask
	/// reaches are read (a marks pass stops at its last time, as the Jellyfin path's five pages do), never the whole list.
	/// </summary>
	public Task<BaseItemDtoQueryResult?> GetPlayedLatelyPage(int startIndex, int limit, CancellationToken cancellationToken) =>
		Guarded("Played lately", async token =>
		{
			var want = Math.Max(0, startIndex) + Math.Max(1, limit);
			for (var atLeast = want; ; atLeast += SiloIndexReads.PageSize)
			{
				var (finished, complete) = await IndexReads.NewestFinishedAsync(atLeast, token).ConfigureAwait(false);
				var known = IndexLookup is { } lookup ? lookup([.. finished.Select(x => SiloIds.Compat(SiloIdKind.Item, x.ContentId))]) : null;
				var played = finished.Select(x => Finished(x, known)).OfType<BaseItemDto>().Where(x => x.Type is BaseItemDto_Type.Movie or BaseItemDto_Type.Episode).ToList();
				if (played.Count >= want || complete || finished.Count < atLeast)
				{
					return Slice(played, startIndex, limit, withTotal: false);
				}
			}
		}, cancellationToken);

	/// <summary>The profile's favourite films and shows (<c>source=favorites</c>), by title.</summary>
	public Task<BaseItemDtoQueryResult?> GetFavoritesPage(int startIndex, int limit, CancellationToken cancellationToken) =>
		Guarded("Favourites", async token =>
		{
			var range = await IndexReads.RangeAsync(FavoritesQuery, startIndex, limit, withTotal: startIndex == 0, Mapped(null, null), token).ConfigureAwait(false);
			return new BaseItemDtoQueryResult { Items = [.. range.Items], TotalRecordCount = range.Total ?? (range.End ? startIndex + range.Items.Count : null), StartIndex = startIndex };
		}, cancellationToken);

	/// <summary>
	/// How many of a show's episodes the profile finished, without the whole finished list (the review's item 6): its history card's
	/// <c>watched_count</c> (the history list's first pages, read once for a marks pass: the shows played lately, which these are); a show
	/// finished has none there, so its own page's episode count (a capped detail read). Null when neither says.
	/// </summary>
	public Task<int?> GetPlayedEpisodeCount(Guid seriesId, CancellationToken cancellationToken) =>
		Guarded("A show's played episodes", async token =>
		{
			if (IndexNativeId(seriesId, SiloIdKind.Item) is not { Length: > 0 } series || !(await ShowsPlayedAsync(token).ConfigureAwait(false)).TryGetValue(series, out var show))
			{
				return null;
			}

			if (show.Watched is { } watched)
			{
				return watched;
			}

			if (!show.Played)
			{
				return null;
			}

			var read = new Dictionary<Guid, BaseItemDto>();
			await ByDetail([seriesId], 1, read, token).ConfigureAwait(false);
			return read.GetValueOrDefault(seriesId)?.RecursiveItemCount;
		}, cancellationToken);

	// the shows of the history list's first pages: played (finished), and how many episodes watched when not finished; kept 2 minutes
	private (long At, Dictionary<string, (bool Played, int? Watched)> Shows)? _showsPlayed;
	private readonly SemaphoreSlim _showsPlayedGate = new(1, 1);

	private async Task<Dictionary<string, (bool Played, int? Watched)>> ShowsPlayedAsync(CancellationToken cancellationToken)
	{
		await _showsPlayedGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			var now = IndexTime.GetUtcNow().ToUnixTimeMilliseconds();
			if (_showsPlayed is { } kept && now - kept.At <= (long)SiloIndexReads.ProgressKeptFor.TotalMilliseconds)
			{
				return kept.Shows;
			}

			var shows = new Dictionary<string, (bool Played, int? Watched)>(StringComparer.Ordinal);
			await IndexReads.RangeAsync(ShowsHistoryQuery, 0, SiloIndexReads.HistoryPagesForIds * SiloIndexReads.PageSize, false, card =>
			{
				if (SiloIndexReads.Text(card, "content_id") is { Length: > 0 } id && card.TryGetProperty("user_state", out var state) && state.ValueKind == JsonValueKind.Object)
				{
					var played = state.TryGetProperty("played", out var p) && p.ValueKind == JsonValueKind.True;
					int? watched = state.TryGetProperty("watched_count", out var w) && w.ValueKind == JsonValueKind.Number && w.TryGetInt32(out var n) ? n : null;
					shows.TryAdd(id, (played, watched));
				}

				return (object?)null;
			}, cancellationToken).ConfigureAwait(false);
			_showsPlayed = (now, shows);
			return shows;
		}
		finally
		{
			_showsPlayedGate.Release();
		}
	}

	/// <summary>
	/// These shows' marks: from the history list's first pages (the shows played lately, which these are), then each one the list didn't
	/// have by its own page (capped detail reads). The ones neither had are left out.
	/// </summary>
	public Task<IReadOnlyList<BaseItemDto>?> GetUserDataByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
		Guarded<IReadOnlyList<BaseItemDto>>("User data by id", async token =>
		{
			if (ids.Count == 0)
			{
				return [];
			}

			var found = await Listed(ShowsHistoryQuery, SiloIndexReads.HistoryPagesForIds, ids, token).ConfigureAwait(false);
			await ByDetail([.. ids.Where(x => !found.ContainsKey(x))], SiloIndexReads.DetailsPerAsk, found, token).ConfigureAwait(false);
			return [.. ids.Distinct().Where(found.ContainsKey).Select(x => found[x])];
		}, cancellationToken);

	/// <summary>
	/// These titles' people: each title's own page (the cast is on no list), as capped detail reads. Null (asked again later) when the
	/// hour's cap can't read them all now, or one didn't come: none of a chunk is taken as "no people" unless its page said so.
	/// </summary>
	public Task<IReadOnlyList<BaseItemDto>?> GetPeopleByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
		Guarded<IReadOnlyList<BaseItemDto>>("People by id", token => AllByDetail(ids, token), cancellationToken);

	/// <summary>What an ask of titles' own pages brought: the titles read, and the ids it didn't answer (left for later: the hour's cap, a failure).</summary>
	internal sealed record DetailAnswer(IReadOnlyList<BaseItemDto> Items, IReadOnlyCollection<Guid> Left);

	/// <summary>
	/// The review's item 5: these titles' people, as many as the hour's cap allows now (pages first), every read that finished kept: the
	/// titles read, and the ids left to ask later (not read: the cap, a failure). A title Silo no longer has (404) is answered with none.
	/// A refusal (401, 403) throws <see cref="IndexRefusedException"/>, as the people pass expects.
	/// </summary>
	internal async Task<DetailAnswer> PeopleByIdsAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
		await Guarded<DetailAnswer>("People by id", async token =>
		{
			var asked = ids.Distinct().ToList();
			var now = asked.Take(Math.Min(IndexReads.DetailsAllowed, SiloIndexReads.DetailsPerAsk)).ToList();
			var found = new Dictionary<Guid, BaseItemDto>(now.Count);
			var outcome = now.Count == 0 ? new Dictionary<string, SiloIndexReads.DetailOutcome>() : await ByDetail(now, now.Count, found, token).ConfigureAwait(false);
			var left = asked.Skip(now.Count).ToList();
			foreach (var id in now)
			{
				if (IndexNativeId(id, SiloIdKind.Item) is { } contentId && outcome.TryGetValue(contentId, out var how) && how is SiloIndexReads.DetailOutcome.Capped or SiloIndexReads.DetailOutcome.Failed)
				{
					left.Add(id);
				}
			}

			return new DetailAnswer([.. now.Where(found.ContainsKey).Select(x => found[x])], left);
		}, cancellationToken).ConfigureAwait(false) ?? new DetailAnswer([], ids);

	/// <summary>
	/// These titles' summaries: from the newest pages first (the titles new since the pass last ran), then each one they didn't have by its
	/// own page (capped detail reads). Null (asked again later) when the cap can't read the rest now, or one didn't come.
	/// </summary>
	public Task<IReadOnlyList<BaseItemDto>?> GetTextByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
		Guarded<IReadOnlyList<BaseItemDto>>("Summaries by id", async token =>
		{
			if (ids.Count == 0)
			{
				return [];
			}

			var found = await Listed(NewestQuery, SiloIndexReads.NewestPagesForIds, ids, token).ConfigureAwait(false);
			var rest = ids.Where(x => !found.ContainsKey(x)).Distinct().ToList();
			if (rest.Count > 0)
			{
				if (await AllByDetail(rest, token).ConfigureAwait(false) is not { } read)
				{
					return null;
				}

				foreach (var item in read)
				{
					found.TryAdd(item.Id!.Value, item);
				}
			}

			return [.. ids.Distinct().Where(found.ContainsKey).Select(x => found[x])];
		}, cancellationToken);

	// ---- played episodes ----

	/// <summary>The episodes the profile finished, newest first: the id, an episode's show, played and when.</summary>
	public async Task<BaseItemDtoQueryResult?> GetPlayedEpisodesPage(int startIndex, int limit, bool withTotal, CancellationToken cancellationToken) =>
		await Guarded("Played episodes", async token =>
		{
			var finished = await IndexReads.CompletedAsync(token).ConfigureAwait(false);
			var episodes = finished.Select(x => Finished(x, null)).OfType<BaseItemDto>().Where(x => x.Type == BaseItemDto_Type.Episode).ToList();
			return Slice(episodes, startIndex, limit, withTotal);
		}, cancellationToken, refusals: false).ConfigureAwait(false);

	/// <summary>
	/// The Journal's played episodes, newest first: the history list's episode cards (names, numbers, the show), each finished one with when
	/// it was finished (the finished items).
	/// </summary>
	public async Task<JournalPage<JournalEpisode>?> GetPlayedEpisodesAsync(int startIndex, int limit, CancellationToken cancellationToken = default)
	{
		try
		{
			var range = await IndexReads.RangeAsync(EpisodesHistoryQuery, startIndex, limit, withTotal: true, cancellationToken).ConfigureAwait(false);
			var finished = (await IndexReads.CompletedAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(x => x.ContentId, x => x.At, StringComparer.Ordinal);
			var page = new List<JournalEpisode>(range.Items.Count);
			foreach (var card in range.Items)
			{
				if (IndexMap(card, null) is not { } item)
				{
					continue;
				}

				if (SiloIndexReads.Text(card, "content_id") is { } contentId && finished.TryGetValue(contentId, out var at))
				{
					item.UserData ??= new UserItemDataDto();
					item.UserData.Played = true;
					item.UserData.LastPlayedDate = at;
				}

				if (JellyfinClient.ToJournal(item) is { } episode)
				{
					page.Add(episode);
				}
			}

			return new JournalPage<JournalEpisode>(page, range.Total ?? (range.End ? startIndex + range.Items.Count : null));
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			_logger.LogWarning("Journal: reading the played episodes from {Start} failed: {Error}", startIndex, Why(ex));
			return null;
		}
	}

	// a finished item as the marks read it: its id, its type (by its content id, else by the index), an episode's show, played and when
	private static BaseItemDto? Finished(SiloIndexReads.Finished row, IReadOnlyDictionary<Guid, IndexEntry>? known)
	{
		var id = SiloIds.Compat(SiloIdKind.Item, row.ContentId);
		BaseItemDto_Type? type = SiloIndexReads.KindOf(row.ContentId) switch
		{
			"movie" => BaseItemDto_Type.Movie,
			"episode" => BaseItemDto_Type.Episode,
			null when known?.TryGetValue(id, out var entry) == true && entry.Kind == IndexKind.Movie => BaseItemDto_Type.Movie,
			_ => null,
		};
		if (type is null)
		{
			return null;
		}

		var parts = type == BaseItemDto_Type.Episode ? SiloIndexReads.EpisodeParts(row.ContentId) : null;
		return new BaseItemDto
		{
			Id = id,
			Type = type,
			SeriesId = parts is { } p ? SiloIds.Compat(SiloIdKind.Item, p.Series) : null,
			ParentIndexNumber = parts?.Season,
			IndexNumber = parts?.Episode,
			// the play count the index knows (Silo keeps none), at least one: the marks pass sets it (the review's item 1)
			UserData = new UserItemDataDto { Played = true, LastPlayedDate = row.At, PlayCount = Math.Max(1, known?.GetValueOrDefault(id)?.PlayCount ?? 0) },
		};
	}

	private static BaseItemDtoQueryResult Slice(List<BaseItemDto> all, int startIndex, int limit, bool withTotal) => new()
	{
		Items = [.. all.Skip(Math.Max(0, startIndex)).Take(Math.Max(1, limit))],
		TotalRecordCount = withTotal ? all.Count : null,
		StartIndex = startIndex,
	};

	// ---- cards by id ----

	/// <summary>
	/// These titles as cards, in the order asked: from the library index first (no request; Silo has no batch read by ids), with the user's
	/// marks laid over them fresh (the review's item 2: the newest page of finished items and the page of those under way, kept two
	/// minutes): a film finished a minute ago shows played, one under way its place. Then (the review's item 7) every title the index
	/// doesn't have (a season, an episode, a title of a library the index skips) by its own page, <see cref="SiloIndexReads.CardDetailsPerAsk"/>
	/// at a time until all are read or the hour's cap stops them; and at most <see cref="SiloIndexReads.CardDetailsPerAsk"/> whose picture's
	/// address isn't known now (the index keeps its key, not its address). A pause longer than <see cref="BusyWaitMost"/> or a spent hour
	/// leaves the index's cards as they are. A title neither has is left out; null when none could be answered.
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>?> GetItemsByIds(IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
	{
		var distinct = ids.Distinct().ToList();
		if (distinct.Count == 0)
		{
			return [];
		}

		var cards = new Dictionary<Guid, BaseItemDto>(distinct.Count);
		try
		{
			var known = IndexLookup?.Invoke(distinct) ?? new Dictionary<Guid, IndexEntry>();
			var outside = new List<Guid>();
			foreach (var id in distinct)
			{
				if (known.TryGetValue(id, out var entry))
				{
					cards[id] = entry.ToDto();
				}
				else
				{
					outside.Add(id);
				}
			}

			// the first ones whose picture's address isn't known now: their own pages bring fresh ones. Off the caller's thread: it may look
			// for a file per card (1.21.1)
			var indexed = cards.Values.ToList();
			var pictures = await Task.Run(() => indexed.Where(LacksPicture).Take(SiloIndexReads.CardDetailsPerAsk).Select(x => x.Id!.Value).ToList(), cancellationToken).ConfigureAwait(false);
			if (cards.Count > 0)
			{
				await LayMarks(cards, cancellationToken).ConfigureAwait(false);
			}

			var read = new Dictionary<Guid, BaseItemDto>();
			for (var at = 0; at < outside.Count; at += SiloIndexReads.CardDetailsPerAsk)
			{
				var outcome = await ByDetail([.. outside.Skip(at).Take(SiloIndexReads.CardDetailsPerAsk)], SiloIndexReads.CardDetailsPerAsk, read, cancellationToken, forPage: true).ConfigureAwait(false);
				if (outcome.Values.Any(x => x == SiloIndexReads.DetailOutcome.Capped))
				{
					break; // the hour's cap: the rest at a later visit
				}
			}

			await ByDetail(pictures, SiloIndexReads.CardDetailsPerAsk, read, cancellationToken, forPage: true).ConfigureAwait(false);
			foreach (var (id, item) in read)
			{
				cards[id] = item;
			}
		}
		catch (Exception) when (cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(cancellationToken);
		}
		catch (Exception ex) when (ex is SiloException or SiloBudgetSpentException or JsonException)
		{
			_logger.LogInformation("Items by id ({Count}): {Error}; the index's cards as they are", distinct.Count, Why(ex));
		}

		return cards.Count == 0 ? null : [.. distinct.Where(cards.ContainsKey).Select(x => cards[x])];
	}

	/// <inheritdoc/>
	public bool LacksPicture(BaseItemDto card) => NoAddress(card) && ServerImages.Keeper?.HasSaved(BaseUrl, card.Id!.Value, nameof(ImageType.Primary), PosterTag(card)) != true;

	/// <inheritdoc/>
	public bool NoAddress(BaseItemDto card) =>
		card.Id is { } id && PosterTag(card) is { } tag && ServerImages.Silo.Find(id, nameof(ImageType.Primary), tag, 0) is null && !IndexReads.NoPicture.ContainsKey(id)
			&& (IndexNativeId(id, SiloIdKind.Item) ?? IndexNativeId(id, SiloIdKind.Season)) is { Length: > 0 };

	private static string? PosterTag(BaseItemDto card) =>
		card.ImageTags?.AdditionalData is { } tags && tags.TryGetValue(nameof(ImageType.Primary), out var value) && $"{value}" is { Length: > 0 } tag ? tag : null;

	/// <summary>
	/// Nixie 1.15.1 (<see cref="ISiloCardPictures"/>): the cards <see cref="GetItemsByIds"/> left past its <see cref="SiloIndexReads.CardDetailsPerAsk"/>
	/// (a poster tag, no address known now), each by its own page, a few at a time through the Home session: its budget, its pauses and its
	/// hour's cap stop them (the rest stay as they are). The ids whose page was read (their pictures are noted by its mapper).
	/// </summary>
	public async Task<IReadOnlyList<Guid>> ReadPicturesAsync(IReadOnlyList<BaseItemDto> cards, CancellationToken cancellationToken = default)
	{
		var wanted = cards.Where(LacksPicture).Select(x => x.Id!.Value).Distinct().ToList();
		if (wanted.Count == 0)
		{
			return [];
		}

		var watch = System.Diagnostics.Stopwatch.StartNew();
		var read = new Dictionary<Guid, BaseItemDto>();
		try
		{
			for (var at = 0; at < wanted.Count; at += SiloIndexReads.CardDetailsPerAsk)
			{
				var outcome = await ByDetail([.. wanted.Skip(at).Take(SiloIndexReads.CardDetailsPerAsk)], SiloIndexReads.CardDetailsPerAsk, read, cancellationToken, forPage: true).ConfigureAwait(false);
				if (outcome.Values.Any(x => x == SiloIndexReads.DetailOutcome.Capped))
				{
					break; // the hour's cap: the rest at a later visit
				}
			}
		}
		catch (Exception) when (cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(cancellationToken);
		}
		catch (Exception ex) when (ex is SiloException or SiloBudgetSpentException or JsonException)
		{
			_logger.LogInformation("Card pictures ({Count}): {Error}", wanted.Count, Why(ex)); // rule 10: counts, never a name
		}

		_logger.LogDebug("[silo] card pictures read in {Ms} ms: {Read} of {Count}", watch.ElapsedMilliseconds, read.Count, wanted.Count);
		return [.. wanted.Where(read.ContainsKey)];
	}

	// the user's marks now over cards the index made: a film or episode finished lately is played (when, no place); one under way has its
	// place and when. Both lists' newest page only (kept two minutes); a title on neither keeps the index's marks
	private async Task LayMarks(Dictionary<Guid, BaseItemDto> cards, CancellationToken cancellationToken)
	{
		var (finished, _) = await IndexReads.NewestFinishedAsync(SiloIndexReads.PageSize, cancellationToken).ConfigureAwait(false);
		var underWay = await IndexReads.UnderWayAsync(cancellationToken).ConfigureAwait(false);
		foreach (var row in finished)
		{
			if (cards.TryGetValue(SiloIds.Compat(SiloIdKind.Item, row.ContentId), out var card))
			{
				card.UserData ??= new UserItemDataDto();
				(card.UserData.Played, card.UserData.LastPlayedDate, card.UserData.PlaybackPositionTicks, card.UserData.PlayedPercentage) = (true, row.At, 0, null);
			}
		}

		foreach (var row in underWay)
		{
			if (cards.TryGetValue(SiloIds.Compat(SiloIdKind.Item, row.ContentId), out var card) && row.Position > 0)
			{
				card.UserData ??= new UserItemDataDto();
				card.UserData.PlaybackPositionTicks = (long)(row.Position * TimeSpan.TicksPerSecond);
				card.UserData.PlayedPercentage = row.Duration > 0 ? Math.Min(100, 100 * row.Position / row.Duration) : null;
				card.UserData.LastPlayedDate = row.At;
			}
		}
	}

	// ---- the films' last plays after a whole read (the review's item 1) ----

	/// <summary>
	/// The review's item 1: a whole titles read's films with their last play laid over (Silo's list cards carry none, so every film read
	/// as never played lately): the finished films (the whole finished list; the played episodes' read of the same pass read it, kept two
	/// minutes) get played, when, and a play count of at least one; the play count and last play the index had are kept for any film still
	/// played. Unchanged when the finished items couldn't be read.
	/// </summary>
	internal async Task<IndexSnapshot> WithFinishedFilms(IndexSnapshot titles, IndexSnapshot? before, CancellationToken cancellationToken)
	{
		IReadOnlyList<SiloIndexReads.Finished> finished;
		try
		{
			finished = await IndexReads.CompletedAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is SiloException or SiloBudgetSpentException or JsonException)
		{
			_logger.LogInformation("Library index: the finished films couldn't be read ({Error}); the last plays come with the marks", Why(ex));
			return titles;
		}

		var when = new Dictionary<Guid, DateTimeOffset>(finished.Count);
		foreach (var row in finished)
		{
			if (SiloIndexReads.KindOf(row.ContentId) is "movie" or null)
			{
				when.TryAdd(SiloIds.Compat(SiloIdKind.Item, row.ContentId), row.At);
			}
		}

		var had = new Dictionary<Guid, IndexEntry>(before?.Entries.Count ?? 0);
		foreach (var entry in before?.Entries ?? [])
		{
			if (entry is not null)
			{
				had.TryAdd(entry.Id, entry);
			}
		}

		var changed = 0;
		var entries = titles.Entries.Select(entry =>
		{
			if (entry is not { Kind: IndexKind.Movie })
			{
				return entry;
			}

			var was = had.GetValueOrDefault(entry.Id);
			IndexEntry now;
			if (when.TryGetValue(entry.Id, out var at))
			{
				var last = was?.LastPlayed is { } before && before > at ? before : at;
				now = entry with { Played = true, LastPlayed = last, PlayCount = Math.Max(Math.Max(entry.PlayCount, was?.PlayCount ?? 0), 1) };
			}
			else if (entry.Played && was is { } kept && (kept.PlayCount > entry.PlayCount || entry.LastPlayed is null && kept.LastPlayed is not null))
			{
				now = entry with { PlayCount = Math.Max(entry.PlayCount, kept.PlayCount), LastPlayed = entry.LastPlayed ?? kept.LastPlayed };
			}
			else
			{
				return entry;
			}

			changed++;
			return now;
		}).ToList();
		_logger.LogInformation("Library index: {Films} films' last plays laid over from {Finished} finished items", changed, finished.Count);
		return changed == 0 ? titles : titles with { Entries = entries };
	}

	// ---- detail reads ----

	// the titles of ids a list's first pages have (mapped as they come; the read stops once every one is found)
	private async Task<Dictionary<Guid, BaseItemDto>> Listed(string query, int pages, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
	{
		var wanted = ids.ToHashSet();
		var found = new Dictionary<Guid, BaseItemDto>();
		bool Seen(JsonElement card)
		{
			if (IndexMap(card, null) is { Id: { } id } item && wanted.Contains(id))
			{
				found.TryAdd(id, item);
			}

			return found.Count == wanted.Count;
		}

		await IndexReads.RangeAsync(query, 0, pages * SiloIndexReads.PageSize, false, cancellationToken, Seen).ConfigureAwait(false);
		return found;
	}

	// each id's own page, mapped into found, at most `most` and within the caps; ids whose content id isn't known are skipped
	private async Task<IReadOnlyDictionary<string, SiloIndexReads.DetailOutcome>> ByDetail(IReadOnlyList<Guid> ids, int most, Dictionary<Guid, BaseItemDto> found, CancellationToken cancellationToken, bool forPage = false)
	{
		var byContent = new Dictionary<string, Guid>(StringComparer.Ordinal);
		foreach (var id in ids)
		{
			if ((IndexNativeId(id, SiloIdKind.Item) ?? IndexNativeId(id, SiloIdKind.Season)) is { Length: > 0 } contentId)
			{
				byContent.TryAdd(contentId, id); // the review's item 7: a season's own page too
			}
		}

		if (byContent.Count == 0)
		{
			return new Dictionary<string, SiloIndexReads.DetailOutcome>();
		}

		var gate = new Lock();
		var reads = IndexReads;
		var outcome = await reads.DetailsAsync([.. byContent.Keys], most, (contentId, page) =>
		{
			if (IndexMap(page, null) is { } item)
			{
				item.Id ??= byContent[contentId];
				lock (gate)
				{
					found[byContent[contentId]] = item;
				}
			}
		}, cancellationToken, forPage).ConfigureAwait(false);
		foreach (var (contentId, how) in outcome)
		{
			if (how is SiloIndexReads.DetailOutcome.Gone
				|| how is SiloIndexReads.DetailOutcome.Read && ServerImages.Silo.Find(byContent[contentId], nameof(ImageType.Primary), null, 0) is null)
			{
				reads.NoPicture.TryAdd(byContent[contentId], 0); // 1.21.1: no card asks for its picture again
			}
		}

		return outcome;
	}

	// every id's own page, or null: the hour's cap can't read them all now (none is asked then), or one didn't come. A title Silo no
	// longer has (404) is answered without it (the caller takes it as gone)
	private async Task<IReadOnlyList<BaseItemDto>?> AllByDetail(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
	{
		if (ids.Count == 0)
		{
			return [];
		}

		if (ids.Count > SiloIndexReads.DetailsPerAsk || IndexReads.DetailsAllowed < ids.Count)
		{
			_logger.LogInformation("Silo index: {Count} titles' own pages wait for the hour's cap", ids.Count);
			return null;
		}

		var found = new Dictionary<Guid, BaseItemDto>(ids.Count);
		var outcome = await ByDetail(ids, ids.Count, found, cancellationToken).ConfigureAwait(false);
		if (outcome.Values.Any(x => x is SiloIndexReads.DetailOutcome.Capped or SiloIndexReads.DetailOutcome.Failed))
		{
			return null;
		}

		return [.. ids.Distinct().Where(found.ContainsKey).Select(x => found[x])];
	}

	// ---- failures, as JellyfinClient's index reads give them ----

	// the read's answer; null on a failure. refusals: a 401 or 403 throws IndexRefusedException (the Jellyfin read does); busy: a 429 or
	// 503 throws IndexBusyException with its wait (an index page)
	private async Task<T?> Guarded<T>(string what, Func<CancellationToken, Task<T?>> read, CancellationToken cancellationToken, bool refusals = true, bool busy = false)
		where T : class
	{
		try
		{
			return await read(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception) when (cancellationToken.IsCancellationRequested)
		{
			return null;
		}
		catch (SiloException ex) when (refusals && (ex.Failure == SiloFailure.Refused || ex.Status is 401 or 403))
		{
			_logger.LogWarning("{What}: refused (HTTP {Status})", what, ex.Status);
			throw new IndexRefusedException(ex.Status is 401 or 403 ? ex.Status : 401);
		}
		catch (SiloException ex) when (busy && ex.Failure == SiloFailure.Busy)
		{
			var wait = ex.RetryAfter is { } asked && asked > TimeSpan.Zero ? (asked < RetryAfterHeader.Most ? asked : RetryAfterHeader.Most) : TimeSpan.FromSeconds(1);
			_logger.LogWarning("{What}: the server is busy (HTTP {Status}); asked to wait {Seconds} s", what, ex.Status, (int)wait.TotalSeconds);
			throw new IndexBusyException(ex.Status, wait);
		}
		catch (Exception ex) when (ex is SiloException or SiloBudgetSpentException or JsonException)
		{
			_logger.LogInformation("{What}: {Error}", what, Why(ex)); // the status or the kind, never an address or an id (rule 10)
			return null;
		}
	}

	private async Task<int?> Guarded(string what, Func<CancellationToken, Task<int?>> read, CancellationToken cancellationToken, bool refusals = true)
	{
		var boxed = await Guarded<object>(what, async token => await read(token).ConfigureAwait(false) is { } n ? (object)n : null, cancellationToken, refusals).ConfigureAwait(false);
		return boxed is int n ? n : null;
	}

	private static string Why(Exception ex) => ex switch
	{
		SiloException silo => $"HTTP {silo.Status} ({silo.Failure}{(silo.Code is null ? "" : ", " + silo.Code)})",
		_ => ex.GetType().Name,
	};
}
