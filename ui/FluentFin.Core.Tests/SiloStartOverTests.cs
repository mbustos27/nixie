using System.Text.Json;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;
using static FluentFin.Core.Tests.RewatchSilo;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26: Start over on Silo, and what Next up and the show's page go on with after it (<see cref="UpNextHold"/>), through the app's own
/// client and mapper. Show 5 has five seasons of three episodes seen long ago and a sixth, unwatched; shows 4 and 6 are first watches around
/// it. Nixie TV's ten bugs of the same feature have a case each, here or in <see cref="StartOverTests"/>.
/// </summary>
[Collection(ItemUserDataCollection.Name)]
public sealed class SiloStartOverTests : IDisposable
{
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private readonly RewatchSilo _silo;
	private readonly SiloClient _client;
	private readonly UpNextHolds _holds;
	private readonly StartOver _over;
	private readonly Clock _clock;
	private readonly List<UndoOffer> _offers = [];
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-startover-" + Guid.NewGuid().ToString("N"));

	public SiloStartOverTests()
	{
		_silo = new RewatchSilo(_budget);
		_clock = new Clock(_silo);
		var ids = new SiloIds(Path.Combine(_folder, "ids"), "qa-server");
		_holds = new UpNextHolds(Path.Combine(_folder, "holds"));
		_client = new SiloClient(new CoreListLogger<SiloClient>()) { RewatchWait = TimeSpan.FromSeconds(20), Holds = _holds, HomeTime = _clock };
		_client.BeginCatalog(_silo.Read, _budget, ids, usePictures: false);
		_client.HomeSessionForTests = new Session(_silo, _budget, new SiloCatalogContext(ids, new SiloArtwork()));
		_over = new StartOver(_client, null, TimeProvider.System);
		First(4);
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

		First(6);
		ItemUserData.UndoOffered += OnOffer;
	}

	public void Dispose()
	{
		ItemUserData.UndoOffered -= OnOffer;
		_client.EndCatalog();
		TestFolder.Delete(_folder);
	}

	private void OnOffer(object? sender, UndoOffer offer) => _offers.Add(offer);

	private void First(int show)
	{
		for (var n = 1; n <= 3; n++)
		{
			_silo.Add(show, 1, n);
		}

		_silo.Finish(Ep(show, 1, 1), DaysAgo(3));
		_silo.Finish(Ep(show, 1, 2), DaysAgo(2));
	}

	private static string E(int season, int number) => Ep(5, season, number);

	private static readonly BaseItemDto Show = new() { Id = SiloIds.Compat(SiloIdKind.Item, "series-tvdb-5"), Type = BaseItemDto_Type.Series, Name = "Show 5" };

	private static BaseItemDto Season(int n) => new() { Id = SiloIds.Compat(SiloIdKind.Season, $"season-tvdb-5-{n}"), Type = BaseItemDto_Type.Season, Name = $"Season {n}", SeriesName = "Show 5", SeriesId = Show.Id, IndexNumber = n };

	private async Task<List<string?>> Row(bool separate)
	{
		_silo.Separate = separate;
		return [.. (await _client.GetNextUp())!.Items!.Select(x => x.Name)];
	}

	/// <summary>Show 5's card on Home, the same in both of Silo's modes, once at most.</summary>
	private async Task<string?> UpNext()
	{
		static string? Five(List<string?> row) => row.SingleOrDefault(x => x!.StartsWith("episode-tvdb-5-", StringComparison.Ordinal));
		var separate = Five(await Row(true));
		Assert.Equal(separate, Five(await Row(false)));
		return separate;
	}

