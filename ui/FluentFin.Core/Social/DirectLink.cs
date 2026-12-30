using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Social;

/// <summary>
/// Nixie 1.19 (social, Watch together, Beta): what the host gives a friend to join over a direct link: where to connect (host and port: a
/// Tailscale or VPN address, or a forwarded port), a one-time secret that proves the friend was invited, and (when the host signed it) the
/// host's friend code and a signature, so the friend can see WHO made it. No media server is involved, and nothing is sent to anyone but the
/// friend who is given the code. Text: "NXW1-" and base64url.
/// </summary>
public sealed record WatchInvite(string Host, int Port, byte[] Secret, DateTimeOffset ExpiresAt, string HostName, string? SignerCode = null, byte[]? Signature = null, IReadOnlyList<string>? Candidates = null,
	bool IsRoom = false, string? Title = null, bool OneClick = false)
{
	/// <summary>
	/// 1.23 (one-click invites): the plain host of an invite that names no address at all: the two meet in the relay's room, which only the invite's secret
	/// can name. With <see cref="PunchPlainPort"/> and no candidates, so Nixie 1.19 to 1.22 read it as "isn't a watch invite" and dial nothing.
	/// </summary>
	public const string RoomHost = "relay.invalid";

	private const string RoomMark = "room";

	/// <summary>
	/// 1.23: a direct invite made with a friend's name (<see cref="OneClick"/>): its maker's Nixie comes to the relay's room when asked, and takes a word
	/// about the invite. Not in the signed bytes, and an invite made by hand is written without it, as 1.22 wrote it.
	/// </summary>
	private const string OneMark = "one";

	/// <summary>The most a <see cref="Title"/> holds (<see cref="WatchTitleRef"/>).</summary>
	public const int MaxTitle = 200;

	/// <summary>1.23: an invite for the relay's room only: no address of either PC is in it, and nothing is asked of a STUN server.</summary>
	public static WatchInvite CreateRoom(string hostName, DateTimeOffset now) =>
		new(RoomHost, PunchPlainPort, RandomNumberGenerator.GetBytes(16), now + PunchLifetime, Friend.CleanName(hostName), IsRoom: true);

	private static string? CleanTitle(string? title) =>
		title is { Length: > 0 and <= MaxTitle } && title.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or ',' or '-' or '_' or ';') ? title : null;

	public const string Prefix = "NXW1-";

	/// <summary>1.20: an invite that carries candidate addresses for a direct (hole-punched) link is longer than one with a single address.</summary>
	public const int MaxCode = 2000;

	public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

	/// <summary>1.20: a punch invite runs out sooner: the address in it is only good while the host's NAT keeps the hole open.</summary>
	public static readonly TimeSpan PunchLifetime = TimeSpan.FromMinutes(10);

	public static WatchInvite Create(string host, int port, string hostName, DateTimeOffset now) =>
		new(host, port, RandomNumberGenerator.GetBytes(16), now + Lifetime, Friend.CleanName(hostName));

	/// <summary>True for an invite made for a direct link (1.20): it names the host's candidate addresses, and the friend answers with a code of their own.</summary>
	public bool IsPunch => Candidates is { Count: > 0 };

	/// <summary>
	/// The plain address of a direct invite: nothing is ever dialed there. An older Nixie (1.19) reads a port below 1024 as "isn't a watch invite" at once; with a
	/// real address it would try a TCP connection to a UDP port and tell the friend to check their VPN. (The host's screen says the friend needs 1.20.)
	/// </summary>
	public const int PunchPlainPort = 1;

	/// <summary>1.20 (hole punching): an invite for a direct link, with the host's candidate addresses (the plain address is a placeholder: <see cref="PunchPlainPort"/>).</summary>
	public static WatchInvite CreatePunch(IReadOnlyList<string> candidates, string hostName, DateTimeOffset now)
	{
		var first = Punch.CandidateRules.TryParse(candidates[0], true)!;
		return new WatchInvite(first.Address.ToString(), PunchPlainPort, RandomNumberGenerator.GetBytes(16), now + PunchLifetime, Friend.CleanName(hostName), Candidates: candidates);
	}

	/// <summary>The invite signed with the host's friend key (what the friend checks against the friends they added).</summary>
	public WatchInvite Signed(SocialIdentity host) => this with { SignerCode = host.Me.ToCode(), Signature = host.Sign(SignedBytes()) };

	private byte[] SignedBytes() => Encoding.UTF8.GetBytes($"nxw1|{Host}|{Port}|{Convert.ToBase64String(Secret)}|{ExpiresAt.ToUnixTimeSeconds()}|{HostName}" + (IsPunch ? "|c=" + string.Join(',', Candidates!) : ""));

	/// <summary>The friend who signed this invite when the signature holds (the key is in the invite; WHO it is, is for <see cref="TrustedBy"/>), else null.</summary>
	public Friend? Signer()
	{
		if (SignerCode is null || Signature is not { Length: 64 } || Friend.TryParse(SignerCode) is not { } who)
		{
			return null;
		}

		return SocialKeys.Verify(who.PublicKey, SignedBytes(), Signature) ? who : null;
	}

	/// <summary>The friend this guest already added whose key signed the invite, or null (unsigned, altered, or from someone not added: "Unknown host").</summary>
	public Friend? TrustedBy(IEnumerable<Friend> myFriends)
	{
		var signer = Signer();
		return signer is null ? null : myFriends.FirstOrDefault(f => f.Id == signer.Id);
	}

	public string ToCode() => Prefix + Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Wire(Host, Port, Convert.ToBase64String(Secret), ExpiresAt.ToUnixTimeSeconds(), HostName,
		SignerCode, Signature is null ? null : Convert.ToBase64String(Signature), IsPunch ? Candidates!.ToArray() : null, IsRoom && !IsPunch ? RoomMark : IsPunch && OneClick ? OneMark : null, CleanTitle(Title)))));

	/// <summary>Null for anything that isn't a whole invite with a usable address; an expired one is still read (the caller says "expired").</summary>
	public static WatchInvite? TryParse(string? code, bool allowLoopback = false)
	{
		var text = new string((code ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
		if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > MaxCode || Base64Url.TryDecode(text[Prefix.Length..]) is not { } bytes)
		{
			return null;
		}

		try
		{
			if (JsonSerializer.Deserialize<Wire>(bytes) is not { } w || !ValidHost(w.H) || w.P > 65535 || w.E is < 0 or > 253402300799)
			{
				return null;
			}

			// 1.23: the room's invite has the placeholder port and nothing to dial; any other invite without candidates needs a real port, as ever
			var room = w.C is null && w.M == RoomMark && w.P == PunchPlainPort && w.H == RoomHost;
			if (w.P < (w.C is null && !room ? 1024 : 1))
			{
				return null;
			}

			var secret = Convert.FromBase64String(w.S ?? "");
			var signature = w.G is { Length: > 0 and <= 100 } g ? Convert.FromBase64String(g) : null;
			List<string>? candidates = null;
			if (w.C is not null)
			{
				// 1.20: a direct-link invite. Every address is read as a stranger's (no loopback, "any", multicast, link-local or port 0; at most 8); none left is no invite
				candidates = Punch.CandidateRules.Clean(w.C.Take(Punch.CandidateRules.Max * 2), allowLoopback).Select(Punch.CandidateRules.Format).ToList();
				if (candidates.Count == 0)
				{
					return null;
				}
			}

			return secret.Length == 16 ? new WatchInvite(w.H!, w.P, secret, DateTimeOffset.FromUnixTimeSeconds(w.E), Friend.CleanName(w.N), w.F is { Length: <= 400 } f ? f : null, signature, candidates, room, CleanTitle(w.T), candidates is not null && w.M == OneMark) : null;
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
		[property: JsonPropertyName("e")] long E, [property: JsonPropertyName("n")] string? N, [property: JsonPropertyName("f")] string? F = null, [property: JsonPropertyName("g")] string? G = null, [property: JsonPropertyName("c")] string[]? C = null,
		// 1.23: "m" marks the room's invite, "t" is the title the host picked (ids only). Left out when empty, so every other invite is byte for byte what 1.22 wrote;
		// 1.19 to 1.22 ignore both (unknown fields), and neither is in the signed bytes, or their check of a friend's signature would fail
		[property: JsonPropertyName("m"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? M = null,
		[property: JsonPropertyName("t"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? T = null);
}

/// <summary>What one side tells the other: where the player is (position, paused, speed, title id) and the pings that measure the clock. Nothing else.</summary>
public sealed record LinkState(long PositionTicks, bool Paused, double Speed, string? TitleId, long AtTicks)
{
	// after 1.23.11 (docs/WATCH-TOGETHER.md, "Both sides"): left out when unset, and ignored by an older Nixie, which follows the five fields above

	/// <summary>What the sender speaks (<see cref="LinkWords.Version"/>); 0: an older Nixie, which says nothing of it.</summary>
	public int Version { get; init; }

	/// <summary>Which lead this is: it rises each time somebody starts something while nothing plays. All times of a state are in the host's clock, whoever leads.</summary>
	public long Epoch { get; init; }

	/// <summary>The title as <see cref="WatchTitleRef"/>'s text: an episode by its show's ids too, which is all some servers have for it.</summary>
	public string? Title { get; init; }

	/// <summary>Something plays that no other server could know by an id.</summary>
	public bool Unnamed { get; init; }

	/// <summary>Why it stands still when nobody paused it.</summary>
	public LinkHold Hold { get; init; }

	/// <summary>The last <see cref="LinkDo"/> the leader has done.</summary>
	public long Ack { get; init; }

	/// <summary>The leader has left the player: nothing plays, and either side may start the next title.</summary>
	public bool IsStop => TitleId is null && Title is null && !Unnamed && Hold == LinkHold.None;
}

/// <summary>Why a leader's video stands still when nobody paused it: its own player loads, or it waits for the other side's.</summary>
public enum LinkHold { None, Loading, Waiting }

/// <summary>
/// The line protocol of the direct link: one JSON object per line, at most <see cref="MaxLine"/> bytes. Pure: no sockets here. Everything read
/// from the other side is type-checked and range-checked: a stranger can send anything, and none of it may throw or travel on into arithmetic.
/// </summary>
public static class LinkWire
{
	public const int MaxLine = 4096;

	/// <summary>The farthest a position can be (two days): a film or an episode never gets there.</summary>
	public const long MaxPositionTicks = TimeSpan.TicksPerDay * 2;

	/// <summary>The largest clock reading a <see cref="DateTime"/> holds: a time outside 0..this is not a time.</summary>
	public const long MaxClockTicks = 3155378975999999999;

	public const int MaxTitle = 100;

	public static string Challenge(byte[] nonce) => Json(new { t = "challenge", nonce = Convert.ToBase64String(nonce) });

	private static byte[] Mac(byte[] secret, string label, byte[] hostNonce, byte[] guestNonce) => HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes(label).Concat(hostNonce).Concat(guestNonce).ToArray());

	/// <summary>What the guest sends to show it has the secret (bound to both nonces).</summary>
	public static byte[] GuestProof(byte[] secret, byte[] hostNonce, byte[] guestNonce) => Mac(secret, "guest", hostNonce, guestNonce);

	/// <summary>What the host sends back to show IT has the secret (a stand-in on the path can't).</summary>
	public static byte[] HostProof(byte[] secret, byte[] hostNonce, byte[] guestNonce) => Mac(secret, "host", hostNonce, guestNonce);

	/// <summary>After 1.20.0: covers the guest's name, so nobody on the path can change the one the host is shown. In a field of its own: 1.20's hello has none, and 1.20's host ignores it.</summary>
	public static byte[] NameProof(byte[] secret, byte[] hostNonce, byte[] guestNonce, string name) =>
		HMACSHA256.HashData(secret, (byte[])[.. "guest-name"u8, .. hostNonce, .. guestNonce, .. Encoding.UTF8.GetBytes(name)]);

	public static string Hello(byte[] secret, byte[] hostNonce, byte[] guestNonce, string name)
	{
		var clean = Friend.CleanName(name);
		return Json(new
		{
			t = "hello",
			proof = Convert.ToBase64String(GuestProof(secret, hostNonce, guestNonce)),
			nonce = Convert.ToBase64String(guestNonce),
			name = clean,
			named = Convert.ToBase64String(NameProof(secret, hostNonce, guestNonce, clean)),
		});
	}

	/// <summary>A title that has no id another server could know (<see cref="LinkState.Unnamed"/>).</summary>
	private const string NoTitle = "?";

	public static string State(LinkState s)
	{
		var json = new System.Text.Json.Nodes.JsonObject { ["t"] = "state", ["pos"] = s.PositionTicks, ["paused"] = s.Paused, ["speed"] = s.Speed, ["title"] = s.TitleId, ["at"] = s.AtTicks };
		if (s.Version > 0)
		{
			(json["v"], json["e"], json["k"]) = (s.Version, s.Epoch, s.Ack);
			if (s.Hold != LinkHold.None)
			{
				json["h"] = (int)s.Hold;
			}

			if ((s.Unnamed ? NoTitle : s.Title) is { } title)
			{
				json["ref"] = title;
			}
		}

		return json.ToJsonString();
	}

	public static string Ping(long atTicks) => Json(new { t = "ping", at = atTicks });

	/// <summary>1.23, the relay's link only: this side leaves now. (A direct link closes its socket or sends its own goodbye; a room has neither: its "gone" is the relay's word.)</summary>
	public static string Bye() => Json(new { t = "bye" });

	public static string Pong(long pingAt, long nowTicks) => Json(new { t = "pong", at = pingAt, now = nowTicks });

	public static string Ok(string hostName, byte[] hostProof) => Json(new { t = "ok", name = Friend.CleanName(hostName), proof = Convert.ToBase64String(hostProof) });

	public static string Refused(string why) => Json(new { t = "no", why });

	private static string Json(object o) => JsonSerializer.Serialize(o);

	/// <summary>The message type of a line, or null for a line that isn't one (too long, not JSON, too deep, no string type).</summary>
	public static (string Type, JsonElement Body)? Read(string? line)
	{
		if (string.IsNullOrWhiteSpace(line) || line.Length > MaxLine || Encoding.UTF8.GetByteCount(line) > MaxLine)
		{
			return null;
		}

		try
		{
			var doc = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 4 }).RootElement.Clone();
			return doc.ValueKind == JsonValueKind.Object && Str(doc, "t") is { Length: > 0 and <= 16 } type ? (type, doc) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>A property that is a JSON string (never a number, null, object or array) and whole text (never half a surrogate pair), or null.</summary>
	public static string? Str(JsonElement body, string name)
	{
		try
		{
			return body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
		}
		catch (InvalidOperationException)
		{
			return null;
		}
	}

	/// <summary>A property that is a whole number that fits a long.</summary>
	public static bool TryLong(JsonElement body, string name, out long value)
	{
		value = 0;
		return body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out value);
	}

	/// <summary>A property that is a finite number.</summary>
	public static bool TryDouble(JsonElement body, string name, out double value)
	{
		value = 0;
		return body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out value) && double.IsFinite(value);
	}

	/// <summary>A base64 property that decodes to exactly <paramref name="length"/> bytes, or null.</summary>
	public static byte[]? Bytes(JsonElement body, string name, int length)
	{
		if (Str(body, name) is not { } text || text.Length > 128)
		{
			return null;
		}

		var buffer = new byte[96];
		return Convert.TryFromBase64String(text, buffer, out var written) && written == length ? buffer[..written] : null;
	}

	/// <summary>A clock reading (ticks) inside what a clock can hold.</summary>
	public static bool IsClock(long ticks) => ticks is >= 0 and <= MaxClockTicks;

	public static LinkState? ReadState(JsonElement body)
	{
		if (!TryLong(body, "pos", out var pos) || !TryDouble(body, "speed", out var speed) || !TryLong(body, "at", out var at)
			|| !body.TryGetProperty("paused", out var paused) || paused.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
		{
			return null;
		}

		if (pos is < 0 or > MaxPositionTicks || speed is < 0.25 or > 4 || !IsClock(at))
		{
			return null;
		}

		var title = Str(body, "title") is { Length: > 0 and <= MaxTitle } t && t.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or ',' or '-' or '_') ? t : null;
		var state = new LinkState(pos, paused.GetBoolean(), speed, title, at);
		if (!TryLong(body, "v", out var version) || version is < 1 or > 1000 || !TryLong(body, "e", out var epoch) || !LinkWords.IsCount(epoch))
		{
			return state; // an older Nixie's
		}

		var named = Str(body, "ref");
		return state with
		{
			Version = (int)version,
			Epoch = epoch,
			Ack = TryLong(body, "k", out var ack) && LinkWords.IsCount(ack) ? ack : 0,
			Hold = TryLong(body, "h", out var hold) && hold is 1 or 2 ? (LinkHold)hold : LinkHold.None,
			Title = WatchTitleRef.TryParse(named)?.ToText(),
			Unnamed = named == NoTitle,
		};
	}

	/// <summary>A ping's sent time, or false.</summary>
	public static bool TryPing(JsonElement body, out long at) => TryLong(body, "at", out at) && IsClock(at);

	/// <summary>A pong's two times (what we sent, and the other clock's reading), or false.</summary>
	public static bool TryPong(JsonElement body, out long sent, out long remote)
	{
		remote = 0;
		return TryLong(body, "at", out sent) && TryLong(body, "now", out remote) && IsClock(sent) && IsClock(remote);
	}
}

/// <summary>Reads lines from a stream with a hard cap on a line's length, applied WHILE reading: a peer that never sends a newline is cut off at the cap, never buffered.</summary>
internal sealed class BoundedLineReader(Stream stream, int max)
{
	private readonly byte[] _buffer = new byte[max * 2];
	private int _start;
	private int _end;

	/// <summary>The next line; null at the end of the stream. Throws <see cref="InvalidDataException"/> when a line is longer than the cap.</summary>
	public async Task<string?> ReadLineAsync(CancellationToken cancel)
	{
		while (true)
		{
			var at = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
			if (at >= 0)
			{
				var length = at - _start;
				if (length > max)
				{
					throw new InvalidDataException("A line was too long.");
				}

				var line = Encoding.UTF8.GetString(_buffer, _start, length).TrimEnd('\r');
				_start = at + 1;
				return line;
			}

			if (_end - _start >= max)
			{
				throw new InvalidDataException("A line was too long.");
			}

			if (_start > 0)
			{
				Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
				_end -= _start;
				_start = 0;
			}

			var read = await stream.ReadAsync(_buffer.AsMemory(_end), cancel).ConfigureAwait(false);
			if (read == 0)
			{
				return null;
			}

			_end += read;
		}
	}
}

/// <summary>
/// After the hello, every line is "counter.mac.json": the mac is an HMAC-SHA256 over the counter and the JSON with a key made from the secret and
/// both nonces (a key for each direction), and a counter must be higher than the last one seen. So a stranger on the path can't make the other
/// side pause, seek or change speed, nor replay an old line. Nothing is encrypted: the position, pause state and a title id are all that
/// travel, and a stranger on the path could read those.
/// </summary>
internal sealed class LinkSession(byte[] sendKey, byte[] receiveKey)
{
	private long _sent;
	private long _received;

	public static byte[] Key(byte[] secret, string label, byte[] hostNonce, byte[] guestNonce) => HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes("nixie-watch-v1|" + label + "|").Concat(hostNonce).Concat(guestNonce).ToArray());

	public static LinkSession For(bool host, byte[] secret, byte[] hostNonce, byte[] guestNonce)
	{
		var toGuest = Key(secret, "h2g", hostNonce, guestNonce);
		var toHost = Key(secret, "g2h", hostNonce, guestNonce);
		return host ? new LinkSession(toGuest, toHost) : new LinkSession(toHost, toGuest);
	}

	private static byte[] Mac(byte[] key, long counter, string json) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{counter}.{json}"));

	/// <summary>Seals one message. Called under the channel's write lock, so counters go out in order.</summary>
	public string Seal(string json)
	{
		var counter = ++_sent;
		return $"{counter}.{Convert.ToBase64String(Mac(sendKey, counter, json))}.{json}";
	}

	/// <summary>The JSON of a line whose mac and counter hold, else null.</summary>
	public string? Open(string line)
	{
		var first = line.IndexOf('.');
		var second = first < 0 ? -1 : line.IndexOf('.', first + 1);
		if (second < 0 || !long.TryParse(line.AsSpan(0, first), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var counter) || counter <= _received)
		{
			return null;
		}

		var json = line[(second + 1)..];
		var given = new byte[32];
		if (!Convert.TryFromBase64Chars(line.AsSpan(first + 1, second - first - 1), given, out var written) || written != 32
			|| !CryptographicOperations.FixedTimeEquals(given, Mac(receiveKey, counter, json)))
		{
			return null;
		}

		_received = counter;
		return json;
	}
}

/// <summary>One connection: bounded reads (with a time limit), serialized writes, and (after the hello) sealed messages.</summary>
internal sealed class LinkChannel : IDisposable
{
	/// <summary>No line for this long (the guest pings every 10 s at most) ends the link.</summary>
	internal static TimeSpan IdleLimit { get; set; } = TimeSpan.FromSeconds(45);

	private const int MaxBadLines = 20;

	private readonly TcpClient _client;
	private readonly BoundedLineReader _reader;
	private readonly Stream _stream;
	private readonly SemaphoreSlim _write = new(1, 1);
	private LinkSession? _session;

	public LinkChannel(TcpClient client)
	{
		_client = client;
		_stream = client.GetStream();
		_reader = new BoundedLineReader(_stream, LinkWire.MaxLine);
	}

	public void Secure(LinkSession session) => _session = session;

	public Task<string?> ReadRawAsync(CancellationToken cancel) => _reader.ReadLineAsync(cancel);

	public async Task SendRawAsync(string json, CancellationToken cancel)
	{
		await _write.WaitAsync(cancel).ConfigureAwait(false);
		try
		{
			await _stream.WriteAsync(Encoding.UTF8.GetBytes(json + "\n"), cancel).ConfigureAwait(false);
		}
		finally
		{
			_write.Release();
		}
	}

	public async Task SendAsync(string json)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		await _write.WaitAsync(timeout.Token).ConfigureAwait(false);
		try
		{
			var line = _session is { } s ? s.Seal(json) : json;
			await _stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), timeout.Token).ConfigureAwait(false);
		}
		finally
		{
			_write.Release();
		}
	}

	/// <summary>The next good message (its JSON), or null when the link ended, went quiet for <see cref="IdleLimit"/>, was cut off for a too-long line, or sent too much junk.</summary>
	public async Task<string?> ReadSealedAsync(CancellationToken stop)
	{
		var bad = 0;
		while (bad < MaxBadLines)
		{
			using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
			idle.CancelAfter(IdleLimit);
			string? line;
			try
			{
				line = await _reader.ReadLineAsync(idle.Token).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is OperationCanceledException or InvalidDataException or IOException or SocketException or ObjectDisposedException)
			{
				return null;
			}

			if (line is null)
			{
				return null;
			}

			if (_session?.Open(line) is { } json)
			{
				return json;
			}

			bad++;
		}

		return null;
	}

	public void Dispose()
	{
		_client.Dispose();
		_write.Dispose();
	}
}

