using System.Reactive.Subjects;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;
using Xunit.Abstractions;
using static FluentFin.Core.Tests.Journal.Events;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.11: the Home rows hunt's findings (M1, M2, M3, m1 to m4), each as what a person sees on the real view models with fakes;
/// each failed before its fix. The "Control" tests are the same setups without the fault: they pass before and after.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed partial class HomeRows12311Tests : IDisposable
{
	static HomeRows12311Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();
	private const string Server = "https://jellyfin.example";
	private static readonly Guid User = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
	private static readonly Guid ShowId = Guid.NewGuid();
	private static readonly long Runtime = 45 * Minute;
	private static readonly BaseItemDto Movies = Lib("Movies", BaseItemDto_CollectionType.Movies), Movies4K = Lib("Movies 4K", BaseItemDto_CollectionType.Movies);

	private readonly ITestOutputHelper _out;
	private const string CouldNot = "Some of Home couldn't be loaded";
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly Subject<BridgeEvent> _events = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-home12311-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;
	private readonly RecentPlays _plays;
	private readonly UiThread _ui = new();
	private Func<BaseItemDto[]?> _resume = () => [], _nextUp = () => [];
	private Func<BaseItemDto, List<BaseItemDto>?> _latest = _ => [Film("A film")];
	private BaseItemDto[]? _views = [Movies]; // null: the libraries can't be read
	private readonly HashSet<Guid> _marked = []; // the titles this test marks in Nixie (the event is the process's: other classes' marks are not this cache's)
	private int _viewsFail; // this many asks for the libraries fail first (a short drop), whatever _views is
	private readonly Dictionary<Guid, BaseItemDto> _server = [];
	private int _resumeAsks, _nextUpAsks;

	public HomeRows12311Tests(ITestOutputHelper output)
	{
		_out = output;
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock, e => _marked.Contains(e.ItemId)); // this class's own marks only
		_client.SetupGet(x => x.BaseUrl).Returns(Server);
		_client.SetupGet(x => x.UserId).Returns(User);
		_client.Setup(x => x.GetUserViews()).ReturnsAsync(() => _viewsFail-- > 0 ? [] : _views ?? []);
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync(() => _viewsFail-- > 0 ? null : _views);
		_client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>())).ReturnsAsync((BaseItemDto l) => _latest(l));
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(() => { _resumeAsks++; return _resume() is { } r ? new BaseItemDtoQueryResult { Items = [.. r] } : null; });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(() => { _nextUpAsks++; return _nextUp() is { } r ? new BaseItemDtoQueryResult { Items = [.. r] } : null; });
		_client.Setup(x => x.GetItem(It.IsAny<Guid>())).ReturnsAsync((Guid id) => _server.GetValueOrDefault(id));
		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((BaseItemDto d, bool p) => new UserItemDataDto { ItemId = d.Id, Played = p, PlaybackPositionTicks = 0 });
		_plays = new RecentPlays(_events, _client.Object, _clock, ui: null) { CatchUpRetries = [TimeSpan.FromMilliseconds(30)] };
	}

	public void Dispose() { _ui.Dispose(); _plays.Dispose(); _cache.Dispose(); TestFolder.Delete(_folder); }

	private static BaseItemDto Lib(string n, BaseItemDto_CollectionType t) => new() { Id = Guid.NewGuid(), Name = n, Type = BaseItemDto_Type.CollectionFolder, CollectionType = t };
	private static BaseItemDto Film(string n) => new() { Id = Guid.NewGuid(), Name = n, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto() };
	private static BaseItemDto Episode(string n, int i, long position = 0, bool played = false, Guid? id = null) => new()
	{
		Id = id ?? Guid.NewGuid(), Name = n, Type = BaseItemDto_Type.Episode, SeriesId = ShowId, SeriesName = "Show", IndexNumber = i, ParentIndexNumber = 1,
		RunTimeTicks = Runtime, UserData = new UserItemDataDto { PlaybackPositionTicks = position, Played = played },
	};
	private HomeViewModel Make(ILocalSettingsService? settings = null) => new(_client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()), _cache, settings, _clock, _plays);
	private async Task<HomeViewModel> Home() { var h = Make(); await _ui.Run(() => h.OnNavigatedTo(null!)); return h; }
	private static string Names(IEnumerable<BaseItemViewModel> x) => string.Join("|", x.Select(i => $"{i.Dto.Name}@{(i.Dto.UserData?.PlaybackPositionTicks ?? 0) / Minute}"));
	private void Say(string at, HomeViewModel h) => _out.WriteLine($"{at}: state={h.State.Status} title='{h.State.Title}' cw=[{Names(h.ContinueItems)}] nu=[{Names(h.NextUpItems)}] new=[{string.Join("; ", h.RecentItems.Select(r => $"{r.Title}:{Names(r.Items)}{(r.IsFailed ? " FAILED" : "")}"))}] note='{h.WatchingNote}' asks={_resumeAsks}/{_nextUpAsks}");
	private static bool Until(Func<bool> f) => SpinWait.SpinUntil(f, TimeSpan.FromSeconds(3));
	private void Play(BaseItemDto i, string s, long to) { _events.OnNext(State("playing", i.Id!.Value, s, Runtime)); _events.OnNext(Position(to, Runtime)); _events.OnNext(Ended(i.Id!.Value, "stopped")); }

	// ---- M1: a failed read is never shown as an empty row ---------------------------------------------------------------------

	[Fact]
	public async Task ContinueWatchingFailed_HomeOpenedAgain_StillSaysSo_ThenAsksAgainAfterItsWait()
	{
		_resume = () => null;
		var first = await Home(); Say("first", first);
		Assert.Equal(CouldNot, first.State.Title);
		Assert.Equal("", first.WatchingNote);
		await first.OnNavigatedFrom();

		// the server is well again; Home opened again at once: the saved page, with what it couldn't read still said, and nothing asked yet
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		var again = await Home(); Say("again", again);
		Assert.True(again.State.HasProblem);
		Assert.Equal(CouldNot, again.State.Title);
		Assert.Equal("", again.WatchingNote); // never "Nothing to continue or up next" over a failed read
		Assert.Equal(1, _resumeAsks);
		await again.OnNavigatedFrom();

		// after its wait (15 s after a first failure) a visit asks again, and shows what the server has
		_clock.Advance(HomeCache.RowBackoff(1));
		var later = await Home(); Say("later", later);
		Assert.Equal(2, _resumeAsks);
		Assert.Equal("Under way@10", Names(later.ContinueItems));
		Assert.False(later.State.HasProblem);
		await later.OnNavigatedFrom();

		// answered: the page is fresh, and the next visit asks nothing
		var last = await Home(); Say("last", last);
		Assert.Equal(2, _resumeAsks);
		Assert.Equal("Under way@10", Names(last.ContinueItems));
		Assert.False(last.State.HasProblem);
	}

	[Fact]
	public async Task ContinueWatchingFailed_OverSavedCards_TheWarningStaysOnTheNextVisit_AndRetryAsksAtOnce()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		var first = await Home();
		await first.OnNavigatedFrom();
		_cache.MarkStale();
		_resume = () => null;
		var failed = await Home(); Say("failed", failed);
		Assert.Equal(CouldNot, failed.State.Title);
		await failed.OnNavigatedFrom();

		var again = await Home(); Say("again", again);
		Assert.Equal("Under way@10", Names(again.ContinueItems)); // the saved cards stay
		Assert.Equal(CouldNot, again.State.Title);                // and so does the warning (it went, with the cards looking current)
		Assert.Equal(2, _resumeAsks);

		// Retry asks whatever the wait
		_resume = () => [Episode("Under way", 1, 20 * Minute)];
		await _ui.Run(() => again.State.RetryCommand.ExecuteAsync(null)); Say("retried", again);
		Assert.Equal(3, _resumeAsks);
		Assert.False(again.State.HasProblem);
		Assert.Equal("Under way@20", Names(again.ContinueItems));
	}

	[Fact]
	public async Task TheServersOwnError_IsStillSaidAsItsOwn_OnTheNextVisit_NeverAsThisPCsConnection()
	{
		_resume = () => { AnswerTrace.Current?.Answered(System.Net.HttpStatusCode.InternalServerError, null); return null; };
		var first = await Home(); Say("first", first);
		Assert.Contains("had a problem", first.State.Message);
		await first.OnNavigatedFrom();

		// the next visit asks nothing (its wait): the words are the failed load's, not what a load with no request would say
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		var again = await Home(); Say("again", again);
		Assert.Equal(1, _resumeAsks);
		Assert.Equal(CouldNot, again.State.Title);
		Assert.Equal(first.State.Message, again.State.Message);
		Assert.DoesNotContain("connection", again.State.Message);
	}

	[Fact]
	public async Task ContinueWatchingKeepsFailing_EachVisitWaitsLonger()
	{
		_resume = () => null;
		await (await Home()).OnNavigatedFrom();                 // 1st failure
		_clock.Advance(HomeCache.RowBackoff(1));
		await (await Home()).OnNavigatedFrom();                 // asked again: 2nd failure
		Assert.Equal(2, _resumeAsks);
		_clock.Advance(HomeCache.RowBackoff(1));
		var early = await Home(); Say("early", early);          // 15 s on: its wait is 30 s now
		Assert.Equal(2, _resumeAsks);
		Assert.Equal(CouldNot, early.State.Title);
		await early.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(1));
		await Home();
		Assert.Equal(3, _resumeAsks);
	}

	[Fact]
	public async Task Control_NothingFailed_TheSecondVisitShowsTheCards_AndAsksNothing()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		var first = await Home();
		await first.OnNavigatedFrom();
		var again = await Home(); Say("again", again);
		Assert.Equal("Under way@10", Names(again.ContinueItems));
		Assert.Equal("", again.WatchingNote);
		Assert.False(again.State.HasProblem);
		Assert.Equal(1, _resumeAsks);
	}

	[Fact]
	public async Task Control_BothRowsTrulyEmpty_TheLineIsSaid_OnBothVisits()
	{
		var first = await Home();
		Assert.Equal(HomeViewModel.NothingWatchingText, first.WatchingNote);
		await first.OnNavigatedFrom();
		var again = await Home();
		Assert.Equal(HomeViewModel.NothingWatchingText, again.WatchingNote);
		Assert.False(again.State.HasProblem);
	}

	// ---- M2: a row that changes keeps the cards of the titles that stay --------------------------------------------------------

	[Fact]
	public async Task ASlowAnswerAddsACard_TheTitlesThatStayKeepTheirCards_InEveryThemesList()
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 5 * Minute;
		var b = Film("B"); b.UserData!.PlaybackPositionTicks = 6 * Minute;
		var c = Film("C"); c.UserData!.PlaybackPositionTicks = 7 * Minute;
		var e2 = Episode("E2", 2);
		_resume = () => [a, b, c]; _nextUp = () => [e2];
		await (await Home()).OnNavigatedFrom();
		_cache.MarkStale();

		// the next visit shows the saved rows, and the answer (slow) adds a film started elsewhere at the front
		var gate = new TaskCompletionSource<BaseItemDto[]>();
		_client.Setup(x => x.GetContinueWatching()).Returns(async () => new BaseItemDtoQueryResult { Items = [.. await gate.Task] });
		var home = Make();
		var loading = _ui.Run(() => home.OnNavigatedTo(null!));
		Assert.True(Until(() => home.ContinueItems.Count == 3));
		var list = home.ContinueItems;
		var cards = list.ToList();
		var shelf = home.UpNext;                 // Cinematic's one list of both rows
		var shelfCards = shelf.Items.ToList();
		var changes = new List<string>();
		list.CollectionChanged += (_, e) => changes.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");

		var started = Film("Started elsewhere"); started.UserData!.PlaybackPositionTicks = Minute;
		gate.SetResult([started, Copy(a), Copy(b), Copy(c)]);
		await loading; Say("answered", home);

		Assert.Equal("Started elsewhere@1|A@5|B@6|C@7", Names(home.ContinueItems));
		Assert.Same(list, home.ContinueItems);   // changed in place: a row keeps where the keyboard is
		Assert.Equal(["Add@0"], changes);
		Assert.Same(cards[0], home.ContinueItems[1]);
		Assert.Same(cards[1], home.ContinueItems[2]); // the card the keyboard was on in the hunt: the same card, one place on
		Assert.Same(cards[2], home.ContinueItems[3]);
		Assert.Same(shelfCards[1], shelf.Items[2]);
		Assert.Same(shelfCards[3], shelf.Items[4]); // Up next's card stays too
		Assert.Equal(5, shelf.Items.Count);
	}

	[Fact]
	public void CardsOf_KeepsTheCardOfATitleThatStays_AndReplacesInPlaceOneWhoseWatchStateChanged()
	{
		var a = Film("A"); var b = Film("B"); var c = Film("C");
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> shown = [.. new[] { a, b, c }.Select(BaseItemViewModel.FromDto)];
		var cards = shown.ToList();
		var changes = new List<string>();
		shown.CollectionChanged += (_, e) => changes.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");

		// C played on (it leads now), B further along, A gone, D new
		var b2 = Copy(b); b2.UserData!.PlaybackPositionTicks = 9 * Minute; b2.UserData.PlayedPercentage = 20;
		var c2 = Copy(c);
		var d = Film("D");
		var result = HomeViewModel.CardsOf(shown, [c2, b2, d]);

		Assert.Same(shown, result);
		Assert.Equal("C@0|B@9|D@0", Names(result));
		Assert.Same(cards[2], result[0]);                        // as it was: the same card, moved
		Assert.Same(c2, result[0].Dto);                          // with the answer's record (the saved page, the card's menu)
		Assert.NotSame(cards[1], result[1]);                     // its watch state changed: a new card, which draws it
		Assert.Equal(20, result[1].UserData!.PlayedPercentage);
		// B's new card in the old one's place first (a row keeps the keyboard on a card replaced where it is); A out; C taken out and
		// put straight back at the front (a row's repeater doesn't follow a Move; a card that comes straight back gets the keyboard back); D in
		Assert.Equal(["Replace@1", "Remove@0", "Remove@1", "Add@0", "Add@2"], changes);
	}

	[Fact]
	public async Task TheTitleUnderWayPlayedOnElsewhere_IsReplacedWhereItIs_InContinueWatchingAndInCinematicsShelf()
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 5 * Minute;
		var b = Film("B"); b.UserData!.PlaybackPositionTicks = 6 * Minute;
		_resume = () => [a, b];
		var home = await Home();
		var list = home.ContinueItems;
		var first = list[0];
		var shelf = home.UpNext;
		var changes = new List<string>();
		var shelfChanges = new List<string>();
		list.CollectionChanged += (_, e) => changes.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");
		shelf.Items.CollectionChanged += (_, e) => shelfChanges.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");

		var b2 = Copy(b); b2.UserData!.PlaybackPositionTicks = 20 * Minute;
		_resume = () => [Copy(a), b2];
		await _ui.Run(() => home.State.RetryCommand.ExecuteAsync(null)); Say("played on", home);

		Assert.Same(list, home.ContinueItems);
		Assert.Equal("A@5|B@20", Names(home.ContinueItems));
		Assert.Same(first, home.ContinueItems[0]);
		Assert.Equal(["Replace@1"], changes);       // never taken out and put in again: the keyboard would go to a neighbour
		Assert.Equal(["Replace@1"], shelfChanges);
		Assert.Same(home.ContinueItems[1], shelf.Items[1]);
	}

	// the release review's H1: the card under the keyboard has new progress and a card ahead of it comes in the same answer. The list
	// says a Replace where the card is, then an Add before it (the row's part: RowMove191Tests, in the app's tests)
	[Fact]
	public void CardsOf_TheTitleWithNewProgress_AndACardAddedAheadOfIt_IsAReplaceThenAnAdd_InDriveInsRowToo()
	{
		var b = Film("B"); var a = Film("A"); var n = Film("N");
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> shown = [.. new[] { b, a }.Select(BaseItemViewModel.FromDto)];
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> driveIn = [.. shown]; // Drive-in's own list of the same cards
		var changes = new List<string>(); var driveInChanges = new List<string>();
		shown.CollectionChanged += (_, e) =>
		{
			changes.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");
			DriveInHome.Sync(driveIn, shown, x => x.Id); // as its page does at each change
		};
		driveIn.CollectionChanged += (_, e) => driveInChanges.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");

		var b2 = Copy(b); b2.UserData!.PlaybackPositionTicks = 9 * Minute;
		HomeViewModel.CardsOf(shown, [n, b2, Copy(a)]);

		Assert.Equal("N@0|B@9|A@0", Names(shown));
		Assert.Equal(["Replace@0", "Add@0"], changes);
		Assert.Equal(shown, driveIn);
		Assert.Equal(["Replace@0", "Add@0"], driveInChanges); // never taken out and put in again: the keyboard went to a neighbour
	}

	[Fact]
	public void DriveInsSync_WithoutIds_AndForATitleNotThere_StillRemovesAndInserts()
	{
		var a = BaseItemViewModel.FromDto(Film("A")); var b = BaseItemViewModel.FromDto(Film("B")); var c = BaseItemViewModel.FromDto(Film("C"));
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> shown = [a, b];
		var changes = new List<string>();
		shown.CollectionChanged += (_, e) => changes.Add($"{e.Action}@{Math.Max(e.NewStartingIndex, e.OldStartingIndex)}");
		DriveInHome.Sync(shown, [a, c], x => x.Id);
		Assert.Equal([a, c], shown);
		Assert.Equal(["Remove@1", "Add@1"], changes); // another title: a removal and an arrival, as before
	}

	[Fact]
	public void CardsOf_EdgeLists()
	{
		var a = Film("A"); var b = Film("B");
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> shown = [.. new[] { a, b }.Select(BaseItemViewModel.FromDto)];
		var first = shown[0];

		// nothing differs: nothing is touched
		var changes = 0;
		shown.CollectionChanged += (_, _) => changes++;
		Assert.Same(shown, HomeViewModel.CardsOf(shown, [Copy(a), Copy(b)]));
		Assert.Equal(0, changes);

		// no title stays: a new list (in place, the row would be empty for a moment, and an emptied row hands the keyboard on)
		var other = HomeViewModel.CardsOf(shown, [Film("X")]);
		Assert.NotSame(shown, other);
		Assert.Equal(2, shown.Count);
		Assert.Equal(0, changes);

		// a renamed title is a new card (its name is drawn once); the answer empty: emptied; from empty: filled
		var renamed = Copy(a); renamed.Name = "A (Director's cut)";
		var after = HomeViewModel.CardsOf(shown, [renamed, Copy(b)]);
		Assert.NotSame(first, after[0]);
		Assert.Equal("A (Director's cut)", after[0].Dto.Name);
		Assert.Empty(HomeViewModel.CardsOf(shown, []));
		Assert.Single(HomeViewModel.CardsOf([], [Film("Y")]));

		// the same id twice in an answer: two cards, the first the kept one; a card with no id is never taken for another
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> one = [BaseItemViewModel.FromDto(a)];
		var twice = HomeViewModel.CardsOf(one, [Copy(a), Copy(a), new BaseItemDto { Name = "No id" }]);
		Assert.Equal(3, twice.Count);
		Assert.NotSame(twice[0], twice[1]);

		// 10,000 titles, one added at the front: every card stays
		var many = Enumerable.Range(0, 10_000).Select(i => Film($"F{i}")).ToList();
		System.Collections.ObjectModel.ObservableCollection<BaseItemViewModel> big = [.. many.Select(BaseItemViewModel.FromDto)];
		var last = big[^1];
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var grown = HomeViewModel.CardsOf(big, [Film("New"), .. many.Select(Copy)]);
		_out.WriteLine($"10,000 cards merged in {watch.ElapsedMilliseconds} ms");
		Assert.Same(last, grown[^1]);
		Assert.Equal(10_001, grown.Count);
	}

	// ---- M3: the read after a stop starts after the stop's report ---------------------------------------------------------------

	[Fact]
	public async Task Silo_APlayReportedWhileHomesReadIsUnderWay_IsReadAgain_AndTheOldAnswerIsNotKept()
	{
		var silo = new FakeHomeSession();
		using var client = new SiloClientHolder(silo);
		var position = 300.0; // what Silo has: 5 min in, until the play's stop reaches it
		silo.Answer = (_, path, _) => SiloAnswer(path, position);
		var home = new HomeViewModel(client.Client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()), _cache, null, _clock);

		// Home's first load after Back: its section was answered from before the stop, and is slow to arrive
		var slow = new TaskCompletionSource();
		var answer = silo.Answer; var old = position; var held = false;
		silo.Answer = (m, p, b) => { if (p.Contains("/cw/items", StringComparison.Ordinal) && !held) { held = true; var keep = position; position = old; var r = answer(m, p, b); position = keep; return r; } return answer(m, p, b); };
		silo.Hold = slow.Task;
		var loading = _ui.Run(() => home.OnNavigatedTo(null!));
		Assert.True(Until(() => silo.Paths.Any(x => x.Contains("home/sections"))));
		silo.Hold = null;
		position = 3000; // the stop is in: 50 min
		var id = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-949");
		var play = new RecentPlay(id, "ps", 50 * Minute, 100 * Minute, "stopped", "sent", client.Client.BaseUrl, client.Client.UserId, _clock.GetUtcNow());
		var reported = _ui.Run(() => home.OnPlay(play));
		slow.SetResult();
		await reported;
		await loading;
		_out.WriteLine($"cw=[{Names(home.ContinueItems)}] section reads={silo.Paths.Count(x => x.Contains("/cw/items"))}");
		Assert.Equal(50 * Minute, home.ContinueItems.Single().Dto.UserData!.PlaybackPositionTicks);
		Assert.Equal(2, silo.Paths.Count(x => x.Contains("/cw/items"))); // Home's own, and one begun after the report

		// and the saved page has the new position: the next Home shows it at once
		await home.OnNavigatedFrom();
		var again = new HomeViewModel(client.Client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()), _cache, null, _clock);
		await _ui.Run(() => again.OnNavigatedTo(null!));
		Assert.Equal(50 * Minute, again.ContinueItems.Single().Dto.UserData!.PlaybackPositionTicks);
	}

	[Fact]
	public async Task Silo_AReadBegunBeforeAReport_IsNotHandedToAnAskAfterIt()
	{
		var silo = new FakeHomeSession { Answer = (_, path, _) => SiloAnswer(path, 300) };
		using var client = new SiloClientHolder(silo);
		await client.Client.GetContinueWatching(); // the section is known
		var held = new TaskCompletionSource();
		silo.Hold = held.Task;
		var before = client.Client.GetContinueWatching(); // asked, not answered
		var shared = client.Client.GetNextUp();           // asked with it: the two rows share the read
		silo.Hold = null;

		HomeReads.StartAfterNow(client.Client);           // a play was reported
		var after = client.Client.GetContinueWatching();
		held.SetResult();
		await Task.WhenAll(before, shared, after);

		// the first read, the one the two rows shared before the report, and one of its own after it
		Assert.Equal(3, silo.Paths.Count(x => x.Contains("/cw/items")));
	}

	// the release review's H4: the read after a stop fails. What shows is the old position, so it is not saved as current
	[Fact]
	public async Task TheReadAfterAStopFails_TheOldPositionIsNotSavedAsCurrent_TheNextVisitSaysSo_ThenAsksAgain()
	{
		var id = Guid.NewGuid();
		_resume = () => [Episode("Under way", 1, 10 * Minute, id: id)];
		var home = await Home();
		_resume = () => null; // the stop is reported; Home's read after it gets no answer
		var play = new RecentPlay(id, "ps", 20 * Minute, Runtime, "stopped", "sent", Server, User, _clock.GetUtcNow());
		await _ui.Run(() => home.OnPlay(play)); Say("after the stop", home);
		await home.OnNavigatedFrom();

		_resume = () => [Episode("Under way", 1, 20 * Minute, id: id)];
		var asks = _resumeAsks;
		var again = await Home(); Say("opened again at once", again);
		Assert.Equal(CouldNot, again.State.Title); // inside the wait: not asked, and said
		Assert.Equal(asks, _resumeAsks);
		await again.OnNavigatedFrom();

		_clock.Advance(HomeCache.RowBackoff(1));
		var later = await Home(); Say("after the wait", later);
		Assert.Equal(asks + 1, _resumeAsks);
		Assert.False(later.State.HasProblem);
		Assert.Equal("Under way@20", Names(later.ContinueItems));
	}

	[Fact]
	public async Task Control_TheReadAfterAStopAnswers_NothingIsSaid_AndThePageStaysFresh()
	{
		var id = Guid.NewGuid();
		_resume = () => [Episode("Under way", 1, 10 * Minute, id: id)];
		var home = await Home();
		_resume = () => [Episode("Under way", 1, 20 * Minute, id: id)];
		await _ui.Run(() => home.OnPlay(new RecentPlay(id, "ps", 20 * Minute, Runtime, "stopped", "sent", Server, User, _clock.GetUtcNow())));
		await home.OnNavigatedFrom();
		var asks = _resumeAsks;
		var again = await Home();
		Assert.False(again.State.HasProblem);
		Assert.Equal(asks, _resumeAsks);
		Assert.Equal("Under way@20", Names(again.ContinueItems));
	}

	[Fact]
	public void HomeReads_OnAJellyfinClient_DoesNothing() => HomeReads.StartAfterNow(_client.Object); // each ask there is its own request

	[Fact]
	public async Task Control_Silo_APlayReportedAfterHomesRead_IsReadAgain()
	{
		var silo = new FakeHomeSession();
		using var client = new SiloClientHolder(silo);
		var position = 300.0;
		silo.Answer = (_, path, _) => SiloAnswer(path, position);
		var home = new HomeViewModel(client.Client, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()), _cache, null, _clock);
		await _ui.Run(() => home.OnNavigatedTo(null!));
		Assert.Equal(5 * Minute, home.ContinueItems.Single().Dto.UserData!.PlaybackPositionTicks);
		position = 3000;
		var play = new RecentPlay(home.ContinueItems.Single().Dto.Id!.Value, "ps", 50 * Minute, 100 * Minute, "stopped", "sent", client.Client.BaseUrl, client.Client.UserId, _clock.GetUtcNow());
		await _ui.Run(() => home.OnPlay(play));
		Assert.Equal(50 * Minute, home.ContinueItems.Single().Dto.UserData!.PlaybackPositionTicks);
	}

	private static FakeHomeSession.Reply SiloAnswer(string path, double position) =>
		path.StartsWith("/api/v2/home/sections?", StringComparison.Ordinal) ? new(200, JsonSerializer.Serialize(new { sections = new[] { new { id = "cw", section_type = "continue_watching", title_key = "home.section.continueWatching", items = Array.Empty<object>() } } }))
		: path.Contains("/sections/cw/items", StringComparison.Ordinal) ? new(200, JsonSerializer.Serialize(new { id = "cw", section_type = "continue_watching", items = new[] { new { content_id = "movie-tmdb-949", play_content_id = "movie-tmdb-949", type = "movie", title = "Heat", item_source = "in_progress", position_seconds = position, duration_seconds = 6000 } } }))
		: new(404, "{}");

	// ---- m1: the episode under way marked watched brings the next one ------------------------------------------------------------

	[Fact]
	public async Task MarkedWatchedInContinueWatching_TheNextEpisodeComes()
	{
		var e1 = Episode("E1", 1, 5 * Minute);
		_resume = () => [e1];
		var home = await Home();
		_resume = () => []; _nextUp = () => [Episode("E2", 2)];
		_socket.OnNext(Watched(e1));
		Until(() => home.NextUpItems.Count > 0); Say("marked", home);
		Assert.Equal("E2@0", Names(home.NextUpItems));
		Assert.Empty(home.ContinueItems);
		Assert.Equal("", home.WatchingNote);
	}

	[Fact]
	public async Task TheNextEpisodeHomeAlreadyHad_ShowsWhenItsShowLeavesContinueWatching_EvenWhenTheAskFails()
	{
		var e1 = Episode("E1", 1, 5 * Minute);
		_resume = () => [e1]; _nextUp = () => [Episode("E2", 2)];
		var home = await Home(); Say("before", home);
		Assert.Empty(home.NextUpItems); // its show is in Continue watching
		_nextUp = () => null;
		_socket.OnNext(Watched(e1));
		Until(() => home.NextUpItems.Count > 0); Say("marked", home);
		Assert.Equal("E2@0", Names(home.NextUpItems));
	}

	[Fact]
	public async Task AFilmMarkedWatchedInContinueWatching_AsksNothingMore()
	{
		var film = Film("Half"); film.UserData!.PlaybackPositionTicks = 10 * Minute;
		_resume = () => [film];
		var home = await Home();
		_socket.OnNext(Watched(film));
		Assert.True(Until(() => home.ContinueItems.Count == 0));
		await _ui.Invoke(() => 0);
		Assert.Equal(1, _nextUpAsks);
	}

	[Fact]
	public async Task Control_AnUpNextEpisodeMarkedWatched_BringsTheNext()
	{
		var e2 = Episode("E2", 2);
		_nextUp = () => [e2];
		var home = await Home();
		_nextUp = () => [Episode("E3", 3)];
		_socket.OnNext(Watched(e2));
		Until(() => Names(home.NextUpItems) == "E3@0"); Say("marked", home);
		Assert.Equal("E3@0", Names(home.NextUpItems));
	}

	// ---- m2: a merged "New" row with one library unread --------------------------------------------------------------------------

	[Fact]
	public async Task OneLibraryOfAMergedRowFails_ItsSavedCardsStay()
	{
		_views = [Movies, Movies4K];
		var a = Film("From Movies"); var b = Film("From 4K");
		_latest = l => l.Id == Movies.Id ? [a] : [b];
		var home = await Home(); Say("both", home);
		var before = Names(home.RecentItems.Single().Items);
		_latest = l => l.Id == Movies.Id ? [a] : null;
		_cache.MarkStale();
		var again = await Home(); Say("one failed", again);
		Assert.Equal(before, Names(again.RecentItems.Single().Items));
		Assert.Contains("From 4K", before);
	}

	// the release review's H3: a library that keeps failing must not freeze the row: the other libraries' new titles still come
	[Fact]
	public async Task OneLibraryOfAMergedRowKeepsFailing_TheRowStillTakesTheOthersNewTitles_AndKeepsItsSavedOnes()
	{
		_views = [Movies, Movies4K];
		var a = Film("From Movies"); var b = Film("From 4K");
		_latest = l => l.Id == Movies.Id ? [a] : [b];
		await Home();
		_latest = l => l.Id == Movies.Id ? [Film("New in Movies"), a] : null;
		_cache.MarkStale();
		var again = await Home(); Say("4K failed, Movies has a new title", again);
		var names = again.RecentItems.Single().Items.Select(x => x.Dto.Name).ToList();
		Assert.Contains("New in Movies", names);
		Assert.Contains("From 4K", names);   // the failed library's saved title stays
		Assert.Contains("From Movies", names);
		Assert.Equal(3, names.Count);

		// and again at the next read, still failing: a restart or a later visit shows the same, each title once
		_latest = l => l.Id == Movies.Id ? [Film("Newer in Movies"), a] : null;
		_cache.MarkStale();
		var third = await Home(); Say("still failing", third);
		names = [.. third.RecentItems.Single().Items.Select(x => x.Dto.Name)];
		Assert.Contains("Newer in Movies", names);
		Assert.Contains("From 4K", names);
		Assert.Equal(names.Count, names.Distinct().Count());
	}

	[Fact]
	public async Task OneLibraryFailsAndTheOtherIsEmpty_TheRowIsNotGoneInSilence()
	{
		_views = [Movies, Movies4K];
		_resume = () => [Film("cw")];
		_latest = l => l.Id == Movies.Id ? [Film("From Movies")] : [];
		await Home();
		_latest = l => l.Id == Movies.Id ? null : [];
		_cache.MarkStale();
		var again = await Home(); Say("movies failed, 4K empty", again);
		Assert.Equal("From Movies@0", Names(again.RecentItems.Single().Items));
	}

	[Fact]
	public async Task OneLibraryFailsAndTheOtherIsEmpty_WithNothingSaved_TheRowSaysItCouldNotLoad()
	{
		_views = [Movies, Movies4K];
		_resume = () => [Film("cw")];
		_latest = l => l.Id == Movies.Id ? null : [];
		var home = await Home(); Say("movies failed, 4K empty, nothing saved", home);
		var row = Assert.Single(home.RecentItems);
		Assert.True(row.IsFailed);
		Assert.Equal(NamedQueryResult.FailedText, row.LineText);
	}

	[Fact]
	public async Task Control_BothLibrariesAnswer_TheRowTakesTheNewAnswer()
	{
		_views = [Movies, Movies4K];
		var a = Film("From Movies"); var b = Film("From 4K");
		_latest = l => l.Id == Movies.Id ? [a] : [b];
		await Home();
		_latest = l => l.Id == Movies.Id ? [a] : [];
		_cache.MarkStale();
		var again = await Home();
		Assert.Equal("From Movies@0", Names(again.RecentItems.Single().Items)); // 4K's title is gone because 4K said so
	}

	// ---- m3: a mark made here with the server's live updates down ---------------------------------------------------------------

	[Fact]
	public async Task MarkedWatchedHereWithNoLiveUpdates_HomeOpenedAgain_KnowsIt()
	{
		var film = Film("Half"); film.UserData!.PlaybackPositionTicks = 10 * Minute;
		_resume = () => [film];
		_marked.Add(film.Id!.Value);
		var home = await Home();
		await home.OnNavigatedFrom();
		Assert.True(await ItemUserData.SetPlayedAsync(_client.Object, new BaseItemDto { Id = film.Id, Name = "Half", Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 10 * Minute } }, true));
		_resume = () => [];
		var again = await Home(); Say("again", again);
		Assert.Empty(again.ContinueItems);
		Assert.Equal(2, _resumeAsks);
	}

	[Fact]
	public async Task AMarkTheServerDidNotTake_LeavesTheSavedPageFresh()
	{
		var film = Film("Half"); film.UserData!.PlaybackPositionTicks = 10 * Minute;
		_resume = () => [film];
		_marked.Add(film.Id!.Value);
		await (await Home()).OnNavigatedFrom();
		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((UserItemDataDto?)null);
		Assert.False(await ItemUserData.SetPlayedAsync(_client.Object, new BaseItemDto { Id = film.Id, Name = "Half", Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlaybackPositionTicks = 10 * Minute } }, true));
		var again = await Home();
		Assert.Equal("Half@10", Names(again.ContinueItems));
		Assert.Equal(1, _resumeAsks);
	}

	[Fact]
	public async Task ADisposedCache_NoLongerHearsMarks()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-home12311-" + Guid.NewGuid().ToString("N"));
		var mine = Guid.NewGuid();
		var cache = new HomeCache(folder, _socket, new CoreListLogger<HomeCache>(), _clock, e => e.ItemId == mine);
		var before = cache.ChangeCount;
		ItemUserData.Publish(mine, new UserItemDataDto());
		Assert.Equal(before + 1, cache.ChangeCount); // (it heard it while it lived)
		cache.Dispose();
		ItemUserData.Publish(mine, new UserItemDataDto());
		Assert.Equal(before + 1, cache.ChangeCount);
		await Task.CompletedTask;
	}

	// the release build's full run: a cache a test makes hears no mark of the process's event unless it asks to (every other test
	// class's marks made its saved page stale; HomeRequestTests and HomeViewModelTests failed so beside the watch-flow tests)
	[Fact]
	public void TheAppsCache_HearsEveryMarkMadeInNixie()
	{
		var root = Path.Combine(Path.GetTempPath(), "nixie-home12311-" + Guid.NewGuid().ToString("N"));
		try
		{
			using var cache = new HomeCache(new KnownFolders(root), _socket, new CoreListLogger<HomeCache>()); // as the app makes it
			var before = cache.ChangeCount;
			ItemUserData.Publish(Guid.NewGuid(), new UserItemDataDto());
			Assert.True(cache.ChangeCount > before);
		}
		finally
		{
			TestFolder.Delete(root);
		}
	}

	[Fact]
	public void ACacheMadeWithoutSayingSo_HearsNoMarks()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-home12311-" + Guid.NewGuid().ToString("N"));
		using var cache = new HomeCache(folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		var before = cache.ChangeCount;
		ItemUserData.Publish(Guid.NewGuid(), new UserItemDataDto());
		Assert.Equal(before, cache.ChangeCount);
	}

	[Fact]
	public async Task Control_TheSameMarkWithLiveUpdates_IsKnown()
	{
		var film = Film("Half"); film.UserData!.PlaybackPositionTicks = 10 * Minute;
		_resume = () => [film];
		var home = await Home();
		await home.OnNavigatedFrom();
		_socket.OnNext(Watched(film));
		_resume = () => [];
		var again = await Home(); Say("again", again);
		Assert.Empty(again.ContinueItems);
	}

	// ---- m4: the libraries couldn't be read --------------------------------------------------------------------------------------

	[Fact]
	public async Task LibrariesUnread_WithNothingElse_IsNotNothingToWatchYet()
	{
		_views = null;
		var home = await Home(); Say("libraries unread", home);
		Assert.Equal(LoadStatus.Failed, home.State.Status);
	}

	// the release review's H2: the libraries fail once and are read at the second ask (a short drop): they are the libraries
	[Fact]
	public async Task LibrariesFailOnce_ThenAnswer_TheNewRowsShow_AndNothingIsSaid()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		_viewsFail = 1;
		var home = await Home(); Say("libraries failed once", home);
		Assert.False(home.State.HasProblem);
		Assert.Equal("A film@0", Names(Assert.Single(home.RecentItems).Items));
	}

	[Fact]
	public async Task LibrariesUnread_OverTheRows_IsSaid_AndTheNextVisitSaysSoToo()
	{
		_resume = () => [Episode("Under way", 1, 10 * Minute)];
		_views = null;
		var home = await Home(); Say("libraries unread", home);
		Assert.Equal(CouldNot, home.State.Title);
		Assert.Equal("Under way@10", Names(home.ContinueItems));
		await home.OnNavigatedFrom();

		_views = [Movies];
		var again = await Home();
		Assert.Equal(CouldNot, again.State.Title);
		await again.OnNavigatedFrom();
		_clock.Advance(HomeCache.RowBackoff(1));
		var later = await Home(); Say("later", later);
		Assert.False(later.State.HasProblem);
		Assert.Single(later.RecentItems);
	}

	[Fact]
	public async Task LibrariesUnread_TheSavedNewRowsStay()
	{
		var home = await Home();
		Assert.Single(home.RecentItems);
		await home.OnNavigatedFrom();
		_cache.MarkStale();
		_views = null;
		var again = await Home(); Say("libraries unread", again);
		Assert.Equal("A film@0", Names(again.RecentItems.Single().Items));
		Assert.Equal(CouldNot, again.State.Title);
	}

	[Fact]
	public async Task Control_AServerWithNoLibraries_SaysNothingToWatchYet()
	{
		_views = [];
		var home = await Home(); Say("no libraries", home);
		Assert.Equal(LoadStatus.Empty, home.State.Status);
		Assert.Equal("Nothing to watch yet", home.State.Title);
	}

	[Fact]
	public async Task Control_TheOnlyLibraryOfARowFails_IsSaid()
	{
		_resume = () => [Film("cw")];
		_latest = _ => null;
		var home = await Home(); Say("failed", home);
		Assert.True(home.RecentItems.Any(x => x.IsFailed) || home.State.HasProblem);
	}

	// ---- m5: Continue watching empty because this PC's "hide after" setting hides its titles --------------------------------------

	[Fact]
	public async Task EveryTitleHiddenByTheHideAfterSetting_TheLineSaysThat_NotThatNothingWasStopped()
	{
		var old = Film("Old"); old.UserData!.PlaybackPositionTicks = 10 * Minute; old.UserData.LastPlayedDate = _clock.GetUtcNow().AddDays(-45);
		_resume = () => [old];
		var home = Make(HideAfter(30));
		await _ui.Run(() => home.OnNavigatedTo(null!)); Say("hidden by age", home);
		Assert.Empty(home.ContinueItems);
		Assert.NotEqual(HomeViewModel.NothingWatchingText, home.WatchingNote); // it said nothing was stopped part-way, over one that was
		Assert.Equal("Nothing to continue from the last 30 days, and nothing up next. Continue watching hides titles not played for 30 days; the limit is in Settings.", home.WatchingNote);
	}

	[Fact]
	public async Task Control_TheHideAfterSettingWithNothingToHide_SaysTheUsualLine()
	{
		var home = Make(HideAfter(30));
		await _ui.Run(() => home.OnNavigatedTo(null!));
		Assert.Equal(HomeViewModel.NothingWatchingText, home.WatchingNote);
	}

	[Fact]
	public async Task Control_ARecentTitleUnderTheHideAfterSetting_Shows()
	{
		var recent = Film("Recent"); recent.UserData!.PlaybackPositionTicks = 10 * Minute; recent.UserData.LastPlayedDate = _clock.GetUtcNow().AddDays(-2);
		_resume = () => [recent];
		var home = Make(HideAfter(30));
		await _ui.Run(() => home.OnNavigatedTo(null!));
		Assert.Equal("Recent@10", Names(home.ContinueItems));
		Assert.Equal("", home.WatchingNote);
	}

	private static ILocalSettingsService HideAfter(int days)
	{
		var settings = new Mock<ILocalSettingsService>();
		settings.Setup(x => x.ReadSetting(ContinueWatchingRules.HideAfterDays.Name, It.IsAny<int>())).Returns(days);
		return settings.Object;
	}

	// ---- m6: the last card removed: the saved page no longer has it ---------------------------------------------------------------

	[Theory]
	[InlineData(false)] // nothing else on Home
	[InlineData(true)]  // only the watchlist row left
	public async Task TheLastCardRemoved_HomeOpenedAgain_DoesNotShowItAgain(bool watchlist)
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 10 * Minute;
		_views = [];
		await _cache.Save(Server, User, new HomeSnapshot([a], [], [], []) { WatchlistItems = watchlist ? [Film("W")] : [] }, (await _cache.Get(Server, User)).ChangesSeen);
		_client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).ReturnsAsync(true);
		var home = await Home(); Say("saved", home);
		Assert.Equal("A@10", Names(home.ContinueItems));
		Assert.Equal(0, _resumeAsks); // the saved page is fresh

		await _ui.Run(() => home.RemoveFromContinueWatching(home.ContinueItems[0].Dto));
		Assert.Empty(home.ContinueItems);
		await home.OnNavigatedFrom();

		var again = await Home(); Say("again", again);
		Assert.Empty(again.ContinueItems); // the saved page kept the removed card: nothing was saved once Home had no row left to save
		Assert.Equal(watchlist ? 1 : 0, again.WatchlistItems.Count);
	}

	[Fact]
	public async Task Control_ACardRemovedWithAnotherLeft_HomeOpenedAgain_DoesNotShowItAgain()
	{
		var a = Film("A"); a.UserData!.PlaybackPositionTicks = 10 * Minute;
		var b = Film("B"); b.UserData!.PlaybackPositionTicks = 11 * Minute;
		_views = [];
		await _cache.Save(Server, User, new HomeSnapshot([a, b], [], [], []), (await _cache.Get(Server, User)).ChangesSeen);
		_client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).ReturnsAsync(true);
		var home = await Home();
		await _ui.Run(() => home.RemoveFromContinueWatching(home.ContinueItems[0].Dto));
		await home.OnNavigatedFrom();
		var again = await Home();
		Assert.Equal("B@11", Names(again.ContinueItems));
	}

	// ---- m8: one of Silo's rows with nothing left to show isn't added and taken out at each change of the top ------------------------

	[Fact]
	public async Task ASiloRowWithNothingLeft_IsNotAddedAndRemoved_WhenTheTopOfHomeChanges()
	{
		var x = Film("X"); x.UserData!.PlaybackPositionTicks = 5 * Minute;
		var y = Film("Y"); y.UserData!.PlaybackPositionTicks = 6 * Minute;
		_views = [];
		// Watch tonight holds only X, which Continue watching shows: the row has nothing left
		await _cache.Save(Server, User, new HomeSnapshot([x, y], [], [], []) { SiloRows = [new HomeSnapshotSiloRow(SiloShelfKind.WatchTonight, [Copy(x)])] }, (await _cache.Get(Server, User)).ChangesSeen);
		var home = await Home();
		Assert.Empty(home.SiloRows);
		var changes = new List<string>();
		home.SiloRows.CollectionChanged += (_, e) => changes.Add(e.Action.ToString());

		_socket.OnNext(Watched(y)); // Y leaves Continue watching: the top of Home changes, Watch tonight still has nothing
		Assert.True(Until(() => home.ContinueItems.Count == 1));
		await _ui.Invoke(() => 0);
		Assert.Empty(home.SiloRows);
		Assert.Empty(changes);
	}

	[Fact]
	public async Task ASiloRowWhoseTitleLeavesTheTop_ArrivesWithItsCards()
	{
		var x = Film("X"); x.UserData!.PlaybackPositionTicks = 5 * Minute;
		var y = Film("Y"); y.UserData!.PlaybackPositionTicks = 6 * Minute;
		_views = [];
		await _cache.Save(Server, User, new HomeSnapshot([x, y], [], [], []) { SiloRows = [new HomeSnapshotSiloRow(SiloShelfKind.WatchTonight, [Copy(x)])] }, (await _cache.Get(Server, User)).ChangesSeen);
		var home = await Home();
		_socket.OnNext(Watched(x));
		Assert.True(Until(() => home.SiloRows.Count == 1));
		Assert.Equal("X@5", Names(home.SiloRows[0].Items));
	}

	private static UserDataChangedMessage Watched(BaseItemDto item) =>
		new() { Data = new UserDataChangeInfo { UserDataList = [new UserItemDataDto { ItemId = item.Id, Played = true, PlaybackPositionTicks = 0 }] } };

	// a server's answer is new records each time
	private static BaseItemDto Copy(BaseItemDto x) => new()
	{
		Id = x.Id, Name = x.Name, Type = x.Type, SeriesId = x.SeriesId, SeriesName = x.SeriesName, IndexNumber = x.IndexNumber, ParentIndexNumber = x.ParentIndexNumber, RunTimeTicks = x.RunTimeTicks,
		UserData = new UserItemDataDto { PlaybackPositionTicks = x.UserData?.PlaybackPositionTicks, Played = x.UserData?.Played, PlayedPercentage = x.UserData?.PlayedPercentage },
	};

	private sealed class SiloClientHolder(FakeHomeSession silo) : IDisposable
	{
		public SiloClient Client { get; } = Signed(silo);
		private static SiloClient Signed(FakeHomeSession silo)
		{
			var c = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = silo };
			typeof(SiloClient).GetProperty(nameof(SiloClient.BaseUrl))!.SetValue(c, "https://silo.example"); // a play is only taken for the signed-in server
			return c;
		}
		public void Dispose() { }
	}
}
