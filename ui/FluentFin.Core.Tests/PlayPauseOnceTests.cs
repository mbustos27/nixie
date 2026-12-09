using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.4 (hotfix): one gesture is exactly one play or pause. A 1.12.3 user's clicks "did nothing": two toggle_pause
/// back to back (56 to 344 ms apart, no full screen, no absolute pause or play), so each pair cancelled out. A double click
/// whose second press landed on Play/Pause (the bars came under the pointer with the first click, or both presses on the
/// button) played or paused twice. And every play or pause now has its log line.
/// </summary>
public sealed class PlayPauseOnceTests
{
	private const double Rect = 4; // Windows' default double-click rectangle, 4 by 4 pixels
	private DateTimeOffset _now = new(2026, 12, 8, 22, 0, 0, TimeSpan.Zero);
	private readonly List<(string Command, JsonObject? Args)> _sent = [];
	private readonly List<string> _log = [];
	private readonly MpvControlsViewModel _vm;
	private ulong _input = 5_000_000; // the pointer's own clock, in microseconds

	public PlayPauseOnceTests()
	{
		_vm = new MpvControlsViewModel((command, args) =>
		{
			_sent.Add((command, args?.DeepClone() as JsonObject));
			return Task.CompletedTask;
		}, () => _now)
		{
			PlayPauseLog = _log.Add,
			DoubleClickTime = TimeSpan.FromMilliseconds(500),
		};
		_vm.OnState(new BridgeState { State = Bridge.States.Playing, Volume = 80, DurationTicks = TimeSpan.FromMinutes(10).Ticks });
	}

	private int Toggles() => _sent.Count(x => x.Command == Bridge.Commands.TogglePause);

	private List<string> PlayCommands() => [.. _sent.Select(x => x.Command).Where(x => x is Bridge.Commands.TogglePause or Bridge.Commands.Pause or Bridge.Commands.Unpause)];

	/// <summary>A press at (x, y), <paramref name="afterMs"/> after the one before on the input's clock (the UI's clock does not move).</summary>
	private void Press(double x, double y, int afterMs)
	{
		_input += (ulong)afterMs * 1000;
		_vm.PointerPressed(x, y, _input, Rect, Rect);
	}

	[Fact]
	public void A_double_click_whose_second_press_lands_on_Play_Pause_come_under_it_pauses_once()
	{
		// the bars hidden: the first press is the video's (it pauses, the bars come), the second lands on Play/Pause
		Press(800, 1340, 0);
		_ = _vm.VideoClicked();
		Press(800, 1340, 150);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.True(_vm.IsPaused);
		Assert.Equal(["pause asked by video click", "the second click of a double click on Play/Pause: no second play or pause"], _log);
	}

	[Theory]
	[InlineData(56)]
	[InlineData(148)]
	[InlineData(344)]
	public void A_double_click_on_Play_Pause_pauses_once_at_the_gaps_the_user_saw(int gapMs)
	{
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(1289, 1343, gapMs);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.True(_vm.IsPaused);
		Assert.Equal("pause asked by button", _log[0]);
	}

	[Fact]
	public void Clicks_further_apart_than_the_double_click_time_each_play_or_pause()
	{
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(1288, 1342, 700);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
		Assert.False(_vm.IsPaused);
		Assert.Equal(["pause asked by button", "play asked by button"], _log);
	}

	[Fact]
	public void Clicks_that_waited_on_a_busy_UI_thread_are_judged_by_when_they_were_made()
	{
		// made 600 ms apart, handled together after a stall: the UI's clock moved not at all between them
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(1288, 1342, 600);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
	}

	[Fact]
	public void Quick_clicks_in_two_places_are_two_clicks()
	{
		// a click on the video at the top, then one on Play/Pause 200 ms later: apart on the screen, not a double click
		Press(1200, 400, 0);
		_ = _vm.VideoClicked();
		Press(1288, 1342, 200);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
		Assert.False(_vm.IsPaused);
	}

	[Fact]
	public void A_third_quick_click_is_a_click_of_its_own()
	{
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(1288, 1342, 120);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(1288, 1342, 120);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
		Assert.False(_vm.IsPaused);
	}

