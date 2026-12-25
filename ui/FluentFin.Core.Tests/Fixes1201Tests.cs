using System.Net;
using System.Reactive.Subjects;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.Social;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;

using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

// Nixie 1.20.1: the bug hunt over 1.16 to 1.20. Each test fails on 1.20.0.

/// <summary>A page's thread: what is posted runs there, one at a time, and it knows its own thread.</summary>
internal sealed class PageThread : SynchronizationContext, IDisposable
{
	private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = [];
	private readonly Thread _thread;

	public PageThread()
	{
		_thread = new Thread(() =>
		{
			SetSynchronizationContext(this);
			foreach (var action in _work.GetConsumingEnumerable())
			{
				action();
			}
		}) { IsBackground = true };
		_thread.Start();
	}

	public int Id => _thread.ManagedThreadId;

	public override void Post(SendOrPostCallback d, object? state) => _work.Add(() => d(state));

	public Task<T> Run<T>(Func<T> make)
	{
		var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		_work.Add(() => done.SetResult(make()));
		return done.Task;
	}

	public void Dispose() => _work.CompleteAdding();
}

public sealed class WatchPlayer1201Tests
{
	private static MpvControlsViewModel Controls() => new((_, _) => Task.CompletedTask) { IsPaused = true, DurationTicks = TimeSpan.FromHours(2).Ticks };

	private static BaseItemDto Film(string tmdb) => new() { ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = tmdb } } };

	[Fact]
	public async Task ThePartysCommands_ChangeTheControls_OnThePagesThread_WhateverThreadTheyComeFrom()
	{
		using var page = new PageThread();
		var controls = Controls();
		var player = await page.Run(() => new MpvWatchPlayer(controls, () => null));
		var threads = new System.Collections.Concurrent.ConcurrentBag<int>();
		controls.PropertyChanged += (_, _) => threads.Add(Environment.CurrentManagedThreadId);

		await Task.Run(async () =>
		{
			await player.SeekAsync(TimeSpan.FromMinutes(5));
			await player.SetPausedAsync(false);
		});

		Assert.False(controls.IsPaused);
		Assert.NotEmpty(threads);
		Assert.All(threads, id => Assert.Equal(page.Id, id));
	}

	[Fact]
	public void TheTitle_ComesWithThePlayersItem_AndFollowsTheNextEpisode_OfTheSameShow()
	{
		var controls = Controls();
		var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
		var next = new TaskCompletionSource<BaseItemDto?>();
		using var title = new WatchTitle(controls, id => id == one ? Task.FromResult<BaseItemDto?>(Film("1")) : next.Task);
		Assert.Null(title.Key); // the play was accepted: there is no item yet

		controls.OnItem(new BridgeItem(one.ToString("N"), "Pilot", "Episode", "The Show", 1, 1));
		Assert.Equal("tmdb:1", title.Key);

		controls.OnItem(new BridgeItem(two.ToString("N"), "Second", "Episode", "The Show", 1, 2)); // the player's title stays "The Show"
		Assert.Null(title.Key); // never the last episode's while this one's is read
		next.SetResult(Film("2"));
		Assert.Equal("tmdb:2", title.Key);
	}
}

[Collection("DirectLinkStatics")]
public sealed class WatchParty1201Tests
{
	private sealed class Player : IWatchPlayer
	{
		public TimeSpan Position { get; set; }
		public bool Paused { get; set; }
		public double Speed { get; set; } = 1;
		public string? TitleKey => "tmdb:603";
		public List<string> Log { get; } = [];
		public Task SeekAsync(TimeSpan position) { Log.Add("seek"); Position = position; return Task.CompletedTask; }
		public Task SetPausedAsync(bool paused) { Log.Add(paused ? "pause" : "play"); Paused = paused; return Task.CompletedTask; }
		public Task SetSpeedAsync(double speed) { Log.Add("speed"); Speed = speed; return Task.CompletedTask; }
	}

