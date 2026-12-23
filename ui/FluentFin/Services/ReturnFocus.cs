using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.23.1: Back to Home puts the keyboard back on the control Home was left from when that control is not a row's card
/// (the hero's or the screen's Play, More info, the sign): the rows have their own place (HomePlace).
/// <para>
/// Nothing in the app did this. It happened only because the window had no focused element left when Home came back, and XAML
/// then gives the keyboard to the page it shows. Back pressed in the first moments of a Play (the player page still opening, the
/// top bar's search box not yet hidden: its visibility is set on a queued pass) left the keyboard in that search box instead, so
/// XAML left it there: Enter did nothing, a letter typed a search, and Home's Play had no keyboard until Tab or a click.
/// </para>
/// </summary>
public static class ReturnFocus
{
	private static WeakReference<Page>? _page;
	private static WeakReference<Control>? _control;

	/// <summary>
	/// Whether the control the keyboard is on as a page is left is the one to come back to: the page is Home kept whole (the same
	/// page comes back, so the same control), the keyboard is in it, and not on a card of a row or a list (those have their place).
	/// </summary>
	public static bool Remembers(bool homeKeptWhole, bool focusInPage, bool inARowOrList) => homeKeptWhole && focusInPage && !inARowOrList;

	/// <summary>How long after a card's press the window's own note of that press may come (the same press, heard twice).</summary>
	public const long PressSlackMs = 50;

	/// <summary>
	/// Nixie 1.23.2: when a pointer of any kind (a mouse, a finger, a pen) last pressed anywhere in the window
	/// (Environment.TickCount64; 0: never). The window noted a mouse's press only, while a row notes any pointer's: a finger that
	/// moved a row by one of its posters, then tapped Play, left the poster as the last press known, and Back gave it the keyboard.
	/// </summary>
	public static long PressedAt { get; private set; }

	/// <summary>Nixie 1.23.2: when a key (a gamepad's button too) was last pressed (Environment.TickCount64; 0: never).</summary>
	public static long KeyAt { get; private set; }

	/// <summary>A pointer pressed somewhere in the window (WindowShortcuts, for every kind of pointer; a dev build's pointer hook).</summary>
	public static void Pressed() => PressedAt = Environment.TickCount64;

	/// <summary>A key was pressed (WindowShortcuts).</summary>
	public static void KeyPressed() => KeyAt = Environment.TickCount64;

	/// <summary>
	/// The review's M1: whether the user's last press was a pointer's press on a row's card. A press there does not move the
	/// keyboard (it stays on Play, say, while the page is wheeled down and a poster clicked), so the keyboard does not say where
	/// the page is left from: the card does, and the row puts it back (HomePlace). Nothing is remembered then.
	/// 1.23.2: measured against the last press of any pointer and the last key, not against "the user acted": the wheel turned
	/// after the press (while the button is still down, or before the click lands) is no other press, and a finger's press
	/// elsewhere is one.
	/// </summary>
	/// <param name="cardPressedAt">When a row's card was last pressed (ShelfRow.CardPressedAt; 0: never).</param>
	/// <param name="pressedAt">When any pointer last pressed anywhere in the window (<see cref="PressedAt"/>).</param>
	/// <param name="keyAt">When a key was last pressed (<see cref="KeyAt"/>).</param>
	public static bool LeftByACardPress(long cardPressedAt, long pressedAt, long keyAt) =>
		cardPressedAt > 0 && pressedAt <= cardPressedAt + PressSlackMs && keyAt <= cardPressedAt + PressSlackMs;

	/// <summary>
	/// The review's m2: whether the page's rows leave their remembered card alone on this return: the control took the keyboard
	/// back, or XAML had already put it there (the page was left from it either way, not from a row used earlier).
	/// </summary>
	public static bool KeepsCardsOut(bool tookIt, bool alreadyOnIt) => tookIt || alreadyOnIt;

	/// <summary>
	/// Whether the control remembered takes the keyboard as its page comes back: it is still in the page, the keyboard is not in
	/// the page already (XAML's own focus, or a card the page put back), the user did not move since the page came
	/// (<see cref="ArrivalFocus.MovedSince"/>), the keyboard was not in a text box when Back was pressed (a search the user is
	/// typing stays theirs), no menu, flyout or dialog is open and the page is the one shown.
	/// </summary>
	public static bool Takes(bool remembered, bool stillInPage, bool focusInPageNow, bool typingBeforeBack, string? userMoved, int openPopups, bool pageShown) =>
		remembered && stillInPage && !focusInPageNow && !typingBeforeBack && userMoved is null && openPopups == 0 && pageShown;

