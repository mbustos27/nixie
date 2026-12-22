using FluentFin.Core.Outside;
using FluentFin.Core.SmartCollections;
using Moq;
using Xunit.Abstractions;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.22: This week's collections change from one day to the next. Its owner opened it most days of two weeks, and most of its ten
/// were the day before's. Counted now (the log's "also shown"), and at most <see cref="CollectionLineup.RepeatedMost"/> while others are left.
/// </summary>
[Collection(TimedAloneCollection.Name)]
public sealed class LineupRepeats122Tests(ITestOutputHelper output)
{
	private static readonly TimeSpan Pacific = TimeSpan.FromHours(-8);
	private static readonly DateTimeOffset Tuesday = new(2026, 12, 1, 20, 0, 0, Pacific);
	private static int s_next;

	private static List<IndexEntry> Films(string name, int count = 10) => [.. Enumerable.Range(0, count).Select(i => new IndexEntry
	{
		Id = new Guid(Interlocked.Increment(ref s_next), 122, 0, [0, 0, 0, 0, 0, 0, 1, 22]),
		Name = $"{name} {i}",
		Kind = IndexKind.Movie,
		Year = 2000 + i,
		Genres = ["Drama"],
		Rating = 7,
		TagCount = 10,
		PrimaryTag = "p",
		RunTimeTicks = TimeSpan.FromMinutes(110).Ticks,
	})];

	private sealed class Shelf
	{
		public List<IndexEntry> Index { get; } = [];

		public List<SmartCollection> Collections { get; } = [];

		public Shelf Add(string id, SmartCollectionKind kind, int count = 12)
		{
			var films = Films(id, count);
			Index.AddRange(films);
			Collections.Add(new(id, kind, id, "", false, [.. films.Select(x => x.Id)]));
			return this;
		}

		public Lineup On(DateTimeOffset day, IReadOnlyDictionary<string, IReadOnlyList<string>>? shown = null) =>
			CollectionLineup.Assemble(CollectionLineup.Candidates(Collections), LineupData.Of(Index) with { LineupDays = shown ?? new Dictionary<string, IReadOnlyList<string>>() }, day);
	}

	private static Shelf Full(int themes = 12, int canon = 4)
	{
		var shelf = new Shelf();
		for (var i = 0; i < themes; i++)
		{
			shelf.Add($"keyword:t{i}", SmartCollectionKind.Keyword);
		}

		for (var i = 0; i < canon; i++)
		{
			shelf.Add($"award:a{i}", SmartCollectionKind.Award);
		}

		return shelf.Add("like:1", SmartCollectionKind.MoreLike).Add("like:2", SmartCollectionKind.MoreLike).Add("more:1", SmartCollectionKind.MoreFrom).Add("spotlight:1", SmartCollectionKind.Spotlight)
			.Add("seasonal:christmas", SmartCollectionKind.Seasonal).Add(TrendingBuilder.HomeRowId, SmartCollectionKind.Trending).Add("pick:unfinished-series", SmartCollectionKind.UnfinishedSeries, 3)
			.Add("pick:short-films", SmartCollectionKind.ShortFilms);
	}

	private static string[] Ids(Lineup lineup) => [.. lineup.Picks.Select(x => x.Collection.Id)];

	private static Dictionary<string, IReadOnlyList<string>> Days(params (string Day, string[] Ids)[] days) => days.ToDictionary(x => x.Day, x => (IReadOnlyList<string>)x.Ids);

	[Fact]
	public void ATheme_AndAnAwardList_TakeTurns_AndADaysLineupHoldsAllDay()
	{
		var shelf = Full(canon: 9);
		var first = shelf.On(Tuesday);
		Assert.Null(first.Repeats); // nothing kept: nothing to compare
		var days = Days(("2026-12-01", Ids(first)));

		Assert.Equal(Ids(first), Ids(shelf.On(Tuesday.AddHours(3), days))); // today's own doesn't move today's

		var seen = first.Picks.Where(x => x.Slot is LineupSlot.Theme or LineupSlot.Canon).Select(x => x.Collection.Id).ToList();
		for (var d = 1; d <= 3; d++)
		{
			var next = shelf.On(Tuesday.AddDays(d), days);
			var turned = next.Picks.Where(x => x.Slot is LineupSlot.Theme or LineupSlot.Canon).Select(x => x.Collection.Id).ToList();
			Assert.Equal(3, turned.Count);
			Assert.Empty(turned.Intersect(seen)); // none again while others are left
			seen.AddRange(turned);
			days[$"2026-12-{1 + d:D2}"] = Ids(next);
		}
	}

