using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (sess, a Minor since 1.11): Editorial's genre read pages a library through the app's one client, which follows the sign-in.
/// A read that began under one sign-in went on under the next (a native Silo one after a Jellyfin one, or back, or another user), asked the
/// next one's server for the first one's library, and kept what came under the first one's key. Now, at each page, a sign-in since
/// (<see cref="SignInState.Generation"/>) to another server or user ends the read and nothing of it is kept; the same user signing in again
/// keeps reading, as the library index does. Through the real router (<see cref="ServerClient"/>), both orders.
/// </summary>
[Collection(SignInStateCollection.Name)]
public sealed class EditorialGenreSignInTests : IDisposable
{
	// each test's own server and user, so nothing another Editorial test keeps (or clears) is this one's
	private readonly string _jellyfinUrl = "http://jellyfin-1122-" + Guid.NewGuid().ToString("N");
	private readonly string _siloUrl = "http://localhost:8290/silo-1122-" + Guid.NewGuid().ToString("N");
	private readonly Guid _alice = Guid.NewGuid();
	private readonly Guid _profile = Guid.NewGuid();
	private readonly BaseItemDto _movies = new() { Id = Guid.NewGuid(), Name = "Movies", CollectionType = BaseItemDto_CollectionType.Movies };

	private readonly Mock<IJellyfinClient> _jellyfin = new();
	private readonly Mock<IJellyfinClient> _silo = new();
	private readonly ServerClient _router;
	private int _firstPagesAfter;
	private int _siloPages;
	private int _jellyfinPages;

	public EditorialGenreSignInTests()
	{
		SignInState.SignedIn();
		Kept(_jellyfin, _jellyfinUrl, _alice);
		Kept(_silo, _siloUrl, _profile);
		_router = new ServerClient(_jellyfin.Object, _silo.Object);
	}

	public void Dispose() => SignInState.SignedIn();

