using System.Net;
using FluentFin.Core.Services;
using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.9.1 (silo): the server-add box given an address that answers a web page (the owner typed Silo's web app address: HTML where
/// /System/Info/Public's JSON was asked for) said "Something went wrong talking to ...". It says whose page it is, and offers the same
/// host's port 8096 only for a page that is clearly Silo's. From the contract and the owner's report, not a captured Silo page.
/// </summary>
[Collection(nameof(SerilogCapture))]
public sealed class Silo191WebPageTests : IDisposable
{
	private readonly HttpListener _listener = new();
	private readonly string _url;
	private string _page = "";

	public Silo191WebPageTests()
	{
		var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		_url = $"http://127.0.0.1:{port}";
		_listener.Prefixes.Add(_url + "/");
		_listener.Start();
		_ = Task.Run(async () =>
		{
			while (_listener.IsListening)
			{
				try
				{
					var context = await _listener.GetContextAsync();
					var bytes = System.Text.Encoding.UTF8.GetBytes(_page);
					context.Response.ContentType = "text/html; charset=utf-8";
					context.Response.ContentLength64 = bytes.Length;
					await context.Response.OutputStream.WriteAsync(bytes);
					context.Response.Close();
				}
				catch (Exception)
				{
					return;
				}
			}
		});
	}

	public void Dispose()
	{
		JellyfinAuthenticationService.Probe = null;
		_listener.Close();
	}

	private const string SiloPage = "<!doctype html><html><head><title>Silo</title><script type=\"module\" src=\"/assets/silo-app.js\"></script></head><body></body></html>";

	[Fact]
	public async Task ASiloWebPage_IsSaidPlainly_AndTheSameHostOn8096IsOffered_WhenItAnswersAsJellyfin()
	{
		_page = SiloPage;
		var probed = new List<string>();
		JellyfinAuthenticationService.Probe = (address, _) => { probed.Add(address); return Task.FromResult(true); };

		var (info, error) = await JellyfinAuthenticationService.GetPublicInfo(_url);

		Assert.Null(info);
		Assert.Equal(["http://127.0.0.1:8096"], probed); // the one request, to port 8096 of the same host
		Assert.Equal("This is a Silo server's own address, and the same host answers as a Jellyfin server on port 8096. Use http://127.0.0.1:8096 instead.", error);
		Assert.DoesNotContain("Something went wrong", error);
		Assert.DoesNotContain("your server", error, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task ASiloWebPage_WhenPort8096DoesNotAnswer_SaysWhereSiloServesApps_AndOffersNothing()
	{
		_page = SiloPage;
		JellyfinAuthenticationService.Probe = (_, _) => Task.FromResult(false);

		var (_, error) = await JellyfinAuthenticationService.GetPublicInfo(_url);

		Assert.Equal(JellyfinAuthenticationService.SiloPageText, error);
		Assert.Equal("This is a Silo server's own address. Nixie signs in to Silo through Silo's address for apps like Nixie; ask the server's owner for it (often the address the server had before Silo).", error);
		Assert.DoesNotContain("8096", error); // no port is promised
	}

	[Fact]
	public async Task AnyOtherWebPage_GetsThePlainLine_AndNoSecondRequest()
	{
		_page = "<html><head><title>Router login</title></head><body>hello</body></html>";
		var probed = 0;
		JellyfinAuthenticationService.Probe = (_, _) => { probed++; return Task.FromResult(true); };

		var (info, error) = await JellyfinAuthenticationService.GetPublicInfo(_url);

		Assert.Null(info);
		Assert.Equal("This address answered with a web page, not a Jellyfin server. Check the address with whoever runs the server.", error);
		Assert.Equal(0, probed);
	}

	[Fact]
	public async Task ASiloPageAlreadyOn8096_IsNotProbed()
	{
		var probed = 0;
		var page = new HtmlAnswer { Head = SiloPage };

		var text = await JellyfinAuthenticationService.DescribeWebPage("http://silo.example:8096", page, CancellationToken.None, (_, _) => { probed++; return Task.FromResult(true); });

		Assert.Equal(JellyfinAuthenticationService.SiloPageText, text);
		Assert.Equal(0, probed);
	}
}
