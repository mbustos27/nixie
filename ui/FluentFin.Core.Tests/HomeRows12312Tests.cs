using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using static FluentFin.Core.Tests.Journal.Events;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.12: what the 1.23.11 Home review left (H4's second outcome, H5, H6, H7), on the same view models and fakes as the rest of
/// this class. Each failed before its fix; the "Control" tests pass before and after.
/// </summary>
public sealed partial class HomeRows12311Tests
{
	private RecentPlay Stopped(Guid id, long at) => new(id, "ps", at, Runtime, "stopped", "sent", Server, User, _clock.GetUtcNow());

	// Nixie 1.26.1: closing, the rows' answers after the last play come once the window is gone
	[Fact]
	public async Task ARowsAnswerAfterTheWindowIsGone_IsDropped()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		var home = await Home();
		var changes = 0;
		await _ui.Run(async () =>
		{
			using var window = WindowLife.ForTest();
			_resume = () =>
			{
				window.Gone(); // while it is asked
				return [Episode("Another", 2, 10 * Minute)];
			};
			home.PropertyChanged += (_, _) => changes++;
			home.ContinueItems.CollectionChanged += (_, _) => changes++;
			await home.OnPlay(Stopped(Guid.NewGuid(), 20 * Minute));
		});
		Assert.Equal("Under way@10", Names(home.ContinueItems));
		Assert.Equal(0, changes);
	}

	// ---- H7: Back to a Home with the warning asks again once its wait is over ----------------------------------------------------

	[Fact]
	public async Task BackToAHomeWithTheWarning_AsksAgainOnceItsWaitIsOver_NotBefore()
	{
		_resume = () => null;
		var home = await Home(); Say("failed", home);
		Assert.True(home.CanKeep);
		await home.OnNavigatedFrom();
		_resume = () => [Episode("Under way", 1, 10 * Minute)];

		await _ui.Run(() => home.Returned(null!, stale: false)); Say("back at once", home);
		Assert.Equal(1, _resumeAsks); // inside the wait: nothing asked, still said
		Assert.Equal(CouldNot, home.State.Title);
		await home.OnNavigatedFrom();

		_clock.Advance(HomeCache.RowBackoff(1));
		await _ui.Run(() => home.Returned(null!, stale: false)); Say("back after the wait", home);
		Assert.Equal(2, _resumeAsks);
		Assert.False(home.State.HasProblem);
		Assert.Equal("Under way@10", Names(home.ContinueItems));
		await home.OnNavigatedFrom();

		await _ui.Run(() => home.Returned(null!, stale: false));
		Assert.Equal(2, _resumeAsks); // well again: Back asks nothing
	}

	[Fact]
	public async Task BackToAHomeWithTheWarning_StillFailing_KeepsTheWarning_AndWaitsLonger()
	{
		_resume = () => null;
		var home = await Home();
		await home.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(1));
		await _ui.Run(() => home.Returned(null!, stale: false));
		Assert.Equal(2, _resumeAsks);
		Assert.Equal(CouldNot, home.State.Title);
		await home.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(1)); // its wait is 30 s now
		await _ui.Run(() => home.Returned(null!, stale: false));
		Assert.Equal(2, _resumeAsks);
		Assert.Equal(CouldNot, home.State.Title);
	}

	[Fact]
	public async Task BackToAHomeWithTheWarning_AfterAnotherHomeLoadedWell_AsksForItsOwnRows()
	{
		_resume = () => null;
		var old = await Home();
		await old.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(1));
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		await (await Home()).OnNavigatedFrom(); // Home opened again from the top bar: read, and saved well

		// Back to the first one: its rows are still the failed load's, so the warning can't just go
		await _ui.Run(() => old.Returned(null!, stale: false)); Say("back to the old one", old);
		Assert.Equal("Under way@10", Names(old.ContinueItems));
		Assert.False(old.State.HasProblem);
	}

	// found by the gate check's part 8: a Home left while it refreshed is not kept, and Back gives its entry an older Home's page
	[Fact]
	public async Task BackToAnOlderHome_AfterALaterOneReadANewerRow_ShowsTheRowAsItIsNow()
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 5 * Minute;
		var b = Film("B"); b.UserData!.PlaybackPositionTicks = 6 * Minute;
		_resume = () => [a, b];
		var old = await Home();
		await old.OnNavigatedFrom();
		_cache.MarkStale(); // B is played on elsewhere
		var b2 = Copy(b); b2.UserData!.PlaybackPositionTicks = 20 * Minute;
		_resume = () => [b2, Copy(a)];
		await (await Home()).OnNavigatedFrom(); // a later Home reads it, and saves the page fresh
		await _ui.Run(() => old.Returned(null!, stale: true)); Say("back to the old one", old);
		Assert.Equal("B@20|A@5", Names(old.ContinueItems));
	}

	[Fact]
	public async Task Control_BackToAHomeThatLoadedWell_AsksNothing_HoweverLongTheWait()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		var home = await Home();
		await home.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(3));
		await _ui.Run(() => home.Returned(null!, stale: false));
		Assert.Equal(1, _resumeAsks);
	}

	// ---- H6: an older refresh that ends last changes nothing of a newer one's ------------------------------------------------------

	[Theory]
	[InlineData(false)] // the older one fails last, after the newer one read everything
	[InlineData(true)]  // the older one reads everything last, after the newer one failed
	public async Task AnOlderRefreshBehindBackEndsLast_TheNewerOnesResultStays(bool olderIsGood)
	{
		BaseItemDto[]? good = [Episode("Under way", 1, 10 * Minute)];
		_resume = () => good;
		var home = await Home();
		await home.OnNavigatedFrom();
		_cache.MarkStale();

		var slow = new TaskCompletionSource<BaseItemDto[]?>();
		var asks = 0;
		_client.Setup(x => x.GetContinueWatching()).Returns(async () =>
		{
			var items = ++asks == 1 ? await slow.Task : olderIsGood ? null : good;
			return items is null ? null : new BaseItemDtoQueryResult { Items = [.. items] };
		});
		var older = _ui.Run(() => home.Returned(null!, stale: true)); // Back
		Assert.True(Until(() => asks == 1));
		await home.OnNavigatedFrom();                                  // Forward
		await _ui.Run(() => home.Returned(null!, stale: true));        // and Back: answered at once
		Assert.Equal(olderIsGood, home.State.HasProblem);
		slow.SetResult(olderIsGood ? good : null);
		await older; Say("the older one ended", home);
		Assert.Equal(olderIsGood, home.State.HasProblem);
		await _ui.Run(() => home.SaveNow()); // anything that saves the page as it is shown
		await home.OnNavigatedFrom();

		var next = await Home(); Say("next visit", next);
		Assert.Equal(olderIsGood, next.State.HasProblem);
		Assert.Equal(2, asks); // a well page is fresh; a failed one is inside its wait
	}

	[Fact]
	public async Task AHomeLeftWhileItLoaded_FailsAfterTheNextHomeLoadedWell_TheSavedPageStaysWell()
	{
		var slow = new TaskCompletionSource<BaseItemDto[]?>();
		var asks = 0;
		_client.Setup(x => x.GetContinueWatching()).Returns(async () =>
		{
			var items = ++asks == 1 ? await slow.Task : [Episode("Under way", 1, 10 * Minute)];
			return items is null ? null : new BaseItemDtoQueryResult { Items = [.. items] };
		});
		var first = Make();
		var loading = _ui.Run(() => first.OnNavigatedTo(null!));
		Assert.True(Until(() => asks == 1));
		await first.OnNavigatedFrom();
		await (await Home()).OnNavigatedFrom();
		slow.SetResult(null);
		await loading; Say("the first one failed", first);

		var next = await Home(); Say("next visit", next);
		Assert.False(next.State.HasProblem);
		Assert.Equal("Under way@10", Names(next.ContinueItems));
		Assert.Equal(2, asks);
	}

	// ---- H5: a watch state told again (Back's replay) is not a new mark ------------------------------------------------------------

	[Fact]
	public async Task AMarkToldAgainToAKeptPage_LeavesTheSavedPageFresh_AndCountsOnce()
	{
		var film = Film("Half"); film.UserData!.PlaybackPositionTicks = 10 * Minute;
		_resume = () => [film];
		_marked.Add(film.Id!.Value);
		var home = await Home();
		await home.OnNavigatedFrom();
		var before = _cache.ChangeCount;
		ItemUserData.Publish(film.Id.Value, new UserItemDataDto { IsFavorite = true }); // marked on its page
		Assert.Equal(before + 1, _cache.ChangeCount);

		// Back: Home's refresh begins, and the mark is told again to its cards while it is on its way
		var slow = new TaskCompletionSource();
		var asked = false;
		_client.Setup(x => x.GetContinueWatching()).Returns(async () => { _resumeAsks++; asked = true; await slow.Task; return new BaseItemDtoQueryResult { Items = [film] }; });
		var back = _ui.Run(() => home.Returned(null!, stale: true));
		Assert.True(Until(() => asked));
		var heard = 0;
		void Card(object? _, ItemUserDataChangedEventArgs e) => heard += e.ItemId == film.Id && e.ToldAgain ? 1 : 0;
		ItemUserData.Changed += Card;
		ItemUserData.PublishAgain(film.Id.Value, new UserItemDataDto { IsFavorite = true });
		ItemUserData.Changed -= Card;
		Assert.Equal(1, heard); // the cards still hear it
		slow.SetResult();
		await back;
		Assert.Equal(before + 1, _cache.ChangeCount);
		await home.OnNavigatedFrom();

		await Home();
		Assert.Equal(2, _resumeAsks); // the first load and Back's refresh: the next visit asks nothing
	}

	// ---- H4, the second outcome: a good read after a failed load ---------------------------------------------------------------------

	[Theory]
	[InlineData(false)]
	[InlineData(true)] // Home was opened again inside the wait: the warning is the saved page's
	public async Task TheReadAfterAStopAnswers_AndNothingElseWasUnread_TheWarningGoes_HereAndOnTheNextVisit(bool openedAgain)
	{
		var id = Guid.NewGuid();
		_resume = () => null;
		var home = await Home();
		if (openedAgain)
		{
			await home.OnNavigatedFrom();
			home = await Home();
		}

		Assert.Equal(CouldNot, home.State.Title);
		_resume = () => [Episode("Under way", 1, 20 * Minute, id: id)];
		await _ui.Run(() => home.OnPlay(Stopped(id, 20 * Minute))); Say("after the stop", home);
		Assert.False(home.State.HasProblem);
		Assert.Equal("Under way@20", Names(home.ContinueItems));
		await home.OnNavigatedFrom();

		var asks = _resumeAsks;
		var again = await Home(); Say("next visit", again);
		Assert.False(again.State.HasProblem);
		Assert.Equal("Under way@20", Names(again.ContinueItems));
		Assert.Equal(asks, _resumeAsks);
	}

	[Fact]
	public async Task TheReadAfterAStopAnswers_BothRowsEmpty_TheUsualLineIsSaidInPlaceOfTheWarning()
	{
		_resume = () => null;
		var home = await Home();
		Assert.Equal("", home.WatchingNote);
		_resume = () => []; // the one title was watched to the end
		await _ui.Run(() => home.OnPlay(Stopped(Guid.NewGuid(), 0))); Say("after the stop", home);
		Assert.False(home.State.HasProblem);
		Assert.Equal(HomeViewModel.NothingWatchingText, home.WatchingNote);
	}

	[Fact]
	public async Task TheReadAfterAStopAnswers_ButTheLibrariesWereUnreadToo_TheWarningStays()
	{
		var id = Guid.NewGuid();
		_resume = () => [Episode("Under way", 1, 10 * Minute, id: id)];
		_views = null;
		var home = await Home();
		Assert.Equal(CouldNot, home.State.Title);
		_resume = () => [Episode("Under way", 1, 20 * Minute, id: id)];
		await _ui.Run(() => home.OnPlay(Stopped(id, 20 * Minute))); Say("after the stop", home);
		Assert.Equal(CouldNot, home.State.Title); // the libraries are still unread
		await home.OnNavigatedFrom();
		Assert.Equal(CouldNot, (await Home()).State.Title);
	}

	[Fact]
	public async Task OneOfTheTwoReadsAfterAStopFails_TheWarningStays()
	{
		var id = Guid.NewGuid();
		_resume = () => null;
		var home = await Home();
		_resume = () => [Episode("Under way", 1, 20 * Minute, id: id)];
		_nextUp = () => null;
		await _ui.Run(() => home.OnPlay(Stopped(id, 20 * Minute))); Say("after the stop", home);
		Assert.Equal(CouldNot, home.State.Title);
		await home.OnNavigatedFrom();
		Assert.Equal(CouldNot, (await Home()).State.Title);
	}

	// ---- Editorial: the keyboard on an Up next line when the lines are made again ---------------------------------------------------------

	[Fact]
	public void EditorialsUpNext_TheKeyboardFollowsItsTitle_OrGoesToTheHero_OrToTheLineThatTookItsPlace()
	{
		var a = BaseItemViewModel.FromDto(Film("A")); var b = BaseItemViewModel.FromDto(Film("B")); var c = BaseItemViewModel.FromDto(Film("C"));
		var lines = EditorialHome.UpNext([a, b, c], [], hero: null);
		Assert.Equal(2, EditorialHome.UpNextKeyboard(lines, c.Dto.Id, 0, null));           // one came in ahead of it
		lines = EditorialHome.UpNext([a, b, c], [], hero: a);
		Assert.Null(EditorialHome.UpNextKeyboard(lines, a.Dto.Id, 1, a.Dto.Id));           // the hero's now
		Assert.Equal(1, EditorialHome.UpNextKeyboard(lines, Guid.NewGuid(), 4, a.Dto.Id)); // gone: the last line
		Assert.Equal(0, EditorialHome.UpNextKeyboard(lines, null, 0, null));               // a title with no id: its place
		Assert.Null(EditorialHome.UpNextKeyboard([], b.Dto.Id, 0, a.Dto.Id));              // no line left
	}

	// ---- the review of a85a3a26 (H-2, H-3, H-4, M-2) --------------------------------------------------------------------------------------

	[Fact]
	public async Task BackToAnOlderHome_ThatCouldNotBeReadAgain_LeavesALaterHomesSavedPage()
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 5 * Minute;
		var b = Film("B"); b.UserData!.PlaybackPositionTicks = 6 * Minute;
		_resume = () => [a, b];
		var old = await Home();
		await old.OnNavigatedFrom();
		_cache.MarkStale(); // B is played on elsewhere
		var b2 = Copy(b); b2.UserData!.PlaybackPositionTicks = 20 * Minute;
		_resume = () => [b2, Copy(a)];
		await (await Home()).OnNavigatedFrom();
		_resume = () => null;
		await _ui.Run(() => old.Returned(null!, stale: true)); Say("back to the old one, refused", old);
		Assert.Equal(CouldNot, old.State.Title);
		Assert.False(_cache.MayAskRowAgain(Server, User, HomeCache.WholePage)); // the failure still has its wait
		await old.OnNavigatedFrom();

		var next = await Home(); Say("next visit", next);
		Assert.Equal("B@20|A@5", Names(next.ContinueItems));
	}

	[Theory]
	[InlineData(false)] // the load's own read fails, after the stop's read answered
	[InlineData(true)]  // the load's own read answers, after the stop's read failed
	public async Task AStopReportedWhileHomeLoads_TheNewestReadSaysHowHomeIs(bool loadIsGood)
	{
		var id = Guid.NewGuid();
		BaseItemDto[] good = [Episode("Under way", 1, 20 * Minute, id: id)];
		var slow = new TaskCompletionSource<BaseItemDto[]?>();
		var asks = 0;
		_client.Setup(x => x.GetContinueWatching()).Returns(async () =>
		{
			var items = ++asks == 1 ? await slow.Task : loadIsGood ? null : good;
			return items is null ? null : new BaseItemDtoQueryResult { Items = [.. items] };
		});
		var home = Make();
		var loading = _ui.Run(() => home.OnNavigatedTo(null!));
		Assert.True(Until(() => asks == 1));
		await _ui.Run(() => home.OnPlay(Stopped(id, 20 * Minute)));
		Assert.Equal(2, asks);
		slow.SetResult(loadIsGood ? good : null);
		await loading; Say("loaded", home);
		Assert.Equal(loadIsGood, home.State.HasProblem);
		await home.OnNavigatedFrom();

		var next = await Home(); Say("next visit", next);
		Assert.Equal(loadIsGood, next.State.HasProblem);
		Assert.Equal(2, asks); // a well page is fresh; a failed one is inside its wait
		await next.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(1)); // one failure, one wait
		await Home();
		Assert.Equal(loadIsGood ? 3 : 2, asks);
	}

	[Fact]
	public async Task TheReadAfterAStopAnswersEmpty_ButTheNewRowsFailed_NeverSaysThereIsNothingToWatch()
	{
		_resume = () => null;
		_latest = _ => null;
		var home = await Home(); Say("failed", home);
		var title = home.State.Title;
		Assert.True(home.State.IsFailed);
		_resume = () => [];
		await _ui.Run(() => home.OnPlay(Stopped(Guid.NewGuid(), 0))); Say("after the stop", home);
		Assert.True(home.State.IsFailed);
		Assert.Equal(title, home.State.Title);
	}

	[Fact]
	public async Task NewFilmsFailed_HomeOpenedAgainInsideItsWait_TryAgainAsksAndShowsTheCards()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		_latest = _ => null;
		await (await Home()).OnNavigatedFrom();
		var home = await Home(); Say("opened again", home);
		var row = Assert.Single(home.RecentItems);
		Assert.True(row.IsMerged && row.IsFailed);
		_latest = _ => [Film("A film")];
		await _ui.Run(() => row.TryAgainCommand.ExecuteAsync(null)); Say("tried again", home);
		Assert.False(row.IsFailed);
		Assert.Equal("A film@0", Names(row.Items));
	}

	[Fact]
	public void AListAnsweredBusyAndRefused_SaysBusy()
	{
		var trace = AnswerTrace.Begin();
		trace.Answered(System.Net.HttpStatusCode.NotFound, null);
		Assert.Contains("refused the request", LoadMessages.WhyNotRead());
		trace.Answered(System.Net.HttpStatusCode.TooManyRequests, null);
		Assert.Contains("is busy just now", LoadMessages.WhyNotRead());
	}
}
