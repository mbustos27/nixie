using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B2): Silo's recommendations read into the index beside B1's facts: the "For you" rows (taste clusters), each played
/// title's "because you watched" and "similar" cards, and the Not interested marks, tied to the index's titles by provider ids; at most
/// once a local day, after a whole native read, under the account's one budget; a read that fails waits half an hour and keeps what came.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloRecsReadTests : IDisposable
{
	private static readonly Guid MoviesId = Guid.Parse("aaaaaaaa-1111-0000-0000-000000000b20");
	private static readonly Guid ShowsId = Guid.Parse("aaaaaaaa-2222-0000-0000-000000000b20");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silo110b2-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly FakeSilo _silo = new();
	private static readonly DateTimeOffset Morning = DateTimeOffset.UtcNow.Date.AddHours(9) is var at ? new DateTimeOffset(at, TimeSpan.Zero) : default;

	static SiloRecsReadTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloRecsReadTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_client.SetupGet(x => x.BaseUrl).Returns("http://silo-layer");
		_client.SetupGet(x => x.UserId).Returns(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000b20"));
		List<BaseItemDto> titles = [.. Enumerable.Range(0, 300).Select(Film), .. Enumerable.Range(0, 30).Select(Show)];
		var movies = new BaseItemDto { Id = MoviesId, Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };
		var shows = new BaseItemDto { Id = ShowsId, Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies, shows]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync("330:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto library, int start, int limit, bool total, CancellationToken _) =>
			{
				var mine = titles.Where(x => (x.Type == BaseItemDto_Type.Movie) == (library.Id == MoviesId)).ToList();
				return new BaseItemDtoQueryResult { Items = [.. mine.Skip(start).Take(limit)], TotalRecordCount = total ? mine.Count : null };
			});
		_client.Setup(x => x.GetPlayedEpisodesPage(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		_client.Setup(x => x.GetBoxSets(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
		_client.Setup(x => x.GetPlaylists(It.IsAny<CancellationToken>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [] });
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	internal static Guid FilmId(int i) => Guid.Parse($"{i:D8}-0b20-0000-0000-000000000000");

	private static BaseItemDto Film(int i) => new()
	{
		Id = FilmId(i),
		Name = $"Film {i:D3}",
		Type = BaseItemDto_Type.Movie,
		ProductionYear = 1960 + (i % 60),
		Genres = ["Drama"],
		Tags = [],
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = $"{1000 + i}" } },
		// films 0 to 9 played, the newest first (film 0 today)
		UserData = new UserItemDataDto { Played = i < 10, PlayCount = i < 10 ? 1 : 0, LastPlayedDate = i < 10 ? Morning.AddDays(-i).AddHours(-1) : null },
	};

	private static BaseItemDto Show(int i) => new()
	{
		Id = Guid.Parse($"{i:D8}-0b20-0000-0000-000000000001"),
		Name = $"Show {i:D3}",
		Type = BaseItemDto_Type.Series,
		ProductionYear = 2000 + i,
		Genres = ["Drama"],
		Tags = [],
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tvdb"] = $"{5000 + i}" } },
		UserData = new UserItemDataDto { Played = false },
	};

	internal static JsonObject Card(int film) => new()
	{
		["content_id"] = $"movie-tmdb-{1000 + film}",
		["type"] = "movie",
		["title"] = $"Film {film:D3}",
		["keywords"] = new JsonArray(),
		["genres"] = new JsonArray("Drama"),
		["status"] = "matched",
		["added_at"] = DateTimeOffset.Parse("2026-11-01T00:00:00Z").AddHours(film).ToString("O"),
	};

	/// <summary>Silo's own API as the contract pages and answers it: the catalog (B1) and the recommendation routes (B2), each counted.</summary>
	internal sealed class FakeSilo
	{
		private readonly Lock _lock = new();
		public readonly Dictionary<string, int> Asked = new(StringComparer.Ordinal);
		public Func<string, SiloException?>? Fail;
		public int[] NotInterested = [150];
		public string Capability = "available";

		/// <summary>1.12 (silo, B4): the profile's ratings (film, score, when), newest first; a film past 299 isn't in the catalog.</summary>
		public (int Film, int Rating, string At)[] Ratings = [];

		/// <summary>The recommendation requests (every route but the catalog's), each try counted.</summary>
		public int Recs
		{
			get
			{
				lock (_lock)
				{
					return Asked.Where(x => x.Key is not ("catalog" or "other" or "ratings")).Sum(x => x.Value); // B1's box-set asks are "other"; B4's ratings their own
				}
			}
		}

		public int Of(string route)
		{
			lock (_lock)
			{
				return Asked.GetValueOrDefault(route);
			}
		}

		public Task<JsonDocument> Get(string path, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var route = path.StartsWith("/api/v2/catalog?", StringComparison.Ordinal) ? "catalog"
				: path.StartsWith("/api/v2/recommendations/for-you/rows", StringComparison.Ordinal) ? "rows"
				: path.StartsWith("/api/v2/recommendations/because-watched/", StringComparison.Ordinal) ? "because"
				: path.StartsWith("/api/v2/recommendations/similar/", StringComparison.Ordinal) ? "similar"
				: path.StartsWith("/api/v2/capabilities/not-interested", StringComparison.Ordinal) ? "capability"
				: path.StartsWith("/api/v2/not-interested", StringComparison.Ordinal) ? "marks"
				: path.StartsWith("/api/v2/ratings?", StringComparison.Ordinal) ? "ratings"
				: "other";
			lock (_lock)
			{
				Asked[route] = Asked.GetValueOrDefault(route) + 1;
			}

			if (Fail?.Invoke(route) is { } failure)
			{
				throw failure;
			}

			var query = path.Contains('?', StringComparison.Ordinal) ? System.Web.HttpUtility.ParseQueryString(path[(path.IndexOf('?') + 1)..]) : new System.Collections.Specialized.NameValueCollection();
			JsonNode body;
			switch (route)
			{
				case "catalog":
					var start = query["cursor"] is { } cursor ? int.Parse(cursor) : 0;
					var all = Enumerable.Range(0, 300).Select(Card).ToList();
					var page = all.Skip(start).Take(200).ToArray();
					body = new JsonObject
					{
						["items"] = new JsonArray(page),
						["page"] = start + 200 < all.Count ? new JsonObject { ["has_more"] = true, ["next_cursor"] = $"{start + 200}" } : new JsonObject { ["has_more"] = false },
					};
					break;
				case "rows":
					Assert.Equal("50", query["limit"]);
					body = new JsonObject
					{
						["items"] = new JsonArray(
							new JsonObject { ["type"] = "cluster", ["key"] = "0", ["title"] = "Because you enjoy Drama", ["items"] = new JsonArray([.. Enumerable.Range(100, 30).Select(i => (JsonNode)Card(i))]) },
							new JsonObject { ["type"] = "popular", ["key"] = "p", ["title"] = "Popular", ["items"] = new JsonArray(Card(299)) },
							new JsonObject { ["type"] = "cluster", ["key"] = "1", ["title"] = "Because you enjoy Crime", ["items"] = new JsonArray([.. Enumerable.Range(130, 20).Select(i => (JsonNode)Card(i)), new JsonObject { ["content_id"] = "movie-tmdb-999999", ["type"] = "movie", ["title"] = "Not here" }]) }),
					};
					break;
				case "because":
				case "similar":
					// film i's cards: the five from 100 + 5i (because: films 0 to 3 in the first row's first twenty, 6 and 7 in the second's),
					// or from 250 + i (similar), and the film itself (left out)
					var tmdb = int.Parse(path.Split('/')[5].Split('?')[0].Split('-')[2]) - 1000;
					var from = route == "because" ? 100 + (5 * tmdb) : 250 + tmdb;
					body = new JsonObject { ["items"] = new JsonArray([.. Enumerable.Range(from, 5).Append(tmdb).Select(i => (JsonNode)Card(i))]) };
					break;
				case "capability":
					body = new JsonObject { ["revision"] = "r1", ["state"] = Capability, ["allowed"] = true };
					break;
				case "marks":
					body = new JsonObject { ["items"] = new JsonArray([.. NotInterested.Select(i => (JsonNode)Card(i))]), ["page"] = new JsonObject { ["has_more"] = false } };
					break;
				case "ratings":
					Assert.Equal("200", query["limit"]);
					body = new JsonObject
					{
						["items"] = new JsonArray([.. Ratings.Select(x => (JsonNode)new JsonObject { ["item_id"] = $"movie-tmdb-{1000 + x.Film}", ["rating"] = x.Rating, ["rated_at"] = x.At })]),
						["page"] = new JsonObject { ["has_more"] = false },
					};
					break;
				default:
					throw new SiloException(SiloFailure.Other, 404);
			}

			return Task.FromResult(JsonDocument.Parse(body.ToJsonString()));
		}
	}

	internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;

		public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
	}

	private LibraryIndex Index(TimeProvider time, bool wanted = true, SiloBudget? budget = null, CoreListLogger<LibraryIndex>? log = null, SiloRatingsDay? day = null) =>
		new(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, log ?? new CoreListLogger<LibraryIndex>(), time)
		{
			PeopleWanted = () => false,
			NativeReader = _ => _silo.Get,
			NativeBudget = _ => budget ?? SiloBudget.Fresh(),
			NativePause = (_, _) => Task.CompletedTask,
			RecsWanted = () => wanted,
			RatingsDay = day, // 1.12 review (Minor)
		};

	// ---- the read, into the index

	[Fact]
	public async Task AFirstRead_ReadsSilosRecommendations_BehindTheWholeNativeRead_TiedToTheIndexsTitles()
	{
		using var index = Index(new ManualTime(Morning));

		await index.GetAsync();
		await index.Settled;
		var recs = index.Current!.Silo!.Recs!;

		// one cluster row and the other (Silo's "popular" row is no taste cluster); a card the index hasn't is left out
		Assert.Equal(["0", "1"], recs.Rows.Select(x => x.Key));
		Assert.Equal(Enumerable.Range(100, 30).Select(FilmId), recs.Rows[0].Titles);
		Assert.Equal(Enumerable.Range(130, 20).Select(FilmId), recs.Rows[1].Titles);
		Assert.Equal("Because you enjoy Drama", recs.Rows[0].Label);
		// the eight played films, the newest first: because-watched and similar, the anchor itself left out
		Assert.Equal(Enumerable.Range(0, 8).Select(FilmId).Order(), recs.Likes.Keys.Order());
		Assert.Equal(Enumerable.Range(100, 5).Select(FilmId), recs.Likes[FilmId(0)].Because);
		Assert.Equal(Enumerable.Range(253, 5).Select(FilmId), recs.Likes[FilmId(3)].Similar);
		Assert.Equal([FilmId(150)], recs.NotInterested);
		Assert.True(recs.MayMarkNotInterested);
		Assert.NotEqual(default, recs.ReadAt);
		Assert.Equal(1 + (2 * SiloRecsRead.AnchorsMost) + 2, _silo.Recs); // rows, 8 anchors' two lists, the capability and the marks
		Assert.Equal(2, _silo.Of("catalog")); // the whole native read came first, once
	}

	[Fact]
	public async Task TheRecommendations_AreReadOnceALocalDay_NotAtEachVisitNorARestart()
	{
		var time = new ManualTime(Morning);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
			var read = _silo.Recs;

			for (var visit = 0; visit < 5; visit++)
			{
				time.Now += TimeSpan.FromMinutes(40);
				await first.GetAsync();
				await first.Checking;
				await first.Settled;
			}

			Assert.Equal(read, _silo.Recs); // five visits over more than three hours: none asked again
		}

		var before = _silo.Recs;
		time.Now += TimeSpan.FromHours(2); // a restart the same day: the saved index's
		using (var second = Index(time))
		{
			await second.GetAsync();
			await second.Checking;
			await second.Settled;
			Assert.Equal(before, _silo.Recs);
			Assert.NotNull(second.Current!.Silo!.Recs);
		}

		time.Now += TimeSpan.FromDays(1); // the next day: read again
		using var third = Index(time);
		await third.GetAsync();
		await third.Checking;
		await third.Settled;
		Assert.True(_silo.Recs > before);
	}

	// a restart within the half hour runs the native step (its marks' read), and the read that failed waits; the first native step
	// half an hour or more after its try asks again
	[Fact]
	public async Task ARecommendationsReadThatFails_KeepsTheIndexAsItWas_AndIsNotAskedAgainWithinHalfAnHour()
	{
		var time = new ManualTime(Morning);
		_silo.Fail = route => route == "rows" ? new SiloException(SiloFailure.Unreachable) : null;
		int tried;
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
			tried = _silo.Of("rows");
			var recs = first.Current!.Silo!.Recs!;

			Assert.Equal(SiloCatalogRead.Tries, tried); // tried three times, then let go quietly
			Assert.Equal(default, recs.ReadAt);
			Assert.Empty(recs.Rows);
			Assert.Empty(recs.Likes); // a stop at the first step: no anchor asked
		}

		time.Now += TimeSpan.FromMinutes(20); // a restart: the start's check and marks, then the native step
		using (var second = Index(time))
		{
			await second.GetAsync();
			await second.Checking;
			await second.Settled;
			Assert.Equal(tried, _silo.Of("rows")); // not within the half hour
		}

		_silo.Fail = null;
		time.Now += TimeSpan.FromMinutes(15);
		using var third = Index(time);
		await third.GetAsync();
		await third.Checking;
		await third.Settled;
		Assert.Equal(tried + 1, _silo.Of("rows"));
		Assert.Equal(2, third.Current!.Silo!.Recs!.Rows.Count);
	}

	[Fact]
	public async Task ARefusedSession_StopsTheRead_WhatCameIsKept_AndNothingIsTriedAgainAtOnce()
	{
		var time = new ManualTime(Morning);
		_silo.Fail = route => route == "similar" ? new SiloException(SiloFailure.Refused, 401, code: "no_session") : null;
		using var index = Index(time);

		await index.GetAsync();
		await index.Settled;
		var recs = index.Current!.Silo!.Recs!;

		Assert.Equal(1, _silo.Of("similar")); // a refusal isn't tried again
		Assert.Equal(1, _silo.Of("because")); // the first anchor's first list, then the stop
		Assert.Equal(2, recs.Rows.Count); // the rows that came are kept
		Assert.Empty(recs.Likes);
		Assert.Equal(0, _silo.Of("capability"));
		Assert.Equal(default, recs.ReadAt);
	}

	[Fact]
	public async Task WithMoreLikeAndForFansOfOff_NothingIsAsked_AndWhatWasKeptGoes()
	{
		var time = new ManualTime(Morning);
		using (var on = Index(time))
		{
			await on.GetAsync();
			await on.Settled;
			Assert.NotNull(on.Current!.Silo!.Recs);
		}

		var asked = _silo.Recs;
		time.Now += TimeSpan.FromHours(1);
		using var off = Index(time, wanted: false);
		await off.GetAsync();
		await off.Checking;
		await off.Settled;

		Assert.Equal(asked, _silo.Recs); // none asked
		Assert.Null(off.Current!.Silo!.Recs); // and the kept ones went (rule 9)
		Assert.NotEmpty(off.Current.Silo.Facts); // B1's facts stay
	}

	[Fact]
	public async Task ARouteTheProfileMayNotUse_IsNone_TheReadFinishes_AndWaitsForTheNextDay()
	{
		_silo.Fail = route => route == "rows" ? new SiloException(SiloFailure.Other, 403, code: "permission_denied") : null;
		using var index = Index(new ManualTime(Morning));

		await index.GetAsync();
		await index.Settled;
		var recs = index.Current!.Silo!.Recs!;

		Assert.Equal(1, _silo.Of("rows")); // not tried again
		Assert.Empty(recs.Rows);
		Assert.NotEqual(default, recs.ReadAt); // finished: the next is another day's
		Assert.Equal(SiloRecsRead.AnchorsMost, recs.Likes.Count); // the rest read
	}

	[Fact]
	public async Task WithoutAWholeNativeRead_NoRecommendationIsAsked()
	{
		_silo.Fail = route => route == "catalog" ? new SiloException(SiloFailure.Unreachable) : null;
		using var index = Index(new ManualTime(Morning));

		await index.GetAsync();
		await index.Settled;

		Assert.Equal(0, _silo.Recs); // the anchors' content ids come from the whole read
	}

	[Fact]
	public async Task TheSavedIndex_KeepsTheRecommendations_UnderShortNames_AndLoadsThem()
	{
		var time = new ManualTime(Morning);
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
		}

		var file = Directory.GetFiles(Path.Combine(_folder, "LibraryIndex"), "*.json").Single(x => !x.Contains("Reads", StringComparison.Ordinal));
		var root = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
		Assert.NotNull(root["Silo"]?["Recs"]?["rows"]);
		Assert.NotNull(root["Silo"]?["Recs"]?["like"]);
		Assert.DoesNotContain("Because you enjoy", root["Silo"]!["Recs"]!["rows"]![0]!["ids"]!.ToJsonString(), StringComparison.Ordinal);

		using var second = Index(time);
		var loaded = await second.SavedAsync();
		Assert.Equal(2, loaded!.Silo!.Recs!.Rows.Count);
		Assert.Equal(8, loaded.Silo.Recs.Likes.Count);
		Assert.Equal([FilmId(150)], loaded.Silo.Recs.NotInterested);
	}

	[Fact]
	public async Task AProfileThatMayNotMarkNotInterested_ReadsNoMarks()
	{
		_silo.Capability = "disabled";
		using var index = Index(new ManualTime(Morning));

		await index.GetAsync();
		await index.Settled;

		Assert.False(index.Current!.Silo!.Recs!.MayMarkNotInterested);
		Assert.Empty(index.Current.Silo.Recs.NotInterested);
		Assert.Equal(0, _silo.Of("marks"));
	}

	// ---- the Collections page

	/// <summary>Settings in memory: what was saved, else the default asked for.</summary>
	private sealed class MemorySettings : ILocalSettingsService
	{
		private readonly Dictionary<string, object?> _values = [];

		public JsonNode? ReadSettingRaw(string key) => null;

		public T ReadSetting<T>(string key, T defaultValue) => _values.TryGetValue(key, out var v) && v is T t ? t : defaultValue;

		public void SaveSetting<T>(string key, T value) => _values[key] = value;

		public void RemoveSetting(string key) => _values.Remove(key);

		public byte[] GetEntropyBytes() => [];
	}

	[Fact]
	public async Task TheCollectionsPage_ShowsForFansOf_BeforeMoreLike_NamedByPlayedTitles_WithSeeAllAndNarratorNames_AndOffTakesItAway()
	{
		var settings = new MemorySettings();
		using var index = Index(new ManualTime(Morning));
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([.. (await _client.Object.GetUserViewsOrNull())!]);
		_client.Setup(x => x.GetLibraryPeoplePage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		var store = new SmartCollectionStore(_client.Object, _homeCache, Path.Combine(_folder, "SmartCollections"), new CoreListLogger<SmartCollectionStore>());
		var commands = new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<FluentFin.Core.Settings.ISettings>());
		await index.GetAsync();
		await index.Settled; // the native read and Silo's recommendations in
		var vm = new FluentFin.Core.ViewModels.CollectionsViewModel(_client.Object, commands, index, store, settings);

		await vm.OnNavigatedTo(new FluentFin.Core.ViewModels.CollectionsPlace(FluentFin.Core.ViewModels.CollectionsSection.MadeByNixie));
		await vm.Reading;

		var titles = vm.Rows.Select(r => r.Title).ToList();
		var row = Assert.Single(vm.Rows, r => r.Kind == SmartCollectionKind.TasteCluster);
		Assert.Equal("For fans of", row.Title);
		Assert.True(titles.IndexOf("For fans of") < titles.IndexOf("More like")); // beside the categories, before More like
		Assert.Equal(["For fans of Film 000 and Film 001", "For fans of Film 006 and Film 007"], row.Tiles.Select(x => x.Nixie!.Title).Order());
		var first = row.Tiles.Single(x => x.Nixie!.Title.Contains("Film 000", StringComparison.Ordinal)).Nixie!;
		Assert.Equal("Silo's picks · With “Film 002” and “Film 003” · 34 films, 30 unwatched", first.ReasonText);
		Assert.StartsWith("For fans of Film 000 and Film 001, made by Nixie, taste, Silo's picks, With “Film 002” and “Film 003”, 34 films, 30 unwatched", first.TileAutomationName, StringComparison.Ordinal);
		Assert.DoesNotContain("Because you enjoy", string.Join(" ", vm.Rows.SelectMany(r => r.Tiles).Select(x => x.Nixie?.TileAutomationName)), StringComparison.Ordinal);
		Assert.Equal(FluentFin.Core.ViewModels.CollectionBrowse.BestForYouOrder, FluentFin.Core.ViewModels.NixieCollection.OrderOf(first));

		// See all: every taste cluster, in the row's order
		var grid = new FluentFin.Core.ViewModels.CollectionsViewModel(_client.Object, commands, index, store, settings);
		await grid.OnNavigatedTo(new FluentFin.Core.ViewModels.CollectionsPlace(FluentFin.Core.ViewModels.CollectionsSection.MadeByNixie, SmartCollectionKind.TasteCluster, SeeAll: true));
		await grid.Reading;
		Assert.Equal(row.Tiles.Select(x => x.Nixie!.Id), grid.GridTiles.Select(x => x.Nixie!.Id));
		Assert.Equal("For fans of", grid.Title);
		await grid.OnNavigatedFrom();

		// Settings: For fans of off takes the row away; More like still reads Silo's picks
		await vm.OnNavigatedFrom();
		var kinds = new CollectionsSettingsViewModel(settings).Kinds;
		var fans = Assert.Single(kinds, x => x.Name == "For fans of");
		Assert.Equal(CollectionsSettingsViewModel.TasteClusterText, fans.Description);
		fans.IsOn = false;
		Assert.True(CollectionSettings.SiloRecsWanted(settings));
		await vm.Returned(new FluentFin.Core.ViewModels.CollectionsPlace(FluentFin.Core.ViewModels.CollectionsSection.MadeByNixie), stale: false);
		Assert.DoesNotContain(vm.Rows, r => r.Kind == SmartCollectionKind.TasteCluster);
		Assert.DoesNotContain(vm.Rows.SelectMany(r => r.Tiles), x => x.Nixie?.Kind == SmartCollectionKind.TasteCluster);
		Assert.Single(kinds, x => x.Name == "More like").IsOn = false;
		Assert.False(CollectionSettings.SiloRecsWanted(settings)); // both off: the index asks Silo for none
	}

	[Fact]
	public void EveryKindOffIn191_KeepsMadeByNixieOff_TheTasteClustersToo_Once()
	{
		var settings = new MemorySettings();
		settings.SaveSetting(CollectionSettingKeys.KindsOff.Name, string.Join(",", CollectionSettings.Kinds191));
		settings.SaveSetting(CollectionSettingKeys.CategoriesSettled.Name, true);

		CollectionSettings.Migrate(settings);

		Assert.Contains(SmartCollectionKind.TasteCluster, CollectionSettings.KindsOff(settings));
		Assert.True(SmartCollectionKinds.Switched.All(CollectionSettings.KindsOff(settings).Contains)); // Made by Nixie stays off

		// once: turned on afterwards, it stays on
		CollectionSettings.Set(settings, CollectionSettingKeys.KindsOff, SmartCollectionKind.TasteCluster, on: true);
		CollectionSettings.Migrate(settings);
		Assert.DoesNotContain(SmartCollectionKind.TasteCluster, CollectionSettings.KindsOff(settings));

		// a 1.9 user with one kind on keeps the new kind on
		var some = new MemorySettings();
		some.SaveSetting(CollectionSettingKeys.KindsOff.Name, "Keyword");
		CollectionSettings.Migrate(some);
		Assert.DoesNotContain(SmartCollectionKind.TasteCluster, CollectionSettings.KindsOff(some));
	}

	// ---- Not interested (the title menu, on Silo only)

	/// <summary>Silo's own API for the writes: every request noted (method and path), answered with <see cref="Status"/>.</summary>
	private sealed class Writes : HttpMessageHandler
	{
		private readonly Lock _gate = new();

		public List<string> Seen { get; } = [];

		public int Status { get; set; } = 204;

		/// <summary>An answer that doesn't come for this long (the review's Minor 9).</summary>
		public TimeSpan Hang { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			lock (_gate)
			{
				Seen.Add($"{request.Method} {request.RequestUri!.PathAndQuery} profile={(request.Headers.TryGetValues("X-Profile-Id", out var profile) ? profile.Single() : "")}");
			}

			if (Hang > TimeSpan.Zero)
			{
				await Task.Delay(Hang, cancellationToken);
			}

			var answer = new HttpResponseMessage((System.Net.HttpStatusCode)Status) { Content = new StringContent(Status == 204 ? "" : "{}", System.Text.Encoding.UTF8, "application/json") };
			if (Status == 429)
			{
				answer.Headers.TryAddWithoutValidation("Retry-After", "2");
			}

			return answer;
		}
	}

	private const string LayerUser = "qa-user"; // the Jellyfin user's name: the bare account's (its primary profile's)

	private async Task<(LibraryIndex Index, SiloSessions Sessions, Writes Writes, SiloNotInterested Menu)> Signed(string? profileName = null, string jellyfinUser = LayerUser)
	{
		var index = Index(new ManualTime(Morning));
		await index.GetAsync();
		await index.Settled;
		var writes = new Writes();
		var own = SiloBudget.Fresh("b2-writes");
		var sessions = new SiloSessions(null, null, null) { CreateApi = (url, budget) => new SiloApi(new HttpClient(writes), url, budget), BudgetFor = _ => own };
		await sessions.KeepAsync("http://silo-layer", Guid.Parse("aaaaaaaa-0000-0000-0000-000000000b20"), new SiloKept { SiloUrl = "http://silo", AccessToken = "a", ProfileId = "p1", ProfileName = profileName }, null, remember: false);
		return (index, sessions, writes, new SiloNotInterested(sessions, index) { JellyfinUserName = () => jellyfinUser, WriteWait = TimeSpan.FromMilliseconds(400) });
	}


	private static BaseItemDto Item(int film) => new() { Id = FilmId(film), Name = $"Film {film:D3}", Type = BaseItemDto_Type.Movie };

	[Fact]
	public async Task NotInterested_IsOffered_ForAFilmOrShowSilosCatalogKnows_WithANativeSessionOnly()
	{
		var (index, sessions, _, menu) = await Signed();
		using var _ = index;

		Assert.False(menu.StateOf(FilmId(120), BaseItemDto_Type.Movie)); // offered, not marked
		Assert.True(menu.StateOf(FilmId(150), BaseItemDto_Type.Movie)); // marked in Silo's own apps: read with the recommendations
		Assert.Null(menu.StateOf(FilmId(120), BaseItemDto_Type.Episode)); // not an episode (Silo refuses those)
		Assert.Null(menu.StateOf(Guid.Parse("00000003-0b20-0000-0000-000000000001"), BaseItemDto_Type.Series)); // a show Silo's catalog didn't tie
		Assert.Null(menu.StateOf(null, BaseItemDto_Type.Movie));
		Assert.Equal(["Not interested"], ItemMenu.For(Item(120), null, includePlay: true, canEditSegments: false, notInterested: false).SelectMany(x => x).Where(x => x.Command == ItemMenuCommand.NotInterested).Select(x => x.Text));
		// the review's Minor 7: the marked title's entry is its own command (what it says is what it does)
		Assert.Equal(["Show in suggestions again"], ItemMenu.For(Item(150), null, includePlay: true, canEditSegments: false, notInterested: true).SelectMany(x => x).Where(x => x.Command == ItemMenuCommand.ShowInSuggestions).Select(x => x.Text));
		Assert.DoesNotContain(ItemMenu.For(Item(150), null, includePlay: true, canEditSegments: false, notInterested: true).SelectMany(x => x), x => x.Command == ItemMenuCommand.NotInterested);
		Assert.DoesNotContain(ItemMenu.For(Item(120), null, includePlay: true, canEditSegments: false).SelectMany(x => x), x => x.Command == ItemMenuCommand.NotInterested); // not Silo: none

		await sessions.SignOutAsync();
		Assert.Null(menu.StateOf(FilmId(120), BaseItemDto_Type.Movie)); // no native session: not offered
	}

	[Fact]
	public async Task NotInterested_SendsOnePut_LeavesTheTitleOutAtOnce_OffersAnUndo_AndDoesNothingElse()
	{
		var (index, _, writes, menu) = await Signed();
		using var _1 = index;
		var changed = 0;
		index.Changed += (_, _) => Interlocked.Increment(ref changed);
		var offers = new List<UndoOffer>();
		var refused = new List<string>();
		void Offered(object? s, UndoOffer x) { lock (offers) { offers.Add(x); } }
		void Refused(object? s, string x) { lock (refused) { refused.Add(x); } }
		ItemUserData.UndoOffered += Offered;
		ItemUserData.Refused += Refused;
		var asked = _silo.Recs + _silo.Of("catalog");
		try
		{
			Assert.True(await menu.SetAsync(Item(120), notInterested: true));

			Assert.Equal(["PUT /api/v2/not-interested/movie-tmdb-1120 profile=p1"], writes.Seen); // one write, as the session's profile
			Assert.Equal(asked, _silo.Recs + _silo.Of("catalog")); // no read for it
			Assert.Equal(1, changed); // the pages build again once
			Assert.Contains(FilmId(120), index.Current!.Silo!.Recs!.NotInterested);
			Assert.True(menu.StateOf(FilmId(120), BaseItemDto_Type.Movie));
			var clusters = new FluentFin.Core.SmartCollections.Builders.TasteClusterBuilder().Build(FluentFin.Core.SmartCollections.Builders.BuildContext.For(index.Current, Morning));
			Assert.All(clusters, x => Assert.DoesNotContain(FilmId(120), x.ItemIds));
			var offer = Assert.Single(offers.Where(x => x.Message.Contains("Film 120", StringComparison.Ordinal)));
			Assert.Equal("Film 120 won't be suggested.", offer.Message);
			Assert.DoesNotContain(refused, x => x.Contains("Film 120", StringComparison.Ordinal));

			// the Undo: one DELETE, and the title back
			Assert.True(await offer.Undo());
			Assert.Equal("DELETE /api/v2/not-interested/movie-tmdb-1120 profile=p1", writes.Seen[^1]);
			Assert.DoesNotContain(FilmId(120), index.Current!.Silo!.Recs!.NotInterested);
			Assert.False(menu.StateOf(FilmId(120), BaseItemDto_Type.Movie));
			Assert.Single(offers.Where(x => x.Message.Contains("Film 120", StringComparison.Ordinal))); // clearing offers no Undo
		}
		finally
		{
			ItemUserData.UndoOffered -= Offered;
			ItemUserData.Refused -= Refused;
		}
	}

	[Theory]
	[InlineData(500, "server")]
	[InlineData(422, "Couldn't mark Film 121 Not interested: Silo didn't take it for this title.")]
	[InlineData(429, "Couldn't mark Film 121 Not interested: Silo is busy just now. Try again in a minute.")]
	public async Task AMarkSiloDoesntTake_ChangesNothing_AndSaysWhy(int status, string said)
	{
		// the nit: the whole words (a 500 names the server's side, as a toggle's refusal does)
		said = said == "server" ? $"Couldn't mark Film 121 Not interested: {LoadMessages.ServerName()} had a problem answering just now. Try again; if it keeps happening, its owner may need to know." : said;
		var (index, _, writes, menu) = await Signed();
		using var _1 = index;
		writes.Status = status;
		var refused = new List<string>();
		void Refused(object? s, string x) { lock (refused) { refused.Add(x); } }
		ItemUserData.Refused += Refused;
		try
		{
			Assert.False(await menu.SetAsync(Item(121), notInterested: true));

			Assert.DoesNotContain(FilmId(121), index.Current!.Silo!.Recs!.NotInterested);
			Assert.False(menu.StateOf(FilmId(121), BaseItemDto_Type.Movie));
			var message = Assert.Single(refused.Where(x => x.Contains("Film 121", StringComparison.Ordinal)));
			Assert.Equal(said, message);
			Assert.DoesNotContain("your server", message, StringComparison.OrdinalIgnoreCase); // rule 11
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}
	}

	// ---- the review of B2 (2026-12-01): Majors 1 to 3, Minors 4 and 9, the nits

	private LibraryIndex Index(TimeProvider time, Func<string, CancellationToken, Task<JsonDocument>> get, Func<string, bool?>? profile = null) =>
		new(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), time)
		{
			PeopleWanted = () => false,
			NativeReader = _ => get,
			NativeBudget = _ => SiloBudget.Fresh(),
			NativePause = (_, _) => Task.CompletedTask,
			RecsWanted = () => true,
			RecsProfile = profile ?? (_ => true),
		};

	// Major 1: the start of a native read of what Silo added took the index before the mark; its publish laid the old list back
	[Fact]
	public async Task AMarkAndAClear_MadeWhileANativeReadIsUnderWay_StayWhenItPublishes_UntilSilosOwnListIsReadAgain()
	{
		var time = new ManualTime(Morning);
		var block = false;
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		async Task<JsonDocument> Get(string path, CancellationToken ct)
		{
			if (block && path.StartsWith("/api/v2/catalog?", StringComparison.Ordinal))
			{
				entered.TrySetResult();
				await gate.Task.WaitAsync(ct);
			}

			return await _silo.Get(path, ct);
		}

		using (var index = Index(time, Get))
		{
			await index.GetAsync();
			await index.Settled;
			Assert.Equal([FilmId(150)], index.Current!.Silo!.Recs!.NotInterested);

			block = true;
			time.Now += TimeSpan.FromHours(2); // what Silo added since is due: the read takes the index as it is now
			var visit = index.GetAsync();
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
			Assert.True(await index.MarkNotInterested([FilmId(42)], marked: true));
			Assert.True(await index.MarkNotInterested([FilmId(150)], marked: false)); // Silo's own mark, cleared here
			Assert.Equal([FilmId(42)], index.Current!.Silo!.Recs!.NotInterested); // at once
			gate.SetResult();
			await visit;
			await index.Checking;
			await index.Settled;

			Assert.Equal([FilmId(42)], index.Current!.Silo!.Recs!.NotInterested); // the read's publish kept both
		}

		using (var saved = Index(time, _silo.Get))
		{
			Assert.Equal([FilmId(42)], (await saved.SavedAsync())!.Silo!.Recs!.NotInterested); // and saved so
		}

		// the next day's recommendations read began after both: Silo's own list (the fake's: film 150) is what counts from then on
		time.Now += TimeSpan.FromDays(1);
		using var next = Index(time, _silo.Get);
		await next.GetAsync();
		await next.Checking;
		await next.Settled;
		Assert.Equal([FilmId(150)], next.Current!.Silo!.Recs!.NotInterested);
	}

	// Major 2: a close during the recommendations read, right after the day's whole native read (its day held on this PC)
	[Fact]
	public async Task ACloseDuringTheRecommendationsRead_KeepsTheWholeNativeReadsFacts()
	{
		var time = new ManualTime(Morning);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		async Task<JsonDocument> Blocking(string path, CancellationToken ct)
		{
			if (path.StartsWith("/api/v2/recommendations/for-you/rows", StringComparison.Ordinal))
			{
				entered.TrySetResult();
				await Task.Delay(Timeout.Infinite, ct);
			}

			return await _silo.Get(path, ct);
		}

		var first = Index(time, Blocking);
		await first.GetAsync();
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
		var pages = _silo.Of("catalog");
		first.Dispose(); // a close while the recommendations are read

		time.Now += TimeSpan.FromMinutes(5);
		using var second = Index(time, _silo.Get);
		await second.GetAsync();
		await second.Checking;
		await second.Settled;

		Assert.Equal(300, second.Current!.Silo!.Facts.Count); // the whole read's facts were kept before the recommendations
		Assert.Equal(pages, _silo.Of("catalog")); // and its day holds: no whole read again
		Assert.Equal(2, second.Current.Silo.Recs!.Rows.Count); // the recommendations, asked again at this start
	}

	// Major 3: the native session acts as another profile than the Jellyfin user's
	[Fact]
	public async Task ANativeSessionOfAnotherProfile_ReadsNoRecommendations_AndTakesKeptOnesAway_WhileNotKnown_NothingHappens()
	{
		var time = new ManualTime(Morning);
		using (var mine = Index(time, _silo.Get))
		{
			await mine.GetAsync();
			await mine.Settled;
			Assert.NotNull(mine.Current!.Silo!.Recs);
		}

		var asked = _silo.Recs;
		time.Now += TimeSpan.FromDays(1); // due again
		using (var unknown = Index(time, _silo.Get, profile: _ => null))
		{
			await unknown.GetAsync();
			await unknown.Checking;
			await unknown.Settled;
			Assert.Equal(asked, _silo.Recs); // not known yet: none asked
			Assert.NotNull(unknown.Current!.Silo!.Recs); // and nothing taken
		}

		using var other = Index(time, _silo.Get, profile: _ => false);
		await other.GetAsync();
		await other.Checking;
		await other.Settled;

		Assert.Equal(asked, _silo.Recs); // none asked
		Assert.Null(other.Current!.Silo!.Recs); // another profile's: what was kept goes
		Assert.Equal(300, other.Current.Silo.Facts.Count); // the catalog's facts stay
	}

	// 1.11 base: B2's check is B0's rule (SiloLayerUser.ProfileOf), not a copy of it
	[Theory]
	[InlineData(null, null, false, "qa-user", true)] // the primary profile: the bare account name
	[InlineData("qa-user", null, false, "qa-user", true)] // the profile named after the account
	[InlineData("Kids", null, false, "qa-user#kids", true)]
	[InlineData("Kids", null, true, "qa-user#Kids", true)] // a PIN profile, named after the #
	[InlineData("Kids", null, false, "qa-user", false)]
	[InlineData("Kids", null, false, "qa-user#Main", false)]
	[InlineData(null, null, false, "qa-user#Kids", false)]
	[InlineData(null, "Main", false, "qa-user#Main", true)] // the primary, its own name kept (B0 keeps a sign-in as "qa-user#Main")
	[InlineData(null, "Main", false, "qa-user#main", true)]
	[InlineData(null, "Main", false, "qa-user#Kids", false)]
	[InlineData(null, null, false, "qa-user#Main", false)] // kept before 1.11, the primary's name unknown: not offered, never another's
	[InlineData(null, "Main", true, "qa-user", false)] // a primary with a PIN: Silo signs no bare name in as it (B0)
	[InlineData(null, "qa-user", true, "qa-user", true)] // ... unless it is named like the account
	public void TheLayersUserName_NamesTheProfileTheNativeSessionMustBe(string? profile, string? primaryName, bool pin, string jellyfinUser, bool same)
	{
		var session = new SiloKept { SiloUrl = "http://silo", AccessToken = "a", ProfileId = "p1", ProfileName = profile, PrimaryName = primaryName, ProfileToken = pin ? "proof" : null };
		Assert.Equal(same, SiloSessions.IsProfileOf(session, jellyfinUser));
		Assert.Equal(same, SiloLayerUser.ProfileOf([session.AsProfile()], jellyfinUser)?.Id == "p1"); // B0's own rule says the same
	}

	[Fact]
	public async Task APrimarySession_KeptWithItsOwnName_ActsAsTheJellyfinUserNamedAfterIt()
	{
		var sessions = new SiloSessions(null, null, null);
		var user = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000b21");
		await sessions.KeepAsync("http://silo-layer", user, new SiloKept { SiloUrl = "http://silo", AccessToken = "a", ProfileId = "p1", PrimaryName = "Main" }, null, remember: false);
		var key = HomeCache.FileKey("http://silo-layer", user);
		Assert.True(sessions.ActsAs(key, "qa-user#Main"));
		Assert.True(sessions.ActsAs(key, "qa-user"));
		Assert.False(sessions.ActsAs(key, "qa-user#Kids"));
		Assert.Equal(("http://silo", (string?)null, false), sessions.Describe(key)); // the words still name no profile for the primary
	}

	[Fact]
	public async Task NotInterested_OfAnotherProfilesSession_IsNotOffered_NorWritten()
	{
		var (index, sessions, writes, menu) = await Signed(profileName: "Kids", jellyfinUser: "qa-user#Main");
		using var _1 = index;
		var refused = new List<string>();
		void Refused(object? s, string x) { lock (refused) { refused.Add(x); } }
		ItemUserData.Refused += Refused;
		try
		{
			Assert.Null(menu.StateOf(FilmId(120), BaseItemDto_Type.Movie)); // not offered
			Assert.False(await menu.SetAsync(Item(120), notInterested: true));
			Assert.Empty(writes.Seen); // nothing sent as another profile
			Assert.Equal("Couldn't mark Film 120 Not interested: Silo's suggestions aren't read for this profile yet. Try again in a moment.", Assert.Single(refused.Where(x => x.Contains("Film 120", StringComparison.Ordinal))));
			Assert.False(sessions.ActsAs(index.Account, "qa-user#Main"));
			Assert.Null(sessions.ActsAs(index.Account, "")); // the Jellyfin user's name not known yet
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}

		var (own, _, _, kids) = await Signed(profileName: "Kids", jellyfinUser: "qa-user#kids");
		using var _2 = own;
		Assert.False(kids.StateOf(FilmId(120), BaseItemDto_Type.Movie)); // its own profile: offered
	}

	// Minor 9: a pause Silo asked for, or no answer in time: "Silo is busy", and nothing marked
	[Fact]
	public async Task AMark_WhileSiloAskedForAPause_OrWithNoAnswerInTime_SaysSiloIsBusy_AndMarksNothing()
	{
		var (index, sessions, writes, menu) = await Signed();
		using var _1 = index;
		var refused = new List<string>();
		void Refused(object? s, string x) { lock (refused) { refused.Add(x); } }
		ItemUserData.Refused += Refused;
		try
		{
			sessions.Budget(index.Account).HoldFor(TimeSpan.FromMinutes(1));
			var held = System.Diagnostics.Stopwatch.StartNew();
			Assert.False(await menu.SetAsync(Item(122), notInterested: true));
			Assert.True(held.Elapsed < TimeSpan.FromSeconds(3), $"{held.ElapsedMilliseconds} ms"); // not the minute's wait
			Assert.Empty(writes.Seen);

			var (late, _, slow, lateMenu) = await Signed();
			using var _2 = late;
			slow.Hang = TimeSpan.FromSeconds(30);
			var waited = System.Diagnostics.Stopwatch.StartNew();
			Assert.False(await lateMenu.SetAsync(Item(123), notInterested: true));
			Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), $"{waited.ElapsedMilliseconds} ms"); // bounded (400 ms here)
			Assert.DoesNotContain(FilmId(123), late.Current!.Silo!.Recs!.NotInterested);

			Assert.Equal(SiloNotInterested.BusyText("Couldn't mark Film 122 Not interested"), Assert.Single(refused.Where(x => x.Contains("Film 122", StringComparison.Ordinal))));
			Assert.Equal(SiloNotInterested.BusyText("Couldn't mark Film 123 Not interested"), Assert.Single(refused.Where(x => x.Contains("Film 123", StringComparison.Ordinal))));
			Assert.Equal("Couldn't mark Film 122 Not interested: Silo is busy just now. Try again in a minute.", SiloNotInterested.BusyText("Couldn't mark Film 122 Not interested"));
		}
		finally
		{
			ItemUserData.Refused -= Refused;
		}
	}

	[Fact]
	public async Task TheHoursBudgetSpent_StopsTheRecommendationsRead()
	{
		var budget = SiloBudget.Fresh();
		using var index = Index(new ManualTime(Morning), budget: budget);
		await index.GetAsync();
		await index.Settled;
		var asked = _silo.Recs;
		Assert.True(asked > 0);

		// a read of the next day with the account's hour spent by its other reads: nothing asked
		var spent = SiloBudget.Fresh();
		for (var i = 0; i <= SiloBudget.HourlyMost; i++)
		{
			spent.Count();
		}

		var read = new SiloRecsRead(_silo.Get, spent, new ManualTime(Morning.AddDays(1)), null);
		var (recs, complete, _) = await read.ReadAsync(index.Current!, SiloRecsRead.AnchorsOf(index.Current!, index.Current!.Silo, Morning.AddDays(1)), CancellationToken.None);

		Assert.False(complete);
		Assert.Equal(asked, _silo.Recs);
		Assert.Equal(0, read.Requests);
		Assert.Equal(2, recs.Rows.Count); // what the index had stays
	}

	// ---- 1.12 (silo, B4): the profile's ratings

	[Fact]
	public async Task TheRatings_AreReadOnTheirOwn_TiedToTheIndexsTitles_WithWhenEachWasSet()
	{
		_silo.Ratings = [(5, 9, "2026-12-04T10:00:00.000Z"), (6, 2, "2026-12-03T10:00:00.000Z"), (7, 6, "2026-12-02T10:00:00.000Z"), (5, 3, "2026-11-01T10:00:00.000Z"), (900, 10, "2026-12-01T10:00:00.000Z")];
		var log = new CoreListLogger<LibraryIndex>();
		using var index = Index(new ManualTime(Morning), log: log);

		await index.GetAsync();
		await index.Settled;
		var ratings = index.Current!.Silo!.Ratings!;

		// the newest score of a title; one the index hasn't (film 900) left out
		Assert.Equal(new Dictionary<Guid, int> { [FilmId(5)] = 9, [FilmId(6)] = 2, [FilmId(7)] = 6 }, ratings.Scores);
		Assert.Equal(DateTimeOffset.Parse("2026-12-04T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture), ratings.At[FilmId(5)]);
		Assert.Equal(1, _silo.Of("ratings"));
		Assert.Equal(Morning, ratings.ReadAt);
		Assert.Contains(log.Entries, x => x.Message.Contains("Silo's ratings: 3 titles rated, 1 requests", StringComparison.Ordinal));
		Assert.NotNull(index.Current.Silo.Recs); // the recommendations read apart
		Assert.Equal([FilmId(6)], RatedTitles.Disliked(index.Current));
		Assert.Contains(FilmId(6), NotInterestedTitles.LeftOut(index.Current));
		Assert.DoesNotContain(FilmId(6), NotInterestedTitles.Of(index.Current)); // the title menu's own mark stays its own
	}

	// the review's 4: with More like and For fans of both off, the ratings are still read (on their own path) and laid over at once, so a
	// disliked title leaves the candidates and a liked one anchors; nothing of the recommendations is asked
	[Fact]
	public async Task WithMoreLikeAndForFansOfOff_TheRatingsAreStillRead_AndOneLaidTakesEffectAtOnce()
	{
		_silo.Ratings = [(6, 2, "2026-12-03T10:00:00.000Z"), (5, 9, "2026-12-04T10:00:00.000Z")];
		using var index = Index(new ManualTime(Morning), wanted: false);

		await index.GetAsync();
		await index.Settled;

		Assert.Null(index.Current!.Silo!.Recs);
		Assert.Equal(0, _silo.Recs);
		Assert.Equal(1, _silo.Of("ratings"));
		Assert.Contains(FilmId(6), NotInterestedTitles.LeftOut(index.Current));
		Assert.Contains(FilmId(5), RatedTitles.Liked(index.Current));

		Assert.True(await index.LayRatings([(FilmId(120), 2), (FilmId(5), 0)]));
		Assert.Contains(FilmId(120), NotInterestedTitles.LeftOut(index.Current!));
		Assert.DoesNotContain(FilmId(5), RatedTitles.Liked(index.Current!));
		Assert.Equal(1, _silo.Of("ratings")); // nothing asked for it
	}

	// "no extra requests when nothing changed": one cursor-paged read a local day, none at a visit or a restart the same day; a read that
	// brings the same ratings is kept quietly (SiloRatings.SameScores: the read times aside)
	[Fact]
	public async Task TheRatings_AreReadOnceALocalDay_AndAReadThatBringsNothingNewIsTheSame()
	{
		_silo.Ratings = [(6, 2, "2026-12-03T10:00:00.000Z")];
		var time = new ManualTime(Morning);
		using (var first = Index(time, wanted: false))
		{
			await first.GetAsync();
			await first.Settled;
			for (var visit = 0; visit < 4; visit++)
			{
				time.Now += TimeSpan.FromMinutes(40);
				await first.GetAsync();
				await first.Checking;
				await first.Settled;
			}

			Assert.Equal(1, _silo.Of("ratings"));
		}

		time.Now += TimeSpan.FromHours(2); // a restart the same day
		using var second = Index(time, wanted: false);
		await second.GetAsync();
		await second.Checking;
		await second.Settled;
		Assert.Equal(1, _silo.Of("ratings"));
		Assert.Equal(2, second.Current!.Silo!.Ratings!.Scores[FilmId(6)]);

		var before = second.Current!.Silo!.Ratings!;
		time.Now += TimeSpan.FromDays(1); // the next day: read again, the same ratings
		await second.GetAsync();
		await second.Checking;
		await second.Settled;
		Assert.Equal(2, _silo.Of("ratings"));
		var after = second.Current!.Silo!.Ratings!;
		Assert.Equal(time.Now, after.ReadAt); // its day kept
		Assert.True(after.SameScores(before)); // nothing new: nothing to build again for
		Assert.False(after.SameScores(after with { Scores = new Dictionary<Guid, int> { [FilmId(6)] = 3 } }));
		Assert.False(after.SameScores(after with { At = new Dictionary<Guid, DateTimeOffset>() }));
	}

	// ---- the 1.12 review (Minor): one read of the ratings a local day, shared by the Journal and the index

	private static readonly string ProfileKey = HomeCache.FileKey("http://silo-layer", Guid.Parse("aaaaaaaa-0000-0000-0000-000000000b20"));

	// the Journal's side: the app's Silo client over the same Silo, its ratings requests counted with the index's (FakeSilo's "ratings")
	private SiloClient JournalSide(SiloRatingsDay day) => new(new CoreListLogger<SiloClient>())
	{
		HomeSessionForTests = new FakeHomeSession
		{
			Answer = (method, path, _) =>
			{
				if (method != HttpMethod.Get)
				{
					return new(204);
				}

				using var doc = _silo.Get(path, CancellationToken.None).GetAwaiter().GetResult();
				return new(200, doc.RootElement.GetRawText());
			},
		},
		RatingsKeyForTests = ProfileKey,
		RatingsDay = day,
	};

	private static Guid Silo(int film) => SiloIds.Compat(SiloIdKind.Item, $"movie-tmdb-{1000 + film}");

	[Fact]
	public async Task TheJournalsReadAtSignIn_IsTheIndexsReadOfTheDay_OneRequestForBoth()
	{
		_silo.Ratings = [(5, 9, "2026-12-04T10:00:00.000Z"), (6, 2, "2026-12-03T10:00:00.000Z")];
		var time = new ManualTime(Morning);
		var day = new SiloRatingsDay(time);
		var journal = JournalSide(day);

		var read = await journal.ReadRatingsAsync(fresh: false); // the Journal's sync at sign-in
		Assert.Equal([Silo(5), Silo(6)], read!.Items.Select(x => x.ItemId));
		Assert.Equal(1, _silo.Of("ratings"));

		using var index = Index(time, day: day);
		await index.GetAsync();
		await index.Settled;

		Assert.Equal(1, _silo.Of("ratings")); // the index's day read used the Journal's
		Assert.Equal(new Dictionary<Guid, int> { [FilmId(5)] = 9, [FilmId(6)] = 2 }, index.Current!.Silo!.Ratings!.Scores);
		Assert.Equal(Morning, index.Current.Silo.Ratings.ReadAt); // its day held, as after its own read
	}

	[Fact]
	public async Task TheIndexsReadOfTheDay_IsTheJournals_AndTheDiarysSyncReadsAgain()
	{
		_silo.Ratings = [(5, 9, "2026-12-04T10:00:00.000Z"), (6, 2, "2026-12-03T10:00:00.000Z")];
		var time = new ManualTime(Morning);
		var day = new SiloRatingsDay(time);
		using var index = Index(time, day: day);
		await index.GetAsync();
		await index.Settled;
		Assert.Equal(1, _silo.Of("ratings"));

		var journal = JournalSide(day);
		var read = await journal.ReadRatingsAsync(fresh: false);

		Assert.Equal(1, _silo.Of("ratings"));
		Assert.True(read!.Whole);
		Assert.Equal([(Silo(5), 9), (Silo(6), 2)], read.Items.Select(x => (x.ItemId, x.Rating)));

		await journal.ReadRatingsAsync(); // the Diary's Sync
		Assert.Equal(2, _silo.Of("ratings"));

		time.Now += TimeSpan.FromDays(1); // the next local day
		await journal.ReadRatingsAsync(fresh: false);
		Assert.Equal(3, _silo.Of("ratings"));
	}

	[Fact]
	public async Task ALocalChange_IsLaidOverTheDaysList_SoNeitherTakesItBack()
	{
		_silo.Ratings = [(5, 9, "2026-12-04T10:00:00.000Z"), (6, 2, "2026-12-03T10:00:00.000Z")];
		var time = new ManualTime(Morning);
		var day = new SiloRatingsDay(time);
		using var index = Index(time, day: day);
		await index.GetAsync();
		await index.Settled;
		var journal = JournalSide(day);

		time.Now += TimeSpan.FromMinutes(5);
		Assert.True(await journal.SaveRatingAsync(Silo(7), 8)); // sent at once
		Assert.True(await journal.SaveRatingAsync(Silo(6), 0)); // a clear
		var today = journal.ReadToday();

		Assert.Equal([(Silo(7), 8), (Silo(5), 9)], today!.Items.Select(x => (x.ItemId, x.Rating))); // newest first, the cleared one gone
		Assert.Equal(time.Now, today.Items[0].RatedAt);
		Assert.Equal(1, _silo.Of("ratings"));
	}

	[Fact]
	public async Task ARatingsRouteSiloDoesntServe_IsNotKeptForTheJournal()
	{
		// a 404 is "none" for the index; kept, the Journal would read it as Silo's whole list (and clear every rating it holds)
		_silo.Fail = route => route == "ratings" ? new SiloException(SiloFailure.Other, 404) : null;
		var time = new ManualTime(Morning);
		var day = new SiloRatingsDay(time);
		using var index = Index(time, day: day);
		await index.GetAsync();
		await index.Settled;
		Assert.Empty(index.Current!.Silo!.Ratings!.Scores);

		Assert.Null(day.Today(ProfileKey));
		Assert.Null(await JournalSide(day).ReadRatingsAsync(fresh: false)); // its own read: Silo's 404, no list
		Assert.Equal(2, _silo.Of("ratings"));
	}

	[Fact]
	public async Task ARatingsReadThatFails_KeepsTheRatingsHad_AndTheReadIsTriedAgainLater()
	{
		_silo.Fail = route => route == "ratings" ? new SiloException(SiloFailure.Unreachable) : null;
		var time = new ManualTime(Morning);
		int tried;
		using (var first = Index(time))
		{
			await first.GetAsync();
			await first.Settled;
			var ratings = first.Current!.Silo!.Ratings!;

			Assert.Empty(ratings.Scores);
			Assert.Equal(default, ratings.ReadAt); // not a whole read: asked again after the half hour
			Assert.Equal(Morning, ratings.TriedAt);
			Assert.Equal(2, first.Current.Silo.Recs!.Rows.Count); // the recommendations came all the same
			Assert.NotEqual(default, first.Current.Silo.Recs.ReadAt);
			tried = _silo.Of("ratings");
		}

		_silo.Fail = null;
		_silo.Ratings = [(6, 2, "2026-12-03T10:00:00.000Z")];
		time.Now += TimeSpan.FromMinutes(10); // a restart within the half hour: not asked
		using (var second = Index(time))
		{
			await second.GetAsync();
			await second.Checking;
			await second.Settled;
			Assert.Equal(tried, _silo.Of("ratings"));
		}

		time.Now += TimeSpan.FromMinutes(30);
		using var third = Index(time);
		await third.GetAsync();
		await third.Checking;
		await third.Settled;
		Assert.Equal(tried + 1, _silo.Of("ratings"));
		Assert.Equal(2, third.Current!.Silo!.Ratings!.Scores[FilmId(6)]);
	}

	[Fact]
	public async Task ARatingLaidOver_TakesEffectAtOnce_EveryCopy_AndAClearTakesItAway()
	{
		using var index = Index(new ManualTime(Morning));
		await index.GetAsync();
		await index.Settled;
		var changed = 0;
		index.Changed += (_, _) => Interlocked.Increment(ref changed);
		var asked = _silo.Recs + _silo.Of("ratings") + _silo.Of("catalog");

		Assert.True(await index.LayRatings([(FilmId(120), 2), (FilmId(121), 9)]));

		var ratings = index.Current!.Silo!.Ratings!;
		Assert.Equal(2, ratings.Scores[FilmId(120)]);
		Assert.Equal(9, ratings.Scores[FilmId(121)]);
		Assert.Equal(Morning, ratings.At[FilmId(121)]);
		Assert.Contains(FilmId(120), NotInterestedTitles.LeftOut(index.Current));
		Assert.Contains(FilmId(121), RatedTitles.Liked(index.Current));
		Assert.Equal(1, changed); // the pages build again once for the two
		Assert.Equal(asked, _silo.Recs + _silo.Of("ratings") + _silo.Of("catalog")); // nothing asked for it

		Assert.True(await index.LayRatings([(FilmId(120), 0)]));
		Assert.False(index.Current!.Silo!.Ratings!.Scores.ContainsKey(FilmId(120)));
		Assert.DoesNotContain(FilmId(120), NotInterestedTitles.LeftOut(index.Current));
		Assert.False(await index.LayRatings([])); // nothing to lay
	}

	[Fact]
	public async Task ForAServerThatIsntSilo_NoRatingIsLaid()
	{
		using var index = new LibraryIndex(_client.Object, _homeCache, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), new ManualTime(Morning))
		{
			PeopleWanted = () => false,
		};
		await index.GetAsync();
		await index.Settled;

		Assert.Null(index.Current!.Silo);
		Assert.False(await index.LayRatings([(FilmId(120), 2)]));
		Assert.Empty(RatedTitles.Of(index.Current!));
	}

	[Fact]
	public async Task MadeByNixie_FollowsTheJournalsRatings_OfTheSignedInProfileOnly()
	{
		using var index = Index(new ManualTime(Morning));
		await index.GetAsync();
		await index.Settled;
		using var journal = new Journal.TempJournal();
		using var follow = RatedTitles.Follow(journal.Service, index);

		journal.Service.RaiseRatingsOnServer(Journal.TempJournal.Bob, [(FilmId(130), 2)]); // not the one signed in
		journal.Service.RaiseRatingsOnServer(Journal.TempJournal.Alice, [(FilmId(131), 2)]);

		var until = DateTime.UtcNow.AddSeconds(10);
		while (!RatedTitles.Of(index.Current!).ContainsKey(FilmId(131)) && DateTime.UtcNow < until)
		{
			await Task.Delay(10);
		}

		Assert.Equal(2, RatedTitles.Of(index.Current!)[FilmId(131)]);
		Assert.False(RatedTitles.Of(index.Current!).ContainsKey(FilmId(130)));

		follow.Dispose();
		journal.Service.RaiseRatingsOnServer(Journal.TempJournal.Alice, [(FilmId(132), 2)]);
		await Task.Delay(100);
		Assert.False(RatedTitles.Of(index.Current!).ContainsKey(FilmId(132)));
	}
}
