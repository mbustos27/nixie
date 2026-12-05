using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Outside;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (Silo extras, B6), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read here and
/// never printed. As qa-user's primary profile, through SiloClient's watchlist members on the real API: a film of the library put on the watchlist
/// (its card's mark, the list newest first, Silo's membership), then off; then the server's rules for titles the library doesn't have (Silo's
/// request status), as Silo itself answers: where it keeps them, one put on by its TMDb id (kept apart, in <c>/watchlist/titles</c>), then off;
/// where it doesn't (requests off on the server: the QA server, 2026-12-04), its <c>/watchlist/titles</c> refuse, and nothing is offered or
/// sent. The watchlist is left as it was found.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(CollectionNamesSerial.Name)]
public sealed class LiveSiloWatchlistTests
{
	private const string Native = "http://127.0.0.1:8290";

	private sealed class LiveSession(SiloApi api, string token, string profile, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{
		public int Sent { get; private set; }

		public SiloBudget Budget => budget;

		public async Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
		{
			Sent++;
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

	[LiveSiloFact]
	public async Task AFilmAndAnOutsideTitle_GoOnAndOff_TheWatchlist_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-watchlist-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var check = new SiloApi(http, Native); // the test's own reads of what Silo has: not the client's, not in its budget
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			var ids = Path.Combine(Path.GetTempPath(), "nixie-live-b6-" + Guid.NewGuid().ToString("N"));
			var map = new SiloCatalogContext(new SiloIds(ids, "qa-server"), new SiloArtwork());
			var live = new LiveSession(api, pair.AccessToken, profile, budget, map);
			var log = new CoreListLogger<SiloClient>();
			var client = new SiloClient(log)
			{
				HomeSessionForTests = live, WatchlistMarksForTests = map.Watchlist, // the mapper's marks, as the app's
				ProfileLimitsForTests = async ct => (await check.ProfilesAsync(pair.AccessToken, ct)).First(x => x.Id == profile).Limits, // the profile's own
			};
			var listedBefore = await Listed(check, pair.AccessToken, profile);
			var titlesBefore = await Titles(check, pair.AccessToken, profile); // null where the server keeps none

			// a film of the library: on, then off (it is put back as it was found)
			const string Film = "movie-tmdb-604";
			var film = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, Film), Type = BaseItemDto_Type.Movie, Name = "a QA film" };
			var wasOn = listedBefore.Contains(Film);
			Assert.True(await client.SetAsync(film, true));
			Assert.True(await Member(check, pair.AccessToken, profile, Film));
			var list = await client.ReadAsync();
			Assert.NotNull(list);
			Assert.Equal(film.Id, list[0].Id); // the newest entry first
			Assert.True(client.OnWatchlist(film.Id));
			Assert.Equal(list.Max(x => client.AddedOrder(x.Id!.Value)), client.AddedOrder(film.Id!.Value));
			using (var detail = await check.GetAsync($"/api/v2/catalog/items/{Film}?image_size=small", pair.AccessToken, profile, null))
			{
				Assert.True(detail.RootElement.GetProperty("user_state").GetProperty("in_watchlist").GetBoolean());
			}

			Assert.True(await client.SetAsync(film, false));
			Assert.False(await Member(check, pair.AccessToken, profile, Film));
			Assert.False(client.OnWatchlist(film.Id));
			if (wasOn)
			{
				Assert.True(await client.SetAsync(film, true));
			}

			// the server's rules for titles the library doesn't have, as Silo's own request status says
			var rules = await client.TitleRulesAsync();
			Assert.NotNull(rules);
			using (var status = await check.GetAsync("/api/v2/requests/status", pair.AccessToken, profile, null))
			{
				Assert.Equal((status.RootElement.GetProperty("watchlist_titles_supported").GetBoolean(), status.RootElement.GetProperty("watchlist_requests").GetBoolean()),
					(rules.Kept, rules.AlsoRequests));
			}

			Assert.Equal(rules.Kept, titlesBefore is not null); // kept: its titles are read; not kept: they're refused (409 or 403)
			var sentBefore = live.Sent;
			if (rules.Kept)
			{
				// a title the library doesn't have, by its TMDb id: kept apart, then off
				var inLibrary = await LibraryTmdbIds(check, pair.AccessToken, profile);
				var outside = new long[] { 949, 680, 13, 155 }.First(x => !inLibrary.Contains(x) && !titlesBefore!.Contains(("movie", x)));
				var added = await client.SetTitleAsync(ListedKind.Movie, outside, true);
				Assert.NotNull(added);
				Assert.Null(added.InLibrary);
				var titles = await client.ReadTitlesAsync();
				Assert.Contains(titles!, x => x.Kind == ListedKind.Movie && x.TmdbId == outside);
				Assert.NotNull(await client.SetTitleAsync(ListedKind.Movie, outside, false));
				Assert.DoesNotContain((await Titles(check, pair.AccessToken, profile))!, x => x == ("movie", outside));
			}
			else
			{
				// none offered: the Collection page's section stays hidden, and nothing is asked of /watchlist/titles
				var trending = new[] { new ListedTitle(1, ListedKind.Movie, "949", null, null, "a trending film", 1995) };
				Assert.Null(await FluentFin.Core.ViewModels.CollectionViewModel.OutsideTitlesOf(client, client, trending));
				Assert.Equal(sentBefore, live.Sent); // the rules were kept: nothing sent
			}

			// left as it was found; every request counted in the account's one budget; nothing failed
			Assert.Equal(listedBefore.Order(StringComparer.Ordinal), (await Listed(check, pair.AccessToken, profile)).Order(StringComparer.Ordinal));
			Assert.Equal(titlesBefore?.Order(), (await Titles(check, pair.AccessToken, profile))?.Order());
			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllTextAsync(outFile, new JsonObject
				{
					["server"] = "local Silo QA (loopback)", ["listedBefore"] = listedBefore.Count, ["titlesBefore"] = titlesBefore?.Count, ["readNewestFirst"] = true,
					["titlesKept"] = rules.Kept, ["addRequests"] = rules.AlsoRequests, ["ageLimited"] = rules.Limited, ["outsideRoundTrip"] = rules.Kept, ["requests"] = live.Sent,
				}.ToJsonString());
			}
		}
		finally
		{
			await api.LogoutAsync(pair.AccessToken);
		}
	}

	// what Silo has now, read apart from the client
	private static async Task<List<string>> Listed(SiloApi api, string token, string profile)
	{
		using var doc = await api.GetAsync("/api/v2/watchlist?limit=200&image_size=small", token, profile, null);
		return [.. doc.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("content_id").GetString()!)];
	}

	// null where the server keeps none (requests off there: 409 capability_disabled; the profile may not request: 403)
	private static async Task<List<(string, long)>?> Titles(SiloApi api, string token, string profile)
	{
		try
		{
			using var doc = await api.GetAsync("/api/v2/watchlist/titles?limit=200", token, profile, null);
			return [.. doc.RootElement.GetProperty("items").EnumerateArray().Select(x => (x.GetProperty("media_type").GetString()!, x.GetProperty("tmdb_id").GetInt64()))];
		}
		catch (SiloException ex) when (ex.Status is 403 || ex is { Status: 409, Code: "capability_disabled" })
		{
			return null;
		}
	}

	private static async Task<bool> Member(SiloApi api, string token, string profile, string contentId)
	{
		using var doc = await api.GetAsync($"/api/v2/watchlist/{contentId}/membership", token, profile, null);
		return doc.RootElement.GetProperty("is_member").GetBoolean();
	}

	private static async Task<HashSet<long>> LibraryTmdbIds(SiloApi api, string token, string profile)
	{
		using var doc = await api.GetAsync("/api/v2/catalog?type=movie&limit=200&image_size=small", token, profile, null);
		return [.. doc.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("content_id").GetString()!)
			.Where(x => x.StartsWith("movie-tmdb-", StringComparison.Ordinal) && long.TryParse(x["movie-tmdb-".Length..], out _)).Select(x => long.Parse(x["movie-tmdb-".Length..]))];
	}
}
