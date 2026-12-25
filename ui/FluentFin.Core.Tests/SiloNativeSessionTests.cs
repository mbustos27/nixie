using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Subjects;
using System.Text;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Silo's own API as a native sign-in needs it (Nixie 1.11, S1): the contract, the account, a refresh that rotates the pair, profiles and
/// their PIN (five wrong ones lock it: 429), another device's code, and a read that wants the profile. Every request is recorded.
/// </summary>
internal sealed class FakeNativeSilo : HttpMessageHandler
{
	private readonly Lock _lock = new();
	public readonly List<(string Method, string Path, string? Bearer, string? Profile, string? ProfileToken, string Body)> Requests = [];
	public readonly HashSet<string> Live = ["access-1"];
	public string AccessNow = "access-1";
	public string RefreshNow = "refresh-1";
	public int Refreshes;
	public HttpStatusCode RefreshStatus = HttpStatusCode.OK;
	public TimeSpan RefreshDelay = TimeSpan.Zero;
	public int ExpiresIn = 1000;
	public bool PinLocked;
	public bool RefuseReads; // the catalog answers 401 whatever the token
	public string? ProofWanted; // 1.21.1 (S1): a read as a profile without this X-Profile-Token answers 403 with ProofProblem
	public string ProofProblem = "profile_verification_required";
	public int UpgradeStatus; // 410 or 426: every route answers client_upgrade_required
	public string SystemInfo = """{"server_version":"abc","api_major":2,"contract_digest":"d822beeecdb680ac7bd0b12f17b50bd4ff975de5c94d1c725c78c8150f7f8c87"}""";
	public string ProfilesJson = """{"items":[{"id":"p-main","name":"Main","has_pin":false,"is_primary":true},{"id":"p-kid","name":"Kid","has_pin":true,"is_primary":false}]}""";

	private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	private static HttpResponseMessage Problem(int status, string code, TimeSpan? retryAfter = null)
	{
		var response = new HttpResponseMessage((HttpStatusCode)status)
		{
			Content = new StringContent($$"""{"type":"https://siloserver.org/docs/api/v2/problems/{{code}}","title":"x","status":{{status}}}""", Encoding.UTF8, "application/problem+json"),
		};
		if (retryAfter is { } wait)
		{
			response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);
		}

		return response;
	}

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
		var path = request.RequestUri!.AbsolutePath;
		var bearer = request.Headers.Authorization?.Parameter;
		lock (_lock)
		{
			Requests.Add((request.Method.Method, path, bearer, request.Headers.TryGetValues("X-Profile-Id", out var p) ? p.Single() : null,
				request.Headers.TryGetValues("X-Profile-Token", out var t) ? t.Single() : null, body));
		}

		if (UpgradeStatus is 410 or 426)
		{
			return Problem(UpgradeStatus, "client_upgrade_required");
		}

		switch (path)
		{
			case "/api/v2/system/info":
				return Json(HttpStatusCode.OK, SystemInfo);
			case "/api/v2/auth/refresh":
				await Task.Delay(RefreshDelay, cancellationToken);
				if (RefreshStatus != HttpStatusCode.OK)
				{
					return Problem((int)RefreshStatus, "session_expired");
				}

				lock (_lock)
				{
					if (!body.Contains(RefreshNow, StringComparison.Ordinal))
					{
						return Problem(401, "session_expired"); // a spent refresh token: the rotation's rule
					}

					var n = ++Refreshes;
					Live.Remove(AccessNow);
					AccessNow = $"access-{n + 1}";
					RefreshNow = $"refresh-{n + 1}";
					Live.Add(AccessNow);
					return Json(HttpStatusCode.OK, $$"""{"access_token":"{{AccessNow}}","refresh_token":"{{RefreshNow}}","expires_in":{{ExpiresIn}}}""");
				}

			case "/api/v2/auth/logout":
				lock (_lock)
				{
					Live.Remove(bearer ?? "");
				}

				return new HttpResponseMessage(HttpStatusCode.NoContent);
		}

		lock (_lock)
		{
			if (bearer is null || !Live.Contains(bearer))
			{
				return Problem(401, "invalid_token");
			}
		}

		if (ProofWanted is { } proof && request.Headers.Contains("X-Profile-Id")
			&& !(request.Headers.TryGetValues("X-Profile-Token", out var shown) && shown.Single() == proof))
		{
			return Problem(403, ProofProblem); // Silo's contract: a PIN profile's read without a proof it takes
		}

		if (path == "/api/v2/account/me")
		{
			return Json(HttpStatusCode.OK, """{"id":"acct-1","username":"qa"}""");
		}

		if (path == "/api/v2/profiles")
		{
			return Json(HttpStatusCode.OK, ProfilesJson);
		}

		if (path.StartsWith("/api/v2/favorites/", StringComparison.Ordinal) || path.StartsWith("/api/v2/watched/", StringComparison.Ordinal))
		{
			return request.Headers.Contains("X-Profile-Id") ? new HttpResponseMessage(HttpStatusCode.NoContent) : Problem(422, "validation_failed");
		}

		if (path == "/api/v2/user/libraries")
		{
			return request.Headers.Contains("X-Profile-Id")
				? Json(HttpStatusCode.OK, """{"items":[{"id":"1","name":"Films","type":"movies"}]}""")
				: Problem(422, "validation_failed");
		}

		if (path.EndsWith("/verify-pin", StringComparison.Ordinal))
		{
			if (PinLocked)
			{
				return Problem(429, "rate_limited", TimeSpan.FromSeconds(240));
			}

			return body.Contains("\"1234\"", StringComparison.Ordinal)
				? Json(HttpStatusCode.OK, """{"valid":true,"profile_token":"pin-proof","expires_at":"2030-01-01T00:00:00.000Z"}""")
				: Json(HttpStatusCode.OK, """{"valid":false,"expires_at":null}""");
		}

		if (path == "/api/v2/auth/device/approve")
		{
			return body.Contains("ABCD-1234", StringComparison.Ordinal) ? Json(HttpStatusCode.OK, """{"status":"approved"}""") : Problem(404, "not_found");
		}

		if (path == "/api/v2/auth/device/approve-handoff")
		{
			return body.Contains("123456", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.NoContent) : Problem(403, "permission_denied");
		}

		if (path.StartsWith("/api/v2/catalog", StringComparison.Ordinal))
		{
			if (RefuseReads)
			{
				return Problem(401, "invalid_token");
			}

			return request.Headers.Contains("X-Profile-Id") ? Json(HttpStatusCode.OK, """{"items":[]}""") : Problem(422, "validation_failed");
		}

		return Problem(404, "not_found");
	}

	public int Count(string path)
	{
		lock (_lock)
		{
			return Requests.Count(x => x.Path == path);
		}
	}

	public List<(string Method, string Path, string? Bearer, string? Profile, string? ProfileToken, string Body)> Of(string path)
	{
		lock (_lock)
		{
			return [.. Requests.Where(x => x.Path == path)];
		}
	}
}

