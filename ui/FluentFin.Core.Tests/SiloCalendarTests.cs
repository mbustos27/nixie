using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22 (silo routes): Silo's calendar as its contract says (getCalendar). No capability document names it, so a server without the
/// route is its 404. Canned answers from the contract's schema, with made-up titles; nothing here was seen live.
/// </summary>
public sealed class SiloCalendarTests
{
	private static readonly DateOnly Start = new(2026, 12, 21);
	private static readonly DateOnly End = new(2027, 1, 20); // 30 days after: the contract's most

	private readonly FakeHomeSession _silo = new();
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloCalendarTests() => _client = new SiloClient(_log) { HomeSessionForTests = _silo };

	// Calendar: an episode with every member, a film with the required ones only, a day with nothing
	private const string Answer = """
		{"events": [
			{"date": "2026-12-21", "items": [
				{"content_id": "episode-tvdb-900001-2-5", "type": "episode", "title": "Harbor Lights", "air_date": "2026-12-22", "local_air_date": "2026-12-21",
				 "air_at": "2026-12-22T02:00:00.000Z", "air_time": "21:00", "air_timezone": "America/New_York", "badges": ["finale"], "series_id": "series-tvdb-900001",
				 "season_number": 2, "episode_number": 5, "episode_title": "The Long Tide", "poster_url": "/api/v2/artwork/abc?sig=poster-secret", "poster_thumbhash": "3OcRJYB4d3h/iIeHeEh3eIhw",
				 "watched": false, "a_member_of_a_later_build": 1},
				{"content_id": "movie-tmdb-900002", "type": "movie", "title": "The Paper Lantern", "air_date": "2026-12-21", "local_air_date": "2026-12-21", "badges": [], "watched": true}]},
			{"date": "2026-12-25", "items": []}],
		 "generated_at": "2026-12-21T08:00:00.000Z"}
		""";

