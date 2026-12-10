namespace FluentFin.Services;

/// <summary>
/// Nixie 1.14.4 (rule 10, detailed logging): what the window drew while a big library loaded, counted on the window's thread: the grid's
/// rows prepared and cleared, the posters made and filled with a title, the pictures asked and filled. A library page's lines say how many
/// of each came since the lines before (<c>[perf] library drawn</c>), so a hold after a page names its cost. Counts only, never a title.
/// </summary>
internal static class DrawCounters
{
	public static int RowsPrepared;
	public static int RowsCleared;
	public static int PostersMade;
	public static int PostersApplied;
	public static int PicturesAsked;
	public static int PicturesFilled;
	public static long PictureBytes;

	/// <summary>The counts now, to take from the next.</summary>
	public static (int Prepared, int Cleared, int Made, int Applied, int Asked, int Filled, long Bytes) Now() =>
		(RowsPrepared, RowsCleared, PostersMade, PostersApplied, Volatile.Read(ref PicturesAsked), Volatile.Read(ref PicturesFilled), Interlocked.Read(ref PictureBytes));
}
