using System.Collections.Concurrent;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Locks;
using FluentFin.Core.Social.Relay;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.26 (Watch together lock): the panel, and what becomes of a title that plays when the party does not hold it.</summary>
public sealed partial class WatchFlowTests
{
	// ---- the panel

	[Fact]
	public async Task The_panel_says_what_is_missing_invites_with_one_press_and_the_play_goes_on()
	{
		var (sam, bob) = await Locked(LockedFilm);
		var left = 0;
		using var panel = new WatchLockPanel(sam.Pc.Flow!, sam.Pc.Session, new FriendsSwitch(sam.Pc.Inbox));
		var held = (await sam.Gate.PassAsync(sam.Film)).Held!;
		panel.Show(new(held, PartyGap.None), () => Task.FromResult<WatchTitleRef?>(Film), () => left++);
		Assert.Equal((true, "You and Bob watch this only together.", "", "Invite Bob", true), (panel.IsOpen, panel.Line, panel.Detail, panel.PrimaryText, panel.CanPrimary));

		await panel.PrimaryCommand.ExecuteAsync(null);
		await Until(() => bob.Pc.Flow!.Pending is not null);
		Assert.False(panel.CanPrimary);
		Assert.StartsWith("Waiting for Bob", panel.Detail);
		Assert.DoesNotContain("another way", panel.Detail); // a party by a pasted code would not count
		Assert.NotEqual("", panel.Detail);
		bob.Pc.Flow!.NotNow(); // the answer comes back to the panel, and it can be asked again
		await Until(() => !sam.Pc.Session.IsActive && panel.CanPrimary);
		Assert.Equal(sam.Pc.Session.Status, panel.Detail);

		var free = sam.Gate.UntilFreeAsync(held, TimeSpan.FromMilliseconds(20), default);
		await panel.PrimaryCommand.ExecuteAsync(null);
		await Until(() => bob.Pc.Flow!.Pending is not null);
		Assert.Null(await bob.Pc.Flow!.JoinAsync());
		await Together(sam.Pc, bob.Pc);
		await free.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Null((await sam.Gate.PassAsync(sam.Film)).Held);
		panel.Hide();
		Assert.Equal((false, 0), (panel.IsOpen, left));
		Assert.True(sam.Pc.Session.IsConnected);
	}

	[Fact]
	public async Task Not_now_goes_back_and_takes_the_invite_back()
	{
		var (sam, bob) = await Locked(LockedFilm);
		var left = 0;
		using var panel = new WatchLockPanel(sam.Pc.Flow!, sam.Pc.Session, new FriendsSwitch(sam.Pc.Inbox));
		panel.Show(new(sam.Locks.Locked.Single(), PartyGap.None), () => Task.FromResult<WatchTitleRef?>(null), () => left++);
		await panel.PrimaryCommand.ExecuteAsync(null);
		await Until(() => bob.Pc.Flow!.Pending is not null);
		panel.NotNowCommand.Execute(null);
		panel.NotNowCommand.Execute(null); // a double press leaves once
		Assert.Equal((1, false, false), (left, panel.IsOpen, sam.Pc.Session.IsActive));
		await Until(() => bob.Pc.Flow!.Pending is null);
	}

	[Fact]
	public async Task With_friends_off_the_lock_stays_and_the_panel_offers_to_turn_it_on()
	{
		var (sam, _) = await Locked(LockedFilm);
		await sam.Pc.Inbox.SetEnabledAsync(false);
		var held = (await sam.Gate.PassAsync(sam.Film)).Held;
		Assert.NotNull(held);
		using var panel = new WatchLockPanel(sam.Pc.Flow!, sam.Pc.Session, new FriendsSwitch(sam.Pc.Inbox));
		panel.Show(new(held, PartyGap.FriendLeft), () => Task.FromResult<WatchTitleRef?>(null), () => { });
		Assert.Equal(("Friends is off.", "Turn on"), (panel.Detail, panel.PrimaryText));
		await panel.PrimaryCommand.ExecuteAsync(null);
		await Until(() => panel.PrimaryText == "Invite Bob");
		Assert.Equal("Bob left the watch party.", panel.Detail);
	}

	private static WatchLockPanel Panel(Gated pc, PartyGap gap = PartyGap.None)
	{
		pc.Pc.CanShow = false; // a player's page: no invite card has a place over it
		pc.Pc.Flow!.Look();
		var panel = new WatchLockPanel(pc.Pc.Flow!, pc.Pc.Session, new FriendsSwitch(pc.Pc.Inbox));
		panel.Show(new(pc.Locks.Locked.Single(), gap), () => Task.FromResult<WatchTitleRef?>(Film), () => { });
		return panel;
	}

