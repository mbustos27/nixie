using System.Runtime.InteropServices;
using System.Text.Json;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M1 and W-m1): the main window keeps its size, place, maximised state and monitor across a
/// restart (the rules: <see cref="WindowPlacementPolicy"/>). Before, every start maximised it on the main monitor
/// (ActivationService), and WinUIEx's PersistenceId kept nothing in an unpackaged app.
/// <list type="bullet">
/// <item><see cref="Open"/>, before the window first shows: the saved place, or maximised on the main monitor the first time.</item>
/// <item><see cref="Follow"/>, once it shows: the window followed as it moves, resizes, maximises and restores (never while it is
/// minimised or full screen: the place before either is the one kept), and kept a second after it settles, so a crash or a
/// shutdown loses at most that second.</item>
/// <item><see cref="SaveNow"/>, at the close, before the window hides.</item>
/// <item>Back from full screen, the window is put back at the exact rectangle it had (W-m1: the presenter put a snapped window back
/// 7 px off: <see cref="WindowPlacementPolicy.AfterFullScreen"/>), whichever way full screen was left: the player's F, Esc, F11,
/// button or double click, mpv's own controls, the Windows player.</item>
/// </list>
/// Full screen and always on top start off, by design. UI thread only.
/// </summary>
public static class WindowPlacementKeeper
{
	/// <summary>How long after the window last moved or resized its place is kept (one write a drag).</summary>
	public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

	private static WindowEx? _window;
	private static nint _hwnd;
	private static ILocalSettingsService? _settings;
	private static ILogger? _log;

	// the window as last seen in a window (not minimised, not full screen): its normal rectangle, maximised or not, its monitor
	private static PixelRect? _normal;
	private static ScreenMonitor? _normalOn; // the monitor that rectangle was on, as it was then
	private static bool _maximized;
	private static string? _monitor;

	private static AppWindowPresenterKind _kind = AppWindowPresenterKind.Overlapped;
	private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _saveTimer;
	private static SavedWindowPlacement? _saved;

	/// <summary>
	/// Nixie 1.18: the window is the mini player (a small always-on-top Overlapped window): its place is not followed or kept, so a close
	/// in the mini player keeps the place from before it, and the next start does not open at 480 x 270.
	/// </summary>
	public static bool MiniActive { get; private set; }

	// the rectangle the window had when it became the mini player (null: it was maximised)
	private static PixelRect? _beforeMini;

	/// <summary>
	/// The window is about to become the mini player: its rectangle taken as it is now, then no longer followed. A snapped window's
	/// rectangle is not in its WINDOWPLACEMENT (that has the one from before the snap).
	/// </summary>
	public static void BeginMini()
	{
		_beforeMini = Track() && !_maximized ? _normal : null;
		MiniActive = true;
	}

	/// <summary>
	/// The mini player is left and the WINDOWPLACEMENT put back: a snapped window goes back where it was snapped (1.21; it came back at its
	/// size from before the snap), now and once more after the presenter's own settling. Then the window's place is followed again.
	/// </summary>
	public static void EndMini()
	{
		MiniActive = false;
		if (_beforeMini is { } before)
		{
			_beforeMini = null;
			PutBack(before, "the mini player");
			_window?.DispatcherQueue.TryEnqueue(() =>
			{
				if (!MiniActive)
				{
					PutBack(before, "the mini player");
				}
			});
		}

		QueueTrack();
	}

	/// <summary>Where the window opens, before it first shows: as it was closed, or (the first start) maximised on the main monitor.</summary>
	public static void Open(WindowEx window, ILocalSettingsService settings, ILogger log)
	{
		_window = window;
		_settings = settings;
		_log = log;
		_hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

		WindowOpening? opening = null;
		try
		{
			var saved = settings.ReadSettingRaw(WindowPlacementPolicy.SettingKey) is { } node ? node.Deserialize<SavedWindowPlacement>() : null;
			opening = WindowPlacementPolicy.Opening(saved, Monitors());
#if !NIXIE_RELEASE
			// the gate's simulated 2K monitor (dev builds, NIXIE_HARNESS_WORKAREA): its runs want its maximise at every start
			if (opening is not null && HarnessMonitor.IsActive)
			{
				log.LogInformation("[window] the simulated monitor is on (a dev build): maximised, not the saved place");
				opening = null;
			}
#endif
		}
		catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
		{
			log.LogWarning(ex, "[window] the saved place could not be read: maximised on the main monitor");
		}

		if (opening is null)
		{
			window.Maximize();
			log.LogInformation("[window] maximised on the main monitor (nothing kept yet)");
			return;
		}

		Place(opening.Normal);
		if (opening.Maximized)
		{
			window.Maximize();
		}

		// what is kept from now on: a window opened maximised keeps the normal rectangle it goes back to (it is never seen here)
		_normal = opening.Normal;
		_maximized = opening.Maximized;
		_monitor = opening.Monitor;
		log.LogInformation("[window] opened {Rect}{Maximized} on {Monitor}: {Why}", opening.Normal, opening.Maximized ? ", maximised" : "", opening.Monitor, opening.Why);
	}

