using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23 (friend status): presence as the app runs it, between two PCs over a stand-in relay: nobody is told anything until picked, a
/// title goes only to a friend who gets titles, taking a choice back deletes it on the relay, and sleep, the inbox's switch and the status
/// switch each stop it.
/// </summary>
public sealed class FriendPresenceTests : IDisposable
{
	private static readonly PackTitle Heat = new(PackTitle.Movie, "Heat", 1995, Tmdb: "949");
	private readonly StatusWorld _w = new();

	public void Dispose() => _w.Dispose();

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	private async Task<(StatusPc Sam, StatusPc Bob)> Sharing(ShareLevel level)
	{
		var (sam, bob) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, level));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		return (sam, bob);
	}

	[Fact]
	public async Task Nothing_is_shared_until_a_friend_is_picked_and_then_only_that_friend_is_told()
	{
		var (sam, bob) = await _w.Friends();
		Assert.Equal((ShareLevel.Nothing, false), (sam.Status.ShareWith(bob.Me.Id), sam.Status.SharesAnything));
		await Task.Delay(300); // a few steps of both
		Assert.Equal((0, 0), (_w.Relay.SlotsFrom(sam.Me), _w.Relay.SlotsFrom(bob.Me)));
		var bobs = bob.Page();
		var row = bobs.Friends.Single();
		Assert.Equal(("Sam", "S", "You're friends", FriendStatusKind.None, false, "Sam, You're friends"), (row.Name, row.Initial, row.Line, row.Kind, row.IsOnline, row.FullName));
		Assert.Contains("nobody does until then", bobs.SharingLine, StringComparison.Ordinal);

		var sams = sam.Page();
		await sams.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Online));
		await Until(() => sams.Friends.Single().Share == ShareLevel.Online);
		await Until(() => sams.Friends.Single().Reaches); // Bob's Nixie took it
		await Until(() => sams.Notice == "Bob can see when you're online.");
		Assert.Equal(("Bob can see when you're online.", "Bob, You're friends. Bob can see when you're online"), (sams.Friends.Single().Sharing, sams.Friends.Single().FullName));

		await Until(() => bobs.Friends.Single().Line == "Online"); // the page follows without a visit
		Assert.Same(row, bobs.Friends.Single()); // the card stays the card: the keyboard keeps its place
		Assert.Equal((FriendStatusKind.Online, true, false, "Sam, Online"), (row.Kind, row.IsOnline, row.IsAway, row.FullName));
		Assert.Equal((1, 0), (_w.Relay.SlotsFrom(sam.Me), _w.Relay.SlotsFrom(bob.Me)));
		Assert.Equal((PresenceState.Offline, false), (sam.Status.Of(bob.Me).Presence.State, sam.Status.Of(bob.Me).Known)); // Bob picked nobody
		Assert.Equal("", sams.Friends.Single().Status);
	}

	[Fact]
	public async Task A_title_goes_only_to_a_friend_who_gets_titles_and_is_not_even_read_for_anyone_else()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var reads = 0;
		Task<WatchedTitle?> Read()
		{
			Interlocked.Increment(ref reads);
			return Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat));
		}

		sam.Status.Playing("film", false, Read);
		await Task.Delay(400);
		Assert.Equal((0, PresenceState.Online, (WatchedTitle?)null), (reads, bob.Status.Of(sam.Me).Presence.State, bob.Status.Of(sam.Me).Presence.What));

		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		await Until(() => bob.Status.Of(sam.Me).Presence is { State: PresenceState.Playing, What.Title.Name: "Heat" });
		Assert.Equal(1, reads);
		var page = bob.Page();
		var row = page.Friends.Single();
		Assert.Equal(("Watching Heat", FriendStatusKind.Watching, true, "Heat"), (row.Line, row.Kind, row.IsOnline, row.Watching?.Name));
		Assert.Equal(1, _w.Relay.SlotsFrom(sam.Me)); // the presence alone: no history beside it

		sam.Status.Playing("film", true, Read);
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Paused);
		Assert.Equal("Watching Heat", page.Friends.Single().Line); // paused reads the same
		Assert.Equal(0, bob.Status.Of(sam.Me).Presence.Position); // where in the film is never said

		sam.Status.Playing("episode", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(new PackTitle(PackTitle.Show, "Severance", 2022, Tvdb: "371980"), 2, 5)));
		await Until(() => page.Friends.Single().Line == "Watching Severance (S2 E5)");

		sam.Status.Playing("home video", false, () => Task.FromResult<WatchedTitle?>(null)); // no id every server shares: never named
		await Until(() => page.Friends.Single().Line == "Online");

		sam.Status.Playing("film", false, Read);
		await Until(() => page.Friends.Single().Line == "Watching Heat");
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online)); // less than before, mid-film
		await Until(() => page.Friends.Single().Line == "Online");
		Assert.Null(bob.Status.Of(sam.Me).Presence.What);

		sam.Status.Stopped();
		await Task.Delay(300);
		Assert.Equal("Online", page.Friends.Single().Line);
	}

	[Fact]
	public async Task Choosing_nothing_deletes_it_on_the_relay_and_removing_the_friend_does_too_with_an_undo()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		Assert.Equal(1, _w.Relay.SlotsFrom(sam.Me));
		var bobs = bob.Page();
		await Until(() => bobs.Friends.Single().Line == "Online");

		var sams = sam.Page();
		await sams.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Nothing));
		await Until(() => bobs.Friends.Single().Line == "Offline"); // told at once, not when the last status runs out
		Assert.Equal("Bob can't see your status.", sams.Notice);
		_w.Skew += TimeSpan.FromMinutes(2); // the "offline" itself is gone from the relay within a minute
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 0);

		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 1);
		await sams.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
		await Until(() => sams.Friends.Count == 0);
		Assert.Equal(("Removed Bob, with what they sent.", true, "Undo remove"), (sams.Notice, sams.HasUndo, sams.UndoName));
		await Until(() => bobs.Friends.Single().Line == "Offline" && !_w.Relay.Lets(sam.Me, bob.Me)); // Bob's Nixie is told, and his way into Sam's box is shut

		await sams.UndoDismissCommand.ExecuteAsync(null);
		await Until(() => sams.Friends.Count == 1);
		Assert.Equal(("Bob is back.", false, ShareLevel.Online), (sams.Notice, sams.HasUndo, sams.Friends.Single().Share));
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 1 && _w.Relay.Lets(sam.Me, bob.Me));

		await sams.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
		await Until(() => sams.Friends.Count == 0);
		sams.Leave(); // the Undo is gone: so is the choice, and adding Bob again starts at nothing
		Assert.Equal(ShareLevel.Nothing, sam.Status.ShareWith(bob.Me.Id));
		await Until(() => bobs.Friends.Single().Line == "Offline");
		// 1.23.2: Sam's "offline" is what the relay holds before the clock is moved. Bob's page can still read Offline from the first
		// removal, so it is no sign of that; and a clock moved while the write was on its way gave the value a minute from the new time
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 1 && _w.Relay.LongestFrom(sam.Me) <= FriendSync.GoodbyeKeep);
		_w.Skew += TimeSpan.FromMinutes(2); // the "offline" is gone from the relay within a minute
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 0);
	}

	[Fact]
	public async Task Sleep_says_goodbye_and_asks_nothing_and_wake_brings_it_back()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		await sam.Inbox.Hold(FriendInbox.Sleep, true);
		await Until(() => bob.Status.Of(sam.Me) is { Known: true, Presence.State: PresenceState.Offline });
		var calls = _w.Relay.CallsBy(sam.Me);
		await Task.Delay(500);
		Assert.Equal(calls, _w.Relay.CallsBy(sam.Me)); // not one request while it sleeps

		await sam.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
	}

	[Fact]
	public async Task Behind_for_five_minutes_is_away_unless_something_plays()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		sam.Status.Active(false);
		sam.Status.Playing("film", false, null);
		_w.Skew += FriendPresence.AwayAfter + TimeSpan.FromMinutes(1);
		await Task.Delay(500);
		Assert.Equal(PresenceState.Online, bob.Status.Of(sam.Me).Presence.State); // a film on the other screen: still there

		sam.Status.Playing("film", true, null);
		await Task.Delay(300);
		Assert.Equal(PresenceState.Online, bob.Status.Of(sam.Me).Presence.State); // paused just now
		_w.Skew += FriendPresence.AwayAfter + TimeSpan.FromMinutes(1);
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Away);
		var page = bob.Page();
		Assert.Equal(("Away", FriendStatusKind.Away, false, true), (page.Friends.Single().Line, page.Friends.Single().Kind, page.Friends.Single().IsOnline, page.Friends.Single().IsAway));

		sam.Status.Active(true);
		await Until(() => page.Friends.Single().Line == "Online");
	}

	[Fact]
	public async Task Turning_the_inbox_off_takes_everything_back_and_on_again_it_is_as_it_was()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var sams = sam.Me; // the page of a switched-off inbox has no address
		await sam.Inbox.SetEnabledAsync(false);
		Assert.Equal((0, false), (_w.Relay.GrantsOf(sams), sam.Status.IsOn)); // done before the switch's own call returns
		await Until(() => bob.Status.Of(sams) is { Known: true, Presence.State: PresenceState.Offline }); // Bob is told, and that runs out in a minute
		_w.Skew += TimeSpan.FromMinutes(2);
		Assert.Equal(0, _w.Relay.SlotsFrom(sams));
		var calls = _w.Relay.CallsBy(sams);
		await Task.Delay(400);
		Assert.Equal(calls, _w.Relay.CallsBy(sams));
		Assert.Equal(ShareLevel.Online, sam.Status.ShareWith(bob.Me.Id)); // the choice is this PC's, and stays

		await sam.Inbox.SetEnabledAsync(true);
		await Until(() => _w.Relay.SlotsFrom(sams) == 1 && bob.Status.Of(sams).Presence.State == PresenceState.Online);
	}

	/// <summary>
	/// The line said "a minute later the server holds none of it". The relay stops handing a value out when its minute is over, and deletes
	/// the row in a sweep that runs once in 24 hours (tools/friend-inbox/src/friends/slots.js).
	/// </summary>
	[Fact]
	public void The_line_on_taking_it_back_says_what_the_server_does_and_when()
	{
		Assert.EndsWith("Choosing Nothing takes it back: your friend's Nixie is told you're offline, the server stops handing that out within a minute and deletes it within a day.", FriendsViewModel.SharingText, StringComparison.Ordinal);
		Assert.DoesNotContain("holds none", FriendsViewModel.SharingText, StringComparison.Ordinal);
		var relay = File.ReadAllText(Path.Combine(HomeAndLibraryXamlTests.RepoRoot, "..", "tools", "friend-inbox", "src", "friends", "slots.js"));
		Assert.Contains("? now + 24 * HOUR : Infinity;", relay, StringComparison.Ordinal); // the sweep: if this changes, so does the line
		Assert.Contains("AND expires > ? ORDER BY id LIMIT ?", relay, StringComparison.Ordinal); // a read leaves out what has run out
	}

	/// <summary>
	/// The inbox switched off with no line: what the relay holds can't be taken back then. Off means not one request, so it is not tried again
	/// while the inbox is off; it is finished when the inbox is on again, also with friend status off by then.
	/// </summary>
	[Fact]
	public async Task The_inbox_switched_off_with_no_line_asks_nothing_while_it_is_off_and_takes_the_rest_back_when_it_is_on_again()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var sams = sam.Me;
		_w.Relay.Hook = r => new InboxAddress("x", Base64Url.TryDecode(r.Headers.GetValues("X-Key").Single())!).BoxHash == sams.BoxHash
			? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null; // Sam's PC has no line
		await sam.Inbox.SetEnabledAsync(false);
		Assert.True(_w.Relay.Lets(sams, bob.Me)); // it could not be taken back

		_w.Relay.Hook = null; // the line is back, and the inbox is off
		var (calls, seen) = (_w.Relay.CallsBy(sams), _w.Relay.Seen.Count);
		await sam.Status.SetEnabledAsync(false);
		await Task.Delay(500);
		Assert.Equal((calls, true), (_w.Relay.CallsBy(sams), _w.Relay.Lets(sams, bob.Me)));

		await sam.Inbox.SetEnabledAsync(true);
		await Until(() => !_w.Relay.Lets(sam.Me, bob.Me)); // what was left is taken back, though friend status is off now
		Assert.DoesNotContain(_w.Relay.Seen.Skip(seen), s => s.Who == sams.BoxHash && s.What is "PUT slot" or "PUT grant" or "GET slot"); // and nothing else of status
	}

	[Fact]
	public async Task The_status_switch_off_takes_everything_back_and_asks_nothing_while_the_inbox_goes_on()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		Assert.Null(await bob.Status.ShareAsync(sam.Me, ShareLevel.Online));
		using var screen = new TestScreen(); // 1.25.1: the page on a window thread of the test's own (two reloads ran at once, from two threads)
		var page = screen.On(() => sam.Page());
		await Until(() => screen.On(() => page.Friends.Single().Line == "Online"));

		await sam.Status.SetEnabledAsync(false); // as someone had it before there was one switch
		await Until(() => _w.Relay.GrantsOf(sam.Me) == 0);
		await Until(() => bob.Status.Of(sam.Me) is { Known: true, Presence.State: PresenceState.Offline });
		_w.Skew += TimeSpan.FromMinutes(2);
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 0);
		await Until(() => screen.On(() => page.Friends.Single().Line == "You're friends")); // nobody's status shows
		Assert.Equal((true, true, false, ShareLevel.Nothing), screen.On(() => (page.FriendsOn, page.StatusIsOff, page.Friends.Single().CanShare, page.Friends.Single().Share))); // the page says status is off, and offers it
		await Task.Delay(300);
		var calls = _w.Relay.StatusCallsBy(sam.Me);
		await Task.Delay(400);
		Assert.Equal(calls, _w.Relay.StatusCallsBy(sam.Me));
		Assert.Equal(InboxLiveState.Live, sam.Inbox.State);

		await screen.On(() => page.TurnOnStatusCommand.ExecuteAsync(null));
		Assert.Equal((false, FriendsViewModel.SharedAgainText), screen.On(() => (page.StatusIsOff, page.Notice))); // what was chosen before counts again, and that is said
		await Until(() => _w.Relay.Lets(sam.Me, bob.Me) && screen.On(() => page.Friends.Single().Share == ShareLevel.Online));
		_w.Skew += FriendSync.RefusedWait + TimeSpan.FromMinutes(1); // Bob's Nixie was turned away meanwhile, and tries again after this long at most
		await Until(() => screen.On(() => page.Friends.Single().Line == "Online"));
		Assert.Null(screen.Thrown);
	}

	[Fact]
	public async Task Closing_says_goodbye_and_the_next_start_shares_what_was_picked()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var sams = sam.Me;
		await sam.Status.DisposeAsync();
		await sam.Inbox.DisposeAsync();
		await Until(() => bob.Status.Of(sams) is { Known: true, Presence.State: PresenceState.Offline });
		Assert.Contains("\"Shares\"", File.ReadAllText(Path.Combine(sam.Folder, FileStatusStore.FileName)), StringComparison.Ordinal);

		var again = _w.Make("Sam", sam.Folder, sam.Settings);
		await again.Inbox.StartAsync();
		Assert.Equal(ShareLevel.Online, again.Status.ShareWith(bob.Me.Id));
		await Until(() => bob.Status.Of(sams).Presence.State == PresenceState.Online);
	}

	/// <summary>
	/// A second window read the choices at its start, while the first had the inbox. The person then chose Nothing in the first and closed it:
	/// the second took the inbox over with what it had read, shared the title again, and its next save wrote the old choice back.
	/// </summary>
	[Fact]
	public async Task A_second_window_that_takes_the_inbox_over_shares_what_the_file_says_not_what_it_read_at_its_start()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		var sams = sam.Me;
		var second = _w.Make("Sam", sam.Folder, sam.Settings);
		await second.Inbox.StartAsync();
		Assert.Equal(FriendInbox.OtherWindowText, second.Inbox.Problem);
		second.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat))); // a film in the second window: it reads the choices now
		Assert.Equal(ShareLevel.Watching, second.Status.ShareWith(bob.Me.Id));

		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Nothing));
		await Until(() => bob.Status.Of(sams) is { Known: true, Presence.State: PresenceState.Offline });
		await sam.Status.DisposeAsync();
		await sam.Inbox.DisposeAsync();

		var states = new ConcurrentBag<PresenceState>();
		bob.Status.Changed += () => states.Add(bob.Status.Of(sams).Presence.State);
		await second.Inbox.StartAsync(); // what the window's 15 second timer does once the first is gone
		Assert.Equal("", second.Inbox.Problem);
		await Task.Delay(1200); // many steps of both
		Assert.Equal(ShareLevel.Nothing, second.Status.ShareWith(bob.Me.Id));
		Assert.DoesNotContain(states, s => s != PresenceState.Offline);
		Assert.Equal(PresenceState.Offline, bob.Status.Of(sams).Presence.State);
		second.Status.Stopped();
		await second.Status.DisposeAsync(); // the save on the way out
		Assert.Empty(new FileStatusStore(Path.Combine(sam.Folder, FileStatusStore.FileName)).Load()!.Shares);
	}

	/// <summary>The file couldn't be replaced, and the choice of Nothing was undone with it: the friend went on seeing the title.</summary>
	[Fact]
	public async Task Choosing_less_counts_at_once_even_when_it_cant_be_saved_and_choosing_more_does_not()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		var page = sam.Page();
		var file = Path.Combine(sam.Folder, FileStatusStore.FileName);
		using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)) // another program has it: it can't be replaced
		{
			await page.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Nothing));
			Assert.Equal((ShareLevel.Nothing, ShareLevel.Nothing, ""), (sam.Status.ShareWith(bob.Me.Id), page.Friends.Single().Share, page.Friends.Single().Sharing));
			Assert.Equal("Bob can't see your status. " + FriendPresence.NotKeptText, page.Notice);
			Assert.Contains("may be back after Nixie restarts", page.Notice, StringComparison.Ordinal);
			await Until(() => bob.Status.Of(sam.Me) is { Known: true, Presence.State: PresenceState.Offline });

			Assert.Equal(FriendRequests.NotSavedText, await sam.Status.ShareAsync(bob.Me, ShareLevel.Online)); // more than before waits for the file
			Assert.Equal(ShareLevel.Nothing, sam.Status.ShareWith(bob.Me.Id));
			Assert.Single(new FileStatusStore(file).Load()!.Shares); // the file still has the old choice
		}

		await Until(() => new FileStatusStore(file).Load() is { Shares.Count: 0 }); // written with the next step, once it can be
	}

	/// <summary>Remove marked the request as no longer due and Undo didn't say otherwise: a friend added while the relay was out of reach was never asked.</summary>
	[Fact]
	public async Task Undo_of_remove_keeps_the_request_that_had_not_gone_out_yet()
	{
		var (sam, bob) = (_w.Make("Sam"), _w.Make("Bob"));
		await sam.Inbox.SetEnabledAsync(true);
		await bob.Inbox.SetEnabledAsync(true);
		_w.Relay.Hook = r => r.Method == HttpMethod.Put ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null; // the relay can't take anything now
		Assert.True((await sam.Inbox.AcceptAsync(sam.Inbox.Ask(bob.Link))).Added);
		await Task.Delay(200);
		Assert.Single(sam.Inbox.Book!.Due());

		var page = sam.Page();
		await page.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
		Assert.Empty(sam.Inbox.Book.Due()); // nobody who was removed is asked
		await page.UndoDismissCommand.ExecuteAsync(null);
		Assert.Equal(("Bob is back.", "Hasn't added you yet"), (page.Notice, page.Friends.Single().Line));
		Assert.Single(sam.Inbox.Book.Due()); // due again: it goes out when the inbox next reaches the relay
	}

	/// <summary>
	/// The second try, 20 seconds after a friend's box turned a write away, was not scheduled: it went out with the next step of the pace, 90
	/// seconds to 15 minutes later. Steps every 40 ms hid that, so this PC keeps the app's pace.
	/// </summary>
	[Fact]
	public async Task A_write_that_was_turned_away_is_tried_again_when_its_wait_is_over_not_at_the_next_step_of_the_pace()
	{
		_w.RetrySooner = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)]; // 20 seconds and 2 minutes in the app
		var (sam, bob) = await _w.Friends(samAtRealPace: true);
		_w.Relay.Hook = r => r.Method == HttpMethod.Put && r.RequestUri!.AbsolutePath.StartsWith("/slot/", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null;
		int Tries() => _w.Relay.Count("PUT slot", sam.Me);
		var clock = System.Diagnostics.Stopwatch.StartNew();
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => Tries() == 1);
		await Until(() => Tries() == 3); // after 1 second, and 2 more
		Assert.InRange(clock.Elapsed.TotalSeconds, 2.5, 9);
		await Task.Delay(1500);
		Assert.Equal(3, Tries()); // the third wait is ten minutes

		_w.Relay.Hook = null;
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching)); // chosen again: tried now
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
	}

	/// <summary>
	/// "Bob can see when you're online" was said the moment it was chosen, also when Bob's Nixie never takes it: the relay has no status routes
	/// (404), or Bob hasn't let this key in (403: an older Nixie, friend status off there, or his 16 places taken).
	/// </summary>
	[Theory]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.Forbidden)]
	public async Task That_a_friend_sees_this_pc_is_said_only_once_their_nixie_took_it(HttpStatusCode answer)
	{
		var (sam, bob) = await _w.Friends();
		HttpResponseMessage? Refuse(HttpRequestMessage r) => r.Method == HttpMethod.Put && r.RequestUri!.AbsolutePath.StartsWith("/slot/", StringComparison.Ordinal) ? new HttpResponseMessage(answer) : null;
		_w.Relay.Hook = Refuse;
		var page = sam.Page();
		await page.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Online));
		await Until(() => _w.Relay.Count("PUT slot", sam.Me) > 0);
		await Task.Delay(200);
		var row = page.Friends.Single();
		await Until(() => page.HasNotice); // said once it is known, or after two seconds
		Assert.Equal(("Shared once Bob's Nixie allows it.", ShareLevel.Online, false, "Shared once Bob's Nixie allows it.", "Bob, You're friends. Shared once Bob's Nixie allows it"),
			(page.Notice, row.Share, row.Reaches, row.Sharing, row.FullName));
		Assert.DoesNotContain("see", page.Notice + row.FullName, StringComparison.OrdinalIgnoreCase); // neither says he sees it
		Assert.False(bob.Status.Of(sam.Me).Known);

		_w.Relay.Hook = null; // Bob's Nixie lets this key in
		await page.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Watching)); // chosen again: tried now
		await Until(() => row.Sharing == "Bob can see when you're online and what you're watching.");
		await Until(() => page.Notice == row.Sharing);
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);

		_w.Relay.Hook = Refuse; // and no longer: the card stops saying so with the next write
		_w.Skew += TimeSpan.FromMinutes(3);
		await Until(() => row.Sharing == "Shared once Bob's Nixie allows it.");
	}

	/// <summary>
	/// Friend status was on as soon as the inbox was: someone who had the inbox on before 1.23 let every friend's key into their box (PUT /grant)
	/// by upgrading, which the relay sees, without having chosen anything.
	/// </summary>
	[Fact]
	public async Task With_the_inbox_on_and_friends_added_nothing_of_friend_status_is_sent_until_it_is_turned_on()
	{
		var first = _w.Make("Sam", turnStatusOn: false); // as the setting is before anyone touched it
		var bob = _w.Make("Bob");
		await first.Inbox.SetEnabledAsync(true);
		Assert.True((await bob.Inbox.AcceptAsync(bob.Inbox.Ask(first.Link))).Added);
		await Until(() => first.Inbox.Book!.Asking().Count == 1);
		Assert.True((await first.Inbox.AcceptAsync(first.Inbox.Book!.Asking().Single())).Added);
		await Until(() => bob.Inbox.Recipients().Count == 1 && first.Inbox.Recipients().Count == 1);
		Assert.Null(await bob.Status.ShareAsync(bob.Inbox.Recipients().Single(), ShareLevel.Online)); // Bob's Nixie has friend status on, and shares
		await first.Status.DisposeAsync();
		await first.Inbox.DisposeAsync();

		var sam = _w.Make("Sam", first.Folder, first.Settings, turnStatusOn: false); // the next start: the inbox is on, with a friend on both sides
		await sam.Inbox.StartAsync();
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		sam.Status.Active(false);
		sam.Status.Active(true);
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat)));
		var page = sam.Page();
		await Task.Delay(600);
		Assert.Equal((false, false, false), (SettingKeys.FriendStatus.Default.Value, sam.Status.Enabled, sam.Status.IsOn));
		Assert.Equal((0, 0), (_w.Relay.Count("PUT grant", sam.Me), _w.Relay.StatusCallsBy(sam.Me))); // no key is let in, and nothing else of it is asked
		Assert.False(File.Exists(Path.Combine(sam.Folder, FileStatusStore.FileName)));
		var row = page.Friends.Single();
		Assert.Equal((true, true, false, "You're friends", ""), (page.FriendsOn, page.StatusIsOff, row.CanShare, row.Line, row.Sharing));
		Assert.Contains("each friend (16 at most) may leave their status for you on Nixie's small server", page.StatusOffLine, StringComparison.Ordinal);

		await page.TurnOnStatusCommand.ExecuteAsync(null); // knowingly: the line by the button says what it sends
		Assert.Equal("", page.Notice); // nothing had been chosen to share
		await Until(() => _w.Relay.Count("PUT grant", sam.Me) == 1);
		await Until(() => page.Friends.Single().CanShare);
		Assert.Equal(ShareLevel.Nothing, page.Friends.Single().Share); // reading is on; sharing is still each friend's own choice
		_w.Skew += FriendSync.RefusedWait; // Bob's Nixie was turned away until now, and tries again
		await Until(() => page.Friends.Single().Line == "Online");
		Assert.Equal(0, _w.Relay.SlotsFrom(sam.Me));
	}

	/// <summary>A profile with an age limit shared the title that played, like any other, with a friend set to "What I'm watching".</summary>
	[Fact]
	public async Task A_profile_with_an_age_limit_shares_that_it_watches_and_never_what()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		var (limited, reads) = (true, 0);
		Task<WatchedTitle?> Read()
		{
			Interlocked.Increment(ref reads);
			return Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat));
		}

		var whats = new ConcurrentBag<WatchedTitle?>();
		bob.Status.Changed += () => whats.Add(bob.Status.Of(sam.Me).Presence.What);
		sam.Status.MayNameTitles = _ => Task.FromResult<bool?>(!limited);
		sam.Status.ProfileChanged();
		sam.Status.Playing("film", false, Read);
		var bobs = bob.Page();
		await Until(() => bobs.Friends.Single().Line == "Watching");
		var row = bobs.Friends.Single();
		Assert.Equal((PresenceState.Playing, null, FriendStatusKind.Watching, null, true), (bob.Status.Of(sam.Me).Presence.State, bob.Status.Of(sam.Me).Presence.What, row.Kind, row.Watching, row.IsOnline));
		sam.Status.Playing("film", true, Read);
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Paused);
		Assert.Equal("Watching", row.Line);
		Assert.Equal(0, reads); // the title isn't even read from the server

		// said where the choice is made: in the menu, in the notice and on the card
		var sams = sam.Page();
		await Until(() => sams.Friends.Single().Reaches);
		Assert.Equal((true, "Bob can see when you're online and that you're watching, never the title."), (sams.Friends.Single().NoTitles, sams.Friends.Single().Sharing));
		await sams.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Watching));
		await Until(() => sams.Notice == "Bob can see when you're online and that you're watching, never the title. " + FriendShare.NoTitlesText);
		// the sentence is about friend status, and true of it. It does not say "titles are never sent": a Watch together invite made from a
		// title carries that title's ids from any profile, as the person's own act for one chosen friend
		Assert.Contains("Friend status never sends a title from a profile with an age limit", sams.Notice, StringComparison.Ordinal);
		Assert.DoesNotContain("Titles are never sent", sams.Notice, StringComparison.Ordinal);

		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online)); // a friend who gets no titles sees Online, as from any profile
		await Until(() => row.Line == "Online");
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		await Until(() => row.Line == "Watching");
		Assert.All(whats, what => Assert.Null(what));

		limited = false; // the limit is taken off: the title goes from here on
		sam.Status.ProfileChanged();
		await Until(() => row.Line == "Watching Heat");
		await Until(() => !sams.Friends.Single().NoTitles && sams.Friends.Single().Sharing == "Bob can see when you're online and what you're watching.");
		Assert.Equal(1, reads);
	}

	/// <summary>
	/// Friend status is off until it is turned on, and the limit was only asked while it was on, when the page opened: so at everyone's first
	/// use "not asked yet" read as "limited". The menu, the notice and the card said titles are never sent from this profile, and then the
	/// title of the film that played was sent.
	/// </summary>
	[Fact]
	public async Task Turned_on_from_off_a_profile_without_a_limit_is_told_nothing_about_a_limit_and_no_title_goes_until_that_is_known()
	{
		var (sam, bob) = await _w.Friends();
		await sam.Status.SetEnabledAsync(false);
		var asked = 0;
		var answer = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
		sam.Status.MayNameTitles = _ =>
		{
			Interlocked.Increment(ref asked);
			return answer.Task; // the server takes its time
		};
		var page = sam.Page(); // the Friends page, with friend status off
		Assert.Equal((0, true), (asked, page.StatusIsOff));

		await page.TurnOnStatusCommand.ExecuteAsync(null);
		await Until(() => asked >= 1); // asked when it is turned on, not at the first title
		await Until(() => page.Friends.Single().CanShare);
		await page.SetShareCommand.ExecuteAsync(new FriendShare(bob.Me.Id, ShareLevel.Watching));
		Assert.Equal((false, false), (page.Friends.Single().NoTitles, sam.Status.TitlesLimited)); // not known yet: nothing about a limit
		var whats = new ConcurrentBag<WatchedTitle?>();
		bob.Status.Changed += () => whats.Add(bob.Status.Of(sam.Me).Presence.What);
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat)));
		var bobs = bob.Page();
		await Until(() => bobs.Friends.Single().Line == "Online");
		await Until(() => page.Friends.Single().Reaches);
		await Task.Delay(300);
		await Until(() => page.HasNotice);
		Assert.Equal(("Online", "Bob can see when you're online and what you're watching.", page.Notice), (bobs.Friends.Single().Line, page.Friends.Single().Sharing, page.Friends.Single().Sharing));
		Assert.All(whats, what => Assert.Null(what)); // and no title until it is known that there is no limit

		answer.SetResult(true);
		await Until(() => bobs.Friends.Single().Line == "Watching Heat");
		Assert.Equal((false, "Bob can see when you're online and what you're watching."), (page.Friends.Single().NoTitles, page.Friends.Single().Sharing));
	}

	/// <summary>The same when it is the inbox that comes on, with friend status on from before.</summary>
	[Fact]
	public async Task The_limit_is_asked_when_the_inbox_comes_on_with_friend_status_on()
	{
		var sam = _w.Make("Sam");
		var asked = 0;
		sam.Status.MayNameTitles = _ => Task.FromResult<bool?>(Interlocked.Increment(ref asked) < 0);
		await Task.Delay(200);
		Assert.Equal(0, asked); // the inbox is off: nothing to ask for
		await sam.Inbox.SetEnabledAsync(true);
		await Until(() => asked >= 1 && sam.Status.TitlesLimited);
	}

	/// <summary>
	/// One check on the limit that got no answer, on a profile without a limit: the title was held back (rightly) and stayed held back until a
	/// pause or the next film, though the server answered again a moment later.
	/// </summary>
	[Fact]
	public async Task A_title_held_back_because_the_limit_got_no_answer_goes_out_once_it_does()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		bool? answer = true;
		var asked = 0;
		sam.Status.MayNameTitles = _ =>
		{
			Interlocked.Increment(ref asked);
			return Task.FromResult(answer);
		};
		sam.Status.ProfileChanged();
		await Until(() => asked >= 1);
		var page = sam.Page();
		var bobs = bob.Page();
		answer = null; // the server doesn't answer
		var whats = new ConcurrentBag<WatchedTitle?>();
		bob.Status.Changed += () => whats.Add(bob.Status.Of(sam.Me).Presence.What);
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat)));
		var before = asked;
		await Until(() => asked >= before + 2); // asked for the title, and again
		Assert.Equal(("Online", false, false), (bobs.Friends.Single().Line, page.Friends.Single().NoTitles, sam.Status.TitlesLimited)); // no title, and nothing said about a limit
		Assert.All(whats, what => Assert.Null(what));

		answer = true; // it answers again: the same film, not paused, nothing else done
		await Until(() => bobs.Friends.Single().Line == "Watching Heat");
	}

	/// <summary>
	/// The same at the app's own pace (<see cref="SyncPace"/>: 30 seconds, 90 with the relay's push up): the limit was only asked again at the next
	/// step, so with the push connected a title waited a minute and a half and more for an answer that was there after one retry time.
	/// </summary>
	[Fact]
	public async Task At_the_apps_own_pace_a_title_that_waits_for_the_limit_is_asked_for_again_after_the_retry_time_not_at_the_next_step()
	{
		var (sam, bob) = await _w.Friends(samAtRealPace: true);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		await Until(() => sam.Inbox.State == InboxLiveState.Live); // the push is up: the pace is the slow one
		Assert.True(SyncPace.FrontWithPush >= TimeSpan.FromSeconds(60) && SyncPace.Front >= TimeSpan.FromSeconds(20)); // far longer than this test waits
		bool? answer = null; // the server doesn't answer
		var asked = 0;
		sam.Status.MayNameTitles = _ =>
		{
			Interlocked.Increment(ref asked);
			return Task.FromResult(answer);
		};
		sam.Status.ProfileChanged();
		var bobs = bob.Page();
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat)));
		await Until(() => asked >= 1);
		await Task.Delay(300); // the steps that Playing itself brought forward are done
		var before = asked;

		answer = true; // it answers again; nothing else happens on this PC
		await Until(() => asked > before); // asked again within the retry time (and the loop's shortest wait), not in 30 to 90 seconds
		await Until(() => bobs.Friends.Single().Line == "Watching Heat");
	}

	/// <summary>
	/// A choice of less that couldn't be written down counted until the file was read again: the inbox turned off and on did that, with no
	/// restart, and the friend was shared with again.
	/// </summary>
	[Fact]
	public async Task A_choice_of_nothing_that_couldnt_be_saved_stands_when_the_inbox_is_turned_off_and_on()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var sams = sam.Me;
		var file = Path.Combine(sam.Folder, FileStatusStore.FileName);
		using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)) // another program has it: it can't be replaced
		{
			Assert.Equal(FriendPresence.NotKeptText, await sam.Status.ShareAsync(bob.Me, ShareLevel.Nothing));
			await Until(() => bob.Status.Of(sams) is { Known: true, Presence.State: PresenceState.Offline });
			var states = new ConcurrentBag<PresenceState>();
			bob.Status.Changed += () => states.Add(bob.Status.Of(sams).Presence.State);
			await sam.Inbox.SetEnabledAsync(false);
			await sam.Inbox.SetEnabledAsync(true);
			await Until(() => sam.Inbox.State == InboxLiveState.Live);
			await Task.Delay(800); // many steps
			Assert.Single(new FileStatusStore(file).Load()!.Shares); // the file still says Online
			Assert.Equal((ShareLevel.Nothing, false), (sam.Status.ShareWith(bob.Me.Id), sam.Status.SharesAnything));
			Assert.DoesNotContain(states, s => s != PresenceState.Offline);
		}

		await Until(() => new FileStatusStore(file).Load() is { Shares.Count: 0 }); // written once it can be
	}

	/// <summary>
	/// Two waits were kept in one place: the one after a friend's box turned a write away, and the one a box asked for (429, Retry-After).
	/// Choosing for that friend again clears the first, and cleared the second with it: a write at once, inside the hour the relay asked for.
	/// </summary>
	[Fact]
	public async Task Choosing_again_and_a_friend_showing_up_do_not_shorten_the_time_their_box_asked_for()
	{
		var (sam, bob) = await _w.Friends();
		var bobs = $"/slot/{bob.Me.BoxHash}/";
		bool ToBob(HttpRequestMessage r) => r.Method == HttpMethod.Put && r.RequestUri!.AbsolutePath.StartsWith(bobs, StringComparison.Ordinal);
		_w.Relay.Hook = r => ToBob(r) ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null;
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => _w.Relay.Count("PUT slot", sam.Me, bob.Me) == 1); // turned away
		_w.Relay.Hook = r => ToBob(r) ? Busy(3600) : null;
		_w.Skew += TimeSpan.FromMinutes(1); // the next try, which is told to wait an hour
		await Until(() => _w.Relay.Count("PUT slot", sam.Me, bob.Me) == 2);
		await Task.Delay(300);

		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Watching)); // chosen again
		await Task.Delay(400);
		Assert.Equal(2, _w.Relay.Count("PUT slot", sam.Me, bob.Me));
		Assert.Null(await bob.Status.ShareAsync(sam.Me, ShareLevel.Online)); // Bob's status arrives for the first time
		await Until(() => sam.Status.Of(bob.Me).Presence.State == PresenceState.Online);
		await Task.Delay(400);
		Assert.Equal(2, _w.Relay.Count("PUT slot", sam.Me, bob.Me));

		_w.Skew += TimeSpan.FromMinutes(61); // the hour is over
		await Until(() => _w.Relay.Count("PUT slot", sam.Me, bob.Me) == 3);
	}

	/// <summary>
	/// With nobody shared with, the moment this PC would turn "away" still ran a step: four requests about every five minutes on a PC left
	/// alone, to tell nobody. The quiet pace is a read every 15 minutes.
	/// </summary>
	[Fact]
	public async Task With_nobody_shared_with_the_moment_of_away_asks_the_relay_nothing()
	{
		var (sam, _) = await _w.Friends(samAtRealPace: true);
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		var clock = System.Diagnostics.Stopwatch.StartNew();
		sam.Status.IdleFor = () => FriendPresence.AwayAfter - TimeSpan.FromSeconds(1.5) + clock.Elapsed; // away in a second and a half
		sam.Status.Active(false);
		sam.Status.Active(true); // a step, which sees that
		await Task.Delay(700);
		var calls = _w.Relay.StatusCallsBy(sam.Me);
		await Task.Delay(2500); // past the moment of away, and the looks for someone coming back
		Assert.Equal(calls, _w.Relay.StatusCallsBy(sam.Me));
	}

	/// <summary>
	/// With the relay out, what a friend held of this PC ran out after four minutes and the card said "Shared once Bob's Nixie allows it":
	/// Bob's Nixie allows it. It is this PC that can't get through.
	/// </summary>
	[Fact]
	public async Task With_the_relay_out_the_card_says_so_and_does_not_put_it_on_the_friend()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var page = sam.Page();
		var row = page.Friends.Single();
		await Until(() => row.Sharing == "Bob can see when you're online.");
		// The page is told (Changed) and reads again. In the app that is one thread; here each reload runs on the thread that raised it, and
		// one that began earlier can finish later with what it read then. So: that it was told, and then what a read says.
		var told = 0;
		sam.Status.Changed += () => Interlocked.Increment(ref told);
		_w.Relay.Hook = r => r.RequestUri!.AbsolutePath.StartsWith("/box", StringComparison.Ordinal) ? null : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
		await Until(() => sam.Status.NoLine && told > 0);
		page.Load();
		Assert.Equal("Not shared right now: Nixie can't reach its server for friends.", row.Sharing);
		_w.Skew += TimeSpan.FromMinutes(20); // what Bob's Nixie held has run out by now
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Offline);
		await Task.Delay(300);
		page.Load();
		Assert.Equal((FriendRow.NoLineText, true, false), (row.Sharing, sam.Status.NoLine, sam.Status.Reaches(bob.Me)));

		told = 0;
		_w.Relay.Hook = null; // back
		_w.Skew += TimeSpan.FromMinutes(20);
		await Until(() => !sam.Status.NoLine && sam.Status.Reaches(bob.Me) && told > 0);
		page.Load();
		Assert.Equal("Bob can see when you're online.", row.Sharing);
	}

	/// <summary>The check on the limit was on its way when another profile signed in (or the limits changed): its answer, "no limit", named the new profile's title.</summary>
	[Fact]
	public async Task An_answer_on_the_limit_that_was_asked_for_another_profile_sends_no_title()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		var whats = new ConcurrentBag<WatchedTitle?>();
		bob.Status.Changed += () => whats.Add(bob.Status.Of(sam.Me).Presence.What);
		var open = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
		var asked = 0;
		sam.Status.MayNameTitles = _ =>
		{
			Interlocked.Increment(ref asked);
			return open.Task; // the profile without a limit: its answer is held
		};
		sam.Status.ProfileChanged();
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat)));
		await Until(() => asked >= 2); // for the menu, and for the title

		sam.Status.MayNameTitles = _ => Task.FromResult<bool?>(false); // a profile with a limit signs in
		sam.Status.ProfileChanged();
		var bobs = bob.Page();
		await Until(() => bobs.Friends.Single().Line == "Watching");
		open.SetResult(true); // the old answer arrives now
		await Task.Delay(500);
		Assert.Equal(("Watching", true), (bobs.Friends.Single().Line, sam.Status.TitlesLimited));
		Assert.All(whats, what => Assert.Null(what));
	}

	/// <summary>
	/// Removing a friend deleted this PC's status from their box and shut their key out, and their Nixie, never told, went on saying Online
	/// (or the title) until the value it held ran out, 4 to 15 minutes later. Choosing Nothing told them at once.
	/// </summary>
	[Fact]
	public async Task Removing_a_friend_tells_their_nixie_offline_first_and_then_shuts_their_key_out()
	{
		var (sam, bob) = await Sharing(ShareLevel.Watching);
		sam.Status.Playing("film", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Heat)));
		var bobs = bob.Page();
		await Until(() => bobs.Friends.Single().Line == "Watching Heat");

		var page = sam.Page();
		await page.RemoveFriendCommand.ExecuteAsync(bob.Me.Id);
		await Until(() => bobs.Friends.Single().Line == "Offline"); // at once
		await Until(() => !_w.Relay.Lets(sam.Me, bob.Me));
		var seen = _w.Relay.Seen.Where(s => s.Who == sam.Me.BoxHash).ToList();
		var shutOut = seen.FindIndex(s => s.What == "DELETE grant");
		Assert.EndsWith("/60", seen.Take(shutOut).Last(s => s.What == "PUT slot").Path, StringComparison.Ordinal); // the "offline", kept a minute, before that
		Assert.DoesNotContain(seen, s => s.What == "DELETE slot");
		_w.Skew += TimeSpan.FromMinutes(2);
		await Until(() => _w.Relay.SlotsFrom(sam.Me) == 0);
		Assert.Equal("Offline", bobs.Friends.Single().Line);
	}

	/// <summary>With Nixie in front, a PC nobody was at said Online for as long as Nixie was open: away only counted time behind another window.</summary>
	[Fact]
	public async Task In_front_with_nobody_at_the_pc_for_five_minutes_is_away_unless_a_film_plays()
	{
		var (sam, bob) = await Sharing(ShareLevel.Online);
		var idle = FriendPresence.AwayAfter - TimeSpan.FromSeconds(10);
		sam.Status.IdleFor = () => idle;
		await Task.Delay(300);
		Assert.Equal(PresenceState.Online, bob.Status.Of(sam.Me).Presence.State);

		idle = FriendPresence.AwayAfter + TimeSpan.FromSeconds(1); // Nixie is in front the whole time
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Away);
		sam.Status.Playing("film", false, null); // a film plays: nobody touches anything for two hours
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		sam.Status.Playing("film", true, null); // paused, and still nobody there
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Away);
		idle = TimeSpan.FromSeconds(2); // someone is back
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
	}

	/// <summary>The same at the app's own pace: away comes when the five minutes are up, and someone coming back is seen, with no step of the pace in between.</summary>
	[Fact]
	public async Task Away_for_nobody_at_the_pc_comes_on_time_and_goes_when_someone_is_back()
	{
		var (sam, bob) = await _w.Friends(samAtRealPace: true);
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var back = false;
		sam.Status.IdleFor = () => back ? TimeSpan.Zero : FriendPresence.AwayAfter - TimeSpan.FromSeconds(1.5) + clock.Elapsed; // a second and a half short of away, and counting
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Away);
		Assert.InRange(clock.Elapsed.TotalSeconds, 1.4, 8);

		var steps = _w.Relay.StatusCallsBy(sam.Me);
		await Task.Delay(700); // it looks whether someone is back, and asks the relay nothing for that
		Assert.Equal(steps, _w.Relay.StatusCallsBy(sam.Me));
		back = true;
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
	}

	private static HttpResponseMessage Busy(int seconds)
	{
		var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
		busy.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
		return busy;
	}

	/// <summary>A wake (the window going behind, a film starting) ran a step at once, whatever the relay had asked for.</summary>
	[Fact]
	public async Task After_the_relay_asks_for_an_hour_nothing_on_this_pc_brings_the_next_request_forward()
	{
		var (sam, bob) = await _w.Friends(samAtRealPace: true);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		await Task.Delay(200);
		_w.Relay.Hook = r => r.RequestUri!.AbsolutePath.StartsWith("/box", StringComparison.Ordinal) ? null : Busy(3600);
		var before = _w.Relay.StatusCallsBy(sam.Me);
		sam.Status.Active(false);
		await Until(() => _w.Relay.StatusCallsBy(sam.Me) > before); // the step that is told "slow down", for an hour
		await Task.Delay(200);
		var told = _w.Relay.StatusCallsBy(sam.Me);

		for (var i = 0; i < 10; i++)
		{
			sam.Status.Active(i % 2 == 0);
			await Task.Delay(60);
		}

		sam.Status.Playing("film", false, null);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Nothing)); // the person's own choice counts here, and goes out when the relay allows
		await Task.Delay(400);
		Assert.Equal(told, _w.Relay.StatusCallsBy(sam.Me));
		await sam.Status.DisposeAsync(); // no goodbye either
		Assert.Equal(told, _w.Relay.StatusCallsBy(sam.Me));
	}

	/// <summary>Each change of focus wrote the status again, because the time the relay keeps it for differs in front and behind.</summary>
	[Fact]
	public async Task A_change_of_focus_alone_writes_nothing_and_the_value_is_renewed_at_half_its_time()
	{
		var (sam, bob) = await _w.Friends(samAtRealPace: true);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		int Writes() => _w.Relay.Count("PUT slot", sam.Me);
		string Last() => _w.Relay.Seen.Last(s => s.What == "PUT slot" && s.Who == sam.Me.BoxHash).Path;
		Assert.Equal(1, Writes());
		Assert.EndsWith("/240", Last(), StringComparison.Ordinal); // in front: kept four minutes

		for (var i = 0; i < 11; i++)
		{
			sam.Status.Active(i % 2 == 1); // behind, in front, ... and behind at the end
			await Task.Delay(60);
		}

		await Task.Delay(300);
		Assert.Equal((1, PresenceState.Online), (Writes(), bob.Status.Of(sam.Me).Presence.State));

		_w.Skew += TimeSpan.FromMinutes(2.5); // past half its time, still behind
		sam.Status.Playing("film", true, null); // something to wake a step with: paused, so still not in front
		await Until(() => Writes() == 2);
		Assert.EndsWith("/900", Last(), StringComparison.Ordinal); // behind: kept fifteen minutes from here on

		sam.Status.Active(true); // in front again: the fifteen minutes would outlast a crash, so the short time is written, once
		await Until(() => Writes() == 3);
		Assert.EndsWith("/240", Last(), StringComparison.Ordinal);
		sam.Status.Active(false);
		sam.Status.Active(true);
		await Task.Delay(300);
		Assert.Equal(3, Writes());
	}

	/// <summary>One friend's box saying "slow down" stopped the whole step: nobody else was told anything, and nobody's status was read.</summary>
	[Fact]
	public async Task A_slow_down_from_one_friends_box_leaves_the_other_friends_as_they_were()
	{
		var (sam, bob) = await _w.Friends();
		var cat = _w.Make("Cat");
		await _w.Befriend(sam, cat);
		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		Assert.Null(await sam.Status.ShareAsync(cat.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online && cat.Status.Of(sam.Me).Presence.State == PresenceState.Online);

		var bobs = $"/slot/{bob.Me.BoxHash}/";
		_w.Relay.Hook = r => r.Method == HttpMethod.Put && r.RequestUri!.AbsolutePath.StartsWith(bobs, StringComparison.Ordinal) ? Busy(3600) : null;
		var tries = _w.Relay.Count("PUT slot", sam.Me, bob.Me);
		sam.Status.Active(false);
		_w.Skew += FriendPresence.AwayAfter + TimeSpan.FromMinutes(1); // away now: a new value for both
		await Until(() => cat.Status.Of(sam.Me).Presence.State == PresenceState.Away); // Cat is told all the same

		Assert.Null(await cat.Status.ShareAsync(sam.Me, ShareLevel.Online));
		var page = sam.Page();
		await Until(() => page.Friends.Single(f => f.Name == "Cat").Line == "Online"); // and what Cat says is still read
		await Task.Delay(400);
		Assert.Equal(tries + 1, _w.Relay.Count("PUT slot", sam.Me, bob.Me)); // Bob's box was asked once, and not again within the hour
	}

	[Fact]
	public async Task One_switch_turns_on_the_inbox_and_friend_status_shares_nothing_and_takes_both_back()
	{
		var sam = _w.Make("Sam", turnStatusOn: false);
		var bob = _w.Make("Bob");
		await bob.Inbox.SetEnabledAsync(true);
		var page = sam.Page();
		Assert.Equal((false, false, false), (page.FriendsOn, sam.Inbox.Enabled, sam.Status.Enabled));

		page.FriendsOn = true;
		Assert.True(page.FriendsOn); // at once: the switch doesn't jump back
		await Until(() => sam.Inbox.State == InboxLiveState.Live && sam.Status.IsOn);
		await _w.Befriend(sam, bob);
		Assert.Equal((ShareLevel.Nothing, false, ""), (sam.Status.ShareWith(bob.Me.Id), sam.Status.SharesAnything, page.Notice));
		await Task.Delay(200);
		Assert.Equal(0, _w.Relay.SlotsFrom(sam.Me)); // on for reading; nobody is told anything

		Assert.Null(await sam.Status.ShareAsync(bob.Me, ShareLevel.Online));
		await Until(() => bob.Status.Of(sam.Me).Presence.State == PresenceState.Online);
		var sams = sam.Me;
		page.FriendsOn = false;
		Assert.False(page.FriendsOn);
		await Until(() => bob.Status.Of(sams).Presence.State == PresenceState.Offline && _w.Relay.GrantsOf(sams) == 0);
		await Until(() => !sam.Status.Enabled && sam.Inbox.Book is null);

		page.FriendsOn = true; // the choice made for Bob is this PC's own and stays: that it counts again is said
		Assert.Equal(FriendsViewModel.SharedAgainText, page.Notice);
		await Until(() => bob.Status.Of(sams).Presence.State == PresenceState.Online);
	}

	/// <summary>Off, and on again before the first press had finished: the late half of "off" must not turn status off under a switch that says on.</summary>
	[Fact]
	public async Task The_last_press_of_the_switch_wins()
	{
		var sam = _w.Make("Sam");
		var both = new FriendsSwitch(sam.Inbox, sam.Status);
		await both.SetAsync(true);
		var leaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		sam.Inbox.LeavingWatch = _ => leaving.Task; // closing takes its time
		var off = both.SetAsync(false);
		var on = both.SetAsync(true);
		leaving.SetResult();
		await off;
		await on;
		Assert.Equal((true, true, true, false), (both.IsOn, sam.Inbox.Enabled, sam.Status.Enabled, both.StatusIsOff));
	}

	[Theory]
	[InlineData(true, false)] // on 1.23 with only the inbox on
	[InlineData(false, true)] // status chosen, and the inbox turned off since
	[InlineData(false, false)]
	public async Task An_upgrade_turns_nothing_on(bool inbox, bool status)
	{
		var settings = new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInbox, inbox);
		settings.SaveSetting(SettingKeys.FriendStatus, status);
		var sam = _w.Make("Sam", settings: settings, turnStatusOn: false);
		if (inbox)
		{
			await sam.Inbox.StartAsync();
		}

		var page = sam.Page();
		await Task.Delay(200);
		page.Leave();
		Assert.Equal((inbox, status), (settings.ReadSetting(SettingKeys.FriendInbox), settings.ReadSetting(SettingKeys.FriendStatus)));
		Assert.Equal((inbox, inbox && !status), (page.FriendsOn, page.StatusIsOff));
	}

	[Fact]
	public async Task The_inbox_switch_on_the_page_turns_it_on_and_the_add_panel_closes_on_leaving()
	{
		var sam = _w.Make("Sam");
		var page = sam.Page();
		Assert.Equal((true, false, false, true), (page.InboxIsOff, page.FriendsOn, page.HasLink, page.HasInbox));
		foreach (var seen in new[] { "your IP address", "when your Nixie is", "never names or titles" })
		{
			Assert.Contains(seen, page.SwitchLine, StringComparison.Ordinal); // beside the switch, before it is pressed
		}

		foreach (var seen in new[] { "your IP address", "when your Nixie is connected", "one PC wrote to another and when", "after 30 days", "16 at most", "Nobody sees your status until you choose it", "takes back what was shared" })
		{
			Assert.Contains(seen, page.SwitchDetails, StringComparison.Ordinal);
		}
		Assert.Equal(("The friends you add show here while Friends is on.", "What friends send shows here while Friends is on."), (page.FriendsEmpty, page.SuggestionsEmpty)); // never "No friends yet": off, they aren't read
		Assert.Equal(0, _w.Relay.Calls);

		page.FriendsOn = true;
		await Until(() => page.HasLink);
		Assert.Equal((false, true, "No friends yet. Send a friend your link, or paste theirs."), (page.InboxIsOff, page.FriendsOn, page.FriendsEmpty));

		page.ToggleAddCommand.Execute(null);
		Assert.True(page.IsAdding);
		page.Leave();
		Assert.False(page.IsAdding);
	}

	[Fact]
	public async Task Status_is_shared_with_sixteen_friends_at_most_and_a_file_that_cant_be_read_shares_with_nobody()
	{
		var sam = _w.Make("Sam");
		for (var i = 0; i < FriendPresence.MaxFriends; i++)
		{
			Assert.Null(await sam.Status.ShareAsync(InboxIdentity.Create("F" + i).Me, ShareLevel.Online));
		}

		var one = InboxIdentity.Create("One too many").Me;
		Assert.Equal(FriendPresence.TooManyText, await sam.Status.ShareAsync(one, ShareLevel.Watching));
		Assert.Equal(ShareLevel.Nothing, sam.Status.ShareWith(one.Id));
		Assert.Equal(0, _w.Relay.Calls); // the inbox is off: a choice alone contacts nobody

		var file = Path.Combine(sam.Folder, FileStatusStore.FileName);
		Assert.Equal(FriendPresence.MaxFriends, new FileStatusStore(file).Load()!.Shares.Count);
		File.WriteAllText(file, "{ not json");
		File.Delete(file + ".bak");
		Assert.Null(new FileStatusStore(file).Load());
		Assert.False(_w.Make("Sam again", sam.Folder).Status.SharesAnything);
	}

	[Fact]
	public async Task What_plays_is_named_by_shared_ids_alone_a_film_by_its_own_an_episode_by_its_shows()
	{
		static BaseItemDto Item(BaseItemDto_Type type, string name, string? tmdb = null) => new()
		{
			Id = Guid.NewGuid(),
			Name = name,
			Type = type,
			ProviderIds = tmdb is null ? null : new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tmdb"] = tmdb } },
		};
		var film = Item(BaseItemDto_Type.Movie, "Heat", "949");
		var show = Item(BaseItemDto_Type.Series, "Severance", "95396");
		var episode = Item(BaseItemDto_Type.Episode, "Hello, Ms. Cobel", "7");
		(episode.SeriesId, episode.ParentIndexNumber, episode.IndexNumber) = (show.Id, 2, 1);
		var home = Item(BaseItemDto_Type.Movie, "Summer 2019");
		var orphan = Item(BaseItemDto_Type.Episode, "Lost", "8");
		var all = new[] { film, show, episode, home, orphan }.ToDictionary(i => i.Id!.Value);
		Task<BaseItemDto?> Read(Guid id) => Task.FromResult(all.GetValueOrDefault(id));

		Assert.Equal(new WatchedTitle(new PackTitle(PackTitle.Movie, "Heat", Tmdb: "949")), await PlayingStatus.WatchedOf(film.Id.ToString(), Read));
		Assert.Equal(new WatchedTitle(new PackTitle(PackTitle.Show, "Severance", Tmdb: "95396"), 2, 1), await PlayingStatus.WatchedOf(episode.Id!.Value.ToString("N"), Read));
		Assert.Null(await PlayingStatus.WatchedOf(home.Id.ToString(), Read)); // nothing of this server's own is named
		Assert.Null(await PlayingStatus.WatchedOf(orphan.Id.ToString(), Read));
		Assert.Null(await PlayingStatus.WatchedOf(show.Id.ToString(), Read)); // a show is not something that plays
		Assert.Null(await PlayingStatus.WatchedOf("not an id", Read));
		Assert.Null(await PlayingStatus.WatchedOf(Guid.NewGuid().ToString(), Read));
	}
}

