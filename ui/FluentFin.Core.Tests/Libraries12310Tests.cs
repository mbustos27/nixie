using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.10 (the shipped-feature review of Libraries, its three Majors): the library page over the real <see cref="SiloClient"/> and a
/// test-only Silo (<see cref="FakeSiloCatalog"/>), where the earlier tests used a mocked client that answers null.
/// <list type="bullet">
/// <item><b>1:</b> a failed library read says whose failure it was: only a read that got no answer names this PC's connection.</item>
/// <item><b>2:</b> a pause Silo asks for part way through a big library is waited out and the read goes on; one longer than the reader waits
/// stops the read, said on the page, with a way to go on from where it stopped.</item>
/// <item><b>3:</b> Sort offers no key the cards of a native Silo library can't be sorted by.</item>
/// </list>
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed partial class Libraries12310Tests : IDisposable // (partial: 1.23.11's follow-ups share its test Silo, Libraries12311Tests.cs)
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-12310-lib-" + Guid.NewGuid().ToString("N"));
	private readonly FakeSiloCatalog _fake = new();
	private readonly SiloBudget _budget = SiloBudget.Fresh();
	private readonly List<TimeSpan> _waited = [];
	private readonly SiloClient _client;
	private long _now = 1_000_000; // the budget's clock, in milliseconds: a wait moves it on, nothing else does

	/// <summary>What the next library pages answer instead of the list (null: the list), by how many were asked since the load began.</summary>
	private Func<int, SiloException?> _refuses = _ => null;
	private int _pagesAsked;

	static Libraries12310Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public Libraries12310Tests()
	{
		_budget.Ticks = () => Interlocked.Read(ref _now);
		_budget.Delay = (wait, _) =>
		{
			lock (_waited)
			{
				_waited.Add(wait);
			}

			Interlocked.Add(ref _now, (long)wait.TotalMilliseconds + 1);
			return Task.CompletedTask;
		};
		_fake.Route("/api/v2/user/libraries", "user-libraries")
			.Route("/api/v2/catalog/search/capabilities", "search-capabilities")
			.Route("/api/v2/catalog/filters", "filters-movies")
			.Route("/api/v2/catalog", "catalog-movies-p1");
		_client = new SiloClient();
		_client.BeginCatalog(Read, _budget, new SiloIds(_folder, "qa-server"), usePictures: false);
	}

	public void Dispose()
	{
		_client.EndCatalog();
		TestFolder.Delete(_folder);
	}

	// Silo's reads: a library page (the catalog by library) may be refused; everything else is the fake's
	private Task<JsonDocument> Read(string path, CancellationToken cancellationToken)
	{
		if (path.StartsWith("/api/v2/catalog?library_id=", StringComparison.Ordinal) && !path.Contains("limit=1&", StringComparison.Ordinal) && !path.EndsWith("limit=1", StringComparison.Ordinal)
			&& _refuses(Interlocked.Increment(ref _pagesAsked)) is { } refusal)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (refusal is { Failure: SiloFailure.Busy, RetryAfter: { } asked })
			{
				_budget.HoldFor(asked); // as SiloApi holds the account's reads on a 429
			}

			throw refusal;
		}

		return _fake.Read(path, cancellationToken);
	}

	private async Task<BaseItemDto> Movies() => (await _client.GetUserViews())[0];

	private static string Server => LoadMessages.ServerName() is var name && name == "the server" ? "The server" : name;

	// ---- 1: whose failure it was -------------------------------------------------------------------------------------------------

	public static TheoryData<string> Failures => ["403", "404", "429", "500", "503", "held", "unreachable"];

	private SiloException? Failure(string kind) => kind switch
	{
		"403" => new SiloException(SiloFailure.Other, 403, code: "forbidden"),
		"404" => new SiloException(SiloFailure.Other, 404, code: "not_found"),
		"429" => new SiloException(SiloFailure.Busy, 429, code: "rate_limited"), // (no Retry-After: nothing is held, the answer itself fails the read)
		"500" => new SiloException(SiloFailure.Other, 500, code: "internal"),
		"503" => new SiloException(SiloFailure.Busy, 503, code: "unavailable"),
		"unreachable" => new SiloException(SiloFailure.Unreachable),
		_ => null,
	};

	private static string Words(string kind) => kind switch
	{
		"403" => $"{Server} refused the request. Select Try again; if it keeps happening, its owner may need to know.",
		"404" => $"{Server} doesn't have it any more. Go back to pick another.",
		"429" or "503" => $"{Server} is busy just now. Select Try again in a minute.",
		"500" => $"{Server} had a problem answering just now. Select Try again; if it keeps happening, its owner may need to know.",
		"held" => $"{Server} asked {AppIdentity.Name} to wait a moment before asking again. Try again in a minute.",
		_ => $"{AppIdentity.Name} couldn't get it from {LoadMessages.ServerName()} just now. Check this PC's connection, then select Try again.",
	};

	[Theory]
	[MemberData(nameof(Failures))]
	public async Task ALibraryThatCouldNotBeRead_SaysWhoseFailureItWas_OnlyNoAnswerNamesTheConnection(string kind)
	{
		var movies = await Movies();
		if (kind == "held")
		{
			_budget.HoldFor(TimeSpan.FromMinutes(20)); // a pause still running, longer than any read waits: nothing is sent
		}
		else
		{
			var failure = Failure(kind)!;
			_refuses = _ => failure;
		}

		var vm = new LibraryViewModel(_client);
		await vm.OnNavigatedTo(movies);

		Assert.Equal(LoadStatus.Failed, vm.State.Status);
		Assert.Equal(("Couldn't load this library", Words(kind)), (vm.State.Title, vm.State.Message));
		Assert.Equal(kind == "unreachable", vm.State.Message.Contains("connection", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain("your server", vm.State.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Theory]
	[InlineData("403")]
	[InlineData("500")]
	[InlineData("503")]
	[InlineData("unreachable")]
	public async Task TheLibrariesPage_SaysWhoseFailureItWas(string kind)
	{
		var failure = Failure(kind)!;
		_fake.Route("/api/v2/user/libraries", (_, _) => throw failure);
		var vm = new LibrariesLandingPageViewModel(_client, Mock.Of<INavigationServiceCore>());
		await vm.OnNavigatedTo(new object());

		Assert.Equal(("Couldn't load your libraries", Words(kind)), (vm.State.Title, vm.State.Message));
		Assert.Equal(kind == "unreachable", vm.State.Message.Contains("connection", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task ATitleSiloNoLongerHas_SaysSo_ThroughTheRealRead()
	{
		// (the one earlier test of these words filled the trace by hand; a real Silo read never did)
		var gone = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-194");
		Assert.NotNull(await _client.GetLibraryItems(await Movies(), 0, 50)); // (its id is known from a library page, as a card's is)
		var state = new LoadState("this movie");
		await state.RunAsync(async () => await _client.GetItem(gone) is null ? LoadMessages.CouldNotLoadTitle("this movie") : LoadOutcome.Loaded);

		Assert.Equal("Couldn't load this movie", state.Title);
		Assert.StartsWith($"{Server} doesn't have it any more.", state.Message, StringComparison.Ordinal);
	}

	// ---- 2: a pause part way through a big library ---------------------------------------------------------------------------------

	private const int Big = 6_000;

	private async Task<(UiThread Ui, LibraryViewModel Page)> OpenBig()
	{
		_fake.List = FakeSiloCatalog.Films(Big);
		var movies = await Movies();
		_pagesAsked = 0;
		var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(_client));
		await ui.Run(() => vm.OnNavigatedTo(movies)).WaitAsync(TimeSpan.FromSeconds(30));
		return (ui, vm);
	}

	[Fact]
	public async Task APauseSiloAsksForPartWay_IsWaitedOut_AndEveryTitleComes()
	{
		// the fifth page answers 429, Retry-After 30 s: the account is held that long, as SiloApi holds it
		_refuses = asked => asked == 5 ? new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(30), code: "rate_limited") : null;
		var (ui, vm) = await OpenBig();
		using var _ = ui;
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(60));

		Assert.True(_pagesAsked > 5, $"{_pagesAsked} pages asked: the pause was never reached");
		var (stopped, more, count, text, offered) = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.Items.Count, vm.LibraryCountText, vm.CanLoadRest));
		Assert.Equal((false, false, Big, "6,000 movies", false), (stopped, more, count, text, offered));
		Assert.Equal(Big, (await ui.Invoke(() => vm.Items.Select(x => x.Id).Distinct().Count())));
		// the pause Silo asked for was waited, once, as long as it asked
		TimeSpan[] waits;
		lock (_waited)
		{
			waits = [.. _waited.Where(x => x > TimeSpan.FromSeconds(10))];
		}

		Assert.InRange(Assert.Single(waits).TotalSeconds, 29, 31);
	}

	[Fact]
	public async Task APauseLongerThanTheReadWaits_StopsIt_SaidOnThePage_AndLoadTheRestGoesOnFromThere()
	{
		var pause = LibraryPageReader.AskedPauseMost * 2;
		_refuses = asked => asked == 5 ? new SiloException(SiloFailure.Busy, 429, pause, code: "rate_limited") : null;
		var (ui, vm) = await OpenBig();
		using var _ = ui;
		await (await ui.Invoke(() => vm.RestLoaded)).WaitAsync(TimeSpan.FromSeconds(60));

		// stopped, said so, and never shown as the whole library; nothing was waited (the page is not held for ten minutes)
		var (stopped, more, count, text, offered) = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.Items.Count, vm.LibraryCountText, vm.CanLoadRest));
		Assert.True(count is > 0 and < Big, $"{count} titles");
		// (1.23.11: and why, with until when: StoppedByAPauseStillRunning in Libraries12311Tests.cs)
		Assert.Equal((true, false, true), (stopped, more, offered));
		Assert.StartsWith($"{count:N0} of 6,000 movies · the rest didn't load", text, StringComparison.Ordinal);
		lock (_waited)
		{
			Assert.DoesNotContain(_waited, x => x > TimeSpan.FromSeconds(10));
		}

		// pressed while a pause longer than a press waits (AskedPauseMost) still runs: nothing is sent, the page says the same, the button stays
		var askedBefore = _pagesAsked;
		await ui.Run(async () =>
		{
			vm.LoadRest();
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(30));
		Assert.Equal((true, true, count, askedBefore), await ui.Invoke(() => (vm.LoadStopped, vm.CanLoadRest, vm.Items.Count, _pagesAsked)));

		// five minutes of the pause left (more than a page waits by itself): pressed, they are waited out, with nothing sent before, and
		// the read goes on from where it stopped (no title twice, none missed). The button did nothing the person could see before.
		Interlocked.Add(ref _now, (long)(pause - TimeSpan.FromMinutes(5)).TotalMilliseconds);
		await ui.Run(async () =>
		{
			vm.LoadRest();
			vm.LoadRest(); // a second press does nothing more (no title comes twice)
			await vm.RestLoaded;
		}).WaitAsync(TimeSpan.FromSeconds(60));
		lock (_waited)
		{
			Assert.Single(_waited, x => x > LibraryPageReader.PauseMost && x < TimeSpan.FromMinutes(6));
		}

		var after = await ui.Invoke(() => (vm.LoadStopped, vm.IsLoadingMore, vm.CanLoadRest, vm.Items.Count, vm.LibraryCountText, vm.Items.Select(x => x.Id).Distinct().Count()));
		Assert.Equal((false, false, false, Big, "6,000 movies", Big), after);
	}

	[Fact]
	public async Task SiloAskingForPauseAfterPause_IsWaitedAFewTimes_ThenTheReadStops()
	{
		_fake.List = FakeSiloCatalog.Films(Big);
		var movies = await Movies();
		_pagesAsked = 0;
		_refuses = asked => asked > 1 ? new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(30), code: "rate_limited") : null;
		var reader = new LibraryPageReader(_client, movies);

		Assert.Equal(LibraryPageReader.FirstPageSize, (await reader.ReadFirstAsync())!.Count);
		var size = reader.Size;
		Assert.Null(await reader.ReadNextAsync().WaitAsync(TimeSpan.FromSeconds(30)));
		Assert.True(reader.HasFailed);
		// a first pause waited is no failed try: the page is asked again as large. 1.23.11: from the second pause in a row it is asked
		// half as large each time (a page that is several requests to Silo never came through a server this tight)
		Assert.Equal(Math.Max(LibraryPageReader.MinPageSize, size / 4), reader.Size);
		size = reader.Size;
		lock (_waited)
		{
			Assert.Equal(LibraryPageReader.PausesMost, _waited.Count(x => x > TimeSpan.FromSeconds(10)));
		}

		// and it goes on from the same place once asked to
		_refuses = _ => null;
		Interlocked.Add(ref _now, 60_000);
		Assert.True(reader.Resume());
		Assert.NotNull(await reader.ReadNextAsync());
		Assert.Equal(LibraryPageReader.FirstPageSize + size, reader.Next);
	}

	// the review round: a read that shows nothing until every page is in (a saved filter's page) waits out no pause: it fails as in 1.23.9
	[Fact]
	public async Task AWholeReadForAPageThatShowsNothingMeanwhile_WaitsOutNoPause_AndFailsAsBefore()
	{
		_fake.List = FakeSiloCatalog.Films(Big);
		var movies = await Movies();
		_pagesAsked = 0;
		_refuses = asked => asked == 3 ? new SiloException(SiloFailure.Busy, 429, TimeSpan.FromSeconds(90), code: "rate_limited") : null;
		var reader = new LibraryPageReader(_client, movies) { Pause = (_, _) => Task.CompletedTask };

		Assert.Null(await reader.ReadAllAsync().WaitAsync(TimeSpan.FromSeconds(30)));
		Assert.True(reader.HasFailed);
		lock (_waited)
		{
			Assert.DoesNotContain(_waited, x => x > TimeSpan.FromSeconds(10)); // the 90 s were not waited
		}
	}

	[Fact]
	public async Task AJellyfinServer_WaitsForNoPause_AndFailsAPageAsBefore()
	{
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		var client = new Mock<IJellyfinClient>();
		var asked = 0;
		client.Setup(x => x.GetLibraryItems(movies, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto _, int start, int _, bool _, CancellationToken _) => asked++ == 0
				? new BaseItemDtoQueryResult { Items = [.. Enumerable.Range(0, 100).Select(i => new BaseItemDto { Id = Guid.NewGuid(), Name = $"Film {i}" })], TotalRecordCount = 500 }
				: null);
		var reader = new LibraryPageReader(client.Object, movies) { Pause = (_, _) => Task.CompletedTask };

		Assert.NotNull(await reader.ReadFirstAsync());
		Assert.Null(await reader.ReadNextAsync());
		Assert.True(reader.HasFailed);
		Assert.Equal(1 + LibraryPageReader.Tries, asked);
	}

	// ---- 3: Sort offers only what the cards can be sorted by ------------------------------------------------------------------------

	[Fact]
	public async Task EverySortANativeSiloLibraryOffers_SortsItsRecordedCards()
	{
		// the page recorded from the QA server, through the real mapper: a sort whose key no two cards differ in can't order them
		var movies = await Movies();
		var page = await _client.GetLibraryItems(movies, 0, 50, withTotal: true);
		var cards = page!.Items!.Select(BaseItemViewModel.FromDto).ToList();
		Assert.True(cards.Count >= 3, $"{cards.Count} recorded cards");
		var vm = new LibraryViewModel(_client);

		Assert.DoesNotContain(ItemSortBy.DatePlayed, vm.SortKeys);
		Assert.DoesNotContain(ItemSortBy.PlayCount, vm.SortKeys);
		foreach (var key in vm.SortKeys)
		{
			if (LibraryViewModel.KeyComparer(key, SortOrder.Descending) is not { } comparer)
			{
				continue; // Nixie's own keys (the watchlist's, My rating): not the cards' data
			}

			if (key == ItemSortBy.CriticRating)
			{
				// Silo's cards carry rating_rt_critic for a title that has one (its contract, and the fake server's cards), and its catalog
				// sorts by it; none of the three films recorded from the QA server has one, so the recorded page can't say either way
				continue;
			}

			Assert.True(cards.Zip(cards.Skip(1)).Any(pair => comparer.Compare(pair.First, pair.Second) != 0),
				$"{LibraryBrowse.SortName(key)}: no two of the {cards.Count} recorded cards differ in it");
		}
	}

	[Fact]
	public void AJellyfinServer_KeepsDatePlayedAndPlayCount()
	{
		var vm = new LibraryViewModel(Mock.Of<IJellyfinClient>());
		Assert.Equal(LibraryBrowse.SortKeys, vm.SortKeys);
		Assert.Contains(ItemSortBy.DatePlayed, vm.SortKeys);
		Assert.Contains(ItemSortBy.PlayCount, vm.SortKeys);
		vm.UpdateSortBy(ItemSortBy.PlayCount);
		Assert.Equal("Play count · most played first", vm.SortText);
	}

	[Theory]
	[InlineData(ItemSortBy.DatePlayed)]
	[InlineData(ItemSortBy.PlayCount)]
	public async Task ASortSiloCannotGive_KeptFromBefore_OpensByTitle_AndThePageSaysTheSortInUse(ItemSortBy kept)
	{
		// (a signed-in user keeps a sort; the test Silo client has none, so: a client whose cards lack plays, as SiloClient says of its own)
		Assert.True(((IJellyfinClient)_client).CardsLackPlays);
		Assert.True(new ServerClient(Mock.Of<IJellyfinClient>(), _client) is IJellyfinClient { CardsLackPlays: false }); // a Jellyfin sign-in: as before
		Directory.CreateDirectory(_folder);
		var settings = new LocalSettingsService(new KnownFolders(_folder));
		var user = Guid.NewGuid();
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		BaseItemDto[] films = [.. Enumerable.Range(0, 30).Select(i => new BaseItemDto
		{
			Id = Guid.NewGuid(),
			Name = $"Film {i:D2}",
			Type = BaseItemDto_Type.Movie,
			UserData = new UserItemDataDto { Played = i % 2 == 1, PlayCount = i % 2 }, // as Silo's cards map: watched or not, no more
		})];
		LibrarySorts.Save(settings, null, user, movies.Id!.Value, kept, SortOrder.Descending);

		async Task<LibraryViewModel> Open(bool lacksPlays, bool reloaded = false)
		{
			var client = new Mock<IJellyfinClient>();
			client.SetupGet(x => x.UserId).Returns(user);
			client.SetupGet(x => x.CardsLackPlays).Returns(lacksPlays);
			client.SetupLibrary(films);
			var page = new LibraryViewModel(client.Object, settings) { ReloadedInPlace = () => reloaded };
			await page.OnNavigatedTo(movies);
			return page;
		}

		var vm = await Open(lacksPlays: true);
		Assert.Equal(LoadStatus.Loaded, vm.State.Status);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending, "Title · A to Z", "Title, A to Z, Sort"), (vm.SortBy, vm.Order, vm.SortText, vm.SortButtonName));
		Assert.DoesNotContain(kept, vm.SortKeys);
		Assert.Equal(films.Select(x => x.Name), vm.Items.Select(x => x.Name)); // and the grid is in the order the button says
		// the kept choice is not overwritten: a Jellyfin sign-in still opens in it, sorted by it
		Assert.Equal((kept, SortOrder.Descending), LibrarySorts.Read(settings, null, user, movies.Id!.Value));
		var jellyfin = await Open(lacksPlays: false);
		Assert.Equal((kept, SortOrder.Descending), (jellyfin.SortBy, jellyfin.Order));
		Assert.Contains(kept, jellyfin.SortKeys);

		// Back's or R's place holding it (left on a Jellyfin sign-in, or before 1.23.10): the title order too
		jellyfin.LeftAt(null);
		var back = await Open(lacksPlays: true, reloaded: true);
		Assert.Equal((ItemSortBy.Name, "Title · A to Z"), (back.SortBy, back.SortText));

		// asked for some other way: the title order, never a sort the page can't make
		vm.UpdateSortBy(kept);
		Assert.Equal(ItemSortBy.Name, vm.SortBy);
		Assert.StartsWith("Title · ", vm.SortText, StringComparison.Ordinal);
	}
}

