using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12.2 (rows, the Cinematic hunt's F4): Home's hero and the keyboard, in every theme with one (Classic's HomeHero,
/// Cinematic's CinematicHero). Up held from Home's rows ended on the hero's Play off screen with no focus shown: Up from the
/// top row moved the keyboard to Play and WinUI scrolled it into view with an animation, which the next key, going to the page
/// (nothing on the hero took it), cancelled; and Down from Play only scrolled the page, leaving the keyboard there. Now the
/// keyboard reaching the hero brings the whole hero into the page's view at once, and Down from it goes to the nearest card of
/// the row below (ShelfRow.FocusRowBelow).
/// </summary>
internal static class HeroKeys
{
	/// <summary>Gives <paramref name="hero"/> its keys: once, from its constructor.</summary>
	public static void Attach(FrameworkElement hero)
	{
		hero.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
		{
			if (e.Key is VirtualKey.Down or VirtualKey.GamepadDPadDown && e.OriginalSource is FrameworkElement from && ShelfRow.FocusRowBelow(from))
			{
				e.Handled = true;
			}
		}), false);
		hero.GotFocus += (_, e) =>
		{
			// a click moves nothing under the pointer; the keyboard (and the gamepad) and focus set by the app bring the hero in
			if (e.OriginalSource is Control { FocusState: FocusState.Keyboard or FocusState.Programmatic })
			{
				ShowWhole(hero);
			}
		};
	}

	/// <summary>The hero wholly into its page's view, at once (no animation, which the next key would cut short).</summary>
	public static void ShowWhole(FrameworkElement hero)
	{
		if (!hero.IsLoaded || EdgeScroller.PageScroller(hero) is not { Content: UIElement content } page)
		{
			return;
		}

		var top = hero.TransformToVisual(page).TransformPoint(new Point(0, 0)).Y;
		var within = hero.TransformToVisual(content).TransformPoint(new Point(0, 0)).Y;
		if (OffsetToShow(top, within, hero.ActualHeight, page.ViewportHeight, page.ScrollableHeight) is { } offset)
		{
			page.ChangeView(null, offset, null, disableAnimation: true);
			page.UpdateLayout();
		}
	}

	/// <summary>
	/// The page's offset that shows an element whole (<paramref name="top"/>: its top in the page's view, <paramref name="within"/>:
	/// in the page's content), centred, its top first when it is taller than the view; null when it already shows whole.
	/// </summary>
	public static double? OffsetToShow(double top, double within, double height, double viewport, double scrollable)
	{
		if (top >= -1 && top + height <= viewport + 1)
		{
			return null;
		}

		return Math.Clamp(Math.Min(within, within - ((viewport - height) / 2)), 0, Math.Max(0, scrollable));
	}
}
