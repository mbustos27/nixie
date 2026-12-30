using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Social.Punch;

/// <summary>Words the direct link says to a person. One line each; every failure says what to do next.</summary>
public static class PunchText
{
	public const string Failed = "Could not connect directly. One of your networks blocks direct links. Try again, use the same server's Watch together, or join over a VPN.";
	public const string GuestTimedOut = "Could not connect directly. Your friend didn't paste your answer in time, or a network blocks direct links. Paste the invite again to make a new answer, or use the same server's Watch together.";
	public const string NoServers = "Add a STUN server in Settings > Other devices > Direct link, then try again.";
	public const string NeedsDirectLink = "This invite is for a direct link. Turn on Direct link in Settings > Other devices, then paste it again.";
	public const string NotYourAnswer = "That isn't the answer to this invite. Ask your friend to paste the invite again and send you the new answer.";
	public const string Connecting = "Connecting directly. This takes a few seconds…";
	public const string MappingChanged = "The watch party ended: this PC's network address changed. Make a new invite.";
	public const string SameNetworkOnly = "Nixie couldn't reach a STUN server, so this invite only works for a friend on the same network. Check that this PC is online, or use the same server's Watch together.";
}

/// <summary>What a friend sends back for a direct-link invite: their candidate addresses, a nonce and a name, with a MAC made from the invite's one-time secret (nobody without the invite can make one). Text: "NXA1-" and base64url.</summary>
public sealed record PunchAnswer(byte[] Nonce, IReadOnlyList<string> Candidates, string Name)
{
	public const string Prefix = "NXA1-";
	public const int MaxCode = 1500;

	public static PunchAnswer Create(IReadOnlyList<string> candidates, string name) => new(RandomNumberGenerator.GetBytes(16), candidates, Friend.CleanName(name));

	private byte[] Mac(byte[] secret) => HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"nxa1|{Convert.ToBase64String(Nonce)}|{string.Join(',', Candidates)}|{Name}"));

	public string ToCode(byte[] secret) => Prefix + Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Wire(Convert.ToBase64String(Nonce), Candidates.ToArray(), Name, Convert.ToBase64String(Mac(secret))))));

	/// <summary>The answer when it is whole and its MAC holds for this invite's secret; null for anything else (another invite's, altered, too long, not an answer).</summary>
	public static PunchAnswer? TryParse(string? code, byte[] secret, bool allowLoopback = false)
	{
		var text = new string((code ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
		if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > MaxCode || Base64Url.TryDecode(text[Prefix.Length..]) is not { } bytes)
		{
			return null;
		}

		try
		{
			if (JsonSerializer.Deserialize<Wire>(bytes) is not { N: { Length: <= 40 } n, C: { } c, M: { Length: <= 60 } m } w)
			{
				return null;
			}

			var nonce = Convert.FromBase64String(n);
			var given = Convert.FromBase64String(m);
			// the MAC covers the list as it was sent; only then are its addresses read as a stranger's (a good MAC makes the friend the sender, not the addresses safe)
			var sent = new PunchAnswer(nonce, c.Take(CandidateRules.Max * 2).Select(x => x ?? "").ToList(), Friend.CleanName(w.U));
			if (nonce.Length != 16 || given.Length != 32 || !CryptographicOperations.FixedTimeEquals(given, sent.Mac(secret)))
			{
				return null;
			}

			var candidates = CandidateRules.Clean(sent.Candidates, allowLoopback).Select(CandidateRules.Format).ToList();
			return candidates.Count > 0 ? sent with { Candidates = candidates } : null;
		}
		catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
		{
			return null;
		}
	}

	private sealed record Wire([property: JsonPropertyName("n")] string? N, [property: JsonPropertyName("c")] string[]? C, [property: JsonPropertyName("u")] string? U, [property: JsonPropertyName("m")] string? M);
}

/// <summary>What both ends of a link have, after 1.23.11: either side may lead, so either side sends and hears every message.</summary>
public interface IPartyLink : IDisposable
{
	/// <summary>Sends one message as it is (<see cref="LinkWire"/>, <see cref="LinkWords"/>).</summary>
	Task SendAsync(string json);

