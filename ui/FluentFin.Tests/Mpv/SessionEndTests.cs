using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// 1.12.3 logs (docs/BRIDGE.md §3, "Windows ending the session"): on 6 Dec Windows shut down while a show was paused. Windows
/// ended the backend (exit code 0x40010004) before its stop reached Silo, so the place was the last progress report's, and the
/// log said "[ERR] The mpv backend stopped unexpectedly". Now the session's end runs the close's stop at once and holds Windows
/// for it; a backend Windows ends before its report gets the app's one Stopped, at the paused spot; and the log says Windows.
/// </summary>
[Collection(SavedSignInCollection.Name)] // CloseSequence.RunAsync frees the device slot (static)
public sealed class SessionEndTests
{
	private const long PausedAt = 11_540_000_000; // 19:14
	private const nint Ending = 1;
	private static readonly nint SignOut = unchecked((nint)SessionEndWatch.ENDSESSION_LOGOFF);
	private static readonly Guid Item = Guid.Parse("0123456789abcdef0123456789abcdef");
	private static readonly Guid AliceUser = Guid.Parse("a11ce000000000000000000000000001");
	private static readonly BridgeIdentity Alice = new("http://jf:8096", "srv", "Home", AliceUser.ToString("N"), "alice", "token-alice-123", "dev", "PC", "FluentFin", "1.0");

	private sealed class Rig : IDisposable
	{
		public Rig(Func<FakeBackendProcess, JsonObject, JsonObject?> respond)
		{
			Backend = new FakeBackendProcess(respond);
			Host = new MpvBackendHost(new OneLauncher(Backend), new FakeSurface(), Log) { ShutdownTimeout = TimeSpan.FromSeconds(3) };
			Client.SetupGet(x => x.BaseUrl).Returns(Alice.ServerUrl);
			Client.SetupGet(x => x.UserId).Returns(AliceUser);
			Client.Setup(x => x.Stop()).Returns(Task.CompletedTask);
			Client.Setup(x => x.Stop(It.IsAny<PlaybackStopInfo>())).Returns(Task.CompletedTask);
			Service = new MpvPlaybackService(Host, Client.Object, NullLogger<MpvPlaybackService>.Instance);
			// as App's: the close's stop, once, whoever asks first
			Reports = new CloseReports(() => CloseSequence.RunAsync(Client.Object, Service, NullLogger.Instance));
			Window = new SessionEndWatch.Handler(Reports.RunAsync, null, SessionEndWatch.Bound);
		}

		public FakeBackendProcess Backend { get; }
		public ListLogger<MpvBackendHost> Log { get; } = new();
		public MpvBackendHost Host { get; }
		public Mock<IJellyfinClient> Client { get; } = new();
		public MpvPlaybackService Service { get; }
		public CloseReports Reports { get; }
		public SessionEndWatch.Handler Window { get; }

		/// <summary>Connected, then one session paused at <see cref="PausedAt"/>.</summary>
		public async Task PausedAsync()
		{
			await Host.StartAsync();
			await Host.ConnectAsync(Alice);
			await Backend.Event("state", new JsonObject { ["state"] = "playing", ["itemId"] = Item.ToString("N"), ["mediaSourceId"] = "ms-1", ["playSessionId"] = "ps-1" });
			await BridgeClientTests.WaitUntil(() => Host.LastState is not null);
			await Backend.Event("position", new JsonObject { ["positionTicks"] = PausedAt });
			await Backend.Event("state", new JsonObject { ["state"] = "paused", ["itemId"] = Item.ToString("N"), ["mediaSourceId"] = "ms-1", ["playSessionId"] = "ps-1", ["positionTicks"] = PausedAt });
			await BridgeClientTests.WaitUntil(() => Host.LastState?.State == "paused");
		}

		public int AppStops => Client.Invocations.Count(x => x.Method.Name == nameof(IJellyfinClient.Stop) && x.Arguments.Count == 1);

		public void Dispose() => Host.Dispose();
	}

	private static void VerifyOneStopAtThePausedSpot(Rig rig) =>
		rig.Client.Verify(x => x.Stop(It.Is<PlaybackStopInfo>(i => i.ItemId == Item && i.PlaySessionId == "ps-1" && i.MediaSourceId == "ms-1" && i.PositionTicks == PausedAt && i.Failed == null)), Times.Once);

	[Fact]
	public async Task TheSessionEndingWhilePaused_StopsTheBackend_WhichReportsItsStop_AndTheAppSendsNone()
	{
		using var rig = new Rig((backend, request) =>
		{
			if ((string?)request["cmd"] == "shutdown")
			{
				backend.Reported(Item.ToString("N"), "ps-1").Wait(); // its final Stopped, at the paused spot, sent
			}

			return new JsonObject();
		});
		await rig.PausedAsync();

		rig.Window.OnMessage(SessionEndWatch.WM_QUERYENDSESSION, 0, SignOut);
		Assert.DoesNotContain("shutdown", rig.Backend.Commands); // only asked: nothing stops yet
		rig.Window.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, SignOut);

