namespace FluentFin.Core.Tests;

/// <summary>
/// The rule for Requests (Jellyseerr): nothing is sent by itself to an unencrypted address that isn't this PC, on a network
/// not remembered for THAT address. The app's side (what is sent, the page) is FluentFin.Tests' JellyseerrAskTests.
/// </summary>
[Collection(ServerAddressChoice122Tests.SharedYes)]
public sealed class JellyseerrAskTests : IDisposable
{
	private const string Lan = "http://192.168.1.60:5055";
	private static readonly NetworkFacts Home = new(true, ["HomeWifi"]);
	private static readonly NetworkFacts Cafe = new(true, ["CafeWifi"]);
	private readonly Dictionary<string, List<List<string>>> _remembered = [];

	public void Dispose() => ServerAddressChoice.Forget(JellyseerrAsk.KeyOf(Lan));

	[Theory]
	[InlineData("http://192.168.1.60:5055", true)]
	[InlineData("http://requests.home.example:5055", true)]   // a name is no better: unencrypted is unencrypted
	[InlineData("http://203.0.113.7:5055", true)]
	[InlineData("https://requests.example", false)]
	[InlineData("http://localhost:5055", false)]
	[InlineData("http://127.0.0.1:5055", false)]
	[InlineData("http://[::1]:5055", false)]
	[InlineData("", false)]
	[InlineData(null, false)]
	public void OnlyAnUnencryptedAddress_ThatIsNotThisPc_IsAskedAbout(string? url, bool asks)
	{
		Assert.Equal(asks, JellyseerrAsk.Risky(url));
		Assert.Equal(asks, JellyseerrAsk.AsksFirst(url, _remembered, Home));
		Assert.Equal(asks, JellyseerrAsk.AsksFirst(url, null, new NetworkFacts(false, [])));
	}

	[Fact]
	public void ANetworkIsRemembered_ForOneAddress_ByItsNames_AndForgottenWithIt()
	{
		Assert.True(JellyseerrAsk.AsksFirst(Lan, _remembered, Cafe));

		Assert.True(JellyseerrAsk.Remember(Lan, _remembered, Cafe));
		Assert.False(JellyseerrAsk.Remember(Lan + "/", _remembered, Cafe));       // once; the address in another spelling is the same
		Assert.False(JellyseerrAsk.AsksFirst("HTTP://192.168.1.60:5055/", _remembered, Cafe));
		ServerAddressChoice.Forget(JellyseerrAsk.KeyOf(Lan));                     // a new run: what was saved still holds
		Assert.False(JellyseerrAsk.AsksFirst(Lan, _remembered, Cafe));
		Assert.True(JellyseerrAsk.AsksFirst(Lan, _remembered, Home));             // another network
		Assert.True(JellyseerrAsk.AsksFirst(Lan, _remembered, new NetworkFacts(true, ["CafeWifi", "Hotspot"])));
		Assert.True(JellyseerrAsk.AsksFirst("http://192.168.1.61:5055", _remembered, Cafe)); // another address on that network

		Assert.True(JellyseerrAsk.Forget(Lan, _remembered));
		Assert.Empty(_remembered);
		Assert.True(JellyseerrAsk.AsksFirst(Lan, _remembered, Cafe));
		Assert.False(JellyseerrAsk.Forget(Lan, _remembered));
	}

	[Theory]
	[InlineData("Network")]
	[InlineData("Network 2")]
	[InlineData("Unidentified network")]
	[InlineData(null)]
	public void ANetworkWithOnlyAGeneralName_OrNone_IsNeverRemembered_TheYesHoldsForThisRun(string? name)
	{
		var here = new NetworkFacts(true, name is null ? [] : [name]);

		Assert.False(JellyseerrAsk.Remember(Lan, _remembered, here));
		Assert.Empty(_remembered);
		Assert.False(JellyseerrAsk.AsksFirst(Lan, _remembered, here));             // this run
		ServerAddressChoice.Forget(JellyseerrAsk.KeyOf(Lan));
		Assert.True(JellyseerrAsk.AsksFirst(Lan, _remembered, here));              // a new run

		// and a name kept by hand in the settings is not believed either
		_remembered[JellyseerrAsk.Normal(Lan)] = [[.. here.Names]];
		Assert.True(JellyseerrAsk.AsksFirst(Lan, _remembered, here));
		Assert.Contains("asks each time", JellyseerrAsk.Question(Lan, here), StringComparison.Ordinal);
	}

	[Fact]
	public void TheWords()
	{
		Assert.Equal("Sign in to Jellyseerr at http://192.168.1.60:5055 on this network? It isn't encrypted, so only do this on a network you trust.", JellyseerrAsk.Question(Lan, Cafe));
		Assert.Equal("Sign in", JellyseerrAsk.Button);
		Assert.Equal("Couldn't sign in to Jellyseerr at http://192.168.1.60:5055. Check the address, then try again.", JellyseerrAsk.NotSignedIn(Lan));
	}
}
