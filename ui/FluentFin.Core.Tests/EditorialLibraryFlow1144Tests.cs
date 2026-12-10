using System.Collections.Specialized;
using System.Globalization;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.14.4 (the owner, 2026-12-10, 1.14.3 in Editorial: a Silo library of about 12,500 shows held the window 278 to 565 ms after every
/// page of 1,000, though each page's own work was 3 to 21 ms): Silo sends a library's pages in its database's order (Postgres on glibc's
/// en_US.UTF-8, the QA server's: punctuation passed over), so 'Til Death comes among the T titles and "Weird Al" among the W. Nixie sorted
/// them first, among the numbers and signs: every page had some, each went in at the grid's start, the lines were made from the first
/// title and said anew, and every row in view was drawn again (160 posters, 320 pictures, 400 to 740 ms in a Debug build). A title's sort
/// name now passes over its leading punctuation (<see cref="SiloCatalogMap.SortNameOf"/>): each page lands after the titles in, and its
/// lines are made from the last row only.
/// </summary>
public sealed class EditorialLibraryFlow1144Tests
{
	private const int Columns = 16;

	private static readonly string[] Words = ["Bright", "Crimson", "Distant", "Golden", "Hidden", "Last", "Quiet", "Silent", "Tidal", "Winter"];

	private static readonly string[] Leads = ["'", "\"", "(", "...", "#", ".", "¡", "*"];

	// a show's title: one word and a number, no space (glibc and the PC compare those alike); about 1 in 100 begins with punctuation, of
	// every word (the review of fcb0914a: 1 in 100 by i * 7919 % 100 kept them all to one word, on pages 6 and 7 only)
	private static string TitleOf(int i) =>
		i % 101 == 7 ? $"{Leads[i % Leads.Length]}{Words[i % Words.Length]}{i:D6}" : $"{Words[i % Words.Length]}{i:D6}";

	// Silo's order by title: the database's collation, which passes over punctuation (and case) at first
	private static string SiloKey(string title) => new([.. title.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

	[Fact]
	public void SilosPagesOfPunctuationLedTitles_LandAfterTheTitlesIn_SoAPageMakesOnlyItsOwnLines()
	{
		var silo = Enumerable.Range(0, 8_000).Select(TitleOf).OrderBy(SiloKey, StringComparer.Ordinal).ToList();
		// some on every page Silo sends (so every page proves it lands after the titles in)
		Assert.All(silo.Chunk(1_000), page => Assert.InRange(page.Count(t => !char.IsLetterOrDigit(t[0])), 3, 30));
		// the library as the grid holds it: each page's titles where the library's order puts them (LibraryViewModel's comparer)
		var comparer = Comparer<BaseItemViewModel>.Create((a, b) => string.Compare(LibraryBrowse.SortKey(a), LibraryBrowse.SortKey(b), CultureInfo.CurrentCulture, CompareOptions.None));
		var items = new List<BaseItemViewModel>();
		var lines = new EditorialLines();
		var metrics = new EditorialGridMetrics();
		var said = new List<NotifyCollectionChangedAction>();
		lines.CollectionChanged += (_, e) => said.Add(e.Action);
		for (var page = 0; page < 8; page++)
		{
			var before = items.Count;
			foreach (var title in silo.Skip(page * 1_000).Take(1_000))
			{
				var item = new BaseItemViewModel { Id = Guid.NewGuid(), Name = title, SortName = SiloCatalogMap.SortNameOf(title) };
				var at = items.BinarySearch(item, comparer);
				items.Insert(at < 0 ? ~at : at, item);
			}

			said.Clear();
			var (from, made, anew) = EditorialLibrary.Page(lines, items, Columns, tagLetters: true, null, metrics);
			if (page > 0)
			{
				// the last row and the page's own: never the grid from its start (1.14.3: from title 0, the lines said anew)
				Assert.False(anew, $"page {page + 1}: the lines were said anew");
				Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, said);
				Assert.Equal(before / Columns * Columns, from);
				Assert.InRange(made, 1, (1_000 / Columns) + 2);
			}

			Assert.True(EditorialLibrary.SameLines(lines, EditorialLibrary.Flow(items, Columns, true, null, metrics)), $"page {page + 1}: the lines differ from the whole flow");
		}

		// and the order is Silo's own: what came last is last (a page never went in among the titles before it)
		Assert.Equal(silo, items.Select(x => x.Name));
	}
}
