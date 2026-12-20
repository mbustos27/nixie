using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Flurl;

namespace FluentFin.Core.Journal;

/// <summary>One diary line as the Diary page shows it.</summary>
public sealed partial class DiaryEntryViewModel : ObservableObject
{
	/// <param name="server">The server in the line's words (1.12, B4, the review's 5): "Silo" on a Silo sign-in, else "Jellyfin".</param>
	public DiaryEntryViewModel(DiaryEntry entry, int rating, string? serverUrl, TimeZoneInfo timeZone, CultureInfo culture, string server = "Jellyfin")
	{
		Server = server;
		_culture = culture;
		Entry = entry;
		Rating = StarRating.Normalize(rating);
		ImageUrl = JournalImages.ForEntry(serverUrl, entry, 180);
		Local = entry.WatchedAt is { } watched ? TimeZoneInfo.ConvertTime(watched, timeZone) : null;
		DayText = Local?.ToString("%d", culture) ?? "?";
		WeekdayText = Local?.ToString("ddd", culture) ?? "";
		DateText = Local is { } local
			? (entry.IsDateApproximate ? "about " : "") + local.ToString("D", culture) + (entry.IsDateApproximate ? "" : ", " + local.ToString("t", culture))
			: "Date unknown";
		DateNote = entry.DateSource switch
		{
			DiaryDateSource.Session => "Logged when it finished playing here",
			DiaryDateSource.PlaybackReporting => "Date from the Playback Reporting plugin",
			DiaryDateSource.LastPlayed => $"Approximate: {server}'s last-played date",
			DiaryDateSource.Manual => "Date set by you",
			_ => $"{server} has it as played, with no date",
		};
	}

	private readonly CultureInfo _culture;

	/// <summary>"Silo" or "Jellyfin": the server in the line's words.</summary>
	public string Server { get; }

	/// <summary>The "not on the server yet" mark's tooltip.</summary>
	public string NotToldText => $"{Server} was not told yet; it is marked played when the server answers";

	/// <summary>What the delete dialog says of the entry.</summary>
	public string DeleteText => $"{SeriesName} {EpisodeCode}, {DateText}. {Server} still has it as watched; a sync does not bring the entry back.";

	public DiaryEntry Entry { get; }

	public long Id => Entry.Id;

	/// <summary>The time it was watched in the user's time zone; null when unknown.</summary>
	public DateTimeOffset? Local { get; }

	public string SeriesName => string.IsNullOrWhiteSpace(Entry.SeriesName) ? "Unknown series" : Entry.SeriesName;

	// Nixie 1.19 (social, D4): the app's one on-screen format, "S2 E4" (the export keeps JournalText.EpisodeCode's "S02 E04")
	public string EpisodeCode => JournalText.ScreenCode(Entry.SeasonNumber, Entry.EpisodeNumber);

	/// <summary>
	/// Nixie 1.19 (social, D5): the row's time line. The day block beside the row already says the day, so an exact date shows
	/// its time only ("2:50 PM"); an approximate one says so (the tooltip has the source).
	/// </summary>
	public string TimeText => Local is { } local ? (Entry.IsDateApproximate ? "Approximate date" : local.ToString("t", _culture)) : "Date unknown";

	public string Title => Entry.Title ?? "";

	public string DayText { get; }

	public string WeekdayText { get; }

	public string DateText { get; }

	public string DateNote { get; }

	public bool IsApproximate => Entry.IsDateApproximate;

	public bool Rewatch => Entry.Rewatch;

	public bool NotOnServer => !Entry.OnServer;

	public string? Review => Entry.Review;

	public bool HasReview => !string.IsNullOrWhiteSpace(Entry.Review);

	public string? ImageUrl { get; }

	/// <summary>The episode's rating, 0-10.</summary>
	[ObservableProperty]
	public partial int Rating { get; set; }

	public string RatingText => StarRating.Describe(Rating);

	/// <summary>Nixie 1.19 (social, D2, D3): what Narrator reads for the row's read-only stars ("Rated 3.5 of 5 stars"), and whether they show at all (an unrated row draws no empty stars).</summary>
	public string StarsName => Rating == 0 ? "Not rated" : "Rated " + RatingText;

