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
/// Nixie 1.9.1 (silo, step 2a): a Silo server's own address signs in natively and hands off to its Jellyfin layer. Silo's answers are
/// built from the contract (briefs/silo: auth-api.md, device-login.md; the OpenAPI's schemas), with the QA server's behaviour checked live.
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
			return path switch
			{
				"/api/v2/system/info" => Json(HttpStatusCode.OK, """{"server_version":"1.0.0","api_major":2,"contract_digest":"x","links":{}}"""),
				"/api/v2/auth/login" when LoginReadFails is not null => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ThrowingContent(LoginReadFails) },
				"/api/v2/auth/login" when LoginBody is not null => Json(HttpStatusCode.OK, LoginBody),
				"/api/v2/auth/login" when LoginStatus == 200 => Json(HttpStatusCode.OK, $$$"""{"access_token":"{{{LastToken = "native-token-" + ++Logins}}}","refresh_token":"r","expires_in":900,"user":{"id":"u","username":"u"}}"""),
				"/api/v2/auth/login" => Throttle((HttpStatusCode)LoginStatus),
				"/api/v2/auth/device/start" => Json(HttpStatusCode.Created, """{"device_code":"dc","user_code":"4821-7730","verification_uri":"http://silo.test:8290/activate","expires_in":900,"interval":1}"""),
				"/api/v2/auth/device/poll" when PollBusy is { } busy => Throttle((HttpStatusCode)busy, PollBusyRetryAfter),
				"/api/v2/auth/device/cancel" => Json(HttpStatusCode.OK, """{"status":"canceled"}"""),
				"/api/v2/auth/device/poll" => Json(HttpStatusCode.OK, Polls.Count > 0 ? Polls.Dequeue() : """{"status":"pending","poll_after":1}"""),
				"/api/v2/profiles" => Json(HttpStatusCode.OK, ProfilesRaw ?? ProfilesJson),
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
		public List<string> JellyfinAsked { get; } = [];
		public bool JellyfinAnswers = true;
		public SavedServer? Saved;
		public string? SavedSiloUrl;
		public SiloSignInViewModel Vm { get; }
		public List<TimeSpan> Waits { get; } = [];
		public List<string> Statuses { get; } = []; // every StatusText the page showed, in order
		public DateTimeOffset Clock = DateTimeOffset.UnixEpoch;
		public ListLogger Log { get; } = new();

		public Run(Action<Mock<IJellyfinAuthenticationService>>? setup = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
		{
			Auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync(new QuickConnectResult { Code = "123456", Secret = "sec" });
			Auth.Setup(x => x.CheckQuickConnectStatus(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>())).ReturnsAsync(new QuickConnectResult { Code = "123456", Secret = "sec", Authenticated = true });
			Auth.Setup(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>(), false)).ReturnsAsync(true);
			setup?.Invoke(Auth);
			Vm = new SiloSignInViewModel(Auth.Object, Log)
			{
				CreateApi = address => new SiloApi(new HttpClient(Server), address),
				PublicInfo = (url, _) =>
				{
					JellyfinAsked.Add(url);
					return Task.FromResult<(PublicSystemInfo?, string?)>(JellyfinAnswers ? (new PublicSystemInfo { Id = "jf-id", ServerName = "Home" }, null) : (null, "no"));
				},
				BuildServer = (url, info) => new SavedServer { Id = info.Id ?? "", DisplayName = info.ServerName ?? "", PublicUrl = url },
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
		Assert.Equal(new SiloSystemInfo("1.0.0", 2), await new SiloApi(new HttpClient(server), Silo).DetectAsync());
		Assert.Null(await new SiloApi(new HttpClient(new Fixed(HttpStatusCode.NotFound, "text/plain", "")), Silo).DetectAsync());
		Assert.Null(await new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "text/html", "<html>Silo</html>")), Silo).DetectAsync());
		Assert.Null(await new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "application/json", """{"Version":"10.9"}""")), Silo).DetectAsync());
	}

	private sealed class Fixed(HttpStatusCode status, string type, string body) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, type) });
	}

	[Fact]
	public async Task ByPassword_SignsInThroughTheJellyfinAddress_ByQuickConnectApprovedNatively_ThenEndsTheNativeSession()
	{
		var run = new Run();

		await run.PasswordSignIn();

		Assert.Equal([Jellyfin], run.JellyfinAsked); // the one check of public_url
		Assert.Equal(Silo, run.SavedSiloUrl);
		Assert.Equal(Jellyfin, run.Saved!.PublicUrl);
		var approve = Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/auth/device/approve-handoff");
		Assert.Equal(run.Server.LastToken, approve.Bearer);
		Assert.Equal("p1", approve.Profile);
		Assert.Contains("\"code\":\"123456\"", approve.Body);
		Assert.DoesNotContain("sec", approve.Body); // the Jellyfin secret never goes to Silo
		run.Auth.Verify(x => x.Authenticate(run.Saved!, It.Is<QuickConnectResult>(r => r.Authenticated == true), false), Times.Once);
		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
		Assert.Equal(run.Server.LastToken, run.Server.Requests.Last(x => x.Path == "/api/v2/auth/logout").Bearer);
		Assert.False(run.Vm.IsOpen);
		Assert.False(run.Vm.HasError);
		// the password went to Silo's login once, and nowhere else
		Assert.Equal(["/api/v2/auth/login"], run.Server.Requests.Where(x => x.Body.Contains("hunter2-secret")).Select(x => x.Path));
		Assert.Equal("", run.Vm.Password);
	}

	[Fact]
	public async Task ByDeviceCode_ShowsTheCodeAndLink_WaitsForApproval_ThenGoesOn_WithTheProfileItWasApprovedFor()
	{
		var run = new Run();
		run.Server.Polls.Enqueue("""{"status":"pending","poll_after":1}""");
		run.Server.Polls.Enqueue("""{"status":"consumed","poll_after":1,"profile_id":"p1","profile_token":"","tokens":{"access_token":"dev-token","refresh_token":"r","expires_in":900,"user":{"id":"u","username":"u"}}}""");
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
		Assert.Equal("dev-token", run.Server.Requests.Single(x => x.Path == "/api/v2/auth/device/approve-handoff").Bearer);
		Assert.False(run.Vm.IsOpen);
		Assert.Equal("", run.Vm.UserCode);
		Assert.False(run.Server.Called("/api/v2/profiles")); // the approval named the profile
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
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
		Assert.Empty(run.JellyfinAsked);
	}

	[Fact]
	public async Task WhenTheJellyfinLayerIsOff_ItSaysSo_AndAsksNothingElse()
	{
		var run = new Run();
		run.Server.JellyfinEnabled = false;

		await run.PasswordSignIn();

		Assert.Equal(SiloSignInViewModel.LayerOff, run.Vm.ErrorMessage);
		Assert.Empty(run.JellyfinAsked);
		Assert.Null(run.Saved);
		Assert.False(run.Server.Called("/api/v2/auth/device/approve-handoff"));
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
		Assert.False(run.Vm.NeedsJellyfinAddress); // nothing the user can type changes it
		Assert.DoesNotContain("your server", run.Vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
	}

	[Theory]
	[InlineData("")]
	[InlineData("not a url")]
	[InlineData(Jellyfin)] // a container's port nobody can reach: it does not answer as Jellyfin
	public async Task AMissingOrWrongPublicUrl_IsSaid_AndTheUserTypesTheJellyfinAddress_WhichThenSignsIn(string publicUrl)
	{
		var run = new Run();
		run.Server.PublicUrl = publicUrl;
		run.JellyfinAnswers = publicUrl != Jellyfin;

		await run.PasswordSignIn();

		Assert.Equal(SiloSignInViewModel.NoAddress, run.Vm.ErrorMessage);
		Assert.True(run.Vm.NeedsJellyfinAddress);
		Assert.False(run.Vm.ShowForm);
		Assert.Equal(publicUrl.StartsWith("http") ? [Jellyfin] : [], run.JellyfinAsked); // never more than the one check of the hint
		Assert.False(run.Server.Called("/api/v2/auth/logout")); // the native session waits for the address

		run.JellyfinAnswers = true;
		run.Vm.JellyfinAddress = "http://typed.test:8096/";
		await run.Vm.UseAddressCommand.ExecuteAsync(null);

		Assert.Equal("http://typed.test:8096", run.Saved!.PublicUrl);
		Assert.Contains("Asking Silo for its address for apps like Nixie…", run.Statuses);
		Assert.Contains("Signing in through Silo's address for apps like Nixie…", run.Statuses);
		Assert.DoesNotContain(run.Statuses, s => s.Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
		Assert.False(run.Vm.IsOpen);
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
	}

	[Fact]
	public async Task AWrongTypedJellyfinAddress_SaysSo_AndAsksAgain()
	{
		var run = new Run();
		run.Server.PublicUrl = "";
		await run.PasswordSignIn();
		run.JellyfinAnswers = false;
		run.Vm.JellyfinAddress = "http://typed.test:1";

		await run.Vm.UseAddressCommand.ExecuteAsync(null);

		Assert.Equal("typed.test:1 didn't answer as Silo's address for apps like Nixie. Check the address and port, then try again.", run.Vm.ErrorMessage);
		Assert.True(run.Vm.NeedsJellyfinAddress);
		Assert.Null(run.Saved);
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
		Assert.Equal(["/api/v2/auth/login"], run.Server.Requests.Select(x => x.Path));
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
	public async Task APinProfile_AsksWhichProfile_ThenItsPin_AWrongPinIsSaid_TheRightOneApprovesWithItsToken()
	{
		var run = new Run();
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p2","name":"locked","has_pin":true,"is_primary":false}]}""";

		await run.PasswordSignIn();

		Assert.True(run.Vm.ChoosingProfile);
		Assert.Equal(["Main", "locked"], run.Vm.Profiles.Select(x => x.Name));
		Assert.False(run.Vm.ShowPin); // the primary one has none
		Assert.Empty(run.JellyfinAsked);

		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		Assert.True(run.Vm.ShowPin);
		run.Server.PinValid = false;
		run.Vm.Pin = "0000";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		Assert.Equal(SiloSignInViewModel.WrongPin, run.Vm.ErrorMessage);
		Assert.True(run.Vm.ChoosingProfile);
		Assert.False(run.Server.Called("/api/v2/auth/device/approve-handoff"));

		run.Server.PinValid = true;
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		var approve = Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/auth/device/approve-handoff");
		Assert.Equal("p2", approve.Profile);
		Assert.Equal("pt", approve.ProfileToken);
		Assert.False(run.Vm.IsOpen);
	}

	// 1.9.1 leftovers (a live finding): "qa-admin#second" typed as the name was refused as a wrong password; the # form is split
	[Fact]
	public async Task ANameWithAHashProfile_SignsInWithTheName_AndPicksThatProfile()
	{
		var run = new Run();
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true},{"id":"p3","name":"second","has_pin":false,"is_primary":false}]}""";

		await run.PasswordSignIn("qa#Second"); // the case of the profile does not matter

		Assert.False(run.Vm.ChoosingProfile); // no question: it was typed
		var approve = Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/auth/device/approve-handoff");
		Assert.Equal("p3", approve.Profile);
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
	public async Task TheSamePassword_IsTriedOnTheJellyfinLayer_OnlyWhenQuickConnectCantBeUsed_AndSiloSaysItWorksThere()
	{
		var run = new Run(auth =>
		{
			auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync((QuickConnectResult?)null);
			auth.Setup(x => x.Authenticate(It.IsAny<SavedServer>(), "qa", "hunter2-secret", false)).ReturnsAsync((string?)null);
		});
		run.Server.PasswordLoginAvailable = true;

		await run.PasswordSignIn();

		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), "qa", "hunter2-secret", false), Times.Once);
		Assert.False(run.Vm.IsOpen);
		Assert.False(run.Server.Called("/api/v2/auth/device/approve-handoff"));

		var refused = new Run(auth => auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync((QuickConnectResult?)null));
		await refused.PasswordSignIn(); // password_login_available is false: never tried
		refused.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
		Assert.Equal(SiloSignInViewModel.QuickConnectFailed, refused.Vm.ErrorMessage);
		Assert.True(refused.Vm.IsOpen);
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

	// ---- the review's Majors and Minors (1.9.1 native Silo) ----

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
		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>(), It.IsAny<bool>()), Times.Never);
		Assert.Null(run.Saved);
	}

	[Fact]
	public async Task Major1_LeavingWhileTheJellyfinSignInIsChecked_NeverOpensTheShellFromTheLeftPage()
	{
		var run = new Run(auth => auth.Setup(x => x.CheckQuickConnectStatus(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>()))
			.Returns(async () =>
			{
				await Task.Yield();
				return new QuickConnectResult { Code = "123456", Secret = "sec", Authenticated = true };
			}));
		var left = false;
		run.Auth.Setup(x => x.CheckQuickConnectStatus(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>())).Returns(() =>
		{
			left = true;
			_ = run.Vm.LeaveAsync(); // the user goes back while the answer is on its way
			return Task.FromResult<QuickConnectResult?>(new QuickConnectResult { Code = "123456", Secret = "sec", Authenticated = true });
		});

		await run.PasswordSignIn();

		Assert.True(left);
		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>(), It.IsAny<bool>()), Times.Never);
		Assert.Null(run.Saved);
		Assert.True(run.Server.Called("/api/v2/auth/logout"));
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
		Assert.Contains("Silo's address for apps like Nixie", shown);
		Assert.DoesNotContain(shown, s => s.Contains("jellyfin", StringComparison.OrdinalIgnoreCase));

		// every string the view model can put on the page
		var strings = typeof(SiloSignInViewModel).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
			.Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();
		Assert.NotEmpty(strings);
		strings.Add(new SiloSignInViewModel(new Mock<IJellyfinAuthenticationService>().Object).ConfirmText);
		strings.Add(SiloSignInViewModel.NotThisProfile("Kid"));
		strings.Add(SiloSignInViewModel.NotThisProfile(""));
		Assert.DoesNotContain(strings, s => s.Replace("Kid", "").Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task TheSiloPath_TheTypedAddressMessages_NeverSayJellyfin()
	{
		var run = new Run();
		run.Server.PublicUrl = "";
		await run.PasswordSignIn();
		run.Vm.JellyfinAddress = "typed.test:1";
		await run.Vm.UseAddressCommand.ExecuteAsync(null);
		Assert.Contains("not a full address", run.Vm.ErrorMessage);
		Assert.DoesNotContain("jellyfin", run.Vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
		run.JellyfinAnswers = false;
		run.Vm.JellyfinAddress = "http://typed.test:1";
		await run.Vm.UseAddressCommand.ExecuteAsync(null);
		Assert.DoesNotContain("jellyfin", run.Vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain(run.Statuses, s => s.Contains("jellyfin", StringComparison.OrdinalIgnoreCase));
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

	[Theory]
	[InlineData("http://silo.test:8290", "http://silo.test:8296", AddressVerdictCase.Silent)]
	[InlineData("http://silo.test:8290", "http://SILO.test/jellyfin", AddressVerdictCase.Silent)]
	[InlineData("https://silo.test", "https://silo.test:8920", AddressVerdictCase.Silent)]
	[InlineData("http://silo.test:8290", "https://silo.test", AddressVerdictCase.Silent)] // upgraded, not downgraded
	[InlineData("https://silo.test", "http://silo.test:8096", AddressVerdictCase.Ask)]   // https to http
	[InlineData("http://silo.test:8290", "http://other.test:8096", AddressVerdictCase.Ask)]
	[InlineData("http://silo.test:8290", "http://127.0.0.1:8096", AddressVerdictCase.Ask)]
	[InlineData("http://silo.test:8290", "http://user:pw@silo.test:8096", AddressVerdictCase.Unusable)]
	[InlineData("http://silo.test:8290", "ftp://silo.test", AddressVerdictCase.Unusable)]
	[InlineData("http://silo.test:8290", "javascript:alert(1)", AddressVerdictCase.Unusable)]
	[InlineData("http://silo.test:8290", "", AddressVerdictCase.Unusable)]
	public void Major2_PublicUrl_IsAcceptedSilentlyOnlyForTheTypedHostWithoutADowngrade(string typed, string given, AddressVerdictCase expected) =>
		Assert.Equal(expected.ToString(), SiloSignInViewModel.Judge(typed, given).ToString());

	public enum AddressVerdictCase { Unusable, Silent, Ask }

	[Fact]
	public async Task Major2_AnotherHostsAddress_IsShownAndAskedAbout_BeforeAnythingIsCheckedSignedInOrSaved()
	{
		var run = new Run(auth => auth.Setup(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<string>(), It.IsAny<string>(), false)).ReturnsAsync((string?)null));
		run.Server.PublicUrl = "http://elsewhere.test:8096";
		run.Server.PasswordLoginAvailable = true;

		await run.PasswordSignIn();

		Assert.True(run.Vm.ConfirmingAddress);
		Assert.Contains("http://elsewhere.test:8096", run.Vm.ConfirmText);
		Assert.Equal("Silo serves apps like Nixie at http://elsewhere.test:8096, a different address from the one you typed. Nixie browses and plays through it, signed in with this Silo account. Use it?", run.Vm.ConfirmText);
		Assert.DoesNotContain("Jellyfin", run.Vm.ConfirmText);
		Assert.Empty(run.JellyfinAsked);   // not even the GET
		run.Auth.Verify(x => x.GetQuickConnectCode(It.IsAny<SavedServer>()), Times.Never);
		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never); // the password goes nowhere
		Assert.Null(run.Saved);

		run.Vm.DeclineAddressCommand.Execute(null); // "Enter another address"
		Assert.False(run.Vm.ConfirmingAddress);
		Assert.True(run.Vm.NeedsJellyfinAddress);
		Assert.Empty(run.JellyfinAsked);
	}

	[Fact]
	public async Task Major2_AcceptingAnotherHostsAddress_ThenChecksAndSignsInThere()
	{
		var run = new Run();
		run.Server.PublicUrl = "http://elsewhere.test:8096";
		await run.PasswordSignIn();

		await run.Vm.AcceptAddressCommand.ExecuteAsync(null);

		Assert.Equal(["http://elsewhere.test:8096"], run.JellyfinAsked);
		Assert.Equal("http://elsewhere.test:8096", run.Saved!.PublicUrl);
		Assert.False(run.Vm.IsOpen);
	}

	[Fact]
	public async Task Major2_AnAddressWithUserInfo_IsNeverUsed_NorAskedAbout()
	{
		var run = new Run();
		run.Server.PublicUrl = "http://admin:secret@silo.test:8096";

		await run.PasswordSignIn();

		Assert.False(run.Vm.ConfirmingAddress);
		Assert.True(run.Vm.NeedsJellyfinAddress);
		Assert.Equal(SiloSignInViewModel.NoAddress, run.Vm.ErrorMessage);
		Assert.Empty(run.JellyfinAsked);
		Assert.DoesNotContain(run.Log.Lines, line => line.Contains("secret"));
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
	}

	[Theory]
	[InlineData("{\"jellyfin\":5,\"account\":[]}")]
	[InlineData("{\"jellyfin\":{\"enabled\":\"yes\",\"public_url\":7}}")]
	[InlineData("null")]
	public async Task Major4_ConnectInfoInTheWrongShape_IsTheLayerOff_OrMalformed_NeverACrash(string raw)
	{
		var run = new Run();
		run.Server.ConnectInfoRaw = raw;

		await run.PasswordSignIn();

		Assert.True(run.Vm.HasError);
		Assert.False(run.Vm.IsBusy);
		Assert.Empty(run.JellyfinAsked);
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
		var numbers = new SiloApi(new HttpClient(new Fixed(HttpStatusCode.OK, "application/json", """{"interval":"x","expires_in":[],"device_code":"d","poll_after":{}}""")), Silo);
		Assert.Equal(5, (await numbers.StartDeviceAsync()).Interval); // a wrong-typed number is the default, not a crash
	}

	[Fact]
	public async Task Major5_AFailedStepAfterTheProfileChoice_EndsTheSession_ForgetsTheProfile_AndASecondTryStartsClean()
	{
		var run = new Run();
		run.Server.ProfilesJson = TwoProfiles;
		run.Server.JellyfinEnabled = false;
		await run.PasswordSignIn();
		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		var first = run.Server.LastToken;
		Assert.Equal(SiloSignInViewModel.LayerOff, run.Vm.ErrorMessage);
		Assert.Equal(first, Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/auth/logout").Bearer);
		Assert.False(run.Vm.ChoosingProfile);
		Assert.True(run.Vm.ShowForm);

		run.Server.JellyfinEnabled = true;
		run.Server.ProfilesJson = """{"items":[{"id":"p1","name":"Main","has_pin":false,"is_primary":true}]}""";
		await run.Vm.SignInCommand.ExecuteAsync(null);

		var approve = Assert.Single(run.Server.Requests, x => x.Path == "/api/v2/auth/device/approve-handoff");
		Assert.Equal("p1", approve.Profile);
		Assert.Null(approve.ProfileToken);               // the first try's PIN proof is gone
		Assert.NotEqual(first, approve.Bearer);          // and so is its token
		Assert.Equal(2, run.Server.Requests.Count(x => x.Path == "/api/v2/auth/logout")); // both sessions ended
	}

	[Fact]
	public async Task Major5_TheLayersPassword_CarriesThePinOnce_WhateverTheNumberOfTries()
	{
		var run = new Run(auth =>
		{
			auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync((QuickConnectResult?)null);
			auth.Setup(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<string>(), It.IsAny<string>(), false)).ReturnsAsync("no");
		});
		run.Server.PasswordLoginAvailable = true;
		run.Server.ProfilesJson = TwoProfiles;
		await run.PasswordSignIn();
		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		run.Vm.Pin = "1234";
		await run.Vm.ContinueCommand.ExecuteAsync(null); // fails on the layer: back to the form
		await run.Vm.SignInCommand.ExecuteAsync(null);
		run.Vm.SelectedProfile = run.Vm.Profiles[1];
		await run.Vm.ContinueCommand.ExecuteAsync(null);

		var sent = run.Auth.Invocations.Where(i => i.Method.Name == nameof(IJellyfinAuthenticationService.Authenticate) && i.Arguments.Count == 4 && i.Arguments[2] is string)
			.Select(i => (string)i.Arguments[2]).ToList();
		Assert.NotEmpty(sent);
		Assert.All(sent, password => Assert.Equal("hunter2-secret#1234", password));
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
	public async Task M5_TheServerIsSavedOnlyAfterAJellyfinSignInWorked()
	{
		var failing = new Run(auth => auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync((QuickConnectResult?)null));
		await failing.PasswordSignIn();
		Assert.Null(failing.Saved);

		var working = new Run();
		await working.PasswordSignIn();
		Assert.NotNull(working.Saved);
		Assert.Equal(Silo, working.SavedSiloUrl);
	}

	[Fact]
	public async Task M5_M6_ThroughTheServerPage_TheServerIsListedWithItsSiloAddressOnlyOnSuccess_AndAPlainReAddClearsIt()
	{
		var list = new ObservableCollection<SavedServer>();
		_settings.SetupGet(x => x.Servers).Returns(list);
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync(new QuickConnectResult { Code = "123456", Secret = "s" });
		auth.Setup(x => x.CheckQuickConnectStatus(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>())).ReturnsAsync(new QuickConnectResult { Authenticated = true, Secret = "s" });
		auth.Setup(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<QuickConnectResult>(), false)).ReturnsAsync(true);
		var info = new PublicSystemInfo { Id = "jf", ServerName = "Home" };
		var vm = new SelectServerViewModel(_settings.Object, _navigation.Object, TestHomeCache.Unused(), auth.Object)
		{
			NetworkNames = () => [],
			PublicInfo = (url, _) => Task.FromResult<(PublicSystemInfo?, string?)>(url.Contains("8290") ? (null, "web page") : (info, null)),
			SiloDetect = (_, _) => Task.FromResult(true),
		};
		var server = new FakeSilo { PublicUrl = "http://127.0.0.1:8296" };
		vm.Silo.CreateApi = address => new SiloApi(new HttpClient(server), address);
		vm.Silo.PublicInfo = (_, _) => Task.FromResult<(PublicSystemInfo?, string?)>((info, null));
		vm.Silo.Delay = (_, _) => Task.CompletedTask;

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://127.0.0.1:8290");
		Assert.Empty(list);   // opened, nothing saved yet
		vm.Silo.Username = "qa";
		vm.Silo.Password = "pw";
		await vm.Silo.SignInCommand.ExecuteAsync(null);
		await Until(() => list.Count == 1 || vm.Silo.HasError);
		Assert.True(list.Count == 1, vm.Silo.ErrorMessage + "|" + vm.Silo.IsOpen + "|" + vm.Silo.StatusText);

		Assert.Equal("http://127.0.0.1:8290", list[0].SiloUrl);

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://127.0.0.1:8096"); // the same server, by its Jellyfin address
		Assert.Single(list);
		Assert.Equal("", list[0].SiloUrl);
	}

	[Fact]
	public async Task M7_ASingleNonPrimaryProfile_NamesItselfOnTheLayersPasswordSignIn()
	{
		var run = new Run(auth =>
		{
			auth.Setup(x => x.GetQuickConnectCode(It.IsAny<SavedServer>())).ReturnsAsync((QuickConnectResult?)null);
			auth.Setup(x => x.Authenticate(It.IsAny<SavedServer>(), "qa#Kid", "hunter2-secret", false)).ReturnsAsync((string?)null);
		});
		run.Server.PasswordLoginAvailable = true;
		run.Server.ProfilesJson = """{"items":[{"id":"k","name":"Kid","has_pin":false,"is_primary":false}]}""";

		await run.PasswordSignIn();

		run.Auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), "qa#Kid", "hunter2-secret", false), Times.Once);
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
		Assert.Contains(run.Log.Lines, line => line.Contains("signed in through the Jellyfin address"));
		var everything = string.Join('\n', run.Log.Lines);
		Assert.DoesNotContain("hunter2", everything);
		Assert.DoesNotContain("native-token", everything);
		Assert.DoesNotContain("1234", everything);
		Assert.DoesNotContain("123456", everything); // the Quick Connect code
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

		run.Server.LoginStatus = 200;
		await run.Vm.SignInCommand.ExecuteAsync(null);
		Assert.Equal("profile", focus.Last());

		run.Server.PublicUrl = "http://elsewhere.test";
		run.Vm.SelectedProfile = run.Vm.Profiles[0];
		await run.Vm.ContinueCommand.ExecuteAsync(null);
		Assert.Equal("confirm", focus.Last());
		run.Vm.DeclineAddressCommand.Execute(null);
		Assert.Equal("address", focus.Last());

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
