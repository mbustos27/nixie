using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace FluentFin.Core;

/// <summary>Settings' "Memory limit" choices; the key kept is <see cref="Key"/>.</summary>
public sealed record MemoryLimitChoice(string Key, string Name, string Description)
{
	public override string ToString() => Name;
}

/// <summary>What a tick of the memory watcher does.</summary>
public enum TrimAction
{
	None,

	/// <summary>One compacting collection (the heap's committed memory goes back).</summary>
	Collect,

	/// <summary>The collection, then the working set emptied (the pages not touched again stay out of RAM).</summary>
	CollectAndEmpty,
}

/// <summary>
/// Nixie 1.17 (memory limiter): a soft budget for what Nixie.exe holds (its private working set, Task Manager's "Memory").
/// Soft on purpose: nothing is ever killed and nothing is refused. Over the budget Nixie collects and trims (<see cref="Decide"/>),
/// and its player's demuxer cache is scaled to the budget (<c>set_memory_budget</c>, docs/BRIDGE.md §4). The choices are Auto
/// (an eighth of this PC's memory, from 512 MB to 2 GB), three fixed ones and Off. Pure arithmetic here; the readers
/// (<see cref="ProcessMemory"/>) and the timer (the app's <c>MemoryTrimmer</c>) are separate so each is testable.
/// </summary>
public static class MemoryBudget
{
	public const string Auto = "auto";
	public const string Low = "low";
	public const string Balanced = "balanced";
	public const string Generous = "generous";
	public const string Off = "off";

	public const int LowMb = 512;
	public const int BalancedMb = 1024;
	public const int GenerousMb = 2048;

	public static IReadOnlyList<MemoryLimitChoice> Choices { get; } =
	[
		new(Auto, "Auto", "An eighth of this PC's memory, from 512 MB to 2 GB."),
		new(Low, "Low (512 MB)", "For a small PC. The player keeps less of the video buffered, so a high-bitrate video on a slow connection may pause more."),
		new(Balanced, "Balanced (1 GB)", "Keeps Nixie's memory under 1 GB by tidying up when it grows past that."),
		new(Generous, "Generous (2 GB)", "Tidies up only when Nixie is well past what it normally needs."),
		new(Off, "No limit", "Nixie never tidies up because of its size (it still does when idle or minimized)."),
	];

	// Nixie 1.17: the player's forward cache ceiling (the back cache follows at a tenth, floor 15 MB; backend memory_budget.py)
	public const string CacheStandard = "standard";
	public const string CacheSmall = "small";
	public const int DefaultCacheMb = 150;
	public const int SmallCacheMb = 75;

	public static IReadOnlyList<MemoryLimitChoice> CacheChoices { get; } =
	[
		new(CacheStandard, "Standard (150 MB)", "Buffers up to 150 MB of the video ahead (about 20 seconds of a 4K video) and keeps about 10 seconds behind for rewinding."),
		new(CacheSmall, "Small (75 MB)", "Buffers up to 75 MB ahead (about 10 seconds of a 4K video). Uses less memory, but a high-bitrate video on a slow connection may pause more often."),
	];

	/// <summary>The forward cache ceiling in MB for a saved key (an unknown key reads as Standard).</summary>
	public static int CacheMb(string? key) => key == CacheSmall ? SmallCacheMb : DefaultCacheMb;

	public const string Header = "Memory limit";

	public const string Description = "How much memory Nixie aims to stay under. It is a goal, not a wall: Nixie never closes anything, and a video in play is never paused to tidy up.";

	/// <summary>The budget in MB for a saved choice on a PC with this much memory, or null for no limit. An unknown key reads as Auto.</summary>
	public static int? BudgetMb(string? key, long physicalBytes) => key switch
	{
		Off => null,
		Low => LowMb,
		Balanced => BalancedMb,
		Generous => GenerousMb,
		_ => AutoMb(physicalBytes),
	};