		Assert.True(rig.Reports.RunAsync().IsCompleted); // done before the message returned
		Assert.Single(rig.Backend.Commands, x => x == "shutdown");
		Assert.Equal(0, rig.AppStops); // one reporter: the backend's
	}

	[Fact]
	public async Task WindowsEndingTheBackendDuringTheStop_BeforeItsReport_GetsTheAppsOneStop_AtThePausedSpot()
	{
		// 6 Dec: Windows ended the backend before its stop got through. The app has the paused spot (its latest position)
		using var rig = new Rig((backend, request) =>
		{
			if ((string?)request["cmd"] == "shutdown")
			{
				backend.Exit(MpvBackendHost.WindowsEndedExitCode); // ended by Windows, no report, no answer
			}

			return new JsonObject();
		});
		await rig.PausedAsync();

		rig.Window.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0);

		VerifyOneStopAtThePausedSpot(rig);
		// the window's close also asks (a Restart Manager close after the message): the same stop, nothing sent again
		await rig.Reports.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
		await CloseSequence.RunAsync(rig.Client.Object, rig.Service, NullLogger.Instance).WaitAsync(TimeSpan.FromSeconds(10));
		VerifyOneStopAtThePausedSpot(rig);
		Assert.Equal(1, rig.AppStops);
		Assert.Contains(rig.Log.Entries, x => x.Level == LogLevel.Information && x.Message.StartsWith("Windows ended the mpv backend as the session ended (exit code 0x40010004), during the app's own stop", StringComparison.Ordinal));
		Assert.DoesNotContain(rig.Log.Messages, x => x.Contains("stopped unexpectedly"));
		Assert.DoesNotContain(rig.Log.Entries, x => x.Level >= LogLevel.Error);
		Assert.NotEqual(MpvBackendState.Crashed, rig.Host.Status.State);
	}

	[Fact]
	public async Task WindowsEndingTheBackendAfterItsReport_GetsNoSecondStop()
	{
		using var rig = new Rig((backend, request) =>
		{
			if ((string?)request["cmd"] == "shutdown")
			{
				backend.Reported(Item.ToString("N"), "ps-1").Wait();
				backend.Exit(MpvBackendHost.WindowsEndedExitCode);
			}

			return new JsonObject();
		});
		await rig.PausedAsync();

		rig.Window.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0);

		Assert.Equal(0, rig.AppStops);
		Assert.Contains(rig.Log.Messages, x => x.Contains("Windows ended the mpv backend as the session ended") && x.EndsWith("no stop report was owed", StringComparison.Ordinal));
	}

	[Fact]
	public async Task WindowsEndingTheBackendFirst_WithNoMessageToTheApp_IsLoggedAsWindows_AndTheStopStillGoes()
	{
		// a forced shutdown, or Windows' order not kept: the backend goes before the app hears anything
		using var rig = new Rig((_, _) => new JsonObject());
		await rig.PausedAsync();

		rig.Backend.Exit(MpvBackendHost.WindowsEndedExitCode);
		await BridgeClientTests.WaitUntil(() => rig.AppStops > 0);
		rig.Window.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0);

		VerifyOneStopAtThePausedSpot(rig);
		Assert.Contains(rig.Log.Entries, x => x.Level == LogLevel.Information && x.Message.StartsWith("Windows ended the mpv backend as the session ended (exit code 0x40010004); its play session " + FluentFin.Core.Mpv.BridgeRedaction.PlayForLog("ps-1"), StringComparison.Ordinal)); // 1.23.2: by its short name
		Assert.DoesNotContain(rig.Log.Messages, x => x.Contains("stopped unexpectedly"));
		Assert.Equal(MpvBackendState.Stopped, rig.Host.Status.State);
	}

	[Fact]
	public async Task ACancelledShutdown_LeavesThePausedVideoAsItWas()
	{
		using var rig = new Rig((_, _) => new JsonObject());
		await rig.PausedAsync();

		rig.Window.OnMessage(SessionEndWatch.WM_QUERYENDSESSION, 0, 0);
		rig.Window.OnMessage(SessionEndWatch.WM_ENDSESSION, 0, 0); // another app said no

		Assert.False(rig.Reports.Started);
		Assert.DoesNotContain("shutdown", rig.Backend.Commands);
		Assert.Equal(MpvBackendState.Running, rig.Host.Status.State);
		Assert.Equal(0, rig.AppStops);
	}

	[Fact]
	public async Task AnyOtherExit_DuringTheAppsOwnStop_IsStillTheStops()
	{
		// unchanged (docs/BRIDGE.md §6): after shutdown, an exit 1 (its deadline ran out) is no crash and gets no app Stopped
		using var rig = new Rig((_, _) => new JsonObject());
		rig.Backend.ShutdownExitCode = 1;
		await rig.PausedAsync();

		rig.Window.OnMessage(SessionEndWatch.WM_ENDSESSION, Ending, 0);

		Assert.Equal(0, rig.AppStops);
		Assert.DoesNotContain(rig.Log.Messages, x => x.Contains("Windows ended"));
	}

	[Fact]
	public async Task TheCloseStopRunsOnThePool_NeverOnTheThreadThatAsked()
	{
		// the session's end holds the UI thread while it waits: a stop that needed it would wait out the bound
		var asker = new BlockingContext();
		Thread? ranOn = null;
		var reports = new CloseReports(() =>
		{
			ranOn = Thread.CurrentThread;
			return Task.CompletedTask;
		});

		SynchronizationContext.SetSynchronizationContext(asker);
		try
		{
			var first = reports.RunAsync();
			var second = reports.RunAsync();
			Assert.Same(first, second);
			Assert.True(first.Wait(TimeSpan.FromSeconds(5)));
		}
		finally
		{
			SynchronizationContext.SetSynchronizationContext(null);
		}

		Assert.NotSame(Thread.CurrentThread, ranOn);
		Assert.True(ranOn!.IsThreadPoolThread);
		Assert.Equal(0, asker.Posts);
	}

	private sealed class BlockingContext : SynchronizationContext
	{
		public int Posts;

		public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref Posts);
	}

	private sealed class OneLauncher(IMpvBackendProcess process) : IMpvBackendLauncher
	{
		public MpvBackendCommand? Resolve(bool dev, out string searched)
		{
			searched = "";
			return new MpvBackendCommand("python.exe", ["-I", "-m", MpvBackendCommand.BridgeModule], "test");
		}

		public IMpvBackendProcess Start(MpvBackendCommand command) => process;
	}
}
