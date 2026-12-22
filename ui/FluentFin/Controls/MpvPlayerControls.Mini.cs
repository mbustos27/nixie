using FluentFin.Core.Mpv;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.18: the mini player's face. The window is the mini player (the page's presenter change), so the full bars, the pills and
/// the panels give way to <c>MiniBar</c>: Play/Pause, a seek slider, Back to full and Close. The same in every theme (a 480 x 270
/// window has no room for a theme's console); the keys, Esc and P stay the player's.
/// </summary>
public sealed partial class MpvPlayerControls
{
	private bool _miniSetting;
	private bool _miniPointerOver;
	private bool _miniFocusWithin;
	private bool _miniSeekPressed;

	/// <summary>The parts that leave the picture while it is the mini player (their own Visibility rules keep running; this puts them out again).</summary>
	private UIElement[] MiniHidden => [SkipSuggestionCard, PillRow, VolumeIndicator, ToastIndicator, StatsPanel, SubtitleTools, HoverTime];

	private void InitMini()
	{
		Root.AddHandler(PointerEnteredEvent, new PointerEventHandler((_, _) => { _miniPointerOver = true; ShowMiniBar(); }), handledEventsToo: true);
		Root.AddHandler(PointerExitedEvent, new PointerEventHandler((_, _) => { _miniPointerOver = false; ShowMiniBar(); }), handledEventsToo: true);
		MiniBar.GotFocus += (_, _) => { _miniFocusWithin = true; ShowMiniBar(); };
		MiniBar.LostFocus += (_, _) => { _miniFocusWithin = false; ShowMiniBar(); };
		MiniBar.Tapped += (_, e) => e.Handled = true;
		MiniBar.DoubleTapped += (_, e) => e.Handled = true;
		// Ctrl and the wheel resize the mini player from anywhere over it (the bar included); the plain wheel stays the bar's own
		MiniBar.PointerWheelChanged += (_, e) =>
		{
			e.Handled = true;
			if (Controls is { IsMini: true } c && e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control))
			{
				MiniWheel(c, e.GetCurrentPoint(this).Properties.MouseWheelDelta);
			}
		};
		MiniBar.SizeChanged += (_, _) => ApplyMiniLayout();
		MiniSeek.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _miniSeekPressed = true), handledEventsToo: true);
		MiniSeek.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndMiniScrub()), handledEventsToo: true);
		MiniSeek.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndMiniScrub()), handledEventsToo: true);
	}

	public Visibility VisibleFull(bool controlsVisible, bool mini) => controlsVisible && !mini ? Visibility.Visible : Visibility.Collapsed;

	private void OnMiniClick(object sender, RoutedEventArgs e) => Controls?.ToggleMini();

	/// <summary>The size button: the next size (Small, Medium, Large, the last dragged to).</summary>
	private void OnMiniSizeClick(object sender, RoutedEventArgs e) => Controls?.SizeMini(0);

	private int _miniWheelRemainder;

	/// <summary>Ctrl and the wheel over the mini player: a step bigger (wheel up) or smaller per notch; a finer wheel adds up to a notch first.</summary>
	internal void MiniWheel(MpvControlsViewModel controls, int delta)
	{
		_miniWheelRemainder += delta;
		var notches = _miniWheelRemainder / 120;
		if (notches != 0)
		{
			_miniWheelRemainder -= notches * 120;
			controls.SizeMini(notches);
		}
	}

	private MiniBarLayout? _miniLayout;

	/// <summary>
	/// What fits the bar at its width, in fixed steps (the seek slider from 300 epx, the time from 440): the pieces that do not fit are
	/// gone, never clipped, and the four buttons (Play, Size, Back to full, Close) always stay. Only a change across a step touches the layout.
	/// </summary>
	private void ApplyMiniLayout()
	{
		if (Controls is not { IsMini: true })
		{
			return;
		}

		var layout = MiniBarLayout.For(MiniBar.ActualWidth);
		if (_miniLayout == layout)
		{
			return;
		}

		_miniLayout = layout;
		MiniSeek.Visibility = layout.ShowSeek ? Visibility.Visible : Visibility.Collapsed;
		MiniTime.Visibility = layout.ShowTime ? Visibility.Visible : Visibility.Collapsed;
		ShowMiniTime();
	}

	/// <summary>The elapsed and total time ("12:34 / 45:00") while the bar is wide enough for it.</summary>
	private void ShowMiniTime()
	{
		if (Controls is { IsMini: true } c && MiniTime.Visibility == Visibility.Visible)
		{
			var text = $"{MpvControlsViewModel.FormatTime(TimeSpan.FromTicks(Math.Max(0, c.PositionTicks)))} / {MpvControlsViewModel.FormatTime(TimeSpan.FromTicks(Math.Max(0, c.DurationTicks)))}";
			if (MiniTime.Text != text)
			{
				MiniTime.Text = text;
			}
		}
	}

	/// <summary>Close: the player is left (the page puts the window back first, and the usual Back stops playback: one Stopped).</summary>
	private void OnMiniCloseClick(object sender, RoutedEventArgs e) => Controls?.GoBack?.Invoke();

	private void OnMiniSeekChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
	{
		if (_miniSetting || Controls is not { } controls)
		{
			return;
		}

		var ticks = TimeSpan.FromSeconds(e.NewValue).Ticks;
		if (_miniSeekPressed)
		{
			controls.Scrub(ticks);
		}
		else
		{
			_ = controls.SeekTo(ticks);
		}
	}

	private void EndMiniScrub()
	{
		if (_miniSeekPressed)
		{
			_miniSeekPressed = false;
			_ = Controls?.SeekTo(TimeSpan.FromSeconds(MiniSeek.Value).Ticks);
		}
	}

	/// <summary>The view model changed: the mini bar's state, and the parts kept out while it is on.</summary>
	private void MiniPropertyChanged(string? name)
	{
		if (Controls is not { } c)
		{
			return;
		}

		if (name is nameof(MpvControlsViewModel.PositionTicks) or nameof(MpvControlsViewModel.DurationTicks) or nameof(MpvControlsViewModel.IsMini))
		{
			if (c.IsMini && !_miniSeekPressed)
			{
				_miniSetting = true;
				MiniSeek.Maximum = Math.Max(1, Seconds(c.DurationTicks));
				MiniSeek.Value = Math.Min(MiniSeek.Maximum, Seconds(c.PositionTicks));
				_miniSetting = false;
				ShowMiniTime();
			}
		}

		if (name == nameof(MpvControlsViewModel.IsMini) && !c.IsMini)
		{
			_miniLayout = null; // the next time in starts from nothing shown
		}

		if (name == nameof(MpvControlsViewModel.IsMini) && c.IsMini)
		{
			DispatcherQueue.TryEnqueue(ApplyMiniLayout);
		}

		if (name == nameof(MpvControlsViewModel.MiniSizeText) && c.IsMini && c.MiniSizeText.Length > 0)
		{
			Announce(c.MiniSizeText, "NixieMiniSize");
			ToolTipService.SetToolTip(MiniSizeButton, $"{c.MiniSizeText} (T)");
		}

		if (name is nameof(MpvControlsViewModel.IsMini) or nameof(MpvControlsViewModel.IsPaused))
		{
			ShowMiniBar();
		}

		if (name is nameof(MpvControlsViewModel.MiniOffered))
		{
			QueueFold();
		}

		// the "Still watching?" prompt (it paused the video) has no room in 480 x 270 and sits in the hidden pill row: the window
		// goes back to full, where it asks
		if (name is nameof(MpvControlsViewModel.IsStillPromptVisible) && c.IsMini && c.IsStillPromptVisible)
		{
			c.ToggleMini();
		}

		if (c.IsMini)
		{
			// their own bindings run in this same notification: put them out once those are done
			DispatcherQueue.TryEnqueue(KeepMiniHidden);
		}
		else if (name == nameof(MpvControlsViewModel.IsMini))
		{
			foreach (var part in MiniHidden)
			{
				part.ClearValue(VisibilityProperty);
			}

			Bindings.Update();
			// 1.20.1: these two have no binding to put them back: cleared, the stats panel and an empty time box stood over the video
			StatsPanel.Visibility = c.IsStatsOpen ? Visibility.Visible : Visibility.Collapsed;
			SubtitleTools.Visibility = c.IsSubtitleToolsOpen ? Visibility.Visible : Visibility.Collapsed; // 1.21
			HoverTime.Visibility = Visibility.Collapsed;
			QueueFold();
		}
	}

	private void KeepMiniHidden()
	{
		if (Controls is not { IsMini: true })
		{
			return;
		}

		foreach (var part in MiniHidden)
		{
			if (part.Visibility != Visibility.Collapsed)
			{
				part.Visibility = Visibility.Collapsed;
			}
		}
	}

	/// <summary>The bar shows while paused, with the pointer over the window or the keyboard in it; otherwise the picture is clear.</summary>
	private void ShowMiniBar()
	{
		if (Controls is not { } c)
		{
			return;
		}

		var show = c.IsMini && (c.IsPaused || _miniPointerOver || _miniFocusWithin);
		// Visible but clear while playing (a collapsed bar cannot take the keyboard: Tab from the picture reaches Back to full and Close,
		// and the focus then shows it); not hit-testable while clear, so a click on the picture is still the picture's
		MiniBar.Visibility = c.IsMini ? Visibility.Visible : Visibility.Collapsed;
		MiniBar.Opacity = show ? 1 : 0;
		MiniBar.IsHitTestVisible = show;
		if (c.IsMini)
		{
			KeepMiniHidden();
		}
	}

	/// <summary>The mini player's face for a harness or a test: what shows now.</summary>
	internal bool MiniBarShown => MiniBar.Visibility == Visibility.Visible && MiniBar.Opacity > 0;
}
