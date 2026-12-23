using System.Runtime.InteropServices;
using FluentFin.Core;
using FluentFin.Core.SmartCollections;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.16 (optimization, stage 0): when nobody is using the app, give its memory back (<see cref="MemoryTrim"/>).
/// <list type="bullet">
/// <item>The window is minimised, the display off or the PC going to standby (<see cref="PauseGate.App"/>, design rule 5): after
/// <see cref="BackgroundDelayMs"/> a collection with the large object heap compacted, and the working set emptied.</item>
/// <item>Open and idle: no key or mouse for <see cref="IdleSeconds"/> s, the first time <see cref="SettledSeconds"/> s after the
/// start (the library index has landed by then) and then every <see cref="EveryMinutes"/> minutes: a collection only, so the
/// pages the next click needs stay in RAM.</item>
/// <item>Never while a player page is open (a pause in a play's frames), and never twice within <see cref="SpacingSeconds"/> s.</item>
/// </list>
/// <para>Nixie 1.17 (memory limiter): and the soft budget (<see cref="MemoryBudget"/>, Settings' "Memory limit"). Each tick also reads
/// the private working set; over the budget (or Windows' own low-memory signal) it trims whatever the idle rules above say, except
/// while a player page is open. A trim that leaves the process still over the budget, or Windows still low on memory, doubles the wait for the next one (up to
/// <see cref="BudgetMaxSeconds"/>), so what cannot be collected (libmpv, the shell) is not collected every half minute.</para>
/// Costs nothing between runs: one timer tick every <see cref="TickSeconds"/> s that reads a few numbers.
/// </summary>
internal static class MemoryTrimmer
{
	public const int BackgroundDelayMs = 4000;
	public const int IdleSeconds = 60;
	public const int SettledSeconds = 45;
	public const int EveryMinutes = 10;
	public const int SpacingSeconds = 30;
	public const int TickSeconds = 15;
	public const int BudgetMaxSeconds = 600;

	// NIXIE_TRIM_IDLE_SECONDS: the harness's private desktop has no input of its own, but Windows' last-input time is the PC's
	private static readonly int IdleNeeded = int.TryParse(Environment.GetEnvironmentVariable("NIXIE_TRIM_IDLE_SECONDS"), out var set) && set >= 0 ? set : IdleSeconds;

	private static DispatcherQueueTimer? s_tick;
	private static DispatcherQueueTimer? s_background;
	private static bool s_started;
	private static DateTime s_last = DateTime.MinValue;
	private static DateTime s_firstAllowed;
	private static Func<int?> s_budgetMb = () => null;
	private static readonly BudgetPace s_pace = new(SpacingSeconds, BudgetMaxSeconds);

	public static void Start(DispatcherQueue queue, PlayerChrome chrome, ILogger? log, Func<int?>? budgetMb = null)
	{
		if (s_started || Environment.GetEnvironmentVariable("NIXIE_NO_TRIM") == "1") // the switch is for before-and-after measurements
		{
			return;
		}

		s_started = true;
		s_budgetMb = budgetMb ?? s_budgetMb;
		log?.LogInformation("[memory] watching: trims when minimised or idle {Idle} s", IdleNeeded);
		s_firstAllowed = DateTime.UtcNow.AddSeconds(SettledSeconds);
		var gate = PauseGate.App;
		gate.Changed += paused =>
		{
			if (paused)
			{
				var timer = s_background = queue.CreateTimer();
				timer.Interval = TimeSpan.FromMilliseconds(BackgroundDelayMs);
				timer.IsRepeating = false;
				timer.Tick += (_, _) =>
				{
					if (!App.IsClosing) // nothing runs once the window is closing
					{
						TrimIf(chrome, log, "background", TrimReason.Background); // 124: only if the window is still away
					}
				};
				timer.Start();
			}
		};

		var tick = s_tick = queue.CreateTimer(); // kept in a field: a timer nobody holds can be collected before it ticks
		tick.Interval = TimeSpan.FromSeconds(TickSeconds);
		tick.Tick += (_, _) =>
		{
			var now = DateTime.UtcNow;
			if (!App.IsClosing)
			{
				TrimForBudget(queue, chrome, log, now);
			}

			// 124: "idle" is TrimRules': no key or mouse on this PC for the idle time, and no input in Nixie (a gamepad) either
			if (!App.IsClosing && now >= s_firstAllowed && now - s_last >= TimeSpan.FromMinutes(EveryMinutes))
			{
				TrimIf(chrome, log, "idle", TrimReason.Idle);
			}
		};
		tick.Start();
	}

	// 124: a tidy-up runs on the thread pool, one at a time (before: inside this timer's tick, on the window's thread), and which
	// kind may run is TrimRules': the full one only while nobody is using the app
	private static TrimRunner? s_runner;
	private static bool s_owedFull; // a light tidy-up for the memory limit ran while the app was in use: the full one once it is not

