using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the review's Major): a kept sort on a big library opened on a grid that shuffled for a minute. The pages came by title
/// and were sorted on the PC as they came, so with "Date added, newest first" kept, newer titles kept landing above the first screen, and
/// the first card, which the arrival gave the keyboard, slid out of view: Enter or Right acted on a card the user couldn't see. Now the
/// pages are asked in the sort shown wherever the server sorts by its key, so the first page is the true first screen and later pages go
/// after it; where only Nixie sorts (its own keys, a key the server doesn't sort by, a server that ignored the sort), the first card takes
/// the keyboard once every page is in, not before.
/// </summary>
public sealed class LibrarySortedPagesTests : IDisposable
{
	private static readonly DateTimeOffset Day = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-1123-pages-" + Guid.NewGuid().ToString("N"));

	private static readonly BaseItemDto Movies = new() { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	// 260 films over three pages: "Film 000" the oldest and the least played, "Film 259" the newest and the most played, so the newest is
	// in the last page by title
	private static readonly BaseItemDto[] Films = [.. Enumerable.Range(0, 260).Select(i => new BaseItemDto
	{
		Id = Guid.NewGuid(),
		Name = $"Film {i:D3}",
		SortName = $"film {i:D3}",
		Type = BaseItemDto_Type.Movie,
		DateCreated = Day.AddDays(i - 260),
		UserData = new UserItemDataDto { PlayCount = i },
	})];

	private static readonly BaseItemDto[] Newest = [.. Films.OrderByDescending(x => x.DateCreated)];

	private static readonly BaseItemDto[] MostPlayed = [.. Films.OrderByDescending(x => x.UserData!.PlayCount)];

	public void Dispose() => TestFolder.Delete(_root);

	private LocalSettingsService Settings()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	/// <summary>A server of <see cref="Films"/>: its first page at once, the rest held until <see cref="Rest"/> is set.</summary>
	private sealed class Server
	{
		public Mock<IJellyfinClient> Client { get; } = new();

		private readonly List<LibraryOrder> _asked = [];

		public List<LibraryOrder> Asked
		{
			get
			{
				lock (_asked)
				{
					return [.. _asked];
				}
			}
		}

		public TaskCompletionSource Rest { get; } = new();

		public Server(Guid user, Func<ItemSortBy, bool> sorts, Func<LibraryOrder, IReadOnlyList<BaseItemDto>> sends)
		{
			Client.SetupGet(x => x.UserId).Returns(user);
			Client.Setup(x => x.SortsLibraryBy(It.IsAny<ItemSortBy>())).Returns<ItemSortBy>(x => sorts(x));
			Client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
				.Returns<BaseItemDto, int, int, bool, CancellationToken>((_, start, limit, withTotal, _) => Serve(sends(LibraryOrder.ByTitle), start, limit, withTotal));
			Client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<LibraryOrder>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
				.Returns<BaseItemDto, LibraryOrder, int, int, bool, CancellationToken>((_, order, start, limit, withTotal, _) =>
				{
					lock (_asked)
					{
						_asked.Add(order);
					}

					return Serve(sends(order), start, limit, withTotal);
				});
		}

		private async Task<BaseItemDtoQueryResult?> Serve(IReadOnlyList<BaseItemDto> items, int start, int limit, bool withTotal)
		{
			if (start > 0)
			{
				await Rest.Task;
			}

			return LibraryPagesMock.Page(items, start, limit, withTotal);
		}
	}

	private static IReadOnlyList<BaseItemDto> ByTitle => Films;

	// Jellyfin: sorts by every key of the Sort menu but Nixie's own, and sends what it was asked
	private static Server Jellyfin(Guid user) => new(user, JellyfinClient.JellyfinSorts, order => order.IsByTitle ? ByTitle : Sorted(order));

	private static IReadOnlyList<BaseItemDto> Sorted(LibraryOrder order) => (order.SortBy, order.Order) switch
	{
		(ItemSortBy.DateCreated, SortOrder.Descending) => Newest,
		(ItemSortBy.PlayCount, SortOrder.Descending) => MostPlayed,
		_ => throw new InvalidOperationException($"not served: {order}"),
	};

	private static async Task<LibraryViewModel> Open(Server server, ILocalSettingsService? settings)
	{
		var vm = new LibraryViewModel(server.Client.Object, settings) { ReloadedInPlace = () => false };
		await vm.OnNavigatedTo(Movies);
		return vm;
	}

	private static string? First(LibraryViewModel vm) => vm.Items.FirstOrDefault()?.Name;

	[Fact]
	public async Task AKeptSortTheServerSortsBy_IsAskedOfIt_SoTheFirstCardIsTheNewest_AndStaysFirstWithTheKeyboard()
	{
		var user = Guid.NewGuid();
		var settings = Settings();
		LibrarySorts.Save(settings, null, user, Movies.Id!.Value, ItemSortBy.DateCreated, SortOrder.Descending); // Recently added, pressed once
		var server = Jellyfin(user);

		var vm = await Open(server, settings);
		Assert.True(vm.IsLoadingMore); // the rest still comes
		Assert.Equal(new LibraryOrder(ItemSortBy.DateCreated, SortOrder.Descending), server.Asked[0]); // (the next page is asked already, held)
		Assert.Equal("Film 259", First(vm)); // the newest of all, from the first page
		Assert.Equal((0, true, false), (vm.FocusRequest, vm.ArrivalFocus, vm.ArrivalWaits)); // the keyboard on it at once

		server.Rest.SetResult();
		await vm.RestLoaded;
		Assert.False(vm.IsLoadingMore);
		Assert.Equal(260, vm.Items.Count);
		Assert.Equal("Film 259", First(vm)); // nothing landed above it
		Assert.Equal(0, vm.FocusRequest); // still the card the keyboard was given
		Assert.Equal(Newest.Select(x => x.Name), vm.Items.Select(x => x.Name));
		Assert.All(server.Asked, x => Assert.Equal(new LibraryOrder(ItemSortBy.DateCreated, SortOrder.Descending), x)); // every page in it
	}

	[Fact]
	public async Task ByTitle_ThePagesAreAskedAsEver()
	{
		var server = Jellyfin(Guid.NewGuid());
		var vm = await Open(server, Settings());
		Assert.Empty(server.Asked); // the request without an order: by sort name, as every server was always asked
		Assert.Equal("Film 000", First(vm));
		Assert.Equal((0, true, false), (vm.FocusRequest, vm.ArrivalFocus, vm.ArrivalWaits));
		server.Rest.SetResult();
		await vm.RestLoaded;
	}

	[Fact]
	public async Task AKeptSortOnlyNixieSorts_GivesTheFirstCardTheKeyboard_OnlyOnceEveryPageIsIn()
	{
		// a native Silo sign-in sorts no library by play count: the pages come by title and are sorted here
		var user = Guid.NewGuid();
		var settings = Settings();
		LibrarySorts.Save(settings, null, user, Movies.Id!.Value, ItemSortBy.PlayCount, SortOrder.Descending);
		var server = new Server(user, key => key is ItemSortBy.Name or ItemSortBy.DateCreated, _ => ByTitle);

		var vm = await Open(server, settings);
		Assert.Empty(server.Asked); // by title
		Assert.Equal((ItemSortBy.PlayCount, SortOrder.Descending), (vm.SortBy, vm.Order));
		Assert.True(vm.IsLoadingMore);
		Assert.Equal((-1, false, true), (vm.FocusRequest, vm.ArrivalFocus, vm.ArrivalWaits)); // no keyboard on a card titles will land above

		server.Rest.SetResult();
		await vm.RestLoaded;
		Assert.Equal("Film 259", First(vm)); // the most played, once every page is in
		Assert.Equal((0, true, false), (vm.FocusRequest, vm.ArrivalFocus, vm.ArrivalWaits));
		Assert.True(vm.LateFocus); // a keyboard the user put elsewhere meanwhile (the toolbar, the search box) stays there
	}

	[Fact]
	public async Task AServerThatSendsTheTitleOrder_ForASortItWasAsked_IsSeenInTheFirstPage()
	{
		// Silo's Jellyfin layer leaves Critic rating out and answers by title: the first page isn't in the order asked
		var user = Guid.NewGuid();
		var settings = Settings();
		LibrarySorts.Save(settings, null, user, Movies.Id!.Value, ItemSortBy.DateCreated, SortOrder.Descending);
		var server = new Server(user, JellyfinClient.JellyfinSorts, _ => ByTitle);

		var vm = await Open(server, settings);
		Assert.Equal(new LibraryOrder(ItemSortBy.DateCreated, SortOrder.Descending), server.Asked[0]); // (the next page is asked already, held)
		Assert.Equal((-1, true), (vm.FocusRequest, vm.ArrivalWaits));

		server.Rest.SetResult();
		await vm.RestLoaded;
		Assert.Equal("Film 259", First(vm));
		Assert.Equal(0, vm.FocusRequest);
	}

	[Fact]
	public async Task TheUserMovingBeforeEveryPageIsIn_KeepsTheKeyboardWhereTheyPutIt()
	{
		var user = Guid.NewGuid();
		var settings = Settings();
		LibrarySorts.Save(settings, null, user, Movies.Id!.Value, ItemSortBy.PlayCount, SortOrder.Descending);
		var server = new Server(user, key => key == ItemSortBy.Name, _ => ByTitle);

		var vm = await Open(server, settings);
		vm.ShowingFrom(12); // the user scrolled
		Assert.False(vm.ArrivalWaits);
		server.Rest.SetResult();
		await vm.RestLoaded;
		Assert.Equal(-1, vm.FocusRequest);
		Assert.False(vm.ArrivalFocus);
	}

	[Fact]
	public async Task LeavingBeforeEveryPageIsIn_GivesNoKeyboardLater()
	{
		var user = Guid.NewGuid();
		var settings = Settings();
		LibrarySorts.Save(settings, null, user, Movies.Id!.Value, ItemSortBy.PlayCount, SortOrder.Descending);
		var server = new Server(user, key => key == ItemSortBy.Name, _ => ByTitle);

		var vm = await Open(server, settings);
		Assert.True(vm.ArrivalWaits);
		await vm.OnNavigatedFrom();
		Assert.False(vm.ArrivalWaits);
		server.Rest.SetResult();
		await vm.RestLoaded;
		Assert.Equal(-1, vm.FocusRequest);
	}

	[Fact]
	public async Task R_AsksThePagesInTheSortTheLibraryShows()
	{
		// nothing kept on this PC (no settings service): the sort R puts back is the session's (its place), asked of the server too
		var server = Jellyfin(Guid.NewGuid());
		var vm = await Open(server, settings: null);
		server.Rest.SetResult();
		await vm.RestLoaded;
		vm.UpdateSortBy(ItemSortBy.DateCreated);
		Assert.Empty(server.Asked);

		await vm.RefreshAsync(vm.Items[0]);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending), (vm.SortBy, vm.Order));
		Assert.Equal(new LibraryOrder(ItemSortBy.DateCreated, SortOrder.Descending), server.Asked.First());
		await vm.RestLoaded;
		Assert.Equal("Film 259", First(vm));
	}

	[Theory]
	[InlineData(ItemSortBy.Name, SortOrder.Ascending, new[] { ItemSortBy.SortName, ItemSortBy.ProductionYear }, new[] { SortOrder.Ascending, SortOrder.Ascending })]
	[InlineData(ItemSortBy.Name, SortOrder.Descending, new[] { ItemSortBy.SortName, ItemSortBy.ProductionYear }, new[] { SortOrder.Descending, SortOrder.Ascending })]
	[InlineData(ItemSortBy.DateCreated, SortOrder.Descending, new[] { ItemSortBy.DateCreated, ItemSortBy.SortName, ItemSortBy.ProductionYear }, new[] { SortOrder.Descending, SortOrder.Ascending, SortOrder.Ascending })]
	[InlineData(ItemSortBy.Runtime, SortOrder.Ascending, new[] { ItemSortBy.Runtime, ItemSortBy.SortName, ItemSortBy.ProductionYear }, new[] { SortOrder.Ascending, SortOrder.Ascending, SortOrder.Ascending })]
	[InlineData(LibraryBrowse.MyRating, SortOrder.Descending, new[] { ItemSortBy.SortName, ItemSortBy.ProductionYear }, new[] { SortOrder.Ascending, SortOrder.Ascending })]
	[InlineData(LibraryBrowse.WatchlistOrder, SortOrder.Descending, new[] { ItemSortBy.SortName, ItemSortBy.ProductionYear }, new[] { SortOrder.Ascending, SortOrder.Ascending })]
	public void Jellyfin_IsAskedTheKey_ThenTheTitle_AndNeverNixiesOwnKeys(ItemSortBy key, SortOrder order, ItemSortBy[] sortBy, SortOrder[] orders)
	{
		var (by, how) = JellyfinClient.JellyfinOrder(new LibraryOrder(key, order));
		Assert.Equal(sortBy, by);
		Assert.Equal(orders, how);
	}

	[Fact]
	public void Jellyfin_SortsEveryKeyOfTheSortMenu_ButNixiesOwn()
	{
		foreach (var key in LibraryBrowse.SortKeysWith(watchlist: true, myRating: true))
		{
			Assert.Equal(key is not (LibraryBrowse.MyRating or LibraryBrowse.WatchlistOrder), JellyfinClient.JellyfinSorts(key));
		}
	}
}
