using System.Diagnostics;
using System.Text.Json.Nodes;
using FluentFin.Controls;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Settings;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// play start (124; a log of a real evening: pressing Play from Home left the window not answering for 1.5 to 2.3 s, every time):
/// the backend's process is found and made off the caller's thread (<see cref="MpvBackendHost"/>); a shutdown asked for meanwhile
/// ends it; Home starts it ahead when the pointer or the keyboard comes to a Play control (<see cref="MpvPrewarm.PlayIntended"/>,
/// <see cref="PlayIntent"/>), and ends one no Play followed; libmpv is probed off the caller's thread once Home's rows are in
/// (<see cref="MpvPrewarm.HomeShown"/>).
/// </summary>
public sealed class MpvPlayStartTests
{
	private static readonly BridgeIdentity Alice = new("http://jf:8096", "srv", "Home", "aaaa", "alice", "token-alice-123", "dev", "PC", "FluentFin", "1.0");

	private readonly ListLogger<MpvBackendHost> _hostLog = new();
	private readonly RecordingBackend _backend = new();
	private readonly Mock<ISettings> _settings = new();
	private readonly ListLogger<MpvPrewarm> _log = new();

	private static async Task Until(Func<bool> condition, int milliseconds = 5000)
	{
		var clock = Stopwatch.StartNew();
		while (!condition() && clock.ElapsedMilliseconds < milliseconds)
		{
			await Task.Delay(20);
		}
	}

	/// <summary>A launcher whose search and whose process creation each take a while, as on a cold disk or under an antivirus scan.</summary>
	private sealed class SlowLauncher : IMpvBackendLauncher
	{
		private readonly Lock _sync = new();

		public TimeSpan ResolveTakes { get; set; }

		public TimeSpan StartTakes { get; set; }

		/// <summary>Start waits for this too (a test lets it go).</summary>
		public ManualResetEventSlim Gate { get; } = new(true);

		public ManualResetEventSlim Entered { get; } = new(false);

		/// <summary>The process a start makes (null: one that says hello).</summary>
		public Func<FakeBackendProcess>? Make { get; set; }

		public List<FakeBackendProcess> Started { get; } = [];

		public int ResolveThread { get; private set; }

		public int StartThread { get; private set; }

		public MpvBackendCommand? Resolve(bool dev, out string searched)
		{
			ResolveThread = Environment.CurrentManagedThreadId;
			Thread.Sleep(ResolveTakes);
			searched = "fake";
			return new MpvBackendCommand("python.exe", ["-I", "-m", MpvBackendCommand.BridgeModule], "test");
		}

		public IMpvBackendProcess Start(MpvBackendCommand command)
		{
			StartThread = Environment.CurrentManagedThreadId;
			Entered.Set();
			Thread.Sleep(StartTakes);
			Assert.True(Gate.Wait(TimeSpan.FromSeconds(20)));
			var process = Make?.Invoke() ?? new FakeBackendProcess();
			lock (_sync)
			{
				Started.Add(process);
			}

			return process;
		}
	}

	private MpvBackendHost Host(SlowLauncher launcher) =>
		new(launcher, new FakeSurface(), _hostLog) { HelloTimeout = TimeSpan.FromSeconds(5), ShutdownTimeout = TimeSpan.FromSeconds(2) };

	// ---- the process is made off the caller's thread ----

	[Fact]
	public async Task ALauncherThatBlocksForASecond_DoesNotBlockTheCaller()
	{
		var launcher = new SlowLauncher { ResolveTakes = TimeSpan.FromMilliseconds(300), StartTakes = TimeSpan.FromMilliseconds(1000) };
		using var host = Host(launcher);
		var caller = Environment.CurrentManagedThreadId;

		var clock = Stopwatch.StartNew();
		var start = host.StartAsync(); // the UI thread's call: back at once
		var back = clock.ElapsedMilliseconds;

		Assert.True(back < 250, $"StartAsync kept its caller for {back} ms");
		Assert.False(start.IsCompleted);
		await start.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(MpvBackendState.Running, host.Status.State);
		Assert.NotEqual(caller, launcher.ResolveThread);
		Assert.NotEqual(caller, launcher.StartThread);
		Assert.Single(launcher.Started);
		Assert.Contains(_hostLog.Messages, x => x.Contains("[perf] hello", StringComparison.Ordinal) && x.Contains("its process made in", StringComparison.Ordinal));
	}

