using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Core.Theming;
using FluentFin.Services;
using Xunit.Abstractions;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.14: Settings &gt; Appearance &gt; Palette, the app's side. Every key with a color in Glass.xaml and in each theme's
/// dictionaries is either recolored by the palettes or listed as left alone (a new key has to be put in one list: the accent's,
/// the decoration's and the pictures' stay); a palette never touches what the accent recolors; the Colors a palette can't change
/// in place are drawn nowhere; and the contrast table: each theme's text on its grounds and panels, read from its XAML, through
/// every palette, light and dark, at 4.5:1 or more, the accent's text too.
/// </summary>
public sealed partial class PaletteXamlTests(ITestOutputHelper output)
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	private static string AppFile(params string[] parts) => AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]));

	/// <summary>Each theme's XAML files with its own colors.</summary>
	private static readonly Dictionary<string, string[]> s_themeFiles = new()
	{
		["DriveIn"] = ["Themes/DriveIn/DriveIn.xaml"],
		["Cinematic"] = ["Themes/Cinematic/Cinematic.xaml", "Themes/Cinematic/Cards.xaml"],
		["Editorial"] = ["Themes/Editorial/Editorial.xaml"],
		["Classic"] = ["Themes/Classic/Classic.xaml"],
	};

	private static readonly Dictionary<string, XDocument> s_docs = [];

	private static XDocument Doc(string file)
	{
		lock (s_docs)
		{
			if (!s_docs.TryGetValue(file, out var doc))
			{
				doc = XDocument.Load(AppFile(file.Split('/')));
				s_docs[file] = doc;
			}

			return doc;
		}
	}

	// the theme dictionaries of a file that a palette recolors (never HighContrast)
	private static IEnumerable<XElement> Sides(string file) =>
		Doc(file).Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(X + "Key") is "Dark" or "Default" or "Light");

	private static IEnumerable<string> Literals(XElement element) => element.Name.LocalName switch
	{
		"SolidColorBrush" => [(string?)element.Attribute("Color") ?? ""],
		"Color" => [element.Value.Trim()],
		"LinearGradientBrush" => element.Descendants().Where(e => e.Name.LocalName == "GradientStop").Select(s => (string?)s.Attribute("Color") ?? ""),
		"AcrylicBrush" => [(string?)element.Attribute("TintColor") ?? "", (string?)element.Attribute("FallbackColor") ?? ""],
		_ => [],
	};

	/// <summary>A literal color ("#RRGGBB", "#AARRGGBB", "Transparent"), its alpha; null for a resource reference.</summary>
	private static (Rgb Color, byte Alpha)? Parse(string literal)
	{
		if (literal == "Transparent")
		{
			return (new Rgb(0xFF, 0xFF, 0xFF), 0);
		}

		if (!literal.StartsWith('#'))
		{
			return null;
		}

		var hex = literal[1..];
		var alpha = hex.Length == 8 ? byte.Parse(hex[..2], NumberStyles.HexNumber) : (byte)255;
		hex = hex[^6..];
		return (new Rgb(byte.Parse(hex[..2], NumberStyles.HexNumber), byte.Parse(hex[2..4], NumberStyles.HexNumber), byte.Parse(hex[4..], NumberStyles.HexNumber)), alpha);
	}

	private static bool HasHue(XElement element) =>
		Literals(element).Select(Parse).Any(c => c is { } v && AccentPalette.Lch(v.Color).C >= PaletteTone.NeutralChroma);

	// every key with a hue (a color that isn't white, black or gray) in the files' Dark, Default and Light dictionaries
	private static HashSet<string> KeysWithHue(IEnumerable<string> files) =>
		[.. files.SelectMany(Sides).SelectMany(d => d.Elements()).Where(HasHue).Select(e => (string)e.Attribute(X + "Key")!)];

	private static HashSet<string> AllKeys(IEnumerable<string> files) =>
		[.. files.SelectMany(Sides).SelectMany(d => d.Elements()).Select(e => (string?)e.Attribute(X + "Key")).OfType<string>()];

	// ---- every key is classified ----

	[Fact]
	public void Every_glass_key_with_a_color_is_recolored_or_left_alone_and_never_both()
	{
		string[] files = ["Styles/Glass.xaml"];
		var lists = new[] { PaletteTheme.GlassKeys, PaletteTheme.NixieThemeKeys, PaletteTheme.GlassKept };
		var listed = lists.SelectMany(l => l).ToList();
		Assert.Equal(listed.Count, listed.Distinct().Count());
		var all = AllKeys(files);
		Assert.DoesNotContain(listed, k => !all.Contains(k));
		var missing = KeysWithHue(files).Where(k => !listed.Contains(k)).ToList();
		Assert.True(missing.Count == 0, "Glass.xaml keys with a color in no list of PaletteTheme (recolored by a palette, or kept): " + string.Join(", ", missing));
	}

	[Theory]
	[InlineData("DriveIn")]
	[InlineData("Cinematic")]
	[InlineData("Editorial")]
	[InlineData("Classic")]
	public void Every_theme_key_with_a_color_is_recolored_or_left_alone_and_never_both(string theme)
	{
		var files = s_themeFiles[theme];
		var mapped = PaletteTheme.LayoutKeys[theme];
		var kept = PaletteTheme.LayoutKept[theme];
		Assert.Empty(mapped.Intersect(kept));
		Assert.Equal(mapped.Length, mapped.Distinct().Count());
		var all = AllKeys(files);
		Assert.DoesNotContain(mapped.Concat(kept), k => !all.Contains(k));
		var missing = KeysWithHue(files).Where(k => !mapped.Contains(k) && !kept.Contains(k)).ToList();
		Assert.True(missing.Count == 0, $"{theme}: keys with a color in neither PaletteTheme.LayoutKeys nor LayoutKept: " + string.Join(", ", missing));
	}

	[Fact]
	public void A_palette_never_recolors_what_the_accent_recolors()
	{
		var palette = PaletteTheme.GlassKeys.Concat(PaletteTheme.NixieThemeKeys).Concat(PaletteTheme.SharedKeys).Concat(PaletteTheme.LayoutKeys.Values.SelectMany(v => v)).ToHashSet();
		var accent = AccentTheme.GlassKeys.Select(k => k.Key).Concat(AccentTheme.ButtonKeys.Select(k => k.Key)).Concat(AccentTheme.LayoutKeys.Select(k => k.Key)).ToList();
		Assert.DoesNotContain(accent, palette.Contains);
		// and each one the accent recolors in a theme's or the glass's dictionary is listed as left alone by the palettes
		Assert.All(AccentTheme.GlassKeys, k => Assert.Contains(k.Key, PaletteTheme.GlassKept));
		foreach (var (key, _, _) in AccentTheme.LayoutKeys)
		{
			Assert.Contains(PaletteTheme.LayoutKept, kv => kv.Value.Contains(key));
		}
	}

	[Fact]
	public void The_colors_a_palette_cannot_change_in_place_are_drawn_nowhere()
	{
		// a Color resource is a value: a palette recolors brushes in place, so a view drawing with one of these would stay the
		// theme's own color under every palette (1.14 moved Cinematic's collection stage and Editorial's chip fade to brushes)
		string[] colors = ["CinematicNightColor", "CinematicNightClearColor", "EditorialGroundColor", "EditorialPanelColor", "EditorialPanelClearColor"];
		var uses = new List<string>();
		foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(AppFile("FluentFin.csproj"))!, "*.xaml", SearchOption.AllDirectories))
		{
			var text = File.ReadAllText(path);
			foreach (var color in colors)
			{
				if (Regex.IsMatch(text, @"\{(Theme|Static)Resource\s+" + color + @"\}"))
				{
					uses.Add($"{Path.GetFileName(path)}: {color}");
				}
			}
		}

		Assert.Empty(uses);
		Assert.All(colors, c => Assert.Contains(c, PaletteTheme.LayoutKept.Values.SelectMany(v => v)));
	}

	// ---- colors of a control's own (the review's Minor 1) ----

	/// <summary>The dictionaries the key lists above classify: their colors are recolored or kept by key.</summary>
	private static readonly string[] s_classified =
	[
		"Styles/Glass.xaml", "Styles/ItemPage.xaml", "Themes/DriveIn/DriveIn.xaml", "Themes/Cinematic/Cinematic.xaml",
		"Themes/Cinematic/Cards.xaml", "Themes/Editorial/Editorial.xaml", "Themes/Classic/Classic.xaml",
	];

	/// <summary>Files whose dark colors stay under every palette, and why.</summary>
	private static readonly Dictionary<string, string> s_keptDark = new()
	{
		["Styles/Accent.xaml"] = "the accent's (AccentTheme)",
		["Controls/ThemePreview.xaml"] = "each theme's own look, as its preview tile",
		["Controls/MpvPlayerControls.xaml"] = "the player",
		["Controls/PlaybackStatsPanel.xaml"] = "the player",
		["Controls/SubtitleToolsPanel.xaml"] = "the player",
		["Controls/StillWatchingPrompt.xaml"] = "the player (Nixie 1.15: a prompt over the video, on the dense fill as the Next and Skip prompts)",
		["Controls/TrailerTheater.cs"] = "a trailer's player",
		["Themes/Cinematic/Controls/CinematicPlayerPanel.xaml.cs"] = "the player",
		["Themes/Cinematic/Controls/CinematicSignInScene.xaml"] = "the sign-in scene (its night ground goes through Map in code)",
		["Themes/DriveIn/Controls/DriveInScene.cs"] = "the lot's scene (its ground goes through Map)",
		["Themes/DriveIn/Controls/NixieReadout.cs"] = "the Nixie tubes: a lamp's glass and its ink (decoration, as the lit numbers)",
		["Views/CollectionsPage.xaml"] = "Nixie's mark (the brand's plate)",
		["Views/LibrariesLandingPage.xaml"] = "Nixie's mark (the brand's plate)",
		["Services/GlassTheme.cs"] = "the window's caption glyphs (Windows draws them)",
	};

	// dark (relative luminance under 0.06) and not gray (OKLCH chroma 0.004 or more): a palette would give it its hue
	private static bool DarkAndColored(string hex)
	{
		var rgb = new Rgb(Convert.ToByte(hex[^6..^4], 16), Convert.ToByte(hex[^4..^2], 16), Convert.ToByte(hex[^2..], 16));
		var (_, chroma, _) = OkLab.FromLinear(BlurHash.SrgbToLinear(rgb.R), BlurHash.SrgbToLinear(rgb.G), BlurHash.SrgbToLinear(rgb.B));
		return rgb.Luminance < 0.06 && chroma >= 0.004;
	}

	[GeneratedRegex(@"^#([0-9A-Fa-f]{2})?[0-9A-Fa-f]{6}$")]
	private static partial Regex HexColor();

	[GeneratedRegex(@"""#(?:[0-9A-Fa-f]{2})?[0-9A-Fa-f]{6}""|FromArgb\(\s*(?:0x)?[0-9A-Fa-f]{1,3},\s*0x([0-9A-Fa-f]{2}),\s*0x([0-9A-Fa-f]{2}),\s*0x([0-9A-Fa-f]{2})\)")]
	private static partial Regex CodeColor();

	// the element a XAML color is drawn by: the attribute's own element, or, for a brush or a stop in a "X.Background" property
	// element, X; a keyed brush (a control's own resources) by its key
	private static (XElement? Owner, string? Key) OwnerOf(XElement element)
	{
		for (var at = element; at is not null; at = at.Parent)
		{
			if (at.Attribute(X + "Key") is { } key)
			{
				return (null, key.Value);
			}

			var name = at.Name.LocalName;
			if (name.EndsWith(".Background", StringComparison.Ordinal))
			{
				return (at.Parent, null);
			}

			if (name is not ("GradientStop" or "SolidColorBrush" or "LinearGradientBrush" or "RadialGradientBrush" or "AcrylicBrush")
				&& !name.EndsWith(".GradientStops", StringComparison.Ordinal))
			{
				return (at, null);
			}
		}

		return (null, null);
	}

	[Fact]
	public void Every_dark_color_of_a_controls_own_follows_the_palette_or_is_kept_with_a_reason()
	{
		// the review: Drive-in's A-Z readout plate and its outdoor screen's face stayed maroon under Dusk, Diner and Midnight (a
		// color in a control's own XAML or code, which the key lists never see)
		var root = Path.GetDirectoryName(AppFile("FluentFin.csproj"))!;
		var misses = new List<string>();
		foreach (var path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
		{
			var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
			if (rel.StartsWith("bin/", StringComparison.Ordinal) || rel.StartsWith("obj/", StringComparison.Ordinal)
				|| s_classified.Contains(rel) || s_keptDark.ContainsKey(rel))
			{
				continue;
			}

			if (rel.EndsWith(".xaml", StringComparison.Ordinal))
			{
				var doc = XDocument.Load(path);
				foreach (var attribute in doc.Descendants().SelectMany(e => e.Attributes()))
				{
					if (!HexColor().IsMatch(attribute.Value) || !DarkAndColored(attribute.Value))
					{
						continue;
					}

					var (owner, key) = OwnerOf(attribute.Parent!);
					var drawsBackground = attribute.Name.LocalName == "Background" || (owner is not null && owner != attribute.Parent);
					if (key is not null)
					{
						// a control's own keyed brush: its code-behind follows it (FollowResources) by that key
						var code = File.Exists(path + ".cs") ? File.ReadAllText(path + ".cs") : "";
						if (!code.Contains("PaletteTheme.FollowResources(", StringComparison.Ordinal) || !code.Contains($"\"{key}\"", StringComparison.Ordinal))
						{
							misses.Add($"{rel}: {key} ({attribute.Value}) is not in its code-behind's PaletteTheme.FollowResources");
						}
					}
					else if (!drawsBackground || owner is null)
					{
						misses.Add($"{rel}: {attribute.Parent!.Name.LocalName}.{attribute.Name.LocalName}=\"{attribute.Value}\" (only a Background can follow: list the file as kept, or draw it with a theme's brush)");
					}
					else if (owner.Attributes().FirstOrDefault(a => a.Name.LocalName == "PaletteTheme.FollowsDark")?.Value != "True")
					{
						misses.Add($"{rel}: the {owner.Name.LocalName}{(owner.Attribute(X + "Name") is { } n ? " " + n.Value : "")} drawn in {attribute.Value} has no PaletteTheme.FollowsDark=\"True\"");
					}
				}
			}
			else if (rel.EndsWith(".cs", StringComparison.Ordinal))
			{
				var text = File.ReadAllText(path);
				var dark = CodeColor().Matches(text)
					.Select(m => m.Groups[1].Success ? m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value : m.Value.Trim('"'))
					.Where(DarkAndColored).ToList();
				if (dark.Count > 0 && !text.Contains("PaletteTheme.Follow", StringComparison.Ordinal) && !text.Contains("PaletteTheme.Map(", StringComparison.Ordinal))
				{
					misses.Add($"{rel}: {string.Join(", ", dark)} drawn in code with no PaletteTheme.Follow or PaletteTheme.Map");
				}
			}
		}

		foreach (var miss in misses)
		{
			output.WriteLine(miss);
		}

		Assert.Empty(misses);
		// and the list of kept files stays true: each still has a dark color of its own
		Assert.All(s_keptDark.Keys, rel => Assert.True(File.Exists(Path.Combine(root, rel)), $"{rel} is listed as kept but is gone"));
	}

	[Fact]
	public void The_follow_helpers_keep_high_contrast_and_follow_only_while_loaded()
	{
		var code = File.ReadAllText(AppFile("Services", "PaletteTheme.cs"));
		// under high contrast a followed brush keeps its own colors (Windows' contrast themes win)
		Assert.Contains("var keep = HighContrastNow();", code, StringComparison.Ordinal);
		Assert.Contains("Color At(int i) => keep ? was[i] : Map(was[i], light);", code, StringComparison.Ordinal);
		// a page kept whole by the frame (Drive-in's library) takes a palette chosen while it was away when it loads again
		Assert.Contains("owner.Loaded += (_, _) =>", code, StringComparison.Ordinal);
		Assert.Contains("Changed -= OnChanged;", code, StringComparison.Ordinal);
		// the attached property reads the Background when the element first loads (its attributes in any order)
		Assert.Contains("element.Loaded += First;", code, StringComparison.Ordinal);
		// the search field in the top bar follows by its keys
		var bar = File.ReadAllText(AppFile("Views", "TitleBarControl.xaml.cs"));
		Assert.Contains("PaletteTheme.FollowResources(this, SearchBox.Resources, \"TextControlBackground\", \"TextControlBackgroundPointerOver\", \"TextControlBackgroundFocused\");", bar, StringComparison.Ordinal);
	}

	// ---- the contrast table ----

	/// <summary>Text, and what it is drawn on, per theme: "file|key" for each, in the side's dictionary of the file.</summary>
	public static TheoryData<string, string, string> Pairs() => new()
	{
		// theme, text, ground ("G:" a Glass.xaml key; others the theme's own)
		{ "Classic", "G:GlassTextPrimaryBrush", "G:NixieDeepBrush" },
		{ "Classic", "G:GlassTextSecondaryBrush", "G:NixieDeepBrush" },
		{ "Classic", "G:GlassTextPrimaryBrush", "G:GlassPanelSolidBrush" },
		{ "Classic", "G:GlassTextSecondaryBrush", "G:GlassPanelSolidBrush" },
		{ "Classic", "G:GlassTextPrimaryBrush", "G:GlassPanelStrongSolidBrush" },
		{ "Classic", "G:GlassTextSecondaryBrush", "G:GlassPanelStrongSolidBrush" },
		{ "Classic", "G:GlassTextPrimaryBrush", "G:GlassOverlaySolidBrush" },
		{ "Classic", "G:GlassTextPrimaryBrush", "G:GlassTitleBarSolidBrush" },
		{ "Classic", "G:GlassTextSecondaryBrush", "G:GlassTitleBarSolidBrush" },
		{ "Classic", "G:NixieDangerForegroundBrush", "G:GlassPanelStrongSolidBrush" },
		{ "DriveIn", "DriveInPageTextBrush", "DriveInGroundBrush" },
		{ "DriveIn", "DriveInPageTextSecondaryBrush", "DriveInGroundBrush" },
		{ "DriveIn", "DriveInHeaderTextBrush", "DriveInGroundBrush" },
		{ "DriveIn", "DriveInBoardTextBrush", "DriveInBoardBrush" },
		{ "DriveIn", "DriveInBoardTextSecondaryBrush", "DriveInBoardBrush" },
		{ "DriveIn", "DriveInEntryForegroundBrush", "DriveInBoardBrush" },
		{ "DriveIn", "DriveInKickerBrush", "DriveInBoardBrush" },
		{ "DriveIn", "DriveInTileRestBrush", "DriveInTileBrush" },
		{ "DriveIn", "DriveInPresetLitTextBrush", "DriveInPresetLitTileBrush" },
		{ "DriveIn", "DriveInScreenTextBrush", "DriveInScreenFrameBrush" },
		{ "DriveIn", "G:GlassTextPrimaryBrush", "DriveInGroundBrush" },
		{ "DriveIn", "G:GlassTextSecondaryBrush", "DriveInGroundBrush" },
		{ "Cinematic", "G:GlassTextPrimaryBrush", "CinematicNightBrush" },
		{ "Cinematic", "G:GlassTextSecondaryBrush", "CinematicNightBrush" },
		{ "Cinematic", "G:GlassTextPrimaryBrush", "PageGroundBrush" },
		{ "Cinematic", "G:GlassTextSecondaryBrush", "PageGroundBrush" },
		{ "Cinematic", "CinematicKickerBrush", "CinematicArtGroundBrush" },
		{ "Cinematic", "CinematicNumberBrush", "CinematicArtGroundBrush" },
		{ "Cinematic", "CinematicOnArtSecondaryBrush", "CinematicArtGroundBrush" },
		{ "Editorial", "G:GlassTextPrimaryBrush", "EditorialGroundBrush" },
		{ "Editorial", "G:GlassTextSecondaryBrush", "EditorialGroundBrush" },
		{ "Editorial", "G:GlassTextPrimaryBrush", "EditorialPanelBrush" },
		{ "Editorial", "G:GlassTextSecondaryBrush", "EditorialPanelBrush" },
		{ "Editorial", "EditorialKickerBrush", "EditorialGroundBrush" },
		{ "Editorial", "EditorialNumberBrush", "EditorialGroundBrush" },
		{ "Editorial", "EditorialHighlightTextBrush", "EditorialPanelBrush" },
		{ "Editorial", "EditorialLitTextBrush", "EditorialGroundBrush" },
	};

	private static readonly HashSet<string> s_glassMapped = [.. PaletteTheme.GlassKeys, .. PaletteTheme.NixieThemeKeys];

	// a key's colors on a side, and whether a palette recolors it
	private static (List<(Rgb Color, byte Alpha)> Colors, bool Mapped) Read(string theme, string reference, bool light)
	{
		var glass = reference.StartsWith("G:", StringComparison.Ordinal);
		var key = glass ? reference[2..] : reference;
		var files = glass ? ["Styles/Glass.xaml"] : s_themeFiles[theme];
		foreach (var file in files)
		{
			var sides = Sides(file).Where(d => light ? (string?)d.Attribute(X + "Key") == "Light" : (string?)d.Attribute(X + "Key") is "Dark" or "Default").ToList();
			foreach (var side in sides)
			{
				if (side.Elements().FirstOrDefault(e => (string?)e.Attribute(X + "Key") == key) is { } element)
				{
					var colors = Literals(element).Select(Parse).OfType<(Rgb, byte)>().ToList();
					var mapped = glass ? s_glassMapped.Contains(key) : PaletteTheme.LayoutKeys[theme].Contains(key);
					return (colors, mapped);
				}
			}
		}

		throw new InvalidOperationException($"{theme}: {key} not on the {(light ? "light" : "dark")} side");
	}

	[Theory]
	[MemberData(nameof(Pairs))]
	public void Text_reads_on_its_ground_in_every_palette_light_and_dark(string theme, string text, string ground)
	{
		var set = ThemePalettes.For(theme);
		foreach (var light in new[] { false, true })
		{
			var (texts, textMapped) = Read(theme, text, light);
			var (grounds, groundMapped) = Read(theme, ground, light);
			foreach (var palette in set.All)
			{
				var worst = double.MaxValue;
				foreach (var (g, ga) in grounds)
				{
					// a see-through ground over the darkest (dark) or lightest (light) the window can be under it: black or white
					var under = light ? 1.0 : 0.0;
					var gy = ga * (groundMapped ? palette.Map(g, light) : g).Luminance / 255 + (1 - ga / 255.0) * under;
					foreach (var (t, _) in texts)
					{
						worst = Math.Min(worst, OkLab.Contrast((textMapped ? palette.Map(t, light) : t).Luminance, gy));
					}
				}

				output.WriteLine($"{theme} | {(light ? "light" : "dark")} | {palette.Id} | {text} on {ground} | {worst:0.00}");
				Assert.True(worst >= 4.5, $"{theme} {(light ? "light" : "dark")} {palette.Id}: {text} on {ground} is {worst:0.00}:1");
			}
		}
	}

	/// <summary>Each theme's grounds and panels, for the accent's text.</summary>
	public static TheoryData<string, string, bool> AccentGrounds() => new()
	{
		{ "Classic", "G:NixieDeepBrush", false }, { "Classic", "G:NixieDeepBrush", true },
		{ "Classic", "G:GlassPanelStrongSolidBrush", false }, { "Classic", "G:GlassPanelStrongSolidBrush", true },
		{ "DriveIn", "DriveInGroundBrush", false }, { "DriveIn", "DriveInGroundBrush", true },
		{ "DriveIn", "DriveInBoardBrush", false },
		{ "Cinematic", "CinematicNightBrush", false }, { "Cinematic", "CinematicNightBrush", true },
		{ "Editorial", "EditorialGroundBrush", false }, { "Editorial", "EditorialGroundBrush", true },
		{ "Editorial", "EditorialPanelBrush", false }, { "Editorial", "EditorialPanelBrush", true },
	};

	[Theory]
	[MemberData(nameof(AccentGrounds))]
	public void Every_accents_text_reads_on_the_themes_grounds_in_every_palette(string theme, string ground, bool light)
	{
		var (grounds, mapped) = Read(theme, ground, light);
		foreach (var palette in ThemePalettes.For(theme).All)
		{
			var (dark, pale) = (palette.AccentBackground(false), palette.AccentBackground(true));
			foreach (var choice in AccentChoices.All)
			{
				// the theme's own: its fixed pink on dark (its text, #FF9EB1), crimson on light
				var accentText = choice.Color is { } swatch ? AccentPalette.Build(swatch, light, dark, pale).Text : light ? new Rgb(0xBC, 0x1E, 0x47) : new Rgb(0xFF, 0x9E, 0xB1);
				foreach (var (g, _) in grounds)
				{
					var contrast = AccentPalette.Contrast(accentText, mapped ? palette.Map(g, light) : g);
					Assert.True(contrast >= 4.5, $"{theme} {palette.Id} {(light ? "light" : "dark")}: {choice.Id}'s text {accentText.Hex} on {ground} is {contrast:0.00}:1");
				}
			}
		}
	}

	// ---- the app's side ----

	[Fact]
	public void PaletteTheme_attaches_after_the_accent_and_the_scene_and_stage_follow_it()
	{
		var app = File.ReadAllText(AppFile("App.xaml.cs"));
		var accent = app.IndexOf("AccentTheme.Attach(", StringComparison.Ordinal);
		var palette = app.IndexOf("PaletteTheme.Attach(", StringComparison.Ordinal);
		Assert.True(accent > 0 && palette > accent, "PaletteTheme.Attach after AccentTheme.Attach");
		// colors drawn in code read the palette, and draw again when it changes
		var scene = File.ReadAllText(AppFile("Themes", "DriveIn", "Controls", "DriveInScene.cs"));
		Assert.Contains("PaletteTheme.Changed += OnModeChanged", scene, StringComparison.Ordinal);
		Assert.Contains("PaletteTheme.Changed -= OnModeChanged", scene, StringComparison.Ordinal);
		Assert.Contains("PaletteTheme.Map(light ? C(\"#FBEFEA\") : C(\"#1A0710\"), light)", scene, StringComparison.Ordinal);
		var stage = File.ReadAllText(AppFile("Themes", "DriveIn", "Controls", "ItemStage.cs"));
		Assert.Contains("PaletteTheme.Changed += OnPaletteChanged", stage, StringComparison.Ordinal);
		Assert.Contains("PaletteTheme.Changed -= OnPaletteChanged", stage, StringComparison.Ordinal);
		var cards = File.ReadAllText(AppFile("Themes", "Cinematic", "CinematicResources.cs"));
		Assert.Contains("FluentFin.Services.PaletteTheme.LayoutMerged();", cards, StringComparison.Ordinal);
		// NixieTheme writes the glass through the palette, the title bar and the lit edge included
		var nixie = File.ReadAllText(AppFile("Services", "NixieTheme.cs"));
		Assert.Contains("private static Color C(Rgb c, bool light, byte alpha = 255) => Map(", nixie, StringComparison.Ordinal);
		Assert.Contains("stop.Color = Scaled(Map(original, d == _light), level);", nixie, StringComparison.Ordinal);
		Assert.Contains("\"GlassTitleBarBrush\"", nixie, StringComparison.Ordinal);
	}

	// the gate's palette114 row in Classic: Settings stayed plum under every palette (the window's dusk sky was drawn in code)
	[Fact]
	public void The_windows_dusk_scene_draws_its_sky_hills_and_vignette_in_the_palette_and_keeps_its_sun_and_stars()
	{
		var view = File.ReadAllText(AppFile("Controls", "AmbientBackdropView.xaml.cs"));
		Assert.Contains("PaletteTheme.Changed += OnPaletteChanged;", view, StringComparison.Ordinal);
		Assert.Contains("PaletteTheme.Changed -= OnPaletteChanged;", view, StringComparison.Ordinal);
		Assert.Contains("private void OnPaletteChanged(object? sender, EventArgs e) => OnUi(BuildScene);", view, StringComparison.Ordinal);
		Assert.Contains("Windows.UI.Color G(Rgb c, double alpha = 1) => PaletteTheme.Map(C(c, alpha), light);", view, StringComparison.Ordinal);
		// the ground: the sky's bands and its soft two stops, the hills and the saguaro, the vignette
		foreach (var ground in new[]
		{
			"Color = G(color), Offset = i == 0", "Color = G(color), Offset = i == bands.Count - 1", "Color = G(top)", "Color = G(bottom)",
			// 1.14.2: the hills in the palette, then in the accent's hue (AccentTheme.InAccentHue keeps the palette's luminance)
			"AccentTheme.InAccentHue(G(DuskScene.Hill(hill, light)))", "FarHill.Fill = new SolidColorBrush(Hill(DuskHill.Far))",
			"MesaHill.Fill = new SolidColorBrush(Hill(DuskHill.Mesa))", "NearHill.Fill = new SolidColorBrush(Hill(DuskHill.Near))",
			"Saguaro.Fill = new SolidColorBrush(Hill(DuskHill.Near))", "Color = G(DuskScene.Night, 0)", "Color = G(DuskScene.Night, DuskScene.VignetteAlpha(light))",
		})
		{
			Assert.Contains(ground, view, StringComparison.Ordinal);
		}

		Assert.DoesNotContain("C(DuskScene.Hill(", view, StringComparison.Ordinal);
		Assert.DoesNotContain("C(DuskScene.Night", view, StringComparison.Ordinal);
		// decoration stays: the sun, its rings, the stars
		Assert.Contains("Color = C(sunTop)", view, StringComparison.Ordinal);
		Assert.Contains("C(DuskScene.RingColor(light), DuskScene.RingOpacity[i])", view, StringComparison.Ordinal);
		Assert.Contains("C(DuskScene.StarColor(light))", view, StringComparison.Ordinal);
		// Drive-in's sign-in screen face, where the form sits
		var lot = File.ReadAllText(AppFile("Themes", "DriveIn", "Controls", "SignInLot.cs"));
		Assert.Contains("PaletteTheme.Map(DriveInScene.C(\"#F0170509\"), light: false)", lot, StringComparison.Ordinal);
	}

	[Fact]
	public void Settings_has_the_palette_chips_under_the_theme_and_over_the_accent_with_a_heading_and_a_name()
	{
		var page = XDocument.Load(AppFile("Views", "SettingsPage.xaml"));
		var theme = page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "ThemeSection");
		var section = page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "PaletteSection");
		var accent = page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "AccentSection");
		Assert.Same(theme.Parent, section.Parent);
		Assert.Equal(theme, section.ElementsBeforeSelf().Last(e => e.Name.LocalName != "Comment"));
		Assert.Contains(accent, section.ElementsAfterSelf());
		Assert.Contains(section.Descendants(), e => (string?)e.Attribute("Text") == "Palette" && (string?)e.Attribute("AutomationProperties.HeadingLevel") == "Level3");
		Assert.Contains(section.Descendants(), e => e.Name.LocalName == "PalettePicker");
		// inside SettingsGroups, the panel Find a setting narrows
		Assert.Contains(section.Ancestors(), e => (string?)e.Attribute(X + "Name") == "SettingsGroups");
		var list = XDocument.Load(AppFile("Controls", "PalettePicker.xaml")).Descendants().Single(e => e.Name.LocalName == "GridView");
		Assert.Equal("Palette", (string?)list.Attribute("AutomationProperties.Name"));
		Assert.Equal("False", (string?)list.Attribute("SingleSelectionFollowsFocus"));
		// a chip is a rounded square, not a pill (DESIGN.md: no oblong ovals)
		var chip = XDocument.Load(AppFile("Controls", "PalettePicker.xaml")).Descendants().First(e => e.Name.LocalName == "Border");
		Assert.Equal("8", (string?)chip.Attribute("CornerRadius"));
		Assert.True(double.Parse((string)chip.Attribute("Width")!, CultureInfo.InvariantCulture) / double.Parse((string)chip.Attribute("Height")!, CultureInfo.InvariantCulture) < 1.5);
		var code = File.ReadAllText(AppFile("Views", "SettingsPage.xaml.cs"));
		Assert.Contains("Loaded += (_, _) => PalettePicker.Attach();", code, StringComparison.Ordinal);
		Assert.Contains("Unloaded += (_, _) => PalettePicker.Detach();", code, StringComparison.Ordinal);
	}

	// ---- the picker ----

	[Fact]
	public void The_picker_lists_the_themes_four_its_own_first_and_marks_the_one_shown()
	{
		var set = ThemePalettes.DriveIn;
		var vm = new ViewModels.PalettePickerViewModel(_ => { }, () => set.Find("Dusk"), () => set);
		Assert.Equal(["Sunset (default)", "Dusk", "Diner", "Midnight"], vm.Options.Select(o => o.Name));
		Assert.Equal(vm.Options.Select(o => o.Name), vm.Options.Select(o => o.ToString()));
		Assert.Equal("Dusk", vm.Selected?.Name);
		Assert.Contains("Drive-in's", vm.Description);
		Assert.All(vm.Options, o => Assert.EndsWith(".", o.Description));
	}

	[Fact]
	public void A_pick_chooses_once_and_a_theme_switch_lists_that_themes_palettes_and_its_pick_without_choosing()
	{
		ThemePaletteSet set = ThemePalettes.Classic;
		var current = set.Default;
		var picks = new List<string>();
		var vm = new ViewModels.PalettePickerViewModel(p => { picks.Add(p.Id); current = p; }, () => current, () => set);
		Assert.Equal("Plum (default)", vm.Selected?.Name);

		vm.Selected = vm.Options.Single(o => o.Name == "OLED black");
		Assert.Equal(["Oled"], picks);
		Assert.Equal("OLED black", vm.Selected?.Name);

		// another theme with its own pick: its four listed and its pick shown, nothing chosen
		set = ThemePalettes.Editorial;
		current = set.Find("Ink");
		vm.Sync();
		Assert.Equal(["Rose (default)", "Paper", "Ink", "Graphite"], vm.Options.Select(o => o.Name));
		Assert.Equal("Ink", vm.Selected?.Name);
		Assert.Contains("Editorial's", vm.Description);
		Assert.Equal(["Oled"], picks);

		// the way back: the theme's own is a pick like the others; the one shown already chooses nothing
		vm.Selected = vm.Options.Single(o => o.Name == "Ink");
		vm.Selected = vm.Options[0];
		Assert.Equal(["Oled", "Rose"], picks);
		Assert.Equal("Rose (default)", vm.Selected?.Name);
	}

	[Fact]
	public void The_chips_show_each_palettes_ground_and_surface_on_the_side_drawn()
	{
		var set = ThemePalettes.Editorial;
		var vm = new ViewModels.PalettePickerViewModel(_ => { }, () => set.Default, () => set);
		var dark = vm.Options.Select(o => o.Hexes).ToList();
		Assert.Equal(4, dark.Distinct().Count());
		Assert.Equal(("#160610", "#2A0C18"), dark[0]);
		vm.SetLight(true);
		var light = vm.Options.Select(o => o.Hexes).ToList();
		Assert.Equal(("#FFF6F3", "#FCE8E4"), light[0]);
		Assert.All(light, h => Assert.True(new Rgb(Convert.ToByte(h.Ground[1..3], 16), Convert.ToByte(h.Ground[3..5], 16), Convert.ToByte(h.Ground[5..], 16)).Luminance > 0.6, $"a light chip's ground {h.Ground}"));
		Assert.All(dark, h => Assert.True(new Rgb(Convert.ToByte(h.Ground[1..3], 16), Convert.ToByte(h.Ground[3..5], 16), Convert.ToByte(h.Ground[5..], 16)).Luminance < 0.05, $"a dark chip's ground {h.Ground}"));
	}
}