/// <summary>The host's side: waits for one invited friend on a port, checks the secret once, then sends its state and answers pings. The port closes once the friend is in.</summary>
public sealed class DirectLinkHost : Punch.IHostLink
{
	/// <summary>Strangers being talked to at once; more are shut at the door.</summary>
	public const int MaxAtOnce = 8;

	/// <summary>Of those, from one address: one stranger can't hold every place and keep the friend out.</summary>
	public const int MaxPerAddress = 4;

	/// <summary>A stranger has this long to say a good hello (a friend needs one round trip). A test shortens it.</summary>
	internal static TimeSpan AdmitWithin { get; set; } = TimeSpan.FromSeconds(5);

	private readonly TcpListener _listener;
	private readonly WatchInvite _invite;
	private readonly string _hostName;
	private readonly TimeProvider _time;
	private readonly CancellationTokenSource _stop = new();
	private LinkChannel? _channel;
	private int _used;
	private int _atOnce;
	private readonly Dictionary<IPAddress, int> _perAddress = [];

	/// <param name="bind">Where to listen: loopback in tests; the app binds the address the host typed when it is one of this PC's, else every address.</param>
	public DirectLinkHost(WatchInvite invite, string hostName, IPAddress? bind = null, TimeProvider? time = null)
	{
		_invite = invite;
		_hostName = hostName;
		_time = time ?? TimeProvider.System;
		_listener = new TcpListener(bind ?? IPAddress.Any, invite.Port);
	}

