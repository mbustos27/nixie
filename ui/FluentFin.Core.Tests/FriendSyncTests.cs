using System.Net;
using System.Text;
using System.Text.Json;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend sync, docs/FRIEND-INBOX.md): sealed values, shared lists that merge, and whole devices talking through a stand-in relay.</summary>
public sealed class FriendSyncTests
{
	private static readonly DateTimeOffset Start = new(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);

	private static PackTitle Film(int n, string? name = null) => new(PackTitle.Movie, name ?? $"Film {n}", 2000, Tmdb: (1000 + n).ToString());

	private static WatchedTitle Episode(int show, int season, int episode) => new(new PackTitle(PackTitle.Show, $"Show {show}", 2010, Tvdb: (500 + show).ToString()), season, episode);

	private static WatchEntry Left(WatchedTitle what, int seconds, DateTimeOffset at, bool finished = false) => new(what, seconds, 3600, finished, at.ToUnixTimeMilliseconds());

	// ---- the sealed value
	[Fact]
	public void A_value_opens_for_its_reader_only_and_says_little_by_its_size()
	{
		var (sam, alex, eve) = (InboxIdentity.Create("Sam"), InboxIdentity.Create("Alex"), InboxIdentity.Create("Eve"));
		SyncValue Value(string film) => SyncValue.Of(ValueKind.Presence, "", 5, new Presence(PresenceState.Playing, new WatchedTitle(Film(1, film)), 90));

		var text = Value("Up").Seal(sam, alex.Me)!;
		var (from, value) = SyncValue.Open(text, alex, [eve.Me, sam.Me])!.Value;
		Assert.Equal("Sam", from.Name);
		Assert.Equal(new Presence(PresenceState.Playing, new WatchedTitle(Film(1, "Up")), 90), value.Read<Presence>());
		Assert.Equal(text.Length, Value("A considerably longer title").Seal(sam, alex.Me)!.Length);

		Assert.Null(SyncValue.Open(text, eve, [sam.Me])); // not for Eve
		Assert.Null(SyncValue.Open(text, alex, [eve.Me])); // Sam isn't added
		Assert.Null(SyncValue.Open(text[..^6] + "AAAAAA", alex, [sam.Me]));
	}

	[Fact]
	public void A_pack_is_never_read_as_a_value_nor_a_value_as_a_pack()
	{
		var (sam, alex) = (InboxIdentity.Create("Sam"), InboxIdentity.Create("Alex"));
		var pack = SealedPack.Seal(SuggestionPack.Create([Film(1)], null, Start), sam, alex.Me)!;
		var value = SyncValue.Of(ValueKind.Watch, "", 1, WatchHistory.Empty).Seal(sam, alex.Me)!;
		Assert.Null(SyncValue.Open("NXT1." + pack[5..], alex, [sam.Me]));
		Assert.False(SealedPack.Open("NXS1." + value[5..], alex, [sam.Me]).IsOk);
	}

	[Fact]
	public void What_a_friend_sends_is_cleaned_before_it_is_shown()
	{
		var bad = new WatchHistory([
			Left(new WatchedTitle(Film(1, "Good\u202Ename")), 10, Start),
			Left(new WatchedTitle(Film(2) with { Tmdb = "../../x" }), 10, Start),
			Left(new WatchedTitle(Film(3)), -5, Start),
			Left(new WatchedTitle(Film(4), 1, 2), 10, Start.AddMinutes(1)),
			null!,
		]);
		var clean = WatchHistory.Clean(bad).Entries;
		Assert.Equal(["Film 4", "Goodname"], clean.Select(e => e.What.Title.Name));
		Assert.Null(clean[0].What.Season); // a film has no episode
		Assert.Empty(WatchHistory.Clean(new WatchHistory(null!)).Entries);
		Assert.Equal(new Presence(PresenceState.Playing), Presence.Clean(new Presence(PresenceState.Playing))); // 1.23: playing, and not said what (a profile with an age limit)
		Assert.Equal(new Presence(PresenceState.Paused), Presence.Clean(new Presence(PresenceState.Paused, new WatchedTitle(new PackTitle("game", "x", Tmdb: "1")), 40))); // a title that can't be shown goes, with the place in it
		Assert.Equal(PresenceState.Online, new Presence(PresenceState.Playing).WithoutTitle().State); // a friend who gets no titles is told Online
		Assert.Null(Presence.Clean(new Presence((PresenceState)99)));
	}

	// ---- resume
	[Fact]
	public void Resume_offers_the_newest_place_from_another_device_and_only_when_it_helps()
	{
		var what = Episode(1, 2, 3);
		ResumeOffer? For(int here, DateTimeOffset? hereAt, params WatchEntry[] laptop) =>
			ResumeOffer.For(what, TimeSpan.FromSeconds(here), hereAt, [("Laptop", new WatchHistory(laptop)), ("Desk", new WatchHistory([Left(what, 100, Start.AddDays(-1))]))]);

		var offer = For(0, null, Left(what, 2590, Start))!;
		Assert.Equal(("Laptop", 2590), (offer.Device, offer.Entry.Position));
		Assert.Null(For(0, Start.AddMinutes(1), Left(what, 2590, Start))); // this PC knows something newer
		Assert.Null(For(2575, null, Left(what, 2590, Start))); // as good as there
		Assert.Null(For(0, null, Left(what, 3590, Start, finished: true))); // finished there: not the day-old place on Desk either
		Assert.Equal("Desk", For(0, null, Left(Episode(1, 2, 4), 2590, Start))!.Device); // another episode
	}

	[Fact]
	public void The_same_title_matches_by_any_shared_id_but_never_a_film_with_a_show()
	{
		var a = Film(1) with { Imdb = "tt1" };
		Assert.True(WatchedTitle.SameIds(a, new PackTitle(PackTitle.Movie, "x", Tmdb: "9", Imdb: "TT1")));
		Assert.False(WatchedTitle.SameIds(a, a with { Kind = PackTitle.Show }));
		Assert.False(WatchedTitle.SameIds(new PackTitle(PackTitle.Movie, "x"), new PackTitle(PackTitle.Movie, "x")));
	}

