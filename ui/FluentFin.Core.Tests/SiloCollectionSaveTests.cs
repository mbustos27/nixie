using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B5): "Save as a Silo collection" (SiloClient.Collections.cs) and the collections list in Silo's own order, against
/// answers shaped as the QA server's (8290, 2026-12-04: <c>POST collections</c> 201 with the collection, <c>PUT collections/{id}/items/{id}</c>
/// 204 with a position, an episode 404 <c>not_found</c>, <c>collections/server</c> in the library's manual order). S4's
/// <see cref="FakeHomeSession"/> answers and counts the requests; the collection cards go through S2's real mapper, so their ids are the
/// app's.
/// </summary>
[Collection(CollectionNamesSerial.Name)] // the collections list is remembered for tidy names (CollectionNames)
public sealed class SiloCollectionSaveTests : IDisposable
{
	private const string Acting = "564f6caf-9315-4506-b50c-17f78cfd7ffb";
	private const string NewId = "4ce363e2-cf90-4518-a01b-0849ddd97df0";
	private readonly string _ids = Path.Combine(Path.GetTempPath(), "nixie-b5-ids-" + Guid.NewGuid().ToString("N"));
	private readonly FakeHomeSession _silo = new();
	private readonly MappedSession _session;
	private readonly CoreListLogger<SiloClient> _log = new();
	private readonly SiloClient _client;

	public SiloCollectionSaveTests()
	{
		_session = new MappedSession(_silo, new SiloCatalogContext(new SiloIds(_ids, "qa-server"), new SiloArtwork()));
		_client = new SiloClient(_log) { HomeSessionForTests = _session, CollectionsProfileForTests = () => Acting };
	}

	public void Dispose()
	{
		CollectionNames.ForgetBoxSets();
		TestFolder.Delete(_ids);
	}

	/// <summary>S4's fake session, with S2's real collection mapper and id map (so a collection's Guid finds its Silo id again).</summary>
	private sealed class MappedSession(FakeHomeSession inner, SiloCatalogContext map) : ISiloHomeSession
	{
		public SiloCatalogContext Map => map;

		public SiloBudget Budget => inner.Budget;

		public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) => inner.SendAsync(method, pathAndQuery, body, cancellationToken);

		public BaseItemDto? Item(JsonElement card, Guid? library) => inner.Item(card, library);

		public BaseItemDto? Collection(JsonElement card) => SiloCatalogMap.Collection(card, map);

		public string? NativeId(Guid id, SiloIdKind kind) => map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => inner.PartOfAsync(itemId, cancellationToken);

		public int SavedTimes { get; private set; }

