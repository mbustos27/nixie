using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (F5, "fewer clicks": See all on every row that holds more). Before 1.13 Continue watching's and Up next's See all showed the
/// same 12 and 24 cards as their rows, and More like this's the same 12 (at most). Now each grid shows the row at once and then goes past
/// it: the rest of the server's list (read in pages, under the row's own rules), and for More like this the library index's alike titles.
/// What the user sees: the grid's cards, in order, and what a press on one does.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SeeAll113Tests : IAsyncLifetime
{
	private const string FakeToken = "fake-token-seeall-0123456789";
	private static readonly Guid UserId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000001130");

	private readonly ConcurrentFakeJellyfin _server = new();
	private readonly ManualClock _clock = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-seeall-test-" + Guid.NewGuid().ToString("N"));
	private readonly HomeCache _homeCache;
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly CoreListLogger<JellyfinClient> _log = new();
	private JellyfinClient _client = null!;

	static SeeAll113Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SeeAll113Tests() => _homeCache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);

	public Task InitializeAsync()
	{
		_server.Start();
		_server.Respond("/UserViews", 200, """{"Items":[],"TotalRecordCount":0}""");
		return Task.CompletedTask;
	}

	public Task DisposeAsync()
	{
		_server.Dispose();
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
		return Task.CompletedTask;
	}

	private async Task SignIn()
	{
		_client = new JellyfinClient(_log, Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), _homeCache) { Time = _clock };
		await _client.Initialize(_server.BaseUrl, new AuthenticationResult
		{
			AccessToken = FakeToken,
			ServerId = "fake-server",
			User = new UserDto { Id = UserId, Name = "alice" },
		});
	}

	// a list of `total` items the server pages as Jellyfin does (startIndex, limit), each named by its place
	private static (int, string) Paged(FakeRequest request, int total, string kind)
	{
		var start = int.TryParse(request.Query["startIndex"], out var s) ? s : 0;
		var limit = int.TryParse(request.Query["limit"], out var l) ? l : total;
		var items = Enumerable.Range(start, Math.Max(0, Math.Min(limit, total - start)))
			.Select(i => $$"""{"Id":"{{IdOf(kind, i):N}}","Name":"{{kind}} {{i + 1}}","Type":"Movie"}""");
		return (200, $$"""{"Items":[{{string.Join(",", items)}}],"TotalRecordCount":0,"StartIndex":{{start}}}""");
	}

	private static Guid IdOf(string kind, int i) => Guid.Parse($"{(kind == "Resume" ? 1 : 2):D8}-0000-0000-0000-{i:D12}");

	private IReadOnlyList<FakeRequest> Asked(string path) => [.. _server.ApiRequests.Where(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase))];

	// ---- the client: the rest of a list, in pages from the start ------------------------------------------------------------------------

	[Fact]
	public async Task ContinueWatchingsRow_StillAsksForTwelve_AndItsSeeAll_ReadsTheWholeListInPages()
	{
		_server.RespondWith("/UserItems/Resume", x => Paged(x, 250, "Resume"));
		await SignIn();

		var row = await _client.GetContinueWatching();
		Assert.Equal(12, row!.Items!.Count);
		var rowAsk = Assert.Single(Asked("/UserItems/Resume"));
		Assert.Equal("12", rowAsk.Query["limit"]);
		Assert.Null(rowAsk.Query["startIndex"]); // the row's request as before 1.13

		var all = await _client.GetContinueWatchingAll();

		Assert.Equal(Enumerable.Range(1, 250).Select(i => $"Resume {i}"), all!.Select(x => x.Name));
		var pages = Asked("/UserItems/Resume").Skip(1).ToList();
		Assert.Equal(["0", "100", "200"], pages.Select(x => x.Query["startIndex"]));
		Assert.All(pages, x => Assert.Equal("100", x.Query["limit"]));
		Assert.All(pages, x => Assert.Equal("Video", x.Query["mediaTypes"])); // the row's own query: only videos
	}

	[Fact]
	public async Task NextUpsSeeAll_ReadsPastTwentyFour_WithTheRowsCutoffAndRewatching()
	{
		_server.RespondWith("/Shows/NextUp", x => Paged(x, 130, "NextUp"));
		await SignIn();

		Assert.Equal(24, (await _client.GetNextUp())!.Items!.Count);
		var all = await _client.GetNextUpAll();

		Assert.Equal(130, all!.Count);
		var pages = Asked("/Shows/NextUp").Skip(1).ToList();
		Assert.Equal(["0", "100"], pages.Select(x => x.Query["startIndex"]));
		Assert.All(pages, x => Assert.NotNull(x.Query["nextUpDateCutoff"]));
		Assert.All(pages, x => Assert.Equal("true", x.Query["enableRewatching"], ignoreCase: true));
		Assert.All(pages, x => Assert.Equal("false", x.Query["enableResumable"], ignoreCase: true));
	}

	[Fact]
	public async Task SeeAll_APageThatFails_KeepsWhatCameBeforeIt()
	{
		_server.RespondWith("/UserItems/Resume", x => x.Query["startIndex"] == "100" ? (500, "") : Paged(x, 300, "Resume"));
		await SignIn();

		var all = await _client.GetContinueWatchingAll();

		Assert.Equal(100, all!.Count);
		Assert.Contains(_log.Entries, x => x.Message.Contains("See all of Continue watching: page 2 couldn't be read"));
	}

	[Fact]
	public async Task SeeAll_OnAServerThatDoesntPage_ReadsTheFirstPageOnce_AndStops()
	{
		// the same first page whatever the startIndex: the 1.13 review's loop that asked for it until See all was left
		_server.RespondWith("/UserItems/Resume", x =>
		{
			var query = new System.Collections.Specialized.NameValueCollection(x.Query);
			query.Remove("startIndex");
			return Paged(x with { Query = query }, 300, "Resume");
		});
		await SignIn();

		var all = await _client.GetContinueWatchingAll().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(100, all!.Count);
		Assert.Equal(2, Asked("/UserItems/Resume").Count); // the second page had nothing new
	}

	[Fact]
	public async Task SeeAll_StopsAtItsMost_OnAListThatNeverEnds()
	{
		_server.RespondWith("/UserItems/Resume", x => Paged(x, 5_000, "Resume"));
		await SignIn();

		var all = await _client.GetContinueWatchingAll();

		Assert.Equal(JellyfinClient.SeeAllMost, all!.Count);
		Assert.Equal(JellyfinClient.SeeAllMost / JellyfinClient.SeeAllPage, Asked("/UserItems/Resume").Count);
		Assert.Contains(_log.Entries, x => x.Message.Contains("See all of Continue watching: 1000 items in 10 pages"));
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m2): New films' and New shows' See all reads a library's titles newest first in pages (Latest, the row's, has
	/// none and stops at 16): films by when each was added, shows by their newest episode's, the row's fields, watched ones left out as Latest
	/// leaves them out (the account's "hide played in latest", on unless turned off).
	/// </summary>
	[Fact]
	public async Task NewFilmsAndShows_SeeAll_ReadsALibrarysNewestInPages_AsTheRowOrdersThem()
	{
		_server.RespondWith("/Items", x => Paged(x, 250, "New"));
		await SignIn();
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies };
		var shows = new BaseItemDto { Id = Guid.NewGuid(), Name = "Shows", CollectionType = BaseItemDto_CollectionType.Tvshows };

		var films = await _client.GetNewestAll(movies);

		Assert.Equal(250, films!.Count);
		var pages = Asked("/Items");
		Assert.Equal(["0", "100", "200"], pages.Select(x => x.Query["startIndex"]));
		Assert.All(pages, x =>
		{
			Assert.Equal(movies.Id.Value.ToString("N"), Guid.Parse(x.Query["parentId"]!).ToString("N"));
			Assert.Equal("Movie", x.Query["includeItemTypes"]);
			Assert.Equal("DateCreated,SortName", x.Query["sortBy"]);
			Assert.Equal("Descending,Ascending", x.Query["sortOrder"]);
			Assert.Equal("true", x.Query["recursive"], ignoreCase: true);
			Assert.Equal("false", x.Query["isPlayed"], ignoreCase: true);
			Assert.Contains("DateLastMediaAdded", x.Query["fields"]);
		});
		Assert.Contains(_log.Entries, x => x.Message.Contains("See all of New films: 250 items in 3 pages"));

		await _client.GetNewestAll(shows);
		var showPages = Asked("/Items").Skip(3).ToList();
		Assert.All(showPages, x => Assert.Equal("Series", x.Query["includeItemTypes"]));
		Assert.All(showPages, x => Assert.Equal("DateLastContentAdded,SortName", x.Query["sortBy"]));
	}

	// ---- Home's requests: the row at once, then the rest under the row's rules -------------------------------------------------------

	private static readonly DateTimeOffset Played = ManualClock.Start.AddDays(-1);

	private static BaseItemDto Resumable(int i) => new()
	{
		Id = IdOf("Resume", i),
		Name = $"Film {i + 1}",
		Type = BaseItemDto_Type.Movie,
		UserData = new UserItemDataDto { PlaybackPositionTicks = TimeSpan.FromMinutes(20).Ticks, LastPlayedDate = Played },
	};

	private static BaseItemDto Episode(int i, Guid? series = null) => new()
	{
		Id = IdOf("NextUp", i),
		Name = $"Episode {i + 1}",
		Type = BaseItemDto_Type.Episode,
		SeriesId = series ?? Guid.Parse($"{3:D8}-0000-0000-0000-{i:D12}"),
		UserData = new UserItemDataDto(),
	};

	private sealed class HomeRig : IDisposable
	{
		public readonly Mock<IJellyfinClient> Client = new();
		private readonly Subject<IOutboundWebSocketMessage> _socket = new();
		private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-seeall-home-" + Guid.NewGuid().ToString("N"));
		private readonly HomeCache _cache;

		public HomeRig(IReadOnlyList<BaseItemDto> continueRow, IReadOnlyList<BaseItemDto> nextUpRow)
		{
			_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), new ManualClock());
			Client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
			Client.SetupGet(x => x.UserId).Returns(UserId);
			Client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
			Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. continueRow] });
			Client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. nextUpRow] });
		}

		public async Task<HomeViewModel> Home()
		{
			var home = new HomeViewModel(Client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), Client.Object, Mock.Of<INavigationViewServiceCore>(),
				Mock.Of<ISettings>()), _cache, Mock.Of<ILocalSettingsService>(), new ManualClock());
			await home.OnNavigatedTo(null!);
			return home;
		}

		public void Dispose()
		{
			_cache.Dispose();
			TestFolder.Delete(_folder);
		}
	}

	private static async Task<ItemGridViewModel> Opened(ItemGridRequest request, IJellyfinClient client)
	{
		var grid = new ItemGridViewModel(client);
		await grid.OnNavigatedTo(request);
		await grid.RestRead.WaitAsync(TimeSpan.FromSeconds(10));
		return grid;
	}

	[Fact]
	public async Task ContinueWatchingsSeeAll_ShowsTheRowAtOnce_ThenTheRestPastTwelve_AndEveryCardThereResumes()
	{
		var all = Enumerable.Range(0, 30).Select(Resumable).ToList();
		all[20].UserData = new UserItemDataDto { Played = true, LastPlayedDate = Played }; // watched, nothing to resume: the row leaves it out
		using var rig = new HomeRig([.. all.Take(12)], []);
		var whole = new TaskCompletionSource<IReadOnlyList<BaseItemDto>?>();
		rig.Client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).Returns(whole.Task);
		var home = await rig.Home();

		var request = home.ContinueSeeAllRequest();
		Assert.Equal("Continue watching", request.Title);
		var grid = new ItemGridViewModel(rig.Client.Object);
		await grid.OnNavigatedTo(request);
		Assert.Equal(home.ContinueItems, grid.Items); // the row's own cards, at once, before the rest is in

		whole.SetResult(all);
		await grid.RestRead.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(Enumerable.Range(1, 30).Where(i => i != 21).Select(i => $"Film {i}"), grid.Items.Select(x => x.Dto.Name));
		Assert.All(grid.Items, x => Assert.Equal(CardPress.Play, CardPresses.Of(x.Dto))); // past 12 too: a press resumes, as on Home
	}

	// the 1.13 review's Major: one card removed of 40, the row's answer kept here was 11 long, so See all said "no more" and read nothing
	[Fact]
	public async Task AfterACardIsRemovedFromContinueWatching_ItsSeeAll_StillReadsPastTheRow()
	{
		var all = Enumerable.Range(0, 40).Select(Resumable).ToList();
		using var rig = new HomeRig([.. all.Take(12)], []);
		rig.Client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).ReturnsAsync(true);
		rig.Client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).ReturnsAsync(all.Skip(1).ToList()); // the server, without it
		var home = await rig.Home();

		await home.RemoveFromContinueWatching(all[0]);
		Assert.Equal(11, home.ContinueItems.Count);
		var grid = await Opened(home.ContinueSeeAllRequest(), rig.Client.Object);

		Assert.Equal(Enumerable.Range(2, 39).Select(i => $"Film {i}"), grid.Items.Select(x => x.Dto.Name));
		Assert.NotNull(home.UpNextSeeAllRequest().Rest); // Cinematic's and Editorial's merged Up next too
	}

	[Fact]
	public async Task ContinueWatchingsSeeAll_OfAShortRow_AsksTheServerNothingMore()
	{
		using var rig = new HomeRig([.. Enumerable.Range(0, 5).Select(Resumable)], []);
		var home = await rig.Home();

		var request = home.ContinueSeeAllRequest();

		Assert.Null(request.Rest);
		Assert.Equal(5, (await Opened(request, rig.Client.Object)).Items.Count);
		rig.Client.Verify(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task OnANativeSiloSignIn_TheRowsAreWhole_SoSeeAllAsksNothingMore_AndDriveInsSignSaysNoPlus()
	{
		// Silo's rows are read whole (up to 100 a row): a row of 30 is all there is
		using var rig = new HomeRig([.. Enumerable.Range(0, 30).Select(Resumable)], [.. Enumerable.Range(0, 30).Select(i => Episode(i))]);
		rig.Client.As<IHomeDismissals>();
		var home = await rig.Home();

		Assert.Null(home.ContinueSeeAllRequest().Rest);
		Assert.Null(home.NextUpSeeAllRequest().Rest);
		Assert.Null(home.UpNextSeeAllRequest().Rest);
		Assert.False(home.NextUpHoldsMore);
		Assert.Equal("All of Up next (30)", DriveInHome.AllUpNextText(home.DriveInUpNextCount, home.NextUpHoldsMore));
	}

	[Fact]
	public async Task DriveInsSign_SaysPlus_WhenUpNextHoldsMoreThanItsTwentyFour()
	{
		using var rig = new HomeRig([], [.. Enumerable.Range(0, 24).Select(i => Episode(i))]);
		var home = await rig.Home();

		Assert.True(home.NextUpHoldsMore);
		Assert.Equal("All of Up next (24+)", DriveInHome.AllUpNextText(home.DriveInUpNextCount, home.NextUpHoldsMore));
		Assert.Equal("All of Up next (23)", DriveInHome.AllUpNextText(23)); // a short row: its count, as before
	}

	[Fact]
	public async Task UpNextsSeeAll_GoesPastTwentyFour_WithoutAShowContinueWatchingHas_AndOneEpisodeAShow()
	{
		var inProgress = Resumable(0);
		inProgress.Type = BaseItemDto_Type.Episode;
		inProgress.SeriesId = Guid.Parse($"{3:D8}-0000-0000-0000-{30:D12}");
		var episodes = Enumerable.Range(0, 40).Select(i => Episode(i)).ToList();
		episodes[30] = Episode(30, inProgress.SeriesId); // the show Continue watching has
		episodes[35] = Episode(35, episodes[33].SeriesId); // a second episode of a show already listed
		using var rig = new HomeRig([inProgress], [.. episodes.Take(24)]);
		rig.Client.Setup(x => x.GetNextUpAll(It.IsAny<CancellationToken>())).ReturnsAsync(episodes);
		var home = await rig.Home();

		var grid = await Opened(home.NextUpSeeAllRequest(), rig.Client.Object);

		Assert.Equal("Up next", grid.Title);
		Assert.Equal(Enumerable.Range(1, 40).Where(i => i is not 31 and not 36).Select(i => $"Episode {i}"), grid.Items.Select(x => x.Dto.Name));
		Assert.All(grid.Items, x => Assert.Equal(CardPress.Open, CardPresses.Of(x.Dto))); // Up next opens the episode's page, as on Home
	}

	[Fact]
	public async Task CinematicAndEditorialsUpNext_IsBothRows_ThenEachListsRestAfterThem()
	{
		var resumes = Enumerable.Range(0, 15).Select(Resumable).ToList();
		var episodes = Enumerable.Range(0, 26).Select(i => Episode(i)).ToList();
		using var rig = new HomeRig([.. resumes.Take(12)], [.. episodes.Take(24)]);
		rig.Client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).ReturnsAsync(resumes);
		rig.Client.Setup(x => x.GetNextUpAll(It.IsAny<CancellationToken>())).ReturnsAsync(episodes);
		var home = await rig.Home();

		var request = home.UpNextSeeAllRequest();
		Assert.Equal(36, request.Items.Count); // the rows at once: Continue watching, then Next up
		var grid = await Opened(request, rig.Client.Object);

		// what showed stays where it was; the rest after it, Continue watching's first
		Assert.Equal([.. Enumerable.Range(1, 12).Select(i => $"Film {i}"), .. Enumerable.Range(1, 24).Select(i => $"Episode {i}"),
			.. Enumerable.Range(13, 3).Select(i => $"Film {i}"), .. Enumerable.Range(25, 2).Select(i => $"Episode {i}")], grid.Items.Select(x => x.Dto.Name));
	}

	// the 1.13 review (Minor): the row's Next up was made against Continue watching's first 12, so a show in progress past them could show twice
	[Fact]
	public async Task MergedUpNext_ShowsAShowOnce_ThoughItsEpisodeInProgressIsPastContinueWatchingsTwelve()
	{
		var resumes = Enumerable.Range(0, 14).Select(Resumable).ToList();
		var show = Guid.Parse($"{4:D8}-0000-0000-0000-{1:D12}");
		resumes[12].Type = BaseItemDto_Type.Episode;
		resumes[12].SeriesId = show; // Continue watching's 13th: an episode of the show in progress
		var episodes = Enumerable.Range(0, 26).Select(i => Episode(i)).ToList();
		episodes[5] = Episode(5, show); // the row's Next up has the show's next episode
		using var rig = new HomeRig([.. resumes.Take(12)], [.. episodes.Take(24)]);
		rig.Client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).ReturnsAsync(resumes);
		rig.Client.Setup(x => x.GetNextUpAll(It.IsAny<CancellationToken>())).ReturnsAsync(episodes);
		var home = await rig.Home();

		var grid = await Opened(home.UpNextSeeAllRequest(), rig.Client.Object);

		Assert.Single(grid.Items, x => x.Dto.SeriesId == show);
		Assert.Equal("Episode 6", grid.Items.Single(x => x.Dto.SeriesId == show).Dto.Name); // the card the grid showed at once stays
		Assert.Contains(grid.Items, x => x.Dto.Name == "Film 14"); // the rest of Continue watching still comes
	}

	// the 1.13 review (Minor): leaving the grid stops the rest's read: no page asked after it
	[Fact]
	public async Task LeavingTheGrid_StopsItsPaging()
	{
		var asked = new TaskCompletionSource();
		using var release = new ManualResetEventSlim();
		_server.RespondWith("/UserItems/Resume", x =>
		{
			if (x.Query["startIndex"] == "100")
			{
				asked.TrySetResult();
				release.Wait(TimeSpan.FromSeconds(10)); // the second page is slow
			}

			return Paged(x, 350, "Resume");
		});
		await SignIn();
		var client = _client;
		var request = new ItemGridRequest("Continue watching", [])
		{
			Rest = async ct => await client.GetContinueWatchingAll(ct) is { } all ? [.. all.Select(BaseItemViewModel.FromDto)] : null,
		};
		var grid = new ItemGridViewModel(client);
		await grid.OnNavigatedTo(request);
		await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));

		await grid.OnNavigatedFrom(); // Back to Home while the second page is on its way
		release.Set();
		await grid.RestRead.WaitAsync(TimeSpan.FromSeconds(10));
		await Task.Delay(300);

		Assert.Equal(["0", "100"], Asked("/UserItems/Resume").Select(x => x.Query["startIndex"])); // no third page
		Assert.Empty(grid.Items);
	}

	[Fact]
	public async Task BackToASeeAllGrid_ShowsItsRestAtOnce_SoTheCardLeftIsThere_AndDoesntReadItAgain()
	{
		var all = Enumerable.Range(0, 40).Select(Resumable).ToList();
		using var rig = new HomeRig([.. all.Take(12)], []);
		rig.Client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).ReturnsAsync(all);
		var home = await rig.Home();
		var request = home.ContinueSeeAllRequest();
		var grid = await Opened(request, rig.Client.Object);
		grid.LeftAt(grid.Items[33], 2_000); // a card past the row's 12, opened

		await grid.OnNavigatedFrom();
		var back = new ItemGridViewModel(rig.Client.Object);
		await back.OnNavigatedTo(request); // Back: the same request, from the back stack

		Assert.True(back.RestRead.IsCompleted);
		Assert.Equal(40, back.Items.Count);
		Assert.Equal((33, 2_000.0), back.ReturnPlace()!.Value);
		rig.Client.Verify(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>()), Times.Once);
	}

	[Fact]
	public async Task RefreshingASeeAllGrid_ReadsItsRestAgain_ThoughBackDoesnt()
	{
		var all = Enumerable.Range(0, 40).Select(Resumable).ToList();
		using var rig = new HomeRig([.. all.Take(12)], []);
		rig.Client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).ReturnsAsync(all);
		var home = await rig.Home();
		var request = home.ContinueSeeAllRequest();
		var grid = await Opened(request, rig.Client.Object);

		grid.Leaving(refresh: false, request); // to a title's page
		await Opened(request, rig.Client.Object); // Back
		rig.Client.Verify(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>()), Times.Once);

		all.Add(Resumable(40)); // started on another device meanwhile
		grid.Leaving(refresh: true, request); // R: the same grid made anew
		var again = await Opened(request, rig.Client.Object);

		rig.Client.Verify(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>()), Times.Exactly(2));
		Assert.Equal("Film 41", again.Items[^1].Dto.Name);
	}

	// ---- More like this: past the row's 12, from the library index's likeness ----------------------------------------------------------

	private static readonly DateTimeOffset IndexRead = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

	// a director's films (a rare trait they share), most alike first by how much more they share; shows and other films
	private static (IndexSnapshot Index, IndexEntry Anchor, List<IndexEntry> Films) Library(int alike)
	{
		var anchor = AnchorsTests.Film("Arrival", 2016, ["Science Fiction", "Drama"], ["alien"], "Denis Villeneuve", ["Amy Adams", "Jeremy Renner", "Forest Whitaker"]);
		var films = Enumerable.Range(0, alike).Select(i => AnchorsTests.Film($"Villeneuve {i + 1:D3}", 2000 + (i % 20), i < 5 ? ["Science Fiction", "Drama"] : ["Thriller"],
			i < 5 ? ["alien"] : [], "Denis Villeneuve", [$"Actor {i}a", $"Actor {i}b", $"Actor {i}c"])).ToList();
		var others = Enumerable.Range(0, 400).Select(i => AnchorsTests.Film($"Other {i + 1:D3}", 1950 + (i % 70), [i % 2 == 0 ? "Comedy" : "Drama"], [], $"Director {i}",
			[$"Cast {i}a", $"Cast {i}b", $"Cast {i}c"])).ToList();
		var show = AnchorsTests.Series("A Show by Villeneuve", 2020, ["Science Fiction", "Drama"], ["alien"], ["Amy Adams"]);
		var copy = anchor with { Id = Guid.NewGuid(), Tmdb = "329865" }; // the same film in another library
		var index = new IndexSnapshot([], [anchor with { Tmdb = "329865" }, copy, .. films, .. others, show], new Dictionary<Guid, SeriesPlays>(), HasPeople: true, IndexRead) { Key = "seeall" };
		return (index, anchor, films);
	}

	[Fact]
	public void TheIndexsAlikeTitles_AreTheDirectorsFilms_MostAlikeFirst_NeverTheFilmItsCopiesTheRowsOrAShow()
	{
		var (index, anchor, films) = Library(30);
		var copy = index.Entries[1];

		var alike = MoreLikeThis.Alike(index, copy.Id, [films[0].Id, films[7].Id], 100); // opened from the copy's page

		Assert.Equal(28, alike.Count);
		Assert.Equal(films.Skip(1).Take(4).Select(x => x.Name), alike.Take(4).Select(x => x.Name)); // genres and the keyword shared too: first
		Assert.DoesNotContain(alike, x => x.Name == "Arrival" || x.Id == films[0].Id || x.Id == films[7].Id || x.Kind != IndexKind.Movie || x.Name.StartsWith("Other"));
		Assert.Equal(5, MoreLikeThis.Alike(index, anchor.Id, [], 5).Count); // at most as many as asked
		Assert.Empty(MoreLikeThis.Alike(index, Guid.NewGuid(), [], 100)); // a title the index hasn't
	}

	[Fact]
	public async Task MoreLikeThissSeeAll_ShowsTheRowAtOnce_ThenGoesPastItFromTheIndex_UpToAHundred()
	{
		var (index, anchor, films) = Library(150);
		var client = new Mock<IJellyfinClient>();
		var asked = new List<IReadOnlyList<Guid>>();
		client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
			.Callback((IReadOnlyList<Guid> ids, CancellationToken _) => asked.Add(ids))
			.ReturnsAsync((IReadOnlyList<Guid> ids, CancellationToken _) => (IReadOnlyList<BaseItemDto>?)ids.Select(id => new BaseItemDto { Id = id, Name = "server: " + index.Entries.First(x => x.Id == id).Name }).ToList());
		var row = films.Take(12).Select(x => BaseItemViewModel.FromDto(x.ToDto())).ToList(); // the server's similar titles

		var request = MoreLikeThis.SeeAllRequest(client.Object, anchor.ToDto(), row, () => Task.FromResult<IndexSnapshot?>(index));
		Assert.Equal("More like this", request.Title);
		var grid = await Opened(request, client.Object);

		Assert.Equal(MoreLikeThis.Most, grid.Items.Count);
		Assert.Equal(row, grid.Items.Take(12)); // the row's cards first, as they were
		Assert.All(grid.Items.Skip(12), x => Assert.StartsWith("server: Villeneuve", x.Dto.Name)); // the server's records, fresh
		Assert.Equal(88, Assert.Single(asked).Count); // one ask for the cards past the row
	}

	[Fact]
	public async Task MoreLikeThissSeeAll_OnSilo_LeavesOutSilosOwnNotInterestedMarks_AndOneMarkedOnTheGridDoesntComeBackOnBack()
	{
		// 1.13's known issues (BH-113): the index's alike titles left out only the index's marks, not the ones Silo's cards carry; and Back
		// made the grid again from its request, with the title just marked Not interested on it
		var (index, anchor, films) = Library(150);
		var marked = films.Take(5).Select(x => x.Id).ToHashSet(); // the five most alike: Silo's cards say so, the index doesn't know
		var client = new Mock<IJellyfinClient>();
		client.As<ISiloShelves>().Setup(x => x.MarkedNotInterested(It.IsAny<Guid>())).Returns((Guid id) => marked.Contains(id));
		client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null);
		var row = films.Skip(5).Take(12).Select(x => BaseItemViewModel.FromDto(x.ToDto())).ToList();

		var request = MoreLikeThis.SeeAllRequest(client.Object, anchor.ToDto(), row, () => Task.FromResult<IndexSnapshot?>(index));
		var grid = await Opened(request, client.Object);
		Assert.Equal(MoreLikeThis.Most, grid.Items.Count); // still a hundred: others in their place
		Assert.DoesNotContain(grid.Items, x => marked.Contains(x.Dto.Id!.Value));

		marked.Add(films[5].Id); // the row's first card, marked on the grid
		await grid.OnNavigatedFrom();
		var back = await Opened(request, client.Object); // Back: the page made again, with the same request (its rest kept)
		Assert.Equal(MoreLikeThis.Most - 1, back.Items.Count);
		Assert.DoesNotContain(back.Items, x => marked.Contains(x.Dto.Id!.Value));
	}

	[Fact]
	public async Task MoreLikeThissSeeAll_TheServerDoesntAnswer_TheIndexsOwnCards()
	{
		var (index, anchor, films) = Library(20);
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null);

		var grid = await Opened(MoreLikeThis.SeeAllRequest(client.Object, anchor.ToDto(), [BaseItemViewModel.FromDto(films[0].ToDto())],
			() => Task.FromResult<IndexSnapshot?>(index)), client.Object);

		Assert.Equal(20, grid.Items.Count);
		Assert.All(grid.Items, x => Assert.StartsWith("Villeneuve", x.Dto.Name));
	}

	[Fact]
	public async Task MoreLikeThissSeeAll_WithNoIndexOnThisPC_ShowsTheRow_AndAsksTheServerNothing()
	{
		var (_, anchor, films) = Library(20);
		var client = new Mock<IJellyfinClient>(MockBehavior.Strict);
		var row = films.Take(12).Select(x => BaseItemViewModel.FromDto(x.ToDto())).ToList();

		var grid = await Opened(MoreLikeThis.SeeAllRequest(client.Object, anchor.ToDto(), row, () => Task.FromResult<IndexSnapshot?>(null)), client.Object);

		Assert.Equal(row, grid.Items);
	}
}
