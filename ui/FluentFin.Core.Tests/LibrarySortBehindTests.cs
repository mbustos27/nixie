using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.5 (the owner, 2026-12-08: the window froze for about 35 s right after a sort was picked on a library page, Editorial, a
/// native Silo sign-in, 191,000 titles in the library index). Two causes, both on the window's thread: the sort itself (0.7 to 1.7 s for
/// 190,000 titles), and, the library still loading, every later page: read by title, its thousand titles went all through the new order
/// one by one, and Editorial made every line of the grid again, page after page (the window stopped answering for 1 to 3 s every 2 s
/// from 30,000 titles on). Now a big library is sorted behind the window, the later pages are folded into its order behind it a few at
/// once, and the grid hears each fold as one change.
/// </summary>
public sealed class LibrarySortBehindTests
{
	static LibrarySortBehindTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private static readonly BaseItemDto Archive = new() { Id = Guid.NewGuid(), Name = "Archive", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	private static readonly string[] Ratings = ["PG", "R", "PG-13", " "];
	private static readonly string[] GenreList = ["Drama", "Comedy", "Drama"];

	private static readonly string[] Words = ["Harbor", "engine", "Été", "Lantern", "orchard", "Ångström", "Station", "the", "A", "Night", "Œuvre", "Day", "9", "Zoë", "#1", "Dž"];

	/// <summary>
	/// A library as a server sends it (by title): names in several cases, accents and signs, ties on every key (the same date, rating and
	/// year for many), titles with none of them, and the same name twice.
	/// </summary>
	private static List<BaseItemDto> Titles(int count, int seed = 7)
	{
		var random = new Random(seed);
		var day = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
		var titles = new List<BaseItemDto>(count);
		for (var i = 0; i < count; i++)
		{
			var name = i % 97 == 0 ? "Same Name" : $"{Words[random.Next(Words.Length)]} {Words[random.Next(Words.Length)]} {random.Next(1000)}";
			titles.Add(new BaseItemDto
			{
				Id = Guid.NewGuid(),
				Name = name,
				SortName = i % 5 == 0 ? null : name.ToLowerInvariant(),
				Type = BaseItemDto_Type.Movie,
				DateCreated = i % 11 == 0 ? null : day.AddHours(-random.Next(0, 2_000)),
				PremiereDate = i % 13 == 0 ? null : day.AddDays(-random.Next(0, 300)),
				CommunityRating = i % 7 == 0 ? null : random.Next(0, 20) / 2f,
				CriticRating = i % 9 == 0 ? null : random.Next(0, 10) * 10,
				OfficialRating = i % 4 == 0 ? null : Ratings[random.Next(4)],
				ProductionYear = i % 6 == 0 ? null : 1990 + random.Next(0, 30),
				RunTimeTicks = i % 8 == 0 ? null : random.Next(60, 100) * 600_000_000L,
				Genres = i % 3 == 0 ? [] : [.. GenreList[..(1 + random.Next(3))]],
				Tags = i % 10 == 0 ? ["Kept", "Kept"] : [],
				UserData = new UserItemDataDto
				{
					Played = random.Next(3) == 0,
					PlayCount = random.Next(0, 3),
					IsFavorite = random.Next(5) == 0,
					LastPlayedDate = random.Next(2) == 0 ? null : day.AddHours(-random.Next(0, 500)),
				},
			});
		}

		return [.. titles.OrderBy(x => x.SortName ?? x.Name, StringComparer.Ordinal)];
	}

	private static Mock<IJellyfinClient> Server(IReadOnlyList<BaseItemDto> titles, TimeSpan perPage = default)
	{
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, start, limit, withTotal, _) =>
			{
				if (start > 0 && perPage > TimeSpan.Zero)
				{
					await Task.Delay(perPage); // (each later page comes back to the window's thread on its own, as in the app)
				}

				return LibraryPagesMock.Page(titles, start, limit, withTotal);
			});
		return client;
	}

	private static async Task<LibraryViewModel> Loaded(UiThread ui, IReadOnlyList<BaseItemDto> titles, ILogger<LibraryViewModel>? log = null, Action<LibraryViewModel>? set = null)
	{
		var client = Server(titles);
		var vm = await ui.Invoke(() =>
		{
			var made = new LibraryViewModel(client.Object, logger: log);
			set?.Invoke(made);
			return made;
		});
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		await await ui.Invoke(() => vm.RestLoaded);
		await await ui.Invoke(() => vm.Sorted);
		Assert.Equal(titles.Count, await ui.Invoke(() => vm.Items.Count));
		return vm;
	}

	[Fact]
	public async Task ASortPicked_OnALibraryOf60000Titles_LeavesTheWindowAtOnce_AndTheGridShowsTheNewOrderAfter()
	{
		var titles = Titles(60_000);
		using var ui = new UiThread();
		var vm = await Loaded(ui, titles);
		var first = await ui.Invoke(() => vm.Items[0]);

		foreach (var (key, order) in new[] { (ItemSortBy.DateCreated, SortOrder.Descending), (ItemSortBy.CommunityRating, SortOrder.Descending), (ItemSortBy.Name, SortOrder.Descending) })
		{
			// the pick on the window's thread: the sort was all of it (0.7 to 1.7 s for 190,000 titles), now none of it
			var (held, shownAtOnce) = await ui.Invoke(() =>
			{
				var watch = Stopwatch.StartNew();
				vm.SetSort(key, order);
				return (watch.ElapsedMilliseconds, vm.Items[0]);
			});
			Assert.True(held < 100, $"{key}: the pick held the window {held} ms");
			Assert.Same(first, shownAtOnce); // the grid as it was until the new order lands (never half made)

			await await ui.Invoke(() => vm.Sorted);
			var shown = await ui.Invoke(() => vm.Items.ToList());
			Assert.Equal(titles.Count, shown.Count);
			first = shown[0];
		}
	}

	public static TheoryData<ItemSortBy, SortOrder> EveryKey()
	{
		var data = new TheoryData<ItemSortBy, SortOrder>();
		foreach (var key in LibraryBrowse.SortKeysWith(watchlist: false, myRating: false))
		{
			data.Add(key, SortOrder.Ascending);
			data.Add(key, SortOrder.Descending);
		}

		return data;
	}

	[Theory]
	[MemberData(nameof(EveryKey))]
	public async Task EveryKeyOfTheSortMenu_MadeBehindTheWindow_IsTheVeryOrderTheWindowMade(ItemSortBy key, SortOrder order)
	{
		// the same 6,000 titles, sorted on the window (as ever, under SortBehindFrom) and behind it: the same grid, title for title
		var titles = Titles(6_000, seed: (int)key + 1);
		using var ui = new UiThread();
		var onWindow = await Loaded(ui, titles, set: x => x.SortBehindFrom = int.MaxValue);
		var behind = await Loaded(ui, titles);

		var (madeOnWindow, sortingBehind) = await ui.Invoke(() =>
		{
			onWindow.SetSort(key, order);
			behind.SetSort(key, order);
			return (onWindow.IsSorting, behind.IsSorting);
		});
		Assert.False(madeOnWindow);
		Assert.True(sortingBehind || (key, order) == (ItemSortBy.Name, SortOrder.Ascending)); // (by title A to Z is the order it has)
		await await ui.Invoke(() => behind.Sorted);

		var expected = await ui.Invoke(() => onWindow.Items.Select(x => x.Id).ToList());
		var actual = await ui.Invoke(() => behind.Items.Select(x => x.Id).ToList());
		Assert.Equal(expected, actual);

		// a filter then: the order kept, only filtered (no sort), the same titles as the window's
		await ui.Invoke(() =>
		{
			onWindow.Filter.Unwatched = true;
			behind.Filter.Unwatched = true;
			return 0;
		});
		Assert.False(await ui.Invoke(() => behind.IsSorting));
		Assert.Equal(await ui.Invoke(() => onWindow.Items.Select(x => x.Id).ToList()), await ui.Invoke(() => behind.Items.Select(x => x.Id).ToList()));
	}

	[Fact]
	public void LibrarySort_ComparesText_AsTheWindowsCultureDoes_NotTheThreadItRunsOn()
	{
		var names = new[] { "zebra", "Äpfel", "apple", "Ångström", "Zoë", "école", "Eagle", "ß", "ss", "Œuvre", "oeuvre", "#1", "9", "Dž", "dz", "zz top" };
		var titles = names.Select(n => new BaseItemViewModel { Id = Guid.NewGuid(), Name = n }).ToList();
		var comparer = DynamicData.Binding.SortExpressionComparer<BaseItemViewModel>.Ascending(LibraryBrowse.SortKey).ThenByAscending(x => x.Id ?? Guid.Empty);
		foreach (var culture in new[] { "en-US", "sv-SE", "de-DE", "tr-TR" })
		{
			var ui = CultureInfo.GetCultureInfo(culture);
			var was = CultureInfo.CurrentCulture;
			List<BaseItemViewModel> expected, firstOrdered;
			CultureInfo.CurrentCulture = ui;
			try
			{
				expected = [.. titles.Order(comparer)];
				firstOrdered = [.. titles.Take(8).Order(comparer)];
			}
			finally
			{
				CultureInfo.CurrentCulture = was;
			}

			// on another thread, in another culture (the invariant): the whole sort, and later titles folded into an order (in Swedish,
			// "zz top" goes before Ångström; compared in the invariant culture it went after Äpfel, at the end)
			var (sorted, folded) = Task.Run(() =>
			{
				CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
				return (LibrarySort.Sorted(titles, comparer, ui)!, LibrarySort.Folded(firstOrdered, titles.Skip(8).ToList(), comparer, ui)!);
			}).Result;
			Assert.Equal(expected.Select(x => x.Name), sorted.Select(x => x.Name));
			Assert.Equal(expected.Select(x => x.Name), folded.Select(x => x.Name));
		}
	}

	[Fact]
	public async Task PagesThatComeAfterASortTheServerDoesntReadIn_ReachTheGridAFewAtOnce_NotATitleAtATime()
	{
		// a library still loading (pages by title) when Date added is picked: each page's titles go all through the new order
		var titles = Titles(30_000);
		var client = Server(titles, perPage: TimeSpan.FromMilliseconds(5));
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { SortBehindFrom = 500, FoldGap = TimeSpan.Zero, FoldGapPerTitle = TimeSpan.Zero });
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		var changes = new List<NotifyCollectionChangedAction>();
		var fromPages = 0;
		await ui.Invoke(() =>
		{
			((INotifyCollectionChanged)vm.Items).CollectionChanged += (_, e) =>
			{
				changes.Add(e.Action);
				fromPages += vm.UpdatingFromPage ? 1 : 0;
			};
			vm.UpdateSortBy(ItemSortBy.DateCreated);
			return vm.IsLoadingMore;
		});

		await await ui.Invoke(() => vm.RestLoaded);
		var (count, loading, sorting, shown) = await ui.Invoke(() => (vm.Items.Count, vm.IsLoadingMore, vm.IsSorting, vm.Items.ToList()));

		// every page in when RestLoaded ends: the grid holds every title, newest first
		Assert.False(loading);
		Assert.False(sorting);
		Assert.Equal(titles.Count, count);
		Assert.True(shown.Zip(shown.Skip(1)).All(p => (p.First.DateCreated ?? DateTimeOffset.MinValue) >= (p.Second.DateCreated ?? DateTimeOffset.MinValue)));

		// one change a fold (and a few one by one before SortBehindFrom), not one a title (some 29,000 before)
		Assert.True(changes.Count < 600, $"{changes.Count} changes to the grid ({changes.Count(x => x == NotifyCollectionChangedAction.Reset)} at once)");
		Assert.Contains(NotifyCollectionChangedAction.Reset, changes);
		Assert.True(fromPages > 0); // a fold is the pages' (the place and the keyboard kept, the count not read out)

		// each fold counted the titles it folded in for the Filter menu, not every title again (100 to 350 ms of the window a fold at
		// 190,000 titles); the end of the load counts them all once more
		var counted = await ui.Invoke(() => vm.TitlesCounted);
		Assert.True(counted < 3 * titles.Count, $"{counted:N0} titles counted for {titles.Count:N0}");
	}

	[Fact]
	public async Task ALongLoadInAnOrderTheServerDoesntReadIn_RedrawsTheGridAFewTimes_NotEveryCoupleOfSeconds()
	{
		// each fold redraws the cards in view (Editorial's lines: 0.5 to 2 s in a dev build); a fold every second or two held the window
		// most of the time while a big library loaded. The wait doubles at each fold: a load 40 times the first wait folds some 6 times
		var titles = Titles(30_000);
		var client = Server(titles, perPage: TimeSpan.FromMilliseconds(60));
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { SortBehindFrom = 500, FoldGap = TimeSpan.FromMilliseconds(40), FoldGapPerTitle = TimeSpan.Zero });
		Assert.Equal((TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(160), TimeSpan.FromSeconds(30)), (vm.FoldWait(0, 0), vm.FoldWait(2, 0), vm.FoldWait(60, 0)));
		Assert.Equal(TimeSpan.FromSeconds(2 + 3), await ui.Invoke(() => new LibraryViewModel(client.Object).FoldWait(0, 150_000))); // (the app's: 2 s, and 0.02 ms a title)
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		var folds = 0;
		var started = Stopwatch.StartNew();
		await ui.Invoke(() =>
		{
			((INotifyCollectionChanged)vm.Items).CollectionChanged += (_, e) => folds += e.Action == NotifyCollectionChangedAction.Reset && vm.UpdatingFromPage ? 1 : 0;
			vm.UpdateSortBy(ItemSortBy.DateCreated);
			return 0;
		});

		await await ui.Invoke(() => vm.RestLoaded);
		var took = started.Elapsed;
		Assert.Equal(titles.Count, await ui.Invoke(() => vm.Items.Count));
		// (a fold every 40 ms: one a page, some 30; doubling: log2 of the load over 40 ms, and the last page's)
		var most = (int)Math.Ceiling(Math.Log2(Math.Max(2, took.TotalMilliseconds / 40))) + 2;
		Assert.True(folds <= most, $"{folds} folds in {took.TotalMilliseconds:F0} ms (at most {most})");
		Assert.True(folds >= 2, $"{folds} folds"); // (they do come while it loads)
	}

	[Fact]
	public async Task APagesTitles_AreAddedToTheFilterMenusCounts_NotEveryTitleCountedAgain_AndTheCountsStayRight()
	{
		// a library loading in its own order: each page counted every title for the Filter menu again (100 to 350 ms of the window a
		// page at 190,000 titles); now only its own titles, against the filters on, and every title again when a filter changes
		var titles = Titles(16_000);
		var (reachedFirst, goOnFirst) = (new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var (reachedSecond, goOnSecond) = (new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, start, limit, withTotal, _) =>
			{
				if (start >= 12_000)
				{
					reachedSecond.TrySetResult(start);
					await goOnSecond.Task;
				}
				else if (start >= 8_000)
				{
					reachedFirst.TrySetResult(start);
					await goOnFirst.Task;
				}

				return LibraryPagesMock.Page(titles, start, limit, withTotal);
			});
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { SortBehindFrom = int.MaxValue }); // (every page in its place)
		await ui.Run(() => vm.OnNavigatedTo(Archive));

		static int CountOf(LibraryViewModel vm, FilterGroup group, string value) => vm.Facets.Single(f => f.Group == group).Options.Single(o => o.Value == value).Count;
		static bool Has(BaseItemDto title, string genre) => title.Genres?.Contains(genre) == true;
		// the pages before the first wait: counted once each
		var first = await reachedFirst.Task.WaitAsync(TimeSpan.FromSeconds(60));
		for (var i = 0; i < 600 && await ui.Invoke(() => vm.Items.Count) != first; i++)
		{
			await Task.Delay(50);
		}

		var (drama, pg, unwatched, counted) = await ui.Invoke(() => (CountOf(vm, FilterGroup.Genres, "Drama"), CountOf(vm, FilterGroup.Ratings, "PG"), vm.UnwatchedCount, vm.TitlesCounted));
		var inFirst = titles.Take(first).ToList();
		Assert.Equal(inFirst.Count(t => Has(t, "Drama")), drama);
		Assert.Equal(inFirst.Count(t => t.OfficialRating == "PG"), pg);
		Assert.Equal(inFirst.Count(t => t.UserData?.Played != true), unwatched);
		Assert.True(counted <= 2 * first, $"{counted:N0} titles counted for {first:N0} in (every title again a page: some {first * 4:N0})");

		// Drama ticked while the library loads: every title counted again under it, then each page's own
		await ui.Invoke(() =>
		{
			vm.Filter.Genres.Add("Drama");
			return 0;
		});
		goOnFirst.SetResult();
		var second = await reachedSecond.Task.WaitAsync(TimeSpan.FromSeconds(60));
		var inSecond = titles.Take(second).ToList();
		var dramaShown = inSecond.Count(t => Has(t, "Drama"));
		for (var i = 0; i < 600 && await ui.Invoke(() => vm.Items.Count) != dramaShown; i++)
		{
			await Task.Delay(50);
		}

		(drama, pg, unwatched, counted) = await ui.Invoke(() => (CountOf(vm, FilterGroup.Genres, "Drama"), CountOf(vm, FilterGroup.Ratings, "PG"), vm.UnwatchedCount, vm.TitlesCounted));
		Assert.Equal(inSecond.Count(t => Has(t, "Drama")), drama); // (a genre's count, against the other filters)
		Assert.Equal(inSecond.Count(t => Has(t, "Drama") && t.OfficialRating == "PG"), pg);
		Assert.Equal(inSecond.Count(t => Has(t, "Drama") && t.UserData?.Played != true), unwatched);
		Assert.True(counted <= (2 * first) + second, $"{counted:N0} titles counted for {second:N0} in");

		goOnSecond.SetResult();
		await await ui.Invoke(() => vm.RestLoaded);
		(drama, pg, unwatched, _) = await ui.Invoke(() => (CountOf(vm, FilterGroup.Genres, "Drama"), CountOf(vm, FilterGroup.Ratings, "PG"), vm.UnwatchedCount, vm.TitlesCounted));
		Assert.Equal((titles.Count(t => Has(t, "Drama")), titles.Count(t => Has(t, "Drama") && t.OfficialRating == "PG"), titles.Count(t => Has(t, "Drama") && t.UserData?.Played != true)),
			(drama, pg, unwatched));
	}

	[Fact]
	public void TheGridsListSaidAnew_IsCopiedAtOnce_NotATitleAtATime()
	{
		// 190,000 titles put one by one into the grid's list took the window 5 to 35 ms at each sort and fold
		var titles = Enumerable.Range(0, 190_000).Select(i => BaseItemViewModel.FromDto(new BaseItemDto { Id = Guid.NewGuid(), Name = $"t{i}" })).ToList();
		var shown = new ShownItems();
		var resets = 0;
		shown.CollectionChanged += (_, e) => resets += e.Action == NotifyCollectionChangedAction.Reset ? 1 : 0;
		var oneByOne = new System.Collections.ObjectModel.Collection<BaseItemViewModel>();
		var (copy, loop) = (double.MaxValue, double.MaxValue);
		for (var round = 0; round < 5; round++)
		{
			var watch = Stopwatch.StartNew();
			shown.ResetTo(titles);
			copy = Math.Min(copy, watch.Elapsed.TotalMilliseconds);
			watch.Restart();
			oneByOne.Clear();
			foreach (var title in (IReadOnlyList<BaseItemViewModel>)titles)
			{
				oneByOne.Add(title);
			}

			loop = Math.Min(loop, watch.Elapsed.TotalMilliseconds);
		}

		Assert.True(copy * 3 < loop, $"the list said anew in {copy:F2} ms; one by one {loop:F2} ms");
		Assert.Equal(5, resets);
		Assert.Equal(titles, shown);
	}

	[Fact]
	public async Task ASort_IsInTheLog_AtTheNormalLevel_WithItsCountAndTime_OnceAPick_AndNoTitle()
	{
		var titles = Titles(6_000);
		var log = new CoreListLogger<LibraryViewModel>();
		using var ui = new UiThread();
		var vm = await Loaded(ui, titles, log);
		await ui.Invoke(() =>
		{
			vm.UpdateSortBy(ItemSortBy.DateCreated); // (a key and its direction: one new order, one sort)
			return 0;
		});
		await await ui.Invoke(() => vm.Sorted);

		var sorted = Assert.Single(log.Entries, e => e.Message.StartsWith("[library] sorted by", StringComparison.Ordinal));
		Assert.Equal(LogLevel.Information, sorted.Level);
		Assert.Matches(@"^\[library\] sorted by Date added · newest first: 6000 titles in \d+ ms \(\d+ ms of it on the window\)$", sorted.Message);
		Assert.DoesNotContain(titles, t => sorted.Message.Contains(t.Name!, StringComparison.Ordinal));
	}

	[Fact]
	public async Task APick_IsOneNewOrder_NotOneForTheKeyAndOneForItsDirection()
	{
		// Date added picked: its direction (newest first) and the key are set together; each was a sort of its own, the first for nothing
		var titles = Titles(300);
		var log = new CoreListLogger<LibraryViewModel>();
		using var ui = new UiThread();
		var vm = await Loaded(ui, titles, log);
		var orders = 0;
		await ui.Invoke(() =>
		{
			((INotifyCollectionChanged)vm.Items).CollectionChanged += (_, _) => orders++;
			vm.UpdateSortBy(ItemSortBy.DateCreated);
			return 0;
		});

		Assert.Single(log.Entries, e => e.Message.StartsWith("[library] sorted by Date added · newest first: 300 titles", StringComparison.Ordinal));
		Assert.DoesNotContain(log.Entries, e => e.Message.StartsWith("[library] sorted by Title · Z to A", StringComparison.Ordinal));
		Assert.Equal(1, orders); // (the grid said anew once)
	}

	[Fact]
	public void EditorialLines_APageThatChangesNearlyEveryLine_IsSaidOnce_AFewChangedLinesOneByOne()
	{
		var items = Enumerable.Range(0, 12_000).Select(i => new BaseItemViewModel { Id = Guid.NewGuid(), Name = $"Film {i}" }).ToList();
		var lines = new EditorialLines();
		lines.ResetTo(Rows(items));
		var said = new List<NotifyCollectionChangedAction>();
		lines.CollectionChanged += (_, e) => said.Add(e.Action);

		// a page whose titles went all through the order: every row shifts
		var shifted = items.Prepend(new BaseItemViewModel { Id = Guid.NewGuid(), Name = "New" }).ToList();
		lines.PageTo(Rows(shifted), Same);
		Assert.Equal([NotifyCollectionChangedAction.Reset], said);
		Assert.Equal(Rows(shifted), lines, Same);

		// a page that came after the last title: only the last row and the new one, as ever (each row it left stays drawn)
		said.Clear();
		var appended = shifted.Concat(Enumerable.Range(0, 15).Select(i => new BaseItemViewModel { Id = Guid.NewGuid(), Name = $"Late {i}" })).ToList();
		lines.PageTo(Rows(appended), Same);
		Assert.Equal([NotifyCollectionChangedAction.Replace, NotifyCollectionChangedAction.Add], said);
		Assert.Equal(Rows(appended), lines, Same);

		// a whole page in the library's own order (1,000 titles, 84 new rows after the last): added, not every row said anew (each row in
		// view was drawn again at every page while a big library loaded, its posters made again and again)
		said.Clear();
		var page = appended.Concat(Enumerable.Range(0, 1_000).Select(i => new BaseItemViewModel { Id = Guid.NewGuid(), Name = $"Page {i}" })).ToList();
		lines.PageTo(Rows(page), Same);
		Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, said);
		Assert.True(said.Count(x => x == NotifyCollectionChangedAction.Replace) <= 1);
		Assert.Equal(Rows(page).Count - Rows(appended).Count, said.Count(x => x == NotifyCollectionChangedAction.Add));
		Assert.Equal(Rows(page), lines, Same);

		static List<EditorialLibraryLine> Rows(List<BaseItemViewModel> titles) =>
			[.. titles.Chunk(12).Select((row, i) => new EditorialRowLine([.. row], i * 12, "", titles.Count))];

		static bool Same(EditorialLibraryLine a, EditorialLibraryLine b) =>
			a is EditorialRowLine x && b is EditorialRowLine y && x.FirstIndex == y.FirstIndex && x.Items.SequenceEqual(y.Items);
	}

	[Fact]
	public void TheFilterMenusCounts_EachValueOnceATitle_MadeWithNothingForEachTitle()
	{
		var titles = Titles(10_000).Select(BaseItemViewModel.FromDto).ToList();
		var filter = new LibraryFilter();
		var facets = FilterFacet.From([.. titles.Select(x => x.Dto)], filter);
		foreach (var facet in facets)
		{
			facet.Recount(titles, filter); // (warmed: the dictionary's code, the years' texts)
		}

		var before = GC.GetAllocatedBytesForCurrentThread();
		foreach (var facet in facets)
		{
			facet.Recount(titles, filter);
		}

		var made = GC.GetAllocatedBytesForCurrentThread() - before;
		// a Distinct for each title's genres, a text for each one's year: over 2 MB for these 10,000 titles before
		Assert.True(made < 200_000, $"{made:N0} bytes made");

		// the counts as ever: a genre listed twice is one; a blank rating is none; the year as the menu writes it
		var genres = facets.Single(f => f.Group == FilterGroup.Genres).Options.ToDictionary(o => o.Value, o => o.Count);
		Assert.Equal(titles.Count(t => t.Genres.Contains("Drama")), genres["Drama"]);
		Assert.Equal(titles.Count(t => t.Genres.Contains("Comedy")), genres["Comedy"]);
		var tags = facets.Single(f => f.Group == FilterGroup.Tags).Options.Single();
		Assert.Equal(("Kept", titles.Count(t => t.Tags.Contains("Kept"))), (tags.Value, tags.Count));
		var ratings = facets.Single(f => f.Group == FilterGroup.Ratings).Options.ToDictionary(o => o.Value, o => o.Count);
		Assert.Equal(titles.Count(t => t.OfficialRating == "PG"), ratings["PG"]);
		var years = facets.Single(f => f.Group == FilterGroup.Years).Options.ToDictionary(o => o.Value, o => o.Count);
		Assert.Equal(titles.Count(t => t.ProductionYear == 2001), years["2001"]);
	}

	[Fact]
	public void TheLetterATitleFilesUnder_MakesNothing_ForATitleThatStartsWithAnAsciiCharacter()
	{
		var names = Enumerable.Range(0, 2_000).Select(i => $"{(char)(' ' + 1 + (i % 94))}title {i}").ToList();
		foreach (var name in names)
		{
			LibraryBrowse.LetterOf(name);
		}

		var before = GC.GetAllocatedBytesForCurrentThread();
		var letters = names.Select(LibraryBrowse.LetterOf).ToList();
		var made = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.True(made < 40_000, $"{made:N0} bytes made"); // (the list of answers aside: a trimmed, normalized text for each before)

		// the same answers as ever
		Assert.Equal("M", LibraryBrowse.LetterOf("  matrix"));
		Assert.Equal("#", LibraryBrowse.LetterOf("9 to 5"));
		Assert.Equal("#", LibraryBrowse.LetterOf("'Salem's Lot"));
		Assert.Equal("E", LibraryBrowse.LetterOf("élan"));
		Assert.Equal("E", LibraryBrowse.LetterOf("Élan"));
		Assert.Equal("O", LibraryBrowse.LetterOf("Øresund"));
		Assert.Equal(names.Select(n => n[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' ? char.ToUpperInvariant(n[0]).ToString() : "#"), letters);
	}
}
