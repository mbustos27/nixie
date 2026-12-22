using System.Text.Json.Serialization;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.22 (silo routes): one airing or release on Silo's calendar (CalendarEvent). Its ids are Silo's own content ids.</summary>
public sealed record SiloCalendarEvent
{
	public const string Movie = "movie";
	public const string Episode = "episode";
	public const string SeasonPremiere = "season_premiere";

	[JsonPropertyName("content_id")] public string ContentId { get; init; } = "";

	/// <summary><see cref="Movie"/>, <see cref="Episode"/> or <see cref="SeasonPremiere"/>.</summary>
	[JsonPropertyName("type")] public string Type { get; init; } = "";

	/// <summary>The film's or the show's title.</summary>
	[JsonPropertyName("title")] public string Title { get; init; } = "";

	/// <summary>The source's air date, <c>YYYY-MM-DD</c>.</summary>
	[JsonPropertyName("air_date")] public string AirDate { get; init; } = "";

	/// <summary>The air date in the viewer's zone, <c>YYYY-MM-DD</c>: the day the event is listed under.</summary>
	[JsonPropertyName("local_air_date")] public string LocalAirDate { get; init; } = "";

	/// <summary>The airing as an instant, when the network's time and zone are known.</summary>
	[JsonPropertyName("air_at")] public DateTimeOffset? AirAt { get; init; }

	/// <summary>Wall-clock time in the network's zone, <c>HH:MM</c>.</summary>
	[JsonPropertyName("air_time")] public string? AirTime { get; init; }

	/// <summary>The network's IANA zone.</summary>
	[JsonPropertyName("air_timezone")] public string? AirTimezone { get; init; }

	/// <summary><c>series_premiere</c>, <c>season_premiere</c>, <c>finale</c>; on a film, <c>digital</c> or <c>physical</c>.</summary>
	[JsonPropertyName("badges")] public IReadOnlyList<string> Badges { get; init; } = [];

	[JsonPropertyName("series_id")] public string? SeriesId { get; init; }

	[JsonPropertyName("season_number")] public long? SeasonNumber { get; init; }

	[JsonPropertyName("episode_number")] public long? EpisodeNumber { get; init; }

	[JsonPropertyName("episode_title")] public string? EpisodeTitle { get; init; }

	/// <summary>A path on the server, or an absolute address.</summary>
	[JsonPropertyName("poster_url")] public string? PosterUrl { get; init; }

	[JsonPropertyName("poster_thumbhash")] public string? PosterThumbhash { get; init; }

	[JsonPropertyName("watched")] public bool Watched { get; init; }

	/// <summary>The day it is listed under; null when Silo's isn't a day.</summary>
	[JsonIgnore] public DateOnly? LocalDay => SiloRoutes.DayOf(LocalAirDate);

	/// <summary>Never a title or an address: its kind.</summary>
	public override string ToString() => $"SiloCalendarEvent {{ {Type} }}";
}

/// <summary>Nixie 1.22 (silo routes): a day of Silo's calendar (CalendarDay): its date in the viewer's zone and what airs on it.</summary>
public sealed record SiloCalendarDay
{
	/// <summary><c>YYYY-MM-DD</c> in the viewer's zone.</summary>
	[JsonPropertyName("date")] public string Date { get; init; } = "";

	[JsonPropertyName("items")] public IReadOnlyList<SiloCalendarEvent> Items { get; init; } = [];

	[JsonIgnore] public DateOnly? Day => SiloRoutes.DayOf(Date);

	public override string ToString() => $"SiloCalendarDay {{ {Items.Count} }}";
}

/// <summary>Nixie 1.22 (silo routes): getCalendar's answer (Calendar): the window's days that have something, in order.</summary>
public sealed record SiloCalendar
{
	[JsonPropertyName("events")] public IReadOnlyList<SiloCalendarDay> Days { get; init; } = [];

	public override string ToString() => $"SiloCalendar {{ {Days.Count} days }}";
}

