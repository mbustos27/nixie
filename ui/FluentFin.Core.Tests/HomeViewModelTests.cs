using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// fluentfin-mpv: the progressive home page. Every request goes out at once, each part of the page shows a placeholder
/// until its own answer is in, the "Recently added" rows keep the server's view order whatever order the answers come in,
/// and a row with nothing (or a failed request) goes away. The last page is shown at once from HomeCache and refreshed
/// unless it is fresh. The client is a mock whose answers the test releases one by one.
/// </summary>
public sealed class HomeViewModelTests : IDisposable
{
	static HomeViewModelTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private static readonly BaseItemDto Movies = View("Movies", BaseItemDto_CollectionType.Movies);
	private static readonly BaseItemDto Music = View("Music", BaseItemDto_CollectionType.Music);
	private static readonly BaseItemDto Shows = View("Shows", BaseItemDto_CollectionType.Tvshows);
	private static readonly BaseItemDto Kids = View("Kids", BaseItemDto_CollectionType.Movies);
	private static readonly BaseItemDto HomeVideos = View("Home videos", BaseItemDto_CollectionType.Homevideos);
	private static readonly BaseItemDto BoxSets = View("Collections", BaseItemDto_CollectionType.Boxsets); // 1.4.0: no "New in Collections" row, never asked for

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly TaskCompletionSource<BaseItemDtoQueryResult?> _continue = new();
	private readonly TaskCompletionSource<BaseItemDtoQueryResult?> _nextUp = new();
	private readonly Dictionary<Guid, TaskCompletionSource<List<BaseItemDto>?>> _latest = [];
	private readonly List<string> _latestAsked = [];
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "fluentfin-home-test-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;

