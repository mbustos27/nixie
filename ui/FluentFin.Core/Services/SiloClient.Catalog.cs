using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentFin.Core.Journal;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using NotSearched = FluentFin.Core.Search.NotSearched;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S2): the catalog on Silo's own API: the views (<c>user/libraries</c>), browse (<c>catalog</c> by library and type,
/// through <see cref="SiloPager"/>), the filters, details (<c>catalog/items/{id}</c> with its versions, tracks, chapters, cast and trailers),
/// seasons and episodes, people, similar titles, an item's collections and search (<c>catalog?q=</c>, <c>catalog/people</c>, box sets),
/// gated by <c>catalog/search/capabilities</c>. Mapped by <see cref="SiloCatalogMap"/> into the Kiota models the pages read.
/// <list type="bullet">
/// <item><b>The seam:</b> S1's native session begins the catalog (<see cref="BeginCatalog"/>: its reads, its budget, the server's ids) and
/// ends it at sign-out (<see cref="EndCatalog"/>). Before that, every read is "no session": each member answers what it answers on a
/// failure (null, empty), with no request.</item>
/// <item><b>Failures</b> are what <see cref="JellyfinClient"/> answers for them (null, empty, logged); nothing throws but cancellation where
/// the Jellyfin side lets it through.</item>
/// <item><b>The budget:</b> every read counts in the account's one <see cref="SiloBudget"/> (the session's reads do). A busy answer (429,
/// 503) is waited out when its <c>Retry-After</c> is short (<see cref="BusyWaitMost"/>), up to <see cref="BusyWaitsMost"/> times a read;
/// the reads a page can do without (the library counts, similar titles, a person's search, the trailers) aren't asked once the hour's
/// reads are spent: pages first.</item>
/// <item><b>Pictures:</b> list reads ask <c>image_size=medium</c>, detail pages <c>large</c>; the signed URLs go to
/// <see cref="ServerImages.Silo"/> (<see cref="SiloArtwork"/>), never logged.</item>
/// </list>
/// </summary>
public sealed partial class SiloClient
{
	/// <summary>A busy answer's <c>Retry-After</c> up to this long is waited out and the read asked again; a longer one fails the read.</summary>
	public static readonly TimeSpan BusyWaitMost = TimeSpan.FromSeconds(10);

	/// <summary>
	/// 1.11 (S10, b2): the most busy answers one read waits out (each up to <see cref="BusyWaitMost"/>) before the next one fails it: three,
	/// as the Jellyfin path's client (Kiota's retry handler) does, so a burst of 429s Silo asks a pause for doesn't fail a library page.
	/// </summary>
	public const int BusyWaitsMost = 3;

	/// <summary>The most titles one "every child" read lists (a library asked whole, a person's titles).</summary>
	public const int ChildrenMost = 20_000;

	/// <summary>The most items of a hint list read one by one (<see cref="GetSearchItems"/>).</summary>
	public const int ByIdMost = 25;

	/// <summary>The most episodes whose versions a season's skip reads (<see cref="GetSeasonEpisodeFiles"/>).</summary>
	public const int SeasonFilesMost = 100;

	/// <summary>
	/// Nixie 1.14 (1.13's known issue: a long show's episodes, one season after another, outlasted the player's wait for them): how many
	/// seasons a series' episodes are read at once (<see cref="GetSeriesEpisodes"/>), kept in play order.
	/// </summary>
	public const int SeasonsAtOnce = 3;

	// the sort terms the reads ask, from SiloSorts (one term: Silo sorts by one): a library by name, as Jellyfin's SortName; a person's titles
	// newest first, as Jellyfin's ProductionYear descending
	private static readonly string ByName = SiloSorts.Term(ItemSortBy.SortName, descending: false)!;
	private static readonly string NewestFirst = SiloSorts.Term(ItemSortBy.ProductionYear, descending: true)!;

	/// <summary>How long the views are kept (as <see cref="JellyfinClient"/> keeps them).</summary>
	internal static readonly TimeSpan ViewsLifetime = TimeSpan.FromMinutes(5);

	/// <summary>How often a server's id map is saved at most while browsing (it is saved at the end too).</summary>
	internal static readonly TimeSpan IdsSavedEvery = TimeSpan.FromSeconds(10);

	// the catalog's session: S1's reads, the account's budget, the server's ids and pictures
	// Ending: cancelled when the session ends, so no read or wait of it outlives the sign-in (the review's Major 2)
	private sealed record CatalogSession(Func<string, CancellationToken, Task<JsonDocument>> Read, SiloBudget Budget, SiloCatalogContext Map, CancellationTokenSource Ending);

	private volatile CatalogSession? _catalog;
	private readonly Lock _catalogLock = new();
	private readonly Dictionary<(string Query, int Size), SiloPager> _pagers = [];
	private readonly Dictionary<Guid, (BaseItemDto Item, List<BaseItemDto> Trailers)> _details = [];
	private Task<IReadOnlyList<BaseItemDto>?>? _views;
	private long _viewsReadAt;
	private volatile bool _viewsFailed;
	private Task<JsonDocument?>? _searchCaps;
	private long _idsSavedAt;

	/// <summary>
	/// S1: the native session begins the catalog: <paramref name="read"/> is an authenticated GET of Silo's API as the session's profile
	/// (refreshed, counted in <paramref name="budget"/>; <see cref="SiloSessions.GetAsync"/> with the session's key), <paramref name="ids"/>
	/// the server's id map (<see cref="SiloIds.FolderIn"/>, keyed by <c>system/identity</c>'s server id). Everything the last session kept
	/// is let go. With <paramref name="usePictures"/>, its pictures are the ones <see cref="ServerImages"/> finds (tests keep their own).
	/// </summary>
	public void BeginCatalog(Func<string, CancellationToken, Task<JsonDocument>> read, SiloBudget budget, SiloIds ids, bool usePictures = true)
	{
		ArgumentNullException.ThrowIfNull(read);
		ArgumentNullException.ThrowIfNull(budget);
		ArgumentNullException.ThrowIfNull(ids);
		var artwork = new SiloArtwork();
		CatalogSession? before;
		lock (_catalogLock)
		{
			before = _catalog;
			_catalog = new CatalogSession(read, budget, new SiloCatalogContext(ids, artwork), new CancellationTokenSource());
			ForgetKept();
		}

		if (before is not null)
		{
			before.Ending.Cancel();
			before.Map.Ids.Flush();
		}

		if (usePictures)
		{
			ServerImages.Silo = artwork;
		}

		_logger.LogInformation("[silo] the catalog reads Silo's own API for this sign-in");
	}

	/// <summary>S1: the native session ended (sign-out, another sign-in): the id map is saved, and nothing of the catalog is kept.</summary>
	public void EndCatalog()
	{
		CatalogSession? ended;
		lock (_catalogLock)
		{
			ended = _catalog;
			_catalog = null;
			ForgetKept();
		}

		if (ended is not null)
		{
			ended.Ending.Cancel(); // its reads and waits stop
			ended.Map.Ids.Flush();
			ended.Map.Artwork.Clear();
			if (ReferenceEquals(ServerImages.Silo, ended.Map.Artwork))
			{
				ServerImages.Silo = NoSiloArtwork.Instance;
			}
		}
	}

	/// <summary>The catalog's mapping context (tests, and the streams that map with it: S3, S4, S9); null before a session.</summary>
	internal SiloCatalogContext? CatalogMap => _catalog?.Map;

	/// <summary>The pictures noted so far (tests; S9 keeps them fresh); null before a session.</summary>
	public SiloArtwork? Artwork => _catalog?.Map.Artwork;

