using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11.2 (docs\BRIDGE.md §7, "One reporter"): on Silo the start itself opens the play session, so a play the backend let go after Silo
/// planned it (a restart whose load mpv couldn't open: its stop() sends nothing after an aborted load; or a first start that never played)
/// had no stop, and Silo held the session for up to 45 s, refusing the next play on a one-stream account. Now the backend's
/// <c>reported</c> other than <c>sent</c>, for a session Silo's playback here still holds open, is stopped here with its one
/// <c>stop_id</c>. Through the real dispatcher (started, hearing the backend's events) and <see cref="SiloPlays"/> on S5's fake.
/// </summary>
public sealed class SiloLetGoStopTests
{
	private const string Token = "ACCESS-TOKEN-SECRET-77";

	private sealed record Rig(BridgeServerDispatcher Dispatcher, SiloPlays Plays, SiloPlaybackFake Fake, Subject<BridgeEvent> Events);

	private static Rig Make(bool silo = true)
	{
		var fake = new SiloPlaybackFake();
		var api = new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base);
		var plays = new SiloPlays(new SiloPlayback(new SiloApiTransport(api, Token, SiloPlaybackFake.Profile)) { Delay = (_, _) => Task.CompletedTask }, "1.11.2");
		var events = new Subject<BridgeEvent>();
		var backend = new Mock<IMpvBackend>();
		backend.SetupGet(x => x.Events).Returns(events);
		backend.SetupGet(x => x.StatusChanged).Returns(Observable.Never<MpvBackendStatus>());
		var dispatcher = new BridgeServerDispatcher(backend.Object, Mock.Of<IJellyfinClient>(), () => plays, NullLogger<BridgeServerDispatcher>.Instance, () => silo, () => null);
		dispatcher.Start();
		return new Rig(dispatcher, plays, fake, events);
	}

	private static long s_ids;

	private static async Task<JsonObject> Answer(Rig rig, string op, JsonObject args)
	{
		var answer = await rig.Dispatcher.AnswerAsync(new BridgeServerCall(Interlocked.Increment(ref s_ids), op, args, 35_000));
		Assert.True(answer["ok"]!.GetValue<bool>(), answer.ToJsonString());
		return answer;
	}

	private static JsonObject PlayInfo(double startSeconds, string? replanOf = null, int? subtitle = null, string operation = "track_change")
	{
		var body = new JsonObject { ["IsPlayback"] = true, ["StartTimeTicks"] = (long)(startSeconds * TimeSpan.TicksPerSecond) };
		if (subtitle is { } s)
		{
			body["SubtitleStreamIndex"] = s;
		}

		var args = new JsonObject { ["itemId"] = SiloPlaybackFake.Item.ToString("N"), ["body"] = body };
		if (replanOf is not null)
		{
			args["replan"] = new JsonObject { ["playSessionId"] = replanOf, ["operation"] = operation };
		}

		return args;
	}

	private static JsonObject Body(string session, double seconds) =>
		new() { ["body"] = new JsonObject { ["PlaySessionId"] = session, ["ItemId"] = SiloPlaybackFake.Item.ToString("N"), ["PositionTicks"] = (long)(seconds * TimeSpan.TicksPerSecond), ["IsPaused"] = false } };

	private static void Reported(Rig rig, string session, string outcome) =>
		rig.Events.OnNext(new BridgeEvent(Bridge.Events.Reported, new JsonObject { ["itemId"] = SiloPlaybackFake.Item.ToString("N"), ["playSessionId"] = session, ["outcome"] = outcome }));

	private static async Task Until(Func<bool> condition)
	{
		// 1.12: a deadline, not a count of naps (a busy machine stretches each nap); generous, and over as soon as it holds
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (!condition() && waited.Elapsed < TimeSpan.FromSeconds(30))
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	/// <summary>
	/// 1.12: the play is forgotten here only once Silo's answer to the stop is read, a moment after the fake counted the DELETE (on a busy
	/// machine, long enough to see it still open): so the wait is for the state, and what was sent is read after it.
	/// </summary>
	private static Task UntilStopped(Rig rig) => Until(() => rig.Plays.Open.Count == 0 && rig.Fake.To("DELETE", "/playback/").Any());

	[Fact]
	public async Task AReplanSiloTook_WhoseLoadFailed_IsStoppedOnce_AtTheLastSpotSiloTook()
	{
		var rig = Make();
		var session = (string)(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfo(0)))["result"]!["PlaySessionId"]!;
		await Answer(rig, Bridge.ServerOps.SessionProgress, Body(session, 100)); // the last spot Silo took
		// a seek to 15:00 Silo re-anchors (the plan's new stream starts there), and mpv can't load it: the backend sent no stop
		var replanned = await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfo(900, replanOf: session, operation: "seek_reanchor"));
		Assert.Equal(session, (string)replanned["result"]!["PlaySessionId"]!);
		Assert.Equal(900.0, rig.Plays.Session(session)!.LastPosition); // what the replan asked: never the resume point

		Reported(rig, session, "failed");
		await UntilStopped(rig);
		var stop = rig.Fake.To("DELETE", "/playback/").Single();
		Assert.Contains(session, stop.Path, StringComparison.Ordinal);
		Assert.Equal(100.0, stop.Body!["position"]!.GetValue<double>());
		Assert.Empty(rig.Plays.Open);

		Reported(rig, session, "failed"); // said again: nothing sent twice
		await Answer(rig, Bridge.ServerOps.SessionStop, Body(session, 101)); // a late stop of its own: the receipt replayed, not a second
		await Task.Delay(100);
		Assert.Single(rig.Fake.To("DELETE", "/playback/"));
	}

	[Fact]
	public async Task AFirstStartThatNeverPlayed_IsStoppedWithNoSample_SoSilosSavedSpotStays()
	{
		var rig = Make();
		var session = (string)(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfo(0)))["result"]!["PlaySessionId"]!;
		Reported(rig, session, "none"); // the load failed before any report
		await UntilStopped(rig);
		var stop = rig.Fake.To("DELETE", "/playback/").Single();
		Assert.Null(stop.Body!["position"]);
		Assert.Null(stop.Body!["sequence"]);
		Assert.Empty(rig.Plays.Open);
	}

	[Fact]
	public async Task ASentStop_ASessionSiloEnded_AnUnknownOne_OrAJellyfinSignIn_GetNothing()
	{
		var rig = Make();
		var played = (string)(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfo(0)))["result"]!["PlaySessionId"]!;
		await Answer(rig, Bridge.ServerOps.SessionStop, Body(played, 30)); // the backend's own stop
		Reported(rig, played, "sent");
		Reported(rig, "never-seen", "failed");

		var ended = (string)(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfo(0)))["result"]!["PlaySessionId"]!;
		rig.Fake.ProgressAnswers.Enqueue((404, "not_found")); // Silo ended it itself (45 s with no report)
		Assert.False((await rig.Dispatcher.AnswerAsync(new BridgeServerCall(Interlocked.Increment(ref s_ids), Bridge.ServerOps.SessionProgress, Body(ended, 40), 35_000)))["ok"]!.GetValue<bool>());
		Reported(rig, ended, "failed");
		await Task.Delay(150);
		Assert.Single(rig.Fake.To("DELETE", "/playback/")); // the backend's own, only

		var jellyfin = Make(silo: false);
		var open = await jellyfin.Plays.PlayInfoAsync(SiloPlaybackFake.Item, new SiloPlayOptions { StartSeconds = 0 });
		Reported(jellyfin, open.Session!.SessionId, "failed");
		await Task.Delay(150);
		Assert.Empty(jellyfin.Fake.To("DELETE", "/playback/"));
	}
}
