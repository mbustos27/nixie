using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Core.Shortcuts;
using FluentFin.Core.ViewModels;
using FluentFin.Dialogs.Views;
using FluentFin.ViewModels;
using FluentFin.Views;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FluentFin.Services;

/// <summary>
/// Seaglass: the window's own key and mouse handling (docs/SHORTCUTS.md): the global keys and Mouse 4 / Mouse 5 (back and
/// forward), at the window level so they work on every page and in the player. The decisions are pure and in
/// <see cref="AppShortcuts"/> / <see cref="AppMouse"/>; this only reads the key state, applies the text-input and open-popup
/// rules, and carries the action out. Pointer presses are only observed (never handled), so cards and controls still get them.
/// </summary>
public static class WindowShortcuts
{
	private static bool _helpOpen;

	public static void Attach(UIElement root)
	{
		root.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown), false);
		// Nixie 1.12.2 (F2): a gamepad's B, last of all (only when nothing on its way took it)
		root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDown), false);
		// Nixie 1.4.0 (review): the key that closed the theatre comes up (its held repeats no longer reopen it)
		root.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler((_, e) => Controls.TrailerTheater.Repeats.KeyUp((int)e.Key)), true);
		// Nixie 1.12.2 (the Cinematic bug hunt's F6): a held-back press's key-up is held back with it (a button presses on Space's up)
		root.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler(OnPreviewKeyUp), false);
		root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
		// Nixie 1.4.0 (bug hunt M3): the wheel is the user moving too (a refresh's place restore stops); and (bug hunt m6) a
		// page's arrival focus leaves the keyboard alone (a user reading down a slow film page with the wheel kept their place)
		root.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) =>
		{
			PageRefresh.UserActed("the wheel");
			ArrivalFocus.UserActed();
		}), true);
	}

	// -- keys ------------------------------------------------------------------------------------------------------------

	private static void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
	{
		// 1.6.1: any key after the "/" that opened the search box: a "/" typed from now on is the user's (SlashSwallow)
		if (!AppShortcuts.IsModifierKey((int)e.Key))
		{
			TitleBarControl.KeyPressed();
			ReturnFocus.KeyPressed(); // 1.23.2: a key after a card's press: Home is left from where the keyboard is
		}

		if (e.Handled || sender is not UIElement root)
		{
			return;
		}

		// Nixie 1.12.2 (the Cinematic bug hunt's F6): the second press of a double press, while the page the first one opened arrives,
		// is held back before anything sees it (it pressed the title bar's Back, a top-bar tab or the new page's Play)
		if (HoldsBackEcho(e))
		{
			e.Handled = true;
			return;
		}

		var state = InputKeyboardSource.GetKeyStateForCurrentThread;
		bool Down(VirtualKey k) => state(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
		var shortcut = AppShortcuts.For((int)e.Key, Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu),
			TextInput.IsTextInput(e.OriginalSource), ownsLetters: TextInput.OwnsLetters(e.OriginalSource)
				// Nixie 1.4.0: R in a grid while a title is being typed is its letter; on the A to Z a letter presses that letter
				|| Controls.GridTypeAhead.Continues(e.OriginalSource) || Controls.LetterBar.OwnsLetters(e.OriginalSource));

		// Nixie 1.4.0 (bug hunt M3): any other key the user presses ends a refresh's place restore (a refresh key joins the
		// refresh under way, a modifier alone is the start of a chord)
		if (shortcut != AppShortcut.Refresh && !AppShortcuts.IsModifierKey((int)e.Key))
		{
			PageRefresh.UserActed("a key");
			ArrivalFocus.UserActed(); // 1.4.0 (bug hunt M1): a page's arrival focus yields too
		}

		// Nixie 1.4.0 (review): a held Enter that closed the theatre on its Close: its repeats land on Trailer and reopened it
		if (Controls.TrailerTheater.Repeats.Swallow((int)e.Key, e.KeyStatus.WasKeyDown))
		{
			e.Handled = true;
			return;
		}

		// Nixie 1.4.0 (bug hunt M1): the theatre is modal. Its keys are decided here, before any page handler or key
		// accelerator (a key handled here runs no accelerator: the search box's Ctrl+F, Home's N and C): Esc and Back close
		// it from wherever the keyboard is, its own controls get Tab, Enter, Space and the arrows, and the rest is held back.
		if (Controls.TrailerTheater.Current is { IsOpen: true } theater)
		{
			switch (Trailers.KeyOverTheater((int)e.Key, Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu), e.KeyStatus.WasKeyDown))
			{
				case TheaterKey.Close:
					e.Handled = true;
					theater.Close();
					return;
				case TheaterKey.HoldBack:
					e.Handled = true;
					theater.HeldBack(e.KeyStatus.WasKeyDown);
					return;
			}

			return;
		}

		// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2 and m9): Ctrl+Z and the gamepad's X (1.12.2; it was Y, search now) are the newest notice's Undo (Home's or the
		// window's), here before any page's handler, so the two never race (Home's own Ctrl+Z undid the older hide); a held key's
		// repeats undo nothing more
		if (UndoNotices.IsUndoKey((int)e.Key, Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu), TextInput.IsTextInput(e.OriginalSource))
			&& UndoNotices.Shared.Newest is not null // the context and the popups are read only for an Undo key with a notice to undo
			&& TakesUndo(isUndoKey: true, aNoticeHasUndo: true, CurrentContext(), OpenPopups(root.XamlRoot).Open))
		{
			e.Handled = true;
			if (!e.KeyStatus.WasKeyDown)
			{
				UndoNotices.Shared.UndoNewest();
			}

			return;
		}

		// Nixie 1.12.2 (F2): a gamepad's B (WinUI's Esc with B as its original key, AppShortcuts.KeyOf) is not taken here, ahead of the
		// page: OnKeyDown takes it after everything on its way had it. The search box is the exception: its text box takes an Esc for
		// itself (marks it handled, the keyboard staying in the box), so the window never heard it there (the gate's clicks-pad). Nothing
		// else is on its way in the box, so it is decided here
		if (AppShortcuts.IsGamepadBack(AppShortcuts.KeyOf((int)e.Key, (int)e.OriginalKey), Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu)))
		{
			if (TitleBarControl.IsInSearch(e.OriginalSource as DependencyObject))
			{
				TakeGamepadB(root, e);
			}

			return;
		}

		// Nixie 1.4.0 (bug hunt M4): a held key's repeats are handled and do nothing (Run); they never reach the page either
		if (shortcut is { } found && Run(root, found, e.KeyStatus.WasKeyDown, (int)e.Key))
		{
			e.Handled = true;
		}
	}

	// Nixie 1.12.2 (the Cinematic bug hunt's F6): when the last press (Enter, Space or A) went down, whether it was held back, when the
	// last press that went through went down (the opener of a page that came after it), and the key whose key-up is held back with its
	// press
	private static long _pressDownAt;
	private static bool _pressHeldBack;
	private static long _passedPressAt;
	private static int _heldBackUp;

	/// <summary>
	/// Nixie 1.12.2 (the Cinematic bug hunt's F6): whether a press is the echo of the one that opened the page now arriving
	/// (<see cref="PressEcho"/>: within <see cref="ArrivalFocus.GraceMs"/> of the arrival of a page a press opened, or a held press's repeat
	/// after it opened one). Not in a text box (its keys are its own).
	/// </summary>
	private static bool HoldsBackEcho(KeyRoutedEventArgs e)
	{
		var key = (int)e.Key;
		var original = (int)e.OriginalKey;
		if (!PressEcho.IsPress(key, original))
		{
			return false;
		}

		// when the key went down: a second press waits in the queue while the page the first one opened is built
		var now = Environment.TickCount64;
		var at = PressEcho.PressedAt(now, unchecked((uint)GetMessageTime()));
		var repeat = e.KeyStatus.WasKeyDown;
		var held = PressEcho.HoldsBack(key, original, repeat, TextInput.IsTextInput(e.OriginalSource), at, ArrivalFocus.ArrivedAt, ArrivalFocus.GraceMs, _pressDownAt, _pressHeldBack, _passedPressAt);
		if (!repeat)
		{
			_pressDownAt = at;
			_pressHeldBack = held;
			if (held)
			{
				App.GetService<ILogger<MainWindow>>().LogInformation("[focus] a press {Ms} ms after the page came ({Queued} ms in the queue) is the echo of the one that opened it: held back (on {On})",
					at - ArrivalFocus.ArrivedAt, now - at, e.OriginalSource is FrameworkElement { Name.Length: > 0 } named ? named.Name : e.OriginalSource?.GetType().Name);
			}
			else
			{
				_passedPressAt = at;
			}
		}

		// a new press that goes through lets its own key-up through too (a held-back key-up lost to another window eats no later one)
		if (held || !repeat)
		{
			_heldBackUp = held ? key : 0;
		}

		return held;
	}

	// the time the key message being handled was put in the queue (GetTickCount's lower 32 bits)
	[System.Runtime.InteropServices.DllImport("user32.dll")]
	private static extern int GetMessageTime();

	private static void OnPreviewKeyUp(object sender, KeyRoutedEventArgs e)
	{
		if (_heldBackUp != 0 && (int)e.Key == _heldBackUp)
		{
			_heldBackUp = 0;
			e.Handled = true;
		}
	}

	/// <summary>
	/// Nixie 1.12.2 (F2, Microsoft's Back button for gamepads and remotes): a gamepad's B, once nothing on its way used it. WinUI hands B
	/// to the page as Esc, B only its original key (<see cref="AppShortcuts.KeyOf"/>), so an open menu, flyout or dialog closes on it
	/// (a key in a menu never reaches the window at all), and so do Editorial's open details, a notice (its way back) and the trailer
	/// theatre: they take it first, as their Esc, so B closes the innermost thing. What is left is decided by
	/// <see cref="AppShortcuts.GamepadBack"/>: the search box's list of suggestions closes, the keyboard leaves the search box back where it
	/// came from, or Back. Never in the player (its keys are its own; B was never its Back), and a held B's repeats do nothing.
	/// </summary>
	private static void OnKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Handled || sender is not UIElement root)
		{
			return;
		}

		var state = InputKeyboardSource.GetKeyStateForCurrentThread;
		bool Down(VirtualKey k) => state(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
		if (AppShortcuts.IsGamepadBack(AppShortcuts.KeyOf((int)e.Key, (int)e.OriginalKey), Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu)))
		{
			TakeGamepadB(root, e);
		}
	}

	/// <summary>What a gamepad's B does once nothing on its way took it (<see cref="AppShortcuts.GamepadBack"/>).</summary>
	private static void TakeGamepadB(UIElement root, KeyRoutedEventArgs e)
	{
		try
		{
			var (popupOpen, searchListOnly) = OpenPopups(root.XamlRoot);
			var inSearch = TitleBarControl.IsInSearch(e.OriginalSource as DependencyObject);
			var step = AppShortcuts.GamepadBack(CurrentContext(), e.KeyStatus.WasKeyDown, popupOpen, searchListOnly, inSearch, inSearch && TitleBarControl.SearchCameFromShown());
			e.Handled = step switch
			{
				GamepadBackStep.CloseSuggestions => TitleBarControl.CloseSuggestions(),
				GamepadBackStep.LeaveSearch => TitleBarControl.LeaveSearch(),
				GamepadBackStep.Back => Run(root, AppShortcut.Back, repeat: false, AppShortcuts.Keys.GamepadB),
				_ => e.KeyStatus.WasKeyDown, // a held B's repeats reach nothing
			};
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<MainWindow>>().LogWarning(ex, "The gamepad's B failed");
		}
	}

	// -- the mouse -------------------------------------------------------------------------------------------------------

	private static void OnPointerPressed(object sender, PointerRoutedEventArgs e)
	{
		ReturnFocus.Pressed(); // 1.23.2: every kind of pointer (a row notes any pointer's press on its cards, and is compared with this)
		if (sender is not UIElement root || e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
		{
			return;
		}

		PageRefresh.UserActed("a click");
		ArrivalFocus.UserActed();
		var kind = e.GetCurrentPoint(root).Properties.PointerUpdateKind;
		if (AppMouse.For(kind == PointerUpdateKind.XButton1Pressed, kind == PointerUpdateKind.XButton2Pressed) is { } shortcut)
		{
			// not handled: the press goes on to whatever is under the pointer
			_ = Run(root, shortcut);
		}
	}

	// -- doing it --------------------------------------------------------------------------------------------------------

	/// <summary>Carries the shortcut out where it applies; true when it did something (the key is then handled).</summary>
	private static bool Run(UIElement root, AppShortcut shortcut, bool repeat = false, int key = 0)
	{
		try
		{
			var theater = Controls.TrailerTheater.Current;
			var (popupOpen, searchListOnly) = OpenPopups(root.XamlRoot);
			switch (Gate(shortcut, CurrentContext(), popupOpen, theater?.IsOpen == true, searchListOnly))
			{
				case ShortcutGate.Ignore:
					return false;
				case ShortcutGate.HoldBack:
					return true;
				case ShortcutGate.CloseTrailer:
					theater!.Close();
					return true;
			}

			// Nixie 1.4.0 (bug hunt M4: a held R reloaded the page 16 times in a second): a held key acts once (1.12.2: a gamepad's B too)
			if (repeat && !AppShortcuts.Repeats(shortcut, key))
			{
				return true;
			}

			switch (shortcut)
			{
				case AppShortcut.Back:
					return BackForwardService().GoBack();
				case AppShortcut.Forward:
					return BackForwardService().GoForward();
				case AppShortcut.FocusSearch:
					// 1.6.1: "/" makes a character too, which must not land in the box it opens (Ctrl+F and Ctrl+E make none)
					return TitleBarControl.FocusSearch(bySlash: key == AppShortcuts.Keys.Slash);
				case AppShortcut.OpenSettings:
					return App.GetService<INavigationService>().NavigateTo<SettingsViewModel>();
				case AppShortcut.GoHome:
					return App.GetService<INavigationService>().NavigateTo<HomeViewModel>();
				case AppShortcut.ShowHelp:
					ShowHelp(root.XamlRoot);
					return true;
				case AppShortcut.Refresh:
					return PageRefresh.Run();
				default:
					return false;
			}
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<MainWindow>>().LogWarning(ex, "Shortcut {Shortcut} failed", shortcut);
			return false;
		}
	}

	/// <summary>What a global shortcut does now (pure, for the tests).</summary>
	internal enum ShortcutGate
	{
		/// <summary>Nothing: not where the user is (the player, signed out), or a menu or dialog has the keys.</summary>
		Ignore,

		/// <summary>It runs.</summary>
		Run,

		/// <summary>Nixie 1.3.1: a trailer plays in the theatre window: Back (a key or Mouse 4) closes it, nothing else runs.</summary>
		CloseTrailer,

		/// <summary>
		/// Nixie 1.4.0 (bug hunt M1): over a trailer, every other shortcut is handled and does nothing. Left unhandled (1.3.1's
		/// Ignore) it went on to the key accelerators: the search box's own Ctrl+F took the keyboard out from under the dim.
		/// </summary>
		HoldBack,
	}

	/// <summary>
	/// Whether <paramref name="shortcut"/> runs: allowed where the user is (<see cref="AppShortcuts.AllowedIn"/>), no menu or
	/// dialog open (<paramref name="popupOpen"/>: the keys are theirs), and over a trailer (<paramref name="trailerOpen"/>) only
	/// Back, which closes it; the rest is held back (handled, nothing runs). A key typed in a text box never gets here
	/// (<see cref="AppShortcuts.For"/>); a key over a trailer is decided first (<see cref="Trailers.KeyOverTheater"/>), so this
	/// rule is the mouse's (Mouse 4 closes it, Mouse 5 does nothing).
	/// </summary>
	/// <param name="searchListOnly">1.8.1: the only popup open is the search box's own list of suggestions. It holds no Back or
	/// Forward (the list goes with the page it was over), as a browser's address bar's doesn't; it held them, and Back did
	/// nothing with the list open (1.7.5's Left: about 1 samesearch cell in 17). Menus, flyouts and dialogs still hold them.</param>
	internal static ShortcutGate Gate(AppShortcut shortcut, ShortcutContext context, bool popupOpen, bool trailerOpen, bool searchListOnly = false)
	{
		popupOpen &= !(searchListOnly && shortcut is AppShortcut.Back or AppShortcut.Forward);
		return trailerOpen && !popupOpen ? (shortcut == AppShortcut.Back ? ShortcutGate.CloseTrailer : ShortcutGate.HoldBack)
			: !AppShortcuts.AllowedIn(shortcut, context) || popupOpen ? ShortcutGate.Ignore
			: ShortcutGate.Run;
	}

	/// <summary>
	/// Nixie 1.12 (BH-112-M2, m9): whether an Undo key (<see cref="UndoNotices.IsUndoKey"/>) goes to the newest notice's Undo: one is on
	/// screen, the user is browsing (the player's keys are its own), and no menu or dialog holds the keys (the notice itself doesn't).
	/// </summary>
	internal static bool TakesUndo(bool isUndoKey, bool aNoticeHasUndo, ShortcutContext context, bool popupOpen) =>
		isUndoKey && aNoticeHasUndo && context == ShortcutContext.Browsing && !popupOpen;

	private static ShortcutContext CurrentContext()
	{
		if (App.GetService<PlayerChrome>().IsPlayerOpen)
		{
			return ShortcutContext.Player;
		}

		return App.GetService<ITitleBarViewModel>().User is null ? ShortcutContext.SignedOut : ShortcutContext.Browsing;
	}

	/// <summary>
	/// The navigation service whose frame shows the page: the shell's once signed in, else the window's root frame (server
	/// list, login; the self-test's player). Back from the shell's first page does nothing: it never returns to the login page.
	/// </summary>
	public static INavigationService BackForwardService()
	{
		var setup = App.GetKeyedService<INavigationService>(NavigationRegions.InitialSetup);
		return setup.Frame?.Content is ShellPage ? App.GetService<INavigationService>() : setup;
	}

	/// <summary>A menu, flyout or dialog is open: the keys and buttons are theirs. Tooltips do not count.</summary>
	private static bool HasOpenPopup(XamlRoot? xamlRoot) =>
		xamlRoot is not null && VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Any(p => HoldsTheKeys(p.IsOpen, p.Child, p.Tag));

	/// <summary>1.8.1: whether a popup holding the keys is open, and whether every such popup is a search box's list of suggestions.</summary>
	private static (bool Open, bool SearchListOnly) OpenPopups(XamlRoot? xamlRoot)
	{
		if (!HasOpenPopup(xamlRoot))
		{
			return (false, false);
		}

		return (true, VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot!).Where(p => HoldsTheKeys(p.IsOpen, p.Child, p.Tag)).All(p => IsSuggestionList(p.Name, InSearchBox(p))));
	}

	/// <summary>1.8.1: an AutoSuggestBox's list of suggestions: its template's popup ("SuggestionsPopup"), inside the box.</summary>
	internal static bool IsSuggestionList(string? popupName, bool inSearchBox) => popupName == "SuggestionsPopup" && inSearchBox;

	private static bool InSearchBox(DependencyObject popup)
	{
		for (var node = VisualTreeHelper.GetParent(popup); node is not null; node = VisualTreeHelper.GetParent(node))
		{
			if (node is AutoSuggestBox)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Nixie 1.7.5 (the basics gate, g3): whether an open popup holds the window's keys and mouse buttons: a menu, flyout or
	/// dialog does; a tooltip and the 10 s Undo notice after a season or series is marked (UndoToast) do not, as for a page's
	/// arrival (<see cref="ArrivalFocus.CountsAsMenu"/>). Back, R, / and the rest did nothing while the notice showed.
	/// </summary>
	internal static bool HoldsTheKeys(bool isOpen, object? child, object? tag) => ArrivalFocus.CountsAsMenu(isOpen, child, tag);

	/// <summary>The shortcut sheet ("?"): one at a time, and not over another dialog or menu.</summary>
	public static async void ShowHelp(XamlRoot? xamlRoot)
	{
		if (_helpOpen || xamlRoot is null || HasOpenPopup(xamlRoot))
		{
			return;
		}

		_helpOpen = true;
		// Nixie 1.3.1: F1 or ? closes the sheet too (ShortcutsDialog); whichever way it closes, the keyboard goes back where it was
		var before = FocusManager.GetFocusedElement(xamlRoot) as Control;
		try
		{
			await new ShortcutsDialog { XamlRoot = xamlRoot }.ShowAsync();
			if (before is { XamlRoot: not null } && FocusManager.GetFocusedElement(xamlRoot) is null)
			{
				before.Focus(FocusState.Programmatic);
			}
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<MainWindow>>().LogWarning(ex, "The shortcut sheet failed to open");
		}
		finally
		{
			_helpOpen = false;
		}
	}
}

/// <summary>Seaglass: where a key is typing (no shortcut then, except Esc, which no shortcut uses).</summary>
public static class TextInput
{
	/// <summary>The focused element takes text: a text, password or rich edit box (a search box and a number box hold a TextBox), an editable combo box.</summary>
	public static bool IsTextInput(object? element) =>
		element is not null && (IsTextInputType(element.GetType()) || element is ComboBox { IsEditable: true });

	/// <summary>
	/// Nixie 1.4.0 (bug hunt m2: R on the Audio box refreshed the page instead of its type-ahead): the focused control types
	/// with its bare letters: a closed combo box jumps to the entry that starts with the letter.
	/// </summary>
	public static bool OwnsLetters(object? element) => element is ComboBox;

	public static bool IsTextInputType(Type type) =>
		typeof(TextBox).IsAssignableFrom(type) || typeof(PasswordBox).IsAssignableFrom(type) || typeof(RichEditBox).IsAssignableFrom(type)
		|| typeof(AutoSuggestBox).IsAssignableFrom(type) || typeof(NumberBox).IsAssignableFrom(type);
}
