using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace FluentFin.Core.Social.Punch;

internal enum FrameType : byte
{
	/// <summary>"Is it you?": 16 random bytes.</summary>
	Probe = 1,

	/// <summary>"Yes, it is me": the same 16 bytes back, no larger than the probe.</summary>
	Ack = 2,

	/// <summary>One watch-party message (the same JSON lines the TCP link uses).</summary>
	Data = 3,

	/// <summary>Nothing but "still here": keeps the NAT's hole open.</summary>
	Keep = 4,

	/// <summary>"I'm leaving."</summary>
	Bye = 5,
}

/// <summary>
/// Nixie 1.20 (hole punching): one datagram is `ver(1) | type(1) | counter(8) | ciphertext | tag(16)`. The ciphertext is AES-256-GCM; the header is
/// authenticated with it. There is one key for each direction, derived with HKDF-SHA256 (an HMAC construction) from the invite's one-time secret
/// and the friend's nonce, and the GCM nonce is the counter, which only ever goes up on this side (so a nonce is never used twice under a key), and
/// which the other side checks against a sliding window (a copy of an old datagram is refused). A datagram that fails to open is dropped: nothing is ever
/// sent back to it. What a stranger on the path sees is sizes and times, and nothing of what the datagrams say.
/// </summary>
internal sealed class PunchCipher : IDisposable
{
	public const byte Version = 1;
	public const int HeaderLength = 10;
	public const int TagLength = 16;
	public const int MinFrame = HeaderLength + TagLength;

	private readonly object _lock = new();
	private readonly AesGcm _send;
	private readonly AesGcm _receive;
	private long _counter;
	private long _highest;
	private ulong _seen;

	private PunchCipher(byte[] sendKey, byte[] receiveKey)
	{
		_send = new AesGcm(sendKey, TagLength);
		_receive = new AesGcm(receiveKey, TagLength);
	}

	public static byte[] Key(byte[] secret, byte[] guestNonce, string direction) =>
		HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, guestNonce, Encoding.ASCII.GetBytes("nixie-punch-v1|" + direction));

	public static PunchCipher For(bool host, byte[] secret, byte[] guestNonce)
	{
		var toGuest = Key(secret, guestNonce, "h2g");
		var toHost = Key(secret, guestNonce, "g2h");
		return host ? new PunchCipher(toGuest, toHost) : new PunchCipher(toHost, toGuest);
	}

	private static byte[] Nonce(long counter)
	{
		var nonce = new byte[12];
		BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), counter);
		return nonce;
	}

	/// <summary>One datagram. Throws for a payload that would not fit <see cref="PunchSocket.MaxDatagram"/>.</summary>
	public byte[] Seal(FrameType type, ReadOnlySpan<byte> payload)
	{
		if (HeaderLength + payload.Length + TagLength > PunchSocket.MaxDatagram)
		{
			throw new ArgumentException("That message is too large for one datagram.", nameof(payload));
		}

		var frame = new byte[HeaderLength + payload.Length + TagLength];
		lock (_lock)
		{
			var counter = ++_counter;
			frame[0] = Version;
			frame[1] = (byte)type;
			BinaryPrimitives.WriteInt64BigEndian(frame.AsSpan(2), counter);
			_send.Encrypt(Nonce(counter), payload, frame.AsSpan(HeaderLength, payload.Length), frame.AsSpan(HeaderLength + payload.Length, TagLength), frame.AsSpan(0, HeaderLength));
		}

		return frame;
	}

	/// <summary>True when the datagram is whole, current, fresh and made with this session's key. Nothing here throws.</summary>
	public bool TryOpen(ReadOnlySpan<byte> frame, out FrameType type, out byte[] payload)
	{
		type = 0;
		payload = [];
		if (frame.Length is < MinFrame or > PunchSocket.MaxDatagram || frame[0] != Version || frame[1] is < 1 or > 5)
		{
			return false;
		}

		var counter = BinaryPrimitives.ReadInt64BigEndian(frame[2..]);
		var length = frame.Length - MinFrame;
		var plain = new byte[length];
		lock (_lock)
		{
			if (!Fresh(counter))
			{
				return false;
			}

			try
			{
				_receive.Decrypt(Nonce(counter), frame.Slice(HeaderLength, length), frame.Slice(HeaderLength + length, TagLength), plain, frame[..HeaderLength]);
			}
			catch (CryptographicException)
			{
				return false;
			}

			Mark(counter);
		}

		type = (FrameType)frame[1];
		payload = plain;
		return true;
	}

	private bool Fresh(long counter) => counter > 0 && (counter > _highest || (_highest - counter < 64 && (_seen & (1UL << (int)(_highest - counter))) == 0));

	private void Mark(long counter)
	{
		if (counter > _highest)
		{
			var shift = counter - _highest;
			_seen = shift >= 64 ? 0 : _seen << (int)shift;
			_seen |= 1;
			_highest = counter;
		}
		else
		{
			_seen |= 1UL << (int)(_highest - counter);
		}
	}

	public void Dispose()
	{
		_send.Dispose();
		_receive.Dispose();
	}
}