	public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

	public string? GuestName { get; private set; }

	string? Punch.IHostLink.EndReason => null;

	public event Action<LinkState>? GuestState;

	public event Action<string, JsonElement>? Heard;

	public Task SendAsync(string json) => _channel is { } c ? c.SendAsync(json) : Task.CompletedTask;

	/// <summary>The friend went (the link ended, went quiet or was cut off).</summary>
	public event Action? Closed;

	public void Start() => _listener.Start();

	/// <summary>
	/// Waits for a friend who has the secret. A wrong secret, a late one, junk, a slow one or a second try is refused and the wait goes on (each
	/// stranger is dealt with on its own, at most <see cref="MaxAtOnce"/> at a time); false when cancelled. Once a friend is in, the listener is closed.
	/// </summary>
	public async Task<bool> AcceptAsync(CancellationToken cancel)
	{
		var admitted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
		var loop = AcceptLoop(admitted, linked.Token);
		await Task.WhenAny(admitted.Task, loop).ConfigureAwait(false);
		linked.Cancel();
		await loop.ConfigureAwait(false);
		return admitted.Task.IsCompletedSuccessfully && admitted.Task.Result;
	}

	private async Task AcceptLoop(TaskCompletionSource<bool> admitted, CancellationToken cancel)
	{
		try
		{
			while (!cancel.IsCancellationRequested && !admitted.Task.IsCompleted)
			{
				var client = await _listener.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
				if (Enter(client) is not { } from)
				{
					client.Dispose();
					continue;
				}

				_ = Task.Run(() => Deal(client, from, admitted, cancel), CancellationToken.None);
			}
		}
		catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
		{
			// listener closed or the wait was cancelled: the loop ends
		}
	}

