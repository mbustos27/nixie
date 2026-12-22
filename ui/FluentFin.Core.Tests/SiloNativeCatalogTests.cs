using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B1): Silo's native catalog in the library index. The native titles are tied to the index's by provider ids (TMDb,
/// TheTVDB, IMDb; kind first), their facts laid over the Jellyfin fields (keywords, networks, critics and audience, ratings, box sets), read
/// whole at most once a day per server and user and as what was added otherwise, under the account's one request budget.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloNativeCatalogTests : IDisposable
{
	private static readonly Guid MoviesId = Guid.Parse("aaaaaaaa-1111-0000-0000-000000000110");
	private static readonly Guid ShowsId = Guid.Parse("aaaaaaaa-2222-0000-0000-000000000110");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silo110-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly List<BaseItemDto> _titles;
	private readonly FakeCatalog _catalog = new();

	static SiloNativeCatalogTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloNativeCatalogTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_client.SetupGet(x => x.BaseUrl).Returns("http://silo-layer");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000110"));
		// 300 films (Tmdb i), 30 shows (Tvdb 5000 + i), as Silo's Jellyfin layer sends them: no tags, countries as codes
		_titles = [.. Enumerable.Range(0, 300).Select(Film), .. Enumerable.Range(0, 30).Select(Show)];
		var movies = new BaseItemDto { Id = MoviesId, Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		var shows = new BaseItemDto { Id = ShowsId, Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies, shows]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync("330:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto library, int start, int limit, bool total, CancellationToken _) =>
			{
				var mine = _titles.Where(x => (x.Type == BaseItemDto_Type.Movie) == (library.Id == MoviesId)).ToList();
				return new BaseItemDtoQueryResult { Items = [.. mine.Skip(start).Take(limit)], TotalRecordCount = total ? mine.Count : null };
			});
		_client.Setup(x => x.GetPlayedEpisodesPage(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		_client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetPlaylists(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		for (var i = 0; i < 300; i++)
		{
			_catalog.Add(NativeFilm(i));
		}

		for (var i = 0; i < 30; i++)
		{
			_catalog.Add(NativeShow(i));
		}
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private static Guid FilmId(int i) => Guid.Parse($"{i:D8}-0110-0000-0000-000000000000");

	private static Guid ShowId(int i) => Guid.Parse($"{i:D8}-0110-0000-0000-000000000001");

	private static BaseItemDto Film(int i) => new()
	{
		Id = FilmId(i),
		Name = $"Film {i:D3}",
		Type = BaseItemDto_Type.Movie,
		ProductionYear = 1960 + (i % 60),
		Genres = ["Drama"],
		Tags = [],
		ProductionLocations = [i % 3 == 0 ? "JP" : "US"],
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = $"{1000 + i}", ["Imdb"] = $"tt{9000000 + i}" } },
		UserData = new UserItemDataDto { Played = i < 10, PlayCount = i < 10 ? 1 : 0, LastPlayedDate = i < 10 ? DateTimeOffset.UtcNow.AddDays(-i) : null },
	};

	private static BaseItemDto Show(int i) => new()
	{
		Id = ShowId(i),
		Name = $"Show {i:D3}",
		Type = BaseItemDto_Type.Series,
		ProductionYear = 2000 + i,
		Genres = ["Drama"],
		Tags = [],
		Studios = [new NameGuidPair { Name = "Some Studio" }],
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tvdb"] = $"{5000 + i}" } },
		UserData = new UserItemDataDto { Played = false },
	};

	// the native cards: a film's TMDb id in its content id; a third with "heist" (matchable) and junk keywords, critics on every fifth
	private static JsonObject NativeFilm(int i) => new()
	{
		["content_id"] = $"movie-tmdb-{1000 + i}",
		["type"] = "movie",
		["title"] = $"Film {i:D3}",
		["keywords"] = new JsonArray([.. (i % 3 == 0 ? new[] { "heist", "duringcreditsstinger", "bank" } : new[] { "friendship" }).Select(x => (JsonNode)x)]),
		["genres"] = new JsonArray("Drama"),
		["rating_tmdb"] = 6.5 + (i % 30) / 10.0,
		["rating_rt_critic"] = i % 5 == 0 ? 90 : null,
		["rating_rt_audience"] = i % 5 == 0 ? 80 : null,
		["tmdb_id"] = i % 2 == 0 ? $"{1000 + i}" : null, // half the cards leave the id out: the content id gives it
		["runtime"] = 100,
		["added_at"] = DateTimeOffset.Parse("2026-11-01T00:00:00Z").AddHours(i).ToString("O"),
	};

	private static JsonObject NativeShow(int i) => new()
	{
		["content_id"] = $"series-tvdb-{5000 + i}",
		["type"] = "series",
		["title"] = $"Show {i:D3}",
		["keywords"] = new JsonArray("anthology"),
		["networks"] = new JsonArray(i % 2 == 0 ? "HBO" : "BBC One"),
		["tvdb_id"] = $"{5000 + i}",
		["added_at"] = DateTimeOffset.Parse("2026-10-01T00:00:00Z").AddMinutes(i).ToString("O"),
	};

	/// <summary>Silo's native catalog as the contract pages it: newest first, an opaque cursor, 200 a page; box sets by a film's content id.</summary>
	private sealed class FakeCatalog
	{
		private readonly Lock _lock = new();
		private readonly List<JsonObject> _items = [];
		public readonly Dictionary<string, (string Id, string Title, string[] Members)> BoxSets = new(StringComparer.Ordinal);
		public int CatalogPages;
		public int WithTotal; // pages asked with their count (no skip_total)
		public HashSet<string> Unknown { get; } = new(StringComparer.Ordinal); // content ids Silo answers 404 for
		public int BoxSetAsks;
		public int LibraryAsks; // listUserLibraries
		// listUserLibraries' answer (box_sets_enabled per library); null: the route isn't there (404, an older Silo)
		public string? Libraries = """{"items":[{"id":"l1","name":"Movies","type":"movies","sort_order":0,"box_sets_enabled":true},{"id":"l2","name":"Shows","type":"series","sort_order":1,"box_sets_enabled":false}]}""";
		public int Requests => CatalogPages + BoxSetAsks + LibraryAsks;
		public Func<string, SiloException?>? Fail;
		public bool Refuse;

		/// <summary>1.22: the server stops sending keywords.</summary>
		public void DropKeywords() => _items.ForEach(x => x["keywords"] = new JsonArray());

		public void Add(JsonObject item)
		{
			lock (_lock)
			{
				_items.Add(item);
			}
		}

		public Task<JsonDocument> Get(string path, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			lock (_lock)
			{
				if (path.StartsWith("/api/v2/catalog?", StringComparison.Ordinal))
				{
					CatalogPages++; // every ask, answered or not (the review's Minor 10: a refused one too)
					WithTotal += path.Contains("skip_total=true", StringComparison.Ordinal) ? 0 : 1;
				}
			}

			if (Refuse)
			{
				throw new SiloException(SiloFailure.Refused, 401, code: "no_session");
			}

			if (Fail?.Invoke(path) is { } failure)
			{
				throw failure;
			}

			lock (_lock)
			{
				if (path.StartsWith("/api/v2/catalog?", StringComparison.Ordinal))
				{
					var query = System.Web.HttpUtility.ParseQueryString(path[(path.IndexOf('?') + 1)..]);
					Assert.Equal("video", query["type"]);
					Assert.Equal("-added_at", query["sort"]);
					var limit = int.Parse(query["limit"]!);
					Assert.InRange(limit, 1, 200);
					var start = query["cursor"] is { } cursor ? int.Parse(cursor) : 0;
					var sorted = _items.OrderByDescending(x => DateTimeOffset.Parse((string)x["added_at"]!)).ToList();
					var page = sorted.Skip(start).Take(limit).Select(x => x.DeepClone()).ToArray();
					var more = start + limit < sorted.Count;
					var body = new JsonObject
					{
						["items"] = new JsonArray(page),
						["total"] = sorted.Count,
						["total_exact"] = true,
						["window_cursor"] = "w",
						["page"] = more ? new JsonObject { ["has_more"] = true, ["next_cursor"] = $"{start + limit}" } : new JsonObject { ["has_more"] = false },
					};
					return Task.FromResult(JsonDocument.Parse(body.ToJsonString()));
				}

				if (path == "/api/v2/user/libraries")
				{
					LibraryAsks++;
					return Libraries is { } libraries ? Task.FromResult(JsonDocument.Parse(libraries)) : throw new SiloException(SiloFailure.Other, 404, code: "not_found");
				}

				if (path.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal) && path.EndsWith("/box-set", StringComparison.Ordinal))
				{
					BoxSetAsks++;
					var id = Uri.UnescapeDataString(path["/api/v2/catalog/items/".Length..^"/box-set".Length]);
					if (Unknown.Contains(id))
					{
						throw new SiloException(SiloFailure.Other, 404, code: "not_found"); // getCatalogItemBoxSet: an id it doesn't know
					}

					if (BoxSets.Values.FirstOrDefault(x => x.Members.Contains(id)) is { Id: not null } set)
					{
						var members = new JsonArray([.. set.Members.Select(m => (JsonNode)new JsonObject { ["content_id"] = m, ["type"] = "movie", ["title"] = m })]);
						return Task.FromResult(JsonDocument.Parse(new JsonObject { ["box_set"] = new JsonObject { ["id"] = set.Id, ["title"] = set.Title, ["library_id"] = "l", ["movie_count"] = set.Members.Length, ["played_count"] = 0, ["items"] = members } }.ToJsonString()));
					}

					return Task.FromResult(JsonDocument.Parse("{}"));
				}
			}

			throw new SiloException(SiloFailure.Other, 404);
		}
	}

	private sealed class ManualTime(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;
	}

	private LibraryIndex Index(TimeProvider? time = null, bool native = true, SiloBudget? budget = null, CoreListLogger<LibraryIndex>? log = null) =>
		new(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, log ?? new CoreListLogger<LibraryIndex>(), time ?? TimeProvider.System)
		{
			PeopleWanted = () => false,
			NativeReader = _ => native ? _catalog.Get : null,
			NativeBudget = _ => budget ?? SiloBudget.Fresh(),
			NativePause = (_, _) => Task.CompletedTask,
		};

	private static IndexSnapshot Snapshot(IEnumerable<IndexEntry> entries, SiloIndex? silo = null) =>
		new([new IndexLibrary(MoviesId, "Movies", IndexKind.Movie)], [.. entries], new Dictionary<Guid, SeriesPlays>(), false, DateTimeOffset.UtcNow) { Silo = silo };

	private static IndexEntry Entry(int i, IndexKind kind = IndexKind.Movie, string? tmdb = null, string? tvdb = null, string? imdb = null) => new()
	{
		Id = kind == IndexKind.Movie ? FilmId(i) : ShowId(i),
		Name = $"T{i}",
		Kind = kind,
		Tmdb = tmdb,
		Tvdb = tvdb,
		Imdb = imdb,
	};

	// ---- the id mapping

	[Fact]
	public void TheMapping_TiesByProviderIds_KindFirst_TmdbThenTvdbThenImdb_AndTheContentIdGivesAMissingOne()
	{
		var map = new SiloIdMap([
			Entry(1, tmdb: "603", imdb: "tt0133093"),
			Entry(2, tmdb: "604"),
			Entry(3, IndexKind.Series, tmdb: "603", tvdb: "73587"), // a show with a film's TMDb number: never the film
			Entry(4, imdb: "tt0211915"),
			Entry(5, tmdb: "0"), // a placeholder id is no id
			Entry(6, tmdb: " 605 "),
			Entry(7, tmdb: "605"), // a copy of 6 (another library): both get the facts
		]);

		Assert.Equal([FilmId(1)], map.Find(IndexKind.Movie, "603", null, null, "movie-tmdb-603"));
		Assert.Equal([FilmId(1)], map.Find(IndexKind.Movie, null, null, null, "movie-tmdb-603")); // the content id alone
		Assert.Equal([ShowId(3)], map.Find(IndexKind.Series, null, "73587", null, "series-tvdb-73587"));
		Assert.Equal([ShowId(3)], map.Find(IndexKind.Series, "603", null, null, null));
		Assert.Equal([FilmId(4)], map.Find(IndexKind.Movie, null, null, "TT0211915", "movie-tmdb-194")); // TMDb unknown here: IMDb ties it
		Assert.Empty(map.Find(IndexKind.Movie, "0", null, null, "movie-tmdb-0"));
		Assert.Empty(map.Find(IndexKind.Movie, "999", null, null, "movie-local-abc"));
		Assert.Equal([FilmId(6), FilmId(7)], map.Find(IndexKind.Movie, "605", null, null, null));
		Assert.Empty(map.Find(IndexKind.Movie, null, null, null, "movie-local-1"));
	}

	// ---- the overlay

	[Fact]
	public void TheOverlay_FillsGapsAndJoinsLists_TheJellyfinValuesWin_AndAppliedTwiceIsTheSame()
	{
		var film = Entry(1, tmdb: "1") with { Tags = ["Christmas"], Rating = 7.1, Critic = null, Studios = ["A"], RunTimeTicks = null };
		var show = Entry(2, IndexKind.Series, tvdb: "2") with { Studios = ["Studio"] };
		var facts = new SiloFacts { ContentId = "movie-tmdb-1", Keywords = ["heist", "christmas"], KeywordCount = 12, Critic = 91, Audience = 75, Tmdb = 6.0, Imdb = 6.5, BoxSet = "2344", ContentRating = "R", Runtime = 120, Networks = ["HBO"] };
		var silo = new SiloIndex { Facts = new Dictionary<Guid, SiloFacts> { [film.Id] = facts, [show.Id] = facts with { ContentId = "series-tvdb-2", BoxSet = null } } };

		var laid = SiloOverlay.Apply(Snapshot([film, show], silo));
		var f = laid.Entries[0];
		Assert.Equal(["Christmas", "heist"], f.Tags); // joined, case aside
		Assert.Equal(0, f.TagCount); // the review's Minor 11: TMDb's keyword count doesn't back a rating
		Assert.Equal(91f, f.Critic);
		Assert.Equal(75f, f.Audience);
		Assert.Equal(7.1, f.Rating); // the layer's rating wins
		Assert.Equal("2344", f.TmdbCollection);
		Assert.Equal("R", f.OfficialRating);
		Assert.Equal(TimeSpan.FromMinutes(120).Ticks, f.RunTimeTicks);
		Assert.Equal(["A"], f.Studios); // a film's networks (none on a film) don't join
		Assert.Equal(["Studio", "HBO"], laid.Entries[1].Studios); // a show's do: the network rules name them as studios
		Assert.Equal(6.5, SiloOverlay.Over(Entry(3), facts).Rating); // IMDb's first, then TMDb's
		Assert.Equal(6.0, SiloOverlay.Over(Entry(3), facts with { Imdb = null }).Rating);

		var again = SiloOverlay.Apply(laid);
		Assert.Same(laid.Entries[0], again.Entries[0]); // nothing new: the same record
		Assert.Same(laid.Entries[1], again.Entries[1]);
		var bare = laid with { Silo = null };
		Assert.Same(bare, SiloOverlay.Apply(bare)); // no facts: the index as it is
	}

	[Fact]
	public void Countries_SentAsCodes_AreNamedAsTheRulesNameThem()
	{
		Assert.Equal(["Japan", "United Kingdom", "South Korea", "Hong Kong", "United States of America"], CountryNames.Named(["JP", "GB", "kr", "HK", "US"]));
		Assert.Equal(["Japan", "France"], CountryNames.Named(["Japan", "FR"]));
		string[] names = ["United Kingdom"];
		Assert.Same(names, CountryNames.Named(names)); // names stay as they are
		Assert.Equal("Narnia", CountryNames.Name("Narnia"));
	}

	// ---- the reads

	[Fact]
	public async Task TheWholeRead_PagesTheCatalog_NewestFirst_TiesEveryTitle_AndKeepsOnlyTheMatchableKeywords()
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, x.Type == BaseItemDto_Type.Movie ? MoviesId : ShowsId)!));
		_catalog.Add(new JsonObject { ["content_id"] = "movie-local-1", ["type"] = "movie", ["title"] = "Unmatched", ["keywords"] = new JsonArray(), ["added_at"] = "2026-11-30T00:00:00Z" });
		var read = new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);

		var (silo, complete, why, _) = await read.WholeAsync(index, CancellationToken.None);

		Assert.True(complete, why);
		Assert.Equal(2, _catalog.CatalogPages); // 331 titles, 200 a page
		Assert.Equal(330, silo.Facts.Count);
		Assert.Equal(1, silo.Untied);
		Assert.Equal(["heist"], silo.Facts[FilmId(0)].Keywords); // "bank" and the stinger aren't the categories'
		Assert.Equal(3, silo.Facts[FilmId(0)].KeywordCount);
		Assert.Null(silo.Facts[FilmId(1)].Keywords);
		Assert.Equal(90f, silo.Facts[FilmId(0)].Critic);
		Assert.Null(silo.Facts[FilmId(1)].Critic);
		Assert.Equal(["HBO"], silo.Facts[ShowId(0)].Networks);
		Assert.Equal(DateTimeOffset.Parse("2026-11-30T00:00:00Z"), silo.NewestAdded);
		Assert.NotEqual(default, silo.WholeAt);
	}

	[Fact]
	public async Task AWholeReadThatStopsPartWay_KeepsWhatCame_OverWhatTheIndexHad_AndItsDayIsUnchanged()
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!), new SiloIndex
		{
			WholeAt = DateTimeOffset.Parse("2026-11-20T00:00:00Z"),
			Facts = new Dictionary<Guid, SiloFacts> { [FilmId(299)] = new() { ContentId = "movie-tmdb-1299", BoxSet = "77" } },
		});
		_catalog.Fail = path => path.Contains("cursor=200", StringComparison.Ordinal) ? new SiloException(SiloFailure.Unreachable) : null;

		var (silo, complete, why, _) = await new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null) { Pause = (_, _) => Task.CompletedTask }.WholeAsync(index, CancellationToken.None);

		Assert.False(complete);
		Assert.Contains("page 2", why);
		Assert.Equal(1 + SiloCatalogRead.Tries, _catalog.CatalogPages); // the failing page tried three times, then the read stopped
		Assert.Equal(DateTimeOffset.Parse("2026-11-20T00:00:00Z"), silo.WholeAt);
		Assert.True(silo.Facts.Count > 1);
		Assert.Equal("77", silo.Facts[FilmId(299)].BoxSet); // what the index had stays
	}

	// 1.22 (the review of the summaries' keywords, 2): the index's native step reads the catalog apart from the titles: there too a server that
	// stops sending keywords takes none away
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AServerThatStopsSendingKeywords_TakesNoneAway_InTheNativeStepsReads(bool whole)
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, x.Type == BaseItemDto_Type.Movie ? MoviesId : ShowsId)!));
		SiloCatalogRead Read() => new(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);
		var (first, _, _, _) = await Read().WholeAsync(index, CancellationToken.None);
		Assert.Equal(["heist"], first.Facts[FilmId(0)].Keywords);
		_catalog.DropKeywords();
		var had = index with { Silo = whole ? first : first with { NewestAdded = default } }; // no newest: the read of what was added reads every card

		var (again, complete, _, changed) = whole ? await Read().WholeAsync(had, CancellationToken.None) : await Read().DeltaAsync(had, CancellationToken.None);

		Assert.True(complete);
		Assert.Equal(["heist"], again.Facts[FilmId(0)].Keywords);
		Assert.Equal(3, again.Facts[FilmId(0)].KeywordCount);
		Assert.Equal(first.Facts.Count(x => x.Value.Keywords is not null), again.Facts.Count(x => x.Value.Keywords is not null));
		if (!whole)
		{
			Assert.Equal(0, changed); // nothing new: nothing published again
		}
	}

	[Fact]
	public async Task ARefusedSession_StopsTheRead_WithNoRetries()
	{
		_catalog.Refuse = true;
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));

		var (_, complete, _, _) = await new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null).WholeAsync(index, CancellationToken.None);

		Assert.False(complete);
		Assert.Equal(1, _catalog.CatalogPages); // the review's Minor 10: asked once, refused, and not again
	}

	[Fact]
	public async Task TheHoursBudget_StopsANativeRead_ThatTheAccountsOtherReadsSpent()
	{
		var budget = SiloBudget.Fresh();
		for (var i = 0; i < SiloBudget.HourlyMost; i++)
		{
			budget.Count(); // the Jellyfin side's reads, counted with the native ones
		}

		var (_, complete, why, _) = await new SiloCatalogRead(_catalog.Get, budget, TimeProvider.System, null).WholeAsync(Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!)), CancellationToken.None);

		Assert.False(complete);
		Assert.Contains("this hour", why);
		Assert.Equal(0, _catalog.CatalogPages);
	}

	[Fact]
	public async Task TheDelta_ReadsTheTitlesAddedSince_DownToTheIndexsNewest_AndNoFurther()
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));
		var (whole, _, _, _) = await new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null).WholeAsync(index, CancellationToken.None);
		_catalog.CatalogPages = 0;
		_catalog.Add(new JsonObject { ["content_id"] = "movie-tmdb-1299", ["type"] = "movie", ["title"] = "x", ["keywords"] = new JsonArray("heist"), ["added_at"] = "2026-12-01T00:00:00Z" });

		var (delta, complete, _, _) = await new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null).DeltaAsync(index with { Silo = whole }, CancellationToken.None);

		Assert.True(complete);
		Assert.Equal(1, _catalog.CatalogPages); // one page: the newest ones, down to what the index had
		Assert.Equal(["heist"], delta.Facts[FilmId(299)].Keywords);
		Assert.Equal(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), delta.NewestAdded);
		Assert.Equal(whole.WholeAt, delta.WholeAt);
	}

	[Fact]
	public async Task TheDelta_StopsAtItsPages_WhenMoreWereAddedSince_AndBringsTheWholeReadForward()
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!), new SiloIndex { NewestAdded = DateTimeOffset.Parse("2020-01-01T00:00:00Z") });
		for (var i = 0; i < SiloCatalogRead.PageSize * (SiloCatalogRead.DeltaPagesMost + 1); i++)
		{
			_catalog.Add(new JsonObject { ["content_id"] = $"movie-tmdb-{900000 + i}", ["type"] = "movie", ["title"] = "x", ["keywords"] = new JsonArray(), ["added_at"] = DateTimeOffset.Parse("2026-11-29T00:00:00Z").AddSeconds(i).ToString("O") });
		}

		var (silo, complete, why, _) = await new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null).DeltaAsync(index, CancellationToken.None);

		Assert.False(complete);
		Assert.Equal(SiloCatalogRead.DeltaPagesMost, _catalog.CatalogPages);
		Assert.Contains("the whole read comes forward", why);
		Assert.True(silo.WholeDue); // the review's Major 2
		Assert.NotEqual(default, silo.DeltaTriedAt);
		Assert.Equal(default, silo.DeltaAt);
	}

	[Fact]
	public async Task BoxSets_TheFilmsPlayedFirst_EachAnswerNamesAllItsFilms_AndTheirNames()
	{
		_catalog.BoxSets["a"] = ("2344", "The Matrix Box Set", ["movie-tmdb-1000", "movie-tmdb-1001", "movie-tmdb-1150"]);
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));
		var read = new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);
		var (whole, _, _, _) = await read.WholeAsync(index, CancellationToken.None);

		var silo = await read.BoxSetsAsync(index, whole, CancellationToken.None);

		Assert.Equal("2344", silo.Facts[FilmId(0)].BoxSet);
		Assert.Equal("2344", silo.Facts[FilmId(150)].BoxSet); // not played, named by the set
		Assert.Equal("The Matrix Box Set", silo.BoxSetNames["2344"]);
		Assert.True(silo.BoxSetAsked.ContainsKey(FilmId(150)));
		Assert.Equal(SiloCatalogRead.BoxSetLookupsPerDay - 1, _catalog.BoxSetAsks); // the day's films once, but the one of them the first answer named
		Assert.True(_catalog.BoxSetAsks <= SiloCatalogRead.BoxSetLookupsPerDay);
		Assert.Null(silo.BoxSetsOffUntil);
	}

	// 1.10.0: most films are in no box set, so a run of them is normal: it never turns box sets off (the release candidate took 25 in a
	// row as "off for a week", and Franchises from box sets were off most of the time on a real library)
	[Fact]
	public async Task BoxSets_ARunOfFilmsInNoBoxSet_NeverTurnsThemOff()
	{
		_catalog.BoxSets["a"] = ("2344", "The Matrix Box Set", ["movie-tmdb-1098", "movie-tmdb-1099"]); // the last two of the day's, after 98 in none
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));
		var read = new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);
		var (whole, _, _, _) = await read.WholeAsync(index, CancellationToken.None);

		var silo = await read.BoxSetsAsync(index, whole, CancellationToken.None);

		Assert.Equal(("2344", "2344"), (silo.Facts[FilmId(98)].BoxSet, silo.Facts[FilmId(99)].BoxSet));
		Assert.Equal(SiloCatalogRead.BoxSetLookupsPerDay - 1, _catalog.BoxSetAsks); // the day's films, but the one the last answer named
		Assert.Null(silo.BoxSetsOffUntil);
	}

	// whether box sets are on is Silo's to say: listUserLibraries' box_sets_enabled, a library's own setting
	[Theory]
	[InlineData("""{"items":[{"id":"l1","name":"Movies","type":"movies","sort_order":0,"box_sets_enabled":false},{"id":"l2","name":"Shows","type":"series","sort_order":1,"box_sets_enabled":false}]}""", 0)]
	[InlineData("""{"items":[]}""", 0)]
	[InlineData("""{"items":[{"id":"l1","name":"Films","type":"movies","sort_order":0,"box_sets_enabled":false},{"id":"l3","name":"Movies","type":"movies","sort_order":1,"box_sets_enabled":true}]}""", SiloCatalogRead.BoxSetLookupsPerDay)]
	[InlineData(null, SiloCatalogRead.BoxSetLookupsPerDay)] // no listUserLibraries (an older Silo): not known, asked as before
	[InlineData("""{"items":[{"id":"l1","name":"Movies","type":"movies","sort_order":0}]}""", SiloCatalogRead.BoxSetLookupsPerDay)] // no flag: not known
	public async Task BoxSets_AreAskedUnlessSiloSaysTheyAreOffInEveryLibrary(string? libraries, int asks)
	{
		_catalog.Libraries = libraries;
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));
		var read = new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);
		var (whole, _, _, _) = await read.WholeAsync(index, CancellationToken.None);

		var silo = await read.BoxSetsAsync(index, whole, CancellationToken.None);

		Assert.Equal(1, _catalog.LibraryAsks);
		Assert.Equal(asks, _catalog.BoxSetAsks);
		Assert.Null(silo.BoxSetsOffUntil);
	}

	// an index saved by the release candidate with box sets "off for a week" (its guess): asked all the same, and the guess cleared
	[Fact]
	public async Task BoxSets_TheReleaseCandidatesOffForAWeek_IsNoLongerHeld()
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));
		var read = new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);
		var (whole, _, _, _) = await read.WholeAsync(index, CancellationToken.None);

		var silo = await read.BoxSetsAsync(index, whole with { BoxSetsOffUntil = DateTimeOffset.UtcNow.AddDays(6) }, CancellationToken.None);

		Assert.Equal(SiloCatalogRead.BoxSetLookupsPerDay, _catalog.BoxSetAsks);
		Assert.Null(silo.BoxSetsOffUntil);
	}

	// the review's Minor 7: the count with the first page only
	[Fact]
	public async Task TheWholeRead_AsksTheCountWithItsFirstPageOnly()
	{
		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));

		await new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null).WholeAsync(index, CancellationToken.None);

		Assert.Equal(2, _catalog.CatalogPages);
		Assert.Equal(1, _catalog.WithTotal);
	}

	// the review: getCatalogItemBoxSet's {id} is a content id; a 404 is an id Silo doesn't know, not "in no box set", so a run of them
	// never takes box sets as off for a week
	[Fact]
	public async Task ABoxSetAskSiloAnswers404_IsNoSignBoxSetsAreOff()
	{
		for (var i = 0; i < 300; i++)
		{
			_catalog.Unknown.Add($"movie-tmdb-{1000 + i}");
		}

		var index = Snapshot(_titles.Select(x => IndexEntry.From(x, MoviesId)!));
		var read = new SiloCatalogRead(_catalog.Get, SiloBudget.Fresh(), TimeProvider.System, null);
		var (whole, _, _, _) = await read.WholeAsync(index, CancellationToken.None);

		var silo = await read.BoxSetsAsync(index, whole, CancellationToken.None);

		Assert.Null(silo.BoxSetsOffUntil);
		Assert.Equal(SiloCatalogRead.BoxSetLookupsPerDay, _catalog.BoxSetAsks); // every one of the day's lookups
	}

	[Fact]
	public void AnRtScoreOf0_IsARealScore()
	{
		var card = SiloCatalogRead.Card(System.Text.Json.JsonDocument.Parse("""{"content_id":"movie-tmdb-1","type":"movie","keywords":[],"rating_rt_critic":0,"rating_rt_audience":0}""").RootElement)!;
		Assert.Equal(0f, card.Facts.Critic);
		Assert.Equal(0f, card.Facts.Audience);
	}

	// the review's Minor 11: a newer native value replaces the older one at the next native read; the Jellyfin layer's still win
	[Fact]
	public void ANewerNativeValue_ReplacesTheOlderOne_AndTheLayersValuesStillWin()
	{
		var film = Entry(1, tmdb: "1") with { Rating = null, Critic = null, OfficialRating = "PG", Tags = ["holiday"] };
		var old = new SiloFacts { ContentId = "movie-tmdb-1", Keywords = ["heist"], Critic = 40, Imdb = 6.1, ContentRating = "R", BoxSet = "1" };
		var newer = old with { Keywords = ["time travel"], Critic = 80, Imdb = 7.4, BoxSet = null };
		var laid = SiloOverlay.Apply(Snapshot([film], new SiloIndex { Facts = new Dictionary<Guid, SiloFacts> { [film.Id] = old } }));
		Assert.Equal((40f, 6.1, "1"), (laid.Entries[0].Critic!.Value, laid.Entries[0].Rating!.Value, laid.Entries[0].TmdbCollection!));

		var again = SiloOverlay.Apply(laid with { Silo = new SiloIndex { Facts = new Dictionary<Guid, SiloFacts> { [film.Id] = newer } } }, laid.Silo);
		var f = again.Entries[0];

		Assert.Equal(80f, f.Critic);
		Assert.Equal(7.4, f.Rating);
		Assert.Null(f.TmdbCollection); // the box set Silo dropped goes
		Assert.Equal(["holiday", "time travel"], f.Tags); // the old keyword goes, the layer's stays
		Assert.Equal("PG", f.OfficialRating); // the layer's own, never the native one
	}

	// ---- in the index

	// the review's Major 2: a read of what was added that stops at its pages (more added than it reads) was asked again at every page
	// visit (10, 20, 30... pages a visit); now at most every half hour, and the whole read comes forward instead
	[Fact]
	public async Task AnIncompleteDelta_IsNotAskedAgainAtEveryVisit_AndTheWholeReadComesForward()
	{
		var time = new ManualTime(DateTimeOffset.UtcNow);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
		}

		var afterWhole = _catalog.CatalogPages;
		for (var i = 0; i < SiloCatalogRead.PageSize * (SiloCatalogRead.DeltaPagesMost + 1); i++)
		{
			_catalog.Add(new JsonObject { ["content_id"] = $"movie-tmdb-{900000 + i}", ["type"] = "movie", ["title"] = "x", ["keywords"] = new JsonArray(), ["added_at"] = time.Now.AddMinutes(-30).AddSeconds(i).ToString("O") });
		}

		time.Now += TimeSpan.FromHours(2);
		using var second = Index(time);
		await second.GetAsync();
		await second.Checking;
		await second.Settled;
		var atStart = _catalog.CatalogPages - afterWhole;
		for (var visit = 0; visit < 4; visit++)
		{
			time.Now += TimeSpan.FromMinutes(1);
			await second.SavedAsync(); // a Home or Collections visit
			await second.Settled;
		}

		var catalogPages = 330 + SiloCatalogRead.PageSize * (SiloCatalogRead.DeltaPagesMost + 1);
		var whole = (catalogPages + SiloCatalogRead.PageSize - 1) / SiloCatalogRead.PageSize;
		Assert.Equal(SiloCatalogRead.DeltaPagesMost + whole, atStart); // the read of what was added stopped at its pages, then the whole read
		Assert.Equal(atStart, _catalog.CatalogPages - afterWhole); // and nothing more at the visits
		Assert.False(second.Current!.Silo!.WholeDue);
		Assert.Equal(time.Now - TimeSpan.FromMinutes(4), second.Current.Silo.WholeAt); // the whole read came forward at the start
	}

	// the review's Major 2, where only the half-hour from the last read of what was added holds: the whole read brought forward fails
	// (Silo refuses its first page), so it is due again only half an hour after it began; the visits meanwhile read nothing
	[Fact]
	public async Task AnIncompleteDelta_WhoseWholeReadFails_IsNotAskedAgainAtEveryVisit_TheWholeReadComesAfterHalfAnHour()
	{
		var time = new ManualTime(DateTimeOffset.UtcNow);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
		}

		var afterWhole = _catalog.CatalogPages;
		for (var i = 0; i < SiloCatalogRead.PageSize * (SiloCatalogRead.DeltaPagesMost + 1); i++)
		{
			_catalog.Add(new JsonObject { ["content_id"] = $"movie-tmdb-{900000 + i}", ["type"] = "movie", ["title"] = "x", ["keywords"] = new JsonArray(), ["added_at"] = time.Now.AddMinutes(-30).AddSeconds(i).ToString("O") });
		}

		// the whole read's first page (the one asked with its count) is refused: the read stops there
		_catalog.Fail = path => path.Contains("skip_total=true", StringComparison.Ordinal) ? null : new SiloException(SiloFailure.Other, 403);
		time.Now += TimeSpan.FromHours(2);
		using var second = Index(time);
		await second.GetAsync();
		await second.Checking;
		await second.Settled;
		var atStart = _catalog.CatalogPages - afterWhole;
		Assert.Equal(SiloCatalogRead.DeltaPagesMost + 1, atStart); // the read of what was added stopped at its pages, the whole read's page refused
		Assert.True(second.Current!.Silo!.WholeDue);

		_catalog.Fail = null;
		for (var visit = 0; visit < 4; visit++)
		{
			time.Now += TimeSpan.FromMinutes(1);
			await second.SavedAsync(); // a Home or Collections visit
			await second.Settled;
		}

		Assert.Equal(atStart, _catalog.CatalogPages - afterWhole); // nothing at the visits (was 10 more pages a visit)

		time.Now += TimeSpan.FromMinutes(27); // half an hour after the refused whole read began
		await second.SavedAsync();
		await second.Settled;
		var catalogPages = 330 + SiloCatalogRead.PageSize * (SiloCatalogRead.DeltaPagesMost + 1);
		var whole = (catalogPages + SiloCatalogRead.PageSize - 1) / SiloCatalogRead.PageSize;
		Assert.Equal(atStart + whole, _catalog.CatalogPages - afterWhole); // then the whole read, not another read of what was added
		Assert.False(second.Current!.Silo!.WholeDue);
	}

	// the review's Minor 2: the app closed during the first native read held the day (the note on this PC said it began)
	[Fact]
	public async Task AFirstNativeReadCutByAClose_HoldsNoDay_TheNextStartReadsItWhole()
	{
		var time = new ManualTime(DateTimeOffset.UtcNow);
		var first = new LibraryIndex(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), time)
		{
			PeopleWanted = () => false,
			NativeReader = _ => async (path, ct) =>
			{
				if (path.Contains("cursor=", StringComparison.Ordinal))
				{
					await Task.Delay(Timeout.Infinite, ct); // the second page never comes before the close
				}

				return await _catalog.Get(path, ct);
			},
			NativeBudget = _ => SiloBudget.Fresh(),
			NativePause = (_, _) => Task.CompletedTask,
		};
		await first.GetAsync();
		for (var i = 0; i < 250 && _catalog.CatalogPages < 1; i++)
		{
			await Task.Delay(20);
		}

		await Task.Delay(100);
		var reading = first.Settled;
		first.Dispose(); // the app closes during the first native read
		await reading.WaitAsync(TimeSpan.FromSeconds(10));
		var before = _catalog.CatalogPages;

		time.Now += TimeSpan.FromHours(1);
		using var second = Index(time);
		await second.GetAsync();
		await second.Checking;
		await second.Settled;

		Assert.Equal(2, _catalog.CatalogPages - before); // read whole at the next start, not held for the day
		Assert.Equal(330, second.Current!.Silo!.Facts.Count);
	}

	[Fact]
	public async Task AFirstRead_ReadsTheNativeCatalogBehindTheTitles_AndTheMatcherSeesItsKeywordsNetworksAndCountries()
	{
		using var index = Index();

		Assert.NotNull(await index.GetAsync());
		await index.Settled;
		var current = index.Current!;

		Assert.NotNull(current.Silo);
		Assert.Equal(330, current.Silo!.Facts.Count);
		var titles = CanonicalTitles.Of(current.Entries);
		var matcher = MicroGenreMatcher.For(titles);
		var heists = matcher.Match(new MicroGenre("t", "Heists", IndexKind.Movie, "t", null, new MicroGenreRule { KeywordsAny = ["heist"] }, "t"));
		Assert.Equal(100, heists.Count); // every third film, from the native keywords (the layer sent none)
		var hbo = matcher.Match(new MicroGenre("t", "HBO", IndexKind.Series, "t", null, new MicroGenreRule { StudiosAny = ["HBO"] }, "t"));
		Assert.Equal(15, hbo.Count);
		var japan = matcher.Match(new MicroGenre("t", "Japan", IndexKind.Movie, "t", null, new MicroGenreRule { CountriesAny = ["Japan"] }, "t"));
		Assert.Equal(100, japan.Count); // the layer's "JP", named
	}

	[Fact]
	public async Task TheNativeWholeRead_IsAtMostOnceADay_AcrossARestart_AndWithinTheDayOnlyWhatWasAdded()
	{
		var time = new ManualTime(DateTimeOffset.UtcNow);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
		}

		var wholePages = _catalog.CatalogPages;
		Assert.Equal(2, wholePages);

		time.Now += TimeSpan.FromHours(2); // a restart within the day: the saved index, and what was added since
		using (var second = Index(time))
		{
			await second.GetAsync();
			await second.Checking; // the start's check, then the marks and what Silo added since
			await second.Settled;
			Assert.Equal(1, _catalog.CatalogPages - wholePages); // one page of what was added: not the whole catalog again
			Assert.Equal(330, second.Current!.Silo!.Facts.Count);
		}

		time.Now += TimeSpan.FromHours(23); // the next day: whole again
		using var third = Index(time);
		await third.GetAsync();
		await third.Settled;
		Assert.True(_catalog.CatalogPages - wholePages - 1 >= 2);
	}

	[Fact]
	public async Task ANativeWholeReadThatFails_HoldsItsDay_AsTheJellyfinOneDoes()
	{
		var time = new ManualTime(DateTimeOffset.UtcNow);
		_catalog.Fail = _ => new SiloException(SiloFailure.Unreachable);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
		}

		var tried = _catalog.CatalogPages;
		_catalog.Fail = null;
		time.Now += TimeSpan.FromHours(3);
		using var second = Index(time);
		await second.GetAsync();
		await second.Checking;
		await second.Settled;

		Assert.Equal(SiloCatalogRead.Tries, tried);
		Assert.Equal(tried, _catalog.CatalogPages); // no whole read again within the day (a delta needs a whole read's newest first)
	}

	[Fact]
	public async Task TheSavedIndex_KeepsTheNativeFacts_AsRevision5_AndARevision4IndexLoadsWithItsCountriesNamed()
	{
		using (var first = Index())
		{
			await first.GetAsync();
			await first.Settled;
		}

		var file = Directory.GetFiles(Path.Combine(_folder, "LibraryIndex"), "*.json").Single(x => !x.Contains("Reads", StringComparison.Ordinal));
		var root = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
		Assert.Equal(5, (int?)root["Revision"]);
		Assert.NotNull(root["Silo"]?["Facts"]);
		Assert.DoesNotContain("access_token", root.ToJsonString(), StringComparison.Ordinal);

		// 1.9's file: revision 4, no native facts, the codes as the layer sent them
		root["Revision"] = LibraryIndex.KeywordsRevision;
		root.AsObject().Remove("Silo");
		foreach (var entry in root["Entries"]!.AsArray())
		{
			entry!["Countries"] = new JsonArray("JP");
		}

		await File.WriteAllTextAsync(file, root.ToJsonString());
		var pages = _client.Invocations.Count(x => x.Method.Name == nameof(IJellyfinClient.GetLibraryIndexPage));
		using var second = Index(native: false);
		var loaded = await second.SavedAsync();

		Assert.True(loaded!.KeywordsKnown);
		Assert.All(loaded.Entries, x => Assert.Equal(["Japan"], x.Countries));
		await second.Settled;
		Assert.Equal(pages, _client.Invocations.Count(x => x.Method.Name == nameof(IJellyfinClient.GetLibraryIndexPage))); // not read again for it
	}

	[Fact]
	public async Task WithoutANativeSession_NothingNativeIsAsked_AndTheIndexIsAsBefore()
	{
		using var index = Index(native: false);

		await index.GetAsync();
		await index.Settled;

		Assert.Equal(0, _catalog.Requests);
		Assert.Null(index.Current!.Silo);
		Assert.All(index.Current.Entries, x => Assert.Empty(x.Tags));
	}

	[Fact]
	public async Task ATitlesReadAgain_KeepsTheNativeFacts_ItHad()
	{
		var time = new ManualTime(DateTimeOffset.UtcNow);
		using var index = new LibraryIndex(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), time)
		{
			PeopleWanted = () => false,
			NativeReader = _ => _catalog.Get,
			NativeBudget = _ => SiloBudget.Fresh(),
			WholeReadEvery = TimeSpan.Zero, // R reads every title again
		};
		await index.GetAsync();
		await index.Settled;
		var pages = _catalog.CatalogPages;

		await index.RefreshAsync();
		await index.Settled;

		Assert.Equal(pages, _catalog.CatalogPages); // within the half hour: no native read
		Assert.Contains("heist", index.Current!.Entries.Single(x => x.Id == FilmId(0)).Tags);
	}

	// ---- what it feeds

	[Fact]
	public void TheAudiencesScore_BacksARating_HalfAsMuchAsTheCritics()
	{
		var plain = Entry(1, tmdb: "1") with { Rating = 8 };
		var audience = Entry(2, tmdb: "2") with { Rating = 8, Audience = 85 };
		var critics = Entry(3, tmdb: "3") with { Rating = 8, Critic = 85 };
		var titles = CanonicalTitles.Of([plain, audience, critics]);
		var score = QualityScore.Of(titles);

		Assert.False(score.IsBacked(plain));
		Assert.True(score.IsBacked(audience));
		Assert.Equal(QualityScore.AudienceWeight, score.Confidence(audience) - score.Confidence(plain), 6);
		Assert.True(score.Confidence(critics) > score.Confidence(audience));
		Assert.Equal(2, RatingBacking.Of(titles.Entries, new HashSet<Guid>(), known: true).Critic);
	}

	[Fact]
	public void BoxSets_MakeFranchises_AsTmdbCollectionIdsDid()
	{
		var films = Enumerable.Range(0, 4).Select(i => Entry(i, tmdb: $"{i + 1}") with { Name = $"Matrix {i}", Year = 1999 + i, Played = i == 0 }).ToList();
		var silo = new SiloIndex
		{
			Facts = films.ToDictionary(x => x.Id, x => new SiloFacts { ContentId = $"movie-tmdb-{x.Tmdb}", BoxSet = "2344" }),
			BoxSetNames = new Dictionary<string, string> { ["2344"] = "The Matrix Box Set" },
		};
		var laid = SiloOverlay.Apply(Snapshot(films, silo));

		Assert.All(laid.Entries, x => Assert.Equal("2344", x.TmdbCollection));
		var made = new FranchiseBuilder().Build(BuildContextFor(laid)).ToList();
		Assert.Single(made);
		Assert.Equal(4, made[0].ItemIds.Count);
		Assert.Equal("The Matrix", made[0].Title); // Silo's box set's name (TMDb's "The Matrix Collection"), not one made from the films
		Assert.Equal("The Matrix Collection", SiloOverlay.BoxSetName(laid, "2344"));
		Assert.Null(SiloOverlay.BoxSetName(laid, "1"));
	}

	private static BuildContext BuildContextFor(IndexSnapshot index) => BuildContext.For(index, DateTimeOffset.UtcNow);
}

