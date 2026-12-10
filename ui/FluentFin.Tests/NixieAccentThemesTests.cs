using System.Globalization;
using System.Xml.Linq;
using FluentFin.Core.Theming;
using Xunit.Abstractions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.13 brand: the default accent, Nixie (the logo's tube glow, #FF801C), computed against each theme's own grounds,
/// light and dark, read from the theme's XAML (so a theme's new ground is checked too): its text reads at 4.5:1, its fill
/// stands out at 3:1, and what is written on the fill reads on it at 4.5:1. Classic is the glass's worst cases
/// (AccentPalette.DarkBackground and LightBackground), which every swatch is built against.
/// </summary>
public sealed class NixieAccentThemesTests(ITestOutputHelper output)
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string AppFile(params string[] parts) => AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]));

	/// <summary>Every opaque color a key gives in one side's dictionary of a theme's XAML (a brush's color, a gradient's stops, a Color).</summary>
	private static List<Rgb> Colors(string file, string side, string key)
	{
		var doc = XDocument.Load(AppFile(file.Split('/')));
		var dict = doc.Descendants().First(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(X + "Key") == side);
		var element = dict.Elements().Single(e => (string?)e.Attribute(X + "Key") == key);
		var hexes = element.Name.LocalName switch
		{
			"SolidColorBrush" => [(string)element.Attribute("Color")!],
			"Color" => [element.Value.Trim()],
			"LinearGradientBrush" => element.Descendants().Where(e => e.Name.LocalName == "GradientStop").Select(s => (string)s.Attribute("Color")!).ToList(),
			_ => throw new InvalidOperationException($"{key} is a {element.Name.LocalName}"),
		};
		return [.. hexes.Select(Parse)];
	}

	private static Rgb Parse(string hex)
	{
		hex = hex.TrimStart('#');
		Assert.True(hex.Length == 6 || hex.StartsWith("FF", StringComparison.OrdinalIgnoreCase), $"#{hex} is see-through: not a ground");
		hex = hex[^6..];
		return new Rgb(byte.Parse(hex[..2], NumberStyles.HexNumber), byte.Parse(hex[2..4], NumberStyles.HexNumber), byte.Parse(hex[4..], NumberStyles.HexNumber));
	}

	public static TheoryData<string, string, string, bool> Grounds() => new()
	{
		// theme, XAML file, dictionary and keys, light
		{ "Drive-in", "Themes/DriveIn/DriveIn.xaml", "Default:DriveInGroundBrush,DriveInBoardBrush", false },
		{ "Drive-in", "Themes/DriveIn/DriveIn.xaml", "Light:DriveInGroundBrush", true },
		{ "Cinematic", "Themes/Cinematic/Cinematic.xaml", "Default:PageGroundBrush", false },
		{ "Cinematic", "Themes/Cinematic/Cinematic.xaml", "Light:PageGroundBrush", true },
		{ "Editorial", "Themes/Editorial/Editorial.xaml", "Dark:EditorialGroundColor,EditorialPanelColor", false },
		{ "Editorial", "Themes/Editorial/Editorial.xaml", "Light:EditorialGroundColor,EditorialPanelColor", true },
	};

	[Theory]
	[MemberData(nameof(Grounds))]
	public void Nixie_reads_on_each_themes_own_grounds(string theme, string file, string where, bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Nixie.Color!.Value, light);
		var (side, keys) = (where.Split(':')[0], where.Split(':')[1].Split(','));
		Assert.True(AccentPalette.Contrast(p.OnFill, p.Fill) >= 4.5, $"{theme}: {p.OnFill.Hex} on the fill {p.Fill.Hex}");
		foreach (var key in keys)
		{
			foreach (var ground in Colors(file, side, key))
			{
				var text = AccentPalette.Contrast(p.Text, ground);
				var fill = AccentPalette.Contrast(p.Fill, ground);
				output.WriteLine($"{theme} {(light ? "light" : "dark")} {key} {ground.Hex}: text {p.Text.Hex} {text:0.00}:1, fill {p.Fill.Hex} {fill:0.00}:1, on fill {p.OnFill.Hex} {AccentPalette.Contrast(p.OnFill, p.Fill):0.00}:1");
				Assert.True(text >= 4.5, $"{theme} {key} {ground.Hex}: Nixie's text {p.Text.Hex} is {text:0.00}:1");
				Assert.True(fill >= 3, $"{theme} {key} {ground.Hex}: Nixie's fill {p.Fill.Hex} is {fill:0.00}:1");
			}
		}
	}

	[Fact]
	public void The_wordmarks_tube_lights_in_the_accent_and_follows_a_change()
	{
		var teal = AccentPalette.Build(AccentChoices.Find("Teal").Color!.Value, light: false);
		var core = FluentFin.Controls.AppWordmark.TubeColor(false, teal);
		var (_, _, hue) = AccentPalette.Lch(new Rgb(core.R, core.G, core.B));
		Assert.True(Math.Abs(hue - AccentPalette.Lch(teal.Fill).H) < 12, $"the core #{core.R:X2}{core.G:X2}{core.B:X2} is teal");
		Assert.All(FluentFin.Controls.AppWordmark.Glows(false, teal), g => Assert.Equal(Windows.UI.Color.FromArgb(255, teal.Fill.R, teal.Fill.G, teal.Fill.B), g.Color));
		// the theme's own is the look it always had
		Assert.Equal(FluentFin.Controls.AppWordmark.TubeColor(false), FluentFin.Controls.AppWordmark.TubeColor(false, null));
		// and it follows: each wordmark listens while loaded, and reads the palette of the side it is drawn on
		var code = File.ReadAllText(AppFile("Controls", "AppWordmark.cs"));
		Assert.Contains("AccentTheme.Changed += OnAccentChanged", code);
		Assert.Contains("AccentTheme.Changed -= OnAccentChanged", code);
		Assert.Contains("AccentTheme.PaletteFor(light)", code);
	}

	[Fact]
	public void Abouts_logo_is_the_tube_in_the_accent_and_follows_a_change()
	{
		var page = XDocument.Load(AppFile("Views", "SettingsPage.xaml"));
		var card = page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "AboutVersionCard");
		var icon = Assert.Single(card.Descendants(), e => e.Name.LocalName == "ImageIcon");
		Assert.Equal("AboutTube", (string?)icon.Attribute(X + "Name"));
		Assert.Equal("HeaderIcon", icon.Parent!.Name.LocalName.Split('.').Last());
		var code = File.ReadAllText(AppFile("Views", "SettingsPage.xaml.cs"));
		Assert.Contains("AppTube.Changed += OnTubeChanged", code);
		Assert.Contains("AppTube.Changed -= OnTubeChanged", code);
		Assert.Contains("AboutTube.Source = picture", code);
		// the drawn size that covers 20 view pixels at the window's scale
		Assert.Equal(20, FluentFin.Services.AppTube.SizeFor(20, 1));
		Assert.Equal(32, FluentFin.Services.AppTube.SizeFor(20, 1.5));
		Assert.Equal(40, FluentFin.Services.AppTube.SizeFor(20, 2));
		Assert.Equal(64, FluentFin.Services.AppTube.SizeFor(20, 3));
	}

	/// <summary>
	/// Found by the brand gate's Cinematic shots once Nixie was the default: Home in orange, every card's progress bar still the
	/// theme's own pink (#F96985). A card reads its brushes from the copy of Cards.xaml that CinematicResources merges into the
	/// app's own resources, and the accent recolored only the theme's copy. The harness's row: then-113-accent.ps1's
	/// Ac-CineProgress (no pixel of the old pink on Cinematic's Home under any other choice).
	/// </summary>
	[Fact]
	public void Cinematics_card_progress_follows_the_accent_in_the_apps_own_copy_of_its_cards()
	{
		var merge = File.ReadAllText(AppFile("Themes", "Cinematic", "CinematicResources.cs"));
		var add = merge.IndexOf("MergedDictionaries.Add(new ResourceDictionary { Source = Cards })", StringComparison.Ordinal);
		var call = System.Text.RegularExpressions.Regex.Match(merge, @"^[ \t]*FluentFin\.Services\.AccentTheme\.LayoutMerged\(\);", System.Text.RegularExpressions.RegexOptions.Multiline);
		Assert.True(add >= 0, "CinematicResources merges Cards.xaml into the app's resources");
		Assert.True(call.Success && call.Index > add, "the copy just merged takes the accent shown");

		var accent = File.ReadAllText(AppFile("Services", "AccentTheme.cs"));
		Assert.Contains("foreach (var (dictionary, light) in LayoutSides())", accent);
		Assert.Contains("merged.Source == Themes.Cinematic.CinematicResources.Cards", accent);
		// and the bars' brush is one the accent recolors
		Assert.Contains(FluentFin.Services.AccentTheme.LayoutKeys, k => k.Key == "CinematicProgressBrush");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Nixie_reads_on_Classics_glass_at_its_worst(bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Nixie.Color!.Value, light);
		output.WriteLine($"Classic {(light ? "light" : "dark")}: text {p.Text.Hex} {AccentPalette.Contrast(p.Text, p.Background):0.00}:1, fill {p.Fill.Hex} {AccentPalette.Contrast(p.Fill, p.Background):0.00}:1, on fill {p.OnFill.Hex} {AccentPalette.Contrast(p.OnFill, p.Fill):0.00}:1");
		Assert.True(AccentPalette.Contrast(p.Text, p.Background) >= 4.5);
		Assert.True(AccentPalette.Contrast(p.Fill, p.Background) >= 3);
		Assert.True(AccentPalette.Contrast(p.OnFill, p.Fill) >= 4.5);
		// the tube's own glow on dark, a deeper shade of it on light
		if (!light)
		{
			Assert.Equal(AccentChoices.Nixie.Color, p.Fill);
		}
	}
}
