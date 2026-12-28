using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (D2, the fewer-clicks research: "A For you view on Movies and Shows"): For you, beside All in a Movies or Shows library's
/// strip: rows made from the library index (the genres as tiles, largest first; New in this library; Because you watched; three to five
/// categories of the library's kind; its franchises), kept per server, user and library across restarts, kept by Back and R, and left by
/// its second click (the grid as the user left it) or any other entry of the strip. A genre tile opens the genre across its library in
/// the library's grid, unwatched and newest first, and never touches the library's kept sort or view.
/// </summary>
[Collection(CollectionNamesSerial.Name)] // the builders read TextMatches.Shared, which is static
public sealed class LibraryForYouTests : IDisposable
{
	static LibraryForYouTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private static readonly DateTimeOffset Now = new(2026, 12, 9, 20, 0, 0, TimeSpan.FromHours(-8));

	private static readonly Guid MoviesId = Guid.Parse("10000000-0000-0000-0000-000000000113");
	private static readonly Guid ShowsId = Guid.Parse("20000000-0000-0000-0000-000000000113");
	private static readonly Guid OtherMoviesId = Guid.Parse("30000000-0000-0000-0000-000000000113");

	private static readonly BaseItemDto Movies = new() { Id = MoviesId, Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
	private static readonly BaseItemDto Shows = new() { Id = ShowsId, Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };
	private static readonly BaseItemDto Music = new() { Id = Guid.NewGuid(), Name = "Music", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Music };
	private static readonly BaseItemDto Playlist = new() { Id = Guid.NewGuid(), Name = "Mix", Type = BaseItemDto_Type.Playlist, CollectionType = BaseItemDto_CollectionType.Movies };

	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-113-foryou-" + Guid.NewGuid().ToString("N"));
	private static int s_next;

	public void Dispose() => TestFolder.Delete(_root);

	private static Guid NextId() => Guid.Parse($"{Interlocked.Increment(ref s_next):D8}-0000-0000-0000-0000000f0113");

	private static IndexEntry Film(string name, string[] genres, int addedDaysAgo, bool played = false, Guid? library = null, string? collection = null, string? studio = null,
		DateTimeOffset? last = null, int? year = null, bool poster = true) => new()
	{
		Id = NextId(),
		Name = name,
		Kind = IndexKind.Movie,
		LibraryId = library ?? MoviesId,
		Year = year ?? 2010,
		Genres = genres,
		Added = Now.AddDays(-addedDaysAgo),
		Played = played,
		PlayCount = played || last is not null ? 1 : 0,
		LastPlayed = last,
		PrimaryTag = poster ? "p" : null,
		TmdbCollection = collection,
		Studios = studio is null ? [] : [studio],
		Rating = 7.0,
		RunTimeTicks = TimeSpan.FromMinutes(100).Ticks,
	};

	private static IndexEntry Show(string name, string[] genres, int addedDaysAgo) => new()
	{
		Id = NextId(),
		Name = name,
		Kind = IndexKind.Series,
		LibraryId = ShowsId,
		Year = 2015,
		Genres = genres,
		Added = Now.AddDays(-addedDaysAgo),
		Unplayed = 10,
		PrimaryTag = "p",
		Rating = 7.0,
	};

	private static IndexSnapshot Index(IEnumerable<IndexEntry> entries, IReadOnlyList<Guid>? notInterested = null) =>
		new([], [.. entries], new Dictionary<Guid, SeriesPlays>(), HasPeople: true, Now)
		{
			// (no Key: a test index is the signed-in user's; a real one's Key is its sign-in's, HomeCache.FileKey)
			Silo = notInterested is null ? null : new SiloIndex { WholeAt = Now, Recs = new SiloRecs { NotInterested = notInterested } },
		};

	// a small library: 4 comedies, 3 dramas, 2 thrillers (one a drama too), a film of another library and a show
	private static List<IndexEntry> Small() =>
	[
		Film("Comedy New", ["Comedy"], 1),
		Film("Comedy Seen", ["Comedy"], 0, played: true),
		Film("Comedy Old", ["Comedy"], 40),
		Film("Comedy No Poster", ["Comedy"], 0, poster: false),
		Film("Drama A", ["Drama"], 5),
		Film("Drama B", ["Drama", "Thriller"], 6),
		Film("Drama C", ["Drama"], 7, played: true),
		Film("Thriller A", ["Thriller"], 3),
		Film("Elsewhere", ["Western", "Comedy"], 0, library: OtherMoviesId),
		Show("A Show", ["Comedy", "Animation"], 0),
	];

	// ---- the rows, from the index ---------------------------------------------------------------------------------------------

	[Fact]
	public void Genres_AreTheLibrarysOwn_LargestFirst_WithTheirCounts_AndTheNewestUnwatchedPosterAsCover()
	{
		var titles = Small();
		var quick = ForYouBuild.Quick(Index(titles), MoviesId, IndexKind.Movie);

		Assert.Equal(["Comedy", "Drama", "Thriller"], quick.Genres.Select(x => x.Name)); // no Western (another library), no Animation (a show)
		Assert.Equal([4, 3, 2], quick.Genres.Select(x => x.Count));
		Assert.Equal([3, 2, 2], quick.Genres.Select(x => x.Unwatched));
		// the newest unwatched title with a poster (the newer "No Poster" has none; "Seen" is watched)
		Assert.Equal("Comedy New", quick.Genres[0].Cover?.Name);
		Assert.Equal("Comedy, 4 films, 3 unwatched", ForYouWords.GenreName(quick.Genres[0], IndexKind.Movie));
	}

	[Fact]
	public void New_IsTheNewestAddedFirst_OneOfEachTitle_TheLibrarysKindOnly()
	{
		var titles = Small();
		titles.Add(Film("Comedy New", ["Comedy"], 2)); // a second copy of a title (same name and year)
		var quick = ForYouBuild.Quick(Index(titles), MoviesId, IndexKind.Movie);

		Assert.Equal(["Comedy No Poster", "Comedy Seen", "Comedy New", "Thriller A", "Drama A", "Drama B", "Drama C", "Comedy Old"], quick.New.Select(x => x.Name));

		var shows = ForYouBuild.Quick(Index(titles), ShowsId, IndexKind.Series);
		Assert.Equal(["A Show"], shows.New.Select(x => x.Name));
		Assert.Equal(["Animation", "Comedy"], shows.Genres.Select(x => x.Name)); // a tie: A to Z
		Assert.Equal("1 show", ForYouWords.Count(1, IndexKind.Series));
	}

	[Fact]
	public void TitlesMarkedNotInterested_StayOutOfNew_AndOfTheCovers()
	{
		var titles = Small();
		var marked = titles.Single(x => x.Name == "Comedy New").Id;
		var quick = ForYouBuild.Quick(Index(titles, [marked]), MoviesId, IndexKind.Movie);

		Assert.DoesNotContain(quick.New, x => x.Id == marked);
		Assert.NotEqual(marked, quick.Genres[0].Cover?.Id);
		Assert.Equal("Comedy Old", quick.Genres[0].Cover?.Name);
		// 1.14 (the review's Minor 4): the genre's page leaves it out, so its tile doesn't count it (it said 4 films, 3 unwatched)
		Assert.Equal("Comedy, 3 films, 2 unwatched", ForYouWords.GenreName(quick.Genres[0], IndexKind.Movie));
	}

	[Fact]
	public void AnEmptyLibrary_OrOneTitle_OrNoIndexEntriesOfIt_MakeWhatTheyHave()
	{
		Assert.Same(ForYouShelves.None, ForYouBuild.Quick(Index([]), MoviesId, IndexKind.Movie));
		Assert.Same(ForYouShelves.None, ForYouBuild.Quick(Index(Small()), Guid.NewGuid(), IndexKind.Movie));

		var one = ForYouBuild.Quick(Index([Film("Only", [], 1)]), MoviesId, IndexKind.Movie);
		Assert.Empty(one.Genres); // no genres: no tiles (the row isn't shown)
		Assert.Equal(["Only"], one.New.Select(x => x.Name));
		Assert.Same(ForYouPicks.None, ForYouBuild.Picks(Index([]), MoviesId, IndexKind.Movie, Now));
	}

	[Fact]
	public void ABigLibrary_MakesItsFirstRowsInAMomentOfWork_AndShowsTheMostTitlesOnly()
	{
		var titles = MicroGenreFixture.Library(25_000, 0, seed: 113).Select(x => x with { LibraryId = MoviesId, Added = Now.AddMinutes(-x.Id.GetHashCode() % 100_000) }).ToList();
		var index = Index(titles);
		ForYouBuild.Quick(index, MoviesId, IndexKind.Movie); // (warm)
		var watch = Stopwatch.StartNew();
		var quick = ForYouBuild.Quick(index, MoviesId, IndexKind.Movie);
		watch.Stop();

		Assert.InRange(quick.Genres.Count, 1, ForYouBuild.GenresMost);
		Assert.Equal(ForYouBuild.NewMost, quick.New.Count);
		Assert.True(watch.ElapsedMilliseconds < 1_000, $"the first rows of 25,000 titles took {watch.ElapsedMilliseconds} ms");
	}

	[Fact]
	public void NixiesRows_AreOfThisLibraryOnly_ThreeToFiveCategoriesOfItsKind_AndItsFranchises()
	{
		var titles = MicroGenreFixture.Library(4_000, 900, seed: 7)
			.Select(x => x with { LibraryId = x.Kind == IndexKind.Movie ? MoviesId : ShowsId }).ToList();
		// a franchise of three films here, and one of three in another library
		titles.AddRange([Film("Saga 1", ["Action"], 9, collection: "9001", year: 2001), Film("Saga 2", ["Action"], 9, collection: "9001", year: 2003), Film("Saga 3", ["Action"], 9, collection: "9001", year: 2005)]);
		titles.AddRange([Film("Away 1", ["Action"], 9, collection: "9002", library: OtherMoviesId), Film("Away 2", ["Action"], 9, collection: "9002", library: OtherMoviesId),
			Film("Away 3", ["Action"], 9, collection: "9002", library: OtherMoviesId)]);
		var index = Index(titles);
		var films = titles.Where(x => x.Kind == IndexKind.Movie && x.LibraryId == MoviesId).Select(x => x.Id).ToHashSet();

		var picks = ForYouBuild.Picks(index, MoviesId, IndexKind.Movie, Now);

		Assert.InRange(picks.Categories.Count, ForYouBuild.CategoriesLeast, ForYouBuild.CategoriesMost);
		Assert.All(picks.Categories, x => Assert.Equal(SmartCollectionKind.MicroGenre, x.Kind));
		Assert.All(picks.Categories, x => Assert.All(x.ItemIds, id => Assert.Contains(id, films)));
		Assert.Contains(picks.Franchises, x => x.ItemIds.Count == 3 && x.ItemIds.All(films.Contains));
		Assert.All(picks.Franchises, x => Assert.All(x.ItemIds, id => Assert.Contains(id, films)));

		// the shows' library: categories of shows, no franchises (films only)
		var shows = titles.Where(x => x.Kind == IndexKind.Series).Select(x => x.Id).ToHashSet();
		var showPicks = ForYouBuild.Picks(index, ShowsId, IndexKind.Series, Now);
		Assert.All(showPicks.Categories, x => Assert.All(x.ItemIds, id => Assert.Contains(id, shows)));
		Assert.Empty(showPicks.Franchises);
	}

	[Fact]
	public void AKindTurnedOffInSettings_LeavesItsRowsOut()
	{
		var titles = MicroGenreFixture.Library(2_000, 0, seed: 9).Select(x => x with { LibraryId = MoviesId }).ToList();
		titles.AddRange([Film("Saga 1", ["Action"], 9, collection: "9101"), Film("Saga 2", ["Action"], 9, collection: "9101"), Film("Saga 3", ["Action"], 9, collection: "9101")]);
		var index = Index(titles);

		var off = ForYouBuild.Picks(index, MoviesId, IndexKind.Movie, Now, kindsOff: new HashSet<SmartCollectionKind> { SmartCollectionKind.MicroGenre, SmartCollectionKind.Franchise });
		Assert.Empty(off.Categories);
		Assert.Empty(off.Franchises);

		var all = ForYouBuild.Picks(index, MoviesId, IndexKind.Movie, Now, kindsOff: new HashSet<SmartCollectionKind> { SmartCollectionKind.MoreLike, SmartCollectionKind.MicroGenre, SmartCollectionKind.Franchise });
		Assert.Same(ForYouPicks.None, all);
	}

	[Fact]
	public void BecauseYouWatched_IsMoreLikeAFilmOfThisLibraryPlayedLately_TitledSo()
	{
		var studio = "Circle Lately";
		var watched = Film("Heat", ["Crime"], 50, played: true, studio: studio, last: Now.AddDays(-3));
		var alike = Enumerable.Range(0, 10).Select(i => Film($"Heat alike {i}", ["Crime"], 20 + i, studio: studio)).ToList();
		var filler = Enumerable.Range(0, 200).Select(i => Film($"Filler {i}", ["Drama"], 30 + i, studio: $"Pictures {i}")).ToList(); // so the studio is rare among films
		var away = Film("Away Lately", ["Crime"], 50, played: true, studio: "Circle Away", last: Now.AddDays(-1), library: OtherMoviesId);
		var awayAlike = Enumerable.Range(0, 10).Select(i => Film($"Away alike {i}", ["Crime"], 20, studio: "Circle Away", library: OtherMoviesId)).ToList();
		var index = Index([watched, .. alike, .. filler, away, .. awayAlike]);

		var picks = ForYouBuild.Picks(index, MoviesId, IndexKind.Movie, Now);

		var like = Assert.Single(picks.BecauseYouWatched);
		Assert.Equal("Because you watched Heat", ForYouBuild.BecauseTitle(like));
		Assert.All(like.ItemIds, id => Assert.Contains(id, alike.Select(x => x.Id).Append(watched.Id)));
	}

	// ---- the view, in the library --------------------------------------------------------------------------------------------

	private sealed class FakeIndex(IndexSnapshot? saved) : IForYouIndex
	{
		public IndexSnapshot? Saved { get; set; } = saved;

		public int Reads { get; private set; }

		/// <summary>1.14: a read from the server that fails so (null: it answers <see cref="Saved"/>).</summary>
		public Exception? Fails { get; set; }

		/// <summary>1.14: the read waits for this (null: at once).</summary>
		public Task? Wait { get; set; }

		public IndexSnapshot? Current => null;

		public Task<IndexSnapshot?> SavedAsync() => Task.FromResult(Wait is null && Fails is null ? Saved : null);

		public async Task<IndexSnapshot?> GetAsync(CancellationToken cancellationToken = default)
		{
			Reads++;
			if (Wait is { } wait)
			{
				await wait;
			}

			return Fails is { } fails ? throw fails : Saved;
		}

		public event EventHandler<IndexSnapshot>? Changed;

		public void Raise(IndexSnapshot snapshot) => Changed?.Invoke(this, snapshot);

		public int Listeners => Changed?.GetInvocationList().Length ?? 0;
	}

	private LocalSettingsService Start()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	// the library's titles on the server, as cards (the index's entries of the Movies library)
	private static List<BaseItemDto> Cards(IEnumerable<IndexEntry> titles) =>
		[.. titles.Where(x => x.Kind == IndexKind.Movie && x.LibraryId == MoviesId).Select(Card)];

	private static BaseItemDto Card(IndexEntry entry)
	{
		var dto = entry.ToDto();
		dto.DateCreated = entry.Added;
		return dto;
	}

	private sealed record Opened(LibraryViewModel Vm, Mock<IJellyfinClient> Client, FakeIndex Index);

	private static async Task<Opened> Open(ILocalSettingsService settings, Guid user, object parameter, FakeIndex index, IReadOnlyList<BaseItemDto>? items = null, bool reloaded = false,
		bool laterPagesWait = false, IReadOnlyList<BaseItemDto>? resume = null, TimeSpan? resumeWait = null, bool lacksPlays = false)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(user);
		client.SetupGet(x => x.CardsLackPlays).Returns(lacksPlays); // 1.23.10: as native Silo says of its own cards
		client.SetupLibrary(items ?? Cards(Small()));
		if (resume is not null)
		{
			client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).ReturnsAsync(resume); // 1.14.1 (BH-1141-m3)
		}

