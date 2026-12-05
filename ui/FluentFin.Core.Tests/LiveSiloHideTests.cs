using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B8), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read here
/// and never printed. As qa-user's primary profile, through SiloClient's dismissals on the real API: an episode's show hidden from Home (from
/// each row that has an episode's card) and shown again with the Undo's DELETE, each read back through Home's rows. With no episode up next,
/// one is made (a show not started gets its first episode marked watched) and unmarked at the end. 1.12: hidden again and shown again the
/// way the show's page does it long after the notice (<see cref="HiddenShows.ShowAgainAsync"/>, its note read by a new instance, as after a
/// restart): the hide's own DELETE, the show back, the note forgotten. Nothing is sent when the profile has a
/// watch service connected that takes dropped shows: a hide would reach that outside service.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(CollectionNamesSerial.Name)]
public sealed class LiveSiloHideTests
{
	private const string Native = "http://127.0.0.1:8290";

	private sealed class LiveSession(SiloApi api, string token, string profile, SiloBudget budget, SiloCatalogContext map) : ISiloHomeSession
	{
		public List<string> Writes { get; } = [];

		public SiloBudget Budget => budget;

		public async Task<JsonDocument> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
		{
			if (method != HttpMethod.Get)
			{
				Writes.Add($"{method.Method} {pathAndQuery}");
			}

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
	public async Task HideShow_ThenUndo_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-hide-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var hidden = new List<(BaseItemDto Card, HomeSurface Surface)>();
		BaseItemDto? marked = null;
		SiloClient? client = null;
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary).Id;
			Assert.Empty(await DroppedShowServices(api, pair.AccessToken, profile)); // else a hide reaches an outside service: nothing is sent

			var ids = Path.Combine(Path.GetTempPath(), "nixie-live-b8-" + Guid.NewGuid().ToString("N"));
			var live = new LiveSession(api, pair.AccessToken, profile, budget, new SiloCatalogContext(new SiloIds(ids, "qa-server"), new SiloArtwork()));
			client = new SiloClient(new CoreListLogger<SiloClient>()) { HomeSessionForTests = live };

			// Next up with no episode's card on the QA server: one is made (a show not started gets its first episode marked watched, so Silo
			// lists the second up next), and unmarked at the end
			var start = await Rows(client);
			if (!start.NextUp.Any(x => x.Type == BaseItemDto_Type.Episode && x.SeriesId is not null))
			{
				var going = start.Continue.Select(x => x.SeriesId).OfType<Guid>().ToHashSet();
				using var shows = await api.GetAsync("/api/v2/catalog?type=series&limit=20&skip_total=true&image_size=small", pair.AccessToken, profile, null);
				foreach (var series in shows.RootElement.GetProperty("items").EnumerateArray())
				{
					var id = SiloIds.Compat(SiloIdKind.Item, series.GetProperty("content_id").GetString()!);
					if (going.Contains(id) || (await client.GetNextUp(new BaseItemDto { Id = id, Type = BaseItemDto_Type.Series }))?.Items?.FirstOrDefault() is not { } first
						|| first.UserData?.Played == true || (first.UserData?.PlaybackPositionTicks ?? 0) > 0)
					{
						continue;
					}

					Assert.NotNull(await client.SetPlayed(first, true));
					marked = first;
					if ((await Rows(client)).NextUp.Any(x => x.SeriesId == id))
					{
						break;
					}

					await client.SetPlayed(first, false); // a show of one episode: nothing up next
					marked = null;
				}
			}

			var tried = new List<string>();
			foreach (var surface in new[] { HomeSurface.NextUp, HomeSurface.ContinueWatching })
			{
				var rows = await Rows(client);
				if ((surface == HomeSurface.NextUp ? rows.NextUp : rows.Continue).FirstOrDefault(x => x.Type == BaseItemDto_Type.Episode && x.SeriesId is not null) is not { } card)
				{
					continue; // no episode's card on this row on the QA server now
				}

				tried.Add(SiloClient.Surface(surface));
				var show = card.SeriesId!.Value;

				// the hide: every card of the show leaves both rows
				Assert.True(await client.DismissAsync(card, surface));
				hidden.Add((card, surface));
				var after = await Rows(client);
				Assert.DoesNotContain(after.Continue.Concat(after.NextUp), x => x.SeriesId == show);

				// the Undo: the show is back, the card where it was listed
				Assert.True(await client.UndismissAsync(card, surface));
				hidden.Remove((card, surface));
				var back = await Rows(client);
				Assert.Contains((surface == HomeSurface.NextUp ? back.NextUp : back.Continue), x => x.Id == card.Id);

				var native = SiloClient.Surface(surface);
				Assert.Equal([$"PUT /api/v2/home/dismissals/{native}/{live.NativeId(card.Id!.Value, SiloIdKind.Item)}", $"DELETE /api/v2/home/dismissals/{native}/{live.NativeId(card.Id!.Value, SiloIdKind.Item)}"],
					live.Writes.TakeLast(2));
			}

			Assert.True(tried.Count > 0, "the QA server has no episode's card in Continue watching or Next up");

