using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;
using static FluentFin.Core.Tests.Journal.Events;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.25.1: an older Home is never saved over a later one's page, and the hero keeps the slide its Play was pressed on.</summary>
public sealed partial class HomeRows12311Tests
{
	/// <summary>An older Home (A at 5, B at 6 minutes), a later one that read B at 20, and Back to the older one while the server refuses.</summary>
	private async Task<(HomeViewModel Old, BaseItemDto A)> OlderHomeRefused(bool savedPageIsOld)
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 5 * Minute;
		var b = Film("B"); b.UserData!.PlaybackPositionTicks = 6 * Minute;
		_resume = () => [a, b];
		var old = await Home();
		await old.OnNavigatedFrom();
		_cache.MarkStale();
		var b2 = Copy(b); b2.UserData!.PlaybackPositionTicks = 20 * Minute;
		_resume = () => [b2, Copy(a)];
		await (await Home()).OnNavigatedFrom();
		if (savedPageIsOld)
		{
			_clock.Advance(HomeCache.FreshFor + TimeSpan.FromMinutes(1));
		}

		_resume = () => null;
		await _ui.Run(() => old.Returned(null!, stale: true)); Say("back to the old one, refused", old);
		Assert.Equal(CouldNot, old.State.Title);
		return (old, a);
	}

	/// <summary>N-1: the guard held only while the later page was under five minutes old, and not at all for the next save of any kind.</summary>
	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public async Task AnOlderHomeWhoseReadWasRefused_IsNeverSavedOverALaterOnes(bool savedPageIsOld, bool savesAgain)
	{
		var (old, _) = await OlderHomeRefused(savedPageIsOld);
		if (savesAgain)
		{
			await _ui.Run(() => old.SaveNow());
		}

		await old.OnNavigatedFrom();
		var saved = (await _cache.Get(Server, User)).Snapshot!;
		Assert.Equal("B@20|A@5", Names(saved.ContinueItems.Select(BaseItemViewModel.FromDto)));
		Assert.Equal(CouldNot, old.State.Title);
	}

	[Fact]
	public async Task ACardRemovedOnThatOlderHome_StaysAwayFromTheNextVisit_AndTheLaterRowsStay()
	{
		_client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).ReturnsAsync(true);
		var (old, a) = await OlderHomeRefused(savedPageIsOld: false);
		await _ui.Run(() => old.RemoveFromContinueWatching(old.ContinueItems.Single(x => x.Dto.Id == a.Id).Dto));
		await old.OnNavigatedFrom();
		var page = await _cache.Get(Server, User);
		Assert.Equal("B@20", Names(page.Snapshot!.ContinueItems.Select(BaseItemViewModel.FromDto)));
		Assert.False(page.IsFresh); // and it is asked again

		await _ui.Run(() => old.UndoRemoval());
		_resume = () => null;
		Assert.False((await _cache.Get(Server, User)).IsFresh);
	}

	[Fact]
	public async Task TheOlderHome_ReadAgainWell_IsSavedAgain()
	{
		var (old, a) = await OlderHomeRefused(savedPageIsOld: false);
		var a2 = Copy(a); a2.UserData!.PlaybackPositionTicks = 30 * Minute;
		_resume = () => [a2];
		await _ui.Run(() => old.State.RetryCommand.ExecuteAsync(null));
		await old.OnNavigatedFrom();
		Assert.Equal("A@30", Names((await _cache.Get(Server, User)).Snapshot!.ContinueItems.Select(BaseItemViewModel.FromDto)));
	}

	// ---- the hero's slide its Play was pressed on -----------------------------------------------------------------------------------------

	private static BaseItemDto Pictured(BaseItemDto dto)
	{
		dto.BackdropImageTags = ["tag"];
		return dto;
	}

	private static string Slides(HomeViewModel home) => string.Join("|", home.Hero.Select(x => $"{x.Title}{(x.IsResume ? " (resume)" : "")}"));

	[Fact]
	public async Task PlayFromTheHero_AndBack_KeepsThatSlideWhereItWas_WhileItIsUnderWay()
	{
		var (first, second, third) = (Pictured(Film("First")), Pictured(Film("Second")), Pictured(Film("Third")));
		_latest = _ => [first, second, third];
		var home = await Home();
		Assert.Equal("First|Second|Third", Slides(home));
		home.PlayedFromHero(home.Hero[1]);
		await home.OnNavigatedFrom();

		// it was watched for a while: it is in Continue watching now, which the hero leaves out
		var played = Pictured(Copy(second)); played.UserData = new UserItemDataDto { PlaybackPositionTicks = 10 * Minute };
		_resume = () => [played];
		_latest = _ => [first, played, third];
		var seen = new List<string>();
		home.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(home.Hero)) { seen.Add(Slides(home)); } };
		_cache.MarkStale();
		await _ui.Run(() => home.Returned(null!, stale: true)); Say("back", home);
		Assert.Equal("First|Second (resume)|Third", Slides(home));
		Assert.All(seen, x => Assert.Contains("Second", x, StringComparison.Ordinal)); // never away meanwhile: the hero would show another slide

		// taken out of Continue watching by hand, it is out of the hero too
		_client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).ReturnsAsync(true);
		await _ui.Run(() => home.RemoveFromContinueWatching(home.ContinueItems[0].Dto));
		Assert.Equal("First|Third", Slides(home));
	}

	[Fact]
	public async Task R_PicksTheHeroAfresh()
	{
		var (first, second, third) = (Pictured(Film("First")), Pictured(Film("Second")), Pictured(Film("Third")));
		_latest = _ => [first, second, third];
		var home = await Home();
		home.PlayedFromHero(home.Hero[1]);
		var played = Pictured(Copy(second)); played.UserData = new UserItemDataDto { PlaybackPositionTicks = 10 * Minute };
		_resume = () => [played];
		_latest = _ => [first, played, third];
		_cache.MarkStale();
		await home.OnNavigatedFrom();
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal("First|Second (resume)|Third", Slides(home));
		await _ui.Run(() => home.State.RetryCommand.ExecuteAsync(null));
		Assert.Equal("First|Third", Slides(home));
	}

	[Fact]
	public async Task AShowPlayedFromTheHero_StaysAsItsEpisode_AndOneWatchedToItsEnd_Goes()
	{
		var show = new BaseItemDto { Id = ShowId, Name = "Show", Type = BaseItemDto_Type.Series, BackdropImageTags = ["tag"], UserData = new UserItemDataDto { UnplayedItemCount = 3 } };
		var film = Pictured(Film("Film"));
		_latest = _ => [film, show];
		var home = await Home();
		home.PlayedFromHero(home.Hero.Single(x => x.Key == ShowId));
		await home.OnNavigatedFrom();
		var under = Pictured(Episode("Pilot", 1, 10 * Minute));
		_resume = () => [under];
		_cache.MarkStale();
		await _ui.Run(() => home.Returned(null!, stale: true)); Say("back", home);
		Assert.Equal((ShowId, true), (home.Hero[1].Key, home.Hero[1].IsResume));
		await home.OnNavigatedFrom();

		show.UserData = new UserItemDataDto { UnplayedItemCount = 0, Played = true }; // watched to its end elsewhere
		_resume = () => [];
		_cache.MarkStale();
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal("Film", Slides(home));
	}

	/// <summary>The gate, one run of three: after the stop Up next lost the episode a moment before Continue watching had it, and the hero turned to another title.</summary>
	[Fact]
	public async Task OneRowLosesThePlayedEpisodeBeforeTheOtherHasIt_ItsSlideStays()
	{
		var (first, episode, third) = (Pictured(Film("First")), Pictured(Episode("Pilot", 1)), Pictured(Film("Third")));
		_latest = _ => [first, third];
		_nextUp = () => [episode];
		var home = await Home();
		Assert.Equal("First|Third|Show", Slides(home));
		home.PlayedFromHero(home.Hero[2]);
		var seen = new List<string>();
		home.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(home.Hero)) { seen.Add(Slides(home)); } };

		var slow = new TaskCompletionSource();
		var under = Pictured(Episode("Pilot", 1, 10 * Minute, id: episode.Id));
		_client.Setup(x => x.GetContinueWatching()).Returns(async () => { await slow.Task; return new BaseItemDtoQueryResult { Items = [under] }; });
		_nextUp = () => [];
		var asked = _nextUpAsks;
		var stop = _ui.Run(() => home.OnPlay(Stopped(episode.Id!.Value, 10 * Minute)));
		Assert.True(Until(() => _nextUpAsks > asked && home.NextUpItems.Count == 0));
		Assert.Equal("First|Third|Show", Slides(home));
		slow.SetResult();
		await stop;
		Assert.Equal("First|Third|Show (resume)", Slides(home));
		Assert.All(seen, x => Assert.Contains("Show", x, StringComparison.Ordinal));
	}

	private static BaseItemDto At(BaseItemDto dto, long position)
	{
		var copy = Pictured(Copy(dto));
		copy.UserData = new UserItemDataDto { PlaybackPositionTicks = position };
		return copy;
	}

	/// <summary>Three films, the second played from the hero for 10 minutes in the player, and Home left for it.</summary>
	private async Task<(HomeViewModel Home, BaseItemDto Film)> PlayingFromTheHero(string session = "s1")
	{
		var (first, film, third) = (Pictured(Film("First")), Pictured(Film("Second")), Pictured(Film("Third")));
		film.RunTimeTicks = Runtime;
		_latest = _ => [first, film, third];
		var home = await Home();
		_clock.Advance(TimeSpan.FromSeconds(5));
		home.PlayedFromHero(home.Hero[1]);
		_cache.MarkStale();
		await home.OnNavigatedFrom();
		_events.OnNext(State("playing", film.Id!.Value, session, Runtime));
		_events.OnNext(Position(10 * Minute, Runtime));
		_clock.Advance(TimeSpan.FromMinutes(10));
		_latest = _ => [first, third]; // the server has it as started: no longer among what is new
		return (home, film);
	}

	/// <summary>The review: Back shows Home, and starts its reads, before the player is left. They answered before the stop was told, or after it.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task HomesReadsAnswerBeforeOrAfterTheStop_TheSlideStays(bool readsFirst)
	{
		var (home, film) = await PlayingFromTheHero();
		var seen = new System.Collections.Concurrent.ConcurrentQueue<string>(); // the report is heard on another thread here
		home.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(home.Hero)) { seen.Enqueue(Slides(home)); } };
		var slow = new TaskCompletionSource();
		if (!readsFirst)
		{
			_client.Setup(x => x.GetContinueWatching()).Returns(async () => { await slow.Task; return new BaseItemDtoQueryResult { Items = [.. _resume()!] }; });
		}

		var back = _ui.Run(() => home.Returned(null!, stale: true));
		if (readsFirst)
		{
			await back;
			Assert.Equal("First|Second|Third", Slides(home));
		}

		_server[film.Id!.Value] = Pictured(Copy(film)); // no row of Home has it now: the play's card is made of its own record
		await _ui.Run(() => { _events.OnNext(Ended(film.Id!.Value, "stopped")); return Task.CompletedTask; }); // on the page's thread, as the app hears it
		Assert.True(Until(() => Slides(home) == "First|Second (resume)|Third"), Slides(home));
		_resume = () => [At(film, 10 * Minute)];
		_server[film.Id!.Value] = At(film, 10 * Minute);
		slow.TrySetResult();
		await back;
		Assert.Equal("First|Second (resume)|Third", Slides(home));
		var asked = _nextUpAsks;
		_events.OnNext(Reported(film.Id!.Value, "s1", "sent"));
		await _plays.CatchingUp;
		Assert.True(Until(() => _nextUpAsks > asked && _cache.Get(Server, User).Result.Snapshot is { ContinueItems.Count: 1 }), "the rows were not read and saved after the report");
		Assert.True(Until(() => Slides(home) == "First|Second (resume)|Third"), string.Join(" / ", seen));
		Assert.All(seen, x => Assert.Contains("Second", x, StringComparison.Ordinal));
	}

	[Fact]
	public async Task StoppedBeforeAResumePoint_TheSlideGoes_OnceTheStopIsReported()
	{
		var (home, film) = await PlayingFromTheHero();
		_events.OnNext(Position(Minute / 2, Runtime));
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal("First|Second|Third", Slides(home));
		_events.OnNext(Ended(film.Id!.Value, "stopped"));
		_server[film.Id!.Value] = At(film, 0);
		_events.OnNext(Reported(film.Id!.Value, "s1", "sent"));
		Assert.True(Until(() => Slides(home) == "First|Third"), Slides(home));
	}

	/// <summary>A play nothing is heard of (it failed to start, or was closed at once) keeps its slide for a minute after Back, never longer.</summary>
	[Fact]
	public async Task APlayThatNeverStarted_KeepsItsSlideForAMinuteAtMost()
	{
		var (first, film, third) = (Pictured(Film("First")), Pictured(Film("Second")), Pictured(Film("Third")));
		_latest = _ => [first, film, third];
		var home = await Home();
		home.PlayedFromHero(home.Hero[1]);
		await home.OnNavigatedFrom();
		_clock.Advance(TimeSpan.FromMinutes(5));
		_latest = _ => [first, third];
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal("First|Second|Third", Slides(home)); // a stop can still be on its way
		await home.OnNavigatedFrom();
		_clock.Advance(TimeSpan.FromSeconds(61));
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal("First|Third", Slides(home));
	}

	/// <summary>The review: "Resume at 10:00" stayed after a second play to 20 minutes. The slide is new, and the heroes see that only its place is.</summary>
	[Fact]
	public async Task ASecondPlayFromTheHero_ItsSlideSaysTheNewPlace()
	{
		var (home, film) = await PlayingFromTheHero();
		_resume = () => [At(film, 10 * Minute)];
		await _ui.Run(() => home.Returned(null!, stale: true));
		var before = home.Hero;
		Assert.Equal(10 * Minute, before[1].Dto.UserData!.PlaybackPositionTicks);
		_events.OnNext(Reported(film.Id!.Value, "s1", "failed"));
		home.PlayedFromHero(home.Hero[1]);
		await home.OnNavigatedFrom();
		_resume = () => [At(film, 20 * Minute)];
		var changes = 0;
		home.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(home.Hero) ? 1 : 0;
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal((20 * Minute, 1), (home.Hero[1].Dto.UserData!.PlaybackPositionTicks, changes));
		Assert.NotSame(before, home.Hero);
		Assert.True(HeroSlides.SameButPlaces(before, home.Hero));
		Assert.False(HeroSlides.SameButPlaces(before, [home.Hero[0], home.Hero[2]]));

		await home.OnNavigatedFrom();
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal(1, changes); // nothing changed: the hero is left alone
	}

	/// <summary>The review: a stop's reads answered well on an older Home, and its page was still not saved.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TheOlderHome_ThatReadBothRowsAfterAStop_HasThemSaved(bool librariesUnread)
	{
		_latest = _ => [Film("Older")];
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 5 * Minute;
		_resume = () => [a];
		var old = await Home();
		await old.OnNavigatedFrom();
		_cache.MarkStale();
		_latest = _ => [Film("Newer")];
		await (await Home()).OnNavigatedFrom();
		_resume = () => null;
		_viewsFail = librariesUnread ? 99 : 0;
		await _ui.Run(() => old.Returned(null!, stale: true)); Say("back to the old one, refused", old);
		Assert.Equal(CouldNot, old.State.Title);

		_resume = () => [At(a, 30 * Minute)];
		await _ui.Run(() => old.OnPlay(Stopped(a.Id!.Value, 30 * Minute))); Say("after the stop", old);
		var saved = await _cache.Get(Server, User);
		Assert.Equal("A@30", Names(saved.Snapshot!.ContinueItems.Select(BaseItemViewModel.FromDto)));
		Assert.Equal("Newer", saved.Snapshot!.Rows.Single().Items.Single().Name); // never the older Home's own
		Assert.False(saved.Unread);
	}

	[Fact]
	public async Task TheHeroStillHoldsFiveAtMost_WithTheKeptSlideAmongThem()
	{
		var films = Enumerable.Range(1, 8).Select(i => Pictured(Film($"F{i}"))).ToList();
		_latest = _ => films;
		var home = await Home();
		home.PlayedFromHero(home.Hero[4]);
		await home.OnNavigatedFrom();
		var played = Pictured(Copy(films[4])); played.UserData = new UserItemDataDto { PlaybackPositionTicks = 10 * Minute };
		_resume = () => [played];
		_cache.MarkStale();
		await _ui.Run(() => home.Returned(null!, stale: true));
		Assert.Equal("F1|F2|F3|F4|F5 (resume)", Slides(home));
	}
}