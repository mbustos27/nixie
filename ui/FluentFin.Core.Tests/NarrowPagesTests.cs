using System.Xml.Linq;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-m2): the pages at the window's least width (500 px). Every page was fine at 1280 x 720, the
/// half and the quarter; at 500 the film and episode pages' Audio and Subtitle choosers ran past the window's edge, Home's hero
/// pager lay over More info, a library's Filter was cut and View gone, and Editorial's film page hid Watched, Favourite and More.
/// </summary>
public sealed class NarrowPagesTests
{
	[Fact]
	public void The_heros_pager_goes_under_the_buttons_only_when_they_would_reach_it()
	{
		// a 1280 px hero: Play and More info at 48, 230 wide; the pager 150 wide, 48 from the right edge
		Assert.False(HeroLayout.PagerBelow(1280, 48, 230, 150, 48));
		Assert.False(HeroLayout.PagerBelow(958, 48, 230, 150, 48));
		// 500 px: 48 + 230 + 16 reaches past 500 - 48 - 150
		Assert.True(HeroLayout.PagerBelow(484, 48, 230, 150, 48));
		// exactly the gap apart: still beside; a pixel nearer: below
		Assert.False(HeroLayout.PagerBelow(48 + 230 + HeroLayout.PagerGap + 150 + 48, 48, 230, 150, 48));
		Assert.True(HeroLayout.PagerBelow(48 + 230 + HeroLayout.PagerGap + 150 + 47, 48, 230, 150, 48));
		// one slide: no pager, nothing moves
		Assert.False(HeroLayout.PagerBelow(300, 48, 230, 0, 48));

		// the words keep their margin beside it, and stand clear above it under it
		Assert.Equal(36, HeroLayout.WordsBottom(36, pagerBelow: false, pagerBottom: 36, pagerHeight: 44));
		Assert.Equal(36 + 44 + (HeroLayout.PagerGap / 2), HeroLayout.WordsBottom(36, pagerBelow: true, pagerBottom: 36, pagerHeight: 44));
		// never lower than their own margin
		Assert.Equal(400, HeroLayout.WordsBottom(400, pagerBelow: true, pagerBottom: 36, pagerHeight: 44));
	}

	[Fact]
	public void The_library_toolbar_is_compact_only_in_a_narrow_window()
	{
		Assert.True(LibraryBrowse.CompactToolbar(500));
		Assert.True(LibraryBrowse.CompactToolbar(640));
		Assert.False(LibraryBrowse.CompactToolbar(LibraryBrowse.CompactToolbarBelow));
		Assert.False(LibraryBrowse.CompactToolbar(958)); // the half of a 1080p screen: as it was
		Assert.False(LibraryBrowse.CompactToolbar(1920));
		Assert.False(LibraryBrowse.CompactToolbar(0)); // not laid out yet: as it was

		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Controls", "LibraryToolbar.xaml.cs"));
		Assert.Contains("LibraryBrowse.CompactToolbar(_root?.Size.Width ?? 0)", code);
		Assert.Contains("SortText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;", code);
		Assert.Contains("root.Changed -= OnRootChanged;", code);

		// Editorial: the big title and its arc leave no room beside them at 500 px (View was cut off): the toolbar goes under the
		// title, and the presets leave More filters its room
		var editorial = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Themes", "Editorial", "Views", "EditorialLibraryPage.xaml.cs"));
		Assert.Contains("var tiny = LibraryBrowse.CompactToolbar(width);", editorial);
		Assert.Contains("Grid.SetRow(SortFilterBar, tiny ? 1 : 0);", editorial);
		Assert.Contains("Grid.SetColumnSpan(SortFilterBar, tiny ? 3 : 1);", editorial);
	}

