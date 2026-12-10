namespace FluentFin.Core.Theming;

/// <summary>
/// Nixie 1.13 brand (the owner's "3 plus 4", 2026-12-09, part 4): the nixie tube inside the app glows in the accent the user
/// picked: the window's icon (and so the taskbar button while Nixie runs), About's logo. The logo's files are drawn in the
/// tube's own glow, <see cref="Source"/> (make_icons.py's ORANGE, Nixie's default accent), on a warm charcoal plate that holds
/// almost no color. Recoloring is a glow mask plus the color, read off the picture itself:
/// <list type="bullet">
/// <item>the mask is each pixel's OKLCH chroma: under <see cref="TintFrom"/> (the plate, the black stand, the glass's white
/// rim) a pixel stays as it is; from <see cref="TintFull"/> up (the N, its glow, the glass it lights) it is wholly the
/// glow's, and between the two it is mixed in OKLab, so the glow's soft edge stays soft;</item>
/// <item>the color: the glow's pixels take the target's hue, their chroma scaled by the target's over the source's, and their
/// lightness moved by half the difference of the two (a deep blue glows a little dimmer than the orange, an amber a little
/// brighter), chroma lowered where the result leaves sRGB.</item>
/// </list>
/// Recoloring to <see cref="Source"/> itself gives the picture back unchanged. The target is the accent's dark-side fill
/// (<see cref="GlowFor"/>): the plate is always dark, whatever the app's theme.
/// </summary>
public static class TubeTint
{
	/// <summary>The tube's glow as the logo's files are drawn (tools/icons/make_icons.py's ORANGE), Nixie's default accent.</summary>
	public static Rgb Source { get; } = new(0xFF, 0x80, 0x1C);

	/// <summary>Under this OKLCH chroma a pixel keeps its color (make_icons.py's TINT_FROM: the plate is below it).</summary>
	public const double TintFrom = 0.014;

	/// <summary>From this chroma up a pixel is wholly the glow's.</summary>
	public const double TintFull = 0.045;

	/// <summary>The share of the lightness difference between the target and the source that a glow pixel takes.</summary>
	public const double LightnessShare = 0.5;

	/// <summary>
	/// What the tube glows in for an accent: the dark side's fill of its palette (<paramref name="dark"/>), or, for the theme's
	/// own, the theme's own dark accent (<paramref name="themeOwnDark"/>).
	/// </summary>
	public static Rgb GlowFor(AccentPalette? dark, Rgb themeOwnDark) => dark?.Fill ?? themeOwnDark;

	/// <summary>One pixel recolored from <see cref="Source"/>'s glow to <paramref name="target"/>'s (alpha is the caller's).</summary>
	public static Rgb Pixel(Rgb pixel, Rgb target) => Pixel(pixel, Shift.To(target));

	private static Rgb Pixel(Rgb pixel, in Shift shift)
	{
		var (l, c, _) = AccentPalette.Lch(pixel);
		if (c <= TintFrom)
		{
			return pixel;
		}

		var w = Smooth((c - TintFrom) / (TintFull - TintFrom));
		var glow = OkLab.ToRgb(Math.Clamp(l + shift.DeltaL * w, 0, 0.99), c * shift.ChromaScale, shift.Hue);
		return w >= 1 ? glow : OkLab.Mix(pixel, glow, w);
	}

	private static double Smooth(double t)
	{
		t = Math.Clamp(t, 0, 1);
		return t * t * (3 - 2 * t);
	}

	private readonly record struct Shift(double Hue, double ChromaScale, double DeltaL)
	{
		public static Shift To(Rgb target)
		{
			var (sl, sc, _) = AccentPalette.Lch(Source);
			var (tl, tc, th) = AccentPalette.Lch(target);
			return new Shift(th, tc / sc, (tl - sl) * LightnessShare);
		}
	}

	/// <summary>
	/// Straight RGBA pixels recolored in place (fully transparent ones left), each distinct color worked out once. Nothing
	/// changes for <see cref="Source"/>.
	/// </summary>
	public static void Recolor(byte[] rgba, Rgb target)
	{
		if (target == Source)
		{
			return;
		}

		var shift = Shift.To(target);
		var done = new Dictionary<int, Rgb>();
		for (var i = 0; i + 3 < rgba.Length; i += 4)
		{
			if (rgba[i + 3] == 0)
			{
				continue;
			}

			var key = (rgba[i] << 16) | (rgba[i + 1] << 8) | rgba[i + 2];
			if (!done.TryGetValue(key, out var to))
			{
				to = Pixel(new Rgb(rgba[i], rgba[i + 1], rgba[i + 2]), shift);
				done.Add(key, to);
			}

			rgba[i] = to.R;
			rgba[i + 1] = to.G;
			rgba[i + 2] = to.B;
		}
	}

