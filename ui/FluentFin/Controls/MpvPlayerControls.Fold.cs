using FluentFin.Core.Mpv;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentFin.Controls;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M2 and W-M3): the bottom bar folds into its More (...) menu as the window narrows
/// (<see cref="PlayerBarFold"/>), and a gamepad moves along the bars (<see cref="PlayerKeyRouter.BarPad"/>).
/// </summary>
public sealed partial class MpvPlayerControls
{
	public static readonly DependencyProperty FoldMaskProperty = DependencyProperty.Register(
		nameof(FoldMask), typeof(int), typeof(MpvPlayerControls), new PropertyMetadata(0));

	/// <summary>What is in the More menu now (<see cref="BarFold"/>, as an int for x:Bind); each foldable button's Visibility reads it.</summary>
	public int FoldMask
	{
		get => (int)GetValue(FoldMaskProperty);
		set => SetValue(FoldMaskProperty, value);
	}

	/// <summary>A foldable button: shown unless <paramref name="part"/> is folded.</summary>
	public Visibility Unfolded(int mask, int part) => (mask & part) == 0 ? Visibility.Visible : Visibility.Collapsed;

	/// <summary>A foldable button that also shows only when <paramref name="shown"/> (Previous and Next with a queue, Stats when Settings says).</summary>
	public Visibility ShownUnfolded(bool shown, int mask, int part) => shown && (mask & part) == 0 ? Visibility.Visible : Visibility.Collapsed;

	/// <summary>The parts' widths as last drawn (a folded button draws nothing), with their margins.</summary>
	private readonly Dictionary<BarFold, double> _partWidths = [];

	/// <summary>The seek row's times and the left group, as last drawn (a hidden bar draws nothing).</summary>
	private double _timesWidth, _leftWidth = PlayerBarFold.Button;

	/// <summary>The theme's margin and padding of the bottom bar while it is narrowed (null: not narrowed, the theme's own show).</summary>
	private Thickness? _themeMargin, _themePadding;

	private bool _foldQueued, _foldHooked;

	/// <summary>The bar narrowed by a fold keeps at most this much of a theme's margin (Drive-in's console) on each side.</summary>
	private const double NarrowMargin = 8;

	private void HookFold()
	{
		if (_foldHooked)
		{
			return;
		}

		_foldHooked = true;
		Root.SizeChanged += (_, _) => QueueFold();
		// the review of wip/1122-window: a part's own width changes with no resize too (the clock passing 1:00:00, Drive-in's tubes
		// with it; a label; the volume's readout): the times' cells, the left group and each foldable button
		foreach (var part in FoldParts)
		{
			PartButton(part).SizeChanged += OnFoldPartSizeChanged;
		}

		// (by name: an element's Parent is still null in the constructor, so a hook through it is never made)
		LeftGroup.SizeChanged += OnFoldPartSizeChanged;
		ElapsedCell.SizeChanged += OnFoldPartSizeChanged;
		RemainingCell.SizeChanged += OnFoldPartSizeChanged;
		// a theme switch restyles the bar: its own sides again, then the fold for them
		BottomBar.RegisterPropertyChangedCallback(StyleProperty, (_, _) =>
		{
			if (_themeMargin is not null)
			{
				_themeMargin = null;
				_themePadding = null;
				BottomBar.ClearValue(MarginProperty);
				BottomBar.ClearValue(Grid.PaddingProperty);
			}

			QueueFold();
		});
	}

	/// <summary>The parts that fold, in the bar's order of measure.</summary>
	private static readonly BarFold[] FoldParts = [BarFold.SkipParts, BarFold.Chapters, BarFold.Speed, BarFold.Quality, BarFold.Tracks, BarFold.Previous, BarFold.Next, BarFold.Stats, BarFold.SkipBack, BarFold.SkipForward];