	private static async Task<(WatchTogetherSession Host, WatchTogetherSession Guest)> Party()
	{
		var host = new WatchTogetherSession(timer: false);
		var invite = host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		var guest = new WatchTogetherSession(timer: false);
		Assert.Null(await guest.JoinAsync(invite, "Alex"));
		await Until(() => host.FriendIsIn, host, guest);
		return (host, guest);
	}

	private static async Task Until(Func<bool> done, WatchTogetherSession host, WatchTogetherSession guest)
	{
		// 1.23.6: a deadline of 30 s, over as soon as it holds (it gave up after 100 naps, about 3 s)
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			host.Tick();
			guest.Tick();
			await Task.Delay(30);
		}

		Assert.True(done());
	}

	[Fact]
	public async Task AHostWhoLeavesThePlayer_LetsTheFriendGo()
	{
		var (host, guest) = await Party();
		using var _h = host;
		using var _g = guest;
		var theirs = new Player { Position = TimeSpan.FromMinutes(5) };
		guest.Player = theirs;
		host.Player = new Player { Position = TimeSpan.FromMinutes(5) };
		await Until(() => guest.LastHost?.TitleId is not null, host, guest);

		host.Player = null; // Back, out of the player: the party goes on
		await Until(() => guest.LastHost is { TitleId: null, Paused: true }, host, guest);
		theirs.Log.Clear();
		theirs.Paused = true; // the friend pauses: nobody undoes it
		guest.Tick();

		Assert.True(theirs.Paused);
		Assert.Empty(theirs.Log);
	}

	[Fact]
	public async Task TheHostsOwnSpeed_IsSent()
	{
		var (host, guest) = await Party();
		using var _h = host;
		using var _g = guest;
		host.Player = new Player { Speed = 1.5 };

		await Until(() => guest.LastHost is not null, host, guest);

		Assert.Equal(1.5, guest.LastHost!.Speed);
	}

	[Fact]
	public async Task TheHostsClock_IsForgottenWithTheParty()
	{
		var (host, guest) = await Party();
		using var _h = host;
		using var _g = guest;
		await Until(() => guest.HasClock, host, guest);

		guest.Leave(null);

		Assert.False(guest.HasClock); // the next host's clock is not this one's
	}

	[Fact]
	public void AnOlderState_ArrivingLate_DoesNotUndoTheNewer_ButAClockSetBackIsFollowed()
	{
		using var guest = new WatchTogetherSession(timer: false);
		var at = new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero).UtcTicks;
		var paused = new LinkState(100, true, 1, "tmdb:603", at);
		guest.TakeHostState(paused);

		guest.TakeHostState(new LinkState(90, false, 1, "tmdb:603", at - TimeSpan.FromMilliseconds(200).Ticks));
		Assert.Same(paused, guest.LastHost);

		var setBack = new LinkState(110, true, 1, "tmdb:603", at - TimeSpan.FromHours(1).Ticks);
		guest.TakeHostState(setBack);
		Assert.Same(setBack, guest.LastHost);
	}

	[Fact]
	public void AJumpOrAPause_DoesNotForgetTheSpeedThePlayerWasTold()
	{
		var sync = new WatchSync();
		var clock = new ClockOffset();
		var second = TimeSpan.FromSeconds(1);
		// the host at 1.5x, in step: the friend's player is told 1.5
		Assert.Equal(new SyncAction(SyncKind.Nudge, 1.5), sync.Next(new HostState(100 * second, second, false, 1.5), clock, 100 * second, false, second));
		Assert.Equal(SyncKind.Seek, sync.Next(new HostState(500 * second, 2 * second, false, 1.5), clock, 102 * second, false, 2 * second).Kind);
		// the host goes back to 1x: the player still plays at 1.5, and is told
		Assert.Equal(new SyncAction(SyncKind.Nudge, 1.0), sync.Next(new HostState(510 * second, 9 * second, false, 1.0), clock, 510 * second, false, 9 * second));
	}
}

