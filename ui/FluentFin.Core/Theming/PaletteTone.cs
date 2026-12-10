namespace FluentFin.Core.Theming;

/// <summary>
/// Nixie 1.14: how a palette (<see cref="ThemePalette"/>) recolors a theme. A theme's own colors (its grounds, surfaces, glass,
/// borders, scrims and the neutral text on them) each go to <see cref="Hue"/>, with their chroma scaled by
/// <see cref="ChromaScale"/> (at most <see cref="ChromaMax"/>), at the SAME relative luminance they had: so every contrast
/// between two of them, and between one of them and anything a palette leaves alone (the accent, the decoration, pictures),
/// is what it was. Only then do the lifts move the luminance: <see cref="DarkLift"/> for the dark colors (a ground, a panel;
/// negative is darker, down to pure black), <see cref="LightLift"/> for the light ones (a pale ground; positive is lighter).
/// Text is neither, so it keeps its luminance. A neutral (white or black at any alpha: a light edge, a shade) is left alone.
/// </summary>
/// <param name="Hue">The OKLCH hue every recolored color takes, in degrees.</param>
/// <param name="ChromaScale">The color's own OKLCH chroma is multiplied by this (0: gray).</param>
/// <param name="ChromaMax">And held at most at this.</param>
/// <param name="DarkLift">Added to the relative luminance of dark colors (in full up to <see cref="DarkFull"/>, none from <see cref="DarkNone"/>).</param>
/// <param name="LightLift">Added to the relative luminance of light colors (in full from <see cref="LightFull"/>, none up to <see cref="LightNone"/>).</param>
/// <param name="PaleHue">
/// On the light side only, the hue of its pale colors (luminance <see cref="PaleFrom"/> or more: the grounds and panels of the light
/// theme), so a palette whose hue is the light theme's own (Diner's red-brown against the theme's peach) has a light version of
/// its own (Diner's cream); null: <see cref="Hue"/>. Text and the dark parts of the light side keep <see cref="Hue"/>.
/// </param>
/// <param name="PaleChroma">On the light side, the least chroma of its pale colors (held under the gamut, as every chroma).</param>
public readonly record struct PaletteTone(double Hue, double ChromaScale, double ChromaMax, double DarkLift = 0, double LightLift = 0, double? PaleHue = null, double PaleChroma = 0)
{
	/// <summary>Below this OKLCH chroma a color is a neutral (white, black, a gray): no palette recolors it.</summary>
	public const double NeutralChroma = 0.004;

	/// <summary>A dark color up to this luminance takes the whole <see cref="DarkLift"/> (the grounds, panels and tiles are under 0.03).</summary>
	public const double DarkFull = 0.03;

	/// <summary>From this luminance on, a color takes none of <see cref="DarkLift"/> (the dimmest text is about 0.3).</summary>
	public const double DarkNone = 0.12;

	/// <summary>A light color from this luminance on takes the whole <see cref="LightLift"/> (the pale grounds are over 0.8).</summary>
	public const double LightFull = 0.80;

	/// <summary>Up to this luminance a color takes none of <see cref="LightLift"/>.</summary>
	public const double LightNone = 0.60;

	/// <summary>From this luminance on, a color of the light side takes <see cref="PaleHue"/> and <see cref="PaleChroma"/>.</summary>
	public const double PaleFrom = 0.70;

	/// <summary><paramref name="color"/> in this tone on a side (a neutral as it is).</summary>
	public Rgb Map(Rgb color, bool light)
	{
		var (_, chroma, _) = AccentPalette.Lch(color);
		if (chroma < NeutralChroma)
		{
			return color;
		}

		var y = color.Luminance;
		var target = Math.Clamp(y + DarkLift * DarkWeight(y) + LightLift * LightWeight(y), 0, 1);
		var (c, h) = (Math.Min(chroma * ChromaScale, ChromaMax), Hue);
		if (light && y >= PaleFrom)
		{
			(c, h) = (Math.Max(c, PaleChroma), PaleHue ?? Hue);
		}

		return AtLuminance(target, c, h);
	}

	/// <summary>How much of <see cref="DarkLift"/> a color of luminance <paramref name="y"/> takes (1 to 0).</summary>
	public static double DarkWeight(double y) => y <= DarkFull ? 1 : y >= DarkNone ? 0 : (DarkNone - y) / (DarkNone - DarkFull);

	/// <summary>How much of <see cref="LightLift"/> a color of luminance <paramref name="y"/> takes (0 to 1).</summary>
	public static double LightWeight(double y) => y >= LightFull ? 1 : y <= LightNone ? 0 : (y - LightNone) / (LightFull - LightNone);

	/// <summary>
	/// The sRGB color of OKLCH <paramref name="chroma"/> and <paramref name="hue"/> (chroma lowered to fit the gamut) whose relative
	/// luminance is nearest <paramref name="target"/>: black at 0, white at 1.
	/// </summary>
	public static Rgb AtLuminance(double target, double chroma, double hue)
	{
		if (target <= 0)
		{
			return new Rgb(0, 0, 0);
		}

		if (target >= 1)
		{
			return new Rgb(0xFF, 0xFF, 0xFF);
		}

		double lo = 0, hi = 1;
		for (var i = 0; i < 40; i++)
		{
			var mid = (lo + hi) / 2;
			if (OkLab.ToRgb(mid, chroma, hue).Luminance < target)
			{
				lo = mid;
			}
			else
			{
				hi = mid;
			}
		}

		var below = OkLab.ToRgb(lo, chroma, hue);
		var above = OkLab.ToRgb(hi, chroma, hue);
		return Math.Abs(below.Luminance - target) <= Math.Abs(above.Luminance - target) ? below : above;
	}
}
