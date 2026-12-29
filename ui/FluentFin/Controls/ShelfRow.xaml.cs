using CommunityToolkit.WinUI;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using UiDispatch = FluentFin.Services.UiDispatch;
using UiTrail = FluentFin.Services.UiTrail;

namespace FluentFin.Controls;

/// <summary>
/// Seaglass scrolling: the one row control (see ShelfRow.xaml). The vertical wheel over it scrolls the page; the tilt wheel and
/// Shift+wheel scroll the row; the header arrows page it by a viewport minus a card, landing on a card edge; the keys move the
/// focus card by card (<see cref="RowPaging"/>), between rows and to a row's ends.
/// </summary>
public sealed partial class ShelfRow : UserControl
{
	/// <summary>The row title, also the heading, the list's name and what the arrows' and "See all"'s names are made of.</summary>
	[GeneratedDependencyProperty(DefaultValue = "")]
	public partial string Header { get; set; }

	[GeneratedDependencyProperty]
	public partial object? ItemsSource { get; set; }

	[GeneratedDependencyProperty]
	public partial DataTemplate? ItemTemplate { get; set; }

	/// <summary>Whether the header has a "See all" (raised as <see cref="SeeAll"/>).</summary>
	[GeneratedDependencyProperty(DefaultValue = false)]
	public partial bool HasSeeAll { get; set; }

	/// <summary>
	/// Nixie 1.13 (cine, the Cinematic hunt's Feel #5): Up or Down from another row centres this row in the page's view at once,
	/// before its card takes the keyboard (Cinematic's Home), as Down from the hero brings a row in (<see cref="FocusRowBelow"/>). A
	/// row draws its cards only once some of it is in the page's view (one card before: ItemsRepeater's), so a row brought in by the
	/// smallest scroll, or one already in view at the page's foot, left the next one wholly below the view: each Down drew a row
	/// anew as it slid in and faded its stills in after (Down settled in 511 ms against Classic's 291). Centred, the row after it
	/// shows its top, and is drawn before the keyboard comes.
	/// </summary>
	[GeneratedDependencyProperty(DefaultValue = false)]
	public partial bool KeysBringWhole { get; set; }

	public event EventHandler? SeeAll;

	/// <summary>Every row on screen, in no order: how Up and Down find the neighbouring row.</summary>
	private static readonly List<ShelfRow> s_rows = [];

	/// <summary>Seaglass 1.1.4: the row whose card was last focused or pressed (the card the user left a page from).</summary>
	internal static ShelfRow? LastUsed { get; private set; }

	/// <summary>The rows on screen now.</summary>
	internal static IEnumerable<ShelfRow> Shown => s_rows.Where(r => r.IsShown);

	/// <summary>
	/// 1.23.1: an Unloaded event takes <paramref name="row"/> out of the rows on screen, unless the row is loaded now: the event is
	/// then of an earlier leaving and the row has come back since (WinUI raises Loaded and Unloaded late, and not always in the
	/// order things happened). True when the row left.
	/// </summary>
	internal static bool Leaves<T>(List<T> shown, T row, bool loadedNow)
	{
		if (loadedNow)
		{
			return false;
		}

		shown.Remove(row);
		return true;
	}

	/// <summary>
	/// 1.23.1 (the review's M1): when a card of a row was last pressed by a pointer (Environment.TickCount64; 0: never). The press
	/// does not move the keyboard, so Back's card is known by this and not by where the keyboard is (ReturnFocus).
	/// </summary>
	internal static long CardPressedAt { get; private set; }

