using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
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
	internal static List<BaseItemDto> Titles(int count, int seed = 7)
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

	// ---- the review of 5894db4b ------------------------------------------------------------------------------------------------------------

	private static void SetPrivate(LibraryViewModel vm, string name, object value)
	{
		const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
		if (typeof(LibraryViewModel).GetField(name, Private) is { } field)
		{
			field.SetValue(vm, value);
		}
		else
		{
			typeof(LibraryViewModel).GetProperty(name)!.SetValue(vm, value);
		}
	}

	private static T GetPrivate<T>(LibraryViewModel vm, string name) =>
		(T)typeof(LibraryViewModel).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(vm)!;

	[Theory]
	[InlineData(900)]
	[InlineData(700)]
	[InlineData(300)]
	[InlineData(50)]
	public async Task AFoldsTimerThatWakesWithUnderAMillisecondLeft_WaitsAWholeMillisecond_AndNeverCallsItselfAgain(int leftMicroseconds)
	{
		// the review's Blocker: a wait of under a millisecond is a Task.Delay(0), done at once; a timer that woke with under 1 ms of the gap
		// left (7 wakes of 300 on the reviewer's PC) had FoldLater and its wait call each other until the gap ran out, and the stack
		// overflowed (Nixie closed: 4 runs of 4 with 0.7 to 0.9 ms left). The fold's wait is a loop of whole milliseconds now.
		// The early wakes are the hook's own, not the clock's (a gap set to end in 50 us ran out before the call read it on a busy
		// machine): its first EarlyWakes come back at once with leftMicroseconds of the gap left, the next is a real wait
		const int EarlyWakes = 6;
		var titles = Titles(6_000);
		using var ui = new UiThread();
		var vm = await Loaded(ui, titles);
		static long Ago(TimeSpan time) => Stopwatch.GetTimestamp() - (long)(time.TotalSeconds * Stopwatch.Frequency);
		var waits = new List<TimeSpan>();
		var depths = new List<int>(); // (the stack's depth at each wait asked inside the first call: one loop, one depth)
		var (inCall, gap) = (false, TimeSpan.Zero);
		await ui.Invoke(() =>
		{
			vm.FoldDelay = wait =>
			{
				waits.Add(wait);
				if (inCall)
				{
					depths.Add(new StackTrace().FrameCount);
				}

				if (waits.Count > 40)
				{
					throw new InvalidOperationException("the fold's wait and FoldLater called each other"); // (a test that ends, not a crash)
				}

				if (waits.Count <= EarlyWakes)
				{
					SetPrivate(vm, "_lastFold", Ago(gap - TimeSpan.FromMicroseconds(leftMicroseconds))); // the timer woke with this much left
					return Task.CompletedTask;
				}

				return Task.Delay(wait); // the app's own: under a millisecond, done at once
			};
			return 0;
		});

		for (var i = 0; i < 400 && await ui.Invoke(() => GetPrivate<bool>(vm, "_foldQueued")); i++)
		{
			await Task.Delay(10); // (a fold's wait from the load, its gap 2 s: over first)
		}

		var asked = await ui.Invoke(() =>
		{
			Assert.False(GetPrivate<bool>(vm, "_foldQueued"));
			SetPrivate(vm, nameof(LibraryViewModel.IsLoadingMore), true); // (a library still loading: folds wait for their gap)
			SetPrivate(vm, "_unfolded", 1);
			SetPrivate(vm, "_folds", 0);
			gap = vm.FoldWait(0, vm.Items.Count);
			SetPrivate(vm, "_lastFold", Ago(gap - TimeSpan.FromMilliseconds(300))); // (300 ms of the gap left: the first wait)
			inCall = true;
			typeof(LibraryViewModel).GetMethod("FoldLater", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(vm, [false]);
			inCall = false;
			return waits.Count;
		});

		// the first wait, each early wake waited out again, and the real wait: every one asked from the same place, none from inside another
		Assert.Equal(EarlyWakes + 1, asked);
		Assert.All(depths, depth => Assert.Equal(depths[0], depth));
		Assert.All(waits, wait => Assert.True(wait >= TimeSpan.FromMilliseconds(1), $"a wait of {wait.TotalMilliseconds:F3} ms"));
		// the gap over, the title folds in
		for (var i = 0; i < 300 && await ui.Invoke(() => vm.IsSorting || GetPrivate<int>(vm, "_unfolded") != 0); i++)
		{
			await Task.Delay(10);
		}

		Assert.Equal((false, 0), await ui.Invoke(() => (vm.IsSorting, GetPrivate<int>(vm, "_unfolded"))));
		await await ui.Invoke(() => vm.Sorted);
		Assert.All(waits, wait => Assert.True(wait >= TimeSpan.FromMilliseconds(1), $"a wait of {wait.TotalMilliseconds:F3} ms"));
		Assert.True(waits.Count <= EarlyWakes + 3, $"{waits.Count} waits");
		Assert.Equal(titles.Count, await ui.Invoke(() => vm.Items.Count));
		await ui.Invoke(() =>
		{
			SetPrivate(vm, nameof(LibraryViewModel.IsLoadingMore), false);
			return 0;
		});
	}

	[Fact]
	public async Task ANewOrderPickedWhileLaterPagesWaitForTheirFold_CountsThemForTheFilterMenu_AsItLands()
	{
		// the review's Minor 3: the counts moved only when a fold landed; a new order picked meanwhile took those pages in uncounted, and
		// the Filter menu stayed short (by up to 2,625 in the reviewer's runs) until the next page, or for good when the read stopped
		var titles = Titles(14_000);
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
				else if (start >= 6_000)
				{
					reachedFirst.TrySetResult(start);
					await goOnFirst.Task;
				}

				return LibraryPagesMock.Page(titles, start, limit, withTotal);
			});
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { FoldGap = TimeSpan.FromHours(1), FoldGapMost = TimeSpan.FromHours(1) }); // (no fold while it loads)
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		var first = await reachedFirst.Task.WaitAsync(TimeSpan.FromSeconds(60));
		await ui.Invoke(() =>
		{
			vm.UpdateSortBy(ItemSortBy.DateCreated); // (the server reads by title: the later pages go all through it, and wait for a fold)
			return 0;
		});
		await await ui.Invoke(() => vm.Sorted);
		goOnFirst.SetResult();
		var second = await reachedSecond.Task.WaitAsync(TimeSpan.FromSeconds(60)); // (every page before it in: the reader asks after each)
		Assert.Equal(first, await ui.Invoke(() => vm.Items.Count)); // (the pages since wait for their fold)

		await ui.Invoke(() =>
		{
			vm.UpdateSortBy(ItemSortBy.PremiereDate); // a new order: every title read so far, those waiting too
			return 0;
		});
		await await ui.Invoke(() => vm.Sorted);

		static int CountOf(LibraryViewModel vm, FilterGroup group, string value) => vm.Facets.Single(f => f.Group == group).Options.Single(o => o.Value == value).Count;
		var inSoFar = titles.Take(second).ToList();
		Assert.Equal(second, await ui.Invoke(() => vm.Items.Count));
		var (drama, pg, unwatched) = await ui.Invoke(() => (CountOf(vm, FilterGroup.Genres, "Drama"), CountOf(vm, FilterGroup.Ratings, "PG"), vm.UnwatchedCount));
		Assert.Equal((inSoFar.Count(t => t.Genres?.Contains("Drama") == true), inSoFar.Count(t => t.OfficialRating == "PG"), inSoFar.Count(t => t.UserData?.Played != true)),
			(drama, pg, unwatched));

		goOnSecond.SetResult();
		await await ui.Invoke(() => vm.RestLoaded);
	}

	[Fact]
	public async Task AFilterChangedWhileLaterPagesFoldIn_LandsAsTheFilters_NotAsAPage()
	{
		// the review's Minor 4: the fold on its way took the filter in and landed as a page (its count not read out, and the card the
		// keyboard was on kept over the filter's own first card)
		var titles = Titles(12_000);
		var (reached, goOn) = (new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, start, limit, withTotal, _) =>
			{
				if (start >= 6_000)
				{
					reached.TrySetResult(start);
					await goOn.Task;
				}

				return LibraryPagesMock.Page(titles, start, limit, withTotal);
			});
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { FoldGap = TimeSpan.Zero, FoldGapPerTitle = TimeSpan.Zero }); // (a fold a page)
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
		await ui.Invoke(() =>
		{
			vm.UpdateSortBy(ItemSortBy.DateCreated);
			return 0;
		});
		await await ui.Invoke(() => vm.Sorted);

		// the next fold: Unwatched ticked while it is on its way (the user's next turn of the window, before it lands)
		var (armed, ticked, landedAsPage) = (true, false, (bool?)null);
		await ui.Invoke(() =>
		{
			vm.PropertyChanged += (_, e) =>
			{
				if (armed && e.PropertyName == nameof(LibraryViewModel.IsSorting) && vm.IsSorting)
				{
					armed = false;
					SynchronizationContext.Current!.Post(_ =>
					{
						ticked = vm.IsSorting; // (the fold still on its way)
						vm.Filter.Unwatched = true;
					}, null);
				}
			};
			((INotifyCollectionChanged)vm.Items).CollectionChanged += (_, e) =>
			{
				if (ticked && landedAsPage is null && e.Action == NotifyCollectionChangedAction.Reset)
				{
					landedAsPage = vm.UpdatingFromPage;
				}
			};
			return 0;
		});
		goOn.SetResult();
		await await ui.Invoke(() => vm.RestLoaded);
		await await ui.Invoke(() => vm.Sorted);

		Assert.True(ticked, "the filter was ticked while the fold was on its way");
		Assert.False(landedAsPage, "the fold landed as a page, not as the filter's");
		Assert.Equal(titles.Count(t => t.UserData?.Played != true), await ui.Invoke(() => vm.Items.Count));
	}
}

