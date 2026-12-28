using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.6: the saved collections and the library index on disk: per server and user, and gone on sign-out.</summary>
[Collection(CollectionNamesSerial.Name)] // a saved filter's words use the tidied library name (static): not beside the tests that change it
public sealed class SmartCollectionStoreTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-smart-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly Mock<IJellyfinClient> _client = new();
	private Guid _user = Guid.NewGuid();

	public SmartCollectionStoreTests()
	{
		CollectionNames.RememberLibraries([]); // what an earlier test's client read: with its "Movies", "[HUB] Movies" isn't tidied
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_client.SetupGet(x => x.BaseUrl).Returns("http://server");
		_client.SetupGet(x => x.UserId).Returns(() => _user);
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder); // 1.7.1: the index's people pass may still be saving behind a test that ended
	}

	private SmartCollectionStore NewStore() => new(_client.Object, _homeCache, Path.Combine(_folder, "SmartCollections"), new CoreListLogger<SmartCollectionStore>());

	[Fact]
	public async Task ASavedFilter_IsKept_AndComesBackAfterARestart()
	{
		var library = new BaseItemDto { Id = Guid.NewGuid(), Name = "[HUB] Movies", CollectionType = BaseItemDto_CollectionType.Movies };
		var filter = new LibraryFilter { Unwatched = true };
		filter.Genres.Add("Comedy");
		filter.Genres.Add("Horror");

		var saved = await NewStore().SaveFilter("  Scary laughs ", library, filter);

		Assert.Equal("Scary laughs", saved.Title);
		Assert.Equal(SmartCollectionKind.Saved, saved.Kind);
		Assert.Equal("Your filter in Movies: Comedy, Horror · Unwatched", saved.Why);
		var again = Assert.Single(await NewStore().SavedAsync());
		Assert.Equal(saved.Id, again.Id);
		Assert.Equal(["Comedy", "Horror"], again.Filter!.Genres!);
		Assert.True(again.Filter.Unwatched);
	}

	[Fact]
	public async Task TheSameNameInTheSameLibrary_ReplacesTheEarlierOne()
	{
		var store = NewStore();
		var id = Guid.NewGuid();
		await store.SaveFilter("Mine", new SavedFilter(id, "Movies", Unwatched: true));
		await store.SaveFilter("mine", new SavedFilter(id, "Movies", Favorites: true));
		await store.SaveFilter("Mine", new SavedFilter(Guid.NewGuid(), "Shows"));

		var saved = await store.SavedAsync();

		Assert.Equal(2, saved.Count);
		Assert.True(saved.Single(x => x.Filter!.LibraryId == id).Filter!.Favorites);
		Assert.True(await store.RemoveSaved(saved[0].Id));
		Assert.Single(await store.SavedAsync());
	}

	[Fact]
	public async Task FavouritesAndSavedFilters_GoWhenTheUserSignsOut_AndAreNobodyElses()
	{
		var store = NewStore();
		await store.SetFavorite("franchise:2344", true);
		await store.SaveFilter("Mine", new SavedFilter(Guid.NewGuid(), "Movies"));
		var first = _user;

		_user = Guid.NewGuid(); // another user on the same PC
		Assert.Empty(await NewStore().FavoritesAsync());
		Assert.Empty(await NewStore().SavedAsync());

		_user = first;
		Assert.Equal(["franchise:2344"], await NewStore().FavoritesAsync());
		await _homeCache.Forget("http://server", first);
		await Task.Delay(200);
		Assert.Empty(await NewStore().FavoritesAsync());
		Assert.Empty(await store.SavedAsync());
	}

	// ---- 1.23.9 (the shipped-feature review's 4): pins and saved filters are never said saved when they weren't, nor written over ----

	private string StoreFile => Assert.Single(Directory.GetFiles(Path.Combine(_folder, "SmartCollections"), "*.json"));

	// another program holds the file (a backup, a virus scan), or the disk is full: nothing can be read from it or moved over it
	private FileStream Hold() => new(StoreFile, FileMode.Open, FileAccess.Read, FileShare.None);

	[Fact]
	public async Task ASaveThatCouldntBeWritten_IsNotSaidSaved_AndDoesNotShowUntilARestartTakesItAway()
	{
		var store = NewStore();
		await store.SetFavorite("franchise:2344", true, "The Matrix"); // the file is there, and this store holds it
		var library = Guid.NewGuid();

		using (Hold())
		{
			await Assert.ThrowsAsync<IOException>(() => store.SaveFilter("Mine", new SavedFilter(library, "Movies", Unwatched: true)));
		}

		Assert.Empty(await store.SavedAsync()); // it was "saved", and showed, and was gone after a restart
		Assert.Empty(await NewStore().SavedAsync());
		Assert.Equal(["franchise:2344"], await store.FavoritesAsync()); // what was kept before is still kept

		var saved = await store.SaveFilter("Mine", new SavedFilter(library, "Movies", Unwatched: true)); // the file free again: it saves
		Assert.Equal(saved.Id, Assert.Single(await NewStore().SavedAsync()).Id);
	}

	[Fact]
	public async Task AFileThatCouldntBeReadAtTheStart_IsNotNoPins_AndAnAutomaticSaveDoesNotWriteOverIt()
	{
		await NewStore().SetFavorite("franchise:2344", true, "The Matrix");
		await NewStore().SaveFilter("Mine", new SavedFilter(Guid.NewGuid(), "Movies", Unwatched: true));
		var store = NewStore(); // Nixie starts

		using (Hold())
		{
			Assert.Empty(await store.FavoritesAsync()); // held for a moment: nothing can be shown yet
		}

		// the day's lineup, the week's categories and the Spotlight are saved by themselves: they wrote "no pins, no filters" over the file
		await store.SaveLineupDay("2026-12-27", ["decade:movie:1990"]);
		await store.SaveCategoryWeek("2026-W52", new CategoryWeek(["genre:comedy"], null));
		await store.SaveSpotlightPick("2026-W52", "spotlight:one");

		Assert.Equal(["franchise:2344"], await NewStore().FavoritesAsync());
		Assert.Equal("Mine", Assert.Single(await NewStore().SavedAsync()).Title);
		Assert.Equal(["franchise:2344"], await store.FavoritesAsync()); // and the store that couldn't read it reads it at its next use
		Assert.Equal(["decade:movie:1990"], (await NewStore().LineupDaysAsync())["2026-12-27"]); // the automatic saves are kept too
	}

	[Fact]
	public async Task AnAutomaticSave_WhileTheFileIsHeld_WritesNothing_AndAPinThenIsNotSaidKept()
	{
		await NewStore().SetFavorite("franchise:2344", true, "The Matrix");
		var store = NewStore();

		using (Hold())
		{
			await store.SaveLineupDay("2026-12-27", ["decade:movie:1990"]);
			Assert.False(await store.SetFavorite("franchise:87096", true, "Avatar")); // can't be read: can't be kept, and says so
			await Assert.ThrowsAsync<IOException>(() => store.RemoveSaved("anything"));
		}

		Assert.Equal(["franchise:2344"], await NewStore().FavoritesAsync());
		Assert.True(await store.SetFavorite("franchise:87096", true, "Avatar"));
		Assert.Equal(new[] { "franchise:2344", "franchise:87096" }, (await NewStore().FavoritesAsync()).Order());
	}

	[Fact]
	public async Task APinMadeInAnotherWindow_SurvivesThisWindowsAutomaticSave_AndShowsHere()
	{
		var here = NewStore();
		var other = NewStore(); // a second window of Nixie: its own store over the same folder
		Assert.Empty(await here.FavoritesAsync()); // this window holds the file as it was

		Assert.True(await other.SetFavorite("franchise:2344", true, "The Matrix"));
		await other.SaveFilter("Mine", new SavedFilter(Guid.NewGuid(), "Movies", Unwatched: true));
		await here.SaveLineupDay("2026-12-27", ["decade:movie:1990"]); // this window's older copy went over the pin

		Assert.Equal(["franchise:2344"], await NewStore().FavoritesAsync());
		Assert.Equal("Mine", Assert.Single(await NewStore().SavedAsync()).Title);
		Assert.Equal(["franchise:2344"], await here.FavoritesAsync()); // and it shows in this window
		Assert.Equal(["decade:movie:1990"], (await other.LineupDaysAsync())["2026-12-27"]);
	}

	[Fact]
	public async Task TheIndex_IsSaved_ReadBackAtTheNextStart_AndForgottenOnSignOut()
	{
		var movies = new BaseItemDto { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies };
		var film = new BaseItemDto { Id = Guid.NewGuid(), Name = "The Matrix", Type = BaseItemDto_Type.Movie, ProductionYear = 1999 };
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([movies]);
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [film], TotalRecordCount = 1 });
		_client.Setup(x => x.GetLibraryPeoplePage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		var folder = Path.Combine(_folder, "LibraryIndex");
		using (var index = new LibraryIndex(_client.Object, _homeCache, folder, _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System))
		{
			var read = await index.GetAsync();
			Assert.Equal("The Matrix", Assert.Single(read!.Entries).Name);
			await index.Settled; // 1.7.1: saved behind the index it says is in (and again with its people)
		}

		// the next start: the saved index at once, with the server not answering
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null);
		using (var index = new LibraryIndex(_client.Object, _homeCache, folder, _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System))
		{
			var saved = await index.GetAsync();
			Assert.Equal("The Matrix", Assert.Single(saved!.Entries).Name);

			await _homeCache.Forget("http://server", _user);
			await Task.Delay(200);
			Assert.Null(index.Current);
			Assert.Empty(Directory.GetFiles(folder));
			Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories)); // 1.7.1 review M2: the note of its last read too
		}
	}
}
