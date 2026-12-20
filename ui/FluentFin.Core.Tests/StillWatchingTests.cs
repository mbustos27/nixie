using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.15 ("Still watching?"; the owner's rule of 2026-12-15): after 3 episodes in a row or 2.5 hours without a press, the
/// player holds the next episode off, asks for 30 seconds on the paused last picture, and ends playback when nobody answers.
/// The rule itself is pure (<see cref="StillWatchingRule"/>, shared with the TV app); the controls hold, show and end.
/// </summary>
public sealed class StillWatchingTests
{
	private static readonly DateTimeOffset T0 = new(2026, 12, 15, 21, 0, 0, TimeSpan.Zero);

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	// ---- the rule -----------------------------------------------------------------------------------------------------------

	[Fact]
	public void The_defaults_are_the_owners_three_episodes_two_and_a_half_hours_and_thirty_seconds()
	{
		var limits = StillWatchingRule.Limits.Default;
		Assert.Equal(3, limits.Episodes);
		Assert.Equal(TimeSpan.FromHours(2.5), limits.Quiet);
		Assert.Equal(TimeSpan.FromSeconds(30), limits.Prompt);
	}

	[Fact]
	public void Three_episodes_in_a_row_ask_at_the_third_and_not_before()
	{
		var rule = new StillWatchingRule();
		rule.EpisodeStarted(false, T0);
		Assert.False(rule.Due(true, true, T0));
		rule.EpisodeStarted(true, T0.AddMinutes(22));
		Assert.False(rule.Due(true, true, T0.AddMinutes(22)));
		rule.EpisodeStarted(true, T0.AddMinutes(44));
		Assert.True(rule.Due(true, true, T0.AddMinutes(44)));
	}

	[Fact]
	public void Two_and_a_half_hours_without_a_press_ask_even_with_one_long_episode()
	{
		var rule = new StillWatchingRule();
		rule.EpisodeStarted(false, T0);
		Assert.False(rule.Due(true, true, T0.AddHours(2.5).AddSeconds(-1)));
		Assert.True(rule.Due(true, true, T0.AddHours(2.5)));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void Input_of_any_kind_starts_both_counts_over_in_either_order(bool pressFirst)
	{
		var rule = new StillWatchingRule();
		rule.EpisodeStarted(false, T0);
		rule.EpisodeStarted(true, T0.AddMinutes(22));
		if (pressFirst)
		{
			rule.Input(T0.AddMinutes(23));
		}

		rule.EpisodeStarted(true, T0.AddMinutes(44));
		if (!pressFirst)
		{
			rule.Input(T0.AddMinutes(45));
		}

		// the episode on the screen is the first of a new run (or the second, when the press came before it started)
		Assert.False(rule.Due(true, true, T0.AddMinutes(46)));
		var pressed = T0.AddMinutes(pressFirst ? 23 : 45);
		Assert.False(rule.Due(true, true, pressed.AddHours(2.5).AddSeconds(-1)), "the quiet time starts at the press");
		Assert.True(rule.Due(true, true, pressed.AddHours(2.5)));
	}

	[Fact]
	public void A_film_the_switch_off_and_nothing_played_never_ask()
	{
		var rule = new StillWatchingRule();
		Assert.False(rule.Due(true, true, T0.AddDays(1)));
		rule.EpisodeStarted(false, T0);
		rule.EpisodeStarted(true, T0);
		rule.EpisodeStarted(true, T0);
		Assert.False(rule.Due(false, true, T0), "the switch is off");
		Assert.False(rule.Due(true, false, T0), "a film");
		rule.Reset();
		Assert.False(rule.Due(true, true, T0.AddDays(1)));
	}

	[Fact]
	public void Continue_starts_the_count_again()
	{
		var rule = new StillWatchingRule();
		rule.EpisodeStarted(false, T0);
		rule.EpisodeStarted(true, T0);
		rule.EpisodeStarted(true, T0);
		Assert.True(rule.Due(true, true, T0));
		rule.Continued(T0.AddMinutes(1));
		rule.EpisodeStarted(true, T0.AddMinutes(1));
		Assert.False(rule.Due(true, true, T0.AddMinutes(1)));
		Assert.Equal(1, rule.Episodes);
	}

	[Theory]
	[InlineData(null, false, 3, 9000, 30)]
	[InlineData("2,60,5", false, 2, 60, 5)]
	[InlineData("2,60,5", true, 3, 9000, 30)] // a release package never reads the hook
	[InlineData("nonsense", false, 3, 9000, 30)]
	[InlineData("0,60,5", false, 3, 9000, 30)]
	public void The_harnesss_lowered_limits_are_read_only_outside_a_release(string? text, bool release, int episodes, double quiet, double prompt)
	{
		var limits = StillWatchingRule.ParseTest(text, release);
		Assert.Equal(episodes, limits.Episodes);
		Assert.Equal(TimeSpan.FromSeconds(quiet), limits.Quiet);
		Assert.Equal(TimeSpan.FromSeconds(prompt), limits.Prompt);
	}

	// ---- keys: one table for keyboard, gamepad and tests -----------------------------------------------------------------------------

	[Theory]
	[InlineData(27, 27, false, StillWatchingKeys.Answer.Stop)] // Esc
	[InlineData(27, 196, false, StillWatchingKeys.Answer.Stop)] // a gamepad's B, handed on as Esc
	[InlineData(48, 48, false, StillWatchingKeys.Answer.Stop)] // 0
	[InlineData(96, 96, false, StillWatchingKeys.Answer.Stop)] // numpad 0
	[InlineData(13, 13, false, StillWatchingKeys.Answer.Continue)] // Enter on Continue
	[InlineData(13, 13, true, StillWatchingKeys.Answer.Stop)] // Enter on Stop
	[InlineData(32, 195, false, StillWatchingKeys.Answer.Continue)] // A on Continue, handed on as Space
	[InlineData(32, 195, true, StillWatchingKeys.Answer.Stop)] // A on Stop
	[InlineData(32, 32, false, StillWatchingKeys.Answer.Continue)] // Space does not pause the paused picture
	[InlineData(39, 39, false, StillWatchingKeys.Answer.OtherButton)]
	[InlineData(37, 205, true, StillWatchingKeys.Answer.OtherButton)] // the D-pad
	[InlineData(9, 9, false, StillWatchingKeys.Answer.OtherButton)]
	[InlineData(70, 70, false, StillWatchingKeys.Answer.Continue)] // any other key: somebody is there
	[InlineData(78, 78, false, StillWatchingKeys.Answer.Continue)]
	[InlineData(16, 16, false, StillWatchingKeys.Answer.None)] // Shift alone
	public void Each_key_has_one_answer(int key, int original, bool stopFocused, StillWatchingKeys.Answer expected) =>
		Assert.Equal(expected, StillWatchingKeys.For(key, original, stopFocused));

	[Theory]
	[InlineData(211, 211, false)] // left stick up (drift)
	[InlineData(214, 214, false)]
	[InlineData(215, 215, false)] // right stick
	[InlineData(218, 218, false)]
	[InlineData(38, 211, false)] // a stick handed on as an arrow key
	[InlineData(203, 203, true)] // the D-pad is a press
	[InlineData(32, 195, true)] // A
	[InlineData(70, 70, true)]
	public void A_sticks_axis_keys_are_not_input_for_the_rule_but_buttons_and_keys_are(int key, int original, bool counts) =>
		Assert.Equal(counts, StillWatchingKeys.CountsAsInput(key, original));

	// ---- the controls ---------------------------------------------------------------------------------------------------------

	private sealed class Player
	{
		public DateTimeOffset Now = T0;
		public readonly List<string> Sent = [];
		public readonly List<string?> Stopped = [];
		public readonly MpvControlsViewModel Vm;
		public int Episode;

		public Player()
		{
			Vm = new MpvControlsViewModel((command, args) =>
			{
				Sent.Add(command + (command == Bridge.Commands.SetAutoPlay ? ":" + args?["autoPlay"] : ""));
				return Task.CompletedTask;
			}, () => Now)
			{
				AutoPlay = true,
				StillStopped = next => Stopped.Add(next),
			};
		}

		public static string Id(int n) => $"eeeeeeeeeeeeeeeeeeeeeeeeeeeeee{n:D2}";

		/// <summary>Episode <paramref name="n"/> starts: the backend's item, state and next events.</summary>
		public void Start(int n, string type = "Episode", bool hasNext = true)
		{
			Episode = n;
			Vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""
				{"itemId": "{{Id(n)}}", "name": "E{{n}}", "type": "{{type}}", "seriesName": "Show", "seasonNumber": 1, "episodeNumber": {{n}}, "runTimeTicks": {{Ticks(1320)}}}
				""")));
			Vm.OnState(new BridgeState { State = Bridge.States.Playing, ItemId = Id(n), DurationTicks = Ticks(1320), Queue = new BridgeQueue { ItemIds = [Id(n), Id(n + 1)], Index = 0 } });
			Vm.OnEvent(new BridgeEvent(Bridge.Events.Next, hasNext
				? JsonNode.Parse($$"""{"itemId": "{{Id(n)}}", "nextItemId": "{{Id(n + 1)}}", "autoPlay": true}""")
				: JsonNode.Parse($$"""{"itemId": "{{Id(n)}}", "autoPlay": true}""")));
			At(0);
		}

		/// <summary>Playback is at <paramref name="seconds"/> into the episode (the backend's position, and the heartbeat).</summary>
		public void At(double seconds)
		{
			Vm.OnPosition(new BridgePosition(Ticks(seconds), Ticks(1320)));
			Vm.Tick();
		}

		public void Wait(double seconds)
		{
			Now += TimeSpan.FromSeconds(seconds);
			Vm.Tick();
		}

		/// <summary>The episodes run to the pill with nobody pressing anything: 22 minutes each.</summary>
		public void WatchToTheEndOf(int count)
		{
			for (var n = 1; n <= count; n++)
			{
				Start(n);
				Now += TimeSpan.FromMinutes(21);
				At(1290);
			}
		}
	}

	[Fact]
	public void Three_episodes_in_a_row_hold_the_third_ones_next_and_show_the_question_in_the_pills_place()
	{
		var p = new Player();
		p.Start(1);
		Now(p, 21);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible, "the first episode played never asks");
		Assert.True(p.Vm.ShowsNextPill);
		p.Start(2);
		Now(p, 21);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible);
		p.Start(3);
		Now(p, 21);
		p.At(1289);
		Assert.False(p.Vm.IsStillPromptVisible, "never before the pill's moment: nothing mid-episode");
		p.Sent.Clear();
		p.At(1290);
		Assert.True(p.Vm.IsStillPromptVisible);
		Assert.True(p.Vm.IsNextPromptVisible);
		Assert.False(p.Vm.ShowsNextPill, "the question takes the pill's place");
		Assert.False(p.Vm.IsCountingDown, "and the countdown's");
		Assert.Contains("set_auto_play:false", p.Sent);
		Assert.Null(p.Vm.StillSecondsLeft);
		Assert.Equal("Still watching?", p.Vm.StillPromptName);
	}

	private static void Now(Player p, double minutes) => p.Now += TimeSpan.FromMinutes(minutes);

	[Fact]
	public void The_video_waits_on_its_last_picture_and_thirty_seconds_run_and_nobody_answering_ends_playback_at_the_next_episode()
	{
		var p = new Player();
		p.WatchToTheEndOf(3);
		Assert.True(p.Vm.IsStillPromptVisible);
		p.At(1316);
		Assert.DoesNotContain("pause", p.Sent);
		p.At(1317.5);
		Assert.Contains("pause", p.Sent);
		Assert.Equal(30, p.Vm.StillSecondsLeft);
		Assert.True(p.Vm.IsStillAsking);
		p.Wait(10);
		Assert.Equal(20, p.Vm.StillSecondsLeft);
		Assert.Equal("Still watching? Playback stops in 20 seconds.", p.Vm.StillPromptName);
		p.Wait(19.5);
		Assert.Empty(p.Stopped);
		Assert.Equal(1, p.Vm.StillSecondsLeft);
		p.Wait(1);
		Assert.Equal([Player.Id(4)], p.Stopped);
		Assert.False(p.Vm.IsStillPromptVisible);
		Assert.DoesNotContain("next", p.Sent);
	}

	[Fact]
	public async Task Continue_plays_the_next_episode_at_once_and_the_count_starts_again()
	{
		var p = new Player();
		p.WatchToTheEndOf(3);
		p.At(1317.5);
		p.Sent.Clear();
		await p.Vm.ContinueWatching();
		Assert.False(p.Vm.IsStillPromptVisible);
		Assert.Equal(["unpause", "next"], p.Sent); // Next first, with the backend's hold still on: no moment of auto-play beside a late Next
		Assert.Empty(p.Stopped);
		p.Sent.Clear();
		p.Start(4);
		Assert.Contains("set_auto_play:true", p.Sent); // the hold goes with the new item's own event
		// the next episode starts by itself and counts as the first of a new run; two more in a row and it asks again at the third
		p.Start(4);
		Assert.Equal(1, p.Vm.StillRule.Episodes);
		Now(p, 21);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible);
		p.Start(5);
		Now(p, 21);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible);
		p.Start(6);
		Now(p, 21);
		p.At(1290);
		Assert.True(p.Vm.IsStillPromptVisible);
	}

	[Fact]
	public void Input_while_the_episode_still_plays_withdraws_the_question_and_releases_the_hold()
	{
		var p = new Player();
		p.WatchToTheEndOf(3);
		Assert.True(p.Vm.IsStillPromptVisible);
		p.Sent.Clear();
		p.Vm.NoteInput();
		Assert.False(p.Vm.IsStillPromptVisible);
		Assert.True(p.Vm.ShowsNextPill);
		Assert.Equal(["set_auto_play:true"], p.Sent);
		// and it does not come back for the same episode
		p.At(1291);
		Assert.False(p.Vm.IsStillPromptVisible);
	}

	[Fact]
	public void Moving_the_pointer_is_not_input_but_any_control_is()
	{
		var p = new Player();
		p.WatchToTheEndOf(3);
		p.Vm.NotifyActivity(); // the pointer moving, or a menu opening: shows the bars and nothing more
		Assert.True(p.Vm.IsStillPromptVisible);
	}

	[Fact]
	public void Two_and_a_half_hours_without_a_press_ask_at_the_next_episodes_end()
	{
		var p = new Player();
		p.Start(1);
		p.Now += TimeSpan.FromHours(2.5);
		p.At(1290);
		Assert.True(p.Vm.IsStillPromptVisible);
	}

	[Fact]
	public void A_press_resets_the_two_and_a_half_hours()
	{
		var p = new Player();
		p.Start(1);
		p.Now += TimeSpan.FromHours(2);
		p.Vm.NoteInput();
		p.Now += TimeSpan.FromHours(1);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible);
	}

	[Fact]
	public void A_film_never_asks_and_nor_does_the_last_episode()
	{
		var p = new Player();
		p.Start(1, "Movie");
		p.Now += TimeSpan.FromHours(5);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible);
		p.Start(2);
		p.Now += TimeSpan.FromHours(5);
		p.Start(3, hasNext: false);
		p.At(1290);
		Assert.False(p.Vm.IsStillPromptVisible, "no next episode to hold");
	}

	[Fact]
	public void With_the_switch_off_it_never_asks_and_turned_off_under_the_question_the_next_episode_plays()
	{
		var p = new Player();
		p.Vm.AskStillWatching = false;
		p.WatchToTheEndOf(3);
		Assert.False(p.Vm.IsStillPromptVisible);
		p.Vm.AskStillWatching = true;
		p.At(1290.5);
		Assert.True(p.Vm.IsStillPromptVisible);
		p.At(1317.5);
		p.Sent.Clear();
		p.Vm.AskStillWatching = false;
		Assert.False(p.Vm.IsStillPromptVisible, "a switch turned off stops the question in flight too");
		Assert.Equal(["unpause", "next"], p.Sent);
		p.Sent.Clear();
		p.Start(4);
		Assert.Contains("set_auto_play:true", p.Sent);
	}

	[Fact]
	public void Pressing_Next_yourself_is_a_press_and_the_episode_it_starts_is_not_by_itself()
	{
		var p = new Player();
		p.Start(1);
		p.Start(2);
		_ = p.Vm.Next();
		p.Vm.NoteInput(); // the key's own press, as the page reports it
		p.Start(3);
		Assert.Equal(1, p.Vm.StillRule.Episodes);
	}

	[Fact]
	public async Task The_log_can_tell_asked_from_answered_from_timed_out()
	{
		var p = new Player();
		var log = new List<string>();
		p.Vm.StillLog = log.Add;
		p.WatchToTheEndOf(3);
		p.At(1317.5);
		Assert.Equal(["asked after 3 episodes, quiet 63 min"], log);
		p.Wait(12);
		await p.Vm.ContinueWatching();
		Assert.Equal("answered Continue after 12 s", log[^1]);
		p.WatchToTheEndOf(3);
		p.At(1317.5);
		p.Wait(31);
		Assert.Equal("no answer after 30 s", log[^1]);
		Assert.DoesNotContain(log, l => l.Contains("eeee")); // no ids, titles or addresses
	}

	[Fact]
	public void A_right_or_middle_click_or_the_mouses_Back_button_is_input_for_the_rule()
	{
		var code = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin/Controls/MpvPlayerControls.xaml.cs"));
		var start = code.IndexOf("private void OnRootPointerPressed(object sender", StringComparison.Ordinal);
		var body = code[start..code.IndexOf("PressAt(point.Position", start, StringComparison.Ordinal)];
		Assert.Matches(@"IsLeftButtonPressed\)\s*\{\s*Controls\?\.NoteInput\(\);", body);
	}

	[Fact]
	public void A_Next_that_never_started_anything_does_not_hide_the_episode_that_follows_by_itself()
	{
		var p = new Player();
		p.Start(1);
		p.Start(2);
		_ = p.Vm.Next(); // refused or failed: no item event follows
		p.Now += MpvControlsViewModel.UserMoveWindow + TimeSpan.FromSeconds(1);
		p.Start(3); // the episode after the end of this one, by itself
		Assert.Equal(3, p.Vm.StillRule.Episodes);
	}

	[Fact]
	public void The_item_ending_under_the_question_is_the_answer_Stop_and_a_stop_with_no_page_stops_the_backend()
	{
		var p = new Player();
		p.Vm.StillStopped = null;
		p.WatchToTheEndOf(3);
		p.Sent.Clear();
		p.Vm.StopWatching();
		Assert.Contains("stop", p.Sent);
		Assert.False(p.Vm.IsStillPromptVisible);
		p.Vm.StopWatching(); // nothing up: nothing again
		Assert.Single(p.Sent, "stop");
	}

	[Fact]
	public void Another_item_clears_a_question_left_for_the_last_one()
	{
		var p = new Player();
		p.WatchToTheEndOf(3);
		p.Start(4);
		Assert.False(p.Vm.IsStillPromptVisible);
		Assert.True(p.Vm.ShowsNextPill == p.Vm.IsNextPromptVisible);
	}

	[Fact]
	public void With_auto_play_off_nothing_moves_on_by_itself_so_nothing_asks()
	{
		var p = new Player();
		p.Vm.AutoPlay = false;
		p.WatchToTheEndOf(3);
		Assert.False(p.Vm.IsStillPromptVisible);
	}

	[Theory]
	[InlineData(27, 27)] // Esc
	[InlineData(27, 196)] // a gamepad's B (WinUI hands it on as Escape)
	[InlineData(48, 48)] // 0
	[InlineData(96, 96)] // numpad 0
	public void BeforeTheQuestionAsks_NoKeyIsThePromptsStop_AndWhenItAsks_TheseKeysStop(int key, int original)
	{
		Assert.Equal(StillWatchingKeys.Answer.None, StillWatchingKeys.ForState(false, key, original, false));
		Assert.Equal(StillWatchingKeys.Answer.Stop, StillWatchingKeys.ForState(true, key, original, false));
	}

	[Fact]
	public void ThePromptsKeyAnswer_TakesNoStopKeyBeforeTheQuestionAsks()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ui", "FluentFin", "Controls", "StillWatchingPrompt.xaml.cs")))
		{
			dir = dir.Parent;
		}

		var source = File.ReadAllText(Path.Combine(dir!.FullName, "ui", "FluentFin", "Controls", "StillWatchingPrompt.xaml.cs"));
		var branch = source[source.IndexOf("if (!controls.IsStillAsking)", StringComparison.Ordinal)..];
		branch = branch[..branch.IndexOf("var stopFocused", StringComparison.Ordinal)];
		Assert.DoesNotContain("Stop(", branch); // mid-episode a key is the player's: Esc/B close a menu or leave full screen
		Assert.Contains("return false;", branch);
	}

	private static string Source(params string[] parts)
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ui", "FluentFin", "Controls", "StillWatchingPrompt.xaml.cs")))
		{
			dir = dir.Parent;
		}

		return File.ReadAllText(Path.Combine([dir!.FullName, "ui", .. parts]));
	}

	[Fact]
	public void EscAndGamepadB_AreTheQuestionsStop_AfterFullScreenAndMenus_InThePage()
	{
		var page = Source("FluentFin", "Views", "VideoPlayerPage.xaml.cs");
		var esc = page[page.IndexOf("private async void OnEscape", StringComparison.Ordinal)..];
		esc = esc[..esc.IndexOf("private bool StartScreenUp", StringComparison.Ordinal)];
		Assert.Contains("StopStillFromKey(\"Esc\")", esc);
		// after the Skip pill, the panels and (by the action it tests) the countdown, the loading screen and full screen
		Assert.True(esc.IndexOf("ClosePanels", StringComparison.Ordinal) < esc.IndexOf("StopStillFromKey", StringComparison.Ordinal));
		Assert.Contains("PlayerEscape.Action.ShowControls && StopStillFromKey", esc);
		var b = page[page.IndexOf("private async void OnGamepadB", StringComparison.Ordinal)..];
		b = b[..b.IndexOf("private async void OnEscape", StringComparison.Ordinal)];
		Assert.Contains("StopStillFromKey(\"B\")", b);
		Assert.True(b.IndexOf("ClosePanels", StringComparison.Ordinal) < b.IndexOf("StopStillFromKey", StringComparison.Ordinal));
		Assert.Contains("PadAction.LeaveControls or PlayerEscape.PadAction.ShowControls or PlayerEscape.PadAction.LeavePlayer", b);
		Assert.DoesNotContain("PadAction.LeaveFullScreen or", b[..b.IndexOf("StopStillFromKey", StringComparison.Ordinal)]);
	}

	[Fact]
	public void TheQuestionsNarratorWords_DoNotPromiseAnEscThatItDoesNotKeep()
	{
		var prompt = Source("FluentFin", "Controls", "StillWatchingPrompt.xaml.cs");
		Assert.DoesNotContain("Esc stops", prompt);
		Assert.Contains("Stop with the button, Esc or B", prompt); // while it asks the page does stop on them (StopStillFromKey)
	}

	[Fact]
	public void WhileItAsks_APressLandsOnAShield_AndTheShieldsTapsDoNotReachTheVideo()
	{
		var xaml = Source("FluentFin", "Controls", "MpvPlayerControls.xaml");
		var shield = xaml[xaml.IndexOf("x:Name=\"StillShield\"", StringComparison.Ordinal)..];
		shield = shield[..shield.IndexOf("/>", StringComparison.Ordinal)];
		Assert.Contains("Background=\"Transparent\"", shield);
		Assert.Contains("Tapped=\"OnStillShieldTapped\"", shield);
		Assert.Contains("DoubleTapped=\"OnStillShieldDoubleTapped\"", shield);
		var code = Source("FluentFin", "Controls", "MpvPlayerControls.StillWatching.cs");
		Assert.Contains("e.Handled = true", code);
		Assert.Contains("IsStillAsking: true } ? Visibility.Visible", code);
		// the video's own click (and the harness's way into it) leaves a press on the shield alone
		var view = Source("FluentFin", "Controls", "MpvPlayerControls.xaml.cs");
		Assert.Equal(2, view.Split("OnStillShield(source)").Length - 1);
		Assert.Contains("_answeredPress = _pointerPresses", code); // the release's tap comes after the shield is gone
		// under the prompt: the shield is before the pill row (the prompt's) in the tree, at the same height
		Assert.True(xaml.IndexOf("x:Name=\"StillShield\"", StringComparison.Ordinal) < xaml.IndexOf("x:Name=\"PillRow\"", StringComparison.Ordinal));
	}

	[Fact]
	public void WhenThePromptLetsGoOfTheKeyboard_ThePlayerTakesItBack_SoTheBarsAreNotHeld()
	{
		var prompt = Source("FluentFin", "Controls", "StillWatchingPrompt.xaml.cs");
		Assert.Contains("KeyboardReleased?.Invoke()", prompt);
		Assert.Contains("StillWatching.KeyboardReleased += KeyboardToPlayer", Source("FluentFin", "Controls", "MpvPlayerControls.StillWatching.cs"));
	}
}
