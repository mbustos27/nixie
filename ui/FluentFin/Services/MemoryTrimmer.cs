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

	// NIXIE_TRIM_IDLE_SECONDS: the harness's private desktop has no input of its own, but Windows' last-input time is the PC's
	private static readonly int IdleNeeded = int.TryParse(Environment.GetEnvironmentVariable("NIXIE_TRIM_IDLE_SECONDS"), out var set) && set >= 0 ? set : IdleSeconds;

	private static DispatcherQueueTimer? s_tick;
	private static DispatcherQueueTimer? s_background;
	private static bool s_started;
	private static DateTime s_last = DateTime.MinValue;
	private static DateTime s_firstAllowed;

	public static void Start(DispatcherQueue queue, PlayerChrome chrome, ILogger? log)
	{
		if (s_started || Environment.GetEnvironmentVariable("NIXIE_NO_TRIM") == "1") // the switch is for before-and-after measurements
		{
			return;
		}

		s_started = true;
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
						TrimIf(chrome, log, "background", workingSet: gate.Paused);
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
			if (!App.IsClosing && now >= s_firstAllowed && now - s_last >= TimeSpan.FromMinutes(EveryMinutes) && IdleFor() >= TimeSpan.FromSeconds(IdleNeeded))
			{
				TrimIf(chrome, log, "idle", workingSet: false);
			}
		};
		tick.Start();
	}

	private static void TrimIf(PlayerChrome chrome, ILogger? log, string why, bool workingSet)
	{
		if (chrome.IsPlayerOpen)
		{
			return; // a play's frames never wait on it
		}

		var now = DateTime.UtcNow;
		if (now - s_last < TimeSpan.FromSeconds(SpacingSeconds))
		{
			return;
		}

		s_last = now;
		var result = MemoryTrim.Run(workingSet);
		log?.LogInformation("[memory] trimmed ({Why}): {Result}", why, result);
	}

	/// <summary>How long since the last key or mouse input anywhere on this PC; zero when Windows can't say.</summary>
	private static TimeSpan IdleFor()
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
