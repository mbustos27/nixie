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
}
