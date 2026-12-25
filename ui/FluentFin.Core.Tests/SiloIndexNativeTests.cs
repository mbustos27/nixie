using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S3): the library index on a native Silo sign-in (<see cref="LibraryIndex.NativeIndex"/>): its titles are Silo's catalog,
/// whose pages carry Silo's facts too, so 1.10's second, native whole read is never made; what was added comes by <c>-added_at</c>; the cards
/// by id are answered from it; the people come by id, the titles most worth it first, under the hour's cap; and no signed picture address is
/// saved with it (only the artwork's key).
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloIndexNativeTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silo111-index-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;

	static SiloIndexNativeTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloIndexNativeTests() => _homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	/// <summary>The app's client as the index sees it on a native sign-in: the index's reads are the Silo client's; the views (S2's) a stand-in.</summary>
	private static Mock<IJellyfinClient> Signed(SiloClient silo)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(silo.BaseUrl);
		client.SetupGet(x => x.UserId).Returns(silo.UserId);
		client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([SiloIndexReadsTests.MoviesLibrary, SiloIndexReadsTests.ShowsLibrary]);
		client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).Returns((CancellationToken t) => silo.GetIndexCheck(t));
		client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns((BaseItemDto l, int s, int n, bool w, CancellationToken t) => silo.GetLibraryIndexPage(l, s, n, w, t));
		client.Setup(x => x.GetLibraryIndexPageSavedSince(It.IsAny<BaseItemDto>(), It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns((BaseItemDto l, DateTimeOffset since, int s, int n, bool w, CancellationToken t) => silo.GetLibraryIndexPageSavedSince(l, since, s, n, w, t));
		client.Setup(x => x.GetLibraryTitleCount(It.IsAny<BaseItemDto>(), It.IsAny<CancellationToken>())).Returns((BaseItemDto l, CancellationToken t) => silo.GetLibraryTitleCount(l, t));
		client.Setup(x => x.GetPlayedEpisodesPage(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns((int s, int n, bool w, CancellationToken t) => silo.GetPlayedEpisodesPage(s, n, w, t));
		client.Setup(x => x.GetPlayedLatelyPage(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns((int s, int n, CancellationToken t) => silo.GetPlayedLatelyPage(s, n, t));
		client.Setup(x => x.GetFavoritesPage(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns((int s, int n, CancellationToken t) => silo.GetFavoritesPage(s, n, t));
		client.Setup(x => x.GetPlayedEpisodeCount(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns((Guid id, CancellationToken t) => silo.GetPlayedEpisodeCount(id, t));
		client.Setup(x => x.GetUserDataByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).Returns((IReadOnlyList<Guid> ids, CancellationToken t) => silo.GetUserDataByIds(ids, t));
		client.Setup(x => x.GetPeopleByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).Returns((IReadOnlyList<Guid> ids, CancellationToken t) => silo.GetPeopleByIds(ids, t));
		client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		client.Setup(x => x.GetPlaylists(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		return client;
	}

	private LibraryIndex Index(Mock<IJellyfinClient> client, SiloClient? silo, bool people = false, bool wholeAgain = false) =>
		new(client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System)
		{
			PeopleWanted = () => people,
			RecsWanted = () => false,
			NativeIndex = () => silo,
			NativePause = (_, _) => Task.CompletedTask,
			PeopleKeptEvery = TimeSpan.FromHours(1),
			WholeReadEvery = wholeAgain ? TimeSpan.Zero : LibraryIndex.FreshFor,
		};

	private static async Task Until(Func<bool> done, string what)
	{
		for (var i = 0; i < 400 && !done(); i++)
		{
			await Task.Delay(25);
		}

		Assert.True(done(), what);
	}

	[Fact]
	public async Task AWholeRead_TakesSilosFactsFromTheTitlesOwnPages_MakesNoSecondNativeRead_AndSavesNoPictureAddress()
	{
		var fake = new FakeSilo().WithFilms(450).WithShows(40);
		var finished = DateTimeOffset.Parse("2026-11-30T20:00:00Z");
		fake.PlayedFilms.Add("movie-tmdb-1003");
		fake.Finished.Add(("movie-tmdb-1003", finished));
		var silo = await SiloIndexReadsTests.Client(fake);
		var client = Signed(silo);
		using var index = Index(client, silo);
		silo.IndexLookup = index.Known;

		var read = await index.GetAsync();
		await Until(() => fake.Asked.Contains("/api/v2/user/libraries"), "the box sets' step behind the titles");

		Assert.Equal(490, read!.Entries.Count);
		Assert.Equal(490, read.Silo!.Facts.Count);
		Assert.NotEqual(default, read.Silo.WholeAt);
		Assert.Equal(fake.AddedOf(449), read.Silo.NewestAdded);
		Assert.Contains("heist", read.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(7)).Tags); // the facts laid over
		Assert.Equal(88f, read.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(7)).Critic);
		// the review's item 1: a played film keeps its last play (a list card has none), from the finished list the pass read anyway
		var played = read.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(3));
		Assert.Equal((true, (DateTimeOffset?)finished, 1), (played.Played, played.LastPlayed, played.PlayCount));
		Assert.Equal(1, fake.ProgressRequests("completed")); // read once for the played episodes and the films
		Assert.True(read.PeopleByAnchors);
		// the titles' pages (3 + 1), the check: and no read of the whole catalog (type=video) besides
		Assert.Equal(4, fake.Asked.Count(x => x.StartsWith("/api/v2/catalog?library_id=", StringComparison.Ordinal) && x.Contains("limit=200", StringComparison.Ordinal)));
		Assert.All(fake.Asked.Where(x => x.Contains("type=video", StringComparison.Ordinal)), x => Assert.Equal("/api/v2/catalog?type=video&sort=-added_at&limit=1", x));

		// the cards by id: from the index, no request; the read's own last steps (ratings, the seasonal picks) are over first
		await index.Settled;
		var asked = fake.Asked.Count;
		using (ServerImages.SiloForTests(silo.Artwork!)) // the pictures the whole read's pages noted
		{
			var cards = await silo.GetItemsByIds([SiloIndexReadsTests.Film(3), SiloIndexReadsTests.Show(5)]);
			Assert.Equal(["Film 3", "Show 5"], cards!.Select(x => x.Name));
		}

		Assert.Equal(0, fake.DetailRequests); // no title read again
		Assert.Equal(1, fake.Asked.Count - asked); // the page under way (the finished one is kept two minutes)

		// saved: the artwork's key, never a signed address
		using var again = Index(client, silo);
		var saved = await again.SavedAsync();
		Assert.Equal(490, saved!.Silo!.Facts.Count);
		await again.Settled.WaitAsync(TimeSpan.FromSeconds(30)); // 1.23.6: nothing of this index is still being saved while its files are read (a loaded run found the save's own file open)
		var files = Directory.GetFiles(Path.Combine(_folder, "LibraryIndex"), "*", SearchOption.AllDirectories).Select(File.ReadAllText).ToList();
		Assert.Contains(files, x => x.Contains(SiloArtwork.TagOf(fake.PosterOf(7)), StringComparison.Ordinal)); // the key
		Assert.DoesNotContain(files, x => x.Contains("sig=", StringComparison.Ordinal) || x.Contains("exp=", StringComparison.Ordinal));
	}

	[Fact]
	public async Task RWithinTheDay_ReadsWhatWasAdded_ByAddedAt_WithItsFacts_AndNoWholeRead()
	{
		var fake = new FakeSilo().WithFilms(450).WithShows(40);
		var silo = await SiloIndexReadsTests.Client(fake);
		var client = Signed(silo);
		using var index = Index(client, silo);
		var first = await index.GetAsync();
		await Until(() => fake.Asked.Contains("/api/v2/user/libraries"), "the first read's steps");

		var added = fake.AddFilm(DateTimeOffset.UtcNow);
		var pagesBefore = fake.Asked.Count(x => x.Contains("limit=200", StringComparison.Ordinal) && x.StartsWith("/api/v2/catalog?library_id=", StringComparison.Ordinal));
		var after = await index.RefreshAsync();

		Assert.Equal(491, after!.Entries.Count);
		var film = SiloIndexReadsTests.Film(added);
		Assert.Contains("heist", after.Entries.Single(x => x.Id == film).Tags);
		Assert.Equal(71f, after.Silo!.Facts[film].Critic);
		Assert.Equal(first!.Silo!.WholeAt, after.Silo.WholeAt); // no whole read: the day's
		Assert.True(after.Silo.DeltaAt > first.Silo.DeltaAt);
		// one page per library, read to the first title older than the last read (less its margin)
		Assert.Equal(2, fake.Asked.Count(x => x.Contains("limit=200", StringComparison.Ordinal) && x.StartsWith("/api/v2/catalog?library_id=", StringComparison.Ordinal)) - pagesBefore);
	}

	// 1.22 (collections): 98,144 titles lost their keywords in one whole read on 10 December 2026, when the server stopped sending them
	[Theory]
	[InlineData(true)] // the day's whole read
	[InlineData(false)] // a read of what was added
	public async Task AServerThatStopsSendingKeywords_TakesNoneAway(bool whole)
	{
		var fake = new FakeSilo().WithFilms(20);
		var silo = await SiloIndexReadsTests.Client(fake);
		var client = Signed(silo);
		client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([SiloIndexReadsTests.MoviesLibrary]);
		using var index = Index(client, silo, wholeAgain: whole);
		var added = fake.AddFilm(DateTimeOffset.UtcNow);
		var first = await index.GetAsync();
		await index.Settled;
		Assert.Contains("heist", first!.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(added)).Tags);

		var next = fake.AddFilm(DateTimeOffset.UtcNow);
		fake.DropKeywords();
		var again = await index.RefreshAsync();

		Assert.Equal(22, again!.Entries.Count);
		Assert.Equal(whole, again.Silo!.WholeAt > first.Silo!.WholeAt);
		Assert.Contains("heist", again.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(added)).Tags); // read again without them
		Assert.Empty(again.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(next)).Tags); // new, and sent without
		Assert.Equal(["heist"], again.Silo.Facts[SiloIndexReadsTests.Film(added)].Keywords!);
	}

	[Fact]
	public async Task ThePeople_AreAskedById_PlayedThenFavouritesThenNewest_ThePeopleSlotsWaitOnlyForThose_AndTheRestStaysToAsk()
	{
		var fake = new FakeSilo().WithFilms(800);
		fake.PlayedFilms.Add("movie-tmdb-1013");
		fake.Finished.Add(("movie-tmdb-1013", DateTimeOffset.Parse("2026-11-30T20:00:00Z")));
		fake.Favorite(SiloIndexReadsTests.Film(21));
		var silo = await SiloIndexReadsTests.Client(fake);
		var client = Signed(silo);
		client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([SiloIndexReadsTests.MoviesLibrary]);
		using var index = Index(client, silo, people: true);
		IndexSnapshot? last = null;
		index.Changed += (_, snapshot) => last = snapshot;

		var titles = await index.GetAsync();
		Assert.True(titles!.PeopleDue); // a first read: every title's people to ask
		await Until(() => last is { PeopleToAsk.Count: 500 }, "the people step's first hour");

		var details = fake.Asked.Where(x => x.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal)).ToList();
		Assert.Equal(SiloIndexReads.DetailsPerHour - SiloIndexReads.DetailsForPages, details.Count); // 1.21.1: the rest is the cards' on screen
		var firstAsked = details.Take(SiloIndexReads.DetailsAtOnce).Select(x => x["/api/v2/catalog/items/".Length..]).ToList(); // asked 4 at once
		Assert.Contains("movie-tmdb-1013", firstAsked); // the played
		Assert.Contains("movie-tmdb-1021", firstAsked); // the favourite
		var people = last!.Entries.ToDictionary(x => x.Id);
		Assert.Equal(["Director 13", "Actor 13a", "Actor 13b"], people[SiloIndexReadsTests.Film(13)].People.Select(x => x.Name));
		Assert.Equal(["Director 799", "Actor 799a", "Actor 799b"], people[SiloIndexReadsTests.Film(799)].People.Select(x => x.Name)); // the newest next
		Assert.Equal(SiloIndexReadsTests.Film(501), last.PeopleToAsk[0]); // the newest of those left, for the next hour
		Assert.False(last.PeopleDue);
		Assert.True(last.PeopleCovered); // the review's item 4: the people slots are made now (the anchors' people are in), not in days
		Assert.DoesNotContain(fake.Asked, x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal) && !x.Contains("library_id=", StringComparison.Ordinal)
			&& !x.EndsWith("limit=1", StringComparison.Ordinal)); // no list read for people
	}

	// 1.21.1: the box sets are asked just before the people, from the same share of the hour: 300 of them left the people none
	[Fact]
	public async Task TheBoxSets_LeaveThePeoplePassMostOfItsHour()
	{
		var fake = new FakeSilo().WithFilms(800);
		fake.Libraries = """{"items":[{"id":"1","name":"Movies","type":"movies","box_sets_enabled":true}]}""";
		var silo = await SiloIndexReadsTests.Client(fake);
		var client = Signed(silo);
		client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([SiloIndexReadsTests.MoviesLibrary]);
		using var index = Index(client, silo, people: true);

		await index.GetAsync();
		await Until(() => fake.DetailRequests >= 200, "the people asked behind the box sets");
		await index.Settled;

		Assert.Equal(SiloCatalogRead.BoxSetLookupsPerDay, fake.Asked.Count(x => x.EndsWith("/box-set", StringComparison.Ordinal)));
		Assert.Equal(SiloIndexReads.DetailsPerHour - SiloIndexReads.DetailsForPages - SiloCatalogRead.BoxSetLookupsPerDay, fake.DetailRequests);
	}

	[Fact]
	public async Task AnIndexWithItsPeople_KeepsThem_ThroughANativeWholeRead_OnlyTheNewTitlesAsked_AndANativeSignInOpensTheLayersIndex()
	{
		var fake = new FakeSilo().WithFilms(50);
		var silo = await SiloIndexReadsTests.Client(fake);
		var client = Signed(silo);
		client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([SiloIndexReadsTests.MoviesLibrary]);
		using var index = Index(client, silo, people: true, wholeAgain: true);
		IndexSnapshot? last = null;
		index.Changed += (_, snapshot) => last = snapshot;
		await index.GetAsync();
		await Until(() => last is { PeopleDue: false, PeopleToAsk.Count: 0, HasPeople: true } && fake.DetailRequests == 50, "every title's people");

		fake.AddFilm(DateTimeOffset.UtcNow);
		fake.AddFilm(DateTimeOffset.UtcNow);
		last = null;
		var again = await index.RefreshAsync(); // a whole read again (the day's)
		await Until(() => last is { PeopleToAsk.Count: 0 } && last.Entries.Count == 52 && fake.DetailRequests == 52, "the new titles' people");

		Assert.Equal(52, fake.DetailRequests); // the 50 lent (PlanFor), the 2 new asked
		Assert.Equal(["Director 0", "Actor 0a", "Actor 0b"], last!.Entries.Single(x => x.Id == SiloIndexReadsTests.Film(0)).People.Select(x => x.Name));

		// S1's rule: a native sign-in's files go under the saved server's own address (the layer's for a server added through it in 1.10),
		// with the layer's user id (the profile's): the same index key, so the same index, people and all
		var native = "http://silo-s3-native-" + Guid.NewGuid().ToString("N");
		var layer = "http://silo-s3-layer-" + Guid.NewGuid().ToString("N");
		try
		{
			HomeCache.FilesUnder(native, layer);
			Assert.Equal(HomeCache.FileKey(layer, silo.UserId), HomeCache.FileKey(native, silo.UserId));
		}
		finally
		{
			HomeCache.FilesUnder(native, native);
		}
	}
}
