using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Subjects;
using System.Text;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S1): the contract checked at a sign-in (only api_major 2; a digest that differs logged, never refused), "update Nixie"
/// for 426 and 410 client_upgrade_required (and the detection that still knows such a server is Silo), and the account named by the token
/// pair; no word of Jellyfin and no admin advice in any of it.
/// </summary>
public sealed class SiloContractTests
{
	private static SiloApi Api(FakeNativeSilo silo) => new(new HttpClient(silo), "http://silo.test:8290");

	[Fact]
	public void OnlyApiMajor2_IsUsed_ADigestThatDiffersIsLoggedNeverRefused()
	{
		var log = new CoreListLogger<SiloContractTests>();
		Assert.Equal(SiloContract.Verdict.Usable, SiloContract.Check(new SiloSystemInfo("abc", 2) { ContractDigest = SiloContract.BuiltAgainst }, log));
		Assert.Empty(log.Entries);
		Assert.Equal(SiloContract.Verdict.Usable, SiloContract.Check(new SiloSystemInfo("abc", 2) { ContractDigest = "fake" }, log));
		Assert.Contains(log.Entries, x => x.Level == LogLevel.Information && x.Message.Contains("differs", StringComparison.Ordinal));
		Assert.Equal(SiloContract.Verdict.UpdateNixie, SiloContract.Check(new SiloSystemInfo("abc", 3)));
		Assert.Equal(SiloContract.Verdict.ServerTooOld, SiloContract.Check(new SiloSystemInfo("abc", 1)));
		Assert.Equal(SiloContract.Verdict.UpdateNixie, SiloContract.Check(new SiloSystemInfo("", 0) { UpgradeRequired = true }));
		Assert.Null(SiloContract.Words(SiloContract.Verdict.Usable));
	}

	[Fact]
	public void TheWords_SayUpdateNixie_PlainlyNeverJellyfinNorYourServer()
	{
		foreach (var words in new[] { SiloContract.UpdateNixie, SiloContract.UpdateNixieSignedIn, SiloContract.ServerTooOld })
		{
			Assert.DoesNotContain("jellyfin", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("dashboard", words, StringComparison.OrdinalIgnoreCase);
		}

		Assert.Contains("Update Nixie", SiloContract.UpdateNixie, StringComparison.Ordinal);
		Assert.Contains("Settings > Updates", SiloContract.UpdateNixieSignedIn, StringComparison.Ordinal);
	}

	[Fact]
	public void TheDigestNixieWasBuiltAgainst_IsASha256()
	{
		Assert.Matches("^[0-9a-f]{64}$", SiloContract.BuiltAgainst);
	}

	[Theory]
	[InlineData(426)]
	[InlineData(410)]
	public async Task AnUpgradeAsked_IsUpgradeRequired_AndDetectionStillKnowsItIsSilo(int status)
	{
		var silo = new FakeNativeSilo { UpgradeStatus = status };
		var refused = await Assert.ThrowsAsync<SiloException>(() => Api(silo).SystemInfoAsync());
		Assert.Equal((SiloFailure.UpgradeRequired, status, "client_upgrade_required"), (refused.Failure, refused.Status, refused.Code));
		await Assert.ThrowsAsync<SiloException>(() => Api(silo).LoginAsync("qa", "x"));

		var detected = await Api(silo).DetectAsync();
		Assert.NotNull(detected);
		Assert.True(detected.UpgradeRequired); // the panel opens, and says "update Nixie"
	}

	[Fact]
	public async Task AnotherGone_IsNotAnUpgrade_AndAPlain426OfAnotherServerIsNotSilo()
	{
		using var gone = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Gone)
		{
			Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/gone","status":410}""", Encoding.UTF8, "application/problem+json"),
		});
		var refused = await Assert.ThrowsAsync<SiloException>(() => new SiloApi(new HttpClient(gone), "http://x.test").SystemInfoAsync());
		Assert.Equal(SiloFailure.Other, refused.Failure);

		using var plain = new StubHandler(_ => new HttpResponseMessage((HttpStatusCode)426) { Content = new StringContent("Upgrade Required") });
		Assert.Null(await new SiloApi(new HttpClient(plain), "http://x.test").DetectAsync());
	}

	[Fact]
	public async Task TheSystemInfo_CarriesTheDigest_AndTheTokenPair_NamesItsAccount()
	{
		var info = await Api(new FakeNativeSilo()).SystemInfoAsync();
		Assert.Equal((2, SiloContract.BuiltAgainst), (info.ApiMajor, info.ContractDigest));

		using var login = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent("""{"access_token":"a","refresh_token":"r","expires_in":28800,"user":{"id":"42","username":"qa"}}""", Encoding.UTF8, "application/json"),
		});
		var pair = await new SiloApi(new HttpClient(login), "http://x.test").LoginAsync("qa", "x");
		Assert.Equal(("42", "qa"), (pair.AccountId, pair.AccountName));
		Assert.DoesNotContain("\"a\"", pair.ToString(), StringComparison.Ordinal);

		using var poll = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent("""{"status":"approved","poll_after":5,"opened":true,"profile_id":"p2","profile_token":"","temporary":false,"tokens":{"access_token":"a","refresh_token":"r","expires_in":60,"user":{"id":"42","username":"qa"}}}""", Encoding.UTF8, "application/json"),
		});
		var approved = await new SiloApi(new HttpClient(poll), "http://x.test").PollDeviceAsync("dc");
		Assert.Equal(("42", "qa", "p2"), (approved.AccountId, approved.AccountName, approved.ProfileId));
	}

	private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
	}
}

