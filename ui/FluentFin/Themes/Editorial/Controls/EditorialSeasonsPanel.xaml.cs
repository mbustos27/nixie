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
		// 1.23.8: a line picked with the mouse is shown whole once the mouse has left the list (ShowSelectedLine puts it off)
		// (the review's M1: the list scrolled by the user while that waits, the wheel or the scroll bar, stays where it was scrolled to)
		// (1.23.9: the list takes the wheel itself, so a notch over it that moves it is the user's scroll too, also one that joins
		// the glide a line was clicked in)
		_rest = new FluentFin.Controls.PointerRest(LinesScroller, ShowSelectedLine, scroller: LinesScroller, vertical: true, wheel: true);
		// a key ends a mouse pick's wait (the mouse may rest over the list for long, and a key is no click), Enter and Space,
		// which the line itself handles, too: once the key has moved the keyboard, the picked line is shown whole, or the list
		// stays with the keyboard on another line
		Lines.AddHandler(KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((_, _) =>
		{
			if (_rest.Waiting)
			{
				DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, _rest.Now);
			}
		}), true);
	}

	private readonly FluentFin.Controls.PointerRest _rest;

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
						// 1.23.8: picked on the line the keyboard is on (Enter, a click), or from elsewhere (a screen reader's Select)
						_pickedOnItsLine = ((EditorialTabButton)sender).FocusState != FocusState.Unfocused ? line.Season.Id : null;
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
		// 1.23.7: another season is shown: the list goes to it wherever the keyboard is (ShowSelectedLine)
		if (shown != _shownSeason)
		{
			_picked = true;
			// 1.23.8: unless it was picked on the keyboard's own line, and the keyboard has walked on since (Follows)
			_pickedThere = shown is not null && shown == _pickedOnItsLine;
			_pickedOnItsLine = null;
		}

		_shownSeason = shown;
		FitLines(reveal);
	}

	private Guid? _shownSeason;
	private bool _picked;

	/// <summary>The season last picked on the line that had the keyboard (null: picked from elsewhere, or not by a line at all).</summary>
	private Guid? _pickedOnItsLine;

	/// <summary>Whether the season now shown was picked on the line that had the keyboard.</summary>
	private bool _pickedThere;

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
	/// The season shown is on screen in the list. Only the list moves (not the page); a season shown that is whole in view already
	/// is left where it is. With the keyboard on another line (<see cref="Follows"/>) the list stays with the keyboard, unless
	/// another season was just picked from there (Narrator's Select on a line the keyboard is not on, a touch): then the list goes
	/// to the picked season and takes the keyboard with it. 1.23.7: with the keyboard on any line the list never moved, so a
	/// season picked off screen stayed off screen.
	/// 1.23.8: a line picked with a click moves nothing under the mouse at the pass right after the pick (a second click would
	/// land on another season), and is shown whole once the mouse has left the list, a moment after a tap, and at every later
	/// pass (<see cref="FluentFin.Controls.PointerRest"/>); 1.23.7 left it half shown for as long as it kept the mouse's focus.
	/// </summary>
	private void ShowSelectedLine()
	{
		var picked = _picked;
		var there = _pickedThere;
		_picked = _pickedThere = false;
		var tabs = Lines.Children.OfType<EditorialTabButton>().ToList();
		var index = tabs.FindIndex(t => t.IsSelected);
		var keyboard = tabs.FindIndex(t => t.FocusState != FocusState.Unfocused);
		if (!IsLoaded || !(LinesScroller.ScrollableHeight > 0) || !Follows(index, keyboard, picked, there))
		{
			_rest.Release();
			return;
		}

		if (_rest.Hold(picked && keyboard == index && tabs[index].FocusState == FocusState.Pointer))
		{
			return; // the pass right after a click: put off until the mouse has left the list
		}

		var top = RingRoom + (index * (Line + LineGap));
		var offset = LinesScroller.VerticalOffset;
		if (!(top >= offset && top + Line <= offset + LinesScroller.ViewportHeight))
		{
			LinesScroller.ChangeView(null, OpenOffset(index, LinesScroller.ViewportHeight, LinesScroller.ScrollableHeight), null, disableAnimation: true);
		}

		if (keyboard >= 0 && keyboard != index)
		{
			// the keyboard is never left on a line that went out of view: it goes where the list went, as it was (keys or pointer)
			tabs[index].Focus(tabs[keyboard].FocusState);
		}
	}

	/// <summary>
	/// Whether the list goes to the season shown (line <paramref name="shown"/>) with the keyboard on line
	/// <paramref name="keyboard"/> (-1: not in the list): always with the keyboard outside the list or on that line; with it on
	/// another line only when the season shown was just <paramref name="picked"/> (a rebuild or another width leaves a walk
	/// along the lines alone) and not picked on the line the keyboard was on then (<paramref name="pickedThere"/>).
	/// 1.23.8 (the 1.23.7 review's item 4): Enter on a line and Down at once: the keyboard had walked on by the time the list
	/// went to the picked season, and was pulled back to it. A keyboard that was on the picked line and has left it is a walk.
	/// </summary>
	internal static bool Follows(int shown, int keyboard, bool picked, bool pickedThere = false) =>
		shown >= 0 && (keyboard < 0 || keyboard == shown || (picked && !pickedThere));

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
	/// The way out of the list for a key on line <paramref name="at"/> of <paramref name="count"/>: Up (the D-pad's and the
	/// stick's too) from the first line, Down from the last; null for every other key and line. 1.23.7: the D-pad's Up and Down
	/// stayed on the first and the last line at every width, and in a narrow window, where nothing is beside the panel, no
	/// direction left it; the arrow keys stopped there too.
	/// </summary>
	internal static Microsoft.UI.Xaml.Input.FocusNavigationDirection? WayOut(Windows.System.VirtualKey key, int at, int count)
	{
		if (at < 0 || at >= count)
		{
			return null;
		}

		return key switch
		{
			Windows.System.VirtualKey.Up or Windows.System.VirtualKey.GamepadDPadUp or Windows.System.VirtualKey.GamepadLeftThumbstickUp when at == 0 => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up,
			Windows.System.VirtualKey.Down or Windows.System.VirtualKey.GamepadDPadDown or Windows.System.VirtualKey.GamepadLeftThumbstickDown when at == count - 1 => Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down,
			_ => null,
		};
	}

	/// <summary>
	/// The keys walk the lines of a list that scrolls as they did before it scrolled: a scroll viewer takes Up, Down, Home, End,
	/// Page Up and Page Down for itself (it scrolls, and the keyboard stays where it was, on a line that may have left the screen),
	/// so the lines answer first (<see cref="LineFor"/>). In a list short enough not to scroll the keys are left as they were.
	/// At the list's two ends, scrolling or not, Up and Down leave it for what is above and below the panel on the page
	/// (<see cref="WayOut"/>), as they leave a row of cards.
	/// </summary>
	private void Lines_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
	{
		if (e.Handled)
		{
			return;
		}

		var tabs = Lines.Children.OfType<EditorialTabButton>().ToList();
		var at = tabs.FindIndex(t => t.FocusState != FocusState.Unfocused);
		if (WayOut(e.Key, at, tabs.Count) is { } direction)
		{
			// 1.23.8: nothing that way on the page (Up, with the panel beside the words at the page's top: a window 1400 px wide
			// or wider): on to what is above the page, the top bar. 1.23.7 left the key as it was, and Up stayed on the first line.
			e.Handled = FluentFin.Controls.CardGrid.MoveFocusOut(tabs[at], direction, exclude: this)
				|| (direction == Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up && FluentFin.Controls.CardGrid.MoveFocusOut(tabs[at], direction, exclude: this, beyondPage: true));
			return;
		}

		if (!(LinesScroller.ScrollableHeight > 0) || LineFor(e.Key, at, tabs.Count, PageOf(LinesScroller.ViewportHeight)) is not { } to)
		{
			return;
		}

		// the key is the list's own even when the keyboard is on that line already (Home on the first): the page must not scroll for it
		e.Handled = to == at || tabs[to].Focus(FocusState.Keyboard);
	}

	public static double BarWidth(double fraction, double width) => Math.Max(3, width * Math.Clamp(fraction, 0, 1));
}
