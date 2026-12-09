namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M2): the player's bottom-bar buttons that go into its More (...) menu when the window is
/// too narrow for all of them. Volume, Play/Pause, Full screen, the seek bar and the player's Back never go.
/// </summary>
[Flags]
public enum BarFold
{
	None = 0,
	SkipParts = 1,
	Chapters = 2,
	Speed = 4,
	Quality = 8,
	Tracks = 16,
	Previous = 32,
	Next = 64,
	Stats = 128,
	SkipBack = 256,
	SkipForward = 512,
}

/// <summary>
/// What the bottom bar holds, as drawn, in DIPs: the player's width, the theme's side (its margin, border and padding on one side)
/// and the parts' widths. <see cref="Right"/>: Skip parts, Chapters, Speed, Quality, Audio and subtitles, in that order (the order
/// they fold in). <see cref="Previous"/> and <see cref="Next"/> are 0 when the item has no queue (a film); <see cref="Stats"/> 0
/// when Settings hides its button. <see cref="Times"/>: the seek row's elapsed and remaining time together.
/// </summary>
public sealed record BarMeasure
{
	public double Width { get; init; }
	public double ThemeInset { get; init; }
	public double Times { get; init; }
	public double Left { get; init; } = PlayerBarFold.Button;
	public double Stats { get; init; }
	public IReadOnlyList<double> Right { get; init; } = [PlayerBarFold.Button, PlayerBarFold.Button, PlayerBarFold.Button, PlayerBarFold.Button, PlayerBarFold.Button];
	public double FullScreen { get; init; } = PlayerBarFold.Button;
	public double More { get; init; } = PlayerBarFold.Button;
	public double PlayPause { get; init; } = 60;
	public double SkipBack { get; init; } = PlayerBarFold.Button;
	public double SkipForward { get; init; } = PlayerBarFold.Button;
	public double Previous { get; init; } = PlayerBarFold.Button;
	public double Next { get; init; } = PlayerBarFold.Button;
}

/// <summary>
/// The bar as it is laid out: what is in the More menu, the side it keeps (the theme's, or <see cref="PlayerBarFold.NarrowInset"/>),
/// and whether the times stand above the seek bar (<see cref="TimesAbove"/>: the bar too narrow for them beside it).
/// </summary>
public readonly record struct BarPlan(BarFold Folded, double Inset, bool TimesAbove = false);

/// <summary>
/// Nixie 1.12.3 (the window hunt's W-M2): one rule for the player's bottom bar in every theme. The bar's three groups (volume on the
/// left, the transport centred, the rest on the right) must stand apart, and the seek bar keep <see cref="MinSeek"/>; when they don't,
/// the right group's buttons go into a More (...) menu one by one (Skip parts first, Audio and subtitles last), then Previous and
/// Next; then the theme's wide sides (Cinematic's 96, Editorial's 48, Drive-in's console margin) narrow to <see cref="NarrowInset"/>,
/// the folds kept; then the stats button and the 10-second buttons; and when the times beside the seek bar leave it less than
/// <see cref="MinSeek"/> (Drive-in's tubes at 500 px), the times go above it and it takes the bar's width. Until 1.12.3 nothing folded: from about 1000 px the
/// right group ran into the transport and was clipped, and at 500 px Drive-in lost its seek bar and Cinematic its volume and full
/// screen. Pure (PlayerBarFoldTests); MpvPlayerControls measures and applies it.
/// </summary>
public static class PlayerBarFold
{
	/// <summary>A round button of the bar (NixiePlayerButtonStyle).</summary>
	public const double Button = 44;

	/// <summary>The groups' spacing as drawn (MpvPlayerControls.xaml), and the least gap between two groups.</summary>
	public const double SideSpacing = 8, CentreSpacing = 16, GroupGap = 12;

	/// <summary>The seek row's column spacing, and the least seek bar.</summary>
	public const double SeekSpacing = 16, MinSeek = 120;

	/// <summary>The bar's side once a theme's wide side would cost a button.</summary>
	public const double NarrowInset = 16;

	/// <summary>The right group's buttons in the order they fold.</summary>
	public static IReadOnlyList<BarFold> RightOrder { get; } = [BarFold.SkipParts, BarFold.Chapters, BarFold.Speed, BarFold.Quality, BarFold.Tracks];

	/// <summary>The folds tried at the theme's side, fewest first.</summary>
	private static readonly BarFold[] AtThemeSide =
	[
		BarFold.None,
		BarFold.SkipParts,
		BarFold.SkipParts | BarFold.Chapters,
		BarFold.SkipParts | BarFold.Chapters | BarFold.Speed,
		BarFold.SkipParts | BarFold.Chapters | BarFold.Speed | BarFold.Quality,
		BarFold.SkipParts | BarFold.Chapters | BarFold.Speed | BarFold.Quality | BarFold.Tracks,
		BarFold.SkipParts | BarFold.Chapters | BarFold.Speed | BarFold.Quality | BarFold.Tracks | BarFold.Previous | BarFold.Next,
	];

	/// <summary>Everything that can fold.</summary>
	public const BarFold All = BarFold.SkipParts | BarFold.Chapters | BarFold.Speed | BarFold.Quality | BarFold.Tracks | BarFold.Previous | BarFold.Next
		| BarFold.Stats | BarFold.SkipBack | BarFold.SkipForward;

