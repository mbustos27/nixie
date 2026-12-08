namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.3.1: what has the keyboard when a key comes to the player page, as the one key router sees it
/// (<see cref="PlayerKeyRouter"/>). The view decides the kind from the focused element; every theme's controls fall into the
/// same kinds, so a key does the same thing whatever the theme.
/// </summary>
public enum PlayerFocus
{
	/// <summary>
	/// Nothing in particular: the video, the player itself, nothing at all, a control the mouse clicked, or anything else in
	/// the window that is none of the kinds below (the title bar).
	/// </summary>
	Player,

	/// <summary>A button of the player that the keyboard is on (Tab, or a menu closing gave it back): Enter presses it, Space still plays and pauses.</summary>
	Button,

	/// <summary>The seek bar, whoever focused it.</summary>
	SeekBar,

	/// <summary>
	/// A list, tab strip, menu or set of choices whose own keys are the arrows, Home, End, Page Up/Down, Space and Enter:
	/// Cinematic's player tabs and panel, an open menu or flyout, radio buttons, a list item.
	/// </summary>
	List,

	/// <summary>A text box, password box, search box, number box or editable combo box: every key is the text's.</summary>
	TextInput,

	/// <summary>
	/// Nixie 1.4.0 (the bug hunt's m1): a dialog over the player (F1's shortcut sheet, a confirmation): every key is the
	/// dialog's, and the player underneath changes nothing (in 1.3.1 F, M, 0-9, K and Shift+N acted under the sheet).
	/// </summary>
	Modal,
}

/// <summary>Where a key goes.</summary>
public enum PlayerKeyRoute
{
	/// <summary>Not the player's: the focused element (and then the page's accelerators, Escape among them) has it.</summary>
	Element,

	/// <summary>The player's: <see cref="PlayerKeyDecision.Action"/> is done and the key is handled.</summary>
	Player,

	/// <summary>Handled, and nothing is done (a held F's auto-repeat; End or Page Up/Down on the seek bar).</summary>
	Swallow,
}

/// <summary>Nixie 1.12.3: where the keyboard is, as a gamepad's moves to and from the Skip pill see it (<see cref="PlayerKeyRouter.SkipPad"/>).</summary>
public enum SkipPadPlace
{
	/// <summary>Anywhere else: a button of the bars, the seek bar, a list or menu, a text box.</summary>
	Elsewhere,

	/// <summary>The player itself (<see cref="PlayerFocus.Player"/>).</summary>
	Player,

	/// <summary>The Skip pill.</summary>
	Pill,

	/// <summary>The pill's X.</summary>
	X,
}

/// <summary>Nixie 1.12.3: what a gamepad's D-pad press does around the Skip pill (<see cref="PlayerKeyRouter.SkipPad"/>).</summary>
public enum SkipPadMove
{
	/// <summary>Not the pill's: the press is what it was (the router's arrow).</summary>
	None,

	/// <summary>The keyboard onto the pill.</summary>
	ToPill,

	/// <summary>The keyboard onto the pill's X.</summary>
	ToX,

	/// <summary>The keyboard back on the player.</summary>
	ToPlayer,

	/// <summary>Handled, and nothing moves (no seek or volume from under the pill).</summary>
	Stay,

	/// <summary>A gamepad's A on the pill or its X: that one is pressed (the pill skips, the X hides), not play and pause.</summary>
	Press,
}

/// <summary>The router's answer for one key: where it goes and, for the player, what it does.</summary>
public readonly record struct PlayerKeyDecision(PlayerKeyRoute Route, MpvControlsAction? Action = null)
{
	public static PlayerKeyDecision Element { get; } = new(PlayerKeyRoute.Element);

	public static PlayerKeyDecision Swallow { get; } = new(PlayerKeyRoute.Swallow);
}

/// <summary>
/// Nixie 1.3.1: the player page's one key router (docs/SHORTCUTS.md, "How the player's keys are routed"). The page asks it
/// for every key that reaches the window while the video is shown, before any focused control sees the key, so a key does
/// the same thing whichever control has the keyboard, in every theme, playing or paused:
/// <list type="bullet">
/// <item>Space (and K) always play and pause, unless the focus is in a text box or in a list or menu, where Space selects.</item>
/// <item>The arrows seek (Left/Right) and change the volume (Up/Down) unless the focus is in a list, tab strip or menu: there
/// they move within it (with Home, End and Page Up/Down).</item>
/// <item>Enter presses the focused button; Alt+Enter is full screen.</item>
/// <item>Escape is the page's accelerator (an open panel first, then full screen; PlayerEscape).</item>
/// <item>A held key repeats only seeks, volume, speed steps and the subtitle delay (<see cref="Repeats"/>); a held F, Space or
/// Shift+N does nothing more than its first press.</item>
/// <item>Nothing is the player's while the focus is in a text input, nor before the video shows (the loading screen's Cancel);
/// there a held Enter or Space presses the Cancel once (1.12.2: the Enter held from the film's Play called the start off),
/// and Space does nothing on the loading screen (it is play and pause, not Cancel).</item>
/// </list>
/// Pure: the matrix of keys, modifiers, focus kinds and states is tested without a window (PlayerKeyRouterTests).
/// </summary>
public static class PlayerKeyRouter
{
	private const int PageUp = 0x21, PageDown = 0x22, End = 0x23;

	/// <summary>The keys a list, tab strip or menu moves or chooses with (its own, ahead of the player's).</summary>
	public static bool IsListKey(int key) => key is MpvControlsViewModel.Keys.Left or MpvControlsViewModel.Keys.Right
		or MpvControlsViewModel.Keys.Up or MpvControlsViewModel.Keys.Down or MpvControlsViewModel.Keys.Home or End or PageUp or PageDown
		or MpvControlsViewModel.Keys.Space or MpvControlsViewModel.Keys.Enter;

