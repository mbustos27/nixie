using System.Globalization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.16.x (Silo, subtitle tools): reading lines, the delay from the viewer's presses, drift, and the search's order.</summary>
public sealed class SubtitleToolsTests
{
	private const double Film = 24000d / 1001;

	// -- the lines --------------------------------------------------------------------------------------------------

	[Fact]
	public void SubRip_lines_are_read_without_markup()
	{
		var cues = SubtitleCues.Parse("\uFEFF1\r\n00:01:02,345 --> 00:01:04,000\r\n{\\an8}<i>Hello</i>\r\nthere &amp; you\r\n\r\n2\r\n01:00:00,5 --> 01:00:01,000\r\nI <3 it\r\n");
		Assert.Equal([new SubtitleCue(62.345, 64, "Hello there & you"), new SubtitleCue(3600.5, 3601, "I <3 it")], cues);
	}

	[Fact]
	public void WebVTT_lines_are_read_with_short_times_and_settings()
	{
		var cues = SubtitleCues.Parse("WEBVTT\n\nNOTE made by hand\n\nintro\n01:02.500 --> 01:04.000 line:90%\n<v Ann>Hi</v> <c.yellow>all</c>\n");
		Assert.Equal([new SubtitleCue(62.5, 64, "Hi all")], cues);
	}

	[Fact]
	public void A_missing_blank_line_doesnt_put_the_next_number_in_the_words()
	{
		var cues = SubtitleCues.Parse("1\n00:00:01,000 --> 00:00:02,000\nOne\n2\n00:00:03,000 --> 00:00:04,000\nTwo");
		Assert.Equal(["One", "Two"], cues.Select(c => c.Text));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("<html>404 --> not found</html>")]
	[InlineData("1\n00:00:05,000 --> 00:00:01,000\nEnds before it starts")]
	[InlineData("1\n00:00:05,000 --> 00:00:06,000\n<i></i>")]
	public void Nothing_timed_is_no_lines(string? text) => Assert.Empty(SubtitleCues.Parse(text));

	[Fact]
	public void The_lines_near_a_position_follow_the_delay_and_come_in_time_order()
	{
		var cues = Enumerable.Range(0, 100).Select(i => new SubtitleCue(i * 10, i * 10 + 2, $"{i}")).ToList();
		Assert.Equal(["49", "50", "51"], SubtitleCues.Near(cues, 501, count: 3).Select(c => c.Text));
		Assert.Equal(["47", "48", "49"], SubtitleCues.Near(cues, 501, delay: 20, count: 3).Select(c => c.Text));
		Assert.Empty(SubtitleCues.Near([], 501));
	}

	// -- the delay --------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(0, 100, 98.5, 1.5)]     // shown 1.5 s before it is said: later
	[InlineData(0, 100, 102, -2.0)]     // shown 2 s after: earlier
	[InlineData(1.5, 100, 100.3, 1.2)]  // on top of the delay already set
	[InlineData(0, 100, 60, null)]      // 40 s apart: not the same line
	[InlineData(0, double.NaN, 60, null)]
	public void Two_presses_give_the_delay(double delay, double heard, double shown, double? expected) =>
		Assert.Equal(expected, SubtitleSync.FromTaps(delay, heard, shown));

	[Fact]
	public void The_picked_line_gives_the_delay()
	{
		var line = new SubtitleCue(62.345, 64, "Hello");
		Assert.Equal(2.7, SubtitleSync.FromLine(line, 65));
		Assert.Null(SubtitleSync.FromLine(line, 95));
	}

	// -- drift -----------------------------------------------------------------------------------------------------

	[Theory]
	[InlineData(1.0)]
	[InlineData(24 / Film)]
	[InlineData(Film / 24)]
	[InlineData(25 / Film)]
	[InlineData(Film / 25)]
	[InlineData(25d / 24)]
	[InlineData(24d / 25)]
	public void Lines_far_apart_find_the_frame_rate(double scale)
	{
		// 20 minutes apart, each heard up to 0.2 s off
		var fit = SubtitleSync.Fit([new(60, 60 * scale + 1.2), new(1260, 1260 * scale + 0.8)]);
		Assert.NotNull(fit);
		Assert.Equal(scale, fit.Scale, 9);
		Assert.Equal(1.0, fit.Offset, 1);
		Assert.Equal(scale != 1, fit.Drifts);
	}

