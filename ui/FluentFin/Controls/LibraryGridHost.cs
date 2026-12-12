using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.4.0: what every theme's library page did in four copies, once: the focus a jump, a Back or an arrival asks for
/// (<see cref="LibraryViewModel.FocusRequest"/>), Back's scroll before its card, an A to Z jump's row put at the top (the
/// UX review's X16), the first poster focused on arrival (X8, item 4), type-to-jump (item 4), and the letter in view and
/// the position readout from the first title in view (item 13). For the pages whose grid is a <see cref="CardGrid"/>
/// (Classic, Drive-in, Cinematic); Editorial's lines do the same over their own grid.
/// </summary>
internal sealed class LibraryGridHost
{
	private readonly Page _page;
	private readonly LibraryViewModel _vm;
	private readonly ScrollView _scroller;
	private readonly ItemsRepeater _repeater;
	private readonly CardGrid _grid;

	// how the card asked for gets the focus: a jump by the keyboard, the keyboard's; by a click, or an arrival, the program's
	private FocusState _jumpFocus = FocusState.Keyboard;
	private bool _jumped;
	private bool _focusOnLoad;
	private int _returnScroll = -1;
	private (int Index, FocusState State) _returnFocus = (-1, FocusState.Keyboard);
	private bool _returnLate;
	private bool _viewQueued;
	// 1.12.5: an order made behind the window: the first card's keyboard after a new order, and the card the keyboard was on as a fold landed
	private bool _firstCardAfterSort;
	private (BaseItemViewModel Item, FocusState State)? _keep;

	public LibraryGridHost(Page page, LibraryViewModel vm, ScrollView scroller, ItemsRepeater repeater, CardGrid grid, LetterBar? letters = null)
	{
		_page = page;
		_vm = vm;
		_scroller = scroller;
		_repeater = repeater;
		_grid = grid;
		// Nixie 1.14.5: the grid reads the titles with a key each (LibraryGridItems): a fold of later pages, or any reset, keeps the cards
		// drawn (each page's ItemsSource="{x:Bind ViewModel.Items}" made every card in view again on each one)
		repeater.ItemsSource = new LibraryGridItems(vm.Items);

		scroller.ScrollCompleted += Scroller_ScrollCompleted;
		page.Loaded += FocusOnLoad;
		scroller.Loaded += FocusOnLoad;
		grid.SetPlace(0, vm.TotalCount);
		grid.TypeAhead = (typed, from) => _vm.TypeAhead(typed, from);
		// R or F5 (a new view model for the same library): the sort, the filters and the card are put back, as for Back
		// (R and F5 keep the place; the lit tab chosen again starts at the top: LastRefreshKeepsPlace false)
		vm.ReloadedInPlace = () => App.GetService<Contracts.Services.INavigationService>() is Services.NavigationService { LastNavigationWasRefresh: true, LastRefreshKeepsPlace: true };
		// after R, a user who moved first keeps the keyboard where they put it (the refresh's own restore yields the same way);
		// Nixie 1.4.0 (bug hunt m4): and on arrival and Back too: the app's one arrival rule (LibraryViewModel.FocusYields asks
		// Services.ArrivalFocus.LibraryYields for the load's focus), so the page sets no rule of its own
		// Nixie 1.7.4: only while the page is shown (Back hands a kept view model to a new page: WhileLoaded)
		FluentFin.Services.WhileLoaded.Listen(page, vm, (_, e) =>
		{
			switch (e.PropertyName)
			{
				case nameof(LibraryViewModel.TotalCount):
					_grid.SetPlace(0, _vm.TotalCount);
					QueueView();
					break;
				case nameof(LibraryViewModel.FocusRequest) or nameof(LibraryViewModel.IsLoading):
					FocusRequested();
					break;
				case nameof(LibraryViewModel.IsSorting) when !_vm.IsSorting:
					// 1.12.5: the order lands next (its titles said at once): the card the keyboard is on now is the one a fold keeps it on
					_keep = FocusedCard();
					if (_firstCardAfterSort)
					{
						_firstCardAfterSort = false;
						if (!FocusIsElsewhere())
						{
							FirstCardLater(); // (unless the user took the keyboard elsewhere while it was made)
						}
					}

					break;
				case nameof(LibraryViewModel.SortBy) or nameof(LibraryViewModel.Order) or nameof(LibraryViewModel.AppliedFilters):
					// another order or another set of titles starts at its top (the old place would be the middle of anything)
					if (!_vm.IsLoading)
					{
						ToTop();
					}

					QueueView();
					break;
			}
		});
		var items = (System.Collections.Specialized.INotifyCollectionChanged)vm.Items;
		System.Collections.Specialized.NotifyCollectionChangedEventHandler itemsChanged = (_, e) =>
		{
			if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset && _vm.UpdatingFromPage && _keep is { } keep)
			{
				KeepCard(keep); // 1.12.5
			}

			_keep = null;
			SayCardsAfterLayout(); // 1.14.5
			QueueView();
		};
		FluentFin.Services.WhileLoaded.Hold(page, () => items.CollectionChanged += itemsChanged, () => items.CollectionChanged -= itemsChanged);
		repeater.ElementIndexChanged += (_, _) => QueueView();
		// Nixie 1.14.5 (rule 10, detailed logging): the cards the grid made, moved and let go, said after the layout a change of its
		// titles brought (a fold that made every card in view again said so; the libflow-real-themes check reads these lines)
		repeater.ElementPrepared += (_, _) => _cards.Made++;
		repeater.ElementIndexChanged += (_, _) => _cards.Moved++;
		repeater.ElementClearing += (_, _) => _cards.Cleared++;

