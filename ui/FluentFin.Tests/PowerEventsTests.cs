using System.Text.RegularExpressions;
using FluentFin.Services;
using Microsoft.Win32;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.2: a standby handler subscribed on the window's thread was never called. SystemEvents keeps the subscriber's
/// SynchronizationContext and calls through its Send; WinUI's context does not support Send, it throws, and SystemEvents drops
/// the exception. Here: a context whose Send throws the same way, both ways of subscribing, and the event raised by the route a
/// real standby takes (WM_POWERBROADCAST to this process's own SystemEvents window; nothing is asked of Windows, the PC does
/// not sleep). Not tried with a real sleep.
/// </summary>
[Collection("PowerEvents")]
public sealed partial class PowerEventsTests
{
	/// <summary>As WinUI's DispatcherQueueSynchronizationContext: Post works, Send is not supported.</summary>
	private sealed class NoSend : SynchronizationContext
	{
		public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException("Send is not supported");

		public override void Post(SendOrPostCallback d, object? state) => ThreadPool.QueueUserWorkItem(_ => d(state));

		public override SynchronizationContext CreateCopy() => this;
	}

	/// <summary>Runs <paramref name="subscribe"/> as the app's start does: on a thread whose context has no Send.</summary>
	private static void OnAWindowsThread(Action subscribe)
	{
		Exception? failed = null;
		var thread = new Thread(() =>
		{
			SynchronizationContext.SetSynchronizationContext(new NoSend());
			try
			{
				subscribe();
			}
			catch (Exception ex)
			{
				failed = ex;
			}
		});
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
		Assert.Null(failed);
	}

	[Fact]
	public void AHandlerSubscribedOnTheWindowsThread_IsCalledOnStandbyAndOnResume_AndTheOldWayNeverWas()
	{
		var heard = new List<(PowerModes Mode, bool OnACallersContext)>();
		var oldWay = 0;
		PowerModeChangedEventHandler old = (_, _) => Interlocked.Increment(ref oldWay);
		PowerModeChangedEventHandler? listened = null;
		OnAWindowsThread(() =>
		{
			SystemEvents.PowerModeChanged += old; // as 1.23.1 subscribed
			listened = PowerEvents.Listen(mode =>
			{
				lock (heard)
				{
					heard.Add((mode, SynchronizationContext.Current is NoSend));
				}
			});
			Assert.IsType<NoSend>(SynchronizationContext.Current); // the caller's context is left as it was
		});
		try
		{
			Assert.True(PowerEvents.TellThisProcess(PowerModes.Suspend), "SystemEvents has no window in this process");
			Assert.True(PowerEvents.TellThisProcess(PowerModes.Resume));
			lock (heard)
			{
				Assert.Equal([(PowerModes.Suspend, false), (PowerModes.Resume, false)], heard);
			}

			// the fault this fixes, seen: the same event never reached the handler subscribed under the window's context
			Assert.Equal(0, Volatile.Read(ref oldWay));

			// Stop ends it with the delegate Listen gave back
			PowerEvents.Stop(listened);
			Assert.True(PowerEvents.TellThisProcess(PowerModes.Suspend));
			lock (heard)
			{
				Assert.Equal(2, heard.Count);
			}
		}
		finally
		{
			PowerEvents.Stop(listened);
			SystemEvents.PowerModeChanged -= old;
		}
	}

	[Fact]
	public void TheHandlerIsNotHeldUpByItsSubscribersThread()
	{
		// the subscriber's thread is busy (the window's, in the app, as Windows goes to standby): the handler still runs
		using var release = new ManualResetEventSlim();
		using var subscribed = new ManualResetEventSlim();
		var calls = 0;
		PowerModeChangedEventHandler? listened = null;
		var window = new Thread(() =>
		{
			SynchronizationContext.SetSynchronizationContext(new NoSend());
			listened = PowerEvents.Listen(_ => Interlocked.Increment(ref calls));
			subscribed.Set();
			release.Wait(TimeSpan.FromSeconds(30));
		});
		window.Start();
		try
		{
			Assert.True(subscribed.Wait(TimeSpan.FromSeconds(30)));
			Assert.True(PowerEvents.TellThisProcess(PowerModes.Suspend));
			Assert.Equal(1, Volatile.Read(ref calls));
		}
		finally
		{
			release.Set();
			window.Join(TimeSpan.FromSeconds(30));
			PowerEvents.Stop(listened);
		}
	}

	[GeneratedRegex(@"SystemEvents\.\w+\s*[+-]=")]
	private static partial Regex Subscription();

	/// <summary>No file of the app subscribes to SystemEvents by itself: PowerEvents is the one place, so none is deaf again.</summary>
	[Fact]
	public void OnlyPowerEventsSubscribesToSystemEvents()
	{
		var root = Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin");
		var others = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
			.Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
				&& !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
				&& Path.GetFileName(file) != "PowerEvents.cs"
				&& Subscription().IsMatch(File.ReadAllText(file)))
			.Select(Path.GetFileName)
			.ToList();
		Assert.True(others.Count == 0, "subscribes to SystemEvents without PowerEvents: " + string.Join(", ", others));
		var core = Directory.EnumerateFiles(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin.Core"), "*.cs", SearchOption.AllDirectories)
			.Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && Subscription().IsMatch(File.ReadAllText(file)))
			.Select(Path.GetFileName)
			.ToList();
		Assert.Empty(core);
	}

	/// <summary>The two that were deaf go through it: Watch together's standby step, and the player's frame release (posted to its page).</summary>
	[Fact]
	public void TheTwoStandbyHandlers_GoThroughPowerEvents()
	{
		var app = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "App.xaml.cs"));
		Assert.Contains("_ = PowerEvents.Listen(mode =>", app);
		// 1.23.2: and the wake is heard by Windows' other word too (it also comes when the PC woke with nobody at it)
		Assert.Contains("PowerManager.SystemSuspendStatusChanged += (_, _) =>", app);
		Assert.Contains("SystemSuspendStatus.AutoResume or Microsoft.Windows.System.Power.SystemSuspendStatus.ManualResume)", app);
		Assert.Contains("_ = flow.Power(sleeps: false);", app);
		// a subscription waits on no other thread after the app's first (a player page subscribes each time it opens)
		var events = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "PowerEvents.cs"));
		Assert.Equal(1, Regex.Matches(events, @"Task\.Run\(").Count);
		Assert.Contains("_ = s_ownThread.Value;", events);
		var frames = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views", "VideoPlayerPage.Frames.cs")).Replace("\r\n", "\n");
		Assert.Contains("_framesPower = PowerEvents.Listen(OnFramesPowerModeChanged);", frames);
		Assert.Contains("PowerEvents.Stop(_framesPower);", frames);
		Assert.Contains("DispatcherQueue.TryEnqueue(() => ViewModel.MpvControls?.ReleaseFrames());", frames);
	}
}
