using FluentFin.Controls;
using FluentFin.Core;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace FluentFin.Views;

/// <summary>
/// 1.2.0 (1.1.3 UX audit, interaction item 5): an item page keeps its place. Leaving it saves how far down it was and
/// what had the focus (<see cref="PagePlaces"/>); coming back with Back or Forward scrolls there and focuses that again (a card
/// or an episode row by its item, a button by its place in the page) once the page's content has arrived. The movie, series,
/// season and episode pages each make one: their OnNavigatedTo calls <see cref="Arrived"/>, their OnNavigatingFrom
/// <see cref="Left"/> (OnNavigatedFrom is too late: the page is unloaded by then and the focus has gone to the title bar).
/// The series page also gives its shown season (<see cref="PagePlace.SelectedSeasonId"/>), which Back shows again.
/// </summary>
internal sealed class ItemPagePlace
{
	private readonly Page _page;
	private readonly ScrollViewer _scroller;
	private readonly Func<bool> _loaded;
	private readonly Func<Control?>? _primary;

	// the last element of the page that had the focus, and how it got it: when the page is left from a menu or a flyout the
	// focus is in its popup, not in the page (a row's "Episode details")
	private WeakReference<DependencyObject>? _lastFocus;
	private FocusState _lastFocusState;

	/// <param name="primary">Nixie 1.4.0 (the UX review's item 4): the page's one Primary (its Play), which takes the focus when
	/// the page is opened anew (not on Back or Forward, which give the focus back to where it was); null for a page whose
	/// arrival leaves the focus where it is.</param>
	public ItemPagePlace(Page page, ScrollViewer scroller, Func<bool> loaded, Func<Control?>? primary = null)
	{
		_page = page;
		_scroller = scroller;
		_loaded = loaded;
		_primary = primary;
		page.GotFocus += (_, e) =>
		{
			if (e.OriginalSource is UIElement element && IsInPage(element))
			{
				_lastFocus = new WeakReference<DependencyObject>(element);
				_lastFocusState = element.FocusState;
			}
		};
	}

	internal enum FocusStep
	{
		/// <summary>Put the focus back on what had it.</summary>
		Restore,

		/// <summary>The user is somewhere already: give up, leave the focus where it is.</summary>
		Leave,
	}

	/// <summary>
	/// 1.2.0: whether Back still gives the focus back, a moment after the page came: not once the user has put it in the page,
	/// and not once anything opened over it (a dialog such as F1's shortcut sheet, a menu, a flyout), which has the focus and
	/// would lose it (a harness run: Esc no longer reached the sheet).
	/// </summary>
	internal static FocusStep FocusRestore(bool focusInPage, int openPopups) =>
		focusInPage || openPopups > 0 ? FocusStep.Leave : FocusStep.Restore;

	/// <summary>
	/// 1.2.0 (items review, item 5): how the focus comes back: as keyboard focus (its ring, a card's buttons and lift) only
	/// when the keyboard put it there; focus a click gave comes back as the pointer's, which shows none of that, and Tab still
	/// goes on from it.
	/// </summary>
	internal static FocusState RestoreAs(bool fromKeyboard) => fromKeyboard ? FocusState.Keyboard : FocusState.Pointer;

	internal enum ArrivalStep
	{
		/// <summary>The page or its Primary is not ready yet: look again.</summary>
		Wait,

		/// <summary>Put the focus on the Primary.</summary>
		Focus,

		/// <summary>The user is somewhere in the page already, or something is open over it: leave the focus where it is.</summary>
		Leave,
	}

