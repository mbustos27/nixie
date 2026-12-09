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

	private long _app = 7_000_000; // the app's clock as each press is handled (a Stopwatch), in microseconds

	/// <summary>
	/// A press at (x, y), <paramref name="afterMs"/> after the one before on the pointer's clock (microseconds), handled
	/// <paramref name="handledAfterMs"/> after the one before on the app's (the same gap unless the UI thread was busy).
	/// </summary>
	private void Press(double x, double y, int afterMs, int? handledAfterMs = null)
	{
		_input += (ulong)afterMs * 1000;
		_app += (handledAfterMs ?? afterMs) * 1000L;
		_vm.PointerPressed(x, y, _input, _app, Rect, Rect);
	}

	/// <summary>A press whose pointer time is <paramref name="pointer"/> as given (a wrong clock), handled <paramref name="handledAfterMs"/> after the one before.</summary>
	private void PressWithPointerTime(double x, double y, ulong pointer, int handledAfterMs)
	{
		_app += handledAfterMs * 1000L;
		_vm.PointerPressed(x, y, pointer, _app, Rect, Rect);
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
		Assert.Equal(["pause asked by video click", "the second click of a double click on Play/Pause, 150 ms after the first (the pointer's clock): no second play or pause"], _log);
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
		// made 600 ms apart, handled together after a stall: the app's clock moved 5 ms between them
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		Press(1288, 1342, 600, handledAfterMs: 5);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
	}

	// -- 1.12.4's review: the pointer's clock is checked against the app's ---------------------------------------------------

	[Theory]
	[InlineData(0)]     // the pointer's time is 0
	[InlineData(1)]     // in milliseconds: 700 ms apart looks like 0.7 ms
	[InlineData(2)]     // going back
	public void Clicks_700_ms_apart_are_two_whatever_the_pointer_clock_says(int wrong)
	{
		// with the pointer's time taken as it came, each of these made every second click on the same spot a double click
		ulong First() => wrong switch { 0 => 0, 1 => 5_000, _ => 9_000_000 };
		ulong Second() => wrong switch { 0 => 0, 1 => 5_700, _ => 8_000_000 };
		PressWithPointerTime(1288, 1342, First(), 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		PressWithPointerTime(1288, 1342, Second(), 700);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
		Assert.Equal(["pause asked by button", "play asked by button"], _log);
	}

	[Fact]
	public void A_double_click_on_a_millisecond_pointer_clock_still_pauses_once_and_says_the_clock()
	{
		PressWithPointerTime(1288, 1342, 5_000, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		PressWithPointerTime(1288, 1342, 5_148, 148);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.Equal("the second click of a double click on Play/Pause, 148 ms after the first (the app's clock: the pointer's time was far from it): no second play or pause", _log[^1]);
	}

	[Fact]
	public void A_double_click_with_no_pointer_time_says_the_clock()
	{
		PressWithPointerTime(1288, 1342, 0, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		PressWithPointerTime(1288, 1342, 0, 56);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.Contains("56 ms after the first (the app's clock: the pointer's time was 0)", _log[^1], StringComparison.Ordinal);
	}

	[Theory]
	// pointer before, pointer now, app before, app now (microseconds) -> the gap and its clock
	[InlineData(0UL, 0UL, 0L, 700_000L, 700_000L, PressClock.AppZero)]
	[InlineData(5_000_000UL, 0UL, 0L, 150_000L, 150_000L, PressClock.AppZero)]
	[InlineData(9_000_000UL, 8_000_000UL, 0L, 150_000L, 150_000L, PressClock.AppBackwards)]
	[InlineData(5_000UL, 5_300UL, 0L, 300_000L, 300_000L, PressClock.AppFar)]                    // milliseconds
	[InlineData(5_000_000UL, 5_300_000UL, 0L, 302_000L, 300_000L, PressClock.Pointer)]           // real microseconds
	[InlineData(5_000_000UL, 5_600_000UL, 0L, 5_000L, 600_000L, PressClock.Pointer)]             // queued behind a busy UI thread
	[InlineData(5_000_000UL, 5_040_000UL, 0L, 60_000L, 40_000L, PressClock.Pointer)]             // close enough
	[InlineData(5_000_000UL, 45_000_000UL, 0L, 300_000L, 300_000L, PressClock.AppFar)]           // 100 ns ticks, longer than any stall
	public void The_clock_is_the_pointer_s_unless_it_can_t_be_right(ulong pointerBefore, ulong pointerNow, long appBefore, long appNow, long gap, string clock)
	{
		Assert.Equal((gap, clock), PressClock.Gap(pointerBefore, pointerNow, appBefore, appNow));
	}

	[Fact]
	public void Click_K_and_a_click_again_within_the_double_click_time_count_every_press()
	{
		Press(1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		_ = _vm.RunKey(MpvControlsAction.TogglePause);
		Press(1288, 1342, 200);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(3, Toggles());
		Assert.Equal(["pause asked by button", "play asked by key", "pause asked by button"], _log);
	}

	[Fact]
	public void A_click_the_gamepad_and_a_click_again_count_every_press()
	{
		Press(1200, 600, 0);
		_ = _vm.VideoClicked();
		_ = _vm.RunKey(MpvControlsAction.TogglePause, gamepad: true);
		Press(1200, 600, 200);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(3, Toggles());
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
		var first = presses.Press(100, 100, 1_000_000, 3_000_000, TimeSpan.FromMilliseconds(500), Rect, Rect);
		presses.Press(100 + dx, 100 + dy, 1_000_000 + (ulong)afterMs * 1000, 3_000_000 + afterMs * 1000L, TimeSpan.FromMilliseconds(500), Rect, Rect);

		Assert.Equal(doubles ? first : 0, presses.Doubles);
	}

	// -- 1.12.5 (1.12.4's review, Minor): a finger's or a pen's double tap has a touch target's box, not the mouse's 4 by 4 --------

	/// <summary>A press by <paramref name="device"/> at the window's <paramref name="scale"/>, the system's mouse rectangle 4 by 4.</summary>
	private void PressBy(PressDevice device, double x, double y, int afterMs, double scale = 1.5)
	{
		_input += (ulong)afterMs * 1000;
		_app += afterMs * 1000L;
		_vm.PointerPressed(x, y, _input, _app, device, Rect, Rect, scale);
	}

	[Theory]
	[InlineData(PressDevice.Touch)]
	[InlineData(PressDevice.Pen)]
	public void A_double_tap_a_few_pixels_apart_on_Play_Pause_pauses_once_by_touch_and_pen(PressDevice device)
	{
		// a finger comes down 12 and 9 pixels from its first tap (at 150 %): in 1.12.4's 4 by 4 box each tap played or paused
		PressBy(device, 1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		PressBy(device, 1300, 1351, 180);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.True(_vm.IsPaused);
		Assert.Equal(["pause asked by button", "the second click of a double click on Play/Pause, 180 ms after the first (the pointer's clock): no second play or pause"], _log);
	}

	[Fact]
	public void A_double_tap_on_the_video_then_Play_Pause_come_under_it_pauses_once_by_touch()
	{
		// the bars hidden: the first tap is the video's (it pauses, the bars come), the second lands on Play/Pause 20 pixels off
		PressBy(PressDevice.Touch, 800, 1340, 0);
		_ = _vm.VideoClicked();
		PressBy(PressDevice.Touch, 820, 1334, 150);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(1, Toggles());
		Assert.True(_vm.IsPaused);
	}

	[Fact]
	public void Mouse_clicks_a_few_pixels_apart_are_still_two_clicks()
	{
		// the mouse keeps the system's rectangle: 12 pixels off is another click, as Windows counts it
		PressBy(PressDevice.Mouse, 1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		PressBy(PressDevice.Mouse, 1300, 1351, 180);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
		Assert.False(_vm.IsPaused);
	}

	[Theory]
	[InlineData(PressDevice.Touch, 1500)]  // a touch target's box at 150 %: 60 pixels, so 31 off is outside
	[InlineData(PressDevice.Pen, 1500)]
	[InlineData(PressDevice.Touch, 700)]   // further apart in time than the double-click time
	public void Taps_further_apart_than_a_touch_target_or_the_double_click_time_are_two(PressDevice device, int spread)
	{
		var (dx, afterMs) = spread == 1500 ? (31, 180) : (5, spread);
		PressBy(device, 1288, 1342, 0);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);
		PressBy(device, 1288 + dx, 1342, afterMs);
		_ = _vm.PlayPauseClicked(PlayPauseSource.Button);

		Assert.Equal(2, Toggles());
	}

	[Theory]
	[InlineData(PressDevice.Mouse, 4, 1.5, 4)]
	[InlineData(PressDevice.Touch, 4, 1.0, 40)]
	[InlineData(PressDevice.Touch, 4, 1.5, 60)]
	[InlineData(PressDevice.Pen, 4, 2.0, 80)]
	[InlineData(PressDevice.Touch, 100, 1.0, 100)] // never smaller than the mouse's
	[InlineData(PressDevice.Pen, 4, 0, 40)]        // no scale read: 100 %
	public void The_double_press_box(PressDevice device, double mouse, double scale, double side) =>
		Assert.Equal((side, side), DoublePressBox.For(device, mouse, mouse, scale));
}