	[Fact]
	public async Task TheCalendar_AsksTheWindowInTheZone_AndReadsEveryEvent()
	{
		_silo.Answer = (_, _, _) => new(200, Answer);

		var read = await _client.CalendarAsync(Start, End, "America/Los_Angeles", SiloCalendarFilters.Following, "lib 7");

		Assert.True(read.Ok);
		Assert.Equal(["GET /api/v2/calendar?start=2026-12-21&end=2027-01-20&timezone=America%2FLos_Angeles&filter=following&library_id=lib%207"], _silo.Paths);
		Assert.Equal(new DateOnly?[] { new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 25) }, read.Value!.Days.Select(x => x.Day));
		var episode = read.Value.Days[0].Items[0];
		Assert.Equal((SiloCalendarEvent.Episode, "episode-tvdb-900001-2-5", "series-tvdb-900001", 2L, 5L, "21:00", "America/New_York", false),
			(episode.Type, episode.ContentId, episode.SeriesId, episode.SeasonNumber, episode.EpisodeNumber, episode.AirTime, episode.AirTimezone, episode.Watched));
		Assert.Equal(new DateOnly(2026, 12, 21), episode.LocalDay); // the day it is listed under, not the source's
		Assert.Equal(new DateTimeOffset(2026, 12, 22, 2, 0, 0, TimeSpan.Zero), episode.AirAt);
		Assert.Equal(["finale"], episode.Badges);
		var film = read.Value.Days[0].Items[1];
		Assert.Equal((SiloCalendarEvent.Movie, (string?)null, (long?)null, (DateTimeOffset?)null, (string?)null, true), (film.Type, film.SeriesId, film.EpisodeNumber, film.AirAt, film.PosterUrl, film.Watched));
		Assert.Empty(read.Value.Days[1].Items);
	}

	[Fact]
	public async Task WithNoZoneNamed_ThisPcsIanaZoneIsSent_AndNoneWhenItHasNone()
	{
		_silo.Answer = (_, _, _) => new(200, """{"events": []}""");

		await _client.CalendarAsync(Start, Start);

		var expected = SiloCalendars.LocalZone() is { } zone ? "&timezone=" + Uri.EscapeDataString(zone) : "";
		Assert.Equal(["GET /api/v2/calendar?start=2026-12-21&end=2026-12-21" + expected], _silo.Paths);
		Assert.Equal("America/Los_Angeles", SiloCalendars.LocalZone(TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles")));
		if (OperatingSystem.IsWindows())
		{
			Assert.Equal("America/Los_Angeles", SiloCalendars.LocalZone(TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"))); // Windows' name, converted
		}

		Assert.Null(SiloCalendars.LocalZone(TimeZoneInfo.CreateCustomTimeZone("Nixie Test Time", TimeSpan.FromHours(3), "Nixie", "Nixie"))); // UTC days then
	}

	[Fact]
	public async Task AWindowOutsideTheContractsBounds_OrAFilterItDoesNotHave_IsNeverSent()
	{
		_silo.Answer = (_, _, _) => new(200, Answer);

		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.CalendarAsync(Start, End.AddDays(1))).Outcome); // 31 days
		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.CalendarAsync(End, Start)).Outcome);
		Assert.Equal(SiloRouteOutcome.Invalid, (await _client.CalendarAsync(Start, End, filter: "mine")).Outcome);
		Assert.Empty(_silo.Sent);
	}

	[Theory]
	[MemberData(nameof(SiloRouteKit.Refusals), MemberType = typeof(SiloRouteKit))]
	public async Task EveryRefusal_IsToldApart_AServerWithoutACalendarHidesIt(int status, int? retryAfter, SiloRouteOutcome outcome)
	{
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(status, retryAfter);

		SiloRouteKit.AssertRefused(await _client.CalendarAsync(Start, End, "UTC"), status, retryAfter, outcome);
	}

	[Fact]
	public async Task ALibrarySiloDoesNotHave_IsNotFound_NotAMissingCalendar()
	{
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(404);

		Assert.Equal(SiloRouteOutcome.NotFound, (await _client.CalendarAsync(Start, End, "UTC", libraryId: "lib-9")).Outcome);
	}

	[Fact]
	public async Task AShortPause_IsWaitedOutAndAskedOnceMore_ACancelledReadIsACancellation()
	{
		var asked = 0;
		_silo.Answer = (_, _, _) => ++asked == 1 ? new(429, "{}", TimeSpan.FromSeconds(3)) : new(200, Answer);
		Assert.True((await _client.CalendarAsync(Start, End, "UTC")).Ok);
		Assert.Equal(2, _silo.Sent.Count);

		using var stopped = new CancellationTokenSource();
		_silo.Answer = (_, _, _) =>
		{
			stopped.Cancel();
			return new(500, "{}");
		};
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.CalendarAsync(Start, End, "UTC", cancellationToken: stopped.Token));
	}

	[Theory]
	[InlineData("""{"events": "none"}""")]
	[InlineData("""{"events": [{"date": "2026-12-21", "items": [{"watched": "soon"}]}]}""")]
	public async Task AnAnswerThatIsNotTheContracts_IsMalformed(string answer)
	{
		_silo.Answer = (_, _, _) => new(200, answer);

		Assert.Equal(SiloRouteOutcome.Malformed, (await _client.CalendarAsync(Start, End, "UTC")).Outcome);
	}

	[Fact]
	public async Task AnOddDayOrInstant_LosesOnlyItself()
	{
		_silo.Answer = (_, _, _) => new(200, """{"events": [{"date": "soon", "items": [{"content_id": "movie-tmdb-900002", "type": "movie", "title": "The Paper Lantern", "air_date": "TBA", "local_air_date": "TBA", "air_at": "TBA", "badges": [], "watched": false}]}]}""");

		var read = await _client.CalendarAsync(Start, End, "UTC");

		Assert.True(read.Ok);
		Assert.Null(read.Value!.Days[0].Day);
		Assert.Equal(((DateOnly?)null, (DateTimeOffset?)null, "TBA"), (read.Value.Days[0].Items[0].LocalDay, read.Value.Days[0].Items[0].AirAt, read.Value.Days[0].Items[0].AirDate));
	}

	[Fact]
	public async Task NoSignIn_AsksNothing_AndTheLogNamesNoTitle()
	{
		var signedOut = new SiloClient(_log);
		Assert.Equal(SiloRouteOutcome.SignedOut, (await signedOut.CalendarAsync(Start, End)).Outcome);
		Assert.Null(SiloCalendars.Of(signedOut));
		Assert.Same(_client, SiloCalendars.Of(_client));

		_silo.Answer = (_, _, _) => new(200, Answer);
		var read = await _client.CalendarAsync(Start, End, "America/Los_Angeles");
		_silo.Answer = (_, _, _) => SiloRouteKit.Refusal(500);
		await _client.CalendarAsync(Start, End, "America/Los_Angeles");

		Assert.Contains(_log.Entries, x => x.Message.Contains("the calendar: ServerFault (500", StringComparison.Ordinal));
		SiloRouteKit.AssertNothingOf(_log, "Harbor", "Lantern", "Long Tide", "poster-secret", "episode-tvdb", "Los_Angeles");
		Assert.DoesNotContain("Harbor", $"{read} {read.Value} {read.Value!.Days[0]} {read.Value.Days[0].Items[0]}", StringComparison.Ordinal);
	}

	// ---- the contract, when Silo's document is on this PC

	[Fact]
	public void Contract_TheCalendar_IsAGetOfAWindow_AnsweredByDay()
	{
		if (SiloSpec.Find("GET", "/api/v2/calendar") is not { } operation)
		{
			return; // the document isn't here (CI): nothing to check
		}

		Assert.Equal(["end", "start"], operation.Names("query", requiredOnly: true).Order(StringComparer.Ordinal));
		Assert.Superset(new HashSet<string> { "start", "end", "timezone", "filter", "library_id" }, operation.Names("query").ToHashSet());
		var answer = operation.Answer();
		SiloSpecOperation.AssertMatches<SiloCalendar>(answer);
		var day = operation.Member(answer, "events");
		SiloSpecOperation.AssertMatches<SiloCalendarDay>(day);
		var item = operation.Member(day, "items");
		SiloSpecOperation.AssertMatches<SiloCalendarEvent>(item);
		Assert.Empty(SiloSpecOperation.Required(item).Except(SiloSpecOperation.MembersOf<SiloCalendarEvent>()));
		Assert.Equal(SiloSpecOperation.Properties(item).Order(StringComparer.Ordinal), SiloSpecOperation.MembersOf<SiloCalendarEvent>().Order(StringComparer.Ordinal)); // every member is read
		Assert.Contains("404", operation.Statuses);
	}

	[Fact]
	public void Contract_TheFilters_AreTheContracts()
	{
		if (SiloSpec.Find("GET", "/api/v2/calendar") is not { } operation)
		{
			return;
		}

		Assert.Equal(SiloCalendarFilters.Each.Order(StringComparer.Ordinal), operation.EnumOfQuery("filter").Order(StringComparer.Ordinal));
	}
}
