using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S3): the library index's reads on Silo's own API (<see cref="SiloClient"/>'s index members, <see cref="SiloIndexReads"/>),
/// against an in-memory Silo that holds them to the contract: one fixed page size (the cursor is signed over the whole query, the limit too),
/// cursors of another query refused (<c>invalid_cursor</c>), <c>seek</c> beside the window cursor, query keys case-sensitive, no batch read by
/// ids, and every request counted on the account's budget as <see cref="SiloApi"/> counts it.
/// </summary>
public sealed class SiloIndexReadsTests
{
	internal static readonly Guid Movies = SiloIds.Compat(SiloIdKind.Library, "1");
	internal static readonly Guid Shows = SiloIds.Compat(SiloIdKind.Library, "2");

	internal static BaseItemDto MoviesLibrary => new() { Id = Movies, Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	internal static BaseItemDto ShowsLibrary => new() { Id = Shows, Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };

	internal static Guid Film(int i) => SiloIds.Compat(SiloIdKind.Item, $"movie-tmdb-{1000 + i}");

	internal static Guid Show(int i) => SiloIds.Compat(SiloIdKind.Item, $"series-tvdb-{5000 + i}");

	internal static Guid Episode(int show, int season, int episode) => SiloIds.Compat(SiloIdKind.Item, $"episode-tvdb-{5000 + show}-{season}-{episode}");

	/// <summary>
	/// A client on <paramref name="silo"/> through S2's catalog session (its reads, its mapper, its id map), with its own budget (a unique
	/// address; a pause asked for isn't waited in tests).
	/// </summary>
	internal static async Task<SiloClient> Client(FakeSilo silo, TimeProvider? time = null)
	{
		var client = new SiloClient();
		client.SignedInForTests("http://silo-s3-" + Guid.NewGuid().ToString("N"), Guid.NewGuid());
		var budget = SiloBudget.ForClient(client);
		budget.Delay = (_, _) => Task.CompletedTask;
		silo.Budget = budget;
		client.BeginCatalog(silo.Get, budget, new SiloIds(Path.Combine(Path.GetTempPath(), "nixie-s3-ids-" + Guid.NewGuid().ToString("N")), "test"), usePictures: false);
		client.IndexTime = time ?? TimeProvider.System;
		await Task.CompletedTask;
		return client;
	}

	/// <summary>
	/// The index as a native whole read makes it: the library's own pages through the client (S2's mapper notes each poster's signed address,
	/// as a run's whole read does), each title as <see cref="IndexEntry.From"/> keeps it; and the client's cards by id answered from it.
	/// </summary>
	internal static async Task<Dictionary<Guid, IndexEntry>> IndexOf(SiloClient client, int films)
	{
		var page = await client.GetLibraryIndexPage(MoviesLibrary, 0, films, true, CancellationToken.None);
		var entries = page!.Items!.Select(x => IndexEntry.From(x, Movies)!).ToDictionary(x => x.Id);
		client.IndexLookup = ids => ids.Where(entries.ContainsKey).ToDictionary(x => x, x => entries[x]);
		return entries;
	}

	// ---- the whole read: fixed pages, served as the index asks them ----

	[Fact]
	public async Task TheWholeRead_IsFixedPagesOf200_TheIndexPagesServed_EveryTitleOnce_OneRequestPer200()
	{
		var silo = new FakeSilo().WithFilms(2345).WithShows(410);
		var client = await Client(silo);
		var pages = new IndexPages([MoviesLibrary, ShowsLibrary], client.GetLibraryIndexPage, "titles") { Budget = SiloBudget.ForClient(client) };

		Assert.True(await pages.ReadAsync(CancellationToken.None));

		var read = pages.Items();
		Assert.Equal(2345 + 410, read.Count);
		Assert.Equal(2345 + 410, read.Select(x => x.Item.Id).Distinct().Count());
		Assert.Equal(Enumerable.Range(0, 2345).Select(Film).ToHashSet(), read.Where(x => x.Libraries[0] == 0).Select(x => x.Item.Id!.Value).ToHashSet());
		Assert.All(silo.Asked.Where(x => x.Contains("/catalog?", StringComparison.Ordinal)), x => Assert.Contains("&limit=200", x, StringComparison.Ordinal));
		// 12 + 3 pages: one per 200 titles, whatever size the index asks its ranges at; only the libraries' first pages count
		Assert.Equal(12 + 3, silo.CatalogRequests);
		Assert.Equal(2, silo.Asked.Count(x => !x.Contains("skip_total=true", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task ARange_TheCursorDidNotReach_JumpsBySeek_BesideTheWindowCursor_AndAShortRangeKeepsItsRestForTheNext()
	{
		var silo = new FakeSilo().WithFilms(1000);
		var client = await Client(silo);

		var first = await client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None);
		var far = await client.GetLibraryIndexPage(MoviesLibrary, 600, 250, false, CancellationToken.None);
		var next = await client.GetLibraryIndexPage(MoviesLibrary, 850, 150, false, CancellationToken.None);

		Assert.Equal(1000, first!.TotalRecordCount);
		Assert.Equal(silo.NewestFirst(0).Skip(600).Take(250).ToList(), far!.Items!.Select(x => x.Id!.Value).ToList());
		Assert.Equal(silo.NewestFirst(0).Skip(850).Take(150).ToList(), next!.Items!.Select(x => x.Id!.Value).ToList());
		var jump = Assert.Single(silo.Asked, x => x.Contains("seek=", StringComparison.Ordinal));
		Assert.Contains("seek=600", jump, StringComparison.Ordinal);
		Assert.Contains("cursor=", jump, StringComparison.Ordinal); // the window cursor
		// 1 + 2 (600..799, 800..999: 50 of it kept) + 0 (850..999 was the rest of the page before)
		Assert.Equal(3, silo.CatalogRequests);
	}

	[Fact]
	public async Task AnInvalidCursor_StartsTheListAgainBySeek_Once_AndASecondRefusalFailsThePage()
	{
		var silo = new FakeSilo().WithFilms(600);
		var client = await Client(silo);
		await client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None);

		silo.InvalidCursors = 1; // the server restarted: its cursors are no longer known
		var page = await client.GetLibraryIndexPage(MoviesLibrary, 200, 400, false, CancellationToken.None);
		Assert.Equal(silo.NewestFirst(0).Skip(200).Take(400).ToList(), page!.Items!.Select(x => x.Id!.Value).ToList());
		Assert.Contains(silo.Asked, x => x.Contains("seek=200", StringComparison.Ordinal) && !x.Contains("cursor=", StringComparison.Ordinal));

		// refused again later in the same range (its next page goes on by cursor): the range was started again once already, so it fails
		await client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None);
		silo.InvalidCursors = 2;
		Assert.Null(await client.GetLibraryIndexPage(MoviesLibrary, 200, 400, false, CancellationToken.None));
	}

	[Fact]
	public async Task Refused_IsIndexRefused_Busy_IsIndexBusyWithItsWait_AndASpentHourAsksNoPage()
	{
		var silo = new FakeSilo().WithFilms(10);
		var client = await Client(silo);

		silo.Fail = _ => new SiloException(SiloFailure.Refused, 401, code: "invalid_token");
		Assert.Equal(401, (await Assert.ThrowsAsync<IndexRefusedException>(() => client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None))).Status);
		silo.Fail = _ => new SiloException(SiloFailure.Other, 403, code: "profile_verification_required");
		Assert.Equal(403, (await Assert.ThrowsAsync<IndexRefusedException>(() => client.GetFavoritesPage(0, 1, CancellationToken.None))).Status);

		silo.Fail = _ => new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(7), code: "rate_limited");
		var busy = await Assert.ThrowsAsync<IndexBusyException>(() => client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None));
		Assert.Equal((429, TimeSpan.FromSeconds(7)), (busy.Status, busy.RetryAfter));
		Assert.Null(await client.GetIndexCheck(CancellationToken.None)); // the check never throws

		silo.Fail = null;
		var asked = silo.Asked.Count;
		var budget = SiloBudget.ForClient(client);
		while (!budget.Spent)
		{
			budget.Count();
		}

		Assert.Null(await client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None));
		Assert.Equal(asked, silo.Asked.Count);
	}

	// ---- Silo's facts, from the titles' own pages ----

	[Fact]
	public async Task TheTitlesPagesFacts_GoToTheCollector_ByTheIndexsIds_WithTheNewestAdded()
	{
		var silo = new FakeSilo().WithFilms(450);
		var client = await Client(silo);
		var facts = client.IndexReads.BeginFacts();
		var pages = new IndexPages([MoviesLibrary], client.GetLibraryIndexPage, "titles");
		await pages.ReadAsync(CancellationToken.None);
		client.IndexReads.EndFacts(facts);
		await client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None); // after: not collected

		Assert.Equal(450, facts.Read.Count);
		Assert.Contains("heist", facts.Read[Film(7)].Keywords!);
		Assert.Equal(88f, facts.Read[Film(7)].Critic);
		Assert.Equal(silo.AddedOf(449), facts.Newest);
		var whole = facts.Whole(new SiloIndex { Facts = new Dictionary<Guid, SiloFacts> { [Film(3)] = new() { ContentId = "movie-tmdb-1003", BoxSet = "10" } } }, DateTimeOffset.UnixEpoch);
		Assert.Equal("10", whole.Facts[Film(3)].BoxSet); // no list carries a box set: the one known stays
		Assert.Equal((DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, false), (whole.WholeAt, whole.DeltaTriedAt, whole.WholeDue));
	}

	// ---- what was added ----

	[Fact]
	public async Task TheTitlesAddedSince_AreCountedToTheFirstOlderOne_AndPagedAsTheIndexAsks()
	{
		var silo = new FakeSilo().WithFilms(1500);
		var client = await Client(silo);
		var since = silo.AddedOf(1500 - 430); // the newest 430

		var facts = client.IndexReads.BeginFacts();
		var first = await client.GetLibraryIndexPageSavedSince(MoviesLibrary, since, 0, 200, true, CancellationToken.None);
		var rest = await client.GetLibraryIndexPageSavedSince(MoviesLibrary, since, 200, 1000, false, CancellationToken.None);
		client.IndexReads.EndFacts(facts);

		Assert.Equal(430, first!.TotalRecordCount);
		Assert.Equal(silo.NewestFirst(0).Take(430).ToList(), [.. first.Items!.Select(x => x.Id!.Value), .. rest!.Items!.Select(x => x.Id!.Value)]);
		Assert.Equal(430, facts.Read.Count);
		Assert.Equal(3 + 2, silo.CatalogRequests); // the count's 3 pages, then pages 2 and 3 again by their cursors (no seek)
		Assert.DoesNotContain(silo.Asked, x => x.Contains("seek=", StringComparison.Ordinal));
	}

	// ---- the counts and the check ----

	[Fact]
	public async Task TheCheck_AndALibrarysCount_AreOneRequestOfOneTitleEach()
	{
		var silo = new FakeSilo().WithFilms(30).WithShows(12);
		var client = await Client(silo);

		Assert.Equal($"42:{silo.NewestFirst(null)[0]:N}", await client.GetIndexCheck(CancellationToken.None));
		Assert.Equal(12, await client.GetLibraryTitleCount(ShowsLibrary, CancellationToken.None));
		Assert.Null(await client.GetLibraryTitleCount(new BaseItemDto { Id = Movies, CollectionType = BaseItemDto_CollectionType.Music }, CancellationToken.None));
		Assert.Equal(2, silo.Asked.Count);
		Assert.All(silo.Asked, x => Assert.EndsWith("&limit=1", x, StringComparison.Ordinal));
	}

	// ---- the user's marks ----

	[Fact]
	public async Task PlayedLately_ReadsOnlyThePagesItReaches_WithThePlayCountsTheIndexKnows_AndAShowsCountIsItsHistoryCards()
	{
		var silo = new FakeSilo().WithFilms(5).WithShows(3);
		var at = DateTimeOffset.Parse("2026-11-20T10:00:00Z");
		silo.Finished.AddRange([
			("movie-tmdb-1003", at.AddHours(9)),
			("local-0123456789abcdef0123456789ab", at.AddHours(8)), // a local film: its kind from the index
			("local-ffffffffffffffffffffffffffff", at.AddHours(7)), // not in the index: no kind, left out
			("episode-tvdb-5000-1-2", at.AddHours(5)),
			("episode-tvdb-5000-1-1", at.AddHours(4)),
			("episode-tvdb-5001-2-7", at.AddHours(1)),
		]);
		for (var i = 0; i < 450; i++)
		{
			silo.Finished.Add(($"episode-tvdb-5002-3-{i + 1}", at.AddDays(-1).AddMinutes(-i)));
		}

		silo.Watched.AddRange(["series-tvdb-5000", "series-tvdb-5001", "series-tvdb-5002"]);
		silo.ShowState["series-tvdb-5000"] = (false, 2);
		silo.ShowState["series-tvdb-5002"] = (true, null); // finished: its own page's episode count
		silo.ShowState["series-tvdb-5001"] = (false, null); // started, no count on its card
		var client = await Client(silo);
		var local = SiloIds.Compat(SiloIdKind.Item, "local-0123456789abcdef0123456789ab");
		var known = new Dictionary<Guid, IndexEntry>
		{
			[local] = new() { Id = local, Name = "L", Kind = IndexKind.Movie },
			[Film(3)] = new() { Id = Film(3), Name = "Film 3", Kind = IndexKind.Movie, Played = true, PlayCount = 4 },
		};
		client.IndexLookup = ids => ids.Where(known.ContainsKey).ToDictionary(x => x, x => known[x]);

		var lately = await client.GetPlayedLatelyPage(0, 100, CancellationToken.None);
		Assert.Equal([Film(3), local, Episode(0, 1, 2), Episode(0, 1, 1), Episode(1, 2, 7)], lately!.Items!.Take(5).Select(x => x.Id!.Value));
		Assert.All(lately.Items!, x => Assert.True(x.UserData!.Played));
		Assert.Equal(Show(0), lately.Items![2].SeriesId);
		Assert.Equal((at.AddHours(9), 4), (lately.Items[0].UserData!.LastPlayedDate, lately.Items[0].UserData!.PlayCount)); // the index's count kept
		Assert.Equal(1, lately.Items[1].UserData!.PlayCount); // at least one
		Assert.Equal(1, silo.ProgressRequests("completed")); // the review's item 6: the newest page only, not the list's 3

		Assert.Equal(2, await client.GetPlayedEpisodeCount(Show(0), CancellationToken.None)); // watched_count on its history card
		Assert.Null(await client.GetPlayedEpisodeCount(Show(1), CancellationToken.None)); // its card says no count
		Assert.Equal(24, await client.GetPlayedEpisodeCount(Show(2), CancellationToken.None)); // finished: its page's episode count
		Assert.Equal((1, 1, 1), (silo.ProgressRequests("completed"), silo.CatalogRequestsOf("history"), silo.DetailRequests)); // no whole list

		var episodes = await client.GetPlayedEpisodesPage(0, 1000, true, CancellationToken.None);
		Assert.Equal(453, episodes!.TotalRecordCount); // "Unfinished series" reads every played episode, as the Jellyfin path does
		Assert.Equal(3, silo.ProgressRequests("completed"));
	}

	[Fact]
	public async Task AnotherSignIn_GetsItsOwnReads_NotTheFinishedItemsKeptForTheOneBefore()
	{
		var silo = new FakeSilo().WithFilms(3);
		silo.Finished.Add(("movie-tmdb-1001", DateTimeOffset.UtcNow));
		var client = await Client(silo);
		Assert.Single((await client.GetPlayedLatelyPage(0, 100, CancellationToken.None))!.Items!);

		client.SignedInForTests(client.BaseUrl, Guid.NewGuid()); // another profile, within the 2 minutes: S1 begins its catalog session
		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(Path.GetTempPath(), "nixie-s3-ids-" + Guid.NewGuid().ToString("N")), "test"), usePictures: false);
		silo.Finished.Clear();

		Assert.Empty((await client.GetPlayedLatelyPage(0, 100, CancellationToken.None))!.Items!);
		Assert.Equal(2, silo.Asked.Count(x => x.StartsWith("/api/v2/progress?", StringComparison.Ordinal)));
	}

	[Fact]
	public async Task Favourites_AreTheFavouritesList_CountedFirst_ThenPaged()
	{
		var silo = new FakeSilo().WithFilms(600).WithShows(10);
		for (var i = 0; i < 260; i++)
		{
			silo.Favorite(Film(i * 2));
		}

		silo.Favorite(Show(3));
		var client = await Client(silo);

		var counted = await client.GetFavoritesPage(0, 1, CancellationToken.None);
		var all = new List<BaseItemDto>(counted!.Items!);
		while (all.Count < counted.TotalRecordCount)
		{
			all.AddRange((await client.GetFavoritesPage(all.Count, 500, CancellationToken.None))!.Items!);
		}

		Assert.Equal(261, counted.TotalRecordCount);
		Assert.Equal(261, all.Select(x => x.Id).Distinct().Count());
		Assert.All(all, x => Assert.True(x.UserData!.IsFavorite));
		Assert.Equal(2, silo.CatalogRequests); // the first page's rest served the next ask
	}

	[Fact]
	public async Task AShowsMarks_ComeFromTheHistoryList_ThenEachOneItLacked_ByItsOwnPage()
	{
		var silo = new FakeSilo().WithShows(700);
		for (var i = 0; i < 650; i++)
		{
			silo.Watched.Add($"series-tvdb-{5000 + i}");
		}

		var client = await Client(silo);
		var items = await client.GetUserDataByIds([Show(1), Show(640), Show(699)], CancellationToken.None);

		Assert.Equal([Show(1), Show(640), Show(699)], items!.Select(x => x.Id!.Value));
		Assert.Equal(3, silo.CatalogRequestsOf("history")); // its 3 pages: 600 shows
		Assert.Equal(2, silo.DetailRequests); // 640 is past them; 699 has no history
	}

	// ---- reads by id ----

	[Fact]
	public async Task Cards_ComeFromTheIndexFirst_WithTheirPicturesKnown_ThenEveryTitleOutsideIt_SeasonsToo_APageAtATime()
	{
		var silo = new FakeSilo().WithFilms(60).WithShows(2);
		var client = await Client(silo);
		var index = await IndexOf(client, 40); // the 40 newest films, their posters' addresses noted by the read
		using var art = ServerImages.SiloForTests(client.Artwork!);
		var asked = silo.Asked.Count;

		var cards = await client.GetItemsByIds([.. index.Keys]);
		Assert.Equal(40, cards!.Count);
		Assert.Equal(0, silo.DetailRequests); // every picture known: no title read again
		Assert.Equal(2, silo.Asked.Count - asked); // the marks laid over: the newest finished page and the page under way

		var outside = silo.NewestFirst(0).Skip(40).ToList(); // 20 films the index doesn't have
		var season = SiloIds.Compat(SiloIdKind.Season, "season-tvdb-5001-2");
		var mixed = await client.GetItemsByIds([index.Keys.First(), .. outside, season]);
		Assert.Equal(22, mixed!.Count); // the review's item 7: none left out
		Assert.Equal(21, silo.DetailRequests); // 12, then 9 (each its own page)
		Assert.Equal("Season 2", mixed[^1].Name);
		Assert.Equal(index.Keys.First(), mixed[0].Id);
	}

	[Fact]
	public async Task ACardWhosePictureIsntKnown_IsReadAgain_ByItsOwnPage()
	{
		var silo = new FakeSilo().WithFilms(5);
		var client = await Client(silo);
		var index = await IndexOf(client, 5);
		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(Path.GetTempPath(), "nixie-s3-ids-" + Guid.NewGuid().ToString("N")), "test"), usePictures: false);
		using var art = ServerImages.SiloForTests(client.Artwork!); // a new session (a restart): no address known
		client.IndexLookup = ids => ids.Where(index.ContainsKey).ToDictionary(x => x, x => index[x]);

		var cards = await client.GetItemsByIds([Film(2)]);

		Assert.Equal(1, silo.DetailRequests);
		Assert.Equal("Film 2", Assert.Single(cards!).Name);
		Assert.Equal(SiloArtwork.TagOf(silo.PosterOf(2)), cards![0].ImageTags!.AdditionalData["Primary"]); // the artwork's key, not its address
		Assert.NotNull(client.Artwork!.Find(Film(2), "Primary", SiloArtwork.TagOf(silo.PosterOf(2)), 0)); // and now its address
	}

	[Fact]
	public async Task CardsPast12_HaveTheirPicturesRead_AfterwardsBehindTheRow_ThroughTheSameSession()
	{
		var silo = new FakeSilo().WithFilms(20);
		var client = await Client(silo);
		var index = await IndexOf(client, 20);
		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(Path.GetTempPath(), "nixie-s3-ids-" + Guid.NewGuid().ToString("N")), "test"), usePictures: false);
		using var art = ServerImages.SiloForTests(client.Artwork!); // a new session: no address known
		client.IndexLookup = ids => ids.Where(index.ContainsKey).ToDictionary(x => x, x => index[x]);
		var ids = index.Keys.ToList();

		var cards = await client.GetItemsByIds(ids); // the row's ask: 12 pictures inline
		Assert.Equal(12, silo.DetailRequests);
		bool Known(Guid id) => client.Artwork!.Find(id, "Primary", SiloArtwork.TagOf(silo.PosterOf(ids.IndexOf(id))), 0) is not null;
		Assert.Equal(12, ids.Count(Known));

		var read = await client.ReadPicturesAsync(cards!);

		Assert.Equal(20, silo.DetailRequests); // the other 8, each its own page
		Assert.Equal(8, read.Count);
		Assert.Equal(20, ids.Count(Known));
		Assert.Empty(await client.ReadPicturesAsync(cards!)); // all known: nothing asked
		Assert.Equal(20, silo.DetailRequests);
	}

	// 1.21.1: a poster this PC has saved, a title Silo has no poster for, one it no longer has: no read, neither with the page's cards nor behind
	[Fact]
	public async Task APictureSavedOnThisPc_OrThatSiloHasNot_IsNotReadAgain()
	{
		var silo = new FakeSilo().WithFilms(6).WithShows(1);
		var client = await Client(silo);
		var index = await IndexOf(client, 6);
		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(Path.GetTempPath(), "nixie-s3-ids-" + Guid.NewGuid().ToString("N")), "test"), usePictures: false);
		using var art = ServerImages.SiloForTests(client.Artwork!); // a new session: no address known
		using var keeper = ServerImages.KeeperForTests(new SavedOnly(Film(0), Film(1), Film(2), Film(3)));
		client.IndexLookup = ids => ids.Where(index.ContainsKey).ToDictionary(x => x, x => index[x]);

		var cards = await client.GetItemsByIds([.. Enumerable.Range(0, 6).Select(Film)]);
		Assert.Equal(2, silo.DetailRequests); // films 4 and 5
		Assert.Empty(await client.ReadPicturesAsync(cards!));
		Assert.Equal(2, silo.DetailRequests);

		List<BaseItemDto> none = [Card(Show(0)), Card(SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-9999"))]; // a show with no poster, a film Silo no longer has
		_ = client.IndexNativeId(Show(0), SiloIdKind.Item);
		Assert.All(none, x => Assert.True(client.LacksPicture(x)));
		await client.ReadPicturesAsync(none);
		Assert.Equal(4, silo.DetailRequests);
		Assert.All(none, x => Assert.False(client.LacksPicture(x)));
		await client.ReadPicturesAsync(none);
		Assert.Equal(4, silo.DetailRequests);
	}

	private sealed class SavedOnly(params Guid[] saved) : ISiloArtworkKeeper
	{
		public string? Find(ISiloArtwork store, string? baseUrl, Guid owner, string kind, string? tag, int width) => store.Find(owner, kind, tag, width);

		public bool HasSaved(string? baseUrl, Guid owner, string kind, string? tag) => saved.Contains(owner);
	}

	[Fact]
	public async Task CardPictures_AreNotAskedOnceHomeIsLeft()
	{
		var silo = new FakeSilo().WithFilms(5);
		var client = await Client(silo);
		var index = await IndexOf(client, 5);
		client.BeginCatalog(silo.Get, SiloBudget.ForClient(client), new SiloIds(Path.Combine(Path.GetTempPath(), "nixie-s3-ids-" + Guid.NewGuid().ToString("N")), "test"), usePictures: false);
		using var art = ServerImages.SiloForTests(client.Artwork!);
		var cards = index.Values.Select(x => x.ToDto()).ToList();
		using var left = new CancellationTokenSource();
		left.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReadPicturesAsync(cards, left.Token));

		Assert.Equal(0, silo.DetailRequests);
	}

	[Fact]
	public async Task Cards_CarryTheMarksOfNow_AFilmJustFinishedIsPlayed_OneUnderWayHasItsPlace()
	{
		var silo = new FakeSilo().WithFilms(5);
		var client = await Client(silo);
		var index = await IndexOf(client, 5);
		using var art = ServerImages.SiloForTests(client.Artwork!);
		Assert.False(index[Film(1)].Played);
		var now = DateTimeOffset.Parse("2026-12-02T09:00:00Z");
		silo.Finished.Add(("movie-tmdb-1001", now)); // finished a minute ago, on another device
		silo.UnderWay.Add(("movie-tmdb-1002", now.AddMinutes(-5), 1800, 7200));

		var cards = (await client.GetItemsByIds([Film(1), Film(2), Film(3)]))!.ToDictionary(x => x.Id!.Value);

		Assert.Equal((true, (DateTimeOffset?)now), (cards[Film(1)].UserData!.Played, cards[Film(1)].UserData!.LastPlayedDate));
		Assert.Equal(TimeSpan.FromMinutes(30).Ticks, cards[Film(2)].UserData!.PlaybackPositionTicks);
		Assert.Equal(25, cards[Film(2)].UserData!.PlayedPercentage);
		Assert.False(cards[Film(3)].UserData!.Played);
		Assert.Equal((1, 1), (silo.ProgressRequests("completed"), silo.ProgressRequests("in_progress")));
	}

	[Fact]
	public async Task APauseLongerThan10s_FailsTheReadsAtOnce_TheCardsAreTheIndexs_AndNothingWaits()
	{
		var silo = new FakeSilo().WithFilms(5);
		var client = await Client(silo);
		var index = await IndexOf(client, 5);
		var budget = SiloBudget.ForClient(client);
		var waits = 0;
		budget.Delay = (_, _) =>
		{
			Interlocked.Increment(ref waits);
			return Task.FromException(new InvalidOperationException("a held read waited")); // counted above: a wait fails the test, never hangs the run
		};
		budget.HoldFor(TimeSpan.FromSeconds(600)); // Silo asked for ten minutes
		var asked = silo.Asked.Count;

		var watch = System.Diagnostics.Stopwatch.StartNew();
		var cards = await client.GetItemsByIds([Film(1), Film(2)]);
		var lately = await client.GetPlayedLatelyPage(0, 100, CancellationToken.None);
		var busy = await Assert.ThrowsAsync<IndexBusyException>(() => client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None));

		Assert.Equal(["Film 1", "Film 2"], cards!.Select(x => x.Name)); // the index's, at once
		Assert.Null(lately);
		Assert.Equal(RetryAfterHeader.Most, busy.RetryAfter); // the page tells the index to wait (its own pace), never a held request
		Assert.Equal((0, asked), (waits, silo.Asked.Count));
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
	}

	// 1.21.1: what an hour leaves the passes; the rest is kept for the cards on screen
	private const int PassesPerHour = SiloIndexReads.DetailsPerHour - SiloIndexReads.DetailsForPages;

	[Fact]
	public async Task ThePeoplePassUsingUpItsHour_LeavesTheCardsOnScreenTheirPosters()
	{
		// the owner's log, 2026-12-21: the people pass took the hour's 600 reads in 20 s, then "card pictures read in 0 ms: 0 of 24" for the hour
		var silo = new FakeSilo().WithFilms(800);
		var time = new ManualClock(DateTimeOffset.Parse("2026-12-01T12:00:00Z"));
		var client = await Client(silo, time);
		while (client.IndexReads.TakeDetail())
		{
		}

		Assert.Equal(0, client.IndexReads.DetailsAllowed);
		var cards = Enumerable.Range(0, 24).Select(x => Card(Film(x))).ToList();

		Assert.Equal(24, (await client.ReadPicturesAsync(cards)).Count);

		Assert.Equal(24, silo.DetailRequests);
		for (var i = 24; i < SiloIndexReads.DetailsForPages; i++)
		{
			Assert.True(client.IndexReads.TakeDetail(forPage: true));
		}

		Assert.False(client.IndexReads.TakeDetail(forPage: true)); // the hour's total is what it was: 600
		time.Now = time.Now.AddMinutes(61);
		Assert.Equal(PassesPerHour, client.IndexReads.DetailsAllowed);
	}

	private static BaseItemDto Card(Guid id) => new() { Id = id, ImageTags = new() { AdditionalData = new Dictionary<string, object> { ["Primary"] = "poster-not-known" } } };

	[Fact]
	public async Task People_AreEachTitlesOwnPage_AllOfAnAskOrNone_UnderTheHoursCap()
	{
		var silo = new FakeSilo().WithFilms(800);
		var time = new ManualClock(DateTimeOffset.Parse("2026-12-01T12:00:00Z"));
		var client = await Client(silo, time);

		var people = await client.GetPeopleByIds([.. Enumerable.Range(0, 100).Select(Film)], CancellationToken.None);
		Assert.Equal(100, people!.Count);
		Assert.Equal(["Director 5", "Actor 5a", "Actor 5b"], IndexEntry.PeopleOf(people.Single(x => x.Id == Film(5))).Select(x => x.Name));
		Assert.Equal(100, silo.DetailRequests);

		for (var chunk = 1; chunk < 3; chunk++)
		{
			Assert.NotNull(await client.GetPeopleByIds([.. Enumerable.Range(chunk * 100, 100).Select(Film)], CancellationToken.None));
		}

		Assert.Equal(PassesPerHour, silo.DetailRequests);
		Assert.Null(await client.GetPeopleByIds([.. Enumerable.Range(600, 100).Select(Film)], CancellationToken.None)); // the hour's cap: none asked
		Assert.Equal(PassesPerHour, silo.DetailRequests);

		time.Now = time.Now.AddMinutes(61);
		Assert.NotNull(await client.GetPeopleByIds([.. Enumerable.Range(600, 100).Select(Film)], CancellationToken.None));
		Assert.Empty((await client.GetLibraryPeoplePage(MoviesLibrary, 0, 1000, true, CancellationToken.None))!.Items!); // lists carry no cast: no request
		Assert.Equal(PassesPerHour + 100, silo.Asked.Count);
	}

	[Fact]
	public async Task AnAskOfPeople_KeepsEveryReadThatFinished_TheRestWaitForTheNextHour()
	{
		var silo = new FakeSilo().WithFilms(200);
		var time = new ManualClock(DateTimeOffset.Parse("2026-12-01T12:00:00Z"));
		var client = await Client(silo, time);
		for (var i = 0; i < PassesPerHour - 37; i++)
		{
			Assert.True(client.IndexReads.TakeDetail()); // the hour's reads so far
		}

		var answer = await client.PeopleByIdsAsync([.. Enumerable.Range(0, 100).Select(Film)], CancellationToken.None);

		Assert.Equal(37, answer.Items.Count); // the review's item 5: every read that finished is kept
		Assert.Equal(63, answer.Left.Count);
		Assert.Equal(37, silo.DetailRequests); // and none was asked to be thrown away
		Assert.All(answer.Items, x => Assert.NotEmpty(IndexEntry.PeopleOf(x)));
		Assert.Null(await client.GetPeopleByIds([.. Enumerable.Range(100, 10).Select(Film)], CancellationToken.None)); // all or none: none now, none asked
		Assert.Equal(37, silo.DetailRequests);
	}

	[Fact]
	public async Task ABoxSetLookup_IsATitlesOwnRead_UnderTheHoursCap()
	{
		var silo = new FakeSilo().WithFilms(5);
		var time = new ManualClock(DateTimeOffset.Parse("2026-12-01T12:00:00Z"));
		var client = await Client(silo, time);
		while (client.IndexReads.TakeDetail())
		{
		}

		var capped = await Assert.ThrowsAsync<SiloException>(() => client.IndexGetAsync("/api/v2/catalog/items/movie-tmdb-1001/box-set", CancellationToken.None));
		Assert.Equal((SiloFailure.Busy, SiloClient.DetailCapCode), (capped.Failure, capped.Code)); // B1's step stops there: the rest the next day
		Assert.Empty(silo.Asked);
		using (await client.IndexGetAsync("/api/v2/catalog?type=video&sort=-added_at&limit=1", CancellationToken.None))
		{
			// a list read is no title's own read: not under the cap
		}

		time.Now = time.Now.AddMinutes(61);
		using (await client.IndexGetAsync("/api/v2/catalog/items/movie-tmdb-1001/box-set", CancellationToken.None))
		{
		}

		Assert.Equal(2, silo.Asked.Count);
	}

	[Fact]
	public void TheNativePeopleGate_WaitsForThePlayedAndFavouriteTitlesPeople_NotForEveryTitles()
	{
		var entries = Enumerable.Range(0, 1000).Select(i => new IndexEntry
		{
			Id = Film(i),
			Name = $"Film {i}",
			Kind = IndexKind.Movie,
			Played = i == 1,
			LastPlayed = i == 2 ? DateTimeOffset.UtcNow : null,
			Favorite = i == 3,
		}).ToList();
		var waiting = new IndexSnapshot([], entries, new Dictionary<Guid, SeriesPlays>(), true, DateTimeOffset.UtcNow) { PeopleToAsk = [.. Enumerable.Range(10, 900).Select(Film)] };

		Assert.False(waiting.PeopleCovered); // 98 % of every title: days on a big library
		Assert.True((waiting with { PeopleByAnchors = true }).PeopleCovered); // the anchors' people are in
		Assert.False((waiting with { PeopleByAnchors = true, PeopleToAsk = [Film(3), .. waiting.PeopleToAsk] }).PeopleCovered); // a favourite's not yet
		Assert.False((waiting with { PeopleByAnchors = true, PeopleDue = true }).PeopleCovered);
	}

	[Fact]
	public async Task AWholeReadsFilms_GetTheirLastPlay_FromTheFinishedList_AndKeepTheirPlayCounts()
	{
		var silo = new FakeSilo().WithFilms(5);
		var at = DateTimeOffset.Parse("2026-11-30T20:00:00Z");
		silo.PlayedFilms.UnionWith(["movie-tmdb-1003", "movie-tmdb-1004"]);
		silo.Finished.Add(("movie-tmdb-1003", at)); // film 4 is played, but past the finished list's most (or marked with no time)
		var client = await Client(silo);
		var read = await IndexOf(client, 5);
		Assert.Equal((true, null), (read[Film(3)].Played, read[Film(3)].LastPlayed)); // what a list card gives: no last play
		var titles = new IndexSnapshot([], [.. read.Values], new Dictionary<Guid, SeriesPlays>(), false, DateTimeOffset.UtcNow);
		var before = titles with
		{
			Entries = [.. read.Values.Select(x => x.Id == Film(3) ? x with { PlayCount = 4, LastPlayed = at.AddDays(-10) } : x.Id == Film(4) ? x with { PlayCount = 2, LastPlayed = at.AddDays(-3) } : x)],
		};

		var laid = (await client.WithFinishedFilms(titles, before, CancellationToken.None)).Entries.ToDictionary(x => x.Id);

		Assert.Equal((true, (DateTimeOffset?)at, 4), (laid[Film(3)].Played, laid[Film(3)].LastPlayed, laid[Film(3)].PlayCount));
		Assert.Equal(((DateTimeOffset?)at.AddDays(-3), 2), (laid[Film(4)].LastPlayed, laid[Film(4)].PlayCount)); // still played: kept
		Assert.Equal((false, null, 0), (laid[Film(1)].Played, laid[Film(1)].LastPlayed, laid[Film(1)].PlayCount));
		Assert.Equal(1, (await client.WithFinishedFilms(titles, null, CancellationToken.None)).Entries.Single(x => x.Id == Film(3)).PlayCount); // at least one
	}

	[Fact]
	public async Task PagesFirst_NoDetailRead_OnceTheAccountsHourNearsItsMost()
	{
		var silo = new FakeSilo().WithFilms(10);
		var client = await Client(silo);
		var budget = SiloBudget.ForClient(client);
		while (budget.ThisHour < SiloBudget.HourlyMost - SiloIndexReads.PagesReserve)
		{
			budget.Count();
		}

		Assert.Null(await client.GetPeopleByIds([Film(1)], CancellationToken.None));
		Assert.Equal(0, silo.DetailRequests);
		Assert.NotNull(await client.GetLibraryIndexPage(MoviesLibrary, 0, 200, true, CancellationToken.None)); // a page still goes
	}

	[Fact]
	public async Task Summaries_ComeFromTheNewestPagesFirst_ThenOwnPages_OrWaitForTheCap()
	{
		var silo = new FakeSilo().WithFilms(1500);
		var client = await Client(silo);
		var newest = silo.NewestFirst(0);

		var text = await client.GetTextByIds([newest[3], newest[250], newest[1400]], CancellationToken.None);
		Assert.Equal(["Overview of 1496", "Overview of 1249", "Overview of 99"], text!.Select(x => x.Overview));
		Assert.Equal(SiloIndexReads.NewestPagesForIds, silo.CatalogRequests);
		Assert.Equal(1, silo.DetailRequests);

		var two = await client.GetTextByIds([newest[0], newest[1]], CancellationToken.None);
		Assert.Equal(2, two!.Count);
		Assert.Equal(SiloIndexReads.NewestPagesForIds + 1, silo.CatalogRequests); // both on the first page: no more asked
	}

	// ---- the Journal ----

	[Fact]
	public async Task TheJournalsPlayedEpisodes_AreTheHistorysCards_WithWhenEachWasFinished()
	{
		var silo = new FakeSilo().WithShows(2);
		var at = DateTimeOffset.Parse("2026-11-20T10:00:00Z");
		silo.HistoryEpisodes.AddRange(["episode-tvdb-5000-1-2", "episode-tvdb-5000-1-1", "episode-tvdb-5001-1-1"]);
		silo.Finished.AddRange([("episode-tvdb-5000-1-2", at.AddHours(2)), ("episode-tvdb-5000-1-1", at)]);
		var client = await Client(silo);

		var page = await client.GetPlayedEpisodesAsync(0, 200);

		Assert.Equal(3, page!.TotalCount);
		Assert.Equal(["Show 0 1x2", "Show 0 1x1", "Show 1 1x1"], page.Items.Select(x => x.Name));
		Assert.Equal("Show 0", page.Items[0].SeriesName);
		Assert.Equal((true, (DateTimeOffset?)at.AddHours(2)), (page.Items[0].UserData!.Played, page.Items[0].UserData!.LastPlayedDate));
		Assert.False(page.Items[2].UserData!.Played); // under way, not finished
		Assert.Equal((1, 2), (page.Items[0].SeasonNumber, page.Items[0].EpisodeNumber));
	}

	// ---- helpers ----

	internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;
	}
}

