using System.Collections.ObjectModel;
using System.Net;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.9.1 (silo, step 2a): a Silo server's own address signs in natively. Silo's answers are built from the contract (briefs/silo:
/// auth-api.md, device-login.md; the OpenAPI's schemas), with the QA server's behaviour checked live. Nixie 1.11 (silo, S1): the sign-in is
/// the app's session (<see cref="IJellyfinAuthenticationService.SignInToSilo"/>): the contract is checked first, and nothing is asked of
/// Silo's Jellyfin-compatible layer (2a's handoff and its address steps are gone).
/// </summary>
public sealed class Silo2aTests
{
	private const string Silo = "http://silo.test:8290";

	private const string Jellyfin = "http://silo.test:8296";

	static Silo2aTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	/// <summary>Silo's own API as the contract says it answers; every request is kept (path, token, profile headers, body).</summary>
	private sealed class FakeSilo : HttpMessageHandler
	{
		public readonly List<(string Method, string Path, string? Bearer, string? Profile, string? ProfileToken, string Body)> Requests = [];
		public int LoginStatus = 200;
		public string? RetryAfter;
		public string ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true}]}""";
		public bool JellyfinEnabled = true;
		public string PublicUrl = Jellyfin;
		public bool PasswordLoginAvailable;
		public bool PinValid = true;
		public bool PinLocked; // 1.11 (S1): five wrong PINs: 429 with Retry-After
		public bool PinBusy;   // 1.12.3: too busy to check a PIN: 503 with Retry-After
		public int UpgradeStatus; // 1.11 (S1): 410 or 426 client_upgrade_required on every route
		public string SystemInfo = """{"server_version":"1.0.0","api_major":2,"contract_digest":"x","links":{}}""";
		public int ApproveStatus = 200;
		public readonly Queue<string> Polls = new();
		public int Logins;
		public string LastToken = "";
		public int? PollBusy;
		public string? PollBusyRetryAfter;
		public string? LoginBody;        // a raw answer for login (malformed ones)
		public string? ProfilesRaw;      // a raw answer for profiles
		public string? ConnectInfoRaw;   // a raw answer for connect-info
		public Exception? LoginReadFails; // the body drops mid-answer

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			var path = request.RequestUri!.AbsolutePath;
			Requests.Add((request.Method.Method, path, request.Headers.Authorization?.Parameter,
				request.Headers.TryGetValues("X-Profile-Id", out var p) ? p.Single() : null,
				request.Headers.TryGetValues("X-Profile-Token", out var t) ? t.Single() : null, body));
			HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
			if (UpgradeStatus is 410 or 426)
			{
				return Json((HttpStatusCode)UpgradeStatus, """{"type":"https://siloserver.org/docs/api/v2/problems/client_upgrade_required","status":426}""");
			}

			return path switch
			{
				"/api/v2/system/info" => Json(HttpStatusCode.OK, SystemInfo),
				"/api/v2/system/identity" => Json(HttpStatusCode.OK, """{"server_id":"4ce4148b-0000-0000-0000-000000000111"}"""),
				"/api/v2/theme/branding" => Json(HttpStatusCode.OK, """{"server_name":"Den Silo","storage_available":true}"""),
				"/api/v2/account/me" => Json(HttpStatusCode.OK, """{"id":"acct-1","username":"qa"}"""),
				"/api/v2/auth/login" when LoginReadFails is not null => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ThrowingContent(LoginReadFails) },
				"/api/v2/auth/login" when LoginBody is not null => Json(HttpStatusCode.OK, LoginBody),
				"/api/v2/auth/login" when LoginStatus == 200 => Json(HttpStatusCode.OK, $$$"""{"access_token":"{{{LastToken = "native-token-" + ++Logins}}}","refresh_token":"r","expires_in":900,"user":{"id":"acct-1","username":"qa"}}"""),
				"/api/v2/auth/login" => Throttle((HttpStatusCode)LoginStatus),
				"/api/v2/auth/device/start" => Json(HttpStatusCode.Created, """{"device_code":"dc","user_code":"4821-7730","verification_uri":"http://silo.test:8290/activate","expires_in":900,"interval":1}"""),
				"/api/v2/auth/device/poll" when PollBusy is { } busy => Throttle((HttpStatusCode)busy, PollBusyRetryAfter),
				"/api/v2/auth/device/cancel" => Json(HttpStatusCode.OK, """{"status":"canceled"}"""),
				"/api/v2/auth/device/poll" => Json(HttpStatusCode.OK, Polls.Count > 0 ? Polls.Dequeue() : """{"status":"pending","poll_after":1}"""),
				"/api/v2/profiles" => Json(HttpStatusCode.OK, ProfilesRaw ?? ProfilesJson),
				"/api/v2/profiles/p2/verify-pin" when PinLocked => Throttle((HttpStatusCode)429, "240"),
				"/api/v2/profiles/p2/verify-pin" when PinBusy => Throttle(HttpStatusCode.ServiceUnavailable, "20"),
				"/api/v2/profiles/p2/verify-pin" => Json(HttpStatusCode.OK, PinValid ? """{"valid":true,"profile_token":"pt","expires_at":null}""" : """{"valid":false,"expires_at":null}"""),
				"/api/v2/compat/connect-info" when ConnectInfoRaw is not null => Json(HttpStatusCode.OK, ConnectInfoRaw),
				"/api/v2/compat/connect-info" => Json(HttpStatusCode.OK, $$$"""{"jellyfin":{"enabled":{{{JellyfinEnabled.ToString().ToLowerInvariant()}}},"pending_restart":false,"public_url":"{{{PublicUrl}}}","server_name":"Silo"},"account":{"password_login_available":{{{PasswordLoginAvailable.ToString().ToLowerInvariant()}}},"directory_login_available":false}}"""),
				"/api/v2/auth/device/approve-handoff" => Json((HttpStatusCode)ApproveStatus, """{"status":"approved"}"""),
				"/api/v2/auth/logout" => new HttpResponseMessage(HttpStatusCode.NoContent),
				_ => new HttpResponseMessage(HttpStatusCode.NotFound),
			};
		}

		private HttpResponseMessage Throttle(HttpStatusCode status, string? retryAfter = null)
		{
			var response = new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
			if ((retryAfter ?? RetryAfter) is { } after)
			{
				response.Headers.TryAddWithoutValidation("Retry-After", after);
			}

			return response;
		}

		public bool Called(string path) => Requests.Any(x => x.Path == path);
	}

	/// <summary>An answer whose body fails while it is read (the connection drops mid-answer).</summary>
	private sealed class ThrowingContent(Exception failure) : HttpContent
	{
		protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw failure;

		protected override bool TryComputeLength(out long length)
		{
			length = -1;
			return false;
		}

		protected override Task<Stream> CreateContentReadStreamAsync() => throw failure;

		protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) => throw failure;
	}

	private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger<SiloSignInViewModel>
	{
		public readonly List<string> Lines = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

		public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Lines.Add(formatter(state, exception));
	}

	private sealed class Run
	{
		public FakeSilo Server { get; } = new();
		public Mock<IJellyfinAuthenticationService> Auth { get; } = new();
		public List<(SavedServer Server, SiloKept Session, string SavedName, bool Remember)> SignedIn { get; } = []; // 1.11 (S1): what became the session
		public string? SignInError; // what the auth service answers (null: it worked)
		public SavedServer? Saved;
		public string? SavedSiloUrl;
		public SiloSignInViewModel Vm { get; }
		public List<TimeSpan> Waits { get; } = [];
		public List<string> Statuses { get; } = []; // every StatusText the page showed, in order
		public DateTimeOffset Clock = DateTimeOffset.UnixEpoch;
		public ListLogger Log { get; } = new();

		public Run(Action<Mock<IJellyfinAuthenticationService>>? setup = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
		{
			Auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>()))
				.Returns((SavedServer server, SiloKept session, string name, bool remember) =>
				{
					SignedIn.Add((server, session, name, remember));
					return Task.FromResult(SignInError);
				});
			setup?.Invoke(Auth);
			Vm = new SiloSignInViewModel(Auth.Object, Log)
			{
				CreateApi = address => new SiloApi(new HttpClient(Server), address),
				BuildServer = (url, id, name) => new SavedServer { Id = id ?? "", DisplayName = name, PublicUrl = url },
				CommitServer = (server, silo) =>
				{
					SavedSiloUrl = silo;
					Saved = server;
				},
				Now = () => Clock,
				Delay = delay ?? ((wait, _) =>
				{
					Waits.Add(wait);
					Clock += wait; // the wait passes, so a deadline can be reached
					return Task.CompletedTask;
				}),
			};
			Vm.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(SiloSignInViewModel.StatusText) && Vm.StatusText.Length > 0)
					Statuses.Add(Vm.StatusText);
			};
			Vm.Begin(Silo);
		}

		public async Task PasswordSignIn(string name = "qa", string password = "hunter2-secret")
		{
			Vm.Username = name;
			Vm.Password = password;
			await Vm.SignInCommand.ExecuteAsync(null);
		}
	}

	[Fact]
	public async Task Detect_IsSilosJson_NotAJellyfin404_NotAWebPage()
	{
		var server = new FakeSilo();
		Assert.Equal(new SiloSystemInfo("1.0.0", 2) { ContractDigest = "x" }, await new SiloApi(new HttpClient(server), Silo).DetectAsync());
		Assert.Null(await new SiloApi(new HttpClient(new Fixed(HttpStatusCode.NotFound, "text/plain", "")), Silo).DetectAsync());
		Assert.Null(await new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "text/html", "<html>Silo</html>")), Silo).DetectAsync());
		Assert.Null(await new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "application/json", """{"Version":"10.9"}""")), Silo).DetectAsync());
	}

	private sealed class Fixed(HttpStatusCode status, string type, string body) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, type) });
	}

	// the calls whose only use is Silo's Jellyfin layer: never made on the native path (the coordinator's rule; S8's counter's "handoff")
	private static readonly string[] Layer = ["/api/v2/compat/connect-info", "/api/v2/auth/device/approve-handoff"];

	[Fact]
	public async Task ByPassword_TheNativeSignIn_IsTheSession_NothingIsAskedOfTheLayer_AndTheTokensAreHandedOverNotEnded()
	{
		var run = new Run();

		await run.PasswordSignIn();

		var (server, session, name, remember) = Assert.Single(run.SignedIn);
		Assert.Equal((run.Server.LastToken, "r", "acct-1", "p1"), (session.AccessToken, session.RefreshToken, session.AccountId, session.ProfileId));
		Assert.Equal((Silo, (string?)null, "Main"), (session.SiloUrl, session.ProfileName, session.PrimaryName));
		Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(900), session.AccessExpires);
		Assert.Equal(("qa", false), (name, remember));
		Assert.Equal(("4ce4148b-0000-0000-0000-000000000111", "Den Silo", Silo), (server.Id, server.DisplayName, server.PublicUrl)); // the native identity, its name
		Assert.Same(server, run.Saved);
		Assert.Equal(Silo, run.SavedSiloUrl);
		Assert.DoesNotContain(run.Server.Requests, x => Layer.Contains(x.Path)); // 2a's handoff is gone
		Assert.False(run.Server.Called("/api/v2/auth/logout")); // the session is the sign-in's now
		Assert.False(run.Vm.IsOpen);
		Assert.False(run.Vm.HasError);
		// the contract first, then the sign-in; the password went to Silo's login once, and nowhere else
		Assert.Equal(["/api/v2/system/info", "/api/v2/auth/login"], run.Server.Requests.Take(2).Select(x => x.Path));
		Assert.Equal(["/api/v2/auth/login"], run.Server.Requests.Where(x => x.Body.Contains("hunter2-secret")).Select(x => x.Path));
		Assert.Equal("", run.Vm.Password);
		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
		run.Auth.Verify(x => x.GetQuickConnectCode(It.IsAny<SavedServer>()), Times.Never);
	}

	[Fact]
	public async Task ByDeviceCode_ShowsTheCodeAndLink_WaitsForApproval_ThenGoesOn_WithTheProfileItWasApprovedFor_Named()
	{
		var run = new Run();
		run.Server.Polls.Enqueue("""{"status":"pending","poll_after":1}""");
		run.Server.Polls.Enqueue("""{"status":"consumed","poll_after":1,"profile_id":"p1","profile_token":"","tokens":{"access_token":"dev-token","refresh_token":"r","expires_in":900,"user":{"id":"acct-1","username":"qa"}}}""");
		var shown = new List<(string Code, string Link, string Spoken)>();
		run.Vm.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(SiloSignInViewModel.UserCode) && run.Vm.ShowCode)
			{
				shown.Add((run.Vm.UserCode, run.Vm.VerificationUri, run.Vm.SpokenCode));
			}
		};

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		Assert.Equal("4821 7730", shown[0].Code);
		Assert.Equal("4 8 2 1 7 7 3 0", shown[0].Spoken);
		Assert.Equal(2, run.Server.Requests.Count(x => x.Path == "/api/v2/auth/device/poll"));
		var (_, session, name, _) = Assert.Single(run.SignedIn);
		Assert.Equal(("dev-token", "acct-1", "p1", "Main"), (session.AccessToken, session.AccountId, session.ProfileId, session.PrimaryName));
		Assert.Equal("qa", name);
		Assert.False(run.Vm.IsOpen);
		Assert.Equal("", run.Vm.UserCode);
		Assert.False(run.Server.Called("/api/v2/auth/logout"));
		Assert.DoesNotContain(run.Server.Requests, x => Layer.Contains(x.Path));
	}

	// the base merge's find: a code approved for a profile named only its id, so the sign-in was saved as the primary's
	[Fact]
	public async Task ByDeviceCode_ApprovedForAnotherProfile_SavesThatProfilesName()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		run.Server.Polls.Enqueue("""{"status":"approved","poll_after":1,"profile_id":"p2","profile_token":"pt","tokens":{"access_token":"dev-token","refresh_token":"r","expires_in":900,"user":{"id":"acct-1","username":"qa"}}}""");

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		var (_, session, name, _) = Assert.Single(run.SignedIn);
		Assert.Equal(("p2", "locked", "pt", (string?)null), (session.ProfileId, session.ProfileName, session.ProfileToken, session.PrimaryName));
		Assert.Equal("qa#locked", name); // as the layer named that profile's user: a 1.10 entry of it is replaced, its files found
		Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/profiles");
	}

	[Theory]
	[InlineData("denied", SiloSignInViewModel.CodeDenied)]
	[InlineData("expired", SiloSignInViewModel.CodeExpired)]
	public async Task ADeviceCodeDeclinedOrExpired_SaysSo_AndTheFormIsBack(string status, string words)
	{
		var run = new Run();
		run.Server.Polls.Enqueue($$"""{"status":"{{status}}","poll_after":1}""");

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		Assert.Equal(words, run.Vm.ErrorMessage);
		Assert.True(run.Vm.ShowForm);
		Assert.Equal("", run.Vm.UserCode);
		Assert.True(run.Vm.IsOpen);
		Assert.Empty(run.SignedIn);
	}

	[Theory]
	[InlineData(426)]
	[InlineData(410)]
	public async Task AServerThatWantsANewerNixie_SaysUpdateNixie_AndNoPasswordIsSent(int status)
	{
		var run = new Run();
		run.Server.UpgradeStatus = status;
		using var signal = SiloUpgrade.ForTests();

		await run.PasswordSignIn();

		Assert.True(SiloUpgrade.Raised); // S2's signal, raised from the sign-in too
		Assert.Equal(SiloContract.UpdateNixie, run.Vm.ErrorMessage);
		Assert.Equal(["/api/v2/system/info"], run.Server.Requests.Select(x => x.Path));
		Assert.True(run.Vm.ShowForm);
		Assert.Empty(run.SignedIn);

		var code = new Run();
		code.Server.UpgradeStatus = status;
		await code.Vm.UseCodeCommand.ExecuteAsync(null);
		Assert.Equal(SiloContract.UpdateNixie, code.Vm.ErrorMessage);
		Assert.False(code.Server.Called("/api/v2/auth/device/start"));
	}

	[Theory]
	[InlineData(3, SiloContract.UpdateNixie)]
	[InlineData(1, SiloContract.ServerTooOld)]
	public async Task OnlyApiMajor2_IsSignedInTo(int major, string words)
	{
		var run = new Run();
		run.Server.SystemInfo = $$$"""{"server_version":"x","api_major":{{{major}}},"contract_digest":"x","links":{}}""";

		await run.PasswordSignIn();

		Assert.Equal(words, run.Vm.ErrorMessage);
		Assert.False(run.Server.Called("/api/v2/auth/login"));
	}

	[Fact]
	public async Task AContractThatDiffers_IsLogged_AndTheSignInGoesOn()
	{
		var run = new Run();
		run.Server.SystemInfo = """{"server_version":"newer","api_major":2,"contract_digest":"0000","links":{}}""";

		await run.PasswordSignIn();

		Assert.Single(run.SignedIn);
		Assert.Contains(run.Log.Lines, line => line.Contains("contract differs", StringComparison.Ordinal));
	}

	[Fact]
	public async Task AWrongPassword_IsSaidPlainly_NothingElseIsAsked_AndTheFormStays()
	{
		var run = new Run();
		run.Server.LoginStatus = 401;

		await run.PasswordSignIn();

		Assert.Equal(SiloSignInViewModel.WrongPassword, run.Vm.ErrorMessage);
		Assert.True(run.Vm.ShowForm);
		Assert.Equal("hunter2-secret", run.Vm.Password); // the box still holds it, so Sign in works again
		Assert.True(run.Vm.SignInCommand.CanExecute(null));
		Assert.Equal(["/api/v2/system/info", "/api/v2/auth/login"], run.Server.Requests.Select(x => x.Path));
	}

	[Fact]
	public async Task ALockedName_SaysHowLong_FromRetryAfter()
	{
		var run = new Run();
		run.Server.LoginStatus = 429;
		run.Server.RetryAfter = "900";

		await run.PasswordSignIn();

		Assert.Equal("Too many sign-in attempts just now. Try again in about 15 minutes.", run.Vm.ErrorMessage);
		Assert.True(run.Vm.ShowForm);
	}

	[Fact]
	public async Task APinProfile_AsksWhichProfile_ThenItsPin_AWrongPinIsSaid_TheRightOneSignsInWithItsProof()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;

		await run.PasswordSignIn();

		Assert.True(run.Vm.ChoosingProfile);
		Assert.Equal(["Main", "locked"], run.Vm.Profiles.Select(x => x.Name));
		Assert.False(run.Vm.ShowPin); // the primary one has none

		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		Assert.True(run.Vm.ShowPin);
		run.Server.PinValid = false;
		run.Vm.Pin = "0000";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		Assert.Equal(SiloSignInViewModel.WrongPin, run.Vm.ErrorMessage);
		Assert.True(run.Vm.ChoosingProfile);
		Assert.Empty(run.SignedIn);
		Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/profiles/p2/verify-pin"); // never retried by itself

		run.Server.PinValid = true;
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		var (_, session, name, _) = Assert.Single(run.SignedIn);
		Assert.Equal(("p2", "pt", "locked"), (session.ProfileId, session.ProfileToken, session.ProfileName));
		Assert.Equal("qa#locked", name);
		Assert.False(run.Vm.IsOpen);
	}

	[Fact]
	public async Task FiveWrongPins_LockTheProfile_TheWordsSayHowLong_AndTheCheckIsNeverRetried()
	{
		var run = new Run();
		var budget = SiloBudget.Fresh(); // one budget for the panel's requests, as the app has it
		run.Vm.CreateApi = address => new SiloApi(new HttpClient(run.Server), address, budget);
		run.Server.ProfilesJson = TwoProfiles;
		await run.PasswordSignIn();
		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		run.Server.PinLocked = true;
		run.Vm.Pin = "1234";

		await run.Vm.ContinueCommand.ExecuteAsync(null);

		Assert.Equal(SiloSignInViewModel.PinLocked(TimeSpan.FromSeconds(240)), run.Vm.ErrorMessage);
		Assert.Contains("about 4 minutes", run.Vm.ErrorMessage, StringComparison.Ordinal);
		Assert.True(run.Vm.ChoosingProfile); // the choice stays: another profile can be picked
		Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/profiles/p2/verify-pin");
		Assert.False(run.Server.Called("/api/v2/auth/logout"));

		// the review's Major 3: the lockout is that profile's alone: another one signs in at once (it sat at "Opening Silo…" for 4 minutes)
		run.Vm.SelectedProfile = run.Vm.Profiles[0];
		await run.Vm.ContinueCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal("p1", Assert.Single(run.SignedIn).Session.ProfileId);
	}

	/// <summary>
	/// 1.12.3 (QOL pass 2, item 4), the sign-in page's way to a PIN profile (Who's watching is the other): no PIN typed says to
	/// type it and sends nothing (it said "That PIN isn't right"); Silo too busy to check (503) is not a lockout; a wrong PIN
	/// names the lockout that comes next; the profile stays chosen each time, and the right PIN then signs in.
	/// </summary>
	[Fact]
	public async Task APinProfile_NoPinTyped_ABusySilo_AndAWrongPin_EachSayWhyAndWhatToTry()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		await run.PasswordSignIn();
		run.Vm.SelectedProfile = run.Vm.Profiles[1];

		run.Vm.Pin = "";
		await run.Vm.ContinueCommand.ExecuteAsync(null);
		Assert.Equal("Enter this profile's PIN.", run.Vm.ErrorMessage);
		Assert.DoesNotContain(run.Server.Requests, x => x.Path == "/api/v2/profiles/p2/verify-pin");
		Assert.True(run.Vm.ChoosingProfile);

		run.Server.PinBusy = true;
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);
		Assert.Equal("Silo was too busy to check the PIN just now. Try again in about 20 seconds.", run.Vm.ErrorMessage);
		Assert.True(run.Vm.ChoosingProfile);
		Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/profiles/p2/verify-pin"); // never retried by itself

		run.Server.PinBusy = false;
		run.Server.PinValid = false;
		run.Vm.Pin = "0000";
		await run.Vm.ContinueCommand.ExecuteAsync(null);
		Assert.Equal("That PIN isn't right. Check it and try again, or pick another profile. Five wrong PINs within five minutes lock this profile for five minutes.", run.Vm.ErrorMessage);

		run.Server.PinValid = true;
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);
		Assert.Equal("p2", Assert.Single(run.SignedIn).Session.ProfileId);
	}

	// 1.9.1 leftovers (a live finding): "qa-admin#second" typed as the name was refused as a wrong password; the # form is split
	[Fact]
	public async Task ANameWithAHashProfile_SignsInWithTheName_AndPicksThatProfile()
	{
		var run = new Run();
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p3","name":"second","has_pin":false,"is_primary":false}]}""";

		await run.PasswordSignIn("qa#Second"); // the case of the profile does not matter

		Assert.False(run.Vm.ChoosingProfile); // no question: it was typed
		Assert.Equal("p3", Assert.Single(run.SignedIn).Session.ProfileId);
		Assert.Contains("\"username\":\"qa\"", run.Server.Requests.Single(x => x.Path == "/api/v2/auth/login").Body);
	}

	[Fact]
	public async Task ANameWithAHashProfile_OfAPinProfile_AsksItsPin_AndOfAMissingOne_Asks()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		await run.PasswordSignIn("qa#locked");
		Assert.True(run.Vm.ChoosingProfile);
		Assert.Equal("locked", run.Vm.SelectedProfile!.Name);
		Assert.True(run.Vm.ShowPin);

		var missing = new Run();
		missing.Server.ProfilesJson = TwoProfiles;
		await missing.PasswordSignIn("qa#nobody");
		Assert.True(missing.Vm.ChoosingProfile);
		Assert.Equal("Main", missing.Vm.SelectedProfile!.Name);
		Assert.Contains("no profile called", missing.Vm.ErrorMessage);
		Assert.Contains("nobody", missing.Vm.ErrorMessage);
	}

	[Fact]
	public async Task Cancel_EndsTheNativeSession_ClosesThePanel_AndForgetsWhatWasTyped()
	{
		var run = new Run();
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"a","has_pin":false,"is_primary":true},{"id":"p2","name":"b","has_pin":true,"is_primary":false}]}""";
		await run.PasswordSignIn();
		Assert.False(run.Server.Called("/api/v2/auth/logout"));

		await run.Vm.CancelCommand.ExecuteAsync(null);

		Assert.True(run.Server.Called("/api/v2/auth/logout"));
		Assert.False(run.Vm.IsOpen);
		Assert.True(run.Vm.IsClosed);
		Assert.Equal("", run.Vm.Password);
		Assert.False(run.Vm.ChoosingProfile);
		Assert.Empty(run.Vm.Profiles);
		Assert.Empty(run.SignedIn);
	}

	[Fact]
	public void ASavedSilosSignIn_OpensWithItsNameAndItsLine_TheKeyboardInThePassword()
	{
		var run = new Run();
		var focus = new List<string>();
		run.Vm.FocusRequested += (_, target) => focus.Add(target);

		run.Vm.Begin(Silo + "/", "qa#Kid", "Nixie now signs in to Silo directly. Sign in to Den once more.");

		Assert.True(run.Vm.IsOpen);
		Assert.Equal((Silo, "qa#Kid", true), (run.Vm.SiloAddress, run.Vm.Username, run.Vm.RememberMe));
		Assert.Equal("Nixie now signs in to Silo directly. Sign in to Den once more.", run.Vm.ErrorMessage);
		Assert.Equal("password", focus.Last());

		run.Vm.Begin(Silo, "", null); // Switch user: empty, nothing ticked for nobody
		Assert.Equal(("", false, ""), (run.Vm.Username, run.Vm.RememberMe, run.Vm.ErrorMessage));
		Assert.Equal("username", focus.Last());
	}

	// ---- the server page: when an address is Silo's own ----

	private readonly Mock<ISettings> _settings = new();
	private readonly Mock<INavigationService> _navigation = new();

	private SelectServerViewModel Page(Func<string, CancellationToken, Task<(PublicSystemInfo?, string?)>> publicInfo, Func<string, CancellationToken, Task<bool>> detect)
	{
		_settings.SetupGet(x => x.Servers).Returns(new ObservableCollection<SavedServer>());
		return new SelectServerViewModel(_settings.Object, _navigation.Object, TestHomeCache.Unused(), Mock.Of<IJellyfinAuthenticationService>())
		{
			NetworkNames = () => [],
			PublicInfo = publicInfo,
			SiloDetect = detect,
		};
	}

	[Fact]
	public async Task AnAddressThatIsNotJellyfin_ButSilosOwn_OpensTheSiloSignIn_WithNoErrorAndNoNavigation()
	{
		var asked = new List<string>();
		var vm = Page((_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((null, "web page")), (url, _) => { asked.Add(url); return Task.FromResult(true); });

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.Equal([Silo], asked);
		Assert.True(vm.Silo.IsOpen);
		Assert.Equal(Silo, vm.Silo.SiloAddress);
		Assert.False(vm.HasError);
		Assert.False(vm.IsConnecting);
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);
	}

	[Fact]
	public async Task AJellyfinServer_NeverAsksWhetherItIsSilo()
	{
		var vm = Page((_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((new PublicSystemInfo { Id = "x", ServerName = "J" }, null)),
			(_, _) => throw new InvalidOperationException("no extra request for a Jellyfin"));

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://127.0.0.1:8096");

		Assert.False(vm.Silo.IsOpen);
		_navigation.Verify(x => x.NavigateTo(typeof(LoginViewModel).FullName!, It.IsAny<object?>(), false), Times.Once);
	}

	[Fact]
	public async Task AnAddressThatRanOutOfTime_IsNotAskedAgain_AndNeitherIsOneThatIsNotSilo()
	{
		var vm = Page((_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((null, "no server")), (_, _) => Task.FromResult(false));
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://nothing.test");
		Assert.Equal("no server", vm.ErrorMessage);
		Assert.False(vm.Silo.IsOpen);

		var slow = Page(async (_, ct) => { try { await Task.Delay(Timeout.Infinite, ct); } catch (OperationCanceledException) { } return ((PublicSystemInfo?)null, (string?)"no answer in time"); }, (_, _) => throw new InvalidOperationException("no second wait"));
		slow.ConnectTimeout = TimeSpan.FromMilliseconds(50);
		await slow.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://slow.test");
		Assert.False(slow.Silo.IsOpen);
		Assert.False(slow.IsConnecting);
	}

	// ---- the review's Majors and Minors (1.9.1 native Silo), as they stand in 1.11 ----

	private const string TwoProfiles = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p2","name":"locked","has_pin":true,"is_primary":false}]}""";

	/// <summary>A delay that really waits (the code is on screen until the test leaves).</summary>
	private static Task Forever(TimeSpan wait, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);

	private static async Task Until(Func<bool> condition)
	{
		for (var i = 0; i < 500 && !condition(); i++)
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	[Fact]
	public async Task Major1_LeavingThePageWhileACodeWaits_WithdrawsTheCode_EndsEverything_AndNeverSignsIn()
	{
		var run = new Run(delay: Forever);
		var waiting = run.Vm.UseCodeCommand.ExecuteAsync(null);
		await Until(() => run.Vm.ShowCode);

		await run.Vm.LeaveAsync(); // what the page's Unloaded and OnNavigatedFrom call
		await waiting;

		Assert.True(run.Server.Called("/api/v2/auth/device/cancel"));
		Assert.False(run.Vm.IsOpen);
		Assert.Equal("", run.Vm.UserCode);
		Assert.Empty(run.SignedIn);
		Assert.Null(run.Saved);
	}

	// the first silo-native harness run (1.10): the sign-in opens the shell, which leaves the server page, and the leave signed the
	// native session out before the sign-in could keep it
	[Fact]
	public async Task Major1_TheSignInOpensTheShell_LeavingThePage_ThatNeverSignsTheSessionOut()
	{
		var run = new Run();
		run.Auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>()))
			.Returns(async () =>
			{
				await run.Vm.LeaveAsync(); // the shell opens: the page is left (OnNavigatedFrom, Unloaded)
				return null;
			});

		await run.PasswordSignIn();
		await run.Vm.LeaveAsync(); // Unloaded, later

		Assert.False(run.Server.Called("/api/v2/auth/logout"));
		Assert.False(run.Vm.IsOpen);
		Assert.NotNull(run.Saved);
	}

	[Fact]
	public async Task Major1_OnNavigatedFrom_EndsAnOpenSiloSignIn()
	{
		var run = new Run(delay: Forever);
		var vm = Page((_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((null, "web page")), (_, _) => Task.FromResult(true));
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);
		Assert.True(vm.Silo.IsOpen);

		await vm.OnNavigatedFrom();

		Assert.False(vm.Silo.IsOpen);
		Assert.Equal("", vm.Silo.Password);
		Assert.False(run.Vm.IsClosed); // (the other view model is untouched)
	}

	[Fact]
	public void TheSiloPath_NeverShowsTheWordJellyfin_InAnyCase()
	{
		var xaml = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "Views", "SelectServerPage.xaml")));
		// the page's plain header is hidden while the Silo panel is open (the panel keeps its own "Sign in to Silo" heading), whole binding
		Assert.Contains("Text=\"Choose a Jellyfin server\"\r\n                    TextAlignment=\"Center\"\r\n                    Visibility=\"{x:Bind ViewModel.Silo.IsClosed, Converter={StaticResource BooleanToVisibilityConverter}, Mode=OneWay}\"", xaml.Replace("\r\n", "\n").Replace("\n", "\r\n"));
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(xaml, "Sign in to Silo\""));

		// every user-visible attribute inside the Silo panel
		var panel = xaml[xaml.IndexOf("x:Name=\"SiloPanel\"", StringComparison.Ordinal)..];
		var shown = System.Text.RegularExpressions.Regex.Matches(panel, "\\b(?:Text|Header|PlaceholderText|Content|Name|ToolTipService\\.ToolTip)=\"([^\"{][^\"]*)\"")
			.Select(m => m.Groups[1].Value).ToList();
		Assert.Contains("Silo password", shown);
		Assert.DoesNotContain(shown, s => s.Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain("Use this address", shown); // 1.11 (S1): no address step any more

		// every string the view model can put on the page
		var strings = typeof(SiloSignInViewModel).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
			.Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();
		Assert.NotEmpty(strings);
		strings.Add(SiloSignInViewModel.NotThisProfile("Kid"));
		strings.Add(SiloSignInViewModel.NotThisProfile(""));
		strings.Add(SiloSignInViewModel.PinLocked(TimeSpan.FromSeconds(300)));
		strings.Add(SiloSignInViewModel.PinLocked(null));
		strings.AddRange([SiloContract.UpdateNixie, SiloContract.ServerTooOld, JellyfinAuthenticationService.NowSignsInToSilo(new SavedServer { DisplayName = "Den" })]);
		foreach (var failure in Enum.GetValues<SiloFailure>())
		{
			strings.Add(SiloSignInViewModel.Describe(new SiloException(failure)));
		}

		Assert.DoesNotContain(strings, s => s.Replace("Kid", "").Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(strings, s => s.Contains("your server", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void Major1_TheSavedServersAndFind_StayOutOfTheWayWhileTheSiloPanelIsOpen()
	{
		var xaml = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "Views", "SelectServerPage.xaml")));
		Assert.Contains("SavedServersShown(ViewModel.HasServers, ViewModel.Silo.IsOpen)", xaml);
		Assert.Contains("ViewModel.Silo.IsClosed", xaml); // the address box and its Find / Connect buttons
	}

	private static string FindUp(string relative)
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
		{
			var candidate = Path.Combine(dir.FullName, relative);
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		throw new FileNotFoundException(relative);
	}

	[Fact]
	public async Task Major3_ADeviceCodeUnderBusyAnswers_StopsAtItsExpiry_WithEveryWaitAtMostAMinute_AndWithdrawsTheCode()
	{
		var run = new Run();
		run.Server.PollBusy = 429;
		run.Server.PollBusyRetryAfter = "3600"; // asks for an hour

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		Assert.Equal(SiloSignInViewModel.CodeExpired, run.Vm.ErrorMessage);
		Assert.All(run.Waits, wait => Assert.True(wait <= TimeSpan.FromSeconds(60), wait.ToString()));
		Assert.InRange(run.Server.Requests.Count(x => x.Path == "/api/v2/auth/device/poll"), 1, 20); // 900 s in minutes, not an endless loop
		Assert.True(run.Server.Called("/api/v2/auth/device/cancel"));
		Assert.True(run.Vm.ShowForm);
	}

	[Fact]
	public async Task Major3_APollAfterOfADayIsCutToAMinute_AndAPendingCodeEndsAtItsExpiry()
	{
		var run = new Run();
		for (var i = 0; i < 40; i++)
		{
			run.Server.Polls.Enqueue("""{"status":"pending","poll_after":86400}""");
		}

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		Assert.Equal(SiloSignInViewModel.CodeExpired, run.Vm.ErrorMessage);
		Assert.Equal(TimeSpan.FromSeconds(60), run.Waits.Max());
		Assert.True(run.Waits.Count <= 17);
	}

	[Fact]
	public async Task Major3_TheWaitBetweenPolls_FollowsPollAfter_AndTheFirstFollowsInterval()
	{
		var run = new Run();
		run.Server.Polls.Enqueue("""{"status":"pending","poll_after":7}""");
		run.Server.Polls.Enqueue("""{"status":"consumed","poll_after":1,"profile_id":"p1","profile_token":"","tokens":{"access_token":"t","refresh_token":"r","expires_in":9,"user":{}}}""");

		await run.Vm.UseCodeCommand.ExecuteAsync(null);

		Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(7)], run.Waits.Take(2));
		Assert.Equal("acct-1", Assert.Single(run.SignedIn).Session.AccountId); // the account, asked of account/me when the pair named none
	}

	[Theory]
	[InlineData("[]")]
	[InlineData("\"text\"")]
	[InlineData("{\"access_token\":")]
	[InlineData("<html>Silo</html>")]
	public async Task Major4_AMalformedOrTruncatedAnswer_IsSaidInWords_NotACrash(string raw)
	{
		var run = new Run();
		run.Server.LoginBody = raw;

		await run.PasswordSignIn();

		Assert.Equal(SiloSignInViewModel.Describe(new SiloException(SiloFailure.Malformed)), run.Vm.ErrorMessage);
		Assert.True(run.Vm.ShowForm);
		Assert.False(run.Vm.IsBusy);
	}

	[Fact]
	public async Task Major4_ABodyThatFailsMidAnswer_IsUnreachable_NotACrash()
	{
		var run = new Run();
		run.Server.LoginReadFails = new IOException("connection reset");

		await run.PasswordSignIn();

		Assert.Equal(SiloSignInViewModel.Describe(new SiloException(SiloFailure.Unreachable)), run.Vm.ErrorMessage);
	}

	[Theory]
	[InlineData("{\"items\":\"x\"}")]
	[InlineData("{\"items\":[1,\"a\",null,{\"id\":5}]}")]
	[InlineData("[1]")]
	public async Task Major4_ProfilesInTheWrongShape_AreSurvived(string raw)
	{
		var run = new Run();
		run.Server.ProfilesRaw = raw;

		await run.PasswordSignIn();

		Assert.False(run.Vm.IsBusy);
		Assert.True(run.Vm.HasError);
		Assert.True(run.Vm.ShowForm);
		Assert.Empty(run.SignedIn);
	}

	[Fact]
	public async Task Major4_TheDeviceRoutesAndDetection_SurviveWrongShapes()
	{
		var api = new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "application/json", """{"api_major":"two","server_version":3}""")), Silo);
		Assert.Null(await api.DetectAsync());
		var arrays = new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "application/json", "[1,2]")), Silo);
		await Assert.ThrowsAsync<SiloException>(() => arrays.StartDeviceAsync());
		await Assert.ThrowsAsync<SiloException>(() => arrays.PollDeviceAsync("x"));
		await Assert.ThrowsAsync<SiloException>(() => arrays.ConnectInfoAsync("t"));
		await Assert.ThrowsAsync<SiloException>(() => arrays.VerifyPinAsync("t", "p", "1"));
		await Assert.ThrowsAsync<SiloException>(() => arrays.SystemInfoAsync());
		await Assert.ThrowsAsync<SiloException>(() => arrays.AccountAsync("t"));
		var numbers = new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "application/json", """{"interval":"x","expires_in":[],"device_code":"d","poll_after":{}}""")), Silo);
		Assert.Equal(5, (await numbers.StartDeviceAsync()).Interval); // a wrong-typed number is the default, not a crash
	}

	[Fact]
	public async Task Major5_AFailedSignInAfterTheProfileChoice_EndsTheSession_ForgetsTheProfile_AndASecondTryStartsClean()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		run.SignInError = "Nixie couldn't finish signing in to Silo.";
		await run.PasswordSignIn();
		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		var first = run.Server.LastToken;
		Assert.Equal("Nixie couldn't finish signing in to Silo.", run.Vm.ErrorMessage);
		Assert.Equal(first, Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/auth/logout").Bearer); // given back, and ended
		Assert.False(run.Vm.ChoosingProfile);
		Assert.True(run.Vm.ShowForm);
		Assert.Null(run.Saved); // nothing saved for a sign-in that didn't work

		run.SignInError = null;
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true}]}""";
		await run.Vm.SignInCommand.ExecuteAsync(null);

		var second = run.SignedIn.Last().Session;
		Assert.Equal("p1", second.ProfileId);
		Assert.Null(second.ProfileToken);        // the first try's PIN proof is gone
		Assert.NotEqual(first, second.AccessToken); // and so is its token
		Assert.NotNull(run.Saved);
	}

	[Fact]
	public async Task M1_APausingOrSlowOrTlsFailure_SkipsTheSiloCheck()
	{
		foreach (var failure in new Func<Exception>[]
		{
			() => new TaskCanceledException("t", new TimeoutException()),
			() => new HttpRequestException("connect", new TimeoutException()),
			() => new HttpRequestException("tls", new System.Security.Authentication.AuthenticationException("tls")),
			() => new Microsoft.Kiota.Abstractions.ApiException("busy") { ResponseStatusCode = 429 },
		})
		{
			Assert.True(JellyfinAuthenticationService.IsSlowOrPausing(failure(), "http://x.test"), failure().GetType().Name);
		}

		Assert.False(JellyfinAuthenticationService.IsSlowOrPausing(new HttpRequestException("refused"), "http://x.test"));
		Assert.False(JellyfinAuthenticationService.IsSlowOrPausing(new Microsoft.Kiota.Abstractions.ApiException("nope") { ResponseStatusCode = 404 }, "http://x.test"));

		var asked = 0;
		var vm = Page((_, _) =>
		{
			JellyfinAuthenticationService.Noting.Value!.SkipSilo = true; // what the real failure sets
			return Task.FromResult<(PublicSystemInfo?, string?)>((null, "slow"));
		}, (_, _) => { asked++; return Task.FromResult(true); });

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);

		Assert.Equal(0, asked);
		Assert.False(vm.Silo.IsOpen);
		Assert.Equal("slow", vm.ErrorMessage);
	}

	[Fact]
	public async Task M2_ADeviceCode_IsWithdrawn_OnCancel_OnExpiry_AndOnFailure_NotAfterItWasCollected()
	{
		var cancelled = new Run(delay: Forever);
		var waiting = cancelled.Vm.UseCodeCommand.ExecuteAsync(null);
		await Until(() => cancelled.Vm.ShowCode);
		await cancelled.Vm.CancelCommand.ExecuteAsync(null);
		await waiting;
		Assert.Single(cancelled.Server.Requests, x => x.Path == "/api/v2/auth/device/cancel");
		Assert.Contains("\"device_code\":\"dc\"", cancelled.Server.Requests.Single(x => x.Path == "/api/v2/auth/device/cancel").Body);

		var collected = new Run();
		collected.Server.Polls.Enqueue("""{"status":"consumed","poll_after":1,"profile_id":"p1","profile_token":"","tokens":{"access_token":"t","refresh_token":"r","expires_in":9,"user":{}}}""");
		await collected.Vm.UseCodeCommand.ExecuteAsync(null);
		Assert.False(collected.Server.Called("/api/v2/auth/device/cancel"));
	}

	[Fact]
	public async Task M3_ALoginThatFinishesAfterACancel_IsLoggedOutAtOnce()
	{
		var run = new Run();
		var gate = new TaskCompletionSource();
		var slow = new SlowLogin(run.Server, gate.Task);
		run.Vm.CreateApi = address => new SiloApi(new HttpClient(slow), address);
		run.Vm.Username = "qa";
		run.Vm.Password = "hunter2-secret";
		var signing = run.Vm.SignInCommand.ExecuteAsync(null);
		await Until(() => slow.Waiting);

		var leaving = run.Vm.LeaveAsync();
		gate.SetResult();
		await signing;
		await leaving;

		Assert.Equal(run.Server.LastToken, run.Server.Requests.Last(x => x.Path == "/api/v2/auth/logout").Bearer);
		Assert.False(run.Server.Called("/api/v2/profiles")); // it went no further
		Assert.Empty(run.SignedIn);
	}

	private sealed class SlowLogin(FakeSilo inner, Task gate) : HttpMessageHandler
	{
		public bool Waiting;

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (request.RequestUri!.AbsolutePath == "/api/v2/auth/login")
			{
				Waiting = true;
				await gate;
			}

			return await new HttpMessageInvoker(inner).SendAsync(request, CancellationToken.None);
		}
	}

	[Fact]
	public async Task M5_M6_ThroughTheServerPage_TheServerIsListedWithItsSiloAddressOnlyOnSuccess_AndItsLayerAddressStaysAnotherServer()
	{
		var list = new ObservableCollection<SavedServer>();
		_settings.SetupGet(x => x.Servers).Returns(list);
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>())).ReturnsAsync((string?)null);
		var info = new PublicSystemInfo { Id = "jf", ServerName = "Home" };
		var vm = new SelectServerViewModel(_settings.Object, _navigation.Object, TestHomeCache.Unused(), auth.Object)
		{
			NetworkNames = () => [],
			PublicInfo = (url, _) => Task.FromResult<(PublicSystemInfo?, string?)>(url.Contains("8290") ? (null, "web page") : (info, null)),
			SiloDetect = (_, _) => Task.FromResult(true),
		};
		var server = new FakeSilo();
		vm.Silo.CreateApi = address => new SiloApi(new HttpClient(server), address);
		vm.Silo.Delay = (_, _) => Task.CompletedTask;

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://127.0.0.1:8290");
		Assert.Empty(list);   // opened, nothing saved yet
		vm.Silo.Username = "qa";
		vm.Silo.Password = "pw";
		await vm.Silo.SignInCommand.ExecuteAsync(null);
		await Until(() => list.Count == 1 || vm.Silo.HasError);
		Assert.True(list.Count == 1, vm.Silo.ErrorMessage + "|" + vm.Silo.IsOpen + "|" + vm.Silo.StatusText);
		Assert.Equal(("http://127.0.0.1:8290", "http://127.0.0.1:8290", "4ce4148b-0000-0000-0000-000000000111", "Den Silo"),
			(list[0].SiloUrl, list[0].LocalUrl, list[0].Id, list[0].DisplayName)); // its own address is Silo's: its files are keyed by it

		// the same Silo by its Jellyfin-layer address: a Jellyfin server of its own, exactly as in 1.10; the native one is untouched
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://127.0.0.1:8096");
		await Until(() => list.Count == 2);
		Assert.Equal("http://127.0.0.1:8290", list[0].SiloUrl);
		Assert.Equal("", list[1].SiloUrl);

		// adding the native address again finds the saved Silo server (no second entry)
		vm.Silo.Begin("http://127.0.0.1:8290/");
		vm.Silo.Username = "qa";
		vm.Silo.Password = "pw";
		await vm.Silo.SignInCommand.ExecuteAsync(null);
		Assert.Equal(2, list.Count);
		auth.Verify(x => x.SignInToSilo(list[0], It.IsAny<SiloKept>(), "qa", false), Times.Exactly(2));
	}

	// the review's Minor 10, with nothing asked of the layer: the same server added in 1.10 by its Jellyfin-layer address is this one (one
	// entry; its saved Home and index are under its own address), known by what this PC kept of it: a saved sign-in's native session
	// ("Sign in to Silo too") at this Silo
	[Fact]
	public async Task TheSameServerAddedBefore_ByItsLayerAddress_IsRecognised_OneEntry_AskingTheLayerNothing()
	{
		var keptBeside = new SiloSessions(null, null, null)
		{
			Protect = text => [.. Encoding.UTF8.GetBytes(text).Select(b => (byte)(b ^ 0x5A))],
			Unprotect = bytes => Encoding.UTF8.GetString([.. bytes.Select(b => (byte)(b ^ 0x5A))]),
		};
		var b0 = keptBeside.SavedNative("qa", new SiloKept { SiloUrl = Silo, AccessToken = "b0", RefreshToken = "r", ProfileId = "p1" }).Silo;
		var layerAdded = new SavedServer { Id = "layer-server-id", DisplayName = "Den", LocalUrl = Jellyfin, LocalNetworkNames = [TestNetwork.Name], Users = [new SavedUser { Username = "qa", Password = [1], Silo = b0 }] };
		var elsewhere = new SavedServer { Id = "other", DisplayName = "Other", LocalUrl = "http://other.test:8096", LocalNetworkNames = [TestNetwork.Name] };
		var list = new ObservableCollection<SavedServer> { elsewhere, layerAdded };
		_settings.SetupGet(x => x.Servers).Returns(list);
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.SignInToSilo(It.IsAny<SavedServer>(), It.IsAny<SiloKept>(), It.IsAny<string>(), It.IsAny<bool>())).ReturnsAsync((string?)null);
		var vm = new SelectServerViewModel(_settings.Object, _navigation.Object, TestHomeCache.Unused(), auth.Object, native: keptBeside)
		{
			NetworkNames = () => [],
			PublicInfo = (_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((null, "web page")),
			SiloDetect = (_, _) => Task.FromResult(true),
		};
		var server = new FakeSilo();
		vm.Silo.CreateApi = address => new SiloApi(new HttpClient(server), address);
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Silo);
		vm.Silo.Username = "qa";
		vm.Silo.Password = "pw";

		await vm.Silo.SignInCommand.ExecuteAsync(null);

		auth.Verify(x => x.SignInToSilo(layerAdded, It.IsAny<SiloKept>(), "qa", false), Times.Once);
		Assert.Equal((2, Silo, Jellyfin, "layer-server-id"), (list.Count, layerAdded.SiloUrl, layerAdded.LocalUrl, layerAdded.Id));
		Assert.Equal("", elsewhere.SiloUrl);
		Assert.DoesNotContain(server.Requests, x => Layer.Contains(x.Path)); // not even connect-info
	}

	[Fact]
	public async Task M7_ASingleNonPrimaryProfile_IsSavedUnderItsLayerName()
	{
		var run = new Run();
		run.Server.ProfilesJson = """{"items":[{"id":"k","name":"Kid","has_pin":false,"is_primary":false}]}""";

		await run.PasswordSignIn();

		var (_, session, name, _) = Assert.Single(run.SignedIn);
		Assert.Equal(("qa#Kid", "k", "Kid"), (name, session.ProfileId, session.ProfileName));
	}

	[Fact]
	public async Task M8_TheLogHasTheSteps_AndNeverAPasswordATokenOrAPin()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		await run.PasswordSignIn("qa", "hunter2-secret");
		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		Assert.Contains(run.Log.Lines, line => line.Contains("[silo]"));
		Assert.Contains(run.Log.Lines, line => line.Contains("signed in natively: the native session is the app's"));
		var everything = string.Join('\n', run.Log.Lines);
		Assert.DoesNotContain("hunter2", everything);
		Assert.DoesNotContain("native-token", everything);
		Assert.DoesNotContain("1234", everything);
		Assert.DoesNotContain("\"pt\"", everything); // the PIN's proof
	}

	[Fact]
	public async Task M9_EachStepPutsTheKeyboardOnItsFirstControl_AndEachNewErrorOpensAgain()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		var focus = new List<string>();
		run.Vm.FocusRequested += (_, target) => focus.Add(target);
		var errors = new List<bool>();
		run.Vm.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(SiloSignInViewModel.HasError))
			{
				errors.Add(run.Vm.HasError);
			}
		};
		run.Server.LoginStatus = 401;
		await run.PasswordSignIn();
		await run.Vm.SignInCommand.ExecuteAsync(null);
		Assert.Equal([true, false, true], errors); // closed and opened again, so Narrator says it again
		Assert.Equal("username", focus.Last());

		run.Server.LoginStatus = 200;
		await run.Vm.SignInCommand.ExecuteAsync(null);
		Assert.Equal("profile", focus.Last());

		var code = new Run(delay: Forever);
		var codeFocus = new List<string>();
		code.Vm.FocusRequested += (_, target) => codeFocus.Add(target);
		var waiting = code.Vm.UseCodeCommand.ExecuteAsync(null);
		await Until(() => codeFocus.Contains("code"));
		await code.Vm.LeaveAsync();
		await waiting;
	}

	[Fact]
	public async Task Nit_TheDeviceNameIsTheOneTheJellyfinPathSends_AndNoPlatformIsAdded()
	{
		var run = new Run();
		await run.Vm.UseCodeCommand.ExecuteAsync(null);
		var start = run.Server.Requests.First(x => x.Path == "/api/v2/auth/device/start");
		Assert.Contains($"\"device_name\":\"{Environment.MachineName}\"", start.Body);
		Assert.DoesNotContain("platform", start.Body);
	}
}