	/// <summary>From now on (the window shows), its place is followed and kept.</summary>
	public static void Follow()
	{
		if (_window is not { } window)
		{
			return;
		}

		try
		{
			_kind = window.AppWindow.Presenter.Kind;
			window.AppWindow.Changed -= OnChanged;
			window.AppWindow.Changed += OnChanged;
		}
		catch (Exception ex) when (ex is COMException or InvalidOperationException)
		{
			_log?.LogWarning(ex, "[window] its place can't be followed: it opens maximised next time");
			return;
		}

		if (Track())
		{
			QueueSave();
		}
	}

	/// <summary>The window's place kept now (the close, before the window hides). Never throws.</summary>
	public static void SaveNow()
	{
		try
		{
			_saveTimer?.Stop();
			Track();
			Save();
		}
		catch (Exception ex)
		{
			_log?.LogWarning(ex, "[window] its place could not be kept at the close");
		}
	}

	private static void OnChanged(AppWindow sender, AppWindowChangedEventArgs args)
	{
		if (App.IsClosing)
		{
			return;
		}

		var kind = KindNow();
		if (args.DidPresenterChange || kind != _kind)
		{
			_log?.LogDebug("[window] the presenter: {Kind} (was {Was}), {Rect}{Zoomed}", kind, _kind, Rect() is { } r ? r.ToString() : "no rect", IsZoomed(_hwnd) ? ", maximised" : "");
			var back = kind == AppWindowPresenterKind.Overlapped && _kind == AppWindowPresenterKind.FullScreen;
			_kind = kind;
			if (back && !_maximized && _normal is { } before)
			{
				// W-m1: the rectangle it had, now, and once more after the presenter's own settling
				PutBack(before, "full screen");
				_window?.DispatcherQueue.TryEnqueue(() => PutBack(before, "full screen"));
			}
		}

		if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
		{
			QueueTrack();
		}
	}

	private static bool _trackQueued;