	// the page whose control took the keyboard back on this return
	private static WeakReference<Page>? _took;

	/// <summary>
	/// Whether a control of <paramref name="page"/> waits to take the keyboard back, or took it on this return: the page's rows
	/// then leave their remembered card alone (a row used earlier is not where the page was left from).
	/// </summary>
	public static bool Owns(Page page) => Remembered(page) is not null || (_took?.TryGetTarget(out var took) == true && ReferenceEquals(took, page));

	/// <summary><paramref name="page"/> (Home, kept whole) is about to be left: the control the keyboard is on is noted, or nothing.</summary>
	public static void Left(Page page)
	{
		_page = null;
		_control = null;
		_took = null;
		var focused = page.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
		if (focused is null || !Remembers(true, IsInside(focused, page), InARowOrList(focused, page))
			|| LeftByACardPress(Controls.ShelfRow.CardPressedAt, PressedAt, KeyAt))
		{
			return;
		}

		_page = new WeakReference<Page>(page);
		_control = new WeakReference<Control>(focused);
	}

	/// <summary>
	/// Back or Forward showed <paramref name="page"/> again, the page left: its control takes the keyboard once the page is in
	/// the window (<see cref="Takes"/>), tried once more on a later pass when it could not take it yet.
	/// </summary>
	/// <param name="typingBeforeBack">The keyboard was in a text box when Back (or Forward) was pressed.</param>
	public static void Returned(Page page, bool typingBeforeBack)
	{
		_took = null;
		if (Remembered(page) is null)
		{
			return;
		}

		if (page.IsLoaded)
		{
			Try(page, typingBeforeBack, again: true);
			return;
		}

		void OnLoaded(object sender, RoutedEventArgs e)
		{
			page.Loaded -= OnLoaded;
			Try(page, typingBeforeBack, again: true);
		}

		page.Loaded += OnLoaded;
	}

	private static void Try(Page page, bool typingBeforeBack, bool again)
	{
		if (App.IsClosing || Remembered(page) is not { } control || page.XamlRoot is not { } root)
		{
			return;
		}

		var focused = FocusManager.GetFocusedElement(root);
		var moved = ArrivalFocus.MovedSince(ArrivalKind.Returned, ArrivalFocus.ArrivedAt, ArrivalFocus.UserActedAt, false);
		if (!Takes(true, IsInside(control, page), focused is DependencyObject at && IsInside(at, page), typingBeforeBack, moved, ArrivalFocus.OpenPopups(root), ArrivalFocus.Shown(page)))
		{
			Forget();
			// the review's m2: XAML's own focus already put the keyboard on the control: the rows' cards stay out as if it had taken it
			_took = KeepsCardsOut(false, ReferenceEquals(focused, control)) ? new WeakReference<Page>(page) : null;
			App.GetService<ILogger<NavigationService>>().LogDebug("[focus] {Page}: {Control} leaves the keyboard on {Was} (in a text box before Back: {Typing}; the user moved: {Moved})",
				page.GetType().Name, UiTrail.Describe(control), UiTrail.Describe(focused), typingBeforeBack, moved ?? "no");
			return;
		}

		var done = control.Focus(FocusState.Programmatic);
		if (!done && again)
		{
			// (not yet laid out: once more, after the page's first layout)
			if (page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Try(page, typingBeforeBack, again: false)))
			{
				return;
			}
		}

		Forget();
		_took = done ? new WeakReference<Page>(page) : null;
		App.GetService<ILogger<NavigationService>>().LogInformation("[focus] {Page}: {Control} {Took} the keyboard back (it was on {Was})", page.GetType().Name,
			UiTrail.Describe(control), done ? "takes" : "could not take", UiTrail.Describe(focused));
	}

	private static void Forget()
	{
		_page = null;
		_control = null;
	}

	private static Control? Remembered(Page page) =>
		_page?.TryGetTarget(out var left) == true && ReferenceEquals(left, page) && _control?.TryGetTarget(out var control) == true ? control : null;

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

	// a card of a row, a grid or a list: its row puts it back (HomePlace), and a recycled card is not the title it was
	private static bool InARowOrList(DependencyObject element, DependencyObject page)
	{
		for (var node = element; node is not null && !ReferenceEquals(node, page); node = VisualTreeHelper.GetParent(node))
		{
			if (node is ItemsRepeater or ListViewBase or Controls.ShelfRow)
			{
				return true;
			}
		}

		return false;
	}
}
