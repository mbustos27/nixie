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
}
