using System.Xml.Linq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.7: Editorial's Home tile at about 1100 px shaded the part of its picture that has no words (the scrim, stretched
/// to its words in 1.23.6, took its fade with it to the tile's right edge). The part past the words is drawn narrower
/// (<see cref="EditorialHeroShade"/>); under the words nothing changes. The running app: then-1236-overlap.ps1, part words.
/// </summary>
public class EditorialHeroShadeTests
{
	private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string Source(params string[] parts) =>
		File.ReadAllText(Path.Combine([HomeAndLibraryXamlTests.RepoRoot, "FluentFin", .. parts])).Replace("\r\n", "\n");

	[Fact]
	public void AtElevenHundred_TheShadeEndsAFifthOfTheTilePastTheWords()
	{
		// the gate's tile at 1100: the words end at 660 of 988; the scrim is drawn 1535 wide (WordsScrim.Stretch)
		const double right = 660, tile = 988;
		var wide = Math.Ceiling(tile * WordsScrim.Stretch(right, tile, WordsScrim.EditorialHeroReach));
		var narrower = EditorialHeroShade.TailScale(right, tile, wide);

		Assert.InRange(narrower, 0.4, 0.6);
		// where the shade is clear now: the words' end plus the fade; stretched, it was past the tile's right edge
		var end = right + (narrower * ((EditorialHeroShade.ClearAt * wide) - right));
		Assert.Equal(right + (EditorialHeroShade.Fade * tile), end, 6);
		Assert.True((EditorialHeroShade.ClearAt * wide) > tile, "stretched, the fade ran past the tile");
		Assert.True(end < tile - 100, "a part of the picture past the words is left bare");
	}

	[Theory]
	[InlineData(430, 1000)]   // just past the reach: the shade still ends at 68 % of the tile, where it always has
	[InlineData(480, 1000)]
	public void WordsThatEndEarly_KeepTheShadesOwnEnd(double right, double tile)
	{
		var wide = Math.Ceiling(tile * WordsScrim.Stretch(right + 1, tile, WordsScrim.EditorialHeroReach));
		var narrower = EditorialHeroShade.TailScale(right + 1, tile, wide);
		var end = right + 1 + (narrower * ((EditorialHeroShade.ClearAt * wide) - right - 1));
		Assert.True(end >= (EditorialHeroShade.ClearAt * tile) - 0.001, $"{end}");
		Assert.InRange(narrower, 0, 1);
	}

	[Theory]
	[InlineData(660, 1750, 1750)]          // a wide window: the scrim is not stretched: as it is
	[InlineData(660, 988, 988)]
	[InlineData(660, 988, double.NaN)]     // no width set
	[InlineData(0, 988, 1517)]             // not laid out
	[InlineData(660, 0, 1517)]
	[InlineData(double.NaN, 988, 1517)]
	[InlineData(1200, 988, 1517)]          // words past where the stretched scrim is clear: nothing to draw narrower
	public void OtherwiseTheShade_IsAsItIs(double right, double tile, double wide) =>
		Assert.Equal(1, EditorialHeroShade.TailScale(right, tile, wide));

	[Fact]
	public void TheShade_NeverGrows_AtAnyWidth()
	{
		for (var tile = 300.0; tile <= 2600; tile += 37)
		{
			for (var right = 100.0; right <= tile; right += 23)
			{
				var stretch = WordsScrim.Stretch(right, tile, WordsScrim.EditorialHeroReach);
				var wide = Math.Ceiling(tile * stretch);
				var narrower = EditorialHeroShade.TailScale(right, tile, wide);
				Assert.InRange(narrower, 0, 1);
				if (stretch <= 1)
				{
					Assert.Equal(1, narrower);
				}
			}
		}
	}

	[Fact]
	public void TheBrushIsClear_WhereTheMathSaysItIs_AndOneBrushDrawsBothParts()
	{
		var doc = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Editorial.xaml"));
		foreach (var brush in doc.Descendants().Where(e => (string?)e.Attribute(Xaml + "Key") == "EditorialHeroScrimBrush" && e.Name.LocalName == "LinearGradientBrush"))
		{
			var last = brush.Elements().Last(e => e.Name.LocalName == "GradientStop");
			Assert.Equal(EditorialHeroShade.ClearAt, double.Parse((string)last.Attribute("Offset")!, System.Globalization.CultureInfo.InvariantCulture));
			Assert.StartsWith("#00", (string)last.Attribute("Color")!);
		}

		var page = XDocument.Load(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "FluentFin", "Themes", "Editorial", "Views", "EditorialHomePage.xaml"));
		var fade = page.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "HeroSideFade");
		var scrim = page.Descendants().Single(e => (string?)e.Attribute(Xaml + "Name") == "HeroSideScrim");
		Assert.Equal((string?)scrim.Attribute("Background"), (string?)fade.Attribute("Background")); // the theme's own brush: palette, light, high contrast
		Assert.Equal("Collapsed", (string?)fade.Attribute("Visibility"));
		Assert.Equal("Canvas", fade.Parent!.Name.LocalName); // not cut by the layout at the tile's width before it is made narrower
		Assert.Equal("False", (string?)fade.Parent.Attribute("IsHitTestVisible"));
		Assert.True(scrim.ElementsAfterSelf().First() == fade.Parent, "right over the scrim, under the foot scrim and the words");

		Assert.Contains("EditorialHeroFade.Follow(HeroSideScrim, HeroSideFade, HeroWords, HeroTile);", Source("Themes", "Editorial", "Views", "EditorialHomePage.xaml.cs"));
		var helper = Source("Themes", "Editorial", "Controls", "EditorialHeroFade.cs");
		Assert.Contains("scrim.Background is not LinearGradientBrush", helper); // high contrast's plain brush covers the picture whole
		Assert.Contains("scrim.RegisterPropertyChangedCallback(Border.BackgroundProperty", helper);
		Assert.Contains("Math.Round(right * scale) / scale", helper);
		Assert.DoesNotContain("LayoutUpdated", helper);
		Assert.DoesNotContain("Opacity", helper);
	}
}
