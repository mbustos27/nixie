using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.12.2 (sess, the Major found in the owner's own 1.12.0 log): after a Jellyfin sign-in, Sign out, then a native Silo sign-in, the
/// Jellyfin websocket redialled the old server with the ended token for minutes (14 dials in 4 minutes, its backoff up to about 86 s).
/// Sign out never stopped it, and a native sign-in never reaches <see cref="JellyfinClient"/>, so only the next Jellyfin sign-in did. Now
/// it stops at Sign out and whenever another sign-in takes over, in every order; a Jellyfin sign-in still starts its own, as before.
/// The dials are counted as the server sees them: <see cref="FakeJellyfin"/> logs each attempt at /socket.
/// </summary>
[Collection(SignInStateCollection.Name)]
public sealed class JellyfinSocketSwitchTests : IDisposable
{
	private static readonly Guid Alice = Guid.NewGuid();
	private static readonly Guid Bob = Guid.NewGuid();
	private static readonly Guid Profile = Guid.NewGuid();

	// the SDK dials again after 1 s, then 1.5 s, 2.25 s...: a socket still running dials within this
	private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3.5);

	private readonly HomeCache _cache = TestHomeCache.Unused();
	private readonly CoreListLogger<JellyfinClient> _log = new();
	private readonly List<FakeJellyfin> _servers = [];
	private readonly JellyfinClient _jellyfin;

	public JellyfinSocketSwitchTests()
	{
		SignInState.SignedIn();
		_jellyfin = new JellyfinClient(_log, Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(),
			Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), _cache);
	}

	public void Dispose()
	{
		_jellyfin.StopWebSocket();
		foreach (var server in _servers)
		{
			server.Dispose();
		}

		SignInState.SignedIn();
	}

	private FakeJellyfin Server()
	{
		var server = new FakeJellyfin();
		server.Start();
		_servers.Add(server);
		return server;
	}

	private static AuthenticationResult SignIn(Guid user, string name) =>
		new() { AccessToken = "token-1122-" + name, ServerId = "fake-server", User = new UserDto { Id = user, Name = name } };

	private ServerClient Router() => new(_jellyfin, new SiloClient(null, _cache, (string?)null) { UsePictures = false });

	private static int Dials(FakeJellyfin server) => server.Requests.Count(x => x.Path.Equals("/socket", StringComparison.OrdinalIgnoreCase));

	private static async Task<bool> Until(Func<bool> done, TimeSpan within)
	{
		var end = DateTime.UtcNow + within;
		while (!done())
		{
			if (DateTime.UtcNow > end)
			{
				return false;
			}

			await Task.Delay(50);
		}

		return true;
	}

	// a Jellyfin sign-in through the app's router, its socket dialling
	private async Task<ServerClient> JellyfinSignIn(FakeJellyfin server, Guid user, string name)
	{
		var router = Router();
		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			await router.Initialize(server.BaseUrl, SignIn(user, name));
		}

		Assert.True(_jellyfin.WebSocketRunning);
		Assert.True(await Until(() => Dials(server) > 0, TimeSpan.FromSeconds(10)), "the Jellyfin socket never dialled");
		return router;
	}

	private static async Task NativeSignIn(IJellyfinClient router, string url, Guid user)
	{
		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			await router.Initialize(url, SignIn(user, "main"));
		}
	}

	[Fact]
	public async Task SignOut_StopsTheWebsocket_AndTheServerHearsNoMoreDials()
	{
		var server = Server();
		var router = await JellyfinSignIn(server, Alice, "alice");

		await router.Logout();
		var after = Dials(server);

		Assert.False(_jellyfin.WebSocketRunning);
		Assert.False(await Until(() => Dials(server) > after, Quiet), $"{Dials(server) - after} dial(s) after Sign out");
		Assert.Contains(_log.Entries, x => x.Message.Contains("Sign out: the websocket stops", StringComparison.Ordinal));
		Assert.Contains(server.ApiRequests, x => x.Path.Equals("/Sessions/Logout", StringComparison.OrdinalIgnoreCase)); // the token still ends there
	}

	[Fact]
	public async Task TheReportedOrder_JellyfinThenSignOutThenNativeSilo_NoDialAfterTheSwitch()
	{
		var server = Server();
		var router = await JellyfinSignIn(server, Alice, "alice");

		await router.Logout();
		await NativeSignIn(router, "http://localhost:8290", Profile);
		var after = Dials(server);

		Assert.Equal(ServerSessionKind.Silo, router.Kind);
		Assert.False(_jellyfin.WebSocketRunning);
		Assert.False(await Until(() => Dials(server) > after, Quiet), $"{Dials(server) - after} dial(s) after the native sign-in");
	}

	[Fact]
	public async Task ANativeSiloSignIn_TakingOverWithNoSignOut_StopsTheJellyfinWebsocket()
	{
		// a native sign-in that comes with no Sign out before it: whatever way in, the Jellyfin socket's sign-in is over
		var server = Server();
		var router = await JellyfinSignIn(server, Alice, "alice");

		await NativeSignIn(router, "http://localhost:8290", Profile);
		var after = Dials(server);

		Assert.False(_jellyfin.WebSocketRunning);
		Assert.False(await Until(() => Dials(server) > after, Quiet), $"{Dials(server) - after} dial(s) after the native sign-in");
		Assert.Contains(_log.Entries, x => x.Message.Contains("another sign-in took over", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ANativeSiloSignIn_AtTheJellyfinSignInsOwnAddressAndUser_StillStopsIt()
	{
		// Silo's own API and its Jellyfin layer on one address, the profile's user the layer's: the same files key, another kind
		var server = Server();
		var router = await JellyfinSignIn(server, Alice, "alice");

		await NativeSignIn(router, server.BaseUrl, Alice);

		Assert.False(_jellyfin.WebSocketRunning);
	}

	[Fact]
	public async Task SiloThenJellyfin_AsAfterARestartWithASavedNativeSession_TheJellyfinSocketStartsOnlyWithTheJellyfinSignIn()
	{
		// a restart with a saved native session, then a profile switch: never a Jellyfin socket
		var server = Server();
		var router = Router();
		await NativeSignIn(router, "http://localhost:8290", Profile);
		await NativeSignIn(router, "http://localhost:8290", Bob);
		Assert.False(_jellyfin.WebSocketRunning);

		// Sign out of Silo, then a Jellyfin sign-in: its socket runs and dials, as it always did
		await router.Logout();
		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			await router.Initialize(server.BaseUrl, SignIn(Alice, "alice"));
		}

		Assert.Equal(ServerSessionKind.Jellyfin, router.Kind);
		Assert.True(_jellyfin.WebSocketRunning);
		Assert.True(await Until(() => Dials(server) > 0, TimeSpan.FromSeconds(10)));
	}

	[Fact]
	public async Task AnotherJellyfinServer_TheOldOneHearsNoMoreDials_TheNewOneHasItsOwnSocket()
	{
		var first = Server();
		var second = Server();
		var router = await JellyfinSignIn(first, Alice, "alice");

		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			await router.Initialize(second.BaseUrl, SignIn(Bob, "bob"));
		}

		var after = Dials(first);
		Assert.True(_jellyfin.WebSocketRunning);
		Assert.True(await Until(() => Dials(second) > 0, TimeSpan.FromSeconds(10)), "the new server's socket never dialled");
		Assert.False(await Until(() => Dials(first) > after, Quiet), $"{Dials(first) - after} dial(s) to the first server");
	}

	[Fact]
	public async Task TheSameJellyfinUser_SigningInAgain_KeepsItsSocket_AsBefore()
	{
		var server = Server();
		await JellyfinSignIn(server, Alice, "alice");

		// the sign-in's own SigningIn (the same server and user, a Jellyfin sign-in) leaves the socket to Initialize, as before 1.12.2
		using (SessionInfo.KindForTests(ServerSessionKind.Jellyfin))
		{
			_cache.SignedIn(server.BaseUrl, Alice, "fake-server", "alice");
		}

		Assert.True(_jellyfin.WebSocketRunning);
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("another sign-in took over", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ASocketStopped_ListensNoMore_ForTheNextSignIn()
	{
		var server = Server();
		var router = await JellyfinSignIn(server, Alice, "alice");
		await router.Logout();

		using (SessionInfo.KindForTests(ServerSessionKind.Silo))
		{
			_cache.SignedIn("http://localhost:8290", Profile, "silo", "main");
		}

		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("another sign-in took over", StringComparison.Ordinal));
	}
}
