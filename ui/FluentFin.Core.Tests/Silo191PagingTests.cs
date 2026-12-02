using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, audit-desktop.md section 4, item 9): the index plans its pages from the first page's count and advances by
/// the size it asked, not by the rows that came: a server that answers fewer rows than asked (a cap under the page size) left a
/// silent hole after every page. Now what a short page left is asked as a page of its own. From the contract, not yet a live Silo.
/// </summary>
public sealed class Silo191PagingTests
{
	private static readonly BaseItemDto Library = new() { Id = Guid.Parse("eeeeeeee-0000-0000-0000-000000000191"), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies };

	private static IndexPages.Ask Server(int held, int cap, System.Collections.Concurrent.ConcurrentQueue<(int Start, int Limit)>? asked = null) =>
		(_, start, limit, _, _) =>
		{
			asked?.Enqueue((start, limit));
			return Task.FromResult<BaseItemDtoQueryResult?>(new BaseItemDtoQueryResult
			{
				Items = [.. Enumerable.Range(start, Math.Max(0, Math.Min(Math.Min(limit, cap), held - start))).Select(i => new BaseItemDto { Id = SiloFake.Id(i), Type = BaseItemDto_Type.Movie, Name = $"Film {i}" })],
				TotalRecordCount = held,
				StartIndex = start,
			});
		};

	[Theory]
	[InlineData(3000, 700)]
	[InlineData(5321, 1000)]
	[InlineData(2500, 300)]
	[InlineData(950, 100)]
	public async Task AServerThatCapsItsPages_IsReadWhole_EveryTitleOnce(int held, int cap)
	{
		var asked = new System.Collections.Concurrent.ConcurrentQueue<(int Start, int Limit)>();
		var pages = new IndexPages([Library], Server(held, cap, asked), "titles");

		Assert.True(await pages.ReadAsync(CancellationToken.None));

		var read = pages.Items().Select(x => x.Item.Id!.Value).ToList();
		Assert.Equal(held, read.Count);
		Assert.Equal(held, read.Distinct().Count());
		Assert.Equal(Enumerable.Range(0, held).Select(SiloFake.Id).Order(), read.Order());
		// the pages after the first short one ask what the server gives (not 1,000 again and a gap each time)
		Assert.True(asked.Count <= (held / Math.Max(cap, IndexPages.MinPageSize)) + 12, $"{asked.Count} requests for {held} titles at a cap of {cap}");
	}

	[Fact]
	public async Task AServerWithNoCap_IsAsAsked_NoExtraRequest()
	{
		var asked = new System.Collections.Concurrent.ConcurrentQueue<(int Start, int Limit)>();
		var pages = new IndexPages([Library], Server(3000, 100_000, asked), "titles");

		Assert.True(await pages.ReadAsync(CancellationToken.None));

		Assert.Equal(3000, pages.Items().Count);
		Assert.Equal(1 + (int)Math.Ceiling((3000 - IndexPages.FirstPageSize) / (double)IndexPages.PageSize), asked.Count);
		Assert.DoesNotContain(asked, x => x.Limit < IndexPages.FirstPageSize && x.Start < 3000 - IndexPages.PageSize);
	}

	// the review of 1.9.1 (Minor 8): one short page that is not a cap (a library that changed while it was read) neither plans a
	// gap read nor shrinks every page after it on a real Jellyfin
	[Fact]
	public async Task OneShortPageThatIsNotACap_MakesNoGap_AndNoLastingShrink()
	{
		var asked = new System.Collections.Concurrent.ConcurrentQueue<(int Start, int Limit)>();
		var shortened = 0;
		IndexPages.Ask ask = (_, start, limit, _, _) =>
		{
			asked.Enqueue((start, limit));
			var count = start == 1200 && Interlocked.Increment(ref shortened) == 1 ? 137 : Math.Min(limit, 5000 - start); // one answer of 137
			return Task.FromResult<BaseItemDtoQueryResult?>(new BaseItemDtoQueryResult
			{
				Items = [.. Enumerable.Range(start, Math.Max(0, count)).Select(i => new BaseItemDto { Id = SiloFake.Id(i), Type = BaseItemDto_Type.Movie })],
				TotalRecordCount = 5000,
			});
		};
		var pages = new IndexPages([Library], ask, "titles");

		await pages.ReadAsync(CancellationToken.None);

		Assert.DoesNotContain(asked, x => x.Start == 1200 + 137); // no gap read
		Assert.All(asked.Where(x => x.Start >= 2200 && x.Start < 4000), x => Assert.Equal(IndexPages.PageSize, x.Limit)); // pages after it keep their size
		Assert.Equal(IndexPages.PageSize, pages.PageSizeNow);
	}
}
