using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace FluentFin.Core;

/// <summary>What one <see cref="MemoryTrim.Run(TrimKind)"/> did: durations and sizes only (design rule 10).</summary>
public sealed record TrimResult(long CommittedBefore, long CommittedAfter, long WorkingSetBefore, long WorkingSetAfter, int Milliseconds)
{
	public override string ToString() =>
		$"GC committed {CommittedBefore >> 20} -> {CommittedAfter >> 20} MB, working set {WorkingSetBefore >> 20} -> {WorkingSetAfter >> 20} MB, {Milliseconds} ms";
}

/// <summary>How much a tidy-up does (124): what it costs the window decides when each may run (<see cref="TrimRules"/>).</summary>
public enum TrimKind
{
	/// <summary>
	/// A background collection is asked for and not waited on: the app's threads stop only for its short phases, nothing is
	/// compacted. The one kind that may run while the person is using the app.
	/// </summary>
	Light,

	/// <summary>
	/// One blocking, compacting collection, the large object heap compacted too: every thread of the app, the window's included,
	/// stops until it is done (0.3 to 1.1 s measured at 200 MB of heap). Only while nobody is using the app.
	/// </summary>
	Full,

	/// <summary><see cref="Full"/>, then the working set emptied: the window is minimised, the display off or the PC going to standby.</summary>
	FullAndEmpty,
}

/// <summary>
/// Nixie 1.16 (optimization, stage 0): hands memory the app no longer uses back to Windows. At 25,000 titles the library index's
/// load and save leave about 100 MB of large buffers (the 21 MB saved file's bytes and text, copies of it) in the large object heap, and the
/// first screens leave a gen 0 budget of tens of MB; the runtime keeps both committed until a full compacting collection.
/// <see cref="TrimKind.Full"/> runs that collection, once, with the large object heap compacted, and
/// (<see cref="TrimKind.FullAndEmpty"/>) empties the working set so pages not touched again stay out of RAM. A blocking collection
/// stops every thread of the app whichever thread asks for it: the callers run it only while nobody is using the app (minimised,
/// display off, idle), never during a play, and never on the window's own thread (124: <see cref="TrimRunner"/>).
/// </summary>
public static class MemoryTrim
{
	public static TrimResult Run(bool workingSet) => Run(workingSet ? TrimKind.FullAndEmpty : TrimKind.Full);

	public static TrimResult Run(TrimKind kind)
	{
		var watch = Stopwatch.StartNew();
		var committedBefore = GC.GetGCMemoryInfo().TotalCommittedBytes;
		var workingSetBefore = Environment.WorkingSet;

		if (kind == TrimKind.Light)
		{
			// 124: not blocking, not compacting: with the runtime's concurrent collector (the default, and Nixie's) this is a
			// background gen 2. It returns at once; what it frees shows in the next reading, not this one
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: false);
			return new TrimResult(committedBefore, GC.GetGCMemoryInfo().TotalCommittedBytes, workingSetBefore, Environment.WorkingSet, (int)watch.ElapsedMilliseconds);
		}

		GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
		GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
		var committedAfter = GC.GetGCMemoryInfo().TotalCommittedBytes;

		if (kind == TrimKind.FullAndEmpty)
		{
			try
			{
				using var self = Process.GetCurrentProcess();
				_ = EmptyWorkingSet(self.Handle);
			}
			catch (Exception)
			{
				// no handle to ask with: the collection above still gave its memory back
			}
		}

