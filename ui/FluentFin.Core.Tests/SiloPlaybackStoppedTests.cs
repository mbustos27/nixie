using System.Net;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S10): <see cref="ISiloPlayback.Stopped"/> (S7's contract, raised by S5's <see cref="SiloPlays"/>): once per play session,
/// when Silo took its stop or said it had ended it, never for a stop that didn't get through. Without it the live rows never hear that a play
/// ended (Silo's events socket doesn't say so), and Home keeps the spot from before the play.
/// </summary>
public sealed class SiloPlaybackStoppedTests
{
	private sealed class Clock
	{
		public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-02T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
	}

	private sealed record Rig(SiloPlays Plays, SiloPlayback Playback, SiloPlaybackFake Fake, List<SiloPlaybackStopped> Told);

	private static Rig Make()
	{
		var fake = new SiloPlaybackFake();
		var clock = new Clock();
		var playback = new SiloPlayback(new SiloApiTransport(new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base), "token", SiloPlaybackFake.Profile))
		{
			Delay = (wait, _) =>
			{
				clock.Now += wait;
				return Task.CompletedTask;
			},
			Now = () => clock.Now,
		};
		var told = new List<SiloPlaybackStopped>();
		playback.Stopped += (_, e) =>
		{
			lock (told)
			{
				told.Add(e);
			}
		};
		return new Rig(new SiloPlays(playback, "1.11.0") { Now = () => clock.Now }, playback, fake, told);
	}

	private static async Task<SiloPlaySession> StartAsync(Rig rig) => (await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions())).Session!;

	[Fact]
	public async Task AStopSiloTook_IsToldOnce_WithTheSessionAndItsItem()
	{
		var rig = Make();
		var session = await StartAsync(rig);
		await rig.Plays.ProgressAsync(session.SessionId, 40, paused: false);
		Assert.Empty(rig.Told); // a play going on is no end

		var first = rig.Plays.StopAsync(session.SessionId, 41);
		var second = rig.Plays.StopAsync(session.SessionId, 42); // the crash rule's stop beside the backend's
		await Task.WhenAll(first, second);
		await rig.Plays.StopAsync(session.SessionId, 43);         // after it: the first one's receipt
		await rig.Plays.StopAllAsync();

		var told = Assert.Single(rig.Told);
		Assert.Equal((session.SessionId, SiloPlaybackFake.Content), (told.SessionId, told.ContentId));
	}

	[Fact]
	public async Task AStopThatCantGetThrough_IsNeverTold()
	{
		var rig = Make();
		var session = await StartAsync(rig);
		for (var i = 0; i < 50; i++)
		{
			rig.Fake.StopFailures.Enqueue(HttpStatusCode.BadGateway);
		}

		await Assert.ThrowsAsync<SiloException>(() => rig.Plays.StopAsync(session.SessionId, 10));
		Assert.Empty(rig.Told);
	}

	[Theory]
	[InlineData(404, "not_found")]
	[InlineData(410, "playback_session_paused_timeout")]
	[InlineData(410, "playback_session_ended")]
	[InlineData(409, "installation_changed")]
	public async Task ASessionSiloEnded_IsToldOnce_EvenWhenItsStopFollows(int status, string code)
	{
		var rig = Make();
		var session = await StartAsync(rig);
		rig.Fake.ProgressAnswers.Enqueue((status, code));
		Assert.Equal(SiloProgressOutcome.Ended, await rig.Plays.ProgressAsync(session.SessionId, 30, paused: false));
		var told = Assert.Single(rig.Told);
		Assert.Equal((session.SessionId, SiloPlaybackFake.Content), (told.SessionId, told.ContentId));

		await rig.Plays.StopAllAsync(); // the sign-out's stop of a session Silo had ended: nothing told twice
		Assert.Single(rig.Told);
	}

	[Fact]
	public async Task AReplanThatFindsTheSessionEnded_TellsTheOldOne_AndTheNewOneLivesOn()
	{
		var rig = Make();
		var session = await StartAsync(rig);
		rig.Fake.EndEverySession404 = true; // 45 s with no report, or a restart
		var again = await rig.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { ReplanSessionId = session.SessionId, StartSeconds = 90 });
		rig.Fake.EndEverySession404 = false;
		Assert.NotNull(again.Session);
		Assert.NotEqual(session.SessionId, again.Session!.SessionId);
		Assert.Equal(session.SessionId, Assert.Single(rig.Told).SessionId); // the old one ended; the new one goes on
	}

	[Fact]
	public async Task AListenerThatThrows_IsNoProblemOfTheStop()
	{
		var rig = Make();
		rig.Playback.Stopped += (_, _) => throw new InvalidOperationException("a listener's own bug");
		var session = await StartAsync(rig);
		var receipt = await rig.Plays.StopAsync(session.SessionId, 12);
		Assert.Equal("stopped", receipt!.Outcome);
		Assert.Empty(rig.Plays.Open);
	}
}
