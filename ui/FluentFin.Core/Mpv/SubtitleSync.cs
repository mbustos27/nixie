namespace FluentFin.Core.Mpv;

/// <summary>One line the viewer matched: when the file has it (no delay) and the position they heard it at, in seconds.</summary>
public readonly record struct SubtitleSyncPoint(double LineStart, double HeardAt);

/// <summary>
/// How a subtitle file's times map to the video's: <c>video = file × Scale + Offset</c>. A <see cref="Scale"/> of 1 is a plain delay; any
/// other is a file made for another frame rate, which drifts further off as the title plays.
/// </summary>
public sealed record SubtitleTiming(double Scale, double Offset)
{
	public bool Drifts => Scale != 1;

	/// <summary>The delay that puts the lines right at <paramref name="position"/>, or null when it is past what the player takes.</summary>
	public double? DelayAt(double position) => SubtitleSync.Within(position - (position - Offset) / Scale);
}

/// <summary>
/// Nixie 1.16.x (Silo, "subtitle tools"): the delay worked out for the viewer in place of 0.1 s steps by hand. The answers are for the
/// player's own delay (<see cref="SubtitleDelays"/>, <c>set_subtitle_delay</c>), so nothing is asked of the server and Silo and Jellyfin
/// work alike. Positions are the video's, so the playback speed doesn't matter. Nothing is saved or sent from here.
/// </summary>
public static class SubtitleSync
{
	/// <summary>Two matched lines nearer than this can't tell 23.976 from 24 fps by ear (0.6 s apart after 10 minutes).</summary>
	public const double MinSpan = 600;

	/// <summary>How far off a matched line may be, in seconds: a viewer's own timing.</summary>
	public const double Tolerance = 0.5;

	private const double Film = 24000d / 1001;

	/// <summary>The known ways a file is off: none, and each pair of 23.976, 24 and 25 fps.</summary>
	private static readonly double[] Scales = [1, 24 / Film, Film / 24, 25 / Film, Film / 25, 25d / 24, 24d / 25];

	/// <summary>
	/// 1.21: lines a plain delay explains this well are a plain delay. By ear, 23.976 and 24 fps are too near to tell apart sooner, and a
	/// frame rate guessed wrong puts the end of a film 7 s off.
	/// </summary>
	public const double PlainTolerance = 0.35;

	/// <summary>1.21: a scale of <see cref="Fit"/>'s in words: the frame rate the file was made for, and the video's; null when it is none (1).</summary>
	public static (string File, string Video)? RatesOf(double scale)
	{
		(string Name, double Rate)[] rates = [("23.976", Film), ("24", 24), ("25", 25)];
		foreach (var file in rates)
		{
			foreach (var video in rates)
			{
				if (file.Rate != video.Rate && Math.Abs(file.Rate / video.Rate - scale) < 1e-9)
				{
					return (file.Name, video.Name);
				}
			}
		}

		return null;
	}

	/// <summary>
	/// The viewer pressed once when a line was said and once when it was shown, in either order, with <paramref name="delay"/> set. Both
	/// presses are late by about the same, so that cancels out. Null when the answer is past ±30 s: more likely two different lines.
	/// </summary>
	public static double? FromTaps(double delay, double heardAt, double shownAt) => Within(delay + heardAt - shownAt);

	/// <summary>The viewer picked the line they heard at <paramref name="heardAt"/>. Null past ±30 s.</summary>
	public static double? FromLine(SubtitleCue line, double heardAt)
	{
		ArgumentNullException.ThrowIfNull(line);
		return Within(heardAt - line.Start);
	}

	/// <summary>
	/// The timing that fits every matched line, or null: fewer than two, all within <see cref="MinSpan"/>, or lines that no known frame
	/// rate explains (another cut of the title, which no delay can fix).
	/// </summary>
	public static SubtitleTiming? Fit(IReadOnlyCollection<SubtitleSyncPoint> points)
	{
		ArgumentNullException.ThrowIfNull(points);
		if (points.Count < 2 || points.Any(p => !double.IsFinite(p.LineStart) || !double.IsFinite(p.HeardAt))
			|| points.Max(p => p.LineStart) - points.Min(p => p.LineStart) < MinSpan)
		{
			return null;
		}

		return Scales
			.Select(scale =>
			{
				var offsets = points.Select(p => p.HeardAt - p.LineStart * scale).ToList();
				var offset = offsets.Average();
				return (Timing: new SubtitleTiming(scale, offset), Off: offsets.Max(o => Math.Abs(o - offset)));
			})
			.Where(x => x.Off <= Tolerance)
			.OrderByDescending(x => x.Timing.Scale == 1 && x.Off <= PlainTolerance)
			.ThenBy(x => x.Off)
			.Select(x => x.Timing)
			.FirstOrDefault();
	}

	internal static double? Within(double seconds) =>
		double.IsFinite(seconds) && Math.Abs(seconds) <= SubtitleDelays.Limit ? SubtitleDelays.Clamp(seconds) : null;
}
