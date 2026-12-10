using System.Text.Json.Nodes;
using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (start): an episode starts before its series' episodes are read; the <c>next</c> event says
/// <c>queueFollows</c> until they are in (docs/BRIDGE.md §5). Next and Previous are on meanwhile (1.14: a press waits for the rest
/// here, saying so, and goes once it is in), named as the button always is; the pill and its countdown wait for a next item that is known; once the
/// rest is in, the controls are as they always were, and an episode that turned out to be alone has neither.
/// </summary>
public sealed class PlayerQueueFollowsTests
{
	private const string Earlier = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee0";
	private const string Item = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee1";
	private const string NextItem = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeee2";

	private DateTimeOffset _now = new(2026, 12, 9, 21, 0, 0, TimeSpan.Zero);
	private readonly List<string> _sent = [];
	private readonly MpvControlsViewModel _vm;

	public PlayerQueueFollowsTests()
	{
		_vm = new MpvControlsViewModel((command, _) =>
		{
			_sent.Add(command);
			return Task.CompletedTask;
		}, () => _now)
		{
			NameItem = id => Task.FromResult<string?>(id == NextItem ? "S1E2 · The Second" : null),
		};
	}

	private static long Ticks(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

	/// <summary>The episode alone, as the backend has it right after the play: its queue is itself.</summary>
	private void StartedAlone(double positionSeconds = 10, double durationSeconds = 1320)
	{
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""
			{"itemId": "{{Item}}", "name": "Pilot", "type": "Episode", "seriesName": "Spike Show", "seasonNumber": 1, "episodeNumber": 1, "runTimeTicks": {{Ticks(durationSeconds)}}}
			""")));
		_vm.OnState(new BridgeState
		{
			State = Bridge.States.Playing,
			ItemId = Item,
			DurationTicks = Ticks(durationSeconds),
			Queue = new BridgeQueue { ItemIds = [Item], Index = 0 },
		});
		_vm.OnPosition(new BridgePosition(Ticks(positionSeconds), Ticks(durationSeconds)));
	}

	private void Next(string json) => _vm.OnEvent(new BridgeEvent(Bridge.Events.Next, JsonNode.Parse(json)));

	private void RestCame()
	{
		_vm.OnState(new BridgeState
		{
			State = Bridge.States.Playing,
			ItemId = Item,
			DurationTicks = _vm.DurationTicks,
			Queue = new BridgeQueue { ItemIds = [Earlier, Item, NextItem], Index = 1 },
		});
		Next($$"""{"itemId": "{{Item}}", "nextItemId": "{{NextItem}}", "previousItemId": "{{Earlier}}", "autoPlay": true}""");
	}

	[Fact]
	public void TheEventSaysSo_AsTheBackendWritesIt()
	{
		var next = new BridgeEvent(Bridge.Events.Next, JsonNode.Parse($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""")).DataAs<BridgeNext>();

