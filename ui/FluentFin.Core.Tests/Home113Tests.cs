using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.Tests.Outside;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (D1, the home stream): Home's rows. One "New films" and one "New shows" row in place of a "New in" row for each film
/// or show library (Settings' "A New in row for each library" brings those back); the best Made by Nixie row made from what the
/// user watched right after the resume rows; Home's top pick as the hero's first slide with its reason.
/// </summary>
public sealed class Home113Tests : IDisposable
{
	static Home113Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	/// <summary>Settings with "A New in row for each library" on (the rows of 1.12).</summary>
	public static ILocalSettingsService EachLibrary()
	{
		var settings = new MemoryStore();
		settings.SaveSetting(SettingKeys.HomeNewInEachLibrary, true);
		return settings;
	}

	private static readonly DateTimeOffset Now = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

	private readonly BaseItemDto _movies = View("Movies", BaseItemDto_CollectionType.Movies);
	private readonly BaseItemDto _music = View("Music", BaseItemDto_CollectionType.Music);
	private readonly BaseItemDto _shows = View("Shows", BaseItemDto_CollectionType.Tvshows);
	private readonly BaseItemDto _kids = View("Kids", BaseItemDto_CollectionType.Movies);
	private readonly BaseItemDto _homeVideos = View("Home videos", BaseItemDto_CollectionType.Homevideos);
	private readonly BaseItemDto _anime = View("Anime", BaseItemDto_CollectionType.Tvshows);

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Dictionary<Guid, List<BaseItemDto>?> _latest = [];
	private readonly List<string> _latestAsked = [];
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-home113-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;