	/// <summary>The choosers shrink to the column they are in (a least width of 200, not 360), in every theme's film and episode page.</summary>
	[Theory]
	[InlineData("Views", "MoviePage.xaml")]
	[InlineData("Views", "EpisodePage.xaml")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInMoviePage.xaml")]
	[InlineData("Themes", "DriveIn", "Views", "DriveInEpisodePage.xaml")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicMoviePage.xaml")]
	[InlineData("Themes", "Cinematic", "Views", "CinematicEpisodePage.xaml")]
	public void The_audio_and_subtitle_choosers_fit_a_narrow_window(params string[] path)
	{
		var doc = XDocument.Load(Path.Combine([RepoRoot, "FluentFin", .. path]));
		var choosers = doc.Descendants().Where(e => e.Name.LocalName == "ComboBox"
			&& e.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.Name")?.Value is "Audio" or "Subtitle").ToList();
		Assert.Equal(2, choosers.Count);
		Assert.All(choosers, c =>
		{
			Assert.True(double.Parse((string?)c.Attribute("MinWidth") ?? "0") <= 200, $"{string.Join('/', path)}: MinWidth {(string?)c.Attribute("MinWidth")}");
			Assert.NotNull(c.Attribute("MaxWidth"));
		});
	}

	[Fact]
	public void Editorials_item_actions_wrap_and_every_hero_keeps_its_pager_clear()
	{
		var header = XDocument.Load(Path.Combine(RepoRoot, "FluentFin", "Themes", "Editorial", "Controls", "EditorialItemHeader.xaml"));
		var strip = header.Descendants().Single(e => (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ButtonStrip");
		Assert.Equal("WrapPanel", strip.Name.LocalName);

		foreach (var hero in new[] { Path.Combine("Controls", "HomeHero.xaml.cs"), Path.Combine("Themes", "Cinematic", "Controls", "CinematicHero.xaml.cs"), Path.Combine("Themes", "DriveIn", "Controls", "OutdoorScreen.xaml.cs") })
		{
			var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", hero));
			Assert.Contains("HeroLayout.PagerBelow(", code);
			Assert.Contains("Actions.SizeChanged += (_, _) => FitPager();", code);
			if (!hero.Contains("DriveIn", StringComparison.Ordinal))
			{
				// the words stand above the pager under the buttons
				Assert.Contains("HeroLayout.WordsBottom(", code);
			}
		}
	}

	/// <summary>
	/// The review round of wip/1122-window: Drive-in's screen is short (226 high at 500 px) and its words fill it, so raised over the
	/// pager they had no room and stayed; the pager still lay over More info and the time left (the gate never saw it: its dots are
	/// "Feature n of m", not "Slide"). There the pager goes to the screen's top right corner, in the kicker's place.
	/// </summary>
	[Fact]
	public void Drive_ins_pager_goes_to_the_top_corner_when_the_buttons_would_reach_it()
	{
		var code = File.ReadAllText(Path.Combine(RepoRoot, "FluentFin", "Themes", "DriveIn", "Controls", "OutdoorScreen.xaml.cs"));
		// the screen by its name: through Words.Parent (still null in the constructor) the hook was never made, and a narrower
		// window never moved the pager (2b's fit never ran: the app's log showed it)
		var ctor = code[code.IndexOf("public OutdoorScreen()", StringComparison.Ordinal)..];
		ctor = ctor[..ctor.IndexOf("ApplySize();", StringComparison.Ordinal)];
		Assert.Contains("Surface.SizeChanged += (_, _) => FitPager();", ctor);
		Assert.DoesNotContain(".Parent is", ctor);
		var fit = code[code.IndexOf("private void FitPager()", StringComparison.Ordinal)..];
		fit = fit[..fit.IndexOf("private void ApplyHighContrast()", StringComparison.Ordinal)];
		Assert.Contains("var top = HeroLayout.PagerBelow(Surface.ActualWidth, Words.Margin.Left, Actions.ActualWidth, pager, _pagerMargin.Right);", fit);
		Assert.Contains("var margin = top ? new Thickness(0, _pagerMargin.Bottom, _pagerMargin.Right, 0) : _pagerMargin;", fit);
		Assert.Contains("SlideControls.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;", fit);
		Assert.Contains("Kicker.Visibility = top ? Visibility.Collapsed : Visibility.Visible;", fit);
		Assert.DoesNotContain("Words.Margin = ", fit);
	}

	private static string RepoRoot { get; } = FindRepoRoot();

	private static string FindRepoRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}
}
