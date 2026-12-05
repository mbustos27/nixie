using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.11 (silo, S6): the bridge's server calls through the real host and a backend played over real pipes (docs/BRIDGE.md §7): a Silo
/// connect goes only to a backend whose <c>hello</c> takes it, with no token; a <c>server_call</c> event is answered by one
/// <c>server_result</c> command.
/// </summary>
public sealed class SiloBridgeHostTests
{
	private static readonly BridgeIdentity Silo = new("http://127.0.0.1:8290", "srv", "Silo", "aaaaaaaa000000000000000000000001", "alice", "",
		"dev", "PC", "Nixie", "1.11.0", Bridge.ServerKinds.Silo);

	private static JsonObject? Answer(FakeBackendProcess process, JsonObject request) => (string?)request["cmd"] switch
	{
		"connect" => new JsonObject { ["mpv"] = "0.41.0", ["mpvBackend"] = "external" },
		"server_result" => new JsonObject { ["accepted"] = true },
		_ => new JsonObject(),
	};

	[Fact]
	public async Task ASiloConnect_GoesOnlyToABackendThatTakesIt_AndCarriesNoToken()
	{
		var old = new FakeLauncher(() => new FakeBackendProcess(Answer));
		using (var host = new MpvBackendHost(old, new FakeSurface(), new ListLogger<MpvBackendHost>()) { ShutdownTimeout = TimeSpan.FromSeconds(1) })
		{
			await host.StartAsync();
			var error = await Assert.ThrowsAsync<BridgeException>(() => host.ConnectAsync(Silo));
			Assert.DoesNotContain("Jellyfin", error.Message, StringComparison.Ordinal);
			Assert.DoesNotContain("connect", old.Started[0].Commands);
		}

		var current = new FakeLauncher(() => new FakeBackendProcess(Answer, serverKinds: ["jellyfin", "silo"]));
		using (var host = new MpvBackendHost(current, new FakeSurface(), new ListLogger<MpvBackendHost>()) { ShutdownTimeout = TimeSpan.FromSeconds(1) })
		{
			await host.StartAsync();
			await host.ConnectAsync(Silo with { AccessToken = "silo-session-token-1" });
			var connect = current.Started[0].Requests.Single(x => (string?)x["cmd"] == "connect");
			Assert.Equal("silo", (string?)connect["args"]!["server"]!["kind"]);
			Assert.False(connect["args"]!.AsObject().ContainsKey("accessToken"));
			Assert.DoesNotContain("silo-session-token-1", connect.ToJsonString(), StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task AServerCall_IsAnsweredOnce_ThroughTheHost()
	{
		var process = new FakeBackendProcess(Answer, serverKinds: ["jellyfin", "silo"]);
		using var host = new MpvBackendHost(new FakeLauncher(() => process), new FakeSurface(), new ListLogger<MpvBackendHost>()) { ShutdownTimeout = TimeSpan.FromSeconds(1) };
		await host.StartAsync();
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.SetupGet(x => x.BaseUrl).Returns(Silo.ServerUrl);
		var user = new UserDto { Id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), Name = "alice" };
		using var dispatcher = new BridgeServerDispatcher(host, client.Object, () => null, NullLogger<BridgeServerDispatcher>.Instance,
			isSilo: () => true, currentUser: () => user);
		dispatcher.Start();

		await process.Event("server_call", new JsonObject { ["callId"] = 1, ["op"] = "get_user", ["args"] = new JsonObject(), ["timeoutMs"] = 15000 });
		JsonObject? result = null;
		for (var i = 0; i < 200 && result is null; i++)
		{
			result = process.Requests.FirstOrDefault(x => (string?)x["cmd"] == "server_result");
			await Task.Delay(25);
		}

		Assert.NotNull(result);
		var args = result["args"]!;
		Assert.Equal(1, (long?)args["callId"]);
		Assert.True((bool?)args["ok"]);
		Assert.Equal("alice", (string?)args["result"]!["Name"]);
		await Task.Delay(200);
		Assert.Single(process.Requests, x => (string?)x["cmd"] == "server_result");
	}

	[Fact]
	public async Task WhileTheUiCloses_ItStillAnswersTheFinalReportsCall()
	{
		// docs/BRIDGE.md §7, "Closing": the shutdown's final Stopped is itself a server_call, made after `shutdown` arrived
		var process = new FakeBackendProcess((p, request) =>
		{
			if ((string?)request["cmd"] == "shutdown")
			{
				_ = p.Event("server_call", new JsonObject
				{
					["callId"] = 7,
					["op"] = "session_stop", // needs Silo's playback wired: answered ok only while SiloClient.Plays is there
					["args"] = new JsonObject { ["body"] = new JsonObject { ["PlaySessionId"] = "S1", ["ItemId"] = "aaaaaaaa000000000000000000000001", ["PositionTicks"] = 600_000_000L } },
					["timeoutMs"] = 7000,
				});
			}

			return Answer(p, request);
		}, serverKinds: ["jellyfin", "silo"])
		{
			// a real backend answers `shutdown` only after its final report; this one answers at once and stays to read, as one that
			// is still finishing does (the fake answers inline, so it can't hold its answer back)
			ShutdownExitCode = null,
			// 1.12: and it exits once its final report's answer is read, as a real one does. It used to be killed at a 2 s deadline,
			// which a busy machine could reach before the answer was written; the deadline is now generous, and the answer still
			// has to come before it (a close that unwired Silo's playback answers unknown_op; one that answers nothing is killed)
			ExitsAfter = request => (string?)request["cmd"] == "server_result",
		};
		var host = new MpvBackendHost(new FakeLauncher(() => process), new FakeSurface(), new ListLogger<MpvBackendHost>()) { ShutdownTimeout = TimeSpan.FromSeconds(30) };
		await host.StartAsync();
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.SetupGet(x => x.BaseUrl).Returns(Silo.ServerUrl);
		// the app's own wiring (App.xaml.cs): the SiloPlays the native session's SiloClient keeps; no request goes anywhere (a session
		// this SiloPlays never opened is stopped with nothing to send)
		var silo = new SiloClient();
		silo.UsePlayback(new SiloPlays(new SiloPlayback(new SiloApiTransport(new SiloApi(new HttpClient(new NoNetwork()), Silo.ServerUrl), "t", "p")), "1.11.0"));
		using var dispatcher = new BridgeServerDispatcher(host, client.Object, () => silo.Plays, NullLogger<BridgeServerDispatcher>.Instance, isSilo: () => true);
		dispatcher.Start();

		await host.ShutdownAsync(); // the fake exits once the answer is read; with none, the close kills it at its deadline

		var commands = process.Requests.Select(x => (string?)x["cmd"]).ToList();
		Assert.Contains("server_result", commands);
		Assert.True(commands.IndexOf("shutdown") < commands.IndexOf("server_result"));
		var answer = process.Requests.First(x => (string?)x["cmd"] == "server_result")["args"]!;
		Assert.Equal(7, (long?)answer["callId"]);
		Assert.True((bool?)answer["ok"], answer.ToJsonString()); // unknown_op, had the close unwired Silo's playback first
		host.Dispose();
	}

	private sealed class NoNetwork : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			throw new InvalidOperationException("no request goes out in this test");
	}
}
