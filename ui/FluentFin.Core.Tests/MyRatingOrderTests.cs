using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Journal;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12 (silo, B4): "My rating" in the Library's Sort and the Collection page's Order, where the server keeps ratings (a native Silo
/// sign-in): the user's stars, highest first (lowest first when turned), the titles not rated last either way; kept across Back; a kept
/// "My rating" of a sign-in that no longer offers it opens in the page's own order; the grid sorts again when a rating changes. A Jellyfin
/// sign-in's menus are as before.
/// </summary>
public sealed class MyRatingOrderTests
{
	static MyRatingOrderTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	internal sealed class Ratings : IMyRatings
	{
		public bool Offered { get; set; } = true;

		public Dictionary<Guid, int> Of { get; } = [];

		public int RatingOf(Guid id) => Of.GetValueOrDefault(id);

		public int Reads { get; private set; }

		public IReadOnlyDictionary<Guid, int> Now()
		{
			Reads++;
			return new Dictionary<Guid, int>(Of);
		}

		public event EventHandler? Changed;

		public int Listeners => Changed?.GetInvocationList().Length ?? 0;

		public void Change(Guid id, int rating)
		{
			Of[id] = rating;
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	private static BaseItemDto Movie(string name, int i) => new()
	{
		Id = new Guid(i + 1, 112, 4, new byte[8]), Name = name, SortName = name, Type = BaseItemDto_Type.Movie, CommunityRating = 9 - i,
		ProductionYear = 1990 + i, PremiereDate = new DateTimeOffset(1990 + i, 1, 1, 0, 0, 0, TimeSpan.Zero), UserData = new UserItemDataDto(),
	};

	private static readonly string[] Names = ["Arrival", "Blade Runner", "Collateral", "Drive", "Elysium", "Fargo"];

	private static List<BaseItemDto> Films() => [.. Names.Select(Movie)];

	private static Guid IdOf(string name) => new(Array.IndexOf(Names, name) + 1, 112, 4, new byte[8]);

	// Arrival 9, Collateral 4, Elysium 9 (a tie: by title), Fargo 2; Blade Runner and Drive not rated
	private static Ratings Rated(bool offered = true)
	{
		var ratings = new Ratings { Offered = offered };
		ratings.Of[IdOf("Arrival")] = 9;
		ratings.Of[IdOf("Collateral")] = 4;
		ratings.Of[IdOf("Elysium")] = 9;
		ratings.Of[IdOf("Fargo")] = 2;
		return ratings;
	}

	// ---- the Library

	private static LibraryViewModel Library(IMyRatings? ratings, out Mock<IJellyfinClient> client, Guid? user = null)
	{
		client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(user ?? Guid.NewGuid());
		client.SetupLibrary(Films());
		return new LibraryViewModel(client.Object, myRatings: ratings);
	}

	private static string Grid(LibraryViewModel vm) => string.Join(" | ", vm.Items.Select(x => x.Dto.Name));

	[Fact]
	public async Task TheLibrarysSort_OffersMyRating_OnlyWhereTheServerKeepsRatings()
	{
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", CollectionType = BaseItemDto_CollectionType.Movies };
		var silo = Library(Rated(), out _);
		var jellyfin = Library(null, out _);
		var ended = Library(Rated(offered: false), out _);
		await silo.OnNavigatedTo(movies);

		Assert.Equal(LibraryBrowse.SortKeys.Append(LibraryBrowse.MyRating), silo.SortKeys);
		Assert.Equal(LibraryBrowse.SortKeys, jellyfin.SortKeys);
		Assert.Equal(LibraryBrowse.SortKeys, ended.SortKeys);
		Assert.DoesNotContain(LibraryBrowse.MyRating, LibraryBrowse.SortKeys); // never one of the server's own sorts

		jellyfin.UpdateSortBy(LibraryBrowse.MyRating); // not offered: nothing sorts by it
		Assert.Equal(ItemSortBy.Name, jellyfin.SortBy);
	}

	[Fact]
	public async Task MyRating_SortsHighestFirst_TheUnratedLast_AndTurnedLowestFirst_TheUnratedStillLast_AndSaysSo()
	{
		var vm = Library(Rated(), out _);
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", CollectionType = BaseItemDto_CollectionType.Movies });

		var ratings = (Ratings)vm.MyRatings!;
		vm.UpdateSortBy(LibraryBrowse.MyRating);

		Assert.Equal(1, ratings.Reads); // read once for the sort, not once a comparison
		Assert.Equal(SortOrder.Descending, vm.Order);
		Assert.Equal("Arrival | Elysium | Collateral | Fargo | Blade Runner | Drive", Grid(vm));
		Assert.Equal(("My rating", "My rating · highest first", "My rating, highest first, Sort"), (vm.SortName, vm.SortText, vm.SortButtonName));

		vm.UpdateSortBy(LibraryBrowse.MyRating); // picked again: turned

		Assert.Equal(SortOrder.Ascending, vm.Order);
		Assert.Equal("Fargo | Collateral | Arrival | Elysium | Blade Runner | Drive", Grid(vm));
		Assert.Equal("My rating · lowest first", vm.SortText);
	}

	[Fact]
	public async Task ARatingThatChanges_WhileTheLibraryIsShown_SortsItAgain_AndNotOnceItIsLeft()
	{
		var ratings = Rated();
		var vm = Library(ratings, out _);
		await vm.OnNavigatedTo(new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", CollectionType = BaseItemDto_CollectionType.Movies });
		vm.UpdateSortBy(LibraryBrowse.MyRating);

		ratings.Change(IdOf("Drive"), 10);

		Assert.StartsWith("Drive | Arrival | Elysium", Grid(vm), StringComparison.Ordinal);

		await vm.OnNavigatedFrom();
		Assert.Equal(0, ratings.Listeners); // nothing held by a page left
		var version = vm.RatingsVersion;
		ratings.Change(IdOf("Fargo"), 10);
		Assert.Equal(version, vm.RatingsVersion);
	}

	[Fact]
	public async Task MyRating_IsKeptAcrossBack_AndASignInThatNoLongerOffersIt_OpensByTitle()
	{
		var user = Guid.NewGuid();
		var library = new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", CollectionType = BaseItemDto_CollectionType.Movies };
		var vm = Library(Rated(), out _, user);
		await vm.OnNavigatedTo(library);
		vm.UpdateSortBy(LibraryBrowse.MyRating);
		vm.UpdateSortBy(LibraryBrowse.MyRating); // lowest first
		vm.LeftAt(vm.Items[2], offset: 0);
		await vm.OnNavigatedFrom();

		var back = Library(Rated(), out _, user);
		back.ComingBack = true;
		await back.OnNavigatedTo(library);

		Assert.Equal((LibraryBrowse.MyRating, SortOrder.Ascending), (back.SortBy, back.Order));
		Assert.Equal("Fargo | Collateral | Arrival | Elysium | Blade Runner | Drive", Grid(back));

		var signedOut = Library(Rated(offered: false), out _, user); // the Silo session ended meanwhile
		signedOut.ComingBack = true;
		await signedOut.OnNavigatedTo(library);

		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (signedOut.SortBy, signedOut.Order));
		Assert.Equal("Arrival | Blade Runner | Collateral | Drive | Elysium | Fargo", Grid(signedOut));
	}

	[Fact]
	public async Task BackToAKeptLibrary_SortsMyRatingByTheRatingsNow_AndListensAgain()
	{
		var ratings = Rated();
		var library = new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", CollectionType = BaseItemDto_CollectionType.Movies };
		var vm = Library(ratings, out _);
		await vm.OnNavigatedTo(library);
		vm.UpdateSortBy(LibraryBrowse.MyRating);
		await vm.OnNavigatedFrom();

		ratings.Of[IdOf("Drive")] = 10; // rated on its page meanwhile (the library wasn't listening)
		Assert.Equal(0, ratings.Listeners);
		await vm.Returned(library, stale: false);

		Assert.StartsWith("Drive | Arrival", Grid(vm), StringComparison.Ordinal);
		Assert.Equal(1, ratings.Listeners);
		ratings.Change(IdOf("Blade Runner"), 10);
		Assert.Contains("Blade Runner", Grid(vm).Split(" | ").Take(2));

		ratings.Offered = false; // the Silo session ended before the next Back
		await vm.OnNavigatedFrom();
		await vm.Returned(library, stale: false);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (vm.SortBy, vm.Order));
	}

	// ---- the Collection page

	private static CollectionViewModel Collection(IMyRatings? ratings, Guid user)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(user);
		client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(Films);
		var commands = new GlobalCommands(Mock.Of<INavigationServiceCore>(), client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());
		return new CollectionViewModel(client.Object, commands, ratings);
	}

	private static SmartCollection Made(string id) =>
		new(id, SmartCollectionKind.MicroGenre, "Slow Burn Crime", "why", false, [.. Names.Select(IdOf)]);

	private static string Shown(CollectionViewModel vm) => string.Join(" | ", vm.Entries.Select(x => x.Item.Dto.Name));

	[Fact]
	public async Task TheCollectionsOrder_MyRating_HighestFirst_TheUnratedLastEitherWay_OfferedOnlyOnSilo()
	{
		var ratings = Rated();
		var vm = Collection(ratings, Guid.NewGuid());
		await vm.OnNavigatedTo(new NixieCollection(Made("micro:b4-" + Guid.NewGuid().ToString("N"))));
		Assert.True(vm.OffersMyRating);

		vm.SetOrder(CollectionOrder.MyRating);

		Assert.Equal("Arrival | Elysium | Collateral | Fargo | Blade Runner | Drive", Shown(vm));
		Assert.Equal("Order: My rating", vm.OrderLabel);
		Assert.Equal("Highest first", vm.DirectionWords);

		vm.ToggleDirection();
		Assert.Equal("Fargo | Collateral | Elysium | Arrival | Blade Runner | Drive", Shown(vm)); // the cards turned, as every order turns them

		ratings.Change(IdOf("Blade Runner"), 1); // a sync brought one while the page is shown
		Assert.StartsWith("Blade Runner | Fargo", Shown(vm), StringComparison.Ordinal);

		var jellyfin = Collection(null, Guid.NewGuid());
		await jellyfin.OnNavigatedTo(new NixieCollection(Made("micro:b4j-" + Guid.NewGuid().ToString("N"))));
		var before = Shown(jellyfin);
		jellyfin.SetOrder(CollectionOrder.MyRating);
		Assert.False(jellyfin.OffersMyRating);
		Assert.Equal(CollectionOrder.Collection, jellyfin.Order); // not offered: the collection's own order
		Assert.Equal(before, Shown(jellyfin));
	}

	[Fact]
	public async Task TheCollectionsMyRating_IsKeptAcrossBack_AndOpensInItsOwnOrder_OnceNotOffered()
	{
		var user = Guid.NewGuid();
		var made = Made("micro:b4back-" + Guid.NewGuid().ToString("N"));
		var vm = Collection(Rated(), user);
		await vm.OnNavigatedTo(new NixieCollection(made));
		vm.SetOrder(CollectionOrder.MyRating);
		await vm.OnNavigatedFrom();

		var back = Collection(Rated(), user);
		back.KeepsPlace = () => true;
		await back.OnNavigatedTo(new NixieCollection(made));
		Assert.Equal(CollectionOrder.MyRating, back.Order);
		Assert.Equal("Arrival | Elysium | Collateral | Fargo | Blade Runner | Drive", Shown(back));

		var ended = Collection(Rated(offered: false), user);
		ended.KeepsPlace = () => true;
		await ended.OnNavigatedTo(new NixieCollection(made));
		Assert.Equal(CollectionOrder.Collection, ended.Order);
		Assert.False(ended.OffersMyRating);
	}

	[Fact]
	public async Task BackToAKeptCollection_OrdersMyRatingByTheRatingsNow()
	{
		var ratings = Rated();
		var vm = Collection(ratings, Guid.NewGuid());
		await vm.OnNavigatedTo(new NixieCollection(Made("micro:b4kept-" + Guid.NewGuid().ToString("N"))));
		vm.SetOrder(CollectionOrder.MyRating);
		await vm.OnNavigatedFrom();

		ratings.Of[IdOf("Drive")] = 10; // rated on its page meanwhile (the page wasn't listening)
		Assert.Equal(0, ratings.Listeners);
		await vm.Returned(new object(), stale: false);

		Assert.StartsWith("Drive | Arrival", Shown(vm), StringComparison.Ordinal);
		Assert.Equal(1, ratings.Listeners);
	}

	[Theory]
	[InlineData(10, "You gave Heat 5 stars")]
	[InlineData(9, "You gave Heat 4½ stars")]
	[InlineData(8, "You gave Heat 4 stars")]
	[InlineData(2, "You gave Heat 1 star")]
	[InlineData(1, "You gave Heat ½ star")]
	public void TheReason_SaysTheStars(int rating, string said) => Assert.Equal(said, ReasonFacts.Rated(" Heat ", rating));
}
