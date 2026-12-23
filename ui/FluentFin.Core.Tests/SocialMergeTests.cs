using System.Collections.Concurrent;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23: friend status and one-click watch invites were built apart and share one friend inbox. These are the places where they meet, each PC
/// wired as the app wires it (one inbox, its friend status, its party and its flow): what a party shows on a friend's card, Remove on a friend with an
/// invite out or a party on, the inbox's switch, and a second window that has no inbox.
/// </summary>
[Collection("DirectLinkStatics")]
public sealed class SocialMergeTests : IDisposable
{
	private static readonly PackTitle Heat = new(PackTitle.Movie, "Heat", 1995, Tmdb: "949");
	private static readonly WatchTitleRef Film = new(false, "tmdb:949");
	private readonly StatusWorld _w = new();
	private readonly WatchRelayTests.Room _room = new();
	private readonly List<Party> _parties = [];

	public void Dispose()
	{
		foreach (var party in _parties)
		{
			party.Flow.Dispose();
			party.Session.Dispose();
		}

		_w.Dispose();
	}

	private sealed class Party(WatchTogetherSession session, WatchFlow flow)
	{
		public WatchTogetherSession Session => session;

		public WatchFlow Flow => flow;

		public ConcurrentQueue<string> Said { get; } = [];
	}

	/// <summary>This PC's party and flow on its inbox, Direct link off: the room is the way, and it is on only while the inbox is (as <see cref="WatchRelay.FromInbox"/>).</summary>
	private Party Watch(StatusPc pc)
	{
		var relay = new WatchRelay(() => pc.Inbox.Enabled, () => null, () => null)
		{
			SocketFactory = _room.OpenAsync,
			Timing = new RelayTiming { Idle = TimeSpan.FromSeconds(3), Retry = TimeSpan.FromMilliseconds(20), LongestRetry = TimeSpan.FromMilliseconds(100) },
			WaitOverride = TimeSpan.FromSeconds(10),
		};
		var session = new WatchTogetherSession(null, timer: false) { Relay = relay, RelayStandBy = TimeSpan.FromMilliseconds(50), Player = new WatchRelayTests.FakePlayer() };
		var party = new Party(session, new WatchFlow(session, pc.Social, pc.Inbox));
		party.Flow.Said += party.Said.Enqueue;
		_parties.Add(party);
		return party;
	}

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	private static Task Ticking(Func<bool> done, params Party[] parties) => WatchRelayTests.Until(done, [.. parties.Select(p => p.Session)]);

	/// <summary>Both PCs go on for a moment (the parties' own ticks included).</summary>
	private static Task AWhile(params Party[] parties)
	{
		var until = Environment.TickCount64 + 700;
		return Ticking(() => Environment.TickCount64 > until, parties);
	}

	private static InboxAddress Friend(StatusPc of, StatusPc who) => of.Inbox.Recipients().Single(r => r.Id == who.Me.Id);

	/// <summary>Invite and Join, and both are in the room.</summary>
	private static async Task Together(StatusPc host, Party hosts, StatusPc guest, Party guests)
	{
		Assert.Null(await hosts.Flow.InviteAsync(Friend(host, guest), Film));
		await Until(() => guests.Flow.Pending is not null);
		Assert.Null(await guests.Flow.JoinAsync(guests.Flow.Pending));
		await Ticking(() => hosts.Session.IsConnected && guests.Session.IsConnected && hosts.Session.Status.Contains("atching with", StringComparison.Ordinal), hosts, guests);
		Assert.True(hosts.Session.IsConnected && guests.Session.IsConnected, $"host: {hosts.Session.Status}; guest: {guests.Session.Status}");
	}

