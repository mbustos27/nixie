using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

// Nixie 1.20 (hole punching): the datagram cipher, and two peers punching through made-up NATs, with hostile packets on the wire
[Collection(TimedAloneCollection.Name)] // two peers find each other within real tries of tenths of a second: not beside the other classes
public sealed class PunchTests
{
	private static readonly byte[] Secret = Enumerable.Range(10, 16).Select(i => (byte)i).ToArray();
	private static readonly byte[] Nonce = Enumerable.Range(40, 16).Select(i => (byte)i).ToArray();
	private static readonly IPEndPoint Attacker = IPEndPoint.Parse("198.51.100.99:7777");

	private static PunchTiming Quick(int attempts = 2, int windowMs = 800) => new()
	{
		ProbeEvery = TimeSpan.FromMilliseconds(20),
		Window = TimeSpan.FromMilliseconds(windowMs),
		Attempts = attempts,
		Pause = TimeSpan.FromMilliseconds(30),
		KeepAlive = TimeSpan.FromMilliseconds(100),
		Idle = TimeSpan.FromMilliseconds(700),
	};

	// ---- the cipher ----

	[Fact]
	public void TheCipher_RoundTrips_BothWays_AndHidesTheText()
	{
		using var host = PunchCipher.For(true, Secret, Nonce);
		using var guest = PunchCipher.For(false, Secret, Nonce);
		var text = Encoding.UTF8.GetBytes("{\"t\":\"state\",\"pos\":123}");
		var frame = host.Seal(FrameType.Data, text);
		Assert.DoesNotContain("state", Encoding.UTF8.GetString(frame));
		Assert.True(guest.TryOpen(frame, out var type, out var payload));
		Assert.Equal(FrameType.Data, type);
		Assert.Equal(text, payload);
		Assert.True(host.TryOpen(guest.Seal(FrameType.Ack, [1, 2, 3]), out type, out payload));
		Assert.Equal(FrameType.Ack, type);
	}

	[Fact]
	public void AFrame_ForTheOtherDirection_OrOfAnotherSession_DoesNotOpen()
	{
		using var host = PunchCipher.For(true, Secret, Nonce);
		using var host2 = PunchCipher.For(true, Secret, Nonce);
		using var other = PunchCipher.For(false, Secret, RandomNumberGenerator.GetBytes(16));
		using var wrong = PunchCipher.For(false, RandomNumberGenerator.GetBytes(16), Nonce);
		var frame = host.Seal(FrameType.Probe, new byte[16]);
		Assert.False(host2.TryOpen(frame, out _, out _)); // the host's own direction is not one the host reads
		Assert.False(other.TryOpen(frame, out _, out _));
		Assert.False(wrong.TryOpen(frame, out _, out _));
	}

	[Fact]
	public void EveryByteOfAFrame_IsProtected()
	{
		using var host = PunchCipher.For(true, Secret, Nonce);
		var frame = host.Seal(FrameType.Data, Encoding.UTF8.GetBytes("hello hello"));
		for (var i = 0; i < frame.Length; i++)
		{
			using var guest = PunchCipher.For(false, Secret, Nonce);
			var copy = frame.ToArray();
			copy[i] ^= 0x01;
			Assert.False(guest.TryOpen(copy, out _, out _), $"byte {i} was changed and the frame still opened");
		}
	}

	[Fact]
	public void ACopy_IsRefused_AndAReorderedFrame_IsNot_AndAVeryOldOne_Is()
	{
		using var host = PunchCipher.For(true, Secret, Nonce);
		using var guest = PunchCipher.For(false, Secret, Nonce);
		var frames = Enumerable.Range(0, 100).Select(_ => host.Seal(FrameType.Keep, [])).ToList();
		Assert.True(guest.TryOpen(frames[5], out _, out _));
		Assert.False(guest.TryOpen(frames[5], out _, out _)); // a copy
		Assert.True(guest.TryOpen(frames[2], out _, out _)); // late, but not seen: fine
		Assert.True(guest.TryOpen(frames[90], out _, out _));
		Assert.False(guest.TryOpen(frames[3], out _, out _)); // 87 behind the newest: past the window
		Assert.True(guest.TryOpen(frames[40], out _, out _)); // 50 behind: still inside the window
		Assert.False(guest.TryOpen(frames[40], out _, out _));
	}

