using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.11 (silo, S5): the review's Minors 3 to 5, the stop (<see cref="SiloPlaybackReviewTests"/>).</summary>
public sealed partial class SiloPlaybackReviewTests
{
	// ---- Minor 3: a stop beside a replan ----

	[Fact]
	public async Task ARestartOfAStoppedPlay_IsRefused_NeverANewSession()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await rig.Plays.StopAsync(session.SessionId, 30);
		var again = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, StartSeconds = 31 });
		Assert.Null(again.Session);
		Assert.Equal("stopped", again.Refusal!.Reason);
		Assert.Single(rig.Fake.To("POST", "/playback/start")); // no orphan session behind the stop
		Assert.Empty(rig.Fake.To("POST", "/replan"));
	}

	// ---- Minor 4: a stop has its own bound, and one that failed is sent again ----

	[Fact]
	public async Task AStopsFirstCaller_GivingUp_DoesntCancelTheStop()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		// 1.12: the stop is held on its way, so the first caller gives up while it's still going (on a busy machine it could finish
		// before the caller's wait began, and a finished stop answers even a caller that gave up)
		rig.Fake.HoldStops = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		using var gone = new CancellationTokenSource();
		await gone.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Plays.StopAsync(session.SessionId, 20, cancellationToken: gone.Token));
		var second = rig.Plays.StopAsync(session.SessionId, 21);
		rig.Fake.HoldStops.SetResult();
		var receipt = await second;
		Assert.Equal("stopped", receipt!.Outcome);
		Assert.Single(rig.Fake.To("DELETE", "/playback/"));
	}

	[Fact]
	public async Task AStopThatFailed_IsSentAgain_WithTheSameStopId()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		for (var i = 0; i < 50; i++)
		{
			rig.Fake.StopFailures.Enqueue(HttpStatusCode.BadGateway);
		}

		await Assert.ThrowsAsync<SiloException>(() => rig.Plays.StopAsync(session.SessionId, 10));
		Assert.Equal(SiloProgressOutcome.Ended, await rig.Plays.ProgressAsync(session.SessionId, 12, false)); // its reports are over
		Assert.Empty(rig.Fake.To("POST", "/progress"));
		rig.Fake.StopFailures.Clear();
		var receipt = await rig.Plays.StopAsync(session.SessionId, 10); // closing, or the crash rule: sent again, not the failure cached
		Assert.Equal("stopped", receipt!.Outcome);
		Assert.Single(rig.Fake.To("DELETE", "/playback/").Select(x => (string)x.Body!["stop_id"]!).Distinct());
	}

	// ---- Minor 5: no sample after the stop's ----

	[Fact]
	public async Task NoSample_IsTakenAfterTheStop()
	{
		var rig = Make();
		var session = (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;
		await rig.Plays.ProgressAsync(session.SessionId, 5, false);
		// 1.12: the stop is held on its way, so the heartbeat comes while it's going (on a busy machine the stop could be answered first,
		// and a session already stopped is no longer known here: Unknown, not Ended)
		rig.Fake.HoldStops = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var stop = rig.Plays.StopAsync(session.SessionId, 6);
		Assert.Equal(SiloProgressOutcome.Ended, await rig.Plays.ProgressAsync(session.SessionId, 7, false)); // a heartbeat right behind the stop
		rig.Fake.HoldStops.SetResult();
		await stop;
		var sequences = rig.Fake.To("POST", "/progress").Select(x => (long)x.Body!["sequence"]!).ToList();
		var stopSequence = (long)rig.Fake.To("DELETE", "/playback/").Single().Body!["sequence"]!;
		Assert.All(sequences, s => Assert.True(s < stopSequence));
	}

}
