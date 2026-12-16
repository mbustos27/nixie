using System.Text.RegularExpressions;

namespace FluentFin.Core.SmartCollections;

/// <summary>
/// Nixie 1.16: newer titles rank a little higher, and old ones don't fill a row. Pure (dates in, order out), so Nixie for TV
/// ports it as it is.
/// <list type="bullet">
/// <item>Weight: <c>floor + (1 − floor)·2^(−age/8)</c>, age in years: 1 for a title of today, 0.9 at 8 years, never under 0.8. It weighs what a title has above its kind's mean.</item>
/// <item>Cap: of the first n titles of a row, at most ⌈30 %·n⌉ are more than 25 years old, while newer ones are left.</item>
/// </list>
/// </summary>
public static partial class Recency
{
	public const double HalfLifeYears = 8;

	public const double Floor = 0.8;

	public const int OldYears = 25;

	public const double OldShare = 0.3;

	/// <summary>What a score's part above the mean is multiplied by; 1 for a title with no date (missing data isn't a decision) or not out yet.</summary>
	public static double Weight(DateOnly? released, DateOnly today) =>
		released is not { } day ? 1
		: Floor + ((1 - Floor) * Math.Pow(2, -Math.Max(0, today.DayNumber - day.DayNumber) / 365.25 / HalfLifeYears));

	public static bool IsOld(DateOnly? released, DateOnly today) =>
		released is { } day && today.Year > OldYears && day < today.AddYears(-OldYears);

	/// <summary>
	/// The same titles, both kinds in their own order, with the old ones past the cap moved later. Nothing is left out: a row
	/// of old titles only keeps them all.
	/// </summary>
	public static List<T> CapOld<T>(IReadOnlyList<T> titles, Func<T, bool> isOld)
	{
		var old = new Queue<(T Title, int At)>();
		var recent = new Queue<(T Title, int At)>();
		for (var i = 0; i < titles.Count; i++)
		{
			(isOld(titles[i]) ? old : recent).Enqueue((titles[i], i));
		}

		var made = new List<T>(titles.Count);
		var olds = 0;
		while (old.Count > 0 || recent.Count > 0)
		{
			// (olds + 1) within ⌈share·n⌉, in whole numbers (0.3·10 isn't 3 as a double)
			var allowed = ((made.Count + 1) * (int)(OldShare * 100) + 99) / 100;
			var takeOld = old.Count > 0 && (recent.Count == 0 || (olds < allowed && old.Peek().At < recent.Peek().At));
			made.Add(takeOld ? old.Dequeue().Title : recent.Dequeue().Title);
			olds += takeOld ? 1 : 0;
		}

		return made;
	}

	/// <summary>Whether a row says it is of old titles (classics, a decade): the cap leaves it alone.</summary>
	public static bool IsClassicsRow(string title) => Classics().IsMatch(title);

	[GeneratedRegex(@"\bclassics?\b|\b(19\d0|[2-9]0)['’]?s\b", RegexOptions.IgnoreCase)]
	private static partial Regex Classics();
}
