using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S7): a fake of Silo's realtime API on localhost (HttpListener), as Silo's contract and the QA server have it
/// (2026-12-01): <c>GET events/capabilities</c>, <c>POST events/ws-ticket</c> (a single-use ticket, 43 base64url characters), and
/// <c>GET events/ws</c> taking the ticket only as the subprotocol <c>silo.ticket.&lt;ticket&gt;</c> beside <c>silo.events.v2</c> (else 401),
/// then hello, subscribed and snapshots; frames and closes are the test's. Also <c>GET catalog/items/{id}</c> from <see cref="Items"/>.
/// Every request is recorded. Never a real server.
/// </summary>
internal sealed class FakeSiloEvents : IDisposable
{
	private readonly HttpListener _listener = new();
	private readonly CancellationTokenSource _stop = new();
	private readonly ConcurrentDictionary<string, bool> _tickets = new(StringComparer.Ordinal);
	private readonly List<Conn> _sockets = [];
	private readonly Lock _lock = new();

	public FakeSiloEvents()
	{
		var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		var port = ((IPEndPoint)probe.LocalEndpoint).Port;
		probe.Stop();
		Url = $"http://localhost:{port}";
		_listener.Prefixes.Add(Url + "/");
		_listener.Start();
		_ = Task.Run(ServeAsync);
	}

	public string Url { get; }

	/// <summary>A request: its method, path and query, the subprotocols it offered, whether it had a bearer token, its X-Profile-Id.</summary>
	public sealed record Request(string Method, string PathAndQuery, string? Protocols, bool Bearer, string? Profile);

	public ConcurrentQueue<Request> Requests { get; } = new();

	/// <summary>Every ticket issued, in order.</summary>
	public ConcurrentQueue<string> Issued { get; } = new();

	/// <summary>What the client sent on its sockets (text frames).</summary>
	public ConcurrentQueue<string> ClientFrames { get; } = new();

	/// <summary>The close codes the client sent.</summary>
	public ConcurrentQueue<int?> ClientCloses { get; } = new();

	/// <summary>Each content id's detail (getCatalogItem); a missing one is 404.</summary>
	public ConcurrentDictionary<string, JsonObject> Items { get; } = new(StringComparer.Ordinal);

	/// <summary>getCatalogItem's reads, per content id (counted as they arrive).</summary>
	public ConcurrentDictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

	/// <summary>Not null: getCatalogItem answers only once it's done (a slow server: the reads queue in the client).</summary>
	public TaskCompletionSource? HoldReads { get; set; }

	public string CapsState { get; set; } = "available";

	public int CapsStatus { get; set; } = 200;

	public bool Declared { get; set; } = true;

	/// <summary>The ticket's answer: 200, or a refusal (401 a session Silo ended, 403, 503).</summary>
	public int TicketStatus { get; set; } = 200;

	/// <summary>A refused ticket's Retry-After (seconds); null for none.</summary>
	public int? TicketRetryAfter { get; set; }

	public int MaxConnectionSeconds { get; set; } = 300;

	/// <summary>Not 0: every handshake is refused with this status.</summary>
	public int HandshakeStatus { get; set; }

	public int Accepted => Volatile.Read(ref _accepted);

	private int _accepted;

	public int Open
	{
		get
		{
			lock (_lock)
			{
				return _sockets.Count(x => x.Socket.State == WebSocketState.Open);
			}
		}
	}

	public int Count(string pathStart, string method = "GET") => Requests.Count(x => x.Method == method && x.PathAndQuery.StartsWith(pathStart, StringComparison.Ordinal));

	/// <summary>A frame to every open socket.</summary>
	public async Task SendAsync(string json)
	{
		foreach (var conn in Snapshot())
		{
			await conn.SendAsync(json);
		}
	}

	public Task SendAsync(JsonNode frame) => SendAsync(frame.ToJsonString());