	private async Task<string?> PagePlays()
	{
		var next = (await _client.GetNextUp(Show))!.Items!.SingleOrDefault()?.Name;
		Assert.Equal(next, ItemPlay.For(Show, (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items).Episode?.Name);
		return next;
	}

	private async Task Both(string? expected)
	{
		Assert.Equal(expected, await UpNext());
		Assert.Equal(expected, await PagePlays());
	}

	private async Task Restart(BaseItemDto item) => Assert.True(await _over.PressAsync(item, _ => Task.FromResult(true)));

	private async Task Undo() => Assert.True(await _offers[^1].Undo());

	private void Watch(string episode)
	{
		_silo.Clock = _silo.Clock.AddHours(1);
		_silo.Finish(episode, _silo.Clock);
	}

	private void Again(params string[] episodes)
	{
		for (var i = 0; i < episodes.Length; i++)
		{
			_silo.Finish(episodes[i], DaysAgo(40).AddHours(i));
		}
	}

	private List<string> Held => [.. _holds.All(_client.BaseUrl, _client.UserId).Select(x => x.Episode)];

	// TV's 1st and 4th
	[Fact]
	public async Task ASeasonStartedOver_IsAtItsFirstEpisode_NotAtALaterSeasons()
	{
		Again(E(5, 1), E(5, 2));
		await Both(E(5, 3)); // a rewatch further on, known
		await Restart(Season(4));
		Assert.Equal(["DELETE watched/season-tvdb-5-4"], _silo.Written);
		await Both(E(4, 1));
		Watch(E(4, 1));
		await Both(E(4, 2));
	}

	// TV's 2nd and 5th
	[Fact]
	public async Task AWholeShowStartedOver_IsOnHomeAtItsFirstEpisode_ThenGoesOnWithSilo()
	{
		Again(E(2, 1), E(2, 2));
		await Both(E(2, 3));
		await Restart(Show);
		await Both(E(1, 1));
		Watch(E(1, 1));
		await Both(E(1, 2));
		Assert.Empty(Held);
	}

	// TV's 3rd
	[Theory]
	[InlineData(2)]
	[InlineData(0)]
	public async Task TheUndo_BringsTheRewatchsEpisodeBack_AndTheRewatchGoesOn(int season)
	{
		Again(E(4, 1), E(4, 2));
		_silo.Leave(Ep(6, 1, 3), DaysAgo(1)); // another show's: nothing of it changes
		await Both(E(4, 3));
		await Restart(season == 0 ? Show : Season(season));
		await Both(E(Math.Max(1, season), 1));
		await Undo();
		Assert.All(_silo.Episodes.Where(x => x.Show == 5), x => Assert.Equal(x.Season < 6, x.Played));
		Assert.Equal(300, _silo[Ep(6, 1, 3)].Position);
		await Both(E(4, 3));
		Watch(E(4, 3));
		await Both(E(5, 1));
		Watch(E(5, 1));
		await Both(E(5, 2));
	}

	[Fact]
	public async Task TheUndo_InAFirstWatch_LeavesNextUpToSilo_AndPutsTheResumePointBack()
	{
		_silo.Leave(E(2, 2), DaysAgo(9));
		await Restart(Season(2));
		await Both(E(2, 1));
		_silo.Written.Clear();
		await Undo();
		Assert.Equal((true, 300d), (_silo[E(2, 2)].Played, _silo[E(2, 2)].Position));
		Assert.Equal(3, _silo.Written.Count(x => x.StartsWith("POST watched/", StringComparison.Ordinal)));
		Assert.Equal("POST sync/progress", _silo.Written[^1]);
		Assert.Empty(Held);
	}

	// TV's 6th
	[Fact]
	public async Task AStartOverThatIsOver_IsForgotten_AndDoesntComeBackWithALaterReset()
	{
		await Restart(Season(4));
		await UpNext();
		Assert.Equal([E(4, 1)], Held);
		Watch(E(4, 1));
		await PagePlays();
		Assert.Empty(Held);
		foreach (var episode in _silo.Episodes.Where(x => x.Show == 5))
		{
			episode.Played = false;
		}

		Assert.Equal(E(1, 1), await PagePlays());
	}

	// TV's 4th and 7th
	[Fact]
	public async Task OnASlowServer_TheOldEpisodeDoesntShowMeanwhile_AndABusyOneLosesNothing()
	{
		Again(E(5, 1), E(5, 2));
		Assert.Equal(E(5, 3), await UpNext());
		var busy = 0;
		_silo.BeforeWrite["DELETE watched/"] = () =>
		{
			_silo.BeforeWrite.Clear();
			busy++;
			throw new SiloException(SiloFailure.Busy, 429, TimeSpan.FromMilliseconds(200), code: "rate_limited");
		};
		await Restart(Season(4));
		Assert.Equal(1, busy);
		Assert.Equal([E(4, 1)], Held);

		_client.RewatchWait = TimeSpan.FromMilliseconds(50);
		_silo.Before["/api/v2/progress"] = token => Task.Delay(400, token);
		Assert.NotEqual(E(5, 3), (await Row(false)).Single(x => x!.StartsWith("episode-tvdb-5-", StringComparison.Ordinal)));
		await _client.RewatchesSettled;
		_client.RewatchWait = TimeSpan.FromSeconds(20);
		Assert.Equal(E(4, 1), await UpNext());
	}

	// the review's 1st: every read about a rewatch slow, or turned away, the show's page had Silo's own next episode
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task OnASlowOrBusyServer_ThePagesPlay_IsTheEpisodeStartedOverAt(bool busy)
	{
		await Restart(Season(4));
		_client.RewatchWait = TimeSpan.FromMilliseconds(50);
		_silo.Before["/api/v2/progress"] = token => busy ? throw new SiloException(SiloFailure.Busy, 429, TimeSpan.FromMilliseconds(1), code: "rate_limited") : Task.Delay(3000, token);
		Assert.Equal(E(4, 1), ItemPlay.For(Show, (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items).Episode?.Name);
		while (_budget.Left > TimeSpan.Zero)
		{
			await _budget.WaitAsync(); // the 429's pause: a timer can end a tick before it
		}

		Assert.Equal(E(4, 1), (await _client.GetNextUp(Show))!.Items!.Single().Name);
	}

	// the second review: the first episode skipped, the second watched: Play stayed at the first until Home was read
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AnotherEpisodeOfTheSeasonWatchedSince_MovesThePagesPlay_WithoutHome(bool slow)
	{
		await Restart(Season(4));
		Watch(E(4, 2));
		if (slow)
		{
			Slow();
		}
		else
		{
			_silo.Asked.Clear();
		}

		Assert.Equal(E(4, 3), ItemPlay.For(Show, (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items).Episode?.Name);
		await _client.PlaySettled;
		_silo.Before.Clear();
		_client.RewatchWait = TimeSpan.FromSeconds(20);
		await Both(E(4, 3)); // and it stays there, as on Home
		Watch(E(4, 3));
		await Both(E(5, 1)); // two in order: watched again, on into season 5 as 1.25.3 does
	}

	// each read about a rewatch comes after the page did
	private void Slow()
	{
		_client.RewatchWait = TimeSpan.FromMilliseconds(50);
		_silo.Before["/api/v2/progress"] = token => Task.Delay(600, token);
	}

	[Fact]
	public async Task AnEpisodeOfAnotherSeasonWatchedSince_ReachesTheOpenPage_OnceTheLookupIsIn_WithNothingAskedAgain()
	{
		await Restart(Season(4));
		Watch(E(5, 2));
		Slow();
		var told = 0;
		void Told(Guid show) => told += show == Show.Id ? 1 : 0;
		HomeReads.PlayLate += Told;
		var page = new SeriesViewModel(_client);
		try
		{
			await page.OnNavigatedTo(Show);
			Assert.Equal("Play S4 E1", page.PlayTarget.Label);
			var left = new SeriesViewModel(_client); // left before it came, then Back
			await left.OnNavigatedTo(Show);
			await left.OnNavigatedFrom();
			var asked = _silo.Count("/api/v2/catalog/items/series-"); // once per read of the episodes; the seasons are fetched ahead
			for (var i = 0; i < 200 && page.PlayTarget.Label == "Play S4 E1"; i++)
			{
				await Task.Delay(25);
			}

			Assert.Equal("Play S6 E1", page.PlayTarget.Label);
			await Task.Delay(800);
			await left.Returned(Show, stale: false);
			Assert.Equal("Play S6 E1", left.PlayTarget.Label);
			await left.OnNavigatedFrom();
			Assert.Equal((2, asked), (told, _silo.Count("/api/v2/catalog/items/series-"))); // each page once
		}
		finally
		{
			HomeReads.PlayLate -= Told;
			await page.OnNavigatedFrom();
		}

		_client.RewatchWait = TimeSpan.FromSeconds(20);
		await Both(E(6, 1)); // as a fast server says at once, and Home
	}

	[Fact]
	public async Task AnEpisodeMarkedWatchedHere_CountsAtOnce_OnASlowServerToo()
	{
		await Restart(Season(4));
		var episode = (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items!.Single(x => x.Name == E(5, 2));
		Slow();
		Assert.NotNull(await _client.SetPlayed(episode, true));
		Assert.Empty(Held);
		Assert.Equal(E(6, 1), ItemPlay.For(Show, (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items).Episode?.Name);
	}

	// found on the QA server: marked one after the other, they made no last play, and the page stayed at the one skipped
	[Fact]
	public async Task SeveralMarkedByHandSince_MoveThePagesPlay_AsHome()
	{
		await Restart(Season(4));
		foreach (var id in new[] { E(5, 1), E(5, 2), E(5, 3) })
		{
			var episode = (await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items!.Single(x => x.Name == id);
			Assert.NotNull(await _client.SetPlayed(episode, true));
		}

		await Both(E(6, 1));
	}

	private async Task Mark(string id, bool played) =>
		Assert.NotNull(await _client.SetPlayed((await _client.GetSeriesEpisodes(Show.Id!.Value))!.Items!.Single(x => x.Name == id), played));

	// Nixie 1.26.1
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AnEpisodeMarkedByMistake_AndUnmarked_BringsTheStartOverBack(bool homeReadBetween)
	{
		await Restart(Season(4));
		await Mark(E(4, 2), true);
		Assert.Empty(Held);
		if (homeReadBetween)
		{
			await Both(E(4, 3));
		}

		await Mark(E(4, 2), false);
		Assert.Equal([E(4, 1)], Held);
		await Both(E(4, 1));

		await Mark(E(4, 1), true); // and the same once more
		await Both(E(4, 2));
		await Mark(E(4, 1), false);
		await Both(E(4, 1));
	}

	[Fact]
	public async Task OneOfTwoMarks_TakenBack_LeavesTheStartOverEnded()
	{
		await Restart(Season(4));
		await Mark(E(4, 1), true);
		await Mark(E(4, 2), true);
		await Mark(E(4, 1), false);
		Assert.Empty(Held);
		await Both(E(4, 3));
		await Mark(E(4, 2), false);
		await Both(E(4, 1));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ASeasonOrShowMarkedByMistake_AndItsUndo_BringTheStartOverBack(bool season)
	{
		await Restart(Season(4));
		var item = season ? Season(4) : new BaseItemDto { Id = Show.Id, Type = BaseItemDto_Type.Series, Name = "Show 5" };
		Assert.True(await ItemUserData.SetPlayedAsync(_client, item, true));
		Assert.Empty(Held);
		Assert.True(await _offers[^1].Undo());
		await Both(E(4, 1));
	}

	// the review: the whole show unmarked begins at its first episode, not at the season started over
	[Fact]
	public async Task TheWholeShowMarked_ThenUnmarked_ForgetsTheStartOver()
	{
		await Restart(Season(2));
		Assert.NotNull(await _client.SetPlayed(Show, true));
		Assert.NotNull(await _client.SetPlayed(Show, false));
		Assert.Empty(Held);
		Assert.Equal(E(1, 1), await PagePlays());
	}

	// the review: an id that doesn't name its show
	[Fact]
	public void ASeasonOfALocalShow_MarkedByMistake_AndItsUndo_BringTheStartOverBack()
	{
		const string show = "local-00112233445566778899aabbccdd";
		var series = SiloIds.Compat(SiloIdKind.Item, show);
		var season = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, SeriesId = series, IndexNumber = 2 };
		var hold = new UpNextHold(show, "local-ffeeddccbbaa99887766554433aa", 1);
		_holds.Set(_client.BaseUrl, _client.UserId, show, hold);
		HomeReads.FinishedHere(_client, season);
		Assert.Empty(Held);
		HomeReads.UndoneHere(_client, season);
		Assert.Equal([hold], _holds.All(_client.BaseUrl, _client.UserId));
	}

	// 1.26.1: the same rule with no start over before it: marks taken off by hand don't move Play back
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task UnmarkedByHand_WithNoStartOver_PlayGoesOnAfterTheLastWatched(bool wholeSeason)
	{
		await Both(E(6, 1));
		if (wholeSeason)
		{
			Assert.NotNull(await _client.SetPlayed(Season(2), false));
		}
		else
		{
			await Mark(E(2, 2), false);
		}

		Assert.Empty(Held);
		await Both(E(6, 1));
	}

	// the review's 3rd: a failed read is no answer
	[Fact]
	public async Task WhenItsCardOrTheHistoryCantBeRead_TheStartOverStands_AndHomeKeepsItsCard()
	{
		await Restart(Season(4));
		await Both(E(4, 1));
		_silo.Before["/api/v2/catalog/items/" + E(4, 1)] = _ => throw new SiloException(SiloFailure.Other, 500);
		Assert.Equal(E(4, 1), await UpNext());
		_silo.Before.Clear();

		Watch(E(5, 2));
		_silo.Before["/api/v2/history"] = _ => throw new SiloException(SiloFailure.Other, 500);
		Assert.Equal(E(4, 1), await UpNext());
		Assert.Equal([E(4, 1)], Held);
		_silo.Before.Clear();
		await UpNext();
		Assert.Empty(Held);
	}

	// the review's 10th
	[Fact]
	public async Task AShowWithNoOutsideId_IsListedOnce_AtTheEpisodeStartedOverAt()
	{
		_silo.NoOutsideId.Add(7);
		for (var season = 1; season <= 3; season++)
		{
			_silo.Add(7, season, 1);
			_silo.Add(7, season, 2);
			if (season < 3)
			{
				_silo.Finish(Ep(7, season, 1), DaysAgo(1));
				_silo.Finish(Ep(7, season, 2), DaysAgo(1));
			}
		}

		Assert.Equal("local7-3-1", Assert.Single(await Row(true), x => x!.StartsWith("local7", StringComparison.Ordinal)));
		var show = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, "series-tvdb-7"), Type = BaseItemDto_Type.Series, Name = "Show 7" };
		await _client.GetSeriesEpisodes(show.Id!.Value);
		await Restart(new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Season, "season-tvdb-7-2"), Type = BaseItemDto_Type.Season, Name = "Season 2", SeriesId = show.Id, IndexNumber = 2 });
		foreach (var separate in new[] { true, false })
		{
			Assert.Equal("local7-2-1", Assert.Single(await Row(separate), x => x!.StartsWith("local7", StringComparison.Ordinal)));
		}
	}

	// the review's 2nd, on Silo: Next up's episode of before comes back with the rest
	[Fact]
	public async Task AnUndoCutOff_IsFinishedByTheNextRun_NextUpToo()
	{
		Again(E(4, 1), E(4, 2));
		await Both(E(4, 3));
		var notes = Path.Combine(_folder, "notes");
		var over = new StartOver(_client, null, TimeProvider.System, notes: new StartOverNotes(notes));
		Assert.True(await over.PressAsync(Show, _ => Task.FromResult(true)));
		var marks = 0;
		_silo.BeforeWrite["POST watched/"] = () => ++marks > 6 ? throw new SiloException(SiloFailure.Refused, 401, code: "unauthorized") : Task.CompletedTask;
		Assert.False(await _offers[^1].Undo());
		Assert.True(_silo.Episodes.Count(x => x.Show == 5 && x.Played) is > 0 and < 15);

		_silo.BeforeWrite.Clear();
		var next = new StartOver(_client, null, TimeProvider.System, notes: new StartOverNotes(notes));
		await next.FinishAsync(HomeCache.FileKey(_client.BaseUrl, _client.UserId));
		Assert.All(_silo.Episodes.Where(x => x.Show == 5), x => Assert.Equal(x.Season < 6, x.Played));
		await Both(E(4, 3));
		Assert.Empty(Directory.GetFiles(notes));
	}

	// TV's 8th
	[Fact]
	public async Task ASpecial_OrAnEpisodeRemovedFromContinueWatching_EndsNoStartOver()
	{
		_silo.Add(5, 0, 1);
		await Restart(Season(4));
		Watch(E(0, 1));
		await Both(E(4, 1));
		_silo.Clock = _silo.Clock.AddHours(1);
		_silo.Leave(E(5, 2), _silo.Clock);
		_silo.Clock = _silo.Clock.AddHours(1);
		_silo.Remove(E(5, 2), _silo.Clock);
		await Both(E(4, 1));
		Watch(E(5, 2)); // one watched ends it
		await UpNext();
		Assert.Empty(Held);
	}

	// TV's 9th
	[Fact]
	public async Task AShowNeverBegun_ComesAfterTheOnesWatchedSince_AndGoesAfterAYear()
	{
		await Restart(Show);
		string[] first = [E(1, 1), Ep(4, 1, 3), Ep(6, 1, 3)];
		Assert.Equal(first, await Row(true));
		_silo.Clock = _silo.Clock.AddHours(1);
		_silo.Add(4, 1, 4);
		_silo.Finish(Ep(4, 1, 3), _silo.Clock);
		Assert.Equal([Ep(4, 1, 4), E(1, 1), Ep(6, 1, 3)], await Row(true));
		_silo.Clock = Now.AddDays(400);
		Assert.Null(await UpNext());
		Assert.Empty(Held);
	}

	// TV's 10th
	[Fact]
	public async Task WithShowsWatchedAgainOff_AStartOverCounts_ButNoRewatchsPlaceAfterItsUndo()
	{
		Again(E(4, 1), E(4, 2));
		await Restart(Show);
		await Undo();
		await Both(E(4, 3));
		_client.RewatchSettings = Mock.Of<ISettings>(x => x.LeaveOutRewatching == true);
		await Both(E(6, 1));
		await Restart(Season(2));
		await Both(E(2, 1));
	}

	[Fact]
	public async Task AResetThatIsRefused_LeavesNextUpAsItWas()
	{
		Again(E(5, 1), E(5, 2));
		_silo.BeforeWrite["DELETE watched/"] = () => throw new SiloException(SiloFailure.Refused, 403, code: "forbidden");
		Assert.False(await _over.PressAsync(Season(4), _ => Task.FromResult(true)));
		await Both(E(5, 3));
		Assert.Empty(_silo.Written);
	}

	[Fact]
	public async Task AHiddenShow_StaysAwayFromHome_ItsPageIsAtItsFirstEpisode()
	{
		_silo.Hidden.Add(5);
		_client.Hides = new HiddenShows(Path.Combine(_folder, "hidden"), _client, null, _clock);
		_client.Hides.Hid(_client.BaseUrl, _client.UserId, Show.Id!.Value, Guid.NewGuid(), HomeSurface.NextUp, "Show 5");
		await Restart(Show);
		Assert.Null(await UpNext());
		Assert.Equal(E(1, 1), await PagePlays());
	}

	[Fact]
	public async Task TheEpisodesAreReadToTheEnd_OrNotAtAll()
	{
		var on = _client.OpenStartOver()!;
		Assert.Equal(18, (await on.EpisodesAsync(Show.Id!.Value)).Count);
		Assert.Equal(3, (await on.EpisodesAsync(Season(2).Id!.Value)).Count);
		_silo.Before["/api/v2/catalog/items/season-tvdb-5-3/episodes"] = _ => throw new SiloException(SiloFailure.Other, 500);
		await Assert.ThrowsAsync<SiloException>(() => on.EpisodesAsync(Show.Id!.Value));
	}

	[Fact]
	public async Task AnotherProfile_IsNeverTouched()
	{
		await Restart(Season(4));
		_silo.Written.Clear();
		_client.EndCatalog();
		_client.HomeSessionForTests = null;
		Assert.False(await _offers[^1].Undo());
		Assert.Empty(_silo.Written);
	}

	[Fact]
	public void TheHolds_AreKeptByProfile_TheNewestTwenty_AndGoWithTheSignOut()
	{
		var folder = Path.Combine(_folder, "kept");
		var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
		var holds = new UpNextHolds(folder);
		for (var i = 0; i < 25; i++)
		{
			holds.Set("https://silo", one, $"series-{i}", new($"series-{i}", $"episode-{i}", i));
		}

		holds.Set("https://silo", one, "series-24", new("series-24", "again", 99, Again: true));
		var read = new UpNextHolds(folder).All("https://silo", one);
		Assert.Equal((20, "again", true), (read.Count, read[0].Episode, read[0].Again));
		Assert.Empty(holds.All("https://silo", two));
		holds.End("https://silo", one, read[1] with { Since = -1 }); // not the one it has now
		Assert.Equal(20, holds.All("https://silo", one).Count);
		holds.Set("https://silo", one, "series-24", null);
		Assert.Equal(19, new UpNextHolds(folder).All("https://silo", one).Count);
		File.WriteAllText(Directory.GetFiles(folder).Single(), "not json");
		Assert.Empty(new UpNextHolds(folder).All("https://silo", one));
	}

	// Silo's clock, for what this PC dates
	private sealed class Clock(RewatchSilo silo) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => silo.Clock;
	}

	private sealed class Session(RewatchSilo silo, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{
		public SiloBudget Budget => budget;

		public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) =>
			method == HttpMethod.Get ? silo.Read(pathAndQuery, cancellationToken) : silo.Write(method, pathAndQuery, body);

		public BaseItemDto? Item(JsonElement card, Guid? library) => SiloCatalogMap.Item(card, map, library);

		public BaseItemDto? Collection(JsonElement card) => SiloCatalogMap.Collection(card, map);

		public string? NativeId(Guid id, SiloIdKind kind) => map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BaseItemDto>>([]);

		public void Saved()
		{
		}
	}
}
