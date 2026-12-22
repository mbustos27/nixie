using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentFin.Core.Services;
using Jellyfin.Sdk;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// 1.22 (the security review's question b): what a redirect does to a password or a token. Two listeners on this PC only: the
/// "server" answers every request with a redirect to the other one, which records what arrives. The app's Jellyfin HTTP
/// clients (the sign-in's and the signed-in one's) must not carry a password or a token to another host, port or scheme than
/// the server's own. Kiota's redirect handler drops the Authorization header for another host, but sent the body again (a
/// 307 or 308 keeps the method), so a typed password went along.
/// </summary>
public sealed class RedirectCredentials122Tests : IDisposable
{
	private const string Password = "a-typed-password-0123";
	private const string Token = "a-saved-token-0123456789";

	private readonly HttpListener _server = new();
	private readonly HttpListener _other = new();
	private readonly string _serverUrl;
	private readonly string _otherUrl;
	private readonly List<(string Path, string Authorization, string Body)> _arrived = [];
	private readonly CancellationTokenSource _stop = new();
	private int _status = 307;
	private int _asked;

	public RedirectCredentials122Tests()
	{
		// two different hosts for the same PC, so "another host" is real: localhost and 127.0.0.1
		_serverUrl = $"http://localhost:{FreePort()}";
		_otherUrl = $"http://127.0.0.1:{FreePort()}";
		_server.Prefixes.Add(_serverUrl + "/");
		_other.Prefixes.Add(_otherUrl + "/");
		_server.Start();
		_other.Start();
		_ = Serve(_server, redirect: true);
		_ = Serve(_other, redirect: false);
	}

	public void Dispose()
	{
		_stop.Cancel();
		_server.Close();
		_other.Close();
	}

	private static int FreePort()
	{
		var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		return port;
	}

	private async Task Serve(HttpListener listener, bool redirect)
	{
		while (!_stop.IsCancellationRequested)
		{
			HttpListenerContext context;
			try
			{
				context = await listener.GetContextAsync();
			}
			catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
			{
				return;
			}

			using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
			var body = await reader.ReadToEndAsync();
			if (redirect)
			{
				Interlocked.Increment(ref _asked);
				context.Response.StatusCode = _status;
				context.Response.RedirectLocation = _otherUrl + context.Request.Url!.PathAndQuery;
			}
			else
			{
				lock (_arrived)
				{
					// (the address with its query: the socket's token travels there)
					_arrived.Add((context.Request.RawUrl ?? "", string.Join("\n", context.Request.Headers.AllKeys.Select(k => k + ": " + context.Request.Headers[k])), body));
				}

				context.Response.StatusCode = 401;
			}

			context.Response.Close();
		}
	}

	private JellyfinApiClient Client(HttpClient http, string? token)
	{
		var settings = new JellyfinSdkSettings();
		settings.SetServerUrl(_serverUrl);
		settings.Initialize("tests", "1.0", "a-pc", "a-device");
		if (token is not null)
		{
			settings.SetAccessToken(token);
		}

		return new JellyfinApiClient(new JellyfinRequestAdapter(new JellyfinAuthenticationProvider(settings), settings, http));
	}

	private static async Task Try(Func<Task> ask)
	{
		try
		{
			await ask().WaitAsync(TimeSpan.FromSeconds(20));
		}
		catch (Exception ex) when (ex is not TimeoutException)
		{
			// (a refusal, or the redirect not followed: what arrived where is what is asserted)
		}
	}

	private void NothingSecretArrivedElsewhere(bool nothingAtAll = true)
	{
		lock (_arrived)
		{
			Assert.DoesNotContain(_arrived, r => r.Body.Contains(Password, StringComparison.Ordinal));
			Assert.DoesNotContain(_arrived, r => r.Authorization.Contains(Token, StringComparison.Ordinal));
			Assert.DoesNotContain(_arrived, r => r.Path.Contains(Token, StringComparison.Ordinal));
			if (nothingAtAll)
			{
				Assert.Empty(_arrived); // nothing at all goes to another host than the server's
			}
		}
	}

