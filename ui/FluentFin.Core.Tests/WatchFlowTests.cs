using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.Tests.Punch;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23 (one-click invites): two PCs in one process, each with its own friend inbox (over the stand-in relay's boxes), its own party and its own
/// flow, meeting in a made-up room. From Invite to both players in step with nothing copied, pasted or pressed but Invite and Join; and every way an
/// invite ends without a party.
/// </summary>
[Collection("DirectLinkStatics")]
public sealed partial class WatchFlowTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-watchflow-" + Guid.NewGuid().ToString("N"));
	private readonly FriendInboxAppTests.StandInRelay _relay = new();
	private readonly WatchRelayTests.Room _room = new();
	private readonly FakeInternet _net = new();
	private readonly List<Pc> _pcs = [];

	public WatchFlowTests()
	{
		_net.Stun("198.51.100.1");
		_net.Stun("198.51.100.2");
	}

	public void Dispose()
	{
		_locks.ForEach(l => l.Dispose());
		foreach (var pc in _pcs)
		{
			pc.Flow?.Dispose();
			pc.Session.Dispose();
			pc.Inbox.DisposeAsync().AsTask().GetAwaiter().GetResult();
		}

		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private sealed class Clock : TimeProvider
	{
		public TimeSpan Ahead { get; set; }

		public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Ahead;
	}

	private sealed class Titles(bool has) : IWatchTitles
	{
		public ConcurrentQueue<WatchTitleRef> Asked { get; } = [];

		public int Opened;

		public Task<FoundTitle?> FindAsync(WatchTitleRef title, CancellationToken cancellationToken = default)
		{
			Asked.Enqueue(title);
			return Task.FromResult(has ? new FoundTitle(new BaseItemDto { Id = Guid.NewGuid(), Name = "A name no test may see" }) : null);
		}

		public Task OpenAsync(FoundTitle found)
		{
			Interlocked.Increment(ref Opened);
			return Task.CompletedTask;
		}
	}

	private sealed class Pc
	{
		public required FriendInbox Inbox { get; init; }

		public required SocialStore Social { get; init; }

		public required WatchTogetherSession Session { get; init; }

		public WatchFlow? Flow { get; set; }

		public Clock Clock { get; } = new();

		public ConcurrentQueue<string> Said { get; } = [];

		/// <summary>Every line the party's status ever had.</summary>
		public ConcurrentQueue<string> Lines { get; } = [];

		public WatchRelayTests.FakePlayer Player { get; } = new();

		public Titles Titles { get; set; } = new(true);

		public bool CanShow { get; set; } = true;

		public string Link => FriendLink.ToNixieLink(Inbox.Book!.Me.Me);

		public InboxAddress Friend => Inbox.Recipients().Single();
	}

	/// <param name="nat">The router this PC is behind, with Direct link on; null: Direct link is off, and no address of this PC is ever looked up.</param>
	/// <param name="flow">False: a Nixie 1.22, which has the inbox and the codes and nothing of 1.23's.</param>
	private Pc Make(string name, NatMode? nat = null, bool relay = true, bool flow = true, RelayTiming? relayTiming = null)
	{
		var folder = Path.Combine(_dir, name);
		var social = new SocialStore(Path.Combine(folder, "social.json"), b => b, b => b);
		social.Identity(name).Dispose();
		var last = _pcs.Count + 10;
		var timing = new PunchTiming { ProbeEvery = TimeSpan.FromMilliseconds(20), Window = TimeSpan.FromMilliseconds(300), Attempts = 2, Pause = TimeSpan.FromMilliseconds(20) };
		var punch = new PunchService(() => nat is not null, () => "198.51.100.1:3478\n198.51.100.2:3478")
		{
			PortFactory = _net.Nat($"203.0.113.{last}", nat ?? NatMode.Symmetric).Open,
			LocalOverride = port => [new IPEndPoint(IPAddress.Parse($"192.168.1.{last}"), port)],
			HostTiming = timing,
			GuestTiming = timing with { Window = TimeSpan.FromMilliseconds(1500), Attempts = 1 },
			StunWithin = TimeSpan.FromSeconds(2),
		};
		Pc? made = null;
		var inbox = new FriendInbox(new FriendInboxAppTests.Memory(), social, new FileInboxStore(Path.Combine(folder, FileInboxStore.FileName), Flip, Flip), FriendInbox.ClaimFile(folder))
		{
			NewHttp = () => new HttpClient(new FullBoxes(this) { InnerHandler = _relay }, false),
			NewSocket = (_, me) => _relay.SocketFor(me.Me),
			Now = () => DateTimeOffset.UtcNow + (made?.Clock.Ahead ?? TimeSpan.Zero),
		};
		var pc = made = new Pc
		{
			Inbox = inbox,
			Social = social,
			Session = new WatchTogetherSession(null, timer: false) { Punch = punch, Relay = relay ? _room.Relay(timing: relayTiming) : null, RelayStandBy = TimeSpan.FromMilliseconds(50) },
		};
		pc.Session.Player = pc.Player;
		pc.Session.Changed += () => pc.Lines.Enqueue(pc.Session.Status);
		inbox.Said += (text, _) => pc.Said.Enqueue(text);
		if (flow)
		{
			pc.Flow = new WatchFlow(pc.Session, social, inbox) { CanShow = () => pc.CanShow, Titles = pc.Titles };
			pc.Flow.Said += pc.Said.Enqueue;
		}

		_pcs.Add(pc);
		return pc;
	}

	/// <summary>The box (its hash) that takes nothing more: the relay answers 429 with no wait, as it does for a full one. What is sent to it stays queued on the sender's PC.</summary>
	private string? _fullBox;

	private sealed class FullBoxes(WatchFlowTests test) : DelegatingHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
			request.Method == HttpMethod.Put && test._fullBox is { } full && request.RequestUri!.AbsolutePath.Split('/')[2] == full
				? Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests))
				: base.SendAsync(request, ct);
	}

	private static byte[] Flip(byte[] b) => [.. b.Select(x => (byte)(x ^ 0x5a))];

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	private static Task Ticking(Func<bool> done, params Pc[] pcs) => WatchRelayTests.Until(done, [.. pcs.Select(p => p.Session)]);

	/// <summary>
	/// 1.23.6: the party is over for <paramref name="pc"/> and its last line is <paramref name="line"/>. Waited for together: a party that ends writes
	/// that it is over, then its line, and a look between the two saw it over with the line it had ("Watching with Bob.", once in a loaded run).
	/// </summary>
	private static Task Ended(Pc pc, string line, params Pc[] ticking) => WatchRelayTests.Ended(pc.Session, line, [.. ticking.Select(p => p.Session)]);

	/// <summary>Both are in, and the host's line says so (the line follows the link by a moment).</summary>
	private static Task Together(Pc host, Pc guest) =>
		Ticking(() => host.Session.IsConnected && guest.Session.IsConnected && host.Session.Status.Contains("atching with"), host, guest);

	/// <summary>Sam and Bob have added each other, and both inboxes are connected.</summary>
	private async Task<(Pc Sam, Pc Bob)> Friends(Pc sam, Pc bob)
	{
		await sam.Inbox.SetEnabledAsync(true);
		Assert.True((await bob.Inbox.AcceptAsync(bob.Inbox.Ask(sam.Link))).Added);
		await Until(() => sam.Inbox.Book!.Asking().Count == 1);
		Assert.True((await sam.Inbox.AcceptAsync(sam.Inbox.Book!.Asking().Single())).Added);
		await Until(() => bob.Inbox.Recipients().Count == 1 && sam.Inbox.Recipients().Count == 1);
		await Until(() => sam.Inbox.State == InboxLiveState.Live && bob.Inbox.State == InboxLiveState.Live);
		while (sam.Said.TryDequeue(out _) || bob.Said.TryDequeue(out _))
		{
			// "Bob wants to add you": not what these tests look at
		}

		return (sam, bob);
	}

	private static readonly WatchTitleRef Film = new(false, "tmdb:603,imdb:tt0133093");

	private static async Task InStep(Pc host, Pc guest)
	{
		host.Player.Paused = false;
		host.Player.Position = TimeSpan.FromMinutes(40);
		await Ticking(() => !guest.Player.Paused && guest.Player.Position > TimeSpan.FromMinutes(39), host, guest);
		Assert.False(guest.Player.Paused);
		Assert.InRange((guest.Player.Position - host.Player.Position).TotalSeconds, -2, 2);
	}

	/// <summary>No line of a one-click party asks for anything to be copied, pasted or typed, or names how the PCs connect.</summary>
	private static void NoRouterWords(params Pc[] pcs)
	{
		foreach (var line in pcs.SelectMany(p => p.Lines.Concat(p.Said)))
		{
			Assert.DoesNotMatch("(?i)paste|copy|answer|address|port|STUN|router|relay|code|Open Watch together", line);
		}
	}

	// ---- from Invite to in step

	[Fact]
	public async Task With_direct_link_off_invite_and_join_are_all_it_takes_and_the_party_is_in_the_room()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, Film));
		Assert.StartsWith("Waiting for Bob to join…", sam.Session.Status);
		var code = sam.Session.InviteCode!;
		await Until(() => bob.Flow!.Pending is not null);
		var card = bob.Flow!.Pending!;
		Assert.Equal(("Sam invites you to watch together.", "", "Join Sam's watch party"), (card.Text, card.Detail, card.JoinName));
		await Task.Delay(200);
		Assert.False(bob.Session.IsActive); // never joined by itself
		await Until(() => _room.Live == 1);
		Assert.Equal(1, _room.Live); // only the host waits there

		Assert.Null(await bob.Flow.JoinAsync());
		await Together(sam, bob);
		Assert.Equal("Watching with Bob.", sam.Session.Status);
		await InStep(sam, bob);
		Assert.Contains("Sam", bob.Session.Status);
		Assert.Equal((WatchFlow.RelayedLine, WatchFlow.RelayedLine), (sam.Flow.Route, bob.Flow.Route));
		Assert.Equal(("Watching with Bob", "Watching with Sam"), (sam.Session.ChipText, bob.Session.ChipText));
		Assert.Null(bob.Flow.Pending);
		Assert.Equal(1, bob.Titles.Opened); // the title Sam picked, in Bob's library
		Assert.Equal(Film, bob.Titles.Asked.Single());

		// what the relay carried: nothing it can read (the room's frames, and the boxes' packs)
		Assert.Equal(0, _net.OpenPorts); // no address of either PC was ever looked up
		// looked for as they would stand in plain text, with their quotes and colons: three letters alone turn up in random base64 once in a few runs
		Assert.NotEmpty(_room.Seen);
		Assert.DoesNotContain(_room.Seen, f => f.Contains("tmdb:") || f.Contains("tt0133093") || f.Contains("\"Sam\"") || f.Contains("\"Bob\"") || f.Contains("paused"));
		Assert.All(_room.Seen, f => Assert.Matches(@"^(H\.|S\.\d+\.)[A-Za-z0-9_-]+$", f)); // every frame is a sealed one: a hello, or a counted frame
		Assert.DoesNotContain(_relay.Taken, p => p.Body.Contains("tmdb:") || p.Body.Contains("tt0133093") || p.Body.Contains(WatchInvite.Prefix) || p.Body.Contains(code[WatchInvite.Prefix.Length..][..40]) || p.Body.Contains("\"Sam\""));
		NoRouterWords(sam, bob);

		// Leave tells the other side why
		bob.Session.Leave(null);
		await Ended(sam, "The watch party ended: Bob left.", sam);
	}

	/// <summary>The room has no goodbye of its own (its "gone" is the relay's word, and ends nothing): the one who leaves says so under the party's keys.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Leaving_a_party_in_the_room_tells_the_friend_at_once_not_after_the_silence(bool hostLeaves)
	{
		var real = new RelayTiming(); // 45 s of silence before a friend counts as lost
		var (sam, bob) = await Friends(Make("Sam", relayTiming: real), Make("Bob", relayTiming: real));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Null(await bob.Flow!.JoinAsync());
		await Together(sam, bob);
		var (leaves, stays) = hostLeaves ? (sam, bob) : (bob, sam);
		leaves.Session.Leave(null);
		Assert.Equal("You left the watch party.", leaves.Session.Status); // its own Leave: over as the call returns
		await Ended(stays, $"The watch party ended: {(hostLeaves ? "Sam" : "Bob")} left.", stays);
		Assert.DoesNotContain(_room.Seen, f => f.Contains("\"bye\"") || f.Contains('{')); // sealed like every frame (the word in quotes: three letters alone turn up in base64 by chance)
	}

	[Fact]
	public async Task A_direct_link_that_cannot_be_made_falls_back_to_the_room_by_itself()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.Symmetric), Make("Bob", NatMode.Symmetric));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, Film));
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Null(await bob.Flow!.JoinAsync()); // the answer goes back, is taken, the punch fails, both go to the room: no press between
		await Together(sam, bob);
		Assert.True(sam.Session.IsRelayed && bob.Session.IsRelayed);
		Assert.Equal("Watching with Bob.", sam.Session.Status);
		Assert.Equal(WatchFlow.RelayedLine, sam.Flow.Route);
		await InStep(sam, bob);
		Assert.Null(sam.Inbox.WaitingAnswer); // used, not left for a screen
		NoRouterWords(sam, bob);
	}

	[Fact]
	public async Task A_direct_link_that_works_is_used_and_the_room_is_never_opened()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted));
		bob.Session.RelayStandBy = TimeSpan.FromSeconds(30);
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Null(await bob.Flow!.JoinAsync());
		await Together(sam, bob);
		Assert.Equal((WatchFlow.DirectLine, WatchFlow.DirectLine, 0), (sam.Flow.Route, bob.Flow.Route, _room.Opened));
		await InStep(sam, bob);
		Assert.Equal(0, bob.Titles.Opened); // no title was picked
		NoRouterWords(sam, bob);
	}

	[Fact]
	public async Task A_friend_with_direct_link_off_comes_through_the_room_and_the_host_follows()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		var ports = _net.OpenPorts; // the host's one
		Assert.Null(await bob.Flow!.JoinAsync());
		Assert.Equal(ports, _net.OpenPorts); // Bob's Direct link is off: nothing of his was looked up, no answer made
		await Together(sam, bob);
		Assert.True(sam.Session.IsRelayed && bob.Session.IsRelayed);
		await InStep(sam, bob);
		NoRouterWords(sam, bob);
	}

	/// <summary>Both orders: the friend answers while the host's invite screen is open, and after it was closed.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task The_answer_is_taken_whether_or_not_the_hosts_screen_is_open(bool open)
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted));
		var screen = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		try
		{
			Assert.Equal((true, true, "Invite Bob to watch together", false), (screen.ShowInvite, screen.CanInvite, screen.InviteName, screen.AdvancedOpen));
			await screen.InviteCommand.ExecuteAsync(null);
			Assert.Equal(("", "Waiting for Bob to join…", false), (screen.Notice, screen.Status, screen.ShowInvite));
			if (!open)
			{
				screen.Dispose(); // the window is closed: the party and its invite go on
			}

			await Until(() => bob.Flow!.Pending is not null);
			Assert.Null(await bob.Flow!.JoinAsync());
			await Together(sam, bob);
			Assert.True(sam.Session.IsConnected && bob.Session.IsConnected);
			Assert.Equal(("", ""), (screen.AnswerText, screen.FromInbox)); // nothing was put in a box for the host to press
			Assert.DoesNotContain(sam.Said, s => s.Contains("answered your invite"));
			if (open)
			{
				Assert.Equal((WatchFlow.DirectLine, true, false, false), (screen.Route, screen.IsActive, screen.AdvancedOpen, screen.ShowAdvanced)); // nothing of a code is this party's to handle
			}
		}
		finally
		{
			screen.Dispose();
		}
	}

	// ---- an invite that ends without a party

	[Fact]
	public async Task Not_now_ends_the_hosts_wait_in_words_and_joins_nothing()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		bob.Flow!.NotNow();
		Assert.Null(bob.Flow.Pending);
		await Until(() => !sam.Session.IsActive);
		Assert.Equal(("Bob can't join right now.", false, false), (sam.Session.Status, sam.Session.IsActive, bob.Session.IsActive));
		await Until(() => _room.Live == 0);
		Assert.Equal(0, _room.Live);
		Assert.Null(bob.Inbox.WaitingInvite);
		Assert.Equal(GoneOrNull(), await bob.Flow.JoinAsync()); // a late Join has nothing to join

		static string GoneOrNull() => WatchFlow.GoneText;
	}

	[Fact]
	public async Task An_invite_that_ran_out_has_no_card_cannot_be_joined_and_the_host_is_told()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);

		bob.Clock.Ahead = WatchInvite.PunchLifetime + TimeSpan.FromSeconds(5);
		bob.Flow!.Look(); // the card's own timer does this
		Assert.Null(bob.Flow.Pending);
		Assert.Equal((WatchFlow.GoneText, false), (await bob.Flow.JoinAsync(), bob.Session.IsActive));

		using var later = new WatchTogetherSession(sam.Clock, timer: false) { Relay = _room.Relay() };
		Assert.Null(later.HostRoom("Sam", with: "Bob"));
		sam.Clock.Ahead = WatchInvite.PunchLifetime + TimeSpan.FromSeconds(5);
		later.Tick();
		Assert.Equal(("Bob didn't join before the invite ran out. " + PartyText.RoomNeeds, false), (later.Status, later.IsActive));
	}

	/// <summary>
	/// 1.23 (the memory review's m5): the card's timer waits an hour at most, and was set once per invite. An invite that says it lasts three
	/// hours (the date is its maker's word) kept its card after its end, until something else made Nixie look.
	/// </summary>
	[Fact]
	public async Task The_cards_timer_is_set_again_while_a_long_invite_is_good_and_the_card_goes_at_its_end()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		var invite = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow) with { ExpiresAt = DateTimeOffset.UtcNow.AddHours(3) };
		Assert.True(sam.Inbox.TrySendWatch(sam.Friend, invite.ToCode()));
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Equal((TimeSpan.FromHours(1), 1), (bob.Flow!.ExpiryIn, bob.Flow.ExpirySet));

		bob.Clock.Ahead = TimeSpan.FromHours(1);
		bob.Flow.ExpiryCame(); // the timer's call
		Assert.NotNull(bob.Flow.Pending);
		Assert.Equal((TimeSpan.FromHours(1), 2), (bob.Flow.ExpiryIn, bob.Flow.ExpirySet));

		bob.Clock.Ahead = TimeSpan.FromMinutes(150);
		bob.Flow.ExpiryCame();
		Assert.NotNull(bob.Flow.Pending);
		Assert.Equal(3, bob.Flow.ExpirySet);
		Assert.InRange(bob.Flow.ExpiryIn!.Value, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(31)); // to the invite's own end now

		bob.Clock.Ahead = TimeSpan.FromHours(3) + TimeSpan.FromSeconds(2);
		bob.Flow.ExpiryCame();
		Assert.Null(bob.Flow.Pending);
		Assert.Equal((null, 3), (bob.Flow.ExpiryIn, bob.Flow.ExpirySet)); // no card, no timer
		Assert.Equal(WatchFlow.GoneText, await bob.Flow.JoinAsync());
	}

	/// <summary>
	/// 1.23 (the security review's S1): a plain invite names an address its maker typed. From a friend added on both sides it got the one-click card,
	/// and Join dialed whatever host and port it said (this PC itself, a device on its network), unencrypted, with Direct link off. No card now; Join
	/// has nothing to join; it waits under "Connect another way", where the address is seen, as in 1.22.
	/// </summary>
	[Fact]
	public async Task A_friends_invite_that_names_a_typed_address_gets_no_card_and_Join_dials_nothing()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
		listener.Start();
		var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
		var plain = WatchInvite.Create("127.0.0.1", port, "Sam", DateTimeOffset.UtcNow);
		Assert.False(plain.IsRoom || plain.IsPunch);
		Assert.False(WatchFlow.IsCardKind(plain));
		Assert.True(sam.Inbox.TrySendWatch(sam.Friend, plain.ToCode()));
		await Until(() => bob.Inbox.WaitingInvites.Count > 0); // it came, from a friend added on both sides
		Assert.True(bob.Inbox.IsMutual(bob.Inbox.WaitingInvites[0].From));

		bob.Flow!.Look();
		Assert.Null(bob.Flow.Pending);
		Assert.False(bob.Flow.HasCard(bob.Inbox.WaitingInvites[0]));
		Assert.Equal(WatchFlow.GoneText, await bob.Flow.JoinAsync());
		await Task.Delay(400);
		Assert.False(listener.Pending(), "nothing dialed the address in the invite");
		Assert.False(bob.Session.IsActive, Show(bob));

		// it is still there for "Connect another way": filled into the box, where the person sees it and chooses
		using var screen = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox, bob.Flow);
		Assert.Equal(plain.ToCode(), screen.JoinText);
		Assert.False(listener.Pending());
		// and it says, before Join, where that connects and that the friend sees this PC's IP address (loopback is not let off)
		Assert.True(screen.HasJoinAddress);
		Assert.Equal($"This invite connects directly to 127.0.0.1:{port}, not through the relay. Sam will see your IP address.", screen.JoinAddress);
		Assert.Contains("Sam sent this invite.", screen.FromInbox);
		Assert.False(bob.Session.IsActive, Show(bob));
		// a friend's one-click invite beside it gets its card, and no such line
		using var room = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow) { JoinText = WatchInvite.CreateRoom("Bob", DateTimeOffset.UtcNow).ToCode() };
		Assert.False(room.HasJoinAddress);

		// the kinds Nixie connects by itself still get the card
		Assert.True(WatchFlow.IsCardKind(WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow)));
		Assert.True(WatchFlow.IsCardKind(WatchInvite.CreatePunch(["203.0.113.7:4000"], "Sam", DateTimeOffset.UtcNow)));
	}

	[Fact]
	public async Task An_invite_from_a_friend_who_was_removed_since_is_gone()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		Assert.True(bob.Inbox.Book!.Remove(bob.Friend));
		await Until(() => bob.Flow!.Pending is null);
		Assert.Null(bob.Flow!.Pending);
		Assert.Equal((WatchFlow.GoneText, false), (await bob.Flow.JoinAsync(), bob.Session.IsActive));
		Assert.Equal(1, _room.Opened); // the host's; Bob's Nixie opened nothing

		// and the other way: nobody is invited who isn't a friend on both sides any more
		Assert.Contains("Sam isn't on your friends list any more", await bob.Flow.InviteAsync(sam.Inbox.Book!.Me.Me) ?? "");
		Assert.False(bob.Session.IsActive);
	}

	[Fact]
	public async Task An_invite_taken_back_takes_its_card_away()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		sam.Session.Leave(null);
		await Until(() => bob.Flow!.Pending is null);
		Assert.Null(bob.Flow!.Pending);
		Assert.Contains("Sam took the invite back.", bob.Said);
		Assert.Equal(WatchFlow.GoneText, await bob.Flow.JoinAsync());
	}

	[Fact]
	public async Task An_invite_during_a_film_waits_and_one_that_ran_out_behind_it_is_said_once()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		bob.CanShow = false; // a film plays
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Inbox.WaitingInvite is not null);
		await Task.Delay(100);
		Assert.Null(bob.Flow!.Pending);
		Assert.Empty(bob.Said); // nothing over the film

		bob.CanShow = true; // the film is over
		bob.Flow.Look();
		Assert.Equal("Sam invites you to watch together.", bob.Flow.Pending?.Text);

		bob.CanShow = false; // another film; the invite runs out behind it
		bob.Flow.Look();
		Assert.Null(bob.Flow.Pending);
		bob.Clock.Ahead = WatchInvite.PunchLifetime + TimeSpan.FromSeconds(5);
		bob.Flow.Look();
		Assert.Empty(bob.Said);
		bob.CanShow = true;
		bob.Flow.Look();
		bob.Flow.Look();
		Assert.Empty(bob.Said); // it was seen before that film: nothing was missed

		// one that was never seen
		bob.Clock.Ahead = TimeSpan.Zero;
		bob.CanShow = false;
		sam.Session.Leave(null);
		using var again = new WatchTogetherSession(sam.Clock, timer: false) { Relay = _room.Relay() };
		Assert.Null(again.HostRoom("Sam", with: "Bob"));
		Assert.True(sam.Inbox.TrySendWatch(sam.Friend, again.InviteCode!));
		await Until(() => bob.Inbox.WaitingInvite?.WatchCode == again.InviteCode);
		bob.Flow.Look();
		bob.Clock.Ahead = WatchInvite.PunchLifetime + TimeSpan.FromSeconds(5);
		bob.Flow.Look();
		bob.CanShow = true;
		bob.Flow.Look();
		bob.Flow.Look();
		Assert.Equal("Sam invited you to watch together while Nixie was busy. That invite ran out.", Assert.Single(bob.Said));
	}

	[Fact]
	public async Task A_title_this_library_does_not_have_is_said_plainly_and_never_named()
	{
		var bobPc = Make("Bob");
		bobPc.Flow!.Titles = bobPc.Titles = new Titles(false);
		var (sam, bob) = await Friends(Make("Sam"), bobPc);
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, new WatchTitleRef(true, "tvdb:349232", "tvdb:81189,tmdb:1396", 2, 5)));
		await Until(() => bob.Flow!.Pending is { Detail.Length: > 0 });
		var card = bob.Flow!.Pending!;
		Assert.Equal(("Sam invites you to watch together.", WatchFlow.TitleMissingText), (card.Text, card.Detail));
		Assert.Equal(new WatchTitleRef(true, "tvdb:349232", "tvdb:81189,tmdb:1396", 2, 5), bob.Titles.Asked.Single());
		Assert.Null(await bob.Flow.JoinAsync()); // the party still works
		await Together(sam, bob);
		Assert.Equal((true, 0), (bob.Session.IsConnected, bob.Titles.Opened));
	}

	// ---- beside Nixie 1.22

	/// <summary>A friend on 1.22 gets a 1.23 host's direct invite as before (filled in, Join, Send), and the host's side needs no paste.</summary>
	[Fact]
	public async Task A_friend_on_1_22_still_joins_a_direct_invite_the_old_way()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted, relay: false, flow: false));
		using var old = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox); // 1.22's screen
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, Film));
		await Until(() => old.JoinText.Length > 0);
		Assert.Contains("Sam invites you to watch together. Open Watch together to join.", bob.Said); // 1.22's line
		Assert.Equal("Sam sent this invite. Press Join to watch with them.", old.FromInbox);
		await old.JoinCommand.ExecuteAsync(null);
		Assert.Equal(("", true), (old.Notice, old.HasAnswer));
		old.SendToFriendCommand.Execute(null);
		await Together(sam, bob);
		Assert.Equal(("Watching with Bob.", WatchFlow.DirectLine), (sam.Session.Status, sam.Flow.Route));
		await InStep(sam, bob);
	}

	/// <summary>The codes people still paste on 1.23, under "Connect another way": as 1.22 made and read them.</summary>
	[Fact]
	public async Task The_pasted_way_works_as_before_beside_the_one_click_one()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted));
		using var host = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		using var guest = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox, bob.Flow);
		await host.CreateDirectInviteCommand.ExecuteAsync(null);
		Assert.Equal((true, true, false, "Send the invite to your friend. Paste their answer here."), (host.HasInvite, host.AwaitingAnswer, sam.Flow!.HostsOneClick, host.Status));
		guest.JoinText = host.InviteCode;
		await guest.JoinCommand.ExecuteAsync(null);
		Assert.True(guest.HasJoinQuestion); // a pasted code is asked about, as before: only the inbox knows who sealed one
		await guest.JoinAnywayCommand.ExecuteAsync(null);
		Assert.True(guest.HasAnswer);
		host.AnswerText = guest.AnswerCode;
		host.TakeAnswerCommand.Execute(null);
		await Together(sam, bob);
		Assert.Equal(("Bob is watching with you.", false), (sam.Session.Status, sam.Session.IsOneClick));
		Assert.Null(bob.Flow!.Pending);

		// a party made with codes is found where the codes are
		using var reopened = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		Assert.True(reopened.AdvancedOpen && reopened.ShowAdvanced);
	}

	[Fact]
	public void Every_invite_1_22_could_read_is_written_as_1_22_wrote_it_and_the_rooms_is_one_it_refuses()
	{
		using var me = SocialIdentity.Create("Sam");
		static JsonElement Wire(string code) => JsonDocument.Parse(Base64Url.TryDecode(code[WatchInvite.Prefix.Length..])!).RootElement;
		static string[] Names(string code) => [.. Wire(code).EnumerateObject().Select(p => p.Name)];
		string[] old = ["h", "p", "s", "e", "n", "f", "g", "c"];

		var plain = WatchInvite.Create("192.0.2.10", 47820, "Sam", DateTimeOffset.UtcNow).Signed(me);
		Assert.Equal(old, Names(plain.ToCode()));
		var punch = WatchInvite.CreatePunch(["203.0.113.5:50000"], "Sam", DateTimeOffset.UtcNow).Signed(me);
		Assert.Equal(old, Names(punch.ToCode()));

		// a title is one more field, outside the signed bytes: 1.22 ignores it and still knows who signed
		var titled = WatchInvite.TryParse((punch with { Title = Film.ToText() }).ToCode())!;
		Assert.Equal((Film.ToText(), true, false), (titled.Title, titled.IsPunch, titled.IsRoom));
		Assert.Equal(me.Me.Id, titled.Signer()?.Id);
		Assert.Equal([.. old, "t"], Names(titled.ToCode()));
		Assert.Null(WatchInvite.TryParse((punch with { Title = "m;<script>" }).ToCode())!.Title);

		// the room's invite: the placeholder port and no addresses, which 1.19 to 1.22 read as "isn't a watch invite" (a port under 1024 without candidates)
		var room = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow).Signed(me);
		var wire = Wire(room.ToCode());
		Assert.Equal((1, JsonValueKind.Null, "room", WatchInvite.RoomHost), (wire.GetProperty("p").GetInt32(), wire.GetProperty("c").ValueKind, wire.GetProperty("m").GetString(), wire.GetProperty("h").GetString()));
		var read = WatchInvite.TryParse(room.ToCode())!;
		Assert.Equal((true, false, me.Me.Id), (read.IsRoom, read.IsPunch, read.Signer()?.Id));

		// and the mark alone opens no door: a real port is still needed for anything that is dialed
		static string Code(object wire) => WatchInvite.Prefix + Base64Url.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(wire)));
		var secret = Convert.ToBase64String(new byte[16]);
		Assert.Null(WatchInvite.TryParse(Code(new { h = "192.0.2.10", p = 1, s = secret, e = 4102444800, n = "Eve", m = "room" })));
		Assert.Null(WatchInvite.TryParse(Code(new { h = "192.0.2.10", p = 80, s = secret, e = 4102444800, n = "Eve" })));
		Assert.False(WatchInvite.TryParse(Code(new { h = "192.0.2.10", p = 47820, s = secret, e = 4102444800, n = "Eve", m = "room" }))!.IsRoom);
	}

	[Fact]
	public void A_note_is_sealed_as_its_own_kind_and_only_a_whole_one_is_read()
	{
		var (sam, bob) = (InboxIdentity.Create("Sam"), InboxIdentity.Create("Bob"));
		var invite = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow);
		var note = WatchNote.About(invite, WatchNote.NotNow);
		var text = SealedPack.SealNote(note, bob, sam.Me)!;
		Assert.StartsWith(SealedPack.Prefix, text);
		Assert.Equal(SealedPack.KindNote, SealedPack.Unseal(text, sam)!.Kind); // 4: Nixie 1.21 and 1.22 open kinds 1 and 2 only
		var opened = SealedPack.Open(text, sam, [bob.Me]);
		Assert.Equal(note, opened.Note);
		Assert.Null(opened.Pack);
		Assert.Null(opened.WatchCode);
		Assert.True(opened.Note!.IsAbout(invite));
		Assert.False(opened.Note.IsAbout(WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow)));
		Assert.True(SealedPack.Open(text, sam, []).IsUnknownSender); // a stranger's is dropped like any pack

		Assert.Null(SealedPack.SealNote(new WatchNote("shout", note.Invite), bob, sam.Me));
		Assert.Null(SealedPack.SealNote(new WatchNote(WatchNote.Off, "not-an-id"), bob, sam.Me));
		Assert.Null(SealedPack.SealNote(note with { Version = 2 }, bob, sam.Me));
		foreach (var json in (string[])["{\"w\":\"no\"}", "{\"w\":\"sing\",\"i\":\"" + note.Invite + "\"}", "{\"w\":\"no\",\"i\":\"" + note.Invite + "\",\"v\":9}", "[]", "x"])
		{
			Assert.False(SealedPack.Open(SealedPack.SealBytes(SealedPack.KindNote, Encoding.UTF8.GetBytes(json), bob, sam.Me, null, null), sam, [bob.Me]).IsOk);
		}
	}

	[Fact]
	public async Task A_title_is_its_shared_ids_and_nothing_else()
	{
		Assert.Equal("m;tmdb:603,imdb:tt0133093", Film.ToText());
		Assert.Equal(Film, WatchTitleRef.TryParse(Film.ToText()));
		var episode = new WatchTitleRef(true, null, "tvdb:81189", 2, 5);
		Assert.Equal("e;-;tvdb:81189;2;5", episode.ToText());
		Assert.Equal(episode, WatchTitleRef.TryParse(episode.ToText()));
		foreach (var junk in (string?[])[null, "", "m;", "m;name:Heat", "x;tmdb:1", "e;-;-;1;1", "m;tmdb:../../x", "m;tmdb:" + new string('1', 300), "e;tmdb:1;tmdb:2;1"])
		{
			Assert.Null(WatchTitleRef.TryParse(junk));
		}

		var show = Guid.NewGuid();
		Task<BaseItemDto?> Read(Guid id) => Task.FromResult<BaseItemDto?>(id == show ? Dto(BaseItemDto_Type.Series, ("Tvdb", "81189")) : null);
		Assert.Equal(new WatchTitleRef(false, "tmdb:603"), await WatchTitleRef.OfAsync(Dto(BaseItemDto_Type.Movie, ("Tmdb", "603")), Read));
		var dto = Dto(BaseItemDto_Type.Episode, ("Tvdb", "349232"));
		(dto.SeriesId, dto.ParentIndexNumber, dto.IndexNumber) = (show, 2, 5);
		var made = await WatchTitleRef.OfAsync(dto, Read);
		Assert.Equal(new WatchTitleRef(true, "tvdb:349232", "tvdb:81189", 2, 5), made);
		Assert.DoesNotContain("Secret name", made!.ToText());
		Assert.Null(await WatchTitleRef.OfAsync(Dto(BaseItemDto_Type.Movie), Read)); // no shared id: no title in the invite
		Assert.Null(await WatchTitleRef.OfAsync(Dto(BaseItemDto_Type.Series, ("Tvdb", "81189")), Read));
		Assert.Null(await WatchTitleRef.OfAsync(null, Read));

		static BaseItemDto Dto(BaseItemDto_Type type, params (string Key, string Id)[] ids)
		{
			var dto = new BaseItemDto { Id = Guid.NewGuid(), Type = type, Name = "Secret name", ProviderIds = new BaseItemDto_ProviderIds() };
			foreach (var (key, id) in ids)
			{
				dto.ProviderIds.AdditionalData[key] = id;
			}

			return dto;
		}
	}

	/// <summary>The app's relay: the friend inbox's switch is its switch, and a setting with no screen (WatchRelay) can keep the room off with the inbox on.</summary>
	[Fact]
	public async Task The_relay_is_on_only_while_the_friend_inbox_is_and_its_own_setting_allows()
	{
		var folder = Path.Combine(_dir, "Switch");
		var settings = new FriendInboxAppTests.Memory();
		var social = new SocialStore(Path.Combine(folder, "social.json"), b => b, b => b);
		social.Identity("Sam").Dispose();
		await using var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(folder, FileInboxStore.FileName), Flip, Flip), FriendInbox.ClaimFile(folder))
		{
			NewHttp = () => new HttpClient(_relay, false),
			NewSocket = (_, me) => _relay.SocketFor(me.Me),
		};
		var relay = WatchRelay.FromInbox(inbox, settings);
		using var session = new WatchTogetherSession(null, timer: false) { Relay = relay };
		using var flow = new WatchFlow(session, social, inbox);
		Assert.False(relay.CanUse); // the inbox is off: no room, and nothing was asked of anybody
		Assert.Equal((RelayText.NeedsInboxToInvite, 0), (session.HostRoom("Sam"), _relay.Calls));
		Assert.Equal(WatchFlow.InboxOffText, await flow.InviteAsync(InboxIdentity.Create("Bob").Me));

		await inbox.SetEnabledAsync(true);
		Assert.True(relay.CanUse);
		settings.SaveSetting(SettingKeys.WatchRelay, false);
		Assert.False(relay.CanUse);
		Assert.Equal(RelayText.NeedsInboxToInvite, session.HostRoom("Sam"));
		settings.SaveSetting(SettingKeys.WatchRelay, true);
		Assert.True(relay.CanUse);

		await inbox.SetEnabledAsync(false);
		Assert.False(relay.CanUse);
	}

	// ---- the player and the window

	[Fact]
	public async Task The_players_chip_says_who_the_party_is_with_and_goes_when_it_ends()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		var (host, guest) = (new ConcurrentQueue<string>(), new ConcurrentQueue<string>());
		using (new WatchPlayerLine(sam.Session, _ => { }, host.Enqueue))
		using (new WatchPlayerLine(bob.Session, _ => { }, guest.Enqueue))
		{
			Assert.Empty(host); // no party: no chip
			Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
			await Until(() => bob.Flow!.Pending is not null);
			Assert.Null(await bob.Flow!.JoinAsync());
			await Together(sam, bob);
			await Until(() => host.Count == 2 && guest.Count == 2);
			Assert.Equal(["Waiting for Bob", "Watching with Bob"], host);
			Assert.Equal(["Connecting to Sam", "Watching with Sam"], guest);

			sam.Session.Leave(null); // Leave on the chip: the party ends on both sides, each is told why, and both chips go
			await Ended(bob, "The watch party ended: Sam left.", bob);
			await Until(() => host.Count == 3 && guest.Count == 3);
			Assert.Equal(("", ""), (host.Last(), guest.Last()));
			Assert.Equal("You left the watch party.", sam.Session.Status);
		}

		// a party joined before the player opened has its chip at once; leaving the player takes the chip, not the party
		Assert.Null(await sam.Flow.InviteAsync(sam.Friend));
		var late = new ConcurrentQueue<string>();
		var line = new WatchPlayerLine(sam.Session, _ => { }, late.Enqueue);
		Assert.Equal(["Waiting for Bob"], late);
		line.Dispose();
		Assert.Equal(("", true), (late.Last(), sam.Session.IsActive));
	}

	[Fact]
	public void A_notice_with_buttons_and_no_undo_is_reached_from_the_bottom_row_and_owns_no_undo_key()
	{
		var notices = new UndoNotices();
		var (owner, took) = (new object(), 0);
		bool Take()
		{
			took++;
			return true;
		}

		notices.Show(owner, new object(), null, Take);
		Assert.False(notices.Enter(null)); // words only, as before 1.23: nothing to go to
		notices.Show(owner, new object(), null, Take, reachable: true); // the watch invite's card: Join, Not now
		Assert.True(notices.Enter("the row"));
		Assert.Equal(1, took);
		Assert.Equal("the row", notices.CameFrom);
		Assert.Null(notices.Newest);
		Assert.False(notices.UndoNewest()); // Ctrl+Z and X never answer an invite

		// with a change's notice above it, Undo is that one's and Down goes to the newest
		var (other, undone) = (new object(), 0);
		notices.Show(other, new object(), () =>
		{
			undone++;
			return Task.CompletedTask;
		}, () => false);
		Assert.True(notices.UndoNewest());
		Assert.Equal(1, undone);
		Assert.True(notices.BottomOf(other) > notices.BottomOf(owner) - 0.5); // never in the same spot once measured
		notices.Measured(owner, 100);
		Assert.Equal(UndoNotices.Base + 100 + UndoNotices.Gap, notices.BottomOf(other));
	}

	// ---- the screen

	/// <summary>Opened for Bob, from a title, with Friends off: turning it on there goes on with that invite, to him and with that title.</summary>
	[Fact]
	public async Task Turning_Friends_on_in_the_screen_keeps_the_invite_being_made()
	{
		var (sam, bob, alex) = (Make("Sam"), Make("Bob"), Make("Alex"));
		await Befriend(sam, alex); // first in the list: whoever comes first isn't who gets it
		await Befriend(sam, bob);
		await sam.Inbox.SetEnabledAsync(false);
		using var screen = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		screen.Prepare(bob.Inbox.Book!.Me.Me.Id, Task.FromResult<WatchTitleRef?>(Film));
		Assert.Equal((true, null, ""), (screen.ShowInboxOff, screen.InviteTo?.Label, screen.Notice));

		await screen.TurnOnInboxCommand.ExecuteAsync(null);
		Assert.Equal((false, "Bob", true, ""), (screen.ShowInboxOff, screen.InviteTo?.Label, screen.CanInvite, screen.Notice));
		await screen.InviteCommand.ExecuteAsync(null);
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Equal(Film, bob.Titles.Asked.Single());
	}

	[Fact]
	public async Task The_screen_says_what_is_missing_and_the_switch_is_one_press()
	{
		var (sam, bob) = (Make("Sam"), Make("Bob"));
		using var screen = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		Assert.Equal((true, false, false, false, false), (screen.ShowInboxOff, screen.ShowInvite, screen.ShowNoFriends, screen.CanInvite, screen.ShowRelayFacts));
		Assert.Equal((WatchFlow.InboxOffText, FriendsSwitch.ShortText, FriendsSwitch.DetailsText), (screen.InboxOffText, screen.WhatInboxDoes, screen.FriendsDetails));
		Assert.Equal(0, _relay.Calls); // off: nothing was contacted by opening the screen

		await screen.TurnOnInboxCommand.ExecuteAsync(null);
		Assert.Equal((false, false, true, WatchFlow.NoFriendsText), (screen.ShowInboxOff, screen.ShowInvite, screen.ShowNoFriends, screen.NoFriendsText));

		await Friends(sam, bob);
		await Until(() => screen.ShowInvite);
		Assert.Equal((true, "Bob", "Invite Bob to watch together", true, true), (screen.ShowInvite, screen.InviteTo?.Label, screen.InviteName, screen.CanInvite, screen.ShowRelayFacts)); // one friend: already picked

		// opened from a friend's row: that friend is picked; from the row of one who hasn't added this PC back, it says so and invites nobody
		var casey = Make("Casey");
		await casey.Inbox.SetEnabledAsync(true);
		Assert.True((await sam.Inbox.AcceptAsync(sam.Inbox.Ask(casey.Link))).Added);
		using var forCasey = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		forCasey.Prepare(casey.Inbox.Book!.Me.Me.Id, null);
		Assert.Equal((null, true, false), (forCasey.InviteTo?.Label, forCasey.Notice.Contains("hasn't added you yet"), forCasey.CanInvite)); // never the first friend in their place
		using var forBob = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		forBob.Prepare(sam.Friend.Id, Task.FromResult<WatchTitleRef?>(Film));
		Assert.Equal(("Bob", ""), (forBob.InviteTo?.Label, forBob.Notice));
		await forBob.InviteCommand.ExecuteAsync(null);
		await Until(() => bob.Flow!.Pending is not null);
		Assert.Equal(Film, bob.Titles.Asked.Single()); // the title the screen was opened from went with the invite

		// the friend's screen has the card too, and its Join closes the screen
		using var guest = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox, bob.Flow);
		var closed = 0;
		guest.Close = () => closed++;
		Assert.Equal((true, "Sam invites you to watch together.", "Join Sam's watch party", "Not now: turn down Sam's invite", ""), (guest.HasPending, guest.PendingText, guest.JoinInviteName, guest.NotNowName, guest.JoinText));
		await guest.JoinInviteCommand.ExecuteAsync(null);
		Assert.Equal(("", 1, false), (guest.Notice, closed, guest.HasPending));
		await Together(sam, bob);

		// the switch turned off ends a party in the room (design rule: a switch turned off stops in-flight work too)
		Assert.True(sam.Session.IsRelayed);
		var off = new WatchRelay(() => false, () => null, () => null);
		sam.Session.Relay = off;
		sam.Flow!.Look();
		Assert.Equal(("The watch party ended: the relay was turned off.", false), (sam.Session.Status, sam.Session.IsActive));
	}
}
