using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core;

/// <summary>
/// devlogs (2026-12-06, the owner: "Its also kinda been freezing randomly lately"; Windows recorded no hang for the installed
/// copy): the window's UI thread, watched in every run. A thread of its own posts a no-op to the window's queue every
/// <see cref="EveryMs"/> and measures how late it runs. A wait of <see cref="FreezeMs"/> or more is a Warning when it ends
/// (<c>[freeze] the window didn't answer for N ms</c>), and once more while it lasts at <see cref="StillMs"/>; in a detailed run a
/// hitch of <see cref="HitchMs"/> or more is a Debug line. Each line says what helps find the cause: the GC's pause and
/// collections during it, the heap and the working set, the process's CPU over it, and the page, the last input, the video and
/// the UI thread's last named work (<see cref="Facts"/>: kinds only, never a title or a name), as the last look inside the wait
/// found them (what held the thread, not what ran after it).
/// <list type="bullet">
/// <item>Costs nothing until something freezes: one post at a time (none while one waits), a few counters read on its own thread.</item>
/// <item>A sleep is never a freeze: the wait is timed on the awake clock (it stops in sleep and hibernation), and one whose wall
/// clock ran on <see cref="SleptMs"/> past it, or that a power change (<see cref="NotePower"/>) or a rest (standby, the display
/// off) fell in, is not counted.</item>
/// <item>A debugger's break is never a freeze: while one is attached the lines are Debug, not Warning.</item>
/// <item>Its thread never touches a UI object: it posts (<c>post</c>) and reads numbers; the facts are read from fields the UI
/// thread keeps.</item>
/// </list>
/// </summary>
public sealed class FreezeWatch
{
	/// <summary>How often it posts its no-op (none while one waits).</summary>
	public const int EveryMs = 250;

	/// <summary>A wait this long or longer is a freeze (a Warning when it ends).</summary>
	public const int FreezeMs = 1000;

	/// <summary>A wait this long or longer is a hitch (a Debug line, in a detailed run).</summary>
	public const int HitchMs = 250;

	/// <summary>A freeze still going this long is said once while it lasts.</summary>
	public const int StillMs = 5000;

	/// <summary>A wall clock this far past the awake clock over a wait: the PC slept in it.</summary>
	public const int SleptMs = 1000;

	/// <summary>The clocks (ms): the awake one stops in sleep and hibernation, the wall one does not.</summary>
	public readonly record struct Clock(long Awake, long Wall);

	/// <summary>The process's counters, read when a no-op is posted and when it ran.</summary>
	public readonly record struct Reading(TimeSpan GcPause, int Gen0, int Gen1, int Gen2, TimeSpan Cpu);

	/// <summary>What was going on (kinds only): the page shown, the last input, the video's state, the UI thread's named work.</summary>
	public sealed record Facts(string Page, string LastInput, string Video, string UiWork);

	/// <summary>The clocks and the counters (<see cref="ProcessMeter"/>; a test's own).</summary>
	public interface IMeter
	{
		Clock Now();

		Reading Read();

		/// <summary>The managed heap and the working set, in bytes.</summary>
		(long Heap, long WorkingSet) Memory();
	}

	private readonly Func<Action, bool> _post;
	private readonly ILogger _log;
	private readonly IMeter _meter;
	private readonly Func<Facts> _facts;
	private readonly Func<bool> _detailed;
	private readonly Func<bool> _resting;
	private readonly Func<bool> _debugging;
	private readonly Action _probe;

	private long _power;

	// the watch's thread's own
	private bool _pending;
	private Clock _postedAt;
	private Reading _postedReading;
	private long _postedPower;
	private bool _rested;
	private bool _saidStill;
	private Facts? _during;

	// written by the UI thread (the probe), read by the watch's
	private long _answeredAwake = -1;
	private long _answeredWall;

	/// <param name="post">Queues an action on the window's UI thread; false when it can't (the window closing).</param>
	/// <param name="log">Where the lines go.</param>
	/// <param name="meter">The clocks and counters (<see cref="ProcessMeter"/> by default).</param>
	/// <param name="facts">What was going on, read on the watch's thread (never a UI object).</param>
	/// <param name="detailed">A detailed run (hitches said): read at each wait, so the Settings switch counts at once.</param>
	/// <param name="resting">The PC rests (standby, the display off): nothing is posted, and a wait it falls in isn't counted.</param>
	/// <param name="debugging">A debugger is attached (<see cref="System.Diagnostics.Debugger.IsAttached"/> by default): a break holds the
	/// UI thread, so a wait is a Debug line then, never a Warning (the review, 1.12.2).</param>
	public FreezeWatch(Func<Action, bool> post, ILogger log, IMeter? meter = null, Func<Facts>? facts = null, Func<bool>? detailed = null,
		Func<bool>? resting = null, Func<bool>? debugging = null)
	{
		_debugging = debugging ?? (() => System.Diagnostics.Debugger.IsAttached);
		_post = post;
		_log = log;
		_meter = meter ?? new ProcessMeter();
		_facts = facts ?? (() => new Facts("?", "?", "?", "?"));
		_detailed = detailed ?? (() => false);
		_resting = resting ?? (() => false);
		_probe = Answer;
	}

