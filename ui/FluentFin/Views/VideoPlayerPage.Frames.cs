using FluentFin.Core.Mpv;
using FluentFin.Mpv;
using FluentFin.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace FluentFin.Views;

/// <summary>
/// Nixie 1.15: the seek bar's own frames (a second hidden libmpv core, <see cref="MpvFrameReader"/>) wired to the real controls.
/// Off unless "Make previews when the server has none" is on (the controls ask the switch before every frame). Released on
/// minimize and standby, reset when the item changes (the view model), disposed when the player leaves.
/// </summary>
public sealed partial class VideoPlayerPage
{
	private MpvFrameReader? _frameReader;
	private FramePreviews? _frames;
	private bool _framesWired;

	private void WireFrames()
	{
		if (_framesWired || !_attachedComposition || ViewModel.MpvControls is not { FramePreviews: null } controls)
		{
			return;
		}

		var log = App.GetService<ILogger<VideoPlayerPage>>();
		_frameReader = new MpvFrameReader(log, () => _composition.WithCore(MpvFrameReader.SourceFrom));
		_frames = new FramePreviews(_frameReader, controls.FrameContextNow, log);
		controls.PlayingStreamAddress = () => _composition.WithCore(MpvFrameReader.PathOf);
		controls.FramePreviews = _frames;
		_framesWired = true;
		_framesPower = PowerEvents.Listen(OnFramesPowerModeChanged);
		App.MainWindow.AppWindow.Changed += OnFramesWindowChanged;
	}

	private void UnwireFrames()
	{
		if (!_framesWired)
		{
			return;
		}

		_framesWired = false;
		PowerEvents.Stop(_framesPower);
		_framesPower = null;
		App.MainWindow.AppWindow.Changed -= OnFramesWindowChanged;
		if (ViewModel.MpvControls is { } controls && ReferenceEquals(controls.FramePreviews, _frames))
		{
			controls.FramePreviews = null;
			controls.PlayingStreamAddress = null;
		}

		_frames?.Dispose();
		_frameReader?.Dispose();
		_frames = null;
		_frameReader = null;
	}

	// 1.23.2: through PowerEvents (subscribed on this thread it was never called on a real standby); the delegate to end it with
	private PowerModeChangedEventHandler? _framesPower;

	/// <summary>On SystemEvents' thread: the frames are the controls', so letting them go is posted to this page's thread.</summary>
	private void OnFramesPowerModeChanged(PowerModes mode)
	{
		if (mode == PowerModes.Suspend)
		{
			DispatcherQueue.TryEnqueue(() => ViewModel.MpvControls?.ReleaseFrames());
		}
	}

	private void OnFramesWindowChanged(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
	{
		if (IsIconic(WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow)))
		{
			ViewModel.MpvControls?.ReleaseFrames();
		}
	}
}
