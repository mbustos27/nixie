using System.Collections.ObjectModel;
using System.Net;
using System.Text;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Plugins.Jellyseer;
using FluentFin.Plugins.Jellyseer.ViewModels;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Requests (Jellyseerr) posts the Jellyfin user name and password to the Jellyseerr address when it opens, and every later
/// request carries the session. With an unencrypted address that isn't this PC, on a network not remembered for that
/// address, NOTHING is sent: the page asks, and the person's press is the yes (<see cref="JellyseerrAsk"/>). Everything here
/// goes through a handler of this test: no request leaves this process.
/// </summary>
[Collection(FluentFin.Tests.Mpv.AloneCollection.Name)]
public sealed class JellyseerrAskTests : IDisposable
{
	private const string Server = "7a7a7a7a7a7a7a7a7a7a7a7a7a7a7a7a";
	private const string Lan = "http://192.168.1.60:5055";
	private static readonly NetworkFacts Home = new(true, ["HomeWifi"]);
	private static readonly NetworkFacts Cafe = new(true, ["CafeWifi"]);

	private readonly JellyseerOptions? _options = JellyseerOptions.Current;
	private readonly string _serverId = SessionInfo.ServerId;
	private readonly SavedUser _user = SessionInfo.CurrentUserCrendentials;
	private readonly Func<NetworkFacts> _network = JellyseerClient.Network;
	private readonly Handler _handler = new();
	private readonly byte[] _entropy = [1, 2, 3, 4];
	private NetworkFacts _now = Cafe;
	private int _saves;

	static JellyseerrAskTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public JellyseerrAskTests()
	{
		SessionInfo.ServerId = Server;
		SessionInfo.CurrentUserCrendentials = new SavedUser { Username = "sam", Password = "a-password-of-this-test".Protect(_entropy) };
		JellyseerOptions.Current = new JellyseerOptions { Save = () => _saves++, ServerMapping = { [Server] = Lan } };
		JellyseerClient.Network = () => _now;
	}

	public void Dispose()
	{
		foreach (var url in new[] { Lan, "http://192.168.1.61:5055", "https://requests.example", "http://localhost:5055" })
		{
			ServerAddressChoice.Forget(JellyseerrAsk.KeyOf(url));
		}

		JellyseerClient.Network = _network;
		JellyseerOptions.Current = _options!;
		SessionInfo.ServerId = _serverId;
		SessionInfo.CurrentUserCrendentials = _user;
		_handler.Dispose();
	}

	/// <summary>Jellyseerr as these requests need it; every request that arrives is kept.</summary>
	private sealed class Handler : HttpMessageHandler
	{
		public List<string> Arrived { get; } = [];