	/// <summary>Windows said the power changed (standby, a resume, the display off or on): a wait it falls in isn't counted.</summary>
	public void NotePower() => Interlocked.Increment(ref _power);

	// the UI thread: the no-op, which only says when it ran
	private void Answer()
	{
		var now = _meter.Now();
		Volatile.Write(ref _answeredWall, now.Wall);
		Volatile.Write(ref _answeredAwake, now.Awake);
	}

	/// <summary>One look (the watch's thread, every <see cref="EveryMs"/>): the waiting no-op's answer, or a new one posted.</summary>
	public void Tick()
	{
		var now = _meter.Now();
		var resting = _resting();
		if (_pending)
		{
			var answered = Volatile.Read(ref _answeredAwake);
			if (answered < 0)
			{
				_rested |= resting;
				var waited = now.Awake - _postedAt.Awake;
				if (waited >= HitchMs)
				{
					_during = ReadFacts(); // while it waits: the work holding the thread, the page and input it held
				}

				if (!_saidStill && waited >= StillMs && !Slept(now))
				{
					_saidStill = true;
					_log.Log(FreezeLevel(), "[freeze] the window hasn't answered for {Ms} ms, and still waits ({Facts})", waited, Describe(waited));
				}

				return;
			}

			_pending = false;
			End(new Clock(answered, Volatile.Read(ref _answeredWall)));
		}

		if (!resting)
		{
			Post(now);
		}
	}

	private void Post(Clock now)
	{
		_postedAt = now;
		_postedReading = _meter.Read();
		_postedPower = Interlocked.Read(ref _power);
		_rested = false;
		_saidStill = false;
		_during = null;
		Volatile.Write(ref _answeredAwake, -1);
		_pending = true;
		try
		{
			_pending = _post(_probe);
		}
		catch (Exception)
		{
			_pending = false;
		}
	}

	/// <summary>A freeze's level: a Warning, or Debug while a debugger is attached (a break holds the thread).</summary>
	private LogLevel FreezeLevel()
	{
		try
		{
			return _debugging() ? LogLevel.Debug : LogLevel.Warning;
		}
		catch (Exception)
		{
			return LogLevel.Warning;
		}
	}

	/// <summary>The PC slept or rested over the wait so far: its wall clock ran on past its awake clock, or the power changed.</summary>
	private bool Slept(Clock now) =>
		_rested || Interlocked.Read(ref _power) != _postedPower || (now.Wall - _postedAt.Wall) - (now.Awake - _postedAt.Awake) >= SleptMs;

	private void End(Clock answered)
	{
		var waited = answered.Awake - _postedAt.Awake;
		if (waited < HitchMs)
		{
			return;
		}

		if (Slept(answered))
		{
			if (_detailed())
			{
				_log.LogDebug("[freeze] a wait of {Ms} ms that a sleep or a power change fell in: not counted", waited);
			}

			return;
		}

		if (waited >= FreezeMs)
		{
			_log.Log(FreezeLevel(), "[freeze] the window didn't answer for {Ms} ms ({Facts})", waited, Describe(waited));
		}
		else if (_detailed())
		{
			_log.LogDebug("[freeze] a hitch: the window answered after {Ms} ms ({Facts})", waited, Describe(waited));
		}
	}

	/// <summary>The line's facts: the counters over the wait so far, the memory now, and what was going on.</summary>
	internal string Describe(long waited)
	{
		var now = _meter.Read();
		var (heap, workingSet) = _meter.Memory();
		var cpu = waited > 0 ? (now.Cpu - _postedReading.Cpu).TotalMilliseconds * 100 / waited : 0;
		var facts = _during ?? ReadFacts(); // a wait no look fell in: as they are now
		return string.Create(CultureInfo.InvariantCulture,
			$"GC pause {(now.GcPause - _postedReading.GcPause).TotalMilliseconds:0} ms, gen0 +{now.Gen0 - _postedReading.Gen0}, gen1 +{now.Gen1 - _postedReading.Gen1}, gen2 +{now.Gen2 - _postedReading.Gen2}; " +
			$"heap {heap / 1048576.0:0} MB, working set {workingSet / 1048576.0:0} MB; CPU {cpu:0}% of one core; " +
			$"page {facts.Page}; last input {facts.LastInput}; video {facts.Video}; UI work {facts.UiWork}");
	}

	private Facts ReadFacts()
	{
		try
		{
			return _facts();
		}
		catch (Exception ex)
		{
			return new Facts($"? ({ex.GetType().Name})", "?", "?", "?");
		}
	}

	/// <summary>The process's own clocks and counters.</summary>
	public sealed class ProcessMeter : IMeter
	{
		public Clock Now() => new(Awake(), Environment.TickCount64);

		public Reading Read() => new(GC.GetTotalPauseDuration(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), Environment.CpuUsage.TotalTime);

		public (long Heap, long WorkingSet) Memory() => (GC.GetTotalMemory(false), Environment.WorkingSet);

		/// <summary>The awake clock: Windows' unbiased interrupt time (it stops in sleep and hibernation), in ms.</summary>
		private static long Awake() => QueryUnbiasedInterruptTime(out var time) ? (long)(time / 10_000) : Environment.TickCount64;

		[DllImport("kernel32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);
	}
}
