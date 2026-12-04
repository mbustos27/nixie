using System.Collections.ObjectModel;
using System.Net;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.10 (silo, B0): "Sign in to Silo too" signs in natively beside a Jellyfin sign-in made another way (no handoff), and Sign out ends
/// both. Nixie 1.11 (silo, S1): Add server at Silo's address hands its native session to the sign-in, as the app's session (no handoff to
/// the layer); "Remember me" keeps it.
/// </summary>
public sealed class SiloKeptSessionTests
{
	private const string Silo = "http://silo.test:8290";
	private const string Jellyfin = "http://silo.test:8296";

	static SiloKeptSessionTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private sealed class FakeSilo : HttpMessageHandler
	{
		private readonly Lock _lock = new();
		public readonly List<(string Path, string? Bearer, string Body)> Requests = [];
		public string ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true}]}""";
		public string AccountName = "qa"; // account/me's username (B2's review)
		public string? PollProfile; // the profile a device code was approved for (B2's review)
		public string? HandoffProfile; // X-Profile-Id of the Quick Connect approval (2a's handoff)

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			var path = request.RequestUri!.AbsolutePath;
			lock (_lock)
			{
				Requests.Add((path, request.Headers.Authorization?.Parameter, body));
				if (path == "/api/v2/auth/device/approve-handoff" && request.Headers.TryGetValues("X-Profile-Id", out var profile))
				{
					HandoffProfile = profile.Single();
				}
			}

			static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
			return path switch
			{
				"/api/v2/system/info" => Json("""{"server_version":"1.0.0","api_major":2}"""),
				"/api/v2/auth/login" => Json("""{"access_token":"native-a","refresh_token":"native-r","expires_in":28800,"user":{"id":"u","username":"u"}}"""),
				"/api/v2/profiles" => Json(ProfilesJson),
				"/api/v2/profiles/p2/verify-pin" => Json("""{"valid":true,"profile_token":"pin-proof"}"""),
				"/api/v2/compat/connect-info" => Json($$$"""{"jellyfin":{"enabled":true,"public_url":"{{{Jellyfin}}}"},"account":{"password_login_available":false}}"""),
				"/api/v2/account/me" => Json($$"""{"id":"u","username":"{{AccountName}}"}"""),
				"/api/v2/auth/device/start" => Json("""{"device_code":"dc","user_code":"4821-7730","verification_uri":"http://silo.test:8290/activate","expires_in":900,"interval":1}"""),
				"/api/v2/auth/device/poll" => Json($$$"""{"status":"approved","profile_id":"{{{PollProfile}}}","tokens":{"access_token":"native-a","refresh_token":"native-r","expires_in":28800}}"""),
				"/api/v2/auth/device/approve-handoff" => Json("""{"status":"approved"}"""),
				"/api/v2/auth/logout" => new HttpResponseMessage(HttpStatusCode.NoContent),
				_ => new HttpResponseMessage(HttpStatusCode.NotFound),
			};
		}

		public bool Called(string path)
		{
			lock (_lock)
			{
				return Requests.Any(x => x.Path == path);
			}
		}
	}

	private sealed class Run
	{
		public FakeSilo Server { get; } = new();
		public Mock<IJellyfinAuthenticationService> Auth { get; } = new();
		public List<SiloKept> Kept { get; } = [];
		public List<bool> Remembered { get; } = [];
		public SiloSignInViewModel Vm { get; }

		public Run(bool keep = true)
		{
			// 1.11 (S1): Add server's native session becomes the app's session (the auth service's), kept with "Remember me"
			Auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>()))
				.Returns((SavedServer _, SiloKept kept, string _, bool remember) =>
				{
					Kept.Add(kept);
					Remembered.Add(remember);
					return Task.FromResult<string?>(null);
				});
			Vm = new SiloSignInViewModel(Auth.Object)
			{
				CreateApi = address => new SiloApi(new HttpClient(Server), address),
				BuildServer = (url, id, _) => new SavedServer { Id = id ?? "", PublicUrl = url },
				CommitServer = (_, _) => { },
				Now = () => DateTimeOffset.Parse("2026-12-01T12:00:00Z"),
				Delay = (_, _) => Task.CompletedTask,
			};
			_ = keep;
		}

		public async Task Password()
		{
			Vm.Username = "qa";
			Vm.Password = "pw-secret";
			await Vm.SignInCommand.ExecuteAsync(null);
		}
	}

	[Fact]
	public async Task AddServer_TheNativeSessionIsTheSignIns_NotSignedOut_WithItsRefreshTokenAndProfile()
	{
		var run = new Run();
		run.Vm.Begin(Silo);

		await run.Password();

		var kept = Assert.Single(run.Kept);
		Assert.Equal(("native-a", "native-r", "p1", Silo), (kept.AccessToken, kept.RefreshToken, kept.ProfileId, kept.SiloUrl));
		Assert.Equal(DateTimeOffset.Parse("2026-12-01T12:00:00Z").AddSeconds(28800), kept.AccessExpires);
		Assert.Equal(DateTimeOffset.Parse("2026-12-01T12:00:00Z"), kept.AccessIssued); // for the refresh at 80% of its life
		Assert.False(run.Server.Called("/api/v2/auth/logout"));
		Assert.False(run.Server.Called("/api/v2/auth/device/approve-handoff")); // no handoff
		Assert.False(run.Server.Called("/api/v2/compat/connect-info")); // nothing whose only use is the layer
		Assert.False(run.Vm.IsOpen);
	}

	// the first silo-native harness run: the Jellyfin sign-in opens the shell, which leaves the server page, and the leave signed the
	// native session out before the sign-in could keep it
	[Fact]
	public async Task TheSignInThatOpensTheShell_LeavesThePage_AndStillKeepsTheNativeSession()
	{
		var run = new Run();
		run.Auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>()))
			.Returns(async (SavedServer _, SiloKept kept, string _, bool _) =>
			{
				run.Kept.Add(kept);
				await run.Vm.LeaveAsync(); // the shell opens: the page is left (OnNavigatedFrom, Unloaded)
				return (string?)null;
			});
		run.Vm.Begin(Silo);

		await run.Password();
		await run.Vm.LeaveAsync(); // Unloaded, later

		var kept = Assert.Single(run.Kept);
		Assert.Equal("native-a", kept.AccessToken);
		Assert.False(run.Server.Called("/api/v2/auth/logout"));
		Assert.False(run.Vm.IsOpen);
	}

	[Fact]
	public async Task LeavingThePage_WhileNoSignInOpensTheShell_StillEndsTheNativeSession()
	{
		var run = new Run();
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p2","name":"Kid","has_pin":true,"is_primary":false}]}""";
		run.Vm.Begin(Silo);
		await run.Password(); // at the profile choice

		await run.Vm.LeaveAsync();

		Assert.Empty(run.Kept);
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
	}

	[Fact]
	public async Task RememberMe_KeepsTheSignIn_AndUnticked_ItIsNotKept()
	{
		var run = new Run();
		run.Vm.Begin(Silo);
		run.Vm.RememberMe = true;

		await run.Password();

		Assert.Equal([true], run.Remembered); // the native session kept with it

		var off = new Run();
		off.Vm.Begin(Silo);
		await off.Password();
		Assert.Equal([false], off.Remembered); // the review's Minor 3: off, the native session is for the run only (nothing written)
		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>(), It.IsAny<bool>()), Times.Never);
	}

	[Fact]
	public async Task SignInToSiloToo_SignsInNatively_KeepsTheSession_AndTouchesNothingOfTheJellyfinSignIn()
	{
		var run = new Run(keep: false);
		var kept = new List<SiloKept>();
		run.Vm.BeginAlongside(Silo, "qa", session =>
		{
			kept.Add(session);
			return Task.CompletedTask;
		});
		Assert.False(run.Vm.ShowRemember); // the Jellyfin sign-in decided it already

		await run.Password();

		Assert.Single(kept);
		Assert.False(run.Vm.IsOpen);
		Assert.False(run.Server.Called("/api/v2/auth/device/approve-handoff"));
		Assert.False(run.Server.Called("/api/v2/auth/logout"));
		run.Auth.VerifyNoOtherCalls(); // no Jellyfin sign-in, no Quick Connect
	}

	[Fact]
	public async Task SignInToSiloToo_WithAPinProfile_AsksWhichAndItsPin_AndKeepsTheProfilesProof()
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p2","name":"Kid","has_pin":true,"is_primary":false}]}""";
		SiloKept? kept = null;
		run.Vm.BeginAlongside(Silo, "qa#Kid", session =>
		{
			kept = session;
			return Task.CompletedTask;
		});
		await run.Password();
		Assert.True(run.Vm.ChoosingProfile);

		// B2's review: the Jellyfin user's own profile, preselected and the only one offered (its PIN asked)
		Assert.Equal(["p2"], run.Vm.Profiles.Select(x => x.Id));
		Assert.Equal("p2", run.Vm.SelectedProfile?.Id);
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		Assert.Equal(("p2", "pin-proof", "Kid"), (kept!.ProfileId, kept.ProfileToken, kept.ProfileName));
		Assert.False(run.Vm.IsOpen);
	}

	[Fact]
	public async Task SignInToSiloToo_ThatCantBeKept_EndsTheSession_AndSaysSo()
	{
		var run = new Run(keep: false);
		run.Vm.BeginAlongside(Silo, "qa", _ => throw new IOException("settings file locked"));

		await run.Password();

		Assert.True(run.Vm.IsOpen);
		Assert.Equal(SiloSignInViewModel.KeepFailed, run.Vm.ErrorMessage);
		Assert.True(run.Server.Called("/api/v2/auth/logout")); // a session nothing keeps is never left signed in
	}

	// the review's Minor 9: "Sign in to Silo too" at another Silo (its connect-info names another Jellyfin address) keeps nothing
	[Fact]
	public async Task SignInToSiloToo_AtAnotherServersSilo_IsRefused_InPlainWords_AndNothingIsKept()
	{
		var run = new Run(keep: false);
		var kept = 0;
		run.Vm.BeginAlongside(Silo, "qa", _ =>
		{
			kept++;
			return Task.CompletedTask;
		}, info => info.PublicUrl == "http://not-this.test:8096");

		await run.Password();

		Assert.Equal(0, kept);
		Assert.Equal(SiloSignInViewModel.NotThisServer, run.Vm.ErrorMessage);
		Assert.DoesNotContain("your server", run.Vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
		Assert.True(run.Server.Called("/api/v2/compat/connect-info"));
		Assert.True(run.Server.Called("/api/v2/auth/logout")); // the session nothing keeps is ended
	}

	// the review's Minor 8: a leave (Unloaded, Escape) while the keep is under way can't sign the session out from under it
	[Fact]
	public async Task ALeaveWhileTheKeepIsUnderWay_DoesntSignTheKeptSessionOut()
	{
		var run = new Run(keep: false);
		var release = new TaskCompletionSource();
		run.Vm.BeginAlongside(Silo, "qa", async _ => await release.Task);

		var signingIn = run.Password();
		await run.Vm.LeaveAsync(); // Escape, while the settings are being written
		release.SetResult();
		await signingIn;

		Assert.False(run.Server.Called("/api/v2/auth/logout"));
	}

	[Fact]
	public async Task Cancel_WhileSigningInToSiloToo_LeavesNoNativeSession()
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p2","name":"Kid","has_pin":true,"is_primary":false}]}""";
		var kept = 0;
		run.Vm.BeginAlongside(Silo, "qa#Kid", _ =>
		{
			kept++;
			return Task.CompletedTask;
		});
		await run.Password(); // waits at the profile choice (Kid's PIN)

		await run.Vm.LeaveAsync();

		Assert.Equal(0, kept);
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
		Assert.False(run.Vm.IsOpen);
	}

	// ---- B2's review of B0: "Sign in to Silo too" keeps a native session only for the Jellyfin user's own account and profile

	private const string MainAndKid = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p2","name":"Kid","has_pin":false,"is_primary":false}]}""";

	// signed in at the layer as "qa#Kid": the primary profile was preselected, and Continue kept the household's primary session for Kid
	[Fact]
	public async Task SignInToSiloToo_AsNameHashKid_KeepsKidsSession_NeverThePrimarys()
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = MainAndKid;
		var kept = new List<SiloKept>();
		run.Vm.BeginAlongside(Silo, "qa#Kid", session =>
		{
			kept.Add(session);
			return Task.CompletedTask;
		});

		await run.Password();
		if (run.Vm.ChoosingProfile)
		{
			await run.Vm.ContinueCommand.ExecuteAsync(null); // Continue on what is preselected, as a person would
		}

		Assert.Equal(("p2", "Kid"), (Assert.Single(kept).ProfileId, kept[0].ProfileName));
		Assert.False(run.Vm.IsOpen);
	}

	[Theory]
	[InlineData("qa", "p1")] // the bare account name: the profile named like the account, else the primary one
	[InlineData("QA#kid", "p2")] // the layer keeps the case typed
	public async Task SignInToSiloToo_TakesTheJellyfinUsersProfile_WithNoQuestion(string jellyfinUser, string profile)
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = MainAndKid;
		SiloKept? kept = null;
		run.Vm.BeginAlongside(Silo, jellyfinUser, session =>
		{
			kept = session;
			return Task.CompletedTask;
		});

		await run.Password();

		Assert.Equal(profile, kept?.ProfileId);
	}

	[Theory]
	[InlineData("qa#Teen", "qa")] // no such profile on the account
	[InlineData("alice#Kid", "qa")] // another account, though it has a profile of that name
	[InlineData("qa#Kid", "qa#Main")] // another profile typed after the # in the Silo sign-in
	public async Task SignInToSiloToo_AsAnotherAccountOrProfile_IsRefused_InPlainWords_AndNothingIsKept(string jellyfinUser, string typed)
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = MainAndKid;
		var kept = 0;
		run.Vm.BeginAlongside(Silo, jellyfinUser, _ =>
		{
			kept++;
			return Task.CompletedTask;
		});
		run.Vm.Username = typed;
		run.Vm.Password = "pw-secret";

		await run.Vm.SignInCommand.ExecuteAsync(null);

		Assert.Equal(0, kept);
		Assert.Equal(SiloSignInViewModel.NotThisProfile(jellyfinUser), run.Vm.ErrorMessage);
		Assert.Contains($"Sign in to Silo as {jellyfinUser}.", run.Vm.ErrorMessage, StringComparison.Ordinal);
		Assert.DoesNotContain("your ", run.Vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
		Assert.True(run.Server.Called("/api/v2/auth/logout")); // the session nothing keeps is ended
		Assert.True(run.Vm.IsOpen);
	}

	// a code entered on another device is approved for whichever profile was picked there: kept only when it is the Jellyfin user's
	[Theory]
	[InlineData("p1", false)]
	[InlineData("p2", true)]
	public async Task SignInToSiloToo_ByACode_IsKeptOnlyForTheJellyfinUsersProfile(string approvedFor, bool keeps)
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = MainAndKid;
		run.Server.PollProfile = approvedFor;
		var kept = 0;
		run.Vm.BeginAlongside(Silo, "qa#Kid", _ =>
		{
			kept++;
			return Task.CompletedTask;
		});

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		Assert.Equal(keeps ? 1 : 0, kept);
		Assert.Equal(keeps ? "" : SiloSignInViewModel.NotThisProfile("qa#Kid"), run.Vm.ErrorMessage);
		Assert.True(run.Server.Called("/api/v2/account/me"));
	}

	// 1.11 base (B2 on B0's rule): what B0 keeps, B2's recommendations accept as the same profile. A code approved for Kid set only the
	// id, so the session was kept with no name and B2's own copy of the rule took it for the primary's; "qa#Main" is the primary by name
	[Theory]
	[InlineData("qa#Kid", "p2", "Kid", null)] // by a code approved for Kid
	[InlineData("qa#Main", "p1", null, "Main")] // by a code approved for the primary, named after the #
	[InlineData("qa#Main", null, null, "Main")] // by the password, the primary named after the #
	[InlineData("qa", null, null, "Main")] // by the password, the bare account name
	public async Task WhatSignInToSiloTooKeeps_ActsAsTheJellyfinUser_ForTheRecommendations(string jellyfinUser, string? approvedFor, string? profileName, string? primaryName)
	{
		var run = new Run(keep: false);
		run.Server.ProfilesJson = MainAndKid;
		run.Server.PollProfile = approvedFor;
		SiloKept? kept = null;
		run.Vm.BeginAlongside(Silo, jellyfinUser, session =>
		{
			kept = session;
			return Task.CompletedTask;
		});

		if (approvedFor is null)
		{
			await run.Password();
		}
		else
		{
			await run.Vm.UseCodeCommand.ExecuteAsync(null);
		}

		Assert.NotNull(kept);
		Assert.Equal((profileName, primaryName), (kept.ProfileName, kept.PrimaryName));
		var sessions = new SiloSessions(null, null, null);
		var user = Guid.NewGuid();
		await sessions.KeepAsync("http://layer.test", user, kept, null, remember: false);
		Assert.True(sessions.ActsAs(HomeCache.FileKey("http://layer.test", user), jellyfinUser));
		Assert.False(sessions.ActsAs(HomeCache.FileKey("http://layer.test", user), jellyfinUser.StartsWith("qa#Kid", StringComparison.Ordinal) ? "qa#Main" : "qa#Kid"));
	}

	// 1.11 (S1): Add server's session acts as the profile chosen (no handoff: nothing approved on the layer)
	[Fact]
	public async Task AddServer_TheSessionActsAsTheProfileChosen()
	{
		var run = new Run();
		run.Server.ProfilesJson = MainAndKid;
		run.Vm.Begin(Silo);
		await run.Password();
		run.Vm.SelectedProfile = run.Vm.Profiles.Single(x => x.Id == "p2");

		await run.Vm.ContinueCommand.ExecuteAsync(null);

		Assert.Null(run.Server.HandoffProfile);
		Assert.Equal(("p2", "Kid"), (Assert.Single(run.Kept).ProfileId, run.Kept[0].ProfileName));
	}

	// ---- Sign out and Switch user (the title bar)

	private sealed class LayerSilo : HttpMessageHandler
	{
		public readonly List<string> LoggedOut = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (request.RequestUri!.AbsolutePath == "/api/v2/auth/logout")
			{
				LoggedOut.Add(request.Headers.Authorization?.Parameter ?? "");
			}

			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}
	}

	private static (TitleBarViewModel Bar, SiloSessions Silo, LayerSilo Server, SavedUser User) SignedIn(Guid userId)
	{
		var user = new SavedUser { Username = "alice", Password = [1] };
		var server = new SavedServer { Id = "srv", PublicUrl = Jellyfin, SiloUrl = Silo, Users = [user] };
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(new ObservableCollection<SavedServer> { server });
		var layer = new LayerSilo();
		var silo = new SiloSessions(settings.Object, null, null)
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(layer), url, budget),
			Protect = text => Encoding.UTF8.GetBytes(text),
			Unprotect = bytes => Encoding.UTF8.GetString(bytes),
		};
		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.Events).Returns(Observable.Never<BridgeEvent>());
		backend.Setup(x => x.PlaybackInterrupted).Returns(Observable.Never<MpvInterruptedPlayback>());
		var client = new Mock<IJellyfinClient>();
		client.Setup(x => x.Logout()).Returns(Task.CompletedTask);
		client.SetupGet(x => x.BaseUrl).Returns(Jellyfin);
		client.SetupGet(x => x.UserId).Returns(userId);
		var playback = new MpvPlaybackService(backend.Object, client.Object, NullLogger<MpvPlaybackService>.Instance);
		var bar = new TitleBarViewModel(Mock.Of<INavigationService>(), Mock.Of<INavigationService>(), Mock.Of<INavigationViewService>(), client.Object, playback, settings.Object, silo)
		{
			User = new UserDto { Name = "alice" },
			CurrentServer = server,
		};
		return (bar, silo, layer, user);
	}

	private static SiloKept Session(string access) => new() { SiloUrl = Silo, AccessToken = access, RefreshToken = "r", ProfileId = "p1" };

	[Fact]
	public async Task SignOut_EndsTheNativeSessionWithTheJellyfinOne()
	{
		var userId = Guid.NewGuid();
		var (bar, silo, server, user) = SignedIn(userId);
		await silo.KeepAsync(Jellyfin, userId, Session("n-1"), "alice", remember: true);
		Assert.NotEmpty(user.Silo);

		await bar.Logout();

		Assert.Equal(["n-1"], server.LoggedOut);
		Assert.False(silo.Has(HomeCache.FileKey(Jellyfin, userId)));
	}

	[Fact]
	public async Task SwitchUser_KeepsTheRememberedNativeSession_ForSwitchingBack()
	{
		var userId = Guid.NewGuid();
		var (bar, silo, server, user) = SignedIn(userId);
		await silo.KeepAsync(Jellyfin, userId, Session("n-1"), "alice", remember: true);

		await bar.SwitchUser();

		Assert.Empty(server.LoggedOut);
		Assert.NotEmpty(user.Silo);
		Assert.False(silo.Has(HomeCache.FileKey(Jellyfin, userId))); // not this run's any more, until alice signs in again
		silo.Restore(null, Jellyfin, userId, "alice");
		Assert.True(silo.Has(HomeCache.FileKey(Jellyfin, userId)));
	}
}
