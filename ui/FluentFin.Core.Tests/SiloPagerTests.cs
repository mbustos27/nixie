using System.Text.Json;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S2): Nixie's offset ranges out of Silo's cursor pages (<see cref="SiloPager"/>), on a fake that pages as the QA server
/// does (<see cref="FakeSiloCatalog"/>): page boundaries, in-order reads by cursor, jumps by the window cursor and <c>seek</c>,
/// <c>invalid_cursor</c> started over once, the total from the first page, an empty library, and the library page's own reader over it.
/// </summary>
public sealed class SiloPagerTests
{
	private const string Query = "/api/v2/catalog?library_id=1&type=movie&sort=title&image_size=medium";

	private static string? Title(JsonElement e) => e.GetProperty("title").GetString();

	private static FakeSiloCatalog Fake(int titles) => new() { List = FakeSiloCatalog.Films(titles) };

	private static List<int> Numbers(IEnumerable<string?> titles) => [.. titles.Select(x => int.Parse(x!["Title ".Length..], System.Globalization.CultureInfo.InvariantCulture))];

	[Fact]
	public async Task InOrder_ThePagesFollowEachOther_ByCursor_WithNoSeek()
	{
		var fake = Fake(450);
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		var first = await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		var second = await pager.ReadAsync(100, 200, withTotal: false, Title, CancellationToken.None);
		var third = await pager.ReadAsync(300, 400, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(0, 450), Numbers([.. first.Items, .. second.Items, .. third.Items]));
		Assert.Equal(450, first.Total);
		Assert.True(first.TotalExact);
		Assert.True(third.End);
		Assert.False(second.End);

		// one request a page (5), each the page after the last by its cursor; the total asked with the first only
		Assert.Equal(5, fake.Asked.Count);
		Assert.All(fake.Asked, x => Assert.Contains("limit=100", x, StringComparison.Ordinal));
		Assert.All(fake.Asked.Skip(1), x => Assert.Contains("cursor=", x, StringComparison.Ordinal));
		Assert.All(fake.Asked, x => Assert.DoesNotContain("seek=", x, StringComparison.Ordinal));
		Assert.All(fake.Asked, x => Assert.DoesNotContain("window_cursor", x, StringComparison.Ordinal));
		Assert.DoesNotContain("skip_total", fake.Asked[0], StringComparison.Ordinal);
		Assert.All(fake.Asked.Skip(1), x => Assert.Contains("skip_total=true", x, StringComparison.Ordinal));
	}

	[Fact]
	public async Task AJump_IsTheWindowCursorWithSeek_AndGoesOnByCursor()
	{
		var fake = Fake(1000);
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		var jumped = await pager.ReadAsync(650, 100, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(650, 100), Numbers(jumped.Items));
		var jump = fake.Asked[1];
		Assert.Contains("seek=650", jump, StringComparison.Ordinal);
		Assert.Contains("cursor=", jump, StringComparison.Ordinal); // the window cursor sent back as cursor=
		Assert.DoesNotContain("window_cursor", jump, StringComparison.Ordinal);

		var next = await pager.ReadAsync(750, 100, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(750, 100), Numbers(next.Items));
		Assert.DoesNotContain("seek=", fake.Asked[2], StringComparison.Ordinal); // on from the jump by its cursor
	}

	[Fact]
	public async Task AJump_BeforeAnyWindow_IsSeekAlone()
	{
		var fake = Fake(300);
		var pager = new SiloPager(fake.Read, Query, SiloPager.BulkPage);
		var range = await pager.ReadAsync(120, 50, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(120, 50), Numbers(range.Items));
		Assert.Contains("seek=120", fake.Asked[0], StringComparison.Ordinal);
		Assert.DoesNotContain("cursor=", fake.Asked[0], StringComparison.Ordinal);
	}

