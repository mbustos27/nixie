using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Theming;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.14: Settings &gt; Appearance &gt; Palette. The palettes of each theme, pinned (Nixie for TV offers the same ones), the
/// tone's rules (luminance kept, so every contrast is kept; neutrals left alone; the lifts), the accent built against each
/// palette's backgrounds, the glass's text on each palette, and the pick kept per theme on this PC, nothing saved being the
/// theme's own. The themes' own XAML colors through every palette are FluentFin.Tests' PaletteContrastTests.
/// </summary>
public sealed class ThemePalettesTests(ITestOutputHelper output) : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		if (Directory.Exists(_root))
		{
			Directory.Delete(_root, true);
		}
	}

	private static readonly string[] s_themes = ["DriveIn", "Cinematic", "Editorial", "Classic"];

	// ---- the data, pinned ----

	[Theory]
	// theme, id, name, hue, chroma scale, chroma max, dark lift, light lift, the light side's pale hue and chroma (the first of each theme: its own)
	[InlineData("Classic", "Plum", "Plum (default)", null, null, null, null, null, null, 0.0)]
	[InlineData("Classic", "Charcoal", "Charcoal", 55.0, 0.30, 0.02, 0.003, 0.0, 88.0, 0.014)]
	[InlineData("Classic", "Oled", "OLED black", 0.0, 0.0, 0.0, -0.006, 0.0, null, 0.0)]
	[InlineData("Classic", "Slate", "Slate", 255.0, 0.6, 0.035, 0.004, 0.0, null, 0.0)]
	[InlineData("DriveIn", "Sunset", "Sunset (default)", null, null, null, null, null, null, 0.0)]
	[InlineData("DriveIn", "Dusk", "Dusk", 305.0, 1.1, 0.08, 0.0, 0.0, null, 0.0)]
	[InlineData("DriveIn", "Diner", "Diner", 40.0, 0.9, 0.08, 0.002, 0.0, 88.0, 0.03)]
	[InlineData("DriveIn", "Midnight", "Midnight", 265.0, 0.4, 0.03, -0.003, 0.0, null, 0.0)]
	[InlineData("Cinematic", "Velvet", "Velvet (default)", null, null, null, null, null, null, 0.0)]
	[InlineData("Cinematic", "Noir", "Noir", 0.0, 0.0, 0.0, -0.005, 0.0, null, 0.0)]
	[InlineData("Cinematic", "Sepia", "Sepia", 70.0, 0.6, 0.04, 0.002, 0.0, 80.0, 0.028)]
	[InlineData("Cinematic", "Steel", "Steel", 235.0, 0.5, 0.03, 0.004, 0.0, null, 0.0)]
	[InlineData("Editorial", "Rose", "Rose (default)", null, null, null, null, null, null, 0.0)]
	[InlineData("Editorial", "Paper", "Paper", 85.0, 0.7, 0.035, 0.001, 0.01, 92.0, 0.02)]
	[InlineData("Editorial", "Ink", "Ink", 262.0, 1.0, 0.06, -0.001, 0.0, null, 0.0)]
	[InlineData("Editorial", "Graphite", "Graphite", 250.0, 0.1, 0.006, 0.004, 0.0, null, 0.0)]
	public void Every_palette_is_pinned(string theme, string id, string name, double? hue, double? scale, double? max, double? darkLift, double? lightLift, double? paleHue, double paleChroma)
	{
		var palette = ThemePalettes.For(theme).Find(id);
		Assert.Equal(id, palette.Id);
		Assert.Equal(name, palette.Name);
		Assert.False(string.IsNullOrWhiteSpace(palette.Description));
		Assert.EndsWith(".", palette.Description, StringComparison.Ordinal);
		if (hue is null)
		{
			Assert.Null(palette.Tone);
			Assert.True(palette.IsThemeOwn);
			Assert.Same(ThemePalettes.For(theme).Default, palette);
		}
		else
		{
			Assert.Equal(new PaletteTone(hue.Value, scale!.Value, max!.Value, darkLift!.Value, lightLift!.Value, paleHue, paleChroma), palette.Tone);
		}
	}

	[Fact]
	public void Every_theme_has_four_palettes_its_own_first_with_ids_and_names_all_different()
	{
		Assert.Equal(s_themes, ThemePalettes.All.Select(s => s.ThemeId));
		foreach (var set in ThemePalettes.All)
		{
			Assert.InRange(set.All.Count, 3, 4);
			Assert.True(set.Default.IsThemeOwn, $"{set.ThemeId}: the first palette is the theme's own");
			Assert.EndsWith("(default)", set.Default.Name, StringComparison.Ordinal);
			Assert.Single(set.All, p => p.IsThemeOwn);
			Assert.Equal(set.All.Count, set.All.Select(p => p.Id.ToUpperInvariant()).Distinct().Count());
			Assert.Equal(set.All.Count, set.All.Select(p => p.Name).Distinct().Count());
			Assert.All(set.All, p => Assert.Same(p, set.Find(p.Id)));
			Assert.All(set.All, p => Assert.Same(p, set.Find(" " + p.Id.ToLowerInvariant() + " ")));
		}
	}

	[Theory]
	[InlineData("DriveIn", null, "Sunset")]
	[InlineData("DriveIn", "", "Sunset")]
	[InlineData("DriveIn", "Noir", "Sunset")]          // another theme's palette
	[InlineData("DriveIn", "#000000", "Sunset")]
	[InlineData("Cinematic", "noir", "Noir")]
	[InlineData("Classic", "OLED", "Oled")]
	[InlineData("Nonesuch", "Slate", "Slate")]          // a theme this version doesn't have: Classic's
	[InlineData(null, null, "Plum")]
	public void Find_reads_an_id_in_any_case_and_anything_else_is_the_themes_own(string? theme, string? id, string expected) =>
		Assert.Equal(expected, ThemePalettes.For(theme).Find(id).Id);

	[Fact]
	public void Each_palette_of_a_theme_looks_different_and_changes_the_ground_on_both_sides()
	{
		foreach (var set in ThemePalettes.All)
		{
			foreach (var light in new[] { false, true })
			{
				var chips = set.All.Select(p => set.Swatch(p, light)).ToList();
				Assert.Equal(chips.Count, chips.Distinct().Count());
				var own = set.Swatch(set.Default, light);
				Assert.Equal(own, (light ? set.Light : set.Dark) is var s ? (s.Ground, s.Surface) : default);
				foreach (var palette in set.All.Skip(1))
				{
					Assert.NotEqual(own.Ground, set.Swatch(palette, light).Ground);
				}
			}
		}
	}

	/// <summary>The OKLab distance of two colors (0.01 and more: told apart side by side, as two chips are).</summary>
	private static double Distance(Rgb a, Rgb b)
	{
		var (la, ca, ha) = AccentPalette.Lch(a);
		var (lb, cb, hb) = AccentPalette.Lch(b);
		double R(double h) => h * Math.PI / 180;
		return Math.Sqrt(Math.Pow(la - lb, 2) + Math.Pow(ca * Math.Cos(R(ha)) - cb * Math.Cos(R(hb)), 2) + Math.Pow(ca * Math.Sin(R(ha)) - cb * Math.Sin(R(hb)), 2));
	}

	[Fact]
	public void Every_palette_has_a_light_version_of_its_own_that_can_be_told_from_the_themes_own()
	{
		// the brief: "where a theme has a light mode, each palette has a light version too". A palette whose hue is the light
		// theme's own (Diner's red-brown and the light peach, Sepia's and Velvet's pale pink) came out the same pale ground
		// (#FBEFEB for #FBEFEA): their light versions take a pale hue of their own (PaletteTone.PaleHue)
		foreach (var set in ThemePalettes.All)
		{
			var own = set.Swatch(set.Default, light: true);
			foreach (var palette in set.All.Skip(1))
			{
				var (ground, surface) = set.Swatch(palette, light: true);
				// the pale ground (Drive-in's and Cinematic's chip surfaces are their dark tiles, which differ anyway)
				var apart = Distance(ground, own.Ground);
				output.WriteLine($"{set.ThemeId} {palette.Id} light: ground {ground.Hex} (own {own.Ground.Hex}), surface {surface.Hex}: {apart:0.0000} apart");
				Assert.True(apart >= 0.01, $"{set.ThemeId} {palette.Id}: its light version {ground.Hex}/{surface.Hex} is {apart:0.0000} from the theme's own {own.Ground.Hex}/{own.Surface.Hex}");
			}
		}
	}

	// ---- the tone ----

	[Fact]
	public void The_themes_own_palette_changes_no_color_at_all()
	{
		foreach (var set in ThemePalettes.All)
		{
			foreach (var hex in new[] { 0x1A0710, 0xFFF6F3, 0xF96985, 0x000000, 0xFFFFFF, 0x7F7F7F, 0x2D0F16 })
			{
				var c = new Rgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
				Assert.Equal(c, set.Default.Map(c, light: false));
				Assert.Equal(c, set.Default.Map(c, light: true));
			}
		}
	}

	/// <summary>The theme's own colors, dark and light, that the palettes recolor (grounds, panels, text, borders).</summary>
	public static readonly Rgb[] Samples =
	[
		new(0x17, 0x05, 0x08), new(0x1A, 0x07, 0x10), new(0x2A, 0x12, 0x17), new(0x34, 0x18, 0x1D), new(0x2A, 0x08, 0x14),
		new(0x13, 0x04, 0x09), new(0x4A, 0x18, 0x30), new(0x16, 0x06, 0x10), new(0x2A, 0x0C, 0x18), new(0xF8, 0xEF, 0xF0),
		new(0xD9, 0xC6, 0xC8), new(0xA8, 0x8F, 0x92), new(0xF7, 0xAA, 0x9C), new(0xFF, 0xF6, 0xF3), new(0xFC, 0xEA, 0xE8),
		new(0xFB, 0xEF, 0xEA), new(0x2D, 0x0F, 0x16), new(0x63, 0x3A, 0x41), new(0xFC, 0xE8, 0xE4), new(0x50, 0x07, 0x23),
	];

	[Fact]
	public void A_tone_keeps_each_colors_luminance_but_where_a_lift_moves_a_ground()
	{
		foreach (var palette in ThemePalettes.All.SelectMany(s => s.All).Where(p => p.Tone is not null))
		{
			var tone = palette.Tone!.Value;
			foreach (var (c, light) in Samples.SelectMany(c => new[] { (c, false), (c, true) }))
			{
				var mapped = palette.Map(c, light);
				var y = c.Luminance;
				var expected = Math.Clamp(y + tone.DarkLift * PaletteTone.DarkWeight(y) + tone.LightLift * PaletteTone.LightWeight(y), 0, 1);
				// an 8-bit color: within a contrast of 1.02 of the luminance asked for
				Assert.True(OkLab.Contrast(mapped.Luminance, expected) < 1.02, $"{palette.Id} {c.Hex} -> {mapped.Hex}: {mapped.Luminance:0.0000}, asked {expected:0.0000}");
				// and in the palette's hue, unless it is (near) gray or (near) black, where 8 bits can't hold a hue
				var (_, chroma, hue) = AccentPalette.Lch(mapped);
				// (the light side's pale grounds: the pale hue, when the palette has one)
				var wanted = light && y >= PaletteTone.PaleFrom && tone.PaleHue is { } pale ? pale : tone.Hue;
				if (chroma > 0.01 && (tone.ChromaScale > 0 || (light && y >= PaletteTone.PaleFrom && tone.PaleChroma > 0)) && mapped.Luminance > 0.003)
				{
					var off = Math.Abs(((hue - wanted + 540) % 360) - 180);
					Assert.True(off < (chroma > 0.02 ? 12 : 25), $"{palette.Id} {c.Hex} -> {mapped.Hex} ({(light ? "light" : "dark")}): hue {hue:0} for {wanted}");
				}
			}
		}
	}

	[Fact]
	public void Light_text_keeps_its_luminance_in_every_palette_and_dark_text_stays_far_from_the_pale_grounds()
	{
		// the dark side's text and muted text: lifts never reach them, so their contrast on any ground is what the theme gives it
		Rgb[] lightText = [new(0xF8, 0xEF, 0xF0), new(0xD9, 0xC6, 0xC8), new(0xA8, 0x8F, 0x92), new(0xFF, 0xF4, 0xEE)];
		// the light side's dark text moves with the dark lift (it is as dark as a ground): still 7:1 and more on the pale grounds
		Rgb[] darkText = [new(0x2D, 0x0F, 0x16), new(0x63, 0x3A, 0x41)];
		Rgb[] paleGrounds = [new(0xFF, 0xF6, 0xF3), new(0xFC, 0xEA, 0xE8), new(0xFB, 0xEF, 0xEA), new(0xFC, 0xE8, 0xE4)];
		foreach (var palette in ThemePalettes.All.SelectMany(s => s.All).Where(p => p.Tone is not null))
		{
			foreach (var t in lightText)
			{
				Assert.True(OkLab.Contrast(palette.Map(t, light: false).Luminance, t.Luminance) < 1.02, $"{palette.Id} {t.Hex} -> {palette.Map(t, light: false).Hex}");
			}

			foreach (var t in darkText)
			{
				foreach (var ground in paleGrounds)
				{
					var before = OkLab.Contrast(t.Luminance, ground.Luminance);
					var now = OkLab.Contrast(palette.Map(t, light: true).Luminance, palette.Map(ground, light: true).Luminance);
					Assert.True(now >= Math.Min(before * 0.95, 7), $"{palette.Id} {t.Hex} on {ground.Hex}: {now:0.00} (was {before:0.00})");
				}
			}
		}
	}

	[Theory]
	[InlineData(0xFF, 0xFF, 0xFF)]
	[InlineData(0x00, 0x00, 0x00)]
	[InlineData(0x80, 0x80, 0x80)]
	[InlineData(0x0F, 0x0F, 0x0F)]
	public void A_neutral_is_left_alone_by_every_palette(byte r, byte g, byte b)
	{
		var c = new Rgb(r, g, b);
		Assert.All(ThemePalettes.All.SelectMany(s => s.All), p => Assert.Equal((c, c), (p.Map(c, light: false), p.Map(c, light: true))));
	}

	[Theory]
	[InlineData("Classic", "Oled")]
	[InlineData("Cinematic", "Noir")]
	public void The_black_palettes_make_the_grounds_pure_black_and_keep_panels_apart_from_them(string theme, string id)
	{
		var set = ThemePalettes.For(theme);
		var palette = set.Find(id);
		Assert.Equal(new Rgb(0, 0, 0), set.Swatch(palette, light: false).Ground);
		Assert.Equal(new Rgb(0, 0, 0), palette.Map(new Rgb(0x17, 0x05, 0x08), light: false)); // the glass's deep color
		Assert.Equal(new Rgb(0, 0, 0), palette.Map(new Rgb(0x1A, 0x07, 0x10), light: false)); // the themes' grounds
		// a panel stays a step above the ground, gray
		var panel = palette.Map(new Rgb(0x34, 0x18, 0x1D), light: false);
		Assert.True(panel.Luminance > 0.003, panel.Hex);
		Assert.True(panel.R == panel.G && panel.G == panel.B, panel.Hex);
		// and light: neutral white and grays
		var pale = set.Swatch(palette, light: true).Ground;
		Assert.True(pale.R == pale.G && pale.G == pale.B && pale.R > 0xF0, pale.Hex);
	}

	[Fact]
	public void Charcoal_is_the_logos_warm_charcoal()
	{
		var charcoal = ThemePalettes.Classic.Find("Charcoal");
		var (ground, surface) = ThemePalettes.Classic.Swatch(charcoal, light: false);
		output.WriteLine($"Charcoal: ground {ground.Hex}, glass {surface.Hex} (the logo's plate: #17110E to #221B17)");
		// within a hair of the plate's two ends (tools/icons/make_icons.py's PLATE)
		Assert.True(OkLab.Contrast(ground.Luminance, new Rgb(0x17, 0x11, 0x0E).Luminance) < 1.12, ground.Hex);
		Assert.True(OkLab.Contrast(surface.Luminance, new Rgb(0x22, 0x1B, 0x17).Luminance) < 1.12, surface.Hex);
		var (_, _, hue) = AccentPalette.Lch(ground);
		Assert.InRange(hue, 35, 75);
	}

	// ---- the accent on each palette ----

	[Fact]
	public void The_themes_own_palette_checks_the_accent_against_the_same_backgrounds_as_before()
	{
		foreach (var set in ThemePalettes.All)
		{
			Assert.Equal(AccentPalette.DarkBackground, set.Default.AccentBackground(light: false));
			Assert.Equal(AccentPalette.LightBackground, set.Default.AccentBackground(light: true));
		}

		foreach (var swatch in AccentChoices.Swatches)
		{
			foreach (var light in new[] { false, true })
			{
				var before = AccentPalette.Build(swatch.Color!.Value, light);
				var now = AccentPalette.Build(swatch.Color!.Value, light, AccentPalette.DarkBackground, AccentPalette.LightBackground);
				Assert.Equal((before.Fill, before.Text, before.OnFill, before.Selection, before.OnImage), (now.Fill, now.Text, now.OnFill, now.Selection, now.OnImage));
			}
		}
	}

	[Fact]
	public void Every_accent_reads_on_every_palette_light_and_dark()
	{
		var rows = 0;
		foreach (var palette in ThemePalettes.All.SelectMany(s => s.All))
		{
			var dark = palette.AccentBackground(light: false);
			var light = palette.AccentBackground(light: true);
			foreach (var swatch in AccentChoices.Swatches)
			{
				foreach (var side in new[] { false, true })
				{
					var p = AccentPalette.Build(swatch.Color!.Value, side, dark, light);
					var background = side ? light : dark;
					Assert.Equal(background, p.Background);
					Assert.True(AccentPalette.Contrast(p.Text, background) >= 4.5, $"{palette.Id} {swatch.Id} {(side ? "light" : "dark")}: text {p.Text.Hex} {AccentPalette.Contrast(p.Text, background):0.00}");
					Assert.True(AccentPalette.Contrast(p.Fill, background) >= (side ? 4.5 : 3), $"{palette.Id} {swatch.Id}: fill {p.Fill.Hex}");
					Assert.True(AccentPalette.Contrast(p.OnFill, p.Fill) >= 4.5, $"{palette.Id} {swatch.Id}: on fill");
					rows++;
				}
			}

			// the theme's own accent, which nothing adjusts: the dark side's pink text and fill, the light side's crimson
			Assert.True(AccentPalette.Contrast(new Rgb(0xFF, 0x9E, 0xB1), dark) >= 4.5, $"{palette.Id}: the theme's own pink text");
			Assert.True(AccentPalette.Contrast(new Rgb(0xF9, 0x69, 0x85), dark) >= 3, $"{palette.Id}: the theme's own pink fill");
			Assert.True(AccentPalette.Contrast(new Rgb(0xBC, 0x1E, 0x47), light) >= 4.5, $"{palette.Id}: the theme's own crimson");
		}

		output.WriteLine($"{rows} accent rows");
	}

	// ---- the glass's text (NixiePalette) on each palette ----

	[Fact]
	public void The_glass_text_reads_on_the_glass_of_every_palette_at_its_worst()
	{
		output.WriteLine("palette | side | mode | text | muted | on glass at worst");
		foreach (var palette in ThemePalettes.All.SelectMany(s => s.All))
		{
			foreach (var light in new[] { false, true })
			{
				foreach (var solid in new[] { false, true })
				{
					var p = NixiePalette.Build(NixiePalette.DefaultHue, solid, light);
					var under = solid ? (light ? 1 : 0) : light ? NixiePalette.LightBackdropFloor : NixiePalette.BackdropCeiling;
					var glass = OkLab.CompositeLuminance(palette.Map(p.GlassTint, light), p.TintAlpha, under);
					var text = OkLab.Contrast(palette.Map(p.OnSurface, light).Luminance, glass);
					var muted = OkLab.Contrast(palette.Map(p.Muted, light).Luminance, glass);
					var goal = solid ? NixiePalette.SmallTextContrast : NixiePalette.BodyContrast;
					output.WriteLine($"{palette.Id} | {(light ? "light" : "dark")} | {(solid ? "Solid" : "glass")} | {text:0.00} | {muted:0.00}");
					Assert.True(text >= goal, $"{palette.Id} {(light ? "light" : "dark")} {(solid ? "Solid" : "glass")}: text {text:0.00}");
					Assert.True(muted >= goal, $"{palette.Id} {(light ? "light" : "dark")} {(solid ? "Solid" : "glass")}: muted {muted:0.00}");
				}
			}
		}
	}

	// ---- kept per theme ----

	[Fact]
	public void No_pick_is_the_themes_own_palette_in_every_theme_and_reading_writes_nothing()
	{
		var settings = new LocalSettingsService(new KnownFolders(_root));
		foreach (var theme in s_themes)
		{
			Assert.Same(ThemePalettes.For(theme).Default, PaletteSettings.Read(settings, theme));
			Assert.Null(settings.ReadSettingRaw(PaletteSettings.KeyFor(theme)));
		}

		Assert.False(File.Exists(Path.Combine(_root, KnownFolders.SettingsFileName)) &&
			File.ReadAllText(Path.Combine(_root, KnownFolders.SettingsFileName)).Contains("Palette", StringComparison.Ordinal));
	}

	[Fact]
	public void Each_theme_keeps_its_own_pick_and_it_survives_a_restart()
	{
		var first = new LocalSettingsService(new KnownFolders(_root));
		PaletteSettings.Save(first, "DriveIn", ThemePalettes.DriveIn.Find("Midnight"));
		PaletteSettings.Save(first, "Editorial", ThemePalettes.Editorial.Find("Paper"));
		PaletteSettings.Save(first, "Classic", ThemePalettes.Classic.Find("Slate"));
		PaletteSettings.Save(first, "Classic", ThemePalettes.Classic.Default);

		var restarted = new LocalSettingsService(new KnownFolders(_root));
		Assert.Equal("Midnight", PaletteSettings.Read(restarted, "DriveIn").Id);
		Assert.Equal("Paper", PaletteSettings.Read(restarted, "Editorial").Id);
		Assert.Same(ThemePalettes.Cinematic.Default, PaletteSettings.Read(restarted, "Cinematic"));
		Assert.Same(ThemePalettes.Classic.Default, PaletteSettings.Read(restarted, "Classic"));
		Assert.Equal("Plum", restarted.ReadSettingRaw("PaletteClassic")?.GetValue<string>());
		// the accent's picks are their own settings, untouched
		Assert.Null(restarted.ReadSettingRaw(AccentSettings.KeyFor("DriveIn")));
	}

	[Fact]
	public void A_settings_file_from_before_palettes_shows_each_themes_own_and_a_bad_value_does_too()
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(Path.Combine(_root, KnownFolders.SettingsFileName),
			"""{ "LayoutTheme": "Editorial", "AccentEditorial": "Teal", "PaletteDriveIn": 42, "PaletteCinematic": "Midnight" }""");
		var settings = new LocalSettingsService(new KnownFolders(_root));
		Assert.Same(ThemePalettes.Editorial.Default, PaletteSettings.Read(settings, "Editorial"));
		Assert.Same(ThemePalettes.DriveIn.Default, PaletteSettings.Read(settings, "DriveIn"));
		Assert.Same(ThemePalettes.Cinematic.Default, PaletteSettings.Read(settings, "Cinematic")); // Drive-in's palette, not Cinematic's
		Assert.Equal("Teal", AccentSettings.Read(settings, "Editorial").Id);
	}
}
