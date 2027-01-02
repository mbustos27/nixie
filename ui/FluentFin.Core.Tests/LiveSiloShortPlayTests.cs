using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.25.3, live on the local Silo QA server only (127.0.0.1:8290), opt-in (<c>NIXIE_LIVE_SILO=1</c>): a play that ends under Silo's
/// limit keeps its place (<see cref="SiloShortPlay"/>), on a film never watched and on the same one marked watched. In real time, about
/// 80 s: the QA films are short, so the player goes back over the same second until 30 s were watched. The film's state is put back. The
/// account file is read here and never printed.
/// </summary>
[Trait("Category", "LiveIndex")]
public sealed class LiveSiloShortPlayTests(ITestOutputHelper output)
{
	[LiveSiloFact]
	public async Task AShortPlay_KeepsItsPlace_AndAWatchedFilmItsMark_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var api = new SiloApi(http, "http://127.0.0.1:8290");
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			var silo = new SiloApiTransport(api, pair.AccessToken, profile);
			var log = new CoreListLogger<SiloPlays>();
			var plays = new SiloPlays(new SiloPlayback(silo, log), "1.25.3-live", log) { PlaceWait = TimeSpan.FromSeconds(20) };

			var known = (await Entries(silo)).Select(x => x.Id).ToHashSet();
			string? film = null;
			using (var catalog = await silo.SendAsync(HttpMethod.Get, "/api/v2/catalog?type=movie&sort=title&limit=50", null))
			{
				film = catalog.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("content_id").GetString()!).FirstOrDefault(x => !known.Contains(x));
			}

			Assert.True(film is not null, "no film of the QA server is without progress");
			var id = Uri.EscapeDataString(film);
			try
			{
				foreach (var watched in new[] { false, true })
				{
					if (watched)
					{
						using var marked = await silo.SendAsync(HttpMethod.Post, $"/api/v2/watched/{id}", null);
					}

					var session = (await plays.PlayInfoAsync(SiloIds.Compat(SiloIdKind.Item, film), new SiloPlayOptions { StartSeconds = 0 })).Session!;
					for (var i = 0; i < 5; i++)
					{
						await Task.Delay(TimeSpan.FromSeconds(1));
						await plays.ProgressAsync(session.SessionId, 2.5, paused: false);
						await Task.Delay(TimeSpan.FromSeconds(7));
						await plays.ProgressAsync(session.SessionId, 1.5, paused: false);
					}

					Assert.DoesNotContain(await Entries(silo), x => x.Id == film && x.Position > 0); // Silo dropped every one
					Assert.Equal("stopped", (await plays.StopAsync(session.SessionId, 2.4))!.Outcome);
					var held = Assert.Single(await Entries(silo), x => x.Id == film);
					Assert.Equal((2.4, watched), (held.Position, held.Completed));
				}

				Assert.Equal(2, log.Entries.Count(x => x.Message == "[silo] the place: written by Nixie"));
				output.WriteLine("a short play kept its place twice; the watched mark stayed");
			}
			finally
			{
				foreach (var path in new[] { $"/api/v2/watched/{id}", $"/api/v2/progress/{id}/position" })
				{
					try
					{
						using var done = await silo.SendAsync(HttpMethod.Delete, path, null);
					}
					catch (SiloException)
					{
					}
				}
			}

			Assert.DoesNotContain(await Entries(silo), x => x.Id == film && (x.Position > 0 || x.Completed)); // put back
		}
		finally
		{
			await api.LogoutAsync(pair.AccessToken);
		}
	}

	private static async Task<List<(string Id, double Position, bool Completed)>> Entries(SiloApiTransport silo)
	{
		using var page = await silo.SendAsync(HttpMethod.Get, "/api/v2/progress?limit=200", null);
		return [.. page.RootElement.GetProperty("items").EnumerateArray().Select(x => (x.GetProperty("media_item_id").GetString()!, x.GetProperty("position_seconds").GetDouble(),
			x.GetProperty("completed").ValueKind == JsonValueKind.True))];
	}
}