	/// <summary>
	/// The decision for <paramref name="key"/> (a Win32 virtual-key code) with its modifiers. <paramref name="repeat"/>: the key
	/// was already down (auto-repeat). <paramref name="videoShown"/>: the video is on screen (not the loading or an error screen).
	/// <paramref name="loading"/>: that screen is the loading screen (its Cancel), not an error's (its Go back).
	/// </summary>
	public static PlayerKeyDecision Route(int key, bool control, bool shift, bool alt, bool repeat, bool videoShown, PlayerFocus focus, bool loading = false)
	{
		if (!videoShown && focus is (PlayerFocus.Button or PlayerFocus.Player)
			&& ((loading && key == MpvControlsViewModel.Keys.Space) || (repeat && key is (MpvControlsViewModel.Keys.Enter or MpvControlsViewModel.Keys.Space))))
		{
			// Nixie 1.12.2: the loading screen (its Cancel has the keyboard) stays until the item plays. The Enter held from the
			// film's Play went on repeating onto its Cancel and called the start off: a held Enter or Space presses it once. The
			// review's Minor 4: Space, the player's play and pause, pressed its Cancel and sent a viewer who meant to pause
			// back: on the loading screen Space does nothing (Enter, Escape and the Back keys still cancel)
			return PlayerKeyDecision.Swallow;
		}

		if (!videoShown || focus is PlayerFocus.TextInput or PlayerFocus.Modal || key == MpvControlsViewModel.Keys.Escape)
		{
			return PlayerKeyDecision.Element;
		}

		if (focus == PlayerFocus.List && IsListKey(key) && !(alt && key == MpvControlsViewModel.Keys.Enter))
		{
			return PlayerKeyDecision.Element;
		}

		if (focus == PlayerFocus.SeekBar && !alt && key is End or PageUp or PageDown)
		{
			// the slider would move its thumb and seek nowhere (it seeks on a drag only): nothing at all instead
			return PlayerKeyDecision.Swallow;
		}

		if (MpvControlsViewModel.ActionFor(key, control, shift, alt) is not { } action)
		{
			return PlayerKeyDecision.Element;
		}

		if (repeat && !Repeats(action))
		{
			// Seaglass 1.1.3: held, F and F11 switched full screen about 15 times a second; 1.3.1: a held Space, M or Shift+N
			// likewise played and paused, muted and unmuted, or went through the queue
			return PlayerKeyDecision.Swallow;
		}

		return new PlayerKeyDecision(PlayerKeyRoute.Player, action);
	}

	private const int GamepadA = 0xC3, GamepadDPadUp = 0xCB, GamepadDPadDown = 0xCC, GamepadDPadLeft = 0xCD, GamepadDPadRight = 0xCE;

	/// <summary>
	/// Nixie 1.12.3 (the Skip pill's X with a gamepad): WinUI hands the player a D-pad press as an arrow (its original key the
	/// D-pad's), so in the player the D-pad seeks and changes the volume, and never moved the keyboard: the pill was out of a
	/// gamepad's reach. While the pill shows: Up from the player puts the keyboard on the pill (it sits above the bar); there
	/// Right reaches its X and Left comes back; Down from either goes back to the player; the other presses on them do nothing
	/// (no seek from under the pill). A, which WinUI hands the player as Space (play and pause), presses the pill (skips) or the X
	/// (hides); B hides from either (the page's B). Everywhere else, and with no pill, the D-pad and A are what they were.
	/// <paramref name="originalKey"/>: the event's original key, so the keyboard's own arrows and Space never take these moves.
	/// </summary>
	public static SkipPadMove SkipPad(int originalKey, SkipPadPlace place, bool skipShown)
	{
		if (skipShown && originalKey == GamepadA && place is SkipPadPlace.Pill or SkipPadPlace.X)
		{
			return SkipPadMove.Press;
		}

		if (!skipShown || originalKey is not (GamepadDPadUp or GamepadDPadDown or GamepadDPadLeft or GamepadDPadRight))
		{
			return SkipPadMove.None;
		}

		return place switch
		{
			SkipPadPlace.Player => originalKey == GamepadDPadUp ? SkipPadMove.ToPill : SkipPadMove.None,
			SkipPadPlace.Pill => originalKey switch { GamepadDPadRight => SkipPadMove.ToX, GamepadDPadDown => SkipPadMove.ToPlayer, _ => SkipPadMove.Stay },
			SkipPadPlace.X => originalKey switch { GamepadDPadLeft => SkipPadMove.ToPill, GamepadDPadDown => SkipPadMove.ToPlayer, _ => SkipPadMove.Stay },
			_ => SkipPadMove.None,
		};
	}

	/// <summary>
	/// The actions a held key repeats: the seeks, the volume, the speed steps and the subtitle delay go on while the key is
	/// held; everything else (a toggle, a jump, the next item) happens once per press.
	/// </summary>
	public static bool Repeats(MpvControlsAction action) => action is MpvControlsAction.SeekBack or MpvControlsAction.SeekForward
		or MpvControlsAction.SeekBackLong or MpvControlsAction.SeekForwardLong or MpvControlsAction.SeekBackFar or MpvControlsAction.SeekForwardFar
		or MpvControlsAction.VolumeUp or MpvControlsAction.VolumeDown or MpvControlsAction.SpeedDown or MpvControlsAction.SpeedUp
		or MpvControlsAction.SubtitleEarlier or MpvControlsAction.SubtitleLater;
}