/// <summary>
/// The review's Minor 1: the Silo files read as UTF-8 (a PowerShell edit once wrote the dialog's curly quotes and ellipsis as their
/// cp1252 readings, "â€œ", and the dialog showed them).
/// </summary>
public sealed class SiloSourceTextTests
{
	[Theory]
	[InlineData(@"ui\FluentFin\Dialogs\SiloSignInDialog.cs")]
	[InlineData(@"ui\FluentFin\ViewModels\SiloSignInViewModel.cs")]
	[InlineData(@"ui\FluentFin.Core\Services\SiloSessions.cs")]
	[InlineData(@"ui\FluentFin.Core\Services\SiloApi.cs")]
	[InlineData(@"ui\FluentFin.Core\SmartCollections\SiloCatalogRead.cs")]
	[InlineData(@"ui\FluentFin.Core\SmartCollections\SiloFacts.cs")]
	[InlineData(@"ui\FluentFin.Core\ViewModels\SettingsViewModel.cs")]
	public void HasNoMojibake(string file)
	{
		var root = AppContext.BaseDirectory;
		while (root is not null && !File.Exists(Path.Combine(root, "run-dev.ps1")))
		{
			root = Path.GetDirectoryName(root);
		}

		Assert.NotNull(root);
		var text = File.ReadAllText(Path.Combine(root!, file.Replace('\\', Path.DirectorySeparatorChar)), System.Text.Encoding.UTF8);
		Assert.DoesNotContain("â€", text, StringComparison.Ordinal); // "â€": UTF-8 read as cp1252
		Assert.DoesNotContain("�", text, StringComparison.Ordinal);
	}
}
