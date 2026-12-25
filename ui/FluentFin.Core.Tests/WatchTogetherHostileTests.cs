using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

// Nixie 1.19 (social, Watch together): the reviewer's findings 1 to 6. Whatever a peer sends, the app lives, says it in words,
// and a stranger can neither stop the host's wait nor move the friend's player.
[Collection("DirectLinkStatics")]
public sealed class WatchTogetherHostileTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero);

	public void Dispose()
	{
		DirectLinkHost.AdmitWithin = TimeSpan.FromSeconds(5);
		LinkChannel.IdleLimit = TimeSpan.FromSeconds(45);
	}

	private static (DirectLinkHost Host, WatchInvite Invite) StartHost(TimeProvider? time = null)
	{
		var invite = WatchInvite.Create("127.0.0.1", 40000, "Sam", DateTimeOffset.UtcNow) with { Port = 0 };
		var host = new DirectLinkHost(invite, "Sam", IPAddress.Loopback, time);
		host.Start();
		return (host, invite with { Port = host.Port });
	}

	private static async Task<(TcpClient Client, StreamReader Reader, StreamWriter Writer)> Stranger(int port, string from = "127.0.0.1")
	{
		var client = new TcpClient(new IPEndPoint(IPAddress.Parse(from), 0));
		await client.ConnectAsync(IPAddress.Loopback, port);
		var stream = client.GetStream();
		return (client, new StreamReader(stream), new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" });
	}

	/// <summary>True when the other end closes (end of stream or a reset) within <paramref name="within"/>.</summary>
	private static async Task<bool> ClosesWithin(StreamReader reader, TimeSpan within)
	{
		using var cancel = new CancellationTokenSource(within);
		try
		{
			while (await reader.ReadLineAsync(cancel.Token) is not null)
			{
			}

			return true;
		}
		catch (IOException)
		{
			return true;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
	}

	// ---- 1: one stranger's line never stops the host's wait, and nothing is buffered without end ----

	[Theory]
	[InlineData("{\"t\":1}")]
	[InlineData("{\"t\":\"hello\",\"proof\":1}")]
	[InlineData("{\"t\":\"hello\",\"proof\":null,\"name\":5}")]
	[InlineData("{\"t\":\"hello\",\"proof\":\"AAAA\",\"nonce\":7}")]
	[InlineData("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]")]
	[InlineData("not json at all")]
	public async Task AStrangersBadHello_IsRefused_AndTheHostStillAdmitsTheRealFriend(string payload)
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		var accepted = host.AcceptAsync(cancel.Token);

		var (client, reader, writer) = await Stranger(host.Port);
		using (client)
		{
			await reader.ReadLineAsync(cancel.Token); // the challenge
			await writer.WriteLineAsync(payload);
			Assert.True(await ClosesWithin(reader, TimeSpan.FromSeconds(5)));
		}

		Assert.False(accepted.IsCompleted); // the wait goes on
		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
	}

	[Theory]
	[InlineData("{\"t\":1}")]
	[InlineData("{\"t\":null}")]
	[InlineData("{\"t\":[\"hello\"]}")]
	[InlineData("{\"t\":{\"x\":1}}")]
	[InlineData("[1,2,3]")]
	[InlineData("\"hello\"")]
	public void TheWire_NeverThrowsOnAWrongTypedMessage(string line) => Assert.Null(LinkWire.Read(line));

	[Fact]
	public void TheWire_ReadsHalfASurrogatePairAsNoText()
	{
		Assert.Null(LinkWire.Read("{\"t\":\"\\ud800\"}"));
		Assert.Null(LinkWire.Str(LinkWire.Read("{\"t\":\"hello\",\"name\":\"\\ud800\"}")!.Value.Body, "name"));
	}

	[Fact]
	public void TheWiresFields_AreTypeCheckedOneByOne()
	{
		var body = LinkWire.Read("{\"t\":\"hello\",\"proof\":1,\"nonce\":[1],\"name\":{\"a\":1},\"at\":\"5\",\"now\":1.5}")!.Value.Body;
		Assert.Null(LinkWire.Str(body, "proof"));
		Assert.Null(LinkWire.Str(body, "nonce"));
		Assert.Null(LinkWire.Str(body, "name"));
		Assert.Null(LinkWire.Bytes(body, "proof", 32));
		Assert.False(LinkWire.TryPing(body, out _)); // "5" is a string
		Assert.False(LinkWire.TryPong(body, out _, out _));
	}

	[Fact]
	public async Task ALineWithNoEnd_IsCutOffAtTheCap_NotBuffered_AndTheHostStillAdmitsTheFriend()
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		var accepted = host.AcceptAsync(cancel.Token);

		var (client, reader, writer) = await Stranger(host.Port);
		using (client)
		{
			await reader.ReadLineAsync(cancel.Token);
			var stream = client.GetStream();
			var chunk = new byte[64 * 1024];
			Array.Fill(chunk, (byte)'x');
			var cutOff = false;
			try
			{
				for (var i = 0; i < 80 && !cutOff; i++) // 5 MB with no newline
				{
					await stream.WriteAsync(chunk, cancel.Token);
					await Task.Delay(5, cancel.Token);
					cutOff = client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0; // the host closed its end
				}
			}
			catch (IOException)
			{
				cutOff = true;
			}

			Assert.True(cutOff, "the host kept reading a line that never ends");
		}

		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
	}

	[Fact]
	public async Task OneStrangerWithManyConnections_DoesNotKeepTheFriendOut()
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		var accepted = host.AcceptAsync(cancel.Token);
		var silent = new List<TcpClient>();
		for (var i = 0; i < DirectLinkHost.MaxAtOnce * 2; i++)
		{
			silent.Add((await Stranger(host.Port, "127.0.0.2")).Client);
		}

		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
		silent.ForEach(s => s.Dispose());
	}

	[Fact]
	public async Task ASilentStranger_IsLetGoAfterTheAdmitWindow_AndAtMostEightAreTalkedToAtOnce()
	{
		DirectLinkHost.AdmitWithin = TimeSpan.FromMilliseconds(600);
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		var accepted = host.AcceptAsync(cancel.Token);

		var silent = new List<(TcpClient Client, StreamReader Reader, StreamWriter Writer)>();
		for (var i = 0; i < DirectLinkHost.MaxAtOnce; i++)
		{
			silent.Add(await Stranger(host.Port, $"127.0.0.{1 + i / DirectLinkHost.MaxPerAddress}"));
		}

		var ninth = await Stranger(host.Port, "127.0.0.9"); // shut at the door: closed with no challenge
		Assert.True(await ClosesWithin(ninth.Reader, TimeSpan.FromSeconds(3)));
		// and the silent ones are let go once their window is up
		Assert.True(await ClosesWithin(silent[0].Reader, TimeSpan.FromSeconds(5)));
		foreach (var s in silent)
		{
			s.Client.Dispose();
		}

		ninth.Client.Dispose();
		await Task.Delay(300);
		DirectLinkHost.AdmitWithin = TimeSpan.FromSeconds(5);
		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
	}

	[Fact]
	public async Task AGuestThatGoesQuiet_EndsTheLink_AndTheHostIsTold()
	{
		LinkChannel.IdleLimit = TimeSpan.FromMilliseconds(500);
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		var accepted = host.AcceptAsync(cancel.Token);
		var closed = new TaskCompletionSource();
		host.Closed += () => closed.TrySetResult();
		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
		await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); // no ping, no state: the link was dropped
	}

	[Fact]
	public async Task AfterTheFriendIsIn_TheHostsPortIsShut()
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var accepted = host.AcceptAsync(cancel.Token);
		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite, "Alex", null, cancel.Token));
		Assert.True(await accepted);
		using var late = new TcpClient();
		await Assert.ThrowsAnyAsync<SocketException>(() => late.ConnectAsync(IPAddress.Loopback, host.Port));
	}

	// ---- 3: a rogue host's answers are words, never an exception, and the socket is closed ----

	private static async Task<(int Port, Task Done)> RogueHost(Func<LinkChannel, Task> script, WatchInvite? invite = null, bool honestProof = true)
	{
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		var done = Task.Run(async () =>
		{
			try
			{
				using var client = await listener.AcceptTcpClientAsync();
				using var channel = new LinkChannel(client);
				using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
				if (invite is null)
				{
					await script(channel);
					return;
				}

				var hostNonce = RandomNumberGenerator.GetBytes(16);
				await channel.SendRawAsync(LinkWire.Challenge(hostNonce), cancel.Token);
				var hello = LinkWire.Read(await channel.ReadRawAsync(cancel.Token))!.Value;
				var guestNonce = LinkWire.Bytes(hello.Body, "nonce", 16)!;
				var proof = honestProof ? LinkWire.HostProof(invite.Secret, hostNonce, guestNonce) : new byte[32];
				await channel.SendRawAsync(LinkWire.Ok("Mal", proof), cancel.Token);
				channel.Secure(LinkSession.For(true, invite.Secret, hostNonce, guestNonce));
				await script(channel);
			}
			catch (Exception)
			{
				// the guest went away first
			}
			finally
			{
				listener.Stop();
			}
		});
		await Task.Yield();
		return (port, done);
	}

	[Fact]
	public async Task ARogueHostsChallenge_WithANumberForTheNonce_IsAnswerWithWords_NotAnException()
	{
		var (port, _) = await RogueHost(async c => { await c.SendRawAsync("{\"t\":\"challenge\",\"nonce\":1}", CancellationToken.None); await Task.Delay(500); });
		var invite = WatchInvite.Create("127.0.0.1", port, "Mal", DateTimeOffset.UtcNow);
		using var guest = new DirectLinkGuest();
		Assert.Equal("That isn't a Nixie watch party.", await guest.JoinAsync(invite, "Alex", null, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
	}

	[Theory]
	[InlineData("{\"t\":\"challenge\",\"nonce\":\"AAAA\"}")]
	[InlineData("{\"t\":\"challenge\",\"nonce\":null}")]
	[InlineData("{\"t\":\"challenge\"}")]
	public async Task ABadNonce_IsAnswerWithWords(string challenge)
	{
		var (port, _) = await RogueHost(async c => { await c.SendRawAsync(challenge, CancellationToken.None); await Task.Delay(500); });
		var invite = WatchInvite.Create("127.0.0.1", port, "Mal", DateTimeOffset.UtcNow);
		using var guest = new DirectLinkGuest();
		Assert.Equal("That isn't a Nixie watch party.", await guest.JoinAsync(invite, "Alex", null, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
	}

	[Fact]
	public async Task AHostThatDoesNotKnowTheSecret_IsRefusedByTheGuest()
	{
		var invite = WatchInvite.Create("127.0.0.1", 40000, "Mal", DateTimeOffset.UtcNow);
		var (port, _) = await RogueHost(_ => Task.Delay(500), invite, honestProof: false);
		using var guest = new DirectLinkGuest();
		Assert.Equal("That isn't the host who made the invite. Ask for a new one.", await guest.JoinAsync(invite with { Port = port }, "Alex", null, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
	}

	// ---- 2: extreme numbers from a host change nothing, and no exception leaves Tick ----

	private sealed class Player(string title = "tmdb:603") : IWatchPlayer
	{
		public TimeSpan Position { get; set; } = TimeSpan.FromMinutes(5);
		public bool Paused { get; set; }
		public double Speed { get; set; } = 1.0;
		public string? TitleKey { get; } = title;
		public Exception? Throws { get; set; }
		public List<string> Log { get; } = [];

		public Task SeekAsync(TimeSpan position) { if (Throws is not null) { throw Throws; } Log.Add("seek"); Position = position; return Task.CompletedTask; }

		public Task SetPausedAsync(bool paused) { Log.Add(paused ? "pause" : "play"); Paused = paused; return Task.CompletedTask; }

		public Task SetSpeedAsync(double speed) { Log.Add($"speed {speed:0.###}"); Speed = speed; return Task.CompletedTask; }
	}

	[Fact]
	public async Task AHostSendingExtremeAndOutOfRangeNumbers_NeverEndsOrCrashesTheFriendsParty()
	{
		var invite = WatchInvite.Create("127.0.0.1", 40000, "Mal", DateTimeOffset.UtcNow);
		var sent = new TaskCompletionSource();
		var (port, _) = await RogueHost(async c =>
		{
			string[] lines =
			[
				$"{{\"t\":\"state\",\"pos\":{LinkWire.MaxPositionTicks},\"paused\":false,\"speed\":4,\"title\":\"tmdb:603\",\"at\":{LinkWire.MaxClockTicks}}}", // legal, as far out as it goes
				"{\"t\":\"state\",\"pos\":0,\"paused\":false,\"speed\":1,\"title\":\"tmdb:603\",\"at\":0}", // legal, as old as it goes
				"{\"t\":\"state\",\"pos\":9000000000000000000,\"paused\":false,\"speed\":1,\"title\":\"tmdb:603\",\"at\":-9000000000000000000}",
				"{\"t\":\"state\",\"pos\":1,\"paused\":false,\"speed\":1e999,\"title\":\"tmdb:603\",\"at\":1}",
				"{\"t\":\"state\",\"pos\":1,\"paused\":\"yes\",\"speed\":1,\"title\":7,\"at\":1}",
				"{\"t\":\"state\",\"pos\":1.5,\"paused\":false,\"speed\":1,\"at\":1}",
				"{\"t\":\"pong\",\"at\":-5,\"now\":9223372036854775807}",
				$"{{\"t\":\"pong\",\"at\":0,\"now\":{LinkWire.MaxClockTicks}}}",
			];
			foreach (var line in lines)
			{
				await c.SendAsync(line);
			}

			sent.SetResult();
			await Task.Delay(3000);
		}, invite);

		using var guest = new WatchTogetherSession(timer: false);
		var player = new Player();
		guest.Player = player;
		Assert.Null(await guest.JoinAsync((invite with { Port = port }).ToCode(), "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
		await sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
		await Task.Delay(300);
		for (var i = 0; i < 6; i++)
		{
			guest.Tick(); // never throws
			await Task.Delay(30);
		}

		Assert.Equal(WatchRole.Guest, guest.Role);
		Assert.DoesNotContain("something went wrong", guest.Status);
	}

	[Fact]
	public void ExtremeTimes_AreNeverSummedIntoAnException()
	{
		var farOut = new HostState(TimeSpan.FromTicks(LinkWire.MaxPositionTicks), TimeSpan.FromTicks(LinkWire.MaxClockTicks), false, 4);
		var farBack = new HostState(TimeSpan.Zero, TimeSpan.Zero, false, 4);
		_ = WatchSync.HostPositionAt(farOut, TimeSpan.Zero);
		_ = WatchSync.HostPositionAt(farBack, TimeSpan.FromTicks(LinkWire.MaxClockTicks));
		var clock = new ClockOffset();
		clock.Add(new PingSample(TimeSpan.FromTicks(5), TimeSpan.FromTicks(long.MaxValue), TimeSpan.FromTicks(long.MaxValue)));
		clock.Add(new PingSample(TimeSpan.FromTicks(-5), TimeSpan.FromTicks(0), TimeSpan.FromTicks(long.MinValue)));
		clock.Add(new PingSample(TimeSpan.Zero, TimeSpan.FromHours(2), TimeSpan.Zero)); // a round trip of two hours is no measurement
		Assert.False(clock.HasOffset);
		Assert.False(new PingSample(TimeSpan.Zero, TimeSpan.FromTicks(long.MaxValue), TimeSpan.Zero).IsSane);
		Assert.True(new PingSample(TimeSpan.FromTicks(Now.UtcTicks), TimeSpan.FromTicks(Now.UtcTicks + 1000), TimeSpan.FromTicks(Now.UtcTicks)).IsSane);
	}

	[Fact]
	public async Task AnythingThePlayerOrTheLinkThrows_EndsTheParty_ButNeverEscapesTick()
	{
		var invite = WatchInvite.Create("127.0.0.1", 40000, "Mal", DateTimeOffset.UtcNow);
		var sent = new TaskCompletionSource();
		var (port, _) = await RogueHost(async c =>
		{
			await c.SendAsync($"{{\"t\":\"state\",\"pos\":{TimeSpan.FromMinutes(60).Ticks},\"paused\":false,\"speed\":1,\"title\":\"tmdb:603\",\"at\":{DateTimeOffset.UtcNow.UtcTicks}}}");
			sent.SetResult();
			await Task.Delay(3000);
		}, invite);
		using var guest = new WatchTogetherSession(timer: false);
		var player = new Player { Throws = new TimeoutException("the bridge did not answer") };
		guest.Player = player;
		Assert.Null(await guest.JoinAsync((invite with { Port = port }).ToCode(), "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
		await sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
		// 1.23.6: ticked until the state sent has come (it was ticked once, 300 ms after it was sent, and a loaded run had not read it yet)
		await TestWaits.Until(
			() =>
			{
				guest.Tick(); // the player's seek throws a TimeoutException, which no catch list names
				return guest.Role == WatchRole.None;
			},
			"the tick whose seek throws");
		Assert.Equal(WatchRole.None, guest.Role);
		Assert.Equal("The watch party ended: something went wrong.", guest.Status);
	}

	// ---- 4: the invite runs out, and ends hosting ----

	[Fact]
	public void AnInviteNobodyUsed_EndsTheParty_WhenItExpires()
	{
		var clock = new ManualClock();
		using var host = new WatchTogetherSession(clock, timer: false);
		host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		host.Tick();
		Assert.Equal(WatchRole.Host, host.Role);
		clock.Advance(WatchInvite.Lifetime + TimeSpan.FromSeconds(1));
		host.Tick();
		Assert.Equal(WatchRole.None, host.Role);
		Assert.Null(host.InviteCode);
		Assert.Equal("The invite ran out. Make a new one.", host.Status);
	}

	[Fact]
	public void TheHostListensOnTheAddressTypedWhenItIsThisPcsOwn_AndOnEveryAddressOtherwise()
	{
		Assert.Equal(IPAddress.Loopback, WatchTogetherSession.BindFor("127.0.0.1"));
		Assert.Null(WatchTogetherSession.BindFor("203.0.113.9")); // not on this PC: a forwarded port's public address
		Assert.Null(WatchTogetherSession.BindFor("my-pc.example"));
		var own = WatchTogetherViewModel.LocalAddress();
		if (own is not null)
		{
			Assert.Equal(IPAddress.Parse(own), WatchTogetherSession.BindFor(own));
		}
	}

	[Fact]
	public async Task TheInviteSpentEvent_FiresWhenTheFriendIsIn_SoTheRouterDoorShuts()
	{
		using var host = new WatchTogetherSession(timer: false);
		var spent = new TaskCompletionSource();
		host.InviteSpent += () => spent.TrySetResult();
		var code = host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		using var guest = new WatchTogetherSession(timer: false);
		Assert.Null(await guest.JoinAsync(code, "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
		await spent.Task.WaitAsync(TimeSpan.FromSeconds(10));
	}

	// ---- 6: who made the invite; nothing after the hello can be injected ----

	[Fact]
	public void AnInviteSignedByAFriend_ShowsThatFriend_AnythingElseIsAnUnknownHost()
	{
		using var sam = SocialIdentity.Create("Sam");
		using var eve = SocialIdentity.Create("Eve");
		var invite = WatchInvite.Create("100.64.0.7", 41234, "Sam", Now).Signed(sam);
		var read = WatchInvite.TryParse(invite.ToCode())!;
		Assert.Equal("Sam", read.TrustedBy([sam.Me])!.Name);
		Assert.Null(read.TrustedBy([eve.Me])); // signed by someone I haven't added
		Assert.Null(read.TrustedBy([])); // nobody
		Assert.Null(WatchInvite.TryParse(WatchInvite.Create("100.64.0.7", 41234, "Sam", Now).ToCode())!.TrustedBy([sam.Me])); // unsigned
		Assert.Null((read with { Port = 41235 }).TrustedBy([sam.Me])); // moved
		Assert.Null((read with { HostName = "Sam's Bank" }).TrustedBy([sam.Me])); // renamed
		Assert.Null((read with { Secret = new byte[16] }).TrustedBy([sam.Me])); // another secret
		Assert.Null((read with { SignerCode = eve.Me.ToCode() }).TrustedBy([sam.Me, eve.Me])); // another key's name on it
		Assert.True(read.ToCode().Length <= WatchInvite.MaxCode);
	}

	[Fact]
	public async Task TheFriendsStatus_NamesAVerifiedHost_AndSaysUnknownHostOtherwise()
	{
		using var sam = SocialIdentity.Create("Sam");
		using var host = new WatchTogetherSession(timer: false);
		var code = host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback, sam);
		using var known = new WatchTogetherSession(timer: false);
		Assert.Null(await known.JoinAsync(code, "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token, myFriends: [sam.Me]));
		Assert.StartsWith("Joined Sam's watch party", known.Status);

		using var host2 = new WatchTogetherSession(timer: false);
		var code2 = host2.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback, sam);
		using var stranger = new WatchTogetherSession(timer: false);
		Assert.Null(await stranger.JoinAsync(code2, "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
		Assert.Contains("unknown host", stranger.Status);
		Assert.DoesNotContain("Sam", stranger.Status); // the name inside an invite is only what its maker typed
	}

	[Fact]
	public void SealedMessages_RejectATamperedLine_AReplay_AnOldCounter_AndTheOtherDirectionsKey()
	{
		var secret = RandomNumberGenerator.GetBytes(16);
		var hn = RandomNumberGenerator.GetBytes(16);
		var gn = RandomNumberGenerator.GetBytes(16);
		var host = LinkSession.For(true, secret, hn, gn);
		var guest = LinkSession.For(false, secret, hn, gn);
		var one = host.Seal("{\"t\":\"state\"}");
		var two = host.Seal("{\"t\":\"state\",\"x\":1}");
		Assert.Null(guest.Open(one.Replace("state", "stats"))); // tampered
		Assert.Null(guest.Open("{\"t\":\"state\"}")); // unsealed
		Assert.Null(guest.Open("1.AAAA." + "{\"t\":\"state\"}")); // a mac that is not the mac
		Assert.Equal("{\"t\":\"state\"}", guest.Open(one));
		Assert.Null(guest.Open(one)); // a replay
		Assert.Equal("{\"t\":\"state\",\"x\":1}", guest.Open(two));
		Assert.Null(guest.Open(one)); // an old counter
		Assert.Null(host.Open(host.Seal("{\"t\":\"state\"}"))); // a line this side sent, sent back: the other direction's key
		Assert.Null(LinkSession.For(false, new byte[16], hn, gn).Open(host.Seal("{}"))); // another secret
	}

	/// <summary>The names in the hello and the answer crossed the network in clear, so somebody on the path could change them.</summary>
	[Theory]
	[InlineData(null, "Alex")]
	[InlineData("\"name\":\"Mallory\"", "")] // changed on the way: no name, so "A friend"
	[InlineData("\"was\":\"Alex\"", "")]
	public async Task TheGuestsName_IsShownOnlyWhenItsProofHolds(string? changed, string shown)
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var accepted = host.AcceptAsync(cancel.Token);
		using var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, host.Port);
		using var channel = new LinkChannel(client);
		var hostNonce = LinkWire.Bytes(LinkWire.Read(await channel.ReadRawAsync(cancel.Token))!.Value.Body, "nonce", 16)!;
		var hello = LinkWire.Hello(invite.Secret, hostNonce, RandomNumberGenerator.GetBytes(16), "Alex");
		await channel.SendRawAsync(changed is null ? hello : hello.Replace("\"name\":\"Alex\"", changed), cancel.Token);
		Assert.Equal("ok", LinkWire.Read(await channel.ReadRawAsync(cancel.Token))!.Value.Type); // still let in: the secret is what counts
		Assert.True(await accepted);
		Assert.Equal(shown, host.GuestName);
	}

	[Fact]
	public async Task TheHostsName_IsTheInvites_NotTheAnswers()
	{
		var invite = WatchInvite.Create("127.0.0.1", 40000, "Sam", DateTimeOffset.UtcNow);
		var (port, done) = await RogueHost(_ => Task.CompletedTask, invite); // it answers as "Mal"
		using var guest = new DirectLinkGuest();
		Assert.Null(await guest.JoinAsync(invite with { Port = port }, "Alex", null, default));
		Assert.Equal("Sam", guest.HostName);
		await done;
	}

	[Fact]
	public async Task AnInjectedLine_OnAnAdmittedLink_IsIgnored_ASealedOneIsTaken()
	{
		var (host, invite) = StartHost();
		using var _ = host;
		using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var accepted = host.AcceptAsync(cancel.Token);
		var got = new TaskCompletionSource<LinkState>();
		host.GuestState += s => got.TrySetResult(s);

		using var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, host.Port);
		using var channel = new LinkChannel(client);
		var hostNonce = LinkWire.Bytes(LinkWire.Read(await channel.ReadRawAsync(cancel.Token))!.Value.Body, "nonce", 16)!;
		var guestNonce = RandomNumberGenerator.GetBytes(16);
		await channel.SendRawAsync(LinkWire.Hello(invite.Secret, hostNonce, guestNonce, "Alex"), cancel.Token);
		Assert.Equal("ok", LinkWire.Read(await channel.ReadRawAsync(cancel.Token))!.Value.Type);
		Assert.True(await accepted);

		var attack = LinkWire.State(new LinkState(1, true, 1.0, "tmdb:1", 5));
		await channel.SendRawAsync(attack, cancel.Token); // an on-path stranger has no key: a bare line
		await channel.SendRawAsync("7.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=." + attack, cancel.Token); // a made-up mac
		await Task.Delay(400);
		Assert.False(got.Task.IsCompleted);

		channel.Secure(LinkSession.For(false, invite.Secret, hostNonce, guestNonce));
		await channel.SendAsync(attack); // the friend's own, sealed
		Assert.Equal(1, (await got.Task.WaitAsync(TimeSpan.FromSeconds(5))).PositionTicks);
	}

	// ---- 7: the friend's speed nudge is undone when the party ends ----

	[Fact]
	public async Task LeavingAfterANudge_PutsTheSpeedBackToWhatTheUserHad()
	{
		using var host = new WatchTogetherSession(timer: false);
		var code = host.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
		var hostPlayer = new Player { Position = TimeSpan.FromMinutes(10) };
		host.Player = hostPlayer;
		using var guest = new WatchTogetherSession(timer: false);
		var guestPlayer = new Player { Speed = 1.25, Position = TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(700) }; // behind by 0.7 s: a nudge, not a jump
		guest.Player = guestPlayer;
		Assert.Null(await guest.JoinAsync(code, "Alex", new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
		for (var i = 0; i < 100 && host.Status.StartsWith("Waiting", StringComparison.Ordinal); i++)
		{
			await Task.Delay(30);
		}

		for (var i = 0; i < 40 && !guestPlayer.Log.Any(l => l.StartsWith("speed", StringComparison.Ordinal)); i++)
		{
			hostPlayer.Position = TimeSpan.FromMinutes(10); // the host stays where it is: the friend, behind, is nudged faster
			host.Tick();
			guest.Tick();
			await Task.Delay(60);
		}

		Assert.Contains(guestPlayer.Log, l => l.StartsWith("speed", StringComparison.Ordinal));
		guest.Leave(null);
		for (var i = 0; i < 100 && guestPlayer.Speed != 1.25; i++)
		{
			await Task.Delay(20);
		}

		Assert.Equal(1.25, guestPlayer.Speed);
	}
}
