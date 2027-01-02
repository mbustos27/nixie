using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26, live on the local Silo QA server only (127.0.0.1:8290), opt-in (<c>NIXIE_LIVE_SILO=1</c>): a show without user data, marked
/// watched with one resume point, started over as a whole and then its first season alone; the Undo of each; and the episode Next up and the
/// show's page have meanwhile. The show is put back unwatched. The account file is read here and never printed.
/// </summary>
[Trait("Category", "LiveIndex")]
[Collection(ItemUserDataCollection.Name)]
public sealed class LiveSiloStartOverTests(ITestOutputHelper output)
{
	[LiveSiloFact]
	public async Task AShowAndASeasonStartedOver_AndTheirUndo_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f
			: throw new InvalidOperationException("set NIXIE_LIVE_SILO_CREDENTIALS to the QA server's account file");
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-startover-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, "http://127.0.0.1:8290", budget);
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-startover-" + Guid.NewGuid().ToString("N"));
		var client = new SiloClient(new CoreListLogger<SiloClient>()) { RewatchWait = TimeSpan.FromSeconds(20), Holds = new UpNextHolds(Path.Combine(folder, "holds")) };
		var offers = new List<UndoOffer>();
		void OnOffer(object? sender, UndoOffer offer) => offers.Add(offer);
		ItemUserData.UndoOffered += OnOffer;
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			var ids = new SiloIds(Path.Combine(folder, "ids"), "qa-server");
			var silo = new SiloApiTransport(api, pair.AccessToken, profile);
			client.BeginCatalog((path, token) => api.GetAsync(path, pair.AccessToken, profile, null, token), budget, ids, usePictures: false);
			client.HomeSessionForTests = new Session(silo, budget, new SiloCatalogContext(ids, new SiloArtwork()));
			var over = new StartOver(client, null, TimeProvider.System);

			var (show, season) = await QuietShowAsync(silo);
			var (showId, seasonId) = (ids.Remember(SiloIdKind.Item, show), ids.Remember(SiloIdKind.Season, season));
			var on = client.OpenStartOver()!;
			try
			{
				await SendAsync(silo, HttpMethod.Post, $"/api/v2/watched/{Uri.EscapeDataString(show)}");
				var episodes = await on.EpisodesAsync(showId);
				await on.RestoreAsync([episodes[1] with { PositionTicks = 20 * TimeSpan.TicksPerSecond }], episodes.ToDictionary(x => x.Id));
				var before = await on.EpisodesAsync(showId);
				Assert.All(before, x => Assert.True(x.Started));
				Assert.Single(before, x => x.PositionTicks > 0);

				foreach (var item in new[]
				{
					new BaseItemDto { Id = showId, Type = BaseItemDto_Type.Series, Name = "the show" },
					new BaseItemDto { Id = seasonId, Type = BaseItemDto_Type.Season, Name = "the season", SeriesId = showId },
				})
				{
					Assert.True(await over.PressAsync(item, _ => Task.FromResult(true)));
					var now = await on.EpisodesAsync(item.Id!.Value);
					Assert.All(now, x => Assert.False(x.Started));
					var first = now.First(x => x.SeasonNumber > 0).Id;
					Assert.Equal(first, (await client.GetNextUp())!.Items!.Single(x => x.SeriesId == showId).Id);
					Assert.Equal(first, (await client.GetNextUp(new BaseItemDto { Id = showId, Type = BaseItemDto_Type.Series }))!.Items!.Single().Id);

					// the first one skipped, the second watched: on after that one, on Home and on the page
					var second = now.Where(x => x.SeasonNumber > 0).ElementAt(1).Id;
					var wanted = now.Where(x => x.SeasonNumber > 0).ElementAtOrDefault(2)?.Id;
					var episode = (await client.GetSeriesEpisodes(showId))!.Items!.Single(x => x.Id == second);
					Assert.NotNull(await client.SetPlayed(episode, true));
					var home = (await client.GetNextUp())!.Items!.SingleOrDefault(x => x.SeriesId == showId)?.Id;
					var played = ItemPlay.For(new BaseItemDto { Id = showId, Type = BaseItemDto_Type.Series }, (await client.GetSeriesEpisodes(showId))!.Items).Episode?.Id;
					output.WriteLine($"{item.Type}: the second watched: Home is at the one after: {home == wanted}; the page too: {played == wanted}; they agree: {home == played}");
					Assert.Equal(home, played);
					Assert.NotNull(await client.SetPlayed(episode, false)); // the Undo is for an episode still unwatched
					Assert.Equal(first, (await client.GetNextUp())!.Items!.Single(x => x.SeriesId == showId).Id); // 1.26.1: and the start over is back
					Assert.Equal(first, ItemPlay.For(new BaseItemDto { Id = showId, Type = BaseItemDto_Type.Series }, (await client.GetSeriesEpisodes(showId))!.Items).Episode?.Id);

					Assert.True(await offers[^1].Undo());
					Assert.Equal(before.Select(x => (x.Id, x.Played, x.PositionTicks)), (await on.EpisodesAsync(showId)).Select(x => (x.Id, x.Played, x.PositionTicks)));
					output.WriteLine($"{item.Type}: started over and put back, as it should be");
				}
			}
			finally
			{
				await SendAsync(silo, HttpMethod.Delete, $"/api/v2/watched/{Uri.EscapeDataString(show)}");
				foreach (var left in (await on.EpisodesAsync(showId)).Where(x => x.PositionTicks > 0))
				{
					await on.ClearPositionAsync(left.Id);
				}
			}

			Assert.All(await on.EpisodesAsync(showId), x => Assert.False(x.Started)); // put back
		}
		finally
		{
			ItemUserData.UndoOffered -= OnOffer;
			client.EndCatalog();
			await api.LogoutAsync(pair.AccessToken);
			TestFolder.Delete(folder);
		}
	}

	private static async Task SendAsync(SiloApiTransport silo, HttpMethod method, string path)
	{
		using var _ = await silo.SendAsync(method, path, null);
	}

	// no user data, and two seasons, the first of two episodes or more: the show and its first season
	private static async Task<(string Show, string Season)> QuietShowAsync(SiloApiTransport silo)
	{
		async Task<List<JsonElement>> Items(string path)
		{
			using var page = await silo.SendAsync(HttpMethod.Get, path, null);
			return [.. page.RootElement.Clone().GetProperty("items").EnumerateArray()];
		}

		static bool Touched(JsonElement episode) => episode.TryGetProperty("user_data", out var data) && data.ValueKind == JsonValueKind.Object
			&& ((data.TryGetProperty("played", out var played) && played.ValueKind == JsonValueKind.True) || (data.TryGetProperty("position_seconds", out var at) && at.ValueKind == JsonValueKind.Number && at.GetDouble() > 0));

		foreach (var show in (await Items("/api/v2/catalog?type=series&limit=50&skip_total=true")).Select(x => x.GetProperty("content_id").GetString()!))
		{
			var seasons = (await Items($"/api/v2/catalog/series/{Uri.EscapeDataString(show)}/seasons")).Where(x => x.GetProperty("season_number").GetInt32() > 0)
				.OrderBy(x => x.GetProperty("season_number").GetInt32()).Select(x => x.GetProperty("content_id").GetString()!).ToList();
			var episodes = new List<List<JsonElement>>();
			foreach (var season in seasons)
			{
				episodes.Add(await Items($"/api/v2/catalog/items/{Uri.EscapeDataString(season)}/episodes"));
			}

			if (episodes.Count > 1 && episodes[0].Count > 1 && episodes[1].Count > 0 && !episodes.SelectMany(x => x).Any(Touched))
			{
				return (show, seasons[0]);
			}
		}

		throw new InvalidOperationException("no show with two seasons and no user data on the QA server");
	}

	private sealed class Session(SiloApiTransport silo, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{
		public SiloBudget Budget => budget;

		public Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken) => silo.SendAsync(method, pathAndQuery, body, cancellationToken);

		public BaseItemDto? Item(JsonElement card, Guid? library) => SiloCatalogMap.Item(card, map, library);

		public BaseItemDto? Collection(JsonElement card) => SiloCatalogMap.Collection(card, map);

		public string? NativeId(Guid id, SiloIdKind kind) => map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BaseItemDto>>([]);

		public void Saved()
		{
		}
	}
}
