using System.Collections.ObjectModel;
using System.Diagnostics;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.13 (D2): For you, a Movies or Shows library's rows (<see cref="LibraryForYou"/>'s notes), and the genre page a Genres tile
/// opens (<see cref="LibraryGenre"/>). The strip's "For you", beside All, shows the rows; clicked again, or any other entry of the strip,
/// it shows the grid again, as the user left it (its sort and filters are never touched by For you). The view is kept per server, user
/// and library (<see cref="LibraryModes"/>); Back, Forward and R keep it (<see cref="LibraryPlace.ForYou"/>).
/// </summary>
public partial class LibraryViewModel
{
	// ---- the genre page ----------------------------------------------------------------------------------------------------

	// the genre a Genres tile opened (null: the library itself); set once, by the page's parameter
	private LibraryGenre? _genre;

	/// <summary>The genre this page shows across its library (a Genres tile's page); null for the library itself.</summary>
	public LibraryGenre? GenreView => _genre;

	/// <summary>A Genres tile's page: one genre of the library, in the library's grid.</summary>
	public bool IsGenreView => _genre is not null;

	// Back's and R's place: the genre page's own, never its library's
	private Guid? PlaceKey => _genre?.PlaceKey ?? _library?.Id;

	// the genre page keeps only its genre's titles (every count, the Filter menu's lists and the presets are then the genre's)
	// 1.14 (the review's Minor 4): never one marked Not interested (the index's marks; For you's rows leave them out too)
	private bool InScope(BaseItemDto dto) =>
		_genre is not { } genre || dto.Genres?.Any(x => string.Equals(x?.Trim(), genre.Genre, StringComparison.OrdinalIgnoreCase)) == true
			&& !(dto.Id is { } id && _genreLeftOut.Contains(id));

	// the titles marked Not interested, kept off a genre page (the index's; none without one)
	private IReadOnlySet<Guid> _genreLeftOut = new HashSet<Guid>();

	/// <summary>
	/// 1.14 (the review's Major 1): a genre page's titles, from the library index on this PC (in memory, else saved), never the server's
	/// pages: they were read whole and the genre's kept here (about 190 requests on 190,000 titles; an old genre showed placeholders for
	/// minutes). The library's titles of its kind with the genre, but those marked Not interested, as cards made off the window's thread.
	/// Null when the index doesn't hold the library yet: the page then reads the server's pages and keeps the genre's, as 1.13 did.
	/// </summary>
	private async Task<IReadOnlyList<BaseItemViewModel>?> GenreTitlesAsync(BaseItemDto library, CancellationToken cancellationToken)
	{
		_genreLeftOut = new HashSet<Guid>();
		if (_genre is not { } genre || library.Id is not { } id || Index is not { } index)
		{
			return null;
		}

		var watch = Stopwatch.StartNew();
		var snapshot = index.Current;
		if (snapshot is null)
		{
			try
			{
				snapshot = await index.SavedAsync();
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				_logger?.LogWarning("[library] a genre page: the saved index couldn't be read ({Error}); the server's pages instead", ex.GetType().Name);
			}
		}

		if (snapshot is null || !Mine(snapshot))
		{
			_logger?.LogInformation("[library] {Genre} in {Library}: no library index on this PC yet; the server's pages instead", genre.Genre, CollectionNames.DisplayView(library));
			return null;
		}

		var kind = LibraryModes.KindOf(library);
		var resuming = ResumePointsAsync(cancellationToken); // 1.14.1 (BH-1141-m3): read beside the index's titles
		var (titles, leftOut) = await Task.Run(() => (ForYouBuild.GenreTitles(snapshot, id, kind, genre.Genre), NotInterestedTitles.LeftOut(snapshot)), cancellationToken);
		_genreLeftOut = leftOut;
		if (titles is null)
		{
			_logger?.LogInformation("[library] {Genre} in {Library}: the library index hasn't this library yet; the server's pages instead", genre.Genre, CollectionNames.DisplayView(library));
			return null;
		}

		// 1.14.1 (BH-1141-m3): the titles under way show how far in they are; the page waits at most GenreResumeWait more for them (a server slow
		// to answer leaves the bars off, never the page)
		var resume = await Task.WhenAny(resuming, Task.Delay(GenreResumeWait, cancellationToken)) == resuming ? await resuming : null;

		// the cards made behind the window too (19,000 of a genre at real scale)
		var cards = await Task.Run(() => titles.Select(x => BaseItemViewModel.FromDto(ForYouBuild.GridDto(x, resume))).ToList(), cancellationToken);
		_logger?.LogInformation("[library] {Genre} in {Library}: {Count} titles from the library index on this PC in {Ms} ms", genre.Genre, CollectionNames.DisplayView(library),
			cards.Count, watch.ElapsedMilliseconds);
		return cards;
	}

