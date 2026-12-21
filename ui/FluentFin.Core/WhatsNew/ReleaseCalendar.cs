using System.Globalization;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.WhatsNew;

/// <summary>One line of a day: a film, an episode, or a show's episodes of that day together.</summary>
/// <param name="Title">The show's or the film's name.</param>
/// <param name="Detail">"S2 E4 · The Fight", "S1 E1–E8", "3 episodes"; empty for a film.</param>
/// <param name="Items">The day's titles behind the line, in episode order; the first is what the line opens.</param>
public sealed record CalendarLine(string Title, string Detail, IReadOnlyList<BaseItemDto> Items);

/// <summary>A day with something on it.</summary>
/// <param name="Heading">"Today", "Tomorrow", "Yesterday", "Friday" (the coming six days), else "Fri, Jan 8" (with the year when it is another).</param>
public sealed record CalendarDay(DateOnly Date, string Heading, IReadOnlyList<CalendarLine> Lines);

/// <summary>
/// Nixie 1.17 (Silo, what's new: calendar): titles with a release date, grouped by day. Pure: the titles come from the caller,
/// whichever server they are from. Days with nothing on them are left out, and so are titles without a date.
/// </summary>
public static class ReleaseCalendar
{
	/// <param name="items">Films and episodes; anything else is left out.</param>
	/// <param name="today">The day on this PC.</param>
	/// <param name="back">How many days before today to keep.</param>
	/// <param name="ahead">How many days after today to keep.</param>
	public static IReadOnlyList<CalendarDay> Of(IEnumerable<BaseItemDto> items, DateOnly today, int back = 0, int ahead = 30)
	{
		ArgumentNullException.ThrowIfNull(items);
		var dated = new List<(DateOnly Day, BaseItemDto Item)>();
		foreach (var item in items)
		{
			if (item is { Id: not null, PremiereDate: { } released, Type: BaseItemDto_Type.Movie or BaseItemDto_Type.Episode }
				&& DayOf(released) is var day && day.DayNumber - today.DayNumber is var away && away >= -back && away <= ahead)
			{
				dated.Add((day, item));
			}
		}

		return [.. dated.DistinctBy(x => x.Item.Id).GroupBy(x => x.Day).OrderBy(x => x.Key)
			.Select(x => new CalendarDay(x.Key, Heading(x.Key, today), Lines(x.Select(y => y.Item))))];
	}

	/// <summary>
	/// The day a title comes out, as the server writes it. A release date is a day sent as midnight UTC, not a moment: put in this
	/// PC's time zone it would be the day before anywhere in the Americas. The item pages show it unconverted too.
	/// </summary>
	public static DateOnly DayOf(DateTimeOffset released) => DateOnly.FromDateTime(released.DateTime);

	public static string Heading(DateOnly day, DateOnly today) => (day.DayNumber - today.DayNumber) switch
	{
		0 => "Today",
		1 => "Tomorrow",
		-1 => "Yesterday",
		>= 2 and <= 6 => day.ToString("dddd", CultureInfo.InvariantCulture),
		_ => day.ToString(day.Year == today.Year ? "ddd, MMM d" : "ddd, MMM d, yyyy", CultureInfo.InvariantCulture),
	};

	private static IReadOnlyList<CalendarLine> Lines(IEnumerable<BaseItemDto> day) =>
		[.. day.GroupBy(x => x.Type == BaseItemDto_Type.Episode ? x.SeriesId ?? x.Id : x.Id)
			.Select(x => Line([.. x.OrderBy(e => e.ParentIndexNumber ?? int.MaxValue).ThenBy(e => e.IndexNumber ?? int.MaxValue).ThenBy(e => e.Id)]))
			.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Items[0].Id)];

	private static CalendarLine Line(List<BaseItemDto> items)
	{
		var first = items[0];
		if (first.Type != BaseItemDto_Type.Episode)
		{
			return new(first.Name?.Trim() ?? "", "", items);
		}

		var show = first.SeriesName?.Trim() is { Length: > 0 } name ? name : first.Name?.Trim() ?? "";
		if (items.Count == 1)
		{
			// (a name that only repeats the show's says nothing)
			return new(show, string.Equals(first.Name?.Trim(), show, StringComparison.OrdinalIgnoreCase) ? ItemLabels.EpisodeCode(first) : ItemLabels.EpisodeTitle(first), items);
		}

		return new(show, Run(items) ?? $"{items.Count.ToString(CultureInfo.InvariantCulture)} episodes", items);
	}

	// "S1 E1–E8" when the episodes follow each other in one season (a double episode counts as both); null when they don't
	private static string? Run(List<BaseItemDto> items)
	{
		int? end = null;
		foreach (var item in items)
		{
			if (item.IndexNumber is not { } number || item.ParentIndexNumber != items[0].ParentIndexNumber || (end is { } before && number != before + 1))
			{
				return null;
			}

			end = Math.Max(number, item.IndexNumberEnd ?? number);
		}

		return ItemLabels.EpisodeCode(items[0].ParentIndexNumber, items[0].IndexNumber, end);
	}
}