	public HomeViewModelTests()
	{
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		_client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000001"));
		_client.Setup(x => x.GetContinueWatching()).Returns(_continue.Task);
		_client.Setup(x => x.GetNextUp()).Returns(_nextUp.Task);
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([Movies, Music, Shows, Kids, HomeVideos, BoxSets]);
		foreach (var view in new[] { Movies, Music, Shows, Kids, HomeVideos, BoxSets })
		{
			_latest[view.Id!.Value] = new();
		}
		_client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>()))
			.Returns((BaseItemDto library) => { lock (_latestAsked) { _latestAsked.Add(library.Name!); } return _latest[library.Id!.Value].Task; });
	}

	public void Dispose()
	{
		_cache.Dispose();
		if (Directory.Exists(_folder))
		{
			TestFolder.Delete(_folder); // a save may still be writing behind a test that ended
		}
	}

	// 1.13 (D1): these tests are of the "New in" rows of each library (Settings' "A New in row for each library" on); Home113Tests has
	// "New films" and "New shows", the default
	private HomeViewModel NewHome(HomeCache? cache = null) => new(_client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()), cache ?? _cache,
		Home113Tests.EachLibrary());

	private void AnswerEverything()
	{
		_continue.TrySetResult(new BaseItemDtoQueryResult { Items = [Item("Half watched")] });
		_nextUp.TrySetResult(new BaseItemDtoQueryResult { Items = [Item("Next episode")] });
		_latest[Movies.Id!.Value].TrySetResult([Item("Movie 1")]);
		_latest[Shows.Id!.Value].TrySetResult(null);
		_latest[Kids.Id!.Value].TrySetResult([Item("Kid 1")]);
		_latest[HomeVideos.Id!.Value].TrySetResult([]);
	}

	[Fact]
	public async Task BackToAFreshHome_ShowsItAtOnce_AndAsksTheServerNothing_UntilItChangesOrAges()
	{
		// 1.14.5 (BH-1123-m1): every row read (Shows has nothing new): a page with a row that failed alone is never fresh
		// (HomeOpenedAgainSoon_AfterARowFailedAlone_...)
		_latest[Shows.Id!.Value].SetResult([]);
		AnswerEverything();
		await NewHome().OnNavigatedTo(null!);
		_client.Invocations.Clear();

		// Back to Home: the page is there at once, nothing is asked
		var back = NewHome();
		var navigation = back.OnNavigatedTo(null!);
		Assert.True(navigation.IsCompleted);
		Assert.False(back.IsContinueLoading || back.IsNextUpLoading || back.IsLoading);
		Assert.Equal(["Half watched"], back.ContinueItems.Select(x => x.Dto.Name));
		Assert.Equal(["Next episode"], back.NextUpItems.Select(x => x.Dto.Name));
		Assert.Equal(["Movies", "Kids"], back.RecentItems.Select(x => x.Library.Name));
		Assert.All(back.RecentItems, x => Assert.False(x.IsLoading));
		Assert.DoesNotContain(_client.Invocations, x => x.Method.Name.StartsWith("Get", StringComparison.Ordinal));

		// something was watched (the server says so): the next visit shows the page and asks again
		_socket.OnNext(new UserDataChangedMessage { Data = new UserDataChangeInfo { UserDataList = [] } });
		await NewHome().OnNavigatedTo(null!);
		_client.Verify(x => x.GetContinueWatching(), Times.Once);
		_client.Verify(x => x.GetNextUp(), Times.Once);
		_client.Verify(x => x.GetLatestItems(It.IsAny<BaseItemDto>()), Times.Exactly(4));

		await NewHome().OnNavigatedTo(null!);
		_client.Verify(x => x.GetContinueWatching(), Times.Once);

		// or it got old
		_clock.Advance(HomeCache.FreshFor + TimeSpan.FromSeconds(1));
		await NewHome().OnNavigatedTo(null!);
		_client.Verify(x => x.GetContinueWatching(), Times.Exactly(2));
	}

	[Fact]
	public async Task AfterARestart_TheLastPageShowsAtOnce_AndOnlyWhatChangedIsReplaced()
	{
		using (var lastRun = new HomeCache(_folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), _clock))
		{
			await lastRun.Save(_client.Object.BaseUrl, _client.Object.UserId, new HomeSnapshot(
				[Item("Half watched", A), Item("Other", B)],
				[Item("Next episode", C)],
				[new HomeSnapshotRow(Movies, [Item("Movie 1", D)]), new HomeSnapshotRow(Shows, [Item("Show 1", E)]), new HomeSnapshotRow(Kids, [Item("Kid 1", F)])],
				[HomeVideos.Id!.Value]), 0);
		}

		using var ui = new UiThread();
		using var cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		var home = await ui.Invoke(() => NewHome(cache));
		var navigation = ui.Run(() => home.OnNavigatedTo(null!));
		Assert.True(SpinWait.SpinUntil(() => { lock (_latestAsked) { return _latestAsked.Count == 4; } }, TimeSpan.FromSeconds(5)));

		// before any answer: the saved page, every row asked for again, and no placeholder for Home videos, which had
		// nothing recent last time (a row that came and went would move the rows below it)
		var (continueShown, moviesShown) = await ui.Invoke(() =>
		{
			Assert.False(home.IsContinueLoading || home.IsNextUpLoading);
			Assert.True(home.HasContinueItems && home.HasNextUpItems);
			Assert.Equal(["Half watched", "Other"], home.ContinueItems.Select(x => x.Dto.Name));
			Assert.Equal(["Movies", "Shows", "Kids"], home.RecentItems.Select(x => x.Library.Name));
			Assert.All(home.RecentItems, x => Assert.False(x.IsLoading));
			return (home.ContinueItems, home.RecentItems[0].Items);
		});

		await ui.Invoke(() =>
		{
			_continue.SetResult(new BaseItemDtoQueryResult { Items = [Item("Half watched", A), Item("Other", B)] }); // as saved
			_nextUp.SetResult(new BaseItemDtoQueryResult { Items = [Item("Episode after", G)] });                       // changed
			_latest[Movies.Id!.Value].SetResult([Item("Movie 1", D)]);                                               // as saved
			_latest[Shows.Id!.Value].SetResult(null);                                                                // failed
			_latest[Kids.Id!.Value].SetResult([]);                                                                    // nothing now
			_latest[HomeVideos.Id!.Value].SetResult([Item("Boxset 1")]);                                           // something now
			return 0;
		});
		await navigation;

		await ui.Invoke(() =>
		{
			Assert.Same(continueShown, home.ContinueItems);
			Assert.Equal(["Episode after"], home.NextUpItems.Select(x => x.Dto.Name));
			Assert.Equal(["Movies", "Shows", "Home videos"], home.RecentItems.Select(x => x.Library.Name));
			Assert.Equal(["Boxset 1"], home.RecentItems[2].Items.Select(x => x.Dto.Name));
			Assert.Same(moviesShown, home.RecentItems[0].Items);
			Assert.Equal(["Show 1"], home.RecentItems[1].Items.Select(x => x.Dto.Name));
			Assert.False(home.IsLoading);
			return 0;
		});

		// what it now shows is what the next visit shows, without asking
		var next = await cache.Get(_client.Object.BaseUrl, _client.Object.UserId);
		Assert.True(next.IsFresh);
		Assert.Equal(["Episode after"], next.Snapshot!.NextUpItems.Select(x => x.Name));
		Assert.Equal(["Movies", "Shows", "Home videos"], next.Snapshot.Rows.Select(x => x.Library.Name));
		Assert.Equal([Kids.Id!.Value], next.Snapshot.EmptyLibraries);
	}

	private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid(), E = Guid.NewGuid(), F = Guid.NewGuid(), G = Guid.NewGuid();

	[Fact]
	public async Task EveryRowIsAskedForAtOnce_AndAppearsWhenItsOwnAnswerIsIn_InViewOrder()
	{
		var home = NewHome();
		var navigation = home.OnNavigatedTo(null!);

		// nothing has answered: every part of the page is a placeholder, every row has been asked for, Music has no row
		Assert.True(home.IsLoading);
		Assert.True(home.IsContinueLoading);
		Assert.True(home.IsNextUpLoading);
		Assert.Equal(["Movies", "Shows", "Kids", "Home videos"], home.RecentItems.Select(x => x.Library.Name));
		Assert.All(home.RecentItems, x => Assert.True(x.IsLoading));
		Assert.Equal(["Movies", "Shows", "Kids", "Home videos"], _latestAsked);
		_client.Verify(x => x.GetContinueWatching(), Times.Once);
		_client.Verify(x => x.GetNextUp(), Times.Once);

		// the third row answers first: it shows, the rows above it stay placeholders in their places
		_latest[Kids.Id!.Value].SetResult([Item("Kid 1"), Item("Kid 2")]);
		Assert.Equal(["Movies", "Shows", "Kids", "Home videos"], home.RecentItems.Select(x => x.Library.Name));
		var kids = home.RecentItems[2];
		Assert.False(kids.IsLoading);
		Assert.Equal(["Kid 1", "Kid 2"], kids.Items.Select(x => x.Dto.Name));
		Assert.True(home.RecentItems[0].IsLoading);
		Assert.True(home.RecentItems[1].IsLoading);

		// nothing recent: the row goes; 1.12.3: a failed request leaves the row, with its line and Try again
		_latest[HomeVideos.Id!.Value].SetResult([]);
		_latest[Shows.Id!.Value].SetResult(null);
		Assert.Equal(["Movies", "Shows", "Kids"], home.RecentItems.Select(x => x.Library.Name));
		Assert.True(home.RecentItems[1].IsFailed);

		// Continue Watching shows on its own; an empty Next Up stops loading and has no items (its section goes)
		_continue.SetResult(new BaseItemDtoQueryResult { Items = [Item("Half watched")] });
		Assert.False(home.IsContinueLoading);
		Assert.True(home.HasContinueItems);
		Assert.Equal(["Half watched"], home.ContinueItems.Select(x => x.Dto.Name));
		_nextUp.SetResult(new BaseItemDtoQueryResult { Items = [] });
		Assert.False(home.IsNextUpLoading);
		Assert.False(home.HasNextUpItems);

		// the page is loading until the last answer
		Assert.True(home.IsLoading);
		Assert.False(navigation.IsCompleted);
		_latest[Movies.Id!.Value].SetResult([Item("Movie 1")]);
		await navigation;
		Assert.False(home.IsLoading);
		Assert.Equal(["Movies", "Shows", "Kids"], home.RecentItems.Select(x => x.Library.Name));
		Assert.All(home.RecentItems, x => Assert.False(x.IsLoading));
		Assert.Equal([true, false, true], home.RecentItems.Select(x => x.HasCards));
		_client.Verify(x => x.GetLatestItems(It.Is<BaseItemDto>(v => v.Id == Music.Id)), Times.Never);
	}

	[Fact]
	public async Task FailedContinueAndNextUp_StopLoading_WithNoSection()
	{
		var home = NewHome();
		var navigation = home.OnNavigatedTo(null!);

		_continue.SetResult(null);
		_nextUp.SetResult(null);
		foreach (var latest in _latest.Values)
		{
			latest.TrySetResult(null);
		}
		await navigation;

		Assert.False(home.IsContinueLoading);
		Assert.False(home.IsNextUpLoading);
		Assert.False(home.HasContinueItems);
		Assert.False(home.HasNextUpItems);
		// 1.12.3: each "New in" row that failed says so, with Try again (the page's own message says the rest)
		Assert.Equal(["Movies", "Shows", "Kids", "Home videos"], home.RecentItems.Select(x => x.Library.Name));
		Assert.All(home.RecentItems, x => Assert.True(x.IsFailed && !x.IsLoading && !x.HasCards && x.Items.Count == 0));
		Assert.False(home.IsLoading);
	}

	// ---- 1.12.3 (QOL pass 2, item 20): a row that fails alone shows a line with Try again, where it was taken off the page ----

	private async Task<(HomeViewModel Home, NamedQueryResult Shows)> HomeWithShowsFailed()
	{
		var home = NewHome();
		var navigation = home.OnNavigatedTo(null!);
		_continue.SetResult(new BaseItemDtoQueryResult { Items = [Item("Half watched")] });
		_nextUp.SetResult(new BaseItemDtoQueryResult { Items = [] });
		_latest[Movies.Id!.Value].SetResult([Item("Movie 1")]);
		_latest[Shows.Id!.Value].SetResult(null);
		_latest[Kids.Id!.Value].SetResult([]);
		_latest[HomeVideos.Id!.Value].SetResult([]);
		await navigation;
		return (home, Assert.Single(home.RecentItems, x => x.Library.Name == "Shows"));
	}

	[Fact]
	public async Task ARowThatFailsAlone_ShowsItsLineAndTryAgain_InItsPlace_AndIsNotSaved()
	{
		var (home, shows) = await HomeWithShowsFailed();

		Assert.Equal(["Movies", "Shows"], home.RecentItems.Select(x => x.Library.Name)); // in its place, in the server's order
		Assert.True(shows.IsFailed);
		Assert.False(shows.IsLoading);
		Assert.False(shows.HasCards);
		Assert.Equal("Nixie couldn't load this row just now.", shows.LineText);
		Assert.Equal("Try again: New in Shows", shows.TryAgainName);
		Assert.True(shows.TryAgainCommand.CanExecute(null));
		Assert.Equal(LoadStatus.Loaded, home.State.Status); // the row's own line, not the page's message
		var saved = await _cache.Get(_client.Object.BaseUrl, _client.Object.UserId);
		Assert.Equal(["Movies"], saved.Snapshot!.Rows.Select(x => x.Library.Name)); // a failed row isn't saved
		Assert.DoesNotContain(Shows.Id!.Value, saved.Snapshot.EmptyLibraries);   // nor taken for an empty library
	}

	// Nixie 1.14.5 (BH-1123-m1): Home opened again within five minutes showed the saved page as fresh: the row that had failed on its
	// own was gone, its Try again with it, and nothing was asked. The review of wip/1145-minors, Minor 5: and not the whole page asked
	// again on every visit (Silo's shelves with it, to a server that may be answering Busy): that row alone, after its wait
	[Fact]
	public async Task HomeOpenedAgainSoon_AfterARowFailedAlone_ShowsItInItsPlace_AndAsksThatRowAlone_AfterAGrowingWait()
	{
		await HomeWithShowsFailed();
		var saved = await _cache.Get(_client.Object.BaseUrl, _client.Object.UserId);
		Assert.Equal(["Movies"], saved.Snapshot!.Rows.Select(x => x.Library.Name)); // the snapshot keeps the rows that loaded
		Assert.True(saved.IsFresh);
		Assert.Equal([("Shows", 1)], saved.FailedRows.Select(x => (x.Library.Name!, x.Index)));

		async Task<HomeViewModel> Visit()
		{
			_client.Invocations.Clear();
			var home = NewHome();
			await home.OnNavigatedTo(null!);
			_client.Verify(x => x.GetContinueWatching(), Times.Never); // never the whole page
			_client.Verify(x => x.GetNextUp(), Times.Never);
			_client.Verify(x => x.GetLatestItems(It.Is<BaseItemDto>(l => l.Name != "Shows")), Times.Never);
			return home;
		}

		int AskedForShows() => _client.Invocations.Count(x => x.Method.Name == nameof(IJellyfinClient.GetLatestItems));

		// at once: its line and Try again in its place, not asked yet (its first wait, 15 s)
		var soon = await Visit();
		Assert.Equal(["Movies", "Shows"], soon.RecentItems.Select(x => x.Library.Name));
		var shows = Assert.Single(soon.RecentItems, x => x.Library.Name == "Shows");
		Assert.True(shows.IsFailed);
		Assert.True(shows.TryAgainCommand.CanExecute(null));
		Assert.Equal(0, AskedForShows());

		// after the wait: asked again, alone; it fails again: its line again, and the next wait is longer (30 s)
		_clock.Advance(TimeSpan.FromSeconds(16));
		_latest[Shows.Id!.Value] = new();
		_latest[Shows.Id!.Value].SetResult(null);
		var again = await Visit();
		Assert.Equal(1, AskedForShows());
		Assert.True(Assert.Single(again.RecentItems, x => x.Library.Name == "Shows").IsFailed);
		_clock.Advance(TimeSpan.FromSeconds(16));
		await Visit();
		Assert.Equal(0, AskedForShows());

		// after that wait: answered: its cards, saved with the page, no failed row left (the next visit asks nothing)
		_clock.Advance(TimeSpan.FromSeconds(16));
		_latest[Shows.Id!.Value] = new();
		_latest[Shows.Id!.Value].SetResult([Item("Show 1")]);
		var answered = await Visit();
		Assert.Equal(1, AskedForShows());
		Assert.Equal(["Show 1"], Assert.Single(answered.RecentItems, x => x.Library.Name == "Shows").Items.Select(x => x.Dto.Name));
		var now = await _cache.Get(_client.Object.BaseUrl, _client.Object.UserId);
		Assert.Empty(now.FailedRows);
		Assert.Contains("Shows", now.Snapshot!.Rows.Select(x => x.Library.Name));
		await Visit();
		Assert.Equal(0, AskedForShows());
	}

	[Fact]
	public async Task TryAgain_KeepsTheLineWhileItAsks_OnceForTwoPresses_ThenShowsTheCards()
	{
		var (_, shows) = await HomeWithShowsFailed();
		var again = _latest[Shows.Id!.Value] = new();

		var first = shows.TryAgainCommand.ExecuteAsync(null);
		Assert.False(first.IsCompleted);
		Assert.True(shows.IsRetrying);
		Assert.True(shows.IsFailed);                       // the line stays (no placeholder: no jump if it fails again)
		Assert.False(shows.IsLoading);
		Assert.Equal("Asking again…", shows.LineText);
		Assert.True(shows.TryAgainCommand.CanExecute(null)); // never disabled: the button keeps the keyboard
		await shows.TryAgainCommand.ExecuteAsync(null);      // a second press while it asks (a double click): nothing more is asked.
		                                                     // Not a held Enter on a server that fails at once: each repeat comes after
		                                                     // the answer. Those repeats never press (FluentFin.Tests' RowRetryRulesTests)
		Assert.Equal(2, _latestAsked.Count(x => x == "Shows"));

		again.SetResult([Item("Show 1"), Item("Show 2")]);
		await first;
		Assert.False(shows.IsFailed);
		Assert.False(shows.IsRetrying);
		Assert.True(shows.HasCards);
		Assert.Equal(["Show 1", "Show 2"], shows.Items.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task TryAgain_ThatFailsAgain_ShowsTheLineAgain_AndCanBePressedAgain()
	{
		var (home, shows) = await HomeWithShowsFailed();
		_latest[Shows.Id!.Value] = new();
		var press = shows.TryAgainCommand.ExecuteAsync(null);
		_latest[Shows.Id!.Value].SetResult(null);
		await press;

		Assert.True(shows.IsFailed);
		Assert.False(shows.IsRetrying);
		Assert.Equal("Nixie couldn't load this row just now.", shows.LineText);
		Assert.Contains(shows, home.RecentItems);

		_latest[Shows.Id!.Value] = new();
		press = shows.TryAgainCommand.ExecuteAsync(null);
		_latest[Shows.Id!.Value].SetResult([]); // nothing new there now: the row goes, as any empty one
		await press;
		Assert.DoesNotContain(shows, home.RecentItems);
		Assert.Equal(3, _latestAsked.Count(x => x == "Shows"));
	}

	// the review of wip/1122-small, Minor 2: the page saved before the row was read had no row there, and Home opened again within five
	// minutes showed that saved page as it was
	[Fact]
	public async Task TryAgain_ThatBringsTheCards_SavesThePage_SoHomeOpenedAgainShowsThem()
	{
		var (_, shows) = await HomeWithShowsFailed();
		_latest[Shows.Id!.Value] = new();
		var press = shows.TryAgainCommand.ExecuteAsync(null);
		_latest[Shows.Id!.Value].SetResult([Item("Show 1")]);
		await press;

		var saved = await _cache.Get(_client.Object.BaseUrl, _client.Object.UserId);
		Assert.True(saved.IsFresh);
		Assert.Equal(["Movies", "Shows"], saved.Snapshot!.Rows.Select(x => x.Library.Name));

		_client.Invocations.Clear();
		var again = NewHome();
		await again.OnNavigatedTo(null!);
		Assert.Equal(["Show 1"], Assert.Single(again.RecentItems, x => x.Library.Name == "Shows").Items.Select(x => x.Dto.Name));
		_client.Verify(x => x.GetLatestItems(It.IsAny<BaseItemDto>()), Times.Never); // the saved page, fresh: nothing asked
	}

	[Fact]
	public async Task TryAgain_ThatFindsNothingNew_SavesThePage_WithTheLibraryEmpty()
	{
		var (_, shows) = await HomeWithShowsFailed();
		_latest[Shows.Id!.Value] = new();
		var press = shows.TryAgainCommand.ExecuteAsync(null);
		_latest[Shows.Id!.Value].SetResult([]);
		await press;

		var saved = await _cache.Get(_client.Object.BaseUrl, _client.Object.UserId);
		Assert.Contains(Shows.Id!.Value, saved.Snapshot!.EmptyLibraries);
	}

	[Fact]
	public async Task TryAgain_AnsweredAfterAnotherSignIn_IsNotSavedAsTheirs()
	{
		var (_, shows) = await HomeWithShowsFailed();
		var server = _client.Object.BaseUrl;
		var user = _client.Object.UserId;
		_latest[Shows.Id!.Value] = new();
		var press = shows.TryAgainCommand.ExecuteAsync(null);
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000002")); // a profile switched while it asked
		_latest[Shows.Id!.Value].SetResult([Item("Show 1")]);
		await press;

		Assert.Equal(["Movies"], (await _cache.Get(server, user)).Snapshot!.Rows.Select(x => x.Library.Name));
		Assert.Null((await _cache.Get(server, _client.Object.UserId)).Snapshot);
	}

	[Fact]
	public async Task AFailedRow_ComesBackWithThePagesRefresh_AndTryAgainOnARowNoLongerShown_AsksNothing()
	{
		var (home, shows) = await HomeWithShowsFailed();
		_latest[Shows.Id!.Value] = new();
		_latest[Shows.Id!.Value].SetResult([Item("Show 1")]);
		_latest[Movies.Id!.Value] = new();
		_latest[Movies.Id!.Value].SetResult([Item("Movie 1")]);
		_latest[Kids.Id!.Value] = new();
		_latest[Kids.Id!.Value].SetResult([]);
		_latest[HomeVideos.Id!.Value] = new();
		_latest[HomeVideos.Id!.Value].SetResult([]);

		await home.State.RetryCommand.ExecuteAsync(null); // R, or the page's own Try again
		Assert.Same(shows, Assert.Single(home.RecentItems, x => x.Library.Name == "Shows")); // the same row, now with its cards
		Assert.False(shows.IsFailed);
		Assert.Equal(["Show 1"], shows.Items.Select(x => x.Dto.Name));

		// a row the page dropped since: its Try again (a press that lands late) asks nothing
		var asked = _latestAsked.Count;
		shows.IsFailed = true;
		home.RecentItems.Remove(shows);
		await shows.TryAgainCommand.ExecuteAsync(null);
		Assert.Equal(asked, _latestAsked.Count);
	}

	[Fact]
	public void AWatchedItem_LeavesContinueWatching_WhileOtherRowsAreStillLoading()
	{
		var watched = Item("Half watched");
		var home = NewHome();
		_ = home.OnNavigatedTo(null!);
		_continue.SetResult(new BaseItemDtoQueryResult { Items = [watched, Item("Other")] });
		Assert.True(home.IsLoading);

		_socket.OnNext(new UserDataChangedMessage
		{
			Data = new UserDataChangeInfo { UserDataList = [new UserItemDataDto { ItemId = watched.Id, Played = true, PlaybackPositionTicks = 0 }] },
		});

		// the handler runs on the main-thread scheduler, a moment later in a test
		Assert.True(SpinWait.SpinUntil(() => home.ContinueItems.Count == 1, TimeSpan.FromSeconds(5)), "the watched item stayed in Continue Watching");
		Assert.Equal(["Other"], home.ContinueItems.Select(x => x.Dto.Name));
		Assert.True(home.HasContinueItems);
	}

	// ---- review fixes (home-fixes): the session changing under a load, a saved page's empty sections, new artwork, and
	// answers older than a watch-state change

	private static readonly Guid Alice = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
	private static readonly Guid Bob = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

	[Fact]
	public async Task ALoadThatEndsAfterAnotherUserSignedIn_IsSavedForNobody()
	{
		// Alice's Continue Watching is slow; she signs out and Bob signs in before it answers
		var user = Alice;
		_client.SetupGet(x => x.UserId).Returns(() => user);
		var home = NewHome();
		var navigation = home.OnNavigatedTo(null!);

		await home.OnNavigatedFrom();
		user = Bob;
		AnswerEverything();
		await navigation;

		// not under Bob's key (his next Back to Home would show Alice's page, and her history would land in his file), and
		// not under Alice's either: what is shown was read for a session that is over
		Assert.Null((await _cache.Get(_client.Object.BaseUrl, Bob)).Snapshot);
		Assert.Null((await _cache.Get(_client.Object.BaseUrl, Alice)).Snapshot);
		Assert.False(Directory.Exists(_folder) && Directory.EnumerateFiles(_folder).Any());
	}

	[Fact]
	public async Task ASavedPagesEmptySections_ShowNoPlaceholders_WhileItRefreshes()
	{
		// the last run's page had nothing in Continue Watching or Next Up: on the next start those sections stay hidden while
		// the page is asked for again (6 placeholder cards that then collapse would move every row below them)
		using (var lastRun = new HomeCache(_folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), _clock))
		{
			await lastRun.Save(_client.Object.BaseUrl, _client.Object.UserId, new HomeSnapshot([], [], [new HomeSnapshotRow(Movies, [Item("Movie 1")])], OtherLibraries), 0);
		}

		using var cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		var home = NewHome(cache);
		var navigation = home.OnNavigatedTo(null!);
		Assert.True(SpinWait.SpinUntil(() => { lock (_latestAsked) { return _latestAsked.Count == 4; } }, TimeSpan.FromSeconds(5)), "the refresh did not start");

		Assert.Equal(["Movies"], home.RecentItems.Select(x => x.Library.Name));
		Assert.False(home.IsContinueLoading, "the empty Continue Watching showed placeholders while the saved page refreshed");
		Assert.False(home.IsNextUpLoading, "the empty Next Up showed placeholders while the saved page refreshed");

		AnswerEverything();
		await navigation;
		Assert.Equal(["Half watched"], home.ContinueItems.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task NewArtwork_KeepsTheCards_ButReachesThemAndTheSavedPage()
	{
		var episode = Guid.NewGuid();
		var movie = Guid.NewGuid();
		using (var lastRun = new HomeCache(_folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), _clock))
		{
			await lastRun.Save(_client.Object.BaseUrl, _client.Object.UserId, new HomeSnapshot(
				[Tagged(Item("Half watched", episode), "old")], [], [new HomeSnapshotRow(Movies, [Tagged(Item("Movie 1", movie), "old")])], OtherLibraries), 0);
		}

		using var cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		var home = NewHome(cache);
		var navigation = home.OnNavigatedTo(null!);
		Assert.True(SpinWait.SpinUntil(() => home.ContinueItems.Count == 1 && home.RecentItems.Count == 1, TimeSpan.FromSeconds(5)));
		var continueShown = home.ContinueItems;
		var moviesShown = home.RecentItems[0].Items;

		// the same items, watch state and all: only the artwork changed
		_continue.SetResult(new BaseItemDtoQueryResult { Items = [Tagged(Item("Half watched", episode), "new")] });
		_nextUp.SetResult(new BaseItemDtoQueryResult { Items = [] });
		_latest[Movies.Id!.Value].SetResult([Tagged(Item("Movie 1", movie), "new")]);
		foreach (var latest in _latest.Values)
		{
			latest.TrySetResult([]);
		}
		await navigation;

		Assert.Same(continueShown, home.ContinueItems);
		Assert.Same(moviesShown, home.RecentItems[0].Items);
		Assert.Equal("new", Tag(home.ContinueItems[0].Dto));
		Assert.Equal("new", Tag(home.RecentItems[0].Items[0].Dto));
		var saved = (await cache.Get(_client.Object.BaseUrl, _client.Object.UserId)).Snapshot!;
		Assert.Equal("new", Tag(saved.ContinueItems[0]));
		Assert.Equal("new", Tag(saved.Rows[0].Items[0]));
	}

	[Fact]
	public async Task AnAnswerAskedForBeforeAWatchStateChange_DoesNotUndoIt()
	{
		var watched = Guid.NewGuid();
		var nextEpisode = Guid.NewGuid();
		var movie = Guid.NewGuid();
		using (var lastRun = new HomeCache(_folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), _clock))
		{
			await lastRun.Save(_client.Object.BaseUrl, _client.Object.UserId, new HomeSnapshot(
				[Item("Half watched", watched), Item("Other", A)], [Item("Next episode", nextEpisode)], [new HomeSnapshotRow(Movies, [Item("Movie 1", movie)])], OtherLibraries), 0);
		}

		// Next Up is asked for twice: by the load, and again by the watch-state change (its episode was watched)
		var nextUpAgain = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		var nextUps = new Queue<Task<BaseItemDtoQueryResult?>>([_nextUp.Task, nextUpAgain.Task]);
		_client.Setup(x => x.GetNextUp()).Returns(() => nextUps.Dequeue());

		using var cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		var home = NewHome(cache);
		var navigation = home.OnNavigatedTo(null!);
		Assert.True(SpinWait.SpinUntil(() => { lock (_latestAsked) { return _latestAsked.Count == 4; } }, TimeSpan.FromSeconds(5)), "the refresh did not start");

		// while the load waits: "Movie 1", "Half watched" and "Next episode" are watched to the end (Next Up last: the handler
		// waits there for Next Up to be asked for again)
		_socket.OnNext(new UserDataChangedMessage
		{
			Data = new UserDataChangeInfo
			{
				UserDataList =
				[
					new UserItemDataDto { ItemId = movie, Played = true, PlaybackPositionTicks = 0 },
					new UserItemDataDto { ItemId = watched, Played = true, PlaybackPositionTicks = 0 },
					new UserItemDataDto { ItemId = nextEpisode, Played = true, PlaybackPositionTicks = 0 },
				],
			},
		});
		Assert.True(SpinWait.SpinUntil(() => home.ContinueItems.Count == 1 && nextUps.Count == 0, TimeSpan.FromSeconds(5)), "the watch-state change was not handled");
		Assert.True(home.RecentItems[0].Items[0].UserData!.Played);

		// the newer Next Up answers first, then every answer the load asked for before the change, as it was then
		nextUpAgain.SetResult(new BaseItemDtoQueryResult { Items = [Item("Episode after")] });
		Assert.True(SpinWait.SpinUntil(() => home.NextUpItems.Select(x => x.Dto.Name).SequenceEqual(["Episode after"]), TimeSpan.FromSeconds(5)));
		// (a row whose answer matches keeps its cards anyway; one with something new is replaced, the movie unwatched with it)
		_continue.SetResult(new BaseItemDtoQueryResult { Items = [Item("Half watched", watched), Item("Other", A)] });
		_nextUp.SetResult(new BaseItemDtoQueryResult { Items = [Item("Next episode", nextEpisode)] });
		_latest[Movies.Id!.Value].SetResult([Item("Movie 2"), Item("Movie 1", movie)]);
		foreach (var latest in _latest.Values)
		{
			latest.TrySetResult([]);
		}
		await navigation;

		// each section as the change left it: Continue Watching without the watched item, the newer Next Up, the movie watched
		Assert.Equal(("Other", "Episode after", true), (
			string.Join(", ", home.ContinueItems.Select(x => x.Dto.Name)),
			string.Join(", ", home.NextUpItems.Select(x => x.Dto.Name)),
			home.RecentItems[0].Items.First(x => x.Id == movie).UserData?.Played == true));
	}

	// ---- 1.13 (clear, pass 2: "empty rows that say why"): Continue watching and Up next empty, one line in their place ----

	private async Task<HomeViewModel> HomeWith(BaseItemDtoQueryResult? resume, BaseItemDtoQueryResult? nextUp, List<BaseItemDto>? movies)
	{
		var home = NewHome();
		var navigation = home.OnNavigatedTo(null!);
		Assert.Equal("", home.WatchingNote);   // never while they load
		_continue.SetResult(resume);
		_nextUp.SetResult(nextUp);
		_latest[Movies.Id!.Value].SetResult(movies);
		_latest[Shows.Id!.Value].SetResult([]);
		_latest[Kids.Id!.Value].SetResult([]);
		_latest[HomeVideos.Id!.Value].SetResult([]);
		await navigation;
		return home;
	}

	[Fact]
	public async Task EmptyContinueAndUpNext_SayWhyInTheirPlace_AndTheLineGoesWhenEitherHasACard()
	{
		var home = await HomeWith(new BaseItemDtoQueryResult { Items = [] }, new BaseItemDtoQueryResult { Items = [] }, [Item("Movie 1")]);

		Assert.Equal(LoadStatus.Loaded, home.State.Status);
		Assert.True(home.HasWatchingNote);
		Assert.Equal("Nothing to continue or up next. A film or an episode you stop part-way through, and the next episode of a show you're watching, appear here.",
			home.WatchingNote);

		home.HasContinueItems = true;   // a card came (a play elsewhere, the socket's news)
		Assert.Equal("", home.WatchingNote);
		home.HasContinueItems = false;  // and went (Remove from Continue watching)
		Assert.True(home.HasWatchingNote);
		home.IsNextUpLoading = true;    // a Retry asks again: the placeholders, not the line
		Assert.False(home.HasWatchingNote);
	}

	[Theory]
	[InlineData("continue failed")]
	[InlineData("up next failed")]
	[InlineData("one has a card")]
	[InlineData("Home is empty")]
	public async Task TheLine_IsNotSaid_WhenARowFailed_HasCards_OrHomeHasNothing(string when)
	{
		BaseItemDtoQueryResult empty = new() { Items = [] };
		var home = when switch
		{
			"continue failed" => await HomeWith(null, empty, [Item("Movie 1")]),
			"up next failed" => await HomeWith(empty, null, [Item("Movie 1")]),
			"one has a card" => await HomeWith(empty, new BaseItemDtoQueryResult { Items = [Item("Next episode")] }, [Item("Movie 1")]),
			_ => await HomeWith(empty, empty, []),
		};

		Assert.Equal("", home.WatchingNote);
		Assert.False(home.HasWatchingNote);
		if (when == "Home is empty")
		{
			Assert.Equal(LoadStatus.Empty, home.State.Status);   // "Nothing to watch yet" says it all
		}
	}

	// the saved pages here have a Movies row only; the other libraries had nothing recent (no placeholder rows for them)
	private static readonly Guid[] OtherLibraries = [Shows.Id!.Value, Kids.Id!.Value, HomeVideos.Id!.Value];

	private static BaseItemDto Tagged(BaseItemDto item, string tag)
	{
		item.ImageTags = new BaseItemDto_ImageTags { AdditionalData = new Dictionary<string, object> { ["Primary"] = tag } };
		return item;
	}

	private static string Tag(BaseItemDto item) => $"{item.ImageTags!.AdditionalData["Primary"]}";

	private static BaseItemDto View(string name, BaseItemDto_CollectionType type) =>
		new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.CollectionFolder, CollectionType = type };

	private static BaseItemDto Item(string name, Guid? id = null) =>
		new() { Id = id ?? Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 100 } };
}
