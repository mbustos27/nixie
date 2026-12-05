using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S4), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read
/// here and never printed. As qa-user's primary profile, through SiloClient's Home members on the real API: Home's rows (Continue watching,
/// Next up, a library's latest, a series' next episode), a favourite and a watched mark each made and undone, and Remove from Continue
/// watching (the resume point cleared) with its Undo (<c>sync/progress</c>); every request counted in the account's budget. Each change is
/// put back as it was. No home dismissal is sent here (Remove isn't one: the review's Major 1; 1.12's hide has its own live check,
/// <see cref="LiveSiloHideTests"/>). The cards are mapped by S2's mapper
/// (<see cref="SiloCatalogMap"/>); the requests go through <see cref="SiloApi"/>'s request of any method (S1's).
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(CollectionNamesSerial.Name)]
public sealed class LiveSiloHomeTests
{
	private const string Native = "http://127.0.0.1:8290";

	private sealed class LiveSession(SiloApi api, string token, string profile, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{

		public int Sent { get; private set; }

		public SiloBudget Budget => budget;

		public async Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
		{
			Sent++;
			return await api.SendJsonAsync(method, pathAndQuery, body, token, profile, null, cancellationToken); // S1's request of any method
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
	public async Task HomesRows_Marks_AndRemove_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-home-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var check = new SiloApi(http, Native); // the test's own reads of what Silo has: not the client's, not in its budget
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			var ids = Path.Combine(Path.GetTempPath(), "nixie-live-s4-" + Guid.NewGuid().ToString("N"));
			var live = new LiveSession(api, pair.AccessToken, profile, budget, new SiloCatalogContext(new SiloIds(ids, "qa-server"), new SiloArtwork()));
			var log = new CoreListLogger<SiloClient>();
			var client = new SiloClient(log) { HomeSessionForTests = live };
			var before = budget.ThisHour;

			// Home's rows
			var continuing = await client.GetContinueWatching();
			var nextUp = await client.GetNextUp();
			Assert.NotNull(continuing);
			Assert.NotNull(nextUp);
			Assert.NotEmpty(continuing.Items!); // the QA server has a film and an episode under way
			Assert.All(continuing.Items!, x => Assert.True(x.UserData?.PlaybackPositionTicks > 0));
			var latest = await client.GetLatestItems(new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Library, "1"), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder });
			Assert.NotEmpty(latest!);
			var zone = await client.GetNextUp(new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587"), Type = BaseItemDto_Type.Series });
			Assert.Equal(BaseItemDto_Type.Episode, Assert.Single(zone!.Items!).Type);

			// a favourite and a watched mark, each made and put back as they were
			var film = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-604");
			var was = await State(check, pair.AccessToken, profile, "movie-tmdb-604");
			var dto = new BaseItemDto { Id = film, Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { IsFavorite = was.Favorite, Played = was.Played } };
			Assert.True((await client.SetIsFavorite(dto, !was.Favorite))!.IsFavorite == !was.Favorite);
			Assert.Equal(!was.Favorite, (await State(check, pair.AccessToken, profile, "movie-tmdb-604")).Favorite);
			Assert.NotNull(await client.SetIsFavorite(dto, was.Favorite));
			Assert.Equal(was.Favorite, (await State(check, pair.AccessToken, profile, "movie-tmdb-604")).Favorite);

			Assert.NotNull(await client.SetPlayed(dto, !was.Played));
			Assert.Equal(!was.Played, (await State(check, pair.AccessToken, profile, "movie-tmdb-604")).Played);
			Assert.NotNull(await client.SetPlayed(dto, was.Played));
			Assert.Equal(was.Played, (await State(check, pair.AccessToken, profile, "movie-tmdb-604")).Played);

			// Remove from Continue watching (the review's Major 1): its resume point cleared, as Home's Remove does; the Undo's sync/progress
			// puts it back (Silo's positions are whole seconds or more: the same ticks)
			var card = continuing.Items!.First(x => x.Type == BaseItemDto_Type.Movie);
			var ticks = card.UserData!.PlaybackPositionTicks!.Value;
			Assert.True(await client.SetResumePosition(card.Id!.Value, 0));
			Assert.DoesNotContain((await client.GetContinueWatching())!.Items!, x => x.Id == card.Id);
			Assert.True(await client.SetResumePosition(card.Id!.Value, ticks));
			var back = Assert.Single((await client.GetContinueWatching())!.Items!, x => x.Id == card.Id);
			Assert.Equal(ticks, back.UserData!.PlaybackPositionTicks);

			// every request counted in the account's one budget; nothing failed
			Assert.Equal(live.Sent, budget.ThisHour - before);
			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllTextAsync(outFile, new JsonObject
				{
					["server"] = "local Silo QA (loopback)", ["continueWatching"] = continuing.Items!.Count, ["nextUp"] = nextUp.Items!.Count, ["latest"] = latest!.Count,
					["requests"] = live.Sent, ["counted"] = budget.ThisHour - before,
				}.ToJsonString());
			}
		}
		finally
		{
			await api.LogoutAsync(pair.AccessToken);
		}
	}

	// what Silo has now of a title (its detail's user_state), read apart from the client
	private static async Task<(bool Favorite, bool Played)> State(SiloApi api, string token, string profile, string contentId)
	{
		using var detail = await api.GetAsync($"/api/v2/catalog/items/{contentId}?image_size=small", token, profile, null);
		var state = detail.RootElement.GetProperty("user_state");
		return (state.GetProperty("is_favorite").GetBoolean(), state.GetProperty("played").GetBoolean());
	}
}
