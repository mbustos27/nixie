using System.Reactive.Subjects;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S6): the UI's half of the bridge's server calls (docs/BRIDGE.md §7): each <c>server_call</c> answered exactly once,
/// through the app's client and S5's <see cref="SiloPlays"/>, with the contract's errors and within the call's <c>timeoutMs</c>. Playback
/// runs against S5's fake of Silo's routes (<see cref="SiloPlaybackFake"/>), so what is checked here is the bridge's side: the call's args
/// read, the answer or the code, nothing credential-bearing.
/// </summary>
public sealed class BridgeServerDispatcherTests
{
	private const string Token = "ACCESS-TOKEN-SECRET-77";
	private static readonly Guid Item = SiloPlaybackFake.Item;

	private sealed record Rig(BridgeServerDispatcher Dispatcher, Mock<IJellyfinClient> Client, SiloPlays Plays, SiloPlaybackFake Fake);

	private static Rig Make(bool silo = true, UserDto? user = null, bool playback = true, Mock<IMpvBackend>? backend = null, ILogger<BridgeServerDispatcher>? logger = null,
		Action<SiloPlaybackFake>? set = null)
	{
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.SetupGet(x => x.BaseUrl).Returns(SiloPlaybackFake.Base);
		var fake = new SiloPlaybackFake();
		set?.Invoke(fake);
		var api = new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base);
		var plays = new SiloPlays(new SiloPlayback(new SiloApiTransport(api, Token, SiloPlaybackFake.Profile)) { Delay = (_, _) => Task.CompletedTask }, "1.11.0");
		var dispatcher = new BridgeServerDispatcher((backend ?? new Mock<IMpvBackend>()).Object, client.Object, () => playback ? plays : null,
			logger ?? NullLogger<BridgeServerDispatcher>.Instance, () => silo, () => user);
		return new Rig(dispatcher, client, plays, fake);
	}

	private static long s_ids;

	private static BridgeServerCall Call(string op, JsonObject? args = null, int timeoutMs = 35_000) => new(Interlocked.Increment(ref s_ids), op, args ?? [], timeoutMs);

	private static string? Code(JsonObject answer) => answer["ok"]!.GetValue<bool>() ? null : answer["error"]!["code"]!.GetValue<string>();

	private static JsonObject ItemArgs() => new() { ["itemId"] = Item.ToString("N") };

	private static JsonObject PlayInfoArgs(long? startTicks = null, JsonObject? replan = null, int? audio = null)
	{
		var body = new JsonObject { ["IsPlayback"] = true, ["AutoOpenLiveStream"] = true };
		if (startTicks is { } ticks)
		{
			body["StartTimeTicks"] = ticks;
		}

		if (audio is { } a)
		{
			body["AudioStreamIndex"] = a;
		}

		var args = new JsonObject { ["itemId"] = Item.ToString("N"), ["body"] = body };
		if (replan is not null)
		{
			args["replan"] = replan.DeepClone();
		}

		return args;
	}

	private static JsonObject Report(string session, long ticks, bool paused = false) =>
		new() { ["body"] = new JsonObject { ["PlaySessionId"] = session, ["ItemId"] = Item.ToString("N"), ["PositionTicks"] = ticks, ["IsPaused"] = paused } };

	// ---- every call, one answer ----

	[Fact]
	public async Task OnJellyfin_EveryCallIsNoSession_AndNothingIsAsked()
	{
		var rig = Make(silo: false);
		foreach (var op in Bridge.ServerOps.All)
		{
			var call = Call(op, ItemArgs());
			var answer = await rig.Dispatcher.AnswerAsync(call);
			Assert.Equal(call.CallId, answer["callId"]!.GetValue<long>());
			Assert.Equal("no_session", Code(answer));
		}

		rig.Client.VerifyNoOtherCalls();
		Assert.Empty(rig.Fake.Requests);
	}

	[Fact]
	public async Task ACallTheProtocolDoesNotAllow_IsBadArgs_AndAnUnknownOpUnknownOp()
	{
		var rig = Make();
		Assert.Equal("bad_args", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, timeoutMs: 500))));
		Assert.Equal("unknown_op", Code(await rig.Dispatcher.AnswerAsync(Call("get_sync_play"))));
		Assert.Equal("bad_args", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, new JsonObject { ["itemId"] = "not-an-id" }))));
		Assert.Equal("bad_args", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.ItemPlayed, ItemArgs()))));
		Assert.Equal("bad_args", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, ItemArgs()))));
		Assert.Equal("bad_args", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, new JsonObject { ["body"] = new JsonObject() }))));
	}

	[Fact]
	public async Task TheUser_IsTheSessions_WithNoRequest()
	{
		var user = new UserDto { Id = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"), Name = "alice", Policy = new UserPolicy { EnableVideoPlaybackTranscoding = false } };
		var rig = Make(user: user);
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetUser));
		Assert.Null(Code(answer));
		Assert.Equal(user.Id, Guid.Parse(answer["result"]!["Id"]!.GetValue<string>()));
		Assert.False(answer["result"]!["Policy"]!["EnableVideoPlaybackTranscoding"]!.GetValue<bool>());
		rig.Client.VerifyNoOtherCalls();
		Assert.Equal("no_session", Code(await Make(user: null).Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetUser))));
	}

	[Fact]
	public async Task TheItem_IsTheClients_AsJellyfinJson()
	{
		var rig = Make();
		rig.Client.Setup(x => x.GetItem(Item)).ReturnsAsync(new BaseItemDto { Id = Item, Name = "Heat", MediaSources = [new MediaSourceInfo { Id = "x" }] });
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, new JsonObject { ["itemId"] = Item.ToString("N"), ["fields"] = "Chapters" }));
		Assert.Null(Code(answer));
		Assert.Equal("Heat", answer["result"]!["Name"]!.GetValue<string>());

		rig.Client.Setup(x => x.GetItem(Item)).ReturnsAsync((BaseItemDto?)null);
		Assert.Equal("not_found", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, new JsonObject { ["itemId"] = Item.ToString() }))));
	}

	[Fact]
	public async Task EachFailure_IsTheContractsCode()
	{
		var cases = new (Exception Error, string Code, int? Status)[]
		{
			(new SiloNotNativeYet("GetItem", "S2"), "unknown_op", null),
			(new SiloException(SiloFailure.Unreachable), "server_unreachable", null),
			(new SiloException(SiloFailure.Malformed, 200), "server_unreachable", null),
			(new SiloException(SiloFailure.Refused, 401), "auth_failed", 401),
			(new SiloException(SiloFailure.Other, 403), "auth_failed", 403),
			(new SiloException(SiloFailure.Other, 404), "not_found", 404),
			(new SiloException(SiloFailure.Other, 409, code: "progress_conflict"), "conflict", 409),
			(new SiloException(SiloFailure.Other, 426, code: "client_upgrade_required"), "update_required", 426),
			(new SiloException(SiloFailure.Other, 410, code: "client_upgrade_required"), "update_required", 410),
			(new SiloException(SiloFailure.Other, 410, code: "playback_session_ended"), "refused", 410),
			(new SiloException(SiloFailure.Other, 422, code: "validation_failed"), "refused", 422),
			(new SiloException(SiloFailure.Other, 500), "server_unreachable", null),
			(new SiloException(SiloFailure.Busy, 429, TimeSpan.FromMinutes(5)), "busy", 429),
			(new HttpRequestException("down"), "server_unreachable", null),
			(new InvalidOperationException("x"), "server_unreachable", null),
		};
		foreach (var (error, code, status) in cases)
		{
			var rig = Make();
			rig.Client.Setup(x => x.GetItem(Item)).ThrowsAsync(error);
			var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, ItemArgs()));
			Assert.Equal(code, Code(answer));
			Assert.Equal(status, answer["error"]!["status"]?.GetValue<int>());
			if (code == "busy")
			{
				Assert.Equal(300_000, answer["error"]!["retryAfterMs"]!.GetValue<long>());
			}
		}
	}

	[Fact]
	public async Task ABusyRead_IsWaitedOutWithinTheCall_AndALongOneIsBusyAtOnce()
	{
		var rig = Make();
		var tries = 0;
		rig.Client.Setup(x => x.GetItem(Item)).Returns(() => ++tries == 1
			? Task.FromException<BaseItemDto?>(new SiloException(SiloFailure.Busy, 503, TimeSpan.FromMilliseconds(50)))
			: Task.FromResult<BaseItemDto?>(new BaseItemDto { Id = Item }));
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, ItemArgs()))));
		Assert.Equal(2, tries);

		tries = 0;
		rig.Client.Setup(x => x.GetItem(Item)).Returns(() => { tries++; return Task.FromException<BaseItemDto?>(new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(30))); });
		var watch = System.Diagnostics.Stopwatch.StartNew();
		Assert.Equal("busy", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, ItemArgs(), timeoutMs: 5000))));
		Assert.Equal(1, tries);
		Assert.True(watch.ElapsedMilliseconds < 2000, "a wait longer than the call is not waited out");
	}

	[Fact]
	public async Task AWriteSiloMarksNonRetryable_IsSentOnce()
	{
		var rig = Make();
		var writes = 0;
		rig.Client.Setup(x => x.SetPlayed(It.Is<BaseItemDto>(d => d.Id == Item), true)).Returns(() =>
		{
			writes++;
			return Task.FromException<UserItemDataDto?>(new SiloException(SiloFailure.Busy, 503, TimeSpan.FromMilliseconds(10)));
		});
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.ItemPlayed, new JsonObject { ["itemId"] = Item.ToString("N"), ["played"] = true }));
		Assert.Equal("busy", Code(answer));
		Assert.Equal(1, writes);

		rig.Client.Setup(x => x.SetIsFavorite(It.Is<BaseItemDto>(d => d.Id == Item), false)).ReturnsAsync(new UserItemDataDto { IsFavorite = false });
		answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.Favorite, new JsonObject { ["itemId"] = Item.ToString("N"), ["favorite"] = false }));
		Assert.False(answer["result"]!["IsFavorite"]!.GetValue<bool>());
	}

	[Fact]
	public async Task WhatSiloHasNothingToSayFor_IsAnsweredWithNoRequest()
	{
		var rig = Make();
		Assert.Equal("""{"Items":[]}""", (await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetMediaSegments, ItemArgs())))["result"]!.ToJsonString());
		Assert.Equal("""{"CustomPrefs":{}}""", (await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetUserSettings)))["result"]!.ToJsonString());
		foreach (var op in new[] { Bridge.ServerOps.SessionPlaying, Bridge.ServerOps.CloseTranscode })
		{
			var answer = await rig.Dispatcher.AnswerAsync(Call(op, new JsonObject { ["body"] = new JsonObject(), ["playSessionId"] = "S1" }));
			Assert.True(answer["ok"]!.GetValue<bool>());
			Assert.Null(answer["result"]);
		}

		rig.Client.VerifyNoOtherCalls();
		Assert.Empty(rig.Fake.Requests);
	}

	[Fact]
	public async Task ACallThatTakesTooLong_IsAnsweredWithinItsTimeout()
	{
		var rig = Make();
		rig.Client.Setup(x => x.GetItem(Item)).Returns(new TaskCompletionSource<BaseItemDto?>().Task); // never answers
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, ItemArgs(), timeoutMs: 1000));
		Assert.Equal("server_unreachable", Code(answer));
		Assert.True(watch.ElapsedMilliseconds < 1000, $"answered after {watch.ElapsedMilliseconds} ms");
	}

	[Fact]
	public async Task AResultThatWouldCarryACredential_IsRefused()
	{
		var rig = Make();
		rig.Client.Setup(x => x.GetItem(Item)).ReturnsAsync(new BaseItemDto { Id = Item, Name = "x", Path = "http://elsewhere/v.mkv?api_key=secret-2" });
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, ItemArgs()));
		Assert.Equal("refused", Code(answer));
		Assert.DoesNotContain("secret-2", answer.ToJsonString(), StringComparison.Ordinal);
	}

	// ---- playback, through S5's SiloPlays ----

	[Fact]
	public async Task APlaybackInfo_IsSilosStart_AsThePlanTheBackendReads()
	{
		var rig = Make();
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(startTicks: 3_000_000_000, audio: 2)));
		Assert.Null(Code(answer));
		var result = answer["result"]!;
		var session = result["PlaySessionId"]!.GetValue<string>();
		Assert.NotNull(rig.Plays.Session(session)); // the one SiloPlays keeps: the crash rule's stop finds it
		var source = result["MediaSources"]!.AsArray().Single()!;
		Assert.StartsWith(SiloPlaybackFake.Base + "/api/v2/stream/" + session + "?st=STSECRET", source["TranscodingUrl"]!.GetValue<string>(), StringComparison.Ordinal);
		Assert.NotNull(source["NixieSilo"]!["delivery"]);
		Assert.False(BridgeCommands.CarriesCredential(result));
		Assert.DoesNotContain(Token, answer.ToJsonString(), StringComparison.Ordinal);
		var start = rig.Fake.To("POST", "/playback/start").Single().Body!;
		Assert.Equal(300.0, start["start_position"]!.GetValue<double>());
	}

	[Fact]
	public async Task ARestart_IsAReplanOfItsSession()
	{
		var rig = Make(set: f => f.Delivery = SiloDeliveries.RemuxHls);
		var first = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs()));
		var session = first["result"]!["PlaySessionId"]!.GetValue<string>();
		var replan = new JsonObject { ["playSessionId"] = session, ["operation"] = SiloReplanOperations.TrackChange };
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs(startTicks: 600_000_000, replan: replan, audio: 2)));
		Assert.Null(Code(answer));
		Assert.Equal(session, answer["result"]!["PlaySessionId"]!.GetValue<string>());
		var sent = rig.Fake.To("POST", "/replan").Single().Body!;
		Assert.Equal(SiloReplanOperations.TrackChange, (string)sent["operation"]!);
		Assert.Equal(60.0, sent["position_seconds"]!.GetValue<double>());
		Assert.Single(rig.Fake.To("POST", "/playback/start"));
	}

	[Fact]
	public async Task APlanThatIsntSigned_OrATerminalRefusal_IsRefused()
	{
		var unsigned = Make(set: f => f.NoStreamReference = true);
		var answer = await unsigned.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs()));
		Assert.Equal("refused", Code(answer));
		Assert.Equal("header_authenticated", answer["error"]!["message"]!.GetValue<string>());
		Assert.Null(answer["error"]!["status"]); // never 401/403: the backend would call it a refused sign-in

		var terminal = Make(set: f => f.Terminal = "no_compatible_rendition");
		answer = await terminal.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs()));
		Assert.Equal("refused", Code(answer));
		Assert.Empty(terminal.Plays.Open);
	}

	[Fact]
	public async Task ARefusedPlay_CarriesThePlainWordsTheViewerIsShown()
	{
		// docs/BRIDGE.md §7, Errors: `words` with refused; the player showed "400: the server call failed (refused)" without them
		foreach (var (set, expected) in new (Action<SiloPlaybackFake>, string)[]
		{
			(f => f.Terminal = "stream_limit_reached", SiloPlayPlans.Refusal(new SiloTerminal { Reason = "stream_limit_reached" }).Words),
			(f => f.Terminal = "no_compatible_rendition", SiloPlayPlans.Refusal(new SiloTerminal { Reason = "no_compatible_rendition" }).Words),
			(f => f.NoStreamReference = true, "The server sent this video in a form Nixie can't open. Try playing it again later."),
		})
		{
			var rig = Make(set: set);
			var error = (await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs())))["error"]!;
			var words = error["words"]!.GetValue<string>();
			Assert.Equal(expected, words);
			Assert.DoesNotContain("Jellyfin", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
			Assert.True(words.Length <= 300 && !words.Contains('\n'));
		}

		// no words on any other failure: the backend keeps its own
		var other = Make();
		other.Client.Setup(x => x.GetItem(Item)).ReturnsAsync((BaseItemDto?)null);
		Assert.Null((await other.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetItem, ItemArgs())))["error"]!["words"]);
	}

	[Fact]
	public async Task WithoutSilosPlayback_PlaybackIsUnknownOp()
	{
		var rig = Make(playback: false);
		Assert.Equal("unknown_op", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs()))));
		Assert.Equal("unknown_op", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report("S1", 1)))));
		Assert.Equal("unknown_op", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionStop, Report("S1", 1)))));
	}

	[Fact]
	public async Task Progress_RisesBySequence_AndAnEndedOrUnknownSessionIsNotFound()
	{
		var rig = Make();
		var session = (await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs())))["result"]!["PlaySessionId"]!.GetValue<string>();
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(session, 50_000_000)))));
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(session, 100_000_000, paused: true)))));
		var sent = rig.Fake.To("POST", "/progress").Select(x => x.Body!).ToList();
		Assert.Equal(new long[] { 1, 2 }, sent.Select(x => (long)x["sequence"]!));
		Assert.Equal((10.0, true), (sent[1]["position"]!.GetValue<double>(), sent[1]["is_paused"]!.GetValue<bool>()));

		Assert.Equal("not_found", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report("no-such-session", 1)))));
		rig.Fake.ProgressAnswers.Enqueue((404, "not_found"));
		Assert.Equal("not_found", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(session, 150_000_000)))));
	}

	[Fact]
	public async Task AnEndedSession_IsNotFound_SoTheBackendRestarts_ButAnAdministratorsEndIsLeft()
	{
		// docs/BRIDGE.md §7: the backend restarts the item on not_found; an administrator's end is never started again (SiloPlays)
		var rig = Make();
		async Task<string> Start() => (await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs())))["result"]!["PlaySessionId"]!.GetValue<string>();

		var paused = await Start();
		rig.Fake.ProgressAnswers.Enqueue((410, "playback_session_paused_timeout"));
		Assert.Equal("not_found", Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(paused, 1)))));

		var admin = await Start();
		rig.Fake.ProgressAnswers.Enqueue((410, "playback_session_ended"));
		var answer = await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionProgress, Report(admin, 1)));
		Assert.Equal("refused", Code(answer));
		Assert.Equal(410, answer["error"]!["status"]!.GetValue<int>());
	}

	[Fact]
	public async Task TheStop_IsSilosOneStop()
	{
		var rig = Make();
		var session = (await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetPlayInfo, PlayInfoArgs())))["result"]!["PlaySessionId"]!.GetValue<string>();
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionStop, Report(session, 300_000_000)))));
		Assert.Null(Code(await rig.Dispatcher.AnswerAsync(Call(Bridge.ServerOps.SessionStop, Report(session, 300_000_000)))));
		var stop = rig.Fake.To("DELETE", "/playback/").Single().Body!; // the second answered with the first one's receipt
		Assert.Equal(30.0, stop["position"]!.GetValue<double>());
		Assert.Null(rig.Plays.Session(session));
	}

	// ---- the events: one answer per call, and none across a restart ----

	[Fact]
	public async Task EachServerCallEvent_GetsOneServerResult_AndNoneAfterARestart()
	{
		var events = new Subject<BridgeEvent>();
		var statuses = new Subject<MpvBackendStatus>();
		var backend = new Mock<IMpvBackend>();
		backend.SetupGet(x => x.Events).Returns(events);
		backend.SetupGet(x => x.StatusChanged).Returns(statuses);
		var sent = new System.Collections.Concurrent.ConcurrentQueue<JsonObject>();
		var gate = new TaskCompletionSource<BaseItemDto?>();
		backend.Setup(x => x.SendAsync(Bridge.Commands.ServerResult, It.IsAny<JsonObject>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.Callback<string, JsonObject?, TimeSpan?, CancellationToken>((_, args, _, _) => sent.Enqueue(args!))
			.ReturnsAsync(new JsonObject { ["accepted"] = true });
		var rig = Make(backend: backend);
		rig.Dispatcher.Start();

		events.OnNext(new BridgeEvent(Bridge.Events.ServerCall, JsonNode.Parse("""{"callId":3,"op":"get_user_settings","args":{},"timeoutMs":35000}""")));
		events.OnNext(new BridgeEvent(Bridge.Events.State, new JsonObject())); // not a call
		await WaitFor(() => sent.Count == 1);
		Assert.Equal(3, sent.Single()["callId"]!.GetValue<long>());

		// a call whose answer comes after the backend restarted is not answered (the new one numbers its calls from 1 again)
		rig.Client.Setup(x => x.GetItem(Item)).Returns(gate.Task);
		events.OnNext(new BridgeEvent(Bridge.Events.ServerCall, JsonNode.Parse($$"""{"callId":4,"op":"get_item","args":{"itemId":"{{Item:N}}"},"timeoutMs":35000}""")));
		statuses.OnNext(new MpvBackendStatus(MpvBackendState.Crashed));
		gate.SetResult(new BaseItemDto { Id = Item });
		await Task.Delay(300);
		Assert.Single(sent);

		// an event with no id to answer is dropped
		events.OnNext(new BridgeEvent(Bridge.Events.ServerCall, JsonNode.Parse("""{"op":"get_item"}""")));
		await Task.Delay(100);
		Assert.Single(sent);
	}

	[Fact]
	public async Task TheLog_HasTheOpAndOutcome_NeverTheArgsOrTheAnswer()
	{
		var events = new Subject<BridgeEvent>();
		var backend = new Mock<IMpvBackend>();
		backend.SetupGet(x => x.Events).Returns(events);
		backend.SetupGet(x => x.StatusChanged).Returns(new Subject<MpvBackendStatus>());
		var done = new TaskCompletionSource();
		backend.Setup(x => x.SendAsync(Bridge.Commands.ServerResult, It.IsAny<JsonObject>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
			.Callback(() => done.TrySetResult()).ReturnsAsync(new JsonObject());
		var logger = new ListLogger();
		var rig = Make(backend: backend, logger: logger);
		rig.Dispatcher.Start();
		events.OnNext(new BridgeEvent(Bridge.Events.ServerCall, new JsonObject { ["callId"] = 9, ["op"] = "get_play_info", ["args"] = PlayInfoArgs(), ["timeoutMs"] = 35000 }));
		await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
		var text = string.Join("\n", logger.Lines);
		Assert.Contains("get_play_info (9): ok", text, StringComparison.Ordinal);
		Assert.DoesNotContain("STSECRET", text, StringComparison.Ordinal);
		Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
	}

	private static async Task WaitFor(Func<bool> condition)
	{
		for (var i = 0; i < 200 && !condition(); i++)
		{
			await Task.Delay(25);
		}

		Assert.True(condition());
	}

	private sealed class ListLogger : ILogger<BridgeServerDispatcher>
	{
		private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();

		public IReadOnlyList<string> Lines => [.. _lines];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			_lines.Enqueue(formatter(state, exception));
	}
}
