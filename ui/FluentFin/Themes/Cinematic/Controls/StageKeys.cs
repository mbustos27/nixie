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
/// Left and Right move along the stage (its buttons, the hero's pager); Down, where the stage gives it here, to what is below (an
/// item page's season tabs, episodes, More like this). The hero's Down is <see cref="FluentFin.Controls.HeroKeys"/>' (the row
/// below), and the library stage's is the library page's (its sections). Up stays where it was: Up held from a page's rows ends on
/// what tops the page (1.12.3, the gate's rows check), never past it into the top bar's search box, which Down does not leave.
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

	/// <summary>
	/// The way a keyboard arrow moves on a stage; null for Up (see the class) and every other key (the D-pad's included: WinUI
	/// moves it).
	/// </summary>
	internal static FocusNavigationDirection? Direction(VirtualKey key, bool down) => key switch
	{
		VirtualKey.Left => FocusNavigationDirection.Left,
		VirtualKey.Right => FocusNavigationDirection.Right,
		VirtualKey.Down when down => FocusNavigationDirection.Down,
		_ => null,
	};

	/// <summary>Whether a move searches only the stage (along it) or the whole window (down, as the D-pad).</summary>
	internal static bool AlongTheStage(FocusNavigationDirection direction) => direction is FocusNavigationDirection.Left or FocusNavigationDirection.Right;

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
