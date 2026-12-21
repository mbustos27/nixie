using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>
/// devlogs (2026-12-06, the owner: "Its also kinda been freezing randomly lately"): the UI thread's watch. A no-op posted to the
/// window's queue, timed: a freeze (1 s or more) is a Warning when it ends and once more at 5 s while it lasts; a hitch (250 ms
/// to 1 s) a Debug line in a detailed run only; a sleep or a power change over the wait never counts. Driven by hand: a fake
/// clock and counters, and the "UI thread" is the test running the posted action when it chooses.
/// </summary>
public sealed class FreezeWatchTests
{
	private sealed class Meter : FreezeWatch.IMeter
	{
		public long Awake = 1_000_000;
		public long Wall = 5_000_000;
		public FreezeWatch.Reading Counters = new(TimeSpan.FromMilliseconds(40), 10, 4, 1, TimeSpan.FromSeconds(30));
		public (long, long) Bytes = (300L * 1048576, 900L * 1048576);

		public FreezeWatch.Clock Now() => new(Awake, Wall);

		public FreezeWatch.Reading Read() => Counters;

		public (long Heap, long WorkingSet) Memory() => Bytes;

		/// <summary>Time goes on while the PC is awake.</summary>
		public void Pass(long ms)
		{
			Awake += ms;
			Wall += ms;
		}
	}

	private sealed class Rig
	{
		public readonly Meter Meter = new();
		public readonly CoreListLogger<FreezeWatch> Log = new();
		public readonly List<Action> Queue = [];
		public bool Detailed;
		public bool Resting;
		public bool Refuse;
		public bool Debugging; // never the test run's own debugger
		public Func<FreezeWatch.Facts> Facts = () => new("HomePage", "pressed Enter 0.4 s ago", "playing", "running the Home rows' build");
		public readonly FreezeWatch Watch;

		public Rig() => Watch = new FreezeWatch(action =>
		{
			if (Refuse)
			{
				return false;
			}

			Queue.Add(action);
			return true;
		}, Log, Meter, () => Facts(), () => Detailed, () => Resting, () => Debugging);

		/// <summary>The UI thread runs what waits (the no-op answers now).</summary>
		public void UiRuns()
		{
			var waiting = Queue.ToList();
			Queue.Clear();
			waiting.ForEach(a => a());
		}

		/// <summary>One tick after <paramref name="ms"/>; the watch's thread looks.</summary>
		public void After(long ms)
		{
			Meter.Pass(ms);
			Watch.Tick();
		}

		/// <summary>A wait of <paramref name="ms"/>: posted, the UI thread answers after it, and the watch looks.</summary>
		public void Wait(long ms)
		{
			Watch.Tick();             // posts
			Meter.Pass(ms);
			UiRuns();                 // the UI thread answers
			After(FreezeWatch.EveryMs);  // the watch sees it
		}

		public List<(LogLevel Level, string Message)> Lines => [.. Log.Entries.Select(e => (e.Level, e.Message))];
	}

	[Fact]
	public void AFreezeOfASecondAndAHalf_IsAWarningWhenItEnds_WithEveryField()
	{
		var rig = new Rig();
		rig.Watch.Tick(); // posts
		rig.Meter.Pass(1500);
		rig.Meter.Counters = new(TimeSpan.FromMilliseconds(40 + 820), 13, 5, 2, TimeSpan.FromSeconds(31.5));
		rig.UiRuns();
		Assert.Empty(rig.Lines); // said when the watch looks, on its own thread
		rig.After(FreezeWatch.EveryMs);

		var (level, line) = Assert.Single(rig.Lines);
		Assert.Equal(LogLevel.Warning, level);
		Assert.Equal("[freeze] the window didn't answer for 1500 ms (GC pause 820 ms, gen0 +3, gen1 +1, gen2 +1; heap 300 MB, working set 900 MB; "
			+ "CPU 100% of one core; page HomePage; last input pressed Enter 0.4 s ago; video playing; UI work running the Home rows' build)", line);
	}

