using System.Collections.Specialized;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.14.3 (the owner, 2026-12-10, 1.14.1 in Editorial: a Silo library of 10,500 shows read 1,000 titles a page held the window up to
/// 1.2 s at a time while it loaded, and the working set climbed 1.7 to 3.1 GB): each page made a line for every title in so far and
/// compared every line with the last, on the window's thread. A page now makes the lines from the first row it changed: its own titles
/// after the last, the last row and its own rows; the rows before it are neither made again nor compared, and the result is the whole
/// flow's, line for line.
/// </summary>
public sealed class EditorialLibraryFlow1143Tests
{
	private const int Columns = 12;

	private static BaseItemViewModel Title(int i, int of) =>
		new() { Id = Guid.NewGuid(), Name = $"{(char)('A' + (int)((long)i * 26 / of))} title {i:D6}" };

	private static List<BaseItemViewModel> Titles(int count) => [.. Enumerable.Range(0, count).Select(i => Title(i, count))];

	[Fact]
	public void APage_MakesOnlyItsOwnLines_HoweverManyTitlesAreIn_AndTheyAreTheWholeFlows()
	{
		// a library of 20,000 read 1,000 a page, sorted by title (the letters tagged), the details open under an early row
		var all = Titles(20_000);
		var items = new List<BaseItemViewModel>();
		var lines = new EditorialLines();
		var metrics = new EditorialGridMetrics();
		var opened = all[30].Id;
		var said = new List<NotifyCollectionChangedAction>();
		lines.CollectionChanged += (_, e) => said.Add(e.Action);
		var made = new List<int>();
		for (var page = 0; page < 20; page++)
		{
			items.AddRange(all.Skip(page * 1_000).Take(1_000));
			said.Clear();
			var (from, count, anew) = EditorialLibrary.Page(lines, items, Columns, tagLetters: true, opened, metrics);
			Assert.False(anew);
			made.Add(count);
			if (page > 0)
			{
				// the last row (1,000 is not a multiple of 12) and the page's own: about 84 lines, the same for the 20th page as for the 2nd
				Assert.InRange(count, 1, (1_000 / Columns) + 2);
				Assert.Equal(page * 1_000 / Columns * Columns, from);
				Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, said);
				Assert.True(said.Count(x => x == NotifyCollectionChangedAction.Replace) <= 1);
			}

			// the lines are the whole flow's, line for line (the letters' tags across the page's seam too)
			Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, Columns, true, opened, metrics)), $"page {page + 1}: the lines differ from the whole flow");
		}

		Assert.Equal(made[1], made[^1]); // (each page did the same work: it no longer grows with the titles in)
		Assert.IsType<EditorialDetailsLine>(lines[3]); // the details stayed under their row (titles 24 to 35)
	}

	[Fact]
	public void APagesTitlesLandingEarlier_FlowFromTheirFirstRow_AsTheWholeFlowWould()
	{
		// a page whose titles sort among those in (a server that orders titles a little otherwise): the lines from the first of them
		var items = Titles(6_000);
		var lines = new EditorialLines();
		EditorialLibrary.Page(lines, items, Columns, true, null, null);
		var early = Enumerable.Range(0, 5).Select(i => new BaseItemViewModel { Id = Guid.NewGuid(), Name = $"M extra {i}" }).ToList();
		items.InsertRange(3_005, early);
		items.Add(new BaseItemViewModel { Id = Guid.NewGuid(), Name = "Z last" });

		var (from, made, _) = EditorialLibrary.Page(lines, items, Columns, true, null, null);

		Assert.Equal(3_000, from); // the row that held title 3,005
		Assert.Equal(((items.Count - 3_000 + Columns - 1) / Columns), made);
		Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, Columns, true, null)));
	}

	[Fact]
	public void LinesOfOtherColumns_OrNoLongerContinued_AreMadeFromTheFirstTitle()
	{
		var items = Titles(1_000);
		var lines = new EditorialLines();
		EditorialLibrary.Page(lines, items, Columns, true, null, null);

		Assert.Equal((0, 0), EditorialLibrary.Continue(lines, items, 10)); // the window narrowed: every row is another
		Assert.Equal((0, 1_000 / 10, true), EditorialLibrary.Page(lines, items, 10, true, null, null));
		Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, 10, true, null)));

		// the letters off (another sort): the rows hold the same titles, so the page says it is not a continuation
		Assert.Equal((0, 100, true), EditorialLibrary.Page(lines, items, 10, tagLetters: false, null, null, continues: false));
		Assert.All(lines.OfType<EditorialRowLine>(), r => Assert.Equal("", r.Letter));

		// titles gone from the end (a filter while loading): the rows after them go
		items.RemoveRange(950, 50);
		EditorialLibrary.Page(lines, items, 10, false, null, null);
		Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, 10, false, null)));
	}

	[Fact]
	public void FlowFrom_TagsItsFirstRow_AgainstTheTitleBefore()
	{
		var items = Titles(260); // ten titles a letter
		var whole = EditorialLibrary.Flow(items, 4, tagLetters: true, null).OfType<EditorialRowLine>().ToList();
		var from8 = EditorialLibrary.FlowFrom(items, 8, 4, tagLetters: true, null).OfType<EditorialRowLine>().ToList();

		Assert.Equal(whole.Count - 2, from8.Count);
		for (var i = 0; i < from8.Count; i++)
		{
			Assert.True(EditorialLibrary.SameLine(whole[i + 2], from8[i]), $"row {i}");
		}

		Assert.Equal([null, null, "B", null], from8[0].Cells.Select(c => c.Tag)); // (A's titles 0 to 9; B begins at 10)
	}

	[Fact]
	public void ARowMadeWhileLoading_SaysTheTitlesShownNow()
	{
		// the last page's rebuild keeps the lines (the rows in view stay drawn): the posters drawn from then on read "of m" from the metrics
		var items = Titles(100);
		var metrics = new EditorialGridMetrics { Total = 100 };
		var lines = new EditorialLines();
		EditorialLibrary.Page(lines, items, Columns, true, null, metrics);
		items.AddRange(Enumerable.Range(0, 50).Select(i => new BaseItemViewModel { Id = Guid.NewGuid(), Name = $"Z {i}" }));
		metrics.Total = items.Count;
		EditorialLibrary.Page(lines, items, Columns, true, null, metrics);

		var first = (EditorialRowLine)lines[0];
		Assert.Equal(100, first.Total); // (made when 100 were in)
		Assert.Equal([(1, 150), (2, 150)], first.Cells.Take(2).Select(c => (c.Position, c.Size)));
		Assert.Equal(150, ((EditorialRowLine)lines[^1]).Cells[^1].Position);
		Assert.Equal(3, new EditorialRowLine([items[0], items[1], items[2]], 0, "A", 3).Cells[^1].Size); // (no metrics: the row's own)
	}

	[Fact]
	public void APagesAllocations_DontGrowWithTheTitlesIn()
	{
		// memory stays flat: a page of 1,000 at 190,000 titles in makes about what a page at 20,000 does (each page made a line, two
		// lists and their growth for every title in: 1.14.1's working set climbed 1.7 to 3.1 GB in 18 s)
		var all = Titles(191_000);
		long PageAt(int count)
		{
			var items = all.Take(count).ToList();
			var lines = new EditorialLines();
			EditorialLibrary.Page(lines, items, Columns, true, null, null);
			items.AddRange(all.Skip(count).Take(1_000));
			var before = GC.GetAllocatedBytesForCurrentThread();
			EditorialLibrary.Page(lines, items, Columns, true, null, null);
			return GC.GetAllocatedBytesForCurrentThread() - before;
		}

		var small = PageAt(20_000);
		var big = PageAt(190_000);
		Assert.True(big < small * 2 + 64_000, $"a page at 190,000 titles allocated {big:N0} bytes, at 20,000 {small:N0}");
		Assert.True(small < 1_000_000, $"a page of 1,000 titles allocated {small:N0} bytes");
	}
}
