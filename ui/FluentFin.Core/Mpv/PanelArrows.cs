namespace FluentFin.Core.Mpv;

/// <summary>A step of the keyboard through a panel's choices.</summary>
public enum PanelMove
{
	Up,
	Down,
	Left,
	Right,
}

/// <summary>
/// Which keys step through a panel's choices: a keyboard's arrows and a gamepad's D-pad and left stick, one decision for all of
/// them. A list that scrolls took a keyboard's Up and Down for itself (it scrolled a third of its height and left the keyboard on
/// a row out of view, and Enter then picked a choice nobody could see) while the D-pad stepped one choice: they cannot differ now.
/// </summary>
public static class PanelArrows
{
	/// <summary>The step <paramref name="virtualKey"/> asks for, or null for any other key.</summary>
	public static PanelMove? Of(int virtualKey) => virtualKey switch
	{
		38 or 203 or 211 => PanelMove.Up, // Up, GamepadDPadUp, GamepadLeftThumbstickUp
		40 or 204 or 212 => PanelMove.Down,
		37 or 205 or 214 => PanelMove.Left,
		39 or 206 or 213 => PanelMove.Right,
		_ => null,
	};
}
