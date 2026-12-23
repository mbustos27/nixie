using System.Collections.Concurrent;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.Tests.Punch;
using System.Net;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.23, the review of one-click invites: what its findings were, each as the case that showed it.</summary>
public sealed partial class WatchFlowTests
{
	private static string Show(Pc p) => $"active={p.Session.IsActive} role={p.Session.Role} connected={p.Session.IsConnected} relayed={p.Session.IsRelayed} status='{p.Session.Status}' said=[{string.Join("|", p.Said)}]";

	// ---- M1: a direct invite made by hand, to a friend whose Direct link is off

	/// <summary>
	/// Sam makes a direct invite under "Connect another way" (or on Nixie 1.22) and sends it through the inbox. Bob's Direct link is off. That host waits for
	/// an answer code and never comes to the room, so Join says what 1.22 said, at once, and the card stays for when Direct link is on.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)] // a 1.22 host
	public async Task Join_on_a_direct_invite_made_by_hand_says_direct_link_is_needed_and_waits_for_nothing(bool hostHas123)
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted, relay: hostHas123, flow: hostHas123), Make("Bob"));
		using var host = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		await host.CreateDirectInviteCommand.ExecuteAsync(null);
		Assert.False(WatchInvite.TryParse(sam.Session.InviteCode, allowLoopback: true)!.OneClick);
		host.SendToFriendCommand.Execute(null);
		await Until(() => bob.Flow!.Pending is not null);

		Assert.Equal(PunchText.NeedsDirectLink, await bob.Flow!.JoinAsync());
		Assert.False(bob.Session.IsActive, Show(bob));
		Assert.NotNull(bob.Flow.Pending); // still there: Join works once Direct link is on
		Assert.Equal(0, _room.Opened);

		bob.Flow.NotNow();
		Assert.Null(bob.Flow.Pending);
		if (hostHas123)
		{
			await Until(() => sam.Said.Contains("Bob can't join right now."));
			Assert.True(sam.Session.IsActive); // an invite made by hand may be somebody else's too: it stays
		}
	}

	[Fact]
	public async Task A_one_click_direct_invite_says_so_and_one_made_by_hand_is_written_as_before()
	{
		var (sam, _) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		var sent = WatchInvite.TryParse(sam.Session.InviteCode, allowLoopback: true)!;
		Assert.True(sent is { IsPunch: true, OneClick: true });
		Assert.False(WatchInvite.TryParse((sent with { OneClick = false }).ToCode(), allowLoopback: true)!.OneClick);
		Assert.False((WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow) with { OneClick = true }).ToCode() is var room && WatchInvite.TryParse(room)!.OneClick); // the room's invite has its own mark
	}

	// ---- M2: a title found for one profile is not another's

	/// <summary>A library that has the title for the adult profile only, and says under whom it was asked and opened.</summary>
	private sealed class ProfileTitles(Func<string?> who) : IWatchTitles
	{
		public ConcurrentQueue<string?> AskedAs { get; } = [];

		public ConcurrentQueue<string?> OpenedAs { get; } = [];

		public TimeSpan Takes { get; set; } = TimeSpan.Zero;

		public async Task<FoundTitle?> FindAsync(WatchTitleRef title, CancellationToken cancellationToken = default)
		{
			var asked = who();
			AskedAs.Enqueue(asked);
			await Task.Delay(Takes, cancellationToken);
			return asked == "server-a|adult" ? new FoundTitle(new BaseItemDto { Id = Guid.NewGuid(), Name = "A name no test may see" }) : null;
		}

		public Task OpenAsync(FoundTitle found)
		{
			OpenedAs.Enqueue(who());
			return Task.CompletedTask;
		}
	}

	[Theory]
	[InlineData("server-a|child", true)] // an age-limited profile on the same server, and the window looked again (the sign-in screen came and went)
	[InlineData("server-a|child", false)] // the same, and Join is the first to notice
	[InlineData("server-b|adult", false)] // another server: the first one's item is not this one's
	public async Task A_title_found_as_one_user_is_looked_up_again_for_the_next_and_never_opened_for_them(string next, bool looked)
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		var who = "server-a|adult";
		bob.Session.Identity = () => who;
		var titles = new ProfileTitles(() => who);
		bob.Flow!.Titles = titles;
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, Film));
		await Until(() => bob.Flow.Pending is not null && titles.AskedAs.Count == 1);
		Assert.Equal("", bob.Flow.Pending!.Detail); // the adult's profile has it

		who = next;
		if (looked)
		{
			bob.CanShow = false;
			bob.Flow.Look();
			bob.CanShow = true;
			bob.Flow.Look();
			await Until(() => titles.AskedAs.Count == 2);
			await Until(() => bob.Flow.Pending?.Detail == WatchFlow.TitleMissingText); // said for this profile, and still not named
		}

		Assert.Null(await bob.Flow.JoinAsync());
		await bob.Flow.Opening;
		Assert.Equal(["server-a|adult", next], titles.AskedAs);
		Assert.Empty(titles.OpenedAs);
	}

	// ---- Minor 2: Join before the lookup is done

	[Fact]
	public async Task Join_pressed_before_the_title_is_found_still_opens_it_and_a_slow_server_is_not_waited_for_long()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		var titles = new ProfileTitles(() => "server-a|adult") { Takes = TimeSpan.FromMilliseconds(700) };
		bob.Flow!.Titles = titles;
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, Film));
		await Until(() => bob.Flow.Pending is not null);
		Assert.Null(await bob.Flow.JoinAsync()); // at once: the lookup has 700 ms to go
		Assert.Empty(titles.OpenedAs);
		await bob.Flow.Opening;
		Assert.Single(titles.OpenedAs);
		Assert.Single(titles.AskedAs); // the one lookup, not a second
		await Together(sam, bob);

		// a server that takes longer than Join waits: the party is on, and nothing is opened behind the user's back later
		sam.Session.Leave(null);
		await Ticking(() => !bob.Session.IsActive, sam, bob);
		titles.Takes = TimeSpan.FromSeconds(3);
		bob.Flow.TitleWait = TimeSpan.FromMilliseconds(200);
		Assert.Null(await sam.Flow.InviteAsync(sam.Friend, Film));
		await Until(() => bob.Flow.Pending is not null);
		Assert.Null(await bob.Flow.JoinAsync());
		await bob.Flow.Opening;
		await Together(sam, bob);
		Assert.Single(titles.OpenedAs);
	}

	// ---- M3: a guest who pressed Join learns that the host is gone

	/// <summary>(a) The host takes the invite back just before Join; its word is still on its way when Join is pressed, and lands after.</summary>
	[Theory]
	[InlineData(false)] // the room
	[InlineData(true)] // a direct link
	public async Task An_invite_taken_back_just_before_join_ends_the_guests_wait_when_the_word_lands(bool direct)
	{
		NatMode? nat = direct ? NatMode.PortRestricted : null;
		var (sam, bob) = await Friends(Make("Sam", nat), Make("Bob", nat));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		_relay.Holds = bob.Inbox.Book!.Me.Me.BoxHash; // a slow relay: Sam's word doesn't reach Bob yet
		sam.Session.Leave(null);
		Assert.Null(await bob.Flow!.JoinAsync());
		Assert.True(bob.Session.IsActive && !bob.Session.IsConnected, Show(bob));

		_relay.Release();
		await Ticking(() => !bob.Session.IsActive, bob);
		Assert.Equal("Sam took the invite back.", bob.Session.Status);
	}

	/// <summary>An "off" for another invite of the same friend's ends nothing: not the card that waits, not a Join under way.</summary>
	[Fact]
	public async Task A_word_about_another_invite_takes_no_card_away_and_ends_no_join()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		var other = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow);
		Assert.True(sam.Inbox.SendNote(sam.Friend, WatchNote.About(other, WatchNote.Off)));
		await Until(() => _relay.Taken.Count(t => t.To == bob.Inbox.Book!.Me.Me.BoxHash) >= 2);
		await Task.Delay(300);
		Assert.NotNull(bob.Flow!.Pending);
		Assert.Empty(bob.Said);

		Assert.Null(await bob.Flow.JoinAsync());
		Assert.True(sam.Inbox.SendNote(sam.Friend, WatchNote.About(other, WatchNote.Off)));
		await Together(sam, bob);
	}

	/// <summary>(b) Both invite each other. One invite goes on, the same one on both PCs; the other host keeps a card, and one press of Join starts the party.</summary>
	[Fact]
	public async Task When_both_invite_each_other_one_invite_goes_on_and_one_join_is_all_it_takes()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		_relay.Holds = "nobody";
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		Assert.Null(await bob.Flow!.InviteAsync(bob.Friend));
		var samFirst = string.CompareOrdinal(sam.Inbox.Book!.Me.Me.Id, bob.Inbox.Book!.Me.Me.Id) < 0;
		var (host, guest) = samFirst ? (sam, bob) : (bob, sam);
		await Until(() => guest.Flow!.Pending is not null && !guest.Session.IsActive);
		Assert.EndsWith("invited you at the same time. Join their invite.", guest.Session.Status);
		await Task.Delay(300);
		Assert.Null(host.Flow!.Pending); // nothing to answer here: its own invite is the one
		Assert.True(host.Session.IsActive && host.Session.Role == WatchRole.Host, Show(host));
		Assert.Equal(GoneTextOf(), await host.Flow.JoinAsync()); // and a press on a card that just went joins nothing

		Assert.Null(await guest.Flow!.JoinAsync());
		await Together(host, guest);
		await InStep(host, guest);
	}

	private static string GoneTextOf() => WatchFlow.GoneText;

	/// <summary>(c) The host closes Nixie with an invite out: the friend's card goes, because the word is sent before the inbox is.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)] // the friend had pressed Join already
	public async Task Closing_nixie_takes_the_invite_back_before_the_inbox_goes(bool cardStillUp)
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", cardStillUp ? null : NatMode.Symmetric));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);
		if (!cardStillUp)
		{
			_relay.Holds = sam.Inbox.Book!.Me.Me.BoxHash; // Bob's answer is on its way: Sam closes without it
			Assert.Null(await bob.Flow!.JoinAsync());
		}

		await sam.Flow.CloseAsync(); // App.CloseAsync: this, then the inbox
		await sam.Inbox.DisposeAsync();
		Assert.False(sam.Session.IsActive);
		if (cardStillUp)
		{
			await Until(() => bob.Flow!.Pending is null);
			Assert.Contains("Sam took the invite back.", bob.Said);
		}
		else
		{
			await Ticking(() => !bob.Session.IsActive, bob);
			Assert.Equal("Sam took the invite back.", bob.Session.Status);
		}
	}

	[Fact]
	public async Task Closing_offline_waits_no_longer_than_it_is_given()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null && sam.Inbox.State == InboxLiveState.Live && !sam.Inbox.HasOutgoing(sam.Friend));
		_relay.Down = true; // the relay can't be reached: the word that the invite is off stays queued (a relay that answers "no" would empty the queue, and nothing would wait)
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			await sam.Flow.CloseAsync(TimeSpan.FromMilliseconds(400));
			Assert.InRange(watch.ElapsedMilliseconds, 350, 2500); // it waited its time out, and no longer
			Assert.True(sam.Inbox.HasOutgoing(sam.Friend)); // the word is still unsent: the limit ended the wait, not an empty queue
			Assert.False(sam.Session.IsActive);
			Assert.NotNull(bob.Flow!.Pending);
		}
		finally
		{
			_relay.Down = false;
		}
	}

	// ---- M4: with Direct link off (the default) the invite has no address in it, and a Nixie 1.22 can't use one

	[Fact]
	public async Task An_invite_with_no_address_says_what_the_friend_needs_while_it_waits_and_when_it_runs_out()
	{
		var (sam, _) = await Friends(Make("Sam"), Make("Bob", flow: false, relay: false)); // Bob is on 1.22: his Nixie shows nothing for this invite
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		Assert.Equal("Waiting for Bob to join… This kind of invite needs Nixie 1.23 or newer on their PC. For an older Nixie, use Connect another way.", sam.Session.Status);

		using var later = new WatchTogetherSession(sam.Clock, timer: false) { Relay = _room.Relay() };
		Assert.Null(later.HostRoom("Sam", with: "Bob"));
		sam.Clock.Ahead = WatchInvite.PunchLifetime + TimeSpan.FromSeconds(5);
		later.Tick();
		Assert.Equal("Bob didn't join before the invite ran out. This kind of invite needs Nixie 1.23 or newer on their PC. For an older Nixie, use Connect another way.", later.Status);
		NoRouterWords(sam);

		// a direct invite is one 1.22 reads: its lines say nothing of the kind
		var (amy, _) = await Friends(Make("Amy", NatMode.PortRestricted), Make("Cy", NatMode.PortRestricted));
		Assert.Null(await amy.Flow!.InviteAsync(amy.Friend));
		Assert.Equal("Waiting for Cy to join…", amy.Session.Status);
	}

	// ---- Minor 1: two friends invite; neither invite is lost

	/// <summary>Two who added each other, whoever else either has.</summary>
	private async Task Befriend(Pc a, Pc b)
	{
		await a.Inbox.SetEnabledAsync(true);
		Assert.True((await b.Inbox.AcceptAsync(b.Inbox.Ask(a.Link))).Added);
		await Until(() => a.Inbox.Book!.Asking().Count == 1);
		Assert.True((await a.Inbox.AcceptAsync(a.Inbox.Book!.Asking().Single())).Added);
		await Until(() => b.Inbox.IsMutual(a.Inbox.Book!.Me.Me) && a.Inbox.IsMutual(b.Inbox.Book!.Me.Me));
		await Until(() => a.Inbox.State == InboxLiveState.Live && b.Inbox.State == InboxLiveState.Live);
		while (a.Said.TryDequeue(out _) || b.Said.TryDequeue(out _))
		{
			// who asked whom
		}
	}

	[Fact]
	public async Task A_second_friends_invite_waits_behind_the_first_and_neither_is_lost()
	{
		var (sam, bob, casey) = (Make("Sam"), Make("Bob"), Make("Casey"));
		await Befriend(bob, sam);
		await Befriend(bob, casey);
		var me = bob.Inbox.Book!.Me.Me;
		bob.CanShow = false; // a film
		Assert.Null(await sam.Flow!.InviteAsync(me));
		await Until(() => bob.Inbox.WaitingInvite?.From.Name == "Sam");
		Assert.Null(await casey.Flow!.InviteAsync(me));
		await Until(() => _relay.Taken.Count(t => t.To == me.BoxHash && t.Body.Length > 0) >= 2 && casey.Session.IsActive);
		await Task.Delay(300);
		bob.CanShow = true;
		bob.Flow!.Look();
		Assert.Equal("Sam", bob.Flow.Pending?.From); // the first to ask

		bob.Flow.NotNow();
		await Until(() => bob.Flow.Pending?.From == "Casey"); // and the second, who would have had no answer and no card
		await Ticking(() => !sam.Session.IsActive, sam);
		Assert.Equal("Bob can't join right now.", sam.Session.Status);
		Assert.Null(await bob.Flow.JoinAsync());
		await Together(casey, bob);
	}

	// ---- Minor 3: a second Nixie window

	[Fact]
	public async Task A_second_window_says_the_inbox_is_the_other_windows_and_not_that_nobody_can_be_invited()
	{
		var (sam, _) = await Friends(Make("Sam"), Make("Bob"));
		var folder = Path.Combine(_dir, "Sam");
		await using var second = new FriendInbox(new FriendInboxAppTests.Memory(), sam.Social, new FileInboxStore(Path.Combine(folder, FileInboxStore.FileName), Flip, Flip), FriendInbox.ClaimFile(folder))
		{
			NewHttp = () => new HttpClient(_relay, false),
			NewSocket = (_, me) => _relay.SocketFor(me.Me),
		};
		await second.SetEnabledAsync(true);
		using var session = new WatchTogetherSession(null, timer: false);
		using var flow = new WatchFlow(session, sam.Social, second);
		using var screen = new WatchTogetherViewModel(session, sam.Social, second, flow);
		Assert.Equal((true, FriendInbox.OtherWindowText, false), (screen.ShowNoFriends, screen.NoFriendsText, screen.ShowInvite));

		using var first = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow); // the window that has it
		Assert.Equal((false, true, WatchFlow.NoFriendsText), (first.ShowNoFriends, first.ShowInvite, first.NoFriendsText));
	}

	// ---- Minor 4: a date far ahead in a friend's invite

	[Fact]
	public async Task An_invite_that_says_it_lasts_400_days_is_joined_like_any_other()
	{
		var bob = Make("Bob");
		var invite = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow) with { ExpiresAt = DateTimeOffset.UtcNow.AddDays(400) };
		using var host = _room.Relay().Host(invite.Secret, "Sam");
		host.Closed += () => { };
		_ = host.AcceptAsync(CancellationToken.None);
		bob.Session.Relay!.WaitOverride = null; // the wait is the invite's own, as in the app
		await Until(() => _room.Live == 1);
		Assert.Null(await bob.Session.JoinAsync(invite.ToCode(), "Bob", knownHost: "Sam"));
		await Ticking(() => bob.Session.IsConnected, bob);
		Assert.Equal(WatchInvite.PunchLifetime, WatchRelay.Capped(TimeSpan.FromDays(400)));
		Assert.Equal(TimeSpan.FromMinutes(3), WatchRelay.Capped(TimeSpan.FromMinutes(3)));
	}

	// ---- Minor 5 and the busy guard: one press at a time, and the second is told

	[Fact]
	public async Task A_press_while_another_is_on_its_way_is_told_so_and_starts_nothing_twice()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow!.Pending is not null);

		// the STUN servers go quiet: Bob's Join spends two seconds asking for this PC's address
		_net.Server("198.51.100.1", 3478, (_, _) => null);
		_net.Server("198.51.100.2", 3478, (_, _) => null);
		var first = bob.Flow!.JoinAsync();
		Assert.False(first.IsCompleted);
		Assert.Equal(WatchFlow.BusyText, await bob.Flow.JoinAsync()); // a double click
		Assert.Equal(WatchFlow.BusyText, await bob.Flow.InviteAsync(bob.Friend)); // and Invite meanwhile: no second party under the first
		await first;
		Assert.NotEqual(WatchFlow.BusyText, await bob.Flow.JoinAsync()); // free again

		// Invite twice: one invite
		sam.Session.Leave(null);
		var one = sam.Flow.InviteAsync(sam.Friend);
		Assert.False(one.IsCompleted);
		Assert.Equal(WatchFlow.BusyText, await sam.Flow.InviteAsync(sam.Friend));
		Assert.Null(await one);
		Assert.True(sam.Session.IsActive);
	}

	// ---- Minor 6: Leave never waits for a socket

	[Fact]
	public async Task Leaving_a_party_in_the_room_returns_at_once_when_the_socket_stalls()
	{
		var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
		var slow = _room.Relay();
		var (open, stalls) = (slow.SocketFactory!, false);
		slow.SocketFactory = async (path, cancel) => new WatchRelayTests.Stalling(await open(path, cancel), () => stalls);
		using var host = _room.Relay().Host(secret, "Sam");
		var guest = slow.Guest(secret, "Alex", TimeSpan.FromSeconds(10));
		guest.Start();
		Assert.True(await host.AcceptAsync(CancellationToken.None));
		await Until(() => guest.IsConnected);

		stalls = true; // the network stops taking anything
		var watch = System.Diagnostics.Stopwatch.StartNew();
		guest.Dispose(); // Leave: on the window's thread, inside the party's lock
		Assert.InRange(watch.ElapsedMilliseconds, 0, 150);
		await Until(() => _room.Live == 1); // and the socket is closed all the same, a moment later
	}

	// ---- Minor 7: the relay's paragraph says what is true for this PC's setting

	[Fact]
	public async Task The_relay_paragraph_does_not_say_if_when_direct_link_is_off()
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob", NatMode.PortRestricted));
		using var off = new WatchTogetherViewModel(sam.Session, sam.Social, sam.Inbox, sam.Flow);
		using var on = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox, bob.Flow);
		Assert.StartsWith("Direct link is off in Settings, so the party goes through Nixie's relay,", off.RelayFacts);
		Assert.DoesNotContain("If your", off.RelayFacts);
		Assert.StartsWith("If your two PCs can't connect directly, or your friend has Direct link off, the party goes through Nixie's relay,", on.RelayFacts);
		Assert.EndsWith(WatchFlow.RelaySees, off.RelayFacts);
		Assert.EndsWith(WatchFlow.RelaySees, on.RelayFacts);
	}

	// ---- Minor 10: an invite that is only queued

	[Fact]
	public async Task An_invite_that_cant_reach_the_relay_says_it_waits_to_be_sent_and_then_that_it_went()
	{
		var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted));
		sam.Flow!.QueuedAfter = TimeSpan.FromMilliseconds(100);
		_relay.Down = true;
		Assert.Null(await sam.Flow.InviteAsync(sam.Friend));
		Assert.Equal("Waiting for Bob to join…", sam.Session.Status); // for a moment: most invites go at once
		await Until(() => sam.Session.Status == "The invite goes to Bob once Nixie is connected. Keep Nixie open until then.");
		Assert.Null(bob.Flow!.Pending);

		NoRouterWords(sam);
		sam.Session.Leave(null);
		_relay.Down = false;

		// when it went (the inbox tries again a minute after a failure: here the test says when), the line is the waiting one again
		var (amy, cy) = await Friends(Make("Amy", NatMode.PortRestricted), Make("Cy", NatMode.PortRestricted));
		var queued = true;
		(amy.Flow!.QueuedAfter, amy.Flow.StillQueued) = (TimeSpan.FromMilliseconds(100), () => queued);
		Assert.Null(await amy.Flow.InviteAsync(amy.Friend));
		await Until(() => amy.Session.Status == "The invite goes to Cy once Nixie is connected. Keep Nixie open until then.");
		queued = false;
		await Until(() => amy.Session.Status == "Waiting for Cy to join…");

		// and an invite that goes at once never says it
		amy.Flow.StillQueued = null;
		amy.Session.Leave(null);
		await Until(() => cy.Flow!.Pending is null);
		var before = amy.Lines.Count;
		Assert.Null(await amy.Flow.InviteAsync(amy.Friend));
		await Until(() => cy.Flow!.Pending is not null);
		await Task.Delay(400);
		Assert.DoesNotContain(amy.Lines.Skip(before), l => l.StartsWith("The invite goes", StringComparison.Ordinal));
	}

	// ---- the tests the review asked for

	/// <summary>
	/// Somebody Bob added who hasn't added Bob back can still send an invite (they have his address from his request). No card with Join for them: the
	/// invite is said and filled in under "Connect another way", as 1.22 did, and a card is for a friend on both sides.
	/// </summary>
	[Fact]
	public async Task An_invite_from_somebody_who_has_not_added_you_back_gets_no_card()
	{
		var (sam, bob) = (Make("Sam"), Make("Bob"));
		await sam.Inbox.SetEnabledAsync(true);
		Assert.True((await bob.Inbox.AcceptAsync(bob.Inbox.Ask(sam.Link))).Added); // Bob added Sam; Sam never answered
		await Until(() => sam.Inbox.Book!.Asking().Count == 1 && bob.Inbox.State == InboxLiveState.Live);
		var me = bob.Inbox.Book!.Me.Me;
		Assert.False(bob.Inbox.IsMutual(sam.Inbox.Book!.Me.Me));

		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		Assert.True(sam.Inbox.TrySendWatch(me, sam.Session.InviteCode!));
		await Until(() => bob.Inbox.WaitingInvite is not null);
		await Until(() => bob.Said.Contains("Sam invites you to watch together. Open Watch together to join."));
		bob.Flow!.Look();
		Assert.Null(bob.Flow.Pending);
		Assert.Equal(WatchFlow.GoneText, await bob.Flow.JoinAsync());
		using var screen = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox, bob.Flow);
		Assert.Equal((false, sam.Session.InviteCode, "Sam sent this invite. Press Join to watch with them."), (screen.HasPending, screen.JoinText, screen.FromInbox));

		// once Sam has added Bob too, Sam's next invite is a card
		Assert.True((await sam.Inbox.AcceptAsync(sam.Inbox.Book!.Asking().Single())).Added);
		await Until(() => bob.Inbox.IsMutual(sam.Inbox.Book!.Me.Me) && sam.Inbox.IsMutual(me));
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
		await Until(() => bob.Flow.Pending?.From == "Sam");
	}

	/// <summary>The answer to an invite is taken from the friend it went to, and from nobody else who has the invite.</summary>
	[Fact]
	public async Task An_answer_from_a_friend_the_invite_did_not_go_to_is_not_taken()
	{
		var (sam, bob, casey) = (Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted), Make("Casey", NatMode.PortRestricted));
		await Befriend(sam, bob);
		await Befriend(sam, casey);
		Assert.Null(await sam.Flow!.InviteAsync(bob.Inbox.Book!.Me.Me));
		await Until(() => bob.Flow!.Pending is not null);

		// Casey has the invite's text (Bob passed it on) and answers it
		Assert.Null(await casey.Session.JoinAsync(sam.Session.InviteCode!, "Casey", myFriends: casey.Social.Friends()));
		Assert.True(casey.Inbox.TrySendWatch(sam.Inbox.Book!.Me.Me, casey.Session.AnswerCode!));
		await Until(() => sam.Said.Any(s => s.StartsWith("Casey answered", StringComparison.Ordinal)));
		await Task.Delay(400);
		sam.Session.Tick();
		Assert.Equal(("Waiting for Bob to join…", false), (sam.Session.Status, sam.Session.IsConnected));

		Assert.Null(await bob.Flow!.JoinAsync());
		await Together(sam, bob);
		Assert.Equal("Watching with Bob.", sam.Session.Status);
	}

	/// <summary>A one-click direct invite whose address moved before anybody answered goes on in the room, and the friend's Join still gets there.</summary>
	[Fact]
	public async Task When_the_hosts_address_moves_while_the_invite_waits_the_party_goes_on_in_the_room()
	{
		var old = PunchedHostLink.MappingEvery;
		PunchedHostLink.MappingEvery = TimeSpan.FromMilliseconds(100);
		try
		{
			var (sam, bob) = await Friends(Make("Sam", NatMode.PortRestricted), Make("Bob", NatMode.PortRestricted));
			Assert.Null(await sam.Flow!.InviteAsync(sam.Friend));
			await Until(() => bob.Flow!.Pending is not null);
			// the router gives Sam's PC another port: the address in the invite is no longer Sam's
			_net.Server("198.51.100.1", 3478, (from, data) => StunKit.Success(data[8..20], new IPEndPoint(from.Address, from.Port + 7)));
			_net.Server("198.51.100.2", 3478, (from, data) => StunKit.Success(data[8..20], new IPEndPoint(from.Address, from.Port + 7)));
			await Ticking(() => sam.Session.IsRelayed, sam);
			Assert.Equal(("Waiting for Bob to join…", true), (sam.Session.Status, sam.Session.IsActive));

			Assert.Null(await bob.Flow!.JoinAsync());
			await Together(sam, bob);
			Assert.Equal((WatchFlow.RelayedLine, WatchFlow.RelayedLine), (sam.Flow.Route, bob.Flow.Route));
			NoRouterWords(sam, bob);
		}
		finally
		{
			PunchedHostLink.MappingEvery = old;
		}
	}
}
