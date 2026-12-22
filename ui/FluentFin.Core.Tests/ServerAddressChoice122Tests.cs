namespace FluentFin.Core.Tests;

/// <summary>
/// 1.22 (S3, S4, redone after 1.21.1's withdrawn fix): where a saved sign-in can be sent. The threat cases first: a saved
/// password or token never goes by itself to an unencrypted home-network address on a network that isn't the one the address
/// was saved on, with internet reported or not.
/// </summary>
[Collection(SharedYes)] // (its Dispose forgets every yes: never beside another class that keeps one)
public sealed class ServerAddressChoice122Tests : IDisposable
{
	/// <summary>The test classes that use <see cref="ServerAddressChoice"/>'s one store of this run's yes: one after another.</summary>
	public const string SharedYes = "the address rule's yes";

	private const string Lan = "http://192.168.1.20:8096";
	private const string LanTls = "https://nas.home.example:8920";
	private const string Open = "https://media.example.org";
	private static readonly string[] HomeNames = ["HomeWifi"];
	private static readonly NetworkFacts Home = new(true, ["HomeWifi"]);
	private static readonly NetworkFacts Cafe = new(true, ["CafeWifi"]);
	private static readonly NetworkFacts CafeCaptive = new(false, ["CafeWifi"]);

	public void Dispose() => ServerAddressChoice.Forget();

	// ---- the threat cases

	/// <summary>1.21.1's withdrawn fix: a LAN-only server's saved address got the saved password on any network with internet.</summary>
	[Fact]
	public void ALanOnlyServer_OnSomeoneElsesNetwork_IsNotSignedInToByItself()
	{
		var choice = ServerAddressChoice.Decide(Lan, "", HomeNames, Cafe);
		Assert.True(choice.AskFirst);
		Assert.Equal(Lan, choice.Url); // (the address the question names)
	}

	/// <summary>There before 1.22: "no internet reported" used the local address on every network, without asking.</summary>
	[Fact]
	public void NoInternetReported_OnSomeoneElsesNetwork_NeverUsesTheLocalAddressByItself()
	{
		Assert.True(ServerAddressChoice.Decide(Lan, "", HomeNames, CafeCaptive).AskFirst);

		// with a public address too: that one, never the local one
		var both = ServerAddressChoice.Decide(Lan, Open, HomeNames, CafeCaptive);
		Assert.Equal(new AddressChoice(Open, false), both);
	}

	[Fact]
	public void NoNetworkNamesAtAll_ProveNothing()
	{
		// saved with no names, on a network with none: not "the network it was saved on"
		Assert.True(ServerAddressChoice.Decide(Lan, "", [], new NetworkFacts(true, [])).AskFirst);
		Assert.True(ServerAddressChoice.Decide(Lan, "", [], new NetworkFacts(false, [])).AskFirst);
		Assert.False(ServerAddressChoice.OnItsNetwork([], new NetworkFacts(true, [])));
	}

	public static TheoryData<bool, bool, string, string> Rows()
	{
		var rows = new TheoryData<bool, bool, string, string>();
		foreach (var internet in (bool[])[true, false])
		{
			foreach (var atHome in (bool[])[true, false])
			{
				foreach (var local in (string[])["", Lan, LanTls])
				{
					foreach (var open in (string[])["", Open, "http://media.example.org:8096"])
					{
						rows.Add(internet, atHome, local, open);
					}
				}
			}
		}

		return rows;
	}