	private void ForgetKept()
	{
		lock (_pagers)
		{
			_pagers.Clear();
		}

		lock (_details)
		{
			_details.Clear();
		}

		_views = null;
		_searchCaps = null;
		ForgetBoxSetsUnread(); // 1.23.10: another sign-in is asked its collections again
		lock (_refusedSorts)
		{
			_refusedSorts.Clear(); // 1.12.3: another sign-in (maybe another server) is asked each sort again
		}
	}

	// ---- the views ----

	public event EventHandler? UserViewsChanged;

	/// <summary>S2: the views changed (raised by the catalog's reads and the socket's library messages).</summary>
	internal void RaiseUserViewsChanged() => UserViewsChanged?.Invoke(this, EventArgs.Empty);

	/// <summary>S7: a library changed (the socket's catalog message): the views are read again at the next ask, and the bar is told.</summary>
	internal void ForgetViews()
	{
		_views = null;
		RaiseUserViewsChanged();
	}

	public async Task<IReadOnlyList<BaseItemDto>> GetUserViews()
	{
		Task<IReadOnlyList<BaseItemDto>?> views;
		lock (_catalogLock)
		{
			if (_views is null || _views is { IsCompleted: true, Result: null } || Stopwatch.GetElapsedTime(_viewsReadAt) > ViewsLifetime)
			{
				_viewsReadAt = Stopwatch.GetTimestamp();
				_views = ReadViews();
			}

			views = _views;
		}

		return await views ?? [];
	}

	public async Task<IReadOnlyList<BaseItemDto>?> GetUserViewsOrNull()
	{
		var views = await GetUserViews();
		if (views.Count > 0)
		{
			return views;
		}

		// none: an empty server or a failed read (GetUserViews answers both with none): asked once more to tell them apart
		Task<IReadOnlyList<BaseItemDto>?> again;
		lock (_catalogLock)
		{
			_viewsReadAt = Stopwatch.GetTimestamp();
			_views = again = ReadViews();
		}

		return await again;
	}

	public async IAsyncEnumerable<BaseItemDto> GetUserLibraries()
	{
		foreach (var view in await GetUserViews())
		{
			yield return view;
		}
	}

	private async Task<IReadOnlyList<BaseItemDto>?> ReadViews()
	{
		if (ViewsForTests is { } known)
		{
			return known(); // tests with Home's session only (HomeSessionForTests): the libraries' answer
		}

		try
		{
			using var doc = await Ask("/api/v2/user/libraries", CancellationToken.None);
			var map = _catalog?.Map;
			if (doc is null || map is null)
			{
				_viewsFailed = true;
				return null;
			}

			var views = Items(doc.RootElement)
				.OrderBy(x => SiloCatalogMap.Int(x, "sort_order") ?? int.MaxValue)
				.Select(x => SiloCatalogMap.Library(x, map)).OfType<BaseItemDto>().ToList();
			ViewModels.CollectionNames.RememberLibraries(views.Select(x => x.Name));
			SaveIds();
			if (_viewsFailed)
			{
				_viewsFailed = false;
				RaiseUserViewsChanged(); // a good read after a failed one: the bar reads them again
			}

			return views;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("the libraries", ex);
			_viewsFailed = true;
			return null;
		}
	}

	public async Task<ViewModels.LibraryCounts?> GetLibraryCounts(BaseItemDto library)
	{
		if (library?.Id is not { } id || Native(id, SiloIdKind.Library) is not { } native)
		{
			return null;
		}

		try
		{
			// the catalog's total; Silo's lists can't count the unwatched (no played filter): none said
			using var doc = await Ask($"/api/v2/catalog?library_id={E(native)}&type={TypeOf(library)}&limit=1", CancellationToken.None, optional: true);
			return doc is not null && doc.RootElement.TryGetProperty("total", out var total) && total.TryGetInt32(out var n) ? new ViewModels.LibraryCounts(n, null) : null;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			_logger.LogDebug("[silo] the counts of a library could not be read ({Status} {Code})", (ex as SiloException)?.Status, (ex as SiloException)?.Code);
			return null;
		}
	}

	public async Task<QueryFiltersLegacy?> GetFilters(BaseItemDto library)
	{
		if (library?.Type != BaseItemDto_Type.CollectionFolder || library.Id is not { } id || Native(id, SiloIdKind.Library) is not { } native)
		{
			return null;
		}

		try
		{
			using var doc = await Ask($"/api/v2/catalog/filters?library_id={E(native)}&type={TypeOf(library)}&skip_technical=true", CancellationToken.None);
			return doc is null ? null : SiloCatalogMap.Filters(doc.RootElement);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a library's filters", ex);
			return null;
		}
	}

	// ---- browse ----

	public Task<BaseItemDtoQueryResult?> GetLibraryItems(BaseItemDto library, int startIndex, int limit, bool withTotal = false, CancellationToken cancellationToken = default) =>
		GetLibraryItems(library, LibraryOrder.ByTitle, startIndex, limit, withTotal, cancellationToken);

	// ---- Nixie 1.12.3 (the review's Major): a library's pages in the sort it shows, where Silo's catalog sorts by it ----------------

	// the sort fields this server refused (422 invalid_sort_field), for this sign-in: their pages come by title from then on
	private readonly HashSet<string> _refusedSorts = new(StringComparer.Ordinal);

	/// <summary>
	/// The Sort menu's keys whose pages Silo's catalog sends in the library's own order, unless it refused the term on this sign-in: the
	/// title and the date added (<c>title</c>, <c>added_at</c>), which every title has. Silo also sorts by <c>release_date</c>,
	/// <c>runtime</c> and the ratings, but a title can lack those, and where Silo puts one that does isn't known to match the library (first
	/// going up, last going down: a title without one from a later page would land above the first screen); the library sorts those itself,
	/// as it does date played and play count (no term: the history list is its own) and Nixie's own keys. The opt-in live check
	/// (LiveSiloLibraryOrderTests) says where the QA server puts them.
	/// </summary>
	public bool SortsLibraryBy(ItemSortBy sortBy)
	{
		if (sortBy is not (ItemSortBy.Name or ItemSortBy.SortName or ItemSortBy.DateCreated) || SiloSorts.Term(sortBy, descending: false) is not { } field)
		{
			return false;
		}

		lock (_refusedSorts)
		{
			return !_refusedSorts.Contains(field);
		}
	}

	// ---- Nixie 1.23.10 (the Libraries review's Majors 2 and 3) ----

	/// <summary>What is left of the pause Silo asked this account for (its budget's hold); zero when none runs, or before a session.</summary>
	public TimeSpan PauseAsked => _catalog?.Budget.Left ?? TimeSpan.Zero;

