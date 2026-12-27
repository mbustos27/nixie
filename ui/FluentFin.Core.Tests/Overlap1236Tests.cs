using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.6 (the text-over-picture hunt): the rules behind its fixes that are plain arithmetic or plain XAML. SEASON-1: a
/// strip of seasons rests with the current one on screen (<see cref="StripReveal"/>). DI-2, CI-1, ED-1: a side scrim follows its
/// words' right edge (<see cref="WordsScrim"/>). The running app: tools\ui-harness\offscreen\then-1236-overlap.ps1.
/// </summary>
public sealed class Overlap1236Tests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Source(params string[] parts) =>
		File.ReadAllText(Path.Combine([HomeAndLibraryXamlTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	// ---- SEASON-1

	[Fact]
	public void TheHuntsCase_Season12Of14_IsBroughtOnScreen_WithRoomEitherSide()
	{
		// 14 tabs of 96 px and 6 px gaps in a 620 px strip: season 12 starts at 1122, the strip showed 0 to 620
		const double tab = 96, gap = 6, viewport = 620;
		var extent = (14 * tab) + (13 * gap);
		var left = 11 * (tab + gap);
		Assert.False(StripReveal.IsInView(left, tab, 0, viewport));

		var offset = StripReveal.Offset(left, tab, 0, viewport, extent);

		Assert.True(StripReveal.IsInView(left, tab, offset, viewport));
		// the least move: the tab at the right, its neighbor's edge after it
		Assert.Equal(left + tab + StripReveal.Peek - viewport, offset);
		Assert.InRange(offset, 0, extent - viewport);
	}

	[Theory]
	// left, width, offset, viewport, extent, expected
	[InlineData(0, 96, 0, 620, 1422, 0)]            // the first season: the strip's start
	[InlineData(204, 96, 0, 620, 1422, 0)]          // in view with room: nothing moves
	[InlineData(204, 96, 400, 620, 1422, 160)]      // left of the view: back, with room before it
	[InlineData(1326, 96, 0, 620, 1422, 802)]       // the last season: the strip's end (no room past it to keep)
	[InlineData(300, 96, 0, 620, 500, 0)]           // a strip that fits never moves
	[InlineData(300, 96, 50, 0, 1422, 50)]          // not laid out yet: left alone
	public void TheStripsOffset(double left, double width, double offset, double viewport, double extent, double expected) =>
		Assert.Equal(expected, StripReveal.Offset(left, width, offset, viewport, extent));

	[Fact]
	public void AnItemWiderThanTheStrip_ShowsFromItsLeftEdge()
	{
		var offset = StripReveal.Offset(left: 500, width: 300, offset: 0, viewport: 200, extent: 2000);
		Assert.Equal(500, offset);
	}

	// ---- the release review's m3: no season cut to another season's number

	/// <summary>Drive-in's 14 seasons as the app lays them out: a tube is 42 px, two are 82, 6 px between seasons.</summary>
	private static List<(double Left, double Width)> Tubes()
	{
		var items = new List<(double Left, double Width)>();
		var left = 0d;
		for (var season = 1; season <= 14; season++)
		{
			var width = season < 10 ? 42d : 82d;
			items.Add((left, width));
			left += width + 6;
		}

		return items;
	}

	/// <summary>What shows of a season of two tubes cut by an edge of the view, if one is; 0 if none is.</summary>
	private static double CutTwoTubes(List<(double Left, double Width)> items, double offset, double viewport)
	{
		foreach (var (left, width) in items.Where(i => i.Width > 60))
		{
			if (offset > left && offset < left + width)
			{
				return left + width - offset;
			}

			if (offset + viewport > left && offset + viewport < left + width)
			{
				return offset + viewport - left;
			}
		}

		return 0;
	}

	[Theory]
	[InlineData(386)] // the show's page at 1100 px: season 13 showed its first tube (38 px) and read as season 1
	[InlineData(527)] // the season's page
	public void Season12Of14_RestsWithNoSeasonCutToAnotherNumber(double viewport)
	{
		var items = Tubes();
		var extent = items[^1].Left + items[^1].Width;
		var (left, width) = items[11];
		var plain = StripReveal.Offset(left, width, 0, viewport, extent);
		Assert.Equal(38, CutTwoTubes(items, plain, viewport)); // what 1.23.6's first cut showed: all of one tube

		var offset = StripReveal.Settle(plain, viewport, extent, items, 11);

		Assert.Equal(plain - 13, offset); // the least move: 13 px back
		Assert.True(StripReveal.IsInView(left, width, offset, viewport));
		Assert.InRange(CutTwoTubes(items, offset, viewport), 1, StripReveal.CutShare * 42); // less than most of a tube
	}

	[Fact]
	public void AtEveryWidth_AndEverySeason_TheStripRestsWithTheSeasonWhole_AndNoNumberCut()
	{
		var items = Tubes();
		var extent = items[^1].Left + items[^1].Width;
		var found = 0; // the cases with no such place
		for (var viewport = 180d; viewport <= 860; viewport += 7)
		{
			for (var current = 0; current < items.Count; current++)
			{
				foreach (var from in new[] { 0d, extent - viewport })
				{
					var (left, width) = items[current];
					var plain = StripReveal.Offset(left, width, from, viewport, extent);
					var offset = StripReveal.Settle(plain, viewport, extent, items, current);
					Assert.InRange(offset, 0, extent - viewport);
					Assert.True(StripReveal.IsInView(left, width, offset, viewport), $"season {current + 1} at {viewport}");
					// both edges: what shows of a season of two tubes cut by either is under most of a tube, or all but a pixel
					bool Good(double at) => items.Where(i => i.Width > 60).All(i =>
						(!(at > i.Left && at < i.Left + i.Width) || i.Left + i.Width - at is <= StripReveal.CutShare * 42 or >= 81)
						&& (!(at + viewport > i.Left && at + viewport < i.Left + i.Width) || at + viewport - i.Left is <= StripReveal.CutShare * 42 or >= 81));
					if (!Good(offset))
					{
						// left as it came only where no place nearby shows the season whole with no number cut (a strip so narrow that
						// the last season fits it one way only)
						found++;
						Assert.Equal(plain, offset);
						for (var by = -124d; by <= 124; by++)
						{
							var at = plain + by;
							Assert.False(at >= 0 && at <= extent - viewport && StripReveal.IsInView(left, width, at, viewport) && Good(at), $"season {current + 1} at {viewport}: {at} would do");
						}
					}
				}
			}
		}

		// the exception, not the rule (157 as written: widths at which two seasons of two tubes are cut at both edges whatever the place)
		Assert.True(found <= 2744 / 10, $"{found} of 2,744 cases have no such place");
	}

	[Fact]
	public void AStripThatRestsWell_OrFits_OrIsNotLaidOut_IsLeftWhereItIs()
	{
		var items = Tubes();
		var extent = items[^1].Left + items[^1].Width;
		Assert.Equal(0, StripReveal.Settle(0, 900, extent, items, 3));       // it fits
		Assert.Equal(120, StripReveal.Settle(120, 0, extent, items, 3));     // not laid out
		Assert.Equal(120, StripReveal.Settle(120, 386, extent, [], 0));      // no items known
		Assert.Equal(120, StripReveal.Settle(120, 386, extent, items, 99));  // no such season
		// seasons 3 to 10 whole, the view's edges in the gaps: nothing to do
		Assert.Equal(92, StripReveal.Settle(92, 426, extent, items, 5));
		// seasons of one tube only: a cut tube is a cut tube
		var ones = Enumerable.Range(0, 9).Select(i => (Left: i * 48d, Width: 42d)).ToList();
		Assert.Equal(100, StripReveal.Settle(100, 200, 426, ones, 3));
	}

	[Fact]
	public void TheStripMovesOnly_NeverTheKeyboard_AndIsLeftAloneWhileTheKeyboardIsInIt()
	{
		var helper = Source("Controls", "CurrentInView.cs");
		// no focus, and no bring-into-view (which scrolls the page as well)
		Assert.DoesNotContain(".Focus(", helper);
		Assert.DoesNotContain("StartBringIntoView", helper);
		Assert.Contains("scroller.ChangeView(to, null, null, disableAnimation: true);", helper);
		Assert.Contains("|| HasKeyboard(scroller))", helper);

		// Drive-in's tubes on both pages, Cinematic's season tabs on both pages; the library's sections and the player's tabs not
		foreach (var page in new[] { "DriveInSeriesPage.xaml.cs", "DriveInSeasonPage.xaml.cs" })
		{
			// 1.23.8: with the area a pointer is over when it is over the seasons (a mouse pick settles once the mouse has left it)
			Assert.Contains("FluentFin.Controls.CurrentInView.Keep(this, ViewModel, SeasonTubesScroller, SeasonTubes, SeasonTubesHost);", Source("Themes", "DriveIn", "Views", page));
		}

		foreach (var page in new[] { "CinematicSeriesPage.xaml", "CinematicSeasonPage.xaml" })
		{
			Assert.Contains("x:Name=\"SeasonTabs\" AutomationProperties.Name=\"Seasons\" KeepsSelectedInView=\"True\"", Source("Themes", "Cinematic", "Views", page));
		}

		var views = Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin");
		var keepers = Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories)
			.Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
			.Count(f => File.ReadAllText(f).Contains("KeepsSelectedInView=\"True\"", StringComparison.Ordinal));
		Assert.Equal(2, keepers);
	}

	// ---- DI-2, CI-1, ED-1

	[Theory]
	// the hunt's measured cases: the words' right edge, the picture's width, the theme's reach
	[InlineData(668, 975, WordsScrim.DriveInReach)]         // Drive-in's screen at 1920: 44 + 624 of 975
	[InlineData(588, 884, WordsScrim.DriveInReach)]         // and at 1100
	[InlineData(613, 1100, WordsScrim.CinematicItemReach)]  // Cinematic's film at 1100
	[InlineData(1020, 1100, WordsScrim.EditorialItemReach)] // Editorial's film at 1100
	[InlineData(660, 988, WordsScrim.EditorialHeroReach)]   // Editorial's Home tile at 1100
	public void TheScrimsHoldingPoint_LiesOnTheWordsRightEdge(double wordsRight, double surface, double reach)
	{
		var stretch = WordsScrim.Stretch(wordsRight, surface, reach);

		Assert.True(stretch > 1);
		// the point that was at `reach` of the picture is now at the words' end
		Assert.Equal(wordsRight, reach * stretch * surface, 3);
	}

	[Theory]
	[InlineData(600, 1920, WordsScrim.CinematicReach)]     // a wide window: the words end inside the scrim: as it was
	[InlineData(660, 1750, WordsScrim.EditorialHeroReach)]
	[InlineData(0, 1920, WordsScrim.CinematicReach)]       // not laid out
	[InlineData(600, 0, WordsScrim.CinematicReach)]
	[InlineData(double.NaN, 1000, WordsScrim.CinematicReach)]
	public void WhereTheWordsEndInsideTheScrim_ItIsAsItWas(double wordsRight, double surface, double reach) =>
		Assert.Equal(1, WordsScrim.Stretch(wordsRight, surface, reach));

	[Fact]
	public void WordsAsWideAsThePicture_GetTheScrimOverAllOfIt_AndNoMore()
	{
		Assert.Equal(1 / WordsScrim.CinematicReach, WordsScrim.Stretch(1100, 1100, WordsScrim.CinematicReach), 6);
		Assert.Equal(1 / WordsScrim.CinematicReach, WordsScrim.Stretch(5000, 1100, WordsScrim.CinematicReach), 6);
	}

	/// <summary>
	/// Each reach is a point of its own gradient where the scrim still holds its words over a white picture, and no darker than
	/// that (the review's m1: a picture is shaded no more than its words need). The share of the scrim's near-black at each was
	/// measured on screen (the gate overlap1236): a hero whose dim kicker can run the words' width needs about 73 %, an item page
	/// set by its white title or description 51 to 65 %. Read from the brushes, so a retuned gradient or reach fails here rather
	/// than on screen.
	/// </summary>
	[Theory]
	[InlineData("Cinematic", "Cards.xaml", "CinematicHeroSideScrimBrush", WordsScrim.CinematicReach, 0.70, 0.76)]
	[InlineData("Cinematic", "Cards.xaml", "CinematicHeroSideScrimBrush", WordsScrim.CinematicItemReach, 0.49, 0.55)]
	[InlineData("Editorial", "Editorial.xaml", "EditorialItemScrimBrush", WordsScrim.EditorialItemReach, 0.62, 0.68)]
	[InlineData("Editorial", "Editorial.xaml", "EditorialHeroScrimBrush", WordsScrim.EditorialHeroReach, 0.55, 0.61)]
	public void EachReach_IsWhereItsScrimStillHoldsItsWords_AndNoDarker(string theme, string file, string key, double reach, double least, double most)
	{
		var doc = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", theme, file));
		// the dark theme's brush (the first with the key: Default / Dark)
		var brush = doc.Descendants().First(e => (string?)e.Attribute(Xaml + "Key") == key && e.Name.LocalName == "LinearGradientBrush");
		Assert.InRange(AlphaAt(brush, reach), least, most);
	}

	[Fact]
	public void DriveInsReach_IsWhereItsScrimStillHoldsBodyText()
	{
		var doc = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "DriveIn", "Controls", "OutdoorScreen.xaml"));
		var scrim = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "SideScrim");
		var brush = scrim.Descendants().Single(e => e.Name.LocalName == "LinearGradientBrush");
		// measured: the kicker 5.54:1 at 1100 here (about 62 %); at 0.50 (about 48 %) it was 5.38
		Assert.InRange(AlphaAt(brush, WordsScrim.DriveInReach), 0.59, 0.66);
	}

	/// <summary>
	/// The second review: Drive-in's scrim, stretched whole, ran its fade over the wordless right part of the picture (the right
	/// third's mean fell from 174 to 107 at 1920). Shaped, it is what it was under the words and eases out past them.
	/// </summary>
	[Theory]
	[InlineData(0.685)] // 1920: the words end at 668 of 975
	[InlineData(0.665)] // 1100 on the show's own screen
	[InlineData(0.93)]  // 1100: words nearly as wide as the screen
	public void DriveInsScrim_IsAsStrongUnderTheWordsAsItWasStretched_AndEasesOutPastThem(double share)
	{
		var offsets = WordsScrim.DriveInOffsets(share);
		var alphas = WordsScrim.DriveInAlphas;
		Assert.Equal(alphas.Count, offsets.Count);
		double At(double x)
		{
			for (var i = 1; i < offsets.Count; i++)
			{
				if (x <= offsets[i])
				{
					return alphas[i - 1] + ((alphas[i] - alphas[i - 1]) * (x - offsets[i - 1]) / (offsets[i] - offsets[i - 1]));
				}
			}

			return alphas[^1];
		}

		// the stretched scrim's strength at a point of the words: the drawn gradient at that point times the held point over the share
		double Stretched(double x)
		{
			var at = x * WordsScrim.DriveInHeld / share;
			return at <= 0.42 ? 0.90 - (0.20 * at / 0.42) : 0.70 * (1 - ((at - 0.42) / 0.26));
		}

		for (var part = 0d; part <= 1; part += 0.05)
		{
			Assert.InRange(Math.Abs(Stretched(part * share) - At(part * share)), 0, 0.005); // under the words: point for point
		}

		// past the words: nothing by the fade's length further (never before the 68 % it always ended at)
		var end = Math.Max(0.68, share + WordsScrim.DriveInFade);
		Assert.Equal(end, offsets[^1], 6);
		Assert.Equal(0, alphas[^1]);
		Assert.InRange(WordsScrim.DriveInFade, 0.18, 0.22); // the final review: long enough not to read as an edge
		// the stops in order, and past the words each fall gentler than the one before (no band)
		var falls = Enumerable.Range(2, 3).Select(i => (alphas[i] - alphas[i + 1]) / (offsets[i + 1] - offsets[i])).ToList();
		Assert.True(offsets.Zip(offsets.Skip(1)).All(p => p.First < p.Second), string.Join(", ", offsets));
		Assert.True(falls[0] > falls[1] && falls[1] > falls[2] && falls[2] > 0, string.Join(", ", falls));
		Assert.True(falls[0] < 6, $"the first fall {falls[0]:0.0} per screen width (it was 14 with the 8 % fade that read as an edge)");
		// the stretched scrim was still this strong where the shaped one is gone
		Assert.True(Stretched(end) > 0.25 || end >= 1, $"{Stretched(end):0.00} at {end}");
	}

	[Theory]
	[InlineData(0.30)]
	[InlineData(0.45)]
	[InlineData(0)]
	[InlineData(double.NaN)]
	public void WordsThatEndInsideDriveInsScrim_GetItAsDrawn(double share)
	{
		Assert.Same(WordsScrim.DriveInDrawnOffsets, WordsScrim.DriveInOffsets(share));
	}

	/// <summary>
	/// The final review: the palette paints the scrim's stops by their place (PaletteTheme.Paint, from the colors it read when the
	/// screen first loaded), so the XAML holds all six with their strengths and the code only moves them. A list rebuilt in code
	/// got three stops' colors back by index on the next load (Home is a kept page: film, then Back), and the words' edge went clear.
	/// </summary>
	[Fact]
	public void DriveInsScrim_HasItsSixStopsInTheXaml_OnTheLineTheThreeDrew_AndTheCodeOnlyMovesThem()
	{
		var doc = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "DriveIn", "Controls", "OutdoorScreen.xaml"));
		var brush = doc.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "SideScrim").Descendants().Single(e => e.Name.LocalName == "LinearGradientBrush");
		var stops = brush.Elements().Where(e => e.Name.LocalName == "GradientStop").ToList();
		Assert.Equal(WordsScrim.DriveInAlphas.Count, stops.Count);
		for (var i = 0; i < stops.Count; i++)
		{
			var offset = double.Parse((string)stops[i].Attribute("Offset")!, System.Globalization.CultureInfo.InvariantCulture);
			var color = (string)stops[i].Attribute("Color")!;
			Assert.Equal(WordsScrim.DriveInDrawnOffsets[i], offset, 6);
			Assert.Equal(WordsScrim.DriveInAlphas[i], Alpha(color), 6);
			Assert.EndsWith("100409", color); // one color, six strengths
			// on the three-stop line: 90 % at 0, 70 % at 0.42, clear at 0.68
			var drawn = offset <= 0.42 ? 0.90 - (0.20 * offset / 0.42) : 0.70 * (1 - ((offset - 0.42) / 0.26));
			Assert.InRange(Math.Abs(drawn - Alpha(color)), 0, 0.005);
		}

		var follow = Source("Controls", "WordsScrimFollow.cs");
		var body = follow[follow.IndexOf("public static void FollowDriveIn(", StringComparison.Ordinal)..];
		Assert.Contains("stops[i].Offset = offsets[i];", body);
		Assert.DoesNotContain(".Clear()", body);
		Assert.DoesNotContain(".Add(", body);
		Assert.DoesNotContain("Color", body);
		Assert.DoesNotContain("new Microsoft.UI.Xaml.Media.GradientStop", body);
	}

	private static double AlphaAt(XElement brush, double offset)
	{
		var stops = brush.Elements().Where(e => e.Name.LocalName == "GradientStop")
			.Select(e => (Offset: double.Parse((string)e.Attribute("Offset")!, System.Globalization.CultureInfo.InvariantCulture), Alpha: Alpha((string)e.Attribute("Color")!)))
			.OrderBy(s => s.Offset).ToList();
		if (offset <= stops[0].Offset)
		{
			return stops[0].Alpha;
		}

		for (var i = 1; i < stops.Count; i++)
		{
			if (offset <= stops[i].Offset)
			{
				var (a, b) = (stops[i - 1], stops[i]);
				return a.Alpha + ((b.Alpha - a.Alpha) * (offset - a.Offset) / (b.Offset - a.Offset));
			}
		}

		return stops[^1].Alpha;
	}

	private static double Alpha(string color) => color.Length == 9 ? Convert.ToInt32(color[1..3], 16) / 255.0 : 1;

	[Fact]
	public void EveryHeroAndItemHeader_FollowsItsWords_WithItsOwnScrim()
	{
		// the scrim element (named), its words and the picture both lie on, per theme
		Assert.Contains("WordsScrimFollow.FollowDriveIn((LinearGradientBrush)SideScrim.Background, Words, Surface);", Source("Themes", "DriveIn", "Controls", "OutdoorScreen.xaml.cs"));
		Assert.Contains("WordsScrimFollow.Follow(SideScrim, Words, Root, FluentFin.Core.WordsScrim.CinematicReach);", Source("Themes", "Cinematic", "Controls", "CinematicHero.xaml.cs"));
		Assert.Contains("WordsScrimFollow.Follow(SideScrim, Words, Stage, FluentFin.Core.WordsScrim.CinematicItemReach);", Source("Themes", "Cinematic", "Controls", "CinematicItemStage.xaml.cs"));
		Assert.Contains("WordsScrimFollow.Follow(SideScrim, Words, Backdrop, FluentFin.Core.WordsScrim.EditorialItemReach);", Source("Themes", "Editorial", "Controls", "EditorialItemHeader.xaml.cs"));
		Assert.Contains("WordsScrimFollow.Follow(HeroSideScrim, HeroWords, HeroTile, FluentFin.Core.WordsScrim.EditorialHeroReach);", Source("Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs"));

		// the theme's own brush still paints it (the glass direction: no opaque plate, no new color)
		Assert.Contains("x:Name=\"SideScrim\"\n            Background=\"{ThemeResource CinematicHeroSideScrimBrush}\"", Source("Themes", "Cinematic", "Controls", "CinematicHero.xaml"));
		Assert.Contains("x:Name=\"SideScrim\" Background=\"{ThemeResource EditorialItemScrimBrush}\"", Source("Themes", "Editorial", "Controls", "EditorialItemHeader.xaml"));
		Assert.Contains("x:Name=\"HeroSideScrim\" Background=\"{ThemeResource EditorialHeroScrimBrush}\"", Source("Themes", "Editorial", "Views", "EditorialHomePage.xaml"));

		// the helper changes the scrim's width only: never its brush, its opacity or anything of the words
		var helper = Source("Controls", "WordsScrimFollow.cs");
		Assert.DoesNotContain("Background", helper);
		Assert.DoesNotContain("Opacity", helper);
		Assert.DoesNotContain("LayoutUpdated", helper); // (a handler there runs on every layout pass of the window)
	}

	// ---- DI-1, DI-3

	[Fact]
	public void DriveInsEpisodeLine_GivesTheNameTheRoomLeft_SoItsEllipsisComes()
	{
		var rows = Source("Themes", "DriveIn", "Controls", "DriveInRows.cs");
		Assert.Contains("dress.Code = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 2, 0, 0) };", rows);
		Assert.Contains("dress.Code.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });", rows);
		Assert.Contains("Grid.SetColumn(dress.CodeName, 1);", rows);
		// never side by side in a StackPanel again: it measures the name with no limit, and a trimmed name needs one
		Assert.DoesNotContain("dress.Code = new StackPanel", rows);
		Assert.Contains("public Grid? Code;", rows);
	}

	[Fact]
	public void DriveInsLetterTiles_NarrowAsTheRowAsks_SoAll27Fit1100()
	{
		var page = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "DriveIn", "Views", "DriveInLibraryPage.xaml"));
		var style = page.Descendants().Single(e => (string?)e.Attribute(Xaml + "Key") == "DriveInLetterTileStyle");
		Assert.Contains(style.Elements(), e => (string?)e.Attribute("Property") == "MinWidth" && (string?)e.Attribute("Value") == "0");

		var bar = page.Descendants().Single(e => e.Name.LocalName == "LetterBar");
		var least = double.Parse((string)bar.Attribute("MinTileWidth")!, System.Globalization.CultureInfo.InvariantCulture);
		var spacing = double.Parse((string)bar.Attribute("TileSpacing")!, System.Globalization.CultureInfo.InvariantCulture);
		// # and A to Z at the row's least width, in the room a 1100 px window leaves (about 900 px)
		Assert.True((27 * least) + (26 * spacing) <= 900, $"{(27 * least) + (26 * spacing)} px");
		// with the letter role's own least width (32) they needed 968 px
		Assert.True((27 * 32) + (26 * spacing) > 900);
	}

	// ---- ED-4, ED-5

	private static double Lin(double v)
	{
		var c = v / 255.0;
		return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
	}

	private static double Luminance(double r, double g, double b) => (0.2126 * Lin(r)) + (0.7152 * Lin(g)) + (0.0722 * Lin(b));

	/// <summary>The contrast of <paramref name="ink"/> on a white picture under a veil of <paramref name="veil"/> at <paramref name="alpha"/>.</summary>
	private static double OnWhiteUnder((double R, double G, double B) ink, (double R, double G, double B) veil, double alpha)
	{
		double Mix(double under, double over) => (over * alpha) + (under * (1 - alpha));
		var ground = Luminance(Mix(255, veil.R), Mix(255, veil.G), Mix(255, veil.B));
		var text = Luminance(ink.R, ink.G, ink.B);
		return (Math.Max(text, ground) + 0.05) / (Math.Min(text, ground) + 0.05);
	}

	[Fact]
	public void EditorialsEpisodeNumber_Keeps3To1_OverAWhiteStill_ToItsTop()
	{
		var still = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Controls", "EditorialStill.xaml"));
		var art = still.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "Art");
		var fade = still.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "NumberFade");
		var number = still.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "NumberText");
		// under the number, over the picture; never in Narrator's way or the pointer's
		var children = art.Elements().ToList();
		Assert.True(children.IndexOf(fade) < children.IndexOf(number));
		Assert.Equal("False", (string?)fade.Attribute("IsHitTestVisible"));
		Assert.Equal("{ThemeResource EditorialStillNumberFadeBrush}", (string?)fade.Attribute("Background"));
		Assert.Contains("NumberFade.Visibility = NumberText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;", Source("Themes", "Editorial", "Controls", "EditorialStill.xaml.cs"));

		var theme = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Editorial.xaml"));
		var brushes = theme.Descendants().Where(e => (string?)e.Attribute(Xaml + "Key") == "EditorialStillNumberFadeBrush").ToList();
		Assert.Equal(3, brushes.Count); // Dark, Light, HighContrast
		Assert.Equal(2, brushes.Count(b => b.Name.LocalName == "RadialGradientBrush"));
		// high contrast: none (its number is the system's text color, which may be dark)
		Assert.Contains(brushes, b => b.Name.LocalName == "SolidColorBrush" && (string?)b.Attribute("Color") == "Transparent");

		double height = double.Parse((string)art.Attribute("Height")!), w = double.Parse((string)fade.Attribute("Width")!), h = double.Parse((string)fade.Attribute("Height")!);
		var size = double.Parse((string)number.Attribute("FontSize")!);
		var margin = ((string)number.Attribute("Margin")!).Split(',').Select(double.Parse).ToArray();
		var foot = art.Descendants().First(e => e.Name.LocalName == "LinearGradientBrush");
		var peach = (255.0, 194.0, 174.0); // EditorialStillNumberBrush, #FFC2AE
		Assert.Contains(theme.Descendants(), e => (string?)e.Attribute(Xaml + "Key") == "EditorialStillNumberBrush" && (string?)e.Attribute("Color") == "#FFC2AE");
		foreach (var brush in brushes.Where(b => b.Name.LocalName == "RadialGradientBrush"))
		{
			// the number's line box, from one digit to three (about 26 px a digit): its top corners are the farthest from the fade's corner
			foreach (var digits in new[] { 1, 2, 3 })
			{
				foreach (var x in new[] { margin[0], margin[0] + (26 * digits) })
				{
					var up = margin[3] + size; // from the still's bottom edge
					var distance = Math.Sqrt(Math.Pow(x / w, 2) + Math.Pow(up / h, 2));
					var corner = AlphaAt(brush, distance);
					var under = AlphaAt(foot, (height - up) / height);
					var alpha = 1 - ((1 - corner) * (1 - under));
					var ratio = OnWhiteUnder(peach, (0, 0, 0), alpha);
					Assert.True(ratio >= 3.0, $"{digits} digits at x {x}: {ratio:0.00}:1 ({alpha:0.00} of black)");
				}
			}

			// and gone by the fade's own edge: a corner, not a second foot
			Assert.Equal(0, AlphaAt(brush, 1));
		}

		// the foot alone was under 3:1 at the number's top: what the corner is for
		Assert.True(OnWhiteUnder(peach, (0, 0, 0), AlphaAt(foot, (height - margin[3] - size) / height)) < 3.0);
	}

	[Fact]
	public void EditorialsPlayerBar_HoldsTheEpisodesLine_OverAWhiteFrame()
	{
		var theme = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Editorial.xaml"));
		var style = theme.Descendants().Single(e => e.Name.LocalName == "Style" && (string?)e.Attribute(Xaml + "Key") == "PlayerTopBarStyle");
		var brush = style.Descendants().Single(e => e.Name.LocalName == "LinearGradientBrush");
		var night = (22.0, 6.0, 16.0); // #160610
		// the title's line (white) sits in the bar's upper third, the episode's line (the dimmer ink of second lines, about
		// #D2BFC1 as drawn) about half way down, under 24 px of padding and the title: each 4.5:1 over a white frame
		var second = (210.0, 191.0, 193.0);
		foreach (var at in new[] { 0.0, 0.2, 0.35 })
		{
			Assert.True(OnWhiteUnder((255, 255, 255), night, AlphaAt(brush, at)) >= 4.5, $"title at {at}: {OnWhiteUnder((255, 255, 255), night, AlphaAt(brush, at)):0.00}:1");
		}

		foreach (var at in new[] { 0.4, 0.5, 0.55 })
		{
			Assert.True(OnWhiteUnder(second, night, AlphaAt(brush, at)) >= 4.5, $"episode at {at}: {OnWhiteUnder(second, night, AlphaAt(brush, at)):0.00}:1");
		}

		// it was 45 % at 0.6: the episode's line 2.6:1 on white half way down
		Assert.True(OnWhiteUnder(second, night, 0.85 - ((0.5 / 0.6) * (0.85 - (0x73 / 255.0)))) < 3.0);
		// still a scrim that fades into the video: its top and its end as they were
		var stops = brush.Elements().Where(e => e.Name.LocalName == "GradientStop").Select(e => (string)e.Attribute("Color")!).ToList();
		Assert.Equal("#D9160610", stops[0]);
		Assert.Equal("#00160610", stops[^1]);
	}

	// ---- ALL-1

	[Fact]
	public void SeeAll_OpensOnItsFirstCard_ByTheOneArrivalRule_AndBackIsStillTheCardLeft()
	{
		var page = Source("Views", "ItemGridPage.xaml.cs");
		Assert.Contains("Loaded += (_, _) => FocusOnArrival();", page);
		Assert.Contains("Services.ArrivalFocus.TryTake(this, \"the first card\", () =>", page);
		Assert.Contains("return _grid.FocusIndex(0, FocusState.Keyboard);", page);
		// Back and Forward are RestorePlace's
		Assert.Contains("_arrivalFocus = !_comingBack;", page);
		// a grid that opens empty waits for its cards, and stops waiting when it is left
		Assert.Contains("ViewModel.Items.CollectionChanged += OnCardsCame;", page);
		var left = page[page.IndexOf("protected override void OnNavigatedFrom", StringComparison.Ordinal)..];
		Assert.Contains("StopWaitingForCards();", left[..left.IndexOf("base.OnNavigatedFrom(e);", StringComparison.Ordinal)]);
	}
}