	/// <summary>Every combination: the one way a secret goes to an unencrypted local address by itself is on its own network.</summary>
	[Theory]
	[MemberData(nameof(Rows))]
	public void AnUnencryptedLocalAddress_GetsASavedSignInByItself_OnlyOnItsOwnNetwork(bool internet, bool atHome, string local, string open)
	{
		var now = new NetworkFacts(internet, atHome ? ["HomeWifi"] : ["CafeWifi"]);
		var choice = ServerAddressChoice.Decide(local, open, HomeNames, now);

		if (choice.Url == Lan && !atHome)
		{
			Assert.True(choice.AskFirst, "an unencrypted home-network address away from its network must ask first");
		}

		if (choice.AskFirst)
		{
			Assert.Equal(Lan, choice.Url); // asking is only ever about the unencrypted local address
			Assert.False(atHome);
			Assert.Equal("", open);
		}

		// S3, S4: never an empty address while the server has one
		Assert.Equal(local.Length == 0 && open.Length == 0, choice.Url.Length == 0);
		// away from its network the public address is used whenever there is one
		if (!atHome && open.Length > 0)
		{
			Assert.Equal(new AddressChoice(open, false), choice);
		}

		// on its network: the local one, by itself, as always
		if (atHome && local.Length > 0)
		{
			Assert.Equal(new AddressChoice(local, false), choice);
		}
	}

	// ---- what lets a sign-in go on

	[Fact]
	public void AnEncryptedLocalAddress_IsCheckedByItsCertificate_SoNoQuestion()
	{
		Assert.Equal(new AddressChoice(LanTls, false), ServerAddressChoice.Decide(LanTls, "", HomeNames, Cafe));
		Assert.True(ServerAddressChoice.IsEncrypted(LanTls));
		Assert.False(ServerAddressChoice.IsEncrypted(Lan));
		Assert.False(ServerAddressChoice.IsEncrypted(""));
		Assert.False(ServerAddressChoice.IsEncrypted(null));
	}

	[Fact]
	public void ThePersonsYes_IsForThatServer_OnThatNetwork_InThisRun()
	{
		Assert.False(ServerAddressChoice.Allowed("server-1", Cafe));
		ServerAddressChoice.Allow("server-1", Cafe);

		Assert.True(ServerAddressChoice.Allowed("server-1", Cafe));
		Assert.Equal(new AddressChoice(Lan, false), ServerAddressChoice.Decide(Lan, "", HomeNames, Cafe, allowed: ServerAddressChoice.Allowed("server-1", Cafe)));
		// not another network, not another server, not the same network once its internet state changed
		Assert.False(ServerAddressChoice.Allowed("server-1", new NetworkFacts(true, ["HotelWifi"])));
		Assert.False(ServerAddressChoice.Allowed("server-2", Cafe));
		Assert.False(ServerAddressChoice.Allowed("server-1", CafeCaptive));
		Assert.False(ServerAddressChoice.Allowed(null, Cafe));

		ServerAddressChoice.Forget("server-1"); // the server was removed
		Assert.False(ServerAddressChoice.Allowed("server-1", Cafe));
	}

	/// <summary>A server on this PC is this PC on every network: never a question (and no network at all is the usual case).</summary>
	[Theory]
	[InlineData("http://localhost:8096")]
	[InlineData("http://127.0.0.1:8096")]
	[InlineData("http://[::1]:8096")]
	public void AServerOnThisPc_IsNeverAskedAbout(string address)
	{
		Assert.True(ServerAddressChoice.IsThisPc(address));
		Assert.Equal(new AddressChoice(address, false), ServerAddressChoice.Decide(address, "", [], new NetworkFacts(false, [])));
		Assert.Equal(new AddressChoice(address, false), ServerAddressChoice.Decide(address, "", HomeNames, Cafe));
		Assert.False(ServerAddressChoice.IsAway(address, HomeNames, Cafe));
		Assert.False(ServerAddressChoice.IsThisPc(Lan));
		Assert.False(ServerAddressChoice.IsThisPc("http://localhost.example.org"));
		Assert.False(ServerAddressChoice.IsThisPc(""));
	}