	/// <summary>Takes a place for a connection: the address it counts against, or null when the places (all, or that address's) are taken or it is gone already.</summary>
	private IPAddress? Enter(TcpClient client)
	{
		IPAddress from;
		try
		{
			from = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
		}
		catch (Exception ex) when (ex is SocketException or ObjectDisposedException or NullReferenceException)
		{
			return null;
		}

		lock (_perAddress)
		{
			var held = _perAddress.GetValueOrDefault(from);
			if (_atOnce >= MaxAtOnce || held >= MaxPerAddress)
			{
				return null;
			}

			_atOnce++;
			_perAddress[from] = held + 1;
			return from;
		}
	}

	private void Leave(IPAddress from)
	{
		lock (_perAddress)
		{
			_atOnce--;
			if (--_perAddress[from] == 0)
			{
				_perAddress.Remove(from);
			}
		}
	}

	/// <summary>One stranger on its own task: whatever it sends, nothing it does reaches the accept loop.</summary>
	private async Task Deal(TcpClient client, IPAddress from, TaskCompletionSource<bool> admitted, CancellationToken cancel)
	{
		LinkChannel? channel = null;
		var kept = false;
		try
		{
			channel = new LinkChannel(client);
			kept = await TryAdmit(channel, admitted, cancel).ConfigureAwait(false);
		}
		catch (Exception)
		{
			// a peer's bytes can't make this throw past here; whatever it was, this one is refused
		}
		finally
		{
			Leave(from);
			if (!kept)
			{
				if (channel is not null)
				{
					channel.Dispose();
				}
				else
				{
					client.Dispose();
				}
			}
		}
	}

