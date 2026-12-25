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
		var opacity = double.Parse((string)shade.Attribute("Opacity")!, System.Globalization.CultureInfo.InvariantCulture);
		Assert.InRange(opacity, 0.85, 0.95); // a white picture comes down to about the window's own ground; never a solid bar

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

		var code = Source("Themes", "Editorial", "Controls", "EditorialSeasonsPanel.xaml.cs");
		var keys = code.IndexOf("private void Lines_KeyDown(", StringComparison.Ordinal);
		var show = code[code.IndexOf("private void ShowSelectedLine()", StringComparison.Ordinal)..keys];
		// a scroll viewer takes Up and Down for itself: the lines answer first, only while the list scrolls, and never at its ends
		Assert.Contains("Lines.KeyDown += Lines_KeyDown;", code);
		Assert.Contains("if (e.Handled || step == 0 || !(LinesScroller.ScrollableHeight > 0))", code[keys..]);
		Assert.Contains("if (to - step >= 0 && to >= 0 && to < tabs.Count)", code[keys..]);
		Assert.Contains("LinesScroller.ChangeView(null, to, null, disableAnimation: true);", show);
		Assert.DoesNotContain(".Focus(", show);
		Assert.DoesNotContain("StartBringIntoView", show);
		Assert.Contains("tabs.Any(t => t.FocusState != FocusState.Unfocused)", show);
		// the pages say where the panel sits
		foreach (var page in new[] { "EditorialSeriesPage.xaml.cs", "EditorialSeasonPage.xaml.cs" })
		{
			Assert.Contains("SeasonsPanel.IsUnderWords = narrow;", Source("Themes", "Editorial", "Views", page));
		}
	}
}
