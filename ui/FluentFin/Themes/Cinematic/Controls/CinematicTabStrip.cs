using FluentFin.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FluentFin.Themes.Cinematic.Controls;

/// <summary>One tab of a <see cref="CinematicTabStrip"/>: its words, what Narrator reads, whether it is the one shown, and what it stands for.</summary>
/// <remarks>
/// Nixie 1.13 (qol #8, #27): a tab may carry a tooltip (a season's "Season 2: 2 of 8 watched") and its own menu (a season's Mark as
/// watched), by a right click or the menu key.
/// </remarks>
public sealed record CinematicTab(string Label, string Name, bool IsSelected, object? Payload, string? ToolTip = null, Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase? Menu = null);

/// <summary>
/// Cinematic's text tabs (the seasons on a series page, the library's sections, the player's panel): the button system's Tab
/// role (a neon underline under the one shown), one Tab stop for the strip, Left/Right/Home/End along it, Enter, Space or a
/// click to pick. Narrator reads a tab list whose selection is the tab shown, as the top bar's tabs.
/// </summary>
public sealed partial class CinematicTabStrip : UserControl
{
	private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
	private readonly List<CinematicTabButton> _buttons = [];
	private readonly EdgeScroller _edge;

	public CinematicTabStrip()
	{
		IsTabStop = false;
		_panel.TabFocusNavigation = KeyboardNavigationMode.Once;
		// 1.6 colpage (review Major 4): many tabs (a library's presets and up to 12 Nixie collections) scroll sideways, the
		// keyboard's tab brought into view; tabs that fit show as before
		var scroller = new ScrollViewer
		{
			Content = _panel,
			IsTabStop = false,
			HorizontalScrollMode = ScrollMode.Enabled,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, // 1.7.4: the arrows, a drag and the wheel, as on a row
			VerticalScrollMode = ScrollMode.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
		};
		// Nixie 1.7.4 (the rows stream): the rows' pointer behaviour (EdgeScroller: arrows at its ends on hover, the wheel once
		// the page can't move, a drag), so a long show's seasons are in the mouse's reach as a row's cards are
		(var host, _edge) = EdgeScroller.Wrap(scroller, _panel, "tabs");
		Content = host;
		_scroller = scroller;
		// Nixie 1.23.6 (SEASON-1): a strip that keeps its tab in view does so at a new width too (and once it is first laid out)
		scroller.SizeChanged += (_, e) =>
		{
			if (e.NewSize.Width != e.PreviousSize.Width)
			{
				RevealSelectedLater();
			}
		};
		Loaded += (_, _) => _edge.Name(AutomationProperties.GetName(this) is { Length: > 0 } name ? name : "tabs");
		Loaded += (_, _) => RevealSelectedLater(); // 1.23.6
		_panel.AddHandler(KeyDownEvent, new KeyEventHandler(Panel_KeyDown), true);
	}

	/// <summary>A tab was picked (a click, Enter, Space, or Narrator's Select): its <see cref="CinematicTab.Payload"/>.</summary>
	public event EventHandler<CinematicTab>? TabInvoked;

	public static readonly DependencyProperty TabFontSizeProperty =
		DependencyProperty.Register(nameof(TabFontSize), typeof(double), typeof(CinematicTabStrip), new PropertyMetadata(17.0));

	public double TabFontSize
	{
		get => (double)GetValue(TabFontSizeProperty);
		set => SetValue(TabFontSizeProperty, value);
	}

	public static readonly DependencyProperty TabStyleProperty =
		DependencyProperty.Register(nameof(TabStyle), typeof(Style), typeof(CinematicTabStrip), new PropertyMetadata(null));

	/// <summary>
	/// Nixie 1.4.0 style (the library UX review, C-M7): the tabs' style; null: the Tab role (NixieTabButtonStyle, the underline,
	/// for the seasons and the player's panel). The library's sections set CinematicSectionTabButtonStyle (Cards.xaml): a plate
	/// and the weight, so the pink underline marks only where you are in the top bar.
	/// </summary>
	public Style? TabStyle
	{
		get => GetValue(TabStyleProperty) as Style;
		set => SetValue(TabStyleProperty, value);
	}

	internal IReadOnlyList<CinematicTabButton> Buttons => _buttons;

	private readonly ScrollViewer _scroller;

	/// <summary>
	/// Nixie 1.23.6 (the overlap hunt's SEASON-1): whether the strip rests with the tab shown on screen (false by default: the
	/// library's sections and the player's panel are as they were). A show's seasons say yes: on a show of 14 seasons in a 1100 px
	/// window the strip showed seasons 1 to 6 on season 12's page. Only the strip moves (CurrentInView): the keyboard stays where it
	/// is, and a strip the keyboard is in is left alone.
	/// </summary>
	public bool KeepsSelectedInView { get; set; }