	public Home113Tests()
	{
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		_client.SetupGet(x => x.BaseUrl).Returns("https://jellyfin.example");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000113"));
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetUserViews()).ReturnsAsync(() => [_movies, _music, _shows, _kids, _homeVideos, _anime]);
		_client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>()))
			.ReturnsAsync((BaseItemDto library) =>
			{
				lock (_latestAsked)
				{
					_latestAsked.Add(library.Name!);
				}

				return _latest.TryGetValue(library.Id!.Value, out var items) ? items : [];
			});
	}

	public void Dispose()
	{
		_cache.Dispose();
		TestFolder.Delete(_folder);
	}

	private HomeViewModel NewHome(ILocalSettingsService? settings = null, HomeCache? cache = null) =>
		new(_client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>()),
			cache ?? _cache, settings ?? new MemoryStore(), _clock);

	private static BaseItemDto View(string name, BaseItemDto_CollectionType type) =>
		new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.CollectionFolder, CollectionType = type };

	private static BaseItemDto Film(string name, double hoursAgo = 0, bool backdrop = true) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Movie,
		DateCreated = Now.AddHours(-hoursAgo),
		BackdropImageTags = backdrop ? [$"bd-{name}"] : [],
		ImageTags = new BaseItemDto_ImageTags(),
		UserData = new UserItemDataDto { PlaybackPositionTicks = 0 },
	};

	private static BaseItemDto Show(string name, double hoursAgo, double? newestEpisodeHoursAgo = null) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Series,
		DateCreated = Now.AddHours(-hoursAgo),
		DateLastMediaAdded = newestEpisodeHoursAgo is { } ago ? Now.AddHours(-ago) : null,
		ImageTags = new BaseItemDto_ImageTags(),
	};

	// ---- which rows -----------------------------------------------------------------------------------------------------------

	[Fact]
	public void TheFilmAndShowLibraries_AreOneRowEach_WhereTheFirstOfTheirKindIs_AnotherKindKeepsItsOwnRow()
	{
		IReadOnlyList<BaseItemDto> views = [_movies, _homeVideos, _shows, _kids, _anime];

		var rows = HomeNewRows.Of(views, eachLibrary: false);

		Assert.Equal([HomeNewRows.Films, _homeVideos, HomeNewRows.Shows], rows.Select(x => x.Key));
		Assert.Equal([_movies, _kids], rows[0].Libraries);
		Assert.Equal([_homeVideos], rows[1].Libraries);
		Assert.Equal([_shows, _anime], rows[2].Libraries);
		Assert.Equal(["New films", "New in Home videos", "New shows"], rows.Select(x => new NamedQueryResult(x.Key).Title));

		// the switch on: a row for each library, as before 1.13
		var each = HomeNewRows.Of(views, eachLibrary: true);
		Assert.Equal(views, each.Select(x => x.Key));
		Assert.All(each, x => Assert.Equal([x.Key], x.Libraries));
		Assert.Equal("New in Movies", new NamedQueryResult(_movies).Title);
		// one film library: still "New films" (the same row whatever libraries the server has)
		Assert.Equal([HomeNewRows.Films], HomeNewRows.Of([_movies], false).Select(x => x.Key));
	}

	[Fact]
	public void TheSwitch_IsOffByDefault_AndKeptOnThisPC()
	{
		Assert.False(SettingKeys.HomeNewInEachLibrary.Default.Value);
		Assert.False(HomeNewRows.EachLibrary(new MemoryStore()));
		Assert.False(HomeNewRows.EachLibrary(null));
		Assert.True(HomeNewRows.EachLibrary(EachLibrary()));
	}

	[Fact]
	public void TheMergedRow_IsNewestFirstByDateAdded_EachLibrarysOrderKept_EachTitleOnce()
	{
		var shared = Film("In both", 3);
		List<BaseItemDto> movies = [Film("M1", 1), shared, Film("M3", 30)];
		List<BaseItemDto> kids = [Film("K1", 2), shared, Film("K3", 10)];

		Assert.Equal(["M1", "K1", "In both", "K3", "M3"], HomeNewRows.Merge([movies, kids]).Select(x => x.Name));
		Assert.Equal(["M1", "K1"], HomeNewRows.Merge([movies, kids], 2).Select(x => x.Name));

		// a show by its newest episode's date, when the server says it
		List<BaseItemDto> shows = [Show("Old show, new episode", 500, newestEpisodeHoursAgo: 1), Show("Older", 600)];
		List<BaseItemDto> anime = [Show("New show", 5)];
		Assert.Equal(["Old show, new episode", "New show", "Older"], HomeNewRows.Merge([shows, anime]).Select(x => x.Name));

		// no dates: the libraries in turn, each in its own order
		var undated = new BaseItemDto { Id = Guid.NewGuid(), Name = "U1", Type = BaseItemDto_Type.Movie };
		Assert.Equal(["U1", "K1", "M1", "K3", "In both", "M3"], HomeNewRows.Merge([[undated, Film("M1"), shared, Film("M3")], [Film("K1"), Film("K3")]]).Select(x => x.Name));
		Assert.Empty(HomeNewRows.Merge([[], []]));
	}

	// ---- Home's rows -----------------------------------------------------------------------------------------------------------

	[Fact]
	public async Task Home_ShowsNewFilmsAndNewShows_ReadFromEveryLibraryOfTheirKind_TheMostRecentTwenty_AndSavesThem()
	{
		_latest[_movies.Id!.Value] = [.. Enumerable.Range(0, 16).Select(i => Film($"Movie {i}", (2 * i) + 1))];
		_latest[_kids.Id!.Value] = [.. Enumerable.Range(0, 16).Select(i => Film($"Kid {i}", 2 * i))];
		_latest[_shows.Id!.Value] = [Show("Show 1", 4)];
		_latest[_anime.Id!.Value] = [Show("Anime 1", 2)];
		_latest[_homeVideos.Id!.Value] = [Film("Birthday", 1)];

		var home = NewHome();
		await home.OnNavigatedTo(null!);

		// what the user sees: three rows, in the server's order of their first library, no "New in Movies" nor "New in Kids"
		Assert.Equal(["New films", "New shows", "New in Home videos"], home.RecentItems.Select(x => x.Title));
		Assert.All(home.RecentItems, x => Assert.False(x.IsLoading || x.IsFailed));
		var films = home.RecentItems[0];
		Assert.Equal(HomeNewRows.MergedLength, films.Items.Count);
		Assert.Equal(["Kid 0", "Movie 0", "Kid 1", "Movie 1"], films.Items.Take(4).Select(x => x.Dto.Name));
		Assert.Equal(32, films.AllItems!.Count); // See all: every card read
		Assert.Equal(["Anime 1", "Show 1"], home.RecentItems[1].Items.Select(x => x.Dto.Name));
		Assert.Equal(["Anime", "Home videos", "Kids", "Movies", "Shows"], _latestAsked.Order(StringComparer.Ordinal)); // never Music

		// Back to Home: the same rows at once, nothing asked
		_latestAsked.Clear();
		var back = NewHome();
		await back.OnNavigatedTo(null!);
		Assert.Equal(["New films", "New shows", "New in Home videos"], back.RecentItems.Select(x => x.Title));
		Assert.Equal(films.Items.Select(x => x.Dto.Name), back.RecentItems[0].Items.Select(x => x.Dto.Name));
		Assert.Empty(_latestAsked);
	}

	[Fact]
	public async Task AMergedRow_ShowsWhatItsLibrariesThatAnsweredGave_AndFailsOnlyWhenEveryOneFailed()
	{
		_latest[_movies.Id!.Value] = null; // failed
		_latest[_kids.Id!.Value] = [Film("Kid 0", 1)];
		_latest[_shows.Id!.Value] = null;
		_latest[_anime.Id!.Value] = null;

		var home = NewHome();
		await home.OnNavigatedTo(null!);

		Assert.Equal(["New films", "New shows"], home.RecentItems.Select(x => x.Title));
		Assert.Equal(["Kid 0"], home.RecentItems[0].Items.Select(x => x.Dto.Name));
		Assert.False(home.RecentItems[0].IsFailed);
		Assert.True(home.RecentItems[1].IsFailed); // its line with Try again
		Assert.True(home.State.IsLoaded);
	}

	[Fact]
	public async Task TheSwitchOn_BringsARowForEachLibraryBack()
	{
		_latest[_movies.Id!.Value] = [Film("Movie 0", 1)];
		_latest[_kids.Id!.Value] = [Film("Kid 0", 1)];
		_latest[_shows.Id!.Value] = [Show("Show 1", 4)];

		var home = NewHome(EachLibrary());
		await home.OnNavigatedTo(null!);

		Assert.Equal(["New in Movies", "New in Shows", "New in Kids"], home.RecentItems.Select(x => x.Title));
	}

	[Fact]
	public void APageSavedBy112_ShowsNewFilmsAndNewShows_AtOnce_MergedFromItsSavedCards()
	{
		IReadOnlyList<HomeSnapshotRow> saved =
		[
			new(_movies, [Film("M1", 1), Film("M2", 5)]),
			new(_homeVideos, [Film("Birthday", 1)]),
			new(_shows, [Show("S1", 2)]),
			new(_kids, [Film("K1", 3)]),
		];

		var rows = HomeViewModel.NewRowsOf(saved, eachLibrary: false);

		Assert.Equal([HomeNewRows.Films, _homeVideos, HomeNewRows.Shows], rows.Select(x => x.Library));
		Assert.Equal(["M1", "K1", "M2"], rows[0].Items.Select(x => x.Name));
		// a page saved by 1.13 has the merged rows: kept as they are; with the switch on, they don't show (each library's row comes)
		IReadOnlyList<HomeSnapshotRow> saved113 = [new(HomeNewRows.Films, [Film("F1", 1)]), new(_homeVideos, [Film("Birthday", 1)])];
		Assert.Equal(saved113, HomeViewModel.NewRowsOf(saved113, eachLibrary: false));
		Assert.Equal([_homeVideos], HomeViewModel.NewRowsOf(saved113, eachLibrary: true).Select(x => x.Library));
	}

	[Fact]
	public void ASavedPageWithLibraryRowsOfBothKinds_AndAMergedRowOfOne_ShowsEachKindOnce()
	{
		// 1.14 (the review of D1, Minor 4): the merged row of films saved as well emptied the films' place, and New shows then read the
		// emptied place: the saved page's paint failed
		IReadOnlyList<HomeSnapshotRow> saved =
		[
			new(_movies, [Film("M1", 1)]),
			new(_shows, [Show("S1", 2)]),
			new(HomeNewRows.Films, [Film("F1", 1)]),
			new(_homeVideos, [Film("Birthday", 1)]),
		];

		var rows = HomeViewModel.NewRowsOf(saved, eachLibrary: false);

		Assert.Equal([HomeNewRows.Shows, HomeNewRows.Films, _homeVideos], rows.Select(x => x.Library));
		Assert.Equal(["S1"], rows[0].Items.Select(x => x.Name));
		Assert.Equal(["F1"], rows[1].Items.Select(x => x.Name)); // the merged row saved is the one kept
	}

	[Fact]
	public void TheMergedRow_ACopyInAnotherLibrary_IsOneCard_ByTheTitlesIds_OrByNameAndYearWhenItHasNone()
	{
		// 1.14 (the review of D1, Minor 3): a 4K copy has an id of its own: by the id alone it showed twice
		static BaseItemDto Of(BaseItemDto film, int year, params (string Provider, string Id)[] ids)
		{
			film.ProductionYear = year;
			film.ProviderIds = ids.Length == 0 ? null : new BaseItemDto_ProviderIds { AdditionalData = ids.ToDictionary(x => x.Provider, x => (object)x.Id) };
			return film;
		}

		List<BaseItemDto> movies = [Of(Film("Heat", 1), 1995, ("Tmdb", "949")), Of(Film("Ronin", 2), 1998, ("Imdb", "tt0122690")), Of(Film("Alien", 3), 1979),
			Of(Film("Solaris", 4), 1972, ("Tmdb", "593"))];
		List<BaseItemDto> uhd = [Of(Film("Heat (4K)", 1.5), 1995, ("Tmdb", "949"), ("Imdb", "tt0113277")), Of(Film("Ronin 4K", 2.5), 1998, ("Tmdb", "8195"), ("Imdb", "tt0122690")),
			Of(Film("Alien!", 3.5), 1979), Of(Film("Solaris", 4.5), 2002, ("Tmdb", "2103"))];

		// the newest copy each; Solaris of 2002 is another film (its own TMDb id)
		Assert.Equal(["Heat", "Ronin", "Alien", "Solaris", "Solaris"], HomeNewRows.Merge([movies, uhd]).Select(x => x.Name));
		Assert.Equal([1972, 2002], HomeNewRows.Merge([movies, uhd]).Where(x => x.Name == "Solaris").Select(x => x.ProductionYear));
		// as the index counts titles: a namesake with no ids beside a title with them stays its own; a placeholder id is none
		Assert.Equal(2, HomeNewRows.Merge([[Of(Film("Heat", 1), 1995, ("Tmdb", "949"))], [Of(Film("Heat", 2), 1995)]]).Count);
		Assert.Single(HomeNewRows.Merge([[Of(Film("Heat", 1), 1995, ("Tmdb", "0"))], [Of(Film("Heat", 2), 1995)]]));
	}

	// ---- See all ---------------------------------------------------------------------------------------------------------------

	[Fact]
	public async Task SeeAll_OfAMergedRow_OpensEveryCardItRead_OneLibrarysToo()
	{
		_latest[_movies.Id!.Value] = [.. Enumerable.Range(0, 16).Select(i => Film($"Movie {i}", i))];
		_latest[_kids.Id!.Value] = [.. Enumerable.Range(0, 16).Select(i => Film($"Kid {i}", i + 0.5))];
		_latest[_shows.Id!.Value] = [Show("Show 1", 4)];
		_client.Setup(x => x.GetUserViews()).ReturnsAsync(() => [_movies, _shows, _kids]);

		var home = NewHome();
		await home.OnNavigatedTo(null!);

		var grid = Assert.IsType<ItemGridRequest>(await home.RecentSeeAllTarget(HomeNewRows.Films));
		Assert.Equal("New films", grid.Title);
		Assert.Equal(32, grid.Items.Count);
		Assert.Equal("Movie 0", grid.Items[0].Dto.Name);
		// 1.14.1 (BH-1141-m2): one show library too: a grid of its newest (it opened the library's page, in the order kept for it)
		Assert.True(await home.RecentSeeAllTarget(HomeNewRows.Shows) is ItemGridRequest { Title: "New shows", Rest: not null });
		Assert.Same(_movies, await home.RecentSeeAllTarget(_movies)); // a library's own row (the switch on): its page, as before

		// a merged row shown from the saved page, before the views were read this visit: its libraries read from the views
		var back = NewHome();
		await back.OnNavigatedTo(null!);
		// the saved page, not read again (under five minutes): the row its first 20, See all still every card read (the gate's
		// home113: 20 of 32 after a library and back)
		Assert.Equal(20, back.RecentItems.Single(x => x.IsMerged && x.Title == "New films").Items.Count);
		Assert.Equal(32, Assert.IsType<ItemGridRequest>(await back.RecentSeeAllTarget(HomeNewRows.Films)).Items.Count);
		var shows = back.RecentItems.Single(x => x.IsMerged && x.Title == "New shows");
		shows.Libraries = [];
		Assert.True(await back.RecentSeeAllTarget(HomeNewRows.Shows) is ItemGridRequest { Title: "New shows", Rest: not null }); // its library from the views

		// a row the page no longer shows: nothing to open
		_latest[_shows.Id!.Value] = [];
		_client.Setup(x => x.GetUserViews()).ReturnsAsync(() => [_movies, _kids]);
		_clock.Advance(HomeCache.FreshFor + TimeSpan.FromSeconds(1));
		var later = NewHome();
		await later.OnNavigatedTo(null!);
		Assert.Null(await later.RecentSeeAllTarget(HomeNewRows.Shows));
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m2): New films' See all lists every new film of its libraries, newest first, not the 16 a library the row reads
	/// (two libraries of 40 new films each gave 32 cards), and New shows' of one library is a grid of its newest too (it opened the library's
	/// page in the order kept for it). The grid shows the row's cards at once, the rest once read; Home itself asks nothing more.
	/// </summary>
	[Fact]
	public async Task SeeAll_OfAMergedRow_ListsEveryNewTitle_NewestFirst_NotTheRows16ALibrary()
	{
		var movies = Enumerable.Range(0, 40).Select(i => Film($"Movie {i}", i)).ToList();
		var kids = Enumerable.Range(0, 40).Select(i => Film($"Kid {i}", i + 0.5)).ToList();
		var shows = Enumerable.Range(0, 30).Select(i => Show($"Show {i}", 1000, newestEpisodeHoursAgo: i)).ToList();
		_latest[_movies.Id!.Value] = [.. movies.Take(16)];
		_latest[_kids.Id!.Value] = [.. kids.Take(16)];
		_latest[_shows.Id!.Value] = [.. shows.Take(16)];
		var all = new Dictionary<Guid, List<BaseItemDto>> { [_movies.Id.Value] = movies, [_kids.Id.Value] = kids, [_shows.Id.Value] = shows };
		var asked = new List<string>();
		_client.Setup(x => x.GetNewestAll(It.IsAny<BaseItemDto>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto library, CancellationToken _) =>
			{
				lock (asked)
				{
					asked.Add(library.Name!);
				}

				return all[library.Id!.Value];
			});
		_client.Setup(x => x.GetUserViews()).ReturnsAsync(() => [_movies, _shows, _kids]);
		var home = NewHome();
		await home.OnNavigatedTo(null!);
		Assert.Empty(asked); // Home asks nothing more for its rows

		var request = Assert.IsType<ItemGridRequest>(await home.RecentSeeAllTarget(HomeNewRows.Films));
		Assert.Equal(32, request.Items.Count); // at once: every card the row read
		var grid = new ItemGridViewModel(_client.Object);
		await grid.OnNavigatedTo(request);
		await grid.RestRead;

		Assert.Equal(80, grid.Items.Count);
		Assert.Equal(["Movie 0", "Kid 0", "Movie 1", "Kid 1"], grid.Items.Take(4).Select(x => x.Dto.Name));
		Assert.Equal(["Movie 39", "Kid 39"], grid.Items.TakeLast(2).Select(x => x.Dto.Name));
		Assert.Equal(["Kids", "Movies"], asked.Order());

		var showsRequest = Assert.IsType<ItemGridRequest>(await home.RecentSeeAllTarget(HomeNewRows.Shows));
		var showsRead = await showsRequest.Rest!(CancellationToken.None);
		Assert.Equal(30, showsRead!.Count);
		Assert.Equal("Show 0", showsRead[0].Dto.Name); // by its newest episode, as the row
	}

	/// <summary>Nixie 1.14.1 (BH-1141-m2): a library whose titles couldn't be read leaves them out; none read, the grid keeps the row's cards.</summary>
	[Fact]
	public async Task SeeAll_OfAMergedRow_ALibraryNotRead_LeavesItsTitlesOut_NoneRead_TheRowsCards()
	{
		var movies = Enumerable.Range(0, 40).Select(i => Film($"Movie {i}", i)).ToList();
		_latest[_movies.Id!.Value] = [.. movies.Take(16)];
		_latest[_kids.Id!.Value] = [.. Enumerable.Range(0, 16).Select(i => Film($"Kid {i}", i + 0.5))];
		_client.Setup(x => x.GetNewestAll(It.IsAny<BaseItemDto>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto library, CancellationToken _) => library.Id == _movies.Id ? movies : null);
		_client.Setup(x => x.GetUserViews()).ReturnsAsync(() => [_movies, _kids]);
		var home = NewHome();
		await home.OnNavigatedTo(null!);

		var read = await Assert.IsType<ItemGridRequest>(await home.RecentSeeAllTarget(HomeNewRows.Films)).Rest!(CancellationToken.None);
		Assert.Equal(40, read!.Count);
		Assert.All(read, x => Assert.StartsWith("Movie", x.Dto.Name));

		_client.Setup(x => x.GetNewestAll(It.IsAny<BaseItemDto>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null);
		Assert.Null(await Assert.IsType<ItemGridRequest>(await home.RecentSeeAllTarget(HomeNewRows.Films)).Rest!(CancellationToken.None));
	}

	// ---- the lead row and the hero's top pick -----------------------------------------------------------------------------------

	[Fact]
	public void ARowMadeFromWhatTheUserWatched_LeadsHome_NoOtherKind()
	{
		SmartCollection Of(SmartCollectionKind kind) => new($"{kind}:x", kind, $"{kind}", "", false, [Guid.NewGuid()]);

		Assert.True(HomeViewModel.LeadsHome(Of(SmartCollectionKind.NextIn)));
		Assert.True(HomeViewModel.LeadsHome(Of(SmartCollectionKind.MoreLike)));
		Assert.True(HomeViewModel.LeadsHome(Of(SmartCollectionKind.MoreFrom)));
		Assert.False(HomeViewModel.LeadsHome(Of(SmartCollectionKind.Spotlight)));
		Assert.False(HomeViewModel.LeadsHome(Of(SmartCollectionKind.MicroGenre)));
		Assert.False(HomeViewModel.LeadsHome(Of(SmartCollectionKind.UnfinishedSeries)));
		Assert.False(HomeViewModel.LeadsHome(Of(SmartCollectionKind.HighlyRated)));
	}

	[Fact]
	public async Task TheBestPersonalRow_ComesRightAfterTheResumeRows_ItsFirstNewTitleIsTheHerosFirstSlide_WithItsReason()
	{
		var watched = Film("Already seen", 1);
		watched.UserData = new UserItemDataDto { Played = true };
		var noBackdrop = Film("No backdrop", 1, backdrop: false);
		var pick = Film("Thief", 1);
		var spotlight = new SmartCollection("spotlight:studio:a24", SmartCollectionKind.Spotlight, "Spotlight: A24", "", false, [Guid.NewGuid()]);
		var moreLike = new SmartCollection("morelike:heat", SmartCollectionKind.MoreLike, "More like Heat", "", false, [watched.Id!.Value, noBackdrop.Id!.Value, pick.Id!.Value]);
		var unfinished = new SmartCollection("pick:unfinished-series", SmartCollectionKind.UnfinishedSeries, "Unfinished series", "", false, [Guid.NewGuid()]);
		_latest[_movies.Id!.Value] = [Film("Newest film", 0.5)];
		await _cache.Save(_client.Object.BaseUrl, _client.Object.UserId, new HomeSnapshot([], [], [new HomeSnapshotRow(HomeNewRows.Films, [Film("Newest film", 0.5)])], [])
		{
			// the lineup put the Spotlight first (a week's turn); the personal row leads Home all the same
			NixieRows = [new(spotlight, [Film("A24 film", 1)]), new(moreLike, [watched, noBackdrop, pick]), new(unfinished, [Show("Half done", 1)])],
		}, 0);

		var home = NewHome();
		await home.OnNavigatedTo(null!);

		Assert.Equal(["More like Heat"], home.LeadNixieRows.Select(x => x.Title));
		Assert.Equal(["Spotlight: A24", "Unfinished series"], home.LaterNixieRows.Select(x => x.Title));
		Assert.Equal(home.NixieRows.Count, home.LeadNixieRows.Count + home.LaterNixieRows.Count);
		Assert.Same(home.NixieRows[1], home.LeadNixieRows[0]); // the same row, not a copy
		var first = home.Hero[0];
		Assert.Equal("Thief", first.Title);
		Assert.True(first.IsPick);
		Assert.Equal("More like Heat", first.Reason);
		Assert.Equal("Made by Nixie · More like Heat", HeroSlides.PickLine(first.Reason!));
		Assert.Contains(home.Hero, x => x.Title == "Newest film" && !x.IsPick); // the other slides as before
		Assert.Single(home.Hero, x => x.IsPick);
	}

	[Fact]
	public void ALeadRowThatComesWhileHomeShowsTheRowsUnderItsPlace_WaitsForTheNextVisit()
	{
		// rule 7 (no jump): put in above the rows shown, it pushed them all down a row's height
		Assert.False(HomeViewModel.MayLead(painting: false, shown: true, rowsBelow: true));
		Assert.True(HomeViewModel.MayLead(painting: true, shown: true, rowsBelow: true)); // the saved page, painted at once
		Assert.True(HomeViewModel.MayLead(painting: false, shown: false, rowsBelow: true)); // a kept Home while it's hidden
		Assert.True(HomeViewModel.MayLead(painting: false, shown: true, rowsBelow: false)); // nothing under its place yet
	}

	[Fact]
	public async Task NoPersonalRow_NoLead_AndTheHerosPickComesFromTheFirstRow()
	{
		var rated = Film("Acclaimed", 1);
		var acclaimed = new SmartCollection("pick:highly-rated", SmartCollectionKind.HighlyRated, "Highly rated, not watched", "", false, [rated.Id!.Value]);
		await _cache.Save(_client.Object.BaseUrl, _client.Object.UserId, new HomeSnapshot([], [], [], []) { NixieRows = [new(acclaimed, [rated])] }, 0);

		var home = NewHome();
		await home.OnNavigatedTo(null!);

		Assert.Empty(home.LeadNixieRows);
		var row = Assert.Single(home.LaterNixieRows);
		Assert.Equal(("Acclaimed", row.Title), (home.Hero[0].Title, home.Hero[0].Reason)); // the row's title as Home shows it
	}

	[Fact]
	public void TheTopPick_IsNeverInContinueWatching_NorTwiceInTheHero()
	{
		var resume = Film("Half watched", 1);
		resume.UserData = new UserItemDataDto { PlaybackPositionTicks = 5_000_000_000 };
		var latest = Film("Latest", 1);
		var top = new HeroPick(latest, "More like Heat");

		var slides = HeroSlides.Pick([resume], [[latest, Film("Other", 2)]], [], top);
		Assert.Equal(["Latest", "Other"], slides.Select(x => x.Title));
		Assert.Equal(new string?[] { "More like Heat", null }, slides.Select(x => x.Reason));

		// the pick being resumed: the hero as before, no reason
		var resumed = new HeroPick(resume, "More like Heat");
		Assert.DoesNotContain(HeroSlides.Pick([resume], [[latest]], [], resumed), x => x.IsPick);
		Assert.Equal(HeroSlides.MaxSlides, HeroSlides.Pick([], [[.. Enumerable.Range(0, 9).Select(i => Film($"F{i}", i))]], [], top).Count);
		Assert.Null(HeroSlides.PickOf([Film("No backdrop", 1, backdrop: false)], "More like Heat"));
		Assert.Null(HeroSlides.PickOf([latest], " "));
	}

	// ---- the week kept by Home's build ------------------------------------------------------------------------------------------

	private sealed class Weeks : ICategoryWeeks
	{
		public Dictionary<string, CategoryWeek> Kept { get; } = new(StringComparer.Ordinal);

		public Task<IReadOnlyDictionary<string, CategoryWeek>> CategoryWeeksAsync(string? of = null) =>
			Task.FromResult<IReadOnlyDictionary<string, CategoryWeek>>(new Dictionary<string, CategoryWeek>(Kept, StringComparer.Ordinal));

		public Task SaveCategoryWeek(string week, CategoryWeek shown, string? of = null, long? since = null)
		{
			Kept[week] = shown;
			return Task.CompletedTask;
		}
	}

	[Fact]
	public async Task HomesBuild_KeepsTheWeeksCategories_ButNeverEmptiesItsTasteClusters()
	{
		// Home's build makes no taste cluster: the week it keeps holds the "For fans of" order the Collections page kept
		var weeks = new Weeks();
		weeks.Kept["2026-W50"] = new CategoryWeek(["micro:a"]) { Clusters = ["cluster:1", "cluster:2"] };
		var home = new HomeViewModel.ClustersKept(weeks);

		await home.SaveCategoryWeek("2026-W50", new CategoryWeek(["micro:a", "micro:b"]));
		await home.SaveCategoryWeek("2026-W51", new CategoryWeek(["micro:c"]));
		await home.SaveCategoryWeek("2026-W52", new CategoryWeek(["micro:d"]) { Clusters = ["cluster:3"] });

		Assert.Equal(["micro:a", "micro:b"], weeks.Kept["2026-W50"].Ids);
		Assert.Equal(["cluster:1", "cluster:2"], weeks.Kept["2026-W50"].Clusters);
		Assert.Empty(weeks.Kept["2026-W51"].Clusters);
		Assert.Equal(["cluster:3"], weeks.Kept["2026-W52"].Clusters);
		Assert.Equal(weeks.Kept.Keys.Order(), (await home.CategoryWeeksAsync()).Keys.Order());
	}
}
