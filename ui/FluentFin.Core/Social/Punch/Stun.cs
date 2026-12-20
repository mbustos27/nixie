using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace FluentFin.Core.Social.Punch;

/// <summary>
/// Nixie 1.20 (hole punching): the one thing Nixie needs from a STUN server (RFC 8489): "what address and port do you see me at?". A Binding Request
/// is 20 bytes, with no attributes; the answer's XOR-MAPPED-ADDRESS is this PC's public address and port. Pure: no sockets here. Everything in an
/// answer is a stranger's input: lengths, attribute sizes, the family, the transaction id and the cookie are all checked, and nothing throws.
/// </summary>
public static class StunCodec
{
	public const uint Cookie = 0x2112A442;
	public const int HeaderLength = 20;

	/// <summary>RFC 8489 asks for messages under the smallest path MTU: nothing longer is read.</summary>
	public const int MaxMessage = 548;

	private const ushort BindingRequest = 0x0001;
	private const ushort BindingSuccess = 0x0101;
	private const ushort MappedAddress = 0x0001;
	private const ushort XorMappedAddress = 0x0020;

	public static byte[] NewTransactionId() => RandomNumberGenerator.GetBytes(12);

	public static byte[] BuildBindingRequest(ReadOnlySpan<byte> transactionId)
	{
		var message = new byte[HeaderLength];
		BinaryPrimitives.WriteUInt16BigEndian(message, BindingRequest);
		BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(2), 0);
		BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(4), Cookie);
		transactionId[..12].CopyTo(message.AsSpan(8));
		return message;
	}

	/// <summary>True when the bytes look like a STUN message at all (top bits zero, magic cookie): what the socket uses to tell STUN apart from a friend's frames.</summary>
	public static bool LooksLikeStun(ReadOnlySpan<byte> packet) =>
		packet.Length >= HeaderLength && (packet[0] & 0xC0) == 0 && BinaryPrimitives.ReadUInt32BigEndian(packet[4..]) == Cookie;

	/// <summary>The transaction id of a STUN-looking message, or null.</summary>
	public static byte[]? TransactionIdOf(ReadOnlySpan<byte> packet) => LooksLikeStun(packet) ? packet.Slice(8, 12).ToArray() : null;

	/// <summary>
	/// The public address a good Binding success answer names, or null for anything else: too short or long, a length that doesn't add up, a wrong
	/// cookie or transaction id, an error answer, an address of a kind that can't be a public address, or a family and length that disagree.
	/// </summary>
	public static IPEndPoint? ParseBindingSuccess(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> transactionId)
	{
		if (packet.Length is < HeaderLength or > MaxMessage || !LooksLikeStun(packet) || BinaryPrimitives.ReadUInt16BigEndian(packet) != BindingSuccess
			|| !packet.Slice(8, 12).SequenceEqual(transactionId[..12]))
		{
			return null;
		}

		var length = BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
		if (length != packet.Length - HeaderLength || length % 4 != 0)
		{
			return null;
		}

		IPEndPoint? plain = null;
		var at = HeaderLength;
		while (at + 4 <= packet.Length)
		{
			var type = BinaryPrimitives.ReadUInt16BigEndian(packet[at..]);
			var size = BinaryPrimitives.ReadUInt16BigEndian(packet[(at + 2)..]);
			var value = at + 4;
			if (value + size > packet.Length)
			{
				return null; // an attribute that runs past the message
			}

			if (type == XorMappedAddress)
			{
				return Address(packet.Slice(value, size), packet.Slice(8, 12), xor: true);
			}

			if (type == MappedAddress && plain is null)
			{
				plain = Address(packet.Slice(value, size), packet.Slice(8, 12), xor: false);
			}

			at = value + ((size + 3) & ~3);
		}

		return plain;
	}

	private static IPEndPoint? Address(ReadOnlySpan<byte> value, ReadOnlySpan<byte> transactionId, bool xor)
	{
		if (value.Length < 4 || value[0] != 0)
		{
			return null;
		}

		var family = value[1];
		var length = family == 0x01 ? 4 : family == 0x02 ? 16 : 0;
		if (length == 0 || value.Length != 4 + length)
		{
			return null;
		}

		var port = BinaryPrimitives.ReadUInt16BigEndian(value[2..]);
		var bytes = value.Slice(4, length).ToArray();
		if (xor)
		{
			port ^= (ushort)(Cookie >> 16);
			var mask = new byte[16];
			BinaryPrimitives.WriteUInt32BigEndian(mask, Cookie);
			transactionId.CopyTo(mask.AsSpan(4));
			for (var i = 0; i < length; i++)
			{
				bytes[i] ^= mask[i];
			}
		}

		var address = new IPAddress(bytes);
		return CandidateRules.IsUsable(address, port) ? new IPEndPoint(address, port) : null;
	}
}