	/// <summary>
	/// 1.23.6 (the release review's m5): what the strip was last brought to: the tab shown, by what it stands for (a season's id).
	/// The same tabs are shown again at every change of an episode (one marked watched), and a strip browsed with the mouse
	/// jumped back each time: it goes to the tab shown when that is another one, at a new width, and when the strip is made.
	/// </summary>
	private object? _revealedFor;

	internal static object? KeyOf(CinematicTab? tab) =>
		tab is null ? null : tab.Payload is Jellyfin.Sdk.Generated.Models.BaseItemDto { Id: { } id } ? id : tab.Label;

	/// <param name="always">False: only when the tab shown is another one than the strip was last brought to.</param>
	private void RevealSelectedLater(bool always = true)
	{
		if (KeepsSelectedInView && (always || !Equals(KeyOf(_buttons.FirstOrDefault(b => b.Tab.IsSelected)?.Tab), _revealedFor)))
		{
			DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RevealSelected);
		}
	}

	private void RevealSelected()
	{
		if (KeepsSelectedInView && IsLoaded && _buttons.FirstOrDefault(b => b.Tab.IsSelected) is { } button)
		{
			_panel.UpdateLayout();
			if (CurrentInView.Reveal(_scroller, button))
			{
				_revealedFor = KeyOf(button.Tab);
			}
		}
	}

	/// <summary>
	/// Nixie 1.3.1: whether a click gives a tab the keyboard (true, as on the browsing pages). The player's strip says no: a
	/// click there opens its panel and leaves the keyboard on the video, so the player's keys go on working (docs/SHORTCUTS.md);
	/// Tab still reaches the tabs.
	/// </summary>
	public bool TabsTakeFocusOnClick { get; set; } = true;

	/// <summary>Shows <paramref name="tabs"/>; the keyboard's stop is the tab shown (else the first).</summary>
	public void SetTabs(IReadOnlyList<CinematicTab> tabs)
	{
		// 1.6 colpage: the same tabs with another one lit (the library's presets after Space or a click) change in place: made
		// anew, the focused tab left the tree and the keyboard fell to the next control (Sort) before the new tab could take it
		if (_buttons.Count == tabs.Count && _buttons.Count > 0 && _buttons.Zip(tabs).All(x => x.First.Tab.Label == x.Second.Label))
		{
			var focused = _buttons.FindIndex(b => b.FocusState != FocusState.Unfocused);
			var stop = focused >= 0 ? focused : Math.Max(0, tabs.ToList().FindIndex(t => t.IsSelected));
			for (var i = 0; i < tabs.Count; i++)
			{
				_buttons[i].Show(tabs[i]);
				AutomationProperties.SetName(_buttons[i], tabs[i].Name);
				_buttons[i].IsTabStop = i == stop;
			}

			RevealSelectedLater(always: false); // 1.23.6: the same tabs: only when another one is shown
			return;
		}

		var focusedAt = _buttons.FindIndex(b => b.FocusState != FocusState.Unfocused);
		_panel.Children.Clear();
		_buttons.Clear();
		for (var i = 0; i < tabs.Count; i++)
		{
			var tab = tabs[i];
			var button = new CinematicTabButton(this, tab) { Content = tab.Label, FontSize = TabFontSize };
			button.ShowExtras(); // 1.13 (qol #8, #27)
			if (TabStyle is { } own)
			{
				button.Style = own;
			}
			else if (Application.Current.Resources.TryGetValue("NixieTabButtonStyle", out var style) && style is Style s)
			{
				button.Style = s;
			}

			button.FontSize = TabFontSize;
			AutomationProperties.SetName(button, tab.Name);
			AutomationProperties.SetPositionInSet(button, i + 1);
			AutomationProperties.SetSizeOfSet(button, tabs.Count);
			button.AllowFocusOnInteraction = TabsTakeFocusOnClick;
			button.Click += (_, _) => Invoke(button.Tab); // the tab as shown now (1.6 colpage: tabs change in place)
			_buttons.Add(button);
			_panel.Children.Add(button);
		}

		var selected = Math.Max(0, _buttons.FindIndex(b => b.Tab.IsSelected));
		for (var i = 0; i < _buttons.Count; i++)
		{
			_buttons[i].IsTabStop = i == selected;
		}

		if (focusedAt >= 0 && _buttons.Count > 0)
		{
			_buttons[Math.Min(focusedAt, _buttons.Count - 1)].Focus(FocusState.Keyboard);
		}

		RevealSelectedLater(); // 1.23.6
	}

	/// <summary>
	/// The keyboard to the tab shown (the page's "pick a season" step). 1.12.3: the strip's one stop moves to it first. The stop roves
	/// with the arrows (Panel_KeyDown), and a tab that isn't the stop takes no focus, so after a walk along the tabs the way back to
	/// the section shown (the library's D-pad Up from the A to Z, LibraryHeaderReach) failed and the D-pad went on to the stage.
	/// </summary>
	public bool FocusSelected(FocusState state)
	{
		if ((_buttons.FirstOrDefault(b => b.Tab.IsSelected) ?? _buttons.FirstOrDefault()) is not { } button)
		{
			return false;
		}

		foreach (var other in _buttons)
		{
			other.IsTabStop = ReferenceEquals(other, button);
		}

		return button.Focus(state);
	}

	internal void Invoke(CinematicTab tab) => TabInvoked?.Invoke(this, tab);

	private void Panel_KeyDown(object sender, KeyRoutedEventArgs e)
	{
		var at = _buttons.FindIndex(b => b.FocusState != FocusState.Unfocused);
		if (at < 0 || TabKeys.Next(e.Key, at, _buttons.Count) is not { } next)
		{
			return;
		}

		e.Handled = true;
		_buttons[at].IsTabStop = false;
		_buttons[next].IsTabStop = true;
		_buttons[next].Focus(FocusState.Keyboard);
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new CinematicTabStripAutomationPeer(this);
}