	/// <summary>
	/// The fewest folds that fit at the theme's side; when even the last of them doesn't, the side narrows to
	/// <see cref="NarrowInset"/> with that last fold kept (then the stats button, then everything), so a narrower window never
	/// brings back a button a wider one folded. Everything folded if nothing fits.
	/// </summary>
	public static BarPlan Plan(BarMeasure bar)
	{
		foreach (var fold in AtThemeSide)
		{
			if (Fits(bar, bar.ThemeInset, fold))
			{
				return new BarPlan(fold, bar.ThemeInset);
			}
		}

		var narrow = Math.Min(bar.ThemeInset, NarrowInset);
		var last = AtThemeSide[^1];
		// the seek bar's room hangs on the side alone: beside the times while it keeps MinSeek, else under them
		var timesAbove = !SeekFits(bar, narrow, timesAbove: false);
		foreach (var fold in new[] { last, last | BarFold.Stats, All })
		{
			if (Fits(bar, narrow, fold, timesAbove))
			{
				return new BarPlan(fold, narrow, timesAbove);
			}
		}

		return new BarPlan(All, narrow, timesAbove);
	}

	/// <summary>Whether the seek bar keeps <see cref="MinSeek"/>: beside the times, or (<paramref name="timesAbove"/>) across the bar.</summary>
	public static bool SeekFits(BarMeasure bar, double inset, bool timesAbove)
	{
		var inner = bar.Width - (2 * inset);
		return (timesAbove ? inner : inner - bar.Times - (2 * SeekSpacing)) >= MinSeek;
	}

	/// <summary>
	/// Whether the bar's groups stand apart and the seek bar keeps <see cref="MinSeek"/>, at <paramref name="inset"/> with
	/// <paramref name="fold"/> in the More menu (and the times beside the seek bar, or above it).
	/// </summary>
	public static bool Fits(BarMeasure bar, double inset, BarFold fold, bool timesAbove = false)
	{
		var inner = bar.Width - (2 * inset);
		if (!SeekFits(bar, inset, timesAbove))
		{
			return false;
		}

		return (2 * Math.Max(LeftWidth(bar, fold), RightWidth(bar, fold))) + CentreWidth(bar, fold) + (2 * GroupGap) <= inner;
	}

	/// <summary>Whether <paramref name="fold"/> puts anything that is shown into the More menu (its button shows then).</summary>
	public static bool HasMore(BarFold fold, bool hasPreviousNext, bool hasStats) =>
		(fold & (BarFold.SkipParts | BarFold.Chapters | BarFold.Speed | BarFold.Quality | BarFold.Tracks | BarFold.SkipBack | BarFold.SkipForward)) != 0
		|| (hasPreviousNext && (fold & (BarFold.Previous | BarFold.Next)) != 0)
		|| (hasStats && (fold & BarFold.Stats) != 0);

	private static double LeftWidth(BarMeasure bar, BarFold fold) =>
		bar.Left + (bar.Stats > 0 && !fold.HasFlag(BarFold.Stats) ? SideSpacing + bar.Stats : 0);

	private static double RightWidth(BarMeasure bar, BarFold fold)
	{
		var widths = new List<double>(7);
		for (var i = 0; i < RightOrder.Count && i < bar.Right.Count; i++)
		{
			if (!fold.HasFlag(RightOrder[i]))
			{
				widths.Add(bar.Right[i]);
			}
		}

		if (HasMore(fold, bar.Previous > 0 || bar.Next > 0, bar.Stats > 0))
		{
			widths.Add(bar.More);
		}

		widths.Add(bar.FullScreen);
		return Row(widths, SideSpacing);
	}

	private static double CentreWidth(BarMeasure bar, BarFold fold)
	{
		var widths = new List<double>(5);
		void Add(BarFold part, double width)
		{
			if (width > 0 && !fold.HasFlag(part))
			{
				widths.Add(width);
			}
		}

		Add(BarFold.Previous, bar.Previous);
		Add(BarFold.SkipBack, bar.SkipBack);
		widths.Add(bar.PlayPause);
		Add(BarFold.SkipForward, bar.SkipForward);
		Add(BarFold.Next, bar.Next);
		return Row(widths, CentreSpacing);
	}

	private static double Row(List<double> widths, double spacing) => widths.Count == 0 ? 0 : widths.Sum() + (spacing * (widths.Count - 1));

	/// <summary>The least room a title keeps beside the player's Back before Cinematic's tabs move under it.</summary>
	public const double MinTitle = 160;

	/// <summary>The top bar's spacing between Back and the title (MpvPlayerControls.xaml), and a gap kept clear of the tabs.</summary>
	public const double TopSpacing = 16;

	/// <summary>
	/// Nixie 1.12.3 (the window hunt's W-M2, Cinematic): whether its tabs (centred at the top of a bar <paramref name="width"/>
	/// wide) leave the player's Back, a title of <see cref="MinTitle"/> and the end time their room; when not, the tabs go under
	/// the title's row. Until 1.12.3 they covered the title from 958 px and the Back button itself at 500 px.
	/// </summary>
	public static bool TabsBelow(double width, double tabs, double back, double ends)
	{
		var side = (width - tabs) / 2;
		return side < back + TopSpacing + MinTitle + TopSpacing || side < ends + TopSpacing;
	}

	/// <summary>The title's room beside Back: up to the centred tabs, or (tabs below) up to the end time.</summary>
	public static double TitleRoom(double width, double tabs, double back, double ends, bool tabsBelow) =>
		Math.Max(0, tabsBelow ? width - back - TopSpacing - (ends > 0 ? ends + TopSpacing : 0) : ((width - tabs) / 2) - back - (2 * TopSpacing));
}
