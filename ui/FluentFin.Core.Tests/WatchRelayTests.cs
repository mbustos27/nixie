using System.Collections.Concurrent;
using System.Net;
using System.Threading.Channels;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.Tests.Punch;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (docs/FRIEND-INBOX.md, "Watch together fallback"): the sealed frames, the two ends over a made-up room, and a party whose punch fails.</summary>
[Collection("DirectLinkStatics")]
public sealed class WatchRelayTests
{
	private static readonly byte[] Secret = [.. Enumerable.Range(1, 16).Select(i => (byte)i)];
	private static readonly RelayTiming Quick = new() { Idle = TimeSpan.FromSeconds(3), Retry = TimeSpan.FromMilliseconds(20), LongestRetry = TimeSpan.FromMilliseconds(100) };

	private static (RelayCipher Host, RelayCipher Guest) Ciphers()
	{
		var (host, guest) = (new RelayCipher(Secret, true), new RelayCipher(Secret, false));
		var (fromHost, fromGuest) = (host.Restart("Sam"), guest.Restart("Alex"));
		Assert.Equal("Alex", host.TakeHello(fromGuest));
		Assert.Equal("Sam", guest.TakeHello(fromHost));
		return (host, guest);
	}

	// ---- frames
	[Fact]
	public void Frames_open_once_in_order_on_the_other_side_only()
	{
		var (host, guest) = Ciphers();
		var (one, two) = (host.Seal("one")!, host.Seal("two")!);
		Assert.DoesNotContain("one", one);
		Assert.Null(host.Open(one)); // sent back to its maker
		Assert.Equal("one", guest.Open(one));
		Assert.Null(guest.Open(one)); // played back
		Assert.Equal("two", guest.Open(two));
		Assert.Null(guest.Open(host.Seal("three")!.Replace("S.3.", "S.9."))); // the counter is part of the seal
		Assert.Equal("back", host.Open(guest.Seal("back")!));
	}

	[Fact]
	public void A_hello_needs_the_secret_and_cannot_be_sent_back_or_taken_twice()
	{
		var guest = new RelayCipher(Secret, false);
		var own = guest.Restart("Alex");
		Assert.Null(guest.TakeHello(own));
		Assert.Null(guest.TakeHello(new RelayCipher(new byte[16], true).Restart("Eve")));
		var host = new RelayCipher(Secret, true);
		Assert.NotNull(guest.TakeHello(host.Restart("Sam")));
		Assert.Null(guest.TakeHello(host.Restart("Sam")));
		Assert.Null(guest.TakeHello("H.junk"));
		Assert.Null(guest.Open("S.1.junk"));
	}

	[Fact]
	public void Frames_of_an_earlier_hello_are_worth_nothing_after_a_new_one()
	{
		var (host, guest) = Ciphers();
		var old = host.Seal("old")!;
		var (fromHost, fromGuest) = (host.Restart("Sam"), guest.Restart("Alex"));
		host.TakeHello(fromGuest);
		guest.TakeHello(fromHost);
		Assert.Null(guest.Open(old));
		Assert.Equal("new", guest.Open(host.Seal("new")!));
	}

	// ---- the two ends
	[Fact]
	public async Task Two_ends_meet_pass_state_and_pings_and_come_back_after_a_dropped_socket()
	{
		var room = new Room();
		using var host = room.Relay().Host(Secret, "Sam");
		using var guest = room.Relay().Guest(Secret, "Alex", TimeSpan.FromSeconds(10));
		var states = new ConcurrentQueue<LinkState>();
		var pings = 0;
		guest.HostState += states.Enqueue;
		guest.Pinged += _ => Interlocked.Increment(ref pings);
		guest.Start();
		Assert.True(await host.AcceptAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token));
		Assert.Equal("Alex", host.GuestName);
		await Until(() => guest.IsConnected);
		await host.SendStateAsync(new LinkState(100, false, 1, "tmdb:603", 5));
		await guest.PingAsync();
		await Until(() => !states.IsEmpty && pings == 1);
		Assert.True(states.TryDequeue(out var got) && got == new LinkState(100, false, 1, "tmdb:603", 5));