	/// <summary>The budget for the saved choice on this PC, with the harness's <c>NIXIE_MEMORY_BUDGET_MB</c> in front of it (a dev build only, never a release package).</summary>
	public static int? Current(string? key) =>
		Resolve(key, ProcessMemory.PhysicalBytes(), Environment.GetEnvironmentVariable("NIXIE_MEMORY_BUDGET_MB"), AppVersion.IsReleasePackage);

	/// <summary>
	/// <see cref="BudgetMb"/>, or <paramref name="overrideMb"/> when it is a number from 128 to 65,536 and this is not a release package:
	/// for before-and-after measurements, where the three fixed choices are all above what a test video fills.
	/// </summary>
	public static int? Resolve(string? key, long physicalBytes, string? overrideMb, bool isRelease) =>
		!isRelease && int.TryParse(overrideMb, out var mb) && mb is >= 128 and <= 65536 ? mb : BudgetMb(key, physicalBytes);

	/// <summary>An eighth of the PC's memory, rounded down to 128 MB, 512 MB to 2 GB (an unreadable size reads as 512 MB).</summary>
	public static int AutoMb(long physicalBytes)
	{
		var eighth = physicalBytes / (8L << 20);
		return (int)Math.Clamp(eighth / 128 * 128, LowMb, GenerousMb);
	}

	/// <summary>
	/// What to do now. A player page open means nothing (a pause in its frames costs more than the memory); with a budget, the system running
	/// low on memory trims whatever the budget says, working set too (No limit never trims for size); over the budget only collects. Emptying the working set of
	/// a process somebody is using costs a page fault on everything touched next (measured: 468 ms to empty 715 MB, and the
	/// next screens re-fault), so it is left to the minimized or display-off trim and to a PC that is short of memory.
	/// </summary>
	public static TrimAction Decide(long usedBytes, int? budgetMb, bool playerOpen, bool systemLow)
	{
		if (playerOpen)
		{
			return TrimAction.None;
		}

		if (budgetMb is not { } mb)
		{
			return TrimAction.None; // No limit means none: not even the system-low trim (it would repeat every 30 s while Windows says low)
		}

		if (systemLow)
		{
			return TrimAction.CollectAndEmpty;
		}

		return usedBytes > ((long)mb << 20) ? TrimAction.Collect : TrimAction.None;
	}

	/// <summary>
	/// How long to wait before the next trim for the budget. A trim that brought the process under the budget starts over at
	/// <paramref name="baseSeconds"/>; one that did not (libmpv's DLLs and the shell are not collectable) doubles the wait, up to
	/// <paramref name="maxSeconds"/>, so a process that cannot get under its budget does not collect every half minute.
	/// </summary>
	public static int NextSpacing(int previousSeconds, bool stillOver, int baseSeconds, int maxSeconds) =>
		stillOver ? Math.Min(maxSeconds, Math.Max(baseSeconds, previousSeconds * 2)) : baseSeconds;

	/// <summary>
	/// 1.21: whether a trim just made settled anything: over the budget still, or Windows still short of memory (another program holds it:
	/// emptying Nixie again every 30 seconds gives nothing back and slows the next screen). Either way the next one waits longer (<see cref="NextSpacing"/>).
	/// </summary>
	public static bool Unsettled(long usedAfterBytes, int? budgetMb, bool systemLowAfter) =>
		systemLowAfter || (budgetMb is { } mb && usedAfterBytes > ((long)mb << 20));

	/// <summary><c>set_memory_budget</c>'s args: <c>{"mb": n|null, "cacheMb": n}</c> (null for no limit).</summary>
	public static JsonObject Command(int? mb, int cacheMb = DefaultCacheMb) =>
		new() { ["mb"] = mb is { } n ? JsonValue.Create(n) : null, ["cacheMb"] = cacheMb };
}

/// <summary>
/// 1.21: when the budget is looked at next: <paramref name="baseSeconds"/> after a trim, longer after each trim that settled nothing, and at
/// once when the limit was changed (a lower one waited out the old limit's pause, up to 10 minutes).
/// </summary>
public sealed class BudgetPace(int baseSeconds, int maxSeconds)
{
	private DateTime _last = DateTime.MinValue;
	private int? _budget;

