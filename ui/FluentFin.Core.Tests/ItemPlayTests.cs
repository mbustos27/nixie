using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.2.0: Play on a series or a season says what it starts (Seaglass UX review, fix 12): "Resume S1 E4" with its
/// progress, "Play S2 E1", "Play from the start"; a movie keeps "Resume at 12:34" / "Play". The label must name the episode the
/// players start (MpvQueue, PlaylistViewModel.AutoSelect), so the two are checked against each other.
/// </summary>
public sealed class ItemPlayTests
{
	private const long Minute = 600_000_000;
	private static readonly Guid SeriesId = Guid.NewGuid();

	private static BaseItemDto Episode(int season, int number, bool played = false, long position = 0, double? percent = null, string? name = null) => new()
	{
		Id = Guid.NewGuid(),
		Type = BaseItemDto_Type.Episode,
		SeriesId = SeriesId,
		SeriesName = "Electric Ravenmoor",
		ParentIndexNumber = season,
		IndexNumber = number,
		Name = name ?? $"Episode {number}",
		RunTimeTicks = 40 * Minute,
		UserData = new UserItemDataDto { Played = played, PlaybackPositionTicks = position, PlayedPercentage = percent },
	};

	private static BaseItemDto Series => new() { Id = SeriesId, Type = BaseItemDto_Type.Series, Name = "Electric Ravenmoor" };