	/// <summary>A dev build's harness click on a card (HarnessPointer): what the row's own press handler does on a real press.</summary>
	internal static void HarnessPressed(DependencyObject hit)
	{
		for (var node = hit; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is ShelfRow row)
			{
				row.CardPressed(hit);
				return;
			}
		}
	}

	// Seaglass 1.1.4: a card clicked (which does not take the focus) is the row's remembered card too: Back comes back to it
	private void CardPressed(DependencyObject? source)
	{
		if (IndexOf(source) is >= 0 and var index)
		{
			_memory.Remember(index, ItemAt(index));
			LastUsed = this;
			CardPressedAt = Environment.TickCount64;
		}
	}

	/// <summary>The item of the row's remembered card (the last focused or pressed), or null.</summary>
	internal object? LastItem => ItemAt(_memory.Index);

	/// <summary>The item at <paramref name="index"/>, or null.</summary>
	private object? ItemAt(int index) => Repeater.ItemsSourceView is { } view && index >= 0 && index < view.Count ? view.GetAt(index) : null;

	/// <summary>Seaglass 1.1.4: focuses the card of the first item that <paramref name="match"/> finds (Back to Home); false when none.</summary>
	internal bool FocusItem(Func<object, bool> match, FocusState state) => FocusItem(match, state, intoView: false);

	/// <summary>
	/// Nixie 1.12 (the 1.12 bug hunt, m2): <see cref="FocusItem(Func{object, bool}, FocusState)"/> for a card that came back to a row the
	/// page may have scrolled away from (the gamepad went down to the notice at the page's bottom): the row is brought into the page's view
	/// first. Out of view the row has no cards drawn, and the one made for the keyboard was let go again before it could take it (the gate:
	/// Cinematic's Up next, its 13th card, the keyboard left nowhere).
	/// </summary>
	internal bool FocusItemInView(Func<object, bool> match, FocusState state) => FocusItem(match, state, intoView: true);

	private bool FocusItem(Func<object, bool> match, FocusState state, bool intoView)
	{
		if (Repeater.ItemsSourceView is not { } view)
		{
			return false;
		}

		for (var i = 0; i < view.Count; i++)
		{
			if (match(view.GetAt(i)))
			{
				if (intoView)
				{
					BringIntoPageView();
				}

				return FocusIndex(i, state);
			}
		}

		return false;
	}

	// 1.12 (m2): the row into the page's view at once (no animation), centred, when any of it is outside; Nixie 1.13 (cine, the
	// hunt's Feel #5): or whenever it is off centre (<paramref name="centre"/>, KeysBringWhole), so the row after it always peeks
	private void BringIntoPageView(bool centre = false)
	{
		if (!IsLoaded || PageScroller is not { Content: UIElement content } page)
		{
			return;
		}

		var top = TransformToVisual(page).TransformPoint(new Point(0, 0)).Y;
		if (!centre && top >= 0 && top + ActualHeight <= page.ViewportHeight)
		{
			return;
		}

		if (centre && Math.Abs(top - ((page.ViewportHeight - ActualHeight) / 2)) < 1)
		{
			return;
		}

		var within = TransformToVisual(content).TransformPoint(new Point(0, 0)).Y;
		page.ChangeView(null, Math.Clamp(within - ((page.ViewportHeight - ActualHeight) / 2), 0, page.ScrollableHeight), null, disableAnimation: true);
		page.UpdateLayout();
	}

	// the remembered card (the last focused or pressed), followed by what it is (Nixie 1.9.1, fix2: RowMemory)
	private readonly RowMemory _memory = new();
	private bool _directed;
	private ScrollViewer? _pageScroller;

	/// <summary>Nixie 1.7.4: the row's pointer behaviour (its end arrows on hover, the wheel, a drag), shared with every strip.</summary>
	private readonly EdgeScroller _edge;

	public ShelfRow()
	{
		InitializeComponent();

		Loaded += (_, _) =>
		{
			if (!s_rows.Contains(this))
			{
				s_rows.Add(this);
			}

			UpdateNames();
		};
		Unloaded += (_, _) =>
		{
			// 1.23.1: a page kept whole that comes back within a moment (Back pressed as a Play opened) has its rows loaded again
			// before the Unloaded of their leaving arrives. That late Unloaded took every row of Home out of the rows on screen:
			// Back's card did not get the keyboard (it went to the first See all), and Up and Down found no row
			if (!Leaves(s_rows, this, IsLoaded))
			{
				return;
			}

			StopTimers(); // Nixie 1.9.1 (fix2): what the row had under way for the keyboard ends with it
		};

		// Nixie 1.7.4: the arrows at the row's ends on hover, the wheel (the page's while it can move, else the row's) and a
		// mouse drag: the one behaviour of every row and strip (EdgeScroller)
		_edge = new EdgeScroller(RowRoot, Scroller, List, ScrollLeftBtn, ScrollRightBtn, () => Stride);
		Scroller.SizeChanged += (_, _) => List.MinWidth = Scroller.ViewportWidth;

		// on the row's content, below the scroll viewer: its own Home/End/arrow handling would take the keys first
		List.AddHandler(KeyDownEvent, new KeyEventHandler(Scroller_KeyDown), false);
		Scroller.GettingFocus += Scroller_GettingFocus;
		Scroller.GotFocus += Scroller_GotFocus;
		List.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => CardPressed(e.OriginalSource as DependencyObject)), true);

		Repeater.ElementPrepared += (_, e) =>
		{
			GiveItem(e.Element, e.Index);
			SetPosition(e.Element, e.Index);
		};
		Repeater.ElementIndexChanged += (_, e) => SetPosition(e.Element, e.NewIndex);
		// Nixie 1.12.2 (rows, 1.12's Minor): a card cleared with the keyboard on it (raised before the repeater moves the keyboard
		// to a neighbour, when it has one): the row's last card gone so hands the keyboard to the next row (Source_CollectionChanged)
		Repeater.ElementClearing += (_, e) =>
		{
			if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject focused && IsInside(focused, e.Element))
			{
				_clearedWithKeyboardAt = Environment.TickCount64;
			}
		};
		Repeater.Loaded += (_, _) => UpdateNames();
		RegisterPropertyChangedCallback(HeaderProperty, (_, _) => UpdateNames());
		RegisterPropertyChangedCallback(HasSeeAllProperty, (_, _) => UpdateNames());
		// Nixie 1.7.5 (BH-175-M1): the row hears its items only while it is loaded. Back keeps a page's view model (PageKeep) and
		// hands it to each new page: a row that never let go of a kept collection (a film's "More like this") kept every page
		// that ever showed it alive, one more film page (10 to 13 MB) for each Back or return from the player
		_watch = new LoadedSourceWatch(Source_CollectionChanged);
		Services.WhileLoaded.Hold(this, () => _watch.Loaded(IsLoaded ? ItemsSource : null), _watch.Unloaded);
		RegisterPropertyChangedCallback(ItemsSourceProperty, (_, _) => { _memory.Forget(); StopTimers(); _clearedWithKeyboardAt = 0; _watch.SourceChanged(ItemsSource, IsLoaded); DispatcherQueue.TryEnqueue(() => { UpdateNames(); _edge.UpdateArrows(); }); });
	}

	private readonly LoadedSourceWatch _watch;

	// Nixie 1.12.2 (rows): when the repeater last cleared a card holding the keyboard (Environment.TickCount64; 0: not since the
	// last change), for the change being handled: never one from long before
	private long _clearedWithKeyboardAt;

	// Nixie 1.12.2 (rows, B8): the row's cards changed since MendPlaces last looked
	private bool _placesUnchecked;

	/// <summary>
	/// Nixie 1.12.2 (rows, 1.12.0's B8): once after each change (or before a card is focused), the cards the row has drawn are
	/// checked against where its layout should have put them (RowPaging.PlacesHold). ItemsRepeater's StackLayout lost a card's
	/// place when it was put back while the row was far outside the page's view: Cinematic's Up next at 2576 wide, the gamepad's
	/// Undo pressed at the page's bottom, drew the hidden show's card in the next card's place and left its own slot empty, and
	/// the keyboard landed on the card beside the gap. When they don't hold, the row gets a new layout (the repeater lets go of
	/// every card and lays the row out again from its items), at the same scroll, and the keyboard goes back to the card it was
	/// on. True when it laid the row out again.
	/// </summary>
	private bool MendPlaces()
	{
		if (!_placesUnchecked || !IsLoaded || App.IsClosing || Count == 0)
		{
			return false;
		}

		_placesUnchecked = false;
		Repeater.UpdateLayout();
		var drawn = DrawnCards(out _);
		if (RowPaging.PlacesHold(drawn))
		{
			return false;
		}

		var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
		var keyboardOn = focused is not null && IsInside(focused, Repeater) ? IndexOf(focused) : -1;
		var state = focused is Control { FocusState: not FocusState.Unfocused } control ? control.FocusState : FocusState.Programmatic;
		var offset = Scroller.HorizontalOffset;
		FocusLog("had a card out of its place after a change ({Cards}): laid out again", string.Join(" ", drawn.OrderBy(c => c.Index).Select(c => $"{c.Index}@{c.Left:0}")));
		Repeater.Layout = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 0 };
		Repeater.UpdateLayout();
		_clearedWithKeyboardAt = 0; // the cards let go of here are no change of the row's items
		if (Math.Abs(Scroller.HorizontalOffset - offset) > 1)
		{
			Scroller.ChangeView(offset, null, null, disableAnimation: true);
			Scroller.UpdateLayout();
		}

		if (keyboardOn >= 0)
		{
			FocusIndex(keyboardOn, state);
		}

		return true;
	}

	/// <summary>
	/// Nixie 1.14 (integration): the shelf around this row when it draws its own header (title, See all) above it with the row's
	/// header hidden (Editorial's EditorialShelf). Up from the top row of a page leaves its whole box out, as it leaves out the
	/// row's own header: on Editorial's Home the lead row (1.13 D1) is the first row, and Up from its cards went to its See all.
	/// </summary>
	internal FrameworkElement? OwnHeaderAbove { get; set; }

	/// <summary>
	/// Seaglass 1.1.4: the card the user was on leaves the row (Remove from Continue Watching, from its menu): once the menu is
	/// closed (it gives the focus back to the card it came from, which is gone), the focus goes to the card that took its place
	/// (or the new last one), not out of the window. A row left empty leaves it to the page.
	/// </summary>
	private void Source_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
	{
		// Nixie 1.9.1 (fix2): once the repeater has the change, every card's place in the row again (StampPlaces)
		_ = UiDispatch.Enqueue(DispatcherQueue, "a row's places after its cards changed", StampPlaces);
		// Nixie 1.12.2 (rows, B8): and every card where the layout should have put it (MendPlaces; sooner when a card is focused)
		_placesUnchecked = true;
		_ = UiDispatch.Enqueue(DispatcherQueue, "a row's cards in their places after a change", () => MendPlaces());

		// where the keyboard is right after the change (the repeater handles it first: a card it took out with the keyboard has
		// handed it to a neighbour; 1.12.2: not when the row's items were replaced while it showed, which the row heard first, so
		// the card is still there with the keyboard): in the row, or outside the page (a popup: the menu of the row's remembered
		// card, a gone card)
		var root = XamlRoot;
		var focused = root is not null ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
		var place = PlaceOf(focused);
		var inRow = place == RowMemory.Place.InRow;
		var inMenu = place is RowMemory.Place.InMenu or RowMemory.Place.InDialog or RowMemory.Place.Gone && ReferenceEquals(LastUsed, this);
		var state = inRow && focused is Control { FocusState: FocusState.Keyboard } ? FocusState.Keyboard : FocusState.Programmatic;
		// Nixie 1.12.2 (rows, 1.12's Minor): the row's last card taken out with the keyboard on it: when the repeater had the change
		// first it had no card to give the keyboard to, so WinUI already put it on the page (the next row's See all); the row hands
		// it on all the same (HandOn). The items' own count: the repeater's (Count) is still the old one when the row hears the
		// change first (a row whose items were replaced while it showed: Home's watchlist row)
		var emptied = CurrentItems().Count == 0 && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove;
		var lastWithKeyboard = emptied && _clearedWithKeyboardAt > 0 && Environment.TickCount64 - _clearedWithKeyboardAt < 250;
		_clearedWithKeyboardAt = 0;
		if (lastWithKeyboard && focused is Control { FocusState: FocusState.Keyboard })
		{
			state = FocusState.Keyboard;
		}

		// 1.8 (BH-180-M1), 1.9.1 (fix2, the review's Major): the remembered card followed by what it is (RowMemory): a row taking
		// newer tiles in place (This week when the people come in) keeps the keyboard on its card, moved, shifted or renamed.
		// Each decision ends the earlier ones (RowMemory.IsCurrent): only the latest acts
		var decision = _memory.Changed(e, CurrentItems(), inRow || inMenu || lastWithKeyboard);
		if (_memory.Waiting)
		{
			_ = UiDispatch.Enqueue(DispatcherQueue, "a row's change is over", _memory.Settled);
		}

		if (emptied)
		{
			FocusLog("is empty (the keyboard {Place}; a card cleared with it {Cleared}): {Act}", place, lastWithKeyboard, decision.Act);
		}

		if (root is null)
		{
			return;
		}

		switch (decision.Act)
		{
			case RowMemory.Act.KeyboardBack when decision.Item is { } back:
				FocusLog("took out the card with the keyboard and put it back at {Index} (the keyboard {Place})", decision.Index, place);
				KeyboardBack(decision, back, state);
				break;
			case RowMemory.Act.Leaving:
				HandOn(decision, state);
				break;
			case RowMemory.Act.Replaced:
				// Nixie 1.8 (the re-review): a card replaced where it is (Home's Made by Nixie row taking a new lineup's
				// collection; 1.9.1: a tile renamed, the Franchises row): the keyboard on it goes to the card in its place
				RefocusReplaced(root, decision);
				break;
			case RowMemory.Act.Moved:
				Refocus(root, decision, decision.Index, "a moved card's focus");
				break;
		}
	}

	/// <summary>The row's items as a list (RowMemory's), as they are now.</summary>
	private System.Collections.IList CurrentItems()
	{
		if (ItemsSource is System.Collections.IList list)
		{
			return list;
		}

		var items = new List<object?>();
		if (Repeater.ItemsSourceView is { } view)
		{
			for (var i = 0; i < view.Count; i++)
			{
				items.Add(view.GetAt(i));
			}
		}

		return items;
	}

	/// <summary>
	/// Nixie 1.9.1 (fix2): where the keyboard is, for the row's timers (RowMemory.KeyboardBackTakes, HandOnTakes): on nothing,
	/// on this row's cards (or one it holds no longer shown), in a menu or flyout, in another popup (a ContentDialog: F1's
	/// Shortcuts sheet), elsewhere in the window, or on an element no longer in it.
	/// </summary>
	private RowMemory.Place PlaceOf(DependencyObject? at)
	{
		if (at is null)
		{
			return RowMemory.Place.Nowhere;
		}

		if (IsInside(at, Repeater))
		{
			return RowMemory.Place.InRow;
		}

		if (XamlRoot is not { } root)
		{
			return RowMemory.Place.Gone;
		}

		foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
		{
			if (IsInside(at, popup) || (popup.Child is { } child && IsInside(at, child)))
			{
				return popup.Child is MenuFlyoutPresenter or FlyoutPresenter ? RowMemory.Place.InMenu : RowMemory.Place.InDialog;
			}
		}

		return root.Content is { } content && IsInside(at, content) ? RowMemory.Place.OnPage : RowMemory.Place.Gone;
	}

	private bool MenuOpen(XamlRoot root) => VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.Child is MenuFlyoutPresenter or FlyoutPresenter);

	/// <summary>
	/// Seaglass 1.1.4: the card the user was on leaves the row (Remove from Continue Watching, from its menu): once the menu is
	/// closed (it gives the focus back to the card it came from, which is gone), the focus goes to the card that took its place
	/// (or the new last one), not out of the window. Nixie 1.9.1 (fix2): only while this
	/// decision is the row's latest (a card put straight back, renamed or moved again has a newer one), and never out of a
	/// dialog or from anything else the user is on (RowMemory.HandOnTakes). Nixie 1.12.2 (rows, 1.12's Minor): a row left
	/// empty (Home's watchlist row, its last title taken off) hands the keyboard to the row that takes its place on the page
	/// (the one below, else the one above), its remembered card or its first, not to that row's See all (RowMemory.EmptiedHandOnTakes).
	/// </summary>
	private void HandOn(RowMemory.Decision decision, FocusState state)
	{
		var tries = 0;
		// found now, while the emptied row still has its place on the page
		// (the items' own count: the repeater may not have the change yet)
		var empty = CurrentItems().Count == 0;
		var below = empty && XamlRoot?.Content is UIElement content ? NeighbourOf(down: true, content) : null;
		var neighbour = below ?? (empty && XamlRoot?.Content is UIElement page ? NeighbourOf(down: false, page) : null);
		Every60Ms("a gone card's keyboard handed on", () =>
		{
			if (!_memory.IsCurrent(decision) || !IsLoaded || XamlRoot is not { } xamlRoot)
			{
				return true;
			}

			var emptyNow = CurrentItems().Count == 0;
			if (emptyNow && neighbour is null)
			{
				FocusLog("is empty with no row beside it: the keyboard stays where the page put it");
				return true;
			}

			var place = PlaceOf(FocusManager.GetFocusedElement(xamlRoot) as DependencyObject);
			if (RowMemory.HandOnWaits(place, MenuOpen(xamlRoot)) && ++tries < 30)
			{
				return false; // the menu (or a dialog) is still closing
			}

			if (decision.Item is { } item && RowMemory.IndexOf(CurrentItems(), item) >= 0)
			{
				return true; // put straight back: not gone
			}

			if (emptyNow && neighbour is not null)
			{
				if (!RowMemory.EmptiedHandOnTakes(place) || !neighbour.IsShown)
				{
					FocusLog("is empty and leaves the keyboard where it is ({Place})", place);
					return true;
				}

				FocusLog("is empty: hands the keyboard on to the row {Way} (the keyboard {Place})", below is not null ? "below" : "above", place);
				neighbour.FocusRow(state);
				return true;
			}

			if (!RowMemory.HandOnTakes(place))
			{
				FocusLog("leaves the keyboard where it is ({Place})", place);
				return true;
			}

			Repeater.UpdateLayout();
			var to = RowPaging.FocusAfterRemoval(decision.Index, decision.Removed, Count);
			FocusLog("hands the keyboard on to the card at {Index}: its card is gone (the keyboard {Place})", to, place);
			FocusIndex(to, state);
			return true;
		});
	}

	/// <summary>
	/// Nixie 1.9.1 (fix2): <paramref name="tick"/> every 60 ms until it says it is done (true). The timer is held by the row
	/// while it runs (a timer only a local holds can be collected before it ticks: in one Editorial run in two the keyboard
	/// stayed on the neighbour the repeater gave it, the people step's allocations having collected KeyboardBack's timer), goes
	/// through UiDispatch.Tick (nothing once the app is closing, never a throw out of the tick), stops when a tick throws, and
	/// ends with the row (StopTimers: unloaded, or its items replaced).
	/// </summary>
	private void Every60Ms(string what, Func<bool> tick)
	{
		var timer = DispatcherQueue.CreateTimer();
		timer.Interval = TimeSpan.FromMilliseconds(60);
		_timers.Add(timer);
		timer.Tick += UiDispatch.Tick(what, () =>
		{
			var done = true; // (a tick that throws is done)
			try
			{
				done = tick();
			}
			finally
			{
				if (done)
				{
					StopTimer(timer);
				}
			}
		});
		timer.Start();
	}

	private void StopTimer(Microsoft.UI.Dispatching.DispatcherQueueTimer timer)
	{
		timer.Stop();
		_timers.Remove(timer);
	}

	/// <summary>Nixie 1.9.1 (fix2): the row's timers end (it left the window, or shows other items).</summary>
	private void StopTimers()
	{
		foreach (var timer in _timers)
		{
			timer.Stop();
		}

		_timers.Clear();
	}

	// the row's running timers (Every60Ms), held until they are done
	private readonly HashSet<Microsoft.UI.Dispatching.DispatcherQueueTimer> _timers = [];

	/// <summary>
	/// Nixie 1.9.1 (fix2, the review's Major and its Minor 3): the card with the keyboard taken out and put straight back (a
	/// tile moved: CollectionsRow.Take) has the keyboard back, at its place now, while this decision is the row's latest. It
	/// waits for a menu opened on the card before (the menu gives the focus back to the card it came from, which the repeater
	/// no longer shows) or a dialog (F1's Shortcuts sheet) to close, then takes the keyboard only from nowhere or this row
	/// (RowMemory.KeyboardBackTakes): the keyboard taken elsewhere in the meantime (another row, the top bar) stays there.
	/// </summary>
	private void KeyboardBack(RowMemory.Decision decision, object item, FocusState state)
	{
		var ticks = 0;
		Every60Ms("a moved card's keyboard back", () =>
		{
			if (!_memory.IsCurrent(decision) || !IsLoaded || XamlRoot is not { } xamlRoot || ++ticks > 3000)
			{
				return true; // (3000 ticks: a menu left open three minutes; the card is still here, so nothing is handed on)
			}

			var at = FocusManager.GetFocusedElement(xamlRoot) as DependencyObject;
			var place = PlaceOf(at);
			if (RowMemory.KeyboardBackWaits(place, MenuOpen(xamlRoot)))
			{
				if (ticks == 1)
				{
					FocusLog("waits for a menu or a dialog to close (the keyboard {Place})", place);
				}

				return false;
			}

			var index = RowMemory.IndexOf(CurrentItems(), item);
			if (index < 0 || !RowMemory.KeyboardBackTakes(place))
			{
				// gone after all (a later change hands the keyboard on), or the keyboard went elsewhere
				FocusLog("leaves the keyboard where it is ({Why}, the keyboard {Place})", index < 0 ? "the card is gone" : "it went elsewhere", place);
				return true;
			}

			Repeater.UpdateLayout();
			if (Repeater.TryGetElement(index) is { } card && ReferenceEquals(card, at))
			{
				return true; // on it already
			}

			FocusLog("gives the keyboard back to its card at {Index} (the keyboard {Place})", index, place);
			FocusIndex(index, state);
			return true;
		});
	}

	/// <summary>
	/// Nixie 1.9.1 (fix2): the row's keyboard after a change of its cards, in the app's log: "[focus] ShelfRow &lt;the row as
	/// UiTrail says it&gt; ...". Places and where the keyboard is (RowMemory.Place) only, never a card's or the row's words: a
	/// Made by Nixie row or tile is named after titles the user watched ("More like ..."), and the log goes into "Report a
	/// problem" issues.
	/// </summary>
	private void FocusLog(string what, params object?[] args) =>
		App.GetService<ILogger<ShelfRow>>().LogInformation($"[focus] ShelfRow {{Row}} {what}", [UiTrail.Describe(this), .. args]);

	// Nixie 1.8 (the re-review): the card the keyboard was on was replaced: once the repeater has made the new one, it takes the focus
	private void RefocusReplaced(XamlRoot root, RowMemory.Decision decision)
	{
		if (RowPaging.FocusAfterReplace(_memory.Index, decision.Index, Count) is >= 0 and var index)
		{
			Refocus(root, decision, index, "a replaced card's focus", byItem: true);
		}
	}

	// the keyboard in this row: once the repeater has the card at `index` again, that card takes it (while the decision is the
	// row's latest: Nixie 1.9.1, fix2)
	// 1.23.11 (the release review, H1) byItem: the place is looked up again when the queued focus runs (RowMemory.PlaceWhenRun)
	private void Refocus(XamlRoot root, RowMemory.Decision decision, int index, string what, bool byItem = false)
	{
		var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
		if (!IsInside(focused, Repeater) || index < 0)
		{
			return;
		}

		var state = focused is Control { FocusState: FocusState.Keyboard } ? FocusState.Keyboard : FocusState.Programmatic;
		_ = UiDispatch.Enqueue(DispatcherQueue, what, () =>
		{
			var to = byItem ? RowMemory.PlaceWhenRun(CurrentItems(), decision, index) : index;
			if (!App.IsClosing && _memory.IsCurrent(decision) && IsLoaded && XamlRoot is not null && to < Count)
			{
				Repeater.UpdateLayout();
				FocusIndex(to, state);
			}
		});
	}

	/// <summary>Nixie 1.7.4: the row's scroll viewer (Editorial's shelf gives its cards room for their focus ring in it).</summary>
	internal ScrollViewer RowScroller => Scroller;

	/// <summary>The cards in the row (what the repeater has).</summary>
	internal int Count => Repeater.ItemsSourceView?.Count ?? 0;

	internal bool IsShown => IsLoaded && ActualHeight > 0 && Count > 0 && Visibility == Visibility.Visible;

	/// <summary>
	/// Nixie 1.3.0: the card is its item's DataContext. ItemsRepeater left it unset for a template whose bindings are
	/// {Binding} (the layout themes' PosterTemplate and StillTemplate), whose cards then came out empty; x:Bind templates
	/// take their item the same way.
	/// </summary>
	private void GiveItem(UIElement element, int index)
	{
		if (element is FrameworkElement card && Repeater.ItemsSourceView is { } view && index >= 0 && index < view.Count
			&& NeedsItem(card.DataContext, view.GetAt(index)) is { } item)
		{
			card.DataContext = item;
		}
	}

	/// <summary>The item a card must take as its DataContext, or null when it already has it (no second binding pass).</summary>
	internal static object? NeedsItem(object? current, object? item) => item is null || ReferenceEquals(current, item) ? null : item;

	private void SetPosition(UIElement element, int index)
	{
		AutomationProperties.SetPositionInSet(element, index + 1);
		AutomationProperties.SetSizeOfSet(element, Count);
	}

	private void UpdateNames()
	{
		AutomationProperties.SetName(List, Header);
		ToolTipService.SetToolTip(ScrollLeftBtn, "Scroll left (or Shift+wheel, drag, Left key)");
		ToolTipService.SetToolTip(ScrollRightBtn, "Scroll right (or Shift+wheel, drag, Right key)");
		AutomationProperties.SetName(ScrollLeftBtn, RowPaging.ArrowName(Header, forward: false));
		AutomationProperties.SetName(ScrollRightBtn, RowPaging.ArrowName(Header, forward: true));
		AutomationProperties.SetName(SeeAllButton, RowPaging.SeeAllName(Header));
		// 1.4.0: See all is one link at the header's right (the Link role), when the row has one; the title is always the
		// heading, and its visibility is left alone here (a theme may draw its own title in its place: Drive-in's marquee)
		SeeAllButton.Visibility = HasSeeAll ? Visibility.Visible : Visibility.Collapsed;
		StampPlaces();
	}

	/// <summary>
	/// Every card the row has drawn: its place and the row's count ("3 of 9" for Narrator), from where it is now. Nixie 1.9.1
	/// (fix2): the repeater gives a card a new place (ElementIndexChanged) only when an Add or a Remove shifts it, and a new count
	/// never: the cards before a tile put in kept the row's old count ("1 of 7" in a row of 9) when This week took its newer
	/// tiles in place. (A Move it does not follow at all: CollectionsRow.Take sends none.)
	/// </summary>
	private void StampPlaces()
	{
		if (App.IsClosing)
		{
			return;
		}

		for (var i = 0; i < Count; i++)
		{
			if (Repeater.TryGetElement(i) is { } element)
			{
				SetPosition(element, i);
			}
		}
	}

	private void SeeAllButton_Click(object sender, RoutedEventArgs e) => SeeAll?.Invoke(this, EventArgs.Empty);

	/// <summary>
	/// The row's pitch: one card and the space after it (RowPaging.Pitch), from the cards it has drawn, wherever along the row.
	/// Nixie 1.12.2 (rows, the Cinematic hunt's F9): 1.12.1 took the first card's width alone (0 once the row had let the first
	/// card go), so steps and snaps fell short of card edges by the cards' margins and left a card cut at the row's left edge.
	/// </summary>
	private double Stride => RowPaging.Pitch(DrawnCards(out var margins), margins);

	// the cards the row has drawn: each one's index, left edge and width in the row (a parked one too; RowPaging leaves it out),
	// and the left and right margins of one of them
	private List<(int Index, double Left, double Width)> DrawnCards(out double margins)
	{
		margins = 0;
		var drawn = new List<(int Index, double Left, double Width)>();
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(Repeater); i++)
		{
			if (VisualTreeHelper.GetChild(Repeater, i) is FrameworkElement card && Repeater.GetElementIndex(card) is >= 0 and var index && card.Visibility == Visibility.Visible)
			{
				drawn.Add((index, card.ActualOffset.X, card.ActualWidth));
				margins = card.Margin.Left + card.Margin.Right;
			}
		}

		return drawn;
	}

	private void PageRow(bool forward) => _edge.Page(forward);

	private void RowScrollTo(double offset) => SmoothScroll.To(Scroller, horizontal: true, offset);

	/// <summary>The scroll viewer that scrolls the page the row is on: the nearest one above that scrolls vertically.</summary>
	private ScrollViewer? PageScroller
	{
		get
		{
			if (_pageScroller is { } known && known.XamlRoot is not null)
			{
				return known;
			}

			return _pageScroller = EdgeScroller.PageScroller(this);
		}
	}

	// ---- the keyboard: TV-style --------------------------------------------------------------------------------------

	private int IndexOf(DependencyObject? element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(VisualTreeHelper.GetParent(node), Repeater))
			{
				return Repeater.GetElementIndex((UIElement)node);
			}

			if (ReferenceEquals(node, Repeater))
			{
				return -1;
			}
		}

		return -1;
	}

	private static bool IsInside(DependencyObject? element, DependencyObject ancestor)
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

	/// <summary>Seaglass 1.1.4: the keyboard to the row (Home's N and C): its remembered card, else its first; false when it shows none.</summary>
	internal bool FocusRow(FocusState state = FocusState.Keyboard) => IsShown && FocusIndex(Math.Clamp(_memory.Index, 0, Count - 1), state);

	/// <summary>
	/// Nixie 1.13 (cine, the Cinematic hunt's F1): the row's cards in another template (Cinematic's large and small stills, as the
	/// window crosses 1,400 px), the keyboard kept on its card. A new template makes every card anew: the card that had the keyboard
	/// left the window with it, so at 1280 wide nothing had the keyboard, and back at full size it was on another card, off screen.
	/// </summary>
	internal void SwapTemplate(DataTemplate template)
	{
		if (ReferenceEquals(ItemTemplate, template))
		{
			return;
		}

		var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
		var at = focused is not null && IsInside(focused, Repeater) ? IndexOf(focused) : -1;
		var state = focused is Control { FocusState: not FocusState.Unfocused } control ? control.FocusState : FocusState.Programmatic;
		ItemTemplate = template;
		if (at < 0)
		{
			return;
		}

		FocusLog("got another template with the keyboard on card {Index}: the keyboard back on it", at);
		_ = UiDispatch.Enqueue(DispatcherQueue, "a row's keyboard back after a new template", () =>
		{
			if (!App.IsClosing && IsLoaded && XamlRoot is not null && at < Count)
			{
				Repeater.UpdateLayout();
				if (FocusIndex(at, state))
				{
					BringIntoPageView();
				}
			}
		});
	}

	/// <summary>Focuses card <paramref name="index"/> (made if the row has not drawn it yet); the focus scrolls it into view.</summary>
	internal bool FocusIndex(int index, FocusState state = FocusState.Keyboard)
	{
		if (index < 0 || index >= Count)
		{
			return false;
		}

		MendPlaces(); // Nixie 1.12.2 (rows, B8): never a card drawn out of its place
		var element = Repeater.GetOrCreateElement(index);
		Repeater.UpdateLayout();
		_directed = true;
		try
		{
			return element is Control control && control.Focus(state);
		}
		finally
		{
			_directed = false;
		}
	}

	private void Scroller_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		var current = IndexOf(e.OriginalSource as DependencyObject);
		if (current < 0)
		{
			return;
		}

		var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
		RowKey? key = e.Key switch
		{
			VirtualKey.Left or VirtualKey.GamepadDPadLeft => RowKey.Left,
			VirtualKey.Right or VirtualKey.GamepadDPadRight => RowKey.Right,
			VirtualKey.Home => RowKey.Home,
			VirtualKey.End => RowKey.End,
			_ => null,
		};
		if (key is { } rowKey && !ctrl)
		{
			if (RowPaging.KeyTarget(rowKey, current, Count) is { } target && target != current)
			{
				FocusIndex(target);
			}

			e.Handled = true; // never leaves the row: no wrap, and the page does not take Left/Right for something else
			return;
		}

		switch (e.Key)
		{
			case VirtualKey.Up or VirtualKey.GamepadDPadUp:
				e.Handled = MoveVertical(down: false, e.OriginalSource as FrameworkElement);
				break;
			case VirtualKey.Down or VirtualKey.GamepadDPadDown:
				e.Handled = MoveVertical(down: true, e.OriginalSource as FrameworkElement);
				break;
			case VirtualKey.PageDown or VirtualKey.PageUp when PageScroller is { } page:
				SmoothScroll.By(page, horizontal: false, (e.Key == VirtualKey.PageDown ? 1 : -1) * page.ViewportHeight * 0.85);
				e.Handled = true;
				break;
			case VirtualKey.GamepadLeftShoulder:
				PageRow(forward: false);
				e.Handled = true;
				break;
			case VirtualKey.GamepadRightShoulder:
				PageRow(forward: true);
				e.Handled = true;
				break;
		}
	}

	/// <summary>Up or Down: the card nearest in the same column of the neighbouring row; above the first row, whatever is above (the hero).</summary>
	private bool MoveVertical(bool down, FrameworkElement? from) =>
		from is null || MoveVertical(down, from, this, PageScroller, except: this);

	/// <summary>
	/// Up or Down from <paramref name="from"/>, in <paramref name="origin"/> (a row, or since 1.12.3 a failed row's line: the review of
	/// wip/1122-small, Minor 3, its Try again's keys go the rows' way, fallbacks too): the card nearest in the same column of the next row
	/// that way, or the next line's Try again; with none below, the newest notice's Undo; with none above, whatever is above (the hero),
	/// never <paramref name="origin"/>'s own header. <paramref name="except"/>: a row that is no stop (the row the keys are on).
	/// </summary>
	internal static bool MoveVertical(bool down, FrameworkElement from, FrameworkElement origin, ScrollViewer? page, ShelfRow? except)
	{
		if (from.XamlRoot?.Content is not UIElement root)
		{
			return true;
		}

		var centerX = from.TransformToVisual(root).TransformPoint(new Point(from.ActualWidth / 2, 0)).X;
		for (var attempt = 0; attempt < 4; attempt++)
		{
			// 1.12.3 (QOL pass 2, item 20): a Home row that failed alone is a stop on the way, its Try again (its cards are gone)
			switch (NextStop(down, TopOf(origin, root), root, page, except))
			{
				case ({ } row, _):
					if (row.KeysBringWhole)
					{
						row.BringIntoPageView(centre: true); // Nixie 1.13 (cine, the hunt's Feel #5): at once, the next row peeking
					}

					return row.FocusNearest(centerX, root);
				case (_, { } line):
					return line.FocusButton();
			}

			// the next row of the page may not be drawn yet (the page draws what is near the view): bring it near and look again
			if (!down || page is null || page.VerticalOffset >= page.ScrollableHeight - 1)
			{
				break;
			}

			page.ChangeView(null, Math.Min(page.ScrollableHeight, page.VerticalOffset + page.ViewportHeight * 0.5), null, disableAnimation: true);
			page.UpdateLayout();
		}

		// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2): no row below: onto the newest notice's Undo while one shows (Home's or the
		// window's), the gamepad's way to it; else the keyboard stays on the row
		if (down)
		{
			NoticeFocus.Enter(from);
			return true;
		}

		// no row above: up to the hero, never to the row's own header (See all and the arrows are above its cards; the keys
		// leave them alone)
		// Nixie 1.14 (integration): a row inside a shelf that draws its own header above it (Editorial's) leaves that header alone too
		return CardGrid.MoveFocusOut(from, FocusNavigationDirection.Up, exclude: (origin as ShelfRow)?.OwnHeaderAbove ?? origin);
	}

	/// <summary>
	/// Up or Down from <paramref name="from"/> (a top, window coordinates) on <paramref name="page"/>: the nearest row shown that way
	/// (<paramref name="except"/> aside), or, nearer, the Try again of a Home row that failed alone (1.12.3, QOL pass 2, item 20: the
	/// keys' and the gamepad's way to it; it was the neighbouring row's only, and the line between was passed over).
	/// </summary>
	internal static (ShelfRow? Row, RowRetryLine? Line) NextStop(bool down, double from, UIElement root, ScrollViewer? page, ShelfRow? except)
	{
		var rows = s_rows.Where(r => !ReferenceEquals(r, except) && r.IsShown && ReferenceEquals(r.PageScroller, page)).ToList();
		var lines = RowRetryLine.ShownOn(page).ToList();
		var tops = new List<double>(rows.Count + lines.Count);
		tops.AddRange(rows.Select(r => TopOf(r, root)));
		tops.AddRange(lines.Select(l => TopOf(l, root)));
		var pick = RowPaging.NextVertical(tops, from, down);
		return pick < 0 ? (null, null) : pick < rows.Count ? (rows[pick], null) : (null, lines[pick - rows.Count]);
	}

	/// <summary>
	/// The nearest row shown Up or Down from this one on its page, Try again lines aside: the row an emptied row hands the keyboard
	/// to (<see cref="HandOn"/>, 1.12.3 rows). Kept beside <see cref="NextStop"/> at the 1.12.3 merge (small turned the old
	/// NeighbourOf into NextStop, which also stops at a failed row's Try again).
	/// </summary>
	private ShelfRow? NeighbourOf(bool down, UIElement root)
	{
		var page = PageScroller;
		var rows = s_rows.Where(r => !ReferenceEquals(r, this) && r.IsShown && ReferenceEquals(r.PageScroller, page)).ToList();
		var pick = RowPaging.NextVertical(rows.Select(r => TopOf(r, root)).ToList(), TopOf(this, root), down);
		return pick < 0 ? null : rows[pick];
	}

	internal static double TopOf(UIElement element, UIElement root) => element.TransformToVisual(root).TransformPoint(new Point(0, 0)).Y;

	/// <summary>
	/// Nixie 1.12.2 (rows, the Cinematic hunt's F4): Down from what is above a page's rows (Home's hero, HeroKeys): the keyboard
	/// to the nearest card of the first row shown below <paramref name="from"/> on its page, the row brought into the page's view
	/// first; false when no row shows below it.
	/// </summary>
	internal static bool FocusRowBelow(FrameworkElement from)
	{
		if (from.XamlRoot?.Content is not UIElement root)
		{
			return false;
		}

		var page = EdgeScroller.PageScroller(from);
		var mine = TopOf(from, root);
		// Nixie 1.14.5 (BH-1123-m4): a failed row's Try again is a stop too, as between rows (NextStop): Down from the hero passed over it
		var rows = s_rows.Where(r => r.IsShown && ReferenceEquals(r.XamlRoot, from.XamlRoot) && ReferenceEquals(r.PageScroller, page)).ToList();
		var lines = RowRetryLine.ShownOn(page).Where(l => ReferenceEquals(l.XamlRoot, from.XamlRoot)).ToList();
		var (rowAt, lineAt) = RowPaging.FirstBelow([.. rows.Select(r => TopOf(r, root))], [.. lines.Select(l => TopOf(l, root))], mine);
		if (lineAt >= 0)
		{
			return lines[lineAt].FocusButton();
		}

		if (rowAt < 0)
		{
			return false;
		}

		var best = rows[rowAt];
		best.BringIntoPageView();
		var centerX = from.TransformToVisual(root).TransformPoint(new Point(from.ActualWidth / 2, 0)).X;
		return best.FocusNearest(centerX, root);
	}

	/// <summary>Focuses the card whose centre is nearest to <paramref name="centerX"/> (window coordinates) among the ones drawn.</summary>
	internal bool FocusNearest(double centerX, UIElement root)
	{
		var centers = new List<double>();
		var indexes = new List<int>();
		for (var i = 0; i < Count; i++)
		{
			if (Repeater.TryGetElement(i) is FrameworkElement element && element.ActualWidth > 0)
			{
				var left = element.TransformToVisual(root).TransformPoint(new Point(0, 0)).X;
				var middle = left + element.ActualWidth / 2;
				// only the cards that show (the row's edges clip the others)
				var viewLeft = Scroller.TransformToVisual(root).TransformPoint(new Point(0, 0)).X;
				if (middle >= viewLeft && middle <= viewLeft + Scroller.ViewportWidth)
				{
					centers.Add(middle);
					indexes.Add(i);
				}
			}
		}

		var pick = RowPaging.NearestByCenter(centers, centerX);
		return pick >= 0 ? FocusIndex(indexes[pick]) || true : FocusIndex(Math.Max(0, _memory.Index)) || true;
	}

	/// <summary>The row remembers the card that had the focus: coming back to the row (Tab, Shift+Tab) lands on it.</summary>
	private void Scroller_GettingFocus(UIElement sender, GettingFocusEventArgs e)
	{
		// only the keyboard's focus coming in from outside the row is redirected; one moving along it is the row's own keys,
		// and a programmatic one (UI Automation, Narrator) keeps the card it names (RowPaging.RedirectsToRemembered)
		var fromOutside = IndexOf(e.NewFocusedElement) >= 0 && IndexOf(e.OldFocusedElement) < 0;
		if (!RowPaging.RedirectsToRemembered(e.FocusState == FocusState.Keyboard, _directed, _memory.Index, Count, fromOutside))
		{
			return;
		}

		if (Repeater.TryGetElement(_memory.Index) is Control last && !ReferenceEquals(last, e.NewFocusedElement) && last.IsTabStop)
		{
			e.TrySetNewFocusedElement(last);
		}
	}

	/// <summary>A card that gets keyboard focus is scrolled into view along the row and down the page, clear of the edges (WCAG 2.4.11).</summary>
	private void Scroller_GotFocus(object sender, RoutedEventArgs e)
	{
		if (e.OriginalSource is not FrameworkElement focused || ReferenceEquals(focused, Scroller))
		{
			return;
		}

		var index = IndexOf(focused);
		if (index < 0)
		{
			return;
		}

		_memory.Remember(index, ItemAt(index));
		LastUsed = this;
		if (Repeater.TryGetElement(index) is not FrameworkElement card || card.ActualWidth <= 0)
		{
			return;
		}

		if (focused is Control { FocusState: FocusState.Pointer })
		{
			return; // a click: nothing moves under the pointer
		}

		var left = card.TransformToVisual(List).TransformPoint(new Point(0, 0)).X;
		// Nixie 1.7.4: from where the row is going, not where it is: a card focused while the row still glides back (Home,
		// then Right pressed quickly) showed at the start of the glide, which then left it cut off at the row's edge
		// to a card edge (Nixie 1.12.2, rows, F9: the one the way the row moves, with the cards' true pitch; RowPaging.ScrollToShow)
		if (RowPaging.ScrollToShow(SmoothScroll.Current(Scroller, horizontal: true), Scroller.ViewportWidth, Scroller.ExtentWidth, left, card.ActualWidth, Stride) is { } offset)
		{
			RowScrollTo(offset);
		}

		RevealOnPage();
	}

	private void RevealOnPage()
	{
		if (PageScroller is not { } page)
		{
			return;
		}

		var top = this.TransformToVisual(page).TransformPoint(new Point(0, 0)).Y;
		var delta = RowPaging.VerticalDeltaToReveal(top, top + ActualHeight, page.ViewportHeight, 24);
		if (Math.Abs(delta) >= 1)
		{
			SmoothScroll.To(page, horizontal: false, Math.Clamp(page.VerticalOffset + delta, 0, page.ScrollableHeight));
		}
	}

}

