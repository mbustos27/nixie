namespace FluentFin.Core.Mpv;

/// <summary>One chapter bulb on the seek bar (Nixie 1.18, Drive-in): where it sits and whether the film has passed it.</summary>
/// <param name="Fraction">Where the chapter starts, 0 to 1 of the bar (never 0 or 1 itself).</param>
/// <param name="Lit">The position is at or past the chapter's start.</param>
/// <param name="Name">The chapter's name, for the tooltip.</param>
public sealed record ChapterBulb(double Fraction, bool Lit, string Name);

/// <summary>
/// Nixie 1.18: the chapter bulbs on Drive-in's seek tube and the rule for Editorial's paused chapter column. Pure layout, so the
/// edge data (none, one, 10,000 chapters, a chapter past the end, an unknown duration, two chapters a few pixels apart) is tested
/// without a window.
/// </summary>
public static class ChapterBulbs
{
	/// <summary>The least gap between two bulbs, in pixels; closer ones are one bulb (the first stays).</summary>
	public const double MinGap = 10;

	/// <summary>The most bulbs drawn, whatever the width.</summary>
	public const int MostBulbs = 120;

	/// <summary>
	/// The bulbs for a bar <paramref name="width"/> pixels wide. A chapter at the very start (the bar's own end) or at or after the
	/// end draws none; with no duration or no width, no bulbs.
	/// </summary>
	public static IReadOnlyList<ChapterBulb> Layout(IReadOnlyList<PlayerChapter> chapters, long durationTicks, long positionTicks, double width)
	{
		if (chapters.Count == 0 || durationTicks <= 0 || !(width > 0))
		{
			return [];
		}

		var bulbs = new List<ChapterBulb>();
		var lastX = double.NegativeInfinity;
		foreach (var chapter in chapters.OrderBy(c => c.StartTicks))
		{
			if (chapter.StartTicks <= 0 || chapter.StartTicks >= durationTicks)
			{
				continue;
			}

			var fraction = (double)chapter.StartTicks / durationTicks;
			var x = fraction * width;
			if (x - lastX < MinGap || x < MinGap / 2 || width - x < MinGap / 2)
			{
				continue;
			}

			lastX = x;
			bulbs.Add(new ChapterBulb(fraction, chapter.StartTicks <= positionTicks, chapter.Name));
			if (bulbs.Count >= MostBulbs)
			{
				break;
			}
		}

		return bulbs;
	}

	/// <summary>
	/// Whether Editorial's paused chapter column shows: the player is paused, its bars are up (a menu or panel open holds them,
	/// the column stays), the item has chapters, and the window is wide enough to leave the video most of the width.
	/// </summary>
	public static bool ColumnShows(bool paused, bool controlsVisible, int chapterCount, double windowWidth) =>
		paused && controlsVisible && chapterCount > 0 && windowWidth >= ColumnMinWindow;

	/// <summary>The narrowest window that shows the column (it is 320 wide; the video keeps at least 480).</summary>
	public const double ColumnMinWindow = 800;

	/// <summary>The column's tallest: the player's height less the room the bars need above (112) and below (176); at least 160, the list scrolling past it.</summary>
	public static double ColumnMaxHeight(double playerHeight) => Math.Max(160, playerHeight - 288);

	/// <summary>The column's width.</summary>
	public const double ColumnWidth = 320;

	/// <summary>What the column's rows were built from: the starts and the names (the same starts with other names are other rows).</summary>
	public static string ColumnKey(IReadOnlyList<PlayerChapter> chapters) => string.Join('|', chapters.Select(c => $"{c.StartTicks}:{c.Name}"));

	/// <summary>The index of the chapter the position is in, or -1 before the first.</summary>
	public static int CurrentIndex(IReadOnlyList<PlayerChapter> chapters, long positionTicks)
	{
		var index = -1;
		for (var i = 0; i < chapters.Count; i++)
		{
			if (chapters[i].StartTicks <= positionTicks)
			{
				index = i;
			}
		}

		return index;
	}
}
