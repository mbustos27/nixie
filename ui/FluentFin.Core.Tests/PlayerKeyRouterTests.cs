using FluentFin.Core.Mpv;
using FluentFin.Core.Shortcuts;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.3.1: the player's one key router (<see cref="PlayerKeyRouter"/>, docs/SHORTCUTS.md "How the player's keys are
/// routed"), as a matrix: every documented key with its modifiers, against every kind of focus, the player's state and an
/// open panel, from one table (<see cref="Table"/>) that mirrors the Player keys table of SHORTCUTS.md and is checked against
/// the shortcut sheet's catalog. The user's report (2026-11-18): after a click, or after unpausing, the keys did nothing
/// until the overlay hid; Space opened a menu again or left full screen while a button had the focus.
/// </summary>
public sealed class PlayerKeyRouterTests
{
	private const int Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Space = 0x20, Enter = 0x0D, Escape = 0x1B, Home = 0x24;
	private const int End = 0x23, PageUp = 0x21, PageDown = 0x22, Tab = 0x09, BrowserBack = 0xA6, A = 0x41;
	private const int GamepadX = 0xC5; // VK_GAMEPAD_X

	/// <summary>One documented key (or a key the router must leave alone): its label in SHORTCUTS.md, the chord, what it does.</summary>
	public sealed record Row(string Label, int Key, bool Control, bool Shift, bool Alt, MpvControlsAction? Action)
	{
		public override string ToString() => $"{(Control ? "Ctrl+" : "")}{(Shift ? "Shift+" : "")}{(Alt ? "Alt+" : "")}{Label}";
	}

	private static Row R(string label, int key, MpvControlsAction? action, bool control = false, bool shift = false, bool alt = false) =>
		new(label, key, control, shift, alt, action);

	/// <summary>
	/// The player keys of docs/SHORTCUTS.md, line by line, and what each does; then the keys that are not the player's (the
	/// router hands them to the focused element or to the window).
	/// </summary>
	public static readonly IReadOnlyList<Row> Table =
	[
		// Space, K: play / pause
		R("Space", Space, MpvControlsAction.TogglePause),
		R("K", MpvControlsViewModel.Keys.K, MpvControlsAction.TogglePause),
		// Left, Right: 5 s
		R("Left", Left, MpvControlsAction.SeekBack),
		R("Right", Right, MpvControlsAction.SeekForward),
		// J, Ctrl+Left: 10 s back; L, Ctrl+Right: 10 s forward
		R("J", MpvControlsViewModel.Keys.J, MpvControlsAction.SeekBackLong),
		R("Left", Left, MpvControlsAction.SeekBackLong, control: true),
		R("L", MpvControlsViewModel.Keys.L, MpvControlsAction.SeekForwardLong),
		R("Right", Right, MpvControlsAction.SeekForwardLong, control: true),
		// Shift+Right, Shift+Left: 30 s
		R("Right", Right, MpvControlsAction.SeekForwardFar, shift: true),
		R("Left", Left, MpvControlsAction.SeekBackFar, shift: true),
		// 0 to 9 (also the number pad): tenths
		R("0", 0x30, MpvControlsAction.Percent0),
		R("5", 0x35, MpvControlsAction.Percent5),
		R("9", 0x39, MpvControlsAction.Percent9),
		R("Numpad 3", 0x63, MpvControlsAction.Percent3),
		// Home: the start
		R("Home", Home, MpvControlsAction.SeekStart),
		// S: skip
		R("S", MpvControlsViewModel.Keys.S, MpvControlsAction.SkipSegment),
		// 1.6 skip: Shift+S, skip a part in every episode (the mark sheet)
		R("Shift+S", MpvControlsViewModel.Keys.S, MpvControlsAction.MarkSkipPart, shift: true),
		// Shift+N, Shift+P, media keys
		R("N", MpvControlsViewModel.Keys.N, MpvControlsAction.Next, shift: true),
		R("P", MpvControlsViewModel.Keys.P, MpvControlsAction.Previous, shift: true),
		R("Mini player", MpvControlsViewModel.Keys.P, MpvControlsAction.ToggleMiniPlayer),
		R("T", MpvControlsViewModel.Keys.T, MpvControlsAction.CycleMiniSize),
		R("Plus", MpvControlsViewModel.Keys.OemPlus, MpvControlsAction.MiniSizeUp, control: true),
		R("Minus", MpvControlsViewModel.Keys.OemMinus, MpvControlsAction.MiniSizeDown, control: true),
		R("Media next",MpvControlsViewModel.Keys.MediaNext, MpvControlsAction.Next),
		R("Media previous", MpvControlsViewModel.Keys.MediaPrevious, MpvControlsAction.Previous),
		R("Media play/pause", MpvControlsViewModel.Keys.MediaPlayPause, MpvControlsAction.TogglePause),
		// [ ] Backspace: speed
		R("[", MpvControlsViewModel.Keys.OpenBracket, MpvControlsAction.SpeedDown),
		R("]", MpvControlsViewModel.Keys.CloseBracket, MpvControlsAction.SpeedUp),
		R("Backspace", MpvControlsViewModel.Keys.Back, MpvControlsAction.SpeedNormal),
		// Up, Down: volume; M: mute
		R("Up", Up, MpvControlsAction.VolumeUp),
		R("Down", Down, MpvControlsAction.VolumeDown),
		R("M", MpvControlsViewModel.Keys.M, MpvControlsAction.ToggleMute),
		// C, V, B: tracks; Z, X: subtitle delay
		R("C", MpvControlsViewModel.Keys.C, MpvControlsAction.ToggleSubtitles),
		// 1.22: a gamepad's X is C (not in a list or menu: Expected)
		R("X on a gamepad", GamepadX, MpvControlsAction.ToggleSubtitles),
		R("V", MpvControlsViewModel.Keys.V, MpvControlsAction.CycleSubtitles),
		R("B", MpvControlsViewModel.Keys.B, MpvControlsAction.CycleAudio),
		R("Z", MpvControlsViewModel.Keys.Z, MpvControlsAction.SubtitleEarlier),
		R("X", MpvControlsViewModel.Keys.X, MpvControlsAction.SubtitleLater),
		// 1.22: with Shift, a whole second
		R("Z", MpvControlsViewModel.Keys.Z, MpvControlsAction.SubtitleEarlierSecond, shift: true),
		R("X", MpvControlsViewModel.Keys.X, MpvControlsAction.SubtitleLaterSecond, shift: true),
		// 1.6 player: I, the Playback stats
		R("I", MpvControlsViewModel.Keys.I, MpvControlsAction.TogglePlaybackStats),
		// F, F11, Alt+Enter: full screen
		R("F", MpvControlsViewModel.Keys.F, MpvControlsAction.ToggleFullScreen),
		R("F11", MpvControlsViewModel.Keys.F11, MpvControlsAction.ToggleFullScreen),
		R("Enter", Enter, MpvControlsAction.ToggleFullScreen, alt: true),
		// not the player's: Escape (the page's accelerator), Enter (presses the focused button), Tab (moves the focus), the Back
		// key (a global key, the window's), End and Page Up/Down (no player key), a letter with no key, a player key with a
		// modifier it does not take
		R("Esc", Escape, null),
		R("Enter", Enter, null),
		R("Tab", Tab, null),
		R("Back key", BrowserBack, null),
		R("End", End, null),
		R("Page Up", PageUp, null),
		R("Page Down", PageDown, null),
		R("A", A, null),
		R("Space", Space, null, control: true),
		R("Left", Left, null, control: true, shift: true),
		R("Left", Left, null, alt: true),
		R("M", MpvControlsViewModel.Keys.M, null, control: true),
	];

