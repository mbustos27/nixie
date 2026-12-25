using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Themes.Editorial.Controls;

/// <summary>Editorial's Seasons panel (see EditorialSeasonsPanel.xaml).</summary>
public sealed partial class EditorialSeasonsPanel : UserControl
{
	public static readonly DependencyProperty SeasonsProperty =
		DependencyProperty.Register(nameof(Seasons), typeof(IReadOnlyList<EditorialSeasonLine>), typeof(EditorialSeasonsPanel), new PropertyMetadata(null, (d, _) => ((EditorialSeasonsPanel)d).Show()));

	public static readonly DependencyProperty WatchedProperty =
		DependencyProperty.Register(nameof(Watched), typeof(string), typeof(EditorialSeasonsPanel), new PropertyMetadata("", (d, e) => ((EditorialSeasonsPanel)d).WatchedText.Text = e.NewValue as string ?? ""));

	public EditorialSeasonsPanel()
	{
		InitializeComponent();
		Loaded += (_, _) => FitLines(); // 1.23.6 (ED-2): opened on the season shown
		Lines.KeyDown += Lines_KeyDown;
	}

	public IReadOnlyList<EditorialSeasonLine>? Seasons
	{
		get => GetValue(SeasonsProperty) as IReadOnlyList<EditorialSeasonLine>;
		set => SetValue(SeasonsProperty, value);
	}

	/// <summary>"2 of 24 watched".</summary>
	public string Watched
	{
		get => (string)GetValue(WatchedProperty);
		set => SetValue(WatchedProperty, value);
	}

	/// <summary>A season was picked (a click, Enter or Narrator's Select).</summary>
	public event EventHandler<BaseItemDto>? SeasonPicked;

	/// <summary>The picked line's tab, for the keyboard (the page puts it there after a pick).</summary>
	internal EditorialTabButton? SelectedTab => Lines.Children.OfType<EditorialTabButton>().FirstOrDefault(t => t.IsSelected);

	/// <summary>The lines again: the same seasons keep their tabs (and the keyboard on them), only their state changes.</summary>
	private void Show()
	{
		var lines = Seasons ?? [];
		var tabs = Lines.Children.OfType<EditorialTabButton>().ToList();
		var same = tabs.Count == lines.Count && tabs.Zip(lines).All(x => x.First.Content is EditorialSeasonLine old && old.Season.Id == x.Second.Season.Id);
		if (!same)
		{
			Lines.Children.Clear();
			tabs.Clear();
			foreach (var _ in lines)
			{
				var tab = new EditorialTabButton
				{
					Style = (Style)Resources["SeasonLineStyle"],
					ContentTemplate = (DataTemplate)Resources["SeasonLineTemplate"],
				};
				tab.Click += (sender, _) =>
				{
					if (((EditorialTabButton)sender).Content is EditorialSeasonLine line)
					{
						SeasonPicked?.Invoke(this, line.Season);
					}
				};
				Lines.Children.Add(tab);
				tabs.Add(tab);
			}
		}

		for (var i = 0; i < lines.Count; i++)
		{
			tabs[i].Content = lines[i];
			tabs[i].IsSelected = lines[i].IsCurrent;
			// Nixie 1.13 (qol #8): the season's own menu (Mark as watched for the whole season), by a right click or the menu key
			tabs[i].ContextFlyout = FluentFin.Converters.JellyfinFlyoutConverter.SeasonMenu(lines[i].Season);
			AutomationProperties.SetName(tabs[i], lines[i].AutomationName);
			AutomationProperties.SetPositionInSet(tabs[i], i + 1);
			AutomationProperties.SetSizeOfSet(tabs[i], lines.Count);
		}

		Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		FitLines();
	}

	// ---- Nixie 1.23.6 (the overlap hunt's ED-2): a long show's lines scroll inside the panel

