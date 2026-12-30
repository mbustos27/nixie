using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Reactive.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicData.Binding;
using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace FluentFin.Core.ViewModels;

public partial class LibraryViewModel : ObservableObject, INavigationAware, IKeptOnBack
{
	// Nixie 1.4.1 (big libraries): every title loaded, by id (a title a later page brings again is kept once) and in the
	// server's order; the grid's list is made from them here (it was DynamicData's SortAndBind, which reset the grid for any
	// batch over 25 titles: each page would have redrawn every card and dropped the keyboard's card)
	private readonly Dictionary<Guid, BaseItemViewModel> _byId = [];
	private readonly List<BaseItemViewModel> _all = [];
	private readonly ShownItems _shown = [];
	private readonly ReadOnlyObservableCollection<BaseItemViewModel> _items;

	// Nixie 1.14.5 (190,000 titles): the Filter menu's values counted as each title comes in, and the A to Z kept as the grid's list
	// changes: neither reads every title again for a page, nor for the last page
	private readonly FacetTally _tally = new();
	private readonly LetterRuns _letterRuns = new();

	/// <summary>Nixie 1.4.1: where a big library's pages are logged (each page's time, a try again, the end).</summary>
	private readonly ILogger<LibraryViewModel>? _logger;

	public LibraryViewModel(IJellyfinClient jellyfinClient, ILocalSettingsService? localSettings = null, ILogger<LibraryViewModel>? logger = null,
		ILibraryPresetSource? presetSource = null, ISavedFilters? savedFilters = null, Journal.IMyRatings? myRatings = null)
	{
		JellyfinClient = jellyfinClient;
		_localSettings = localSettings;
		_logger = logger;
		MyRatings = myRatings; // 1.12 (silo, B4): "My rating" in Sort, where the server keeps ratings
		// 1.6 colpage: the presets strip's Nixie collections and Save as collection (the collections stream registers both)
		PresetSource = presetSource;
		SavedFilters = savedFilters;
		Presets = [.. LibraryPreset.Builtin.Select(p => new LibraryPresetState(p, p.Kind == LibraryPresetKind.All, p.Name))];
		_items = new(_shown);

		// tie-break so equal keys (e.g. unrated, never played) keep a stable order
		// Nixie 1.3.1: a playlist keeps its own order until a sort is picked (InPlaylistOrder)
		// 1.12 (silo, B4): and again when the user's ratings change under "My rating" (RatingsVersion)
		this.WhenAnyValue(x => x.SortBy, x => x.Order, x => x.InPlaylistOrder, x => x.RatingsVersion)
			.Select(x => (IComparer<BaseItemViewModel>)(x.Item3 ? PlaylistComparer() : GetComparer((x.Item1, x.Item2))).ThenByAscending(LibraryBrowse.SortKey).ThenByAscending(i => i.Id ?? Guid.Empty))
			.Subscribe(x =>
			{
				if (_sortBatch)
				{
					_batched = x; // 1.12.5: the key and the direction set together are one new order (OneOrder)
					return;
				}

				NewOrder(x);
			});

		Filter.WhenAnyPropertyChanged()
			.Subscribe(x =>
			{
				if (_filterBatch)
				{
					_filterBatched = true; // 1.23.10: several filters set together are one change (OneFilterChange)
					return;
				}

				FilterChanged();
			});
		ListenToMarks(); // 1.23.10

		// 1.13 (the review of the qol stream, Minor 4): Unwatched changed by anything but a Nixie collection's preset (its chip, the
		// Filter menu, Clear) is the user's again
		Filter.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(LibraryFilter.Unwatched) && !_collectionSetsUnwatched)
			{
				_unwatchedByCollection = false;
			}
		};
	}

	private void FilterChanged()
	{
		UserMoved();
		Show(resort: false); // 1.12.5: a big library sorted already is only filtered
		FiltersChanged();
		KeepFilters(); // Nixie 1.13 (qol #16)
	}

	// Nixie 1.23.10 (the Libraries review's Minor 5): Clear set eight filters one by one, and each went over the whole library (the grid,
	// the Filter menu's counts): at least four times with nothing on (an empty list's Clear still says it changed), once more for each
	// switch that was on. Set together they are one change, and none when nothing changed (as OneOrder does for the sort)
	private bool _filterBatch;
	private bool _filterBatched;

	private void OneFilterChange(Action set)
	{
		if (_filterBatch)
		{
			set();
			return;
		}

		_filterBatch = true;
		_filterBatched = false;
		try
		{
			set();
		}
		finally
		{
			_filterBatch = false;
		}

		if (_filterBatched)
		{
			_filterBatched = false;
			FilterChanged();
		}
	}

	// Seaglass 1.1.4 (layout audit, item 6): one continuously scrolling grid, as every streaming app has, not pages of 100
	// under a numbered pager: every title is here (Nixie 1.4.1: read from the server a page at a time, LibraryPageReader),
	// sorted and filtered here, and the grid (an ItemsRepeater) draws only the cards near the view

	/// <summary>A new sort: the grid in its order (Nixie 1.12.5: a big library's made behind the window), the A to Z and the presets with it.</summary>
	private void NewOrder(IComparer<BaseItemViewModel> comparer)
	{
		var started = Stopwatch.GetTimestamp(); // 1.12.5: the sort's time, in the log
		_comparer = comparer; // Seaglass 1.1.4: the A-Z jump orders the library the same way
		UserMoved();
		Show(sortStarted: started);
		UpdateBrowse();
		UpdatePresets(); // 1.6 colpage: Recently added lights with its sort
		if (!IsSorting && _all.Count > 0)
		{
			LogSorted(_all.Count, Stopwatch.GetElapsedTime(started), Stopwatch.GetElapsedTime(started));
		}
	}

	// 1.12.5: the key, the direction and a playlist's own order set together (a pick sets two of them) make one new order, not one each:
	// a pick sorted a big library twice
	private bool _sortBatch;
	private IComparer<BaseItemViewModel>? _batched;

	private void OneOrder(Action set)
	{
		if (_sortBatch)
		{
			set();
			return;
		}

		_sortBatch = true;
		try
		{
			set();
		}
		finally
		{
			_sortBatch = false;
		}

		if (_batched is { } comparer)
		{
			_batched = null;
			NewOrder(comparer);
		}
	}

	/// <summary>
	/// The grid's titles again from every title loaded: those the filters let through, in the sort's order. Nixie 1.12.5: a library of
	/// <see cref="SortBehindFrom"/> titles or more is put in a new order behind the window (<see cref="Behind"/>); with
	/// <paramref name="resort"/> false (only the filters changed) one in its order already is only filtered.
	/// </summary>
	private void Show(bool resort = true, long sortStarted = 0)
	{
		if (_comparer is not { } comparer || _all.Count < SortBehindFrom)
		{
			StopSorting();
			_ordered = null;
			_unfolded = 0;
			_shown.SyncTo(Ordered());
			// Seaglass scrolling: the cards in the (filtered) library, for Narrator's "n of m"
			TotalCount = _shown.Count;
			return;
		}

		if (!resort && IsSorting && ReferenceEquals(_sortingBy, comparer))
		{
			_landsAsPages = false; // (the review of 5894db4b: a fold on its way lands as the filter's: its count said, the grid from its top)
			return; // the order on its way is filtered as it lands
		}

		if (!resort && !IsSorting && _unfolded == 0 && _ordered is { } ordered && ReferenceEquals(_orderedBy, comparer) && ordered.Count == _all.Count)
		{
			ShowOrdered(ordered); // a filter: the order kept, filtered here (no sort)
			return;
		}

		Behind(comparer, sortStarted == 0 ? Stopwatch.GetTimestamp() : sortStarted, fold: false);
	}

	// ---- Nixie 1.12.5 (the owner, 2026-12-08: the window froze about 35 s right after a sort was picked on a library page; 191,000 titles in
	// the library index): a big library put in a new order behind the window, never on it -----------------------------------------------

	/// <summary>
	/// From this many titles a new order is made behind the window: the grid keeps the order it shows until the new one lands (a fraction of
	/// a second for 190,000 titles), and nothing waits for it. Under it, at once as ever (a few milliseconds). From it too, the pages that
	/// come after a sort the server doesn't read in (their titles go all through the grid) are folded into its order behind the window.
	/// </summary>
	internal int SortBehindFrom { get; set; } = 5_000;

	/// <summary>
	/// The time from an order shown to the first fold of later pages into it while the library loads; it doubles at each fold after (at
	/// most <see cref="FoldGapMost"/>), and <see cref="FoldGapPerTitle"/> more a title (<see cref="FoldWait"/>). Each fold redraws the
	/// cards in view (Editorial's lines: 0.5 to 2 s in a dev build): a fold every second or two held the window most of the time while a
	/// big library loaded; a few minutes' load now folds some eight times, the last as the last page comes.
	/// </summary>
	internal TimeSpan FoldGap { get; set; } = TimeSpan.FromSeconds(2);

	internal TimeSpan FoldGapMost { get; set; } = TimeSpan.FromSeconds(30);

	internal TimeSpan FoldGapPerTitle { get; set; } = TimeSpan.FromMilliseconds(0.02);

	/// <summary>The time between the order shown (or the last fold) and the next fold, after <paramref name="folds"/> folds into this order.</summary>
	internal TimeSpan FoldWait(int folds, int titles) =>
		TimeSpan.FromTicks(Math.Min(FoldGapMost.Ticks, FoldGap.Ticks * (1L << Math.Clamp(folds, 0, 20)))) + (FoldGapPerTitle * titles);

	/// <summary>
	/// An order is being made behind the window (a new sort, or later pages folded in): pages that come meanwhile go into the library,
	/// and into the grid when it lands.
	/// </summary>
	[ObservableProperty]
	public partial bool IsSorting { get; private set; }

	/// <summary>The last order made behind the window, once it is shown (tests wait for it); done at once when there is none.</summary>
	public Task Sorted { get; private set; } = Task.CompletedTask;

	// each order made behind the window is numbered: one that lands after a newer order, a filter shown at once or a new load is dropped
	private int _sortVersion;
	private IComparer<BaseItemViewModel>? _sortingBy;

	// a big library: the titles the grid's order holds, in the order of _orderedBy (kept so a filter needs no sort, and later pages are
	// merged into it): the first _ordered.Count of _all
	private List<BaseItemViewModel>? _ordered;
	private IComparer<BaseItemViewModel>? _orderedBy;

	// the titles of _all the grid's order doesn't hold yet (the last ones): they came while an order was made, or in pages to fold in
	private int _unfolded;
	private bool _foldQueued;
	private bool _landsAsPages; // the order on its way is a fold, and lands as the pages' (no filter changed meanwhile)
	private long _lastFold;
	private int _folds; // the folds since the order was shown (FoldWait)

	private void StopSorting()
	{
		_sortVersion++;
		_sortingBy = null;
		IsSorting = false;
	}

	/// <summary>
	/// Every title in <paramref name="comparer"/>'s order, made on another thread: the later titles merged into the order kept when it
	/// is this one, else all of them sorted; shown when it lands. A <paramref name="fold"/> lands as a page does (the place kept).
	/// </summary>
	private void Behind(IComparer<BaseItemViewModel> comparer, long started, bool fold)
	{
		var version = ++_sortVersion;
		_sortingBy = comparer;
		_landsAsPages = fold;
		IsSorting = true;
		var count = _all.Count;
		var culture = System.Globalization.CultureInfo.CurrentCulture; // a text key compares as it does on this thread
		Func<bool> stale = () => Volatile.Read(ref _sortVersion) != version;
		Task<List<BaseItemViewModel>?> making;
		if (_ordered is { } ordered && ReferenceEquals(_orderedBy, comparer) && ordered.Count <= count)
		{
			var later = _all.GetRange(ordered.Count, count - ordered.Count);
			making = Task.Run(() => LibrarySort.Folded(ordered, later, comparer, culture, stale));
		}
		else
		{
			var titles = _all.ToArray();
			making = Task.Run(() => LibrarySort.Sorted(titles, comparer, culture, stale));
		}

		Sorted = LandAsync(making, count, comparer, version, started, fold);
	}

	private async Task LandAsync(Task<List<BaseItemViewModel>?> making, int count, IComparer<BaseItemViewModel> comparer, int version, long started, bool fold)
	{
		List<BaseItemViewModel>? sorted = null;
		try
		{
			sorted = await making; // (back on the window's thread)
		}
		catch (Exception ex)
		{
			// a title changed under the sort (its keys read twice apart): made here instead
			_logger?.LogWarning("[library] a sort behind the window failed ({Error}): sorted on it instead", ex.GetType().Name);
		}

		if (version != _sortVersion)
		{
			return; // a newer order, a filter shown at once, or a new load took over
		}

		var landed = Stopwatch.GetTimestamp();
		sorted ??= [.. _all.Take(count).Order(comparer)];
		_sortingBy = null;
		_ordered = sorted;
		_orderedBy = comparer;
		_unfolded = _all.Count - count; // the pages that came meanwhile: folded in next
		IsSorting = false; // (the pages see it first: a grid that had the keyboard hands it to the first card, as for any new order)
		UpdatingFromPage = fold && _landsAsPages; // a fold is the pages' (the place and the keyboard kept, the count not read out)
		try
		{
			ShowOrdered(sorted);
			FollowRequest(); // a card asked for keeps the request, where the new order put it
			// the titles that came since the last count (those it folded in, or a new order's pages that waited for a fold), not every
			// title again (the review of 5894db4b: a new order's landing counted none, and the counts stayed short until the next page)
			CountAdded();
			UpdateBrowse();
		}
		finally
		{
			UpdatingFromPage = false;
		}

		OnPropertyChanged(nameof(CanSaveFilter));
		PlaceArrived();
		_lastFold = Stopwatch.GetTimestamp();
		_folds = fold ? _folds + 1 : 0; // (a new order starts the waits again)
		if (_unfolded > 0)
		{
			FoldLater();
		}
		else if (!IsLoadingMore)
		{
			ArriveAfterRead(); // every page came while it was made
		}

		if (fold)
		{
			_logger?.LogDebug("[library] later pages folded in: {Count} titles in order, {Ms} ms ({Window} ms of it on the window)",
				count, (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds, (int)Stopwatch.GetElapsedTime(landed).TotalMilliseconds);
		}
		else
		{
			LogSorted(count, Stopwatch.GetElapsedTime(started), Stopwatch.GetElapsedTime(landed));
		}
	}

	/// <summary>
	/// The titles not in the grid's order yet folded in behind the window: at once when every page is in (or <paramref name="now"/>), else
	/// after the gap since the last fold.
	/// </summary>
	private void FoldLater(bool now = false)
	{
		if (IsSorting || (_foldQueued && !now) || _unfolded == 0 || _comparer is null)
		{
			return; // (a landing folds in what came meanwhile)
		}

		var wait = now ? TimeSpan.Zero : FoldDue();
		if (wait <= TimeSpan.Zero)
		{
			Behind(_comparer, Stopwatch.GetTimestamp(), fold: true);
			return;
		}

		_foldQueued = true;
		_ = FoldAfterAsync(wait, _sortVersion);
	}

	/// <summary>How long until the next fold is due (none: due now; every page in, or the first page still on its way).</summary>
	private TimeSpan FoldDue() =>
		IsLoadingMore && !IsLoading ? FoldWait(_folds, _all.Count) - Stopwatch.GetElapsedTime(_lastFold) : TimeSpan.Zero;

	/// <summary>The wait before a fold (tests: one that wakes early).</summary>
	internal Func<TimeSpan, Task> FoldDelay { get; set; } = static wait => Task.Delay(wait);

	// The review of 5894db4b (Blocker): a loop that waits at least a whole millisecond each time, and calls FoldLater only once the wait is
	// over. A wait of under a millisecond is a Task.Delay(0), done at once: a timer that woke with under 1 ms of the gap left had FoldLater
	// and this call each other until the gap ran out, and the stack overflowed (Nixie closed; 4 runs of 4 with 0.7 to 0.9 ms left)
	private async Task FoldAfterAsync(TimeSpan wait, int version)
	{
		try
		{
			do
			{
				await FoldDelay(TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(wait.TotalMilliseconds)))); // (back on the window's thread)
				wait = version == _sortVersion ? FoldDue() : TimeSpan.Zero; // (a timer can wake a little early; pages since add to the gap)
			}
			while (wait > TimeSpan.Zero);
		}
		finally
		{
			_foldQueued = false;
		}

		FoldLater(); // (nothing while an order is on its way, which folds in what came meanwhile as it lands)
	}

	/// <summary>Every page in: the grid holds every title once the last fold has landed (the counts and the first card's keyboard then say so).</summary>
	private async Task FoldedAsync(CancellationTokenSource loading)
	{
		while (ReferenceEquals(_loading, loading) && (IsSorting || _unfolded > 0))
		{
			FoldLater(now: true); // (a fold waiting for its gap: now)
			if (!IsSorting)
			{
				return;
			}

			await Sorted;
		}
	}

	/// <summary>The grid: the titles of <paramref name="ordered"/> the filters let through, in its order.</summary>
	private void ShowOrdered(List<BaseItemViewModel> ordered)
	{
		_shown.SyncTo([.. ordered.Where(Filter.IsVisible)]);
		TotalCount = _shown.Count;
	}

	/// <summary>The sort's time, at the normal level: its order, the count, how long until the grid showed it and its part on the window (no title).</summary>
	private void LogSorted(int count, TimeSpan took, TimeSpan onWindow) =>
		_logger?.LogInformation("[library] sorted by {Order}: {Count} titles in {Ms} ms ({Window} ms of it on the window)",
			InPlaylistOrder ? PlaylistOrderName : LibraryBrowse.SortText(SortBy, Order), count, (int)took.TotalMilliseconds, (int)onWindow.TotalMilliseconds);
	// end 1.12.5

	/// <summary>Titles read from the server, kept once each by id; returns those new to the library.</summary>
	private List<BaseItemViewModel> Add(IEnumerable<BaseItemDto> dtos)
	{
		var added = new List<BaseItemViewModel>();
		foreach (var dto in dtos)
		{
			var key = dto.Id ?? Guid.Empty;
			if (_byId.ContainsKey(key))
			{
				continue; // a page brought a title again (the library changed between pages; a playlist lists one twice)
			}

			if (!InScope(dto))
			{
				continue; // Nixie 1.13 (D2): a genre page keeps its genre's titles only
			}

			var item = BaseItemViewModel.FromDto(dto);
			lock (_marksLock)
			{
				_byId[key] = item;
			}

			_all.Add(item);
			_tally.Add(item); // Nixie 1.14.5
			added.Add(item);
		}

		return added;
	}

	// Nixie 1.14 (the review of foryou's Major 1): titles whose cards were made behind the window (a genre page's, from the library index)
	private void AddMade(IReadOnlyList<BaseItemViewModel> made)
	{
		foreach (var item in made)
		{
			var key = item.Dto.Id ?? Guid.Empty;
			if (_byId.ContainsKey(key) || !InScope(item.Dto))
			{
				continue;
			}

			lock (_marksLock)
			{
				_byId[key] = item;
			}

			_all.Add(item);
			_tally.Add(item); // Nixie 1.14.5
		}
	}

	/// <summary>
	/// Nixie 1.4.1: a page after the first: its titles go into the grid where the sort puts them, one by one (each card
	/// already drawn stays, and so does the keyboard on it); the Filter menu's counts, the counts and the A to Z follow.
	/// </summary>
	private void AddPage(IReadOnlyList<BaseItemDto> page)
	{
		var started = _pageParts[0] = Stopwatch.GetTimestamp();
		Array.Clear(_pageParts, 1, _pageParts.Length - 1);
		var readBefore = _letterRuns.TitlesRead;
		try
		{
			AddPageNow(page);
		}
		finally
		{
			// Nixie 1.14.3 (rule 10, detailed logging): a page's time on the window, a count only
			var took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
			_logger?.LogDebug("[perf] library page: {Count} titles in ({Total} in all), {Ms:0.0} ms on the window", page.Count, _all.Count, took);
			if (took >= SlowPageMs)
			{
				// Nixie 1.14.5: a page that held the window, part by part (the cards made; placed in the grid with what the grid's own
				// listeners did; the Filter menu's counts; the bar: its counts and the A to Z); a part not reached is 0. The A to Z's titles
				// read too (the review): a page's own as a rule, more when a server's page lands mid-grid (the A to Z reads on from there)
				_logger?.LogDebug("[perf] library page held the window {Ms:0} ms: cards made {Made:0.0}, placed {Placed:0.0}, counted {Counted:0.0}, the bar {Bar:0.0} ms; the A to Z read {Read} titles",
					took, PartMs(1), PartMs(2), PartMs(3), PartMs(4), _letterRuns.TitlesRead - readBefore);
			}
		}
	}

	// Nixie 1.14.5: when a page's parts ended (0: its start)
	private readonly long[] _pageParts = new long[5];

	internal double SlowPageMs { get; set; } = 100; // (a test sets 0: every page's line)

	private void PagePart(int part) => _pageParts[part] = Stopwatch.GetTimestamp();

	private double PartMs(int part)
	{
		var before = part - 1;
		while (before > 0 && _pageParts[before] == 0)
		{
			before--;
		}

		return _pageParts[part] == 0 ? 0 : Stopwatch.GetElapsedTime(_pageParts[before], _pageParts[part]).TotalMilliseconds;
	}

	private void AddPageNow(IReadOnlyList<BaseItemDto> page)
	{
		var added = Add(page);
		PagePart(1);
		if (IsSorting || _unfolded > 0 || Scatters(added))
		{
			// Nixie 1.12.5: an order on its way, or a page whose titles go all through a big library's grid (a sort the server doesn't
			// read in): the titles are folded into the grid's order behind the window, a few pages at once (FoldLater). Each one went in
			// one by one, and every line of the grid was made again: the window froze for whole seconds at a time, page after page
			_unfolded += added.Count;
			UpdatingFromPage = true;
			try
			{
				UpdateBrowse(gridSame: true); // the count of titles in
			}
			finally
			{
				UpdatingFromPage = false;
			}

			FoldLater();
			return;
		}

		if (_comparer is { } comparer)
		{
			added.Sort(comparer);
		}

		// 1.12.5: a big library's titles in order, kept: the page merged in (a filter then needs no sort)
		if (_ordered is { } ordered && _comparer is { } by && ReferenceEquals(_orderedBy, by))
		{
			_ordered = LibrarySort.Merge(ordered, added, by);
		}

		var shown = added.Where(Filter.IsVisible).ToList();
		UpdatingFromPage = true;
		try
		{
			_shown.InsertSorted(shown, _comparer);
			FollowRequest();
			TotalCount = _shown.Count;
			PagePart(2);
			CountAdded(); // 1.12.5: the page's titles, not every title again
			PagePart(3);
			UpdateBrowse();
			PagePart(4);
		}
		finally
		{
			UpdatingFromPage = false;
		}

		PlaceArrived();
	}

	/// <summary>
	/// Nixie 1.12.5: a big library's page whose titles would go all through the grid (more than a few before its last card), not after it.
	/// </summary>
	private bool Scatters(List<BaseItemViewModel> added)
	{
		if (_comparer is not { } comparer || _all.Count < SortBehindFrom || _shown.Count == 0)
		{
			return false;
		}

		var last = _shown[^1];
		var before = 0;
		foreach (var item in added)
		{
			if (comparer.Compare(item, last) < 0 && ++before > ScatteredFrom)
			{
				return true;
			}
		}

		return false;
	}

	private const int ScatteredFrom = 24;

	/// <summary>
	/// Nixie 1.4.1: what changes now comes from a page arriving, not from the user (the applied-filter row's live count is
	/// not read out for each page; it is for the user's own filter change, loading or not).
	/// </summary>
	public bool UpdatingFromPage { get; private set; }

	/// <summary>
	/// Nixie 1.4.1: the card asked for now is a place put back late (its page came after the grid showed): the page focuses
	/// it only when the keyboard is in the grid or nowhere; anywhere else (the search box, the toolbar) the grid only
	/// scrolls to it. The page reads it with <see cref="FocusRequest"/>, as <see cref="ArrivalFocus"/>.
	/// </summary>
	public bool LateFocus { get; set; }

	/// <summary>Nixie 1.3.1: each item's place in the playlist (the server's order), while a playlist is shown.</summary>
	private Dictionary<Guid, int> _playlistPlaces = [];

	private SortExpressionComparer<BaseItemViewModel> PlaylistComparer()
	{
		var places = _playlistPlaces;
		return SortExpressionComparer<BaseItemViewModel>.Ascending(x => places.TryGetValue(x.Id ?? Guid.Empty, out var place) ? place : int.MaxValue);
	}

	/// <summary>
	/// Nixie 1.3.1: a playlist is shown in its own order (the user's, as the server keeps it), until a sort is picked. The
	/// Sort button then says "Playlist order", and there is no A-Z jump.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SortName), nameof(SortButtonName))]
	public partial bool InPlaylistOrder { get; private set; }

	/// <summary>The Sort button's name for the playlist's own order.</summary>
	public const string PlaylistOrderName = "Playlist order";

	private SortExpressionComparer<BaseItemViewModel> GetComparer((ItemSortBy, SortOrder) sortDescription)
	{
		if (KeyComparer(sortDescription.Item1, sortDescription.Item2) is { } key)
		{
			return key; // 1.12.3: a key a server can sort by
		}

		return sortDescription switch
		{
			// 1.12 (silo, B4): the user's stars, the rated titles first either way (lowest first starts with the lowest rated, not the
			// hundreds not rated), the rest by title
			// (the ratings read once a sort: a comparison reads no session)
			(LibraryBrowse.MyRating, var order) when MyRatings?.Now() is { } ratings => order == SortOrder.Descending
				? SortExpressionComparer<BaseItemViewModel>.Ascending(x => Unrated(ratings, x)).ThenByDescending(x => RatingOf(ratings, x))
				: SortExpressionComparer<BaseItemViewModel>.Ascending(x => Unrated(ratings, x)).ThenByAscending(x => RatingOf(ratings, x)),
			(LibraryBrowse.WatchlistOrder, var order) => WatchlistComparer(order), // 1.12 (B6)

			_ => SortExpressionComparer<BaseItemViewModel>.Ascending(LibraryBrowse.SortKey),
		};
	}

	/// <summary>
	/// Nixie 1.12.3: the order of a Sort menu key a server can sort by (every key but Nixie's own), by that key alone (no tie-break); null
	/// for Nixie's own. The grid's order (with its ties by title), and the check that a server sent a page in it.
	/// </summary>
	internal static SortExpressionComparer<BaseItemViewModel>? KeyComparer(ItemSortBy sortBy, SortOrder order)
	{
		return (sortBy, order) switch
		{
			// Nixie 1.3.1: by the sort name, so "The Matrix" files under M (LibraryBrowse.SortKey)
			(ItemSortBy.Name, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(LibraryBrowse.SortKey),
			(ItemSortBy.CommunityRating, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.CommunityRating ?? 0),
			(ItemSortBy.CriticRating, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.CriticRating ?? 0),
			(ItemSortBy.DateCreated, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.DateCreated ?? new DateTimeOffset()),
			(ItemSortBy.DatePlayed, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.UserData?.LastPlayedDate ?? new DateTimeOffset()),
			(ItemSortBy.PlayCount, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.UserData?.PlayCount ?? 0),
			(ItemSortBy.PremiereDate, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.PremiereDate ?? new DateTimeOffset()),
			(ItemSortBy.Runtime, SortOrder.Ascending) => SortExpressionComparer<BaseItemViewModel>.Ascending(x => x.RunTimeTicks ?? 0),

			(ItemSortBy.Name, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(LibraryBrowse.SortKey),
			(ItemSortBy.CommunityRating, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.CommunityRating ?? 0),
			(ItemSortBy.CriticRating, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.CriticRating ?? 0),
			(ItemSortBy.DateCreated, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.DateCreated ?? new DateTimeOffset()),
			(ItemSortBy.DatePlayed, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.UserData?.LastPlayedDate ?? new DateTimeOffset()),
			(ItemSortBy.PlayCount, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.UserData?.PlayCount ?? 0),
			(ItemSortBy.PremiereDate, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.PremiereDate ?? new DateTimeOffset()),
			(ItemSortBy.Runtime, SortOrder.Descending) => SortExpressionComparer<BaseItemViewModel>.Descending(x => x.RunTimeTicks ?? 0),

			_ => null,
		};
	}

	// ---- 1.12 (silo, B4): "My rating" ----

	/// <summary>The user's ratings ("My rating" in Sort), where the server keeps them; null in tests that give none.</summary>
	public Journal.IMyRatings? MyRatings { get; }

	/// <summary>Whether Sort offers "My rating" now (a native Silo sign-in, its journal open).</summary>
	public bool OffersMyRating => MyRatings?.Offered == true;

	/// <summary>The keys Sort offers now, in its order: the watchlist's on a Silo sign-in (B6), "My rating" last where it is offered.</summary>
	/// <remarks>
	/// Nixie 1.23.10 (the Libraries review's Major 3): not "Date played" or "Play count" where the cards carry neither (native Silo:
	/// <see cref="IJellyfinClient.CardsLackPlays"/>). Both were offered there, and the grid stayed A to Z under "Date played · newest first".
	/// </remarks>
	public IReadOnlyList<ItemSortBy> SortKeys => LibraryBrowse.SortKeysWith(watchlist: HasWatchlist, myRating: OffersMyRating, plays: !LacksPlays);

	/// <summary>
	/// Whether this page's cards lack a last play and a play count: the server's own cards do on native Silo, but a genre page's cards are
	/// made from the library index on this PC, which keeps both (1.23.10, the review round: both sorts worked there and were hidden with
	/// the library's). Only while the index hasn't the library does a genre page show the server's cards (<see cref="_serverCards"/>).
	/// </summary>
	private bool LacksPlays => JellyfinClient.CardsLackPlays && (!IsGenreView || _serverCards);

	// a genre page whose titles came from the server's pages (no library index on this PC yet)
	private bool _serverCards;

	/// <summary>Bumped when the user's ratings change under "My rating": the grid is sorted again.</summary>
	[ObservableProperty]
	public partial int RatingsVersion { get; private set; }

	private SynchronizationContext? _ratingsContext;
	private bool _listeningToRatings;

	private static int RatingOf(IReadOnlyDictionary<Guid, int> ratings, BaseItemViewModel item) => item.Id is { } id ? ratings.GetValueOrDefault(id) : 0;

	private static int Unrated(IReadOnlyDictionary<Guid, int> ratings, BaseItemViewModel item) => RatingOf(ratings, item) > 0 ? 0 : 1;

	// while the library is shown: a rating changed (a sync brought Silo's, another window rated one) sorts the grid again, on its thread
	private void ListenToRatings(bool listen)
	{
		if (MyRatings is not { } ratings || listen == _listeningToRatings)
		{
			return;
		}

		_listeningToRatings = listen;
		if (listen)
		{
			_ratingsContext = SynchronizationContext.Current;
			ratings.Changed += OnRatingsChanged;
		}
		else
		{
			ratings.Changed -= OnRatingsChanged;
		}
	}

	private void OnRatingsChanged(object? sender, EventArgs e)
	{
		if (_ratingsContext is { } context && context != SynchronizationContext.Current)
		{
			context.Post(_ => Resort(), null);
		}
		else
		{
			Resort();
		}

		void Resort()
		{
			if (_listeningToRatings && SortBy == LibraryBrowse.MyRating && !InPlaylistOrder)
			{
				RatingsVersion++;
			}
		}
	}

	// Back to the kept library: the grid follows the ratings again, and "My rating" is sorted by the ratings now (one changed on a
	// title's page while the library wasn't listening), or by title once the sign-in no longer offers it
	private void RatingsBack()
	{
		ListenToRatings(true);
		if (SortBy != LibraryBrowse.MyRating || InPlaylistOrder)
		{
			return;
		}

		if (OffersMyRating)
		{
			RatingsVersion++;
		}
		else
		{
			SetSort(ItemSortBy.Name, SortOrder.Ascending);
		}
	}

	// a key Sort doesn't offer now ("My rating" kept from a Silo sign-in that has ended) is the title order
	// 1.23.10: nor a sort by plays the cards don't carry (kept from a Jellyfin sign-in, or from before 1.23.10)
	private ItemSortBy Offered(ItemSortBy sortBy) =>
		(sortBy == LibraryBrowse.MyRating && !OffersMyRating) || (sortBy is ItemSortBy.DatePlayed or ItemSortBy.PlayCount && LacksPlays) ? ItemSortBy.Name : sortBy;
	// end 1.12 (silo, B4)

	public ReadOnlyObservableCollection<BaseItemViewModel> Items => _items;

	// ---- Seaglass 1.1.4: what the bar says, the A-Z jump, and the way back to the card the user left -------------------

	private IComparer<BaseItemViewModel>? _comparer;
	private BaseItemDto? _library;

	/// <summary>Nixie 1.21: the library its toolbar's Shuffle takes (films, shows or both); null where there is none (a playlist, a genre, music).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanShuffle))]
	public partial BaseItemDto? Shuffles { get; private set; }

	public bool CanShuffle => Shuffles is not null;

	private readonly ILocalSettingsService? _localSettings;

	/// <summary>The sort in use, as its menu says it ("Title").</summary>
	public string SortName => InPlaylistOrder ? PlaylistOrderName : LibraryBrowse.SortName(SortBy);

	/// <summary>Nixie 1.4.0 (item 8): what the Sort button shows in every theme: "Title · A to Z", "Date added · newest first".</summary>
	public string SortText => InPlaylistOrder ? PlaylistOrderName : LibraryBrowse.SortText(SortBy, Order);

	/// <summary>The direction in words: "A to Z", "newest first".</summary>
	public string DirectionWords => LibraryBrowse.DirectionWords(SortBy, Order);

	/// <summary>The other direction in words: "Z to A", "oldest first".</summary>
	public string OtherDirectionWords => LibraryBrowse.OtherDirectionWords(SortBy, Order);

	/// <summary>Up for ascending, down for descending, beside the sort's name.</summary>
	public string SortGlyph => LibraryBrowse.SortGlyph(Order);

	/// <summary>The Sort button for Narrator, its words first: "Title, A to Z, Sort".</summary>
	public string SortButtonName => InPlaylistOrder ? $"{PlaylistOrderName}, Sort" : LibraryBrowse.SortButtonName(SortBy, Order);

	/// <summary>Every filter on: Unwatched, Favorites, a preset's titles, and the genres, tags, years and ratings picked in Filter.</summary>
	[ObservableProperty]
	public partial int ActiveFilters { get; set; }

	/// <summary>
	/// 1.6 colpage (LB3): what Filter's count counts: the genres, tags, years and ratings picked in it; not what has its own
	/// switch in the presets strip (Unwatched, Favorites, a Nixie collection), which was a third signal for one filter.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(FilterText), nameof(FilterButtonName))]
	public partial int FilterCount { get; set; }

	public string FilterText => LibraryBrowse.FilterText(FilterCount);

	public string FilterButtonName => LibraryBrowse.FilterButtonName(FilterCount);

	/// <summary>"368 movies", or "12 of 368 movies" with filters on.</summary>
	[ObservableProperty]
	public partial string CountText { get; set; } = "";

	/// <summary>Nixie 1.4.0: the library's own count, filters or not ("368 movies"): the head's, while the applied-filter row says what is shown.</summary>
	[ObservableProperty]
	public partial string LibraryCountText { get; set; } = "";

	/// <summary>
	/// Nixie 1.4.0: whether this visit is the page loaded again in place (R, F5: a new view model for the same library), set by
	/// the page: the sort, the filters and the card are put back as for Back (they were lost to a refresh).
	/// </summary>
	public Func<bool>? ReloadedInPlace { get; set; }

	/// <summary>
	/// Nixie 1.4.0 (integration): whether the place put back after R leaves the keyboard alone (the user moved first: a key in
	/// the search box, Down), as the refresh's own restore does; the page asks it before focusing the card. Scrolling back
	/// still happens.
	/// <para>
	/// Nixie 1.4.0 (bug hunt m4: a slow library's first poster took the keyboard out of the search box): for the focus the
	/// load asks for (the arrival's first poster, Back's or R's poster) it is also the app's one arrival rule
	/// (<see cref="LoadFocusYields"/>, every theme's library page alike); never for an A to Z jump, which the user asked for.
	/// The page's own rule, when it sets one, is asked too.
	/// </para>
	/// </summary>
	public Func<bool>? FocusYields
	{
		get => () => FocusYieldsNow(_focusFromLoad, _pageFocusYields?.Invoke() == true, LoadFocusYields?.Invoke(this) == true);
		set => _pageFocusYields = value;
	}

	/// <summary>Nixie 1.4.0 (bug hunt m4): whether the focus asked for leaves the keyboard alone: only a load's, by either rule.</summary>
	public static bool FocusYieldsNow(bool fromLoad, bool pageRule, bool arrivalRule) => fromLoad && (pageRule || arrivalRule);

	/// <summary>
	/// Nixie 1.4.0 (bug hunt m4): the app's one arrival rule for a library's load focus (the app sets it: ArrivalFocus): true when
	/// the keyboard stays where it is (the user moved since the page came, a text box has it, the page was left).
	/// </summary>
	public static Func<LibraryViewModel, bool>? LoadFocusYields { get; set; }

	private Func<bool>? _pageFocusYields;

	// the focus asked for came from the load (the arrival, Back, R), not from an A to Z jump
	private bool _focusFromLoad;

	// ---- Nixie 1.4.0 (the UX review's X4, item 2): the filters on, said; their counts honest; nothing left, said ----------

	/// <summary>Every filter on, one chip each ("Unwatched ✕", "Comedy ✕"), for the applied-filter row.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasAppliedFilters))]
	public partial IReadOnlyList<AppliedFilter> AppliedFilters { get; set; } = [];

	/// <summary>The applied-filter row shows (a filter is on, over a library that has titles).</summary>
	public bool HasAppliedFilters => AppliedFilters.Count > 0 && _all.Count > 0;

	/// <summary>The applied-filter row's count line (a polite live region): "Showing 223 of 320 movies".</summary>
	[ObservableProperty]
	public partial string ShowingText { get; set; } = "";

	/// <summary>The library has titles, and the filters on leave none: said ("No unwatched movies in Comedy"), not a blank grid.</summary>
	[ObservableProperty]
	public partial bool NoMatches { get; set; }

	/// <summary>The no-matches state's title: "No unwatched movies in Comedy".</summary>
	[ObservableProperty]
	public partial string NoMatchesText { get; set; } = "";

	/// <summary>The no-matches state's message.</summary>
	public string NoMatchesMessage => LibraryNoMatches.Message;

	/// <summary>The titles not watched yet among those the other filters leave: the Unwatched switch's count.</summary>
	[ObservableProperty]
	public partial int UnwatchedCount { get; set; }

	/// <summary>A chip's ✕: that one filter off.</summary>
	[RelayCommand]
	public void RemoveFilter(AppliedFilter? filter)
	{
		if (filter is not null)
		{
			Filter.Remove(filter);
		}
	}

	// ---- Nixie 1.4.1 (big libraries): the rest of the library, read after the first page --------------------------------

	/// <summary>
	/// The pages after the first are still being read: the grid has the first titles, and the counts say how many of how
	/// many ("Loading… 1,200 of 25,842 movies"); the sorts, the filters and the A to Z work on the titles in so far.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanLoadRest))]
	public partial bool IsLoadingMore { get; private set; }

	/// <summary>A page failed every try: the library is shown as far as it came, and the counts say the rest did not load (R reads it again).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanLoadRest))]
	public partial bool LoadStopped { get; private set; }

	// ---- Nixie 1.23.10 (the Libraries review's Major 2): a read that stopped part way goes on from where it stopped ----------------

	/// <summary>
	/// The toolbar offers "Load the rest": the read stopped part way (a page failed every try, or the server asked for a pause longer
	/// than a page waits) and its reader can go on from that page. Only R went past it, and R reads the whole library again.
	/// </summary>
	public bool CanLoadRest => LoadStopped && !IsLoadingMore && _reader is { HasFailed: true, IsDone: false, Next: > 0 };

	/// <summary>"Load the rest": reads on from the page the read stopped at, into the grid as it is (its sort, its filters, its place).</summary>
	[RelayCommand]
	public void LoadRest()
	{
		if (!CanLoadRest || _reader is not { } reader || !reader.Resume())
		{
			return;
		}

		_loading?.Cancel(); // (the read that stopped is over; a page left meanwhile cancelled it already)
		var loading = _loading = new CancellationTokenSource();
		LoadStopped = false;
		IsLoadingMore = true;
		UpdateBrowse();
		_logger?.LogInformation("Library {Library}: Load the rest: reading on from {Read} titles", _library?.Name, reader.Next);
		RestLoaded = ReadRestAsync(reader, loading);
	}
	// end 1.23.10

	// ---- Nixie 1.23.11 (1.23.10's known issue: a long wait asked by the server looks like a load that is stuck) --------------------

	/// <summary>
	/// The pause the server asked for that the read is waiting out now, in the count's words ("Silo asked Nixie to wait until
	/// 4:36 PM"); null while none is waited. The count stood still at "Loading… 24,000 of 190,000 movies" for up to two minutes a pause
	/// (ten after "Load the rest"), with nothing to tell it from a load that is stuck.
	/// </summary>
	private string? _waitWords;

	/// <summary>The reader began to wait out a pause (<paramref name="left"/> of it), or the wait is over (zero): said on the window's thread.</summary>
	private void ServerWaits(LibraryPageReader reader, TimeSpan left)
	{
		void Say()
		{
			if (!ReferenceEquals(_reader, reader))
			{
				return; // a newer load's reader is the page's now
			}

			var words = left > TimeSpan.Zero ? LibraryBrowse.WaitWords(LoadMessages.ServerName(), left, DateTimeOffset.Now) : null;
			if (words != _waitWords)
			{
				_waitWords = words;
				UpdateBrowse(gridSame: true);
			}
		}

		if (_marksContext is { } context && context != SynchronizationContext.Current)
		{
			context.Post(_ => Say(), null);
		}
		else
		{
			Say();
		}
	}

	/// <summary>
	/// A read that stopped while the server's pause still runs: the pause in the count's words, so the page says why the rest didn't
	/// load and when "Load the rest" can go on (pressed during a pause longer than a press waits, it stopped again at once with no word).
	/// </summary>
	private string? StoppedWait()
	{
		var left = CanLoadRest ? JellyfinClient.PauseAsked : TimeSpan.Zero;
		if (left <= TimeSpan.Zero)
		{
			return null;
		}

		SayWhenTheWaitIsOver(left);
		return LibraryBrowse.WaitWords(LoadMessages.ServerName(), left, DateTimeOffset.Now);
	}

	/// <summary>How the end of a stopped read's pause is waited for (tests: at once, or when they say).</summary>
	internal Func<TimeSpan, CancellationToken, Task> WaitEndDelay { get; set; } = Task.Delay;

	private CancellationTokenSource? _waitEnd;

	/// <summary>
	/// The review's Minor 2: nothing made the stopped count again when the pause ended, so it still said "asked Nixie to wait until
	/// 4:36 PM" at 5:10 PM. Once, when the pause is over, the count is made again: the plain stopped words, with "Load the rest"
	/// (or the wait again, if the server asked for more meanwhile). Ended with the page and with a new load.
	/// </summary>
	private void SayWhenTheWaitIsOver(TimeSpan left)
	{
		if (_waitEnd is not null)
		{
			return; // already waited for
		}

		var ends = _waitEnd = new CancellationTokenSource();
		var context = _marksContext;

		void Say()
		{
			if (!ReferenceEquals(_waitEnd, ends))
			{
				return; // the page was left, or loaded again
			}

			_waitEnd = null;
			ends.Dispose();
			if (LoadStopped)
			{
				UpdateBrowse(gridSame: true);
			}
		}

		_ = Task.Run(async () =>
		{
			try
			{
				await WaitEndDelay(left + TimeSpan.FromSeconds(1), ends.Token).ConfigureAwait(false);
			}
			catch (Exception)
			{
				return; // ended with the page
			}

			if (context is not null)
			{
				context.Post(_ => Say(), null);
			}
			else
			{
				Say();
			}
		});
	}

	private void ForgetTheWaitsEnd()
	{
		_waitEnd?.Cancel();
		_waitEnd = null;
	}
	// end 1.23.11

	/// <summary>The pages after the first, while they are read (done at once when there are none). Tests wait for it.</summary>
	public Task RestLoaded { get; private set; } = Task.CompletedTask;

	/// <summary>Coming back (Back, R) to a title not in yet: how long more pages are read before the grid shows, so the place comes back as it was.</summary>
	internal TimeSpan PlaceWait { get; set; } = TimeSpan.FromSeconds(3);

	/// <summary>The library's size as the server counted it (the counts say it while the rest loads).</summary>
	private int? _serverTotal;

	/// <summary>The load in progress: a new load (Retry, R) or leaving the page stops it, and its pages are not wanted.</summary>
	private CancellationTokenSource? _loading;

	/// <summary>Back or R to a title whose page has not come yet: it gets the focus when it comes, unless the user moved meanwhile.</summary>
	private LibraryPlace? _pendingPlace;

	private bool _puttingBack;

	/// <summary>The user scrolled, jumped, sorted or filtered: a place still coming is not put back over them.</summary>
	private void UserMoved()
	{
		if (!_puttingBack)
		{
			_pendingPlace = null;
			LateFocus = false; // a jump made before the page took the late place's request is the user's, focused as ever
			_arrivalWaits = false; // 1.12.3: the user took over: the first card isn't given the keyboard after the read
		}
	}

	// ---- Nixie 1.12.3 (the review's Major: a kept sort on a big library opened on a grid that shuffled for a minute) -----------------

	/// <summary>
	/// The library opened anew in a sort its pages don't come in (Nixie's own keys, a key the server doesn't sort by): its first card
	/// gets the keyboard once every page is in (<see cref="ArriveAfterRead"/>), not while titles still land above it.
	/// </summary>
	private bool _arrivalWaits;

	/// <summary>Whether the arrival's focus waits for every page now (tests).</summary>
	internal bool ArrivalWaits => _arrivalWaits;

	/// <summary>The order a load asks the pages in: the sort shown, where the server sorts by its key; else by title.</summary>
	private LibraryOrder AskedOrder() =>
		!InPlaylistOrder && (SortBy, Order) != (ItemSortBy.Name, SortOrder.Ascending) && JellyfinClient.SortsLibraryBy(SortBy) ? new LibraryOrder(SortBy, Order) : LibraryOrder.ByTitle;

	/// <summary>
	/// Whether the pages come in the order shown, so a later page's titles go after the first screen's: asked in it, and the first page
	/// is in it by its key (a server that ignored the sort sends the title order: Silo's Jellyfin layer for Critic rating). By title it
	/// always is (the server's sort names and the app's differ in small ways, never a whole screen).
	/// </summary>
	private bool PagesInOrder(LibraryOrder asked)
	{
		if (InPlaylistOrder || asked != new LibraryOrder(SortBy, Order))
		{
			return false;
		}

		if (SortBy == ItemSortBy.Name || KeyComparer(SortBy, Order) is not { } key)
		{
			return SortBy == ItemSortBy.Name;
		}

		for (var i = 1; i < _all.Count; i++)
		{
			if (key.Compare(_all[i - 1], _all[i]) > 0)
			{
				_logger?.LogInformation("Library {Library}: the server sent the first page out of the order {Order} (title {Index} of {Count}): its pages are sorted here, and the first card takes the keyboard once they're all in",
					_library?.Name, asked, i, _all.Count);
				return false;
			}
		}

		return true;
	}

	/// <summary>Every page is in (or the read stopped): the first card gets the keyboard the arrival held back, unless the user moved meanwhile.</summary>
	private void ArriveAfterRead()
	{
		if (!_arrivalWaits || IsSorting || _unfolded > 0)
		{
			return; // (1.12.5: an order on its way, or titles still to fold in: once it lands)
		}

		_arrivalWaits = false;
		if (_all.Count > 0 && _shown.Count > 0 && FocusRequest < 0)
		{
			ArrivalFocus = true;
			LateFocus = true; // the keyboard elsewhere (the toolbar, the search box) stays there: the grid only goes to its top
			ShowIndex(0, fromLoad: true);
		}
	}
	// end 1.12.3

	/// <summary>The title of a place still coming is in: the grid goes as far down as it was, and the card gets the focus.</summary>
	private void PlaceArrived()
	{
		if (_pendingPlace is not { ItemId: { } id } place || !_byId.TryGetValue(id, out var item))
		{
			return;
		}

		_pendingPlace = null;
		var index = _shown.IndexOf(item);
		if (index >= 0)
		{
			LateFocus = !IsLoading; // while the grid still waits (Back's few pages), it is the place as ever
			ReturnOffset = place.Offset;
			ShowIndex(index, fromLoad: true); // 1.4.0 integration: the load puts it back, so the arrival rule applies
		}
	}

	/// <summary>Every page read after the first, each into the grid as it comes; then the Filter menu's lists from every title.</summary>
	private async Task ReadRestAsync(LibraryPageReader reader, CancellationTokenSource loading, Task<IReadOnlyList<BaseItemDto>?>? onItsWay = null)
	{
		var cancellationToken = loading.Token;
		var taking = false; // 1.23.11: a page the reader gave is being put in the grid
		try
		{
			// the page Back's wait left on its way first, then the next ones
			while (await (onItsWay ?? reader.ReadNextAsync(cancellationToken)) is { } page)
			{
				onItsWay = null;
				if (cancellationToken.IsCancellationRequested)
				{
					// Nixie 1.7.5 (review Major 1): a page that came as the library was left is its own (the reader has moved past
					// it, and Back reads on from after it): it goes in, then the reading stops. Only a newer load's (a Retry, R)
					// replaces this one's pages. 1.14.1: the last page too (the reader is done): Back finishes the read (Returned)
					if (ReferenceEquals(_loading, loading))
					{
						AddPage(page);
					}

					return;
				}

				taking = true;
				AddPage(page);
				taking = false;
			}
		}
		catch (OperationCanceledException)
		{
			return; // left, or loaded again: this load's pages are not wanted
		}
		catch (Exception ex) when (ReferenceEquals(_loading, loading))
		{
			// never "Loading…" for ever: the library as far as it came, said so
			Debug.WriteLine($"Library: the rest stopped: {ex}");
			// 1.23.11: the reader counts as stopped part way, so "Load the rest" is offered (only R went past this, from the start)
			_logger?.LogWarning("Library {Library}: the rest stopped on an error ({Error}) at {Read} titles", _library?.Name, ex.GetType().Name, reader.Next);
			// (the review's Minor 4: not when taking a page in threw. The reader is past that page, so "Load the rest" would go on
			// after it and the library would end short of it with a count that reads whole: only R, which reads everything)
			if (!taking)
			{
				reader.Stop();
			}

			_waitWords = null;
			IsLoadingMore = false;
			LoadStopped = true;
			UpdateBrowse();
			ArriveAfterRead(); // 1.12.3
			FoldLater(); // 1.12.5: the titles still to fold in, at once
			return;
		}

		await FoldedAsync(loading); // 1.12.5
		if (ReferenceEquals(_loading, loading))
		{
			RestRead(reader);
		}
	}

	/// <summary>The reader stopped: every title is in (or a page failed every try): the counts say so, and the Filter menu lists every value.</summary>
	private void RestRead(LibraryPageReader reader)
	{
		var started = Stopwatch.GetTimestamp();
		IsLoadingMore = false;
		var grid = Stopwatch.GetElapsedTime(started);
		LoadStopped = reader.HasFailed;
		_pendingPlace = null; // its title is not in the library any more: the user stays where they are
		// Nixie 1.14.5: the lists from the values counted as the titles came in (made from every title again, with every title counted
		// again, they took the window 0.5 to 0.85 s at 190,000 titles); with no filter on, each value's count is the tally's own
		Facets = FilterFacet.From(_tally, Filter);
		// the filters did not change (FiltersChanged would say they did, and the grid would go to its top)
		if (Filter.Applied().Count == 0)
		{
			CountedAsListed();
		}
		else
		{
			Recount();
		}
		var lists = Stopwatch.GetElapsedTime(started) - grid;
		UpdateBrowse();
		LoadNixiePresets(); // 1.6 colpage
		ArriveAfterRead(); // 1.12.3: the first card, now that none lands above it
		// Nixie 1.14.3 (rule 10, detailed logging): what every page in costs the window, a count only
		_logger?.LogDebug("[perf] library: every page in, {Count} titles: {Ms} ms on the window ({Lists} ms the Filter menu's lists and counts)",
			_all.Count, (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds, (int)lists.TotalMilliseconds);
	}

	private void FiltersChanged()
	{
		ActiveFilters = LibraryBrowse.ActiveFilters(Filter);
		FilterCount = LibraryBrowse.FilterCount(Filter);
		// Nixie 1.4.1: a new list only when the filters did change: the pages take a changed list for a new set of titles
		// and start the grid at its top
		var applied = Filter.Applied();
		if (!applied.SequenceEqual(AppliedFilters))
		{
			AppliedFilters = applied;
		}

		Recount();
		UpdateBrowse();
		UpdatePresets(); // 1.6 colpage
	}

	/// <summary>The Filter menu's counts and the Unwatched switch's, against the other filters on.</summary>
	private void Recount()
	{
		var items = _all;
		foreach (var facet in Facets)
		{
			facet.Recount(items, Filter);
		}

		UnwatchedCount = items.Count(x => x.UserData?.Played != true && Filter.Matches(x, FilterGroup.Unwatched));
		(_counted, _countedFacets, _countedFilter, _countedUnder) = (items.Count, Facets, Filter, Filter.Applied()); // 1.12.5
		TitlesCounted += items.Count;
	}

	/// <summary>
	/// Nixie 1.14.5: the Filter menu's lists just made from the tally with no filter on: their counts are each value's titles, as a
	/// <see cref="Recount"/> would make them; only the Unwatched switch's is counted (a field of each title, nothing made).
	/// </summary>
	private void CountedAsListed()
	{
		var unwatched = 0;
		foreach (var item in _all)
		{
			if (item.UserData?.Played != true)
			{
				unwatched++;
			}
		}

		UnwatchedCount = unwatched;
		(_counted, _countedFacets, _countedFilter, _countedUnder) = (_all.Count, Facets, Filter, Filter.Applied());
	}

	// Nixie 1.12.5 (the 35 s freeze after a sort on a 191,000-title server): the counts cover the first _counted titles of _all,
	// under these facets and filters
	private int _counted;
	private IReadOnlyList<FilterFacet>? _countedFacets;
	private LibraryFilter? _countedFilter;
	private IReadOnlyList<AppliedFilter> _countedUnder = [];

	/// <summary>Nixie 1.12.5: how many titles the Filter menu's counts went through, all told (the tests' measure of the window's work).</summary>
	internal long TitlesCounted { get; private set; }

	/// <summary>Nixie 1.14.5: the name the A to Z files a title under (the tests count the titles it reads).</summary>
	internal Func<BaseItemViewModel, string> LetterName { get; set; } = LibraryBrowse.SortKey;

	/// <summary>
	/// Nixie 1.12.5: the titles in since the last count added to the counts (a page, a fold), the filters as they were: each page counted
	/// every title again, 100 to 350 ms on the window at 190,000 titles. Anything else changed since (the filters, the Filter menu's
	/// lists, titles gone): every title again.
	/// </summary>
	private void CountAdded()
	{
		if (_counted > _all.Count || !ReferenceEquals(_countedFacets, Facets) || !ReferenceEquals(_countedFilter, Filter) || !Filter.Applied().SequenceEqual(_countedUnder))
		{
			Recount();
			return;
		}

		var added = _all.GetRange(_counted, _all.Count - _counted);
		foreach (var facet in Facets)
		{
			facet.CountMore(added, Filter);
		}

		UnwatchedCount += added.Count(x => x.UserData?.Played != true && Filter.Matches(x, FilterGroup.Unwatched));
		_counted = _all.Count;
		TitlesCounted += added.Count;
	}

	// ---- Nixie 1.4.0 (item 13): the A to Z in one shape, the letter in view, where the view is ----------------------------

	/// <summary>The A to Z's tiles: # and A to Z always (those with no titles dimmed), then any other key; none when <see cref="LetterRow"/> is not Letters.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<LetterTile> LetterTiles { get; set; } = [];

	/// <summary>What the row under the toolbar holds: the A to Z (sorted by title, 48 titles or more), else the two directions (its height kept, so a sort never moves the grid), else nothing (nothing shown).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowsLetters), nameof(ShowsDirections))]
	public partial LetterRowMode LetterRow { get; set; }

	public bool ShowsLetters => LetterRow == LetterRowMode.Letters;

	public bool ShowsDirections => LetterRow == LetterRowMode.Directions;

	/// <summary>The letter the first title in view files under (sorted by title), else null.</summary>
	[ObservableProperty]
	public partial string? CurrentLetter { get; set; }

	/// <summary>Where the view is: "M · 324 of 1,000" (large libraries), empty before the grid has scrolled.</summary>
	[ObservableProperty]
	public partial string PositionText { get; set; } = "";

	private int _firstShown;

	/// <summary>The page says which title is first in view (on every scroll): the A to Z marks its letter, the readout says where.</summary>
	public void ShowingFrom(int index)
	{
		if (index > 0 && index != _firstShown)
		{
			UserMoved(); // scrolled down, or the keyboard went on: a place still coming is not put back over them
		}

		if (_items.Count == 0 || index < 0)
		{
			MarkLetter(null);
			CurrentLetter = null;
			PositionText = "";
			return;
		}

		_firstShown = index = Math.Min(index, _items.Count - 1);
		var letter = SortBy == ItemSortBy.Name && !InPlaylistOrder ? LibraryBrowse.LetterOf(LibraryBrowse.SortKey(_items[index])) : null;
		MarkLetter(letter); // the tiles first: a page marks its buttons when CurrentLetter changes
		CurrentLetter = letter;
		PositionText = LibraryBrowse.PositionText(letter, index, _items.Count);
	}

	private void MarkLetter(string? letter)
	{
		foreach (var tile in LetterTiles)
		{
			tile.IsCurrent = letter is not null && string.Equals(tile.Letter, letter, StringComparison.OrdinalIgnoreCase);
		}
	}

	/// <summary>Type-to-jump: the first title, from <paramref name="from"/> on, whose name starts with what was typed, else null.</summary>
	public int? TypeAhead(string typed, int from = 0) => LibraryBrowse.TypeAhead(_items, typed, from);

	/// <summary>
	/// Nixie 1.4.0 (the UX review's X8, item 4): the library just opened (not Back): its first poster gets the focus, by the
	/// program (a ring only for a keyboard user), once the grid is in. The page reads it with <see cref="FocusRequest"/>.
	/// </summary>
	public bool ArrivalFocus { get; set; }

	// ---- Nixie 1.4.0 (items 12 and 13): the library's view, kept per library ----------------------------------------------

	/// <summary>Small, medium or large posters.</summary>
	[ObservableProperty]
	public partial LibraryDensity Density { get; set; } = LibraryDensity.Medium;

	/// <summary>A grid of posters, or a list.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsList))]
	public partial LibraryLayout Layout { get; set; } = LibraryLayout.Grid;

	public bool IsList => Layout == LibraryLayout.List;

	/// <summary>Cinematic: 16:9 stills or posters.</summary>
	[ObservableProperty]
	public partial LibraryArt Art { get; set; } = LibraryArt.Stills;

	[RelayCommand]
	public void SetDensity(LibraryDensity density)
	{
		Density = density;
		SaveView();
	}

	[RelayCommand]
	public void SetLayout(LibraryLayout layout)
	{
		Layout = layout;
		SaveView();
	}

	[RelayCommand]
	public void SetArt(LibraryArt art)
	{
		Art = art;
		SaveView();
	}

	// 1.23.10 (the Libraries review's Minor 7): per server and user, as the sort and the filters are (a native Silo library has the same
	// id on every Silo server, and two profiles of one server shared a view)
	private void SaveView() => LibraryViews.Save(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, _library?.Id, new LibraryView(Density, Layout, Art));

	private void ReadView()
	{
		var view = LibraryViews.Read(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, _library?.Id);
		Density = view.Density;
		Layout = view.Layout;
		Art = view.Art;
	}

	// ---- 1.12.3 (the restart sweep): each library's sort, kept across restarts (LibrarySorts) ----------------------------------

	// a library opened anew opens in the sort its user left it in (before its first page shows: no resort in view); a playlist in
	// its own order. A kept key Sort doesn't offer now opens by title, and stays kept for when it is offered again
	private void ReadSort(BaseItemDto dto)
	{
		if (dto.Type == BaseItemDto_Type.Playlist || dto.Id is not { } library || LibrarySorts.Read(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, library) is not { } kept)
		{
			return;
		}

		var sortBy = SortKeys.Contains(kept.SortBy) ? kept.SortBy : ItemSortBy.Name;
		_puttingBack = true; // (not the user's move)
		try
		{
			OneOrder(() =>
			{
				Order = sortBy == kept.SortBy ? kept.Order : LibraryBrowse.NaturalOrder(sortBy);
				SortBy = sortBy;
			});
		}
		finally
		{
			_puttingBack = false;
		}
	}

	// ---- Nixie 1.13 (qol #16): each library's filters, kept across restarts with its sort (LibraryFilterKeep) -----------------------------

	// a library opened anew opens with the filters its user left on (not Back or R: their place has its own). Not a playlist's. The
	// watchlist's only where it's offered (a Silo sign-in); a Nixie collection picked in the strip is the page's, never kept
	private void ReadFilters(BaseItemDto dto)
	{
		if (dto.Type == BaseItemDto_Type.Playlist || dto.Id is not { } library
			|| LibraryFilterKeep.Read(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, library) is not { } kept)
		{
			return;
		}

		var was = _puttingBack;
		_puttingBack = true; // (not the user's move, and not saved again)
		try
		{
			Replace(Filter.Genres, kept.Genres);
			Replace(Filter.Tags, kept.Tags);
			Replace(Filter.Years, kept.Years);
			Replace(Filter.OfficialRatings, kept.OfficialRatings);
			Filter.Unwatched = kept.Unwatched;
			Filter.Favorites = kept.Favorites;
			Filter.Watchlist = kept.Watchlist && HasWatchlist;
		}
		finally
		{
			_puttingBack = was;
		}
	}

	// the user's change only (never a load's, Back's or R's): the filters on now are kept for this library; none on forgets them.
	// 1.13 (the review of the qol stream, Minor 4): not an Unwatched a Nixie collection turned on (the collection isn't kept, and the
	// library opened on Unwatched without it after a restart)
	private void KeepFilters()
	{
		// Nixie 1.14 (the review of foryou's Major 2): never a genre page's (its filters are its own place's: KeepSort's rule)
		if (_puttingBack || InPlaylistOrder || IsGenreView || _library is not { Id: { } library, Type: not BaseItemDto_Type.Playlist })
		{
			return;
		}

		var kept = LibraryFilterKeep.Of(Filter);
		LibraryFilterKeep.Save(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, library, _unwatchedByCollection ? kept with { Unwatched = false } : kept);
	}

	/// <summary>1.13 (the review, Minor 4): Unwatched is on because a Nixie collection's preset turned it on (not the user).</summary>
	private bool _unwatchedByCollection;

	/// <summary>A Nixie collection's preset is turning Unwatched on.</summary>
	private bool _collectionSetsUnwatched;

	// the user's press only (never a load's, Back's or a fallback's): the sort shown now is kept for this library
	private void KeepSort()
	{
		// Nixie 1.13 (D2): a genre page's sort is its own (the library's kept sort is never a genre page's)
		if (!InPlaylistOrder && !IsGenreView && _library is { Id: { } library, Type: not BaseItemDto_Type.Playlist })
		{
			LibrarySorts.Save(_localSettings, JellyfinClient.BaseUrl, JellyfinClient.UserId, library, SortBy, Order);
		}
	}
	// end 1.12.3

	/// <summary>The A-Z jump: the letters the library's titles start with, while it is sorted by name (else none).</summary>
	[ObservableProperty]
	public partial IReadOnlyList<LetterJump> Letters { get; set; } = [];

	/// <summary>
	/// The card the page should give the focus to (an A-Z jump, the way back from an item), or -1. Set again
	/// (to the same value too) for each jump: the page acts on the change.
	/// </summary>
	[ObservableProperty]
	public partial int FocusRequest { get; set; } = -1;

	/// <summary>Coming back to the library (Back, Forward): the page sets it before the library loads; its place is then put back.</summary>
	public bool ComingBack { get; set; }

	/// <summary>Seaglass 1.1.4: how far down the grid was when the user left (Back): the page scrolls there before it focuses the card; then null.</summary>
	public double? ReturnOffset { get; set; }


	partial void OnSortByChanged(ItemSortBy value)
	{
		SortWordsChanged();
		WatchlistSortChosen(); // 1.12 review (Minor): the watchlist's order read only for its sort
	}

	partial void OnOrderChanged(SortOrder value) => SortWordsChanged();

	partial void OnInPlaylistOrderChanged(bool value) => SortWordsChanged();

	private void SortWordsChanged()
	{
		OnPropertyChanged(nameof(SortName));
		OnPropertyChanged(nameof(SortText));
		OnPropertyChanged(nameof(SortGlyph));
		OnPropertyChanged(nameof(SortButtonName));
		OnPropertyChanged(nameof(SortOrderButtonName));
		OnPropertyChanged(nameof(DirectionWords));
		OnPropertyChanged(nameof(OtherDirectionWords));
	}

	/// <summary>The whole library as the grid shows it: filtered and in the sort's order.</summary>
	private List<BaseItemViewModel> Ordered()
	{
		var items = _all.Where(Filter.IsVisible);
		return _comparer is { } comparer ? [.. items.Order(comparer)] : [.. items];
	}

	private void UpdateBrowse(bool gridSame = false)
	{
		var all = _all.Count - _unfolded; // 1.12.5: the titles in the grid's order (those still to fold in are said with their fold)
		var shown = TotalCount;
		var kind = _library?.CollectionType;
		// Nixie 1.4.1: while the rest loads, or after it stopped, the counts say how many of the server's count are in
		var whole = Math.Max(all, _serverTotal ?? all);
		if (all == 0)
		{
			CountText = LibraryCountText = ShowingText = "";
		}
		else if (IsLoadingMore || (LoadStopped && (whole > all || CanLoadRest))) // 1.23.10: a read that can go on is never said whole
		{
			// 1.23.11: a pause the server asked for is said while it is waited out, and beside a read it stopped
			var wait = IsLoadingMore ? _waitWords : StoppedWait();
			LibraryCountText = !IsLoadingMore ? LibraryBrowse.StoppedText(all, whole, kind, wait)
				: wait is null ? LibraryBrowse.LoadingText(all, whole, kind)
				: LibraryBrowse.WaitingText(wait, all, whole, kind);
			var part = LibraryBrowse.PartCountText(shown, all, kind, IsLoadingMore);
			CountText = shown == all ? LibraryCountText : IsLoadingMore && wait is not null ? $"{wait} · {part}" : part;
			ShowingText = $"Showing {LibraryBrowse.PartCountText(shown, all, kind, IsLoadingMore)}";
		}
		else
		{
			CountText = LibraryBrowse.CountText(shown, all, kind);
			LibraryCountText = LibraryBrowse.CountText(all, all, kind);
			ShowingText = LibraryBrowse.ShowingText(shown, all, kind);
		}

		// Nixie 1.4.1: no "nothing matches" while more titles may still match
		NoMatches = all > 0 && shown == 0 && !IsLoading && !IsLoadingMore;
		NoMatchesText = NoMatches ? LibraryNoMatches.Title(Filter, _library?.CollectionType) : "";
		OnPropertyChanged(nameof(HasAppliedFilters));

		// Nixie 1.4.0 (item 13): the A to Z from 48 titles shown, sorted by title; else the row holds the two directions
		// (Nixie 1.4.1: from the grid's own list, which is the library filtered and in the sort's order: no second sort)
		var byName = SortBy == ItemSortBy.Name && !InPlaylistOrder;
		LetterRow = all == 0 || shown == 0 ? LetterRowMode.None : byName && shown >= LibraryBrowse.LettersFrom ? LetterRowMode.Letters : LetterRowMode.Directions;
		if (IsSorting || gridSame)
		{
			ShowingFrom(Math.Min(_firstShown, Math.Max(0, _items?.Count - 1 ?? 0)));
			return; // 1.12.5: the grid is as it was (an order on its way, a page to fold in): its letters come with it
		}

		// Nixie 1.14.5: the A to Z read from the first title that changed (a page's own titles), not every title each page
		var changedFrom = _shown.TakeChangedFrom();
		IReadOnlyList<LetterJump> letters = [];
		if (byName && all > 0)
		{
			letters = _letterRuns.Update(_shown, LetterName, changedFrom);
		}
		else
		{
			_letterRuns.Clear();
		}

		if (!ReferenceEquals(letters, Letters) && !letters.SequenceEqual(Letters))
		{
			Letters = letters;
			_lastJump = null;
		}

		var tiles = LetterRow == LetterRowMode.Letters ? Letters : [];
		if (LetterTiles.Count == 0 && tiles.Count > 0 || !LetterTiles.Where(t => t.HasTitles).Select(t => t.Jump).SequenceEqual(tiles))
		{
			// Nixie 1.4.0 integration: the same letters keep their tiles (the buttons, and the keyboard on one, stay while pages arrive)
			if (tiles.Count > 0 && LetterTiles.Count > 0 && LibraryBrowse.UpdateTiles(LetterTiles, tiles))
			{
				OnPropertyChanged(nameof(LetterTiles));
			}
			else
			{
				LetterTiles = tiles.Count == 0 ? [] : LibraryBrowse.Tiles(tiles);
			}
		}

		ShowingFrom(Math.Min(_firstShown, Math.Max(0, _items?.Count - 1 ?? 0)));
	}

	/// <summary>A-Z: the first title with that letter gets the focus (the grid scrolls to it).</summary>
	[RelayCommand]
	public void JumpTo(LetterJump? jump)
	{
		if (jump is null)
		{
			return;
		}

		UserMoved();
		// the same letter again goes on to its next run of titles (a key the sort does not keep together), then round
		var run =_lastJump is { } last && last.Letter == jump.Letter ? (last.Run + 1) % jump.Runs.Count : 0;
		_lastJump = (jump.Letter, run);
		ShowIndex(jump.Runs[run]);
	}

	private (string Letter, int Run)? _lastJump;

	/// <summary>Nixie 1.4.1: the card of the request not yet taken: a page's titles inserted before it move the request with it.</summary>
	private BaseItemViewModel? _requested;

	/// <summary>
	/// The request still waiting for the page follows its card, which a page's titles may have pushed further on. (1.4.0
	/// integration: the load moving it keeps whose request it is, the arrival rule's <see cref="FocusYields"/>.)
	/// </summary>
	private void FollowRequest()
	{
		if (FocusRequest >= 0 && _requested is { } card && _shown.IndexOf(card) is >= 0 and var index && index != FocusRequest)
		{
			_loadAsking = _focusFromLoad;
			try
			{
				FocusRequest = index;
			}
			finally
			{
				_loadAsking = false;
			}
		}
	}

	/// <param name="fromLoad">Nixie 1.4.0 (bug hunt m4): the load asks (the arrival, Back, R), not the user (a jump): the
	/// arrival rule applies (<see cref="FocusYields"/>).</param>
	private void ShowIndex(int index, bool fromLoad = false)
	{
		// the card too when the index is the one asked already (OnFocusRequestChanged does not run for the same value)
		_requested = index >= 0 && index < _shown.Count ? _shown[index] : null;
		_loadAsking = fromLoad;
		_focusFromLoad = fromLoad;
		try
		{
			// the same card again still asks the page to focus it
			if (FocusRequest == index)
			{
				OnPropertyChanged(nameof(FocusRequest));
			}
			else
			{
				FocusRequest = index;
			}
		}
		finally
		{
			_loadAsking = false;
		}
	}

	private bool _loadAsking;

	// whoever asks (a jump, Back, the arrival, a page keeping its poster across a rebuild), the card asked for is remembered;
	// a card asked for by anyone but the load (a page's type-to-jump sets FocusRequest itself) is the user's
	partial void OnFocusRequestChanged(int value)
	{
		_requested = value >= 0 && value < _shown.Count ? _shown[value] : null;
		if (value >= 0)
		{
			_focusFromLoad = _loadAsking;
		}
	}

	/// <summary>
	/// The user leaves the library for an item: where they are (the sort, the filters, how far down <paramref name="offset"/>,
	/// the card <paramref name="item"/>) is kept for Back.
	/// </summary>
	public void LeftAt(BaseItemViewModel? item, double offset = 0)
	{
		if (PlaceKey is not { } library) // Nixie 1.13 (D2): a genre page's own place
		{
			return;
		}

		LibraryPlaces.Remember(JellyfinClient.UserId, library, new LibraryPlace(SortBy, Order, [.. Filter.Genres], [.. Filter.Tags], [.. Filter.Years],
			// 1.23.10 (the Libraries review's Minor 6): not an Unwatched a Nixie collection turned on: the place doesn't hold the collection,
			// so R put back "every unwatched title" without it, and the next filter change saved that as the person's own
			[.. Filter.OfficialRatings], item?.Id, offset, Filter.Unwatched && !_unwatchedByCollection, Filter.Favorites, Filter.Watchlist, IsForYou)); // 1.12 (B6); 1.13 (D2)
	}

	/// <summary>Back in the library: its sort and filters as they were, the grid as far down, and the card that was left gets the focus.</summary>
	private void PutBack(LibraryPlace place)
	{
		_puttingBack = true;
		try
		{
			PutBackSort(place);
			Replace(Filter.Genres, place.Genres);
			Replace(Filter.Tags, place.Tags);
			Replace(Filter.Years, place.Years);
			Replace(Filter.OfficialRatings, place.OfficialRatings);

			// (1.23.10: a kept page whose Nixie collection is still picked keeps the Unwatched it turned on: the place doesn't hold that one)
			Filter.Unwatched = place.Unwatched || (_unwatchedByCollection && Filter.Unwatched);
			Filter.Favorites = place.Favorites;
			Filter.Watchlist = place.Watchlist; // 1.12 (B6)
		}
		finally
		{
			_puttingBack = false;
		}

		if (IsForYou)
		{
			return; // Nixie 1.13 (D2): For you was shown: the grid behind it keeps its sort and filters, not a card to go to
		}

		var item = place.ItemId is { } id ? _byId.GetValueOrDefault(id) : null;
		if (item is null && place.ItemId is not null && IsLoadingMore)
		{
			// Nixie 1.4.1: its page has not come yet: it is put back when it comes (the grid is not scrolled meanwhile)
			_pendingPlace = place;
			return;
		}

		var index = item is null ? -1 : _shown.IndexOf(item);
		ReturnOffset = place.Offset;
		if (index >= 0)
		{
			ShowIndex(index, fromLoad: true);
		}
	}

	// the place's sort ("My rating" only while it's offered: 1.12, silo, B4); 1.12.3: before the first page too, so the pages are asked in it
	private void PutBackSort(LibraryPlace place)
	{
		var was = _puttingBack;
		_puttingBack = true;
		try
		{
			OneOrder(() =>
			{
				SortBy = Offered(place.SortBy);
				Order = SortBy == place.SortBy ? place.Order : LibraryBrowse.NaturalOrder(SortBy);
			});
		}
		finally
		{
			_puttingBack = was;
		}
	}

	private static void Replace(ObservableCollection<string> target, IReadOnlyList<string> values)
	{
		if (target.SequenceEqual(values))
		{
			return;
		}

		target.Clear();
		foreach (var value in values)
		{
			target.Add(value);
		}
	}

	/// <summary>Seaglass scrolling: the cards in the library as filtered, the "m" of a card's "n of m".</summary>
	[ObservableProperty]
	public partial int TotalCount { get; set; }

	[ObservableProperty]
	public partial ItemSortBy SortBy { get; set; } = ItemSortBy.Name;

	[ObservableProperty]
	public partial SortOrder Order { get; set; } = SortOrder.Ascending;

	/// <summary>
	/// Seaglass 1.1.4 (interaction audit, item 12): the Filter menu's lists, one per kind (genres, years, ratings, tags), each
	/// value a check box with how many titles have it. Made from the library's own titles (all of them are here): no request.
	/// </summary>
	[ObservableProperty]
	public partial IReadOnlyList<FilterFacet> Facets { get; set; } = [];

	/// <summary>The Filter menu's rows, in one list for a virtualised repeater (the review, item 5): each kind, then its values.</summary>
	public IReadOnlyList<object> FilterRows { get; private set; } = [];

	partial void OnFacetsChanged(IReadOnlyList<FilterFacet> oldValue, IReadOnlyList<FilterFacet> newValue)
	{
		// Nixie 1.4.1: the lists made again (every title in, a Retry) stop following the filter's picks
		foreach (var facet in oldValue ?? [])
		{
			facet.Detach();
		}
	}

	partial void OnFacetsChanged(IReadOnlyList<FilterFacet> value)
	{
		FilterRows = [.. value.SelectMany(f => f.Options.Cast<object>().Prepend(f))];
		OnPropertyChanged(nameof(FilterRows));
	}

	/// <summary>Filter's "Clear filters": every check box off.</summary>
	[RelayCommand]
	public void ClearFilters() => OneFilterChange(() =>
	{
		Filter.Unwatched = false;
		Filter.Favorites = false;
		Filter.Watchlist = false; // 1.12 (B6)
		Filter.Preset = null;
		// 1.23.10: only the lists that hold something (an empty list's Clear still raises a change)
		foreach (var list in new[] { Filter.Genres, Filter.Tags, Filter.Years, Filter.OfficialRatings })
		{
			if (list.Count > 0)
			{
				list.Clear();
			}
		}
	});

	/// <summary>The direction, apart from the sort (one click, no menu): ascending and descending in turn.</summary>
	[RelayCommand]
	public void ToggleSortOrder() => UpdateSortOrder(Order == SortOrder.Descending ? SortOrder.Ascending : SortOrder.Descending);

	/// <summary>The direction button for Narrator: "A to Z, switch to Z to A".</summary>
	public string SortOrderButtonName => LibraryBrowse.SortOrderButtonName(SortBy, Order);

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	/// <summary>Seaglass: the library's name, the page's title.</summary>
	[ObservableProperty]
	public partial string Title { get; set; } = "";

	/// <summary>fluentfin-mpv: the library failed to load or is empty: said on the page, with Retry.</summary>
	public LoadState State { get; } = new("this library");

	public IJellyfinClient JellyfinClient { get; }

	public LibraryFilter Filter { get; set; } = new();

	/// <summary>
	/// A key picked in the Sort menu. Nixie 1.4.0 (the UX review's X5, item 8): a new key opens in its natural direction (dates
	/// and ratings newest and highest first; Date added opened oldest first); the key in use picked again turns the direction.
	/// </summary>
	[RelayCommand]
	public void UpdateSortBy(ItemSortBy sortBy) => OneOrder(() =>
	{
		sortBy = Offered(sortBy); // 1.12 (silo, B4)
		var again = sortBy == SortBy && !InPlaylistOrder;
		InPlaylistOrder = false; // Nixie 1.3.1: a sort picked replaces a playlist's own order
		if (again)
		{
			ToggleSortOrder();
			return;
		}

		Order = LibraryBrowse.NaturalOrder(sortBy);
		SortBy = sortBy;
		KeepSort(); // 1.12.3
	});

	/// <summary>Cinematic's presets: a key and a direction at once (no turn for the key in use).</summary>
	public void SetSort(ItemSortBy sortBy, SortOrder order) => OneOrder(() =>
	{
		InPlaylistOrder = false;
		Order = order;
		SortBy = sortBy;
	});

	[RelayCommand]
	public void UpdateSortOrder(SortOrder order) => OneOrder(() =>
	{
		InPlaylistOrder = false;
		Order = order;
		KeepSort(); // 1.12.3 (the direction button, the letter row's directions, the Sort menu's key picked again)
	});


	private CancellationTokenSource? _untilLeft;

	/// <summary>1.21: cancelled when the page is left (this visit's; a later visit has its own): what a Shuffle's reads stop with.</summary>
	public CancellationToken UntilLeft => (_untilLeft ??= new()).Token;

	public Task OnNavigatedFrom()
	{
		_untilLeft?.Cancel();
		_untilLeft = null;
		ForgetTheWaitsEnd(); // 1.23.11
		ListenToRatings(false); // 1.12 (silo, B4)
		// Nixie 1.4.1: the rest of a big library is not asked for once the page is left
		_visit++; // Nixie 1.7.5: and a read on that Back started does not start after it
		_loading?.Cancel();
		_arrivalWaits = false; // 1.12.3: the page was left: Back puts its place back
		StopPresets(); // 1.6 colpage (review Major 4): the presets source's Changed let go
		StopForYou(); // Nixie 1.13 (D2): no build on its way, the index's news not heard (the rows stay for Back)
		StopWatchlist(); // 1.12 (B6)
		return Task.CompletedTask;
	}

	// ---- Nixie 1.7.4: Back shows the library as it was (IKeptOnBack) ----------------------------------------------------------

	/// <summary>
	/// Kept for Back once its first page is in. Nixie 1.7.5: a big library left while the rest of its titles still came is kept
	/// too (its reading stopped when it was left, OnNavigatedFrom) and reads on from where it stopped on Back (Returned); 1.7.4
	/// loaded it again. One left before its first page loads again on Back. Nixie 1.14.1 (the review's Minor): one whose reader is
	/// done (or stopped) while its last titles are still folded in is kept too, and Back finishes it (Returned); it read the whole
	/// library again.
	/// </summary>
	public bool CanKeep => State.Status is LoadStatus.Loaded or LoadStatus.Empty && !IsLoading && _library is not null
		&& (!IsLoadingMore || _reader is not null);

	// Nixie 1.7.5: the reader of the library's pages (none for a playlist): Back reads on with it from where leaving stopped it
	private LibraryPageReader? _reader;

	/// <summary>
	/// Back or Forward shows the library as it was: its titles, its sort, its filters, its view. The card the user left from gets
	/// the keyboard again and the grid goes as far down as it was, as after a load that comes back (<see cref="PutBack"/>); its
	/// presets' source is heard again. The titles are not asked again (a whole library is never read on Back: rule 3); a title
	/// marked watched or a favourite since shows on its card (the navigation service tells the cards).
	/// </summary>
	public Task Returned(object parameter, bool stale)
	{
		ComingBack = false;
		_arrivalWaits = false; // 1.12.3
		_lastJump = null; // a run of the same letter typed on the last visit starts over
		Listen(PresetSource);
		ListenToWatchlist(); // 1.12 (B6)
		if (PlaceKey is { } library && LibraryPlaces.Recall(JellyfinClient.UserId, library) is { } place) // 1.13 (D2): a genre page's own
		{
			PutBack(place);
		}

		if (IsForYou)
		{
			ForYouLoaded = LoadForYouAsync(); // Nixie 1.13 (D2): the rows as they were, made again in place if the index is newer
		}

		RatingsBack(); // 1.12 (silo, B4)

		// Nixie 1.7.5: a big library left before all its titles came reads on from where it stopped (the page it was reading
		// when left is asked again: the reader moves on only with a page that came), once the read that leaving stopped is over.
		// Nixie 1.14.1: a reader that is done counts too: its last page came just as the library was left (it went in, and the read
		// stopped there, before its end), and the library said "Loading… 24,000 of 24,000" for ever, the Filter menu's lists only the
		// first page's; it is finished now (the folds, the counts, the lists), as the read's own end does
		if (IsLoadingMore && _reader is { } reader)
		{
			RestLoaded = ReadOnAsync(RestLoaded, reader, ++_visit, _loading);
		}

		return Task.CompletedTask;
	}

	// Nixie 1.7.5: each visit's number (each Back, each leave): a read on of an earlier visit does not start
	private int _visit;

	/// <summary>
	/// Nixie 1.7.5: Back's read on: once the read that leaving stopped is over (a page that came as it stopped went in: review
	/// Major 1), from where the reader is, with a load of its own; never when the page was left again meanwhile, or a newer
	/// load (a Retry) took over.
	/// </summary>
	private async Task ReadOnAsync(Task stopped, LibraryPageReader reader, int visit, CancellationTokenSource? stoppedLoad)
	{
		try
		{
			await stopped;
		}
		catch (Exception)
		{
			// (it ends by itself when stopped: nothing of it is wanted now)
		}

		// (1.14.1: not "the reader is done" here: a read whose last page came as it stopped had not finished; ReadRestAsync with a reader
		// done or failed asks nothing and finishes it, RestRead)
		if (visit != _visit || !ReferenceEquals(_loading, stoppedLoad) || !IsLoadingMore)
		{
			return;
		}

		var loading = _loading = new CancellationTokenSource();
		await ReadRestAsync(reader, loading);
	}

	/// <summary>
	/// Nixie 1.4.0 (the bug hunt's M2): the library loaded again from the server in place, keeping its sort, its filters, its
	/// view and the card the user is on (<paramref name="on"/>, <paramref name="offset"/> down the grid), as Back keeps them.
	/// For R and F5 without a new page (the refresh navigates to a new view model today, which <see cref="ReloadedInPlace"/>
	/// covers the same way).
	/// </summary>
	public async Task RefreshAsync(BaseItemViewModel? on = null, double offset = 0)
	{
		if (_library is not { } library)
		{
			return;
		}

		LeftAt(on, offset);
		ComingBack = true;
		await State.RunAsync(() => Initialize(library));
	}

	public async Task OnNavigatedTo(object parameter)
	{
		ListenToRatings(true); // 1.12 (silo, B4): the grid follows the ratings while it's shown
		if (SortBy == LibraryBrowse.MyRating && !OffersMyRating)
		{
			SetSort(ItemSortBy.Name, SortOrder.Ascending); // a kept "My rating" of a Silo sign-in that has ended
		}

		if (parameter is BaseItemDto libraryDto)
		{
			_genre = null;
			await State.RunAsync(() => Initialize(libraryDto));
		}
		else if (parameter is LibraryGenre genre)
		{
			// Nixie 1.13 (D2): a Genres tile's page: the genre across its library, in the library's grid
			_genre = genre;
			await State.RunAsync(() => Initialize(genre.Library));
		}
		else if(parameter is Guid id)
		{
			// fluentfin-mpv: a library opened by id (the jump list) that cannot be looked up says so, with Retry
			// Nixie 1.4.1: leaving while the library is looked up stops it too (it went on to read the whole library)
			await State.RunAsync(async () =>
			{
				// each run its own (Retry and R run this again: the last run's was cancelled by the load it started)
				_loading?.Cancel();
				var lookup = _loading = new CancellationTokenSource();
				IsLoading = true;
				try
				{
					var dto = await AnswerTrace.Own(() => JellyfinClient.GetItem(id)); // 1.23.12: "gone" is judged by the library's own answers alone
					lookup.Token.ThrowIfCancellationRequested();
					return dto is null ? LoadMessages.CouldNotLoad("this library", mayBeGone: true) : await Initialize(dto);
				}
				finally
				{
					IsLoading = false;
				}
			});
		}
	}

	/// <summary>fluentfin-mpv: says how it went (a failure, an empty library), for <see cref="State"/>.</summary>
	private async Task<LoadOutcome> Initialize(BaseItemDto dto)
	{
		// Nixie 1.4.1: a load still reading pages (a Retry, R) stops: its pages are not wanted
		_loading?.Cancel();
		var loading = _loading = new CancellationTokenSource();
		var cancellationToken = loading.Token;
		IsLoading = true;
		IsLoadingMore = false;
		LoadStopped = false;
		_serverTotal = null;
		_pendingPlace = null;
		RestLoaded = Task.CompletedTask;
		Title = _genre?.Genre ?? CollectionNames.DisplayView(dto); // 1.6 collections: a tidy library (or box set) name; 1.13 (D2): a genre page's genre
		_library = dto;
		Shuffles = !IsGenreView && WhatsNew.ShuffleSource.OffersLibrary(dto) ? dto : null; // 1.21
		ReadView();
		_firstShown = 0;
		_arrivalWaits = false; // 1.12.3
		// 1.12.3 (the review's Major): the sort before the first page, so the pages are asked in it: Back's or R's (its place), else the
		// one kept for the library. Back's place is put back whole after the first page (PutBack), as ever
		// Nixie 1.13 (D2): a genre page's place is its own (PlaceKey); opened anew, its genre's unwatched titles, the newest first
		var place = (ComingBack || ReloadedInPlace?.Invoke() == true) && PlaceKey is { } placed ? LibraryPlaces.Recall(JellyfinClient.UserId, placed) : null;
		if (place is null && IsGenreView)
		{
			GenreDefaults();
		}
		else if (place is null || dto.Type == BaseItemDto_Type.Playlist)
		{
			ReadSort(dto);
			ReadFilters(dto); // Nixie 1.13 (qol #16): its filters too, as its user left them
		}
		else
		{
			PutBackSort(place);
		}

		SetMode(ModeOnOpen(dto, place)); // Nixie 1.13 (D2): For you or the grid, as kept (Back and R: as left); its rows don't wait for the titles

		try
		{
			// Seaglass 1.1.4: the Filter menu's lists were a second request, asked for after the items, and the grid waited for
			// it (one round trip late); they are made from the items themselves. Nixie 1.4.1: a library comes a page at a time
			// (LibraryPageReader): the first page shows at once, the rest follows (ReadRestAsync); a playlist is one request
			var playlist = dto.Type == BaseItemDto_Type.Playlist && dto.Id is not null;
			var asked = AskedOrder(); // 1.12.3: the pages in the sort shown, where the server sorts by it
			// Nixie 1.14 (the review of foryou's Major 1): a genre page's titles are the library index's on this PC, at once and every one; the
			// server's pages (read whole, the genre's kept) only while the index hasn't the library
			var fromIndex = !playlist && IsGenreView ? await GenreTitlesAsync(dto, cancellationToken) : null;
			cancellationToken.ThrowIfCancellationRequested();
			// 1.23.10 (the review round): a genre page on the server's cards has no plays to sort by where the server's cards lack them
			if (_serverCards != (IsGenreView && fromIndex is null))
			{
				_serverCards = IsGenreView && fromIndex is null;
				OnPropertyChanged(nameof(SortKeys));
				if (Offered(SortBy) != SortBy)
				{
					SetSort(ItemSortBy.Name, SortOrder.Ascending);
				}
			}

			// (1.23.11: a page whose request throws is a failed try, so a read that stops on an error can go on with "Load the rest")
			var reader = playlist || fromIndex is not null ? null : new LibraryPageReader(JellyfinClient, dto) { Log = _logger, Order = asked, ErrorsFailAPage = true };
			_reader = reader; // 1.7.5
			_waitWords = null; // 1.23.11
			ForgetTheWaitsEnd();
			if (reader is not null)
			{
				reader.Waiting = left => ServerWaits(reader, left);
			}
			// (1.23.12: AnswerTrace.Own: "gone" is judged by the answers to these alone, not by what the page asks for beside them)
			var first = playlist ? (await AnswerTrace.Own(() => JellyfinClient.GetPlaylistItems(dto.Id!.Value)))?.Items
				: fromIndex?.Select(x => x.Dto).ToList() ?? await AnswerTrace.Own(() => reader!.ReadFirstAsync(cancellationToken));
			cancellationToken.ThrowIfCancellationRequested();

			if (first is null)
			{
				return LoadMessages.CouldNotLoad(playlist ? "this playlist" : "this library", mayBeGone: true); // 1.23.10: or that the server no longer has it
			}

			// Nixie 1.3.1: a playlist in its own order: each item's place, then the order (before the items, so they come sorted)
			_playlistPlaces = playlist ? first.Select((x, i) => (x.Id, i)).Where(x => x.Id is not null).GroupBy(x => x.Id!.Value).ToDictionary(g => g.Key, g => g.First().i) : [];
			InPlaylistOrder = playlist;
			_serverTotal = IsGenreView ? null : reader?.Total; // 1.13 (D2): a genre page counts its genre's titles, not the library's
			IsLoadingMore = reader is { IsDone: false };

			// a Retry starts from what the server has now
			lock (_marksLock)
			{
				_byId.Clear();
			}

			_all.Clear();
			_tally.Clear(); // Nixie 1.14.5
			StopSorting(); // 1.12.5: an order on its way, or one kept, was the old titles'
			_ordered = null;
			_unfolded = 0;
			_folds = 0;
			if (fromIndex is not null)
			{
				AddMade(fromIndex); // Nixie 1.14: their cards made behind the window
			}
			else
			{
				Add(first);
			}
			// Nixie 1.13 (D2): a genre page whose first page holds none of its genre's titles (the library's newest 100: a rare genre's
			// are further on) reads on until one comes, or every page is in: "Nothing in Western here" only when it is so
			// (1.23.10: the first screen waits on these pages, so not through a pause the server asks for: it fails, and the page says why)
			while (_genre is not null && _all.Count == 0 && reader is { IsDone: false, HasFailed: false } && await AnswerTrace.Own(() => reader.ReadNextAsync(cancellationToken, waitPauses: false)) is { } more)
			{
				cancellationToken.ThrowIfCancellationRequested();
				Add(more);
			}

			IsLoadingMore = reader is { IsDone: false };
			var inOrder = playlist || reader is { IsDone: true } || PagesInOrder(asked); // 1.12.3 (before the sort shows them)
			Show();
			// from the first page while the rest loads (their counts follow each page), from every title once all are in
			Facets = IsGenreView ? FilterFacet.From(_tally, Filter) : FilterFacet.From(first, Filter); // 1.13 (D2): a genre page's own titles' (1.14.5: as counted)

			var cameBack = false;
			if (place is not null)
			{
				ComingBack = false;
				cameBack = true;
				PutBack(place);
			}

			FiltersChanged();
			ListenToWatchlist(); // 1.12 (B6): the marks followed, the list's order read behind

			// Nixie 1.4.1: Back or R to a title further on: a few more pages before the grid shows (it shows at once otherwise),
			// so the card comes back where it was rather than the grid jumping to it later
			// (at most PlaceWait: a page still on its way then goes on in the background, ReadRestAsync)
			Task<IReadOnlyList<BaseItemDto>?>? onItsWay = null;
			if (reader is not null && _pendingPlace is not null)
			{
				var waiting = Stopwatch.StartNew();
				while (_pendingPlace is not null && !reader.IsDone && !reader.HasFailed && waiting.Elapsed < PlaceWait)
				{
					var next = reader.ReadNextAsync(cancellationToken);
					var left = PlaceWait - waiting.Elapsed;
					if (left <= TimeSpan.Zero || await Task.WhenAny(next, Task.Delay(left, cancellationToken)) != next)
					{
						onItsWay = next;
						break;
					}

					cancellationToken.ThrowIfCancellationRequested();
					if (await next is not { } page)
					{
						break;
					}

					AddPage(page);
				}

				cancellationToken.ThrowIfCancellationRequested();
			}

			// Nixie 1.4.0 (the UX review's X8, item 4): a library opened anew gives its first poster the focus (Back: the one left).
			// 1.12.3: at once when the pages come in the order shown; else once they're all in (newer titles would land above it)
			// Nixie 1.13 (D2): not under For you (its rows take the keyboard: the page's For you view)
			if (!cameBack && _all.Count > 0 && FocusRequest < 0 && !IsForYou)
			{
				if (inOrder || reader is not { IsDone: false, HasFailed: false })
				{
					ArrivalFocus = true;
					ShowIndex(0, fromLoad: true);
				}
				else
				{
					_arrivalWaits = true;
					_logger?.LogDebug("Library {Library}: sorted by {Sort} here (the pages come {Asked}): the first card takes the keyboard once every page is in", dto.Name, new LibraryOrder(SortBy, Order), asked);
				}
			}

			if (onItsWay is not null || reader is { IsDone: false, HasFailed: false })
			{
				RestLoaded = ReadRestAsync(reader!, loading, onItsWay);
			}
			else if (reader is not null && IsLoadingMore)
			{
				RestRead(reader); // every page came while the place was awaited (or one failed)
			}

			if (!IsLoadingMore)
			{
				LoadNixiePresets(); // 1.6 colpage: every title is in (one page, or a playlist)
			}

			if (_all.Count == 0 && playlist)
			{
				return LoadOutcome.Empty("This playlist is empty", $"Items added to it on {LoadMessages.ServerName()} appear here.");
			}

			if (_all.Count == 0 && _genre is { } genre)
			{
				if (reader is { HasFailed: true })
				{
					return LoadMessages.CouldNotLoad("this library", mayBeGone: true); // its pages stopped before any of the genre's came
				}

				return LoadOutcome.Empty($"Nothing in {genre.Genre} here", $"{CollectionNames.DisplayView(dto)} has no titles in {genre.Genre} now.");
			}

			if (_all.Count == 0)
			{
				return LoadOutcome.Empty("This library is empty", $"Movies and shows added to it on {LoadMessages.ServerName()} appear here.");
			}

			return LoadOutcome.Loaded;
		}
		finally
		{
			// a load that was replaced leaves the page to the one that replaced it
			if (ReferenceEquals(_loading, loading))
			{
				IsLoading = false;
				UpdateBrowse();
			}
		}
	}
}

/// <summary>
/// Nixie 1.4.1: the library grid's list. A new sort or filter makes it anew (one reset, as DynamicData's binding did for
/// more than 25 changes; a small library's changes still go one by one, so they animate); a page's titles are inserted
/// where the sort puts them (a binary search: the cards drawn stay drawn, and the keyboard's card keeps the keyboard).
/// </summary>
internal sealed class ShownItems : ObservableCollection<BaseItemViewModel>
{
	/// <summary>DynamicData's reset threshold, kept: up to this many on either side, the changes go one by one.</summary>
	private const int OneByOneUpTo = 25;

	/// <summary>The list becomes <paramref name="target"/>.</summary>
	public void SyncTo(IReadOnlyList<BaseItemViewModel> target)
	{
		if (Count > OneByOneUpTo || target.Count > OneByOneUpTo)
		{
			ResetTo(target);
			return;
		}

		var keep = new HashSet<BaseItemViewModel>(target, ReferenceEqualityComparer.Instance);
		for (var i = Count - 1; i >= 0; i--)
		{
			if (!keep.Contains(this[i]))
			{
				RemoveAt(i);
			}
		}

		for (var i = 0; i < target.Count; i++)
		{
			if (i < Count && ReferenceEquals(this[i], target[i]))
			{
				continue;
			}

			var at = IndexOf(target[i]);
			if (at >= 0)
			{
				Move(at, i);
			}
			else
			{
				Insert(i, target[i]);
			}
		}
	}

	/// <summary>
	/// Nixie 1.14.5: the first place changed since the last <see cref="TakeChangedFrom"/> (a page's titles after the last: the old count;
	/// <see cref="int.MaxValue"/>: nothing), and from now on nothing.
	/// </summary>
	public int TakeChangedFrom()
	{
		var from = _changedFrom;
		_changedFrom = int.MaxValue;
		return from;
	}

	private int _changedFrom;

	private void Changed(int index) => _changedFrom = Math.Min(_changedFrom, index);

	protected override void InsertItem(int index, BaseItemViewModel item)
	{
		Changed(index);
		base.InsertItem(index, item);
	}

	protected override void RemoveItem(int index)
	{
		Changed(index);
		base.RemoveItem(index);
	}

	protected override void SetItem(int index, BaseItemViewModel item)
	{
		Changed(index);
		base.SetItem(index, item);
	}

	protected override void MoveItem(int oldIndex, int newIndex)
	{
		Changed(Math.Min(oldIndex, newIndex));
		base.MoveItem(oldIndex, newIndex);
	}

	protected override void ClearItems()
	{
		Changed(0);
		base.ClearItems();
	}
	// end 1.14.5

	/// <summary>The list becomes <paramref name="target"/>, said once (a reset).</summary>
	public void ResetTo(IReadOnlyList<BaseItemViewModel> target)
	{
		CheckReentrancy();
		// Nixie 1.14.5: the titles before the first that differs are as they were (a fold of later pages keeps the grid's first ones)
		var same = 0;
		for (var most = Math.Min(Items.Count, target.Count); same < most && ReferenceEquals(Items[same], target[same]); same++)
		{
		}

		if (same < Math.Max(Items.Count, target.Count))
		{
			Changed(same);
		}

		Items.Clear();
		if (Items is List<BaseItemViewModel> list)
		{
			list.AddRange(target); // 1.12.5: at once (190,000 titles one by one took the window 10 to 35 ms)
		}
		else
		{
			foreach (var item in target)
			{
				Items.Add(item);
			}
		}

		OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
		OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
		OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
	}

	/// <summary>
	/// <paramref name="sorted"/> (in the sort's order) inserted where <paramref name="comparer"/> puts each, after any equal
	/// one; at the end without a sort. A card whose sort key changed in place (watched from its menu, sorted by date played)
	/// leaves the list a little out of order: the search still ends somewhere in it, never fails.
	/// </summary>
	public void InsertSorted(IReadOnlyList<BaseItemViewModel> sorted, IComparer<BaseItemViewModel>? comparer)
	{
		if (sorted.Count == 0)
		{
			return;
		}

		if (Count == 0)
		{
			ResetTo(sorted);
			return;
		}

		var from = 0;
		foreach (var item in sorted)
		{
			var at = comparer is null ? Count : After(item, comparer, from);
			Insert(at, item);
			from = at + 1;
		}
	}

	private int After(BaseItemViewModel item, IComparer<BaseItemViewModel> comparer, int from)
	{
		int low = Math.Min(from, Count), high = Count;
		while (low < high)
		{
			var middle = low + ((high - low) / 2);
			if (comparer.Compare(this[middle], item) <= 0)
			{
				low = middle + 1;
			}
			else
			{
				high = middle;
			}
		}

		return low;
	}
}

/// <summary>Nixie 1.4.0: what the row under a library's toolbar holds.</summary>
public enum LetterRowMode
{
	/// <summary>Nothing to show (loading, empty, nothing matches).</summary>
	None,

	/// <summary>The A to Z (sorted by title, 48 titles or more).</summary>
	Letters,

	/// <summary>The two directions of the sort ("Newest first", "Oldest first"), in the A to Z's room.</summary>
	Directions,
}

public partial class LibraryFilter : ObservableObject
{
	public LibraryFilter()
	{
		Tags.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Tags));
		Genres.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Genres));
		OfficialRatings.CollectionChanged += (_, _) => OnPropertyChanged(nameof(OfficialRatings));
		Years.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Years));
	}

	public ObservableCollection<string> Tags { get; set; } = [];

	/// <summary>Seaglass 1.1.4 (layout audit, item 15): only what is not watched yet (a show: with episodes left).</summary>
	[ObservableProperty]
	public partial bool Unwatched { get; set; }

	/// <summary>Seaglass 1.1.4: only favorites.</summary>
	[ObservableProperty]
	public partial bool Favorites { get; set; }

	/// <summary>1.12 (Silo extras, B6): only what's on the profile's Silo watchlist (offered on a Silo sign-in only).</summary>
	[ObservableProperty]
	public partial bool Watchlist { get; set; }

	/// <summary>1.6 colpage: only a Nixie collection's titles (a preset of the strip), null for none.</summary>
	[ObservableProperty]
	public partial LibraryPresetItems? Preset { get; set; }

	[ObservableProperty]
	public partial ObservableCollection<string> Genres { get; set; } = new();

	[ObservableProperty]
	public partial ObservableCollection<string> OfficialRatings { get; set; } = new();

	[ObservableProperty]
	public partial ObservableCollection<string> Years { get; set; } = new();

	/// <summary>The title passes every filter on.</summary>
	public bool IsVisible(BaseItemViewModel dto) => Matches(dto, null);

	/// <summary>
	/// Nixie 1.4.0 (the UX review's X4, item 2): the title passes every filter on but those of <paramref name="except"/> (a
	/// facet's counts are counted so: against the other filters). Values of one kind combine with OR (Comedy or Drama), kinds
	/// with AND (a comedy, from 1999); ticking two genres reached zero titles while every count promised dozens.
	/// </summary>
	public bool Matches(BaseItemViewModel dto, FilterGroup? except)
	{
		if (except != FilterGroup.Unwatched && Unwatched && dto.UserData?.Played == true)
		{
			return false;
		}

		if (except != FilterGroup.Favorites && Favorites && dto.UserData?.IsFavorite != true)
		{
			return false;
		}

		if (except != FilterGroup.Watchlist && Watchlist && !Services.Watchlists.Marked(dto.Id))
		{
			return false; // 1.12 (B6)
		}

		if (except != FilterGroup.Preset && Preset is { } preset && !(dto.Id is { } id && preset.Items.Contains(id)))
		{
			return false;
		}

		if (except != FilterGroup.Genres && Genres is { Count: > 0 } && dto.Genres?.Any(Genres.Contains) != true)
		{
			return false;
		}

		if (except != FilterGroup.Tags && Tags is { Count: > 0 } && dto.Tags?.Any(Tags.Contains) != true)
		{
			return false;
		}

		if (except != FilterGroup.Ratings && OfficialRatings is { Count: > 0 } && !OfficialRatings.Contains(dto.OfficialRating ?? ""))
		{
			return false;
		}

		// Seaglass 1.1.4 (the review, item 2): a title with no year is not of the year picked (it was let through: "2020 (3)"
		// showed 5); the year as the Filter menu writes it
		if (except != FilterGroup.Years && Years is { Count: > 0 }
			&& !(dto.ProductionYear is > 0 && Years.Contains(dto.ProductionYear.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))))
		{
			return false;
		}

		return true;
	}

	/// <summary>Nixie 1.4.0: every filter on, one chip each, in the Filter menu's order: Unwatched, Favorites, genres, years, ratings, tags.</summary>
	public IReadOnlyList<AppliedFilter> Applied()
	{
		var applied = new List<AppliedFilter>();
		if (Unwatched)
		{
			applied.Add(new AppliedFilter(FilterGroup.Unwatched, "", "Unwatched"));
		}

		if (Favorites)
		{
			applied.Add(new AppliedFilter(FilterGroup.Favorites, "", "Favorites"));
		}

		if (Watchlist)
		{
			applied.Add(new AppliedFilter(FilterGroup.Watchlist, "", Services.WatchlistWords.Filter)); // 1.12 (B6)
		}

		if (Preset is { } preset)
		{
			applied.Add(new AppliedFilter(FilterGroup.Preset, preset.Id, preset.Label));
		}

		applied.AddRange(Genres.Select(g => new AppliedFilter(FilterGroup.Genres, g, g)));
		applied.AddRange(Years.Select(y => new AppliedFilter(FilterGroup.Years, y, y)));
		applied.AddRange(OfficialRatings.Select(r => new AppliedFilter(FilterGroup.Ratings, r, $"Rated {r}")));
		applied.AddRange(Tags.Select(t => new AppliedFilter(FilterGroup.Tags, t, t)));
		return applied;
	}

	/// <summary>Nixie 1.4.0: a chip's ✕: that one filter off.</summary>
	public void Remove(AppliedFilter filter)
	{
		switch (filter.Group)
		{
			case FilterGroup.Unwatched:
				Unwatched = false;
				break;
			case FilterGroup.Favorites:
				Favorites = false;
				break;
			case FilterGroup.Watchlist:
				Watchlist = false; // 1.12 (B6)
				break;
			case FilterGroup.Preset:
				Preset = null;
				break;
			case FilterGroup.Genres:
				Genres.Remove(filter.Value);
				break;
			case FilterGroup.Years:
				Years.Remove(filter.Value);
				break;
			case FilterGroup.Ratings:
				OfficialRatings.Remove(filter.Value);
				break;
			case FilterGroup.Tags:
				Tags.Remove(filter.Value);
				break;
		}
	}

	/// <summary>The picked values of a facet's kind.</summary>
	public ObservableCollection<string>? Picked(FilterGroup group) => group switch
	{
		FilterGroup.Genres => Genres,
		FilterGroup.Years => Years,
		FilterGroup.Ratings => OfficialRatings,
		FilterGroup.Tags => Tags,
		_ => null,
	};
}
