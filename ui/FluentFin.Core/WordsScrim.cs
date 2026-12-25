namespace FluentFin.Core;

/// <summary>
/// Nixie 1.23.6 (the overlap hunt's DI-2, CI-1 and ED-1): a hero's or an item page's side scrim follows its words. The scrims
/// were drawn by share of the picture's width (dark at the left, clear by 68 to 76 %), the words by a fixed width (560 to 900 px):
/// in a narrow window, and on Drive-in's screen at any width, the ends of the lines ran past the scrim onto the bare picture
/// (a title at 1.13:1 over a light one). The scrim is drawn wider by <see cref="Stretch"/>, so the point of it that holds the
/// words (<c>reach</c>, a share of its width) lies on the words' right edge. Where the words already end inside that point the
/// scrim is as it was, to the pixel.
/// <para>
/// Each reach is the furthest point measured (the gate overlap1236: an all-white picture, at 1920 and 1100 px) at which every
/// line but the title keeps 5.5:1 and the title 4:1 (4.5:1 and 3:1 with a margin of 1), so a picture is shaded no more than
/// its words need. Which line sets it differs: a hero's dim kicker, an item page's title or description.
/// </para>
/// </summary>
public static class WordsScrim
{
	/// <summary>Drive-in's screen (OutdoorScreen): its scrim is 70 % at 0.42 and clear at 0.68; about 62 % here. Set by the kicker (5.54:1 at 1100).</summary>
	public const double DriveInReach = 0.45;

	/// <summary>
	/// How much of its near-black each of the scrim's six stops has, left to right. Fixed, and in the XAML: the palette paints the
	/// stops' colors by their place (PaletteTheme), so shaping the scrim moves the stops and never adds, removes or recolors one
	/// (the final review: a rebuilt list of stops got the three drawn stops' colors back by index, and the words' edge went clear).
	/// </summary>
	public static readonly IReadOnlyList<double> DriveInAlphas = [0xE6 / 255.0, 0xB3 / 255.0, 0xA8 / 255.0, 0x5C / 255.0, 0x21 / 255.0, 0];

	/// <summary>Where the six stops lie as the XAML draws them: on the three-stop scrim's own line, so nothing changes until the words are measured.</summary>
	public static readonly IReadOnlyList<double> DriveInDrawnOffsets = [0, 0.42, 0.436, 0.546, 0.632, 0.68];

	/// <summary>
	/// Where the scrim's six stops lie for words whose right edge is at <paramref name="share"/> of the screen's width (the
	/// second review: stretched whole, its fade ran on over the wordless right part of the picture). Under the words it is what
	/// the stretched scrim was (90 % at the left, 70 % at 97 % of the words, 66 % at their end: the strengths the words were
	/// measured over); past them it eases out over <see cref="DriveInFade"/> of the screen's width in three falls, each gentler
	/// than the one before, never ending before the 68 % where it has always ended. Words that end inside
	/// <see cref="DriveInReach"/> get the scrim as drawn.
	/// </summary>
	public static IReadOnlyList<double> DriveInOffsets(double share)
	{
		if (!(share > DriveInReach) || !double.IsFinite(share))
		{
			return DriveInDrawnOffsets;
		}

		var words = Math.Min(1, share);
		var fade = Math.Max(0.68, words + DriveInFade) - words;
		return [0, words * 0.42 / DriveInHeld, words, words + (fade * 0.33), words + (fade * 0.66), words + fade];
	}

	/// <summary>
	/// The point of the drawn gradient the shaped scrim puts on the words' right edge. A little inside <see cref="DriveInReach"/>:
	/// shaped at 0.45 the kicker measured 5.46:1 at 1100 px (the stretched scrim's 5.54 at 0.45, and its 5.46 at 0.46).
	/// </summary>
	public const double DriveInHeld = 0.435;

	/// <summary>
	/// How far past the words Drive-in's scrim fades out, as a share of the screen's width. At 0.08 it read as a vertical edge
	/// just past the title (the final review's look).
	/// </summary>
	public const double DriveInFade = 0.19;

	/// <summary>
	/// Cinematic's hero (CinematicHeroSideScrimBrush): 78 % at 0.3, 62 % at 0.4; about 73 % here. Set by the kicker, which can run
	/// the words' whole width (5.62:1 at 1100; 4.83:1 at 0.36).
	/// </summary>
	public const double CinematicReach = 0.33;

	/// <summary>
	/// Cinematic's item stage, the same brush: 62 % at 0.4, 30 % at 0.52; about 51 % here. Its kicker is one short word, so the
	/// title sets it (7.06:1 at 1100); at 1920 the words end inside this point and the picture is as 1.23.5 drew it.
	/// </summary>
	public const double CinematicItemReach = 0.44;

	/// <summary>Editorial's item header (EditorialItemScrimBrush): 82 % at 0.4, 30 % at 0.7; about 65 % here. Set by the description at 1100.</summary>
	public const double EditorialItemReach = 0.50;

	/// <summary>Editorial's Home tile (EditorialHeroScrimBrush): 70 % at 0.38, clear at 0.68; about 58 % here. Set by the title (4.7:1).</summary>
	public const double EditorialHeroReach = 0.43;

	/// <summary>
	/// How many times its picture's width the scrim is drawn: 1 while the words end within <paramref name="reach"/> of the
	/// picture's width, else as much wider as puts that point on <paramref name="wordsRight"/>; never past the point where it
	/// covers the whole picture (words as wide as the picture). 1 for sizes not laid out yet.
	/// </summary>
	public static double Stretch(double wordsRight, double surfaceWidth, double reach)
	{
		if (!(surfaceWidth > 0) || !(wordsRight > 0) || !(reach > 0) || !double.IsFinite(wordsRight) || !double.IsFinite(surfaceWidth))
		{
			return 1;
		}

		var share = Math.Min(1, wordsRight / surfaceWidth);
		return Math.Max(1, share / reach);
	}
}