	[Fact]
	public void ACounter_NeverRepeats_AndIsNeverZero()
	{
		using var host = PunchCipher.For(true, Secret, Nonce);
		var counters = Enumerable.Range(0, 500).Select(_ => BitConverter.ToInt64(host.Seal(FrameType.Keep, []).AsSpan(2, 8).ToArray().Reverse().ToArray())).ToList();
		Assert.Equal(500, counters.Distinct().Count());
		Assert.All(counters, c => Assert.True(c > 0));
	}

	[Fact]
	public void SizesAndVersionsOutsideTheRules_AreRefusedWithoutThrowing()
	{
		using var guest = PunchCipher.For(false, Secret, Nonce);
		using var host = PunchCipher.For(true, Secret, Nonce);
		Assert.Throws<ArgumentException>(() => host.Seal(FrameType.Data, new byte[700]));
		foreach (var size in new[] { 0, 1, 9, 10, 25, 601, 5000 })
		{
			Assert.False(guest.TryOpen(new byte[size], out _, out _));
		}

		var frame = host.Seal(FrameType.Keep, []);
		frame[0] = 2; // another version
		Assert.False(guest.TryOpen(frame, out _, out _));
		frame = host.Seal(FrameType.Keep, []);
		frame[1] = 9; // not a type
		Assert.False(guest.TryOpen(frame, out _, out _));
		var random = new byte[200];
		for (var i = 0; i < 300; i++)
		{
			RandomNumberGenerator.Fill(random);
			Assert.False(guest.TryOpen(random, out _, out _));
		}
	}

	// ---- two peers through made-up NATs ----

	private sealed record Peer(PunchSocket Socket, FakePort Port, IPEndPoint Mapped);

	private static async Task<Peer> PeerAsync(FakeNat nat)
	{
		var port = nat.Open();
		var socket = new PunchSocket(port);
		var mapped = await socket.AskAsync(IPEndPoint.Parse("198.51.100.1:3478"), TimeSpan.FromSeconds(3), CancellationToken.None);
		return new Peer(socket, port, mapped!);
	}

