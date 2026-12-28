using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23.9 (1.23.8's known issue): the way back for a keyboard that left the page for the top bar. Up from Editorial's
/// first season line goes on to the top bar when the page has nothing above (<see cref="CardGrid.MoveFocusOut"/>, beyond the
/// page), and the bar's controls but its tabs do nothing on the Down key: the keyboard was left up there, with only Tab to
/// come back. Down on the control Up landed on now goes back to the control Up left from.
/// Only that: once the keyboard has moved on from where it landed, Down is what it was (a tab's Down still goes to the page's
/// first stop, the others' does nothing), and a control that uses Down itself keeps it.
/// </summary>
internal sealed class WayBack
{
	private static WayBack? s_armed;

	private readonly UIElement _landed;
	private readonly WeakReference<Control> _from;
	private readonly KeyEventHandler _key;
	private readonly Windows.Foundation.TypedEventHandler<UIElement, LosingFocusEventArgs> _losing;

	/// <summary>The keys that come back: Down, by the keyboard, the D-pad or the stick.</summary>
	internal static bool Returns(VirtualKey key) =>
		key is VirtualKey.Down or VirtualKey.GamepadDPadDown or VirtualKey.GamepadLeftThumbstickDown;

	/// <summary>
	/// Whether a move of the keyboard gets a way back: only one made beyond the page (<paramref name="beyondPage"/>) that
	/// landed outside it (<paramref name="leftThePage"/>), and not in the search box (<paramref name="inSearch"/>). The review's
	/// m1: the box's Down opens and walks its suggestions and recent searches; the keyboard is on the box's inner text box,
	/// which gets the key before the box does, so a way back set there took Down from them.
	/// </summary>
	internal static bool Arms(bool beyondPage, bool leftThePage, bool inSearch) => beyondPage && leftThePage && !inSearch;

	/// <summary>The keyboard went from <paramref name="from"/> to <paramref name="landed"/>: Down there comes back, until it moves on.</summary>
	public static void Arm(UIElement landed, Control from)
	{
		s_armed?.Disarm();
		s_armed = new WayBack(landed, from);
	}

	private WayBack(UIElement landed, Control from)
	{
		_landed = landed;
		_from = new WeakReference<Control>(from);
		_key = OnKeyDown;
		_losing = OnLosingFocus;
		// (not handled keys: a control that takes Down for itself keeps it; the search box is never armed: Arms)
		landed.KeyDown += _key;
		landed.LosingFocus += _losing;
	}

	private void Disarm()
	{
		_landed.KeyDown -= _key;
		_landed.LosingFocus -= _losing;
		if (ReferenceEquals(s_armed, this))
		{
			s_armed = null;
		}
	}

	private void OnKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Handled || !Returns(e.Key) || InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
		{
			return;
		}

		Disarm();
		// where Up left from, if it is still there to go to (the page may have been left meanwhile)
		if (_from.TryGetTarget(out var from) && from.IsLoaded && from.XamlRoot is not null && ReferenceEquals(from.XamlRoot, _landed.XamlRoot))
		{
			s_returning = from;
			try
			{
				e.Handled = from.Focus(FocusState.Keyboard);
			}
			finally
			{
				s_returning = null;
			}
		}
	}

	private static Control? s_returning;

	/// <summary>
	/// Whether the keyboard is coming back to <paramref name="control"/> right now: a list that sends a keyboard coming in from
	/// outside to its selected item (Editorial's tabs) lets this one through to the item it left from.
	/// </summary>
	internal static bool IsReturningTo(DependencyObject? control) => control is not null && ReferenceEquals(s_returning, control);

	/// <summary>The keyboard moved on (along the bar, into a menu, back into the page): Down is what it was again.</summary>
	private void OnLosingFocus(UIElement sender, LosingFocusEventArgs e)
	{
		if (e.NewFocusedElement is not null && !ReferenceEquals(e.NewFocusedElement, _landed))
		{
			Disarm();
		}
	}
}