		Assert.Equal(new BridgeNext(Item, AutoPlay: false, QueueFollows: true), next);
	}

	[Fact]
	public void WhileTheRestComes_NextAndPreviousAreOn_AndAPressWaitsForIt_SayingSo_ThenGoesOnce()
	{
		StartedAlone();
		Assert.False(_vm.CanNext, "the queue alone says nothing after it");

		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");

		Assert.True(_vm.CanNext);
		Assert.True(_vm.CanPrevious);
		Assert.True(_vm.ShowsNext);
		Assert.Equal("Next episode", _vm.NextToolTip);
		Assert.Equal("Next episode", _vm.NextButtonName);
		Assert.Equal("Previous episode", _vm.PreviousName);
		// Nixie 1.14 (1.13's known issue, BH-113 m2): held here, not in the backend's play worker (its audio switches waited behind it)
		_vm.Next();
		_vm.Next(); // pressed again while it waits: still one
		Assert.Empty(_sent);
		Assert.True(_vm.ToastVisible);
		Assert.Equal("Loading the next episode…", _vm.ToastText);
		_vm.SetAudio(2);
		Assert.Equal([Bridge.Commands.SetAudio], _sent); // an audio switch meanwhile goes at once

		RestCame();

		Assert.Equal([Bridge.Commands.SetAudio, Bridge.Commands.Next], _sent);
		RestCame(); // the event again: nothing more
		Assert.Equal([Bridge.Commands.SetAudio, Bridge.Commands.Next], _sent);
	}

	[Fact]
	public void APreviousPressedFirst_WaitsAndGoesToo()
	{
		StartedAlone();
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");

		_vm.Previous();
		Assert.Empty(_sent);
		Assert.Equal("Loading the previous episode…", _vm.ToastText);
		RestCame();

		Assert.Equal([Bridge.Commands.Previous], _sent);
	}

	[Fact]
	public void ALongShowsRest_ThatOutlastsTheBackendsWait_KeepsNextOn_AndAPressGoesWhenItComes()
	{
		// Nixie 1.14 (BH-113 m2): the backend's wait for the rest ends at 20 s (its next event drops queueFollows); the page still
		// reads a long show's seasons. 1.13: Next turned "No next episode", and a press made before did nothing, 20 s later
		StartedAlone();
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true, "queueFollows": true}""");
		_vm.Next();

		Next($$"""{"itemId": "{{Item}}", "autoPlay": true}"""); // the backend's wait ended, the rest still read

		Assert.True(_vm.CanNext);
		Assert.True(_vm.CanPrevious);
		Assert.Equal("Next episode", _vm.NextToolTip);
		Assert.Empty(_sent);
		_now += TimeSpan.FromSeconds(30);
		_vm.Tick();
		Assert.False(_vm.IsNextPromptVisible, "no pill for a next not known yet");
		Assert.Null(_vm.NextCountdown);

		RestCame(); // the page's set_queue went in: the backend names the neighbours
		_vm.RestEnded(Item, queued: true);

		Assert.Equal([Bridge.Commands.Next], _sent);
	}

	[Fact]
	public void ALongShowsRest_ThatTurnsOutAlone_EndsAHeldPress_SayingWhy()
	{
		StartedAlone();
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true, "queueFollows": true}""");
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true}"""); // the backend's wait ended
		_vm.Next();

		_vm.RestEnded(Item, queued: false); // the episode alone (the series lists it as its last, say)

		Assert.Empty(_sent);
		Assert.False(_vm.CanNext);
		Assert.Equal("No next episode", _vm.NextToolTip);
		Assert.True(_vm.ToastVisible);
		Assert.Equal("No next episode", _vm.ToastText);
	}

	[Fact]
	public void ARestThatCouldntBeRead_EndsAHeldPress_SayingWhy()
	{
		StartedAlone();
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true, "queueFollows": true}""");
		_vm.Next();

		_vm.NextCouldntLoad(Item); // asked twice; then the episode alone goes to the backend
		_vm.RestEnded(Item, queued: false);
		Assert.Empty(_sent);
		Assert.Equal("Loading the next episode…", _vm.ToastText); // the backend still waits for it
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true}""");

		Assert.Empty(_sent);
		Assert.True(_vm.CanNext);
		Assert.Equal(MpvControlsViewModel.CouldntLoadNext, _vm.ToastText);
		Assert.Equal(MpvControlsViewModel.CouldntLoadNext, _vm.NextToolTip);
	}

	[Fact]
	public void AHeldPress_EndsWithItsItem()
	{
		// Nixie 1.14 (the review's Minor 1): the item ended while the press waited; the late rest must not send it
		StartedAlone();
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");
		_vm.Next();

		_vm.OnEvent(new BridgeEvent(Bridge.Events.Ended, JsonNode.Parse($$"""{"itemId": "{{Item}}", "reason": "eof"}""")));
		RestCame();

		Assert.Empty(_sent);
	}

	[Fact]
	public void AHeldPress_EndsWithAnyItemEvent_TheSameItemAgainToo()
	{
		StartedAlone();
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");
		_vm.Next();

		StartedAlone(); // the item announced again (a restart for a track change)
		RestCame();

		Assert.Empty(_sent);
	}

	[Fact]
	public void AHeldPress_AtTheItemsEnd_IsLeftToTheBackendsOwnAdvance()
	{
		// Nixie 1.14 (the review's Minor 1): at its end, with auto-play, the backend plays the next by itself as the rest comes; the
		// held Next reached it after that and skipped an episode
		StartedAlone(positionSeconds: 1319.5);
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true, "queueFollows": true}""");
		_vm.Next();

		RestCame(); // its next event says autoPlay

		Assert.Empty(_sent);
	}

	[Fact]
	public void AHeldPress_IsItsItemsOwn()
	{
		StartedAlone();
		_vm.RestComes(Item);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");
		_vm.Next();

		// another item plays (a play from elsewhere): its own queue, its next named at once
		_vm.OnEvent(new BridgeEvent(Bridge.Events.Item, JsonNode.Parse($$"""
			{"itemId": "{{Earlier}}", "name": "Other", "type": "Episode", "seriesName": "Spike Show", "seasonNumber": 1, "episodeNumber": 0, "runTimeTicks": {{Ticks(1320)}}}
			""")));
		Next($$"""{"itemId": "{{Earlier}}", "nextItemId": "{{Item}}", "autoPlay": false}""");
		_vm.RestEnded(Item, queued: true);

		Assert.Empty(_sent);
		Assert.True(_vm.CanNext);
	}

	[Fact]
	public async Task OnceTheRestIsIn_TheControlsAreAsAlways_TheNextNamed()
	{
		StartedAlone();
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");

		RestCame();
		await Task.Yield();

		Assert.True(_vm.CanNext);
		Assert.True(_vm.CanPrevious);
		Assert.Equal("Next: S1E2 · The Second", _vm.NextToolTip);
		Assert.Equal("Next episode: S1E2 · The Second", _vm.NextButtonName);
	}

	[Fact]
	public void AnEpisodeThatTurnsOutAlone_HasNeitherOnceItIsKnown()
	{
		StartedAlone();
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false, "queueFollows": true}""");

		Next($$"""{"itemId": "{{Item}}", "autoPlay": false}""");

		Assert.False(_vm.CanNext);
		Assert.False(_vm.CanPrevious);
		Assert.Equal("No next episode", _vm.NextToolTip);
		_vm.Next();
		_vm.Previous();
		Assert.Empty(_sent);
	}

	[Fact]
	public void ResumedInItsLastSeconds_ThePillWaitsForANextThatIsKnown()
	{
		// an episode resumed 10 s from its end: no countdown to a next that may not be there
		StartedAlone(positionSeconds: 1310);
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true, "queueFollows": true}""");
		for (var i = 0; i < 3; i++)
		{
			_now += TimeSpan.FromSeconds(0.5);
			_vm.Tick();
			Assert.False(_vm.IsNextPromptVisible, $"step {i}");
			Assert.Null(_vm.NextCountdown);
		}

		RestCame();

		Assert.True(_vm.IsNextPromptVisible, "the next is known: the pill as always");
		Assert.Empty(_sent);
	}

	[Fact]
	public void EpisodesThatCouldntBeRead_LeaveNextOn_SayingSo_AndAPressSaysItAgain()
	{
		// Nixie 1.14 (1.13's known issue: the episode played with no Next and no word why): the page read the series' episodes twice
		// and couldn't, so it hands the episode alone over, having told the controls first
		StartedAlone(positionSeconds: 1310); // in its last seconds: no pill, no countdown to a next that isn't there
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true, "queueFollows": true}""");

		_vm.NextCouldntLoad(Item);
		Assert.Equal("Next episode", _vm.NextToolTip); // still coming, as far as the backend says
		Next($$"""{"itemId": "{{Item}}", "autoPlay": true}""");

		Assert.True(_vm.CanNext);
		Assert.True(_vm.ShowsNext);
		Assert.Equal(MpvControlsViewModel.CouldntLoadNext, _vm.NextToolTip);
		Assert.False(_vm.CanPrevious);
		for (var i = 0; i < 3; i++)
		{
			_now += TimeSpan.FromSeconds(0.5);
			_vm.Tick();
			Assert.False(_vm.IsNextPromptVisible, $"step {i}");
			Assert.Null(_vm.NextCountdown);
		}

		_vm.Next();
		Assert.Empty(_sent); // the backend has no next
		Assert.True(_vm.ToastVisible);
		Assert.Equal("Couldn't load the next episode", _vm.ToastText);
		_now += TimeSpan.FromSeconds(2);
		_vm.Tick();
		Assert.True(_vm.ToastVisible, "gone before it could be read");
		_now += TimeSpan.FromSeconds(1.5);
		_vm.Tick();
		Assert.False(_vm.ToastVisible);
	}

	[Fact]
	public void EpisodesThatCouldntBeRead_SaySoOnlyForTheirOwnItem()
	{
		StartedAlone();
		_vm.NextCouldntLoad(NextItem); // another item's (a play since)
		Next($$"""{"itemId": "{{Item}}", "autoPlay": false}""");

		Assert.False(_vm.CanNext);
		Assert.Equal("No next episode", _vm.NextToolTip);
	}
}