	private static BaseItemDto Season(int n) => new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, Name = $"Season {n}", IndexNumber = n, SeriesId = SeriesId, SeriesName = "Electric Ravenmoor" };

	[Fact]
	public void AResumePoint_IsResumeWithTheCode_AndItsProgress()
	{
		List<BaseItemDto> episodes = [Episode(1, 1, played: true), Episode(1, 2, played: true), Episode(1, 3, played: true), Episode(1, 4, position: 18 * Minute, percent: 45.2, name: "The Archive Problem"), Episode(1, 5)];

		var target = ItemPlay.For(Series, episodes);

		Assert.Equal("Resume S1 E4", target.Label);
		Assert.Equal("Resume S1 E4 The Archive Problem, 45% watched", target.Name);
		Assert.Equal(45.2, target.Progress);
		Assert.True(target.HasProgress);
	}

	[Fact]
	public void AResumePointWithoutAPercentage_TakesItFromTheTicks()
	{
		var target = ItemPlay.For(Series, [Episode(1, 1, position: 10 * Minute)]);

		Assert.Equal("Resume S1 E1", target.Label);
		Assert.Equal(25.0, target.Progress);
	}

	[Fact]
	public void TheNextUnwatched_IsPlayWithItsCode_EvenInAnotherSeason()
	{
		List<BaseItemDto> episodes = [Episode(1, 1, played: true), Episode(1, 2, played: true), Episode(2, 1, name: "Homecoming"), Episode(2, 2)];

		var target = ItemPlay.For(Season(1), episodes);

		Assert.Equal("Play S2 E1", target.Label);
		Assert.Equal("Play S2 E1 Homecoming", target.Name);
		Assert.Null(target.Progress);
		Assert.False(target.HasProgress);
	}

	/// <summary>Nixie 1.4.0 (the UX review's X12, C-m10): the episode lists mark the one Play starts "Up next" (none once all are watched).</summary>
	[Fact]
	public void TheTarget_NamesTheEpisodeItStarts_ForTheUpNextMark()
	{
		List<BaseItemDto> resume = [Episode(1, 1, played: true), Episode(1, 2, position: 5 * Minute), Episode(1, 3)];
		List<BaseItemDto> next = [Episode(1, 1, played: true), Episode(1, 2)];
		List<BaseItemDto> watched = [Episode(1, 1, played: true), Episode(1, 2, played: true)];

		Assert.Equal(resume[1].Id, ItemPlay.For(Series, resume).EpisodeId);
		Assert.Equal(next[1].Id, ItemPlay.For(Season(1), next).EpisodeId);
		Assert.Null(ItemPlay.For(Series, watched).EpisodeId);
		Assert.Null(ItemPlay.For(Episode(1, 1), null).EpisodeId);
	}

	[Fact]
	public void AllWatched_IsPlayFromTheStart_TheFirstEpisode()
	{
		List<BaseItemDto> episodes = [Episode(1, 1, played: true, name: "Pilot"), Episode(1, 2, played: true)];

		var target = ItemPlay.For(Series, episodes);

		Assert.Equal("Play from the start", target.Label);
		Assert.Equal("Play from the start, S1 E1 Pilot", target.Name);
		Assert.Null(target.Progress);
	}

	[Theory]
	[InlineData(0L, "Play", null)]
	[InlineData(7_540_000_000L, "Resume at 12:34", 31.4)]
	public void AMovie_IsResumeAtItsPoint_OrPlay(long ticks, string expected, double? progress)
	{
		var movie = new BaseItemDto { Type = BaseItemDto_Type.Movie, Name = "Heat", UserData = new UserItemDataDto { PlaybackPositionTicks = ticks, PlayedPercentage = ticks > 0 ? 31.4 : null } };

		var target = ItemPlay.For(movie, null);

		Assert.Equal(expected, target.Label);
		Assert.Equal(expected, target.Name);
		Assert.Equal(progress, target.Progress);
		Assert.Equal(ItemLabels.PlayLabel(movie), target.Label);
	}

	[Fact]
	public void BeforeTheEpisodesAreKnown_OrWithoutAny_ItIsPlay()
	{
		Assert.Same(PlayTarget.Plain, ItemPlay.For(Series, null));
		Assert.Same(PlayTarget.Plain, ItemPlay.For(Season(1), []));
		Assert.Equal("Play", PlayTarget.Plain.Label);
		Assert.Equal("Play", PlayTarget.Plain.Name);
	}

	[Fact]
	public void AnEpisodeWithoutANumber_IsNamedByItsTitle()
	{
		var special = Episode(1, 1, name: "Behind the Scenes");
		special.ParentIndexNumber = null;
		special.IndexNumber = null;

		Assert.Equal("Play Behind the Scenes", ItemPlay.For(Series, [special]).Label);
	}

	// ---- Nixie 1.24: the one rule for what is up next in a series (ItemPlay.StartIndex) --------------------------------------------
	// It was "the first not played": with episode 3 half watched and 1 and 2 never marked, Play said "Play S1 E1" and started
	// episode 1 at its beginning, while Drive-in's board marked episode 3 "Up next" and showed its "9 min left" beside the button.

	private static BaseItemDto At(BaseItemDto episode, int day)
	{
		episode.UserData!.LastPlayedDate = new DateTimeOffset(2026, 1, day, 20, 0, 0, TimeSpan.Zero);
		return episode;
	}

	[Theory]
	[InlineData("nothing watched", 0, "Play S1 E1")]
	[InlineData("one in progress, the ones before it never marked", 2, "Resume S1 E3")]
	[InlineData("the last watched finished", 2, "Play S1 E3")]
	[InlineData("a watched episode after one skipped", 2, "Play S1 E3")]
	[InlineData("only earlier ones left", 0, "Play S1 E1")]
	[InlineData("specials listed first, nothing watched", 1, "Play S1 E1")]
	[InlineData("a special in progress", 0, "Resume S0 E1")]
	[InlineData("a special watched says nothing of the show", 1, "Play S1 E1")]
	[InlineData("every episode watched but a special", 1, "Play from the start")]
	[InlineData("everything watched", 0, "Play from the start")]
	[InlineData("only specials", 1, "Play S0 E2")]
	[InlineData("two in progress: the one played last", 0, "Resume S1 E1")]
	[InlineData("two in progress, no dates: the first of them", 0, "Resume S1 E1")]
	[InlineData("one in progress left behind", 4, "Play S1 E5")]
	[InlineData("one in progress, a later one watched before it", 1, "Resume S1 E2")]
	public void WhatIsUpNextInASeries_IsOneRule(string shape, int index, string label)
	{
		List<BaseItemDto> episodes = shape switch
		{
			"nothing watched" => [Episode(1, 1), Episode(1, 2), Episode(1, 3)],
			"one in progress, the ones before it never marked" => [Episode(1, 1), Episode(1, 2), Episode(1, 3, position: 31 * Minute), Episode(1, 4)],
			"the last watched finished" => [Episode(1, 1, played: true), Episode(1, 2, played: true), Episode(1, 3), Episode(1, 4)],
			"a watched episode after one skipped" => [Episode(1, 1), Episode(1, 2, played: true), Episode(1, 3), Episode(1, 4)],
			"only earlier ones left" => [Episode(1, 1), Episode(1, 2, played: true), Episode(1, 3, played: true)],
			"specials listed first, nothing watched" => [Episode(0, 1), Episode(1, 1), Episode(1, 2)],
			"a special in progress" => [Episode(0, 1, position: 5 * Minute), Episode(1, 1), Episode(1, 2)],
			"a special watched says nothing of the show" => [Episode(0, 1, played: true), Episode(1, 1), Episode(1, 2)],
			"every episode watched but a special" => [Episode(0, 1), Episode(1, 1, played: true), Episode(1, 2, played: true)],
			"everything watched" => [Episode(1, 1, played: true), Episode(1, 2, played: true)],
			"only specials" => [Episode(0, 1, played: true), Episode(0, 2)],
			"two in progress: the one played last" => [At(Episode(1, 1, position: 5 * Minute), 9), Episode(1, 2), At(Episode(1, 3, position: 5 * Minute), 4)],
			"two in progress, no dates: the first of them" => [Episode(1, 1, position: 5 * Minute), Episode(1, 2), Episode(1, 3, position: 5 * Minute)],
			"one in progress left behind" => [Episode(1, 1, played: true), At(Episode(1, 2, position: 5 * Minute), 2), At(Episode(1, 3, played: true), 6), At(Episode(1, 4, played: true), 7), Episode(1, 5)],
			"one in progress, a later one watched before it" => [Episode(1, 1, played: true), At(Episode(1, 2, position: 5 * Minute), 8), At(Episode(1, 3, played: true), 3), Episode(1, 4)],
			_ => throw new ArgumentOutOfRangeException(nameof(shape)),
		};

		Assert.Equal(index, ItemPlay.StartIndex(episodes));
		foreach (var item in new[] { Series, Season(1) })
		{
			var target = ItemPlay.For(item, episodes);
			Assert.Equal(label, target.Label);
			// the button, the "Up next" mark and the time left beside Play are one episode; none once all are watched
			Assert.Equal(label == "Play from the start" ? null : episodes[index].Id, target.EpisodeId);
			Assert.Same(label == "Play from the start" ? null : episodes[index], target.Episode);
		}
	}

	/// <summary>Nixie 1.24: the mpv queue and FluentFin's own playlist start a series where the label says (the same function).</summary>
	[Fact]
	public async Task ThePlayers_StartTheEpisodeInProgress_AtItsPoint_NotTheFirstNeverMarked()
	{
		List<BaseItemDto> episodes = [Episode(1, 1), Episode(1, 2), Episode(1, 3, position: 31 * Minute), Episode(1, 4)];
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.Setup(x => x.GetSeriesEpisodes(SeriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });

		foreach (var item in new[] { Series, Season(1) })
		{
			var queue = await MpvQueue.BuildAsync(client.Object, item, null);
			Assert.Equal(2, queue!.StartIndex);
			Assert.Equal(31 * Minute, queue.StartPositionTicks);
			Assert.Equal(4, queue.ItemIds.Count);
		}

		var playlist = new FluentFin.ViewModels.PlaylistViewModel();
		foreach (var episode in episodes)
		{
			playlist.Items.Add(new FluentFin.ViewModels.PlaylistItem { Title = episode.Name ?? "", Dto = episode });
		}

		playlist.AutoSelect();
		Assert.Same(episodes[2], playlist.SelectedItem!.Dto);
	}

	public static TheoryData<string> Shapes => ["resume", "next", "all", "none", "gap", "unknown"];

	[Theory]
	[MemberData(nameof(Shapes))]
	public async Task TheLabel_NamesTheEpisodeTheMpvQueueStarts(string shape)
	{
		List<BaseItemDto> episodes = shape switch
		{
			"resume" => [Episode(1, 1, played: true), Episode(1, 2, position: 5 * Minute), Episode(1, 3)],
			"next" => [Episode(1, 1, played: true), Episode(2, 1), Episode(2, 2)],
			"all" => [Episode(1, 1, played: true), Episode(1, 2, played: true)],
			"none" => [Episode(1, 1), Episode(1, 2)],
			"gap" => [Episode(1, 1), Episode(1, 2, played: true), Episode(1, 3)],   // Nixie 1.24: the one after the last watched (it was the first not played)
			_ => [Episode(1, 1, played: true), Episode(1, 2), Episode(1, 3)],
		};
		if (shape == "unknown")
		{
			episodes[1].UserData = null;
		}

		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		client.Setup(x => x.GetSeriesEpisodes(SeriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });

		foreach (var item in new[] { Series, Season(2) })
		{
			var queue = await MpvQueue.BuildAsync(client.Object, item, null);
			var started = episodes[queue!.StartIndex];

			Assert.Equal(queue.StartIndex, ItemPlay.StartIndex(episodes));
			Assert.Contains(ItemLabels.EpisodeCode(started), ItemPlay.For(item, episodes).Name);
		}
	}

	[Theory]
	[InlineData("series")]
	[InlineData("season")]
	public async Task ThePages_AskForTheSeriesEpisodes_AndShowWhatPlayStarts(string page)
	{
		var season = Season(1);
		List<BaseItemDto> episodes = [Episode(1, 1, played: true), Episode(1, 2, position: 18 * Minute, percent: 45)];
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(SeriesId)).ReturnsAsync(Series);
		client.Setup(x => x.GetItem(season.Id!.Value)).ReturnsAsync(season);
		client.Setup(x => x.GetSeriesEpisodes(SeriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });

		var (vm, target) = await Open(page, client, season);

		Assert.Equal("Resume S1 E2", target().Label);
		Assert.Equal(45, target().Progress);
		client.Verify(x => x.GetSeriesEpisodes(SeriesId), Times.Once);
		Assert.NotNull(vm);
	}

	[Theory]
	[InlineData("series")]
	[InlineData("season")]
	public async Task WhenTheEpisodesCannotBeLoaded_ThePageSaysPlay(string page)
	{
		var season = Season(1);
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItem(SeriesId)).ReturnsAsync(Series);
		client.Setup(x => x.GetItem(season.Id!.Value)).ReturnsAsync(season);
		client.Setup(x => x.GetSeriesEpisodes(SeriesId)).ReturnsAsync((BaseItemDtoQueryResult?)null);

		var (_, target) = await Open(page, client, season);

		Assert.Same(PlayTarget.Plain, target());
	}

	private static async Task<(INavigationAware Page, Func<PlayTarget> Target)> Open(string page, Mock<IJellyfinClient> client, BaseItemDto season)
	{
		if (page == "series")
		{
			var series = new SeriesViewModel(client.Object);
			await series.OnNavigatedTo(Series);
			return (series, () => series.PlayTarget);
		}

		var vm = new SeasonViewModel(client.Object);
		await vm.OnNavigatedTo(season);
		return (vm, () => vm.PlayTarget);
	}
}