	private static async Task InOneParty(Gated sam, Gated bob)
	{
		await Ticking(() => sam.Pc.Session.IsConnected && bob.Pc.Session.IsConnected, sam.Pc, bob.Pc);
		Assert.Null((await sam.Gate.PassAsync(sam.Film)).Held);
		Assert.Null((await bob.Gate.PassAsync(bob.Film)).Held);
		Assert.Equal((0, 0), (sam.Pc.Titles.Opened, bob.Pc.Titles.Opened)); // the title waits on the player's page already: nothing opens over it
		foreach (var pc in new[] { sam.Pc, bob.Pc })
		{
			pc.CanShow = true; // the players are closed
			pc.Flow!.Look();
			Assert.DoesNotContain(pc.Said, line => line.Contains("ran out")); // no invite was missed
			Assert.Null(pc.Flow.Pending);
		}
	}

	/// <summary>Two people on their panels, with no card for either: one invites and the other joins; or both invite at once, and one of them is shown Join.</summary>
	[Theory]
	[InlineData(true, false)]
	[InlineData(false, false)]
	[InlineData(true, true)]
	[InlineData(false, true)]
	public async Task Two_on_their_panels_end_in_one_party_without_leaving_them(bool samFirst, bool atOnce)
	{
		var (sam, bob) = await Locked(LockedFilm);
		using var samsPanel = Panel(sam);
		using var bobsPanel = Panel(bob);
		var (first, second) = samFirst ? (samsPanel, bobsPanel) : (bobsPanel, samsPanel);
		await first.PrimaryCommand.ExecuteAsync(null);
		if (atOnce)
		{
			await second.PrimaryCommand.ExecuteAsync(null);
		}

		await Until(() => samsPanel.PrimaryText == "Join Bob" || bobsPanel.PrimaryText == "Join Sam");
		await Task.Delay(300); // what crossed has come
		var (joins, waits) = samsPanel.PrimaryText == "Join Bob" ? (samsPanel, bobsPanel) : (bobsPanel, samsPanel);
		Assert.Equal((true, false), (joins.CanPrimary, waits.CanPrimary));
		Assert.StartsWith("Waiting for", waits.Detail);
		Assert.EndsWith("invites you to watch together.", joins.Detail);
		await joins.PrimaryCommand.ExecuteAsync(null);
		await InOneParty(sam, bob);
	}

	[Fact]
	public async Task A_friends_invite_behind_another_friends_is_joined_from_the_panel_and_both_inviting_still_end_in_one()
	{
		var (sam, bob) = await Locked(LockedFilm);
		var bobAt = sam.Pc.Friend;
		var pat = Make("Pat");
		await pat.Inbox.SetEnabledAsync(true);
		Assert.True((await pat.Inbox.AcceptAsync(pat.Inbox.Ask(sam.Pc.Link))).Added);
		await Until(() => sam.Pc.Inbox.Book!.Asking().Count == 1);
		Assert.True((await sam.Pc.Inbox.AcceptAsync(sam.Pc.Inbox.Book!.Asking().Single())).Added);
		await Until(() => pat.Inbox.Recipients().Count == 1 && pat.Inbox.State == InboxLiveState.Live);
		using var samsPanel = Panel(sam);
		using var bobsPanel = Panel(bob);
		Assert.Null(await pat.Flow!.InviteAsync(pat.Friend));
		await Until(() => sam.Pc.Inbox.WaitingInvites.Count == 1);
		Assert.Equal("Invite Bob", samsPanel.PrimaryText); // Pat's is not for this
		await Task.WhenAll(samsPanel.PrimaryCommand.ExecuteAsync(null), bobsPanel.PrimaryCommand.ExecuteAsync(null));
		await Until(() => samsPanel.PrimaryText == "Join Bob" || bobsPanel.PrimaryText == "Join Sam");
		await Task.Delay(300);
		await (samsPanel.PrimaryText == "Join Bob" ? samsPanel : bobsPanel).PrimaryCommand.ExecuteAsync(null);
		await Ticking(() => sam.Pc.Session.IsConnected && bob.Pc.Session.IsConnected, sam.Pc, bob.Pc);
		Assert.Equal(bobAt.Id, sam.Pc.Flow!.With!.Id);
	}