	[Fact]
	public async Task TwoStarts_WhileTheProcessIsBeingMade_AreOneProcess()
	{
		// Play pressed twice, or a pre-warm and the Play after it
		var launcher = new SlowLauncher { StartTakes = TimeSpan.FromMilliseconds(300) };
		using var host = Host(launcher);

		var first = host.StartAsync();
		var second = host.StartAsync();
		await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Single(launcher.Started);
		Assert.Equal(MpvBackendState.Running, host.Status.State);
	}

	[Fact]
	public async Task AShutdown_WhileTheProcessIsBeingMade_EndsThatProcess_AndTheNextStartWorks()
	{
		// a sign-out, a server switch, the app's close or a release, as the process is being made: the shutdown finds no backend to
		// stop yet, so the start ends the one it made (no stray process, nothing connected as the login that left)
		var launcher = new SlowLauncher();
		launcher.Gate.Reset();
		using var host = Host(launcher);

		var start = host.StartAsync();
		Assert.True(launcher.Entered.Wait(TimeSpan.FromSeconds(5)));
		var shutdown = host.ShutdownAsync();
		await Task.Delay(100);
		Assert.False(shutdown.IsCompleted); // it waits for the start
		launcher.Gate.Set();

		var error = await Assert.ThrowsAsync<BridgeException>(() => start.WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.Contains("cancelled", error.Message, StringComparison.Ordinal);
		await shutdown.WaitAsync(TimeSpan.FromSeconds(10));
		var made = Assert.Single(launcher.Started);
		Assert.True(made.Killed);
		Assert.Empty(made.Requests); // never connected
		Assert.Equal(MpvBackendState.Stopped, host.Status.State);
		Assert.DoesNotContain(_hostLog.Messages, x => x.Contains("Could not start", StringComparison.Ordinal));

		await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(10)); // the next sign-in's, or the next Play's
		Assert.Equal(2, launcher.Started.Count);
		Assert.False(launcher.Started[1].Killed);
		Assert.Equal(MpvBackendState.Running, host.Status.State);
	}

	[Fact]
	public async Task AStartGivenUp_WhileTheProcessIsBeingMade_LeavesNoProcess()
	{
		// Back, or a cancelled play, during the start: the process made meanwhile is ended, and it is not a failure
		var launcher = new SlowLauncher();
		launcher.Gate.Reset();
		using var host = Host(launcher);
		using var gaveUp = new CancellationTokenSource();

		var start = host.StartAsync(cancellationToken: gaveUp.Token);
		Assert.True(launcher.Entered.Wait(TimeSpan.FromSeconds(5)));
		gaveUp.Cancel();
		launcher.Gate.Set();

		await Assert.ThrowsAnyAsync<Exception>(() => start.WaitAsync(TimeSpan.FromSeconds(10)));
		var made = Assert.Single(launcher.Started);
		await Until(() => made.HasExited);
		Assert.True(made.HasExited);
		Assert.Equal(MpvBackendState.Stopped, host.Status.State);

		await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(MpvBackendState.Running, host.Status.State);
	}

	// ---- Home starts it ahead ----

	private MpvPrewarm Make(TimeSpan? unused = null, Func<bool>? playerOpen = null)
	{
		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		var prewarm = new MpvPrewarm(_backend, _settings.Object, _log)
		{
			Delay = TimeSpan.FromSeconds(30), // an item page's wait: a Play control of Home never waits it
			Identity = () => Alice,
			UnusedRelease = unused ?? TimeSpan.FromSeconds(60),
		};
		if (playerOpen is not null)
		{
			prewarm.PlayerOpen = playerOpen;
		}

		return prewarm;
	}

	private void State(string state) => _backend.EventSubject.OnNext(new BridgeEvent("state", JsonNode.Parse($$"""{"state":"{{state}}"}""")));