			// 1.12 (the 1.12 bug hunt, BH-112-M2 (b)): hidden again, the notice long gone (a new HiddenShows: Nixie started again), and shown
			// again from the show's page: the hide's own DELETE, the show back, the note forgotten
			var again = await Rows(client);
			var (lastCard, lastSurface) = again.NextUp.FirstOrDefault(x => x.Type == BaseItemDto_Type.Episode && x.SeriesId is not null) is { } up
				? (up, HomeSurface.NextUp)
				: (again.Continue.First(x => x.Type == BaseItemDto_Type.Episode && x.SeriesId is not null), HomeSurface.ContinueWatching);
			var lastShow = lastCard.SeriesId!.Value;
			var notes = Path.Combine(Path.GetTempPath(), "nixie-live-hidden-shows-" + Guid.NewGuid().ToString("N"));
			try
			{
				Assert.True(await client.DismissAsync(lastCard, lastSurface));
				hidden.Add((lastCard, lastSurface));
				new HiddenShows(notes, client, null).Hid(client.BaseUrl ?? "", client.UserId, lastShow, lastCard.Id!.Value, lastSurface, lastCard.SeriesName ?? "the show");
				var gone = await Rows(client);
				Assert.DoesNotContain(gone.Continue.Concat(gone.NextUp), x => x.SeriesId == lastShow);

				var restarted = new HiddenShows(notes, client, null);
				var showDto = new BaseItemDto { Id = lastShow, Type = BaseItemDto_Type.Series, Name = lastCard.SeriesName };
				Assert.True(restarted.Offers(showDto));
				Assert.True(await restarted.ShowAgainAsync(showDto));
				hidden.Remove((lastCard, lastSurface));
				Assert.False(restarted.Offers(showDto));
				var shownAgain = await Rows(client);
				Assert.Contains(lastSurface == HomeSurface.NextUp ? shownAgain.NextUp : shownAgain.Continue, x => x.SeriesId == lastShow);
				var nativeSurface = SiloClient.Surface(lastSurface);
				var nativeId = live.NativeId(lastCard.Id!.Value, SiloIdKind.Item);
				Assert.Equal([$"PUT /api/v2/home/dismissals/{nativeSurface}/{nativeId}", $"DELETE /api/v2/home/dismissals/{nativeSurface}/{nativeId}"], live.Writes.TakeLast(2));
				tried.Add("show-again:" + nativeSurface);
			}
			finally
			{
				try
				{
					Directory.Delete(notes, recursive: true);
				}
				catch (DirectoryNotFoundException)
				{
				}
			}

			// the episode marked to make a Next up card, unmarked: the QA profile's marks as they were
			var madeUpNext = marked is not null;
			if (marked is { SeriesId: var markedShow })
			{
				Assert.NotNull(await client.SetPlayed(marked, false));
				marked = null;
				Assert.DoesNotContain((await Rows(client)).NextUp, x => x.SeriesId == markedShow); // not started again: nothing of it up next
			}

			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } outFile)
			{
				await File.WriteAllTextAsync(outFile, new JsonObject
				{
					["server"] = "local Silo QA (loopback)", ["rows"] = string.Join(",", tried), ["madeUpNext"] = madeUpNext, ["writes"] = string.Join(" | ", live.Writes),
				}.ToJsonString());
			}
		}
		finally
		{
			// a hide left by a failed step is undone, so the QA profile's Home is as it was
			foreach (var (card, surface) in hidden)
			{
				await client!.UndismissAsync(card, surface);
			}

			if (marked is not null)
			{
				await client!.SetPlayed(marked, false); // the episode marked to make a Next up card, unmarked
			}

			await api.LogoutAsync(pair.AccessToken);
		}
	}

	private static async Task<(List<BaseItemDto> Continue, List<BaseItemDto> NextUp)> Rows(SiloClient client)
	{
		var continuing = await client.GetContinueWatching();
		var nextUp = await client.GetNextUp();
		Assert.NotNull(continuing);
		Assert.NotNull(nextUp);
		return ([.. continuing.Items!], [.. nextUp.Items!]);
	}

	// the profile's watch services that take dropped shows and are connected (their names only): a hide would be sent on to them
	private static async Task<List<string>> DroppedShowServices(SiloApi api, string token, string profile)
	{
		var connected = new List<string>();
		using var list = await api.GetAsync("/api/v2/watch-providers", token, profile, null);
		foreach (var provider in list.RootElement.GetProperty("items").EnumerateArray())
		{
			var key = provider.GetProperty("key").GetString()!;
			if (!(provider.TryGetProperty("capabilities", out var can) && can.TryGetProperty("sync_dropped", out var dropped) && dropped.ValueKind == JsonValueKind.True))
			{
				continue;
			}

			try
			{
				using var connection = await api.GetAsync($"/api/v2/watch-providers/{Uri.EscapeDataString(key)}/connection", token, profile, null);
				if (connection.RootElement.TryGetProperty("connected", out var on) && on.ValueKind == JsonValueKind.True)
				{
					connected.Add(key);
				}
			}
			catch (SiloException ex) when (ex.Status == 404)
			{
				// not connected
			}
		}

		return connected;
	}
}