	/// <summary>
	/// The film of a watch party is a film in the player like any other: the friend who gets titles reads "Watching Heat", and a friend set to
	/// "Online status" reads Online and nothing of the party: no title, no invite, no word.
	/// </summary>
	[Fact]
	public async Task A_party_shows_as_watching_on_the_card_of_a_friend_who_gets_titles_and_only_as_online_to_one_who_does_not()
	{
		var (sam, bob, casey) = (_w.Make("Sam"), _w.Make("Bob"), _w.Make("Casey"));
		await _w.Befriend(sam, bob);
		await _w.Befriend(sam, casey);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		Assert.Null(await sam.Status.ShareAsync(casey.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online && casey.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		var (sams, bobs, caseys) = (Watch(sam), Watch(bob), Watch(casey));
		var (bobsPage, caseysPage) = (bob.Page(), casey.Page());

		await Together(sam, sams, bob, bobs);
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat))); // what the player reports for the party's film
		await Until(() => bobsPage.Friends.Single().Line == "Watching Heat");
		Assert.Equal(("Watching Heat", FriendStatusKind.Watching), (bobsPage.Friends.Single().Line, bobsPage.Friends.Single().Kind));

		await Task.Delay(500); // many steps of all three
		Assert.Equal((PresenceState.Online, (WatchedTitle?)null), (casey.Status.Of(sam.Me).Presence.State, casey.Status.Of(sam.Me).Presence.What));
		Assert.Equal(("Online", (PackTitle?)null), (caseysPage.Friends.Single().Line, caseysPage.Friends.Single().Watching));
		Assert.Null(caseys.Flow.Pending); // and the invite was Bob's alone
		Assert.Empty(casey.Inbox.WaitingInvites);
		Assert.Empty(caseys.Said);