	/// <summary>What has the keyboard, as the user would describe it; the router's kind for each (<see cref="KindOf"/>).</summary>
	public enum Focus
	{
		/// <summary>The video (the player itself): where the keyboard is after playback starts, the bars hide or a click.</summary>
		Video,
		/// <summary>Nothing at all (the focused element went away).</summary>
		Nothing,
		/// <summary>The title bar, outside the player (in a window).</summary>
		TitleBar,
		/// <summary>A bar button (play/pause, volume, tracks, Next, Previous, speed, full screen) the mouse clicked: no claim.</summary>
		ClickedButton,
		/// <summary>A bar button the keyboard is on (Tab, or a menu that closed gave it back).</summary>
		KeyboardButton,
		/// <summary>The seek bar, focused by Tab or by a click.</summary>
		SeekBar,
		/// <summary>A tab or an item of a theme's player panel (Cinematic's tabs, its lists), the panel open.</summary>
		PanelItem,
		/// <summary>An item of an open menu or flyout (the speed menu, the tracks panel's choices).</summary>
		MenuItem,
		/// <summary>A text box.</summary>
		TextBox,
	}

	public enum State { Playing, Paused, Loading }

	private static PlayerFocus KindOf(Focus focus) => focus switch
	{
		Focus.KeyboardButton => PlayerFocus.Button,
		Focus.SeekBar => PlayerFocus.SeekBar,
		Focus.PanelItem or Focus.MenuItem => PlayerFocus.List,
		Focus.TextBox => PlayerFocus.TextInput,
		_ => PlayerFocus.Player,
	};

	/// <summary>
	/// The rules, as SHORTCUTS.md states them: nothing is the player's before the video shows or in a text box; Escape is the
	/// page's; in a list or menu its own keys (the arrows, Home, End, Page Up/Down, Space, Enter) are its; on the seek bar End
	/// and Page Up/Down do nothing; everything else in the table does its action, whatever has the focus, playing or paused.
	/// </summary>
	private static PlayerKeyDecision Expected(Row row, Focus focus, State state)
	{
		var listKey = row.Key is Left or Right or Up or Down or Home or End or PageUp or PageDown or Space or Enter && !(row.Alt && row.Key == Enter);
		if (state == State.Loading || focus == Focus.TextBox || row.Key == Escape)
		{
			return PlayerKeyDecision.Element;
		}

		// 1.22: a gamepad's X (subtitles on or off) does nothing from inside a menu, a list or Cinematic's panel
		if (focus is Focus.PanelItem or Focus.MenuItem && (listKey || row.Key == GamepadX))
		{
			return PlayerKeyDecision.Element;
		}

		if (focus == Focus.SeekBar && row.Key is End or PageUp or PageDown && !row.Alt)
		{
			return PlayerKeyDecision.Swallow;
		}

		return row.Action is { } action ? new PlayerKeyDecision(PlayerKeyRoute.Player, action) : PlayerKeyDecision.Element;
	}

	public static TheoryData<Row, Focus, State, bool> Matrix()
	{
		var data = new TheoryData<Row, Focus, State, bool>();
		foreach (var row in Table)
		{
			foreach (var focus in Enum.GetValues<Focus>())
			{
				foreach (var state in Enum.GetValues<State>())
				{
					// a panel open over the video with the keyboard elsewhere changes nothing: the focus decides
					foreach (var panelOpen in new[] { false, true })
					{
						if (panelOpen && focus is Focus.PanelItem or Focus.MenuItem)
						{
							continue;
						}

						data.Add(row, focus, state, panelOpen || focus is Focus.PanelItem or Focus.MenuItem);
					}
				}
			}
		}

		return data;
	}

