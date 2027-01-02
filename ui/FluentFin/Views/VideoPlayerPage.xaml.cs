using System.ComponentModel;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Mpv;
using FluentFin.Core.ViewModels;
using FluentFin.Mpv;
using FluentFin.Services;
using FluentFin.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace FluentFin.Views;

public sealed partial class VideoPlayerPage : Page
{
	private readonly MpvVideoHost _videoHost = App.GetService<MpvVideoHost>();
	// fluentfin-mpv player controls: the in-process mpv's video, shown in MpvControlsView instead of the window above
	private readonly MpvCompositionVideo _composition = App.GetService<MpvCompositionVideo>();

	// fluentfin-mpv: no navigation pane and no search while this page is open (docs/research/ux-review.md V9)
	private readonly PlayerChromeHold _chrome = new(App.GetService<PlayerChrome>());
	private bool _videoAttached;
	private bool _attachedComposition;
	private bool _mpvFullScreen;

	// fluentfin-mpv: the loading screen's button has the keyboard (GotFocus/LostFocus come after the change that causes them)
	private bool _leaveButtonFocused;

	// Nixie 1.12.2: the loading screen as last shown (its visibility is told on every change of what it depends on)
	private bool _startScreenShown = true;

	/// <summary>This page's frame navigated away from it (the only way the page hears it was left).</summary>
	private bool _navigatedFrom;

	public VideoPlayerViewModel ViewModel { get; } = App.GetService<VideoPlayerViewModel>();

	public VideoPlayerPage()
	{
		InitializeComponent();

		Helpers.ScaleWatch.Attach(this, () =>
		{
			MiniScaleChanged(); // the caption area is kept in physical pixels (1.18); the size is the same width in epx at the new scale (1.21)
		});

		Loaded += OnLoaded;
		Unloaded += OnUnloaded;
		ViewModel.PropertyChanged += OnViewModelPropertyChanged;

		var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
		escape.Invoked += OnEscape;
		KeyboardAccelerators.Add(escape);
		// fluentfin-mpv: the page has no tooltip of its own, so WinUI made one of the accelerator's key and showed a stray
		// "Esc" at the top of the window (the loading screen's Cancel had the focus)
		KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
	}

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		_chrome.NavigatedTo();
		ViewModel.ToggleFullScreen = () => MediaPlayerHost.OnPlayerDoubleTapped(MediaPlayerHost, new Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs());
		ViewModel.SetFullScreen = SetMpvFullScreen;
		ViewModel.SetMini = SetMiniFromControls; // Nixie 1.18
		ViewModel.IsMiniNow = IsMiniOn;
		ViewModel.SetMiniSize = SizeMiniFromControls; // Nixie 1.21
		// the state a running switch is making, also before its presenter change (the cover's frame comes first)
		ViewModel.IsFullScreen = () => _switch.Target;
		ViewModel.FocusVideo = FocusVideo;
		ViewModel.GoBack = GoBack;
		LockPanel.Closed = () =>
		{
			if (!_navigatedFrom && ViewModel.IsMpv)
			{
				FocusVideo(); // 1.26: the keyboard was on the panel
			}
		};
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		_navigatedFrom = true;
		LeaveMiniNow("the page is left"); // Nixie 1.18: the window first, whatever the way out (Back, the end of the queue, a new play)
		_chrome.NavigatedFrom();