	private async Task<bool> TryAdmit(LinkChannel channel, TaskCompletionSource<bool> admitted, CancellationToken cancel)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		timeout.CancelAfter(AdmitWithin);
		var hostNonce = RandomNumberGenerator.GetBytes(16);
		await channel.SendRawAsync(LinkWire.Challenge(hostNonce), timeout.Token).ConfigureAwait(false);
		var hello = LinkWire.Read(await channel.ReadRawAsync(timeout.Token).ConfigureAwait(false));
		if (hello is not { Type: "hello" } h || LinkWire.Bytes(h.Body, "proof", 32) is not { } given || LinkWire.Bytes(h.Body, "nonce", 16) is not { } guestNonce
			|| !CryptographicOperations.FixedTimeEquals(given, LinkWire.GuestProof(_invite.Secret, hostNonce, guestNonce)))
		{
			await channel.SendRawAsync(LinkWire.Refused("invite"), timeout.Token).ConfigureAwait(false);
			return false;
		}

		if (_invite.IsExpired(_time.GetUtcNow()) || Interlocked.Exchange(ref _used, 1) == 1)
		{
			await channel.SendRawAsync(LinkWire.Refused("used"), timeout.Token).ConfigureAwait(false);
			return false;
		}

		var name = LinkWire.Str(h.Body, "name") ?? "";
		GuestName = LinkWire.Bytes(h.Body, "named", 32) is { } named && CryptographicOperations.FixedTimeEquals(named, LinkWire.NameProof(_invite.Secret, hostNonce, guestNonce, name))
			? Friend.CleanName(name) : ""; // no proof (Nixie 1.20, or a name changed on the way): "A friend"
		await channel.SendRawAsync(LinkWire.Ok(_hostName, LinkWire.HostProof(_invite.Secret, hostNonce, guestNonce)), timeout.Token).ConfigureAwait(false);
		channel.Secure(LinkSession.For(true, _invite.Secret, hostNonce, guestNonce));
		_channel = channel;
		admitted.TrySetResult(true); // said before the port shuts: the accept loop ends on the shut port, and must find this already told
		try
		{
			_listener.Stop(); // one friend, once: the port closes with the secret spent
		}
		catch (SocketException)
		{
		}

