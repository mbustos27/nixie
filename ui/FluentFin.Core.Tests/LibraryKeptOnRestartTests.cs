using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the restart sweep, 2026-12-07): what a user picks for a library outlives Nixie closing. Its sort is new here
/// (it lasted only for Back and R, and a library opened anew was Title A to Z); its view (the size, grid or list, Cinematic's
/// art) has been kept on this PC since 1.4.0, checked here over a restart for the first time. A restart is a new settings
/// service over the same file and a new page, as a new run of Nixie has; nothing comes from the session's keeps
/// (<see cref="LibraryPlaces"/> is asked only by Back and R).
/// </summary>
public sealed class LibraryKeptOnRestartTests : IDisposable
{
	private static readonly DateTimeOffset Day = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-1123-kept-" + Guid.NewGuid().ToString("N"));

	private static readonly BaseItemDto Movies = new() { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	private static readonly BaseItemDto Shows = new() { Id = Guid.NewGuid(), Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };

	// added 30, 2, 10, 1 and 20 days ago: newest first is Delta, Bravo, Charlie, Echo, Alpha
	private static readonly BaseItemDto[] Films =
	[
		Film("Alpha", 30, played: true),
		Film("Bravo", 2),
		Film("Charlie", 10),
		Film("Delta", 1),
		Film("Echo", 20),
	];

	private static BaseItemDto Film(string name, int addedDaysAgo, bool played = false) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Movie,
		DateCreated = Day.AddDays(-addedDaysAgo),
		UserData = new UserItemDataDto { Played = played },
	};

	public void Dispose() => TestFolder.Delete(_root);