	/// <summary>How long Windows must have had room before a pause that grew while it was short starts from the shortest again.</summary>
	public static readonly TimeSpan Calm = TimeSpan.FromMinutes(5);

	private DateTime _lowAt = DateTime.MinValue;
	private bool _short; // trimmed because Windows was short, and it hasn't had room for Calm since

	/// <summary>What Windows says at each look, due or not: emptying Nixie often gives it room for a moment only.</summary>
	public void Saw(DateTime now, bool systemLow)
	{
		if (systemLow)
		{
			_lowAt = now;
		}
		else if (_short && now - _lowAt >= Calm)
		{
			_short = false;
			Spacing = baseSeconds;
		}
	}

	public int Spacing { get; private set; } = baseSeconds;

	public bool Due(DateTime now, int? budgetMb)
	{
		if (budgetMb != _budget)
		{
			_budget = budgetMb;
			_last = DateTime.MinValue;
			Spacing = baseSeconds;
			_short = false;
		}

		return budgetMb is not null && now - _last >= TimeSpan.FromSeconds(Spacing);
	}

	/// <summary>Nothing to trim: the next trim's pause starts from the shortest again.</summary>
	public void Fine() => Spacing = _short ? Spacing : baseSeconds;

	/// <param name="low">Windows was short of memory: the trim was for that. Short again before <see cref="Calm"/>, the last one settled nothing.</param>
	public void Trimmed(DateTime now, bool unsettled, bool low = false)
	{
		_last = now;
		if (unsettled || low || !_short)
		{
			Spacing = MemoryBudget.NextSpacing(Spacing, unsettled || (low && _short), baseSeconds, maxSeconds);
		}

		_short |= low;
	}
}

/// <summary>Windows' numbers on this process and this PC (Windows 10 1809 or later for the private working set).</summary>
public static class ProcessMemory
{
	/// <summary>The private working set of this process in bytes (Task Manager's "Memory"); the committed private bytes when Windows can't say; 0 when neither.</summary>
	public static long PrivateWorkingSetBytes()
	{
		var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
		return GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size)
			? (long)(counters.PrivateWorkingSetSize != 0 ? counters.PrivateWorkingSetSize : counters.PrivateUsage)
			: 0;
	}

	/// <summary>The PC's physical memory in bytes (0 when unknown).</summary>
	public static long PhysicalBytes() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

	private static nint s_lowMemory;

	/// <summary>Whether Windows says the PC is low on physical memory (its own low-memory notification, which fires at about 10% free for the pool).</summary>
	public static bool SystemLow()
	{
		try
		{
			if (s_lowMemory == 0)
			{
				s_lowMemory = CreateMemoryResourceNotification(0); // LowMemoryResourceNotification
			}

			return s_lowMemory != 0 && QueryMemoryResourceNotification(s_lowMemory, out var low) && low;
		}
		catch (Exception)
		{
			return false;
		}
	}

	// PROCESS_MEMORY_COUNTERS_EX2
	[StructLayout(LayoutKind.Sequential)]
	private struct Counters
	{
		public uint Size;
		public uint PageFaultCount;
		public nuint PeakWorkingSetSize;
		public nuint WorkingSetSize;
		public nuint QuotaPeakPagedPoolUsage;
		public nuint QuotaPagedPoolUsage;
		public nuint QuotaPeakNonPagedPoolUsage;
		public nuint QuotaNonPagedPoolUsage;
		public nuint PagefileUsage;
		public nuint PeakPagefileUsage;
		public nuint PrivateUsage;
		public nuint PrivateWorkingSetSize;
		public ulong SharedCommitUsage;
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetProcessMemoryInfo(nint process, ref Counters counters, uint size);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint CreateMemoryResourceNotification(int type);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryMemoryResourceNotification(nint handle, [MarshalAs(UnmanagedType.Bool)] out bool state);
}