		if (letters is not null)
		{
			letters.Jumped += (_, e) => Jumping(e.FocusState);
		}

		scroller.ViewChanged += (_, _) => QueueView();
		repeater.ElementPrepared += (_, _) => QueueView();
		// the letter follows the keyboard along the grid too
		repeater.GotFocus += (_, _) => QueueView();
	}

	/// <summary>A page's own A to Z (Drive-in's board) was pressed: its card gets the focus the way the letter was pressed, its row at the top.</summary>
	public void Jumping(FocusState state)
	{
		_jumpFocus = state;
		_jumped = true;
	}

	public void OnNavigatedTo(NavigationEventArgs e)
	{
		_vm.ComingBack = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward;
		_jumpFocus = FocusState.Keyboard;
		_jumped = false;
	}

	public void OnNavigatedFrom()
	{
		// 1.12.5 (the review of 5894db4b): a first card owed to an order on its way, or a card kept across a fold, isn't owed after leaving
		// (Back to the page puts its own card back)
		_firstCardAfterSort = false;
		_keep = null;
		_vm.LeftAt(_grid.LastItem as BaseItemViewModel, _scroller.VerticalOffset);
	}

	private void FocusOnLoad(object sender, RoutedEventArgs e)
	{
		// Nixie 1.7.5: or a place asked for while the page was out of the window: a page kept whole for Back hears its view model
		// only from its Loaded (WhileLoaded), and Back's place was asked before it (back-gate7, Drive-in: the keyboard on Back)
		if (_focusOnLoad || _vm.FocusRequest >= 0 || _vm.ReturnOffset is not null)
		{
			_focusOnLoad = false;
			Services.NavigationService.PlaceStep(_page, "loaded"); // 1.7.5
			FocusRequested();
		}
	}

	/// <summary>The card a jump, a Back or the arrival asked for: focused once the grid has it (it may still be loading).</summary>
	private void FocusRequested()
	{
		if (_vm.IsLoading || (_vm.FocusRequest < 0 && _vm.ReturnOffset is null))
		{
			return;
		}

		// Nixie 1.4.0 (bug hunt M3): through the guard: a failure here is logged, it cannot end the app. Nixie 1.7.5: Back's place
		// (a kept library shown as it was) at the normal priority: on the low one it waited for the posters' work, and the grid
		// showed its top for up to 2.5 s under load before it moved to where it was (BackPlacePriority)
		var priority = BackPlacePriority(_vm.ReturnOffset is not null, Services.NavigationService.PuttingBack(_page));
		Services.UiDispatch.Enqueue(_page.DispatcherQueue, "the library's focus", () =>
		{
			if (_vm.IsLoading)
			{
				return;
			}

			// a library that answers at once (Back: 100 ms) can be in before the page, or the grid, is in the window
			if (_page.XamlRoot is null || !_page.IsLoaded || _scroller.XamlRoot is null || !_scroller.IsLoaded)
			{
				_focusOnLoad = true;
				Services.NavigationService.PlaceStep(_page, "not loaded"); // 1.7.5
				return;
			}

			_page.UpdateLayout();
			var index = _vm.FocusRequest;
			_vm.FocusRequest = -1; // done: a Retry later does not take the focus again
			var arrival = _vm.ArrivalFocus;
			_vm.ArrivalFocus = false;
			var late = _vm.LateFocus;
			_vm.LateFocus = false;
			var jumped = _jumped;
			_jumped = false;
			var state = arrival ? FocusState.Programmatic : _jumpFocus;
			_jumpFocus = FocusState.Keyboard;

			// Back: how far down the grid was (so the card is where it was on screen), then the card
			if (_vm.ReturnOffset is { } offset && Math.Abs(Math.Min(offset, _scroller.ScrollableHeight) - _scroller.VerticalOffset) >= 1)
			{
				_vm.ReturnOffset = null;
				_scroller.UpdateLayout();
				_returnScroll = _scroller.ScrollTo(0, Math.Min(offset, _scroller.ScrollableHeight), new ScrollingScrollOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
				Services.NavigationService.PlaceStep(_page, $"scroll asked ({(int)Math.Min(offset, _scroller.ScrollableHeight)} of {(int)offset} px)"); // 1.7.5
				Services.NavigationService.StepWhenAt(_page, _scroller, Math.Min(offset, _scroller.ScrollableHeight)); // 1.7.5
				_returnFocus = (index, state);
				_returnLate = late;
				return;
			}

			_vm.ReturnOffset = null;
			if (index >= 0 && _vm.FocusYields?.Invoke() != true && !(late && FocusIsElsewhere()))
			{
				_grid.FocusAndHold(index, state, atTop: jumped);
			}

			if (index >= 0)
			{
				Services.NavigationService.PlacePutBack(_page, "place"); // (a pass queued before the place was put back does nothing: no line)
			}
		}, priority);
	}

	/// <summary>
	/// Nixie 1.7.5: the priority of the library's focus pass: normal for the place of a library Back shows as it was (its grid
	/// is there already; the pass makes its own layout), low otherwise (an arrival or a jump waits for the grid's work).
	/// </summary>
	public static Microsoft.UI.Dispatching.DispatcherQueuePriority BackPlacePriority(bool returnOffset, bool puttingBack) =>
		returnOffset && puttingBack ? Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal : Microsoft.UI.Dispatching.DispatcherQueuePriority.Low;

	private void Scroller_ScrollCompleted(ScrollView sender, ScrollingScrollCompletedEventArgs args)
	{
		if (args.CorrelationId != _returnScroll)
		{
			return;
		}

		_returnScroll = -1;
		Services.NavigationService.PlaceStep(_page, "scrolled"); // 1.7.5
		var late = _returnLate;
		_returnLate = false;
		if (_returnFocus.Index >= 0 && _vm.FocusYields?.Invoke() != true && !(late && FocusIsElsewhere()))
		{
			_repeater.UpdateLayout();
			_grid.FocusAndHold(_returnFocus.Index, _returnFocus.State);
		}

		Services.NavigationService.PlacePutBack(_page, "place");
		_returnFocus = (-1, FocusState.Keyboard);
	}

	/// <summary>
	/// Nixie 1.4.1: the keyboard is on something outside the grid (the search box, the toolbar, the title bar): a place put
	/// back late (<see cref="LibraryViewModel.LateFocus"/>) only scrolls the grid. Nothing focused, the page itself or the
	/// grid is not elsewhere.
	/// </summary>
	private bool FocusIsElsewhere()
	{
		if (_page.XamlRoot is not { } root || Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is not DependencyObject focused
			|| ReferenceEquals(focused, _page))
		{
			return false;
		}

		for (var node = focused; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, _scroller))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>The grid to its top; a card that had the keyboard hands it to the first card (its own may have gone or moved).</summary>
	private void ToTop()
	{
		var hadFocus = _page.XamlRoot is { } root && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is DependencyObject focused && _grid.IndexOfElement(focused) >= 0;
		if (_scroller.VerticalOffset > 0)
		{
			_scroller.ScrollTo(0, 0, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
		}

		if (hadFocus)
		{
			FirstCardLater();
		}
	}

	private void FirstCardLater() =>
		Services.UiDispatch.Enqueue(_page.DispatcherQueue, "the library's first card after a new order", () => // 1.12.3: through the guard
		{
			if (App.IsClosing || _page.XamlRoot is null)
			{
				return;
			}

			if (_vm.IsSorting)
			{
				_firstCardAfterSort = true; // 1.12.5: once the new order is in the grid (its card 0 is not this one)
				return;
			}

			_repeater.UpdateLayout();
			_grid.FocusIndex(0, FocusState.Keyboard);
		}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);

	/// <summary>Nixie 1.12.5: the card in the grid the keyboard is on, and how it got there; null when it's elsewhere.</summary>
	private (BaseItemViewModel Item, FocusState State)? FocusedCard()
	{
		if (_page.XamlRoot is not { } root || Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is not DependencyObject focused
			|| _grid.IndexOfElement(focused) is not (>= 0 and var index) || index >= _vm.Items.Count)
		{
			return null;
		}

		var state = focused is UIElement { } element && element.FocusState is not FocusState.Unfocused ? element.FocusState : FocusState.Programmatic;
		return (_vm.Items[index], state);
	}

	/// <summary>
	/// Nixie 1.12.5: later pages folded into the grid at once (a big library loading in an order the server doesn't read in): the card the
	/// keyboard was on gets it back in its new place (each title went in one by one before, and the card kept it; at once, every card is
	/// drawn again).
	/// </summary>
	private void KeepCard((BaseItemViewModel Item, FocusState State) keep) =>
		Services.UiDispatch.Enqueue(_page.DispatcherQueue, "the library's card kept across a fold", () =>
		{
			// (no FocusIsElsewhere here: the card it was on was taken out with every other, and the keyboard may have fallen to the title bar
			// with it; the card is the one it was on just before)
			if (App.IsClosing || _page.XamlRoot is null || _vm.Items.IndexOf(keep.Item) is not (>= 0 and var index))
			{
				return;
			}

			_repeater.UpdateLayout();
			if (!ReferenceEquals(FocusedCard()?.Item, keep.Item))
			{
				_grid.FocusIndex(index, keep.State);
			}
		}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);

	// ---- Nixie 1.14.5: the cards drawn, in the log ------------------------------------------------------------------------

	private (int Made, int Moved, int Cleared) _cards, _cardsSaid;
	private bool _cardsAfterLayout;

	// LayoutUpdated is the whole window's (every layout pass anywhere calls it): heard for the one layout after a change of the titles only
	private void SayCardsAfterLayout()
	{
		if (!_cardsAfterLayout)
		{
			_cardsAfterLayout = true;
			_repeater.LayoutUpdated += SayCards;
		}
	}

	private void SayCards(object? sender, object e)
	{
		_repeater.LayoutUpdated -= SayCards;
		_cardsAfterLayout = false;
		var (was, now) = (_cardsSaid, _cards);
		_cardsSaid = now;
		Microsoft.Extensions.Logging.LoggerExtensions.LogDebug(App.GetService<Microsoft.Extensions.Logging.ILogger<LibraryGridHost>>(),
			"[perf] library cards since the lines before: made {Made}, moved {Moved}, let go {Cleared} ({Titles} titles)",
			now.Made - was.Made, now.Moved - was.Moved, now.Cleared - was.Cleared, _vm.Items.Count);
	}

	// ---- the letter in view and the readout ----------------------------------------------------------------------------

	private void QueueView()
	{
		if (_viewQueued)
		{
			return;
		}

		_viewQueued = true;
		// 1.12.3 (the close crash, 0xc000027b): through the guard, and nothing once Nixie is closing: a big library's page that came
		// as the window closed queued this pass, which read a card's ActualHeight in the teardown (E_UNEXPECTED) and ended the app
		var queued = Services.UiDispatch.Enqueue(_page.DispatcherQueue, "the library's letter in view", () =>
		{
			_viewQueued = false;
			if (!_vm.IsLoading && !App.IsClosing && _page.XamlRoot is not null)
			{
				_vm.ShowingFrom(ShownIndex());
			}
		}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
		_viewQueued = queued;
	}

	/// <summary>Where the user is: the card the keyboard is on while it is in view (a jump's M title, not the L titles before it on its row), else the first card in view.</summary>
	private int ShownIndex()
	{
		if (_page.XamlRoot is { } root && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is FrameworkElement focused
			&& _grid.IndexOfElement(focused) is >= 0 and var index)
		{
			try
			{
				var top = focused.TransformToVisual(_scroller).TransformPoint(default).Y;
				if (top + focused.ActualHeight > 0 && top < _scroller.ActualHeight)
				{
					return index;
				}
			}
			catch (ArgumentException)
			{
			}
		}

		return FirstVisibleIndex(_repeater, _scroller);
	}

	/// <summary>The first and the last card in view (more than half of each inside it), (-1, -1) when none is drawn.</summary>
	public static (int First, int Last) VisibleRange(ItemsRepeater repeater, FrameworkElement viewport)
	{
		int first = -1, last = -1;
		var height = viewport.ActualHeight;
		var count = VisualTreeHelper.GetChildrenCount(repeater);
		for (var i = 0; i < count; i++)
		{
			if (VisualTreeHelper.GetChild(repeater, i) is not FrameworkElement { ActualHeight: > 0 } element
				|| repeater.GetElementIndex(element) is not (>= 0 and var index))
			{
				continue;
			}

			try
			{
				var top = element.TransformToVisual(viewport).TransformPoint(default).Y;
				var middle = top + element.ActualHeight * 0.5;
				if (middle > 0 && middle < height)
				{
					first = first < 0 ? index : Math.Min(first, index);
					last = Math.Max(last, index);
				}
			}
			catch (ArgumentException)
			{
			}
		}

		return (first, last);
	}

	/// <summary>The index of the first card in view (more than half of it below the view's top), -1 when none is drawn.</summary>
	public static int FirstVisibleIndex(ItemsRepeater repeater, FrameworkElement viewport)
	{
		var best = -1;
		var height = viewport.ActualHeight;
		var count = VisualTreeHelper.GetChildrenCount(repeater);
		for (var i = 0; i < count; i++)
		{
			if (VisualTreeHelper.GetChild(repeater, i) is not FrameworkElement { ActualHeight: > 0 } element
				|| repeater.GetElementIndex(element) is not (>= 0 and var index))
			{
				continue;
			}

			try
			{
				var top = element.TransformToVisual(viewport).TransformPoint(default).Y;
				if (top + element.ActualHeight * 0.5 > 0 && top < height && (best < 0 || index < best))
				{
					best = index;
				}
			}
			catch (ArgumentException)
			{
			}
		}

		return best;
	}
}