	// ---- shared lists
	[Fact]
	public void Two_copies_edited_apart_end_up_the_same_in_either_order()
	{
		var sam = SharedList.Create("Movie night", "sam", ["alex"], Start);
		sam.Add(Film(1), Start);
		sam.Add(Film(2), Start);
		var alex = SharedList.Join(sam.Id, "alex", "sam", sam.Copy(), Start);
		sam.Remove(Film(1), Start.AddMinutes(1));
		sam.Add(Film(3), Start.AddMinutes(2));
		alex.Add(Film(4), Start.AddMinutes(1));
		alex.Remove(Film(2), Start.AddMinutes(3));
		alex.Rename("Date night", Start.AddMinutes(3));

		var (fromSam, fromAlex) = (sam.Copy(), alex.Copy());
		Assert.True(sam.Merge("alex", fromAlex, Start.AddHours(1)));
		Assert.True(alex.Merge("sam", fromSam, Start.AddHours(1)));
		Assert.Equal(["Film 3", "Film 4"], sam.Titles.Select(t => t.Title.Name));
		Assert.Equal(sam.Titles, alex.Titles);
		Assert.Equal(("Date night", "Date night"), (sam.Name, alex.Name));
		Assert.False(sam.Merge("alex", alex.Copy(), Start.AddHours(1))); // nothing new: no more news to send
	}

	[Fact]
	public void An_old_copy_never_brings_a_removed_title_back_and_a_slow_clock_still_wins_its_own_edit()
	{
		var sam = SharedList.Create("L", "sam", ["alex"], Start);
		sam.Add(Film(1), Start);
		var old = sam.Copy();
		var alex = SharedList.Join(sam.Id, "alex", "sam", old, Start);
		alex.Remove(Film(1), Start.AddHours(-3)); // Alex's clock is three hours slow
		sam.Merge("alex", alex.Copy(), Start.AddMinutes(1));
		Assert.Empty(sam.Titles);
		sam.Merge("alex", old, Start.AddMinutes(2));
		Assert.Empty(sam.Titles);
	}

	[Fact]
	public void A_change_from_far_in_the_future_is_ignored()
	{
		var sam = SharedList.Create("L", "sam", ["alex"], Start);
		sam.Add(Film(1), Start);
		sam.Merge("alex", new ListCopy("Mine now", Start.AddYears(5).ToUnixTimeMilliseconds(), [new ListEntry(Film(1), "alex", Start.AddYears(5).ToUnixTimeMilliseconds(), true)], []), Start);
		Assert.Equal(("L", 1), (sam.Name, sam.Titles.Count));
	}

	[Fact]
	public void A_match_needs_everyones_vote_and_nobody_votes_for_someone_else()
	{
		var sam = SharedList.Create("L", "sam", ["alex", "kim"], Start);
		sam.Add(Film(1), Start);
		sam.Vote(Film(1), true);
		var yes = new ListCopy("L", 0, [], [new ListVote(Film(1), true)]);
		sam.Merge("alex", yes, Start);
		Assert.Empty(sam.Matches);
		sam.Merge("kim", yes, Start);
		Assert.Equal("Film 1", Assert.Single(sam.Matches).Title.Name);
		Assert.Equal(["alex", "kim", "sam"], sam.VotesFor(Film(1)).For.Order());
		Assert.Single(sam.Copy().Votes); // only Sam's own goes out
		sam.Vote(Film(1), null);
		Assert.Empty(sam.Matches);
	}

	[Fact]
	public void A_full_list_with_long_names_and_a_full_set_of_marks_fits_a_slot()
	{
		var random = new Random(7);
		string Name() => new([.. Enumerable.Range(0, 80).Select(_ => (char)random.Next('A', 'z'))]);
		PackTitle Title() => new(PackTitle.Movie, Name(), 1990, random.Next(1, 9999999).ToString(), "tt" + random.Next(1000000, 99999999), random.Next(1, 9999999).ToString());
		var list = SharedList.Create("L", "0123456789abcdef0123456789abcdef", ["alex"], Start);
		for (var i = 0; i < SharedList.MaxMarks; i++)
		{
			var gone = Title();
			list.Add(gone, Start);
			list.Remove(gone, Start);
		}

		for (var i = 0; i < SharedList.MaxTitles; i++)
		{
			var t = Title();
			Assert.True(list.Add(t, Start));
			list.Vote(t, true);
		}

		Assert.False(list.Add(Title(), Start));
		var text = SyncValue.Of(ValueKind.List, list.Id, 1, list.Copy()).Seal(InboxIdentity.Create("A"), InboxIdentity.Create("B").Me);
		Assert.NotNull(text);
	}

	// ---- devices through the relay
	[Fact]
	public async Task A_friend_sees_only_what_was_shared_and_an_own_device_sees_all()
	{
		var w = new World();
		var (sam, laptop, alex, kim) = (w.Device("Sam"), w.Device("Laptop"), w.Device("Alex"), w.Device("Kim"));
		sam.Contacts = [new(laptop.Me, IsMine: true), new(alex.Me, Share: SyncShare.Presence), new(kim.Me)];
		laptop.Contacts = [new(sam.Me, IsMine: true)];
		alex.Contacts = kim.Contacts = [new(sam.Me)];
		await w.Everyone(); // lets each other in

		sam.Sync.Record(Left(new WatchedTitle(Film(1)), 2590, w.Now));
		sam.Sync.Now(new Presence(PresenceState.Playing, new WatchedTitle(Film(1)), 2590));
		w.Now += FriendSync.RefusedWait;
		await w.Everyone();
		await w.Everyone();

		Assert.Equal(2590, Assert.Single(laptop.Sync.HistoryOf(sam.Me).Entries).Position);
		Assert.Equal("Film 1", laptop.Sync.PresenceOf(sam.Me).What!.Title.Name);
		Assert.Equal("Sam", laptop.Sync.ResumeFor(new WatchedTitle(Film(1)), TimeSpan.Zero, null)!.Device);
		Assert.Equal(new Presence(PresenceState.Online), alex.Sync.PresenceOf(sam.Me));
		Assert.Empty(alex.Sync.HistoryOf(sam.Me).Entries);
		Assert.Equal(PresenceState.Offline, kim.Sync.PresenceOf(sam.Me).State);
		Assert.DoesNotContain("Film", string.Join(' ', w.Relay.Slots.Values.Select(s => s.Body)));
	}

