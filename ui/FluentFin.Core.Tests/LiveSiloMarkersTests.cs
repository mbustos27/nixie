using System.Reactive.Subjects;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B3), live on the local Silo QA server only (F:\Dev\silo-qa: Silo's own API at 127.0.0.1:8290, its Jellyfin layer at
/// 127.0.0.1:8296, loopback only; never another Silo server), opt-in (<c>NIXIE_LIVE_SILO=1</c>). Its account file
/// (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>) is read here and never printed. Mechanics only:
/// <list type="bullet">
/// <item>every season of the 2 series is listed with its episodes' versions (the real client's <c>GetSeasonEpisodeFiles</c>, a season
/// at a time), each version's Silo file id is in its layer path, and each file's markers are read through the kept native session
/// (the real SiloSessions and SiloMarkers); what Silo's default libraries hold is counted (no detection: none, as found on
/// 2026-12-01);</item>
/// <item>who may write, as the contract says and the server answers: qa-user may not, qa-admin may on its primary profile only;</item>
/// <item>with <c>NIXIE_LIVE_SILO_WRITE=1</c>, on a file Silo holds only clears for (no other file is touched): the save counts the clear
/// as Silo's say and writes nothing (the review's Major 3); then one write through the kept session, shown by the native read and by
/// the layer's MediaSegments (what the backend reads as "server"), and cleared again, which leaves the file as it was (a clear).</item>
/// </list>
/// Writes counts only (no title, name or token) to <c>NIXIE_LIVE_SILO_OUT</c>.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloMarkersTests
{
	private const string Native = "http://127.0.0.1:8290";
	private const string Layer = "http://127.0.0.1:8296";
	private const string Client = "MediaBrowser Client=\"Nixie live check\", Device=\"live\", DeviceId=\"nixie-live-silo-110-b3\", Version=\"1.10.0\"";

	private sealed record Signed(SiloApi Api, SiloSession Pair, IReadOnlyList<SiloProfile> Profiles, AuthenticationResult Layer, JellyfinClient Client, HomeCache Home);

	[LiveSiloFact]
	public async Task SilosMarkers_ReadByFile_AndWhoMayWrite_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var accounts = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback)" };
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-silo-b3-" + Guid.NewGuid().ToString("N"));
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		using var layer = new HttpClient { BaseAddress = new Uri(Layer), Timeout = TimeSpan.FromMinutes(1) };
		var budget = SiloBudget.For("live-silo-b3-" + Guid.NewGuid().ToString("N"));
		var signedIn = new List<Signed>();
		var sessions = new SiloSessions(null, null, null) { BudgetFor = _ => budget };
		var markers = new SiloMarkers(sessions) { BudgetOf = _ => budget };
		try
		{
			// qa-user: the episodes, their files, every file's markers
			var user = await SignInBoth(http, layer, accounts["user"]!, budget, folder, "user");
			signedIn.Add(user);
			var userKey = await Keep(sessions, user, user.Profiles.First(x => x.IsPrimary));
			var series = await SeriesIds(layer, user.Layer);
			summary["series"] = series.Count;
			var files = new List<(Guid Episode, string FileId, long? Ticks, Guid Season)>();
			var seasons = 0;
			foreach (var id in series)
			{
				foreach (var season in await SeasonIds(layer, user.Layer, id))
				{
					seasons++;
					var episodes = await user.Client.GetSeasonEpisodeFiles(id, season);
					Assert.NotNull(episodes);
					Assert.All(episodes, e => Assert.Equal(season, e.SeasonId)); // the one season only
					var paths = episodes.SelectMany(e => e.MediaSources ?? []).Select(s => s.Path).ToList();
					Assert.All(paths, path => Assert.NotNull(SiloMarkers.FileIdOf(path))); // every version's file is in its layer path
					files.AddRange(SiloMarkers.Files(episodes, season).Select(f => (f.EpisodeId, f.FileId, f.RunTimeTicks, season)));
				}
			}

			summary["seasons"] = seasons;

			summary["episodeFiles"] = files.Count;
			var kinds = new JsonObject();
			var read = 0;
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var manual = 0;
			foreach (var (_, fileId, ticks, _) in files)
			{
				var found = await markers.ReadAsync(userKey, fileId, ticks);
				Assert.NotNull(found);
				read++;
				manual += found.Manual is { Count: > 0 } ? 1 : 0;
				foreach (var m in found.Markers)
				{
					kinds[m.Type] = ((int?)kinds[m.Type] ?? 0) + 1;
				}
			}

			summary["filesWithAManualEntry"] = manual;

			summary["filesRead"] = read;
			summary["readMs"] = watch.ElapsedMilliseconds;
			summary["markersByType"] = kinds;
			// kept: a second pass asks nothing
			var before = budget.ThisHour;
			foreach (var (_, fileId, ticks, _) in files)
			{
				await markers.ReadAsync(userKey, fileId, ticks);
			}

			Assert.Equal(before, budget.ThisHour);
			Assert.False(await markers.MayWriteAsync(userKey)); // qa-user: no marker_edit
			summary["userMayWrite"] = false;

			// qa-admin: may on its primary profile, not on its second
			var admin = await SignInBoth(http, layer, accounts["admin"]!, budget, folder, "admin");
			signedIn.Add(admin);
			var adminKey = await Keep(sessions, admin, admin.Profiles.First(x => x.IsPrimary));
			Assert.True(await markers.MayWriteAsync(adminKey));
			summary["adminPrimaryMayWrite"] = true;
			var second = admin.Profiles.First(x => !x.IsPrimary && !x.HasPin);
			await Keep(sessions, admin, second);
			Assert.False(await markers.MayWriteAsync(adminKey));
			summary["adminSecondMayWrite"] = false;

			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_WRITE") == "1")
			{
				await Keep(sessions, admin, admin.Profiles.First(x => x.IsPrimary));
				summary["roundTrip"] = await RoundTrip(sessions, markers, adminKey, admin, layer, files);
			}
		}
		finally
		{
			await sessions.SignOutAsync();
			foreach (var s in signedIn)
			{
				await s.Api.LogoutAsync(s.Pair.AccessToken);
				if (s.Layer.AccessToken is { Length: > 0 } token)
				{
					await SignOut(layer, token);
				}

				s.Home.Dispose();
			}

			TestFolder.Delete(folder);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			}
		}
	}

	/// <summary>
	/// On a file Silo holds only clears for already (a manual entry with no times for every kind): the save the viewer's Yes runs counts
	/// the clear as Silo's say and writes nothing; then one write through the kept session, read back natively and on the layer, and
	/// cleared again (the file is as it was: Silo keeps a clear as a manual entry, and its DELETE leaves it so).
	/// </summary>
	private static async Task<JsonObject> RoundTrip(SiloSessions sessions, SiloMarkers markers, string key, Signed admin, HttpClient layer, List<(Guid Episode, string FileId, long? Ticks, Guid Season)> files)
	{
		var trip = new JsonObject();
		(Guid Episode, string FileId, long? Ticks, Guid Season)? target = null;
		foreach (var candidate in files)
		{
			using var raw = await sessions.GetAsync(key, "/api/v2/markers/files/" + candidate.FileId);
			var root = raw.RootElement;
			if (new[] { "intro", "credits", "recap", "preview" }.All(k => root.TryGetProperty(k, out var s) && s.TryGetProperty("source", out var src)
				&& src.GetString() == "manual" && !s.TryGetProperty("start_seconds", out _)))
			{
				target = candidate;
				break;
			}
		}

		if (target is not { } t)
		{
			trip["skipped"] = "no file holds only a clear";
			return trip;
		}

		var offer = new SiloSkipOffer(key, Guid.Empty, null, SiloMarkers.Intro, "start", 5, 35, "", t.Season);
		var result = await markers.SaveAsync(offer, (_, _, _) => Task.FromResult<IReadOnlyList<SiloEpisodeFile>?>([new SiloEpisodeFile(t.FileId, t.Ticks, t.Episode)]));
		Assert.Equal((0, 1, SiloSaveStop.None), (result.Saved, result.Had, result.Stop)); // the clear is Silo's say: never written over
		trip["saveOverAClear"] = "wrote nothing (Silo's say)";
		using (var written = await sessions.PutAsync(key, "/api/v2/markers/files/" + t.FileId,
			new Dictionary<string, object> { ["intro"] = new Dictionary<string, double> { ["start_seconds"] = 5, ["end_seconds"] = 35 } }))
		{
		}

		trip["wrote"] = 1;
		try
		{
			using (var back = await sessions.GetAsync(key, "/api/v2/markers/files/" + t.FileId))
			{
				var intro = SiloMarkers.Map(back.RootElement, t.Ticks).Single(x => x.Type == "Intro");
				Assert.Equal((TimeSpan.FromSeconds(5).Ticks, TimeSpan.FromSeconds(35).Ticks, "manual"), (intro.StartTicks, intro.EndTicks, intro.By));
			}

			using var request = new HttpRequestMessage(HttpMethod.Get, $"/MediaSegments/{t.Episode:N}");
			request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{admin.Layer.AccessToken}\"");
			using var answer = await layer.SendAsync(request);
			var segments = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!["Items"]!.AsArray();
			Assert.Contains(segments, x => (string?)x!["Type"] == "Intro" && (long)x["StartTicks"]! == TimeSpan.FromSeconds(5).Ticks);
			trip["layerMirrors"] = true;
		}
		finally
		{
			using var cleared = await sessions.PutAsync(key, "/api/v2/markers/files/" + t.FileId, new Dictionary<string, object?> { ["intro"] = null });
			trip["clearedAgain"] = SiloMarkers.Map(cleared.RootElement, t.Ticks).Count == 0;
		}

		return trip;
	}

	private static async Task<string> Keep(SiloSessions sessions, Signed signed, SiloProfile profile)
	{
		await sessions.KeepAsync(Layer, signed.Client.UserId, SiloKept.From(Native, signed.Pair, profile.Id, null, profile.IsPrimary ? null : "other", DateTimeOffset.UtcNow), null, remember: false);
		return HomeCache.FileKey(Layer, signed.Client.UserId);
	}

	private static async Task<Signed> SignInBoth(HttpClient http, HttpClient layer, JsonNode account, SiloBudget budget, string folder, string who)
	{
		var (name, password) = ((string)account["username"]!, (string)account["password"]!);
		var api = new SiloApi(http, Native, budget);
		var pair = await api.LoginAsync(name, password);
		var profiles = await api.ProfilesAsync(pair.AccessToken);
		var auth = await SignIn(layer, name, password);
		var home = new HomeCache(Path.Combine(folder, who, "HomeCache"), new Subject<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);
		var client = new JellyfinClient(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<Settings.ISettings>(), home);
		await client.Initialize(Layer, auth);
		return new Signed(api, pair, profiles, auth, client, home);
	}

	private static async Task<List<Guid>> SeriesIds(HttpClient layer, AuthenticationResult auth)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, $"/Items?userId={auth.User!.Id:N}&IncludeItemTypes=Series&Recursive=true&Limit=50");
		request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{auth.AccessToken}\"");
		using var answer = await layer.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"series: HTTP {(int)answer.StatusCode}");
		return [.. JsonNode.Parse(await answer.Content.ReadAsStringAsync())!["Items"]!.AsArray().Select(x => Guid.Parse((string)x!["Id"]!))];
	}

	private static async Task<List<Guid>> SeasonIds(HttpClient layer, AuthenticationResult auth, Guid series)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, $"/Shows/{series:N}/Seasons?userId={auth.User!.Id:N}");
		request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{auth.AccessToken}\"");
		using var answer = await layer.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"seasons: HTTP {(int)answer.StatusCode}");
		return [.. JsonNode.Parse(await answer.Content.ReadAsStringAsync())!["Items"]!.AsArray().Select(x => Guid.Parse((string)x!["Id"]!))];
	}

	private static async Task<AuthenticationResult> SignIn(HttpClient http, string name, string password)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName")
		{
			Content = new StringContent(new JsonObject { ["Username"] = name, ["Pw"] = password }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
		};
		request.Headers.TryAddWithoutValidation("Authorization", Client);
		using var answer = await http.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"sign-in: HTTP {(int)answer.StatusCode}");
		var json = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!;
		return new AuthenticationResult
		{
			AccessToken = (string?)json["AccessToken"],
			ServerId = (string?)json["ServerId"],
			User = new UserDto { Id = Guid.Parse((string)json["User"]!["Id"]!), Name = "live" },
		};
	}

	private static async Task SignOut(HttpClient http, string token)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Sessions/Logout");
		request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{token}\"");
		using var _ = await http.SendAsync(request);
	}
}
