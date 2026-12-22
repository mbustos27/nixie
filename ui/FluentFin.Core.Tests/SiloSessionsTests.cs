using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Subjects;
using System.Text;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.10 (silo, B0): the kept native Silo session. Kept beside the Jellyfin sign-in (saved, protected, only with a remembered one),
/// refreshed quietly, the profile's headers sent, per server and user; Sign out ends both, Switch user keeps a remembered one, removing the
/// server ends and forgets them; a token never reaches a log, a record's text or the settings in the clear.
/// </summary>
public sealed class SiloSessionsTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private const string Layer = "http://silo.test:8296";
	private static readonly Guid User = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000110");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silosessions-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly FakeSilo _silo = new();
	private readonly Mock<ISettings> _settings = new();
	private readonly ObservableCollection<SavedServer> _servers = [];
	private readonly CoreListLogger<SiloSessions> _log = new();
	private int _saves;

	public SiloSessionsTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_settings.SetupGet(x => x.Servers).Returns(_servers);
		_settings.Setup(x => x.SaveServerDetails()).Callback(() => _saves++);
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private static string Key => HomeCache.FileKey(Layer, User);

	/// <summary>Silo's own API as the contract answers it: login, refresh (a new pair each time), logout, and a read that wants the profile.</summary>
	private sealed class FakeSilo : HttpMessageHandler
	{
		private readonly Lock _lock = new();
		public readonly List<(string Path, string? Bearer, string? Profile, string? ProfileToken, string Body)> Requests = [];
		public readonly HashSet<string> Live = ["access-1"];
		public string AccessNow = "access-1";
		public int Refreshes;
		public HttpStatusCode RefreshStatus = HttpStatusCode.OK;
		public TimeSpan RefreshDelay = TimeSpan.Zero;
		public string ReadCode = "token_refresh_required";

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			var path = request.RequestUri!.PathAndQuery;
			var bearer = request.Headers.Authorization?.Parameter;
			lock (_lock)
			{
				Requests.Add((request.RequestUri.AbsolutePath, bearer, request.Headers.TryGetValues("X-Profile-Id", out var p) ? p.Single() : null,
					request.Headers.TryGetValues("X-Profile-Token", out var t) ? t.Single() : null, body));
			}

			static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
			if (path == "/api/v2/auth/refresh")
			{
				await Task.Delay(RefreshDelay, cancellationToken);
				if (RefreshStatus != HttpStatusCode.OK)
				{
					return Json(RefreshStatus, """{"type":"https://siloserver.org/docs/api/v2/problems/session_expired","title":"x","status":401,"detail":"x","instance":"urn:x"}""");
				}

				lock (_lock)
				{
					var n = ++Refreshes;
					AccessNow = $"access-{n + 1}";
					Live.Add(AccessNow);
					return Json(HttpStatusCode.OK, $$"""{"access_token":"{{AccessNow}}","refresh_token":"refresh-{{n + 1}}","expires_in":900}""");
				}
			}

			if (path == "/api/v2/auth/logout")
			{
				lock (_lock)
				{
					Live.Remove(bearer ?? "");
				}

				return new HttpResponseMessage(HttpStatusCode.NoContent);
			}

			if (path.StartsWith("/api/v2/catalog", StringComparison.Ordinal))
			{
				lock (_lock)
				{
					if (bearer is null || !Live.Contains(bearer) || bearer != AccessNow)
					{
						return Json(HttpStatusCode.Unauthorized, $$"""{"type":"https://siloserver.org/docs/api/v2/problems/{{ReadCode}}","title":"x","status":401,"detail":"x","instance":"urn:x"}""");
					}
				}

				return request.Headers.Contains("X-Profile-Id")
					? Json(HttpStatusCode.OK, """{"items":[],"total":0,"total_exact":true,"window_cursor":"w"}""")
					: Json(HttpStatusCode.UnprocessableEntity, """{"type":"https://siloserver.org/docs/api/v2/problems/validation_failed"}""");
			}

			return new HttpResponseMessage(HttpStatusCode.NotFound);
		}

		public int Count(string path)
		{
			lock (_lock)
			{
				return Requests.Count(x => x.Path == path);
			}
		}
	}

	private SiloSessions Sessions(DateTimeOffset? now = null)
	{
		var sessions = new SiloSessions(_settings.Object, null, _homeCache, _log)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			// the protection's stand-in: reversible, never the token's own text (DPAPI is the real one)
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		};
		if (now is { } at)
		{
			sessions.Now = () => at;
		}

		return sessions;
	}

	private static SiloKept Kept(string access = "access-1", string refresh = "refresh-1", DateTimeOffset? expires = null, string? profileToken = null) => new()
	{
		SiloUrl = Silo,
		AccessToken = access,
		RefreshToken = refresh,
		AccessExpires = expires ?? DateTimeOffset.UtcNow.AddHours(8),
		ProfileId = "p1",
		ProfileToken = profileToken,
		ProfileName = null,
	};

	private (SavedServer Server, SavedUser User) Remembered(string name = "alice")
	{
		var user = new SavedUser { Username = name, Password = [1, 2, 3] };
		var server = new SavedServer { Id = "srv", DisplayName = "Home", PublicUrl = Layer, SiloUrl = Silo, Users = [user] };
		_servers.Add(server);
		return (server, user);
	}

	[Fact]
	public async Task KeptWithARememberedSignIn_ItIsSavedProtected_NeverInTheClear_AndAStartUsesItAgain()
	{
		var (_, user) = Remembered();
		var sessions = Sessions();

		await sessions.KeepAsync(Layer, User, Kept(profileToken: "pin-proof"), "alice", remember: true);

		Assert.True(sessions.Has(Key));
		Assert.NotEmpty(user.Silo);
		Assert.DoesNotContain("access-1", Encoding.UTF8.GetString(user.Silo), StringComparison.Ordinal);
		Assert.DoesNotContain("refresh-1", Encoding.UTF8.GetString(user.Silo), StringComparison.Ordinal);
		Assert.True(_saves > 0);

		// the next start: a fresh service, the saved sign-in used again
		var next = Sessions();
		next.Restore(null, Layer, User, "alice");
		Assert.True(next.Has(Key));
		Assert.Equal("pin-proof", next.Peek()!.ProfileToken);
	}

	[Fact]
	public async Task KeptWithoutRememberMe_ItIsForTheRunOnly_NothingSaved()
	{
		var user = new SavedUser { Username = "bob" }; // no password, no token: not remembered
		_servers.Add(new SavedServer { Id = "srv", PublicUrl = Layer, Users = [user] });
		var sessions = Sessions();

		await sessions.KeepAsync(Layer, User, Kept(), "bob", remember: true);

		Assert.True(sessions.Has(Key));
		Assert.Empty(user.Silo);
		Assert.False(sessions.Describe(Key)!.Value.Remembered);
	}

	[Fact]
	public async Task AReadSendsTheBearerAndTheProfile_AndA401IsRefreshedQuietlyOnce_ThenAskedAgain()
	{
		Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(profileToken: "pt"), "alice", remember: true);
		_silo.AccessNow = "access-0"; // the server took a role change: the token it gave needs a refresh

		using var answer = await sessions.GetAsync(Key, "/api/v2/catalog?type=video&limit=1");

		Assert.Equal(1, _silo.Refreshes);
		var reads = _silo.Requests.Where(x => x.Path == "/api/v2/catalog").ToList();
		Assert.Equal(2, reads.Count);
		Assert.All(reads, x => Assert.Equal(("p1", "pt"), (x.Profile, x.ProfileToken)));
		Assert.Equal("access-2", reads[^1].Bearer);
		Assert.Contains("\"refresh_token\":\"refresh-1\"", _silo.Requests.Single(x => x.Path == "/api/v2/auth/refresh").Body);
		Assert.Equal("access-2", sessions.Peek()!.AccessToken);
		Assert.Equal("refresh-2", sessions.Peek()!.RefreshToken);
	}

	[Fact]
	public async Task AnAccessTokenAboutToRunOut_IsRefreshedBeforeTheRead_NotAfterIts401()
	{
		var now = DateTimeOffset.Parse("2026-12-01T12:00:00Z");
		var sessions = Sessions(now);
		await sessions.KeepAsync(Layer, User, Kept(expires: now.AddSeconds(30)), "nobody", remember: true);
		_silo.AccessNow = "access-x"; // not live: a read with the old one would be refused

		using var _ = await sessions.GetAsync(Key, "/api/v2/catalog?type=video");

		Assert.Equal(1, _silo.Refreshes);
		Assert.Equal(1, _silo.Count("/api/v2/catalog")); // one read, with the new token
	}

	[Fact]
	public async Task ReadsAtOnce_ShareOneRefresh()
	{
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "nobody", remember: true);
		_silo.AccessNow = "access-0";
		_silo.RefreshDelay = TimeSpan.FromMilliseconds(100);

		var reads = Enumerable.Range(0, 5).Select(_ => sessions.GetAsync(Key, "/api/v2/catalog?type=video")).ToList();
		foreach (var doc in await Task.WhenAll(reads))
		{
			doc.Dispose();
		}

		Assert.Equal(1, _silo.Refreshes);
	}

	[Fact]
	public async Task ARefusedRefresh_EndsTheNativeSession_ForgetsItsSavedForm_AndSaysNoSession()
	{
		var (_, user) = Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "alice", remember: true);
		_silo.AccessNow = "access-0";
		_silo.RefreshStatus = HttpStatusCode.Unauthorized;
		var changed = 0;
		sessions.Changed += (_, _) => changed++;

		var refused = await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(Key, "/api/v2/catalog?type=video"));

		Assert.Equal("no_session", refused.Code);
		Assert.False(sessions.Has(Key));
		Assert.Empty(user.Silo);
		Assert.Equal(1, changed);
	}

	[Fact]
	public async Task ARefreshTheServerCantCheckNow_KeepsTheTokens()
	{
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "nobody", remember: true);
		_silo.AccessNow = "access-0";
		_silo.RefreshStatus = HttpStatusCode.ServiceUnavailable;

		var busy = await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(Key, "/api/v2/catalog?type=video"));

		Assert.Equal(SiloFailure.Busy, busy.Failure);
		Assert.True(sessions.Has(Key));
		Assert.Equal("access-1", sessions.Peek()!.AccessToken);
	}

	[Fact]
	public async Task SignOut_EndsTheNativeSessionOnSilo_AndForgetsIt_BothSessionsCleared()
	{
		var (_, user) = Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "alice", remember: true);

		await sessions.SignOutAsync();

		Assert.False(sessions.Has(Key));
		Assert.Equal("access-1", _silo.Requests.Single(x => x.Path == "/api/v2/auth/logout").Bearer);
		Assert.Empty(user.Silo);
	}

	[Fact]
	public async Task SwitchUser_KeepsARememberedNativeSession_AliveAndSaved_ButEndsOneKeptForTheRunOnly()
	{
		var (_, user) = Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "alice", remember: true);

		await sessions.LeaveAsync();

		Assert.False(sessions.Has(Key));
		Assert.NotEmpty(user.Silo);
		Assert.Equal(0, _silo.Count("/api/v2/auth/logout"));

		var run = Sessions();
		await run.KeepAsync(Layer, User, Kept("access-9"), "nobody", remember: true);
		await run.LeaveAsync();
		Assert.Equal("access-9", _silo.Requests.Single(x => x.Path == "/api/v2/auth/logout").Bearer);
	}

	[Fact]
	public async Task ASignInToAnotherServerOrUser_MovesTheNativeSession_TheRunOnlyOneEnded()
	{
		var (_, alice) = Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept("access-9"), "nobody", remember: true); // for the run only
		alice.Silo = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(Kept("access-7"))).Select(b => (byte)(b ^ 0x5A)).ToArray();
		var other = Guid.Parse("cccccccc-0000-0000-0000-000000000110");

		await sessions.SigningInAsync(Layer, other);
		Assert.Null(sessions.Peek()); // the switch alone: whose saved session comes in is the sign-in's to say
		sessions.Restore(null, Layer, other, "alice");

		Assert.True(sessions.Has(HomeCache.FileKey(Layer, other)));
		Assert.Equal("access-7", sessions.Peek()!.AccessToken);
		Assert.Equal("access-9", _silo.Requests.Single(x => x.Path == "/api/v2/auth/logout").Bearer);
	}

	private static byte[] Saved(SiloKept kept) => [.. Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(kept)).Select(b => (byte)(b ^ 0x5A))];

	// the review's Major 1: Alice and Bob remembered; Alice signed in by password, Switch user, then Bob signs in: at the switch,
	// CurrentUserCrendentials still named Alice, and the first saved user matching either name was taken: Bob got Alice's session, and
	// Bob's Sign out ended Alice's
	[Fact]
	public async Task AfterSwitchUser_BobGetsBobsNativeSession_NeverAlices_AndHisSignOutLeavesHers()
	{
		var (server, alice) = Remembered("alice");
		var bob = new SavedUser { Username = "bob", Password = [2], Silo = Saved(Kept("bob-access")) };
		alice.Silo = Saved(Kept("alice-access"));
		server.Users.Add(bob);
		var sessions = Sessions();
		var bobId = Guid.NewGuid();

		await sessions.SigningInAsync(Layer, bobId); // HomeCache.SigningIn: the switch only
		sessions.Restore(server, Layer, bobId, "bob"); // the auth service, with the name Bob's sign-in saved

		Assert.Equal("bob-access", sessions.Peek()!.AccessToken);
		await sessions.SignOutAsync();
		Assert.Equal("bob-access", Assert.Single(_silo.Requests, x => x.Path == "/api/v2/auth/logout").Bearer);
		Assert.NotEmpty(alice.Silo); // Alice's stays hers
		Assert.Empty(bob.Silo);
	}

	[Fact]
	public void Restore_ReplacesAnotherUsersSessionUnderTheSameKey_AndTakesNoneForAnUnsavedName()
	{
		var (server, alice) = Remembered("alice");
		var bob = new SavedUser { Username = "bob", Password = [2], Silo = Saved(Kept("bob-access")) };
		alice.Silo = Saved(Kept("alice-access"));
		server.Users.Add(bob);
		var sessions = Sessions();

		sessions.Restore(server, Layer, User, "alice");
		Assert.Equal("alice-access", sessions.Peek()!.AccessToken);
		sessions.Restore(server, Layer, User, "bob"); // a mismatched key's or user's session never stays
		Assert.Equal("bob-access", sessions.Peek()!.AccessToken);
		sessions.Restore(server, Layer, User, "carol"); // no saved sign-in of hers: none (not Bob's)
		Assert.Null(sessions.Peek());
	}

	// the review's Minor 3: "Remember me" off writes nothing, even when an entry of that name was saved before
	[Fact]
	public async Task RememberMeOff_NeverWritesTheNativeTokens_EvenOverAnEarlierSavedEntry()
	{
		var (_, alice) = Remembered("alice");
		var sessions = Sessions();

		await sessions.KeepAsync(Layer, User, Kept(), "alice", remember: false);

		Assert.Empty(alice.Silo);
		Assert.False(sessions.Describe(Key)!.Value.Remembered);
		Assert.Equal(0, _saves);
	}

	// the review's Minor 5: alice on another server is another sign-in
	[Fact]
	public async Task RemovingAliceOnAnotherServer_LeavesTheAliceInUseHere_AndEndsTheOtherOnSilo()
	{
		var (_, alice) = Remembered("alice");
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept("here"), "alice", remember: true);
		var elsewhere = new SavedServer { Id = "other", PublicUrl = "http://elsewhere.test:8096", Users = [new SavedUser { Username = "alice", Password = [3], Silo = Saved(Kept("there")) }] };

		await sessions.ForgetUserAsync(elsewhere, elsewhere.Users[0]);

		Assert.True(sessions.Describe(Key)!.Value.Remembered); // the one here is untouched
		Assert.NotEmpty(alice.Silo);
		Assert.Equal("there", Assert.Single(_silo.Requests, x => x.Path == "/api/v2/auth/logout").Bearer);
	}

	// the review's Minor 4: a saved sign-in dropped (Sign out, a refused password or token, Remember me unticked) ends its native session
	// on Silo first, unless it is the one in use (that one stays for the run, the caller ends it when it signs out)
	[Fact]
	public async Task DroppingASavedSignIn_EndsItsNativeSessionOnSiloFirst()
	{
		var (server, alice) = Remembered("alice");
		alice.Silo = Saved(Kept("alice-kept"));
		var tokenOnly = new SavedUser { Username = "alice", Token = [7], Password = [], Silo = Saved(Kept("qc-kept")) };
		var sessions = Sessions();

		await sessions.ForgetUsersAsync(server, "alice", tokenOnly: true); // only entries with a token: none with a Silo here but none yet
		Assert.Empty(_silo.Requests);
		server.Users.Add(tokenOnly);
		await sessions.ForgetUsersAsync(server, "ALICE", tokenOnly: true);
		Assert.Equal(["qc-kept"], _silo.Requests.Where(x => x.Path == "/api/v2/auth/logout").Select(x => x.Bearer!));
		await sessions.ForgetUsersAsync(server, "alice");
		Assert.Equal(["qc-kept", "alice-kept"], _silo.Requests.Where(x => x.Path == "/api/v2/auth/logout").Select(x => x.Bearer!));
		Assert.Empty(alice.Silo);
	}

	// the review's Minor 9
	[Theory]
	[InlineData("http://silo.test:8296", "", true)] // connect-info names this server's Jellyfin address
	[InlineData("http://SILO.test:8296/", "", true)]
	[InlineData("http://other.test:8296", "", false)] // another server's
	[InlineData("http://silo.test:8096", "", false)] // another port
	[InlineData("", "http://silo.test:8290", true)] // no address named, but this server was added from that very Silo address
	[InlineData("", "", false)]
	public void SignInToSiloToo_IsKeptOnlyForThisServersSilo(string publicUrl, string addedFrom, bool same)
	{
		var server = new SavedServer { PublicUrl = Layer, SiloUrl = addedFrom };
		Assert.Equal(same, SiloSessions.IsSameServer(Layer, server, Silo, new SiloConnectInfo(true, publicUrl, false)));
	}

	/// <summary>
	/// 1.22 (the review's M1): ending a kept session posts its token to Silo's address. Where the app's rule holds that address
	/// (an unencrypted home address away from its network), nothing is posted, and the sessions are forgotten all the same.
	/// </summary>
	[Fact]
	public async Task RemovingTheServer_WhereItsAddressIsHeld_ForgetsTheSessions_AndPostsNoToken()
	{
		var (server, alice) = Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "alice", remember: true);
		var asked = new List<string>();
		sessions.HeldAt = (of, url) =>
		{
			Assert.Same(server, of); // the server itself: by now the caller has taken it off the saved list (the review's Major 1)
			asked.Add(url);
			return true;
		};
		var before = _silo.Requests.Count;

		await sessions.ForgetServerAsync(server);

		Assert.NotEmpty(asked);
		Assert.All(asked, url => Assert.Equal(Silo, url));
		Assert.Equal(before, _silo.Requests.Count);   // no logout, no request at all
		Assert.False(sessions.Has(Key));
		Assert.Empty(alice.Silo);
	}

	[Fact]
	public async Task RemovingTheServer_EndsAndForgetsEveryKeptNativeSessionOfIt()
	{
		var (server, alice) = Remembered();
		var bob = new SavedUser { Username = "bob", Password = [1] };
		server.Users.Add(bob);
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(), "alice", remember: true);
		bob.Silo = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(Kept("access-b"))).Select(b => (byte)(b ^ 0x5A)).ToArray();

		await sessions.ForgetServerAsync(server);

		Assert.False(sessions.Has(Key));
		Assert.Empty(alice.Silo);
		Assert.Empty(bob.Silo);
		Assert.Equal(["access-1", "access-b"], _silo.Requests.Where(x => x.Path == "/api/v2/auth/logout").Select(x => x.Bearer!).Order());
	}

	[Fact]
	public void SigningInAgainWithAPassword_KeepsTheUsersNativeSession()
	{
		var server = new SavedServer { Users = [new SavedUser { Username = "Alice", Password = [1], Silo = [9, 9] }] };

		SavedSignIns.Remember(server, new SavedUser { Username = "alice", Password = [2] });

		Assert.Equal([9, 9], Assert.Single(server.Users).Silo);
	}

	[Fact]
	public async Task NoTokenEverReachesTheLog_OrARecordsText()
	{
		Remembered();
		var sessions = Sessions();
		await sessions.KeepAsync(Layer, User, Kept(profileToken: "proof-123"), "alice", remember: true);
		_silo.AccessNow = "access-0";
		using (await sessions.GetAsync(Key, "/api/v2/catalog?type=video"))
		{
		}

		await sessions.SignOutAsync();
		var all = string.Join("\n", _log.Entries.Select(x => x.Message + x.Exception));
		foreach (var secret in new[] { "access-1", "access-2", "refresh-1", "refresh-2", "proof-123" })
		{
			Assert.DoesNotContain(secret, all, StringComparison.Ordinal);
			Assert.DoesNotContain(secret, Kept(profileToken: "proof-123").ToString(), StringComparison.Ordinal);
		}

		Assert.DoesNotContain("access-", new SiloSession("access-1", "refresh-1", 9).ToString(), StringComparison.Ordinal);
		Assert.DoesNotContain("access-", new SiloDevicePoll("approved", 1, "access-1", "p", "pt", "refresh-1").ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task AReadWithoutASession_IsRefusedWithNoSession_AndAsksNothing()
	{
		var sessions = Sessions();

		var refused = await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(Key, "/api/v2/catalog?type=video"));

		Assert.Equal("no_session", refused.Code);
		Assert.Empty(_silo.Requests);
	}

	[Theory]
	[InlineData("""{"type":"https://siloserver.org/docs/api/v2/problems/token_refresh_required"}""", "token_refresh_required")]
	[InlineData("""{"type":"urn:silo:problem:session_expired"}""", "session_expired")]
	[InlineData("""{"code":"login_failed"}""", "login_failed")]
	[InlineData("""{"type":"about:blank","code":"x"}""", "x")]
	[InlineData("""{}""", null)]
	public void AProblemsIdentifier_IsTheLastSegmentOfItsType_ElseItsCode(string json, string? code)
	{
		using var doc = System.Text.Json.JsonDocument.Parse(json);
		Assert.Equal(code, SiloApi.ProblemCodeOf(doc.RootElement));
	}

	[Fact]
	public async Task ABodySentToSilo_CarriesItsLength_AsJson_NotChunked()
	{
		var seen = new LengthWatch();
		var api = new SiloApi(new HttpClient(seen), Silo);

		await Assert.ThrowsAsync<SiloException>(() => api.RefreshAsync("r"));
		await Assert.ThrowsAsync<SiloException>(() => api.LoginAsync("n", "p"));

		Assert.Equal(2, seen.Lengths.Count);
		Assert.All(seen.Lengths, x => Assert.True(x is > 0)); // a server that reads Content-Length (the fake, some proxies) gets the body
		Assert.All(seen.Types, x => Assert.Equal("application/json", x));
	}

	private sealed class LengthWatch : HttpMessageHandler
	{
		public readonly List<long?> Lengths = [];
		public readonly List<string?> Types = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Lengths.Add(request.Content?.Headers.ContentLength);
			Types.Add(request.Content?.Headers.ContentType?.MediaType);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
		}
	}

	// ---- the server's details: the Silo card (Settings)

	private (FluentFin.Core.ViewModels.SettingsViewModel Vm, SiloSessions Silo, SavedServer Server) Settings(string siloUrl)
	{
		var (server, _) = Remembered();
		server.SiloUrl = siloUrl;
		var client = new Mock<FluentFin.Core.Contracts.Services.IJellyfinClient>();
		client.SetupGet(x => x.BaseUrl).Returns(Layer);
		client.SetupGet(x => x.UserId).Returns(User);
		var bar = new Mock<FluentFin.Core.ViewModels.ITitleBarViewModel>();
		bar.SetupGet(x => x.User).Returns(new Jellyfin.Sdk.Generated.Models.UserDto { Name = "alice" });
		bar.SetupGet(x => x.CurrentServer).Returns(server);
		var silo = Sessions();
		var vm = new FluentFin.Core.ViewModels.SettingsViewModel(_settings.Object, Mock.Of<FluentFin.Core.Mpv.IMpvBackend>(), client.Object, _homeCache, titleBar: bar.Object, silo: silo);
		return (vm, silo, server);
	}

	[Fact]
	public async Task TheSiloCard_OffersSignInToo_ThenSaysWhereAndWhichProfile_AndSignOutOfSiloEndsOnlyTheNativeSession()
	{
		var (vm, silo, _) = Settings(Silo);
		vm.ShowSilo();
		Assert.True(vm.SiloShown);
		Assert.False(vm.SiloSignedIn);
		Assert.True(vm.SiloSignedOut);
		Assert.Contains("Signing in to Silo itself", vm.SiloStatus, StringComparison.Ordinal);
		Assert.DoesNotContain("your server", vm.SiloStatus, StringComparison.OrdinalIgnoreCase);
		var opened = 0;
		vm.OpenSiloSignIn = () =>
		{
			opened++;
			return Task.CompletedTask;
		};
		await vm.SignInToSiloCommand.ExecuteAsync(null);
		Assert.Equal(1, opened);

		await silo.KeepAsync(Layer, User, Kept() with { ProfileName = "Kid" }, "alice", remember: true);
		vm.ShowSilo();
		Assert.True(vm.SiloSignedIn);
		Assert.Equal("Signed in to Silo at silo.test:8290 as Kid. Its keywords, critics' scores and box sets fill in Collections.", vm.SiloStatus);

		await vm.SignOutOfSiloCommand.ExecuteAsync(null);
		Assert.False(vm.SiloSignedIn);
		Assert.True(vm.SiloShown); // still a Silo server: Sign in to Silo too again
		Assert.Single(_silo.Requests, x => x.Path == "/api/v2/auth/logout");
	}

	[Fact]
	public void TheSiloCard_IsHiddenForAServerThatIsntSilo()
	{
		var (vm, _, _) = Settings("");
		vm.ShowSilo();
		Assert.False(vm.SiloShown);
	}

	[Fact]
	public async Task ARunOnlySiloSignIn_SaysItIsntKeptForTheNextStart()
	{
		var (vm, silo, _) = Settings(Silo);
		await silo.KeepAsync(Layer, User, Kept(), "someone-not-saved", remember: true);
		vm.ShowSilo();
		Assert.EndsWith("This Silo sign-in isn't kept for the next start.", vm.SiloStatus, StringComparison.Ordinal);
	}

	// ---- the one request budget

	[Fact]
	public async Task ANative429_HoldsTheJellyfinSidesIndexPagesToo_TheAccountsOneBudget()
	{
		var budget = SiloBudget.Fresh();
		var api = new SiloApi(new HttpClient(new Busy()), Silo, budget);
		await Assert.ThrowsAsync<SiloException>(() => api.GetAsync("/api/v2/catalog", "t", "p", null));
		Assert.InRange(budget.Left.TotalSeconds, 25, 30 + SiloBudget.Slack.TotalSeconds); // 1.12.2: and the slack

		var waits = new List<TimeSpan>();
		var library = new Jellyfin.Sdk.Generated.Models.BaseItemDto { Id = Guid.NewGuid(), Name = "Movies" };
		var pages = new IndexPages([library], (_, _, _, _, _) => Task.FromResult<Jellyfin.Sdk.Generated.Models.BaseItemDtoQueryResult?>(new() { Items = [], TotalRecordCount = 0 }), "titles")
		{
			Budget = budget,
			Wait = (wait, _) =>
			{
				waits.Add(wait);
				return Task.CompletedTask;
			},
		};

		Assert.True(await pages.ReadAsync(CancellationToken.None));
		Assert.True(Assert.Single(waits).TotalSeconds >= 25); // the Jellyfin-layer page waited out the pause Silo asked for
		Assert.Equal(2, budget.ThisHour); // both sides counted together
	}

	private sealed class Busy : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"type":"x/rate_limited"}""", Encoding.UTF8, "application/problem+json") };
			answer.Headers.TryAddWithoutValidation("Retry-After", "30");
			return Task.FromResult(answer);
		}
	}
}