	/// <summary>Silo ends every open socket with <paramref name="code"/>.</summary>
	public async Task CloseAsync(int code, string reason)
	{
		foreach (var conn in Snapshot())
		{
			try
			{
				await conn.Gate.WaitAsync();
				try
				{
					await conn.Socket.CloseOutputAsync((WebSocketCloseStatus)code, reason, CancellationToken.None);
				}
				finally
				{
					conn.Gate.Release();
				}
			}
			catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException)
			{
			}
		}
	}

	/// <summary>A <c>user_state.changed</c> frame as Silo sends it.</summary>
	public static JsonObject UserState(string profile, string contentId, string change, string? seriesId = null, bool? played = null, bool? favorite = null, bool stopped = false,
		bool? inWatchlist = null)
	{
		var data = new JsonObject { ["profile_id"] = profile, ["content_id"] = contentId, ["change"] = change };
		if (seriesId is not null)
		{
			data["series_id"] = seriesId;
		}

		if (played is { } p)
		{
			data["played"] = p;
		}

		if (favorite is { } f)
		{
			data["is_favorite"] = f;
		}

		if (stopped)
		{
			data["playback_stopped"] = true;
		}

		if (inWatchlist is { } w)
		{
			data["in_watchlist"] = w; // 1.12 (B6)
		}

		return Event("user_state", "user_state.changed", data);
	}

	/// <summary>A <c>catalog.item.changed</c> frame as Silo sends it.</summary>
	public static JsonObject Catalog(string contentId, string change, string? libraryId = null)
	{
		var data = new JsonObject { ["content_id"] = contentId, ["change"] = change };
		if (libraryId is not null)
		{
			data["library_id"] = libraryId;
		}

		return Event("catalog", "catalog.item.changed", data);
	}

	public static JsonObject Event(string channel, string name, JsonNode data) => new()
	{
		["type"] = "event", ["channel"] = channel, ["event"] = name, ["event_id"] = "01" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)),
		["timestamp"] = DateTimeOffset.UtcNow.ToString("O"), ["data"] = data,
	};

	/// <summary>A film's detail with the viewer's state (getCatalogItem's shape on the QA server).</summary>
	public static JsonObject Film(string contentId, bool played = false, bool favorite = false, double? position = null, double duration = 5400, bool watchlist = false)
	{
		var item = new JsonObject
		{
			["content_id"] = contentId, ["type"] = "movie", ["title"] = "A film",
			["user_state"] = new JsonObject { ["played"] = played, ["is_favorite"] = favorite, ["in_watchlist"] = watchlist, ["not_interested"] = false },
		};
		if (position is { } at)
		{
			item["user_data"] = new JsonObject { ["position_seconds"] = at, ["duration_seconds"] = duration, ["is_in_progress"] = true, ["played"] = played, ["watched_count"] = 0, ["unplayed_count"] = 0, ["in_progress_count"] = 0 };
		}

		return item;
	}

	public void Dispose()
	{
		_stop.Cancel();
		foreach (var conn in Snapshot())
		{
			conn.Socket.Abort();
		}

		try
		{
			_listener.Stop();
			_listener.Close();
		}
		catch (ObjectDisposedException)
		{
		}
	}

	private List<Conn> Snapshot()
	{
		lock (_lock)
		{
			return [.. _sockets.Where(x => x.Socket.State == WebSocketState.Open)];
		}
	}

	private async Task ServeAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			HttpListenerContext context;
			try
			{
				context = await _listener.GetContextAsync();
			}
			catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
			{
				return;
			}

			_ = Task.Run(() => HandleAsync(context));
		}
	}

	private async Task HandleAsync(HttpListenerContext context)
	{
		var request = context.Request;
		var path = request.Url!.AbsolutePath;
		Requests.Enqueue(new Request(request.HttpMethod, path + request.Url.Query, request.Headers["Sec-WebSocket-Protocol"],
			request.Headers["Authorization"]?.StartsWith("Bearer ", StringComparison.Ordinal) == true, request.Headers["X-Profile-Id"]));
		try
		{
			switch (request.HttpMethod, path)
			{
				case ("GET", "/api/v2/events/capabilities"):
					await JsonAsync(context, CapsStatus, CapsStatus == 200
						? new JsonObject
						{
							["revision"] = "r1", ["state"] = CapsState, ["allowed"] = CapsState == "available", ["schema_version"] = 1, ["subscribe_frame"] = true,
							["declared_channels"] = Declared, ["subscribe_grace_period_seconds"] = 5, ["max_requested_channels"] = 32,
							["channels"] = new JsonArray("catalog", "jobs", "sessions", "user_state", "notifications"),
						}
						: Problem("not_found", CapsStatus));
					break;
				case ("POST", "/api/v2/events/ws-ticket"):
					if (TicketStatus != 200)
					{
						if (TicketRetryAfter is { } seconds)
						{
							context.Response.AddHeader("Retry-After", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
						}

						await JsonAsync(context, TicketStatus, Problem(TicketStatus == 401 ? "invalid_token" : TicketStatus == 403 ? "permission_denied" : "service_unavailable", TicketStatus));
						break;
					}

					var ticket = Base64Url(RandomNumberGenerator.GetBytes(32));
					_tickets[ticket] = true;
					Issued.Enqueue(ticket);
					await JsonAsync(context, 200, new JsonObject { ["ticket"] = ticket, ["expires_in"] = 30, ["max_connection_seconds"] = MaxConnectionSeconds, ["protocol"] = "silo.events.v2" });
					break;
				case ("GET", "/api/v2/events/ws"):
					await SocketAsync(context);
					break;
				case ("GET", var p) when p.StartsWith("/api/v2/catalog/items/", StringComparison.Ordinal):
					var id = Uri.UnescapeDataString(p["/api/v2/catalog/items/".Length..]);
					Reads.AddOrUpdate(id, 1, (_, n) => n + 1);
					if (HoldReads is { } hold)
					{
						await hold.Task;
					}

					await JsonAsync(context, Items.TryGetValue(id, out var item) ? 200 : 404, item ?? Problem("not_found", 404));
					break;
				default:
					await JsonAsync(context, 404, Problem("not_found", 404));
					break;
			}
		}
		catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or IOException or WebSocketException)
		{
		}
	}

	private async Task SocketAsync(HttpListenerContext context)
	{
		var offered = (context.Request.Headers["Sec-WebSocket-Protocol"] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		var tickets = offered.Where(x => x.StartsWith("silo.ticket.", StringComparison.Ordinal)).Select(x => x["silo.ticket.".Length..]).ToList();
		if (!context.Request.IsWebSocketRequest || HandshakeStatus != 0 || !offered.Contains("silo.events.v2") || tickets.Count != 1 || !_tickets.TryRemove(tickets[0], out _))
		{
			context.Response.StatusCode = HandshakeStatus != 0 ? HandshakeStatus : 401;
			context.Response.ContentType = "text/plain; charset=utf-8";
			await context.Response.OutputStream.WriteAsync("Handshake refused."u8.ToArray());
			context.Response.Close();
			return;
		}

		var accepted = await context.AcceptWebSocketAsync("silo.events.v2", TimeSpan.FromSeconds(30));
		var conn = new Conn(accepted.WebSocket);
		Interlocked.Increment(ref _accepted);
		lock (_lock)
		{
			_sockets.Add(conn);
		}

		var declared = context.Request.QueryString["channels"]?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
		await conn.SendAsync(new JsonObject
		{
			["type"] = "hello", ["schema_version"] = 1, ["connection_id"] = "01TEST",
			["available_channels"] = new JsonArray("catalog", "user_state", "notifications"), ["required_action"] = declared.Length > 0 ? "none" : "subscribe",
		}.ToJsonString());
		foreach (var channel in declared)
		{
			await conn.SendAsync(new JsonObject { ["type"] = "snapshot", ["channel"] = channel, ["data"] = null }.ToJsonString());
		}

		var buffer = new byte[64 * 1024];
		try
		{
			while (conn.Socket.State == WebSocketState.Open && !_stop.IsCancellationRequested)
			{
				var result = await conn.Socket.ReceiveAsync(buffer, _stop.Token);
				if (result.MessageType == WebSocketMessageType.Close)
				{
					ClientCloses.Enqueue((int?)result.CloseStatus);
					if (conn.Socket.State == WebSocketState.CloseReceived)
					{
						await conn.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
					}

					break;
				}

				var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
				ClientFrames.Enqueue(text);
				if (JsonNode.Parse(text) is JsonObject { } frame && (string?)frame["type"] == "subscribe")
				{
					await conn.SendAsync(new JsonObject { ["type"] = "subscribed", ["channels"] = frame["channels"]!.DeepClone() }.ToJsonString());
				}
			}
		}
		catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
		{
		}
	}

	private static JsonObject Problem(string code, int status) => new()
	{
		["type"] = "/problems/" + code, ["title"] = code, ["status"] = status,
	};

	private static async Task JsonAsync(HttpListenerContext context, int status, JsonNode body)
	{
		var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
		context.Response.StatusCode = status;
		context.Response.ContentType = status == 200 ? "application/json" : "application/problem+json";
		context.Response.ContentLength64 = bytes.Length;
		await context.Response.OutputStream.WriteAsync(bytes);
		context.Response.Close();
	}

	private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	private sealed class Conn(WebSocket socket)
	{
		public WebSocket Socket { get; } = socket;

		public SemaphoreSlim Gate { get; } = new(1, 1);

		public async Task SendAsync(string json)
		{
			await Gate.WaitAsync();
			try
			{
				if (Socket.State == WebSocketState.Open)
				{
					await Socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
				}
			}
			catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException)
			{
			}
			finally
			{
				Gate.Release();
			}
		}
	}
}