/// <summary>How long a punch tries and how often it speaks. The defaults are what the app uses; a test shortens them.</summary>
public sealed record PunchTiming
{
	public TimeSpan ProbeEvery { get; init; } = TimeSpan.FromMilliseconds(100);

	/// <summary>How long one try lasts.</summary>
	public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(12);

	public int Attempts { get; init; } = 3;

	/// <summary>After this long in one try the probes slow to <see cref="SlowEvery"/> (zero: never). A friend who waits for the host to paste the answer for minutes sends 1 a second, not 4.</summary>
	public TimeSpan SlowAfter { get; init; } = TimeSpan.Zero;

	public TimeSpan SlowEvery { get; init; } = TimeSpan.FromSeconds(1);

	/// <summary>The rest between two tries.</summary>
	public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(1);

	public TimeSpan KeepAlive { get; init; } = TimeSpan.FromSeconds(15);

	/// <summary>No datagram from the friend for this long ends the link.</summary>
	public TimeSpan Idle { get; init; } = TimeSpan.FromSeconds(45);

	/// <summary>Datagrams read from one source in a second; more are dropped unread. Two addresses of one friend on the same network make 20 a second honestly.</summary>
	public int PerSource { get; init; } = 40;

	/// <summary>Datagrams read from anyone in a second.</summary>
	public int InAll { get; init; } = 400;

	/// <summary>The host tries three times for 12 s as soon as the friend's answer is in.</summary>
	public static PunchTiming Host => new();

	/// <summary>The friend starts before the host has the answer, so it keeps trying, more gently, until the invite has run out (and the host's own tries after a last-minute paste are over).</summary>
	public static PunchTiming Guest => GuestFor(WatchInvite.PunchLifetime);

	/// <summary>How long the invite still has to live is how long the friend keeps trying (the host's invite note says the same), plus the host's three tries after a paste at the very end. Never longer than an invite can live, whatever time a made-up one says.</summary>
	public static PunchTiming GuestFor(TimeSpan inviteLeft) => new()
	{
		ProbeEvery = TimeSpan.FromMilliseconds(250),
		SlowAfter = TimeSpan.FromSeconds(30),
		Window = TimeSpan.FromTicks(Math.Clamp(inviteLeft.Ticks, 0, WatchInvite.PunchLifetime.Ticks)) + TimeSpan.FromSeconds(40),
		Attempts = 1,
	};
}

/// <summary>
/// Nixie 1.20 (hole punching): both sides send a small probe to every address the other might be at, at the same time. Each side's NAT sees its own
/// PC talk to the friend first, and lets the friend's answer in. The first datagram that opens and proves the friend is there (an ack of OUR probe, or
/// any good frame from them) fixes the path; from then on only that address is spoken to or listened to. Unauthenticated datagrams get no reply, a probe's
/// ack is no larger than the probe (nothing can be amplified), and reading is limited per source and in all.
/// </summary>
public sealed class Puncher : IDisposable
{
	private readonly PunchSocket _socket;
	private readonly PunchCipher _cipher;
	private readonly IReadOnlyList<IPEndPoint> _remote;
	private readonly PunchTiming _timing;
	private readonly CancellationTokenSource _stop = new();
	private readonly TaskCompletionSource<bool> _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly object _lock = new();
	private readonly HashSet<string> _probes = [];
	private readonly Queue<string> _probeOrder = new();
	private readonly Dictionary<IPEndPoint, int> _perSource = [];
	private long _second = -1;
	private int _inAll;
	private IPEndPoint? _path;
	private long _lastHeard;
	private int _closed;
	private int _disposed;