/// <summary>
/// Nixie 1.11 (silo, S1): the native sign-in as the app's session (<see cref="SiloSessions"/>' native mode): keyed by the profile's user,
/// one stored session per account (a profile switch keeps the tokens), refreshed at about 80% of the token's life (one at a time), a
/// <c>401</c> refreshed and replayed once, a PIN never retried, the saved entry's form, and the contract and upgrade words.
/// </summary>
public sealed class SiloNativeSessionTests : IDisposable
{
	private const string Silo = "http://silo.test:8290";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silonative-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly HomeCache _homeCache;
	private readonly FakeNativeSilo _silo = new();
	private readonly Mock<ISettings> _settings = new();
	private readonly ObservableCollection<SavedServer> _servers = [];
	private readonly CoreListLogger<SiloSessions> _log = new();
	private DateTimeOffset _now = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
	private int _saves;

	public SiloNativeSessionTests()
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

	internal SiloSessions Sessions() => new(_settings.Object, null, _homeCache, _log)
	{
		CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
		BudgetFor = _ => SiloBudget.Fresh(),
		Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
		Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		Now = () => _now,
	};

	private SiloKept Kept(int expiresIn = 1000) =>
		SiloKept.From(Silo, new SiloSession("access-1", "refresh-1", expiresIn) { AccountId = "acct-1" }, "p-main", null, null, _now) with { PrimaryName = "Main" };

	private (SavedServer Server, SavedUser User) Saved(SiloSessions sessions, SiloKept kept, string name = "qa")
	{
		var user = sessions.SavedNative(name, kept);
		var server = new SavedServer { Id = "srv", LocalUrl = Silo, SiloUrl = Silo, Users = [user] };
		_servers.Add(server);
		return (server, user);
	}

	// ---- the 80% rule

	[Fact]
	public void TheRefreshIsDue_At80PercentOfTheTokensLife_OrUnderAMinuteLeft_AndA110TokenKnowsOnlyTheMinute()
	{
		var kept = Kept(expiresIn: 1000);
		Assert.False(kept.RefreshDue(_now.AddSeconds(799)));
		Assert.True(kept.RefreshDue(_now.AddSeconds(800)));
		var longLived = Kept(expiresIn: 28_800); // the QA server's 8 hours
		Assert.False(longLived.RefreshDue(_now.AddHours(6.3)));
		Assert.True(longLived.RefreshDue(_now.AddHours(6.41)));

		var keptBy110 = kept with { AccessIssued = null };
		Assert.False(keptBy110.RefreshDue(_now.AddSeconds(900)));
		Assert.True(keptBy110.RefreshDue(_now.AddSeconds(941)));
		Assert.False((kept with { RefreshToken = null }).RefreshDue(_now.AddSeconds(990))); // nothing to refresh with
	}

	// ---- the native session: keyed by profile, its headers, the refresh rules

