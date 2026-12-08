using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (small, 2h): 1.9.1's known issue "On Silo, many film categories stay empty. Silo's Jellyfin-compatible address sends few
/// keywords and critics' ratings; 1.10 reads Silo's own catalog for them", checked on the local Silo QA server only (Silo's own API at
/// 127.0.0.1:8290 and its Jellyfin-compatible layer at 127.0.0.1:8296, loopback; never another server), opt-in (<c>NIXIE_LIVE_SILO=1</c>).
/// Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read here and never printed.
/// <list type="bullet">
/// <item>the layer's titles as 1.9.1's index asked them (its fields): how many carry keywords and a critics' score;</item>
/// <item>Silo's own catalog as the index reads it now (the titles pass and its facts, laid over the titles): the same counts;</item>
/// <item>the categories (<see cref="SmartCollectionKind.MicroGenre"/>) and keyword rows the index makes without Silo's facts and with them.</item>
/// </list>
/// Counts only (no title, name, id or token) to <c>NIXIE_LIVE_SILO_OUT</c>. Read-only: the layer's one list, the native pages; both signed out.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
public sealed class LiveSiloCategoriesTests
{
	private const string Native = "http://127.0.0.1:8290";

	private const string Layer = "http://127.0.0.1:8296";

	private const string Client = "MediaBrowser Client=\"Nixie live check\", Device=\"live\", DeviceId=\"nixie-live-silo-1123-categories\", Version=\"1.12.3\"";

	[LiveSiloFact]
	public async Task FilmCategoriesFacts_TheLayerAgainstSilosOwnCatalog_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse((await File.ReadAllTextAsync(file)).TrimStart('\uFEFF'))!["user"]!;
		var (name, password) = ((string)account["username"]!, (string)account["password"]!);
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback)" };
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		using var layer = new HttpClient { BaseAddress = new Uri(Layer), Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-1123-categories-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync(name, password);
		var (layerToken, layerUser) = await LayerSignIn(layer, name, password);
		var folder = Path.Combine(Path.GetTempPath(), "nixie-1123-categories-" + Guid.NewGuid().ToString("N"));
		try
		{
			// the layer, as 1.9.1's index read it (its fields; CriticRating comes on every item)
			using (var request = new HttpRequestMessage(HttpMethod.Get, $"/Items?userId={layerUser:N}&IncludeItemTypes=Movie,Series&Recursive=true&Limit=200&Fields=ProviderIds,Tags,Genres,Studios,ProductionLocations,SortName,DateCreated"))
			{
				request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{layerToken}\"");
				using var answer = await layer.SendAsync(request);
				Assert.True(answer.IsSuccessStatusCode, $"layer items: HTTP {(int)answer.StatusCode}");
				var items = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!["Items"]!.AsArray();
				var films = items.Where(x => (string?)x!["Type"] == "Movie").ToList();
				summary["layerFilms"] = films.Count;
				summary["layerFilmsWithKeywords"] = films.Count(x => Keywords.Kept(x!["Tags"]?.AsArray().Select(t => (string)t!).ToList()).Length > 0);
				summary["layerFilmsWithCritics"] = films.Count(x => x!["CriticRating"] is JsonValue);
			}

			// Silo's own catalog, as the index reads it now
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary || !x.HasPin);
			var ids = new SiloIds(folder, "live");
			var client = new SiloClient();
			client.SignedInForTests(Native, Guid.NewGuid());
			client.BeginCatalog((path, cancellationToken) => api.GetAsync(path, pair.AccessToken, profile.Id, null, cancellationToken), budget, ids, usePictures: false);
			var libraries = (await client.GetUserViewsOrNull())!.Where(x => x.Id is not null && JellyfinClient.IndexKinds(x) is not null).ToList();
			var began = DateTimeOffset.UtcNow;
			var facts = client.IndexReads.BeginFacts();
			var pages = new IndexPages(libraries, client.GetLibraryIndexPage, "titles") { Budget = SiloBudget.ForClient(client) };
			Assert.True(await pages.ReadAsync(CancellationToken.None));
			client.IndexReads.EndFacts(facts);
			var entries = pages.Items().Select(x => IndexEntry.From(x.Item, libraries[x.Libraries[0]].Id!.Value, x.Libraries.Skip(1).Select(i => libraries[i].Id!.Value))).OfType<IndexEntry>().ToList();
			var kinds = libraries.Select(x => new IndexLibrary(x.Id!.Value, x.Name ?? "", JellyfinClient.IndexKinds(x)!.Contains(BaseItemKind.Movie) ? IndexKind.Movie : IndexKind.Series)).ToList();
			var bare = new IndexSnapshot(kinds, entries, new Dictionary<Guid, SeriesPlays>(), HasPeople: false, began) { Key = "live-1123-bare" };
			var laid = SiloOverlay.Apply(bare with { Silo = facts.Whole(null, began), Key = "live-1123-laid" });
			var nativeFilms = laid.Entries.Where(x => x.Kind == IndexKind.Movie).ToList();
			summary["nativeFilms"] = nativeFilms.Count;
			summary["nativeFilmsWithKeywords"] = nativeFilms.Count(x => x.Tags.Length > 0);
			summary["nativeFilmsWithCritics"] = nativeFilms.Count(x => x.Critic is not null);
			summary["nativeFilmsWithAudience"] = nativeFilms.Count(x => x.Audience is not null);

			// the categories and keyword rows, without Silo's facts and with them (a category needs MicroGenreBuilder.Floor unwatched titles)
			var now = SmartCollectionCatalog.Now();
			var without = SmartCollectionCatalog.BuildAll(bare, now);
			var with = SmartCollectionCatalog.BuildAll(laid, now);
			summary["categoriesWithoutFacts"] = without.Count(x => x.Kind == SmartCollectionKind.MicroGenre);
			summary["categoriesWithFacts"] = with.Count(x => x.Kind == SmartCollectionKind.MicroGenre);
			summary["keywordRowsWithoutFacts"] = without.Count(x => x.Kind == SmartCollectionKind.Keyword);
			summary["keywordRowsWithFacts"] = with.Count(x => x.Kind == SmartCollectionKind.Keyword);
			summary["categoryFloor"] = MicroGenreBuilder.Floor;

			// Silo's own catalog carries what the layer lacked, and the index keeps it
			Assert.Equal((int)summary["layerFilms"]!, nativeFilms.Count);
			Assert.True((int)summary["nativeFilmsWithKeywords"]! > (int)summary["layerFilmsWithKeywords"]!, summary.ToJsonString());
			Assert.True((int)summary["nativeFilmsWithKeywords"]! >= nativeFilms.Count / 2, summary.ToJsonString());
			Assert.True((int)summary["categoriesWithFacts"]! >= (int)summary["categoriesWithoutFacts"]!, summary.ToJsonString());
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
		}
		finally
		{
			await api.LogoutAsync(pair.AccessToken);
			using var logout = new HttpRequestMessage(HttpMethod.Post, "/Sessions/Logout");
			logout.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{layerToken}\"");
			using var _ = await layer.SendAsync(logout);
			TestFolder.Delete(folder);
		}
	}

	private static async Task<(string Token, Guid User)> LayerSignIn(HttpClient layer, string name, string password)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName")
		{
			Content = new StringContent(new JsonObject { ["Username"] = name, ["Pw"] = password }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
		};
		request.Headers.TryAddWithoutValidation("Authorization", Client);
		using var answer = await layer.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"layer sign-in: HTTP {(int)answer.StatusCode}");
		var json = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!;
		return ((string)json["AccessToken"]!, Guid.Parse((string)json["User"]!["Id"]!));
	}
}