	[Fact]
	public void A_key_right_after_a_click_still_plays_or_pauses()
	{
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		// Enter on the focused button (its own click, no press) and Space (the router's), each a gesture of its own
		_ = _vm.PlayPauseClicked(PlayPauseSource.Key);
		_ = _vm.RunKey(MpvControlsAction.TogglePause);

		Assert.Equal(3, Toggles());
		Assert.Equal(["pause asked by button", "play asked by key", "pause asked by key"], _log);
	}

	[Fact]
	public void A_second_press_whose_first_did_not_play_or_pause_plays_or_pauses()
	{
		// a press on something else (the seek bar), then one on Play/Pause within the rectangle and the time
		Press(1288, 1342, 0);
		Press(1288, 1342, 150);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.True(_vm.IsPaused);
	}

	[Fact]
	public void A_double_click_on_the_video_is_as_before_and_logged()
	{
		Press(1200, 600, 0);
		_ = _vm.VideoClicked();
		Press(1200, 600, 150);
		_vm.VideoDoubleClicked();

		Assert.Equal([Bridge.Commands.TogglePause, Bridge.Commands.Unpause], PlayCommands());
		Assert.Equal(["pause asked by video click", "play asked by video double click"], _log);
	}

	[Fact]
	public void The_gamepad_says_so_in_the_log()
	{
		_ = _vm.RunKey(MpvControlsAction.TogglePause, gamepad: true);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Gamepad);

		Assert.Equal(2, Toggles());
		Assert.Equal(["pause asked by gamepad", "play asked by gamepad"], _log);
	}

	[Fact]
	public void Other_keys_go_on_as_before()
	{
		_ = _vm.RunKey(MpvControlsAction.ToggleMute, gamepad: true);

		Assert.Equal(0, Toggles());
		Assert.Empty(_log);
	}

	[Fact]
	public void The_icon_follows_each_play_or_pause_at_once()
	{
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Assert.True(_vm.IsPaused);
		Press(1288, 1342, 700);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Assert.False(_vm.IsPaused);
	}

	[Fact]
	public void No_title_or_name_in_the_log_lines()
	{
		_vm.NameItem = _ => Task.FromResult<string?>("A Signal in Winter");
		_ = _vm.VideoClicked();
		_ = _vm.RunKey(MpvControlsAction.TogglePause);

		Assert.All(_log, line => Assert.DoesNotContain("Signal", line, StringComparison.Ordinal));
	}

	[Theory]
	[InlineData(Bridge.Commands.Pause, null, true)]
	[InlineData(Bridge.Commands.Unpause, null, false)]
	[InlineData(Bridge.Commands.TogglePause, true, false)]
	[InlineData(Bridge.Commands.TogglePause, false, true)]
	[InlineData(Bridge.Commands.TogglePause, null, null)]
	[InlineData(Bridge.Commands.Next, false, null)]
	public void A_remote_asks_for_the_state(string command, bool? pausedNow, bool? asks) =>
		Assert.Equal(asks, PlayPauses.RemoteAsks(command, pausedNow));

	[Fact]
	public void The_log_words()
	{
		Assert.Equal("pause asked by remote", PlayPauses.Asked(true, PlayPauseSource.Remote));
		Assert.Equal("play asked by video click", PlayPauses.Asked(false, PlayPauseSource.VideoClick));
		Assert.True(PlayPauses.IsGamepadKey(0xC3));
		Assert.False(PlayPauses.IsGamepadKey(0x20));
		Assert.False(PlayPauses.IsGamepadKey(0x0D));
	}

	[Theory]
	[InlineData(1.9, 0, 400, true)]
	[InlineData(2.1, 0, 400, false)]
	[InlineData(0, 2.1, 400, false)]
	[InlineData(0, 0, 500, true)]
	[InlineData(0, 0, 501, false)]
	public void Presses_follow_Windows_rule(double dx, double dy, int afterMs, bool doubles)
	{
		var presses = new PointerPresses();
		var first = presses.Press(100, 100, 1_000_000, TimeSpan.FromMilliseconds(500), Rect, Rect);
		presses.Press(100 + dx, 100 + dy, 1_000_000 + (ulong)afterMs * 1000, TimeSpan.FromMilliseconds(500), Rect, Rect);

		Assert.Equal(doubles ? first : 0, presses.Doubles);
	}
}