[Collection("PortOpeningStatic")]
public sealed class RouterPort1201Tests
{
	private sealed class Slow : IPortOpener
	{
		private readonly System.Collections.Concurrent.ConcurrentQueue<string> _calls = new();
		public IReadOnlyList<string> Calls => [.. _calls];
		public TaskCompletionSource<int?> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<int?> OpenAsync(int port, int outside, CancellationToken cancel) { _calls.Enqueue("open"); return Gate.Task; }
		public Task<bool> CloseAsync(int port, int outside, CancellationToken cancel) { _calls.Enqueue("close"); return Task.FromResult(true); }
	}

	private static SocialStore Store() => new(Path.Combine(Path.GetTempPath(), $"wt-{Guid.NewGuid():N}.json"), b => b, b => b);

	[Fact]
	public async Task AFriendWhoComesInWhileTheRouterIsAsked_LeavesNoPortOpen()
	{
		var file = Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");
		var slow = new Slow();
		PortOpening.Current = new PortOpening(slow, file, () => true);
		try
		{
			using var host = new WatchTogetherSession(timer: false);
			using var guest = new WatchTogetherSession(timer: false);
			using var vm = new WatchTogetherViewModel(host, Store());
			host.InviteSpent += () => PortOpening.Current.CloseInBackground(); // as the app does
			var invite = host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
			var asking = vm.OpenRouterPortAsync(47821);
			Assert.Null(await guest.JoinAsync(invite, "Alex"));
			for (var i = 0; i < 100 && !host.Status.Contains("watching with you"); i++) { await Task.Delay(20); }
			await Task.Delay(50);

			slow.Gate.SetResult(47821);
			await asking;
			for (var i = 0; i < 100 && PortOpening.Current.OpenPort is not null; i++) { await Task.Delay(20); }

			Assert.True(host.IsActive);
			Assert.Contains("close", slow.Calls);
			Assert.Null(PortOpening.Current.OpenPort);
			Assert.Equal("", vm.Notice);
		}
		finally
		{
			PortOpening.Current = null;
			File.Delete(file);
		}
	}

	[Fact]
	public async Task TheRoutersAnswer_IsSaid_OnTheScreensThread()
	{
		var file = Path.Combine(Path.GetTempPath(), $"portmap-{Guid.NewGuid():N}.json");
		var slow = new Slow();
		PortOpening.Current = new PortOpening(slow, file, () => true);
		using var page = new PageThread();
		try
		{
			using var host = new WatchTogetherSession(timer: false);
			using var vm = await page.Run(() => new WatchTogetherViewModel(host, Store()));
			var said = new TaskCompletionSource<int>();
			vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Notice)) { said.TrySetResult(Environment.CurrentManagedThreadId); } };
			host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
			var asking = vm.OpenRouterPortAsync(47822);
			slow.Gate.SetResult(null);
			await asking;

			Assert.Equal(page.Id, await said.Task.WaitAsync(TimeSpan.FromSeconds(5)));
		}
		finally
		{
			PortOpening.Current = null;
			File.Delete(file);
		}
	}
}

