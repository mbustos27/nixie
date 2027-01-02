using System.Text;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Locks;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.26 (Watch together lock): the agreement between two PCs over a stand-in relay. Nothing is locked before both said yes, ending takes both, and both
/// end up the same whatever is lost, doubled, late or said at the same moment. A friend's word is read as a stranger's.
/// </summary>
public sealed partial class WatchLocksTests : IDisposable
{
	private static readonly PackTitle Show = new(PackTitle.Show, "Example Show", 2020, Tmdb: "1001", Tvdb: "2002");
	private static readonly PackTitle Film = new(PackTitle.Movie, "Example Film", 1999, Tmdb: "1001"); // the show's number: the kinds keep them apart

	private readonly StatusWorld _w = new();
	private readonly List<WatchLocks> _made = [];

	public void Dispose()
	{
		_made.ForEach(l => l.Dispose());
		_w.Dispose();
	}

	private sealed class Clock(StatusWorld w) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => w.Now;
	}

	private sealed class Store(string path) : ILockStore
	{
		private readonly FileLockStore _file = new(path);

		public bool Fails { get; set; }

		public bool Busy { get; set; }

		public LockLoad Read() => Busy ? new([], Busy: true) : _file.Read();

		public bool Save(IReadOnlyList<LockEntry> entries) => !Fails && _file.Save(entries);
	}

	private sealed record Pc(StatusPc At, WatchLocks Locks, Store Store)
	{
		public string Who { get; set; } = "server|user";

		public LockState? State(PackTitle title) => Locks.Of(title)?.State;
	}

	private Pc With(StatusPc at)
	{
		Pc? pc = null;
		var store = new Store(Path.Combine(at.Folder, FileLockStore.FileName));
		var locks = new WatchLocks(store, at.Inbox, () => pc!.Who, new Clock(_w));
		_made.Add(locks);
		return pc = new Pc(at, locks, store);
	}

	private async Task<(Pc Sam, Pc Alex)> Friends()
	{
		var (sam, alex) = await _w.Friends();
		return (With(sam), With(alex));
	}

	private async Task Until(Func<bool> what)
	{
		await FriendInboxLiveTests.Until(() =>
		{
			_made.ForEach(l => l.Look());
			return what();
		});
	}

	private async Task<(Pc Sam, Pc Alex)> Agreed()
	{
		var (sam, alex) = await Friends();
		Assert.True(sam.Locks.Ask(alex.At.Me, Show, null).Done);
		await Until(() => alex.State(Show) == LockState.Question);
		Assert.True(alex.Locks.Answer(alex.Locks.Of(Show)!, yes: true).Done);
		await Until(() => sam.State(Show) == LockState.Locked && alex.Locks.Of(Show)!.IsSeen);
		return (sam, alex);
	}

	[Fact]
	public async Task Nothing_is_locked_before_the_friend_says_yes_and_then_it_is_on_both()
	{
		var (sam, alex) = await Friends();
		var said = sam.Locks.Ask(alex.At.Me, Show, null);
		Assert.Equal((true, "Asked Bob. Nothing is locked until they say yes."), (said.Done, said.Text));
		await Until(() => alex.State(Show) == LockState.Question && sam.Locks.Of(Show)!.IsSeen);
		Assert.Equal((0, 0, LockState.Asked), (sam.Locks.Locked.Count, alex.Locks.Locked.Count, sam.State(Show)));
		Assert.Null(alex.State(Film)); // another kind with the same number

		Assert.Equal("You and Sam watch this only together.", alex.Locks.Answer(alex.Locks.Of(Show)!, yes: true).Text);
		Assert.Single(alex.Locks.Locked);
		await Until(() => sam.Locks.Locked.Count == 1);
	}

	[Fact]
	public async Task A_no_or_a_take_back_locks_nothing_and_it_can_be_asked_again()
	{
		var (sam, alex) = await Friends();
		sam.Locks.Ask(alex.At.Me, Show, null);
		await Until(() => alex.State(Show) == LockState.Question);
		alex.Locks.Answer(alex.Locks.Of(Show)!, yes: false);
		await Until(() => sam.Locks.Of(Show) is null);

		Assert.True(sam.Locks.Ask(alex.At.Me, Show, null).Done);
		await Until(() => alex.State(Show) == LockState.Question);
		var old = alex.Locks.Of(Show)!;
		Assert.True(sam.Locks.TakeBack(sam.Locks.Of(Show)!).Done);
		await Until(() => alex.Locks.Of(Show) is null);
		Assert.Equal((false, WatchLocks.GoneText), (alex.Locks.Answer(old, yes: true).Done, alex.Locks.Answer(old, yes: true).Text)); // a page drawn before
		Assert.Empty(alex.Locks.Locked);
	}

	[Fact]
	public async Task Both_asking_at_the_same_moment_is_an_agreement_on_one_lock()
	{
		var (sam, alex) = await Friends();
		await alex.At.Inbox.Hold(FriendInbox.Sleep, true);
		await sam.At.Inbox.Hold(FriendInbox.Sleep, true);
		sam.Locks.Ask(alex.At.Me, Show, null);
		alex.Locks.Ask(sam.At.Me, Show with { Name = "Another name", Tmdb = null }, null); // one id in common is enough
		await alex.At.Inbox.Hold(FriendInbox.Sleep, false);
		await sam.At.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => sam.Locks.Locked.Count == 1 && alex.Locks.Locked.Count == 1);
		Assert.Equal(sam.Locks.Locked[0].Id, alex.Locks.Locked[0].Id);
		Assert.Equal((1, 1), (sam.Locks.Live.Count, alex.Locks.Live.Count));
	}

	[Fact]
	public async Task Ending_takes_both_and_a_no_keeps_it_until_it_is_asked_again()
	{
		var (sam, alex) = await Agreed();
		Assert.True(sam.Locks.AskToEnd(sam.Locks.Of(Show)!).Done);
		await Until(() => alex.State(Show) == LockState.EndQuestion);
		Assert.Equal((1, 1), (sam.Locks.Locked.Count, alex.Locks.Locked.Count)); // it holds meanwhile

		Assert.True(alex.Locks.KeepIt(alex.Locks.Of(Show)!).Done);
		await Until(() => sam.State(Show) == LockState.Locked);
		Assert.True(sam.Locks.Of(Show)!.EndDeclined);

		Assert.True(alex.Locks.AskToEnd(alex.Locks.Of(Show)!).Done); // the other way round now: Sam's declined ask is no yes to it
		await Until(() => sam.State(Show) == LockState.EndQuestion);
		Assert.Equal(LockState.EndAsked, alex.State(Show));
		Assert.True(sam.Locks.AskToEnd(sam.Locks.Of(Show)!).Done);
		await Until(() => alex.Locks.Locked.Count == 0);
		Assert.Empty(sam.Locks.Locked);
	}

	[Fact]
	public async Task With_no_answer_for_three_days_it_can_be_ended_alone_and_the_friend_is_told()
	{
		var (sam, alex) = await Agreed();
		await alex.At.Inbox.Hold(FriendInbox.Sleep, true);
		sam.Locks.AskToEnd(sam.Locks.Of(Show)!);
		Assert.False(sam.Locks.EndAlone(sam.Locks.Of(Show)!).Done);
		_w.Skew += TimeSpan.FromDays(2.9);
		Assert.False(sam.Locks.CanEndAlone(sam.Locks.Of(Show)!));
		_w.Skew += TimeSpan.FromDays(0.2);
		Assert.True(sam.Locks.EndAlone(sam.Locks.Of(Show)!).Done);
		Assert.Empty(sam.Locks.Locked);

		LockEntry? heard = null;
		alex.Locks.Heard += (_, now) => heard = now.State == LockState.Ended ? now : heard;
		await alex.At.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => alex.Locks.Locked.Count == 0 && heard is not null);
	}

	[Fact]
	public async Task A_restart_keeps_both_sides_and_what_was_not_sent_yet()
	{
		var (sam, alex) = await Agreed();
		await sam.At.Inbox.Hold(FriendInbox.Sleep, true); // no line: the word waits, and its queue goes with the window
		sam.Locks.AskToEnd(sam.Locks.Of(Show)!);
		sam.Locks.Dispose();
		await sam.At.Status.DisposeAsync();
		await sam.At.Inbox.DisposeAsync();

		var again = With(_w.Make("Sam", sam.At.Folder, sam.At.Settings));
		Assert.Equal(LockState.EndAsked, again.State(Show)); // before the inbox runs, and with Friends off
		Assert.Single(again.Locks.Locked);
		await again.At.Inbox.StartAsync();
		await Until(() => alex.State(Show) == LockState.EndQuestion);
	}

	/// <summary>The same PC with its locks' file as it was in <paramref name="from"/>, or with none.</summary>
	private Pc WithFile(Pc pc, string? from)
	{
		pc.Locks.Dispose();
		_made.Remove(pc.Locks);
		foreach (var name in new[] { FileLockStore.FileName, FileLockStore.FileName + ".bak" })
		{
			File.Delete(Path.Combine(pc.At.Folder, name));
		}

		if (from is not null)
		{
			File.Copy(from, Path.Combine(pc.At.Folder, FileLockStore.FileName));
		}

		return With(pc.At);
	}

	private async Task KeepTwice(Pc sam, Pc alex)
	{
		for (var i = 0; i < 2; i++) // Sam's counter goes on
		{
			sam.Locks.AskToEnd(sam.Locks.Of(Show)!);
			sam.Locks.TakeBack(sam.Locks.Of(Show)!);
		}

		await Until(() => alex.Locks.Of(Show)!.Theirs.No == sam.Locks.Of(Show)!.Mine.No && sam.Locks.Of(Show)!.IsSeen);
	}

	[Fact]
	public async Task A_lost_file_leaves_the_friend_locked_to_nobody()
	{
		var (sam, alex) = await Agreed();
		await KeepTwice(sam, alex);
		sam = WithFile(sam, null);
		Assert.Empty(sam.Locks.Locked);
		alex.Locks.AskToEnd(alex.Locks.Of(Show)!);
		await Until(() => alex.Locks.Locked.Count == 0);
	}

	[Fact]
	public async Task After_a_lost_file_the_same_question_ends_the_old_lock_and_is_seen()
	{
		var (sam, alex) = await Agreed();
		await KeepTwice(sam, alex);
		sam = WithFile(sam, null);
		Assert.True(sam.Locks.Ask(alex.At.Me, Show, null).Done);
		await Until(() => alex.Locks.Locked.Count == 0 && alex.State(Show) == LockState.Question);
		Assert.True(alex.Locks.Answer(alex.Locks.Of(Show)!, yes: true).Done);
		await Until(() => sam.Locks.Locked.Count == 1 && alex.Locks.Locked.Count == 1);
	}

	[Fact]
	public async Task An_older_copy_of_the_file_is_heard_again()
	{
		var (sam, alex) = await Agreed();
		var older = Path.Combine(sam.At.Folder, "older");
		File.Copy(Path.Combine(sam.At.Folder, FileLockStore.FileName), older);
		await KeepTwice(sam, alex);
		sam = WithFile(sam, older);
		sam.Locks.AskToEnd(sam.Locks.Of(Show)!);
		await Until(() => alex.State(Show) == LockState.EndQuestion);
		alex.Locks.AskToEnd(alex.Locks.Of(Show)!);
		await Until(() => alex.Locks.Locked.Count == 0 && sam.Locks.Locked.Count == 0);
	}

	[Fact]
	public async Task A_lost_pack_is_sent_again()
	{
		var (sam, alex) = await Friends();
		var alexsTaker = alex.At.Inbox.TakesLock;
		var lost = 0;
		alex.At.Inbox.TakesLock = _ => lost++; // read there and lost: as on a Nixie before 1.26
		sam.Locks.Ask(alex.At.Me, Show, null);
		await Until(() => lost == 1 && !sam.Locks.Of(Show)!.Due);
		alex.At.Inbox.TakesLock = alexsTaker;
		Assert.False(WatchLockText.NeedsNewer(sam.Locks.Of(Show)!, _w.Now));
		_w.Skew += TimeSpan.FromDays(1.1);
		Assert.True(WatchLockText.NeedsNewer(sam.Locks.Of(Show)!, _w.Now));
		sam.Locks.Look();
		Assert.Null(alex.Locks.Of(Show));
		_w.Skew += TimeSpan.FromDays(2);
		await Until(() => alex.State(Show) == LockState.Question && sam.Locks.Of(Show)!.IsSeen);
		Assert.False(WatchLockText.NeedsNewer(sam.Locks.Of(Show)!, _w.Now)); // it has come: they only haven't answered
	}

	[Fact]
	public async Task It_belongs_to_the_profile_that_agreed()
	{
		var (sam, alex) = await Agreed();
		sam.Who = "server|child";
		Assert.Empty(sam.Locks.Locked);
		Assert.Null(sam.Locks.Of(Show));
		Assert.Equal("Another profile on this PC has this with Bob.", sam.Locks.Ask(alex.At.Me, Show, null).Text);
		sam.Who = "server|user";
		Assert.Single(sam.Locks.Locked);
	}

	[Fact]
	public async Task One_lock_for_a_title_and_a_second_friend_is_told_apart()
	{
		var (sam, alex) = await Agreed();
		var pat = With(_w.Make("Pat"));
		await _w.Befriend(sam.At, pat.At);
		Assert.Equal((false, "You and Bob watch this only together."), (sam.Locks.Ask(pat.At.Me, Show, null).Done, sam.Locks.Ask(pat.At.Me, Show, null).Text));
		pat.Locks.Ask(sam.At.Me, Show, null);
		await Until(() => sam.Locks.Live.Count == 2);
		var question = sam.Locks.Live.Single(e => e.FriendId == pat.At.Me.Id);
		Assert.Equal((false, "You and Bob watch this only together."), (sam.Locks.Answer(question, yes: true).Done, sam.Locks.Answer(question, yes: true).Text));
		Assert.Single(sam.Locks.Locked);
		Assert.Equal(LockState.Locked, alex.State(Show));
	}

	[Fact]
	public async Task A_removed_friend_ends_it_on_both_and_hears_no_reason()
	{
		var (sam, alex) = await Agreed();
		sam.At.Inbox.Book!.Remove(alex.At.Me);
		Assert.Single(sam.Locks.Locked); // the Undo is still there
		sam.Locks.Forget(alex.At.Me.Id);
		Assert.Empty(sam.Locks.Locked);
		await Until(() => alex.Locks.Locked.Count == 0);
	}

	[Fact]
	public async Task A_pack_that_cannot_be_kept_stays_on_the_relay_and_nothing_is_agreed_unsaved()
	{
		var (sam, alex) = await Friends();
		sam.Store.Fails = true;
		Assert.Equal((false, WatchLocks.NotSavedText), (sam.Locks.Ask(alex.At.Me, Show, null).Done, sam.Locks.Ask(alex.At.Me, Show, null).Text));
		Assert.Empty(sam.Locks.Live);
		sam.Store.Fails = false;
		alex.Store.Fails = true;
		sam.Locks.Ask(alex.At.Me, Show, null);
		await Until(() => !sam.Locks.Of(Show)!.Due);
		await Task.Delay(200);
		Assert.Empty(alex.Locks.Live);
		alex.Store.Fails = false;
		await alex.At.Inbox.Hold(FriendInbox.Sleep, true); // the next connection brings it
		await alex.At.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => alex.State(Show) == LockState.Question);
	}

	[Fact]
	public void A_file_in_use_is_not_taken_for_no_locks_and_a_damaged_one_has_its_copy()
	{
		var at = _w.Make("Sam");
		var pc = With(at);
		pc.Store.Busy = true;
		Assert.True(pc.Locks.IsUnread);
		pc.Store.Busy = false;
		Assert.False(pc.Locks.IsUnread);

		var path = Path.Combine(at.Folder, "x", FileLockStore.FileName);
		var store = new FileLockStore(path);
		var entry = new LockEntry(LockWord.NewId(), "NXI1-x", "f", "Alex", Show, new(LockWord.Ask, 1), new());
		Assert.True(store.Save([entry]));
		Assert.True(store.Save([entry, entry with { Id = LockWord.NewId() }]));
		File.WriteAllText(path, "{ \"Format\": 1, \"Lo");
		Assert.Equal(entry, Assert.Single(store.Read().Entries));
		File.WriteAllText(path, "{ \"Format\": 9 }");
		Assert.True(store.Read().Newer);
	}

	// ---- a friend's word is a stranger's

	private static LockWord Word(string what, int no = 1, int seen = 0, string? id = null) => new(id ?? new string('a', 32), Show, what, no, seen, 1_700_000_000_000);

	[Fact]
	public void Words_that_are_none_are_dropped()
	{
		Assert.NotNull(LockWord.Clean(Word(LockWord.Ask)));
		Assert.Null(LockWord.Clean(Word("unlock")));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask, no: 0)));
		Assert.Null(LockWord.Clean(Word(LockWord.Got)));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask, no: int.MaxValue)));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask, seen: -1)));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask, id: "../../x")));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask) with { Version = 2 }));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask) with { At = long.MaxValue }));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask) with { Title = Show with { Tmdb = null, Tvdb = "a/b" } }));
		Assert.Null(LockWord.Clean(Word(LockWord.Ask) with { Title = Show with { Kind = "episode" } }));
		Assert.Equal(200, LockWord.Clean(Word(LockWord.Ask) with { Title = Show with { Name = new string('x', 5000) } })!.Title.Name.Length);
		Assert.Equal(LockWord.MaxDevices, LockWord.Clean(Word(LockWord.Ask) with { Devices = [.. Enumerable.Range(0, 30).Select(_ => LockWord.NewId())] })!.Devices!.Count);
	}

	[Fact]
	public void Only_what_a_friend_may_say_changes_a_lock()
	{
		var asked = new LockEntry(new string('a', 32), "c", "f", "Alex", Show, new(), new(), "p").Say(LockWord.Ask, 1_700_000_000_000);
		var locked = asked.Take(Word(LockWord.Yes, 1, 1));
		Assert.Equal(LockState.Locked, locked.State);
		Assert.Equal(LockState.Declined, locked.Take(Word(LockWord.Back, 2, 1)).State); // taken back as the yes was on its way
		Assert.Equal(LockState.Locked, locked.Take(Word(LockWord.End, 1, 1)).State); // an old counter
		var ending = locked.Take(Word(LockWord.End, 2, 1));
		Assert.Equal(LockState.EndQuestion, ending.State);
		var kept = ending.Say(LockWord.Keep, 1_700_000_100_000);
		Assert.Equal(LockState.Locked, kept.State);
		Assert.Equal(LockState.EndQuestion, kept.Take(Word(LockWord.End, 3, 2)).State); // asked again after a no
		Assert.Equal(LockState.Ended, kept.Take(Word(LockWord.Over, 3, 1) with { At = 1_700_000_000_000 + (4L * 86_400_000) }).State); // it crossed the no: the last word stands on both
		Assert.Equal((LockState.Ended, LockWord.Over), (asked.Take(Word(LockWord.No_, 1, 1)).Take(Word(LockWord.Yes, 2, 1)).State, asked.Take(Word(LockWord.No_, 1, 1)).Take(Word(LockWord.Yes, 2, 1)).Mine.What)); // a no is the last word: they have an older copy, and are told
		Assert.Equal(LockState.Locked, locked.Take(Word(LockWord.Keep, 2, 900)).State);
		Assert.Equal((LockWord.Ask, 901, true), (locked.Take(Word(LockWord.Keep, 2, 900)).Mine.What, locked.Take(Word(LockWord.Keep, 2, 900)).Mine.No, locked.Take(Word(LockWord.Keep, 2, 900)).Due)); // they saw more than this copy knows of: said again above it
	}

	[Fact]
	public async Task A_yes_nobody_asked_for_locks_nothing_and_a_stranger_is_not_heard()
	{
		var (sam, alex) = await Friends();
		Assert.True(alex.At.Inbox.SendLock(sam.At.Me, Word(LockWord.Yes) with { Reply = 1 }));
		await Until(() => alex.At.Inbox.HasOutgoing(sam.At.Me) == false);
		await Task.Delay(200);
		Assert.Empty(sam.Locks.Live);

		var (lockedSam, lockedAlex) = (sam, alex);
		lockedSam.Locks.Ask(alex.At.Me, Film, null);
		await Until(() => lockedAlex.State(Film) == LockState.Question);
		var id = lockedSam.Locks.Of(Film)!.Id;
		var pat = With(_w.Make("Pat"));
		await _w.Befriend(sam.At, pat.At);
		pat.At.Inbox.SendLock(sam.At.Me, Word(LockWord.Yes, 5, 1, id)); // another friend, with the lock's own id
		await Until(() => !pat.At.Inbox.HasOutgoing(sam.At.Me));
		await Task.Delay(200);
		Assert.Equal(LockState.Asked, sam.State(Film));
		Assert.Empty(sam.Locks.Locked);
	}

	[Fact]
	public void The_wire_is_as_written_down_for_the_tv()
	{
		using var w = new StringWriter();
		var word = Word(LockWord.End, 3, 2) with { Reply = 1, Kept = 2, Devices = [new string('b', 32)] };
		Assert.Equal("{\"i\":\"" + new string('a', 32) + "\",\"t\":{\"k\":\"show\",\"n\":\"Example Show\",\"y\":2020,\"tmdb\":\"1001\",\"tvdb\":\"2002\"},\"w\":\"end\",\"q\":3,\"a\":2,\"at\":1700000000000,\"v\":1,\"r\":1,\"e\":2,\"d\":[\"" + new string('b', 32) + "\"]}",
			System.Text.Json.JsonSerializer.Serialize(word, LockWord.Options));
		var (me, to) = (InboxIdentity.Create("Alex"), InboxIdentity.Create("Sam"));
		var opened = SealedPack.Open(SealedPack.SealLock(word, me, to.Me), to, [me.Me]);
		Assert.Equal((true, LockWord.End, 3), (opened.IsOk, opened.Lock!.What, opened.Lock.No));
		var long_ = word with { Title = Show with { Name = new string('\u00e9', 200), Imdb = new string('1', 20) }, Devices = [.. Enumerable.Range(0, 8).Select(_ => LockWord.NewId())] };
		Assert.True(SealedPack.Open(SealedPack.SealLock(long_, me, to.Me), to, [me.Me]).IsOk); // the longest there is fits
	}

	/// <summary>
	/// Two sides, every word they may say at any moment, packs lost, doubled and in any order: once each has the other's last word both stand the same. Then
	/// the same with a side that loses its file now and then, or gets an older copy of it back.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Whatever_happens_on_the_way_both_end_up_the_same(bool filesToo)
	{
		var somebody = InboxIdentity.Create("x").Me;
		LockEntry? Hear(LockEntry? e, LockWord word, long now) => e is null ? LockEntry.First(somebody, word, now) : e.Take(word, now);
		for (var seed = 0; seed < 4000; seed++)
		{
			var dice = new Random(seed);
			var now = 1_700_000_000_000L;
			var id = LockWord.NewId();
			LockEntry Blank(string friend) => new(id, "c", friend, friend, Show, new(), new(), "p");
			var (a, b) = ((LockEntry?)Blank("b").Say(LockWord.Ask, now), (LockEntry?)Blank("a"));
			List<(bool ToA, LockWord Word)> way = [(false, a!.Word())];
			var (hadA, hadB) = (new List<LockEntry?>(), new List<LockEntry?>());
			for (var step = 0; step < 14; step++)
			{
				now += dice.Next(2) == 0 ? 60_000 : 86_400_000L * 2;
				hadA.Add(a);
				hadB.Add(b);
				if (filesToo && dice.Next(7) == 0)
				{
					var (ofA, lost) = (dice.Next(2) == 0, dice.Next(3) == 0);
					var older = lost ? null : (ofA ? hadA : hadB)[dice.Next(hadA.Count)];
					(a, b) = ofA ? (older, b) : (a, older);
					continue;
				}

				if (dice.Next(2) == 0 && way.Count > 0)
				{
					var at = dice.Next(way.Count);
					var (toA, word) = way[at];
					(a, b) = toA ? (Hear(a, word, now), b) : (a, Hear(b, word, now));
					if (dice.Next(3) != 0)
					{
						way.RemoveAt(at); // else it comes again later
					}

					continue;
				}

				var mine = dice.Next(2) == 0;
				if ((mine ? a : b) is not { } e)
				{
					continue;
				}

				var says = e.State switch
				{
					LockState.Asked => LockWord.Back,
					LockState.Question => dice.Next(4) == 0 ? LockWord.No_ : LockWord.Yes,
					LockState.Locked => LockWord.End,
					LockState.EndAsked when now - e.Mine.At >= LockEntry.EndAloneAfter.TotalMilliseconds => LockWord.Over,
					LockState.EndAsked => LockWord.Keep,
					LockState.EndQuestion => dice.Next(2) == 0 ? LockWord.Keep : LockWord.End,
					_ => null,
				};
				if (says is null || (mine ? false : e.Theirs.No == 0))
				{
					continue;
				}

				e = e.Say(says, now);
				(a, b) = mine ? (e, b) : (a, e);
				if (dice.Next(4) != 0)
				{
					way.Add((!mine, e.Word())); // else lost
				}
			}

			for (var i = 0; i < (filesToo ? 4 : 2); i++) // what is sent again until it is seen
			{
				b = a is null ? b : Hear(b, a.Word(), now);
				a = b is null ? a : Hear(a, b.Word(), now);
			}

			if (filesToo && a is not { IsLive: true } && b is not { IsLive: true })
			{
				continue; // over on both, or unknown
			}

			Assert.True(a is not null && b is not null, $"seed {seed}: {a?.State} and {b?.State}");
			var mirrored = a.State switch
			{
				LockState.Asked => LockState.Question,
				LockState.EndAsked => LockState.EndQuestion,
				LockState.EndQuestion => LockState.EndAsked,
				var same => same,
			};
			Assert.True(mirrored == b.State, $"seed {seed}: {a.State} and {b.State}; {a.Mine} {b.Mine}");
		}
	}
}