/// <summary>Nixie 1.12.5, the review of 5894db4b (Major): the watchlist's sort on a big library (it sets <see cref="Watchlists.App"/>).</summary>
[Collection(WatchlistsSerial.Name)]
public sealed class LibrarySortBehindWatchlistTests : IDisposable
{
	static LibrarySortBehindWatchlistTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public void Dispose() => Watchlists.App = null;

	[Fact]
	public async Task AddedToWatchlist_OnALibraryOf6000Titles_FollowsTheListsOrderOnceRead_AndATitleAddedSince()
	{
		// the sort is made behind the window from 5,000 titles; the list's order read (or a title added to it) moved titles under the same
		// sort, and the order kept was merged into, not made again: the titles stayed where they were (under 5,000 they moved)
		var films = Enumerable.Range(0, 6_000).Select(i => new BaseItemDto { Id = Guid.NewGuid(), Name = $"T{i:D4}", Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto() }).ToArray();
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		client.SetupLibrary([.. films]);
		var on = new System.Collections.Concurrent.ConcurrentDictionary<Guid, bool>();
		var order = new System.Collections.Concurrent.ConcurrentDictionary<Guid, long>();
		var list = client.As<IWatchlist>();
		list.Setup(x => x.OnWatchlist(It.IsAny<Guid?>())).Returns((Guid? id) => id is { } g && on.TryGetValue(g, out var v) ? v : null);
		list.Setup(x => x.AddedOrder(It.IsAny<Guid>())).Returns((Guid id) => order.TryGetValue(id, out var v) ? v : null);
		var read = new TaskCompletionSource<IReadOnlyList<BaseItemDto>?>();
		list.Setup(x => x.ReadAsync(It.IsAny<CancellationToken>())).Returns(read.Task);
		Watchlists.App = client.Object;
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object, null));
		Assert.Equal(5_000, await ui.Invoke(() => vm.SortBehindFrom)); // (the app's own threshold, under the 6,000 titles)
		await ui.Run(() => vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies }));
		await await ui.Invoke(() => vm.RestLoaded);
		var (early, late) = (films[5], films[2_000]);
		on[early.Id!.Value] = on[late.Id!.Value] = true;
		await ui.Invoke(() =>
		{
			vm.UpdateSortBy(LibraryBrowse.WatchlistOrder);
			return 0;
		});
		await await ui.Invoke(() => vm.Sorted);
		Assert.Equal(["T0005", "T2000"], await ui.Invoke(() => vm.Items.Take(2).Select(x => x.Name).ToList())); // (on it, no place read yet: by title)

		// the list's order read: the later added first (newest first)
		order[early.Id!.Value] = 5;
		order[late.Id!.Value] = 9;
		await ui.Invoke(() =>
		{
			read.SetResult([]);
			return 0;
		});
		await await ui.Invoke(() => vm.WatchlistOrderRead);
		await await ui.Invoke(() => vm.Sorted);
		Assert.Equal(["T2000", "T0005"], await ui.Invoke(() => vm.Items.Take(2).Select(x => x.Name).ToList()));

		// a title added to it since: first
		var added = films[4_000];
		on[added.Id!.Value] = true;
		order[added.Id!.Value] = 12;
		await ui.Invoke(() =>
		{
			Watchlists.Raise([added.Id!.Value]);
			return 0;
		});
		for (var i = 0; i < 200 && await ui.Invoke(() => vm.Items[0].Name) != "T4000"; i++)
		{
			await Task.Delay(20);
			await await ui.Invoke(() => vm.Sorted);
		}

		Assert.Equal(["T4000", "T2000", "T0005"], await ui.Invoke(() => vm.Items.Take(3).Select(x => x.Name).ToList()));
		Assert.Equal(films.Length, await ui.Invoke(() => vm.Items.Count));
	}
}

