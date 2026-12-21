using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Social.Relay;

/// <summary>A text socket to a relay room. Tests use their own.</summary>
public interface IRelaySocket : IDisposable
{
	/// <summary>The next message; null once the socket is closed.</summary>
	Task<string?> ReceiveAsync(CancellationToken cancel);

	Task SendAsync(string text, CancellationToken cancel);
}

/// <summary>The relay said no (a bad signature, the side is someone else's): asking again won't help.</summary>
public sealed class RelayRefusedException() : Exception("The relay refused the room.");

/// <summary>Which room two people meet in: only someone who has the invite's secret can name it.</summary>
public static class RelayRoom
{
	public static string Path(byte[] secret, bool host)
	{
		var id = Convert.ToHexString(SHA256.HashData([.. Encoding.ASCII.GetBytes("nixie-room-v1|"), .. secret])).ToLowerInvariant();
		return $"/room/{id}/{(host ? "host" : "guest")}";
	}
}

/// <summary>The real socket: a WebSocket to the Worker's /room, with the same signed headers as every other call.</summary>
public sealed class RelaySocket : IRelaySocket
{
	private readonly ClientWebSocket _socket = new();
	private readonly byte[] _buffer = new byte[RelayPeer.MaxFrame];

	private RelaySocket()
	{
	}

	public static async Task<IRelaySocket> OpenAsync(Uri relay, string path, InboxIdentity me, DateTimeOffset now, CancellationToken cancel)
	{
		var made = new RelaySocket();
		try
		{
			var asked = new Uri(InboxClient.Checked(relay), path);
			made._socket.Options.CollectHttpResponseDetails = true;
			foreach (var (name, value) in InboxRequests.Sign(me, "GET", asked, now.ToUnixTimeMilliseconds()))
			{
				made._socket.Options.SetRequestHeader(name, value);
			}

			var address = new UriBuilder(asked) { Scheme = relay.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" }.Uri;
			await made._socket.ConnectAsync(address, InboxSocket.Direct, cancel).ConfigureAwait(false);
			return made;
		}
		catch (ArgumentException)
		{
			made.Dispose();
			throw new RelayRefusedException(); // an address that isn't https
		}
		catch (WebSocketException) when (made._socket.HttpStatusCode is >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError and not HttpStatusCode.TooManyRequests)
		{
			made.Dispose();
			throw new RelayRefusedException();
		}
		catch
		{
			made.Dispose();
			throw;
		}
	}

	public async Task<string?> ReceiveAsync(CancellationToken cancel)
	{
		var length = 0;
		while (true)
		{
			var got = await _socket.ReceiveAsync(_buffer.AsMemory(length), cancel).ConfigureAwait(false);
			length += got.Count;
			if (got.MessageType != WebSocketMessageType.Text)
			{
				return null; // closed, or something the relay never sends
			}

			if (got.EndOfMessage)
			{
				return Encoding.UTF8.GetString(_buffer, 0, length);
			}

			if (length == _buffer.Length)
			{
				return null; // longer than the relay passes on
			}
		}
	}

	public Task SendAsync(string text, CancellationToken cancel) => _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, cancel);

	public void Dispose() => _socket.Dispose();
}
