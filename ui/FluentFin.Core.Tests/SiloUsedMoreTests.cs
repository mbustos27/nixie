using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (silo2): more of Silo's own features on a native Silo sign-in (briefs\qol-pass-2026-12-07.md, section 5). Silo's rows on Home (#2,
/// #7), the profile's Home layout (#18), Not interested from the card's own mark (#1), the watch history and its Remove (#14), a show's audio kept
/// on Silo through the bridge (#3), the household's title standings and a limited profile's words (#13). Silo's answers are shaped as the
/// OpenAPI's; S1's session and S2's mappers are stood in for by <see cref="FakeHomeSession"/>. None of it on a Jellyfin server.
/// </summary>
[Collection(WatchlistsSerial.Name)]
public sealed class SiloUsedMoreTests : IDisposable
{
	static SiloUsedMoreTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly FakeHomeSession _silo = new();
	private readonly SiloNotInterestedMarks _marks = new();
	private readonly SiloClient _client;
	private readonly List<string> _said = [];

	public SiloUsedMoreTests()
	{
		_client = new SiloClient(new CoreListLogger<SiloClient>())
		{
			HomeSessionForTests = _silo, NotInterestedMarksForTests = _marks,
			ProfileLimitsForTests = _ => Task.FromResult<SiloProfileLimits?>(SiloProfileLimits.None),
		};
		ItemUserData.Refused += Said;
	}

	public void Dispose()
	{
		ItemUserData.Refused -= Said;
		Watchlists.App = null;
	}

	private void Said(object? sender, string text)
	{
		lock (_said)
		{
			_said.Add(text);
		}
	}

	private static Guid ItemId(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	private static Dictionary<string, object?> Card(string contentId, string title, string type = "movie", bool notInterested = false) => new()
	{
		["content_id"] = contentId, ["play_content_id"] = contentId, ["type"] = type, ["title"] = title, ["genres"] = Array.Empty<string>(),
		["user_state"] = new Dictionary<string, object?> { ["played"] = false, ["is_favorite"] = false, ["in_watchlist"] = false, ["not_interested"] = notInterested },
	};

	private static string Page(object? next, params Dictionary<string, object?>[] cards) => JsonSerializer.Serialize(new Dictionary<string, object?>
	{
		["items"] = cards,
		["page"] = next is null ? new Dictionary<string, object?> { ["has_more"] = false } : new Dictionary<string, object?> { ["has_more"] = true, ["next_cursor"] = next },
	});

	private static BaseItemDto Movie(string contentId, string name = "Heat", BaseItemDto_Type type = BaseItemDto_Type.Movie) =>
		new() { Id = ItemId(contentId), Name = name, Type = type };

	private void Answers(Dictionary<string, FakeHomeSession.Reply> byPath) =>
		_silo.Answer = (method, path, _) => byPath.TryGetValue($"{method.Method} {path}", out var reply) ? reply : new(404, "{}");

	// ---- #2, #7: Silo's rows ----

	[Fact]
	public async Task EachRow_IsOnePageOfSilosList_EachTitleOnce_LessNotInterested_AndWhatNixieCantShow()
	{
		Answers(new()
		{
			["GET /api/v2/recommendations/popular?limit=50&image_size=medium&backdrop_width=1920"] = new(200, Page(null,
				Card("movie-tmdb-949", "Heat"), Card("movie-tmdb-949", "Heat"), Card("movie-tmdb-1", "Marked", notInterested: true),
				Card("series-tvdb-2", "Show", "series"), Card("season-tvdb-3", "A season", "season"))),
			["GET /api/v2/recommendations/watch-tonight?limit=20&image_size=medium&backdrop_width=1920"] = new(200,
				JsonSerializer.Serialize(new { is_cold = true, items = new[] { Card("episode-tvdb-4", "Pilot", "episode") } })),
		});

		var popular = await _client.ReadShelfAsync(SiloShelfKind.Popular);
		Assert.Equal(["Heat", "Show"], popular!.Items.Select(x => x.Name));
		Assert.False(popular.Cold);

		var tonight = await _client.ReadShelfAsync(SiloShelfKind.WatchTonight);
		Assert.Equal(["Pilot"], tonight!.Items.Select(x => x.Name));
		Assert.True(tonight.Cold);

		Assert.Null(await _client.ReadShelfAsync(SiloShelfKind.RecentlyAdded)); // a 404: not read, Home keeps what shows
		Assert.Equal("/api/v2/favorites?limit=50&image_size=medium&backdrop_width=1920", SiloClient.ShelfPath(SiloShelfKind.Favorites));
	}

	[Fact]
	public void TheRowsWords_SaySilo_NeverJellyfinOrYourServer()
	{
		foreach (var kind in Enum.GetValues<SiloShelfKind>())
		{
			var words = SiloShelfWords.Title(kind) + " " + SiloShelfWords.Detail(kind) + " " + SiloShelfWords.Kicker;
			Assert.DoesNotContain("Jellyfin", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
		}

		Assert.Equal("From Silo", SiloShelfWords.Kicker);
		Assert.Equal(["Watch tonight", "Popular", "Recently added", "Your favorites"], Enum.GetValues<SiloShelfKind>().Select(SiloShelfWords.Title));
	}

	// ---- #18: the profile's Home layout ----

	private static string Sections(params object[] sections) => JsonSerializer.Serialize(new { items = sections });

	private static object Section(string type, int position, bool hidden = false, string? scope = null) =>
		new { id = type + position, section_type = type, title = type, position, hidden, config = scope is null ? null : new { media_scope = scope } };

	[Fact]
	public void TheLayout_HidesARowOnlyWhenEverySectionOfItIsHidden_AndOrdersByPosition()
	{
		using var doc = JsonDocument.Parse(Sections(
			Section("recently_added", 3, scope: "movie"), Section("recently_added", 4, hidden: true, scope: "series"),
			Section("continue_watching", 1), Section("trending_on_server", 2), Section("watchlist", 5, hidden: true), Section("favorites", 0)));
		var layout = SiloHomeLayout.Of(doc.RootElement);

		Assert.Equal(["favorites", "continue_watching", "trending_on_server", "recently_added", "recently_added", "watchlist"], layout.Sections.Select(x => x.Type));
		Assert.True(layout.Hides(HomeRowKey.Watchlist));
		Assert.True(layout.Hides(HomeRowKey.NewShows)); // the series one hidden
		Assert.False(layout.Hides(HomeRowKey.NewMovies));
		Assert.False(layout.Hides(HomeRowKey.RecentlyAdded)); // one of its two shows
		Assert.False(layout.Hides(HomeRowKey.WatchTonight)); // no section for it: Nixie's own place
		Assert.Equal(2, layout.PositionOf(HomeRowKey.Popular));

		// Silo's rows, in the profile's order; Favorites only where it has a section
		// (Watch tonight has no section: it keeps its place, first, before the first row the profile placed)
		Assert.Equal([SiloShelfKind.WatchTonight, SiloShelfKind.Favorites, SiloShelfKind.Popular, SiloShelfKind.RecentlyAdded], SiloShelves.Shown(layout));
		Assert.Equal([SiloShelfKind.WatchTonight, SiloShelfKind.Popular, SiloShelfKind.RecentlyAdded], SiloShelves.Shown(SiloHomeLayout.None));

		// every row of Home: the hidden go, the placed sort, an unplaced one follows the row before it
		Assert.Equal([HomeRowKey.Favorites, HomeRowKey.ContinueWatching, HomeRowKey.NextUp, HomeRowKey.Popular, HomeRowKey.NewMovies],
			layout.Order([HomeRowKey.ContinueWatching, HomeRowKey.NextUp, HomeRowKey.Watchlist, HomeRowKey.NewMovies, HomeRowKey.NewShows, HomeRowKey.Popular, HomeRowKey.Favorites]));
	}

	[Fact]
	public async Task TheLayoutRead_IsOptional_A404IsNone_AFailureIsNull()
	{
		Answers(new() { ["GET /api/v2/profile/sections/settings?scope=home"] = new(200, Sections(Section("watchlist", 0, hidden: true))) });
		Assert.True((await _client.ReadHomeLayoutAsync())!.Hides(HomeRowKey.Watchlist));

		Answers([]);
		Assert.Same(SiloHomeLayout.None, await _client.ReadHomeLayoutAsync());

		Answers(new() { ["GET /api/v2/profile/sections/settings?scope=home"] = new(500, "{}") });
		Assert.Null(await _client.ReadHomeLayoutAsync());
	}

	// ---- Home: the rows shown, saved, hidden ----

	private sealed class HomeRig : IDisposable
	{
		public readonly Mock<IJellyfinClient> Client = new();
		public readonly Mock<ISiloShelves> Shelves;
		public readonly HashSet<Guid> Marked = [];
		private readonly Subject<IOutboundWebSocketMessage> _socket = new();
		public readonly string Folder = Path.Combine(Path.GetTempPath(), "nixie-silo2-home-" + Guid.NewGuid().ToString("N"));
		public readonly HomeCache Cache;
		public readonly ManualClock Clock = new();

		public HomeRig(bool silo = true)
		{
			Cache = new HomeCache(Folder, _socket, new CoreListLogger<HomeCache>(), Clock);
			Client.SetupGet(x => x.BaseUrl).Returns("https://silo.example");
			Client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000113"));
			Client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
			Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
			Client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
			Shelves = silo ? Client.As<ISiloShelves>() : new Mock<ISiloShelves>();
			Shelves.Setup(x => x.MarkedNotInterested(It.IsAny<Guid>())).Returns((Guid id) => Marked.Contains(id));
			Layout(SiloHomeLayout.None);
		}

		public void Layout(SiloHomeLayout? layout) => Shelves.Setup(x => x.ReadHomeLayoutAsync(It.IsAny<CancellationToken>())).ReturnsAsync(layout);

		public void Row(SiloShelfKind kind, params BaseItemDto[] items) =>
			Shelves.Setup(x => x.ReadShelfAsync(kind, It.IsAny<CancellationToken>())).ReturnsAsync(items.Length == 0 ? null : new SiloShelf(kind, items));

		// every Home made: navigated from when the test ends, so none is left listening to the app's streams (the review's Major 2:
		// two listeners left on one Home walked its watchlist row on two threads and crashed the test host)
		private readonly List<HomeViewModel> _homes = [];

		public async Task<HomeViewModel> Home()
		{
			var home = new HomeViewModel(Client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), Client.Object, Mock.Of<INavigationViewServiceCore>(),
				Mock.Of<Settings.ISettings>()), Cache, Mock.Of<ILocalSettingsService>(), new ManualClock());
			await home.OnNavigatedTo(null!);
			_homes.Add(home);
			return home;
		}

		public void Dispose()
		{
			foreach (var home in _homes)
			{
				home.OnNavigatedFrom().GetAwaiter().GetResult();
			}

			Cache.Dispose();
			TestFolder.Delete(Folder);
		}
	}

	private static SiloHomeLayout LayoutOf(params object[] sections)
	{
		using var doc = JsonDocument.Parse(Sections(sections));
		return SiloHomeLayout.Of(doc.RootElement);
	}

	private static BaseItemDto Episode(string contentId, string seriesContentId, string name = "Ep") =>
		new() { Id = ItemId(contentId), Name = name, Type = BaseItemDto_Type.Episode, SeriesId = ItemId(seriesContentId) };

	[Fact]
	public async Task Home_WatchTonight_HasEachShowOnce_AndLeavesTheShowsTheHeroUpNextAndContinueHold()
	{
		using var rig = new HomeRig();
		rig.Client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Episode("episode-tvdb-1", "series-tvdb-1", "Up next")] });
		rig.Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Episode("episode-tvdb-9", "series-tvdb-9", "Resumed")] });
		rig.Row(SiloShelfKind.WatchTonight, Episode("episode-tvdb-11", "series-tvdb-1"), Episode("episode-tvdb-21", "series-tvdb-2"), Episode("episode-tvdb-22", "series-tvdb-2"),
			Episode("episode-tvdb-91", "series-tvdb-9"), Movie("movie-tmdb-5", "Ronin"), Episode("episode-tvdb-31", "series-tvdb-3"));

		var home = await rig.Home();

		var tonight = home.SiloRows.Single(x => x.Kind == SiloShelfKind.WatchTonight).Items.Select(x => x.Dto);
		Assert.Equal([ItemId("episode-tvdb-21"), ItemId("movie-tmdb-5"), ItemId("episode-tvdb-31")], tonight.Select(x => x.Id!.Value)); // not the Up next or Continue show; Show 2 once
	}

	[Fact]
	public async Task Home_WatchTonight_IsGone_WhenTheHeroAndUpNextHoldEveryShowInIt()
	{
		using var rig = new HomeRig();
		rig.Client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Episode("episode-tvdb-1", "series-tvdb-1")] });
		rig.Row(SiloShelfKind.WatchTonight, Episode("episode-tvdb-11", "series-tvdb-1"), Episode("episode-tvdb-12", "series-tvdb-1"));

		var home = await rig.Home();

		Assert.Empty(home.SiloRows);
	}

	[Fact]
	public async Task Cards_AreOnePerShow_TheFirstCardInSilosOrder()
	{
		Dictionary<string, object?> episode(string id, string series, string title)
		{
			var c = Card(id, title, "episode");
			c["series_id"] = series;
			return c;
		}

		Answers(new()
		{
			["GET /api/v2/recommendations/watch-tonight?limit=20&image_size=medium&backdrop_width=1920"] = new(200, Page(null,
				episode("episode-tvdb-11", "series-tvdb-1", "S1 first"), episode("episode-tvdb-12", "series-tvdb-1", "S1 later"), Card("movie-tmdb-5", "Ronin"),
				episode("episode-tvdb-21", "series-tvdb-2", "S2 first"), Card("series-tvdb-2", "Show 2", "series"), Card("series-tvdb-1", "Show 1", "series"))),
		});

		var tonight = await _client.ReadShelfAsync(SiloShelfKind.WatchTonight);

		Assert.Equal(["S1 first", "Ronin", "S2 first"], tonight!.Items.Select(x => x.Name));
	}

	[Fact]
	public async Task Home_ShowsSilosRows_InTheProfilesOrder_WithTheirWords_AndSeeAllHasTheWholeList()
	{
		using var rig = new HomeRig();
		rig.Layout(LayoutOf(Section("recently_added", 0), Section("trending_on_server", 1)));
		var many = Enumerable.Range(1, 30).Select(i => Movie($"movie-tmdb-{i}", $"T{i}")).ToArray();
		rig.Row(SiloShelfKind.Popular, many);
		rig.Row(SiloShelfKind.RecentlyAdded, Movie("movie-tmdb-949", "Heat"));
		rig.Row(SiloShelfKind.WatchTonight, Movie("movie-tmdb-8195", "Ronin"));

		var home = await rig.Home();
		// placed: Recently added (0), Popular (1); Watch tonight has no section: after the row before it in Nixie's order (none: first)
		Assert.Equal([SiloShelfKind.WatchTonight, SiloShelfKind.RecentlyAdded, SiloShelfKind.Popular], home.SiloRows.Select(x => x.Kind));
		var popular = home.SiloRows.Single(x => x.Kind == SiloShelfKind.Popular);
		Assert.Equal(HomeViewModel.SiloRowLength, popular.Items.Count);
		Assert.Equal(("Popular", "From Silo", "POPULAR"), (popular.Title, popular.Kicker, popular.SignTitle));
		Assert.Equal(30, home.SiloRowSeeAllRequest(popular).Items.Count);
		rig.Shelves.Verify(x => x.ReadShelfAsync(SiloShelfKind.Favorites, It.IsAny<CancellationToken>()), Times.Never); // no Favorites section
	}

	[Fact]
	public async Task Home_TheSavedPageHasSilosRows_SoTheyPaintAtOnce_AndAFailedReadKeepsThem()
	{
		using var rig = new HomeRig();
		rig.Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Movie("movie-tmdb-1", "Resumed")] });
		rig.Row(SiloShelfKind.WatchTonight, Movie("movie-tmdb-8195", "Ronin"));
		var first = await rig.Home();
		Assert.Equal(["Ronin"], first.SiloRows.Single().Items.Select(x => x.Dto.Name));
		Assert.True(SpinWait.SpinUntil(() => rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result is { Snapshot.SiloRows.Count: 1 }, TimeSpan.FromSeconds(5)),
			"the page wasn't saved with Silo's row");

		// the file has them, for the next run
		using (var nextRun = new HomeCache(rig.Folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), new ManualClock()))
		{
			var saved = (await nextRun.Get("https://silo.example", rig.Client.Object.UserId)).Snapshot!;
			Assert.Equal([SiloShelfKind.WatchTonight], saved.SiloRows.Select(x => x.Kind));
			Assert.Equal(["Ronin"], saved.SiloRows.Single().Items.Select(x => x.Name));
		}

		// Silo down: what shows stays
		rig.Row(SiloShelfKind.WatchTonight);
		rig.Layout(null);
		rig.Clock.Advance(HomeCache.FreshFor * 2);
		var reads = rig.Shelves.Invocations.Count;
		await first.OnNavigatedFrom(); // left, then back, as the app does
		await first.Returned(null!, stale: true);
		Assert.True(rig.Shelves.Invocations.Count > reads, "nothing was read again: this wouldn't test a failed read");
		Assert.Equal(["Ronin"], first.SiloRows.Single().Items.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task Home_TheProfilesHiddenRows_Go_TheWatchlistAndTheNewInRowsOfThatKind()
	{
		using var rig = new HomeRig();
		var (movies, shows) = (new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies },
			new BaseItemDto { Id = Guid.NewGuid(), Name = "Shows", CollectionType = BaseItemDto_CollectionType.Tvshows });
		rig.Client.Setup(x => x.GetUserViews()).ReturnsAsync([movies, shows]);
		rig.Client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>())).ReturnsAsync([Movie("movie-tmdb-5", "New")]);
		var list = rig.Client.As<IWatchlist>();
		list.Setup(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistPart([Movie("movie-tmdb-6", "Listed")], Whole: true));
		rig.Layout(LayoutOf(Section("watchlist", 0, hidden: true), Section("recently_added", 1, hidden: true, scope: "series"), Section("recently_added", 2, scope: "movie")));
		// 1.14: no Recently added list of Silo's (an older Silo): with one, it stands for New films and New shows (the next tests)

		var home = await rig.Home();
		Assert.True(SpinWait.SpinUntil(() => home.RecentItems.Count == 1 && home.RecentItems[0].Items.Count == 1, TimeSpan.FromSeconds(5)));
		Assert.Equal(["New films"], home.RecentItems.Select(x => x.Library.Name)); // New shows hidden on Silo (1.14: D1's rows, a kind each)
		Assert.Single(home.WatchlistItems);
		Assert.False(home.HasWatchlistItems, "the watchlist row shows though the profile hid it");
		Assert.True(home.SiloHides(HomeRowKey.Watchlist));
		Assert.Empty(home.SiloRows);

		// shown again on Silo: back at the next read, in the same Home
		rig.Layout(SiloHomeLayout.None);
		rig.Clock.Advance(HomeCache.FreshFor * 2);
		await home.OnNavigatedFrom(); // left, then back, as the app does
		await home.Returned(null!, stale: true);
		Assert.True(SpinWait.SpinUntil(() => home.RecentItems.Count == 2 && home.HasWatchlistItems, TimeSpan.FromSeconds(5)), "the rows didn't come back");
		Assert.Equal(["New films", "New shows"], home.RecentItems.Select(x => x.Library.Name));
	}

	// ---- 1.14 (D1 with silo2; the review of D1, Minor 5): on Silo the profile's order wins, and Silo's rows join Home's budget ----

	[Fact]
	public void D1OnSilo_TheLeadRowLeads_OnlyWhereTheProfilePlacesNoRowUnderItBeforeIt_AndNotWhereItHidIt()
	{
		Assert.True(HomeViewModel.LeadsOnSilo(SiloHomeLayout.None, [HomeRowKey.Watchlist, HomeRowKey.NewMovies])); // Jellyfin: D1's place
		var after = LayoutOf(Section("recently_added", 0, scope: "movie"), Section("because_you_watched", 1));
		Assert.False(HomeViewModel.LeadsOnSilo(after, [HomeRowKey.Watchlist, HomeRowKey.NewMovies, HomeRowKey.NewShows]));
		Assert.True(HomeViewModel.LeadsOnSilo(after, [HomeRowKey.Watchlist])); // no section for the watchlist: it follows the row before it
		Assert.True(HomeViewModel.LeadsOnSilo(LayoutOf(Section("because_you_watched", 0), Section("trending_on_server", 1)), [HomeRowKey.Popular, HomeRowKey.NewMovies]));
		Assert.False(HomeViewModel.LeadsOnSilo(LayoutOf(Section("trending_on_server", 0), Section("because_you_watched", 1)), [HomeRowKey.Popular]));
		Assert.False(HomeViewModel.LeadsOnSilo(LayoutOf(Section("because_you_watched", 0, hidden: true), Section("trending_on_server", 1)), [HomeRowKey.Popular]));
		Assert.True(HomeViewModel.LeadsOnSilo(LayoutOf(Section("trending_on_server", 0)), [HomeRowKey.Popular])); // none of it: D1's place, first
	}

	[Fact]
	public void D1OnSilo_SilosRowsTakePlacesOfHomesBudget_ThePersonalRowKeepsItsOwn()
	{
		static LineupPick Pick(LineupSlot slot, string id, SmartCollectionKind kind = SmartCollectionKind.Keyword) =>
			new(new SmartCollection(id, kind, id, "", false, [Guid.NewGuid()]), slot, 0.5);
		var counts = new Dictionary<LineupSlot, LineupSlotCount>();
		var lineup = new Lineup([Pick(LineupSlot.MoreLike, "like:1"), Pick(LineupSlot.Trending, "trending:week", SmartCollectionKind.Trending), Pick(LineupSlot.Theme, "keyword:a")], counts, DateTimeOffset.UnixEpoch);
		Assert.Equal(["like:1", "trending:week"], lineup.ForHome(2).Select(x => x.Id)); // Jellyfin: the budget is the lineup's
		Assert.Equal(["like:1"], lineup.ForHome(2, taken: 1).Select(x => x.Id));
		Assert.Equal(["like:1"], lineup.ForHome(2, taken: 4).Select(x => x.Id)); // the personal row keeps its place
		Assert.Equal(["like:1", "trending:week"], lineup.ForHome(3, taken: 1).Select(x => x.Id));
		Assert.Empty(lineup.ForHome(0, taken: 2)); // Settings' none is none

		var guest = new Lineup([Pick(LineupSlot.Trending, "trending:week", SmartCollectionKind.Trending), Pick(LineupSlot.Theme, "keyword:a")], counts, DateTimeOffset.UnixEpoch);
		Assert.Empty(guest.ForHome(2, taken: 2)); // nothing watched yet: Silo's rows take every place
		Assert.Equal(["trending:week"], guest.ForHome(2, taken: 1).Select(x => x.Id));
		Assert.Equal(["trending:week"], HomeViewModel.PickNixieRows(guest, [], new HashSet<NixieHomeRow>(), new HashSet<SmartCollectionKind>(), 2, taken: 1).Select(x => x.Id));
	}

	[Fact]
	public async Task D1OnSilo_TheNewRowsComeInTheProfilesOrder_SilosRowsAreRowsUnderTheLead_AndTheLayoutIsSavedWithThePage()
	{
		using var rig = new HomeRig();
		var (movies, shows) = (new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies },
			new BaseItemDto { Id = Guid.NewGuid(), Name = "Shows", CollectionType = BaseItemDto_CollectionType.Tvshows });
		rig.Client.Setup(x => x.GetUserViews()).ReturnsAsync([movies, shows]);
		rig.Client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>())).ReturnsAsync([Movie("movie-tmdb-5", "New")]);
		rig.Layout(LayoutOf(Section("recently_added", 0, scope: "series"), Section("recently_added", 1, scope: "movie"), Section("because_you_watched", 2)));
		rig.Row(SiloShelfKind.WatchTonight, Movie("movie-tmdb-8195", "Ronin"));

		var home = await rig.Home();
		Assert.True(SpinWait.SpinUntil(() => home.RecentItems.Count == 2 && home.RecentItems.All(x => x.Items.Count == 1), TimeSpan.FromSeconds(5)));
		Assert.Equal(["New shows", "New films"], home.RecentItems.Select(x => x.Library.Name)); // the profile's order (D1's own: films first)
		Assert.True(SpinWait.SpinUntil(() => rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result is { Snapshot.SiloSections.Count: 3 }, TimeSpan.FromSeconds(5)),
			"the page wasn't saved with the profile's layout");

		// the next run: the saved page is placed by the saved layout at once, before (and without) a read of it
		using (var nextRun = new HomeCache(rig.Folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), new ManualClock()))
		{
			var saved = (await nextRun.Get("https://silo.example", rig.Client.Object.UserId)).Snapshot!;
			Assert.Equal(["recently_added", "recently_added", "because_you_watched"], saved.SiloSections.Select(x => x.Type));
			Assert.Equal(["series", "movie", null], saved.SiloSections.Select(x => x.MediaScope));
		}

		rig.Layout(null); // Silo doesn't answer
		var next = await rig.Home();
		Assert.Equal(3, next.SiloLayout.Sections.Count);
		Assert.False(HomeViewModel.LeadsOnSilo(next.SiloLayout, [HomeRowKey.WatchTonight, HomeRowKey.NewMovies, HomeRowKey.NewShows]));

		// Silo's rows alone are rows under the lead's place (a lead row put in while Home shows them would push them down)
		using var bare = new HomeRig();
		bare.Row(SiloShelfKind.WatchTonight, Movie("movie-tmdb-8195", "Ronin"));
		var silo = await bare.Home();
		Assert.Single(silo.SiloRows);
		Assert.Empty(silo.RecentItems);
		Assert.True(silo.RowsShownUnderLead, "Silo's rows weren't counted under the lead's place");
	}

	[Fact]
	public async Task D1OnSilo_SilosRecentlyAddedRowOnHome_StandsForNewFilmsAndNewShows_AndWithoutItTheyShow()
	{
		// 1.14 (the coordinator's decision): the profile's sections win: Silo's Recently added is its recently_added sections, so New films
		// and New shows (the same sections) don't show beside it as duplicates; an older Silo with no such list shows them as on Jellyfin
		using var rig = new HomeRig();
		var (movies, shows) = (new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies },
			new BaseItemDto { Id = Guid.NewGuid(), Name = "Shows", CollectionType = BaseItemDto_CollectionType.Tvshows });
		rig.Client.Setup(x => x.GetUserViews()).ReturnsAsync([movies, shows]);
		rig.Client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>())).ReturnsAsync([Movie("movie-tmdb-5", "New")]);
		rig.Row(SiloShelfKind.RecentlyAdded, Movie("movie-tmdb-7", "Added"));

		var home = await rig.Home();
		Assert.True(SpinWait.SpinUntil(() => rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result is { Snapshot.SiloRows.Count: 1 }, TimeSpan.FromSeconds(5)),
			"the page wasn't saved");
		rig.Client.Verify(x => x.GetUserViews(), Times.AtLeastOnce()); // the New rows were made, and left out
		Assert.Equal([SiloShelfKind.RecentlyAdded], home.SiloRows.Select(x => x.Kind));
		Assert.Empty(home.RecentItems);
		Assert.Empty(rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result!.Snapshot!.Rows);

		// Silo's list empty since (or an older Silo): New films and New shows come back, in the same Home
		rig.Shelves.Setup(x => x.ReadShelfAsync(SiloShelfKind.RecentlyAdded, It.IsAny<CancellationToken>())).ReturnsAsync(new SiloShelf(SiloShelfKind.RecentlyAdded, []));
		rig.Clock.Advance(HomeCache.FreshFor * 2);
		await home.OnNavigatedFrom(); // left, then back, as the app does
		await home.Returned(null!, stale: true);
		Assert.True(SpinWait.SpinUntil(() => home.RecentItems.Count == 2 && home.RecentItems.All(x => x.Items.Count == 1), TimeSpan.FromSeconds(5)), "the New rows didn't come back");
		Assert.Empty(home.SiloRows);
		Assert.Equal(["New films", "New shows"], home.RecentItems.Select(x => x.Library.Name));
	}

	[Fact]
	public async Task Home_ATitleInTwoOfSilosRows_IsShownInTheFirstOnly()
	{
		using var rig = new HomeRig();
		var (heat, ronin, tin) = (Movie("movie-tmdb-949", "Heat"), Movie("movie-tmdb-8195", "Ronin"), Movie("movie-tmdb-1", "Tin Cup"));
		rig.Row(SiloShelfKind.Popular, heat, ronin);
		rig.Row(SiloShelfKind.WatchTonight, heat, tin);
		var home = await rig.Home();

		var shown = home.SiloRows.SelectMany(x => x.Items).Select(x => x.Dto.Name).ToList();
		Assert.Equal(["Heat", "Ronin", "Tin Cup"], shown.Order());
	}

	[Fact]
	public async Task Home_AShowIsOneCard_AndInOneRow_AcrossSilosRowsAndANixieRow()
	{
		// 1.15.1 (a show is one card) with 1.16 (a title is in one row of Home): two episodes of one show in Favorites (kept whole, one card),
		// and the same show's series in a Nixie row (it leaves that row, which takes its next title)
		using var rig = new HomeRig();
		rig.Layout(LayoutOf(Section("favorites", 5)));
		var show = Movie("series-tvdb-7", "The Show", BaseItemDto_Type.Series);
		rig.Row(SiloShelfKind.Favorites, Episode("episode-tvdb-71", "series-tvdb-7"), Episode("episode-tvdb-72", "series-tvdb-7"), Movie("movie-tmdb-1", "F2"));
		var others = Enumerable.Range(1, 6).Select(i => Movie($"movie-tmdb-{300 + i}", $"N{i}")).ToList();
		var all = others.Prepend(show).ToList();
		rig.Client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((IReadOnlyList<Guid> ids, CancellationToken _) => [.. ids.Select(id => all.First(a => a.Id == id))]);
		var home = await rig.Home();

		Assert.Equal(["Ep", "F2"], home.SiloRows.Single(x => x.Kind == SiloShelfKind.Favorites).Items.Select(x => x.Dto.Name == "F2" ? "F2" : "Ep")); // one card for the show
		Assert.Equal(2, home.SiloRows.Single(x => x.Kind == SiloShelfKind.Favorites).Items.Count);

		var row = new NixieHomeRowViewModel(new SmartCollection("c", SmartCollectionKind.GenreMix, "Dramas", "why", false, [.. all.Select(x => x.Id!.Value)]))
		{
			Items = [.. all.Select(BaseItemViewModel.FromDto)],
		};
		home.NixieRows.Clear();
		home.NixieRows.Add(row);
		await home.LeaveSilosTitles();

		Assert.DoesNotContain(row.Items, x => x.Dto.Id == show.Id); // the show is Favorites' already
		Assert.Equal(["N1", "N2", "N3", "N4", "N5", "N6"], row.Items.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task Home_TheProfilesFavorites_KeepAllTheirs_EvenWhenWatchTonightHasThemToo()
	{
		// review M2: five favorites, all in Watch tonight (above it): the Favorites row went, or shrank to one card
		using var rig = new HomeRig();
		rig.Layout(LayoutOf(Section("favorites", 5), Section("trending_on_server", 6)));
		var five = Enumerable.Range(1, 5).Select(i => Movie($"movie-tmdb-{i}", $"F{i}")).ToArray();
		rig.Row(SiloShelfKind.WatchTonight, five);
		rig.Row(SiloShelfKind.Favorites, five);
		rig.Row(SiloShelfKind.Popular, [.. five, Movie("movie-tmdb-99", "Other")]);
		var home = await rig.Home();

		var favorites = home.SiloRows.Single(x => x.Kind == SiloShelfKind.Favorites);
		Assert.Equal(["F1", "F2", "F3", "F4", "F5"], favorites.Items.Select(x => x.Dto.Name));
		Assert.Equal(["F1", "F2", "F3", "F4", "F5"], home.SiloRows.Single(x => x.Kind == SiloShelfKind.WatchTonight).Items.Select(x => x.Dto.Name));
		Assert.Equal(["Other"], home.SiloRows.Single(x => x.Kind == SiloShelfKind.Popular).Items.Select(x => x.Dto.Name)); // the rows that aren't the profile's own still don't repeat
	}

	[Fact]
	public async Task Home_NixieRowsMadeBeforeSilosRows_AreRefilled_NotShrunk_AndTakeATitleBackWhenSiloLetsGo()
	{
		// review M3: the rows read in the other order showed 20 cards; this order trimmed them to 15 and never refilled
		using var rig = new HomeRig();
		var silos = Enumerable.Range(1, 5).Select(i => Movie($"movie-tmdb-{i}", $"S{i}")).ToArray();
		rig.Row(SiloShelfKind.Popular, silos);
		var all = silos.Concat(Enumerable.Range(1, 25).Select(i => Movie($"movie-tmdb-{100 + i}", $"N{i}"))).ToList();
		rig.Client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((IReadOnlyList<Guid> ids, CancellationToken _) => [.. ids.Select(id => all.First(a => a.Id == id))]);
		var home = await rig.Home();
		var collection = new SmartCollection("c", SmartCollectionKind.GenreMix, "Thrillers", "why", false, [.. all.Select(x => x.Id!.Value)]);
		var row = new NixieHomeRowViewModel(collection) { Items = [.. all.Take(HomeViewModel.NixieRowLength).Select(BaseItemViewModel.FromDto)] }; // made first: Silo's five among its 20
		home.NixieRows.Clear();
		home.NixieRows.Add(row);

		await home.LeaveSilosTitles();

		Assert.Single(home.NixieRows);
		Assert.Equal(HomeViewModel.NixieRowLength, row.Items.Count);
		Assert.DoesNotContain(row.Items, x => x.Dto.Name!.StartsWith('S'));
		Assert.Equal("N1", row.Items[0].Dto.Name);

		// Silo's row lets go of S1 (finished since): the Nixie row takes it back, in its place
		home.SiloRows.Single().Items.RemoveAt(0);
		await home.LeaveSilosTitles();

		Assert.Equal(HomeViewModel.NixieRowLength, row.Items.Count);
		Assert.Equal("S1", row.Items[0].Dto.Name);
	}

	[Fact]
	public async Task Home_ANixieRowWithTooFewLeft_Goes_AndOneWhoseTitlesCouldNotBeReadStays()
	{
		using var rig = new HomeRig();
		var silos = Enumerable.Range(1, 5).Select(i => Movie($"movie-tmdb-{i}", $"S{i}")).ToArray();
		rig.Row(SiloShelfKind.Popular, silos);
		var home = await rig.Home();
		var theirs = new SmartCollection("c", SmartCollectionKind.GenreMix, "Same five", "why", false, [.. silos.Select(x => x.Id!.Value)]);
		home.NixieRows.Clear();
		home.NixieRows.Add(new NixieHomeRowViewModel(theirs) { Items = [.. silos.Select(BaseItemViewModel.FromDto)] });

		await home.LeaveSilosTitles();
		Assert.Empty(home.NixieRows);

		var more = new SmartCollection("d", SmartCollectionKind.GenreMix, "More", "why", false, [.. silos.Select(x => x.Id!.Value), .. Enumerable.Range(1, 6).Select(i => ItemId($"movie-tmdb-{200 + i}"))]);
		var kept = new NixieHomeRowViewModel(more) { Items = [.. silos.Take(3).Select(BaseItemViewModel.FromDto)] };
		home.NixieRows.Add(kept);
		rig.Client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync((List<BaseItemDto>?)null); // the server doesn't answer

		await home.LeaveSilosTitles();

		Assert.Single(home.NixieRows);
		Assert.Equal(3, kept.Items.Count); // nothing is cut for a read that failed
	}

	[Fact]
	public async Task Home_ATitleMarkedNotInterested_LeavesSilosRowsAtOnce_AndAnEmptyRowGoes()
	{
		using var rig = new HomeRig();
		var (heat, ronin) = (Movie("movie-tmdb-949", "Heat"), Movie("movie-tmdb-8195", "Ronin"));
		rig.Row(SiloShelfKind.Popular, ronin); // 1.16: a title is in one row, so the two share none
		rig.Row(SiloShelfKind.WatchTonight, heat);
		var home = await rig.Home();
		Assert.Equal(2, home.SiloRows.Count);

		rig.Marked.Add(heat.Id!.Value);
		_client.NotInterestedHeard(heat.Id!.Value, true); // a mark Silo took (any sign-in's client raises the app's stream)
		Assert.True(SpinWait.SpinUntil(() => home.SiloRows.Count == 1, TimeSpan.FromSeconds(5)), "the card stayed");
		Assert.Equal(["Ronin"], home.SiloRows.Single().Items.Select(x => x.Dto.Name));
		Assert.Equal(["Ronin"], home.SiloRowSeeAllRequest(home.SiloRows.Single()).Items.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task Home_ATitleMarkedNotInterestedOnASilosRowsSeeAll_DoesntComeBackOnBack()
	{
		// 1.13's known issue (BH-113): the grid made again from its request (Back) showed the title marked Not interested on it
		using var rig = new HomeRig();
		var (heat, ronin) = (Movie("movie-tmdb-949", "Heat"), Movie("movie-tmdb-8195", "Ronin"));
		rig.Row(SiloShelfKind.Popular, heat, ronin);
		var home = await rig.Home();
		var request = home.SiloRowSeeAllRequest(home.SiloRows.Single()); // the back stack keeps the request the grid opened with
		var grid = new ItemGridViewModel(rig.Client.Object);
		await grid.OnNavigatedTo(request);
		Assert.Equal(["Heat", "Ronin"], grid.Items.Select(x => x.Dto.Name));

		rig.Marked.Add(heat.Id!.Value); // Heat marked Not interested on the grid's card, then its page opened
		await grid.OnNavigatedFrom();
		var back = new ItemGridViewModel(rig.Client.Object); // Back: the page made again, with the same request
		await back.OnNavigatedTo(request);

		Assert.Equal(["Ronin"], back.Items.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task Home_AWatchlistChange_WhileItsRowChanges_IsHandled_NotStoppedByTheChange()
	{
		using var rig = new HomeRig();
		var list = rig.Client.As<IWatchlist>();
		var (a, b, c) = (Movie("movie-tmdb-1", "A"), Movie("movie-tmdb-2", "B"), Movie("movie-tmdb-3", "C"));
		list.Setup(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistPart([a, b, c], Whole: true));
		var home = await rig.Home();
		Assert.True(SpinWait.SpinUntil(() => home.WatchlistItems.Count == 3, TimeSpan.FromSeconds(5)));

		// the row changes while the change is read (a read again landing): A is off the list, C leaves the row meanwhile
		list.Setup(x => x.OnWatchlist(It.IsAny<Guid>())).Returns((Guid id) =>
		{
			if (home.WatchlistItems.Count == 3)
			{
				home.WatchlistItems.RemoveAt(2);
			}

			return id != a.Id;
		});
		home.WatchlistChanged([a.Id!.Value]);
		Assert.Equal(["B"], home.WatchlistItems.Select(x => x.Dto.Name));
		Assert.True(home.HasWatchlistItems);
	}

	[Fact]
	public async Task Home_OnJellyfin_HasNoSiloRows_AndAsksNothing()
	{
		using var rig = new HomeRig(silo: false);
		var home = await rig.Home();
		Assert.Empty(home.SiloRows);
		Assert.Same(SiloHomeLayout.None, home.SiloLayout);
		rig.Shelves.VerifyNoOtherCalls();
	}

	// ---- #1: Not interested from the card's own mark ----

	private LibraryIndex EmptyIndex(out Mock<IJellyfinClient> client)
	{
		client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns("http://server");
		var folder = Path.Combine(Path.GetTempPath(), "nixie-silo2-index-" + Guid.NewGuid().ToString("N"));
		var cache = new HomeCache(folder, new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), new ManualClock());
		return new LibraryIndex(client.Object, cache, Path.Combine(folder, "LibraryIndex"), new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<LibraryIndex>(), TimeProvider.System);
	}

	[Fact]
	public async Task NotInterested_IsOfferedFromTheCardsOwnMark_BeforeTheIndex_OnceTheProfileMayMark()
	{
		var index = EmptyIndex(out _);
		var menu = new SiloNotInterested(null!, index, NullLogger<SiloNotInterested>.Instance) { Native = () => _client, WriteWait = TimeSpan.FromSeconds(5) };
		var heat = Movie("movie-tmdb-949");
		Assert.Null(menu.StateOf(heat.Id, heat.Type)); // the capability not read yet: not offered

		Answers(new()
		{
			["GET /api/v2/capabilities/not-interested"] = new(200, """{"state":"available","allowed":true,"revision":"1"}"""),
			["PUT /api/v2/not-interested/movie-tmdb-949"] = new(204),
			["DELETE /api/v2/not-interested/movie-tmdb-949"] = new(204),
		});
		await _client.KnowNotInterestedAsync();
		Assert.False(menu.StateOf(heat.Id, heat.Type)); // offered, not marked (no card said)
		Assert.Null(menu.StateOf(heat.Id, BaseItemDto_Type.Episode)); // films and shows only

		_marks.Seen(heat.Id!.Value, true); // a card said so
		Assert.True(menu.StateOf(heat.Id, heat.Type));

		var changed = new List<Guid>();
		using var listening = SiloClient.NotInterestedChanged.Subscribe(changed.Add);
		UndoOffer? undo = null;
		EventHandler<UndoOffer> offered = (_, o) => undo = o;
		ItemUserData.UndoOffered += offered;
		try
		{
			_marks.Seen(heat.Id!.Value, false);
			Assert.True(await menu.SetAsync(heat, notInterested: true));
			Assert.Contains("PUT /api/v2/not-interested/movie-tmdb-949", _silo.Paths);
			Assert.True(_marks.Of(heat.Id!.Value));
			Assert.Equal([heat.Id!.Value], changed);
			Assert.NotNull(undo);

			Assert.True(await menu.SetAsync(heat, notInterested: false));
			Assert.Contains("DELETE /api/v2/not-interested/movie-tmdb-949", _silo.Paths);
			Assert.False(_marks.Of(heat.Id!.Value));
		}
		finally
		{
			ItemUserData.UndoOffered -= offered;
		}
	}

	[Fact]
	public async Task NotInterested_AProfileThatMayNotMark_IsNotOffered_AndSilosRefusalIsSaid()
	{
		var menu = new SiloNotInterested(null!, EmptyIndex(out _), NullLogger<SiloNotInterested>.Instance) { Native = () => _client, WriteWait = TimeSpan.FromSeconds(5) };
		var heat = Movie("movie-tmdb-949");
		Answers(new() { ["GET /api/v2/capabilities/not-interested"] = new(200, """{"state":"available","allowed":false,"revision":"1"}""") });
		await _client.KnowNotInterestedAsync();
		Assert.Null(menu.StateOf(heat.Id, heat.Type));

		var other = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = _silo, NotInterestedMarksForTests = _marks };
		Answers(new()
		{
			["GET /api/v2/capabilities/not-interested"] = new(200, """{"state":"available","allowed":true,"revision":"1"}"""),
			["PUT /api/v2/not-interested/movie-tmdb-949"] = new(422, """{"code":"not_markable"}"""),
		});
		await other.KnowNotInterestedAsync();
		var refused = new SiloNotInterested(null!, EmptyIndex(out _), NullLogger<SiloNotInterested>.Instance) { Native = () => other, WriteWait = TimeSpan.FromSeconds(5) };
		Assert.False(await refused.SetAsync(heat, notInterested: true));
		Assert.Contains(_said, x => x.StartsWith("Couldn't mark Heat Not interested", StringComparison.Ordinal) && !x.Contains("Jellyfin", StringComparison.Ordinal));
		Assert.Null(_marks.Of(heat.Id!.Value)); // nothing changed
	}

	// ---- #14: the watch history ----

	private static Dictionary<string, object?> HistoryCard(string contentId, string title, string type, string watched, string at) =>
		new(Card(contentId, title, type)) { ["watch"] = new Dictionary<string, object?> { ["media_item_id"] = watched, ["watched_at"] = at, ["duration_seconds"] = 0, ["completed"] = true } };

	[Fact]
	public async Task History_IsReadInPages_NewestFirst_AndRemoveSendsTheTitleOnce()
	{
		Answers(new()
		{
			["GET /api/v2/history?limit=100&image_size=medium&backdrop_width=1920"] = new(200, Page("c2",
				HistoryCard("series-tvdb-2", "Show", "series", "episode-tvdb-9", "2026-12-08T20:00:00Z"),
				HistoryCard("movie-tmdb-949", "Heat", "movie", "movie-tmdb-949", "2026-12-07T20:00:00Z"))),
			["GET /api/v2/history?limit=100&image_size=medium&backdrop_width=1920&cursor=c2"] = new(200, Page(null,
				HistoryCard("movie-tmdb-1", "Older", "movie", "movie-tmdb-1", "2026-11-01T20:00:00Z"))),
			["POST /api/v2/history/remove"] = new(204),
		});

		var first = await _client.ReadHistoryAsync(null);
		Assert.Equal(["Show", "Heat"], first!.Entries.Select(x => x.Item.Name));
		Assert.Equal(new DateTimeOffset(2026, 12, 8, 20, 0, 0, TimeSpan.Zero), first.Entries[0].WatchedAt);
		Assert.Equal(ItemId("episode-tvdb-9"), first.Entries[0].Watched);
		Assert.Equal("c2", first.Next);
		var second = await _client.ReadHistoryAsync(first.Next);
		Assert.Equal(["Older"], second!.Entries.Select(x => x.Item.Name));
		Assert.Null(second.Next);

		Assert.True(await _client.RemoveFromHistoryAsync(first.Entries[0].Item));
		var sent = _silo.Sent.Single(x => x.Path == "/api/v2/history/remove");
		Assert.Equal("""{"targets":[{"content_id":"series-tvdb-2","scope":"item"}]}""", sent.Body);
	}

	[Fact]
	public async Task History_ANonRetryableRemove_IsSentOnce_EvenWhenSiloAsksForAPause()
	{
		Answers(new() { ["POST /api/v2/history/remove"] = new(429, "{}", TimeSpan.FromSeconds(1)) });
		Assert.False(await _client.RemoveFromHistoryAsync(Movie("movie-tmdb-949")));
		Assert.Single(_silo.Sent, x => x.Path == "/api/v2/history/remove");
	}

	[Fact]
	public void History_TheWords_AskFirst_SayWhatGoes_AndThatItCantBeUndone()
	{
		var film = SiloHistory.RemovePrompt(Movie("movie-tmdb-949", "Heat"));
		Assert.Equal(("Remove from watch history?", "Remove"), (film.Title, film.ConfirmText));
		Assert.Equal("Heat leaves your watch history on Silo, on every device. This can't be undone.", film.Message);
		var show = SiloHistory.RemovePrompt(Movie("series-tvdb-2", "Show", BaseItemDto_Type.Series));
		Assert.StartsWith("Show and every episode of it leave", show.Message, StringComparison.Ordinal);
		foreach (var words in new[] { SiloHistory.EmptyText, SiloHistory.FailedText, SiloHistory.LoadingText, film.Message, show.Message })
		{
			Assert.DoesNotContain("Jellyfin", words, StringComparison.Ordinal);
			Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
		}
	}

	[Fact]
	public async Task History_ItsGrid_OffersRemoveOnItsCardsOnly_AskedFirst_AndARemovedCardLeaves()
	{
		var history = new Mock<ISiloHistory>();
		var (heat, show) = (Movie("movie-tmdb-949", "Heat"), Movie("series-tvdb-2", "Show", BaseItemDto_Type.Series));
		history.Setup(x => x.ReadHistoryAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new SiloHistoryPage(
			[new SiloHistoryEntry(heat, DateTimeOffset.UnixEpoch, true, heat.Id), new SiloHistoryEntry(show, DateTimeOffset.UnixEpoch, true, null)], null));
		history.Setup(x => x.RemoveFromHistoryAsync(heat, false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
		history.Setup(x => x.RemoveFromHistoryAsync(show, false, It.IsAny<CancellationToken>())).ReturnsAsync(false);

		var gate = new TaskCompletionSource();
		var page = new SiloHistoryPage([new SiloHistoryEntry(heat, DateTimeOffset.UnixEpoch, true, heat.Id), new SiloHistoryEntry(show, DateTimeOffset.UnixEpoch, true, null)], null);
		history.Setup(x => x.ReadHistoryAsync(null, It.IsAny<CancellationToken>())).Returns(async () => { await gate.Task; return page; });
		var grid = new ItemGridViewModel(Mock.Of<IJellyfinClient>());
		await grid.OnNavigatedTo(WatchHistoryGrid.Request(history.Object));
		Assert.Equal(SiloHistory.LoadingText, grid.Note); // while it reads: a line, not a blank page
		gate.SetResult();
		await grid.RestRead;
		Assert.Equal(["Heat", "Show"], grid.Items.Select(x => x.Dto.Name));
		Assert.Null(grid.Note);

		// the menu: its cards only, last of the card's own; asked first
		Assert.Contains(ItemMenu.For(heat, null, includePlay: true, canEditSegments: false, inHistory: WatchHistoryGrid.Of(heat) is not null).SelectMany(x => x),
			x => x.Command == ItemMenuCommand.RemoveFromHistory && x.Text == "Remove from watch history");
		Assert.Null(WatchHistoryGrid.Of(Movie("movie-tmdb-949", "Heat"))); // the same title's card elsewhere
		Assert.DoesNotContain(ItemMenu.For(heat, null, true, false).SelectMany(x => x), x => x.Command == ItemMenuCommand.RemoveFromHistory);
		var ran = 0;
		Assert.False(await ItemMenu.RunAsync(new(ItemMenuCommand.RemoveFromHistory, SiloHistory.RemoveText), heat, _ => Task.FromResult(false), (_, _) => { ran++; return Task.CompletedTask; }));
		Assert.Equal(0, ran); // Cancel: nothing sent

		Assert.True(await WatchHistoryGrid.Of(heat)!.RemoveAsync(heat));
		Assert.Equal(["Show"], grid.Items.Select(x => x.Dto.Name));
		Assert.Contains("Heat is out of your watch history.", _said);
		Assert.Null(WatchHistoryGrid.Of(heat));

		Assert.False(await WatchHistoryGrid.Of(show)!.RemoveAsync(show)); // Silo didn't take it: the card stays, and why is said
		Assert.Equal(["Show"], grid.Items.Select(x => x.Dto.Name));
		Assert.Contains(_said, x => x.StartsWith("Couldn't remove Show from your watch history", StringComparison.Ordinal));
	}

	[Fact]
	public async Task History_ARemovedCard_StaysGone_OnBackToTheGrid()
	{
		// the 1.13 integration: seeall's F5 keeps a grid's rest for Back, so the history read before the removal came back with it
		var history = new Mock<ISiloHistory>();
		var (heat, show) = (Movie("movie-tmdb-949", "Heat"), Movie("series-tvdb-2", "Show", BaseItemDto_Type.Series));
		history.Setup(x => x.ReadHistoryAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new SiloHistoryPage(
			[new SiloHistoryEntry(heat, DateTimeOffset.UnixEpoch, true, heat.Id), new SiloHistoryEntry(show, DateTimeOffset.UnixEpoch, true, null)], null));
		history.Setup(x => x.RemoveFromHistoryAsync(heat, false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
		var request = WatchHistoryGrid.Request(history.Object);
		var grid = new ItemGridViewModel(Mock.Of<IJellyfinClient>());
		await grid.OnNavigatedTo(request);
		await grid.RestRead;
		Assert.True(await WatchHistoryGrid.Of(heat)!.RemoveAsync(heat));

		grid.LeftAt(grid.Items[0], 0); // to Show's page
		await grid.OnNavigatedFrom();
		var back = new ItemGridViewModel(Mock.Of<IJellyfinClient>());
		await back.OnNavigatedTo(request); // Back: the same request, from the back stack
		await back.RestRead;

		Assert.Equal(["Show"], back.Items.Select(x => x.Dto.Name));
		Assert.Null(back.Note);
		history.Verify(x => x.ReadHistoryAsync(null, It.IsAny<CancellationToken>()), Times.Once); // the history kept, not read again
		Assert.NotNull(WatchHistoryGrid.Of(show)); // the card left still offers its removal
	}

	[Fact]
	public void History_IsAPageOfItsOwn_TheTopBarLightsNoSectionOverIt()
	{
		var tabs = TopTabs.Build([], []);
		var home = new TopMark(TopTabs.HomeKey);
		var gridKey = typeof(ItemGridViewModel).FullName!;
		Assert.Null(TopTabs.MarkFor(tabs, gridKey, WatchHistoryGrid.Request(Mock.Of<ISiloHistory>()), home));
		Assert.Equal(home, TopTabs.MarkFor(tabs, gridKey, new ItemGridRequest("Up next", []), home)); // a row's See all keeps Home, as before
	}

	[Fact]
	public async Task History_AnEmptyOrUnreadHistory_SaysSo_InsteadOfABlankPage()
	{
		var history = new Mock<ISiloHistory>();
		history.Setup(x => x.ReadHistoryAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new SiloHistoryPage([], null));
		var grid = new ItemGridViewModel(Mock.Of<IJellyfinClient>());
		await grid.OnNavigatedTo(WatchHistoryGrid.Request(history.Object));
		await grid.RestRead;
		Assert.Equal(SiloHistory.EmptyText, grid.Note);
		Assert.True(grid.HasNote);

		history.Setup(x => x.ReadHistoryAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync((SiloHistoryPage?)null);
		await grid.OnNavigatedTo(WatchHistoryGrid.Request(history.Object));
		await grid.RestRead;
		Assert.Equal(SiloHistory.FailedText, grid.Note);

		// a See all grid (no words given) has no line, as before
		await grid.OnNavigatedTo(new ItemGridRequest("Up next", []));
		Assert.False(grid.HasNote);
	}

	[Fact]
	public async Task History_ReadsAtMostItsPages()
	{
		var history = new Mock<ISiloHistory>();
		var n = 0;
		history.Setup(x => x.ReadHistoryAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() =>
		{
			n++;
			return new SiloHistoryPage([new SiloHistoryEntry(Movie($"movie-tmdb-{n}", $"T{n}"), DateTimeOffset.UnixEpoch, true, null)], "more");
		});
		var grid = new ItemGridViewModel(Mock.Of<IJellyfinClient>());
		await grid.OnNavigatedTo(WatchHistoryGrid.Request(history.Object));
		await grid.RestRead;
		Assert.Equal(WatchHistoryGrid.MostPages, n);
		Assert.Equal(WatchHistoryGrid.MostPages, grid.Items.Count);
	}

	// ---- #3: a show's audio kept on Silo ----

	[Fact]
	public async Task AudioPref_IsReadAndKept_A404IsNone_AndAWriteIsSilosShape()
	{
		var show = ItemId("series-tvdb-2");
		Answers(new()
		{
			["GET /api/v2/audio-prefs/series-tvdb-2"] = new(200, """{"series_id":"series-tvdb-2","audio_language":"ja","audio_track_index":1,"track_signature":{"language":"jpn","title":"Japanese","codec":"aac","default":false},"updated_at":"2026-12-01T10:00:00Z"}"""),
			["PUT /api/v2/audio-prefs/series-tvdb-2"] = new(204),
		});
		var (read, pref) = await _client.GetAudioPrefAsync(show);
		Assert.True(read);
		Assert.Equal(new SiloAudioPref("ja", 1, new SiloAudioTrack("jpn", "Japanese", "aac", Default: false), new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)), pref);
		await _client.GetAudioPrefAsync(show);
		Assert.Single(_silo.Paths, x => x.StartsWith("GET /api/v2/audio-prefs/", StringComparison.Ordinal)); // kept: the next episode asks nothing

		Assert.True(await _client.SetAudioPrefAsync(show, new SiloAudioPref("eng", 0, new SiloAudioTrack("eng", "English", "ac3"))));
		var body = _silo.Sent.Single(x => x.Method == "PUT").Body;
		Assert.Equal("""{"audio_language":"eng","audio_track_index":0,"track_signature":{"language":"eng","title":"English","codec":"ac3"}}""", body);
		Assert.Equal("eng", (await _client.GetAudioPrefAsync(show)).Pref!.Language); // this PC's write, kept at once

		var other = ItemId("series-tvdb-3");
		Answers([]);
		Assert.Equal((true, (SiloAudioPref?)null), await _client.GetAudioPrefAsync(other));
		Answers(new() { ["GET /api/v2/audio-prefs/series-tvdb-4"] = new(500, "{}") });
		Assert.False((await _client.GetAudioPrefAsync(ItemId("series-tvdb-4"))).Read);
	}

	[Fact]
	public async Task AudioPref_APlaysEarlyRead_IsTheOneTheBackendsAskJoins()
	{
		// Nixie 1.14 (1.13's known issue: every Silo episode start waited for it): MpvQueue begins the read as the play goes out, and
		// get_audio_pref, asked once the episode is read, joins it: one read, begun earlier. A call that timed out leaves it to finish
		var show = ItemId("series-tvdb-2");
		Answers(new() { ["GET /api/v2/audio-prefs/series-tvdb-2"] = new(200, """{"audio_language":"ja","audio_track_index":1}""") });
		var hold = new TaskCompletionSource();
		_silo.Hold = hold.Task;
		var early = _client.GetAudioPrefAsync(show);
		using var gaveUp = new CancellationTokenSource();
		var timedOut = _client.GetAudioPrefAsync(show, gaveUp.Token);
		var backendsAsk = _client.GetAudioPrefAsync(show);
		gaveUp.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => timedOut.WaitAsync(TimeSpan.FromSeconds(5))); // a TimeoutException: the ask waited on

		hold.SetResult();
		Assert.Equal("ja", (await early.WaitAsync(TimeSpan.FromSeconds(5))).Pref!.Language);
		Assert.Equal("ja", (await backendsAsk.WaitAsync(TimeSpan.FromSeconds(5))).Pref!.Language);
		Assert.Single(_silo.Paths, x => x.StartsWith("GET /api/v2/audio-prefs/", StringComparison.Ordinal));
		_silo.Hold = null;
		Assert.Equal("ja", (await _client.GetAudioPrefAsync(show)).Pref!.Language); // kept: still one read
		Assert.Single(_silo.Paths, x => x.StartsWith("GET /api/v2/audio-prefs/", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AudioPref_A404_IsNone_IsNotAskedAgainWhileKept_AndNothingOfItsReadRunsOnTheCallersThread()
	{
		// 124 (the owner's log: four first-chance lines just before "Starting the mpv backend"): a play asks from the UI thread. Silo's 404
		// (no kept choice, the usual answer) was thrown again in each of four methods on that thread. The read runs on the thread pool:
		// nothing is posted to the caller's context, so no exception of it can cross the caller's thread
		var show = ItemId("series-tvdb-9");
		Answers([]); // every path answers 404
		var callers = new CountingContext();
		var before = SynchronizationContext.Current;
		Task<(bool Read, SiloAudioPref? Pref)> ask;
		SynchronizationContext.SetSynchronizationContext(callers);
		try
		{
			ask = _client.GetAudioPrefAsync(show);
		}
		finally
		{
			SynchronizationContext.SetSynchronizationContext(before);
		}

		Assert.Equal((true, (SiloAudioPref?)null), await ask.WaitAsync(TimeSpan.FromSeconds(5)));
		Assert.Equal(0, callers.Posted);

		// kept as "none" for AudioPrefKept (10 minutes): the next episode's play, and the backend's own ask, send nothing
		Assert.Equal(TimeSpan.FromMinutes(10), SiloClient.AudioPrefKept);
		Assert.Equal((true, (SiloAudioPref?)null), await _client.GetAudioPrefAsync(show));
		Assert.Equal((true, (SiloAudioPref?)null), await _client.GetAudioPrefAsync(show));
		Assert.Single(_silo.Paths, x => x.StartsWith("GET /api/v2/audio-prefs/series-tvdb-9", StringComparison.Ordinal));
	}

	/// <summary>A caller's context (the UI thread's stand-in) that counts what is posted back to it.</summary>
	private sealed class CountingContext : SynchronizationContext
	{
		private int _posted;

		public int Posted => Volatile.Read(ref _posted);

		public override void Post(SendOrPostCallback d, object? state)
		{
			Interlocked.Increment(ref _posted);
			base.Post(d, state);
		}
	}

	[Fact]
	public async Task AudioPref_ALanguageSiloWouldRefuse_IsWrittenAsNone_AndTheSignatureKeepsIt()
	{
		// Nixie 1.14 (1.13's known issue, BH-113 m4): Silo's audio_language takes an ISO 639 code or a BCP 47 tag only (422 otherwise)
		var show = ItemId("series-tvdb-2");
		Answers(new() { ["PUT /api/v2/audio-prefs/series-tvdb-2"] = new(204) });
		foreach (var (language, sent) in new[] { ("eng,jpn", ""), ("English", ""), ("jap/eng", ""), ("pt-BR", "pt-BR"), ("jpn", "jpn"), (" ja ", "ja"), ("", "") })
		{
			var before = _silo.Sent.Count;
			Assert.True(await _client.SetAudioPrefAsync(show, new SiloAudioPref(language, 1, new SiloAudioTrack(language, "Japanese", "aac"))));
			using var body = JsonDocument.Parse(_silo.Sent.Skip(before).Single(x => x.Method == "PUT").Body!);
			Assert.Equal(sent, body.RootElement.GetProperty("audio_language").GetString());
			Assert.Equal(language, body.RootElement.GetProperty("track_signature").GetProperty("language").GetString()); // as sent
		}
	}

	private static (BridgeServerDispatcher Dispatcher, Mock<ISiloAudioPrefs> Prefs) AudioDispatcher()
	{
		var client = new Mock<IJellyfinClient>();
		var prefs = client.As<ISiloAudioPrefs>();
		var dispatcher = new BridgeServerDispatcher(new Mock<IMpvBackend>().Object, client.Object, () => null, NullLogger<BridgeServerDispatcher>.Instance, () => true, () => null);
		return (dispatcher, prefs);
	}

	private static long s_calls;

	private static BridgeServerCall Call(string op, JsonObject args) => new(Interlocked.Increment(ref s_calls), op, args, 3000);

	[Fact]
	public async Task TheBridge_AnswersGetAudioPref_AsTheContractSays()
	{
		var (dispatcher, prefs) = AudioDispatcher();
		var show = ItemId("series-tvdb-2");
		prefs.Setup(x => x.GetAudioPrefAsync(show, It.IsAny<CancellationToken>()))
			.ReturnsAsync((true, new SiloAudioPref("ja", 1, new SiloAudioTrack("jpn", "Japanese", "aac", 2, "stereo", true), DateTimeOffset.FromUnixTimeSeconds(1_800_000_000))));
		var answer = await dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetAudioPref, new() { ["seriesId"] = show.ToString("N") }));
		Assert.True(answer["ok"]!.GetValue<bool>());
		Assert.Equal("""{"audioLanguage":"ja","audioTrackIndex":1,"updatedAt":1800000000,"trackSignature":{"language":"jpn","title":"Japanese","codec":"aac","default":true}}""",
			answer["result"]!.ToJsonString());

		prefs.Setup(x => x.GetAudioPrefAsync(show, It.IsAny<CancellationToken>())).ReturnsAsync((true, (SiloAudioPref?)null));
		answer = await dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetAudioPref, new() { ["seriesId"] = show.ToString("N") }));
		Assert.True(answer["ok"]!.GetValue<bool>());
		Assert.Null(answer["result"]);

		prefs.Setup(x => x.GetAudioPrefAsync(show, It.IsAny<CancellationToken>())).ReturnsAsync((false, (SiloAudioPref?)null));
		answer = await dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetAudioPref, new() { ["seriesId"] = show.ToString("N") }));
		Assert.Equal("server_unreachable", answer["error"]!["code"]!.GetValue<string>());

		answer = await dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetAudioPref, new() { ["seriesId"] = "not an id" }));
		Assert.Equal("bad_args", answer["error"]!["code"]!.GetValue<string>());
	}

	[Fact]
	public async Task TheBridge_TakesSetAudioPref_AndRefusesArgsTheContractDoesntAllow()
	{
		var (dispatcher, prefs) = AudioDispatcher();
		var show = ItemId("series-tvdb-2");
		SiloAudioPref? kept = null;
		prefs.Setup(x => x.SetAudioPrefAsync(show, It.IsAny<SiloAudioPref>(), It.IsAny<CancellationToken>()))
			.Callback((Guid _, SiloAudioPref p, CancellationToken _) => kept = p).ReturnsAsync(true);
		JsonObject Args(Action<JsonObject>? change = null)
		{
			var args = new JsonObject
			{
				["seriesId"] = show.ToString("N"), ["audioLanguage"] = "jpn", ["audioTrackIndex"] = 1,
				["trackSignature"] = new JsonObject { ["language"] = "jpn", ["title"] = "JPN", ["codec"] = "aac" },
			};
			change?.Invoke(args);
			return args;
		}

		var answer = await dispatcher.AnswerAsync(Call(Bridge.ServerOps.SetAudioPref, Args()));
		Assert.True(answer["ok"]!.GetValue<bool>());
		Assert.Equal(new SiloAudioPref("jpn", 1, new SiloAudioTrack("jpn", "JPN", "aac")), kept);

		foreach (var bad in new Action<JsonObject>[]
		{
			a => a["audioTrackIndex"] = -2, a => a.Remove("audioTrackIndex"), a => a["audioTrackIndex"] = "1", a => a["audioLanguage"] = 5,
			a => a["audioLanguage"] = new string('x', 201), a => a["trackSignature"] = "jpn", a => a["trackSignature"]!["path"] = "C:\\x",
			a => a["trackSignature"]!["default"] = "yes",
		})
		{
			Assert.Equal("bad_args", (await dispatcher.AnswerAsync(Call(Bridge.ServerOps.SetAudioPref, Args(bad))))["error"]!["code"]!.GetValue<string>());
		}

		prefs.Setup(x => x.SetAudioPrefAsync(show, It.IsAny<SiloAudioPref>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
		Assert.Equal("server_unreachable", (await dispatcher.AnswerAsync(Call(Bridge.ServerOps.SetAudioPref, Args())))["error"]!["code"]!.GetValue<string>());
	}

	[Fact]
	public async Task TheBridge_WithNoNativeSession_AnswersUnknownOp()
	{
		var dispatcher = new BridgeServerDispatcher(new Mock<IMpvBackend>().Object, Mock.Of<IJellyfinClient>(), () => null, NullLogger<BridgeServerDispatcher>.Instance, () => true, () => null);
		var answer = await dispatcher.AnswerAsync(Call(Bridge.ServerOps.GetAudioPref, new() { ["seriesId"] = Guid.NewGuid().ToString("N") }));
		Assert.Equal("unknown_op", answer["error"]!["code"]!.GetValue<string>());
	}

	// ---- #13: title allowances ----

	[Fact]
	public async Task Allowances_AManagerSeesWhoIsHidden_AndWhy_InTheHouseholdsWords()
	{
		Answers(new()
		{
			["GET /api/v2/capabilities/title-allowances"] = new(200, """{"state":"available","allowed":true,"revision":"1"}"""),
			["GET /api/v2/catalog/items/movie-tmdb-949/title-allowances"] = new(200, """
				{"items":[
				 {"profile_id":"p2","name":"Emma","max_content_rating":"PG","max_advisory_age":null,"state":"above_limit"},
				 {"profile_id":"p3","name":"Sam","max_content_rating":"","max_advisory_age":null,"state":"no_library_access"},
				 {"profile_id":"p4","name":"Ana","max_content_rating":"R","max_advisory_age":null,"state":"within_limits"},
				 {"profile_id":"p5","name":"Leo","max_content_rating":"PG","max_advisory_age":null,"state":"allowed"}]}
				"""),
		});
		var hidden = await _client.HiddenFromAsync(Movie("movie-tmdb-949"));
		Assert.Equal(["Emma", "Sam"], hidden!.Select(x => x.Profile));
		Assert.Equal("Hidden from Emma (above PG) and Sam (not in their libraries).", SiloTitleAllowances.Line(hidden));
		Assert.Null(SiloTitleAllowances.Line([]));
		Assert.Equal("above age 12", SiloTitleAllowances.Why(new("X", TitleStanding.AboveLimit, null, 12)));
		Assert.Null(await _client.HiddenFromAsync(Movie("episode-tvdb-1", "Ep", BaseItemDto_Type.Episode))); // films and shows only
	}

	[Fact]
	public async Task Allowances_AreAskedOnlyWhileOffered_AndAProfileNotAManagerIsAskedOnce()
	{
		Answers(new() { ["GET /api/v2/capabilities/title-allowances"] = new(200, """{"state":"available","allowed":false,"revision":"1"}""") });
		Assert.Null(await _client.HiddenFromAsync(Movie("movie-tmdb-949")));
		Assert.Null(await _client.HiddenFromAsync(Movie("movie-tmdb-1")));
		Assert.Equal(["GET /api/v2/capabilities/title-allowances"], _silo.Paths); // read once a sign-in, nothing else asked

		var manager = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = _silo };
		Answers(new()
		{
			["GET /api/v2/capabilities/title-allowances"] = new(200, """{"state":"available","allowed":true,"revision":"1"}"""),
			["GET /api/v2/catalog/items/movie-tmdb-949/title-allowances"] = new(403, """{"code":"household_manager_required"}"""),
		});
		Assert.Null(await manager.HiddenFromAsync(Movie("movie-tmdb-949")));
		Assert.Null(await manager.HiddenFromAsync(Movie("movie-tmdb-1")));
		Assert.DoesNotContain("GET /api/v2/catalog/items/movie-tmdb-1/title-allowances", _silo.Paths); // a 403 stops it for the sign-in
	}

	[Fact]
	public void ALimitedProfile_ATitleSiloWontOpen_SaysWhy_NotThatSiloLostIt()
	{
		Assert.Equal("Silo doesn't show it to this profile. It may be above the profile's age or rating limits, or no longer on Silo; go back to pick another.",
			SiloTitleAllowances.LockedText);
		Assert.DoesNotContain("Jellyfin", SiloTitleAllowances.LockedText, StringComparison.Ordinal);
		Assert.False(SiloTitleAllowances.LimitedNow()); // no app client: Jellyfin's words, as before
		Watchlists.App = Mock.Of<IJellyfinClient>();
		Assert.False(SiloTitleAllowances.LimitedNow());

		Watchlists.App = _client;
		_client.LimitsKnownForTests = SiloProfileLimits.None;
		Assert.False(SiloTitleAllowances.LimitedNow()); // a profile with no limits: Silo lost it, as before
		_client.LimitsKnownForTests = new SiloProfileLimits("PG", null, false);
		Assert.True(SiloTitleAllowances.LimitedNow());

		var trace = AnswerTrace.Begin();
		trace.Answered(System.Net.HttpStatusCode.NotFound, "application/json");
		var outcome = LoadMessages.CouldNotLoadTitle("this movie");
		Assert.Equal(("Couldn't load this movie", SiloTitleAllowances.LockedText), (outcome.Title, outcome.Message));
		_client.LimitsKnownForTests = SiloProfileLimits.None;
		Assert.Contains(" doesn't have it any more.", LoadMessages.CouldNotLoadTitle("this movie").Message, StringComparison.Ordinal);
	}
}
