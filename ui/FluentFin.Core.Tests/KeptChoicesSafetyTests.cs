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
/// give the same library and profile ids. Each run of Nixie is its own <see cref="LocalSettingsService"/> on one real settings file.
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
}
