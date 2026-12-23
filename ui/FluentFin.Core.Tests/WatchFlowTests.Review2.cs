using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Tests.Punch;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.23, the second review of one-click invites: each finding as the case that showed it.</summary>
public sealed partial class WatchFlowTests
{
	// ---- N1: an invite that waits behind another friend's card is taken back

	/// <summary>
	/// Sam and Casey both invite Bob; Sam's card is up, Casey's waits behind it. Casey takes hers back. After "Not now" to Sam there is no card for a party
	/// that is off, and nothing to join.
	/// </summary>
	[Fact]
	public async Task An_invite_taken_back_while_it_waits_behind_another_friends_card_never_gets_a_card()
	{
		var (sam, bob, casey) = (Make("Sam"), Make("Bob"), Make("Casey"));
		await Befriend(bob, sam);
		await Befriend(bob, casey);
		var me = bob.Inbox.Book!.Me.Me;
		Assert.Null(await sam.Flow!.InviteAsync(me));
		await Until(() => bob.Flow!.Pending?.From == "Sam");
		Assert.Null(await casey.Flow!.InviteAsync(me));
		await Until(() => bob.Inbox.WaitingInvites.Count == 2);

		casey.Session.Leave(null); // Casey takes hers back
		await Until(() => bob.Inbox.WaitingInvites.Count == 1);
		Assert.Equal("Sam", bob.Inbox.WaitingInvites.Single().From.Name);
		Assert.Equal("Sam", bob.Flow!.Pending?.From); // Sam's card is untouched
		Assert.Empty(bob.Said); // Casey's had no card: nothing went away that Bob saw

		bob.Flow.NotNow();
		await Task.Delay(300);
		Assert.Null(bob.Flow.Pending); // not Casey's dead invite
		Assert.Equal((WatchFlow.GoneText, false), (await bob.Flow.JoinAsync(), bob.Session.IsActive));

		// and the other order: the invite in front is taken back, and the one behind it gets its card
		Assert.Null(await casey.Flow.InviteAsync(me));
		await Until(() => bob.Flow.Pending?.From == "Casey");
		await Ticking(() => !sam.Session.IsActive, sam);
		Assert.Null(await sam.Flow.InviteAsync(me));
		await Until(() => bob.Inbox.WaitingInvites.Count == 2);
		casey.Session.Leave(null);
		await Until(() => bob.Flow.Pending?.From == "Sam");
		Assert.Contains("Casey took the invite back.", bob.Said);
		Assert.Null(await bob.Flow.JoinAsync());
		await Together(sam, bob);
	}

	// ---- N2: the crossed-invite rule is for invites a Nixie 1.23 made by itself

