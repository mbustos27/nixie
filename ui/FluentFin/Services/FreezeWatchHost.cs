using FluentFin.Core;
using FluentFin.Core.Mpv;
using FluentFin.Core.SmartCollections;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.System.Power;

namespace FluentFin.Services;

/// <summary>
/// devlogs (2026-12-06, the owner: "Its also kinda been freezing randomly lately"): <see cref="FreezeWatch"/> on the main window,
/// in every run (an installed one too). Its thread posts to the window's queue and reads only what other threads keep for it: the
/// page and the last input (<see cref="UiTrail"/>), the UI thread's named work (<see cref="UiDispatch.Work"/>) and the player's
/// state (the backend's last). It stops with the close. Windows' power notices come on threads of their own, so a freeze that a
/// standby or the display going off falls in is seen as one even while the UI thread is stuck.
/// </summary>
internal static class FreezeWatchHost
{
	private static FreezeWatch? s_watch;

	/// <summary>Starts the watch once (on the UI thread; later calls are ignored).</summary>
	public static void Start(Window window, ILogger log, IMpvBackend backend)
	{
		if (s_watch is not null)
		{
			return;
		}

		var queue = window.DispatcherQueue;
		var watch = s_watch = new FreezeWatch(action =>
			{
				try
				{
					return queue.TryEnqueue(DispatcherQueuePriority.Normal, () => action());
				}
				catch (System.Runtime.InteropServices.COMException)
				{
					return false; // the queue is shutting down
				}
			},
			log,
			facts: () => new FreezeWatch.Facts(UiTrail.Page, UiTrail.LastInput(), backend.LastState?.State ?? "none", UiDispatch.Work()),
			detailed: () => log.IsEnabled(LogLevel.Debug),
			resting: Resting);
		try
		{
			PowerManager.SystemSuspendStatusChanged += (_, _) => watch.NotePower();
			PowerManager.DisplayStatusChanged += (_, _) => watch.NotePower();
		}
		catch (Exception ex)
		{
			// a Windows that can't say: the clocks still tell a sleep
			log.LogInformation("[freeze] Windows' power notices aren't available: {Error}", ex.GetType().Name);
		}

		new Thread(() => Run(watch, log)) { IsBackground = true, Name = "Nixie freeze watch", Priority = ThreadPriority.AboveNormal }.Start();
		log.LogInformation("[freeze] watching the window (a wait of {Freeze} ms or more is said)", FreezeWatch.FreezeMs);
	}

	/// <summary>Standby or the display off (<see cref="BackgroundPauseWatch"/>'s reasons): nothing is posted, nothing counted.</summary>
	private static bool Resting()
	{
		var why = PauseGate.App.Why;
		return why.Contains(BackgroundPauseWatch.Standby, StringComparison.Ordinal) || why.Contains(BackgroundPauseWatch.DisplayOff, StringComparison.Ordinal);
	}

	private static void Run(FreezeWatch watch, ILogger log)
	{
		while (!App.IsClosing)
		{
			try
			{
				watch.Tick();
			}
			catch (Exception ex)
			{
				log.LogDebug(ex, "[freeze] a look failed");
			}

			Thread.Sleep(FreezeWatch.EveryMs);
		}
	}
}