/// <summary>One PC of <see cref="StatusWorld"/>.</summary>
internal sealed record StatusPc(FriendInbox Inbox, FriendPresence Status, SocialStore Social, FriendInboxAppTests.Memory Settings, string Folder)
{
	public InboxAddress Me => Inbox.Book!.Me.Me;

	public string Link => FriendLink.ToNixieLink(Me);

	/// <summary>The Friends page of this PC, loaded.</summary>
	public FriendsViewModel Page(SuggestionNames? names = null)
	{
		var page = new FriendsViewModel(Social, inbox: Inbox, names: names, presence: Status);
		page.Load();
		return page;
	}
}

/// <summary>PCs with the friend inbox and friend status as the app wires them, on one stand-in relay and one clock that can be moved.</summary>
internal sealed class StatusWorld : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-status-" + Guid.NewGuid().ToString("N"));
	private readonly List<StatusPc> _pcs = [];

	public StatusWorld() => Relay = new StatusRelay(() => Now);

	public StatusRelay Relay { get; }

	/// <summary>For the PCs made from here on: the waits after a write is turned away, in place of 20 seconds and 2 minutes.</summary>
	public TimeSpan[]? RetrySooner { get; set; }

	/// <summary>For the PCs made from here on: the first wait before a status file in use is tried again, in place of 2 seconds.</summary>
	public TimeSpan FileRetry { get; set; } = TimeSpan.FromSeconds(2);

	/// <summary>Added to every PC's clock and the relay's.</summary>
	public TimeSpan Skew { get; set; }

	public DateTimeOffset Now => DateTimeOffset.UtcNow + Skew;

	/// <param name="realPace">Steps come when the app's own pace says so (30 seconds to 15 minutes, and what is due before that), not every 40 ms: for what must not happen in between.</param>
	/// <param name="ahead">How far this PC's clock is ahead of the others'.</param>
	/// <param name="turnStatusOn">Friend status is on, as after its switch was turned on; false leaves the setting as it is (off, on a PC nobody touched it on).</param>
	public StatusPc Make(string name, string? folder = null, FriendInboxAppTests.Memory? settings = null, bool realPace = false, bool turnStatusOn = true, TimeSpan ahead = default)
	{
		folder ??= Path.Combine(_dir, name);
		settings ??= new FriendInboxAppTests.Memory();
		settings.SaveSetting(SettingKeys.FriendInboxRelay, "https://relay.example");
		if (turnStatusOn)
		{
			settings.SaveSetting(SettingKeys.FriendStatus, true);
		}

		var social = new SocialStore(Path.Combine(folder, "social.json"), b => b, b => b);
		social.Identity(name).Dispose();
		var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(folder, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(folder))
		{
			NewHttp = () => new HttpClient(Relay, false),
			NewSocket = (_, me) => Relay.SocketFor(me.Me),
			Now = () => Now + ahead,
		};
		var status = new FriendPresence(inbox, new FileStatusStore(Path.Combine(folder, FileStatusStore.FileName)), settings)
		{
			Every = realPace ? null : TimeSpan.FromMilliseconds(40),
			RetrySooner = RetrySooner,
			FileRetry = FileRetry,
			IdleCheck = TimeSpan.FromMilliseconds(200), // 20 seconds in the app
			TitleRetry = TimeSpan.FromMilliseconds(100), // 30 seconds in the app
			Gather = TimeSpan.FromMilliseconds(10),
		};
		status.Start();
		var pc = new StatusPc(inbox, status, social, settings, folder);
		_pcs.Add(pc);
		return pc;
	}

	/// <summary>Sam and Bob, added on both sides, each having let the other's key in.</summary>
	public async Task<(StatusPc Sam, StatusPc Bob)> Friends(bool samAtRealPace = false)
	{
		var (sam, bob) = (Make("Sam", realPace: samAtRealPace), Make("Bob"));
		await Befriend(sam, bob);
		return (sam, bob);
	}

	/// <summary><paramref name="b"/> opens <paramref name="a"/>'s link, <paramref name="a"/> says yes, and each has let the other's key in.</summary>
	public async Task Befriend(StatusPc a, StatusPc b)
	{
		await a.Inbox.SetEnabledAsync(true);
		var (added, text) = await b.Inbox.AcceptAsync(b.Inbox.Ask(a.Link));
		Assert.True(added, text);
		await FriendInboxLiveTests.Until(() => a.Inbox.Book!.Asking().Any(q => q.Person?.Inbox?.Id == b.Me.Id));
		Assert.True((await a.Inbox.AcceptAsync(a.Inbox.Book!.Asking().Single(q => q.Person?.Inbox?.Id == b.Me.Id))).Added);
		await FriendInboxLiveTests.Until(() => b.Inbox.Recipients().Any(r => r.Id == a.Me.Id) && Relay.Lets(a.Me, b.Me) && Relay.Lets(b.Me, a.Me));
	}

	public void Dispose()
	{
		foreach (var pc in _pcs)
		{
			pc.Status.DisposeAsync().AsTask().GetAwaiter().GetResult();
			pc.Inbox.DisposeAsync().AsTask().GetAwaiter().GetResult();
		}

		TestFolder.Delete(_dir);
	}
}

