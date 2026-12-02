using System.Reactive.Subjects;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>A fact that runs only when asked for (<c>NIXIE_LIVE_SILO=1</c>), against the local Silo QA server only.</summary>
public sealed class LiveSiloFactAttribute : FactAttribute
{
	public LiveSiloFactAttribute()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO") != "1")
		{
			Skip = "the opt-in live check of Silo's native catalog on the local Silo QA server (NIXIE_LIVE_SILO=1)";
		}
	}
}

/// <summary>
/// Nixie 1.10 (silo, B0/B1), live on the local Silo QA server only (F:\Dev\silo-qa: Silo's own API at 127.0.0.1:8290, its Jellyfin
/// layer at 127.0.0.1:8296, loopback only; never another Silo server). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default
/// F:\Dev\silo-qa\qa-credentials.json) is read here and never printed. Mechanics only (7 films, 2 series): the native session kept and
/// refreshed through the real API, the index's real reads on the layer, then the native whole read tied to them by provider ids, the
/// facts laid over (keywords, networks, named countries, ratings), box sets asked, nothing busy, and both sessions signed out. Writes
/// counts only (no title, name or token) to <c>NIXIE_LIVE_SILO_OUT</c>.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out (OutsideHarnessLaunchTests): it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloNativeTests
{
	private const string Native = "http://127.0.0.1:8290";
	private const string Layer = "http://127.0.0.1:8296";
	private const string Client = "MediaBrowser Client=\"Nixie live check\", Device=\"live\", DeviceId=\"nixie-live-silo-110\", Version=\"1.10.0\"";

	[LiveSiloFact]
	public async Task TheNativeSession_AndTheNativeCatalog_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		var (name, password) = ((string)account["username"]!, (string)account["password"]!);
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback)" };
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-silo-" + Guid.NewGuid().ToString("N"));
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-" + Guid.NewGuid().ToString("N"));

		// B0: a native sign-in, its profile, and the session kept beside the layer's sign-in
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync(name, password);
		using var layer = new HttpClient { BaseAddress = new Uri(Layer), Timeout = TimeSpan.FromMinutes(2) };
		var messages = new Subject<IOutboundWebSocketMessage>();
		var homeCache = new HomeCache(Path.Combine(folder, "HomeCache"), messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var client = new JellyfinClient(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<Settings.ISettings>(), homeCache);
		var sessionLog = new CoreListLogger<SiloSessions>();
		var sessions = new SiloSessions(null, null, homeCache, sessionLog) { BudgetFor = _ => budget };
		AuthenticationResult? auth = null;
		try // the review's nit: from the native sign-in on, both sessions end whatever fails
		{
			Assert.False(string.IsNullOrEmpty(pair.RefreshToken));
			Assert.True(pair.ExpiresIn > 0);
			var profiles = await api.ProfilesAsync(pair.AccessToken);
			var profile = profiles.First(x => x.IsPrimary);
			string layerName;
			(auth, layerName) = await SignIn(layer, name, password);
			// B2's review: the layer's user is the native account's profile that "Sign in to Silo too" requires (account/me, the name's
			// profile); booleans only, never a name
			Assert.True(SiloLayerUser.IsAccountOf(layerName, await api.AccountNameAsync(pair.AccessToken)));
			Assert.Equal(profile.Id, SiloLayerUser.ProfileOf(profiles, layerName)?.Id); // the bare name: the account-named or primary profile
			summary["layerUserIsAProfileOfTheAccount"] = true;
			await client.Initialize(Layer, auth);
			var key = HomeCache.FileKey(Layer, client.UserId);
			// kept as about to run out: the first read refreshes it, live
			await sessions.KeepAsync(Layer, client.UserId, SiloKept.From(Native, pair, profile.Id, null, null, DateTimeOffset.UtcNow) with { AccessExpires = DateTimeOffset.UtcNow.AddSeconds(-1) }, "live", remember: true);
			using (var _ = await sessions.GetAsync(key, "/api/v2/catalog?type=video&limit=1"))
			{
			}

			// refreshed (a JWT minted in the same second can come back the same, so the log says it; never an assertion that prints a token)
			Assert.Contains(sessionLog.Entries, e => e.Message == "[silo] the native session was refreshed");
			Assert.Equal(sessions.Peek()!.RefreshToken is { Length: > 0 }, true);
			summary["refreshed"] = true;

			// B1: the index's real reads on the layer, then Silo's catalog whole behind them
			var log = new CoreListLogger<LibraryIndex>();
			using var index = new LibraryIndex(client, homeCache, Path.Combine(folder, "LibraryIndex"), messages, log, TimeProvider.System)
			{
				PeopleWanted = () => false,
				NativeReader = k => sessions.Has(k) ? (path, ct) => sessions.GetAsync(k, path, ct) : null,
				NativeBudget = _ => budget,
			};
			Assert.NotNull(await index.GetAsync());
			await index.Settled;
			var current = index.Current!;
			Assert.NotNull(current.Silo);
			var silo = current.Silo!;
			summary["titles"] = current.Entries.Count;
			summary["tied"] = silo.Facts.Count;
			summary["untied"] = silo.Untied;
			summary["withKeywords"] = silo.Facts.Values.Count(x => x.Keywords is { Length: > 0 });
			summary["keywordsMatchable"] = silo.Facts.Values.Sum(x => x.Keywords?.Length ?? 0);
			summary["keywordsAll"] = silo.Facts.Values.Sum(x => x.KeywordCount);
			summary["withNetworks"] = silo.Facts.Values.Count(x => x.Networks is { Length: > 0 });
			summary["withTmdbRating"] = silo.Facts.Values.Count(x => x.Tmdb is > 0);
			summary["withCritic"] = silo.Facts.Values.Count(x => x.Critic is > 0);
			summary["boxSetsAsked"] = silo.BoxSetAsked.Count;
			summary["boxSetsFound"] = silo.Facts.Values.Count(x => x.BoxSet is not null);
			summary["countriesNamed"] = current.Entries.Count(x => x.Countries.Any(c => c.Length > 2));
			summary["ratedAfter"] = current.Entries.Count(x => x.Rating is > 0);
			summary["requestsThisHour"] = budget.ThisHour;
			summary["log"] = new JsonArray([.. log.Entries.Select(e => (JsonNode)e.Message).Where(x => x!.ToString().Contains("Silo", StringComparison.Ordinal))]);
			Assert.Equal(current.Entries.Count, silo.Facts.Count); // every film and show tied (the QA library is all matched)
			Assert.Equal(0, silo.Untied);
			Assert.True(silo.Facts.Values.Count(x => x.KeywordCount > 0) >= current.Entries.Count - 1);
			Assert.Contains(current.Entries, x => x.Kind == IndexKind.Series && x.Studios.Length > 0);
			Assert.All(current.Entries, x => Assert.True(x.Rating is > 0)); // TMDb's rating fills the layer's missing one
			Assert.All(current.Entries.Where(x => x.Countries.Length > 0), x => Assert.All(x.Countries, c => Assert.True(c.Length > 2, c)));
			Assert.DoesNotContain(log.Entries, e => e.Message.Contains("busy", StringComparison.OrdinalIgnoreCase));
		}
		finally
		{
			await sessions.SignOutAsync();
			summary["nativeSignedOut"] = !sessions.Has(HomeCache.FileKey(Layer, client.UserId));
			await api.LogoutAsync(pair.AccessToken); // the native sign-in, also when nothing kept it (already ended: a quiet 401)
			if (auth?.AccessToken is { Length: > 0 } layerToken)
			{
				await SignOut(layer, layerToken);
			}
			homeCache.Dispose();
			TestFolder.Delete(folder);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			}
		}
	}

	// the result's user is named "live" (nothing here prints a name); the layer's own name for the user comes beside it
	private static async Task<(AuthenticationResult Auth, string LayerName)> SignIn(HttpClient http, string name, string password)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName")
		{
			Content = new StringContent(new JsonObject { ["Username"] = name, ["Pw"] = password }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
		};
		request.Headers.TryAddWithoutValidation("Authorization", Client);
		using var answer = await http.SendAsync(request);
		Assert.True(answer.IsSuccessStatusCode, $"sign-in: HTTP {(int)answer.StatusCode}");
		var json = JsonNode.Parse(await answer.Content.ReadAsStringAsync())!;
		return (new AuthenticationResult
		{
			AccessToken = (string?)json["AccessToken"],
			ServerId = (string?)json["ServerId"],
			User = new UserDto { Id = Guid.Parse((string)json["User"]!["Id"]!), Name = "live" },
		}, (string?)json["User"]!["Name"] ?? "");
	}

	private static async Task SignOut(HttpClient http, string token)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Sessions/Logout");
		request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{token}\"");
		using var _ = await http.SendAsync(request);
	}
}
