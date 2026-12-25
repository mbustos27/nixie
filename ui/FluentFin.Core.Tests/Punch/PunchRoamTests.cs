using System.Net;
using System.Security.Cryptography;
using System.Threading.Channels;
using FluentFin.Core.Social.Punch;

namespace FluentFin.Core.Tests.Punch;

/// <summary>
/// Nixie 1.20 review fixes: two usable paths (IPv4 and IPv6, public and a VPN) with the first probe lost, a flood of junk before the path is found, the
/// friend's guest side that keeps trying until the invite runs out, and a goodbye that is heard from whichever address it came.
/// </summary>
[Collection(TimedAloneCollection.Name)] // real tries of tenths of a second, as PunchTests
public sealed class PunchRoamTests
{
	private static readonly byte[] Secret = Enumerable.Range(10, 16).Select(i => (byte)i).ToArray();
	private static readonly byte[] Nonce = Enumerable.Range(40, 16).Select(i => (byte)i).ToArray();

	private static readonly IPEndPoint H1 = IPEndPoint.Parse("198.51.100.2:41000");
	private static readonly IPEndPoint H2 = IPEndPoint.Parse("198.51.100.3:41001");
	private static readonly IPEndPoint G1 = IPEndPoint.Parse("203.0.113.1:40000");
	private static readonly IPEndPoint G2 = IPEndPoint.Parse("203.0.113.2:40001");

	/// <summary>
	/// Two peers joined by two paths (the review's M1). Path 1: 80 ms each way. Path 2: 120 ms from the host to the guest, 160 back. The first host-to-guest datagram
	/// on path 1 is lost. The guest hears the host's path-2 probe (120 ms) before its own path-1 ack comes back (160 ms), so it answers it; that answer is what
	/// the host fixes path 2 on, while the guest fixes path 1.
	/// </summary>
	private sealed class TwoPaths
	{
		public sealed class Port(TwoPaths net, bool host) : IUdpPort
		{
			private readonly Channel<(IPEndPoint, byte[])> _queue = Channel.CreateUnbounded<(IPEndPoint, byte[])>();

			public int LocalPort => host ? 41000 : 40000;

			public bool HasIPv6 => false;

			public void Enqueue(IPEndPoint from, byte[] data) => _queue.Writer.TryWrite((from, data));

			public bool TryRead() => _queue.Reader.TryRead(out _);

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

			public void Send(IPEndPoint to, ReadOnlySpan<byte> data) => net.Route(host, to, data.ToArray());

			public void Dispose() => _queue.Writer.TryComplete();
		}

		private int _lostOne;
		public bool LoseFirst { get; init; } = true;
		public Port HostPort { get; }
		public Port GuestPort { get; }

		public TwoPaths()
		{
			HostPort = new Port(this, true);
			GuestPort = new Port(this, false);
		}

		public void Route(bool fromHost, IPEndPoint to, byte[] data)
		{
			// the host sends to the guest's addresses, and the guest sees it come from the host's address on that path
			var (from, port, delay) =
				fromHost && to.Equals(G1) ? (H1, GuestPort, 80) :
				fromHost && to.Equals(G2) ? (H2, GuestPort, 120) :
				!fromHost && to.Equals(H1) ? (G1, HostPort, 80) :
				!fromHost && to.Equals(H2) ? (G2, HostPort, 160) :
				(null!, null!, 0);
			if (port is null)
			{
				return;
			}

			if (fromHost && to.Equals(G1) && LoseFirst && Interlocked.Exchange(ref _lostOne, 1) == 0)
			{
				return;
			}

			_ = Task.Delay(delay).ContinueWith(_ => port.Enqueue(from, data), TaskScheduler.Default);
		}
	}

	private static PunchTiming Slow() => new()
	{
		ProbeEvery = TimeSpan.FromMilliseconds(1000),
		Window = TimeSpan.FromSeconds(6),
		Attempts = 1,
		KeepAlive = TimeSpan.FromSeconds(5),
		Idle = TimeSpan.FromSeconds(20),
	};

