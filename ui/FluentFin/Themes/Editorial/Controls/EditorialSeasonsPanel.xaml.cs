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
		// 1.23.6 (the release review's m5): the list goes to the season shown when that season is another one (or the lines were
		// made anew), not at every change of the lines: an episode marked watched makes them again, and a list browsed with the
		// mouse jumped back
		var shown = lines.FirstOrDefault(l => l.IsCurrent)?.Season.Id;
		var reveal = !same || shown != _shownSeason;
		_shownSeason = shown;
		FitLines(reveal);
	}

	private Guid? _shownSeason;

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

	/// <param name="reveal">Whether the list goes to the season shown (it does when it opens, at another season and at another cap).</param>
	private void FitLines(bool reveal = true)
	{
		LinesScroller.MaxHeight = LinesCap(Lines.Children.Count, _underWords);
		if (reveal)
		{
			DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowSelectedLine);
		}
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

		LinesScroller.ChangeView(null, OpenOffset(index, LinesScroller.ViewportHeight, LinesScroller.ScrollableHeight), null, disableAnimation: true);
	}

	/// <summary>
	/// Where the list rests to show line <paramref name="index"/>: about the middle, on a line's top (1.23.6, the release review's
	/// m4: an offset mid-line sliced the first line showing under the SEASONS heading). The list's end is the one place that is not
	/// a line's top (its cap ends mid-line, <see cref="LinesCap"/>): only a line that shows whole nowhere else rests there.
	/// </summary>
	internal static double OpenOffset(int index, double viewport, double scrollable)
	{
		const double pitch = Line + LineGap;
		if (index < 0 || !(viewport > 0) || !(scrollable > 0))
		{
			return 0;
		}

		var top = RingRoom + (index * pitch);
		var middle = top - ((viewport - Line) / 2);
		// a line's top is the gap above it: the line before ends a pixel past a multiple of the pitch (the ring's room less the
		// gap), and that pixel showed as a sliver of it
		const double lead = RingRoom - LineGap;
		var lines = Math.Clamp(Math.Round(middle / pitch), 0, Math.Max(0, Math.Floor((scrollable - lead) / pitch)));
		var to = lines > 0 ? (lines * pitch) + lead : 0;
		return top + Line + RingRoom <= to + viewport ? to : Math.Min(scrollable, top + Line + RingRoom - viewport);
	}

	/// <summary>The lines a Page Up or Page Down moves by: those that show whole in <paramref name="viewport"/>, one at least.</summary>
	internal static int PageOf(double viewport) => Math.Max(1, (int)Math.Floor((viewport - RingRoom) / (Line + LineGap)));

	/// <summary>
	/// The line a key takes the keyboard to, from line <paramref name="at"/> of <paramref name="count"/> in a list that scrolls;
	/// null for a key the list leaves alone. Up and Down (the D-pad's and the stick's too) go one line and are left alone at the
	/// list's ends, the page's own way out of the panel; Home and End go to the first and the last line; Page Up and Page Down go
	/// <paramref name="page"/> lines and stop at the ends.
	/// </summary>
	internal static int? LineFor(Windows.System.VirtualKey key, int at, int count, int page)
	{
		if (at < 0 || at >= count)
		{
			return null;
		}

		return key switch
		{
			Windows.System.VirtualKey.Up or Windows.System.VirtualKey.GamepadDPadUp or Windows.System.VirtualKey.GamepadLeftThumbstickUp => at > 0 ? at - 1 : null,
			Windows.System.VirtualKey.Down or Windows.System.VirtualKey.GamepadDPadDown or Windows.System.VirtualKey.GamepadLeftThumbstickDown => at < count - 1 ? at + 1 : null,
			Windows.System.VirtualKey.Home => 0,
			Windows.System.VirtualKey.End => count - 1,
			Windows.System.VirtualKey.PageUp => Math.Max(0, at - Math.Max(1, page)),
			Windows.System.VirtualKey.PageDown => Math.Min(count - 1, at + Math.Max(1, page)),
			_ => null,
		};
	}

	/// <summary>
	/// The keys walk the lines of a list that scrolls as they did before it scrolled: a scroll viewer takes Up, Down, Home, End,
	/// Page Up and Page Down for itself (it scrolls, and the keyboard stays where it was, on a line that may have left the screen),
	/// so the lines answer first (<see cref="LineFor"/>). In a list short enough not to scroll the keys are left as they were.
	/// </summary>
	private void Lines_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Handled || !(LinesScroller.ScrollableHeight > 0))
		{
			return;
		}

		var tabs = Lines.Children.OfType<EditorialTabButton>().ToList();
		var at = tabs.FindIndex(t => t.FocusState != FocusState.Unfocused);
		if (LineFor(e.Key, at, tabs.Count, PageOf(LinesScroller.ViewportHeight)) is not { } to)
		{
			return;
		}

		// the key is the list's own even when the keyboard is on that line already (Home on the first): the page must not scroll for it
		e.Handled = to == at || tabs[to].Focus(FocusState.Keyboard);
	}

	public static double BarWidth(double fraction, double width) => Math.Max(3, width * Math.Clamp(fraction, 0, 1));
}