/// <summary>What the calendar includes (getCalendar's <c>filter</c>); absent is <see cref="All"/>.</summary>
public static class SiloCalendarFilters
{
	public const string All = "all";
	public const string Everything = "everything";
	public const string Following = "following";
	public const string Favorites = "favorites";
	public const string Watchlist = "watchlist";
	public const string Popular = "popular";
	public const string Trending = "trending";

	public static readonly IReadOnlyList<string> Each = [All, Everything, Following, Favorites, Watchlist, Popular, Trending];
}

/// <summary>
/// Nixie 1.22 (silo routes): Silo's calendar of upcoming and recent airings and releases (<c>GET /api/v2/calendar</c>). No capability
/// document names it: a server without the route answers <see cref="SiloRouteOutcome.NotOnServer"/>. A Jellyfin server has none of it
/// (<see cref="SiloCalendars.Of"/> is null there).
/// </summary>
public interface ISiloCalendar
{
	/// <summary>
	/// The days from <paramref name="start"/> to <paramref name="end"/> (both included, at most <see cref="SiloClient.CalendarDaysMost"/>
	/// apart), reckoned in <paramref name="timezone"/> (an IANA zone; null: this PC's, <see cref="SiloCalendars.LocalZone"/>; the days are
	/// UTC days when it has none). <paramref name="filter"/>: <see cref="SiloCalendarFilters"/>. A window out of the contract's bounds is
	/// <see cref="SiloRouteOutcome.Invalid"/> with nothing sent.
	/// </summary>
	Task<SiloRouteResult<SiloCalendar>> CalendarAsync(DateOnly start, DateOnly end, string? timezone = null, string? filter = null, string? libraryId = null,
		CancellationToken cancellationToken = default);
}

/// <summary>Nixie 1.22 (silo routes): the calendar of the client in use, through the app's router; null for a Jellyfin server or before a native sign-in.</summary>
public static class SiloCalendars
{
	public static ISiloCalendar? Of(IJellyfinClient? client) => (client is ServerClient router ? router.Active : client) switch
	{
		SiloClient silo => silo.HomeSession is not null ? silo : null,
		ISiloCalendar own => own,
		_ => null,
	};

	/// <summary>
	/// The IANA name of <paramref name="zone"/> (null: this PC's zone, read from Windows): its own id when that is one, else Windows' id
	/// converted. Null when it has none: the calendar then reckons in UTC.
	/// </summary>
	public static string? LocalZone(TimeZoneInfo? zone = null)
	{
		zone ??= TimeZoneInfo.Local;
		if (zone.HasIanaId)
		{
			return zone.Id;
		}

		return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) && !string.IsNullOrWhiteSpace(iana) ? iana : null;
	}
}

public sealed partial class SiloClient : ISiloCalendar
{
	/// <summary>The most days <c>end</c> may be after <c>start</c> (the contract's most).</summary>
	public const int CalendarDaysMost = 30;

	public Task<SiloRouteResult<SiloCalendar>> CalendarAsync(DateOnly start, DateOnly end, string? timezone = null, string? filter = null, string? libraryId = null,
		CancellationToken cancellationToken = default)
	{
		if (end < start || end.DayNumber - start.DayNumber > CalendarDaysMost || (filter is not null && !SiloCalendarFilters.Each.Contains(filter, StringComparer.Ordinal)))
		{
			return Task.FromResult(new SiloRouteResult<SiloCalendar>(SiloRouteOutcome.Invalid, Code: "out_of_bounds"));
		}

		var zone = timezone ?? SiloCalendars.LocalZone();
		var path = $"/api/v2/calendar?start={SiloRoutes.Day(start)}&end={SiloRoutes.Day(end)}"
			+ (string.IsNullOrWhiteSpace(zone) ? "" : "&timezone=" + HomeJson.E(zone))
			+ (filter is null ? "" : "&filter=" + filter)
			+ (string.IsNullOrWhiteSpace(libraryId) ? "" : "&library_id=" + HomeJson.E(libraryId));
		return RouteAsync("the calendar", HttpMethod.Get, path, null, repeatable: true, named: !string.IsNullOrWhiteSpace(libraryId), SiloRoutes.Parse<SiloCalendar>, cancellationToken);
	}
}