	/// <summary>
	/// A 401 from a device at a borrowed address must not make Nixie forget the sign-in: "away" stays true after the person's
	/// yes (the yes lets the sign-in go; it proves nothing about who answers).
	/// </summary>
	[Fact]
	public void Away_StaysTrueAfterThePersonsYes_AndIsFalseOnItsNetwork()
	{
		ServerAddressChoice.Allow("server-1", Cafe);
		Assert.True(ServerAddressChoice.IsAway(Lan, HomeNames, Cafe));
		Assert.True(ServerAddressChoice.IsAway(Lan, HomeNames, CafeCaptive));
		Assert.False(ServerAddressChoice.IsAway(Lan, HomeNames, Home));
		Assert.False(ServerAddressChoice.IsAway(LanTls, HomeNames, Cafe));
		Assert.False(ServerAddressChoice.IsAway("", HomeNames, Cafe));
		var refused = ServerAddressChoice.RefusedAway("Attic", Lan);
		Assert.Equal($"The device at {Lan} refused the sign-in to Attic. The saved sign-in is kept: this isn't Attic's network, so it may be another device.", refused);
	}

	[Fact]
	public void TheWords_NameTheAddress_SayWhy_AndWhatThePersonCanDo()
	{
		var notice = ServerAddressChoice.NotByItself("Attic", Lan);
		Assert.Equal($"{AppIdentity.Name} didn't sign in to Attic by itself: this isn't Attic's network, and its address, {Lan}, isn't encrypted. Select Attic in the list to sign in here.", notice);
		var ask = ServerAddressChoice.AskWords("Attic", Lan);
		Assert.Equal($"This isn't Attic's network. Its address, {Lan}, isn't encrypted, so another device here could get your sign-in. Select Attic again to sign in anyway.", ask);
		var typed = ServerAddressChoice.NotSentYet("Attic", Lan);
		Assert.Equal($"The password wasn't sent: this isn't Attic's network, and its address, {Lan}, isn't encrypted. Go back to the server list and select Attic to sign in here.", typed);
		// each says the risk (not encrypted, not its network) in two lines of the server list's card at most, not five
		Assert.All(new[] { notice, ask, typed }, words => Assert.True(words.Length - Lan.Length <= 160, words));
		Assert.All(new[] { notice, ask, typed }, words => Assert.Contains("isn't encrypted", words, StringComparison.Ordinal));
		Assert.DoesNotContain("your server", notice + ask, StringComparison.OrdinalIgnoreCase);
	}

	// ---- a network with no name of its own is never remembered

	[Theory]
	[InlineData("Network", true)]
	[InlineData("Network 2", true)]
	[InlineData("network 17", true)]
	[InlineData(" Network 3 ", true)]
	[InlineData("Unidentified network", true)]
	[InlineData("Identifying...", true)]
	[InlineData("", true)]
	[InlineData("   ", true)]
	[InlineData("HomeWifi", false)]
	[InlineData("Network of the Attic", false)]
	[InlineData("Network 2a", false)]
	[InlineData("Network2", false)]
	[InlineData("Network ", true)]
	[InlineData("My Network", false)]
	public void AGeneralNetworkName_IsKnown(string name, bool generic)
	{
		Assert.Equal(generic, ServerAddressChoice.IsGenericName(name));
		Assert.Equal(!generic, ServerAddressChoice.CanRemember(new NetworkFacts(true, [name])));
	}

	[Fact]
	public void ANetworkWithNoNameOfItsOwn_IsNeverARememberedOne()
	{
		var hotelCable = new NetworkFacts(true, ["Network 2"]);
		Assert.False(ServerAddressChoice.CanRemember(new NetworkFacts(true, [])));
		Assert.False(ServerAddressChoice.CanRemember(new NetworkFacts(true, ["Network", "Unidentified network"])));
		Assert.True(ServerAddressChoice.CanRemember(new NetworkFacts(true, ["Network 2", "HomeWifi"]))); // one name of its own is enough

		// a remembered list that holds such a name (it can't be added now) is not honored: the address is still asked about
		string[][] remembered = [["Network 2"], ["CafeWifi"]];
		Assert.Same(HomeNames, ServerAddressChoice.KnownNames(HomeNames, remembered, hotelCable));
		Assert.True(ServerAddressChoice.Decide(Lan, "", ServerAddressChoice.KnownNames(HomeNames, remembered, hotelCable), hotelCable).AskFirst);
		Assert.Same(Cafe.Names, ServerAddressChoice.KnownNames(HomeNames, remembered, Cafe));

		// and the question says why it is asked each time, naming what Windows calls the network
		Assert.Equal(" Windows calls this network only “Network 2”, so Nixie asks each time.", ServerAddressChoice.AskEachTime(hotelCable));
		Assert.Equal(" Windows gives no name for this network, so Nixie asks each time.", ServerAddressChoice.AskEachTime(new NetworkFacts(false, [])));
	}