	[Fact]
	public async Task After_a_dropped_line_both_have_the_panel_and_both_invite_at_once()
	{
		var timing = new RelayTiming { Idle = TimeSpan.FromSeconds(2), Retry = TimeSpan.FromMilliseconds(20), LongestRetry = TimeSpan.FromMilliseconds(100) };
		var (pcSam, pcBob) = await Friends(Make("Sam", relayTiming: timing), Make("Bob", relayTiming: timing));
		var (sam, bob) = (Gate(pcSam), Gate(pcBob));
		sam.Locks.Ask(pcSam.Friend, LockedFilm, null);
		await Until(() => bob.Locks.Of(LockedFilm) is not null);
		bob.Locks.Answer(bob.Locks.Of(LockedFilm)!, yes: true);
		await Until(() => sam.Locks.Locked.Count == 1);
		await Join(sam, bob);
		_room.Loses = true;
		_room.DropAll();
		await Ticking(() => !sam.Pc.Session.IsActive && !bob.Pc.Session.IsActive, sam.Pc, bob.Pc);
		_room.Loses = false;
		using var samsPanel = Panel(sam, PartyGap.Lost);
		using var bobsPanel = Panel(bob, PartyGap.Lost);
		var opened = bob.Pc.Titles.Opened;
		await Task.WhenAll(samsPanel.PrimaryCommand.ExecuteAsync(null), bobsPanel.PrimaryCommand.ExecuteAsync(null));
		await Until(() => samsPanel.PrimaryText == "Join Bob" || bobsPanel.PrimaryText == "Join Sam");
		await Task.Delay(300);
		await (samsPanel.PrimaryText == "Join Bob" ? samsPanel : bobsPanel).PrimaryCommand.ExecuteAsync(null);
		await Ticking(() => sam.Pc.Session.IsConnected && bob.Pc.Session.IsConnected, sam.Pc, bob.Pc);
		Assert.Equal(opened, bob.Pc.Titles.Opened);
	}

	// ---- the guard

	private sealed class Box : ILockedPlayer
	{
		public Guid? Item { get; set; }

		public bool Plays { get; set; }

		public int Pauses { get; private set; }

		public List<LockHold?> Shown { get; } = [];

		public Task PauseAsync()
		{
			(Plays, Pauses) = (false, Pauses + 1);
			return Task.CompletedTask;
		}

		public void Show(LockHold? hold) => Shown.Add(hold);
	}

	[Fact]
	public async Task What_plays_goes_on_in_the_party_and_stops_at_once_when_the_friend_leaves()
	{
		var (sam, bob) = await Locked(LockedShow);
		await Join(sam, bob);
		var box = new Box { Item = sam.Episode.Id, Plays = true };
		using var guard = new WatchLockGuard(sam.Gate, box, every: null);
		await guard.LookAsync();
		box.Item = sam.Special.Id; // the next episode, by itself
		await guard.LookAsync();
		Assert.Equal((true, 0), (box.Plays, box.Shown.Count));

		bob.Pc.Session.Leave(null);
		await Until(() => !sam.Pc.Session.IsActive);
		await guard.LookAsync();
		Assert.Equal((false, PartyGap.FriendLeft), (box.Plays, Assert.Single(box.Shown)!.Gap));

		box.Plays = true; // mpv's own Play, a remote, a media key
		await guard.LookAsync();
		Assert.Equal((false, 2), (box.Plays, box.Pauses));
		box.Item = sam.Other.Id; // what isn't locked goes on
		box.Plays = true;
		await guard.LookAsync();
		Assert.Equal((true, 2), (box.Plays, box.Shown.Count));
		Assert.Null(box.Shown[^1]);

		box.Item = sam.Episode.Id;
		await guard.LookAsync();
		Assert.False(box.Plays);
		await Join(bob, sam); // whoever invites
		await guard.LookAsync();
		Assert.Null(box.Shown[^1]);
		Assert.False(box.Plays); // it can go on; it doesn't by itself
	}

	[Fact]
	public async Task An_hour_of_looks_costs_one_request_and_a_failed_read_lets_nothing_go()
	{
		var (sam, _) = await Locked(LockedShow);
		var box = new Box { Item = sam.Film.Id, Plays = true };
		using var guard = new WatchLockGuard(sam.Gate, box, every: null);
		for (var second = 0; second < 3600; second++)
		{
			await guard.LookAsync();
		}

		Assert.Equal(sam.Film.Id, Assert.Single(sam.Read));
		Assert.True(box.Plays);

		box.Item = sam.Episode.Id;
		await guard.LookAsync();
		Assert.False(box.Plays);
		sam.Fails = true;
		for (var i = 0; i < 5; i++)
		{
			box.Plays = true;
			await guard.LookAsync();
			Assert.False(box.Plays);
		}

		Assert.NotNull(Assert.Single(box.Shown)); // the panel stayed up
	}

