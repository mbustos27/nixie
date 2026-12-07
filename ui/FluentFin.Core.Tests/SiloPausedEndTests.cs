using System.Globalization;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Tests.Journal;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 hotfix (docs\BRIDGE.md §7, "A session Silo ended"): Silo ends a play session that stays paused too long
/// (<c>410 playback_session_paused_timeout</c>). The backend restarted it and played on, unwatched (the owner's 6 Dec log: 7 times). The UI's
/// part: it answers the end <c>not_found</c> and starts nothing by itself (no start, no stream-link restart); it makes one new start, at the
/// spot the backend asks, only when the backend asks (Play, a seek); and the ended play, reported <c>sent</c>, keeps its Journal entry.
/// </summary>
public sealed class SiloPausedEndTests
{
	private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-06T21:00:00Z", CultureInfo.InvariantCulture);

	private sealed class Clock
	{
		public DateTimeOffset Now = T0;
	}

	private sealed record Rig(BridgeServerDispatcher Dispatcher, SiloPlays Plays, SiloPlaybackFake Fake, Clock Clock,
		System.Collections.Concurrent.ConcurrentQueue<string> Sent);

	private static Rig Make(TimeSpan? life = null)
	{
		var clock = new Clock();
		var fake = new SiloPlaybackFake { StreamLife = life ?? TimeSpan.FromHours(24), Now = () => clock.Now };
		var api = new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base);
		var playback = new SiloPlayback(new SiloApiTransport(api, "ACCESS-TOKEN-SECRET-77", SiloPlaybackFake.Profile)) { Delay = (_, _) => Task.CompletedTask, Now = () => clock.Now };
		var plays = new SiloPlays(playback, "1.12.2") { Now = () => clock.Now };
		var sent = new System.Collections.Concurrent.ConcurrentQueue<string>();
		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<JsonObject?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.Callback<string, JsonObject?, TimeSpan?, CancellationToken>((command, _, _, _) => sent.Enqueue(command))
			.ReturnsAsync((JsonNode?)new JsonObject { ["restarted"] = true });
		var dispatcher = new BridgeServerDispatcher(backend.Object, Mock.Of<IJellyfinClient>(), () => plays, NullLogger<BridgeServerDispatcher>.Instance, () => true, () => null);
		return new Rig(dispatcher, plays, fake, clock, sent);
	}

	private static long s_ids;

	private static Task<JsonObject> Call(Rig rig, string op, JsonObject args) =>
		rig.Dispatcher.AnswerAsync(new BridgeServerCall(Interlocked.Increment(ref s_ids), op, args, 35_000));

	private static async Task<string> PlayInfo(Rig rig, double startSeconds, string? replanOf = null, string operation = "failure_recovery")
	{
		var args = new JsonObject
		{
			["itemId"] = SiloPlaybackFake.Item.ToString("N"),
			["body"] = new JsonObject { ["IsPlayback"] = true, ["StartTimeTicks"] = (long)(startSeconds * TimeSpan.TicksPerSecond) },
		};
		if (replanOf is not null)
		{
			args["replan"] = new JsonObject { ["playSessionId"] = replanOf, ["operation"] = operation };
		}

		var answer = await Call(rig, Bridge.ServerOps.GetPlayInfo, args);
		Assert.True(answer["ok"]!.GetValue<bool>(), answer.ToJsonString());
		return (string)answer["result"]!["PlaySessionId"]!;
	}

	private static async Task<string?> Report(Rig rig, string session, double seconds, bool paused)
	{
		var answer = await Call(rig, Bridge.ServerOps.SessionProgress, new JsonObject
		{
			["body"] = new JsonObject
			{
				["PlaySessionId"] = session, ["ItemId"] = SiloPlaybackFake.Item.ToString("N"),
				["PositionTicks"] = (long)(seconds * TimeSpan.TicksPerSecond), ["IsPaused"] = paused,
			},
		});
		return answer["ok"]!.GetValue<bool>() ? null : (string?)answer["error"]!["code"];
	}

	private static List<JsonObject> Starts(Rig rig) => [.. rig.Fake.To("POST", "/playback/start").Select(x => x.Body!)];

	/// <summary>Playing, then paused at 754 s, then Silo's paused timeout: the progress after it is answered not_found.</summary>
	private static async Task<string> PausedOut(Rig rig)
	{
		var session = await PlayInfo(rig, 0);
		Assert.Null(await Report(rig, session, 750, paused: false));
		Assert.Null(await Report(rig, session, 754, paused: true));
		rig.Fake.ProgressAnswers.Enqueue((410, "playback_session_paused_timeout"));
		Assert.Equal("not_found", await Report(rig, session, 754, paused: true));
		return session;
	}

	[Fact]
	public async Task APausedTimeout_IsNotFound_AndTheUiStartsNothingByItself()
	{
		var rig = Make();
		var session = await PausedOut(rig);
		Assert.Equal(SiloPlayEnd.PausedTimeout, rig.Plays.Session(session)!.Ended);
		var progress = rig.Fake.To("POST", "/progress").Count();

		// a report already on its way: answered here, nothing more sent to Silo for the ended session
		Assert.Equal("not_found", await Report(rig, session, 754, paused: true));
		await Task.Delay(50);
		Assert.Equal(progress, rig.Fake.To("POST", "/progress").Count());
		Assert.Single(Starts(rig));
		Assert.Empty(rig.Fake.To("POST", "/replan"));
		Assert.Empty(rig.Fake.To("DELETE", "/playback/"));
		Assert.Empty(rig.Sent); // nothing asked of the backend either
	}

	[Fact]
	public async Task ThenPlay_IsOneNewStart_AtTheSpot()
	{
		var rig = Make();
		var session = await PausedOut(rig);
		var fresh = await PlayInfo(rig, 754, replanOf: session); // the backend's restart on Play: a replan of the ended session
		Assert.NotEqual(session, fresh);
		var starts = Starts(rig);
		Assert.Equal(2, starts.Count);
		Assert.Equal(754.0, starts[1]["start_position"]!.GetValue<double>());
		Assert.Empty(rig.Fake.To("POST", "/replan")); // the ended one isn't replanned: a new start
		Assert.Null(rig.Plays.Session(session)); // the old one is gone here
		Assert.Null(await Report(rig, fresh, 760, paused: false)); // and the new one reports
	}

	[Fact]
	public async Task ThenASeek_IsOneNewStart_AtItsTarget()
	{
		var rig = Make();
		var session = await PausedOut(rig);
		var fresh = await PlayInfo(rig, 1800, replanOf: session, operation: "seek_reanchor");
		Assert.NotEqual(session, fresh);
		var starts = Starts(rig);
		Assert.Equal(2, starts.Count);
		Assert.Equal(1800.0, starts[1]["start_position"]!.GetValue<double>());
	}

	[Fact]
	public async Task APlayingSessionSiloForgot_IsNotFound_AndTheBackendsRestartIsOneNewStart()
	{
		var rig = Make();
		var session = await PlayInfo(rig, 0);
		Assert.Null(await Report(rig, session, 300, paused: false));
		rig.Fake.ProgressAnswers.Enqueue((404, "not_found"));
		Assert.Equal("not_found", await Report(rig, session, 305, paused: false));
		Assert.Equal(SiloPlayEnd.Expired, rig.Plays.Session(session)!.Ended);
		var fresh = await PlayInfo(rig, 305, replanOf: session);
		Assert.NotEqual(session, fresh);
		Assert.Equal(2, Starts(rig).Count);
		Assert.Empty(rig.Sent);
	}

	[Fact]
	public async Task AStreamLinkComingDue_ForAPlaySiloEnded_AsksTheBackendForNoRestart()
	{
		// the 1.11.1 stream-link restart rides on the reports; one that comes due just as Silo ends the play (the event already on its
		// way) would open a new session by itself
		var rig = Make();
		var session = await PausedOut(rig);
		await rig.Dispatcher.RefreshStreamAsync(session);
		Assert.Empty(rig.Sent);
		Assert.Single(Starts(rig));

		// a live one still asks
		var other = await PlayInfo(rig, 0);
		await rig.Dispatcher.RefreshStreamAsync(other);
		Assert.Equal(new[] { Bridge.Commands.RefreshStream }, rig.Sent);
	}

	[Fact]
	public void TheEndedPlay_ReportedSent_KeepsItsJournalEntry()
	{
		// the backend's events for: played to 40:00, paused, Silo's paused timeout (reported sent at once), Play 2 h later (a new
		// session from 40:00), played to the end. The ended session closes as sent (not "failed": the Journal dropped those), and the
		// play that finishes is logged
		var item = Guid.Parse("13000000-0000-0000-0000-000000000013");
		var duration = 45 * Events.Minute;
		var tracker = new PlaySessionTracker();
		var completed = new List<PlayCompleted>();
		void Feed(BridgeEvent e) => completed.AddRange(tracker.Handle(e, T0).OfType<PlayCompleted>());

		Feed(Events.Item(item, runTimeTicks: duration));
		Feed(Events.State("playing", item, "s1", duration));
		foreach (var e in Events.Play(0, 40 * Events.Minute, duration))
		{
			Feed(e);
		}

		Feed(Events.State("paused", item, "s1", duration));
		Feed(Events.Reported(item, "s1", BridgeReported.Sent));
		Feed(Events.State("paused", item, "s1", duration)); // still shown paused on its frame: stays closed
		Feed(Events.State("playing", item, "s2", duration));
		foreach (var e in Events.Play(40 * Events.Minute, duration, duration))
		{
			Feed(e);
		}

		Feed(Events.Ended(item, "eof"));
		Feed(Events.Reported(item, "s2", BridgeReported.Sent));

		Assert.Equal(new[] { "s1", "s2" }, completed.Select(x => x.PlaySessionId));
		Assert.Equal(BridgeReported.Sent, completed[0].Outcome);
		var notPlayed = new JournalUserData(false, 0, null);
		var played = new JournalUserData(true, 1, T0);
		Assert.False(AutoLogRules.Decide(completed[0], notPlayed, notPlayed, canAskServer: true).Log); // paused mid-episode: not a finish
		var finish = AutoLogRules.Decide(completed[1], notPlayed, played, canAskServer: true);
		Assert.True(finish.Log, finish.Reason);
		Assert.True(finish.OnServer);
	}
}
