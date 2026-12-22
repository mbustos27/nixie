using System.Net;

namespace FluentFin.Core.Tests;

/// <summary>
/// The first update after 1.21.1 (redirects): an address is settled before any password goes out. No network: a handler
/// answers, and records every request, so "nothing secret was sent, and nothing to another host" is asserted.
/// </summary>
public sealed class ServerAddressSettleTests
{
	private sealed class Answers(Func<Uri, (int Status, string? Location)> answer) : HttpMessageHandler
	{
		public List<HttpRequestMessage> Asked { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Asked.Add(request);
			var (status, location) = answer(request.RequestUri!);
			var response = new HttpResponseMessage((HttpStatusCode)status) { RequestMessage = request };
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

	[Theory]
	[InlineData(301)]
	[InlineData(302)]
	[InlineData(307)]
	[InlineData(308)]
	public async Task HttpToHttps_OnTheSameHost_IsSettledToTheHttpsAddress(int status)
	{
		var network = new Answers(u => u.Scheme == "http" ? (status, "https://media.example.org" + u.PathAndQuery) : (200, null));

		var settled = await ServerAddressSettle.SettleAsync("http://media.example.org", network: network);

		Assert.Equal(new SettledAddress("https://media.example.org", Changed: true), settled);
		NothingSecret(network, "media.example.org");
		Assert.Equal(2, network.Asked.Count); // the https address was asked too: it answers
	}

	[Fact]
	public async Task HttpToHttps_KeepsTheAddressesPath_AndTakesTheNewPort()
	{
		var network = new Answers(u => u.Scheme == "http" ? (301, "https://media.example.org:8920" + u.PathAndQuery) : (200, null));

		var settled = await ServerAddressSettle.SettleAsync("http://media.example.org:8096/jellyfin/", network: network);

		Assert.Equal("https://media.example.org:8920/jellyfin", settled.Url);
		Assert.True(settled.Changed);
	}

	[Fact]
	public async Task HttpsToHttp_IsRefused_InPlainWords_AndTheHttpAddressIsNeverAsked()
	{
		var network = new Answers(u => (302, "http://media.example.org" + u.PathAndQuery));

		var settled = await ServerAddressSettle.SettleAsync("https://media.example.org", network: network);

		Assert.Equal(ServerAddressSettle.LessSecure("media.example.org"), settled.Refused);
		Assert.Equal("https://media.example.org", settled.Url);
		Assert.False(settled.Changed);
		Assert.Single(network.Asked);
		NothingSecret(network, "media.example.org");
	}

	[Theory]
	[InlineData("http://media.example.org", "https://elsewhere.example.net/System/Info/Public", "elsewhere.example.net")]
	[InlineData("https://media.example.org", "https://elsewhere.example.net/System/Info/Public", "elsewhere.example.net")]
	[InlineData("http://192.0.2.20:8096", "http://192.0.2.99:8096/System/Info/Public", "192.0.2.99:8096")]
	public async Task AnotherHost_IsRefused_InPlainWords_AndIsNeverAsked(string typed, string location, string named)
	{
		var network = new Answers(_ => (307, location));

		var settled = await ServerAddressSettle.SettleAsync(typed, network: network);

		Assert.Equal(ServerAddressSettle.AnotherHost(new Uri(typed).Authority, named), settled.Refused);
		Assert.Equal(typed, settled.Url);
		Assert.Single(network.Asked);
		NothingSecret(network, new Uri(typed).Authority);
	}

	[Fact]
	public async Task AnotherPort_OnTheSameHost_IsNotFollowed_AndThePageSaysWhichAddressAnswers()
	{
		var network = new Answers(_ => (301, "http://192.0.2.20:9000/System/Info/Public"));

		var settled = await ServerAddressSettle.SettleAsync("http://192.0.2.20:8096", network: network);

		Assert.Equal("This server answers at http://192.0.2.20:9000, not at http://192.0.2.20:8096. Nixie sent nothing there. To use that address, enter it on the server list.", settled.Refused);
		Assert.Equal("http://192.0.2.20:8096", settled.Url);
		Assert.Single(network.Asked);
		NothingSecret(network, "192.0.2.20:8096");
	}

	[Fact]
	public async Task HttpToHttps_ThenOnToAnotherHost_IsRefused_AndKeepsTheTypedAddress()
	{
		var network = new Answers(u => u.Scheme == "http" ? (301, "https://media.example.org" + u.PathAndQuery) : (302, "https://login.example.net/"));

		var settled = await ServerAddressSettle.SettleAsync("http://media.example.org", network: network);

		Assert.NotNull(settled.Refused);
		Assert.Equal("http://media.example.org", settled.Url);
		NothingSecret(network, "media.example.org");
	}

	[Theory]
	[InlineData(200, null)]
	[InlineData(404, null)]
	[InlineData(401, null)]
	[InlineData(302, "/web/")]                                   // the same server, another path
	[InlineData(302, "http://192.0.2.20:8096/web/index.html")]
	[InlineData(307, null)]                                      // a redirect that names no place
	public async Task AnyOtherAnswer_LeavesTheAddressAsTyped(int status, string? location)
	{
		var network = new Answers(_ => (status, location));

		var settled = await ServerAddressSettle.SettleAsync("http://192.0.2.20:8096", network: network);

		Assert.Equal(new SettledAddress("http://192.0.2.20:8096"), settled);
		Assert.Single(network.Asked);
	}

	[Fact]
	public async Task NoAnswer_LeavesTheAddressAsTyped_AndASavedHttpsAddressIsNotAskedAtAll()
	{
		var down = new Answers(_ => throw new HttpRequestException("no answer"));
		Assert.Equal(new SettledAddress("http://192.0.2.20:8096"), await ServerAddressSettle.SettleAsync("http://192.0.2.20:8096", network: down));

		var https = new Answers(_ => (200, null));
		Assert.Equal(new SettledAddress("https://media.example.org"), await ServerAddressSettle.SettleAsync("https://media.example.org", onlyUnencrypted: true, network: https));
		Assert.Empty(https.Asked);
	}

	[Fact]
	public async Task ARedirectWithoutEnd_LeavesTheAddressAsTyped_AfterAFewSteps()
	{
		var n = 0;
		var network = new Answers(u => (301, $"https://media.example.org:{9000 + ++n}{u.PathAndQuery}"));

		var settled = await ServerAddressSettle.SettleAsync("http://media.example.org", network: network);

		// (https to https on another port is another service: refused at the second step)
		Assert.NotNull(settled.Refused);
		Assert.Equal("http://media.example.org", settled.Url);
		Assert.True(network.Asked.Count <= 3);
	}
}
