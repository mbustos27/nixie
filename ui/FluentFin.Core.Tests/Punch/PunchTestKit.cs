using System.Buffers.Binary;
using System.Net;
using System.Threading.Channels;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

public enum NatMode
{
	/// <summary>One public port per inside port; anyone may send to it once it exists.</summary>
	FullCone,

	/// <summary>One public port per inside port; only an address and port the inside port has sent to may answer.</summary>
	PortRestricted,

	/// <summary>A new public port for every destination; only that destination may answer (the hard one).</summary>
	Symmetric,
}

/// <summary>A made-up internet: NATs with the three behaviors, STUN servers, a wire that can be watched and cut, and a way to send anything from anywhere.</summary>
internal sealed class FakeInternet
{
	private readonly object _lock = new();
	private readonly Dictionary<IPAddress, FakeNat> _nats = [];
	private readonly Dictionary<IPEndPoint, Func<IPEndPoint, byte[], byte[]?>> _servers = [];
	private int _open;

	/// <summary>Everything that was put on the wire, in order: who, to whom, what.</summary>
	public List<(IPEndPoint From, IPEndPoint To, byte[] Data)> Wire { get; } = [];

	/// <summary>True: nothing is delivered any more (the cable is pulled).</summary>
	public volatile bool Cut;

	public int OpenPorts => Volatile.Read(ref _open);

	public FakeNat Nat(string publicIp, NatMode mode, string? v6 = null)
	{
		var nat = new FakeNat(this, IPAddress.Parse(publicIp), mode, v6 is null ? null : IPAddress.Parse(v6));
		lock (_lock)
		{
			_nats[nat.Public] = nat;
			if (nat.PublicV6 is not null)
			{
				_nats[nat.PublicV6] = nat;
			}
		}

		return nat;
	}

	/// <summary>A server at a public address: it is given what came in and who sent it, and answers with bytes (or null for silence). Its answer goes back to the sender.</summary>
	public void Server(string address, int port, Func<IPEndPoint, byte[], byte[]?> answer)
	{
		lock (_lock)
		{
			_servers[new IPEndPoint(IPAddress.Parse(address), port)] = answer;
		}
	}

	/// <summary>A STUN server that says what it sees (the normal one).</summary>
	public void Stun(string address, int port = 3478, Func<IPEndPoint, IPEndPoint>? sees = null) =>
		Server(address, port, (from, data) => StunKit.Success(data[8..20], sees?.Invoke(from) ?? from));

	public void Opened() => Interlocked.Increment(ref _open);

	public void Closed() => Interlocked.Decrement(ref _open);

	/// <summary>Anyone sends anything to anyone (an attacker's packet, a copy of an old one).</summary>
	public void Send(IPEndPoint from, IPEndPoint to, byte[] data)
	{
		lock (_lock)
		{
			Wire.Add((from, to, data.ToArray()));
		}

		if (Cut)
		{
			return;
		}

		Func<IPEndPoint, byte[], byte[]?>? server;
		FakeNat? nat;
		lock (_lock)
		{
			_servers.TryGetValue(to, out server);
			_nats.TryGetValue(to.Address, out nat);
		}

		if (server is not null)
		{
			if (server(from, data.ToArray()) is { } reply)
			{
				Send(to, from, reply);
			}
		}
		else
		{
			nat?.In(from, to, data.ToArray());
		}
	}

	/// <summary>What was sent from one address to another (any port) since the start.</summary>
	public List<byte[]> SentTo(IPAddress to)
	{
		lock (_lock)
		{
			return Wire.Where(w => w.To.Address.Equals(to)).Select(w => w.Data).ToList();
		}
	}

	public List<(IPEndPoint From, IPEndPoint To, byte[] Data)> Snapshot()
	{
		lock (_lock)
		{
			return Wire.ToList();
		}
	}
}

internal sealed class FakeNat(FakeInternet net, IPAddress publicIp, NatMode mode, IPAddress? publicV6)
{
	private sealed class Mapping(int inside, int ext, IPEndPoint? only)
	{
		public int Inside { get; } = inside;
		public int Ext { get; } = ext;
		public IPEndPoint? Only { get; } = only;
		public HashSet<IPEndPoint> Sent { get; } = [];
	}

	private readonly object _lock = new();
	private readonly List<Mapping> _maps = [];
	private readonly Dictionary<int, FakePort> _ports = [];
	private readonly Dictionary<int, HashSet<IPEndPoint>> _v6Sent = [];
	private int _nextInside = 50000;
	private int _nextExt = 41000;

	public IPAddress Public { get; } = publicIp;

	public IPAddress? PublicV6 { get; } = publicV6;

	public NatMode Mode { get; } = mode;

	public FakePort Open()
	{
		lock (_lock)
		{
			var port = new FakePort(this, net, _nextInside++);
			_ports[port.LocalPort] = port;
			net.Opened();
			return port;
		}
	}

