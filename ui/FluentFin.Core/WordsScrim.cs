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
