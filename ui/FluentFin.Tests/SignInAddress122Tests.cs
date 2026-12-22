using System.Collections.ObjectModel;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using FluentFin.Helpers;
using FluentFin.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// 1.22 (S3, S4, redone): where a saved sign-in can be sent, in the app. The threat: a server saved with a home-network
/// address (plain http), and this PC on someone else's network, where another device has that address. That device can answer
/// the public questions as the real server does (its id is public). It must get nothing saved unless the person says yes, it
/// must not become "the server's own network", and its refusal must not make Nixie forget the sign-in.
/// </summary>
public sealed class SignInAddress122Tests : IDisposable
{
	private const string Lan = "http://192.168.1.20:8096";
	private const string ServerId = "the-real-servers-public-id";
	private static readonly NetworkFacts Home = new(true, ["HomeWifi"]);
	private static readonly NetworkFacts Cafe = new(true, ["CafeWifi"]);
	private static readonly NetworkFacts CafeCaptive = new(false, ["CafeWifi"]);

	private readonly ObservableCollection<SavedServer> _servers = [];
	private readonly Mock<ISettings> _settings = new();
	private readonly Mock<INavigationService> _navigation = new();
	private readonly List<string> _asked = [];
	private DateTimeOffset _now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

	static SignInAddress122Tests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SignInAddress122Tests() => _settings.SetupGet(x => x.Servers).Returns(_servers);

	public void Dispose()
	{
		SavedServerExtensions.NetworkForTests.Value = null;
		ServerAddressChoice.Forget("attic");
		ServerAddressChoice.Forget("den");
		ServerAddressChoice.ForgetClosedOffers();
	}

	private SavedServer Attic() => new()
	{
		Id = "attic", DisplayName = "Attic", LocalUrl = Lan, LocalNetworkNames = ["HomeWifi"],
		Users = [new SavedUser { Username = "sam", Password = [1, 2, 3] }], LastUser = "sam",
	};

	private SavedServer Den(string silo = "http://192.168.1.30:8290", string open = "") => new()
	{
		Id = "den", DisplayName = "Den", LocalUrl = open.Length > 0 ? "" : silo, PublicUrl = open, LocalNetworkNames = [.. open.Length > 0 ? Array.Empty<string>() : new[] { "HomeWifi" }], SiloUrl = silo,
		Users = [new SavedUser { Username = "sam", Kind = ServerSessionKind.Silo, Silo = [1] }], LastUser = "sam",
	};

	private SelectServerViewModel Page(IJellyfinAuthenticationService? auth = null, string? answersAs = "attic")
	{
		var vm = new SelectServerViewModel(_settings.Object, _navigation.Object, TestHomeCache.Unused(), auth)
		{
			NetworkNames = () => SavedServerExtensions.NetworkNow().Names,
			SiloDetect = (_, _) => Task.FromResult(false),
			Clock = () => _now,
			Confirm = _ => Task.FromResult(true),
		};
		vm.PublicInfo = (url, _) =>
		{
			_asked.Add(url);
			// the device at the address repeats the real server's public id and name, and names an address of its own
			return Task.FromResult<(PublicSystemInfo?, string?)>((new PublicSystemInfo { Id = answersAs, ServerName = "Attic", LocalAddress = "http://172.17.0.2:8096" }, null));
		};
		return vm;
	}

	// ---- the address rule on a saved server

	[Fact]
	public void ALanOnlyServer_AwayFromItsNetwork_AsksFirst_WithInternetReportedOrNot()
	{
		var attic = Attic();

		Assert.Equal(new AddressChoice(Lan, false), attic.GetAddressChoice(Home));
		Assert.Equal(new AddressChoice(Lan, true), attic.GetAddressChoice(Cafe));
		Assert.Equal(new AddressChoice(Lan, true), attic.GetAddressChoice(CafeCaptive)); // until 1.22: sent by itself
		Assert.Equal(new AddressChoice(Lan, true), attic.SignInChoice(Cafe));
		Assert.True(attic.SignInIsAway(Cafe));
		Assert.False(attic.SignInIsAway(Home));

		// with a public address too, away means that one: nothing to ask, and nothing "away"
		attic.PublicUrl = "https://attic.example.org";
		Assert.Equal(new AddressChoice("https://attic.example.org", false), attic.GetAddressChoice(CafeCaptive));
		Assert.False(attic.SignInIsAway(CafeCaptive));

		Assert.Equal(new AddressChoice("", false), ((SavedServer?)null).GetAddressChoice(Cafe));
	}

	[Fact]
	public void ASiloServersOwnAddress_FollowsTheSameRule()
	{
		var den = Den();
		Assert.False(den.SignInChoice(Home).AskFirst);
		Assert.Equal(new AddressChoice("http://192.168.1.30:8290", true), den.SignInChoice(Cafe));
		Assert.True(den.SignInIsAway(CafeCaptive));

		// Silo beside the server's public address (the same host, another port): a public address, as that one is
		var layered = Den(silo: "http://media.example.org:8290", open: "http://media.example.org:8296");
		Assert.False(layered.SignInChoice(Cafe).AskFirst);
		Assert.False(layered.SignInIsAway(Cafe));

		// encrypted, or this PC's own: never asked about
		Assert.False(Den(silo: "https://silo.home.example:8290").SignInChoice(Cafe).AskFirst);
		Assert.False(Den(silo: "http://127.0.0.1:8290").SignInChoice(CafeCaptive).AskFirst);
	}

	[Fact]
	public void ThePersonsYes_LetsTheSignInGo_ButTheAddressIsStillAway()
	{
		var attic = Attic();
		ServerAddressChoice.Allow(attic.AddressKey(), Cafe);

		Assert.Equal(new AddressChoice(Lan, false), attic.SignInChoice(Cafe));
		Assert.True(attic.SignInIsAway(Cafe));                  // a 401 from there still forgets nothing
		Assert.True(attic.SignInChoice(CafeCaptive).AskFirst);  // the yes was for that network as it was
		Assert.Equal("attic", attic.AddressKey());
		Assert.StartsWith("at:", new SavedServer { LocalUrl = Lan }.AddressKey(), StringComparison.Ordinal);
	}

	// ---- the server list: the row of a saved server

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task TheRow_AwayFromItsNetwork_Asks_AndTheSecondPressIsTheYes_NeverADoubleClick(bool internet)
	{
		SavedServerExtensions.NetworkForTests.Value = internet ? Cafe : CafeCaptive;
		var attic = Attic();
		_servers.Add(attic);
		var vm = Page();

		await vm.OpenSavedServerCommand.ExecuteAsync(attic);

		Assert.Empty(_asked);                                    // nothing was asked of the device at that address
		Assert.Equal(ServerAddressChoice.AskWords("Attic", Lan), vm.ErrorMessage);
		Assert.True(vm.HasError);
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);