	/// <summary>Every whole message that came, its type and its body: unchecked beyond that.</summary>
	event Action<string, JsonElement>? Heard;

	/// <summary>The link is down for now and is being opened again.</summary>
	bool IsAway => false;
}

/// <summary>What the watch party needs from the host's end of a link, whichever way it was made (a TCP port, or a hole punched in two NATs).</summary>
public interface IHostLink : IPartyLink
{
	/// <summary>The friend's name once they are in; null until then.</summary>
	string? GuestName { get; }

	/// <summary>Why the link ended, in words for the person, when it is not the usual one; null otherwise.</summary>
	string? EndReason { get; }

	event Action? Closed;

	/// <summary>Waits for the friend. True once they are in; false when it was cancelled or could not be done.</summary>
	Task<bool> AcceptAsync(CancellationToken cancel);

	Task SendStateAsync(LinkState state);
}

/// <summary>What the watch party needs from the friend's end of a link.</summary>
public interface IGuestLink : IPartyLink
{
	/// <summary>True once the host is reached (a TCP link is made before it is handed over; a punched one takes a few seconds).</summary>
	bool IsConnected { get; }

	string? EndReason { get; }

	event Action<LinkState>? HostState;

	event Action<PingSample>? Pinged;

	event Action? Closed;

	/// <summary>The host was reached (only a punched link raises this: it is made after the guest has the link).</summary>
	event Action? Connected;

	Task PingAsync(TimeProvider? time = null);

	Task SendStateAsync(LinkState state);
}

/// <summary>The messages of a punched link: the same JSON the TCP link uses, one to a datagram, each sealed by <see cref="Puncher"/>. A ping is answered, a state and a pong are passed on, everything else is ignored.</summary>
internal sealed class PunchedPeer : IDisposable
{
	private readonly Puncher _puncher;
	private readonly TimeProvider _time;

	public PunchedPeer(Puncher puncher, TimeProvider time)
	{
		_puncher = puncher;
		_time = time;
		_puncher.Message += OnMessage;
		_puncher.Closed += why => Closed?.Invoke(why);
		_puncher.Connected += () => Connected?.Invoke();
	}

	public event Action<LinkState>? State;

	public event Action<PingSample>? Pinged;

	public event Action<string, JsonElement>? Heard;

	public event Action<string>? Closed;

	public event Action? Connected;

	public void Send(string json)
	{
		_puncher.Send(Encoding.UTF8.GetBytes(json));
	}

	private void OnMessage(byte[] payload)
	{
		string text;
		try
		{
			text = new UTF8Encoding(false, true).GetString(payload);
		}
		catch (ArgumentException)
		{
			return;
		}

		if (LinkWire.Read(text) is not { } m)
		{
			return;
		}

		if (m.Type == "ping" && LinkWire.TryPing(m.Body, out var sent))
		{
			Send(LinkWire.Pong(sent, _time.GetUtcNow().UtcTicks));
		}
		else if (m.Type == "state" && LinkWire.ReadState(m.Body) is { } state)
		{
			State?.Invoke(state);
		}
		else if (m.Type == "pong" && LinkWire.TryPong(m.Body, out var pingAt, out var remote))
		{
			var received = _time.GetUtcNow().UtcTicks;
			Pinged?.Invoke(new PingSample(TimeSpan.FromTicks(pingAt), TimeSpan.FromTicks(received), TimeSpan.FromTicks(remote)));
		}

		Heard?.Invoke(m.Type, m.Body);
	}

	public void Dispose() => _puncher.Dispose();
}

/// <summary>
/// The host's end of a direct link made with a punch: it holds the UDP port (the same one the invite's address came from) while the invite waits,
/// keeps the NAT's mapping alive and checks it has not moved, takes the friend's answer once, and punches for it. The friend is "in" when the
/// first good datagram arrives; until then <see cref="GuestName"/> is null.
/// </summary>
public sealed class PunchedHostLink : IHostLink
{
	private readonly PunchSocket _socket;
	private readonly WatchInvite _invite;
	private readonly TimeProvider _time;
	private readonly PunchTiming _timing;
	private readonly bool _allowLoopback;
	private readonly IPEndPoint? _keepServer;
	private readonly IPEndPoint? _mapped;
	private readonly CancellationTokenSource _stop = new();
	private readonly TaskCompletionSource<bool> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private PunchedPeer? _peer;
	private Puncher? _puncher;
	private int _answered;
	private int _ended;

