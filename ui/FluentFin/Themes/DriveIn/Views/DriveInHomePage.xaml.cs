using System.Collections.ObjectModel;
using FluentFin.Controls;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.Themes.DriveIn.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Themes.DriveIn.Views;

/// <summary>Drive-in: Home (see DriveInHomePage.xaml), over the shared <see cref="HomeViewModel"/>.</summary>
public sealed partial class DriveInHomePage : Page
{
	public HomeViewModel ViewModel { get; } = App.GetService<HomeViewModel>();

	/// <summary>The Continue watching row: Continue Watching less what the screen features (<see cref="DriveInHome.ContinueRow"/>).</summary>
	public ObservableCollection<BaseItemViewModel> ContinueShown { get; } = [];

	private DriveInLayout? _layout;
	private bool _compact;
	private bool _arrivalFocus;
	private HomePlace? _restore;

	private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _noticeTimer;
	private bool _noticePointer;
	private bool _noticeFocus;
	private long _noticeShownAt;

	private TimeSpan NoticeShownFor => System.Diagnostics.Stopwatch.GetElapsedTime(_noticeShownAt);

	// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): the notice in the window's one stack (keys, the gamepad's way in, its place)
	private readonly HomeNoticeSlot _noticeSlot;

	public DriveInHomePage()
	{
		InitializeComponent();
		PlayAhead.Watch(this); // play start (124): the backend starts ahead when the pointer or the keyboard comes to a Play control (not on the arrival focus)
		// Nixie 1.7.5: kept whole by the frame for Back (its rows, its scroll, the card left from, at once); a new visit makes it anew
		// (NavigationService.KeptWhole)
		NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
		TopBar.SetExtendsUnder(this, true);
		// Nixie 1.12.3 (rows, step 5): the lot's screen is Home's hero, its sign beside it (HeroKeys): Up held from the rows ended
		// on the screen's Play with the page part way down, and Down from there only scrolled the page
		HeroKeys.Attach(Screen);
		HeroKeys.Attach(Sign, HeroDown.WithinFirst);
		_compact = ReadCompact();
		_noticeSlot = new HomeNoticeSlot(NoticePanel, UndoButton, NoticeCloseButton, Undo, HideNoticesButton, () => ViewModel.HideRemovedNotices()); // 1.13 (clear): its kind off
		ShowNotice(ViewModel.Notice);

		_noticeTimer = DispatcherQueue.CreateTimer();
		_noticeTimer.IsRepeating = false;
		// 1.14.1 (BH-1141-M2): the tick holds the page weakly (UiDispatch.WeakTick): a handler holding it kept every Home page alive
		_noticeTimer.Tick += UiDispatch.WeakTick(this, "Drive-in Home's notice timer", static (page, _) => page.OnNoticeTick());

		SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
		Loaded += (_, _) =>
		{
			FluentFin.Services.NavigationService.PlaceStep(this, "home's Loaded"); // Nixie 1.7.5 (rule 10)
			// the view model outlives the page (a theme switch makes a new one): listen only while shown
			ViewModel.PropertyChanged -= OnViewModelChanged;
			ViewModel.PropertyChanged += OnViewModelChanged;
			ViewModel.State.PropertyChanged -= OnHomeStateChanged; // 1.7.3: the sign's "Nothing up next" waits for Home's load
			ViewModel.State.PropertyChanged += OnHomeStateChanged;
			ViewModel.CardReturned -= OnCardReturned; // 1.12 (m2)
			ViewModel.CardReturned += OnCardReturned;
			_noticeSlot.Attach();
			ShowNotice(ViewModel.Notice);
			Watch(null, null);
			// the lot is opaque: nothing of the window's soft artwork shows behind Home
			AmbientBackdrop.Set(null);
			ApplyLayout(ActualWidth);
			Refresh();
			FluentFin.Services.NavigationService.PlaceStep(this, "home shown"); // Nixie 1.7.5 (rule 10)
			RestorePlace();
		};
		Unloaded += (_, _) =>
		{
			_noticeTimer.Stop();
			ViewModel.PropertyChanged -= OnViewModelChanged;
			ViewModel.State.PropertyChanged -= OnHomeStateChanged;
			ViewModel.CardReturned -= OnCardReturned; // 1.12 (m2)
			_noticeSlot.Detach();
			Unwatch();
		};
	}

	// the notice's time is up, unless it's held (the pointer or the keyboard on it)
	private void OnNoticeTick()
	{
		if (ViewModel.Notice is not { } notice)
		{
			return;
		}

		var held = _noticePointer || _noticeFocus;
		if (NoticeTiming.Closes(NoticeShownFor, held))
		{
			ViewModel.DismissNotice(notice);
		}
		else
		{
			StartNoticeTimer(held);
		}
	}