	internal void Close(FakePort port)
	{
		lock (_lock)
		{
			if (_ports.Remove(port.LocalPort))
			{
				net.Closed();
			}
		}
	}

	internal void Out(FakePort port, IPEndPoint to, byte[] data)
	{
		IPEndPoint source;
		lock (_lock)
		{
			if (to.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
			{
				if (PublicV6 is null)
				{
					return;
				}

				if (!_v6Sent.TryGetValue(port.LocalPort, out var set))
				{
					_v6Sent[port.LocalPort] = set = [];
				}

				set.Add(to);
				source = new IPEndPoint(PublicV6, port.LocalPort);
			}
			else
			{
				var map = _maps.FirstOrDefault(m => m.Inside == port.LocalPort && (Mode != NatMode.Symmetric || m.Only!.Equals(to)));
				if (map is null)
				{
					map = new Mapping(port.LocalPort, _nextExt++, Mode == NatMode.Symmetric ? to : null);
					_maps.Add(map);
				}

				map.Sent.Add(to);
				source = new IPEndPoint(Public, map.Ext);
			}
		}

		net.Send(source, to, data);
	}

	internal void In(IPEndPoint from, IPEndPoint to, byte[] data)
	{
		FakePort? port = null;
		lock (_lock)
		{
			if (to.Address.Equals(PublicV6))
			{
				if (_v6Sent.TryGetValue(to.Port, out var set) && set.Contains(from))
				{
					_ports.TryGetValue(to.Port, out port);
				}
			}
			else
			{
				var map = _maps.FirstOrDefault(m => m.Ext == to.Port);
				var allowed = map is not null && Mode switch
				{
					NatMode.FullCone => true,
					NatMode.PortRestricted => map.Sent.Contains(from),
					_ => map.Only!.Equals(from),
				};
				if (allowed)
				{
					_ports.TryGetValue(map!.Inside, out port);
				}
			}
		}

		port?.Enqueue(from, data);
	}
}

internal sealed class FakePort : IUdpPort
{
	private readonly FakeNat _nat;
	private readonly FakeInternet _net;
	private readonly Channel<(IPEndPoint, byte[])> _queue = Channel.CreateUnbounded<(IPEndPoint, byte[])>();

	public FakePort(FakeNat nat, FakeInternet net, int port)
	{
		_nat = nat;
		_net = net;
		LocalPort = port;
	}

	public int LocalPort { get; }

	public bool HasIPv6 => _nat.PublicV6 is not null;

	public void Enqueue(IPEndPoint from, byte[] data) => _queue.Writer.TryWrite((from, data));

	public async Task<(IPEndPoint From, byte[] Data)?> ReceiveAsync(CancellationToken cancel)
	{
		try
		{
			return await _queue.Reader.ReadAsync(cancel).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
		{
			return null;
		}
	}

	public void Send(IPEndPoint to, ReadOnlySpan<byte> data) => _nat.Out(this, to, data.ToArray());

	public void Dispose()
	{
		_queue.Writer.TryComplete();
		_nat.Close(this);
	}
}

/// <summary>STUN messages, good and bad, for the fakes.</summary>
internal static class StunKit
{
	public static byte[] Success(byte[] txid, IPEndPoint mapped, bool xor = true, ushort type = 0x0101, bool v6Family = false)
	{
		var address = mapped.Address.GetAddressBytes();
		var body = new byte[4 + address.Length];
		body[1] = (byte)(mapped.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? 2 : 1);
		var port = (ushort)mapped.Port;
		var mask = new byte[16];
		BinaryPrimitives.WriteUInt32BigEndian(mask, StunCodec.Cookie);
		txid.CopyTo(mask, 4);
		if (xor)
		{
			port ^= (ushort)(StunCodec.Cookie >> 16);
			for (var i = 0; i < address.Length; i++)
			{
				address[i] ^= mask[i];
			}
		}

		BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(2), port);
		address.CopyTo(body, 4);
		return Message(type, txid, Attribute(xor ? (ushort)0x0020 : (ushort)0x0001, body));
	}

	public static byte[] Attribute(ushort type, byte[] value)
	{
		var padded = (value.Length + 3) & ~3;
		var a = new byte[4 + padded];
		BinaryPrimitives.WriteUInt16BigEndian(a, type);
		BinaryPrimitives.WriteUInt16BigEndian(a.AsSpan(2), (ushort)value.Length);
		value.CopyTo(a, 4);
		return a;
	}

	public static byte[] Message(ushort type, byte[] txid, params byte[][] attributes)
	{
		var body = attributes.SelectMany(a => a).ToArray();
		var m = new byte[20 + body.Length];
		BinaryPrimitives.WriteUInt16BigEndian(m, type);
		BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(2), (ushort)body.Length);
		BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(4), StunCodec.Cookie);
		txid.CopyTo(m, 8);
		body.CopyTo(m, 20);
		return m;
	}
}
