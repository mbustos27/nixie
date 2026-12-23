using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.23.2: standby and resume, heard. <see cref="SystemEvents"/> keeps the <see cref="SynchronizationContext"/> of the thread
/// that subscribes and calls the handler through its <c>Send</c>. The window's thread has WinUI's context, whose <c>Send</c> is
/// not supported: it throws, SystemEvents drops the exception, and a handler subscribed on the window's thread was never called
/// (Watch together's standby step and the player's frame release never ran on a real standby). A handler given to
/// <see cref="Listen"/> is subscribed with no context, so SystemEvents calls it directly, on the thread its own
/// window lives on. It is never the window's thread by contract: what touches the screen is posted there by the handler.
/// </summary>
internal static class PowerEvents
{
	/// <summary>Subscribes <paramref name="handler"/>; the delegate returned is the one to give <see cref="Stop"/>.</summary>
	public static PowerModeChangedEventHandler Listen(Action<PowerModes> handler)
	{
		PowerModeChangedEventHandler heard = (_, e) => handler(e.Mode);
		_ = s_ownThread.Value;
		WithNoContext(() => SystemEvents.PowerModeChanged += heard);
		return heard;
	}

	/// <summary>Ends what <see cref="Listen"/> began (SystemEvents matches the delegate alone, from any thread).</summary>
	public static void Stop(PowerModeChangedEventHandler? heard)
	{
		if (heard is not null)
		{
			WithNoContext(() => SystemEvents.PowerModeChanged -= heard);
		}
	}

	/// <summary>
	/// Once in the app's life, before the first subscription: SystemEvents makes its window on the thread of its first subscriber when
	/// that thread is a window's own (an STA), and would then call every handler there. A first subscriber from a pool thread gives it a
	/// thread of its own; it stays subscribed, so that window stays. Every later subscription is made where it is asked for, with no
	/// wait on another thread (a player page subscribes each time it opens).
	/// </summary>
	private static readonly Lazy<PowerModeChangedEventHandler> s_ownThread = new(() => Task.Run(() =>
	{
		PowerModeChangedEventHandler first = (_, _) => { };
		WithNoContext(() => SystemEvents.PowerModeChanged += first);
		return first;
	}).GetAwaiter().GetResult());

	/// <summary>SystemEvents keeps the context it finds at the subscription: none, so it calls the handler directly.</summary>
	private static void WithNoContext(Action change)
	{
		var kept = SynchronizationContext.Current;
		SynchronizationContext.SetSynchronizationContext(null);
		try
		{
			change();
		}
		finally
		{
			SynchronizationContext.SetSynchronizationContext(kept);
		}
	}

	/// <summary>
	/// Tests and a dev build's harness only: tells this process's own SystemEvents window that Windows is going to standby, or is
	/// back, the way Windows tells it (WM_POWERBROADCAST), so every subscriber is called by the route a real standby takes. Nothing
	/// is asked of Windows: the PC does not sleep. False when SystemEvents has no window yet (nobody subscribed).
	/// </summary>
	internal static bool TellThisProcess(PowerModes mode)
	{
		const uint PowerBroadcast = 0x0218;
		nint suspend = 4, resumed = 7; // PBT_APMSUSPEND, PBT_APMRESUMESUSPEND
		var mine = (uint)Environment.ProcessId;
		nint found = 0;
		var name = new char[64];
		EnumWindows((window, unused) =>
		{
			GetWindowThreadProcessId(window, out var owner);
			if (owner == mine)
			{
				var length = GetClassNameW(window, name, name.Length);
				if (new string(name, 0, Math.Max(0, length)).StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal))
				{
					found = window;
					return false;
				}
			}

			return true;
		}, 0);
		if (found == 0)
		{
			return false;
		}

		// (waited for: the subscribers have run when this returns, ten seconds at most)
		return SendMessageTimeoutW(found, PowerBroadcast, mode == PowerModes.Suspend ? suspend : resumed, 0, 0, 10_000, out _) != 0;
	}

	private delegate bool EnumWindowsProc(nint window, nint parameter);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumWindowsProc each, nint parameter);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassNameW(nint window, [Out] char[] name, int count);

	[DllImport("user32.dll")]
	private static extern nint SendMessageTimeoutW(nint window, uint message, nint wParam, nint lParam, uint flags, uint milliseconds, out nint result);
}
