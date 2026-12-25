namespace FluentFin.Core;

/// <summary>
/// Nixie 1.23.6 (the overlap hunt's DI-2, CI-1 and ED-1): a hero's or an item page's side scrim follows its words. The scrims
/// were drawn by share of the picture's width (dark at the left, clear by 68 to 76 %), the words by a fixed width (560 to 900 px):
/// in a narrow window, and on Drive-in's screen at any width, the ends of the lines ran past the scrim onto the bare picture
/// (a title at 1.13:1 over a light one). The scrim is drawn wider by <see cref="Stretch"/>, so the point of it that holds the
/// words (<c>reach</c>, a share of its width: where it is still 70 % of its near-black, which holds a line's dimmer words, the
/// kicker and the facts, at 4.5:1 over white) lies on the words' right edge. Where the words already end inside that point the
/// scrim is as it was, to the pixel.
/// </summary>
public static class WordsScrim
{
	/// <summary>Drive-in's screen (OutdoorScreen): its scrim is 70 % at 0.42 and clear at 0.68.</summary>
	public const double DriveInReach = 0.42;

	/// <summary>Cinematic's hero and item stage (CinematicHeroSideScrimBrush): 78 % at 0.3, 62 % at 0.4; about 73 % at 0.33.</summary>
	public const double CinematicReach = 0.33;

	/// <summary>Editorial's item header (EditorialItemScrimBrush): 82 % at 0.4, 30 % at 0.7; about 72 % at 0.46.</summary>
	public const double EditorialItemReach = 0.46;

	/// <summary>Editorial's Home tile (EditorialHeroScrimBrush): 70 % at 0.38, clear at 0.68.</summary>
	public const double EditorialHeroReach = 0.38;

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
