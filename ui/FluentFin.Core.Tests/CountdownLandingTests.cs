using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.2: an episode resumed or moved more than ten seconds into its marked credits moved on to the next episode at
/// once (found by 1.23.1's countdown rounds: the countdown always counted from the credits' start, so it was already over).
/// Only playing across the start counts from the start. Landing inside (a resume, a seek, the seek bar's thumb, a jump the
/// backend made, credits marked after the fact) starts a full countdown where playback landed, and nothing is sent before
/// it has run.
/// </summary>
public sealed class CountdownLandingTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string NextItem = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2";
	private const double Length = 1320;
	private const double CreditsAt = 1230;

	private DateTimeOffset _now = new(2026, 12, 23, 21, 0, 0, TimeSpan.Zero);
	private readonly List<string> _sent = [];
	private readonly MpvControlsViewModel _vm;

	public CountdownLandingTests()
	{
		_vm = new MpvControlsViewModel((command, _) =>
		{
			_sent.Add(command);
			return Task.CompletedTask;
		}, () => _now);
	}

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private int Nexts => _sent.Count(x => x == Bridge.Commands.Next);

	private void Report(double seconds) => _vm.OnPosition(new BridgePosition(Ticks(seconds), Ticks(Length)));

	/// <summary>The episode's item, state and next events, as the backend sends them before the first position.</summary>
	private void Starts(bool autoPlay = true)
	{
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "name": "Pilot", "type": "Episode", "seriesName": "Spike Show", "seasonNumber": 1, "episodeNumber": 1, "runTimeTicks": {{Ticks(Length)}}}
			""")));
		_vm.OnState(new BridgeState
		{
			State = Bridge.States.Playing,
			ItemId = Item,
			DurationTicks = Ticks(Length),
			Queue = new BridgeQueue { ItemIds = [Item, NextItem], Index = 0 },
		});
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Next, JsonNode.Parse(
			$$"""{"itemId": "{{Item}}", "nextItemId": "{{NextItem}}", "autoPlay": {{(autoPlay ? "true" : "false")}}}""")));
	}

	private void Credits() =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Segments, JsonNode.Parse($$"""
			{"itemId": "{{Item}}",
			 "segments": [{"type": "Outro", "startTicks": {{Ticks(CreditsAt)}}, "endTicks": {{Ticks(Length)}}, "action": "ask", "source": "chapters"}],
			 "current": null}
			""")));

	/// <summary>Plays on: the heartbeat four times a second, each followed by the backend's report of where it is.</summary>
	private void Plays(double seconds)
	{
		for (var i = 0; i < (int)Math.Round(seconds * 4); i++)
		{
			_now += TimeSpan.FromSeconds(0.25);
			_vm.Tick();
			_vm.OnPosition(new BridgePosition(_vm.PositionTicks, _vm.DurationTicks));
		}
	}

	[Theory]
	[InlineData(true)] // the credits are known before the first position (a file's chapters)
	[InlineData(false)] // they come after it (a server's own markers)
	public void An_episode_resumed_inside_its_credits_gets_a_full_countdown_and_does_not_move_on_at_once(bool creditsFirst)
	{
		Starts();
		if (creditsFirst)
		{
			Credits();
		}

		Report(CreditsAt + 45);
		if (!creditsFirst)
		{
			Credits();
		}

		Plays(0.5);
		Assert.Equal(0, Nexts);
		Assert.True(_vm.IsNextPromptVisible);
		Assert.True(_vm.IsCountingDown);
		Assert.Equal(10, _vm.NextCountdown);
		Assert.Equal("Next episode in 10", _vm.NextPromptText);
		Assert.Equal("Watch credits", _vm.CancelNextText);

		// it counts as any countdown does, and then plays the next one once
		Plays(4);
		Assert.InRange(_vm.NextCountdown ?? -1, 5, 6);
		Assert.InRange(_vm.NextCountdownProgress, 0.4, 0.5);
		Assert.Equal(0, Nexts);
		Plays(8);
		Assert.Equal(1, Nexts);
	}

	[Fact]
	public void A_seek_into_the_credits_starts_a_full_countdown_there()
	{
		Starts();
		Credits();
		Report(600);
		Plays(1);
		Assert.False(_vm.IsNextPromptVisible);

		_ = _vm.SeekTo(Ticks(CreditsAt + 30));
		Assert.Equal(10, _vm.NextCountdown);
		Report(CreditsAt + 30);
		Plays(1);
		Assert.Equal(0, Nexts);
		Assert.Equal(9, _vm.NextCountdown);
		Plays(12);
		Assert.Equal(1, Nexts);
	}

	[Fact]
	public void A_seek_while_the_countdown_runs_starts_it_again_and_one_back_out_ends_it()
	{
		Starts();
		Credits();
		Report(CreditsAt - 1);
		Plays(5);
		Assert.Equal(6, _vm.NextCountdown); // played into the credits: counted from their start

		_ = _vm.SeekBy(30);
		Assert.Equal(10, _vm.NextCountdown);
		Report(CreditsAt + 34);
		Plays(2);
		Assert.Equal(0, Nexts);
		Assert.Equal(8, _vm.NextCountdown);

		// five seconds back, still inside: a full countdown again
		_ = _vm.SeekBy(-5);
		Assert.Equal(10, _vm.NextCountdown);

		// out of the credits: no countdown; playing back into them counts from their start
		_ = _vm.SeekTo(Ticks(CreditsAt - 2));
		Report(CreditsAt - 2);
		Assert.False(_vm.IsCountingDown);
		Plays(4);
		Assert.Equal(8, _vm.NextCountdown);
		Assert.Equal(0, Nexts);
	}

	[Fact]
	public void The_seek_bars_thumb_dragged_slowly_into_the_credits_and_let_go_is_a_seek_not_playing()
	{
		Starts();
		Credits();
		Report(CreditsAt - 3);
		_vm.BeginScrub();
		for (var at = CreditsAt - 3; at <= CreditsAt + 40; at += 1)
		{
			_vm.Scrub(Ticks(at));
		}

		_ = _vm.SeekTo(Ticks(CreditsAt + 40));
		Report(CreditsAt + 40);
		Plays(1);
		Assert.Equal(0, Nexts);
		Assert.Equal(9, _vm.NextCountdown);
	}

	[Fact]
	public void A_jump_the_backend_made_into_the_credits_is_a_landing_too()
	{
		// a skip rule, another device, a watch party: the controls sent no seek
		Starts();
		Credits();
		Report(1100);
		Plays(1);
		Report(CreditsAt + 60);
		_now += TimeSpan.FromSeconds(0.25);
		_vm.Tick();
		Assert.Equal(0, Nexts);
		Assert.Equal(10, _vm.NextCountdown);
	}

	[Fact]
	public void With_auto_play_off_a_resume_inside_the_credits_counts_nothing_and_sends_nothing()
	{
		_vm.AutoPlay = false;
		Starts(autoPlay: false);
		Credits();
		Report(CreditsAt + 45);
		Plays(30);
		Assert.True(_vm.IsNextPromptVisible);
		Assert.False(_vm.IsCountingDown);
		Assert.Equal("Next episode", _vm.NextPromptText);
		Assert.Equal(0, Nexts);
	}

	[Fact]
	public void A_resume_in_the_last_seconds_counts_what_is_left_and_leaves_the_end_to_the_backend()
	{
		Starts();
		Credits();
		Report(Length - 4);
		Assert.Equal(4, _vm.NextCountdown);
		Plays(6);
		Assert.Equal(0, _vm.NextCountdown);
		Assert.Equal(0, Nexts);
	}

	[Fact]
	public void A_stopped_countdown_stays_stopped_through_a_seek_inside_the_credits()
	{
		Starts();
		Credits();
		Report(CreditsAt + 45);
		_ = _vm.CancelNextCountdown();
		_ = _vm.SeekBy(10);
		Report(CreditsAt + 55);
		Plays(15);
		Assert.False(_vm.IsCountingDown);
		Assert.Equal(0, Nexts);
	}

	[Theory]
	// no countdown runs yet
	[InlineData(null, 1229.75, 1230.0, 1230.0)] // played across the start: from the start
	[InlineData(null, 1229.0, 1231.5, 1230.0)] // a late heartbeat is still playing
	[InlineData(null, -1.0, 1275.0, 1275.0)] // the first look: where it is
	[InlineData(null, 0.0, 1275.0, 1275.0)] // a resume: from where it landed
	[InlineData(null, 1274.75, 1275.0, 1275.0)] // inside already when the countdown may first run (credits marked late)
	[InlineData(null, 1226.0, 1230.5, 1230.5)] // a jump of more than three seconds, even over the start
	// one runs
	[InlineData(1230.0, 1233.0, 1233.25, 1230.0)] // playing on
	[InlineData(1230.0, 1233.0, 1231.5, 1230.0)] // a report a little behind the guess
	[InlineData(1230.0, 1233.0, 1260.0, 1260.0)] // a jump forward
	[InlineData(1230.0, 1238.0, 1233.0, 1230.0)] // back inside it with no move of the user's (a stall corrected): it goes on
	[InlineData(1230.0, 1249.0, 1240.2, 1230.0)] // by however much
	[InlineData(1230.0, -1.0, 1233.0, 1233.0)] // the user's move back, still inside: a full one there
	[InlineData(1260.0, 1262.0, 1245.0, 1245.0)] // back to before where it began
	[InlineData(1260.0, 1262.0, 1262.25, 1260.0)] // a landed countdown playing on
	public void Where_a_countdown_counts_from(double? running, double seen, double position, double expected) =>
		Assert.Equal(Ticks(expected), MpvControlsViewModel.CountdownFrom(
			running is double from ? Ticks(from) : null, seen < 0 ? -1 : Ticks(seen), Ticks(position), Ticks(CreditsAt), 1));

	[Fact]
	public void At_double_speed_a_step_twice_as_long_is_still_playing()
	{
		Assert.Equal(Ticks(1230), MpvControlsViewModel.CountdownFrom(null, Ticks(1226), Ticks(1230.5), Ticks(CreditsAt), 2));
		Assert.Equal(Ticks(1237), MpvControlsViewModel.CountdownFrom(null, Ticks(1226), Ticks(1237), Ticks(CreditsAt), 2));
	}
}