	/// <summary>A PNG of the tube (one of Assets\Nixie-*.png) glowing in <paramref name="target"/>; the same bytes for <see cref="Source"/>.</summary>
	public static byte[] RecolorPng(byte[] png, Rgb target)
	{
		if (target == Source)
		{
			return png;
		}

		var (w, h, rgba) = MiniPng.Decode(png);
		Recolor(rgba, target);
		return MiniPng.Encode(w, h, rgba);
	}

	/// <summary>Nixie.ico with every entry glowing in <paramref name="target"/>; the same bytes for <see cref="Source"/>.</summary>
	public static byte[] RecolorIco(byte[] ico, Rgb target)
	{
		if (target == Source)
		{
			return ico;
		}

		var entries = MiniPng.ReadIco(ico);
		var recolored = new List<(int, byte[])>(entries.Count);
		foreach (var (size, image) in entries)
		{
			if (!MiniPng.IsPng(image))
			{
				throw new NotSupportedException($"the {size} px entry is not a PNG");
			}

			recolored.Add((size, RecolorPng(image, target)));
		}

		return MiniPng.WriteIco(recolored);
	}

	/// <summary>
	/// The file name a recolored icon is kept under in Nixie's own data folder: the glow's color, the source icon's own
	/// fingerprint (a new logo makes new files) and this recoloring's version.
	/// </summary>
	public static string CacheName(Rgb target, byte[] sourceIco) =>
		$"Nixie-{target.Hex.TrimStart('#')}-{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(sourceIco))[..12]}-{Version}.ico";

	/// <summary>The recoloring's version, in <see cref="CacheName"/>: raise it when <see cref="Pixel"/> changes.</summary>
	public const string Version = "t1";
}

/// <summary>
/// Nixie 1.13 brand: the wordmark's tube (AppWordmark: the title bar's "Nixie", the sign-in's lit NIXIE) in the accent shown.
/// The theme's own (a null palette) is the look it always had: a pale warm core with a hot-pink glow and a wide nixie-orange
/// halo on dark, crimson with one faint crimson glow on light. A swatch, Nixie's own included: on dark the core is the
/// swatch's hue at a pale lightness (what a lit tube's core is) with both glows in the swatch's dark fill; on light the letters
/// are the swatch's light-side accent text color (4.5:1 on the pale glass), with one faint glow of it.
/// </summary>
public static class WordmarkColors
{
	public static readonly Rgb OwnCoreDark = new(0xFF, 0xC4, 0xA6);
	public static readonly Rgb OwnLight = new(0xBC, 0x1E, 0x47);
	public static readonly Rgb OwnPink = new(0xF9, 0x69, 0x85);
	public static readonly Rgb OwnHalo = new(0xFF, 0x7A, 0x50);

	/// <summary>The core's OKLCH lightness on dark (the theme's own #FFC4A6 is 0.87).</summary>
	public const double CoreLightness = 0.87;

	/// <summary>The letters' color.</summary>
	public static Rgb Text(AccentPalette? palette, bool light)
	{
		if (palette is null)
		{
			return light ? OwnLight : OwnCoreDark;
		}

		if (light)
		{
			return palette.Text;
		}

		var (_, c, h) = AccentPalette.Lch(palette.Fill);
		return OkLab.ToRgb(CoreLightness, Math.Min(0.075, c * 0.5), h);
	}

	/// <summary>The glows, close in and wide: (color, blur, opacity), dimmer on the light theme.</summary>
	public static (Rgb Color, float Blur, float Opacity)[] Glows(AccentPalette? palette, bool light)
	{
		if (palette is null)
		{
			return light ? [(OwnLight, 5f, 0.22f)] : [(OwnPink, 5f, 0.8f), (OwnHalo, 16f, 0.42f)];
		}

		return light ? [(palette.Text, 5f, 0.22f)] : [(palette.Fill, 5f, 0.8f), (palette.Fill, 16f, 0.42f)];
	}
}