	[Fact]
	public async Task TheNativeSession_IsKeyedByTheProfilesUser_AndEveryReadCarriesTheProfile()
	{
		var sessions = Sessions();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var key = HomeCache.FileKey(Silo, Main);
		Assert.True(sessions.IsNative(key));
		Assert.False(sessions.IsNative(HomeCache.FileKey(Silo, Kid)));
		Assert.Equal(("qa", false, "p-main", "acct-1", Silo), sessions.NativeOf(key)!.Value);

		using var _ = await sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog?limit=1");
		var read = Assert.Single(_silo.Of("/api/v2/catalog"));
		Assert.Equal(("access-1", "p-main", (string?)null), (read.Bearer, read.Profile, read.ProfileToken));
		await Assert.ThrowsAsync<SiloException>(() => sessions.SendAsync(HomeCache.FileKey(Silo, Kid), HttpMethod.Get, "/api/v2/catalog"));
	}

	[Fact]
	public async Task At80Percent_ItIsRefreshedBeforeTheRead_OnceForReadsTogether_AndTheNewPairIsSaved()
	{
		var sessions = Sessions();
		var (_, user) = Saved(sessions, Kept());
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: true);
		var key = HomeCache.FileKey(Silo, Main);
		_now = _now.AddSeconds(810);
		_silo.RefreshDelay = TimeSpan.FromMilliseconds(80);

		var reads = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog")));
		foreach (var read in reads)
		{
			read.Dispose();
		}