/// <summary>
/// Nixie 1.12.5, the review of 5894db4b: its fuzz kept. Sorts, filters and Back at random while a big library loads, its later pages folded
/// in; at each quiet moment the grid is every title the filters let through, in the sort's order, and the Filter menu's counts are those
/// of a whole count. It found a fold's wait that ended after a new order had begun and folded nothing (the grid stayed some 450 titles short
/// after Back), and the counts a new order's landing left short.
/// </summary>
public sealed class LibrarySortBehindFuzzTests(Xunit.Abstractions.ITestOutputHelper output)
{
	static LibrarySortBehindFuzzTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly Xunit.Abstractions.ITestOutputHelper _out = output;

	private static readonly BaseItemDto Archive = new() { Id = Guid.NewGuid(), Name = "Archive", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	// ---- fuzz: sorts, filters, Back while a big library loads; at quiet points the grid must be _all filtered in _comparer's order, and the
	// incremental counts must equal a full Recount ----

	private static T Field<T>(LibraryViewModel vm, string name) => (T)typeof(LibraryViewModel).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(vm)!;

	// Nixie 1.14.1: the fuzz's bounds (a run on an idle PC reads to the gate in about a second, and the rest in under one)
	private static readonly TimeSpan ReadAtMost = TimeSpan.FromSeconds(90);
	private static readonly TimeSpan ActWhileLoadingAtMost = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan FinishAtMost = TimeSpan.FromSeconds(60);

	private static string? Check(LibraryViewModel vm, string where)
	{
		var all = Field<List<BaseItemViewModel>>(vm, "_all");
		var comparer = Field<IComparer<BaseItemViewModel>>(vm, "_comparer");
		var expected = all.Where(vm.Filter.IsVisible).OrderBy(x => x, comparer).Select(x => x.Id).ToList();
		var shown = vm.Items.Select(x => x.Id).ToList();
		var problems = new List<string>();
		if (shown.Count != expected.Count)
		{
			problems.Add($"{where}: grid {shown.Count} titles, expected {expected.Count} (all {all.Count}, distinct shown {shown.Distinct().Count()})");
		}
		else if (!shown.SequenceEqual(expected))
		{
			var at = shown.Zip(expected).TakeWhile(p => p.First == p.Second).Count();
			problems.Add($"{where}: grid out of order from {at} of {shown.Count}");
		}

		if (vm.TotalCount != expected.Count)
		{
			problems.Add($"{where}: TotalCount {vm.TotalCount} vs {expected.Count}");
		}

		var before = vm.Facets.SelectMany(f => f.Options.Select(o => ($"{f.Group}/{o.Value}", o.Count))).ToList();
		var unwatched = vm.UnwatchedCount;
		typeof(LibraryViewModel).GetMethod("Recount", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(vm, null);
		var after = vm.Facets.SelectMany(f => f.Options.Select(o => ($"{f.Group}/{o.Value}", o.Count))).ToList();
		if (!before.SequenceEqual(after) || unwatched != vm.UnwatchedCount)
		{
			var diff = before.Zip(after).Where(p => p.First != p.Second).Take(3).Select(p => $"{p.First.Item1} {p.First.Item2}->{p.Second.Item2}");
			problems.Add($"{where}: counts drifted: unwatched {unwatched}->{vm.UnwatchedCount}; {string.Join("; ", diff)}");
		}

		return problems.Count == 0 ? null : string.Join(" | ", problems);
	}

	[Theory]
	[InlineData(1, false)]
	[InlineData(2, false)]
	[InlineData(3, false)]
	[InlineData(4, true)]
	[InlineData(5, true)]
	[InlineData(6, true)]
	[InlineData(7, false)]
	[InlineData(8, true)]
	public async Task SortsFiltersAndBack_AtRandomWhileABigLibraryLoads_LeaveTheGridEveryTitleFilteredInItsOrder_AndTheCountsRight(int seed, bool leaveAndBack)
	{
		var titles = LibrarySortBehindTests.Titles(24_000, seed);
		var gateAt = 14_000;
		var (reached, goOn) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, int, bool, CancellationToken>(async (_, start, limit, withTotal, ct) =>
			{
				try
				{
					if (start > 0)
					{
						await Task.Delay(8, ct);
					}

					if (start >= gateAt)
					{
						reached.TrySetResult();
						await goOn.Task.WaitAsync(ct);
					}
				}
				catch (OperationCanceledException)
				{
					// Nixie 1.14.1: as JellyfinClient answers a cancelled request (left, or the page's own 45 s ran out: the reader tells
					// which and asks again after a time-out). It threw, and a gate held 45 s on a loaded PC ended the read with nothing said
					return null;
				}

				return LibraryPagesMock.Page(titles, start, limit, withTotal);
			});
		using var ui = new UiThread();
		var vm = await ui.Invoke(() => new LibraryViewModel(client.Object) { SortBehindFrom = 500, FoldGap = TimeSpan.FromMilliseconds(5), FoldGapMost = TimeSpan.FromMilliseconds(40), FoldGapPerTitle = TimeSpan.Zero });
		await ui.Run(() => vm.OnNavigatedTo(Archive));
		var random = new Random(seed * 31);
		var keys = LibraryBrowse.SortKeysWith(watchlist: false, myRating: false);
		var problems = new List<string>();
		var actions = new List<string>();

		async Task Act()
		{
			await Task.Delay(random.Next(0, 12));
			var action = random.Next(leaveAndBack ? 6 : 5);
			var key = keys[random.Next(keys.Count)];
			var order = random.Next(2) == 0 ? SortOrder.Ascending : SortOrder.Descending;
			actions.Add($"{action}:{key}:{order}");
			if (action == 5)
			{
				await ui.Run(async () =>
				{
					await vm.OnNavigatedFrom();
					await Task.Delay(random.Next(0, 30));
					await vm.Returned(Archive, stale: false);
				});
				return;
			}

			await ui.Invoke(() =>
			{
				switch (action)
				{
					case 0: vm.SetSort(key, order); break;
					case 1: vm.Filter.Unwatched = !vm.Filter.Unwatched; break;
					case 2: vm.UpdateSortBy(key); break;
					case 3:
						if (vm.Filter.Genres.Contains("Drama")) { vm.Filter.Genres.Remove("Drama"); } else { vm.Filter.Genres.Add("Drama"); }
						break;
					case 4: vm.UpdateSortOrder(order); break;
				}

				return 0;
			});
		}

		async Task Quiet(string where)
		{
			for (var i = 0; i < 200; i++)
			{
				var quiet = await ui.Invoke(() => !vm.IsSorting && Field<int>(vm, "_unfolded") == 0);
				if (quiet)
				{
					break;
				}

				await Task.Delay(10);
			}

			if (await ui.Invoke(() => Check(vm, where)) is { } problem)
			{
				problems.Add(problem);
			}
		}

		// Nixie 1.14.1 (the 1.14.0 release build: it looped 27 minutes once, toggling Drama while it waited for the library to finish):
		// a real race (the library's last page came as it was left, and nothing finished the read: PageKeepTests.ABigLibraryLeftAsItsLast
		// PageCame_...): 6 of 41 runs with 12 CPU burners, none in 58 with the fix. Every wait is bounded now and fails saying what it
		// waited for. Acting goes on
		// while the rest loads for a while at most (under a second on an idle PC): past it, the test's own sort changes (a new order of
		// 24,000 titles every few milliseconds, each dropping the one before) could in principle keep the folds from landing on a slow
		// enough PC, which no user does; then it only waits, and a library that doesn't finish by itself is a bug
		var reader = Field<LibraryPageReader?>(vm, "_reader");
		Task<string> State() => ui.Invoke(() =>
			$"loading more {vm.IsLoadingMore}, sorting {vm.IsSorting}, to fold {Field<int>(vm, "_unfolded")}, titles {Field<List<BaseItemViewModel>>(vm, "_all").Count} of {titles.Count}, "
			+ $"grid {vm.Items.Count}, reader at {reader?.Next} (done {reader?.IsDone}, failed {reader?.HasFailed}), \"{vm.LibraryCountText}\"; {actions.Count} actions, the last: {string.Join(" ", actions.TakeLast(12))}");

		var reading = Stopwatch.StartNew();
		while (!reached.Task.IsCompleted)
		{
			if (reading.Elapsed >= ReadAtMost)
			{
				Assert.Fail($"seed {seed}: the read never reached title {gateAt:N0} in {ReadAtMost.TotalSeconds:0} s: {await State()}");
			}

			await Act();
		}

		await Quiet("at the gate");
		for (var i = 0; i < 5; i++)
		{
			await Act();
		}

		await Quiet("at the gate after more");
		goOn.SetResult();
		var acting = Stopwatch.StartNew();
		while (await ui.Invoke(() => vm.IsLoadingMore) && acting.Elapsed < ActWhileLoadingAtMost)
		{
			await Act();
		}

		var actedFor = acting.Elapsed;
		var waited = Stopwatch.StartNew();
		while (await ui.Invoke(() => vm.IsLoadingMore))
		{
			if (waited.Elapsed >= FinishAtMost)
			{
				Assert.Fail($"seed {seed}: the library never finished loading, {FinishAtMost.TotalSeconds:0} s after the last action: {await State()}");
			}

			await Task.Delay(20);
		}

		var rest = await ui.Invoke(() => vm.RestLoaded);
		if (await Task.WhenAny(rest, Task.Delay(FinishAtMost)) != rest)
		{
			Assert.Fail($"seed {seed}: the rest's read never ended, {FinishAtMost.TotalSeconds:0} s after the library said it was in: {await State()}");
		}

		await rest;
		await Quiet("at the end");
		_out.WriteLine($"seed {seed}: acted {actedFor.TotalSeconds:0.0} s while the rest loaded{(actedFor >= ActWhileLoadingAtMost ? " (the most: then waited)" : "")}");
		var final = await ui.Invoke(() => (vm.Items.Count, vm.IsLoadingMore, Field<List<BaseItemViewModel>>(vm, "_all").Count));
		_out.WriteLine($"seed {seed}: {actions.Count} actions; final grid {final.Item1}, all {final.Item3} of {titles.Count}; loading {final.Item2}");
		_out.WriteLine(string.Join(" ", actions));
		Assert.Equal(titles.Count, final.Item3);
		Assert.True(problems.Count == 0, string.Join("\n", problems));
	}
}
