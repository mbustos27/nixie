using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.13 (qol #16, the QOL pass of 2026-12-07): a library's filters outlive Nixie closing, as its sort (1.12.3) and its view
/// (1.4.0) do. A restart is a new settings service over the same file and a new page, as a new run of Nixie has.
/// </summary>
public sealed class LibraryFiltersKeptTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-113-filters-" + Guid.NewGuid().ToString("N"));

	private static readonly BaseItemDto Movies = new() { Id = Guid.NewGuid(), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	private static readonly BaseItemDto Shows = new() { Id = Guid.NewGuid(), Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows };

	private static readonly BaseItemDto[] Films =
	[
		Film("Alpha", ["Comedy"], 1999, played: true),
		Film("Bravo", ["Drama"], 2004),
		Film("Charlie", ["Comedy", "Drama"], 2004, favorite: true),
		Film("Delta", ["Horror"], 2010),
	];

	private static BaseItemDto Film(string name, string[] genres, int year, bool played = false, bool favorite = false) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Movie,
		Genres = [.. genres],
		ProductionYear = year,
		UserData = new UserItemDataDto { Played = played, IsFavorite = favorite },
	};

	public void Dispose() => TestFolder.Delete(_root);

	private LocalSettingsService Start()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	private static async Task<LibraryViewModel> Open(ILocalSettingsService settings, Guid user, BaseItemDto library, bool reloaded = false)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(user);
		client.SetupLibrary(Films);
		client.Setup(x => x.GetPlaylistItems(It.IsAny<Guid>())).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. Films] });
		var vm = new LibraryViewModel(client.Object, settings) { ReloadedInPlace = () => reloaded };
		await vm.OnNavigatedTo(library);
		return vm;
	}

	private static List<string> Names(LibraryViewModel vm) => [.. vm.Items.Select(x => x.Name)];

	[Fact]
	public async Task TheFiltersPicked_OpenTheLibraryTheSame_AfterARestart()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.Filter.Genres.Add("Comedy");
		vm.Filter.Unwatched = true;
		Assert.Equal(["Charlie"], Names(vm));

		var again = await Open(Start(), user, Movies);
		Assert.Equal(["Comedy"], again.Filter.Genres);
		Assert.True(again.Filter.Unwatched);
		Assert.Equal(["Charlie"], Names(again));
		// what the user sees: the applied-filter chips, each with its X (the way out), and the Filter button's count
		Assert.Equal(["Comedy", "Unwatched"], again.AppliedFilters.Select(f => f.Label).Order(StringComparer.Ordinal));
		Assert.Equal(1, again.FilterCount); // the Filter button counts the menu's values (Unwatched is the strip's switch, lit)
		Assert.True(again.Presets.Single(x => x.Preset.Kind == LibraryPresetKind.Unwatched).IsOn);
	}

	[Fact]
	public async Task EveryKind_IsKept_YearsRatingsTagsFavorites()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.Filter.Years.Add("2004");
		vm.Filter.Favorites = true;
		vm.Filter.Tags.Add("cult");
		vm.Filter.OfficialRatings.Add("PG-13");

		var again = await Open(Start(), user, Movies);
		Assert.Equal(["2004"], again.Filter.Years);
		Assert.True(again.Filter.Favorites);
		Assert.Equal(["cult"], again.Filter.Tags);
		Assert.Equal(["PG-13"], again.Filter.OfficialRatings);
	}

	[Fact]
	public async Task ClearFilters_AndEachChipsX_AreKeptToo_SoTheWayOutLasts()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.Filter.Genres.Add("Drama");
		vm.Filter.Unwatched = true;
		var second = await Open(Start(), user, Movies);
		second.RemoveFilter(second.AppliedFilters.Single(f => f.Group == FilterGroup.Genres));
		var third = await Open(Start(), user, Movies);
		Assert.Empty(third.Filter.Genres);
		Assert.True(third.Filter.Unwatched);

		third.ClearFilters();
		var fourth = await Open(Start(), user, Movies);
		Assert.Equal(0, fourth.FilterCount);
		Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta"], Names(fourth));
		Assert.Null(KeptChoices.Read(Start(), null, user, LibraryFilterKeep.ViewOf(Movies.Id!.Value))); // nothing on: nothing kept
	}

	// the review of the qol stream (Minor 4): a Nixie collection that turns Unwatched on (its rule) had it kept, and after a restart the
	// library opened on Unwatched without the collection. Not kept now; the user's own Unwatched still is, the collection on or not
	[Fact]
	public async Task AnUnwatchedANixieCollectionTurnedOn_IsNotKept_TheUsersOwnIs()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		var made = LibraryPreset.ForCollection("nixie:test:comedies", "Comedies", new HashSet<Guid> { Films[0].Id!.Value, Films[2].Id!.Value });
		var collection = made with { Filter = made.Filter with { Unwatched = true } };

		vm.TogglePreset(collection);
		Assert.True(vm.Filter.Unwatched);
		Assert.Equal(["Charlie"], Names(vm));
		vm.Filter.Genres.Add("Comedy"); // the user's own filter, the collection still on: kept, without the collection's Unwatched
		var again = await Open(Start(), user, Movies);
		Assert.Equal((false, null), (again.Filter.Unwatched, again.Filter.Preset));
		Assert.Equal(["Comedy"], again.Filter.Genres);
		Assert.Equal(["Alpha", "Charlie"], Names(again));

		vm.TogglePreset(collection); // the collection off (its Unwatched stays lit, as before): still not the user's
		vm.Filter.Genres.Clear();
		Assert.Null(KeptChoices.Read(Start(), null, user, LibraryFilterKeep.ViewOf(Movies.Id!.Value)));

		vm.Filter.Unwatched = false; // the user's: off and on again in the Filter menu
		vm.Filter.Unwatched = true;
		var third = await Open(Start(), user, Movies);
		Assert.True(third.Filter.Unwatched);

		// the user's Unwatched on first: a collection that would turn it on changes nothing kept
		third.TogglePreset(collection);
		third.Filter.Years.Add("2004");
		var fourth = await Open(Start(), user, Movies);
		Assert.True(fourth.Filter.Unwatched);
		Assert.Equal(["2004"], fourth.Filter.Years);
	}

	[Fact]
	public async Task EachLibrary_AndEachUser_KeepsItsOwnFilters()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.Filter.Genres.Add("Horror");

		var shows = await Open(Start(), user, Shows);
		Assert.Empty(shows.Filter.Genres);
		var someoneElse = await Open(Start(), Guid.NewGuid(), Movies);
		Assert.Empty(someoneElse.Filter.Genres);
		var mine = await Open(Start(), user, Movies);
		Assert.Equal(["Horror"], mine.Filter.Genres);
	}

	[Fact]
	public async Task AFilterThatMatchesNothingNow_StillOpens_SayingSo_WithItsChipToTakeItOff()
	{
		var user = Guid.NewGuid();
		var settings = Start();
		LibraryFilterKeep.Save(settings, null, user, Movies.Id!.Value, new LibraryFilterKeep.Kept(false, false, false, ["Western"], [], [], []));

		var vm = await Open(Start(), user, Movies);
		Assert.Empty(vm.Items);
		Assert.Equal("Remove filter Western", Assert.Single(vm.AppliedFilters).Name);
		vm.RemoveFilter(vm.AppliedFilters.Single());
		Assert.Equal(4, vm.Items.Count);
	}

	[Fact]
	public async Task AKeptGenreTheLibraryNoLongerHas_IsListedTicked_AndCanBeTakenOffAlone()
	{
		// Nixie 1.14 (1.13's known issue, BH-113 m6): "Western" kept beside "Comedy", the library's westerns gone since. The Filter
		// menu listed only the genres the titles have, so Western stayed on, unseen, and Clear filters (dropping Comedy too) was the way out
		var user = Guid.NewGuid();
		LibraryFilterKeep.Save(Start(), null, user, Movies.Id!.Value, new LibraryFilterKeep.Kept(false, false, false, ["Comedy", "Western"], [], [], []));

		var vm = await Open(Start(), user, Movies);
		var genres = vm.Facets.Single(x => x.Group == FilterGroup.Genres);
		var western = genres.Options.Single(x => x.Value == "Western");
		Assert.True(western.IsChecked);
		Assert.True(western.IsAvailable, "listed but can't be taken off");
		Assert.Equal((0, "Western, 0 titles"), (western.Count, western.Name));
		Assert.Equal(["Comedy", "Drama", "Horror", "Western"], genres.Options.Select(x => x.Value)); // in its place, A to Z
		Assert.Equal(2, genres.Options.Count(x => x.IsChecked));

		western.IsChecked = false;
		Assert.Equal(["Alpha", "Charlie"], Names(vm)); // Comedy stays
		var again = await Open(Start(), user, Movies); // a restart: Comedy kept alone
		Assert.Equal(["Comedy"], again.Filter.Genres);
		Assert.DoesNotContain(again.Facets.Single(x => x.Group == FilterGroup.Genres).Options, x => x.Value == "Western");
	}

	[Fact]
	public async Task OpeningWithKeptFilters_ChangesNothingKept_AndBackOrR_UseTheirOwnPlace()
	{
		var user = Guid.NewGuid();
		var vm = await Open(Start(), user, Movies);
		vm.Filter.Genres.Add("Comedy");
		var view = LibraryFilterKeep.ViewOf(Movies.Id!.Value);
		var kept = KeptChoices.Read(Start(), null, user, view);
		Assert.NotNull(kept);

		_ = await Open(Start(), user, Movies);
		Assert.Equal(kept, KeptChoices.Read(Start(), null, user, view)); // the open read it, as it was

		// R (or Back): the session's place wins over the kept filters
		vm.Filter.Genres.Clear();
		vm.Filter.Genres.Add("Drama");
		vm.LeftAt(null);
		var reloaded = await Open(Start(), user, Movies, reloaded: true);
		Assert.Equal(["Drama"], reloaded.Filter.Genres);
	}

	[Fact]
	public async Task APlaylist_NeverKeepsOrTakesFilters()
	{
		var user = Guid.NewGuid();
		var playlist = new BaseItemDto { Id = Guid.NewGuid(), Name = "Mix", Type = BaseItemDto_Type.Playlist };
		var vm = await Open(Start(), user, playlist);
		vm.Filter.Genres.Add("Drama");
		Assert.Null(KeptChoices.Read(Start(), null, user, LibraryFilterKeep.ViewOf(playlist.Id!.Value)));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("not json")]
	[InlineData("{}")]
	[InlineData("{\"G\": [\" \", \"\"]}")]
	public void AValueThatCantBeRead_OrSaysNothing_IsNoFilter(string? text) => Assert.Null(LibraryFilterKeep.Decode(text));

	[Fact]
	public void TheValue_IsShort_AndRoundTrips()
	{
		var kept = new LibraryFilterKeep.Kept(true, false, true, ["Comedy", "Drama"], [], ["1999"], []);
		var text = LibraryFilterKeep.Encode(kept);
		Assert.Equal("{\"U\":true,\"W\":true,\"G\":[\"Comedy\",\"Drama\"],\"Y\":[\"1999\"]}", text);
		var back = LibraryFilterKeep.Decode(text)!;
		Assert.Equal((true, false, true), (back.Unwatched, back.Favorites, back.Watchlist));
		Assert.Equal(["Comedy", "Drama"], back.Genres);
		Assert.Equal(["1999"], back.Years);
		Assert.Null(LibraryFilterKeep.Encode(new LibraryFilterKeep.Kept(false, false, false, [], [], [], [])));
	}
}