		public HttpStatusCode SignIn { get; set; } = HttpStatusCode.OK;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			Arrived.Add($"{request.Method} {request.RequestUri.GetLeftPart(UriPartial.Authority)}{path}");
			var (status, body) = path.EndsWith("/auth/jellyfin", StringComparison.Ordinal)
				? (SignIn, SignIn == HttpStatusCode.OK ? """{"id":1}""" : """{"message":"no"}""")
				: (HttpStatusCode.OK, """{"results":[]}""");
			return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
		}
	}

	private JellyseerClient Client()
	{
		var settings = new Mock<ILocalSettingsService>();
		settings.Setup(x => x.GetEntropyBytes()).Returns(_entropy);
		return new JellyseerClient(settings.Object)
		{
			CreateAdapter = url => new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: new HttpClient(_handler, disposeHandler: false))
			{
				BaseUrl = url.TrimEnd('/') + "/api/v1/",
			},
		};
	}

	// a request as Jellyseerr sends one (the generated model's ids are set only by its reader)
	private static FluentFin.Plugins.Jellyseer.Models.MediaRequest ARequest()
	{
		var request = new FluentFin.Plugins.Jellyseer.Models.MediaRequest { Media = new() };
		typeof(FluentFin.Plugins.Jellyseer.Models.MediaRequest).GetProperty("Id")!.SetValue(request, 4d);
		typeof(FluentFin.Plugins.Jellyseer.Models.MediaInfo).GetProperty("TmdbId")!.SetValue(request.Media, 550d);
		Assert.Equal((4d, 550d), (request.Id, request.Media!.TmdbId));
		return request;
	}

	private static List<List<string>>? Remembered(string url) =>
		JellyseerOptions.Current.RememberedNetworks.TryGetValue(JellyseerrAsk.Normal(url), out var networks) ? networks : null;

	// a new run of the app: this run's yes is gone; what was saved stays
	private JellyseerClient NewRun(string url = Lan)
	{
		ServerAddressChoice.Forget(JellyseerrAsk.KeyOf(url));
		return Client();
	}

	[Fact]
	public async Task OnANetworkNotRememberedForTheAddress_NothingIsSent_AndThePageAsks()
	{
		var client = Client();
		var vm = new JellyseerDashboardViewModel(client);

		await vm.OnNavigatedTo(null!);

		Assert.True(vm.HasServer);
		Assert.True(vm.HasAsk);
		Assert.Equal("Sign in to Jellyseerr at http://192.168.1.60:5055 on this network? It isn't encrypted, so only do this on a network you trust.", vm.AskLine);
		Assert.Equal("Sign in", JellyseerrAsk.Button);
		Assert.False(vm.HasAskError);
		Assert.Empty(vm.Requests);

		// nor by any other way in: the sign-in, the list, an answer to a request, a title's details
		Assert.False(await client.Login());
		Assert.Null(await client.GetRequests());
		var request = ARequest();
		Assert.Null(await client.ApproveRequest(request));
		Assert.Null(await client.DeclineRequest(request));
		Assert.Null(await client.GetMovieDetails(request));
		Assert.Null(await client.GetSeriesDetails(request));

		Assert.Empty(_handler.Arrived);
		Assert.Null(Remembered(Lan));
		Assert.Equal(0, _saves);
	}

	[Fact]
	public async Task ThePress_SignsIn_AndOnlyThen_TheNetworkIsRememberedForTheAddress()
	{
		var vm = new JellyseerDashboardViewModel(Client());
		await vm.OnNavigatedTo(null!);
		Assert.Empty(_handler.Arrived);

		await vm.SignInCommand.ExecuteAsync(null);

		Assert.Equal([$"POST {Lan}/api/v1/auth/jellyfin", $"GET {Lan}/api/v1/request"], _handler.Arrived);
		Assert.False(vm.HasAsk);
		Assert.False(vm.HasAskError);
		Assert.Equal(["CafeWifi"], Assert.Single(Remembered(Lan)!));
		Assert.Equal(1, _saves);

		// the next run, on that network: no question, Requests signs in by itself
		_handler.Arrived.Clear();
		var again = new JellyseerDashboardViewModel(NewRun());
		await again.OnNavigatedTo(null!);
		Assert.False(again.HasAsk);
		Assert.Equal(2, _handler.Arrived.Count);
		Assert.Equal(1, _saves);

		// and on another network it asks, and sends nothing
		_handler.Arrived.Clear();
		_now = Home;
		var elsewhere = new JellyseerDashboardViewModel(NewRun());
		await elsewhere.OnNavigatedTo(null!);
		Assert.True(elsewhere.HasAsk);
		Assert.Empty(_handler.Arrived);
		Assert.Single(Remembered(Lan)!);
	}

	[Fact]
	public async Task ASignInThatFails_RemembersNothing_AndStillAsks()
	{
		_handler.SignIn = HttpStatusCode.Unauthorized;
		var client = Client();
		var vm = new JellyseerDashboardViewModel(client);
		await vm.OnNavigatedTo(null!);

		await vm.SignInCommand.ExecuteAsync(null);

		Assert.Equal([$"POST {Lan}/api/v1/auth/jellyfin"], _handler.Arrived); // (the person's press: the one sign-in, nothing after it)
		Assert.Equal("Couldn't sign in to Jellyseerr at http://192.168.1.60:5055. Check the address, then try again.", vm.AskError);
		Assert.True(vm.HasAsk);
		Assert.Null(Remembered(Lan));
		Assert.False(ServerAddressChoice.Allowed(JellyseerrAsk.KeyOf(Lan), Cafe));
		Assert.Equal(0, _saves);
		Assert.NotNull(client.Question);
		Assert.Null(await client.GetRequests());
		Assert.Single(_handler.Arrived);
	}

	[Theory]
	[InlineData("https://requests.example")]
	[InlineData("http://localhost:5055")]
	[InlineData("http://127.0.0.1:5055")]
	[InlineData("http://[::1]:5055")]
	public async Task AnEncryptedAddress_OrThisPcsOwn_IsNeverAskedAbout_AndRemembersNothing(string url)
	{
		JellyseerOptions.Current.ServerMapping[Server] = url;
		_now = new NetworkFacts(false, []);                      // whatever the network
		var client = Client();
		var vm = new JellyseerDashboardViewModel(client);

		await vm.OnNavigatedTo(null!);

		Assert.Null(client.Question);
		Assert.False(vm.HasAsk);
		Assert.Equal(2, _handler.Arrived.Count);
		Assert.Empty(JellyseerOptions.Current.RememberedNetworks);
		Assert.Equal(0, _saves);
	}

	[Fact]
	public async Task ConnectingAnAddressInTheForm_IsThePersonsOwnAct_RememberedOnceItWorked_AndNotWhenItFailed()
	{
		JellyseerOptions.Current.ServerMapping.Clear();
		const string typed = "http://192.168.1.61:5055";
		var vm = new JellyseerDashboardViewModel(Client());

		// a failed one: the address is not kept (as before), and no network is remembered for it
		_handler.SignIn = HttpStatusCode.Unauthorized;
		await Assert.ThrowsAnyAsync<Exception>(() => vm.SetServerUrlCommand.ExecuteAsync(typed));
		Assert.Single(_handler.Arrived);
		Assert.Null(JellyseerrEntry.Address(JellyseerOptions.Current, Server));
		Assert.Empty(JellyseerOptions.Current.RememberedNetworks);
		Assert.False(ServerAddressChoice.Allowed(JellyseerrAsk.KeyOf(typed), Cafe));

		// one that works: kept, and this network remembered for it; the next run asks nothing here
		_handler.SignIn = HttpStatusCode.OK;
		_handler.Arrived.Clear();
		await vm.SetServerUrlCommand.ExecuteAsync(typed);
		Assert.Equal(2, _handler.Arrived.Count);
		Assert.True(vm.HasServer);
		Assert.False(vm.HasAsk);
		Assert.Equal(typed, JellyseerrEntry.Address(JellyseerOptions.Current, Server));
		Assert.Equal(["CafeWifi"], Assert.Single(Remembered(typed)!));
		Assert.Null(NewRun(typed).Question);
	}

	[Theory]
	[InlineData("Network 2")]
	[InlineData("Network")]
	[InlineData("Unidentified network")]
	[InlineData(null)]
	public async Task ANetworkWithOnlyAGeneralName_OrNone_IsNeverRemembered_AndAsksEachRun(string? name)
	{
		_now = new NetworkFacts(true, name is null ? [] : [name]);
		var vm = new JellyseerDashboardViewModel(Client());
		await vm.OnNavigatedTo(null!);
		Assert.EndsWith(name is null ? " Windows gives no name for this network, so Nixie asks each time." : $" Windows calls this network only “{name}”, so Nixie asks each time.", vm.AskLine, StringComparison.Ordinal);
		Assert.Empty(_handler.Arrived);

		await vm.SignInCommand.ExecuteAsync(null);

		Assert.Equal(2, _handler.Arrived.Count);
		Assert.False(vm.HasAsk);
		Assert.Empty(JellyseerOptions.Current.RememberedNetworks);
		Assert.Equal(0, _saves);

		// in this run the yes holds here; a new run asks again, and sends nothing
		var later = new JellyseerDashboardViewModel(Client());
		await later.OnNavigatedTo(null!);
		Assert.False(later.HasAsk);
		_handler.Arrived.Clear();
		var next = new JellyseerDashboardViewModel(NewRun());
		await next.OnNavigatedTo(null!);
		Assert.True(next.HasAsk);
		Assert.Empty(_handler.Arrived);
	}

	[Fact]
	public async Task AfterTheSignIn_OnAnotherNetwork_NoRequestCarriesTheSessionThere()
	{
		var client = Client();
		Assert.True(await client.LoginByChoice());
		Assert.NotNull(await client.GetRequests());
		Assert.Equal(2, _handler.Arrived.Count);

		_now = new NetworkFacts(true, ["HotelWifi"]);            // the PC moved, Nixie still open
		var request = ARequest();
		Assert.Null(await client.GetRequests());
		Assert.Null(await client.ApproveRequest(request));
		Assert.Null(await client.GetMovieDetails(request));
		Assert.False(await client.Login());
		Assert.NotNull(client.Question);
		Assert.Equal(2, _handler.Arrived.Count);

		// the press there signs in anew (no kept "already signed in"), and that network is remembered too
		Assert.True(await client.LoginByChoice());
		Assert.Equal(3, _handler.Arrived.Count);
		Assert.Equal(2, Remembered(Lan)!.Count);
	}

	[Fact]
	public async Task ForgetRememberedNetworks_OnTheServer_ForgetsJellyseerrsToo()
	{
		Assert.True(await Client().LoginByChoice());
		Assert.NotNull(Remembered(Lan));
		var saves = _saves;
		var server = new SavedServer { Id = Server, DisplayName = "Attic", PublicUrl = "https://attic.example.org" }; // (no network of its own remembered)
		var servers = new ObservableCollection<SavedServer> { server };
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.Servers).Returns(servers);
		var list = new SelectServerViewModel(settings.Object, Mock.Of<INavigationService>(), TestHomeCache.Unused(), null);
		Assert.True(SelectServerViewModel.CanAskAgain(server));
		Assert.False(SelectServerViewModel.CanAskAgain(new SavedServer { Id = "another" }));

		list.AskAgainCommand.Execute(server);

		Assert.Null(Remembered(Lan));
		Assert.Equal(saves + 1, _saves);
		Assert.False(SelectServerViewModel.CanAskAgain(server));
		Assert.NotNull(Client().Question);                       // this run's yes is gone too: Requests asks again
	}

	[Fact]
	public void WithNoPasswordToHandOver_NothingIsAsked_AndNothingIsSent()
	{
		SessionInfo.CurrentUserCrendentials = null!;             // a Quick Connect sign-in

		Assert.Null(Client().Question);
		Assert.Empty(_handler.Arrived);
	}

	[Fact]
	public void ThePage_HasTheQuestionAndItsButton_AndTheAppGivesTheNetworkFacts()
	{
		var page = System.Xml.Linq.XDocument.Load(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin.Plugins", "Jellyseer", "Views", "JellyseerDashboardPage.xaml"));
		System.Xml.Linq.XElement Named(string name) => page.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == name));
		Assert.Equal("{x:Bind ViewModel.HasAsk, Mode=OneWay}", (string?)Named("AskPanel").Attribute("Visibility"));
		Assert.Equal("{x:Bind ViewModel.AskLine, Mode=OneWay}", (string?)Named("AskText").Attribute("Text"));
		Assert.Equal("Wrap", (string?)Named("AskText").Attribute("TextWrapping"));
		Assert.Equal(JellyseerrAsk.Button, (string?)Named("AskButton").Attribute("Content"));
		Assert.Equal("{x:Bind ViewModel.SignInCommand}", (string?)Named("AskButton").Attribute("Command"));
		Assert.Equal("{x:Bind ViewModel.HasAskError, Mode=OneWay}", (string?)Named("AskErrorText").Attribute("Visibility"));

		// unset, the client's network has no name (every unencrypted address asks); the app sets the real one at its start
		var start = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Activation", "DefaultActivationHandler.cs"));
		Assert.Contains("JellyseerClient.Network = FluentFin.Helpers.SavedServerExtensions.NetworkNow;", start, StringComparison.Ordinal);
	}
}
