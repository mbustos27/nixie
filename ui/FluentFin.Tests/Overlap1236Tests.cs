using System.Xml.Linq;
using FluentFin.Controls;
using FluentFin.Themes.Cinematic;
using FluentFin.Themes.Editorial.Controls;
using Microsoft.UI.Xaml;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.6 (the text-over-picture hunt), the rules that live in the app's own types. CL-1: Classic's bar takes its look
/// over content once a page that runs under it has scrolled. CI-2: Cinematic puts glass behind the window's buttons then.
/// ED-2: Editorial's Seasons panel scrolls a long show's lines. The arithmetic and the XAML of the other findings:
/// FluentFin.Core.Tests\Overlap1236Tests; the running app: tools\ui-harness\offscreen\then-1236-overlap.ps1.
/// </summary>
public sealed class Overlap1236Tests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Root => Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin");

	private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts])).Replace("\r\n", "\n");

	// ---- CL-1

	[Fact]
	public void APage_CountsAsScrolled_PastAFewPixels_AndUntilItIsBackAtItsTop()
	{
		Assert.False(TopBarChrome.IsScrolledUnder(0, was: false));
		Assert.False(TopBarChrome.IsScrolledUnder(TopBarChrome.ScrolledAt, was: false));
		Assert.True(TopBarChrome.IsScrolledUnder(TopBarChrome.ScrolledAt + 1, was: false));
		// on the way back it stays scrolled until the top (no flicker at one offset)
		Assert.True(TopBarChrome.IsScrolledUnder(5, was: true));
		Assert.False(TopBarChrome.IsScrolledUnder(TopBarChrome.AtTopUnder, was: true));
		Assert.False(TopBarChrome.IsScrolledUnder(0, was: true));
		Assert.True(TopBarChrome.AtTopUnder < TopBarChrome.ScrolledAt);
	}

	[Theory]
	// under the bar, the app is light, scrolled, the theme's bar drops its hero look when scrolled => the hero look shows
	[InlineData(true, false, false, true, true)]    // Classic at a hero's top: the scrim, as before
	[InlineData(true, false, true, true, false)]    // Classic, scrolled: the glass (the hunt's case, dark)
	[InlineData(true, true, true, true, false)]     // and in the light theme
	[InlineData(true, false, true, false, true)]    // a theme whose bar is a plate of its own keeps its hero look scrolled
	[InlineData(false, false, true, true, false)]   // a page below the bar never had it
	[InlineData(false, false, false, false, false)]
	public void TheBarsHeroLook_GoesWhenThePageScrolls_OnlyWhereTheThemeSaysSo(bool underBar, bool appIsLight, bool scrolled, bool contentWhenScrolled, bool hero)
	{
		Assert.Equal(hero, TopBarChrome.ShowsHero(underBar, heroInLight: false, appIsLight, scrolled, contentWhenScrolled));
		// not scrolled, or a theme that keeps its look: the rule is 1.4.0's, unchanged
		Assert.Equal(TopBarChrome.ShowsHero(underBar, false, appIsLight), TopBarChrome.ShowsHero(underBar, false, appIsLight, scrolled: false, contentWhenScrolled));
		Assert.Equal(TopBarChrome.ShowsHero(underBar, true, appIsLight), TopBarChrome.ShowsHero(underBar, true, appIsLight, scrolled, contentWhenScrolled: false));
	}

	[Fact]
	public void OnlyClassicsBar_TakesItsGlassWhenThePageScrolls()
	{
		static XElement Style(string theme) =>
			XDocument.Load(Path.Combine(Root, "Themes", theme, theme + ".xaml")).Descendants().Single(e => (string?)e.Attribute(Xaml + "Key") == "TopBarStyle");

		Assert.Contains(Style("Classic").Elements(), e => (string?)e.Attribute("Property") == "ContentWhenScrolled" && (string?)e.Attribute("Value") == "True");
		foreach (var theme in new[] { "DriveIn", "Cinematic", "Editorial" })
		{
			Assert.DoesNotContain(Style(theme).Elements(), e => (string?)e.Attribute("Property") == "ContentWhenScrolled");
		}

		// the default style (which Classic's bar is) says nothing either: the default is false
		Assert.DoesNotContain("ContentWhenScrolled", Source("Styles", "TopBarChrome.xaml"));
	}

	[Theory]
	[InlineData(false, false, "PageBelow")]
	[InlineData(true, false, "PageBelow")]   // a theme whose bar keeps its own plate over a scrolled page
	[InlineData(false, true, "PageBelow")]
	[InlineData(true, true, "PageUnderGlass")]
	public void TheBarsGlass_ShadesAPageThatScrollsUnderIt(bool scrolled, bool contentWhenScrolled, string state) =>
		Assert.Equal(state, TopBarChrome.ScrollStateFor(scrolled, contentWhenScrolled));

	/// <summary>
	/// The default bar (Classic's): under its glass, a shade of the bar's own color, shown only in the PageUnderGlass state. Glass
	/// over a page's white picture alone left the tabs at 1.3:1; the shade is under the glass, so the bar is still glass.
	/// </summary>
	[Fact]
	public void TheDefaultBar_HasAShadeUnderItsGlass_ForAScrolledPage()
	{
		var doc = XDocument.Load(Path.Combine(Root, "Styles", "TopBarChrome.xaml"));
		var shade = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "BarShade");
		var glass = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "BarGlass");
		var layers = shade.Parent!.Elements().ToList();
		Assert.True(layers.IndexOf(shade) < layers.IndexOf(glass), "the shade is drawn under the glass");
		Assert.Equal("Collapsed", (string?)shade.Attribute("Visibility"));
		Assert.Equal("False", (string?)shade.Attribute("IsHitTestVisible"));
		Assert.Equal("{ThemeResource GlassTitleBarSolidBrush}", (string?)shade.Attribute("Fill"));
		// how much of it: each theme's own (the release review's m2). The dark bar takes the least that keeps its tabs 4.5:1 with
		// about 1 to spare (at 0.88 they measured 7.85:1 and the bar was close to a solid plate); the light bar has no room to give
		Assert.Equal("{ThemeResource GlassTitleBarShadeOpacity}", (string?)shade.Attribute("Opacity"));
		var glassXaml = XDocument.Load(Path.Combine(Root, "Styles", "Glass.xaml"));
		double ShadeIn(string theme) => double.Parse(
			glassXaml.Descendants().Single(d => d.Name.LocalName == "ResourceDictionary" && (string?)d.Attribute(Xaml + "Key") == theme)
				.Elements().Single(e => (string?)e.Attribute(Xaml + "Key") == "GlassTitleBarShadeOpacity").Value,
			System.Globalization.CultureInfo.InvariantCulture);
		Assert.InRange(ShadeIn("Dark"), 0.62, 0.80); // never a solid bar, and never so little that a white picture washes the tabs
		Assert.InRange(ShadeIn("Light"), 0.85, 0.95);
		Assert.True(ShadeIn("Dark") < ShadeIn("Light"));
		Assert.Equal(1, ShadeIn("HighContrast")); // no glass there: the bar is the window's own color

		var group = doc.Descendants().Single(e => e.Name.LocalName == "VisualStateGroup" && (string?)e.Attribute(Xaml + "Name") == "ScrollStates");
		var states = group.Elements().Select(e => (string?)e.Attribute(Xaml + "Name")).ToList();
		Assert.Equal(["PageBelow", "PageUnderGlass"], states);
		var setter = group.Descendants().Single(e => e.Name.LocalName == "Setter");
		Assert.Equal("BarShade.Visibility", (string?)setter.Attribute("Target"));
		Assert.Equal("Visible", (string?)setter.Attribute("Value"));

		var code = Source("Controls", "TopBarChrome.cs");
		Assert.Contains("VisualStateManager.GoToState(this, ScrollStateFor(IsPageScrolled, ContentWhenScrolled), useTransitions);", code);
		Assert.Contains("ShowState(false);\n\t\tShowScrollState(false);", code);
	}

	[Fact]
	public void TheShell_FollowsThePagesScroller_OnlyUnderTheBar_AndLetsItGo()
	{
		var shell = Source("Views", "ShellPage.xaml.cs");
		Assert.Contains("_scrollWatch ??= new TopBarScrollWatch(scrolled => _titleBar.IsPageScrolled = scrolled);", shell);
		// a page below the bar is not followed; the shell going lets the page go
		Assert.Contains("_scrollWatch.Follow(extendsUnder && !_gone ? NavigationFrame.Content : null);", shell);
		Assert.Contains("Unloaded += (_, _) => _scrollWatch?.Follow(null);", shell);

		var bar = Source("Views", "TitleBarControl.xaml.cs");
		Assert.Contains("else if (e.PropertyName is nameof(TitleBarViewModel.IsContentUnderBar) or nameof(TitleBarViewModel.IsPageScrolled))", bar);
		Assert.Contains("var under = TopBarChrome.ShowsHero(ViewModel.IsContentUnderBar, BarChrome.HeroInLight, AppIsLight(), ViewModel.IsPageScrolled, BarChrome.ContentWhenScrolled);", bar);
		// the bar's parts follow the same answer (dark over a hero, the app's theme over content): the one RequestedTheme line
		Assert.Contains("BarChrome.IsOverHero = under;", bar);

		var watch = Source("Controls", "TopBarScrollWatch.cs");
		// every new page starts at its top, and the page left keeps no handler
		var follow = watch[watch.IndexOf("public void Follow(object? page)", StringComparison.Ordinal)..];
		follow = follow[..follow.IndexOf("private void Release()", StringComparison.Ordinal)];
		Assert.True(follow.IndexOf("Release();", StringComparison.Ordinal) < follow.IndexOf("Report(false);", StringComparison.Ordinal));
		Assert.Contains("_viewer.ViewChanged -= OnViewerChanged;", watch);
		Assert.Contains("_view.ViewChanged -= OnViewChanged;", watch);
		Assert.Contains("_page.LayoutUpdated -= OnLayoutUpdated;", watch);
		// a row that scrolls sideways is never the page's scroller
		Assert.Contains("VerticalScrollMode: not ScrollMode.Disabled", watch);
	}

	// ---- CI-2

	[Theory]
	[InlineData(true, true, false, Visibility.Visible)]     // a scrolled hero page: the page's own top scrim has gone
	[InlineData(true, false, false, Visibility.Collapsed)]  // at its top: that scrim is behind the buttons
	[InlineData(false, true, false, Visibility.Collapsed)]  // a page below the bar: the buttons are on the page's ground
	[InlineData(true, true, true, Visibility.Collapsed)]    // the player has its own bar
	public void CinematicsGlassBehindTheWindowsButtons_ShowsOverAScrolledHeroPage(bool overHero, bool scrolled, bool player, Visibility expected) =>
		Assert.Equal(expected, CinematicIsland.CaptionGlassFor(overHero, scrolled, player));

	[Fact]
	public void TheCaptionGlass_IsTheIslandsOwnGlass_BehindTheThreeButtons_AndNothingElse()
	{
		var cinematic = XDocument.Load(Path.Combine(Root, "Themes", "Cinematic", "Cinematic.xaml"));
		var glass = cinematic.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "CaptionGlass");
		Assert.Equal("Collapsed", (string?)glass.Attribute("Visibility"));
		Assert.Equal("False", (string?)glass.Attribute("IsHitTestVisible")); // the buttons under it are Windows' own
		Assert.Equal("Right", (string?)glass.Attribute("HorizontalAlignment"));
		// inside the caption buttons' 138 px, clear of the island (whose right margin is 142)
		var width = double.Parse((string)glass.Attribute("Width")!);
		var margin = ((string)glass.Attribute("Margin")!).Split(',').Select(double.Parse).ToArray();
		Assert.True(width + margin[2] <= 138, $"{width} + {margin[2]}");
		var island = cinematic.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "Island");
		Assert.True(width + margin[2] < double.Parse(((string)island.Attribute("Margin")!).Split(',')[2]));
		// the island's height, centered on the bar's line as the island is
		Assert.Equal(TopBar.Height / 2, (margin[1] + TopBar.Height - margin[3]) / 2);
		// the hero island's glass (acrylic, sheen, rim): glass, not a solid plate
		var brushes = glass.Elements().Select(e => (string?)e.Attribute("Background") ?? (string?)e.Attribute("BorderBrush")).ToList();
		Assert.Equal(["{ThemeResource CinematicIslandHeroBrush}", "{ThemeResource CinematicIslandHeroSheenBrush}", "{ThemeResource CinematicIslandHeroRimBrush}"], brushes);

		var code = Source("Themes", "Cinematic", "CinematicIsland.cs");
		Assert.Contains("caption.Visibility = CaptionGlassFor(chrome.IsOverHero, chrome.IsPageScrolled, PlayerOpen());", code);
		Assert.Contains("chrome.RegisterPropertyChangedCallback(TopBarChrome.IsPageScrolledProperty, (_, _) => Apply(chrome))", code);
		Assert.Contains("chrome.UnregisterPropertyChangedCallback(TopBarChrome.IsPageScrolledProperty, scrolled);", code);
	}

	// ---- ED-2

	[Fact]
	public void TheSeasonsPanel_ShowsAShortShowWhole_AndCutsALongOneMidLine()
	{
		// as before for up to six seasons beside the words (four under them)
		Assert.Equal(double.PositiveInfinity, EditorialSeasonsPanel.LinesCap(1, underWords: false));
		Assert.Equal(double.PositiveInfinity, EditorialSeasonsPanel.LinesCap(6, underWords: false));
		Assert.Equal(double.PositiveInfinity, EditorialSeasonsPanel.LinesCap(4, underWords: true));

		// the hunt's show: 14 seasons made the lines 894 px tall; now five lines and a half
		var beside = EditorialSeasonsPanel.LinesCap(14, underWords: false);
		Assert.Equal((5 * 64) + 31 + 3, beside);
		var under = EditorialSeasonsPanel.LinesCap(14, underWords: true);
		Assert.Equal((3 * 64) + 31 + 3, under);
		Assert.True(under < beside);

		// a capped list is shorter than the list one season short of the cap, so the panel never grows by losing a season
		Assert.True(EditorialSeasonsPanel.LinesCap(7, false) < (6 * 64) + 6);
		// and it ends inside a line, never on a line's edge (it cannot look complete)
		foreach (var cap in new[] { beside, under })
		{
			var into = (cap - EditorialSeasonsPanel.RingRoom) % (EditorialSeasonsPanel.Line + EditorialSeasonsPanel.LineGap);
			Assert.InRange(into, 16, EditorialSeasonsPanel.Line - 16);
		}
	}

	[Fact]
	public void TheSeasonsPanelsLines_ScrollInsideIt_OpenOnTheSeasonShown_AndTakeNoKeyboard()
	{
		var xaml = XDocument.Load(Path.Combine(Root, "Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml"));
		var scroller = xaml.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "LinesScroller");
		Assert.Equal("ScrollViewer", scroller.Name.LocalName);
		Assert.Equal("False", (string?)scroller.Attribute("IsTabStop"));
		Assert.Equal("Disabled", (string?)scroller.Attribute("HorizontalScrollMode"));
		// still inside the tab list (one Tab stop, Up and Down, Narrator's list)
		Assert.Equal("EditorialTabList", scroller.Parent!.Name.LocalName);
		var lines = scroller.Elements().Single();
		Assert.Equal("Lines", (string?)lines.Attribute(Xaml + "Name"));
		// the focus ring's room inside the scroller, taken back outside it
		Assert.Equal("-3", (string?)scroller.Attribute("Margin"));
		Assert.Equal("3", (string?)lines.Attribute("Margin"));
		Assert.Equal(3, EditorialSeasonsPanel.RingRoom);

		// one Tab stop, as the list is: a scroll viewer is a Tab scope of its own, and Tab walked every line of a long show
		Assert.Equal("Once", (string?)scroller.Attribute("TabFocusNavigation"));

		var code = Source("Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml.cs");
		var keys = code.IndexOf("private void Lines_KeyDown(", StringComparison.Ordinal);
		var show = code[code.IndexOf("private void ShowSelectedLine()", StringComparison.Ordinal)..code.IndexOf("internal static double OpenOffset(", StringComparison.Ordinal)];
		// a scroll viewer takes the keys for itself: the lines answer first, only while the list scrolls
		Assert.Contains("Lines.KeyDown += Lines_KeyDown;", code);
		Assert.Contains("if (!(LinesScroller.ScrollableHeight > 0) || LineFor(e.Key, at, tabs.Count, PageOf(LinesScroller.ViewportHeight)) is not { } to)", code[keys..]);
		// 1.23.7: at its two ends Up and Down leave the list for the page, whether it scrolls or not (before the scrolling test)
		var wayOut = code.IndexOf("if (WayOut(e.Key, at, tabs.Count) is { } direction)", keys, StringComparison.Ordinal);
		Assert.InRange(wayOut, keys, code.IndexOf("if (!(LinesScroller.ScrollableHeight > 0) || LineFor(", keys, StringComparison.Ordinal));
		Assert.Contains("e.Handled = FluentFin.Controls.CardGrid.MoveFocusOut(tabs[at], direction, exclude: this)", code[keys..]);
		Assert.Contains("e.Handled = to == at || tabs[to].Focus(FocusState.Keyboard);", code[keys..]);
		Assert.Contains("LinesScroller.ChangeView(null, OpenOffset(index, LinesScroller.ViewportHeight, LinesScroller.ScrollableHeight), null, disableAnimation: true);", show);
		Assert.DoesNotContain("StartBringIntoView", show);
		// 1.23.7: the keyboard on a line no longer stops it always (Follows); the keyboard moves only from another line of the list
		Assert.Contains("!Follows(index, keyboard, picked, there)", show); // 1.23.8: and where the pick was made
		Assert.Contains("if (keyboard >= 0 && keyboard != index)\n\t\t{", show.Replace("\r\n", "\n"));
		Assert.Equal(2, show.Split(".Focus(").Length); // that one place
		// the pages say where the panel sits
		foreach (var page in new[] { "EditorialSeriesPage.xaml.cs", "EditorialSeasonPage.xaml.cs" })
		{
			Assert.Contains("SeasonsPanel.IsUnderWords = narrow;", Source("Themes", "Editorial", "Views", page));
		}
	}

	// ---- the release review of 1.23.6 (M1, m4, m5)

	/// <summary>
	/// M1: with the lines in a scroll viewer, Home, End, Page Up and Page Down scrolled the list and left the keyboard where it
	/// was (on a line that could be off screen). The lines answer all six keys of a list, and the D-pad's two.
	/// </summary>
	[Theory]
	[InlineData(Windows.System.VirtualKey.Down, 11, 12)]
	[InlineData(Windows.System.VirtualKey.Up, 11, 10)]
	[InlineData(Windows.System.VirtualKey.Home, 11, 0)]
	[InlineData(Windows.System.VirtualKey.End, 11, 13)]
	[InlineData(Windows.System.VirtualKey.Home, 0, 0)]   // the list's own key even there: the page does not scroll for it
	[InlineData(Windows.System.VirtualKey.End, 13, 13)]
	[InlineData(Windows.System.VirtualKey.PageDown, 0, 5)]
	[InlineData(Windows.System.VirtualKey.PageDown, 11, 13)]
	[InlineData(Windows.System.VirtualKey.PageUp, 13, 8)]
	[InlineData(Windows.System.VirtualKey.PageUp, 2, 0)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadDown, 3, 4)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadUp, 3, 2)]
	[InlineData(Windows.System.VirtualKey.GamepadLeftThumbstickDown, 3, 4)]
	[InlineData(Windows.System.VirtualKey.GamepadLeftThumbstickUp, 3, 2)]
	public void TheKeys_WalkALongShowsSeasons(Windows.System.VirtualKey key, int at, int to) =>
		Assert.Equal(to, EditorialSeasonsPanel.LineFor(key, at, count: 14, page: 5));

	[Theory]
	[InlineData(Windows.System.VirtualKey.Up, 0)]                 // the ends: the page's own way out of the panel, as before
	[InlineData(Windows.System.VirtualKey.Down, 13)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadUp, 0)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadDown, 13)]
	[InlineData(Windows.System.VirtualKey.Left, 5)]               // not the list's keys
	[InlineData(Windows.System.VirtualKey.Right, 5)]
	[InlineData(Windows.System.VirtualKey.Tab, 5)]
	[InlineData(Windows.System.VirtualKey.Enter, 5)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadLeft, 5)]
	[InlineData(Windows.System.VirtualKey.Home, -1)]              // the keyboard is not on a line
	[InlineData(Windows.System.VirtualKey.End, 14)]
	public void TheKeysTheListLeavesAlone(Windows.System.VirtualKey key, int at) =>
		Assert.Null(EditorialSeasonsPanel.LineFor(key, at, count: 14, page: 5));

	/// <summary>
	/// 1.23.7: the D-pad's Up and Down stayed on the list's first and last line (and in a window under 1400 px, where nothing is
	/// beside the panel, no direction left the list); the arrow keys stopped there too. From its ends they go out to the page.
	/// </summary>
	[Theory]
	[InlineData(Windows.System.VirtualKey.Up, 0, 14, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadUp, 0, 14, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up)]
	[InlineData(Windows.System.VirtualKey.GamepadLeftThumbstickUp, 0, 14, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up)]
	[InlineData(Windows.System.VirtualKey.Down, 13, 14, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadDown, 13, 14, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down)]
	[InlineData(Windows.System.VirtualKey.GamepadLeftThumbstickDown, 13, 14, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down)]
	[InlineData(Windows.System.VirtualKey.Up, 0, 1, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up)]       // one season: both ways out
	[InlineData(Windows.System.VirtualKey.GamepadDPadDown, 0, 1, Microsoft.UI.Xaml.Input.FocusNavigationDirection.Down)]
	public void UpAndDown_LeaveTheSeasons_FromTheirEnds(Windows.System.VirtualKey key, int at, int count, Microsoft.UI.Xaml.Input.FocusNavigationDirection way) =>
		Assert.Equal(way, EditorialSeasonsPanel.WayOut(key, at, count));

	[Theory]
	[InlineData(Windows.System.VirtualKey.Up, 1, 14)]                // inside the list: the lines' own
	[InlineData(Windows.System.VirtualKey.Down, 12, 14)]
	[InlineData(Windows.System.VirtualKey.GamepadDPadUp, 13, 14)]    // the wrong end
	[InlineData(Windows.System.VirtualKey.GamepadDPadDown, 0, 14)]
	[InlineData(Windows.System.VirtualKey.Home, 0, 14)]              // the list's own keys stay in it
	[InlineData(Windows.System.VirtualKey.End, 13, 14)]
	[InlineData(Windows.System.VirtualKey.PageUp, 0, 14)]
	[InlineData(Windows.System.VirtualKey.PageDown, 13, 14)]
	[InlineData(Windows.System.VirtualKey.Left, 0, 14)]              // sideways is the page's (WinUI's own search)
	[InlineData(Windows.System.VirtualKey.GamepadDPadRight, 13, 14)]
	[InlineData(Windows.System.VirtualKey.Up, -1, 14)]               // the keyboard is not on a line
	[InlineData(Windows.System.VirtualKey.Down, 14, 14)]
	[InlineData(Windows.System.VirtualKey.Up, 0, 0)]
	public void OtherKeysAndLines_StayInTheSeasons(Windows.System.VirtualKey key, int at, int count) =>
		Assert.Null(EditorialSeasonsPanel.WayOut(key, at, count));

	/// <summary>
	/// 1.23.7 (the final review's hypothesis, true): with the keyboard on any season line the list never went to the season shown,
	/// so a season picked off screen from another line (Narrator's Select) stayed off screen. It goes there after a pick; a
	/// rebuild or another width still leaves a walk along the lines alone.
	/// </summary>
	[Theory]
	[InlineData(11, -1, false, true)]   // the keyboard elsewhere on the page: as before
	[InlineData(11, -1, true, true)]
	[InlineData(13, 0, true, true)]     // picked from another line: the fix
	[InlineData(13, 0, false, false)]   // a walk along the lines, the seasons made again: left alone
	[InlineData(13, 13, false, true)]   // the keyboard on the season shown
	[InlineData(-1, -1, true, false)]   // no season shown
	[InlineData(-1, 3, true, false)]
	public void TheList_GoesToTheSeasonShown_UnlessTheKeyboardWalksIt(int shown, int keyboard, bool picked, bool goes) =>
		Assert.Equal(goes, EditorialSeasonsPanel.Follows(shown, keyboard, picked));

	/// <summary>
	/// 1.23.8 (the 1.23.7 review's item 4): Enter on a season line and Down at once. The keyboard had walked on by the time the
	/// list went to the picked season, and was pulled back to it. A season picked on the line the keyboard was on leaves a walk
	/// that follows alone; one picked from another line (a screen reader's Select) still takes the list and the keyboard.
	/// The running app: then-1236-overlap.ps1, part seasonwalk.
	/// </summary>
	[Theory]
	[InlineData(0, 3, true, true, false)]     // Enter on Season 1, then three Downs: the walk is left alone (the fix)
	[InlineData(0, 3, true, false, true)]     // picked from another line: the list goes there, as in 1.23.7
	[InlineData(0, 0, true, true, true)]      // picked on its line, the keyboard still there: shown (once the mouse is gone, for a click)
	[InlineData(0, -1, true, true, true)]     // picked on its line, the keyboard gone from the list since
	[InlineData(0, 3, false, true, false)]    // no pick: a walk, whatever the last pick was
	[InlineData(-1, 3, true, true, false)]    // no season shown
	public void ASeasonPickedOnTheKeyboardsOwnLine_LeavesAWalkThatFollowsAlone(int shown, int keyboard, bool picked, bool pickedThere, bool goes) =>
		Assert.Equal(goes, EditorialSeasonsPanel.Follows(shown, keyboard, picked, pickedThere));

	/// <summary>
	/// 1.23.8: the panel says where each pick was made, puts off only the pass right after a click, and Up from its first line
	/// goes on to the top bar when the page has nothing above (a window 1400 px wide or wider). The running app:
	/// then-1236-overlap.ps1, parts seasonmouse (the gate's overlap1238), seasonwalk and seasonpad.
	/// </summary>
	[Fact]
	public void TheSeasonsPanel_PutsOffOnlyThePassAfterAClick_AndKnowsWhereAPickWasMade()
	{
		var code = Source("Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml.cs");
		var show = code[code.IndexOf("private void ShowSelectedLine()", StringComparison.Ordinal)..code.IndexOf("internal static bool Follows(", StringComparison.Ordinal)];
		// the mouse's focus on the picked line stops the list only at the pass right after the pick (picked), through PointerRest
		Assert.Contains("if (_rest.Hold(picked && keyboard == index && tabs[index].FocusState == FocusState.Pointer))", show);
		Assert.DoesNotContain("if (keyboard == index && tabs[index].FocusState == FocusState.Pointer)", show);
		Assert.Contains("_rest = new FluentFin.Controls.PointerRest(LinesScroller, ShowSelectedLine, scroller: LinesScroller, vertical: true, wheel: true);", code);
		// where the pick was made: on the line with the keyboard, or not
		Assert.Contains("_pickedOnItsLine = ((EditorialTabButton)sender).FocusState != FocusState.Unfocused ? line.Season.Id : null;", code);
		Assert.Contains("_pickedThere = shown is not null && shown == _pickedOnItsLine;", code);
		Assert.Contains("!Follows(index, keyboard, picked, there)", show);
		// Up from the first line: the page first, then the whole window (the top bar)
		var keys = code[code.IndexOf("private void Lines_KeyDown(", StringComparison.Ordinal)..];
		Assert.Contains("|| (direction == Microsoft.UI.Xaml.Input.FocusNavigationDirection.Up && FluentFin.Controls.CardGrid.MoveFocusOut(tabs[at], direction, exclude: this, beyondPage: true));", keys);
		Assert.Contains("SearchRoot = beyondPage ? root : PageOf(from) ?? root", Source("Controls", "CardGrid.cs"));
	}

	[Fact]
	public void TheRealPointerAndTheHarnessPointer_GoThroughTheSameEntryPoints()
	{
		// 1.23.8 (the review's m1): the off-screen gate cannot raise a real pointer event (WinUI reads pointer input, which
		// nothing can post on a desktop nobody sees), so the gate proves what the entry points do, and this proves that each
		// real event is wired to its entry point and that the harness's pointer calls the same ones. A handler taken out, or
		// one given a body of its own, fails here.
		var code = Source("Controls", "PointerRest.cs");
		foreach (var wired in new[]
		{
			"area.PointerEntered += (_, e) => Entered(IsTouch(e));",
			"area.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => Moved(IsTouch(e))), true);",
			"area.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => Pressed(IsTouch(e), e.OriginalSource as DependencyObject)), true);",
			"area.PointerExited += (_, _) => Exited();",
			"area.PointerCanceled += (_, _) => Canceled();",
			"scroller.ViewChanged += (_, e) => Scrolled(e.IsIntermediate);",
		})
		{
			Assert.Contains(wired, code);
		}

		var hover = code[code.IndexOf("internal static void HarnessHover(", StringComparison.Ordinal)..code.IndexOf("internal static void HarnessPressed(", StringComparison.Ordinal)];
		Assert.Contains("rest.Exited();", hover);
		Assert.Contains("rest.Entered(touch: false);", hover);
		Assert.Contains("rest.Moved(touch: false);", hover);
		Assert.DoesNotContain("Over(", hover); // not the step behind the entry points
		var press = code[code.IndexOf("internal static void HarnessPressed(", StringComparison.Ordinal)..code.IndexOf("private static bool IsInside(", StringComparison.Ordinal)];
		Assert.Contains("rest.Pressed(touch: !rest._over, hit);", press);
		Assert.DoesNotContain("_pressed", press);
		// and the hook itself calls them at a move and at a press
		var hook = Source("Services", "HarnessPointer.cs");
		Assert.Contains("PointerRest.HarnessHover(hit);", hook);
		Assert.Contains("PointerRest.HarnessPressed(hit);", hook);
		// the review's m3: no settle once the window is closing, whichever way it was asked for (the timer, the pointer leaving, a key)
		var settle = code[code.IndexOf("private void Settle()", StringComparison.Ordinal)..code.IndexOf("internal static void HarnessHover(", StringComparison.Ordinal)];
		Assert.True(settle.IndexOf("if (App.IsClosing)", StringComparison.Ordinal) is int guard and >= 0 && guard < settle.IndexOf("_settle();", StringComparison.Ordinal));
	}

	[Fact]
	public void TheStrip_NotesAPressOnlyOnASeason_AndShowsAllOfItselfWithTheKeyboardElsewhere()
	{
		var code = Source("Controls", "CurrentInView.cs");
		// the review's M1, second path: a press on the strip's arrow notes no place to put the strip back to
		Assert.Contains("if (on is not null && Holds(picker, on))", code);
		Assert.Contains("pressedAt = null;", code[code.IndexOf("browsed: () =>", StringComparison.Ordinal)..]);
		// the second review's Major: where the user browsed to is noted, and a pass that would bring the strip to the current
		// season (the strip's own new width when the episodes arrive) leaves it there; a key in the strip and the page left end it
		Assert.Contains("browsed = shown is null ? null : new StripReveal.Browse(shown, page.ActualWidth);", code);
		var show = code[code.IndexOf("void Show(bool always)", StringComparison.Ordinal)..code.IndexOf("rest = new PointerRest(", StringComparison.Ordinal)];
		Assert.True(show.IndexOf("if (StripReveal.StaysBrowsed(browsed, key, page.ActualWidth))", StringComparison.Ordinal) is int stays and >= 0
			&& stays < show.IndexOf("picker.UpdateLayout();", StringComparison.Ordinal));
		Assert.Contains("browsed = null; // the keyboard is in use in the strip", code);
		Assert.Contains("browsed = null; // the page shown again", code);
		// the second review's Minor 1: a glide under way at the pick is no browse after it
		var rest = Source("Controls", "PointerRest.cs");
		Assert.Contains("_gliding = _moving;", rest);
		Assert.Contains("StripReveal.AfterAScroll(_was, now, _expected, _gliding, intermediate)", rest);
		// the pin's own move is told to PointerRest, so it is not taken for the user's scroll
		Assert.Contains("rest.Expect(moves ? pin.Offset : null);", code);
		// the review's m2: the keyboard on another season: the trim of an earlier pass is taken back before the strip is left alone
		var among = code[code.IndexOf("private static bool RevealAmong(", StringComparison.Ordinal)..];
		var alone = among[among.IndexOf("if (Focused(scroller) is { } on && !Holds(item, on))", StringComparison.Ordinal)..];
		Assert.True(alone.IndexOf("Trim(scroller, 0);", StringComparison.Ordinal) is int trim and >= 0 && trim < alone.IndexOf("return true;", StringComparison.Ordinal));
	}

	[Fact]
	public void APageOfLines_IsThoseThatShowWhole()
	{
		Assert.Equal(5, EditorialSeasonsPanel.PageOf(EditorialSeasonsPanel.LinesCap(14, underWords: false)));
		Assert.Equal(3, EditorialSeasonsPanel.PageOf(EditorialSeasonsPanel.LinesCap(14, underWords: true)));
		Assert.Equal(1, EditorialSeasonsPanel.PageOf(20)); // never none: the key always moves
		Assert.Equal(1, EditorialSeasonsPanel.PageOf(0));
		// a page key never goes past an end, whatever the page
		Assert.Equal(13, EditorialSeasonsPanel.LineFor(Windows.System.VirtualKey.PageDown, 12, 14, 50));
		Assert.Equal(0, EditorialSeasonsPanel.LineFor(Windows.System.VirtualKey.PageUp, 1, 14, 0));
	}

	/// <summary>
	/// m4: the list opened about centered on the season shown, at an offset mid-line: the first line showing was sliced under the
	/// SEASONS heading. It rests on a line's top; only a line that shows whole nowhere else rests at the list's end.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TheSeasonsList_OpensOnALinesTop_WithTheSeasonShownWholeInIt(bool underWords)
	{
		const double pitch = EditorialSeasonsPanel.Line + EditorialSeasonsPanel.LineGap;
		var viewport = EditorialSeasonsPanel.LinesCap(14, underWords);
		var scrollable = (2 * EditorialSeasonsPanel.RingRoom) + (14 * EditorialSeasonsPanel.Line) + (13 * EditorialSeasonsPanel.LineGap) - viewport;
		for (var index = 0; index < 14; index++)
		{
			var to = EditorialSeasonsPanel.OpenOffset(index, viewport, scrollable);
			var top = EditorialSeasonsPanel.RingRoom + (index * pitch);
			Assert.InRange(to, 0, scrollable);
			Assert.True(top >= to && top + EditorialSeasonsPanel.Line <= to + viewport, $"season {index + 1} is whole in view at {to}");
			// on a line's top: no line is cut by the list's upper edge, not by a pixel (a multiple of the pitch left 1 px of the
			// line before showing: the first run of the gate on this fix)
			var onALine = Enumerable.Range(0, 14).All(i =>
				EditorialSeasonsPanel.RingRoom + (i * pitch) >= to || EditorialSeasonsPanel.RingRoom + (i * pitch) + EditorialSeasonsPanel.Line <= to);
			// the last line shows whole only at the list's end (the cap ends mid-line)
			Assert.True(onALine || (index == 13 && to == scrollable), $"season {index + 1}: {to}");
		}

		// the hunt's show, season 12: lines 9 to 13 whole beside the words (it was at the list's end, 546, season 9 cut in half)
		if (!underWords)
		{
			Assert.Equal((8 * pitch) + 1, EditorialSeasonsPanel.OpenOffset(11, viewport, scrollable));
			Assert.Equal(546, scrollable);
		}

		Assert.Equal(0, EditorialSeasonsPanel.OpenOffset(11, 0, scrollable));  // not laid out
		Assert.Equal(0, EditorialSeasonsPanel.OpenOffset(11, viewport, 0));    // nothing to scroll
		Assert.Equal(0, EditorialSeasonsPanel.OpenOffset(-1, viewport, scrollable));
	}

	/// <summary>
	/// m5: the seasons are made again whenever an episode changes (one marked watched). Each theme's strip or list goes to the
	/// current season only when that is another season, at another width, or when the page is shown; seasons browsed with the
	/// mouse stay where they are otherwise. The running app: then-1236-overlap.ps1, part seasonstay.
	/// </summary>
	[Fact]
	public void TheSeasons_GoToTheCurrentOne_OnlyWhenItOrTheWidthChanges()
	{
		// Editorial's list
		var panel = Source("Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml.cs");
		Assert.Contains("var reveal = !same || shown != _shownSeason;", panel);
		Assert.Contains("if (shown != _shownSeason)\n\t\t{\n\t\t\t_picked = true;", panel); // 1.23.7: only another season takes the list from the keyboard's line
		Assert.Contains("FitLines(reveal);", panel);
		Assert.Contains("Loaded += (_, _) => FitLines();", panel); // shown again: it goes there
		var fit = panel[panel.IndexOf("private void FitLines(bool reveal = true)", StringComparison.Ordinal)..panel.IndexOf("private void ShowSelectedLine()", StringComparison.Ordinal)];
		Assert.Contains("if (reveal)\n\t\t{\n\t\t\tDispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowSelectedLine);", fit);

		// Drive-in's tubes
		var helper = Source("Controls", "CurrentInView.cs");
		// 1.23.7: by the current season and the seasons it is among (a refresh that adds a season brings the strip to it again)
		Assert.Contains("var key = StripReveal.Key(list![index].Dto.Id, list.Select(p => p.Dto.Id));", helper);
		Assert.Contains("if (!always && key == shown)", helper);
		Assert.Contains("shown = key;", helper);
		// 1.23.7: the room at the strip's ends is its content's margin (the scroller keeps its size: no new width, no loop)
		Assert.Contains("var rest = StripReveal.Rest(plain, viewport, extent, cells, at);", helper);
		Assert.Contains("strip.Margin = new Thickness(lead, had.Top, trail, had.Bottom);", helper);
		// 1.23.8: what the strip shows less of itself at its far end is the scroller's padding, never its size
		Assert.Contains("scroller.Padding = new Thickness(had.Left, had.Top, trim, had.Bottom);", helper);
		Assert.Contains("var viewport = scroller.ViewportWidth + scroller.Padding.Right;", helper);
		Assert.DoesNotContain("scroller.Margin", helper);
		Assert.DoesNotContain("scroller.Width", helper);
		// 1.23.7's rule for the keyboard on the current season's own tube, and 1.23.8's for a season picked with the mouse, are
		// held by the running app (then-1236-overlap.ps1, parts seasonkeypick and seasonmouse), not by the source's text
		Assert.Contains("Later(always: false); // the pills are made anew", helper);
		Assert.Equal(2, helper.Split("Later(always: true);").Length - 1); // a new width, and the page shown

		// Cinematic's tabs: the same tabs shown again go there only for another tab; tabs made anew always
		var strip = Source("Themes", "Cinematic", "Controls", "CinematicTabStrip.cs");
		var inPlace = strip[strip.IndexOf("public void SetTabs(", StringComparison.Ordinal)..strip.IndexOf("var focusedAt =", StringComparison.Ordinal)];
		Assert.Contains("RevealSelectedLater(always: false);", inPlace);
		Assert.Contains("RevealSelectedLater(); // 1.23.6", strip[strip.IndexOf("var focusedAt =", StringComparison.Ordinal)..]);
		Assert.Contains("_revealedFor = KeyOf(button.Tab);", strip);
	}

	[Fact]
	public void ACinematicTab_IsKnownByWhatItStandsFor_NotByItsWords()
	{
		var id = Guid.NewGuid();
		var first = new FluentFin.Themes.Cinematic.Controls.CinematicTab("Season 12", "Season 12, 2 of 4 watched", true, new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = id });
		// the same season made again, its words changed by the mark (3 of 4 watched)
		var again = new FluentFin.Themes.Cinematic.Controls.CinematicTab("Season 12", "Season 12, 3 of 4 watched", true, new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = id });
		var other = new FluentFin.Themes.Cinematic.Controls.CinematicTab("Season 12", "Season 12", true, new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Guid.NewGuid() });
		Assert.Equal(FluentFin.Themes.Cinematic.Controls.CinematicTabStrip.KeyOf(first), FluentFin.Themes.Cinematic.Controls.CinematicTabStrip.KeyOf(again));
		Assert.NotEqual(FluentFin.Themes.Cinematic.Controls.CinematicTabStrip.KeyOf(first), FluentFin.Themes.Cinematic.Controls.CinematicTabStrip.KeyOf(other));
		// a tab that stands for no item (the library's sections): its label
		Assert.Equal("All", FluentFin.Themes.Cinematic.Controls.CinematicTabStrip.KeyOf(new FluentFin.Themes.Cinematic.Controls.CinematicTab("All", "All titles", true, "preset")));
		Assert.Null(FluentFin.Themes.Cinematic.Controls.CinematicTabStrip.KeyOf(null));
	}
}