	[Fact]
	public async Task TwoPaths_WithTheFirstProbeLost_EndUpOnOneThatWorks_BothWays()
	{
		var net = new TwoPaths();
		using var hostSocket = new PunchSocket(net.HostPort);
		using var guestSocket = new PunchSocket(net.GuestPort);
		using var host = new Puncher(hostSocket, true, Secret, Nonce, [G1, G2], Slow());
		using var guest = new Puncher(guestSocket, false, Secret, Nonce, [H1, H2], Slow());
		var heardByGuest = new List<string>();
		var heardByHost = new List<string>();
		guest.Message += m => { lock (heardByGuest) { heardByGuest.Add(System.Text.Encoding.UTF8.GetString(m)); } };
		host.Message += m => { lock (heardByHost) { heardByHost.Add(System.Text.Encoding.UTF8.GetString(m)); } };

		Assert.True(await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None)).ContinueWith(t => t.Result.All(x => x)));

		// both say something a few times, as a party does (state from the host, pings from the guest)
		for (var i = 0; i < 5; i++)
		{
			Assert.True(host.Send("from-host"u8));
			Assert.True(guest.Send("from-guest"u8));
			await Task.Delay(150);
		}

		await Task.Delay(300);
		lock (heardByGuest)
		{
			Assert.True(heardByGuest.Count >= 4, $"the guest heard {heardByGuest.Count} of 5 host messages");
		}

		lock (heardByHost)
		{
			Assert.True(heardByHost.Count >= 4, $"the host heard {heardByHost.Count} of 5 guest messages");
		}

		// and they agree on the path that is left
		Assert.Contains(host.Path, new[] { G1, G2 });
		Assert.Contains(guest.Path, new[] { H1, H2 });
		Assert.Equal(host.Path!.Equals(G1), guest.Path!.Equals(H1));
	}

	[Fact]
	public async Task AFrame_FromAnotherAddress_ThatOpens_MovesThePath_ButACopyOrAStrangerDoesNot()
	{
		var net = new TwoPaths { LoseFirst = false };
		using var socket = new PunchSocket(net.HostPort);
		using var host = new Puncher(socket, true, Secret, Nonce, [G1, G2], Slow());
		using var friend = PunchCipher.For(false, Secret, Nonce);
		var heard = new List<string>();
		host.Message += m => { lock (heard) { heard.Add(System.Text.Encoding.UTF8.GetString(m)); } };

		// 1.23.6: each frame waited for until it is taken (it was looked for 100 ms after it was sent)
		net.HostPort.Enqueue(G1, friend.Seal(FrameType.Data, "one"u8));
		await TestWaits.Until(() => Equals(host.Path, G1) && Heard() == 1, "the first frame");
		Assert.Equal(G1, host.Path);

		var second = friend.Seal(FrameType.Data, "two"u8);
		net.HostPort.Enqueue(G2, second);
		await TestWaits.Until(() => Equals(host.Path, G2) && Heard() == 2, "the frame from the new address");
		Assert.Equal(G2, host.Path); // an authenticated frame from a new address: the friend moved

		int Heard()
		{
			lock (heard)
			{
				return heard.Count;
			}
		}


		net.HostPort.Enqueue(G1, second); // a copy of it, from where the friend was: a replay
		net.HostPort.Enqueue(IPEndPoint.Parse("192.0.2.77:1234"), RandomNumberGenerator.GetBytes(60)); // a stranger
		await Task.Delay(100);
		Assert.Equal(G2, host.Path);
		lock (heard)
		{
			Assert.Equal(["one", "two"], heard);
		}
	}

	[Fact]
	public async Task AGoodbye_IsHeard_FromAnyAddressOfTheFriend()
	{
		var net = new TwoPaths { LoseFirst = false };
		using var socket = new PunchSocket(net.HostPort);
		using var host = new Puncher(socket, true, Secret, Nonce, [G1, G2], Slow());
		using var friend = PunchCipher.For(false, Secret, Nonce);
		var closed = new TaskCompletionSource<string>();
		host.Closed += why => closed.TrySetResult(why);
		net.HostPort.Enqueue(G1, friend.Seal(FrameType.Keep, []));
		await Task.Delay(100);
		net.HostPort.Enqueue(G2, friend.Seal(FrameType.Bye, []));
		Assert.Contains("left", await closed.Task.WaitAsync(TimeSpan.FromSeconds(2)));
	}

	[Fact]
	public async Task AFloodOfJunk_FromRotatingPorts_DoesNotShutTheFriendOut_BeforeThePathIsFound()
	{
		var net = new TwoPaths { LoseFirst = false };
		using var socket = new PunchSocket(net.HostPort);
		var timing = Slow() with { InAll = 50 };
		using var host = new Puncher(socket, true, Secret, Nonce, [G1], timing);
		using var friend = PunchCipher.For(false, Secret, Nonce);
		for (var i = 0; i < 2000; i++)
		{
			net.HostPort.Enqueue(IPEndPoint.Parse($"192.0.2.{i % 200 + 1}:{20000 + i}"), RandomNumberGenerator.GetBytes(60));
		}

		net.HostPort.Enqueue(G1, friend.Seal(FrameType.Keep, []));
		await Task.Delay(300);
		Assert.Equal(G1, host.Path);
	}

	[Fact]
	public void TheGuest_KeepsTryingUntilTheInviteRunsOut_AndSlowsDown()
	{
		var t = PunchTiming.GuestFor(TimeSpan.FromMinutes(10));
		Assert.True(t.Window >= TimeSpan.FromMinutes(10));
		Assert.True(t.SlowAfter > TimeSpan.Zero && t.SlowAfter <= TimeSpan.FromSeconds(30));
		Assert.True(t.SlowEvery >= TimeSpan.FromSeconds(1));
		Assert.Equal(1, t.Attempts);
		Assert.True(PunchTiming.GuestFor(TimeSpan.FromMinutes(-5)).Window >= TimeSpan.Zero); // an invite already over
		Assert.True(PunchTiming.Guest.Window >= FluentFin.Core.Social.WatchInvite.PunchLifetime);
	}

	[Fact]
	public void AnInviteThatSaysItLivesForAHundredYears_IsNotTriedForLongerThanARealOne() =>
		Assert.Equal(PunchTiming.Guest.Window, PunchTiming.GuestFor(TimeSpan.FromDays(36500)).Window);

	[Fact]
	public async Task ASlowedGuest_SendsFarFewerProbes_AfterTheSlowTime()
	{
		var net = new TwoPaths { LoseFirst = false };
		using var socket = new PunchSocket(net.GuestPort);
		var timing = new PunchTiming { ProbeEvery = TimeSpan.FromMilliseconds(20), SlowAfter = TimeSpan.FromMilliseconds(200), SlowEvery = TimeSpan.FromMilliseconds(400), Window = TimeSpan.FromSeconds(2), Attempts = 1 };
		using var guest = new Puncher(socket, false, Secret, Nonce, [H1], timing);
		var connect = guest.ConnectAsync(CancellationToken.None);
		await Task.Delay(1400);
		guest.Dispose();
		await connect;
		// the host's port got one probe per 20 ms for 200 ms (about 10), then one per 400 ms (about 3): far fewer than 70 at the fast rate
		var count = 0;
		while (net.HostPort.TryRead())
		{
			count++;
		}

		Assert.InRange(count, 5, 25);
	}

	[Fact]
	public void TheDirectInvite_IsRefusedByAnOlderNixie_AndSaysTheFriendNeedsTheNewOne()
	{
		var invite = FluentFin.Core.Social.WatchInvite.CreatePunch(["203.0.113.10:41000"], "Sam", DateTimeOffset.UtcNow);
		Assert.True(invite.Port < 1024); // 1.19 reads the port as >= 1024 and says "That isn't a watch invite" at once, instead of dialing TCP and blaming a VPN
		Assert.Contains("1.20", FluentFin.Core.Social.WatchTogetherViewModel.DirectInviteNote);
	}

	[Fact]
	public void TheWords_DontPromiseMoreThanTheTestCanSee()
	{
		Assert.DoesNotContain("should be able to connect to this PC directly", NatCheck.EasyText);
		Assert.Contains("hotspot", NatCheck.EasyText);
		Assert.Contains("network addresses", DirectLinkSettingsViewModel.PrivacyLine);
		Assert.Contains("sees your IP", DirectLinkSettingsViewModel.PrivacyLine);
	}

	[Fact]
	public async Task APortRestrictedRouter_AgainstASymmetricOne_DoesNotConnect_AsTheDocsNowSay()
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		net.Stun("198.51.100.2");
		var a = net.Nat("203.0.113.10", NatMode.PortRestricted);
		var b = net.Nat("203.0.113.20", NatMode.Symmetric);
		using var sa = new PunchSocket(a.Open());
		using var sb = new PunchSocket(b.Open());
		var ma = (await sa.AskAsync(IPEndPoint.Parse("198.51.100.1:3478"), TimeSpan.FromSeconds(1), CancellationToken.None))!;
		var mb = (await sb.AskAsync(IPEndPoint.Parse("198.51.100.1:3478"), TimeSpan.FromSeconds(1), CancellationToken.None))!;
		var timing = new PunchTiming { ProbeEvery = TimeSpan.FromMilliseconds(20), Window = TimeSpan.FromMilliseconds(300), Attempts = 1 };
		using var host = new Puncher(sa, true, Secret, Nonce, [mb], timing);
		using var guest = new Puncher(sb, false, Secret, Nonce, [ma], timing);
		var results = await Task.WhenAll(host.ConnectAsync(CancellationToken.None), guest.ConnectAsync(CancellationToken.None));
		Assert.All(results, r => Assert.False(r));
	}
}
