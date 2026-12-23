using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>fluentfin-mpv: the mpv player's queue from one request (MpvQueue), at its edges.</summary>
public sealed class MpvQueueTests
{
	private readonly Mock<IJellyfinClient> _client = new(MockBehavior.Strict);
	private readonly Guid _seriesId = Guid.NewGuid();
	private readonly List<BaseItemDto> _episodes;

	public MpvQueueTests()
	{
		_episodes = [.. Enumerable.Range(0, 4).Select(n => new BaseItemDto
		{
			Id = Guid.NewGuid(),
			Type = BaseItemDto_Type.Episode,
			SeriesId = _seriesId,
			// Nixie 1.23.1: each has a resume point (an episode's own start reads it), and the third was played last, so a series starts there
			UserData = new UserItemDataDto { Played = n < 2, PlaybackPositionTicks = (n + 1) * 1000, LastPlayedDate = new DateTimeOffset(2026, 1, n == 2 ? 9 : n + 1, 0, 0, 0, TimeSpan.Zero) },
		})];
	}

	private void ServeEpisodes(List<BaseItemDto>? episodes = null) =>
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes ?? _episodes });

	private static List<string> Ids(IEnumerable<BaseItemDto> items) => [.. items.Select(x => x.Id!.Value.ToString("N"))];

	[Fact]
	public async Task AnEpisode_IsTheSeriesFromItself_InOneRequest()
	{
		ServeEpisodes();

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _episodes[3].Id, Type = BaseItemDto_Type.Episode, SeriesId = _seriesId }, null);

		Assert.Equal(Ids(_episodes), request!.ItemIds);
		Assert.Equal(3, request.StartIndex);
		Assert.Equal(4000L, request.StartPositionTicks);
		Assert.Null(request.AudioStreamIndex);
		Assert.Null(request.SubtitleStreamIndex);
		_client.Verify(x => x.GetSeriesEpisodes(_seriesId), Times.Once);
		_client.VerifyNoOtherCalls();
	}

	[Theory]
	[InlineData(BaseItemDto_Type.Season)]
	[InlineData(BaseItemDto_Type.Series)]
	public async Task ASeasonOrASeries_StartsAtTheSeriesFirstEpisodeNotPlayed(BaseItemDto_Type type)
	{
		ServeEpisodes();
		var item = type == BaseItemDto_Type.Series
			? new BaseItemDto { Id = _seriesId, Type = type }
			: new BaseItemDto { Id = Guid.NewGuid(), Type = type, SeriesId = _seriesId };

		var request = await MpvQueue.BuildAsync(_client.Object, item, null);

		Assert.Equal(2, request!.StartIndex);
		Assert.Equal(3000L, request.StartPositionTicks);
	}

	[Fact]
	public async Task AnEpisodeWithoutUserData_CountsAsNotPlayed()
	{
		// (Nixie 1.23.1: none of the others in progress or watched, or Play would go to those, ItemPlay.StartIndex)
		_episodes.ForEach(e => e.UserData = e == _episodes[0] ? null : new UserItemDataDto { Played = false });
		ServeEpisodes();

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _seriesId, Type = BaseItemDto_Type.Series }, null);

		Assert.Equal(0, request!.StartIndex);
		Assert.Equal(0L, request.StartPositionTicks);
	}

	[Fact]
	public async Task EpisodesWithoutAnId_AreLeftOut()
	{
		ServeEpisodes([new BaseItemDto { Type = BaseItemDto_Type.Episode }, .. _episodes]);

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _episodes[1].Id, Type = BaseItemDto_Type.Episode, SeriesId = _seriesId }, null);

		Assert.Equal(Ids(_episodes), request!.ItemIds);
		Assert.Equal(1, request.StartIndex);
	}

	[Fact]
	public async Task AnEpisodeTheSeriesListDoesNotHave_IsPlayedAlone_FromItsOwnResumePoint()
	{
		ServeEpisodes();
		var other = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = _seriesId, UserData = new UserItemDataDto { PlaybackPositionTicks = 77 } };
		_client.Setup(x => x.GetItem(other.Id!.Value)).ReturnsAsync(other);

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = other.Id, Type = BaseItemDto_Type.Episode, SeriesId = _seriesId }, new PlaybackSelection(1, 2));

		Assert.Equal([other.Id!.Value.ToString("N")], request!.ItemIds);
		Assert.Equal(0, request.StartIndex);
		Assert.Equal(77L, request.StartPositionTicks);
		Assert.Equal(1, request.AudioStreamIndex);
		Assert.Equal(2, request.SubtitleStreamIndex);
	}

	[Fact]
	public async Task AMovie_IsLookedUpOnce_ForItsResumePoint()
	{
		var id = Guid.NewGuid();
		_client.Setup(x => x.GetItem(id)).ReturnsAsync(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 5 } });

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 1 } }, null);

		Assert.Equal([id.ToString("N")], request!.ItemIds);
		Assert.Equal(5L, request.StartPositionTicks);
		_client.Verify(x => x.GetItem(id), Times.Once);
	}

	[Fact]
	public async Task AHomeVideoOrAMusicVideo_PlaysAlone_LikeAFilm_FromItsResumePoint()
	{
		// Nixie 1.4.0: every item type opens a page; these two could only say "can't play here"
		foreach (var type in new[] { BaseItemDto_Type.Video, BaseItemDto_Type.MusicVideo })
		{
			var id = Guid.NewGuid();
			_client.Setup(x => x.GetItem(id)).ReturnsAsync(new BaseItemDto { Id = id, Type = type, UserData = new UserItemDataDto { PlaybackPositionTicks = 7 } });

			var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = id, Type = type }, null);

			Assert.NotNull(request);
			Assert.Equal([id.ToString("N")], request.ItemIds);
			Assert.Equal(7L, request.StartPositionTicks);
			_client.Verify(x => x.GetSeriesEpisodes(It.IsAny<Guid>()), Times.Never);
		}
	}

	[Fact]
	public async Task AMovie_FromTheBeginning_StartsAtZero()
	{
		var id = Guid.NewGuid();
		_client.Setup(x => x.GetItem(id)).ReturnsAsync(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 5 } });

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie }, new PlaybackSelection(1, 2), fromBeginning: true);

		Assert.Equal([id.ToString("N")], request!.ItemIds);
		Assert.Equal(0L, request.StartPositionTicks);
		Assert.Equal((1, 2), (request.AudioStreamIndex, request.SubtitleStreamIndex));
	}

	[Fact]
	public async Task AnEpisode_FromTheBeginning_KeepsItsPlaceInTheSeries_AtZero()
	{
		ServeEpisodes();

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _episodes[3].Id, Type = BaseItemDto_Type.Episode, SeriesId = _seriesId }, null, fromBeginning: true);

		Assert.Equal(Ids(_episodes), request!.ItemIds);
		Assert.Equal(3, request.StartIndex);
		Assert.Equal(0L, request.StartPositionTicks);
	}

	[Fact]
	public async Task AnItemThatDoesNotSayWhatItIs_IsLookedUpFirst_AndOnlyOnce()
	{
		var id = Guid.NewGuid();
		_client.Setup(x => x.GetItem(id)).ReturnsAsync(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 9 } });

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = id }, null);

		Assert.Equal(9L, request!.StartPositionTicks);
		_client.Verify(x => x.GetItem(id), Times.Once);
	}

	[Fact]
	public async Task AnEpisodeThatDoesNotSayItsSeries_IsLookedUpFirst()
	{
		ServeEpisodes();
		_client.Setup(x => x.GetItem(_episodes[2].Id!.Value)).ReturnsAsync(_episodes[2]);

		var request = await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _episodes[2].Id, Type = BaseItemDto_Type.Episode }, null);

		Assert.Equal(2, request!.StartIndex);
		Assert.Equal(Ids(_episodes), request.ItemIds);
	}

	[Fact]
	public async Task EpisodesThatCannotBeLoaded_AreAFailure_NotNothingToPlay()
	{
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).ReturnsAsync((BaseItemDtoQueryResult?)null);

		var error = await Assert.ThrowsAsync<MpvQueueException>(() => MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _seriesId, Type = BaseItemDto_Type.Series }, null));

		Assert.Equal("The episodes could not be loaded from the server.", error.Message);
	}

	[Fact]
	public async Task AMovieThatCannotBeLoaded_IsAFailure()
	{
		var id = Guid.NewGuid();
		_client.Setup(x => x.GetItem(id)).ReturnsAsync((BaseItemDto?)null);

		await Assert.ThrowsAsync<MpvQueueException>(() => MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie }, null));
	}

	[Fact]
	public async Task ASeriesWithoutEpisodes_IsNothingToPlay()
	{
		ServeEpisodes([]);

		Assert.Null(await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = _seriesId, Type = BaseItemDto_Type.Series }, null));
	}

	[Theory]
	[InlineData(BaseItemDto_Type.BoxSet)]
	[InlineData(BaseItemDto_Type.Person)]
	public async Task AnotherType_IsNothingToPlay_AsWithFluentFinsOwnPlaylist(BaseItemDto_Type type)
	{
		Assert.Null(await MpvQueue.BuildAsync(_client.Object, new BaseItemDto { Id = Guid.NewGuid(), Type = type }, null));
		_client.VerifyNoOtherCalls();
		Assert.Null(await MpvQueue.StartAsync(_client.Object, new BaseItemDto { Id = Guid.NewGuid(), Type = type }, null));
	}

	// -- Nixie 1.13 (start): an episode's play goes out before its series' episodes are read --------------------------------

	private BaseItemDto PageEpisode(int n) => new() { Id = _episodes[n].Id, Type = BaseItemDto_Type.Episode, SeriesId = _seriesId };

	private void ServeItem(int n) => _client.Setup(x => x.GetItem(_episodes[n].Id!.Value)).ReturnsAsync(_episodes[n]);

	[Fact]
	public async Task AnEpisode_StartsAlone_FromItsOwnResumePoint_BeforeTheEpisodesAreRead()
	{
		var episodes = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).Returns(episodes.Task);
		ServeItem(3);

		var start = await MpvQueue.StartAsync(_client.Object, PageEpisode(3), new PlaybackSelection(1, 2)).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal([_episodes[3].Id!.Value.ToString("N")], start!.First.ItemIds);
		Assert.Equal(0, start.First.StartIndex);
		Assert.Equal(4000L, start.First.StartPositionTicks);
		Assert.Equal((1, 2), (start.First.AudioStreamIndex, start.First.SubtitleStreamIndex));
		Assert.True(start.First.QueueFollows);
		Assert.NotNull(start.Rest);
		Assert.False(start.Rest.IsCompleted, "the episodes are still being read");
		_client.Verify(x => x.GetSeriesEpisodes(_seriesId), Times.Once); // asked for at once, beside the item

		episodes.SetResult(new BaseItemDtoQueryResult { Items = _episodes });
		var rest = await start.Rest;
		Assert.Equal(Ids(_episodes), rest.ItemIds);
		Assert.Equal(3, rest.Index);
		Assert.Null(rest.Problem);
	}

	[Fact]
	public async Task AnEpisode_FromTheBeginning_StartsAloneAtZero()
	{
		ServeEpisodes();
		ServeItem(2);

		var start = await MpvQueue.StartAsync(_client.Object, PageEpisode(2), null, fromBeginning: true);

		Assert.Equal(0L, start!.First.StartPositionTicks);
		Assert.Equal(2, (await start.Rest!).Index);
	}

	[Theory]
	[InlineData(null, null, true)]
	[InlineData(1, null, true)] // one index: not the page's own pick of both tracks
	[InlineData(1, 2, false)] // both: the backend asks nothing
	public async Task OnSilo_AShowsPlay_BeginsReadingItsAudio_AsItGoesOut(int? audio, int? subtitle, bool read)
	{
		// Nixie 1.14 (1.13's known issue: every Silo episode start waited for it): the backend's get_audio_pref, asked once the
		// episode is read, joins this read, begun before the episode is even looked up
		var asked = new List<Guid>();
		_client.As<ISiloAudioPrefs>().Setup(x => x.GetAudioPrefAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
			.Callback((Guid series, CancellationToken _) => asked.Add(series)).ReturnsAsync((true, (SiloAudioPref?)null));
		var item = new TaskCompletionSource<BaseItemDto?>();
		_client.Setup(x => x.GetItem(_episodes[1].Id!.Value)).Returns(item.Task);
		ServeEpisodes();

		var start = MpvQueue.StartAsync(_client.Object, PageEpisode(1), audio is null && subtitle is null ? null : new PlaybackSelection(audio, subtitle));

		Assert.Equal(read ? [_seriesId] : [], asked); // the episode still being looked up
		item.SetResult(_episodes[1]);
		Assert.NotNull(await start.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(read ? 1 : 0, asked.Count); // once
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-n1): the backend asks nothing for an episode with one audio track or none (test_track_choices), so the read
	/// begun beside the play isn't either, when the page's record shows it; any version with more, or a record that doesn't say: read.
	/// </summary>
	[Theory]
	[InlineData("one track", false)]
	[InlineData("none", false)]
	[InlineData("two tracks", true)]
	[InlineData("versions of one and two", true)]
	[InlineData("versions of one each", false)]
	[InlineData("a version that doesn't say", true)]
	[InlineData("no streams said", true)]
	public async Task OnSilo_AnEpisodeWithOneAudioTrack_BeginsNoAudioRead(string streams, bool read)
	{
		var asked = new List<Guid>();
		_client.As<ISiloAudioPrefs>().Setup(x => x.GetAudioPrefAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
			.Callback((Guid series, CancellationToken _) => asked.Add(series)).ReturnsAsync((true, (SiloAudioPref?)null));
		ServeItem(1);
		ServeEpisodes();
		static MediaStream Video() => new() { Type = MediaStream_Type.Video, Index = 0 };
		static MediaStream Audio(int index) => new() { Type = MediaStream_Type.Audio, Index = index };
		static MediaSourceInfo Version(params MediaStream[] of) => new() { MediaStreams = [.. of] };
		var episode = PageEpisode(1);
		switch (streams)
		{
			case "one track": episode.MediaStreams = [Video(), Audio(1)]; break;
			case "none": episode.MediaStreams = [Video()]; break;
			case "two tracks": episode.MediaStreams = [Video(), Audio(1), Audio(2)]; break;
			case "versions of one and two": episode.MediaSources = [Version(Video(), Audio(1)), Version(Video(), Audio(1), Audio(2))]; break;
			case "versions of one each": episode.MediaSources = [Version(Video(), Audio(1)), Version(Video(), Audio(1))]; break;
			case "a version that doesn't say": episode.MediaSources = [Version(Video(), Audio(1)), new MediaSourceInfo()]; break;
		}

		Assert.NotNull(await MpvQueue.StartAsync(_client.Object, episode, null).WaitAsync(TimeSpan.FromSeconds(5)));

		Assert.Equal(read ? [_seriesId] : [], asked);
	}

	public static TheoryData<string> RestFailures =>["no answer", "a failure", "not in the list", "no episodes"];

	[Theory]
	[MemberData(nameof(RestFailures))]
	public async Task EpisodesThatCannotBeHad_LeaveTheEpisodeAlone_AndSaySo(string how)
	{
		ServeItem(1);
		var setup = _client.Setup(x => x.GetSeriesEpisodes(_seriesId));
		switch (how)
		{
			case "no answer": setup.ReturnsAsync((BaseItemDtoQueryResult?)null); break;
			case "a failure": setup.ThrowsAsync(new HttpRequestException("refused")); break;
			case "not in the list": setup.ReturnsAsync(new BaseItemDtoQueryResult { Items = [_episodes[0], _episodes[2]] }); break;
			default: setup.ReturnsAsync(new BaseItemDtoQueryResult { Items = [] }); break;
		}

		var start = await MpvQueue.StartAsync(_client.Object, PageEpisode(1), null, retryPause: TimeSpan.FromMilliseconds(10));
		var rest = await start!.Rest!;

		Assert.True(start.First.QueueFollows, "the play went out all the same");
		Assert.Equal([_episodes[1].Id!.Value.ToString("N")], rest.ItemIds);
		Assert.Equal(0, rest.Index);
		Assert.NotNull(rest.Problem);
		// Nixie 1.14: a read that failed is asked again once; still failing, Next says so. An answer that holds no such episode isn't
		var failed = how is "no answer" or "a failure";
		Assert.Equal(failed, rest.Unloaded);
		_client.Verify(x => x.GetSeriesEpisodes(_seriesId), Times.Exactly(failed ? 2 : 1));
	}

	[Theory]
	[InlineData("no answer")]
	[InlineData("a failure")]
	public async Task EpisodesThatFailOnce_AreAskedAgain_InTheBackground_AndTheRestComes(string how)
	{
		// Nixie 1.14 (1.13's known issue: one failed read left the episode with no Next, and the list was never read again)
		ServeItem(1);
		var asks = 0;
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).Returns(() => ++asks == 1
			? how == "no answer" ? Task.FromResult<BaseItemDtoQueryResult?>(null) : Task.FromException<BaseItemDtoQueryResult?>(new HttpRequestException("refused"))
			: Task.FromResult<BaseItemDtoQueryResult?>(new BaseItemDtoQueryResult { Items = _episodes }));

		var start = await MpvQueue.StartAsync(_client.Object, PageEpisode(1), null, retryPause: TimeSpan.FromMilliseconds(200));
		Assert.True(start!.First.QueueFollows, "the episode went out at once");
		Assert.False(start.Rest!.IsCompleted, "the second ask waits its pause, the episode playing meanwhile");
		var rest = await start.Rest.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(2, asks);
		Assert.Equal(Ids(_episodes), rest.ItemIds);
		Assert.Equal(1, rest.Index);
		Assert.Null(rest.Problem);
		Assert.False(rest.Unloaded);
	}

	[Fact]
	public async Task APlayerLeftBeforeTheSecondAsk_IsNotAskedForItAgain()
	{
		// Nixie 1.14 (the review's Minor 3): the second ask ran after the player was left
		ServeItem(1);
		var asks = 0;
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).Returns(() =>
		{
			asks++;
			return Task.FromResult<BaseItemDtoQueryResult?>(null);
		});
		using var left = new CancellationTokenSource();

		var start = await MpvQueue.StartAsync(_client.Object, PageEpisode(1), null, retryPause: TimeSpan.FromSeconds(30), left: left.Token);
		Assert.False(start!.Rest!.IsCompleted, "the second ask waits its pause");
		left.Cancel(); // the player closes
		var rest = await start.Rest.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(1, asks);
		Assert.Equal([BridgePlayRequest.ToBridgeId(_episodes[1].Id!.Value)], rest.ItemIds);
		Assert.False(rest.Unloaded, "nothing to say: no one is watching");
	}

	[Fact]
	public async Task AnEpisodeThatCannotBeLookedUp_StartsWithTheWholeQueue_AsBefore()
	{
		ServeEpisodes();
		_client.Setup(x => x.GetItem(_episodes[2].Id!.Value)).ReturnsAsync((BaseItemDto?)null);

		var start = await MpvQueue.StartAsync(_client.Object, PageEpisode(2), null);

		Assert.Null(start!.Rest);
		Assert.False(start.First.QueueFollows);
		Assert.Equal(Ids(_episodes), start.First.ItemIds);
		Assert.Equal(2, start.First.StartIndex);
		Assert.Equal(3000L, start.First.StartPositionTicks);
		_client.Verify(x => x.GetSeriesEpisodes(_seriesId), Times.Once);
	}

	[Fact]
	public async Task AnEpisodeNeitherLookedUpNorListed_IsAFailure()
	{
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).ReturnsAsync((BaseItemDtoQueryResult?)null);
		_client.Setup(x => x.GetItem(_episodes[2].Id!.Value)).ReturnsAsync((BaseItemDto?)null);

		var error = await Assert.ThrowsAsync<MpvQueueException>(() => MpvQueue.StartAsync(_client.Object, PageEpisode(2), null));

		Assert.Equal("The episodes could not be loaded from the server.", error.Message);
	}

	[Theory]
	[InlineData(BaseItemDto_Type.Season)]
	[InlineData(BaseItemDto_Type.Series)]
	public async Task ASeasonOrASeries_StartsAsBefore_TheListSaysWhere(BaseItemDto_Type type)
	{
		ServeEpisodes();
		var item = type == BaseItemDto_Type.Series
			? new BaseItemDto { Id = _seriesId, Type = type }
			: new BaseItemDto { Id = Guid.NewGuid(), Type = type, SeriesId = _seriesId };

		var start = await MpvQueue.StartAsync(_client.Object, item, null);

		Assert.Null(start!.Rest);
		Assert.Equal(await MpvQueue.BuildAsync(_client.Object, item, null) is { } built ? built.ItemIds : null, start.First.ItemIds);
		Assert.Equal(2, start.First.StartIndex);
		Assert.False(start.First.QueueFollows);
	}

	// Nixie 1.23.1 (Play on a long series): a queue that starts at its first item went out whole, and the backend, finding nothing
	// behind the item, read the series' episodes again to put the earlier ones in (there are none): 400 episodes twice
	[Theory]
	[InlineData(BaseItemDto_Type.Season)]
	[InlineData(BaseItemDto_Type.Series)]
	public async Task ASeriesFromItsFirstEpisode_GoesOutAsThatEpisode_TheRestBehindIt_SoTheBackendReadsNothing(BaseItemDto_Type type)
	{
		List<BaseItemDto> episodes = [.. Enumerable.Range(1, 400).Select(n => new BaseItemDto
		{
			Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, SeriesId = _seriesId, ParentIndexNumber = 1 + (n - 1) / 20, IndexNumber = 1 + (n - 1) % 20,
			UserData = new UserItemDataDto { Played = false },
		})];
		_client.Setup(x => x.GetSeriesEpisodes(_seriesId)).ReturnsAsync(new BaseItemDtoQueryResult { Items = episodes });
		var item = type == BaseItemDto_Type.Series
			? new BaseItemDto { Id = _seriesId, Type = type }
			: new BaseItemDto { Id = Guid.NewGuid(), Type = type, SeriesId = _seriesId };

		var start = await MpvQueue.StartAsync(_client.Object, item, null);

		Assert.Equal([BridgePlayRequest.ToBridgeId(episodes[0].Id!.Value)], start!.First.ItemIds);
		Assert.Equal(0, start.First.StartIndex);
		Assert.True(start.First.QueueFollows, "the queue is the UI's: the backend asks the server for no episodes");
		Assert.NotNull(start.Rest);
		Assert.True(start.Rest!.IsCompleted, "nothing more is read for it");
		var rest = await start.Rest;
		Assert.Equal(Ids(episodes), rest.ItemIds);
		Assert.Equal(0, rest.Index);
		Assert.Null(rest.Problem);
		_client.Verify(x => x.GetSeriesEpisodes(_seriesId), Times.Once);
	}

	[Fact]
	public async Task AMovie_StartsAsBefore()
	{
		var id = Guid.NewGuid();
		_client.Setup(x => x.GetItem(id)).ReturnsAsync(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 5 } });

		var start = await MpvQueue.StartAsync(_client.Object, new BaseItemDto { Id = id, Type = BaseItemDto_Type.Movie }, null);

		Assert.Null(start!.Rest);
		Assert.Equal([id.ToString("N")], start.First.ItemIds);
		Assert.Equal(5L, start.First.StartPositionTicks);
		_client.Verify(x => x.GetSeriesEpisodes(It.IsAny<Guid>()), Times.Never);
	}
}