		Assert.Equal(1, _silo.Refreshes); // one at a time: the others used its new pair
		Assert.All(_silo.Of("/api/v2/catalog"), x => Assert.Equal("access-2", x.Bearer));
		Assert.Equal("access-2", sessions.ReadSaved(user)!.AccessToken); // rotated: saved at once
		Assert.Equal("refresh-2", sessions.ReadSaved(user)!.RefreshToken);
	}

	[Fact]
	public async Task A401_GetsOneRefreshAndOneReplay_AndASecond401IsNotTheSessionsEnd()
	{
		var sessions = Sessions();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var key = HomeCache.FileKey(Silo, Main);
		_silo.Live.Remove("access-1"); // Silo stopped taking it (not due by the clock)

		using (var _ = await sessions.SendAsync(key, HttpMethod.Post, "/api/v2/catalog", new { a = 1 }))
		{
		}

		Assert.Equal(1, _silo.Refreshes);
		Assert.Equal(["access-1", "access-2"], _silo.Of("/api/v2/catalog").Select(x => x.Bearer));
		Assert.All(_silo.Of("/api/v2/catalog"), x => Assert.Equal("{\"a\":1}", x.Body));

		_silo.RefuseReads = true; // the replay refused too: said, the session stays (only a refused refresh ends it)
		var refused = await Assert.ThrowsAsync<SiloException>(() => sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog"));
		Assert.Equal(SiloFailure.Refused, refused.Failure);
		Assert.Equal(2, _silo.Refreshes); // one refresh for this read, one replay, no more
		Assert.Equal(4, _silo.Count("/api/v2/catalog"));
		Assert.True(sessions.IsNative(key));
	}

	[Fact]
	public async Task OnlyA401OnTheRefreshItself_EndsTheSession_AndAPauseKeepsIt()
	{
		var sessions = Sessions();
		var (_, user) = Saved(sessions, Kept());
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: true);
		var key = HomeCache.FileKey(Silo, Main);
		_now = _now.AddSeconds(900);

		_silo.RefreshStatus = HttpStatusCode.ServiceUnavailable;
		await Assert.ThrowsAsync<SiloException>(() => sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog"));
		Assert.True(sessions.IsNative(key)); // a 503 keeps it
		Assert.NotEmpty(user.Silo);
	}

	// ---- the review's Major 1: a cancelled read never loses a refresh's new pair

	[Fact]
	public async Task AReadCancelledDuringItsRefresh_KeepsTheNewPair_AndTheSessionGoesOn()
	{
		var sessions = Sessions();
		var (_, user) = Saved(sessions, Kept());
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: true);
		var key = HomeCache.FileKey(Silo, Main);
		_now = _now.AddSeconds(810); // due
		_silo.RefreshDelay = TimeSpan.FromMilliseconds(300);
		using var leaving = new CancellationTokenSource(TimeSpan.FromMilliseconds(50)); // the page left while Silo was refreshing

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog", null, leaving.Token));
		await Until(() => _silo.Refreshes == 1 && sessions.ReadSaved(user)?.RefreshToken == "refresh-2");

		_silo.RefreshDelay = TimeSpan.Zero;
		using (var _ = await sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog"))
		{
		}

		Assert.Equal("access-2", _silo.Of("/api/v2/catalog").Last().Bearer);
		Assert.Equal(1, _silo.Refreshes); // the spent refresh token was never sent again
		Assert.True(sessions.IsNative(key));
	}

	[Fact]
	public async Task TheStartsLimit_DuringTheRefresh_StillSavesTheNewPair_AndTheNextStartGoesOn()
	{
		var sessions = Sessions();
		var (server, user) = Saved(sessions, Kept());
		_now = _now.AddSeconds(900);
		_silo.RefreshDelay = TimeSpan.FromMilliseconds(300);
		using var startLimit = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sessions.ResumeAsync(server, user, startLimit.Token));
		await Until(() => sessions.ReadSaved(user)?.RefreshToken == "refresh-2");

		_silo.RefreshDelay = TimeSpan.Zero;
		var next = await Sessions().ResumeAsync(server, user);
		Assert.Equal("access-2", next.Session.AccessToken);
		Assert.Equal(1, _silo.Refreshes);
	}

	private static async Task Until(Func<bool> condition)
	{
		// 1.23.6: a deadline of 30 s, over as soon as it holds (it gave up after 300 naps, about 3 s)
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !condition() && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	// ---- the review's Major 3: a PIN lockout is that profile's, never a pause of everything

	[Fact]
	public async Task APinLockout_HoldsNothingElse_OnTheAccountsSharedBudget()
	{
		var budget = SiloBudget.Fresh();
		var sessions = Sessions();
		sessions.BudgetFor = _ => budget; // one budget, as the app has it
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var key = HomeCache.FileKey(Silo, Main);
		_silo.PinLocked = true;

		var locked = await Assert.ThrowsAsync<SiloException>(() => sessions.CheckPinAsync(key, "p-kid", "1234"));
		Assert.Equal((SiloFailure.Busy, TimeSpan.FromSeconds(240)), (locked.Failure, locked.RetryAfter));

		// the catalog, Home and a sign-out go on at once (it held the whole budget for the lockout's 4 minutes)
		using (var _ = await sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog").WaitAsync(TimeSpan.FromSeconds(5)))
		{
		}

		await sessions.SignOutAsync().WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Single(_silo.Of("/api/v2/auth/logout"));
	}

	// ---- the review's Major 4: two windows share one rotating refresh token

	[Fact]
	public async Task TwoWindows_TheSecondTakesOverTheFirstsNewPair_NeverEndingItsSession()
	{
		var seed = Sessions();
		var disk = new System.Text.Json.Nodes.JsonObject
		{
			["Servers"] = System.Text.Json.JsonSerializer.SerializeToNode(new List<SavedServer>
			{
				new() { Id = "srv", LocalUrl = Silo, SiloUrl = Silo, Users = [seed.SavedNative("qa", Kept())] },
			}),
		};
		var local = new Mock<Contracts.Services.ILocalSettingsService>();
		local.Setup(x => x.ReadSettingFromDisk("Servers")).Returns(() => disk["Servers"]?.DeepClone());
		var scope = "nixie-test-" + Guid.NewGuid().ToString("N");
		SiloSessions Window()
		{
			var servers = new ObservableCollection<SavedServer>(System.Text.Json.JsonSerializer.Deserialize<List<SavedServer>>(disk["Servers"]!.ToJsonString())!);
			var settings = new Mock<ISettings>();
			settings.SetupGet(x => x.Servers).Returns(servers);
			settings.Setup(x => x.SaveServerDetails()).Callback(() => disk["Servers"] = System.Text.Json.JsonSerializer.SerializeToNode(servers));
			var window = new SiloSessions(settings.Object, local.Object, _homeCache, _log)
			{
				CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
				BudgetFor = _ => SiloBudget.Fresh(),
				Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
				Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
				Now = () => _now,
				CrossWindowScope = scope,
			};
			window.UseNative(Silo, Main, window.ReadSaved(servers[0].Users[0])!, "qa", remembered: true);
			return window;
		}

		var first = Window();
		var second = Window();
		var key = HomeCache.FileKey(Silo, Main);
		_now = _now.AddSeconds(810); // due in both

		using (var _ = await first.SendAsync(key, HttpMethod.Get, "/api/v2/catalog"))
		{
		}

		using (var _ = await second.SendAsync(key, HttpMethod.Get, "/api/v2/catalog"))
		{
		}

		Assert.Equal(1, _silo.Refreshes); // the second never sent the spent refresh token
		Assert.Equal("access-2", _silo.Of("/api/v2/catalog").Last().Bearer);
		Assert.True(second.IsNative(key));
		Assert.True(first.IsNative(key));
		Assert.Contains("refresh-2", Encoding.UTF8.GetString([.. Convert.FromBase64String((string)disk["Servers"]![0]!["Users"]![0]!["Silo"]!).Select(b => (byte)(b ^ 0x5A))]), StringComparison.Ordinal);
	}

	// ---- the review's Minor 7: Silo's quota is the account's: one budget whichever profile acts

	[Fact]
	public async Task TheBudget_IsTheAccounts_AcrossAProfileSwitch()
	{
		var budgets = new Dictionary<string, SiloBudget>();
		var sessions = Sessions();
		sessions.BudgetFor = k => budgets.TryGetValue(k, out var b) ? b : budgets[k] = SiloBudget.Fresh();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var main = sessions.Budget(HomeCache.FileKey(Silo, Main));
		var kidKey = await sessions.SwitchProfileAsync(HomeCache.FileKey(Silo, Main), Kid, new SiloProfile("p-kid", "Kid", false, false), null);

		Assert.Same(main, sessions.Budget(kidKey));
		Assert.Same(main, budgets[SiloSessions.AccountBudgetKey(Silo, "acct-1")]);
	}

	[Fact]
	public void TheSavedEntry_HasNoPasswordNorToken_So110PassesItBy()
	{
		var entry = Sessions().SavedNative("qa", Kept());
		Assert.Empty(entry.Password);
		Assert.Empty(entry.Token);
		Assert.True(SavedSignIns.CanSignIn(entry)); // 1.11 signs in with its session
		Assert.False(entry.Password.Length > 0 || entry.Token.Length > 0); // 1.10.1's own rule: it sends nothing
	}

	// ---- one stored session per account: Who's watching

	[Fact]
	public async Task SwitchingProfile_KeepsTheTokens_ChangesTheKey_AndSavesTheOneEntry()
	{
		var sessions = Sessions();
		var (_, user) = Saved(sessions, Kept());
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: true);
		var mainKey = HomeCache.FileKey(Silo, Main);

		var kid = new SiloProfile("p-kid", "Kid", HasPin: true, IsPrimary: false);
		var kidKey = await sessions.SwitchProfileAsync(mainKey, Kid, kid, "pin-proof");

		Assert.Equal(HomeCache.FileKey(Silo, Kid), kidKey);
		Assert.False(sessions.IsNative(mainKey));
		using (var _ = await sessions.SendAsync(kidKey, HttpMethod.Get, "/api/v2/catalog"))
		{
		}

		var read = Assert.Single(_silo.Of("/api/v2/catalog"));
		Assert.Equal(("access-1", "p-kid", "pin-proof"), (read.Bearer, read.Profile, read.ProfileToken)); // the same session, no new sign-in
		Assert.Equal(0, _silo.Count("/api/v2/auth/login"));
		var saved = sessions.ReadSaved(user)!;
		Assert.Equal(("p-kid", "Kid", "access-1"), (saved.ProfileId, saved.ProfileName, saved.AccessToken));
		Assert.Single(_servers[0].Users); // one entry for the account
		Assert.Equal("qa", sessions.NativeOf(kidKey)!.Value.SavedName);

		// back to the primary: its own name kept, no proof
		await sessions.SwitchProfileAsync(kidKey, Main, new SiloProfile("p-main", "Main", false, true), null);
		var back = sessions.ReadSaved(user)!;
		Assert.Equal(("p-main", (string?)null, "Main", (string?)null), (back.ProfileId, back.ProfileName, back.PrimaryName, back.ProfileToken));
	}

	/// <summary>
	/// 1.21.1 (S1): Silo stops taking a PIN profile's proof (it expired or was revoked, or a PIN was added while the profile was in
	/// use): every read as the profile answers 403 profile_verification_required. No code knew that answer, so every page said it
	/// couldn't load, a restart "worked" and failed again, and Who's watching had no PIN box for the profile in use. Now the
	/// refusal is noted (only that explicit answer), the pages say what to do, nothing is signed out or forgotten, and the new
	/// proof from the PIN clears it.
	/// </summary>
	[Fact]
	public async Task AProofSiloNoLongerTakes_IsNoted_SaysWhatToDo_SignsNothingOut_AndTheNewProofClearsIt()
	{
		var sessions = Sessions();
		var (_, user) = Saved(sessions, Kept());
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: true);
		var kid = new SiloProfile("p-kid", "Kid", HasPin: true, IsPrimary: false);
		var key = await sessions.SwitchProfileAsync(HomeCache.FileKey(Silo, Main), Kid, kid, "pin-proof");
		_silo.ProofWanted = "pin-proof";
		(await sessions.GetAsync(key, "/api/v2/catalog?limit=1")).Dispose();
		Assert.False(sessions.ProofRefused(key));

		// another 403, and a 401 that a refresh mends, are not it
		_silo.ProofWanted = "pin-proof-2";
		_silo.ProofProblem = "permission_denied";
		var denied = await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(key, "/api/v2/catalog?limit=1"));
		Assert.False(SiloSessions.IsProofRefusal(denied));
		Assert.False(sessions.ProofRefused(key));
		Assert.False(SiloSessions.IsProofRefusal(new SiloException(SiloFailure.Unreachable)));
		Assert.False(SiloSessions.IsProofRefusal(new SiloException(SiloFailure.Refused, 401, code: SiloSessions.ProofRefusedCode)));

		// Silo's own words for it: noted, and the page's words say what to do on this PC
		_silo.ProofProblem = SiloSessions.ProofRefusedCode;
		AnswerTrace.Begin();
		var refused = await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(key, "/api/v2/catalog?limit=1"));
		Assert.True(SiloSessions.IsProofRefusal(refused));
		Assert.True(sessions.ProofRefused(key));
		Assert.Equal(AnswerWithheld.ProfileLocked, AnswerTrace.Current?.Withheld);
		// 1.22: every Silo sign-in has it; the words round: one sentence each, the profile by its name when one is kept
		Assert.Equal(SiloPinWords.PageNoButton(sessions.ProofRefusalOf(key)!.ProfileName), FluentFin.Core.ViewModels.LoadMessages.CheckServer());
		Assert.EndsWith(" needs its PIN. Choose Enter PIN in the Account menu.", FluentFin.Core.ViewModels.LoadMessages.CheckServer(), StringComparison.Ordinal);
		await Assert.ThrowsAsync<SiloException>(() => sessions.SendAsync(key, HttpMethod.Get, "/api/v2/user/libraries")); // the other way to Silo's API too
		Assert.Single(_log.Entries, x => x.Message.Contains("asks for the profile's PIN again", StringComparison.Ordinal)); // said once

		// nothing was signed out, refreshed away or forgotten for it
		Assert.True(sessions.IsNative(key));
		Assert.Equal(0, _silo.Count("/api/v2/auth/logout"));
		Assert.Equal(0, _silo.Refreshes);
		Assert.Equal(("p-kid", "pin-proof"), (sessions.ReadSaved(user)!.ProfileId, sessions.ReadSaved(user)!.ProfileToken));
		(await sessions.ProfilesAsync(key)).ToList(); // the account's own routes still answer (Who's watching can list and check)

		// the PIN entered in Who's watching: the same profile with the proof Silo takes now
		var same = await sessions.SwitchProfileAsync(key, Kid, kid, "pin-proof-2");
		Assert.Equal(key, same);
		Assert.False(sessions.ProofRefused(key));
		(await sessions.GetAsync(key, "/api/v2/catalog?limit=1")).Dispose();
		Assert.Equal("pin-proof-2", _silo.Of("/api/v2/catalog").Last().ProfileToken);
	}

	[Fact]
	public async Task ARefreshDuringASwitch_KeepsItsNewPair_ForTheNewProfile()
	{
		var sessions = Sessions();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var mainKey = HomeCache.FileKey(Silo, Main);
		_now = _now.AddSeconds(810);
		_silo.RefreshDelay = TimeSpan.FromMilliseconds(150);
		var reading = sessions.SendAsync(mainKey, HttpMethod.Get, "/api/v2/catalog");
		await Task.Delay(30);
		var kidKey = await sessions.SwitchProfileAsync(mainKey, Kid, new SiloProfile("p-kid", "Kid", false, false), null);
		(await reading).Dispose();

		using (var _ = await sessions.SendAsync(kidKey, HttpMethod.Get, "/api/v2/catalog"))
		{
		}

		Assert.Equal(1, _silo.Refreshes);
		Assert.Equal("access-2", _silo.Of("/api/v2/catalog").Last().Bearer); // the rotated pair was not lost to the switch
	}

	[Fact]
	public async Task TheProfiles_AreTheAccountsRoute_WithNoProfileHeaders()
	{
		var sessions = Sessions();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var profiles = await sessions.ProfilesAsync(HomeCache.FileKey(Silo, Main));
		Assert.Equal(["Main", "Kid"], profiles.Select(x => x.Name));
		Assert.True(profiles[1].HasPin);
		Assert.Null(Assert.Single(_silo.Of("/api/v2/profiles")).Profile);
	}

	[Fact]
	public async Task APin_IsCheckedOnce_NeverReplayed_EvenAfterA401_AndALockSaysHowLong()
	{
		var sessions = Sessions();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		var key = HomeCache.FileKey(Silo, Main);

		var wrong = await sessions.CheckPinAsync(key, "p-kid", "0000");
		Assert.False(wrong.Valid);
		var right = await sessions.CheckPinAsync(key, "p-kid", "1234");
		Assert.Equal((true, "pin-proof"), (right.Valid, right.ProfileToken));
		Assert.Equal(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), right.ExpiresAt);
		Assert.DoesNotContain("pin-proof", right.ToString(), StringComparison.Ordinal);

		_silo.Live.Clear();
		await Assert.ThrowsAsync<SiloException>(() => sessions.CheckPinAsync(key, "p-kid", "1234"));
		Assert.Equal(3, _silo.Count("/api/v2/profiles/p-kid/verify-pin")); // the refused one went once, never again by itself
		Assert.Equal(0, _silo.Refreshes);

		_silo.Live.Add("access-1");
		_silo.PinLocked = true;
		var locked = await Assert.ThrowsAsync<SiloException>(() => sessions.CheckPinAsync(key, "p-kid", "1234"));
		Assert.Equal((SiloFailure.Busy, TimeSpan.FromSeconds(240)), (locked.Failure, locked.RetryAfter));
		Assert.Equal(4, _silo.Count("/api/v2/profiles/p-kid/verify-pin"));
	}

	[Fact]
	public async Task AnotherDevicesCode_IsApprovedWithTheAccountsSession_Once()
	{
		var sessions = Sessions();
		sessions.UseNative(Silo, Main, Kept(), "qa", remembered: false);
		await sessions.ApproveDeviceAsync(HomeCache.FileKey(Silo, Main), "ABCD-1234");
		var approve = Assert.Single(_silo.Of("/api/v2/auth/device/approve"));
		Assert.Null(approve.Profile); // the account decides
		Assert.Contains("ABCD-1234", approve.Body, StringComparison.Ordinal);
	}

	// ---- a start: the saved entry resumed

	[Fact]
	public async Task AStart_ResumesTheSavedSession_RefreshingWhenDue_TheRotatedPairSavedAtOnce_AndNamesTheAccount()
	{
		var sessions = Sessions();
		var (server, user) = Saved(sessions, Kept() with { AccountId = null }); // kept by 1.10: no account id
		_now = _now.AddSeconds(900);

		var resumed = await sessions.ResumeAsync(server, user);

		Assert.Equal(("acct-1", "qa"), (resumed.Account.Id, resumed.Account.Username));
		Assert.Equal("acct-1", resumed.Session.AccountId);
		Assert.Equal("access-2", resumed.Session.AccessToken);
		Assert.Equal("refresh-2", sessions.ReadSaved(user)!.RefreshToken); // saved before anything else could fail
		Assert.Equal(1, _silo.Refreshes);
		Assert.Equal("access-2", Assert.Single(_silo.Of("/api/v2/account/me")).Bearer);
	}

	[Fact]
	public async Task AStart_WhoseAccountRead401s_IsRefreshedAndAskedOnceMore()
	{
		var sessions = Sessions();
		var (server, user) = Saved(sessions, Kept());
		_silo.Live.Clear();
		_silo.Live.Add("unused");

		var resumed = await sessions.ResumeAsync(server, user);
		Assert.Equal("access-2", resumed.Session.AccessToken);
		Assert.Equal(2, _silo.Count("/api/v2/account/me"));
	}

	[Fact]
	public async Task AStart_WhoseRefreshIsRefused_EndsAndForgetsTheSession()
	{
		var sessions = Sessions();
		var (server, user) = Saved(sessions, Kept());
		_now = _now.AddSeconds(900);
		_silo.RefreshStatus = HttpStatusCode.Unauthorized;

		var ended = await Assert.ThrowsAsync<SiloException>(() => sessions.ResumeAsync(server, user));
		Assert.Equal((SiloFailure.Refused, "no_session"), (ended.Failure, ended.Code));
		Assert.Empty(user.Silo);
		Assert.False(SavedSignIns.CanSignIn(user)); // nothing left to sign in with: Silo's sign-in is asked for
		Assert.Equal(0, _silo.Count("/api/v2/account/me"));
	}

	[Fact]
	public async Task AStart_WithNothingKept_IsNoSession_AndAsksNothing()
	{
		var sessions = Sessions();
		var user = new SavedUser { Username = "qa", Kind = ServerSessionKind.Silo };
		var ended = await Assert.ThrowsAsync<SiloException>(() => sessions.ResumeAsync(new SavedServer { SiloUrl = Silo }, user));
		Assert.Equal("no_session", ended.Code);
		Assert.Empty(_silo.Requests);
	}

	// ---- the saved entry

	[Fact]
	public void TheSavedEntry_IsSilosKind_ProtectedNeverPlain_AndCanSignInOnlyWithItsSession()
	{
		var sessions = Sessions();
		var entry = sessions.SavedNative(" qa ", Kept());
		Assert.Equal(("qa", ServerSessionKind.Silo), (entry.Username, entry.Kind));
		Assert.DoesNotContain("access-1", Encoding.UTF8.GetString(entry.Silo), StringComparison.Ordinal);
		Assert.DoesNotContain("refresh-1", Encoding.UTF8.GetString(entry.Silo), StringComparison.Ordinal);
		Assert.True(SavedSignIns.CanSignIn(entry));
		Assert.Equal("acct-1", sessions.ReadSaved(entry)!.AccountId);

		entry.Silo = [];
		Assert.False(SavedSignIns.CanSignIn(entry)); // its empty password is no sign-in
		Assert.True(SavedSignIns.CanSignIn(new SavedUser { Username = "j", Password = [1] })); // a Jellyfin one as before
		Assert.True(SavedSignIns.CanSignIn(new SavedUser { Username = "j", Token = [1] }));
		Assert.False(SavedSignIns.CanSignIn(new SavedUser { Username = "j", Silo = [1] })); // B0's beside a Jellyfin one: its own password decides
	}

	[Fact]
	public void TheKeptSessionsText_NeverHasATokenOrAProof()
	{
		var kept = Kept() with { ProfileToken = "pin-proof" };
		var text = kept.ToString() + kept.ActingAs(new SiloProfile("p-kid", "Kid", true, false), "pin-proof");
		Assert.DoesNotContain("access-1", text, StringComparison.Ordinal);
		Assert.DoesNotContain("refresh-1", text, StringComparison.Ordinal);
		Assert.DoesNotContain("pin-proof", text, StringComparison.Ordinal);
		Assert.DoesNotContain("pin-proof", string.Join("\n", _log.Entries.Select(x => x.Message)), StringComparison.Ordinal);
	}

	// ---- the files: a 1.10 server's own address keys them

	[Fact]
	public void TheFiles_OfANativeSignIn_AreTheOnesKeptUnderTheServersOwnAddress()
	{
		var native = "http://files.test:8290";
		var layer = "http://files.test:8296/";
		var user = Guid.NewGuid();
		var before = HomeCache.FileKey(layer, user);
		Assert.NotEqual(before, HomeCache.FileKey(native, user));

		HomeCache.FilesUnder(native, layer);
		Assert.Equal(before, HomeCache.FileKey(native, user));
		Assert.Equal(before, HomeCache.FileKey(native + "/", user));
		Assert.Equal(before, HomeCache.FileKey(layer, user)); // the layer's own address is untouched
		Assert.NotEqual(before, HomeCache.FileKey(native, Guid.NewGuid()));

		HomeCache.FilesUnder(native, native); // a server added natively: its own address
		Assert.NotEqual(before, HomeCache.FileKey(native, user));
	}
}

