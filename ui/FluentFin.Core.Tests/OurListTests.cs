using System.Text.Json;
using System.Text.Json.Serialization;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>
/// "Our list" as the app runs it, between two PCs over a stand-in relay: the friend is asked once, both change it, also while one is away, a removal
/// stays a removal, and leaving takes this PC's part back. It says nothing of anybody's status.
/// </summary>
public sealed class OurListTests : IDisposable
{
	private static readonly PackTitle Heat = new(PackTitle.Movie, "Heat", 1995, Tmdb: "949");
	private static readonly PackTitle Ronin = new(PackTitle.Movie, "Ronin", 1998, Tmdb: "8195");
	private static readonly PackTitle Severance = new(PackTitle.Show, "Severance", 2022, Tmdb: "95396");

	private readonly StatusWorld _w = new();

	public void Dispose() => _w.Dispose();

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	private static string[] Names(OurListNow list) => [.. list.Titles.Select(t => t.Title.Name).Order(StringComparer.Ordinal)];

	private static OurListState State(StatusPc at, InboxAddress friend) => at.Status.ListWith(friend).State;

	/// <summary>Sam began a list with Heat on it, and Bob said yes.</summary>
	private async Task<(StatusPc Sam, StatusPc Bob)> Shared()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		await Until(() => State(bob, sam.Me) == OurListState.Invited);
		Assert.Null(await bob.Status.AcceptListAsync(sam.Me));
		await Until(() => State(sam, bob.Me) == OurListState.Shared);
		return (sam, bob);
	}

	[Fact]
	public async Task The_friend_is_asked_once_and_the_list_is_both_theirs_after_a_yes()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Equal((OurListState.None, 0), (State(sam, bob.Me), _w.Relay.SlotsFrom(sam.Me)));
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		Assert.Equal(OurListState.Waiting, State(sam, bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.Invited);
		Assert.Equal((1, 0), (bob.Status.ListsAsked, sam.Status.ListsAsked));
		Assert.Equal(["Heat"], Names(bob.Status.ListWith(sam.Me))); // what the question is about
		await Task.Delay(300);
		Assert.Equal((0, OurListState.Waiting), (_w.Relay.SlotsFrom(bob.Me), State(sam, bob.Me))); // nothing of Bob's went anywhere before his yes

		Assert.Null(await bob.Status.AcceptListAsync(sam.Me));
		await Until(() => State(sam, bob.Me) == OurListState.Shared);
		Assert.Equal((OurListState.Shared, 0), (State(bob, sam.Me), bob.Status.ListsAsked));
		Assert.Null(await bob.Status.Adds(sam.Me, Severance)); // no second question
		await Until(() => sam.Status.ListWith(bob.Me).Titles.Count == 2);
		Assert.Equal([("Heat", sam.Me.Id), ("Severance", bob.Me.Id)], sam.Status.ListWith(bob.Me).Titles.Select(t => (t.Title.Name, t.By)).OrderBy(t => t.Name));
		Assert.Equal("Heat is already on our list.", await OurListActions.AddAsync(bob.Status, sam.Me, Heat));
	}

	/// <summary>The list goes to its member whatever they see of the status, and a status is no part of it.</summary>
	[Fact]
	public async Task A_list_shares_nothing_of_the_status()
	{
		var (sam, bob) = await Shared();
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Ronin)));
		await Task.Delay(300);
		Assert.Equal((ShareLevel.Nothing, false, false), (sam.Status.ShareWith(bob.Me.Id), sam.Status.SharesAnything, bob.Status.Of(sam.Me).Known));
		Assert.Equal(1, _w.Relay.SlotsFrom(sam.Me)); // the list alone
		Assert.Equal(["Heat"], Names(bob.Status.ListWith(sam.Me)));
	}

	[Fact]
	public async Task Both_change_it_while_one_is_away_and_a_removal_does_not_come_back()
	{
		var (sam, bob) = await Shared();
		Assert.Null(await sam.Status.Adds(bob.Me, Ronin));
		await Until(() => bob.Status.ListWith(sam.Me).Titles.Count == 2);

		await bob.Inbox.Hold(FriendInbox.Sleep, true);
		await bob.Status.SetEnabledAsync(true); // changes nothing, and waits its turn: his last word is out. A title added before that goes with it
		var (was, problem) = await sam.Status.RemoveFromListAsync(bob.Me, Heat);
		Assert.Equal((null, "Heat"), (problem, was!.Title.Name));
		Assert.Null(await bob.Status.Adds(sam.Me, Severance)); // Bob's PC has no line; his change is kept and goes out later
		Assert.Equal(["Heat", "Ronin", "Severance"], Names(bob.Status.ListWith(sam.Me)));
		await Task.Delay(200);
		Assert.Equal(["Ronin"], Names(sam.Status.ListWith(bob.Me)));

		await bob.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => sam.Status.ListWith(bob.Me).Titles.Count == 2 && bob.Status.ListWith(sam.Me).Titles.Count == 2);
		await Task.Delay(300); // more steps of both: Bob's older copy, with Heat on it, changes nothing
		Assert.Equal(["Ronin", "Severance"], Names(sam.Status.ListWith(bob.Me)));
		Assert.Equal(["Ronin", "Severance"], Names(bob.Status.ListWith(sam.Me)));

		// Undo: as it was, with who had added it, on both PCs
		Assert.Null(await sam.Status.RestoreToListAsync(bob.Me, was));
		await Until(() => bob.Status.ListWith(sam.Me).Titles.Count == 3);
		Assert.Equal(sam.Me.Id, bob.Status.ListWith(sam.Me).Titles.Single(t => t.Title.Name == "Heat").By);
	}

	[Fact]
	public async Task A_restart_keeps_the_list_and_Friends_off_keeps_it_here_and_takes_it_back_there()
	{
		var (sam, bob) = await Shared();
		var sams = sam.Me;
		await sam.Status.DisposeAsync();
		await sam.Inbox.DisposeAsync();
		var again = _w.Make("Sam", sam.Folder, sam.Settings);
		await again.Inbox.StartAsync();
		await Until(() => State(again, bob.Me) == OurListState.Shared);
		Assert.Equal(["Heat"], Names(again.Status.ListWith(bob.Me)));

		await again.Inbox.SetEnabledAsync(false);
		_w.Skew += TimeSpan.FromMinutes(2);
		Assert.Equal((0, OurListState.None), (_w.Relay.SlotsFrom(sams), State(again, bob.Me)));
		Assert.Equal(FriendPresence.ListOffText, await again.Status.Adds(bob.Me, Ronin));
		Assert.Null(await bob.Status.Adds(sams, Severance)); // Bob goes on with his own copy
		await again.Inbox.SetEnabledAsync(true);
		await Until(() => again.Status.ListWith(bob.Me).Titles.Count == 2);
		Assert.Equal(OurListState.Shared, State(again, bob.Me));
	}

	/// <summary>1.25.2: Bob's title is in Sam's box, not read yet, when Sam turns Friends off. Bob's Nixie took it for delivered, and wrote it again only with his next change.</summary>
	[Fact]
	public async Task A_title_not_read_yet_when_Friends_goes_off_is_on_the_list_when_it_is_on_again()
	{
		var (before, bob) = await Shared();
		var sams = before.Me;
		await before.Status.DisposeAsync();
		await before.Inbox.DisposeAsync();
		var refused = 0;
		_w.Relay.Hook = r =>
		{
			if (r.Method != HttpMethod.Get || r.RequestUri!.AbsolutePath != $"/slot/{sams.BoxHash}")
			{
				return null;
			}

			Interlocked.Increment(ref refused);
			return new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
		};
		// Sam's Nixie starts again, at the app's own pace. Told "slow down", its next step is most of a minute off, whatever happens: only the switch reads before that
		var sam = _w.Make("Sam", before.Folder, before.Settings, realPace: true);
		await sam.Inbox.StartAsync();
		await Until(() => Volatile.Read(ref refused) > 0);
		var writes = BobsWrites();
		Assert.Null(await bob.Status.Adds(sams, Severance));
		await Until(() => BobsWrites() > writes);
		await bob.Inbox.Hold(FriendInbox.Sleep, true); // his Nixie is away from here on: nothing writes it again
		Assert.Equal(["Heat"], Names(sam.Status.ListWith(bob.Me)));

		_w.Relay.Hook = null;
		var reads = _w.Relay.Count("GET slot", sams);
		Assert.Equal(["Heat"], Names(sam.Status.ListWith(bob.Me)));
		await sam.Inbox.SetEnabledAsync(false);
		Assert.Equal((0, OurListState.None), (_w.Relay.GrantsOf(sams), State(sam, bob.Me)));
		Assert.Equal(reads + 1, _w.Relay.Count("GET slot", sams)); // the switch's own
		await sam.Inbox.SetEnabledAsync(true);
		await Until(() => sam.Status.ListWith(bob.Me).Titles.Count > 0);
		Assert.Equal(["Heat", "Severance"], Names(sam.Status.ListWith(bob.Me)));

		int BobsWrites() => _w.Relay.Seen.ToArray().Count(s => s.Who == bob.Me.BoxHash && s.What == "PUT slot");
	}

	/// <summary>The read before a friend is shut out gets no answer, and every other call does: the five seconds there are to take things back are not spent on it.</summary>
	[Fact]
	public async Task Friends_off_takes_everything_back_when_the_box_cannot_be_read()
	{
		var (sam, bob) = await Shared();
		var sams = sam.Me;
		Assert.Equal((1, 1), (_w.Relay.SlotsFrom(sams), _w.Relay.GrantsOf(sams)));
		_w.Relay.Hangs = r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == $"/slot/{sams.BoxHash}";
		var started = System.Diagnostics.Stopwatch.StartNew();
		await sam.Inbox.SetEnabledAsync(false);
		Assert.Equal((0, 0), (_w.Relay.SlotsFrom(sams), _w.Relay.GrantsOf(sams)));
		Assert.InRange(started.Elapsed, TimeSpan.FromSeconds(1.5), sam.Status.CleanUpWithin); // the read was tried, and given up

		_w.Relay.Hangs = null;
		await sam.Inbox.SetEnabledAsync(true);
		await Until(() => State(sam, bob.Me) == OurListState.Shared && _w.Relay.SlotsFrom(sams) == 1);
		Assert.Equal(["Heat"], Names(sam.Status.ListWith(bob.Me)));
	}

	[Fact]
	public async Task Two_who_each_begin_one_while_the_other_is_away_have_one_list()
	{
		var (sam, bob) = await _w.Friends();
		await bob.Inbox.Hold(FriendInbox.Sleep, true);
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		Assert.Null(await bob.Status.Adds(sam.Me, Severance));
		await bob.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => State(sam, bob.Me) == OurListState.Shared && State(bob, sam.Me) == OurListState.Shared);
		await Until(() => sam.Status.ListWith(bob.Me).Titles.Count == 2 && bob.Status.ListWith(sam.Me).Titles.Count == 2);
	}

	[Fact]
	public async Task A_no_is_not_told_and_the_same_question_does_not_come_back()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		await Until(() => State(bob, sam.Me) == OurListState.Invited);
		Assert.Null(await bob.Status.DeclineListAsync(sam.Me));
		Assert.Null(await sam.Status.Adds(bob.Me, Ronin)); // Sam goes on adding
		await Task.Delay(400);
		Assert.Equal((OurListState.None, OurListState.Waiting, 0), (State(bob, sam.Me), State(sam, bob.Me), _w.Relay.SlotsFrom(bob.Me)));

		var folder = bob.Folder;
		await bob.Status.DisposeAsync();
		await bob.Inbox.DisposeAsync();
		var again = _w.Make("Bob", folder, bob.Settings);
		await again.Inbox.StartAsync();
		await Until(() => again.Status.CanList(sam.Me));
		await Task.Delay(400);
		Assert.Equal(OurListState.None, State(again, sam.Me)); // nor after a restart

		Assert.Null(await again.Status.Adds(sam.Me, Severance)); // Bob's own wish: the list is there after all, with what Sam put on it
		await Until(() => State(sam, again.Me) == OurListState.Shared && again.Status.ListWith(sam.Me).Titles.Count == 3);
	}

	[Fact]
	public async Task Leaving_takes_this_PCs_part_back_the_friend_keeps_theirs_and_is_told()
	{
		var (sam, bob) = await Shared();
		Assert.Null(await sam.Status.LeaveListAsync(bob.Me));
		Assert.Equal(OurListNow.None, sam.Status.ListWith(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.TheyLeft);
		Assert.Equal(["Heat"], Names(bob.Status.ListWith(sam.Me)));
		await Until(() => _w.Relay.SlotsFrom(bob.Me) == 0); // nothing more goes to somebody who left
		await Task.Delay(300);
		Assert.Equal((OurListState.None, 0), (State(sam, bob.Me), sam.Status.ListsAsked)); // and Bob's copy asks Sam nothing

		// a change of Bob's asks once more, and only once
		Assert.Null(await bob.Status.Adds(sam.Me, Severance));
		await Until(() => State(sam, bob.Me) == OurListState.Invited);
		Assert.Equal(OurListState.Waiting, State(bob, sam.Me));
		Assert.Null(await sam.Status.AcceptListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.Shared);
		Assert.Equal(["Heat", "Severance"], Names(sam.Status.ListWith(bob.Me)));
	}

	[Fact]
	public async Task Taking_the_question_back_before_an_answer_takes_it_off_the_friends_page()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		await Until(() => State(bob, sam.Me) == OurListState.Invited);
		Assert.Null(await sam.Status.LeaveListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.None);
	}

	// ---- the page

	[Fact]
	public async Task The_page_asks_once_shows_who_added_what_and_takes_a_title_off_with_an_undo()
	{
		using var window = new UiThread(); // the page follows the friends' sockets on its window's thread, as in the app
		await window.Run(async () =>
		{
			var (sam, bob) = await _w.Friends();
			var page = sam.Page();
			var waiting = new FriendsWaiting(sam.Social, sam.Inbox, sam.Status);
			var row = page.Lists.Single(); // with one friend it has its place from the start
			Assert.Equal(("Our list", "Films and shows you both want to see. Add one from its menu; Bob is asked once.", false, 0), (row.Heading, row.Line, row.CanLeave, waiting.Count));

			Assert.Null(await bob.Status.Adds(sam.Me, Heat));
			await Until(() => row.IsInvited);
			Assert.Equal((1, 0), (waiting.Count, row.Shown.Count));
			await page.AcceptListCommand.ExecuteAsync(row);
			Assert.Equal(("You and Bob keep this list together now.", 0), (page.Notice, waiting.Count));

			// a suggestion of Bob's goes on the list with him
			sam.Social.Deliver(bob.Me.Id, "Bob", SuggestionPack.Create([Ronin], null, DateTimeOffset.UtcNow), DateTimeOffset.UtcNow);
			page.Load();
			var card = page.Suggestions.Single().Cards.Single();
			Assert.Equal((true, "Add Ronin to our list"), (card.From.CanList, card.AddName));
			await page.AddToListCommand.ExecuteAsync(card);
			Assert.Equal("Added Ronin to your list with Bob.", page.Notice);
			Assert.Equal([("Ronin", "Added by you"), ("Heat", "Added by Bob")], row.Shown.Select(t => (t.Title.Name, t.AddedBy)));
			Assert.Equal(("Remove Heat from our list", "Watch Heat together with Bob", "2 titles"), (row.Shown[1].RemoveName, row.Shown[1].WatchName, row.Line));

			var ronin = row.Shown[0];
			await page.RemoveFromListCommand.ExecuteAsync(row.Shown[1]);
			Assert.Equal(("Removed Heat from our list, for Bob too.", true, "Undo remove"), (page.Notice, page.HasUndo, page.UndoName));
			Assert.Same(ronin.Title, row.Shown.Single().Title); // the poster beside it is the same one
			await page.UndoDismissCommand.ExecuteAsync(null);
			Assert.Equal("Heat is back on the list.", page.Notice);
			Assert.Equal("Added by Bob", row.Shown.Single(t => t.Title.Name == "Heat").AddedBy);

			await page.LeaveListCommand.ExecuteAsync(row);
			Assert.Equal(("You left the list. Bob keeps their own copy.", 0, OurListState.None), (page.Notice, row.Shown.Count, page.Lists.Single().State));
			page.Leave();
		});
	}

	[Fact]
	public async Task A_long_list_shows_nine_first_and_all_when_asked()
	{
		using var window = new UiThread(); // the page follows the friends' sockets on its window's thread, as in the app
		await window.Run(async () =>
		{
			var (sam, bob) = await _w.Friends();
			for (var i = 1; i <= 12; i++)
			{
				Assert.Null(await sam.Status.Adds(bob.Me, new PackTitle(PackTitle.Movie, "Film " + i, Tmdb: i.ToString())));
			}

			var page = sam.Page();
			var row = page.Lists.Single();
			Assert.Equal((OurListRow.First, true, "Show all 12"), (row.Shown.Count, row.HasMore, row.MoreText));
			page.ShowAllCommand.Execute(row);
			Assert.Equal((12, false), (row.Shown.Count, row.HasMore));
			page.Leave();
		});
	}

	/// <summary>With two friends each has their own list, named for them, and one that isn't begun takes no place.</summary>
	[Fact]
	public async Task Each_friend_has_their_own_list()
	{
		using var window = new UiThread(); // the page follows the friends' sockets on its window's thread, as in the app
		await window.Run(async () =>
		{
			var (sam, bob) = await _w.Friends();
			var pat = _w.Make("Pat");
			await _w.Befriend(sam, pat);
			var page = sam.Page();
			await Until(() => page.Friends.Count == 2 && page.Friends.All(f => f.CanSuggest));
			Assert.Empty(page.Lists);
			Assert.True(page.ShowsSuggestionsPart);

			var film = new Jellyfin.Sdk.Generated.Models.BaseItemDto { Type = Jellyfin.Sdk.Generated.Models.BaseItemDto_Type.Movie, Id = Guid.NewGuid(), Name = "Heat" };
			var friends = OurListActions.Friends(sam.Status, sam.Inbox);
			Assert.Equal(["Bob", "Pat"], friends.Select(f => f.Name));
			ItemMenuEntry Entry(IReadOnlyList<ItemMenuChoice> with) => ItemMenu.For(film, null, true, false, friends: true, ourLists: with).SelectMany(g => g).Single(e => e.Command == ItemMenuCommand.AddToOurList);
			Assert.Equal((2, "Add to our list"), (Entry(friends).Choices!.Count, Entry(friends).Text)); // whose list is asked in the menu
			Assert.Null(Entry([friends[0]]).Choices); // with one friend there is nothing to ask
			Assert.DoesNotContain(ItemMenu.For(film, null, true, false, friends: true, ourLists: []).SelectMany(g => g), e => e.Command == ItemMenuCommand.AddToOurList); // Friends off, or nobody

			Assert.Equal("Added Heat. Pat is asked once whether to keep the list with you.", await OurListActions.AddAsync(sam.Status, pat.Me, Heat));
			Assert.Equal("Added Heat. Bob is asked once whether to keep the list with you.", await OurListActions.AddAsync(sam.Status, bob.Me, Heat));
			Assert.Equal("Added Ronin to your list with Bob.", await OurListActions.AddAsync(sam.Status, bob.Me, Ronin));
			await Until(() => page.Lists.Count == 2);
			Assert.Equal(["Our list with Bob", "Our list with Pat"], page.Lists.Select(l => l.Heading));
			Assert.False(page.ShowsSuggestionsPart); // nothing was sent: no empty part above the lists
			await Until(() => State(pat, sam.Me) == OurListState.Invited && Names(bob.Status.ListWith(sam.Me)).Length == 2);
			Assert.Equal(["Heat"], Names(pat.Status.ListWith(sam.Me))); // one friend's list says nothing of another's
			page.Leave();
		});
	}

	/// <summary>Removing a friend: the list goes with them once the Undo is gone, and the relay's copy at once.</summary>
	[Fact]
	public async Task A_removed_friends_list_is_back_with_an_undo_and_gone_without_one()
	{
		using var window = new UiThread(); // the page follows the friends' sockets on its window's thread, as in the app
		await window.Run(async () =>
		{
			var (sam, bob) = await Shared();
			var page = sam.Page();
			await page.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
			await Until(() => _w.Relay.SlotsFrom(sam.Me) == 0);
			await page.UndoDismissCommand.ExecuteAsync(null);
			await Until(() => _w.Relay.SlotsFrom(sam.Me) == 1);
			Assert.Equal(["Heat"], Names(sam.Status.ListWith(bob.Me)));

			await page.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
			page.Leave();
			Assert.Null(new FileStatusStore(Path.Combine(sam.Folder, FileStatusStore.FileName)).Load()!.Lists);
		});
	}

	/// <summary>Nixie 1.23 has no lists: it takes the value as one it does nothing with, its status goes on, and here the list waits.</summary>
	[Fact]
	public async Task A_friend_on_1_23_has_no_lists_and_loses_nothing_by_it()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online && _w.Relay.SlotsFrom(sam.Me) == 2);
		Assert.Equal((OurListState.Waiting, true), (State(sam, bob.Me), sam.Status.Reaches(bob.Me)));

		// 1.23's own shape of a copy reads what is written now, a goodbye among it
		var copy = SharedList.Create("", "me", ["them"], DateTimeOffset.UnixEpoch) is var list && list.Add(Heat, DateTimeOffset.UnixEpoch) ? list.Copy() with { StartedAt = 5 } : null;
		Assert.Equal("Heat", SyncValue.Of(ValueKind.List, "", 1, copy!).Read<Copy123>()!.Entries.Single().Title.Name);
		Assert.Empty(SyncValue.Of(ValueKind.List, "", 1, new ListCopy("", 7, [], [], Left: true)).Read<Copy123>()!.Entries);
		// and a list with neither of the new fields is one nobody left
		var old = SyncValue.Of(ValueKind.List, "", 1, new Copy123("Films", 1, [], [])).Read<ListCopy>()!;
		Assert.Equal((false, 0L), (old.Left, old.StartedAt));
	}

	private sealed record Copy123(
		[property: JsonPropertyName("n")] string Name,
		[property: JsonPropertyName("na")] long NameAt,
		[property: JsonPropertyName("e")] IReadOnlyList<ListEntry> Entries,
		[property: JsonPropertyName("v")] IReadOnlyList<ListVote> Votes);

	/// <summary>1.23's file has no lists and is read as before; a damaged list is left out, and the choices with it stay.</summary>
	[Fact]
	public void The_file_of_1_23_is_read_and_a_damaged_list_costs_nothing_else()
	{
		var dir = Path.Combine(Path.GetTempPath(), "nixie-ourlist-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			var file = new FileStatusStore(Path.Combine(dir, FileStatusStore.FileName));
			File.WriteAllText(Path.Combine(dir, FileStatusStore.FileName), """{"Box":"b","Shares":{"x":2},"Stamp":5,"Granted":["g"],"Sent":[]}""");
			var old = file.Load()!;
			Assert.Equal((2, null, null), (old.Shares["x"], old.Lists, old.Left));

			var me = InboxIdentity.Create("Sam");
			var list = SharedList.Between(new string('a', 32), me.Me.Id, "them", 7);
			Assert.True(list.Add(Heat, DateTimeOffset.UnixEpoch) && list.MemberLeft("them", 9));
			Assert.True(file.Save(old with { Lists = [list.Save()], Left = [new ListLeft("i", "them", 3, true)] }));
			var back = SharedList.Load(file.Load()!.Lists!.Single(), me.Me.Id);
			Assert.Equal(("Heat", 7L, true, false), (back.Titles.Single().Title.Name, back.StartedAt, back.HasLeft("them"), back.HasJoined("them")));
			Assert.Equal(new ListLeft("i", "them", 3, true), file.Load()!.Left!.Single());
		}
		finally
		{
			TestFolder.Delete(dir);
		}
	}

	/// <summary>The relay takes 16 KB a value: a full list of long names still goes out, and every removal with it.</summary>
	[Fact]
	public void A_full_list_of_long_names_fits_one_value()
	{
		var (me, friend) = (InboxIdentity.Create("Sam"), InboxIdentity.Create("Bob"));
		var random = new Random(5);
		string Long() => string.Concat(Enumerable.Range(0, 80).Select(_ => (char)random.Next(0x4e00, 0x9f00)));
		var list = SharedList.Between(OurList.IdOf(me.Me, friend.Me), me.Me.Id, friend.Me.Id, 1);
		var at = DateTimeOffset.UnixEpoch.AddDays(20000);
		for (var i = 0; i < 2 * SharedList.MaxTitles; i++)
		{
			var title = new PackTitle(PackTitle.Movie, Long(), 1900 + (i % 100), Tmdb: random.Next().ToString(), Imdb: "tt" + random.Next(), Tvdb: random.Next().ToString());
			Assert.True(list.Add(title, at.AddMinutes(i)));
			if (i < SharedList.MaxTitles)
			{
				Assert.True(list.Remove(title, at.AddMinutes(i)));
			}
		}

		var sent = list.CopyToSend();
		Assert.NotNull(SyncValue.Of(ValueKind.List, list.Id, long.MaxValue, sent).Seal(me, friend.Me));
		Assert.Equal((SharedList.MaxMarks, SharedList.MaxTitles), (sent.Entries.Count(e => e.Removed), list.Titles.Count));
		var titles = sent.Entries.Where(e => !e.Removed).ToList();
		Assert.InRange(titles.Count, 20, SharedList.MaxTitles);
		Assert.Equal(list.Titles.Take(titles.Count).Select(t => t.Title.Name).ToHashSet(), titles.Select(t => t.Title.Name).ToHashSet()); // the newest
	}

	[Fact]
	public void Both_PCs_name_the_list_the_same_and_no_two_pairs_do()
	{
		var (sam, bob, cleo) = (InboxIdentity.Create("Sam").Me, InboxIdentity.Create("Bob").Me, InboxIdentity.Create("Cleo").Me);
		Assert.Equal(OurList.IdOf(sam, bob), OurList.IdOf(bob, sam));
		Assert.NotEqual(OurList.IdOf(sam, bob), OurList.IdOf(sam, cleo));
		Assert.True(SharedList.IsId(OurList.IdOf(sam, bob)));
	}

	// ---- the independent review of 1.24.1

	/// <summary>The question was only in memory: Friends off and on emptied the box on the relay, and the friend's Nixie writes the same question again only after 15 days.</summary>
	[Fact]
	public async Task A_question_not_answered_yet_is_kept_over_Friends_off_and_on_and_an_undone_remove()
	{
		using var window = new UiThread();
		await window.Run(async () =>
		{
			var (sam, bob) = await _w.Friends();
			Assert.Null(await sam.Status.Adds(bob.Me, Heat));
			await Until(() => State(bob, sam.Me) == OurListState.Invited);
			var file = new FileStatusStore(Path.Combine(bob.Folder, FileStatusStore.FileName));
			await Until(() => file.Load()?.Asked is [var kept] && kept.Friend == sam.Me.Id);

			await sam.Inbox.Hold(FriendInbox.Sleep, true); // Sam's Nixie is away: nothing writes it again
			await bob.Inbox.SetEnabledAsync(false);
			Assert.Equal((OurListState.None, 0), (State(bob, sam.Me), bob.Status.ListsAsked));
			await bob.Inbox.SetEnabledAsync(true);
			await Until(() => bob.Status.ListsAsked == 1);
			Assert.Equal(["Heat"], Names(bob.Status.ListWith(sam.Me)));

			var page = bob.Page();
			await page.RemoveFriendCommand.ExecuteAsync(sam.Me.Id);
			await Until(() => _w.Relay.GrantsOf(bob.Me) == 0);
			await page.UndoDismissCommand.ExecuteAsync(null);
			await Until(() => bob.Status.ListsAsked == 1);

			await page.RemoveFriendCommand.ExecuteAsync(sam.Me.Id); // and for good: it goes with the friend
			page.Leave();
			Assert.Null(file.Load()!.Asked);
		});
	}

	/// <summary>Bob's clock is five minutes ahead of Sam's: Sam's "I left" was dated before Bob's question, and Bob's page went on saying both keep the list.</summary>
	[Fact]
	public async Task Leaving_counts_also_when_the_one_who_asked_has_a_clock_that_is_ahead()
	{
		var (sam, bob) = (_w.Make("Sam"), _w.Make("Bob", ahead: TimeSpan.FromMinutes(5)));
		await _w.Befriend(sam, bob);
		Assert.Null(await bob.Status.Adds(sam.Me, Heat));
		await Until(() => State(sam, bob.Me) == OurListState.Invited);
		Assert.Null(await sam.Status.AcceptListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.Shared);
		Assert.Null(await sam.Status.LeaveListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.TheyLeft);

		// asked again by Bob, a yes, and then Bob leaves; and Sam's own question, taken back once Bob had said yes
		Assert.Null(await bob.Status.Adds(sam.Me, Ronin));
		await Until(() => State(sam, bob.Me) == OurListState.Invited);
		Assert.Null(await sam.Status.AcceptListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.Shared);
		Assert.Null(await bob.Status.LeaveListAsync(sam.Me));
		await Until(() => State(sam, bob.Me) == OurListState.TheyLeft);
		Assert.Null(await sam.Status.Adds(bob.Me, Severance));
		await Until(() => State(bob, sam.Me) == OurListState.Invited);
		Assert.Null(await bob.Status.AcceptListAsync(sam.Me));
		Assert.Null(await sam.Status.LeaveListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.TheyLeft);
	}

	/// <summary>The title was there, and that alone was said: not that this was the yes, or that the friend is asked again.</summary>
	[Fact]
	public async Task Adding_a_title_that_is_there_says_what_it_did_to_the_list()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.Adds(bob.Me, Heat));
		await Until(() => State(bob, sam.Me) == OurListState.Invited);
		Assert.Equal("You and Sam keep this list together now. Heat is already on our list.", await OurListActions.AddAsync(bob.Status, sam.Me, Heat));
		Assert.Single(new FileStatusStore(Path.Combine(bob.Folder, FileStatusStore.FileName)).Load()!.Lists!); // the yes is kept at once
		await Until(() => State(sam, bob.Me) == OurListState.Shared);
		Assert.Equal("Heat is already on our list.", await OurListActions.AddAsync(bob.Status, sam.Me, Heat));

		Assert.Null(await sam.Status.LeaveListAsync(bob.Me));
		await Until(() => State(bob, sam.Me) == OurListState.TheyLeft);
		Assert.Equal("Heat is already on our list. Sam is asked again whether to keep the list with you.", await OurListActions.AddAsync(bob.Status, sam.Me, Heat));
		await Until(() => State(sam, bob.Me) == OurListState.Invited);
	}

	/// <summary>"For Bob too" and "Bob keeps their own copy" were said of a friend who never said yes, or had left.</summary>
	[Fact]
	public async Task What_is_said_of_the_friend_is_true_while_they_are_not_on_the_list()
	{
		using var window = new UiThread();
		await window.Run(async () =>
		{
			var (sam, bob) = await _w.Friends();
			Assert.Null(await sam.Status.Adds(bob.Me, Heat));
			var page = sam.Page();
			var row = page.Lists.Single();
			Assert.Equal((OurListState.Waiting, "Leave. It goes from this PC, and Bob isn't asked any more."), (row.State, row.LeaveText));
			await page.RemoveFromListCommand.ExecuteAsync(row.Shown.Single());
			Assert.Equal("Removed Heat from our list.", page.Notice);
			await page.UndoDismissCommand.ExecuteAsync(null);
			await page.LeaveListCommand.ExecuteAsync(row);
			Assert.Equal("The list is gone, and Bob isn't asked any more.", page.Notice);

			Assert.Null(await sam.Status.Adds(bob.Me, Heat));
			await Until(() => State(bob, sam.Me) == OurListState.Invited);
			Assert.Null(await bob.Status.AcceptListAsync(sam.Me));
			await Until(() => row.State == OurListState.Shared);
			Assert.Equal("Leave. It goes from this PC; Bob keeps their own copy.", row.LeaveText);
			Assert.Null(await bob.Status.LeaveListAsync(sam.Me));
			await Until(() => row.State == OurListState.TheyLeft);
			await page.RemoveFromListCommand.ExecuteAsync(row.Shown.Single());
			Assert.Equal(("Removed Heat from our list.", "Leave. It goes from this PC."), (page.Notice, row.LeaveText));
			await page.LeaveListCommand.ExecuteAsync(row);
			Assert.Equal("The list is gone from this PC. Bob had left it.", page.Notice);
			page.Leave();
		});
	}

	[Fact]
	public void The_marks_of_removed_titles_are_bounded_with_nobody_else_on_the_list_and_a_full_list_says_what_drops_off()
	{
		var list = SharedList.Between(new string('a', 32), "me", "them", 1);
		var at = DateTimeOffset.UnixEpoch.AddDays(20000);
		for (var i = 0; i < 3 * SharedList.MaxMarks; i++)
		{
			var title = new PackTitle(PackTitle.Movie, "Film", Tmdb: (i + 1).ToString());
			Assert.True(list.Add(title, at.AddMinutes(i)) && list.Remove(title, at.AddMinutes(i)));
		}

		Assert.Equal(SharedList.MaxMarks, list.Copy().Entries.Count);
		var row = new OurListRow(InboxIdentity.Create("Sam").Me) { State = OurListState.Shared, Count = SharedList.MaxTitles };
		Assert.Equal("100 titles, as many as it holds. When you and Sam add more than that between you, the ones added first drop off.", row.Line);
	}
}

internal static class OurListCalls
{
	/// <summary>Adds a title; null when that was done and kept, whatever became of it.</summary>
	public static async Task<string?> Adds(this FriendPresence at, InboxAddress friend, PackTitle title) => (await at.AddToListAsync(friend, title)).Problem;
}
