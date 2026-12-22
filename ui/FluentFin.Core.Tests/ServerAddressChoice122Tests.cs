namespace FluentFin.Core.Tests;

/// <summary>
/// 1.22 (S3, S4, redone after 1.21.1's withdrawn fix): where a saved sign-in can be sent. The threat cases first: a saved
/// password or token never goes by itself to an unencrypted home-network address on a network that isn't the one the address
/// was saved on, with internet reported or not.
/// </summary>
public sealed class ServerAddressChoice122Tests : IDisposable
{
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
		Assert.Contains("The saved sign-in is kept", refused, StringComparison.Ordinal);
		Assert.Contains(Lan, refused, StringComparison.Ordinal);
	}

	[Fact]
	public void TheWords_NameTheAddress_SayWhy_AndWhatThePersonCanDo()
	{
		var notice = ServerAddressChoice.NotByItself("Attic", Lan);
		Assert.Contains("didn't sign in to Attic by itself", notice, StringComparison.Ordinal);
		Assert.Contains(Lan, notice, StringComparison.Ordinal);
		Assert.EndsWith("Select Attic in the list to sign in here.", notice, StringComparison.Ordinal);
		var ask = ServerAddressChoice.AskWords("Attic", Lan);
		Assert.Contains(Lan, ask, StringComparison.Ordinal);
		Assert.EndsWith("Select Attic again to sign in anyway.", ask, StringComparison.Ordinal);
		Assert.DoesNotContain("your server", notice + ask, StringComparison.OrdinalIgnoreCase);
	}
}
