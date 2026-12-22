using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentFin.Plugins.Jellyseer;

namespace FluentFin.Tests;

/// <summary>
/// The first update after 1.21.1 (redirects): Jellyseerr's sign-in carries the Jellyfin password in its body. Two listeners
/// on this PC: the "server" redirects to the other, which records what arrives. Nothing may arrive there.
/// </summary>
public sealed class JellyseerRedirectTests : IDisposable
{
	private const string Password = "a-typed-password-0123";

	private readonly HttpListener _server = new();
	private readonly HttpListener _other = new();
	private readonly string _serverUrl = $"http://localhost:{FreePort()}";
	private readonly string _otherUrl = $"http://127.0.0.1:{FreePort()}";
	private readonly List<string> _arrived = [];
	private int _status = 307;
	private int _asked;

	public JellyseerRedirectTests()
	{
		_server.Prefixes.Add(_serverUrl + "/");
		_other.Prefixes.Add(_otherUrl + "/");
		_server.Start();
		_other.Start();
		_ = Serve(_server, redirect: true);
		_ = Serve(_other, redirect: false);
	}

	public void Dispose()
	{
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
		while (true)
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
					_arrived.Add(body);
				}

				context.Response.StatusCode = 401;
			}

			context.Response.Close();
		}
	}

	[Theory]
	[InlineData(301)]
	[InlineData(307)]
	[InlineData(308)]
	public async Task JellyseerrsSignIn_SendsNoPassword_ToTheHostARedirectNames(int status)
	{
		_status = status;
		var client = new ApiClient(JellyseerClient.Adapter(_serverUrl));

		try
		{
			await client.Auth.Jellyfin.PostAsync(new FluentFin.Plugins.Jellyseer.Auth.Jellyfin.JellyfinPostRequestBody { Username = "alice", Password = Password })
				.WaitAsync(TimeSpan.FromSeconds(20));
		}
		catch (Exception ex) when (ex is not TimeoutException)
		{
			// (the redirect not followed: what arrived where is what is asserted)
		}

		Assert.True(_asked >= 1, "the server was asked");
		lock (_arrived)
		{
			Assert.DoesNotContain(_arrived, body => body.Contains(Password, StringComparison.Ordinal));
			Assert.Empty(_arrived);
		}
	}
}
