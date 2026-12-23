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
		if (focused is null || !Remembers(true, IsInside(focused, page), InARowOrList(focused, page)))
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
