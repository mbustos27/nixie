using System.Globalization;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11.1 (docs\BRIDGE.md §7, "A stream link that runs out"): a plan's stream URL carries a signed reference (<c>st</c>) that lives
/// with its plan, 24 h at most, and neither mpv's open GET nor a built-in player can take a new URL mid-stream. So 90 s before it runs out
/// the play restarts at its spot on a new plan: mpv through the bridge's <c>refresh_stream</c> (the backend asks a <c>seek_reanchor</c>
/// replan), a built-in player by its own reopen. Against S5's fake of Silo's routes with short-lived links.
/// </summary>
public sealed class SiloStreamLinkTests
{
	private const string Token = "ACCESS-TOKEN-SECRET-77";
	private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-02T08:00:00Z", CultureInfo.InvariantCulture);

	private sealed class Clock
	{
		public DateTimeOffset Now = T0;
	}

	private sealed record Rig(BridgeServerDispatcher Dispatcher, SiloPlays Plays, SiloPlaybackFake Fake, Clock Clock, System.Collections.Concurrent.ConcurrentQueue<(string Command, JsonObject? Args)> Sent)
	{
		public CoreListLogger<SiloPlays> Log { get; init; } = new();
	}

	private static Rig Make(TimeSpan life, bool keepLink = false, DateTimeOffset? fixedLink = null)
	{
		var clock = new Clock();
		var log = new CoreListLogger<SiloPlays>();
		var fake = new SiloPlaybackFake { StreamLife = life, KeepLinkOnReplan = keepLink, FixedLinkExpiry = fixedLink, Now = () => clock.Now };
		var api = new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base);
		var playback = new SiloPlayback(new SiloApiTransport(api, Token, SiloPlaybackFake.Profile)) { Delay = (_, _) => Task.CompletedTask, Now = () => clock.Now };
		var plays = new SiloPlays(playback, "1.11.1", log) { Now = () => clock.Now };
		var sent = new System.Collections.Concurrent.ConcurrentQueue<(string, JsonObject?)>();
		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<JsonObject?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.Callback<string, JsonObject?, TimeSpan?, CancellationToken>((command, args, _, _) => sent.Enqueue((command, args?.DeepClone() as JsonObject)))
			.ReturnsAsync((JsonNode?)new JsonObject { ["restarted"] = true });
		var dispatcher = new BridgeServerDispatcher(backend.Object, Mock.Of<IJellyfinClient>(), () => plays, NullLogger<BridgeServerDispatcher>.Instance, () => true, () => null);
		return new Rig(dispatcher, plays, fake, clock, sent) { Log = log };
	}

	private static long s_ids;

	private static async Task<JsonObject> Answer(Rig rig, string op, JsonObject args)
	{
		var answer = await rig.Dispatcher.AnswerAsync(new BridgeServerCall(Interlocked.Increment(ref s_ids), op, args, 35_000));
		Assert.True(answer["ok"]!.GetValue<bool>(), answer.ToJsonString());
		return answer;
	}

	private static JsonObject PlayInfoArgs(double startSeconds, string? replanOf = null)
	{
		var args = new JsonObject
		{
			["itemId"] = SiloPlaybackFake.Item.ToString("N"),
			["body"] = new JsonObject { ["IsPlayback"] = true, ["StartTimeTicks"] = (long)(startSeconds * TimeSpan.TicksPerSecond) },
		};
		if (replanOf is not null)
		{
			args["replan"] = new JsonObject { ["playSessionId"] = replanOf, ["operation"] = "seek_reanchor" };
		}

		return args;
	}

	private static Task<JsonObject> Report(Rig rig, string session, double seconds, bool paused = false) =>
		Answer(rig, Bridge.ServerOps.SessionProgress, new JsonObject
		{
			["body"] = new JsonObject { ["PlaySessionId"] = session, ["ItemId"] = SiloPlaybackFake.Item.ToString("N"), ["PositionTicks"] = (long)(seconds * TimeSpan.TicksPerSecond), ["IsPaused"] = paused },
		});

	private static (string Session, string Url, DateTimeOffset Expires) Plan(JsonObject answer)
	{
		var result = (JsonObject)answer["result"]!;
		var source = (JsonObject)result["MediaSources"]![0]!;
		return ((string)result["PlaySessionId"]!, (string)source["TranscodingUrl"]!,
			DateTimeOffset.Parse((string)source["NixieSilo"]!["expiresAt"]!, CultureInfo.InvariantCulture));
	}

	private static List<(string Command, JsonObject? Args)> SentOf(Rig rig) => [.. rig.Sent];

	private static async Task WaitFor(Func<bool> condition)
	{
		// 1.23.6: a deadline of 30 s, over as soon as it holds (it gave up after 200 naps, about 2 s)
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !condition() && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	// ---- mpv, through the bridge ----

	[Fact]
	public async Task OnTheBridge_ALinkAboutToRunOut_RestartsMpvAtItsSpot_OnANewPlanWithANewLink_OncePerPlan()
	{
		var rig = Make(TimeSpan.FromHours(24));
		var (session, firstUrl, firstExpires) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(0)));
		Assert.Equal(T0.AddHours(24), firstExpires);

		rig.Clock.Now = T0.AddHours(12);
		await Report(rig, session, 12 * 3600);
		await Task.Delay(50);
		Assert.Empty(SentOf(rig)); // not due: 23 h 58 m 30 s of 24 h

		rig.Clock.Now = firstExpires - TimeSpan.FromSeconds(80);
		await Report(rig, session, 86_300);
		await WaitFor(() => SentOf(rig).Count == 1);
		var (command, args) = SentOf(rig)[0];
		Assert.Equal(Bridge.Commands.RefreshStream, command);
		Assert.Equal(new JsonObject { ["playSessionId"] = session }.ToJsonString(), args!.ToJsonString());
		await Report(rig, session, 86_305);
		await Task.Delay(50);
		Assert.Single(SentOf(rig)); // once for that link

		// the backend's restart: get_play_info with replan seek_reanchor, at the item's position
		var (again, newUrl, newExpires) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(86_306, replanOf: session)));
		Assert.Equal(session, again);
		Assert.NotEqual(firstUrl, newUrl); // a new signed reference
		Assert.True(newExpires > firstExpires);
		var replan = Assert.Single(rig.Fake.To("POST", "/replan"));
		Assert.Equal(("seek_reanchor", 86_306.0), ((string)replan.Body!["operation"]!, replan.Body["position_seconds"]!.GetValue<double>()));
		Assert.Empty(rig.Fake.To("DELETE", "/playback/")); // the same session goes on: nothing stopped

		await Report(rig, session, 86_310);
		await Task.Delay(50);
		Assert.Single(SentOf(rig)); // the new plan's link is new

		rig.Clock.Now = newExpires - TimeSpan.FromSeconds(60); // and a day later, again
		await Report(rig, session, 172_000);
		await WaitFor(() => SentOf(rig).Count == 2);
	}

	[Fact]
	public async Task AShortLivedLink_IsNeverMadeNewInItsPlansFirstHalf_SoItNeverLoops()
	{
		var rig = Make(TimeSpan.FromSeconds(60));
		var (session, _, expires) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(0)));
		rig.Clock.Now = T0.AddSeconds(5); // already within 90 s of its end, but in its first half
		await Report(rig, session, 5);
		await Task.Delay(50);
		Assert.Empty(SentOf(rig));

		rig.Clock.Now = T0.AddSeconds(31);
		await Report(rig, session, 31);
		await WaitFor(() => SentOf(rig).Count == 1);
		var (_, _, newExpires) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(31, replanOf: session)));
		Assert.Equal(T0.AddSeconds(91), newExpires);

		rig.Clock.Now = T0.AddSeconds(32);
		await Report(rig, session, 32);
		await Task.Delay(50);
		Assert.Single(SentOf(rig)); // not at once again: at half the new plan's time
		rig.Clock.Now = T0.AddSeconds(62);
		await Report(rig, session, 62);
		await WaitFor(() => SentOf(rig).Count == 2);
		Assert.True(expires < newExpires);
	}

	[Fact]
	public async Task WhenSiloKeepsTheOldLimit_ANewSessionTakesOverFromTheSameSpot_AndTheOldOneIsStopped()
	{
		var rig = Make(TimeSpan.FromHours(24), keepLink: true);
		var (session, _, expires) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(0)));
		rig.Clock.Now = expires - TimeSpan.FromSeconds(80);
		await Report(rig, session, 86_300);
		await WaitFor(() => SentOf(rig).Count == 1);

		var (next, url, nextExpires) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(86_301, replanOf: session)));
		Assert.NotEqual(session, next); // the backend takes it as any replan's answer
		Assert.True(nextExpires > expires);
		Assert.Contains("st=", url, StringComparison.Ordinal);
		var stop = Assert.Single(rig.Fake.To("DELETE", "/playback/"));
		Assert.Contains(session, stop.Path, StringComparison.Ordinal);
		Assert.Equal(86_301.0, stop.Body!["position"]!.GetValue<double>());
		var starts = rig.Fake.To("POST", "/playback/start").ToList();
		Assert.Equal(2, starts.Count);
		Assert.Equal(86_301.0, starts[1].Body!["start_position"]!.GetValue<double>());
		Assert.Null(rig.Plays.Session(session));
		Assert.NotNull(rig.Plays.Session(next));
	}

	// the review's Minor 5: a new session's link that ends no later either is restarted once, never on every report after it
	[Fact]
	public async Task WhenEvenANewSessionsLinkEndsNoLater_ThePlayIsRestartedOnce_AndSaysSo()
	{
		var end = T0.AddHours(24);
		var rig = Make(TimeSpan.FromHours(24), keepLink: true, fixedLink: end);
		var (session, _, _) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(0)));
		rig.Clock.Now = end - TimeSpan.FromSeconds(80);
		await Report(rig, session, 86_300);
		await WaitFor(() => SentOf(rig).Count == 1);

		var (next, _, nextEnd) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(86_301, replanOf: session)));
		Assert.NotEqual(session, next); // the fallback once
		Assert.Equal(end, nextEnd);
		Assert.Contains(rig.Log.Entries, e => e.Message.Contains("no more restarts for this play", StringComparison.Ordinal));

		foreach (var at in new[] { 40, 30, 20, 10 }) // past the new plan's half, up to its end: reports go on, no restart
		{
			rig.Clock.Now = end - TimeSpan.FromSeconds(at);
			await Report(rig, next, 86_400 - at);
		}

		await Task.Delay(100);
		Assert.Single(SentOf(rig));
		Assert.Equal(2, rig.Fake.To("POST", "/playback/start").Count());
	}

	// ---- the built-in players ----

	[Fact]
	public async Task ABuiltInPlayersLink_IsToldToItsPage_NeverToTheBridge_AndReopensOnANewPlanAtItsSpot()
	{
		var rig = Make(TimeSpan.FromHours(24));
		var client = new SiloClient();
		client.UsePlayback(rig.Plays, builtInPlayer: () => SiloPlayer.WindowsMediaPlayer);
		client.UsePlayback(rig.Plays, builtInPlayer: () => SiloPlayer.WindowsMediaPlayer); // wired twice: still told once
		var due = new List<SiloStreamRefreshed>();
		client.StreamDue += (_, e) => due.Add(e);
		var dto = new BaseItemDto { Id = SiloPlaybackFake.Item, Type = BaseItemDto_Type.Episode, MediaType = BaseItemDto_MediaType.Video };
		var media = await client.GetMediaUrl(dto);
		Assert.NotNull(media);
		// the bridge's dispatcher hears these plays (it carries an mpv play's reports): a built-in player's link is never sent to the backend
		var (mpvSession, _, _) = Plan(await Answer(rig, Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(0)));

		rig.Clock.Now = T0.AddHours(24) - TimeSpan.FromSeconds(80);
		await client.Progress(new PlaybackProgressInfo { SessionId = media!.PlaybackSessionId, PositionTicks = TimeSpan.FromSeconds(86_300).Ticks });
		await WaitFor(() => due.Count == 1);
		Assert.Equal((media.PlaybackSessionId, SiloPlayer.WindowsMediaPlayer, SiloPlaybackFake.Item), (due[0].SessionId, due[0].Player, due[0].ItemId));
		await Task.Delay(50);
		Assert.Empty(SentOf(rig));

		var fresh = await client.RestreamAsync(media.PlaybackSessionId, TimeSpan.FromSeconds(86_302));
		Assert.NotNull(fresh);
		Assert.Equal(media.PlaybackSessionId, fresh!.PlaybackSessionId);
		Assert.NotEqual(media.Uri, fresh.Uri);
		var replan = Assert.Single(rig.Fake.To("POST", "/replan"));
		Assert.Equal(("seek_reanchor", 86_302.0), ((string)replan.Body!["operation"]!, replan.Body["position_seconds"]!.GetValue<double>()));

		// mpv's own session: told to the bridge, never to a built-in player's page
		await Report(rig, mpvSession, 86_300);
		await WaitFor(() => SentOf(rig).Count == 1);
		Assert.Single(due);
		Assert.Null(await client.RestreamAsync(mpvSession, TimeSpan.Zero)); // not a built-in player's: nothing
	}

	[Fact]
	public async Task ABuiltInPlayersReopen_WhenSiloKeepsTheOldLimit_StopsTheNewSessionAtTheEnd_NotTheOldOne()
	{
		var rig = Make(TimeSpan.FromHours(24), keepLink: true);
		var client = new SiloClient();
		client.UsePlayback(rig.Plays);
		var dto = new BaseItemDto { Id = SiloPlaybackFake.Item, Type = BaseItemDto_Type.Episode, MediaType = BaseItemDto_MediaType.Video };
		var media = (await client.GetMediaUrl(dto))!;
		rig.Clock.Now = T0.AddHours(24) - TimeSpan.FromSeconds(80);
		await client.Progress(new PlaybackProgressInfo { SessionId = media.PlaybackSessionId, PositionTicks = TimeSpan.FromSeconds(86_300).Ticks });

		var fresh = (await client.RestreamAsync(media.PlaybackSessionId, TimeSpan.FromSeconds(86_302)))!;
		Assert.NotEqual(media.PlaybackSessionId, fresh.PlaybackSessionId);
		Assert.Single(rig.Fake.To("DELETE", "/playback/")); // the old one, stopped at the spot

		await client.Stop(); // the viewer leaves before the new one's first report
		var stops = rig.Fake.To("DELETE", "/playback/").ToList();
		Assert.Equal(2, stops.Count);
		Assert.Contains(fresh.PlaybackSessionId, stops[1].Path, StringComparison.Ordinal);
	}
}