	private static async Task<(FakeInternet Net, Peer A, Peer B, Puncher Host, Puncher Guest)> PairAsync(NatMode a, NatMode b, PunchTiming? host = null, PunchTiming? guest = null)
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		net.Stun("198.51.100.2");
		var pa = await PeerAsync(net.Nat("203.0.113.10", a));
		var pb = await PeerAsync(net.Nat("203.0.113.20", b));
		var h = new Puncher(pa.Socket, true, Secret, Nonce, [pb.Mapped], host ?? Quick());
		var g = new Puncher(pb.Socket, false, Secret, Nonce, [pa.Mapped], guest ?? Quick());
		return (net, pa, pb, h, g);
	}

	[Theory]
	[InlineData(NatMode.PortRestricted, NatMode.PortRestricted)]
	[InlineData(NatMode.FullCone, NatMode.PortRestricted)]
	[InlineData(NatMode.PortRestricted, NatMode.FullCone)]
	[InlineData(NatMode.FullCone, NatMode.FullCone)]
	[InlineData(NatMode.Symmetric, NatMode.FullCone)] // the cone side learns the real source from the first probe and answers it
	[InlineData(NatMode.FullCone, NatMode.Symmetric)]
	public async Task TwoPeers_BehindTheseNats_FindEachOther_AndTalk(NatMode a, NatMode b)
	{
		var (net, pa, pb, host, guest) = await PairAsync(a, b);
		using var _h = host;
		using var _g = guest;
		var heard = new TaskCompletionSource<string>();
		guest.Message += m => heard.TrySetResult(Encoding.UTF8.GetString(m));
		var ran = await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		Assert.All(ran, r => Assert.True(r));
		Assert.True(host.IsConnected && guest.IsConnected);
		Assert.True(host.Send("{\"t\":\"state\"}"u8));
		Assert.Equal("{\"t\":\"state\"}", await heard.Task.WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.NotNull(host.Path);
		// what crossed the wire between them never shows the text
		Assert.DoesNotContain(net.Snapshot().Where(w => w.From.Address.Equals(pa.Mapped.Address) || w.From.Address.Equals(pb.Mapped.Address)), w => Encoding.Latin1.GetString(w.Data).Contains("state"));
	}

	[Fact]
	public async Task TwoSymmetricNats_DoNotConnect_AndTheTriesStopAtThree()
	{
		var (net, _, _, host, guest) = await PairAsync(NatMode.Symmetric, NatMode.Symmetric, Quick(3, 200), Quick(3, 200));
		using var _h = host;
		using var _g = guest;
		var ran = await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		Assert.All(ran, r => Assert.False(r));
		Assert.Equal(3, host.Attempt);
		Assert.Equal(3, host.Attempts);
		Assert.False(host.IsConnected);
		Assert.True(net.Snapshot().Count > 6);
	}

	[Fact]
	public async Task AFriendWhoStartsLate_StillConnects_BecauseTheGuestKeepsTrying()
	{
		var (_, _, _, host, guest) = await PairAsync(NatMode.PortRestricted, NatMode.PortRestricted, Quick(1, 600), Quick(1, 4000));
		using var _h = host;
		using var _g = guest;
		var g = guest.ConnectAsync(CancellationToken.None);
		await Task.Delay(1500); // the host is still pasting the answer
		Assert.False(guest.IsConnected);
		var h = host.ConnectAsync(CancellationToken.None);
		Assert.True(await h);
		Assert.True(await g);
	}

	[Fact]
	public async Task AtMostEightAddressesAreProbed()
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		var me = await PeerAsync(net.Nat("203.0.113.10", NatMode.FullCone));
		var many = Enumerable.Range(1, 12).Select(i => new IPEndPoint(IPAddress.Parse($"192.0.2.{i}"), 5000)).ToList();
		using var puncher = new Puncher(me.Socket, true, Secret, Nonce, many, Quick(1, 150));
		await puncher.ConnectAsync(CancellationToken.None);
		var targets = net.Snapshot().Where(w => w.From.Address.Equals(me.Mapped.Address) && w.To.Address.ToString().StartsWith("192.0.2.")).Select(w => w.To).Distinct().Count();
		Assert.Equal(CandidateRules.Max, targets);
	}

	[Fact]
	public async Task EveryProbeAndItsAck_AreTheSameSize_SoNothingIsAmplified()
	{
		var (net, pa, pb, host, guest) = await PairAsync(NatMode.FullCone, NatMode.FullCone);
		using var _h = host;
		using var _g = guest;
		await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		var wire = net.Snapshot().Where(w => w.Data.Length is >= 26 and <= 80 && !StunCodec.LooksLikeStun(w.Data)).ToList();
		Assert.NotEmpty(wire);
		Assert.All(wire, w => Assert.True(w.Data.Length <= 42, "no datagram is larger than a probe until real messages flow"));
		Assert.True(pa.Mapped.Port > 0 && pb.Mapped.Port > 0);
	}

	[Fact]
	public async Task TwoRealSockets_OnLoopback_PunchAndTalk_AndTellEachOtherGoodbye()
	{
		var a = new PunchSocket(new RealUdpPort(IPAddress.Loopback));
		var b = new PunchSocket(new RealUdpPort(IPAddress.Loopback));
		var ea = new IPEndPoint(IPAddress.Loopback, a.LocalPort);
		var eb = new IPEndPoint(IPAddress.Loopback, b.LocalPort);
		using var host = new Puncher(a, true, Secret, Nonce, [eb], Quick(1, 3000));
		using var guest = new Puncher(b, false, Secret, Nonce, [ea], Quick(1, 3000));
		var heard = new TaskCompletionSource<string>();
		var left = new TaskCompletionSource<string>();
		guest.Message += m => heard.TrySetResult(Encoding.UTF8.GetString(m));
		guest.Closed += why => left.TrySetResult(why);
		var ran = await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		Assert.All(ran, r => Assert.True(r));
		Assert.Equal(eb, host.Path);
		Assert.Equal(ea, guest.Path);
		Assert.True(host.Send("over real UDP"u8));
		Assert.Equal("over real UDP", await heard.Task.WaitAsync(TimeSpan.FromSeconds(3)));
		host.Dispose();
		Assert.Contains("left", await left.Task.WaitAsync(TimeSpan.FromSeconds(3)));
	}

	// ---- hostile packets ----

	[Fact]
	public async Task Junk_GetsNoReply_AndDoesNotStopTheRealFriend()
	{
		var (net, pa, _, host, guest) = await PairAsync(NatMode.FullCone, NatMode.PortRestricted);
		using var _h = host;
		using var _g = guest;
		var random = new byte[300];
		var junk = new List<byte[]> { Array.Empty<byte>(), new byte[] { 0 }, new byte[9], new byte[26], new byte[601], new byte[5000], StunCodec.BuildBindingRequest(Nonce), StunKit.Success(Nonce[..12], IPEndPoint.Parse("1.2.3.4:5")) };
		for (var i = 0; i < 100; i++)
		{
			RandomNumberGenerator.Fill(random);
			junk.Add(random.ToArray());
			junk.Add(random[..(26 + i)].ToArray());
		}

		foreach (var j in junk)
		{
			net.Send(Attacker, pa.Mapped, j);
		}

		var ran = await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		Assert.All(ran, r => Assert.True(r));
		Assert.Empty(net.SentTo(Attacker.Address)); // not one byte went back to the sender of junk
		Assert.NotEqual(Attacker, guest.Path);
	}

	[Fact]
	public async Task AProbeWithTheRightKey_IsAnsweredWithAnAckOfTheSameSize_AMessageWithTheWrongKey_IsNot()
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		var me = await PeerAsync(net.Nat("203.0.113.10", NatMode.FullCone));
		using var puncher = new Puncher(me.Socket, true, Secret, Nonce, [Attacker], Quick(1, 5000));
		using var friend = PunchCipher.For(false, Secret, Nonce);
		using var stranger = PunchCipher.For(false, RandomNumberGenerator.GetBytes(16), Nonce);
		var probeNonce = RandomNumberGenerator.GetBytes(16);
		var probe = friend.Seal(FrameType.Probe, probeNonce);
		var friendEp = IPEndPoint.Parse("198.51.100.50:6000");
		var strangerEp = IPEndPoint.Parse("198.51.100.51:6000");
		net.Send(strangerEp, me.Mapped, stranger.Seal(FrameType.Probe, probeNonce));
		net.Send(friendEp, me.Mapped, probe);
		await Task.Delay(150);
		Assert.Empty(net.SentTo(strangerEp.Address));
		var ack = Assert.Single(net.Snapshot(), w => w.To.Equals(friendEp));
		Assert.Equal(probe.Length, ack.Data.Length);
		Assert.True(friend.TryOpen(ack.Data, out var type, out var payload));
		Assert.Equal(FrameType.Ack, type);
		Assert.Equal(probeNonce, payload);
		Assert.False(puncher.IsConnected); // an answer to someone else's probe fixes nothing
	}

	[Fact]
	public async Task ACopyOfAGoodProbe_FromAnotherAddress_GetsNoReply()
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		var me = await PeerAsync(net.Nat("203.0.113.10", NatMode.FullCone));
		using var puncher = new Puncher(me.Socket, true, Secret, Nonce, [Attacker], Quick(1, 5000));
		using var friend = PunchCipher.For(false, Secret, Nonce);
		var probe = friend.Seal(FrameType.Probe, RandomNumberGenerator.GetBytes(16));
		var friendEp = IPEndPoint.Parse("198.51.100.50:6000");
		var spoofed = IPEndPoint.Parse("198.51.100.77:6000"); // the victim of a reflection
		net.Send(friendEp, me.Mapped, probe);
		await Task.Delay(100);
		net.Send(spoofed, me.Mapped, probe); // captured from the wire and sent again, as if from the victim
		net.Send(spoofed, me.Mapped, probe);
		await Task.Delay(100);
		Assert.Empty(net.SentTo(spoofed.Address));
	}

	[Fact]
	public async Task AnAck_OfAProbeNobodySent_FixesNothing_AnAckOfOurOwn_Does()
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		var me = await PeerAsync(net.Nat("203.0.113.10", NatMode.FullCone));
		using var puncher = new Puncher(me.Socket, true, Secret, Nonce, [Attacker], Quick(1, 5000));
		var run = puncher.ConnectAsync(CancellationToken.None);
		using var friend = PunchCipher.For(false, Secret, Nonce);
		var friendEp = IPEndPoint.Parse("198.51.100.50:6000");
		net.Send(friendEp, me.Mapped, friend.Seal(FrameType.Ack, RandomNumberGenerator.GetBytes(16)));
		await Task.Delay(150);
		Assert.False(puncher.IsConnected);
		// one of the probes we really sent, as it left: open it, and send its nonce back as the friend would
		var ours = net.Snapshot().First(w => w.To.Equals(Attacker) && w.Data.Length == 42).Data;
		using var reader = PunchCipher.For(false, Secret, Nonce);
		Assert.True(reader.TryOpen(ours, out _, out var probeNonce));
		net.Send(friendEp, me.Mapped, friend.Seal(FrameType.Ack, probeNonce));
		Assert.True(await run.WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.Equal(friendEp, puncher.Path);
	}

	[Fact]
	public async Task OnceFound_AStrangerIsNotListenedTo_AndTheFriendFromAnotherAddressIs()
	{
		// (1.20 review M1: this used to say "only that address"; a frame that opens with the session key is the friend wherever it comes from)
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		var me = await PeerAsync(net.Nat("203.0.113.10", NatMode.FullCone));
		using var puncher = new Puncher(me.Socket, true, Secret, Nonce, [Attacker], Quick(1, 5000));
		var heard = new List<string>();
		puncher.Message += m => heard.Add(Encoding.UTF8.GetString(m));
		using var friend = PunchCipher.For(false, Secret, Nonce);
		var friendEp = IPEndPoint.Parse("198.51.100.50:6000");
		var otherEp = IPEndPoint.Parse("198.51.100.51:6000");
		net.Send(friendEp, me.Mapped, friend.Seal(FrameType.Keep, []));
		// 1.23.6: each frame waited for until it is taken (it was looked for 100 ms after it was sent)
		await TestWaits.Until(() => Equals(puncher.Path, friendEp), "the friend's first frame");
		Assert.Equal(friendEp, puncher.Path);
		net.Send(otherEp, me.Mapped, RandomNumberGenerator.GetBytes(60)); // not made with the key: dropped, never answered
		net.Send(friendEp, me.Mapped, friend.Seal(FrameType.Data, "from the friend"u8));
		await TestWaits.Until(() => heard.Count == 1, "the friend's message");
		Assert.Equal(["from the friend"], heard);
		Assert.Equal(friendEp, puncher.Path);
		Assert.Empty(net.SentTo(otherEp.Address));
		net.Send(otherEp, me.Mapped, friend.Seal(FrameType.Data, "from the other"u8)); // made with the key: the friend, from a new address
		await TestWaits.Until(() => heard.Count == 2 && Equals(puncher.Path, otherEp), "the message from the new address");
		Assert.Equal(["from the friend", "from the other"], heard);
		Assert.Equal(otherEp, puncher.Path);
	}

	[Fact]
	public async Task ReadingIsLimited_PerSource_AndInAll()
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		var me = await PeerAsync(net.Nat("203.0.113.10", NatMode.FullCone));
		var timing = Quick(1, 5000) with { PerSource = 10, InAll = 50 };
		using var puncher = new Puncher(me.Socket, true, Secret, Nonce, [Attacker], timing);
		using var friend = PunchCipher.For(false, Secret, Nonce);
		var friendEp = IPEndPoint.Parse("198.51.100.50:6000");
		for (var i = 0; i < 300; i++)
		{
			net.Send(friendEp, me.Mapped, friend.Seal(FrameType.Probe, RandomNumberGenerator.GetBytes(16)));
		}

		await Task.Delay(200);
		var acks = net.Snapshot().Count(w => w.To.Equals(friendEp));
		Assert.InRange(acks, 1, 20); // ten a second from one source (two seconds if the clock ticked over)
		var before = net.Snapshot().Count;
		for (var i = 0; i < 400; i++)
		{
			net.Send(IPEndPoint.Parse($"198.51.{100 + i % 50}.{i % 200 + 1}:{6000 + i}"), me.Mapped, friend.Seal(FrameType.Probe, RandomNumberGenerator.GetBytes(16)));
		}

		await Task.Delay(200);
		Assert.InRange(net.Snapshot().Skip(before).Count(w => w.From.Equals(me.Mapped) && w.Data.Length == 42 && !w.To.Equals(friendEp)), 0, 100); // 50 a second in all (two seconds if the clock ticked over)
	}

	// ---- keeping and ending the link ----

	[Fact]
	public async Task AQuietLink_StaysUp_OnKeepalives_AndEndsWhenTheCableIsPulled()
	{
		var (net, _, _, host, guest) = await PairAsync(NatMode.PortRestricted, NatMode.PortRestricted);
		using var _h = host;
		using var _g = guest;
		var closed = new TaskCompletionSource<string>();
		guest.Closed += why => closed.TrySetResult(why);
		await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		await Task.Delay(1800); // well over the idle time (700 ms), with nothing but keepalives
		Assert.False(closed.Task.IsCompleted);
		net.Cut = true;
		Assert.Contains("quiet", await closed.Task.WaitAsync(TimeSpan.FromSeconds(4)));
	}

	[Fact]
	public async Task WhenOneSideLeaves_TheOtherIsToldAtOnce_AndThePortIsReleased()
	{
		var (net, _, _, host, guest) = await PairAsync(NatMode.PortRestricted, NatMode.PortRestricted);
		var closed = new TaskCompletionSource<string>();
		guest.Closed += why => closed.TrySetResult(why);
		await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		host.Dispose();
		Assert.Contains("left", await closed.Task.WaitAsync(TimeSpan.FromSeconds(2)));
		Assert.Equal(1, net.OpenPorts);
		guest.Dispose();
		Assert.Equal(0, net.OpenPorts);
		Assert.False(host.Send("x"u8)); // nothing is sent once it is over
	}

	[Fact]
	public async Task ACancelledTry_StopsAtOnce_AndSendsNothingMore()
	{
		var (net, _, _, host, guest) = await PairAsync(NatMode.Symmetric, NatMode.Symmetric, Quick(3, 5000), Quick(3, 5000));
		using var _h = host;
		using var _g = guest;
		using var cts = new CancellationTokenSource();
		var run = host.ConnectAsync(cts.Token);
		await Task.Delay(100);
		cts.Cancel();
		Assert.False(await run.WaitAsync(TimeSpan.FromSeconds(2)));
		var count = net.Snapshot().Count;
		await Task.Delay(150);
		Assert.Equal(count, net.Snapshot().Count);
	}

	[Fact]
	public async Task AMessageLargerThanADatagram_IsNotSent()
	{
		var (_, _, _, host, guest) = await PairAsync(NatMode.FullCone, NatMode.FullCone);
		using var _h = host;
		using var _g = guest;
		await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		Assert.False(host.Send(new byte[700]));
		Assert.True(host.Send(new byte[500]));
	}
}