	/// <summary>How often the NAT's mapping is refreshed and checked while the invite waits.</summary>
	internal static TimeSpan MappingEvery { get; set; } = TimeSpan.FromSeconds(15);

	public PunchedHostLink(PunchSocket socket, WatchInvite invite, TimeProvider? time = null, PunchTiming? timing = null, IPEndPoint? keepServer = null, IPEndPoint? mapped = null, bool allowLoopback = false)
	{
		_socket = socket;
		_invite = invite;
		_time = time ?? TimeProvider.System;
		_timing = timing ?? PunchTiming.Host;
		_keepServer = keepServer;
		_mapped = mapped;
		_allowLoopback = allowLoopback;
		if (keepServer is not null && mapped is not null)
		{
			_ = Task.Run(KeepMapping);
		}
	}

	public string? GuestName { get; private set; }

	public string? EndReason { get; private set; }

	/// <summary>The friend's answer is in and the punch is running.</summary>
	public bool IsAnswered => Volatile.Read(ref _answered) == 1;

	/// <summary>The try that is running (1 of <see cref="Attempts"/>), 0 before an answer.</summary>
	public int Attempt => _puncher?.Attempt ?? 0;

	public int Attempts => _timing.Attempts;

	public event Action? Closed;

	public event Action<string, JsonElement>? Heard;

	public Task SendAsync(string json)
	{
		if (GuestName is not null)
		{
			_peer?.Send(json);
		}

		return Task.CompletedTask;
	}

	/// <summary>The friend's name once their answer is in (before the path is found): for a line that says who is being connected.</summary>
	public string? AnsweredBy { get; private set; }

	/// <summary>Takes the friend's answer. Null when it was taken and the punch has begun, else why not, in words. One answer only: a second is refused.</summary>
	public string? TakeAnswer(string? code)
	{
		if (_invite.IsExpired(_time.GetUtcNow()))
		{
			return "That invite has expired. Make a new one.";
		}

		if (Volatile.Read(ref _ended) == 1)
		{
			return "The watch party is over. Make a new invite.";
		}

		if (PunchAnswer.TryParse(code, _invite.Secret, _allowLoopback) is not { } answer)
		{
			return PunchText.NotYourAnswer;
		}

		if (Interlocked.Exchange(ref _answered, 1) == 1)
		{
			return "An answer was already used for this invite. Make a new one.";
		}

		AnsweredBy = answer.Name;
		var puncher = new Puncher(_socket, true, _invite.Secret, answer.Nonce, answer.Candidates.Select(c => CandidateRules.TryParse(c, _allowLoopback)!), _timing);
		_puncher = puncher;
		var peer = new PunchedPeer(puncher, _time);
		_peer = peer;
		peer.Connected += () =>
		{
			GuestName = Friend.CleanName(answer.Name) is { Length: > 0 } n ? n : "A friend";
			_done.TrySetResult(true);
		};
		peer.Closed += _ => End(null);
		peer.Heard += (type, body) => Heard?.Invoke(type, body);
		_ = Task.Run(async () =>
		{
			try
			{
				if (!await puncher.ConnectAsync(_stop.Token).ConfigureAwait(false) && !puncher.IsConnected)
				{
					EndReason = PunchText.Failed;
					_done.TrySetResult(false);
				}
			}
			catch (Exception)
			{
				EndReason = PunchText.Failed;
				_done.TrySetResult(false);
			}
		});
		return null;
	}

	/// <summary>True once the friend is in; false when the tries were used up, the host left, or the mapping moved.</summary>
	public async Task<bool> AcceptAsync(CancellationToken cancel)
	{
		using var reg = cancel.Register(() => _done.TrySetResult(false));
		return await _done.Task.ConfigureAwait(false);
	}

