using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.9.1 (the owner: "the categories themselves shouldnt be alphabetical they need to be individually sorted"): the titles
/// of a Made by Nixie collection open in the order of its own kind, not A to Z: a category by its best fit and quality, a decade
/// or a country or Acclaimed or a holiday best rated, the unwatched before the started before the finished (the page's own,
/// current watch state); a franchise in release order; More like in its closeness order. A to Z stays a choice, with its reverse.
/// </summary>
public sealed class OrderDefaults191Tests
{
	// builder order, deliberately not alphabetical and not by year
	private static readonly string[] Names = ["Zulu Dawn", "Alpha Run", "Mid Road", "Beta Line", "Omega Gate", "Delta Fall"];

	private static List<BaseItemDto> Titles(params (string Name, string State)[] watched)
	{
		var states = watched.ToDictionary(x => x.Name, x => x.State);
		return
		[
			.. Names.Select((name, i) => new BaseItemDto
			{
				Id = new Guid(i + 1, 191, 0, new byte[8]),
				Name = name,
				SortName = name,
				Type = BaseItemDto_Type.Movie,
				ProductionYear = 2000 - (i * 3),
				PremiereDate = new DateTimeOffset(2000 - (i * 3), 5, 1, 0, 0, 0, TimeSpan.Zero),
				UserData = new UserItemDataDto
				{
					Played = states.GetValueOrDefault(name) == "finished",
					PlaybackPositionTicks = states.GetValueOrDefault(name) == "started" ? 600_000_000 : 0,
				},
			}),
		];
	}

	private static SmartCollection Made(SmartCollectionKind kind, bool ownOrder = false, bool inList = false, string title = "Slow Burn Crime") =>
		new($"{kind}:x", kind, title, "why", ownOrder, [.. Names.Select((_, i) => new Guid(i + 1, 191, 0, new byte[8]))]) { InListOrder = inList };

