namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.15 ("Still watching?"): what a key (or a gamepad's press) does while the question is up. Pure, so the keyboard, the
/// gamepad and the tests read one table. Stop: Esc, a gamepad's B, 0 (the player's own "stop" digit) and the Stop button; Continue:
/// Enter, Space or A on Continue, and every other key (a press means somebody is there). The arrows, Tab and the D-pad move between
/// the two buttons. Nothing here lets a key reach the player under the question (Space would play the paused video into its end).
/// </summary>
public static class StillWatchingKeys
{
	public enum Answer
	{
		/// <summary>Not the prompt's (nothing is up).</summary>
		None,

		/// <summary>Playback ends.</summary>
		Stop,

		/// <summary>The next episode plays now.</summary>
		Continue,

		/// <summary>The keyboard moves to the other button.</summary>
		OtherButton,
	}

	private const int Tab = 9, Enter = 13, Escape = 27, Space = 32, Left = 37, Up = 38, Right = 39, Down = 40, Zero = 48, NumPad0 = 96;
	private const int GamepadA = 195, GamepadB = 196, DPadUp = 203, DPadDown = 204, DPadLeft = 205, DPadRight = 206;
	private const int LeftStickUp = 211, LeftStickDown = 212, LeftStickRight = 213, LeftStickLeft = 214;
	private const int RightStickUp = 215, RightStickDown = 216, RightStickRight = 217, RightStickLeft = 218;
	private const int Shift = 16, Control = 17, Menu = 18, LeftShift = 160, RightMenu = 165;

	/// <summary>
	/// <see cref="For"/> only while the question asks: before that (the prompt is a hint at the credits, mid-episode) no key is the
	/// prompt's, so Esc and B still close a menu or leave full screen, and nobody ends an episode by a key meant for the player.
	/// </summary>
	public static Answer ForState(bool asking, int key, int original, bool stopFocused) =>
		asking ? For(key, original, stopFocused) : Answer.None;

	/// <summary>
	/// Whether a key is somebody there for the rule (<see cref="StillWatchingRule.Input"/>). A stick's axis keys are not: a pad with
	/// drift sends them all night and would keep the 3-episode and 2.5 h counts at zero. A button press is.
	/// </summary>
	public static bool CountsAsInput(int key, int original) =>
		!(IsStick(key) || IsStick(original));

	private static bool IsStick(int key) => key is >= LeftStickUp and <= RightStickLeft;

	/// <summary>The answer for <paramref name="key"/> (WinUI hands a gamepad's B on as Escape and its A as Space; the original key says which).</summary>
	public static Answer For(int key, int original, bool stopFocused)
	{
		if (key is Escape || original is GamepadB or Escape || key is Zero or NumPad0)
		{
			return Answer.Stop;
		}

		if (original is DPadUp or DPadDown or DPadLeft or DPadRight or LeftStickUp or LeftStickDown or LeftStickLeft or LeftStickRight
			|| key is Tab or Left or Up or Right or Down)
		{
			return Answer.OtherButton;
		}

		if (key is Enter or Space || original is GamepadA)
		{
			return stopFocused ? Answer.Stop : Answer.Continue;
		}

		if (key is Shift or Control or Menu or LeftShift or RightMenu || key >= 160 && key <= 165)
		{
			return Answer.None; // a modifier alone is not an answer: the key it modifies is
		}

		return Answer.Continue;
	}
}
