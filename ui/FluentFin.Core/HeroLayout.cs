namespace FluentFin.Core;

/// <summary>
/// 1.2.0 (1.1.3 UX audit, layout item 8): how tall a hero is: a share of the window's height between 360 and 640 px,
/// not a fixed 640, so on a 1100x900 window the page's first content (a season's episodes, a movie's details) shows. The
/// movie and episode pages give it 60 %; the series and season pages 45 %, so the season picker and the first episodes are
/// on the first screen; Home 55 %.
/// </summary>
public static class HeroLayout
{
	public const double Min = 360;
	public const double Max = 640;

	public const double ItemShare = 0.6;
	public const double EpisodesShare = 0.45;
	public const double HomeShare = 0.55;

	/// <summary>Below this a hero is compact: a smaller logo and fewer lines of overview, so the words fit on the artwork.</summary>
	public const double CompactBelow = 480;

	public static double Height(double windowHeight, double share) =>
		windowHeight > 0 ? Math.Clamp(Math.Round(windowHeight * share), Min, Max) : Max;

	public static bool IsCompact(double heroHeight) => heroHeight < CompactBelow;

	/// <summary>
	/// Nixie 1.7.5 (the gate's g3, at 1280 x 720): the hero grows to hold its words. A short window's hero (60 % of 720: 432
	/// px) was shorter than an episode's two-line title with its series' logo, the actions and the overview, and the words,
	/// held at its bottom, ran up under the top bar: the way up (the crumbs) out of view and the logo cut by the bar.
	/// <paramref name="words"/> is their height with their margins; <paramref name="top"/> what the hero keeps clear at its
	/// top (the bar its artwork runs under).
	/// </summary>
	public static double Fit(double height, double words, double top) => Math.Max(height, Math.Ceiling(words + top));

	/// <summary>The least gap kept between a hero's buttons and its pager beside them, or above it.</summary>
	public const double PagerGap = 16;

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-m2): whether Home's hero pager (pause, previous, the dots, next; at the hero's lower right)
	/// goes on a line of its own, under the words, because the words' buttons (from <paramref name="actionsLeft"/>,
	/// <paramref name="actionsWidth"/> wide) would reach it. At 500 px the pager was drawn over More info in Classic, Drive-in and
	/// Cinematic, and a click on More info's left half landed on the pager.
	/// </summary>
	public static bool PagerBelow(double heroWidth, double actionsLeft, double actionsWidth, double pagerWidth, double pagerRight) =>
		pagerWidth > 0 && actionsLeft + actionsWidth + PagerGap > heroWidth - pagerRight - pagerWidth;

	/// <summary>The words' bottom margin: theirs, or (the pager below) clear of the pager standing <paramref name="pagerBottom"/> above the hero's bottom.</summary>
	public static double WordsBottom(double wordsBottom, bool pagerBelow, double pagerBottom, double pagerHeight) =>
		pagerBelow ? Math.Max(wordsBottom, pagerBottom + pagerHeight + (PagerGap / 2)) : wordsBottom;
}
