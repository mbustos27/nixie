using System.Net;
using System.Text;

namespace FluentFin.Core.Tests;

/// <summary>
/// The first update after 1.21.1 (redirects): an address is settled before any password goes out. No network: a handler
/// answers, and records every request, so "nothing secret was sent, and nothing to another host" is asserted.
/// </summary>
public sealed class ServerAddressSettleTests
{
	private const string Info = """{"Id":"0123456789abcdef0123456789abcdef","Version":"10.11.0","ServerName":"Attic"}""";
	private const string ServerId = "0123456789abcdef0123456789abcdef";

	private sealed class Answers(Func<Uri, (int Status, string? Location, string? Body)> answer) : HttpMessageHandler
	{
		public List<HttpRequestMessage> Asked { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Asked.Add(request);
			var (status, location, body) = answer(request.RequestUri!);
			var response = new HttpResponseMessage((HttpStatusCode)status) { RequestMessage = request, Content = new StringContent(body ?? "", Encoding.UTF8, "application/json") };
			if (location is not null)
			{
				response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
			}

			return Task.FromResult(response);
		}
	}

	private static void NothingSecret(Answers network, params string[] onlyHosts)
	{
		Assert.All(network.Asked, r =>
		{
			Assert.Equal(HttpMethod.Get, r.Method);
			Assert.Null(r.Content);
			Assert.Null(r.Headers.Authorization);
			Assert.False(r.Headers.Contains("X-Emby-Token"));
			Assert.EndsWith("/System/Info/Public", r.RequestUri!.AbsolutePath);
			Assert.Contains(r.RequestUri.Authority, onlyHosts);
		});
	}

	// ---- http to https on the same host: used only once the https address proves to be the server

	[Theory]
	[InlineData(301)]
	[InlineData(302)]
	[InlineData(307)]
	[InlineData(308)]
	public async Task HttpToHttps_OnTheSameHost_IsSettled_WhenTheHttpsAddressAnswersAsThisServer(int status)
	{
		var network = new Answers(u => u.Scheme == "http" ? (status, "https://media.example.org" + u.PathAndQuery, null) : (200, null, Info));

		var settled = await ServerAddressSettle.SettleAsync("http://media.example.org", ServerId, network: network);

		Assert.Equal(new SettledAddress("https://media.example.org", Changed: true), settled);
		NothingSecret(network, "media.example.org");
		Assert.Equal(2, network.Asked.Count);
	}

	[Fact]
	public async Task ATypedAddress_WithNoKnownId_IsSettled_ByAnyJellyfinServersPublicInfo()
	{
		var network = new Answers(u => u.Scheme == "http" ? (301, "https://media.example.org" + u.PathAndQuery, null) : (200, null, Info));

		Assert.Equal(new SettledAddress("https://media.example.org", Changed: true), await ServerAddressSettle.SettleAsync("http://media.example.org", network: network));
	}

	[Theory]
	[InlineData("https://media.example.org/web/", "http://media.example.org:8096/jellyfin/", "https://media.example.org/jellyfin")]   // the redirect's own path is not the server's
	[InlineData("https://media.example.org:8920/System/Info/Public", "http://media.example.org:8096", "https://media.example.org:8920")] // the new port is taken
	[InlineData("https://media.example.org/login?next=%2F", "http://media.example.org", "https://media.example.org")]
	public async Task TheSettledAddress_KeepsThePathThePersonTyped_NotTheRedirects(string location, string typed, string expected)
	{
		var network = new Answers(u => u.Scheme == "http" ? (301, location, null) : (200, null, Info));

		var settled = await ServerAddressSettle.SettleAsync(typed, ServerId, network: network);

		Assert.Equal(expected, settled.Url);
		Assert.True(settled.Changed);
		Assert.Equal(expected + "/System/Info/Public", network.Asked[1].RequestUri!.ToString());
	}