	[Fact]
	public void TheLineupBefore_IsCounted_AndCappedWhileOthersAreLeft_NeverAtTheCostOfItsLength()
	{
		var shelf = Full();
		// everything it can show was shown yesterday, but two themes and an award list
		var all = shelf.Collections.Select(x => x.Id).Except(["keyword:t1", "keyword:t2", "award:a1"]).ToArray();
		var lineup = shelf.On(Tuesday, Days(("2026-11-30", all)));

		Assert.Equal(CollectionLineup.Slots, lineup.Picks.Count);
		Assert.Subset(Ids(lineup).ToHashSet(), new HashSet<string> { "keyword:t1", "keyword:t2", "award:a1" });
		Assert.Equal(new LineupRepeats(10, 7, 5, 1), lineup.Repeats); // Trending and Unfinished series change under one name

		// a small library with nothing else: the same again, not a shorter page
		var small = new Shelf().Add("like:1", SmartCollectionKind.MoreLike).Add("more:1", SmartCollectionKind.MoreFrom).Add("spotlight:1", SmartCollectionKind.Spotlight).Add("keyword:t", SmartCollectionKind.Keyword)
			.Add("award:a", SmartCollectionKind.Award).Add("seasonal:christmas", SmartCollectionKind.Seasonal).Add("pick:short-films", SmartCollectionKind.ShortFilms);
		var again = small.On(Tuesday, Days(("2026-11-29", Ids(small.On(Tuesday)))));
		Assert.Equal(new LineupRepeats(7, 7, 7, 2), again.Repeats);
	}

	[Fact]
	public void ADayTooLongAgo_OrAfterToday_OrDamaged_HoldsNothingBack()
	{
		var shelf = Full();
		var plain = shelf.On(Tuesday);
		var lineup = shelf.On(Tuesday, Days(("2026-11-20", Ids(plain)), ("2026-12-05", Ids(plain)), ("yesterday", Ids(plain)), ("2026-12-01", Ids(plain))));
		Assert.Equal(Ids(plain), Ids(lineup));
		Assert.Null(lineup.Repeats);
	}

	private static Lineup Again(Shelf shelf, params string[] held) =>
		CollectionLineup.Assemble(CollectionLineup.Candidates(shelf.Collections), LineupData.Of(shelf.Index) with { Held = held }, Tuesday);

	/// <summary>The page is made again while it is looked at (award lists, an index): what it shows keeps its place.</summary>
	[Fact]
	public void ALineupMadeAgainInAVisit_KeepsWhatItShows_InItsPlaces()
	{
		var shelf = Full(themes: 6, canon: 0);
		var first = Ids(shelf.On(Tuesday));

		// the award lists come, and more themes
		for (var i = 0; i < 9; i++)
		{
			shelf.Add($"award:a{i}", SmartCollectionKind.Award).Add($"keyword:late{i}", SmartCollectionKind.Keyword);
		}

		Assert.NotEqual(first, Ids(shelf.On(Tuesday))); // on its own the build moves
		var again = Ids(Again(shelf, first));
		Assert.Equal(first, again.Take(first.Length));
		Assert.True(again.Length is <= CollectionLineup.Slots && again.Length >= first.Length);
	}

	[Fact]
	public void AHeldOneThatIsGone_GivesItsPlaceUp_AndTheRestStay()
	{
		var shelf = Full();
		var first = Ids(shelf.On(Tuesday));
		var gone = first.First(x => x.StartsWith("keyword:", StringComparison.Ordinal));
		shelf.Collections.RemoveAll(x => x.Id == gone);

		var again = Ids(Again(shelf, first));

		Assert.DoesNotContain(gone, again);
		Assert.Equal(first.Where(x => x != gone), again.Take(first.Length - 1));
		Assert.Equal(CollectionLineup.Slots, again.Length); // filled
		Assert.Equal(again.Length, again.Distinct().Count());
	}