	[Fact]
	public void No_fit_from_one_line_from_near_lines_or_from_another_cut()
	{
		Assert.Null(SubtitleSync.Fit([]));
		Assert.Null(SubtitleSync.Fit([new(60, 61)]));
		Assert.Null(SubtitleSync.Fit([new(60, 61), new(500, 501)]));
		Assert.Null(SubtitleSync.Fit([new(60, 61), new(1260, 1273)])); // 12 s more in the middle: a cut, no frame rate
		Assert.Null(SubtitleSync.Fit([new(60, 61), new(1260, double.NaN)]));
	}

	[Fact]
	public void A_drifting_files_delay_grows_with_the_position_until_the_players_limit()
	{
		var timing = new SubtitleTiming(25d / 24, 0);
		Assert.Equal(0, timing.DelayAt(0));
		Assert.Equal(4.0, timing.DelayAt(100));
		Assert.Equal(24.0, timing.DelayAt(600));
		Assert.Null(timing.DelayAt(3600));
		Assert.Equal(1.5, new SubtitleTiming(1, 1.5).DelayAt(3600));
	}

	// -- the search ------------------------------------------------------------------------------------------------

	private static RemoteSubtitleInfo Found(string? id, Action<RemoteSubtitleInfo>? with = null)
	{
		var info = new RemoteSubtitleInfo { Id = id };
		with?.Invoke(info);
		return info;
	}

	[Fact]
	public void The_best_match_comes_first()
	{
		var ranked = SubtitleSearch.Rank(
		[
			Found("popular", s => s.DownloadCount = 90_000),
			Found("machine", s => { s.MachineTranslated = true; s.Name = "Show.S01E01.WEB.GRP"; }),
			Found("rate", s => s.FrameRate = 23.976f),
			Found("forced", s => { s.Forced = true; s.DownloadCount = 99_000; }),
			Found("release", s => s.Name = "show s01e01 web grp"),
			Found("cc", s => s.HearingImpaired = true),
			Found("hash", s => s.IsHashMatch = true),
			Found("popular"),
			Found(null),
		], new SubtitleWish("Show.S01E01.WEB-GRP.mkv", Film));
		Assert.Equal(["hash", "release", "rate", "popular", "machine", "cc", "forced"], ranked.Select(s => s.Id));
	}

	[Fact]
	public void Asked_for_kinds_come_first()
	{
		RemoteSubtitleInfo[] found = [Found("plain"), Found("cc", s => s.HearingImpaired = true), Found("forced", s => s.Forced = true)];
		Assert.Equal("cc", SubtitleSearch.Rank(found, new SubtitleWish(HearingImpaired: true))[0].Id);
		Assert.Equal("forced", SubtitleSearch.Rank(found, new SubtitleWish(Forced: true))[0].Id);
	}

	[Theory]
	[InlineData(ServerSessionKind.Silo, true, false)]
	[InlineData(ServerSessionKind.Jellyfin, false, false)]
	[InlineData(ServerSessionKind.Jellyfin, true, true)]
	public async Task Only_a_server_and_user_that_can_search_are_asked(ServerSessionKind kind, bool allowed, bool asked)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(c => c.SearchSubtitles(It.IsAny<BaseItemDto>(), It.IsAny<CultureInfo>())).ReturnsAsync([Found("one")]);
		var result = await SubtitleSearch.SearchAsync(client.Object, kind, new UserPolicy { EnableSubtitleManagement = allowed }, new BaseItemDto(), CultureInfo.GetCultureInfo("en"), new SubtitleWish());
		Assert.Equal(asked, result.Available);
		Assert.Equal(asked ? 1 : 0, result.Subtitles.Count);
		client.Verify(c => c.SearchSubtitles(It.IsAny<BaseItemDto>(), It.IsAny<CultureInfo>()), Times.Exactly(asked ? 1 : 0));
	}
}
