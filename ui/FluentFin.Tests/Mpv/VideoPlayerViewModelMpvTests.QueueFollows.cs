using System.Diagnostics;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.13 (start): an episode's Play waited for the series' whole list (up to 250 episodes; 76 to 1,367 ms on the
/// owner's server, one request a season on Silo) before the player was told anything. Now the episode goes out alone, with
/// its own resume point, and says <c>queueFollows</c>; the rest of its queue goes to the player with <c>set_queue</c> when it
/// comes (docs/BRIDGE.md §4), and from then on its items are this page's.
/// </summary>
public sealed partial class VideoPlayerViewModelMpvTests
{
	[Fact]
	public async Task AnEpisode_IsPlayedBeforeItsSeriesListComes_ThenGetsTheRest()
	{
		var library = new FakeLibrary(_client);
		var show = library.AddSeries(seasons: 13, episodesPerSeason: 20);
		var list = new TaskCompletionSource();
		library.EpisodesGate = list.Task;
		var episode = show.Episodes[125];
		var vm = CreateViewModel();

		var watch = Stopwatch.StartNew();
		await vm.OnNavigatedTo(new PlaybackRequest(FakeLibrary.PageCopy(episode), new PlaybackSelection(1, 2))).WaitAsync(TimeSpan.FromSeconds(10));
		_output.WriteLine($"navigation to play, the list held: {watch.ElapsedMilliseconds} ms");

		Assert.Equal(["set_fullscreen", "play"], _backend.Commands);
		var play = _backend.Args("play");
		Assert.Equal([episode.Id!.Value.ToString("N")], play["itemIds"]!.AsArray().Select(x => (string?)x));
		Assert.Equal(126_000L, (long?)play["startPositionTicks"]); // the server's resume point, not the page's
		Assert.Equal((1, 2), ((int?)play["audioStreamIndex"], (int?)play["subtitleStreamIndex"]));
		Assert.True((bool?)play["queueFollows"]);
		Assert.True(vm.IsMpvVideoVisible);
		Assert.False(vm.RestOfQueueHandedOver.IsCompleted, "the list is still coming");

		list.SetResult();
		await vm.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(["set_fullscreen", "play", "set_queue"], _backend.Commands);
		var queue = _backend.Args("set_queue");
		Assert.Equal(show.Episodes.Select(x => x.Id!.Value.ToString("N")), queue["itemIds"]!.AsArray().Select(x => (string?)x));
		Assert.Equal(125, (int?)queue["index"]);
		Assert.Single(_backend.AllCommands, x => x == "set_queue");
		Assert.All(_pageLog.Entries, x => Assert.True(x.Level <= LogLevel.Information, $"{x.Level}: {x.Message}"));
	}

	[Fact]
	public async Task OnceTheRestIsIn_ItsNextEpisodePlayingIsThisPagesPlayback()
	{
		var library = new FakeLibrary(_client);
		var show = library.AddSeries(seasons: 1, episodesPerSeason: 13);
		var list = new TaskCompletionSource();
		library.EpisodesGate = list.Task;
		var vm = CreateViewModel();
		await vm.OnNavigatedTo(FakeLibrary.PageCopy(show.Episodes[3])).WaitAsync(TimeSpan.FromSeconds(10)); // a play held for the list: fails, never hangs

		// before: the next episode is not this page's (the playback of a page before it, say)
		await PushState(vm, "playing", show.Episodes[4].Id!.Value);
		await PushState(vm, "idle", null);
		_navigation.Verify(x => x.GoBack(), Times.Never);

		list.SetResult();
		await vm.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));
		// the backend played on to the next episode, which then ended: the page's playback is over
		await PushState(vm, "playing", show.Episodes[4].Id!.Value);
		await PushState(vm, "idle", null);

		_navigation.Verify(x => x.GoBack(), Times.Once);
	}

	public static TheoryData<string> ListFailures => ["no answer", "not in the list"];

	[Theory]
	[MemberData(nameof(ListFailures))]
	public async Task AListThatCannotBeHad_StillEndsTheBackendsWait_WithTheEpisodeAlone(string how)
	{
		var library = new FakeLibrary(_client) { FailEpisodes = how == "no answer" };
		var show = library.AddSeries(seasons: 2, episodesPerSeason: 13);
		var stray = how == "not in the list" ? library.AddMovie() : null;
		var episode = FakeLibrary.PageCopy(show.Episodes[14]);
		if (stray is not null)
		{
			// an episode the series' list does not hold (the server's list and the item disagree)
			episode = new BaseItemDto { Id = stray.Id, Type = BaseItemDto_Type.Episode, SeriesId = show.Series.Id };
		}

		var vm = CreateViewModel();
		await vm.OnNavigatedTo(episode);
		await vm.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Null(vm.MpvMessage);
		Assert.Equal(["set_fullscreen", "play", "set_queue"], _backend.Commands);
		var queue = _backend.Args("set_queue");
		Assert.Equal([episode.Id!.Value.ToString("N")], queue["itemIds"]!.AsArray().Select(x => (string?)x));
		Assert.Equal(0, (int?)queue["index"]);
		Assert.Contains(_pageLog.Messages, x => x.StartsWith("[perf] play (generation 1): the rest of the queue, 1 item(s)", StringComparison.Ordinal) && x.EndsWith(": it plays alone)", StringComparison.Ordinal));
	}

	[Fact]
	public async Task APageLeftBeforeTheListComes_SendsNoRest()
	{
		var library = new FakeLibrary(_client);
		var show = library.AddSeries(seasons: 2, episodesPerSeason: 13);
		var list = new TaskCompletionSource();
		library.EpisodesGate = list.Task;
		var vm = CreateViewModel();
		await vm.OnNavigatedTo(FakeLibrary.PageCopy(show.Episodes[2])).WaitAsync(TimeSpan.FromSeconds(10));

		await vm.OnNavigatedFrom();
		list.SetResult();
		await vm.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(["set_fullscreen", "play", "stop"], _backend.Commands);
	}

	[Fact]
	public async Task ANewerPageBeforeTheListComes_GetsNoneOfTheOldRest()
	{
		var library = new FakeLibrary(_client);
		var show = library.AddSeries(seasons: 2, episodesPerSeason: 13);
		var movie = library.AddMovie();
		var list = new TaskCompletionSource();
		library.EpisodesGate = list.Task;
		var oldPage = CreateViewModel();
		await oldPage.OnNavigatedTo(FakeLibrary.PageCopy(show.Episodes[2])).WaitAsync(TimeSpan.FromSeconds(10));

		await CreateViewModel().OnNavigatedTo(movie);
		list.SetResult();
		await oldPage.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.DoesNotContain("set_queue", _backend.Commands);
		Assert.Equal(movie.Id!.Value.ToString("N"), (string?)_backend.Args("play")["itemIds"]![0]);
	}

	[Fact]
	public async Task ABackendThatDoesNotKnowSetQueue_PlaysOn_AndTheRefusalIsOnlyLogged()
	{
		// an older backend answers unknown_cmd: the episode plays alone, as a film does
		var show = new FakeLibrary(_client).AddSeries(seasons: 1, episodesPerSeason: 13);
		_backend.CommandFailure = ("set_queue", new BridgeCommandException("set_queue", "unknown_cmd", null));
		var vm = CreateViewModel();

		await vm.OnNavigatedTo(FakeLibrary.PageCopy(show.Episodes[0]));
		await vm.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Null(vm.MpvMessage);
		Assert.True(vm.IsMpvVideoVisible);
		Assert.Contains(_pageLog.Entries, x => x.Level == LogLevel.Warning && x.Message.StartsWith("'set_queue' was not taken by the mpv backend", StringComparison.Ordinal));
	}
}