	[Theory]
	[MemberData(nameof(Matrix))]
	public void EveryKey_EveryFocus_EveryState(Row row, Focus focus, State state, bool panelOpen)
	{
		_ = panelOpen;
		var decision = PlayerKeyRouter.Route(row.Key, row.Control, row.Shift, row.Alt, repeat: false, videoShown: state != State.Loading, KindOf(focus));
		Assert.Equal(Expected(row, focus, state), decision);
	}

	// ---- the table is SHORTCUTS.md's and the sheet's ---------------------------------------------------------------------

	[Fact]
	public void TheTable_SaysWhatTheKeyMapSays()
	{
		foreach (var row in Table)
		{
			Assert.True(row.Action == MpvControlsViewModel.ActionFor(row.Key, row.Control, row.Shift, row.Alt) || row.Key == Escape,
				$"{row}: the table says {row.Action}, the map {MpvControlsViewModel.ActionFor(row.Key, row.Control, row.Shift, row.Alt)}");
		}
	}

	[Fact]
	public void EveryPlayerKeyOfTheSheet_IsInTheTable()
	{
		var chords = Table.Where(r => r.Action is not null).Select(r => new ShortcutChord(r.Key, r.Control, r.Shift, r.Alt)).ToHashSet();
		foreach (var entry in ShortcutCatalog.Sections.SelectMany(s => s.Entries).Where(e => e.Scope == ShortcutScope.Player))
		{
			foreach (var chord in entry.Chords.Where(c => c.Key != Escape))
			{
				// the digits: 0, 5 and 9 stand for the row (the sheet lists 0, 9 and the number pad's 0)
				var digit = chord.Key is >= 0x30 and <= 0x39 or >= 0x60 and <= 0x69;
				Assert.True(digit || chords.Contains(chord), $"{entry.Keys}: {chord} is in the matrix's table");
			}
		}
	}

	[Fact]
	public void TheTablesLabels_AreTheDocsPlayerKeys()
	{
		var docs = File.ReadAllText(Path.Combine(RepoRoot, "..", "docs", "SHORTCUTS.md"));
		var player = docs[docs.IndexOf("## Player keys", StringComparison.Ordinal)..docs.IndexOf("## Rules", StringComparison.Ordinal)];
		foreach (var row in Table.Where(r => r.Action is not null))
		{
			var label = row.Label switch
			{
				"Numpad 3" => "number pad",
				"5" => "0 to 9",
				"9" => "0 to 9",
				"0" => "0 to 9",
				"N" or "P" => $"Shift+{row.Label}",
				"Media next" or "Media previous" or "Media play/pause" => "media keys",
				_ => row.Label,
			};
			Assert.Contains(label, player);
		}

		// and the routing rules are written down
		Assert.Contains("## How the player's keys are routed", docs);
	}

	// ---- the user's report, one fact each -----------------------------------------------------------------------------------

