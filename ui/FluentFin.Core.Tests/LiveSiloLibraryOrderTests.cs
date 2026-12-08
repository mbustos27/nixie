using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the review's Major: a kept sort on a big library opened on a grid that shuffled for a minute), live on the local Silo QA
/// server's native API only (127.0.0.1:8290, loopback; never another Silo), asked for with <c>NIXIE_LIVE_SILO=1</c>, as
/// <see cref="LiveSiloCatalogTests"/> (its account file read here and never printed). Reads only: for each library and each Sort menu key
/// the library page asks Silo to sort by, both ways, the first two pages through the library page's own reader: Silo takes the term (no
/// refusal), and the pages come in the order the library shows (its key compared as the grid compares it, missing values included), so a
/// later page never lands above the first screen. Writes counts only (no title, name, URL or token) to <c>NIXIE_LIVE_SILO_OUT</c>.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloLibraryOrderTests
{
	private static string Native =>
		Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_NATIVE") is { Length: > 0 } other && Uri.TryCreate(other, UriKind.Absolute, out var uri) && uri.IsLoopback
			? other.TrimEnd('/')
			: "http://127.0.0.1:8290";

	[LiveSiloFact]
	public async Task EverySortTheLibraryAsksSilo_IsTaken_AndItsPagesComeInTheOrderTheLibraryShows()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var json = JsonNode.Parse((await File.ReadAllTextAsync(file)).TrimStart('\uFEFF'))!;
		var account = json["user"] ?? json;
		var summary = new JsonObject { ["server"] = Native.EndsWith(":8290", StringComparison.Ordinal) ? "local Silo QA, native (loopback)" : "another loopback Silo (the fake server)" };
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-siloorder-" + Guid.NewGuid().ToString("N"));
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-order-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var log = new CoreListLogger<SiloClient>();
		var client = new SiloClient(log);
		var problems = new List<string>();
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary);
			Task<JsonDocument> Read(string path, CancellationToken ct) => api.GetAsync(path, pair.AccessToken, profile.Id, null, ct);
			client.BeginCatalog(Read, budget, new SiloIds(folder, "qa-server-live"), usePictures: false);
			var views = await client.GetUserViewsOrNull();
			Assert.NotNull(views);
			foreach (var library in views.Where(x => x.CollectionType is BaseItemDto_CollectionType.Movies or BaseItemDto_CollectionType.Tvshows))
			{
				var kind = library.CollectionType == BaseItemDto_CollectionType.Movies ? "films" : "shows";
				foreach (var key in LibraryBrowse.SortKeys.Where(client.SortsLibraryBy).Where(x => x != ItemSortBy.Name))
				{
					foreach (var order in new[] { SortOrder.Descending, SortOrder.Ascending })
					{
						var asked = new LibraryOrder(key, order);
						var reader = new LibraryPageReader(client, library) { Order = asked };
						var first = await reader.ReadFirstAsync();
						var titles = new List<BaseItemDto>(first ?? []);
						if (first is not null && await reader.ReadNextAsync() is { } second)
						{
							titles.AddRange(second);
						}

						var where = $"{kind} {asked}";
						summary[where] = titles.Count;
						if (first is null)
						{
							problems.Add($"{where}: the first page failed");
							continue;
						}

						if (!client.SortsLibraryBy(key))
						{
							problems.Add($"{where}: Silo refused the term");
							continue;
						}

						var compare = LibraryViewModel.KeyComparer(key, order)!;
						var cards = titles.Select(BaseItemViewModel.FromDto).ToList();
						var at = Enumerable.Range(1, Math.Max(0, cards.Count - 1)).FirstOrDefault(i => compare.Compare(cards[i - 1], cards[i]) > 0);
						if (at > 0)
						{
							// (no title: where, and whether either side has the value)
							problems.Add($"{where}: out of order at {at} of {cards.Count} (values present: {Present(key, titles[at - 1])}, {Present(key, titles[at])})");
						}
					}
				}

				// for the record, not asserted: the terms Silo takes for keys a title can lack (the library sorts those itself today), and
				// where its pages put the titles that lack the value (first, last, between, or none lacks it), each way
				var map = client.CatalogMap!;
				var native = Uri.EscapeDataString(map.Ids.ToNative(library.Id!.Value, SiloIdKind.Library)!);
				var type = library.CollectionType == BaseItemDto_CollectionType.Movies ? "movie" : "series";
				foreach (var key in new[] { ItemSortBy.PremiereDate, ItemSortBy.Runtime, ItemSortBy.CommunityRating, ItemSortBy.CriticRating })
				{
					foreach (var descending in new[] { true, false })
					{
						var term = SiloSorts.Term(key, descending)!;
						try
						{
							var pager = new SiloPager(Read, $"/api/v2/catalog?library_id={native}&type={type}&sort={Uri.EscapeDataString(term)}&image_size=medium", SiloPager.BulkPage);
							var range = await pager.ReadAsync(0, 2 * SiloPager.BulkPage, withTotal: true, x => SiloCatalogMap.Card(x, map, library.Id!.Value), CancellationToken.None);
							var lacking = range.Items.Select((x, i) => (Present(key, x), i)).Where(x => !x.Item1).Select(x => x.i).ToList();
							summary[$"{kind} {term} (missing)"] = lacking.Count == 0 ? $"none of {range.Items.Count}"
								: lacking[0] == 0 && lacking[^1] == lacking.Count - 1 ? $"first ({lacking.Count} of {range.Items.Count})"
								: lacking[^1] == range.Items.Count - 1 && lacking[0] == range.Items.Count - lacking.Count ? $"last ({lacking.Count} of {range.Items.Count})"
								: $"between ({lacking.Count} of {range.Items.Count})";
						}
						catch (SiloException ex)
						{
							summary[$"{kind} {term} (missing)"] = $"refused {ex.Status} {ex.Code}";
						}
					}
				}
			}

			summary["requestsThisHour"] = budget.ThisHour;
			summary["problems"] = new JsonArray([.. problems.Select(x => (JsonNode)x)]);
			Assert.Empty(problems);
		}
		finally
		{
			client.EndCatalog();
			await api.LogoutAsync(pair.AccessToken);
			TestFolder.Delete(folder);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
		}
	}

	private static bool Present(ItemSortBy key, BaseItemDto item) => key switch
	{
		ItemSortBy.DateCreated => item.DateCreated is not null,
		ItemSortBy.PremiereDate => item.PremiereDate is not null,
		ItemSortBy.CommunityRating => item.CommunityRating is not null,
		ItemSortBy.CriticRating => item.CriticRating is not null,
		ItemSortBy.Runtime => item.RunTimeTicks is not null,
		_ => true,
	};
}
