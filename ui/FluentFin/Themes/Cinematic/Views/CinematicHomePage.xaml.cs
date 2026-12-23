using CommunityToolkit.WinUI;
using FluentFin.Controls;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using FluentFin.Themes.Cinematic.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Themes.Cinematic.Views;

/// <summary>Cinematic's Home (see CinematicHomePage.xaml), over the shared <see cref="HomeViewModel"/>.</summary>
public sealed partial class CinematicHomePage : Page
{
	/// <summary>Under this window width the layout is the narrow one (the mockup's 1100 x 900): smaller stills and margins, dots.</summary>
	public const double NarrowBelow = 1400;

	/// <summary>The first screen is never shorter than this: a short window scrolls instead of laying the words over the shelf.</summary>
	public const double MinFirstScreen = 640;

	public HomeViewModel ViewModel { get; } = App.GetService<HomeViewModel>();

	[GeneratedDependencyProperty(DefaultValue = 384.0)]
	public partial double StillWidth { get; set; }

	[GeneratedDependencyProperty(DefaultValue = 216.0)]
	public partial double StillHeight { get; set; }

	[GeneratedDependencyProperty]
	public partial Thickness RowMargin { get; set; }

	[GeneratedDependencyProperty]
	public partial Thickness PlaceholderMargin { get; set; }

	private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _noticeTimer;
	private bool _noticePointer;
	private bool _noticeFocus;
	private long _noticeShownAt;
	private bool? _narrow;

	private TimeSpan NoticeShownFor => System.Diagnostics.Stopwatch.GetElapsedTime(_noticeShownAt);

	// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): the notice in the window's one stack (keys, the gamepad's way in, its place)
	private readonly HomeNoticeSlot _noticeSlot;

