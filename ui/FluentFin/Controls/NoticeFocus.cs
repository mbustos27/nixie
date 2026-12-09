using FluentFin.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12 (the 1.12 bug hunt, BH-112-M2): the keyboard's and the gamepad's way onto a notice's Undo and back, for every notice of
/// <see cref="UndoNotices"/> (Home's in each theme, and the window's UndoToast). Before, a notice could be reached by Tab or the pointer only:
/// with a gamepad its Undo was out of reach (14 D-pad presses up or down never got there), and the hide stood.
/// <list type="bullet">
/// <item>In: D-pad Down (or Down) from the bottom row (<see cref="ShelfRow"/> asks <see cref="Enter"/>), or X / Ctrl+Z without going there (1.12.2: X; it was Y, search now)
/// (the window's key handler).</item>
/// <item>On it: Left and Right between Undo and Close; A, Enter or Space presses the one the keyboard is on.</item>
/// <item>Out: Up, B or Esc back to where the keyboard came from (<see cref="Back"/>); Undo and Close send it there too as the notice goes.</item>
/// </list>
/// </summary>
internal static class NoticeFocus
{
	/// <summary>D-pad Down from the bottom row: onto the newest notice's Undo; false when no notice with an Undo is on screen.</summary>
	public static bool Enter(DependencyObject from) => UndoNotices.Shared.Enter(from);

	/// <summary>
	/// Back where the keyboard came from (the card it left for the notice), when that is still on screen; else the row last used, so it never
	/// ends nowhere. True when the keyboard went somewhere.
	/// </summary>
	public static bool Back()
	{
		var from = UndoNotices.Shared.CameFrom as Control;
		UndoNotices.Shared.Left();
		if (from is { XamlRoot: not null, IsLoaded: true, Visibility: Visibility.Visible } && from.Focus(FocusState.Keyboard))
		{
			return true;
		}

		return ShelfRow.LastUsed is { IsShown: true } row && row.FocusRow();
	}

	/// <summary>Whether <paramref name="element"/> is <paramref name="ancestor"/> or inside it.</summary>
	public static bool IsWithin(DependencyObject? element, DependencyObject ancestor)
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

	/// <summary>
	/// A key on a notice (<paramref name="buttons"/>: its Undo when shown, then Close): the way back, Left/Right between its buttons, Down stays.
	/// <paramref name="ownKeys"/>: the notice is in a popup of its own (UndoToast), where a key never reaches the window's handler, so Ctrl+Z
	/// and X are handled here, for the newest notice, as the window's handler would.
	/// </summary>
	public static void OnKeyDown(KeyRoutedEventArgs e, bool ownKeys, params Control[] buttons)
	{
		if (e.Handled)
		{
			return;
		}

		var key = (int)e.Key;
		if (ownKeys)
		{
			var state = InputKeyboardSource.GetKeyStateForCurrentThread;
			bool Down(VirtualKey k) => state(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
			if (UndoNotices.IsUndoKey(key, Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu), inTextInput: false))
			{
				e.Handled = true;
				if (!e.KeyStatus.WasKeyDown)
				{
					UndoNotices.Shared.UndoNewest(); // a held key's repeats undo nothing more
				}

				return;
			}
		}

		if (UndoNotices.IsWayBack(key))
		{
			e.Handled = Back();
			return;
		}

		var shown = buttons.Where(b => b.Visibility == Visibility.Visible && b.IsEnabled).ToList();
		var at = shown.FindIndex(b => IsWithin(e.OriginalSource as DependencyObject, b));
		switch (e.Key)
		{
			case VirtualKey.Left or VirtualKey.GamepadDPadLeft when at > 0:
				shown[at - 1].Focus(FocusState.Keyboard);
				e.Handled = true;
				break;
			case VirtualKey.Right or VirtualKey.GamepadDPadRight when at >= 0 && at < shown.Count - 1:
				shown[at + 1].Focus(FocusState.Keyboard);
				e.Handled = true;
				break;
			case VirtualKey.Left or VirtualKey.Right or VirtualKey.GamepadDPadLeft or VirtualKey.GamepadDPadRight or VirtualKey.Down or VirtualKey.GamepadDPadDown:
				e.Handled = true; // the notice's edge: the keyboard stays on it (Up is the way out)
				break;
		}
	}
}