		public void Saved() => SavedTimes++;
	}

	private static string Json(object value) => JsonSerializer.Serialize(value);

	private static string Problem(string code) => Json(new { type = "https://siloserver.org/docs/api/v2/problems/" + code, title = code, status = 0 });

	private static Guid Item(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);

	// the catalog read that finds a title before a collection is made (the review's Minor 2)
	private static string Check(string contentId) => $"GET /api/v2/catalog/items/{contentId}?image_size=small";

	// createCollection's 201: the QA server's PersonalCollection, its addresses blanked
	private static string Created(string id, string name, int count = 0, bool shared = false, string creator = Acting, string type = "manual") => Json(new Dictionary<string, object?>
	{
		["id"] = id, ["profile_id"] = creator, ["creator_profile_id"] = creator, ["name"] = name, ["description"] = "", ["collection_type"] = type,
		["is_shared"] = shared, ["query_definition"] = new { }, ["sort_config"] = new { }, ["sort_order"] = 1, ["group_id"] = null, ["source_url"] = "",
		["item_count"] = count, ["include_in_server_collections"] = false, ["poster_url"] = "", ["poster_thumbhash"] = "", ["poster_is_collage"] = false,
		["created_at"] = "2026-12-04T16:57:04.000Z", ["updated_at"] = "2026-12-04T16:57:04.000Z",
	});

	private static readonly Guid Matrix = Item("movie-tmdb-603");
	private static readonly Guid Zone = Item("series-tvdb-73587");
	private static readonly Guid Reloaded = Item("movie-tmdb-604");
	private static readonly Guid ZoneEpisode = Item("episode-tvdb-73587-1-2");
	private static readonly Guid NoSiloId = Guid.Parse("00000000-0000-0000-0000-0000000000b5"); // no kind in its first byte: not one of Silo's

	// ---- Save as a Silo collection ----

	[Fact]
	public async Task Save_MakesOneManualCollection_ThenEachTitleAtItsPlace_InOrder()
	{
		_silo.Answer = (method, path, _) => method == HttpMethod.Post && path == "/api/v2/collections" ? new(201, Created(NewId, "Heists")) : new(204);

		var saved = await _client.SaveCollectionAsync("Heists", [Matrix, Zone, Reloaded]);

		// the first title is found in Silo's catalog before anything is made (no empty collection: the review's Minor 2)
		Assert.Equal([Check("movie-tmdb-603"), "POST /api/v2/collections", $"PUT /api/v2/collections/{NewId}/items/movie-tmdb-603",
			$"PUT /api/v2/collections/{NewId}/items/series-tvdb-73587", $"PUT /api/v2/collections/{NewId}/items/movie-tmdb-604"], _silo.Paths);
		Assert.Equal("""{"name":"Heists","collection_type":"manual"}""", _silo.Sent[1].Body);
		Assert.Equal(["""{"position":0}""", """{"position":1}""", """{"position":2}"""], _silo.Sent.Skip(2).Select(x => x.Body));
		Assert.True(saved.Made);
		Assert.False(saved.Stopped);
		Assert.Equal((3, 0, 0), (saved.Added, saved.NotFound, saved.NotSent));
		var set = saved.Collection!;
		Assert.Equal((BaseItemDto_Type.BoxSet, "Heists", 3), (set.Type, set.Name, set.ChildCount));
		// the app's id: S2's map finds it again (its page opens through collections/{id}), as the profile's own
		Assert.Equal(NewId, _session.Map.Ids.ToNative(set.Id!.Value, SiloIdKind.Collection));
		Assert.Equal(("user", (string?)null), _session.Map.CollectionOf(set.Id!.Value)!.Value);
		Assert.True(_session.SavedTimes > 0);
		Assert.Equal(_silo.Sent.Count, _silo.Budget.ThisHour); // every request in the account's budget
	}

	[Fact]
	public async Task Save_TheCollectionIsAskedForOnce_EvenWhenSiloAsksForAPause()
	{
		// createCollection is non_retryable: a retry after a lost answer makes a second collection
		_silo.Answer = (method, _, _) => method == HttpMethod.Post ? new(429, Problem("rate_limited"), TimeSpan.FromSeconds(2)) : new(200, "{}");

		var saved = await _client.SaveCollectionAsync("Heists", [Matrix]);

		Assert.False(saved.Made);
		Assert.Equal(429, saved.Status);
		Assert.Equal([Check("movie-tmdb-603"), "POST /api/v2/collections"], _silo.Paths);
	}

	[Fact]
	public async Task Save_AnEpisode_IsNeverSent_AndWhatSiloDoesntHave_IsLeftOut()
	{
		_silo.Answer = (method, path, _) => method == HttpMethod.Post ? new(201, Created(NewId, "Mixed"))
			: path.EndsWith("/movie-tmdb-604", StringComparison.Ordinal) ? new(404, Problem("not_found")) : new(204);

		var saved = await _client.SaveCollectionAsync("Mixed", [Matrix, ZoneEpisode, NoSiloId, Reloaded, Zone]);

		Assert.DoesNotContain(_silo.Paths, x => x.Contains("episode-", StringComparison.Ordinal));
		// each at its place in the order asked, gaps kept (Silo keeps a position as given and lists by it, the QA server 2026-12-04): a title
		// sent later, or one a save into it adds, lands among them where it belongs (the review's Minor 3)
		Assert.Equal(["""{"position":0}""", """{"position":3}""", """{"position":4}"""], _silo.Sent.Skip(2).Select(x => x.Body));
		Assert.Equal((2, 3, 0), (saved.Added, saved.NotFound, saved.NotSent)); // the episode, the title with no Silo id, the 404
		Assert.False(saved.Stopped);
	}

	[Fact]
	public async Task Save_AShortPause_IsWaitedOut_AndThatTitleIsSentOnceMore()
	{
		var paused = false;
		_silo.Answer = (method, path, _) =>
		{
			if (method == HttpMethod.Post)
			{
				return new(201, Created(NewId, "Heists"));
			}

			if (path.EndsWith("/series-tvdb-73587", StringComparison.Ordinal) && !paused)
			{
				paused = true;
				return new(429, Problem("rate_limited"), TimeSpan.FromSeconds(1)); // Silo didn't take it
			}

			return new(204);
		};

		var saved = await _client.SaveCollectionAsync("Heists", [Matrix, Zone, Reloaded]);

		Assert.Equal((3, 0, 0), (saved.Added, saved.NotFound, saved.NotSent));
		Assert.Equal(2, _silo.Paths.Count(x => x.EndsWith("/series-tvdb-73587", StringComparison.Ordinal)));
		Assert.Contains(TimeSpan.FromSeconds(1) + SiloBudget.Slack, _silo.Waits); // 1.12.2: and the slack
		Assert.EndsWith("""{"position":1}""", _silo.Sent[^1].Body); // at its own place, after the rest
	}

	[Fact]
	public async Task Save_StoppedPartWay_SaysWhatsLeft_AndAddsTheRestIntoTheSameCollection()
	{
		_silo.Answer = (method, path, _) => method == HttpMethod.Post ? new(201, Created(NewId, "Heists"))
			: path.EndsWith("/series-tvdb-73587", StringComparison.Ordinal) ? new(503, Problem("unavailable"), TimeSpan.FromMinutes(2)) : new(204);

		var first = await _client.SaveCollectionAsync("Heists", [Matrix, Zone, Reloaded]);

		Assert.True(first.Made);
		Assert.True(first.Stopped);
		Assert.False(first.Refused); // a pause: Save again adds the rest
		Assert.Equal((1, 0, 2, 503), (first.Added, first.NotFound, first.NotSent, first.StoppedBy));
		Assert.DoesNotContain(_silo.Paths, x => x.EndsWith("/movie-tmdb-604", StringComparison.Ordinal)); // nothing sent after Silo stopped

		// later: the rest, into the same one. What it holds is read, and only what it doesn't hold is sent, each at its place: the first title
		// isn't sent again (the review's Minor 4: Save again went from the first title, and could hit the pause again before the rest)
		_silo.Clock += (long)TimeSpan.FromMinutes(3).TotalMilliseconds;
		_silo.Sent.Clear();
		_silo.Answer = (method, path, _) => (method.Method, path) switch
		{
			("GET", $"/api/v2/collections/{NewId}") => new(200, Created(NewId, "Heists", count: 1)),
			("GET", $"/api/v2/collections/{NewId}/items?limit=200") => new(200, Json(new
			{
				items = new[] { new { collection_id = NewId, media_item_id = "movie-tmdb-603", position = 0, added_at = "2026-12-04T16:57:05.000Z", title = "The Matrix" } },
				page = new { has_more = false },
			})),
			_ => new(204),
		};

		var rest = await _client.SaveCollectionAsync("Heists", [Matrix, Zone, Reloaded], into: first.Collection!.Id);

		Assert.Equal([$"GET /api/v2/collections/{NewId}", $"GET /api/v2/collections/{NewId}/items?limit=200", $"PUT /api/v2/collections/{NewId}/items/series-tvdb-73587",
			$"PUT /api/v2/collections/{NewId}/items/movie-tmdb-604"], _silo.Paths);
		Assert.Equal(["""{"position":1}""", """{"position":2}"""], _silo.Sent.Skip(2).Select(x => x.Body));
		Assert.Equal(first.Collection.Id, rest.Collection!.Id);
		Assert.Equal((2, 1, false), (rest.Added, rest.Held, rest.Stopped));
		Assert.Equal(3, rest.Collection.ChildCount);
	}

	[Fact]
	public async Task Save_OfTitlesSiloDoesntHave_MakesNoCollection()
	{
		// the review's Minor 2: an empty collection was left on Silo. None with a Silo id: nothing asked at all
		var saved = await _client.SaveCollectionAsync("Gone", [NoSiloId, ZoneEpisode]);
		Assert.Equal((false, 404, SiloCollectionSave.NoneFound, 2), (saved.Made, saved.Status, saved.Code, saved.NotFound));
		Assert.Empty(_silo.Sent);

		// all of them 404 in Silo's catalog: read, never made
		_silo.Answer = (method, _, _) => method == HttpMethod.Get ? new(404, Problem("not_found")) : new(201, Created(NewId, "Gone"));
		saved = await _client.SaveCollectionAsync("Gone", [Matrix, NoSiloId, Reloaded]);
		Assert.Equal((false, SiloCollectionSave.NoneFound, 3), (saved.Made, saved.Code, saved.NotFound));
		Assert.Equal([Check("movie-tmdb-603"), Check("movie-tmdb-604")], _silo.Paths);

		// the first found makes it; one before it Silo doesn't have is never sent
		_silo.Sent.Clear();
		_silo.Answer = (method, path, _) => method == HttpMethod.Post ? new(201, Created(NewId, "Some")) : path == Check("movie-tmdb-603")[4..] ? new(404, Problem("not_found")) : new(204);
		saved = await _client.SaveCollectionAsync("Some", [Matrix, Reloaded]);
		Assert.Equal([Check("movie-tmdb-603"), Check("movie-tmdb-604"), "POST /api/v2/collections", $"PUT /api/v2/collections/{NewId}/items/movie-tmdb-604"], _silo.Paths);
		Assert.Equal("""{"position":1}""", _silo.Sent[^1].Body);
		Assert.Equal((true, 1, 1), (saved.Made, saved.Added, saved.NotFound));
	}

	[Theory]
	[InlineData(403, true)]
	[InlineData(401, true)]
	[InlineData(500, false)]
	public async Task Save_StoppedByARefusal_SaysWhichStoppedIt(int status, bool refused)
	{
		// the review's Minor 4: a stop Silo refused (the sign-in ended, the profile may not) isn't one Save again would get past
		_silo.Answer = (method, path, _) => method == HttpMethod.Post ? new(201, Created(NewId, "Heists"))
			: path.EndsWith("/series-tvdb-73587", StringComparison.Ordinal) ? new(status, Problem(status == 403 ? "forbidden" : "internal")) : new(204);

		var saved = await _client.SaveCollectionAsync("Heists", [Matrix, Zone, Reloaded]);

		Assert.Equal((true, 1, 2, status, refused), (saved.Stopped, saved.Added, saved.NotSent, saved.StoppedBy, saved.Refused));
	}

	[Fact]
	public async Task Save_WithNoNativeSession_SendsNothing()
	{
		var client = new SiloClient();

		var saved = await client.SaveCollectionAsync("Heists", [Matrix]);

		Assert.Equal((false, 401), (saved.Made, saved.Status));
		Assert.False(await client.CanSaveAsync());
		Assert.Null(await client.OwnCollectionsAsync());
	}

	[Fact]
	public async Task CanSave_IsTheCapabilities_ReadOncePerSignIn()
	{
		_silo.Answer = (_, _, _) => new(200, Json(new { state = "available", allowed = true, item_reorder = true, contains_item = true }));

		Assert.True(await _client.CanSaveAsync());
		Assert.True(await _client.CanSaveAsync());
		Assert.Equal(["GET /api/v2/collections/capabilities"], _silo.Paths);

		foreach (var (state, allowed) in new[] { ("available", false), ("disabled", true), ("not_configured", true), ("unsupported", true) })
		{
			var silo = new FakeHomeSession { Answer = (_, _, _) => new(200, Json(new { state, allowed })) };
			Assert.False(await new SiloClient { HomeSessionForTests = silo }.CanSaveAsync());
		}

		// one that couldn't be read isn't known (null: Save stays offered, the bug hunt's m7), and is asked again at the next page
		var failing = new FakeHomeSession { Answer = (_, _, _) => new(500, Problem("internal")) };
		var once = new SiloClient { HomeSessionForTests = failing };
		Assert.Null(await once.CanSaveAsync());
		var busy = new FakeHomeSession { Answer = (_, _, _) => new(429, "{}", TimeSpan.FromMinutes(5)) }; // busy, with a long pause
		Assert.Null(await new SiloClient { HomeSessionForTests = busy }.CanSaveAsync());
		failing.Answer = (_, _, _) => new(200, Json(new { state = "available", allowed = true }));
		Assert.True(await once.CanSaveAsync());
	}

	[Fact]
	public async Task OwnCollections_AreTheProfilesManualOnes_NotAnotherProfilesShared()
	{
		_silo.Answer = (_, _, _) => new(200, $$"""{"groups":[],"items":[{{Created("c-mine", "Heists", 3)}},{{Created("c-shared-mine", "Shared by me", 2, shared: true)}},{{Created("c-theirs", "Heists", 4, shared: true, creator: "other-profile")}},{{Created("c-smart", "Smart one", 9, type: "smart")}}]}""");

		var own = await _client.OwnCollectionsAsync();

		Assert.Equal(["Heists", "Shared by me"], own!.Select(x => x.Name));
		Assert.Equal([3, 2], own.Select(x => x.ChildCount ?? -1));
		Assert.Equal(["GET /api/v2/collections"], _silo.Paths);

		// the acting profile not known: only those not shared (another profile's are listed only when shared)
		var unknown = new SiloClient { HomeSessionForTests = _session, CollectionsProfileForTests = () => null };
		Assert.Equal(["Heists"], (await unknown.OwnCollectionsAsync())!.Select(x => x.Name));
	}

	[Fact]
	public void TheCollections_AreTheSiloClients_ThroughTheRouter_AndNoneOnJellyfin()
	{
		var jellyfin = new Mock<IJellyfinClient>().Object;
		var router = new ServerClient(jellyfin, _client);

		Assert.Null(SiloCollections.Of(router)); // until a native sign-in: the Jellyfin client
		Assert.Null(SiloCollections.Of(jellyfin));
		Assert.Same(_client, SiloCollections.Of(_client));
		Assert.True(SiloCollections.Holds(new BaseItemDto { Id = Matrix, Type = BaseItemDto_Type.Movie }));
		Assert.True(SiloCollections.Holds(new BaseItemDto { Id = Zone, Type = BaseItemDto_Type.Series }));
		Assert.False(SiloCollections.Holds(new BaseItemDto { Id = ZoneEpisode, Type = BaseItemDto_Type.Episode }));
		Assert.False(SiloCollections.Holds(new BaseItemDto { Type = BaseItemDto_Type.Movie }));
	}

	// ---- the collections list, in Silo's own order ----

	[Fact]
	public async Task TheCollectionsList_KeepsSilosOwnOrder_NotTheNames()
	{
		// the QA server, 2026-12-04: collections/server follows the library's manual order (the server owner's), here against the names;
		// then the profile's own in its order
		_silo.Answer = (_, path, _) => path switch
		{
			"/api/v2/collections/server" => new(200, Json(new
			{
				libraries = new[]
				{
					new { library_id = "1", library_name = "Movies", total_count = 3, collections = new[]
					{
						new { id = "154914658325629093", title = "ZZZ Late Night", poster_url = "", item_count = 1, poster_is_collage = true },
						new { id = "154570040216177306", title = "Nixie QA Matrix Pair", poster_url = "", item_count = 2, poster_is_collage = true },
						new { id = "154914658375960741", title = "AAA Classics", poster_url = "", item_count = 1, poster_is_collage = true },
					} },
					new { library_id = "2", library_name = "Shows", total_count = 1, collections = new[]
					{
						new { id = "154914658375960999", title = "Best Anthologies", poster_url = "", item_count = 1, poster_is_collage = true },
					} },
				},
			})),
			"/api/v2/collections" => new(200, $$"""{"groups":[],"items":[{{Created("c-2", "Weekend Films", 12)}},{{Created("c-1", "Anime Nights", 3)}}]}"""),
			_ => new(404, Problem("not_found")),
		};

		var sets = await _client.GetBoxSets();

		Assert.Equal(["ZZZ Late Night", "Nixie QA Matrix Pair", "AAA Classics", "Best Anthologies", "Weekend Films", "Anime Nights"], sets!.Items!.Select(x => x.Name));
	}
}