	[Fact]
	public async Task With_no_answer_from_the_server_a_held_title_stays_held_and_another_plays_and_is_asked_about_later_and_later()
	{
		var (sam, _) = await Locked(LockedFilm);
		var (reads, fails) = (0, true);
		var gate = new WatchLockGate(sam.Locks, sam.Party, id =>
		{
			reads++;
			return Task.FromResult(fails ? null : sam.Film);
		}, time: sam.Pc.Clock);
		var box = new Box { Item = sam.Film.Id, Plays = true };
		using var guard = new WatchLockGuard(gate, box, every: null);
		for (var second = 0; second < 3600; second++)
		{
			sam.Pc.Clock.Ahead += TimeSpan.FromSeconds(1);
			await guard.LookAsync();
		}

		Assert.True(box.Plays); // never read: it plays
		Assert.InRange(reads, 15, 25);
		fails = false;
		sam.Pc.Clock.Ahead += WatchLockGate.LongestRest;
		await guard.LookAsync();
		Assert.False(box.Plays);

		fails = true;
		gate.Forget(); // somebody else was signed in meanwhile
		box.Plays = true;
		await guard.LookAsync();
		Assert.False(box.Plays);
		Assert.NotNull(Assert.Single(box.Shown));
		sam.Locks.Forget(sam.Pc.Friend.Id); // the lock itself is over: no answer is needed for that
		await guard.LookAsync();
		Assert.Null(box.Shown[^1]);
	}

	[Fact]
	public async Task Another_devices_long_list_waits_for_its_first_title_only()
	{
		var (sam, _) = await Locked(LockedFilm);
		var (now, most, reads) = (0, 0, 0);
		var open = new TaskCompletionSource();
		var list = Enumerable.Range(0, 30).Select(i => Dto(BaseItemDto_Type.Movie, tmdb: $"{5000 + i}")).ToArray();
		var gate = new WatchLockGate(sam.Locks, sam.Party, async id =>
		{
			if (Interlocked.Increment(ref reads) > 1)
			{
				most = Math.Max(most, Interlocked.Increment(ref now));
				await open.Task;
				await Task.Yield();
				Interlocked.Decrement(ref now);
			}

			return list.FirstOrDefault(d => d.Id == id);
		});
		var pass = await gate.PassAsync(Queue(0, list)).WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Null(pass.Held);
		var first = Assert.IsType<BridgePlayRequest>(pass.Play);
		Assert.Equal((list[0].Id!.Value.ToString("N"), true), (Assert.Single(first.ItemIds), first.QueueFollows));
		open.SetResult();
		Assert.Equal(Queue(0, list).ItemIds, (await pass.Rest!.WaitAsync(TimeSpan.FromSeconds(10))).Queue.ItemIds);
		Assert.Equal(30, reads);
		Assert.InRange(most, 1, 3);
		await gate.PassAsync(Queue(0, list));
		Assert.Equal(30, reads); // all known now
	}

	// 1.26.1: none of the list is known yet: it stopped at the locked titles
	[Fact]
	public async Task Another_devices_mixed_list_goes_on_without_the_locked_titles_and_says_so()
	{
		var (sam, _) = await Locked(LockedFilm, LockedShow);
		var (before, last) = (Dto(BaseItemDto_Type.Movie, tmdb: "3001"), Dto(BaseItemDto_Type.Movie, tmdb: "3003"));
		BaseItemDto[] list = [before, sam.Other, sam.Film, last, sam.Episode];
		var gate = new WatchLockGate(sam.Locks, sam.Party, id => Task.FromResult(list.Append(sam.Show).FirstOrDefault(d => d.Id == id)));
		var pass = await gate.PassAsync(Queue(1, list));
		Assert.Equal((null, null), (pass.Held, pass.SkippedText));
		Assert.Equal(Queue(0, sam.Other).ItemIds, ((BridgePlayRequest)pass.Play).ItemIds);
		var rest = await pass.Rest!.WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(Queue(0, before, sam.Other, last).ItemIds, rest.Queue.ItemIds);
		Assert.Equal((1, "Skipped 2 titles you watch together with a friend."), (rest.Queue.Index, rest.SkippedText));

		// all known now: at once, and a locked one sent first still holds
		pass = await gate.PassAsync(Queue(1, list));
		Assert.Equal((3, null, "Skipped 2 titles you watch together with a friend."), (((BridgePlayRequest)pass.Play).ItemIds.Count, pass.Rest, pass.SkippedText));
		Assert.NotNull((await gate.PassAsync(Queue(2, list))).Held);
	}