	// ---- the view model's changes ------------------------------------------------------------------------------------------

	private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		switch (e.PropertyName)
		{
			case nameof(HomeViewModel.Notice):
				OnNoticeChanged();
				break;
			case nameof(HomeViewModel.Hero):
				Refresh();
				break;
			case nameof(HomeViewModel.ContinueItems):
				Refresh();
				break;
			case nameof(HomeViewModel.NextUpItems):
			case nameof(HomeViewModel.IsContinueLoading):
			case nameof(HomeViewModel.IsNextUpLoading): // 1.7.3: the sign's "Nothing up next" once Next Up is in
				Refresh();
				break;
		}
	}

	// 1.7.3: Home's load done (or not), with a problem or not: whether the sign may say "Nothing up next"
	private void OnHomeStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(LoadState.Status) or nameof(LoadState.HasProblem))
		{
			Sign.IsNextUpKnown = ComingUpSign.KnowsNextUp(ViewModel.IsNextUpLoading, ViewModel.State.Status, ViewModel.State.HasProblem);
		}
	}

	private System.Collections.Specialized.INotifyCollectionChanged? _continueWatched;
	private System.Collections.Specialized.INotifyCollectionChanged? _nextUpWatched;

	private void Unwatch()
	{
		if (_continueWatched is not null)
		{
			_continueWatched.CollectionChanged -= OnItemsChanged;
		}

		if (_nextUpWatched is not null)
		{
			_nextUpWatched.CollectionChanged -= OnItemsChanged;
		}

		_continueWatched = null;
		_nextUpWatched = null;
	}

	private void Watch(object? _, object? __)
	{
		Unwatch();

		_continueWatched = ViewModel.ContinueItems;
		_nextUpWatched = ViewModel.NextUpItems;
		_continueWatched.CollectionChanged += OnItemsChanged;
		_nextUpWatched.CollectionChanged += OnItemsChanged;
	}

	private void OnItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Refresh();

	/// <summary>The screen's features, the Continue watching row and the sign, from what the view model shows now.</summary>
	private void Refresh()
	{
		if (IsLoaded && (!ReferenceEquals(_continueWatched, ViewModel.ContinueItems) || !ReferenceEquals(_nextUpWatched, ViewModel.NextUpItems)))
		{
			Watch(null, null);
		}

		var features = _layout?.HasScreen == false ? [] : ViewModel.DriveInFeatures();
		// Nixie 1.7.5: the same slides and entries are not made again (Home kept whole for Back is refreshed on its Loaded)
		if (!SameSlides(Screen.Slides, features))
		{
			Screen.Slides = features;
		}

		DriveInHome.Sync(ContinueShown, DriveInHome.ContinueRow(ViewModel.ContinueItems, x => x.Id, features), x => x.Id); // 1.23.11 (H1): a new card for a title, in its place
		DriveInRows.SetSubtitle(ContinueRow, DriveInHome.InProgressText(ViewModel.ContinueItems.Count(x => ContinueWatchingRules.IsUnderWay(x.Dto)))); // 1.12.3
		// 1.7.3: the sign's entries and its link's count from one list, the one the link opens (Next Up)
		Sign.IsNextUpKnown = ComingUpSign.KnowsNextUp(ViewModel.IsNextUpLoading, ViewModel.State.Status, ViewModel.State.HasProblem);
		Sign.HoldsMore = ViewModel.NextUpHoldsMore; // Nixie 1.13 (F5): "All of Up next (24+)"
		Sign.Items = ViewModel.DriveInUpNext();
		ContinueRow.Visibility = RowVisibility(ViewModel.IsContinueLoading, ContinueShown.Count);
		TryArrivalFocus();
	}

	/// <summary>Nixie 1.7.5: the same slides, in the same order, each as it was made (its item, its art, its lines).</summary>
	public static bool SameSlides(IReadOnlyList<HeroSlide>? shown, IReadOnlyList<HeroSlide> fresh) =>
		shown is not null && shown.Count == fresh.Count && shown.Zip(fresh).All(x => x.First == x.Second);

	// ---- the lot's layout ------------------------------------------------------------------------------------------------

	private void ApplyLayout(double width)
	{
		if (width <= 0)
		{
			return;
		}

		var layout = DriveInLayout.Home(width, _compact, PageTop());
		if (_layout is { } old && old == layout)
		{
			return;
		}

		var hadScreen = _layout?.HasScreen;
		_layout = layout;
		Lot.Height = layout.SceneHeight;
		SceneBack.Layout = layout;
		SceneFront.Layout = layout;
		Screen.Margin = new Thickness(layout.Screen.X, layout.Screen.Y, 0, 0);
		Screen.Width = layout.HasScreen ? layout.Screen.Width : 0;
		Screen.Height = layout.HasScreen ? layout.Screen.Height : 0;
		Screen.ShowDetails = layout.ShowDetails;
		Sign.Margin = layout.HasSign ? new Thickness(layout.Arrow.X, layout.Arrow.Y, 0, 0) : new Thickness(0);
		Sign.ApplyLayout(layout);
		ComingUpRow.Visibility = layout.HasSign ? Visibility.Collapsed : Visibility.Visible;
		RowsPanel.Margin = new Thickness(layout.Margin - 12, Math.Max(0, layout.RowsTop - layout.SceneHeight), 0, 0);
		if (hadScreen != layout.HasScreen)
		{
			Refresh();
		}
	}

	/// <summary>How far below the window's top this page starts (0 under the top bar).</summary>
	private double PageTop()
	{
		try
		{
			return XamlRoot?.Content is UIElement root ? TransformToVisual(root).TransformPoint(default).Y : 0;
		}
		catch (ArgumentException)
		{
			return 0;
		}
	}

	private static bool ReadCompact()
	{
		try
		{
			return App.GetService<ILocalSettingsService>().ReadSetting(DriveInHome.CompactHomeKey, false);
		}
		catch (Exception)
		{
			return false;
		}
	}

	// ---- arrival: Resume has the keyboard; Back: the place the user left ------------------------------------------------

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		var back = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward;
		_restore = back ? HomePlace.Recall(ViewModel.JellyfinClient.UserId) : null;
		_arrivalFocus = !back;
		_arrivedAt = System.Diagnostics.Stopwatch.GetTimestamp();
		base.OnNavigatedTo(e);
	}

	private long _arrivedAt;

	/// <summary>How long after arriving the page may still put the keyboard on Resume (the features may come a moment later).</summary>
	public static readonly TimeSpan ArrivalFocusFor = TimeSpan.FromSeconds(4);

	private void TryArrivalFocus()
	{
		if (!_arrivalFocus || !IsLoaded || XamlRoot is null)
		{
			return;
		}

		if (System.Diagnostics.Stopwatch.GetElapsedTime(_arrivedAt) > ArrivalFocusFor)
		{
			_arrivalFocus = false;
			return;
		}

		// Nixie 1.4.0 (review of wip/140-fix2): the app's one arrival rule (FluentFin.Services.ArrivalFocus): never once the user
		// pressed a key, clicked or turned the wheel since Home came, nor out of a text box they went to, nor after R or a theme
		// switch (their restore puts the keyboard back)
		if (FluentFin.Services.ArrivalFocus.WhyNot(this) is not null)
		{
			_arrivalFocus = false;
			return;
		}

		// no screen (Compact Home): the first card of Continue watching, Enter resumes it
		var done = _layout?.HasScreen == true ? Screen.FocusPrimary() : ContinueRow.FocusItem(_ => true, FocusState.Programmatic);
		if (done)
		{
			_arrivalFocus = false;
		}
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		var row = ShelfRow.LastUsed is { } used && IsMine(used) ? used : null;
		var item = HomePlace.IdOf(row?.LastItem);
		HomePlace.Remember(ViewModel.JellyfinClient.UserId, new HomePlace(PageScroller.VerticalOffset, item is null ? null : row!.Header, item));
		base.OnNavigatedFrom(e);
	}

	private bool IsMine(DependencyObject element) => OutdoorScreen.IsInside(element, this);

	// Nixie 1.7.5: Back's restore, held while it waits for the rows
	private Microsoft.UI.Dispatching.DispatcherQueueTimer? _restoreTimer;

	private void RestorePlace()
	{
		if (_restore is not { } place)
		{
			return;
		}

		_restore = null;
		var started = System.Diagnostics.Stopwatch.GetTimestamp();
		// Nixie 1.7.5: held by the page while it waits (a timer only a local holds can be collected before it ticks)
		_restoreTimer?.Stop();
		var timer = _restoreTimer = DispatcherQueue.CreateTimer();
		timer.Interval = TimeSpan.FromMilliseconds(50);
		// 1.14.1 (BH-1141-M2): the tick holds the page weakly (UiDispatch.WeakTick), as the notice timer's
		timer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, (place, started), "Drive-in Home's place for Back", static (page, s, t) => page.RestoreTick(t, s.place, s.started));
		timer.Start();
	}

	// Back's place: put back once the rows are there (RestorePlace)
	private void RestoreTick(Microsoft.UI.Dispatching.DispatcherQueueTimer t, HomePlace place, long started)
	{
		if (XamlRoot is null)
		{
			t.Stop();
			return;
		}

		if (HomePlace.Waits(PageScroller.ScrollableHeight, place.Offset, ViewModel.IsLoading, System.Diagnostics.Stopwatch.GetElapsedTime(started))) // Nixie 1.7.4: laid out too
		{
			return;
		}

		t.Stop();
		FluentFin.Services.NavigationService.PlaceStep(this, PageScroller.ScrollableHeight >= place.Offset - 1 ? "rows tall enough" : "rows short"); // 1.7.5
		PageScroller.ChangeView(null, Math.Min(place.Offset, PageScroller.ScrollableHeight), null, disableAnimation: true);
		PageScroller.UpdateLayout();
		if (FluentFin.Services.ReturnFocus.Owns(this))
		{
			place = place with { Row = null }; // 1.23.1: Home was left from its Play, not from the row used last: no card takes the keyboard
		}

		// Nixie 1.4.0 (review of wip/140-fix2): Back's card takes the keyboard by the app's one arrival rule (not once the user
		// moved while Home came back, nor out of a text box they went to)
		if (place.Row is { } header && place.ItemId is { } id && FluentFin.Services.ArrivalFocus.WhyNot(this) is null)
		{
			ShelfRow.Shown.FirstOrDefault(r => r.Header == header && IsMine(r))?
				.FocusItem(x => HomePlace.IdOf(x) == id, FocusState.Programmatic);
		}

		FluentFin.Services.NavigationService.PlacePutBack(this, "place"); // Nixie 1.7.5 (rule 10): Back's place, its time
	}

	// ---- x:Bind helpers -------------------------------------------------------------------------------------------------

	public static Visibility SectionVisibility(bool isLoading, bool hasItems) =>
		isLoading || hasItems ? Visibility.Visible : Visibility.Collapsed;

	public static Visibility LoadedVisibility(bool isLoading) => isLoading ? Visibility.Collapsed : Visibility.Visible;

	/// <summary>The Continue watching row: once loaded, and while it has a card the screen does not already show.</summary>
	public static Visibility RowVisibility(bool isLoading, int count) => !isLoading && count > 0 ? Visibility.Visible : Visibility.Collapsed;

	/// <summary>Beside a "New in" marquee: "12 new".</summary>
	public static string NewCount(int count) => count > 0 ? $"{count} new" : "";

	// ---- keys and links -------------------------------------------------------------------------------------------------

	private void NextUpInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (FluentFin.Services.HomeLetterKeys.Ignore(XamlRoot)) // 1.5 (L1, L2): the switch, then typing
		{
			return;
		}

		// to the sign (or the row), never playing: a single letter must not start a video
		args.Handled = _layout?.HasSign == true ? Sign.FocusFirst() : ComingUpRow.FocusRow();
	}

	private void ContinueInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (FluentFin.Services.HomeLetterKeys.Ignore(XamlRoot)) // 1.5 (L1, L2): the switch, then typing
		{
			return;
		}

		args.Handled = ContinueRow.FocusRow() || Screen.FocusPrimary(FocusState.Keyboard);
	}

	private void Sign_AllRequested(object? sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.NextUpSeeAllRequest()); // Nixie 1.13 (F5): the sign's list (Next up), past its 24

	private void Sign_NextFeatureRequested(object? sender, EventArgs e) => Screen.ShowNext();

	private void ContinueSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.ContinueSeeAllRequest()); // Nixie 1.13 (F5): past the row's 12

	private void NextUpSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.NextUpSeeAllRequest()); // Nixie 1.13 (F5): past the row's 24

	private void RecentSeeAll(object sender, EventArgs e) => FluentFin.Views.HomePage.OpenRecentSeeAll(ViewModel, sender); // 1.13 (D1): New films and New shows too

	// 1.12 (Silo extras, B6): the watchlist row's See all: every title of it read, as a grid
	// 1.13 (silo2, #2/#7): a Silo row's See all: every card of Silo's list, as a grid
	private void SiloSeeAll(object sender, EventArgs e)
	{
		if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: Core.ViewModels.SiloHomeRowViewModel row })
		{
			App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.SiloRowSeeAllRequest(row));
		}
	}

	// 1.19 (social): the Friends page holds every suggestion, with Dismiss and Undo
	private void SuggestedSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<Core.Social.FriendsViewModel>();

	private void WatchlistSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.WatchlistSeeAllRequest()); // 1.12 review (Minor): the rest read when it opens

	// 1.6 collections: a Made by Nixie row's "See all" opens its collection
	private void NixieSeeAll(object sender, EventArgs e)
	{
		if (sender is Microsoft.UI.Xaml.FrameworkElement { Tag: Core.ViewModels.NixieHomeRowViewModel row })
		{
			ViewModel.OpenNixieRow(row);
		}
	}

	// ---- the removal notice: the shared Home's behaviour --------------------------------------------------------------

	private void OnNoticeChanged()
	{
		_noticeTimer.Stop();
		ShowNotice(ViewModel.Notice);
		if (ViewModel.Notice is null)
		{
			return;
		}

		_noticeShownAt = System.Diagnostics.Stopwatch.GetTimestamp();
		StartNoticeTimer(_noticePointer || _noticeFocus);
		DispatcherQueue.TryEnqueue(() =>
		{
			if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is null && ViewModel.Notice?.CanUndo == true)
			{
				_ = ContinueRow.FocusRow() || ShelfRow.Shown.Where(IsMine).Any(r => r.FocusRow());
			}
		});
	}

	private void StartNoticeTimer(bool held, bool afterHold = false)
	{
		_noticeTimer.Stop();
		_noticeTimer.Interval = NoticeTiming.Remaining(NoticeShownFor, held, afterHold);
		_noticeTimer.Start();
	}

	private void ShowNotice(HomeNotice? notice)
	{
		NoticeText.Text = HomeNoticeSlot.TextOf(notice); // 1.14.1 (BH-1141-m1): a silent one is neither drawn nor said
		UndoButton.Visibility = notice?.CanUndo == true ? Visibility.Visible : Visibility.Collapsed;
		NoticePanel.Visibility = HomeNoticeSlot.VisibilityOf(notice);
		_noticeSlot.Show(notice); // 1.12
	}

	private void HoldNotice(bool pointer, bool focus)
	{
		_noticePointer = pointer;
		_noticeFocus = focus;
		if (ViewModel.Notice is not null)
		{
			StartNoticeTimer(pointer || focus, afterHold: !(pointer || focus));
		}
	}

	private void Notice_PointerEntered(object sender, PointerRoutedEventArgs e) => HoldNotice(true, _noticeFocus);

	private void Notice_PointerExited(object sender, PointerRoutedEventArgs e) => HoldNotice(false, _noticeFocus);

	private void Notice_GotFocus(object sender, RoutedEventArgs e) => HoldNotice(_noticePointer, true);

	private void Notice_LostFocus(object sender, RoutedEventArgs e) => HoldNotice(_noticePointer, false);

	private async void UndoButton_Click(object sender, RoutedEventArgs e) => await Undo();

	private async Task Undo()
	{
		var item = ViewModel.Notice?.Card; // 1.12 (silo, B8): a hidden show's card is on either row
		var keeps = KeepsKeyboard(); // 1.12 (m2): from the notice, or from the rows and the sign (Ctrl+Z, X)
		var undo = ViewModel.UndoRemoval();
		if (item is not null && keeps)
		{
			FocusCard(item);
		}

		await undo;
	}

	// 1.12 (m2): the keyboard on the notice, nowhere, or where the card comes back (Continue watching, Coming up, the sign): it goes to it
	private bool KeepsKeyboard()
	{
		var focused = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
		return focused is null || OutdoorScreen.IsInside(focused, NoticePanel) || OutdoorScreen.IsInside(focused, ContinueRow)
			|| OutdoorScreen.IsInside(focused, ComingUpRow) || OutdoorScreen.IsInside(focused, Sign);
	}

	private bool FocusCard(BaseItemViewModel item)
	{
		Refresh();
		ContinueRow.UpdateLayout();
		return ContinueRow.FocusItemInView(x => ReferenceEquals(x, item), FocusState.Keyboard) // 1.12: the page may be at its bottom
			|| (ComingUpRow.Visibility == Visibility.Visible && ComingUpRow.FocusItemInView(x => ReferenceEquals(x, item), FocusState.Keyboard))
			|| (_layout?.HasSign == true && Sign.FocusItem(item.Id)); // 1.12 (B8: the review's Minor 4): Next up's entries are on the sign
	}

	// 1.12 (m2): a hide or removal the server refused put its card back: the keyboard on the rows or the sign goes to it
	private void OnCardReturned(object? sender, BaseItemViewModel card)
	{
		if (KeepsKeyboard())
		{
			FocusCard(card);
		}
	}

	private void NoticeCloseButton_Click(object sender, RoutedEventArgs e)
	{
		if (ViewModel.Notice is { } notice)
		{
			ViewModel.DismissNotice(notice);
		}
	}
}
