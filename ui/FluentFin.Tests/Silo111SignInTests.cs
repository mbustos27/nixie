using System.Net;
using System.Reactive.Linq;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Services;
using FluentFin.UI.Core;
using FluentFin.UI.Core.Contracts.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S1): the native Silo sign-in as the app's session, run with the app's own pieces (the settings file in a data folder
/// of its own, DPAPI, the sign-in service, the router over the real <see cref="SiloClient"/>, the start's sign-in, the title bar) against
/// a fake of Silo's own API. A "restart" reads everything again from the data folder. No real server is asked; nothing is asked of Silo's
/// Jellyfin layer (the Jellyfin client is a mock that fails the test when it's initialized).
/// </summary>
[Collection(SavedSignInCollection.Name)] // SessionInfo is static
public sealed class Silo111SignInTests : IDisposable
{
	private const string Native = "http://silo.test:8290";
	private const string LayerAddress = "http://silo.test:8296";
	private static readonly Guid Main = SiloIds.ProfileUser("acct-1", "p-main");
	private static readonly Guid Kid = SiloIds.ProfileUser("acct-1", "p-kid");
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-111-signin", Guid.NewGuid().ToString("N"));
	private readonly FakeSilo _silo = new();
	private readonly IDisposable _kind = SessionInfo.KindForTests(ServerSessionKind.Jellyfin); // the sign-ins' kind is this test's own

	static Silo111SignInTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public Silo111SignInTests()
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, KnownFolders.SettingsFileName), """{ "Servers": [] }""");
	}

	public void Dispose()
	{
		_kind.Dispose();
		SessionInfo.CurrentUserCrendentials = null!;
		SignInState.SignedIn(); // a refused refresh ends the sign-in (static): never left ended for the next class of the collection
		try
		{
			Directory.Delete(_folder, true);
		}
		catch (IOException)
		{
		}
	}

	/// <summary>Silo's own API as a native sign-in uses it (the contract's shapes); every request kept.</summary>
	private sealed class FakeSilo : HttpMessageHandler
	{
		private readonly Lock _lock = new();
		public readonly List<(string Method, string Path, string? Bearer, string? Profile, string? ProfileToken)> Requests = [];
		public readonly HashSet<string> Live = ["access-1"];
		public string RefreshNow = "refresh-1";
		public HttpStatusCode RefreshStatus = HttpStatusCode.OK;
		public int Refreshes;
		public bool PinLocked;
		public bool PinBusy; // 1.12.3: Silo too busy to check a PIN (503 with Retry-After)
		public string Proof = "pin-proof"; // what a right PIN gives
		public bool ProofChecked; // 1.21.1 (S1): a read as p-kid without Proof answers 403 profile_verification_required
		public bool Asleep; // nothing answers at the address (the request is still counted)
		public readonly List<string> Urls = []; // where each request went (scheme, host, path)

		public List<string> WentTo()
		{
			lock (_lock)
			{
				return [.. Urls];
			}
		}

		private static HttpResponseMessage Busy()
		{
			var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
			{
				Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/unavailable","status":503}""", Encoding.UTF8, "application/problem+json"),
			};
			response.Headers.TryAddWithoutValidation("Retry-After", "20");
			return response;
		}

		private static HttpResponseMessage Locked()
		{
			var response = new HttpResponseMessage((HttpStatusCode)429)
			{
				Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/rate_limited","status":429}""", Encoding.UTF8, "application/problem+json"),
			};
			response.Headers.TryAddWithoutValidation("Retry-After", "300");
			return response;
		}

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			lock (_lock)
			{
				Urls.Add(request.RequestUri!.GetLeftPart(UriPartial.Path));
			}

			if (Asleep)
			{
				lock (_lock)
				{
					Requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, null, null, null));
				}

				throw new HttpRequestException("nothing answers");
			}

			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			var path = request.RequestUri!.AbsolutePath;
			var bearer = request.Headers.Authorization?.Parameter;
			lock (_lock)
			{
				Requests.Add((request.Method.Method, path, bearer, request.Headers.TryGetValues("X-Profile-Id", out var p) ? p.Single() : null,
					request.Headers.TryGetValues("X-Profile-Token", out var t) ? t.Single() : null));
			}

			static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
			static HttpResponseMessage Refused() => new(HttpStatusCode.Unauthorized)
			{
				Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/invalid_token","status":401}""", Encoding.UTF8, "application/problem+json"),
			};
			switch (path)
			{
				case "/api/v2/auth/refresh":
					lock (_lock)
					{
						if (RefreshStatus != HttpStatusCode.OK || !body.Contains(RefreshNow, StringComparison.Ordinal))
						{
							return Refused();
						}

						var n = ++Refreshes;
						RefreshNow = $"refresh-{n + 1}";
						Live.Add($"access-{n + 1}");
						return Json(HttpStatusCode.OK, $$"""{"access_token":"access-{{n + 1}}","refresh_token":"{{RefreshNow}}","expires_in":28800}""");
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
					return Refused();
				}
			}

			if (ProofChecked && request.Headers.TryGetValues("X-Profile-Id", out var acting) && acting.Single() == "p-kid"
				&& !(request.Headers.TryGetValues("X-Profile-Token", out var shown) && shown.Single() == Proof))
			{
				return new HttpResponseMessage(HttpStatusCode.Forbidden)
				{
					Content = new StringContent("""{"type":"https://siloserver.org/docs/api/v2/problems/profile_verification_required","status":403}""", Encoding.UTF8, "application/problem+json"),
				};
			}

			return path switch
			{
				"/api/v2/account/me" => Json(HttpStatusCode.OK, """{"id":"acct-1","username":"qa"}"""),
				"/api/v2/profiles" => Json(HttpStatusCode.OK, """{"items":[{"id":"p-main","name":"Main","has_pin":false,"is_primary":true},{"id":"p-kid","name":"Kid","has_pin":true,"is_primary":false}]}"""),
				"/api/v2/profiles/p-kid/verify-pin" when PinLocked => Locked(),
				"/api/v2/profiles/p-kid/verify-pin" when PinBusy => Busy(),
				"/api/v2/profiles/p-kid/verify-pin" => Json(HttpStatusCode.OK, body.Contains("\"1234\"", StringComparison.Ordinal) ? $$"""{"valid":true,"profile_token":"{{Proof}}","expires_at":null}""" : """{"valid":false,"expires_at":null}"""),
				_ => Json(HttpStatusCode.OK, "{}"),
			};
		}

		public int Count(string path)
		{
			lock (_lock)
			{
				return Requests.Count(x => x.Path == path);
			}
		}

		/// <summary>Every request so far, of any kind.</summary>
		public int Total
		{
			get
			{
				lock (_lock)
				{
					return Requests.Count;
				}
			}
		}

		/// <summary>
		/// The requests a kept session going on begins with (its check, its refresh): a start that is held makes none. Counted
		/// apart from <see cref="Total"/> once a run has signed in: that run's catalog reads go on in the background.
		/// </summary>
		public int SignIns()
		{
			lock (_lock)
			{
				return Requests.Count(x => x.Path == "/api/v2/account/me" || x.Path.StartsWith("/api/v2/auth/", StringComparison.Ordinal));
			}
		}
	}

	/// <summary>One run of the app on the data folder.</summary>
	private sealed class Run
	{
		public required LocalSettingsService LocalSettings { get; init; }
		public required FluentFin.Core.Settings.Settings Settings { get; init; }
		public required SiloSessions Silo { get; init; }
		public required ServerClient Client { get; init; }
		public required SiloClient SiloClient { get; init; }
		public required Mock<IJellyfinClient> Jellyfin { get; init; }
		public required Mock<ITitleBarViewModel> TitleBar { get; init; }
		public required Mock<INavigationService> Setup { get; init; }
		public required JellyfinAuthenticationService Auth { get; init; }
		public required HomeCache HomeCache { get; init; }
	}

	private Run Start()
	{
		SessionInfo.CurrentUserCrendentials = null!; // a new process remembers nothing
		var localSettings = new LocalSettingsService(new KnownFolders(_folder));
		var settings = new FluentFin.Core.Settings.Settings(localSettings);
		settings.ListenToChanges();
		var homeCache = TestHomeCache.In(Path.Combine(_folder, "HomeCache"));
		var silo = new SiloSessions(settings, localSettings, homeCache) // DPAPI as the app keeps it
		{
			CreateApi = (url, budget) => new SiloApi(new HttpClient(_silo), url, budget),
			BudgetFor = _ => SiloBudget.Fresh(),
		};
		var jellyfin = new Mock<IJellyfinClient>(MockBehavior.Loose);
		jellyfin.Setup(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>())).Throws(new InvalidOperationException("no Jellyfin sign-in on the Silo path"));
		var siloClient = new SiloClient(silo, homeCache, _folder) { UsePictures = false };
		var client = new ServerClient(jellyfin.Object, siloClient);
		var titleBar = new Mock<ITitleBarViewModel>();
		titleBar.SetupAllProperties();
		var setup = new Mock<INavigationService>();
		var auth = new JellyfinAuthenticationService(client, titleBar.Object, localSettings, setup.Object, NullLogger<JellyfinAuthenticationService>.Instance, settings, silo);
		return new Run { LocalSettings = localSettings, Settings = settings, Silo = silo, Client = client, SiloClient = siloClient, Jellyfin = jellyfin, TitleBar = titleBar, Setup = setup, Auth = auth, HomeCache = homeCache };
	}

	private sealed class StartSignIn(Run run)
		: FluentFin.Activation.DefaultActivationHandler(run.Setup.Object, Mock.Of<INavigationService>(), run.Settings, Mock.Of<ILocalSettingsService>(),
			Mock.Of<IPluginManager>(), run.Auth, Mock.Of<IMainWindowViewModel>(), NullLogger<FluentFin.Activation.DefaultActivationHandler>.Instance)
	{
		public Task Go() => HandleInternalAsync(null!);
	}

	private async Task<Run> Restart()
	{
		var run = Start();
		await new StartSignIn(run).Go().WaitAsync(TimeSpan.FromSeconds(30));
		return run;
	}

	private static List<(string Page, object? Parameter)> Pages(Run run) =>
		[.. run.Setup.Invocations.Where(i => i.Method.Name == "NavigateTo").Select(i => ((string)i.Arguments[0]!, i.Arguments[1]))];

	private const string Shell = "FluentFin.ViewModels.ShellViewModel";
	private const string ServerList = "FluentFin.Core.ViewModels.SelectServerViewModel";

	private static SiloKept Session(string access = "access-1", string refresh = "refresh-1", string? account = "acct-1", int expiresIn = 28800) =>
		SiloKept.From(Native, new SiloSession(access, refresh, expiresIn) { AccountId = account }, "p-main", null, null, DateTimeOffset.UtcNow) with { PrimaryName = "Main" };

	private static SavedServer NativeServer() => new() { Id = "4ce4148b", DisplayName = "Den", LocalUrl = Native, LocalNetworkNames = [TestNetwork.Name], SiloUrl = Native };

	private async Task<(Run Run, SavedServer Server)> SignedInNatively(bool remember = true)
	{
		var run = Start();
		var server = NativeServer();
		Assert.Null(await run.Auth.SignInToSilo(server, Session(), "qa", remember));
		return (run, server);
	}

	// ---- 1.22: the kept session is judged by the address it really goes to

	/// <summary>
	/// A server with a public Jellyfin address and no Silo address of its own, whose saved sign-in is a kept Silo session at
	/// an http home address (one added through Silo's layer in 1.10; or one whose Silo address was lost). The "ask first"
	/// gate judges the server's address (the public one: nothing to ask), but the kept token goes to the session's own. Away
	/// from home nothing is sent there before the person's yes, at a start and from the page; at home it goes on by itself.
	/// </summary>
	[Fact]
	public async Task AKeptSession_AtAnHttpHomeAddress_BesideAPublicJellyfinAddress_IsNotSentAwayFromHome_BeforeTheYes()
	{
		const string home = "http://192.168.1.30:8290";
		var atHome = new NetworkFacts(true, ["HomeWifi"]);
		var away = new NetworkFacts(true, ["CafeWifi"]);
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = atHome;
		try
		{
			var first = Start();
			var server = new SavedServer { Id = "den-kept-away", DisplayName = "Den", PublicUrl = "https://den.example.org", LocalNetworkNames = ["HomeWifi"] };
			Assert.Null(await first.Auth.SignInToSilo(server, Session() with { SiloUrl = home }, "qa", remember: true));
			Assert.Equal("", server.SiloUrl);
			int Sent() => _silo.Requests.Count; // (read between the awaited steps only)

			var before = Sent();

			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = away;
			var run = await Restart();
			var saved = Assert.Single(run.Settings.Servers);
			Assert.False(FluentFin.Helpers.SavedServerExtensions.SignInChoice(saved).AskFirst);            // the gate's own address is the public one: it asks nothing
			Assert.True(run.Auth.SavedSignInHeld);
			Assert.Equal(ServerAddressChoice.NotByItself("Den", home), run.Auth.SavedSignInProblem); // the address the session goes to; the row asks about it (below)
			Assert.False(run.Auth.NativeSignInNeeded);
			Assert.Equal(ServerList, Assert.Single(Pages(run)).Page);
			Assert.False(await run.Auth.Authenticate(saved, Assert.Single(saved.Users))); // picked on a page: the same
			Assert.Equal(before, Sent());                           // no request of any kind
			Assert.NotEmpty(Assert.Single(saved.Users).Silo);       // kept

			// the person's yes for this network: it goes on
			ServerAddressChoice.Allow("den-kept-away", away);
			Assert.True(await run.Auth.Authenticate(saved, Assert.Single(saved.Users)));
			Assert.True(Sent() > before);
			ServerAddressChoice.Forget("den-kept-away");

			// at home it goes on by itself
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = atHome;
			before = Sent();
			var back = await Restart();
			Assert.False(back.Auth.SavedSignInHeld);
			Assert.Equal(Shell, Assert.Single(Pages(back)).Page);
			Assert.True(Sent() > before);
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget("den-kept-away");
		}
	}

	// ---- 1.22: a held Silo sign-in always has a way to a yes (it said "Add this server by its Silo address", and nothing asked)

	private const string HomeSilo = "http://192.168.1.30:8290";
	private const string Open = "https://den.example.org";
	private const string Login = "FluentFin.ViewModels.LoginViewModel";
	private static readonly NetworkFacts HomeWifi = new(true, ["HomeWifi"]);
	private static readonly NetworkFacts CafeWifi = new(true, ["CafeWifi"]);

	/// <summary>
	/// A saved server as an earlier version left it, with a public Jellyfin-compatible address and a native sign-in kept at
	/// an http home Silo address. <paramref name="siloUrl"/>: the server's own Silo address ("" when a Jellyfin address typed
	/// for it dropped it); <paramref name="names"/>: the network saved with it (none when only its public address was saved).
	/// </summary>
	private SavedServer Kept(Run run, string id, string siloUrl, string[] names, string local = "", SavedUser? first = null)
	{
		var user = run.Silo.SavedNative("qa", Session() with { SiloUrl = HomeSilo });
		var server = new SavedServer
		{
			Id = id, DisplayName = "Den", PublicUrl = Open, LocalUrl = local, LocalNetworkNames = [.. names], SiloUrl = siloUrl,
			Users = first is null ? [user] : [first, user], LastUser = first?.Username ?? "qa", LastSignIn = DateTimeOffset.UtcNow,
		};
		run.Settings.Servers.Add(server);
		run.Settings.SaveServerDetails();
		return server;
	}

	/// <summary>The server list of a run: its clock is the test's, and what it asks of the server's own (Jellyfin) address is counted.</summary>
	private sealed class ListPage
	{
		public required SelectServerViewModel Vm { get; init; }
		public required Mock<INavigationService> Nav { get; init; }
		public List<string> AskedOfTheServer { get; } = [];
		public DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

		public int Opened(string page) => Nav.Invocations.Count(i => i.Method.Name == "NavigateTo" && (string)i.Arguments[0]! == page);
	}

	private static ListPage List(Run run, string id)
	{
		var nav = new Mock<INavigationService>();
		ListPage? page = null;
		var vm = new SelectServerViewModel(run.Settings, nav.Object, run.HomeCache, run.Auth, null, run.Silo)
		{
			NetworkNames = () => FluentFin.Helpers.SavedServerExtensions.NetworkNow().Names,
			SiloDetect = (_, _) => Task.FromResult(false),
			Clock = () => page!.Now,
		};
		page = new ListPage { Vm = vm, Nav = nav };
		vm.PublicInfo = (url, _) =>
		{
			page.AskedOfTheServer.Add(url);
			return Task.FromResult<(PublicSystemInfo?, string?)>((new PublicSystemInfo { Id = id, ServerName = "Den" }, null));
		};
		return page;
	}

	// a new run of the app: this run's yes and closed offers are in memory only
	private async Task<Run> NewRun(string id)
	{
		ServerAddressChoice.Forget(id);
		ServerAddressChoice.ForgetClosedOffers();
		return await Restart();
	}

	/// <summary>
	/// The review's Major 1: the yes, then a try that fails (Silo asleep). The yes was for that try: kept, the next press
	/// found nothing to ask about and opened the server's public address instead, and the kept session had no way back in
	/// that run. The next press asks again, and its yes tries again.
	/// </summary>
	[Fact]
	public async Task AfterAYes_AndATryThatFails_TheRowAsksAgain_AndTheNextYesTriesAgain()
	{
		const string id = "den-held-retry";
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = HomeWifi;
		try
		{
			Kept(Start(), id, "", names: []);
			var run = await NewRun(id);
			var saved = Assert.Single(run.Settings.Servers);
			var list = List(run, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			list.Now += TimeSpan.FromSeconds(2);
			_silo.Asleep = true;
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved); // the yes; nothing answers
			Assert.Equal(0, list.Opened(Shell));
			Assert.NotEqual("", list.Vm.ErrorMessage);
			Assert.NotEmpty(saved.Users[0].Silo); // kept

			list.Now += TimeSpan.FromSeconds(2);
			_silo.Asleep = false;
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage); // asked again
			Assert.Empty(list.AskedOfTheServer); // never the server's other address
			Assert.Equal(0, list.Opened(Login));

			list.Now += TimeSpan.FromSeconds(2);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(1, list.Opened(Shell));
			Assert.Equal(HomeSilo, run.Client.BaseUrl);
			Assert.Empty(list.AskedOfTheServer);
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
			ServerAddressChoice.ForgetClosedOffers();
		}
	}

	/// <summary>
	/// The review's Major 2: a server with a public https address AND a home http address, and a kept Silo session at
	/// another home address. A network is remembered for the whole server, so remembering it for the kept session would
	/// send the server's saved Jellyfin sign-in to the home http address there, unasked, where it goes to the https one.
	/// No offer for such a session: it is asked about once a run, and the Jellyfin sign-in keeps going to https.
	/// </summary>
	[Fact]
	public async Task AKeptSiloSession_OfAServerWithAPublicAndAnotherHomeAddress_IsNeverOfferedToRemember_AndTheJellyfinSignInStaysOnHttps()
	{
		const string id = "den-held-two-addresses";
		const string homeLayer = "http://192.168.1.30:8096";
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = CafeWifi;
		try
		{
			Kept(Start(), id, "", names: [], local: homeLayer);
			var run = await NewRun(id);
			var saved = Assert.Single(run.Settings.Servers);
			Assert.Equal(Open, FluentFin.Helpers.SavedServerExtensions.SignInChoice(saved, CafeWifi).Url);
			var list = List(run, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage);
			list.Now += TimeSpan.FromSeconds(2);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(1, list.Opened(Shell)); // the yes still signs in

			var next = await NewRun(id);
			saved = Assert.Single(next.Settings.Servers);
			Assert.True(next.Auth.SavedSignInHeld); // asked about once a run
			list = List(next, id);
			await list.Vm.OnNavigatedTo(Assert.Single(Pages(next)).Parameter!);
			Assert.False(list.Vm.HasRememberOffer);
			list.Vm.RememberNetworkCommand.Execute(null);
			Assert.Empty(saved.TrustedNetworks);
			Assert.Empty(Assert.Single(Start().Settings.Servers).TrustedNetworks);
			Assert.Equal(Open, FluentFin.Helpers.SavedServerExtensions.SignInChoice(saved, CafeWifi).Url); // where the Jellyfin sign-in goes
			Assert.False(FluentFin.Helpers.SavedServerExtensions.SignInChoice(saved, CafeWifi).AskFirst);
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
			ServerAddressChoice.ForgetClosedOffers();
		}
	}

	/// <summary>
	/// The second review's Major: a held session REPLACED by a new sign-in. A server with no Silo address of its own and a
	/// kept session at an unencrypted home address, away from home; the same user signs in at Silo's https address with
	/// Remember me. The old session was ended on Silo with no server given, so the address rule found no server for its
	/// address, held nothing, and its token was posted to the home address from this network. Nothing goes there now.
	/// </summary>
	[Fact]
	public async Task AHeldSession_ReplacedByANewSignIn_IsNotEndedAtItsUnencryptedAddress()
	{
		const string id = "den-held-replaced";
		const string openSilo = "https://silo.den.example.org";
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = CafeWifi;
		try
		{
			Kept(Start(), id, "", names: []);
			var run = await NewRun(id);
			var saved = Assert.Single(run.Settings.Servers);
			Assert.True(run.Auth.SavedSignInHeld);
			Assert.Equal(0, _silo.Total);

			_silo.Live.Add("access-new");
			Assert.Null(await run.Auth.SignInToSilo(saved, Session(access: "access-new", refresh: "refresh-new") with { SiloUrl = openSilo }, "qa", remember: true));

			Assert.Equal("access-new", run.Silo.ReadSaved(Assert.Single(saved.Users))!.AccessToken); // replaced on this PC
			var urls = _silo.WentTo();

			Assert.DoesNotContain(urls, x => x.StartsWith(HomeSilo, StringComparison.OrdinalIgnoreCase)); // 0 requests to the old address
			Assert.DoesNotContain(_silo.Requests.ToList(), x => x.Bearer == "access-1");                  // and the old token went nowhere
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
			ServerAddressChoice.ForgetClosedOffers();
		}
	}

	/// <summary>
	/// The two saved shapes with NO network saved for the Silo address (only a public address was saved with the server): the
	/// server's own Silo address kept (added at Silo's address in 1.9.1 or 1.10, or signed in to Silo natively since 1.11),
	/// or dropped (a Jellyfin address typed for it since). Nothing on this PC says which network is the server's, so every
	/// network is asked about once, as a server saved with only a home address and no network is: the start sends nothing
	/// and says where to press; the row asks, naming the address the kept session goes to; nothing is sent before the yes;
	/// the yes signs in; the offer remembers the network only by its button; then the start there is silent, and another
	/// network is asked about. It was a dead end for the second shape.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AKeptSiloSession_WithNoNetworkSaved_IsAskedAbout_NothingIsSentBeforeTheYes_AndARememberedNetworkIsSilent(bool siloAddressSaved)
	{
		var id = "den-held-" + siloAddressSaved;
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = HomeWifi;
		try
		{
			Kept(Start(), id, siloAddressSaved ? HomeSilo : "", names: []);
			int Sent() => _silo.Total; // every request of any kind, to any address (nothing has signed in yet)

			// the start: held, nothing sent, and the list says which address and where to press
			var run = await NewRun(id);
			var saved = Assert.Single(run.Settings.Servers);
			Assert.True(run.Auth.SavedSignInHeld);
			Assert.False(run.Auth.NativeSignInNeeded);
			var (opened, notice) = Assert.Single(Pages(run));
			Assert.Equal(ServerList, opened);
			Assert.Equal(ServerAddressChoice.NotByItself("Den", HomeSilo), Assert.IsType<SetupNotice>(notice).Message);
			Assert.DoesNotContain("Add this server", run.Auth.SavedSignInProblem, StringComparison.Ordinal);
			Assert.Equal(0, Sent());

			// the row: the question names the Silo address; a double press is still the question; nothing is sent or asked
			var list = List(run, id);
			await list.Vm.OnNavigatedTo(notice!);
			Assert.Equal(ServerAddressChoice.NotByItself("Den", HomeSilo), list.Vm.ErrorMessage);
			Assert.False(list.Vm.HasRememberOffer);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage);
			Assert.False(ServerAddressChoice.Allowed(id, HomeWifi));
			Assert.Equal(0, Sent());
			Assert.Empty(list.AskedOfTheServer);
			Assert.Empty(list.Nav.Invocations);
			Assert.False(list.Vm.Silo.IsOpen);

			// the yes: the kept session goes on, and the shell opens (not a sign-in page)
			list.Now += TimeSpan.FromSeconds(2);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(1, list.Opened(Shell));
			Assert.Equal(0, list.Opened(Login));
			Assert.Equal("", list.Vm.ErrorMessage);
			Assert.Equal(1, _silo.Count("/api/v2/account/me"));
			Assert.Equal(ServerSessionKind.Silo, run.Client.Kind);
			Assert.Equal(HomeSilo, run.Client.BaseUrl);
			Assert.Empty(list.AskedOfTheServer);
			Assert.Empty(saved.TrustedNetworks);                            // nothing is remembered by a yes
			Assert.Equal(["HomeWifi"], Assert.Single(Start().Settings.Servers).ChosenNetwork); // noted for the offer, in the file
			Assert.Equal(siloAddressSaved ? HomeSilo : "", saved.SiloUrl);  // the server is as it was saved

			// the next start still holds it (only the button remembers), and the list offers, naming the same address
			var sent = _silo.SignIns();
			var second = await NewRun(id);
			saved = Assert.Single(second.Settings.Servers);
			Assert.True(second.Auth.SavedSignInHeld);
			Assert.Equal(sent, _silo.SignIns());
			list = List(second, id);
			await list.Vm.OnNavigatedTo(Assert.Single(Pages(second)).Parameter!);
			Assert.Equal(ServerAddressChoice.RememberOffer("Den", HomeSilo), list.Vm.RememberOffer);
			list.Vm.RememberNetworkCommand.Execute(null);
			Assert.Equal(ServerAddressChoice.Remembered("Den"), list.Vm.ErrorMessage);
			Assert.False(list.Vm.HasRememberOffer);
			Assert.Equal(["HomeWifi"], Assert.Single(Assert.Single(Start().Settings.Servers).TrustedNetworks));
			Assert.Equal(sent, _silo.SignIns());                                     // the button signs in to nothing
			Assert.Empty(list.Nav.Invocations);

			// remembered: the start there signs in by itself, for the address the session goes to
			var third = await NewRun(id);
			Assert.False(third.Auth.SavedSignInHeld);
			Assert.Equal(Shell, Assert.Single(Pages(third)).Page);
			Assert.True(_silo.SignIns() > sent);
			Assert.Equal(HomeSilo, third.Client.BaseUrl);

			// the laptop elsewhere: asked about again, nothing sent
			sent = _silo.SignIns();
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = CafeWifi;
			var away = await NewRun(id);
			Assert.True(away.Auth.SavedSignInHeld);
			Assert.Equal(ServerAddressChoice.NotByItself("Den", HomeSilo), away.Auth.SavedSignInProblem);
			list = List(away, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(Assert.Single(away.Settings.Servers));
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage);
			Assert.Equal(sent, _silo.SignIns());
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
			ServerAddressChoice.ForgetClosedOffers();
		}
	}

	/// <summary>
	/// The same two shapes on a network Windows gives only a general name, or none: asked each time (the question says why),
	/// nothing is sent before the yes, the yes signs in, and nothing is noted, offered or remembered.
	/// </summary>
	[Theory]
	[InlineData(true, "Network 2")]
	[InlineData(false, "Network 2")]
	[InlineData(true, null)]
	[InlineData(false, null)]
	public async Task AKeptSiloSession_OnANetworkWithNoNameOfItsOwn_IsAskedAboutEachTime(bool siloAddressSaved, string? name)
	{
		var id = $"den-general-{siloAddressSaved}-{name is null}";
		var here = new NetworkFacts(true, name is null ? [] : [name]);
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = here;
		try
		{
			Kept(Start(), id, siloAddressSaved ? HomeSilo : "", names: []);
			for (var start = 1; start <= 2; start++)
			{
				var sent = _silo.SignIns();
				var run = await NewRun(id);
				var saved = Assert.Single(run.Settings.Servers);
				Assert.True(run.Auth.SavedSignInHeld);
				var list = List(run, id);
				await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
				Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo) + ServerAddressChoice.AskEachTime(here), list.Vm.ErrorMessage);
				Assert.False(list.Vm.HasRememberOffer);
				Assert.Equal(sent, _silo.SignIns());

				list.Now += TimeSpan.FromSeconds(2);
				await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
				Assert.Equal(1, list.Opened(Shell));
				Assert.True(_silo.SignIns() > sent);
				Assert.Empty(saved.ChosenNetwork);
				Assert.Empty(saved.TrustedNetworks);
				list.Vm.ShowOffer();
				Assert.False(list.Vm.HasRememberOffer);
			}
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
		}
	}

	/// <summary>
	/// The shape whose Silo address was dropped, saved WITH its home network (a home Jellyfin address beside the public one).
	/// At home nothing changes from 1.21.1: the start goes on by itself, and the row opens the server's sign-in page with no
	/// question. Elsewhere the start is held and the row asks, naming the Silo address; the yes goes on with the kept session.
	/// </summary>
	[Fact]
	public async Task AKeptSiloSession_OfAServerSavedWithItsHomeNetwork_IsSilentAtHome_AndAskedAboutElsewhere()
	{
		const string id = "den-held-named";
		const string layer = "http://192.168.1.30:8096";
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = HomeWifi;
		try
		{
			Kept(Start(), id, "", names: ["HomeWifi"], local: layer);

			// at home: by itself, and the row as it always was
			var home = await NewRun(id);
			Assert.False(home.Auth.SavedSignInHeld);
			Assert.Equal(Shell, Assert.Single(Pages(home)).Page);
			Assert.Equal(1, _silo.Count("/api/v2/account/me"));
			var list = List(home, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(Assert.Single(home.Settings.Servers));
			Assert.Equal("", list.Vm.ErrorMessage);
			Assert.Equal([layer], list.AskedOfTheServer);
			Assert.Equal(1, list.Opened(Login));
			Assert.Equal(0, list.Opened(Shell));
			Assert.False(list.Vm.HasRememberOffer);
			Assert.Empty(Assert.Single(home.Settings.Servers).ChosenNetwork);

			// elsewhere: held, the row asks, nothing is sent before the yes
			var sent = _silo.SignIns();
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = CafeWifi;
			var away = await NewRun(id);
			var saved = Assert.Single(away.Settings.Servers);
			Assert.True(away.Auth.SavedSignInHeld);
			Assert.Equal(ServerAddressChoice.NotByItself("Den", HomeSilo), away.Auth.SavedSignInProblem);
			list = List(away, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage);
			Assert.Equal(sent, _silo.SignIns());
			Assert.Empty(list.AskedOfTheServer);

			list.Now += TimeSpan.FromSeconds(2);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(1, list.Opened(Shell));
			Assert.True(_silo.SignIns() > sent);
			Assert.Empty(saved.ChosenNetwork); // (the review's Major 2: the server has a public address and another home address: never offered, asked once a run)
			Assert.Equal(["HomeWifi"], saved.LocalNetworkNames); // home is still home

			// the yes holds for the run: the row opens what it opens at home, with no second question
			sent = _silo.SignIns();
			list = List(away, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal("", list.Vm.ErrorMessage);
			Assert.Equal(1, list.Opened(Login));
			Assert.Equal(sent, _silo.SignIns());
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
			ServerAddressChoice.ForgetClosedOffers();
		}
	}

	/// <summary>
	/// The row does only what it says. A server whose last sign-in is a Jellyfin one, with another person's kept Silo session
	/// beside it: the row still asks (that session, picked on the sign-in page, would be held with no other way to a yes),
	/// but the yes signs nobody in: the server's sign-in page opens, as the row always did. And a kept session Silo has ended
	/// opens that page too, never Silo's own sign-in at an empty address.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task TheYes_ForAKeptSiloSession_SignsInOnlyTheSignInTheRowStandsFor(bool anotherPersonIsLast)
	{
		var id = "den-held-other-" + anotherPersonIsLast;
		FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = CafeWifi;
		try
		{
			var first = Start();
			var entropy = first.LocalSettings.GetEntropyBytes();
			Kept(first, id, "", names: [], first: anotherPersonIsLast ? new SavedUser { Username = "sam", Token = "jf-token".Protect(entropy), Password = "".Protect(entropy) } : null);
			if (!anotherPersonIsLast)
			{
				_silo.Live.Clear(); // Silo ended the kept session
				_silo.RefreshStatus = HttpStatusCode.Unauthorized;
			}

			var run = Start();
			var saved = Assert.Single(run.Settings.Servers);
			var list = List(run, id);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);
			Assert.Equal(ServerAddressChoice.AskWords("Den", HomeSilo), list.Vm.ErrorMessage);
			Assert.Empty(_silo.Requests);

			list.Now += TimeSpan.FromSeconds(2);
			await list.Vm.OpenSavedServerCommand.ExecuteAsync(saved);

			Assert.Equal(1, list.Opened(Login));
			Assert.Equal(0, list.Opened(Shell));
			Assert.False(list.Vm.Silo.IsOpen);
			Assert.Equal([Open], list.AskedOfTheServer);
			if (anotherPersonIsLast)
			{
				Assert.Empty(_silo.Requests);                 // nobody's kept session was used
				run.Jellyfin.Verify(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>()), Times.Never);
			}
			else
			{
				Assert.Equal(1, _silo.Count("/api/v2/auth/refresh")); // (after the yes: asked, and Silo said the session ended)
				Assert.True(run.Auth.NativeSignInNeeded);
			}
		}
		finally
		{
			FluentFin.Helpers.SavedServerExtensions.NetworkForTests.Value = null;
			ServerAddressChoice.Forget(id);
		}
	}

	/// <summary>
	/// The review of f8d3c1e9 (Major): a Jellyfin address typed for a saved Silo server in this run, then a saved Silo
	/// entry picked: its kept session goes on at Silo's OWN address. That is no proof of the typed address: nothing of it
	/// is saved (it was: the address, this network as the server's own, and the Silo address cleared).
	/// </summary>
	[Fact]
	public async Task AKeptSessionGoingOn_AtSilosOwnAddress_IsNoProofOfATypedJellyfinAddress()
	{
		var (_, _) = await SignedInNatively();
		var run = Start();
		var server = Assert.Single(run.Settings.Servers);
		var now = FluentFin.Helpers.SavedServerExtensions.NetworkNow();
		ServerAddressChoice.Typed(server.Id, "http://192.168.1.77:8096", local: true, now); // (as the server list does for a typed address)
		try
		{
			Assert.True(await run.Auth.Authenticate(server, Assert.Single(server.Users)));

			Assert.Equal((Native, Native, ""), (server.SiloUrl, server.LocalUrl, server.PublicUrl));
			Assert.Equal([TestNetwork.Name], server.LocalNetworkNames);
			Assert.Null(ServerAddressChoice.TypedFor(server.Id, now)); // dropped: the sign-in was not the typed address's
			var saved = Assert.Single(Start().Settings.Servers);     // and in the file
			Assert.Equal((Native, Native), (saved.SiloUrl, saved.LocalUrl));
		}
		finally
		{
			ServerAddressChoice.Forget(server.Id);
		}
	}

	// ---- a new native sign-in

	[Fact]
	public async Task ANativeSignIn_IsTheSession_SilosClientTakesEveryCall_TheShellOpens_AndNothingIsAskedOfTheLayer()
	{
		var (run, server) = await SignedInNatively();

		Assert.Equal(ServerSessionKind.Silo, SessionInfo.Kind);
		Assert.Equal(ServerSessionKind.Silo, run.Client.Kind);
		Assert.Equal((Native, Main), (run.Client.BaseUrl, run.Client.UserId));
		Assert.Equal("", SessionInfo.AccessToken); // no token outside SiloSessions
		Assert.Equal(("Main", Main, false), (run.TitleBar.Object.User!.Name, run.TitleBar.Object.User.Id!.Value, run.TitleBar.Object.User.Policy!.IsAdministrator == true));
		Assert.Same(server, run.TitleBar.Object.CurrentServer);
		Assert.True(run.Silo.IsNative(HomeCache.FileKey(Native, Main)));
		Assert.NotNull(run.SiloClient.CatalogMap); // S2's catalog began with it
		Assert.Equal(Shell, Assert.Single(Pages(run)).Page);
		run.Jellyfin.Verify(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>()), Times.Never);
		Assert.Equal(("qa", true), run.Auth.CurrentSignIn!.Value);

		// saved: the server (once), one entry for the account, Silo's kind, its session protected
		var saved = Assert.Single(run.Settings.Servers);
		var user = Assert.Single(saved.Users);
		Assert.Equal(("qa", ServerSessionKind.Silo, "qa"), (user.Username, user.Kind, saved.LastUser));
		Assert.NotEmpty(user.Silo);
		Assert.DoesNotContain("access-1", Encoding.UTF8.GetString(user.Silo), StringComparison.Ordinal);
		Assert.True(SavedSignIns.CanSignIn(user));
		Assert.Empty(user.Token);
	}

	[Fact]
	public async Task RememberMeOff_KeepsNothing_AndTheNextStartSignsInAsNobody()
	{
		var (run, _) = await SignedInNatively(remember: false);
		Assert.Empty(Assert.Single(run.Settings.Servers).Users);
		Assert.Equal(("qa", false), run.Auth.CurrentSignIn!.Value);

		var next = await Restart();
		Assert.Equal(ServerList, Assert.Single(Pages(next)).Page);
		Assert.Equal(0, _silo.Count("/api/v2/account/me"));
	}

	[Fact]
	public async Task ARestart_GoesOnWithTheKeptSession_NoNewSignIn_AndTheProfilesFilesAreTheSame()
	{
		await SignedInNatively();

		var next = await Restart();

		Assert.Equal(Shell, Assert.Single(Pages(next)).Page);
		Assert.Equal(ServerSessionKind.Silo, next.Client.Kind);
		Assert.Equal((Native, Main), (next.Client.BaseUrl, next.Client.UserId));
		Assert.Equal(0, _silo.Count("/api/v2/auth/login"));
		Assert.Equal(1, _silo.Count("/api/v2/account/me")); // checked once, with the kept token
		Assert.True(next.Silo.IsNative(HomeCache.FileKey(Native, Main)));
		Assert.NotNull(next.SiloClient.CatalogMap); // a restored sign-in begins the catalog too
		next.Jellyfin.Verify(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>()), Times.Never);
	}

	// 1.11 (S10, S6's ask): the bridge's dispatcher plays through SiloClient.Plays; until a native sign-in sets it, every backend playback
	// call is unknown_op. A new sign-in, a restored one (a restart) and a profile switch each set it, as that profile; Sign out clears it
	[Fact]
	public async Task ThePlays_TheDispatcherUses_AreSetByANewARestoredAndASwitchedSignIn_AndClearedAtSignOut()
	{
		var (first, _) = await SignedInNatively();
		Assert.NotNull(first.SiloClient.Plays); // a new sign-in

		var next = await Restart();
		var restored = next.SiloClient.Plays;
		Assert.NotNull(restored); // a restored one
		Assert.Equal((Native, "p-main"), (restored!.Playback.Transport.BaseAddress, restored.Playback.Transport.ProfileId));

		Assert.True(await next.Auth.SwitchSiloProfile(new SiloProfile("p-kid", "Kid", HasPin: true, IsPrimary: false), "pin-proof"));
		Assert.NotNull(next.SiloClient.Plays); // a profile switch: its own plays, as the profile
		Assert.NotSame(restored, next.SiloClient.Plays);
		Assert.Equal("p-kid", next.SiloClient.Plays!.Playback.Transport.ProfileId);

		await next.Client.Logout(); // Sign out's last step
		Assert.Null(next.SiloClient.Plays);
	}

	[Fact]
	public async Task ARestart_RefreshesADueToken_AndTheRotatedPairIsInTheSettingsFile_BeforeAnythingElse()
	{
		var run = Start();
		var server = NativeServer();
		var due = Session() with { AccessIssued = DateTimeOffset.UtcNow.AddHours(-7), AccessExpires = DateTimeOffset.UtcNow.AddHours(1) }; // 87% of its life gone
		Assert.Null(await run.Auth.SignInToSilo(server, due, "qa", remember: true));

		var next = await Restart();

		Assert.Equal(Shell, Assert.Single(Pages(next)).Page);
		Assert.Equal(1, _silo.Refreshes);
		var third = Start(); // the file as written: the new pair (the old refresh token is spent)
		var kept = third.Silo.ReadSaved(Assert.Single(Assert.Single(third.Settings.Servers).Users))!;
		Assert.Equal(("access-2", "refresh-2", "acct-1"), (kept.AccessToken, kept.RefreshToken, kept.AccountId));
	}

	[Fact]
	public async Task ASessionSiloEnded_IsForgotten_AndTheStartAsksForSilosSignInOnce()
	{
		var run = Start();
		var due = Session() with { AccessIssued = DateTimeOffset.UtcNow.AddHours(-7), AccessExpires = DateTimeOffset.UtcNow.AddHours(1) };
		Assert.Null(await run.Auth.SignInToSilo(NativeServer(), due, "qa", remember: true));
		_silo.RefreshStatus = HttpStatusCode.Unauthorized;

		var next = await Restart();

		var (page, parameter) = Assert.Single(Pages(next));
		Assert.Equal(ServerList, page);
		var notice = Assert.IsType<SetupNotice>(parameter);
		Assert.True(notice.SiloSignIn);
		Assert.Equal(("qa", Native), (notice.Username, notice.Server!.SiloUrl));
		Assert.Equal(JellyfinAuthenticationService.NoLongerWorks(notice.Server), notice.Message);
		Assert.Empty(Assert.Single(Assert.Single(Start().Settings.Servers).Users).Silo); // forgotten: the next start sends nothing again
	}

	// ---- a 1.10 user signed in through Silo's layer

	private SavedServer Server110(Run run, bool withNativeSession, string? layerAddress = null)
	{
		var entropy = run.LocalSettings.GetEntropyBytes();
		var b0 = new SiloKept { SiloUrl = Native, AccessToken = "access-1", RefreshToken = "refresh-1", ProfileId = "p-kid", ProfileName = "Kid", AccessExpires = DateTimeOffset.UtcNow.AddHours(5) };
		var user = new SavedUser { Username = "qa#Kid", Password = "pw#1234".Protect(entropy), Token = "layer-token".Protect(entropy) };
		if (withNativeSession)
		{
			user.Silo = System.Text.Json.JsonSerializer.Serialize(b0).Protect(entropy); // B0's form: no account id, no issue time
		}

		// as 1.10 saved one added on this network at Silo's address: its own address the layer's (2a's handoff), Silo's kept beside it
		var server = new SavedServer
		{
			Id = "layer-server-id", DisplayName = "Den", LocalUrl = layerAddress ?? LayerAddress, LocalNetworkNames = [TestNetwork.Name],
			SiloUrl = Native, Users = [user], LastUser = "qa#Kid", LastSignIn = DateTimeOffset.UtcNow,
		};
		run.Settings.Servers.Add(server);
		run.Settings.SaveServerDetails();
		return server;
	}

	[Fact]
	public async Task A110SignInThroughTheLayer_BecomesNativeAtFirstStart_ItsFilesFound_ItsLayerSecretsDropped_NothingAskedOfTheLayer()
	{
		Server110(Start(), withNativeSession: true);

		var next = await Restart();

		Assert.Equal(Shell, Assert.Single(Pages(next)).Page);
		Assert.Equal(ServerSessionKind.Silo, next.Client.Kind);
		Assert.Equal((Native, Kid), (next.Client.BaseUrl, next.Client.UserId)); // the layer's user for qa#Kid is this same id
		Assert.Equal("Kid", next.TitleBar.Object.User!.Name);
		next.Jellyfin.Verify(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>()), Times.Never);
		// the profile's saved Home, index and collections: the 1.10 files were keyed by the layer's address and this user
		Assert.Equal(HomeCache.FileKey(LayerAddress, Kid), HomeCache.FileKey(Native, Kid));
		Assert.Equal(HomeCache.FileKey(LayerAddress, Kid), HomeCache.FileKey(next.Client.BaseUrl, next.Client.UserId));

		var saved = Start();
		var server = Assert.Single(saved.Settings.Servers);
		var user = Assert.Single(server.Users);
		Assert.Equal(("qa#Kid", ServerSessionKind.Silo), (user.Username, user.Kind)); // its name kept: its files' login
		Assert.Empty(user.Token);
		Assert.Empty(user.Password); // the review's Minor 5: 1.10.1 passes it by, sending nothing
		Assert.Equal(("layer-server-id", LayerAddress), (server.Id, server.LocalUrl)); // the server as it was
		Assert.Equal("acct-1", saved.Silo.ReadSaved(user)!.AccountId);
	}

	// the coordinator's rule (it replaced the review's Minor 6): the move-over asks the layer nothing, not even to end the 1.10 token
	[Fact]
	public async Task TheMoveOver_AsksTheLayerNothing()
	{
		using var layer = new HttpListener();
		var port = FreePort();
		var address = $"http://127.0.0.1:{port}";
		layer.Prefixes.Add(address + "/");
		layer.Start();
		var ended = new List<string>();
		var serving = Task.Run(async () =>
		{
			while (layer.IsListening)
			{
				HttpListenerContext context;
				try
				{
					context = await layer.GetContextAsync();
				}
				catch (Exception) when (!layer.IsListening)
				{
					return;
				}

				lock (ended)
				{
					ended.Add($"{context.Request.HttpMethod} {context.Request.Url!.AbsolutePath} {(context.Request.Headers["Authorization"] ?? "").Contains("layer-token", StringComparison.Ordinal)}");
				}

				context.Response.StatusCode = 204;
				context.Response.Close();
			}
		});
		Server110(Start(), withNativeSession: true, layerAddress: address);

		var next = await Restart();

		Assert.Equal(Shell, Assert.Single(Pages(next)).Page);
		await Task.Delay(500); // a request sent in the background would have arrived
		lock (ended)
		{
			Assert.Empty(ended);
		}

		Assert.Empty(Assert.Single(Assert.Single(Start().Settings.Servers).Users).Token); // dropped on this PC, unused
		layer.Stop();
	}

	private static int FreePort()
	{
		var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		return port;
	}

	// the review's Minor 8: a sign-in that fails keeps the session it would have replaced (it was ended first)
	[Fact]
	public async Task ANewSignInThatFails_KeepsTheSavedSessionItWouldReplace_AndOneThatWorks_EndsIt()
	{
		await SignedInNatively(); // "qa" kept with access-1
		var run = Start();
		var server = Assert.Single(run.Settings.Servers);
		_silo.Live.Add("access-new");
		run.TitleBar.SetupSet(x => x.User = It.IsAny<UserDto>()).Throws(new InvalidOperationException("the shell couldn't take the sign-in"));

		Assert.NotNull(await run.Auth.SignInToSilo(server, Session(access: "access-new", refresh: "refresh-new"), "qa", remember: true));
		Assert.DoesNotContain(_silo.Requests, x => x.Path == "/api/v2/auth/logout" && x.Bearer == "access-1"); // the old one lives

		var again = Start();
		var saved = Assert.Single(again.Settings.Servers);
		Assert.Null(await again.Auth.SignInToSilo(saved, Session(access: "access-new", refresh: "refresh-new"), "qa", remember: true));
		Assert.Single(_silo.Requests, x => x.Path == "/api/v2/auth/logout" && x.Bearer == "access-1"); // replaced, then ended
		Assert.Equal("access-new", again.Silo.ReadSaved(Assert.Single(saved.Users))!.AccessToken);
	}

	[Fact]
	public async Task A110SignInThroughTheLayer_WithNoNativeSession_IsAskedOnceForSilosSignIn_WithItsName()
	{
		Server110(Start(), withNativeSession: false);

		var next = await Restart();

		var (page, parameter) = Assert.Single(Pages(next));
		Assert.Equal(ServerList, page);
		var notice = Assert.IsType<SetupNotice>(parameter);
		Assert.True(notice.SiloSignIn);
		Assert.Equal("qa#Kid", notice.Username); // the panel picks that profile
		Assert.Equal("Nixie now signs in to Silo directly. Sign in to Den once more.", notice.Message);
		Assert.Empty(_silo.Requests);
		next.Jellyfin.Verify(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>()), Times.Never);
		Assert.True(next.Auth.NativeSignInNeeded);
		Assert.False(next.Auth.SavedSignInRefused);
	}

	[Fact]
	public void AServerAddedByItsLayerAddress_StaysAJellyfinOne()
	{
		var layerAdded = new SavedServer { LocalUrl = LayerAddress, LocalNetworkNames = [TestNetwork.Name], SiloUrl = "" };
		Assert.False(JellyfinAuthenticationService.IsSiloNative(layerAdded, new SavedUser { Username = "qa", Password = [1], Silo = [1] })); // B0's beside it: still Jellyfin
		Assert.True(JellyfinAuthenticationService.IsSiloNative(new SavedServer { SiloUrl = Native }, new SavedUser { Username = "qa", Password = [1] }));
		Assert.True(JellyfinAuthenticationService.IsSiloNative(layerAdded, new SavedUser { Username = "qa", Kind = ServerSessionKind.Silo }));
	}

	[Fact]
	public void TheSavedName_IsTheLayersNameOfTheProfilesUser()
	{
		Assert.Equal("qa", JellyfinAuthenticationService.SavedNameFor("qa", new SiloProfile("1", "Main", false, IsPrimary: true)));
		Assert.Equal("qa", JellyfinAuthenticationService.SavedNameFor(" qa ", new SiloProfile("2", "QA", false, IsPrimary: false))); // named like the account
		Assert.Equal("qa#Kid", JellyfinAuthenticationService.SavedNameFor("qa", new SiloProfile("3", " Kid ", true, IsPrimary: false)));
		Assert.Equal("qa", JellyfinAuthenticationService.SavedNameFor("qa", null));
	}

	// ---- a server switch moves to the right kind

	[Fact]
	public async Task AJellyfinSignInAfterANativeOne_RoutesToJellyfin_AndANativeOneAfterIt_BackToSilo()
	{
		var (run, server) = await SignedInNatively(remember: false);
		Assert.Equal(ServerSessionKind.Silo, run.Client.Kind);
		run.Jellyfin.Setup(x => x.Initialize(It.IsAny<string>(), It.IsAny<AuthenticationResult>())).Returns(Task.CompletedTask);
		run.Jellyfin.SetupGet(x => x.BaseUrl).Returns("http://jellyfin.test:8096");
		var jellyfinUser = Guid.NewGuid();
		run.Jellyfin.SetupGet(x => x.UserId).Returns(jellyfinUser);

		// what every Jellyfin sign-in ends with (a password, Quick Connect, a saved token)
		await run.Auth.FinishSignIn("http://jellyfin.test:8096", new AuthenticationResult { AccessToken = "jf-token", User = new UserDto { Id = jellyfinUser, Name = "alice" } });
		run.HomeCache.SignedIn("http://jellyfin.test:8096", jellyfinUser, "jf", "alice"); // the Jellyfin client's own (mocked here)

		Assert.Equal(ServerSessionKind.Jellyfin, SessionInfo.Kind);
		Assert.Equal(ServerSessionKind.Jellyfin, run.Client.Kind);
		Assert.Equal("http://jellyfin.test:8096", run.Client.BaseUrl);
		Assert.Null(run.SiloClient.CatalogMap); // the native catalog ended with the switch
		await Until(() => _silo.Count("/api/v2/auth/logout") == 1); // the native session was for the run only: ended
		Assert.False(run.Silo.IsNative(HomeCache.FileKey(Native, Main)));

		Assert.Null(await run.Auth.SignInToSilo(server, Session(access: "access-1"), "qa", remember: false));
		Assert.Equal(ServerSessionKind.Silo, run.Client.Kind);
		Assert.NotNull(run.SiloClient.CatalogMap);
		Assert.Equal(ServerSessionKind.Silo, SessionInfo.Kind);
	}

	private static async Task Until(Func<bool> condition)
	{
		for (var i = 0; i < 300 && !condition(); i++)
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	[Fact]
	public void TheSettingsWords_OnANativeSignIn_NeverSayJellyfin()
	{
		Assert.DoesNotContain("Jellyfin", FluentFin.Views.JellyfinSettings.SettingsPage.ServerPreferencesCaptionFor(ServerSessionKind.Silo, "Den"), StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("Jellyfin", FluentFin.Views.JellyfinSettings.SettingsPage.AutoPlayDescriptionFor(ServerSessionKind.Silo), StringComparison.OrdinalIgnoreCase);
		Assert.Contains("this PC", FluentFin.Views.JellyfinSettings.SettingsPage.ServerPreferencesCaptionFor(ServerSessionKind.Silo, "Den"), StringComparison.Ordinal);
		// a Jellyfin sign-in's words as before
		Assert.Equal("Saved to your account on Den, so other Jellyfin apps use them too. They choose each item's default audio and subtitles in every player.",
			FluentFin.Views.JellyfinSettings.SettingsPage.ServerPreferencesCaptionFor(ServerSessionKind.Jellyfin, "Den"));
		Assert.Equal("At the end of an episode, the next one plays after a 10-second countdown that Keep watching or Esc stops. Off: it waits for you. Other Jellyfin apps follow this too.",
			FluentFin.Views.JellyfinSettings.SettingsPage.AutoPlayDescriptionFor(ServerSessionKind.Jellyfin));
	}

	// ---- "update Nixie" in the shell (S2's signal)

	[Fact]
	public void TheShell_SaysUpdateNixie_OnceSiloAsksForIt_InPlainWords_WithTheWayToSettings()
	{
		Assert.False(FluentFin.Views.ShellPage.SiloUpgradeShown(raised: false, closed: false));
		Assert.True(FluentFin.Views.ShellPage.SiloUpgradeShown(raised: true, closed: false));
		Assert.False(FluentFin.Views.ShellPage.SiloUpgradeShown(raised: true, closed: true)); // closed: it stays closed this run

		var xaml = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "Views", "ShellPage.xaml")));
		var code = File.ReadAllText(FindUp(Path.Combine("ui", "FluentFin", "Views", "ShellPage.xaml.cs")));
		Assert.Contains("x:Name=\"SiloUpgradeBar\"", xaml);
		Assert.Contains("Click=\"OnSiloUpgradeSettingsClick\"", xaml);
		Assert.Contains("SiloUpgrade.Required += OnSiloUpgradeRequired;", code);
		Assert.Contains("SiloUpgradeBar.Message = SiloContract.UpdateNixieSignedIn;", code);
		Assert.Contains("Loaded += (_, _) => ShowSiloUpgrade();", code); // raised before the shell came: shown when it does
		Assert.DoesNotContain("jellyfin", SiloContract.UpdateNixieSignedIn, StringComparison.OrdinalIgnoreCase);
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

	// ---- Who's watching

	[Fact]
	public async Task SwitchingProfile_NeedsNoNewSignIn_TheShellOpensForTheProfile_AndTheOneSavedEntryActsAsIt()
	{
		var (run, _) = await SignedInNatively();
		var mainKey = HomeCache.FileKey(Native, Main);
		var mainCatalog = run.SiloClient.CatalogMap;

		Assert.True(await run.Auth.SwitchSiloProfile(new SiloProfile("p-kid", "Kid", HasPin: true, IsPrimary: false), "pin-proof"));
		Assert.NotNull(run.SiloClient.CatalogMap);
		Assert.NotSame(mainCatalog, run.SiloClient.CatalogMap); // begun again, as the profile

		Assert.Equal((Native, Kid), (run.Client.BaseUrl, run.Client.UserId));
		Assert.Equal("Kid", run.TitleBar.Object.User!.Name);
		Assert.False(run.Silo.IsNative(mainKey));
		Assert.True(run.Silo.IsNative(HomeCache.FileKey(Native, Kid)));
		Assert.Equal([Shell, Shell], Pages(run).Select(x => x.Page));
		// opened anew: an equal parameter (none) is "shown already" and never opens (NavigationService.ShowsAlready)
		Assert.IsType<ProfileSwitch>(Pages(run)[1].Parameter);
		Assert.False(NavigationService.ShowsAlready(typeof(ShellPageStandIn), null, typeof(ShellPageStandIn), Pages(run)[1].Parameter));
		Assert.True(NavigationService.ShowsAlready(typeof(ShellPageStandIn), null, typeof(ShellPageStandIn), null));
		Assert.Equal(0, _silo.Count("/api/v2/auth/login"));
		var user = Assert.Single(Assert.Single(Start().Settings.Servers).Users);
		var kept = Start().Silo.ReadSaved(user)!;
		Assert.Equal(("p-kid", "pin-proof", "access-1"), (kept.ProfileId, kept.ProfileToken, kept.AccessToken)); // the same session

		// the next start goes on as the profile last used
		var next = await Restart();
		Assert.Equal(Kid, next.Client.UserId);
	}

	[Fact]
	public async Task SwitchingProfile_OnAJellyfinSignIn_DoesNothing()
	{
		var run = Start();
		Assert.False(await run.Auth.SwitchSiloProfile(new SiloProfile("p-kid", "Kid", false, false), null));
		Assert.Empty(Pages(run));
	}

	// ---- the title bar

	private static TitleBarViewModel TitleBar(Run run, SavedServer server, string name)
	{
		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.Events).Returns(Observable.Never<BridgeEvent>());
		backend.Setup(x => x.PlaybackInterrupted).Returns(Observable.Never<MpvInterruptedPlayback>());
		var playback = new MpvPlaybackService(backend.Object, run.Client, NullLogger<MpvPlaybackService>.Instance);
		return new TitleBarViewModel(Mock.Of<INavigationService>(), run.Setup.Object, Mock.Of<INavigationViewService>(), run.Client, playback, run.Settings, run.Silo)
		{
			LibmpvUnavailable = () => null,
			User = new UserDto { Name = name, Id = run.Client.UserId },
			CurrentServer = server,
			Authentication = () => run.Auth,
		};
	}

	[Fact]
	public async Task SwitchProfile_IsInTheAccountMenu_OnANativeSignInOnly()
	{
		var (run, server) = await SignedInNatively();
		Assert.True(TitleBar(run, server, "Main").IsProfileSwitchShown);

		var jellyfin = Start();
		using var kind = SessionInfo.KindForTests(ServerSessionKind.Jellyfin);
		Assert.False(TitleBar(jellyfin, new SavedServer { LocalUrl = LayerAddress, LocalNetworkNames = [TestNetwork.Name] }, "qa").IsProfileSwitchShown);
	}

	[Fact]
	public async Task SwitchProfile_FromTheMenu_PicksInWhosWatching_ThenSwitches_AndCancelChangesNothing()
	{
		var (run, server) = await SignedInNatively();
		var bar = TitleBar(run, server, "Main");
		SiloProfilePickerViewModel? shown = null;
		bar.ChooseProfile = picker =>
		{
			shown = picker;
			return Task.FromResult<SiloProfilePick?>(null); // Cancel
		};

		await bar.SwitchProfileCommand.ExecuteAsync(null);
		Assert.NotNull(shown);
		Assert.Equal(Main, run.Client.UserId);

		bar.ChooseProfile = async picker =>
		{
			Assert.True(await picker.LoadAsync());
			Assert.Equal(["Main, in use", "Kid, PIN"], picker.Profiles.Select(x => x.Label));
			picker.Selected = picker.Profiles[1];
			picker.Pin = "1234";
			return new SiloProfilePick(picker.Selected.Profile, "pin-proof");
		};
		await bar.SwitchProfileCommand.ExecuteAsync(null);

		Assert.Equal(Kid, run.Client.UserId);
		Assert.False(bar.IsSigningOut);
	}

	// 1.11 (S10): the profile's open native plays are stopped as that profile before the switch (after it, its session acts as another
	// profile, and a play left open is ended by Silo 45 s later at an older spot)
	[Fact]
	public async Task SwitchProfile_StopsTheProfilesOpenNativePlays_BeforeTheSwitch()
	{
		var (run, server) = await SignedInNatively();
		var fake = new FluentFin.Core.Tests.SiloPlaybackFake();
		var plays = run.SiloClient.BeginPlayback(new SiloApiTransport(new SiloApi(new HttpClient(fake), FluentFin.Core.Tests.SiloPlaybackFake.Base), "token", FluentFin.Core.Tests.SiloPlaybackFake.Profile));
		var session = (await plays.PlayInfoAsync(FluentFin.Core.Tests.SiloPlaybackFake.Item, new SiloPlayOptions { Player = SiloPlayer.Flyleaf })).Session!;
		int? openAtSwitch = null;
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.SwitchSiloProfile(It.IsAny<SiloProfile>(), It.IsAny<string?>())).Callback(() => openAtSwitch = plays.Open.Count).ReturnsAsync(true);
		var backend = new Mock<IMpvBackend>();
		backend.Setup(x => x.Events).Returns(Observable.Never<BridgeEvent>());
		backend.Setup(x => x.PlaybackInterrupted).Returns(Observable.Never<MpvInterruptedPlayback>());
		var playback = new MpvPlaybackService(backend.Object, run.Client, NullLogger<MpvPlaybackService>.Instance);
		var bar = new TitleBarViewModel(Mock.Of<INavigationService>(), run.Setup.Object, Mock.Of<INavigationViewService>(), run.Client, playback, run.Settings, run.Silo, run.SiloClient)
		{
			LibmpvUnavailable = () => null,
			User = new UserDto { Name = "Main", Id = run.Client.UserId },
			CurrentServer = server,
			Authentication = () => auth.Object,
			ChooseProfile = _ => Task.FromResult<SiloProfilePick?>(new SiloProfilePick(new SiloProfile("p-kid", "Kid", HasPin: false, IsPrimary: false), null)),
		};

		await bar.SwitchProfileCommand.ExecuteAsync(null);

		Assert.Equal(0, openAtSwitch);
		Assert.Single(fake.To("DELETE", "/playback/" + session.SessionId));
	}

	[Fact]
	public async Task SignOut_OfANativeSignIn_EndsItsSession_AndForgetsTheAccountsEntry_ByItsSavedName()
	{
		var (run, server) = await SignedInNatively();
		var bar = TitleBar(run, server, "Main"); // the profile shown is not the entry's name

		await bar.Logout();

		Assert.Equal("access-1", Assert.Single(_silo.Requests, x => x.Path == "/api/v2/auth/logout").Bearer);
		Assert.Empty(server.Users);
		Assert.False(run.Silo.IsNative(HomeCache.FileKey(Native, Main)));
		Assert.Null(run.SiloClient.CatalogMap);
		Assert.Equal(ServerList, Pages(run).Last().Page);

		var next = await Restart();
		Assert.Equal(ServerList, Assert.Single(Pages(next)).Page); // signed out stays signed out
	}

	[Fact]
	public async Task SwitchUser_OnANativeSignIn_OpensSilosOwnSignIn_AndKeepsTheSessionForSwitchingBack()
	{
		var (run, server) = await SignedInNatively();
		var bar = TitleBar(run, server, "Main");

		await bar.SwitchUser();

		var notice = Assert.IsType<SetupNotice>(Pages(run).Last().Parameter);
		Assert.Equal(ServerList, Pages(run).Last().Page);
		Assert.True(notice.SiloSignIn);
		Assert.Equal("", notice.Username);
		Assert.Same(server, notice.Server);
		Assert.Empty(_silo.Requests.Where(x => x.Path == "/api/v2/auth/logout"));
		Assert.NotEmpty(Assert.Single(server.Users).Silo);
	}

	[Fact]
	public async Task SignInAgain_OnANativeSignIn_GoesOnWithItsKeptSession()
	{
		var (run, server) = await SignedInNatively();
		var bar = TitleBar(run, server, "Main");

		Assert.True(await bar.SignInAgain(run.Auth));
		Assert.Equal(1, _silo.Count("/api/v2/account/me"));

		_silo.RefreshStatus = HttpStatusCode.Unauthorized;
		_silo.Live.Clear(); // Silo ended it
		Assert.False(await bar.SignInAgain(run.Auth));
		var notice = Assert.IsType<SetupNotice>(Pages(run).Last().Parameter);
		Assert.True(notice.SiloSignIn);
		Assert.Equal("qa", notice.Username);
	}

	// the review's Major 2: Silo refused the refresh, so the session is gone before the pages offer Sign in again: it still opens
	// Silo's own sign-in, with the saved entry's name (it opened the Jellyfin sign-in page with the profile's name)
	[Fact]
	public async Task SignInAgain_AfterSiloEndedTheSession_OpensSilosSignIn_WithTheSavedName()
	{
		var run = Start();
		var server = NativeServer();
		var kid = SiloKept.From(Native, new SiloSession("access-1", "refresh-1", 28800) { AccountId = "acct-1" }, "p-kid", "pin-proof", "Kid", DateTimeOffset.UtcNow)
			with { AccessIssued = DateTimeOffset.UtcNow.AddHours(-7), AccessExpires = DateTimeOffset.UtcNow.AddHours(1) }; // due
		Assert.Null(await run.Auth.SignInToSilo(server, kid, "qa#Kid", remember: true));
		var bar = TitleBar(run, server, "Kid");
		_silo.RefreshStatus = HttpStatusCode.Unauthorized;
		try
		{
			await Assert.ThrowsAsync<SiloException>(() => run.SiloClient.GetJsonAsync("/api/v2/user/libraries")); // the refresh refused: ended
			Assert.False(run.Silo.IsNative(HomeCache.FileKey(Native, Kid)));

			Assert.False(await bar.SignInAgain(run.Auth));

			var (page, parameter) = Pages(run).Last();
			Assert.Equal(ServerList, page);
			var notice = Assert.IsType<SetupNotice>(parameter);
			Assert.True(notice.SiloSignIn);
			Assert.Equal("qa#Kid", notice.Username);
			Assert.Same(server, notice.Server);
		}
		finally
		{
			SignInState.SignedIn(); // the refused refresh ended the sign-in (static)
		}
	}

	// ---- the server list: a saved Silo server

	[Fact]
	public async Task ASavedSiloServer_GoesOnWithItsKeptSession_FromTheList()
	{
		var (first, server) = await SignedInNatively();
		var run = Start();
		var nav = new Mock<INavigationService>();
		var page = new SelectServerViewModel(run.Settings, nav.Object, run.HomeCache, run.Auth) { NetworkNames = () => [] };

		await page.OpenSavedServerCommand.ExecuteAsync(Assert.Single(run.Settings.Servers));

		nav.Verify(x => x.NavigateTo(Shell, null, false), Times.Once);
		Assert.False(page.Silo.IsOpen);
		Assert.Equal(ServerSessionKind.Silo, run.Client.Kind);
		_ = first;
		_ = server;
	}

	[Fact]
	public async Task ASavedSiloServer_WhoseSessionEnded_OpensSilosSignIn_WithTheNameAndWhy()
	{
		await SignedInNatively();
		_silo.Live.Clear();
		_silo.RefreshStatus = HttpStatusCode.Unauthorized;
		var run = Start();
		var nav = new Mock<INavigationService>();
		var page = new SelectServerViewModel(run.Settings, nav.Object, run.HomeCache, run.Auth) { NetworkNames = () => [] };

		await page.OpenSavedServerCommand.ExecuteAsync(Assert.Single(run.Settings.Servers));

		Assert.True(page.Silo.IsOpen);
		Assert.Equal((Native, "qa", true), (page.Silo.SiloAddress, page.Silo.Username, page.Silo.RememberMe));
		Assert.Equal("The saved sign-in to Den no longer works. Sign in again.", page.Silo.ErrorMessage);
		nav.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);
	}

	[Fact]
	public void TheStartsNotice_OpensSilosSignInOnTheServerPage()
	{
		var run = Start();
		var page = new SelectServerViewModel(run.Settings, Mock.Of<INavigationService>(), run.HomeCache, run.Auth) { NetworkNames = () => [] };
		var server = NativeServer();

		page.OnNavigatedTo(new SetupNotice("Nixie now signs in to Silo directly. Sign in to Den once more.", server, "qa#Kid") { SiloSignIn = true });

		Assert.True(page.Silo.IsOpen);
		Assert.Equal(("qa#Kid", "Nixie now signs in to Silo directly. Sign in to Den once more."), (page.Silo.Username, page.Silo.ErrorMessage));
		Assert.False(page.HasError); // said once, in the panel
	}

	// ---- Who's watching's own rules

	[Fact]
	public async Task WhosWatching_ChecksAPinOncePerPress_SaysAWrongOneAndALock_AndTheProfileInUseChangesNothing()
	{
		var (run, _) = await SignedInNatively();
		var key = HomeCache.FileKey(Native, Main);
		var picker = new SiloProfilePickerViewModel(run.Silo, key, "p-main");
		Assert.True(await picker.LoadAsync());
		Assert.Equal("Main, in use", picker.Selected!.Label);
		Assert.False(picker.ShowPin);
		Assert.Null(await picker.ConfirmAsync()); // the profile in use: nothing to switch
		Assert.False(picker.HasError);

		picker.Selected = picker.Profiles[1];
		Assert.True(picker.ShowPin);
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal(SiloProfilePickerViewModel.EnterPin, picker.ErrorMessage);
		Assert.Equal(0, _silo.Count("/api/v2/profiles/p-kid/verify-pin")); // nothing sent without a PIN

		picker.Pin = "0000";
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal(SiloSignInViewModel.WrongPin, picker.ErrorMessage);
		Assert.Equal("", picker.Pin); // gone from the box
		Assert.Equal(1, _silo.Count("/api/v2/profiles/p-kid/verify-pin")); // once, never again by itself

		_silo.PinLocked = true;
		picker.Pin = "1234";
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal(SiloSignInViewModel.PinLocked(TimeSpan.FromMinutes(5)), picker.ErrorMessage);
		Assert.Equal(2, _silo.Count("/api/v2/profiles/p-kid/verify-pin"));

		_silo.PinLocked = false;
		picker.Pin = "1234";
		var pick = await picker.ConfirmAsync();
		Assert.Equal(("p-kid", "pin-proof"), (pick!.Profile.Id, pick.ProfileToken));
		Assert.DoesNotContain("pin-proof", pick.ToString(), StringComparison.Ordinal);
		Assert.Null(Assert.Single(_silo.Requests, x => x.Path == "/api/v2/profiles").Profile); // the account's route, no profile headers
	}

	/// <summary>
	/// 1.21.1 (S1): a PIN profile whose proof Silo stops taking was stuck on every page: Who's watching showed no PIN box for the
	/// profile in use and did nothing on Continue. With the refusal noted, it asks for that profile's PIN in place, and the
	/// profile goes on with the new proof. Nobody is signed out on the way.
	/// </summary>
	[Fact]
	public async Task WhosWatching_AsksForThePinOfTheProfileInUse_WhenSiloNoLongerTakesItsProof()
	{
		var (run, server) = await SignedInNatively();
		var kid = new SiloProfile("p-kid", "Kid", HasPin: true, IsPrimary: false);
		Assert.True(await run.Auth.SwitchSiloProfile(kid, "pin-proof"));
		var key = HomeCache.FileKey(Native, Kid);
		_silo.ProofChecked = true;

		// the proof still taken: the profile in use has no PIN box, as before
		(await run.Silo.GetAsync(key, "/api/v2/catalog?limit=1")).Dispose();
		var before = new SiloProfilePickerViewModel(run.Silo, key, "p-kid");
		Assert.True(await before.LoadAsync());
		Assert.Equal("Kid, PIN, in use", before.Selected!.Label);
		Assert.False(before.ShowPin);
		Assert.False(before.HasError);
		Assert.Null(await before.ConfirmAsync());

		// Silo stops taking it (expired, revoked)
		_silo.Proof = "pin-proof-2";
		await Assert.ThrowsAsync<SiloException>(() => run.Silo.GetAsync(key, "/api/v2/catalog?limit=1"));
		Assert.True(run.Silo.ProofRefused(key));

		var picker = new SiloProfilePickerViewModel(run.Silo, key, "p-kid");
		Assert.True(await picker.LoadAsync());
		Assert.Equal("Kid, PIN, in use", picker.Selected!.Label);
		Assert.True(picker.ShowPin);
		Assert.Equal(SiloProfilePickerViewModel.PinAgain, picker.ErrorMessage);
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal(SiloProfilePickerViewModel.EnterPin, picker.ErrorMessage);
		picker.Pin = "0000";
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal(SiloSignInViewModel.WrongPin, picker.ErrorMessage);
		picker.Pin = "1234";
		var pick = await picker.ConfirmAsync();
		Assert.Equal(("p-kid", "pin-proof-2"), (pick!.Profile.Id, pick.ProfileToken));

		// the same profile with the new proof: the pages load again, and the PIN box is gone
		Assert.True(await run.Auth.SwitchSiloProfile(pick.Profile, pick.ProfileToken));
		Assert.False(run.Silo.ProofRefused(key));
		(await run.Silo.GetAsync(key, "/api/v2/catalog?limit=1")).Dispose();
		Assert.False(new SiloProfilePickerViewModel(run.Silo, key, "p-kid").ShowPin);

		// nobody was signed out, and the saved sign-in is still there
		Assert.Equal(0, _silo.Count("/api/v2/auth/logout"));
		Assert.True(run.Silo.IsNative(key));
		Assert.NotEmpty(Assert.Single(server.Users).Silo);
	}

	/// <summary>
	/// 1.12.3 (QOL pass 2, item 4): Who's watching says why a PIN didn't open the profile, and what to try: a wrong one names the
	/// lockout that comes next; Silo too busy to check (503) is not a lockout (it said "locked" for both); then the right PIN.
	/// </summary>
	[Fact]
	public async Task WhosWatching_ABusySilo_IsNotALockout_AndAWrongPinSaysWhatComesNext()
	{
		var (run, _) = await SignedInNatively();
		var picker = new SiloProfilePickerViewModel(run.Silo, HomeCache.FileKey(Native, Main), "p-main");
		Assert.True(await picker.LoadAsync());
		picker.Selected = picker.Profiles[1];

		picker.Pin = "0000";
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal("That PIN isn't right. Check it and try again, or pick another profile. Five wrong PINs within five minutes lock this profile for five minutes.", picker.ErrorMessage);

		_silo.PinBusy = true;
		picker.Pin = "1234";
		Assert.Null(await picker.ConfirmAsync());
		Assert.Equal("Silo was too busy to check the PIN just now. Try again in about 20 seconds.", picker.ErrorMessage);
		Assert.DoesNotContain("locked", picker.ErrorMessage, StringComparison.OrdinalIgnoreCase);
		Assert.Equal("", picker.Pin);
		Assert.Equal(2, _silo.Count("/api/v2/profiles/p-kid/verify-pin")); // once a press, never again by itself

		_silo.PinBusy = false;
		picker.Pin = "1234";
		var pick = await picker.ConfirmAsync();
		Assert.Equal("p-kid", pick!.Profile.Id);
		Assert.False(picker.HasError);
	}

	[Fact]
	public void WhosWatching_WordsAreSilos_NeverJellyfinsNorAdminAdvice()
	{
		foreach (var words in new[] { SiloProfilePickerViewModel.NoneListed, SiloProfilePickerViewModel.EnterPin, Dialogs.SiloProfileDialog.Title,
			SiloSignInViewModel.PinLocked(TimeSpan.FromSeconds(30)), SiloSignInViewModel.PinLocked(null), SiloSignInViewModel.WrongPin,
			SiloSignInViewModel.PinCheckBusy(TimeSpan.FromSeconds(20)), SiloSignInViewModel.PinCheckBusy(TimeSpan.FromMinutes(2)), SiloSignInViewModel.PinCheckBusy(null) })
		{
			Assert.DoesNotContain("jellyfin", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("your server", words, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("admin", words, StringComparison.OrdinalIgnoreCase);
		}

		Assert.Equal("Who's watching?", Dialogs.SiloProfileDialog.Title);
		Assert.Equal("Too many wrong PINs. This profile is locked for about 1 minute; try again then, or pick another profile.", SiloSignInViewModel.PinLocked(TimeSpan.FromSeconds(30)));
		Assert.Equal("Silo was too busy to check the PIN just now. Try again in about 2 minutes.", SiloSignInViewModel.PinCheckBusy(TimeSpan.FromMinutes(2)));
		Assert.Equal("Silo was too busy to check the PIN just now. Wait a moment, then try again.", SiloSignInViewModel.PinCheckBusy(null));
		Assert.Equal(SiloSignInViewModel.PinLocked(TimeSpan.FromMinutes(5)), SiloSignInViewModel.PinRefused(new SiloException(SiloFailure.Busy, 429, TimeSpan.FromMinutes(5))));
		Assert.Equal(SiloSignInViewModel.PinCheckBusy(TimeSpan.FromSeconds(20)), SiloSignInViewModel.PinRefused(new SiloException(SiloFailure.Busy, 503, TimeSpan.FromSeconds(20))));
	}
}

/// <summary>A page type for the navigation's rule (the shell's own page can't be made outside WinUI).</summary>
internal sealed class ShellPageStandIn;