	[Theory]
	[InlineData(404, "")]                                            // the proxy rule is gone
	[InlineData(502, "")]
	[InlineData(200, "<html><title>My NAS</title></html>")]          // the device's own page
	[InlineData(200, """{"status":"ok"}""")]                        // another service's JSON
	[InlineData(302, "")]                                            // sent on again
	public async Task HttpToHttps_WhereNoJellyfinServerAnswers_IsRefused_AndTheOldAddressStays(int status, string body)
	{
		var network = new Answers(u => u.Scheme == "http" ? (301, "https://nas.example.org" + u.PathAndQuery, null) : (status, status == 302 ? "/login" : null, body));

		var settled = await ServerAddressSettle.SettleAsync("http://nas.example.org", ServerId, network: network);

		Assert.Equal(ServerAddressSettle.SecureAddressNotAServer("http://nas.example.org", "https://nas.example.org"), settled.Refused);
		Assert.Equal("https://nas.example.org", settled.Leads); // the server page may look there for a Silo server (the same host only)
		Assert.Equal("http://nas.example.org", settled.Url);
		Assert.False(settled.Changed);
		NothingSecret(network, "nas.example.org");
	}

	[Fact]
	public async Task HttpToHttps_WhereAnotherServerAnswers_IsRefused()
	{
		var network = new Answers(u => u.Scheme == "http" ? (301, "https://nas.example.org" + u.PathAndQuery, null) : (200, null, Info));

		var settled = await ServerAddressSettle.SettleAsync("http://nas.example.org", "ffffffffffffffffffffffffffffffff", network: network);

		Assert.Equal(ServerAddressSettle.SecureAddressAnotherServer("http://nas.example.org", "https://nas.example.org"), settled.Refused);
		Assert.False(settled.Changed);
	}

	[Fact]
	public async Task HttpToHttps_WhereTheHttpsAddressFails_IsRefused_SoNoPasswordGoesOverHttp()
	{
		// a certificate problem, a timeout: .NET reports both as a failed request
		var network = new Answers(u => u.Scheme == "http" ? (301, "https://media.example.org" + u.PathAndQuery, null) : throw new HttpRequestException("the certificate"));

		var settled = await ServerAddressSettle.SettleAsync("http://media.example.org", ServerId, network: network);

		Assert.Equal(ServerAddressSettle.SecureAddressSilent("http://media.example.org", "https://media.example.org"), settled.Refused);
		Assert.Equal("http://media.example.org", settled.Url);
	}

	// ---- another port

	[Fact]
	public async Task AnotherPort_OverHttps_OnTheSameHost_Passes_OnceItAnswersAsThisServer()
	{
		var network = new Answers(u => u.Port == 443 ? (301, "https://media.example.org:8920" + u.PathAndQuery, null) : (200, null, Info));

		var settled = await ServerAddressSettle.SettleAsync("https://media.example.org", ServerId, network: network);

		Assert.Equal(new SettledAddress("https://media.example.org:8920", Changed: true), settled);
	}

	[Fact]
	public async Task AnotherPort_OverHttp_IsNotFollowed_AndThePageSaysWhichAddressAnswers()
	{
		var network = new Answers(_ => (301, "http://192.0.2.20:9000/System/Info/Public", null));

		var settled = await ServerAddressSettle.SettleAsync("http://192.0.2.20:8096", network: network);

		Assert.Equal("This server is at http://192.0.2.20:9000 now. Enter that address on the server list to use it.", settled.Refused);
		Assert.Equal("http://192.0.2.20:8096", settled.Url);
		Assert.Single(network.Asked);
		NothingSecret(network, "192.0.2.20:8096");
	}

	// ---- refused outright

	[Fact]
	public async Task HttpsToHttp_IsRefused_InPlainWords_AndTheHttpAddressIsNeverAsked()
	{
		var network = new Answers(u => (302, "http://media.example.org" + u.PathAndQuery, null));

		var settled = await ServerAddressSettle.SettleAsync("https://media.example.org", network: network);

		Assert.Equal(ServerAddressSettle.LessSecure("https://media.example.org", "http://media.example.org"), settled.Refused);
		Assert.Equal("https://media.example.org", settled.Url);
		Assert.Single(network.Asked);
	}