	/// <summary>1.14.1 (BH-1141-m3): how much longer than its titles a genre page waits for the resume list (then its cards show no bars).</summary>
	internal TimeSpan GenreResumeWait { get; set; } = TimeSpan.FromSeconds(1.5);

	/// <summary>
	/// 1.14.1 (BH-1141-m3): the user's titles under way, by id (the server's resume list: Continue watching's See all read, one page for most;
	/// a server whose rows are read whole, Silo, its Continue watching row), for a genre page's cards. Null when it couldn't be read.
	/// </summary>
	private async Task<IReadOnlyDictionary<Guid, UserItemDataDto>?> ResumePointsAsync(CancellationToken cancellationToken)
	{
		try
		{
			var items = await JellyfinClient.GetContinueWatchingAll(cancellationToken) ?? (await JellyfinClient.GetContinueWatching())?.Items;
			return items?.Where(x => x?.Id is not null && x.UserData is not null).GroupBy(x => x.Id!.Value).ToDictionary(g => g.Key, g => g.First().UserData!);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			return null; // the bars are left off
		}
	}

	// a genre page opened anew: its genre's unwatched titles, the newest first (as the user left it on Back and R: its place)
	private void GenreDefaults()
	{
		_puttingBack = true; // (not the user's: nothing is kept for the library)
		try
		{
			OneOrder(() =>
			{
				InPlaylistOrder = false;
				Order = SortOrder.Descending;
				SortBy = ItemSortBy.DateCreated;
			});
			Filter.Unwatched = _genre?.Unwatched != false; // a genre with nothing unwatched: every title
		}
		finally
		{
			_puttingBack = false;
		}
	}

	// ---- the view ------------------------------------------------------------------------------------------------------------