/// <summary>The relay in memory: boxes with a push to the open socket (as FriendInboxAppTests' stand-in), and the slot calls (as FriendSyncTests').</summary>
internal sealed class StatusRelay(Func<DateTimeOffset> now) : HttpMessageHandler
{
	private readonly Lock _lock = new();
	private readonly List<(long Id, string To, string Body)> _packs = [];
	private readonly Dictionary<string, List<Line>> _lines = [];
	private readonly Dictionary<(string Box, string Writer, string Tag), (long Id, string Body, DateTimeOffset Expires)> _slots = [];
	private readonly HashSet<(string Box, string Writer)> _grants = [];
	private readonly ConcurrentQueue<(string Key, bool Status)> _calls = new();
	private long _next;

	public int Calls => _calls.Count;

	public int CallsBy(InboxAddress who) => _calls.Count(c => c.Key == who.BoxHash);

	/// <summary>The slot calls alone (grants, values, reads), without the inbox's.</summary>
	public int StatusCallsBy(InboxAddress who) => _calls.Count(c => c.Key == who.BoxHash && c.Status);

	public int SlotsFrom(InboxAddress writer)
	{
		lock (_lock)
		{
			return _slots.Count(s => s.Key.Writer == writer.BoxHash && s.Value.Expires > now());
		}
	}

