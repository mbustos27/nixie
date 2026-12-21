using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Inbox;

/// <summary>Nixie 1.21 (friend inbox): opens the relay's push for this PC's box. A fake stands in for it in tests.</summary>
public interface IInboxSocket
{
	/// <summary>A connection that said hello, or why there is none. It first gives every pack after <paramref name="since"/>, then each new one as it is written.</summary>
	Task<InboxCall<IInboxConnection>> OpenAsync(long since, CancellationToken ct);
}

public interface IInboxConnection : IAsyncDisposable
{
	/// <summary>The next pack; null once the connection has ended, however it did (it never throws for that).</summary>
	Task<InboxPackRow?> ReadAsync(CancellationToken ct);

	/// <summary>Tells the relay a pack was read, so it deletes it. A lost one is swept after 30 days.</summary>
	Task ReadDoneAsync(long id, CancellationToken ct);
}

/// <summary>
/// Nixie 1.21 (friend inbox): <c>GET /box/&lt;hash&gt;/live?since=</c> as a websocket, signed like every other request. Frames are JSON text:
/// <c>{"t":"hello","waiting":n}</c>, <c>{"t":"pack","id":n,"body":"NXS1..."}</c>, and
/// <c>{"t":"nudge","what":"slot"}</c> when something else of this key's changed on the relay (<paramref name="nudged"/> gets the word); this side only says <c>{"t":"read","id":n}</c>. The
/// websocket's own pings, every 30 seconds, find a connection that died without a close, and cost the relay nothing.
/// </summary>
public sealed class InboxSocket(Uri relay, InboxIdentity me, Func<DateTimeOffset> now, ILogger? log = null, Action<string>? nudged = null) : IInboxSocket
{
	private readonly Uri _relay = InboxClient.Checked(relay);
	internal const int MostFrameBytes = 64 * 1024;
	internal static readonly HttpMessageInvoker Direct = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }); // on its own, ClientWebSocket follows 50 redirects with the signed headers
	private static readonly TimeSpan HelloWithin = TimeSpan.FromSeconds(15);

	public async Task<InboxCall<IInboxConnection>> OpenAsync(long since, CancellationToken ct)
	{
		var asked = new Uri(_relay, $"{InboxRequests.LivePath(me.Me)}?since={since}");
		var address = new UriBuilder(asked);
		address.Scheme = address.Scheme == Uri.UriSchemeHttp ? Uri.UriSchemeWs : Uri.UriSchemeWss;
		var socket = new ClientWebSocket();
		socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
		socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20);
		socket.Options.CollectHttpResponseDetails = true;
		foreach (var (name, value) in InboxRequests.Sign(me, "GET", asked, now().ToUnixTimeMilliseconds()))
		{
			socket.Options.SetRequestHeader(name, value);
		}

		var started = Environment.TickCount64;
		using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
		bound.CancelAfter(HelloWithin);
		var connection = new Connection(socket, nudged);
		try
		{
			await socket.ConnectAsync(address.Uri, Direct, bound.Token).ConfigureAwait(false);
			if (await connection.HelloAsync(bound.Token).ConfigureAwait(false))
			{
				log?.LogDebug("[inbox] the socket said hello in {Ms} ms", Environment.TickCount64 - started);
				return InboxCall<IInboxConnection>.Ok(connection);
			}

			await connection.DisposeAsync().ConfigureAwait(false);
			return new InboxCall<IInboxConnection>(null, InboxFailure.Offline);
		}
		catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or HttpRequestException)
		{
			var status = socket.HttpStatusCode;
			var retry = RetryAfter(socket);
			await connection.DisposeAsync().ConfigureAwait(false);
			ct.ThrowIfCancellationRequested();
			log?.LogDebug("[inbox] no socket ({Error}, status {Status}) after {Ms} ms", ex.GetType().Name, (int)status, Environment.TickCount64 - started);
			return new InboxCall<IInboxConnection>(null, (int)status >= 400 ? InboxClient.FailureOf(status) : InboxFailure.Offline, retry);
		}
	}

	private static TimeSpan? RetryAfter(ClientWebSocket socket) =>
		socket.HttpResponseHeaders?.FirstOrDefault(h => h.Key.Equals("Retry-After", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault() is { } text
		&& int.TryParse(text, out var seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;

	/// <summary>One open websocket. Reads come from one caller; <see cref="ReadDoneAsync"/> from that same one.</summary>
	internal sealed class Connection(WebSocket socket, Action<string>? nudged = null) : IInboxConnection
	{
		public async Task<bool> HelloAsync(CancellationToken ct) =>
			await FrameAsync(ct).ConfigureAwait(false) is { } hello && Text(hello, "t") == "hello";

		public async Task<InboxPackRow?> ReadAsync(CancellationToken ct)
		{
			try
			{
				while (await FrameAsync(ct).ConfigureAwait(false) is { } frame)
				{
					if (Text(frame, "t") == "pack" && Text(frame, "body") is { } body && frame.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var n))
					{
						return new InboxPackRow(n, body);
					}

					if (Text(frame, "t") == "nudge" && Text(frame, "what") is { Length: <= 20 } what)
					{
						nudged?.Invoke(what);
					}

					// a kind a newer relay sends: not ours to read
				}
			}
			catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException
				|| (ex is OperationCanceledException && !ct.IsCancellationRequested))
			{
				// cut: the caller polls, and connects again
			}

			return null;
		}

		public async Task ReadDoneAsync(long id, CancellationToken ct)
		{
			try
			{
				await socket.SendAsync(Encoding.ASCII.GetBytes($"{{\"t\":\"read\",\"id\":{id}}}"), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException
				|| (ex is OperationCanceledException && !ct.IsCancellationRequested))
			{
				// the next read says the connection is gone
			}
		}

		/// <summary>The next whole text frame as a JSON object; null at a close, or at a frame that is binary, too big or not JSON (nothing after one can be trusted).</summary>
		private async Task<JsonElement?> FrameAsync(CancellationToken ct)
		{
			using var whole = new MemoryStream();
			var buffer = new byte[8192];
			while (true)
			{
				var part = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
				if (part.MessageType != WebSocketMessageType.Text || whole.Length + part.Count > MostFrameBytes)
				{
					return null;
				}

				whole.Write(buffer, 0, part.Count);
				if (part.EndOfMessage)
				{
					break;
				}
			}

			try
			{
				using var doc = JsonDocument.Parse(whole.GetBuffer().AsMemory(0, (int)whole.Length));
				return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
			}
			catch (JsonException)
			{
				return null;
			}
		}

		private static string? Text(JsonElement frame, string name) =>
			frame.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

		public async ValueTask DisposeAsync()
		{
			if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
			{
				try
				{
					using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(2));
					await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", bound.Token).ConfigureAwait(false);
				}
				catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
				{
					// it's going anyway
				}
			}

			socket.Dispose();
		}
	}
}