		// the party over and the film stopped: Online again for both
		bobs.Session.Leave(null);
		sam.Status.Stopped();
		await Ticking(() => !sams.Session.IsActive, sams, bobs);
		await Until(() => bobsPage.Friends.Single().Line == "Online");
		Assert.Equal("Online", caseysPage.Friends.Single().Line);
	}

	/// <summary>Remove on a friend whose invite is still out: the invite is taken back, so their card goes and nobody waits for a stranger.</summary>
	[Fact]
	public async Task Removing_a_friend_takes_back_the_invite_that_is_out_to_them()
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		Assert.Null(await sams.Flow.InviteAsync(Friend(sam, bob), Film));
		await Until(() => bobs.Flow.Pending is not null);
		Assert.True(sams.Flow.HostsOneClick);

		var page = sam.Page();
		page.RemoveFriendCommand.Execute(bob.Me.Id);
		await Until(() => !sams.Session.IsActive);
		Assert.Equal((false, false, "The watch party ended: you removed Bob from your friends."), (sams.Session.IsActive, sams.Flow.HostsOneClick, sams.Session.Status));
		Assert.Equal("Removed Bob, with what they sent.", page.Notice);

		await Until(() => bobs.Flow.Pending is null); // Bob's card goes with it
		Assert.Null(bobs.Flow.Pending);
		await Until(() => bobs.Said.Contains("Sam took the invite back."));
		Assert.DoesNotContain(bobs.Said, line => line.Contains("removed", StringComparison.OrdinalIgnoreCase)); // Bob is told what anyone is told

		// Undo brings the friend back, not the party
		page.UndoDismissCommand.Execute(null);
		await Until(() => page.Friends.Count == 1);
		Assert.False(sams.Session.IsActive);
	}

	/// <summary>Remove on the friend of the party that is on, from either end: the party ends on both PCs, and the one removed reads that the other left.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Removing_a_friend_ends_the_party_that_is_on_with_them(bool hostRemoves)
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		await Together(sam, sams, bob, bobs);

		var (remover, removers, other, others) = hostRemoves ? (sam, sams, bob, bobs) : (bob, bobs, sam, sams);
		var removed = hostRemoves ? "Bob" : "Sam";
		var page = remover.Page();
		page.RemoveFriendCommand.Execute(other.Me.Id);
		await Ticking(() => !sams.Session.IsActive && !bobs.Session.IsActive, sams, bobs);
		Assert.Equal((false, false), (sams.Session.IsActive, bobs.Session.IsActive));
		Assert.Equal($"The watch party ended: you removed {removed} from your friends.", removers.Session.Status);
		Assert.Contains("left", others.Session.Status, StringComparison.Ordinal);
		Assert.DoesNotContain("removed", others.Session.Status, StringComparison.OrdinalIgnoreCase);
		Assert.False(sams.Flow.HostsOneClick);
	}

	/// <summary>A friend who is still a friend loses nothing when somebody else is removed: the rule looks at the party's own friend.</summary>
	[Fact]
	public async Task Removing_another_friend_leaves_the_party_alone()
	{
		var (sam, bob, casey) = (_w.Make("Sam"), _w.Make("Bob"), _w.Make("Casey"));
		await _w.Befriend(sam, bob);
		await _w.Befriend(sam, casey);
		var (sams, bobs) = (Watch(sam), Watch(bob));
		await Together(sam, sams, bob, bobs);

		var page = sam.Page();
		page.RemoveFriendCommand.Execute(casey.Me.Id);
		await Until(() => page.Friends.Count == 1);
		await AWhile(sams, bobs);
		Assert.Equal((true, true), (sams.Session.IsConnected, bobs.Session.IsConnected));
	}

	/// <summary>The inbox's switch is friend status's and the relayed party's too: off, the friend reads Offline, the grants are gone, and the party in the room is over on both PCs.</summary>
	[Fact]
	public async Task Turning_the_inbox_off_ends_friend_status_and_a_party_in_the_room_together()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		var (sams, bobs) = (Watch(sam), Watch(bob));
		await Together(sam, sams, bob, bobs);
		Assert.True(sams.Session.IsRelayed);
		var (address, bobsAddress) = (sam.Me, Friend(sam, bob)); // a switched-off inbox has neither

		await sam.Inbox.SetEnabledAsync(false);
		Assert.Equal((0, false), (_w.Relay.GrantsOf(address), sam.Status.IsOn)); // before the switch's own call returns
		await Ticking(() => !sams.Session.IsActive && !bobs.Session.IsActive, sams, bobs);
		Assert.Equal((false, false), (sams.Session.IsActive, bobs.Session.IsActive));
		await Until(() => bob.Status.Of(address) is { Known: true, Presence.State: PresenceState.Offline });

		var (calls, rooms) = (_w.Relay.CallsBy(address), _room.Opened);
		await AWhile(sams, bobs);
		Assert.Equal((calls, rooms), (_w.Relay.CallsBy(address), _room.Opened)); // and nothing more is asked of the relay, by either part
		Assert.NotNull(await sams.Flow.InviteAsync(bobsAddress, Film)); // nor can a new party start
		Assert.False(sams.Session.IsActive);
	}

	/// <summary>A second window of the same data folder has no inbox: its friend status shares nothing and its Watch together starts nothing, in the room or anywhere.</summary>
	[Fact]
	public async Task A_second_window_without_the_inbox_shares_no_status_and_starts_no_party()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		var bobs = Watch(bob);
		var (sams, bobAddress) = (sam.Me, Friend(sam, bob));

		var second = _w.Make("Sam", sam.Folder, sam.Settings);
		await second.Inbox.StartAsync();
		Assert.Equal(FriendInbox.OtherWindowText, second.Inbox.Problem);
		var relay = WatchRelay.FromInbox(second.Inbox, second.Settings); // the app's own wiring
		using var session = new WatchTogetherSession(null, timer: false) { Relay = relay };
		using var flow = new WatchFlow(session, second.Social, second.Inbox);
		Assert.Equal((false, (InboxIdentity?)null, (FriendRequests?)null), (relay.CanUse, second.Inbox.Me, second.Inbox.Book)); // no room, no key to sign with, nobody to share with

		second.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat))); // a film in the second window
		Assert.NotNull(await flow.InviteAsync(bobAddress, Film));
		flow.Look();
		await Task.Delay(600); // many steps of all
		Assert.Equal((false, false, 0), (session.IsActive, flow.HostsOneClick, _room.Opened));
		Assert.Null(bobs.Flow.Pending);
		Assert.Empty(bob.Inbox.WaitingInvites);
		Assert.Equal((PresenceState.Online, (WatchedTitle?)null), (bob.Status.Of(sams).Presence.State, bob.Status.Of(sams).Presence.What)); // the first window's status, untouched
	}
}