/// <summary>One tab: the Tab role's look, "Selected" while it is the one shown.</summary>
public sealed partial class CinematicTabButton : Button
{
	private readonly CinematicTabStrip? _strip;

	public CinematicTabButton()
	{
		Tab = new CinematicTab("", "", false, null);
	}

	internal CinematicTabButton(CinematicTabStrip strip, CinematicTab tab)
	{
		_strip = strip;
		Tab = tab;
		Loaded += (_, _) => ShowSelection();
	}

	public CinematicTab Tab { get; private set; }

	internal CinematicTabStrip? Strip => _strip;

	/// <summary>1.6 colpage: the same tab, lit or not now (the strip changes its tabs in place).</summary>
	internal void Show(CinematicTab tab)
	{
		Tab = tab;
		Content = tab.Label;
		ShowExtras();
		ShowSelection();
	}

	/// <summary>Nixie 1.13 (qol #8, #27): the tab's tooltip and its own menu, when it has them.</summary>
	internal void ShowExtras()
	{
		ToolTipService.SetToolTip(this, Tab.ToolTip);
		ContextFlyout = Tab.Menu;
	}

	protected override void OnApplyTemplate()
	{
		base.OnApplyTemplate();
		ShowSelection();
	}

	private void ShowSelection() => VisualStateManager.GoToState(this, Tab.IsSelected ? "Selected" : "Unselected", false);

	internal void Activate() => _strip?.Invoke(Tab);

	protected override AutomationPeer OnCreateAutomationPeer() => new CinematicTabButtonAutomationPeer(this);
}

internal sealed partial class CinematicTabStripAutomationPeer(CinematicTabStrip element) : FrameworkElementAutomationPeer(element), ISelectionProvider
{
	// Nixie 1.8.1 (BH-175-M2): its element through Owner, never a field of the peer: UI Automation keeps a peer after its
	// element has left (Narrator, any assistive tool), and a peer holding the element held it and its whole tree
	private CinematicTabStrip Element => Owner as CinematicTabStrip ?? throw new Microsoft.UI.Xaml.Automation.ElementNotAvailableException();

	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;

	protected override string GetClassNameCore() => nameof(CinematicTabStrip);

	protected override object GetPatternCore(PatternInterface patternInterface) =>
		patternInterface == PatternInterface.Selection ? this : base.GetPatternCore(patternInterface);

	public bool CanSelectMultiple => false;

	public bool IsSelectionRequired => false;

	public IRawElementProviderSimple[] GetSelection() =>
		[.. Element.Buttons.Where(b => b.Tab.IsSelected).Select(b => ProviderFromPeer(FromElement(b) ?? CreatePeerForElement(b)))];
}

internal sealed partial class CinematicTabButtonAutomationPeer(CinematicTabButton element) : ButtonAutomationPeer(element), ISelectionItemProvider
{
	// Nixie 1.8.1 (BH-175-M2): its element through Owner, never a field of the peer: UI Automation keeps a peer after its
	// element has left (Narrator, any assistive tool), and a peer holding the element held it and its whole tree
	private CinematicTabButton Element => Owner as CinematicTabButton ?? throw new Microsoft.UI.Xaml.Automation.ElementNotAvailableException();

	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;

	protected override string GetClassNameCore() => nameof(CinematicTabButton);

	protected override object GetPatternCore(PatternInterface patternInterface) =>
		patternInterface == PatternInterface.SelectionItem ? this : base.GetPatternCore(patternInterface);

	public bool IsSelected => Element.Tab.IsSelected;

	public IRawElementProviderSimple? SelectionContainer =>
		Element.Strip is { } strip ? ProviderFromPeer(FromElement(strip) ?? CreatePeerForElement(strip)) : null;

	public void AddToSelection() => Element.Activate();

	public void RemoveFromSelection()
	{
		// one tab is always the one shown
	}

	public void Select() => Element.Activate();
}
