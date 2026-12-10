using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.Tests.Outside;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (D1; the owner's Silo logs of 6 Dec): Home's Made by Nixie rows were made again on every visit (2.8 s from the index in
/// memory on the owner's library), and the rows already shown were swapped seconds later. The build is kept until something it was
/// made of changes (the index, the day, the switches); a visit with nothing changed shows the same rows, made of nothing new.
/// </summary>
[Collection(CollectionNamesSerial.Name)] // the app's index (SmartCollectionServices.Index) and the Made by Nixie log are static
public sealed class HomeKeptBuild113Tests : IDisposable
{
	private static readonly Guid User = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000113");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-kept113-" + Guid.NewGuid().ToString("N"));
	private readonly System.Reactive.Subjects.Subject<Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage> _messages = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly List<BaseItemDto> _films = [];
	private readonly HashSet<Guid> _watchedOnServer = []; // 1.14 (Major 2): the server's records of these say watched (new records, as a read gives)
	private readonly MemoryStore _settings = new();
	private readonly ManualClock _clock = new();

	static HomeKeptBuild113Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public HomeKeptBuild113Tests()
	{
		_client.SetupGet(x => x.BaseUrl).Returns("http://server");
		_client.SetupGet(x => x.UserId).Returns(User);
		// the lineup's slots at real shape: two themes, Acclaimed, Under 90 minutes
		_films.AddRange(Enumerable.Range(0, 10).Select(i => Film($"Kept heist {i}", 1970 + i, 7.0, 120, ["heist"], ["Crime", "Thriller"])));
		_films.AddRange(Enumerable.Range(0, 10).Select(i => Film($"Kept loop {i}", 1990 + i, 7.2, 115, ["time travel"], ["Science Fiction"])));
		_films.AddRange(Enumerable.Range(0, 10).Select(i => Film($"Kept acclaimed {i}", 1950 + i, 8.0 + (i * 0.09), 130, [], ["Drama"])));
		_films.AddRange(Enumerable.Range(0, 10).Select(i => Film($"Kept short {i}", 2005 + i, 6.8, 80, [], ["Comedy"])));
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies]);
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([movies]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync("40:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto _, int start, int limit, bool _, CancellationToken _) => new BaseItemDtoQueryResult { Items = [.. _films.Skip(start).Take(limit)], TotalRecordCount = _films.Count });
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((IReadOnlyList<Guid> ids, CancellationToken _) => [.. ids.Select(id => Record(_films.First(f => f.Id == id)))]);
		_client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetLatestItems(It.IsAny<BaseItemDto>())).ReturnsAsync([_films[0]]);
	}

	public void Dispose()
	{
		SmartCollectionServices.Index = null;
		TestFolder.Delete(_folder);
	}

	private static BaseItemDto Film(string name, int year, double rating, int minutes, List<string> tags, List<string> genres) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Movie,
		ProductionYear = year,
		CommunityRating = (float)rating,
		CriticRating = 80,
		RunTimeTicks = TimeSpan.FromMinutes(minutes).Ticks,
		Tags = tags,
		Genres = genres,
		ImageTags = new BaseItemDto_ImageTags { AdditionalData = new Dictionary<string, object> { ["Primary"] = "p" + name.Length } },
		BackdropImageTags = ["bd-" + name], // a hero slide each (1.14, Major 2)
		UserData = new UserItemDataDto { Played = false },
	};

	// the server's record of a film now: a new record (never the object a card already holds), watched when _watchedOnServer says so
	private BaseItemDto Record(BaseItemDto film) => !_watchedOnServer.Contains(film.Id!.Value) ? film : new()
	{
		Id = film.Id,
		Name = film.Name,
		Type = film.Type,
		ProductionYear = film.ProductionYear,
		CommunityRating = film.CommunityRating,
		CriticRating = film.CriticRating,
		RunTimeTicks = film.RunTimeTicks,
		Tags = film.Tags,
		Genres = film.Genres,
		ImageTags = film.ImageTags,
		BackdropImageTags = film.BackdropImageTags,
		UserData = new UserItemDataDto { Played = true, PlayCount = 1, PlaybackPositionTicks = 0, LastPlayedDate = ManualClock.Start },
	};

	private HomeViewModel Home(HomeCache cache) =>
		new(_client.Object, _messages, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>()),
			cache, _settings, _clock);

	private int Builds => _client.Invocations.Count(x => x.Method.Name == nameof(IJellyfinClient.GetBoxSets)); // asked by a build alone

	// a visit to Home, the page saved over five minutes ago (its sections asked again): its rows, and each row added to the page
	private async Task<(HomeViewModel Home, List<string> Painted)> Visit(HomeCache cache)
	{
		_clock.Advance(HomeCache.FreshFor + TimeSpan.FromMinutes(1));
		var home = Home(cache);
		var painted = new List<string>();
		home.NixieRows.CollectionChanged += (_, e) => painted.AddRange(e.NewItems?.OfType<NixieHomeRowViewModel>().Select(r => r.Title) ?? []);
		await home.OnNavigatedTo(new object()).WaitAsync(TimeSpan.FromSeconds(20));
		await home.NixieFill.WaitAsync(TimeSpan.FromSeconds(20));
		await home.SpotlightLater.WaitAsync(TimeSpan.FromSeconds(20));
		await home.OnNavigatedFrom();
		return (home, painted);
	}

	[Fact]
	public async Task HomesRows_AreMadeOnce_UntilTheIndexTheDayOrASwitchChanges_AndTheRowsShownAreNeverSwapped()
	{
		var log = new CoreListLogger<HomeKeptBuild113Tests>();
		SmartCollectionCatalog.Log = log;
		try
		{
			using var cache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), _clock);
			using var index = new LibraryIndex(_client.Object, cache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), _clock) { PeopleWanted = () => false };
			SmartCollectionServices.Index = index;
			Assert.NotNull(await index.GetAsync());
			await index.Settled;
			HomeViewModel.ForgetNixieDayForTests();

			// the first visit: the rows made
			var (first, _) = await Visit(cache);
			var rows = first.NixieRows.Select(x => x.Title).ToList();
			Assert.NotEmpty(rows);
			Assert.Equal(1, Builds);

			// the next visit, the same index on the same day: the same rows from the saved page, never made again nor swapped
			var (next, painted) = await Visit(cache);
			Assert.Equal(1, Builds);
			Assert.Equal(rows, next.NixieRows.Select(x => x.Title));
			Assert.Equal(rows, painted); // each row added once, by the saved page
			Assert.Contains(log.Entries, x => x.Message.Contains("the build kept from an earlier visit", StringComparison.Ordinal));

			// a switch: made again, with it
			_settings.SaveSetting(CollectionSettingKeys.HomeRowsOff, "HighlyRated");
			await Visit(cache);
			Assert.Equal(2, Builds);
			await Visit(cache);
			Assert.Equal(2, Builds);

			// the next day: made again (the day's rows)
			_clock.Advance(TimeSpan.FromDays(1));
			await Visit(cache);
			Assert.Equal(3, Builds);
		}
		finally
		{
			SmartCollectionCatalog.Log = MadeByNixieLog.Instance;
		}
	}

	[Fact]
	public async Task ALeadRowMadeWhileHomeShowsTheRowsUnderItsPlace_StaysWithTheOtherNixieRowsThatVisit_AndLeadsFromTheNext()
	{
		// rule 7 (no jump): put in above New films and the other Made by Nixie rows already shown, it pushed them down a row's height
		_films[0].UserData = new UserItemDataDto { Played = true, LastPlayedDate = ManualClock.Start.AddDays(-2) };
		using var cache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), _clock);
		using var index = new LibraryIndex(_client.Object, cache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), _clock) { PeopleWanted = () => false };
		SmartCollectionServices.Index = index;
		Assert.NotNull(await index.GetAsync());
		await index.Settled;
		HomeViewModel.ForgetNixieDayForTests();
		HomeViewModel.ForgetKeptNixieBuild();

		// the first visit (no saved page): New films shows before the build; the personal row stays among the other Nixie rows
		var (first, _) = await Visit(cache);
		var personal = first.NixieRows.Where(x => HomeViewModel.LeadsHome(x.Collection)).Select(x => x.Title).ToList();
		Assert.NotEmpty(personal);
		Assert.NotEmpty(first.RecentItems);
		Assert.Empty(first.LeadNixieRows);
		Assert.Equal(first.NixieRows.Select(x => x.Title), first.LaterNixieRows.Select(x => x.Title));

		// the next visit: the saved page painted with it in the lead, at once, and it stays there
		var (next, _) = await Visit(cache);
		Assert.Equal([personal[0]], next.LeadNixieRows.Select(x => x.Title));
		Assert.DoesNotContain(next.LaterNixieRows, x => x.Title == personal[0]);
		Assert.Equal(next.NixieRows.Count, next.LeadNixieRows.Count + next.LaterNixieRows.Count);
	}

	[Fact]
	public async Task AHeroPickWatchedToTheEnd_LeavesTheHero_AndItsCardSaysWatched_OnTheNextVisit_WithTheBuildKept()
	{
		// 1.14 (the review of D1, Major 2): the cards' records are read again on each visit; a row whose titles stayed kept its cards as they
		// were when a watch state differed, so a pick watched to the end stayed unwatched there and stayed the hero's pick
		_films[0].UserData = new UserItemDataDto { Played = true, LastPlayedDate = ManualClock.Start.AddDays(-2) };
		using var cache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), _clock);
		using var index = new LibraryIndex(_client.Object, cache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), _clock) { PeopleWanted = () => false };
		SmartCollectionServices.Index = index;
		Assert.NotNull(await index.GetAsync());
		await index.Settled;
		HomeViewModel.ForgetNixieDayForTests();
		HomeViewModel.ForgetKeptNixieBuild();

		await Visit(cache); // the build made
		var (before, _) = await Visit(cache); // the lead row from the saved page, and its pick in the hero
		var pick = Assert.Single(before.Hero, x => x.IsPick);
		var builds = Builds;

		// watched to the end, elsewhere (no message reached this Home): the server's record says so
		_watchedOnServer.Add(pick.Dto.Id!.Value);
		var (after, _) = await Visit(cache);

		Assert.Equal(builds, Builds); // the build kept: only the cards' records were read again
		var card = after.NixieRows.SelectMany(x => x.Items).First(x => x.Id == pick.Dto.Id);
		Assert.True(card.Dto.UserData?.Played, "the card still says unwatched");
		Assert.DoesNotContain(after.Hero, x => x.Dto.Id == pick.Dto.Id);
		Assert.Single(after.Hero, x => x.IsPick); // the row's next new title is the pick
	}
}
