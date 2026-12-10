namespace FluentFin.Core.Theming;

/// <summary>
/// 1.13: the colors one accent swatch (<see cref="AccentChoices"/>) gives a theme, for its dark or its light side: Windows'
/// accent ramp (<see cref="Base"/>, <see cref="Light1"/> to <see cref="Light3"/>, <see cref="Dark1"/> to <see cref="Dark3"/>,
/// which WinUI's own controls read: dark fills with Light2 under black text and writes accent text in Light3; light fills with
/// Dark1 under white text and writes in Dark2 and Dark3) and Nixie's roles, laid on the ramp as the theme's own accent is:
/// <list type="bullet">
/// <item><see cref="Fill"/>: Play, the seek bar, Primary buttons, the picked tab's line, a toggle's rim, progress (Light2 on
/// the dark side, Dark1 on the light side);</item>
/// <item><see cref="OnFill"/>: text and icons on <see cref="Fill"/>, black or white, whichever reaches
/// <see cref="TextContrast"/>;</item>
/// <item><see cref="Text"/>: accent text and icons on the theme's background (Light3; on the light side <see cref="Fill"/>);</item>
/// <item><see cref="OnImage"/>: the accent on artwork, on a progress bar's dark track (the dark side's <see cref="Text"/>, on both
/// sides, as the theme's own light pink is), with <see cref="OnOnImage"/> on it;</item>
/// <item><see cref="Selection"/>: selected text's highlight, under WinUI's white text (WinUI gives it the ramp's base step,
/// the swatch itself, which is kept exact where it is only a fill).</item>
/// </list>
/// Always readable: the swatch is kept as it is where it already passes, and otherwise only its OKLCH lightness moves (hue and
/// chroma stay, chroma lowered only to stay in sRGB): accent text is lightened (dark side) or darkened (light side) until it has
/// <see cref="TextContrast"/> on the theme's background, and a fill until it has <see cref="FillContrast"/> (dark side; the
/// light side's fill is its text color, so it has 4.5:1). The light side is the hard case for bright swatches: amber on the
/// pale glass becomes a deep amber (AccentPaletteTests). High contrast never uses any of this: it keeps the system colors.
/// </summary>
public sealed class AccentPalette
{
	/// <summary>Accent text and icons on the theme's background, and text on an accent fill (WCAG 1.4.3).</summary>
	public const double TextContrast = 4.5;

	/// <summary>An accent fill (a bar, a rim, a button's shape) against the theme's background (WCAG 1.4.11).</summary>
	public const double FillContrast = 3;

	/// <summary>The OKLCH lightness between two steps of the ramp.</summary>
	public const double Step = 0.08;

	/// <summary>
	/// The brightest background the dark side puts accent on (relative luminance): the dark glass over the brightest backdrop
	/// its scrim allows (<see cref="NixiePalette.BackdropCeiling"/>), or the lightest opaque surface, whichever is brighter.
	/// </summary>
	public static double DarkBackground { get; } = Worst(NixiePalette.Build(NixiePalette.DefaultHue), light: false);

	/// <summary>
	/// The darkest background the light side puts accent on: the pale glass over the darkest backdrop its scrim allows
	/// (<see cref="NixiePalette.LightBackdropFloor"/>), or the darkest opaque light surface (Editorial's panel), whichever is darker.
	/// </summary>
	public static double LightBackground { get; } = Math.Min(Worst(NixiePalette.Build(NixiePalette.DefaultHue, light: true), light: true), new Rgb(0xFC, 0xE8, 0xE4).Luminance);

	/// <summary>A progress bar's track on artwork (Black65O over the brightest poster, white): what <see cref="OnImage"/> sits on.</summary>
	public static double ImageTrack { get; } = new Rgb(0x59, 0x59, 0x59).Luminance;

	public static readonly Rgb Black = new(0, 0, 0);
	public static readonly Rgb White = new(0xFF, 0xFF, 0xFF);

	private AccentPalette()
	{
	}

	/// <summary>The swatch picked.</summary>
	public Rgb Swatch { get; private init; }

	/// <summary>Whether this is the light side's palette.</summary>
	public bool Light { get; private init; }

	public Rgb Base { get; private init; }
	public Rgb Light1 { get; private init; }
	public Rgb Light2 { get; private init; }
	public Rgb Light3 { get; private init; }
	public Rgb Dark1 { get; private init; }
	public Rgb Dark2 { get; private init; }
	public Rgb Dark3 { get; private init; }

	public Rgb Fill { get; private init; }
	public Rgb OnFill { get; private init; }
	public Rgb Text { get; private init; }
	public Rgb OnImage { get; private init; }
	public Rgb OnOnImage { get; private init; }

	/// <summary>
	/// Selected text's highlight (WinUI's TextControlSelectionHighlightColor), on both sides: the swatch darkened until the white
	/// text WinUI draws on it has <see cref="TextContrast"/> (white on amber was 1.8:1, on orange 3.0, on teal 3.1: the review).
	/// </summary>
	public Rgb Selection { get; private init; }

	/// <summary>The background this side's contrast is checked against (relative luminance).</summary>
	public double Background { get; private init; }

	/// <summary>The palette of <paramref name="swatch"/> for the light or the dark side.</summary>
	public static AccentPalette Build(Rgb swatch, bool light) => Build(swatch, light, DarkBackground, LightBackground);

