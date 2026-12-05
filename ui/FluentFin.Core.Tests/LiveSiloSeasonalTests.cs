using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B7), live on the local Silo QA server only (Silo's own API at 127.0.0.1:8290, loopback; never another Silo
/// server), opt-in (<c>NIXIE_LIVE_SILO=1</c>). Its account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>) is read here and never printed.
/// Mechanics: the index's titles read natively (S2's catalog session), then one seasonal picks read as the index makes it (the holidays,
/// the profile's Home rows, the Seasonal Picks row's cards), tied to those titles, and the seasonal rows built from it. The QA library is
/// 7 public-domain films and 2 shows, so its row may have no cards in a holiday (December: none of its films is on Silo's Christmas
/// lists). So, only when the profile has no Home override of its own, the test saves one that puts Halloween in season today (Silo's
/// <c>theme_dates</c>), reads again (Night of the Living Dead's kind is on the list), and removes it (the one write; the QA server is left
/// as it was). Counts only to <c>NIXIE_LIVE_SILO_OUT</c> (no title, name, id or token).
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out (OutsideHarnessLaunchTests): it asks a local server
public sealed class LiveSiloSeasonalTests
{
	private const string Native = "http://127.0.0.1:8290";

	[LiveSiloFact]
	public async Task SilosSeasonalPicks_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-seasonal-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync((string)account["username"]!, (string)account["password"]!);
		var folder = Path.Combine(Path.GetTempPath(), "nixie-b7-live-" + Guid.NewGuid().ToString("N"));
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback, native)" };
		var overridden = false;
		string? profileId = null;
		try
		{
			var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary || !x.HasPin);
			profileId = profile.Id;
			Task<JsonDocument> Get(string path, CancellationToken cancellationToken) => api.GetAsync(path, pair.AccessToken, profile.Id, null, cancellationToken);

			// the index's titles, read as a native sign-in reads them
			var client = new SiloClient();
			client.SignedInForTests(Native, Guid.NewGuid());
			client.BeginCatalog(Get, budget, new SiloIds(folder, "live"), usePictures: false);
			var libraries = (await client.GetUserViewsOrNull())!.Where(x => x.Id is not null && JellyfinClient.IndexKinds(x) is not null).ToList();
			var pages = new IndexPages(libraries, client.GetLibraryIndexPage, "titles");
			Assert.True(await pages.ReadAsync(CancellationToken.None));
			var entries = pages.Items().Select(x => IndexEntry.From(x.Item, libraries[x.Libraries[0]].Id!.Value)).OfType<IndexEntry>().ToList();
			var now = DateTimeOffset.Now;
			var index = new IndexSnapshot([], entries, new Dictionary<Guid, SeriesPlays>(), false, now);
			summary["titles"] = entries.Count;
			summary["titlesWithTmdb"] = entries.Count(x => x.Tmdb is not null);

			// Silo's holidays (Nixie's three among them) and the profile's Seasonal Picks rows, as the read sees them
			using (var themes = await Get("/api/v2/sections/seasonal-themes", CancellationToken.None))
			{
				var titles = SiloSeasonalRead.TitlesOf(themes.RootElement);
				summary["holidaysOffered"] = themes.RootElement.GetProperty("themes").GetArrayLength();
				summary["nixiesHolidaysOffered"] = titles.Values.Distinct().Count();
				Assert.Equal(SiloSeasonalRead.Holidays.Order(), titles.Values.Distinct().Order()); // Silo's built-in catalog has all three
			}

			using (var settings = await Get("/api/v2/profile/sections/settings", CancellationToken.None))
			{
				summary["seasonalRows"] = SiloSeasonalRead.SeasonalRows(settings.RootElement).Count;
			}

			// the read itself, as the index makes it
			var read = new SiloSeasonalRead(Get, budget, TimeProvider.System, new CoreListLogger<LibraryIndex>());
			var (seasonal, complete, why) = await read.ReadAsync(index, CancellationToken.None);
			Assert.True(complete, why);
			summary["readComplete"] = complete;
			summary["readRequests"] = read.Requests;
			summary["holidaysWithPicks"] = new JsonArray([.. seasonal.Holidays.Keys.Order().Select(x => (JsonNode)x)]);
			summary["picksTied"] = seasonal.Holidays.Values.Sum(x => x.Titles.Length);
			Assert.All(seasonal.Holidays.Values.SelectMany(x => x.Titles), id => Assert.Contains(entries, e => e.Id == id)); // tied to the index's titles
			Assert.Equal(2 + (int)summary["seasonalRows"]!, read.Requests); // the holidays, the rows, each row's cards: once each

			// the rows, from it: Nixie's windows and order (none when the QA library has no picks and no tags)
			var rows = new SeasonalBuilder().Build(BuildContext.For(index with { Silo = SiloIndex.Empty with { Seasonal = seasonal } }, now)).ToList();
			summary["seasonalRowsMade"] = rows.Count;
			summary["openToday"] = SiloSeasonalRead.AnyOpen(now);

			// a holiday with titles in the QA library: the profile's own override of its Seasonal Picks row puts Halloween in season today
			// (Silo's own theme_dates), only when the profile has no override of its own; removed again below, so the QA server is left as
			// it was. Silo downloads the holiday's list when the row is saved: its cards come within seconds
			using (var own = await Get("/api/v2/profile/sections?scope=home", CancellationToken.None))
			{
				summary["profileHadOverrides"] = own.RootElement.GetProperty("items").GetArrayLength() > 0;
			}

			if (summary["profileHadOverrides"]!.GetValue<bool>() is false && (int)summary["seasonalRows"]! > 0)
			{
				string rowId;
				using (var settings = await Get("/api/v2/profile/sections/settings", CancellationToken.None))
				{
					rowId = SiloSeasonalRead.SeasonalRows(settings.RootElement)[0].Id;
				}

				var dates = new Dictionary<string, object> { ["halloween"] = new { start = now.AddDays(-1).ToString("MM-dd", System.Globalization.CultureInfo.InvariantCulture), end = now.AddDays(1).ToString("MM-dd", System.Globalization.CultureInfo.InvariantCulture) } };
				var body = new { overrides = new[] { new { id = Guid.NewGuid().ToString(), section_id = rowId, config = new { enabled_themes = new[] { "halloween" }, theme_dates = dates } } } };
				overridden = true; // first: a PUT whose answer is lost is undone too (none was there before)
				using (await api.PutAsync("/api/v2/profile/sections?scope=home", body, pair.AccessToken, profile.Id, null)) { }
				var waited = System.Diagnostics.Stopwatch.StartNew();
				while (waited.Elapsed < TimeSpan.FromSeconds(60))
				{
					using var row = await Get($"/api/v2/home/sections/{Uri.EscapeDataString(rowId)}/items?image_size=small", CancellationToken.None);
					if (row.RootElement.GetProperty("items").GetArrayLength() > 0)
					{
						break;
					}

					await Task.Delay(TimeSpan.FromSeconds(3));
				}

				summary["listCameInSeconds"] = Math.Round(waited.Elapsed.TotalSeconds);
				var again = new SiloSeasonalRead(Get, budget, TimeProvider.System, null);
				var (halloween, done, whyNot) = await again.ReadAsync(index with { Silo = SiloIndex.Empty with { Seasonal = seasonal } }, CancellationToken.None);
				Assert.True(done, whyNot);
				var picks = Assert.Contains("halloween", halloween.Holidays);
				summary["halloweenPicksTied"] = picks.Titles.Length;
				Assert.NotEmpty(picks.Titles); // the QA library's public-domain horror is on Silo's Halloween list
				Assert.All(picks.Titles, id => Assert.Contains(entries, e => e.Id == id));

				// in Nixie's Halloween window, its row has them: Nixie's window, whatever Silo's dates said
				var october = new DateTimeOffset(now.Year, 10, 15, 12, 0, 0, now.Offset);
				var made = new SeasonalBuilder().Build(BuildContext.For(index with { Silo = SiloIndex.Empty with { Seasonal = halloween } }, october)).ToList();
				summary["halloweenRowsMade"] = made.Count;
				if (made.Count > 0)
				{
					Assert.All(picks.Titles, id => Assert.Contains(id, made[0].ItemIds));
					summary["halloweenRowTitles"] = made[0].ItemIds.Count;
				}
			}

			summary["budgetThisHour"] = budget.ThisHour;
		}
		finally
		{
			if (overridden)
			{
				await api.WriteAsync(HttpMethod.Delete, "/api/v2/profile/sections?scope=home", pair.AccessToken, profileId, null); // the profile's overrides as they were: none
				using var left = await api.GetAsync("/api/v2/profile/sections?scope=home", pair.AccessToken, profileId, null);
				summary["overridesLeft"] = left.RootElement.GetProperty("items").GetArrayLength();
			}

			await api.LogoutAsync(pair.AccessToken);
			TestFolder.Delete(folder);
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
		}
	}
}