/// <summary>
/// Nixie 1.7.5 (BH-175-M1): a row's hold on its items' CollectionChanged, only while the row is loaded. The items can be a
/// kept view model's (Back keeps it and gives it to the next page): heard after the row left, they kept the row and its page
/// alive. <see cref="Loaded"/> listens to the items the row shows now, <see cref="Unloaded"/> lets go, and items given while
/// the row is not in the window are only heard from its next Loaded.
/// </summary>
internal sealed class LoadedSourceWatch(System.Collections.Specialized.NotifyCollectionChangedEventHandler handler)
{
	private System.Collections.Specialized.INotifyCollectionChanged? _source;

	/// <summary>Whether it holds a source now (tests).</summary>
	internal bool Listening => _source is not null;

	/// <summary>The row is in the window: it hears <paramref name="items"/> (null: nothing).</summary>
	public void Loaded(object? items)
	{
		Unloaded();
		_source = items as System.Collections.Specialized.INotifyCollectionChanged;
		if (_source is not null)
		{
			_source.CollectionChanged += handler;
		}
	}

	/// <summary>The row left the window: it lets go.</summary>
	public void Unloaded()
	{
		if (_source is not null)
		{
			_source.CollectionChanged -= handler;
			_source = null;
		}
	}

	/// <summary>The row's items changed: heard at once while it is loaded, else from its next Loaded.</summary>
	public void SourceChanged(object? items, bool loaded)
	{
		if (loaded)
		{
			Loaded(items);
		}
		else
		{
			Unloaded();
		}
	}
}

