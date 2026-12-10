using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Controls;
using FluentFin.Core.Theming;
using FluentFin.Services;
using FluentFin.Themes.DriveIn.Controls;
using FluentFin.ViewModels;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.13: Settings &gt; Appearance &gt; Accent color, the app's side. Every brush that draws the accent is recolored in place
/// (AccentTheme): Glass.xaml's and the layout themes' by key, WinUI's through Styles/Accent.xaml (generated from WinUI's
/// generic.xaml), the glows through AccentGlow, Drive-in's seek tube through NeonUnderline. These pin each part, so an accent
/// added later in a color of its own (a brush the setting never reaches) fails here.
/// </summary>
public sealed class AccentXamlTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	// the theme's own accent ramp, as App.xaml and the themes write it: a brush in one of these colors is the accent
	private static readonly HashSet<string> OwnAccentHexes = ["F96985", "BC1E47", "E6385F", "F05A7A", "D0294F", "9E173B", "7A102D", "FF9EB1"];

	// brushes in the theme's own accent colors the setting leaves as they are, and why
	private static readonly Dictionary<string, string> LeftAsTheyAre = new()
	{
		["NixieThemeOwnAccentBrush"] = "the \"Theme's own\" swatch itself",
		["PreviewPink"] = "the theme picker's pictures of the themes",
	};

	private static string AppFile(params string[] parts) => AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]));

	private static XDocument Xaml(params string[] parts) => XDocument.Load(AppFile(parts));

	private static string Code(params string[] parts)
	{
		var source = File.ReadAllText(AppFile(parts));
		return string.Join('\n', source.Split('\n').Select(l => Regex.Replace(l, @"//.*$", "")));
	}

	private static string? Key(XElement e) => (string?)e.Attribute(X + "Key");

	// the file's first theme dictionary named <name> (App.xaml's are inside Application.Resources)
	private static XElement ThemeDictionary(XDocument doc, string name) => ThemeDictionaries(doc).First(e => Key(e) == name);

	private static IEnumerable<XElement> ThemeDictionaries(XDocument doc) =>
		doc.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary.ThemeDictionaries").SelectMany(t => t.Elements());

	// "#F96985" or "#29F96985": the color without its alpha, upper case
	private static string? Hex6(string? value) =>
		value is { } v && Regex.Match(v, @"^#(?:[0-9A-Fa-f]{2})?([0-9A-Fa-f]{6})$") is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

	private static Dictionary<string, string> Ramp(string side)
	{
		var dictionary = ThemeDictionary(Xaml("App.xaml"), side);
		return AccentTheme.RampKeys.ToDictionary(k => k, k => Hex6(dictionary.Elements().Single(e => Key(e) == k).Value.Trim())!);
	}

	private static IEnumerable<string> AppXamlFiles()
	{
		var root = Path.GetDirectoryName(AppFile("App.xaml"))!;
		return Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
			.Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar)[0].Equals("obj", StringComparison.OrdinalIgnoreCase)
				&& !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar)[0].Equals("bin", StringComparison.OrdinalIgnoreCase));
	}

	// --- Styles/Accent.xaml: WinUI's accent as the app's own brushes -------------------------------------------------------

	[Fact]
	public void Accent_xaml_has_dark_light_and_high_contrast_dictionaries_and_no_default()
	{
		var names = ThemeDictionaries(Xaml("Styles", "Accent.xaml")).Select(e => Key(e) ?? "").ToArray();
		Assert.Equal(["Dark", "Light", "HighContrast"], names);
	}

	[Fact]
	public void In_high_contrast_Accent_xaml_gives_WinUIs_own_values_for_every_key()
	{
		// the system colors, never a color of the theme's (the HighContrast dictionary is not one AccentTheme changes)
		var generic = Regex.Match(GenericXaml(), "<ResourceDictionary x:Key=\"HighContrast\">(.*?)</ResourceDictionary>", RegexOptions.Singleline).Groups[1].Value;
		var theirs = new Dictionary<string, string>();
		foreach (Match m in Regex.Matches(generic, @"<([\w:]+) x:Key=""(\w+)""[^>]*?(/>|>.*?</\1>)", RegexOptions.Singleline))
		{
			theirs.TryAdd(m.Groups[2].Value, Regex.Replace(m.Value, @"\s+", " "));
		}

		var accent = Xaml("Styles", "Accent.xaml");
		var contrast = ThemeDictionary(accent, "HighContrast").Elements().ToDictionary(e => Key(e)!);
		foreach (var side in new[] { "Dark", "Light" })
		{
			foreach (var key in ThemeDictionary(accent, side).Elements().Select(e => Key(e)!))
			{
				Assert.True(contrast.ContainsKey(key), $"{key} has no high contrast value");
			}
		}

		foreach (var (key, e) in contrast)
		{
			Assert.True(theirs.TryGetValue(key, out var own), $"{key} is not one of WinUI's high contrast keys");
			if (own.StartsWith("<LinearGradientBrush", StringComparison.Ordinal))
			{
				// a gradient (the focused underline): the focused border high contrast draws, all of it the user's highlight
				Assert.Equal(("StaticResource", "SystemControlHighlightAccentBrush"), (e.Name.LocalName, (string?)e.Attribute("ResourceKey")));
				continue;
			}

			foreach (var attribute in e.Attributes().Where(a => a.Name.LocalName is "Color" or "ResourceKey" or "Opacity"))
			{
				// WinUI's two in the accent ramp (SystemAccentColor) are the system's highlight here
				var value = attribute.Value == "{ThemeResource SystemColorHighlightColor}" && own.Contains("{ThemeResource SystemAccentColor}")
					? "{ThemeResource SystemAccentColor}" : attribute.Value;
				Assert.Contains($"{attribute.Name.LocalName}=\"{value}\"", own);
			}
		}

		Assert.DoesNotContain(contrast.Values, e => Hex6((string?)e.Attribute("Color")) is not null);
	}

	[Fact]
	public void Accent_xaml_is_merged_right_after_WinUIs_own_so_the_apps_dictionaries_still_win()
	{
		var merged = Xaml("App.xaml").Descendants().Single(e => e.Name.LocalName == "ResourceDictionary.MergedDictionaries").Elements().ToArray();
		Assert.Equal("XamlControlsResources", merged[0].Name.LocalName);
		Assert.Equal("/Styles/Accent.xaml", (string?)merged[1].Attribute("Source"));
	}

	[Theory]
	[InlineData("Dark")]
	[InlineData("Light")]
	public void Every_brush_of_Accent_xaml_is_a_step_of_App_xamls_ramp_so_the_themes_own_look_is_unchanged(string side)
	{
		var ramp = Ramp(side).Values.ToHashSet();
		var entries = ThemeDictionary(Xaml("Styles", "Accent.xaml"), side).Elements().ToArray();
		var brushes = entries.Where(e => e.Name.LocalName == "SolidColorBrush").ToArray();
		Assert.True(brushes.Length >= 20, $"{brushes.Length} brushes");
		Assert.All(brushes, b => Assert.Contains(Hex6((string?)b.Attribute("Color")) ?? "?", ramp));
		// a gradient: one of its stops at least (the underline's line; its faint rest is WinUI's own stroke)
		var gradients = entries.Where(e => e.Name.LocalName == "LinearGradientBrush").ToArray();
		Assert.NotEmpty(gradients);
		Assert.All(gradients, g => Assert.Contains(g.Descendants().Where(s => s.Name.LocalName == "GradientStop"), s => ramp.Contains(Hex6((string?)s.Attribute("Color")) ?? "?")));
	}

	[Theory]
	[InlineData("Dark")]
	[InlineData("Light")]
	public void Every_key_of_Accent_xaml_is_a_brush_of_its_own_never_an_alias(string side)
	{
		// an alias (StaticResource) in a theme dictionary resolves against the theme shown when it is first read: the other
		// side's came out in this side's colors (1.13's log: Light's HyperlinkForegroundPointerOver was the dark pink)
		var entries = ThemeDictionary(Xaml("Styles", "Accent.xaml"), side).Elements().ToArray();
		Assert.True(entries.Length >= 100, $"{entries.Length} keys");
		Assert.All(entries, e => Assert.Contains(e.Name.LocalName, new[] { "SolidColorBrush", "LinearGradientBrush" }));
	}

	// WinUI's brushes of one side (generic.xaml's "Default" or "Light") that draw a step of the accent ramp, whatever their kind,
	// as Accent.xaml must have them: "solid #RRGGBB opacity" or "gradient mapping start end offset #color; ..." (an accent stop's
	// color from App.xaml's ramp, another stop's as generic.xaml gives it); and the ones left (AcrylicBrush), with their kind
	private static (Dictionary<string, string> Want, List<string> Left) WinUiAccentBrushes(string generic, string genericSide, Dictionary<string, string> ramp)
	{
		var dictionary = Regex.Match(generic, $"<ResourceDictionary x:Key=\"{genericSide}\">(.*?)</ResourceDictionary>", RegexOptions.Singleline).Groups[1].Value;
		var want = new Dictionary<string, string>();
		var left = new List<string>();
		foreach (Match m in Regex.Matches(dictionary, @"<([\w:]+) x:Key=""(\w+)""([^>]*?)(/>|>(.*?)</\1>)", RegexOptions.Singleline))
		{
			if (!m.Value.Contains("SystemAccentColor", StringComparison.Ordinal))
			{
				continue;
			}

			var kind = m.Groups[1].Value.Replace("media:", "", StringComparison.Ordinal);
			var key = m.Groups[2].Value;
			switch (kind)
			{
				case "SolidColorBrush":
					var step = Regex.Match(m.Groups[3].Value, @"Color=""\{ThemeResource (SystemAccentColor\w*)\}""");
					var opacity = Regex.Match(m.Groups[3].Value, @"Opacity=""([\d.]+)""");
					want.TryAdd(key, $"solid #{ramp[step.Groups[1].Value]} {(opacity.Success ? opacity.Groups[1].Value : "-")}");
					break;
				case "LinearGradientBrush":
					var stops = Regex.Matches(m.Groups[5].Value, @"<GradientStop Offset=""([\d.]+)"" Color=""\{(?:Theme|Static)Resource (\w+)\}""").Select(s =>
						$"{s.Groups[1].Value} {(ramp.TryGetValue(s.Groups[2].Value, out var hex) ? "#" + hex : Regex.Match(dictionary, $"<Color x:Key=\"{s.Groups[2].Value}\">(#[0-9A-Fa-f]+)</Color>").Groups[1].Value.ToUpperInvariant())}");
					want.TryAdd(key, $"gradient {Attr(m.Value, "MappingMode")} {Attr(m.Value, "StartPoint")} {Attr(m.Value, "EndPoint")} {string.Join("; ", stops)}");
					break;
				default:
					left.Add($"{kind} {key}");
					break;
			}
		}

		// and every control key that aliases one, at any depth: the same
		var aliases = Regex.Matches(dictionary, @"<StaticResource x:Key=""(\w+)"" ResourceKey=""(\w+)""").Select(m => (Key: m.Groups[1].Value, To: m.Groups[2].Value)).ToArray();
		for (var changed = true; changed;)
		{
			changed = false;
			foreach (var (key, to) in aliases)
			{
				if (want.TryGetValue(to, out var target) && want.TryAdd(key, target))
				{
					changed = true;
				}
			}
		}

		return (want, left);

		static string Attr(string element, string name) => Regex.Match(element, $"{name}=\"([^\"]*)\"").Groups[1].Value;
	}

	// an entry of Accent.xaml in the same form
	private static string Ours(XElement e) => e.Name.LocalName switch
	{
		"SolidColorBrush" => $"solid #{Hex6((string?)e.Attribute("Color"))} {(string?)e.Attribute("Opacity") ?? "-"}",
		"LinearGradientBrush" => $"gradient {(string?)e.Attribute("MappingMode")} {(string?)e.Attribute("StartPoint")} {(string?)e.Attribute("EndPoint")} "
			+ string.Join("; ", e.Descendants().Where(s => s.Name.LocalName == "GradientStop").Select(s => $"{(string?)s.Attribute("Offset")} {((string?)s.Attribute("Color"))?.ToUpperInvariant()}")),
		_ => e.Name.LocalName,
	};

	[Theory]
	[InlineData("Dark", "Default")]
	[InlineData("Light", "Light")]
	public void Accent_xaml_has_every_accent_brush_of_the_WinUI_the_app_builds_with_whatever_its_kind(string side, string genericSide)
	{
		// every brush of WinUI's that draws the accent, a gradient as well as a solid brush: a kind left out keeps the theme's own
		// color under a swatch (a focused text box's underline is a gradient, and stayed pink with Teal on: the review)
		var generic = GenericXaml();
		var (want, left) = WinUiAccentBrushes(generic, genericSide, Ramp(side));
		var ours = ThemeDictionary(Xaml("Styles", "Accent.xaml"), side).Elements().ToDictionary(e => Key(e)!);
		Assert.Contains(want, w => w.Value.StartsWith("gradient", StringComparison.Ordinal));
		foreach (var (key, shape) in want)
		{
			Assert.True(ours.TryGetValue(key, out var brush), $"WinUI's {key} ({shape}) is not in Accent.xaml: regenerate it (tools/accent/gen_accent_xaml.py)");
			Assert.Equal(shape, Ours(brush));
		}

		Assert.Equal(want.Count, ours.Count);

		// what is left: acrylic only, and only what nothing draws (no WinUI template or alias, no page of the app names it)
		var app = string.Join("\n", AppXamlFiles().Select(File.ReadAllText));
		foreach (var entry in left)
		{
			var key = entry.Split(' ')[1];
			Assert.StartsWith("AcrylicBrush ", entry, StringComparison.Ordinal);
			var named = Regex.Matches(generic, $@"(Resource {key}\}}|ResourceKey=""{key}"")").Count + Regex.Matches(app, $@"\b{key}\b").Count;
			Assert.True(named == 0, $"WinUI's {entry} draws the accent and is named {named} times: Accent.xaml needs it too");
		}
	}

	[Fact]
	public void The_coverage_check_finds_a_gradient_left_out()
	{
		// the check above against a generic.xaml with one gradient accent brush: an Accent.xaml without it fails
		const string generic = """
			<ResourceDictionary x:Key="Default">
			    <Color x:Key="ControlStrokeColorDefault">#12FFFFFF</Color>
			    <SolidColorBrush x:Key="AccentFillColorDefaultBrush" Color="{ThemeResource SystemAccentColorLight2}" />
			    <LinearGradientBrush x:Key="TextControlElevationBorderFocusedBrush" MappingMode="Absolute" StartPoint="0,0" EndPoint="0,2">
			        <LinearGradientBrush.GradientStops>
			            <GradientStop Offset="1.0" Color="{ThemeResource SystemAccentColorLight2}" />
			            <GradientStop Offset="1.0" Color="{StaticResource ControlStrokeColorDefault}" />
			        </LinearGradientBrush.GradientStops>
			    </LinearGradientBrush>
			    <StaticResource x:Key="TextControlBorderBrushFocused" ResourceKey="TextControlElevationBorderFocusedBrush" />
			</ResourceDictionary>
			""";
		var (want, left) = WinUiAccentBrushes(generic, "Default", Ramp("Dark"));
		Assert.Empty(left);
		Assert.Equal(["AccentFillColorDefaultBrush", "TextControlElevationBorderFocusedBrush", "TextControlBorderBrushFocused"], want.Keys.ToArray());
		Assert.Equal($"gradient Absolute 0,0 0,2 1.0 #{Ramp("Dark")["SystemAccentColorLight2"]}; 1.0 #12FFFFFF", want["TextControlBorderBrushFocused"]);
		// Accent.xaml's own has both, in that form
		var ours = ThemeDictionary(Xaml("Styles", "Accent.xaml"), "Dark").Elements().ToDictionary(e => Key(e)!);
		Assert.Equal(want["TextControlElevationBorderFocusedBrush"], Ours(ours["TextControlElevationBorderFocusedBrush"]));
		Assert.Equal(want["TextControlBorderBrushFocused"], Ours(ours["TextControlBorderBrushFocused"]));
	}

	[Fact]
	public void AccentTheme_recolors_a_gradients_accent_stops_and_gives_selected_text_its_own_step()
	{
		var source = Code("Services", "AccentTheme.cs");
		// a gradient's stops, matched to the ramp like a brush
		Assert.Contains("entry.Value is GradientBrush gradient", source);
		Assert.Contains("stop.Color = next;", source);
		// the selection's brushes take AccentPalette.Selection, which white text reads on
		Assert.Contains("SelectionKeys.Contains(key)", source);
		foreach (var swatch in AccentChoices.Swatches)
		{
			foreach (var light in new[] { false, true })
			{
				var p = AccentPalette.Build(swatch.Color!.Value, light);
				Assert.Equal(p.Selection, AccentTheme.Step(p, AccentTheme.SelectionStep));
				Assert.True(AccentPalette.Contrast(AccentPalette.White, AccentTheme.Step(p, AccentTheme.SelectionStep)) >= 4.5, $"{swatch.Id}");
			}
		}

		// both are in Accent.xaml on each side, on the ramp's base step (what the step is matched by)
		var accent = Xaml("Styles", "Accent.xaml");
		foreach (var side in new[] { "Dark", "Light" })
		{
			var entries = ThemeDictionary(accent, side).Elements().ToDictionary(e => Key(e)!);
			foreach (var key in AccentTheme.SelectionKeys)
			{
				Assert.Equal(Ramp(side)["SystemAccentColor"], Hex6((string?)entries[key].Attribute("Color")));
			}
		}
	}

	[Fact]
	public void No_part_of_the_app_draws_a_color_of_the_accent_ramp_itself()
	{
		// a color resource ({ThemeResource SystemAccentColor}) is no brush: nothing can recolor it in place, so a swatch never
		// reaches it (EpisodeRow's "More" stayed pink on hover: the review). App.xaml defines the ramp; Accent.xaml is generated
		var found = new List<string>();
		foreach (var file in AppXamlFiles().Where(f => !f.EndsWith(Path.Combine("Styles", "Accent.xaml"), StringComparison.OrdinalIgnoreCase)))
		{
			foreach (var e in XDocument.Load(file).Descendants())
			{
				foreach (var a in e.Attributes().Where(a => a.Name != X + "Key"))
				{
					if (Regex.IsMatch(a.Value, @"^\{(?:Theme|Static)Resource SystemAccentColor\w*\}$") || (a.Name.LocalName == "ResourceKey" && a.Value.StartsWith("SystemAccentColor", StringComparison.Ordinal)))
					{
						found.Add($"{Path.GetFileName(file)}: {e.Name.LocalName}.{a.Name.LocalName}={a.Value}");
					}
				}
			}
		}

		Assert.Empty(found);
		// nor in code: only AccentTheme names the ramp (to read it)
		var root = Path.GetDirectoryName(AppFile("App.xaml"))!;
		var inCode = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
			.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
				&& !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
				&& !f.EndsWith("AccentTheme.cs", StringComparison.Ordinal))
			.Where(f => File.ReadAllText(f).Contains("\"SystemAccentColor", StringComparison.Ordinal))
			.Select(Path.GetFileName)
			.ToArray();
		Assert.Empty(inCode);
	}

	[Fact]
	public void A_failure_to_show_the_accent_on_a_theme_switch_is_logged_never_thrown()
	{
		// ThemeResources raises Applied inside its Show, before the switch reloads the page shown: a throw from the accent there
		// skipped that reload and left the old theme's page under the new dictionary (the 1.7.5 crash path)
		var source = Code("Services", "AccentTheme.cs");
		var handler = Regex.Match(source, @"private static void OnLayoutApplied\(.*?\n\t\}", RegexOptions.Singleline).Value;
		Assert.Contains("ShowLogged(", handler);
		Assert.DoesNotContain(" Show(", handler);
		var logged = Regex.Match(source, @"private static void ShowLogged\(.*?\n\t\}", RegexOptions.Singleline).Value;
		Assert.Matches(@"try\s*\{\s*Show\(choice, why\);\s*\}\s*catch \(Exception ex\)\s*\{\s*_log\?\.LogError\(ex,", logged);
		// and every caller goes through it: the start, the picker, the theme switch and (1.14) a palette change
		Assert.Equal(1, Regex.Matches(source, @"[^\w]Show\(choice, why\)").Count);
		Assert.Equal(4, Regex.Matches(source, @"ShowLogged\((?!AccentChoice)").Count);
		Assert.Contains("ShowLogged(Current, \"palette \" + palette.Id);", source, StringComparison.Ordinal);
	}

	// WinUI's generic.xaml of the Microsoft.WindowsAppSDK.WinUI package the app restored (its obj\project.assets.json)
	private static string GenericXaml()
	{
		using var assets = JsonDocument.Parse(File.ReadAllText(AppFile("obj", "project.assets.json")));
		var library = assets.RootElement.GetProperty("libraries").EnumerateObject()
			.Single(p => p.Name.StartsWith("Microsoft.WindowsAppSDK.WinUI/", StringComparison.OrdinalIgnoreCase));
		var path = library.Value.GetProperty("path").GetString()!;
		var version = library.Name.Split('/')[1];
		Assert.Contains($"Microsoft.WindowsAppSDK.WinUI {version}", File.ReadAllText(AppFile("Styles", "Accent.xaml")));
		foreach (var folder in assets.RootElement.GetProperty("packageFolders").EnumerateObject())
		{
			var file = Path.Combine(folder.Name, path, "lib", "native", "Microsoft.UI", "Themes", "generic.xaml");
			if (File.Exists(file))
			{
				return File.ReadAllText(file);
			}
		}

		throw new FileNotFoundException($"WinUI's generic.xaml ({library.Name}) is in none of the restore's package folders");
	}

	[Fact]
	public void No_dictionary_of_the_app_redefines_a_key_of_Accent_xaml_with_a_color_of_its_own()
	{
		var accent = Xaml("Styles", "Accent.xaml");
		var ours = new[] { "Dark", "Light" }.SelectMany(side => ThemeDictionary(accent, side).Elements()).Select(Key).ToHashSet();
		var found = new List<string>();
		foreach (var file in AppXamlFiles().Where(f => !f.EndsWith(Path.Combine("Styles", "Accent.xaml"), StringComparison.OrdinalIgnoreCase)))
		{
			foreach (var e in XDocument.Load(file).Descendants().Where(e => Key(e) is { } k && ours.Contains(k)))
			{
				// the player's seek bar takes the accent brush itself; its thumb is white on purpose
				var to = (string?)e.Attribute("ResourceKey");
				var color = (string?)e.Attribute("Color");
				if (to == "NixieAccentBrush" || color is "#FFFFFFFF" or "#FFE0E0E0")
				{
					continue;
				}

				found.Add($"{Path.GetFileName(file)}: {Key(e)}");
			}
		}

		Assert.Empty(found);
	}

	// --- the app's own accent brushes ---------------------------------------------------------------------------------------

	[Theory]
	[InlineData("Dark")]
	[InlineData("Light")]
	public void Every_Glass_xaml_key_the_accent_recolors_is_a_brush_of_both_sides(string side)
	{
		var dictionary = ThemeDictionary(Xaml("Styles", "Glass.xaml"), side);
		foreach (var (key, _) in AccentTheme.GlassKeys)
		{
			Assert.Equal("SolidColorBrush", dictionary.Elements().Single(e => Key(e) == key).Name.LocalName);
		}
	}

	[Fact]
	public void Every_layout_theme_key_the_accent_recolors_is_a_brush_of_a_theme_on_both_sides()
	{
		var root = Path.GetDirectoryName(Path.GetDirectoryName(AppFile("Themes", "Editorial", "Editorial.xaml")))!;
		var sides = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
			.SelectMany(f => ThemeDictionaries(XDocument.Load(f)))
			.ToArray();
		foreach (var (key, dark, light) in AccentTheme.LayoutKeys)
		{
			// 1.14.2: a key mapped into the accent's hue may be a gradient (Editorial's sunset rule), its stops each mapped; high
			// contrast's is the system's color, whatever its kind
			bool Kind(XElement e, AccentTheme.Role role) => e.Name.LocalName == "SolidColorBrush" || (role is AccentTheme.Role.Hue or AccentTheme.Role.PaletteHue && e.Name.LocalName is "LinearGradientBrush" or "RadialGradientBrush");
			Assert.Contains(sides, d => Key(d) == "Light" && d.Elements().Any(e => Key(e) == key && Kind(e, light)));
			Assert.Contains(sides, d => Key(d) == "HighContrast" && d.Elements().Any(e => Key(e) == key && e.Name.LocalName == "SolidColorBrush"));
			Assert.Contains(sides, d => Key(d) is "Dark" or "Default" && d.Elements().Any(e => Key(e) == key && Kind(e, dark)));
		}
	}

	[Fact]
	public void Every_brush_in_the_themes_own_accent_is_recolored_or_listed_as_left()
	{
		var recolored = AccentTheme.GlassKeys.Select(k => k.Key)
			.Concat(AccentTheme.ButtonKeys.Select(k => k.Key))
			.Concat(AccentTheme.LayoutKeys.Select(k => k.Key))
			.ToHashSet();
		var missed = new List<string>();
		foreach (var file in AppXamlFiles().Where(f => !f.EndsWith(Path.Combine("Styles", "Accent.xaml"), StringComparison.OrdinalIgnoreCase)))
		{
			foreach (var brush in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "SolidColorBrush" && Key(e) is not null))
			{
				if (Hex6((string?)brush.Attribute("Color")) is { } rgb && OwnAccentHexes.Contains(rgb)
					&& !recolored.Contains(Key(brush)!) && !LeftAsTheyAre.ContainsKey(Key(brush)!))
				{
					missed.Add($"{Path.GetFileName(file)}: {Key(brush)} #{rgb}");
				}
			}
		}

		Assert.Empty(missed);
	}

	// --- 1.14.2: no theme accent hue left under another accent ---------------------------------------------------------------

	/// <summary>
	/// Each theme's own accent hue family (OKLCH hue center and half width, degrees): Editorial's rose to peach, Drive-in's neon
	/// pink, coral and peach, Cinematic's pink and peach, Classic's dusk pink (#F96985 is hue 11, #F7AA9C 31, Nixie's orange 51).
	/// </summary>
	internal static readonly Dictionary<string, (double Center, double Half)> ThemeAccentHues = new()
	{
		["Editorial"] = (20, 32),
		["DriveIn"] = (20, 32),
		["Cinematic"] = (20, 32),
		["Classic"] = (15, 30),
	};

	/// <summary>Below this OKLCH chroma a color reads as a neutral or a near black, whatever its hue (the hunt's threshold).</summary>
	internal const double HueChroma = 0.045;

	// theme brushes in the theme's own accent hue that keep it under another accent, and why
	private static readonly Dictionary<string, string> HueLeft = new()
	{
		["CinematicPlayerPanelBrush"] = "the player bar's near-black panel: a ground, and the player stays as it is",
		// the review's Minor 2: a palette's key is no excuse (the default palette leaves it as it is): each is a ground or an ink,
		// tinted by the palette, never the accent's
		["CinematicArtGroundBrush"] = "the ground behind art before it loads: a palette's ground",
		["DriveInTileBrush"] = "the boards' dark tiles: a palette's ground",
		["DriveInHeaderTextBrush"] = "the light side's ink (deep maroon text on the pale ground): a palette's text, not the accent",
		["DriveInPageTextBrush"] = "the light side's ink: a palette's text",
		["DriveInPageTextSecondaryBrush"] = "the light side's muted ink: a palette's text",
		["EditorialPanelBrush"] = "the opaque panel: a palette's ground",
		["EditorialPanelArtFadeBrush"] = "the panel's ground fading over art: a palette's ground",
		["EditorialFocusOuterBrush"] = "the light side's keyboard ring, the app's two tones (deep ink around white, as Glass.xaml's focus visuals): a palette's ink",
	};

	// every keyed brush of a theme's Dark, Default and Light dictionaries (its Themes\<theme> files): key, side, its colors
	private static IEnumerable<(string File, string Key, bool Light, string[] Colors)> ThemeBrushes(string theme)
	{
		var root = Path.GetDirectoryName(AppFile("Themes", theme, theme == "DriveIn" ? "DriveIn.xaml" : theme + ".xaml"))!;
		foreach (var file in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
		{
			foreach (var dictionary in ThemeDictionaries(XDocument.Load(file)).Where(d => Key(d) is "Dark" or "Default" or "Light"))
			{
				foreach (var e in dictionary.Elements().Where(e => Key(e) is not null && e.Name.LocalName is "SolidColorBrush" or "LinearGradientBrush" or "RadialGradientBrush"))
				{
					var colors = e.Name.LocalName == "SolidColorBrush"
						? [Hex6((string?)e.Attribute("Color"))]
						: e.Descendants().Where(s => s.Name.LocalName == "GradientStop").Select(s => Hex6((string?)s.Attribute("Color"))).ToArray();
					yield return (Path.GetFileName(file), Key(e)!, Key(dictionary) == "Light", colors.OfType<string>().ToArray());
				}
			}
		}
	}

	private static Rgb Parse(string hex6) => new(Convert.ToByte(hex6[..2], 16), Convert.ToByte(hex6[2..4], 16), Convert.ToByte(hex6[4..], 16));

	internal static bool InThemeHue(string theme, Rgb color)
	{
		var (_, c, h) = AccentPalette.Lch(color);
		var (center, half) = ThemeAccentHues[theme];
		return c >= HueChroma && AccentHue.Distance(h, center) <= half;
	}

	[Theory]
	[InlineData("Editorial")]
	[InlineData("DriveIn")]
	[InlineData("Cinematic")]
	[InlineData("Classic")]
	public void Every_theme_brush_in_the_themes_own_accent_hue_follows_a_chosen_accent_or_is_listed_with_why(string theme)
	{
		// the owner (1.14.x, Editorial, Nixie): "the pink top bar is still there": the sunset rule, the kickers, numbers and the
		// highlight stayed rose under an orange accent. Every brush in the theme's accent hue is mapped by AccentTheme (a role on
		// that side), or is listed with a reason. (The review's Minor 2: a palette's key is not enough: the default palette leaves
		// it in the theme's own colors, so Editorial Light's wine chips and rows stayed)
		var accent = AccentTheme.LayoutKeys.ToDictionary(k => k.Key, k => (k.Dark, k.Light));
		var missed = new List<string>();
		var found = 0;
		foreach (var (file, key, light, colors) in ThemeBrushes(theme))
		{
			if (!colors.Any(c => InThemeHue(theme, Parse(c))))
			{
				continue;
			}

			found++;
			var followed = accent.TryGetValue(key, out var roles) && (light ? roles.Light : roles.Dark) != AccentTheme.Role.Keep;
			if (!followed && !HueLeft.ContainsKey(key))
			{
				missed.Add($"{file}: {key} ({(light ? "Light" : "Dark")}) {string.Join(" ", colors.Select(c => "#" + c))}");
			}
		}

		Assert.True(found >= (theme == "Classic" ? 0 : 5), $"{found} brushes in {theme}'s accent hue: the scan reads nothing");
		// and every listed one is still there, in the hue, and followed by nothing (a stale entry hides nothing)
		var themeKeys = ThemeBrushes(theme).Select(b => b.Key).ToHashSet();
		foreach (var key in HueLeft.Keys.Where(themeKeys.Contains))
		{
			Assert.DoesNotContain(AccentTheme.LayoutKeys, k => k.Key == key);
		}
		Assert.True(missed.Count == 0, $"{theme}: brushes in the theme's own accent hue that keep it under another accent: " + string.Join("; ", missed));
	}

	[Theory]
	[InlineData("Editorial")]
	[InlineData("DriveIn")]
	[InlineData("Cinematic")]
	public void A_brush_mapped_into_the_accents_hue_takes_its_hue_and_keeps_its_luminance_so_text_keeps_its_contrast(string theme)
	{
		var hueKeys = AccentTheme.LayoutKeys.Where(k => k.Dark == AccentTheme.Role.Hue || k.Light == AccentTheme.Role.Hue).ToDictionary(k => k.Key, k => (k.Dark, k.Light));
		var checkedColors = 0;
		foreach (var swatch in new[] { AccentChoices.Nixie, AccentChoices.Find("Green"), AccentChoices.Find("Blue") })
		{
			var (_, _, want) = AccentPalette.Lch(swatch.Color!.Value);
			foreach (var (_, key, light, colors) in ThemeBrushes(theme))
			{
				if (!hueKeys.TryGetValue(key, out var roles) || (light ? roles.Light : roles.Dark) != AccentTheme.Role.Hue)
				{
					continue;
				}

				foreach (var own in colors.Select(Parse))
				{
					var mapped = AccentHue.Map(own, swatch.Color!.Value);
					// the same luminance (so the same contrast on anything: within 2 %)
					Assert.True(AccentPalette.Contrast(own, mapped) <= 1.02, $"{key} {own.Hex} -> {mapped.Hex} under {swatch.Id}: luminance moved");
					var (l, c, h) = AccentPalette.Lch(mapped);
					if (c >= HueChroma)
					{
						// 8 bits a channel: a near-black's hue rounds by several degrees
						Assert.True(AccentHue.Distance(h, want) <= (l < 0.3 ? 12 : 4), $"{key} {own.Hex} -> {mapped.Hex} under {swatch.Id}: hue {h:0}, the accent's {want:0}");
						if (swatch != AccentChoices.Find("Red") && AccentHue.Distance(want, ThemeAccentHues[theme].Center) > ThemeAccentHues[theme].Half + 4)
						{
							Assert.False(InThemeHue(theme, mapped), $"{key} {own.Hex} -> {mapped.Hex} under {swatch.Id}: still in {theme}'s own hue");
						}
					}

					checkedColors++;
				}
			}
		}

		Assert.True(checkedColors >= 15, $"{checkedColors} colors");
	}

	// the union of the themes' accent hues, for colors outside any theme's dictionaries (a literal in XAML, a color in code)
	private static bool InAnyThemeHue(Rgb color) => ThemeAccentHues.Keys.Any(t => InThemeHue(t, color));

	// files whose literal colors in a theme's accent hue stay under another accent, and why
	private static readonly Dictionary<string, string> LiteralsLeft = new()
	{
		["ThemePreview.xaml"] = "the theme picker's pictures of the themes, each in its own colors",
		["CinematicSignInScene.xaml"] = "Cinematic's sign-in scene (sky, haze, seats): a picture, drawn behind a glass card",
		["AmbientBackdropView.xaml"] = "the title tint's placeholder: code sets the title's own color before it shows",
		["CollectionsPage.xaml"] = "the Made by Nixie badge: the nixie tube's own glow (#FFC4A6, Nixie's brand), not a theme's accent",
		["LibrariesLandingPage.xaml"] = "the Made by Nixie badge, as on Collections",
	};

	[Fact]
	public void No_literal_color_in_a_themes_accent_hue_is_drawn_outside_a_brush_the_accent_recolors()
	{
		// the review of 1.14.2's first pass: Drive-in's projector spill (#F7AA9C, three copies) was a literal in each template, so no
		// key list could reach it; it is DriveInScreenSpillBrush now. Every other literal in a theme's hue is a picture, listed
		var root = Path.GetDirectoryName(AppFile("App.xaml"))!;
		var found = new List<string>();
		foreach (var file in AppXamlFiles().Where(f => !LiteralsLeft.ContainsKey(Path.GetFileName(f))))
		{
			foreach (var e in XDocument.Load(file).Descendants())
			{
				if (e.Ancestors().Any(a => a.Name.LocalName == "ResourceDictionary.ThemeDictionaries"))
				{
					continue; // a theme's own brushes: the key check above
				}

				foreach (var a in e.Attributes().Where(a => a.Name.LocalName is "Color" or "Fill" or "Foreground" or "Background" or "Stroke" or "BorderBrush"))
				{
					if (Hex6(a.Value) is { } hex && InAnyThemeHue(Parse(hex)))
					{
						found.Add($"{Path.GetRelativePath(root, file)}: {e.Name.LocalName}.{a.Name.LocalName}={a.Value}");
					}
				}
			}
		}

		Assert.True(found.Count == 0, "literal colors in a theme's accent hue no accent reaches: " + string.Join("; ", found));
	}

	// code files with colors in a theme's accent hue: drawn through AccentTheme.InAccentHue (Follows), or left, and why
	private static readonly Dictionary<string, string> CodeColors = new()
	{
		["BulbFrame.cs"] = "Follows",
		["ComingUpSign.xaml.cs"] = "Follows",
		["DuskScene.cs"] = "the dusk scene's sky, sun, rings and stars (the sky is a palette's); its hills follow through AmbientBackdropView",
		// 1.14.3 (the owner: "Drive-in's background should change too", no pink left in it): the whole scene follows, sun and stars too
		["DriveInScene.cs"] = "Follows",
		["NixieReadout.cs"] = "the nixie tube's own orange digits (#FF7A50): the tube, not the theme's accent",
		["AccentTheme.cs"] = "the theme's own accent, read back for \"Theme's own\"",
		["NeonUnderline.cs"] = "the theme's own neon, for \"Theme's own\"; a swatch draws its palette (AccentXamlTests' seek tube checks)",
		["CinematicHero.xaml.cs"] = "high contrast's fallback for the system highlight; otherwise AccentTheme.ArtFillBrush",
		["GlassTheme.cs"] = "the light caption buttons' glyphs, the glass text color (a palette's text, not the accent)",
		["CinematicPlayerPanel.xaml.cs"] = "a dark art placeholder: the ground",
		["DriveInLibraryPage.xaml.cs"] = "a dark letter plate: the ground",
		["AccentChoices.cs"] = "the swatches themselves (Nixie, Red, Pink): what a user picks",
		["NixiePalette.cs"] = "the glass palette's model of the theme's own accent and text (contrast math); AccentTheme recolors the brushes",
		["ThemePalettes.cs"] = "the themes' own grounds the palettes are built from (a palette's, not the accent)",
		["TubeTint.cs"] = "the logo tube's own glow and the theme's own accents it is tinted from; AccentTheme.TubeGlow follows the choice",
	};

	[Fact]
	public void Every_color_in_code_in_a_themes_accent_hue_follows_the_accent_or_is_listed_with_why()
	{
		var files = new[] { Path.GetDirectoryName(AppFile("App.xaml"))!, Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AppFile("App.xaml"))!)!, "FluentFin.Core") }
			.SelectMany(r => Directory.EnumerateFiles(r, "*.cs", SearchOption.AllDirectories))
			.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
				&& !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
		var color = new Regex(@"(?:FromArgb\(\s*(?:0x)?\w+\s*,|new Rgb\(|Rgb\(|Rgb\s+\w+\s*=\s*new\()\s*(0x[0-9A-Fa-f]{2}|\d{1,3})\s*,\s*(0x[0-9A-Fa-f]{2}|\d{1,3})\s*,\s*(0x[0-9A-Fa-f]{2}|\d{1,3})\s*\)");
		static byte B(string v) => v.StartsWith("0x", StringComparison.Ordinal) ? Convert.ToByte(v[2..], 16) : (byte)Math.Min(255, int.Parse(v, CultureInfo.InvariantCulture));
		var missed = new List<string>();
		var seen = new HashSet<string>();
		foreach (var file in files)
		{
			var name = Path.GetFileName(file);
			var source = File.ReadAllText(file);
			// FromArgb(a, r, g, b), new Rgb(r, g, b), and a "#RRGGBB" or "#AARRGGBB" string (DriveInScene's C("#500723"))
			var hits = color.Matches(source).Select(m => new Rgb(B(m.Groups[1].Value), B(m.Groups[2].Value), B(m.Groups[3].Value)))
				.Concat(Regex.Matches(source, "\"#((?:[0-9A-Fa-f]{2})?[0-9A-Fa-f]{6})\"").Select(m => Parse(m.Groups[1].Value[^6..].ToUpperInvariant())))
				.Where(InAnyThemeHue).ToArray();
			if (hits.Length == 0)
			{
				continue;
			}

			seen.Add(name);
			if (!CodeColors.TryGetValue(name, out var why))
			{
				missed.Add($"{name}: {string.Join(" ", hits.Select(h => h.Hex))}");
			}
			else if (why == "Follows")
			{
				Assert.Contains("AccentTheme.InAccentHue(", source);
				Assert.Contains("AccentTheme.Changed +=", source);
				// the review's Minor 3: drawn again when it loads too (a choice made while its page was away, in Settings)
				if (name == "DriveInScene.cs")
				{
					// 1.14.3: its Loaded subscribes once (with the palette and the glass) and draws again
					Assert.Matches(new Regex(@"Loaded \+= \(_, _\) =>\s*\{\s*Subscribe\(\);\s*Rebuild\(\);"), source);
				}
				else if (name != "AmbientBackdropView.xaml.cs")
				{
					Assert.Matches(new Regex(@"Loaded \+= \(_, _\) =>\s*\{\s*Services\.AccentTheme\.Changed -= OnAccentChanged;\s*Services\.AccentTheme\.Changed \+= OnAccentChanged;\s*(Rebuild|UpdateGlow)\(\);"), source);
				}
			}
		}

		Assert.True(missed.Count == 0, "colors in code in a theme's accent hue no accent reaches: " + string.Join("; ", missed));
		// and the list names no file that has none any more
		Assert.True(CodeColors.Keys.All(seen.Contains), "listed with no color in a theme's hue: " + string.Join(", ", CodeColors.Keys.Where(k => !seen.Contains(k))));
	}

	// --- 1.14.2, the review's Major: a palette's tint and the accent's hue, both ---------------------------------------------------

	/// <summary>The brushes a palette tints and the accent follows (Role.PaletteHue), on both sides.</summary>
	private static readonly string[] PaletteHueKeys =
	[
		"DriveInBoardRimBrush", "DriveInBoardHairlineBrush", "DriveInBoardRuleBrush", "DriveInPresetLitTileBrush",
		"EditorialChipFillBrush", "EditorialChipStrokeBrush", "EditorialRowHoverBrush", "EditorialRowPressedBrush", "EditorialPanelStrokeBrush",
		"DriveInGroundBrush", "DriveInSkyBarBrush", "DriveInScreenFrameBrush",
	];

	[Fact]
	public void Drive_ins_rims_and_lines_and_Editorials_light_chips_and_rows_take_the_palettes_tint_and_the_accents_hue()
	{
		// the review: moved off the palette's list, Drive-in's rim, hairline and rule went back to pink under any other palette with
		// "Theme's own" (1.14.1 tinted them). Both now: the palette's tone first, then the accent's hue at that luminance
		foreach (var key in PaletteHueKeys)
		{
			var (_, dark, light) = Assert.Single(AccentTheme.LayoutKeys, k => k.Key == key);
			Assert.Equal((AccentTheme.Role.PaletteHue, AccentTheme.Role.PaletteHue), (dark, light));
		}

		var nixie = AccentChoices.Nixie.Color!.Value;
		var (_, _, nixieHue) = AccentPalette.Lch(nixie);
		var checkedColors = 0;
		foreach (var theme in new[] { "DriveIn", "Editorial" })
		{
			var set = ThemePalettes.For(theme);
			foreach (var (_, key, side, colors) in ThemeBrushes(theme).Where(b => PaletteHueKeys.Contains(b.Key)))
			{
				foreach (var own in colors.Select(Parse))
				{
					var (_, chroma, _) = AccentPalette.Lch(own);
					foreach (var palette in set.All)
					{
						var tinted = palette.Map(own, side);
						// Theme's own accent: exactly the palette's tint (the default palette: the theme's own color)
						Assert.Equal(palette.IsThemeOwn ? own : tinted, AccentTheme.HueColor(AccentTheme.Role.PaletteHue, own, side, null, palette));
						// a swatch: the swatch's hue, at the palette's luminance
						var mapped = AccentTheme.HueColor(AccentTheme.Role.PaletteHue, own, side, nixie, palette)!.Value;
						Assert.True(AccentPalette.Contrast(tinted, mapped) <= 1.02, $"{key} {own.Hex} in {palette.Id}: {tinted.Hex} -> {mapped.Hex}");
						var (l, c, h) = AccentPalette.Lch(mapped);
						if (c >= HueChroma)
						{
							Assert.True(AccentHue.Distance(h, nixieHue) <= (l < 0.3 ? 12 : 4), $"{key} {own.Hex} in {palette.Id}: {mapped.Hex} hue {h:0}");
						}

						checkedColors++;
					}

					// a non-default palette tints the color itself (the 1.14.1 look the review's Major lost)
					if (chroma >= HueChroma)
					{
						Assert.Contains(set.All.Where(p => !p.IsThemeOwn), p => AccentTheme.HueColor(AccentTheme.Role.PaletteHue, own, side, null, p) != own);
					}
				}
			}
		}

		Assert.True(checkedColors >= 40, $"{checkedColors} colors");
		// a Hue color under the theme's own accent is its own color (null), whatever the palette
		Assert.Null(AccentTheme.HueColor(AccentTheme.Role.Hue, new Rgb(0xF7, 0xAA, 0x9C), false, null, ThemePalettes.Editorial.All[1]));
		// and a palette change paints them again: PaletteTheme.Show calls AccentTheme.PaletteRepaint after its own brushes
		var show = Regex.Match(Code("Services", "PaletteTheme.cs"), @"private static void Show\(ThemePalette palette, string why\).*?\n\t\}", RegexOptions.Singleline).Value;
		Assert.Matches(new Regex(@"count \+= RecolorLayout\(\);.*AccentTheme\.PaletteRepaint\(\);.*NixieTheme\.Repaint\(\);", RegexOptions.Singleline), show);
	}

	// --- 1.14.3: Drive-in's background --------------------------------------------------------------------------------------------

	[Fact]
	public void Drive_ins_whole_scene_follows_the_accent_its_sun_and_stars_too_at_their_own_lightness()
	{
		// the owner (1.14.2): "Drive-in's background should change too", and no pink left in it: the dusk sky, the sun (its halo,
		// rings and disc), the stars and sparkles, the hills, the lot (its ground, the screen's legs, the sign's poles, the cars) and
		// the horizon's glow, in the accent's hue at the lightness the palette gives them (the sun stays the brightest in the sky)
		var scene = Code("Themes", "DriveIn", "Controls", "DriveInScene.cs");
		foreach (var follows in new[]
		{
			"internal static Color H(Color color) => AccentTheme.InAccentHue(color);",
			"public static Color Ground(bool light) => H(PaletteTheme.Map(",
			"sky.GradientStops.Add(new GradientStop { Offset = offset, Color = H(color) });",
			"new SolidColorBrush(H(light ? C(\"#F1919C\") : C(\"#EA5771\")))", "new SolidColorBrush(H(light ? C(\"#D9506E\") : C(\"#BC1E47\")))",
			"new SolidColorBrush(H(light ? C(\"#A8324F\") : C(\"#500723\")))",
			"Color = H(PaletteTheme.Map(light ? C(\"#7A2A3E\") : C(\"#1A0710\"), light))",
			"new SolidColorBrush(H(A(C(\"#F7AA9C\"), light ? 0.25 : 0.08)))",
			"var steel = H(", "var body = H(", "var glass = H(", "new SolidColorBrush(H(C(\"#FF8A8F\")))",
			"AccentTheme.Changed += OnModeChanged;", "AccentTheme.Changed -= OnModeChanged;",
			// the sun, its halo and rings, the stars and the sparkles (the coordinator's change: pink, so they follow too)
			"Color = H(A(C(\"#F7AA9C\"), light ? 0.35 : 0.45))", "var ring = H(light ? C(\"#BC1E47\") : C(\"#F5A8A5\"));",
			"Color = H(C(\"#F5A8A5\")) });", "Color = H(light ? C(\"#EC6A79\") : C(\"#F96985\")) });",
			"Sparkle(fx, fy, size, H(light ? C(\"#E6385F\") : C(\"#F5A8A5\")));", "Fill = new SolidColorBrush(H(A(C(\"#FFE9E4\"), 0.55)))",
		})
		{
			Assert.Contains(follows, scene);
		}

		// and nothing else in Drive-in's hue is drawn as it is: each such color literal sits inside an H(...) (the review: each
		// literal, not the line, so a half-wrapped "light ? H(C(a)) : C(b)" fails); the sky's bands (their table's rows) map where
		// they are drawn, "Color = H(color)"
		var lot = Code("Themes", "DriveIn", "Controls", "SignInLot.cs");
		var loose = UnwrappedColors(scene).Concat(UnwrappedColors(lot))
			.Where(c => !Regex.IsMatch(c.Line, @"^\((0|0\.\d+), C\(""#"))
			.Where(c => InThemeHue("DriveIn", Parse(c.Hex[^6..])))
			.Select(c => $"#{c.Hex} in {c.Line}").ToList();
		Assert.True(loose.Count == 0, "drawn as it is whatever the accent: " + string.Join(" | ", loose));
		Assert.Empty(UnwrappedColors("var a = H(light ? C(\"#EA5771\") : C(\"#BC1E47\"));"));
		Assert.Single(UnwrappedColors("var a = light ? H(C(\"#EA5771\")) : C(\"#BC1E47\");"));

		// the sign-in lot's screen face (a near-black, under the hue's chroma: named here) follows as its frame does, and draws again
		// on a palette or accent change
		Assert.Contains("new SolidColorBrush(DriveInScene.H(Services.PaletteTheme.Map(DriveInScene.C(", lot);
		Assert.Contains("Services.AccentTheme.Changed += OnColorsChanged;", lot);
		Assert.Contains("Services.AccentTheme.Changed -= OnColorsChanged;", lot);

		// the sun's lightness is kept, so its disc stays the brightest thing in the dusk sky under every accent
		foreach (var swatch in AccentChoices.All.Where(c => c.Color is not null))
		{
			var sun = AccentHue.Map(new Rgb(0xFF, 0xF4, 0xEE), swatch.Color!.Value);
			foreach (var (_, band) in DriveInScene.DuskBands)
			{
				Assert.True(sun.Luminance > AccentHue.Map(new Rgb(band.R, band.G, band.B), swatch.Color!.Value).Luminance, $"{swatch.Id}: the sun under the sky");
			}
		}

		// the page's ground (and the shared pages' alias of it), the sky behind the top bar and the outdoor screen's frame (the
		// review: it stayed maroon while its legs followed): the palette's tint, then the accent's
		foreach (var key in new[] { "DriveInGroundBrush", "DriveInSkyBarBrush", "DriveInScreenFrameBrush" })
		{
			Assert.Contains(AccentTheme.LayoutKeys, k => k.Key == key && k.Dark == AccentTheme.Role.PaletteHue && k.Light == AccentTheme.Role.PaletteHue);
		}

		// a title page's scrims fade into that ground: drawn again on an accent change too
		var stage = Code("Themes", "DriveIn", "Controls", "ItemStage.cs");
		Assert.Contains("AccentTheme.Changed += OnPaletteChanged;", stage);
		Assert.Contains("AccentTheme.Changed -= OnPaletteChanged;", stage);

		// every band of the dusk and noon skies takes each accent's hue and keeps its luminance (so text on it keeps its contrast)
		foreach (var swatch in AccentChoices.All.Where(c => c.Color is not null))
		{
			var want = AccentPalette.Lch(swatch.Color!.Value).H;
			foreach (var (_, color) in DriveInScene.DuskBands.Concat(DriveInScene.NoonBands))
			{
				var own = new Rgb(color.R, color.G, color.B);
				var mapped = AccentHue.Map(own, swatch.Color!.Value);
				Assert.True(AccentPalette.Contrast(own, mapped) <= 1.02, $"{own.Hex} -> {mapped.Hex} under {swatch.Id}: luminance moved");
				var (l, c, h) = AccentPalette.Lch(mapped);
				if (c >= HueChroma)
				{
					Assert.True(AccentHue.Distance(h, want) <= (l < 0.3 ? 12 : 4), $"{own.Hex} -> {mapped.Hex} under {swatch.Id}: hue {h:0}, the accent's {want:0}");
				}
			}
		}
	}

	/// <summary>
	/// Each C("#RRGGBB") or C("#AARRGGBB") literal in <paramref name="source"/> not inside an H(...) call: { its hex, its line }. An
	/// H( opens a mapped span to its matching parenthesis; any other parenthesis is only counted.
	/// </summary>
	internal static List<(string Hex, string Line)> UnwrappedColors(string source)
	{
		var found = new List<(string, string)>();
		foreach (var raw in source.Split('\n'))
		{
			var line = raw.Trim();
			var open = new Stack<bool>();
			for (var i = 0; i < line.Length; i++)
			{
				if (line[i] == '(')
				{
					var isH = i > 0 && line[i - 1] == 'H' && (i < 2 || !(char.IsLetterOrDigit(line[i - 2]) || line[i - 2] == '_'));
					open.Push(isH);
				}
				else if (line[i] == ')' && open.Count > 0)
				{
					open.Pop();
				}
				else if (line[i] == '#' && i >= 3 && line[(i - 3)..i] == "C(\"")
				{
					var hex = new string(line[(i + 1)..].TakeWhile(Uri.IsHexDigit).ToArray());
					if ((hex.Length is 6 or 8) && !open.Contains(true))
					{
						found.Add((hex, line));
					}
				}
			}
		}

		return found;
	}

	[Fact]
	public void Classics_dusk_hills_follow_the_accent_live()
	{
		var view = Code("Controls", "AmbientBackdropView.xaml.cs");
		Assert.Contains("AccentTheme.InAccentHue(G(DuskScene.Hill(hill, light)))", view);
		Assert.Contains("AccentTheme.Changed += OnPaletteChanged;", view);
		Assert.Contains("AccentTheme.Changed -= OnPaletteChanged;", view);
	}

	[Fact]
	public void A_neutral_keeps_its_color_and_the_themes_own_needs_no_mapping()
	{
		Assert.Equal(new Rgb(0xFF, 0xFF, 0xFF), AccentHue.Map(new Rgb(0xFF, 0xFF, 0xFF), AccentChoices.Nixie.Color!.Value));
		Assert.Equal(new Rgb(0x80, 0x80, 0x80), AccentHue.Map(new Rgb(0x80, 0x80, 0x80), AccentChoices.Nixie.Color!.Value));
		// the code maps only for a swatch (null, the theme's own, puts every brush back to the color it had first)
		var source = Code("Services", "AccentTheme.cs");
		Assert.Contains("HueColor(role, new Rgb(own.R, own.G, own.B), light, _dark?.Swatch, PaletteTheme.Current)", source);
		Assert.Contains("return swatch is { } s ? AccentHue.Map(tinted, s) : role == Role.PaletteHue ? tinted : null;", source);
		Assert.Contains("next is { } c ? Color.FromArgb(own.A, c.R, c.G, c.B) : own", source);
	}

	[Fact]
	public void No_brush_takes_its_color_from_the_accent_color_itself_where_the_setting_cannot_reach_it()
	{
		// a SolidColorBrush with Color="{ThemeResource NixieAccentColor}" is a brush of its own, never recolored: use NixieAccentBrush
		var found = AppXamlFiles()
			.SelectMany(f => XDocument.Load(f).Descendants().Select(e => (File: Path.GetFileName(f), E: e)))
			.Where(x => x.E.Name.LocalName is "SolidColorBrush" or "GradientStop"
				&& ((string?)x.E.Attribute("Color"))?.Contains("AccentColor", StringComparison.Ordinal) == true)
			.Select(x => $"{x.File}: {x.E.Name.LocalName} {Key(x.E)}")
			.ToArray();
		Assert.Empty(found);
	}

	[Fact]
	public void Every_glow_in_the_accent_or_the_neon_says_which_so_its_color_follows()
	{
		var checkedGlows = 0;
		foreach (var file in AppXamlFiles())
		{
			foreach (var shadow in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "Effects.Shadow"))
			{
				var color = shadow.Elements().Select(e => (string?)e.Attribute("Color")).FirstOrDefault() ?? "";
				var want = color.Contains("NixieAccentColor") ? "Accent" : color.Contains("GlassNeonGlowColor") ? "Neon" : null;
				if (want is null)
				{
					continue;
				}

				var role = shadow.Parent!.Attributes().FirstOrDefault(a => a.Name.LocalName == "AccentGlow.Role")?.Value;
				Assert.True(role == want, $"{Path.GetFileName(file)}: a {want} glow on a {shadow.Parent.Name.LocalName} has AccentGlow.Role '{role}'");
				checkedGlows++;
			}
		}

		Assert.True(checkedGlows >= 25, $"{checkedGlows} glows");
	}

	[Fact]
	public void Glass_xaml_draws_the_themes_own_swatch_in_the_accents_own_color_and_the_system_one_in_high_contrast()
	{
		var glass = Xaml("Styles", "Glass.xaml");
		foreach (var side in new[] { "Dark", "Light" })
		{
			var d = ThemeDictionary(glass, side);
			string? Color(string key) => (string?)d.Elements().Single(e => Key(e) == key).Attribute("Color");
			Assert.Equal(Color("NixieAccentBrush"), Color("NixieThemeOwnAccentBrush"));
		}

		var hc = ThemeDictionary(glass, "HighContrast");
		Assert.Contains("SystemColorHighlightColor", (string?)hc.Elements().Single(e => Key(e) == "NixieThemeOwnAccentBrush").Attribute("Color"));
	}

	[Fact]
	public void The_players_seek_fill_and_Play_take_the_accent_brushes_themselves()
	{
		var controls = Xaml("Controls", "MpvPlayerControls.xaml");
		foreach (var key in new[] { "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed" })
		{
			var e = controls.Descendants().Single(e => Key(e) == key);
			Assert.Equal("StaticResource", e.Name.LocalName);
			Assert.Equal("NixieAccentBrush", (string?)e.Attribute("ResourceKey"));
		}

		var play = controls.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "PlayPauseButton");
		var resources = play.Descendants().Where(e => e.Name.LocalName == "StaticResource").ToDictionary(e => Key(e)!, e => (string?)e.Attribute("ResourceKey"));
		Assert.Equal("NixieAccentBrush", resources["ButtonBackground"]);
		foreach (var key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
		{
			Assert.Equal("NixieAccentForegroundBrush", resources[key]);
		}
	}

	// --- the code -----------------------------------------------------------------------------------------------------------

	[Fact]
	public void AccentTheme_never_writes_an_entry_of_a_dictionary()
	{
		Assert.DoesNotMatch(new Regex(@"\w\s*\[[^\]\n]+\]\s*=(?!=)"), Code("Services", "AccentTheme.cs"));
	}

	[Fact]
	public void AccentTheme_changes_the_apps_copies_of_WinUIs_brushes_never_WinUIs_own()
	{
		// XamlControlsResources (merged first) has every key Styles/Accent.xaml has: found first, its brushes would change and
		// the app's, which the controls draw with, would not
		Assert.Matches(new Regex(@"merged is Microsoft\.UI\.Xaml\.Controls\.XamlControlsResources\)\s*\{\s*continue;"), Code("Services", "AccentTheme.cs"));
	}

	[Fact]
	public void NixieTheme_leaves_the_accent_brushes_to_AccentTheme_so_a_glass_change_keeps_the_chosen_color()
	{
		Assert.DoesNotMatch(new Regex(@"Solid\(""NixieAccent"), Code("Services", "NixieTheme.cs"));
	}

	[Fact]
	public void The_app_applies_the_saved_accent_at_start_after_the_themes_brushes()
	{
		var app = Code("App.xaml.cs");
		var nixie = app.IndexOf("NixieTheme.Attach()", StringComparison.Ordinal);
		var accent = app.IndexOf("AccentTheme.Attach(", StringComparison.Ordinal);
		Assert.True(nixie > 0 && accent > nixie, "AccentTheme.Attach after NixieTheme.Attach");
	}

	[Fact]
	public void Settings_has_the_accent_picker_under_the_theme_with_its_heading()
	{
		var page = Xaml("Views", "SettingsPage.xaml");
		var theme = page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "ThemeSection");
		var accent = page.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "AccentSection");
		Assert.Same(theme.Parent, accent.Parent);
		Assert.Contains(accent, theme.ElementsAfterSelf());
		Assert.Contains(accent.Descendants(), e => (string?)e.Attribute("Text") == "Accent color");
		Assert.Contains(accent.Descendants(), e => e.Name.LocalName == "AccentPicker");
		var list = Xaml("Controls", "AccentPicker.xaml").Descendants().Single(e => e.Name.LocalName == "GridView");
		Assert.Equal("Accent color", (string?)list.Attribute("AutomationProperties.Name"));
		// as the theme picker: the arrows move, Space or Enter picks (a focus alone never changes the color)
		Assert.Equal("False", (string?)list.Attribute("SingleSelectionFollowsFocus"));
	}

	// --- the drawn accents ----------------------------------------------------------------------------------------------------

	[Fact]
	public void Drive_ins_seek_tube_is_lit_in_the_chosen_accent_on_dark()
	{
		var teal = AccentPalette.Build(AccentChoices.Find("Teal").Color!.Value, light: false);
		var layers = NeonUnderline.Layers(false, false, default, teal);
		var glow = Windows.UI.Color.FromArgb(255, teal.Fill.R, teal.Fill.G, teal.Fill.B);
		Assert.All(layers.Take(layers.Count - 1), l => Assert.Equal(glow, l.Color));
		var core = layers[^1].Color;
		var (l, _, h) = AccentPalette.Lch(new Rgb(core.R, core.G, core.B));
		var (_, _, tealHue) = AccentPalette.Lch(teal.Fill);
		Assert.True(l > 0.9, $"the core is near white (L {l:0.00})");
		Assert.True(Math.Abs(h - tealHue) < 20, $"the core is tinted teal (hue {h:0} vs {tealHue:0})");
	}

	[Fact]
	public void Drive_ins_seek_tube_is_the_chosen_accents_fill_on_light_and_the_system_color_in_high_contrast()
	{
		var amber = AccentPalette.Build(AccentChoices.Find("Amber").Color!.Value, light: true);
		var light = NeonUnderline.Layers(true, false, default, amber);
		Assert.Equal(Windows.UI.Color.FromArgb(255, amber.Fill.R, amber.Fill.G, amber.Fill.B), Assert.Single(light).Color);

		var highlight = Windows.UI.Color.FromArgb(255, 0x1A, 0xEB, 0xFF);
		Assert.Equal(highlight, Assert.Single(NeonUnderline.Layers(false, true, highlight, amber)).Color);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Every_role_of_a_swatch_reads_on_its_side(bool light)
	{
		foreach (var choice in AccentChoices.Swatches)
		{
			var p = AccentPalette.Build(choice.Color!.Value, light);
			Assert.True(AccentPalette.Contrast(p.OnFill, p.Fill) >= 4.5, $"{choice.Name}: on its fill");
			Assert.True(AccentPalette.Contrast(p.OnOnImage, p.OnImage) >= 4.5, $"{choice.Name}: on the accent on artwork");
			Assert.True(AccentPalette.Contrast(p.Text, p.Background) >= 4.5, $"{choice.Name}: accent text");
		}
	}

	// --- the picker ----------------------------------------------------------------------------------------------------------

	[Fact]
	public void The_picker_lists_the_nine_in_order_and_marks_the_choice_shown()
	{
		var current = AccentChoices.Find("Violet");
		var vm = new AccentPickerViewModel(_ => { }, () => current, () => "Editorial");
		// 1.13 brand: Nixie, the default, first; it replaced Orange
		Assert.Equal(["Nixie (default)", "Theme's own", "Red", "Amber", "Green", "Teal", "Blue", "Violet", "Pink"], vm.Options.Select(o => o.Name));
		Assert.Equal(vm.Options.Select(o => o.Name), vm.Options.Select(o => o.ToString()));
		Assert.Equal("Violet", vm.Selected?.Name);
		Assert.Contains("Editorial's", vm.Description);
	}

	[Fact]
	public void A_pick_chooses_once_and_a_sync_after_a_theme_switch_shows_that_themes_choice_without_choosing()
	{
		var current = AccentChoices.ThemeOwn;
		var theme = "Classic";
		var picks = new List<string>();
		var vm = new AccentPickerViewModel(c => { picks.Add(c.Id); current = c; }, () => current, () => theme);
		Assert.Equal("Theme's own", vm.Selected?.Name);

		vm.Selected = vm.Options.Single(o => o.Name == "Teal");
		Assert.Equal(["Teal"], picks);

		// another theme with its own choice: shown, not chosen again
		current = AccentChoices.Find("Amber");
		theme = "Drive-in";
		vm.Sync();
		Assert.Equal("Amber", vm.Selected?.Name);
		Assert.Contains("Drive-in's", vm.Description);
		Assert.Equal(["Teal"], picks);

		// picking what is shown already chooses nothing; Theme's own is a choice like the others
		vm.Selected = vm.Options.Single(o => o.Name == "Amber");
		vm.Selected = vm.Options.Single(o => o.Name == "Theme's own");
		Assert.Equal(["Teal", AccentChoices.ThemeOwnId], picks);
	}

	[Fact]
	public void Only_the_themes_own_option_is_drawn_from_the_theme_and_the_swatches_from_their_color()
	{
		var vm = new AccentPickerViewModel(_ => { }, () => AccentChoices.ThemeOwn, () => "Classic");
		var own = vm.Options.Single(o => o.Name == "Theme's own");
		Assert.Same(own, vm.Options[1]); // 1.13 brand: second, after Nixie (the default)
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, own.ThemeOwnVisibility);
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, own.SwatchVisibility);
		Assert.All(vm.Options.Where(o => o != own), o =>
		{
			Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, o.ThemeOwnVisibility);
			Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, o.SwatchVisibility);
		});
	}
}