		room.DropAll();
		await Until(() => room.Opened == 4);
		// 1.23.6: until one arrives, by the clock (it gave up after 100 sends: both ends open the room again and say hello first, which a busy machine stretches)
		var waited = System.Diagnostics.Stopwatch.StartNew();
		for (var i = 0; states.IsEmpty && waited.Elapsed < TimeSpan.FromSeconds(30); i++)
		{
			await host.SendStateAsync(new LinkState(200 + i, true, 1, "tmdb:603", 6 + i * TimeSpan.TicksPerMinute));
			await Task.Delay(20);
		}

		Assert.False(states.IsEmpty);
		Assert.DoesNotContain(room.Seen, f => f.Contains("tmdb:") || f.Contains("\"Sam\"") || f.Contains("\"Alex\"") || f.Contains('{')); // as plain text would have them: three letters alone turn up in base64 by chance
	}

	[Fact]
	public async Task A_friend_who_never_comes_and_one_who_goes_for_good_end_it_in_words()
	{
		var room = new Room();
		using var alone = room.Relay(TimeSpan.FromMilliseconds(200)).Host(Secret, "Sam");
		Assert.False(await alone.AcceptAsync(CancellationToken.None));
		Assert.Equal(RelayText.Failed, alone.EndReason);

		using var host = room.Relay(timing: Quick with { Idle = TimeSpan.FromMilliseconds(300) }).Host(Secret, "Sam");
		// one whose network stops carrying anything (nothing it sends arrives, its goodbye neither): the host waits out the silence. No race of two
		// timers: the friend's own wait is long, and only the host's 300 ms of silence ends it
		var quiet = room.Relay(timing: Quick with { Idle = TimeSpan.FromSeconds(45) });
		var (open, stalls) = (quiet.SocketFactory!, false);
		quiet.SocketFactory = async (path, cancel) => new Stalling(await open(path, cancel), () => stalls);
		using var guest = quiet.Guest(Secret, "Alex", TimeSpan.FromSeconds(10));
		guest.Start();
		Assert.True(await host.AcceptAsync(CancellationToken.None));
		Assert.Null(host.EndReason);
		stalls = true;
		await Until(() => host.EndReason is not null);
		Assert.Equal(RelayText.Lost, host.EndReason);

		// 1.23: one who leaves says so, and the host is told at once (its own wait for silence is the real 45 s here)
		var other = new Room();
		using var patient = other.Relay(timing: Quick with { Idle = TimeSpan.FromSeconds(45) }).Host(Secret, "Sam");
		var leaver = other.Relay().Guest(Secret, "Alex", TimeSpan.FromSeconds(10));
		leaver.Start();
		Assert.True(await patient.AcceptAsync(CancellationToken.None));
		// 1.23.6: the party is on at the leaver's end too. The host is in a moment before the friend is (it has the friend's first sealed frame; the
		// friend has yet to get the host's), and one who leaves in that moment has no party to say goodbye to: the host then waits out its 45 s
		await Until(() => leaver.IsConnected);
		leaver.Dispose();
		await Until(() => patient.EndReason is not null);
		Assert.Equal(RelayText.Left, patient.EndReason);
		Assert.DoesNotContain(other.Seen, f => f.Contains("\"bye\"") || f.Contains('{'));
	}

	[Fact]
	public void Only_news_goes_out_at_once()
	{
		LinkState At(double position, double at, bool paused = false, string title = "t") =>
			new(TimeSpan.FromSeconds(position).Ticks, paused, 1, title, TimeSpan.FromSeconds(at).Ticks);
		Assert.True(RelayHostLink.IsExpected(At(10, 0), At(11, 1)));
		Assert.False(RelayHostLink.IsExpected(At(10, 0), At(15, 1))); // a jump
		Assert.False(RelayHostLink.IsExpected(At(10, 0), At(11, 1, paused: true)));
		Assert.False(RelayHostLink.IsExpected(At(10, 0), At(11, 1, title: "u")));
		Assert.True(RelayHostLink.IsExpected(At(10, 0, paused: true), At(10, 1, paused: true)));
	}

	// ---- a party
	[Fact]
	public async Task When_the_punch_fails_the_party_goes_on_through_the_relay()
	{
		var room = new Room();
		var (host, guest, net) = Party(NatMode.Symmetric, room.Relay(), room.Relay(), standBy: TimeSpan.FromMilliseconds(50));
		using var _h = host;
		using var _g = guest;
		var (hp, gp) = (new FakePlayer { Paused = false }, new FakePlayer());
		(host.Player, guest.Player) = (hp, gp);
		hp.Position = TimeSpan.FromMinutes(40);
		await ExchangeAsync(host, guest);
		await Until(() => !gp.Paused && gp.Position > TimeSpan.FromMinutes(39), host, guest);
		Assert.Equal("Watching with Alex.", host.Status);
		Assert.True(host.IsRelayed && guest.IsRelayed);
		Assert.InRange((gp.Position - hp.Position).TotalSeconds, -2, 2);
		Assert.Equal(0, net.OpenPorts); // the punch's sockets are gone

		host.RelayTurnedOff();
		Assert.False(host.IsActive);
		guest.Leave(null);
		Assert.False(guest.IsActive);
	}

	[Fact]
	public async Task A_direct_link_that_works_never_opens_a_room()
	{
		var room = new Room();
		var (host, guest, _) = Party(NatMode.PortRestricted, room.Relay(), room.Relay(), standBy: TimeSpan.FromMilliseconds(1500));
		using var _h = host;
		using var _g = guest;
		await ExchangeAsync(host, guest, oneClick: false);
		await Until(() => host.Status == "Alex is watching with you." && guest.Status.Contains("Joined"), host, guest);
		await Task.Delay(1700);
		Assert.Equal(0, room.Opened);
		Assert.True(host.IsActive && guest.IsActive);
	}

	[Fact]
	public async Task With_the_relay_off_a_failed_punch_ends_as_before_and_contacts_nobody()
	{
		var room = new Room();
		var off = new WatchRelay(() => false, () => new Uri("https://relay.example"), () => InboxIdentity.Create("Sam")) { SocketFactory = room.OpenAsync };
		var (host, guest, _) = Party(NatMode.Symmetric, off, off, standBy: TimeSpan.Zero);
		using var _h = host;
		using var _g = guest;
		await ExchangeAsync(host, guest, oneClick: false);
		await Ended(host, PunchText.Failed, host, guest);
		await Ended(guest, PunchText.GuestTimedOut, host, guest);
		Assert.Equal(0, room.Opened);
	}

	/// <summary>
	/// 1.23, the review's Minor 8: a direct invite made by hand (it may be in the hands of a Nixie 1.22, which never comes to the room). With the relay on at
	/// both ends a failed punch still ends as 1.22 ended it: no room, no 40 s more, and no line about the friend inbox.
	/// </summary>
	[Fact]
	public async Task A_direct_invite_made_by_hand_never_falls_back_to_the_room()
	{
		var room = new Room();
		var (host, guest, _) = Party(NatMode.Symmetric, room.Relay(), room.Relay(), standBy: TimeSpan.Zero);
		using var _h = host;
		using var _g = guest;
		await ExchangeAsync(host, guest, oneClick: false);
		await Ended(host, PunchText.Failed, host, guest);
		await Ended(guest, PunchText.GuestTimedOut, host, guest);
		Assert.Equal(0, room.Opened);
	}

	[Fact]
	public async Task With_only_the_hosts_relay_on_both_are_told()
	{
		var room = new Room();
		var (host, guest, _) = Party(NatMode.Symmetric, room.Relay(TimeSpan.FromMilliseconds(500)), null, standBy: TimeSpan.Zero);
		using var _h = host;
		using var _g = guest;
		await ExchangeAsync(host, guest);
		await Ended(host, PartyText.CouldNotConnect("Alex"), host, guest);
		await Ended(guest, PartyText.CouldNotConnect("Sam"), host, guest);
	}

	[Fact]
	public async Task Leaving_while_standing_by_closes_the_room_too()
	{
		var room = new Room();
		var (host, guest, net) = Party(NatMode.Symmetric, null, room.Relay(), standBy: TimeSpan.Zero);
		using var _h = host;
		Assert.Null(await host.HostPunchAsync("Sam", with: "Alex"));
		Assert.Null(await guest.JoinAsync(host.InviteCode!, "Alex", knownHost: "Sam"));
		await Until(() => room.Opened == 1);
		guest.Leave(null);
		host.Leave(null);
		await Until(() => room.Live == 0);
		Assert.Equal((0, 0), (room.Live, net.OpenPorts));
		await Task.Delay(300);
		Assert.Equal(1, room.Opened); // and doesn't open it again
	}

	internal static (WatchTogetherSession Host, WatchTogetherSession Guest, FakeInternet Net) Party(NatMode nat, WatchRelay? hostRelay, WatchRelay? guestRelay, TimeSpan standBy)
	{
		var net = new FakeInternet();
		net.Stun("198.51.100.1");
		net.Stun("198.51.100.2");
		var timing = new PunchTiming { ProbeEvery = TimeSpan.FromMilliseconds(20), Window = TimeSpan.FromMilliseconds(300), Attempts = 2, Pause = TimeSpan.FromMilliseconds(20) };
		PunchService Service(string ip, int last) => new(() => true, () => "198.51.100.1:3478\n198.51.100.2:3478")
		{
			PortFactory = net.Nat(ip, nat).Open,
			LocalOverride = port => [new IPEndPoint(IPAddress.Parse($"192.168.1.{last}"), port)],
			HostTiming = timing,
			GuestTiming = timing with { Window = TimeSpan.FromMilliseconds(1500), Attempts = 1 },
			StunWithin = TimeSpan.FromSeconds(2),
		};
		return (new WatchTogetherSession(timer: false) { Punch = Service("203.0.113.10", 10), Relay = hostRelay },
			new WatchTogetherSession(timer: false) { Punch = Service("203.0.113.20", 20), Relay = guestRelay, RelayStandBy = standBy }, net);
	}

	/// <param name="oneClick">1.23: the invite is one made with the friend's name. Only such an invite says its maker comes to the room (the review's Minor 8).</param>
	internal static async Task ExchangeAsync(WatchTogetherSession host, WatchTogetherSession guest, bool oneClick = true)
	{
		Assert.Null(await host.HostPunchAsync("Sam", with: oneClick ? "Alex" : null));
		Assert.Null(await guest.JoinAsync(host.InviteCode!, "Alex", knownHost: oneClick ? "Sam" : null));
		Assert.Null(host.TakeAnswer(guest.AnswerCode!));
	}

	/// <summary>
	/// Waits for <paramref name="done"/>, ticking the parties meanwhile. 1.23.6: over as soon as it holds, and a wait that never holds fails here
	/// (it gave up after 250 naps and said nothing: the lines after it then failed for it, or passed on what was there).
	/// </summary>
	internal static async Task Until(Func<bool> done, params WatchTogetherSession[] sessions)
	{
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			foreach (var s in sessions)
			{
				s.Tick();
			}

			await Task.Delay(30);
		}

		Assert.True(done(), "what the test waits for never came (30 s)");
	}

	/// <summary>
	/// The party is over on this side and its last line is <paramref name="line"/>. 1.23.6: a party that ends writes that it is over, then its
	/// line (WatchTogetherSession.Leave, both under its lock); a test that waited for "over" alone and then read the line could look between
	/// the two, and saw a party over with the line it had before.
	/// </summary>
	internal static async Task Ended(WatchTogetherSession session, string line, params WatchTogetherSession[] ticking)
	{
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); (session.IsActive || session.Status != line) && waited.Elapsed < TimeSpan.FromSeconds(30);)
		{
			foreach (var s in ticking)
			{
				s.Tick();
			}

			await Task.Delay(30);
		}

		Assert.False(session.IsActive, "the party never ended (30 s)");
		Assert.Equal(line, session.Status);
	}

	internal sealed class FakePlayer : IWatchPlayer
	{
		private DateTimeOffset _at = DateTimeOffset.UtcNow;
		private TimeSpan _pos;
		public bool Paused { get; set; } = true;
		public double Speed { get; set; } = 1;
		public string? TitleKey => "tmdb:603";

		public TimeSpan Position
		{
			get => Paused ? _pos : _pos + (DateTimeOffset.UtcNow - _at) * Speed;
			set { _pos = value; _at = DateTimeOffset.UtcNow; }
		}

		public Task SeekAsync(TimeSpan position) { Position = position; return Task.CompletedTask; }

		public Task SetPausedAsync(bool paused) { Position = Position; Paused = paused; return Task.CompletedTask; }

		public Task SetSpeedAsync(double speed) { Position = Position; Speed = speed; return Task.CompletedTask; }
	}

	/// <summary>One room, as src/friends/room.js keeps it (its own tests cover the rest): two sides, "peer" and "gone", frames passed on.</summary>
	/// <summary>A socket whose network stops taking what is sent, when asked.</summary>
	internal sealed class Stalling(IRelaySocket inner, Func<bool> stalls) : IRelaySocket
	{
		public Task<string?> ReceiveAsync(CancellationToken cancel) => inner.ReceiveAsync(cancel);

		public Task SendAsync(string text, CancellationToken cancel) => stalls() ? Task.Delay(Timeout.Infinite, cancel) : inner.SendAsync(text, cancel);

		public void Dispose() => inner.Dispose();
	}

	internal sealed class Room // 1.23: WatchFlowTests' parties meet in it too
	{
		private readonly object _lock = new();
		private readonly Dictionary<string, Socket> _sides = [];

		public int Opened { get; private set; }
		public ConcurrentQueue<string> Seen { get; } = [];

		/// <summary>What is sent now reaches nobody.</summary>
		public bool Loses { get; set; }

		public int Live
		{
			get
			{
				lock (_lock)
				{
					return _sides.Count;
				}
			}
		}

		public WatchRelay Relay(TimeSpan? wait = null, RelayTiming? timing = null) =>
			new(() => true, () => null, () => null) { SocketFactory = OpenAsync, Timing = timing ?? Quick, WaitOverride = wait ?? TimeSpan.FromSeconds(10) };

		public Task<IRelaySocket> OpenAsync(string path, CancellationToken cancel)
		{
			var side = path.Split('/')[^1];
			lock (_lock)
			{
				Opened++;
				_sides.Remove(side, out var old);
				old?.Close();
				var made = new Socket(this, side);
				_sides[side] = made;
				if (_sides.Count == 2)
				{
					foreach (var s in _sides.Values)
					{
						s.Give("{\"r\":\"peer\"}");
					}
				}

				return Task.FromResult<IRelaySocket>(made);
			}
		}

		public void DropAll()
		{
			lock (_lock)
			{
				foreach (var s in _sides.Values)
				{
					s.Close();
				}

				_sides.Clear();
			}
		}

		private void Pass(Socket from, string text)
		{
			lock (_lock)
			{
				Seen.Enqueue(text);
				if (Loses)
				{
					return;
				}

				_sides.Values.FirstOrDefault(s => s != from)?.Give(text);
			}
		}

		private void Left(Socket socket)
		{
			lock (_lock)
			{
				if (_sides.GetValueOrDefault(socket.Side) == socket)
				{
					_sides.Remove(socket.Side);
					_sides.Values.FirstOrDefault()?.Give("{\"r\":\"gone\"}");
				}
			}
		}

		private sealed class Socket(Room room, string side) : IRelaySocket
		{
			private readonly Channel<string> _in = Channel.CreateUnbounded<string>();

			public string Side => side;

			public void Give(string text) => _in.Writer.TryWrite(text);

			public void Close() => _in.Writer.TryComplete();

			public async Task<string?> ReceiveAsync(CancellationToken cancel) =>
				await _in.Reader.WaitToReadAsync(cancel) && _in.Reader.TryRead(out var text) ? text : null;

			public Task SendAsync(string text, CancellationToken cancel)
			{
				Assert.InRange(text.Length, 1, RelayPeer.MaxFrame);
				room.Pass(this, text);
				return Task.CompletedTask;
			}

			public void Dispose()
			{
				Close();
				room.Left(this);
			}
		}
	}
}

