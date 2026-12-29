using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Tests that set <see cref="Watchlists.App"/> (a static): run alone, never beside another class.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WatchlistsSerial
{
	public const string Name = "Watchlists (static App)";
}

/// <summary>
/// Nixie 1.12 (Silo extras, B6): the watchlist on Silo's own API (SiloClient.Watchlist.cs), its marks (<see cref="SiloWatchlistMarks"/>), the menu,
/// the card's name, Home's row, the library's filter and sort, Discover's titles the library doesn't have, and none of it on a Jellyfin server.
/// Silo's answers are shaped as the OpenAPI's (WatchlistCollection, WatchlistTitleCollection, WatchlistTitleEntry); S1's session and S2's mappers
/// are stood in for by <see cref="FakeHomeSession"/>.
/// </summary>
[Collection(WatchlistsSerial.Name)]
public sealed class SiloWatchlistTests : IDisposable
{
	static SiloWatchlistTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly FakeHomeSession _silo = new();
	private readonly SiloWatchlistMarks _marks = new();
	private readonly SiloClient _client;
	private readonly List<IReadOnlyCollection<Guid>> _changes = [];
	private readonly IDisposable _listening;

	public SiloWatchlistTests()
	{
		_client = new SiloClient(new CoreListLogger<SiloClient>())
		{
			HomeSessionForTests = _silo, WatchlistMarksForTests = _marks, ProfileLimitsForTests = _ => Task.FromResult<SiloProfileLimits?>(SiloProfileLimits.None),
		};
		_listening = Watchlists.Changed.Subscribe(x => { lock (_changes) { _changes.Add(x); } });
	}

	public void Dispose()
	{
		_listening.Dispose();
		Watchlists.App = null;
	}

