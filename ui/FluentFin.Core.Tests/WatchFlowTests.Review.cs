using System.Collections.Concurrent;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Punch;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.Tests.Punch;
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
}