/// <summary>What the room's socket refuses, with no relay running.</summary>
public sealed class RelaySocketTests
{
	[Fact]
	public async Task A_room_opens_over_https_only()
	{
		var me = InboxIdentity.Create("Sam");
		await Assert.ThrowsAsync<RelayRefusedException>(() => RelaySocket.OpenAsync(new Uri("http://relay.example"), RelayRoom.Path(new byte[16], true), me, DateTimeOffset.UtcNow, default));
	}
}

/// <summary>Friend sync and the room against the Worker itself, in Cloudflare's runtime on this PC. Opt-in (<see cref="InboxRelayFactAttribute"/>); loopback only.</summary>
[Trait("Category", "LiveTrending")] // 1.20.1: a class the release build leaves out, so it doesn't count as "not run"
public sealed class LiveRelayTests
{
	private static Uri Address => new Uri(Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!) is { IsLoopback: true } relay ? relay : throw new InvalidOperationException("loopback only");

	[InboxRelayFact]
	public async Task Two_devices_sync_a_place_and_a_list_and_turning_off_wipes_them()
	{
		using var http = new HttpClient();
		var (sam, alex) = (InboxIdentity.Create("Sam"), InboxIdentity.Create("Alex"));
		Social.Sync.FriendSync Make(InboxIdentity me, InboxAddress other) =>
			new(new(new InboxClient(http, Address, me, () => DateTimeOffset.UtcNow), me), me, () => [new(other, IsMine: true)], () => true, () => DateTimeOffset.UtcNow);
		var (one, two) = (Make(sam, alex.Me), Make(alex, sam.Me));
		await two.TickAsync(); // lets Sam in
		var film = new Social.Sync.WatchedTitle(new PackTitle(PackTitle.Movie, "Film", 2000, "603"));
		one.Record(new(film, 2590, 6000, false, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
		var id = one.CreateList("Movie night", [alex.Me]);
		one.WithLists(l => l[id].Add(film.Title, DateTimeOffset.UtcNow));
		Assert.Equal((3, InboxFailure.None), await Tick(one));
		Assert.Equal(InboxFailure.None, (await two.TickAsync()).Failure);
		Assert.Equal(2590, two.ResumeFor(film, TimeSpan.Zero, null)!.Entry.Position);
		Assert.Equal("Movie night", Assert.Single(two.Invitations).Name);
		Assert.Equal(Social.Sync.PresenceState.Online, two.PresenceOf(sam.Me).State);
		Assert.Equal(InboxFailure.None, await one.TurnOffAsync());

		var again = Make(alex, sam.Me);
		await again.TickAsync();
		Assert.Empty(again.HistoryOf(sam.Me).Entries);

		static async Task<(int, InboxFailure)> Tick(Social.Sync.FriendSync s)
		{
			var t = await s.TickAsync();
			return (t.Written, t.Failure);
		}
	}

	[InboxRelayFact]
	public async Task Two_ends_meet_in_a_real_room_and_a_third_key_is_refused()
	{
		var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
		WatchRelay Relay(string name)
		{
			var me = InboxIdentity.Create(name);
			return new WatchRelay(() => true, () => Address, () => me);
		}

		using var host = Relay("Sam").Host(secret, "Sam");
		using var guest = Relay("Alex").Guest(secret, "Alex", TimeSpan.Zero);
		LinkState? got = null;
		PingSample? ping = null;
		guest.HostState += s => got = s;
		guest.Pinged += p => ping = p;
		guest.Start();
		Assert.True(await host.AcceptAsync(new CancellationTokenSource(TimeSpan.FromSeconds(15)).Token));
		await WatchRelayTests.Until(() => guest.IsConnected);
		await host.SendStateAsync(new LinkState(7, true, 1, "tmdb:603", 8));
		await guest.PingAsync();
		await WatchRelayTests.Until(() => got is not null && ping is not null);
		Assert.Equal(new LinkState(7, true, 1, "tmdb:603", 8), got);
		Assert.True(ping!.Value.IsSane);

		using var third = Relay("Eve").Host(secret, "Eve");
		Assert.False(await third.AcceptAsync(new CancellationTokenSource(TimeSpan.FromSeconds(15)).Token));
		Assert.Equal(RelayText.Failed, third.EndReason);
	}
}
