using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.25.3, live on the local Silo QA server only (127.0.0.1:8290), opt-in (<c>NIXIE_LIVE_SILO=1</c>), reads only: the two lists a
/// rewatch is known from have the members <see cref="SiloClient"/> reads, and Home, a show's Next up and its Play read through them with
/// nothing refused. The plays themselves were measured by Nixie TV's live test (2027-01-01). Its account file is read here and never printed.
/// </summary>
[Trait("Category", "LiveIndex")]
public sealed class LiveSiloRewatchTests
{
	[LiveSiloFact]
	public async Task WhatARewatchIsKnownFrom_IsReadOnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-rewatch-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, "http://127.0.0.1:8290", budget);
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var ids = Path.Combine(Path.GetTempPath(), "nixie-live-rewatch-" + Guid.NewGuid().ToString("N"));
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log) { RewatchWait = TimeSpan.FromSeconds(20) };
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			client.BeginCatalog((path, token) => api.GetAsync(path, pair.AccessToken, profile, null, token), budget, new SiloIds(ids, "qa-server"), usePictures: false);

			var finished = await client.FinishedLatelyAsync(client.HomeSession!, CancellationToken.None);
			var watches = await client.LastWatchesAsync(client.HomeSession!, CancellationToken.None);
			using (var page = await api.GetAsync("/api/v2/progress?status=completed&limit=200", pair.AccessToken, profile, null, CancellationToken.None))
			{
				// the QA profile has finished titles; an episode with a spot is under way again (1.25.3: other live checks leave one so)
				var all = page.RootElement.GetProperty("items").EnumerateArray().ToList();
				Assert.NotEmpty(all);
				Assert.Equal(all.Where(x => x.GetProperty("position_seconds").GetDouble() <= 0).Count(x => SiloEpisodeId.Of(x.GetProperty("media_item_id").GetString()) is { SeasonNumber: > 0 }),
					finished.Sum(x => x.Done.Count));
			}

			// dated, and a last watch of their shows
			Assert.NotEmpty(watches);
			Assert.All(finished.SelectMany(x => x.Done), x => Assert.True(x.At > 0));

			Assert.NotNull(await client.GetNextUp());
			foreach (var show in finished.Select(x => x.Series))
			{
				var id = SiloIds.Compat(SiloIdKind.Item, show);
				var next = await client.GetNextUp(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Series });
				var episodes = (await client.GetSeriesEpisodes(id))!.Items!;
				Assert.NotNull(next);
				if (next.Items is [var one])
				{
					Assert.Equal(one.Id, episodes[ItemPlay.StartIndex(episodes)].Id); // the page's Next up and its Play name one episode
				}
			}

			Assert.DoesNotContain(log.Entries, x => x.Message.Contains("watched again", StringComparison.Ordinal) && x.Message.Contains("stands", StringComparison.Ordinal));
			Assert.DoesNotContain(log.Entries, x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning);
		}
		finally
		{
			client.EndCatalog();
			await api.LogoutAsync(pair.AccessToken);
			TestFolder.Delete(ids);
		}
	}
}