	[Theory]
	[InlineData(301)]
	[InlineData(302)]
	[InlineData(307)]
	[InlineData(308)]
	public async Task TheSignInsClient_SendsNoPasswordAndNoToken_ToTheHostARedirectNames(int status)
	{
		_status = status;

		// a typed or saved password (AuthenticateByName), and a saved token (Users/Me: the saved Quick Connect sign-in)
		await Try(() => Client(RetryAfterHeader.CreateClient(), null).Users.AuthenticateByName.PostAsync(new AuthenticateUserByName { Username = "alice", Pw = Password }));
		await Try(() => Client(RetryAfterHeader.CreateClient(), Token).Users.Me.GetAsync());

		Assert.True(_asked >= 2, "the server was asked");
		NothingSecretArrivedElsewhere();
	}

	[Theory]
	[InlineData(302)]
	[InlineData(307)]
	public async Task TheSignedInClient_SendsNoToken_ToTheHostARedirectNames(int status)
	{
		_status = status;
		using var http = JellyfinClient.WatchedHttpClient(() => _serverUrl, () => Token, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

		await Try(() => Client(http, Token).Users.Me.GetAsync());
		await Try(() => Client(http, Token).Sessions.Logout.PostAsync());

		Assert.True(_asked >= 2, "the server was asked");
		NothingSecretArrivedElsewhere();
	}

	/// <summary>
	/// The Jellyfin WebSocket (the SDK's client over .NET's ClientWebSocket). Measured 2026-12-22: the handshake DOES follow a
	/// redirect to another host (ClientWebSocket has no switch for it), but the token does not go along: not in the address,
	/// not in a header. This holds that; a new SDK that carried the token there would fail it.
	/// </summary>
	[Theory]
	[InlineData(301)]
	[InlineData(307)]
	public async Task TheJellyfinWebSocket_CarriesNoToken_ToTheHostARedirectNames(int status)
	{
		_status = status;
		var settings = new JellyfinSdkSettings();
		settings.SetServerUrl(_serverUrl);
		settings.Initialize("tests", "1.0", "a-pc", "a-device");
		settings.SetAccessToken(Token);
		var socket = new Jellyfin.Sdk.WebSockets.JellyfinWebSocketClient(settings, new Jellyfin.Sdk.WebSockets.JellyfinWebSocketOptions
		{
			PeriodicMessageInterval = TimeSpan.FromSeconds(1.5),
			IdleTimeout = Timeout.InfiniteTimeSpan,
		});
		try
		{
			socket.SubscribeAll(_ => { }); // as the app starts it: the first subscription dials

			for (var waited = 0; waited < 100 && Volatile.Read(ref _asked) == 0; waited++)
			{
				await Task.Delay(100);
			}

			Assert.True(_asked >= 1, "the socket dialed the server");
			await Task.Delay(1000); // time for the followed redirect to arrive
			lock (_arrived)
			{
				Assert.NotEmpty(_arrived); // (the redirect is followed: what it carries is the point)
			}

			NothingSecretArrivedElsewhere(nothingAtAll: false);
		}
		finally
		{
			socket.Dispose();
		}
	}

	[Fact]
	public void ARedirect_IsFollowed_OnlyOnTheServersOwnHostPortAndScheme()
	{
		static HttpResponseMessage Answer(string from, string? to) => new(HttpStatusCode.TemporaryRedirect)
		{
			RequestMessage = new HttpRequestMessage(HttpMethod.Post, from),
			Headers = { Location = to is null ? null : new Uri(to, UriKind.RelativeOrAbsolute) },
		};

		// a poster's address carries no token (and Windows' own picture loader sends no header of ours)
		var poster = ServerImages.ItemImage("http://192.168.1.20:8096", "0123456789abcdef0123456789abcdef", "Primary", tag: "t1")!;
		Assert.DoesNotContain("key", poster.Query, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("token", poster.Query, StringComparison.OrdinalIgnoreCase);

		Assert.True(RetryAfterHeader.StaysOnTheServer(Answer("http://192.168.1.20:8096/Users/Me", "/web/Users/Me")));              // the same server, another path
		Assert.True(RetryAfterHeader.StaysOnTheServer(Answer("https://media.example.org/a", "https://media.example.org/b")));
		Assert.False(RetryAfterHeader.StaysOnTheServer(Answer("https://media.example.org/a", "http://media.example.org/a")));     // https to http
		Assert.False(RetryAfterHeader.StaysOnTheServer(Answer("https://media.example.org/a", "https://other.example.org/a")));    // another host
		Assert.False(RetryAfterHeader.StaysOnTheServer(Answer("http://192.168.1.20:8096/a", "http://192.168.1.20:9000/a")));      // another port
		Assert.False(RetryAfterHeader.StaysOnTheServer(Answer("http://192.168.1.20:8096/a", null)));                              // no place named
	}
}