/// <summary>Seaglass scrolling: moves a scroll viewer by an animation unless motion is off, adding up wheel notches that arrive while it runs.</summary>
internal static class SmoothScroll
{
	internal sealed class Pending
	{
		public double Target;
		public bool Moving;
		public bool Hooked;

		/// <summary>
		/// Aims at <paramref name="offset"/> (clamped). False, and not moving, when that is where the view already is: a
		/// ChangeView that changes nothing raises no ViewChanged, so a Moving left true would feed the next By a stale target.
		/// </summary>
		public bool Begin(double offset, double max, double current)
		{
			Target = Math.Clamp(offset, 0, Math.Max(0, max));
			Moving = Math.Abs(Target - current) >= 0.5;
			return Moving;
		}

		/// <summary>
		/// The view is where it is, going nowhere (1.23.10): its page was left, or is shown again. A glide cut by leaving
		/// the page sends no last change, and its target must not outlive it.
		/// </summary>
		public void Rest() => Moving = false;
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, Pending> s_vertical = new();
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, Pending> s_horizontal = new();

	public static void By(ScrollViewer viewer, bool horizontal, double pixels) => To(viewer, horizontal, Current(viewer, horizontal) + pixels);

	/// <summary>Nixie 1.7.4: where the viewer is going: the animation's target while one runs, else where it is.</summary>
	public static double Current(ScrollViewer viewer, bool horizontal)
	{
		var state = StateOf(viewer, horizontal);
		return state.Moving ? state.Target : (horizontal ? viewer.HorizontalOffset : viewer.VerticalOffset);
	}

