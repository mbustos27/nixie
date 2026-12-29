using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.SmartCollections.Builders;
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

	// ---- 1.23.10 (the Silo review's Minors 2 and 3) ----

	// Wednesday 25 November 2026 in California: ISO week 48
	private static readonly DateTimeOffset Wednesday = new(2026, 11, 25, 20, 0, 0, TimeSpan.FromHours(-8));

	private string Key => HomeCache.FileKey("http://server", _user);

	// the store, with the file held by another program for as long as a build reads what was kept, and free again when it keeps
	private sealed class HeldWhileRead(SmartCollectionStore store, Func<IDisposable> hold) : ICategoryWeeks, ILineupDays, ISpotlightPicks
	{
		public int Reads { get; private set; }

		public int Saves { get; private set; }

		public async Task<IReadOnlyDictionary<string, CategoryWeek>> CategoryWeeksAsync(string? of = null)
		{
			Reads++;
			using (hold())
			{
				return await store.CategoryWeeksAsync(of);
			}
		}

		public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> LineupDaysAsync(string? of = null)
		{
			Reads++;
			using (hold())
			{
				return await store.LineupDaysAsync(of);
			}
		}

		public async Task<IReadOnlyDictionary<string, string>> SpotlightPicksAsync(string? of = null)
		{
			Reads++;
			using (hold())
			{
				return await store.SpotlightPicksAsync(of);
			}
		}

		public Task SaveCategoryWeek(string week, CategoryWeek shown, string? of = null, long? since = null)
		{
			Saves++;
			return store.SaveCategoryWeek(week, shown, of, since);
		}

		public Task SaveLineupDay(string day, IReadOnlyList<string> shown, string? of = null, long? since = null)
		{
			Saves++;
			return store.SaveLineupDay(day, shown, of, since);
		}

		public Task SaveSpotlightPick(string week, string id, string? of = null)
		{
			Saves++;
			return store.SaveSpotlightPick(week, id, of);
		}
	}

	[Fact]
	public async Task TheWeeksCategoriesAndTheDaysLineup_ChosenWhileTheFileCouldntBeRead_AreNotKeptOverTheOnesKept()
	{
		var week = FluentFin.Core.SmartCollections.Builders.SpotlightWeek.Of(Wednesday).Seed;
		var first = NewStore();
		await first.SaveCategoryWeek(week, new CategoryWeek(["micro:kept-a", "micro:kept-b"], "micro:kept-a"), Key);
		await first.SaveLineupDay("2026-11-25", ["kept:day"], Key);
		var before = File.ReadAllText(StoreFile);
		var held = new HeldWhileRead(NewStore(), Hold); // Nixie starts; a backup holds the file while the page's build reads it
		// films only: a library with none of the shows' summaries to wait for keeps its week at once
		var index = new IndexSnapshot([], MicroGenreFixture.Library(4_000, 0, seed: 7), new Dictionary<Guid, SeriesPlays>(), HasPeople: false, Wednesday) { Key = Key };

		var made = await CollectionLineup.BuildAsync(index, Wednesday, outside: FluentFin.Core.Outside.OutsideListsSnapshot.Empty, weeks: held);

		Assert.NotEmpty(made.Lineup.Categories); // shown, as chosen now
		Assert.True(held.Reads >= 2, $"{held.Reads} reads"); // the weeks and the days were asked for, and neither could be read
		Assert.Equal(before, File.ReadAllText(StoreFile)); // 1.23.9: this week's categories and the day's lineup were written over
		Assert.Equal(["micro:kept-a", "micro:kept-b"], (await NewStore().CategoryWeeksAsync(Key))[week].Ids);
		Assert.Equal(["kept:day"], (await NewStore().LineupDaysAsync(Key))["2026-11-25"]);

		// the file free at the next build: what it reads is what was kept, and what it keeps is written
		var free = NewStore();
		Assert.False(Assert.IsAssignableFrom<IKeptRead>(await free.CategoryWeeksAsync(Key)).Unread);
		await free.SaveLineupDay("2026-11-25", ["another:day"], Key);
		Assert.Equal(["another:day"], (await NewStore().LineupDaysAsync(Key))["2026-11-25"]);
	}

	[Fact]
	public async Task TheWeeksSpotlight_PickedWhileTheFileCouldntBeRead_IsNotKeptOverTheWeeksOwn()
	{
		static IndexEntry Title(int n, string name, double rating, string[]? genres = null) => new()
		{
			Id = Guid.Parse($"{n:D8}-0000-0000-0000-000000012310"),
			Name = name,
			Kind = IndexKind.Movie,
			Year = 2005,
			Genres = genres ?? ["Drama"],
			Tags = [],
			Rating = rating,
			Critic = 70,
			TagCount = 10,
			PrimaryTag = "p",
			RunTimeTicks = TimeSpan.FromMinutes(100).Ticks,
		};

		var week = FluentFin.Core.SmartCollections.Builders.SpotlightWeek.Of(Wednesday).Seed;
		await NewStore().SaveSpotlightPick(week, "spotlight:studio:kept", Key);
		var before = File.ReadAllText(StoreFile);
		List<IndexEntry> entries =
		[
			.. Enumerable.Range(0, 120).Select(i => Title(i + 1, $"Filler {i:D3}", 3.0 + (i % 40 * 0.1))),
			.. Enumerable.Range(0, 7).Select(i => Title(i + 200, $"Toy film {i}", 8.9 - (i * 0.1), ["Animation", "Family"]) with { Studios = ["Pixar"], Year = 1995 + (i * 2) }),
		];
		var index = new IndexSnapshot([], entries, new Dictionary<Guid, SeriesPlays>(), HasPeople: true, Wednesday) { Key = Key };
		var empty = FluentFin.Core.Outside.OutsideListsSnapshot.Empty;

		var held = new HeldWhileRead(NewStore(), Hold);
		var shown = Assert.Single(await SmartCollectionCatalog.BuildLaterAsync(index, Wednesday, outside: empty, picks: held));

		Assert.Equal("spotlight:studio:pixar", shown.Id); // shown, as picked now
		Assert.Equal(1, held.Reads);
		Assert.Equal(0, held.Saves); // 1.23.9: kept, over the week's own
		Assert.Equal(before, File.ReadAllText(StoreFile));
		Assert.Equal("spotlight:studio:kept", (await NewStore().SpotlightPicksAsync(Key))[week]);

		// read with the file free, a pick is kept as before
		var free = NewStore();
		Assert.Single(await SmartCollectionCatalog.BuildLaterAsync(index with { }, Wednesday, outside: empty, picks: free));
		Assert.Equal("spotlight:studio:pixar", (await NewStore().SpotlightPicksAsync(Key))[week]);
	}

	[Fact]
	public async Task HomesWeek_WhoseKeptClustersCantBeReadJustNow_IsNotWrittenWithoutThem()
	{
		var store = NewStore();
		await store.SaveCategoryWeek("2026-W48", new CategoryWeek(["micro:a"]) { Clusters = ["cluster:one"] }, Key);
		var before = File.ReadAllText(StoreFile);
		var home = new HomeViewModel.ClustersKept(new HeldWhileRead(NewStore(), Hold));

		await home.SaveCategoryWeek("2026-W48", new CategoryWeek(["micro:b"]), Key);

		Assert.Equal(before, File.ReadAllText(StoreFile));
	}

	private string Aside => Path.Combine(_folder, "SmartCollections", Key + ".damaged");

	[Theory]
	[InlineData("half")]     // cut short: a power loss, a disk fault
	[InlineData("version")]  // written by a version this one can't read
	[InlineData("pins")]     // JSON, with pins that are not a list
	public async Task ADamagedFile_IsKeptAsideOnce_BeforeItIsWrittenOver_AndAReadableOneIsNeverTouched(string how)
	{
		await NewStore().SetFavorite("franchise:2344", true, "The Matrix");
		await NewStore().SaveLineupDay("2026-12-26", ["decade:movie:1980"]); // an automatic save over a readable file ...
		Assert.False(File.Exists(Aside));                                    // ... keeps nothing aside
		var good = File.ReadAllText(StoreFile);
		var damaged = how switch
		{
			"half" => good[..(good.Length / 2)],
			"version" => good.Replace("\"Version\":1", "\"Version\":99", StringComparison.Ordinal),
			_ => good.Replace("\"Favorites\":[\"franchise:2344\"]", "\"Favorites\":{\"franchise:2344\":true}", StringComparison.Ordinal),
		};
		Assert.NotEqual(good, damaged);
		File.WriteAllText(StoreFile, damaged);

		var store = NewStore(); // Nixie starts
		Assert.Empty(await store.FavoritesAsync()); // nothing of it can be shown
		Assert.Equal(damaged, File.ReadAllText(StoreFile)); // and reading it changed nothing
		Assert.False(File.Exists(Aside));

		await store.SaveLineupDay("2026-12-27", ["decade:movie:1990"]); // the day's automatic save: 1.23.9 wrote over the pins here, for good

		Assert.Equal(damaged, File.ReadAllText(Aside)); // the file as it was, beside the new one
		Assert.Equal(["decade:movie:1990"], (await NewStore().LineupDaysAsync())["2026-12-27"]);

		var copied = File.GetLastWriteTimeUtc(Aside);
		Assert.True(await store.SetFavorite("franchise:87096", true, "Avatar")); // the saves after it are over this version's own file
		await NewStore().SaveLineupDay("2026-12-28", ["decade:movie:2000"]);
		Assert.Equal(damaged, File.ReadAllText(Aside));
		Assert.Equal(copied, File.GetLastWriteTimeUtc(Aside));

		// damaged again, later: the one copy kept is the newer
		File.WriteAllText(StoreFile, "{ again");
		await NewStore().SaveLineupDay("2026-12-29", ["decade:movie:2010"]);
		Assert.Equal("{ again", File.ReadAllText(Aside));
		Assert.Equal(new[] { Key + ".damaged", Key + ".json" }, Directory.GetFiles(Path.Combine(_folder, "SmartCollections")).Select(x => Path.GetFileName(x)).Order(StringComparer.Ordinal).ToArray());
	}

	[Fact]
	public async Task ADamagedFile_ThatCantBeCopiedAside_IsNotWrittenOver_AndAnEmptyOneKeepsTheCopyKeptBefore()
	{
		await NewStore().SetFavorite("franchise:2344", true, "The Matrix");
		File.WriteAllText(StoreFile, "{ damaged");
		Directory.CreateDirectory(Aside); // nothing can be copied there

		var store = NewStore();
		await store.SaveLineupDay("2026-12-27", ["decade:movie:1990"]);
		Assert.False(await store.SetFavorite("franchise:87096", true, "Avatar")); // not kept, and not said kept

		Assert.Equal("{ damaged", File.ReadAllText(StoreFile));

		Directory.Delete(Aside);
		Assert.True(await store.SetFavorite("franchise:87096", true, "Avatar"));
		Assert.Equal("{ damaged", File.ReadAllText(Aside));

		File.WriteAllText(StoreFile, ""); // emptied later: nothing in it to keep
		await NewStore().SaveLineupDay("2026-12-28", ["decade:movie:2000"]);
		Assert.Equal("{ damaged", File.ReadAllText(Aside));
		Assert.Equal(["decade:movie:2000"], (await NewStore().LineupDaysAsync())["2026-12-28"]);
	}

	[Fact]
	public async Task TheCopyKeptAside_GoesWithTheUsersFile_WhenTheySignOut()
	{
		await NewStore().SetFavorite("franchise:2344", true, "The Matrix");
		File.WriteAllText(StoreFile, "{ damaged");
		await NewStore().SaveLineupDay("2026-12-27", ["decade:movie:1990"]);
		Assert.True(File.Exists(Aside));
		var folder = Path.Combine(_folder, "SmartCollections");

		await _homeCache.Forget("http://server", _user);
		for (var i = 0; i < 100 && Directory.GetFiles(folder).Length > 0; i++)
		{
			await Task.Delay(20);
		}

		Assert.Empty(Directory.GetFiles(folder));
	}

	// 1.23.11 (the 1.23.10 review's Minor 5): the copy has no login to read (it is damaged JSON), so it counted as "login unknown" and
	// went when any other saved sign-in was removed
	[Fact]
	public async Task TheCopyKeptAside_StaysWhenAnotherSavedSignInIsRemoved_AndGoesWithItsOwn()
	{
		var alice = _user;
		var bob = Guid.NewGuid();
		_homeCache.SignedIn("http://server", alice, "server-id", "alice");
		_homeCache.SignedIn("http://server", bob, "server-id", "bob");
		await NewStore().SetFavorite("franchise:2344", true, "The Matrix");
		var aside = Aside; // alice's
		File.WriteAllText(StoreFile, "{ damaged");
		await NewStore().SaveLineupDay("2026-12-27", ["decade:movie:1990"]);
		Assert.Equal("{ damaged", File.ReadAllText(aside));
		_user = bob;
		await NewStore().SetFavorite("franchise:87096", true, "Avatar");
		var folder = Path.Combine(_folder, "SmartCollections");
		Assert.Equal(3, Directory.GetFiles(folder).Length); // alice's file and her copy, bob's file

		await _homeCache.ForgetLogin("server-id", "bob");
		for (var i = 0; i < 100 && Directory.GetFiles(folder).Length > 2; i++)
		{
			await Task.Delay(20);
		}

		await Task.Delay(100); // (the delete is one pass: nothing more goes after it)
		Assert.Equal("{ damaged", File.ReadAllText(aside)); // her copy is still there
		Assert.Equal(2, Directory.GetFiles(folder).Length); // with her file; bob's is gone

		await _homeCache.ForgetLogin("server-id", "alice");
		for (var i = 0; i < 100 && Directory.GetFiles(folder).Length > 0; i++)
		{
			await Task.Delay(20);
		}

		Assert.Empty(Directory.GetFiles(folder)); // and it goes with her own sign-in
	}

	// ---- 1.23.10 (the Silo review's Minor 7): two windows saving in the same instant ----

	[Fact]
	public async Task TwoWindowsPinningInTheSameInstant_KeepEveryPinOfBoth()
	{
		var here = NewStore();
		var other = NewStore(); // a second window of Nixie: its own store over the same file
		Assert.Empty(await here.FavoritesAsync());
		Assert.Empty(await other.FavoritesAsync());

		var said = await Task.WhenAll(Enumerable.Range(0, 25).SelectMany(i => new[]
		{
			Task.Run(() => here.SetFavorite($"franchise:{1000 + i}", true)),
			Task.Run(() => other.SetFavorite($"franchise:{2000 + i}", true)),
		}));

		Assert.All(said, Assert.True); // each was said kept ...
		Assert.Equal(50, (await NewStore().FavoritesAsync()).Count); // ... and each is: 1.23.9 lost the pins of whichever window wrote first
		Assert.Equal(50, (await here.FavoritesAsync()).Count);
	}

	[Fact]
	public async Task ASave_WaitsForAnotherWindowThatHoldsTheFile_AndReadsWhatItWrote()
	{
		var here = NewStore();
		Assert.True(await here.SetFavorite("franchise:1", true));
		var other = new UserFiles(Path.Combine(_folder, "SmartCollections"), _homeCache, new CoreListLogger<SmartCollectionStore>());

		Task<bool> save;
		using (Assert.IsAssignableFrom<IDisposable>(await other.AcrossProcesses(Key, TimeSpan.FromSeconds(30)))) // the other window is mid-save
		{
			save = Task.Run(() => here.SetFavorite("franchise:2", true));
			Assert.NotSame(save, await Task.WhenAny(save, Task.Delay(300))); // 1.23.9: it read and wrote meanwhile
			// what the other window writes while it holds the file: a pin of its own beside the first
			File.WriteAllText(StoreFile, File.ReadAllText(StoreFile).Replace("[\"franchise:1\"]", "[\"franchise:1\",\"franchise:3\"]", StringComparison.Ordinal));
		}

		Assert.True(await save.WaitAsync(TimeSpan.FromSeconds(30)));
		Assert.Equal(new[] { "franchise:1", "franchise:2", "franchise:3" }, (await NewStore().FavoritesAsync()).Order(StringComparer.Ordinal).ToArray());
	}

	[Fact]
	public async Task AWindowThatNeverLetsTheFileGo_IsNotWaitedForForever()
	{
		var here = NewStore();
		var other = new UserFiles(Path.Combine(_folder, "SmartCollections"), _homeCache, new CoreListLogger<SmartCollectionStore>());
		Directory.CreateDirectory(Path.Combine(_folder, "SmartCollections"));

		using (await other.AcrossProcesses(Key, TimeSpan.FromSeconds(30)))
		{
			Assert.Null(await other.AcrossProcesses(Key, TimeSpan.FromMilliseconds(50))); // held: not to be had
			Assert.True(await here.SetFavorite("franchise:1", true).WaitAsync(TimeSpan.FromSeconds(30))); // saved all the same, after its wait
		}

		Assert.Equal(["franchise:1"], await NewStore().FavoritesAsync());
	}

	// 1.23.11 (the 1.23.10 review's Minor 6): a window frozen while it holds the file cost every use its full 2 s wait, one after another
	[Fact]
	public async Task AWindowThatNeverLetsTheFileGo_IsWaitedForOnce_NotAtEveryUse()
	{
		var here = NewStore();
		var other = new UserFiles(Path.Combine(_folder, "SmartCollections"), _homeCache, new CoreListLogger<SmartCollectionStore>());
		Directory.CreateDirectory(Path.Combine(_folder, "SmartCollections"));

		using (await other.AcrossProcesses(Key, TimeSpan.FromSeconds(30)))
		{
			Assert.True(await here.SetFavorite("franchise:1", true).WaitAsync(TimeSpan.FromSeconds(30))); // the one wait
			var after = System.Diagnostics.Stopwatch.StartNew();
			for (var i = 2; i <= 5; i++)
			{
				Assert.True(await here.SetFavorite($"franchise:{i}", true).WaitAsync(TimeSpan.FromSeconds(30)));
			}

			// four uses: 8 s of waiting before; none now (the margin is for a loaded machine)
			Assert.True(after.Elapsed < SmartCollectionStore.AcrossWindowsWait * 2, $"four uses took {after.Elapsed.TotalSeconds:0.0} s");
		}

		// the other window let go: the saves go on, every one kept
		Assert.True(await here.SetFavorite("franchise:6", true));
		Assert.Equal(6, (await NewStore().FavoritesAsync()).Count);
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