/// <summary>
/// Nixie 1.23.10 (the shipped-feature review of Libraries, its four Minors): a mark for a title with no card, Clear's one pass, R with a
/// Nixie collection picked, and a library's view per server and user.
/// </summary>
public sealed class LibraryMinors12310Tests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-12310-minors-" + Guid.NewGuid().ToString("N"));

	private static readonly BaseItemDto Movies = new() { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	// (each test its own films: a mark changes a film's own data)
	private readonly BaseItemDto[] _films =
	[
		Film("Alpha", ["Comedy"], 1999, played: true),
		Film("Bravo", ["Drama"], 2004),
		Film("Charlie", ["Comedy", "Drama"], 2004, favorite: true),
		Film("Delta", ["Horror"], 2010),
	];

	private static BaseItemDto Film(string name, string[] genres, int year, bool played = false, bool favorite = false) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Movie,
		Genres = [.. genres],
		ProductionYear = year,
		UserData = new UserItemDataDto { Played = played, IsFavorite = favorite },
	};

	public void Dispose() => TestFolder.Delete(_root);

	private LocalSettingsService Start()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	private async Task<LibraryViewModel> Open(ILocalSettingsService? settings, Guid user, bool reloaded = false, string? server = null)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(user);
		client.SetupGet(x => x.BaseUrl).Returns(server!);
		client.SetupLibrary(_films);
		var vm = new LibraryViewModel(client.Object, settings) { ReloadedInPlace = () => reloaded };
		await vm.OnNavigatedTo(Movies);
		return vm;
	}

	private static List<string> Names(LibraryViewModel vm) => [.. vm.Items.Select(x => x.Name)];

	private static async Task Until(Func<bool> so)
	{
		for (var i = 0; i < 500 && !so(); i++)
		{
			await Task.Delay(10);
		}

		Assert.True(so());
	}

	// ---- 4 ----

	[Fact]
	public async Task AMarkForATitleWhoseCardIsNotDrawn_ReachesTheLibrary_AndItsUnwatchedCount()
	{
		var vm = await Open(null, Guid.NewGuid()); // no card is drawn here: only the library hears the mark
		Assert.Equal(3, vm.UnwatchedCount);
		var bravo = vm.Items.Single(x => x.Name == "Bravo");

		ItemUserData.Publish(bravo.Id!.Value, new UserItemDataDto { Played = true });
		await Until(() => vm.UnwatchedCount == 2);
		Assert.True(bravo.UserData!.Played);
		Assert.True(bravo.Dto.UserData!.Played);

		// told again (Back tells a kept page's missed changes once more): counted once
		ItemUserData.Publish(bravo.Id!.Value, new UserItemDataDto { Played = true });
		await Task.Delay(50);
		Assert.Equal(2, vm.UnwatchedCount);

		// a favorite changes no count; unwatched again puts it back; a title of another library changes nothing
		ItemUserData.Publish(bravo.Id!.Value, new UserItemDataDto { Played = true, IsFavorite = true });
		await Until(() => bravo.UserData!.IsFavorite == true);
		Assert.Equal(2, vm.UnwatchedCount);
		ItemUserData.Publish(Guid.NewGuid(), new UserItemDataDto { Played = true });
		ItemUserData.Publish(bravo.Id!.Value, new UserItemDataDto { Played = false });
		await Until(() => vm.UnwatchedCount == 3);

		// under a filter the count is the filter's: a horror film marked while Comedy is on isn't counted, a comedy is
		vm.Filter.Genres.Add("Comedy");
		Assert.Equal(1, vm.UnwatchedCount); // Charlie
		ItemUserData.Publish(vm.Items.Single(x => x.Name == "Charlie").Id!.Value, new UserItemDataDto { Played = true });
		await Until(() => vm.UnwatchedCount == 0);
		vm.ClearFilters();
		Assert.Equal(2, vm.UnwatchedCount); // Bravo and Delta: as a count from every title gives
	}

	// ---- 5 ----

	[Fact]
	public async Task ClearWithNothingOn_GoesOverNoTitle_AndClearingSeveralFilters_OverTheLibraryOnce()
	{
		var user = Guid.NewGuid();
		var settings = Start();
		var vm = await Open(settings, user);
		var changes = 0;
		vm.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(LibraryViewModel.AppliedFilters) ? 1 : 0;

		var counted = vm.TitlesCounted;
		vm.ClearFilters();
		vm.TogglePreset(LibraryPreset.All); // the strip's All, with nothing on
		Assert.Equal(counted, vm.TitlesCounted);
		Assert.Equal(0, changes);

		vm.Filter.Genres.Add("Comedy");
		vm.Filter.Years.Add("2004");
		vm.Filter.Unwatched = true;
		vm.Filter.Favorites = true;
		Assert.Equal(["Charlie"], Names(vm));
		(counted, changes) = (vm.TitlesCounted, 0);
		vm.ClearFilters();
		Assert.Equal(_films.Length, vm.TitlesCounted - counted); // once over the library, not once a filter
		Assert.Equal(1, changes);
		// and it is clear: what the page shows, and what is kept
		Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta"], Names(vm));
		Assert.Empty(vm.AppliedFilters);
		Assert.Equal((0, false, false, 3), (vm.FilterCount, vm.Filter.Unwatched, vm.Filter.Favorites, vm.UnwatchedCount));
		Assert.Null(KeptChoices.Read(Start(), null, user, LibraryFilterKeep.ViewOf(Movies.Id!.Value)));
	}

	// ---- the review round ----

	// a saved filter's page reads its whole library before it shows anything: leaving the page ends the read (it read on for nobody)
	[Fact]
	public async Task LeavingASavedFiltersPage_EndsItsWholeLibraryRead()
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetUserViews()).ReturnsAsync([Movies]);
		var asked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, _, _, _, ct) =>
			{
				asked.TrySetResult(ct);
				await Task.Delay(Timeout.Infinite, ct); // a server that takes its time
				return null;
			});
		var commands = new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<FluentFin.Core.Settings.ISettings>());
		var vm = new CollectionViewModel(client.Object, commands);
		var saved = new FluentFin.Core.SmartCollections.SmartCollection("saved:probe", FluentFin.Core.SmartCollections.SmartCollectionKind.Saved, "Probe", "", false, [])
		{
			Filter = new FluentFin.Core.SmartCollections.SavedFilter(Movies.Id!.Value, "Movies", Unwatched: true),
		};

		var opening = vm.OnNavigatedTo(new NixieCollection(saved));
		var token = await asked.Task.WaitAsync(TimeSpan.FromSeconds(20));
		Assert.False(token.IsCancellationRequested);
		await vm.OnNavigatedFrom();

		Assert.True(token.IsCancellationRequested, "the read went on after the page was left");
		await opening.WaitAsync(TimeSpan.FromSeconds(20));
		Assert.NotEqual(LoadStatus.Failed, vm.State.Status); // left, not failed: no "Couldn't load" waits on a page nobody is on
	}

	// ServerClient passes the three on to the client in use: without it a Silo sign-in read as Jellyfin (both sorts offered, no pause waited)
	[Fact]
	public async Task ServerClient_PassesOn_CardsLackPlays_PauseAsked_AndWaitOutPause()
	{
		var inUse = new Mock<IJellyfinClient>();
		inUse.SetupGet(x => x.CardsLackPlays).Returns(true);
		inUse.SetupGet(x => x.PauseAsked).Returns(TimeSpan.FromSeconds(7));
		using var stop = new CancellationTokenSource();
		IJellyfinClient router = new ServerClient(inUse.Object, Mock.Of<IJellyfinClient>());

		Assert.True(router.CardsLackPlays);
		Assert.Equal(TimeSpan.FromSeconds(7), router.PauseAsked);
		await router.WaitOutPause(stop.Token);
		inUse.Verify(x => x.WaitOutPause(stop.Token), Times.Once);
	}

	// ---- 6 ----

	[Fact]
	public async Task RWithANixieCollectionPicked_DoesNotLeaveItsUnwatchedOn_NorSaveIt()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user);
		var made = LibraryPreset.ForCollection("nixie:test:comedies", "Comedies", new HashSet<Guid> { _films[0].Id!.Value, _films[2].Id!.Value });
		var collection = made with { Filter = made.Filter with { Unwatched = true } };
		vm.TogglePreset(collection);
		Assert.True(vm.Filter.Unwatched);
		Assert.Equal(["Charlie"], Names(vm));

		// R: the place as it is left, then the library read again by a new page
		vm.LeftAt(null);
		var again = await Open(Start(), user, reloaded: true);
		Assert.Equal((false, null), (again.Filter.Unwatched, again.Filter.Preset));
		Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta"], Names(again));
		Assert.Empty(again.AppliedFilters);
		again.Filter.Genres.Add("Comedy"); // a filter change saves the filters: no Unwatched among them
		Assert.Equal((false, 1), (LibraryFilterKeep.Read(Start(), null, user, Movies.Id!.Value)!.Unwatched, LibraryFilterKeep.Read(Start(), null, user, Movies.Id!.Value)!.Genres.Count));

		// Back to the page as it was kept (the same page): the collection is still picked, with the Unwatched it turned on
		vm.LeftAt(null);
		await vm.Returned(Movies, stale: false);
		Assert.True(vm.Filter.Unwatched);
		Assert.NotNull(vm.Filter.Preset);
		Assert.Equal(["Charlie"], Names(vm));

		// the person's own Unwatched still comes back after R
		var own = await Open(Start(), Guid.NewGuid());
		own.Filter.Unwatched = true;
		own.LeftAt(null);
		var ownAgain = await Open(Start(), own.JellyfinClient.UserId, reloaded: true);
		Assert.True(ownAgain.Filter.Unwatched);
	}

	// ---- 7 ----

	[Fact]
	public async Task TheSameLibraryId_UnderTwoServersAndTwoUsers_KeepsFourViews_AndAForgottenServerLosesItsOwn()
	{
		const string One = "https://one.example";
		const string Two = "https://two.example";
		var (alice, bob) = (Guid.NewGuid(), Guid.NewGuid());
		(string Server, Guid User, LibraryDensity Density, LibraryLayout Layout)[] views =
		[
			(One, alice, LibraryDensity.Small, LibraryLayout.List),
			(One, bob, LibraryDensity.Large, LibraryLayout.Grid),
			(Two, alice, LibraryDensity.Small, LibraryLayout.Grid),
		];
		foreach (var (server, user, density, layout) in views)
		{
			var vm = await Open(Start(), user, server: server);
			Assert.Equal((LibraryDensity.Medium, LibraryLayout.Grid), (vm.Density, vm.Layout)); // nobody else's view
			vm.SetDensity(density);
			vm.SetLayout(layout);
		}

		// after a restart each opens in its own; the fourth (never set) in the default
		foreach (var (server, user, density, layout) in views)
		{
			var vm = await Open(Start(), user, server: server);
			Assert.Equal((density, layout), (vm.Density, vm.Layout));
		}

		var fourth = await Open(Start(), bob, server: Two);
		Assert.Equal((LibraryDensity.Medium, LibraryLayout.Grid), (fourth.Density, fourth.Layout));

		KeptChoices.ForgetServer(Start(), One);
		Assert.Equal((LibraryDensity.Medium, LibraryLayout.Grid), ((await Open(Start(), alice, server: One)).Density, (await Open(Start(), alice, server: One)).Layout));
		var kept = await Open(Start(), alice, server: Two);
		Assert.Equal((LibraryDensity.Small, LibraryLayout.Grid), (kept.Density, kept.Layout));
	}

	[Fact]
	public async Task AViewKeptBefore1_23_10_IsStillRead_UntilItsUserPicksOneHere()
	{
		var settings = Start();
		LibraryViews.Save(settings, Movies.Id, new LibraryView(LibraryDensity.Large, LibraryLayout.List, LibraryArt.Posters)); // as 1.23.9 kept it
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, server: "https://one.example");
		Assert.Equal((LibraryDensity.Large, LibraryLayout.List, LibraryArt.Posters), (vm.Density, vm.Layout, vm.Art));

		vm.SetLayout(LibraryLayout.Grid);
		var again = await Open(Start(), user, server: "https://one.example");
		Assert.Equal((LibraryDensity.Large, LibraryLayout.Grid), (again.Density, again.Layout));
		// another server's user still reads the one kept before
		var other = await Open(Start(), Guid.NewGuid(), server: "https://two.example");
		Assert.Equal(LibraryLayout.List, other.Layout);
	}
}
