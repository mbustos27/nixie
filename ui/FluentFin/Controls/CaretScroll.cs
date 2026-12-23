using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.23: a text box asks the page to scroll its caret into view whenever its selection changes, also after the keyboard has left it.
/// A number box sets its caret as it loses the keyboard (it writes its number again), so that request can come just after the page has
/// scrolled to the control the keyboard went to, and it pulls the page back: the keyboard is then on a control under the window's edge.
/// Seen in Settings (Cinematic, 1280x800): Tab from the Volume step box to "Show Skip intro and Skip credits" left the switch out of view,
/// in three of five runs. Under <see cref="Attach"/>'s element, a text box that doesn't have the keyboard moves nothing.
/// </summary>
public static class CaretScroll
{
	/// <summary>Stops the scroll requests of text boxes without the keyboard, for everything inside <paramref name="root"/>.</summary>
	public static void Attach(UIElement root) => root.BringIntoViewRequested += OnRequested;

	private static void OnRequested(UIElement sender, BringIntoViewRequestedEventArgs e)
	{
		if (e.TargetElement is TextBox box && sender.XamlRoot is { } root && Stops(isTextBox: true, hasKeyboard: ReferenceEquals(FocusManager.GetFocusedElement(root), box)))
		{
			e.Handled = true; // the scroller above never hears it
		}
	}

	/// <summary>Whether a scroll request is stopped: a text box's own, while the keyboard is somewhere else.</summary>
	public static bool Stops(bool isTextBox, bool hasKeyboard) => isTextBox && !hasKeyboard;
}