		return new TrimResult(committedBefore, committedAfter, workingSetBefore, Environment.WorkingSet, (int)watch.ElapsedMilliseconds);
	}

	[DllImport("psapi.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool EmptyWorkingSet(nint process);
}

/// <summary>Why a tidy-up is asked for.</summary>
public enum TrimReason
{
	/// <summary>The window was minimised, the display went off or the PC is going to standby, a few seconds ago.</summary>
	Background,

	/// <summary>Open and idle: the ten-minute tidy-up.</summary>
	Idle,

	/// <summary>Over the memory limit of Settings (<see cref="MemoryBudget"/>), or Windows is short of memory.</summary>
	Budget,
}

/// <summary>
/// 124 (the all-themes hunt, and a log of a real evening: gaps of 1.3 and 2.3 s with one or two gen 2 collections in them): which
/// tidy-up may run now. The full one stops the window for as long as it takes, so it waits until nobody is there:
/// <list type="bullet">
/// <item>never while a player page is open;</item>
/// <item>the person is using the app (a key, a click, the wheel or a gamepad button in Nixie, or a page opened, within
/// <see cref="ActiveSeconds"/>; or any key or mouse input on this PC within the idle time asked): the idle tidy-up waits, and one
/// for the memory limit is the light kind (the caller paces it: at most every 30 s, longer each time);</item>
/// <item>otherwise the full kind; the working set is emptied only when the window is away (<see cref="TrimReason.Background"/>)
/// or the memory limit asks for it.</item>
/// </list>
/// The idle test used Windows' last-input time alone, which a gamepad never moves: someone on the couch counted as idle after a
/// minute, and the ten-minute tidy-up, or one for the memory limit every 30 s, ran as they moved between pages.
/// </summary>
public static class TrimRules
{
	/// <summary>Input in Nixie, or a page opened, this recently: the person is using the app.</summary>
	public const int ActiveSeconds = 60;

	/// <param name="reason">Why it is asked for.</param>
	/// <param name="playerOpen">A player page is open.</param>
	/// <param name="away">The window is minimised, the display off or the PC going to standby, now.</param>
	/// <param name="sinceAppInput">Since the last key, click, wheel or gamepad button in Nixie, or page opened; null when there was none yet.</param>
	/// <param name="sincePcInput">Since the last key or mouse input anywhere on this PC (Windows' own count).</param>
	/// <param name="idleNeeded">The PC idle time the idle tidy-up asks for (60 s; the harness sets its own).</param>
	/// <param name="emptyToo">A full tidy-up for the memory limit also empties the working set (Windows is short of memory).</param>
	/// <returns>The kind to run, or null: not now.</returns>
	/// <param name="foreground">Nixie's window is the one in front. Behind a game or a browser the keys and the mouse are theirs:
	/// for the memory limit they do not count as using Nixie (review m4: the full tidy-up never ran there, so the limit was
	/// not kept exactly where another program needs the memory).</param>
	public static TrimKind? Choose(TrimReason reason, bool playerOpen, bool away, TimeSpan? sinceAppInput, TimeSpan sincePcInput, TimeSpan idleNeeded, bool emptyToo = false, bool foreground = true)
	{
		if (playerOpen)
		{
			return null; // a play's frames never wait on it
		}

		if (reason == TrimReason.Background)
		{
			return away ? TrimKind.FullAndEmpty : null; // back already: the person is there again
		}

		var inNixie = sinceAppInput is { } app && app < TimeSpan.FromSeconds(ActiveSeconds);
		var onThisPc = sincePcInput < idleNeeded && (foreground || reason == TrimReason.Idle); // the idle tidy-up is a courtesy: any use of the PC puts it off
		var inUse = !away && (inNixie || onThisPc);
		return reason switch
		{
			TrimReason.Idle => inUse ? null : TrimKind.Full,
			_ => inUse ? TrimKind.Light : emptyToo ? TrimKind.FullAndEmpty : TrimKind.Full,
		};
	}
}

/// <summary>
/// 124: the memory limit's tidy-ups in order, with no clock, thread or Windows call of its own (the app's timer feeds it): when
/// one is due (<see cref="BudgetPace"/>), which kind (<see cref="TrimRules"/>), the full one owed after a light one, and the
/// wait that grows while a tidy-up leaves Nixie over the limit (30 s, then 60, 120, 240, 480, 600). The wait is set from a full
/// tidy-up's result only, in <see cref="Done"/>: set before it ran as well (review M1), it started over at 30 s each time and
/// never passed 60, so a PC left over the limit ran a full blocking collection every minute all night.
/// </summary>
public sealed class BudgetTrims(int baseSeconds, int maxSeconds)
{
	private readonly BudgetPace _pace = new(baseSeconds, maxSeconds);
	private bool _owedFull; // a light one ran while the app was in use: the full one once it is not
	private bool _lowAtStart;

	/// <summary>When any tidy-up last started (the idle and background ones too: the app sets it for those).</summary>
	public DateTime LastRun { get; set; } = DateTime.MinValue;

	/// <summary>Seconds until the limit is looked at again.</summary>
	public int Spacing => _pace.Spacing;

	/// <summary>One look. The kind to start now, or null. A full kind's result is then given to <see cref="Done"/>.</summary>
	/// <param name="used">Nixie's private working set in bytes (asked only when a tidy-up is due).</param>
	/// <param name="busy">A tidy-up is under way.</param>
	/// <param name="kindFor">TrimRules' answer now for the memory limit; its argument: the working set is to be emptied too.</param>
	public TrimKind? Look(DateTime now, int? budgetMb, bool systemLow, bool playerOpen, bool busy, Func<long> used, Func<bool, TrimKind?> kindFor)
	{
		_pace.Saw(now, systemLow);
		var due = _pace.Due(now, budgetMb); // 1.21: a changed limit is due at once
		// a light one ran while the app was in use, and now nobody is there: the full one, without the light one's longer wait
		var owed = _owedFull && budgetMb is not null && now - LastRun >= TimeSpan.FromSeconds(baseSeconds) && kindFor(false) is TrimKind.Full or TrimKind.FullAndEmpty;
		if ((!due && !owed) || busy)
		{
			return null;
		}

		var action = MemoryBudget.Decide(used(), budgetMb, playerOpen, systemLow);
		if (action == TrimAction.None)
		{
			_pace.Fine();
			_owedFull = false;
			return null;
		}

		if (kindFor(action == TrimAction.CollectAndEmpty) is not { } kind)
		{
			return null;
		}

		LastRun = now;
		_lowAtStart = systemLow;
		if (kind == TrimKind.Light)
		{
			// in use: a background collection, asked for and not waited on. What it frees is not known here, so the next one waits
			// twice as long (up to the longest): never one every half minute under the person's hands
			_owedFull = true;
			_pace.Trimmed(now, unsettled: true, systemLow);
			return kind;
		}

		_owedFull = false;
		return kind; // the wait is set when it is done, from what it left; until then the caller says "busy"
	}

	/// <summary>A full tidy-up <see cref="Look"/> started is done: the next wait, from what it left.</summary>
	public void Done(DateTime now, long usedAfter, int? budgetMb, bool systemLowAfter) =>
		_pace.Trimmed(now, MemoryBudget.Unsettled(usedAfter, budgetMb, systemLowAfter), _lowAtStart); // 1.21: Windows still short counts too
}

/// <summary>
/// 124: runs a tidy-up on the thread pool, one at a time, and says what it did when it is done. The caller (the window's timer)
/// never waits on it: before, the collection ran inside the timer's tick, on the window's thread.
/// </summary>
public sealed class TrimRunner(Func<TrimKind, TrimResult> run, Action<string, TrimKind, TrimResult> done)
{
	private int _busy;

	/// <summary>The tidy-up under way, or the last one; completes, never faults.</summary>
	public Task Current { get; private set; } = Task.CompletedTask;

	/// <summary>One is under way.</summary>
	public bool Busy => Volatile.Read(ref _busy) == 1;

	/// <summary>Starts one unless one is under way; false when it did not start.</summary>
	public bool Start(string why, TrimKind kind)
	{
		if (Interlocked.Exchange(ref _busy, 1) == 1)
		{
			return false;
		}

		Current = Task.Run(() =>
		{
			try
			{
				var result = run(kind);
				done(why, kind, result);
			}
			catch (Exception)
			{
				// a tidy-up that failed tidied nothing: the next one is asked for as usual
			}
			finally
			{
				Volatile.Write(ref _busy, 0);
			}
		});
		return true;
	}
}
