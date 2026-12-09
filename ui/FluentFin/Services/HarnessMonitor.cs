using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.12.2 (the gate's simulated 2K monitor; the owner: "just simulate 2k"), dev builds only: the off-screen harness's big
/// monitor. The gate's row checks want the window maximised as on a 2560 x 1440 monitor (a 2560 x 1392 work area: the client area
/// 2560 x 1392), and with that monitor off the PC's only display is a 1920 x 1080 one. Windows keeps a maximised window inside its
/// monitor whatever <c>WM_GETMINMAXINFO</c> or <c>WM_WINDOWPOSCHANGING</c> answer (tried 2026-12-05: a maximise asked for 2576 x 1408,
/// or a 3216 x 1816 one on the 2560 monitor, came out the monitor's size), but a normal window may be bigger than its display.
/// So with <see cref="Variable"/>=<c>WxH</c> (a work area), a dev build:
/// <list type="bullet">
/// <item>answers <c>WM_GETMINMAXINFO</c> with a largest tracking size that fits that window (Windows' default is the displays');</item>
/// <item>when a maximise ends with a client area other than the work area (a smaller or bigger monitor), makes the window a normal one
/// whose client area is exactly the work area, at the monitor's work area's corner, as the maximised window on the simulated monitor
/// would be. On a monitor whose maximise already gives it (the 2560 monitor), the window stays maximised.</item>
/// </list>
/// Every maximise goes through it: the app's own at start, the harness's ShowWindow from any of its scripts, a title bar's double
/// click. The display's settings are never touched; the part past the display is drawn all the same (the harness's shots are
/// PrintWindow's). tools\ui-harness\run-offscreen.ps1 sets the variable (-Monitor 2560x1392; 1.12.3: asked by the gate entries that
/// need it, the real monitor otherwise). A release package carries none
/// of it: this file is left out of its build (FluentFin.csproj, FluentFinMpvRelease), and tools\release\verify-package.ps1 checks
/// app\Nixie.dll for <see cref="Variable"/>.
/// </summary>
public static class HarnessMonitor
{
	public const string Variable = "NIXIE_HARNESS_WORKAREA";

	private const uint WM_GETMINMAXINFO = 0x0024;
	private const uint WM_WINDOWPOSCHANGED = 0x0047;
	private const uint SWP_NOZORDER = 0x0004;
	private const uint SWP_NOACTIVATE = 0x0010;
	private const int SW_SHOWNOACTIVATE = 4;
	private const int GWL_STYLE = -16;
	private const long WS_THICKFRAME = 0x00040000;
	private const uint MONITOR_DEFAULTTONEAREST = 2;

	/// <summary>A width and height, in physical pixels.</summary>
	public readonly record struct Size(int Width, int Height);

	/// <summary>A window's or client area's place on the screen.</summary>
	public readonly record struct Box(int Left, int Top, int Right, int Bottom)
	{
		public int Width => Right - Left;

		public int Height => Bottom - Top;
	}

	/// <summary>
	/// The work area asked for: <c>WxH</c> (each 320 to 16384), never in a release package; null otherwise (unset, empty or
	/// malformed: the real monitor stays in charge).
	/// </summary>
	public static Size? Parse(string? value, bool releasePackage)
	{
		if (releasePackage || string.IsNullOrWhiteSpace(value))
		{
			return null;
		}

		var parts = value.Trim().Split('x', 'X');
		if (parts.Length != 2
			|| !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var w)
			|| !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var h)
			|| w is < 320 or > 16384 || h is < 320 or > 16384)
		{
			return null;
		}

		return new Size(w, h);
	}

	/// <summary>
	/// The largest tracking size Windows allows the window, made to fit the work area with room for any frame (its default is the
	/// displays' own, so a 1920 x 1080 display stops a normal window at about 1940 x 1100); a bigger one is kept.
	/// </summary>
	public static void Fill(ref MINMAXINFO info, Size workArea)
	{
		const int frames = 64; // a normal window's frame at any DPI, both sides
		info.ptMaxTrackSize = new POINT { X = Math.Max(info.ptMaxTrackSize.X, workArea.Width + frames), Y = Math.Max(info.ptMaxTrackSize.Y, workArea.Height + frames) };
	}

	/// <summary>
	/// Whether a window just moved or sized is to become the simulated maximised one: it is maximised, has a sizing frame (not full
	/// screen), and its client area isn't the work area (its monitor's maximise gave another size).
	/// </summary>
	public static bool Simulates(bool maximised, bool framed, Size client, Size workArea) => maximised && framed && client != workArea;

	/// <summary>
	/// The normal window whose client area is the work area at <paramref name="corner"/> (the monitor's work area's top left), given
	/// the window's frame around its client area (<paramref name="window"/> and <paramref name="client"/> as they are now, normal):
	/// what <c>SetWindowPos</c> is given.
	/// </summary>
	public static Box Place(Box window, Box client, (int X, int Y) corner, Size workArea)
	{
		var left = client.Left - window.Left;
		var top = client.Top - window.Top;
		var right = window.Right - client.Right;
		var bottom = window.Bottom - client.Bottom;
		return new Box(corner.X - left, corner.Y - top, corner.X + workArea.Width + right, corner.Y + workArea.Height + bottom);
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct POINT
	{
		public int X, Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct MINMAXINFO
	{
		public POINT ptReserved;
		public POINT ptMaxSize;
		public POINT ptMaxPosition;
		public POINT ptMinTrackSize;
		public POINT ptMaxTrackSize;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left, Top, Right, Bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MONITORINFO
	{
		public int cbSize;
		public RECT rcMonitor;
		public RECT rcWork;
		public uint dwFlags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WINDOWPLACEMENT
	{
		public int length;
		public int flags;
		public int showCmd;
		public POINT ptMinPosition;
		public POINT ptMaxPosition;
		public RECT rcNormalPosition;
	}

	[DllImport("user32.dll")]
	private static extern bool IsZoomed(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtr(nint hwnd, int index);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECT rect);

	[DllImport("user32.dll")]
	private static extern bool GetClientRect(nint hwnd, out RECT rect);

	[DllImport("user32.dll")]
	private static extern bool ClientToScreen(nint hwnd, ref POINT point);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);

	[DllImport("user32.dll")]
	private static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

	private static WinUIEx.Messaging.WindowMessageMonitor? _monitor;

	/// <summary>1.12.3: whether this run simulates the monitor (the window then opens maximised, not at its saved place: WindowPlacementKeeper).</summary>
	public static bool IsActive => _monitor is not null;

	private static bool _simulating;
	private static bool _queued;
	private static int _logged;

	public static void Attach(Window window)
	{
		if (_monitor is not null || Parse(Environment.GetEnvironmentVariable(Variable), Core.AppVersion.IsReleasePackage) is not { } area)
		{
			return;
		}

		var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
		_monitor = new WinUIEx.Messaging.WindowMessageMonitor(window);
		_monitor.WindowMessageReceived += (_, e) =>
		{
			var id = e.Message.MessageId;
			var l = (nint)e.Message.LParam;
			if (id == WM_GETMINMAXINFO && l != 0)
			{
				// left unhandled: WinUIEx's own handler (MinWidth and MinHeight) and Windows' still see it
				var info = Marshal.PtrToStructure<MINMAXINFO>(l);
				Fill(ref info, area);
				Marshal.StructureToPtr(info, l, false);
				return;
			}

			if (id != WM_WINDOWPOSCHANGED || _simulating || _queued || !IsZoomed(hwnd))
			{
				return;
			}

			// once the maximise is over (never inside Windows' own move of the window)
			_queued = true;
			window.DispatcherQueue.TryEnqueue(() =>
			{
				_queued = false;
				Simulate(hwnd, area);
			});
		};
		window.Closed += (_, _) =>
		{
			_monitor?.Dispose();
			_monitor = null;
		};
		Log().LogInformation("[harness] the window maximises as on a monitor with a {Width} x {Height} work area ({Variable}, a dev build)", area.Width, area.Height, Variable);
	}

	// the maximised window made the simulated monitor's: a normal window whose client area is the work area, at the monitor's corner
	private static void Simulate(nint hwnd, Size area)
	{
		var framed = (GetWindowLongPtr(hwnd, GWL_STYLE) & WS_THICKFRAME) != 0;
		if (App.IsClosing || !Simulates(IsZoomed(hwnd), framed, ClientSize(hwnd), area))
		{
			return;
		}

		var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
		if (!GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info))
		{
			return;
		}

		var maximisedAs = ClientSize(hwnd);
		_simulating = true;
		try
		{
			// normal again without a step through the old normal size's layout: the placement's normal rectangle about right (a
			// normal window's frame at 96 dpi; workspace coordinates, the screen's with the taskbar at the bottom), then the exact
			// one on the screen
			var corner = (info.rcWork.Left, info.rcWork.Top);
			var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
			if (GetWindowPlacement(hwnd, ref placement))
			{
				placement.showCmd = SW_SHOWNOACTIVATE;
				placement.rcNormalPosition = new RECT { Left = corner.Left - 8, Top = corner.Top, Right = corner.Left + area.Width + 8, Bottom = corner.Top + area.Height + 8 };
				SetWindowPlacement(hwnd, ref placement);
			}

			for (var i = 0; i < 2; i++)
			{
				var to = Place(WindowBox(hwnd), ClientBox(hwnd), corner, area);
				SetWindowPos(hwnd, 0, to.Left, to.Top, to.Width, to.Height, SWP_NOZORDER | SWP_NOACTIVATE);
				var got = ClientBox(hwnd);
				if (got.Width == area.Width && got.Height == area.Height && got.Left == corner.Left && got.Top == corner.Top)
				{
					break;
				}
			}

			if (Interlocked.Increment(ref _logged) <= 10)
			{
				var w = WindowBox(hwnd);
				var c = ClientBox(hwnd);
				Log().LogInformation("[harness] maximised as on the simulated monitor: a normal window {Width} x {Height} at {X},{Y}, its client area {ClientWidth} x {ClientHeight} (Windows kept the maximised one at {MaxWidth} x {MaxHeight}, its monitor's)",
					w.Width, w.Height, w.Left, w.Top, c.Width, c.Height, maximisedAs.Width, maximisedAs.Height);
			}
		}
		finally
		{
			_simulating = false;
		}
	}

	private static Size ClientSize(nint hwnd) => GetClientRect(hwnd, out var r) ? new Size(r.Right - r.Left, r.Bottom - r.Top) : default;

	private static Box WindowBox(nint hwnd) => GetWindowRect(hwnd, out var r) ? new Box(r.Left, r.Top, r.Right, r.Bottom) : default;

	private static Box ClientBox(nint hwnd)
	{
		if (!GetClientRect(hwnd, out var r))
		{
			return default;
		}

		var p = new POINT();
		ClientToScreen(hwnd, ref p);
		return new Box(p.X, p.Y, p.X + r.Right - r.Left, p.Y + r.Bottom - r.Top);
	}

	private static ILogger Log() => App.GetService<ILogger<MainWindow>>();
}
