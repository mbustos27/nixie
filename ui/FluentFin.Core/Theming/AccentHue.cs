namespace FluentFin.Core.Theming;

/// <summary>
/// Nixie 1.14.2: a theme's own accent-hue decoration (Editorial's sunset rule, kickers, numbers and highlight; Drive-in's neon
/// pink; Cinematic's red) under an accent other than "Theme's own": each color goes to the chosen swatch's OKLCH hue at the SAME
/// relative luminance and its own chroma (lowered only to fit sRGB), the way <see cref="PaletteTone.Map"/> keeps luminance. So a
/// stepped gradient stays stepped (each step keeps its lightness, in accent tones), and text keeps every contrast it had (WCAG
/// contrast is luminance only): 4.5:1 stays 4.5:1. A neutral (white, black, a gray) is left as it is.
/// </summary>
public static class AccentHue
{
	/// <summary><paramref name="own"/> in <paramref name="swatch"/>'s hue, at its own luminance and chroma.</summary>
	public static Rgb Map(Rgb own, Rgb swatch)
	{
		var (_, chroma, _) = AccentPalette.Lch(own);
		if (chroma < PaletteTone.NeutralChroma)
		{
			return own;
		}

		var (_, _, hue) = AccentPalette.Lch(swatch);
		return PaletteTone.AtLuminance(own.Luminance, chroma, hue);
	}

	/// <summary>
	/// The OKLCH hue distance (0 to 180 degrees) between two hues, for the checks that no theme accent hue is left.
	/// </summary>
	public static double Distance(double a, double b)
	{
		var d = Math.Abs(a - b) % 360;
		return d > 180 ? 360 - d : d;
	}
}
