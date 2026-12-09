using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Theming;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.13: Settings &gt; Appearance &gt; Accent color. The ramp and roles each swatch gives the dark and the light side (the nine
/// choices themselves are pinned in AccentChoicesTests), the contrast rules (accent text 4.5:1 on the theme's background, text
/// on a fill black or white at 4.5:1, a fill 3:1), amber on light (the hard case), and the choice kept per theme on this PC.
/// </summary>
public sealed class AccentColorTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "FluentFinTests", Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		if (Directory.Exists(_root))
		{
			Directory.Delete(_root, true);
		}
	}

	// ---- the ramp and the roles ----

	public static TheoryData<string, bool> EverySwatchOnEachSide()
	{
		var data = new TheoryData<string, bool>();
		foreach (var swatch in AccentChoices.Swatches)
		{
			data.Add(swatch.Id, false);
			data.Add(swatch.Id, true);
		}

		return data;
	}

	[Theory]
	[MemberData(nameof(EverySwatchOnEachSide))]
	public void The_ramp_runs_from_dark3_to_light3_with_the_swatch_as_its_base(string id, bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Find(id).Color!.Value, light);
		Assert.Equal(AccentChoices.Find(id).Color, p.Base);
		var ramp = new[] { p.Dark3, p.Dark2, p.Dark1, p.Base, p.Light1, p.Light2, p.Light3 }.Select(c => AccentPalette.Lch(c).L).ToArray();
		for (var i = 1; i < ramp.Length; i++)
		{
			Assert.True(ramp[i] >= ramp[i - 1] - 0.002, $"{id} {(light ? "light" : "dark")}: step {i} is darker than step {i - 1} ({string.Join(", ", ramp.Select(l => l.ToString("0.000")))})");
		}

		// the ends are real steps away (Windows' ramp has distinct shades), never all the same colour
		Assert.True(ramp[^1] - ramp[0] > 0.2, $"{id}: the ramp spans {ramp[^1] - ramp[0]:0.000}");
	}

	[Theory]
	[MemberData(nameof(EverySwatchOnEachSide))]
	public void Every_role_keeps_the_swatchs_hue(string id, bool light)
	{
		var swatch = AccentChoices.Find(id).Color!.Value;
		var p = AccentPalette.Build(swatch, light);
		var hue = AccentPalette.Lch(swatch).H;
		foreach (var (name, c) in new[] { ("fill", p.Fill), ("text", p.Text), ("on image", p.OnImage), ("light2", p.Light2), ("dark1", p.Dark1) })
		{
			var (_, chroma, h) = AccentPalette.Lch(c);
			if (chroma < 0.03)
			{
				continue; // nearly white or black: no hue to keep
			}

			var off = Math.Abs(((h - hue + 540) % 360) - 180);
			Assert.True(off <= 12, $"{id} {(light ? "light" : "dark")} {name} {c.Hex}: hue {h:0} against the swatch's {hue:0}");
		}
	}

	[Theory]
	[MemberData(nameof(EverySwatchOnEachSide))]
	public void Accent_text_reaches_4_5_to_1_on_the_themes_background(string id, bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Find(id).Color!.Value, light);
		Assert.True(AccentPalette.Contrast(p.Text, p.Background) >= 4.5, $"{id}: text {p.Text.Hex} {AccentPalette.Contrast(p.Text, p.Background):0.00}:1");
		// WinUI's own accent text: Light3 on the dark side, Dark2 and Dark3 (and Dark1) on the light side
		var winUiText = light ? new[] { p.Dark1, p.Dark2, p.Dark3 } : [p.Light3];
		Assert.All(winUiText, c => Assert.True(AccentPalette.Contrast(c, p.Background) >= 4.5, $"{id}: WinUI accent text {c.Hex} {AccentPalette.Contrast(c, p.Background):0.00}:1"));
	}

	[Theory]
	[MemberData(nameof(EverySwatchOnEachSide))]
	public void Text_and_icons_on_a_fill_are_black_or_white_at_4_5_to_1(string id, bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Find(id).Color!.Value, light);
		Assert.Contains(p.OnFill, new[] { AccentPalette.Black, AccentPalette.White });
		Assert.True(AccentPalette.Contrast(p.OnFill, p.Fill) >= 4.5, $"{id}: {p.OnFill.Hex} on {p.Fill.Hex} {AccentPalette.Contrast(p.OnFill, p.Fill):0.00}:1");
		Assert.Contains(p.OnOnImage, new[] { AccentPalette.Black, AccentPalette.White });
		Assert.True(AccentPalette.Contrast(p.OnOnImage, p.OnImage) >= 4.5);
		// WinUI writes black on its dark-side fill (Light2) and white on its light-side fill (Dark1): those pass too
		Assert.True(light
			? AccentPalette.Contrast(AccentPalette.White, p.Dark1) >= 4.5
			: AccentPalette.Contrast(AccentPalette.Black, p.Light2) >= 4.5, $"{id}: WinUI's text on its accent fill");
	}

	[Theory]
	[MemberData(nameof(EverySwatchOnEachSide))]
	public void Selected_text_is_white_on_a_highlight_at_4_5_to_1_and_stays_the_swatchs_hue(string id, bool light)
	{
		// WinUI draws selected text white on TextControlSelectionHighlightColor, which it gives the ramp's base step: the swatch
		// itself (white on amber 1.8:1, orange 3.0, teal 3.1: the review). The selection gets its own step, darkened only as far as needed
		var swatch = AccentChoices.Find(id).Color!.Value;
		var p = AccentPalette.Build(swatch, light);
		Assert.True(AccentPalette.Contrast(AccentPalette.White, p.Selection) >= 4.5, $"{id}: white on {p.Selection.Hex} {AccentPalette.Contrast(AccentPalette.White, p.Selection):0.00}:1");
		Assert.True(AccentPalette.Lch(p.Selection).L <= AccentPalette.Lch(swatch).L + 1e-9, $"{id}: {p.Selection.Hex} darkened, never lightened");
		Assert.True(HueDistance(AccentPalette.Lch(p.Selection).H, AccentPalette.Lch(swatch).H) < 8, $"{id}: {p.Selection.Hex} keeps the hue");
		if (AccentPalette.Contrast(AccentPalette.White, swatch) >= 4.5)
		{
			Assert.Equal(swatch, p.Selection);
		}
		else
		{
			// only as far as needed: a step lighter would not pass
			var (l, c, h) = AccentPalette.Lch(p.Selection);
			Assert.True(AccentPalette.Contrast(AccentPalette.White, OkLab.ToRgb(l + 0.01, c, h)) < 4.5, $"{id}: {p.Selection.Hex} darker than needed");
		}

		// the swatch stays exact where it is only a fill: the ramp's base step is still the swatch
		Assert.Equal(swatch, p.Base);
	}

	[Theory]
	[InlineData("Amber")]
	[InlineData("Orange")]
	[InlineData("Teal")]
	public void The_bright_swatches_that_failed_white_text_get_a_darker_selection(string id)
	{
		var swatch = AccentChoices.Find(id).Color!.Value;
		Assert.True(AccentPalette.Contrast(AccentPalette.White, swatch) < 4.5);
		Assert.NotEqual(swatch, AccentPalette.Build(swatch, light: false).Selection);
		Assert.Equal(AccentPalette.Build(swatch, light: false).Selection, AccentPalette.Build(swatch, light: true).Selection);
	}

	private static double HueDistance(double a, double b)
	{
		var d = System.Math.Abs(a - b) % 360;
		return System.Math.Min(d, 360 - d);
	}

	[Theory]
	[MemberData(nameof(EverySwatchOnEachSide))]
	public void A_fill_stands_out_from_the_background_and_the_accent_on_artwork_from_its_track(string id, bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Find(id).Color!.Value, light);
		Assert.True(AccentPalette.Contrast(p.Fill, p.Background) >= 3, $"{id}: fill {p.Fill.Hex} {AccentPalette.Contrast(p.Fill, p.Background):0.00}:1");
		Assert.True(AccentPalette.Contrast(p.OnImage, AccentPalette.ImageTrack) >= 3, $"{id}: on image {p.OnImage.Hex}");
		Assert.True(AccentPalette.Contrast(p.OnImage, AccentPalette.DarkBackground) >= 4.5);
		// the accent on artwork is the same on both sides (the theme's own light pink is)
		Assert.Equal(AccentPalette.Build(p.Swatch, !light).OnImage, p.OnImage);
	}

	[Theory]
	[InlineData("Orange")]
	[InlineData("Amber")]
	[InlineData("Green")]
	[InlineData("Teal")]
	public void A_swatch_that_already_passes_is_used_as_it_is(string id)
	{
		// bright enough for the dark glass: on the dark side (the player's always) the fill is the swatch itself, with black on it
		var swatch = AccentChoices.Find(id).Color!.Value;
		var dark = AccentPalette.Build(swatch, light: false);
		Assert.Equal(swatch, dark.Fill);
		Assert.Equal(AccentPalette.Black, dark.OnFill);
	}

	[Fact]
	public void A_swatch_that_nearly_passes_moves_only_a_little()
	{
		// blue on the light glass is just short of 4.5:1: it is darkened a touch, not to navy
		var blue = AccentChoices.Find("Blue").Color!.Value;
		var light = AccentPalette.Build(blue, light: true);
		Assert.NotEqual(blue, light.Fill);
		Assert.InRange(AccentPalette.Lch(blue).L - AccentPalette.Lch(light.Fill).L, 0.001, 0.03);
		Assert.Equal(AccentPalette.White, light.OnFill);
	}

	[Fact]
	public void Amber_on_light_is_darkened_until_it_reads_and_stays_amber()
	{
		var amber = AccentChoices.Find("Amber").Color!.Value;
		// as it is, amber on the pale glass is nowhere near readable
		Assert.True(AccentPalette.Contrast(amber, AccentPalette.LightBackground) < 2);

		var p = AccentPalette.Build(amber, light: true);
		Assert.NotEqual(amber, p.Fill);
		Assert.True(AccentPalette.Lch(p.Fill).L < AccentPalette.Lch(amber).L - 0.2, $"darkened: {p.Fill.Hex}");
		Assert.True(AccentPalette.Contrast(p.Text, AccentPalette.LightBackground) >= 4.5, $"{p.Text.Hex}");
		// only as far as needed: a step lighter would not pass
		var (l, c, h) = AccentPalette.Lch(p.Fill);
		Assert.True(AccentPalette.Contrast(OkLab.ToRgb(l + 0.02, c, h), AccentPalette.LightBackground) < 4.5);
		// still amber (hue within a few degrees), and white reads on it as Primary's label
		Assert.True(Math.Abs(AccentPalette.Lch(p.Fill).H - AccentPalette.Lch(amber).H) < 8);
		Assert.True(AccentPalette.Contrast(p.OnFill, p.Fill) >= 4.5);
		// the player stays dark: there amber is the swatch itself
		Assert.Equal(amber, AccentPalette.Build(amber, light: false).Fill);
	}

	[Fact]
	public void The_backgrounds_are_the_themes_worst_cases()
	{
		// the dark glass over the brightest backdrop is brighter than the deep page colour; the light glass over the darkest
		// backdrop is darker than the pale page colour
		Assert.InRange(AccentPalette.DarkBackground, new Rgb(0x17, 0x05, 0x08).Luminance, 0.08);
		Assert.InRange(AccentPalette.LightBackground, 0.6, new Rgb(0xFF, 0xF6, 0xF3).Luminance);
		// the theme's own accent text passes against the same backgrounds (the rule is the theme's own, not a stricter one)
		Assert.True(AccentPalette.Contrast(new Rgb(0xFF, 0x9E, 0xB1), AccentPalette.DarkBackground) >= 4.5);
		Assert.True(AccentPalette.Contrast(new Rgb(0xBC, 0x1E, 0x47), AccentPalette.LightBackground) >= 4.5);
	}

	// ---- kept per theme ----

	[Fact]
	public void Each_theme_keeps_its_own_choice_and_a_theme_never_given_one_is_the_themes_own()
	{
		var settings = new LocalSettingsService(new KnownFolders(_root));
		Assert.Equal(AccentChoices.ThemeOwn, AccentSettings.Read(settings, "DriveIn"));

		AccentSettings.Save(settings, "DriveIn", AccentChoices.Find("Teal"));
		AccentSettings.Save(settings, "Editorial", AccentChoices.Find("Amber"));

		Assert.Equal("Teal", AccentSettings.Read(settings, "DriveIn").Id);
		Assert.Equal("Amber", AccentSettings.Read(settings, "Editorial").Id);
		Assert.Equal(AccentChoices.ThemeOwn, AccentSettings.Read(settings, "Cinematic"));
		Assert.Equal(AccentChoices.ThemeOwn, AccentSettings.Read(settings, "Classic"));
		// reading a theme with no choice wrote nothing for it
		Assert.Null(settings.ReadSettingRaw(AccentSettings.KeyFor("Cinematic")));
	}

	[Fact]
	public void The_choices_survive_a_restart_and_the_themes_own_can_be_chosen_back()
	{
		var first = new LocalSettingsService(new KnownFolders(_root));
		AccentSettings.Save(first, "DriveIn", AccentChoices.Find("Violet"));
		AccentSettings.Save(first, "Classic", AccentChoices.Find("Green"));
		AccentSettings.Save(first, "Classic", AccentChoices.ThemeOwn);

		var restarted = new LocalSettingsService(new KnownFolders(_root));
		Assert.Equal("Violet", AccentSettings.Read(restarted, "DriveIn").Id);
		Assert.Equal(AccentChoices.ThemeOwn, AccentSettings.Read(restarted, "Classic"));
		Assert.Equal("ThemeOwn", restarted.ReadSettingRaw("AccentClassic")?.GetValue<string>());
	}

	[Fact]
	public void A_saved_value_that_is_not_a_choice_reads_as_the_themes_own()
	{
		var settings = new LocalSettingsService(new KnownFolders(_root));
		settings.SaveSetting("AccentDriveIn", 42);
		settings.SaveSetting("AccentCinematic", "#FF00FF");
		Assert.Equal(AccentChoices.ThemeOwn, AccentSettings.Read(settings, "DriveIn"));
		Assert.Equal(AccentChoices.ThemeOwn, AccentSettings.Read(settings, "Cinematic"));
	}
}