	/// <summary>The longest the relay still keeps a value of <paramref name="writer"/>'s: a minute at most when all it holds is an "offline".</summary>
	public TimeSpan LongestFrom(InboxAddress writer)
	{
		lock (_lock)
		{
			var at = now();
			return _slots.Where(s => s.Key.Writer == writer.BoxHash && s.Value.Expires > at).Select(s => s.Value.Expires - at).DefaultIfEmpty(TimeSpan.Zero).Max();
		}
	}

	public int GrantsOf(InboxAddress box)
	{
		lock (_lock)
		{
			return _grants.Count(g => g.Box == box.BoxHash);
		}
	}

	/// <summary><paramref name="box"/>'s owner let <paramref name="writer"/> in.</summary>
	public bool Lets(InboxAddress box, InboxAddress writer)
	{
		lock (_lock)
		{
			return _grants.Contains((box.BoxHash, writer.BoxHash));
		}
	}

	public IInboxSocket SocketFor(InboxAddress me) => new Socket(this, me);

	/// <summary>Answers in the relay's place when it gives one: a relay that is out, busy, or has no such route.</summary>
	public Func<HttpRequestMessage, HttpResponseMessage?>? Hook { get; set; }

	/// <summary>Requests that get no answer at all: they wait until the caller gives up.</summary>
	public Func<HttpRequestMessage, bool>? Hangs { get; set; }

