// Nixie 1.18: the mini player. The main window itself becomes a small always-on-top player (the spike, briefs\spike-pip-2026-12-11.md:
// a presenter change of the window the video already lives in, so nothing reloads, the position never jumps and the backend never
// hears of it). In: an always-on-top Overlapped presenter, 16:9, bottom right of the work area. Out: the saved WINDOWPLACEMENT put
// back under a cloak. Offered on the composition path only (mpv's own child window cannot carry the mini bar). Every way out ends in
// LeaveMiniNow: Esc, P, Back to full, Close (the usual Back), the page being left (Back, the end of the queue, sign-out, switching
// server: also the page's removal), full screen, the window closing and a display change (kept on screen).
using System.Runtime.InteropServices;
using FluentFin.Core;
using FluentFin.Core.Mpv;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace FluentFin.Views;

public sealed partial class VideoPlayerPage
{
	private readonly MiniPlayerSwitch _miniSwitch = new();
	private bool _miniOn;
	private WINDOWPLACEMENT _miniPlacement;
	private AppWindowPresenter? _miniSavedPresenter;
	private double _miniSavedMinWidth;
	private double _miniSavedMinHeight;
	private int _miniGapW;
	private int _miniGapH;
	private DispatcherQueueTimer? _miniTimer;
	private System.Threading.Timer? _miniSafety;
	private nint _miniHwnd;
	private SubclassProc? _miniProc;

	private ILogger MiniLog => App.GetService<ILogger<VideoPlayerPage>>();

	/// <summary>The window is the mini player now (the next episode's controls start in it).</summary>
	private bool IsMiniOn() => _miniOn;

	/// <summary>The button and P (through the controls): on or off, by <see cref="MiniPlayerSwitch"/>'s rules.</summary>
	private void SetMiniFromControls(bool wanted)
	{
		if (wanted && !MiniPlayerSwitch.CanOffer(_attachedComposition, ViewModel.IsMpv && ViewModel.MpvControls is not null, !StartScreenUp()))
		{
			MiniLog.LogInformation("[mini] not offered here (composition path {Composition}, start screen {Start})", _attachedComposition, StartScreenUp());
			ViewModel.MpvControls?.MiniNotTaken(); // the next P asks again (not a way out of a mini that is not on)
			return;
		}

		RunMini(_miniSwitch.Request(wanted));
	}

	private void RunMini(bool? act)
	{
		switch (act)
		{
			case true:
				_ = EnterMiniAsync();
				break;
			case false:
				LeaveMini(settleNow: false);
				break;
		}
	}

	private async Task EnterMiniAsync()
	{
		try
		{
			if (_mpvFullScreen)
			{
				// leaving full screen first is part of the same switch
				SetMpvFullScreen(false);
				await ViewModel.OnFullScreenChanged(false);
				for (var i = 0; i < 60 && (_switch.Target || App.MainWindow.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen); i++)
				{
					await Task.Delay(50);
				}
			}

			// the page went, the app is closing, or full screen was asked while this waited (F, the button): that is the newer ask
			if (_navigatedFrom || App.IsClosing || _mpvFullScreen || _switch.Target)
			{
				_miniSwitch.Failed();
				ViewModel.MpvControls?.MiniNotTaken();
				return;
			}

			ApplyEnter();
		}
		catch (Exception ex)
		{
			MiniLog.LogError(ex, "[mini] could not enter");
			LeaveMiniNow("failed");
			ViewModel.MpvControls?.MiniNotTaken();
		}
	}

	private void ApplyEnter()
	{
		var appWindow = App.MainWindow.AppWindow;
		_miniHwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
		_miniPlacement = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
		GetWindowPlacement(_miniHwnd, ref _miniPlacement);
		_miniSavedPresenter = appWindow.Presenter;
		_miniSavedMinWidth = App.MainWindow.MinWidth;
		_miniSavedMinHeight = App.MainWindow.MinHeight;
		var cloaked = Cloak(true);

		// on from the first change: a step that throws is undone by LeaveMini (presenter, minimum size, title bar, the keeper)
		_miniOn = true;

		// the window's place is not followed while it is the mini player; WinUIEx's minimum size (500 x 400) would clamp it
		WindowPlacementKeeper.MiniActive = true;
		App.MainWindow.MinWidth = 0;
		App.MainWindow.MinHeight = 0;
		if (App.GetService<ITitleBarViewModel>() is { } titleBar)
		{
			titleBar.IsVisible = false;
		}

		if (appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } maximized)
		{
			maximized.Restore();
		}

