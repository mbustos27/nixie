using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (silo2), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read here and
/// never printed. As qa-user's primary profile, through SiloClient's 1.13 members on the real API: Watch tonight, Popular, Recently added and the
/// favorites read as rows; the profile's Home layout; the watch history's first page (read only: a Remove on Silo can't be undone, so the fake
/// checks it); a film marked Not interested and cleared; a show's kept audio written and read back by a second client; the household's title
/// standings as far as the profile may ask. Everything is left as it was found. Writes counts only (no title, name, URL or token) to
/// <c>NIXIE_LIVE_SILO_OUT</c>.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(CollectionNamesSerial.Name)]
public sealed class LiveSiloUsedMoreTests
{
	private const string Native = "http://127.0.0.1:8290";
	private const string Film = "movie-tmdb-604";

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
	public async Task SilosRows_Layout_History_NotInterested_AudioAndAllowances_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-113-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var check = new SiloApi(http, Native); // the test's own reads of what Silo has: not the client's, not in its budget
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			var ids = Path.Combine(Path.GetTempPath(), "nixie-live-113-" + Guid.NewGuid().ToString("N"));
			var map = new SiloCatalogContext(new SiloIds(ids, "qa-server"), new SiloArtwork());
			var live = new LiveSession(api, pair.AccessToken, profile, budget, map);
			var log = new CoreListLogger<SiloClient>();
			SiloClient Client() => new(log) { HomeSessionForTests = live, NotInterestedMarksForTests = map.NotInterested };
			var client = Client();
			var counts = new JsonObject { ["server"] = "local Silo QA (loopback)" };

			// #2, #7: the rows, each one page of cards
			foreach (var kind in Enum.GetValues<SiloShelfKind>())
			{
				var shelf = await client.ReadShelfAsync(kind);
				Assert.NotNull(shelf);
				Assert.All(shelf.Items, x => Assert.False(string.IsNullOrEmpty(x.Name)));
				Assert.Equal(shelf.Items.Count, shelf.Items.Select(x => x.Id).Distinct().Count());
				counts[kind.ToString()] = shelf.Items.Count;
			}

			// #18: the profile's Home layout
			var layout = await client.ReadHomeLayoutAsync();
			Assert.NotNull(layout);
			counts["sections"] = layout.Sections.Count;
			counts["shown"] = string.Join(",", SiloShelves.Shown(layout));

			// #14: the history's first page, newest first
			var history = await client.ReadHistoryAsync(null);
			Assert.NotNull(history);
			Assert.Equal(history.Entries.Select(x => x.WatchedAt).OrderDescending(), history.Entries.Select(x => x.WatchedAt));
			counts["history"] = history.Entries.Count;

			// #1: Not interested, a film marked and cleared (put back as it was found)
			await client.KnowNotInterestedAsync();
			var film = SiloIds.Compat(SiloIdKind.Item, Film);
			var wasMarked = await Marked(check, pair.AccessToken, profile);
			var offered = client.NotInterestedCard(film);
			counts["notInterestedOffered"] = offered is not null;
			if (offered is { } card)
			{
				Assert.Equal(Film, card.ContentId);
				await client.SetNotInterestedAsync(film, Film, true, CancellationToken.None);
				Assert.True(await Marked(check, pair.AccessToken, profile));
				Assert.True(client.MarkedNotInterested(film));
				await client.SetNotInterestedAsync(film, Film, false, CancellationToken.None);
				Assert.False(await Marked(check, pair.AccessToken, profile));
				if (wasMarked)
				{
					await client.SetNotInterestedAsync(film, Film, true, CancellationToken.None);
				}
			}

			Assert.Equal(wasMarked, await Marked(check, pair.AccessToken, profile));

			// #3: a show's kept audio, written and read back by a second client (no cache of the first's), then put back
			string show;
			using (var shows = await check.GetAsync("/api/v2/catalog?type=series&limit=1&image_size=small", pair.AccessToken, profile, null))
			{
				show = shows.RootElement.GetProperty("items")[0].GetProperty("content_id").GetString()!;
			}

			var showId = SiloIds.Compat(SiloIdKind.Item, show);
			var before = await Pref(check, pair.AccessToken, profile, show);
			var (read, had) = await client.GetAudioPrefAsync(showId);
			Assert.True(read);
			Assert.Equal(before is null, had is null);
			var mine = new SiloAudioPref("jpn", 1, new SiloAudioTrack("jpn", "Japanese", "aac"));
			try
			{
				Assert.True(await client.SetAudioPrefAsync(showId, mine));
				var (readAgain, back) = await Client().GetAudioPrefAsync(showId);
				Assert.True(readAgain);
				// Silo keeps audio_language in its two-letter form ("jpn" comes back "ja", QA 2026-12-09) and the signature as sent: the backend
				// matches by the signature's language first (track_choices.from_silo), so Nixie's own write matches its streams again
				Assert.Equal(("ja", "jpn", 1, "Japanese"), (back!.Language, back.Track?.Language, back.TrackIndex, back.Track?.Title));
				Assert.NotNull(back.UpdatedAt);
			}
			finally
			{
				if (before is null)
				{
					using var _ = await check.SendJsonAsync(HttpMethod.Delete, "/api/v2/audio-prefs/" + show, null, pair.AccessToken, profile, null);
				}
				else
				{
					var body = new JsonObject { ["audio_language"] = before["audio_language"]?.DeepClone(), ["audio_track_index"] = before["audio_track_index"]?.DeepClone() };
					if (before["track_signature"] is { } signature)
					{
						body["track_signature"] = signature.DeepClone();
					}

					using var _ = await check.SendJsonAsync(HttpMethod.Put, "/api/v2/audio-prefs/" + show, body, pair.AccessToken, profile, null);
				}
			}

			Assert.Equal(before?["audio_language"]?.ToString(), (await Pref(check, pair.AccessToken, profile, show))?["audio_language"]?.ToString());

			// #13: the household's standings, as far as the profile may ask
			bool mayAsk;
			using (var cap = await check.GetAsync("/api/v2/capabilities/title-allowances", pair.AccessToken, profile, null))
			{
				mayAsk = cap.RootElement.GetProperty("state").GetString() == "available" && cap.RootElement.GetProperty("allowed").GetBoolean();
			}

			var hidden = await client.HiddenFromAsync(new BaseItemDto { Id = film, Type = BaseItemDto_Type.Movie, Name = "a QA film" });
			Assert.Equal(mayAsk, hidden is not null);
			counts["allowancesAsked"] = mayAsk;
			counts["hiddenFrom"] = hidden?.Count;

			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
			counts["requests"] = live.Sent;
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllTextAsync(outFile, counts.ToJsonString());
			}
		}
		finally
		{
			await api.LogoutAsync(pair.AccessToken);
		}
	}

	private static async Task<bool> Marked(SiloApi api, string token, string profile)
	{
		try
		{
			using var _ = await api.GetAsync("/api/v2/not-interested/" + Film, token, profile, null);
			return true;
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			return false;
		}
	}

	private static async Task<JsonNode?> Pref(SiloApi api, string token, string profile, string show)
	{
		try
		{
			using var doc = await api.GetAsync("/api/v2/audio-prefs/" + show, token, profile, null);
			return JsonNode.Parse(doc.RootElement.GetRawText());
		}
		catch (SiloException ex) when (ex.Status == 404)
		{
			return null;
		}
	}
}
