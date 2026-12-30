// Nixie 1.18: the mini player. The main window itself becomes a small always-on-top player (the spike, briefs\spike-pip-2026-12-11.md:
// a presenter change of the window the video already lives in, so nothing reloads, the position never jumps and the backend never
// hears of it). In: an always-on-top Overlapped presenter at the picture's shape, at the size kept for this monitor. Out: the saved
// WINDOWPLACEMENT put back under a cloak. Offered on the composition path only (mpv's own child window cannot carry the mini bar).
// Every way out ends in LeaveMiniNow: Esc, P, Back to full, Close (the usual Back), the page being left (Back, the end of the queue,
// sign-out, switching server: also the page's removal), full screen, the window closing and a display change (kept on screen).
//
// Nixie 1.21: variable sizes (MiniPlayerGeometry, MiniPlayerSizeModel: pure and tested). The size is the picture's width in epx; only
// the user changes it (an edge dragged, the size key or button, Ctrl and the wheel, Settings, a drop on another monitor). Everything
// else (a new video, pausing, Back to full and P again, DPI, standby, the display, a re-layout) re-fits the window from that width
// (RefitMini) and never writes it. The video follows by itself (the panel's SizeChanged tells mpv, a fire-and-forget property; the old
// frame is held until the new one is presented); the drag does no bridge round trip.
using System.Diagnostics;
using System.Runtime.InteropServices;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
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
	private bool _miniGapMeasured;
	private DispatcherQueueTimer? _miniTimer;
	private System.Threading.Timer? _miniSafety;
	private nint _miniHwnd;
	private SubclassProc? _miniProc;

	// 1.21: the size, kept for the whole run (a new page, a new video and Back to full keep it) and written on every change of the user's
	private static MiniPlayerSizeModel? s_miniSize;
	private static VideoPlayerPage? s_miniPage;
	private string _miniMonitor = "";
	private double _miniAspect = MiniPlayerGeometry.DefaultAspect;
	private MiniAnchor _miniAnchor; // the corner that stays: from the last drop (or the kept place) until the next drop
	private bool _miniApplying;
	private bool _miniMoving;
	private bool _miniSizedByUser;
	private PixelRect _miniDragWork;
	private double _miniDragAspect = MiniPlayerGeometry.DefaultAspect;
	private double _miniDragScale = 1;
	private (PixelRect Work, double Scale, string Monitor) _miniEnvironment;
	private DispatcherQueueTimer? _miniRegionTimer;
	private DispatcherQueueTimer? _miniRefitTimer;
	private DispatcherQueueTimer? _miniConvergeTimer;

	// 1.21: timings of a drag (the log line "[mini] resize: ..." and the harness's scripted drag)
	private readonly List<double> _miniMarks = [];
	private long _miniCostTicks;
	private long _miniCostMaxTicks;
	private int _miniPanelChanges;
	private int _miniSizesAtStart;

	private ILogger MiniLog => App.GetService<ILogger<VideoPlayerPage>>();

	/// <summary>The window is the mini player now (the next episode's controls start in it).</summary>
	private bool IsMiniOn() => _miniOn;

	/// <summary>The kept sizes of this run: read once from the settings; Settings' choice reaches it (and the open mini player) at once.</summary>
	private static MiniPlayerSizeModel MiniModel()
	{
		if (s_miniSize is { } model)
		{
			return model;
		}

		var settings = App.GetService<ILocalSettingsService>();
		var created = new MiniPlayerSizeModel(MiniPlayerSizeModel.Read(settings), MiniPlayerSizeModel.ReadChoice(settings));
		s_miniSize = created;
		MiniPlayerSizeSettingViewModel.ChoiceChanged += choice =>
		{
			created.SetChoice(choice);
			s_miniPage?.DispatcherQueue.TryEnqueue(() => s_miniPage?.RefitMini("Settings changed the size"));
		};
		return created;
	}

	private void SaveMini()
	{
		try
		{
			if (MiniModel() is { Dirty: true } model)
			{
				model.Save(App.GetService<ILocalSettingsService>());
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
		{
			MiniLog.LogWarning(ex, "[mini] its size could not be kept");
		}
	}

	private WriteBehind? _miniWriter;
	private DispatcherQueueTimer? _miniSaveTimer;

	/// <summary>
	/// A change of the size or place is written a moment after the last one (a wheel burst or a drag is one write, never one per notch on the
	/// UI thread); <see cref="LeaveMini"/> writes what is waiting.
	/// </summary>
	private void SaveMiniSoon()
	{
		_miniWriter ??= new WriteBehind(
			SaveMini,
			delay =>
			{
				// Nixie 1.23 (the player page leak): every timer of the mini player holds the page weakly (UiDispatch.WeakTimer)
				_miniSaveTimer ??= UiDispatch.WeakTimer(DispatcherQueue, this, "the mini player's save", static (page, timer) => page.OnMiniSaveTick(timer, timer));
				_miniSaveTimer.IsRepeating = false;
				_miniSaveTimer.Interval = delay;
				_miniSaveTimer.Stop();
				_miniSaveTimer.Start();
			},
			() => _miniSaveTimer?.Stop());
		_miniWriter.Changed();
	}

	private void OnMiniSaveTick(DispatcherQueueTimer sender, object args)
	{
		if (App.IsClosing)
		{
			return; // the window's close leaves the mini player first, which writes what is waiting
		}

		_miniWriter?.TimerFired();
	}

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
		PartyQuestion.IsMini = true; // 1.23.12: no room for the party's question; it is asked once the window is back
		_miniGapMeasured = false;

		// the window's place is not followed while it is the mini player; WinUIEx's minimum size (500 x 400) would clamp it
		WindowPlacementKeeper.BeginMini();
		App.MainWindow.MinWidth = 0;
		App.MainWindow.MinHeight = 0;
		if (App.GetService<ITitleBarViewModel>() is { } titleBar)
		{
			titleBar.IsVisible = false;
		}

		// the monitor it opens on: the one it was last put on, while connected; else the one the main window is on now
		var model = MiniModel();
		var monitors = WindowPlacementKeeper.Monitors();
		var bigOn = WindowPlacementKeeper.MonitorKeyOf(_miniHwnd);
		_miniMonitor = model.MonitorFor(bigOn, monitors.Select(m => m.Device));
		if (_composition.VideoAspect is > 0 and var known)
		{
			_miniAspect = MiniPlayerGeometry.AspectOf(known);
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
		// onto it first, small enough to be on no other: its scale and work area are the ones read below. The monitor it is on too: a
		// window over two is on the one with most of it, and shrunk at its corner it was on the other (1.21.1)
		if (monitors.FirstOrDefault(m => string.Equals(m.Device, _miniMonitor, StringComparison.OrdinalIgnoreCase)) is { } onto)
		{
			var landing = MiniPlayerGeometry.Landing(onto.Work);
			appWindow.MoveAndResize(new RectInt32(landing.X, landing.Y, landing.Width, landing.Height));
		}

		var scale = Scale();
		var work = Work();
		var widthEpx = model.WidthEpx();
		var width = MiniPlayerGeometry.EffectiveWidth(widthEpx, work, scale, _miniAspect);
		appWindow.ResizeClient(new SizeInt32(width, MiniPlayerGeometry.HeightFor(width, _miniAspect)));

		if (ViewModel.MpvControls is { } controls)
		{
			controls.IsMini = true;
		}

		s_miniPage = this;
		_composition.VideoAspectChanged -= OnMiniAspect;
		_composition.VideoAspectChanged += OnMiniAspect;
		_composition.PanelSizeChanged -= OnMiniPanelSize;
		_composition.PanelSizeChanged += OnMiniPanelSize;
		InstallMiniHook();
		RegisterHarnessMini();
		MiniLog.LogInformation("[mini] in: client {W} ({Epx} epx), aspect {Aspect:0.###}, monitor {Monitor}, work area {Work}, scale {Scale}", width, widthEpx, _miniAspect, _miniMonitor, work, scale);

		// the layout settles, then the real frame gap is measured (never assumed: the title bar is hidden but the window still has
		// its frame) and the window is sized so the picture fills the panel with no letterbox
		StartMiniTimer(TimeSpan.FromMilliseconds(250), () =>
		{
			MeasureMiniGap();
			_miniGapMeasured = true;
			var place = model.PlaceEpx(_miniMonitor);
			var rect = MiniPlayerGeometry.Open(work, scale, _miniAspect, widthEpx, _miniGapW, _miniGapH, place?.X, place?.Y, InsetOf(_miniHwnd, MiniWindowRect()), model.AnchorAt(_miniMonitor));
			_miniAnchor = place is null ? MiniPlayerGeometry.AnchorOf(rect, work) : model.AnchorAt(_miniMonitor);
			ApplyMiniRect(rect);
			_miniEnvironment = (work, scale, _miniMonitor);
			SetMiniDragRegion();
			MiniLog.LogInformation("[mini] settled: window {Rect}, gap {GapW}x{GapH}, place {Place}", rect, _miniGapW, _miniGapH, place is null ? "bottom right" : "kept");
			if (cloaked)
			{
				Cloak(false);
			}

			RunMini(_miniSwitch.Settled(true));
		});
	}

	/// <summary>The window's outer size less the XAML content's size, in pixels (never read while minimized: that window is 160 x 28).</summary>
	private void MeasureMiniGap()
	{
		if (IsIconic(_miniHwnd))
		{
			return;
		}

		var size = App.MainWindow.AppWindow.Size;
		var scale = Scale();
		var content = XamlRoot?.Size ?? new Windows.Foundation.Size(size.Width / scale, size.Height / scale);
		if (MiniPlayerGeometry.FrameGap(size.Width, size.Height, content.Width, content.Height, scale) is not { } gap)
		{
			// a layout that has not settled: the gap from before stays
			MiniLog.LogInformation("[mini] no frame gap taken from a {W}x{H} window with {ContentW:0}x{ContentH:0} epx of content", size.Width, size.Height, content.Width, content.Height);
			return;
		}

		(_miniGapW, _miniGapH) = gap;
	}

	/// <summary>The window put at a rectangle by this code (what its own messages then say is not the user's).</summary>
	private void ApplyMiniRect(PixelRect rect)
	{
		_miniApplying = true;
		try
		{
			App.MainWindow.AppWindow.MoveAndResize(new RectInt32(rect.X, rect.Y, rect.Width, rect.Height));
		}
		finally
		{
			_miniApplying = false;
		}
	}

	private PixelRect MiniWindowRect()
	{
		var appWindow = App.MainWindow.AppWindow;
		return new PixelRect(appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height);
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

	/// <summary>The drag region follows a drag a few times a second, not at every message (it is a call into the input stack).</summary>
	private void ScheduleMiniDragRegion()
	{
		if (_miniRegionTimer is { IsRunning: true })
		{
			return;
		}

		_miniRegionTimer ??= UiDispatch.WeakTimer(DispatcherQueue, this, "the mini player's drag region", static (page, timer) => page.OnMiniRegionTick(timer, timer));
		_miniRegionTimer.Interval = TimeSpan.FromMilliseconds(100);
		_miniRegionTimer.IsRepeating = false;
		_miniRegionTimer.Start();
	}

	private List<double>? _harnessFrames;

	/// <summary>The scripted drag's frame clock (dev harness only): one time per rendered frame.</summary>
	private void OnHarnessFrame(object? sender, object e)
	{
		if (App.IsClosing)
		{
			return;
		}

		_harnessFrames?.Add(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
	}

	private void OnMiniRegionTick(DispatcherQueueTimer sender, object args)
	{
		if (App.IsClosing)
		{
			return;
		}

		if (_miniOn)
		{
			SetMiniDragRegion();
		}
	}

	// ---- the size: only the user changes it; everything else re-fits the window from it ------------------------------------------------

	/// <summary>
	/// The window made the size the kept width says at this display's scale, work area and the video's aspect, the corner of the last
	/// drop staying put. Idempotent: run again with nothing changed it moves nothing and writes nothing. Not while minimized: the restore's
	/// own window message re-fits it (<see cref="OnMiniConvergeTick"/>).
	/// </summary>
	private void RefitMini(string why)
	{
		if (!_miniOn || _miniMoving || !_miniGapMeasured || App.IsClosing || IsIconic(_miniHwnd))
		{
			return;
		}

		try
		{
			var model = MiniModel();
			var monitor = WindowPlacementKeeper.MonitorKeyOf(_miniHwnd);
			var work = Work();
			var scale = Scale();
			if (monitor.Length > 0 && monitor != _miniMonitor)
			{
				// the window is on another monitor (Win+Shift+Arrow, the old one unplugged): the one size stays, nothing is written
				_miniMonitor = monitor;
				_miniAnchor = MiniPlayerGeometry.AnchorOf(MiniWindowRect(), work);
			}

			var px = MiniPlayerGeometry.EffectiveWidth(model.WidthEpx(), work, scale, _miniAspect);
			var (w, h) = MiniPlayerGeometry.WindowSize(px, _miniGapW, _miniGapH, _miniAspect);
			var now = MiniWindowRect();
			var rect = MiniPlayerGeometry.Resized(now, w, h, work, InsetOf(_miniHwnd, now), _miniAnchor);
			_miniEnvironment = (work, scale, _miniMonitor);
			if (rect != now)
			{
				ApplyMiniRect(rect);
				MiniLog.LogInformation("[mini] re-fit ({Why}): {Now} -> {Rect}, scale {Scale}, aspect {Aspect:0.###}", why, now, rect, scale, _miniAspect);
			}

			ScheduleMiniDragRegion();
		}
		catch (Exception ex)
		{
			MiniLog.LogWarning(ex, "[mini] the re-fit failed ({Why})", why);
		}
	}

	private void OnMiniAspect(double aspect)
	{
		_miniAspect = MiniPlayerGeometry.AspectOf(aspect);
		RefitMini("the video's shape");
	}

	/// <summary>The size key, the bar's button and Ctrl with the wheel (0: the next size; otherwise steps bigger or smaller).</summary>
	private void SizeMiniFromControls(int steps)
	{
		if (!_miniOn || _miniMoving || !_miniGapMeasured)
		{
			MiniLog.LogInformation("[mini] a size ask was left alone (on {On}, dragging {Moving}, measured {Measured})", _miniOn, _miniMoving, _miniGapMeasured);
			return;
		}

		var model = MiniModel();
		var work = Work();
		var scale = Scale();
		var aspect = _miniAspect;
		var current = model.WidthEpx();
		double next;
		if (steps == 0)
		{
			next = model.Next(current, epx => MiniPlayerGeometry.EffectiveWidth(epx, work, scale, aspect));
		}
		else
		{
			// from what is seen (a clamped width steps from where the window is), and what is seen is what is kept
			var seen = MiniPlayerGeometry.ToEpx(MiniPlayerGeometry.EffectiveWidth(current, work, scale, aspect), scale);
			next = MiniPlayerGeometry.ToEpx(MiniPlayerGeometry.EffectiveWidth(MiniPlayerGeometry.Stepped(seen, steps), work, scale, aspect), scale);
		}

		model.UserSized(next);
		SaveMiniSoon();
		RefitMini(steps == 0 ? "the size key" : "a step");
		AnnounceMiniSize(next, MiniPlayerGeometry.EffectiveWidth(next, work, scale, aspect), scale);
	}

	private void AnnounceMiniSize(double widthEpx, int px, double scale)
	{
		if (ViewModel.MpvControls is not { } controls)
		{
			return;
		}

		var name = MiniPlayerSizeModel.Presets.Any(p => Math.Abs(p - widthEpx) < 1) ? PresetName(widthEpx) : "Custom";
		controls.MiniSizeText = "";
		controls.MiniSizeText = $"Mini player size: {name}, {(int)Math.Round(px / scale)} wide";
	}

	private static string PresetName(double epx) => Math.Abs(epx - MiniPlayerGeometry.SmallWidth) < 1 ? "Small" : Math.Abs(epx - MiniPlayerGeometry.LargeWidth) < 1 ? "Large" : "Medium";

	// ---- a drag (the window's own modal loop): the aspect lock, a drop that snaps and keeps -----------------------------------------------

	private void BeginMiniDrag()
	{
		_miniMoving = true;
		_composition.TraceSuspended = true; // no log line per frame while a size is being dragged
		_miniDragAspect = _miniAspect; // a new video's shape arriving mid-drag waits for the drop
		_miniSizedByUser = false;
		_miniDragWork = Work();
		_miniDragScale = Scale();
		_miniMarks.Clear();
		_miniCostTicks = _miniCostMaxTicks = 0;
		_miniPanelChanges = 0;
		_miniSizesAtStart = _composition.SizesSent;
	}

	private PixelRect LockMiniDrag(PixelRect proposed, SizingEdge edge)
	{
		var start = Stopwatch.GetTimestamp();
		var locked = MiniPlayerGeometry.LockAspect(proposed, edge, _miniGapW, _miniGapH, _miniDragWork, _miniDragScale, _miniDragAspect);
		_miniSizedByUser = true;
		var cost = Stopwatch.GetTimestamp() - start;
		_miniCostTicks += cost;
		_miniCostMaxTicks = Math.Max(_miniCostMaxTicks, cost);
		_miniMarks.Add(start * 1000.0 / Stopwatch.Frequency);
		return locked;
	}

	private void OnMiniPanelSize()
	{
		if (_miniMoving)
		{
			_miniPanelChanges++;
		}
	}

	/// <summary>The drag or move ended (the user let go): the width kept, the drop snapped to the work area's edges, the place kept for this monitor.</summary>
	private void EndMiniDrag()
	{
		if (!_miniMoving)
		{
			return;
		}

		_miniMoving = false;
		_composition.TraceSuspended = false;
		if (!_miniOn)
		{
			return;
		}

		try
		{
			var model = MiniModel();
			var hwnd = _miniHwnd;
			var monitor = WindowPlacementKeeper.MonitorKeyOf(hwnd);
			if (monitor.Length == 0)
			{
				monitor = _miniMonitor;
			}

			var work = Work();
			var scale = Scale();
			var scaleChanged = Math.Abs(scale - _miniEnvironment.Scale) > 0.001;
			if (scaleChanged)
			{
				MeasureMiniGap(); // dropped on a monitor of another scale: the frame gap is that monitor's
			}

			var rect = MiniWindowRect();
			if (_miniSizedByUser)
			{
				// the user's own size: the picture's width as the pixels it is now, kept once as epx
				model.UserSized(MiniPlayerGeometry.ToEpx(Math.Max(1, rect.Width - _miniGapW), scale));
			}

			var monitorChanged = monitor != _miniMonitor;
			_miniMonitor = monitor;
			if (!AltOrShiftHeld())
			{
				var snapped = MiniPlayerGeometry.Snap(rect, work, scale, InsetOf(hwnd, rect));
				if (snapped != rect)
				{
					ApplyMiniRect(snapped);
					rect = snapped;
					MiniLog.LogInformation("[mini] snapped to the work area: {Rect}", rect);
				}
			}

			_miniAnchor = MiniPlayerGeometry.AnchorOf(rect, work);
			var (x, y) = MiniPlayerGeometry.PlaceEpx(rect, work, scale, _miniAnchor);
			model.UserMoved(monitor, x, y, _miniAnchor);
			SaveMiniSoon();
			_miniEnvironment = (work, scale, monitor);
			SetMiniDragRegion();
			LogMiniResize();
			if (scaleChanged || monitorChanged || Math.Abs(_miniAspect - _miniDragAspect) > 0.0005)
			{
				RefitMini("a drop"); // another scale or a new video's shape: the same width in epx, shown as that allows
			}
		}
		catch (Exception ex)
		{
			MiniLog.LogWarning(ex, "[mini] the drop could not be handled");
		}
	}

	private void LogMiniResize()
	{
		if (_miniMarks.Count < 2)
		{
			return;
		}

		var intervals = ResizeTimings.Intervals(_miniMarks);
		MiniLog.LogInformation(
			"[mini] resize: {Messages} sizing messages in {Total:0} ms, interval p50 {P50:0.0} / p95 {P95:0.0} / max {Max:0.0} ms, handler mean {Mean:0} / max {MaxUs:0} us, panel size changes {Panel}, sizes sent to mpv {Sent}",
			_miniMarks.Count, _miniMarks[^1] - _miniMarks[0], ResizeTimings.Percentile(intervals, 50), ResizeTimings.Percentile(intervals, 95), intervals.Max(),
			_miniCostTicks * 1_000_000.0 / Stopwatch.Frequency / _miniMarks.Count, _miniCostMaxTicks * 1_000_000.0 / Stopwatch.Frequency, _miniPanelChanges, _composition.SizesSent - _miniSizesAtStart);
	}

	/// <summary>Another thing than a drag changed the window's size (Windows' snap, Win+Arrow): when it is not the display or the scale, the shape is kept and the size is the user's.</summary>
	private void ScheduleMiniConverge()
	{
		if (_miniApplying || _miniMoving || !_miniOn)
		{
			return;
		}

		_miniConvergeTimer ??= UiDispatch.WeakTimer(DispatcherQueue, this, "the mini player's size check", static (page, timer) => page.OnMiniConvergeTick(timer, timer));
		_miniConvergeTimer.Interval = TimeSpan.FromMilliseconds(150);
		_miniConvergeTimer.IsRepeating = false;
		_miniConvergeTimer.Stop();
		_miniConvergeTimer.Start();
	}

	private void OnMiniConvergeTick(DispatcherQueueTimer sender, object args)
	{
		if (App.IsClosing || !_miniOn || _miniMoving || _miniApplying || !_miniGapMeasured || IsIconic(_miniHwnd))
		{
			return; // a minimized window is 160x28 and not a size anybody chose
		}

		// this tick NEVER writes the size: a size another thing made (Windows' snap, Win+Arrow, "remember window locations", a late display
		// settle) is put back to the kept one; only the user's own resize, key, wheel or Settings change it
		var model = MiniModel();
		var work = Work();
		var scale = Scale();
		var monitor = WindowPlacementKeeper.MonitorKeyOf(_miniHwnd);
		var environment = (work, scale, monitor);
		if (environment != _miniEnvironment)
		{
			// the display, its scale or the monitor changed: the kept width, shown as that environment allows
			if (Math.Abs(scale - _miniEnvironment.Scale) > 0.001)
			{
				MeasureMiniGap();
			}

			RefitMini("the display changed");
			return;
		}

		var now = MiniWindowRect();
		if (MiniConverge.Target(now, false, work, scale, _miniAspect, model.WidthEpx(), _miniGapW, _miniGapH, InsetOf(_miniHwnd, now)) is not null)
		{
			RefitMini("the window was resized by something else");
		}
	}

	private void RefitMiniLater(string why, int milliseconds)
	{
		_miniRefitTimer ??= UiDispatch.WeakTimer(DispatcherQueue, this, "the mini player's refit", static (page, timer) => page.OnMiniRefitTick(timer, timer));
		_miniRefitTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
		_miniRefitTimer.IsRepeating = false;
		_miniRefitReason = why;
		_miniRefitTimer.Stop();
		_miniRefitTimer.Start();
	}

	private string _miniRefitReason = "";

	private void OnMiniRefitTick(DispatcherQueueTimer sender, object args)
	{
		if (App.IsClosing)
		{
			return;
		}

		if (_miniOn && !_miniMoving)
		{
			MeasureMiniGap();
			RefitMini(_miniRefitReason);
		}
	}

	/// <summary>The window's DPI scale changed (another monitor, Windows' scaling setting): the caption area, and the same width in epx at the new scale once the layout has it.</summary>
	private void MiniScaleChanged()
	{
		if (_miniOn)
		{
			SetMiniDragRegion();
			RefitMiniLater("the scale changed", 250);
		}
	}

	private static bool AltOrShiftHeld() => (GetKeyState(0x10) & 0x8000) != 0 || (GetKeyState(0x12) & 0x8000) != 0;

	/// <summary>The invisible part of the window's outer rectangle on each side (its resize borders), so a snap puts the visible edge on the work area's.</summary>
	private static FrameInset InsetOf(nint hwnd, PixelRect outer)
	{
		return hwnd != 0 && DwmGetWindowAttribute(hwnd, 9, out RECT frame, Marshal.SizeOf<RECT>()) == 0 && frame.Right > frame.Left
			? new FrameInset(Math.Max(0, frame.Left - outer.X), Math.Max(0, frame.Top - outer.Y), Math.Max(0, outer.Right - frame.Right), Math.Max(0, outer.Bottom - frame.Bottom))
			: default;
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
		_miniRegionTimer?.Stop();
		_miniRefitTimer?.Stop();
		_miniConvergeTimer?.Stop();
		_miniSaveTimer?.Stop();
		RemoveMiniHook();
		_composition.VideoAspectChanged -= OnMiniAspect;
		_composition.PanelSizeChanged -= OnMiniPanelSize;
		UnregisterHarnessMini();
		if (ReferenceEquals(s_miniPage, this))
		{
			s_miniPage = null;
		}

		try
		{
			InputNonClientPointerSource.GetForWindowId(appWindow.Id).ClearRegionRects(NonClientRegionKind.Caption);
		}
		catch (Exception ex)
		{
			MiniLog.LogDebug(ex, "[mini] the drag region could not be cleared");
		}

		_miniOn = false;
		PartyQuestion.IsMini = false;
		_miniMoving = false;
		_composition.TraceSuspended = false;
		_miniWriter?.Flush();
		SaveMini();
		if (ViewModel.MpvControls is { } controls)
		{
			controls.IsMini = false;
			controls.MiniSizeText = "";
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
		// Nixie 1.23 (the player page leak): one timer, holding the page weakly; the step waits in a field. A timer made per step
		// with a lambda of the page's kept the page for good once the mini player had been used
		_miniTimer?.Stop();
		_miniStep = action;
		_miniTimer ??= UiDispatch.WeakTimer(DispatcherQueue, this, "a step of the mini player", static (page, timer) => page.OnMiniStepTick(timer));
		_miniTimer.Interval = delay;
		_miniTimer.IsRepeating = false;
		_miniTimer.Start();
	}

	/// <summary>The step <see cref="StartMiniTimer"/> waits to run (the newest; a stopped timer's never runs).</summary>
	private Action? _miniStep;

	private void OnMiniStepTick(DispatcherQueueTimer timer)
	{
		timer.Stop();
		var step = _miniStep;
		_miniStep = null;
		if (step is null || App.IsClosing)
		{
			return;
		}

		try
		{
			step();
		}
		catch (Exception ex)
		{
			MiniLog.LogError(ex, "[mini] a step failed");
			Cloak(false);
		}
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

	/// <summary>The window's scale now (physical pixels per epx): Windows' own for the window, which is ahead of XAML's while a DPI change is under way.</summary>
	private double Scale() =>
		_miniHwnd != 0 && GetDpiForWindow(_miniHwnd) is > 0 and var dpi ? dpi / 96.0 : XamlRoot?.RasterizationScale is > 0 and var s ? s : 1;

	private PixelRect Work()
	{
		var w = DisplayArea.GetFromWindowId(App.MainWindow.AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
		return new PixelRect(w.X, w.Y, w.Width, w.Height);
	}

	// ---- the window's own messages: the aspect lock (WM_SIZING), the limits, a drop, the display, the scale and power -------------------

	private const int WM_SIZING = 0x0214;
	private const int WM_GETMINMAXINFO = 0x0024;
	private const int WM_ENTERSIZEMOVE = 0x0231;
	private const int WM_EXITSIZEMOVE = 0x0232;
	private const int WM_DISPLAYCHANGE = 0x007E;
	private const int WM_DPICHANGED = 0x02E0;
	private const int WM_WINDOWPOSCHANGED = 0x0047;
	private const int WM_SETTINGCHANGE = 0x001A;
	private const int WM_POWERBROADCAST = 0x0218;
	private const int SPI_SETWORKAREA = 0x002F;
	private const int PBT_APMRESUMESUSPEND = 0x0007;
	private const int PBT_APMRESUMEAUTOMATIC = 0x0012;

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
			if (!_miniOn)
			{
				return DefSubclassProc(hwnd, message, wParam, lParam);
			}

			switch (message)
			{
				case WM_ENTERSIZEMOVE:
					BeginMiniDrag();
					break;
				case WM_SIZING:
				{
					// the hot path of a drag: no allocation but the rectangle, no call into XAML, no input-stack call (the caption area is set once, at the drop)
					// (read and written in place: Marshal.PtrToStructure boxes the rectangle, one object per message)
					var left = Marshal.ReadInt32(lParam, 0);
					var top = Marshal.ReadInt32(lParam, 4);
					var locked = LockMiniDrag(new PixelRect(left, top, Marshal.ReadInt32(lParam, 8) - left, Marshal.ReadInt32(lParam, 12) - top), (SizingEdge)(int)wParam);
					Marshal.WriteInt32(lParam, 0, locked.X);
					Marshal.WriteInt32(lParam, 4, locked.Y);
					Marshal.WriteInt32(lParam, 8, locked.Right);
					Marshal.WriteInt32(lParam, 12, locked.Bottom);
					return 1;
				}

				case WM_GETMINMAXINFO when _miniGapMeasured:
				{
					var result = DefSubclassProc(hwnd, message, wParam, lParam);
					var limits = MiniPlayerGeometry.WindowLimits(_miniMoving ? _miniDragWork : Work(), _miniMoving ? _miniDragScale : Scale(), _miniMoving ? _miniDragAspect : _miniAspect, _miniGapW, _miniGapH);
					var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
					info.MinTrack = new POINT { X = limits.MinWidth, Y = limits.MinHeight };
					info.MaxTrack = new POINT { X = limits.MaxWidth, Y = limits.MaxHeight };
					Marshal.StructureToPtr(info, lParam, false);
					return result;
				}

				case WM_EXITSIZEMOVE:
					DispatcherQueue.TryEnqueue(EndMiniDrag);
					break;
				case WM_WINDOWPOSCHANGED:
					ScheduleMiniConverge(); // nothing while this code or a drag is changing the window
					break;
				case WM_DISPLAYCHANGE:
					DispatcherQueue.TryEnqueue(() => RefitMiniLater("the display changed", 250));
					break;
				case WM_SETTINGCHANGE when (int)wParam == SPI_SETWORKAREA:
					DispatcherQueue.TryEnqueue(() => RefitMiniLater("the work area changed", 250));
					break;
				case WM_DPICHANGED:
					DispatcherQueue.TryEnqueue(MiniScaleChanged);
					break;
				case WM_POWERBROADCAST when (int)wParam is PBT_APMRESUMESUSPEND or PBT_APMRESUMEAUTOMATIC:
					DispatcherQueue.TryEnqueue(() => RefitMiniLater("back from standby", 1500));
					break;
			}
		}
		catch (Exception ex)
		{
			MiniLog.LogWarning(ex, "[mini] a window message failed");
		}

		return DefSubclassProc(hwnd, message, wParam, lParam);
	}

	// ---- dev builds: the harness's scripted drag and wheel (HarnessPointer.Kind.MiniDrag, MiniWheel) -------------------------------------

	private void RegisterHarnessMini()
	{
		HarnessMini.Drag = (grow, milliseconds) => _ = HarnessMiniDragAsync(grow, milliseconds);
		HarnessMini.Wheel = notches => ViewModel.MpvControls?.SizeMini(notches);
		HarnessMini.Nudge = dx => HarnessMiniNudge(dx);
		HarnessMini.Aspect = aspect => OnMiniAspect(aspect);
	}

	/// <summary>The window moved sideways and dropped, the way a caption drag ends (BeginMiniDrag, the move, EndMiniDrag: the snap, the place kept).</summary>
	private void HarnessMiniNudge(int dx)
	{
		if (!_miniOn || _miniMoving || !_miniGapMeasured)
		{
			return;
		}

		BeginMiniDrag();
		var now = MiniWindowRect();
		ApplyMiniRect(now with { X = now.X + dx });
		EndMiniDrag();
		MiniLog.LogInformation("[harness] mininudge: {Before} -> {After}", now, MiniWindowRect());
	}

	private static void UnregisterHarnessMini()
	{
		HarnessMini.Drag = null;
		HarnessMini.Wheel = null;
		HarnessMini.Nudge = null;
		HarnessMini.Aspect = null;
	}

	/// <summary>
	/// A drag of the bottom-right corner by <paramref name="grow"/> pixels (negative: smaller) over <paramref name="milliseconds"/> at about
	/// 60 messages a second, through the same code the window's messages run (LockMiniDrag, the window put at the rectangle, EndMiniDrag), the
	/// pointer's own off-aspect proposals included. It cannot run the system's modal loop, so what it measures is this process's cost.
	/// Logs "[harness] minidrag: ...": the UI's frame interval (95th percentile, longest) over the drag and how far the window got.
	/// </summary>
	private async Task HarnessMiniDragAsync(int grow, int milliseconds)
	{
		if (!_miniOn || _miniMoving || !_miniGapMeasured)
		{
			MiniLog.LogInformation("[harness] minidrag: not in the mini player");
			return;
		}

		var frames = _harnessFrames = new List<double>();
		var gc0 = GC.CollectionCount(0);
		var gc1 = GC.CollectionCount(1);
		var gc2 = GC.CollectionCount(2);
		Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnHarnessFrame;
		var before = MiniWindowRect();
		BeginMiniDrag();
		var steps = Math.Max(2, milliseconds * 60 / 1000);
		var started = Stopwatch.GetTimestamp();
		for (var i = 1; i <= steps && _miniOn; i++)
		{
			var t = i / (double)steps;
			var ease = t * t * (3 - 2 * t);
			var dx = (int)Math.Round(grow * ease);
			// the pointer's proposal: wider by dx, and a height that does not follow the aspect (the lock makes it follow)
			var proposed = new PixelRect(before.X, before.Y, before.Width + dx, before.Height + (int)(dx * 0.4));
			var locked = LockMiniDrag(proposed, SizingEdge.BottomRight);
			ApplyMiniRect(locked);
			await Task.Delay(1000 / 60 - 1);
		}

		var elapsed = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
		Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnHarnessFrame;
		var intervals = ResizeTimings.Intervals(frames);
		var longestAt = intervals.Count == 0 ? 0 : (int)(frames[intervals.ToList().IndexOf(intervals.Max())] - frames[0]);
		var lastSent = _composition.SizesSent - _miniSizesAtStart;
		var panel = _miniPanelChanges;
		var after = MiniWindowRect();
		var messages = _miniMarks.Count;
		var gcs = $"{GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}";
		EndMiniDrag();
		MiniLog.LogInformation(
			"[harness] minidrag: {Steps} steps in {Elapsed:0} ms, window {Before} -> {After}, UI frames {Frames}, frame interval p50 {P50:0.0} / p95 {P95:0.0} / max {Max:0.0} ms, panel size changes {Panel}, sizes sent to mpv {Sent}, sizing messages {Messages}, GCs gen0/1/2 {Gcs}, longest frame at +{At} ms",
			steps, elapsed, before, after, frames.Count, ResizeTimings.Percentile(intervals, 50), ResizeTimings.Percentile(intervals, 95), intervals.Count == 0 ? 0 : intervals.Max(), panel, lastSent, messages, gcs, longestAt);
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
	private struct MINMAXINFO
	{
		public POINT Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack;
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

	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(nint hwnd);

	[DllImport("user32.dll")]
	private static extern short GetKeyState(int key);

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);

	[DllImport("comctl32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

	[DllImport("comctl32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

	[DllImport("comctl32.dll")]
	private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