		_ = Task.Run(() => ReadLoop(channel), CancellationToken.None);
		return true;
	}

	private async Task ReadLoop(LinkChannel channel)
	{
		try
		{
			while (await channel.ReadSealedAsync(_stop.Token).ConfigureAwait(false) is { } line)
			{
				if (LinkWire.Read(line) is not { } m)
				{
					continue; // junk is ignored, never trusted
				}

				if (m.Type == "ping" && LinkWire.TryPing(m.Body, out var sent))
				{
					await channel.SendAsync(LinkWire.Pong(sent, _time.GetUtcNow().UtcTicks)).ConfigureAwait(false);
				}
				else if (m.Type == "state" && LinkWire.ReadState(m.Body) is { } state)
				{
					GuestState?.Invoke(state);
				}

				Heard?.Invoke(m.Type, m.Body);
			}
		}
		catch (Exception)
		{
			// a failed write or a listener's fault ends this link, nothing more
		}

		Closed?.Invoke();
	}

	/// <summary>Tells the friend where the host is. Nothing else is ever sent.</summary>
	public Task SendStateAsync(LinkState state) => _channel is { } c ? c.SendAsync(LinkWire.State(state)) : Task.CompletedTask;

	public void Dispose()
	{
		_stop.Cancel();
		try
		{
			_listener.Stop();
		}
		catch (SocketException)
		{
		}

		_channel?.Dispose();
	}
}