	/// <summary>A line and the gap under it (SeasonLineStyle's Height and the lines' Spacing).</summary>
	internal const double Line = 62, LineGap = 2;

	/// <summary>The room around the lines inside their scroller (the focus ring's).</summary>
	internal const double RingRoom = 3;

	/// <summary>The most lines shown whole beside the words, and under them (a narrow window: the episodes come after the panel).</summary>
	internal const int WholeBeside = 6, WholeUnder = 4;

	/// <summary>
	/// The greatest height of the lines: no limit while every season shows whole (<see cref="WholeBeside"/>, <see cref="WholeUnder"/>
	/// under the words); a longer show gets one line fewer and a half, so the list is cut mid-line and cannot look complete.
	/// </summary>
	internal static double LinesCap(int seasons, bool underWords)
	{
		var whole = underWords ? WholeUnder : WholeBeside;
		return seasons <= whole ? double.PositiveInfinity : ((whole - 1) * (Line + LineGap)) + (Line / 2) + RingRoom;
	}

	private bool _underWords;

	/// <summary>The panel sits under the item's words (a window under 1400 px), above the episodes: its list is shorter there.</summary>
	public bool IsUnderWords
	{
		get => _underWords;
		set
		{
			if (_underWords != value)
			{
				_underWords = value;
				FitLines();
			}
		}
	}

	private void FitLines()
	{
		LinesScroller.MaxHeight = LinesCap(Lines.Children.Count, _underWords);
		DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowSelectedLine);
	}

	/// <summary>
	/// The season shown is on screen in the list. Only the list moves (no focus, and not the page); a list the keyboard is in is
	/// left alone, and so is one whose season shown is whole in view already.
	/// </summary>
	private void ShowSelectedLine()
	{
		var tabs = Lines.Children.OfType<EditorialTabButton>().ToList();
		var index = tabs.FindIndex(t => t.IsSelected);
		if (index < 0 || !IsLoaded || !(LinesScroller.ScrollableHeight > 0) || tabs.Any(t => t.FocusState != FocusState.Unfocused))
		{
			return;
		}

		var top = RingRoom + (index * (Line + LineGap));
		var offset = LinesScroller.VerticalOffset;
		if (top >= offset && top + Line <= offset + LinesScroller.ViewportHeight)
		{
			return;
		}

		var to = Math.Clamp(top - ((LinesScroller.ViewportHeight - Line) / 2), 0, LinesScroller.ScrollableHeight);
		LinesScroller.ChangeView(null, to, null, disableAnimation: true);
	}

	/// <summary>
	/// Up and Down walk the lines of a list that scrolls, one line a key, as they did before it scrolled: a scroll viewer takes the
	/// arrow keys for itself (it scrolls, and the keyboard stays where it was), so the lines answer first. At the list's ends, and
	/// in a list short enough not to scroll, the keys are left as they were (the page's own way out of the panel).
	/// </summary>
	private void Lines_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		var step = e.Key switch
		{
			Windows.System.VirtualKey.Up or Windows.System.VirtualKey.GamepadDPadUp or Windows.System.VirtualKey.GamepadLeftThumbstickUp => -1,
			Windows.System.VirtualKey.Down or Windows.System.VirtualKey.GamepadDPadDown or Windows.System.VirtualKey.GamepadLeftThumbstickDown => 1,
			_ => 0,
		};
		if (e.Handled || step == 0 || !(LinesScroller.ScrollableHeight > 0))
		{
			return;
		}

		var tabs = Lines.Children.OfType<EditorialTabButton>().ToList();
		var to = tabs.FindIndex(t => t.FocusState != FocusState.Unfocused) + step;
		if (to - step >= 0 && to >= 0 && to < tabs.Count)
		{
			e.Handled = tabs[to].Focus(FocusState.Keyboard);
		}
	}

	public static double BarWidth(double fraction, double width) => Math.Max(3, width * Math.Clamp(fraction, 0, 1));
}