		// Seaglass 1.1.3 (PlayerPageLeave): the video first, so a request that waited for a running switch goes at once with
		// nothing to wait for; then the switch ends (its cover goes); then the window is restored and the backend told, before
		// the view model stops (the next page starts from the real state), whatever a switch was doing
		PlayerPageLeave.Run(
			DetachVideo,
			() =>
			{
				EndSwitch();
				StopWaitingForRestore();
			},
			() => _ = ViewModel.LeaveFullScreen());
	}

	private void OnLoaded(object sender, RoutedEventArgs e)
	{
		_chrome.Loaded();
		PartyQuestion.Follow(App.GetService<FluentFin.Core.Social.IWatchParty>(), App.GetService<PlayerChrome>()); // 1.23.12: "Watch it too", asked over this film's top
		if (ViewModel.IsMpv)
		{
			AttachVideo();
		}

		// fluentfin-mpv player controls: when their bars hide, the keyboard comes back to the player from anywhere outside
		// this page (the title bar), not only from the bars
		MpvControlsView.KeyboardHome = MpvRoot;
		MpvControlsView.Covered = ViewModel.IsMpvStartScreenVisible; // 1.12.2 (the review's Minor 3)

		// Seaglass 1.1.3: Escape's auto-repeat, seen wherever the keyboard is in the window (the accelerator is the window's)
		if (XamlRoot?.Content is UIElement root && !ReferenceEquals(root, _keyRoot))
		{
			_keyRoot?.RemoveHandler(PreviewKeyDownEvent, _rootPreviewKeyDown);
			_keyRoot = root;
			root.AddHandler(PreviewKeyDownEvent, _rootPreviewKeyDown, handledEventsToo: true);
		}

		// the loading screen's only control: Enter (its Cancel) or Escape leaves before the start goes on
		if (ViewModel.IsMpvStarting)
		{
			MpvLeaveButton.Focus(FocusState.Programmatic);
		}
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		// 1.7.3 fix round (the close crash): the app is closing (the backend is stopped, the window gone): nothing to give back.
		// Giving the chrome back showed the top bar again in the window's teardown, and its queued layout read XAML, which
		// answered E_UNEXPECTED: out of the dispatcher's callback, 0xc000027b
		if (App.IsClosing)
		{
			return;
		}

		PartyQuestion.Unfollow();
		LeaveMiniNow("the page was removed"); // Nixie 1.18: a sign-out or a server switch takes the page out without navigating from it

		// the video first: a request that waited for the running switch then goes at once, with nothing to wait for
		DetachVideo();

		// never leave the window hidden: the switch ends whether or not it hid it (its timers and handlers go too)
		EndSwitch();
		StopWaitingForRestore();

		_keyRoot?.RemoveHandler(PreviewKeyDownEvent, _rootPreviewKeyDown);
		_keyRoot = null;

		// a sign-out takes the shell away with this page on it: the next shell must start with its pane
		_chrome.Unloaded();

		// fluentfin-mpv: a navigation of the window's root frame (Log out, Switch user) removes the shell with this page on it
		// and tells only the shell: no OnNavigatedFrom here, nor for the view model. Looked at again once layout has settled
		// (a move within the window unloads and loads again); still out of the window then, it was left (docs/BRIDGE.md §6)
		new PlayerPageRemoval(
			navigatedFrom: () => _navigatedFrom,
			isLoaded: () => IsLoaded,
			isMpv: () => ViewModel.IsMpv,
			leave: ViewModel.OnPageRemoved,
			enqueueLowPriority: work => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () => await work()),
			onError: ex => App.GetService<ILogger<VideoPlayerPage>>().LogError(ex, "Leaving the removed player page failed"))
			.OnUnloaded();
	}

	private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (App.IsClosing)
		{
			return; // 1.7.3 fix round (the close crash): the backend's stop changes the view model in the window's teardown
		}

		switch (e.PropertyName)
		{
			case nameof(VideoPlayerViewModel.IsMpv) when ViewModel.IsMpv && IsLoaded:
				AttachVideo();
				break;
			case nameof(VideoPlayerViewModel.IsMpvVideoVisible) when _videoAttached:
				// fluentfin-mpv player controls: FluentFin's own video shows by binding, mpv's window is shown here
				if (!_attachedComposition)
				{
					_videoHost.SetVideoVisible(ViewModel.IsMpvVideoVisible);
				}

				break;
			case nameof(VideoPlayerViewModel.IsMpvStartScreenVisible) when ViewModel.IsMpvStartScreenVisible != _startScreenShown:
				// Nixie 1.12.2: the keyboard moves with the loading screen itself, which (Nixie's controls) stays over the video
				// until the item plays; only on a change, so a state that changes nothing never takes the keyboard back
				_startScreenShown = ViewModel.IsMpvStartScreenVisible;
				// the review's Minor 3: under the loading screen the controls are neither focusable nor in the accessibility tree
				// (Tab, the D-pad and Narrator reached buttons nobody could see); uncovered before the keyboard goes to them
				MpvControlsView.Covered = ViewModel.IsMpvStartScreenVisible;
				if (_videoAttached)
				{
					MoveFocusWithTheStartScreen();
				}

				break;
			case nameof(VideoPlayerViewModel.HasMpvMessage) when ViewModel.HasMpvMessage && ViewModel.IsMpvStartScreenVisible && IsLoaded && !_navigatedFrom:
				// the review's Minor 3: the words of a failed start (or any message on this screen) come with the keyboard on Go
				// back, wherever it was (the screen itself may not have changed: the loading screen became the error's)
				MpvLeaveButton.Focus(FocusState.Programmatic);
				break;
			case nameof(VideoPlayerViewModel.MpvStatusText) when IsLoaded && !string.IsNullOrEmpty(ViewModel.MpvStatusText):
				// fluentfin-mpv: Narrator hears each step without focus moving (WCAG 4.1.3, docs/research/ux-review.md A4)
				FrameworkElementAutomationPeer.FromElement(MpvStepText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
				break;
			case nameof(VideoPlayerViewModel.UsesFluentFinControls) when _videoAttached && ViewModel.UsesFluentFinControls != _attachedComposition:
				// fluentfin-mpv player controls: decided when the page opened; attached before that, so attached again
				DetachVideo();
				AttachVideo();
				break;
			case nameof(VideoPlayerViewModel.MpvControls) when _videoAttached:
				WireFrames(); // 1.26.1: a run's first play attaches before it has its controls; nothing when they are wired already
				break;
		}
	}

	/// <summary>
	/// fluentfin-mpv: the loading screen goes when the video is shown; if its button had the keyboard, the video gets it, as
	/// once the item plays (FocusVideo), instead of nothing. When the screen comes back (an error, a crash) its button gets it.
	/// </summary>
	private void MoveFocusWithTheStartScreen()
	{
		if (!ViewModel.IsMpvStartScreenVisible)
		{
			if (_leaveButtonFocused)
			{
				_leaveButtonFocused = false;
				FocusVideo();
			}
		}
		else if (IsLoaded && !_navigatedFrom)
		{
			MpvLeaveButton.Focus(FocusState.Programmatic);
		}
	}

	private void OnLeaveButtonFocus(object sender, RoutedEventArgs e)
	{
		if (!App.IsClosing) // 1.7.3 fix round (the close crash): the button loses the keyboard in the window's teardown
		{
			_leaveButtonFocused = MpvLeaveButton.FocusState != FocusState.Unfocused;
		}
	}

	private void AttachVideo()
	{
		if (_videoAttached)
		{
			return;
		}

		_attachedComposition = ViewModel.UsesFluentFinControls;
		if (_attachedComposition)
		{
			// fluentfin-mpv player controls: no window over the page; mpv's swap chain in the controls' panel
			_composition.CoreLost += OnCompositionCoreLost;
			_composition.Attach(MpvControlsView.VideoSurface);
		}
		else
		{
			_videoHost.Attach(MpvVideoArea);
			_videoHost.SetVideoVisible(ViewModel.IsMpvVideoVisible);
		}

		_videoAttached = true;
		WireFrames();
	}

	private void DetachVideo()
	{
		if (!_videoAttached)
		{
			return;
		}

		// a player page that replaced this one may already have taken the window (or the video) over
		if (_attachedComposition)
		{
			_composition.CoreLost -= OnCompositionCoreLost;
			_composition.Detach(MpvControlsView.VideoSurface);
		}
		else
		{
			_videoHost.Detach(MpvVideoArea);
		}

		_videoAttached = false;
		UnwireFrames();
		// Seaglass 1.1.3: nothing of the in-process video is on this page any more (a full-screen switch then waits for no layout)
		_attachedComposition = false;
	}

	/// <summary>
	/// Every way into and out of full screen (F, F11, the button, a double click, Escape, mpv's own request, leaving the page)
	/// ends here, so they all switch the same way: one switch at a time (<see cref="FullScreenSwitch"/>), the window hidden
	/// while it changes, the last request winning. Full screen the way MediaPlayerHost.OnPlayerDoubleTapped does it, but to a
	/// given state (mpv asks for one).
	/// </summary>
	private void SetMpvFullScreen(bool fullScreen)
	{
		if (fullScreen && _miniOn)
		{
			LeaveMiniNow("full screen asked"); // Nixie 1.18: the mini player gives way to it
		}

		_mpvFullScreen = fullScreen;
		if (_switch.Request(fullScreen) == FullScreenSwitch.Outcome.Unchanged)
		{
			SetTitleBar(fullScreen);
		}
	}

	private FullScreenSwitch? _switchField;

	private FullScreenSwitch _switch => _switchField ??= new FullScreenSwitch(
		() => App.MainWindow.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen, ApplyFullScreen);

	/// <summary>Seaglass 1.1.3: how a switch hides the window (<c>SEAGLASS_FULLSCREEN</c>: cover, cloak, none).</summary>
	private static readonly FullScreenHide HideMode = FullScreenCloak.FromEnvironment();

	/// <summary>The switches' clock (TickCount64 moves in 15.6 ms steps: some 1.1.2 switches showed at 61-63 ms of a 70 ms minimum).</summary>
	private readonly System.Diagnostics.Stopwatch _switchClock = System.Diagnostics.Stopwatch.StartNew();

	private FullScreenTransition? _transitionField;

	/// <summary>The running switch's rules (<see cref="FullScreenTransition"/>); this page only wires it to the window.</summary>
	private FullScreenTransition _transition => _transitionField ??= new FullScreenTransition(HideMode, () => _switchClock.Elapsed, new FullScreenTransition.Host
	{
		Hide = Hide,
		Unhide = Unhide,
		SetPresenter = SetPresenter,
		PrepareInset = PrepareSubtitleInset,
		Settled = OnSwitchSettled,
		AfterFrame = work => DispatcherQueue.TryEnqueue(() => work()),
		Failed = ex => App.GetService<ILogger<VideoPlayerPage>>().LogError(ex, "Full screen: the presenter change failed"),
		Shown = (elapsed, frames, how) => App.GetService<ILogger<VideoPlayerPage>>().LogInformation(
			"Full screen: the window shows again after {Ms} ms ({Frames} rendered frames, {Hide})", (long)elapsed.TotalMilliseconds, frames,
			how == FullScreenHide.Cover ? "covered" : "cloaked"),
		Minimized = () => IsIconic(WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow)),
		SwitchWhenRestored = SwitchWhenRestored,
	});

	[System.Runtime.InteropServices.DllImport("user32.dll")]
	[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
	private static extern bool IsIconic(nint hwnd);

	/// <summary>A switch that came due while the window was minimized: made once it is restored.</summary>
	private bool? _afterRestore;

	private void SwitchWhenRestored(bool fullScreen)
	{
		App.GetService<ILogger<VideoPlayerPage>>().LogInformation("Full screen {On}: the window is minimized; switching once it is restored", fullScreen);
		_afterRestore = fullScreen;
		App.MainWindow.AppWindow.Changed -= OnWindowChangedWhileMinimized;
		App.MainWindow.AppWindow.Changed += OnWindowChangedWhileMinimized;
	}

	private void OnWindowChangedWhileMinimized(AppWindow sender, AppWindowChangedEventArgs args)
	{
		if (_afterRestore is not { } fullScreen || IsIconic(WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow)))
		{
			return;
		}

		StopWaitingForRestore();
		if (IsLoaded && !_navigatedFrom)
		{
			SetMpvFullScreen(fullScreen);
		}
	}

	private void StopWaitingForRestore()
	{
		_afterRestore = null;
		// Seaglass 1.1.3 integration: the page also unloads while the window closes, when its AppWindow is already gone; an
		// exception here skipped the rest of OnUnloaded (the key handler, the chrome, PlayerPageRemoval) and logged an error
		if (App.MainWindow.AppWindow is { } appWindow)
		{
			appWindow.Changed -= OnWindowChangedWhileMinimized;
		}
	}

	private nint _cloakedHwnd;
	private System.Threading.Timer? _hardLimit;
	private Microsoft.UI.Dispatching.DispatcherQueueTimer? _softLimit;

	/// <summary>The video's height in a window, kept as full screen begins: the subtitle inset going back is for it.</summary>
	private double _windowedVideoHeight;

	private void ApplyFullScreen(bool fullScreen)
	{
		// listening before the presenter changes (a layout may come inside it); a switch that waits for nothing ends inside
		// Apply, and OnSwitchSettled stops listening
		_composition.PanelSizeChanged -= OnSwitchLayout;
		_composition.PanelSizeChanged += OnSwitchLayout;
		Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnSwitchFrame;
		Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnSwitchFrame;
		_transition.Apply(fullScreen, _videoAttached, _attachedComposition);
		if (_transition.IsRunning)
		{
			// the window shows again once the layout and the picture's hold are done, or at the limit (this switch's)
			_softLimitGeneration = _transition.Generation;
			// Nixie 1.23 (the player page leak): the limit's timer holds the page weakly (it kept every page that went full screen)
			_softLimit ??= UiDispatch.WeakTimer(DispatcherQueue, this, "the full-screen switch's limit", static (page, timer) => page.OnSoftLimit(timer, timer));
			_softLimit.Interval = FullScreenReveal.SoftLimit;
			_softLimit.IsRepeating = false;
			_softLimit.Start();
		}
	}

	private void SetPresenter(bool fullScreen)
	{
		var kind = fullScreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped;
		App.GetService<ILogger<VideoPlayerPage>>().LogInformation("Full screen {On}: setting the presenter{Hide}", fullScreen, _transition.Hidden switch
		{
			FullScreenHide.Cover => " (window covered)",
			FullScreenHide.Cloak => " (window cloaked)",
			_ => "",
		});
		App.MainWindow.AppWindow.SetPresenter(kind);
		SetTitleBar(fullScreen);
	}

	/// <summary>Hides the window for the switch: true when it did. Each hide has a limit kept off the UI thread.</summary>
	private bool Hide(FullScreenHide mode)
	{
		switch (mode)
		{
			case FullScreenHide.Cover:
				ShowCover();
				return true;
			case FullScreenHide.Cloak:
				var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
				if (!WindowCloak.Set(hwnd, true))
				{
					return false;
				}

				_cloakedHwnd = hwnd;
				// the window shows by then even with the UI thread stuck (DWM takes the call from any thread); only for this
				// cloak: a late limit of the switch before must not show the next one early (Dispose does not wait for it)
				var generation = _cloakGeneration.Next();
				_hardLimit?.Dispose();
				_hardLimit = new System.Threading.Timer(_ => _cloakGeneration.RunIfCurrent(generation, () => WindowCloak.Set(hwnd, false)),
					null, FullScreenReveal.HardLimit, System.Threading.Timeout.InfiniteTimeSpan);
				return true;
			default:
				return false;
		}
	}

	private readonly HideGeneration _cloakGeneration = new();

	private void Unhide()
	{
		// the running cloak's limit goes stale first: it can no longer act, even if its callback is already running
		_cloakGeneration.Next();
		_hardLimit?.Dispose();
		_hardLimit = null;
		if (_cloakedHwnd != 0)
		{
			WindowCloak.Set(_cloakedHwnd, false);
			_cloakedHwnd = 0;
		}

		HideCover();
	}

	// -- the cover: black over the whole window while it switches (Seaglass 1.1.3) ------------------------------------------

	/// <summary>Larger than any window (DIPs): the window grows under it as it goes full screen.</summary>
	private const double CoverSize = 16384;

	private Microsoft.UI.Xaml.Controls.Primitives.Popup? _cover;
	private Border? _coverFill;

	/// <summary>
	/// A black layer over all of the window's XAML (the title bar row too: a popup is drawn above the page and the shell), so
	/// the screen shows black for the switch instead of what is behind the window (the cloak's flash). Its compositor
	/// animation takes it away at <see cref="FullScreenReveal.HardLimit"/> even if the UI thread never comes back.
	/// </summary>
	private void ShowCover()
	{
		if (_cover is null)
		{
			_coverFill = new Border
			{
				Width = CoverSize,
				Height = CoverSize,
				Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black),
				IsHitTestVisible = false,
			};
			Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(_coverFill, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
			_cover = new Microsoft.UI.Xaml.Controls.Primitives.Popup { Child = _coverFill, IsHitTestVisible = false };
		}

		_cover.XamlRoot = XamlRoot;
		var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_coverFill);
		var compositor = visual.Compositor;
		var linear = compositor.CreateLinearEasingFunction();
		var limit = compositor.CreateScalarKeyFrameAnimation();
		limit.InsertKeyFrame(0f, 1f, linear);
		limit.InsertKeyFrame(0.99f, 1f, linear);
		limit.InsertKeyFrame(1f, 0f, linear);
		limit.Duration = FullScreenReveal.HardLimit;
		visual.Opacity = 1f;
		visual.StartAnimation("Opacity", limit);
		_cover.IsOpen = true;
	}

	private void HideCover()
	{
		if (_cover is { IsOpen: true } cover)
		{
			cover.IsOpen = false;
			if (_coverFill is { } fill)
			{
				var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(fill);
				visual.StopAnimation("Opacity");
				visual.Opacity = 1f;
			}
		}
	}

	// -- when the switch ends -------------------------------------------------------------------------------------------------

	private void OnSwitchLayout() => _transitionField?.Layout();

	private void OnSwitchFrame(object? sender, object e)
	{
		if (!App.IsClosing) // 1.7.3 fix round (the close crash): nothing of the page's in the window's teardown
		{
			_transitionField?.Frame(_composition.IsHolding);
		}
	}

	private int _softLimitGeneration;

	private void OnSoftLimit(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
	{
		if (App.IsClosing)
		{
			return; // 1.7.3 fix round (the close crash)
		}

		if (_transitionField is { } transition && transition.Generation == _softLimitGeneration)
		{
			transition.LimitReached();
		}
	}

	/// <summary>The window shows again and the switch counts as done (a request that waited goes now). Also when the page is left.</summary>
	private void EndSwitch() => _transition.End();

	private void OnSwitchSettled()
	{
		_softLimit?.Stop();
		Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnSwitchFrame;
		_composition.PanelSizeChanged -= OnSwitchLayout;
		_switch.Settled();
	}

	/// <summary>
	/// The subtitles' inset (above the bottom bar) for the height the video is about to have: the display's in full screen,
	/// the one it had in the window going back. Sent before the presenter changes, so they move with the switch, under the
	/// cover, not after the window shows.
	/// </summary>
	private void PrepareSubtitleInset(bool fullScreen)
	{
		double height;
		if (fullScreen)
		{
			_windowedVideoHeight = MpvControlsView.ActualHeight;
			var display = DisplayArea.GetFromWindowId(App.MainWindow.AppWindow.Id, DisplayAreaFallback.Nearest);
			var scale = XamlRoot?.RasterizationScale is > 0 and var s ? s : 1;
			height = display is null ? 0 : display.OuterBounds.Height / scale;
		}
		else
		{
			height = _windowedVideoHeight;
		}

		MpvControlsView.ReportBottomBarFor(height);
	}

	private void SetTitleBar(bool fullScreen)
	{
		var log = App.GetService<ILogger<VideoPlayerPage>>();
		if (App.GetService<ITitleBarViewModel>() is { } titleBar)
		{
			log.LogInformation("Full screen {On}: the title bar {Shown}", fullScreen, fullScreen ? "hides" : "shows");
			titleBar.IsVisible = !fullScreen;
		}

		// fluentfin-mpv: the navigation pane stays hidden in a window too while this page is open (PlayerChrome)
	}

	private UIElement? _keyRoot;
	private KeyEventHandler? _rootPreviewKeyDownField;
	private KeyEventHandler _rootPreviewKeyDown => _rootPreviewKeyDownField ??= OnRootPreviewKeyDown;

	/// <summary>The Escape that is being handled now is the key's auto-repeat (it was already down).</summary>
	private bool _escapeRepeat;

	/// <summary>
	/// Every key in the window, before anything else (the accelerator too). Seaglass 1.1.3: a held Escape repeats, and each
	/// repeat used to be another Escape: out of full screen, then out of the player, stopping the playback. Its repeats are
	/// marked and do nothing (<see cref="FluentFin.Controls.MpvPlayerKeys.IgnoresRepeat"/>). Nixie 1.3.1: the player's one key
	/// router, here at the window's root rather than on the player's own grid, so the keys work whatever has the focus (the
	/// title bar, a button a click or a closing menu left it on, nothing at all), in every theme (MpvPlayerKeys).
	/// </summary>
	private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (ViewModel.LockPanel is { IsOpen: true } && !_navigatedFrom)
		{
			// Nixie 1.26 (Watch together lock): the panel's buttons have the keys; Esc and a gamepad's B are its Not now
			if (e.Key == VirtualKey.Escape)
			{
				e.Handled = true;
				_escapeRepeat = true; // the page's Esc does nothing for this press
				if (!e.KeyStatus.WasKeyDown)
				{
					LockPanel.NotNow();
				}
			}

			return;
		}

		if (e.Key != VirtualKey.Escape)
		{
			if (!_navigatedFrom && PlayerKeyRouter.Listens(ViewModel.UsesFluentFinControls, ViewModel.IsMpvStarting, ViewModel.IsMpvStartScreenVisible))
			{
				// Nixie 1.12.2: the player's keys once its video is shown and the loading screen is not over it (until then the
				// screen's Cancel has them)
				FluentFin.Controls.MpvPlayerKeys.OnPreviewKeyDown(MpvControlsView, !ViewModel.IsMpvStartScreenVisible, e, loading: ViewModel.IsMpvStarting);
			}

			return;
		}

		_escapeRepeat = FluentFin.Controls.MpvPlayerKeys.IgnoresRepeat(e.Key, e.KeyStatus.WasKeyDown);
		if (_escapeRepeat && ViewModel.IsMpv)
		{
			e.Handled = true;
		}
		// Nixie 1.14.5 (BH-1123-m2): also on the loading screen (nothing plays yet) or a screen with its Go back (a failed start, a crash,
		// an error mid-play), whichever controls were chosen: B is the screen's Cancel or Go back there (PlayerEscape.ForPad's
		// CancelStart), as Esc is; it did nothing on them
		else if (e.OriginalKey == VirtualKey.GamepadB && ViewModel.IsMpv && !_navigatedFrom
			&& (StartScreenUp() || (!ViewModel.IsMpvStarting && ViewModel.UsesFluentFinControls))
			&& !(XamlRoot is { } xamlRoot && FluentFin.Controls.MpvPlayerKeys.HasOpenPopup(xamlRoot)))
		{
			// Nixie 1.12.3: a gamepad's B (WinUI's Esc with B as its original key). The page's Esc accelerator does not answer B: it
			// is decided here (OnGamepadB), and the window's own B (Back) never has it in the player. Not while a dialog, menu or
			// flyout is open over the player (the review of wip/1122-window: with F1's sheet open B ended full screen, or left the
			// player under it): B is theirs then, and closes the innermost one, as everywhere else
			e.Handled = true;
			OnGamepadB();
		}
	}

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-M3; until then B only hid the Skip pill, and did not leave full screen): a gamepad's B,
	/// one step per press. The Skip pill with the keyboard on it hides, as Esc does there; then an open panel closes and "Skip this
	/// every episode?" is answered Not now (ClosePanels, as Esc); then PlayerEscape.ForPad: full screen is left (as Esc), the
	/// keyboard comes off the bars and they hide, hidden bars show, and only then B leaves the player, as its Back button does. A
	/// dialog, menu or flyout open over the player takes B first (OnRootPreviewKeyDown leaves it to them).
	/// </summary>
	private async void OnGamepadB()
	{
		try
		{
			var startScreen = StartScreenUp();
			if (!startScreen && MpvControlsView.HideSkipFromKeyboard())
			{
				return;
			}

			if (!startScreen && ViewModel.MpvControls?.ClosePanels() == true)
			{
				return;
			}

			// Nixie 1.13 (qol #2): the countdown to the next episode stops first, as Esc and Keep watching do
			var pad = PlayerEscape.ForPad(_mpvFullScreen || _miniOn, MpvControlsView.KeyboardOnControls, ViewModel.MpvControls?.ControlsVisible == true, !startScreen && CountingDown(), startScreen);
			// Nixie 1.15 (still, the bug hunt's M1): B is the question's Stop once full screen, the countdown and the loading screen are done with
			if (pad is PlayerEscape.PadAction.LeaveControls or PlayerEscape.PadAction.ShowControls or PlayerEscape.PadAction.LeavePlayer && StopStillFromKey("B"))
			{
				return;
			}

			switch (pad)
			{
				case PlayerEscape.PadAction.CancelStart:
					CancelStartFromKey("B");
					break;
				case PlayerEscape.PadAction.StopCountdown:
					await MpvControlsView.StopCountdownFromKey("B");
					break;
				case PlayerEscape.PadAction.LeaveFullScreen:
					if (_miniOn)
					{
						LeaveMiniNow("B");
						break;
					}

					SetMpvFullScreen(false);
					await ViewModel.OnFullScreenChanged(false);
					break;
				case PlayerEscape.PadAction.LeaveControls:
					// the bars go with the keyboard (the review of wip/1122-window: left up, the next B left the player and stopped
					// the video); the next B shows them again before one leaves
					MpvControlsView.KeyboardToPlayer();
					ViewModel.MpvControls?.HideControls();
					break;
				case PlayerEscape.PadAction.ShowControls:
					ViewModel.MpvControls?.NotifyActivity();
					break;
				default:
					App.GetService<ILogger<VideoPlayerPage>>().LogInformation("[input] the gamepad's B leaves the player (the bars shown, the keyboard on the player)");
					ViewModel.MpvControls?.GoBack?.Invoke();
					break;
			}
		}
		catch (Exception ex)
		{
			App.GetService<ILogger<VideoPlayerPage>>().LogWarning(ex, "The gamepad's B failed in the player");
		}
	}

	private async void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		if (!ViewModel.IsMpv)
		{
			return;
		}

		args.Handled = true;
		if (_escapeRepeat)
		{
			// a held Escape: the first press did its job
			return;
		}

		// Nixie 1.14.5 (BH-1123-m2): the loading screen and every screen with its Go back (a failed start, a crash, an error mid-play),
		// where Esc only woke the controls that weren't there; the review of wip/1145-minors, Minor 4: as B, the pill and the panels
		// under that screen are not Esc's
		var startScreen = StartScreenUp();

		// Nixie 1.12.3: with the keyboard on the Skip pill or its X, Esc (and a gamepad's B) hides the pill, as its X does: the
		// innermost thing, the one the keyboard is on
		if (!startScreen && ViewModel.UsesFluentFinControls && MpvControlsView.HideSkipFromKeyboard())
		{
			return;
		}

		// Nixie 1.3.1: a theme's own panel open over the video (Cinematic's tabs panel, opened by a click that left the keyboard
		// on the player) closes first, as a menu does, whatever has the focus
		if (!startScreen && ViewModel.MpvControls?.ClosePanels() == true)
		{
			return;
		}

		var escape = PlayerEscape.For(_mpvFullScreen || _miniOn, startScreen, !startScreen && CountingDown());
		// Nixie 1.15 (still, the bug hunt's M1): with "Still watching?" asking, Esc is its Stop, once nothing else is open to close
		// (the skip pill, a panel, the countdown, full screen above went first)
		if (escape is PlayerEscape.Action.ShowControls && StopStillFromKey("Esc"))
		{
			return;
		}

		switch (escape)
		{
			case PlayerEscape.Action.StopCountdown:
				// Nixie 1.13 (qol #2): Esc is the countdown's Keep watching; the next Esc does what it did
				await MpvControlsView.StopCountdownFromKey("Esc");
				break;
			case PlayerEscape.Action.CancelStart:
				// button review P27: on the loading screen Escape is its Cancel again (nothing plays yet); 1.14.5: its Go back after a failure
				CancelStartFromKey("Esc");
				break;
			case PlayerEscape.Action.LeaveFullScreen:
				if (_miniOn)
				{
					LeaveMiniNow("Esc");
					break;
				}

				SetMpvFullScreen(false);
				await ViewModel.OnFullScreenChanged(false);
				break;
			default:
				// 1.2.0 (the interaction audit, item 1): in a window Escape does nothing to playback, as in every video player;
				// it shows the controls. Back, Alt+Left, the Back key and Mouse 4 leave the player.
				ViewModel.MpvControls?.NotifyActivity();
				break;
		}
	}

	/// <summary>Nixie 1.15 (still): the question is asking and this key (Esc, a gamepad's B) is its Stop. False: not asking, the key goes its usual way.</summary>
	private bool StopStillFromKey(string key)
	{
		if (!ViewModel.UsesFluentFinControls || ViewModel.MpvControls is not { IsStillAsking: true } controls)
		{
			return false;
		}

		App.GetService<ILogger<VideoPlayerPage>>().LogInformation("[input] {Key} answers the still-watching question: Stop", key);
		controls.StopWatching();
		return true;
	}

	/// <summary>
	/// Nixie 1.14.5 (BH-1123-m2): the loading screen is up with its Cancel (a start under way) or its Go back (a start that failed, the
	/// backend's crash, an error that stopped playback; the review of wip/1145-minors, Minor 4: the last two were missed): Esc and a
	/// gamepad's B are that button there. The screen's own rule, which its button's command follows too.
	/// </summary>
	private bool StartScreenUp() => ViewModel.IsMpvStartScreenVisible;

	/// <summary>Nixie 1.14.5 (BH-1123-m2): the loading screen's Cancel or Go back, by a key (its log line names it).</summary>
	private void CancelStartFromKey(string key)
	{
		App.GetService<ILogger<VideoPlayerPage>>().LogInformation("[input] {Key} on the loading screen: its {Button}", key, ViewModel.IsMpvStarting ? "Cancel" : "Go back");
		if (ViewModel.LeaveMpvCommand.CanExecute(null))
		{
			ViewModel.LeaveMpvCommand.Execute(null);
		}
	}

	/// <summary>Nixie 1.13 (qol #2): the countdown to the next episode runs on Nixie's own controls (Esc and B stop it first).</summary>
	private bool CountingDown() => ViewModel.UsesFluentFinControls && ViewModel.MpvControls is { IsCountdownShown: true };

	/// <summary>
	/// Back with the navigation service whose frame this page is on: the shell's, or in the self-test (--mpv-selftest, no
	/// login, no shell) the window's root frame, where the server list is under this page.
	/// </summary>
	private bool GoBack()
	{
		var setup = App.GetKeyedService<INavigationService>(NavigationRegions.InitialSetup);
		return (Frame is { } frame && setup.Frame == frame ? setup : App.GetService<INavigationService>()).GoBack();
	}

	/// <summary>fluentfin-mpv player controls: the keyboard to the player (the controls take it), or to mpv's window.</summary>
	private void FocusVideo()
	{
		if (_attachedComposition)
		{
			MpvControlsView.Focus(FocusState.Programmatic);
		}
		else
		{
			_videoHost.Focus();
		}
	}

	private void OnCompositionCoreLost() => ViewModel.OnMpvCoreLost();

	// fluentfin-mpv: closed by its button: gone in the view model too, so the next notice shows even with the same text
	private void OnMpvNoticeCloseButtonClick(InfoBar sender, object args) => ViewModel.DismissMpvNotice();

	private void OnMpvMessageCloseButtonClick(InfoBar sender, object args) => ViewModel.DismissMpvMessage();

	public Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

	public Visibility CollapsedIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

	public Visibility VisibleIfBoth(bool first, bool second) => first && second ? Visibility.Visible : Visibility.Collapsed;

	public Visibility VisibleIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;

	public InfoBarSeverity SeverityOf(bool isError) => isError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
}