/// <summary>
/// Nixie 1.12 (silo, B5): the Collection page's Save on a native Silo sign-in is "Save as a Silo collection" (<see cref="ISiloCollections"/>):
/// films and shows in the order shown, the earlier save found again, an empty one filled, a stop part way finished, a refusal in Nixie's words,
/// and nothing of the playlists' path asked. A Jellyfin server keeps Save as playlist (CollectionsPageTests).
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloCollectionSavePageTests : IDisposable
{
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<ISiloCollections> _silo;
	private readonly Mock<INavigationServiceCore> _navigation = new();
	private readonly List<(string Name, IReadOnlyList<Guid> Ids, Guid? Into)> _saves = [];
	private readonly Outside.MemoryStore _settings = new();

	static SiloCollectionSavePageTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloCollectionSavePageTests()
	{
		_silo = _client.As<ISiloCollections>(); // before the client is made: it is Silo's (SiloCollections.Of finds it)
		_client.SetupGet(x => x.BaseUrl).Returns("http://silo.example");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000112"));
		_silo.Setup(x => x.CanSaveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
		SavedPlaylists.Settings = () => _settings;
	}

	public void Dispose() => SavedPlaylists.Settings = () => SmartCollectionServices.Settings;

	private static readonly Guid MadeId = SiloIds.Compat(SiloIdKind.Collection, "4ce363e2-cf90-4518-a01b-0849ddd97df0");

	private static BaseItemDto Title(string name, BaseItemDto_Type type) => new() { Id = Guid.NewGuid(), Name = name, Type = type, UserData = new UserItemDataDto() };

	private static BaseItemDto Set(string name, int count) => new() { Id = MadeId, Name = name, Type = BaseItemDto_Type.BoxSet, ChildCount = count, IsFolder = true };

	private void Answers(params SiloCollectionSave[] answers)
	{
		var queue = new Queue<SiloCollectionSave>(answers);
		_silo.Setup(x => x.SaveCollectionAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
			.Callback((string name, IReadOnlyList<Guid> ids, Guid? into, CancellationToken _) => _saves.Add((name, ids, into)))
			.ReturnsAsync(() => queue.Dequeue());
	}

	private GlobalCommands Commands() => new(_navigation.Object, _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());

	private async Task<CollectionViewModel> PageOf(IReadOnlyList<BaseItemDto> items, string id = "pick:highly-rated")
	{
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(items);
		var collection = new SmartCollection(id, SmartCollectionKind.HighlyRated, "Highly rated, not watched", "", false, [.. items.Select(x => x.Id!.Value)]);
		var vm = new CollectionViewModel(_client.Object, Commands());
		await vm.OnNavigatedTo(new NixieCollection(collection));
		return vm;
	}

	private void NothingOfThePlaylists()
	{
		_client.Verify(x => x.CreatePlaylist(It.IsAny<string>(), It.IsAny<IReadOnlyList<Guid>>()), Times.Never);
		_client.Verify(x => x.GetPlaylists(It.IsAny<CancellationToken>()), Times.Never);
		_client.Verify(x => x.IsOwnPlaylist(It.IsAny<Guid>()), Times.Never);
	}

	private static void SiloWords(string words)
	{
		Assert.DoesNotContain("Jellyfin", words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("playlist", words, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task OnSilo_SaveIsASiloCollection_OfTheFilmsAndShows_InTheOrderShown_AndOpensIt()
	{
		var film = Title("Heat", BaseItemDto_Type.Movie);
		var show = Title("The Wire", BaseItemDto_Type.Series);
		var episode = Title("The Target", BaseItemDto_Type.Episode);
		var other = Title("Ronin", BaseItemDto_Type.Movie);
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 3), 201, null, 3, 0, 0));
		var vm = await PageOf([film, show, episode, other]);

		// what the user sees: the button's words and Narrator name, its tip, and the Open link's name
		Assert.True(vm.SavesToSilo);
		Assert.True(vm.OffersSaveAsPlaylist);
		Assert.True(vm.SaveAsPlaylistCommand.CanExecute(null));
		Assert.Equal("Save as a Silo collection", vm.SaveWords);
		Assert.Equal("Open the collection", vm.OpenSavedName);
		Assert.Contains("Silo", vm.SaveTip, StringComparison.Ordinal);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		var (name, ids, into) = Assert.Single(_saves);
		Assert.Equal("Highly rated, not watched", name);
		Assert.Equal(vm.Entries.Select(e => e.Item.Dto).Where(SiloCollections.Holds).Select(x => x.Id!.Value), ids); // as shown, the episode out
		Assert.DoesNotContain(episode.Id!.Value, ids);
		Assert.Null(into);
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”. 1 episode was left out: a Silo collection holds films and shows.", vm.PlaylistMessage);
		Assert.False(vm.CanSaveAsPlaylist); // a second press makes no second copy
		Assert.False(vm.SaveAsPlaylistCommand.CanExecute(null));
		vm.OpenSavedPlaylist();
		_navigation.Verify(x => x.NavigateTo(typeof(CollectionViewModel).FullName!, It.Is<BaseItemDto>(d => d.Id == MadeId && d.Type == BaseItemDto_Type.BoxSet), It.IsAny<bool>()));
		Assert.Equal(MadeId.ToString("N"), _settings.Values[SavedPlaylists.SettingKey]![SavedPlaylists.KeyOf(SessionInfo.ServerId, vm.JellyfinClient.UserId, "pick:highly-rated")]!.GetValue<string>());
		NothingOfThePlaylists();
		SiloWords(vm.PlaylistMessage);
		SiloWords(vm.SaveWords + vm.SaveTip + vm.OpenSavedName);
	}

	[Fact]
	public async Task OnSilo_ShowsOnly_AreOffered_EpisodesOnly_AreNot()
	{
		// a show is one title in a Silo collection (not every episode, as a playlist would take it): Unfinished series can be saved
		var shows = await PageOf([Title("The Wire", BaseItemDto_Type.Series), Title("Treme", BaseItemDto_Type.Series)]);
		Assert.True(shows.OffersSaveAsPlaylist);
		Assert.True(shows.CanSaveAsPlaylist);

		var episodes = await PageOf([Title("The Target", BaseItemDto_Type.Episode)]);
		Assert.False(episodes.OffersSaveAsPlaylist);
		Assert.False(episodes.SaveAsPlaylistCommand.CanExecute(null));
		await episodes.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Empty(_saves);
		SiloWords(CollectionViewModel.SiloEpisodesOnlyText);
	}

	// the 1.12 bug hunt's m7: a busy Silo (capabilities not read) hid the Save button and the "saved part way" note
	[Fact]
	public async Task OnSilo_WhereItCouldntBeReadWhetherTheProfileMayMakeCollections_SaveIsOffered_AndItsOwnWordsSpeak()
	{
		_silo.Setup(x => x.CanSaveAsync(It.IsAny<CancellationToken>())).ReturnsAsync((bool?)null);
		Answers(new SiloCollectionSave(null, 429, "paused", 0, 0, 0));

		var vm = await PageOf([Title("Heat", BaseItemDto_Type.Movie)]);

		Assert.True(vm.OffersSaveAsPlaylist);
		Assert.True(vm.CanSaveAsPlaylist);
		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Single(_saves);
		Assert.Equal($"{LoadMessages.ServerName()} is busy. Try again in a few minutes.", vm.PlaylistMessage);
		Assert.True(vm.CanSaveAsPlaylist);
	}

	[Fact]
	public async Task OnSilo_ASaveLeftPartWay_IsSaid_WhenItCouldntBeReadWhetherTheProfileMayMakeCollections()
	{
		var films = Enumerable.Range(0, 3).Select(i => Title($"Film {i}", BaseItemDto_Type.Movie)).ToList();
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 2, StoppedBy: 503));
		var first = await PageOf(films);
		await first.SaveAsPlaylistCommand.ExecuteAsync(null);

		_silo.Setup(x => x.CanSaveAsync(It.IsAny<CancellationToken>())).ReturnsAsync((bool?)null); // Silo busy when the page opens again
		var again = await PageOf(films);

		Assert.Equal("Part of “Highly rated, not watched” is in your Silo collections. Press Save as a Silo collection to add the rest.", again.PlaylistMessage);
		Assert.True(again.CanSaveAsPlaylist);
	}

	[Fact]
	public async Task OnSilo_WhereTheProfileMayNotMakeCollections_SaveIsNotOffered()
	{
		_silo.Setup(x => x.CanSaveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

		var vm = await PageOf([Title("Heat", BaseItemDto_Type.Movie)]);

		Assert.True(vm.State.IsLoaded);
		Assert.False(vm.OffersSaveAsPlaylist);
		Assert.False(vm.CanSaveAsPlaylist);
		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Empty(_saves);
	}

	[Fact]
	public async Task OnSilo_TheEarlierSave_IsFoundByItsId_RenamedOrNot_AndAnEmptyOneIsFilled()
	{
		var films = new[] { Title("Heat", BaseItemDto_Type.Movie), Title("Ronin", BaseItemDto_Type.Movie) };
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 2), 201, null, 2, 0, 0), new SiloCollectionSave(Set("Highly rated, not watched", 2), 201, null, 2, 0, 0));
		var first = await PageOf(films);
		await first.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Single(_saves);

		// opened again: renamed in Silo's app; another profile's shared one of the old name is never listed as own
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Set("Neo night", 2)]);
		var again = await PageOf(films);
		await again.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Single(_saves);
		Assert.Equal("Already in your Silo collections as “Neo night”.", again.PlaylistMessage);
		Assert.Equal(MadeId, again.SavedPlaylist?.Id);
		Assert.False(again.CanSaveAsPlaylist);

		// found empty (its titles' answer was lost): filled, not made again
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Set("Neo night", 0)]);
		var empty = await PageOf(films);
		await empty.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Equal(2, _saves.Count);
		Assert.Equal(MadeId, _saves[1].Into);
		NothingOfThePlaylists();
	}

	// 1.23.9 (the shipped-feature review's 8): saved before, and the list that says whether it is still there couldn't be read: Save made a
	// second collection. Nothing is sent, it says it couldn't check, and Save stays on; once the list is read it finds the first
	[Fact]
	public async Task OnSilo_SavedBefore_AndTheListCantBeRead_SendsNothing_SaysItCouldntCheck_AndLeavesSaveOn()
	{
		var films = new[] { Title("Heat", BaseItemDto_Type.Movie), Title("Ronin", BaseItemDto_Type.Movie) };
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 2), 201, null, 2, 0, 0), new SiloCollectionSave(Set("Highly rated, not watched", 2), 201, null, 2, 0, 0));
		var first = await PageOf(films);
		await first.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Single(_saves);

		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null); // refused, or no answer
		var again = await PageOf(films);
		await again.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Single(_saves); // no second collection
		Assert.Equal("Nixie couldn't check whether “Highly rated, not watched” is already in your Silo collections, so nothing was saved. Press Save as a Silo collection to try again.",
			again.PlaylistMessage);
		Assert.True(again.CanSaveAsPlaylist);
		Assert.True(again.OffersSaveAsPlaylist);

		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Set("Highly rated, not watched", 2)]);
		await again.SaveAsPlaylistCommand.ExecuteAsync(null); // the same button, once the list is read
		Assert.Single(_saves);
		Assert.Equal("Already in your Silo collections as “Highly rated, not watched”.", again.PlaylistMessage);
	}

	// never saved before: a list that can't be read doesn't stop the first save (as before)
	[Fact]
	public async Task OnSilo_NeverSavedBefore_AndTheListCantBeRead_StillSaves()
	{
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null);
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 0));
		var vm = await PageOf([Title("Heat", BaseItemDto_Type.Movie)]);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Single(_saves);
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”.", vm.PlaylistMessage);
	}

	[Fact]
	public async Task OnSilo_AnEmptyOwnCollectionOfThatName_IsTheEarlierSave_AndIsFilled()
	{
		// a save whose answer was lost (made, no titles yet): the profile's own of the same name, ignoring case and the edges' spaces
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Set(" highly rated, NOT watched ", 0)]);
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 0));
		var vm = await PageOf([Title("Heat", BaseItemDto_Type.Movie)]);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(MadeId, Assert.Single(_saves).Into);
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”.", vm.PlaylistMessage);
	}

	// the 1.12 bug hunt's m6: a different same-named collection made in Silo's own app gave "Already in your Silo collections", and Open
	// opened it; the titles shown were never saved
	[Fact]
	public async Task OnSilo_AnOwnCollectionOfThatName_ThatHoldsTitles_IsAnotherOne_AndANewOneIsMade()
	{
		var other = new BaseItemDto { Id = Guid.NewGuid(), Name = "Highly rated, not watched", Type = BaseItemDto_Type.BoxSet, ChildCount = 5, IsFolder = true };
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([other]);
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 0));
		var heat = Title("Heat", BaseItemDto_Type.Movie);
		var vm = await PageOf([heat]);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		var save = Assert.Single(_saves);
		Assert.Null(save.Into); // a new one, never the other's
		Assert.Equal([heat.Id!.Value], save.Ids);
		Assert.Equal(MadeId, vm.SavedPlaylist?.Id); // Open opens the one made
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”.", vm.PlaylistMessage);
	}

	[Fact]
	public async Task OnSilo_ARefusal_IsSaidInNixiesWords_AndSaveStaysOn()
	{
		Answers(new SiloCollectionSave(null, 403, "forbidden", 0, 0, 0), new SiloCollectionSave(null, 0, null, 0, 0, 0), new SiloCollectionSave(null, 429, "paused", 0, 0, 0));
		var vm = await PageOf([Title("Heat", BaseItemDto_Type.Movie)]);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Contains("doesn't let this profile make collections. Only the server's owner can change that.", vm.PlaylistMessage, StringComparison.Ordinal);
		Assert.True(vm.CanSaveAsPlaylist);
		Assert.Null(vm.SavedPlaylist);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.StartsWith("Couldn't reach ", vm.PlaylistMessage, StringComparison.Ordinal);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.EndsWith(" is busy. Try again in a few minutes.", vm.PlaylistMessage, StringComparison.Ordinal);
		Assert.True(vm.CanSaveAsPlaylist);

		foreach (var status in new[] { 0, 200, 201, 401, 403, 404, 409, 422, 429, 500, 503 })
		{
			var words = CollectionViewModel.SiloRefusal(status);
			SiloWords(words);
			Assert.DoesNotContain("administrator", words, StringComparison.OrdinalIgnoreCase);
		}
	}

	[Fact]
	public async Task OnSilo_StoppedPartWay_SaveAgainAddsTheRest_IntoTheSameCollection()
	{
		var films = Enumerable.Range(0, 3).Select(i => Title($"Film {i}", BaseItemDto_Type.Movie)).ToList();
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 2), new SiloCollectionSave(Set("Highly rated, not watched", 3), 201, null, 3, 0, 0));
		var vm = await PageOf(films);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.StartsWith("Saved 1 of 3 titles to your Silo collections as “Highly rated, not watched”.", vm.PlaylistMessage, StringComparison.Ordinal);
		Assert.EndsWith("press Save as a Silo collection again to add the rest.", vm.PlaylistMessage, StringComparison.Ordinal);
		Assert.True(vm.CanSaveAsPlaylist); // the way on: Save again
		Assert.Equal(MadeId, vm.SavedPlaylist?.Id); // and what was saved opens meanwhile

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(2, _saves.Count);
		Assert.Equal(MadeId, _saves[1].Into);
		_silo.Verify(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>()), Times.Once); // the second press knows its collection
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”.", vm.PlaylistMessage);
		Assert.False(vm.CanSaveAsPlaylist);
	}

	[Fact]
	public async Task OnSilo_TheOneToFill_RemovedInSilo_IsForgotten_AndTheNextSaveMakesANewOne()
	{
		// stopped part way, then removed in Silo's app before Save again: its 404 is said plainly, and the next press makes a new one
		// (it asked the removed one again and again)
		var films = Enumerable.Range(0, 3).Select(i => Title($"Film {i}", BaseItemDto_Type.Movie)).ToList();
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 2), new SiloCollectionSave(null, 404, "not_found", 0, 0, 0),
			new SiloCollectionSave(Set("Highly rated, not watched", 3), 201, null, 3, 0, 0));
		var vm = await PageOf(films);
		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(MadeId, _saves[1].Into);
		Assert.Equal("“Highly rated, not watched” isn't in your Silo collections any more. Press Save as a Silo collection to make it again.", vm.PlaylistMessage);
		Assert.Null(vm.SavedPlaylist); // no Open link to a removed one
		Assert.True(vm.CanSaveAsPlaylist);
		Assert.False(_settings.Values.TryGetValue(SavedPlaylists.SettingKey, out var kept) && kept is System.Text.Json.Nodes.JsonObject map && map.Count > 0);
		Assert.False(_settings.Values.TryGetValue(SavedPlaylists.UnfinishedKey, out var left) && left is System.Text.Json.Nodes.JsonObject marks && marks.Count > 0);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(3, _saves.Count);
		Assert.Null(_saves[2].Into);
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”.", vm.PlaylistMessage);
	}

	[Fact]
	public async Task OnSilo_StoppedPartWay_TheRestIsAdded_AfterLeavingThePage_AndAfterARestart()
	{
		// the review's Major: Silo stopped part way and the page said "press Save again"; the user left the page (or restarted Nixie), and
		// Save then said "Already in your Silo collections": the rest were never added. The save left part way is kept on this PC
		var films = Enumerable.Range(0, 3).Select(i => Title($"Film {i}", BaseItemDto_Type.Movie)).ToList();
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 2, StoppedBy: 503),
			new SiloCollectionSave(Set("Highly rated, not watched", 3), 201, null, 2, 0, 0, Held: 1));
		var first = await PageOf(films);
		await first.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.True(first.CanSaveAsPlaylist);

		// left and opened again (a new page; Nixie restarted: the same settings, nothing else kept): its own list finds it, holding 1
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Set("Highly rated, not watched", 1)]);
		var again = await PageOf(films);

		Assert.Equal("Part of “Highly rated, not watched” is in your Silo collections. Press Save as a Silo collection to add the rest.", again.PlaylistMessage);
		Assert.True(again.CanSaveAsPlaylist);
		Assert.True(again.SaveAsPlaylistCommand.CanExecute(null));
		SiloWords(again.PlaylistMessage);

		await again.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(2, _saves.Count);
		Assert.Equal(MadeId, _saves[1].Into); // the rest into the same one, never "Already in"
		Assert.Equal("Saved to your Silo collections as “Highly rated, not watched”.", again.PlaylistMessage);
		Assert.False(again.CanSaveAsPlaylist);
		Assert.False(_settings.Values[SavedPlaylists.UnfinishedKey] is System.Text.Json.Nodes.JsonObject { Count: > 0 }); // finished: the mark is gone

		// and once finished, opened again: no "part of", and Save finds it whole
		_silo.Setup(x => x.OwnCollectionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([Set("Highly rated, not watched", 3)]);
		var done = await PageOf(films);
		Assert.Equal("", done.PlaylistMessage);
		await done.SaveAsPlaylistCommand.ExecuteAsync(null);
		Assert.Equal(2, _saves.Count);
		Assert.Equal("Already in your Silo collections as “Highly rated, not watched”.", done.PlaylistMessage);
	}

	[Theory]
	[InlineData(403, "refused the rest: this profile isn't allowed to add titles to it. Only the server's owner can change that.")]
	[InlineData(401, "refused the rest because your sign-in has ended. Sign in again to add them.")]
	public async Task OnSilo_StoppedByARefusal_SaysSiloRefused_AndOffersNoSaveAgain(int status, string ending)
	{
		// the review's Minor 4: a stop Silo refused isn't "press Save again" (it would be refused too)
		var films = Enumerable.Range(0, 3).Select(i => Title($"Film {i}", BaseItemDto_Type.Movie)).ToList();
		Answers(new SiloCollectionSave(Set("Highly rated, not watched", 1), 201, null, 1, 0, 2, StoppedBy: status));
		var vm = await PageOf(films);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.StartsWith("Saved 1 of 3 titles to your Silo collections as “Highly rated, not watched”. ", vm.PlaylistMessage, StringComparison.Ordinal);
		Assert.EndsWith(ending, vm.PlaylistMessage, StringComparison.Ordinal);
		Assert.DoesNotContain("press", vm.PlaylistMessage, StringComparison.OrdinalIgnoreCase);
		Assert.False(vm.CanSaveAsPlaylist);
		Assert.False(vm.SaveAsPlaylistCommand.CanExecute(null));
		Assert.Equal(MadeId, vm.SavedPlaylist?.Id); // what was saved opens
		SiloWords(vm.PlaylistMessage);

		// kept: when the page next opens (signed in again, or allowed since), Save adds the rest
		var next = await PageOf(films);
		Assert.True(next.CanSaveAsPlaylist);
		Assert.StartsWith("Part of ", next.PlaylistMessage, StringComparison.Ordinal);
	}

	[Fact]
	public async Task OnSilo_NothingSiloHas_SaysNothingWasSaved()
	{
		// the review's Minor 2: Silo has none of the titles: nothing made, nothing kept, said plainly
		Answers(new SiloCollectionSave(null, 404, SiloCollectionSave.NoneFound, 0, 2, 0));
		var vm = await PageOf([Title("Heat", BaseItemDto_Type.Movie), Title("Ronin", BaseItemDto_Type.Movie)]);

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal($"Nothing was saved: {LoadMessages.ServerName()} couldn't find any of these titles.", vm.PlaylistMessage);
		Assert.Null(vm.SavedPlaylist);
		Assert.True(vm.CanSaveAsPlaylist);
		Assert.False(_settings.Values.ContainsKey(SavedPlaylists.SettingKey));
		SiloWords(vm.PlaylistMessage);
	}

	[Fact]
	public void TheSavedWords_SayTheCapAndWhatSiloCouldntFind()
	{
		var made = Set("Big", 200);
		var capped = CollectionViewModel.SiloSavedText("Big", new SiloCollectionSave(made, 201, null, 198, 2, 0), 200, 450, 3);
		Assert.Equal("Saved the first 200 of 450 titles to your Silo collections as “Big”: a collection from Nixie holds 200 at most. 2 titles weren't added: "
			+ LoadMessages.ServerName() + " couldn't find them. 3 episodes were left out: a Silo collection holds films and shows.", capped);
		var none = CollectionViewModel.SiloSavedText("Gone", new SiloCollectionSave(Set("Gone", 0), 201, null, 0, 2, 0), 2, 2, 0);
		Assert.StartsWith("Made “Gone” in your Silo collections, but ", none, StringComparison.Ordinal);
		SiloWords(capped + none);
	}

	// ---- the 1.12 review's Major (B4 x B5): the save runs as the cards do, "My rating" too

	private static BaseItemDto Dated(string name, int year, int addedDay, BaseItemDto_Type type = BaseItemDto_Type.Movie) => new()
	{
		Id = Guid.NewGuid(), Name = name, SortName = name, Type = type, ProductionYear = year, PremiereDate = new DateTimeOffset(year, 6, 1, 0, 0, 0, TimeSpan.Zero),
		DateCreated = new DateTimeOffset(2026, 11, addedDay, 0, 0, 0, TimeSpan.Zero), UserData = new UserItemDataDto(),
	};

	private async Task<CollectionViewModel> RatedPageOf(IReadOnlyList<BaseItemDto> items, IMyRatings ratings)
	{
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(items);
		var collection = new SmartCollection("micro:b45-" + Guid.NewGuid().ToString("N"), SmartCollectionKind.MicroGenre, "Slow Burn Crime", "", false, [.. items.Select(x => x.Id!.Value)]);
		var vm = new CollectionViewModel(_client.Object, Commands(), ratings);
		await vm.OnNavigatedTo(new NixieCollection(collection));
		return vm;
	}

	private string SavedNames(IReadOnlyList<BaseItemDto> items) => string.Join(" | ", _saves.Single().Ids.Select(id => items.Single(x => x.Id == id).Name));

	[Fact]
	public async Task OnSilo_MyRating_IsSavedHighestFirst_AsShown_TheReviewersRepro()
	{
		// the reviewer's repro: the page showed Charlie (10), Bravo (6), Alpha (2); Silo got Alpha, Bravo, Charlie, and Save again said "Already in…"
		var alpha = Dated("Alpha", 2001, 3);
		var bravo = Dated("Bravo", 2002, 2);
		var charlie = Dated("Charlie", 2003, 1);
		var ratings = new MyRatingOrderTests.Ratings();
		ratings.Of[alpha.Id!.Value] = 2;
		ratings.Of[bravo.Id!.Value] = 6;
		ratings.Of[charlie.Id!.Value] = 10;
		Answers(new SiloCollectionSave(Set("Slow Burn Crime", 3), 201, null, 3, 0, 0));
		BaseItemDto[] items = [alpha, bravo, charlie];
		var vm = await RatedPageOf(items, ratings);
		vm.SetOrder(CollectionOrder.MyRating);
		Assert.Equal(["Charlie", "Bravo", "Alpha"], vm.Entries.Select(x => x.Item.Dto.Name));

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal("Charlie | Bravo | Alpha", SavedNames(items));
	}

	[Fact]
	public async Task OnSilo_MyRating_Turned_IsSavedLowestFirst_TheUnratedStillLast_AsShown()
	{
		var alpha = Dated("Alpha", 2001, 3);
		var bravo = Dated("Bravo", 2002, 2);
		var charlie = Dated("Charlie", 2003, 1);
		var aardvark = Dated("Aardvark", 2000, 4); // not rated: last either way (sorted by name it would come first)
		var ratings = new MyRatingOrderTests.Ratings();
		ratings.Of[alpha.Id!.Value] = 2;
		ratings.Of[bravo.Id!.Value] = 6;
		ratings.Of[charlie.Id!.Value] = 10;
		Answers(new SiloCollectionSave(Set("Slow Burn Crime", 4), 201, null, 4, 0, 0));
		BaseItemDto[] items = [aardvark, alpha, bravo, charlie];
		var vm = await RatedPageOf(items, ratings);
		vm.SetOrder(CollectionOrder.MyRating);
		vm.ToggleDirection();
		Assert.Equal(["Alpha", "Bravo", "Charlie", "Aardvark"], vm.Entries.Select(x => x.Item.Dto.Name));

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal("Alpha | Bravo | Charlie | Aardvark", SavedNames(items));
	}

	[Theory]
	[InlineData(CollectionOrder.Collection, false)]
	[InlineData(CollectionOrder.Collection, true)]
	[InlineData(CollectionOrder.ReleaseDate, false)]
	[InlineData(CollectionOrder.ReleaseDate, true)]
	[InlineData(CollectionOrder.Name, false)]
	[InlineData(CollectionOrder.Name, true)]
	[InlineData(CollectionOrder.DateAdded, false)]
	[InlineData(CollectionOrder.DateAdded, true)]
	[InlineData(CollectionOrder.MyRating, false)]
	[InlineData(CollectionOrder.MyRating, true)]
	public async Task OnSilo_EveryOrder_EitherWay_IsSavedAsTheCardsRun(CollectionOrder order, bool turned)
	{
		// each key puts these in a different order: by name, by year, by the day added and by the stars all differ; one undated, one not rated
		BaseItemDto[] items =
		[
			Dated("Delta", 1999, 5), Dated("Bravo", 2010, 1), Dated("Echo", 2004, 9), Dated("Alpha", 2020, 3),
			new() { Id = Guid.NewGuid(), Name = "Charlie", SortName = "Charlie", Type = BaseItemDto_Type.Series, DateCreated = new DateTimeOffset(2026, 11, 7, 0, 0, 0, TimeSpan.Zero), UserData = new UserItemDataDto() },
			Dated("Foxtrot", 2001, 2, BaseItemDto_Type.Episode), // shown, never saved (a Silo collection holds films and shows)
		];
		var ratings = new MyRatingOrderTests.Ratings();
		int[] stars = [3, 9, 0, 7, 5, 1];
		foreach (var (item, rating) in items.Zip(stars).Where(x => x.Second > 0))
		{
			ratings.Of[item.Id!.Value] = rating;
		}

		Answers(new SiloCollectionSave(Set("Slow Burn Crime", 5), 201, null, 5, 0, 0));
		var vm = await RatedPageOf(items, ratings);
		vm.SetOrder(order);
		if (turned)
		{
			vm.ToggleDirection();
		}

		var shown = vm.Entries.Select(x => x.Item.Dto).ToList();
		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(shown.Where(SiloCollections.Holds).Select(x => x.Id!.Value), _saves.Single().Ids);
		Assert.Equal(5, _saves.Single().Ids.Count);
	}

	[Fact]
	public async Task OnJellyfin_SaveAsPlaylist_StillRunsAsTheCardsDo()
	{
		// the Jellyfin path shares the order (the same helper); "My rating" is never offered there, so its save is as in 1.11.2
		var jellyfin = new Mock<IJellyfinClient>();
		jellyfin.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		BaseItemDto[] items = [Dated("Delta", 1999, 5), Dated("Bravo", 2010, 1), Dated("Alpha", 2020, 3)];
		jellyfin.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(items);
		jellyfin.Setup(x => x.GetPlaylists(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		IReadOnlyList<Guid>? sent = null;
		jellyfin.Setup(x => x.CreatePlaylist(It.IsAny<string>(), It.IsAny<IReadOnlyList<Guid>>()))
			.Callback((string _, IReadOnlyList<Guid> ids) => sent = ids).ReturnsAsync(new PlaylistCreation(Guid.NewGuid(), 200, null));
		var vm = new CollectionViewModel(jellyfin.Object, new GlobalCommands(_navigation.Object, jellyfin.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>()), new MyRatingOrderTests.Ratings { Offered = false });
		await vm.OnNavigatedTo(new NixieCollection(new SmartCollection("micro:b45j-" + Guid.NewGuid().ToString("N"), SmartCollectionKind.MicroGenre, "Picks", "", false, [.. items.Select(x => x.Id!.Value)])));
		vm.SetOrder(CollectionOrder.MyRating); // not offered: the collection's own order
		vm.SetOrder(CollectionOrder.ReleaseDate);
		vm.ToggleDirection();

		await vm.SaveAsPlaylistCommand.ExecuteAsync(null);

		Assert.Equal(["Alpha", "Bravo", "Delta"], vm.Entries.Select(x => x.Item.Dto.Name));
		Assert.Equal(vm.Entries.Select(x => x.Item.Dto.Id!.Value), sent);
	}

	[Fact]
	public async Task OnJellyfin_SaveIsStillSaveAsPlaylist()
	{
		var jellyfin = new Mock<IJellyfinClient>();
		jellyfin.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		var film = Title("Heat", BaseItemDto_Type.Movie);
		jellyfin.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([film]);
		var vm = new CollectionViewModel(jellyfin.Object, new GlobalCommands(_navigation.Object, jellyfin.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>()));
		await vm.OnNavigatedTo(new NixieCollection(new SmartCollection("pick:x", SmartCollectionKind.HighlyRated, "Picks", "", false, [film.Id!.Value])));

		Assert.False(vm.SavesToSilo);
		Assert.Equal("Save as playlist", vm.SaveWords);
		Assert.Equal("Open the playlist", vm.OpenSavedName);
		Assert.Equal("Save as a playlist of your own on the server. Only you can see it.", vm.SaveTip); // 1.13 (clear)
		Assert.True(vm.OffersSaveAsPlaylist);
	}
}

/// <summary>
/// Nixie 1.12 (silo, B5): the Collections page shows Silo's collections in Silo's own order (the server owner's, then the profile's), in
/// the row and in its See all, whose direction button says so ("First to last", not "A to Z"). A Jellyfin server's sets stay A to Z.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloCollectionsOrderPageTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-b5-order-" + Guid.NewGuid().ToString("N"));
	private readonly System.Reactive.Subjects.Subject<Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;

	static SiloCollectionsOrderPageTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloCollectionsOrderPageTests() => _homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);

	public void Dispose()
	{
		CollectionNames.ForgetBoxSets();
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private static BaseItemDto Set(string name) => new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.BoxSet, ChildCount = 2, UserData = new UserItemDataDto { UnplayedItemCount = 2 } };

	private async Task<CollectionsViewModel> Open(bool silo, CollectionsPlace place)
	{
		var client = new Mock<IJellyfinClient>();
		if (silo)
		{
			client.As<ISiloCollections>();
		}

		client.SetupGet(x => x.BaseUrl).Returns("http://silo.example");
		client.SetupGet(x => x.UserId).Returns(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000b05"));
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies]);
		client.Setup(x => x.GetUserViews()).ReturnsAsync([movies]);
		client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		client.Setup(x => x.GetLibraryPeoplePage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		// as GetBoxSets answers: Silo's own order on Silo (here against the names)
		client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Set("ZZZ Late Night"), Set("Matrix Pair"), Set("AAA Classics")] });
		client.Setup(x => x.GetPlaylists(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		var index = new LibraryIndex(client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System);
		var store = new SmartCollectionStore(client.Object, _homeCache, Path.Combine(_folder, "SmartCollections"), new CoreListLogger<SmartCollectionStore>());
		var commands = new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());
		var vm = new CollectionsViewModel(client.Object, commands, index, store);
		await vm.OnNavigatedTo(place);
		await vm.Reading;
		return vm;
	}

	[Fact]
	public async Task OnSilo_TheServersRowAndItsSeeAll_RunInSilosOwnOrder_AndSaySo()
	{
		var row = await Open(silo: true, new CollectionsPlace(CollectionsSection.All));
		Assert.Equal(["ZZZ Late Night", "Matrix Pair", "AAA Classics"], row.Rows.Single(r => r.Section == CollectionsSection.Server).Tiles.Select(x => x.Title));

		var grid = await Open(silo: true, new CollectionsPlace(CollectionsSection.Server, null, SeeAll: true));
		Assert.Equal(["ZZZ Late Night", "Matrix Pair", "AAA Classics"], grid.GridTiles.Select(x => x.Title));
		Assert.Equal(OrderRuns.FirstToLast, grid.GridRuns);
		Assert.Equal("First to last", grid.GridDirectionWords);
		Assert.Equal("First to last, switch to last to first", grid.GridDirectionName);

		// on Jellyfin the server's sets are A to Z (its list comes by name)
		var jellyfin = await Open(silo: false, new CollectionsPlace(CollectionsSection.Server, null, SeeAll: true));
		Assert.Equal(OrderRuns.AToZ, jellyfin.GridRuns);
	}
}
