using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reactive.Linq;
using FluentFin.Core.Services;
using Jellyfin.Sdk.WebSockets;

namespace FluentFin.Core.Tests;

/// <summary>A fact that runs only when asked for (<c>NIXIE_LIVE_SILO_ART=http://localhost:PORT</c>, the harness's fake server only).</summary>
public sealed class LiveSiloArtFactAttribute : FactAttribute
{
	public LiveSiloArtFactAttribute()
	{
		if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_ART")))
		{
			Skip = "the opt-in live check of Silo's expiring artwork on the harness's fake server (NIXIE_LIVE_SILO_ART=http://localhost:PORT)";
		}
	}
}

/// <summary>
/// Nixie 1.11 (silo, S9), live on the harness's fake server only (tools\ui-harness\fakeserver, <c>--profile silo-native</c>, on loopback;
/// refused unless it answers the fake's own <c>/__harness/silo</c>): Silo's signed artwork made short-lived (<c>native_art_ttl</c>), read
/// through <see cref="SiloArtKeeper"/> with the fake's real signatures and its real 404 for an expired one. A saved page after expiry is
/// drawn from the disk with no request; with the disk gone, each picture is signed again by one read of its item and never asked expired;
/// a link that expires at the server mid-way gets one 404, one read and the picture; no token or Silo header goes with a picture; no
/// Jellyfin-layer request in the run. The fake's own test account (credentials.json) signs in; nothing is printed.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out (OutsideHarnessLaunchTests): it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloArtTests
{
	private sealed class Counting(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		public ConcurrentQueue<(string Path, int Status, bool Token, bool SiloHeader)> Seen { get; } = new();

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var response = await base.SendAsync(request, cancellationToken);
			Seen.Enqueue((request.RequestUri!.AbsolutePath, (int)response.StatusCode, request.Headers.Authorization is not null || request.RequestUri.Query.Contains("token", StringComparison.OrdinalIgnoreCase),
				request.Headers.Any(h => h.Key.StartsWith("X-", StringComparison.OrdinalIgnoreCase))));
			return response;
		}
	}

	private sealed class Store : ISiloArtwork
	{
		public ConcurrentDictionary<Guid, string> Posters { get; } = new();

		public string? Find(Guid owner, string kind, string? tag, int width) => kind == "Primary" ? Posters.GetValueOrDefault(owner) : null;
	}

	private static Guid OwnerOf(string contentId) => new(MD5.HashData(Encoding.UTF8.GetBytes(contentId)));

	// a JSON body with its length (JsonContent's is chunked, and the fake reads Content-Length, as Silo's contract has it)
	private static async Task<HttpResponseMessage> Post(HttpClient http, string path, object body)
	{
		var response = await http.PostAsync(path, new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
		response.EnsureSuccessStatusCode();
		return response;
	}

	[LiveSiloArtFact]
	public async Task ASavedPageAfterExpiry_ShowsItsArt_AndExpiredLinksAreSignedAgainOnce()
	{
		var fake = new Uri(Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_ART")!);
		Assert.True(fake.IsLoopback, "the live check runs on the harness's fake server on this PC only");
		var server = fake.GetLeftPart(UriPartial.Authority);
		using var api = new HttpClient { BaseAddress = new Uri(server), Timeout = TimeSpan.FromSeconds(30) };
		var modes = await api.GetFromJsonAsync<JsonObject>("/__harness/silo"); // the fake's own: a real server has none
		Assert.NotNull(modes?["native_art_ttl"]);
		var ttlBefore = (int)modes!["native_art_ttl"]!;
		const int Ttl = 20;
		await Post(api, "/__harness/silo", new { native_art_ttl = Ttl });
		await Post(api, "/__harness/silo-compat", new { reset = true });
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-siloart-" + Guid.NewGuid().ToString("N"));
		try
		{
			// the fake's test account (never printed); the profile on every read
			var root = Directory.GetParent(AppContext.BaseDirectory);
			while (root is not null && !File.Exists(Path.Combine(root.FullName, "tools", "ui-harness", "fakeserver", "credentials.json")))
			{
				root = root.Parent;
			}

			var account = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root!.FullName, "tools", "ui-harness", "fakeserver", "credentials.json")))!;
			var login = await (await Post(api, "/api/v2/auth/login", new { username = (string)account["username"]!, password = (string)account["password"]! })).Content.ReadFromJsonAsync<JsonObject>();
			api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)login!["access_token"]!);
			api.DefaultRequestHeaders.Add("X-Profile-Id", "prof-main");

			var store = new Store();
			var ids = new ConcurrentDictionary<Guid, string>();
			async Task Read()
			{
				var page = await api.GetFromJsonAsync<JsonObject>("/api/v2/catalog?type=movie&limit=6");
				foreach (var item in page!["items"]!.AsArray())
				{
					var cid = (string)item!["content_id"]!;
					ids[OwnerOf(cid)] = cid;
					store.Posters[OwnerOf(cid)] = (string)item["poster_url"]!;
				}
			}

			var rereads = 0;
			async Task Reread(Guid owner, CancellationToken ct)
			{
				Interlocked.Increment(ref rereads);
				var detail = await api.GetFromJsonAsync<JsonObject>($"/api/v2/catalog/items/{Uri.EscapeDataString(ids[owner])}", ct);
				store.Posters[owner] = (string)detail!["poster_url"]!;
			}

			var user = Guid.NewGuid();
			var homeFolder = Path.Combine(folder, "HomeCache");
			(SiloArtKeeper Keeper, Counting Http) Keeper(HomeCache home, Func<DateTimeOffset> now)
			{
				var counting = new Counting(new SocketsHttpHandler { UseCookies = false });
				return (new SiloArtKeeper(folder, home, new HttpClient(counting), ownsHttp: true, () => store, Reread, () => null, () => (server, user), now,
					new CoreListLogger<SiloArtKeeper>()), counting);
			}

			HomeCache Home() => new(homeFolder, Observable.Never<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);

			// a first run: Home's pictures drawn, kept, and the list saved
			await Read();
			Assert.True(store.Posters.Count >= 3, $"the fake's films ({store.Posters.Count})");
			using (var home = Home())
			{
				var (keeper, http) = Keeper(home, () => DateTimeOffset.UtcNow);
				using var _ = keeper;
				await keeper.ListLoaded();
				foreach (var owner in store.Posters.Keys)
				{
					Assert.NotNull(await keeper.GetBytesAsync(ServerImages.Resolve(server, keeper.Find(store, server, owner, "Primary", null, 302))!));
				}

				await keeper.Save();
				Assert.Equal(store.Posters.Count, http.Seen.Count(x => x.Status == 200));
				Assert.DoesNotContain(http.Seen, x => x.Token || x.SiloHeader);
			}

			// every signature handed out expires (the fake answers 404 for one, as the QA server does)
			Assert.Equal(0, rereads); // nothing read again while the links were good
			var stale = store.Posters.First().Value;
			await Task.Delay(TimeSpan.FromSeconds(Ttl + 4));
			using (var plain = new HttpClient())
			{
				Assert.Equal(HttpStatusCode.NotFound, (await plain.GetAsync(server + stale)).StatusCode);
			}

			// a restart: nothing in the store, the saved page's pictures drawn from the disk with no request
			store.Posters.Clear();
			using (var home = Home())
			{
				var (keeper, http) = Keeper(home, () => DateTimeOffset.UtcNow);
				using var _ = keeper;
				await keeper.ListLoaded();
				foreach (var owner in ids.Keys)
				{
					var saved = keeper.Find(store, server, owner, "Primary", null, 302);
					Assert.NotNull(saved);
					Assert.DoesNotContain("sig=", saved);
					Assert.NotNull(await keeper.GetBytesAsync(ServerImages.Resolve(server, saved)!));
				}

				Assert.Empty(http.Seen);
				Assert.Equal(0, rereads);

				// the disk gone: each picture signed again by one read of its item, never asked expired
				Directory.Delete(Path.Combine(folder, "Pictures"), recursive: true);
				foreach (var owner in ids.Keys)
				{
					Assert.NotNull(await keeper.GetBytesAsync(ServerImages.Resolve(server, keeper.Find(store, server, owner, "Primary", null, 302))!));
				}

				Assert.Equal(ids.Count, rereads);
				Assert.Equal(ids.Count, http.Seen.Count);
				Assert.All(http.Seen, x => Assert.Equal(200, x.Status));
				Assert.DoesNotContain(http.Seen, x => x.Token || x.SiloHeader);
			}

			// mid-way: a link that expires at the server before it is asked (this PC's clock behind the server's): one 404, one read, the picture
			Directory.Delete(Path.Combine(folder, "Pictures"), recursive: true);
			rereads = 0;
			using (var home = Home())
			{
				var (keeper, http) = Keeper(home, () => DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1));
				using var _ = keeper;
				var owner = ids.Keys.First();
				var handed = keeper.Find(store, server, owner, "Primary", null, 302)!;
				await Task.Delay(TimeSpan.FromSeconds(Ttl + 4));
				Assert.NotNull(await keeper.GetBytesAsync(ServerImages.Resolve(server, handed)!));
				Assert.Equal(1, rereads);
				Assert.Equal([404, 200], http.Seen.Select(x => x.Status).ToArray());
			}

			// Silo's own API only
			var compat = await api.GetFromJsonAsync<JsonObject>("/__harness/silo-compat");
			Assert.Equal(0, (int)compat!["layer"]!);
		}
		finally
		{
			using var restore = new HttpClient { BaseAddress = new Uri(server), Timeout = TimeSpan.FromSeconds(10) };
			await Post(restore, "/__harness/silo", new { native_art_ttl = ttlBefore });
			try
			{
				Directory.Delete(folder, recursive: true);
			}
			catch (Exception ex) when (ex is DirectoryNotFoundException or IOException)
			{
			}
		}
	}
}
