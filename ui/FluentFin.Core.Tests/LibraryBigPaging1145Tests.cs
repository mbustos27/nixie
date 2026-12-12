using System.Collections.ObjectModel;
using System.Globalization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.14.5 (libraries of 50,000 to 190,000 titles): 1.14.3's libflow measured, at 190,000, a page's own time on the window growing
/// with the library (12 ms a page under 20,000 titles, 60 ms past 160,000) and the last page holding the window about 1 s. Two parts read
/// every title: the A to Z, read again from the grid's first title on every page, and the Filter menu's lists, made again from every
/// title (with every title counted again) once the last page was in. Now the A to Z reads only from the first title that changed, and the
/// lists are made from the values counted as each title came in.
/// </summary>
public sealed class LibraryBigPaging1145Tests
{
	static LibraryBigPaging1145Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private static readonly BaseItemDto Archive = new() { Id = Guid.NewGuid(), Name = "Archive", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	// the library in the app's own order by title (each page goes in after the titles in, as a server's in the same order)
	private static List<BaseItemDto> InOrder(int count) =>
		[.. LibrarySortBehindTests.Titles(count).OrderBy(x => string.IsNullOrWhiteSpace(x.SortName) ? x.Name : x.SortName, StringComparer.CurrentCulture)];

	// a server whose pages from `holdFrom` on wait for `goOn`; `reached` says the first of them was asked
	private static Mock<IJellyfinClient> Server(IReadOnlyList<BaseItemDto> titles, int holdFrom, TaskCompletionSource<int> reached, TaskCompletionSource goOn)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, start, limit, withTotal, _) =>
			{
				if (start >= holdFrom)
				{
					reached.TrySetResult(start);
					await goOn.Task;
				}

				return LibraryPagesMock.Page(titles, start, limit, withTotal);
			});
		return client;
	}

	private static async Task WaitForItems(UiThread ui, LibraryViewModel vm, int count)
	{
		for (var i = 0; i < 1200 && await ui.Invoke(() => vm.Items.Count) != count; i++)
		{
			await Task.Delay(25);
		}

		Assert.Equal(count, await ui.Invoke(() => vm.Items.Count));
	}

	private static IReadOnlyList<LetterJump> LettersOfTheGrid(LibraryViewModel vm) => LibraryBrowse.Letters(vm.Items.Select(LibraryBrowse.SortKey));

	[Fact]
	public async Task EachPage_ReadsOnlyItsOwnTitlesForTheAToZ_AndTheAToZIsTheWholeGridsAtEveryStep()
	{
		// 1.14.3: every page read the A to Z from the grid's first title: 3 ms a page at 10,000 titles, 50 ms and more past 150,000
		var titles = InOrder(30_000);
		var (reached, goOn) = (new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var client = Server(titles, 15_000, reached, goOn);
		using var ui = new UiThread();
		long read = 0;
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object)
		{
			SortBehindFrom = int.MaxValue, // (every page in its place)
			LetterName = x =>
			{
				read++;
				return LibraryBrowse.SortKey(x);
			},
		});
		await ui.Run(() => vm.OnNavigatedTo(Archive));

		var half = await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
		await WaitForItems(ui, vm, half);
		var (letters, whole, readThen) = await ui.Invoke(() => (vm.Letters, LettersOfTheGrid(vm), Interlocked.Read(ref read)));
		Assert.Equal(whole, letters);
		Assert.NotEmpty(letters);
		Assert.True(readThen <= 2 * half, $"the A to Z read {readThen:N0} titles for {half:N0} in (every title again a page: some {half * 8:N0})");

		goOn.SetResult();
		await await ui.Invoke(() => vm.RestLoaded);
		(letters, whole, readThen) = await ui.Invoke(() => (vm.Letters, LettersOfTheGrid(vm), Interlocked.Read(ref read)));
		Assert.Equal(titles.Count, await ui.Invoke(() => vm.Items.Count));
		Assert.Equal(whole, letters);
		Assert.True(readThen <= 2 * titles.Count, $"the A to Z read {readThen:N0} titles for {titles.Count:N0} (every title again a page: some {titles.Count * 16:N0})");

		// a filter makes the grid anew: the A to Z is the filtered grid's, read from its top
		await ui.Invoke(() =>
		{
			vm.Filter.Unwatched = true;
			return 0;
		});
		(letters, whole) = await ui.Invoke(() => (vm.Letters, LettersOfTheGrid(vm)));
		Assert.Equal(whole, letters);
		Assert.True(await ui.Invoke(() => vm.Items.Count) < titles.Count);
	}

	[Fact]
	public async Task TheLastPage_MakesTheFilterMenusListsFromTheCountedValues_NotFromEveryTitleAgain_AndTheyAreEveryTitlesLists()
	{
		// 1.14.3: once the last page was in, the lists were made from every title again and every title counted again (0.85 s at 190,000)
		var titles = InOrder(20_000);
		var (reached, goOn) = (new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var client = Server(titles, 19_000, reached, goOn);
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { SortBehindFrom = int.MaxValue });
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		var before = await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
		await WaitForItems(ui, vm, before);
		var (countedBefore, talliedBefore) = await ui.Invoke(() => (vm.TitlesCounted, FacetTally.TitlesAddedOnThisThread));

		goOn.SetResult();
		await await ui.Invoke(() => vm.RestLoaded);
		var (facets, unwatched, counted, tallied) = await ui.Invoke(() => (vm.Facets, vm.UnwatchedCount, vm.TitlesCounted, FacetTally.TitlesAddedOnThisThread));
		Assert.True(counted - countedBefore <= 2 * (titles.Count - before), $"the last page counted {counted - countedBefore:N0} titles for {titles.Count - before:N0} new");
		// (the review) and the lists were made from the values counted as titles came in: no tally of every title made again
		Assert.True(tallied - talliedBefore <= titles.Count - before, $"the last page's lists counted {tallied - talliedBefore:N0} titles' values for {titles.Count - before:N0} new");

		// the very lists (values, order, counts) the Filter menu had from every title
		var filter = new LibraryFilter();
		Assert.Equal(OldShape(titles, filter), Shape(facets));
		Assert.Equal(titles.Count(t => t.UserData?.Played != true), unwatched);
	}

	[Fact]
	public async Task ASlowPagesLine_SaysTheAToZsTitlesRead_ACountOnly()
	{
		// (the review) a page that held the window says how many titles the A to Z read: its own as a rule, more where a server's page
		// lands mid-grid, which a real server's log then shows
		var titles = InOrder(5_000);
		var client = Server(titles, int.MaxValue, new TaskCompletionSource<int>(), new TaskCompletionSource());
		var log = new CoreListLogger<LibraryViewModel>();
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object, logger: log) { SortBehindFrom = int.MaxValue, SlowPageMs = 0 });
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		await await ui.Invoke(() => vm.RestLoaded);

		var reads = log.Entries.Where(e => e.Message.StartsWith("[perf] library page held the window", StringComparison.Ordinal))
			.Select(e => System.Text.RegularExpressions.Regex.Match(e.Message, @"^\[perf\] library page held the window \d+ ms: cards made [\d.]+, placed [\d.]+, counted [\d.]+, the bar [\d.]+ ms; the A to Z read (\d+) titles$"))
			.ToList();
		Assert.NotEmpty(reads);
		Assert.All(reads, m => Assert.True(m.Success, "the line ends with the A to Z's titles read"));
		Assert.All(reads, m => Assert.InRange(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 1, titles.Count));
		Assert.True(reads.Sum(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) <= titles.Count, "pages in order: each read its own titles");
		Assert.DoesNotContain(log.Entries, e => e.Message.StartsWith("[perf] library page held", StringComparison.Ordinal) && titles.Any(t => e.Message.Contains(t.Name!, StringComparison.Ordinal)));
	}

	[Fact]
	public async Task TheLastPage_WithAFilterOn_CountsAgainstTheOtherFilters_AsEver()
	{
		var titles = InOrder(12_000);
		var (reached, goOn) = (new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var client = Server(titles, 11_000, reached, goOn);
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { SortBehindFrom = int.MaxValue });
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
		await ui.Invoke(() =>
		{
			vm.Filter.Genres.Add("Drama");
			return 0;
		});

		goOn.SetResult();
		await await ui.Invoke(() => vm.RestLoaded);
		var facets = await ui.Invoke(() => vm.Facets);
		bool Drama(BaseItemDto t) => t.Genres?.Contains("Drama") == true;
		var ratings = facets.Single(f => f.Group == FilterGroup.Ratings).Options.ToDictionary(o => o.Value, o => o.Count);
		Assert.Equal(titles.Count(t => Drama(t) && t.OfficialRating == "PG"), ratings["PG"]);
		var genres = facets.Single(f => f.Group == FilterGroup.Genres).Options.ToDictionary(o => o.Value, o => o.Count);
		Assert.Equal(titles.Count(t => t.Genres?.Contains("Comedy") == true), genres["Comedy"]); // (its own kind's filter not applied)
		Assert.Equal(titles.Count(Drama), await ui.Invoke(() => vm.Items.Count));
	}

	[Fact]
	public void TheListsFromATally_AreTheListsFromTheTitles_ForBlankRepeatedAndPickedValues()
	{
		var titles = new List<BaseItemDto>
		{
			new() { Genres = ["Drama", "Drama", " ", "Comedy"], Tags = ["kept", "Kept", "kept"], ProductionYear = 1999, OfficialRating = "PG" },
			new() { Genres = ["drama"], Tags = null, ProductionYear = 0, OfficialRating = " " },
			new() { Genres = null, Tags = [""], ProductionYear = null, OfficialRating = null },
			new() { Genres = ["Comedy"], Tags = ["Kept"], ProductionYear = 2024, OfficialRating = "PG" },
			new() { Genres = ["Été", "Ete"], ProductionYear = 1999, OfficialRating = "R" },
		};
		var filter = new LibraryFilter();
		filter.Genres.Add("Western"); // a picked value no title has: listed, ticked, 0
		filter.Years.Add("1999");
		var tally = new FacetTally();
		foreach (var title in titles)
		{
			tally.Add(BaseItemViewModel.FromDto(title));
		}

		Assert.Equal(titles.Count, tally.Titles);
		Assert.Equal(OldShape(titles, filter), Shape(FilterFacet.From(tally, filter)));
		Assert.Equal(OldShape(titles, filter), Shape(FilterFacet.From(titles, filter)));
		Assert.Equal(["Genres:Comedy=2", "Genres:Drama=1", "Genres:drama=1", "Genres:Ete=1", "Genres:Été=1", "Genres:Western=0"],
			Shape(FilterFacet.From(tally, filter)).Where(x => x.StartsWith("Genres:", StringComparison.Ordinal)));
		tally.Clear();
		Assert.Equal(0, tally.Titles);
		Assert.Empty(tally.Genres);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	public void LetterRuns_AfterAnyChange_AreTheWholeListsLetters_AndReadOnlyFromTheChange(int seed)
	{
		// the grid's list changes as a library's do: pages after the last title, a few titles in among them, titles gone, moves, anew
		var random = new Random(seed);
		string[] names = ["10 Things", "Alien", "amélie", "Brazil", "Ébène", "Zodiac", "'Til Death", "Øresund", "東京", "Æon", "beta", "#1", "Casablanca"];
		var list = new ObservableCollection<string>();
		var runs = new LetterRuns();
		var changedFrom = 0;
		list.CollectionChanged += (_, e) => changedFrom = Math.Min(changedFrom, e.Action switch
		{
			System.Collections.Specialized.NotifyCollectionChangedAction.Add => e.NewStartingIndex,
			System.Collections.Specialized.NotifyCollectionChangedAction.Remove => e.OldStartingIndex,
			System.Collections.Specialized.NotifyCollectionChangedAction.Move => Math.Min(e.OldStartingIndex, e.NewStartingIndex),
			System.Collections.Specialized.NotifyCollectionChangedAction.Replace => e.NewStartingIndex,
			_ => 0,
		});

		for (var step = 0; step < 400; step++)
		{
			var name = names[random.Next(names.Length)];
			switch (random.Next(10))
			{
				case < 5:
					for (var i = random.Next(1, 30); i > 0; i--)
					{
						list.Add(names[random.Next(names.Length)]);
					}

					break;
				case 5 or 6:
					list.Insert(random.Next(list.Count + 1), name);
					break;
				case 7 when list.Count > 0:
					list.RemoveAt(random.Next(list.Count));
					break;
				case 8 when list.Count > 1:
					list.Move(random.Next(list.Count), random.Next(list.Count));
					break;
				case 9 when random.Next(8) == 0:
					list.Clear();
					break;
			}

			var readBefore = runs.TitlesRead;
			var from = Math.Min(changedFrom, list.Count);
			var jumps = runs.Update(list, x => x, changedFrom);
			changedFrom = int.MaxValue;
			Assert.Equal(LibraryBrowse.Letters(list), jumps);
			Assert.True(runs.TitlesRead - readBefore <= list.Count - from, $"step {step}: read {runs.TitlesRead - readBefore} from {from} of {list.Count}");
		}

		// nothing changed: the same jumps, the same list, nothing read
		var same = runs.Update(list, x => x, int.MaxValue);
		var read = runs.TitlesRead;
		Assert.Same(same, runs.Update(list, x => x, int.MaxValue));
		Assert.Equal(read, runs.TitlesRead);
	}

	[Fact]
	public void TheGridsList_SaysTheFirstPlaceThatChanged_APageAfterTheLastAFoldAfterTheFirstOnesAndAnythingElse()
	{
		var titles = Enumerable.Range(0, 100).Select(i => BaseItemViewModel.FromDto(new BaseItemDto { Id = Guid.NewGuid(), Name = $"t{i:000}" })).ToList();
		var shown = new ShownItems();
		Assert.Equal(0, shown.TakeChangedFrom()); // (new: everything to read)
		Assert.Equal(int.MaxValue, shown.TakeChangedFrom());
		shown.ResetTo(titles[..50]);
		Assert.Equal(0, shown.TakeChangedFrom());
		shown.InsertSorted(titles[50..60], comparer: null); // a page after the last
		Assert.Equal(50, shown.TakeChangedFrom());
		shown.ResetTo([.. titles[..40], titles[99], .. titles[40..60]]); // a fold: the first 40 as they were
		Assert.Equal(40, shown.TakeChangedFrom());
		shown.ResetTo([.. titles[..30]]); // the same first ones, fewer
		Assert.Equal(30, shown.TakeChangedFrom());
		shown.ResetTo([.. titles[..30]]); // nothing changed
		Assert.Equal(int.MaxValue, shown.TakeChangedFrom());
		shown.RemoveAt(12);
		shown.Move(20, 5);
		Assert.Equal(5, shown.TakeChangedFrom());
		shown[25] = titles[98];
		Assert.Equal(25, shown.TakeChangedFrom());
		shown.Clear();
		Assert.Equal(0, shown.TakeChangedFrom());
	}

	// what a Filter menu shows: each list's kind, and each value with its count, in order
	private static List<string> Shape(IReadOnlyList<FilterFacet> facets) =>
		[.. facets.SelectMany(f => f.Options.Select(o => $"{f.Group}:{o.Value}={o.Count}"))];

	// 1.14.4's FilterFacet.From, kept here as the measure of the lists' shape (each list's kind, each value with its count, in order)
	private static List<string> OldShape(IReadOnlyList<BaseItemDto> items, LibraryFilter filter)
	{
		var shape = new List<string>();

		void Add(FilterGroup group, IEnumerable<string> values, ObservableCollection<string> picked, bool newestFirst = false)
		{
			var had = values.Where(v => !string.IsNullOrWhiteSpace(v)).GroupBy(v => v, StringComparer.Ordinal).Select(g => (Value: g.Key, Count: g.Count())).ToList();
			var have = had.Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
			var counted = had.Concat(picked.Where(p => !string.IsNullOrWhiteSpace(p) && !have.Contains(p)).Distinct(StringComparer.Ordinal).Select(p => (Value: p, Count: 0)));
			counted = newestFirst ? counted.OrderByDescending(x => x.Value, StringComparer.Ordinal) : counted.OrderBy(x => x.Value, StringComparer.CurrentCultureIgnoreCase);
			shape.AddRange(counted.Select(x => $"{group}:{x.Value}={x.Count}"));
		}

		Add(FilterGroup.Genres, items.SelectMany(x => (x.Genres ?? []).Distinct()), filter.Genres);
		Add(FilterGroup.Years, items.Where(x => x.ProductionYear is > 0).Select(x => x.ProductionYear!.Value.ToString(CultureInfo.InvariantCulture)), filter.Years, newestFirst: true);
		Add(FilterGroup.Ratings, items.Select(x => x.OfficialRating ?? ""), filter.OfficialRatings);
		Add(FilterGroup.Tags, items.SelectMany(x => (x.Tags ?? []).Distinct()), filter.Tags);
		return shape;
	}
}