	private static Guid ItemId(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	private static Dictionary<string, object?> Card(string contentId, string title, string type = "movie", bool listed = true) => new()
	{
		["content_id"] = contentId, ["play_content_id"] = contentId, ["type"] = type, ["title"] = title, ["genres"] = Array.Empty<string>(),
		["user_state"] = new Dictionary<string, object?> { ["played"] = false, ["is_favorite"] = false, ["in_watchlist"] = listed, ["not_interested"] = false },
	};

	private static string Page(string? next, params Dictionary<string, object?>[] cards) => JsonSerializer.Serialize(new Dictionary<string, object?>
	{
		["items"] = cards,
		["page"] = next is null ? new Dictionary<string, object?> { ["has_more"] = false } : new Dictionary<string, object?> { ["has_more"] = true, ["next_cursor"] = next },
	});

	private const string ListPath = "/api/v2/watchlist?limit=100&image_size=medium&backdrop_width=1920";

	private void TheList(params Dictionary<string, object?>[] cards) => _silo.Answer = (method, path, _) =>
		method == HttpMethod.Get && path == ListPath ? new(200, Page(null, cards)) : new(204);

	private static BaseItemDto Movie(string contentId, string name = "Heat", BaseItemDto_Type type = BaseItemDto_Type.Movie) =>
		new() { Id = ItemId(contentId), Name = name, Type = type };

	// ---- the list ----

	[Fact]
	public async Task TheList_IsReadInPages_NewestFirst_AndEachTitleIsMarkedInThatOrder()
	{
		_silo.Answer = (method, path, _) => path switch
		{
			ListPath => new(200, Page("c-2", Card("movie-tmdb-1", "Newest"), Card("series-tmdb-2", "Middle", "series"))),
			ListPath + "&cursor=c-2" => new(200, Page(null, Card("movie-tmdb-3", "Oldest"))),
			_ => new(404),
		};

		var items = await _client.ReadAsync();

		Assert.Equal(["Newest", "Middle", "Oldest"], items!.Select(x => x.Name));
		Assert.Equal([$"GET {ListPath}", $"GET {ListPath}&cursor=c-2"], _silo.Paths);
		Assert.All(items!, x => Assert.True(_client.OnWatchlist(x.Id)));
		var places = items!.Select(x => _client.AddedOrder(x.Id!.Value)!.Value).ToList();
		Assert.True(places[0] > places[1] && places[1] > places[2], "newest larger");
		Assert.Equal(1, _silo.SavedTimes); // the session's saved state kept after a read, as Home's
	}

	[Fact]
	public async Task TwoAsksTogether_ShareOneRead_ItIsKept_AndAWriteAsksAgain()
	{
		TheList(Card("movie-tmdb-1", "Heat"));

		var first = _client.ReadAsync();
		var second = _client.ReadAsync();
		await Task.WhenAll(first, second);
		await _client.ReadAsync();
		Assert.Single(_silo.Paths); // one read for Home's row and the library's sort

		Assert.True(await _client.SetAsync(Movie("movie-tmdb-1"), false));
		await _client.ReadAsync();
		Assert.Equal([$"GET {ListPath}", "DELETE /api/v2/watchlist/movie-tmdb-1", $"GET {ListPath}"], _silo.Paths);
	}

	// the 1.12 review (Minor): the list kept in memory ten minutes; Home's row reads only the pages its newest need; R and a write ask again
	private static Dictionary<string, object?>[] Cards(int from, int count) => [.. Enumerable.Range(from, count).Select(i => Card($"movie-tmdb-{i}", $"Film {i}"))];

	private void ThreePages() => _silo.Answer = (method, path, _) => (method.Method, path) switch
	{
		("GET", ListPath) => new(200, Page("c-2", Cards(1, 100))),
		("GET", ListPath + "&cursor=c-2") => new(200, Page("c-3", Cards(101, 100))),
		("GET", ListPath + "&cursor=c-3") => new(200, Page(null, Cards(201, 50))),
		("GET", _) => new(404),
		_ => new(204),
	};

	private int ListReads => _silo.Paths.Count(x => x.StartsWith($"GET {ListPath}", StringComparison.Ordinal));

	[Fact]
	public async Task HomesRow_ReadsOnlyThePagesItNeeds_AndAWholeReadKept_AnswersIt()
	{
		ThreePages();

		var newest = await _client.ReadNewestAsync(HomeViewModel.WatchlistRowLength);

		Assert.Equal([$"GET {ListPath}"], _silo.Paths); // one page of three: Silo lists the newest entry first
		Assert.False(newest!.Whole);
		Assert.Equal(100, newest.Items.Count);
		Assert.Equal("Film 1", newest.Items[0].Name);
		await _client.ReadNewestAsync(HomeViewModel.WatchlistRowLength);
		Assert.Equal(1, ListReads); // kept

		var all = await _client.ReadAsync(); // the library's sort: the whole list
		Assert.Equal(250, all!.Count);
		Assert.Equal(4, ListReads);

		Assert.True((await _client.ReadNewestAsync(HomeViewModel.WatchlistRowLength))!.Whole); // the whole read kept answers the row
		Assert.Equal(4, ListReads);
	}

	[Fact]
	public async Task TheList_IsKeptTenMinutes_AndR_OrAWrite_ReadsItAgain()
	{
		var time = new SiloRecsReadTests.ManualTime(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
		_client.HomeTime = time;
		TheList(Card("movie-tmdb-1", "Heat"));
		Watchlists.App = _client;

		await _client.ReadAsync();
		time.Now += TimeSpan.FromMinutes(9);
		await _client.ReadAsync();
		await _client.ReadNewestAsync(40);
		Assert.Equal(1, ListReads); // within ten minutes: none asked again

		time.Now += TimeSpan.FromMinutes(2);
		await _client.ReadAsync();
		Assert.Equal(2, ListReads); // past them: asked again

		Watchlists.MarkStale(); // R
		await _client.ReadNewestAsync(40);
		Assert.Equal(3, ListReads);

		Assert.True(await _client.SetAsync(Movie("movie-tmdb-2", "Ronin"), true)); // an add of the user's own
		await _client.ReadNewestAsync(40);
		Assert.Equal(4, ListReads);
	}

	// 1.23.9 (the shipped-feature review's 6): a title taken off while a read of the list was on its way stays off: the read, which still
	// names it, doesn't bring its mark back nor list it (it is read again)
	[Fact]
	public async Task ATitleTakenOff_WhileTheListWasBeingRead_StaysOff_AndIsNotListed()
	{
		var listReads = 0;
		_silo.Answer = (method, path, _) => (method.Method, path) switch
		{
			// the first answer left Silo before the removal reached it
			("GET", ListPath) => new(200, listReads++ == 0 ? Page(null, Card("movie-tmdb-1", "Heat"), Card("movie-tmdb-2", "Ronin")) : Page(null, Card("movie-tmdb-2", "Ronin"))),
			_ => new(204),
		};
		_marks.Seen(ItemId("movie-tmdb-1"), true);
		var slow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_silo.Hold = slow.Task;
		var read = _client.ReadNewestAsync(HomeViewModel.WatchlistRowLength); // Home's row, slow
		_silo.Hold = null;

		Assert.True(await _client.SetAsync(Movie("movie-tmdb-1"), false)); // taken off meanwhile
		Assert.False(_client.OnWatchlist(ItemId("movie-tmdb-1")));
		slow.SetResult();
		var part = await read;

		Assert.False(_client.OnWatchlist(ItemId("movie-tmdb-1"))); // it came back
		Assert.Equal(["Ronin"], part!.Items.Select(x => x.Name));
		Assert.Equal(2, ListReads);
	}

	private const int ReadsAgain = 2; // SiloClient.WatchlistReadsAgain

	// a list that keeps changing is not read for ever: what was read is shown without the titles known to be off, and isn't kept
	[Fact]
	public async Task AListThatKeepsChanging_IsReadAFewTimes_ThenShownWithoutWhatIsOff_AndNotKept()
	{
		var listReads = 0;
		_silo.Answer = (method, path, _) =>
		{
			if (method == HttpMethod.Get && path == ListPath)
			{
				if (listReads++ <= ReadsAgain)
				{
					_client.WatchlistHeard(ItemId("movie-tmdb-1"), false); // a live update during each read
				}

				return new(200, Page(null, Card("movie-tmdb-1", "Heat"), Card("movie-tmdb-2", "Ronin")));
			}

			return new(204);
		};

		var part = await _client.ReadNewestAsync(HomeViewModel.WatchlistRowLength);

		Assert.Equal(1 + ReadsAgain, ListReads);
		Assert.Equal(["Ronin"], part!.Items.Select(x => x.Name));
		Assert.False(_client.OnWatchlist(ItemId("movie-tmdb-1")));
		await _client.ReadNewestAsync(HomeViewModel.WatchlistRowLength);
		Assert.Equal(2 + ReadsAgain, ListReads); // not kept: asked again
	}

	// 1.23.9 (the shipped-feature review's 9): a read whose later page failed is shown, and isn't kept as the list for ten minutes
	[Fact]
	public async Task AListWhoseLaterPageFailed_IsShown_ButNotKept()
	{
		var fails = true;
		_silo.Answer = (method, path, _) => (method.Method, path) switch
		{
			("GET", ListPath) => new(200, Page("c-2", Cards(1, 100))),
			("GET", ListPath + "&cursor=c-2") => fails ? new(500, """{"status":500}""") : new(200, Page(null, Cards(101, 50))),
			_ => new(404),
		};

		var part = await _client.ReadAsync(); // the library's sort: the whole list asked for
		Assert.Equal(100, part!.Count); // what was read is shown

		fails = false;
		Assert.Equal(150, (await _client.ReadAsync())!.Count); // the kept 100 answered as the whole list for ten minutes
		Assert.Equal(4, ListReads);
		await _client.ReadAsync();
		Assert.Equal(4, ListReads); // a whole read is kept, as before
	}

	[Fact]
	public async Task AFailedRead_IsNull_MarksNothing_AndIsAskedAgain()
	{
		_silo.Answer = (_, _, _) => new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""");

		Assert.Null(await _client.ReadAsync());
		Assert.Null(await _client.ReadAsync());
		Assert.Equal(2, _silo.Paths.Count);
		Assert.Equal(0, _marks.Count);
	}

	[Fact]
	public async Task NoNativeSession_NothingIsAsked_AndThereIsNoWatchlist()
	{
		var signedOut = new SiloClient(new CoreListLogger<SiloClient>());

		Assert.Null(await signedOut.ReadAsync());
		Assert.Null(await signedOut.ReadTitlesAsync());
		Assert.Null(Watchlists.Of(signedOut)); // nothing offered
		Assert.Same(_client, Watchlists.Of(_client));
		Assert.Null(Watchlists.Of(new Mock<IJellyfinClient>().Object)); // a Jellyfin server has none
		Assert.Null(Watchlists.Of(null));
	}

	[Fact]
	public async Task TheTitlesTheLibraryLacks_AreReadByTmdbId_AndAnEntryWithoutAKindOrIdIsLeftOut()
	{
		var request = new { requestable = true, following = true, requested_by_viewer = false };
		var idle = new { requestable = true, following = false, requested_by_viewer = false };
		_silo.Answer = (_, path, _) => path == "/api/v2/watchlist/titles?limit=100"
			? new(200, JsonSerializer.Serialize(new
			{
				items = new object[]
				{
					new { media_type = "movie", tmdb_id = 949, title = "Heat", year = 1995, added_at = "2026-12-04T10:00:00Z", status = "active", request },
					new { media_type = "series", tmdb_id = 1399, title = "A Show", added_at = "2026-12-03T10:00:00Z", status = "needs_review", request = idle },
					new { media_type = "person", tmdb_id = 5, title = "Not a title", added_at = "2026-12-03T10:00:00Z", status = "active", request = idle },
					new { media_type = "movie", tmdb_id = 0, title = "No id", added_at = "2026-12-03T10:00:00Z", status = "active", request = idle },
				},
				page = new { has_more = false },
			}))
			: new(404);

		var titles = await _client.ReadTitlesAsync();

		Assert.Equal(2, titles!.Count);
		Assert.Equal((ListedKind.Movie, 949L, "Heat", (int?)1995, true), (titles[0].Kind, titles[0].TmdbId, titles[0].Title, titles[0].Year, titles[0].Following));
		Assert.Equal((ListedKind.Series, 1399L, (int?)null, "needs_review"), (titles[1].Kind, titles[1].TmdbId, titles[1].Year, titles[1].Status));
	}

	// ---- writes ----

	[Fact]
	public async Task AFilmOrShow_GoesOnAndOff_ByItsContentId_AndItsMarkFollows()
	{
		TheList();
		var heat = Movie("movie-tmdb-949");

		Assert.True(await _client.SetAsync(heat, true));
		Assert.True(_client.OnWatchlist(heat.Id));
		Assert.Contains(_changes, x => x.Contains(heat.Id!.Value));
		Assert.True(await _client.SetAsync(heat, false));
		Assert.False(_client.OnWatchlist(heat.Id));
		Assert.Equal(["PUT /api/v2/watchlist/movie-tmdb-949", "DELETE /api/v2/watchlist/movie-tmdb-949"], _silo.Paths);
		Assert.Null(_client.AddedOrder(heat.Id!.Value));

		// an episode isn't offered, and isn't sent
		Assert.False(await _client.SetAsync(Movie("episode-tmdb-1-1-1", type: BaseItemDto_Type.Episode), true));
		Assert.Equal(2, _silo.Paths.Count);
	}

	[Fact]
	public async Task AWriteSiloRefused_IsFalse_AndTheMarkStaysAsItWas()
	{
		_silo.Answer = (_, _, _) => new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""");
		var heat = Movie("movie-tmdb-949");

		Assert.False(await _client.SetAsync(heat, true));
		Assert.Null(_client.OnWatchlist(heat.Id));
		Assert.Empty(_changes);
	}

	[Fact]
	public async Task ATitleByTmdbId_IsSentOnce_AndOneTheLibraryHas_IsMarkedOnIt()
	{
		var entry = new { media_type = "movie", tmdb_id = 949, added_at = "2026-12-04T10:00:00Z", request = new { requestable = true, following = true, requested_by_viewer = true } };
		_silo.Answer = (_, path, _) => path == "/api/v2/watchlist/titles/movie/949" ? new(200, JsonSerializer.Serialize(entry)) : new(204);

		var outside = await _client.SetTitleAsync(ListedKind.Movie, 949, true);
		Assert.Equal((ListedKind.Movie, 949L, (Guid?)null, true), (outside!.Kind, outside.TmdbId, outside.InLibrary, outside.Following));

		var inLibrary = new { media_type = "movie", tmdb_id = 949, added_at = "2026-12-04T10:00:00Z", item_id = "movie-tmdb-949", request = new { requestable = false, following = false, requested_by_viewer = false } };
		_silo.Answer = (_, _, _) => new(200, JsonSerializer.Serialize(inLibrary));
		var had = await _client.SetTitleAsync(ListedKind.Movie, 949, true);
		Assert.Equal(ItemId("movie-tmdb-949"), had!.InLibrary);
		Assert.True(_client.OnWatchlist(ItemId("movie-tmdb-949")));

		Assert.NotNull(await _client.SetTitleAsync(ListedKind.Series, 1399, false));
		Assert.Equal(["PUT /api/v2/watchlist/titles/movie/949", "PUT /api/v2/watchlist/titles/movie/949", "DELETE /api/v2/watchlist/titles/series/1399"], _silo.Paths);
	}

	[Fact]
	public async Task ATitleByTmdbId_IsNeverAskedAgain_AfterAShortPause()
	{
		// Silo: "automatic retries are unsafe" (an add may request the title): a 429 with a short Retry-After fails it, sent once
		_silo.Answer = (_, _, _) => new(429, "{}", TimeSpan.FromSeconds(1));

		Assert.Null(await _client.SetTitleAsync(ListedKind.Movie, 949, true));
		Assert.Single(_silo.Paths);

		// a film of the library may be (Silo: adding one already there changes nothing)
		_silo.Sent.Clear();
		var asked = 0;
		_silo.Answer = (_, _, _) => ++asked == 1 ? new(429, "{}", TimeSpan.FromSeconds(1)) : new(204);
		Assert.True(await _client.SetAsync(Movie("movie-tmdb-603"), true));
		Assert.Equal(2, _silo.Paths.Count);
	}

	// ---- the marks ----

	[Fact]
	public void TheMarks_SayAChange_OnlyWhenWhatACardShowsChanges()
	{
		var a = Guid.NewGuid();
		_marks.Seen(a, false); // a first "not on it": nothing shown changes
		Assert.Empty(_changes);
		_marks.Seen(a, true);
		_marks.Seen(a, true);
		Assert.Single(_changes);
		_marks.Seen(a, false);
		Assert.Equal(2, _changes.Count);
	}

	[Fact]
	public void TheWholeList_PlacesItsTitles_AndOneItLeftOut_LosesItsPlace_ButKeepsItsMark()
	{
		var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
		_marks.Wrote(c, true); // a show watched to the end: Silo's list leaves it out, but it's still on the watchlist

		_marks.Read([b, a], whole: true);

		Assert.True(_marks.OrderOf(b) > _marks.OrderOf(a));
		Assert.Null(_marks.OrderOf(c));
		Assert.True(_marks.Of(c));

		_marks.Read([a], whole: false); // a first page only: nothing else loses its place
		Assert.NotNull(_marks.OrderOf(b));
	}

	// ---- the menu and the card ----

	[Fact]
	public void TheMenu_OffersTheWatchlist_OnAFilmOrShow_OnSiloOnly_AndSaysWhatItWillDo()
	{
		var heat = Movie("movie-tmdb-949");
		var episode = Movie("episode-tmdb-1-1-1", "Pilot", BaseItemDto_Type.Episode);

		Assert.Null(Watchlists.MenuState(heat)); // no app client: nothing offered
		Watchlists.App = new Mock<IJellyfinClient>().Object;
		Assert.Null(Watchlists.MenuState(heat)); // Jellyfin
		Watchlists.App = _client;
		Assert.False(Watchlists.MenuState(heat));
		Assert.Null(Watchlists.MenuState(episode));
		_marks.Seen(heat.Id!.Value, true);
		Assert.True(Watchlists.MenuState(heat));

		static List<ItemMenuCommand> Commands(BaseItemDto dto, bool? on) =>
			[.. ItemMenu.For(dto, null, includePlay: false, canEditSegments: false, onWatchlist: on).SelectMany(x => x).Select(x => x.Command)];

		Assert.Contains(ItemMenuCommand.AddToWatchlist, Commands(heat, false));
		Assert.DoesNotContain(ItemMenuCommand.RemoveFromWatchlist, Commands(heat, false));
		Assert.Contains(ItemMenuCommand.RemoveFromWatchlist, Commands(heat, true));
		Assert.DoesNotContain(ItemMenuCommand.AddToWatchlist, Commands(heat, null));
		Assert.DoesNotContain(ItemMenuCommand.RemoveFromWatchlist, Commands(heat, null));
		Assert.DoesNotContain(ItemMenuCommand.AddToWatchlist, Commands(episode, false));
		Assert.Equal("Add to watchlist", ItemMenu.For(heat, null, false, false, onWatchlist: false).SelectMany(x => x).Single(x => x.Command == ItemMenuCommand.AddToWatchlist).Text);
	}

	[Fact]
	public void ACardsName_SaysItsMark_OnlyWhileItIsOnTheWatchlist()
	{
		var heat = BaseItemViewModel.FromDto(new BaseItemDto { Id = ItemId("movie-tmdb-949"), Name = "Heat", Type = BaseItemDto_Type.Movie, ProductionYear = 1995 });
		Watchlists.App = _client;
		Assert.Equal("Heat, 1995", ItemLabels.CardName(heat));
		_marks.Seen(heat.Dto.Id!.Value, true);
		Assert.Equal("Heat, 1995, on your watchlist", ItemLabels.CardName(heat));
		Watchlists.App = new Mock<IJellyfinClient>().Object;
		Assert.Equal("Heat, 1995", ItemLabels.CardName(heat)); // another sign-in's marks never show
	}

	[Fact]
	public async Task TheMenusAdd_SaysSoWithAnUndo_AndARefusalSaysWhy()
	{
		TheList();
		var heat = Movie("movie-tmdb-949");
		UndoOffer? offered = null;
		string? refused = null;
		EventHandler<UndoOffer> undo = (_, x) => offered = x;
		EventHandler<string> no = (_, x) => refused = x;
		ItemUserData.UndoOffered += undo;
		ItemUserData.Refused += no;
		try
		{
			Assert.True(await WatchlistActions.SetAsync(_client, heat, true));
			Assert.Equal("Added Heat to your watchlist.", offered!.Message);
			Assert.True(await offered.Undo());
			Assert.False(_client.OnWatchlist(heat.Id));
			Assert.Equal("DELETE /api/v2/watchlist/movie-tmdb-949", _silo.Paths[^1]);

			_silo.Answer = (_, _, _) => new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""");
			Assert.False(await WatchlistActions.SetAsync(_client, heat, true));
			Assert.StartsWith("Couldn't add Heat to your watchlist", refused);
			Assert.DoesNotContain("Jellyfin", refused);

			refused = null;
			Assert.False(await WatchlistActions.SetAsync(null, heat, true)); // signed out since the menu opened
			Assert.StartsWith("Couldn't add Heat to your watchlist", refused);
		}
		finally
		{
			ItemUserData.UndoOffered -= undo;
			ItemUserData.Refused -= no;
		}
	}

	// ---- Discover's titles the library doesn't have ----

	[Fact]
	public async Task AnOutsideTitlesButton_AddsIt_ItsUndoPutsTheButtonBack_AndARefusalLeavesItAsItWas()
	{
		var entry = new { media_type = "movie", tmdb_id = 9500007, added_at = "2026-12-04T10:00:00Z", request = new { requestable = true, following = false, requested_by_viewer = false } };
		_silo.Answer = (method, path, _) => path == StatusPath ? new(200, Status()) : method == HttpMethod.Put ? new(200, JsonSerializer.Serialize(entry)) : new(204);
		Watchlists.App = _client;
		UndoOffer? offered = null;
		EventHandler<UndoOffer> undo = (_, x) => offered = x;
		ItemUserData.UndoOffered += undo;
		try
		{
			var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008);
			Assert.Equal(("Elsewhere 7 (2008) · Film", "Add to watchlist", "Add Elsewhere 7 to your watchlist"), (title.Text, title.ButtonText, title.ButtonName));

			await title.ToggleCommand.ExecuteAsync(null);
			Assert.True(title.OnWatchlist);
			Assert.Equal(("On your watchlist", "Remove Elsewhere 7 from your watchlist"), (title.ButtonText, title.ButtonName));
			Assert.Equal("Added Elsewhere 7 to your watchlist. It shows on Home when it's on this server.", offered!.Message);
			Assert.Equal("PUT /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);

			Assert.True(await offered.Undo());
			Assert.False(title.OnWatchlist);
			Assert.Equal("DELETE /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
			Assert.Equal("Undone.", offered.AfterUndo(true)); // it requested nothing

			_silo.Answer = (_, _, _) => new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""");
			await title.ToggleCommand.ExecuteAsync(null);
			Assert.False(title.OnWatchlist);
			Assert.False(title.Busy);
		}
		finally
		{
			ItemUserData.UndoOffered -= undo;
		}
	}