	/// <summary>How the library is shown: its grid (All, the default) or For you's rows.</summary>
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
	[CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(IsForYou))]
	public partial LibraryMode Mode { get; private set; }

	/// <summary>For you's rows are shown (the grid, its toolbar, its filters and its A to Z are not).</summary>
	public bool IsForYou => Mode == LibraryMode.ForYou;

	/// <summary>The strip has "For you": a Movies or Shows library (not a genre page, a playlist or a box set).</summary>
	public bool OffersForYou => _genre is null && LibraryModes.Offers(_library);

	/// <summary>For you's rows, in order: Genres, New in this library, Because you watched, the categories, Franchises.</summary>
	public ObservableCollection<ForYouRow> ForYouRows { get; } = [];

	/// <summary>What For you shows while its rows aren't there.</summary>
	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
	[CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(ForYouText))]
	[CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasForYouText))]
	[CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(IsForYouMaking))]
	[CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(CanRetryForYou))]
	public partial ForYouState ForYouState { get; private set; }

	/// <summary>For you's line while it has no rows: reading the library for the first time, its read failed (and why), or nothing to show.</summary>
	public string ForYouText => ForYouState switch
	{
		ForYouState.Reading => ForYouWords.ReadingText,
		ForYouState.Failed => _forYouFailure,
		ForYouState.Empty => ForYouWords.EmptyText,
		_ => "",
	};

	public bool HasForYouText => ForYouText.Length > 0;

	/// <summary>1.14 (the review's Minor 5): the read of the library for these rows failed: the line says why, with Try again.</summary>
	public bool CanRetryForYou => ForYouState == ForYouState.Failed;

	// why the read failed, in the cause's words (LoadMessages: this PC's connection, the server's own problem, Nixie's)
	private string _forYouFailure = "";

	/// <summary>1.14 (the review's Minor 5): Try again, after the read of the library for these rows failed.</summary>
	public void RetryForYou()
	{
		if (IsForYou && ForYouState == ForYouState.Failed)
		{
			ForYouLoaded = LoadForYouAsync();
		}
	}

	/// <summary>The rows are being made: their placeholders show.</summary>
	public bool IsForYouMaking => ForYouState == ForYouState.Making;

	/// <summary>The last For you build (tests wait for it); done at once when none was asked.</summary>
	public Task ForYouLoaded { get; private set; } = Task.CompletedTask;

	/// <summary>Where the keyboard was in For you when the page was left (the row's key, the card's place), for Back; set by the page.</summary>
	public (string Row, int Index, double Offset)? ForYouLeftAt { get; set; }

	/// <summary>The user's pick: For you, or the grid as they left it. Kept for this library on this PC.</summary>
	public void ShowForYou(bool on)
	{
		var mode = on && OffersForYou ? LibraryMode.ForYou : LibraryMode.All;
		if (_library?.Id is { } library && OffersForYou)
		{
			LibraryModes.Save(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, library, mode);
		}

		SetMode(mode);
	}

	// the view, as asked (the user's, a kept one, Back's); the rows are made when first shown
	private void SetMode(LibraryMode mode)
	{
		if (mode == LibraryMode.ForYou && !OffersForYou)
		{
			mode = LibraryMode.All;
		}

		var changed = Mode != mode;
		Mode = mode;
		UpdatePresets();
		if (mode == LibraryMode.ForYou)
		{
			if (changed || ForYouState == ForYouState.Idle)
			{
				ForYouLoaded = LoadForYouAsync();
			}
		}
		else
		{
			StopForYou();
		}
	}

	// the view a library opens in: Back's or R's (its place), else the one kept for it; a genre page, a playlist: the grid
	private LibraryMode ModeOnOpen(BaseItemDto dto, LibraryPlace? place)
	{
		if (!OffersForYou || dto.Id is not { } library)
		{
			return LibraryMode.All;
		}

		return place is not null ? place.ForYou ? LibraryMode.ForYou : LibraryMode.All
			: LibraryModes.Read(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, library);
	}

	/// <summary>A row's See all: New's opens the grid newest first; a Nixie row's, its collection.</summary>
	public void SeeAll(ForYouRow row)
	{
		switch (row.Kind)
		{
			case ForYouRowKind.New:
				ShowForYou(false);
				if (!IsRecentSort)
				{
					TogglePreset(LibraryPreset.RecentlyAdded);
				}

				break;
			case ForYouRowKind.BecauseYouWatched or ForYouRowKind.Category when row.Collection is { } collection:
				OpenCollection?.Invoke(collection);
				break;
		}
	}

	/// <summary>A tile: a genre's page, or a franchise's collection.</summary>
	public void OpenTile(ForYouTile tile)
	{
		if (tile.Genre is { } genre && _library is { } library)
		{
			OpenGenre?.Invoke(new LibraryGenre(library, genre, tile.HasUnwatched));
		}
		else if (tile.Collection is { } collection)
		{
			OpenCollection?.Invoke(collection);
		}
	}

	/// <summary>
	/// The genres Save as collection keeps: the filters'; on a genre page with none picked, its genre (the page is the genre, not a filter:
	/// "Unwatched" saved from Thriller's page is Unwatched Thriller, never every unwatched title of the library). 1.14 (the review's Minor 3):
	/// with genres picked on a genre page, those alone: the page's genre is saved apart (<see cref="GenreToSave"/>), which every title has
	/// too, as the page showed (Comedy's page with Drama picked is Comedy and Drama; saved as Comedy or Drama it took either).
	/// </summary>
	internal IReadOnlyList<string> GenresToSave() => _genre is { } genre && Filter.Genres.Count == 0 ? [genre.Genre] : [.. Filter.Genres];

	/// <summary>1.14 (the review's Minor 3): the genre page's genre, which every title of the saved collection has (null on a library's page).</summary>
	internal string? GenreToSave => _genre?.Genre;

	/// <summary>Save as collection's suggested name: the filters', a genre page's genre first ("Unwatched Thriller", "Comedy, Drama").</summary>
	public string SuggestedSaveName
	{
		get
		{
			var filter = new LibraryFilter { Unwatched = Filter.Unwatched, Favorites = Filter.Favorites, Preset = Filter.Preset };
			foreach (var genre in (GenreToSave is { } page ? new[] { page } : []).Concat(Filter.Genres).Distinct(StringComparer.OrdinalIgnoreCase))
			{
				filter.Genres.Add(genre);
			}

			foreach (var tag in Filter.Tags)
			{
				filter.Tags.Add(tag);
			}

			foreach (var year in Filter.Years)
			{
				filter.Years.Add(year);
			}

			foreach (var rating in Filter.OfficialRatings)
			{
				filter.OfficialRatings.Add(rating);
			}

			return LibraryPresets.SuggestedName(filter);
		}
	}

	/// <summary>Where a genre tile goes (the page sets it: GlobalCommands.OpenLibraryGenre).</summary>
	public Action<LibraryGenre>? OpenGenre { get; set; }

	/// <summary>Where a Nixie row's See all and a franchise tile go (GlobalCommands.OpenSmartCollection).</summary>
	public Action<SmartCollection>? OpenCollection { get; set; }

	// ---- the rows ------------------------------------------------------------------------------------------------------------

	/// <summary>The index For you's rows are made from; tests give their own (null: the app's).</summary>
	internal IForYouIndex? ForYouIndexSource { get; set; }

	/// <summary>The time For you's rows are made at (tests give their own).</summary>
	internal TimeProvider ForYouTime { get; set; } = TimeProvider.System;

	private IForYouIndex? Index => ForYouIndexSource ?? ForYouIndex.Of(SmartCollectionServices.Index);

	private CancellationTokenSource? _forYouAsk;
	private IForYouIndex? _forYouListening;
	private SynchronizationContext? _forYouContext;
	private IndexSnapshot? _forYouFrom;

	/// <summary>
	/// For you's rows: from the index in memory, else the one saved on this PC (never a server read for them); with neither, the line says
	/// the library is being read (All shows every title meanwhile) and the rows come with the read. The genres and the newest titles show
	/// at once; Nixie's rows (Because you watched, the categories, the franchises) follow, made off the window's thread.
	/// </summary>
	private async Task LoadForYouAsync(IndexSnapshot? given = null)
	{
		_forYouAsk?.Cancel();
		var ask = _forYouAsk = new CancellationTokenSource();
		var token = ask.Token;
		if (_library is not { Id: { } library } dto || Index is not { } index)
		{
			ForYouState = ForYouState.Empty;
			return;
		}

		var watch = Stopwatch.StartNew();
		ListenForYou(index);
		var from = "the index in memory";
		var snapshot = given ?? index.Current;
		if (snapshot is null)
		{
			if (ForYouRows.Count == 0)
			{
				ForYouState = ForYouState.Making;
			}

			try
			{
				snapshot = await index.SavedAsync();
				from = "the index saved on this PC";
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				_logger?.LogWarning("[library] For you: the saved index couldn't be read ({Error})", ex.GetType().Name);
			}

			if (token.IsCancellationRequested)
			{
				return;
			}
		}

		if (snapshot is null || !Mine(snapshot))
		{
			// no index yet: a first read (the rows come with it, Changed); All shows every title meanwhile
			ForYouState = ForYouRows.Count > 0 ? ForYouState.Shown : ForYouState.Reading;
			_ = ReadIndexAsync(index, token);
			return;
		}

		var kind = LibraryModes.KindOf(dto);
		var quick = await ForYouBuild.QuickAsync(snapshot, library, kind); // 1.14 (the review's Minor 6): made once an index, off the window's thread
		if (token.IsCancellationRequested)
		{
			return;
		}

		_forYouFrom = snapshot;
		var made = BuildQuickRows(quick, kind, dto);
		ForYouSources.Said(_logger, $"first, from {from}", watch, made);
		if (made == 0)
		{
			ForYouState = ForYouState.Empty;
			return;
		}

		ForYouState = ForYouState.Shown;

		// Nixie's rows, after the first ones
		// 1.14 (the review's Minor 7): a franchise the server already has as a collection (its box set) shows once, as the box set (as the
		// Collections page, Home and the Libraries page do)
		var picks = await ForYouBuild.PicksAsync(snapshot, library, kind, ForYouNow(), CollectionSettings.KindsOff(SmartCollectionServices.Settings ?? _localSettings),
			boxed: BoxedFranchisesAsync, weeks: SmartCollectionServices.Store, log: _logger);
		if (token.IsCancellationRequested)
		{
			return;
		}

		var silo = await SiloBecauseAsync(snapshot, library, kind, token);
		if (token.IsCancellationRequested)
		{
			return;
		}

		BuildPickRows(picks, silo);
		ForYouSources.Said(_logger, $"in all, from {from}", watch, ForYouRows.Count);
	}

	private DateTimeOffset ForYouNow() => ForYouTime.GetLocalNow();

	// the index's sign-in is the one shown (another server's or user's is never shown: BH-171-m6)
	private bool Mine(IndexSnapshot snapshot) =>
		snapshot.Key is not { } key || key == HomeCache.FileKey(JellyfinClient.BaseUrl ?? "", JellyfinClient.UserId);

	// the first read of the index for these rows (Changed brings them). 1.14 (the review's Minor 5): a read that failed says why, with Try
	// again (it said it was reading for good); one that came in without a Changed for it (an index already had) makes the rows itself
	private async Task ReadIndexAsync(IForYouIndex index, CancellationToken token)
	{
		IndexSnapshot? read = null;
		string? failure = null;
		try
		{
			read = await index.GetAsync(CancellationToken.None);
			if (read is null)
			{
				failure = LoadMessages.CheckServer();
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_logger?.LogWarning("[library] For you: the library index couldn't be read ({Error})", ex.GetType().Name);
			failure = LoadMessages.Failed("these rows", ex).Message;
		}

		if (token.IsCancellationRequested || ForYouState != ForYouState.Reading)
		{
			return; // left, another view, or the rows came (Changed)
		}

		if (failure is not null)
		{
			_logger?.LogWarning("[library] For you: the library index wasn't read; the page says why, with Try again");
			_forYouFailure = ForYouWords.Failed(failure);
			ForYouState = ForYouState.Failed;
		}
		else if (read is not null && Mine(read))
		{
			ForYouLoaded = LoadForYouAsync(read);
		}
	}

	// the TMDb ids of the server's collections (box sets): a franchise one of them is shows once, as it. None when they can't be read (the
	// franchises all show, as before)
	private async Task<IReadOnlySet<string>?> BoxedFranchisesAsync()
	{
		try
		{
			using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			return (await JellyfinClient.GetBoxSets(limit.Token))?.Items?.Select(x => IndexEntry.ProviderId(x, "Tmdb")).OfType<string>().ToHashSet() ?? [];
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_logger?.LogDebug("[library] For you: the server's collections didn't answer ({Error}); every franchise shows", ex.GetType().Name);
			return null;
		}
	}

	// Silo's own Because you watched for the title played last, on a native Silo sign-in (the silo2 stream's hook); null: Nixie's own
	private async Task<(string Title, IReadOnlyList<BaseItemDto> Items)?> SiloBecauseAsync(IndexSnapshot snapshot, Guid library, IndexKind kind, CancellationToken token)
	{
		// 1.14 (the review's Minor 6): the title played last found off the window's thread (a pass over the index)
		if (ForYouSources.SiloBecauseWatched is not { } ask
			|| await Task.Run(() => ForYouSources.LastPlayed(snapshot, library, kind), CancellationToken.None) is not { } watched)
		{
			return null;
		}

		try
		{
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
			limit.CancelAfter(TimeSpan.FromSeconds(8));
			var found = await ask(JellyfinClient, watched.ToDto(), limit.Token);
			var leftOut = await Task.Run(() => NotInterestedTitles.LeftOut(snapshot), CancellationToken.None);
			var items = found?.Where(x => x.Id is { } id && id != watched.Id && !leftOut.Contains(id)).Take(ForYouBuild.RowMost).ToList();
			return items is { Count: > 0 } ? ($"Because you watched {watched.Name}", items) : null;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_logger?.LogDebug("[library] For you: Silo's Because you watched didn't answer ({Error}); Nixie's own shows", ex.GetType().Name);
			return null;
		}
	}

	// a card for a title of the index: the grid's own when it is loaded (its marks are the server's latest), else the index's
	private BaseItemViewModel CardOf(IndexEntry entry) =>
		_byId.TryGetValue(entry.Id, out var loaded) ? loaded : BaseItemViewModel.FromDto(entry.ToDto());

	private BaseItemViewModel CardOf(BaseItemDto dto) =>
		dto.Id is { } id && _byId.TryGetValue(id, out var loaded) ? loaded : BaseItemViewModel.FromDto(dto);

	private int BuildQuickRows(ForYouShelves quick, IndexKind kind, BaseItemDto library)
	{
		var rows = new List<ForYouRow>();
		if (quick.Genres.Count > 0)
		{
			var genres = Row("genres", ForYouRowKind.Genres, ForYouWords.GenresTitle);
			Fill(genres.Tiles, [.. quick.Genres.Select(g => new ForYouTile(g.Name, ForYouWords.Count(g.Count, kind), ForYouWords.GenreName(g, kind), g.Cover?.ToDto(), Genre: g.Name,
				HasUnwatched: g.Unwatched > 0))]);
			rows.Add(genres);
		}

		if (quick.New.Count > 0)
		{
			var fresh = Row("new", ForYouRowKind.New, ForYouWords.NewTitle(CollectionNames.DisplayView(library)));
			Fill(fresh.Items, [.. quick.New.Select(CardOf)]);
			fresh.HasSeeAll = quick.Titles > quick.New.Count; // 1.14 (the review's Minor 6): counted with the rows, off the window's thread
			rows.Add(fresh);
		}

		// the rows Nixie made last time stay (in place) until the new ones come
		rows.AddRange(ForYouRows.Where(x => x.Kind is not (ForYouRowKind.Genres or ForYouRowKind.New)));
		Arrange(rows);
		return rows.Count;
	}

	private void BuildPickRows(ForYouPicks picks, (string Title, IReadOnlyList<BaseItemDto> Items)? silo)
	{
		// 1.14 (the review's Minor 6): the rows' entries came with them (made off the window's thread); this was a pass over the whole index
		List<BaseItemViewModel> Cards(SmartCollection collection) =>
			[.. collection.ItemIds.Select(picks.EntryOf).OfType<IndexEntry>().Take(ForYouBuild.RowMost).Select(CardOf)];

		var rows = ForYouRows.Where(x => x.Kind is ForYouRowKind.Genres or ForYouRowKind.New).ToList();
		if (silo is { } fromSilo)
		{
			var row = Row("silo:because", ForYouRowKind.BecauseYouWatched, fromSilo.Title);
			Fill(row.Items, [.. fromSilo.Items.Select(CardOf)]);
			rows.Add(row);
		}
		else
		{
			foreach (var like in picks.BecauseYouWatched)
			{
				var row = Row(like.Id, ForYouRowKind.BecauseYouWatched, ForYouBuild.BecauseTitle(like));
				Fill(row.Items, Cards(like));
				row.Collection = like;
				row.HasSeeAll = like.ItemIds.Count > row.Items.Count;
				if (row.Items.Count > 0)
				{
					rows.Add(row);
				}
			}
		}

		foreach (var category in picks.Categories)
		{
			var row = Row(category.Id, ForYouRowKind.Category, category.Title);
			Fill(row.Items, Cards(category));
			row.Collection = category;
			row.HasSeeAll = category.ItemIds.Count > row.Items.Count;
			if (row.Items.Count > 0)
			{
				rows.Add(row);
			}
		}

		if (picks.Franchises.Count > 0)
		{
			var franchises = Row("franchises", ForYouRowKind.Franchises, ForYouWords.FranchisesTitle);
			Fill(franchises.Tiles, [.. picks.Franchises.Select(f => new ForYouTile(f.Title, f.CountText, ForYouWords.FranchiseName(f),
				f.Cover.FirstOrDefault() is { } cover ? CardOf(cover).Dto : picks.EntryOf(f.ItemIds[0])?.ToDto(), Collection: f))]);
			rows.Add(franchises);
		}

		Arrange(rows);
		if (ForYouRows.Count > 0)
		{
			ForYouState = ForYouState.Shown;
		}
	}

	// a row of this key made before is made again in place (the cards drawn and the keyboard on one stay); a new one otherwise
	private ForYouRow Row(string key, ForYouRowKind kind, string title)
	{
		if (ForYouRows.FirstOrDefault(x => x.Key == key && x.Kind == kind) is { } kept)
		{
			kept.Title = title;
			return kept;
		}

		return new ForYouRow(key, kind, title);
	}

	// the rows in this order, the same row objects where they were (a moved one moves; one gone goes)
	private void Arrange(IReadOnlyList<ForYouRow> rows)
	{
		for (var i = ForYouRows.Count - 1; i >= 0; i--)
		{
			if (!rows.Contains(ForYouRows[i]))
			{
				ForYouRows.RemoveAt(i);
			}
		}

		for (var i = 0; i < rows.Count; i++)
		{
			var at = ForYouRows.IndexOf(rows[i]);
			if (at == i)
			{
				continue;
			}

			if (at >= 0)
			{
				ForYouRows.Move(at, i);
			}
			else
			{
				ForYouRows.Insert(i, rows[i]);
			}
		}
	}

	// a row's cards or tiles become these (unchanged ones untouched: no redraw, the keyboard stays on its card)
	private static void Fill<T>(ObservableCollection<T> into, IReadOnlyList<T> items)
	{
		if (into.Count == items.Count && into.Zip(items).All(x => Same(x.First, x.Second)))
		{
			return;
		}

		into.Clear();
		foreach (var item in items)
		{
			into.Add(item);
		}

		static bool Same(T a, T b) => (a, b) switch
		{
			(BaseItemViewModel x, BaseItemViewModel y) => x.Id == y.Id,
			(ForYouTile x, ForYouTile y) => x.Title == y.Title && x.Detail == y.Detail && x.Cover?.Id == y.Cover?.Id,
			_ => Equals(a, b),
		};
	}

	// ---- the index's news, while For you is shown -----------------------------------------------------------------------------

	private void ListenForYou(IForYouIndex index)
	{
		if (ReferenceEquals(_forYouListening, index))
		{
			return;
		}

		StopListening();
		_forYouListening = index;
		_forYouContext = SynchronizationContext.Current;
		index.Changed += OnForYouIndexChanged;
	}

	private void StopListening()
	{
		if (_forYouListening is { } index)
		{
			index.Changed -= OnForYouIndexChanged;
			_forYouListening = null;
		}
	}

	// a whole index came in (a first read done, or one read again): the rows again from it, on the thread the library shows on
	private void OnForYouIndexChanged(object? sender, IndexSnapshot snapshot)
	{
		if (snapshot.Reading is not null)
		{
			return; // a first read's pages: the rows wait for the whole read (the line says it's being read)
		}

		void Again()
		{
			if (IsForYou && _forYouListening is not null && !ReferenceEquals(snapshot, _forYouFrom) && Mine(snapshot))
			{
				ForYouLoaded = LoadForYouAsync(snapshot);
			}
		}

		if (_forYouContext is { } context && context != SynchronizationContext.Current)
		{
			context.Post(_ => Again(), null);
		}
		else
		{
			Again();
		}
	}

	// the grid is shown, or the page left: no build on its way, no index heard (the rows made stay for the way back)
	private void StopForYou()
	{
		_forYouAsk?.Cancel();
		StopListening();
		if (ForYouState is ForYouState.Making or ForYouState.Reading or ForYouState.Failed && ForYouRows.Count == 0)
		{
			ForYouState = ForYouState.Idle;
		}
	}
}