	[Fact]
	public void TheFacts_AreWhatTheLastLookInsideTheWaitFound_NotWhatRanAfterIt()
	{
		// the gate's first run: the harness's block had ended when the line was written, so it said "last ran", not "running"
		var rig = new Rig();
		var holding = true;
		rig.Facts = () => new("HomePage", "pressed Tab 0.2 s ago", "none", holding ? "running the harness's block" : "last ran the harness's block 0.0 s ago");
		rig.Watch.Tick(); // posts
		for (var i = 0; i < 6; i++)
		{
			rig.After(FreezeWatch.EveryMs); // 1.5 s of looks while it waits
		}

		holding = false;
		rig.UiRuns();
		rig.After(FreezeWatch.EveryMs);

		var (level, line) = Assert.Single(rig.Lines);
		Assert.Equal(LogLevel.Warning, level);
		Assert.EndsWith("UI work running the harness's block)", line);
	}

	[Theory]
	[InlineData(999, false, null)]
	[InlineData(999, true, LogLevel.Debug)]
	[InlineData(400, true, LogLevel.Debug)]
	[InlineData(400, false, null)]
	[InlineData(249, true, null)]
	[InlineData(1000, false, LogLevel.Warning)]
	public void TheBounds_AFreezeFromOneSecond_AHitchFrom250Ms_OnlyInADetailedRun(long ms, bool detailed, LogLevel? said)
	{
		var rig = new Rig { Detailed = detailed };
		rig.Wait(ms);

		if (said is null)
		{
			Assert.Empty(rig.Lines);
		}
		else
		{
			var (level, line) = Assert.Single(rig.Lines);
			Assert.Equal(said, level);
			Assert.Contains($" {ms} ms", line);
			Assert.StartsWith(said == LogLevel.Debug ? "[freeze] a hitch: the window answered after" : "[freeze] the window didn't answer for", line);
		}
	}

	[Fact]
	public void AFreezeStillGoingAtFiveSeconds_IsSaidOnceMore_ThenItsEnd()
	{
		var rig = new Rig();
		rig.Watch.Tick();
		for (var i = 0; i < 30; i++)
		{
			rig.After(FreezeWatch.EveryMs); // 7.5 s of looks, no answer
		}

		var still = Assert.Single(rig.Lines);
		Assert.Equal(LogLevel.Warning, still.Level);
		Assert.StartsWith("[freeze] the window hasn't answered for 5000 ms, and still waits (GC pause", still.Message);
		Assert.Empty(rig.Queue.Skip(1)); // one no-op at a time: none posted while one waits

		rig.UiRuns();
		rig.After(FreezeWatch.EveryMs);
		Assert.Equal(2, rig.Lines.Count);
		Assert.StartsWith("[freeze] the window didn't answer for 7500 ms (", rig.Lines[1].Message);
	}

	[Fact]
	public void ADebuggersBreak_IsDebugLines_NeverAFreezeWarning()
	{
		// the review (1.12.2): a break in a debugger holds the UI thread as a freeze would
		var rig = new Rig { Debugging = true };
		rig.Watch.Tick();
		for (var i = 0; i < 30; i++)
		{
			rig.After(FreezeWatch.EveryMs); // 7.5 s held at a breakpoint
		}

		rig.UiRuns();
		rig.After(FreezeWatch.EveryMs);
		Assert.Equal(2, rig.Lines.Count);
		Assert.All(rig.Lines, l => Assert.Equal(LogLevel.Debug, l.Level));
		Assert.StartsWith("[freeze] the window hasn't answered for 5000 ms", rig.Lines[0].Message);
		Assert.StartsWith("[freeze] the window didn't answer for 7500 ms (", rig.Lines[1].Message);

		// the debugger gone (detached): a freeze is a Warning again
		rig.Debugging = false;
		rig.Wait(1500);
		Assert.Equal(LogLevel.Warning, rig.Lines[^1].Level);
	}