	/// <summary>
	/// Sam (1.23, Direct link off) has an invite out to Bob. Bob is on Nixie 1.22 and sends a direct invite made by hand at the same time. Bob's Nixie
	/// knows nothing of "one invite goes on", so Sam's must not drop Bob's invite unseen (the smaller key), nor take its own back (the larger): the card
	/// shows, Sam's invite stays out, and Join says what a direct invite needs.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task An_invite_made_by_hand_that_crosses_a_one_click_one_still_gets_its_card(bool samHasTheSmallerKey)
	{
		Pc sam, bob;
		var n = 0;
		do
		{
			n++;
			(sam, bob) = await Friends(Make("Sam" + n), Make("Bob" + n, NatMode.PortRestricted, relay: false, flow: false));
		}
		while (string.CompareOrdinal(sam.Inbox.Book!.Me.Me.Id, bob.Inbox.Book!.Me.Me.Id) < 0 != samHasTheSmallerKey);

		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend)); // the room's invite, which 1.22 can't read
		using var old = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox); // 1.22's screen
		await old.CreateDirectInviteCommand.ExecuteAsync(null);
		Assert.False(WatchInvite.TryParse(bob.Session.InviteCode, allowLoopback: true)!.OneClick);
		old.SendToFriendCommand.Execute(null);

		await Until(() => sam.Flow.Pending is not null);
		await Task.Delay(300);
		Assert.Equal($"Bob{n} invites you to watch together.", sam.Flow.Pending?.Text);
		Assert.True(sam.Session is { IsActive: true, Role: WatchRole.Host }, Show(sam)); // Sam's own invite is still out
		Assert.StartsWith($"Waiting for Bob{n} to join…", sam.Session.Status);
		Assert.DoesNotContain(sam.Lines, l => l.Contains("at the same time"));
		Assert.True(bob.Session is { IsActive: true, Role: WatchRole.Host }, Show(bob));

		// Join is answered in words at once (Sam's Direct link is off), and the card stays
		Assert.Equal(PunchText.NeedsDirectLink, await sam.Flow.JoinAsync());
		Assert.NotNull(sam.Flow.Pending);
	}

	// ---- N3: what waits for another friend's full box is not this invite's

	/// <summary>
	/// Sam has something queued for Casey, whose box is full: it stays queued. Sam invites Bob, and Bob has the card. Sam's line must not say the invite
	/// hasn't gone, and closing Nixie waits for Bob's word only, not two seconds for Casey's box.
	/// </summary>
	[Fact]
	public async Task Something_queued_for_another_friends_full_box_does_not_make_the_invite_look_unsent_or_closing_slow()
	{
		var (sam, bob, casey) = (Make("Sam"), Make("Bob"), Make("Casey"));
		await Befriend(sam, bob);
		await Befriend(sam, casey);
		var (toBob, toCasey) = (bob.Inbox.Book!.Me.Me, casey.Inbox.Book!.Me.Me);
		_fullBox = toCasey.BoxHash;
		Assert.True(sam.Inbox.SendNote(toCasey, WatchNote.About(WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow), WatchNote.NotNow)));
		await Task.Delay(300);
		Assert.True(sam.Inbox.HasOutgoing(toCasey)); // it waits, and goes on waiting

		sam.Flow!.QueuedAfter = TimeSpan.FromMilliseconds(100);
		Assert.Null(await sam.Flow.InviteAsync(toBob));
		await Until(() => bob.Flow!.Pending is not null);
		await Task.Delay(700); // long after the line would have turned
		Assert.StartsWith("Waiting for Bob to join…", sam.Session.Status);
		Assert.DoesNotContain(sam.Lines, l => l.StartsWith("The invite goes", StringComparison.Ordinal));
		Assert.Equal((true, false), (sam.Inbox.HasOutgoing(toCasey), sam.Inbox.HasOutgoing(toBob)));

		var watch = System.Diagnostics.Stopwatch.StartNew();
		await sam.Flow.CloseAsync(); // the app's two seconds
		Assert.InRange(watch.ElapsedMilliseconds, 0, 1200);
		await Until(() => bob.Flow!.Pending is null); // and Bob's card went: his word was waited for
		Assert.Contains("Sam took the invite back.", bob.Said);
		Assert.True(sam.Inbox.HasOutgoing(toCasey));
	}

	// ---- N4: a title is opened for the party it came with, and not after that party is left

	[Theory]
	[InlineData(false)] // Leave
	[InlineData(true)] // the host ends it
	public async Task A_title_still_being_looked_up_is_not_opened_after_the_party_is_left(bool hostEnds)
	{
		var (sam, bob) = await Friends(Make("Sam"), Make("Bob"));
		var titles = new ProfileTitles(() => "server-a|adult") { Takes = TimeSpan.FromMilliseconds(900) };
		bob.Flow!.Titles = titles;
		Assert.Null(await sam.Flow!.InviteAsync(sam.Friend, Film));
		await Until(() => bob.Flow.Pending is not null);
		Assert.Null(await bob.Flow.JoinAsync()); // at once: the server has 900 ms to go
		if (hostEnds)
		{
			await Together(sam, bob);
			sam.Session.Leave(null);
			await Ticking(() => !bob.Session.IsActive, bob);
		}
		else
		{
			bob.Session.Leave(null);
		}

		await bob.Flow.Opening;
		Assert.Single(titles.AskedAs); // it was looked up
		Assert.Empty(titles.OpenedAs); // and nothing opened once the party was over
		Assert.False(bob.Session.IsActive);
	}

	// ---- N5: a press answers the invite its card showed

	/// <summary>
	/// Sam and Casey both invite Bob. Bob presses Join on Sam's card; Casey's card is up at once. A second press that was meant for Sam's card (a double
	/// click, a held key) must not leave Sam's party for Casey's, nor turn Casey down.
	/// </summary>
	[Fact]
	public async Task A_second_press_on_a_card_never_answers_the_next_friends_invite()
	{
		var (sam, bob, casey) = (Make("Sam"), Make("Bob"), Make("Casey"));
		await Befriend(bob, sam);
		await Befriend(bob, casey);
		var me = bob.Inbox.Book!.Me.Me;
		Assert.Null(await sam.Flow!.InviteAsync(me));
		await Until(() => bob.Flow!.Pending?.From == "Sam");
		Assert.Null(await casey.Flow!.InviteAsync(me));
		await Until(() => bob.Inbox.WaitingInvites.Count == 2);

		var sams = bob.Flow!.Pending!;
		Assert.Equal(32, sams.Invite.Length); // the invite's id: a hash, not its secret
		Assert.DoesNotContain(sams.Invite, sam.Session.InviteCode!);
		Assert.Null(await bob.Flow.JoinAsync(sams));
		await Until(() => bob.Flow.Pending?.From == "Casey");
		var caseys = bob.Flow.Pending!;
		Assert.NotEqual(sams.Invite, caseys.Invite);

		Assert.Null(await bob.Flow.JoinAsync(sams)); // the second press: joined already, and nothing else happens
		bob.Flow.NotNow(sams); // nor is Casey turned down by a press on Sam's card
		await Together(sam, bob);
		await Task.Delay(300);
		Assert.Equal(("Sam", true), (bob.Session.With, sam.Session.IsConnected));
		Assert.Equal("Casey", bob.Flow.Pending?.From); // still there to answer
		Assert.True(casey.Session is { IsActive: true, IsConnected: false }, Show(casey));
		Assert.StartsWith("Waiting for Bob to join…", casey.Session.Status);

		// once that party is over, a press on its card joins nothing, and says the invite is gone
		bob.Session.Leave(null);
		await Ticking(() => !sam.Session.IsActive, sam);
		Assert.Equal((WatchFlow.GoneText, false), (await bob.Flow.JoinAsync(sams), bob.Session.IsActive));
		Assert.Equal("Casey", bob.Flow.Pending?.From);

		// the screen's buttons answer the card the screen shows
		using var screen = new WatchTogetherViewModel(bob.Session, bob.Social, bob.Inbox, bob.Flow);
		Assert.Equal("Casey invites you to watch together.", screen.PendingText);
		await screen.JoinInviteCommand.ExecuteAsync(null);
		await Together(casey, bob);
		Assert.Equal("Casey", bob.Session.With);
	}
}