	/// <summary>
	/// A part of the bar drew wider or narrower: the fold again. Not for a pixel or two (a proportional digit as the clock runs: a
	/// fold each second for nothing); a character more or less is several.
	/// </summary>
	private void OnFoldPartSizeChanged(object sender, SizeChangedEventArgs e)
	{
		if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) >= FoldWidthStep)
		{
			QueueFold();
		}
	}

	/// <summary>The least change in a part's width that folds the bar again (<see cref="OnFoldPartSizeChanged"/>).</summary>
	internal const double FoldWidthStep = 3;

	/// <summary>Once, after the layout that is coming (a size, the bars showing, a theme): many changes, one fold.</summary>
	private void QueueFold()
	{
		if (_foldQueued || App.IsClosing)
		{
			return;
		}

		_foldQueued = true;
		DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
		{
			_foldQueued = false;
			Fold();
		});
	}

	private BarPlan? _logged;

	/// <summary>The bar laid out for the player's width now (<see cref="PlayerBarFold.Plan"/>).</summary>
	private void Fold()
	{
		if (App.IsClosing || Root.ActualWidth <= 0)
		{
			return;
		}

		RememberWidths();
		var themeMargin = _themeMargin ?? BottomBar.Margin;
		var themePadding = _themePadding ?? BottomBar.Padding;
		var border = BottomBar.BorderThickness;
		var themeInset = Math.Max(themeMargin.Left + border.Left + themePadding.Left, themeMargin.Right + border.Right + themePadding.Right);
		var showsNext = Controls?.ShowsNext == true;
		var bar = new BarMeasure
		{
			Width = Root.ActualWidth,
			ThemeInset = themeInset,
			Times = _timesWidth,
			Left = _leftWidth,
			Stats = Controls?.ShowStatsButton == true ? PartWidth(BarFold.Stats) : 0,
			Right = [.. PlayerBarFold.RightOrder.Select(PartWidth)],
			// Nixie 1.18: the mini player's button beside it (0 while it is not offered)
			FullScreen = Math.Max(PlayerBarFold.Button, FullScreenButton.DesiredSize.Width)
				+ (MiniButton.Visibility == Visibility.Visible ? Math.Max(PlayerBarFold.Button, MiniButton.DesiredSize.Width) : 0),
			PlayPause = Math.Max(60, PlayPauseButton.DesiredSize.Width),
			SkipBack = PartWidth(BarFold.SkipBack),
			SkipForward = PartWidth(BarFold.SkipForward),
			Previous = showsNext ? PartWidth(BarFold.Previous) : 0,
			Next = showsNext ? PartWidth(BarFold.Next) : 0,
		};

		var plan = PlayerBarFold.Plan(bar);
		var narrowed = Narrow(plan.Inset < themeInset - 0.5, themeMargin, themePadding, border, plan.Inset);
		PlaceTimes(plan.TimesAbove);
		if (FoldMask != (int)plan.Folded)
		{
			FoldMask = (int)plan.Folded;
		}

		var more = PlayerBarFold.HasMore(plan.Folded, showsNext, bar.Stats > 0);
		MoreButton.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
		if (!more && MoreMenu.IsOpen)
		{
			MoreMenu.Hide();
		}

		if (narrowed)
		{
			PlaceSkipButton();
		}

		if (plan != _logged)
		{
			_logged = plan;
			App.GetService<ILogger<MpvPlayerControls>>().LogInformation("[player] the bar at {Width:0} wide: {Folded} in More, sides {Inset:0}, the times {Times}", bar.Width,
				plan.Folded == BarFold.None ? "nothing" : plan.Folded.ToString(), plan.Inset, plan.TimesAbove ? "above the seek bar" : "beside it");
		}
	}

	/// <summary>
	/// The times beside the seek bar, or (<paramref name="above"/>: the bar too narrow, Drive-in's tubes at 500 px left it 100 px) on
	/// a row above it, at its two ends, the seek bar across the bar under them.
	/// </summary>
	private void PlaceTimes(bool above)
	{
		// every fold, not only on a change: a theme switched meanwhile lays its own parts in the seek bar's cell (Drive-in's tube)
		if (above && SeekRow.RowDefinitions.Count == 0)
		{
			SeekRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			SeekRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			SeekRow.RowSpacing = 2;
		}

		// the seek bar and whatever a theme laid in its cell with it (Drive-in's neon tube), never the times' cells
		foreach (var child in SeekRow.Children.OfType<FrameworkElement>())
		{
			if (ReferenceEquals(child, ElapsedCell) || ReferenceEquals(child, RemainingCell))
			{
				continue;
			}

			Grid.SetRow(child, above ? 1 : 0);
			Grid.SetColumn(child, above ? 0 : 1);
			Grid.SetColumnSpan(child, above ? 3 : 1);
		}

		if (!above && SeekRow.RowDefinitions.Count > 0)
		{
			SeekRow.RowDefinitions.Clear();
			SeekRow.RowSpacing = 0;
		}
	}

	/// <summary>The theme's wide sides narrowed (or given back); true when they changed.</summary>
	private bool Narrow(bool narrow, Thickness themeMargin, Thickness themePadding, Thickness border, double inset)
	{
		if (!narrow)
		{
			if (_themeMargin is null)
			{
				return false;
			}

			_themeMargin = null;
			_themePadding = null;
			BottomBar.ClearValue(MarginProperty);
			BottomBar.ClearValue(Grid.PaddingProperty);
			return true;
		}

		_themeMargin ??= themeMargin;
		_themePadding ??= themePadding;
		var margin = new Thickness(Math.Min(themeMargin.Left, NarrowMargin), themeMargin.Top, Math.Min(themeMargin.Right, NarrowMargin), themeMargin.Bottom);
		var padding = new Thickness(
			Math.Min(themePadding.Left, Math.Max(4, inset - margin.Left - border.Left)),
			themePadding.Top,
			Math.Min(themePadding.Right, Math.Max(4, inset - margin.Right - border.Right)),
			themePadding.Bottom);
		if (BottomBar.Margin == margin && BottomBar.Padding == padding)
		{
			return false;
		}

		BottomBar.Margin = margin;
		BottomBar.Padding = padding;
		return true;
	}

	private double PartWidth(BarFold part) => _partWidths.TryGetValue(part, out var width) && width > 0 ? width : PlayerBarFold.Button;

	private FrameworkElement PartButton(BarFold part) => part switch
	{
		BarFold.SkipParts => SkipPartsButton,
		BarFold.Chapters => ChaptersButton,
		BarFold.Speed => SpeedButton,
		BarFold.Quality => QualityButton,
		BarFold.Tracks => TracksButton,
		BarFold.Previous => PreviousButton,
		BarFold.Next => NextButton,
		BarFold.Stats => StatsButton,
		BarFold.SkipBack => SkipBackButton,
		_ => SkipForwardButton,
	};

	/// <summary>What is drawn now, kept for when it is not (a folded button, a hidden bar).</summary>
	private void RememberWidths()
	{
		if (BottomBar.Visibility != Visibility.Visible || BottomBar.ActualHeight <= 0)
		{
			return;
		}

		foreach (var part in FoldParts)
		{
			var button = PartButton(part);
			if (button.Visibility == Visibility.Visible && button.DesiredSize.Width > 0)
			{
				_partWidths[part] = button.DesiredSize.Width;
			}
		}

		// the times' cells (a theme's counters are drawn in them: Drive-in's tubes)
		var times = ElapsedCell.DesiredSize.Width;
		times += RemainingCell.DesiredSize.Width;
		if (times > 0)
		{
			_timesWidth = times;
		}

		// the left group without the stats button (Fold adds it when it shows): the volume and a theme's readout beside it
		var shown = LeftGroup.Children.OfType<FrameworkElement>().Where(c => !ReferenceEquals(c, StatsButton) && c.Visibility == Visibility.Visible && c.DesiredSize.Width > 0).ToList();
		if (shown.Count > 0)
		{
			_leftWidth = shown.Sum(c => c.DesiredSize.Width) + (LeftGroup.Spacing * (shown.Count - 1));
		}
	}

	// -- the More menu ------------------------------------------------------------------------------------------------------

	/// <summary>The folded buttons as its items, in the bar's order, each doing what its button does.</summary>
	private void OnMoreMenuOpening(object? sender, object e)
	{
		MoreMenu.Items.Clear();
		if (Controls is not { } controls)
		{
			return;
		}

		var fold = (BarFold)FoldMask;
		void Add(string text, string glyph, bool enabled, Action act, string? keys = null)
		{
			var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
			if (keys is not null)
			{
				item.KeyboardAcceleratorTextOverride = keys;
			}

			// after the menu has closed: a menu or sheet an item opens takes More's place
			item.Click += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => act());
			MoreMenu.Items.Add(item);
		}

		if (fold.HasFlag(BarFold.Previous) && controls.ShowsNext)
		{
			Add(controls.PreviousName, "\uE892", controls.CanPrevious, () => _ = Controls?.Previous(), "Shift+P");
		}

		if (fold.HasFlag(BarFold.SkipBack))
		{
			Add("Back 10 seconds", "\uED3C", true, () => _ = Controls?.SeekBy(-MpvControlsViewModel.SkipBackSeconds), "J");
		}

		if (fold.HasFlag(BarFold.SkipForward))
		{
			Add("Forward 10 seconds", "\uE72C", true, () => _ = Controls?.SeekBy(MpvControlsViewModel.ForwardButtonSeconds), "L");
		}

		if (fold.HasFlag(BarFold.Next) && controls.ShowsNext)
		{
			Add(controls.NextButtonName, "\uE893", controls.CanNext, () => _ = Controls?.Next(), "Shift+N");
		}

		if (fold.HasFlag(BarFold.SkipParts))
		{
			Add("Skip a part every episode", "\uE8C6", controls.CanMarkSkipPart, () => Controls?.OpenSkipSheet(), "Shift+S");
		}

		if (fold.HasFlag(BarFold.Chapters))
		{
			Add("Chapters", "\uE8FD", ChaptersButton.IsEnabled, () => ChaptersMenu.ShowAt(MoreButton));
		}

		if (fold.HasFlag(BarFold.Speed))
		{
			Add($"Speed {controls.SpeedText}", "\uEC4A", true, () => SpeedMenu.ShowAt(MoreButton), "[ ]");
		}

		if (fold.HasFlag(BarFold.Quality))
		{
			Add("Quality", "\uE713", QualityButton.IsEnabled, () => QualityMenu.ShowAt(MoreButton));
		}

		if (fold.HasFlag(BarFold.Tracks))
		{
			Add("Audio and subtitles", "\uE8BD", controls.HasTrackChoice, () =>
			{
				if (_themeTracks is { } open)
				{
					open();
				}
				else
				{
					TracksMenu.ShowAt(MoreButton);
				}
			});
		}

		if (fold.HasFlag(BarFold.Stats) && controls.ShowStatsButton)
		{
			Add(controls.StatsButtonName, "\uE9D9", true, () => Controls?.ToggleStats(), "I");
		}

		// Nixie 1.19 (social, Watch together, Beta): in the menu while it is there; the W key opens it with or without
		Add(Core.Social.WatchTogetherViewModel.Title, "\uE716", true, () => _ = Core.Social.WatchTogetherViewModel.ShowScreen?.Invoke(), "W");
	}

	/// <summary>Where a button's menu or sheet opens: on the button, or on More while it is folded.</summary>
	private FrameworkElement AnchorFor(FrameworkElement button) => button.Visibility == Visibility.Visible ? button : MoreButton;

	/// <summary>The More menu's items as last built (the tests and the harness read them).</summary>
	internal MenuFlyout MoreItems => MoreMenu;

	// -- a gamepad on the bars (W-M3) ---------------------------------------------------------------------------------------

	/// <summary>
	/// Nixie 1.12.3: a gamepad's press on the bars, after the prompts' rule (<see cref="PlayerKeyRouter.BarPad"/>): from the player the
	/// bars show and the keyboard goes onto Play/Pause; on a control of the bars the D-pad moves to the nearest one that way, inside the
	/// player only (never out to the title bar); A on a button is the button's own (<see cref="BarPadAction.ToElement"/>: the page lets
	/// it through). A button outside the player (the title bar's, in a window) is not the bars': the router has the press as before.
	/// </summary>
	public BarPadAction MoveOnBarsByPad(int originalKey, PlayerFocus focus)
	{
		if (Controls is not { } controls || XamlRoot is null)
		{
			return BarPadAction.None;
		}

		var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
		if (focus is PlayerFocus.Button or PlayerFocus.SeekBar && (focused is null || !IsWithin(focused, Root)))
		{
			return BarPadAction.None;
		}

		var move = PlayerKeyRouter.BarPad(originalKey, focus);
		switch (move.Action)
		{
			case BarPadAction.ToBar:
				controls.NotifyActivity();
				// after the layout that shows the bars
				DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
				{
					if (PlayPauseButton.IsLoaded && Controls is { ControlsVisible: true })
					{
						PlayPauseButton.Focus(FocusState.Keyboard);
					}
				});
				break;
			case BarPadAction.Move:
				controls.NotifyActivity();
				var direction = move.Direction switch
				{
					PadDirection.Up => FocusNavigationDirection.Up,
					PadDirection.Down => FocusNavigationDirection.Down,
					PadDirection.Left => FocusNavigationDirection.Left,
					_ => FocusNavigationDirection.Right,
				};
				// none that way: the keyboard stays (the press is still handled: no seek, no volume)
				_ = FocusManager.TryMoveFocus(direction, new FindNextElementOptions
				{
					SearchRoot = Root,
					XYFocusNavigationStrategyOverride = XYFocusNavigationStrategyOverride.Projection,
				});
				break;
		}

		return move.Action;
	}

	/// <summary>Nixie 1.12.3: the keyboard is on one of the player's own controls (its bars, a prompt, the card), not on the player itself.</summary>
	public bool KeyboardOnControls =>
		XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is Control focused && IsWithin(focused, Root);

	/// <summary>Nixie 1.12.3: the keyboard back onto the player (a gamepad's B off the bars; the page hides the bars with it).</summary>
	public void KeyboardToPlayer() => Focus(FocusState.Programmatic);
}
