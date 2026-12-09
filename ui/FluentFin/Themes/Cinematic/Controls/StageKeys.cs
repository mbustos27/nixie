using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace FluentFin.Themes.Cinematic.Controls;

/// <summary>
/// Nixie 1.13 (cine, the Cinematic hunt's Feel #1 and F2): the keyboard's arrows on Cinematic's hero, item stage and library stage
/// go where the gamepad's D-pad goes. WinUI moves the D-pad's focus by itself (XY), but the keyboard's arrows only where code routes
/// them, and nothing did on these buttons: Right from the hero's Play stayed on Play, and Down from an item page's Play scrolled the
/// page, leaving the keyboard behind. In Cinematic these stages fill the first screen, so most arrow presses there did nothing.
/// Left and Right move along the stage (its buttons, the hero's pager); Up within it too (an item page's season tabs back to Play,
/// Play to Show more), never out of it: the stage's top stays the page's top, so Up held from a page's rows ends on it (1.12.3,
/// the gate's rows check), never past it into the top bar's search box, which Down does not leave. Down, where the stage gives it
/// here, goes to what is below (an item page's season tabs, episodes, More like this). The hero's Down is
/// <see cref="FluentFin.Controls.HeroKeys"/>' (the row below), and the library stage's is the library page's (its sections).
/// The gamepad keeps WinUI's own way; with Ctrl, Shift or Alt the keys are left alone.
/// </summary>
internal static class StageKeys
{
	/// <summary>Gives <paramref name="stage"/> the arrows on its buttons (once, from its constructor).</summary>
	/// <param name="down">Whether Down is routed here too.</param>
	public static void Attach(FrameworkElement stage, bool down)
	{
		stage.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
		{
			if (e.Handled || e.OriginalSource is not ButtonBase from || Direction(e.Key, down) is not { } direction || AnyModifier())
			{
				return;
			}

			e.Handled = Move(stage, from, direction);
		}), false);
	}

	/// <summary>The way a keyboard arrow moves on a stage; null for every other key (the D-pad's included: WinUI moves it).</summary>
	internal static FocusNavigationDirection? Direction(VirtualKey key, bool down) => key switch
	{
		VirtualKey.Left => FocusNavigationDirection.Left,
		VirtualKey.Right => FocusNavigationDirection.Right,
		VirtualKey.Up => FocusNavigationDirection.Up,
		VirtualKey.Down when down => FocusNavigationDirection.Down,
		_ => null,
	};

	/// <summary>
	/// Whether a move searches only the stage (along it, and up: the stage's top is the page's) or the whole window (down, as the
	/// D-pad). Nixie 1.13 (cine, the review's Major): with Up not routed at all, Down from an item page's Play went to its season
	/// tab and Up from there stayed on the tab: the keyboard never got back to Play.
	/// </summary>
	internal static bool AlongTheStage(FocusNavigationDirection direction) =>
		direction is FocusNavigationDirection.Left or FocusNavigationDirection.Right or FocusNavigationDirection.Up;

	private static bool Move(FrameworkElement stage, UIElement from, FocusNavigationDirection direction)
	{
		if (from.XamlRoot?.Content is not UIElement root)
		{
			return false;
		}

		// WinUI 3's TryMoveFocus finds nothing for the arrows without a search root
		return FocusManager.TryMoveFocus(direction, new FindNextElementOptions { SearchRoot = AlongTheStage(direction) ? stage : root });
	}

	private static bool AnyModifier()
	{
		static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
		return Down(VirtualKey.Control) || Down(VirtualKey.Shift) || Down(VirtualKey.Menu);
	}
}