	/// <summary>
	/// 1.14: the palette of <paramref name="swatch"/> checked against the backgrounds a theme's palette gives
	/// (<see cref="ThemePalette.AccentBackground"/>; for the theme's own palette exactly <see cref="DarkBackground"/> and
	/// <see cref="LightBackground"/>, so this is <see cref="Build(Rgb, bool)"/>).
	/// </summary>
	public static AccentPalette Build(Rgb swatch, bool light, double darkBackground, double lightBackground)
	{
		var (l0, c0, h0) = Lch(swatch);

		// the dark side: the fill lightened to 3:1 on the dark glass, the text to 4.5:1, at least a step above the fill
		var darkFill = Toward(swatch, lighter: true, c => Contrast(c, darkBackground) >= FillContrast);
		var darkText = Toward(At(Lch(darkFill).L + Step, c0, h0), lighter: true, c => Contrast(c, darkBackground) >= TextContrast);
		// on artwork: the dark side's text color, on both sides, lightened until it also stands out from its track
		var onImage = Toward(darkText, lighter: true, c => Contrast(c, ImageTrack) >= FillContrast);
		var selection = Toward(swatch, lighter: false, c => Contrast(White, c) >= TextContrast);
		if (!light)
		{
			var fillL = Lch(darkFill).L;
			return new AccentPalette
			{
				Swatch = swatch,
				Light = false,
				Background = darkBackground,
				Base = swatch,
				Light1 = Between(swatch, darkFill, l0, fillL, c0, h0),
				Light2 = darkFill,
				Light3 = darkText,
				Dark1 = At(l0 - Step, c0, h0),
				Dark2 = At(l0 - 2 * Step, c0, h0),
				Dark3 = At(l0 - 3 * Step, c0, h0),
				Fill = darkFill,
				OnFill = BlackOrWhite(darkFill),
				Text = darkText,
				OnImage = onImage,
				OnOnImage = BlackOrWhite(onImage),
				Selection = selection,
			};
		}

		// the light side: the fill is the text color, darkened to 4.5:1 on the pale glass (white on it then passes too)
		var lightFill = Toward(swatch, lighter: false, c => Contrast(c, lightBackground) >= TextContrast);
		var d1 = Lch(lightFill).L;
		return new AccentPalette
		{
			Swatch = swatch,
			Light = true,
			Background = lightBackground,
			Base = swatch,
			Light1 = At(l0 + Step, c0, h0),
			Light2 = At(l0 + 2 * Step, c0, h0),
			Light3 = At(l0 + 3 * Step, c0, h0),
			Dark1 = lightFill,
			Dark2 = At(d1 - Step, c0, h0),
			Dark3 = At(d1 - 2 * Step, c0, h0),
			Fill = lightFill,
			OnFill = BlackOrWhite(lightFill),
			Text = lightFill,
			OnImage = onImage,
			OnOnImage = BlackOrWhite(onImage),
			Selection = selection,
		};
	}

	/// <summary>WCAG contrast of a color on a background of relative luminance <paramref name="background"/>.</summary>
	public static double Contrast(Rgb color, double background) => OkLab.Contrast(color.Luminance, background);

	/// <summary>WCAG contrast of two colors.</summary>
	public static double Contrast(Rgb a, Rgb b) => OkLab.Contrast(a.Luminance, b.Luminance);

	/// <summary>Black or white, whichever has more contrast on <paramref name="fill"/> (one of them always has 4.58:1 or more).</summary>
	public static Rgb BlackOrWhite(Rgb fill) => Contrast(Black, fill) >= Contrast(White, fill) ? Black : White;

	/// <summary>A color's OKLCH lightness, chroma and hue.</summary>
	public static (double L, double C, double H) Lch(Rgb c) =>
		OkLab.FromLinear(BlurHash.SrgbToLinear(c.R), BlurHash.SrgbToLinear(c.G), BlurHash.SrgbToLinear(c.B));

	// the color at lightness l (clamped to 0.02..0.98) with the swatch's chroma and hue
	private static Rgb At(double l, double c, double h) => OkLab.ToRgb(Math.Clamp(l, 0.02, 0.98), c, h);

	// Light1: between the swatch and the dark side's fill (the swatch itself when the fill is the swatch)
	private static Rgb Between(Rgb swatch, Rgb fill, double l0, double fillL, double c, double h) =>
		fill == swatch ? swatch : OkLab.ToRgb((l0 + fillL) / 2, c, h);

	/// <summary>
	/// <paramref name="start"/> as it is when it passes <paramref name="ok"/>; otherwise its OKLCH lightness moved in steps of 0.005
	/// (lighter or darker; hue and chroma kept) until it does, or until it reaches the end of the scale.
	/// </summary>
	private static Rgb Toward(Rgb start, bool lighter, Func<Rgb, bool> ok)
	{
		if (ok(start))
		{
			return start;
		}

		var (l, c, h) = Lch(start);
		var color = start;
		for (var i = 0; i < 400; i++)
		{
			l = Math.Clamp(l + (lighter ? 0.005 : -0.005), 0, 1);
			color = OkLab.ToRgb(l, c, h);
			if (ok(color) || l is <= 0 or >= 1)
			{
				break;
			}
		}

		return color;
	}

	// the worst background a side puts accent on: the glass over the backdrop's extreme, its opaque container, its page ground
	private static double Worst(NixiePalette p, bool light)
	{
		var glass = OkLab.CompositeLuminance(p.GlassTint, p.TintAlpha, light ? NixiePalette.LightBackdropFloor : NixiePalette.BackdropCeiling);
		double[] surfaces = [glass, p.ContainerHigh.Luminance, p.Background.Luminance];
		return light ? surfaces.Min() : surfaces.Max();
	}
}
