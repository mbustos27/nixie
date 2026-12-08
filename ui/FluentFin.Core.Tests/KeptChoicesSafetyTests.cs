using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.3 (the review's Minors on the kept choices, 2026-12-08): what is kept on this PC is kept per server, since two Silo servers
/// give the same library and profile ids; a second window never writes its older copy over another's newer choices; and a value that
/// can't be read is never saved over. Each run of
/// Nixie, and each window, is its own <see cref="LocalSettingsService"/> on one real settings file.
/// </summary>
public sealed class KeptChoicesSafetyTests : IDisposable
{
	private const string SiloA = "http://silo-a.test:8290";
	private const string SiloB = "http://silo-b.test:8290";

	// what a native Silo sign-in gives on any Silo server: the account's first profile (its id made from the account's and the profile's),
	// and library "1" (a numeric id, the same Guid on every Silo server)
	private static readonly Guid User = SiloIds.ProfileUser("acct-1", "p-main");
	private static readonly BaseItemDto Movies = new() { Id = new Guid("00000001-0000-5000-8000-000000000001"), Name = "Movies", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Movies };

	private static readonly BaseItemDto[] Films =
	[
		Film("Alpha", 30),
		Film("Bravo", 2),
		Film("Charlie", 10),
	];

	private readonly string _root = Path.Combine(Path.GetTempPath(), "nixie-1123-keptsafe-" + Guid.NewGuid().ToString("N"));

	private static BaseItemDto Film(string name, int addedDaysAgo) => new()
	{
		Id = Guid.NewGuid(),
		Name = name,
		Type = BaseItemDto_Type.Movie,
		DateCreated = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero).AddDays(-addedDaysAgo),
		UserData = new UserItemDataDto(),
	};

	public void Dispose() => TestFolder.Delete(_root);

	private string SettingsFile => Path.Combine(_root, KnownFolders.SettingsFileName);

	// a run of Nixie (or a window of it): the settings file as it is now
	private LocalSettingsService Start()
	{
		Directory.CreateDirectory(_root);
		return new LocalSettingsService(new KnownFolders(_root));
	}

	private static string View => LibrarySorts.ViewOf(Movies.Id!.Value);

	// the kept choices as the file holds them
	private JsonArray OnDisk() => JsonNode.Parse(File.ReadAllText(SettingsFile))!["KeptChoices"]!.AsArray();

	// the library opened anew, signed in to the server at baseUrl
	private static async Task<LibraryViewModel> Open(ILocalSettingsService settings, string baseUrl)
	{
		var client = new Mock<IJellyfinClient>();
		client.SetupGet(x => x.UserId).Returns(User);
		client.SetupGet(x => x.BaseUrl).Returns(baseUrl);
		client.SetupLibrary(Films);
		var vm = new LibraryViewModel(client.Object, settings) { ReloadedInPlace = () => false };
		await vm.OnNavigatedTo(Movies);
		return vm;
	}

	// ---- A2: per server

	[Fact]
	public async Task ASortKeptOnOneSiloServer_DoesntOpenTheSameLibraryOnAnother_WithTheSameIds()
	{
		var onA = await Open(Start(), SiloA);
		onA.UpdateSortBy(ItemSortBy.DateCreated);

		var onB = await Open(Start(), SiloB);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (onB.SortBy, onB.Order));
		onB.UpdateSortBy(ItemSortBy.Runtime);

		var againOnA = await Open(Start(), SiloA);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending), (againOnA.SortBy, againOnA.Order));
		var againOnB = await Open(Start(), SiloB);
		Assert.Equal((ItemSortBy.Runtime, SortOrder.Ascending), (againOnB.SortBy, againOnB.Order));
	}

	[Fact]
	public void AGridsDirection_KeptOnOneServer_IsNotAnothers()
	{
		var view = SortDirections.ForGrid(CollectionsSection.MadeByNixie, SmartCollectionKind.Franchise);
		KeptChoices.Save(Start(), SiloA, User, view, "on");

		Assert.Equal("on", KeptChoices.Read(Start(), SiloA, User, view));
		Assert.Null(KeptChoices.Read(Start(), SiloB, User, view));
		Assert.Equal("on", KeptChoices.Read(Start(), SiloA + "/", User, view)); // the same address written another way
	}

	// kept before the server was (no key): read by the first server the user reads or saves one on, once, and saved with its key then
	[Fact]
	public void AChoiceKeptBeforeTheServerWas_IsTheFirstServersOnce_AndSavedWithItsKey()
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(SettingsFile, $$"""{ "KeptChoices": [ { "User": "{{User:N}}", "View": "{{View}}", "Value": "DateCreated,descending" } ] }""");

		Assert.Equal("DateCreated,descending", KeptChoices.Read(Start(), SiloA, User, View));
		Assert.Equal(HomeCache.ServerKey(SiloA), (string?)OnDisk().Single()!["Server"]);
		Assert.Null(KeptChoices.Read(Start(), SiloB, User, View));
		Assert.Equal("DateCreated,descending", KeptChoices.Read(Start(), SiloA, User, View));
	}

	[Fact]
	public void AnOldChoice_NeverTakesThePlaceOfOneTheServerKeptSince()
	{
		Directory.CreateDirectory(_root);
		var a = HomeCache.ServerKey(SiloA);
		File.WriteAllText(SettingsFile, $$"""
			{ "KeptChoices": [
				{ "User": "{{User:N}}", "View": "{{View}}", "Value": "Runtime,ascending", "Server": "{{a}}" },
				{ "User": "{{User:N}}", "View": "{{View}}", "Value": "DateCreated,descending" } ] }
			""");

		Assert.Equal("Runtime,ascending", KeptChoices.Read(Start(), SiloA, User, View));
		Assert.Equal("Runtime,ascending", (string?)OnDisk().Single()!["Value"]);
	}

	// a save claims them too: the user's old choices go with the server that saved first
	[Fact]
	public void ASave_ClaimsTheUsersOldChoices_ForItsServer()
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(SettingsFile, $$"""{ "KeptChoices": [ { "User": "{{User:N}}", "View": "{{View}}", "Value": "DateCreated,descending" } ] }""");

		KeptChoices.Save(Start(), SiloA, User, "another-view", "on");

		Assert.Null(KeptChoices.Read(Start(), SiloB, User, View));
		Assert.Equal("DateCreated,descending", KeptChoices.Read(Start(), SiloA, User, View));
		Assert.All(OnDisk(), x => Assert.Equal(HomeCache.ServerKey(SiloA), (string?)x!["Server"]));
	}

	// ---- A3: two windows of one copy share the file; each saves the whole of it for any setting

	// a second window, opened before the first kept anything, saves a setting of its own: the first's choice stays
	[Fact]
	public void ASecondWindowsSave_OfAnySetting_KeepsAChoiceTheFirstKeptSince()
	{
		var first = Start();
		var second = Start();
		KeptChoices.Save(first, SiloA, User, View, "DateCreated,descending");

		second.SaveSetting("Volume", 7); // its own copy has no kept choice

		var next = Start();
		Assert.Equal("DateCreated,descending", KeptChoices.Read(next, SiloA, User, View));
		Assert.Equal(7, next.ReadSetting("Volume", 0));
		Assert.Equal("DateCreated,descending", KeptChoices.Read(second, SiloA, User, View)); // and the second window reads it now
	}

	// its copy older than the file's: a choice changed since, and one forgotten since, stay as the first window left them
	[Fact]
	public void ASecondWindowsOlderCopy_NeitherUndoesAChangedChoice_NorBringsBackAForgottenOne()
	{
		var first = Start();
		KeptChoices.Save(first, SiloA, User, View, "DateCreated,descending");
		KeptChoices.Save(first, SiloA, User, "grid", "on");
		var second = Start(); // reads both
		KeptChoices.Save(first, SiloA, User, View, "Runtime,ascending");
		KeptChoices.Save(first, SiloA, User, "grid", null);

		second.SaveSetting("Volume", 7);

		var next = Start();
		Assert.Equal("Runtime,ascending", KeptChoices.Read(next, SiloA, User, View));
		Assert.Null(KeptChoices.Read(next, SiloA, User, "grid"));
	}

	// ---- A4: a kept value that can't be read (hand-edited, or of the wrong kind) is never saved over: a pick is the page's for the run

	[Theory]
	[InlineData("5")]
	[InlineData("{ \"a\": 1 }")]
	[InlineData("[ { \"User\": 3 }, null, { \"View\": \"x\" } ]")]
	public async Task AKeptValueThatCantBeRead_IsNeverSavedOver_APickIsThePagesForTheRun(string value)
	{
		Directory.CreateDirectory(_root);
		File.WriteAllText(SettingsFile, $$"""{ "KeptChoices": {{value}}, "Volume": 3 }""");
		var was = JsonNode.Parse(value)!.ToJsonString();

		var vm = await Open(Start(), SiloA);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending, LoadStatus.Loaded), (vm.SortBy, vm.Order, vm.State.Status));
		vm.UpdateSortBy(ItemSortBy.DateCreated);
		Assert.Equal((ItemSortBy.DateCreated, SortOrder.Descending), (vm.SortBy, vm.Order)); // the page's, for this run
		KeptChoices.Save(Start(), SiloA, User, "grid", "on");
		Start().SaveSetting("Volume", 4); // any other setting's save writes it back as it was

		Assert.Equal(was, JsonNode.Parse(File.ReadAllText(SettingsFile))!["KeptChoices"]!.ToJsonString());
		var again = await Open(Start(), SiloA);
		Assert.Equal((ItemSortBy.Name, SortOrder.Ascending), (again.SortBy, again.Order));
		Assert.Null(KeptChoices.Read(Start(), SiloA, User, "grid"));
	}

	// the file's turned unreadable after this window read it (another copy, or a hand edit): this window's save doesn't write over it either
	[Fact]
	public void AValueTheFileHolds_ThatCantBeRead_IsNotSavedOver_ByAWindowThatReadItBefore()
	{
		var window = Start();
		KeptChoices.Save(window, SiloA, User, View, "DateCreated,descending");
		File.WriteAllText(SettingsFile, """{ "KeptChoices": "edited by hand" }""");

		KeptChoices.Save(window, SiloA, User, View, "Runtime,ascending");

		Assert.Equal("\"edited by hand\"", JsonNode.Parse(File.ReadAllText(SettingsFile))!["KeptChoices"]!.ToJsonString());
	}
}
