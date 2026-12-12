namespace FluentFin.Core.Mpv;

/// <summary>
/// 1.2.0 (the interaction audit, item 1): what Escape does on the player page. Full screen: leave it. In a window: show the
/// controls, nothing else. Until 1.1.3 Escape in a window went Back, which stopped the video and reported it (0.4 s, measured
/// live); a second "make sure" press out of full screen did the same. Every desktop video player (Netflix, YouTube, the
/// Windows Media Player app, VLC, mpv) uses Escape for full screen only, and Microsoft's keyboard guidance has Escape cancel
/// transient UI, never navigate back. Leaving stays on the player's Back button, Alt+Left, the Back key and Mouse 4.
/// </summary>
public static class PlayerEscape
{
	public enum Action
	{
		/// <summary>Out of full screen; playback goes on.</summary>
		LeaveFullScreen,

		/// <summary>In a window: the controls show; playback goes on.</summary>
		ShowControls,

		/// <summary>
		/// While the loading screen shows (nothing plays yet): what its Cancel does, the start abandoned and the page left.
		/// Button review P27: Escape is the conventional cancel of a wait.
		/// </summary>
		CancelStart,

		/// <summary>
		/// Nixie 1.13 (qol #2): while the countdown to the next episode runs, its Keep watching: the countdown stops and this item
		/// plays on (the prompt stays, a plain "Next episode"). Transient UI goes first (Microsoft's keyboard guidance): the next
		/// Esc leaves full screen or shows the controls, as before.
		/// </summary>
		StopCountdown,
	}

	/// <summary>
	/// Escape's action: playback is never stopped by it; a start not yet playing is cancelled; a countdown to the next episode
	/// (<paramref name="countingDown"/>, Nixie 1.13) stops before anything else. Nixie 1.14.5 (BH-1123-m2): <paramref name="starting"/>
	/// is also a failed start's screen (its Go back), where Esc did nothing.
	/// </summary>
	public static Action For(bool fullScreen, bool starting = false, bool countingDown = false) =>
		starting ? Action.CancelStart : countingDown ? Action.StopCountdown : fullScreen ? Action.LeaveFullScreen : Action.ShowControls;

	/// <summary>Nixie 1.12.3: a gamepad's B in the player, once nothing open took it (<see cref="ForPad"/>).</summary>
	public enum PadAction
	{
		/// <summary>Out of full screen, as Esc.</summary>
		LeaveFullScreen,

		/// <summary>The keyboard off the bars (or a prompt) back onto the player, and the bars hide with it (the next B shows them).</summary>
		LeaveControls,

		/// <summary>The bars show (they were hidden); nothing else.</summary>
		ShowControls,

		/// <summary>Out of the player, as its Back button.</summary>
		LeavePlayer,

		/// <summary>Nixie 1.13 (qol #2): the countdown to the next episode stops, as Esc and Keep watching do; nothing else.</summary>
		StopCountdown,

		/// <summary>
		/// Nixie 1.14.5 (BH-1123-m2): on the loading screen (nothing plays yet) or its error screen (a start that failed), the screen's
		/// Cancel or Go back, as Esc there: B did nothing on either.
		/// </summary>
		CancelStart,
	}

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-M3; Microsoft's rule for gamepads: B goes back): with a gamepad alone the player could not be
	/// left, and B (WinUI's Esc, which the page's Esc accelerator never answered) did not leave full screen. After the Skip pill, an
	/// open menu, the stats panel, a theme's panel and "Skip this every episode?" (each as Esc does), one step per press: full screen
	/// is left (as Esc); in a window the keyboard comes off the bars (<paramref name="onControls"/>) and they hide; hidden bars show; and only then,
	/// with the bars shown and the keyboard on the player, B leaves the player, as its Back button does. So B never leaves the player
	/// from a press that only meant to step back, and a viewer who sees the bars with nothing in hand leaves with one B.
	/// </summary>
	/// <remarks>
	/// Nixie 1.13 (qol #2): while the countdown to the next episode runs (<paramref name="countingDown"/>), B stops it first, as Esc does:
	/// until 1.13 B with the bars up left the player there, and the next episode never started.
	/// </remarks>
	/// <remarks>
	/// Nixie 1.14.5 (BH-1123-m2): on the loading screen or a failed start's (<paramref name="startScreen"/>), B is the screen's Cancel or
	/// Go back, before anything else, as Esc is there (<see cref="For"/>, its <c>starting</c>).
	/// </remarks>
	public static PadAction ForPad(bool fullScreen, bool onControls, bool controlsShown, bool countingDown = false, bool startScreen = false) =>
		startScreen ? PadAction.CancelStart
		: countingDown ? PadAction.StopCountdown
		: fullScreen ? PadAction.LeaveFullScreen : onControls ? PadAction.LeaveControls : !controlsShown ? PadAction.ShowControls : PadAction.LeavePlayer;
}