		if (laterPagesWait)
		{
			// as a server answers: the pages after the first come later (a mock's answer at once reads every page before the first shows)
			client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
				.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, start, limit, withTotal, _) =>
				{
					if (start > 0)
					{
						await Task.Delay(30);
					}

					return LibraryPagesMock.Page(items ?? Cards(Small()), start, limit, withTotal);
				});
		}
		var vm = new LibraryViewModel(client.Object, settings) { ReloadedInPlace = () => reloaded };
		vm.GenreResumeWait = resumeWait ?? vm.GenreResumeWait;
		vm.ForYouIndexSource = index;
		vm.ForYouTime = new FixedTime(Now);
		await vm.OnNavigatedTo(parameter);
		await vm.RestLoaded;
		await vm.ForYouLoaded;
		return new Opened(vm, client, index);
	}

	private sealed class FixedTime(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

		public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("PST-ish", now.Offset, "PST-ish", "PST-ish");
	}

	// a change heard off the window's thread lands when the thread it was posted to runs it
	private static async Task Eventually(Func<bool> done)
	{
		var watch = Stopwatch.StartNew();
		while (!Safely() && watch.Elapsed < TimeSpan.FromSeconds(10))
		{
			await Task.Delay(10);
		}

		// (the rows change on the test runner's other thread meanwhile: a look mid-change is "not yet")
		bool Safely()
		{
			try
			{
				return done();
			}
			catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
			{
				return false;
			}
		}
	}

	private static LibraryPresetState Entry(LibraryViewModel vm, string id) => vm.Presets.Single(p => p.Id == id);

	private static string Lit(LibraryViewModel vm) => string.Join(",", vm.Presets.Where(p => p.IsOn).Select(p => p.Id));

	private static async Task Click(LibraryViewModel vm, string id)
	{
		vm.TogglePreset(Entry(vm, id).Preset);
		await vm.ForYouLoaded;
	}

	[Fact]
	public async Task ForYou_IsBesideAll_InMoviesAndShowsOnly_AndAllIsTheDefault()
	{
		var settings = Start();
		var user = Guid.NewGuid();
		var index = new FakeIndex(Index(Small()));

		var movies = (await Open(settings, user, Movies, index)).Vm;
		Assert.Equal(["all", "foryou", "unwatched", "favorites", "recent"], movies.Presets.Select(p => p.Id));
		Assert.Equal(("For you", "For you, rows of this library"), (Entry(movies, "foryou").Label, Entry(movies, "foryou").Name));
		Assert.Equal("all", Lit(movies));
		Assert.False(movies.IsForYou);
		Assert.Empty(movies.ForYouRows); // nothing made for a view not shown
		Assert.True(movies.ArrivalFocus || movies.FocusRequest >= 0 || movies.Items.Count > 0);

		Assert.Contains(((await Open(settings, user, Shows, index)).Vm).Presets, p => p.Id == "foryou");
		Assert.DoesNotContain(((await Open(settings, user, Music, index)).Vm).Presets, p => p.Id == "foryou");
		Assert.DoesNotContain(((await Open(settings, user, Playlist, index)).Vm).Presets, p => p.Id == "foryou");
	}

	[Fact]
	public async Task ForYou_ShowsTheGenresThenTheNewest_FromTheSavedIndex_WithNoServerRead()
	{
		var opened = await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(Small())));
		var vm = opened.Vm;

		await Click(vm, "foryou");

		Assert.True(vm.IsForYou);
		Assert.Equal("foryou", Lit(vm)); // For you alone is lit (the grid's entries describe the grid)
		Assert.Equal(ForYouState.Shown, vm.ForYouState);
		Assert.Equal([ForYouRowKind.Genres, ForYouRowKind.New], vm.ForYouRows.Take(2).Select(x => x.Kind));
		Assert.Equal(["Genres", "New in Movies"], vm.ForYouRows.Take(2).Select(x => x.Title));
		Assert.Equal(["Comedy", "Drama", "Thriller"], vm.ForYouRows[0].Tiles.Select(x => x.Title));
		Assert.Equal("Comedy, 4 films, 3 unwatched", vm.ForYouRows[0].Tiles[0].AutomationName);
		Assert.Equal("Comedy No Poster", vm.ForYouRows[1].Items[0].Name);
		Assert.Equal(0, opened.Index.Reads); // the saved index: the server isn't asked for it
		opened.Client.VerifyLibraryLoads(Times.Once()); // and the library isn't read again
	}

	[Fact]
	public async Task ASecondClickOnForYou_ShowsTheGridAsItWasLeft_ItsFiltersAndSortKept()
	{
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(Small())))).Vm;
		vm.Filter.Unwatched = true;
		vm.Filter.Genres.Add("Drama");
		vm.UpdateSortBy(ItemSortBy.DateCreated);
		var shown = vm.Items.Select(x => x.Name).ToList();

		await Click(vm, "foryou");
		Assert.True(vm.IsForYou);
		await Click(vm, "foryou");

		Assert.False(vm.IsForYou);
		Assert.True(vm.Filter.Unwatched);
		Assert.Equal(["Drama"], vm.Filter.Genres);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending), (vm.SortBy, vm.Order));
		Assert.Equal(shown, vm.Items.Select(x => x.Name));
		Assert.Equal("unwatched,recent", Lit(vm));
	}

	[Fact]
	public async Task UnderForYou_AnyOtherEntry_ShowsTheGridWithItOn_OneOnAlreadyStaysOn()
	{
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(Small())))).Vm;
		vm.Filter.Unwatched = true;

		await Click(vm, "foryou");
		await Click(vm, "unwatched"); // on already: the grid with it still on (never a second click's off)
		Assert.False(vm.IsForYou);
		Assert.True(vm.Filter.Unwatched);

		await Click(vm, "foryou");
		await Click(vm, "favorites"); // off: on
		Assert.False(vm.IsForYou);
		Assert.True(vm.Filter.Favorites);

		await Click(vm, "foryou");
		await Click(vm, "all"); // All: every title
		Assert.False(vm.IsForYou);
		Assert.Equal("all", Lit(vm));
		Assert.Equal(Cards(Small()).Count, vm.Items.Count);
	}

	[Fact]
	public async Task TheView_IsKeptPerLibraryAndUser_AcrossARestart()
	{
		var user = Guid.NewGuid();
		var index = new FakeIndex(Index(Small()));
		var vm = (await Open(Start(), user, Movies, index)).Vm;
		await Click(vm, "foryou");

		// a restart: a new settings service over the same file, a new page
		var again = (await Open(Start(), user, Movies, index)).Vm;
		Assert.True(again.IsForYou);
		Assert.Equal("foryou", Lit(again));
		Assert.Equal(ForYouState.Shown, again.ForYouState);
		Assert.False(again.ArrivalFocus); // the rows take the keyboard, not the hidden grid

		Assert.False((await Open(Start(), user, Shows, index)).Vm.IsForYou); // another library: its own
		Assert.False((await Open(Start(), Guid.NewGuid(), Movies, index)).Vm.IsForYou); // another user: their own

		// All again is kept too (nothing kept: the default)
		await Click(again, "foryou");
		Assert.False((await Open(Start(), user, Movies, index)).Vm.IsForYou);
	}

	[Fact]
	public async Task BackAndR_KeepTheView_AndTheGridsPlaceBehindIt()
	{
		var user = Guid.NewGuid();
		var settings = Start();
		var index = new FakeIndex(Index(Small()));
		var vm = (await Open(settings, user, Movies, index)).Vm;
		vm.Filter.Favorites = false;
		vm.Filter.Unwatched = true;
		await Click(vm, "foryou");

		// leaving for a title (the page's host keeps the place), then Back to the same view model
		vm.LeftAt(null);
		await vm.OnNavigatedFrom();
		Assert.Equal(0, index.Listeners); // the index isn't heard while the page is away
		await vm.Returned(Movies, stale: false);
		await vm.ForYouLoaded;
		Assert.True(vm.IsForYou);
		Assert.Equal(1, index.Listeners);
		Assert.True(vm.Filter.Unwatched);

		// R: a new view model for the same library, its place put back
		var r = (await Open(settings, user, Movies, index, reloaded: true)).Vm;
		Assert.True(r.IsForYou);
		Assert.True(r.Filter.Unwatched);
		Assert.Equal(ForYouState.Shown, r.ForYouState);
	}

	[Fact]
	public async Task WithNoIndexYet_TheLineSaysSo_AndTheRowsComeWithTheRead()
	{
		var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); // a first read takes a while
		var index = new FakeIndex(null) { Wait = reading.Task };
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, index)).Vm;
		await Click(vm, "foryou");

		Assert.Equal(ForYouState.Reading, vm.ForYouState);
		Assert.Equal(ForYouWords.ReadingText, vm.ForYouText);
		Assert.Equal(1, index.Reads); // a first read asked for (the rows come with it)

		// a first read's pages: the rows wait for the whole read
		index.Raise(Index(Small()) with { Reading = new IndexProgress(10, 100, null) });
		await vm.ForYouLoaded;
		Assert.Equal(ForYouState.Reading, vm.ForYouState);

		var whole = Index(Small());
		index.Saved = whole;
		index.Raise(whole);
		await Eventually(() => vm.ForYouState == ForYouState.Shown); // (Changed comes off the window's thread: posted to it)
		await vm.ForYouLoaded;
		Assert.Equal("Genres", vm.ForYouRows[0].Title);
		Assert.False(vm.HasForYouText);

		reading.SetResult(); // the read's own end, after its Changed: the rows stay
		await Task.Delay(50);
		await vm.ForYouLoaded;
		Assert.Equal(ForYouState.Shown, vm.ForYouState);
		Assert.Equal("Genres", vm.ForYouRows[0].Title);
	}

	[Fact]
	public async Task AnIndexWithNothingOfThisLibrary_SaysSo_AndAnotherSignInsIndexIsNeverShown()
	{
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index([Film("Away", ["Drama"], 1, library: OtherMoviesId)])))).Vm;
		await Click(vm, "foryou");
		Assert.Equal(ForYouState.Empty, vm.ForYouState);
		Assert.Equal(ForYouWords.EmptyText, vm.ForYouText);

		var someoneElses = Index(Small()) with { Key = HomeCache.FileKey("http://other", Guid.NewGuid()) };
		var other = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(someoneElses))).Vm;
		await Click(other, "foryou");
		Assert.Empty(other.ForYouRows);
		Assert.Equal(ForYouState.Reading, other.ForYouState);
	}

	[Fact]
	public async Task ANewIndex_RemakesTheRowsInPlace_TheSameRowObjects()
	{
		var index = new FakeIndex(Index(Small()));
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, index)).Vm;
		await Click(vm, "foryou");
		var genres = vm.ForYouRows[0];
		var tiles = genres.Tiles.ToList();

		var titles = Small();
		titles.Add(Film("Brand New", ["Horror"], 0));
		index.Raise(Index(titles));
		await Eventually(() => vm.ForYouRows[0].Tiles.Any(x => x.Title == "Horror") && vm.ForYouRows[1].Items[0].Name == "Brand New" && vm.ForYouState == ForYouState.Shown);
		await vm.ForYouLoaded;

		Assert.Same(genres, vm.ForYouRows[0]);
		Assert.Contains(vm.ForYouRows[0].Tiles, x => x.Title == "Horror");
		Assert.Equal("Brand New", vm.ForYouRows[1].Items[0].Name);
		Assert.NotEqual(tiles.Count, vm.ForYouRows[0].Tiles.Count);
	}

	[Fact]
	public async Task NewsSeeAll_ShowsTheGridNewestFirst_AndAGenreTileOpensTheGenresPage()
	{
		var titles = Small();
		titles.AddRange(Enumerable.Range(0, 25).Select(i => Film($"Extra {i}", ["Drama"], 50 + i)));
		LibraryGenre? opened = null;
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(titles)), Cards(titles))).Vm;
		vm.OpenGenre = x => opened = x;
		await Click(vm, "foryou");

		var fresh = vm.ForYouRows.Single(x => x.Kind == ForYouRowKind.New);
		Assert.True(fresh.HasSeeAll);
		vm.SeeAll(fresh);
		Assert.False(vm.IsForYou);
		Assert.True(vm.IsRecentSort);

		await Click(vm, "foryou");
		vm.OpenTile(vm.ForYouRows[0].Tiles[0]);
		Assert.Equal(new LibraryGenre(Movies, "Drama"), opened);
		Assert.False(vm.ForYouRows[0].HasSeeAll);
	}

	[Fact]
	public async Task AGenreWithNothingUnwatched_OpensOnEveryTitle_NeverOnNoUnwatchedMovies()
	{
		var titles = Small();
		titles.AddRange([Film("Western Seen", ["Western"], 9, played: true), Film("Western Seen Too", ["Western"], 10, played: true)]);
		var index = new FakeIndex(Index(titles));
		LibraryGenre? opened = null;
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, index, Cards(titles))).Vm;
		vm.OpenGenre = x => opened = x;
		await Click(vm, "foryou");

		var tiles = vm.ForYouRows.Single(x => x.Kind == ForYouRowKind.Genres).Tiles;
		vm.OpenTile(tiles.Single(t => t.Genre == "Western"));
		Assert.False(opened!.Unwatched);
		vm.OpenTile(tiles.Single(t => t.Genre == "Comedy"));
		Assert.True(opened!.Unwatched);

		var page = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Western", Unwatched: false), index, Cards(titles))).Vm;
		Assert.False(page.Filter.Unwatched);
		Assert.Equal(["Western Seen", "Western Seen Too"], page.Items.Select(x => x.Name));
		Assert.False(page.NoMatches);
	}

	// ---- the genre page ------------------------------------------------------------------------------------------------------

	[Fact]
	public async Task TheGenrePage_IsItsGenresUnwatchedTitles_NewestFirst_WithNoForYou()
	{
		var vm = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(Index(Small())))).Vm;

		Assert.True(vm.IsGenreView);
		Assert.Equal("Comedy", vm.Title);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending), (vm.SortBy, vm.Order));
		Assert.True(vm.Filter.Unwatched);
		Assert.Empty(vm.Filter.Genres); // the genre is the page, not a filter All could take off
		Assert.Equal(["Comedy No Poster", "Comedy New", "Comedy Old"], vm.Items.Select(x => x.Name));
		Assert.DoesNotContain(vm.Presets, p => p.Id == "foryou");
		Assert.Equal("All titles, 4", Entry(vm, "all").Name); // the genre's titles, not the library's

		await Click(vm, "all"); // All: every title of the genre
		Assert.Equal(4, vm.Items.Count);
	}

	[Fact]
	public async Task TheGenrePage_OfARareGenre_ReadsPastAFirstPageWithNoneOfIt_AndSaysNothingIsThereOnlyWhenSo()
	{
		// the library's first page (100 titles) holds no Western: the page reads on, never "Nothing in Western here" while there are some
		// 1.14: the server's pages are read only while there is no library index on this PC (a genre page is the index's otherwise)
		var titles = Enumerable.Range(0, 150).Select(i => Film($"Drama {i}", ["Drama"], i)).ToList();
		titles.AddRange([Film("Western One", ["Western"], 200), Film("Western Two", ["Western"], 201)]);
		var index = new FakeIndex(null);
		var vm = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Western"), index, Cards(titles), laterPagesWait: true)).Vm;

		Assert.Equal(LoadStatus.Loaded, vm.State.Status);
		Assert.Equal(["Western One", "Western Two"], vm.Items.Select(x => x.Name));
		Assert.Equal("All titles, 2", Entry(vm, "all").Name);
		Assert.DoesNotContain(vm.Facets.SelectMany(f => f.Options), o => o.Value == "Drama"); // its Filter menu is the genre's titles'

		// a genre with no titles once every page is in says so
		var none = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Musical"), index, Cards(titles), laterPagesWait: true)).Vm;
		Assert.Equal(LoadStatus.Empty, none.State.Status);
		Assert.Equal("Nothing in Musical here", none.State.Title);
	}

	[Fact]
	public async Task SaveAsCollection_OnAGenrePage_KeepsTheGenre_NeverTheWholeLibrarysUnwatched()
	{
		var vm = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(Index(Small())))).Vm;
		var saved = new KeepSaved();
		vm.SavedFilters = saved;

		Assert.True(vm.CanSaveFilter);
		Assert.Equal("Unwatched Comedy", vm.SuggestedSaveName);
		Assert.True(await vm.SaveFilterAs(vm.SuggestedSaveName));
		var filter = Assert.Single(saved.Filters);
		Assert.Equal(["Comedy"], filter.Genres);
		Assert.Equal("Comedy", filter.Genre);
		Assert.True(filter.Unwatched);
		// what the saved collection shows is what the page showed
		Assert.Equal(vm.Items.Select(x => x.Name).Order(), NixieCollection.Keeps(NixieLibraryPresetSource.ToSaved(filter), Cards(Small())).Select(x => x.Name).Order());

		// the library's own page: its filters alone, as ever
		var library = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(Small())))).Vm;
		library.Filter.Unwatched = true;
		Assert.Equal("Unwatched", library.SuggestedSaveName);
	}

	// 1.14 (the review's Minor 3): Comedy's page with Drama picked shows Comedy and Drama; the collection saved from it took either (Comedy or
	// Drama), so it held the Dramas that aren't comedies. Now the page and the collection agree
	[Fact]
	public async Task AGenrePickedOnAGenresPage_IsThatGenreAndThePages_InThePageAndInTheCollectionSavedFromIt()
	{
		var titles = Small();
		titles.AddRange([Film("Comedy Drama", ["Comedy", "Drama"], 2), Film("Comedy Drama Seen", ["Comedy", "Drama"], 3, played: true)]);
		var vm = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(Index(titles)), Cards(titles))).Vm;
		var saved = new KeepSaved();
		vm.SavedFilters = saved;
		vm.Filter.Genres.Add("Drama");

		Assert.Equal(["Comedy Drama"], vm.Items.Select(x => x.Name)); // the page: Comedy and Drama, unwatched
		Assert.Equal("Unwatched Comedy, Drama", vm.SuggestedSaveName);
		Assert.True(await vm.SaveFilterAs(vm.SuggestedSaveName));
		var filter = Assert.Single(saved.Filters);
		Assert.Equal(["Drama"], filter.Genres);
		Assert.Equal("Comedy", filter.Genre);

		var collection = NixieLibraryPresetSource.ToSaved(filter);
		Assert.Equal(["Comedy Drama"], NixieCollection.Keeps(collection, Cards(titles)).Select(x => x.Name)); // never Drama A, B or C
		Assert.Equal("Comedy · Drama · Unwatched", collection.Describe());

		// a library's own page saves as ever (no genre of its own)
		var library = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(titles)), Cards(titles))).Vm;
		library.SavedFilters = saved;
		library.Filter.Genres.Add("Drama");
		Assert.True(await library.SaveFilterAs("Drama"));
		Assert.Null(saved.Filters[^1].Genre);
		Assert.Equal(Cards(titles).Where(x => x.Genres!.Contains("Drama")).Select(x => x.Name).Order(),
			NixieCollection.Keeps(NixieLibraryPresetSource.ToSaved(saved.Filters[^1]), Cards(titles)).Select(x => x.Name).Order()); // every Drama
	}

	private sealed class KeepSaved : ISavedFilters
	{
		public List<LibrarySavedFilter> Filters { get; } = [];

		public Task<bool> SaveFilter(string name, LibrarySavedFilter filter)
		{
			Filters.Add(filter);
			return Task.FromResult(true);
		}
	}

	// ---- 1.14: the review of foryou ------------------------------------------------------------------------------------------------

	// the review's Major 1: a genre page read every page of the library from the server and kept the genre's (about 190 requests on
	// 190,000 titles; an old genre showed placeholders for minutes). It is made from the library index on this PC: every title at once
	// Nixie 1.23.10 (the review round): on native Silo the library's own cards carry no last play and no play count, so its Sort offers
	// neither; a genre page's cards are the index's, which keeps both: its Sort offers them and they sort. Only a genre page on the server's
	// cards (no index on this PC yet) loses them.
	[Fact]
	public async Task TheGenrePage_OnAServerWhoseCardsLackPlays_StillSortsByDatePlayedAndPlayCount_FromTheIndex()
	{
		var titles = Enumerable.Range(0, 6).Select(i => Film($"Western {i}", ["Western"], i, played: i is 2 or 4, last: i == 2 ? Now.AddDays(-1) : i == 4 ? Now.AddDays(-9) : null)).ToList();
		var genre = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Western", Unwatched: false), new FakeIndex(Index(titles)), Cards(titles), lacksPlays: true)).Vm;

		Assert.Contains(ItemSortBy.DatePlayed, genre.SortKeys);
		Assert.Contains(ItemSortBy.PlayCount, genre.SortKeys);
		genre.SetSort(ItemSortBy.DatePlayed, SortOrder.Descending);
		Assert.Equal(["Western 2", "Western 4"], genre.Items.Take(2).Select(x => x.Name)); // the last played first
		Assert.Equal(ItemSortBy.DatePlayed, genre.SortBy);

		// the library's own page there: neither (its cards are the server's)
		var library = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(titles)), Cards(titles), lacksPlays: true)).Vm;
		Assert.DoesNotContain(ItemSortBy.DatePlayed, library.SortKeys);
		Assert.DoesNotContain(ItemSortBy.PlayCount, library.SortKeys);
	}

	[Fact]
	public async Task TheGenrePage_IsMadeFromTheLibraryIndexOnThisPC_EveryTitleAtOnce_NoServerPageRead()
	{
		var titles = Enumerable.Range(0, 400).Select(i => Film($"Drama {i:D3}", ["Drama"], i, year: 1950 + i % 70)).ToList();
		titles.AddRange(Enumerable.Range(0, 250).Select(i => Film($"Western {i:D3}", [i % 2 == 0 ? "Western" : "western "], 500 + i, year: 1940 + i % 30)));
		var opened = await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Western"), new FakeIndex(Index(titles)), Cards(titles));
		var vm = opened.Vm;

		opened.Client.Verify(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
		Assert.Equal(LoadStatus.Loaded, vm.State.Status);
		Assert.False(vm.IsLoadingMore);
		Assert.Equal(250, vm.Items.Count); // every Western (any case), unwatched, the newest first
		Assert.Equal("Western 000", vm.Items[0].Name);
		Assert.Equal("Western 249", vm.Items[^1].Name);
		Assert.Equal("All titles, 250", Entry(vm, "all").Name);

		// the grid's other sorts and the Filter menu read what the index keeps
		Assert.All(vm.Items, x => Assert.NotNull(x.Dto.DateCreated));
		Assert.Contains(vm.Facets.Single(f => f.Group == FilterGroup.Years).Options, o => o.Value == "1940");
		vm.Filter.Years.Add("1940");
		Assert.Equal(9, vm.Items.Count); // 1940, 1970, ... every 30th of the 250
	}

	/// <summary>
	/// Nixie 1.14.1 (BH-1141-m3): a genre page's cards are made from the index, which keeps no position: a half-watched film had no bar and no
	/// "n% watched" though the library's grid showed both. The server's resume list, read beside the index's titles, gives them.
	/// </summary>
	[Fact]
	public async Task TheGenrePage_ATitleUnderWay_ShowsHowFarInItIs_AsTheLibrarysGridDoes()
	{
		var titles = Small();
		var underWay = titles.Single(x => x.Name == "Comedy New");
		var resume = new BaseItemDto
		{
			Id = underWay.Id, Name = underWay.Name, Type = BaseItemDto_Type.Movie,
			UserData = new UserItemDataDto { PlaybackPositionTicks = 30_000_000_000, PlayedPercentage = 45, LastPlayedDate = Now.AddHours(-2) },
		};
		var episode = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Episode, UserData = new UserItemDataDto { PlayedPercentage = 10 } };

		var vm = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(Index(titles)), Cards(titles), resume: [resume, episode])).Vm;

		var card = vm.Items.Single(x => x.Id == underWay.Id);
		Assert.Equal(45, card.Dto.UserData!.PlayedPercentage);
		Assert.Equal(30_000_000_000, card.Dto.UserData.PlaybackPositionTicks);
		Assert.Contains("45% watched", ItemLabels.CardName(card)); // what Narrator reads, as the bar shows
		Assert.All(vm.Items.Where(x => x.Id != underWay.Id), x => Assert.Null(x.Dto.UserData!.PlayedPercentage));
	}

	/// <summary>
	/// Nixie 1.14.1 (the review of BH-1141-m3: does a bar follow a play when the user comes Back?): a genre page is kept for Back as the
	/// library's grid is, and Back keeps its cards (nothing read again, the index's cards not made anew over them), so the play's new place
	/// the navigation service gives a kept page on Back (RecentPlays published it after the stop) lands on the cards shown.
	/// </summary>
	[Fact]
	public async Task TheGenrePage_IsKeptForBack_WithItsCards_AsTheLibrarysGridIs()
	{
		var titles = Small();
		var opened = await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(Index(titles)), Cards(titles), resume: []);
		var vm = opened.Vm;
		Assert.True(vm.CanKeep);
		var cards = vm.Items.ToList();
		opened.Client.Invocations.Clear();

		await ((FluentFin.Contracts.ViewModels.IKeptOnBack)vm).Returned(new LibraryGenre(Movies, "Comedy"), stale: true);

		Assert.Equal(cards, vm.Items); // the same cards, which hear the play's new place
		Assert.DoesNotContain(opened.Client.Invocations, x => x.Method.Name is nameof(IJellyfinClient.GetContinueWatchingAll) or nameof(IJellyfinClient.GetLibraryItems));
	}

	/// <summary>Nixie 1.14.1 (BH-1141-m3): a resume list slower than the page's wait leaves the bars off, never the page.</summary>
	[Fact]
	public async Task TheGenrePage_AResumeListThatDoesntCome_LeavesTheBarsOff_NotThePage()
	{
		var titles = Small();
		var never = new TaskCompletionSource<IReadOnlyList<BaseItemDto>?>();
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		client.SetupLibrary(Cards(titles));
		client.Setup(x => x.GetContinueWatchingAll(It.IsAny<CancellationToken>())).Returns(never.Task);
		var vm = new LibraryViewModel(client.Object, Start()) { ForYouIndexSource = new FakeIndex(Index(titles)), ForYouTime = new FixedTime(Now), GenreResumeWait = TimeSpan.FromMilliseconds(50) };

		await vm.OnNavigatedTo(new LibraryGenre(Movies, "Comedy")).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(LoadStatus.Loaded, vm.State.Status);
		Assert.Equal(["Comedy No Poster", "Comedy New", "Comedy Old"], vm.Items.Select(x => x.Name));
		Assert.All(vm.Items, x => Assert.Null(x.Dto.UserData!.PlayedPercentage));
	}

	// with no index of the library on this PC yet, the page reads the server's pages (as 1.13 did) and says so in the log
	[Fact]
	public async Task TheGenrePage_WithNoIndexYet_ReadsTheServersPages()
	{
		var titles = Small();
		var opened = await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(null), Cards(titles));
		opened.Client.VerifyLibraryLoads(Times.Once());
		Assert.Equal(["Comedy No Poster", "Comedy New", "Comedy Old"], opened.Vm.Items.Select(x => x.Name));

		var away = await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), new FakeIndex(Index([Film("Away", ["Comedy"], 1, library: OtherMoviesId)])), Cards(titles));
		away.Client.VerifyLibraryLoads(Times.Once()); // an index without this library
		Assert.Equal(3, away.Vm.Items.Count);
	}

	// the review's Minor 4: the genre page showed titles marked Not interested (For you's rows leave them out)
	[Fact]
	public async Task TheGenrePage_LeavesOutTitlesMarkedNotInterested_AndItsTileCountsWhatItShows()
	{
		var titles = Small();
		var marked = titles.Single(x => x.Name == "Comedy New").Id;
		var index = new FakeIndex(Index(titles, [marked]));
		var library = (await Open(Start(), Guid.NewGuid(), Movies, index, Cards(titles))).Vm;
		await Click(library, "foryou");
		var tile = library.ForYouRows.Single(x => x.Kind == ForYouRowKind.Genres).Tiles.Single(t => t.Genre == "Comedy");
		Assert.Equal("Comedy, 3 films, 2 unwatched", tile.AutomationName);

		var page = (await Open(Start(), Guid.NewGuid(), new LibraryGenre(Movies, "Comedy"), index, Cards(titles))).Vm;
		Assert.Equal(["Comedy No Poster", "Comedy Old"], page.Items.Select(x => x.Name));
		await Click(page, "all");
		Assert.Equal(3, page.Items.Count); // the tile's 3
		Assert.DoesNotContain(page.Items, x => x.Id == marked);
	}

	// the review's Major 2 (with qol's kept filters): a filter picked on a genre page was kept as its library's (2020 on Comedy's page
	// saved Unwatched and 2020 as Movies' filters, so Movies opened on them)
	[Fact]
	public async Task AFilterPickedOnAGenrePage_IsNeverKeptAsItsLibrarysFilters()
	{
		var user = Guid.NewGuid();
		var settings = Start();
		var index = new FakeIndex(Index(Small()));
		var genre = (await Open(settings, user, new LibraryGenre(Movies, "Comedy"), index)).Vm;
		genre.Filter.Years.Add("2020");
		genre.Filter.Favorites = true;
		genre.ClearFilters();
		genre.Filter.Years.Add("2010");

		var library = (await Open(settings, user, Movies, index)).Vm;
		Assert.Empty(library.Filter.Years);
		Assert.False(library.Filter.Unwatched);
		Assert.False(library.Filter.Favorites);
		Assert.Equal(0, library.FilterCount);
		Assert.Null(KeptChoices.Read(settings, null, user, LibraryFilterKeep.ViewOf(MoviesId)));

		// the library's own filters, kept, are untouched by a genre page
		library.Filter.Genres.Add("Drama");
		var again = (await Open(settings, user, new LibraryGenre(Movies, "Comedy"), index)).Vm;
		again.Filter.Unwatched = false;
		again.Filter.Years.Add("2010");
		var back = (await Open(settings, user, Movies, index)).Vm;
		Assert.Equal(["Drama"], back.Filter.Genres);
		Assert.Empty(back.Filter.Years);
		Assert.False(back.Filter.Unwatched);
	}

	// the review's Minor 5: a first read of the library that failed left "Nixie is reading this library" up for good
	[Fact]
	public async Task AReadOfTheLibraryThatFails_SaysWhy_WithTryAgain_AndTryAgainMakesTheRows()
	{
		var index = new FakeIndex(null) { Fails = new HttpRequestException("no route") };
		var vm = (await Open(Start(), Guid.NewGuid(), Movies, index)).Vm;
		await Click(vm, "foryou");

		await Eventually(() => vm.ForYouState == ForYouState.Failed);
		Assert.StartsWith("Couldn't read this library for these rows. ", vm.ForYouText);
		Assert.Contains("Check this PC's connection, then select Try again.", vm.ForYouText);
		Assert.True(vm.HasForYouText);
		Assert.True(vm.CanRetryForYou);
		Assert.Empty(vm.ForYouRows);

		// Try again: the rows, the reason gone
		index.Fails = null;
		index.Saved = Index(Small());
		vm.RetryForYou();
		await vm.ForYouLoaded;
		await Eventually(() => vm.ForYouState == ForYouState.Shown);
		await vm.ForYouLoaded;
		Assert.Equal("Genres", vm.ForYouRows[0].Title);
		Assert.False(vm.CanRetryForYou);
		Assert.False(vm.HasForYouText);

		// a read that answered nothing says so too; the grid (All) and leaving end it
		var none = (await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(null))).Vm;
		await Click(none, "foryou");
		await Eventually(() => none.ForYouState == ForYouState.Failed);
		Assert.StartsWith("Couldn't read this library for these rows. ", none.ForYouText);
		await Click(none, "all");
		Assert.Equal(ForYouState.Idle, none.ForYouState);
		Assert.False(none.CanRetryForYou);
	}

	// the review's Minor 6: each visit made the rows with passes over the whole index on the window's thread (190,000 titles)
	[Fact]
	public async Task ForYousRows_AndAGenrePage_PassOverTheIndexOffTheWindowsThread()
	{
		var titles = Small();
		titles.AddRange([Film("Saga 1", ["Action"], 9, collection: "9301"), Film("Saga 2", ["Action"], 9, collection: "9301"), Film("Saga 3", ["Action"], 9, collection: "9301")]);
		var entries = new WatchedEntries(titles);
		var snapshot = new IndexSnapshot([], entries, new Dictionary<Guid, SeriesPlays>(), HasPeople: true, Now);
		var settings = Start();
		var user = Guid.NewGuid();
		using var ui = new OneThread();

		var rows = await await ui.Run(async () =>
		{
			var vm = (await Open(settings, user, Movies, new FakeIndex(snapshot), Cards(titles))).Vm;
			await Click(vm, "foryou");
			await vm.ForYouLoaded;
			return vm.ForYouRows.Select(x => x.Title).ToList();
		});
		var page = await await ui.Run(async () =>
			(await Open(settings, user, new LibraryGenre(Movies, "Comedy"), new FakeIndex(snapshot), Cards(titles))).Vm.Items.Select(x => x.Name).ToList());

		Assert.Contains("Genres", rows);
		Assert.Contains("Franchises", rows);
		Assert.Equal(["Comedy No Poster", "Comedy New", "Comedy Old"], page);
		Assert.NotEmpty(entries.Threads);
		Assert.DoesNotContain(ui.Thread.ManagedThreadId, entries.Threads);

		// made once an index: the next visit's first rows are the same, at once
		Assert.Same(ForYouBuild.QuickAsync(snapshot, MoviesId, IndexKind.Movie), ForYouBuild.QuickAsync(snapshot, MoviesId, IndexKind.Movie));
	}

	// an index's titles that say which thread passes over them
	private sealed class WatchedEntries(IReadOnlyList<IndexEntry> inner) : IReadOnlyList<IndexEntry>
	{
		public ConcurrentBag<int> Threads { get; } = [];

		public IndexEntry this[int index]
		{
			get
			{
				Threads.Add(Environment.CurrentManagedThreadId);
				return inner[index];
			}
		}

		public int Count => inner.Count;

		public IEnumerator<IndexEntry> GetEnumerator()
		{
			Threads.Add(Environment.CurrentManagedThreadId);
			return inner.GetEnumerator();
		}

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}

	// one thread and its queue, as the window's DispatcherQueue context is: whatever is posted to it runs on that thread
	private sealed class OneThread : SynchronizationContext, IDisposable
	{
		private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

		public OneThread()
		{
			Thread = new Thread(() =>
			{
				SetSynchronizationContext(this);
				foreach (var (callback, state) in _queue.GetConsumingEnumerable())
				{
					callback(state);
				}
			}) { IsBackground = true };
			Thread.Start();
		}

		public Thread Thread { get; }

		public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

		public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

		public Task<T> Run<T>(Func<T> work)
		{
			var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
			Post(_ =>
			{
				try
				{
					done.SetResult(work());
				}
				catch (Exception ex)
				{
					done.SetException(ex);
				}
			}, null);
			return done.Task;
		}

		public void Dispose() => _queue.CompleteAdding();
	}

	// the review's Minor 7: a franchise the server already has as a collection (its box set) showed in Franchises too
	[Fact]
	public async Task AFranchiseTheServerHasAsACollection_ShowsOnceAsIt_NotInFranchises()
	{
		List<IndexEntry> Titles()
		{
			var titles = Small();
			titles.AddRange([Film("Saga 1", ["Action"], 9, collection: "9401", year: 2001), Film("Saga 2", ["Action"], 9, collection: "9401", year: 2003),
				Film("Saga 3", ["Action"], 9, collection: "9401", year: 2005)]);
			titles.AddRange([Film("Other 1", ["Action"], 9, collection: "9402", year: 2001), Film("Other 2", ["Action"], 9, collection: "9402", year: 2003),
				Film("Other 3", ["Action"], 9, collection: "9402", year: 2005)]);
			return titles;
		}

		async Task<List<string?>> Franchises(BaseItemDto[] boxSets)
		{
			var titles = Titles();
			var opened = await Open(Start(), Guid.NewGuid(), Movies, new FakeIndex(Index(titles)), Cards(titles));
			opened.Client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. boxSets] });
			await Click(opened.Vm, "foryou");
			return [.. opened.Vm.ForYouRows.Where(x => x.Kind == ForYouRowKind.Franchises).SelectMany(x => x.Tiles).Select(t => t.Collection?.TmdbCollection).Order()];
		}

		Assert.Equal(["9401", "9402"], await Franchises([]));
		var boxed = new BaseItemDto { Id = Guid.NewGuid(), Name = "Saga Collection", Type = BaseItemDto_Type.BoxSet, ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = "9401" } } };
		Assert.Equal(["9402"], await Franchises([boxed]));
	}

	[Fact]
	public async Task TheGenrePage_NeverTouchesTheLibrarysKeptSortOrView_AndKeepsItsOwnPlace()
	{
		var user = Guid.NewGuid();
		var settings = Start();
		var index = new FakeIndex(Index(Small()));
		var library = (await Open(settings, user, Movies, index)).Vm;
		library.UpdateSortBy(ItemSortBy.CommunityRating);
		await Click(library, "foryou");

		var genre = (await Open(settings, user, new LibraryGenre(Movies, "Comedy"), index)).Vm;
		genre.UpdateSortBy(ItemSortBy.Name);
		genre.Filter.Unwatched = false;
		genre.LeftAt(null);

		var again = (await Open(settings, user, Movies, index)).Vm;
		Assert.Equal(ItemSortBy.CommunityRating, again.SortBy);
		Assert.True(again.IsForYou);

		// the genre page's R: its own place (by title, everything), never the library's
		var r = (await Open(settings, user, new LibraryGenre(Movies, "Comedy"), index, reloaded: true)).Vm;
		Assert.Equal(ItemSortBy.Name, r.SortBy);
		Assert.False(r.Filter.Unwatched);
		Assert.Equal(4, r.Items.Count);
		// the library's R is its own too
		library.LeftAt(null);
		var libraryR = (await Open(settings, user, Movies, index, reloaded: true)).Vm;
		Assert.Equal(ItemSortBy.CommunityRating, libraryR.SortBy);
	}

	[Fact]
	public void TheGenrePage_LightsItsLibrarysTab_AndIsOnePagePerLibraryAndGenre()
	{
		var tabs = TopTabs.Build([Movies, Shows], []);
		var lit = TopTabs.MarkFor(tabs, TopTabs.LibraryKey, new LibraryGenre(Movies, "Comedy"), new TopMark(TopTabs.HomeKey));
		Assert.Equal(TopTabs.MarkFor(tabs, TopTabs.LibraryKey, Movies, null), lit);

		Assert.Equal(new LibraryGenre(Movies, "Comedy"), new LibraryGenre(new BaseItemDto { Id = MoviesId }, "Comedy"));
		Assert.NotEqual(new LibraryGenre(Movies, "Comedy"), new LibraryGenre(Movies, "Drama"));
		Assert.NotEqual(new LibraryGenre(Movies, "Comedy").PlaceKey, MoviesId);
		Assert.Equal(new LibraryGenre(Movies, "Comedy").PlaceKey, new LibraryGenre(Movies, "Comedy").PlaceKey);
	}
}