	// the QA server's answer with requests off on it (live, 2026-12-04): FeatureStatus says so, and every /watchlist/titles operation is a 409
	private const string Disabled = """{"type":"https://siloserver.org/docs/api/v2/problems/capability_disabled","status":409}""";

	[Fact]
	public async Task TheServersRulesForTitlesItLacks_AreReadOnce_ARefusedAdd_AsksAgain_AndAFailedRead_IsNull()
	{
		var status = """{"requests_enabled":false,"watchlist_titles_supported":false,"watchlist_requests":false,"state":"disabled","allowed":true}""";
		_silo.Answer = (_, path, _) => path == "/api/v2/requests/status" ? new(200, status)
			: path.StartsWith("/api/v2/watchlist/titles", StringComparison.Ordinal) ? new(409, Disabled) : new(404);

		Assert.Equal(new WatchlistTitleRules(false, false), await _client.TitleRulesAsync());
		Assert.Equal(new WatchlistTitleRules(false, false), await _client.TitleRulesAsync());
		Assert.Single(_silo.Paths); // kept

		Assert.Null(await _client.SetTitleAsync(ListedKind.Movie, 9500007, true)); // refused: the rules are asked again
		status = """{"watchlist_titles_supported":true,"watchlist_requests":true}""";
		Assert.Equal(new WatchlistTitleRules(true, true), await _client.TitleRulesAsync());
		Assert.Equal(["GET /api/v2/requests/status", "PUT /api/v2/watchlist/titles/movie/9500007", "GET /api/v2/requests/status"], _silo.Paths);

		var failing = new FakeHomeSession { Answer = (_, _, _) => new(500, """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""") };
		var other = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = failing, WatchlistMarksForTests = new() };
		Assert.Null(await other.TitleRulesAsync());
		Assert.Null(await other.TitleRulesAsync());
		Assert.Equal(2, failing.Paths.Count); // a failed read isn't kept
		Assert.Null(await new SiloClient(new CoreListLogger<SiloClient>()).TitleRulesAsync()); // signed out: nothing asked
	}

	[Fact]
	public async Task OutsideTitles_ShowOnlyWhereTheServerKeepsThem_AndTheirButtonsSay_WhenAnAddRequestsIt()
	{
		var client = new Mock<IJellyfinClient>().Object;
		ListedTitle[] titles = [new(1, ListedKind.Movie, "9500007", null, null, "Elsewhere 7", 2008), new(2, ListedKind.Series, "9500008", null, null, "Elsewhere 8", 2009)];
		var list = new Mock<IWatchlist>();
		list.Setup(x => x.ReadTitlesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<WatchlistTitle> { new(ListedKind.Series, 9500008, "Elsewhere 8", 2009, DateTimeOffset.UnixEpoch) });

		list.Setup(x => x.TitleRulesAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistTitleRules(false, false));
		Assert.Null(await CollectionViewModel.OutsideTitlesOf(client, list.Object, titles)); // requests off there: every add would be refused
		list.Setup(x => x.TitleRulesAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((WatchlistTitleRules?)null);
		Assert.Null(await CollectionViewModel.OutsideTitlesOf(client, list.Object, titles)); // not known: nothing offered
		list.Verify(x => x.ReadTitlesAsync(It.IsAny<CancellationToken>()), Times.Never);

		list.Setup(x => x.TitleRulesAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistTitleRules(true, false));
		var shown = (await CollectionViewModel.OutsideTitlesOf(client, list.Object, titles))!.Value;
		Assert.Equal(WatchlistWords.OutsideWhy, shown.Why);
		Assert.Equal([("Add to watchlist", "Add Elsewhere 7 to your watchlist"), ("On your watchlist", "Remove Elsewhere 8 from your watchlist")],
			shown.Titles.Select(x => (x.ButtonText, x.ButtonName)));

		list.Setup(x => x.TitleRulesAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistTitleRules(true, true));
		shown = (await CollectionViewModel.OutsideTitlesOf(client, list.Object, titles))!.Value;
		Assert.Equal(WatchlistWords.OutsideWhyRequests, shown.Why);
		Assert.Equal(("Add and request", "Add Elsewhere 7 to your watchlist and request it"), (shown.Titles[0].ButtonText, shown.Titles[0].ButtonName));
	}

	[Fact]
	public async Task AnOutsideAdd_TheServerAlsoRequested_SaysSo()
	{
		var entry = new { media_type = "movie", tmdb_id = 9500007, added_at = "2026-12-04T10:00:00Z", request = new { requestable = false, following = false, requested_by_viewer = true, state = "pending" } };
		_silo.Answer = (method, _, _) => method == HttpMethod.Put ? new(200, JsonSerializer.Serialize(entry)) : new(204);
		UndoOffer? offered = null;
		EventHandler<UndoOffer> undo = (_, x) => offered = x;
		ItemUserData.UndoOffered += undo;
		try
		{
			Assert.True((await WatchlistActions.SetTitleAsync(_client, ListedKind.Movie, 9500007, "Elsewhere 7", true))!.Following);
			Assert.Equal("Added Elsewhere 7 to your watchlist and requested it. It shows on Home when it's on this server.", offered!.Message);
		}
		finally
		{
			ItemUserData.UndoOffered -= undo;
		}
	}

	// ---- the review of B6 ----

	private const string StatusPath = "/api/v2/requests/status";

	private const string TitlesPath = "/api/v2/watchlist/titles?limit=100";

	private const string Internal = """{"type":"https://siloserver.org/docs/api/v2/problems/internal","status":500}""";

	private static string Status(bool kept = true, bool requests = false) =>
		JsonSerializer.Serialize(new { requests_enabled = kept, watchlist_titles_supported = kept, watchlist_requests = requests, state = kept ? "available" : "disabled", allowed = true });

	// a WatchlistTitleEntry (an add's answer) or WatchlistTitle, the profile's own request in the given state (null: none of its own)
	private static object Entry(long tmdb, string? state, string title = "Elsewhere 7") => new
	{
		media_type = "movie", tmdb_id = tmdb, title, added_at = "2026-12-04T10:00:00Z", status = "active",
		request = state is null
			? (object)new { requestable = true, following = false, requested_by_viewer = false }
			: new { requestable = false, following = true, requested_by_viewer = true, request_id = "req-1", state },
	};

	private static string TitlesOf(params object[] entries) => JsonSerializer.Serialize(new { items = entries, page = new { has_more = false } });

	private sealed class Notices : IDisposable
	{
		public readonly List<UndoOffer> Offers = [];
		public readonly List<string> Said = [];
		private readonly Lock _lock = new();
		private readonly EventHandler<UndoOffer> _undo;
		private readonly EventHandler<string> _say;

		public Notices()
		{
			_undo = (_, x) => { lock (_lock) { Offers.Add(x); } };
			_say = (_, x) => { lock (_lock) { Said.Add(x); } };
			ItemUserData.UndoOffered += _undo;
			ItemUserData.Refused += _say;
		}

		public void Dispose()
		{
			ItemUserData.UndoOffered -= _undo;
			ItemUserData.Refused -= _say;
		}
	}

	[Fact]
	public async Task RemovingAnOutsideTitle_SaysWhatBecomesOfItsRequest_BeforeAndAfter_AndOffersNoUndo()
	{
		_silo.Answer = (_, path, _) => path == TitlesPath ? new(200, TitlesOf(Entry(9500007, "pending"))) : new(204);
		Watchlists.App = _client;
		using var notices = new Notices();

		var pending = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { OnWatchlist = true, Request = WatchlistRequest.Pending };
		Assert.Equal("Remove Elsewhere 7 from your watchlist and withdraw its request", pending.ButtonName); // before
		Assert.Equal("Requested. Removing it from your watchlist withdraws the request.", pending.RequestNote);
		await pending.ToggleCommand.ExecuteAsync(null);
		Assert.Equal("DELETE /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
		Assert.Equal("Removed Elsewhere 7 from your watchlist and withdrew its request.", notices.Said[^1]); // after
		Assert.False(pending.OnWatchlist);
		Assert.Equal(("", "Add Elsewhere 7 to your watchlist"), (pending.RequestNote, pending.ButtonName));

		var sent = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500008, "Elsewhere 8", 2009) { OnWatchlist = true, Request = WatchlistRequest.Sent };
		Assert.Equal("Remove Elsewhere 8 from your watchlist (its request was sent already and stays)", sent.ButtonName);
		Assert.Equal("Request sent. It stays if you remove this from your watchlist.", sent.RequestNote);
		await sent.ToggleCommand.ExecuteAsync(null);
		Assert.Equal("Removed Elsewhere 8 from your watchlist. Its request was sent already, so it stays.", notices.Said[^1]);

		var none = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500009, "Elsewhere 9", 2010) { OnWatchlist = true };
		Assert.Equal(("Remove Elsewhere 9 from your watchlist", ""), (none.ButtonName, none.RequestNote));
		await none.ToggleCommand.ExecuteAsync(null);
		Assert.Equal("Removed Elsewhere 9 from your watchlist.", notices.Said[^1]);

		Assert.Empty(notices.Offers); // no Undo of a removal: it would request the title again
	}

	// 1.23.9 (the shipped-feature review's 7): the page believed the request pending, and it was sent on since: a removal no longer
	// withdraws it. It said "withdrew its request" all the same. The request is read again first: sent on, nothing is removed, the page
	// says what a removal does now, and the next press removes it with the true words
	[Fact]
	public async Task RemovingATitle_WhoseRequestWasSentOnSinceThePageCame_SendsNothing_SaysSo_AndTheNextPressRemovesItTruthfully()
	{
		var listed = "approved";
		_silo.Answer = (_, path, _) => path == TitlesPath ? new(200, TitlesOf(Entry(9500007, listed))) : new(204);
		Watchlists.App = _client;
		using var notices = new Notices();
		var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { OnWatchlist = true, Request = WatchlistRequest.Pending };

		await title.ToggleCommand.ExecuteAsync(null);

		Assert.DoesNotContain(_silo.Paths, x => x.StartsWith("DELETE", StringComparison.Ordinal));
		// the review round's 5: what is so, and what a second press does; nothing in it says something was removed
		Assert.Equal("Elsewhere 7 is still on your watchlist. Its request was sent already and stays if you remove Elsewhere 7. Press “On your watchlist” once more to remove it.", notices.Said[^1]);
		Assert.DoesNotContain("again", notices.Said[^1], StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("removed", notices.Said[^1], StringComparison.OrdinalIgnoreCase);
		Assert.Equal(WatchlistWords.MarkTip, title.ButtonText); // the button it names, as it reads
		Assert.True(title.OnWatchlist);
		Assert.Equal(WatchlistRequest.Sent, title.Request);
		Assert.Equal("Remove Elsewhere 7 from your watchlist (its request was sent already and stays)", title.ButtonName); // the page follows
		Assert.Equal("Request sent. It stays if you remove this from your watchlist.", title.RequestNote);
		Assert.True(title.ToggleCommand.CanExecute(null));

		await title.ToggleCommand.ExecuteAsync(null); // pressed again, knowing
		Assert.Equal("DELETE /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
		Assert.Equal("Removed Elsewhere 7 from your watchlist. Its request was sent already, so it stays.", notices.Said[^1]);
		Assert.False(title.OnWatchlist);
		Assert.Empty(notices.Offers);
	}

	// the request can't be read just now: the first press removes nothing (what a removal does isn't known) and says so.
	// 1.23.10 (the Silo review's Minor 4): the next press removes the title and says only that. 1.23.9 sent nothing on every press, so the
	// title couldn't be taken off the watchlist from its page for as long as Silo refused the list of titles
	[Theory]
	[InlineData(500)]
	[InlineData(403)]
	public async Task RemovingATitle_WhoseRequestCantBeReadAgain_SendsNothingAtFirst_SaysTheRequestMayStay_AndTheNextPressRemovesIt(int refused)
	{
		_silo.Answer = (_, path, _) => path == TitlesPath ? new(refused, $$"""{"status":{{refused}}}""") : new(204);
		Watchlists.App = _client;
		using var notices = new Notices();
		var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { OnWatchlist = true, Request = WatchlistRequest.Pending };

		await title.ToggleCommand.ExecuteAsync(null);

		Assert.DoesNotContain(_silo.Paths, x => x.StartsWith("DELETE", StringComparison.Ordinal));
		Assert.Equal("Elsewhere 7 is still on your watchlist. Nixie couldn't check its request just now, so the request may stay if you remove Elsewhere 7. Press “On your watchlist” once more to remove it.", notices.Said[^1]);
		Assert.DoesNotContain("withdrew", notices.Said[^1], StringComparison.Ordinal);
		Assert.DoesNotContain("connection", notices.Said[^1], StringComparison.OrdinalIgnoreCase); // a refusal is not a connection problem
		Assert.DoesNotContain("your server", notices.Said[^1], StringComparison.OrdinalIgnoreCase);
		Assert.Equal((true, WatchlistRequest.Unread), (title.OnWatchlist, title.Request));
		// the page follows: the button it names reads as before, and its name and the line under the title say what is known
		Assert.Equal(WatchlistWords.MarkTip, title.ButtonText);
		Assert.Equal("Remove Elsewhere 7 from your watchlist (its request may stay)", title.ButtonName);
		Assert.Equal("Requested. Nixie couldn't check the request just now, so it may stay if you remove this from your watchlist.", title.RequestNote);
		Assert.True(title.ToggleCommand.CanExecute(null));

		await title.ToggleCommand.ExecuteAsync(null); // pressed once more, Silo still refusing the list

		Assert.Equal("DELETE /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
		Assert.Equal("Removed Elsewhere 7 from your watchlist.", notices.Said[^1]); // only what is known: nothing about the request
		Assert.Equal((false, WatchlistRequest.None), (title.OnWatchlist, title.Request));
		Assert.Empty(notices.Offers); // no Undo: it would request the title again
		Assert.Equal("", title.RequestNote);
	}

	// 1.23.11 (the 1.23.10 review's Minor 3): the request can't be read because nothing answered, or Silo is busy: a removal would fail the
	// same way, so every press says why (the first press said only "couldn't check its request just now", and the reason came a press later)
	[Theory]
	[InlineData(0, "Nixie couldn't reach {0} just now. Check this PC's connection, then try again.")]
	[InlineData(503, "{0} is busy just now. Try again in a minute.")]
	public async Task RemovingATitle_WhoseRequestCantBeReadForWantOfAnAnswer_SaysWhy_OnEveryPress_AndSendsNothing(int status, string why)
	{
		_silo.Answer = (_, path, _) => path != TitlesPath ? new(204)
			: status == 0 ? throw new SiloException(SiloFailure.Unreachable)
			: new(status, $$"""{"status":{{status}}}""");
		Watchlists.App = _client;
		using var notices = new Notices();
		var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { OnWatchlist = true, Request = WatchlistRequest.Pending };
		var said = $"Couldn't remove Elsewhere 7 from your watchlist: {string.Format(System.Globalization.CultureInfo.InvariantCulture, why, LoadMessages.ServerName())}";

		for (var press = 1; press <= 2; press++)
		{
			await title.ToggleCommand.ExecuteAsync(null);

			Assert.DoesNotContain(_silo.Paths, x => x.StartsWith("DELETE", StringComparison.Ordinal));
			Assert.Equal(said, notices.Said[^1]);
			Assert.Equal((true, WatchlistRequest.Pending), (title.OnWatchlist, title.Request)); // as it was: nothing is known to have changed
			Assert.Equal("Remove Elsewhere 7 from your watchlist and withdraw its request", title.ButtonName);
			Assert.True(title.ToggleCommand.CanExecute(null));
		}

		// Silo answers again: the same press removes it, with what became of the request
		_silo.Answer = (_, path, _) => path == TitlesPath ? new(200, TitlesOf(Entry(9500007, "pending"))) : new(204);
		await title.ToggleCommand.ExecuteAsync(null);
		Assert.Equal("DELETE /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
		Assert.Equal("Removed Elsewhere 7 from your watchlist and withdrew its request.", notices.Said[^1]);
	}

	// the list reads again by the second press: the removal says what became of the request, as a removal that knew from the start
	[Theory]
	[InlineData("pending", "Removed Elsewhere 7 from your watchlist and withdrew its request.")]
	[InlineData("approved", "Removed Elsewhere 7 from your watchlist. Its request was sent already, so it stays.")]
	public async Task RemovingATitle_WhoseRequestReadsAgainByTheSecondPress_RemovesIt_WithWhatBecameOfTheRequest(string state, string said)
	{
		var readable = false;
		_silo.Answer = (_, path, _) => path != TitlesPath ? new(204) : readable ? new(200, TitlesOf(Entry(9500007, state))) : new(403, """{"status":403}""");
		Watchlists.App = _client;
		using var notices = new Notices();
		var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { OnWatchlist = true, Request = WatchlistRequest.Pending };
		await title.ToggleCommand.ExecuteAsync(null);
		Assert.Equal(WatchlistRequest.Unread, title.Request);

		readable = true;
		await title.ToggleCommand.ExecuteAsync(null);

		Assert.Equal("DELETE /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
		Assert.Equal(said, notices.Said[^1]);
		Assert.False(title.OnWatchlist);
	}

	[Fact]
	public async Task AnAddThatRequested_IsUndoneOnlyWhileItsRequestIsPending_AndSaysTheRequestWasWithdrawn()
	{
		var listed = "pending"; // the request's state when the Undo reads it
		var answered = "pending"; // as the add's answer gives it
		_silo.Answer = (method, path, _) => path switch
		{
			StatusPath => new(200, Status(requests: true)),
			TitlesPath => new(200, TitlesOf(Entry(9500007, listed))),
			_ when method == HttpMethod.Put => new(200, JsonSerializer.Serialize(Entry(9500007, answered))),
			_ => new(204),
		};
		Watchlists.App = _client;
		using var notices = new Notices();
		var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { AlsoRequests = true };
		Assert.Equal(("Add and request", "Add Elsewhere 7 to your watchlist and request it"), (title.ButtonText, title.ButtonName));

		await title.ToggleCommand.ExecuteAsync(null);
		Assert.True(title.OnWatchlist);
		Assert.Equal(WatchlistRequest.Pending, title.Request);
		Assert.Equal("Added Elsewhere 7 to your watchlist and requested it. It shows on Home when it's on this server.", notices.Offers[^1].Message);
		Assert.True(await notices.Offers[^1].Undo()); // pending still: withdrawn with the entry
		Assert.Equal([$"GET {TitlesPath}", "DELETE /api/v2/watchlist/titles/movie/9500007"], _silo.Paths[^2..]);
		Assert.Equal("Took Elsewhere 7 off your watchlist and withdrew its request.", notices.Offers[^1].AfterUndo(true));
		Assert.False(title.OnWatchlist);

		// added again, and the request went on before Undo was pressed: nothing is sent, and it says so
		await title.ToggleCommand.ExecuteAsync(null);
		listed = "approved";
		var before = _silo.Paths.Count;
		Assert.False(await notices.Offers[^1].Undo());
		Assert.Equal([$"GET {TitlesPath}"], _silo.Paths.Skip(before));
		Assert.Null(notices.Offers[^1].AfterUndo(false));
		Assert.Equal("Couldn't undo: the request for Elsewhere 7 was sent already, so it stays on your watchlist.", notices.Said[^1]);
		Assert.True(title.OnWatchlist);

		// answered as sent on at once: no Undo at all
		var offers = notices.Offers.Count;
		answered = "approved";
		var other = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { AlsoRequests = true };
		await other.ToggleCommand.ExecuteAsync(null);
		Assert.Equal(offers, notices.Offers.Count);
		Assert.Equal("Added Elsewhere 7 to your watchlist and requested it. It shows on Home when it's on this server.", notices.Said[^1]);
		Assert.Equal((true, WatchlistRequest.Sent), (other.OnWatchlist, other.Request));
	}

	[Fact]
	public async Task TheWatchlistsTitles_AreReadWithTheProfilesOwnRequest()
	{
		_silo.Answer = (_, _, _) => new(200, TitlesOf(Entry(1, "pending", "A"), Entry(2, "processing", "B"), Entry(3, null, "C"),
			new { media_type = "movie", tmdb_id = 4, title = "D", added_at = "2026-12-04T10:00:00Z", status = "active", request = new { requestable = false, following = true, requested_by_viewer = false, state = "pending" } }));

		var titles = await _client.ReadTitlesAsync();

		Assert.Equal([WatchlistRequest.Pending, WatchlistRequest.Sent, WatchlistRequest.None, WatchlistRequest.None], titles!.Select(x => x.Request)); // D: another's, followed
	}

	[Fact]
	public async Task AnOutsideAdd_ReadsTheRulesAgainFirst_AndIfTheyChanged_SendsNothing_AndSaysWhatAnAddDoesNow()
	{
		var status = Status(requests: false);
		_silo.Answer = (method, path, _) => path == StatusPath ? new(200, status) : method == HttpMethod.Put ? new(200, JsonSerializer.Serialize(Entry(9500007, null))) : new(204);
		Watchlists.App = _client;
		using var notices = new Notices();
		Assert.False((await _client.TitleRulesAsync())!.AlsoRequests); // the page's read, kept
		WatchlistTitleRules? changed = null;
		var title = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500007, "Elsewhere 7", 2008) { RulesChanged = x => changed = x };

		status = Status(requests: true); // requests turned on since the page came
		await title.ToggleCommand.ExecuteAsync(null);
		Assert.DoesNotContain(_silo.Paths, x => x.StartsWith("PUT", StringComparison.Ordinal)); // nothing requested unsaid
		Assert.Equal(new WatchlistTitleRules(true, true), changed);
		Assert.False(title.OnWatchlist);
		Assert.Equal("Elsewhere 7 wasn't added: on this server, adding it now also requests it. Press Add and request to go on.", notices.Said[^1]);

		// the page follows: its line and every button say so; pressed now, it adds and requests
		Assert.Equal(WatchlistWords.OutsideWhyRequests, CollectionViewModel.FollowRules([title], changed!));
		Assert.Equal("Add and request", title.ButtonText);
		await title.ToggleCommand.ExecuteAsync(null);
		Assert.Equal("PUT /api/v2/watchlist/titles/movie/9500007", _silo.Paths[^1]);
		Assert.True(title.OnWatchlist);

		// not kept any more: nothing sent, and the section goes
		var other = new OutsideTitleViewModel(_client, ListedKind.Movie, 9500008, "Elsewhere 8", 2009) { AlsoRequests = true, RulesChanged = x => changed = x };
		status = Status(kept: false);
		var puts = _silo.Paths.Count(x => x.StartsWith("PUT", StringComparison.Ordinal));
		await other.ToggleCommand.ExecuteAsync(null);
		Assert.Equal(puts, _silo.Paths.Count(x => x.StartsWith("PUT", StringComparison.Ordinal)));
		Assert.Equal("Elsewhere 8 wasn't added: this server isn't keeping titles it doesn't have just now.", notices.Said[^1]);
		Assert.Null(CollectionViewModel.FollowRules([other], changed!));
	}

	[Fact]
	public async Task AProfileWithAgeLimits_IsOfferedNoTitleTheLibraryLacks_NorOneWhoseLimitsArentKnown()
	{
		_silo.Answer = (_, path, _) => path == StatusPath ? new(200, Status(requests: true)) : new(404);
		SiloProfileLimits? limits = new("PG", null, false);
		_client.ProfileLimitsForTests = _ => Task.FromResult(limits);
		ListedTitle[] titles = [new(1, ListedKind.Movie, "9500007", null, null, "An R film", 1999)];
		var client = new Mock<IJellyfinClient>().Object;

		Assert.Equal(new WatchlistTitleRules(true, true, Limited: true), await _client.TitleRulesAsync(fresh: true));
		Assert.Null(await CollectionViewModel.OutsideTitlesOf(client, _client, titles)); // a PG profile isn't offered R films to request
		limits = null; // not known
		Assert.True((await _client.TitleRulesAsync(fresh: true))!.Limited);
		Assert.Null(await CollectionViewModel.OutsideTitlesOf(client, _client, titles));
		limits = SiloProfileLimits.None;
		Assert.False((await _client.TitleRulesAsync(fresh: true))!.Limited);
		Assert.Single((await CollectionViewModel.OutsideTitlesOf(client, _client, titles))!.Value.Titles);
		Assert.Equal("An R film wasn't added: titles that aren't on this server aren't offered to a profile with age limits.",
			WatchlistWords.RulesChanged("An R film", new WatchlistTitleRules(true, true, Limited: true)));
	}

	[Fact]
	public async Task ARefusedTitleWrite_SaysSilosRefusal_NotTheConnection_AndAFailedWatchlistUndo_SaysItsOwnWords()
	{
		Watchlists.App = _client;
		using var notices = new Notices();
		_silo.Answer = (_, _, _) => new(409, Disabled);
		Assert.Null(await WatchlistActions.SetTitleAsync(_client, ListedKind.Movie, 9500007, "Elsewhere 7", true));
		Assert.Equal("Couldn't add Elsewhere 7 to your watchlist: this server isn't taking requests just now, so it doesn't keep titles it doesn't have.", notices.Said[^1]);
		_silo.Answer = (_, _, _) => new(403, """{"type":"https://siloserver.org/docs/api/v2/problems/forbidden","status":403}""");
		Assert.Null(await WatchlistActions.SetTitleAsync(_client, ListedKind.Movie, 9500007, "Elsewhere 7", false));
		Assert.Equal("Couldn't remove Elsewhere 7 from your watchlist: this server doesn't allow it for this profile.", notices.Said[^1]);
		Assert.DoesNotContain(notices.Said, x => x.Contains("connection", StringComparison.OrdinalIgnoreCase));

		// a library title's Undo that didn't go back says so in its own words (not a season's episodes), and nothing after it
		_silo.Answer = (method, _, _) => method == HttpMethod.Delete ? new(500, Internal) : new(204);
		Assert.True(await WatchlistActions.SetAsync(_client, Movie("movie-tmdb-1"), true));
		Assert.False(await notices.Offers[^1].Undo());
		Assert.StartsWith("Couldn't remove Heat from your watchlist:", notices.Said[^1], StringComparison.Ordinal);
		Assert.Null(notices.Offers[^1].AfterUndo(false));
		Assert.Equal("Undone.", notices.Offers[^1].AfterUndo(true));
	}

	// the 1.12 bug hunt's M1: a library title's add, removal or Undo that Silo refused (403, 404, 409, 422), or was busy for (429 twice, 503),
	// said "Check this PC's connection": only a request with no answer says that now
	public enum Said { NotForProfile, RefusedIt, Busy, ItsOwnProblem, TheConnection }

	[Theory]
	[InlineData(403, Said.NotForProfile)]
	[InlineData(404, Said.RefusedIt)]
	[InlineData(409, Said.RefusedIt)]
	[InlineData(422, Said.RefusedIt)]
	[InlineData(429, Said.Busy)] // twice, each with Retry-After 2: waited out once, then given up
	[InlineData(503, Said.Busy)]
	[InlineData(500, Said.ItsOwnProblem)]
	[InlineData(0, Said.TheConnection)] // no answer
	public async Task AWatchlistAdd_Removal_OrUndo_SiloDidntTake_SaysWhy_TheConnectionOnlyWhenThereWasNoAnswer(int status, Said said)
	{
		Watchlists.App = _client;
		using var notices = new Notices();
		var server = LoadMessages.ServerName();
		string Words(string what) => said switch
		{
			Said.NotForProfile => $"{what}: this server doesn't allow it for this profile.",
			Said.RefusedIt => $"{what}: {server} refused it.",
			Said.Busy => $"{what}: {server} is busy just now. Try again in a minute.",
			Said.ItsOwnProblem => $"{what}: {server} had a problem answering just now. Try again; if it keeps happening, its owner may need to know.",
			_ => $"{what}: {AppIdentity.Name} couldn't reach {server} just now. Check this PC's connection, then try again.",
		};
		var refuse = true;
		_silo.Answer = (method, _, _) => !refuse || method == HttpMethod.Get ? new(204) : status switch
		{
			0 => throw new SiloException(SiloFailure.Unreachable),
			429 => new(429, "{}", TimeSpan.FromSeconds(2)),
			_ => new(status, $$"""{"type":"https://siloserver.org/docs/api/v2/problems/x","status":{{status}}}"""),
		};

		Assert.False(await WatchlistActions.SetAsync(_client, Movie("movie-tmdb-1"), true));
		Assert.Equal(Words("Couldn't add Heat to your watchlist"), notices.Said[^1]);
		Assert.False(await WatchlistActions.SetAsync(_client, Movie("movie-tmdb-1"), false));
		Assert.Equal(Words("Couldn't remove Heat from your watchlist"), notices.Said[^1]);

		// an Undo Silo didn't take: its words, and the mark as it was
		refuse = false;
		Assert.True(await WatchlistActions.SetAsync(_client, Movie("movie-tmdb-2", "Ronin"), true));
		refuse = true;
		Assert.False(await notices.Offers[^1].Undo());
		Assert.Equal(Words("Couldn't remove Ronin from your watchlist"), notices.Said[^1]);
		Assert.True(_client.OnWatchlist(ItemId("movie-tmdb-2")));
		Assert.Equal(said == Said.TheConnection, notices.Said.Any(x => x.Contains("connection", StringComparison.OrdinalIgnoreCase)));
	}

	[Fact]
	public async Task ATitleTheLibraryHas_TakenOffByItsTmdbId_LosesItsMark()
	{
		_silo.Answer = (_, _, _) => new(204);
		var film = ItemId("movie-tmdb-604");
		_marks.Seen(film, true);
		Assert.NotNull(await _client.SetTitleAsync(ListedKind.Movie, 604, false)); // Silo takes it off the library's watchlist too
		Assert.False(_client.OnWatchlist(film));

		// one whose library id an add's answer named (not Silo's TMDb-matched id)
		var named = new { media_type = "series", tmdb_id = 77, added_at = "2026-12-04T10:00:00Z", item_id = "series-local-77", request = new { requestable = false, following = false, requested_by_viewer = false } };
		_silo.Answer = (method, _, _) => method == HttpMethod.Put ? new(200, JsonSerializer.Serialize(named)) : new(204);
		Assert.NotNull(await _client.SetTitleAsync(ListedKind.Series, 77, true));
		Assert.True(_client.OnWatchlist(ItemId("series-local-77")));
		Assert.NotNull(await _client.SetTitleAsync(ListedKind.Series, 77, false));
		Assert.False(_client.OnWatchlist(ItemId("series-local-77")));
		Assert.Null(_client.OnWatchlist(ItemId("series-tmdb-77"))); // an id not known is left not known
	}

	private static IndexEntry Owned(string name, string tmdb, IndexKind kind = IndexKind.Movie) =>
		new() { Id = Guid.NewGuid(), Name = name, Kind = kind, Tmdb = tmdb };

	private static TrendingListRead Read(TrendingList list, ListedKind kind, OutsideSourceId source, params ListedTitle[] titles) =>
		new(source, list, kind, DateTimeOffset.UnixEpoch, titles);

	[Fact]
	public void ATrendingCollectionsOutsideTitles_AreTheOnesTheLibraryLacks_BestPlaceFirst_EachOnce_WithATmdbId()
	{
		var index = new IndexSnapshot([], [Owned("Owned", "100"), Owned("Owned show", "200", IndexKind.Series)], new Dictionary<Guid, SeriesPlays>(), false, DateTimeOffset.UnixEpoch);
		var lists = new TrendingSnapshot(
		[
			Read(TrendingList.Trending, ListedKind.Movie, OutsideSourceId.Trakt,
				new ListedTitle(1, ListedKind.Movie, "100", null, null, "Owned", 2001), new ListedTitle(2, ListedKind.Movie, "300", null, null, "Third", 2002),
				new ListedTitle(3, ListedKind.Movie, null, "tt1", null, "No TMDb id", 2003), new ListedTitle(5, ListedKind.Movie, "500", null, null, "Fifth", 2005)),
			Read(TrendingList.Trending, ListedKind.Movie, OutsideSourceId.TmdbTrending,
				new ListedTitle(1, ListedKind.Movie, "400", null, null, "First on TMDb", 2004), new ListedTitle(4, ListedKind.Movie, "300", null, null, "Third", 2002)),
			Read(TrendingList.Trending, ListedKind.Series, OutsideSourceId.Trakt,
				new ListedTitle(1, ListedKind.Series, "200", null, null, "Owned show", 2001), new ListedTitle(2, ListedKind.Series, "600", null, null, "A show", 2006)),
			Read(TrendingList.Popular, ListedKind.Movie, OutsideSourceId.Trakt, new ListedTitle(1, ListedKind.Movie, "700", null, null, "Popular", 2007)),
		], 1);
		var matcher = new OutsideMatcher(index);

		Assert.Equal(["First on TMDb", "Third", "Fifth"], TrendingBuilder.Outside(matcher, lists, "trending:movie").Select(x => x.Title));
		Assert.Equal(["A show"], TrendingBuilder.Outside(matcher, lists, "trending:series").Select(x => x.Title));
		Assert.Equal(["Popular"], TrendingBuilder.Outside(matcher, lists, "popular:movie").Select(x => x.Title));
		Assert.Equal(["First on TMDb", "Third", "A show", "Fifth"], TrendingBuilder.Outside(matcher, lists, TrendingBuilder.HomeRowId).Select(x => x.Title));
		Assert.Empty(TrendingBuilder.Outside(matcher, lists, "decade:1990"));
		Assert.Empty(TrendingBuilder.Outside(matcher, lists, "popular:series"));

		var many = new TrendingSnapshot([Read(TrendingList.Popular, ListedKind.Movie, OutsideSourceId.Trakt,
			[.. Enumerable.Range(1, 100).Select(i => new ListedTitle(i, ListedKind.Movie, (1000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, $"T{i}", 2000))])], 1);
		Assert.Equal(TrendingBuilder.OutsideMost, TrendingBuilder.Outside(matcher, many, "popular:movie").Count);
	}

	// ---- Home's row ----

	private sealed class HomeRig : IDisposable
	{
		public readonly Mock<IJellyfinClient> Client = new();
		public readonly Mock<IWatchlist> List;
		public readonly Dictionary<Guid, bool> On = [];
		private readonly Subject<IOutboundWebSocketMessage> _socket = new();
		private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-watchlist-home-" + Guid.NewGuid().ToString("N"));
		public readonly HomeCache Cache;

		public HomeRig(bool silo)
		{
			Cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), new ManualClock());
			Client.SetupGet(x => x.BaseUrl).Returns("https://silo.example");
			Client.SetupGet(x => x.UserId).Returns(Guid.Parse("cccccccc-0000-0000-0000-000000000012"));
			Client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
			Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
			Client.Setup(x => x.GetNextUp()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
			List = silo ? Client.As<IWatchlist>() : new Mock<IWatchlist>();
			List.Setup(x => x.OnWatchlist(It.IsAny<Guid?>())).Returns((Guid? id) => id is { } g && On.TryGetValue(g, out var on) ? on : null);
		}

		/// <summary>The list as Home reads it (the newest pages: here all of it) and as a whole read gives it.</summary>
		public void Reads(params BaseItemDto[] items)
		{
			List.Setup(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistPart(items, Whole: true));
			List.Setup(x => x.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(items);
		}

		public int RowReads => List.Invocations.Count(x => x.Method.Name == nameof(IWatchlist.ReadNewestAsync));

		public async Task<HomeViewModel> Home()
		{
			var home = new HomeViewModel(Client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), Client.Object, Mock.Of<INavigationViewServiceCore>(),
				Mock.Of<Settings.ISettings>()), Cache, Mock.Of<ILocalSettingsService>(), new ManualClock());
			await home.OnNavigatedTo(null!);
			return home;
		}

		public void Dispose()
		{
			Cache.Dispose();
			TestFolder.Delete(_folder);
		}
	}

	[Fact]
	public async Task ATitleAddedWhileHomeWasntShown_ReachesItsRow_WhenHomeShowsAgain_EvenOverAFreshSavedPage()
	{
		using var rig = new HomeRig(silo: true);
		var (heat, ronin) = (Movie("movie-tmdb-949", "Heat"), Movie("movie-tmdb-8195", "Ronin"));
		rig.On[heat.Id!.Value] = true;
		rig.Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Movie("movie-tmdb-1", "Resumed")] }); // a page worth saving
		rig.Reads(heat);
		var home = await rig.Home(); // read, and the page saved (fresh now)
		Assert.Equal(["Heat"], home.WatchlistItems.Select(x => x.Dto.Name));
		await home.OnNavigatedFrom(); // the library shows: Home isn't listening
		Assert.True(SpinWait.SpinUntil(() => rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result is { IsFresh: true, Snapshot.WatchlistItems.Count: 1 }, TimeSpan.FromSeconds(5)),
			"the page wasn't saved fresh, so this wouldn't test a fresh page");

		rig.On[ronin.Id!.Value] = true; // added from the library's menu (the harness's run: the row never had it)
		Watchlists.Raise([ronin.Id!.Value]);
		rig.Reads(ronin, heat);

		var again = await rig.Home(); // Home again, over the fresh saved page (nothing else is read)
		Assert.True(SpinWait.SpinUntil(() => again.WatchlistItems.Count == 2, TimeSpan.FromSeconds(5)), "the title added elsewhere never reached Home's row");
		Assert.Equal(["Ronin", "Heat"], again.WatchlistItems.Select(x => x.Dto.Name));

		await home.Returned(null!, stale: false); // Back to the kept Home
		Assert.True(SpinWait.SpinUntil(() => home.WatchlistItems.Count == 2, TimeSpan.FromSeconds(5)), "Back kept the row without the title");

		await Task.Delay(300); // the page saved with the row
		var reads = rig.RowReads;
		var third = await rig.Home(); // nothing changed since: no read for the watchlist
		Assert.Equal(["Ronin", "Heat"], third.WatchlistItems.Select(x => x.Dto.Name)); // the saved page has it
		await Task.Delay(300);
		Assert.Equal(reads, rig.RowReads);
	}

	[Fact]
	public async Task HomesRow_ShowsTheWatchlist_NewestFirst_AndATitleTakenOff_LeavesAtOnce()
	{
		using var rig = new HomeRig(silo: true);
		var (heat, ronin) = (Movie("movie-tmdb-949", "Heat"), Movie("movie-tmdb-8195", "Ronin"));
		rig.On[heat.Id!.Value] = rig.On[ronin.Id!.Value] = true;
		rig.Reads(ronin, heat);

		var home = await rig.Home();

		Assert.True(home.HasWatchlistItems);
		Assert.Equal("Your watchlist", home.WatchlistTitle);
		Assert.Equal(["Ronin", "Heat"], home.WatchlistItems.Select(x => x.Dto.Name));

		rig.On[ronin.Id!.Value] = false; // taken off in Silo's own app
		Watchlists.Raise([ronin.Id!.Value]);
		Assert.True(SpinWait.SpinUntil(() => home.WatchlistItems.Count == 1, TimeSpan.FromSeconds(5)), "the title taken off stayed");
		Assert.Equal("Heat", home.WatchlistItems[0].Dto.Name);
		Assert.Equal(["Heat"], home.WatchlistSeeAll().Select(x => x.Dto.Name)); // See all leaves it out too

		// put on again (an Undo, or Silo's own app): the row is read again and it comes back
		rig.On[ronin.Id!.Value] = true;
		Watchlists.Raise([ronin.Id!.Value]);
		Assert.True(SpinWait.SpinUntil(() => home.WatchlistItems.Count == 2, TimeSpan.FromSeconds(5)), "the title put on again never came back");
		Assert.Equal(2, rig.RowReads);
		Assert.Equal(["Ronin", "Heat"], home.WatchlistSeeAll().Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task HomesRow_ShowsTheFirst40_AndSeeAll_EveryTitleRead()
	{
		using var rig = new HomeRig(silo: true);
		var many = Enumerable.Range(1, 55).Select(i => Movie($"movie-tmdb-{i}", $"Film {i}")).ToList();
		foreach (var x in many)
		{
			rig.On[x.Id!.Value] = true;
		}

		rig.Reads([.. many]);

		var home = await rig.Home();

		Assert.Equal(HomeViewModel.WatchlistRowLength, home.WatchlistItems.Count);
		Assert.Equal("Film 1", home.WatchlistItems[0].Dto.Name);
		Assert.Equal(55, home.WatchlistSeeAll().Count);
		Assert.Equal("Film 55", home.WatchlistSeeAll()[^1].Dto.Name);
		Assert.Null(home.WatchlistSeeAllRequest().Rest); // the whole list was read: nothing more to read
	}

	// the 1.12 review (Minor): Home read every page (up to 10) for a row of 40. It asks for the newest it shows; See all reads the rest when it opens
	[Fact]
	public async Task HomesRow_AsksOnlyForTheNewestItShows_AndSeeAll_ReadsTheRestWhenItOpens()
	{
		using var rig = new HomeRig(silo: true);
		var many = Enumerable.Range(1, 250).Select(i => Movie($"movie-tmdb-{i}", $"Film {i}")).ToList();
		foreach (var x in many)
		{
			rig.On[x.Id!.Value] = true;
		}

		rig.List.Setup(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistPart([.. many.Take(100)], Whole: false));
		var whole = new TaskCompletionSource<IReadOnlyList<BaseItemDto>?>();
		rig.List.Setup(x => x.ReadAsync(It.IsAny<CancellationToken>())).Returns(whole.Task);

		var home = await rig.Home();

		rig.List.Verify(x => x.ReadNewestAsync(HomeViewModel.WatchlistRowLength, It.IsAny<CancellationToken>()), Times.Once);
		rig.List.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Never); // not the whole list for the row
		Assert.Equal(HomeViewModel.WatchlistRowLength, home.WatchlistItems.Count);

		var request = home.WatchlistSeeAllRequest();
		Assert.Equal(100, request.Items.Count); // shown at once
		var grid = new ItemGridViewModel(rig.Client.Object);
		await grid.OnNavigatedTo(request);
		Assert.Equal(100, grid.Items.Count);
		whole.SetResult(many);
		await grid.RestRead;

		Assert.Equal(250, grid.Items.Count); // the rest, after what showed, in the list's order
		Assert.Equal(many.Select(x => x.Name), grid.Items.Select(x => x.Dto.Name));
		rig.List.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Once);
	}

	// the 1.13 review (Minor): Back to See all shows the rest kept for it (1.13, F5) at once; a title taken off on its page meanwhile stays off
	[Fact]
	public async Task SeeAll_BackAfterATitleWasTakenOffOnItsPage_LeavesItOut()
	{
		using var rig = new HomeRig(silo: true);
		var many = Enumerable.Range(1, 250).Select(i => Movie($"movie-tmdb-{i}", $"Film {i}")).ToList();
		foreach (var x in many)
		{
			rig.On[x.Id!.Value] = true;
		}

		rig.List.Setup(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WatchlistPart([.. many.Take(100)], Whole: false));
		rig.List.Setup(x => x.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(many);
		var home = await rig.Home();
		var request = home.WatchlistSeeAllRequest();
		var grid = new ItemGridViewModel(rig.Client.Object);
		await grid.OnNavigatedTo(request);
		await grid.RestRead;
		Assert.Equal(250, grid.Items.Count);

		rig.On[many[239].Id!.Value] = false; // Film 240 opened from the grid and taken off on its page
		rig.On[many[5].Id!.Value] = false; // and Film 6, one the grid showed at once
		var back = new ItemGridViewModel(rig.Client.Object);
		await back.OnNavigatedTo(request); // Back: the same request
		await back.RestRead;

		Assert.Equal(248, back.Items.Count);
		Assert.DoesNotContain(back.Items, x => x.Dto.Name is "Film 240" or "Film 6");
		rig.List.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Once); // the rest kept, not read again
	}

	[Fact]
	public async Task HomesRow_IsInTheSavedPage_SoItPaintsBeforeTheRead()
	{
		using var rig = new HomeRig(silo: true);
		var heat = Movie("movie-tmdb-949", "Heat");
		rig.On[heat.Id!.Value] = true;
		rig.Client.Setup(x => x.GetContinueWatching()).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Movie("movie-tmdb-1", "Resumed")] }); // a page worth saving
		rig.Reads(heat);
		var first = await rig.Home();
		await first.OnNavigatedFrom();
		Assert.True(SpinWait.SpinUntil(() => rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result.Snapshot?.WatchlistItems.Count == 1, TimeSpan.FromSeconds(5)),
			"the row wasn't saved");

		rig.List.Setup(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(new TaskCompletionSource<WatchlistPart?>().Task); // no answer yet
		var back = await rig.Home();

		Assert.Equal(["Heat"], back.WatchlistItems.Select(x => x.Dto.Name));
	}

	[Fact]
	public async Task OnJellyfin_ThereIsNoRow_AndNothingIsAsked()
	{
		using var rig = new HomeRig(silo: false);

		var home = await rig.Home();

		Assert.False(home.HasWatchlistItems);
		Assert.Empty(home.WatchlistItems);
		rig.List.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Never);
		rig.List.Verify(x => x.ReadNewestAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	// ---- the library's filter and sort ----

	private static async Task<(LibraryViewModel Vm, Mock<IWatchlist> List, Dictionary<Guid, bool> On, Dictionary<Guid, long> Order)> Library(bool silo, params BaseItemDto[] items)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		client.SetupLibrary([.. items]);
		var on = new Dictionary<Guid, bool>();
		var order = new Dictionary<Guid, long>();
		var list = silo ? client.As<IWatchlist>() : new Mock<IWatchlist>();
		list.Setup(x => x.OnWatchlist(It.IsAny<Guid?>())).Returns((Guid? id) => id is { } g && on.TryGetValue(g, out var v) ? v : null);
		list.Setup(x => x.AddedOrder(It.IsAny<Guid>())).Returns((Guid id) => order.TryGetValue(id, out var v) ? v : null);
		list.Setup(x => x.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
		Watchlists.App = client.Object;
		var vm = new LibraryViewModel(client.Object, null);
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies });
		return (vm, list, on, order);
	}

	private static BaseItemDto Film(string name) => new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto() };

	[Fact]
	public async Task TheLibrarysFilter_ShowsOnlyTheWatchlist_SaysSo_AndFollowsAChange()
	{
		var (a, b, c) = (Film("Alpha"), Film("Bravo"), Film("Charlie"));
		var (vm, _, on, _) = await Library(true, a, b, c);
		on[a.Id!.Value] = true;
		on[c.Id!.Value] = true;

		Assert.True(vm.HasWatchlist);
		vm.Filter.Watchlist = true;
		Assert.Equal(["Alpha", "Charlie"], vm.Items.Select(x => x.Name));
		Assert.Contains(vm.AppliedFilters, x => x.Group == FilterGroup.Watchlist && x.Label == "On your watchlist");
		Assert.Equal(1, vm.ActiveFilters);

		on[a.Id!.Value] = false; // taken off elsewhere
		Watchlists.Raise([a.Id!.Value]);
		Assert.True(SpinWait.SpinUntil(() => vm.Items.Count == 1, TimeSpan.FromSeconds(5)), "the title taken off stayed");

		vm.Filter.Remove(vm.AppliedFilters.Single(x => x.Group == FilterGroup.Watchlist)); // its chip takes it off
		Assert.False(vm.Filter.Watchlist);
		Assert.Equal(3, vm.Items.Count);
	}

	[Fact]
	public async Task TheWatchlistFilter_AloneIsNothingToSave_AndASavedFilterKeepsNeitherIt_NorItsSort()
	{
		var (vm, _, _, _) = await Library(true, Film("Alpha"), Film("Bravo"));
		LibrarySavedFilter? saved = null;
		var store = new Mock<ISavedFilters>();
		store.Setup(x => x.SaveFilter(It.IsAny<string>(), It.IsAny<LibrarySavedFilter>())).Callback((string _, LibrarySavedFilter f) => saved = f).ReturnsAsync(true);
		vm.SavedFilters = store.Object;

		vm.Filter.Watchlist = true;
		Assert.Equal(1, vm.ActiveFilters); // the chip counts it
		Assert.False(vm.CanSaveFilter); // a live list, not something of the titles: alone, it saved the whole library
		vm.Filter.Unwatched = true;
		Assert.True(vm.CanSaveFilter);
		vm.UpdateSortBy(LibraryBrowse.WatchlistOrder);
		Assert.True(await vm.SaveFilterAs("Mine"));
		Assert.True(saved!.Unwatched);
		Assert.Equal(ItemSortBy.DateCreated, saved.SortBy); // Nixie's own key is never saved (nor sent)
	}

	[Fact]
	public async Task TheLibrarysSort_PutsTheWatchlistFirst_ByWhenEachWasAdded_ThenTheRest()
	{
		var (a, b, c, d) = (Film("Alpha"), Film("Bravo"), Film("Charlie"), Film("Delta"));
		var (vm, _, on, order) = await Library(true, a, b, c, d);
		on[b.Id!.Value] = on[d.Id!.Value] = on[a.Id!.Value] = true;
		order[b.Id!.Value] = 5;
		order[d.Id!.Value] = 9; // the newest
		// Alpha's on it, its place not read yet

		Assert.Contains(LibraryBrowse.WatchlistOrder, vm.SortKeys); // the Sort menu's keys
		Assert.Equal("Added to watchlist", LibraryBrowse.SortName(LibraryBrowse.WatchlistOrder));
		vm.UpdateSortBy(LibraryBrowse.WatchlistOrder);
		await vm.WatchlistOrderRead; // the list's order, read for the sort

		Assert.Equal(SortOrder.Descending, vm.Order);
		Assert.Equal("newest first", LibraryBrowse.DirectionWords(vm.SortBy, vm.Order));
		Assert.Equal(["Delta", "Bravo", "Alpha", "Charlie"], vm.Items.Select(x => x.Name));
		vm.UpdateSortOrder(SortOrder.Ascending);
		Assert.Equal(["Bravo", "Delta", "Alpha", "Charlie"], vm.Items.Select(x => x.Name));
	}

	// the 1.12 review (Minor): every library visit on Silo read the whole watchlist (up to 10 pages), even with neither its filter nor its sort on
	[Fact]
	public async Task TheLibrary_ReadsTheList_OnlyForItsSort_OnceAVisit()
	{
		var (a, b) = (Film("Alpha"), Film("Bravo"));
		var (vm, list, on, _) = await Library(true, a, b);
		on[a.Id!.Value] = true;
		await vm.WatchlistOrderRead;
		list.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Never); // a visit with neither on

		vm.Filter.Watchlist = true; // the filter needs the cards' marks only
		Assert.Equal(["Alpha"], vm.Items.Select(x => x.Name));
		list.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Never);

		vm.UpdateSortBy(LibraryBrowse.WatchlistOrder);
		await vm.WatchlistOrderRead;
		list.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Once);

		vm.UpdateSortBy(ItemSortBy.Name);
		vm.UpdateSortBy(LibraryBrowse.WatchlistOrder); // picked again the same visit: no second read
		await vm.WatchlistOrderRead;
		list.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Once);

		await vm.OnNavigatedFrom();
		await vm.Returned(new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies }, stale: false);
		await vm.WatchlistOrderRead;
		list.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Exactly(2)); // Back with the sort on: asked again (the client's ten minutes decide)
	}

	// the 1.12 review (Major): "On your watchlist only" with a genre, then Save as collection, said "These filters" and kept the genre alone (every
	// title of it in the library). A filter on this PC can't keep the watchlist part: the titles shown go to Silo's collections, and the flyout says so
	[Fact]
	public async Task SaveAsCollection_WithTheWatchlistFilter_SavesTheTitlesShown_ToSilo_AndSaysSoFirst()
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		BaseItemDto Of(string name, string genre) => new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie, Genres = [genre], UserData = new UserItemDataDto() };
		var (heat, ronin, alien, thief) = (Of("Heat", "Crime"), Of("Ronin", "Action"), Of("Alien", "Horror"), Of("Thief", "Crime"));
		client.SetupLibrary([heat, ronin, alien, thief]);
		var list = client.As<IWatchlist>();
		var silo = client.As<ISiloCollections>();
		var on = new HashSet<Guid?> { heat.Id, ronin.Id, thief.Id };
		list.Setup(x => x.OnWatchlist(It.IsAny<Guid?>())).Returns((Guid? id) => on.Contains(id));
		list.Setup(x => x.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
		var saves = new List<(string Name, IReadOnlyList<Guid> Ids, Guid? Into)>();
		var made = new BaseItemDto { Id = Guid.NewGuid(), Name = "Crime to watch", Type = BaseItemDto_Type.BoxSet, ChildCount = 2, IsFolder = true };
		silo.Setup(x => x.SaveCollectionAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
			.Callback((string name, IReadOnlyList<Guid> ids, Guid? into, CancellationToken _) => saves.Add((name, ids, into)))
			.ReturnsAsync(new SiloCollectionSave(made, 201, null, 2, 0, 0));
		var filters = new Mock<ISavedFilters>();
		filters.Setup(x => x.SaveFilter(It.IsAny<string>(), It.IsAny<LibrarySavedFilter>())).ReturnsAsync(true);
		Watchlists.App = client.Object;
		var vm = new LibraryViewModel(client.Object, null) { SavedFilters = filters.Object };
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies });
		using var notices = new Notices();

		vm.Filter.Watchlist = true;
		vm.Filter.Genres.Add("Crime");
		vm.UpdateSortBy(ItemSortBy.Name);
		vm.UpdateSortOrder(SortOrder.Descending);

		Assert.Equal(["Thief", "Heat"], vm.Items.Select(x => x.Name)); // what's shown
		Assert.True(vm.CanSaveFilter);
		Assert.Equal("A collection on this PC can't keep “On your watchlist”, so the 2 titles shown are saved to your Silo collections instead, as they are now.", vm.SaveFilterWords);

		Assert.True(await vm.SaveFilterAs("Crime to watch"));

		var save = Assert.Single(saves);
		Assert.Equal(("Crime to watch", (Guid?)null), (save.Name, save.Into));
		Assert.Equal([thief.Id!.Value, heat.Id!.Value], save.Ids); // what's shown, in the order shown
		filters.Verify(x => x.SaveFilter(It.IsAny<string>(), It.IsAny<LibrarySavedFilter>()), Times.Never); // never the genre alone
		Assert.Equal("Saved to your Silo collections as “Crime to watch”.", notices.Said[^1]);

		// the watchlist alone: its titles shown, saved the same way
		vm.Filter.Genres.Clear();
		Assert.True(vm.CanSaveFilter);
		Assert.Equal("A collection on this PC can't keep “On your watchlist”, so the 3 titles shown are saved to your Silo collections instead, as they are now.", vm.SaveFilterWords);

		// Silo refuses: its words, in the flyout
		silo.Setup(x => x.SaveCollectionAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new SiloCollectionSave(null, 403, "forbidden", 0, 0, 0));
		Assert.False(await vm.SaveFilterAs("Watchlist"));
		Assert.Equal(CollectionViewModel.SiloRefusal(403), vm.SaveFilterFailure);

		// the watchlist filter off: the filter on this PC, as before
		vm.Filter.Watchlist = false;
		vm.Filter.Genres.Add("Crime");
		Assert.Equal("These filters, kept on this PC as a collection.", vm.SaveFilterWords);
		Assert.True(await vm.SaveFilterAs("Crime"));
		filters.Verify(x => x.SaveFilter("Crime", It.Is<LibrarySavedFilter>(f => f.Genres.SequenceEqual(new[] { "Crime" }))), Times.Once);
		Assert.Single(saves);
		Assert.Null(vm.SaveFilterFailure);
	}

	[Fact]
	public async Task OnJellyfin_TheLibraryOffersNoWatchlist()
	{
		var (vm, list, _, _) = await Library(false, Film("Alpha"));

		Assert.False(vm.HasWatchlist);
		Assert.DoesNotContain(LibraryBrowse.WatchlistOrder, vm.SortKeys); // the Sort menu's keys
		Assert.Equal(LibraryBrowse.SortKeys, LibraryBrowse.SortKeysWith(watchlist: false));
		list.Verify(x => x.ReadAsync(It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public void WithMyRatingToo_TheWatchlistsKeyFollowsDateAdded_AndMyRatingStaysLast()
	{
		// 1.12 merge: B6's key and B4's "My rating" in one Sort menu (a native Silo sign-in has both)
		Assert.Equal(
			[ItemSortBy.Name, ItemSortBy.DateCreated, LibraryBrowse.WatchlistOrder, ItemSortBy.PremiereDate, ItemSortBy.CommunityRating, ItemSortBy.CriticRating,
				ItemSortBy.DatePlayed, ItemSortBy.PlayCount, ItemSortBy.Runtime, LibraryBrowse.MyRating],
			LibraryBrowse.SortKeysWith(watchlist: true, myRating: true));
		Assert.Equal([.. LibraryBrowse.SortKeys, LibraryBrowse.MyRating], LibraryBrowse.SortKeysWith(myRating: true));
		Assert.Equal("Added to watchlist", LibraryBrowse.SortName(LibraryBrowse.WatchlistOrder));
		Assert.Equal("My rating", LibraryBrowse.SortName(LibraryBrowse.MyRating));
	}

	[Fact]
	public void TheSavedHomePage_KeepsTheRow_AndOneFromBefore112_HasNone()
	{
		var heat = Movie("movie-tmdb-949", "Heat");
		using var rig = new HomeRig(silo: true);
		var snapshot = new HomeSnapshot([Movie("movie-tmdb-1", "Resumed")], [], [], []) { WatchlistItems = [heat] };
		rig.Cache.Save("https://silo.example", rig.Client.Object.UserId, snapshot, 0).Wait();

		var read = rig.Cache.Get("https://silo.example", rig.Client.Object.UserId).Result.Snapshot!;

		Assert.Equal(["Heat"], read.WatchlistItems.Select(x => x.Name));
		Assert.Equal(heat.Id, read.WatchlistItems[0].Id);
		Assert.Empty(new HomeSnapshot([], [], [], []).WatchlistItems);
	}
}

/// <summary>Nixie 1.12 (B6): every catalog card notes its <c>user_state.in_watchlist</c> on the sign-in's marks (the QA server's recorded card).</summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloWatchlistMapTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silowatchlist-" + Guid.NewGuid().ToString("N"));

	public void Dispose() => TestFolder.Delete(_folder);

	[Fact]
	public void ACardsInWatchlist_IsNoted_AndOneOffIt_ToO()
	{
		var cx = SiloFixtures.Context(_folder);
		var card = JsonNode.Parse(SiloFixtures.Root("catalog-movies-p1").GetProperty("items")[0].GetRawText())!;
		card["user_state"]!["in_watchlist"] = true;
		using var on = JsonDocument.Parse(card.ToJsonString());

		var dto = SiloCatalogMap.Item(on.RootElement, cx)!;
		Assert.True(cx.Watchlist.Of(dto.Id!.Value));

		card["user_state"]!["in_watchlist"] = false;
		using var off = JsonDocument.Parse(card.ToJsonString());
		SiloCatalogMap.Item(off.RootElement, cx);
		Assert.False(cx.Watchlist.Of(dto.Id!.Value));

		card.AsObject().Remove("user_state"); // a card with no profile's state says nothing
		using var none = JsonDocument.Parse(card.ToJsonString());
		var other = new SiloCatalogContext(cx.Ids, cx.Artwork);
		SiloCatalogMap.Item(none.RootElement, other);
		Assert.Null(other.Watchlist.Of(dto.Id!.Value));
	}
}
