using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22: franchises on a server that names none (<see cref="TitleSeries"/>). A wrong group is a failure; a missed one is counted.
/// </summary>
[Collection(TimedAloneCollection.Name)] // 1.23.6: its 25,000 titles are timed against 2 s; beside the parallel classes of a loaded full run they took 2,150 ms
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
	[InlineData(4, 4)]
	public void NoCase_MakesAWrongGroup_AndTheMissedAreCounted(int set, int most)
	{
		var cases = (set switch { 1 => [.. TitleSeriesCases122.Misleading, .. TitleSeriesCases122.True], 2 => TitleSeriesCases122.Fresh, 3 => TitleSeriesCases122.Fresher, _ => TitleSeriesCases122.Reviewed }).Select(x => (Case: x, Judged: Judge(TitleSeriesCases122.Library(x), x.Series))).ToList();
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
		var cases = TitleSeriesCases122.Misleading.Concat(TitleSeriesCases122.True).Concat(TitleSeriesCases122.Fresh).Concat(TitleSeriesCases122.Fresher).Concat(TitleSeriesCases122.Reviewed).ToList();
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

	/// <summary>
	/// A Silo's box sets are read a hundred films a day: a series stays until one of its own films has a TMDb collection, and is that
	/// one from then on, the films not asked yet with it; its pin goes along. Every series went at once at 1 % of the films, their pins with them.
	/// </summary>
	[Fact]
	public async Task OnSilo_ASeriesStays_UntilItsOwnFilmsGetATmdbCollection_AndItsPinGoesAlong()
	{
		var films = Of("numbers");
		films.AddRange(Of("two series of one name"));
		films.Add(films[0] with { Id = Guid.NewGuid(), Name = "Another film", TmdbCollection = "9" }); // far over 1 %
		IndexSnapshot Silo(IReadOnlyList<IndexEntry> titles) => Snapshot([.. titles]) with { Silo = SiloIndex.Empty };
		IReadOnlyList<SmartCollection> Made(IndexSnapshot index) => [.. SmartCollectionCatalog.BuildAll([new FranchiseBuilder()], index, Now, null, null, null, null, publishing: true)];

		var before = Silo(films);
		var series = Assert.Single(Made(before), x => x.Title == "Toy Story");
		Assert.Equal(4, series.ItemIds.Count);
		Assert.Empty(SmartCollectionCatalog.Moved(before, [series.Id])); // nothing has changed for it yet
		Assert.Equal(series.ItemIds, SmartCollectionCatalog.Find(before, series.Id, Now)?.ItemIds);

		var asked = films.FindIndex(x => x.Name == "Toy Story 2");
		films[asked] = films[asked] with { TmdbCollection = "10194" };
		var after = Silo(films);
		var franchise = Assert.Single(Made(after), x => x.ItemIds.Contains(films[asked].Id));
		Assert.Equal("franchise:10194", franchise.Id);
		Assert.Equal("10194", franchise.TmdbCollection); // shown once beside the server's own box set
		Assert.Equal(series.ItemIds, franchise.ItemIds);
		Assert.Equal([(series.Id, franchise.Id)], SmartCollectionCatalog.Moved(after, ["keyword:x", series.Id, "franchise:9"]));

		// the pin, moved in one save, and still there after a restart
		var folder = Path.Combine(Path.GetTempPath(), "nixie-pins122-" + Guid.NewGuid().ToString("N"));
		var client = new Moq.Mock<Contracts.Services.IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns("http://made-up.example");
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		using var home = new Services.HomeCache(Path.Combine(folder, "home"), new System.Reactive.Subjects.Subject<Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage>(), new CoreListLogger<Services.HomeCache>(), TimeProvider.System);
		SmartCollectionStore Store() => new(client.Object, home, Path.Combine(folder, "sc"), new CoreListLogger<SmartCollectionStore>());
		try
		{
			var store = Store();
			await store.SetFavorite(series.Id, true, "Toy Story");
			await store.MoveFavorite(series.Id, franchise.Id, franchise.Title);
			await store.MoveFavorite("franchise:title:never pinned", "franchise:1", "Never");
			Assert.Equal([franchise.Id], await Store().FavoritesAsync());
			Assert.Equal(franchise.Title, (await Store().PinnedTitlesAsync())[franchise.Id]);
			Assert.Single(await Store().PinnedTitlesAsync());
		}
		finally
		{
			TestFolder.Delete(folder);
		}
	}

	/// <summary>"The X", "X II" are one; the later films of that name share nobody with them, and stay out.</summary>
	[Fact]
	public void AFirstFilmNamedWithThe_AndItsSequelWithout_AreOne()
	{
		var films = TitleSeriesCases122.Library(TitleSeriesCases122.Reviewed.Single(x => x.About == "a cabin"));
		Assert.Equal(["The Evil Dead", "Evil Dead II"], Assert.Single(TitleSeries.For(CanonicalTitles.Of(films)).All).Films.OrderBy(x => x.Year).Select(x => x.Name));
	}

	[Fact]
	public void ASeriesWhoseFilmsTmdbPutsInTwo_IsNone()
	{
		var films = Of("numbers");
		films[0] = films[0] with { TmdbCollection = "1" };
		films[1] = films[1] with { TmdbCollection = "2" };
		var made = TitleSeries.For(CanonicalTitles.Of(films), silo: true);
		Assert.Empty(made.All);
		Assert.All(films.Skip(2), x => Assert.Null(made.KeyOf(x)));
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

	/// <summary>
	/// A heading that hundreds of films share ("The Garden and the …") is no series, and isn't compared film by film: that took a second of
	/// every start's Made by Nixie rows.
	/// </summary>
	[Fact]
	public void AHeadingOfAThousandFilms_IsNoSeries_AndCostsLittle()
	{
		var random = new Random(122);
		string[] nouns = ["Harbor", "Garden", "Signal", "Winter", "River", "Kingdom", "Machine", "Lighthouse", "Orchard", "Station", "Canyon", "Carnival", "Mirror", "Compass", "Island", "Letter", "Bridge", "Forest", "Castle", "Voyage", "Circus", "Desert", "Meadow", "Tower", "Engine"];
		string[] genres = ["Drama", "Comedy", "Action", "Thriller", "Romance", "Horror", "Science Fiction", "Adventure"];
		var films = Enumerable.Range(0, 25_000).Select(i => new IndexEntry
		{
			Id = Guid.NewGuid(), Kind = IndexKind.Movie, Name = $"The {nouns[i % 25]} and the {nouns[i / 25 % 25]} {(i / 625) + 30}", Year = random.Next(1930, 2027),
			Genres = [genres[random.Next(8)], genres[random.Next(8)]], Studios = [$"Studio {random.Next(20)}"],
			People = [.. Enumerable.Range(0, 3).Select(_ => new IndexPerson($"Person {random.Next(400)}", null, "Actor"))],
		}).ToList();
		var titles = CanonicalTitles.Of(films);
		var watch = System.Diagnostics.Stopwatch.StartNew();

		var made = TitleSeries.For(titles, silo: true).All;

		output.WriteLine($"{films.Count} titles in {watch.ElapsedMilliseconds} ms, {made.Count} series");
		Assert.Empty(made);
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.ElapsedMilliseconds} ms");
	}
}
