using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B5), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read
/// here and never printed. Through SiloClient's own members on the real API:
/// <list type="bullet">
/// <item>as qa-user's primary profile, Save as a Silo collection: the capabilities, one collection made, its films and show in order, the
/// episode never sent and a title Silo doesn't have left out, each title at its place in the order asked; the profile's own list finds it;
/// a second save into it adds nothing twice; a save of titles Silo doesn't have makes nothing; a save into one left part way (its first and
/// last titles held) sends only the missing one, which lands between them (1.12 review: Major, Minors 2 to 4);</item>
/// <item>the collections list in Silo's own order: two server collections qa-admin makes in the Movies library, ordered against their
/// names, come back in that order, around the QA server's own.</item>
/// </list>
/// Everything made is deleted again (a collection's delete needs its ETag in If-Match, 428 without: the test's own requests).
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(CollectionNamesSerial.Name)]
public sealed class LiveSiloCollectionsTests
{
	private const string Native = "http://127.0.0.1:8290";

	private sealed class LiveSession(SiloApi api, string token, string profile, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{
		public int Sent { get; private set; }

		public List<string> Paths { get; } = [];

		public SiloBudget Budget => budget;

		public SiloCatalogContext Map => map;

		public async Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
		{
			Sent++;
			Paths.Add($"{method.Method} {pathAndQuery}");
			return await api.SendJsonAsync(method, pathAndQuery, body, token, profile, null, cancellationToken);
		}

		public BaseItemDto? Item(JsonElement card, Guid? library) => SiloCatalogMap.Item(card, map, library);

		public BaseItemDto? Collection(JsonElement card) => SiloCatalogMap.Collection(card, map);

		public string? NativeId(Guid id, SiloIdKind kind) => map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BaseItemDto>>([]);

		public void Saved()
		{
		}
	}

	// the test's own request of Silo's API (an ETag, If-Match): never the client's, never in its budget
	private static async Task<(int Status, JsonNode? Body, string? ETag)> Raw(HttpClient http, HttpMethod method, string path, string token, string profile, object? body = null, string? ifMatch = null)
	{
		using var request = new HttpRequestMessage(method, Native + path);
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		request.Headers.TryAddWithoutValidation("X-Profile-Id", profile);
		request.Headers.TryAddWithoutValidation("X-Silo-Device-Id", "nixie-live-b5");
		if (ifMatch is not null)
		{
			request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
		}

		if (body is not null)
		{
			request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		}

		using var answer = await http.SendAsync(request);
		var text = await answer.Content.ReadAsStringAsync();
		return ((int)answer.StatusCode, text.Length > 0 && text.TrimStart().StartsWith('{') ? JsonNode.Parse(text) : null, answer.Headers.ETag?.ToString());
	}

	private static async Task Delete(HttpClient http, string path, string token, string profile)
	{
		var (status, _, etag) = await Raw(http, HttpMethod.Get, path, token, profile);
		if (status == 200)
		{
			Assert.Equal(204, (await Raw(http, HttpMethod.Delete, path, token, profile, ifMatch: etag ?? "*")).Status);
		}
	}

	[LiveSiloFact]
	public async Task SaveAsASiloCollection_AndSilosOwnOrder_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var accounts = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-b5-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var adminApi = new SiloApi(http, Native);
		var user = await api.LoginAsync((string)accounts["user"]!["username"]!, (string)accounts["user"]!["password"]!);
		var admin = await adminApi.LoginAsync((string)accounts["admin"]!["username"]!, (string)accounts["admin"]!["password"]!);
		var profile = (await api.ProfilesAsync(user.AccessToken)).First(x => x.IsPrimary).Id;
		var adminProfile = (await adminApi.ProfilesAsync(admin.AccessToken)).First(x => x.IsPrimary).Id;
		var ids = Path.Combine(Path.GetTempPath(), "nixie-live-b5-" + Guid.NewGuid().ToString("N"));
		var live = new LiveSession(api, user.AccessToken, profile, budget, new SiloCatalogContext(new SiloIds(ids, "qa-server"), new SiloArtwork()));
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log) { HomeSessionForTests = live, CollectionsProfileForTests = () => profile };
		var name = "Nixie B5 live " + Guid.NewGuid().ToString("N")[..8];
		string? made = null;
		string? partWay = null;
		var serverMade = new List<string>();
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback)" };
		try
		{
			var before = budget.ThisHour;

			// Save as a Silo collection
			Assert.True(await client.CanSaveAsync());
			Guid Item(string contentId) => SiloIds.Compat(SiloIdKind.Item, contentId);
			IReadOnlyList<Guid> titles = [Item("movie-tmdb-603"), Item("series-tvdb-73587"), Item("episode-tvdb-73587-1-2"), Item("movie-tmdb-999999999"), Item("movie-tmdb-604")];
			var saved = await client.SaveCollectionAsync(name, titles);
			Assert.True(saved.Made, $"status {saved.Status} {saved.Code}");
			Assert.Equal((3, 2, 0), (saved.Added, saved.NotFound, saved.NotSent)); // the episode never sent; the title Silo doesn't have, 404
			Assert.DoesNotContain(live.Paths, x => x.Contains("episode-", StringComparison.Ordinal));
			made = live.Map.Ids.ToNative(saved.Collection!.Id!.Value, SiloIdKind.Collection);
			Assert.NotNull(made);
			var items = (await Raw(http, HttpMethod.Get, $"/api/v2/collections/{made}/items", user.AccessToken, profile)).Body!["items"]!.AsArray();
			Assert.Equal(["movie-tmdb-603", "series-tvdb-73587", "movie-tmdb-604"], items.Select(x => (string)x!["media_item_id"]!));
			Assert.Equal([0, 1, 4], items.Select(x => (int)x!["position"]!)); // each at its place in the order asked, kept as given
			summary["saved"] = saved.Added;
			summary["leftOut"] = saved.NotFound;

			// the profile's own list finds it (the next visit's "Already in your Silo collections")
			var own = await client.OwnCollectionsAsync();
			var found = Assert.Single(own!, x => x.Id == saved.Collection.Id);
			Assert.Equal((name, 3), (found.Name, found.ChildCount ?? -1));

			// a save into it (one stopped part way, or found empty) takes nothing twice: what it holds is read and not sent again
			var sentBefore = live.Paths.Count;
			var again = await client.SaveCollectionAsync(name, titles, into: saved.Collection.Id);
			Assert.Equal(saved.Collection.Id, again.Collection!.Id);
			Assert.Equal((0, 3), (again.Added, again.Held));
			// only the title it doesn't hold (one Silo doesn't have: 404 again), never one it holds
			Assert.Equal([$"PUT /api/v2/collections/{made}/items/movie-tmdb-999999999"], live.Paths.Skip(sentBefore).Where(x => x.StartsWith("PUT ", StringComparison.Ordinal)));
			Assert.Equal(3, (await Raw(http, HttpMethod.Get, $"/api/v2/collections/{made}/items", user.AccessToken, profile)).Body!["items"]!.AsArray().Count);

			// titles Silo doesn't have: nothing made (no empty collection left on Silo)
			var noneName = "Nixie B5 live none " + Guid.NewGuid().ToString("N")[..8];
			sentBefore = live.Paths.Count;
			var none = await client.SaveCollectionAsync(noneName, [Item("movie-tmdb-999999999"), Item("episode-tvdb-73587-1-2")]);
			Assert.Equal((false, SiloCollectionSave.NoneFound, 2), (none.Made, none.Code, none.NotFound));
			Assert.Equal(["GET /api/v2/catalog/items/movie-tmdb-999999999?image_size=small"], live.Paths.Skip(sentBefore)); // read, never made
			Assert.DoesNotContain((await client.OwnCollectionsAsync())!, x => x.Name == noneName);
			summary["noneFoundMadeNothing"] = true;

			// a save left part way (its first and last titles in, the middle one not: as a save Silo stopped), finished into it: only the
			// middle one is sent, and lands between them
			var partName = "Nixie B5 live part " + Guid.NewGuid().ToString("N")[..8];
			var (partStatus, part, _) = await Raw(http, HttpMethod.Post, "/api/v2/collections", user.AccessToken, profile, new { name = partName, collection_type = "manual" });
			Assert.Equal(201, partStatus);
			partWay = (string)part!["id"]!;
			Assert.Equal(204, (await Raw(http, HttpMethod.Put, $"/api/v2/collections/{partWay}/items/movie-tmdb-603", user.AccessToken, profile, new { position = 0 })).Status);
			Assert.Equal(204, (await Raw(http, HttpMethod.Put, $"/api/v2/collections/{partWay}/items/movie-tmdb-604", user.AccessToken, profile, new { position = 2 })).Status);
			var partSet = Assert.Single((await client.OwnCollectionsAsync())!, x => x.Name == partName);
			sentBefore = live.Paths.Count;
			var rest = await client.SaveCollectionAsync(partName, [Item("movie-tmdb-603"), Item("series-tvdb-73587"), Item("movie-tmdb-604")], into: partSet.Id);
			Assert.Equal((true, 1, 2, false), (rest.Made, rest.Added, rest.Held, rest.Stopped));
			Assert.Equal([$"PUT /api/v2/collections/{partWay}/items/series-tvdb-73587"], live.Paths.Skip(sentBefore).Where(x => x.StartsWith("PUT ", StringComparison.Ordinal)));
			var filled = (await Raw(http, HttpMethod.Get, $"/api/v2/collections/{partWay}/items", user.AccessToken, profile)).Body!["items"]!.AsArray();
			Assert.Equal(["movie-tmdb-603", "series-tvdb-73587", "movie-tmdb-604"], filled.Select(x => (string)x!["media_item_id"]!));
			summary["filledPartWay"] = string.Join(" ", filled.Select(x => $"{x!["media_item_id"]}@{x["position"]}"));

			// Silo's own order: two server collections in Movies, set by the server's owner against their names
			foreach (var (title, item) in new[] { ("ZZZ Nixie B5 live", "movie-tmdb-194"), ("AAA Nixie B5 live", "movie-tmdb-10331") })
			{
				var (status, body, _) = await Raw(http, HttpMethod.Post, "/api/v2/admin/collections", admin.AccessToken, adminProfile, new { title, library_id = "1", collection_type = "manual" });
				Assert.Equal(201, status);
				var id = (string)body!["id"]!;
				serverMade.Add(id);
				Assert.Equal(204, (await Raw(http, HttpMethod.Put, $"/api/v2/admin/collections/{id}/items/{item}", admin.AccessToken, adminProfile, new { position = 0 })).Status);
			}

			var (_, order, orderTag) = await Raw(http, HttpMethod.Get, "/api/v2/admin/collections/order?library_id=1", admin.AccessToken, adminProfile);
			List<string> others = [.. order!["ordered_ids"]!.AsArray().Select(x => (string)x!).Where(x => !serverMade.Contains(x))];
			Assert.Equal(200, (await Raw(http, HttpMethod.Put, "/api/v2/admin/collections/order", admin.AccessToken, adminProfile,
				new { library_id = "1", ordered_ids = (List<string>)[serverMade[0], .. others, serverMade[1]] }, orderTag ?? "*")).Status);

			var sets = (await client.GetBoxSets())!.Items!.Select(x => x.Name).ToList();
			var zzz = sets.IndexOf("ZZZ Nixie B5 live");
			var aaa = sets.IndexOf("AAA Nixie B5 live");
			Assert.True(zzz >= 0 && aaa > zzz, string.Join(" | ", sets)); // the owner's order, not the names
			Assert.True(sets.IndexOf(name) > aaa, string.Join(" | ", sets)); // the profile's own after the server's
			summary["boxSetsOrder"] = string.Join(" | ", sets.Where(x => x is not null && !x.StartsWith("Nixie B5 live", StringComparison.Ordinal)));

			// every request counted in the account's one budget; nothing failed
			Assert.Equal(live.Sent, budget.ThisHour - before);
			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
			summary["requests"] = live.Sent;
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllTextAsync(outFile, summary.ToJsonString());
			}
		}
		finally
		{
			foreach (var own in new[] { made, partWay })
			{
				if (own is not null)
				{
					await Delete(http, $"/api/v2/collections/{own}", user.AccessToken, profile);
				}
			}

			foreach (var id in serverMade)
			{
				await Delete(http, $"/api/v2/admin/collections/{id}", admin.AccessToken, adminProfile);
			}

			await api.LogoutAsync(user.AccessToken);
			await adminApi.LogoutAsync(admin.AccessToken);
			TestFolder.Delete(ids);
		}
	}

	[LiveSiloFact]
	public async Task ACuratedCollectionDrawingFromAnotherLibrary_OpensWithItsTitles_OnTheQaServer()
	{
		// 1.13.1 (the owner's Silo, 2026-12-09: every library collection opened "No films in this collection you can see"): a server
		// collection listed in one library draws its titles from its rules' libraries (Silo #3711), and Nixie read it with the library it
		// is listed in, which Silo applies as a filter on the titles. qa-admin makes one in Movies whose rules draw from Shows; qa-user
		// opens it from the collections list, through SiloClient's own catalog session, as the Collections tab and the page do
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var accounts = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-1131-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var adminApi = new SiloApi(http, Native);
		var user = await api.LoginAsync((string)accounts["user"]!["username"]!, (string)accounts["user"]!["password"]!);
		var admin = await adminApi.LoginAsync((string)accounts["admin"]!["username"]!, (string)accounts["admin"]!["password"]!);
		var profile = (await api.ProfilesAsync(user.AccessToken)).First(x => x.IsPrimary).Id;
		var adminProfile = (await adminApi.ProfilesAsync(admin.AccessToken)).First(x => x.IsPrimary).Id;
		var ids = Path.Combine(Path.GetTempPath(), "nixie-live-1131-" + Guid.NewGuid().ToString("N"));
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log);
		client.BeginCatalog((path, cancellationToken) => api.GetAsync(path, user.AccessToken, profile, null, cancellationToken), budget, new SiloIds(ids, "qa-server"), usePictures: false);
		var title = "Nixie 1131 live " + Guid.NewGuid().ToString("N")[..8];
		string? made = null;
		try
		{
			var rules = new { library_ids = new[] { 2 }, media_scope = "video", match = "all", groups = new[] { new { match = "all", rules = new[] { new { field = "year", op = "gte", value = 1900 } } } } };
			var (status, body, _) = await Raw(http, HttpMethod.Post, "/api/v2/admin/collections", admin.AccessToken, adminProfile, new { title, library_id = "1", collection_type = "smart", query_definition = rules });
			Assert.Equal(201, status);
			made = (string)body!["id"]!;

			// Silo's answer that emptied the page: read with the library it is listed in, none of its titles (200, as the owner's)
			var (narrowedStatus, narrowed, _) = await Raw(http, HttpMethod.Get, $"/api/v2/catalog?source=library_collection&collection_id={made}&library_id=1", user.AccessToken, profile);
			Assert.Equal((200, 0), (narrowedStatus, narrowed!["items"]!.AsArray().Count));

			var set = Assert.Single((await client.GetBoxSets())!.Items!, x => x.Name == title);
			Assert.Equal(("library", (string?)"1"), client.CatalogMap!.CollectionOf(set.Id!.Value));
			var titles = (await client.GetItems(set))!.Items!;
			Assert.NotEmpty(titles);
			Assert.All(titles, x => Assert.Equal(BaseItemDto_Type.Series, x.Type)); // Shows' titles: none of them in Movies
			Assert.Equal(set.ChildCount, titles.Count); // as many as its card says
			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
		}
		finally
		{
			if (made is not null)
			{
				await Delete(http, $"/api/v2/admin/collections/{made}", admin.AccessToken, adminProfile);
			}

			client.EndCatalog();
			await api.LogoutAsync(user.AccessToken);
			await adminApi.LogoutAsync(admin.AccessToken);
			TestFolder.Delete(ids);
		}
	}
}
