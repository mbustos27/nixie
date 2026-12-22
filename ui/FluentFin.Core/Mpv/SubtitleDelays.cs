using System.Globalization;

namespace FluentFin.Core.Mpv;

/// <summary>
/// 1.2.0: the subtitle timing, in seconds: -30 to 30 on a tenth of a second (positive shows the subtitles later). mpv's
/// <c>sub-delay</c>; the backend writes it (<c>set_subtitle_delay</c>, docs/BRIDGE.md §4).
/// <para>
/// Nixie 1.22: on screen it has one name, "Subtitle timing", and one way of saying a value: "1.5 s later", "0.5 s earlier",
/// "Original" (never a signed number, and never "delay", "offset" or "none": TimingWordsTests). Two steps: a tenth of a
/// second (Z and X) and a whole second (Shift+Z and Shift+X).
/// </para>
/// </summary>
public static class SubtitleDelays
{
	public const double Step = 0.1;
	public const double Limit = 30.0;

	/// <summary>
	/// Nixie 1.22: the coarse step, a whole second, in <see cref="Step"/>s. Other players have no shared key for a coarse subtitle
	/// step (mpv: z, Z and x are all 0.1 s; VLC: G and H, 50 ms; Plex: 50 ms steps in a menu), so this follows the convention they
	/// do share for seeking, and this player's own Shift+Left and Shift+Right: Shift is the same move, bigger. One difference from
	/// mpv to know: there Shift+z is 0.1 s later; here Shift+Z is the bigger step earlier, as Z is the step earlier.
	/// </summary>
	public const int CoarseSteps = 10;

	/// <summary>Within ±<see cref="Limit"/>, on a tenth of a second (anything not a number is 0).</summary>
	public static double Clamp(double seconds) =>
		double.IsFinite(seconds) ? Math.Round(Math.Clamp(seconds, -Limit, Limit), 1, MidpointRounding.AwayFromZero) : 0;

	/// <summary>"+0.3 s", "−1.2 s" (a minus sign), "0.0 s". Not shown since 1.22 (<see cref="Describe"/> is).</summary>
	public static string Text(double seconds)
	{
		var value = Clamp(seconds);
		var magnitude = Math.Abs(value).ToString("0.0", CultureInfo.InvariantCulture);
		return value > 0 ? $"+{magnitude} s" : value < 0 ? $"−{magnitude} s" : $"{magnitude} s";
	}

	/// <summary>The value, as the menu, the panel and Narrator show it: "0.3 s later", "1.2 s earlier", "Original".</summary>
	public static string Describe(double seconds)
	{
		var value = Clamp(seconds);
		var magnitude = Math.Abs(value).ToString("0.0", CultureInfo.InvariantCulture);
		return value > 0 ? $"{magnitude} s later" : value < 0 ? $"{magnitude} s earlier" : "Original";
	}

	/// <summary>Narrator's name for the value: "Subtitle timing: 0.3 s later", "Subtitle timing: Original".</summary>
	public static string Name(double seconds) => Name(Describe(seconds));

	/// <summary>The same for a value already in words, a frame rate with it: "Subtitle timing: Made for 25 fps".</summary>
	public static string Name(string value) => $"Subtitle timing: {value}";

	/// <summary>
	/// The line a key's step shows over the video: "Subtitles 0.3 s later", "Subtitles: original timing", and at a limit
	/// "Subtitles 30.0 s later (the most)", so a key that stops moving them says why.
	/// </summary>
	public static string Notice(double seconds)
	{
		var value = Clamp(seconds);
		return value == 0 ? "Subtitles: original timing"
			: Math.Abs(value) >= Limit ? $"Subtitles {Describe(value)} (the most)"
			: $"Subtitles {Describe(value)}";
	}

	/// <summary>The panel's value with a frame rate worked out for the file: "1.2 s later, made for 25 fps", "Made for 25 fps".</summary>
	public static string Describe(double seconds, string? madeForFps) =>
		madeForFps is null ? Describe(seconds)
		: Clamp(seconds) == 0 ? $"Made for {madeForFps} fps"
		: $"{Describe(seconds)}, made for {madeForFps} fps";
}