/// <summary>The friend's side: connects with the invite, proves it has the secret (and that the host does), then reads the host's state and measures the clock.</summary>
public sealed class DirectLinkGuest : Punch.IGuestLink
{
	private TcpClient? _client;
	private LinkChannel? _channel;
	private readonly CancellationTokenSource _stop = new();

	public string? HostName { get; private set; }

	public bool IsConnected => HostName is not null;

	string? Punch.IGuestLink.EndReason => null;

	event Action? Punch.IGuestLink.Connected { add { } remove { } }

	public event Action<string, JsonElement>? Heard;

	public Task SendAsync(string json) => _channel is { } c ? c.SendAsync(json) : Task.CompletedTask;

	public event Action<LinkState>? HostState;

	public event Action<PingSample>? Pinged;

	/// <summary>The host went (the link ended, went quiet or was cut off).</summary>
	public event Action? Closed;

	/// <summary>Null when joined; else why not, in words for the user. Never throws: whatever a host sends, the answer is words.</summary>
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
			var channel = new LinkChannel(_client);
			_channel = channel;
			if (LinkWire.Read(await channel.ReadRawAsync(timeout.Token).ConfigureAwait(false)) is not { Type: "challenge" } c || LinkWire.Bytes(c.Body, "nonce", 16) is not { } hostNonce)
			{
				Close();
				return "That isn't a Nixie watch party.";
			}