	[Fact]
	public async Task TheRestOfAPage_ServesTheNextRange_WithNoRequest()
	{
		var fake = Fake(500);
		var pager = new SiloPager(fake.Read, Query, SiloPager.BulkPage);
		var first = await pager.ReadAsync(0, 150, withTotal: true, Title, CancellationToken.None);
		var rest = await pager.ReadAsync(150, 50, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(0, 200), Numbers([.. first.Items, .. rest.Items]));
		Assert.Single(fake.Asked); // the page of 200 served both

		var after = await pager.ReadAsync(200, 300, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(200, 300), Numbers(after.Items));
		Assert.True(after.End);
		Assert.Equal(3, fake.Asked.Count);
	}

	[Fact]
	public async Task InvalidCursor_StartsOverOnce_BySeek_AndTheItemsAreRight()
	{
		var fake = Fake(400);
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		fake.InvalidCursors = 1; // the server restarted: the cursor it gave is no longer taken
		var range = await pager.ReadAsync(100, 100, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(100, 100), Numbers(range.Items));
		Assert.Equal(1, pager.Restarts);
		Assert.Contains("seek=100", fake.Asked[^1], StringComparison.Ordinal);
		Assert.DoesNotContain("cursor=", fake.Asked[^1], StringComparison.Ordinal); // every cursor forgotten, the window too
	}

	[Fact]
	public async Task InvalidCursor_AgainAfterStartingOver_FailsTheRead()
	{
		// a server that refuses the page's cursor and then the seek too: started over once, then the read fails (no loop)
		var fake = Fake(400);
		var refusing = false;
		Task<JsonDocument> Read(string path, CancellationToken ct) =>
			refusing && (path.Contains("cursor=", StringComparison.Ordinal) || path.Contains("seek=", StringComparison.Ordinal))
				? throw new SiloException(SiloFailure.Other, 400, code: "invalid_cursor")
				: fake.Read(path, ct);

		var pager = new SiloPager(Read, Query, SiloPager.ScreenPage);
		await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		refusing = true;
		var ex = await Assert.ThrowsAsync<SiloException>(() => pager.ReadAsync(100, 100, withTotal: false, Title, CancellationToken.None));
		Assert.Equal("invalid_cursor", ex.Code);
		Assert.Equal(1, pager.Restarts);
	}

	[Fact]
	public async Task ACursorOfAnotherPageSize_IsNeverSent()
	{
		// a cursor is signed over the limit too: the screen's and the bulk pagers keep their own
		var fake = Fake(600);
		var screen = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		var bulk = new SiloPager(fake.Read, Query, SiloPager.BulkPage);
		var first = await screen.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		var then = await bulk.ReadAsync(100, 200, withTotal: false, Title, CancellationToken.None);
		var last = await bulk.ReadAsync(300, 300, withTotal: false, Title, CancellationToken.None);
		Assert.Equal(Enumerable.Range(0, 600), Numbers([.. first.Items, .. then.Items, .. last.Items]));
		Assert.Equal(0, screen.Restarts + bulk.Restarts);
	}

	[Fact]
	public async Task AnEmptyLibrary_IsNoTitles_TotalZero_AndTheEnd()
	{
		var fake = Fake(0);
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		var range = await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		Assert.Empty(range.Items);
		Assert.Equal(0, range.Total);
		Assert.True(range.End);
		Assert.Single(fake.Asked);
	}

	[Fact]
	public async Task PastTheEnd_IsNoTitles_AndTheTotalStaysTheCatalogs()
	{
		var fake = Fake(120);
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		var past = await pager.ReadAsync(5000, 100, withTotal: false, Title, CancellationToken.None);
		Assert.Empty(past.Items);
		Assert.True(past.End);
		Assert.Equal(120, pager.Total); // Silo answers total 0 past the end: not taken
	}

	[Fact]
	public async Task AServerThatIgnoresTheCursor_EndsTheRead_NeverALoop()
	{
		// every request answers the same first page, which says there is more (a proxy that drops the query, a broken server)
		var asked = 0;
		Task<JsonDocument> Read(string path, CancellationToken ct)
		{
			asked++;
			return Task.FromResult(SiloFixtures.Fixture("catalog-movies-p1"));
		}

		var pager = new SiloPager(Read, Query, SiloPager.ScreenPage);
		var range = await pager.ReadAsync(0, 1000, withTotal: true, Title, CancellationToken.None);
		Assert.Equal(["Amélie", "Big Buck Bunny", "The Matrix Reloaded"], range.Items);
		Assert.True(range.End);
		Assert.Equal(2, asked);
	}

