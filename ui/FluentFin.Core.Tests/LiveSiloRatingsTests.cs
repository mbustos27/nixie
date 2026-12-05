using System.Text.Json.Nodes;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using FluentFin.Core.Tests.Journal;
using Microsoft.Extensions.Logging.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B4), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read
/// here and never printed. As qa-user's primary profile: a film's rating set, read, replaced and cleared through SiloClient (<c>PUT</c> and
/// <c>DELETE /api/v2/ratings/{id}</c>, the list paged), a season's refused (Silo keeps none), and the Journal's round trip on the real API
/// (a rating made in Nixie's Journal is on Silo; one made on Silo comes into the Journal at its sync; one cleared on Silo goes at the next;
/// the review's 2: one owed here and set on Silo after it gives way to Silo's, by Silo's real <c>rated_at</c>).
/// The Journal is a temporary one of the test's own; every rating of the profile is put back as it was.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(CollectionNamesSerial.Name)]
public sealed class LiveSiloRatingsTests
{
	private const string Native = "http://127.0.0.1:8290";
	private const string Film = "movie-tmdb-604";
	private const string Other = "movie-tmdb-603";

	[LiveSiloFact]
	public async Task Ratings_SetReadClearedAndSynced_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-ratings-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var check = new SiloApi(http, Native); // the test's own reads and restores: not the client's
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		string? profile = null;
		var had = new Dictionary<string, int?>(StringComparer.Ordinal);
		var ids = Path.Combine(Path.GetTempPath(), "nixie-live-b4-" + Guid.NewGuid().ToString("N"));
		var journalFolder = Path.Combine(Path.GetTempPath(), "nixie-live-b4-journal-" + Guid.NewGuid().ToString("N"));
		try
		{
			profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			foreach (var id in new[] { Film, Other })
			{
				had[id] = await RatingOn(check, pair.AccessToken, profile, id);
			}

			var live = new LiveHome(api, pair.AccessToken, profile, budget, new SiloCatalogContext(new SiloIds(ids, "qa-server"), new SiloArtwork()));
			var log = new CoreListLogger<SiloClient>();
			var client = new SiloClient(log) { HomeSessionForTests = live };
			var film = SiloIds.Compat(SiloIdKind.Item, Film);
			var other = SiloIds.Compat(SiloIdKind.Item, Other);
			Assert.True(client.KeepsRatings);
			Assert.Same(client, ServerRatingsOf.Of(client));

			// SiloClient: set, read (the entry and the list), replace, clear
			Assert.True(await client.SaveRatingAsync(film, 7));
			Assert.Equal(7, await RatingOn(check, pair.AccessToken, profile, Film));
			var list = await client.ReadRatingsAsync();
			Assert.NotNull(list);
			Assert.True(list.Whole);
			var entry = Assert.Single(list.Items, x => x.ItemId == film);
			Assert.Equal((RatedItemKind.Movie, 7), (entry.Kind, entry.Rating));
			Assert.True(entry.RatedAt > DateTimeOffset.UtcNow.AddMinutes(-10) && entry.RatedAt < DateTimeOffset.UtcNow.AddMinutes(10), $"rated_at {entry.RatedAt:O}");
			Assert.True(await client.SaveRatingAsync(film, 10));
			Assert.Equal(10, await RatingOn(check, pair.AccessToken, profile, Film));
			Assert.True(await client.SaveRatingAsync(film, 0));
			Assert.Null(await RatingOn(check, pair.AccessToken, profile, Film));
			Assert.True(await client.SaveRatingAsync(film, 0)); // a clear of none: taken all the same
			Assert.False(await client.SaveRatingAsync(SiloIds.Compat(SiloIdKind.Item, "season-tvdb-73587-1"), 6)); // Silo keeps no season's

			// the Journal on the real API: a rating made in Nixie goes to Silo, one made on Silo comes in at the sync, one cleared there goes
			using var store = new JournalStore(Path.Combine(journalFolder, JournalStore.FileName), NullLogger<JournalStore>.Instance);
			var session = new FakeSession(new JournalProfile("qa-server", Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000b4"), "Silo QA", "qa-user", Native));
			var journal = new JournalService(store, client, session, NullLogger<JournalService>.Instance);
			Assert.NotNull(journal.ServerRatings);
			Assert.True(await journal.SetRatingAsync(new RatedItem(film, RatedItemKind.Movie, null, "Film 604"), 9));
			Assert.Equal(9, await RatingOn(check, pair.AccessToken, profile, Film));
			Assert.Empty(store.OwedRatings(session.Current!));

			using (await check.SendJsonAsync(HttpMethod.Put, $"/api/v2/ratings/{Other}", new { rating = 3 }, pair.AccessToken, profile, null, CancellationToken.None))
			{
			}

			var first = await JournalRatingsSync.RunAsync(journal, session.Current!, NullLogger.Instance);
			Assert.True(first!.Completed, first.Error);
			Assert.Equal(3, store.GetRating(session.Current!, other)?.Value);
			Assert.Equal(9, store.GetRating(session.Current!, film)?.Value);

			using (await check.SendJsonAsync(HttpMethod.Delete, $"/api/v2/ratings/{Other}", null, pair.AccessToken, profile, null, CancellationToken.None))
			{
			}

			var second = await JournalRatingsSync.RunAsync(journal, session.Current!, NullLogger.Instance);
			Assert.True(second!.Completed, second.Error);
			Assert.Null(store.GetRating(session.Current!, other)); // cleared on Silo: cleared in the Journal
			Assert.Equal(9, store.GetRating(session.Current!, film)?.Value);

			// the review's 2, on Silo's real rated_at: a rating owed here, then one set on Silo after it: the owed one gives way, never sent
			store.SetRating(session.Current!, film, RatedItemKind.Movie, 4, null, "Film 604");
			store.OweRating(session.Current!, film);
			await Task.Delay(TimeSpan.FromSeconds(1.5));
			using (await check.SendJsonAsync(HttpMethod.Put, $"/api/v2/ratings/{Film}", new { rating = 6 }, pair.AccessToken, profile, null, CancellationToken.None))
			{
			}

			var third = await JournalRatingsSync.RunAsync(journal, session.Current!, NullLogger.Instance);
			Assert.True(third!.Completed, third.Error);
			Assert.Equal(6, await RatingOn(check, pair.AccessToken, profile, Film)); // Silo's newer one stays
			Assert.Equal(6, store.GetRating(session.Current!, film)?.Value);
			Assert.Empty(store.OwedRatings(session.Current!));

			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning && !x.Message.Contains("rating", StringComparison.OrdinalIgnoreCase));
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllTextAsync(outFile, new JsonObject
				{
					["server"] = "local Silo QA (loopback)", ["listed"] = list.Items.Count, ["requests"] = live.Sent,
					["firstSync"] = first.ToString(), ["secondSync"] = second.ToString(), ["thirdSync"] = third.ToString(),
				}.ToJsonString());
			}
		}
		finally
		{
			if (profile is not null)
			{
				foreach (var (id, rating) in had)
				{
					// put back as it was
					using var _ = rating is { } value
						? await check.SendJsonAsync(HttpMethod.Put, $"/api/v2/ratings/{id}", new { rating = value }, pair.AccessToken, profile, null, CancellationToken.None)
						: await check.SendJsonAsync(HttpMethod.Delete, $"/api/v2/ratings/{id}", null, pair.AccessToken, profile, null, CancellationToken.None);
				}
			}

			await api.LogoutAsync(pair.AccessToken);
			Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
			TestFolder.Delete(journalFolder);
			TestFolder.Delete(ids);
		}
	}

	// the profile's rating of a title on Silo now, read apart from the client; null when it has none (Silo's 404)
	private static async Task<int?> RatingOn(SiloApi api, string token, string profile, string contentId)
	{
		try
		{
			using var entry = await api.GetAsync($"/api/v2/ratings/{contentId}", token, profile, null);
			return entry.RootElement.GetProperty("rating").GetInt32();
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			return null;
		}
	}

	private sealed class LiveHome(SiloApi api, string token, string profile, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{
		public int Sent { get; private set; }

		public SiloBudget Budget => budget;

		public async Task<System.Text.Json.JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
		{
			Sent++;
			return await api.SendJsonAsync(method, pathAndQuery, body, token, profile, null, cancellationToken);
		}

		public Jellyfin.Sdk.Generated.Models.BaseItemDto? Item(System.Text.Json.JsonElement card, Guid? library) => SiloCatalogMap.Item(card, map, library);

		public Jellyfin.Sdk.Generated.Models.BaseItemDto? Collection(System.Text.Json.JsonElement card) => SiloCatalogMap.Collection(card, map);

		public string? NativeId(Guid id, SiloIdKind kind) => map.Ids.ToNative(id, kind);

		public Task<IReadOnlyList<Jellyfin.Sdk.Generated.Models.BaseItemDto>> PartOfAsync(Guid itemId, CancellationToken cancellationToken) =>
			Task.FromResult<IReadOnlyList<Jellyfin.Sdk.Generated.Models.BaseItemDto>>([]);

		public void Saved()
		{
		}
	}
}