			var guestNonce = RandomNumberGenerator.GetBytes(16);
			await channel.SendRawAsync(LinkWire.Hello(invite.Secret, hostNonce, guestNonce, myName), timeout.Token).ConfigureAwait(false);
			if (LinkWire.Read(await channel.ReadRawAsync(timeout.Token).ConfigureAwait(false)) is not { Type: "ok" } ok)
			{
				Close();
				return "The host didn't let you in. Ask for a new invite.";
			}

			if (LinkWire.Bytes(ok.Body, "proof", 32) is not { } hostProof || !CryptographicOperations.FixedTimeEquals(hostProof, LinkWire.HostProof(invite.Secret, hostNonce, guestNonce)))
			{
				Close();
				return "That isn't the host who made the invite. Ask for a new one.";
			}

			channel.Secure(LinkSession.For(false, invite.Secret, hostNonce, guestNonce));
			HostName = invite.HostName; // the invite's, not the answer's: that one isn't covered by the proof
			_ = Task.Run(() => ReadLoop(channel, clock), CancellationToken.None);
			return null;
		}
		catch (Exception)
		{
			Close();
			return "Nixie couldn't reach the host. Check the address, and that your VPN is on.";
		}
	}

	private void Close()
	{
		_channel?.Dispose();
		_client?.Dispose();
		_channel = null;
	}

	private async Task ReadLoop(LinkChannel channel, TimeProvider clock)
	{
		try
		{
			while (await channel.ReadSealedAsync(_stop.Token).ConfigureAwait(false) is { } line)
			{
				if (LinkWire.Read(line) is not { } m)
				{
					continue;
				}

				if (m.Type == "state" && LinkWire.ReadState(m.Body) is { } state)
				{
					HostState?.Invoke(state);
				}
				else if (m.Type == "pong" && LinkWire.TryPong(m.Body, out var sent, out var remote))
				{
					var received = clock.GetUtcNow().UtcTicks;
					Pinged?.Invoke(new PingSample(TimeSpan.FromTicks(sent), TimeSpan.FromTicks(received), TimeSpan.FromTicks(remote)));
				}

				Heard?.Invoke(m.Type, m.Body);
			}
		}
		catch (Exception)
		{
			// a handler's fault or a dead socket ends this link, nothing more
		}

		Closed?.Invoke();
	}

	public Task PingAsync(TimeProvider? time = null) => _channel is { } c ? c.SendAsync(LinkWire.Ping((time ?? TimeProvider.System).GetUtcNow().UtcTicks)) : Task.CompletedTask;

	public Task SendStateAsync(LinkState state) => _channel is { } c ? c.SendAsync(LinkWire.State(state)) : Task.CompletedTask;

	public void Dispose()
	{
		_stop.Cancel();
		Close();
	}
}
