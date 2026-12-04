using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S2), live on the local Silo QA server's native API only (127.0.0.1:8290, loopback; never another Silo), asked for with
/// <c>NIXIE_LIVE_SILO=1</c>. Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json; the
/// non-administrator account) is read here and never printed. Reads only (the sign-in and sign-out aside): browse, the pager's cursors and
/// seek on the real server, a film's, a show's, a season's and an episode's pages, every episode of a show, an episode's folders, search,
/// people and similar titles, and one picture fetched by its signed URL exactly as Silo gave it. Writes counts only (no title, name, URL or
/// token) to <c>NIXIE_LIVE_SILO_OUT</c>.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloCatalogTests
{
	// the QA server's native API; NIXIE_LIVE_SILO_NATIVE may name another loopback address (S8's fake server, silo-native), nothing else
	private static string Native =>
		Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_NATIVE") is { Length: > 0 } other && Uri.TryCreate(other, UriKind.Absolute, out var uri) && uri.IsLoopback
			? other.TrimEnd('/')
			: "http://127.0.0.1:8290";

	[LiveSiloFact]
	public async Task TheCatalog_OnTheQaServersOwnApi()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var json = JsonNode.Parse((await File.ReadAllTextAsync(file)).TrimStart('\uFEFF'))!;
		var account = json["user"] ?? json; // the QA server's file ("user"), or the fake server's own (its account at the top)
		var summary = new JsonObject { ["server"] = Native.EndsWith(":8290", StringComparison.Ordinal) ? "local Silo QA, native (loopback)" : "another loopback Silo (the fake server)" };
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-silocatalog-" + Guid.NewGuid().ToString("N"));
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-catalog-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log);
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
			Task<JsonDocument> Read(string path, CancellationToken ct) => api.GetAsync(path, pair.AccessToken, profile.Id, null, ct);
			client.BeginCatalog(Read, budget, new SiloIds(folder, "qa-server-live"), usePictures: false);

			// browse: the views, a library whole, and the pager's cursors and jumps on the real server
			var views = await client.GetUserViewsOrNull();
			Assert.NotNull(views);
			var movies = views.First(x => x.CollectionType == BaseItemDto_CollectionType.Movies);
			var shows = views.First(x => x.CollectionType == BaseItemDto_CollectionType.Tvshows);
			// the whole library through the library page's own reader (100 first, then growing pages)
			var reader = new LibraryPageReader(client, movies);
			var library = await reader.ReadAllAsync();
			Assert.NotNull(library);
			Assert.True(reader.Total > 0);
			Assert.Equal(reader.Total, library.Count);
			Assert.Equal(library.Count, library.Select(x => x.Id).Distinct().Count());

			// the cursors two at a time give the same order (the first titles); a jump by the window cursor and seek lands where it should
			var map = client.CatalogMap!;
			var libraryId = Uri.EscapeDataString(map.Ids.ToNative(movies.Id!.Value, SiloIdKind.Library)!); // a number on Silo, a name on the fake
			var pager = new SiloPager(Read, $"/api/v2/catalog?library_id={libraryId}&type=movie&sort=title&image_size=medium", 2);
			var inOrder = new List<BaseItemDto>();
			for (var start = 0; start < Math.Min(library.Count, 10); start += 2)
			{
				var range = await pager.ReadAsync(start, 2, withTotal: start == 0, x => SiloCatalogMap.Item(x, map), CancellationToken.None);
				inOrder.AddRange(range.Items);
				if (range.End)
				{
					break;
				}
			}

			Assert.Equal(library.Take(inOrder.Count).Select(x => x.Id), inOrder.Select(x => x.Id));
			var fresh = new SiloPager(Read, pager.Query, 2);
			await fresh.ReadAsync(0, 2, withTotal: true, x => SiloCatalogMap.Item(x, map), CancellationToken.None);
			var jumped = await fresh.ReadAsync(4, 2, withTotal: false, x => SiloCatalogMap.Item(x, map), CancellationToken.None);
			Assert.Equal(library.Skip(4).Take(2).Select(x => x.Id), jumped.Items.Select(x => x.Id));
			Assert.Equal(0, pager.Restarts + fresh.Restarts);
			summary["films"] = library.Count;
			summary["libraryRequests"] = reader.Requests;
			summary["pagerRequests"] = pager.Requests + fresh.Requests;

			// a film's page
			var film = await client.GetItem(library[0].Id!.Value);
			Assert.NotNull(film);
			Assert.NotEmpty(film.MediaSources!);
			Assert.NotEmpty(film.MediaStreams!);
			Assert.NotEmpty(film.People!);
			Assert.NotNull(film.RemoteTrailers);
			summary["filmVersions"] = film.MediaSources!.Count;
			summary["filmPeople"] = film.People!.Count;
			summary["filmTrailers"] = film.RemoteTrailers!.Count;
			Assert.Contains(await client.GetAncestors(film.Id!.Value), x => x.Id == movies.Id);

			// a picture by its signed URL as Silo gave it (no token added): the server answers the image
			var poster = client.Artwork!.Find(film.Id!.Value, "Primary", null, 0);
			Assert.NotNull(poster);
			using (var picture = await http.GetAsync(ServerImages.Resolve(Native, poster)))
			{
				Assert.True(picture.IsSuccessStatusCode, $"picture: HTTP {(int)picture.StatusCode}");
				Assert.StartsWith("image/", picture.Content.Headers.ContentType?.MediaType ?? "", StringComparison.Ordinal);
			}

			summary["pictureByItsSignedUrl"] = true;

			// a show, its seasons, a season's episodes, an episode's page and folders, every episode
			var series = (await client.GetLibraryItems(shows, 0, 100, withTotal: true))!.Items!.First(x => x.Type == BaseItemDto_Type.Series);
			var seriesPage = await client.GetItem(series.Id!.Value);
			Assert.NotNull(seriesPage);
			var seasons = (await client.GetItems(seriesPage))!.Items!;
			Assert.NotEmpty(seasons);
			var season = seasons.First(x => x.IndexNumber > 0);
			var episodes = (await client.GetItems(season))!.Items!;
			Assert.NotEmpty(episodes);
			Assert.All(episodes, x => Assert.Equal(season.Id, x.SeasonId));
			var episode = await client.GetItem(episodes[0].Id!.Value);
			Assert.NotNull(episode);
			Assert.Equal(series.Id, episode.SeriesId);
			Assert.NotEmpty(episode.MediaSources!);
			var folders = await client.GetAncestors(episode.Id!.Value);
			Assert.Equal([BaseItemDto_Type.Season, BaseItemDto_Type.Series, BaseItemDto_Type.CollectionFolder], folders.Select(x => x.Type!.Value));
			var all = await client.GetSeriesEpisodes(series.Id!.Value);
			Assert.True(all!.Items!.Count >= episodes.Count);
			var files = await client.GetSeasonEpisodeFiles(series.Id!.Value, season.Id!.Value);
			Assert.Equal(episodes.Count, SiloMarkers.Files(files!, season.Id!.Value).Count);
			summary["seasons"] = seasons.Count;
			summary["episodesOfTheShow"] = all.Items.Count;

			// search, people and similar titles
			var word = film.Name!.Split(' ').OrderByDescending(x => x.Length).First();
			var found = await client.Search(word, [BaseItemKind.Movie]);
			Assert.Contains(found!.Items!, x => x.Id == film.Id);
			var actor = film.People!.First(x => x.Type == BaseItemPerson_Type.Actor);
			var people = await client.SearchPeople(actor.Name!.Split(' ')[0], 20);
			Assert.Contains(people!.Items!, x => x.Id == actor.Id);
			var person = await client.GetItem(actor.Id!.Value);
			Assert.Equal(actor.Name, person!.Name);
			Assert.Contains((await client.GetPersonItems(actor.Id!.Value))!.Items!, x => x.Id == film.Id);
			Assert.NotNull(await client.GetSimilarItems(film));
			summary["searchFound"] = found.Items!.Count;
			summary["peopleFound"] = people.Items!.Count;

			summary["requestsThisHour"] = budget.ThisHour;
			summary["warnings"] = log.Entries.Count(x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
			Assert.All(log.Entries, x => Assert.DoesNotContain("sig=", x.Message, StringComparison.Ordinal));
		}
		finally
		{
			client.EndCatalog();
			await api.LogoutAsync(pair.AccessToken);
			TestFolder.Delete(folder);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
		}
	}
}
