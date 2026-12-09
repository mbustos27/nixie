using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentFin.Controls;
using FluentFin.Core.Theming;
using FluentFin.Services;
using FluentFin.ViewModels;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.13: Settings &gt; Appearance &gt; Accent color, the app's side. Every brush that draws the accent is recoloured in place
/// (AccentTheme): Glass.xaml's and the layout themes' by key, WinUI's through Styles/Accent.xaml (generated from WinUI's
/// generic.xaml), the glows through AccentGlow, Drive-in's seek tube through NeonUnderline. These pin each part, so an accent
/// added later in a colour of its own (a brush the setting never reaches) fails here.
/// </summary>
public sealed class AccentXamlTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

	// the theme's own accent ramp, as App.xaml and the themes write it: a brush in one of these colours is the accent
	private static readonly HashSet<string> OwnAccentHexes = ["F96985", "BC1E47", "E6385F", "F05A7A", "D0294F", "9E173B", "7A102D", "FF9EB1"];

	// brushes in the theme's own accent colours the setting leaves as they are, and why
	private static readonly Dictionary<string, string> LeftAsTheyAre = new()
	{
		["NixieThemeOwnAccentBrush"] = "the \"Theme's own\" swatch itself",
		["PreviewPink"] = "the theme picker's pictures of the themes",
		["EditorialHighlightTextBrush"] = "Editorial's warm text (peach on dark, wine on light): a text colour",
		["EditorialArcBrush"] = "Editorial's sunset arc: decoration",
		["EditorialSparkBrush"] = "Editorial's spark: decoration",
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

	// "#F96985" or "#29F96985": the colour without its alpha, upper case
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
		// the system colours, never a colour of the theme's (the HighContrast dictionary is not one AccentTheme changes)
		var generic = Regex.Match(GenericXaml(), "<ResourceDictionary x:Key=\"HighContrast\">(.*?)</ResourceDictionary>", RegexOptions.Singleline).Groups[1].Value;
		var theirs = new Dictionary<string, string>();
		foreach (Match m in Regex.Matches(generic, @"<(\w+) x:Key=""(\w+)""[^>]*?/>"))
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
		var brushes = ThemeDictionary(Xaml("Styles", "Accent.xaml"), side).Elements().Where(e => e.Name.LocalName == "SolidColorBrush").ToArray();
		Assert.True(brushes.Length >= 20, $"{brushes.Length} brushes");
		Assert.All(brushes, b => Assert.Contains(Hex6((string?)b.Attribute("Color")) ?? "?", ramp));
	}

	[Theory]
	[InlineData("Dark")]
	[InlineData("Light")]
	public void Every_key_of_Accent_xaml_is_a_brush_of_its_own_never_an_alias(string side)
	{
		// an alias (StaticResource) in a theme dictionary resolves against the theme shown when it is first read: the other
		// side's came out in this side's colours (1.13's log: Light's HyperlinkForegroundPointerOver was the dark pink)
		var entries = ThemeDictionary(Xaml("Styles", "Accent.xaml"), side).Elements().ToArray();
		Assert.True(entries.Length >= 100, $"{entries.Length} keys");
		Assert.All(entries, e => Assert.Equal("SolidColorBrush", e.Name.LocalName));
	}

	[Theory]
	[InlineData("Dark", "Default")]
	[InlineData("Light", "Light")]
	public void Accent_xaml_has_every_accent_brush_of_the_WinUI_the_app_builds_with(string side, string genericSide)
	{
		var generic = GenericXaml();
		var dictionary = Regex.Match(generic, $"<ResourceDictionary x:Key=\"{genericSide}\">(.*?)</ResourceDictionary>", RegexOptions.Singleline).Groups[1].Value;
		var ramp = Ramp(side);
		var ours = ThemeDictionary(Xaml("Styles", "Accent.xaml"), side).Elements().ToDictionary(e => Key(e)!);

		// WinUI's brushes in a ramp step: (colour, opacity) each
		var want = new Dictionary<string, (string Colour, string? Opacity)>();
		foreach (Match m in Regex.Matches(dictionary, @"<SolidColorBrush x:Key=""(\w+)""([^>]*)/>"))
		{
			if (Regex.Match(m.Groups[2].Value, @"Color=""\{ThemeResource (SystemAccentColor\w*)\}""") is { Success: true } step)
			{
				var opacity = Regex.Match(m.Groups[2].Value, @"Opacity=""([\d.]+)""");
				want.TryAdd(m.Groups[1].Value, (ramp[step.Groups[1].Value], opacity.Success ? opacity.Groups[1].Value : null));
			}
		}

		Assert.NotEmpty(want);

		// and every control key that aliases one, at any depth: the same colour and opacity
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

		foreach (var (key, (colour, opacity)) in want)
		{
			Assert.True(ours.TryGetValue(key, out var brush), $"WinUI's {key} is not in Accent.xaml: regenerate it (tools/accent/gen_accent_xaml.py)");
			Assert.Equal(colour, Hex6((string?)brush.Attribute("Color")));
			Assert.Equal(opacity, (string?)brush.Attribute("Opacity"));
		}

		Assert.Equal(want.Count, ours.Count);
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
	public void No_dictionary_of_the_app_redefines_a_key_of_Accent_xaml_with_a_colour_of_its_own()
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
				var colour = (string?)e.Attribute("Color");
				if (to == "NixieAccentBrush" || colour is "#FFFFFFFF" or "#FFE0E0E0")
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
	public void Every_Glass_xaml_key_the_accent_recolours_is_a_brush_of_both_sides(string side)
	{
		var dictionary = ThemeDictionary(Xaml("Styles", "Glass.xaml"), side);
		foreach (var (key, _) in AccentTheme.GlassKeys)
		{
			Assert.Equal("SolidColorBrush", dictionary.Elements().Single(e => Key(e) == key).Name.LocalName);
		}
	}

	[Fact]
	public void Every_layout_theme_key_the_accent_recolours_is_a_brush_of_a_theme_on_both_sides()
	{
		var root = Path.GetDirectoryName(Path.GetDirectoryName(AppFile("Themes", "Editorial", "Editorial.xaml")))!;
		var sides = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
			.SelectMany(f => ThemeDictionaries(XDocument.Load(f)))
			.ToArray();
		foreach (var (key, _, _) in AccentTheme.LayoutKeys)
		{
			foreach (var side in new[] { "Light", "HighContrast" })
			{
				Assert.Contains(sides, d => Key(d) == side && d.Elements().Any(e => Key(e) == key && e.Name.LocalName == "SolidColorBrush"));
			}

			Assert.Contains(sides, d => Key(d) is "Dark" or "Default" && d.Elements().Any(e => Key(e) == key && e.Name.LocalName == "SolidColorBrush"));
		}
	}

	[Fact]
	public void Every_brush_in_the_themes_own_accent_is_recoloured_or_listed_as_left()
	{
		var recoloured = AccentTheme.GlassKeys.Select(k => k.Key)
			.Concat(AccentTheme.ButtonKeys.Select(k => k.Key))
			.Concat(AccentTheme.LayoutKeys.Select(k => k.Key))
			.ToHashSet();
		var missed = new List<string>();
		foreach (var file in AppXamlFiles().Where(f => !f.EndsWith(Path.Combine("Styles", "Accent.xaml"), StringComparison.OrdinalIgnoreCase)))
		{
			foreach (var brush in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "SolidColorBrush" && Key(e) is not null))
			{
				if (Hex6((string?)brush.Attribute("Color")) is { } rgb && OwnAccentHexes.Contains(rgb)
					&& !recoloured.Contains(Key(brush)!) && !LeftAsTheyAre.ContainsKey(Key(brush)!))
				{
					missed.Add($"{Path.GetFileName(file)}: {Key(brush)} #{rgb}");
				}
			}
		}

		Assert.Empty(missed);
	}

	[Fact]
	public void No_brush_takes_its_colour_from_the_accent_colour_itself_where_the_setting_cannot_reach_it()
	{
		// a SolidColorBrush with Color="{ThemeResource NixieAccentColor}" is a brush of its own, never recoloured: use NixieAccentBrush
		var found = AppXamlFiles()
			.SelectMany(f => XDocument.Load(f).Descendants().Select(e => (File: Path.GetFileName(f), E: e)))
			.Where(x => x.E.Name.LocalName is "SolidColorBrush" or "GradientStop"
				&& ((string?)x.E.Attribute("Color"))?.Contains("AccentColor", StringComparison.Ordinal) == true)
			.Select(x => $"{x.File}: {x.E.Name.LocalName} {Key(x.E)}")
			.ToArray();
		Assert.Empty(found);
	}

	[Fact]
	public void Every_glow_in_the_accent_or_the_neon_says_which_so_its_colour_follows()
	{
		var checkedGlows = 0;
		foreach (var file in AppXamlFiles())
		{
			foreach (var shadow in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "Effects.Shadow"))
			{
				var colour = shadow.Elements().Select(e => (string?)e.Attribute("Color")).FirstOrDefault() ?? "";
				var want = colour.Contains("NixieAccentColor") ? "Accent" : colour.Contains("GlassNeonGlowColor") ? "Neon" : null;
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
	public void Glass_xaml_draws_the_themes_own_swatch_in_the_accents_own_colour_and_the_system_one_in_high_contrast()
	{
		var glass = Xaml("Styles", "Glass.xaml");
		foreach (var side in new[] { "Dark", "Light" })
		{
			var d = ThemeDictionary(glass, side);
			string? Colour(string key) => (string?)d.Elements().Single(e => Key(e) == key).Attribute("Color");
			Assert.Equal(Colour("NixieAccentBrush"), Colour("NixieThemeOwnAccentBrush"));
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
	public void NixieTheme_leaves_the_accent_brushes_to_AccentTheme_so_a_glass_change_keeps_the_chosen_colour()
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
		// as the theme picker: the arrows move, Space or Enter picks (a focus alone never changes the colour)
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
	public void Drive_ins_seek_tube_is_the_chosen_accents_fill_on_light_and_the_system_colour_in_high_contrast()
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
		Assert.Equal(["Theme's own", "Red", "Orange", "Amber", "Green", "Teal", "Blue", "Violet", "Pink"], vm.Options.Select(o => o.Name));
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
		vm.Selected = vm.Options[0];
		Assert.Equal(["Teal", AccentChoices.ThemeOwnId], picks);
	}

	[Fact]
	public void Only_the_themes_own_option_is_drawn_from_the_theme_and_the_swatches_from_their_colour()
	{
		var vm = new AccentPickerViewModel(_ => { }, () => AccentChoices.ThemeOwn, () => "Classic");
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, vm.Options[0].ThemeOwnVisibility);
		Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, vm.Options[0].SwatchVisibility);
		Assert.All(vm.Options.Skip(1), o =>
		{
			Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, o.ThemeOwnVisibility);
			Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, o.SwatchVisibility);
		});
	}
}