	[Fact]
	public async Task Nothing_goes_out_twice_until_half_its_time_is_up_and_presence_runs_out_alone()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence | SyncShare.Watching);
		await w.Settle();
		sam.Sync.InFront = true;
		await sam.Sync.TickAsync();
		var before = w.Relay.Writes;
		await sam.Sync.TickAsync();
		Assert.Equal(before, w.Relay.Writes);
		w.Now += TimeSpan.FromMinutes(2);
		Assert.Equal(1, (await sam.Sync.TickAsync()).Written); // presence only: the titles last 30 days

		await alex.Sync.TickAsync();
		Assert.Equal(PresenceState.Online, alex.Sync.PresenceOf(sam.Me).State);
		w.Now += TimeSpan.FromMinutes(4);
		Assert.Equal(PresenceState.Offline, alex.Sync.PresenceOf(sam.Me).State); // Sam's PC lost power
	}

	/// <summary>
	/// 1.23 (the security review's S2): the date in a status is its sender's word. One near long.MaxValue made the arithmetic throw, which ended the
	/// status loop for every friend, at every start, for as long as the relay kept the value. It is dropped, and the others are read.
	/// </summary>
	[Theory]
	[InlineData(long.MaxValue)]
	[InlineData(long.MaxValue - 1000)]
	[InlineData(long.MaxValue / 2)]
	public async Task A_status_with_an_absurd_date_from_one_friend_is_dropped_and_the_others_are_still_read(long at)
	{
		var w = new World();
		var (sam, alex, kim) = (w.Device("Sam"), w.Device("Alex"), w.Device("Kim"));
		sam.Contacts = [new(alex.Me, Share: SyncShare.Presence), new(kim.Me, Share: SyncShare.Presence)];
		alex.Contacts = [new(sam.Me, Share: SyncShare.Presence)];
		kim.Contacts = [new(sam.Me, Share: SyncShare.Presence)];
		var bad = SyncValue.Of(ValueKind.Presence, "", at, new Presence(PresenceState.Online));
		w.Relay.Put(sam.Me.BoxHash, alex.Me.BoxHash, "zz", bad.Seal(alex.Id, sam.Me)!, 600);

		await w.Everyone(); // lets each other in
		w.Now += FriendSync.RefusedWait;
		await w.Everyone();
		await w.Everyone(); // no step threw

		Assert.True(sam.Sync.BadValues >= 1);
		Assert.Equal("date", sam.Sync.LastBadValue);
		Assert.Equal(PresenceState.Online, sam.Sync.PresenceOf(kim.Me).State); // the other friend's is read
		Assert.Equal(PresenceState.Online, sam.Sync.PresenceOf(alex.Me).State); // and the same friend's real one after it

		// a day ahead is still a clock that differs; two days is not
		var near = SyncValue.Of(ValueKind.Presence, "", w.Now.AddHours(23).ToUnixTimeMilliseconds(), new Presence(PresenceState.Online));
		var far = SyncValue.Of(ValueKind.Presence, "", w.Now.AddDays(2).ToUnixTimeMilliseconds(), new Presence(PresenceState.Online));
		var before = sam.Sync.BadValues;
		w.Relay.Put(sam.Me.BoxHash, alex.Me.BoxHash, "zy", near.Seal(alex.Id, sam.Me)!, 600);
		await sam.Sync.TickAsync();
		Assert.Equal(before, sam.Sync.BadValues);
		w.Relay.Put(sam.Me.BoxHash, alex.Me.BoxHash, "zx", far.Seal(alex.Id, sam.Me)!, 600);
		await sam.Sync.TickAsync();
		Assert.Equal(before + 1, sam.Sync.BadValues);
	}

	[Fact]
	public async Task Going_offline_is_seen_at_the_next_look()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence);
		await w.Settle();
		Assert.Equal(PresenceState.Online, alex.Sync.PresenceOf(sam.Me).State);
		await sam.Sync.GoOfflineAsync();
		await alex.Sync.TickAsync();
		Assert.Equal(PresenceState.Offline, alex.Sync.PresenceOf(sam.Me).State);
	}

	[Fact]
	public async Task Taking_a_share_back_and_removing_a_friend_delete_what_the_relay_holds_even_after_a_restart()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence | SyncShare.Watching);
		sam.Sync.Record(Left(new WatchedTitle(Film(1)), 100, w.Now));
		await w.Settle();
		Assert.Equal(2, w.Relay.From(sam.Me));
		sam.Contacts = [new(alex.Me, Share: SyncShare.Presence)];
		sam.Restart();
		await sam.Sync.TickAsync();
		Assert.Equal(1, w.Relay.From(sam.Me));

		sam.Contacts = [];
		sam.Restart();
		await sam.Sync.TickAsync();
		Assert.Equal(0, w.Relay.From(sam.Me));
		Assert.DoesNotContain((sam.Me.BoxHash, alex.Me.BoxHash), w.Relay.Grants);
	}

	/// <summary>1.23: two new friends let each other in a second apart, and the one who wrote first waited ten minutes to be seen.</summary>
	[Fact]
	public async Task A_write_that_was_turned_away_is_tried_again_soon_twice_and_then_every_ten_minutes()
	{
		var w = new World();
		var (sam, alex) = (w.Device("Sam"), w.Device("Alex"));
		sam.Contacts = [new(alex.Me, Share: SyncShare.Presence)];
		await sam.Sync.TickAsync(); // Alex hasn't let Sam in
		var refused = w.Relay.Refused;
		Assert.True(refused > 0);
		await sam.Sync.TickAsync();
		Assert.Equal(refused, w.Relay.Refused); // not at every step

		w.Now += FriendSync.RefusedSooner[0];
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 1, w.Relay.Refused);
		w.Now += FriendSync.RefusedSooner[0];
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 1, w.Relay.Refused); // the second wait is longer
		w.Now += FriendSync.RefusedSooner[1];
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 2, w.Relay.Refused);
		w.Now += FriendSync.RefusedSooner[1];
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 2, w.Relay.Refused); // and from the third on, ten minutes
		w.Now += FriendSync.RefusedWait;
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 3, w.Relay.Refused);

		alex.Contacts = [new(sam.Me)];
		await alex.Sync.TickAsync();
		w.Now += FriendSync.RefusedWait;
		await sam.Sync.TickAsync();
		await alex.Sync.TickAsync();
		Assert.Equal(PresenceState.Online, alex.Sync.PresenceOf(sam.Me).State);

		// let in again after a break: it starts with the short wait again
		alex.Contacts = [];
		await alex.Sync.TickAsync();
		w.Now += TimeSpan.FromMinutes(20);
		await sam.Sync.TickAsync();
		refused = w.Relay.Refused;
		w.Now += FriendSync.RefusedSooner[0];
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 1, w.Relay.Refused);
	}

	/// <summary>1.23: a friend on an older Nixie, or with friend status off, turns every write away: asked every ten minutes for as long as Nixie was open.</summary>
	[Fact]
	public async Task After_five_tries_a_box_that_keeps_turning_a_write_away_is_asked_every_hour_until_its_owner_shows_up()
	{
		var w = new World();
		var (sam, alex) = (w.Device("Sam"), w.Device("Alex"));
		sam.Contacts = [new(alex.Me, Share: SyncShare.Presence)];
		var tries = 0;
		foreach (var wait in new[] { TimeSpan.Zero, FriendSync.RefusedSooner[0], FriendSync.RefusedSooner[1], FriendSync.RefusedWait, FriendSync.RefusedWait })
		{
			w.Now += wait;
			await sam.Sync.TickAsync();
			Assert.Equal(++tries, w.Relay.Refused);
		}

		Assert.Equal(FriendSync.RefusedTries, tries);
		Assert.Equal(w.Now + FriendSync.RefusedLater, sam.Sync.NextDue); // and the app is told when, so it need not ask every step
		for (var i = 0; i < 5; i++)
		{
			w.Now += FriendSync.RefusedWait;
			await sam.Sync.TickAsync();
		}

		Assert.Equal(tries, w.Relay.Refused); // 50 minutes on: not once
		w.Now += FriendSync.RefusedLater;
		await sam.Sync.TickAsync();
		Assert.Equal(tries + 1, w.Relay.Refused);

		// Alex's Nixie starts sharing with Sam: it has friend status now, so it is tried at once
		alex.Contacts = [new(sam.Me, Share: SyncShare.Presence)];
		await alex.Sync.TickAsync();
		await sam.Sync.TickAsync(); // reads it
		await sam.Sync.TickAsync(); // and writes
		await alex.Sync.TickAsync();
		Assert.Equal((tries + 1, PresenceState.Online), (w.Relay.Refused, alex.Sync.PresenceOf(sam.Me).State));
	}

	/// <summary>1.23: a friend who gets titles got an empty history too, before anything was watched: a second slot that said "titles" to the relay.</summary>
	[Fact]
	public async Task A_friend_who_gets_titles_gets_no_history_slot_while_there_is_no_history()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence | SyncShare.Watching);
		await w.Settle();
		Assert.Equal(1, w.Relay.From(sam.Me)); // the presence alone
		Assert.True(alex.Sync.HasPresenceOf(sam.Me));
		Assert.False(sam.Sync.HasPresenceOf(alex.Me)); // Alex shares nothing: not "offline", unknown
		Assert.NotNull(alex.Sync.NextLapse);
		Assert.True(sam.Sync.HoldsAnything);

		sam.Contacts = [];
		await sam.Sync.TickAsync();
		Assert.Equal((true, PresenceState.Offline), (sam.Sync.HoldsAnything, (await Seen(alex, sam)).State)); // removed: Alex's device is told "offline", kept a minute
		w.Now += TimeSpan.FromMinutes(2);
		await sam.Sync.TickAsync();
		Assert.False(sam.Sync.HoldsAnything);

		static async Task<Presence> Seen(Device by, Device of)
		{
			await by.Sync.TickAsync();
			return by.Sync.PresenceOf(of.Me);
		}
	}

	[Fact]
	public async Task Contacts_that_are_not_loaded_yet_take_nobodys_access_back()
	{
		var w = new World();
		var (sam, _) = w.Friends(SyncShare.Presence);
		await w.Settle();
		var (calls, grants) = (w.Relay.Calls, w.Relay.Grants.Count);
		sam.Contacts = null;
		sam.Restart();
		await sam.Sync.TickAsync();
		Assert.Equal((calls, grants), (w.Relay.Calls, w.Relay.Grants.Count));
	}

	[Fact]
	public async Task Off_contacts_nobody_and_turning_it_off_wipes_the_relay()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence | SyncShare.Watching);
		sam.Enabled = false;
		await sam.Sync.TickAsync();
		await sam.Sync.GoOfflineAsync();
		Assert.Equal(0, w.Relay.Calls);

		sam.Enabled = true;
		await w.Settle();
		w.Relay.Down = true;
		Assert.Equal(InboxFailure.Offline, await sam.Sync.TurnOffAsync()); // says it didn't work
		w.Relay.Down = false;
		Assert.Equal(InboxFailure.None, await sam.Sync.TurnOffAsync());
		Assert.Equal(0, w.Relay.From(sam.Me));
		Assert.DoesNotContain(w.Relay.Grants, g => g.Box == sam.Me.BoxHash);
	}

	[Fact]
	public async Task An_old_value_played_back_by_the_relay_changes_nothing()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Watching);
		sam.Sync.Record(Left(new WatchedTitle(Film(1)), 100, w.Now));
		await w.Settle();
		var (key, old) = w.Relay.Slots.Single(s => s.Key.Writer == sam.Me.BoxHash);
		w.Now += TimeSpan.FromMinutes(1);
		sam.Sync.Record(Left(new WatchedTitle(Film(1)), 900, w.Now));
		await w.Everyone();
		Assert.Equal(900, alex.Sync.HistoryOf(sam.Me).Entries[0].Position);

		w.Relay.Slots[key] = old with { Id = 9999 };
		await alex.Sync.TickAsync();
		Assert.Equal(900, alex.Sync.HistoryOf(sam.Me).Entries[0].Position);
	}

	[Fact]
	public async Task A_presence_the_relay_keeps_past_its_time_runs_out_anyway()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence);
		await w.Settle();
		var (key, slot) = w.Relay.Slots.Single(s => s.Key.Writer == sam.Me.BoxHash);
		w.Relay.Slots[key] = slot with { Id = 9999, Expires = DateTimeOffset.MaxValue };
		await alex.Sync.TickAsync();
		Assert.Equal(PresenceState.Online, alex.Sync.PresenceOf(sam.Me).State);
		w.Now += TimeSpan.FromMinutes(26);
		alex.Restart();
		await alex.Sync.TickAsync();
		Assert.Equal(PresenceState.Offline, alex.Sync.PresenceOf(sam.Me).State);
	}

	[Fact]
	public async Task A_shared_list_is_an_invitation_first_then_both_edit_it()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		await w.Settle();
		var id = sam.Sync.CreateList("Movie night", [alex.Me]);
		sam.Sync.WithLists(l => l[id].Add(Film(1), w.Now));
		await w.Everyone();
		var invitation = Assert.Single(alex.Sync.Invitations);
		Assert.Equal(("Sam", "Movie night", 1), (invitation.From.Name, invitation.Name, invitation.Titles));
		Assert.Empty(alex.Sync.WithLists(l => l.Keys.ToList()));

		Assert.True(alex.Sync.Accept(invitation));
		alex.Sync.WithLists(l => l[id].Add(Film(2), w.Now));
		alex.Sync.WithLists(l => { l[id].Vote(Film(1), true); return 0; });
		sam.Sync.WithLists(l => { l[id].Vote(Film(1), true); return 0; });
		await w.Everyone();
		await w.Everyone();
		sam.Restart(); // the list and the votes are kept
		Assert.Equal(2, sam.Sync.WithLists(l => l[id].Titles.Count));
		Assert.Single(sam.Sync.WithLists(l => l[id].Matches));

		sam.Sync.LeaveList(id);
		await sam.Sync.TickAsync();
		Assert.Equal(0, w.Relay.From(sam.Me));
	}

	[Fact]
	public async Task Knowing_a_lists_id_does_not_let_a_friend_who_is_not_on_it_edit_it()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		await w.Settle();
		var id = sam.Sync.CreateList("Mine", []);
		var forged = SyncValue.Of(ValueKind.List, id, 5, new ListCopy("Theirs", Start.ToUnixTimeMilliseconds() + 1, [new ListEntry(Film(1), "x", 5)], []));
		w.Relay.Put(sam.Me.BoxHash, alex.Me.BoxHash, "t", forged.Seal(alex.Id, sam.Me)!, 600);
		await sam.Sync.TickAsync();
		Assert.Equal(("Mine", 0), sam.Sync.WithLists(l => (l[id].Name, l[id].Titles.Count)));
	}

	[Fact]
	public async Task A_friend_who_has_not_let_you_in_is_tried_again_later_and_stops_nothing_else()
	{
		var w = new World();
		var (sam, alex, kim) = (w.Device("Sam"), w.Device("Alex"), w.Device("Kim"));
		sam.Contacts = [new(alex.Me, Share: SyncShare.Presence), new(kim.Me, Share: SyncShare.Presence)];
		kim.Contacts = [new(sam.Me)];
		await kim.Sync.TickAsync();
		var tick = await sam.Sync.TickAsync();
		Assert.Equal((1, InboxFailure.None), (tick.Written, tick.Failure)); // Kim got it, Alex's box said no
		var calls = w.Relay.Refused;
		await sam.Sync.TickAsync();
		Assert.Equal(calls, w.Relay.Refused);
		alex.Contacts = [new(sam.Me)];
		await alex.Sync.TickAsync();
		w.Now += FriendSync.RefusedWait;
		await sam.Sync.TickAsync();
		await alex.Sync.TickAsync();
		Assert.Equal(PresenceState.Online, alex.Sync.PresenceOf(sam.Me).State);
	}

	/// <summary>A list called "Films" both are on, with one title.</summary>
	private static async Task<string> OneList(World w, Device sam, Device alex)
	{
		await w.Settle();
		var id = sam.Sync.CreateList("Films", [alex.Me]);
		sam.Sync.WithLists(l => l[id].Add(Film(1), w.Now));
		await w.Everyone();
		Assert.True(alex.Sync.Accept(Assert.Single(alex.Sync.Invitations)));
		await w.Everyone();
		await w.Everyone();
		return id;
	}

	/// <summary>
	/// 1.25.1: with Friends off at one of the two, the other's new title is turned away and waits, up to an hour. It came only when that wait
	/// was over, however long the first was back: somebody who shares only a list sends no status, and nothing else ended it.
	/// </summary>
	[Theory]
	[InlineData(true, 1)] // turned away once: a wait of 20 seconds
	[InlineData(true, 7)] // off for over an hour: a wait of an hour
	[InlineData(false, 1)]
	[InlineData(false, 7)]
	public async Task A_title_added_while_the_friend_had_Friends_off_goes_out_as_soon_as_they_are_back(bool samIsOff, int turnedAway)
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		var id = await OneList(w, sam, alex);
		var (off, on) = samIsOff ? (sam, alex) : (alex, sam);

		Assert.Equal(InboxFailure.None, await off.Sync.TurnOffAsync());
		off.Enabled = false;
		off.Restart(); // as the app does: another engine, from what was saved
		on.Sync.WithLists(l => l[id].Add(Film(2), w.Now));
		var refused = w.Relay.Refused;
		for (var i = 0; i < turnedAway; i++)
		{
			w.Now = i == 0 ? w.Now : on.Sync.NextDue!.Value;
			await on.Sync.TickAsync();
		}

		Assert.Equal(refused + turnedAway, w.Relay.Refused);
		Assert.True(on.Sync.NextDue > w.Now);
		Assert.Single(off.Sync.WithLists(l => l[id].Titles));

		// back: from here on the clock stands still
		off.Enabled = true;
		await off.Sync.TickAsync(); // lets the friend in, and writes the list
		await on.Sync.TickAsync(); // reads it
		Assert.Equal(w.Now, on.Sync.NextDue); // the app is told that a step is due now
		await on.Sync.TickAsync();
		await off.Sync.TickAsync();
		Assert.Equal(2, off.Sync.WithLists(l => l[id].Titles.Count));
		Assert.Equal(refused + turnedAway, w.Relay.Refused);
	}

	/// <summary>
	/// 1.25.2: Sam's new title reached Alex's box, and Alex's Friends went off before it was read. That empties the box, and Sam's Nixie took the title
	/// for delivered: it came with Sam's next change, or after 15 days. The step that shuts Sam out reads it first.
	/// </summary>
	[Fact]
	public async Task A_title_not_read_yet_when_Friends_goes_off_is_there_when_it_is_on_again()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		var id = await OneList(w, sam, alex);
		sam.Sync.WithLists(l => l[id].Add(Film(2), w.Now));
		await sam.Sync.TickAsync(); // in Alex's box, unread

		var friends = alex.Contacts;
		alex.Contacts = []; // as the app does it: nobody is a contact
		var written = w.Relay.Writes;
		await alex.Sync.TickAsync();
		await alex.Sync.TickAsync();
		Assert.False(alex.Sync.HoldsAnything);
		Assert.Equal((written, 0), (w.Relay.Writes, w.Relay.From(alex.Me))); // nothing of Alex's goes out, and what was there is taken back
		var calls = w.Relay.Calls;
		await alex.Sync.TickAsync();
		Assert.Equal(calls, w.Relay.Calls); // and off is not one request

		alex.Contacts = friends;
		await alex.Sync.TickAsync(); // Sam's Nixie is closed: it isn't needed
		Assert.Equal([1, 2], Numbers(alex, id));
		Assert.Equal([1, 2], Numbers(sam, id));
	}

	/// <summary>The read before Alex is shut out is slow, and meanwhile the person sets Kim to less: the step goes on with that, not with what it began with.</summary>
	[Fact]
	public async Task What_is_shared_is_asked_again_after_a_slow_first_read()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence);
		var kim = w.Device("Kim");
		kim.Contacts = [new(sam.Me)];
		sam.Contacts = [new(alex.Me, Share: SyncShare.Presence), new(kim.Me, Share: SyncShare.Presence | SyncShare.Watching)];
		await w.Settle();
		Assert.Equal(PresenceState.Online, kim.Sync.PresenceOf(sam.Me).State);

		sam.Contacts = [new(kim.Me, Share: SyncShare.Presence | SyncShare.Watching)]; // Alex is removed, and a film starts
		sam.Sync.Record(Left(new WatchedTitle(Film(1)), 100, w.Now));
		w.Relay.HangingRead = () =>
		{
			sam.Contacts = [new(kim.Me)]; // Kim: Nothing
			w.Relay.HangingRead = null;
		};
		await sam.Sync.TickAsync();
		Assert.DoesNotContain((sam.Me.BoxHash, alex.Me.BoxHash), w.Relay.Grants);
		await kim.Sync.TickAsync();
		Assert.Equal((PresenceState.Offline, 0), (kim.Sync.PresenceOf(sam.Me).State, kim.Sync.HistoryOf(sam.Me).Entries.Count));
	}

	/// <summary>Nixie closing during that read ends the step, as it does anywhere else in it.</summary>
	[Fact]
	public async Task A_step_cancelled_during_the_first_read_ends()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence);
		await w.Settle();
		sam.Contacts = [];
		using var closing = new CancellationTokenSource();
		w.Relay.HangingRead = closing.Cancel;
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sam.Sync.TickAsync(closing.Token));
		Assert.Contains((sam.Me.BoxHash, alex.Me.BoxHash), w.Relay.Grants); // not done, and still known to be
		w.Relay.HangingRead = null;
		await sam.Sync.TickAsync();
		Assert.DoesNotContain((sam.Me.BoxHash, alex.Me.BoxHash), w.Relay.Grants);
	}

	/// <summary>
	/// Alex is removed while the relay is out of reach, and the Undo runs out: the list is gone. When the relay is back, what Alex left in the box is
	/// not taken for a new question. Added again, Alex counts again, also with what was in the box all along.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)] // the box is read, and shutting Alex out goes on failing until after they are added again
	public async Task What_a_friend_removed_for_good_left_is_not_a_new_question_until_they_are_added_again(bool shutOut)
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		var kim = w.Device("Kim");
		kim.Contacts = [new(sam.Me)];
		var id = OurList.IdOf(sam.Me, alex.Me); // "our list": a question about it outlives the friend, any other goes with them
		await w.Settle();
		sam.Sync.AddToOurs(alex.Me, Film(1));
		await w.Everyone();
		Assert.True(alex.Sync.AcceptOurs(sam.Me));
		await w.Everyone();
		await w.Everyone();
		Assert.Equal(OurListState.Shared, sam.Sync.OursWith(alex.Me).State);
		var friends = sam.Contacts;
		alex.Sync.WithLists(l => l[id].Add(Film(2), w.Now));
		await alex.Sync.TickAsync(); // in Sam's box, unread

		w.Relay.Down = true;
		sam.Contacts = [new(kim.Me)];
		await sam.Sync.TickAsync();
		sam.Sync.ForgetOurs(alex.Me.Id);
		w.Relay.Down = false;
		w.Relay.Fails = shutOut ? null : "DELETE grant";
		await sam.Sync.TickAsync();
		w.Relay.Fails = null;
		if (shutOut)
		{
			await sam.Sync.TickAsync(); // and with everybody else read
		}

		Assert.Equal(!shutOut, w.Relay.Grants.Contains((sam.Me.BoxHash, alex.Me.BoxHash)));
		Assert.Empty(sam.Sync.Invitations);
		Assert.Empty(sam.Sync.Save().Asked!);
		Assert.Empty(sam.Sync.WithLists(l => l.Keys.ToList()));

		sam.Contacts = friends;
		await sam.Sync.TickAsync();
		if (shutOut)
		{
			Assert.Empty(sam.Sync.Invitations); // the box was emptied: Alex's next change asks
			alex.Sync.WithLists(l => l[id].Add(Film(3), w.Now));
			await alex.Sync.TickAsync();
			await sam.Sync.TickAsync();
		}

		Assert.Equal(shutOut ? 3 : 2, Assert.Single(sam.Sync.Invitations).Titles);
	}

	/// <summary>The same for a title that was never read: it came between that read and the end of it, or the read failed. Alex's copy comes without it.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)] // a removal is missed the same way
	public async Task A_title_the_friend_never_got_is_sent_once_more_when_their_copy_comes_without_it(bool removal)
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		var id = await OneList(w, sam, alex);
		w.Now += TimeSpan.FromMinutes(1);
		sam.Sync.WithLists(l => removal ? l[id].Remove(Film(1), w.Now) : l[id].Add(Film(2), w.Now));
		await sam.Sync.TickAsync();
		int[] before = [1], after = removal ? [] : [1, 2];

		Assert.Equal(InboxFailure.None, await alex.Sync.TurnOffAsync()); // empties the box and reads nothing
		alex.Restart();
		await sam.Sync.TickAsync();
		Assert.Equal(before, Numbers(alex, id));

		await alex.Sync.TickAsync(); // on again; from here on the clock stands still
		await sam.Sync.TickAsync();
		Assert.Equal(w.Now, sam.Sync.NextDue); // the app is told that a step is due now
		await sam.Sync.TickAsync();
		await alex.Sync.TickAsync();
		Assert.Equal(after, Numbers(alex, id));
		await w.Everyone();
		await w.Everyone();
		var writes = w.Relay.Writes;
		await w.Everyone();
		await w.Everyone();
		Assert.Equal(writes, w.Relay.Writes); // both have it all: quiet again
		Assert.Equal(after, Numbers(sam, id));
	}

	/// <summary>A friend whose copies never have the title (their Nixie doesn't take it) isn't written to at each of them.</summary>
	[Fact]
	public async Task A_copy_that_goes_on_missing_a_title_is_answered_once_an_hour()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		var id = await OneList(w, sam, alex);
		var old = alex.Sync.WithLists(l => l[id].Copy());
		sam.Sync.WithLists(l => l[id].Add(Film(2), w.Now));
		await sam.Sync.TickAsync();
		var writes = w.Relay.Writes;
		var tag = FriendSyncClient.Tag(alex.Id, ValueKind.List, id, sam.Me);
		for (var minute = 0; minute < 180; minute++)
		{
			w.Now += TimeSpan.FromMinutes(1);
			w.Relay.Put(sam.Me.BoxHash, alex.Me.BoxHash, tag, SyncValue.Of(ValueKind.List, id, w.Now.ToUnixTimeMilliseconds(), old).Seal(alex.Id, sam.Me)!, 3600);
			await sam.Sync.TickAsync();
		}

		Assert.InRange(w.Relay.Writes - writes, 2, 3);
	}

	private static int[] Numbers(Device at, string id) => at.Sync.WithLists(l => l[id].Titles.Select(t => int.Parse(t.Title.Tmdb!) - 1000).Order().ToArray());

	[Fact]
	public async Task A_friends_list_arriving_does_not_shorten_what_the_relay_asked_for()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.None);
		var id = await OneList(w, sam, alex);
		await sam.Sync.TurnOffAsync();
		alex.Sync.WithLists(l => l[id].Add(Film(2), w.Now));
		await alex.Sync.TickAsync(); // turned away
		w.Now = alex.Sync.NextDue!.Value;
		w.Relay.Busy = TimeSpan.FromHours(2);
		await alex.Sync.TickAsync(); // and now asked for time
		w.Relay.Busy = null;
		var until = w.Now + TimeSpan.FromHours(2);
		await sam.Sync.TickAsync();
		await alex.Sync.TickAsync();
		var calls = w.Relay.Log.Count(c => c == (alex.Me.BoxHash, "PUT slot"));
		Assert.Equal(until, alex.Sync.NextDue);
		await alex.Sync.TickAsync();
		Assert.Equal(calls, w.Relay.Log.Count(c => c == (alex.Me.BoxHash, "PUT slot")));
		w.Now = until;
		await alex.Sync.TickAsync();
		await sam.Sync.TickAsync();
		Assert.Equal(2, sam.Sync.WithLists(l => l[id].Titles.Count));
	}

	/// <summary>A status comes every few minutes. From someone whose box goes on turning this PC away (full), only the first ends a wait.</summary>
	[Fact]
	public async Task A_friends_status_ends_a_wait_once_and_not_at_every_renewal()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence);
		alex.Contacts = [new(sam.Me, Share: SyncShare.Presence)];
		await w.Settle();
		Assert.Equal(PresenceState.Online, sam.Sync.PresenceOf(alex.Me).State);

		// Alex's Friends off and on again, Sam turned away meanwhile: Sam had Alex's status before, and is back with Alex at once all the same
		await alex.Sync.TurnOffAsync();
		w.Now += TimeSpan.FromMinutes(10);
		var refused = w.Relay.Refused;
		await sam.Sync.TickAsync();
		Assert.Equal(refused + 1, w.Relay.Refused);
		await alex.Sync.TickAsync();
		await sam.Sync.TickAsync();
		await sam.Sync.TickAsync();
		await alex.Sync.TickAsync();
		Assert.Equal((refused + 1, PresenceState.Online), (w.Relay.Refused, alex.Sync.PresenceOf(sam.Me).State));

		// and a box that never lets Sam in again, whose owner's status goes on coming
		w.Relay.Grants.Remove((alex.Me.BoxHash, sam.Me.BoxHash));
		async Task Hours(int hours)
		{
			for (var minutes = 0; minutes < hours * 60; minutes += 2)
			{
				w.Now += TimeSpan.FromMinutes(2);
				await alex.Sync.TickAsync();
				await sam.Sync.TickAsync();
			}
		}

		await Hours(2);
		refused = w.Relay.Refused;
		await Hours(4);
		Assert.Equal(PresenceState.Online, sam.Sync.PresenceOf(alex.Me).State);
		Assert.InRange(w.Relay.Refused - refused, 3, 4); // once an hour
	}

	/// <summary>What a friend gets tells their Nixie that this one is there: by then it lets them in, so an answer a moment later isn't turned away.</summary>
	[Fact]
	public async Task A_friend_is_let_in_before_anything_is_written_to_them()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Presence);
		await alex.Sync.TickAsync();
		await sam.Sync.TickAsync();
		Assert.Equal(["PUT grant", "PUT slot", "GET slot"], w.Relay.Log.Where(c => c.Who == sam.Me.BoxHash).Select(c => c.What));
	}

	[Fact]
	public async Task A_relay_that_is_down_backs_off_and_what_happened_meanwhile_goes_out_after()
	{
		var w = new World();
		var (sam, alex) = w.Friends(SyncShare.Watching);
		await w.Settle();
		w.Relay.Down = true;
		sam.Sync.Record(Left(new WatchedTitle(Film(1)), 100, w.Now));
		Assert.Equal(TimeSpan.FromMinutes(1), (await sam.Sync.TickAsync()).NextIn);
		Assert.Equal(TimeSpan.FromMinutes(2), (await sam.Sync.TickAsync()).NextIn);
		w.Relay.Down = false;
		Assert.Equal(1, (await sam.Sync.TickAsync()).Written);
		await alex.Sync.TickAsync();
		Assert.Single(alex.Sync.HistoryOf(sam.Me).Entries);
	}

	[Fact]
	public void The_pace_is_30_seconds_in_front_5_minutes_behind_and_30_minutes_at_most()
	{
		var pace = new SyncPace(() => 0.5);
		Assert.Equal(TimeSpan.FromSeconds(30), pace.Next(true));
		Assert.Equal(TimeSpan.FromSeconds(90), pace.Next(true, hasPush: true));
		Assert.Equal(TimeSpan.FromMinutes(5), pace.Next(false, hasPush: true));
		Assert.Equal([1, 2, 4, 8, 16, 30, 30], Enumerable.Range(0, 7).Select(_ => pace.Failed().TotalMinutes));
		Assert.Equal(TimeSpan.FromHours(1), pace.Failed(TimeSpan.FromHours(1)));
		Assert.Equal(TimeSpan.FromHours(6), pace.Failed(TimeSpan.FromDays(60))); // a timer can't wait that long
	}

	[Fact]
	public void What_is_saved_reads_back_from_json()
	{
		var w = new World();
		var sam = w.Device("Sam");
		var id = sam.Sync.CreateList("L", [InboxIdentity.Create("Alex").Me]);
		sam.Sync.WithLists(l => l[id].Add(Film(1), w.Now));
		sam.Sync.Record(Left(Episode(1, 2, 3), 100, w.Now));
		var json = JsonSerializer.Serialize(sam.Sync.Save());
		Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<FriendSyncSave>(json)));
		Assert.DoesNotContain(Convert.ToBase64String(sam.Id.ExportSeed()), json);
	}

	private sealed class World
	{
		private readonly List<Device> _devices = [];

		public DateTimeOffset Now { get; set; } = Start;

		public FakeSlots Relay { get; }

		public World() => Relay = new FakeSlots(() => Now);

		public Device Device(string name)
		{
			var made = new Device(this, name);
			_devices.Add(made);
			return made;
		}

		public (Device Sam, Device Alex) Friends(SyncShare samShares)
		{
			var (sam, alex) = (Device("Sam"), Device("Alex"));
			sam.Contacts = [new(alex.Me, Share: samShares)];
			alex.Contacts = [new(sam.Me)];
			return (sam, alex);
		}

		public async Task Everyone()
		{
			foreach (var d in _devices)
			{
				await d.Sync.TickAsync();
			}
		}

		/// <summary>Everyone has let everyone in, and the values that were turned away before that are there too.</summary>
		public async Task Settle()
		{
			await Everyone();
			Now += FriendSync.RefusedWait;
			await Everyone();
			await Everyone();
		}
	}

	private sealed class Device
	{
		private readonly World _world;

		public Device(World world, string name)
		{
			_world = world;
			Id = InboxIdentity.Create(name);
			Sync = Make(null);
		}

		public InboxIdentity Id { get; }
		public InboxAddress Me => Id.Me;
		public FriendSync Sync { get; private set; }
		public IReadOnlyList<SyncContact>? Contacts { get; set; } = [];
		public bool Enabled { get; set; } = true;

		public void Restart() => Sync = Make(JsonSerializer.Deserialize<FriendSyncSave>(JsonSerializer.Serialize(Sync.Save())));

		private FriendSync Make(FriendSyncSave? save) =>
			new(new FriendSyncClient(new InboxClient(new HttpClient(_world.Relay), new Uri("https://relay.example"), Id, () => _world.Now), Id), Id,
				() => Contacts, () => Enabled, () => _world.Now, save, new SyncPace(() => 0.5));
	}

	/// <summary>Answers the slot calls as src/friends/slots.js does (its own tests cover the rest).</summary>
	private sealed class FakeSlots(Func<DateTimeOffset> now) : HttpMessageHandler
	{
		public sealed record Slot(long Id, string Body, DateTimeOffset Expires);

		private long _id;
		public Dictionary<(string Box, string Writer, string Tag), Slot> Slots { get; } = [];
		public HashSet<(string Box, string Writer)> Grants { get; } = [];
		public int Calls { get; private set; }
		public int Writes { get; private set; }
		public int Refused { get; private set; }
		public bool Down { get; set; }

		/// <summary>What fails ("DELETE grant") while the rest is answered.</summary>
		public string? Fails { get; set; }

		/// <summary>Runs when a box is read, and then that read gets no answer.</summary>
		public Action? HangingRead { get; set; }

		/// <summary>Every value is answered "slow down" (429), for this long.</summary>
		public TimeSpan? Busy { get; set; }

		/// <summary>Who asked what, in order.</summary>
		public List<(string Who, string What)> Log { get; } = [];

		public int From(InboxAddress writer) => Slots.Count(s => s.Key.Writer == writer.BoxHash && s.Value.Expires > now());

		public void Put(string box, string writer, string tag, string body, int seconds) => Slots[(box, writer, tag)] = new(++_id, body, now().AddSeconds(seconds));

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
		{
			if (Down)
			{
				throw new HttpRequestException("down");
			}

			Calls++;
			var key = Base64Url.TryDecode(request.Headers.GetValues("X-Key").Single())!;
			var who = new InboxAddress("x", key).BoxHash;
			var path = request.RequestUri!.AbsolutePath;
			var sent = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(request.Content is { } content ? await content.ReadAsByteArrayAsync(ct) : []));
			Assert.True(InboxKeys.Verify(key, Encoding.UTF8.GetBytes($"nixie-inbox-v1\nrelay.example\n{request.Method}\n{request.RequestUri.PathAndQuery}\n{request.Headers.GetValues("X-Ts").Single()}\n{sent}"), Base64Url.TryDecode(request.Headers.GetValues("X-Sig").Single())!));
			var part = path.Split('/');
			Log.Add((who, $"{request.Method.Method} {part[1]}"));
			if (Fails == $"{request.Method.Method} {part[1]}")
			{
				return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
			}

			if (HangingRead is { } meanwhile && (request.Method.Method, part[1]) == ("GET", "slot"))
			{
				meanwhile();
				await Task.Delay(Timeout.Infinite, ct);
			}

			if (Busy is { } wait && (request.Method.Method, part[1]) == ("PUT", "slot"))
			{
				var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
				busy.Headers.RetryAfter = new(wait);
				return busy;
			}

			switch (request.Method.Method, part[1])
			{
				case ("PUT", "grant") when part[2] == who:
					Grants.Add((who, part[3]));
					break;
				case ("DELETE", "grant") when part[2] == who:
					Grants.Remove((who, part[3]));
					Drop(k => k.Box == who && k.Writer == part[3]);
					break;
				case ("DELETE", "me") when part[2] == who:
					Grants.RemoveWhere(g => g.Box == who);
					Drop(k => k.Box == who);
					break;
				case ("DELETE", "slot"):
					Drop(k => k == (part[2], who, part[3]));
					break;
				case ("PUT", "slot") when Grants.Contains((part[2], who)):
					Writes++;
					Put(part[2], who, part[3], await request.Content!.ReadAsStringAsync(ct), int.Parse(part[4]));
					break;
				case ("GET", "slot") when part[2] == who:
					var since = long.Parse(request.RequestUri.Query.Split('=')[1]);
					var rows = Slots.Where(s => s.Key.Box == who && s.Value.Id > since && s.Value.Expires > now()).OrderBy(s => s.Value.Id)
						.Select(s => new { id = s.Value.Id, body = s.Value.Body, updated = 0, expires = s.Value.Expires.ToUnixTimeMilliseconds() });
					return Json(new { now = now().ToUnixTimeMilliseconds(), more = false, slots = rows });
				default:
					Refused++;
					return new HttpResponseMessage(HttpStatusCode.Forbidden);
			}

			return Json(new { ok = true });
		}

		private void Drop(Func<(string Box, string Writer, string Tag), bool> which)
		{
			foreach (var key in Slots.Keys.Where(which).ToList())
			{
				Slots.Remove(key);
			}
		}

		private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) };
	}
}