		var onTop = OverlappedPresenter.Create();
		onTop.IsAlwaysOnTop = true;
		onTop.IsMaximizable = false;
		onTop.IsMinimizable = false;
		onTop.IsResizable = true;
		onTop.SetBorderAndTitleBar(true, false);
		appWindow.SetPresenter(onTop);
		var scale = Scale();
		var work = Work();
		var width = MiniPlayerGeometry.StartWidth(work, scale);
		appWindow.ResizeClient(new SizeInt32(width, MiniPlayerGeometry.HeightFor(width)));

		if (ViewModel.MpvControls is { } controls)
		{
			controls.IsMini = true;
		}

		InstallMiniHook();
		MiniLog.LogInformation("[mini] in: client {W}, work area {Work}, scale {Scale}", width, work, scale);

		// the layout settles, then the real frame gap is measured (never assumed: the title bar is hidden but the window still has
		// its frame) and the window is sized so the picture fills the panel with no letterbox
		StartMiniTimer(TimeSpan.FromMilliseconds(250), () =>
		{
			MeasureMiniGap();
			var (w, h) = MiniPlayerGeometry.WindowSize(width, _miniGapW, _miniGapH);
			var (x, y) = MiniPlayerGeometry.BottomRight(work, w, h, scale);
			appWindow.MoveAndResize(new RectInt32(x, y, w, h));
			SetMiniDragRegion();
			MiniLog.LogInformation("[mini] settled: window {X},{Y} {W}x{H}, gap {GapW}x{GapH}", x, y, w, h, _miniGapW, _miniGapH);
			if (cloaked)
			{
				Cloak(false);
			}

			RunMini(_miniSwitch.Settled(true));
		});
	}

	/// <summary>The window's outer size less the XAML content's size, in pixels.</summary>
	private void MeasureMiniGap()
	{
		var size = App.MainWindow.AppWindow.Size;
		var scale = Scale();
		var content = XamlRoot?.Size ?? new Windows.Foundation.Size(size.Width / scale, size.Height / scale);
		_miniGapW = Math.Max(0, size.Width - (int)Math.Round(content.Width * scale));
		_miniGapH = Math.Max(0, size.Height - (int)Math.Round(content.Height * scale));
	}

	/// <summary>The top third of the picture drags the window (the lower part is the video and the mini bar, which still get the pointer).</summary>
	private void SetMiniDragRegion()
	{
		try
		{
			var appWindow = App.MainWindow.AppWindow;
			var client = appWindow.ClientSize;
			var source = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
			source.SetRegionRects(NonClientRegionKind.Caption, [new RectInt32(0, 0, client.Width, Math.Max(24, client.Height * 3 / 10))]);
		}
		catch (Exception ex)
		{
			MiniLog.LogWarning(ex, "[mini] the drag region could not be set");
		}
	}

	/// <summary>Back out, synchronously: the saved place under a cloak. <paramref name="settleNow"/>: nothing waits (a forced leave).</summary>
	private void LeaveMini(bool settleNow)
	{
		if (!_miniOn)
		{
			if (settleNow)
			{
				_miniSwitch.Reset();
			}

			return;
		}

		var appWindow = App.MainWindow.AppWindow;
		var cloaked = Cloak(true);
		_miniTimer?.Stop();
		RemoveMiniHook();
		try
		{
			InputNonClientPointerSource.GetForWindowId(appWindow.Id).ClearRegionRects(NonClientRegionKind.Caption);
		}
		catch (Exception ex)
		{
			MiniLog.LogDebug(ex, "[mini] the drag region could not be cleared");
		}

		_miniOn = false;
		if (ViewModel.MpvControls is { } controls)
		{
			controls.IsMini = false;
		}

		if (_miniSavedPresenter is { } saved)
		{
			appWindow.SetPresenter(saved);
		}
		else
		{
			appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
		}

		_miniSavedPresenter = null;
		App.MainWindow.MinWidth = _miniSavedMinWidth;
		App.MainWindow.MinHeight = _miniSavedMinHeight;
		var placement = _miniPlacement;
		if (_miniHwnd != 0 && placement.Length != 0)
		{
			SetWindowPlacement(_miniHwnd, ref placement);
		}

		if (App.GetService<ITitleBarViewModel>() is { } titleBar && !_mpvFullScreen)
		{
			titleBar.IsVisible = true;
		}

		WindowPlacementKeeper.EndMini();
		MiniLog.LogInformation("[mini] out: window {X},{Y} {W}x{H}", appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height);
		if (settleNow)
		{
			_miniSwitch.Reset();
			if (cloaked)
			{
				Cloak(false);
			}

			return;
		}

		StartMiniTimer(TimeSpan.FromMilliseconds(250), () =>
		{
			if (cloaked)
			{
				Cloak(false);
			}

			RunMini(_miniSwitch.Settled(false));
		});
	}

	/// <summary>Every forced way out: the page leaves, the page is removed, full screen, the window closes. Immediate, nothing waits.</summary>
	private void LeaveMiniNow(string why)
	{
		if (_miniOn)
		{
			MiniLog.LogInformation("[mini] leaving now: {Why}", why);
		}

		_miniTimer?.Stop();
		LeaveMini(settleNow: true);
		_miniSwitch.Reset();
		Cloak(false); // a leave that was waiting on its timer cloaked the window: nothing is left to uncloak it
	}

	private void StartMiniTimer(TimeSpan delay, Action action)
	{
		_miniTimer?.Stop();
		_miniTimer = DispatcherQueue.CreateTimer();
		_miniTimer.Interval = delay;
		_miniTimer.IsRepeating = false;
		_miniTimer.Tick += (t, _) =>
		{
			t.Stop();
			if (!App.IsClosing)
			{
				try
				{
					action();
				}
				catch (Exception ex)
				{
					MiniLog.LogError(ex, "[mini] a step failed");
					Cloak(false);
				}
			}
		};
		_miniTimer.Start();
	}

	/// <summary>Cloaks the window for a change, with a limit that uncloaks it whatever else happens.</summary>
	private bool Cloak(bool on)
	{
		var hwnd = _miniHwnd != 0 ? _miniHwnd : WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
		if (!on)
		{
			_miniSafety?.Dispose();
			_miniSafety = null;
			return WindowCloak.Set(hwnd, false);
		}

		if (!WindowCloak.Set(hwnd, true))
		{
			return false;
		}

		_miniSafety?.Dispose();
		_miniSafety = new System.Threading.Timer(_ => WindowCloak.Set(hwnd, false), null, TimeSpan.FromMilliseconds(1500), Timeout.InfiniteTimeSpan);
		return true;
	}

	private double Scale() => XamlRoot?.RasterizationScale is > 0 and var s ? s : 1;

	private PixelRect Work()
	{
		var w = DisplayArea.GetFromWindowId(App.MainWindow.AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
		return new PixelRect(w.X, w.Y, w.Width, w.Height);
	}

	// ---- the window's own messages: the aspect lock (WM_SIZING) and a display change (WM_DISPLAYCHANGE) ----------------------------

	private const int WM_SIZING = 0x0214;
	private const int WM_DISPLAYCHANGE = 0x007E;

	private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

	private void InstallMiniHook()
	{
		if (_miniProc is not null || _miniHwnd == 0)
		{
			return;
		}

		_miniProc = MiniWindowProc;
		SetWindowSubclass(_miniHwnd, _miniProc, 0x4D494E49, 0);
	}

	private void RemoveMiniHook()
	{
		if (_miniProc is null)
		{
			return;
		}

		RemoveWindowSubclass(_miniHwnd, _miniProc, 0x4D494E49);
		_miniProc = null;
	}

	private nint MiniWindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
	{
		try
		{
			if (message == WM_SIZING && _miniOn)
			{
				var r = Marshal.PtrToStructure<RECT>(lParam);
				var locked = MiniPlayerGeometry.LockAspect(new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (SizingEdge)(int)wParam,
					_miniGapW, _miniGapH, Work(), Scale());
				Marshal.StructureToPtr(new RECT { Left = locked.X, Top = locked.Y, Right = locked.Right, Bottom = locked.Bottom }, lParam, false);
				DispatcherQueue.TryEnqueue(SetMiniDragRegion);
				return 1;
			}

			if (message == WM_DISPLAYCHANGE && _miniOn)
			{
				DispatcherQueue.TryEnqueue(KeepMiniOnScreen);
			}
		}
		catch (Exception ex)
		{
			MiniLog.LogWarning(ex, "[mini] a window message failed");
		}

		return DefSubclassProc(hwnd, message, wParam, lParam);
	}

	/// <summary>A monitor went away or changed: the mini player is moved back inside the work area it is on now.</summary>
	private void KeepMiniOnScreen()
	{
		if (!_miniOn)
		{
			return;
		}

		var appWindow = App.MainWindow.AppWindow;
		var now = new PixelRect(appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height);
		var fixedRect = MiniPlayerGeometry.KeepOnScreen(now, Work());
		if (fixedRect != now)
		{
			appWindow.MoveAndResize(new RectInt32(fixedRect.X, fixedRect.Y, fixedRect.Width, fixedRect.Height));
			MiniLog.LogInformation("[mini] the display changed: moved to {Rect}", fixedRect);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT
	{
		public int Left, Top, Right, Bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT
	{
		public int X, Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WINDOWPLACEMENT
	{
		public int Length, Flags, ShowCmd;
		public POINT MinPosition, MaxPosition;
		public RECT NormalPosition;
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

	[DllImport("comctl32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

	[DllImport("comctl32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

	[DllImport("comctl32.dll")]
	private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