	public CinematicHomePage()
	{
		CinematicResources.Ensure();
		InitializeComponent();
		PlayAhead.Watch(this); // play start (124): the backend starts ahead when the pointer or the keyboard comes to a Play control
		// Nixie 1.7.5: kept whole by the frame for Back (its rows, its scroll, the card left from, at once); a new visit makes it anew
		// (NavigationService.KeptWhole)
		NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
		_noticeSlot = new HomeNoticeSlot(NoticePanel, UndoButton, NoticeCloseButton, Undo, HideNoticesButton, () => ViewModel.HideRemovedNotices()); // 1.13 (clear): its kind off
		ShowNotice(ViewModel.Notice);

		_noticeTimer = DispatcherQueue.CreateTimer();
		_noticeTimer.IsRepeating = false;
		// 1.14.1 (BH-1141-M2): the tick holds the page weakly (UiDispatch.WeakTick): a handler holding it kept every Home page alive
		_noticeTimer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, "Cinematic Home's notice timer", static (page, _) => page.OnNoticeTick());
		// Nixie 1.4.0 (bug hunt m6): the view model outlives the page ("Choose a look" hands it to the new theme's Home): listen
		// only while shown. Subscribed in the constructor, the old page kept listening, and its notice timer closed the new
		// page's "Removed from Continue Watching · Undo" under the user's pointer.
		Unloaded += (_, _) =>
		{
			_noticeTimer.Stop();
			ViewModel.PropertyChanged -= OnViewModelChanged;
			ViewModel.UpNext.PropertyChanged -= OnUpNextChanged;
			ViewModel.CardReturned -= OnCardReturned; // 1.12 (m2)
			_noticeSlot.Detach();
		};
		Loaded += (_, _) =>
		{
			ViewModel.PropertyChanged -= OnViewModelChanged;
			ViewModel.PropertyChanged += OnViewModelChanged;
			ViewModel.UpNext.PropertyChanged -= OnUpNextChanged;
			ViewModel.UpNext.PropertyChanged += OnUpNextChanged;
			ViewModel.CardReturned -= OnCardReturned;
			ViewModel.CardReturned += OnCardReturned;
			_noticeSlot.Attach();
			ResumeNotice();
			LayoutFirstScreen();
			RestorePlace();
		};
		PageScroller.SizeChanged += (_, _) => LayoutFirstScreen();
		UpNextBlock.SizeChanged += (_, _) => Hero.ContentBottom = UpNextBlock.ActualHeight;
		UpNextRow.Loaded += (_, _) => CinematicShelf.Fit(UpNextRow, 16, ViewModel.UpNext.Summary);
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
			StartNoticeTimer(held, afterHold: false);
		}
	}

	private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(HomeViewModel.Notice))
		{
			OnNoticeChanged();
		}
		else if (e.PropertyName == nameof(HomeViewModel.Hero))
		{
			LayoutFirstScreen();
		}
	}

	private void OnUpNextChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(UpNextShelf.Summary))
		{
			CinematicShelf.SetSummary(UpNextRow, ViewModel.UpNext.Summary);
		}
	}

	/// <summary>
	/// Nixie 1.4.0 (bug hunt m6): shown (again, or first after "Choose a look" handed the view model over): the notice as it is
	/// now, timed by this page, the one the pointer and the keyboard are on.
	/// </summary>
	private void ResumeNotice()
	{
		ShowNotice(ViewModel.Notice);
		if (ViewModel.Notice is not null && !_noticeTimer.IsRunning)
		{
			_noticeShownAt = System.Diagnostics.Stopwatch.GetTimestamp();
			StartNoticeTimer(_noticePointer || _noticeFocus, afterHold: false);
		}
	}

	// ---- the layout ---------------------------------------------------------------------------------------------------

	/// <summary>
	/// The first screen is the window's height (the hero's art fills it, the Up next shelf sits at its foot), never under
	/// <see cref="MinFirstScreen"/>; with no slide to show, the shelf simply starts under the bar. A narrow window takes the
	/// mockup's 1100 px sizes.
	/// </summary>
	private void LayoutFirstScreen()
	{
		var width = PageScroller.ActualWidth;
		var height = PageScroller.ViewportHeight > 0 ? PageScroller.ViewportHeight : PageScroller.ActualHeight;
		if (width <= 0 || height <= 0)
		{
			return;
		}

		var narrow = width < NarrowBelow;
		var hasHero = ViewModel.Hero.Count > 0;
		FirstScreen.Height = hasHero ? Math.Max(MinFirstScreen, height) : double.NaN;
		UpNextBlock.Padding = new Thickness(0, hasHero ? 0 : 84, 0, narrow ? 20 : 28);
		Horizon.Visibility = hasHero ? Visibility.Visible : Visibility.Collapsed;
		if (_narrow == narrow)
		{
			return;
		}

		_narrow = narrow;
		var side = narrow ? 48 : 96;
		var still = narrow ? 12 : 16;
		Hero.IsNarrow = narrow;
		StillWidth = narrow ? 300 : 384;
		StillHeight = narrow ? 169 : 216;
		UpNextRow.Margin = new Thickness(side - still, 0, 0, 0);
		UpNextRow.SwapTemplate((DataTemplate)Resources[narrow ? "UpNextSmall" : "UpNextLarge"]); // Nixie 1.13 (cine, F1): the keyboard kept on its card
		UpNextPlaceholder.Margin = new Thickness(side, 0, 0, 0);
		StateView.Margin = new Thickness(side, 0, side, 12);
		RowMargin = new Thickness(side - 12, 0, 0, 0);
		PlaceholderMargin = new Thickness(side, 0, 0, 0);
		CinematicShelf.Fit(UpNextRow, still, ViewModel.UpNext.Summary);
		foreach (var row in ShelfRow.Shown.Where(IsMine))
		{
			if (!ReferenceEquals(row, UpNextRow))
			{
				CinematicShelf.Fit(row, 12, null);
			}
		}
	}

	private void RecentRow_Loaded(object sender, RoutedEventArgs e)
	{
		if (sender is ShelfRow row)
		{
			CinematicShelf.Fit(row, 12, null);
			row.KeysBringWhole = true; // Nixie 1.13 (cine, the hunt's Feel #5): the next row drawn before the keyboard comes
		}
	}

	public static Visibility UpNextVisibility(bool isLoading, bool hasItems) => !isLoading && hasItems ? Visibility.Visible : Visibility.Collapsed;

	public static Visibility LoadedVisibility(bool isLoading) => isLoading ? Visibility.Collapsed : Visibility.Visible;

	// ---- Back to Home puts the user where they were (as the shared Home) ------------------------------------------------

	private HomePlace? _restore;

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		_restore = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward ? HomePlace.Recall(ViewModel.JellyfinClient.UserId) : null;
		base.OnNavigatedTo(e);
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		var row = ShelfRow.LastUsed is { } used && IsMine(used) ? used : null;
		var item = HomePlace.IdOf(row?.LastItem);
		HomePlace.Remember(ViewModel.JellyfinClient.UserId, new HomePlace(PageScroller.VerticalOffset, item is null ? null : row!.Header, item));
		base.OnNavigatedFrom(e);
	}

	private bool IsMine(DependencyObject element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, this))
			{
				return true;
			}
		}

		return false;
	}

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
		timer.Tick += FluentFin.Services.UiDispatch.WeakTick(this, (place, started), "Cinematic Home's place for Back", static (page, s, t) => page.RestoreTick(t, s.place, s.started));
		timer.Start();
	}

	// Back's place: put back once the rows are there (RestorePlace)
	private void RestoreTick(Microsoft.UI.Dispatching.DispatcherQueueTimer t, HomePlace place, long started)
	{
		var waited = System.Diagnostics.Stopwatch.GetElapsedTime(started);
		if (XamlRoot is null)
		{
			t.Stop();
			return;
		}

		if (HomePlace.Waits(PageScroller.ScrollableHeight, place.Offset, ViewModel.IsLoading, waited)) // Nixie 1.7.4: laid out too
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

	// ---- the notice after a removal, with its Undo (the shared Home's) --------------------------------------------------

	private void OnNoticeChanged()
	{
		_noticeTimer.Stop();
		ShowNotice(ViewModel.Notice);
		if (ViewModel.Notice is null)
		{
			return;
		}

		_noticeShownAt = System.Diagnostics.Stopwatch.GetTimestamp();
		StartNoticeTimer(_noticePointer || _noticeFocus, afterHold: false);
		DispatcherQueue.TryEnqueue(() =>
		{
			if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is null && ViewModel.Notice?.CanUndo == true)
			{
				_ = UpNextRow.FocusRow() || ShelfRow.Shown.Where(IsMine).Any(r => r.FocusRow());
			}
		});
	}

	private void StartNoticeTimer(bool held, bool afterHold)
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
		var item = ViewModel.Notice?.Card; // 1.12 (silo, B8): a hidden show's card too (Up next has both rows' cards)
		var keeps = KeepsKeyboard(); // 1.12 (m2): from the notice, or from Up next (Ctrl+Z, X)
		var undo = ViewModel.UndoRemoval();
		if (item is not null && keeps)
		{
			FocusCard(item);
		}

		await undo;
	}

	// 1.12 (m2): the keyboard on the notice, nowhere, or on Up next: it goes to the card that came back, not the one that took its place
	private bool KeepsKeyboard()
	{
		var focused = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
		return focused is null || IsInside(focused, NoticePanel) || IsInside(focused, UpNextRow);
	}

	private bool FocusCard(BaseItemViewModel item)
	{
		UpNextRow.UpdateLayout();
		return UpNextRow.FocusItemInView(x => ReferenceEquals(x, item), FocusState.Keyboard); // the page may be at its bottom (the gamepad's way to the notice)
	}

	// 1.12 (m2): a hide or removal the server refused put its card back: the keyboard on Up next goes to it
	private void OnCardReturned(object? sender, BaseItemViewModel card)
	{
		if (KeepsKeyboard())
		{
			FocusCard(card);
		}
	}

	private static bool IsInside(DependencyObject element, DependencyObject ancestor)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, ancestor))
			{
				return true;
			}
		}

		return false;
	}

	private void NoticeCloseButton_Click(object sender, RoutedEventArgs e)
	{
		if (ViewModel.Notice is { } notice)
		{
			ViewModel.DismissNotice(notice);
		}
	}

	// ---- keys: N and C take the keyboard to Up next (never playing: a stray letter must not start a video) -------------

	private void NextUpInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (FluentFin.Services.HomeLetterKeys.Ignore(XamlRoot)) // 1.5 (L1, L2): the switch, then typing
		{
			return;
		}

		// the first episode that came from Next Up, else the shelf's remembered still
		args.Handled = UpNextRow.FocusItem(x => x is BaseItemViewModel item && ViewModel.UpNext.IsNextUp(item), FocusState.Keyboard) || UpNextRow.FocusRow();
	}

	private void ContinueInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (FluentFin.Services.HomeLetterKeys.Ignore(XamlRoot)) // 1.5 (L1, L2): the switch, then typing
		{
			return;
		}

		args.Handled = UpNextRow.FocusRow();
	}

	// ---- See all ---------------------------------------------------------------------------------------------------------

	private void UpNextSeeAll(object sender, EventArgs e) =>
		App.GetService<FluentFin.Contracts.Services.INavigationService>().NavigateTo<ItemGridViewModel>(ViewModel.UpNextSeeAllRequest()); // Nixie 1.13 (F5): past the rows' 12 and 24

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
}