	[Fact]
	public void TheSpotlightAndTrending_MadeAfterThePage_StillComeIn()
	{
		var shelf = Full(themes: 12, canon: 4);
		var late = shelf.Collections.Where(x => x.Kind is SmartCollectionKind.Spotlight or SmartCollectionKind.Trending).ToList();
		shelf.Collections.RemoveAll(late.Contains);
		var first = Ids(shelf.On(Tuesday));
		Assert.Equal(CollectionLineup.Slots - 1, first.Length); // one place left for the two
		shelf.Collections.AddRange(late);

		var again = Ids(Again(shelf, first));

		Assert.Equal(CollectionLineup.Slots, again.Length);
		Assert.All(late, x => Assert.Contains(x.Id, again));
		Assert.Equal(CollectionLineup.Slots - late.Count, again.Intersect(first).Count());
		Assert.Contains("seasonal:christmas", again);
	}

	[Fact]
	public async Task TheStore_KeepsTheLastDays_PerSignIn_AndNoneAfterASignOut()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-days122-" + Guid.NewGuid().ToString("N"));
		const string server = "http://made-up.example";
		var user = Guid.NewGuid();
		var client = new Mock<Contracts.Services.IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(server);
		client.SetupGet(x => x.UserId).Returns(user);
		using var home = new Services.HomeCache(Path.Combine(folder, "home"), new System.Reactive.Subjects.Subject<Jellyfin.Sdk.WebSockets.IOutboundWebSocketMessage>(), new CoreListLogger<Services.HomeCache>(), TimeProvider.System);
		SmartCollectionStore New() => new(client.Object, home, Path.Combine(folder, "sc"), new CoreListLogger<SmartCollectionStore>());
		var key = Services.HomeCache.FileKey(server, user);
		try
		{
			var store = New();
			await store.SaveCategoryWeek("2026-W50", new CategoryWeek(["micro:a"]), key);
			await store.SaveLineupDay("2026-12-31", ["ahead"], key); // a clock that was ahead
			for (var d = 1; d <= 12; d++)
			{
				await store.SaveLineupDay($"2026-12-{d:D2}", [$"keyword:{d}"], key);
			}

			await store.SaveLineupDay("2026-12-12", ["keyword:x"], "another sign-in");
			var days = await New().LineupDaysAsync(key); // after a restart
			Assert.Equal(Enumerable.Range(5, 8).Select(d => $"2026-12-{d:D2}"), days.Keys.Order());
			Assert.Equal(["keyword:12"], days["2026-12-12"]);
			Assert.Empty(await store.LineupDaysAsync("another sign-in"));
			Assert.Equal(["micro:a"], (await New().CategoryWeeksAsync(key))["2026-W50"].Ids);

			Assert.True(File.Exists(Path.Combine(folder, "sc", key + ".json")));
			var read = (await store.CategoryWeeksAsync(key) as KeptCategoryWeeks)!.ReadAfter;
			await home.Forget(server, user);
			var file = Path.Combine(folder, "sc", key + ".json");
			for (var i = 0; i < 250 && File.Exists(file); i++)
			{
				await Task.Delay(20); // the sign-out deletes the file behind it
			}

			await store.SaveLineupDay("2026-12-13", ["keyword:13"], key, read); // a build that began before the sign-out
			Assert.False(File.Exists(file));
			Assert.Empty(await New().LineupDaysAsync(key));
		}
		finally
		{
			TestFolder.Delete(folder);
		}
	}

	// the weeks in memory: 1.21's store, and 1.22's that keeps the days too
	private class Weeks : ICategoryWeeks
	{
		private readonly Dictionary<string, CategoryWeek> _weeks = new(StringComparer.Ordinal);

		public Task<IReadOnlyDictionary<string, CategoryWeek>> CategoryWeeksAsync(string? of = null) => Task.FromResult<IReadOnlyDictionary<string, CategoryWeek>>(new Dictionary<string, CategoryWeek>(_weeks));

		public Task SaveCategoryWeek(string week, CategoryWeek shown, string? of = null, long? since = null)
		{
			_weeks[week] = shown;
			return Task.CompletedTask;
		}
	}

	private sealed class WeeksAndDays : Weeks, ILineupDays
	{
		private readonly Dictionary<string, IReadOnlyList<string>> _days = new(StringComparer.Ordinal);

		public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> LineupDaysAsync(string? of = null) => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>(_days));

		public Task SaveLineupDay(string day, IReadOnlyList<string> shown, string? of = null, long? since = null)
		{
			_days[day] = shown;
			return Task.CompletedTask;
		}
	}

	/// <summary>
	/// The replay: the page opened once a day for two weeks of December, by the pages' own build on a made-up library of 25,000 films (some
	/// played, awards, a trending list, Christmas), with the store as it was and as it is. How many of each day's ten the day before showed.
	/// </summary>
	[Fact]
	public async Task Replay_TwoWeeks_RepeatLess()
	{
		var random = new Random(122);
		var titles = LibraryShape190.Library(25_000, 4_000);
		for (var i = 0; i < titles.Count; i++)
		{
			var x = titles[i];
			titles[i] = x with { PrimaryTag = "p", Tags = random.Next(300) == 0 ? [.. x.Tags, "christmas"] : x.Tags };
		}

		for (var i = 0; i < 40; i++)
		{
			var at = random.Next(25_000);
			titles[at] = titles[at] with { Played = true, PlayCount = 1, LastPlayed = Tuesday.AddDays(-1 - (i * 2)) };
		}

		var plays = titles.Where(x => x.Kind == IndexKind.Series).Take(12).Select((x, i) => (x.Id, Plays: new SeriesPlays(5 + i, Tuesday.AddDays(-3 - (i * 6))))).ToDictionary(x => x.Id, x => x.Plays);
		var index = LibraryShape190.Index(titles, plays);
		var films = titles.Where(x => x.Kind == IndexKind.Movie).ToList();
		SmartCollection Some(string id, SmartCollectionKind kind) => new(id, kind, id, "", true, [.. Enumerable.Range(0, 30).Select(_ => films[random.Next(films.Count)].Id).Distinct()]);
		List<SmartCollection> extra = [Some(TrendingBuilder.HomeRowId, SmartCollectionKind.Trending), .. Enumerable.Range(0, 9).Select(i => Some($"award:made-up{i}", SmartCollectionKind.Award))];

		async Task<(List<Lineup> Days, List<int> Same)> Run(ICategoryWeeks store)
		{
			var days = new List<Lineup>();
			for (var d = 0; d < 14; d++)
			{
				days.Add((await CollectionLineup.BuildAsync(index, Tuesday.AddDays(d), extra: extra, outside: OutsideListsSnapshot.Empty, weeks: store)).Lineup);
			}

			return (days, [.. days.Skip(1).Zip(days, (now, before) => Ids(now).Intersect(Ids(before)).Count())]);
		}

		var (was, sameBefore) = await Run(new Weeks());
		var (now, sameAfter) = await Run(new WeeksAndDays());
		var text = string.Join(Environment.NewLine,
			$"repeated from the day before, of ten: before {string.Join(" ", sameBefore)} (mean {sameBefore.Average():0.0}, most {sameBefore.Max()}); after {string.Join(" ", sameAfter)} (mean {sameAfter.Average():0.0}, most {sameAfter.Max()})",
			$"different collections in 14 days: before {was.SelectMany(Ids).Distinct().Count()}, after {now.SelectMany(Ids).Distinct().Count()}",
			$"lengths: before {string.Join(" ", was.Select(x => x.Picks.Count))}; after {string.Join(" ", now.Select(x => x.Picks.Count))}",
			$"slots of a day, after: {string.Join(",", now[5].Picks.Select(x => x.Slot))}",
			$"repeated by slot, before: {BySlot(was)}; after: {BySlot(now)}");
		output.WriteLine(text);

		Assert.Equal(was.Select(x => x.Picks.Count), now.Select(x => x.Picks.Count));
		Assert.All(now.Skip(1).Zip(sameAfter), x => Assert.Equal(x.Second, x.First.Repeats!.Repeated)); // the log's count is this one
		Assert.All(now.Skip(1), x => Assert.True(x.Repeats!.Capped <= CollectionLineup.RepeatedMost, $"{x.Repeats}"));
		Assert.True(sameAfter.Average() <= sameBefore.Average() - 2, text);
	}

	private static string BySlot(List<Lineup> days) => string.Join(", ", days.Skip(1).Zip(days, (now, before) => now.Picks.Where(x => Ids(before).Contains(x.Collection.Id)).Select(x => x.Slot))
		.SelectMany(x => x).GroupBy(x => x).OrderBy(x => x.Key).Select(g => $"{g.Key} {g.Count()}"));
}
