using FluentFin.Controls;
using FluentFin.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Views;

/// <summary>Seaglass scrolling: the grid behind a row's "See all" (<see cref="ItemGridViewModel"/>), with the Library's grid model.</summary>
public sealed partial class ItemGridPage : Page
{
	public ItemGridViewModel ViewModel { get; } = App.GetService<ItemGridViewModel>();

	private readonly CardGrid _grid;

	// Seaglass 1.1.4 (interaction audit, item 5): Back puts the grid as far down as it was and the focus on the card that was left
	private bool _comingBack;
	private int _returnScroll = -1;
	private int _returnIndex = -1;

	public ItemGridPage()
	{
		InitializeComponent();

		_grid = new CardGrid(GridScroller, GridList, GridRepeater);
		_grid.ForwardWheel(GridRoot);
		Loaded += (_, _) => RestorePlace();
		Loaded += (_, _) => FocusOnArrival();
		GridScroller.ScrollCompleted += (_, e) =>
		{
			if (e.CorrelationId != _returnScroll)
			{
				return;
			}

			_returnScroll = -1;
			FocusReturnCard();
		};
	}

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		_comingBack = e.NavigationMode is NavigationMode.Back or NavigationMode.Forward;
		_arrivalFocus = !_comingBack;
		base.OnNavigatedTo(e);
	}

	// ---- Nixie 1.23.6 (the overlap hunt's ALL-1): See all opened with the keyboard on the top bar's Back (Enter went back to the
	// row). It opens on its first card, as a library and a person's page do, by the app's one arrival rule (ArrivalFocus: never
	// after the user moved, nor after R or a theme switch). Back to the grid is RestorePlace's: the card that was left.

	private bool _arrivalFocus;
	private bool _waitingForCards;

	private void FocusOnArrival()
	{
		if (!_arrivalFocus)
		{
			return;
		}

		if (ViewModel.Items.Count == 0)
		{
			// a grid that opens empty and reads its cards (the watch history): once the first ones are there
			if (!_waitingForCards)
			{
				_waitingForCards = true;
				ViewModel.Items.CollectionChanged += OnCardsCame;
			}

			return;
		}

		_arrivalFocus = false;
		Services.UiDispatch.Enqueue(DispatcherQueue, "the See all grid's arrival focus", () =>
		{
			if (!IsLoaded || ViewModel.Items.Count == 0)
			{
				return;
			}

			Services.ArrivalFocus.TryTake(this, "the first card", () =>
			{
				// the grid lays its cards out first and the card is taken from those (PersonItemsPage, BH-140-M3)
				UpdateLayout();
				return _grid.FocusIndex(0, FocusState.Keyboard);
			});
		}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
	}

	private void OnCardsCame(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
	{
		if (ViewModel.Items.Count > 0)
		{
			StopWaitingForCards();
			if (IsLoaded)
			{
				FocusOnArrival();
			}
		}
	}

	private void StopWaitingForCards()
	{
		if (_waitingForCards)
		{
			_waitingForCards = false;
			ViewModel.Items.CollectionChanged -= OnCardsCame;
		}
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		StopWaitingForCards();
		_arrivalFocus = false;
		ViewModel.LeftAt(_grid.LastItem as BaseItemViewModel, GridScroller.VerticalOffset);
		base.OnNavigatedFrom(e);
	}

	protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
	{
		// Nixie 1.13 (F5): R makes this grid anew with its request (a new navigation to this page): its rest is read again. Told here, before
		// the frame's Navigated (where the new view model reads it): this page's OnNavigatedFrom comes after that (the 1.13 gate's R row)
		ViewModel.Leaving(e.NavigationMode == NavigationMode.New && e.SourcePageType == typeof(ItemGridPage), e.Parameter);
		base.OnNavigatingFrom(e);
	}

	private void RestorePlace()
	{
		if (!_comingBack)
		{
			return;
		}

		_comingBack = false;
		DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
		{
			if (XamlRoot is null || ViewModel.ReturnPlace() is not { } place)
			{
				return;
			}

			GridRepeater.UpdateLayout();
			GridScroller.UpdateLayout();
			_returnIndex = place.Index;
			var offset = Math.Min(place.Offset, GridScroller.ScrollableHeight);
			if (Math.Abs(offset - GridScroller.VerticalOffset) >= 1)
			{
				_returnScroll = GridScroller.ScrollTo(0, offset, new ScrollingScrollOptions(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore));
				return;
			}

			FocusReturnCard();
		});
	}

	private void FocusReturnCard()
	{
		if (_returnIndex >= 0)
		{
			GridRepeater.UpdateLayout();
			_grid.FocusAndHold(_returnIndex, FocusState.Programmatic);
		}

		_returnIndex = -1;
	}
}