	[Fact]
	public void Space_OnAButtonTheKeyboardIsOn_PlaysAndPauses()
	{
		// 1.3.0: a focused button kept Space, so after the volume menu closed (the focus back on its button) Space opened it
		// again, and with the focus on Full screen it left full screen; while paused the bars never hid, so it stayed so
		Assert.Equal(new PlayerKeyDecision(PlayerKeyRoute.Player, MpvControlsAction.TogglePause),
			PlayerKeyRouter.Route(Space, false, false, false, false, true, PlayerFocus.Button));
		// Enter still presses it (the keyboard's way to use a button)
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(Enter, false, false, false, false, true, PlayerFocus.Button));
	}

	[Theory]
	[InlineData(Space, MpvControlsAction.TogglePause)]
	[InlineData(Left, MpvControlsAction.SeekBack)]
	[InlineData(Right, MpvControlsAction.SeekForward)]
	[InlineData(Up, MpvControlsAction.VolumeUp)]
	[InlineData(Down, MpvControlsAction.VolumeDown)]
	[InlineData(0x46, MpvControlsAction.ToggleFullScreen)]
	[InlineData(0x4D, MpvControlsAction.ToggleMute)]
	public void AfterAClick_TheKeysWork_WhereverTheFocusWas(int key, MpvControlsAction action)
	{
		foreach (var focus in new[] { PlayerFocus.Player, PlayerFocus.Button, PlayerFocus.SeekBar })
		{
			Assert.Equal(new PlayerKeyDecision(PlayerKeyRoute.Player, action), PlayerKeyRouter.Route(key, false, false, false, false, true, focus));
		}
	}

	[Theory]
	[InlineData(Left)]
	[InlineData(Right)]
	[InlineData(Up)]
	[InlineData(Down)]
	[InlineData(Home)]
	[InlineData(End)]
	[InlineData(Space)]
	[InlineData(Enter)]
	public void InAListOrMenu_ItsOwnKeysAreItsOwn(int key)
	{
		// Cinematic's tabs moved with Left/Right only once the page stopped taking the arrows first (1.3.0 seeked instead)
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(key, false, false, false, false, true, PlayerFocus.List));
		// with a modifier too (Shift+Left in a list is the list's)
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(key, false, true, false, false, true, PlayerFocus.List));
	}

	[Fact]
	public void InAList_TheOtherPlayerKeysStillWork()
	{
		Assert.Equal(MpvControlsAction.ToggleFullScreen, PlayerKeyRouter.Route(0x46, false, false, false, false, true, PlayerFocus.List).Action);
		Assert.Equal(MpvControlsAction.ToggleFullScreen, PlayerKeyRouter.Route(Enter, false, false, true, false, true, PlayerFocus.List).Action);
		Assert.Equal(MpvControlsAction.ToggleMute, PlayerKeyRouter.Route(0x4D, false, false, false, false, true, PlayerFocus.List).Action);
	}

	// ---- held keys --------------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(0x46, false, false, false)]   // F
	[InlineData(0x7A, false, false, false)]   // F11
	[InlineData(Enter, false, false, true)]   // Alt+Enter
	[InlineData(Space, false, false, false)]
	[InlineData(0x4B, false, false, false)]   // K
	[InlineData(0x4D, false, false, false)]   // M
	[InlineData(0x4E, false, true, false)]    // Shift+N
	[InlineData(0x50, false, true, false)]    // Shift+P
	[InlineData(0x53, false, false, false)]   // S
	[InlineData(0x43, false, false, false)]   // C
	[InlineData(0xC5, false, false, false)]   // X on a gamepad (1.22): subtitles once, however long it is held
	[InlineData(0x35, false, false, false)]   // 5
	[InlineData(Home, false, false, false)]
	public void AHeldToggle_DoesItsJobOnce(int key, bool control, bool shift, bool alt)
	{
		Assert.Equal(PlayerKeyRoute.Player, PlayerKeyRouter.Route(key, control, shift, alt, repeat: false, true, PlayerFocus.Player).Route);
		Assert.Equal(PlayerKeyDecision.Swallow, PlayerKeyRouter.Route(key, control, shift, alt, repeat: true, true, PlayerFocus.Player));
	}

	/// <summary>
	/// Nixie 1.12.2: with Nixie's controls the loading screen stays over the video until the item plays, its Cancel with the
	/// keyboard. The Enter held from the film's Play repeats onto that Cancel: the first press is the button's, a held one
	/// does nothing (it called the start off).
	/// </summary>
	[Theory]
	[InlineData(Enter, false)]
	[InlineData(Space, false)]
	[InlineData(Enter, true)]
	[InlineData(Space, true)]
	public void OnTheLoadingScreen_AHeldEnterOrSpace_DoesNotPressCancelAgain(int key, bool loading)
	{
		Assert.Equal(PlayerKeyDecision.Swallow, PlayerKeyRouter.Route(key, false, false, false, repeat: true, videoShown: false, PlayerFocus.Button, loading));
		Assert.Equal(PlayerKeyDecision.Swallow, PlayerKeyRouter.Route(key, false, false, false, repeat: true, videoShown: false, PlayerFocus.Player, loading));
		// under a dialog, and in the title bar (outside the page: a list's kind), the key stays the focused element's
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(key, false, false, false, repeat: true, videoShown: false, PlayerFocus.Modal, loading));
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(key, false, false, false, repeat: true, videoShown: false, PlayerFocus.List, loading));
		// the other keys on the loading screen are still the focused element's, as before
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(Left, false, false, false, repeat: true, videoShown: false, PlayerFocus.Button, loading));
	}

	/// <summary>
	/// Nixie 1.12.2 (the review's Minor 4): the loading screen stays longer (until the item plays), and Space, the player's play
	/// and pause, pressed its Cancel: a viewer who meant to pause was sent back. There Space does nothing; Enter still presses
	/// Cancel (Escape and the Back keys cancel too, the page's). On an error's screen (Go back) Space presses it, as any button.
	/// </summary>
	[Fact]
	public void OnTheLoadingScreen_SpaceIsNotCancel_EnterStillIs()
	{
		Assert.Equal(PlayerKeyDecision.Swallow, PlayerKeyRouter.Route(Space, false, false, false, repeat: false, videoShown: false, PlayerFocus.Button, loading: true));
		Assert.Equal(PlayerKeyDecision.Swallow, PlayerKeyRouter.Route(Space, false, true, false, repeat: false, videoShown: false, PlayerFocus.Button, loading: true));
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(Enter, false, false, false, repeat: false, videoShown: false, PlayerFocus.Button, loading: true));
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(Escape, false, false, false, repeat: false, videoShown: false, PlayerFocus.Button, loading: true));
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(Space, false, false, false, repeat: false, videoShown: false, PlayerFocus.Button, loading: false));
		// once the video shows, Space is play and pause again
		Assert.Equal(MpvControlsAction.TogglePause, PlayerKeyRouter.Route(Space, false, false, false, repeat: false, videoShown: true, PlayerFocus.Button, loading: false).Action);
	}

	[Theory]
	[InlineData(Left, false, false)]
	[InlineData(Right, true, false)]
	[InlineData(Right, false, true)]
	[InlineData(Up, false, false)]
	[InlineData(Down, false, false)]
	[InlineData(0x4A, false, false)]   // J
	[InlineData(0xDD, false, false)]   // ]
	[InlineData(0x58, false, false)]   // X
	public void AHeldSeekOrVolume_KeepsGoing(int key, bool control, bool shift)
	{
		var decision = PlayerKeyRouter.Route(key, control, shift, false, repeat: true, true, PlayerFocus.Player);
		Assert.Equal(PlayerKeyRoute.Player, decision.Route);
		Assert.True(PlayerKeyRouter.Repeats(decision.Action!.Value));
	}

	/// <summary>
	/// Nixie 1.4.0 (the bug hunt's m1): a dialog over the player (F1's shortcut sheet): every key is the dialog's, the player
	/// underneath changes nothing; in 1.3.1 F, M, 5, K and Shift+N acted under the sheet.
	/// </summary>
	[Fact]
	public void UnderADialog_NoKeyIsThePlayers()
	{
		foreach (var row in Table)
		{
			foreach (var repeat in new[] { false, true })
			{
				var decision = PlayerKeyRouter.Route(row.Key, row.Control, row.Shift, row.Alt, repeat, videoShown: true, PlayerFocus.Modal);
				Assert.True(decision.Route == PlayerKeyRoute.Element, $"{row}: {decision.Route}");
			}
		}
	}

	/// <summary>
	/// Nixie 1.12.3 (a gamepad and the player's prompts): WinUI hands the player the D-pad as the arrows (seek, volume), so the
	/// prompts were out of a gamepad's reach. One rule for every prompt (the review's Minor 1: the first cut reached only the Skip
	/// pill, so Next and Keep watching were still out of reach): while any shows, the D-pad's Up from the player puts the keyboard
	/// on the prompt nearest the row's right edge (never the X), Left and Right move along the row and stop at its ends, Down goes
	/// back, A presses; by the original key only, so the keyboard's arrows still seek and change the volume; with no prompt, or
	/// from a button, the seek bar or a list, the D-pad is what it was.
	/// </summary>
	[Fact]
	public void The_DPad_reaches_every_prompt_by_one_rule_while_any_shows()
	{
		const int DPadUp = 0xCB, DPadDown = 0xCC, DPadLeft = 0xCD, DPadRight = 0xCE, GamepadA = 0xC3, GamepadB = 0xC4;
		const int Player = PlayerKeyRouter.PromptPadPlayer, Elsewhere = PlayerKeyRouter.PromptPadElsewhere;
		static PromptPadMove To(int stop) => new(PromptPadAction.Focus, stop);
		static PromptPadMove Press(int stop) => new(PromptPadAction.Press, stop);
		var toPlayer = new PromptPadMove(PromptPadAction.ToPlayer);
		var stay = new PromptPadMove(PromptPadAction.Stay);

		// the row as drawn, left to right
		Assert.Empty(PlayerKeyRouter.PromptRow(keepWatching: false, next: false, skip: false));
		Assert.Equal([PromptStop.Skip, PromptStop.SkipX], PlayerKeyRouter.PromptRow(keepWatching: false, next: false, skip: true));
		Assert.Equal([PromptStop.Next], PlayerKeyRouter.PromptRow(keepWatching: false, next: true, skip: false));
		Assert.Equal([PromptStop.KeepWatching, PromptStop.Next], PlayerKeyRouter.PromptRow(keepWatching: true, next: true, skip: false));
		Assert.Equal([PromptStop.KeepWatching, PromptStop.Next, PromptStop.Skip, PromptStop.SkipX], PlayerKeyRouter.PromptRow(keepWatching: true, next: true, skip: true));

		// the Skip pill alone: Up onto the pill (not its X); the rest of the D-pad from the player stays the arrows
		var skip = PlayerKeyRouter.PromptRow(keepWatching: false, next: false, skip: true);
		Assert.Equal(To(0), PlayerKeyRouter.PromptPad(DPadUp, Player, skip));
		foreach (var key in new[] { DPadDown, DPadLeft, DPadRight, GamepadA })
		{
			Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptPad(key, Player, skip));
		}

		// on the pill: Right to the X, Down back; Up and Left do nothing (no seek or volume from under it)
		Assert.Equal(To(1), PlayerKeyRouter.PromptPad(DPadRight, 0, skip));
		Assert.Equal(toPlayer, PlayerKeyRouter.PromptPad(DPadDown, 0, skip));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadUp, 0, skip));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadLeft, 0, skip));
		// on the X: Left back to the pill, Down back to the player, Right and Up stay
		Assert.Equal(To(0), PlayerKeyRouter.PromptPad(DPadLeft, 1, skip));
		Assert.Equal(toPlayer, PlayerKeyRouter.PromptPad(DPadDown, 1, skip));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadRight, 1, skip));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadUp, 1, skip));
		// A (WinUI's Space: play and pause) presses the one the keyboard is on
		Assert.Equal(Press(0), PlayerKeyRouter.PromptPad(GamepadA, 0, skip));
		Assert.Equal(Press(1), PlayerKeyRouter.PromptPad(GamepadA, 1, skip));

		// the Next prompt counting down, Keep watching beside it: Up lands on Next, Left reaches Keep watching and stops there
		var next = PlayerKeyRouter.PromptRow(keepWatching: true, next: true, skip: false);
		Assert.Equal(To(1), PlayerKeyRouter.PromptPad(DPadUp, Player, next));
		Assert.Equal(To(0), PlayerKeyRouter.PromptPad(DPadLeft, 1, next));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadLeft, 0, next));
		Assert.Equal(To(1), PlayerKeyRouter.PromptPad(DPadRight, 0, next));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadRight, 1, next));
		Assert.Equal(toPlayer, PlayerKeyRouter.PromptPad(DPadDown, 0, next));
		Assert.Equal(toPlayer, PlayerKeyRouter.PromptPad(DPadDown, 1, next));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadUp, 1, next));
		Assert.Equal(Press(0), PlayerKeyRouter.PromptPad(GamepadA, 0, next));
		Assert.Equal(Press(1), PlayerKeyRouter.PromptPad(GamepadA, 1, next));
		// a held A presses once: its repeats on Next would send Next again before the next item came (and play the one after)
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(GamepadA, 1, next, repeat: true));
		Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptPad(GamepadA, Player, next, repeat: true));
		Assert.Equal(To(0), PlayerKeyRouter.PromptPad(DPadLeft, 1, next, repeat: true));
		// Keep watching pressed, the Next prompt stays alone: Up reaches it
		Assert.Equal(To(0), PlayerKeyRouter.PromptPad(DPadUp, Player, PlayerKeyRouter.PromptRow(keepWatching: false, next: true, skip: false)));

		// all four at once: Up lands on Skip (nearest the right edge, not its X); the row runs through, ends to ends
		var all = PlayerKeyRouter.PromptRow(keepWatching: true, next: true, skip: true);
		Assert.Equal(2, PlayerKeyRouter.PromptLanding(all));
		Assert.Equal(To(2), PlayerKeyRouter.PromptPad(DPadUp, Player, all));
		Assert.Equal(To(1), PlayerKeyRouter.PromptPad(DPadLeft, 2, all));
		Assert.Equal(To(3), PlayerKeyRouter.PromptPad(DPadRight, 2, all));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadRight, 3, all));
		Assert.Equal(stay, PlayerKeyRouter.PromptPad(DPadLeft, 0, all));

		foreach (var key in new[] { DPadUp, DPadDown, DPadLeft, DPadRight, GamepadA })
		{
			// no prompt: what it was, from anywhere
			foreach (var at in new[] { Player, Elsewhere, 0 })
			{
				Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptPad(key, at, []));
			}

			// from a button of the bars, the seek bar or a list: what it was
			Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptPad(key, Elsewhere, all));
		}

		// the keyboard's arrows, Space and Enter (their original key is theirs) and B (the page's) are never these moves
		foreach (var key in new[] { Left, Right, Up, Down, Space, Enter, Escape, Tab, GamepadB })
		{
			foreach (var at in new[] { Player, Elsewhere, 0, 1, 2, 3 })
			{
				Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptPad(key, at, all));
			}
		}

		// the page asks with the event's original key, before the router, and the view builds the row from what shows
		var keys = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerKeys.cs"));
		var ask = keys.IndexOf("view.MovePromptByPad((int)e.OriginalKey, focus, e.KeyStatus.WasKeyDown)", StringComparison.Ordinal);
		Assert.True(ask > 0);
		Assert.True(ask < keys.IndexOf("var decision = Decide(", StringComparison.Ordinal));
		var controls = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerControls.xaml.cs"));
		Assert.Contains("PlayerKeyRouter.PromptRow(controls.IsCountingDown, controls.IsNextPromptVisible, controls.IsSkipVisible)", controls);
		// Nixie 1.12.3 (the window stream): the card above it is a second row, by the same rule (PromptsPad)
		Assert.Contains("PlayerKeyRouter.SuggestionRow(controls.IsSuggestionVisible, controls.IsNeverOffered)", controls);
		Assert.Contains("PlayerKeyRouter.PromptsPad(originalKey, onCard, at, card, pills, repeat)", controls);
	}

	/// <summary>
	/// Nixie 1.12.3 (the buttons stream's finding): a gamepad never reached "Skip this every episode?", the card above the prompts.
	/// It is a second row by the prompts' rule: Up from the player lands on the prompts as before, or on the card's Yes when only the
	/// card shows (never on Never for this show); Up from the prompts goes up to the card's Yes; Down from the card comes back to the
	/// prompts' landing, or to the player with none; Left and Right stay on the row; A presses; a held A presses once.
	/// </summary>
	[Fact]
	public void The_DPad_reaches_skip_this_every_episode_above_the_prompts()
	{
		const int DPadUp = 0xCB, DPadDown = 0xCC, DPadLeft = 0xCD, DPadRight = 0xCE, GamepadA = 0xC3, StickUp = 0xD3;
		const int Player = PlayerKeyRouter.PromptPadPlayer, Elsewhere = PlayerKeyRouter.PromptPadElsewhere;
		static PromptPadMove To(int stop) => new(PromptPadAction.Focus, stop);
		var stay = new PromptPadMove(PromptPadAction.Stay);

		Assert.Empty(PlayerKeyRouter.SuggestionRow(shown: false, never: true));
		Assert.Equal([PromptStop.SuggestionYes, PromptStop.SuggestionNotNow], PlayerKeyRouter.SuggestionRow(shown: true, never: false));
		Assert.Equal([PromptStop.SuggestionYes, PromptStop.SuggestionNotNow, PromptStop.SuggestionNever], PlayerKeyRouter.SuggestionRow(shown: true, never: true));

		var card = PlayerKeyRouter.SuggestionRow(shown: true, never: true);
		var none = PlayerKeyRouter.PromptRow(keepWatching: false, next: false, skip: false);
		var skip = PlayerKeyRouter.PromptRow(keepWatching: false, next: false, skip: true);

		// the card alone (the Skip pill gone after Escape twice): Up and the stick's Up land on Yes, not Never
		Assert.Equal((true, To(0)), PlayerKeyRouter.PromptsPad(DPadUp, false, Player, card, none));
		Assert.Equal((true, To(0)), PlayerKeyRouter.PromptsPad(StickUp, false, Player, card, none));
		// along it and stopping at its ends; Down back to the player; A presses, once when held
		Assert.Equal((true, To(1)), PlayerKeyRouter.PromptsPad(DPadRight, true, 0, card, none));
		Assert.Equal((true, To(2)), PlayerKeyRouter.PromptsPad(DPadRight, true, 1, card, none));
		Assert.Equal((true, stay), PlayerKeyRouter.PromptsPad(DPadRight, true, 2, card, none));
		Assert.Equal((true, stay), PlayerKeyRouter.PromptsPad(DPadLeft, true, 0, card, none));
		Assert.Equal((true, new PromptPadMove(PromptPadAction.ToPlayer)), PlayerKeyRouter.PromptsPad(DPadDown, true, 1, card, none));
		Assert.Equal((true, new PromptPadMove(PromptPadAction.Press, 1)), PlayerKeyRouter.PromptsPad(GamepadA, true, 1, card, none));
		Assert.Equal((true, stay), PlayerKeyRouter.PromptsPad(GamepadA, true, 1, card, none, repeat: true));

		// both: Up from the player lands on the prompts as before; Up from them goes up to the card; Down from the card comes back
		Assert.Equal((false, To(0)), PlayerKeyRouter.PromptsPad(DPadUp, false, Player, card, skip));
		Assert.Equal((true, To(0)), PlayerKeyRouter.PromptsPad(DPadUp, false, 0, card, skip));
		Assert.Equal((true, To(0)), PlayerKeyRouter.PromptsPad(DPadUp, false, 1, card, skip));
		Assert.Equal((false, To(0)), PlayerKeyRouter.PromptsPad(DPadDown, true, 2, card, skip));
		// with no card, Up on the prompts does nothing, as before
		Assert.Equal((false, stay), PlayerKeyRouter.PromptsPad(DPadUp, false, 0, [], skip));

		// from a bar's button, the seek bar or a list: not the prompts' (the bars' rule has it)
		foreach (var key in new[] { DPadUp, DPadDown, DPadLeft, DPadRight, GamepadA })
		{
			Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptsPad(key, false, Elsewhere, card, skip).Move);
			Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptsPad(key, false, Player, [], []).Move);
		}
	}

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-M3): a gamepad alone reached nothing on the bars but Play/Pause (WinUI hands the D-pad to the
	/// page as the arrows, which seek and change the volume). By the press's original key: from the player any direction shows the bars
	/// and puts the keyboard on Play/Pause; on a button it moves along them; on the seek bar Up and Down move off it and Left and Right
	/// stay the seek; A on a button is the button's own press. The keyboard's arrows and Space are never these moves.
	/// </summary>
	[Fact]
	public void The_DPad_moves_along_the_bars()
	{
		const int DPadUp = 0xCB, DPadDown = 0xCC, DPadLeft = 0xCD, DPadRight = 0xCE, GamepadA = 0xC3, GamepadB = 0xC4;
		const int StickUp = 0xD3, StickDown = 0xD4, StickRight = 0xD5, StickLeft = 0xD6;

		Assert.Equal(DPadUp, PlayerKeyRouter.PadKey(StickUp));
		Assert.Equal(DPadDown, PlayerKeyRouter.PadKey(StickDown));
		Assert.Equal(DPadLeft, PlayerKeyRouter.PadKey(StickLeft));
		Assert.Equal(DPadRight, PlayerKeyRouter.PadKey(StickRight));
		Assert.Equal(GamepadA, PlayerKeyRouter.PadKey(GamepadA));
		Assert.Equal(PadDirection.Left, PlayerKeyRouter.DirectionOf(StickLeft));
		Assert.Equal(PadDirection.None, PlayerKeyRouter.DirectionOf(Left));

		var pads = new[] { (DPadUp, PadDirection.Up), (DPadDown, PadDirection.Down), (DPadLeft, PadDirection.Left), (DPadRight, PadDirection.Right), (StickRight, PadDirection.Right) };
		foreach (var (key, direction) in pads)
		{
			Assert.Equal(new BarPadMove(BarPadAction.ToBar, direction), PlayerKeyRouter.BarPad(key, PlayerFocus.Player));
			Assert.Equal(new BarPadMove(BarPadAction.Move, direction), PlayerKeyRouter.BarPad(key, PlayerFocus.Button));
			Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(key, PlayerFocus.List));
			Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(key, PlayerFocus.TextInput));
			Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(key, PlayerFocus.Modal));
		}

		// the seek bar: Up and Down off it, Left and Right still the seek
		Assert.Equal(new BarPadMove(BarPadAction.Move, PadDirection.Up), PlayerKeyRouter.BarPad(DPadUp, PlayerFocus.SeekBar));
		Assert.Equal(new BarPadMove(BarPadAction.Move, PadDirection.Down), PlayerKeyRouter.BarPad(DPadDown, PlayerFocus.SeekBar));
		Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(DPadLeft, PlayerFocus.SeekBar));
		Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(DPadRight, PlayerFocus.SeekBar));

		// A on a button presses that button; from the player it stays play and pause (the router's Space)
		Assert.Equal(new BarPadMove(BarPadAction.ToElement), PlayerKeyRouter.BarPad(GamepadA, PlayerFocus.Button));
		Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(GamepadA, PlayerFocus.Player));
		Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(GamepadA, PlayerFocus.SeekBar));

		// the keyboard's own keys, and B (the page's), are never these moves
		foreach (var key in new[] { Left, Right, Up, Down, Space, Enter, Escape, Tab, GamepadB })
		{
			foreach (var focus in Enum.GetValues<PlayerFocus>())
			{
				Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(key, focus));
			}
		}

		// the page asks the bars after the prompts and before the router
		var keys = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerKeys.cs"));
		var prompts = keys.IndexOf("view.MovePromptByPad((int)e.OriginalKey", StringComparison.Ordinal);
		var bars = keys.IndexOf("view.MoveOnBarsByPad((int)e.OriginalKey, focus)", StringComparison.Ordinal);
		Assert.True(prompts > 0 && bars > prompts);
		Assert.True(bars < keys.IndexOf("var decision = Decide(", StringComparison.Ordinal));
	}

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-M3): the gamepad's shoulders seek 10 seconds and its triggers change the volume, so a
	/// viewer on the bars (where the D-pad moves the keyboard) can still seek and turn it up.
	/// </summary>
	[Fact]
	public void The_shoulders_seek_and_the_triggers_change_the_volume()
	{
		Assert.Equal(MpvControlsAction.SeekBackLong, MpvControlsViewModel.ActionFor(0xC8, false, false, false));
		Assert.Equal(MpvControlsAction.SeekForwardLong, MpvControlsViewModel.ActionFor(0xC7, false, false, false));
		Assert.Equal(MpvControlsAction.VolumeDown, MpvControlsViewModel.ActionFor(0xC9, false, false, false));
		Assert.Equal(MpvControlsAction.VolumeUp, MpvControlsViewModel.ActionFor(0xCA, false, false, false));
		// held, they repeat as the arrows do; from a list they are still the player's (not a list key)
		Assert.Equal(new PlayerKeyDecision(PlayerKeyRoute.Player, MpvControlsAction.SeekForwardLong),
			PlayerKeyRouter.Route(0xC7, false, false, false, repeat: true, videoShown: true, PlayerFocus.List));
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(0xCA, false, false, false, false, videoShown: true, PlayerFocus.TextInput));
	}

	/// <summary>
	/// Nixie 1.22 (the owner's yes, 2026-12-22): in the player a gamepad's X turns subtitles on or off, as C (it took 14 presses
	/// through the Audio and subtitles menu). On the video, on a bar's button and on the seek bar it is C's action; held, once;
	/// inside an open menu, a list or Cinematic's panel, while typing, under a dialog and on the loading screen it is not the
	/// player's (the focused element has it, and no use for it). With a modifier it is nothing. Outside the player X stays a
	/// notice's Undo: the window gives it to one only while browsing, so one press never does both.
	/// </summary>
	[Fact]
	public void XOnAGamepad_TurnsSubtitlesOnOrOff_ButNotFromAMenuAListATextBoxOrUnderADialog()
	{
		var toggles = new PlayerKeyDecision(PlayerKeyRoute.Player, MpvControlsAction.ToggleSubtitles);
		Assert.Equal(GamepadX, MpvControlsViewModel.Keys.GamepadX);
		foreach (var focus in new[] { PlayerFocus.Player, PlayerFocus.Button, PlayerFocus.SeekBar })
		{
			Assert.Equal(toggles, PlayerKeyRouter.Route(GamepadX, false, false, false, repeat: false, videoShown: true, focus));
			Assert.Equal(toggles, PlayerKeyRouter.Route(MpvControlsViewModel.Keys.C, false, false, false, repeat: false, videoShown: true, focus)); // as C
			Assert.Equal(PlayerKeyDecision.Swallow, PlayerKeyRouter.Route(GamepadX, false, false, false, repeat: true, videoShown: true, focus));
		}

		foreach (var focus in new[] { PlayerFocus.List, PlayerFocus.TextInput, PlayerFocus.Modal })
		{
			foreach (var repeat in new[] { false, true })
			{
				Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(GamepadX, false, false, false, repeat, videoShown: true, focus));
			}
		}

		// C itself still acts from a list (the keyboard's key, as before); only the gamepad's button is refused there
		Assert.Equal(toggles, PlayerKeyRouter.Route(MpvControlsViewModel.Keys.C, false, false, false, repeat: false, videoShown: true, PlayerFocus.List));
		// before the video shows (the loading screen's Cancel), and with a modifier: nothing
		Assert.Equal(PlayerKeyDecision.Element, PlayerKeyRouter.Route(GamepadX, false, false, false, repeat: false, videoShown: false, PlayerFocus.Button, loading: true));
		Assert.Null(MpvControlsViewModel.ActionFor(GamepadX, true, false, false));
		Assert.Null(MpvControlsViewModel.ActionFor(GamepadX, false, true, false));
		Assert.Null(MpvControlsViewModel.ActionFor(GamepadX, false, false, true));
		// the gamepad's own moves leave it alone (it reaches the router)
		foreach (var focus in Enum.GetValues<PlayerFocus>())
		{
			Assert.Equal(BarPadMove.None, PlayerKeyRouter.BarPad(GamepadX, focus));
		}

		Assert.Equal(PromptPadMove.None, PlayerKeyRouter.PromptPad(GamepadX, 0, PlayerKeyRouter.PromptRow(keepWatching: true, next: true, skip: true)));

		// Undo and subtitles never both: X is a notice's Undo key, and it is not a global shortcut
		Assert.True(UndoNotices.IsUndoKey(GamepadX, false, false, false, inTextInput: false));
		Assert.Null(AppShortcuts.For(GamepadX, false, false, false, inTextInput: false));
		// the window takes an Undo key only while browsing, and it runs before the player's router, which stands down on a handled key
		var window = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Services", "WindowShortcuts.cs"));
		Assert.Contains("isUndoKey && aNoticeHasUndo && context == ShortcutContext.Browsing && !popupOpen;", window, StringComparison.Ordinal);
		var keys = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "MpvPlayerKeys.cs"));
		var handled = keys.IndexOf("if (e.Handled)", keys.IndexOf("public static void OnPreviewKeyDown", StringComparison.Ordinal), StringComparison.Ordinal);
		Assert.True(handled > 0 && handled < keys.IndexOf("var decision = Decide(", StringComparison.Ordinal));

		// the key help and the docs say so
		var entry = ShortcutCatalog.Sections.SelectMany(s => s.Entries).Single(e => e.Keys == "X on a gamepad");
		Assert.Equal("Subtitles on or off", entry.Description);
		Assert.Equal(ShortcutScope.Player, entry.Scope);
		Assert.Equal(new ShortcutChord(GamepadX, false, false, false), entry.Chords.Single());
		var docs = File.ReadAllText(Path.Combine(RepoRoot, "..", "docs", "SHORTCUTS.md"));
		Assert.Contains("| X on a gamepad | Subtitles on or off, as C (1.22)", docs, StringComparison.Ordinal);
		Assert.Contains("In the player: subtitles on or off, as C (1.22)", docs, StringComparison.Ordinal);
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