/// <summary>Nixie 1.11 (silo, S1): a refused refresh of a native session ends the sign-in (every page offers Sign in again): <see cref="SignInState"/> is static.</summary>
[Collection(SignInStateCollection.Name)]
public sealed class SiloNativeSessionEndTests : IDisposable
{
	private readonly SiloNativeSessionTests _inner = new();

	public void Dispose()
	{
		_inner.Dispose();
		SignInState.SignedIn();
	}

	[Fact]
	public async Task ARefusedRefresh_EndsTheNativeSignIn_ForgetsItsSavedForm_AndThePagesAskForASignIn()
	{
		SignInState.SignedIn();
		var silo = new FakeNativeSilo { RefreshStatus = HttpStatusCode.Unauthorized };
		var settings = new Mock<ISettings>();
		var servers = new ObservableCollection<SavedServer>();
		settings.SetupGet(x => x.Servers).Returns(servers);
		using var messages = new Subject<IOutboundWebSocketMessage>();
		var folder = Path.Combine(Path.GetTempPath(), "nixie-silonative-end-" + Guid.NewGuid().ToString("N"));
		using var homeCache = new HomeCache(folder, messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var now = DateTimeOffset.UtcNow;
		var sessions = new SiloSessions(settings.Object, null, homeCache, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
			Now = () => now,
		};
		var kept = SiloKept.From("http://silo.test:8290", new SiloSession("access-1", "refresh-1", 1000) { AccountId = "acct-1" }, "p-main", null, null, now);
		var user = sessions.SavedNative("qa", kept);
		servers.Add(new SavedServer { Id = "srv", LocalUrl = "http://silo.test:8290", SiloUrl = "http://silo.test:8290", Users = [user] });
		var id = SiloIds.ProfileUser("acct-1", "p-main");
		sessions.UseNative("http://silo.test:8290", id, kept, "qa", remembered: true);
		var key = HomeCache.FileKey("http://silo.test:8290", id);
		now = now.AddSeconds(900);

		var ended = await Assert.ThrowsAsync<SiloException>(() => sessions.SendAsync(key, HttpMethod.Get, "/api/v2/catalog"));

		Assert.Equal("no_session", ended.Code);
		Assert.False(sessions.IsNative(key));
		Assert.Empty(user.Silo);
		Assert.True(SignInState.Ended);
		TestFolder.Delete(folder);
	}

	[Fact]
	public async Task ARefusedRefresh_OfASessionBesideAJellyfinSignIn_EndsOnlyThatSession()
	{
		SignInState.SignedIn();
		var silo = new FakeNativeSilo { RefreshStatus = HttpStatusCode.Unauthorized };
		using var messages = new Subject<IOutboundWebSocketMessage>();
		var folder = Path.Combine(Path.GetTempPath(), "nixie-silonative-end-" + Guid.NewGuid().ToString("N"));
		using var homeCache = new HomeCache(folder, messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var now = DateTimeOffset.UtcNow;
		var sessions = new SiloSessions(null, null, homeCache, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
			Now = () => now,
		};
		var user = Guid.NewGuid();
		await sessions.KeepAsync("http://silo.test:8296", user, SiloKept.From("http://silo.test:8290", new SiloSession("access-1", "refresh-1", 1000), "p-main", null, null, now), null, remember: false);
		now = now.AddSeconds(900);

		await Assert.ThrowsAsync<SiloException>(() => sessions.GetAsync(HomeCache.FileKey("http://silo.test:8296", user), "/api/v2/catalog"));
		Assert.False(SignInState.Ended); // B0's: the Jellyfin sign-in goes on
		TestFolder.Delete(folder);
	}
}
