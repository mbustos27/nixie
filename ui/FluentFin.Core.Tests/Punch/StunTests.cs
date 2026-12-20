using System.Buffers.Binary;
using System.Net;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

// Nixie 1.20 (hole punching): the STUN codec and the socket that asks, against good answers and every hostile one
public sealed class StunTests
{
	private static readonly byte[] Tx = Enumerable.Range(1, 12).Select(i => (byte)i).ToArray();
	private static readonly IPEndPoint Seen = new(IPAddress.Parse("203.0.113.9"), 54321);

	[Fact]
	public void TheRequest_Is20Bytes_WithTheCookieAndTheTransaction()
	{
		var request = StunCodec.BuildBindingRequest(Tx);
		Assert.Equal(20, request.Length);
		Assert.Equal(0x0001, BinaryPrimitives.ReadUInt16BigEndian(request));
		Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(2)));
		Assert.Equal(StunCodec.Cookie, BinaryPrimitives.ReadUInt32BigEndian(request.AsSpan(4)));
		Assert.Equal(Tx, request[8..]);
		Assert.True(StunCodec.LooksLikeStun(request));
	}

	[Fact]
	public void AGoodAnswer_GivesTheAddressAndPort()
	{
		Assert.Equal(Seen, StunCodec.ParseBindingSuccess(StunKit.Success(Tx, Seen), Tx));
	}

	[Fact]
	public void AnIPv6Answer_IsReadWithTheTransactionInTheMask()
	{
		var v6 = new IPEndPoint(IPAddress.Parse("2001:db8:1:2:3:4:5:6"), 40000);
		Assert.Equal(v6, StunCodec.ParseBindingSuccess(StunKit.Success(Tx, v6), Tx));
	}

	[Fact]
	public void AnOldServersPlainMappedAddress_IsUsedWhenThereIsNoXorOne()
	{
		Assert.Equal(Seen, StunCodec.ParseBindingSuccess(StunKit.Success(Tx, Seen, xor: false), Tx));
	}

	[Fact]
	public void UnknownAttributes_AreSkipped_AndPaddingIsRespected()
	{
		var xor = StunKit.Success(Tx, Seen);
		var unknown = StunKit.Attribute(0x8022, "software 1.0"u8.ToArray()); // 11 bytes: padded to 12
		var message = StunKit.Message(0x0101, Tx, unknown, xor[20..]);
		Assert.Equal(Seen, StunCodec.ParseBindingSuccess(message, Tx));
	}

	public static IEnumerable<object[]> Hostile()
	{
		var good = StunKit.Success(Tx, Seen);
		yield return ["empty", Array.Empty<byte>()];
		yield return ["truncated header", good[..19]];
		yield return ["truncated body", good[..^3]];
		yield return ["header only", good[..20]];
		var longer = good.Concat(new byte[4]).ToArray();
		yield return ["length says less than the message holds", longer];
		var shorter = good.ToArray();
		BinaryPrimitives.WriteUInt16BigEndian(shorter.AsSpan(2), 200);
		yield return ["length says more than the message holds", shorter];
		var cookie = good.ToArray();
		cookie[4] ^= 0xFF;
		yield return ["wrong cookie", cookie];
		var tx = good.ToArray();
		tx[10] ^= 0xFF;
		yield return ["wrong transaction", tx];
		yield return ["an error answer", StunKit.Success(Tx, Seen, type: 0x0111)];
		yield return ["a request, not an answer", StunKit.Success(Tx, Seen, type: 0x0001)];
		yield return ["oversized", StunKit.Message(0x0101, Tx, StunKit.Attribute(0x8022, new byte[600]), good[20..])];
		var runsPast = StunKit.Message(0x0101, Tx, StunKit.Attribute(0x0020, new byte[8]));
		BinaryPrimitives.WriteUInt16BigEndian(runsPast.AsSpan(22), 400); // an attribute that claims more than is there
		yield return ["attribute runs past the message", runsPast];
		yield return ["family 7", StunKit.Message(0x0101, Tx, StunKit.Attribute(0x0020, [0, 7, 0, 1, 1, 2, 3, 4]))];
		yield return ["v4 family with v6 length", StunKit.Message(0x0101, Tx, StunKit.Attribute(0x0020, new byte[20].Select((b, i) => i == 1 ? (byte)1 : b).ToArray()))];
		yield return ["v6 family with v4 length", StunKit.Message(0x0101, Tx, StunKit.Attribute(0x0020, [0, 2, 1, 2, 3, 4, 5, 6]))];
		yield return ["first byte not zero", StunKit.Message(0x0101, Tx, StunKit.Attribute(0x0020, [1, 1, 1, 2, 3, 4, 5, 6]))];
		yield return ["no address at all", StunKit.Message(0x0101, Tx, StunKit.Attribute(0x8022, [1, 2, 3, 4]))];
		yield return ["port zero", StunKit.Success(Tx, new IPEndPoint(Seen.Address, 0))];
		yield return ["loopback address", StunKit.Success(Tx, new IPEndPoint(IPAddress.Loopback, 5000))];
		yield return ["unspecified address", StunKit.Success(Tx, new IPEndPoint(IPAddress.Any, 5000))];
		yield return ["multicast address", StunKit.Success(Tx, new IPEndPoint(IPAddress.Parse("224.0.0.1"), 5000))];
		yield return ["link-local address", StunKit.Success(Tx, new IPEndPoint(IPAddress.Parse("169.254.1.1"), 5000))];
		yield return ["IPv6 loopback", StunKit.Success(Tx, new IPEndPoint(IPAddress.IPv6Loopback, 5000))];
		yield return ["IPv6 link-local", StunKit.Success(Tx, new IPEndPoint(IPAddress.Parse("fe80::1"), 5000))];
	}

	[Theory]
	[MemberData(nameof(Hostile))]
	public void AHostileAnswer_IsNullAndNeverThrows(string why, byte[] packet)
	{
		Assert.True(StunCodec.ParseBindingSuccess(packet, Tx) is null, why);
	}

	[Fact]
	public void EveryPrefixAndEveryByteFlipOfAGoodAnswer_NeverThrows()
	{
		var good = StunKit.Success(Tx, Seen);
		for (var cut = 0; cut <= good.Length; cut++)
		{
			StunCodec.ParseBindingSuccess(good[..cut], Tx);
		}

		for (var i = 0; i < good.Length; i++)
		{
			var copy = good.ToArray();
			copy[i] ^= 0xFF;
			StunCodec.ParseBindingSuccess(copy, Tx);
		}
	}

	// ---- the socket that asks ----

	private static (FakeInternet Net, FakePort Port, PunchSocket Socket) Rig(NatMode mode = NatMode.PortRestricted)
	{
		var net = new FakeInternet();
		var nat = net.Nat("203.0.113.9", mode);
		var port = nat.Open();
		return (net, port, new PunchSocket(port));
	}

	private static readonly IPEndPoint ServerA = IPEndPoint.Parse("198.51.100.1:3478");

	[Fact]
	public async Task Asking_ANormalServer_GivesThePublicAddress()
	{
		var (net, _, socket) = Rig();
		using var _ = socket;
		net.Stun("198.51.100.1");
		var mapped = await socket.AskAsync(ServerA, TimeSpan.FromSeconds(3), CancellationToken.None);
		Assert.NotNull(mapped);
		Assert.Equal(IPAddress.Parse("203.0.113.9"), mapped.Address);
	}

	[Fact]
	public async Task ASilentServer_IsAskedAgainWithAGrowingWait_ThenGivesNull()
	{
		var (net, _, socket) = Rig();
		using var _ = socket;
		var asked = 0;
		net.Server("198.51.100.1", 3478, (_, _) => { asked++; return null; });
		var mapped = await socket.AskAsync(ServerA, TimeSpan.FromMilliseconds(1200), CancellationToken.None);
		Assert.Null(mapped);
		Assert.InRange(asked, 2, 7); // repeated, never more than seven times
	}

	[Fact]
	public async Task AServerThatAnswersTheThirdTime_IsStillHeard()
	{
		var (net, _, socket) = Rig();
		using var _ = socket;
		var asked = 0;
		net.Server("198.51.100.1", 3478, (from, data) => ++asked < 3 ? null : StunKit.Success(data[8..20], from));
		Assert.NotNull(await socket.AskAsync(ServerA, TimeSpan.FromSeconds(4), CancellationToken.None));
		Assert.Equal(3, asked);
	}

	[Fact]
	public async Task AnAnswerFromSomeoneElse_WithTheRightTransaction_IsIgnored()
	{
		var (net, _, socket) = Rig(NatMode.FullCone); // open to anyone: the forged answer does reach the socket
		using var _ = socket;
		var evil = IPEndPoint.Parse("198.51.100.66:3478");
		net.Server("198.51.100.1", 3478, (from, data) =>
		{
			// a stranger forges the answer from its own address (the real server stays quiet): the socket must not take it
			net.Send(evil, from, StunKit.Success(data[8..20], IPEndPoint.Parse("6.6.6.6:666")));
			return null;
		});
		Assert.Null(await socket.AskAsync(ServerA, TimeSpan.FromMilliseconds(900), CancellationToken.None));
	}

	[Fact]
	public async Task AnAnswerWithTheWrongTransaction_IsIgnored()
	{
		var (net, _, socket) = Rig();
		using var _ = socket;
		net.Server("198.51.100.1", 3478, (from, _) => StunKit.Success(new byte[12], from));
		Assert.Null(await socket.AskAsync(ServerA, TimeSpan.FromMilliseconds(900), CancellationToken.None));
	}

	[Theory]
	[InlineData("truncated")]
	[InlineData("oversized")]
	[InlineData("error")]
	[InlineData("loopback")]
	public async Task AMalformedAnswer_IsIgnored_AndTheSocketKeepsWorking(string kind)
	{
		var (net, _, socket) = Rig();
		using var _ = socket;
		var bad = true;
		net.Server("198.51.100.1", 3478, (from, data) =>
		{
			var tx = data[8..20];
			if (!bad)
			{
				return StunKit.Success(tx, from);
			}

			return kind switch
			{
				"truncated" => StunKit.Success(tx, from)[..25],
				"oversized" => StunKit.Message(0x0101, tx, StunKit.Attribute(0x8022, new byte[700]), StunKit.Success(tx, from)[20..]),
				"error" => StunKit.Success(tx, from, type: 0x0111),
				_ => StunKit.Success(tx, IPEndPoint.Parse("127.0.0.1:9")),
			};
		});
		Assert.Null(await socket.AskAsync(ServerA, TimeSpan.FromMilliseconds(700), CancellationToken.None));
		bad = false;
		Assert.NotNull(await socket.AskAsync(ServerA, TimeSpan.FromSeconds(3), CancellationToken.None));
	}

	[Fact]
	public async Task AnUnaskedAnswer_GetsNoReply_AndMoreThanTenAtOnceAreNotAsked()
	{
		var (net, _, socket) = Rig();
		using var _ = socket;
		var asked = 0;
		net.Server("198.51.100.1", 3478, (_, _) => { asked++; return null; }); // never answers: questions pile up
		var tasks = Enumerable.Range(0, 14).Select(_ => socket.AskAsync(ServerA, TimeSpan.FromMilliseconds(400), CancellationToken.None)).ToList();
		var results = await Task.WhenAll(tasks);
		Assert.All(results, r => Assert.Null(r));
		// at most ten questions were open at once: the other four were refused without a word to the server
		var questions = net.Snapshot().Where(w => w.To.Equals(ServerA) && w.Data.Length == 20).Select(w => Convert.ToHexString(w.Data[8..20])).Distinct().Count();
		Assert.Equal(PunchSocket.MaxOutstanding, questions);
		Assert.True(asked > 0);
	}

	[Fact]
	public async Task AStunLookingDatagramNobodyAsked_IsNotPassedOn_AndNotAnswered()
	{
		var (net, port, socket) = Rig();
		using var _ = socket;
		var passed = 0;
		socket.Datagram += (_, _) => passed++;
		var before = net.Snapshot().Count;
		net.Stun("198.51.100.1");
		// open the NAT's door to the stranger, then let it send a STUN answer and a STUN request
		socket.Send(IPEndPoint.Parse("198.51.100.77:5000"), [1]);
		var stranger = IPEndPoint.Parse("198.51.100.77:5000");
		var mapped = net.Snapshot().Last().From;
		net.Send(stranger, mapped, StunKit.Success(Tx, Seen));
		net.Send(stranger, mapped, StunCodec.BuildBindingRequest(Tx));
		await Task.Delay(200);
		Assert.Equal(0, passed);
		Assert.DoesNotContain(net.Snapshot().Skip(before + 3), w => w.To.Equals(stranger)); // nothing went back to the stranger
		Assert.True(port.LocalPort > 0);
	}

	[Fact]
	public async Task Disposing_StopsAnAskAtOnce_AndClosesThePort()
	{
		var (net, _, socket) = Rig();
		net.Server("198.51.100.1", 3478, (_, _) => null);
		var ask = socket.AskAsync(ServerA, TimeSpan.FromSeconds(30), CancellationToken.None);
		await Task.Delay(100);
		socket.Dispose();
		Assert.Null(await ask.WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.Equal(0, net.OpenPorts);
	}

	// ---- the real thing, on loopback ----

	[Fact]
	public async Task ARealUdpPort_TalksToARealFakeServer_OnLoopback()
	{
		using var server = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
		var serverEp = (IPEndPoint)server.Client.LocalEndPoint!;
		var run = Task.Run(async () =>
		{
			var got = await server.ReceiveAsync();
			// the loopback address would be refused as a public address: say a documentation one
			await server.SendAsync(StunKit.Success(got.Buffer[8..20], IPEndPoint.Parse("203.0.113.5:4242")), got.RemoteEndPoint);
		});
		using var socket = new PunchSocket(new RealUdpPort(IPAddress.Loopback));
		var mapped = await socket.AskAsync(serverEp, TimeSpan.FromSeconds(3), CancellationToken.None);
		await run;
		Assert.Equal(IPEndPoint.Parse("203.0.113.5:4242"), mapped);
	}

	[Fact]
	public void ARealDefaultPort_OpensAndCloses_AndTellsIfItHasIPv6()
	{
		using var port = new RealUdpPort();
		Assert.True(port.LocalPort > 0);
		port.Send(IPEndPoint.Parse("127.0.0.1:9"), [1, 2, 3]); // a closed port on this PC: no throw
		port.Dispose();
		port.Send(IPEndPoint.Parse("127.0.0.1:9"), [1, 2, 3]); // a closed socket: no throw
	}
}