	/// <summary>Every request as it came, answered by <see cref="Hook"/> or not: who asked, what ("PUT slot"), and of which box.</summary>
	public ConcurrentQueue<(string Who, string What, string Box, string Path)> Seen { get; } = new();

	public int Count(string what, InboxAddress? by = null, InboxAddress? box = null) =>
		Seen.Count(s => s.What == what && (by is null || s.Who == by.BoxHash) && (box is null || s.Box == box.BoxHash));

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
	{
		var who = new InboxAddress("x", Base64Url.TryDecode(request.Headers.GetValues("X-Key").Single())!).BoxHash;
		var part = request.RequestUri!.AbsolutePath.Split('/');
		var body = request.Content is { } content ? await content.ReadAsStringAsync(ct) : "";
		_calls.Enqueue((who, part[1] != "box"));
		Seen.Enqueue((who, $"{request.Method.Method} {part[1]}", part.Length > 2 ? part[2] : "", request.RequestUri.AbsolutePath));
		if (Hangs?.Invoke(request) == true)
		{
			await Task.Delay(Timeout.Infinite, ct);
		}

		if (Hook?.Invoke(request) is { } instead)
		{
			return instead;
		}

		lock (_lock)
		{
			switch (request.Method.Method, part[1])
			{
				case ("PUT", "box"):
					var row = (++_next, part[2], body);
					_packs.Add(row);
					_lines.GetValueOrDefault(part[2])?.ForEach(l => l.Rows.Writer.TryWrite(new InboxPackRow(row.Item1, body)));
					return Json(new { id = row.Item1 });
				case ("DELETE", "box"):
					_packs.RemoveAll(p => p.Id == long.Parse(part[3]));
					break;
				case ("GET", "box"):
					return Json(new { packs = _packs.Where(p => p.To == part[2]).Select(p => new { id = p.Id, body = p.Body }).ToList() });
				case ("PUT", "grant") when part[2] == who && (_grants.Count(g => g.Box == who) < 16 || _grants.Contains((who, part[3]))):
					_grants.Add((who, part[3]));
					break;
				case ("DELETE", "grant") when part[2] == who:
					_grants.Remove((who, part[3]));
					Drop(k => k.Box == who && k.Writer == part[3]);
					break;
				case ("DELETE", "me") when part[2] == who:
					_grants.RemoveWhere(g => g.Box == who);
					Drop(k => k.Box == who);
					break;
				case ("DELETE", "slot"):
					Drop(k => k == (part[2], who, part[3]));
					break;
				case ("PUT", "slot") when _grants.Contains((part[2], who)):
					_slots[(part[2], who, part[3])] = (++_next, body, now().AddSeconds(int.Parse(part[4])));
					break;
				case ("GET", "slot") when part[2] == who:
					var since = long.Parse(request.RequestUri.Query.Split('=')[1]);
					return Json(new
					{
						now = now().ToUnixTimeMilliseconds(),
						more = false,
						slots = _slots.Where(s => s.Key.Box == who && s.Value.Id > since && s.Value.Expires > now()).OrderBy(s => s.Value.Id)
							.Select(s => new { id = s.Value.Id, body = s.Value.Body, updated = 0, expires = s.Value.Expires.ToUnixTimeMilliseconds() }).ToList(),
					});
				default:
					return new HttpResponseMessage(part[1] == "grant" ? HttpStatusCode.Conflict : HttpStatusCode.Forbidden);
			}
		}

		return Json(new { ok = true });
	}