	// ---- a home-network address saved as the public one (a private IPv6 address, until 1.22) is read as a local one

	[Theory]
	[InlineData("http://[fd00::20]:8096", true)]                 // unique local
	[InlineData("http://[fe80::1ff:fe23:4567:890a]:8096", true)] // link-local
	[InlineData("http://[fec0::20]:8096", true)]                 // site-local (old)
	[InlineData("http://[::ffff:192.168.1.20]:8096", true)]      // an IPv4 home address written as IPv6
	[InlineData("https://[fd00::20]:8920", true)]
	[InlineData("http://192.168.1.20:8096", true)]
	[InlineData("http://10.1.2.3", true)]
	[InlineData("http://172.16.0.9:8096", true)]
	[InlineData("http://172.32.0.9:8096", false)]
	[InlineData("http://169.254.10.20:8096", true)]
	[InlineData("http://[2001:db8::20]:8096", false)]            // a public IPv6 address
	[InlineData("http://[::1]:8096", false)]                     // this PC: never asked about, on any network
	[InlineData("http://127.0.0.1:8096", false)]
	[InlineData("http://192.0.2.7:8096", false)]
	[InlineData("http://nas.home.example:8096", false)]          // a name: nothing is looked up on this path
	[InlineData("fd00::20", false)]
	[InlineData("", false)]
	[InlineData(null, false)]
	public void AnAddressWrittenAsAHomeNetworkIp_IsKnown(string? url, bool home) =>
		Assert.Equal(home, ServerAddressChoice.IsHomeLiteral(url));

	[Theory]
	[InlineData("http://[fd00::20]:8096")]
	[InlineData("http://[fe80::1ff:fe23:4567:890a]:8096")]
	public void APrivateIPv6Address_SavedAsThePublicOne_IsALocalOne_AskedAboutOnEveryNetworkItWasNotRememberedOn(string saved)
	{
		// as 1.21 saved it: the public address, no local one, no network
		var (local, open) = ServerAddressChoice.Effective("", saved);
		Assert.Equal((saved, ""), (local, open));

		// until 1.22 this answered (saved, AskFirst: false) on every network: the saved sign-in went there by itself
		foreach (var network in (NetworkFacts[])[Home, Cafe, CafeCaptive, new NetworkFacts(true, [])])
		{
			Assert.Equal(new AddressChoice(saved, true), ServerAddressChoice.Decide(local, open, [], network));
			Assert.True(ServerAddressChoice.IsAway(local, [], network));
		}

		// the person's yes lets it go, and a network remembered for it (the offer) stops the question there only
		Assert.Equal(new AddressChoice(saved, false), ServerAddressChoice.Decide(local, open, [], Home, allowed: true));
		string[][] remembered = [["HomeWifi"]];
		Assert.False(ServerAddressChoice.Decide(local, open, ServerAddressChoice.KnownNames([], remembered, Home), Home).AskFirst);
		Assert.True(ServerAddressChoice.Decide(local, open, ServerAddressChoice.KnownNames([], remembered, Cafe), Cafe).AskFirst);
	}