	[Fact]
	public void ASleepIsNeverAFreeze_TheWallClockRanOnPastTheAwakeOne()
	{
		var rig = new Rig { Detailed = true };
		rig.Watch.Tick();
		rig.Meter.Awake += 1500;          // awake for 1.5 s of it (the resume's own work)
		rig.Meter.Wall += 1500 + 3_600_000; // and an hour asleep
		rig.UiRuns();
		rig.After(FreezeWatch.EveryMs);

		var (level, line) = Assert.Single(rig.Lines);
		Assert.Equal(LogLevel.Debug, level);
		Assert.Equal("[freeze] a wait of 1500 ms that a sleep or a power change fell in: not counted", line);
	}

	[Fact]
	public void ASleepThatLastsPastFiveSeconds_SaysNoStillLine()
	{
		var rig = new Rig();
		rig.Watch.Tick();
		rig.Meter.Awake += 6000;
		rig.Meter.Wall += 6000 + 60_000;
		rig.Watch.Tick();
		Assert.Empty(rig.Lines);
	}

	[Fact]
	public void APowerChangeOrARestInTheWait_IsNotAFreeze()
	{
		// modern standby: the awake clock may run on while the app is held, so Windows' own word counts too
		var power = new Rig();
		power.Watch.Tick();
		power.Meter.Pass(3000);
		power.Watch.NotePower();
		power.UiRuns();
		power.After(FreezeWatch.EveryMs);
		Assert.Empty(power.Lines);

		var rest = new Rig();
		rest.Watch.Tick();
		rest.Resting = true;              // the display went off while it waited
		rest.After(FreezeWatch.EveryMs);
		Assert.Empty(rest.Queue.Skip(1)); // nothing more posted while the PC rests
		rest.Meter.Pass(3000);
		rest.Resting = false;
		rest.UiRuns();
		rest.After(FreezeWatch.EveryMs);
		Assert.Empty(rest.Lines);

		// and the next wait, awake and plain, is a freeze again
		rest.Wait(1200);
		Assert.Single(rest.Lines);
	}

	[Fact]
	public void NothingIsPostedWhileThePcRests()
	{
		var rig = new Rig { Resting = true };
		rig.After(FreezeWatch.EveryMs);
		rig.After(FreezeWatch.EveryMs);
		Assert.Empty(rig.Queue);
	}

	[Fact]
	public void AQueueThatRefuses_IsTriedAgain_AndNeverAFreeze()
	{
		var rig = new Rig { Refuse = true };
		rig.Watch.Tick();
		rig.Meter.Pass(10_000);
		rig.Watch.Tick();
		Assert.Empty(rig.Lines);
		rig.Refuse = false;
		rig.Watch.Tick();
		Assert.Single(rig.Queue);
	}

	[Fact]
	public void FactsThatThrow_StillLeaveTheLine()
	{
		var rig = new Rig { Facts = () => throw new InvalidOperationException("closing") };
		rig.Wait(2000);

		var (_, line) = Assert.Single(rig.Lines);
		Assert.Contains("the window didn't answer for 2000 ms", line);
		Assert.Contains("page ? (InvalidOperationException)", line);
	}

	[WindowsFact(NeedsWindows.Kernel32)]
	public void TheProcessMeter_ReadsRealClocksAndCounters()
	{
		var meter = new FreezeWatch.ProcessMeter();
		var a = meter.Now();
		Thread.Sleep(30);
		var b = meter.Now();
		Assert.InRange(b.Awake - a.Awake, 15, 2000);
		Assert.InRange(b.Wall - a.Wall, 15, 2000);
		var (heap, workingSet) = meter.Memory();
		Assert.True(heap > 0 && workingSet > heap);
		Assert.True(meter.Read().Cpu > TimeSpan.Zero);
	}
}
