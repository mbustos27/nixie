using System.Collections.Specialized;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S2): <see cref="SiloClient"/>'s catalog members on Silo's own API, over a test-only Silo (<see cref="FakeSiloCatalog"/>)
/// answering the QA server's real answers: which reads each member asks, what it answers, the budget (busy pauses, pages first), the
/// session's start and end, and that no signed URL or path's query reaches the log.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloClientCatalogTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-siloclient-" + Guid.NewGuid().ToString("N"));
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly FakeSiloCatalog _fake = new();
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private readonly List<TimeSpan> _waited = [];
	private readonly SiloClient _client;

	private static readonly Guid Movies = SiloIds.Compat(SiloIdKind.Library, "1");
	private static readonly Guid Shows = SiloIds.Compat(SiloIdKind.Library, "2");
	private static readonly Guid Amelie = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-194");
	private static readonly Guid Zone = SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587");
	private static readonly Guid ZoneOne = SiloIds.Compat(SiloIdKind.Season, "season-tvdb-73587-1");
	private static readonly Guid Pilot = SiloIds.Compat(SiloIdKind.Item, "episode-tvdb-73587-1-1");
	private static readonly Guid Tautou = SiloIds.Compat(SiloIdKind.Person, "154015672245267565");

	public SiloClientCatalogTests()
	{
		_budget.Delay = (wait, _) =>
		{
			_waited.Add(wait);
			return Task.CompletedTask;
		};
		_fake.Route("/api/v2/user/libraries", "user-libraries")
			.Route("/api/v2/catalog/search/capabilities", "search-capabilities")
			.Route("/api/v2/catalog/items/movie-tmdb-194", "item-movie")
			.Route("/api/v2/catalog/items/series-tvdb-73587", "item-series")
			.Route("/api/v2/catalog/items/season-tvdb-73587-1", "item-season")
			.Route("/api/v2/catalog/items/episode-*", "item-episode")
			.Route("/api/v2/catalog/items/season-*", "season-episodes")
			.Route("/api/v2/catalog/series/series-tvdb-73587/seasons", "series-seasons")
			.Route("/api/v2/catalog/people/154015672245267565", "person")
			.Route("/api/v2/catalog/people", "people-search")
			.Route("/api/v2/catalog/filters", "filters-movies")
			.Route("/api/v2/recommendations/similar/*", "similar")
			.Route("/api/v2/catalog/items/movie-tmdb-194/collections", "item-collections")
			.Route("/api/v2/catalog", (path, query) =>
				query["source"] == "person" ? SiloFixtures.Fixture("catalog-person")
				: query["q"] is not null && query["library_id"] == "2" ? SiloFixtures.Fixture("catalog-series-p1")
				: query["q"] is not null && query["library_id"] is not null ? SiloFixtures.Fixture("catalog-empty")
				: query["q"] is not null ? SiloFixtures.Fixture("search-q")
				: SiloFixtures.Fixture("catalog-movies-p1"));
		_client = new SiloClient(_log);
		_client.BeginCatalog(_fake.Read, _budget, new SiloIds(_folder, "qa-server"), usePictures: false);
	}

	public void Dispose()
	{
		_client.EndCatalog();
		TestFolder.Delete(_folder);
	}

	private int AskedFor(string start) => _fake.Asked.Count(x => x.StartsWith(start, StringComparison.Ordinal));

	[Fact]
	public async Task BeforeASession_EveryReadIsNothing_AndNoRequest()
	{
		var fake = new FakeSiloCatalog();
		var client = new SiloClient();
		Assert.Empty(await client.GetUserViews());
		Assert.Null(await client.GetUserViewsOrNull());
		Assert.Null(await client.GetItem(Amelie));
		Assert.Null(await client.Search("heat"));
		Assert.Empty(await client.GetAncestors(Amelie));
		Assert.Empty(await client.GetLocalTrailers(Amelie));
		Assert.Empty(fake.Asked);
	}

	[Fact]
	public async Task TheViews_AreReadOnce_AndKept()
	{
		var views = await _client.GetUserViews();
		Assert.Equal(["Movies", "Shows", "Anime"], views.Select(x => x.Name));
		await _client.GetUserViewsOrNull();
		await foreach (var _ in _client.GetUserLibraries())
		{
		}

		Assert.Equal(1, AskedFor("/api/v2/user/libraries"));
	}

	[Fact]
	public async Task AFailedViewsRead_IsNull_AndTheGoodOneAfterIt_TellsTheBar()
	{
		var heard = 0;
		_client.UserViewsChanged += (_, _) => heard++;
		_fake.Route("/api/v2/user/libraries", (_, _) => throw new SiloException(SiloFailure.Unreachable));
		Assert.Null(await _client.GetUserViewsOrNull());
		_fake.Route("/api/v2/user/libraries", "user-libraries");
		Assert.Equal(3, (await _client.GetUserViewsOrNull())!.Count);
		Assert.Equal(1, heard);
	}

	[Fact]
	public async Task ALibraryPage_IsTheCatalogByLibraryAndType_AtTheListSize_WithTheTotal()
	{
		_fake.List = FakeSiloCatalog.Films(130);
		var library = (await _client.GetUserViews())[0];
		var page = await _client.GetLibraryItems(library, 0, 100, withTotal: true);
		Assert.NotNull(page);
		Assert.Equal(100, page.Items!.Count);
		Assert.Equal(130, page.TotalRecordCount);
		var asked = _fake.Asked.Last(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal));
		Assert.Contains("library_id=1", asked, StringComparison.Ordinal);
		Assert.Contains("type=movie", asked, StringComparison.Ordinal);
		Assert.Contains("sort=title", asked, StringComparison.Ordinal);
		Assert.Contains("image_size=medium", asked, StringComparison.Ordinal);
		Assert.Contains("limit=100", asked, StringComparison.Ordinal);
		Assert.All(page.Items, x => Assert.Equal(Movies, x.ParentId));
	}

	// Nixie 1.21 (shuffle): a library of no kind the index doesn't hold
	[Theory]
	[InlineData(60, 1)]
	[InlineData(5000, 2)]
	public async Task AMixedLibrarysShuffle_IsAStretchOfItsTitles_InTwoRequestsHoweverBig(int titles, int requests)
	{
		_fake.List = FakeSiloCatalog.Films(titles);
		var library = new BaseItemDto { Id = (await _client.GetUserViews())[0].Id, Type = BaseItemDto_Type.CollectionFolder };
		Assert.Equal(Math.Min(100, titles), (await _client.GetShuffleTitles(library, 100))!.Count);
		var asked = _fake.Asked.Where(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)).ToList();
		Assert.InRange(asked.Count, 1, requests); // the stretch can be the first one
		Assert.All(asked, x => Assert.Contains("type=video", x, StringComparison.Ordinal));
	}

	[Theory]
	[InlineData(1000, 1100)] // the next stretch has some
	[InlineData(0, 100)]
	public async Task AMixedLibrarysShuffle_AStretchAllWatched_IsReadOnceMoreFromAnotherPlace(int place, int next)
	{
		_fake.List = FakeSiloCatalog.Films(5000);
		for (var i = 0; i < 5000; i++)
		{
			_fake.List[i]["user_state"]!["played"] = i < next || i >= next + 100;
		}

		var picks = new Queue<int>([place, 0]);
		_client.ShufflePlace = _ => picks.Dequeue();
		var library = new BaseItemDto { Id = (await _client.GetUserViews())[0].Id, Type = BaseItemDto_Type.CollectionFolder };
		var titles = await _client.GetShuffleTitles(library, 100);
		Assert.Equal($"Title {next:D5}", titles![0].Name);
		Assert.InRange(_fake.Asked.Count(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)), 2, 3);
	}

	[Fact]
	public async Task AMixedLibrarysShuffle_SiloCouldNotAnswer_IsNull()
	{
		var library = new BaseItemDto { Id = (await _client.GetUserViews())[0].Id, Type = BaseItemDto_Type.CollectionFolder };
		_fake.Route("/api/v2/catalog", (_, _) => throw new SiloException(SiloFailure.Unreachable));
		Assert.Null(await _client.GetShuffleTitles(library, 100));
	}

	// Nixie 1.12.3 (the review's Major): a library's pages in the sort it shows, where Silo's catalog sorts by it (one term)
	[Theory]
	[InlineData(ItemSortBy.DateCreated, SortOrder.Descending, "sort=-added_at")]
	[InlineData(ItemSortBy.DateCreated, SortOrder.Ascending, "sort=added_at")]
	[InlineData(ItemSortBy.Name, SortOrder.Descending, "sort=-title")]
	// a title can lack these, and where Silo puts it isn't known to be the library's: by title, sorted on the PC
	[InlineData(ItemSortBy.PremiereDate, SortOrder.Ascending, "sort=title")]
	[InlineData(ItemSortBy.Runtime, SortOrder.Ascending, "sort=title")]
	[InlineData(ItemSortBy.CommunityRating, SortOrder.Descending, "sort=title")]
	[InlineData(ItemSortBy.CriticRating, SortOrder.Descending, "sort=title")]
	[InlineData(ItemSortBy.PlayCount, SortOrder.Descending, "sort=title")]
	[InlineData(ItemSortBy.DatePlayed, SortOrder.Descending, "sort=title")]
	public async Task ALibraryPageInASort_IsAskedInSilosTerm_OrByTitleWhereSiloHasNone(ItemSortBy key, SortOrder order, string term)
	{
		_fake.List = FakeSiloCatalog.Films(30);
		var library = (await _client.GetUserViews())[0];
		Assert.NotNull(await _client.GetLibraryItems(library, new LibraryOrder(key, order), 0, 100, withTotal: true));
		var asked = _fake.Asked.Last(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal));
		Assert.Contains(term + "&", asked, StringComparison.Ordinal);
		Assert.Equal(term != "sort=title", _client.SortsLibraryBy(key));
	}

	[Fact]
	public void NixiesOwnSorts_AreNeverSilos()
	{
		Assert.False(_client.SortsLibraryBy(ViewModels.LibraryBrowse.MyRating));
		Assert.False(_client.SortsLibraryBy(ViewModels.LibraryBrowse.WatchlistOrder));
		Assert.False(_client.SortsLibraryBy(ItemSortBy.DatePlayed));
		Assert.False(_client.SortsLibraryBy(ItemSortBy.PlayCount));
		Assert.True(_client.SortsLibraryBy(ItemSortBy.DateCreated));
		Assert.True(_client.SortsLibraryBy(ItemSortBy.Name));
	}

	[Fact]
	public async Task ASortSiloRefuses_FallsBackToTheTitle_ForThatSignIn_AndIsSaidNotSorted()
	{
		_fake.Route("/api/v2/catalog", (_, query) => query["sort"] == "-added_at"
			? throw new SiloException(SiloFailure.Other, 422, code: "invalid_sort_field")
			: SiloFixtures.Fixture("catalog-movies-p1"));
		var library = (await _client.GetUserViews())[0];
		Assert.True(_client.SortsLibraryBy(ItemSortBy.DateCreated));
		var page = await _client.GetLibraryItems(library, new LibraryOrder(ItemSortBy.DateCreated, SortOrder.Descending), 0, 100, withTotal: true);
		Assert.NotNull(page);
		Assert.NotEmpty(page.Items!);
		var catalog = _fake.Asked.Where(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)).ToList();
		var refused = catalog.FindIndex(x => x.Contains("sort=-added_at&", StringComparison.Ordinal));
		Assert.Single(catalog, x => x.Contains("sort=-added_at&", StringComparison.Ordinal)); // asked once
		Assert.True(refused >= 0 && refused < catalog.Count - 1);
		Assert.All(catalog[(refused + 1)..], x => Assert.Contains("sort=title&", x, StringComparison.Ordinal)); // then by title, in the same read
		Assert.False(_client.SortsLibraryBy(ItemSortBy.DateCreated)); // the library page sorts its pages then
		Assert.True(_client.SortsLibraryBy(ItemSortBy.Name)); // the others are still asked
		Assert.Contains(_log.Entries, x => x.Message.Contains("refused the sort added_at", StringComparison.Ordinal));

		// the next page of that read, and the next read, by title: no refusal asked twice
		await _client.GetLibraryItems(library, new LibraryOrder(ItemSortBy.DateCreated, SortOrder.Descending), 0, 100, withTotal: true);
		Assert.Contains("sort=title&", _fake.Asked.Last(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)), StringComparison.Ordinal);

		// another sign-in asks again
		_client.EndCatalog();
		_client.BeginCatalog(_fake.Read, _budget, new SiloIds(_folder, "qa-server"), usePictures: false);
		Assert.True(_client.SortsLibraryBy(ItemSortBy.DateCreated));
	}

	[Fact]
	public async Task AFilmsPage_IsItsDetailAtTheLargeSize_InTheLibraryItWasReadIn()
	{
		await _client.GetLibraryItems((await _client.GetUserViews())[0], 0, 100, withTotal: true);
		var movie = await _client.GetItem(Amelie);
		Assert.NotNull(movie);
		Assert.Equal("Amélie", movie.Name);
		var asked = _fake.Asked.Last(x => x.StartsWith("/api/v2/catalog/items/movie-tmdb-194", StringComparison.Ordinal));
		Assert.Contains("image_size=large", asked, StringComparison.Ordinal);
		Assert.Contains("library_id=1", asked, StringComparison.Ordinal);

		// its trailers and folders come from the page just read: no request more
		var before = _fake.Asked.Count;
		Assert.Empty(await _client.GetLocalTrailers(Amelie));
		var folders = await _client.GetAncestors(Amelie);
		Assert.Equal(Movies, Assert.Single(folders).Id);
		Assert.Equal(before, _fake.Asked.Count);
	}

	[Fact]
	public async Task AnItemSiloDoesntKnow_IsNull()
	{
		Assert.Null(await _client.GetItem(SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-999999")));
		Assert.Null(await _client.GetItem(Guid.NewGuid())); // not a Silo id at all: nothing asked
		Assert.Single(_fake.Asked);
	}

	[Fact]
	public async Task WhetherSiloHasATitle_IsAskedOfSilo_AndNoAnswerIsNotANo()
	{
		Assert.True(await _client.IsThereAsync(Amelie));
		Assert.False(await _client.IsThereAsync(SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-999999")));
		Assert.Equal(2, AskedFor("/api/v2/catalog/items/"));
		_budget.HoldFor(TimeSpan.FromMinutes(2));
		Assert.Null(await _client.IsThereAsync(Amelie));
	}

	[Fact]
	public async Task AShow_ItsSeasons_ASeasonsEpisodes_AndEveryEpisodeInPlayOrder()
	{
		var seasons = await _client.GetItems(new BaseItemDto { Id = Zone, Type = BaseItemDto_Type.Series, Name = "The Twilight Zone" });
		Assert.Equal([0, 1, 2], seasons!.Items!.Select(x => x.IndexNumber!.Value).Take(3));
		var episodes = await _client.GetItems(new BaseItemDto { Id = ZoneOne, Type = BaseItemDto_Type.Season });
		Assert.Equal(3, episodes!.Items!.Count);
		Assert.All(episodes.Items, x => Assert.Equal(Zone, x.SeriesId));
		Assert.All(episodes.Items, x => Assert.Equal("The Twilight Zone", x.SeriesName)); // the show's name, from its seasons' read
		Assert.Contains(_fake.Asked, x => x.StartsWith("/api/v2/catalog/items/season-tvdb-73587-1/episodes", StringComparison.Ordinal));

		var all = await _client.GetSeriesEpisodes(Zone);
		Assert.Equal(seasons.Items!.Count * 3, all!.Items!.Count); // one read of each season's episodes
		Assert.DoesNotContain(_fake.Asked, x => x.StartsWith("/api/v2/catalog/items/series-tvdb-73587/episodes", StringComparison.Ordinal)); // 404 on Silo
	}

	// Nixie 1.23.1: Silo's episode rows carry no dates, so of two episodes under way only Silo knows which was played last: the
	// series' own play_content_id, read beside its seasons, is what a show's Play starts
	[Theory]
	[InlineData("episode-tvdb-73587-1-2", true)]
	[InlineData("series-tvdb-73587", false)]   // it names the series itself: no answer, the rows decide
	[InlineData(null, false)]                  // the read fails: the same
	public async Task AShowsEpisodes_CarryTheEpisodeSiloPlaysNext_AndThatIsWhereItsPlayStarts(string? named, bool followed)
	{
		var detail = JsonNode.Parse(SiloFixtures.Text("item-series"))!.AsObject();
		detail["play_content_id"] = named;
		_fake.Route("/api/v2/catalog/items/series-tvdb-73587", (_, _) => named is null ? throw new SiloException(SiloFailure.Unreachable) : JsonDocument.Parse(detail.ToJsonString()));

		var all = (await _client.GetSeriesEpisodes(Zone))!.Items!;

		// the fixture's rows: episode 1 of each season under way, the others not started, none dated
		var second = all.FindIndex(x => x.Id == SiloIds.Compat(SiloIdKind.Item, "episode-tvdb-73587-1-2"));
		var lastUnderWay = all.FindLastIndex(x => x.UserData?.PlaybackPositionTicks > 0);
		Assert.True(second >= 0 && lastUnderWay > second);
		Assert.All(all, x => Assert.Null(x.UserData?.LastPlayedDate));
		Assert.Equal(followed ? second : lastUnderWay, ItemPlay.StartIndex(all));
		Assert.Equal(1, AskedFor("/api/v2/catalog/items/series-tvdb-73587?"));
	}

	[Theory]
	[InlineData(-1, 0)]
	[InlineData(4, 1)]
	[InlineData(4, 2)]
	[InlineData(-2, 2)]
	public async Task ALongShowsEpisodes_AreReadAFewSeasonsAtOnce_InPlayOrder_AndASeasonThatFailsTwiceIsLeftOut(int failing, int failures)
	{
		// Nixie 1.14 (1.13's known issue, BH-113 m2): one season after another, a long show's list outlasted the player's 20 s wait for it
		const int Seasons = 8;
		var failed = new int[Seasons];
		var season =JsonNode.Parse(SiloFixtures.Text("series-seasons"))!["items"]![1]!;
		var episode = JsonNode.Parse(SiloFixtures.Text("season-episodes"))!["items"]![0]!;
		JsonNode Of(JsonNode model, Action<JsonObject> set)
		{
			var copy = model.DeepClone().AsObject();
			set(copy);
			return copy;
		}

		var seasons = new JsonObject { ["items"] = new JsonArray([.. Enumerable.Range(0, Seasons).Select(n => Of(season, x =>
		{
			x["content_id"] = $"season-tvdb-73587-{n}";
			x["season_number"] = n;
			x["title"] = $"Season {n}";
		}))]) };
		_fake.Route("/api/v2/catalog/series/series-tvdb-73587/seasons", (_, _) => JsonDocument.Parse(seasons.ToJsonString()))
			.Route("/api/v2/catalog/items/season-*", (path, _) =>
			{
				var n = int.Parse(path.Split('/')[5]["season-tvdb-73587-".Length..], System.Globalization.CultureInfo.InvariantCulture);
				// failing -2: every season; failures: how many of its asks fail (2: both, so it is left out)
				if ((n == failing || failing == -2) && Interlocked.Increment(ref failed[n]) <= failures)
				{
					throw new SiloException(SiloFailure.Other, 500, code: "internal");
				}

				return JsonDocument.Parse(new JsonObject { ["items"] = new JsonArray([.. Enumerable.Range(1, 2).Select(e => Of(episode, x =>
				{
					x["content_id"] = $"episode-tvdb-73587-{n}-{e}";
					x["season_number"] = n;
					x["episode_number"] = e;
				}))]) }.ToJsonString());
			});
		var inFlight = 0;
		var most = 0;
		async Task<JsonDocument> Slow(string path, CancellationToken cancellationToken)
		{
			if (!path.Contains("/episodes", StringComparison.Ordinal))
			{
				return await _fake.Read(path, cancellationToken);
			}

			var now = Interlocked.Increment(ref inFlight);
			InterlockedMax(ref most, now);
			try
			{
				await Task.Delay(40, cancellationToken);
				return await _fake.Read(path, cancellationToken);
			}
			finally
			{
				Interlocked.Decrement(ref inFlight);
			}
		}

		var folder = _folder + "-slow";
		var client = new SiloClient(_log);
		client.BeginCatalog(Slow, _budget, new SiloIds(folder, "qa-server"), usePictures: false);
		try
		{
			var all = await client.GetSeriesEpisodes(Zone);

			Assert.Equal(SiloClient.SeasonsAtOnce, most); // a few at once, never more
			var asked = _fake.Asked.Where(x => x.Contains("/episodes", StringComparison.Ordinal)).ToList();
			if (failing == -2)
			{
				Assert.Null(all); // none came: a failure (the player then asks again, MpvQueue)
				Assert.Equal(2 * Seasons, asked.Count);
				return;
			}

			// the review's Minor 2: a season that failed once comes on its second ask; one that failed twice is left out, and the later
			// seasons are read (the list used to end at it: an episode of season 6 had "No next episode")
			var read = Enumerable.Range(0, Seasons).Where(n => !(n == failing && failures >= 2));
			Assert.Equal(read.SelectMany(n => new[] { $"S{n}E1", $"S{n}E2" }), all!.Items!.Select(x => $"S{x.ParentIndexNumber}E{x.IndexNumber}"));
			Assert.Equal(failing >= 0 && failures >= 2, all.TotalRecordCount > all.Items!.Count); // and the count says that not all came (Watch together)
			Assert.Equal(Seasons + (failing >= 0 ? 1 : 0), asked.Count); // a failing season asked once more, no other
			Assert.Contains(asked, x => x.Contains("season-tvdb-73587-7/", StringComparison.Ordinal));
		}
		finally
		{
			client.EndCatalog();
			TestFolder.Delete(folder);
		}

		static void InterlockedMax(ref int target, int value)
		{
			for (var seen = Volatile.Read(ref target); value > seen; seen = Volatile.Read(ref target))
			{
				if (Interlocked.CompareExchange(ref target, value, seen) == seen)
				{
					return;
				}
			}
		}
	}

	[Fact]
	public async Task ASeasonsEpisodeFiles_AreEachEpisodesPage_ForB3sSkips()
	{
		var files = await _client.GetSeasonEpisodeFiles(Zone, ZoneOne);
		Assert.NotNull(files);
		Assert.Equal(3, files.Count);
		Assert.All(files, x => Assert.Equal(ZoneOne, x.SeasonId));
		var marked = SiloMarkers.Files(files, ZoneOne);
		Assert.NotEmpty(marked);
		Assert.All(marked, x => Assert.Equal(TimeSpan.FromSeconds(60).Ticks, x.RunTimeTicks)); // the file's exact length
	}

	[Fact]
	public async Task AnEpisodesFolders_AreItsSeason_ItsShow_AndTheLibraryWhoseCatalogFindsIt()
	{
		var folders = await _client.GetAncestors(Pilot);
		Assert.Equal([BaseItemDto_Type.Season, BaseItemDto_Type.Series, BaseItemDto_Type.CollectionFolder], folders.Select(x => x.Type!.Value));
		Assert.Equal(ZoneOne, folders[0].Id);
		Assert.Equal(Zone, folders[1].Id);
		Assert.Equal(Shows, folders[2].Id); // two libraries of shows: the one whose catalog has it by its title
		var asked = _fake.Asked.Count;
		Assert.Equal(Shows, (await _client.GetAncestors(Pilot))[2].Id);
		Assert.Equal(asked, _fake.Asked.Count); // known now
	}

	[Fact]
	public async Task Search_IsTheCatalogsQ_ByKind_InSilosOrder()
	{
		var films = await _client.Search("Amélie", [BaseItemKind.Movie]);
		Assert.NotNull(films);
		Assert.NotEmpty(films.Items!);
		var asked = _fake.Asked.Last(x => x.Contains("q=", StringComparison.Ordinal));
		Assert.Contains("type=movie", asked, StringComparison.Ordinal);
		Assert.Contains("q=Am%C3%A9lie", asked, StringComparison.Ordinal);
		Assert.DoesNotContain("sort=", asked, StringComparison.Ordinal);

		await _client.Search("Amélie");
		Assert.Contains("type=video", _fake.Asked.Last(x => x.Contains("q=", StringComparison.Ordinal)), StringComparison.Ordinal);

		var people = await _client.Search("Audrey", [BaseItemKind.Person]);
		Assert.Contains(people!.Items!, x => x.Id == Tautou);
		Assert.Contains("media_scope=video", _fake.Asked.Last(x => x.StartsWith("/api/v2/catalog/people?", StringComparison.Ordinal)), StringComparison.Ordinal);
		Assert.Equal(1, AskedFor("/api/v2/catalog/search/capabilities")); // asked once a session
	}

	[Fact]
	public async Task Search_OffOnTheServer_AsksNothing_AndFindsNothing()
	{
		_fake.Route("/api/v2/catalog/search/capabilities", (_, _) => JsonDocument.Parse("""{"revision":"1","state":"disabled","allowed":true}"""));
		var none = await _client.Search("heat", [BaseItemKind.Movie]);
		Assert.NotNull(none); // the review's Minor 6: no matches, not "check this PC's connection"
		Assert.Empty(none.Items!);
		Assert.DoesNotContain(_fake.Asked, x => x.Contains("q=", StringComparison.Ordinal));
	}

	[Fact]
	public async Task APersonsTitles_AndPage()
	{
		var person = await _client.GetItem(Tautou);
		Assert.Equal("Audrey Tautou", person!.Name);
		var titles = await _client.GetPersonItems(Tautou);
		Assert.Equal(Amelie, Assert.Single(titles!.Items!).Id);
		Assert.Contains(_fake.Asked, x => x.Contains("source=person", StringComparison.Ordinal) && x.Contains("person_id=154015672245267565", StringComparison.Ordinal)
			&& x.Contains("sort=-year", StringComparison.Ordinal)); // newest first (SiloSorts: ProductionYear descending)
		await _client.GetPersonEpisodes(Tautou, 0, 50);
		Assert.Contains("sort=-year", _fake.Asked.Last(x => x.Contains("type=episode", StringComparison.Ordinal)), StringComparison.Ordinal);
	}

	[Fact]
	public async Task SimilarTitles_AreSilosRecommendations_AndSkippedOnceTheHourIsSpent()
	{
		var similar = await _client.GetSimilarItems(new BaseItemDto { Id = Amelie, Type = BaseItemDto_Type.Movie });
		Assert.NotNull(similar);
		Assert.Empty(similar.Items!); // the QA server has none for it
		Assert.Contains(_fake.Asked, x => x.StartsWith("/api/v2/recommendations/similar/movie-tmdb-194?", StringComparison.Ordinal));

		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			_budget.Count();
		}

		var asked = _fake.Asked.Count;
		Assert.Null(await _client.GetSimilarItems(new BaseItemDto { Id = Amelie, Type = BaseItemDto_Type.Movie }));
		Assert.Null(await _client.GetLibraryCounts((await _client.GetUserViews())[0])); // a count: not asked either
		Assert.Equal(asked + 1, _fake.Asked.Count); // only the views (a page's own read) went
		Assert.NotNull(await _client.GetItem(Amelie)); // pages first: an item's page still is
	}

	[Fact]
	public async Task ABusyAnswer_IsWaitedOutOnce_AsSiloAsked()
	{
		_fake.Busy = 1;
		_fake.BusyFor = TimeSpan.FromSeconds(3);
		_budget.HoldFor(TimeSpan.FromSeconds(3)); // as SiloApi holds the account's reads on a 429
		Assert.NotNull(await _client.GetItem(Amelie));
		Assert.Equal(2, AskedFor("/api/v2/catalog/items/movie-tmdb-194"));
		Assert.InRange(Assert.Single(_waited).TotalSeconds, 2.5, 3.0 + SiloBudget.Slack.TotalSeconds); // 1.12.2: and the slack

		// the review's Major 2: the account held for two minutes (a 429's Retry-After): the read fails at once, with no request and no wait
		_budget.HoldFor(TimeSpan.FromMinutes(2));
		Assert.Null(await _client.GetItem(Pilot));
		Assert.Equal(0, AskedFor("/api/v2/catalog/items/episode-"));
		Assert.Single(_waited);
	}

	// 1.11 (S10, b2; the gate's silo111-burst): a burst of 429s (two, then three) is waited out, as the Jellyfin path's client does; a
	// fourth busy answer in a row fails the read, with no fifth request
	[Fact]
	public async Task ABurstOfBusyAnswers_IsWaitedOut_UpToThreeTimes_ThenTheReadFails()
	{
		_fake.Busy = 2;
		_fake.BusyFor = TimeSpan.FromSeconds(3);
		Assert.NotNull(await _client.GetItem(Amelie));
		Assert.Equal(3, AskedFor("/api/v2/catalog/items/movie-tmdb-194"));
		Assert.Equal(2, _waited.Count);

		_waited.Clear();
		_fake.Busy = SiloClient.BusyWaitsMost;
		Assert.NotNull(await _client.GetItem(Pilot));
		Assert.Equal(SiloClient.BusyWaitsMost, _waited.Count);

		_waited.Clear();
		_fake.Busy = SiloClient.BusyWaitsMost + 2;
		var before = AskedFor("/api/v2/catalog/items/movie-tmdb-194");
		Assert.Null(await _client.GetItem(Amelie));
		Assert.Equal(SiloClient.BusyWaitsMost + 1, AskedFor("/api/v2/catalog/items/movie-tmdb-194") - before);
		Assert.Equal(SiloClient.BusyWaitsMost, _waited.Count);
		Assert.Equal(1, _fake.Busy); // the one left was never asked
		_fake.Busy = 0;
	}

	// a Silo whose reads wait out the account's pause first, as SiloApi does
	private (SiloClient Client, SiloBudget Budget) Waiting()
	{
		var budget = SiloBudget.Fresh("waiting");
		var client = new SiloClient();
		client.BeginCatalog(async (path, ct) =>
		{
			await budget.WaitAsync(ct);
			return await _fake.Read(path, ct);
		}, budget, new SiloIds(Path.Combine(_folder, "waiting"), "qa-server"), usePictures: false);
		return (client, budget);
	}

	[Fact]
	public async Task AWaitForAPause_StopsWhenTheCallerCancels()
	{
		var (client, budget) = Waiting();
		budget.HoldFor(TimeSpan.FromSeconds(8)); // short enough to wait for, long enough to cancel
		using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
		var watch = System.Diagnostics.Stopwatch.StartNew();
		Assert.Null(await client.GetLibraryItems((await _client.GetUserViews())[0], 0, 100, withTotal: true, cancel.Token));
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), $"took {watch.Elapsed}");
		client.EndCatalog();
	}

	[Fact]
	public async Task AWaitForAPause_StopsWhenTheSessionEnds()
	{
		var (client, budget) = Waiting();
		budget.HoldFor(TimeSpan.FromSeconds(8));
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var reading = client.GetItem(Amelie); // no token of its own: the session's end stops it
		await Task.Delay(200);
		client.EndCatalog();
		Assert.Null(await reading);
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), $"took {watch.Elapsed}");
	}

	[Fact]
	public async Task SiloAskingForANewerNixie_RaisesTheUpgradeSignal_OnceARun()
	{
		using var _ = SiloUpgrade.ForTests();
		var heard = 0;
		void Heard(object? sender, EventArgs e) => heard++;
		SiloUpgrade.Required += Heard;
		try
		{
			_fake.Route("/api/v2/catalog/items/movie-tmdb-194", (_, _) => throw new SiloException(SiloFailure.Other, 426, code: "client_upgrade_required"));
			_fake.Route("/api/v2/catalog/series/series-tvdb-73587/seasons", (_, _) => throw new SiloException(SiloFailure.Other, 410, code: "client_upgrade_required"));
			Assert.Null(await _client.GetItem(Amelie));
			Assert.Null(await _client.GetItems(new BaseItemDto { Id = Zone, Type = BaseItemDto_Type.Series }));
			Assert.Equal(1, heard);
			Assert.True(SiloUpgrade.Raised);
			Assert.Contains(_log.Entries, x => x.Message.Contains("needs a newer Nixie", StringComparison.Ordinal));

			// a 410 that names another problem (gone) is no upgrade
			Assert.False(SiloUpgrade.IsUpgrade(new SiloException(SiloFailure.Other, 410, code: "gone")));
		}
		finally
		{
			SiloUpgrade.Required -= Heard;
		}
	}

	[Fact]
	public async Task ACollectionNothingKept_OpensByItsOwnRead()
	{
		// a personal collection (a ULID: name-based) and a box set, opened by their ids with nothing of this session kept (a saved link)
		var personal = _client.CatalogMap!.Ids.Remember(SiloIdKind.Collection, "01JDWQ4V7Z3Y8X2K6M0N9P5R1T");
		var boxSet = _client.CatalogMap.Ids.Remember(SiloIdKind.Collection, "boxset:2344");
		_fake.Route("/api/v2/collections/01JDWQ4V7Z3Y8X2K6M0N9P5R1T", (_, _) => JsonDocument.Parse("""{"id":"01JDWQ4V7Z3Y8X2K6M0N9P5R1T","name":"Weekend picks","item_count":4,"poster_url":""}"""));
		_fake.Route("/api/v2/catalog/box-sets/2344", (_, _) => JsonDocument.Parse("""{"id":"2344","title":"The Matrix Collection","library_id":"1","movie_count":3,"items":[]}"""));
		var mine = await _client.GetItem(personal);
		Assert.Equal("Weekend picks", mine!.Name);
		Assert.Equal(BaseItemDto_Type.BoxSet, mine.Type);
		Assert.Equal(4, mine.ChildCount);
		Assert.Equal(("user", (string?)null), _client.CatalogMap.CollectionOf(personal));
		Assert.Equal("The Matrix Collection", (await _client.GetItem(boxSet))!.Name);
		Assert.Null(await _client.GetItem(_client.CatalogMap.Ids.Remember(SiloIdKind.Collection, "01UNKNOWN")));
	}

	// 1.13.1: a collection's members as Silo pages them; with library_id, only the members in that library (Silo's overlay filter)
	private static JsonDocument Members(NameValueCollection query, params (string Id, string Type, string Title, string Library)[] members) =>
		JsonDocument.Parse(new JsonObject
		{
			["items"] = new JsonArray([.. members.Where(x => query["library_id"] is null || query["library_id"] == x.Library)
				.Select(x => (JsonNode)new JsonObject { ["content_id"] = x.Id, ["type"] = x.Type, ["title"] = x.Title })]),
			["page"] = new JsonObject { ["has_more"] = false },
			["total"] = members.Count(x => query["library_id"] is null || query["library_id"] == x.Library),
			["total_exact"] = true,
		}.ToJsonString());

	[Fact]
	public async Task ALibraryCollection_ListsItsTitlesFromEveryLibrary_NotOnlyTheLibraryItIsListedIn()
	{
		// the owner's Silo, 2026-12-09 (1.13.0): "Apple TV+", listed in library 8 (collections/server), draws its film and its show from
		// Movies and Shows (Silo #3711); asked with library_id=8 it answered 200 empty every time ("No films in this collection you can see")
		using var card = JsonDocument.Parse("""{"id":"01JAPPLETVPLUS00000000000A","title":"Apple TV+","source":"library","library_id":"8","item_count":2,"poster_url":""}""");
		var set = SiloCatalogMap.Collection(card.RootElement, _client.CatalogMap!)!;
		_fake.Route("/api/v2/catalog", (_, query) => query["source"] == "library_collection" && query["collection_id"] == "01JAPPLETVPLUS00000000000A"
			? Members(query, ("movie-tmdb-194", "movie", "Amélie", "1"), ("series-tvdb-73587", "series", "The Twilight Zone", "2"))
			: SiloFixtures.Fixture("catalog-empty"));

		var items = await _client.GetItems(set);

		Assert.Equal(["Amélie", "The Twilight Zone"], items!.Items!.Select(x => x.Name));
		var asked = Assert.Single(_fake.Asked, x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)); // one read: nothing tried twice
		Assert.Contains("source=library_collection", asked, StringComparison.Ordinal);
		Assert.DoesNotContain("library_id", asked, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ACollectionOfNoKnownSource_ThatOneSourceAnswersEmpty_IsAskedOfTheOtherOnce()
	{
		// a collection opened from a saved link (its source not known): a Silo that answers another source's id 200 empty, not 404
		var mine = _client.CatalogMap!.Ids.Remember(SiloIdKind.Collection, "01JWEEKENDPICKS0000000000B");
		var set = new BaseItemDto { Id = mine, Type = BaseItemDto_Type.BoxSet, Name = "Weekend picks" };
		_fake.Route("/api/v2/catalog", (_, query) => query["source"] == "user_collection"
			? Members(query, ("movie-tmdb-194", "movie", "Amélie", "1"))
			: SiloFixtures.Fixture("catalog-empty"));
		Assert.Equal(["Amélie"], (await _client.GetItems(set))!.Items!.Select(x => x.Name));
		Assert.Equal(["library_collection", "user_collection"], _fake.Asked.Where(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal))
			.Select(x => System.Web.HttpUtility.ParseQueryString(x[(x.IndexOf('?') + 1)..])["source"]));

		// both empty, or the other a 404 after an empty one: empty (the page's "No titles"), never a failure, and never a third read
		var none = _client.CatalogMap.Ids.Remember(SiloIdKind.Collection, "01JNOTHINGHERE000000000000");
		var before = _fake.Asked.Count;
		_fake.Route("/api/v2/catalog", (_, query) => query["source"] == "user_collection"
			? throw new SiloException(SiloFailure.Other, 404, code: "not_found")
			: SiloFixtures.Fixture("catalog-empty"));
		var empty = await _client.GetItems(new BaseItemDto { Id = none, Type = BaseItemDto_Type.BoxSet, Name = "Nothing" });
		Assert.NotNull(empty);
		Assert.Empty(empty.Items!);
		Assert.Equal(2, _fake.Asked.Skip(before).Count(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)));

		// Nixie 1.14 (the review of 1.13.1): the other read failing in any way after an empty answer: that answer stands, not "Couldn't load"
		foreach (var (failure, n) in new Exception[]
		{
			new SiloException(SiloFailure.Other, 500, code: "internal"),
			new SiloException(SiloFailure.Other, 503, code: "service_unavailable"),
			new SiloException(SiloFailure.Other, 0, code: "timeout"),
			new JsonException("a page that doesn't parse"),
		}.Select((x, n) => (x, n)))
		{
			var failing = _client.CatalogMap.Ids.Remember(SiloIdKind.Collection, $"01JOTHERFAILS00000000000{n:D2}");
			before = _fake.Asked.Count;
			_fake.Route("/api/v2/catalog", (_, query) => query["source"] == "user_collection" ? throw failure : SiloFixtures.Fixture("catalog-empty"));
			var stands = await _client.GetItems(new BaseItemDto { Id = failing, Type = BaseItemDto_Type.BoxSet, Name = "Other fails" });
			Assert.True(stands is { Items.Count: 0 }, $"{failure.GetType().Name} {(failure as SiloException)?.Status}: {(stands is null ? "a failure" : $"{stands.Items?.Count} titles")}");
			Assert.Equal(2, _fake.Asked.Skip(before).Count(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal)));
		}

		// the first read failing (nothing came back yet) is still a failure: no empty answer to keep
		var broken = _client.CatalogMap.Ids.Remember(SiloIdKind.Collection, "01JFIRSTFAILS0000000000000");
		_fake.Route("/api/v2/catalog", (_, _) => throw new SiloException(SiloFailure.Other, 500, code: "internal"));
		Assert.Null(await _client.GetItems(new BaseItemDto { Id = broken, Type = BaseItemDto_Type.BoxSet, Name = "Broken" }));

		// a known source is asked once, empty or not
		_fake.Route("/api/v2/catalog", (_, query) => SiloFixtures.Fixture("catalog-empty"));
		using var card = JsonDocument.Parse("""{"id":"01JEMPTYSERVERLIST00000000","title":"Empty","source":"library","library_id":"1","item_count":0,"poster_url":""}""");
		before = _fake.Asked.Count;
		Assert.Empty((await _client.GetItems(SiloCatalogMap.Collection(card.RootElement, _client.CatalogMap)!))!.Items!);
		Assert.Single(_fake.Asked.Skip(before), x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal));
	}

	[Fact]
	public async Task NoSession_IsADebugLine_NotAWarning()
	{
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log);
		await client.GetUserViews();
		await client.GetItems(new BaseItemDto { Id = Zone, Type = BaseItemDto_Type.Series });
		Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
	}

	[Fact]
	public async Task ABoxSetFoundBySearch_OpensByItsId()
	{
		_fake.Route("/api/v2/catalog/box-sets", (_, _) => JsonDocument.Parse("""{"items":[{"id":"2344","title":"The Matrix Collection","library_id":"1","movie_count":3,"poster_url":"/api/v2/artwork/tmdb/collections/2344/poster/w500.aa.webp?sig=x"}]}"""));
		var found = await _client.Search("matrix", [BaseItemKind.BoxSet]);
		var set = Assert.Single(found!.Items!);
		Assert.Equal(BaseItemDto_Type.BoxSet, set.Type);
		var opened = await _client.GetItem(set.Id!.Value);
		Assert.Equal("The Matrix Collection", opened!.Name);
		Assert.Equal(("boxset", "1"), _client.CatalogMap!.CollectionOf(set.Id.Value));
		Assert.Equal("films", FluentFin.Core.ViewModels.CollectionBrowse.SetNoun(opened)); // 1.13.1: a box set's empty page says "films"
	}

	[Fact]
	public async Task TheJournalsItem_IsTheItemsPage()
	{
		var entry = await _client.GetItemAsync(Pilot);
		Assert.NotNull(entry);
		Assert.Equal(Pilot, entry.Id);
	}

	[Fact]
	public async Task TheLog_NeverHoldsASignedUrl_APathsQuery_OrAToken()
	{
		await _client.GetUserViews();
		await _client.GetLibraryItems((await _client.GetUserViews())[0], 0, 100, withTotal: true);
		await _client.GetItem(Amelie);
		await _client.Search("Amélie", [BaseItemKind.Movie]);
		_fake.Route("/api/v2/catalog/items/movie-tmdb-194", (_, _) => throw new SiloException(SiloFailure.Other, 500, code: "internal"));
		await _client.GetItem(Amelie);
		Assert.NotEmpty(_log.Entries);
		Assert.All(_log.Entries, e =>
		{
			Assert.DoesNotContain("sig=", e.Message, StringComparison.Ordinal);
			Assert.DoesNotContain("/api/v2/", e.Message, StringComparison.Ordinal);
			Assert.DoesNotContain("q=", e.Message, StringComparison.Ordinal);
			Assert.DoesNotContain("Bearer", e.Message, StringComparison.OrdinalIgnoreCase);
		});
	}

	[Fact]
	public async Task TheSessionsEnd_LetsGoOfItsPictures_AndReads()
	{
		var client = new SiloClient();
		var fake = new FakeSiloCatalog().Route("/api/v2/catalog/items/movie-tmdb-194", "item-movie");
		var folder = Path.Combine(_folder, "end");
		client.BeginCatalog(fake.Read, SiloBudget.Fresh(), new SiloIds(folder, "qa-server"));
		Assert.Same(client.Artwork, ServerImages.Silo);
		Assert.NotNull(await client.GetItem(Amelie));
		Assert.True(client.Artwork!.Count > 0);
		client.EndCatalog();
		Assert.Same(NoSiloArtwork.Instance, ServerImages.Silo);
		Assert.Null(client.Artwork);
		Assert.Null(await client.GetItem(Amelie));
		Assert.Single(fake.Asked);
	}
}