	private static (CollectionViewModel Vm, Mock<IJellyfinClient> Client) Page(Func<List<BaseItemDto>> items)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
		client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => items());
		var commands = new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());
		return (new CollectionViewModel(client.Object, commands), client);
	}

	private static string Shown(CollectionViewModel vm) => string.Join(" | ", vm.Entries.Select(x => x.Item.Dto.Name));

	private static async Task<CollectionViewModel> Opened(SmartCollection made, Func<List<BaseItemDto>>? items = null)
	{
		var (vm, _) = Page(items ?? (() => Titles()));
		await vm.OnNavigatedTo(new NixieCollection(made));
		return vm;
	}

	[Theory]
	[InlineData(SmartCollectionKind.MicroGenre, false, false, CollectionBrowse.BestForYouOrder)]
	[InlineData(SmartCollectionKind.Decade, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.Country, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.Network, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.HighlyRated, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.ShortFilms, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.UnfinishedSeries, false, true, CollectionBrowse.RecentOrder)] // 1.9.1: the most recently left first, as its builder made it
	[InlineData(SmartCollectionKind.Seasonal, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.Keyword, false, false, CollectionBrowse.BestRatedOrder)]
	[InlineData(SmartCollectionKind.Franchise, true, false, "PremiereDate")]
	[InlineData(SmartCollectionKind.Award, true, false, "PremiereDate")]
	[InlineData(SmartCollectionKind.NextIn, true, false, "PremiereDate")]
	[InlineData(SmartCollectionKind.MoreLike, false, true, CollectionBrowse.PickOrder)]
	[InlineData(SmartCollectionKind.MoreFrom, false, true, CollectionBrowse.PickOrder)]
	[InlineData(SmartCollectionKind.Spotlight, false, true, CollectionBrowse.ListOrder)]
	[InlineData(SmartCollectionKind.Trending, true, true, CollectionBrowse.ListOrder)]
	[InlineData(SmartCollectionKind.Saved, false, false, "SortName")]
	public void EachKind_OpensInItsOwnOrder(SmartCollectionKind kind, bool ownOrder, bool inList, string expected) =>
		Assert.Equal(expected, NixieCollection.OrderOf(Made(kind, ownOrder, inList)));

	[Fact]
	public async Task ACategory_OpensInTheBuildersOrder_NotAToZ_WithBestForYouWords_AndNoNumbers()
	{
		var vm = await Opened(Made(SmartCollectionKind.MicroGenre));

		Assert.Equal(string.Join(" | ", Names), Shown(vm));
		Assert.Equal("Order: Best for you", vm.OrderLabel);
		Assert.Equal("Best for you", vm.OwnOrderText);
		Assert.Equal("Order: Best for you, change the order", vm.OrderButtonName);
		Assert.Equal("Best fit first", vm.DirectionWords);
		Assert.All(vm.Entries, x => Assert.False(x.ShowsPosition)); // a ranking is not a numbered list
	}

	[Theory]
	[InlineData(SmartCollectionKind.Decade)]
	[InlineData(SmartCollectionKind.Country)]
	[InlineData(SmartCollectionKind.HighlyRated)]
	[InlineData(SmartCollectionKind.ShortFilms)]
	[InlineData(SmartCollectionKind.Seasonal)]
	public async Task TheFilterKindsAndPicksAndHolidays_OpenBestRated_NotAToZ(SmartCollectionKind kind)
	{
		var vm = await Opened(Made(kind));

		Assert.Equal(string.Join(" | ", Names), Shown(vm));
		Assert.Equal("Order: Best rated", vm.OrderLabel);
		Assert.Equal("Best rated", vm.OwnOrderText);
		Assert.Equal("Highest first", vm.DirectionWords);
		Assert.All(vm.Entries, x => Assert.False(x.ShowsPosition));
	}

	[Fact]
	public async Task AFranchise_KeepsReleaseOrder_AndItsNumbers()
	{
		var vm = await Opened(Made(SmartCollectionKind.Franchise, ownOrder: true, title: "Delta Saga"));

		Assert.Equal(["Delta Fall", "Omega Gate", "Beta Line", "Mid Road", "Alpha Run", "Zulu Dawn"], vm.Entries.Select(x => x.Item.Dto.Name)); // oldest first
		Assert.All(vm.Entries, x => Assert.True(x.ShowsPosition));
		Assert.Equal("Order: Collection", vm.OrderLabel);
		Assert.Equal("Collection order", vm.OwnOrderText);
	}

	[Fact]
	public async Task AToZ_IsAChoice_WithItsReverse_AndTheDefaultComesBack()
	{
		var vm = await Opened(Made(SmartCollectionKind.MicroGenre));

		vm.SetOrder(CollectionOrder.Name);
		Assert.Equal("Alpha Run | Beta Line | Delta Fall | Mid Road | Omega Gate | Zulu Dawn", Shown(vm));
		Assert.Equal("Order: Name", vm.OrderLabel);
		Assert.Equal("A to Z", vm.DirectionWords);

		vm.ToggleDirection();
		Assert.Equal("Zulu Dawn | Omega Gate | Mid Road | Delta Fall | Beta Line | Alpha Run", Shown(vm));
		Assert.Equal("Z to A", vm.DirectionWords);

		vm.SetOrder(CollectionOrder.Collection);
		vm.ToggleDirection(); // the way back to the default's own direction
		Assert.Equal(string.Join(" | ", Names), Shown(vm));
		Assert.Equal("Order: Best for you", vm.OrderLabel);
	}

	[Fact]
	public async Task TheReverse_OfBestForYou_RunsTheOtherWay_AndSaysSo()
	{
		var vm = await Opened(Made(SmartCollectionKind.MicroGenre));

		vm.ToggleDirection();

		Assert.Equal(string.Join(" | ", Names.Reverse()), Shown(vm));
		Assert.Equal("Best fit last", vm.DirectionWords);
	}

	[Fact]
	public async Task TheChoice_IsKeptAcrossBack_EvenWhenThePageRefreshesBehind()
	{
		var made = Made(SmartCollectionKind.MicroGenre);
		var (vm, _) = Page(() => Titles());
		await vm.OnNavigatedTo(new NixieCollection(made));
		vm.SetOrder(CollectionOrder.Name);
		vm.HideWatched = true;

		await vm.Returned(new NixieCollection(made), stale: false);
		Assert.Equal(CollectionOrder.Name, vm.Order);
		Assert.Equal("Alpha Run | Beta Line | Delta Fall | Mid Road | Omega Gate | Zulu Dawn", Shown(vm));

		await vm.Returned(new NixieCollection(made), stale: true);
		Assert.Equal(CollectionOrder.Name, vm.Order);
		Assert.True(vm.HideWatched);
		Assert.Equal("Alpha Run | Beta Line | Delta Fall | Mid Road | Omega Gate | Zulu Dawn", Shown(vm));
	}

	[Fact]
	public async Task ASecondCategory_OpensInItsOwnDefault_AfterAToZWasPickedOnTheFirst()
	{
		var first = await Opened(Made(SmartCollectionKind.MicroGenre, title: "Slow Burn Crime"));
		first.SetOrder(CollectionOrder.Name);
		first.ToggleDirection();

		var second = await Opened(Made(SmartCollectionKind.MicroGenre, title: "Heist Capers"));

		Assert.Equal(CollectionOrder.Collection, second.Order);
		Assert.False(second.Reversed);
		Assert.Equal(string.Join(" | ", Names), Shown(second));
		Assert.Equal("Order: Best for you", second.OrderLabel);
	}

	[Fact]
	public async Task TheWatchedGoLast_AsOfNow_NotAsOfTheBuild_AndTheBuildersOrderHoldsWithinEachPart()
	{
		var state = new List<(string, string)>();
		var (vm, _) = Page(() => Titles([.. state]));
		var made = Made(SmartCollectionKind.MicroGenre);
		await vm.OnNavigatedTo(new NixieCollection(made));
		Assert.Equal(string.Join(" | ", Names), Shown(vm));

		// the user plays the first one to its end and starts the third, then comes back (Back refreshes behind the cards)
		state.Add(("Zulu Dawn", "finished"));
		state.Add(("Mid Road", "started"));
		await vm.Returned(new NixieCollection(made), stale: true);

		Assert.Equal("Alpha Run | Beta Line | Omega Gate | Delta Fall | Mid Road | Zulu Dawn", Shown(vm));
		Assert.Equal("Alpha Run", vm.Next.Item?.Name); // Play starts what the page shows first that isn't watched
	}

	[Fact]
	public async Task MoreLike_KeepsItsClosenessOrder_ButAWatchedTitleGoesLast()
	{
		var made = Made(SmartCollectionKind.MoreLike, inList: true, title: "More like Heat");
		var vm = await Opened(made, () => Titles(("Alpha Run", "finished")));

		Assert.Equal("Zulu Dawn | Mid Road | Beta Line | Omega Gate | Delta Fall | Alpha Run", Shown(vm));
		Assert.Equal("Order: Closest first", vm.OrderLabel);
		Assert.All(vm.Entries, x => Assert.False(x.ShowsPosition));
	}

	[Fact]
	public async Task Trending_KeepsItsRank_EvenWithWatchedTitles()
	{
		var made = Made(SmartCollectionKind.Trending, ownOrder: true, inList: true, title: "Trending");
		var vm = await Opened(made, () => Titles(("Zulu Dawn", "finished")));

		Assert.Equal(string.Join(" | ", Names), Shown(vm));
	}

	[Fact]
	public async Task ASavedFilter_KeepsAToZ_AsItAlwaysDid()
	{
		var vm = await Opened(Made(SmartCollectionKind.Saved));

		Assert.Equal("Alpha Run | Beta Line | Delta Fall | Mid Road | Omega Gate | Zulu Dawn", Shown(vm));
		Assert.Equal("Order: Collection", vm.OrderLabel);
	}

	[Fact]
	public void AFinishedShow_AtNinetyPercent_IsFinished_AndABegunFilmIsStarted()
	{
		Assert.Equal(2, CollectionBrowse.WatchState(new BaseItemDto { Type = BaseItemDto_Type.Series, UserData = new UserItemDataDto { PlayedPercentage = 95 } }));
		Assert.Equal(1, CollectionBrowse.WatchState(new BaseItemDto { Type = BaseItemDto_Type.Series, UserData = new UserItemDataDto { PlayedPercentage = 40 } }));
		Assert.Equal(1, CollectionBrowse.WatchState(new BaseItemDto { Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { PlayCount = 1 } }));
		Assert.Equal(0, CollectionBrowse.WatchState(new BaseItemDto { Type = BaseItemDto_Type.Movie }));
	}

	// ---- the tile and the page agree --------------------------------------------------------------------------------------

	private static IndexEntry Film(int i, double rating, string name, bool played = false) => new()
	{
		Id = new Guid(i, 1911, 0, new byte[8]),
		Name = name,
		Kind = IndexKind.Movie,
		Year = 1984,
		Genres = ["Drama"],
		Rating = rating,
		Played = played,
		PrimaryTag = $"p{i}",
	};

	[Fact]
	public async Task ADecadesTile_AndItsPage_StartWithTheSameTitles_BestRatedAndUnwatchedFirst_NotAToZ()
	{
		var now = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
		var films = new[]
		{
			Film(1, 9.0, "Aardvark", played: true), Film(2, 6.1, "Bravo"), Film(3, 8.8, "Zebra"), Film(4, 7.2, "Charlie"), Film(5, 8.1, "Yankee"),
			Film(6, 5.0, "Delta"), Film(7, 7.9, "Xray"), Film(8, 6.6, "Echo"), Film(9, 7.0, "Whiskey"), Film(10, 6.0, "Foxtrot"),
		};
		var snapshot = new IndexSnapshot([], films, new Dictionary<Guid, SeriesPlays>(), HasPeople: false, now);
		var tile = Assert.Single(new DecadeBuilder().Build(BuildContext.For(snapshot, now)));

		var (vm, _) = Page(() => [.. tile.ItemIds.Select(id => films.First(x => x.Id == id).ToDto())]);
		await vm.OnNavigatedTo(new NixieCollection(tile));

		Assert.Equal(CollectionBrowse.BestRatedOrder, vm.Collection!.DisplayOrder);
		Assert.Equal("Zebra", vm.Entries[0].Item.Dto.Name); // 8.8, the best unwatched
		Assert.Equal("Aardvark", vm.Entries[^1].Item.Dto.Name); // watched, last, though it is the best rated
		Assert.Equal(tile.Cover.Select(x => x.Name), vm.Entries.Take(tile.Cover.Count).Select(x => x.Item.Dto.Name));
		Assert.Equal(tile.ItemIds, vm.Entries.Select(x => x.Item.Dto.Id!.Value));
	}

	// ---- "Best for you" is a fit, not only a rating -------------------------------------------------------------------------

	private static readonly DateTimeOffset Today = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

	private static IndexEntry Picture(int i, string name, string genre, double rating, bool played = false) => Film(i, rating, name, played) with
	{
		Genres = [genre],
		LastPlayed = played ? Today.AddDays(-3) : null,
		PlayCount = played ? 1 : 0,
	};

	private static (List<IndexEntry> Pool, BuildContext Context) Library(bool watchedAHorrorLately)
	{
		var pool = new List<IndexEntry>
		{
			Picture(1, "Quiet Drama A", "Drama", 8.5), Picture(2, "Quiet Drama B", "Drama", 8.2), Picture(3, "Dark House", "Horror", 6.5),
			Picture(4, "Night Cellar", "Horror", 6.8), Picture(5, "Quiet Drama C", "Drama", 8.0),
		};
		var rest = Enumerable.Range(10, 120).Select(i => Picture(i, $"Filler {i}", "Drama", 7.0)).ToList();
		var seen = Picture(500, "Seen Horror", "Horror", 7.0, played: watchedAHorrorLately);
		var snapshot = new IndexSnapshot([], [.. pool, .. rest, seen], new Dictionary<Guid, SeriesPlays>(), HasPeople: false, Today);
		return (pool, BuildContext.For(snapshot, Today));
	}

	[Fact]
	public void ForYou_PutsWhatIsLikeWhatTheyWatchedLately_AheadOfABetterRatedStranger()
	{
		var (pool, context) = Library(watchedAHorrorLately: true);

		var order = Best.ForYou(pool, context).Select(x => x.Name).ToList();

		Assert.Equal(["Night Cellar", "Dark House"], order.Take(2)); // the horror films, as the user watched one: best rated of them first
		Assert.Equal(["Quiet Drama A", "Quiet Drama B", "Quiet Drama C"], order.Skip(2)); // then the rest, by quality
	}

	[Fact]
	public void ForYou_WithNothingWatched_IsPlainQuality()
	{
		var (pool, context) = Library(watchedAHorrorLately: false);

		Assert.Equal(Best.Of(pool, context.Quality).Select(x => x.Name), Best.ForYou(pool, context).Select(x => x.Name));
		Assert.Equal("Quiet Drama A", Best.ForYou(pool, context)[0].Name);
	}

	// ---- the review's fixes ------------------------------------------------------------------------------------------------

	private static (CollectionViewModel Vm, Mock<IJellyfinClient> Client) PageFor(Guid user, Func<List<BaseItemDto>> items)
	{
		var (vm, client) = Page(items);
		client.SetupGet(x => x.UserId).Returns(user);
		return (vm, client);
	}

	[Fact]
	public async Task R_OnAMadeByNixiePage_PutsBackTheOrder_HideWatched_AndTheDirectionTogether()
	{
		var user = Guid.NewGuid();
		var made = Made(SmartCollectionKind.MicroGenre, title: "R category") with { Id = $"micro:r-{Guid.NewGuid():N}" };
		var (first, _) = PageFor(user, () => Titles(("Zulu Dawn", "finished")));
		await first.OnNavigatedTo(new NixieCollection(made));
		first.SetOrder(CollectionOrder.Name);
		first.ToggleDirection();
		first.HideWatched = true;

		var (again, _) = PageFor(user, () => Titles(("Zulu Dawn", "finished"))); // R: a new view model for the same page
		again.KeepsPlace = () => true;
		await again.OnNavigatedTo(new NixieCollection(made));

		Assert.Equal(CollectionOrder.Name, again.Order);
		Assert.True(again.Reversed);
		Assert.True(again.HideWatched);
		Assert.Equal("Omega Gate | Mid Road | Delta Fall | Beta Line | Alpha Run", Shown(again)); // Z to A, the watched one hidden

		var (opened, _) = PageFor(user, () => Titles()); // opened anew: its own default, not reversed
		await opened.OnNavigatedTo(new NixieCollection(made));
		Assert.Equal(CollectionOrder.Collection, opened.Order);
		Assert.False(opened.Reversed);
	}

	[Fact]
	public async Task R_AfterOnlyTheDirectionWasFlipped_KeepsItWithTheDefaultOrder_NotAnOrderItNeverHad()
	{
		var user = Guid.NewGuid();
		var made = Made(SmartCollectionKind.MicroGenre) with { Id = $"micro:d-{Guid.NewGuid():N}" };
		var (first, _) = PageFor(user, () => Titles());
		await first.OnNavigatedTo(new NixieCollection(made));
		first.ToggleDirection();

		var (again, _) = PageFor(user, () => Titles());
		again.KeepsPlace = () => true;
		await again.OnNavigatedTo(new NixieCollection(made));

		Assert.Equal(CollectionOrder.Collection, again.Order);
		Assert.True(again.Reversed);
		Assert.Equal(string.Join(" | ", Names.Reverse()), Shown(again));
	}

	[Fact]
	public async Task AHoliday_TileAndPage_StartWithTheSameTitles_AStartedOneAfterTheUnwatched()
	{
		var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
		IndexEntry Xmas(int i, string name, double rating, bool played = false, int plays = 0) => Film(i, rating, name, played) with { Tags = ["christmas"], PlayCount = plays };
		var films = new[] { Xmas(1, "Snow A", 8.0), Xmas(2, "Snow B", 9.5, plays: 1), Xmas(3, "Snow C", 6.0), Xmas(4, "Snow D", 7.5, played: true), Xmas(5, "Snow E", 5.0), Xmas(6, "Snow F", 4.5) };
		var snapshot = new IndexSnapshot([], films, new Dictionary<Guid, SeriesPlays>(), HasPeople: false, now);
		var tile = Assert.Single(new SeasonalBuilder().Build(BuildContext.For(snapshot, now)));

		var dtos = tile.ItemIds.Select(id => films.First(x => x.Id == id).ToDto()).ToList();
		dtos.First(x => x.Name == "Snow B").UserData!.PlayCount = 1; // begun: on the page, the server says so
		var (vm, _) = Page(() => dtos);
		await vm.OnNavigatedTo(new NixieCollection(tile));

		Assert.Equal(["Snow A", "Snow C", "Snow E", "Snow F", "Snow B", "Snow D"], vm.Entries.Select(x => x.Item.Dto.Name));
		Assert.Equal(tile.ItemIds, vm.Entries.Select(x => x.Item.Dto.Id!.Value));
		Assert.Equal(tile.Cover.Select(x => x.Name), vm.Entries.Take(tile.Cover.Count).Select(x => x.Item.Dto.Name));
	}

	[Fact]
	public async Task OnARankedPage_TheNarratorNameHasNoPlaceInTheSet_AndPlayStartsTheFirstUnwatched_EvenWithAStartedFilmToResume()
	{
		var vm = await Opened(Made(SmartCollectionKind.MicroGenre), () => Titles(("Mid Road", "started")));

		Assert.Equal("Zulu Dawn", vm.Next.Item?.Name); // the first not watched: the owner's "started last" rule, not the resume point
		Assert.Equal("Play Zulu Dawn", vm.PlayName);
		var franchise = await Opened(Made(SmartCollectionKind.Franchise, ownOrder: true));
		Assert.Contains("film 1 of 6", franchise.PlayName, StringComparison.Ordinal); // a franchise's place means something
	}

	[Fact]
	public async Task UnfinishedSeries_OpensMostRecentlyLeftFirst_AndSaysSo()
	{
		var vm = await Opened(Made(SmartCollectionKind.UnfinishedSeries, inList: true, title: "Unfinished series"));

		Assert.Equal(string.Join(" | ", Names), Shown(vm));
		Assert.Equal("Order: Recently left", vm.OrderLabel);
		Assert.Equal("Most recent first", vm.DirectionWords);
		Assert.All(vm.Entries, x => Assert.False(x.ShowsPosition));
	}

	[Fact]
	public void AShow_WithSomeEpisodesPlayed_IsStarted_WhateverThePlayedShareSays()
	{
		BaseItemDto Show(int all, int left, double? percent = null) => new()
		{
			Type = BaseItemDto_Type.Series,
			RecursiveItemCount = all,
			UserData = new UserItemDataDto { UnplayedItemCount = left, PlayedPercentage = percent, Played = false },
		};

		Assert.Equal(1, CollectionBrowse.WatchState(Show(24, 20))); // the by-id read has no PlayedPercentage for a show
		Assert.Equal(0, CollectionBrowse.WatchState(Show(24, 24)));
		Assert.Equal(2, CollectionBrowse.WatchState(Show(24, 2)));

		// Silo's RecursiveItemCount (3) is under its unplayed count (5): no difference to read, only the signals that need no count
		Assert.Equal(0, CollectionBrowse.WatchState(Show(3, 5)));
		Assert.Equal(1, CollectionBrowse.WatchState(Show(3, 5, percent: 20)));
		Assert.Equal(2, CollectionBrowse.WatchState(Show(3, 5, percent: 95)));
		var played = Show(3, 5);
		played.UserData!.LastPlayedDate = new DateTimeOffset(2026, 11, 28, 1, 0, 0, TimeSpan.Zero);
		Assert.Equal(1, CollectionBrowse.WatchState(played));
		var counted = Show(3, 5);
		counted.UserData!.PlayCount = 2;
		Assert.Equal(1, CollectionBrowse.WatchState(counted));
	}
}
