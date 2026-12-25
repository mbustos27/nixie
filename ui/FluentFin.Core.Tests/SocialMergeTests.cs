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
	private readonly ConcurrentDictionary<string, int> _limitAsked = new(); // by PC: how often friend status asked for the profile's limit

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
		var session = new WatchTogetherSession(null, timer: false)
		{
			Relay = relay,
			RelayStandBy = TimeSpan.FromMilliseconds(50),
			Player = new WatchRelayTests.FakePlayer(),
			Identity = () => "server-1|user-1", // as the app: the server and the user signed in (a switch ends the party; a title is looked up as them)
		};
		// as the app: friend status asks whether this profile may send titles, for each title (here: no limit)
		pc.Status.MayNameTitles = _ =>
		{
			_limitAsked.AddOrUpdate(pc.Folder, 1, (_, n) => n + 1);
			return Task.FromResult<bool?>(true);
		};
		pc.Status.ProfileChanged();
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
		var askedBefore = _limitAsked.GetValueOrDefault(sam.Folder);
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat))); // what the player reports for the party's film
		await Until(() => bobsPage.Friends.Single().Line == "Watching Heat");
		Assert.Equal(("Watching Heat", FriendStatusKind.Watching), (bobsPage.Friends.Single().Line, bobsPage.Friends.Single().Kind));
		Assert.True(_limitAsked.GetValueOrDefault(sam.Folder) > askedBefore); // the title went out through the profile's limit check, as in the app
		Assert.Equal("server-1|user-1", sams.Session.Identity?.Invoke());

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
		await page.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
		await WatchRelayTests.Ended(sams.Session, "The watch party ended: you removed Bob from your friends."); // 1.23.6: over and its line, waited for together
		Assert.False(sams.Flow.HostsOneClick);
		Assert.Equal("Removed Bob, with what they sent.", page.Notice);

		await Until(() => bobs.Flow.Pending is null); // Bob's card goes with it
		Assert.Null(bobs.Flow.Pending);
		await Until(() => bobs.Said.Contains("Sam took the invite back."));
		Assert.DoesNotContain(bobs.Said, line => line.Contains("removed", StringComparison.OrdinalIgnoreCase)); // Bob is told what anyone is told

		// Undo brings the friend back, not the party
		await page.UndoDismissCommand.ExecuteAsync(null);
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
		await page.RemoveFriendCommand.ExecuteAsync(other.Me.Id);
		// 1.23.6: each party over and its line in, waited for together (a party that ends writes that it is over, then its line)
		await WatchRelayTests.Ended(removers.Session, $"The watch party ended: you removed {removed} from your friends.", sams.Session, bobs.Session);
		await Ticking(() => !others.Session.IsActive && others.Session.Status.Contains("left", StringComparison.Ordinal), sams, bobs);
		Assert.Equal((false, false), (sams.Session.IsActive, bobs.Session.IsActive));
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
		await page.RemoveFriendCommand.ExecuteAsync(casey.Me.Id);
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

	/// <summary>
	/// The inbox's switch turned off with an invite still out: the invite is taken back before the inbox closes, so the friend's card goes at once
	/// instead of staying until the invite runs out with a Join that can't work.
	/// </summary>
	[Fact]
	public async Task Turning_the_inbox_off_takes_back_the_invite_that_is_out_before_it_closes()
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		Assert.Null(await sams.Flow.InviteAsync(Friend(sam, bob), Film));
		await Until(() => bobs.Flow.Pending is not null);
		var card = bobs.Flow.Pending;

		await sam.Inbox.SetEnabledAsync(false);
		Assert.Equal((false, false, "The invite to Bob was taken back: you turned the friend inbox off."), (sams.Session.IsActive, sams.Flow.HostsOneClick, sams.Session.Status)); // as the switch's own call returns
		Assert.Null(sam.Inbox.Book); // and the inbox did close

		await Until(() => bobs.Flow.Pending is null); // Bob's card goes with it
		await Until(() => bobs.Said.Contains("Sam took the invite back."));
		Assert.Equal(WatchFlow.GoneText, await bobs.Flow.JoinAsync(card)); // a press that was already on its way joins nothing
		Assert.False(bobs.Session.IsActive);

		// on again: nothing of the old invite comes back, and a new one works
		await sam.Inbox.SetEnabledAsync(true);
		await Until(() => sam.Inbox.Recipients().Count == 1);
		await AWhile(sams, bobs);
		Assert.Equal((false, (PendingWatch?)null), (sams.Session.IsActive, bobs.Flow.Pending));
		await Together(sam, sams, bob, bobs);
	}

	/// <summary>The switch turned off during a one-click party, by either of the two: it ends on both PCs before the inbox closes, each with its own line.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Turning_the_inbox_off_ends_the_party_with_a_line_for_each(bool hostTurnsOff)
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		await Together(sam, sams, bob, bobs);
		var (pc, mine, others) = hostTurnsOff ? (sam, sams, bobs) : (bob, bobs, sams);

		await pc.Inbox.SetEnabledAsync(false);
		Assert.Equal((false, "The watch party ended: you turned the friend inbox off."), (mine.Session.IsActive, mine.Session.Status)); // as the switch's own call returns
		await Ticking(() => !others.Session.IsActive && others.Session.Status.Contains("left", StringComparison.Ordinal), sams, bobs); // 1.23.6: over and its line, together
		Assert.False(others.Session.IsActive);
		Assert.Contains("left", others.Session.Status, StringComparison.Ordinal);
		Assert.DoesNotContain("inbox", others.Session.Status, StringComparison.OrdinalIgnoreCase); // the friend is told what anyone is told
		Assert.False(sams.Flow.HostsOneClick);
	}

	/// <summary>
	/// Standby with an invite out, as the app's one handler runs it (<see cref="WatchFlow.PowerAsync"/>): the party ends and the word that its
	/// invite is off reaches the relay before the inbox's connection is let go, so the friend's card goes while this PC sleeps. Two handlers ran
	/// the inbox's first: the word was queued behind a closed connection until the PC woke.
	/// </summary>
	[Fact]
	public async Task Standby_with_an_invite_out_sends_the_word_that_it_is_off_before_the_inbox_is_let_go()
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		var bobsAddress = Friend(sam, bob);
		Assert.Null(await sams.Flow.InviteAsync(bobsAddress, Film));
		await Until(() => bobs.Flow.Pending is not null);

		await sams.Flow.PowerAsync(sleeps: true);
		Assert.Equal((false, WatchFlow.SleepText, false), (sams.Session.IsActive, sams.Session.Status, sam.Inbox.HasOutgoing(bobsAddress))); // nothing is left queued
		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State); // and the connection is let go
		await Until(() => bobs.Flow.Pending is null); // Bob's card goes now, not when Sam's PC wakes
		Assert.Contains("Sam took the invite back.", bobs.Said);

		// a wake that comes while standby is still on its way never leaves the inbox held
		var again = sams.Flow.PowerAsync(sleeps: true);
		await sams.Flow.PowerAsync(sleeps: false);
		await again;
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await Together(sam, sams, bob, bobs);
	}

	/// <summary>
	/// 1.23.1 (the 1.23.0 review): standby's work never runs under the flow's lock. <see cref="WatchFlow.PowerAsync"/> chains each call behind the
	/// last one inside that lock; a call that found nothing before it ran straight on, lock held, into the party's own lock (Leave). A direct invite
	/// that is looking up its address holds the party's lock and asks for the flow's: the two orders could meet at the instant the PC sleeps and
	/// neither would go on. Seen here from the party's own Changed, which Leave raises on the thread that called it.
	/// </summary>
	[Fact]
	public async Task Standby_never_ends_the_party_while_it_holds_the_flows_lock()
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		Assert.Null(await sams.Flow.InviteAsync(Friend(sam, bob), Film));
		await Until(() => bobs.Flow.Pending is not null);

		var flowsLock = (Lock)typeof(WatchFlow).GetField("_lock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(sams.Flow)!;
		var (changes, underTheLock) = (0, 0);
		sams.Session.Changed += () =>
		{
			Interlocked.Increment(ref changes);
			if (flowsLock.IsHeldByCurrentThread)
			{
				Interlocked.Increment(ref underTheLock);
			}
		};

		var asleep = sams.Flow.PowerAsync(sleeps: true); // nothing before it: the case that ran on under the lock
		Assert.False(flowsLock.IsHeldByCurrentThread);
		await asleep;
		Assert.Equal((false, WatchFlow.SleepText), (sams.Session.IsActive, sams.Session.Status));
		Assert.True(changes > 0, "the party said nothing as it ended, so this test saw nothing");
		Assert.Equal(0, underTheLock);
		await sams.Flow.PowerAsync(sleeps: false);
	}

	/// <summary>
	/// 1.23.2: the handler Windows calls for standby (<see cref="WatchFlow.Power"/>) has ended the party when it returns. With 1.23.1's
	/// yield the app's handler returned before the party's end had run, so a PC that suspends at once left the friend an invite that could
	/// not be joined. The work runs on another thread, never under the flow's lock.
	/// </summary>
	[Fact]
	public async Task Standbys_handler_returns_with_the_party_ended_and_ran_it_on_another_thread()
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		var bobsAddress = Friend(sam, bob);
		Assert.Null(await sams.Flow.InviteAsync(bobsAddress, Film));
		await Until(() => bobs.Flow.Pending is not null);

		var flowsLock = (Lock)typeof(WatchFlow).GetField("_lock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(sams.Flow)!;
		var (changes, onTheCallers, underTheLock) = (0, 0, 0);
		var handler = -1;
		sams.Session.Changed += () =>
		{
			Interlocked.Increment(ref changes);
			if (Environment.CurrentManagedThreadId == Volatile.Read(ref handler))
			{
				Interlocked.Increment(ref onTheCallers);
			}

			if (flowsLock.IsHeldByCurrentThread)
			{
				Interlocked.Increment(ref underTheLock);
			}
		};

		// as Windows calls it: a thread of its own, which the handler holds until the party has ended
		(bool Done, bool Active, string Status, bool Queued) seen = default;
		var windows = new Thread(() =>
		{
			Volatile.Write(ref handler, Environment.CurrentManagedThreadId);
			var done = sams.Flow.Power(sleeps: true);
			seen = (done, sams.Session.IsActive, sams.Session.Status, sam.Inbox.HasOutgoing(bobsAddress)); // read as the handler returns
		});
		windows.Start();
		Assert.True(windows.Join(TimeSpan.FromSeconds(20)), "the handler never returned");
		Assert.Equal((true, false, WatchFlow.SleepText, false), seen); // ended, and the word that the invite is off has left
		Assert.True(changes > 0, "the party said nothing as it ended, so this test saw nothing");
		Assert.Equal((0, 0), (onTheCallers, underTheLock));
		await Until(() => bobs.Flow.Pending is null); // Bob's card goes while Sam's PC sleeps

		// waking is not waited for, and the inbox comes back
		Assert.True(sams.Flow.Power(sleeps: false));
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
	}

	/// <summary>1.23.2: the handler waits <see cref="WatchFlow.SleepWithin"/> at most: an end that is held up does not hold Windows up.</summary>
	[Fact]
	public async Task Standbys_handler_gives_up_waiting_at_its_limit()
	{
		var (sam, bob) = await _w.Friends();
		var (sams, bobs) = (Watch(sam), Watch(bob));
		Assert.Null(await sams.Flow.InviteAsync(Friend(sam, bob), Film));
		await Until(() => bobs.Flow.Pending is not null);
		sams.Flow.SleepWithin = TimeSpan.FromMilliseconds(300);

		using var held = new ManualResetEventSlim();
		var first = 0;
		sams.Session.Changed += () =>
		{
			if (Interlocked.Exchange(ref first, 1) == 0)
			{
				held.Wait(TimeSpan.FromSeconds(30)); // something the party's end waits on
			}
		};

		var clock = System.Diagnostics.Stopwatch.StartNew();
		var done = await Task.Run(() => sams.Flow.Power(sleeps: true));
		var took = clock.Elapsed;
		held.Set();
		Assert.False(done);
		Assert.InRange(took, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(5));
		await Until(() => !sams.Session.IsActive); // the work went on by itself
		await sams.Flow.PowerAsync(sleeps: false);
	}

	/// <summary>The wake guard's waits and wall clock, in the test's hands: each look waits until the test ends that wait.</summary>
	private sealed class GuardClock
	{
		private readonly List<TaskCompletionSource> _waits = [];
		private DateTimeOffset _wall = DateTimeOffset.UtcNow;

		public GuardClock(WatchFlow flow)
		{
			flow.WallClock = () =>
			{
				var read = Interlocked.Increment(ref _asked);
				Asked?.Invoke(read); // outside the lock: what it does may read the clock itself
				lock (_waits)
				{
					return _wall;
				}
			};
			flow.WakeWait = _ =>
			{
				var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
				lock (_waits)
				{
					_waits.Add(wait);
				}

				return wait.Task;
			};
		}

		public int Looks
		{
			get
			{
				lock (_waits)
				{
					return _waits.Count;
				}
			}
		}

		private int _asked;

		/// <summary>Called as the wall clock is read, with which read it is (from 1), before the read gets its time.</summary>
		public Action<int>? Asked { get; set; }

		/// <summary>The wall clock moves by <paramref name="passed"/>, and the wait numbered <paramref name="wait"/> (from 0) ends.</summary>
		public void Pass(TimeSpan passed, int wait)
		{
			TaskCompletionSource ends;
			lock (_waits)
			{
				_wall += passed;
				ends = _waits[wait];
			}

			ends.SetResult();
		}
	}

	/// <summary>
	/// 1.23.2: nobody says the PC is back (the word the standby handler hears comes only with someone at the PC: not on a PC woken over the
	/// network and used from afar). The hold for sleep was kept then, and with it no connection and no retry until Nixie was restarted. The
	/// guard's look that comes late, the PC having slept meanwhile, lifts it.
	/// </summary>
	[Fact]
	public async Task Standby_with_no_word_that_the_PC_is_back_connects_again_once_it_has_slept()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		var clock = new GuardClock(sams.Flow);

		await sams.Flow.PowerAsync(sleeps: true);
		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State);
		Assert.Equal(1, clock.Looks);
		clock.Pass(sams.Flow.WakeLook, 0); // the seconds before the PC really sleeps: a look in time changes nothing
		await Until(() => clock.Looks == 2);
		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State);

		clock.Pass(TimeSpan.FromHours(1), 1); // it slept: this look was due an hour ago
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await sams.Flow.Guarding;
		Assert.Equal(2, clock.Looks); // and the guard is over
	}

	/// <summary>1.23.2: a sleep that was called off (the word came, the PC never slept, no word that it is back): held 30 seconds at most.</summary>
	[Fact]
	public async Task Standby_that_never_slept_connects_again_at_the_guards_limit()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		var clock = new GuardClock(sams.Flow);
		var looks = (int)(sams.Flow.WakeAtLatest / sams.Flow.WakeLook);
		Assert.InRange(looks, 5, 60);

		await sams.Flow.PowerAsync(sleeps: true);
		for (var i = 0; i < looks - 1; i++)
		{
			clock.Pass(sams.Flow.WakeLook, i);
			await Until(() => clock.Looks == i + 2);
		}

		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State); // not early: the PC may be about to sleep
		clock.Pass(sams.Flow.WakeLook, looks - 1);
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await sams.Flow.Guarding;
	}

	/// <summary>
	/// 1.23.2: the word that the PC is back connects at once and ends the guard; a guard of an earlier sleep never lifts the hold of a later
	/// one; and a word that comes twice, or after the guard, is as once.
	/// </summary>
	[Fact]
	public async Task The_word_that_the_PC_is_back_ends_the_guard_and_an_old_guard_lifts_nothing()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		var clock = new GuardClock(sams.Flow);

		await sams.Flow.PowerAsync(sleeps: true);
		var first = sams.Flow.Guarding;
		Assert.True(sams.Flow.Power(sleeps: false));
		await Until(() => sam.Inbox.State == InboxLiveState.Live); // at once: no look was needed
		Assert.True(sams.Flow.Power(sleeps: false)); // Windows' other word for the same wake
		await sams.Flow.PowerAsync(sleeps: false);
		Assert.Equal(InboxLiveState.Live, sam.Inbox.State);

		await sams.Flow.PowerAsync(sleeps: true); // asleep again: its own guard waits (the second wait)
		Assert.Equal(2, clock.Looks);
		clock.Pass(TimeSpan.FromHours(1), 0); // the first sleep's guard looks, late
		await first;
		await sams.Flow.PowerAsync(sleeps: true); // (behind anything the old guard had asked for; held already: nothing new)
		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State);

		await sams.Flow.PowerAsync(sleeps: false);
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
	}

	private static bool HeldForSleep(FriendInbox inbox)
	{
		var holds = (HashSet<string>)typeof(FriendInbox).GetField("_holds", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(inbox)!;
		var gate = (Lock)typeof(FriendInbox).GetField("_lock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(inbox)!;
		lock (gate)
		{
			return holds.Contains(FriendInbox.Sleep);
		}
	}

	/// <summary>
	/// 1.23.4: the hold for sleep is placed and then something of it throws (here a listener of the inbox's, as its connection stops). The guard
	/// was started only after a hold that returned, so this hold had none: with no word that the PC is back, the inbox stayed off until Nixie
	/// was restarted. The guard starts either way, and its late look connects again.
	/// </summary>
	[Fact]
	public async Task Standby_whose_hold_threw_still_has_its_guard_and_connects_again_once_it_has_slept()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		var clock = new GuardClock(sams.Flow);
		await Until(() => sam.Inbox.State == InboxLiveState.Live);

		var threw = 0;
		void Throws()
		{
			if (sam.Inbox.State == InboxLiveState.Stopped) // the connection has just been let go: inside the hold
			{
				Interlocked.Increment(ref threw);
				throw new InvalidOperationException("a listener that fails");
			}
		}

		sam.Inbox.Changed += Throws;
		await sams.Flow.PowerAsync(sleeps: true); // (standby itself goes on: the handler never sees the fault)
		sam.Inbox.Changed -= Throws;
		Assert.True(threw > 0, "the hold did not throw, so this test saw nothing");
		Assert.True(HeldForSleep(sam.Inbox));
		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State);
		Assert.Equal(1, clock.Looks); // the guard is there and waits for its first look

		clock.Pass(TimeSpan.FromHours(1), 0); // it slept, and nobody says it is back
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await sams.Flow.Guarding;
		Assert.False(HeldForSleep(sam.Inbox));
		Assert.Equal("Connected. What friends send arrives at once.", sam.Inbox.StatusText); // what Settings and the Friends page read
	}

	/// <summary>
	/// 1.23.4: a guard's look and a new word that the PC goes to sleep, close together. The guard saw that its sleep was still the last one,
	/// and only then asked for the connection; the new word took its place in between. The old guard's asking then ran behind it, lifted the new
	/// sleep's hold and ended the new sleep's guard. Now the asking carries the guard's sleep and does nothing for another one.
	/// </summary>
	[Fact]
	public async Task A_guard_that_looks_as_the_PC_goes_to_sleep_again_leaves_the_new_sleeps_hold_and_guard()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		var clock = new GuardClock(sams.Flow);
		await Until(() => sam.Inbox.State == InboxLiveState.Live);

		await sams.Flow.PowerAsync(sleeps: true); // the clock's first read: the first guard begins
		var first = sams.Flow.Guarding;
		Assert.Equal(1, clock.Looks);
		var asleepAgain = "the first guard never looked";
		clock.Asked = read =>
		{
			// the second read is the first guard's look, just after it saw that its sleep is still the last one: the new word comes here, whole
			if (read == 2)
			{
				try
				{
					asleepAgain = sams.Flow.PowerAsync(sleeps: true).Wait(TimeSpan.FromSeconds(30)) ? "" : "the new word was not done in time";
				}
				catch (Exception ex)
				{
					asleepAgain = ex.ToString();
				}
			}
		};
		clock.Pass(TimeSpan.FromHours(1), 0); // the first guard's look, late: it asks for the connection
		await first.WaitAsync(TimeSpan.FromSeconds(60));
		Assert.Equal("", asleepAgain); // the new word got in between, or this test saw nothing

		Assert.True(HeldForSleep(sam.Inbox)); // the new sleep's hold is still on
		var second = sams.Flow.Guarding;
		Assert.NotSame(first, second);
		Assert.Equal(2, clock.Looks);
		clock.Pass(sams.Flow.WakeLook, 1); // and its guard still looks: in time, nothing changes
		await Until(() => clock.Looks == 3);
		Assert.False(second.IsCompleted);
		Assert.True(HeldForSleep(sam.Inbox));
		Assert.NotEqual(InboxLiveState.Live, sam.Inbox.State);

		clock.Pass(TimeSpan.FromHours(1), 2); // the new sleep is over: its own guard connects
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await second;
		Assert.False(HeldForSleep(sam.Inbox));
	}

	/// <summary>
	/// 1.23.4 (the review of the hardening): a second word that the PC goes to sleep, while the first sleep's hold is still on, whose party's
	/// end throws. The word had already ended the first sleep's guard (it took the next number), and its own guard was started only around
	/// the hold, which it never reached: the hold had no guard, and the inbox stayed off until Nixie was restarted. The guard now starts
	/// whatever throws after the number is taken.
	/// </summary>
	[Fact]
	public async Task A_second_sleep_whose_party_end_throws_still_has_a_guard_and_connects_again_once_it_has_slept()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		var clock = new GuardClock(sams.Flow);
		await Until(() => sam.Inbox.State == InboxLiveState.Live);

		await sams.Flow.PowerAsync(sleeps: true);
		var first = sams.Flow.Guarding;
		Assert.Equal(1, clock.Looks);
		Assert.True(HeldForSleep(sam.Inbox));

		// the party's end (Leave) cancels what it was gathering: a listener of that which fails makes it throw
		var threw = 0;
		using var gathering = new CancellationTokenSource();
		gathering.Token.Register(() =>
		{
			Interlocked.Increment(ref threw);
			throw new InvalidOperationException("a listener that fails");
		});
		var gather = typeof(WatchTogetherSession).GetField("_gather", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
		gather.SetValue(sams.Session, gathering);

		await sams.Flow.PowerAsync(sleeps: true); // (standby itself goes on: the handler never sees the fault)
		gather.SetValue(sams.Session, null); // (the throw left it in place; the test's own, taken back before it is disposed)
		Assert.Equal(1, threw); // the party's end did throw, or this test saw nothing
		Assert.True(HeldForSleep(sam.Inbox)); // the first sleep's hold is still on
		Assert.Equal(2, clock.Looks); // and the second sleep has its guard

		clock.Pass(sams.Flow.WakeLook, 0); // the first guard's look: it is over, a newer word came
		await first.WaitAsync(TimeSpan.FromSeconds(30));
		Assert.True(HeldForSleep(sam.Inbox));

		clock.Pass(TimeSpan.FromHours(1), 1); // it slept, and nobody says it is back
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await sams.Flow.Guarding;
		Assert.False(HeldForSleep(sam.Inbox));
		Assert.Equal("Connected. What friends send arrives at once.", sam.Inbox.StatusText);
	}

	/// <summary>A context that takes what is posted to it and never runs it: a thread that is busy, as a window's while it waits.</summary>
	private sealed class NeverRuns : SynchronizationContext
	{
		public override void Post(SendOrPostCallback d, object? state)
		{
		}

		public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();
	}

	/// <summary>
	/// 1.23.2: each word takes its place among the others on the caller's thread, before the call returns, and none of the work needs that
	/// thread: "asleep" then "back", handled close together, always ends connected, also from a thread that runs nothing posted to it.
	/// </summary>
	[Fact]
	public async Task Asleep_then_back_close_together_ends_connected_whatever_the_callers_thread()
	{
		var (sam, _) = await _w.Friends();
		var sams = Watch(sam);
		_ = new GuardClock(sams.Flow);
		sams.Flow.SleepWithin = TimeSpan.FromMilliseconds(1);

		Task last = Task.CompletedTask;
		var caller = new Thread(() =>
		{
			SynchronizationContext.SetSynchronizationContext(new NeverRuns());
			for (var i = 0; i < 20; i++)
			{
				_ = sams.Flow.Power(sleeps: true); // (its wait may run out: the work goes on behind it)
				_ = sams.Flow.Power(sleeps: false);
			}

			last = sams.Flow.PowerAsync(sleeps: false);
		});
		caller.Start();
		Assert.True(caller.Join(TimeSpan.FromSeconds(30)));
		await last.WaitAsync(TimeSpan.FromSeconds(30));
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
	}

	/// <summary>
	/// Closing Nixie, the three steps run one after another as the app runs them (Watch together, friend status, the inbox): the invite that is
	/// out is taken back, friends read Offline, and nothing of this PC's asks the relay or a room for anything afterwards.
	/// </summary>
	[Fact]
	public async Task Closing_nixie_runs_watch_together_then_friend_status_then_the_inbox_and_each_leaves_cleanly()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		var (sams, bobs) = (Watch(sam), Watch(bob));
		Assert.Null(await sams.Flow.InviteAsync(Friend(sam, bob), Film));
		await Until(() => bobs.Flow.Pending is not null);
		var address = sam.Me; // a closed inbox has none

		await sams.Flow.CloseAsync();
		Assert.Equal((false, false), (sams.Session.IsActive, sams.Flow.HostsOneClick));
		Assert.NotNull(sam.Inbox.Book); // the inbox is still there for the step after it
		await sam.Status.DisposeAsync();
		await sam.Inbox.DisposeAsync();
		Assert.Equal(((FriendRequests?)null, false), (sam.Inbox.Book, sam.Status.IsOn));

		await Until(() => bobs.Flow.Pending is null);
		Assert.Contains("Sam took the invite back.", bobs.Said);
		await Until(() => bob.Status.Of(address) is { Known: true, Presence.State: PresenceState.Offline }); // the goodbye, not a 15-minute wait
		var (calls, rooms) = (_w.Relay.CallsBy(address), _room.Opened);
		await AWhile(sams, bobs);
		Assert.Equal((calls, rooms), (_w.Relay.CallsBy(address), _room.Opened));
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