	public static void To(ScrollViewer viewer, bool horizontal, double offset)
	{
		var state = StateOf(viewer, horizontal);
		var max = horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight;
		var current = horizontal ? viewer.HorizontalOffset : viewer.VerticalOffset;
		if (!state.Begin(offset, max, current))
		{
			return;
		}

		if (horizontal)
		{
			viewer.ChangeView(state.Target, null, null, !SafeMotion.Allowed);
		}
		else
		{
			viewer.ChangeView(null, state.Target, null, !SafeMotion.Allowed);
		}
	}

	// ---- Nixie 1.9 (the scroll stream): the newer ScrollView (the Collections page) --------------------------------------------
	// The owner on the 1.9 test copy: "scrolling the collections page takes a longgg time". The page's wheel (its own handler and
	// EdgeScroller's, over a row) called ScrollView.ScrollBy, animated, for each notch: ScrollBy counts from where the view is, so
	// a notch while the last one still glided started again from there, and most of each notch was lost: a quick spin of 27
	// notches moved the page 314 px of the 2,592 it asked (the scroll gate, scroll190). Each notch now counts from where the
	// page is going, as SmoothScroll does for a ScrollViewer.

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollView, Pending> s_views = new();

	// the scroll the page asked last (ScrollView.ScrollTo's correlation id): its end, or anything that interrupts it, ends the glide
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollView, System.Runtime.CompilerServices.StrongBox<int>> s_viewScrolls = new();

