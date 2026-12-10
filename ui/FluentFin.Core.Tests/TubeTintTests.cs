using FluentFin.Core.Theming;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 brand: the logo on its warm charcoal plate, and the tube inside the app recolored to the accent (TubeTint, with
/// MiniPng's PNG and ICO reading and writing). The window's icon and About's logo are made by these; what is drawn is
/// asserted on the real assets: the N's glow takes the accent's hue, the plate stays exactly as it was.
/// </summary>
public sealed class TubeTintTests
{
	private static string Ui { get; } = FindUi();

	private static string Asset(string name) => Path.Combine(Ui, "FluentFin", "Assets", name);

	private static string FindUi()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FluentFin.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("FluentFin.sln not found above " + AppContext.BaseDirectory);
	}

	private static Rgb At(byte[] rgba, int width, int x, int y)
	{
		var o = (y * width + x) * 4;
		return new Rgb(rgba[o], rgba[o + 1], rgba[o + 2]);
	}

	private static double HueDistance(double a, double b)
	{
		var d = Math.Abs(a - b) % 360;
		return Math.Min(d, 360 - d);
	}

	// ---- the logo's files (make_icons.py) ----

	[Fact]
	public void The_tube_glows_in_Nixies_own_color_which_is_the_default_accent()
	{
		Assert.Equal(AccentChoices.Nixie.Color, TubeTint.Source);
		// the dark side uses it as it is, so the tube for the default is the shipped icon, untouched
		Assert.Equal(TubeTint.Source, TubeTint.GlowFor(AccentPalette.Build(TubeTint.Source, light: false), new Rgb(0xF9, 0x69, 0x85)));
	}

	[Theory]
	[InlineData(0x22, 0x1B, 0x17)] // the plate's top (make_icons.py's PLATE_TOP)
	[InlineData(0x17, 0x11, 0x0E)] // and its foot
	public void The_plate_is_warm_charcoal_with_too_little_color_for_the_tint_to_touch(byte r, byte g, byte b)
	{
		var (l, c, h) = AccentPalette.Lch(new Rgb(r, g, b));
		Assert.True(c < TubeTint.TintFrom, $"chroma {c:0.0000}");
		Assert.InRange(l, 0.15, 0.26);
		Assert.InRange(h, 30, 90); // warm: orange-brown, not the navy (about 260) it was
	}

	[Fact]
	public void The_256_px_logo_is_on_the_warm_plate_not_the_navy_one()
	{
		var (w, h, rgba) = MiniPng.Decode(File.ReadAllBytes(Asset("Nixie-256.png")));
		Assert.Equal((256, 256), (w, h));
		// the plate at the top middle, above the dome, and at the foot beside the stand
		foreach (var (x, y) in new[] { (128, 18), (30, 230), (226, 230) })
		{
			var c = At(rgba, w, x, y);
			Assert.True(c.R >= c.B + 4, $"({x},{y}) {c.Hex} is warm (more red than blue)");
			Assert.True(c.R < 0x40 && c.G < 0x38 && c.B < 0x30, $"({x},{y}) {c.Hex} is dark charcoal");
		}

		// the corners are see-through (the rounded plate)
		Assert.Equal(0, rgba[3]);
	}

	[Fact]
	public void Every_size_of_the_icon_has_the_warm_plate()
	{
		foreach (var (size, image) in MiniPng.ReadIco(File.ReadAllBytes(Asset("Nixie.ico"))))
		{
			var (w, h, rgba) = MiniPng.Decode(image);
			Assert.Equal((size, size), (w, h));
			// the plate's top row, in from the corner: warm, never navy
			var c = At(rgba, w, w / 2, Math.Max(1, size / 32));
			Assert.True(c.R >= c.B, $"{size} px: {c.Hex} at the top of the plate is not warm");
		}
	}

	// ---- PNG and ICO in and out ----

	[Fact]
	public void A_png_written_reads_back_the_same_pixels()
	{
		var random = new Random(7);
		var rgba = new byte[23 * 17 * 4];
		random.NextBytes(rgba);
		var png = MiniPng.Encode(23, 17, rgba);
		Assert.True(MiniPng.IsPng(png));
		var (w, h, back) = MiniPng.Decode(png);
		Assert.Equal((23, 17), (w, h));
		Assert.Equal(rgba, back);
	}

	[Fact]
	public void Every_shipped_logo_png_reads_and_writes_back_the_same_pixels()
	{
		foreach (var file in Directory.GetFiles(Path.Combine(Ui, "FluentFin", "Assets"), "Nixie-*.png"))
		{
			var (w, h, rgba) = MiniPng.Decode(File.ReadAllBytes(file));
			var (w2, h2, again) = MiniPng.Decode(MiniPng.Encode(w, h, rgba));
			Assert.Equal((w, h), (w2, h2));
			Assert.Equal(rgba, again);
		}
	}

	[Fact]
	public void The_ico_reads_and_writes_back_byte_for_byte()
	{
		var ico = File.ReadAllBytes(Asset("Nixie.ico"));
		var entries = MiniPng.ReadIco(ico);
		Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 256 }, entries.Select(e => e.Size).Order());
		Assert.Equal(ico, MiniPng.WriteIco(entries));
	}

	[Fact]
	public void What_is_not_a_png_or_an_ico_is_refused_not_misread()
	{
		Assert.Throws<NotSupportedException>(() => MiniPng.Decode([1, 2, 3]));
		Assert.Throws<NotSupportedException>(() => MiniPng.ReadIco([0, 0, 2, 0, 1, 0]));
		var ico = MiniPng.WriteIco([(16, new byte[] { 0x42, 0x4D, 0, 0 })]); // a BMP entry
		Assert.Throws<NotSupportedException>(() => TubeTint.RecolorIco(ico, new Rgb(0x12, 0xA5, 0x94)));
	}

	// ---- the recoloring ----

	[Fact]
	public void Nixies_own_color_gives_the_icon_back_unchanged()
	{
		var ico = File.ReadAllBytes(Asset("Nixie.ico"));
		Assert.Same(ico, TubeTint.RecolorIco(ico, TubeTint.Source));
		var png = File.ReadAllBytes(Asset("Nixie-32.png"));
		Assert.Same(png, TubeTint.RecolorPng(png, TubeTint.Source));
	}

	public static TheoryData<string> EveryOtherChoice()
	{
		var data = new TheoryData<string>();
		foreach (var c in AccentChoices.Swatches.Where(c => c != AccentChoices.Nixie))
		{
			data.Add(c.Id);
		}

		data.Add(AccentChoices.ThemeOwnId);
		return data;
	}

	[Theory]
	[MemberData(nameof(EveryOtherChoice))]
	public void Each_choice_lights_the_N_in_its_hue_and_leaves_the_plate_exactly_as_it_was(string id)
	{
		// the glow for a choice: its dark fill, or the theme's own dark accent (Glass.xaml's #F96985)
		var choice = AccentChoices.Find(id);
		var glow = TubeTint.GlowFor(choice.Color is { } c ? AccentPalette.Build(c, light: false) : null, new Rgb(0xF9, 0x69, 0x85));
		var wantHue = AccentPalette.Lch(glow).H;
		var ico = File.ReadAllBytes(Asset("Nixie.ico"));
		var before = MiniPng.ReadIco(ico);
		var after = MiniPng.ReadIco(TubeTint.RecolorIco(ico, glow));
		Assert.Equal(before.Select(e => e.Size), after.Select(e => e.Size));
		foreach (var ((size, src), (_, dst)) in before.Zip(after))
		{
			var (w, h, a) = MiniPng.Decode(src);
			var (w2, h2, b) = MiniPng.Decode(dst);
			Assert.Equal((w, h), (w2, h2));
			var lit = 0;
			for (var i = 0; i < a.Length; i += 4)
			{
				Assert.Equal(a[i + 3], b[i + 3]); // the shape and its see-through corners stay
				var was = new Rgb(a[i], a[i + 1], a[i + 2]);
				var now = new Rgb(b[i], b[i + 1], b[i + 2]);
				var (_, chroma, _) = AccentPalette.Lch(was);
				if (chroma <= TubeTint.TintFrom || a[i + 3] == 0)
				{
					Assert.True(was == now || a[i + 3] == 0, $"{id} {size} px: the plate's {was.Hex} became {now.Hex}");
					continue;
				}

				if (chroma >= 0.1 && a[i + 3] == 255)
				{
					// the N and its bright glow: now in the choice's hue
					var (_, nowChroma, nowHue) = AccentPalette.Lch(now);
					Assert.True(nowChroma < 0.03 || HueDistance(nowHue, wantHue) < 12, $"{id} {size} px: {was.Hex} became {now.Hex}, hue {nowHue:0} (want {wantHue:0})");
					lit++;
				}
			}

			Assert.True(lit >= Math.Max(4, size / 4), $"{id} {size} px: only {lit} lit pixels");
		}
	}

	[Fact]
	public void A_see_through_pixel_is_left_alone_and_one_color_gives_one_answer()
	{
		byte[] rgba = [0xFF, 0x80, 0x1C, 0, 0xFF, 0x80, 0x1C, 255, 0xFF, 0x80, 0x1C, 128];
		TubeTint.Recolor(rgba, new Rgb(0x3E, 0x63, 0xDD));
		Assert.Equal(new byte[] { 0xFF, 0x80, 0x1C, 0 }, rgba[..4]);
		Assert.Equal(rgba[4..7], rgba[8..11]);
		Assert.Equal(128, rgba[11]);
		Assert.NotEqual(new byte[] { 0xFF, 0x80, 0x1C }, rgba[4..7]);
	}

	[Fact]
	public void The_kept_icons_name_says_its_color_its_source_and_the_recolorings_version()
	{
		var ico = File.ReadAllBytes(Asset("Nixie.ico"));
		var teal = TubeTint.CacheName(new Rgb(0x12, 0xA5, 0x94), ico);
		Assert.Matches(@"^Nixie-12A594-[0-9a-f]{12}-t1\.ico$", teal);
		Assert.NotEqual(teal, TubeTint.CacheName(new Rgb(0x3E, 0x63, 0xDD), ico));
		// a new logo makes new files: the old ones are never shown for it
		Assert.NotEqual(teal, TubeTint.CacheName(new Rgb(0x12, 0xA5, 0x94), [.. ico, 0]));
		Assert.Equal("Nixie-RRGGBB".Length, teal.IndexOf('-', "Nixie-".Length));
	}

	// ---- the wordmark ----

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void The_wordmark_with_the_themes_own_is_the_look_it_always_had(bool light)
	{
		Assert.Equal(light ? new Rgb(0xBC, 0x1E, 0x47) : new Rgb(0xFF, 0xC4, 0xA6), WordmarkColors.Text(null, light));
		var glows = WordmarkColors.Glows(null, light);
		Assert.Equal(light
			? [(new Rgb(0xBC, 0x1E, 0x47), 5f, 0.22f)]
			: new[] { (new Rgb(0xF9, 0x69, 0x85), 5f, 0.8f), (new Rgb(0xFF, 0x7A, 0x50), 16f, 0.42f) }, glows);
	}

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
	public void The_wordmark_reads_in_every_swatch_and_glows_in_its_hue(string id, bool light)
	{
		var p = AccentPalette.Build(AccentChoices.Find(id).Color!.Value, light);
		var text = WordmarkColors.Text(p, light);
		Assert.True(AccentPalette.Contrast(text, p.Background) >= 4.5, $"{id}: the letters {text.Hex} {AccentPalette.Contrast(text, p.Background):0.00}:1");
		var (_, c, h) = AccentPalette.Lch(text);
		Assert.True(c < 0.03 || HueDistance(h, AccentPalette.Lch(p.Fill).H) < 12, $"{id}: the letters {text.Hex} keep the hue");
		Assert.All(WordmarkColors.Glows(p, light), g => Assert.Equal(light ? p.Text : p.Fill, g.Color));
	}

	[Fact]
	public void Nixies_wordmark_on_dark_is_the_pale_warm_core_it_had()
	{
		// the default looks like the old wordmark's core (#FFC4A6) with an orange glow: the same family, now from the logo
		var text = WordmarkColors.Text(AccentPalette.Build(TubeTint.Source, light: false), light: false);
		var (l, c, h) = AccentPalette.Lch(text);
		var (l0, _, h0) = AccentPalette.Lch(WordmarkColors.OwnCoreDark);
		Assert.InRange(l, l0 - 0.02, l0 + 0.02);
		Assert.True(HueDistance(h, h0) < 12, $"{text.Hex}: hue {h:0} vs {h0:0}");
		Assert.InRange(c, 0.04, 0.08);
	}
}
