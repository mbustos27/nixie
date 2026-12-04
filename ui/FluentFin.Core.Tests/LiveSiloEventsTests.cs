using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S7), live on the local Silo QA server only (native at 127.0.0.1:8290, loopback; never another Silo server), when asked
/// for (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read
/// here and never printed. Through the real API: the native session kept, live updates started on Silo's events socket, then marks made as
/// the same profile through the API (a favourite on and off, a resume position set and cleared, each put back as it was), each seen to
/// arrive as UserDataChanged for the title's Guid (the layer's, <see cref="SiloIds"/>) with Silo's state. <c>NIXIE_LIVE_SILO_LONG=1</c>
/// also waits out a connection's lifetime (about 5 minutes) and checks the socket is dialled again and still delivers. Writes counts only
/// (no title, name, token or ticket) to <c>NIXIE_LIVE_SILO_OUT</c>.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out (OutsideHarnessLaunchTests): it asks a local server
public sealed class LiveSiloEventsTests
{
	private const string Native = "http://127.0.0.1:8290";

	[LiveSiloFact]
	public async Task AMarkMadeThroughTheApi_ArrivesOnTheSocket_AsUserDataChanged_ForItsGuid()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		var (name, password) = ((string)account["username"]!, (string)account["password"]!);
		var longRun = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_LONG") == "1";
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback, native)" };
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-events-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync(name, password);
		var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
		var user = Guid.NewGuid();
		var key = HomeCache.FileKey(Native, user);
		var log = new CoreListLogger<SiloLive>();
		var sessions = new SiloSessions(null, null, null) { BudgetFor = _ => budget };
		await sessions.KeepAsync(Native, user, SiloKept.From(Native, pair, profile.Id, null, null, DateTimeOffset.UtcNow), "live", remember: false);
		var stream = new Subject<IOutboundWebSocketMessage>();
		var messages = new ConcurrentQueue<IOutboundWebSocketMessage>();
		stream.Subscribe(messages.Enqueue);
		var target = new SiloLiveTarget(key, Native, profile.Id, user);
		using var live = new SiloLive(stream, log)
		{
			TargetNow = () => target,
			HostOf = t => new SiloLive.SessionsHost(sessions, t),
			Soon = TimeSpan.FromMilliseconds(100),
			ProgressQuiet = TimeSpan.FromSeconds(1),
		};
		IReadOnlyList<UserItemDataDto> Changes() => [.. messages.OfType<UserDataChangedMessage>().SelectMany(x => x.Data?.UserDataList ?? [])];
		string? film = null;
		bool? wasFavorite = null, positionSet = false;
		try
		{
			// a film with no resume position and not watched: its marks are put back as they were
			using (var page = await sessions.GetAsync(key, "/api/v2/catalog?type=movie&limit=20"))
			{
				foreach (var item in page.RootElement.GetProperty("items").EnumerateArray())
				{
					if (item.TryGetProperty("user_state", out var state) && state.GetProperty("played").GetBoolean() is false && !item.TryGetProperty("position_seconds", out _))
					{
						film = item.GetProperty("content_id").GetString();
						wasFavorite = state.GetProperty("is_favorite").GetBoolean();
						break;
					}
				}
			}

			Assert.NotNull(film);
			var guid = SiloIds.Compat(SiloIdKind.Item, film);
			var path = Uri.EscapeDataString(film);

			live.Reconcile();
			await SiloLiveTests.Until(() => live.Socket is { Handshakes: 1 }, "the socket", 15_000);
			await Task.Delay(1000); // its hello and subscription
			Assert.True(live.Running);

			// a favourite on, then put back
			await sessions.WriteAsync(key, wasFavorite == true ? HttpMethod.Delete : HttpMethod.Put, "/api/v2/favorites/" + path);
			await SiloLiveTests.Until(() => Changes().Any(x => x.ItemId == guid && x.IsFavorite == !wasFavorite), "the favourite's frame", 15_000);
			await sessions.WriteAsync(key, wasFavorite == true ? HttpMethod.Put : HttpMethod.Delete, "/api/v2/favorites/" + path);
			await SiloLiveTests.Until(() => Changes().Count(x => x.ItemId == guid) >= 2 && Changes().Last(x => x.ItemId == guid).IsFavorite == wasFavorite, "the favourite put back", 15_000);
			summary["favouriteFrames"] = Changes().Count(x => x.ItemId == guid);

			// a resume position (as another app's offline sync writes it), then cleared: progress frames carry no position, so it's read
			positionSet = true;
			await PostAsync(http, pair.AccessToken, profile.Id, "/api/v2/sync/progress",
				new { items = new[] { new { media_item_id = film, position_ms = 1_620_000L, duration_ms = 5_400_000L } } });
			await SiloLiveTests.Until(() => Changes().Any(x => x.ItemId == guid && x.PlaybackPositionTicks == 1620L * TimeSpan.TicksPerSecond), "the progress frame, read", 15_000);
			await sessions.WriteAsync(key, HttpMethod.Delete, $"/api/v2/progress/{path}/position");
			positionSet = false;
			await SiloLiveTests.Until(() => Changes().Last(x => x.ItemId == guid).PlaybackPositionTicks == 0, "the cleared position, read", 15_000);
			summary["changes"] = Changes().Count;
			summary["handshakes"] = live.Socket!.Handshakes;

			if (longRun)
			{
				// past the connection's lifetime (the QA server's is 300 s): dialled again, and still delivering
				await SiloLiveTests.Until(() => live.Socket!.Handshakes >= 2, "the socket dialled again after its lifetime", 400_000);
				await Task.Delay(1000);
				var before = Changes().Count;
				await sessions.WriteAsync(key, wasFavorite == true ? HttpMethod.Delete : HttpMethod.Put, "/api/v2/favorites/" + path);
				await sessions.WriteAsync(key, wasFavorite == true ? HttpMethod.Put : HttpMethod.Delete, "/api/v2/favorites/" + path);
				await SiloLiveTests.Until(() => Changes().Count >= before + 1, "a frame on the new connection", 15_000);
				summary["handshakesAfterLifetime"] = live.Socket!.Handshakes;
			}

			Assert.DoesNotContain(log.Entries, x => x.Message.Contains(pair.AccessToken, StringComparison.Ordinal)
				|| pair.RefreshToken is { Length: > 0 } r && x.Message.Contains(r, StringComparison.Ordinal));
			summary["quietReloads"] = messages.OfType<UserDataChangedMessage>().Count(x => x.Data?.UserDataList is { Count: 0 });
		}
		finally
		{
			if (film is not null && positionSet == true)
			{
				try
				{
					await sessions.WriteAsync(key, HttpMethod.Delete, $"/api/v2/progress/{Uri.EscapeDataString(film)}/position");
				}
				catch (SiloException)
				{
				}
			}

			live.Dispose();
			await sessions.SignOutAsync();
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
		}
	}

	// a write the session helpers don't make (offline progress sync), straight to the QA server; the token is never printed
	private static async Task PostAsync(HttpClient http, string token, string profileId, string path, object body)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, Native + path)
		{
			Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		request.Headers.TryAddWithoutValidation("X-Profile-Id", profileId);
		request.Headers.TryAddWithoutValidation("X-Silo-Device-Id", InstallDeviceId.Current);
		using var response = await http.SendAsync(request);
		Assert.True(response.IsSuccessStatusCode, $"sync/progress: {(int)response.StatusCode}");
	}
}