	/// <summary>
	/// Nixie 1.9: how long a page's glide to where the wheel sends it lasts (ease out). A notch 40 ms after the last finds about
	/// half the way still to go, so through a quick spin the page trails its target by about a notch, and stops this long after
	/// the last.
	/// </summary>
	internal const double GlideMs = 200;

	/// <summary>Nixie 1.9: where the page is going: its glide's target while one runs, else where it is.</summary>
	public static double Current(ScrollView view) => NextFrom(StateOf(view), view.VerticalOffset);

	/// <summary>Nixie 1.9: where a notch counts from: the glide's target while the page is still going there, else where it is.</summary>
	internal static double NextFrom(Pending state, double offset) => state.Moving ? state.Target : offset;

	/// <summary>Nixie 1.9: the page moved by <paramref name="pixels"/> from where it is going (a wheel notch).</summary>
	public static void By(ScrollView view, double pixels) => To(view, Current(view) + pixels);

	/// <summary>Nixie 1.9: the page glides to <paramref name="offset"/> (clamped; at once when Windows asks for less motion).</summary>
	public static void To(ScrollView view, double offset)
	{
		var state = StateOf(view);
		var wasMoving = state.Moving;
		if (!state.Begin(offset, view.ScrollableHeight, view.VerticalOffset) && !wasMoving)
		{
			return;
		}

		// (a glide back to where the page is still stops the one going elsewhere)
		state.Moving = true;
		var animation = SafeMotion.Allowed ? ScrollingAnimationMode.Auto : ScrollingAnimationMode.Disabled;
		s_viewScrolls.GetOrCreateValue(view).Value = view.ScrollTo(view.HorizontalOffset, state.Target, new ScrollingScrollOptions(animation, ScrollingSnapPointsMode.Ignore));
	}

