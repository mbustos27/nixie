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

/// <summary>
/// Nixie 1.12.3: one stop of the player's prompts, the row at the bottom right, left to right as they show
/// (<see cref="PlayerKeyRouter.PromptRow"/>, <see cref="PlayerKeyRouter.PromptPad"/>).
/// </summary>
public enum PromptStop
{
	/// <summary>Keep watching (Watch credits in marked credits): the Next prompt's countdown called off.</summary>
	KeepWatching,

	/// <summary>The Next prompt ("Next episode in 8").</summary>
	Next,

	/// <summary>The Skip pill.</summary>
	Skip,

	/// <summary>The Skip pill's X.</summary>
	SkipX,

	/// <summary>Nixie 1.12.3 (the window stream): "Skip this every episode?"'s Yes (Save to Silo when it asks that).</summary>
	SuggestionYes,

	/// <summary>Its Not now.</summary>
	SuggestionNotNow,

	/// <summary>Its Never for this show (not when it asks about Silo).</summary>
	SuggestionNever,
}

/// <summary>Nixie 1.12.3 (the window hunt's W-M3): a gamepad's direction, from its D-pad or its left stick.</summary>
public enum PadDirection
{
	None,
	Up,
	Down,
	Left,
	Right,
}

/// <summary>Nixie 1.12.3 (the window hunt's W-M3): what a gamepad's press does on the player's bars (<see cref="PlayerKeyRouter.BarPad"/>).</summary>
public enum BarPadAction
{
	/// <summary>Not the bars': the press goes on to the prompts' rule and then the router.</summary>
	None,

	/// <summary>The bars show and the keyboard goes onto Play/Pause.</summary>
	ToBar,

	/// <summary>The keyboard moves to the nearest control of the player in <see cref="BarPadMove.Direction"/> (none there: it stays).</summary>
	Move,

	/// <summary>The focused control's own: A on a button presses it (WinUI hands A on as Space, which the router would make play and pause).</summary>
	ToElement,
}

/// <summary>Nixie 1.12.3: a gamepad's press on the bars.</summary>
public readonly record struct BarPadMove(BarPadAction Action, PadDirection Direction = PadDirection.None)
{
	public static BarPadMove None { get; } = new(BarPadAction.None);
}

/// <summary>Nixie 1.12.3: what a gamepad's press does around the prompts (<see cref="PlayerKeyRouter.PromptPad"/>).</summary>
public enum PromptPadAction
{
	/// <summary>Not the prompts': the press is what it was (the router's arrow, or Space).</summary>
	None,

	/// <summary>The keyboard onto the stop <see cref="PromptPadMove.Stop"/>, with its focus ring.</summary>
	Focus,

	/// <summary>The keyboard back on the player.</summary>
	ToPlayer,

	/// <summary>Handled, and nothing moves (no seek or volume from under a prompt).</summary>
	Stay,

	/// <summary>The stop <see cref="PromptPadMove.Stop"/> pressed, as a click.</summary>
	Press,
}