/// <summary>
/// Nixie 1.11 (silo, S1): <see cref="SiloClient"/>'s session members: the sign-in made the app's (no token in the session's statics, the
/// user's files found by its saved entry's login), Sign out ending the session, the user asked of Silo with playback preferences kept on
/// this PC, another device's code approved, and the request the other streams use.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloClientSessionTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-siloclient-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly FakeNativeSilo _silo = new();
	private readonly ObservableCollection<SavedServer> _servers = [];
	private readonly SiloSessions _sessions;
	private readonly SiloClient _client;

	public SiloClientSessionTests()
	{
		_homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(_servers);
		_sessions = new SiloSessions(settings.Object, null, _homeCache, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		};
		_client = new SiloClient(_sessions, _homeCache, Path.Combine(_folder, "Data"), new CoreListLogger<SiloClient>()) { UsePictures = false };
	}

	public void Dispose()
	{
		_homeCache.Dispose();
		TestFolder.Delete(_folder);
	}

	private async Task SignIn(string savedName = "qa", bool remembered = false)
	{
		var kept = SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 28_800) { AccountId = "acct-1" }, "p-main", null, null, DateTimeOffset.UtcNow);
		_sessions.UseNative(Silo, Main, kept, savedName, remembered);
		await _client.Initialize(Silo, new AuthenticationResult
		{
			AccessToken = "",
			ServerId = "srv",
			User = new UserDto { Id = Main, Name = "Main", ServerId = "srv", Policy = new UserPolicy { IsAdministrator = false } },
		});
	}

	[Fact]
	public async Task Initialize_MakesTheSessionTheApps_WithNoTokenInTheStatics_AndTheFilesLoginIsTheSavedEntrys()
	{
		SessionInfo.AccessToken = "left-over";
		await SignIn(savedName: "qa#Kid");

		Assert.Equal((Silo, Main), (_client.BaseUrl, _client.UserId));
		Assert.Equal((Silo, "srv", "", ""), (SessionInfo.BaseUrl, SessionInfo.ServerId, SessionInfo.AccessToken, SessionInfo.SessionId));
		Assert.Equal(Main, SessionInfo.CurrentUser.Id);
		Assert.Empty(SessionInfo.Plugins);
		Assert.Equal(HomeCache.FileKey(Silo, Main), _client.SessionKey);
		Assert.True(_sessions.IsNative(_client.SessionKey)); // the sign-in's SigningIn found its own session in place

		// the files' login: the saved entry's name (1.10's layer name of the profile), not the profile shown
		using var other = new HomeCache(Path.Combine(_folder, "Other"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		other.SignedIn(Silo, Main, "srv", "qa#Kid");
		Assert.Equal(other.LoginKey(Silo, Main), _homeCache.LoginKey(Silo, Main));
	}

	// the coordinator's ask: S2's catalog begins with every native sign-in (new, restored, a profile switch) and ends with it
	[Fact]
	public async Task TheCatalog_BeginsWithTheNativeSignIn_ReadsAsItsProfile_AndEndsAtSignOut()
	{
		Assert.Null(_client.CatalogMap);
		await SignIn();

		var first = _client.CatalogMap;
		Assert.NotNull(first);
		var views = await _client.GetUserViews(); // S2's read, through the session
		var read = Assert.Single(_silo.Of("/api/v2/user/libraries"));
		Assert.Equal(("access-1", "p-main"), (read.Bearer, read.Profile));
		Assert.NotNull(views);

		// a profile switch: the catalog begins again, as the new profile
		var kid = SiloIds.ProfileUser("acct-1", "p-kid");
		await _sessions.SwitchProfileAsync(_client.SessionKey, kid, new SiloProfile("p-kid", "Kid", HasPin: false, IsPrimary: false), null);
		await _client.Initialize(Silo, new AuthenticationResult { AccessToken = "", ServerId = "srv", User = new UserDto { Id = kid, Name = "Kid" } });
		Assert.NotNull(_client.CatalogMap);
		Assert.NotSame(first, _client.CatalogMap);
		_ = await _client.GetUserViews();
		Assert.Equal("p-kid", _silo.Of("/api/v2/user/libraries").Last().Profile);

		await _client.Logout();
		Assert.Null(_client.CatalogMap);
	}

	// the coordinator's ask: S4's writes (favourites, watched marks, positions) go through the native session
	[Fact]
	public async Task HomesWrites_GoThroughTheNativeSession_AsItsProfile()
	{
		var film = new BaseItemDto { Id = SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-603"), Type = BaseItemDto_Type.Movie, UserData = new UserItemDataDto { IsFavorite = false } };
		Assert.Null(await _client.SetIsFavorite(film, true)); // no sign-in: nothing sent
		Assert.Empty(_silo.Of("/api/v2/favorites/movie-tmdb-603"));

		await SignIn();
		var data = await _client.SetIsFavorite(film, true);

		Assert.True(data?.IsFavorite);
		var write = Assert.Single(_silo.Of("/api/v2/favorites/movie-tmdb-603"));
		Assert.Equal(("PUT", "access-1", "p-main"), (write.Method, write.Bearer, write.Profile));
		Assert.NotNull(await _client.SetPlayed(film, true));
		Assert.Equal("POST", Assert.Single(_silo.Of("/api/v2/watched/movie-tmdb-603")).Method);
	}

	// S2's upgrade signal: S1's own requests (Home's writes, the account read) raise it too, once, so the shell says "update Nixie"
	[Fact]
	public async Task AnUpgradeAnswer_OnTheSessionsOwnRequests_RaisesTheUpgradeSignal_Once()
	{
		await SignIn();
		using var _ = SiloUpgrade.ForTests();
		var heard = 0;
		void Heard(object? sender, EventArgs e) => heard++;
		SiloUpgrade.Required += Heard;
		try
		{
			_silo.UpgradeStatus = 426;
			var refused = await Assert.ThrowsAsync<SiloException>(() => _client.GetJsonAsync("/api/v2/catalog?limit=1"));
			Assert.Equal(SiloFailure.UpgradeRequired, refused.Failure);
			Assert.Null(await _client.GetCurrentUser());
			Assert.True(SiloUpgrade.Raised);
			Assert.Equal(1, heard);
		}
		finally
		{
			SiloUpgrade.Required -= Heard;
		}
	}

	[Fact]
	public async Task TheCatalog_EndsWhenAnotherServerIsSignedInTo()
	{
		await SignIn();
		Assert.NotNull(_client.CatalogMap);

		_homeCache.SignedIn("http://jellyfin.test:8096", Guid.NewGuid(), "jf", "alice"); // what a Jellyfin sign-in raises (JellyfinClient.Initialize)

		Assert.Null(_client.CatalogMap);
	}

	[Fact]
	public async Task TheCatalogsIdMap_IsKeyedBySilosOwnServerId_WhenTheSessionKnowsIt()
	{
		var kept = SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", 28_800) { AccountId = "acct-1" }, "p-main", null, null, DateTimeOffset.UtcNow) with { ServerId = "identity-1" };
		_sessions.UseNative(Silo, Main, kept, "qa", remembered: false);
		await _client.Initialize(Silo, new AuthenticationResult { AccessToken = "", ServerId = "layer-id", User = new UserDto { Id = Main, Name = "Main" } });
		_client.CatalogMap!.Ids.Remember(SiloIdKind.Genre, "Drama");
		_client.EndCatalog(); // flushes the map

		var byIdentity = new SiloIds(SiloIds.FolderIn(Path.Combine(_folder, "Data")), "identity-1");
		Assert.Equal(1, byIdentity.Count);
	}

	[Fact]
	public async Task TheOtherStreamsRequest_GoesAsTheSignedInProfile()
	{
		await SignIn();
		using var _ = await _client.GetJsonAsync("/api/v2/catalog?limit=1");
		var read = Assert.Single(_silo.Of("/api/v2/catalog"));
		Assert.Equal(("access-1", "p-main"), (read.Bearer, read.Profile));
	}

	[Fact]
	public async Task SignOut_EndsTheNativeSessionOnSilo_AndForgetsTheUsersHome()
	{
		await SignIn();
		var key = _client.SessionKey;
		await _client.Logout();

		Assert.False(_sessions.IsNative(key));
		Assert.Equal("access-1", Assert.Single(_silo.Of("/api/v2/auth/logout")).Bearer);
		await _client.Logout(); // again: nothing left to end
		Assert.Single(_silo.Of("/api/v2/auth/logout"));
	}

	[Fact]
	public async Task SwitchUser_LeavesTheKeptSessionAlone_AndEndsTheCatalog()
	{
		await SignIn(remembered: true);
		Assert.NotNull(_client.CatalogMap);
		_client.LeaveSession();
		Assert.True(_sessions.IsNative(_client.SessionKey));
		Assert.Empty(_silo.Of("/api/v2/auth/logout"));
		Assert.Null(_client.CatalogMap); // the review's Minor 9
	}

	[Fact]
	public async Task TheCurrentUser_IsAskedOfSilo_AndThePlaybackPreferences_AreKeptOnThisPc()
	{
		await SignIn();
		var user = await _client.GetCurrentUser();
		Assert.NotNull(user);
		Assert.Equal((Main, "Main", false), (user.Id, user.Name, user.Policy!.IsAdministrator == true));
		Assert.Equal(("", "", UserConfiguration_SubtitleMode.Default, true),
			(user.Configuration!.AudioLanguagePreference, user.Configuration.SubtitleLanguagePreference, user.Configuration.SubtitleMode, user.Configuration.EnableNextEpisodeAutoPlay));
		Assert.Single(_silo.Of("/api/v2/account/me"));
		Assert.Null(_silo.Of("/api/v2/account/me")[0].Profile); // the account's own route

		user.Configuration.AudioLanguagePreference = "fra";
		user.Configuration.SubtitleMode = UserConfiguration_SubtitleMode.Always;
		user.Configuration.EnableNextEpisodeAutoPlay = false;
		Assert.True(await _client.SaveUserConfiguration(Main, user.Configuration));
		Assert.False(await _client.SaveUserConfiguration(Guid.NewGuid(), user.Configuration)); // another user's: not this sign-in's

		var again = await _client.GetCurrentUser();
		Assert.Equal(("fra", UserConfiguration_SubtitleMode.Always, false),
			(again!.Configuration!.AudioLanguagePreference, again.Configuration.SubtitleMode, again.Configuration.EnableNextEpisodeAutoPlay));
		Assert.DoesNotContain(_silo.Requests, x => x.Method != "GET"); // nothing written to Silo
	}

	[Fact]
	public async Task TheCurrentUser_IsNull_WhenSiloCantBeAsked()
	{
		await SignIn();
		_silo.Live.Clear();
		_silo.RefreshStatus = HttpStatusCode.ServiceUnavailable;
		Assert.Null(await _client.GetCurrentUser());
	}

	[Fact]
	public async Task AnotherDevicesCode_SilosOwn_IsApproved_AndTheWrongOnesSaySo_NeverThroughTheLayer()
	{
		await SignIn();
		Assert.Equal(QuickConnectApproval.Approved, await _client.ApproveQuickConnect(" ABCD-1234 "));
		Assert.Contains("ABCD-1234", Assert.Single(_silo.Of("/api/v2/auth/device/approve")).Body, StringComparison.Ordinal);

		Assert.Equal(QuickConnectApproval.NoSuchCode, await _client.ApproveQuickConnect("WXYZ-0000"));
		Assert.Equal(QuickConnectApproval.NoSuchCode, await _client.ApproveQuickConnect("123 456")); // a Jellyfin app's: no Silo device waits with it
		Assert.Equal(QuickConnectApproval.NoSuchCode, await _client.ApproveQuickConnect("  "));
		Assert.True(await _client.Authenticate("ABCD-1234"));
		Assert.Empty(_silo.Of("/api/v2/auth/device/approve-handoff")); // a call whose only use is the layer: never
	}
}