	/// <summary>Waits that pause out; the session's end stops the wait too (the read after it answers "no session").</summary>
	public async Task WaitOutPause(CancellationToken cancellationToken)
	{
		if (_catalog is not { } session)
		{
			return;
		}

		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.Ending.Token);
		try
		{
			await session.Budget.WaitAsync(linked.Token);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
		}
	}

	/// <summary>
	/// Silo's catalog cards carry no last play and no play count (<c>progress_updated_at</c> only on a Home card), and the catalog refuses
	/// <c>viewed_at</c> and <c>play_count</c> as sorts (422): a library can't be put in either order.
	/// </summary>
	public bool CardsLackPlays => true;
	// end 1.23.10

	// the catalog's sort term for the order: by title for a key Silo doesn't sort by, or one it refused
	private string SortTerm(LibraryOrder order) =>
		SortsLibraryBy(order.SortBy) && SiloSorts.Term(order.SortBy, order.Descending) is { } term ? term : ByName;

	public async Task<BaseItemDtoQueryResult?> GetLibraryItems(BaseItemDto library, LibraryOrder order, int startIndex, int limit, bool withTotal = false, CancellationToken cancellationToken = default)
	{
		if (library?.Id is not { } id || Native(id, SiloIdKind.Library) is not { } native || _catalog is not { } session)
		{
			return null;
		}

		var sort = SortTerm(order);
		try
		{
			try
			{
				return await LibraryPage(session, library, id, native, sort, startIndex, limit, withTotal, cancellationToken);
			}
			catch (SiloException ex) when (ex.Status is 400 or 422 && ex.Code is "invalid_sort_field" or "unknown_parameter" && sort != ByName && startIndex <= 0)
			{
				// a server that doesn't take this sort (another Silo version): by title from now on for this sign-in (the library page sorts
				// the pages as they come, and waits for them all before its first card takes the keyboard: it sees the first page isn't in its order)
				lock (_refusedSorts)
				{
					_refusedSorts.Add(sort.TrimStart('-'));
				}

				_logger.LogInformation("[silo] the catalog refused the sort {Sort} ({Code}): a library's pages by title, sorted here", sort.TrimStart('-'), ex.Code);
				return await LibraryPage(session, library, id, native, ByName, startIndex, limit, withTotal, cancellationToken);
			}
		}
		catch (Exception) when (cancellationToken.IsCancellationRequested)
		{
			return null; // left, a new load, or the page's own time ran out (the reader says which)
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a library page", ex);
			return null;
		}
	}

	private async Task<BaseItemDtoQueryResult> LibraryPage(CatalogSession session, BaseItemDto library, Guid id, string native, string sort, int startIndex, int limit, bool withTotal, CancellationToken cancellationToken)
	{
		var query = $"/api/v2/catalog?library_id={E(native)}&type={TypeOf(library)}&sort={E(sort)}&image_size=medium";
		var pager = Pager(query, limit <= SiloPager.ScreenPage ? SiloPager.ScreenPage : SiloPager.BulkPage, fresh: startIndex <= 0);
		var watch = Stopwatch.StartNew();
		var range = await pager.ReadAsync(Math.Max(0, startIndex), Math.Max(1, limit), withTotal, x => SiloCatalogMap.Card(x, session.Map, id), cancellationToken);
		_logger.LogDebug("[silo] library page {Start}+{Limit} ({Sort}): {Count} titles in {Ms} ms", startIndex, limit, sort, range.Items.Count, watch.ElapsedMilliseconds);
		SaveIds();
		return new BaseItemDtoQueryResult { Items = [.. range.Items], TotalRecordCount = range.Total ?? (range.End ? startIndex + range.Items.Count : null), StartIndex = startIndex };
	}

	public async Task<BaseItemDtoQueryResult?> GetItems(BaseItemDto parent, bool recursive = false)
	{
		if (parent?.Id is not { } id || _catalog is not { } session)
		{
			return null;
		}

		try
		{
			var kind = session.Map.Ids.ToNative(id);
			var items = parent.Type switch
			{
				BaseItemDto_Type.Series => await Seasons(session, id, parent.Name),
				BaseItemDto_Type.Season => await SeasonEpisodes(session, id, parent.SeriesId, parent.SeriesName),
				BaseItemDto_Type.CollectionFolder => await Whole(session, parent),
				BaseItemDto_Type.BoxSet => await CollectionItems(session, parent),
				_ => kind?.Kind switch
				{
					SiloIdKind.Library => await Whole(session, parent),
					SiloIdKind.Season => await SeasonEpisodes(session, id, parent.SeriesId, parent.SeriesName),
					SiloIdKind.Item when kind.Value.NativeId.StartsWith("series-", StringComparison.Ordinal) => await Seasons(session, id, parent.Name),
					SiloIdKind.Collection => await CollectionItems(session, parent),
					_ => [],
				},
			};

			SaveIds();
			return items is null ? null : new BaseItemDtoQueryResult { Items = items, TotalRecordCount = items.Count, StartIndex = 0 };
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a folder's items", ex);
			return null;
		}
	}

	// a series' seasons, in order
	private async Task<List<BaseItemDto>?> Seasons(CatalogSession session, Guid seriesId, string? seriesName)
	{
		if (ContentId(session, seriesId, SiloIdKind.Item) is not { } series)
		{
			return null;
		}

		using var doc = await Ask($"/api/v2/catalog/series/{E(series)}/seasons?image_size=medium", CancellationToken.None);
		return doc is null ? null : [.. Items(doc.RootElement).Select(x => SiloCatalogMap.Season(x, session.Map, series, seriesName)).OfType<BaseItemDto>().OrderBy(x => x.IndexNumber ?? int.MaxValue)];
	}

	// a season's episodes (Silo lists episodes by the season's id: a series' is 404), in order
	private async Task<List<BaseItemDto>?> SeasonEpisodes(CatalogSession session, Guid seasonId, Guid? seriesId, string? seriesName, CancellationToken cancellationToken = default)
	{
		if (session.Map.Ids.ToNative(seasonId, SiloIdKind.Season) is not { } season)
		{
			return null;
		}

		var series = (seriesId is { } s ? session.Map.Ids.ToNative(s, SiloIdKind.Item) : null) ?? session.Map.SeriesIdOf(season);
		if (series is null)
		{
			return null;
		}

		using var doc = await Ask($"/api/v2/catalog/items/{E(season)}/episodes?image_size=medium", cancellationToken);
		return doc is null ? null : [.. Items(doc.RootElement).Select(x => SiloCatalogMap.Episode(x, session.Map, series, seriesName, season)).OfType<BaseItemDto>()
			.OrderBy(x => x.IndexNumber ?? int.MaxValue)];
	}

	// a library asked whole (every child at once): its titles in bulk pages, at most ChildrenMost
	private async Task<List<BaseItemDto>?> Whole(CatalogSession session, BaseItemDto library)
	{
		if (Native(library.Id!.Value, SiloIdKind.Library) is not { } native)
		{
			return null;
		}

		var pager = Pager($"/api/v2/catalog?library_id={E(native)}&type={TypeOf(library)}&sort={ByName}&image_size=medium", SiloPager.BulkPage, fresh: true);
		var range = await pager.ReadAsync(0, ChildrenMost, withTotal: false, x => SiloCatalogMap.Item(x, session.Map, library.Id), CancellationToken.None);
		return [.. range.Items];
	}

	// a collection's titles: a box set's (getCatalogBoxSet), else the server's or the profile's collection (listCatalogItems by source)
	private async Task<List<BaseItemDto>?> CollectionItems(CatalogSession session, BaseItemDto set)
	{
		if (Native(set.Id!.Value, SiloIdKind.Collection) is not { } native)
		{
			return null;
		}

		var (source, library) = session.Map.CollectionOf(set.Id!.Value) ?? (null!, null);
		if (source == "boxset")
		{
			using var boxSet = await Ask($"/api/v2/catalog/box-sets/{E(native["boxset:".Length..])}?image_size=medium" + (library is null ? "" : "&library_id=" + E(library)), CancellationToken.None);
			return boxSet is null ? null : [.. Items(boxSet.RootElement).Select(x => SiloCatalogMap.Item(x, session.Map)).OfType<BaseItemDto>()];
		}

		// 1.13.1 (the owner's Silo, 2026-12-09: every library collection opened empty, a 200 of 316 bytes): never the library it's listed
		// in. On a catalog read of a collection, library_id is a filter on its titles, and a server collection shows in one library but
		// draws its titles from its rules' libraries (Silo #3711; catalog-api.md "Server smart collection libraries"): a streaming
		// service's list on Movies holds the shows of Shows, or none of the library's own. Without it the read is the collection's whole,
		// on every Silo (before #3711 its rules kept to its own libraries), so no read with it can list more: none is tried
		var sources = source == "user" ? (string[])["user_collection"] : source == "library" ? ["library_collection"] : ["library_collection", "user_collection"];
		List<BaseItemDto>? found = null;
		foreach (var kind in sources)
		{
			try
			{
				var query = $"/api/v2/catalog?source={kind}&collection_id={E(native)}&image_size=medium";
				var range = await Pager(query, SiloPager.BulkPage, fresh: true).ReadAsync(0, ChildrenMost, withTotal: false, x => SiloCatalogMap.Item(x, session.Map), CancellationToken.None);
				found = [.. range.Items];
				if (found.Count > 0)
				{
					return found;
				}

				// 1.13.1: empty, with the source not known: the other source once (a Silo that answers another source's id empty, not 404)
			}
			catch (Exception ex) when (ex is SiloException or JsonException
				&& (found is not null || ex is SiloException { Status: 404 } && kind != sources[^1]))
			{
				// not a collection of this source: the next. Nixie 1.14 (the review of 1.13.1): once a read came back empty, that answer
				// stands whatever the other read throws (a 500, a timeout, a page that doesn't parse), never "Couldn't load"
				if (found is not null && ex is not SiloException { Status: 404 })
				{
					_logger.LogInformation("[silo] a collection's other source didn't answer ({Status} {Code}); its empty answer stands",
						(ex as SiloException)?.Status, (ex as SiloException)?.Code ?? ex.GetType().Name);
				}
			}
		}

		return found;
	}

	// ---- details ----

	public async Task<BaseItemDto?> GetItem(Guid id)
	{
		if (_catalog is not { } session || session.Map.Ids.ToNative(id) is not { } native)
		{
			return null;
		}

		try
		{
			return native.Kind switch
			{
				SiloIdKind.Item or SiloIdKind.Season => await Detail(session, id, native.NativeId, CancellationToken.None),
				SiloIdKind.Person => await PersonDetail(session, native.NativeId),
				SiloIdKind.Library => (await GetUserViews()).FirstOrDefault(x => x.Id == id),
				SiloIdKind.Genre => new BaseItemDto { Id = id, Type = BaseItemDto_Type.Genre, Name = native.NativeId },
				SiloIdKind.Studio => new BaseItemDto { Id = id, Type = BaseItemDto_Type.Studio, Name = native.NativeId },
				SiloIdKind.Collection => Kept(id)?.Item ?? await CollectionPage(session, id, native.NativeId),
				_ => Kept(id)?.Item,
			};
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			_logger.LogInformation("[silo] an item Silo doesn't know (404) was asked for");
			return null;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("an item", ex);
			return null;
		}
	}

	/// <inheritdoc cref="ISiloTitleCheck.IsThereAsync"/>
	public async Task<bool?> IsThereAsync(Guid id, CancellationToken cancellationToken = default)
	{
		if (_catalog is not { } session || session.Map.Ids.ToNative(id) is not { Kind: SiloIdKind.Item } native)
		{
			return null;
		}

		try
		{
			return await Detail(session, id, native.NativeId, cancellationToken).ConfigureAwait(false) is not null ? true : null;
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			return false;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("an item", ex);
			return null;
		}
	}

	// an item's page: catalog/items/{id} at the detail size, in the library it was read in; kept a moment for its trailers and ancestors
	private async Task<BaseItemDto?> Detail(CatalogSession session, Guid id, string contentId, CancellationToken cancellationToken)
	{
		var library = session.Map.LibraryOf(id) is { } lib ? session.Map.Ids.ToNative(lib, SiloIdKind.Library) : null;
		var watch = Stopwatch.StartNew();
		using var doc = await Ask($"/api/v2/catalog/items/{E(contentId)}?image_size=large" + (library is null ? "" : "&library_id=" + E(library)), cancellationToken);
		if (doc is null)
		{
			return null;
		}

		var item = SiloCatalogMap.Item(doc.RootElement, session.Map);
		if (item is not null)
		{
			item.ProviderIds ??= new BaseItemDto_ProviderIds(); // 1.21: read whole, and it has none (SharedIds)
			Keep(id, item, SiloCatalogMap.LocalTrailers(doc.RootElement, session.Map));
		}

		_logger.LogDebug("[silo] an item's page in {Ms} ms", watch.ElapsedMilliseconds);
		SaveIds();
		return item;
	}

	/// <summary>
	/// The review's Minor 5: a collection or box set no read of this session kept (opened from a saved link, after the kept ones turned
	/// over): a box set's own read (<c>catalog/box-sets/{id}</c>); a personal collection's (<c>collections/{id}</c>); a server collection
	/// from its library's collections (<c>library/{id}/collections</c>) when its library is known. Null when none of them knows it.
	/// </summary>
	private async Task<BaseItemDto?> CollectionPage(CatalogSession session, Guid id, string native)
	{
		var (source, library) = session.Map.CollectionOf(id) ?? (null!, null);
		BaseItemDto? set = null;
		if (native.StartsWith("boxset:", StringComparison.Ordinal))
		{
			using var boxSet = await Ask($"/api/v2/catalog/box-sets/{E(native["boxset:".Length..])}?image_size=large" + (library is null ? "" : "&library_id=" + E(library)), CancellationToken.None);
			set = boxSet is null ? null : BoxSet(boxSet.RootElement, session.Map);
		}
		else
		{
			if (source is null or "user")
			{
				try
				{
					using var own = await Ask($"/api/v2/collections/{E(native)}", CancellationToken.None);
					if (own is not null && SiloCatalogMap.Collection(own.RootElement, session.Map) is { } personal)
					{
						session.Map.CollectionIs(id, "user", null);
						set = personal;
					}
				}
				catch (SiloException ex) when (ex.Status == 404 && source is null)
				{
					// not a personal one: a server collection, below
				}
			}

			if (set is null && library is not null)
			{
				using var shelf = await Ask($"/api/v2/library/{E(library)}/collections", CancellationToken.None);
				var found = shelf is not null && SiloCatalogMap.Array(shelf.RootElement, "collections") is { } list
					? list.EnumerateArray().FirstOrDefault(x => SiloCatalogMap.Text(x, "id") == native)
					: default;
				if (found.ValueKind == JsonValueKind.Object && SiloCatalogMap.Collection(found, session.Map) is { } curated)
				{
					session.Map.CollectionIs(id, "library", library);
					set = curated;
				}
			}
		}

		if (set is not null)
		{
			Keep(id, set, []);
			SaveIds();
		}

		return set;
	}

	private async Task<BaseItemDto?> PersonDetail(CatalogSession session, string person)
	{
		using var doc = await Ask($"/api/v2/catalog/people/{E(person)}", CancellationToken.None);
		var dto = doc is null ? null : SiloCatalogMap.Person(doc.RootElement, session.Map);
		SaveIds();
		return dto;
	}

	public async Task<JournalEpisode?> GetItemAsync(Guid itemId, CancellationToken cancellationToken = default)
	{
		if (_catalog is not { } session || session.Map.Ids.ToNative(itemId) is not { Kind: SiloIdKind.Item or SiloIdKind.Season } native)
		{
			return null;
		}

		try
		{
			return JellyfinClient.ToJournal(await Detail(session, itemId, native.NativeId, cancellationToken));
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			_logger.LogWarning("Journal: reading an item failed ({Status} {Code})", (ex as SiloException)?.Status, (ex as SiloException)?.Code);
			return null;
		}
	}

	/// <summary>
	/// The item's folders, nearest first: its season and series (an episode's, a season's), then its library: the one it was read in, else the
	/// one library of its kind, else the one whose catalog finds it by title (at most a few small reads); empty when none says.
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>> GetAncestors(Guid id)
	{
		if (_catalog is not { } session || session.Map.Ids.ToNative(id) is not { Kind: SiloIdKind.Item or SiloIdKind.Season } native)
		{
			return [];
		}

		try
		{
			var item = Kept(id)?.Item ?? await Detail(session, id, native.NativeId, CancellationToken.None);
			if (item is null)
			{
				return [];
			}

			var folders = new List<BaseItemDto>();
			if (item.Type == BaseItemDto_Type.Episode && item.SeasonId is { } season)
			{
				folders.Add(new BaseItemDto { Id = season, Type = BaseItemDto_Type.Season, Name = item.SeasonName, SeriesId = item.SeriesId, SeriesName = item.SeriesName, IndexNumber = item.ParentIndexNumber });
			}

			if (item.SeriesId is { } series)
			{
				folders.Add(new BaseItemDto { Id = series, Type = BaseItemDto_Type.Series, Name = item.SeriesName });
			}

			var title = item.SeriesId is { } of ? of : id;
			if (await LibraryOf(session, title, item.Type == BaseItemDto_Type.Movie ? "movie" : "series", item.SeriesName ?? item.Name) is { } library)
			{
				folders.Add(library);
			}

			return folders;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			_logger.LogDebug("[silo] the folders of an item: {Status} {Code}", (ex as SiloException)?.Status, (ex as SiloException)?.Code);
			return [];
		}
	}

	private async Task<BaseItemDto?> LibraryOf(CatalogSession session, Guid title, string type, string? name)
	{
		var views = await GetUserViews();
		if (session.Map.LibraryOf(title) is { } known && views.FirstOrDefault(x => x.Id == known) is { } read)
		{
			return read;
		}

		var kind = type == "movie" ? BaseItemDto_CollectionType.Movies : BaseItemDto_CollectionType.Tvshows;
		var candidates = views.Where(x => x.CollectionType == kind || x.CollectionType is null).ToList();
		if (candidates.Count == 1)
		{
			session.Map.InLibrary(title, candidates[0].Id!.Value);
			return candidates[0];
		}

		// several libraries of its kind: the one whose catalog finds it by its title (Silo's lists name no library)
		if (string.IsNullOrWhiteSpace(name) || ContentId(session, title, SiloIdKind.Item) is not { } contentId)
		{
			return null;
		}

		foreach (var library in candidates.Take(6))
		{
			if (Native(library.Id!.Value, SiloIdKind.Library) is not { } native)
			{
				continue;
			}

			using var doc = await Ask($"/api/v2/catalog?library_id={E(native)}&type={type}&q={E(name)}&limit=50", CancellationToken.None, optional: true);
			if (doc is not null && Items(doc.RootElement).Any(x => SiloCatalogMap.Text(x, "content_id") == contentId))
			{
				session.Map.InLibrary(title, library.Id!.Value);
				return library;
			}
		}

		return null;
	}

	/// <summary>1.26: the last late lookup of a show's Play (tests wait for it).</summary>
	internal Task PlaySettled { get; private set; } = Task.CompletedTask;

	public async Task<BaseItemDtoQueryResult?> GetSeriesEpisodes(Guid seriesId)
	{
		if (_catalog is not { } session)
		{
			return null;
		}

		try
		{
			// every season's episodes in play order (the seasons in order, specials as season 0 first, as Jellyfin's Shows/Episodes)
			// Nixie 1.23.1: and the episode Silo itself plays next for the series (SeriesNext), read beside them
			var next = SeriesNext(session, seriesId);
			var seasons = await Seasons(session, seriesId, null);
			if (seasons is null)
			{
				return null;
			}

			// Nixie 1.14: a few seasons at once (SeasonsAtOnce), taken in order. The review's Minor 2: a season that doesn't come is asked
			// once more, then left out, and the rest are read (the list used to end there, so an episode of a later season had no Next);
			// none coming fails the read as before (the player asks again, MpvQueue)
			var all = new List<BaseItemDto>();
			var missing = 0;
			for (var at = 0; at < seasons.Count && all.Count < JellyfinClient.EpisodesMost; at += SeasonsAtOnce)
			{
				var batch = await Task.WhenAll(seasons.Skip(at).Take(SeasonsAtOnce).Select(season => SeasonOnceMore(session, season, seriesId)));
				foreach (var episodes in batch)
				{
					if (all.Count >= JellyfinClient.EpisodesMost)
					{
						break;
					}

					if (episodes is null)
					{
						missing++;
						continue;
					}

					all.AddRange(episodes);
				}
			}

			if (missing > 0)
			{
				_logger.LogWarning("[silo] the episodes of {Missing} of {Seasons} seasons didn't come (asked twice); the {Count} read stand", missing, seasons.Count, all.Count);
				if (missing == seasons.Count)
				{
					return null;
				}
			}

			var named = await next;
			string? Id(BaseItemDto x) => x.Id is { } id ? ContentId(session, id, SiloIdKind.Item) : null;
			var home = HomeKey;
			var play = missing == 0 ? await RewatchPlayAsync(session, seriesId, named, all) : new RewatchPlay(null);
			var own = named is null ? null : all.FirstOrDefault(x => Id(x) == named);
			SayPlay(all, play.Episode, own);
			if (play.Late is { } late)
			{
				PlaySettled = TellPlayLateAsync(late, home, seriesId, all, play.Episode ?? own, own, Id);
			}

			SaveIds();
			return new BaseItemDtoQueryResult { Items = all, TotalRecordCount = all.Count + missing, StartIndex = 0 }; // a count above the rows: not all of it came
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a series' episodes", ex);
			return null;
		}
	}

	/// <summary>
	/// Nixie 1.23.1: the episode Silo plays next for a series: the <c>play_content_id</c> of a fresh read of the series (as its page's
	/// Next up reads it, <see cref="NextOf"/>); null when it names none, or the read fails (the episodes then say it themselves,
	/// <see cref="ItemPlay.StartIndex"/>). Silo's episode rows carry no dates, so which of two episodes under way was played last, and
	/// whether one was left behind, only Silo knows. Never throws.
	/// </summary>
	private async Task<string?> SeriesNext(CatalogSession session, Guid seriesId)
	{
		if (ContentId(session, seriesId, SiloIdKind.Item) is not { } series)
		{
			return null;
		}

		try
		{
			using var doc = await Ask($"/api/v2/catalog/items/{E(series)}?image_size=small", CancellationToken.None, optional: true);
			return doc is null ? null : NextOf(doc.RootElement);
		}
		catch (Exception ex) when (ex is SiloException or JsonException or OperationCanceledException)
		{
			return null;
		}
	}

	/// <summary>
	/// Nixie 1.14 (the review's Minor 2): one season's episodes for <see cref="GetSeriesEpisodes"/>, asked once more when the first ask
	/// fails; null when the second fails too (or Silo's ids don't name the season). A refused sign-in or a busy Silo (which the read
	/// already waited out) is not asked again: it fails the whole read.
	/// </summary>
	private async Task<List<BaseItemDto>?> SeasonOnceMore(CatalogSession session, BaseItemDto season, Guid seriesId)
	{
		for (var ask = 1; ; ask++)
		{
			try
			{
				return await SeasonEpisodes(session, season.Id!.Value, seriesId, season.SeriesName);
			}
			catch (Exception ex) when (ex is SiloException { Failure: not (SiloFailure.Refused or SiloFailure.Busy) } or JsonException)
			{
				if (ask >= 2)
				{
					_logger.LogInformation("[silo] a season's episodes didn't come, asked twice ({Status} {Code}); left out", (ex as SiloException)?.Status, (ex as SiloException)?.Code ?? ex.GetType().Name);
					return null;
				}
			}
		}
	}

	/// <summary>
	/// A season's episodes with their versions, for a skip saved to Silo for that season (B3): each episode's page (its versions' file ids
	/// and exact lengths, which the season's list doesn't carry), one after another, at most <see cref="SeasonFilesMost"/>.
	/// </summary>
	public async Task<IReadOnlyList<BaseItemDto>?> GetSeasonEpisodeFiles(Guid seriesId, Guid seasonId, CancellationToken cancellationToken = default)
	{
		if (_catalog is not { } session)
		{
			return null;
		}

		try
		{
			var episodes = await SeasonEpisodes(session, seasonId, seriesId, null, cancellationToken);
			if (episodes is null)
			{
				return null;
			}

			var files = new List<BaseItemDto>();
			foreach (var episode in episodes.Take(SeasonFilesMost))
			{
				cancellationToken.ThrowIfCancellationRequested();
				var detail = ContentId(session, episode.Id!.Value, SiloIdKind.Item) is { } contentId ? await Detail(session, episode.Id.Value, contentId, cancellationToken) : null;
				if (detail is not null)
				{
					detail.SeasonId ??= seasonId;
				}

				files.Add(detail ?? episode); // a page that didn't come: the list's files (lengths in minutes)
			}

			return files;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			_logger.LogWarning("[silo] the episode files of a season: {Status} {Code}", (ex as SiloException)?.Status, (ex as SiloException)?.Code);
			return null;
		}
	}

	public async Task<List<BaseItemDto>> GetLocalTrailers(Guid id)
	{
		if (_catalog is not { } session || session.Map.Ids.ToNative(id) is not { Kind: SiloIdKind.Item } native)
		{
			return [];
		}

		if (Kept(id) is { } kept)
		{
			return [.. kept.Trailers];
		}

		try
		{
			await Detail(session, id, native.NativeId, CancellationToken.None);
			return Kept(id) is { } read ? [.. read.Trailers] : [];
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("an item's trailers", ex);
			return [];
		}
	}

	public async Task<BaseItemDtoQueryResult?> GetSimilarItems(BaseItemDto dto)
	{
		if (dto?.Id is not { } id || _catalog is not { } session || ContentId(session, id, SiloIdKind.Item) is not { } contentId)
		{
			return null;
		}

		try
		{
			using var doc = await Ask($"/api/v2/recommendations/similar/{E(contentId)}?limit=12&image_size=medium", CancellationToken.None, optional: true);
			if (doc is null)
			{
				return null;
			}

			var items = Items(doc.RootElement).Select(x => SiloCatalogMap.Item(x, session.Map)).OfType<BaseItemDto>().ToList();
			SaveIds();
			return new BaseItemDtoQueryResult { Items = items, TotalRecordCount = items.Count, StartIndex = 0 };
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			return new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0, StartIndex = 0 };
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("similar titles", ex);
			return null;
		}
	}

	/// <summary>
	/// S2 for S4's <see cref="GetItemCollections"/> ("Part of"): the collections Silo lists for a film or show
	/// (<c>catalog/items/{id}/collections</c>: the server's, then the profile's own), as box sets; empty when none, or on a failure.
	/// </summary>
	internal async Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken = default)
	{
		if (_catalog is not { } session || ContentId(session, itemId, SiloIdKind.Item) is not { } contentId)
		{
			return [];
		}

		try
		{
			using var doc = await Ask($"/api/v2/catalog/items/{E(contentId)}/collections?image_size=medium", cancellationToken, optional: true);
			var sets = doc is null ? [] : Items(doc.RootElement).Select(x => SiloCatalogMap.Collection(x, session.Map)).OfType<BaseItemDto>().ToList();
			foreach (var set in sets)
			{
				Keep(set.Id!.Value, set, []);
			}

			SaveIds();
			return sets;
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			_logger.LogDebug("[silo] the collections of an item: {Status} {Code}", (ex as SiloException)?.Status, (ex as SiloException)?.Code);
			return [];
		}
	}

	// ---- people ----

	public async Task<BaseItemDtoQueryResult?> GetPersonItems(Guid personId)
	{
		if (_catalog is not { } session || Native(personId, SiloIdKind.Person) is not { } person)
		{
			return null;
		}

		try
		{
			// the person's films and shows (source=person), newest first (sort=-year; ties by name here, as Jellyfin sorts them)
			var range = await Pager($"/api/v2/catalog?source=person&person_id={E(person)}&type=video&sort={NewestFirst}&image_size=medium", SiloPager.BulkPage, fresh: true)
				.ReadAsync(0, ChildrenMost, withTotal: false, x => SiloCatalogMap.Item(x, session.Map), CancellationToken.None);
			var items = range.Items.OrderByDescending(x => x.ProductionYear ?? 0).ThenBy(x => x.SortName, StringComparer.OrdinalIgnoreCase).ToList();
			SaveIds();
			return new BaseItemDtoQueryResult { Items = items, TotalRecordCount = items.Count, StartIndex = 0 };
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a person's titles", ex);
			return null;
		}
	}

	public async Task<BaseItemDtoQueryResult?> GetPersonEpisodes(Guid personId, int start, int limit)
	{
		if (_catalog is not { } session || Native(personId, SiloIdKind.Person) is not { } person)
		{
			return null;
		}

		try
		{
			// newest first (sort=-year, which source=person takes: seen on the QA server), a page at a time, with the total from the first page
			var range = await Pager($"/api/v2/catalog?source=person&person_id={E(person)}&type=episode&sort={NewestFirst}&image_size=medium", limit <= SiloPager.ScreenPage ? SiloPager.ScreenPage : SiloPager.BulkPage, fresh: start <= 0)
				.ReadAsync(Math.Max(0, start), Math.Max(1, limit), withTotal: start <= 0, x => SiloCatalogMap.Card(x, session.Map), CancellationToken.None);
			SaveIds();
			return new BaseItemDtoQueryResult { Items = [.. range.Items], TotalRecordCount = range.Total, StartIndex = start };
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a person's episodes", ex);
			return null;
		}
	}

	// ---- search ----

	public Task<BaseItemDtoQueryResult?> Search(string searchTerm) => Search(searchTerm, JellyfinClient.SuggestionKinds);

	/// <summary>
	/// The matches of these kinds (the results page asks each kind on its own): films and shows by <c>catalog?q=</c> (both at once as
	/// <c>type=video</c>), episodes by <c>type=episode</c>, collections by Silo's box sets, people by <see cref="SearchPeople"/>; in Silo's
	/// relevance order (no sort). None when search is off on the server (<c>catalog/search/capabilities</c>); null when the read failed.
	/// 1.21.1 (R1): kinds Silo has no search for (home videos; box sets it doesn't offer or wasn't asked for), and search switched off,
	/// answer <see cref="NotSearched"/>: no matches and nothing asked, which the results page doesn't count as a search that worked.
	/// </summary>
	public async Task<BaseItemDtoQueryResult?> Search(string searchTerm, IReadOnlyList<BaseItemKind> kinds, int limit = 100)
	{
		if (string.IsNullOrWhiteSpace(searchTerm) || kinds is null || _catalog is not { } session)
		{
			return null;
		}

		if (kinds.Contains(BaseItemKind.Person))
		{
			return await SearchPeople(searchTerm, limit);
		}

		try
		{
			var caps = await SearchCaps();
			if (!SearchOn(caps))
			{
				// the review's Minor 6: no matches, not a failure (null reads as "check this PC's connection")
				_logger.LogInformation("[silo] search is off on this server (its search capabilities): none asked");
				return new NotSearched();
			}

			var items = new List<BaseItemDto>();
			var asked = false; // 1.21.1 (R1): whether any request went out for these kinds
			var type = (kinds.Contains(BaseItemKind.Movie), kinds.Contains(BaseItemKind.Series)) switch
			{
				(true, true) => "video",
				(true, false) => "movie",
				(false, true) => "series",
				_ => null,
			};
			if (type is not null)
			{
				items.AddRange(await Matches(session, searchTerm, type, limit));
				asked = true;
			}

			if (kinds.Contains(BaseItemKind.Episode))
			{
				items.AddRange(await Matches(session, searchTerm, "episode", limit));
				asked = true;
			}

			if (kinds.Contains(BaseItemKind.BoxSet) && caps is { } c && SiloCatalogMap.Bool(c.RootElement, "box_sets") == true)
			{
				using var doc = await Ask($"/api/v2/catalog/box-sets?q={E(searchTerm)}&limit={Math.Clamp(limit, 1, 20)}", CancellationToken.None, optional: true);
				var sets = doc is null ? [] : Items(doc.RootElement).Select(x => BoxSet(x, session.Map)).OfType<BaseItemDto>().ToList();
				asked |= doc is not null; // (null: the hour's reads are spent, so it wasn't asked)
				foreach (var set in sets)
				{
					Keep(set.Id!.Value, set, []); // opened by its id next (GetItem): a box set has no page of its own to read
				}

				items.AddRange(sets);
			}

			if (!asked)
			{
				return new NotSearched();
			}

			SaveIds();
			return new BaseItemDtoQueryResult { Items = items, TotalRecordCount = items.Count, StartIndex = 0 };
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a search", ex);
			return null;
		}
	}

	private async Task<IEnumerable<BaseItemDto>> Matches(CatalogSession session, string term, string type, int limit)
	{
		using var doc = await Ask($"/api/v2/catalog?q={E(term)}&type={type}&limit={Math.Clamp(limit, 1, SiloPager.BulkPage)}&skip_total=true&image_size=medium", CancellationToken.None);
		return doc is null ? [] : [.. Items(doc.RootElement).Select(x => SiloCatalogMap.Item(x, session.Map)).OfType<BaseItemDto>()];
	}

	// a box set of a search (a TMDb collection a library gathers): its own id form, read by getCatalogBoxSet
	private static BaseItemDto? BoxSet(JsonElement e, SiloCatalogContext map)
	{
		if (SiloCatalogMap.Text(e, "id") is not { Length: > 0 } native)
		{
			return null;
		}

		var id = map.Ids.Remember(SiloIdKind.Collection, "boxset:" + native);
		var dto = new BaseItemDto
		{
			Id = id,
			Type = BaseItemDto_Type.BoxSet,
			Name = SiloCatalogMap.Text(e, "title") ?? SiloCatalogMap.Text(e, "name") ?? "",
			Overview = SiloCatalogMap.Text(e, "overview"),
			ChildCount = SiloCatalogMap.Int(e, "movie_count"),
			MovieCount = SiloCatalogMap.Int(e, "movie_count"), // 1.13.1: a box set holds films (an empty page says "films", CollectionBrowse.SetNoun)
			ProductionYear = SiloCatalogMap.Int(e, "first_year"),
			IsFolder = true,
		};

		map.CollectionIs(id, "boxset", SiloCatalogMap.Text(e, "library_id"));

		if (map.Artwork.Note(id, "Primary", SiloCatalogMap.Text(e, "poster_url")) is { } poster)
		{
			dto.ImageTags = new BaseItemDto_ImageTags { AdditionalData = new Dictionary<string, object> { ["Primary"] = poster } };
		}

		return dto;
	}

	public async Task<BaseItemDtoQueryResult?> SearchPeople(string searchTerm, int limit)
	{
		if (string.IsNullOrWhiteSpace(searchTerm) || _catalog is not { } session)
		{
			return null;
		}

		try
		{
			var caps = await SearchCaps();
			var scope = caps is { } c && SiloCatalogMap.Bool(c.RootElement, "people_media_scope") == true ? "&media_scope=video" : "";
			using var doc = await Ask($"/api/v2/catalog/people?q={E(searchTerm)}&limit={Math.Clamp(limit, 1, 100)}{scope}", CancellationToken.None, optional: true);
			if (doc is null)
			{
				return new NotSearched(); // 1.21.1 (R1): the hour's reads are spent, so people weren't asked: not a search that failed
			}

			var people = Items(doc.RootElement).Select(x => SiloCatalogMap.Person(x, session.Map)).OfType<BaseItemDto>().ToList();
			SaveIds();
			return new BaseItemDtoQueryResult { Items = people, TotalRecordCount = people.Count, StartIndex = 0 };
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			Failed("a people search", ex);
			return null;
		}
	}

	/// <summary>Search Hints are none on Silo (a stub), so this is rarely asked: each item's page, at most <see cref="ByIdMost"/>.</summary>
	public async Task<BaseItemDtoQueryResult?> GetSearchItems(IReadOnlyList<Guid> ids)
	{
		if (ids is null || ids.Count == 0)
		{
			return new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 };
		}

		var items = new List<BaseItemDto>();
		foreach (var id in ids.Take(ByIdMost))
		{
			if (await GetItem(id) is { } item)
			{
				items.Add(item);
			}
		}

		return new BaseItemDtoQueryResult { Items = items, TotalRecordCount = items.Count, StartIndex = 0 };
	}

	// catalog/search/capabilities, once a session (a failed read is asked again next time)
	private async Task<JsonDocument?> SearchCaps()
	{
		Task<JsonDocument?> caps;
		lock (_catalogLock)
		{
			if (_searchCaps is null or { IsCompleted: true, Result: null } or { IsFaulted: true })
			{
				_searchCaps = ReadCaps();
			}

			caps = _searchCaps;
		}

		return await caps;
	}

	private async Task<JsonDocument?> ReadCaps()
	{
		try
		{
			return await Ask("/api/v2/catalog/search/capabilities", CancellationToken.None);
		}
		catch (Exception ex) when (ex is SiloException or JsonException)
		{
			_logger.LogDebug("[silo] the search capabilities: {Status} {Code}; search is tried anyway", (ex as SiloException)?.Status, (ex as SiloException)?.Code);
			return null;
		}
	}

	/// <summary>Whether search is on: capabilities that say <c>available</c> and <c>allowed</c>; not known (not read): tried.</summary>
	internal static bool SearchOn(JsonDocument? caps) =>
		caps is null || (SiloCatalogMap.Text(caps.RootElement, "state") is null or "available" && SiloCatalogMap.Bool(caps.RootElement, "allowed") != false);

	// ---- reads ----

	/// <summary>
	/// One read of Silo's API through the session (refreshed, counted in the budget): a busy answer with a short <c>Retry-After</c> is waited
	/// out (the budget holds every read that long) and asked once more. An <paramref name="optional"/> read isn't asked once the hour's
	/// reads are spent (null). Throws <see cref="SiloException"/>: "no_session" before a session.
	/// </summary>
	private async Task<JsonDocument?> Ask(string path, CancellationToken cancellationToken, bool optional = false, [CallerMemberName] string member = "")
	{
		var session = _catalog ?? throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
		if (optional && (session.Budget.Spent || session.Budget.Left > TimeSpan.Zero))
		{
			// pages first: what a page can do without isn't asked once the hour is spent, nor while the account is held
			_logger.LogDebug("[silo] {Member}: not asked (the hour's reads are spent, or a pause holds them: pages first)", member);
			return null;
		}

		return await Read(session, path, cancellationToken);
	}

	/// <summary>
	/// One request: the caller's cancellation and the session's end both stop it, its wait included. The review's Major 2: a pause the
	/// account is held for that is longer than <see cref="BusyWaitMost"/> fails the read at once, with no request (SiloApi would wait it out
	/// before sending, holding every read behind it); a shorter one is waited out, as is one a busy answer asks for, then the read is asked
	/// again (up to <see cref="BusyWaitsMost"/> busy answers a read).
	/// 410/426 <c>client_upgrade_required</c> raises <see cref="SiloUpgrade.Required"/> (once a run).
	/// </summary>
	private async Task<JsonDocument> Read(CatalogSession session, string path, CancellationToken cancellationToken)
	{
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.Ending.Token);
		var token = linked.Token;
		try
		{
			for (var waits = 0; ; waits++)
			{
				try
				{
					HeldTooLong(session);
					var answer = await session.Read(path, token);
					AnswerTrace.Current?.AnswerRead(); // 1.23.10: Silo answered this work
					return answer;
				}
				catch (SiloException busy) when (waits < BusyWaitsMost && busy.Failure == SiloFailure.Busy && busy.Code != HeldCode && (busy.RetryAfter ?? TimeSpan.FromSeconds(1)) <= BusyWaitMost)
				{
					// Retry-After honoured: the budget holds this account's reads that long (SiloApi set it); then asked again. 1.11 (S10, b2):
					// up to BusyWaitsMost times, as the Jellyfin path's client (Kiota's retry handler) waits out a burst of 429s
					var wait = session.Budget.Left > TimeSpan.Zero ? session.Budget.Left : busy.RetryAfter ?? TimeSpan.FromSeconds(1);
					_logger.LogInformation("[silo] Silo asked for a pause ({Status}); asked again in {Seconds:0.0} s", busy.Status, wait.TotalSeconds);
					await session.Budget.Delay(wait, token);
				}
			}
		}
		catch (SiloException failed) when (Noted(failed))
		{
			throw; // (never caught: the filter only notes it)
		}
		catch (SiloException upgrade) when (SiloUpgrade.IsUpgrade(upgrade))
		{
			SiloUpgrade.Notice(upgrade);
			throw;
		}
		catch (OperationCanceledException) when (session.Ending.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
		{
			throw new SiloException(SiloFailure.Refused, 0, code: "no_session"); // the session ended: what any read answers with no session
		}
	}

	/// <summary>
	/// Nixie 1.23.10 (the Libraries review's Major 1): how a catalog read ended, in the trace of the work it belongs to
	/// (<see cref="AnswerTrace"/>), so the page's words are the right side's. Only Home's requests noted theirs: every failed library read
	/// said "Check this PC's connection", whether Silo refused it, was busy, or no longer had the title. The read's last answer only (a busy
	/// answer waited out and then answered isn't a failure). Not an ended sign-in or a Nixie too old for the server: those have their own
	/// words elsewhere. An exception filter that never catches.
	/// </summary>
	private static bool Noted(SiloException failed)
	{
		if (AnswerTrace.Current is not { } trace || failed.Code == "no_session" || SiloUpgrade.IsUpgrade(failed))
		{
			return false;
		}

		if (failed.Code == HeldCode)
		{
			trace.Withhold(AnswerWithheld.Paused); // nothing was sent: Silo's pause is still running
		}
		else if (failed.Failure == SiloFailure.Unreachable)
		{
			trace.NoAnswer();
		}
		else if (failed.Status > 0)
		{
			trace.Answered((System.Net.HttpStatusCode)failed.Status, "application/json");
		}

		return false;
	}

	// the code of a read failed at once because the account is held longer than BusyWaitMost (no request was sent)
	private const string HeldCode = "held";

	private static void HeldTooLong(CatalogSession session)
	{
		if (session.Budget.Left is var left && left > BusyWaitMost)
		{
			throw new SiloException(SiloFailure.Busy, 429, left, code: HeldCode);
		}
	}

	/// <summary>
	/// The pager of a query at a page size. The review's Major 1: a read from the start (<paramref name="fresh"/>: a library page's first
	/// page, a person's or a collection's list) lets go of every pager of that query, so its cursors, window (Silo's insertion fence) and
	/// total are the ones of now; the pager's own time limit (<see cref="SiloPager.KeptFor"/>) covers the reads between.
	/// </summary>
	private SiloPager Pager(string query, int size, bool fresh = false)
	{
		var session = _catalog ?? throw new SiloException(SiloFailure.Refused, 0, code: "no_session");
		lock (_pagers)
		{
			if (fresh)
			{
				foreach (var key in _pagers.Keys.Where(x => x.Query == query).ToList())
				{
					_pagers.Remove(key);
				}
			}

			if (!_pagers.TryGetValue((query, size), out var pager))
			{
				if (_pagers.Count >= 32)
				{
					_pagers.Clear();
				}

				pager = new SiloPager((path, ct) => Read(session, path, ct), query, size);
				_pagers[(query, size)] = pager;
			}

			return pager;
		}
	}

	private void Keep(Guid id, BaseItemDto item, List<BaseItemDto> trailers)
	{
		lock (_details)
		{
			if (_details.Count >= 64)
			{
				_details.Clear();
			}

			_details[id] = (item, trailers);
		}
	}

	private (BaseItemDto Item, List<BaseItemDto> Trailers)? Kept(Guid id)
	{
		lock (_details)
		{
			return _details.TryGetValue(id, out var kept) ? kept : null;
		}
	}

	// the server's id map, saved at most every IdsSavedEvery while browsing (and at the end)
	private void SaveIds()
	{
		var now = Stopwatch.GetTimestamp();
		if (_catalog is { } session && Stopwatch.GetElapsedTime(Interlocked.Read(ref _idsSavedAt), now) >= IdsSavedEvery)
		{
			Interlocked.Exchange(ref _idsSavedAt, now);
			session.Map.Ids.Flush();
		}
	}

	private string? Native(Guid id, SiloIdKind kind) => _catalog?.Map.Ids.ToNative(id, kind);

	// an item's content id (a season's too): from its Guid, decoded or from the map
	private static string? ContentId(CatalogSession session, Guid id, SiloIdKind kind) =>
		session.Map.Ids.ToNative(id, kind) ?? session.Map.Ids.ToNative(id, SiloIdKind.Season);

	private static IEnumerable<JsonElement> Items(JsonElement root) =>
		SiloCatalogMap.Array(root, "items") is { } items ? items.EnumerateArray() : [];

	private static string TypeOf(BaseItemDto library) => library.CollectionType switch
	{
		BaseItemDto_CollectionType.Movies => "movie",
		BaseItemDto_CollectionType.Tvshows => "series",
		_ => "video",
	};

	private static string E(string value) => Uri.EscapeDataString(value);

	// a read that failed: what and how (status and problem code: never a path's query, a URL or a token). No session (the catalog not
	// begun, or ended meanwhile) is no failure of Silo's: a debug line
	private void Failed(string what, Exception ex)
	{
		var silo = ex as SiloException;
		if (silo?.Code == "no_session")
		{
			_logger.LogDebug("[silo] {What}: no native session", what);
			return;
		}

		if (SiloUpgrade.Notice(silo))
		{
			// the review's Major 3: not a failure of this read but of this Nixie's age (S1's shell says "update Nixie")
			_logger.LogWarning("[silo] {What}: the server needs a newer Nixie ({Status} {Code})", what, silo!.Status, silo.Code);
			return;
		}

		_logger.LogWarning("[silo] {What} could not be read: {Failure} {Status} {Code}", what, silo?.Failure.ToString() ?? ex.GetType().Name, silo?.Status, silo?.Code);
	}
}
