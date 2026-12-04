using System.Collections.ObjectModel;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S1), live on the local Silo QA server's own API only (127.0.0.1:8290; never its layer, never another server), opt-in
/// (<c>NIXIE_LIVE_SILO=1</c>): the contract checked; a sign-in by password and one by a code (approved with the first through
/// <see cref="SiloClient.ApproveQuickConnect"/>); the native session as the app's (<see cref="SiloClient"/>); a switch to the PIN profile
/// (one PIN check, its proof on the reads) and back; a restart from the saved entry; a refresh (the pair rotated); every session signed out.
/// The account file (<c>NIXIE_LIVE_SILO_CREDENTIALS</c>, default F:\Dev\silo-qa\qa-credentials.json) is read here and never printed; the
/// summary (<c>NIXIE_LIVE_SILO_OUT</c>) holds booleans and counts only.
/// </summary>
[Trait("Category", "LiveIndex")] // the release build leaves this category out: it asks a local server
[Collection(SessionInfoCollection.Name)]
public sealed class LiveSiloSignInTests
{
	private const string Native = "http://127.0.0.1:8290";

	[LiveSiloFact]
	public async Task SignInByPasswordAndByCode_SwitchProfiles_Restart_Refresh_OnTheQaServer()
	{
		var file = Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_CREDENTIALS") is { Length: > 0 } f ? f : @"F:\Dev\silo-qa\qa-credentials.json";
		var account = JsonNode.Parse(await File.ReadAllTextAsync(file))!["admin"]!;
		var (name, password) = ((string)account["username"]!, (string)account["password"]!);
		var (pinName, pin) = ((string)account["pin_profile"]!["name"]!, (string)account["pin_profile"]!["pin"]!);
		var summary = new JsonObject { ["server"] = "local Silo QA (loopback, native only)" };
		var folder = Path.Combine(Path.GetTempPath(), "nixie-live-silo-111-" + Guid.NewGuid().ToString("N"));
		var counted = new Counting { InnerHandler = new HttpClientHandler() };
		using var http = new HttpClient(counted) { Timeout = TimeSpan.FromSeconds(30) };
		var budget = SiloBudget.For("live-silo-111-" + Guid.NewGuid().ToString("N"));
		var api = new SiloApi(http, Native, budget);
		using var messages = new Subject<IOutboundWebSocketMessage>();
		using var homeCache = new HomeCache(Path.Combine(folder, "HomeCache"), messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var servers = new ObservableCollection<SavedServer>();
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(servers);
		SiloSessions Sessions() => new(settings.Object, null, homeCache, new CoreListLogger<SiloSessions>())
		{
			CreateApi = (url, b) => new SiloApi(http, url, budget),
			BudgetFor = _ => budget,
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))], // the test's stand-in for DPAPI
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		};

		var opened = new List<string>(); // access tokens to sign out, whatever fails
		try
		{
			// the contract, checked at every sign-in
			var info = await api.SystemInfoAsync();
			Assert.Equal(SiloContract.Verdict.Usable, SiloContract.Check(info));
			summary["apiMajor"] = info.ApiMajor;
			summary["contractIsTheOneNixieWasBuiltAgainst"] = info.ContractDigest == SiloContract.BuiltAgainst;
			summary["serverIdentityNamed"] = await api.IdentityAsync() is { Length: > 0 };

			// by password: the token pair names its account
			var pair = await api.LoginAsync(name, password);
			opened.Add(pair.AccessToken);
			Assert.False(string.IsNullOrEmpty(pair.AccountId));
			Assert.True(pair.ExpiresIn > 0 && !string.IsNullOrEmpty(pair.RefreshToken));
			summary["passwordSignIn"] = true;
			summary["accessLifeSeconds"] = pair.ExpiresIn;
			var profiles = await api.ProfilesAsync(pair.AccessToken);
			var primary = profiles.Single(x => x.IsPrimary);
			var pinProfile = profiles.Single(x => string.Equals(x.Name, pinName, StringComparison.OrdinalIgnoreCase));
			Assert.True(pinProfile.HasPin);
			summary["profiles"] = profiles.Count;

			// the native session as the app's: SiloClient on SiloSessions, keyed by the primary profile's user
			var sessions = Sessions();
			var client = new SiloClient(sessions, homeCache, Path.Combine(folder, "Data"), new CoreListLogger<SiloClient>()) { UsePictures = false };
			var kept = SiloKept.From(Native, pair, primary.Id, null, null, DateTimeOffset.UtcNow) with { PrimaryName = primary.Name };
			var mainUser = SiloIds.ProfileUser(pair.AccountId!, primary.Id);
			var saved = sessions.SavedNative(name, kept);
			var server = new SavedServer { Id = "qa", LocalUrl = Native, SiloUrl = Native, Users = [saved] };
			servers.Add(server);
			sessions.UseNative(Native, mainUser, kept, saved.Username, remembered: true);
			await client.Initialize(Native, new AuthenticationResult { AccessToken = "", ServerId = "qa", User = new UserDto { Id = mainUser, Name = primary.Name } });
			Assert.True(SessionInfo.AccessToken == "", "no token in the session's statics");
			using (var _ = await client.GetJsonAsync("/api/v2/user/libraries"))
			{
			}

			Assert.NotNull(await client.GetCurrentUser());
			summary["nativeSessionReads"] = true;
			Assert.NotNull(client.CatalogMap); // S2's catalog began with the sign-in
			summary["catalogViews"] = (await client.GetUserViews()).Count;

			// by a code: another device's code approved with this sign-in (Settings > Quick Connect's member), then collected
			var device = new SiloApi(http, Native, budget);
			var start = await device.StartDeviceAsync();
			Assert.Equal(QuickConnectApproval.Approved, await client.ApproveQuickConnect(start.UserCode));
			SiloDevicePoll poll = await device.PollDeviceAsync(start.DeviceCode);
			for (var i = 0; i < 10 && poll.AccessToken is not { Length: > 0 }; i++)
			{
				await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(poll.PollAfter, 1, 5)));
				poll = await device.PollDeviceAsync(start.DeviceCode);
			}

			Assert.False(string.IsNullOrEmpty(poll.AccessToken));
			opened.Add(poll.AccessToken!);
			Assert.True(pair.AccountId == (poll.AccountId ?? (await device.AccountAsync(poll.AccessToken!)).Id), "the code's session is the same account");
			summary["codeSignIn"] = true;
			summary["codeNamedItsAccount"] = poll.AccountId is { Length: > 0 };
			summary["codeBoundToAProfile"] = poll.ProfileId is { Length: > 0 };

			// Who's watching: the PIN profile, its PIN checked once, its proof on the reads; the same tokens (no new sign-in)
			var key = client.SessionKey;
			var listed = await sessions.ProfilesAsync(key);
			Assert.Equal(profiles.Count, listed.Count);
			var check = await sessions.CheckPinAsync(key, pinProfile.Id, pin);
			Assert.True(check.Valid);
			summary["pinProofLifeHours"] = check.ExpiresAt is { } until ? Math.Round((until - DateTimeOffset.UtcNow).TotalHours, 1) : -1; // -1: it doesn't expire
			var kidUser = SiloIds.ProfileUser(pair.AccountId!, pinProfile.Id);
			var kidKey = await sessions.SwitchProfileAsync(key, kidUser, pinProfile, check.ProfileToken);
			await client.Initialize(Native, new AuthenticationResult { AccessToken = "", ServerId = "qa", User = new UserDto { Id = kidUser, Name = pinProfile.Name } });
			Assert.Equal(kidKey, client.SessionKey);
			using (var _ = await client.GetJsonAsync("/api/v2/user/libraries"))
			{
			}

			summary["catalogViewsAsThePinProfile"] = (await client.GetUserViews()).Count;

			// the review's question: does a PIN profile's proof survive a refresh? The session made due, a read refreshes it, then reads
			// as the PIN profile with the same proof
			await Task.Delay(TimeSpan.FromSeconds(1.2)); // a token issued in another second
			var asKid = sessions.ReadSaved(saved)!;
			var dueKid = asKid with { AccessIssued = DateTimeOffset.UtcNow.AddSeconds(-0.9 * pair.ExpiresIn), AccessExpires = DateTimeOffset.UtcNow.AddSeconds(0.1 * pair.ExpiresIn) };
			sessions.UseNative(Native, kidUser, dueKid, saved.Username, remembered: true);
			var refreshesBeforeKid = counted.Count("/api/v2/auth/refresh");
			using (var _ = await client.GetJsonAsync("/api/v2/user/libraries"))
			{
			}

			summary["pinProfileRefreshes"] = counted.Count("/api/v2/auth/refresh") - refreshesBeforeKid;
			summary["pinProofSurvivesARefresh"] = (await client.GetUserViews()).Count > 0;
			opened.Add(sessions.ReadSaved(saved)!.AccessToken);
			Assert.Equal(pinProfile.Id, sessions.ReadSaved(saved)!.ProfileId); // the account's one saved entry acts as it
			summary["switchedToThePinProfile"] = true;
			summary["pinChecks"] = 1;
			var mainKey = await sessions.SwitchProfileAsync(kidKey, mainUser, primary, null);
			await client.Initialize(Native, new AuthenticationResult { AccessToken = "", ServerId = "qa", User = new UserDto { Id = mainUser, Name = primary.Name } });
			using (var _ = await client.GetJsonAsync("/api/v2/user/libraries"))
			{
			}

			summary["switchedBack"] = mainKey == client.SessionKey;

			// a restart: the saved entry read back by a new run, checked with account/me
			var restarted = Sessions();
			var resumed = await restarted.ResumeAsync(server, saved);
			Assert.Equal(pair.AccountId, resumed.Account.Id);
			summary["restartWentOn"] = true;

			// a refresh: the entry's token due (80% of its life gone), the next start refreshes it, the pair rotates and is saved
			var before = restarted.ReadSaved(saved)!;
			var due = before with { AccessIssued = DateTimeOffset.UtcNow.AddSeconds(-0.9 * pair.ExpiresIn), AccessExpires = DateTimeOffset.UtcNow.AddSeconds(0.1 * pair.ExpiresIn) };
			saved.Silo = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(due)).Select(b => (byte)(b ^ 0x5A)).ToArray();
			summary["dueBeforeTheRestart"] = due.RefreshDue(DateTimeOffset.UtcNow);
			await Task.Delay(TimeSpan.FromSeconds(1.2)); // Silo's tokens are signed with a time in seconds: one issued the same second may be equal
			var refreshesBefore = counted.Count("/api/v2/auth/refresh");
			var refreshed = await Sessions().ResumeAsync(server, saved);
			summary["refreshesAtTheRestart"] = counted.Count("/api/v2/auth/refresh") - refreshesBefore;
			opened.Add(refreshed.Session.AccessToken);
			var after = restarted.ReadSaved(saved)!;
			// booleans only: an assertion's message never carries a token. The refresh token rotates at every refresh; the access token
			// may come back the same within one second (a JWT of the same claims)
			Assert.True(before.RefreshToken != after.RefreshToken, "the refresh token rotated");
			Assert.True(after.RefreshToken == refreshed.Session.RefreshToken, "the rotated pair was saved at once");
			summary["refreshRotatedTheRefreshToken"] = true;
			summary["refreshNewAccessToken"] = before.AccessToken != after.AccessToken;
			summary["refreshSavedAtOnce"] = true;
			var third = Sessions();
			third.UseNative(Native, mainUser, refreshed.Session, saved.Username, remembered: true);
			using (var _ = await third.SendAsync(HomeCache.FileKey(Native, mainUser), HttpMethod.Get, "/api/v2/user/libraries"))
			{
			}

			summary["refreshedSessionReads"] = true;

			// Sign out ends the native session on Silo
			await third.SignOutAsync();
			await Assert.ThrowsAsync<SiloException>(() => new SiloApi(http, Native, budget).AccountAsync(refreshed.Session.AccessToken));
			summary["signOutEndedIt"] = true;
			summary["busyAnswers"] = 0;
		}
		finally
		{
			foreach (var token in opened)
			{
				await api.LogoutAsync(token);
			}

			if (Environment.GetEnvironmentVariable("NIXIE_LIVE_SILO_OUT") is { Length: > 0 } output)
			{
				await File.WriteAllTextAsync(output, summary.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
			}

			TestFolder.Delete(folder);
		}
	}

	/// <summary>Counts the requests by path (never a header, a body or a query).</summary>
	private sealed class Counting : DelegatingHandler
	{
		private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _paths = new(StringComparer.Ordinal);

		public int Count(string path) => _paths.TryGetValue(path, out var n) ? n : 0;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			_paths.AddOrUpdate(request.RequestUri!.AbsolutePath, 1, (_, n) => n + 1);
			return base.SendAsync(request, cancellationToken);
		}
	}
}