	private void Drop(Func<(string Box, string Writer, string Tag), bool> which)
	{
		foreach (var key in _slots.Keys.Where(which).ToList())
		{
			_slots.Remove(key);
		}
	}

	private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

	private sealed class Socket(StatusRelay relay, InboxAddress me) : IInboxSocket
	{
		public Task<InboxCall<IInboxConnection>> OpenAsync(CancellationToken ct)
		{
			relay._calls.Enqueue((me.BoxHash, false));
			var line = new Line(relay, me.BoxHash);
			lock (relay._lock)
			{
				if (!relay._lines.TryGetValue(me.BoxHash, out var lines))
				{
					relay._lines[me.BoxHash] = lines = [];
				}

				lines.Add(line);
				foreach (var pack in relay._packs.Where(p => p.To == me.BoxHash))
				{
					line.Rows.Writer.TryWrite(new InboxPackRow(pack.Id, pack.Body));
				}
			}

			return Task.FromResult(InboxCall<IInboxConnection>.Ok(line));
		}
	}

	private sealed class Line(StatusRelay relay, string box) : IInboxConnection
	{
		public Channel<InboxPackRow> Rows { get; } = Channel.CreateUnbounded<InboxPackRow>();

		public async Task<InboxPackRow?> ReadAsync(CancellationToken ct) => await Rows.Reader.ReadAsync(ct);

		public Task ReadDoneAsync(long id, CancellationToken ct)
		{
			lock (relay._lock)
			{
				relay._packs.RemoveAll(p => p.Id == id);
			}

			return Task.CompletedTask;
		}

		public ValueTask DisposeAsync()
		{
			lock (relay._lock)
			{
				relay._lines[box].Remove(this);
			}

			return ValueTask.CompletedTask;
		}
	}
}
