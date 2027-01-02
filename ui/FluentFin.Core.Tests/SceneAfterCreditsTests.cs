using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26.1: an episode with a scene after its credits moved on to the next one ten seconds into the credits, so the scene was
/// never seen. Credits that end clearly before the item does count nothing down: the prompt stands there without a count, and the
/// next episode starts after the scene, by the item's last seconds. Credits that run to the end, and an item with none, are as before.
/// </summary>
public sealed class SceneAfterCreditsTests
{
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string NextItem = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2";
	private const double Length = 1320;
	private const double CreditsAt = 1200;

	private DateTimeOffset _now = new(2027, 1, 2, 21, 0, 0, TimeSpan.Zero);
	private readonly List<string> _sent = [];
	private readonly MpvControlsViewModel _vm;

	public SceneAfterCreditsTests()
	{
		_vm = new MpvControlsViewModel((command, _) =>
		{
			_sent.Add(command);
			return Task.CompletedTask;
		}, () => _now);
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
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Next, JsonNode.Parse($$"""{"itemId": "{{Item}}", "nextItemId": "{{NextItem}}", "autoPlay": true}""")));
	}

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	private int Nexts => _sent.Count(x => x == Bridge.Commands.Next);

	private void Report(double seconds) => _vm.OnPosition(new BridgePosition(Ticks(seconds), Ticks(Length)));

	private void Credits(string source, params (double Start, double End)[] parts) =>
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Segments, new JsonObject
		{
			["itemId"] = Item,
			["segments"] = new JsonArray([.. parts.Select(x => (JsonNode)new JsonObject
			{
				["type"] = "Outro", ["startTicks"] = Ticks(x.Start), ["endTicks"] = Ticks(x.End), ["action"] = "ask", ["source"] = source,
			})]),
			["current"] = null,
		}));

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
	[InlineData("silo")]
	[InlineData("server")]
	[InlineData("chapters")]
	public void Credits_with_a_scene_after_them_offer_the_next_episode_and_never_start_it(string source)
	{
		Credits(source, (CreditsAt, 1260));
		Report(CreditsAt - 1);
		Plays(3);
		Assert.True(_vm.IsNextPromptVisible);
		Assert.Equal("Next episode", _vm.NextPromptText);

		// the rest of the credits and the scene, up to the item's last ten seconds
		for (var at = CreditsAt + 2; at < Length - 11; at += 1)
		{
			Plays(1);
			Assert.False(_vm.IsCountingDown, $"{at} s");
		}

		Assert.Equal(0, Nexts);

		// then the end's own countdown, whose next is the backend's
		Plays(5);
		Assert.InRange(_vm.NextCountdown ?? -1, 5, 8);
		Assert.Equal("Keep watching", _vm.CancelNextText);
		Plays(6);
		Assert.Equal(0, Nexts);
	}

	[Theory]
	[InlineData(Length)]
	[InlineData(Length - 14)] // a studio's logo, or a marker that ends a little early
	public void Credits_that_run_to_the_end_count_down_as_before(double end)
	{
		Credits("silo", (CreditsAt, end));
		Report(CreditsAt - 1);
		Plays(3);
		Assert.Equal(8, _vm.NextCountdown);
		Assert.Equal("Watch credits", _vm.CancelNextText);
		Plays(10);
		Assert.Equal(1, Nexts);
	}

	[Fact]
	public void A_scene_between_two_credits_is_seen_and_the_last_credits_count_down()
	{
		Credits("server", (1100, 1140), (CreditsAt, Length));
		Report(1099);
		Plays(95);
		Assert.Equal(0, Nexts);
		Assert.False(_vm.IsCountingDown);
		Plays(8);
		Assert.Equal(8, _vm.NextCountdown);
		Plays(10);
		Assert.Equal(1, Nexts);
	}

	[Theory]
	[InlineData(1262, Length, true)]   // "next time", to the end
	[InlineData(1262, 1290, false)]    // and a scene after it
	[InlineData(1290, Length, false)]  // a scene, then "next time"
	[InlineData(1100, 1190, false)]    // before the credits
	public void A_marked_preview_right_after_the_credits_is_no_scene(double start, double end, bool countsDown)
	{
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Segments, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "current": null, "segments": [
				{"type": "Outro", "startTicks": {{Ticks(CreditsAt)}}, "endTicks": {{Ticks(1260)}}, "action": "ask", "source": "server"},
				{"type": "Preview", "startTicks": {{Ticks(start)}}, "endTicks": {{Ticks(end)}}, "action": "ask", "source": "server"}]}
			""")));
		Report(CreditsAt - 1);
		Assert.False(_vm.IsNextPromptVisible); // the preview moves no credits
		Plays(3);
		Assert.Equal(countsDown ? 8 : null, _vm.NextCountdown);
		Plays(10);
		Assert.Equal(countsDown ? 1 : 0, Nexts);
	}

	[Fact]
	public void Credits_marked_in_two_parts_with_no_scene_between_them_are_one()
	{
		Assert.Equal(Ticks(1100), MpvControlsViewModel.CreditsToTheEnd(Ticks(Length), [(Ticks(1100), Ticks(CreditsAt - 5)), (Ticks(CreditsAt), Ticks(Length))]));
		Assert.Equal(Ticks(1100), MpvControlsViewModel.CreditsToTheEnd(Ticks(Length), [(Ticks(1100), Ticks(Length + 2)), (Ticks(CreditsAt), Ticks(1210))]));
		// an "Outro" in the first half is not the end credits
		Assert.Null(MpvControlsViewModel.CreditsToTheEnd(Ticks(Length), [(Ticks(300), Ticks(Length))]));
		Assert.Null(MpvControlsViewModel.CreditsToTheEnd(0, [(Ticks(300), Ticks(Length))]));
	}
}