/// <summary>One UDP port: what the punch needs from a socket, so a test can put a made-up network under it.</summary>
public interface IUdpPort : IDisposable
{
	int LocalPort { get; }

	/// <summary>True when this port can talk to IPv6 addresses as well as IPv4 ones.</summary>
	bool HasIPv6 { get; }

	/// <summary>The next datagram (the sender's address is a plain IPv4 or IPv6 one), or null once the port is closed.</summary>
	Task<(IPEndPoint From, byte[] Data)?> ReceiveAsync(CancellationToken cancel);

	void Send(IPEndPoint to, ReadOnlySpan<byte> data);
}

/// <summary>A real UDP socket: dual-stack when this PC can (one port for IPv4 and IPv6), else IPv4 only. The port stays the same for STUN and for the link: a NAT's mapping is per socket.</summary>
public sealed class RealUdpPort : IUdpPort
{
	private readonly Socket _socket;
	private readonly byte[] _buffer = new byte[2048];

	public RealUdpPort(IPAddress? bind = null)
	{
		if (bind is not null)
		{
			_socket = new Socket(bind.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
			_socket.Bind(new IPEndPoint(bind, 0));
			HasIPv6 = bind.AddressFamily == AddressFamily.InterNetworkV6;
		}
		else
		{
			Socket? socket = null;
			try
			{
				if (Socket.OSSupportsIPv6)
				{
					socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = true };
					socket.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
					HasIPv6 = true;
				}
			}
			catch (SocketException)
			{
				socket?.Dispose();
				socket = null;
			}

			if (socket is null)
			{
				socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
				socket.Bind(new IPEndPoint(IPAddress.Any, 0));
			}

			_socket = socket;
		}

		try
		{
			// Windows reports an ICMP "port unreachable" from an earlier send as an error on the NEXT receive: with many probes to closed ports that would end the loop
			_socket.IOControl(-1744830452, [0, 0, 0, 0], null);
		}
		catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException or NotSupportedException)
		{
		}
	}

	public int LocalPort => ((IPEndPoint)_socket.LocalEndPoint!).Port;

	public bool HasIPv6 { get; }

	public async Task<(IPEndPoint From, byte[] Data)?> ReceiveAsync(CancellationToken cancel)
	{
		var any = _socket.AddressFamily == AddressFamily.InterNetworkV6 ? new IPEndPoint(IPAddress.IPv6Any, 0) : new IPEndPoint(IPAddress.Any, 0);
		while (!cancel.IsCancellationRequested)
		{
			try
			{
				var got = await _socket.ReceiveFromAsync(_buffer, SocketFlags.None, any, cancel).ConfigureAwait(false);
				var from = (IPEndPoint)got.RemoteEndPoint;
				return (PunchSocket.Plain(from), _buffer.AsSpan(0, got.ReceivedBytes).ToArray());
			}
			catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize or SocketError.NetworkReset or SocketError.HostUnreachable or SocketError.NetworkUnreachable)
			{
				// one bad datagram, or an ICMP answer to an earlier probe: not the end of the port
			}
			catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
			{
				return null;
			}
		}

		return null;
	}

	public void Send(IPEndPoint to, ReadOnlySpan<byte> data)
	{
		try
		{
			var target = _socket.AddressFamily == AddressFamily.InterNetworkV6 ? new IPEndPoint(to.Address.MapToIPv6(), to.Port) : to;
			if (target.AddressFamily != _socket.AddressFamily)
			{
				return; // a v6 target from a v4-only port: nothing to send on
			}

			_socket.SendTo(data, SocketFlags.None, target);
		}
		catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
		{
			// the network refused or the port is closed: a probe that doesn't leave is a probe that is lost
		}
	}

	public void Dispose() => _socket.Dispose();
}

/// <summary>
/// One UDP port with a receive loop: STUN answers go to whoever asked (checked against the server asked, so a stranger who sends something that
/// looks like an answer is ignored), everything else goes to <see cref="Datagram"/>. At most <see cref="MaxOutstanding"/> questions wait at once per server.
/// </summary>
public sealed class PunchSocket : IDisposable
{
	public const int MaxOutstanding = 10;