/// <summary>
/// Nixie 1.11 (S3's tests): an in-memory Silo with the native routes the index reads, holding them to the contract: one sort term, the
/// query keys it knows (case-sensitive), limit 200 (1 for a count), cursors signed over the whole query but cursor, seek and skip_total,
/// seek beside the window cursor, skip_total's estimate, the favourites and history sources, the finished items, and each title's own page.
/// Each request is counted on the account's budget, as <see cref="SiloApi"/> counts it.
/// </summary>
internal sealed class FakeSilo
{
	private static readonly HashSet<string> CatalogKeys = ["source", "library_id", "type", "sort", "limit", "cursor", "seek", "skip_total"];
	private readonly List<JsonObject> _titles = [];
	private readonly HashSet<string> _favorites = new(StringComparer.Ordinal);
	private readonly DateTimeOffset _epoch = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

	public ConcurrentQueue<string> AskedQueue { get; } = new();

	public IReadOnlyList<string> Asked => [.. AskedQueue];

	public SiloBudget? Budget { get; set; }

	public Func<string, SiloException?>? Fail { get; set; }

	public int InvalidCursors { get; set; }

	/// <summary>1.22: the server stops sending keywords in its lists (as one did on 10 December 2026).</summary>
	public void DropKeywords()
	{
		foreach (var title in _titles)
		{
			title["keywords"] = new JsonArray();
		}
	}

