using System.Reactive.Subjects;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B2), live on the local Silo QA server only (F:\Dev\silo-qa: Silo's own API at 127.0.0.1:8290, its Jellyfin layer at
/// 127.0.0.1:8296, loopback only; never another Silo server), opt-in (<c>NIXIE_LIVE_SILO=1</c>). Its account file is read here and never
/// printed. Mechanics only (9 titles, few plays, so the recommendations may be thin): the index's real reads, the native whole read, then
/// Silo's recommendations through the real API (the For you rows, each played title's because-watched and similar, the Not interested
/// capability and marks), tied to the index's titles; a Not interested mark made and cleared on a film through the kept session (the QA
/// library left as it was); nothing busy; both sessions signed out. Counts only to <c>NIXIE_LIVE_SILO_OUT</c> (no title, name or token).
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out (OutsideHarnessLaunchTests): it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloRecsTests
{
	private const string Native = "http://127.0.0.1:8290";
	private const string Layer = "http://127.0.0.1:8296";
	private const string Client = "MediaBrowser Client=\"Nixie live check\", Device=\"live\", DeviceId=\"nixie-live-silo-110-recs\", Version=\"1.10.0\"";

	[LiveSiloFact]
	public async Task SilosRecommendations_AndNotInterested_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		var (name, password) = ((string)account["username"]!, (string)account["password"]!);
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback)" };
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-silo-recs-" + Guid.NewGuid().ToString("N"));
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-recs-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync(name, password);
		using var layer = new HttpClient { BaseAddress = new Uri(Layer), Timeout = TimeSpan.FromMinutes(2) };
		var messages = new Subject<IOutboundWebSocketMessage>();
		var homeCache = new HomeCache(Path.Combine(folder, "HomeCache"), messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var client = new JellyfinClient(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<Settings.ISettings>(), homeCache);
		var sessions = new SiloSessions(null, null, homeCache, new CoreListLogger<SiloSessions>()) { BudgetFor = _ => budget };
		AuthenticationResult? auth = null;
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
			auth = await SignIn(layer, name, password);
			await client.Initialize(Layer, auth);
			var key = HomeCache.FileKey(Layer, client.UserId);
			await sessions.KeepAsync(Layer, client.UserId, SiloKept.From(Native, pair, profile.Id, null, null, DateTimeOffset.UtcNow) with { PrimaryName = profile.Name }, "live", remember: false); // as the sign-in keeps the primary (1.11 base)

			var log = new CoreListLogger<LibraryIndex>();
			using var index = new LibraryIndex(client, homeCache, Path.Combine(folder, "LibraryIndex"), messages, log, TimeProvider.System)
			{
				PeopleWanted = () => false,
				RecsWanted = () => true,
				RecsProfile = k => sessions.ActsAs(k, auth?.User?.Name), // the review's Major 3: the layer's user is the native session's profile
				NativeReader = k => sessions.Has(k) ? (path, ct) => sessions.GetAsync(k, path, ct) : null,
				NativeBudget = _ => budget,
			};
			Assert.NotNull(await index.GetAsync());
			await index.Settled;
			var current = index.Current!;
			var recs = current.Silo?.Recs;
			Assert.NotNull(recs); // read behind the native catalog
			summary["titles"] = current.Entries.Count;
			summary["played"] = SiloRecsRead.AnchorsOf(current, current.Silo, DateTimeOffset.UtcNow).Count;
			summary["recsRead"] = recs!.ReadAt != default;
			summary["forYouRows"] = recs.Rows.Count;
			summary["forYouTitlesTied"] = recs.Rows.Sum(x => x.Titles.Length);
			summary["anchorsAsked"] = recs.Likes.Count;
			summary["becauseTied"] = recs.Likes.Values.Sum(x => x.Because.Length);
			summary["similarTied"] = recs.Likes.Values.Sum(x => x.Similar.Length);
			summary["mayMarkNotInterested"] = recs.MayMarkNotInterested;
			summary["notInterested"] = recs.NotInterested.Count;
			var context = BuildContext.For(current, DateTimeOffset.UtcNow);
			summary["clustersMade"] = new TasteClusterBuilder().Build(context).Count();
			summary["moreLikeMade"] = new FluentFin.Core.SmartCollections.Anchors.MoreLikeBuilder().Build(context).Count();
			summary["log"] = new JsonArray([.. log.Entries.Select(e => (JsonNode)e.Message).Where(x => x!.ToString().Contains("recommendations", StringComparison.Ordinal))]);
			Assert.True(recs.ReadAt != default, "the recommendations read finished");
			Assert.All(recs.Rows.SelectMany(x => x.Titles), id => Assert.Contains(current.Entries, e => e.Id == id)); // tied to the index's titles
			Assert.DoesNotContain(log.Entries, e => e.Message.Contains("busy", StringComparison.OrdinalIgnoreCase) || e.Message.Contains(" 429", StringComparison.Ordinal));

			// Not interested, marked and cleared on a film through the kept session (the QA library left as it was)
			if (recs.MayMarkNotInterested == true)
			{
				var menu = new SiloNotInterested(sessions, index) { JellyfinUserName = () => auth?.User?.Name };
				summary["actsAsTheJellyfinUser"] = sessions.ActsAs(key, auth?.User?.Name);
				var film = current.Entries.First(x => x.Kind == IndexKind.Movie && current.Silo!.Facts.ContainsKey(x.Id) && !recs.NotInterested.Contains(x.Id));
				var contentId = current.Silo!.Facts[film.Id].ContentId;
				var item = new BaseItemDto { Id = film.Id, Name = film.Name, Type = BaseItemDto_Type.Movie };
				Assert.False(menu.StateOf(film.Id, BaseItemDto_Type.Movie));
				Assert.True(await menu.SetAsync(item, notInterested: true));
				Assert.True(menu.StateOf(film.Id, BaseItemDto_Type.Movie));
				using (var marked = await sessions.GetAsync(key, $"/api/v2/not-interested/{Uri.EscapeDataString(contentId)}"))
				{
					summary["markSeenOnSilo"] = marked.RootElement.TryGetProperty("item_id", out _);
				}

				Assert.True(await menu.SetAsync(item, notInterested: false));
				Assert.False(menu.StateOf(film.Id, BaseItemDto_Type.Movie));
				var cleared = await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(key, $"/api/v2/not-interested/{Uri.EscapeDataString(contentId)}"));
				summary["clearedOnSilo"] = cleared.Status == 404;
				Assert.Equal(404, cleared.Status);
			}

			summary["requestsThisHour"] = budget.ThisHour;
		}
		finally
		{
			await sessions.SignOutAsync();
			await api.LogoutAsync(pair.AccessToken);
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
			User = new UserDto { Id = Guid.Parse((string)json["User"]!["Id"]!), Name = (string?)json["User"]!["Name"] }, // the layer's own name for the profile (never printed)
		};
	}

	private static async Task SignOut(HttpClient http, string token)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, "/Sessions/Logout");
		request.Headers.TryAddWithoutValidation("Authorization", $"{Client}, Token=\"{token}\"");
		using var _ = await http.SendAsync(request);
	}
}