	/// <summary>Since the last key, click, wheel or gamepad button in Nixie, or page opened; null when there was none yet.</summary>
	private static TimeSpan? AppInputAge()
	{
		var last = Math.Max(ArrivalFocus.UserActedAt, ArrivalFocus.ArrivedAt);
		return last <= 0 ? null : TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - last));
	}

	private static TrimKind? KindFor(TrimReason reason, PlayerChrome chrome, bool emptyToo = false) =>
		TrimRules.Choose(reason, chrome.IsPlayerOpen, PauseGate.App.Paused, AppInputAge(), IdleFor(), TimeSpan.FromSeconds(IdleNeeded), emptyToo);

	private static TrimRunner Runner(ILogger? log) => s_runner ??= new TrimRunner(MemoryTrim.Run, (why, kind, result) =>
	{
		if (why != "budget") // the budget's own line has its numbers (below)
		{
			log?.LogInformation("[memory] trimmed ({Why}): {Result}; off the window's thread", why, result);
		}
	});

	/// <summary>Nixie 1.17 (memory limiter): the budget's own trim (<see cref="MemoryBudget.Decide"/>), on the tick.</summary>
	private static void TrimForBudget(DispatcherQueue queue, PlayerChrome chrome, ILogger? log, DateTime now)
	{
		var budget = s_budgetMb();
		var low = ProcessMemory.SystemLow();
		s_pace.Saw(now, low);
		var due = s_pace.Due(now, budget); // 1.21: a changed limit is due at once
		// 124: a light one ran while the app was in use, and now nobody is there: the full one, without the light one's longer wait
		var owed = s_owedFull && budget is not null && now - s_last >= TimeSpan.FromSeconds(SpacingSeconds) && KindFor(TrimReason.Budget, chrome) is TrimKind.Full or TrimKind.FullAndEmpty;
		if ((!due && !owed) || s_runner?.Busy == true)
		{
			return;
		}

		var used = ProcessMemory.PrivateWorkingSetBytes();
		var action = MemoryBudget.Decide(used, budget, chrome.IsPlayerOpen, low);
		if (action == TrimAction.None)
		{
			s_pace.Fine();
			s_owedFull = false;
			return;
		}

		if (KindFor(TrimReason.Budget, chrome, emptyToo: action == TrimAction.CollectAndEmpty) is not { } kind)
		{
			return;
		}

		s_last = now;
		if (kind == TrimKind.Light)
		{
			// in use: a background collection, asked for and not waited on. What it frees is not known here, so the next one waits
			// twice as long (up to BudgetMaxSeconds): never one every half minute under the person's hands
			s_owedFull = true;
			s_pace.Trimmed(now, unsettled: true, low);
			_ = Runner(log).Start("budget", kind);
			log?.LogInformation("[memory] trimmed lightly (budget {Budget} MB, system low {Low}, the app in use): private {Before} MB, a background collection asked for; the full tidy-up waits until nobody is using the app; next in {Next} s",
				budget, low, used >> 20, s_pace.Spacing);
			return;
		}

		s_owedFull = false;
		s_pace.Trimmed(now, unsettled: false, low); // until it is done; then what it really left (below)
		var runner = Runner(log);
		if (!runner.Start("budget", kind))
		{
			return;
		}

		var started = System.Diagnostics.Stopwatch.StartNew();
		_ = runner.Current.ContinueWith(_ => queue.TryEnqueue(() =>
		{
			var after = ProcessMemory.PrivateWorkingSetBytes();
			s_pace.Trimmed(DateTime.UtcNow, MemoryBudget.Unsettled(after, budget, ProcessMemory.SystemLow()), low); // 1.21: Windows still short counts too
			log?.LogInformation("[memory] trimmed (budget {Budget} MB, system low {Low}): private {Before} -> {After} MB in {Ms} ms, off the window's thread; next in {Next} s",
				budget, low, used >> 20, after >> 20, started.ElapsedMilliseconds, s_pace.Spacing);
		}), TaskScheduler.Default);
	}

	private static void TrimIf(PlayerChrome chrome, ILogger? log, string why, TrimReason reason)
	{
		if (KindFor(reason, chrome) is not { } kind)
		{
			return; // a play's frames never wait on it, nor does someone using the app
		}

		var now = DateTime.UtcNow;
		if (now - s_last < TimeSpan.FromSeconds(SpacingSeconds))
		{
			return;
		}

		if (Runner(log).Start(why, kind))
		{
			s_last = now;
		}
	}

	/// <summary>How long since the last key or mouse input anywhere on this PC; zero when Windows can't say.</summary>
	internal static TimeSpan IdleFor()
	{
		var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
		return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct LastInputInfo
	{
		public uint Size;
		public uint Time;
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetLastInputInfo(ref LastInputInfo info);
}
