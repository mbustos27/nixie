using System.Collections.Specialized;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.14.5 (the 1.14.3 libflow review's Minors): the page's rebuild path when it isn't a page's (the last page in, Back to the page
/// kept whole) was pinned by its source text only (EditorialLibraryLayoutTests). EditorialLibraryPage.Rebuild takes it when the lines
/// continue (<see cref="EditorialLibrary.Continue"/> finds a row as it was) and then lays them through <see cref="EditorialLibrary.Page"/>:
/// here the calls in the page's order, on the lines it keeps, and what the grid would see (the CHANGELOG's 1.14.3 promise: "when the last
/// titles arrive, the rows you're looking at stay as they are rather than being drawn again").
/// </summary>
public sealed class EditorialLibraryFlow1145Tests
{
	private const int Columns = 12;

	private static List<BaseItemViewModel> Titles(int count) =>
		[.. Enumerable.Range(0, count).Select(i => new BaseItemViewModel { Id = Guid.NewGuid(), Name = $"{(char)('A' + (int)((long)i * 26 / count))} title {i:D6}" })];

	// the page's rebuild, minus the window: a page's while more are coming, else continued when a row is as it was, else the whole flow
	private static (string Kind, int From, int Made, bool Anew) Rebuild(EditorialLines lines, List<BaseItemViewModel> items, bool paged, EditorialGridMetrics metrics, Guid? opened = null)
	{
		var continued = !paged && lines.Count > 0 && EditorialLibrary.Continue(lines, items, Columns).Index > 0;
		metrics.Total = items.Count;
		if (paged || continued)
		{
			var (from, made, anew) = EditorialLibrary.Page(lines, items, Columns, tagLetters: true, opened, metrics);
			return (paged ? "a page" : "continued", from, made, anew);
		}

		var whole = EditorialLibrary.Flow(items, Columns, true, opened, metrics);
		if (!EditorialLibrary.SameLines(lines, whole))
		{
			lines.ResetTo(whole);
			return ("whole", 0, whole.Count, true);
		}

		return ("whole", 0, whole.Count, false);
	}

	private static List<BaseItemViewModel> Load(EditorialLines lines, IReadOnlyList<BaseItemViewModel> all, int pages, EditorialGridMetrics metrics, Guid? opened = null)
	{
		var items = new List<BaseItemViewModel>();
		var size = all.Count / pages;
		for (var page = 0; page < pages; page++)
		{
			items.AddRange(all.Skip(page * size).Take(size));
			Rebuild(lines, items, paged: true, metrics, opened);
		}

		return items;
	}

	[Theory]
	[InlineData(20_004)] // the last row full (20,004 = 12 x 1,667)
	[InlineData(20_000)] // the last row not full
	public void TheLastPagesRebuild_ContinuesFromTheRowsAsTheyWere_AndSaysNothingAboutTheRowsDrawn(int count)
	{
		var all = Titles(count);
		var lines = new EditorialLines();
		var metrics = new EditorialGridMetrics();
		var opened = all[30].Id;
		var items = Load(lines, all, 4, metrics, opened);
		items.AddRange(all.Skip(items.Count)); // (the remainder of a page split)
		Rebuild(lines, items, paged: true, metrics, opened);
		var before = lines.ToList();
		var said = new List<NotifyCollectionChangedEventArgs>();
		lines.CollectionChanged += (_, e) => said.Add(e);

		// every page in: the page's rebuild is no longer a page's
		var (kind, from, made, anew) = Rebuild(lines, items, paged: false, metrics, opened);

		Assert.Equal("continued", kind);
		Assert.False(anew);
		Assert.Equal(count / Columns * Columns, from); // (the last row's first title; the end when it is full)
		Assert.InRange(made, 0, 1); // (the last row, when it isn't full; nothing when it is)
		Assert.Empty(said); // nothing the grid would draw again
		Assert.Equal(before.Count, lines.Count);
		for (var i = 0; i < before.Count; i++)
		{
			Assert.Same(before[i], lines[i]); // each line as it was: the rows in view stay drawn
		}

		Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, Columns, true, opened, metrics)));
		Assert.IsType<EditorialDetailsLine>(lines[3]); // (the details kept under their row)
		Assert.Equal(count, ((EditorialRowLine)lines[^1]).Cells[^1].Size); // "of m": every title (the metrics' total)
	}

	[Fact]
	public void BackToThePageKeptWhole_WithTheSameTitles_LeavesEveryLine_AndWithATitleGoneMakesFromItsRow()
	{
		var all = Titles(6_000);
		var lines = new EditorialLines();
		var metrics = new EditorialGridMetrics();
		var items = Load(lines, all, 6, metrics);
		Rebuild(lines, items, paged: false, metrics);
		var before = lines.ToList();
		var said = 0;
		lines.CollectionChanged += (_, _) => said++;

		// Back: the same titles, the lines as they were
		Assert.Equal(("continued", 6_000, 0, false), Rebuild(lines, items, paged: false, metrics));
		Assert.Equal(0, said);
		Assert.All(before.Zip(lines), p => Assert.Same(p.First, p.Second));

		// Back after a title left the library (played to its end elsewhere, a filter): its row and those after it change, the rows
		// before it stay the same lines
		items.RemoveAt(4_000);
		var (kind, from, _, anew) = Rebuild(lines, items, paged: false, metrics);
		Assert.Equal("continued", kind);
		Assert.Equal(3_996, from); // the row that held title 4,000
		Assert.True(anew); // (some 167 rows each moved by a title: said anew at once, EditorialLines.OneByOneUpTo)
		for (var i = 0; i < 3_996 / Columns; i++)
		{
			Assert.Same(before[i], lines[i]);
		}

		Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, Columns, true, null, metrics)));
	}

	[Fact]
	public void ATitleNewAtTheTop_IsntContinued_TheWholeFlowIsMade()
	{
		// the first row changed (a title sorted to the very top: 1.14.4's punctuation case): no row as it was, so the page's
		// whole rebuild, said anew
		var all = Titles(1_200);
		var lines = new EditorialLines();
		var metrics = new EditorialGridMetrics();
		var items = Load(lines, all, 2, metrics);
		items.Insert(0, new BaseItemViewModel { Id = Guid.NewGuid(), Name = "'Til the top" });

		Assert.Equal((0, 0), EditorialLibrary.Continue(lines, items, Columns));
		var (kind, from, made, anew) = Rebuild(lines, items, paged: false, metrics);
		Assert.Equal(("whole", 0, true), (kind, from, anew));
		Assert.Equal((1_201 + Columns - 1) / Columns, made);
	}

	[Fact]
	public void Continue_ReadsReferencesOnly_AndMakesNothing_EvenAt190000Titles()
	{
		// Nixie 1.14.5 (the libflow review's Minor: Continue walks the rows before the change): it reads each row's titles by
		// reference, O(titles) a call and nothing allocated, so a page at 190,000 titles costs about 190,000 reference reads
		// (well under a millisecond), never a line made or compared field by field. Documented on Continue.
		var items = Titles(190_000);
		var lines = new EditorialLines();
		EditorialLibrary.Page(lines, items, Columns, true, null, null);
		items.AddRange(Titles(1_000));
		_ = EditorialLibrary.Continue(lines, items, Columns); // (warmed up: what the first call's JIT makes isn't the walk's)

		var allocated = GC.GetAllocatedBytesForCurrentThread();
		var (line, index) = EditorialLibrary.Continue(lines, items, Columns);
		allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

		Assert.Equal((190_000 / Columns, 190_000 / Columns * Columns), (line, index)); // (the last row, 4 titles, not full)
		Assert.True(allocated < 1_024, $"Continue allocated {allocated:N0} bytes over 15,834 rows (a line made a row would be megabytes)");
	}
}