	[Fact]
	public async Task OnePageExactly_EndsWithItsLastTitle()
	{
		var fake = Fake(100);
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage);
		var range = await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		Assert.Equal(100, range.Items.Count);
		Assert.True(range.End);
		Assert.Single(fake.Asked);
	}

	[Fact]
	public async Task TheLibraryPagesReader_ReadsAWholeSiloLibrary_InOrder_WithNoTitleTwice()
	{
		// the library page's own reader (100 first, then growing pages) over SiloClient.GetLibraryItems, 2,345 titles
		var folder = Path.Combine(Path.GetTempPath(), "nixie-silopager-" + Guid.NewGuid().ToString("N"));
		try
		{
			var fake = Fake(2345);
			var client = new SiloClient();
			client.BeginCatalog(fake.Read, SiloBudget.Fresh(), new SiloIds(folder, "qa-server"), usePictures: false);
			var library = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Library, "1"), Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies, Name = "Movies" };
			var reader = new LibraryPageReader(client, library);
			var all = await reader.ReadAllAsync();
			Assert.NotNull(all);
			Assert.Equal(2345, reader.Total);
			Assert.Equal(Enumerable.Range(0, 2345), Numbers(all.Select(x => x.Name)));
			Assert.Equal(all.Count, all.Select(x => x.Id).Distinct().Count());
			Assert.False(reader.HasFailed);
			Assert.All(fake.Asked, x => Assert.DoesNotContain("window_cursor", x, StringComparison.Ordinal));
			// at most one jump: from the screen's first page to the bulk pages at title 100; every page after it by its cursor
			Assert.True(fake.Asked.Count(x => x.Contains("seek=", StringComparison.Ordinal)) <= 1);
			Assert.All(fake.Asked.Where(x => x.Contains("seek=", StringComparison.Ordinal)), x => Assert.Contains("seek=100", x, StringComparison.Ordinal));
			client.EndCatalog();
		}
		finally
		{
			TestFolder.Delete(folder);
		}
	}

	private static BaseItemDto Movies => new() { Id = SiloIds.Compat(SiloIdKind.Library, "1"), Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies, Name = "Movies" };

	private static async Task<IReadOnlyList<BaseItemDto>> ReadLibrary(SiloClient client)
	{
		var reader = new LibraryPageReader(client, Movies);
		var all = await reader.ReadAllAsync();
		Assert.NotNull(all);
		return all;
	}

	[Fact]
	public async Task AReadFromTheStart_IsANewFence_SoTitlesAddedAndRemovedSinceAreRight()
	{
		// the review's Major 1: the library read, a title added near the top and one removed further down, then the library read again
		// (R, or the page opened again): every title of now once, the new one in, the removed one out
		var folder = Path.Combine(Path.GetTempPath(), "nixie-silofence-" + Guid.NewGuid().ToString("N"));
		try
		{
			var fake = Fake(450);
			var client = new SiloClient();
			client.BeginCatalog(fake.Read, SiloBudget.Fresh(), new SiloIds(folder, "qa-server"), usePictures: false);
			Assert.Equal(450, (await ReadLibrary(client)).Count);

			fake.Insert(new System.Text.Json.Nodes.JsonObject { ["content_id"] = "movie-tmdb-99999", ["type"] = "movie", ["title"] = "Title 00000a", ["genres"] = new System.Text.Json.Nodes.JsonArray(), ["keywords"] = new System.Text.Json.Nodes.JsonArray(), ["status"] = "matched" });
			fake.Remove("Title 00320");
			var again = await ReadLibrary(client);
			var names = again.Select(x => x.Name).ToList();
			Assert.Equal(names.Count, names.Distinct().Count()); // none twice
			Assert.Contains("Title 00000a", names);
			Assert.DoesNotContain("Title 00320", names);
			Assert.Equal(450, names.Count); // every title of now: 450 + 1 - 1
			Assert.Contains("Title 00099", names); // the one the added title pushed onto the next page
			client.EndCatalog();
		}
		finally
		{
			TestFolder.Delete(folder);
		}
	}

	[Fact]
	public async Task OldCursors_AreLetGo_AfterTheirTime_AndTheJumpIsAFreshFence()
	{
		var fake = Fake(600);
		long now = 0;
		var pager = new SiloPager(fake.Read, Query, SiloPager.ScreenPage) { Ticks = () => now };
		await pager.ReadAsync(0, 100, withTotal: true, Title, CancellationToken.None);
		fake.Insert(new System.Text.Json.Nodes.JsonObject { ["content_id"] = "movie-tmdb-99999", ["type"] = "movie", ["title"] = "Title 00000a" });

		now += (long)SiloPager.KeptFor.TotalMilliseconds + 1000;
		var jumped = await pager.ReadAsync(300, 100, withTotal: false, Title, CancellationToken.None);
		Assert.Equal("Title 00299", jumped.Items[0]); // the list of now: the added title moved every later one down by one
		Assert.DoesNotContain("cursor=", fake.Asked[^1], StringComparison.Ordinal); // the old window let go
		Assert.Equal(601, pager.Total); // and the total asked again
	}

	[Fact]
	public async Task ACardNixieDoesntOpen_KeepsItsPlace_SoNoTitleShowsTwice()
	{
		// the review's Minor 4: a kind Nixie doesn't open among the films (an audiobook) stays a card, so the reader's offsets stay Silo's
		var folder = Path.Combine(Path.GetTempPath(), "nixie-silocard-" + Guid.NewGuid().ToString("N"));
		try
		{
			var fake = Fake(300);
			fake.List![150]["type"] = "audiobook";
			fake.List[230].Remove("content_id");
			var client = new SiloClient();
			client.BeginCatalog(fake.Read, SiloBudget.Fresh(), new SiloIds(folder, "qa-server"), usePictures: false);
			var all = await ReadLibrary(client);
			Assert.Equal(300, all.Count);
			Assert.Equal(300, all.Select(x => x.Id).Distinct().Count());
			Assert.Equal(BaseItemDto_Type.Video, all[150].Type);
			Assert.Equal(BaseItemDto_Type.Video, all[230].Type);
			Assert.Equal(298, all.Count(x => x.Type == BaseItemDto_Type.Movie));
			client.EndCatalog();
		}
		finally
		{
			TestFolder.Delete(folder);
		}
	}

	[Fact]
	public void TheSorts_MapToSilosOneTerm()
	{
		Assert.Equal("title", SiloSorts.Term(ItemSortBy.SortName, descending: false));
		Assert.Equal("-year", SiloSorts.Term(ItemSortBy.ProductionYear, descending: true));
		Assert.Equal("-added_at", SiloSorts.Term(ItemSortBy.DateCreated, descending: true));
		Assert.Equal("release_date", SiloSorts.Term(ItemSortBy.PremiereDate, descending: false));
		Assert.Equal("rating_tmdb", SiloSorts.Term(ItemSortBy.CommunityRating, descending: false));
		Assert.Equal("rating_rt_critic", SiloSorts.Term(ItemSortBy.CriticRating, descending: false));
		Assert.Null(SiloSorts.Term(ItemSortBy.Random, descending: false));
		Assert.Null(SiloSorts.Term(ItemSortBy.DatePlayed, descending: true));
		Assert.True(SiloSorts.IsHistory(ItemSortBy.DatePlayed));

		// every term is one the QA server took (sorts.json: 200); the refused ones are never made
		var answered = SiloFixtures.Root("sorts").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!);
		foreach (var by in Enum.GetValues<ItemSortBy>())
		{
			foreach (var descending in new[] { false, true })
			{
				if (SiloSorts.Term(by, descending) is { } term)
				{
					Assert.Equal("200", answered.GetValueOrDefault(term.TrimStart('-')) ?? answered.GetValueOrDefault(term));
				}
			}
		}
	}
}