	/// <summary>
	/// The window taken once this change is over, not inside it: the full-screen presenter sizes the window to the monitor before it
	/// says it is full screen (the gate's first run kept 0,0 1920 x 1080 as the normal window, and a window closed in full screen
	/// opened at the monitor's size). One pass for a run of changes (a drag).
	/// </summary>
	private static void QueueTrack()
	{
		if (_trackQueued || _window is null)
		{
			return;
		}

		_trackQueued = _window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
		{
			_trackQueued = false;
			if (!App.IsClosing && Track())
			{
				QueueSave();
			}
		});
	}

	/// <summary>The window as it is now, when it is in a window (not minimised, not full screen, framed): true when it was taken.</summary>
	private static bool Track()
	{
		if (MiniActive || _hwnd == 0 || KindNow() != AppWindowPresenterKind.Overlapped || IsIconic(_hwnd) || !IsWindowVisible(_hwnd)
			|| (GetWindowLongPtr(_hwnd, GWL_STYLE) & WS_THICKFRAME) == 0)
		{
			return false;
		}

		var maximized = IsZoomed(_hwnd);
		if (!maximized)
		{
			if (Rect() is not { IsEmpty: false } rect)
			{
				return false;
			}

			_normal = rect;
			_normalOn = Describe(MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST));
		}

		_maximized = maximized;
		_monitor = Describe(MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST))?.Device ?? _monitor;
		return true;
	}

	private static void PutBack(PixelRect before, string from)
	{
		if (_hwnd == 0 || App.IsClosing || Rect() is not { } now)
		{
			return;
		}

		var normal = KindNow() == AppWindowPresenterKind.Overlapped && !IsZoomed(_hwnd) && !IsIconic(_hwnd);
		var there = WindowPlacementPolicy.OnMonitorsNow(before, _normalOn, Monitors()); // made to fit when its monitor's size changed meanwhile
		if (WindowPlacementPolicy.AfterFullScreen(there ?? before, wasMaximized: false, now, normal, beforeOnAMonitor: there is not null) is { } to)
		{
			SetWindowPos(_hwnd, 0, to.X, to.Y, to.Width, to.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
			_log?.LogInformation("[window] back from {From} at {Rect} (the presenter put it at {Now})", from, to, now);
		}
	}

	private static void QueueSave()
	{
		if (_window is null)
		{
			return;
		}

		if (_saveTimer is null)
		{
			_saveTimer = _window.DispatcherQueue.CreateTimer();
			_saveTimer.Interval = SaveDelay;
			_saveTimer.IsRepeating = false;
			_saveTimer.Tick += (_, _) =>
			{
				if (!App.IsClosing)
				{
					Save();
				}
			};
		}

		_saveTimer.Stop();
		_saveTimer.Start();
	}

	private static void Save()
	{
		if (_settings is not { } settings || _hwnd == 0 || (_normal is null && _monitor is null))
		{
			return; // never seen in a window: nothing to keep
		}

		try
		{
			var monitors = Monitors();
			if (monitors.Count == 0)
			{
				return;
			}

			var monitor = monitors.FirstOrDefault(m => m.Device == _monitor)
				?? (_normal is { } n ? monitors.OrderByDescending(m => m.Bounds.Overlap(n)).First() : null)
				?? monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
			var saved = WindowPlacementPolicy.Capture(_normal, _maximized, monitor, monitors);
			if (saved == _saved)
			{
				return;
			}

			settings.SaveSetting(WindowPlacementPolicy.SettingKey, saved);
			_saved = saved;
			_log?.LogDebug("[window] kept: {Rect}{Maximized} on {Monitor}", saved.Normal, saved.Maximized ? ", maximised" : "", saved.Monitor);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
		{
			_log?.LogWarning(ex, "[window] its place could not be kept");
		}
	}

	// a move onto a monitor with another scale resizes the window once more (WM_DPICHANGED keeps its size in view pixels): set again
	private static void Place(PixelRect rect)
	{
		for (var i = 0; i < 2; i++)
		{
			SetWindowPos(_hwnd, 0, rect.X, rect.Y, rect.Width, rect.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
			if (Rect() == rect)
			{
				break;
			}
		}
	}

	private static AppWindowPresenterKind KindNow()
	{
		try
		{
			return _window?.AppWindow?.Presenter?.Kind ?? AppWindowPresenterKind.Overlapped;
		}
		catch (Exception ex) when (ex is COMException or InvalidOperationException or NullReferenceException)
		{
			return AppWindowPresenterKind.Default;
		}
	}

	private static PixelRect? Rect() => _hwnd != 0 && GetWindowRect(_hwnd, out var r) ? ToRect(r) : null;

	private static PixelRect ToRect(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

	/// <summary>Nixie 1.21: the monitor (its device name) a window is mostly on now; the mini player keeps a size and a place for each.</summary>
	public static string MonitorKeyOf(nint hwnd) => hwnd == 0 ? "" : Describe(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST))?.Device ?? "";

	/// <summary>The PC's monitors now.</summary>
	public static List<ScreenMonitor> Monitors()
	{
		var list = new List<ScreenMonitor>();
		MonitorEnumProc each = (nint monitor, nint dc, ref RECT rect, nint data) =>
		{
			if (Describe(monitor) is { } m)
			{
				list.Add(m);
			}

			return true;
		};
		EnumDisplayMonitors(0, 0, each, 0);
		GC.KeepAlive(each);
		return list;
	}

	private static ScreenMonitor? Describe(nint monitor)
	{
		if (monitor == 0)
		{
			return null;
		}

		var info = new MONITORINFOEXW { cbSize = Marshal.SizeOf<MONITORINFOEXW>() };
		if (!GetMonitorInfoW(monitor, ref info))
		{
			return null;
		}

		var dpi = GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x > 0 ? (int)x : 96;
		return new ScreenMonitor(info.szDevice ?? "", ToRect(info.rcMonitor), ToRect(info.rcWork), dpi, (info.dwFlags & MONITORINFOF_PRIMARY) != 0);
	}

	private const int GWL_STYLE = -16;
	private const long WS_THICKFRAME = 0x00040000;
	private const uint MONITOR_DEFAULTTONEAREST = 2;
	private const uint MONITORINFOF_PRIMARY = 1;
	private const uint SWP_NOZORDER = 0x0004;
	private const uint SWP_NOACTIVATE = 0x0010;
	private const uint SWP_NOOWNERZORDER = 0x0200;

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left, Top, Right, Bottom;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct MONITORINFOEXW
	{
		public int cbSize;
		public RECT rcMonitor;
		public RECT rcWork;
		public uint dwFlags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string szDevice;
	}

	private delegate bool MonitorEnumProc(nint monitor, nint dc, ref RECT rect, nint data);

	[DllImport("user32.dll")]
	private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnumProc proc, nint data);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFOEXW info);

	[DllImport("shcore.dll")]
	private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, uint flags);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECT rect);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")]
	private static extern bool IsZoomed(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool IsIconic(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtr(nint hwnd, int index);
}
