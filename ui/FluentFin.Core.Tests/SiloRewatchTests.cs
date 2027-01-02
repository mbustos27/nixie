using System.Diagnostics;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Moq;
using static FluentFin.Core.Tests.RewatchSilo;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.25.3: when the episodes a profile finished last are a run through their show (<see cref="SiloRewatch"/>; Nixie TV's cases).</summary>
public sealed class SiloRewatchRuleTests
{
	private const long Hour = 3_600_000;
	private const long Day = 24 * Hour;

	private static string E(int season, int number) => Ep(5, season, number);

	private static SiloRewatch.Watch Watch(string id, long at, bool completed = true, bool byHand = false) => new(id, at, completed, byHand);

	// the run's last episode; the last watch is the newest finished unless given
	private static string? Run(SiloRewatch.Watch? watch, params (string, long)[] finished)
	{
		if (SiloRewatch.Shows(finished) is not [var show, ..])
		{
			return null;
		}

		return SiloRewatch.Run(show.Done, watch ?? Watch(show.Done[0].Id, show.Done[0].At))?.Id;
	}

	[Fact]
	public void TwoEpisodesFinishedInOrder_AreARun_FromAnySeason()
	{
		Assert.Equal(E(1, 2), Run(null, (E(1, 2), 100 * Day), (E(1, 1), 100 * Day - Hour), (E(9, 9), 0)));
		Assert.Equal(E(4, 2), Run(null, (E(9, 9), 0), (E(4, 1), 99 * Day), (E(4, 2), 100 * Day)));
		Assert.Equal(E(4, 5), Run(null, (E(4, 5), 100 * Day), (E(4, 3), 99 * Day), (E(4, 4), 0))); // one skipped
	}

	[Fact]
	public void OneOldEpisode_AndTheFirstOfARewatch_AreNone()
	{
		Assert.Null(Run(null, (E(4, 1), 100 * Day), (E(9, 9), 90 * Day), (E(9, 8), 89 * Day)));
		Assert.Null(Run(null, (E(4, 1), 100 * Day), (E(4, 2), 99 * Day)));
		Assert.Null(Run(null, (E(4, 1), 100 * Day)));
		Assert.Null(Run(null, (E(4, 1), 100 * Day), (E(2, 3), 99 * Day)));
		Assert.Null(Run(null, (E(4, 2), 100 * Day), (E(4, 1), 60 * Day))); // months apart
	}

	[Fact]
	public void OverASeasonsEdge_ARunUnlessOneBetweenWasFinished()
	{
		(string, long)[] edge = [(E(5, 1), 100 * Day), (E(4, 9), 99 * Day), (E(4, 8), 0)];
		Assert.Equal(E(5, 1), Run(null, edge));
		Assert.Null(Run(null, [.. edge, (E(4, 10), 0)]));
	}

	[Fact]
	public void EpisodesDatedAlike_WereMarkedByHand()
	{
		var season = Enumerable.Range(1, 10).Select(x => (E(4, x), 100 * Day + x * 1_000)).ToArray();
		Assert.Null(Run(Watch(E(4, 10), 100 * Day + 10_000, byHand: true), season));
		Assert.Null(Run(null, [(E(5, 1), 101 * Day), .. season]));
		Assert.Equal(E(5, 2), Run(null, [(E(5, 2), 101 * Day + Hour), (E(5, 1), 101 * Day), .. season]));
		Assert.Null(Run(Watch(E(4, 2), 100 * Day, byHand: true), (E(4, 2), 100 * Day), (E(4, 1), 100 * Day)));
	}

	[Fact]
	public void SpecialsAndIdsThatNameNoShow_ArePassedOver()
	{
		Assert.Equal(E(4, 2), Run(null, (E(0, 3), 101 * Day), (E(4, 2), 100 * Day), (E(4, 1), 99 * Day)));
		Assert.Empty(SiloRewatch.Shows([("local-abc", Day), ("movie-tmdb-1", Day), (E(0, 1), Day)]));
		Assert.Null(SiloEpisodeId.Of("episode-tvdb-5-99999999999-1")); // no overflow
	}

	[Fact]
	public void AnEpisodeTheLastWatchLeftUnfinished_EndsNoRun_TheOneBeforeItDoes()
	{
		(string, long)[] finished = [(E(4, 3), 100 * Day), (E(4, 2), 99 * Day), (E(4, 1), 98 * Day), (E(9, 9), 0)];
		Assert.Equal(E(4, 2), Run(Watch(E(4, 3), 99 * Day + Hour, completed: false), finished));
		Assert.Equal(E(4, 3), Run(null, finished));
		Assert.Null(SiloRewatch.Run(SiloRewatch.Shows(finished)[0].Done, null)); // no history
		Assert.Null(Run(Watch(E(4, 4), 101 * Day), finished)); // unmarked since
	}

	[Fact]
	public void OneEpisodeBetween_IsPassedOver_TwoAreNot_NorTheLastOnePlayedTwice()
	{
		(string, long)[] run = [(E(4, 3), 100 * Day), (E(4, 2), 98 * Day), (E(9, 9), 0)];
		var last = Watch(E(4, 3), 100 * Day);
		Assert.Equal(E(4, 3), Run(last, [.. run, (E(2, 5), 101 * Day)]));
		Assert.Equal(E(4, 3), Run(last, [.. run, (E(2, 5), 99 * Day)]));
		Assert.Null(Run(last, [.. run, (E(9, 8), 99 * Day), (E(9, 7), 99 * Day - Hour)]));
		Assert.Equal(E(4, 3), Run(last, [.. run, (E(4, 9), 99 * Day)])); // of the same season
		Assert.Null(Run(last, [.. run, (E(4, 4), 99 * Day)])); // E3, E4, then E3 again
	}

	[Fact]
	public void TwoEpisodesOfOneFile_AreOne()
	{
		(string, long)[] file = [(E(4, 2), 100 * Day), (E(4, 1), 100 * Day), (E(9, 9), 0)];
		var last = Watch(E(4, 1), 100 * Day);
		Assert.Null(Run(last, file));
		Assert.Equal(E(4, 2), SiloRewatch.Last(SiloRewatch.Shows(file)[0].Done, last)?.Id);
		Assert.Equal(E(4, 3), Run(null, [(E(4, 3), 101 * Day), .. file]));
		Assert.Equal(E(5, 2), Run(Watch(E(5, 1), 101 * Day), [(E(5, 2), 101 * Day), (E(5, 1), 101 * Day), .. file]));
		// one left half way, cleared a second before the next one's end
		(string, long)[] cleared = [(E(4, 2), 100 * Day), (E(4, 1), 100 * Day - 1_000), (E(9, 9), 0)];
		Assert.Equal(E(4, 2), Run(null, cleared));
		Assert.Equal(E(4, 3), Run(null, [(E(4, 3), 101 * Day), .. cleared]));
	}
}

/// <summary>
/// Nixie 1.25.3: a show watched again on Silo goes on with its next episode, on Home's Next up, a show's Next up and its Play, in both of
/// Silo's Next Up modes, through the app's own mapper and budget. Show 5 has five seasons of three episodes seen long ago and a sixth,
/// unwatched, which is Silo's next; shows 4 and 6 are first watches around it.
/// </summary>
[Collection(ItemUserDataCollection.Name)] // 1.26: with SiloStartOverTests: HomeReads.Late is heard by all, and both read one home
public sealed class SiloRewatchTests : IDisposable
{
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private readonly RewatchSilo _silo;
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-rewatch-" + Guid.NewGuid().ToString("N"));

	private const string Finished = "/api/v2/progress";
	private const string History = "/api/v2/history";
	private const string SeasonFour = "/api/v2/catalog/items/season-tvdb-5-4/episodes";

	public SiloRewatchTests()
	{
		_silo = new RewatchSilo(_budget);
		_client = new SiloClient(_log) { RewatchWait = TimeSpan.FromSeconds(20) }; // a busy PC: the wait has its own test
		_client.BeginCatalog(_silo.Read, _budget, new SiloIds(_folder, "qa-server"), usePictures: false);
		FirstWatch(4);
		for (var season = 1; season <= 6; season++)
		{
			for (var n = 1; n <= 3; n++)
			{
				_silo.Add(5, season, n);
				if (season < 6)
				{
					_silo.Finish(E(season, n), DaysAgo(200 - season * 3 - n));
				}
			}
		}

		FirstWatch(6);
	}

	public void Dispose()
	{
		_client.EndCatalog();
		TestFolder.Delete(_folder);
	}

	private void FirstWatch(int show)
	{
		for (var n = 1; n <= 3; n++)
		{
			_silo.Add(show, 1, n);
		}

		_silo.Finish(Ep(show, 1, 1), DaysAgo(3));
		_silo.Finish(Ep(show, 1, 2), DaysAgo(2));
	}

	private static string E(int season, int number) => Ep(5, season, number);

	private static Guid IdOf(string id) => SiloIds.Compat(SiloIdKind.Item, id);

	private static readonly BaseItemDto Show = new() { Id = IdOf("series-tvdb-5"), Type = BaseItemDto_Type.Series, Name = "Show 5" };

	private async Task<List<string?>> Row(bool separate)
	{
		_silo.Separate = separate;
		return [.. (await _client.GetNextUp())!.Items!.Select(x => x.Name)];
	}

	/// <summary>Show 5's card on Home, the same in both modes; the first watches keep their places around it.</summary>
	private async Task<string?> UpNext()
	{
		var combined = await Row(false);
		Assert.Equal(3, combined.Count);
		Assert.Equal((Ep(4, 1, 3), Ep(6, 1, 3)), (combined[0], combined[2]));
		Assert.Equal(combined, await Row(true));
		_silo.Separate = false;
		return combined[1];
	}

	/// <summary>What the page's Next up and its Play name; they must agree.</summary>
	private async Task<string?> PagePlays()
	{
		var next = (await _client.GetNextUp(Show))!.Items!.SingleOrDefault()?.Name;
		var target = ItemPlay.For(Show, (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items);
		Assert.Equal(next, target.Episode?.Name);
		if (target.Episode is { } episode)
		{
			Assert.Equal($"{(episode.UserData!.PlaybackPositionTicks > 0 ? "Resume" : "Play")} S{episode.ParentIndexNumber} E{episode.IndexNumber}", target.Label);
			Assert.Equal(episode.Id, target.EpisodeId);
		}

		return next;
	}

	private async Task Both(string? expected)
	{
		Assert.Equal(expected, await UpNext());
		Assert.Equal(expected, await PagePlays());
	}

	private void Again(double daysAgo, params string[] episodes)
	{
		for (var i = 0; i < episodes.Length; i++)
		{
			_silo.Finish(episodes[i], DaysAgo(daysAgo).AddHours(i));
		}
	}

	[Theory]
	[InlineData(1)]
	[InlineData(4)]
	public async Task AShowWatchedAgain_GoesOnWithItsNextEpisode(int season)
	{
		Again(50, E(season, 1), E(season, 2));
		await Both(E(season, 3));

		// the player's queue starts there too
		var episodes = (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items!;
		Assert.Equal(E(season, 3), episodes[ItemPlay.StartIndex(episodes)].Name);
		ItemPlay.Forget(episodes); // a mark on this PC: what was said before no longer stands
		Assert.Equal(E(6, 1), episodes[ItemPlay.StartIndex(episodes)].Name);
	}

	[Fact]
	public async Task AfterASeasonsLast_TheNextSeasonsFirst_AndAtTheUnwatchedOneSilosAgain()
	{
		Again(50, E(4, 2), E(4, 3));
		await Both(E(5, 1));
		Again(40, E(4, 3), E(5, 1));
		await Both(E(5, 2));
		Again(30, E(5, 2), E(5, 3));
		await Both(E(6, 1));
	}

	[Fact]
	public async Task OneOldEpisode_AFirstWatch_AndASeasonMarkedByHand_LeaveSilosAnswer()
	{
		await Both(E(6, 1)); // a first watch in order, at a season's end
		Again(50, E(4, 1));
		await Both(E(6, 1));
		foreach (var episode in _silo.Episodes.Where(x => x.Show == 5 && x.Season == 4))
		{
			episode.Played = false;
		}

		_silo.MarkSeason(5, 4, DaysAgo(1));
		await Both(E(6, 1));
	}

	[Fact]
	public async Task AnEpisodeStartedInARewatch_ThenRemovedFromContinueWatching_IsOffered_NotSkipped()
	{
		_silo.Finish(E(4, 1), DaysAgo(5));
		_silo.Finish(E(4, 2), DaysAgo(4));
		_silo.Leave(E(4, 3), DaysAgo(3));
		Assert.Equal(E(4, 3), await PagePlays()); // under way: resumed
		Assert.Equal([Ep(4, 1, 3), Ep(6, 1, 3)], await Row(false));
		_silo.Remove(E(4, 3), DaysAgo(2));
		await Both(E(4, 3));
		_silo.Finish(E(4, 3), DaysAgo(1));
		await Both(E(5, 1));
	}

	[Fact]
	public async Task AnOldEpisodeRemoved_OneLeftHalfWay_AndASpecial_BreakNoRewatch()
	{
		_silo.Add(5, 0, 1);
		_silo.Leave(E(2, 2), DaysAgo(9));
		_silo.Finish(E(4, 1), DaysAgo(8));
		_silo.Leave(E(4, 2), DaysAgo(7));
		_silo.Remove(E(2, 2), DaysAgo(6.5));
		_silo.Finish(E(4, 3), DaysAgo(6)); // clears and dates E2
		await Both(E(5, 1));
		_silo.Finish(E(0, 1), DaysAgo(5));
		_silo.Finish(E(5, 1), DaysAgo(4));
		await Both(E(5, 2));
	}

	[Fact]
	public async Task AWatchedEpisode_LeftAMinuteIn_IsNotOneFinishedLast()
	{
		_silo.Finish(E(4, 1), DaysAgo(5));
		_silo.Finish(E(4, 2), DaysAgo(4));
		_silo.Leave(E(2, 2), DaysAgo(1)); // still marked watched, so in the finished list too, dated at its spot
		var show = Assert.Single(await _client.FinishedLatelyAsync(_client.HomeSession!, CancellationToken.None), x => x.Series == "series-tvdb-5");
		Assert.Equal(E(4, 2), show.Done[0].Id);
	}

	[Fact]
	public async Task TwoEpisodesOfOneFile_AreOneWatch()
	{
		_silo.Finish(E(4, 1), DaysAgo(9), with: E(4, 2));
		await Both(E(6, 1)); // a rewatch's first
		_silo.Finish(E(4, 3), DaysAgo(8));
		await Both(E(5, 1));
		_silo.Finish(E(5, 1), DaysAgo(7), with: E(5, 2));
		await Both(E(5, 3));
	}

	[Fact]
	public async Task AShowWithNothingUnwatched_IsAddedBesideSilosOwnRow_AndItsPageFollowsARun()
	{
		_silo.Finish(E(6, 1), DaysAgo(99));
		_silo.Finish(E(6, 2), DaysAgo(98));
		_silo.Finish(E(6, 3), DaysAgo(97));
		Assert.Null(await PagePlays());
		_silo.Finish(E(1, 1), DaysAgo(5));
		Assert.Equal([Ep(4, 1, 3), Ep(6, 1, 3), E(1, 2)], await Row(true));
		Assert.Equal([Ep(4, 1, 3), Ep(6, 1, 3)], await Row(false)); // Silo lists nothing of it in the combined mode
		_silo.Finish(E(1, 2), DaysAgo(4));
		Assert.Equal(E(1, 3), await PagePlays());
		Again(3, E(6, 2), E(6, 3));
		Assert.Null(await PagePlays()); // the show's end
		Assert.Equal(2, (await Row(true)).Count);
	}

	[Fact]
	public async Task ShowsWithNothingToCorrect_KeepNoRewatchOut_AndKnownShowsCostNothingMore()
	{
		Again(50, E(4, 1), E(4, 2));
		for (var show = 11; show <= 15; show++) // first watches at a season's end
		{
			for (var n = 1; n <= 3; n++)
			{
				_silo.Add(show, 1, n);
				_silo.Finish(Ep(show, 1, n), DaysAgo(4 - n));
			}

			_silo.Add(show, 2, 1);
		}

		foreach (var separate in new[] { false, true })
		{
			Assert.Contains(E(4, 3), await Row(separate));
		}

		await Row(false);
		await Row(false);
		_silo.Asked.Clear();
		Assert.Contains(E(4, 3), await Row(false));
		Assert.DoesNotContain(_silo.Asked, x => x.EndsWith("/episodes", StringComparison.Ordinal) || x == History);
		Assert.Equal(1, _silo.Count(Finished));
	}

	[Fact]
	public async Task WithRewatchingLeftOut_NothingIsAskedForIt()
	{
		Again(50, E(4, 1), E(4, 2));
		_client.RewatchSettings = Mock.Of<ISettings>(x => x.LeaveOutRewatching == true);
		await Both(E(6, 1));
		Assert.Equal(0, _silo.Count(Finished) + _silo.Count(History));
	}

	[Theory]
	[InlineData(Finished)]
	[InlineData(History)]
	[InlineData(SeasonFour)]
	public async Task ABusySilo_OnARewatchsRead_IsNotWaitedFor_AndSilosAnswerStands(string path)
	{
		Again(50, E(4, 1), E(4, 2));
		var waits = new List<TimeSpan>();
		var clock = 1_000_000L;
		_budget.Ticks = () => clock;
		_budget.Delay = (wait, _) => { waits.Add(wait); return Task.CompletedTask; };
		_silo.Busy(path, TimeSpan.FromSeconds(2));
		Assert.Equal(E(6, 1), (await Row(false))[1]);
		Assert.Equal(1, _silo.Count(path)); // asked once
		clock += 5_000;
		Assert.Equal(E(6, 1), (await _client.GetNextUp(Show))!.Items![0].Name);
		Assert.Empty(waits);

		clock += 5_000;
		_silo.Before.Clear();
		Assert.Equal(E(4, 3), (await Row(false))[1]); // then the rewatch
	}

	[Fact]
	public async Task WhileTheAccountIsPaused_NothingIsBegunForARewatch()
	{
		Again(50, E(4, 1), E(4, 2));
		_silo.Before["/api/v2/catalog/items/" + E(6, 1)] = _ => { _budget.HoldFor(TimeSpan.FromMinutes(1)); return Task.CompletedTask; };
		var trace = AnswerTrace.Begin();
		Assert.Equal(E(6, 1), (await _client.GetNextUp(Show))!.Items![0].Name);
		Assert.Equal(0, _silo.Count(Finished));
		Assert.Null(trace.Withheld); // and the page isn't told that something was held back
	}

	[Fact]
	public async Task ASlowRewatchRead_HoldsUpNeitherHomeNorThePage()
	{
		Assert.Equal(1.5, new SiloClient().RewatchWait.TotalSeconds);
		Again(50, E(4, 1), E(4, 2));
		_client.RewatchWait = TimeSpan.FromMilliseconds(200);
		_silo.Before[Finished] = _ => Task.Delay(TimeSpan.FromSeconds(60), CancellationToken.None); // one that doesn't even heed its token
		var watch = Stopwatch.StartNew();
		await Both(E(6, 1));
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());
	}

	[Fact]
	public async Task WhatCantBeRead_LeavesSilosAnswer()
	{
		Again(50, E(4, 1), E(4, 2));
		foreach (var path in new[] { Finished, History })
		{
			_silo.Before[path] = _ => throw new SiloException(SiloFailure.Other, 500, code: "internal");
			await Both(E(6, 1));
			_silo.Before.Clear();
		}

		_silo.Before["/api/v2/catalog/items/" + E(4, 3)] = _ => throw new SiloException(SiloFailure.Other, 500, code: "internal");
		Assert.Equal(E(6, 1), await UpNext());
		_silo.Before.Clear();
		await Both(E(4, 3));
		_silo.NoHistory();
		_silo.Finish(E(5, 1), DaysAgo(1));
		_silo.NoHistory();
		await Both(E(6, 1));
	}

	[Fact]
	public async Task AShortPlayRemovedFromContinueWatching_IsNotOneFinishedLast()
	{
		_silo.Finish(E(4, 1), DaysAgo(50));
		_silo.KeptThenRemoved(E(2, 2), DaysAgo(49.6));
		_silo.KeptThenRemoved(E(2, 1), DaysAgo(49.3)); // two: one alone would be passed over
		_silo.Finish(E(4, 2), DaysAgo(49));
		_silo.KeptThenRemoved(E(3, 1), DaysAgo(1));
		await Both(E(4, 3));
	}

	[Fact]
	public async Task AnOldEpisodeRemoved_RightBeforeSilosNext_HidesNoRewatch()
	{
		_silo[E(5, 3)].Played = false;
		_silo.Leave(E(5, 2), DaysAgo(9));
		_silo.Finish(E(4, 1), DaysAgo(8));
		_silo.Finish(E(4, 2), DaysAgo(7));
		_silo.Remove(E(5, 2), DaysAgo(1)); // Silo's next is the one after it
		await Both(E(4, 3));
	}

	[Fact]
	public async Task AHiddenShow_IsNotAddedBack_UntilItIsWatchedAgain()
	{
		Again(99, E(6, 1), E(6, 2), E(6, 3));
		_silo.Finish(E(1, 1), DaysAgo(5));
		Assert.Contains(E(1, 2), await Row(true));
		var hides = HideShow(DaysAgo(4));
		Assert.Equal([Ep(4, 1, 3), Ep(6, 1, 3)], await Row(true));

		// nor as the card it was last known by
		_silo.Busy(Finished, TimeSpan.Zero);
		Assert.Equal(2, (await Row(true)).Count);
		_silo.Before.Clear();
		Assert.Single(hides.All(_client.BaseUrl, _client.UserId));
		_silo.Finish(E(1, 2), DaysAgo(3));
		Assert.Contains(E(1, 3), await Row(true));
		Assert.Empty(hides.All(_client.BaseUrl, _client.UserId)); // its page offers no "Show again" either
	}

	private HiddenShows HideShow(DateTimeOffset at)
	{
		var hides = _client.Hides = new HiddenShows(Path.Combine(_folder, "hides"), null, null, new Journal.ManualClock(at));
		hides.Hid(_client.BaseUrl, _client.UserId, Show.Id!.Value, Guid.Empty, HomeSurface.NextUp, "");
		return hides;
	}

	/// <summary>How often Home was told of a late lookup meanwhile.</summary>
	private async Task<int> Late(Func<Task> during)
	{
		var home = HomeCache.FileKey(_client.BaseUrl, _client.UserId);
		var told = 0;
		void Heard(string of)
		{
			if (of == home)
			{
				Interlocked.Increment(ref told);
			}
		}

		HomeReads.Late += Heard;
		try
		{
			await during();
		}
		finally
		{
			HomeReads.Late -= Heard;
		}

		return told;
	}

	[Fact]
	public async Task AHiddenShowWatchedAgain_OnASlowSilo_IsShownByTheSecondRead_AndHomeIsToldOnce()
	{
		Again(99, E(6, 1), E(6, 2), E(6, 3));
		_silo.Finish(E(1, 1), DaysAgo(5));
		HideShow(DaysAgo(4));
		Assert.Equal(2, (await Row(true)).Count);
		_silo.Finish(E(1, 2), DaysAgo(3));

		_client.RewatchWait = TimeSpan.FromMilliseconds(50);
		TaskCompletionSource? held = null;
		_silo.Before[Finished] = _ => held!.Task;
		async Task<List<string?>> SlowRow()
		{
			held = new(TaskCreationOptions.RunContinuationsAsynchronously);
			var row = await Row(true);
			held.SetResult();
			await _client.RewatchesSettled.WaitAsync(TimeSpan.FromSeconds(30));
			return row;
		}

		Assert.Equal(1, await Late(async () => Assert.Equal(2, (await SlowRow()).Count)));
		Assert.Equal(0, await Late(async () =>
		{
			Assert.Equal([Ep(4, 1, 3), Ep(6, 1, 3), E(1, 3)], await SlowRow());
			Assert.Equal(3, (await SlowRow()).Count);
		}));
	}

	[Fact]
	public async Task HomeIsNotToldTwiceInARow_OfTheSameCards()
	{
		var home = HomeCache.FileKey(_client.BaseUrl, _client.UserId);
		List<SiloClient.RewatchKnown> one = [new("series-tvdb-5", null, new(), E(1, 2), 0)], other = [new("series-tvdb-5", null, new(), E(1, 3), 0)];
		Task Tell(List<SiloClient.RewatchKnown> came, List<SiloClient.RewatchKnown> shown) =>
			_client.TellLateAsync(home, Task.FromResult<List<SiloClient.RewatchKnown>?>(came), shown);

		Assert.Equal(1, await Late(async () => { await Tell(one, []); await Tell(one, []); await Tell(one, other); }));
		Assert.Equal(1, await Late(() => Tell(other, [])));
		Assert.Equal(1, await Late(() => Tell(one, other)));
		Assert.Equal(0, await Late(() => Tell(one, one))); // shown by now
		Assert.Equal(1, await Late(() => Tell(one, []))); // and gone again
	}

	[Fact]
	public async Task AShowHiddenOnAnotherDevice_WithEpisodesLeft_IsNotAdded_AndItsPageGoesOn()
	{
		Again(50, E(4, 1), E(4, 2));
		_silo.Hidden.Add(5);
		foreach (var separate in new[] { true, false, true })
		{
			Assert.Equal([Ep(4, 1, 3), Ep(6, 1, 3)], await Row(separate));
		}

		Assert.Equal(E(4, 3), await PagePlays());
		_silo.Hidden.Clear(); // watched again, or shown again
		await Both(E(4, 3));
	}

	[Theory]
	[InlineData(Finished, true)]
	[InlineData(Finished, false)]
	[InlineData(SeasonFour, false)]
	public async Task OnceShown_ASlowOrBusySilo_KeepsTheCard_WhileItsOwnNextIsTheSame(string path, bool slow)
	{
		Again(50, E(4, 1), E(4, 2));
		await Both(E(4, 3));
		if (path == SeasonFour)
		{
			_client.ForgetRewatchesForTests(); // looked up once more
		}

		if (slow)
		{
			_client.RewatchWait = TimeSpan.FromMilliseconds(100);
			_silo.Before[path] = token => Task.Delay(Timeout.Infinite, token);
		}
		else
		{
			_silo.Before[path] = _ => throw new SiloException(SiloFailure.Busy, 429, TimeSpan.Zero, code: "rate_limited");
		}

		Assert.Equal(E(4, 3), await UpNext());
		Assert.Equal(E(4, 3), (await _client.GetNextUp(Show))!.Items![0].Name);
		if (path == Finished) // the other one is the page's own list too
		{
			Assert.Equal(E(4, 3), await PagePlays());
		}

		_silo.Finish(E(6, 1), DaysAgo(1)); // watched on elsewhere: Silo's own next moves, and its answer stands
		Assert.Equal(E(6, 2), await UpNext());
		Assert.Equal(E(6, 2), (await _client.GetNextUp(Show))!.Items![0].Name);
	}

	[Fact]
	public async Task ALookupThatComesLate_IsHeardOf_AndTheNextReadHasIt()
	{
		Again(50, E(4, 1), E(4, 2));
		var held = new TaskCompletionSource();
		var late = new TaskCompletionSource<string>();
		_client.SignedInForTests("https://late.example", Guid.NewGuid()); // the tests that run beside this one say their lookups too
		void Heard(string home)
		{
			if (home == HomeCache.FileKey(_client.BaseUrl, _client.UserId))
			{
				late.TrySetResult(home);
			}
		}

		_client.RewatchWait = TimeSpan.FromMilliseconds(100);
		_silo.Before[Finished] = _ => held.Task;
		HomeReads.Late += Heard;
		try
		{
			Assert.Equal(E(6, 1), (await Row(false))[1]);
			Assert.False(late.Task.IsCompleted);
			_silo.Before.Remove(Finished);
			held.SetResult();
			Assert.Equal(HomeCache.FileKey(_client.BaseUrl, _client.UserId), await late.Task.WaitAsync(TimeSpan.FromSeconds(30)));
		}
		finally
		{
			HomeReads.Late -= Heard;
		}

		_client.RewatchWait = TimeSpan.FromSeconds(20);
		_silo.Asked.Clear();
		await Both(E(4, 3));
		Assert.Equal(0, _silo.Count(History)); // the page and Home know what the lookup found
	}

	[Fact]
	public async Task ALookupBehindThePage_EndsWithTheSignIn()
	{
		Again(50, E(4, 1), E(4, 2));
		var ended = new TaskCompletionSource();
		_client.RewatchWait = TimeSpan.FromMilliseconds(100);
		_silo.Before[Finished] = async token =>
		{
			try
			{
				await Task.Delay(Timeout.Infinite, token);
			}
			finally
			{
				ended.TrySetResult();
			}
		};
		Assert.Equal(E(6, 1), (await Row(false))[1]);
		Assert.False(ended.Task.IsCompleted);
		_client.EndCatalog();
		await ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
	}

	[Fact]
	public async Task TheRowsLine_CountsTheShowsFollowed()
	{
		Again(50, E(4, 1), E(4, 2));
		await Row(false);
		Assert.Contains(_log.Entries, x => x.Message.Contains("Home: Next up", StringComparison.Ordinal) && x.Message.Contains("watched again, gone on where they are: 1", StringComparison.Ordinal));
	}
}
