using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Mpv;

/// <summary>
/// Nixie 1.21.1 (accessibility): what Narrator says for the player's seek bar. The bar counts in seconds, and its value was
/// read as that number ("Seek, slider, 3725"). This is the same position as a person says it, with the length:
/// "1 hour 2 minutes 5 seconds of 2 hours 10 minutes". The position's words are the Drive-in counter's
/// (<see cref="DriveInText.CounterSpoken"/>), so the app has one spoken form of a time.
/// </summary>
public static class SeekSpeech
{
	/// <param name="positionSeconds">The slider's value.</param>
	/// <param name="lengthSeconds">The slider's maximum; zero or less while the length isn't known, and then only the position is said.</param>
	public static string Value(double positionSeconds, double lengthSeconds)
	{
		var length = Whole(lengthSeconds);
		var position = Whole(positionSeconds);
		if (length <= TimeSpan.Zero)
		{
			return DriveInText.CounterSpoken(position);
		}

		return $"{DriveInText.CounterSpoken(position > length ? length : position)} of {Length(length)}";
	}

	/// <summary>A length in words, without the parts that are zero: "2 hours 10 minutes", "45 seconds", "1 hour".</summary>
	public static string Length(TimeSpan length)
	{
		var parts = new List<string>();
		var hours = (int)length.TotalHours;
		if (hours > 0)
		{
			parts.Add(hours == 1 ? "1 hour" : $"{hours} hours");
		}

		if (length.Minutes > 0)
		{
			parts.Add(length.Minutes == 1 ? "1 minute" : $"{length.Minutes} minutes");
		}

		if (length.Seconds > 0 || parts.Count == 0)
		{
			parts.Add(length.Seconds == 1 ? "1 second" : $"{length.Seconds} seconds");
		}

		return string.Join(" ", parts);
	}

	/// <summary>Whole seconds, as the bar steps; nothing for a value that is no time (not a number, below zero, beyond a year).</summary>
	private static TimeSpan Whole(double seconds) =>
		double.IsFinite(seconds) && seconds > 0 ? TimeSpan.FromSeconds(Math.Floor(Math.Min(seconds, 366 * 86400d))) : TimeSpan.Zero;
}