	/// <summary>Nothing bigger than this is passed on: a link's frames are small.</summary>
	public const int MaxDatagram = 600;

	private readonly IUdpPort _port;
	private readonly CancellationTokenSource _stop = new();
	private readonly object _lock = new();
	private readonly Dictionary<string, (IPEndPoint Server, byte[] Id, TaskCompletionSource<IPEndPoint?> Answer)> _waiting = [];
	private readonly Task _loop;

	public PunchSocket(IUdpPort? port = null)
	{
		_port = port ?? new RealUdpPort();
		_loop = Task.Run(Loop);
	}

	public int LocalPort => _port.LocalPort;

	public bool HasIPv6 => _port.HasIPv6;

	/// <summary>Anything that is not STUN, from anyone (already no larger than <see cref="MaxDatagram"/>). Handlers run on the receive loop: they must not block.</summary>
	public event Action<IPEndPoint, byte[]>? Datagram;

	/// <summary>An IPv4 address that came in as an IPv4-mapped IPv6 one, as the plain IPv4 one; everything else as it is.</summary>
	public static IPEndPoint Plain(IPEndPoint ep) => ep.Address.IsIPv4MappedToIPv6 ? new IPEndPoint(ep.Address.MapToIPv4(), ep.Port) : ep;

	public void Send(IPEndPoint to, ReadOnlySpan<byte> data) => _port.Send(to, data);

	private async Task Loop()
	{
		try
		{
			while (!_stop.IsCancellationRequested && await _port.ReceiveAsync(_stop.Token).ConfigureAwait(false) is { } got)
			{
				try
				{
					Dispatch(got.From, got.Data);
				}
				catch (Exception)
				{
					// nothing a stranger sends, and nothing a handler does, may end the loop
				}
			}
		}
		catch (Exception)
		{
			// the port is closed
		}
	}

	private void Dispatch(IPEndPoint from, byte[] data)
	{
		if (data.Length > MaxDatagram)
		{
			return;
		}

		if (StunCodec.LooksLikeStun(data))
		{
			if (StunCodec.TransactionIdOf(data) is { } id)
			{
				(IPEndPoint Server, byte[] Id, TaskCompletionSource<IPEndPoint?> Answer) waiting;
				lock (_lock)
				{
					if (!_waiting.TryGetValue(Convert.ToHexString(id), out waiting) || !waiting.Server.Equals(from))
					{
						return; // not asked, or from someone other than the server asked: ignored
					}
				}

				if (StunCodec.ParseBindingSuccess(data, waiting.Id) is { } mapped)
				{
					waiting.Answer.TrySetResult(mapped);
				}
			}

			return;
		}

		Datagram?.Invoke(from, data);
	}

	/// <summary>
	/// Asks one STUN server for this port's public address. Repeats the question with a growing wait (250 ms, doubling, at most 7 sends) until
	/// <paramref name="within"/> is up. Null when no good answer came, or more than <see cref="MaxOutstanding"/> questions already wait on that server.
	/// </summary>
	public async Task<IPEndPoint?> AskAsync(IPEndPoint server, TimeSpan within, CancellationToken cancel)
	{
		var id = StunCodec.NewTransactionId();
		var key = Convert.ToHexString(id);
		var answer = new TaskCompletionSource<IPEndPoint?>(TaskCreationOptions.RunContinuationsAsynchronously);
		lock (_lock)
		{
			if (_waiting.Values.Count(w => w.Server.Equals(server)) >= MaxOutstanding)
			{
				return null;
			}

			_waiting[key] = (server, id, answer);
		}

		try
		{
			var request = StunCodec.BuildBindingRequest(id);
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
			limit.CancelAfter(within);
			var wait = TimeSpan.FromMilliseconds(250);
			for (var sent = 0; sent < 7 && !limit.IsCancellationRequested; sent++)
			{
				_port.Send(server, request);
				var done = await Task.WhenAny(answer.Task, Task.Delay(wait, limit.Token)).ConfigureAwait(false);
				if (done == answer.Task)
				{
					return await answer.Task.ConfigureAwait(false);
				}

				wait = TimeSpan.FromMilliseconds(Math.Min(wait.TotalMilliseconds * 2, 1600));
			}

			return null;
		}
		catch (OperationCanceledException)
		{
			return null;
		}
		finally
		{
			lock (_lock)
			{
				_waiting.Remove(key);
			}
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
		lock (_lock)
		{
			foreach (var w in _waiting.Values)
			{
				w.Answer.TrySetResult(null);
			}
		}

		_port.Dispose();
	}
}