public sealed class Friends1201Tests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
	private const string Long = "The Lord of the Rings: The Return of the King";
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-social-1201-" + Guid.NewGuid().ToString("N"));
	private readonly SocialIdentity _sam = SocialIdentity.Create("Sam");

	public void Dispose()
	{
		_sam.Dispose();
		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private string FilePath => Path.Combine(_dir, "social.json");

	private SocialStore Store() => new(FilePath, b => b, b => b);

	[Fact]
	public void ALongTitle_IsSuggestedAndReadWhole()
	{
		var film = new IndexEntry { Id = Guid.NewGuid(), Name = Long, Kind = IndexKind.Movie, Tmdb = "122" }.ToDto();
		var mine = Store();
		var (text, message) = FriendSuggest.Make(film, mine, Now);
		Assert.Contains(Long, message);

		using var me = mine.Identity("Me");
		Assert.Equal(Long, SuggestionPack.Decode(text, [me.Me]).Pack!.Titles.Single().Name);
	}

	[Fact]
	public void ACardMadeFromTheIndex_HasItsIds_SoItCanBeSuggested()
	{
		var card = new IndexEntry { Id = Guid.NewGuid(), Name = "Heat", Kind = IndexKind.Movie, Tmdb = "949", Imdb = "tt0113277" }.ToDto();

		Assert.Equal(("949", "tt0113277"), (FriendSuggest.TitleOf(card)?.Tmdb, FriendSuggest.TitleOf(card)?.Imdb));
	}

	[Fact]
	public void ADismissedSuggestion_PastedAgain_IsBack()
	{
		var store = Store();
		store.AddFriend(_sam.Me.ToCode());
		var text = SuggestionPack.Create([new PackTitle(PackTitle.Movie, "Heat", Tmdb: "949")], null, Now).Encode(_sam);
		store.Receive(text, Now);
		store.Dismiss(store.Inbox()[0].PackId);

		var again = store.Receive(text, Now.AddDays(1));

		Assert.False(again.Duplicate);
		Assert.Single(store.Inbox(includeDismissed: true));
		Assert.Single(store.Inbox());
		Assert.Equal(1, store.NewCount());
	}

	[Fact]
	public void AFileSomethingElseHolds_IsNeverWrittenOver_AndTheFriendsAreBackAtTheNextStart()
	{
		var first = Store();
		using var original = first.Identity("Me");
		first.AddFriend(_sam.Me.ToCode());

		var second = Store();
		using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // a backup has it as Nixie starts
		{
			Assert.Empty(second.Friends());
		}

		using var temporary = second.Identity("Me"); // the file is free again
		Assert.True(second.SaveFailed);
		Assert.Contains("Restart Nixie", second.TakeIdentityNotice());

		var third = Store();
		using var back = third.Identity("Me");
		Assert.Equal(original.Me.Id, back.Me.Id);
		Assert.Single(third.Friends());
	}
}

[Collection(SessionInfoCollection.Name)]
public sealed class SyncPlayGroup1201Tests
{
	[Fact]
	public async Task ANewSignIn_IsInNoGroup_SoPlayPlays()
	{
		SessionInfo.GroupId = Guid.NewGuid(); // joined on a Jellyfin server, which was then switched away from
		try
		{
			await new SiloClient(new CoreListLogger<SiloClient>()).Initialize("https://silo.example",
				new AuthenticationResult { AccessToken = "", ServerId = "srv", User = new UserDto { Id = Guid.NewGuid(), Name = "Main" } });

			Assert.Null(SessionInfo.GroupId);
		}
		finally
		{
			SessionInfo.GroupId = null;
		}
	}
}