	public Puncher(PunchSocket socket, bool host, byte[] secret, byte[] guestNonce, IEnumerable<IPEndPoint> remote, PunchTiming? timing = null)
	{
		_socket = socket;
		_cipher = PunchCipher.For(host, secret, guestNonce);
		_remote = remote.Take(CandidateRules.Max).ToList();
		_timing = timing ?? (host ? PunchTiming.Host : PunchTiming.Guest);
		_socket.Datagram += OnDatagram;
	}

	/// <summary>The address the friend answers from, once found.</summary>
	public IPEndPoint? Path => Volatile.Read(ref _path);

	public bool IsConnected => Path is not null;

	/// <summary>The try that is running now (1 to <see cref="PunchTiming.Attempts"/>).</summary>
	public int Attempt { get; private set; }

	public int Attempts => _timing.Attempts;

	/// <summary>The path was found.</summary>
	public event Action? Connected;

	/// <summary>One message from the friend (the JSON of a watch-party line). Runs on the receive loop: it must not block.</summary>
	public event Action<byte[]>? Message;

	/// <summary>A path that was found is gone (the friend left, or nothing came for the idle time).</summary>
	public event Action<string>? Closed;

	/// <summary>Sends probes until the path is found or the tries are used up. True when the path was found.</summary>
	public async Task<bool> ConnectAsync(CancellationToken cancel)
	{
		try
		{
			using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
			for (var attempt = 1; attempt <= _timing.Attempts && !IsConnected; attempt++)
			{
				Attempt = attempt;
				var clock = Stopwatch.StartNew();
				while (!IsConnected && clock.Elapsed < _timing.Window)
				{
					foreach (var to in _remote)
					{
						SendProbe(to);
					}

					var every = _timing.SlowAfter > TimeSpan.Zero && clock.Elapsed >= _timing.SlowAfter ? _timing.SlowEvery : _timing.ProbeEvery;
					await Task.WhenAny(_connected.Task, Task.Delay(every, linked.Token)).ConfigureAwait(false);
					linked.Token.ThrowIfCancellationRequested();
				}

				if (!IsConnected && attempt < _timing.Attempts)
				{
					await Task.Delay(_timing.Pause, linked.Token).ConfigureAwait(false);
				}
			}
		}
		catch (OperationCanceledException)
		{
			return IsConnected;
		}

		return IsConnected;
	}

	private void SendProbe(IPEndPoint to)
	{
		var nonce = RandomNumberGenerator.GetBytes(16);
		var key = Convert.ToHexString(nonce);
		lock (_lock)
		{
			_probes.Add(key);
			_probeOrder.Enqueue(key);
			while (_probeOrder.Count > 256)
			{
				_probes.Remove(_probeOrder.Dequeue());
			}
		}

		_socket.Send(to, _cipher.Seal(FrameType.Probe, nonce));
	}

	/// <summary>Sends one message to the friend. False when there is no path yet, or the message is too large for a datagram.</summary>
	public bool Send(ReadOnlySpan<byte> message)
	{
		if (Path is not { } path || Volatile.Read(ref _closed) == 1)
		{
			return false;
		}

		try
		{
			_socket.Send(path, _cipher.Seal(FrameType.Data, message));
			return true;
		}
		catch (ArgumentException)
		{
			return false;
		}
	}

	private bool Allow(IPEndPoint from)
	{
		lock (_lock)
		{
			var now = Environment.TickCount64 / 1000;
			if (now != _second)
			{
				_second = now;
				_inAll = 0;
				_perSource.Clear();
			}

			// the friend's own addresses (the path, the candidates in the answer or invite) are not counted against the all-sources budget: a stranger's flood
			// of junk from rotating ports can't use up what the friend needs; they keep the per-source limit
			if (!Known(from) && ++_inAll > _timing.InAll)
			{
				return false;
			}

			if (_perSource.TryGetValue(from, out var n))
			{
				_perSource[from] = n + 1;
				return n < _timing.PerSource;
			}

			if (_perSource.Count < 64)
			{
				_perSource[from] = 1;
			}

			return true; // a source beyond the table is read (the key decides), within the all-sources limit
		}
	}

