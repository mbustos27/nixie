using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22: franchises on a server that names none (<see cref="TitleSeries"/>). A wrong group is a failure; a missed one is counted.
/// </summary>
public sealed class TitleSeries122Tests(ITestOutputHelper output)
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 20, 0, 0, TimeSpan.FromHours(-8));

	// the groups made of a library, judged: wrong (a film that isn't of one of the case's series), and the series missed or short of a film
	private static (List<string> Wrong, List<string> Missed) Judge(IReadOnlyList<IndexEntry> library, IEnumerable<string> expected)
	{
		var series = expected.Select(x => x.Split('|')).ToList();
		var made = TitleSeries.For(CanonicalTitles.Of(library)).All;
		var wrong = made.Where(g => !series.Any(s => g.Films.All(f => s.Any(n => TitleSeriesCases122.Is(f, n))))).Select(g => string.Join(" + ", g.Films.Select(f => $"{f.Name} {f.Year}"))).ToList();
		var missed = series.Where(s => !made.Any(g => g.Films.Count == s.Length && s.All(n => g.Films.Any(f => TitleSeriesCases122.Is(f, n))))).Select(s => string.Join(" + ", s)).ToList();
		return (wrong, missed);
	}

	[Theory]
	[InlineData(1, 1)]
	[InlineData(2, 2)]
	[InlineData(3, 1)]
	public void NoCase_MakesAWrongGroup_AndTheMissedAreCounted(int set, int most)
	{
		var cases = (set switch { 1 => [.. TitleSeriesCases122.Misleading, .. TitleSeriesCases122.True], 2 => TitleSeriesCases122.Fresh, _ => TitleSeriesCases122.Fresher }).Select(x => (Case: x, Judged: Judge(TitleSeriesCases122.Library(x), x.Series))).ToList();
		var wrong = cases.SelectMany(x => x.Judged.Wrong.Select(w => $"{x.Case.About}: {w}")).ToList();
		var missed = cases.SelectMany(x => x.Judged.Missed.Select(w => $"{x.Case.About}: {w}")).ToList();
		var text = $"wrong groups {wrong.Count} in {cases.Count} libraries ({cases.Count(x => x.Case.Series.Length == 0)} with no series); series missed {missed.Count} of {cases.Sum(x => x.Case.Series.Length)}"
			+ string.Concat(wrong.Select(x => "\n  WRONG " + x)) + string.Concat(missed.Select(x => "\n  missed " + x));
		output.WriteLine(text);
		Assert.True(wrong.Count == 0, text);
		Assert.True(missed.Count <= most, text);
	}

	/// <summary>Every case's films in one library, where each has more films to be taken for its own.</summary>
	[Fact]
	public void AllTheCasesInOneLibrary_MakeNoWrongGroupEither()
	{
		var cases = TitleSeriesCases122.Misleading.Concat(TitleSeriesCases122.True).Concat(TitleSeriesCases122.Fresh).Concat(TitleSeriesCases122.Fresher).ToList();
		var library = cases.SelectMany(TitleSeriesCases122.Library).DistinctBy(x => (x.Name, x.Year, x.Kind)).ToList();

		// two cases have films of this one: together they are one series
		var potter = string.Join('|', cases.SelectMany(x => x.Series).Where(x => x.StartsWith("Harry Potter", StringComparison.Ordinal)));

		var (wrong, _) = Judge(library, cases.SelectMany(x => x.Series).Append(potter));

		Assert.True(wrong.Count == 0, string.Join("\n", wrong));
	}

	private static List<IndexEntry> Of(string about) => TitleSeriesCases122.Library(TitleSeriesCases122.True.Single(x => x.About == about));

	private static IndexSnapshot Snapshot(IReadOnlyList<IndexEntry> titles) => new([], titles, new Dictionary<Guid, SeriesPlays>(), HasPeople: true, Now) { Key = "series122" };

	[Fact]
	public void ALibraryThatNamesItsFranchises_IsNeverGuessedAt()
	{
		var films = Of("numbers");
		films.Add(films[0] with { Id = Guid.NewGuid(), Name = "Another", TmdbCollection = "9" });
		Assert.Empty(TitleSeries.For(CanonicalTitles.Of(films)).All);
	}

	[Fact]
	public void Franchises_AndNextIn_AreMadeOfThem_InReleaseOrder_AndSayWhereTheyComeFrom()
	{
		var films = Of("numbers");
		films.Reverse();
		var watched = films.FindIndex(x => x.Name == "Toy Story");
		films[watched] = films[watched] with { Played = true, PlayCount = 1, LastPlayed = Now.AddDays(-2) };
		var all = SmartCollectionCatalog.BuildAll([new FranchiseBuilder(), new FluentFin.Core.SmartCollections.Anchors.NextInFranchiseBuilder()], Snapshot(films), Now, null, null, null, null, publishing: true);

		var franchise = Assert.Single(all, x => x.Kind == SmartCollectionKind.Franchise);
		Assert.Equal("Toy Story", franchise.Title);
		Assert.Equal(["Toy Story", "Toy Story 2", "Toy Story 3", "Toy Story 4"], franchise.ItemIds.Select(id => films.Single(x => x.Id == id).Name));
		Assert.DoesNotContain("TMDb", franchise.Why + franchise.ReasonText, StringComparison.Ordinal);
		Assert.Null(franchise.TmdbCollection);

		Assert.Equal(franchise.ItemIds, SmartCollectionCatalog.Find(Snapshot(films), franchise.Id, Now)?.ItemIds); // a pin, a title page

		var next = Assert.Single(all, x => x.Kind == SmartCollectionKind.NextIn);
		Assert.Contains("Toy Story", next.Title, StringComparison.Ordinal);
		Assert.Contains("Toy Story 2", next.ReasonText, StringComparison.Ordinal);
	}

	[Fact]
	public void TwoSeriesOfOneName_AreNamedByTheirYears()
	{
		var films = Of("two series of one name").Select(x => x with { PlayCount = 1 }).ToList(); // started: a pair is shown
		var made = SmartCollectionCatalog.BuildAll([new FranchiseBuilder()], Snapshot(films), Now, null, null, null, null, publishing: true);
		Assert.Equal(["Halloween (1978\u20131981)", "Halloween (2007\u20132009)"], made.Select(x => x.Title));
		Assert.Equal(2, made.Select(x => x.Id).Distinct().Count());
	}

	/// <summary>A library of the owner's size, its made-up titles all different: no series in it, and found so in good time.</summary>
	[Fact]
	public void ALibraryOf150000Films_IsReadInTime()
	{
		var titles = CanonicalTitles.Of(LibraryShape190.Library(150_000, 0));
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var made = TitleSeries.For(titles).All;
		output.WriteLine($"{titles.Entries.Count} titles in {watch.ElapsedMilliseconds} ms, {made.Count} series");
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.ElapsedMilliseconds} ms");
	}
}