	/// <summary>listUserLibraries' answer: box sets off in both (the box-set step asks nothing more).</summary>
	public string Libraries { get; set; } = """{"items":[{"id":"1","name":"Movies","type":"movies","box_sets_enabled":false},{"id":"2","name":"Shows","type":"series","box_sets_enabled":false}]}""";

	/// <summary>Adds a film now (the newest); its number.</summary>
	public int AddFilm(DateTimeOffset at)
	{
		var i = _titles.Count(x => (string)x["type"]! == "movie");
		WithFilms(0);
		_titles.Add(new JsonObject
		{
			["content_id"] = $"movie-tmdb-{1000 + i}", ["type"] = "movie", ["title"] = $"Film {i}", ["genres"] = new JsonArray("Drama"), ["status"] = "matched",
			["keywords"] = new JsonArray("heist"), ["rating_rt_critic"] = 71, ["tmdb_id"] = $"{1000 + i}", ["overview"] = $"Overview of {i}",
			["added_at"] = at.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), ["poster_url"] = PosterOf(i), ["user_state"] = new JsonObject { ["played"] = false, ["is_favorite"] = false },
			["_library"] = "1",
		});
		return i;
	}

	/// <summary>Finished films and episodes (content id, when), in the order the server lists them (newest first).</summary>
	public List<(string Id, DateTimeOffset At)> Finished { get; } = [];

	/// <summary>Films and episodes under way (content id, when, where in seconds, of how long), newest first.</summary>
	public List<(string Id, DateTimeOffset At, double Position, double Duration)> UnderWay { get; } = [];

	/// <summary>A show's own marks (played; episodes watched while not finished), by content id: its cards' user_state.</summary>
	public Dictionary<string, (bool Played, int? Watched)> ShowState { get; } = new(StringComparer.Ordinal);

	/// <summary>Films the profile played (their cards' user_state.played).</summary>
	public HashSet<string> PlayedFilms { get; } = new(StringComparer.Ordinal);

	/// <summary>Shows the profile watched, latest first (the history list of shows).</summary>
	public List<string> Watched { get; } = [];

	/// <summary>Episodes with activity, latest first (the history list of episodes).</summary>
	public List<string> HistoryEpisodes { get; } = [];

	public int CatalogRequests => Asked.Count(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal));

	public int CatalogRequestsOf(string source) => Asked.Count(x => x.StartsWith("/api/v2/catalog?", StringComparison.Ordinal) && x.Contains("source=" + source, StringComparison.Ordinal));

	public int DetailRequests => Asked.Count(x => x.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal) && !x.EndsWith("/box-set", StringComparison.Ordinal));

	public int ProgressRequests(string status) => Asked.Count(x => x.StartsWith("/api/v2/progress?status=" + status + "&", StringComparison.Ordinal));

	public DateTimeOffset AddedOf(int i) => _epoch.AddHours(i);

	public string PosterOf(int film) => $"/api/v2/artwork/tmdb/movies/{1000 + film}/poster/w300.k{film}.webp?exp=1796270400&sig=s{film}";

	public FakeSilo WithFilms(int count)
	{
		for (var i = 0; i < count; i++)
		{
			_titles.Add(new JsonObject
			{
				["content_id"] = $"movie-tmdb-{1000 + i}", ["type"] = "movie", ["title"] = $"Film {i}", ["genres"] = new JsonArray("Drama"), ["status"] = "matched",
				["keywords"] = i == 7 ? new JsonArray("heist", "christmas") : new JsonArray(), ["rating_rt_critic"] = i == 7 ? 88 : null, ["tmdb_id"] = $"{1000 + i}",
				["overview"] = $"Overview of {i}", ["added_at"] = AddedOf(i).ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), ["poster_url"] = PosterOf(i),
				["user_state"] = new JsonObject { ["played"] = false, ["is_favorite"] = false }, ["_library"] = "1",
			});
		}

		return this;
	}

	public FakeSilo WithShows(int count)
	{
		for (var i = 0; i < count; i++)
		{
			_titles.Add(new JsonObject
			{
				["content_id"] = $"series-tvdb-{5000 + i}", ["type"] = "series", ["title"] = $"Show {i}", ["genres"] = new JsonArray("Drama"), ["status"] = "matched",
				["keywords"] = new JsonArray(), ["tvdb_id"] = $"{5000 + i}", ["overview"] = $"Show overview {i}",
				["added_at"] = _epoch.AddHours(i).AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
				["user_state"] = new JsonObject { ["played"] = false, ["is_favorite"] = false, ["unplayed_count"] = 3, ["watched_count"] = 1 }, ["_library"] = "2",
			});
		}

		return this;
	}

	public void Favorite(Guid id) => _favorites.Add(_titles.Single(x => SiloIds.Compat(SiloIdKind.Item, (string)x["content_id"]!) == id)["content_id"]!.GetValue<string>());

	/// <summary>A library's titles (null: every one), newest added first, as Guids.</summary>
	public List<Guid> NewestFirst(int? library) =>
		[.. _titles.Where(x => library is null || (string)x["_library"]! == (library == 0 ? "1" : "2")).OrderByDescending(x => (string)x["added_at"]!, StringComparer.Ordinal)
			.Select(x => SiloIds.Compat(SiloIdKind.Item, (string)x["content_id"]!))];

	public Task<JsonDocument> Get(string path, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		AskedQueue.Enqueue(path);
		Budget?.Count();
		if (Fail?.Invoke(path) is { } failure)
		{
			throw failure;
		}

		if (path.StartsWith("/api/v2/catalog?", StringComparison.Ordinal))
		{
			return Task.FromResult(JsonDocument.Parse(Catalog(path).ToJsonString()));
		}

		if (path == "/api/v2/user/libraries")
		{
			return Task.FromResult(JsonDocument.Parse(Libraries));
		}

		if (path.StartsWith("/api/v2/progress?", StringComparison.Ordinal))
		{
			return Task.FromResult(JsonDocument.Parse(Progress(path).ToJsonString()));
		}

		if (path.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal) && path.EndsWith("/box-set", StringComparison.Ordinal))
		{
			return Task.FromResult(JsonDocument.Parse("{}")); // in no box set
		}

		if (path.StartsWith("/api/v2/catalog/items/season-", StringComparison.Ordinal))
		{
			var parts = Uri.UnescapeDataString(path["/api/v2/catalog/items/".Length..]).Split('-');
			return Task.FromResult(JsonDocument.Parse(new JsonObject
			{
				["content_id"] = string.Join('-', parts), ["type"] = "season", ["title"] = $"Season {parts[3]}", ["series_id"] = $"series-{parts[1]}-{parts[2]}",
				["series_title"] = $"Show {int.Parse(parts[2]) - 5000}", ["season_number"] = int.Parse(parts[3]), ["genres"] = new JsonArray(), ["keywords"] = new JsonArray(),
				["status"] = "matched", ["user_state"] = new JsonObject { ["played"] = false, ["is_favorite"] = false },
			}.ToJsonString()));
		}

		if (path.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal))
		{
			var id = Uri.UnescapeDataString(path["/api/v2/catalog/items/".Length..]);
			if (_titles.FirstOrDefault(x => (string)x["content_id"]! == id) is not { } title)
			{
				throw new SiloException(SiloFailure.Other, 404, code: "not_found");
			}

			var detail = Card(title);
			if ((string)title["type"]! == "series")
			{
				detail["episode_count"] = 24;
			}

			var n = ((string)title["title"]!).Split(' ')[1];
			detail["crew"] = new JsonArray(new JsonObject { ["name"] = $"Director {n}", ["job"] = "Director" });
			detail["cast"] = new JsonArray(new JsonObject { ["name"] = $"Actor {n}a" }, new JsonObject { ["name"] = $"Actor {n}b" });
			return Task.FromResult(JsonDocument.Parse(detail.ToJsonString()));
		}

		throw new SiloException(SiloFailure.Other, 404, code: "not_found");
	}

	private JsonObject Card(JsonObject title)
	{
		var card = (JsonObject)title.DeepClone();
		card.Remove("_library");
		if (_favorites.Contains((string)title["content_id"]!))
		{
			card["user_state"]!["is_favorite"] = true;
		}

		if (PlayedFilms.Contains((string)title["content_id"]!))
		{
			card["user_state"]!["played"] = true;
		}

		if (ShowState.TryGetValue((string)title["content_id"]!, out var show))
		{
			card["user_state"] = show.Watched is { } watched
				? new JsonObject { ["played"] = show.Played, ["is_favorite"] = false, ["watched_count"] = watched, ["unplayed_count"] = 24 - watched }
				: new JsonObject { ["played"] = show.Played, ["is_favorite"] = false };
		}

		return card;
	}

	private static Dictionary<string, string> Query(string path)
	{
		var query = new Dictionary<string, string>(StringComparer.Ordinal); // case-sensitive, as Silo
		foreach (var pair in path[(path.IndexOf('?') + 1)..].Split('&'))
		{
			var eq = pair.IndexOf('=');
			Assert.True(eq > 0, $"a query key without a value: {pair}");
			Assert.True(query.TryAdd(pair[..eq], Uri.UnescapeDataString(pair[(eq + 1)..])), $"a query key twice: {pair[..eq]}");
		}

		return query;
	}

	private static string Signed(Dictionary<string, string> query) =>
		string.Join("&", query.Where(x => x.Key is not ("cursor" or "seek" or "skip_total")).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"));

	private JsonObject Catalog(string path)
	{
		var query = Query(path);
		Assert.All(query.Keys, key => Assert.Contains(key, CatalogKeys)); // anything else is 422 unknown_parameter
		var limit = int.Parse(query["limit"]);
		var counting = limit == 1 && !query.ContainsKey("cursor") && !query.ContainsKey("seek");
		Assert.True(limit == SiloIndexReads.PageSize || counting, $"a list page of {limit}");
		var source = query.GetValueOrDefault("source", "query");
		var type = query.GetValueOrDefault("type", "video");
		var sort = query.GetValueOrDefault("sort", "");
		Assert.DoesNotContain(",", sort, StringComparison.Ordinal);

		var signed = Signed(query);
		var offset = 0;
		if (query.TryGetValue("cursor", out var cursor))
		{
			if (InvalidCursors > 0)
			{
				InvalidCursors--;
				throw new SiloException(SiloFailure.Other, 400, code: "invalid_cursor");
			}

			var parts = cursor.Split('|');
			if (parts.Length != 2 || parts[0] != signed)
			{
				throw new SiloException(SiloFailure.Other, 400, code: "invalid_cursor"); // another query's (another limit's too)
			}

			offset = int.Parse(parts[1]);
		}

		if (query.TryGetValue("seek", out var seek))
		{
			offset = int.Parse(seek);
		}

		IEnumerable<JsonObject> pool;
		if (source == "history")
		{
			pool = type == "episode"
				? HistoryEpisodes.Select(EpisodeCard)
				: Watched.Select(id => _titles.Single(x => (string)x["content_id"]! == id));
		}
		else
		{
			pool = _titles.Where(x => type == "video" || (string)x["type"]! == type);
			if (query.TryGetValue("library_id", out var library))
			{
				pool = pool.Where(x => (string)x["_library"]! == library);
			}

			if (source == "favorites")
			{
				pool = pool.Where(x => _favorites.Contains((string)x["content_id"]!));
			}

			pool = sort switch
			{
				"-added_at" => pool.OrderByDescending(x => (string)x["added_at"]!, StringComparer.Ordinal),
				"title" => pool.OrderBy(x => (string)x["title"]!, StringComparer.Ordinal),
				"" => pool,
				_ => throw new SiloException(SiloFailure.Other, 422, code: "invalid_sort_field"),
			};
		}

		var all = pool.ToList();
		var page = all.Skip(offset).Take(limit).Select(Card).ToList();
		var more = offset + limit < all.Count;
		var skip = query.GetValueOrDefault("skip_total") == "true";
		return new JsonObject
		{
			["items"] = new JsonArray([.. page]),
			["total"] = skip ? 0 : all.Count,
			["total_exact"] = !skip,
			["window_cursor"] = signed + "|0",
			["page"] = more ? new JsonObject { ["has_more"] = true, ["next_cursor"] = $"{signed}|{offset + limit}" } : new JsonObject { ["has_more"] = false },
		};
	}

	private JsonObject EpisodeCard(string id)
	{
		var parts = id.Split('-');
		var show = int.Parse(parts[2]) - 5000;
		return new JsonObject
		{
			["content_id"] = id, ["type"] = "episode", ["title"] = $"Show {show} {parts[3]}x{parts[4]}", ["series_id"] = $"series-tvdb-{parts[2]}",
			["series_title"] = $"Show {show}", ["season_number"] = int.Parse(parts[3]), ["episode_number"] = int.Parse(parts[4]), ["genres"] = new JsonArray(),
			["keywords"] = new JsonArray(), ["status"] = "matched", ["user_state"] = new JsonObject { ["played"] = Finished.Any(x => x.Id == id) },
			["_library"] = "2",
		};
	}

	private JsonObject Progress(string path)
	{
		var query = Query(path);
		Assert.Contains(query["status"], (string[])["completed", "in_progress"]);
		Assert.Equal(SiloIndexReads.PageSize, int.Parse(query["limit"]));
		var offset = query.TryGetValue("cursor", out var cursor) ? int.Parse(cursor) : 0;
		var rows = query["status"] == "completed"
			? Finished.Select(x => (x.Id, x.At, Position: 0.0, Duration: 60.0, Completed: true)).ToList()
			: UnderWay.Select(x => (x.Id, x.At, x.Position, x.Duration, Completed: false)).ToList();
		var page = rows.Skip(offset).Take(SiloIndexReads.PageSize).Select(x => (JsonNode)new JsonObject
		{
			["media_item_id"] = x.Id, ["position_seconds"] = x.Position, ["duration_seconds"] = x.Duration, ["completed"] = x.Completed,
			["updated_at"] = x.At.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
		}).ToArray();
		var more = offset + SiloIndexReads.PageSize < rows.Count;
		return new JsonObject
		{
			["items"] = new JsonArray(page),
			["page"] = more ? new JsonObject { ["has_more"] = true, ["next_cursor"] = $"{offset + SiloIndexReads.PageSize}" } : new JsonObject { ["has_more"] = false },
		};
	}
}