	/// <summary>
	/// Nixie 1.4.0 (the UX review's item 4): a Movie or Episode page opened anew puts the focus on its Primary once it is drawn,
	/// not on the top bar's Back, where the navigation leaves it; never once the user has put the focus in the page, or while
	/// a menu, flyout or dialog is open over it (it has the focus, and Esc must still reach it).
	/// </summary>
	internal static ArrivalStep ArrivalFocus(bool loaded, bool primaryReady, bool focusInPage, int openPopups) =>
		focusInPage || openPopups > 0 ? ArrivalStep.Leave
		: loaded && primaryReady ? ArrivalStep.Focus
		: ArrivalStep.Wait;

	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);

	/// <summary>A page that turns out shorter than it was gets its content this long to grow before it is scrolled to its end.</summary>
	private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(400);

	/// <summary>Nixie 1.7.5: how long the poster whose details were open is waited for (its row drawn) before the place goes on without them.</summary>
	private static readonly TimeSpan ReopenWait = TimeSpan.FromMilliseconds(1500);

	// Nixie 1.7.5: per page place (its key), the item whose details were open under its row when the page was left
	private static readonly Dictionary<string, Guid> DetailsLeftOpen = [];

	/// <summary>Nixie 1.7.5: the item of the Editorial details (under a row) the element is in, or null.</summary>
	private static Guid? DetailsOf(DependencyObject element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is Themes.Editorial.Controls.InlineDetailsRow details)
			{
				return details.Item?.Dto?.Id;
			}
		}

		return null;
	}

	/// <summary>Nixie 1.7.5: the row that opens a poster's details under it (an Editorial shelf).</summary>
	private static Themes.Editorial.Controls.IEditorialDetailsHost? HostOf(DependencyObject element)
	{
		for (var node = VisualTreeHelper.GetParent(element); node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is Themes.Editorial.Controls.IEditorialDetailsHost host)
			{
				return host;
			}
		}

		return null;
	}

	private string _key = "";
	private DispatcherTimer? _timer;

	/// <returns>The place the page is coming back to (Back or Forward), else null.</returns>
	public PagePlace? Arrived(NavigationEventArgs e)
	{
		_key = PagePlaces.Key(_page.GetType().Name, (e.Parameter as BaseItemDto)?.Id);
		_lastFocus = null;
		if (PagePlaces.ForReturn(_key, e.NavigationMode is NavigationMode.Back or NavigationMode.Forward) is { } place)
		{
			Restore(place);
			return place;
		}

		if (_primary is not null)
		{
			FocusPrimaryWhenDrawn();
		}

		return null;
	}

	/// <summary>
	/// How long after the Primary took the focus it is given back if it left the page by itself: the navigation's own focus
	/// handling, or the page drawing its actions again once its artwork came (Drive-in's board, a documentary's page: Play was
	/// unloaded and the focus went to the top bar's Back).
	/// </summary>
	private static readonly TimeSpan Settled = TimeSpan.FromSeconds(10);

	/// <summary>
	/// Nixie 1.4.0: whether the Primary takes the focus again a moment after it took it: the navigation's own focus handling
	/// moved it out of the page (to the top bar's Back, the first stop of the window, when the page before was unloaded after
	/// the new one drew; a page that loaded quickly lost its Play that way), nothing is open over the page, and the user has
	/// not pressed a key or clicked since.
	/// </summary>
	internal static bool FocusAgain(bool focusInPage, int openPopups, bool userActedSince, int times) =>
		!focusInPage && openPopups == 0 && !userActedSince && times < 3;

	/// <summary>
	/// How long an arrival waits for the page to load (a slow server) before it leaves the focus where it is; the user pressing
	/// a key or clicking meanwhile ends the wait at once.
	/// </summary>
	private static readonly TimeSpan ArrivalPatience = TimeSpan.FromSeconds(15);

	private static string Describe(DependencyObject? element) =>
		element is FrameworkElement { Name.Length: > 0 } named ? $"{element.GetType().Name} {named.Name}" : element?.GetType().Name ?? "nothing";

	private static void Log(string text) =>
		Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(App.GetService<Microsoft.Extensions.Logging.ILogger<ItemPagePlace>>(), "{Text}", text);

	/// <summary>Nixie 1.23.12: a load slower than <see cref="ArrivalPatience"/> that ends in a failure still gives Try again the keyboard, this much later.</summary>
	private static readonly TimeSpan FailurePatience = TimeSpan.FromSeconds(45);

	private Button? _retry;

	/// <summary>
	/// Nixie 1.23.12: the page's Try again while it says it couldn't be loaded (its LoadStateView), else null. Pressed, the page arrives
	/// anew: the button goes while the page loads, and Play, or Try again once more, takes the keyboard that was on it.
	/// </summary>
	private Button? ProblemRetry()
	{
		var retry = (_page.Content as Panel)?.Children.OfType<LoadStateView>().FirstOrDefault()?.MessageButton;
		if (retry is not null && _retry is null)
		{
			_retry = retry;
			retry.Click += (_, _) => FocusPrimaryWhenDrawn(Environment.TickCount64);
		}

		return retry;
	}

	/// <param name="retriedAt">When Try again was pressed (Environment.TickCount64), null as the page is opened.</param>
	private void FocusPrimaryWhenDrawn(long? retriedAt = null)
	{
		var deadline = DateTime.UtcNow + ArrivalPatience;
		DateTime? placedAt = null;
		long placedTick = 0;
		var again = 0;
		_timer?.Stop();
		var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
		_timer = timer;
		timer.Tick += (_, _) =>
		{
			// (1.23.12: a tick on its way as Try again started a new watch stopped the new one: the keyboard stayed on Back)
			if (App.IsClosing || !ReferenceEquals(_timer, timer))
			{
				return; // 1.7.3 fix round (the close crash's class): nothing in the window's teardown
			}

			if (_page.XamlRoot is not { } root)
			{
				if (DateTime.UtcNow >= deadline)
				{
					timer.Stop();
				}

				return;
			}

			var problem = ProblemRetry(); // Nixie 1.23.12: the page's one action while it couldn't be loaded
			var primary = problem ?? _primary?.Invoke();
			var ready = primary is { IsLoaded: true, IsEnabled: true, Visibility: Visibility.Visible } && primary.ActualWidth > 0;
			var current = FocusManager.GetFocusedElement(root) as DependencyObject;
			var inPage = current is not null && IsInPage(current) && !ReferenceEquals(current, _scroller);
			// Nixie 1.4.0: menus, flyouts and dialogs; not a tooltip (a poster's "Play ..." tooltip still up as a keyboard user's
			// Enter opened the film kept Play from taking the keyboard: seen in Editorial)
			var popups = Services.ArrivalFocus.OpenPopups(root);
			if (placedAt is { } at)
			{
				// placed: watch a while for the focus leaving the page by itself (Play, drawn again, is not ready for a moment);
				// the user's first key or click ends the watch
				if (DateTime.UtcNow - at > Settled || Services.ArrivalFocus.UserActedAt > placedTick)
				{
					timer.Stop();
				}
				// (Nixie 1.4.0, bug hunt M1: never out of a text box, however the keyboard got there)
				else if (ready && FocusAgain(inPage || Services.TextInput.IsTextInput(current), popups, Services.ArrivalFocus.UserActedAt > placedTick, again))
				{
					again++;
					Log($"[focus] {_page.GetType().Name}: {(problem is null ? "Play" : "Try again")} again (the focus had gone to {Describe(current)})");
					primary!.Focus(FocusState.Programmatic);
				}

				return;
			}

			// the user moved on (a key, a click, the wheel) while the page loaded, the keyboard is in a text box, or R or a theme
			// switch brought the page (their restore puts the keyboard back): leave the focus where it is (Services.ArrivalFocus,
			// every page's one arrival rule)
			var why = Services.ArrivalFocus.WhyNot(_page);
			if (retriedAt is { } pressed)
			{
				why = Services.ArrivalFocus.YieldReason(
					Services.ArrivalFocus.MovedSince(Services.ArrivalKind.Opened, pressed, Services.ArrivalFocus.UserActedAt, movedSinceRefresh: false),
					Services.TextInput.IsTextInput(current), popups, Services.ArrivalFocus.Shown(_page));
				inPage &= why is not null; // (the button pressed is on its way out: where that left the focus is nobody's choice)
			}

			var late = DateTime.UtcNow >= deadline;
			if (late && problem is null && !_loaded() && DateTime.UtcNow < deadline + FailurePatience && why is null)
			{
				return; // only a failure still takes the keyboard
			}

			if (late && problem is null)
			{
				Log($"[focus] {_page.GetType().Name}: arrival gave up (loaded {_loaded()}, Play ready {ready})");
				timer.Stop();
				return;
			}

			switch (ArrivalFocus(_loaded(), ready, inPage || why is not null, popups))
			{
				case ArrivalStep.Focus:
					// Programmatic: the ring shows when the keyboard brought the user here, not after a click
					Log($"[focus] {_page.GetType().Name}: {(problem is null ? "Play" : "Try again")} takes the keyboard on arrival (it was on {Describe(current)})");
					primary!.Focus(FocusState.Programmatic);
					placedAt = DateTime.UtcNow;
					placedTick = Environment.TickCount64;
					return;
				case ArrivalStep.Leave:
					Log($"[focus] {_page.GetType().Name}: arrival leaves the keyboard on {Describe(current)} (in the page {inPage}, menus {popups}, {why ?? "nothing else"})");
					timer.Stop();
					return;
			}

			if (DateTime.UtcNow >= deadline + FailurePatience)
			{
				timer.Stop(); // (Try again never came ready)
			}
		};
		timer.Start();
	}

	/// <param name="selectedSeasonId">The series page's shown season, to show it again on Back.</param>
	public void Left(Guid? selectedSeasonId = null)
	{
		_timer?.Stop();
		if (_key.Length == 0)
		{
			return;
		}

		Guid? item = null;
		IReadOnlyList<int>? path = null;
		string? name = null;
		var fromKeyboard = false;
		DependencyObject? focused = _page.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject now && IsInPage(now) ? now : null;
		var state = focused is UIElement element ? element.FocusState : FocusState.Unfocused;
		if (focused is null && _lastFocus?.TryGetTarget(out var last) == true && IsInPage(last))
		{
			focused = last;
			state = _lastFocusState;
		}

		if (focused is not null)
		{
			item = ItemOf(focused);
			path = item is null ? PathOf(focused) : null;
			name = item is null ? NameOf(focused) : null;
			fromKeyboard = state == FocusState.Keyboard;
		}

		PagePlaces.Save(_key, new PagePlace(_scroller.VerticalOffset, item, path, fromKeyboard, selectedSeasonId, name)
		{
			FocusedTop = item is { } shown ? TopOf(Find(_page, shown)) : TopOf(focused as Control),
		});
		// Nixie 1.7.5: left from an Editorial poster's details under its row (its Full details): Back opens them again
		lock (DetailsLeftOpen)
		{
			if (focused is not null && DetailsOf(focused) is { } open)
			{
				DetailsLeftOpen[_key] = open;
			}
			else
			{
				DetailsLeftOpen.Remove(_key);
			}
		}
	}

	/// <summary>1.25.1: how long what took the focus back is held at the height it was left at: its bring-into-view, and lines that come late above it, move it.</summary>
	private static readonly TimeSpan Hold = TimeSpan.FromSeconds(1);

	/// <summary>1.25.1: how far down the page's view it is; null when it isn't drawn.</summary>
	private double? TopOf(Control? control) =>
		control is { IsLoaded: true, ActualHeight: > 0 } && _scroller is { IsLoaded: true, ActualHeight: > 0 }
			? control.TransformToVisual(_scroller).TransformPoint(default).Y : null;

	private void Restore(PagePlace place)
	{
		Control? held = null; // 1.25.1: what took the focus back, held where it was
		DateTime heldUntil = default;
		long heldFrom = 0;
		var deadline = DateTime.UtcNow + Patience;
		DateTime? loadedAt = null;
		var scrolled = false;
		var focused = place.FocusedItemId is null && place.FocusedPath is null && place.FocusedName is null;
		// Nixie 1.7.5: details open under a row when the page was left are opened again before the scroll (the page is that much
		// taller: without them Back stopped 234 px short, at the page's end, on Editorial's film page)
		Guid? reopen;
		DependencyObject? made = null; // the poster the row made for them, with the keyboard the app put there (not the user's)
		lock (DetailsLeftOpen)
		{
			reopen = DetailsLeftOpen.TryGetValue(_key, out var open) ? open : null;
		}
		_timer?.Stop();
		_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
		_timer.Tick += (_, _) =>
		{
			if (App.IsClosing)
			{
				return; // 1.7.3 fix round (the close crash's class): nothing in the window's teardown
			}

			var now = DateTime.UtcNow;
			if (held is not null)
			{
				// (the user's first key, click or turn of the wheel ends it)
				if (now >= heldUntil || Services.ArrivalFocus.UserActedAt > heldFrom || TopOf(held) is not { } top)
				{
					_timer?.Stop();
				}
				else if (PagePlaces.OffsetToKeep(_scroller.VerticalOffset, top, place.FocusedTop!.Value, _scroller.ScrollableHeight) is { } back)
				{
					_scroller.ChangeView(null, back, null, disableAnimation: true);
				}

				return;
			}

			if (_loaded() && loadedAt is null)
			{
				loadedAt = now;
				Services.NavigationService.PlaceStep(_page, "its data in"); // 1.8.1 (rule 10): Back's place line on the item pages too
			}

			if (reopen is { } detailsOf && loadedAt is { } loadedSince)
			{
				if (Find(_page, detailsOf) is Themes.Editorial.Controls.EditorialPoster { Item: { } shown } poster && HostOf(poster) is { } host)
				{
					if (!host.IsOpen(shown))
					{
						host.ToggleDetails(shown, poster);
					}

					// (back-gate10, Editorial: the poster the row made had the keyboard, so the details opened with theirs on their
					// Play, which then counted as the user's: the place's own focus never came) where the keyboard is now is still ours
					if (made is not null && _page.XamlRoot is { } openRoot)
					{
						made = FocusManager.GetFocusedElement(openRoot) as DependencyObject ?? made;
					}

					reopen = null;
					return; // the next pass scrolls, with the details laid out
				}

				// (the gate's final grid, Editorial: the poster 9 of 12 was past its row's start, never made, and the details stayed
				// shut, 1.8 s and 243 px short): the row makes it as the keyboard would reach it, unless the user is somewhere already
				if (made is null && _page.XamlRoot is { } shelfRoot && !UserThere(shelfRoot) && Services.ArrivalFocus.WhyNot(_page) is null
					&& Services.ArrivalFocus.OpenPopups(shelfRoot) == 0)
				{
					foreach (var shelf in Themes.Editorial.Controls.EditorialShelf.Within(_page))
					{
						if (shelf.ShelfRow.FocusItem(x => x is Core.ViewModels.BaseItemViewModel { Dto.Id: { } itemId } && itemId == detailsOf, FocusState.Programmatic))
						{
							made = FocusManager.GetFocusedElement(shelfRoot) as DependencyObject;
							break;
						}
					}
				}

				if (now - loadedSince < ReopenWait)
				{
					return; // its row is not drawn yet
				}

				reopen = null; // its poster is not on the page any more: the place as it is
			}

			if (!scrolled)
			{
				var settled = loadedAt is { } at && now - at >= Settle;
				if (PagePlaces.OffsetToRestore(place.VerticalOffset, _scroller.ScrollableHeight, settled || now >= deadline) is { } offset)
				{
					_scroller.ChangeView(null, offset, null, disableAnimation: true);
					scrolled = true;
					Services.NavigationService.PlaceStep(_page, $"scroll asked ({(int)offset} px)"); // 1.8.1 (rule 10)
				}
			}
			else if (!focused && _page.XamlRoot is { } root)
			{
				// Nixie 1.4.0 (review of wip/140-fix2: Back to a slow film, then Ctrl+F and a letter: its card or Play took the
				// keyboard out of the box when the page came in, the hunt's M1 again): the app's one arrival rule too
				var userThere = UserThere(root);
				switch (FocusRestore(userThere || Services.ArrivalFocus.WhyNot(_page) is not null, Services.ArrivalFocus.OpenPopups(root)))
				{
					case FocusStep.Leave:
						focused = true;
						Services.NavigationService.PlacePutBack(_page, "place (the keyboard left where it was)"); // 1.8.1 (rule 10)
						break;
					case FocusStep.Restore when Target(place) is Control control && control.Focus(RestoreAs(place.FocusFromKeyboard)):
						focused = true;
						if (place.FocusedTop is not null)
						{
							(held, heldUntil, heldFrom) = (control, now + Hold, Environment.TickCount64);
						}

						Services.NavigationService.PlacePutBack(_page, "place"); // 1.8.1 (rule 10): Back's time to its card or row
						break;
				}
			}

			if (held is null && ((scrolled && focused) || now >= deadline))
			{
				_timer?.Stop();
			}
		};
		_timer.Start();

		// the user has put the keyboard in the page (the app's own focus on a poster it made does not count)
		bool UserThere(XamlRoot root) =>
			FocusManager.GetFocusedElement(root) is DependencyObject current && IsInPage(current) && !ReferenceEquals(current, _scroller)
			&& !ReferenceEquals(current, made);
	}

	private DependencyObject? Target(PagePlace place) =>
		place.FocusedItemId is { } id ? Find(_page, id)
		: place.FocusedName is { } name && _page.FindName(name) is Control { IsLoaded: true } named ? named
		: place.FocusedPath is { } path ? ElementAt(path) : null;

	/// <summary>
	/// Nixie 1.4.0: the element's x:Name when the page finds it by that name (the page's own named controls, such as its Play,
	/// "PlayButton"); null for a template's parts or a name the page does not know.
	/// </summary>
	private string? NameOf(DependencyObject element) =>
		element is FrameworkElement { Name.Length: > 0 } named && ReferenceEquals(_page.FindName(named.Name), named) ? named.Name : null;

	private bool IsInPage(DependencyObject element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (ReferenceEquals(node, _page))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// The item of the card or episode row the element is in (or is). Nixie 1.7.4: a layout theme's too (Editorial's stills and
	/// posters, Cinematic's stills, Drive-in's showtimes): Back to an Editorial season gave the keyboard to Up next, not the
	/// episode it was left from.
	/// </summary>
	private static Guid? ItemOf(DependencyObject element)
	{
		for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
		{
			// (an Editorial poster's details open under its row: Full details left from them, Back gives the poster the keyboard)
			if ((ItemShown(node) ?? (node is Themes.Editorial.Controls.InlineDetailsRow details ? details.Item?.Dto?.Id : null)) is { } item)
			{
				return item;
			}
		}

		return null;
	}

	/// <summary>Nixie 1.7.4: the item a card or row of any theme shows, or null for anything else.</summary>
	private static Guid? ItemShown(DependencyObject node) => node switch
	{
		BaseItemDtoCard card => card.Model?.Dto.Id,
		EpisodeRow row => row.Dto?.Id,
		Themes.Editorial.Controls.EditorialStill still => still.Episode?.Id,
		Themes.Editorial.Controls.EditorialPoster poster => poster.Item?.Dto?.Id,
		Themes.Cinematic.Controls.CinematicStill still => still.Dto?.Id,
		Themes.DriveIn.Controls.Showtime showtime => showtime.Dto?.Id,
		_ => null,
	};

	/// <summary>The first card or episode row of the page showing that item.</summary>
	private static Control? Find(DependencyObject root, Guid id)
	{
		var count = VisualTreeHelper.GetChildrenCount(root);
		for (var i = 0; i < count; i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is Control control && ItemShown(control) == id)
			{
				return control;
			}

			if (Find(child, id) is { } found)
			{
				return found;
			}
		}

		return null;
	}

	/// <summary>Where the element is in the page: the child index at each level from the page down.</summary>
	private List<int>? PathOf(DependencyObject element)
	{
		var path = new List<int>();
		for (var node = element; !ReferenceEquals(node, _page);)
		{
			var parent = VisualTreeHelper.GetParent(node);
			if (parent is null)
			{
				return null;
			}

			var index = -1;
			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
			{
				if (ReferenceEquals(VisualTreeHelper.GetChild(parent, i), node))
				{
					index = i;
					break;
				}
			}

			path.Add(index);
			node = parent;
		}

		path.Reverse();
		return path;
	}

	private DependencyObject? ElementAt(IReadOnlyList<int> path)
	{
		DependencyObject node = _page;
		foreach (var index in path)
		{
			if (index < 0 || index >= VisualTreeHelper.GetChildrenCount(node))
			{
				return null;
			}

			node = VisualTreeHelper.GetChild(node, index);
		}

		return node;
	}
}