	public bool HasRating => Rating > 0;

	/// <summary>Nixie 1.19 (social, D2): the row's "..." button names its row, not "Entry options" 133 times.</summary>
	public string OptionsName => $"Entry options for {SeriesName} {EpisodeCode}".TrimEnd();

	partial void OnRatingChanged(int value)
	{
		OnPropertyChanged(nameof(RatingText));
		OnPropertyChanged(nameof(StarsName));
		OnPropertyChanged(nameof(HasRating));
	}

	/// <summary>
	/// Nixie 1.13 (clear; the gate's clear113-hints): what Narrator reads for the entry (the list's item names itself by its entry's
	/// text, and said "FluentFin.Core.Journal.DiaryEntryViewModel" before): the show and episode, its title, when, the rating.
	/// </summary>
	public override string ToString() =>
		$"{SeriesName} {EpisodeCode}{(Title.Length > 0 ? ", " + Title : "")}, {DateText}, {RatingText}{(Rewatch ? ", rewatch" : "")}";
}

/// <summary>A month of the diary (or the entries with no date), newest first.</summary>
public sealed class DiaryMonthGroup(string title, IEnumerable<DiaryEntryViewModel> entries) : List<DiaryEntryViewModel>(entries)
{
	public string Title { get; } = title;

	public string CountText => Count == 1 ? "1 episode" : $"{Count} episodes";

	/// <summary>
	/// Nixie 1.13 (clear; the gate's clear113-hints): what Narrator reads for the month's header (the list's header item names itself
	/// by its group's text, and said "FluentFin.Core.Journal.DiaryMonthGroup" before).
	/// </summary>
	public override string ToString() => $"{Title}, {CountText}";
}

/// <summary>An entry of the year or show filter. "All" has no year and no show.</summary>
public sealed record DiaryFilterOption(string Label, int? Year = null, string? ShowKey = null)
{
	public override string ToString() => Label;
}

public static class JournalText
{
	/// <summary>"S02 E05"; "S00" is a special; parts that are not known are left out.</summary>
	public static string EpisodeCode(int? season, int? episode)
	{
		var parts = new List<string>(2);
		if (season is { } s)
		{
			parts.Add(s == 0 ? "Special" : $"S{s:00}");
		}

		if (episode is { } e)
		{
			parts.Add($"E{e:00}");
		}

		return string.Join(' ', parts);
	}

	/// <summary>Nixie 1.19 (social, D4): "S2 E4" as the rest of the app writes it ("Special E4" for season 0); unknown parts are left out.</summary>
	public static string ScreenCode(int? season, int? episode) =>
		season == 0 ? string.Join(' ', new[] { "Special", episode is { } e ? $"E{e}" : "" }.Where(x => x.Length > 0)) : ItemLabels.EpisodeCode(season, episode);

	/// <summary>How a show is told apart in the filter: its series id, or its name when the entry has no id.</summary>
	public static string ShowKey(DiaryEntry entry) => entry.SeriesId is { } id ? id.ToString("N") : "name:" + (entry.SeriesName ?? "").Trim().ToLowerInvariant();
}

public static class JournalImages
{
	/// <summary>
	/// The episode's still, else the series' poster (<c>/Items/{id}/Images/Primary</c>, no token: Jellyfin serves images
	/// without one). Null without a server url or anything to show.
	/// </summary>
	public static string? ForEntry(string? serverUrl, DiaryEntry entry, int height)
	{
		if (string.IsNullOrEmpty(serverUrl))
		{
			return null;
		}

		if (!string.IsNullOrEmpty(entry.ImageTag) && Primary(serverUrl, entry.ItemId, entry.ImageTag, height) is { } own)
		{
			return own; // 1.11 (silo, S0): on Silo, an episode's still with no signed URL known falls back to its series' poster
		}

		return entry.SeriesId is { } seriesId ? Primary(serverUrl, seriesId, entry.SeriesImageTag, height) : null;
	}

	// 1.11 (silo, S0): ServerImages makes it (the same URL on Jellyfin; Silo's signed one on Silo, null when not known)
	private static string? Primary(string serverUrl, Guid id, string? tag, int height) => ServerImages.JournalPrimary(serverUrl, id, tag, height);
}