public sealed class Extras1201Tests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

	private sealed class Site(Func<HttpRequestMessage, Task<string>> answer) : HttpMessageHandler
	{
		private int _calls;
		public int Calls => _calls;
		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
		{
			Interlocked.Increment(ref _calls);
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(await answer(request)) };
		}
	}

	private static object Airing(int show, DateTimeOffset at) => new { season = 1, number = 1, airstamp = at, _embedded = new { show = new { name = $"Show {show}", externals = new { thetvdb = show } } } };

	[Fact]
	public void TvMaze_KeepsTheWholeWeek_AndEachShowsSoonest_WhateverTheFilesOrder()
	{
		var week = Enumerable.Range(1, 60).Select(i => Airing(i, Now.AddHours(i))).Prepend(Airing(60, Now.AddHours(100)));

		var titles = ExtraParsers.TvMaze(JsonSerializer.Serialize(week), Now);

		Assert.Equal(60, titles.Count);
		Assert.Equal("60", titles[^1].Ref.Tvdb); // the library's show may be the last of the week's
		Assert.Contains(Now.AddHours(60).ToLocalTime().ToString("ddd h:mm tt"), titles[^1].Detail);
	}

	[Fact]
	public async Task ASite_IsReadOnce_HoweverManyAskAtTheSameTime()
	{
		var gate = new TaskCompletionSource();
		var site = new Site(async _ => { await gate.Task; return JsonSerializer.Serialize(new[] { Airing(1, DateTimeOffset.UtcNow.AddHours(1)) }); });
		var sources = new ExtraSources(() => new HttpClient(site, false), s => s == ExtraSource.TvMaze, () => null, () => null, "1.20.1");

		var (one, two) = (sources.LoadAsync(ExtraSource.TvMaze), sources.LoadAsync(ExtraSource.TvMaze));
		gate.SetResult();

		Assert.Same(await one, await two);
		Assert.Equal(1, site.Calls);
	}

	[Fact]
	public async Task AnotherMdbList_IsReadAtOnce_NotTomorrow()
	{
		var site = new Site(r => Task.FromResult(r.RequestUri!.AbsolutePath.Contains("/two/") ? """{"movies":[{"title":"Two","imdb_id":"tt2"}]}""" : """{"movies":[{"title":"One","imdb_id":"tt1"}]}"""));
		var list = "me/one";
		var sources = new ExtraSources(() => new HttpClient(site, false), s => s == ExtraSource.MdbList, () => "key", () => list, "1.20.1");
		Assert.Equal("One", (await sources.LoadAsync(ExtraSource.MdbList))!.Titles.Single().Title);

		list = "me/two";

		Assert.Equal("Two", (await sources.LoadAsync(ExtraSource.MdbList))!.Titles.Single().Title);
	}
}