	[Theory]
	[InlineData("http://media.example.org", "https://elsewhere.example.net/System/Info/Public", "https://elsewhere.example.net")]
	[InlineData("https://media.example.org", "https://login.example.net/portal?next=x", "https://login.example.net")]
	[InlineData("http://192.0.2.20:8096", "http://192.0.2.99:8096/System/Info/Public", "http://192.0.2.99:8096")]
	public async Task AnotherHost_IsRefused_NamedInFull_AndIsNeverAsked(string typed, string location, string named)
	{
		var network = new Answers(_ => (307, location, null));

		var settled = await ServerAddressSettle.SettleAsync(typed, network: network);

		Assert.Equal($"{typed} leads to another site, {named}. Nixie didn't send your sign-in there. If the server moved, enter its new address on the server list.", settled.Refused);
		Assert.Null(settled.Leads); // nothing looks at another host, for Silo either
		Assert.Equal(typed, settled.Url);
		Assert.Single(network.Asked);
		NothingSecret(network, new Uri(typed).Authority);
	}

	// ---- everything else leaves the address alone

	[Theory]
	[InlineData(200, null)]
	[InlineData(404, null)]
	[InlineData(401, null)]
	[InlineData(302, "/web/")]                                   // the same server, another path
	[InlineData(302, "http://192.0.2.20:8096/web/index.html")]
	[InlineData(307, null)]                                      // a redirect that names no place
	public async Task AnyOtherAnswer_LeavesTheAddressAsTyped(int status, string? location)
	{
		var network = new Answers(_ => (status, location, null));

		var settled = await ServerAddressSettle.SettleAsync("http://192.0.2.20:8096", network: network);

		Assert.Equal(new SettledAddress("http://192.0.2.20:8096"), settled);
		Assert.Single(network.Asked);
	}

	[Fact]
	public async Task NoAnswer_LeavesTheAddressAsTyped_AndASavedHttpsAddressIsNotAskedBeforeItsSignIn()
	{
		var down = new Answers(_ => throw new HttpRequestException("no answer"));
		Assert.Equal(new SettledAddress("http://192.0.2.20:8096"), await ServerAddressSettle.SettleAsync("http://192.0.2.20:8096", network: down));

		var https = new Answers(_ => (200, null, Info));
		Assert.Equal(new SettledAddress("https://media.example.org"), await ServerAddressSettle.SettleAsync("https://media.example.org", onlyUnencrypted: true, network: https));
		Assert.Empty(https.Asked);
	}

	[Fact]
	public void TheWords_AreTheCoordinatorsExactOnes_AndNoneSaysYourServer()
	{
		const string X = "http://media.example.org:8096", Y = "https://media.example.org";
		string[] words =
		[
			ServerAddressSettle.AnotherSite(X, Y), ServerAddressSettle.AnswersAt(X, Y), ServerAddressSettle.LessSecure(X, Y),
			ServerAddressSettle.SecureAddressSilent(X, Y), ServerAddressSettle.SecureAddressNotAServer(X, Y), ServerAddressSettle.SecureAddressAnotherServer(X, Y),
		];

		Assert.Equal(
		[
			$"{X} leads to another site, {Y}. Nixie didn't send your sign-in there. If the server moved, enter its new address on the server list.",
			$"This server is at {Y} now. Enter that address on the server list to use it.",
			$"{X} leads to {Y}, which isn't encrypted. Nixie didn't send your sign-in.",
			$"{X} leads to {Y}, but the secure connection failed. Nixie didn't send your sign-in. Try again later.",
			$"{X} leads to {Y}, but no Jellyfin or Silo server answered there. Nixie didn't send your sign-in. Try again later.",
			$"{X} leads to {Y}, which is a different server. Nixie didn't send your sign-in. To use that one, add it on the server list.",
		], words);
		Assert.All(words, w => Assert.DoesNotContain("your server", w, StringComparison.OrdinalIgnoreCase));
		Assert.Equal("Nixie", AppIdentity.Name); // (the words take the app's name from there)
	}
}