	[Fact]
	public void Effective_LeavesEveryOtherPairAsItIs_AndNeverKeepsAHomeAddressAsThePublicOne()
	{
		Assert.Equal((Lan, Open), ServerAddressChoice.Effective(Lan, Open));
		Assert.Equal(("", Open), ServerAddressChoice.Effective("", Open));
		Assert.Equal(("", Open), ServerAddressChoice.Effective(null, Open));
		Assert.Equal((Lan, ""), ServerAddressChoice.Effective(Lan, " "));
		Assert.Equal(("", "http://[2001:db8::20]:8096"), ServerAddressChoice.Effective("", "http://[2001:db8::20]:8096"));
		Assert.Equal(("", "http://media.example.org:8096"), ServerAddressChoice.Effective("", "http://media.example.org:8096"));

		// with a local address of its own, that one stays the local one, and the home address is not the public one: away,
		// the local address is asked about (it was: the "public" one, by itself)
		var (local, open) = ServerAddressChoice.Effective(Lan, "http://[fd00::20]:8096");
		Assert.Equal((Lan, ""), (local, open));
		Assert.Equal(new AddressChoice(Lan, false), ServerAddressChoice.Decide(local, open, HomeNames, Home));
		Assert.Equal(new AddressChoice(Lan, true), ServerAddressChoice.Decide(local, open, HomeNames, Cafe));

		// encrypted: local by the same reading, and never asked about (its certificate is checked)
		var (tls, none) = ServerAddressChoice.Effective("", "https://[fd00::20]:8920");
		Assert.Equal(new AddressChoice("https://[fd00::20]:8920", false), ServerAddressChoice.Decide(tls, none, [], Cafe));
	}

	// ---- an address typed for a saved server (the recheck's Major)

	[Theory]
	[InlineData("http://192.168.1.20:8096", "http://192.168.1.20:8096/", true)]   // a trailing slash
	[InlineData("http://NAS.home.example:8096", "http://nas.home.example:8096", true)] // the host's case
	[InlineData("HTTP://192.168.1.20:8096", "http://192.168.1.20:8096", true)]
	[InlineData("http://nas.home.example", "http://nas.home.example:80/", true)]  // the scheme's own port, written or not
	[InlineData("https://nas.home.example", "https://nas.home.example:443", true)]
	[InlineData("http://nas.home.example/jellyfin/", "http://nas.home.example/jellyfin", true)]
	[InlineData(" http://192.168.1.20:8096 ", "http://192.168.1.20:8096", true)]
	[InlineData("http://192.168.1.20:8096", "https://192.168.1.20:8096", false)]  // another scheme
	[InlineData("http://192.168.1.20:8096", "http://192.168.1.20:8097", false)]
	[InlineData("http://192.168.1.20:8096", "http://192.168.1.21:8096", false)]
	[InlineData("http://nas.home.example/jellyfin", "http://nas.home.example/Jellyfin", false)]
	[InlineData("http://nas.home.example/a", "http://nas.home.example/b", false)]
	[InlineData("", "", false)]
	[InlineData(null, "http://192.168.1.20:8096", false)]
	public void TwoWaysToWriteOneAddress_AreOneAddress(string? a, string? b, bool same)
	{
		Assert.Equal(same, ServerAddressChoice.SameAddress(a, b));
		Assert.Equal(same, ServerAddressChoice.SameAddress(b, a));
	}

	[Fact]
	public void ATypedAddress_IsKeptForItsServer_OnItsNetwork_ForThisRunOnly()
	{
		ServerAddressChoice.Typed("server-1", "http://192.168.1.77:8096", local: true, Cafe);

		Assert.Equal(("http://192.168.1.77:8096", true), ServerAddressChoice.TypedFor("server-1", Cafe));
		Assert.Null(ServerAddressChoice.TypedFor("server-1", Home));         // another network: not there
		Assert.Null(ServerAddressChoice.TypedFor("server-1", CafeCaptive));  // nor the same name in another state
		Assert.Null(ServerAddressChoice.TypedFor("server-2", Cafe));
		Assert.Null(ServerAddressChoice.TypedFor(null, Cafe));

		ServerAddressChoice.ForgetTyped("server-1");
		Assert.Null(ServerAddressChoice.TypedFor("server-1", Cafe));

		ServerAddressChoice.Typed("server-1", "http://192.168.1.77:8096", local: true, Cafe);
		ServerAddressChoice.Forget("server-1");                               // the server was removed
		Assert.Null(ServerAddressChoice.TypedFor("server-1", Cafe));
	}
}