public sealed class Rows1201Tests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-rows-1201-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();

	public void Dispose() => TestFolder.Delete(_dir);

	private static IndexEntry Entry(int n) => new() { Id = new Guid(n, 0, 0, new byte[8]), Name = $"T{n}", Kind = IndexKind.Movie, PrimaryTag = "p", Rating = 8, Year = 2010, Genres = ["Action"], Tmdb = n.ToString() };

	private static (Mock<IJellyfinClient> Client, List<Guid> Asked) Silo()
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns("https://silo.example");
		var asked = new List<Guid>();
		client.As<ISiloCardPictures>().Setup(x => x.ReadPicturesAsync(It.IsAny<IReadOnlyList<BaseItemDto>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((IReadOnlyList<BaseItemDto> cards, CancellationToken _) =>
			{
				asked.AddRange(cards.Select(x => x.Id!.Value));
				return [.. cards.Select(x => x.Id!.Value)];
			});
		client.As<ISiloCardPictures>().Setup(x => x.LacksPicture(It.IsAny<BaseItemDto>())).Returns((BaseItemDto card) => !asked.Contains(card.Id!.Value));
		client.As<ISiloCardPictures>().Setup(x => x.NoAddress(It.IsAny<BaseItemDto>())).Returns((BaseItemDto card) => !asked.Contains(card.Id!.Value));
		return (client, asked);
	}

	private HomeViewModel Home(IJellyfinClient client) => new(client, _socket,
		new GlobalCommands(Mock.Of<INavigationServiceCore>(), client, Mock.Of<INavigationViewServiceCore>(), Mock.Of<Settings.ISettings>()),
		new HomeCache(_dir, _socket, new CoreListLogger<HomeCache>(), new ManualClock()), Mock.Of<ILocalSettingsService>(), new ManualClock());

	[Fact]
	public async Task Collections_OnSilo_ReadsItsRowsPictures_AndDrawsThoseCardsAgain()
	{
		var (client, asked) = Silo();
		var vm = new CollectionsViewModel(client.Object, null!, null!, null!);
		var item = new TaskCompletionSource<BaseItemDto?>();
		client.Setup(x => x.GetItem(It.IsAny<Guid>())).Returns(item.Task);
		var redrawn = 0;
		vm.TitleRows.CollectionChanged += (_, e) =>
		{
			foreach (var row in e.NewItems?.OfType<CollectionsTitleRow>() ?? [])
			{
				row.Items.CollectionChanged += (_, c) => redrawn += c.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Replace ? 1 : 0;
			}
		};
		var made = Tonight.Make(new IndexSnapshot([], [.. Enumerable.Range(1, 60).Select(Entry)], new Dictionary<Guid, SeriesPlays>(), false, DateTimeOffset.UtcNow), DateTimeOffset.UtcNow);

		vm.ShowTonight(made);
		await vm.Pictures.Read;
		var blank = vm.Pick!.Dto;
		item.SetResult(new BaseItemDto { Id = blank.Id });
		await vm.PickLoaded;

		var cards = vm.TitleRows.Sum(x => x.Items.Count);
		Assert.True(cards > 0);
		Assert.Equal(cards, asked.Count);
		Assert.Equal(cards, redrawn);
		Assert.NotSame(blank, vm.Pick!.Dto); // the pick's poster is drawn again too, once its item brought the address
		Assert.Equal(blank.Id, vm.Pick.Dto.Id);
	}

	[Fact]
	public async Task SuggestedByFriends_OnSilo_GetsItsPictures_AndFollowsAWatchedChange()
	{
		var (client, asked) = Silo();
		client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		using var sam = SocialIdentity.Create("Sam");
		var store = new SocialStore(Path.Combine(_dir, "s.json"), b => b, b => b);
		store.AddFriend(sam.Me.ToCode());
		store.Receive(SuggestionPack.Create([new PackTitle(PackTitle.Movie, "T7", Tmdb: "7")], null, DateTimeOffset.UtcNow).Encode(sam), DateTimeOffset.UtcNow);
		var before = HomeViewModel.SuggestionStore;
		HomeViewModel.SuggestionStore = () => store;
		var home = Home(client.Object);
		try
		{
			await home.OnNavigatedTo(null!);
			home.ShowSuggestedByFriends(new IndexSnapshot([], [Entry(7)], new Dictionary<Guid, SeriesPlays>(), false, DateTimeOffset.UtcNow));
			await home.SuggestedPictures.Read;
			Assert.Equal([Entry(7).Id], asked);

			_socket.OnNext(new UserDataChangedMessage { Data = new UserDataChangeInfo { UserDataList = [new UserItemDataDto { ItemId = Entry(7).Id, Played = true }] } });

			Assert.True(SpinWait.SpinUntil(() => home.SuggestedItems.Single().Dto.UserData?.Played == true, TimeSpan.FromSeconds(5)));
		}
		finally
		{
			HomeViewModel.SuggestionStore = before;
			await home.OnNavigatedFrom();
		}
	}

	[Fact]
	public async Task ANixieRowGivenAnotherCollection_WhileItsTitlesAreRead_KeepsTheNewOnesCards()
	{
		var (client, _) = Silo();
		var answer = new TaskCompletionSource<IReadOnlyList<BaseItemDto>?>();
		client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).Returns(answer.Task);
		var home = Home(client.Object);
		SmartCollection Of(string name, int from) => new(name, SmartCollectionKind.GenreMix, name, "why", false, [.. Enumerable.Range(from, 6).Select(n => Entry(n).Id)]);
		var row = new NixieHomeRowViewModel(Of("Old", 1));
		home.NixieRows.Add(row);

		var older = home.LeaveSilosTitles();
		row.Take(Of("New", 100), [.. Enumerable.Range(100, 6).Select(n => Entry(n).ToDto())]); // a newer lineup, while the older one waits
		answer.SetResult([.. Enumerable.Range(1, 6).Select(n => Entry(n).ToDto())]);
		await older;

		Assert.Equal(Enumerable.Range(100, 6).Select(n => $"T{n}"), row.Items.Select(x => x.Dto.Name));
	}
}