	[Fact]
	public async Task Another_devices_list_on_a_very_slow_server_goes_on_with_what_is_known()
	{
		var (sam, _) = await Locked(LockedFilm);
		var (never, last) = (new TaskCompletionSource<BaseItemDto?>(), Dto(BaseItemDto_Type.Movie, tmdb: "3003"));
		BaseItemDto[] list = [sam.Other, sam.Film, last];
		var gate = new WatchLockGate(sam.Locks, sam.Party, id => id == last.Id ? never.Task : Task.FromResult(list.FirstOrDefault(d => d.Id == id)));
		Assert.InRange(gate.RestMost.TotalSeconds, 10, 18); // the player's own wait is 20 s
		gate.RestMost = TimeSpan.FromMilliseconds(300);
		var rest = await (await gate.PassAsync(Queue(0, list))).Rest!.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(Queue(0, sam.Other, last).ItemIds, rest.Queue.ItemIds);
		never.SetResult(null);
	}

	[Fact]
	public async Task A_dropped_line_has_two_minutes_and_then_it_pauses()
	{
		var timing = new RelayTiming { Idle = TimeSpan.FromSeconds(2), Retry = TimeSpan.FromMilliseconds(20), LongestRetry = TimeSpan.FromMilliseconds(100) };
		var (pcSam, pcBob) = await Friends(Make("Sam", relayTiming: timing), Make("Bob", relayTiming: timing));
		var (sam, bob) = (Gate(pcSam), Gate(pcBob));
		sam.Locks.Ask(pcSam.Friend, LockedFilm, null);
		await Until(() => bob.Locks.Of(LockedFilm) is not null);
		bob.Locks.Answer(bob.Locks.Of(LockedFilm)!, yes: true);
		await Until(() => sam.Locks.Locked.Count == 1);
		await Join(sam, bob);
		var box = new Box { Item = sam.Film.Id, Plays = true };
		using var guard = new WatchLockGuard(sam.Gate, box, every: null);
		await guard.LookAsync();

		_room.Loses = true;
		_room.DropAll();
		await Ticking(() => sam.Pc.Session.IsReconnecting || !sam.Pc.Session.IsActive, sam.Pc);
		await guard.LookAsync();
		Assert.True(box.Plays);
		await Ticking(() => !sam.Pc.Session.IsActive, sam.Pc); // the party itself gives up first
		await guard.LookAsync();
		Assert.True(box.Plays);
		Assert.Equal(PartyGap.Lost, sam.Party.Gap(sam.Locks.Locked.Single()));
		Assert.NotNull((await sam.Gate.PassAsync(sam.Film)).Held); // nothing new starts meanwhile

		sam.Pc.Clock.Ahead += TimeSpan.FromSeconds(125);
		await guard.LookAsync();
		Assert.Equal((false, PartyGap.Lost), (box.Plays, Assert.Single(box.Shown)!.Gap));

		_room.Loses = false;
		sam.Pc.Clock.Ahead = TimeSpan.Zero;
		await Join(sam, bob);
		await guard.LookAsync();
		Assert.Null(box.Shown[^1]);
	}

	[Fact]
	public async Task A_lock_agreed_in_the_middle_of_a_film_pauses_it()
	{
		var (sam, bob) = await Locked();
		var box = new Box { Item = sam.Film.Id, Plays = true };
		using var guard = new WatchLockGuard(sam.Gate, box, every: null);
		sam.Locks.Ask(sam.Pc.Friend, LockedFilm, null);
		await guard.LookAsync();
		Assert.True(box.Plays); // asked only
		await Until(() => bob.Locks.Of(LockedFilm) is not null);
		bob.Locks.Answer(bob.Locks.Of(LockedFilm)!, yes: true);
		await Until(() => sam.Locks.Locked.Count == 1);
		await guard.LookAsync();
		Assert.Equal((false, PartyGap.None), (box.Plays, Assert.Single(box.Shown)!.Gap));
		sam.Locks.Forget(sam.Pc.Friend.Id);
		await guard.LookAsync();
		Assert.Null(box.Shown[^1]); // ended: free again
	}
}