	private async Task KeepMapping()
	{
		try
		{
			while (!_stop.IsCancellationRequested && !IsAnswered)
			{
				await Task.Delay(MappingEvery, _stop.Token).ConfigureAwait(false);
				if (IsAnswered)
				{
					return; // the punch's own datagrams keep it open now
				}

				var seen = await _socket.AskAsync(_keepServer!, TimeSpan.FromSeconds(3), _stop.Token).ConfigureAwait(false);
				if (seen is not null && !seen.Equals(_mapped))
				{
					EndReason = PunchText.MappingChanged;
					_done.TrySetResult(false);
					End(PunchText.MappingChanged);
					return;
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	private void End(string? why)
	{
		if (Interlocked.Exchange(ref _ended, 1) == 0)
		{
			if (why is not null)
			{
				EndReason = why;
			}

			Closed?.Invoke();
		}
	}

	public Task SendStateAsync(LinkState state) => SendAsync(LinkWire.State(state));

	public void Dispose()
	{
		Interlocked.Exchange(ref _ended, 1);
		_stop.Cancel();
		_done.TrySetResult(false);
		if (_peer is not null)
		{
			_peer.Dispose(); // the puncher owns the socket once there is one
		}
		else
		{
			_socket.Dispose();
		}
	}
}

/// <summary>The friend's end: made from the invite and the friend's own candidates, it punches until the host answers, then speaks the same messages as the TCP link.</summary>
public sealed class PunchedGuestLink : IGuestLink
{
	private readonly PunchedPeer _peer;
	private readonly Puncher _puncher;
	private readonly TimeProvider _time;
	private readonly CancellationTokenSource _stop = new();
	private int _ended;

	public PunchedGuestLink(PunchSocket socket, WatchInvite invite, byte[] guestNonce, TimeProvider? time = null, PunchTiming? timing = null, bool allowLoopback = false)
	{
		_time = time ?? TimeProvider.System;
		var remote = CandidateRules.Clean(invite.Candidates, allowLoopback);
		_puncher = new Puncher(socket, false, invite.Secret, guestNonce, remote, timing ?? PunchTiming.GuestFor(invite.ExpiresAt - _time.GetUtcNow()));
		_peer = new PunchedPeer(_puncher, _time);
		_peer.State += s => HostState?.Invoke(s);
		_peer.Pinged += p => Pinged?.Invoke(p);
		_peer.Connected += () => Connected?.Invoke();
		_peer.Closed += _ => End(null);
		_peer.Heard += (type, body) => Heard?.Invoke(type, body);
	}

	public bool IsConnected => _puncher.IsConnected;

	public event Action<string, JsonElement>? Heard;

	public Task SendAsync(string json)
	{
		if (IsConnected)
		{
			_peer.Send(json);
		}

		return Task.CompletedTask;
	}

	public string? EndReason { get; private set; }

	public event Action<LinkState>? HostState;

	public event Action<PingSample>? Pinged;

	public event Action? Closed;

	public event Action? Connected;

	/// <summary>Starts punching in the background; <see cref="Closed"/> follows (with <see cref="EndReason"/>) when the tries are used up.</summary>
	public void Start()
	{
		_ = Task.Run(async () =>
		{
			try
			{
				if (!await _puncher.ConnectAsync(_stop.Token).ConfigureAwait(false) && !_puncher.IsConnected && !_stop.IsCancellationRequested)
				{
					End(PunchText.GuestTimedOut);
				}
			}
			catch (Exception)
			{
				End(PunchText.Failed);
			}
		});
	}

	private void End(string? why)
	{
		if (Interlocked.Exchange(ref _ended, 1) == 0)
		{
			EndReason = why;
			Closed?.Invoke();
		}
	}

	public Task PingAsync(TimeProvider? time = null)
	{
		if (IsConnected)
		{
			_peer.Send(LinkWire.Ping((time ?? _time).GetUtcNow().UtcTicks));
		}

		return Task.CompletedTask;
	}

	public Task SendStateAsync(LinkState state) => SendAsync(LinkWire.State(state));

	public void Dispose()
	{
		Interlocked.Exchange(ref _ended, 1);
		_stop.Cancel();
		_peer.Dispose();
	}
}
