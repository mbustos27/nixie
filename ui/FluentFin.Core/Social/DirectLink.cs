using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): what the host gives a friend to join over a direct link: where to connect (host and port: a
/// Tailscale or VPN address, or a forwarded port) and a one-time secret that proves the friend was invited. No media server is involved,
/// and nothing is sent to anyone but the friend who is given the code. Text: "NXW1-" and base64url.
/// </summary>
public sealed record WatchInvite(string Host, int Port, byte[] Secret, DateTimeOffset ExpiresAt, string HostName)
{
	public const string Prefix = "NXW1-";
	public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

	public static WatchInvite Create(string host, int port, string hostName, DateTimeOffset now) =>
		new(host, port, RandomNumberGenerator.GetBytes(16), now + Lifetime, Friend.CleanName(hostName));

	public string ToCode() => Prefix + Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Wire(Host, Port, Convert.ToBase64String(Secret), ExpiresAt.ToUnixTimeSeconds(), HostName))));

	/// <summary>Null for anything that isn't a whole invite with a usable address; an expired one is still read (the caller says "expired").</summary>
	public static WatchInvite? TryParse(string? code)
	{
		var text = new string((code ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
		if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > 400 || Base64Url.TryDecode(text[Prefix.Length..]) is not { } bytes)
		{
			return null;
		}

		try
		{
			if (JsonSerializer.Deserialize<Wire>(bytes) is not { } w || !ValidHost(w.H) || w.P is < 1024 or > 65535)
			{
				return null;
			}

			var secret = Convert.FromBase64String(w.S ?? "");
			return secret.Length == 16 ? new WatchInvite(w.H!, w.P, secret, DateTimeOffset.FromUnixTimeSeconds(w.E), Friend.CleanName(w.N)) : null;
		}
		catch (Exception ex) when (ex is JsonException or FormatException or ArgumentOutOfRangeException)
		{
			return null;
		}
	}

	/// <summary>An IP address or a plain host name; never a URL, a path or a port.</summary>
	public static bool ValidHost(string? host) =>
		!string.IsNullOrEmpty(host) && host.Length <= 253 && (IPAddress.TryParse(host, out _) || host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'));

	public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

	private sealed record Wire([property: JsonPropertyName("h")] string? H, [property: JsonPropertyName("p")] int P, [property: JsonPropertyName("s")] string? S,
		[property: JsonPropertyName("e")] long E, [property: JsonPropertyName("n")] string? N);
}

/// <summary>What one side tells the other: where the player is (position, paused, speed, title id) and the pings that measure the clock. Nothing else.</summary>
public sealed record LinkState(long PositionTicks, bool Paused, double Speed, string? TitleId, long AtTicks);

/// <summary>The line protocol of the direct link: one JSON object per line, at most <see cref="MaxLine"/> bytes. Pure: no sockets here.</summary>
public static class LinkWire
{
	public const int MaxLine = 512;

	public static string Challenge(byte[] nonce) => Json(new { t = "challenge", nonce = Convert.ToBase64String(nonce) });

	public static byte[] Proof(byte[] secret, byte[] nonce) => HMACSHA256.HashData(secret, nonce);

	public static string Hello(byte[] secret, byte[] nonce, string name) => Json(new { t = "hello", proof = Convert.ToBase64String(Proof(secret, nonce)), name = Friend.CleanName(name) });

	public static string State(LinkState s) => Json(new { t = "state", pos = s.PositionTicks, paused = s.Paused, speed = s.Speed, title = s.TitleId, at = s.AtTicks });

	public static string Ping(long atTicks) => Json(new { t = "ping", at = atTicks });

	public static string Pong(long pingAt, long nowTicks) => Json(new { t = "pong", at = pingAt, now = nowTicks });

	public static string Ok(string hostName) => Json(new { t = "ok", name = Friend.CleanName(hostName) });

	public static string Refused(string why) => Json(new { t = "no", why });

	private static string Json(object o) => JsonSerializer.Serialize(o);

	/// <summary>The message type of a line, or null for a line that isn't one (too long, not JSON, no type).</summary>
	public static (string Type, JsonElement Body)? Read(string? line)
	{
		if (string.IsNullOrWhiteSpace(line) || Encoding.UTF8.GetByteCount(line) > MaxLine)
		{
			return null;
		}

		try
		{
			var doc = JsonDocument.Parse(line).RootElement.Clone();
			return doc.ValueKind == JsonValueKind.Object && doc.TryGetProperty("t", out var t) && t.GetString() is { Length: > 0 } type ? (type, doc) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	public static LinkState? ReadState(JsonElement body)
	{
		try
		{
			var speed = body.GetProperty("speed").GetDouble();
			var pos = body.GetProperty("pos").GetInt64();
			return pos < 0 || speed is < 0.25 or > 4 ? null
				: new LinkState(pos, body.GetProperty("paused").GetBoolean(), speed, body.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null, body.GetProperty("at").GetInt64());
		}
		catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
		{
			return null;
		}
	}
}

/// <summary>The host's side: waits for one invited friend on a port, checks the secret once, then sends its state and answers pings.</summary>
public sealed class DirectLinkHost : IDisposable
{
	private readonly TcpListener _listener;
	private readonly WatchInvite _invite;
	private readonly string _hostName;
	private readonly TimeProvider _time;
	private TcpClient? _client;
	private StreamWriter? _writer;
	private bool _used;

	/// <param name="bind">Where to listen: loopback in tests; the app listens on every address so a VPN or a forwarded port reaches it.</param>
	public DirectLinkHost(WatchInvite invite, string hostName, IPAddress? bind = null, TimeProvider? time = null)
	{
		_invite = invite;
		_hostName = hostName;
		_time = time ?? TimeProvider.System;
		_listener = new TcpListener(bind ?? IPAddress.Any, invite.Port);
	}

	public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

	public string? GuestName { get; private set; }

	public event Action<LinkState>? GuestState;

	public void Start() => _listener.Start();

	/// <summary>Waits for a friend who has the secret. A wrong secret, a late one or a second try is refused and the wait goes on; false when cancelled.</summary>
	public async Task<bool> AcceptAsync(CancellationToken cancel)
	{
		while (!cancel.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				client = await _listener.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				return false;
			}

			if (await TryAdmit(client, cancel).ConfigureAwait(false))
			{
				return true;
			}

			client.Dispose();
		}

		return false;
	}

	private async Task<bool> TryAdmit(TcpClient client, CancellationToken cancel)
	{
		try
		{
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			timeout.CancelAfter(TimeSpan.FromSeconds(10));
			var stream = client.GetStream();
			var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
			var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
			var nonce = RandomNumberGenerator.GetBytes(16);
			await writer.WriteLineAsync(LinkWire.Challenge(nonce).AsMemory(), timeout.Token).ConfigureAwait(false);
			var hello = LinkWire.Read(await ReadLine(reader, timeout.Token).ConfigureAwait(false));
			if (_used || _invite.IsExpired(_time.GetUtcNow()) || hello is not { Type: "hello" } h
				|| !h.Body.TryGetProperty("proof", out var proof) || !TryBytes(proof.GetString(), out var given)
				|| !CryptographicOperations.FixedTimeEquals(given, LinkWire.Proof(_invite.Secret, nonce)))
			{
				await writer.WriteLineAsync(LinkWire.Refused(_used ? "used" : "invite").AsMemory(), timeout.Token).ConfigureAwait(false);
				return false;
			}

			_used = true; // one friend, once: the secret is spent
			GuestName = h.Body.TryGetProperty("name", out var n) ? Friend.CleanName(n.GetString()) : "";
			await writer.WriteLineAsync(LinkWire.Ok(_hostName).AsMemory(), timeout.Token).ConfigureAwait(false);
			_client = client;
			_writer = writer;
			_ = Task.Run(() => ReadLoop(reader, writer), CancellationToken.None);
			return true;
		}
		catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
		{
			return false;
		}
	}

	private async Task ReadLoop(StreamReader reader, StreamWriter writer)
	{
		try
		{
			while (await ReadLine(reader, CancellationToken.None).ConfigureAwait(false) is { } line)
			{
				if (LinkWire.Read(line) is not { } m)
				{
					continue; // junk is ignored, never trusted
				}

				if (m.Type == "ping" && m.Body.TryGetProperty("at", out var at) && at.TryGetInt64(out var sent))
				{
					await writer.WriteLineAsync(LinkWire.Pong(sent, _time.GetUtcNow().UtcTicks).AsMemory()).ConfigureAwait(false);
				}
				else if (m.Type == "state" && LinkWire.ReadState(m.Body) is { } state)
				{
					GuestState?.Invoke(state);
				}
			}
		}
		catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
		{
		}
	}

	/// <summary>Tells the friend where the host is. Nothing else is ever sent.</summary>
	public Task SendStateAsync(LinkState state) => _writer is { } w ? w.WriteLineAsync(LinkWire.State(state)) : Task.CompletedTask;

	internal static async Task<string?> ReadLine(StreamReader reader, CancellationToken cancel)
	{
		var line = await reader.ReadLineAsync(cancel).ConfigureAwait(false);
		return line is { Length: > LinkWire.MaxLine } ? "" : line;
	}

	private static bool TryBytes(string? b64, out byte[] bytes)
	{
		try
		{
			bytes = Convert.FromBase64String(b64 ?? "");
			return true;
		}
		catch (FormatException)
		{
			bytes = [];
			return false;
		}
	}

	public void Dispose()
	{
		_listener.Stop();
		_client?.Dispose();
	}
}

/// <summary>The friend's side: connects with the invite, proves it has the secret, then reads the host's state and measures the clock.</summary>
public sealed class DirectLinkGuest : IDisposable
{
	private TcpClient? _client;
	private StreamWriter? _writer;

	public string? HostName { get; private set; }

	public event Action<LinkState>? HostState;

	public event Action<PingSample>? Pinged;

	/// <summary>Null when joined; else why not, in words for the user.</summary>
	public async Task<string?> JoinAsync(WatchInvite invite, string myName, TimeProvider? time, CancellationToken cancel, string? hostOverride = null)
	{
		var clock = time ?? TimeProvider.System;
		if (invite.IsExpired(clock.GetUtcNow()))
		{
			return "That invite has expired. Ask for a new one.";
		}

		try
		{
			_client = new TcpClient();
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			timeout.CancelAfter(TimeSpan.FromSeconds(10));
			await _client.ConnectAsync(hostOverride ?? invite.Host, invite.Port, timeout.Token).ConfigureAwait(false);
			var stream = _client.GetStream();
			var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
			_writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
			if (LinkWire.Read(await DirectLinkHost.ReadLine(reader, timeout.Token).ConfigureAwait(false)) is not { Type: "challenge" } c || !c.Body.TryGetProperty("nonce", out var nonce))
			{
				return "That isn't a Nixie watch party.";
			}

			await _writer.WriteLineAsync(LinkWire.Hello(invite.Secret, Convert.FromBase64String(nonce.GetString() ?? ""), myName).AsMemory(), timeout.Token).ConfigureAwait(false);
			if (LinkWire.Read(await DirectLinkHost.ReadLine(reader, timeout.Token).ConfigureAwait(false)) is not { Type: "ok" } ok)
			{
				return "The host didn't let you in. Ask for a new invite.";
			}

			HostName = ok.Body.TryGetProperty("name", out var n) ? Friend.CleanName(n.GetString()) : "";
			_ = Task.Run(() => ReadLoop(reader, clock), CancellationToken.None);
			return null;
		}
		catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or FormatException)
		{
			return "Nixie couldn't reach the host. Check the address, and that your VPN is on.";
		}
	}

	private async Task ReadLoop(StreamReader reader, TimeProvider clock)
	{
		var pings = new Dictionary<long, DateTimeOffset>();
		try
		{
			while (await DirectLinkHost.ReadLine(reader, CancellationToken.None).ConfigureAwait(false) is { } line)
			{
				if (LinkWire.Read(line) is not { } m)
				{
					continue;
				}

				if (m.Type == "state" && LinkWire.ReadState(m.Body) is { } state)
				{
					HostState?.Invoke(state);
				}
				else if (m.Type == "pong" && m.Body.TryGetProperty("at", out var at) && at.TryGetInt64(out var sent) && m.Body.TryGetProperty("now", out var now) && now.TryGetInt64(out var remote))
				{
					var received = clock.GetUtcNow().UtcTicks;
					Pinged?.Invoke(new PingSample(TimeSpan.FromTicks(sent), TimeSpan.FromTicks(received), TimeSpan.FromTicks(remote)));
				}
			}
		}
		catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
		{
		}
	}

	public Task PingAsync(TimeProvider? time = null) => _writer is { } w ? w.WriteLineAsync(LinkWire.Ping((time ?? TimeProvider.System).GetUtcNow().UtcTicks)) : Task.CompletedTask;

	public Task SendStateAsync(LinkState state) => _writer is { } w ? w.WriteLineAsync(LinkWire.State(state)) : Task.CompletedTask;

	public void Dispose() => _client?.Dispose();
}
