using System.Globalization;
using System.Text.Json;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S4): Home on the app's own seam: S2's catalog session (begun by S1's sign-in, <see cref="SiloClient.BeginCatalog"/>)
/// gives Home its reads, budget, mappers and ids; nothing before it or after its end. The cards are mapped by S2's mapper (no second one),
/// from answers shaped as the QA server's.
/// </summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class SiloHomeNativeTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-s4-home-" + Guid.NewGuid().ToString("N"));
	private readonly List<string> _asked = [];
	private readonly Dictionary<string, string> _answers = new(StringComparer.Ordinal);
	private readonly SiloClient _client = new() { HomeTime = TimeProvider.System, RewatchSettings = Moq.Mock.Of<Settings.ISettings>(x => x.LeaveOutRewatching == true) };

	public void Dispose()
	{
		_client.EndCatalog();
		if (Directory.Exists(_folder))
		{
			Directory.Delete(_folder, recursive: true);
		}
	}

	private void Begin() => _client.BeginCatalog(Read, SiloBudget.Fresh(), new SiloIds(_folder, "qa-server"), usePictures: false);

	// S1's read, stood in for: the answer whose path the request starts with
	private Task<JsonDocument> Read(string pathAndQuery, CancellationToken cancellationToken)
	{
		lock (_asked)
		{
			_asked.Add(pathAndQuery);
		}

		var match = _answers.Where(x => pathAndQuery.StartsWith(x.Key, StringComparison.Ordinal)).OrderByDescending(x => x.Key.Length).Select(x => x.Value).FirstOrDefault();
		return match is null ? Task.FromException<JsonDocument>(new SiloException(SiloFailure.Other, 404, code: "not_found")) : Task.FromResult(JsonDocument.Parse(match));
	}

	private const string Section = "154015615873494125";

	private void QaHome()
	{
		_answers["/api/v2/home/sections?"] = """{"sections":[{"id":"154015615873494125","section_type":"continue_watching","title":"Continue Watching","items":[]}]}""";
		_answers[$"/api/v2/home/sections/{Section}/items"] = """
			{"id":"154015615873494125","section_type":"continue_watching","title":"Continue Watching","featured":false,"item_limit":100,"total_count":3,
			 "is_custom":false,"customized":false,"items":[
			  {"content_id":"movie-tmdb-10378","play_content_id":"movie-tmdb-10378","type":"movie","title":"Big Buck Bunny","year":2008,"runtime":8,
			   "genres":["Animation"],"keywords":[],"status":"matched","position_seconds":6,"duration_seconds":90,"progress_updated_at":"2026-12-02T07:31:04.000Z",
			   "poster_url":"/api/v2/artwork/tmdb/movies/10378/poster/w500.ab.webp?exp=1&sig=redacted","item_source":"in_progress",
			   "user_state":{"played":false,"is_favorite":false,"in_watchlist":false,"not_interested":false}},
			  {"content_id":"episode-tvdb-405920-1-2","play_content_id":"episode-tvdb-405920-1-2","type":"episode","title":"Episode Two","series_id":"series-tvdb-405920",
			   "series_title":"A Show","season_number":1,"episode_number":2,"runtime":24,"genres":[],"keywords":[],"status":"matched","item_source":"next_up",
			   "user_state":{"played":false,"is_favorite":false,"in_watchlist":false,"not_interested":false}},
			  {"content_id":"episode-tvdb-73587-1-1","play_content_id":"episode-tvdb-73587-1-1","type":"episode","title":"Where Is Everybody?","series_id":"series-tvdb-73587",
			   "series_title":"The Twilight Zone","season_number":1,"episode_number":1,"runtime":25,"genres":[],"keywords":[],"status":"matched","position_seconds":3.5,
			   "duration_seconds":60,"progress_updated_at":"2026-12-02T07:30:51.000Z","item_source":"in_progress",
			   "user_state":{"played":false,"is_favorite":false,"in_watchlist":false,"not_interested":false}}]}
			""";
	}

	[Fact]
	public async Task BeforeANativeSession_AndAfterItsEnd_HomeAsksNothing()
	{
		QaHome();
		Assert.Null(await _client.GetContinueWatching());

		Begin();
		Assert.NotNull(await _client.GetContinueWatching());
		_client.EndCatalog();
		_asked.Clear();

		Assert.Null(await _client.GetContinueWatching());
		Assert.Null(await _client.SetIsFavorite(new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-603") }, true));
		Assert.Empty(_asked);
	}

	[Fact]
	public async Task TheRows_AreMappedByTheCatalogsMapper()
	{
		QaHome();
		Begin();

		var continuing = (await _client.GetContinueWatching())!.Items!;
		var nextUp = (await _client.GetNextUp())!.Items!;

		// 1.23.3: no Next up row listed (Next Up mode "combined"): the row's titles under way in its order, its next episode Home's Next up
		Assert.Equal(["Big Buck Bunny", "Where Is Everybody?"], continuing.Select(x => x.Name));
		Assert.Equal(["Episode Two"], nextUp.Select(x => x.Name));
		var bunny = continuing[0];
		Assert.Equal(SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-10378"), bunny.Id);
		Assert.Equal(BaseItemDto_Type.Movie, bunny.Type);
		Assert.Equal(TimeSpan.FromSeconds(6).Ticks, bunny.UserData!.PlaybackPositionTicks);
		Assert.Equal(DateTimeOffset.Parse("2026-12-02T07:31:04.000Z", CultureInfo.InvariantCulture), bunny.UserData.LastPlayedDate);
		var episode = continuing[1];
		Assert.Equal(BaseItemDto_Type.Episode, episode.Type);
		Assert.Equal(SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587"), episode.SeriesId);
		Assert.Equal("The Twilight Zone", episode.SeriesName);
		var next = nextUp[0];
		Assert.Equal("Episode Two", next.Name);
		Assert.Equal((1, 2), (next.ParentIndexNumber, next.IndexNumber));

		// the reads went the catalog session's way (the rows' shared read: SiloHomeTests)
		Assert.Contains(_asked, x => x.StartsWith($"/api/v2/home/sections/{Section}/items?image_size=medium&backdrop_width=1920&item_limit=100", StringComparison.Ordinal));
		Assert.Equal("next_up", _client.CatalogMap!.ItemSource(next.Id!.Value));
	}

	[Fact]
	public async Task AWrite_WaitsForS1sSession_AndSendsNothingMeanwhile()
	{
		QaHome();
		Begin();
		var card = (await _client.GetContinueWatching())!.Items![0];
		_asked.Clear();

		Assert.Null(await _client.SetIsFavorite(card, true));
		Assert.False(await _client.DismissAsync(card, HomeSurface.ContinueWatching));
		Assert.False(await _client.SetResumePosition(card.Id!.Value, 0));
		Assert.Empty(_asked); // a write never goes as a read
	}

	[Fact]
	public async Task ASeriesNextUp_IsAFreshRead_AndARereadThatNamesNoneClearsTheKeptOne()
	{
		Begin();
		_answers["/api/v2/catalog/items/series-tvdb-73587?"] = """
			{"content_id":"series-tvdb-73587","play_content_id":"episode-tvdb-73587-1-2","type":"series","title":"The Twilight Zone","genres":[],"keywords":[],
			 "status":"matched","user_state":{"played":false,"is_favorite":false,"in_watchlist":false,"not_interested":false},
			 "user_data":{"watched_count":1,"unplayed_count":5,"in_progress_count":0,"played":false}}
			""";
		_answers["/api/v2/catalog/items/episode-tvdb-73587-1-2?"] = """
			{"content_id":"episode-tvdb-73587-1-2","play_content_id":"episode-tvdb-73587-1-2","type":"episode","title":"One for the Angels","series_id":"series-tvdb-73587",
			 "series_title":"The Twilight Zone","season_number":1,"episode_number":2,"genres":[],"keywords":[],"status":"matched",
			 "user_state":{"played":false,"is_favorite":false,"in_watchlist":false,"not_interested":false}}
			""";
		var series = await _client.GetItem(SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587")); // the series page (S2's read)
		_asked.Clear();

		var next = await _client.GetNextUp(series!);

		Assert.Equal("One for the Angels", Assert.Single(next!.Items!).Name);
		// the review's Minor 4: read fresh (the page's card can be older than a play), not taken from what the page's read kept
		Assert.Equal(["/api/v2/catalog/items/series-tvdb-73587?image_size=small", "/api/v2/catalog/items/episode-tvdb-73587-1-2?image_size=medium"], _asked);
		Assert.Equal("episode-tvdb-73587-1-2", _client.CatalogMap!.PlayContentId(series!.Id!.Value));

		// watched to the end since: the re-read names no next episode, and the kept one goes with it
		_answers["/api/v2/catalog/items/series-tvdb-73587?"] = """
			{"content_id":"series-tvdb-73587","type":"series","title":"The Twilight Zone","genres":[],"keywords":[],"status":"matched",
			 "user_state":{"played":true,"is_favorite":false,"in_watchlist":false,"not_interested":false},
			 "user_data":{"watched_count":6,"unplayed_count":0,"in_progress_count":0,"played":true}}
			""";
		Assert.Empty((await _client.GetNextUp(series))!.Items!);
		Assert.Null(_client.CatalogMap!.PlayContentId(series.Id!.Value));
	}

	[Fact]
	public async Task TheCollectionsList_OpensByS2sCollectionPages()
	{
		Begin();
		_answers["/api/v2/collections/server"] = """{"libraries":[{"library_id":"1","library_name":"Movies","total_count":1,"collections":[{"id":"154570040216177306","title":"Nixie QA Matrix Pair","poster_url":"","item_count":2,"poster_is_collage":false}]}]}""";
		_answers["/api/v2/collections"] = """{"groups":[],"items":[{"id":"1da14938-5817-44f4-aace-07f58d3de1d8","name":"Nixie QA Personal Pair","item_count":2,"poster_url":"","poster_is_collage":true}]}""";

		var sets = (await _client.GetBoxSets())!.Items!;

		Assert.Equal(["Nixie QA Matrix Pair", "Nixie QA Personal Pair"], sets.Select(x => x.Name));
		Assert.All(sets, x => Assert.Equal(BaseItemDto_Type.BoxSet, x.Type));
		// the server's collection by Silo's numeric rule (the layer's BoxSet id, checked live), the profile's by name
		Assert.Equal(Guid.Parse("0a000000-0000-0000-0225-24a1f400ca9a"), sets[0].Id);
		Assert.Equal(("library", "1"), _client.CatalogMap!.CollectionOf(sets[0].Id!.Value));
		Assert.Equal(("user", (string?)null), _client.CatalogMap!.CollectionOf(sets[1].Id!.Value));
		Assert.Equal("1da14938-5817-44f4-aace-07f58d3de1d8", _client.CatalogMap!.Ids.ToNative(sets[1].Id!.Value, SiloIdKind.Collection));
	}
}