	// a run of Nixie: the settings file as the last run left it
	private LocalSettingsService Start()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	// the library opened anew (from the top bar or Home: not Back, not R)
	private static async Task<LibraryViewModel> Open(ILocalSettingsService settings, Guid user, BaseItemDto library)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(user);
		client.SetupLibrary(Films);
		client.Setup(x => x.GetPlaylistItems(It.IsAny<Guid>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. Films] });
		var vm = new LibraryViewModel(client.Object, settings) { ReloadedInPlace = () => false };
		await vm.OnNavigatedTo(library);
		return vm;
	}

	private static List<string> Names(LibraryViewModel vm) => [.. vm.Items.Select(x => x.Name)];

	[Fact]
	public async Task TheSortPickedInTheSortMenu_OpensTheLibraryTheSame_AfterARestart_WithItsFiltersToo()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending, "Title · A to Z"), (vm.SortBy, vm.Order, vm.SortText));
		vm.Filter.Unwatched = true;
		vm.UpdateSortBy(ItemSortBy.DateCreated); // the Sort menu's Date added

		var again = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending, "Date added · newest first", "Date added, newest first, Sort"), (again.SortBy, again.Order, again.SortText, again.SortButtonName));
		Assert.Equal(["Delta", "Bravo", "Charlie", "Echo"], Names(again)); // Alpha is watched
		Assert.True(again.Filter.Unwatched); // Nixie 1.13 (qol #16): the filters are kept too (LibraryFiltersKeptTests); they started clear until then
		Assert.Equal((0, true), (again.FocusRequest, again.ArrivalFocus)); // the first card, as any library opened anew
		Assert.True(again.IsRecentSort); // so the strip's Recently added is lit, as it is for this sort
		Assert.Equal(LetterRowMode.Directions, again.LetterRow);
	}

	// the other ways to the direction: the direction button, and the letter row's directions
	[Fact]
	public async Task TheDirectionButton_AndTheLetterRowsDirections_AreKept_AfterARestart()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.ToggleSortOrder(); // the direction button: Z to A

		var again = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.Name, SortOrder.Descending, "Z to A, switch to A to Z"), (again.SortBy, again.Order, again.SortOrderButtonName));
		Assert.Equal(["Echo", "Delta", "Charlie", "Bravo", "Alpha"], Names(again));

		again.UpdateSortBy(ItemSortBy.PremiereDate);
		again.UpdateSortOrder(SortOrder.Ascending); // the letter row's "oldest first"
		var third = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.PremiereDate, SortOrder.Ascending), (third.SortBy, third.Order));

		third.UpdateSortBy(ItemSortBy.PremiereDate); // the key in use picked again turns it
		var fourth = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.PremiereDate, SortOrder.Descending), (fourth.SortBy, fourth.Order));
	}

	[Fact]
	public async Task RecentlyAdded_IsKept_AsTheSortItIs_AndOffAgainToo()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.TogglePreset(LibraryPreset.RecentlyAdded);

		var again = await Open(Start(), user, Movies);
		Assert.True(again.IsRecentSort);
		Assert.True(again.Presets.Single(x => x.Preset.Kind == LibraryPresetKind.RecentlyAdded).IsOn);
		again.TogglePreset(LibraryPreset.RecentlyAdded); // off: titles A to Z

		var third = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending, false), (third.SortBy, third.Order, third.IsRecentSort));
		third.TogglePreset(LibraryPreset.Unwatched); // a filter: no sort kept for it (no write)
		Assert.Equal("Name,ascending", KeptChoices.Read(Start(), null, user, LibrarySorts.ViewOf(Movies.Id!.Value)));
	}

	[Fact]
	public async Task EachLibrary_AndEachUser_KeepsItsOwnSort()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.UpdateSortBy(ItemSortBy.DateCreated);

		var shows = await Open(Start(), user, Shows);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (shows.SortBy, shows.Order));
		var someoneElse = await Open(Start(), Guid.NewGuid(), Movies);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (someoneElse.SortBy, someoneElse.Order));
		var mine = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending), (mine.SortBy, mine.Order));
	}

	[Fact]
	public async Task APlaylist_OpensInItsOwnOrder_AfterARestart_ASortPickedInItIsNotKept()
	{
		var user = Guid.NewGuid();
		var playlist = new BaseItemDto { Id = Guid.NewGuid(), Name = "Road trip", Type = BaseItemDto_Type.Playlist };
		var vm = await Open(Start(), user, playlist);
		Assert.True(vm.InPlaylistOrder);
		vm.UpdateSortBy(ItemSortBy.DateCreated);
		Assert.False(vm.InPlaylistOrder);

		var again = await Open(Start(), user, playlist);
		Assert.True(again.InPlaylistOrder);
		Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta", "Echo"], Names(again));
		Assert.Null(KeptChoices.Read(Start(), null, user, LibrarySorts.ViewOf(playlist.Id!.Value)));
	}

	// "My rating" kept from a native Silo sign-in, the watchlist's order from one: where Sort doesn't offer them, the library opens
	// by title, and the kept sort stays for when it is offered again (nothing is written on a load)
	[Theory]
	[InlineData("my-rating,descending")]
	[InlineData("watchlist,descending")]
	public async Task AKeptSortThatSortDoesntOfferNow_OpensByTitle_AndStaysKept(string kept)
	{
		var user = Guid.NewGuid();
		KeptChoices.Save(Start(), null, user, LibrarySorts.ViewOf(Movies.Id!.Value), kept);

		var vm = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (vm.SortBy, vm.Order));
		Assert.Equal(kept, KeptChoices.Read(Start(), null, user, LibrarySorts.ViewOf(Movies.Id!.Value)));
	}

	// a setting hand-edited, or of the wrong kind: the library opens by title and never fails. A value that can't be read is never saved
	// over (1.12.3, the review's Minor: one pick over it wiped every kept choice), so the pick is the page's for the run; one that reads
	// but names a sort Sort doesn't know is kept over by the next pick, as any
	[Theory]
	[InlineData("{ \"KeptChoices\": 5 }", false)]
	[InlineData("{ \"KeptChoices\": { \"a\": 1 } }", false)]
	[InlineData("{ \"KeptChoices\": [ { \"User\": 3 }, null, { \"View\": \"x\" } ] }", false)]
	[InlineData("{ \"KeptChoices\": [ { \"User\": \"USER\", \"View\": \"VIEW\", \"Value\": \"Name,sideways\" } ] }", true)]
	public async Task AKeptSettingThatCantBeRead_OpensByTitle_AndTheNextPickIsKept_OnlyWhereTheValueReads(string json, bool reads)
	{
		var user = Guid.NewGuid();
		Directory.CreateDirectory(_root);
		File.WriteAllText(Path.Combine(_root, KnownFolders.SettingsFileName),
			json.Replace("USER", user.ToString("N"), StringComparison.Ordinal).Replace("VIEW", LibrarySorts.ViewOf(Movies.Id!.Value), StringComparison.Ordinal));

		var vm = await Open(Start(), user, Movies);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending, LoadStatus.Loaded), (vm.SortBy, vm.Order, vm.State.Status));
		vm.UpdateSortBy(ItemSortBy.Runtime);
		Assert.Equal((ItemSortBy.Runtime, SortOrder.Ascending), (vm.SortBy, vm.Order)); // the page's, for this run

		var again = await Open(Start(), user, Movies);
		Assert.Equal(reads ? (ItemSortBy.Runtime, SortOrder.Ascending) : (ItemSortBy.Name, SortOrder.Ascending), (again.SortBy, again.Order));
	}

	// kept since 1.4.0 (LibraryViews); its test kept it in a mock: here over a restart, per library
	[Fact]
	public async Task TheView_ItsSizeGridOrListAndArt_IsKept_AfterARestart()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		Assert.Equal((LibraryDensity.Medium, LibraryLayout.Grid, LibraryArt.Stills), (vm.Density, vm.Layout, vm.Art));
		vm.SetDensity(LibraryDensity.Large);
		vm.SetArt(LibraryArt.Posters);

		var again = await Open(Start(), user, Movies);
		Assert.Equal((LibraryDensity.Large, LibraryLayout.Grid, LibraryArt.Posters, false), (again.Density, again.Layout, again.Art, again.IsList));
		again.SetLayout(LibraryLayout.List);

		var third = await Open(Start(), user, Movies);
		Assert.Equal((LibraryLayout.List, true), (third.Layout, third.IsList));
		var shows = await Open(Start(), user, Shows);
		Assert.Equal((LibraryDensity.Medium, LibraryLayout.Grid, LibraryArt.Stills), (shows.Density, shows.Layout, shows.Art));
	}

	[Fact]
	public void EverySortSortCanOffer_ReadsBack_ByName_AndAnOddOneIsNone()
	{
		foreach (var key in LibraryBrowse.SortKeysWith(watchlist: true, myRating: true))
		{
			foreach (var order in new[] { SortOrder.Ascending, SortOrder.Descending })
			{
				Assert.Equal((key, order), LibrarySorts.Decode(LibrarySorts.Encode(key, order)));
			}
		}

		Assert.Equal("my-rating,descending", LibrarySorts.Encode(LibraryBrowse.MyRating, SortOrder.Descending));
		Assert.Equal("DateCreated,ascending", LibrarySorts.Encode(ItemSortBy.DateCreated, SortOrder.Ascending));
		foreach (var odd in new[] { null, "", "Name", "Name,up", "name,ascending", "Name,ascending,x", "IsFavoriteOrLiked,descending", $"{(int)ItemSortBy.DateCreated},descending", "Album,ascending" })
		{
			Assert.Null(LibrarySorts.Decode(odd));
		}
	}

	[Fact]
	public void TheKeep_HoldsTheNewest_AndWritesOnlyWhatChanged()
	{
		var store = new List<KeptChoice>();
		var writes = 0;
		var settings = new Mock<ILocalSettingsService>();
		settings.Setup(x => x.ReadSetting(KeptChoices.Key, It.IsAny<List<KeptChoice>?>())).Returns(() => new List<KeptChoice>(store));
		settings.Setup(x => x.SaveSetting(KeptChoices.Key, It.IsAny<List<KeptChoice>>())).Callback<string, List<KeptChoice>>((_, v) => { writes++; store = [.. v]; });
		var user = Guid.NewGuid();

		for (var i = 0; i < KeptChoices.MostKept + 5; i++)
		{
			KeptChoices.Save(settings.Object, null, user, $"view{i}", "on");
		}

		Assert.Equal(KeptChoices.MostKept, store.Count);
		Assert.Null(KeptChoices.Read(settings.Object, null, user, "view4"));
		Assert.Equal("on", KeptChoices.Read(settings.Object, null, user, "view5"));
		Assert.Equal("on", KeptChoices.Read(settings.Object, null, user, $"view{KeptChoices.MostKept + 4}"));
		Assert.Null(KeptChoices.Read(settings.Object, null, Guid.NewGuid(), "view5")); // per user

		var before = writes;
		KeptChoices.Save(settings.Object, null, user, "view5", "on"); // the same again: no write
		KeptChoices.Save(settings.Object, null, user, "never", null);
		Assert.Equal(before, writes);
		KeptChoices.Save(settings.Object, null, user, "view5", null); // forgotten
		Assert.Null(KeptChoices.Read(settings.Object, null, user, "view5"));
		KeptChoices.Save(settings.Object, null, Guid.Empty, "view6", "on"); // nobody's: not kept
		Assert.Equal(before + 1, writes);
		Assert.Null(KeptChoices.Read(null, null, user, "view5"));
	}
}