	[Fact]
	public async Task APlayControlOfHome_StartsTheBackendAtOnce_AndOnlyOnce()
	{
		var prewarm = Make();
		prewarm.SignedIn();
		await Task.Delay(100);
		Assert.Equal(0, _backend.Starts); // Home alone, and the focus it gives itself: nothing

		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5)); // not the item page's 30 s
		prewarm.PlayIntended();
		prewarm.PlayIntended(); // the pointer still there, the next card
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(1, _backend.Starts);
		// review m5: the process only. No connect from Home: the login's token is not sent to the backend, and the backend does
		// not ask the server who it is, because a pointer rested on a card (with mpv's own controls a pre-warm connects)
		Assert.Empty(_backend.Prewarmed);
		Assert.Empty(_backend.Identities);
		Assert.Contains(_log.Messages, x => x.Contains("a Play control of Home is under the pointer or the keyboard", StringComparison.Ordinal));
		Assert.Equal(0, _backend.Shutdowns);
	}

	[Fact]
	public async Task APlayControl_BeforeSignIn_AfterSignOut_OrWithAnotherPlayer_StartsNothing()
	{
		var prewarm = Make();
		prewarm.PlayIntended();
		prewarm.SignedIn();
		prewarm.SignedOut();
		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(0, _backend.Starts);

		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Vlc);
		prewarm.SignedIn();
		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(0, _backend.Starts);
	}

	[Fact]
	public async Task StartedAheadFromHome_AndNoPlayFollows_ItIsShutDown_AndTheNextPlayControlStartsItAgain()
	{
		var prewarm = Make(unused: TimeSpan.FromMilliseconds(300));
		prewarm.SignedIn();
		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(0, _backend.Shutdowns);

		await Until(() => _backend.Shutdowns == 1);
		Assert.Equal(1, _backend.Shutdowns); // no stray process at Home
		Assert.Contains(_log.Messages, x => x.Contains("[memory] the mpv backend was started ahead from Home and no Play followed", StringComparison.Ordinal));
		await Task.Delay(500);
		Assert.Equal(1, _backend.Shutdowns);
		Assert.Equal(1, _backend.Starts);

		prewarm.PlayIntended(); // armed again
		await Until(() => _backend.Starts == 2);
		Assert.Equal(2, _backend.Starts);
	}

	[Fact]
	public async Task AnItemPage_WhileTheStartFromHomeIsStillUnderWay_KeepsTheBackend()
	{
		// review m2 (A): the wait for a Play is begun only when the start is done, so an item page shown during the start found
		// no wait to cancel, and a minute later the backend was ended under a person sitting on the item page
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_backend.StartGate = gate.Task;
		var prewarm = Make(unused: TimeSpan.FromMilliseconds(300));
		prewarm.SignedIn();
		prewarm.PlayIntended();
		await Until(() => _backend.Starts == 1);
		Assert.Equal(1, _backend.Starts);

		prewarm.ItemPageOpened(); // the start still under way
		gate.SetResult();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(900);

		Assert.Equal(0, _backend.Shutdowns);
		Assert.Equal(1, _backend.Starts);
	}

	[Fact]
	public async Task AnItemPage_WhileTheUnusedBackendIsBeingShutDown_IsStartedAheadForAgain()
	{
		// review m2 (B): the item page cancelled the wait as its shutdown ran, so nothing was armed again and no page or Play
		// control started the backend ahead until the next sign-in
		var prewarm = Make(unused: TimeSpan.FromMilliseconds(300));
		prewarm.Delay = TimeSpan.Zero;
		prewarm.SignedIn();
		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_backend.ShutdownGate = ending.Task;
		await Until(() => _backend.Shutdowns == 1);
		Assert.Equal(1, _backend.Shutdowns);

		prewarm.ItemPageOpened(); // the shutdown still under way
		ending.SetResult();
		await Until(() => _backend.Starts == 2);

		Assert.Equal(2, _backend.Starts); // that page's pre-warm
		Assert.Equal(1, _backend.Shutdowns);
		await Until(() => _backend.Prewarmed.Count == 1);
		Assert.Equal([Alice], _backend.Prewarmed); // an item page's connects, as before
	}

	[Fact]
	public async Task ASignOut_WhileTheBackendIsStillBeingFound_LeavesNoBackendBehind()
	{
		// review m3: a cold Play, Back, sign-out, all while the backend is being looked for (off the caller's thread since 124, the
		// status not yet "starting"): the sign-out saw nothing to shut down and the start went on to a backend with no session
		var launcher = new SlowLauncher { ResolveTakes = TimeSpan.FromMilliseconds(600) };
		using var host = Host(launcher);
		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		var prewarm = new MpvPrewarm(host, _settings.Object, _log) { Identity = () => Alice };
		prewarm.SignedIn();

		var start = host.StartAsync(); // the Play's
		await Task.Delay(100); // the search is under way
		Assert.Equal(MpvBackendState.Starting, host.Status.State);
		prewarm.SignedOut();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(10));

		await Assert.ThrowsAnyAsync<Exception>(() => start.WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.All(launcher.Started, made => Assert.True(made.Killed || made.HasExited));
		Assert.NotEqual(MpvBackendState.Running, host.Status.State);
	}

	[Fact]
	public async Task ABackendThatHangsAtStart_IsReportedOnce_ToThePlayThatWaitedBehindTheStartAhead()
	{
		// review m6: the start ahead waited for hello (30 s in the app), failed, and the Play queued behind it started the backend
		// again and waited as long again. The Play takes the result of the start it waited behind
		var launcher = new SlowLauncher { Make = () => new FakeBackendProcess(sayHello: false) };
		using var host = new MpvBackendHost(launcher, new FakeSurface(), _hostLog) { HelloTimeout = TimeSpan.FromMilliseconds(600), ShutdownTimeout = TimeSpan.FromSeconds(2) };

		var clock = Stopwatch.StartNew();
		var ahead = host.StartAsync(); // from Home, or as the player page opens
		Assert.True(launcher.Entered.Wait(TimeSpan.FromSeconds(5)));
		var play = host.StartAsync(); // the Play's own, queued behind it
		var first = await Assert.ThrowsAsync<BridgeException>(() => ahead.WaitAsync(TimeSpan.FromSeconds(10)));
		var second = await Assert.ThrowsAsync<BridgeException>(() => play.WaitAsync(TimeSpan.FromSeconds(10)));

		Assert.Contains("did not say hello", first.Message, StringComparison.Ordinal);
		Assert.Equal(first.Message, second.Message);
		Assert.Single(launcher.Started); // not started a second time
		Assert.True(clock.ElapsedMilliseconds < 1100, $"reported after {clock.ElapsedMilliseconds} ms: two hello waits");

		launcher.Make = null; // the next Play asked for starts afresh
		await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(MpvBackendState.Running, host.Status.State);
	}

	[Fact]
	public async Task StartedAheadFromHome_APlay_AnItemPage_OrAPlayControlAgain_KeepsIt()
	{
		var prewarm = Make(unused: TimeSpan.FromMilliseconds(300));
		prewarm.SignedIn();
		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		State("opening"); // its Play
		await Task.Delay(900);
		Assert.Equal(0, _backend.Shutdowns);

		var other = new MpvPlayStartTests();
		var second = other.Make(unused: TimeSpan.FromMilliseconds(300));
		second.SignedIn();
		second.PlayIntended();
		await second.Current.WaitAsync(TimeSpan.FromSeconds(5));
		second.ItemPageOpened(); // Play is one click away there: it stays, as one that page started would
		await Task.Delay(900);
		Assert.Equal(0, other._backend.Shutdowns);
		Assert.Equal(1, other._backend.Starts);

		var third = new MpvPlayStartTests();
		var again = third.Make(unused: TimeSpan.FromMilliseconds(600));
		again.SignedIn();
		again.PlayIntended();
		await again.Current.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(400);
		again.PlayIntended(); // the pointer is on a Play control still: the wait starts over
		await Task.Delay(400);
		Assert.Equal(0, third._backend.Shutdowns);
		await Until(() => third._backend.Shutdowns == 1);
		Assert.Equal(1, third._backend.Shutdowns);
	}

	[Fact]
	public async Task StartedAheadFromHome_ASignOut_OrTheClose_EndsTheWait_AndAnOpenPlayerPageHoldsIt()
	{
		var prewarm = Make(unused: TimeSpan.FromMilliseconds(300));
		prewarm.SignedIn();
		prewarm.PlayIntended();
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		prewarm.SignedOut(); // shuts it down itself, once
		await prewarm.Current.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(700);
		Assert.Equal(1, _backend.Shutdowns);

		var other = new MpvPlayStartTests();
		var closing = other.Make(unused: TimeSpan.FromMilliseconds(300));
		closing.SignedIn();
		closing.PlayIntended();
		await closing.Current.WaitAsync(TimeSpan.FromSeconds(5));
		closing.Cancel("closing"); // the close shuts the backend down itself
		await Task.Delay(700);
		Assert.Equal(0, other._backend.Shutdowns);

		var third = new MpvPlayStartTests();
		var open = true;
		var held = third.Make(unused: TimeSpan.FromMilliseconds(200), playerOpen: () => open);
		held.SignedIn();
		held.PlayIntended();
		await held.Current.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(700);
		Assert.Equal(0, third._backend.Shutdowns); // a player page is open: its play is starting
		third.State("playing");
		open = false;
	}

	// ---- libmpv is probed off the caller's thread, once ----

	[Fact]
	public async Task HomeShown_ProbesLibmpvOnce_OffTheCallersThread_AndStartsNoBackend()
	{
		var prewarm = Make();
		var probes = 0;
		var thread = 0;
		prewarm.LibmpvProbe = () =>
		{
			Interlocked.Increment(ref probes);
			thread = Environment.CurrentManagedThreadId;
			Thread.Sleep(400); // the DLLs, from disk
			return "";
		};
		prewarm.SignedIn();

		var clock = Stopwatch.StartNew();
		prewarm.HomeShown();
		Assert.True(clock.ElapsedMilliseconds < 200, $"HomeShown kept its caller for {clock.ElapsedMilliseconds} ms");
		prewarm.HomeShown(); // Home again, a refresh
		await prewarm.Probe.WaitAsync(TimeSpan.FromSeconds(5));
		prewarm.HomeShown();
		await prewarm.Probe.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(1, probes);
		Assert.NotEqual(Environment.CurrentManagedThreadId, thread);
		Assert.Equal(0, _backend.Starts);
		Assert.Contains(_log.Messages, x => x.Contains("[perf] libmpv probed off the UI thread", StringComparison.Ordinal) && x.Contains("usable", StringComparison.Ordinal));
	}

	[Fact]
	public async Task HomeShown_WithAnotherPlayer_OrMpvsOwnControls_LoadsNothing_AndAsksAgainOnceTheyAreChosen()
	{
		var prewarm = Make();
		var probes = 0;
		string? answer = null; // Nixie's controls aren't chosen
		prewarm.LibmpvProbe = () =>
		{
			Interlocked.Increment(ref probes);
			return answer;
		};

		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Vlc);
		prewarm.HomeShown();
		await prewarm.Probe.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(0, probes);

		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		prewarm.HomeShown();
		await prewarm.Probe.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(1, probes);
		Assert.DoesNotContain(_log.Messages, x => x.Contains("libmpv probed", StringComparison.Ordinal));

		answer = "libmpv-2.dll was not found";
		prewarm.HomeShown();
		await prewarm.Probe.WaitAsync(TimeSpan.FromSeconds(5));
		prewarm.HomeShown();
		await prewarm.Probe.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(2, probes);
		Assert.Contains(_log.Messages, x => x.Contains("not usable: libmpv-2.dll was not found", StringComparison.Ordinal));
	}

	// ---- which focus is the person's own ----

	[Theory]
	[InlineData(true, 10_000, 5_000, 10_050, true)] // an arrow key, then the focus it moved
	[InlineData(true, 0, 5_000, 5_100, false)] // Drive-in's own focus on arrival: no input at all
	[InlineData(true, 4_950, 5_000, 5_100, false)] // the click or key that opened Home, then Home's own focus
	[InlineData(true, 5_200, 5_000, 5_250, false)] // within the arrival's grace: still the way in
	[InlineData(true, 5_401, 5_000, 5_450, true)]
	[InlineData(true, 10_000, 5_000, 11_001, false)] // a key long before: a focus that moved by itself (a refresh)
	[InlineData(true, 10_000, 5_000, 11_000, true)]
	[InlineData(false, 10_000, 5_000, 10_050, false)] // nothing focused
	[InlineData(true, 10_000, 5_000, 9_000, false)] // a clock that went back
	public void AFocusOnAPlayControl_CountsOnlyAsThePersonsOwnMove(bool focused, long userActedAt, long arrivedAt, long now, bool counts) =>
		Assert.Equal(counts, PlayIntent.FocusCounts(focused, userActedAt, arrivedAt, now, graceMs: 400));
}