		_now += TimeSpan.FromMilliseconds(200);                  // the second half of a double click
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);
		Assert.Empty(_asked);
		Assert.False(ServerAddressChoice.Allowed("attic", SavedServerExtensions.NetworkNow()));

		_now += TimeSpan.FromSeconds(2);                         // read, then pressed again
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);

		Assert.Equal([Lan], _asked);
		Assert.Equal("", vm.ErrorMessage);
		Assert.True(ServerAddressChoice.Allowed("attic", SavedServerExtensions.NetworkNow()));
		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.LoginViewModel", attic, false), Times.Once);

		// the device repeated the real server's id: nothing saved changed. This network is not the server's own now, and the
		// address is still the saved one (until 1.22 a row pressed with no internet reported saved this network as its own)
		Assert.Equal(["HomeWifi"], attic.LocalNetworkNames);
		Assert.Equal((Lan, ""), (attic.LocalUrl, attic.PublicUrl));
		Assert.Same(attic, Assert.Single(_servers));
		Assert.True(attic.SignInIsAway());

		// and the yes is not kept past this network: at another one, the question again
		SavedServerExtensions.NetworkForTests.Value = new NetworkFacts(true, ["HotelWifi"]);
		Assert.True(attic.SignInChoice().AskFirst);
	}

	[Fact]
	public async Task TheQuestion_IsDropped_ByAnotherRow_ATypedAddress_AndLeavingThePage()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		var other = new SavedServer { Id = "other", DisplayName = "Other", PublicUrl = "http://192.0.2.9:8096" };
		_servers.Add(attic);
		_servers.Add(other);
		var vm = Page(answersAs: "other");

		async Task AskThen(Func<Task> between)
		{
			_asked.Clear();
			await vm.OpenSavedServerCommand.ExecuteAsync(attic);
			Assert.Equal(ServerAddressChoice.AskWords("Attic", Lan), vm.ErrorMessage);
			_now += TimeSpan.FromSeconds(2);
			await between();
			_now += TimeSpan.FromSeconds(2);
			_asked.Clear();
			await vm.OpenSavedServerCommand.ExecuteAsync(attic);   // not the yes: the question again
			Assert.Empty(_asked);
			Assert.Equal(ServerAddressChoice.AskWords("Attic", Lan), vm.ErrorMessage);
			Assert.False(ServerAddressChoice.Allowed("attic", Cafe));
			await vm.OnNavigatedFrom();                            // (the question left open is dropped before the next case)
			_now += TimeSpan.FromSeconds(2);
		}

		await AskThen(() => vm.OpenSavedServerCommand.ExecuteAsync(other));
		await AskThen(() => vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://192.0.2.9:8096"));
		await AskThen(() => vm.OnNavigatedFrom());
	}

	[Fact]
	public async Task OnItsOwnNetwork_TheRowOpensAtOnce()
	{
		SavedServerExtensions.NetworkForTests.Value = Home;
		var attic = Attic();
		_servers.Add(attic);
		var vm = Page();

		await vm.OpenSavedServerCommand.ExecuteAsync(attic);

		Assert.Equal([Lan], _asked);
		Assert.Equal("", vm.ErrorMessage);
		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.LoginViewModel", attic, false), Times.Once);
	}

	[Fact]
	public async Task ASiloRow_AwayFromItsNetwork_SendsNoKeptSession_UntilThePersonSaysYes()
	{
		SavedServerExtensions.NetworkForTests.Value = CafeCaptive;
		var den = Den();
		_servers.Add(den);
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.Authenticate(den, It.IsAny<SavedUser>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
		var vm = Page(auth.Object);

		await vm.OpenSavedServerCommand.ExecuteAsync(den);

		auth.Verify(x => x.Authenticate(It.IsAny<SavedServer>(), It.IsAny<SavedUser>(), It.IsAny<CancellationToken>()), Times.Never);
		Assert.Equal(ServerAddressChoice.AskWords("Den", "http://192.168.1.30:8290"), vm.ErrorMessage);
		Assert.False(vm.Silo.IsOpen);

		_now += TimeSpan.FromSeconds(2);
		await vm.OpenSavedServerCommand.ExecuteAsync(den);
		auth.Verify(x => x.Authenticate(den, It.IsAny<SavedUser>(), It.IsAny<CancellationToken>()), Times.Once);
	}

	/// <summary>
	/// The review's Minor 2: a private or link-local IPv6 address over http counted as public, so it was saved as the public
	/// address and a saved sign-in went to it on every network, unasked.
	/// </summary>
	[Theory]
	[InlineData("http://[fd12:3456:789a::20]:8096", true)]   // unique local
	[InlineData("http://[fe80::1ff:fe23:4567:890a]:8096", true)] // link-local
	[InlineData("http://[fec0::20]:8096", true)]             // site-local (old)
	[InlineData("http://[::ffff:192.168.1.20]:8096", true)]  // an IPv4 home address written as IPv6
	[InlineData("http://169.254.10.20:8096", true)]          // IPv4 link-local
	[InlineData("http://192.168.1.20:8096", true)]
	[InlineData("http://[2001:db8::20]:8096", false)]        // a public IPv6 address
	[InlineData("http://192.0.2.7:8096", false)]
	public async Task APrivateIPv6Address_IsALocalAddress(string address, bool local)
	{
		Assert.Equal(local, address.IsLocalUrl());

		SavedServerExtensions.NetworkForTests.Value = Home;
		var vm = Page(answersAs: "v6");
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(address);
		var saved = Opened();
		Assert.Equal(local ? (address, "") : ("", address), (saved.LocalUrl, saved.PublicUrl));
		Assert.Equal(local, saved.GetAddressChoice(Cafe).AskFirst); // away from home: asked about, or (public) as before
	}

	/// <summary>
	/// A server saved by 1.21 or earlier with a private or link-local IPv6 address: it was taken for public, so it is the
	/// saved public address, with no network. Read by 1.22 it is a local one: asked about, on the row and at the start, until
	/// the person remembers a network for it. The saved server is not rewritten.
	/// </summary>
	[Theory]
	[InlineData("http://[fd00::20]:8096")]
	[InlineData("http://[fe80::1ff:fe23:4567:890a]:8096")]
	public async Task APrivateIPv6Address_AlreadySavedAsPublic_IsAskedAbout_AndTheSavedServerIsNotRewritten(string saved)
	{
		var old = new SavedServer
		{
			Id = "attic", DisplayName = "Attic", PublicUrl = saved,
			Users = [new SavedUser { Username = "sam", Password = [1, 2, 3] }], LastUser = "sam",
		};
		_servers.Add(old);

		foreach (var network in (NetworkFacts[])[Home, Cafe, CafeCaptive])
		{
			Assert.Equal(new AddressChoice(saved, true), old.GetAddressChoice(network)); // until 1.22: (saved, false), everywhere
			Assert.Equal(new AddressChoice(saved, true), old.SignInChoice(network));
			Assert.True(old.SignInIsAway(network));            // and a 401 from there forgets nothing
			Assert.True(old.HoldsSecretAt(saved, network));    // nor is a kept session's token posted there
		}

		Assert.Equal((saved, ""), old.Addresses());

		// the row asks; the second press is the yes; the sign-in page opens at the saved address
		SavedServerExtensions.NetworkForTests.Value = Home;
		var vm = Page();
		await vm.OpenSavedServerCommand.ExecuteAsync(old);
		Assert.StartsWith(ServerAddressChoice.AskWords("Attic", saved), vm.ErrorMessage, StringComparison.Ordinal);
		Assert.Empty(_asked);
		_now += TimeSpan.FromSeconds(2);
		await vm.OpenSavedServerCommand.ExecuteAsync(old);
		Assert.Equal([saved], _asked);

		// the sign-in worked: the network is offered, and remembered only by the button; then home no longer asks
		Assert.True(old.NoteChosenNetwork(Home));
		vm.ShowOffer();
		Assert.Contains(saved, vm.RememberOffer, StringComparison.Ordinal);
		vm.RememberNetworkCommand.Execute(null);
		ServerAddressChoice.Forget("attic");                   // a new run
		Assert.Equal(new AddressChoice(saved, false), old.SignInChoice(Home));
		Assert.False(old.SignInIsAway(Home));
		Assert.True(old.SignInChoice(Cafe).AskFirst);

		// read, never rewritten: the saved addresses are as 1.21 left them (an older Nixie reads the same file)
		Assert.Equal(("", saved), (old.LocalUrl, old.PublicUrl));
		Assert.Empty(old.LocalNetworkNames);
	}

	[Fact]
	public void AHomeAddressSavedAsPublic_BesideALocalOne_IsNoLongerUsedByItselfAwayFromHome()
	{
		var both = Attic();
		both.PublicUrl = "http://[fd00::20]:8096";

		Assert.Equal(new AddressChoice(Lan, false), both.GetAddressChoice(Home));
		Assert.Equal(new AddressChoice(Lan, true), both.GetAddressChoice(Cafe));   // until 1.22: the "public" one, unasked
		Assert.True(both.SignInIsAway(Cafe));

		// a Silo server whose Silo address is on that "public" host is not excused by it
		var den = Den(silo: "http://[fd00::20]:8290", open: "http://[fd00::20]:8096");
		Assert.True(den.SignInChoice(Cafe).AskFirst);
		Assert.True(den.HoldsSecretAt(den.SiloUrl, Cafe));

		// really public addresses are as before
		var open = new SavedServer { Id = "open", PublicUrl = "http://[2001:db8::20]:8096" };
		Assert.Equal(new AddressChoice("http://[2001:db8::20]:8096", false), open.GetAddressChoice(Cafe));
		Assert.False(open.SignInIsAway(Cafe));
	}

	// ---- the review's M2: a network the person chose is offered, never taken

	[Fact]
	public void ASignInChosenAwayFromHome_ThatWorked_IsNotedForTheOffer_AndTrustsNothing()
	{
		var attic = Attic();
		Assert.False(attic.NoteChosenNetwork(Cafe));                       // no yes was given: nothing
		ServerAddressChoice.Allow(attic.AddressKey(), Cafe);
		Assert.False(attic.NoteChosenNetwork(Home));                       // at home: nothing to offer
		Assert.False(attic.NoteChosenNetwork(new NetworkFacts(true, [])));  // a network with no name can't be remembered
		Assert.True(attic.NoteChosenNetwork(Cafe));
		Assert.False(attic.NoteChosenNetwork(Cafe));                       // (already noted)

		Assert.Equal(["CafeWifi"], attic.ChosenNetwork);
		Assert.Empty(attic.TrustedNetworks);
		Assert.True(attic.OffersToRemember(Cafe));
		Assert.False(attic.OffersToRemember(Home));
		ServerAddressChoice.Forget("attic");
		Assert.True(attic.SignInChoice(Cafe).AskFirst);                    // a new run still asks: an offer is not a yes

		// both of the service's sign-in ends note it
		var service = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "JellyfinAuthenticationService.cs"));
		Assert.Equal(2, service.Split("server.NoteChosenNetwork(SavedServerExtensions.NetworkNow())").Length - 1);
	}

	[Fact]
	public async Task TheOffer_IsShown_AndOnlyItsButtonRemembersTheNetwork()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		attic.ChosenNetwork = ["CafeWifi"];
		_servers.Add(attic);
		var vm = Page();

		await vm.OnNavigatedTo(null!);

		Assert.True(vm.HasRememberOffer);
		// the offer itself says what remembering means, before anything is pressed (the security review: the warning came
		// only after the press): where the sign-in goes unasked, that it isn't encrypted, and how little a network's name proves
		Assert.Equal("Sign in to Attic by itself on this network from now on? Its address, http://192.168.1.20:8096, isn't encrypted, so only do this on a network you trust.", vm.RememberOffer);
		Assert.DoesNotContain("your server", vm.RememberOffer, StringComparison.OrdinalIgnoreCase);
		Assert.Equal("Remember this network", vm.RememberButton);
		Assert.Empty(attic.TrustedNetworks);                               // shown is not done
		Assert.True(attic.SignInChoice().AskFirst);

		// the network changed before the button was pressed: nothing is remembered, and the offer goes
		SavedServerExtensions.NetworkForTests.Value = new NetworkFacts(true, ["HotelWifi"]);
		vm.RememberNetworkCommand.Execute(null);
		Assert.Empty(attic.TrustedNetworks);
		Assert.False(vm.HasRememberOffer);

		SavedServerExtensions.NetworkForTests.Value = Cafe;
		vm.ShowOffer();
		vm.RememberNetworkCommand.Execute(null);

		Assert.Equal(["CafeWifi"], Assert.Single(attic.TrustedNetworks));
		Assert.Empty(attic.ChosenNetwork);
		Assert.Equal(["HomeWifi"], attic.LocalNetworkNames);               // home is still home
		Assert.False(vm.HasRememberOffer);
		Assert.Equal("Nixie signs in to Attic by itself on this network now.", vm.ErrorMessage);
		_settings.Verify(x => x.SaveServerDetails(), Times.Once);
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never); // it signs in nowhere

		// from now on: no question here or at home, still one anywhere else
		Assert.False(attic.SignInChoice(Cafe).AskFirst);
		Assert.False(attic.SignInIsAway(Cafe));
		Assert.False(attic.SignInChoice(Home).AskFirst);
		Assert.True(attic.SignInChoice(new NetworkFacts(true, ["HotelWifi"])).AskFirst);
		Assert.True(attic.SignInChoice(CafeCaptive with { Names = [] }).AskFirst);
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);
		Assert.Equal([Lan], _asked);
	}

	/// <summary>The offer can be closed without choosing: nothing is remembered or forgotten, and it isn't shown again in this run.</summary>
	[Fact]
	public async Task TheOffer_Closed_RemembersNothing_AndIsNotShownAgainInThisRun()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		attic.ChosenNetwork = ["CafeWifi"];
		var den = Den();
		den.ChosenNetwork = ["CafeWifi"];
		_servers.Add(attic);
		_servers.Add(den);
		var vm = Page();
		await vm.OnNavigatedTo(null!);
		Assert.StartsWith("Sign in to Attic by itself", vm.RememberOffer, StringComparison.Ordinal);

		vm.CloseOfferCommand.Execute(null);

		// Attic's is closed; nothing was remembered, saved or forgotten by it, and nothing opened. The other server's offer shows
		Assert.StartsWith("Sign in to Den by itself", vm.RememberOffer, StringComparison.Ordinal);
		Assert.Empty(attic.TrustedNetworks);
		Assert.Equal(["CafeWifi"], attic.ChosenNetwork);
		Assert.True(attic.SignInChoice().AskFirst);
		_settings.Verify(x => x.SaveServerDetails(), Times.Never);
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);

		vm.CloseOfferCommand.Execute(null);
		Assert.False(vm.HasRememberOffer);
		vm.RememberNetworkCommand.Execute(null);                // the button of an offer that is gone does nothing
		Assert.Empty(attic.TrustedNetworks);
		Assert.Empty(den.TrustedNetworks);

		// not shown again in this run: the page opened again, a question asked, a page made anew
		await vm.OnNavigatedTo(null!);
		Assert.False(vm.HasRememberOffer);
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);    // (asks)
		Assert.False(vm.HasRememberOffer);
		var again = Page();
		await again.OnNavigatedTo(null!);
		Assert.False(again.HasRememberOffer);

		// on another network it is another offer, and a new run offers again
		SavedServerExtensions.NetworkForTests.Value = new NetworkFacts(true, ["HotelWifi"]);
		attic.ChosenNetwork = ["HotelWifi"];
		again.ShowOffer();
		Assert.True(again.HasRememberOffer);
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		attic.ChosenNetwork = ["CafeWifi"];
		again.ShowOffer();
		Assert.False(again.HasRememberOffer);
		ServerAddressChoice.ForgetClosedOffers();               // a new run
		again.ShowOffer();
		Assert.True(again.HasRememberOffer);

		// the bar has its close button, wired to that command
		var bar = System.Xml.Linq.XDocument.Load(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views", "SelectServerPage.xaml"))
			.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "RememberNetworkBar"));
		Assert.Equal("True", (string?)bar.Attribute("IsClosable"));
		Assert.Equal("{x:Bind ViewModel.CloseOfferCommand}", (string?)bar.Attribute("CloseButtonCommand"));
	}

	// ---- the undo: "Forget remembered networks", in the server's menu

	[Fact]
	public async Task AskAgain_ForgetsTheRememberedNetworks_OfThatServerOnly_AndDoesNothingElse()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		attic.TrustedNetworks.Add(["CafeWifi"]);
		attic.TrustedNetworks.Add(["HotelWifi"]);
		attic.ChosenNetwork = ["LibraryWifi"];
		var den = Den();
		den.TrustedNetworks.Add(["CafeWifi"]);
		_servers.Add(attic);
		_servers.Add(den);
		ServerAddressChoice.Allow("attic", Cafe);
		var vm = Page();
		Assert.True(SelectServerViewModel.CanAskAgain(attic));
		Assert.False(attic.SignInChoice(Cafe).AskFirst);        // remembered: not asked

		vm.AskAgainCommand.Execute(attic);

		Assert.Empty(attic.TrustedNetworks);
		Assert.Empty(attic.ChosenNetwork);                      // (no offer comes back by itself)
		Assert.False(ServerAddressChoice.Allowed("attic", Cafe)); // and this run's yes is gone: asked at once
		Assert.True(attic.SignInChoice(Cafe).AskFirst);
		Assert.True(attic.SignInChoice(new NetworkFacts(true, ["HotelWifi"])).AskFirst);
		Assert.False(attic.SignInChoice(Home).AskFirst);        // the network its address was saved on stays its own
		Assert.Equal("Nixie asks before signing in to Attic on this network again.", vm.ErrorMessage);
		Assert.False(vm.HasRememberOffer);
		Assert.False(SelectServerViewModel.CanAskAgain(attic)); // the menu no longer shows it
		_settings.Verify(x => x.SaveServerDetails(), Times.Once);

		// only that: both servers stay, the saved sign-in stays, the other server's networks stay, nothing was asked of any
		// address, and no page opened
		Assert.Equal([attic, den], _servers);
		Assert.Equal("sam", Assert.Single(attic.Users).Username);
		Assert.NotEmpty(attic.Users[0].Password);
		Assert.Equal(["HomeWifi"], attic.LocalNetworkNames);
		Assert.Equal(Lan, attic.LocalUrl);
		Assert.Equal(["CafeWifi"], Assert.Single(den.TrustedNetworks));
		Assert.Empty(_asked);
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);

		// the row now asks, as before the network was remembered
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);
		Assert.StartsWith(ServerAddressChoice.AskWords("Attic", Lan), vm.ErrorMessage, StringComparison.Ordinal);
		Assert.Empty(_asked);

		// nothing remembered, a server not on the list, or none: nothing happens, nothing is saved
		vm.AskAgainCommand.Execute(attic);
		vm.AskAgainCommand.Execute(new SavedServer { Id = "gone", TrustedNetworks = [["CafeWifi"]] });
		vm.AskAgainCommand.Execute(null);
		_settings.Verify(x => x.SaveServerDetails(), Times.Once);
	}

	[Fact]
	public void TheUndo_IsInBothOfTheRowsMenus_NamedForTheServer_AndTheLineAfterRememberingPointsToIt()
	{
		var views = Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Views");
		var page = System.Xml.Linq.XDocument.Load(Path.Combine(views, "SelectServerPage.xaml"));
		var menus = page.Descendants().Where(e => e.Name.LocalName == "MenuFlyout").ToList();
		Assert.Equal(2, menus.Count);                           // the row's context menu, and More options
		Assert.All(menus, menu =>
		{
			Assert.Equal("ServerMenu_Opening", (string?)menu.Attribute("Opening"));
			var items = menu.Elements().Where(e => e.Name.LocalName == "MenuFlyoutItem").ToList();
			Assert.Equal([ServerAddressChoice.AskAgainButton, "Remove"], items.Select(i => (string?)i.Attribute("Text")));
			Assert.Equal("AskAgain_Click", (string?)items[0].Attribute("Click"));
			Assert.Equal("{x:Bind}", (string?)items[0].Attribute("Tag"));
			Assert.Equal("{x:Bind local:SelectServerPage.AskAgainName(DisplayName)}", (string?)items[0].Attribute("AutomationProperties.Name"));
			Assert.Equal("Collapsed", (string?)items[0].Attribute("Visibility")); // shown by the menu's Opening, only when there is something to undo
		});

		var code = File.ReadAllText(Path.Combine(views, "SelectServerPage.xaml.cs"));
		Assert.Contains("item.Visibility = SelectServerViewModel.CanAskAgain(item.Tag as SavedServer)", code, StringComparison.Ordinal);
		Assert.Contains("ViewModel.AskAgainCommand.Execute(server);", code, StringComparison.Ordinal);
		Assert.Equal("Forget remembered networks", SelectServerViewModel.AskAgainText);
		Assert.Contains("string.IsNullOrWhiteSpace(displayName) ? SelectServerViewModel.AskAgainText : $\"{SelectServerViewModel.AskAgainText} for {displayName.Trim()}\"", code, StringComparison.Ordinal); // Narrator: "Forget remembered networks for Attic"
	}

	// ---- a network with no name of its own ("Network 2", "Unidentified network", none) is never remembered

	[Theory]
	[InlineData("Network")]
	[InlineData("Network 2")]
	[InlineData("Unidentified network")]
	[InlineData(null)] // no name at all
	public async Task OnANetworkWithNoNameOfItsOwn_TheRowAsksEachTime_SaysWhy_AndNothingIsOfferedOrRemembered(string? name)
	{
		var here = new NetworkFacts(true, name is null ? [] : [name]);
		SavedServerExtensions.NetworkForTests.Value = here;
		var attic = Attic();
		attic.TrustedNetworks.Add([.. here.Names]);            // (a saved file that holds one: not honored)
		attic.ChosenNetwork = [.. here.Names];
		_servers.Add(attic);
		var vm = Page();

		await vm.OnNavigatedTo(null!);
		Assert.False(vm.HasRememberOffer);                      // nothing is offered here
		Assert.False(attic.OffersToRemember(here));

		await vm.OpenSavedServerCommand.ExecuteAsync(attic);

		// the question, and why it will be asked each time (never the line about an offer that won't come)
		var why = name is null
			? " Windows gives no name for this network, so Nixie asks each time."
			: $" Windows calls this network only “{name}”, so Nixie asks each time.";
		Assert.Equal(ServerAddressChoice.AskWords("Attic", Lan) + why, vm.ErrorMessage);
		Assert.Empty(_asked);

		_now += TimeSpan.FromSeconds(2);
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);    // the yes: this run only
		Assert.Equal([Lan], _asked);
		_settings.Invocations.Clear();                          // (opening a row saves the list, as it always did)

		// the sign-in worked: nothing is noted for an offer, the button's own code remembers nothing, and a new run asks again
		attic.ChosenNetwork = [];
		Assert.False(attic.NoteChosenNetwork(here));
		Assert.False(attic.TrustNetwork(here));
		Assert.Empty(attic.ChosenNetwork);
		vm.ShowOffer();
		vm.RememberNetworkCommand.Execute(null);
		Assert.False(vm.HasRememberOffer);
		_settings.Verify(x => x.SaveServerDetails(), Times.Never);
		ServerAddressChoice.Forget("attic");
		Assert.True(attic.SignInChoice(here).AskFirst);
		Assert.True(attic.SignInIsAway(here));
		Assert.False(attic.SignInChoice(Home).AskFirst);        // home is still home
	}

	// ---- the security review's Major 2: a typed address is a yes for this run, never a network remembered for good

	// nothing of the server's networks changed, nothing was saved for it, and a new run on this network asks again
	private void AssertNothingRemembered(SavedServer server)
	{
		Assert.Empty(server.TrustedNetworks);
		Assert.Empty(server.ChosenNetwork);
		Assert.Equal(["HomeWifi"], server.LocalNetworkNames);
		ServerAddressChoice.Forget(server.AddressKey());      // the next start: a new run remembers no yes
		Assert.True(server.SignInChoice(Cafe).AskFirst);
		Assert.True(server.SignInChoice(CafeCaptive).AskFirst);
		Assert.False(server.SignInChoice(Home).AskFirst);
	}

	/// <summary>
	/// A saved Silo server's address typed away from home, where Silo's own id can or can't be read (anything can sit at
	/// the address): typing it lets this one sign-in go, and when that fails nothing was remembered.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ASiloAddressTyped_AwayFromHome_WhoseSignInFails_RemembersNothing(bool identityRead)
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var den = Den();
		_servers.Add(den);
		var auth = new Mock<IJellyfinAuthenticationService>();
		auth.Setup(x => x.Authenticate(den, It.IsAny<SavedUser>(), It.IsAny<CancellationToken>())).ReturnsAsync(false); // refused, or nothing answered
		var vm = Page(auth.Object);
		vm.SiloIdentity = (_, _) => identityRead ? Task.FromResult<string?>("den") : throw new HttpRequestException("nothing readable there");

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(den.SiloUrl);

		auth.Verify(x => x.Authenticate(den, It.IsAny<SavedUser>(), It.IsAny<CancellationToken>()), Times.Once); // typing it was the yes
		Assert.True(ServerAddressChoice.Allowed("den", Cafe));  // for this run, on this network
		Assert.False(ServerAddressChoice.Allowed("den", new NetworkFacts(true, ["HotelWifi"])));
		_settings.Verify(x => x.SaveServerDetails(), Times.Never);
		Assert.False(vm.HasRememberOffer);
		AssertNothingRemembered(den);
	}

	[Fact]
	public async Task ASiloAddressTyped_AwayFromHome_ThenTheSignInLeftUnfinished_RemembersNothing()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var den = Den();
		den.Users.Clear();                                      // no saved sign-in: Silo's own sign-in opens, and is left
		_servers.Add(den);
		var vm = Page(new Mock<IJellyfinAuthenticationService>().Object);
		vm.SiloIdentity = (_, _) => Task.FromResult<string?>(null);

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(den.SiloUrl);
		Assert.True(vm.Silo.IsOpen);
		await vm.OnNavigatedFrom();                             // cancelled: the page is left

		_settings.Verify(x => x.SaveServerDetails(), Times.Never);
		AssertNothingRemembered(den);
	}

	/// <summary>
	/// A saved Jellyfin server's home address typed on another network: the device there answers the public question with
	/// the server's id (anyone can). The sign-in page opens for this run; no sign-in was made, so nothing is remembered.
	/// </summary>
	[Fact]
	public async Task AJellyfinAddressTyped_AwayFromHome_BeforeAnySignIn_RemembersNothing()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		_servers.Add(attic);
		var vm = Page();

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Lan);

		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.LoginViewModel", attic, false), Times.Once);
		Assert.False(attic.SignInChoice(Cafe).AskFirst);        // this run: the typed password may go
		Assert.Equal((Lan, ""), (attic.LocalUrl, attic.PublicUrl));
		AssertNothingRemembered(attic);
	}

	/// <summary>The way to remember stays the offer: after a typed address's sign-in worked, the list offers, and only its button remembers.</summary>
	[Fact]
	public async Task ATypedAddress_WhoseSignInWorked_IsOffered_NotRemembered()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var den = Den();
		_servers.Add(den);
		var auth = new Mock<IJellyfinAuthenticationService>();
		// the service's sign-in ends note the network when the sign-in worked (NoteChosenNetwork; its own test is above)
		auth.Setup(x => x.Authenticate(den, It.IsAny<SavedUser>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => den.NoteChosenNetwork(Cafe));
		var vm = Page(auth.Object);
		vm.SiloIdentity = (_, _) => Task.FromResult<string?>("den");

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(den.SiloUrl);

		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.ShellViewModel", null, false), Times.Once);
		Assert.Empty(den.TrustedNetworks);
		Assert.Equal(["CafeWifi"], den.ChosenNetwork);
		ServerAddressChoice.Forget("den");                      // the next start still asks
		Assert.True(den.SignInChoice(Cafe).AskFirst);
		await vm.OnNavigatedTo(null!);                          // and the server list offers
		Assert.True(vm.HasRememberOffer);
		vm.RememberNetworkCommand.Execute(null);
		Assert.Equal(["CafeWifi"], Assert.Single(den.TrustedNetworks));
		Assert.False(den.SignInChoice(Cafe).AskFirst);
	}

	// ---- the merge of the redirect fixes: nothing is asked of the address before the yes; Silo behind a redirect still opens

	/// <summary>
	/// Away from home, a saved server's row asks first, and until the yes NOTHING is asked of its plain-http home address:
	/// not the public info (which settles the address: a redirect's probe), not the Silo check, not Silo's id. After the
	/// yes: the address now sends on to https on the same host, where a Silo server answers (not a Jellyfin one): Silo's
	/// sign-in opens at that https address (the redirect branch's 5c73784a), and nothing saved changed.
	/// </summary>
	[Fact]
	public async Task TheRow_AwayFromHome_AsksNothingOfTheAddress_BeforeTheYes_AndAfterIt_SiloBehindARedirectToHttps_OpensSilosSignIn()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		const string https = "https://192.168.1.20:8096";
		var attic = Attic();
		_servers.Add(attic);
		var probes = new List<string>();
		var vm = Page();
		vm.SiloDetect = (url, _) =>
		{
			probes.Add("silo? " + url);
			return Task.FromResult(url == https);
		};
		vm.SiloIdentity = (url, _) =>
		{
			probes.Add("id? " + url);
			return Task.FromResult<string?>(null);
		};
		vm.PublicInfo = (url, _) =>
		{
			probes.Add("info? " + url);
			// as GetPublicInfo does for "leads to https on the same host, which answers, but not as a Jellyfin server"
			JellyfinAuthenticationService.Noting.Value!.SettledUrl = https;
			return Task.FromResult<(PublicSystemInfo?, string?)>((null, FluentFin.Core.ServerAddressSettle.SecureAddressNotAServer(url, https)));
		};
		var settles = 0;
		JellyfinAuthenticationService.SettleForTests.Value = (url, _, _) =>
		{
			Interlocked.Increment(ref settles);
			return Task.FromResult(new SettledAddress(url));
		};
		try
		{
			await vm.OnNavigatedTo(null!);
			await vm.OpenSavedServerCommand.ExecuteAsync(attic);

			Assert.StartsWith(ServerAddressChoice.AskWords("Attic", Lan), vm.ErrorMessage, StringComparison.Ordinal);
			Assert.Empty(probes);
			Assert.Equal(0, settles);
			Assert.False(vm.Silo.IsOpen);

			_now += TimeSpan.FromSeconds(2);
			await vm.OpenSavedServerCommand.ExecuteAsync(attic);    // the yes

			Assert.Equal(["info? " + Lan, "silo? " + https], probes);
			Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
			Assert.Equal(https, vm.Silo.SiloAddress);
			Assert.Equal((Lan, "", ""), (attic.LocalUrl, attic.PublicUrl, attic.SiloUrl));
			Assert.Equal(["HomeWifi"], attic.LocalNetworkNames);
			Assert.NotEmpty(Assert.Single(attic.Users).Password);
			_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);

			// the same address typed (the typing is the yes): the same end
			await vm.Silo.CancelCommand.ExecuteAsync(null);
			probes.Clear();
			await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Lan);
			Assert.Equal(["info? " + Lan, "silo? " + https], probes);
			Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
			Assert.Equal(https, vm.Silo.SiloAddress);
			Assert.Equal((Lan, ""), (attic.LocalUrl, attic.SiloUrl));
		}
		finally
		{
			JellyfinAuthenticationService.SettleForTests.Value = null;
		}
	}

	/// <summary>
	/// The audit, row 13: Silo's own sign-in form opened without the server's row (Switch user, Sign in again, a session
	/// Silo ended) sent the typed password to the server's Silo address with no question. Away from home, at an
	/// unencrypted home address, the list stays and asks; the row's next press is the yes, and then the form opens.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task SilosSignInForm_OpenedWithoutTheRow_AwayFromHome_AsksFirst(bool atHome)
	{
		SavedServerExtensions.NetworkForTests.Value = atHome ? Home : Cafe;
		var den = Den();
		_servers.Add(den);
		var vm = Page();

		await vm.OnNavigatedTo(new SetupNotice("Sign in to Den once more.", den, "sam") { SiloSignIn = true });

		if (atHome)
		{
			Assert.True(vm.Silo.IsOpen);                         // as before
			Assert.Equal(den.SiloUrl, vm.Silo.SiloAddress);
			return;
		}

		Assert.False(vm.Silo.IsOpen);
		Assert.StartsWith(ServerAddressChoice.AskWords("Den", den.SiloUrl), vm.ErrorMessage, StringComparison.Ordinal);
		Assert.False(ServerAddressChoice.Allowed("den", Cafe));
		_navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);

		_now += TimeSpan.FromSeconds(2);
		await vm.OpenSavedServerCommand.ExecuteAsync(den);      // the yes
		Assert.True(vm.Silo.IsOpen, vm.ErrorMessage);
		Assert.Equal(den.SiloUrl, vm.Silo.SiloAddress);
		Assert.True(ServerAddressChoice.Allowed("den", Cafe));
	}

	// ---- the recheck's Major: an address typed for a server that is already saved changes nothing saved before a sign-in works

	/// <summary>
	/// Away from home, the saved server's address is typed with a trailing slash (or in another case, or with its default
	/// port), or ANOTHER home-network address is typed, and the device there answers with the server's public id. Until this
	/// fix the saved address and network became the typed address and THIS network before any sign-in: home was forgotten,
	/// and every later start here sent the saved sign-in by itself.
	/// </summary>
	[Theory]
	[InlineData("http://192.168.1.20:8096/")]   // the saved address, with a trailing slash
	[InlineData("HTTP://192.168.1.20:8096")]    // in another case
	[InlineData("http://192.168.1.77:8096")]    // another home-network address
	[InlineData("http://192.0.2.50:8096")]      // a public address
	public async Task AnAddressTypedForASavedServer_AwayFromHome_ChangesNothingSaved_WhenTheSignInFailsOrIsLeft(string typed)
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		_servers.Add(attic);
		var vm = Page();                                        // the device at the typed address answers with attic's id

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(typed);

		// the sign-in page opens for the saved server, and this run's sign-in goes to the typed address (typing it was the yes)
		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.LoginViewModel", attic, false), Times.Once);
		Assert.Equal(new AddressChoice(typed, false), attic.SignInChoice(Cafe));
		Assert.True(attic.SignInIsAway(Cafe));                  // unproven: a refusal from there forgets no saved sign-in

		// nothing saved changed: the address, home, what is remembered, the saved sign-in
		void AssertAsSaved()
		{
			Assert.Equal((Lan, ""), (attic.LocalUrl, attic.PublicUrl));
			Assert.Equal(["HomeWifi"], attic.LocalNetworkNames);
			Assert.Empty(attic.TrustedNetworks);
			Assert.Empty(attic.ChosenNetwork);
			Assert.NotEmpty(Assert.Single(attic.Users).Password);
			Assert.Same(attic, Assert.Single(_servers));
		}

		AssertAsSaved();

		// the sign-in failed, or was left: back on the server list the typed address is dropped, and the row is the saved address
		await vm.OnNavigatedTo(null!);
		Assert.Equal(Lan, attic.SignInChoice(Cafe).Url);
		Assert.False(vm.HasRememberOffer);
		AssertAsSaved();

		// a new run on this network asks, and at home the server still signs in by itself, at its saved address
		ServerAddressChoice.Forget("attic");
		Assert.Equal(new AddressChoice(Lan, true), attic.SignInChoice(Cafe));
		Assert.Equal(new AddressChoice(Lan, true), attic.SignInChoice(CafeCaptive));
		Assert.Equal(new AddressChoice(Lan, false), attic.SignInChoice(Home));
		Assert.False(attic.SignInIsAway(Home));
		AssertAsSaved();
	}

	[Fact]
	public async Task AnAddressTypedForASavedServer_IsSavedOnlyAfterASignInThereWorked()
	{
		// the saved address typed again away from home: a sign-in that works saves nothing, and the network is offered
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		_servers.Add(attic);
		var vm = Page();
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Lan + "/");
		Assert.False(attic.SettleTyped(Cafe));
		Assert.True(attic.NoteChosenNetwork(Cafe));
		Assert.Equal((Lan, "HomeWifi"), (attic.LocalUrl, Assert.Single(attic.LocalNetworkNames)));
		Assert.Empty(attic.TrustedNetworks);
		await vm.OnNavigatedTo(null!);
		Assert.True(vm.HasRememberOffer);

		// the server moved at home: its new address typed there is saved once the sign-in worked, not before
		SavedServerExtensions.NetworkForTests.Value = Home;
		attic.ChosenNetwork = [];
		const string moved = "http://192.168.1.77:8096";
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(moved);
		Assert.Equal(Lan, attic.LocalUrl);
		Assert.Equal(new AddressChoice(moved, false), attic.SignInChoice(Home));
		Assert.False(attic.SettleTyped(Cafe));                  // not on another network than the one it was typed on
		Assert.True(attic.SettleTyped(Home));
		Assert.Equal((moved, "HomeWifi"), (attic.LocalUrl, Assert.Single(attic.LocalNetworkNames)));
		Assert.False(attic.SettleTyped(Home));                  // once
		Assert.Equal(new AddressChoice(moved, false), attic.SignInChoice(Home));

		// a public address typed for it (away from home): saved as its public one after the sign-in worked
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		const string open = "https://192.0.2.60:8920";
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(open);
		Assert.Equal("", attic.PublicUrl);
		Assert.True(attic.SettleTyped(Cafe));
		Assert.Equal((moved, open), (attic.LocalUrl, attic.PublicUrl));
		Assert.Equal(["HomeWifi"], attic.LocalNetworkNames);

		// the row is the saved address (here, away: the public one), whatever was typed for the server before
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://192.168.1.99:8096");
		Assert.Equal("http://192.168.1.99:8096", attic.SignInChoice(Cafe).Url);
		_asked.Clear();
		await vm.OpenSavedServerCommand.ExecuteAsync(attic);
		Assert.Equal([open], _asked);
		Assert.Equal(open, attic.SignInChoice(Cafe).Url);

		// both of the service's sign-in ends settle it, before the network is noted for an offer
		var service = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "JellyfinAuthenticationService.cs"));
		Assert.Equal(2, service.Split("server.SettleTyped(SavedServerExtensions.NetworkNow());").Length - 1);
		Assert.True(service.IndexOf("server.SettleTyped(", StringComparison.Ordinal) < service.IndexOf("server.NoteChosenNetwork(", StringComparison.Ordinal));
	}

	// ---- the review of the recheck (Major): a saved Silo server's Silo address stays until a Jellyfin sign-in works

	/// <summary>
	/// A saved Silo server (such as one added in 1.10: its id is its Jellyfin-layer address's too), and that Jellyfin address,
	/// or any address a device repeats its id at, is typed. Until this fix the server's Silo address was cleared and saved
	/// before the sign-in page opened: a failed or left sign-in lost it, and the kept Silo session was then judged by the
	/// server's other address. It stays; this run's sign-in is judged by the typed address; only a sign-in that worked
	/// clears it.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AJellyfinAddressTypedForASavedSiloServer_KeepsItsSiloAddress_UntilASignInThereWorked(bool atHome)
	{
		const string silo = "http://192.168.1.30:8290";
		const string layer = "http://192.168.1.30:8296";
		var here = atHome ? Home : Cafe;
		SavedServerExtensions.NetworkForTests.Value = here;
		var den = Den(silo);
		den.LocalUrl = layer;
		_servers.Add(den);
		var vm = Page(answersAs: "den");

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(layer);

		// the Jellyfin sign-in page opens for the saved server; nothing saved changed; the sign-in is the typed address's
		_navigation.Verify(x => x.NavigateTo("FluentFin.ViewModels.LoginViewModel", den, false), Times.Once);
		Assert.Equal((silo, layer), (den.SiloUrl, den.LocalUrl));
		Assert.Equal(new AddressChoice(layer, false), den.SignInChoice(here));
		Assert.True(den.SignInIsAway(here));                    // not yet proven by a sign-in: its refusal forgets nothing

		// the sign-in failed (nothing settles it), or was left: back on the list it is the Silo server it was
		await vm.OnNavigatedTo(null!);
		Assert.Equal((silo, layer), (den.SiloUrl, den.LocalUrl));
		Assert.Equal(silo, den.SignInChoice(here).Url);
		Assert.NotEmpty(Assert.Single(den.Users).Silo);

		// typed again, and this time the sign-in works: only now it has no Silo address
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(layer + "/");
		Assert.Equal(silo, den.SiloUrl);
		Assert.True(den.SettleTyped(here));
		Assert.Equal(("", layer), (den.SiloUrl, den.LocalUrl));
		Assert.Equal(["HomeWifi"], den.LocalNetworkNames);
	}

	/// <summary>
	/// The yes names an address. ANOTHER address typed for a saved server away from home is not the yes for its saved home
	/// address: the row still asks afterwards, and a kept sign-in is not sent to the saved address by itself.
	/// </summary>
	[Fact]
	public async Task AnotherAddressTypedForASavedServer_IsNotTheYes_ForItsSavedHomeAddress()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		_servers.Add(attic);
		var vm = Page();

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://192.168.1.77:8096");
		Assert.False(ServerAddressChoice.Allowed("attic", Cafe));
		Assert.True(attic.HoldsSecretAt(Lan, Cafe));
		await vm.OnNavigatedTo(null!);
		Assert.Equal(new AddressChoice(Lan, true), attic.SignInChoice(Cafe));

		// the saved address itself typed (in any spelling) is the yes, as the row's second press is
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Lan + "/");
		Assert.True(ServerAddressChoice.Allowed("attic", Cafe));
		await vm.OnNavigatedTo(null!);
		Assert.Equal(new AddressChoice(Lan, false), attic.SignInChoice(Cafe));
	}

	// ---- what a typed address saves

	[Fact]
	public async Task ATypedAddress_IsTheOneSaved_NeverTheAddressTheServerReportsOfItself()
	{
		SavedServerExtensions.NetworkForTests.Value = Home;
		var vm = Page(answersAs: "new-one");

		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync("http://192.0.2.7:8096"); // a public address

		var saved = Opened();
		Assert.Equal(("", "http://192.0.2.7:8096"), (saved.LocalUrl, saved.PublicUrl)); // (until 1.22: LocalUrl was the server's LocalAddress)
		Assert.Empty(saved.LocalNetworkNames);
		Assert.Equal("http://192.0.2.7:8096", saved.GetAddressChoice(CafeCaptive).Url);

		_servers.Clear();
		_navigation.Invocations.Clear();
		vm = Page(answersAs: "another-new-one");
		await vm.CheckConnectivityAndGoToLoginCommand.ExecuteAsync(Lan);                     // a home-network one
		saved = Opened();
		Assert.Equal((Lan, ""), (saved.LocalUrl, saved.PublicUrl));
		Assert.Equal(["HomeWifi"], saved.LocalNetworkNames);
	}

	// the server the sign-in page was opened for (a new one joins the list on the UI thread's next turn)
	private SavedServer Opened() =>
		Assert.IsType<SavedServer>(Assert.Single(_navigation.Invocations, i => i.Method.Name == "NavigateTo" && (string)i.Arguments[0] == "FluentFin.ViewModels.LoginViewModel").Arguments[1]);

	[Fact]
	public async Task RemovingAServer_ForgetsTheYes()
	{
		SavedServerExtensions.NetworkForTests.Value = Cafe;
		var attic = Attic();
		attic.Users.Clear();
		_servers.Add(attic);
		ServerAddressChoice.Allow(attic.AddressKey(), Cafe);
		var vm = Page();

		await vm.RemoveServerCommand.ExecuteAsync(attic);

		Assert.Empty(_servers);
		Assert.False(ServerAddressChoice.Allowed("attic", Cafe));
	}

	// ---- the sign-in service: held before anything is sent, and a refusal from an away address forgets nothing

	[Fact]
	public void TheService_HoldsASavedSignIn_BeforeAnyOfItsThreeWays_AndKeepsItOnARefusalFromAway()
	{
		var service = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "JellyfinAuthenticationService.cs"));
		var saved = service[service.IndexOf("public async Task<bool> Authenticate(SavedServer server, SavedUser user, CancellationToken cancellationToken)", StringComparison.Ordinal)..];
		var held = saved.IndexOf("if (server.SignInChoice() is { AskFirst: true } held)", StringComparison.Ordinal);
		Assert.True(held > 0);
		Assert.True(held < saved.IndexOf("IsSiloNative(server, user)", StringComparison.Ordinal));   // a kept Silo session
		Assert.True(held < saved.IndexOf("Resume(server, user, cancellationToken)", StringComparison.Ordinal)); // a token
		Assert.True(held < saved.IndexOf("user.Password.Unprotect", StringComparison.Ordinal));      // a password

		// each 401 that forgets comes after the one that keeps
		var keptPassword = saved.IndexOf("else if (refusal == 401 && server.SignInIsAway())", StringComparison.Ordinal);
		Assert.True(keptPassword > 0 && keptPassword < saved.IndexOf("else if (refusal == 401)", StringComparison.Ordinal));
		var resume = service[service.IndexOf("private async Task<bool> Resume(", StringComparison.Ordinal)..];
		var keptToken = resume.IndexOf("when (refused.ResponseStatusCode is 401 && server.SignInIsAway())", StringComparison.Ordinal);
		Assert.True(keptToken > 0 && keptToken < resume.IndexOf("when (refused.ResponseStatusCode is 401)", StringComparison.Ordinal));
		var silo = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "JellyfinAuthenticationService.Silo.cs"));
		Assert.Contains("ended.Code == \"no_session\" && !server.SignInIsAway()", silo, StringComparison.Ordinal);
	}
}
