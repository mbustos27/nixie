namespace FluentFin.Core;

/// <summary>
/// Nixie 1.23.7: Editorial's Home tile shades its words and no more of the picture than that. Since 1.23.6 the tile's side scrim
/// is drawn wider so its holding point lies on the words' right edge (<see cref="WordsScrim.Stretch"/>); stretched whole, its
/// fade past the words was stretched too, and in a window about 1100 px wide it ran on to the tile's right edge over the part of
/// the picture that has no words. Under the words the scrim stays exactly as it was (what the words were measured over); the
/// part of it past the words is drawn narrower (<see cref="TailScale"/>), so it is clear <see cref="Fade"/> of the tile's width
/// past them. The same brush draws both parts, so the palette, the light theme and high contrast are as they were.
/// </summary>
public static class EditorialHeroShade
{
	/// <summary>Where EditorialHeroScrimBrush is clear, as a share of its width (its last stop).</summary>
	public const double ClearAt = 0.68;

	/// <summary>How far past the words the shade fades out, as a share of the tile's width (Drive-in's screen fades over as much).</summary>
	public const double Fade = 0.19;

	/// <summary>
	/// How much narrower the scrim's part past the words is drawn (1: as it is), for words whose right edge is at
	/// <paramref name="wordsRight"/> on a tile <paramref name="surfaceWidth"/> wide whose scrim is drawn
	/// <paramref name="scrimWidth"/> wide. The shade then ends <see cref="Fade"/> of the tile past the words, and never before the
	/// <see cref="ClearAt"/> of the tile where it has always ended; never wider than stretched. 1 for a scrim that is not
	/// stretched and for sizes not laid out.
	/// </summary>
	public static double TailScale(double wordsRight, double surfaceWidth, double scrimWidth)
	{
		if (!(surfaceWidth > 0) || !(wordsRight > 0) || !(scrimWidth > surfaceWidth) || !double.IsFinite(wordsRight) || !double.IsFinite(scrimWidth))
		{
			return 1;
		}

		var tail = (ClearAt * scrimWidth) - wordsRight; // the fade past the words, as stretched
		if (!(tail > 0))
		{
			return 1;
		}

		var end = Math.Max(ClearAt * surfaceWidth, wordsRight + (Fade * surfaceWidth));
		return Math.Clamp((end - wordsRight) / tail, 0, 1);
	}
}