/// <summary>Nixie 1.12.3: a gamepad press's move around the prompts; <see cref="Stop"/> indexes the row (-1: none).</summary>
public readonly record struct PromptPadMove(PromptPadAction Action, int Stop = -1)
{
	public static PromptPadMove None { get; } = new(PromptPadAction.None);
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
	/// Whether the page asks at all: with Nixie's controls, and (1.26.1) on any loading screen, which is up before the controls
	/// are chosen (a Space right after a click on Play called the start off then). Not for mpv's own controls once its video shows.
	/// </summary>
	public static bool Listens(bool nixieControls, bool starting, bool startScreen) => nixieControls || (starting && startScreen);

	/// <summary>
	/// 1.26.1: whether the loading screen's Space rule is for this press. Not for a gamepad's A, which WinUI hands on as Space: it is the
	/// press of the focused Cancel, not play and pause (a held one still presses it once).
	/// </summary>
	public static bool LoadingRule(bool loading, int originalKey) => loading && originalKey != GamepadA;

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

		if (key == MpvControlsViewModel.Keys.GamepadX && focus == PlayerFocus.List)
		{
			// Nixie 1.22: a gamepad's X turns subtitles on or off (as C), but not from inside an open menu, a list or Cinematic's
			// panel: there a face button that changed the video behind the menu would be a surprise. It stays the focused
			// element's (which has no use for it), as in a text box or under a dialog, so a notice with the keyboard on it keeps its Undo
			return PlayerKeyDecision.Element;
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

	/// <summary>The left stick's directions (Windows.System.VirtualKey.GamepadLeftThumbstickUp and on).</summary>
	private const int StickUp = 0xD3, StickDown = 0xD4, StickRight = 0xD5, StickLeft = 0xD6;

	/// <summary>Nixie 1.12.3: a press of the left stick as the D-pad's (WinUI moves the focus with either); any other key as it is.</summary>
	public static int PadKey(int originalKey) => originalKey switch
	{
		StickUp => GamepadDPadUp,
		StickDown => GamepadDPadDown,
		StickLeft => GamepadDPadLeft,
		StickRight => GamepadDPadRight,
		_ => originalKey,
	};

	/// <summary>Nixie 1.12.3: the direction of a D-pad or left-stick press (<see cref="PadDirection.None"/> for any other key).</summary>
	public static PadDirection DirectionOf(int originalKey) => PadKey(originalKey) switch
	{
		GamepadDPadUp => PadDirection.Up,
		GamepadDPadDown => PadDirection.Down,
		GamepadDPadLeft => PadDirection.Left,
		GamepadDPadRight => PadDirection.Right,
		_ => PadDirection.None,
	};

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-M3): a gamepad on the player's bars, after the prompts' rule (<see cref="PromptsPad"/>). WinUI
	/// hands a D-pad press to the page as an arrow, so in 1.12.2 the D-pad seeked and changed the volume and never moved the keyboard:
	/// with a gamepad alone nothing on the bars but Play/Pause could be reached. Now, by the press's original key (the keyboard's own
	/// arrows stay the router's): from the player, any direction shows the bars and puts the keyboard on Play/Pause; on a button of the
	/// bars, the D-pad moves to the nearest control that way (Back above, the prompts, the More menu, Full screen...); on the seek bar,
	/// Up and Down move off it and Left and Right seek, as the arrows do there. A on a button presses that button (WinUI hands A on as
	/// Space, which the router makes play and pause). In a list, menu or text box the press is theirs. The shoulders seek and the
	/// triggers change the volume (<see cref="MpvControlsViewModel.ActionFor"/>).
	/// </summary>
	public static BarPadMove BarPad(int originalKey, PlayerFocus focus)
	{
		if (originalKey == GamepadA)
		{
			return focus == PlayerFocus.Button ? new BarPadMove(BarPadAction.ToElement) : BarPadMove.None;
		}

		var direction = DirectionOf(originalKey);
		if (direction == PadDirection.None)
		{
			return BarPadMove.None;
		}

		return focus switch
		{
			PlayerFocus.Player => new BarPadMove(BarPadAction.ToBar, direction),
			PlayerFocus.Button => new BarPadMove(BarPadAction.Move, direction),
			PlayerFocus.SeekBar when direction is PadDirection.Up or PadDirection.Down => new BarPadMove(BarPadAction.Move, direction),
			_ => BarPadMove.None,
		};
	}

	/// <summary>Nixie 1.12.3: "Skip this every episode?"'s buttons as they show (Never only when it is offered).</summary>
	public static IReadOnlyList<PromptStop> SuggestionRow(bool shown, bool never) =>
		!shown ? [] : never ? [PromptStop.SuggestionYes, PromptStop.SuggestionNotNow, PromptStop.SuggestionNever] : [PromptStop.SuggestionYes, PromptStop.SuggestionNotNow];

	/// <summary>
	/// Nixie 1.12.3 (the buttons stream's finding: a gamepad never reached "Skip this every episode?"): the prompts' rule
	/// (<see cref="PromptPad"/>) over two rows, the card above the prompts' row as drawn. Up from the player lands on the prompts' row as
	/// before, or on the card's Yes when only the card shows; Up from the prompts' row goes to the card's Yes; Down from the card goes to
	/// the prompts' row (its landing), or to the player when there is none; Left and Right move along the row the keyboard is on, and A
	/// presses its button. <paramref name="onCard"/>: <paramref name="at"/> indexes <paramref name="card"/> rather than
	/// <paramref name="pills"/> (when it is a stop). The result's OnCard says which row its stop indexes.
	/// </summary>
	public static (bool OnCard, PromptPadMove Move) PromptsPad(int originalKey, bool onCard, int at, IReadOnlyList<PromptStop> card, IReadOnlyList<PromptStop> pills, bool repeat = false)
	{
		var key = PadKey(originalKey);
		if (at < 0)
		{
			if (pills.Count > 0)
			{
				return (false, PromptPad(key, at, pills, repeat));
			}

			var move = PromptPad(key, at, card, repeat);
			// the card's landing is its Yes, never Never for this show
			return (true, move.Action == PromptPadAction.Focus ? new PromptPadMove(PromptPadAction.Focus, 0) : move);
		}

		if (!onCard)
		{
			return key == GamepadDPadUp && card.Count > 0
				? (true, new PromptPadMove(PromptPadAction.Focus, 0))
				: (false, PromptPad(key, at, pills, repeat));
		}

		return key == GamepadDPadDown && pills.Count > 0
			? (false, new PromptPadMove(PromptPadAction.Focus, PromptLanding(pills)))
			: (true, PromptPad(key, at, card, repeat));
	}

	/// <summary><see cref="PromptPad"/>'s place for the keyboard on the player itself (<see cref="PlayerFocus.Player"/>).</summary>
	public const int PromptPadPlayer = -1;

	/// <summary><see cref="PromptPad"/>'s place for the keyboard anywhere else: a button of the bars, the seek bar, a menu, a text box.</summary>
	public const int PromptPadElsewhere = -2;

	/// <summary>
	/// Nixie 1.12.3: the prompts' row as it shows, left to right as drawn (MpvPlayerControls' PillRow): Keep watching (or Watch
	/// credits) while the Next prompt counts down, the Next prompt, the Skip pill and its X.
	/// </summary>
	public static IReadOnlyList<PromptStop> PromptRow(bool keepWatching, bool next, bool skip)
	{
		var row = new List<PromptStop>(4);
		if (keepWatching)
		{
			row.Add(PromptStop.KeepWatching);
		}

		if (next)
		{
			row.Add(PromptStop.Next);
		}

		if (skip)
		{
			row.Add(PromptStop.Skip);
			row.Add(PromptStop.SkipX);
		}

		return row;
	}

	/// <summary>The stop the D-pad's Up from the player lands on: the prompt nearest the row's right edge, never an X.</summary>
	public static int PromptLanding(IReadOnlyList<PromptStop> row)
	{
		for (var i = row.Count - 1; i >= 0; i--)
		{
			if (row[i] != PromptStop.SkipX)
			{
				return i;
			}
		}

		return -1;
	}

	/// <summary>
	/// Nixie 1.12.3 (a gamepad and the prompts): WinUI hands the player a D-pad press as an arrow (its original key the D-pad's),
	/// so in the player the D-pad seeks and changes the volume, and never moved the keyboard: the Skip pill, its X, the Next prompt
	/// and Keep watching were out of a gamepad's reach. One rule for every prompt (the review's Minor 1: in 1.12.3's first cut only
	/// the Skip pill's): while any shows, Up from the player puts the keyboard on the row (<see cref="PromptLanding"/>: the
	/// prompt nearest its right edge); there Left and Right move along the row, stopping at its ends; Down goes back to the
	/// player; Up does nothing (no volume from under a prompt). A, which WinUI hands the player as Space (play and pause), presses
	/// the prompt the keyboard is on. The trade (docs/SHORTCUTS.md): while a prompt shows, the D-pad's Up is not the volume; the
	/// keyboard's Up arrow still is, and a prompt goes by itself. Everywhere else, and with no prompt, the D-pad and A are what
	/// they were. <paramref name="originalKey"/>: the event's original key, so the keyboard's own arrows and Space never take these
	/// moves. <paramref name="at"/>: the stop the keyboard is on (an index into <paramref name="row"/>), else
	/// <see cref="PromptPadPlayer"/> or <see cref="PromptPadElsewhere"/>. <paramref name="repeat"/>: the key was already down; a
	/// held A presses once (its repeats would send Next again before the next item came, and play the one after it).
	/// </summary>
	public static PromptPadMove PromptPad(int originalKey, int at, IReadOnlyList<PromptStop> row, bool repeat = false)
	{
		originalKey = PadKey(originalKey); // 1.12.3: the left stick as the D-pad
		if (row.Count == 0 || at < PromptPadPlayer || at >= row.Count)
		{
			return PromptPadMove.None;
		}

		if (originalKey == GamepadA)
		{
			return at < 0 ? PromptPadMove.None
				: repeat ? new PromptPadMove(PromptPadAction.Stay)
				: new PromptPadMove(PromptPadAction.Press, at);
		}

		if (originalKey is not (GamepadDPadUp or GamepadDPadDown or GamepadDPadLeft or GamepadDPadRight))
		{
			return PromptPadMove.None;
		}

		if (at == PromptPadPlayer)
		{
			return originalKey == GamepadDPadUp && PromptLanding(row) is >= 0 and var landing
				? new PromptPadMove(PromptPadAction.Focus, landing)
				: PromptPadMove.None;
		}

		return originalKey switch
		{
			GamepadDPadLeft when at > 0 => new PromptPadMove(PromptPadAction.Focus, at - 1),
			GamepadDPadRight when at < row.Count - 1 => new PromptPadMove(PromptPadAction.Focus, at + 1),
			GamepadDPadDown => new PromptPadMove(PromptPadAction.ToPlayer),
			_ => new PromptPadMove(PromptPadAction.Stay),
		};
	}

	/// <summary>
	/// The actions a held key repeats: the seeks, the volume, the speed steps and the subtitle timing's 0.1 s step go on while the
	/// key is held; everything else (a toggle, a jump, the next item) happens once per press. Nixie 1.22: the timing's 1 s step
	/// (Shift+Z, Shift+X) is once per press too: at the keyboard's repeat rate a held one would cross the whole 30 s in about a
	/// second, past anything the viewer could stop at. A held Z or X covers about 3 s a second.
	/// </summary>
	public static bool Repeats(MpvControlsAction action) => action is MpvControlsAction.SeekBack or MpvControlsAction.SeekForward
		or MpvControlsAction.SeekBackLong or MpvControlsAction.SeekForwardLong or MpvControlsAction.SeekBackFar or MpvControlsAction.SeekForwardFar
		or MpvControlsAction.VolumeUp or MpvControlsAction.VolumeDown or MpvControlsAction.SpeedDown or MpvControlsAction.SpeedUp
		or MpvControlsAction.SubtitleEarlier or MpvControlsAction.SubtitleLater;
}