	private bool Known(IPEndPoint from)
	{
		if (Path is { } path && path.Equals(from))
		{
			return true;
		}

		foreach (var r in _remote)
		{
			if (r.Equals(from))
			{
				return true;
			}
		}

		return false;
	}

	private void OnDatagram(IPEndPoint from, byte[] data)
	{
		if (Volatile.Read(ref _disposed) == 1 || data.Length < PunchCipher.MinFrame || data.Length > PunchSocket.MaxDatagram)
		{
			return;
		}

		if (!Allow(from) || !_cipher.TryOpen(data, out var type, out var payload))
		{
			return; // not made with this session's key (or a copy, or too many): dropped, never answered
		}

		Volatile.Write(ref _lastHeard, Environment.TickCount64);
		switch (type)
		{
			case FrameType.Probe when payload.Length == 16:
				_socket.Send(from, _cipher.Seal(FrameType.Ack, payload));
				break;
			case FrameType.Ack when payload.Length == 16:
				bool ours;
				lock (_lock)
				{
					ours = _probes.Contains(Convert.ToHexString(payload));
				}

				if (ours)
				{
					Lock(from);
				}

				break;
			case FrameType.Data:
				if (Lock(from) || Path?.Equals(from) == true)
				{
					Message?.Invoke(payload);
				}

				break;
			case FrameType.Keep:
				Lock(from);
				break;
			case FrameType.Bye:
				if (Path is not null)
				{
					End("The friend left."); // opened with the session key: it is the friend, from whichever address
				}

				break;
		}
	}

	/// <summary>
	/// Fixes the path to <paramref name="from"/>, or moves it there when the friend is heard from another address (WireGuard-style roaming: only a frame that
	/// opened with the session key and passed the replay window gets here, so it is the friend). Two sides that found different paths (one probe lost) meet
	/// on the later one; a NAT that rebinds mid-party is followed. Always true: the caller has an authenticated frame.
	/// </summary>
	private bool Lock(IPEndPoint from)
	{
		if (Interlocked.CompareExchange(ref _path, from, null) is { } existing)
		{
			if (!existing.Equals(from))
			{
				Interlocked.Exchange(ref _path, from);
			}

			return true;
		}

		Volatile.Write(ref _lastHeard, Environment.TickCount64);
		_connected.TrySetResult(true);
		_ = Task.Run(KeepAliveLoop);
		try
		{
			Connected?.Invoke();
		}
		catch (Exception)
		{
			// a handler's fault is not the path's
		}

		return true;
	}

	private async Task KeepAliveLoop()
	{
		try
		{
			var sinceKeep = Stopwatch.StartNew();
			var tick = TimeSpan.FromMilliseconds(Math.Clamp(_timing.Idle.TotalMilliseconds / 4, 20, 1000));
			while (!_stop.IsCancellationRequested)
			{
				await Task.Delay(tick, _stop.Token).ConfigureAwait(false);
				if (Volatile.Read(ref _closed) == 1)
				{
					return;
				}

				if (Environment.TickCount64 - Volatile.Read(ref _lastHeard) > _timing.Idle.TotalMilliseconds)
				{
					End("The friend's connection went quiet.");
					return;
				}

				if (sinceKeep.Elapsed >= _timing.KeepAlive && Path is { } path)
				{
					sinceKeep.Restart();
					_socket.Send(path, _cipher.Seal(FrameType.Keep, []));
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	private void End(string why)
	{
		if (Interlocked.Exchange(ref _closed, 1) == 0)
		{
			try
			{
				Closed?.Invoke(why);
			}
			catch (Exception)
			{
				// a handler's fault ends nothing more
			}
		}
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 1)
		{
			return;
		}

		if (Path is { } path && Interlocked.Exchange(ref _closed, 1) == 0)
		{
			try
			{
				var bye = _cipher.Seal(FrameType.Bye, []);
				_socket.Send(path, bye);
				_socket.Send(path, bye); // one datagram can be lost; a second costs nothing (the friend ignores the copy)
			}
			catch (Exception)
			{
				// leaving is best effort
			}
		}

		_stop.Cancel();
		_socket.Datagram -= OnDatagram;
		_socket.Dispose();
		_cipher.Dispose();
		_connected.TrySetResult(false);
	}
}
