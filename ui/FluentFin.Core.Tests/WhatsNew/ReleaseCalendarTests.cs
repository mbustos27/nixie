using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests.WhatsNew;

/// <summary>Nixie 1.17 (calendar): the days, their headings and their lines.</summary>
public sealed class ReleaseCalendarTests
{
	private static readonly DateOnly Today = new(2026, 12, 21); // a Monday
	private static readonly Guid Series = Guid.NewGuid();

	private static DateTimeOffset On(int days) => new(Today.AddDays(days).ToDateTime(default), TimeSpan.Zero);

	private static BaseItemDto Film(string name, int days) => new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie, PremiereDate = On(days) };

	private static BaseItemDto Episode(int? season, int? number, int days = 0, string name = "Pilot", string show = "Copper Mine", Guid? series = null, int? end = null) => new()
	{
		Id = Guid.NewGuid(), Name = name, SeriesName = show, SeriesId = series ?? Series, ParentIndexNumber = season, IndexNumber = number, IndexNumberEnd = end,
		Type = BaseItemDto_Type.Episode, PremiereDate = On(days),
	};

	private static CalendarLine Only(params BaseItemDto[] items) => Assert.Single(Assert.Single(ReleaseCalendar.Of(items, Today)).Lines);

	[Fact]
	public void Nothing_dated_is_an_empty_calendar() =>
		Assert.Empty(ReleaseCalendar.Of([new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie }], Today));

	[Fact]
	public void Days_come_in_order_and_empty_ones_are_left_out()
	{
		var days = ReleaseCalendar.Of([Film("C", 9), Film("A", 0), Film("B", 1)], Today);
		Assert.Equal([Today, Today.AddDays(1), Today.AddDays(9)], days.Select(x => x.Date));
		Assert.Equal(["Today", "Tomorrow", "Wed, Dec 30"], days.Select(x => x.Heading));
	}

	[Theory]
	[InlineData(-2, "Sat, Dec 19")]
	[InlineData(-1, "Yesterday")]
	[InlineData(2, "Wednesday")]
	[InlineData(6, "Sunday")]
	[InlineData(7, "Mon, Dec 28")] // the same weekday as today: the date says which
	[InlineData(18, "Fri, Jan 8, 2027")]
	public void Headings(int away, string expected) => Assert.Equal(expected, ReleaseCalendar.Heading(Today.AddDays(away), Today));

	[Fact]
	public void The_range_keeps_both_its_ends()
	{
		var days = ReleaseCalendar.Of(Enumerable.Range(-3, 9).Select(x => Film("F", x)), Today, back: 1, ahead: 2);
		Assert.Equal([-1, 0, 1, 2], days.Select(x => x.Date.DayNumber - Today.DayNumber));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(-8)]
	[InlineData(13)]
	public void A_release_day_is_the_day_the_server_wrote_in_every_time_zone(int offset) =>
		Assert.Equal(Today, ReleaseCalendar.DayOf(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.FromHours(offset))));

	[Fact]
	public void One_episode_has_its_number_and_title()
	{
		var line = Only(Episode(2, 4, name: "The Fight"));
		Assert.Equal(("Copper Mine", "S2 E4 · The Fight"), (line.Title, line.Detail));
	}

	[Fact]
	public void A_season_out_at_once_is_one_line_in_episode_order()
	{
		var line = Only([.. new[] { 3, 1, 8, 2, 5, 4, 7, 6 }.Select(x => Episode(1, x))]);
		Assert.Equal("S1 E1–E8", line.Detail);
		Assert.Equal(1, line.Items[0].IndexNumber);
	}

	[Fact]
	public void A_double_episode_counts_as_both() => Assert.Equal("S1 E1–E3", Only(Episode(1, 1, end: 2), Episode(1, 3)).Detail);

	[Fact]
	public void Episodes_with_a_gap_two_seasons_or_no_number_are_counted()
	{
		Assert.Equal("2 episodes", Only(Episode(1, 1), Episode(1, 3)).Detail);
		Assert.Equal("2 episodes", Only(Episode(1, 1), Episode(2, 2)).Detail);
		Assert.Equal("2 episodes", Only(Episode(1, 1), Episode(1, null)).Detail);
	}

	[Fact]
	public void Two_shows_and_a_film_are_three_lines_by_name()
	{
		var day = Assert.Single(ReleaseCalendar.Of([Episode(1, 1), Film("brightwater", 0), Episode(1, 1, show: "Atlas", series: Guid.NewGuid())], Today));
		Assert.Equal(["Atlas", "brightwater", "Copper Mine"], day.Lines.Select(x => x.Title));
		Assert.Equal("", day.Lines[1].Detail);
	}

	[Fact]
	public void A_title_listed_twice_shows_once()
	{
		var film = Film("A", 0);
		Assert.Single(Only(film, film).Items);
	}

	[Fact]
	public void An_episode_without_names_or_numbers_does_not_break_the_page()
	{
		var bare = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, PremiereDate = On(0) };
		Assert.Equal(("", ""), (Only(bare).Title, Only(bare).Detail));
	}

	[Fact]
	public void Shows_and_people_with_dates_are_left_out() =>
		Assert.Empty(ReleaseCalendar.Of([new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, PremiereDate = On(0) }, new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Person, PremiereDate = On(0) }], Today));
}