	// a client whose Initialize is a sign-in as the real ones' are: its address and user, then SignInState.SignedIn()
	private static void Kept(Mock<IJellyfinClient> client, string url, Guid user)
	{
		var signedIn = false;
		client.SetupGet(x => x.BaseUrl).Returns(() => signedIn ? url : "");
		client.SetupGet(x => x.UserId).Returns(() => signedIn ? user : Guid.Empty);
		client.Setup(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>())).Returns(() =>
		{
			signedIn = true;
			SignInState.SignedIn();
			return Task.CompletedTask;
		});
	}

	private async Task SignIn(ServerSessionKind kind)
	{
		using (SessionInfo.KindForTests(kind))
		{
			await _router.Initialize(kind == ServerSessionKind.Silo ? _siloUrl : _jellyfinUrl, new AuthenticationResult());
		}
	}

	private static List<BaseItemDto> Titles(int count, string genre, string tag) =>
		[.. Enumerable.Range(0, count).Select(i => new BaseItemDto { Id = Guid.NewGuid(), Name = $"{tag} {i:D3}", Type = BaseItemDto_Type.Movie, Genres = [genre] })];

	// the first sign-in's library: 300 titles, 100 a page; while its second page is on its way the next sign-in comes (switch)
	private void FirstLibrary(Mock<IJellyfinClient> client, string genre, Func<Task> switchMidRead, Action counted)
	{
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns(async (BaseItemDto _, int start, int limit, bool _, CancellationToken _) =>
			{
				counted();
				if (start >= 200)
				{
					Interlocked.Increment(ref _firstPagesAfter);
				}

				if (start == 100)
				{
					await switchMidRead();
				}

				return new BaseItemDtoQueryResult { Items = start >= 300 ? [] : Titles(Math.Min(limit, 100), genre, "first"), TotalRecordCount = 300 };
			});
	}

	// the next sign-in's server answers any page with its own titles (a short page, so a read of it ends)
	private void NextLibrary(Mock<IJellyfinClient> client, string genre, Action counted) =>
		client.Setup(x => x.GetLibraryItems(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns(() =>
			{
				counted();
				return Task.FromResult<BaseItemDtoQueryResult?>(new BaseItemDtoQueryResult { Items = Titles(10, genre, "next"), TotalRecordCount = 10 });
			});

	[Fact]
	public async Task JellyfinThenNativeSilo_MidRead_TheReadStops_AsksSiloNothing_AndKeepsNothing()
	{
		await SignIn(ServerSessionKind.Jellyfin);
		FirstLibrary(_jellyfin, "Drama", () => SignIn(ServerSessionKind.Silo), () => Interlocked.Increment(ref _jellyfinPages));
		NextLibrary(_silo, "Comedy", () => Interlocked.Increment(ref _siloPages));

		var digest = await EditorialGenreSource.Digest(_router, [_movies]);

		Assert.Equal(0, _siloPages);           // nothing of the first sign-in's library asked of Silo
		Assert.Equal(0, _firstPagesAfter);  // nor of the old server after the switch
		Assert.Null(digest.ShelfOf("Comedy"));
		Assert.False(EditorialGenreSource.IsKept(_jellyfinUrl, _alice, _movies.Id!.Value)); // nothing kept under the first one's key
		Assert.False(EditorialGenreSource.IsReading(_jellyfinUrl, _alice, _movies.Id!.Value));
	}

	[Fact]
	public async Task NativeSiloThenJellyfin_MidRead_TheReadStops_AsksJellyfinNothing_AndKeepsNothing()
	{
		await SignIn(ServerSessionKind.Silo);
		var jellyfinPages = 0;
		FirstLibrary(_silo, "Drama", () => SignIn(ServerSessionKind.Jellyfin), () => Interlocked.Increment(ref _siloPages));
		NextLibrary(_jellyfin, "Comedy", () => Interlocked.Increment(ref jellyfinPages));

		var digest = await EditorialGenreSource.Digest(_router, [_movies]);

		Assert.Equal(0, jellyfinPages);
		Assert.Equal(0, _firstPagesAfter);  // nor of Silo after the switch
		Assert.Null(digest.ShelfOf("Comedy"));
		Assert.False(EditorialGenreSource.IsKept(_siloUrl, _profile, _movies.Id!.Value));
	}

	[Fact]
	public async Task AfterTheSwitch_TheNextSignInsOwnRead_IsItsOwn()
	{
		await SignIn(ServerSessionKind.Jellyfin);
		FirstLibrary(_jellyfin, "Drama", () => SignIn(ServerSessionKind.Silo), () => Interlocked.Increment(ref _jellyfinPages));
		NextLibrary(_silo, "Comedy", () => Interlocked.Increment(ref _siloPages));
		await EditorialGenreSource.Digest(_router, [_movies]);

		// Silo's Home reads its own library under its own key
		var silos = new BaseItemDto { Id = Guid.NewGuid(), Name = "Films", CollectionType = BaseItemDto_CollectionType.Movies };
		var digest = await EditorialGenreSource.Digest(_router, [silos]);

		Assert.Equal(10, digest.Titles);
		Assert.NotNull(digest.ShelfOf("Comedy"));
		Assert.True(EditorialGenreSource.IsKept(_siloUrl, _profile, silos.Id!.Value));
	}

	[Fact]
	public async Task TheSameUserSigningInAgain_MidRead_ReadsOn_AndKeepsWhatCame_AsBefore()
	{
		await SignIn(ServerSessionKind.Jellyfin);
		FirstLibrary(_jellyfin, "Drama", () => SignIn(ServerSessionKind.Jellyfin), () => Interlocked.Increment(ref _jellyfinPages));

		var digest = await EditorialGenreSource.Digest(_router, [_movies]);

		Assert.Equal(300, digest.Titles);
		Assert.True(EditorialGenreSource.IsKept(_jellyfinUrl, _alice, _movies.Id!.Value));
	}

	[Fact]
	public async Task NoSignInMeanwhile_TheWholeLibraryIsRead_AndKept()
	{
		await SignIn(ServerSessionKind.Jellyfin);
		FirstLibrary(_jellyfin, "Drama", () => Task.CompletedTask, () => Interlocked.Increment(ref _jellyfinPages));

		var digest = await EditorialGenreSource.Digest(_router, [_movies]);

		Assert.Equal(300, digest.Titles);
		Assert.Equal(300, digest.ShelfOf("Drama")!.Count);
		Assert.True(EditorialGenreSource.IsKept(_jellyfinUrl, _alice, _movies.Id!.Value));
	}
}
