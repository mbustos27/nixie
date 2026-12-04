using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>A fact that runs only when the scale check is asked for (<c>NIXIE_SILO_INDEX_SCALE_URL</c>: the fake server's Silo address).</summary>
public sealed class SiloIndexScaleFactAttribute : FactAttribute
{
	public SiloIndexScaleFactAttribute()
	{
		if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NIXIE_SILO_INDEX_SCALE_URL")))
		{
			Skip = "the scale check of the index's native reads on the fake server (tools\\ui-harness\\silo-index-scale.ps1 sets NIXIE_SILO_INDEX_SCALE_URL)";
		}
	}
}

/// <summary>
/// Nixie 1.11 (silo, S3): the library index's native reads against a real Silo API over HTTP, never another server:
/// <list type="bullet">
/// <item><see cref="TheIndexsNativeReads_OnTheQaServer"/>: the local Silo QA server's own API only (127.0.0.1:8290; <c>NIXIE_LIVE_SILO=1</c>;
/// its account file, <c>NIXIE_LIVE_SILO_CREDENTIALS</c>, read here and never printed);</item>
/// <item><see cref="TheWholeRead_AtScale_OnTheFakeServer"/>: the fake server's silo-native profile at the owner's scale, started by
/// tools\ui-harness\silo-index-scale.ps1 under the off-screen runs' lock.</item>
/// </list>
/// Each reads every library as the index does (<see cref="IndexPages"/> over <see cref="SiloClient.GetLibraryIndexPage"/>), and writes counts and
/// durations only (no title, name, id or token) to <c>NIXIE_LIVE_SILO_OUT</c> or <c>NIXIE_SILO_INDEX_SCALE_OUT</c>. The reads go through S2's
/// catalog session (its views, mapper and id map), as a native sign-in's do.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
public sealed class LiveSiloIndexTests
{
	private sealed record Session(SiloApi Api, string Token, string Profile, SiloClient Client, SiloIds Ids, string Folder);

	private static async Task<Session> SignIn(HttpClient http, string address, string user, string password, SiloBudget budget)
	{
		var api = new SiloApi(http, address, budget);
		Assert.NotNull(await api.DetectAsync());
		var pair = await api.LoginAsync(user, password);
		var profile = (await api.ProfilesAsync(pair.AccessToken)).First(x => x.IsPrimary || !x.HasPin);
		var folder = Path.Combine(Path.GetTempPath(), "nixie-s3-live-" + Guid.NewGuid().ToString("N"));
		var ids = new SiloIds(folder, "live");
		var client = new SiloClient();
		client.SignedInForTests(address, Guid.NewGuid()); // S1's sign-in aside: the catalog session below is what it begins
		client.BeginCatalog((path, cancellationToken) => api.GetAsync(path, pair.AccessToken, profile.Id, null, cancellationToken), budget, ids, usePictures: false);
		return new Session(api, pair.AccessToken, profile.Id, client, ids, folder);
	}

	// the profile's film and show libraries, as the index reads them (S2's views)
	private static async Task<List<BaseItemDto>> Libraries(Session session) =>
		[.. (await session.Client.GetUserViewsOrNull())!.Where(x => x.Id is not null && JellyfinClient.IndexKinds(x) is not null)];

	private static async Task<JsonObject> WholeRead(Session session, List<BaseItemDto> libraries)
	{
		var client = session.Client;
		var before = client.IndexReads.Requests;
		var facts = client.IndexReads.BeginFacts();
		var pages = new IndexPages(libraries, client.GetLibraryIndexPage, "titles") { Budget = SiloBudget.ForClient(client) };
		var watch = Stopwatch.StartNew();
		var complete = await pages.ReadAsync(CancellationToken.None);
		watch.Stop();
		client.IndexReads.EndFacts(facts);
		var titles = pages.Items();
		Assert.True(complete);
		var counted = 0;
		foreach (var library in libraries)
		{
			counted += await client.GetLibraryTitleCount(library, CancellationToken.None) ?? -1_000_000;
		}

		Assert.Equal(counted, titles.Sum(x => x.Libraries.Count)); // every title of every library, once each
		Assert.Equal(titles.Count, titles.Select(x => x.Item.Id).Distinct().Count());
		Assert.Equal(titles.Count, facts.Read.Count); // Silo's facts of every title, from the same pages
		return new JsonObject
		{
			["libraries"] = libraries.Count,
			["titles"] = titles.Count,
			["facts"] = facts.Read.Count,
			["withKeywords"] = facts.Read.Values.Count(x => x.Keywords is { Length: > 0 }),
			["wholeReadRequests"] = client.IndexReads.Requests - before - libraries.Count, // the counts above aside
			["wholeReadSeconds"] = Math.Round(watch.Elapsed.TotalSeconds, 2),
			["requestsPer200Titles"] = Math.Round((client.IndexReads.Requests - before - libraries.Count) / Math.Max(1.0, titles.Count / 200.0), 3),
		};
	}

	[LiveSiloFact]
	public async Task TheIndexsNativeReads_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse((await File.ReadAllTextAsync(file)).TrimStart('\uFEFF'))!["user"]!;
		using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-s3-" + Guid.NewGuid().ToString("N"));
		var session = await SignIn(http, "http://127.0.0.1:8290", (string)account["username"]!, (string)account["password"]!, budget);
		try
		{
			var client = session.Client;
			var libraries = await Libraries(session);
			var summary = await WholeRead(session, libraries);
			summary["server"] = "local Silo QA (loopback, native)";

			// the check, what was added (all of it since long ago; none since now), the marks, by id
			var check = await client.GetIndexCheck(CancellationToken.None);
			Assert.Matches("^[0-9]+:[0-9a-f]{32}$", check!);
			var all = 0;
			foreach (var library in libraries)
			{
				var since = await client.GetLibraryIndexPageSavedSince(library, DateTimeOffset.UtcNow.AddYears(-30), 0, 200, true, CancellationToken.None);
				all += since!.TotalRecordCount!.Value;
				Assert.Equal(0, (await client.GetLibraryIndexPageSavedSince(library, DateTimeOffset.UtcNow.AddMinutes(1), 0, 200, true, CancellationToken.None))!.TotalRecordCount);
			}

			Assert.Equal((int)summary["titles"]!, all);
			var favourites = await client.GetFavoritesPage(0, 1, CancellationToken.None);
			Assert.NotNull(favourites?.TotalRecordCount);
			var lately = await client.GetPlayedLatelyPage(0, 100, CancellationToken.None);
			Assert.NotNull(lately);
			Assert.All(lately!.Items!, x => Assert.True(x.UserData!.Played));
			var episodes = await client.GetPlayedEpisodesPage(0, 1000, true, CancellationToken.None);
			var journal = await client.GetPlayedEpisodesAsync(0, 200);
			Assert.NotNull(journal);

			// by id: two titles' own pages (no index to answer from here), their people and summaries
			var some = (await client.GetLibraryIndexPage(libraries[0], 0, 200, true, CancellationToken.None))!.Items!.Take(2).Select(x => x.Id!.Value).ToList();
			var detailsBefore = client.IndexReads.Details;
			var cards = await client.GetItemsByIds(some);
			var people = await client.GetPeopleByIds(some, CancellationToken.None);
			var text = await client.GetTextByIds(some, CancellationToken.None);
			Assert.Equal(some.Count, cards!.Count);
			Assert.Equal(some.Count, people!.Count);
			Assert.Equal(some.Count, text!.Count);

			summary["checkCount"] = int.Parse(check!.Split(':')[0], System.Globalization.CultureInfo.InvariantCulture);
			summary["favourites"] = favourites!.TotalRecordCount;
			summary["finishedFilmsAndEpisodes"] = lately.Items!.Count;
			summary["finishedEpisodes"] = episodes!.TotalRecordCount;
			summary["journalEpisodes"] = journal!.Items.Count;
			summary["detailReads"] = client.IndexReads.Details - detailsBefore;
			summary["titlesWithPeople"] = people.Count(x => x.People is { Count: > 0 });
			summary["requests"] = client.IndexReads.Requests;
			summary["budgetThisHour"] = budget.ThisHour;
			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
		}
		finally
		{
			await session.Api.LogoutAsync(session.Token);
			TestFolder.Delete(session.Folder);
		}
	}

	[SiloIndexScaleFact]
	public async Task TheWholeRead_AtScale_OnTheFakeServer()
	{
		var address = Environment.GetEnvironmentVariable("NIXIE_SILO_INDEX_SCALE_URL")!;
		Assert.True(Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.IsLoopback, "the scale check reads the fake server on this PC only");
		var credentials = JsonNode.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("NIXIE_SILO_INDEX_SCALE_CREDENTIALS")!))!;
		using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
		var budget = SiloBudget.For("scale-s3-" + Guid.NewGuid().ToString("N"));
		var session = await SignIn(http, address, (string)credentials["username"]!, (string)credentials["password"]!, budget);
		try
		{
			var libraries = await Libraries(session);
			var summary = await WholeRead(session, libraries);
			summary["server"] = "the fake server's silo-native profile (loopback)";
			summary["budgetThisHour"] = budget.ThisHour;
			summary["hourlyMost"] = SiloBudget.HourlyMost;
			Assert.True(budget.ThisHour < SiloBudget.HourlyMost, $"{budget.ThisHour} requests in the hour");
			await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("NIXIE_SILO_INDEX_SCALE_OUT") ?? Path.Combine(Path.GetTempPath(), "nixie-s3-scale.json"),
				summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
		}
		finally
		{
			await session.Api.LogoutAsync(session.Token);
			TestFolder.Delete(session.Folder);
		}
	}
}