	private static Pending StateOf(ScrollView view)
	{
		var state = s_views.GetOrCreateValue(view);
		if (!state.Hooked)
		{
			state.Hooked = true;
			var asked = s_viewScrolls.GetOrCreateValue(view);
			// the glide asked last ended, or something else took over and interrupted it (a finger, the scroll bar, the keyboard's
			// bring into view): the next notch counts from where the page is
			view.ScrollCompleted += (_, e) =>
			{
				if (e.CorrelationId == asked.Value)
				{
					state.Moving = false;
				}
			};
			// the glide's own animation, short and quick off the mark: ScrollView's own lasts longer the further it goes (up to a
			// second) and starts slowly, so a page asked again at every notch of a quick spin trailed its target by over a second
			view.ScrollAnimationStarting += (_, e) =>
			{
				if (e.CorrelationId == asked.Value && e.Animation is Microsoft.UI.Composition.Vector3KeyFrameAnimation stock)
				{
					var glide = stock.Compositor.CreateVector3KeyFrameAnimation();
					glide.InsertKeyFrame(0f, new System.Numerics.Vector3(e.StartPosition, 0f));
					glide.InsertKeyFrame(1f, new System.Numerics.Vector3(e.EndPosition, 0f),
						stock.Compositor.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0.1f, 0.7f), new System.Numerics.Vector2(0.3f, 1f)));
					glide.Duration = TimeSpan.FromMilliseconds(GlideMs);
					e.Animation = glide;
				}
			};
			view.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => state.Moving = false), true);
			view.StateChanged += (sender, _) =>
			{
				if (sender.State == ScrollingInteractionState.Interaction)
				{
					state.Moving = false;
				}
			};
			// a page left mid-glide (a tile opened) and come back to by Back: the next notch counts from where Back put it, never
			// from the glide it left
			view.Loaded += (_, _) => state.Moving = false;
			view.Unloaded += (_, _) => state.Moving = false;
		}

		return state;
	}

	private static Pending StateOf(ScrollViewer viewer, bool horizontal)
	{
		var table = horizontal ? s_horizontal : s_vertical;
		var state = table.GetOrCreateValue(viewer);
		if (!state.Hooked)
		{
			state.Hooked = true;
			// A press (the wheel is not one) on the content or a scrollbar thumb takes over from the animation: the next By
			// starts from where the view is. Handled events too: the scrollbars handle theirs.
			viewer.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => state.Moving = false), true);
			viewer.ViewChanged += (_, e) =>
			{
				if (!e.IsIntermediate)
				{
					state.Moving = false;
				}
			};
			// 1.23.10 (the season review's R2-m1): a page left mid-glide never gets the glide's last change, so the target stayed
			// (as for a ScrollView, above). Come back to by Back, the row counted its next notch or arrow from that target: at
			// the row's end it read as moving nothing (EdgeScroller's UserScrolled), and the row read as still gliding.
			viewer.Loaded += (_, _) => state.Rest();
			viewer.Unloaded += (_, _) => state.Rest();
		}

		return state;
	}
}
