using FluentFin.Core.SmartCollections;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Sync;

namespace FluentFin.Core.Tests;

/// <summary>The Friends page's cards: what a friend sees is asked once, what they watch and what they sent have a picture and a way on, and a watch party shows.</summary>
public sealed class FriendCardsTests : IDisposable
{
	private static readonly PackTitle Heat = new(PackTitle.Movie, "Heat", 1995, Tmdb: "949");
	private static readonly PackTitle Severance = new(PackTitle.Show, "Severance", 2022, Tmdb: "95396");
	private static readonly PackTitle Elsewhere = new(PackTitle.Movie, "Not here", 2001, Tmdb: "1");

	private readonly StatusWorld _w = new();
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-cards-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		_w.Dispose();
		TestFolder.Delete(_dir);
	}

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	/// <summary>A clock whose timers go off as it is moved.</summary>
	private sealed class SteppedClock : TimeProvider
	{
		private readonly List<Alarm> _alarms = [];
		private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

		public override DateTimeOffset GetUtcNow() => _now;

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			var alarm = new Alarm(this, () => callback(state), _now + dueTime);
			_alarms.Add(alarm);
			return alarm;
		}

		public void Step(TimeSpan by)
		{
			_now += by;
			foreach (var alarm in _alarms.Where(a => a.At <= _now).ToList())
			{
				_alarms.Remove(alarm);
				alarm.Ring();
			}
		}

		private sealed class Alarm(SteppedClock clock, Action ring, DateTimeOffset at) : ITimer
		{
			public DateTimeOffset At => at;

			public void Ring() => ring();

			public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

			public void Dispose() => clock._alarms.Remove(this);

			public ValueTask DisposeAsync()
			{
				Dispose();
				return default;
			}
		}
	}

	private static IndexEntry Entry(PackTitle title, string? name = null) => new()
	{
		Id = Guid.NewGuid(),
		Name = name ?? title.Name,
		Year = title.Year,
		Kind = title.Kind == PackTitle.Movie ? IndexKind.Movie : IndexKind.Series,
		Tmdb = title.Tmdb,
	};

	private static IndexSnapshot Library(params IndexEntry[] entries) => IndexSnapshot.Empty with { Entries = entries, ReadAt = DateTimeOffset.UtcNow };

	private static FriendsViewModel Page(StatusPc pc, FriendsAsked? asked = null, FriendTitles? titles = null, IWatchParty? party = null)
	{
		var page = new FriendsViewModel(pc.Social, inbox: pc.Inbox, presence: pc.Status, asked: asked, titles: titles, party: party);
		page.Load();
		return page;
	}

	// ---- what a friend sees

	[Fact]
	public async Task A_new_friends_card_asks_marks_nothing_and_shares_nothing_until_an_answer()
	{
		var (sam, alex) = await _w.Friends();
		var page = Page(sam);
		var card = page.Friends.Single();
		Assert.Equal((true, true, false, false, false, "Nothing is shared until you choose."), (card.CanShare, card.Asks, card.PicksNothing, card.PicksOnline, card.PicksWatching, card.SharingLine));
		Assert.Equal($"What does {card.Name} see?", card.ChoiceTitle);
		Assert.DoesNotContain("chosen", card.NothingName + card.OnlineName + card.WatchingName, StringComparison.Ordinal);
		await Task.Delay(300);
		Assert.Equal((0, false), (_w.Relay.SlotsFrom(sam.Me), sam.Status.SharesAnything));

		await page.SetShareCommand.ExecuteAsync(new FriendShare(alex.Me.Id, ShareLevel.Online));
		Assert.Equal((true, false, true), (card.CanShare, card.Asks, card.PicksOnline)); // the choices stay, with the one that holds marked
		Assert.Contains("Online status, chosen", card.OnlineName, StringComparison.Ordinal);
		await Until(() => alex.Status.Of(sam.Me).Presence.State == PresenceState.Online);
	}

	[Fact]
	public async Task Nothing_is_an_answer_too_and_is_kept_until_the_friend_is_removed_for_good()
	{
		var (sam, alex) = await _w.Friends();
		var file = Path.Combine(_dir, FriendsAsked.FileName);
		var page = Page(sam, new FriendsAsked(file));
		await page.SetShareCommand.ExecuteAsync(new FriendShare(alex.Me.Id, ShareLevel.Nothing));
		var card = page.Friends.Single();
		Assert.Equal((false, true, $"{card.Name} can't see your status."), (card.Asks, card.PicksNothing, card.SharingLine));
		Assert.Equal(0, _w.Relay.SlotsFrom(sam.Me));

		var later = Page(sam, new FriendsAsked(file)); // after a restart
		Assert.False(later.Friends.Single().Asks);

		await later.RemoveFriendCommand.ExecuteAsync(alex.Me.Id);
		await later.UndoDismissCommand.ExecuteAsync(null);
		Assert.False(later.Friends.Single().Asks); // back as it was
		await later.RemoveFriendCommand.ExecuteAsync(alex.Me.Id);
		later.Leave(); // the Undo goes
		Assert.False(new FriendsAsked(file).Has(alex.Me.Id)); // added again, they are asked about again
	}

	[Fact]
	public async Task A_choice_from_before_isnt_asked_again()
	{
		var (sam, alex) = await _w.Friends();
		Assert.Null(await sam.Status.ShareAsync(alex.Me, ShareLevel.Watching));
		var card = Page(sam).Friends.Single();
		Assert.Equal((false, true, ShareLevel.Watching), (card.Asks, card.PicksWatching, card.Share));
	}

	[Fact]
	public async Task The_page_has_one_accent_button_the_lead_friends_and_two_friends_are_heroes()
	{
		var (sam, alex) = await _w.Friends();
		var pat = _w.Make("Pat");
		await pat.Inbox.SetEnabledAsync(true);
		await _w.Befriend(sam, pat);
		foreach (var friend in new[] { alex, pat })
		{
			Assert.Null(await sam.Status.ShareAsync(friend.Me, ShareLevel.Online));
		}

		var page = Page(sam);
		await Until(() => page.Friends.Count == 2 && page.Friends.All(f => f.CanShare));
		Assert.Equal((true, false, false, true), (page.IsFew, page.AddIsAccent, page.ShowsWatchTogether, page.HasSide));
		Assert.All(page.Friends, f => Assert.True(f.IsHero));
		Assert.Equal([true, false], page.Friends.Select(f => f.IsLead)); // nobody is there yet: the first

		Assert.Null(await pat.Status.ShareAsync(sam.Me, ShareLevel.Online));
		await Until(() => page.Friends[1] is { Name: "Pat", IsOnline: true, IsLead: true });
		Assert.False(page.Friends[0].IsLead);
	}

	[Fact]
	public void With_nobody_added_the_accent_is_on_adding_and_with_friends_off_it_is_on_nothing()
	{
		var alone = _w.Make("Sam");
		var off = Page(alone);
		Assert.Equal((true, false, true, false), (off.InboxIsOff, off.AddIsAccent, off.ShowsWatchTogether, off.HasSide));
		var bare = new FriendsViewModel(new SocialStore(Path.Combine(_dir, "s.json"), b => b, b => b));
		bare.Load();
		Assert.Equal((true, true, false), (bare.AddIsAccent, bare.ShowsWatchTogether, bare.HasSide));
		Assert.False(bare.ShowsSuggestionsPart); // no empty part for someone with no friends
	}

	/// <summary>A notice leaves after a few seconds; one with an Undo later, with the Undo, and not while the keyboard or the pointer is on it.</summary>
	[Fact]
	public void A_notice_leaves_by_itself_and_an_undo_waits_while_it_is_used()
	{
		var time = new SteppedClock();
		var page = new FriendsViewModel(new SocialStore(Path.Combine(_dir, "s.json"), b => b, b => b), time: time);
		page.Load();
		page.Notice = "Name saved.";
		time.Step(TimeSpan.FromSeconds(4));
		Assert.True(page.HasNotice);
		time.Step(TimeSpan.FromSeconds(2));
		Assert.Equal((false, ""), (page.HasNotice, page.Notice));

		page.DismissCommand.Execute("a");
		time.Step(TimeSpan.FromSeconds(15));
		page.DismissCommand.Execute("b"); // the same words, and an Undo of its own
		time.Step(TimeSpan.FromSeconds(15));
		Assert.Equal((true, true), (page.HasNotice, page.HasUndo));
		page.HoldNotice(true);
		time.Step(TimeSpan.FromMinutes(5));
		Assert.Equal((true, true), (page.HasNotice, page.HasUndo));
		page.HoldNotice(false);
		time.Step(TimeSpan.FromSeconds(21));
		Assert.Equal((false, false), (page.HasNotice, page.HasUndo));
	}

	[Theory]
	[InlineData(1728, true, 639)] // a 1920 window with wide margins
	[InlineData(1208, true, 447)]
	[InlineData(1079, true, 0)]
	[InlineData(1728, false, 0)] // nothing to put there: the friends have the width
	public void The_second_column_comes_with_the_room_and_with_something_in_it(double room, bool hasSide, double side) => Assert.Equal(side, FriendsLayout.SideWidth(room, hasSide));

	[Fact]
	public void Posters_fill_their_width_and_a_suggestion_keeps_its_titles_together()
	{
		Assert.Equal((4, 147), FriendsLayout.Posters(639));
		Assert.Equal((1, 120), FriendsLayout.Posters(120));
		Assert.Equal([(0, 0, 1), (0, 1, 2), (1, 0, 3), (2, 0, 1)], FriendsLayout.Place([1, 2, 7, 1], 3));
	}

	// ---- titles

	[Fact]
	public async Task What_a_friend_watches_and_sent_is_found_in_this_library_and_missing_is_said_only_of_a_whole_one()
	{
		IndexSnapshot? library = null;
		var titles = new FriendTitles(() => Task.FromResult(library));
		FriendTitle[] shown = [new(Heat), new(Severance), new(Elsewhere)];
		await titles.FillAsync(shown);
		Assert.All(shown, t => Assert.Equal((false, false, true), (t.IsKnown, t.IsMissing, t.CanFind))); // no library read yet: nothing is said

		library = Library(Entry(Heat)) with { Reading = new IndexProgress(1, 3, null) };
		await titles.FillAsync(shown);
		Assert.Equal((true, true, false), (shown[0].CanPlay, shown[0].CanOpen, shown[0].CanFind));
		Assert.False(shown[1].IsMissing || shown[2].IsMissing); // the rest is still on its way

		library = Library(Entry(Heat), Entry(Severance));
		await titles.FillAsync(shown);
		Assert.Equal((false, true), (shown[1].CanPlay, shown[1].CanOpen)); // a show opens its page: the episode is picked there
		Assert.Equal((true, true, "Not here (2001), not in this library"), (shown[2].IsMissing, shown[2].CanFind, shown[2].ToString()));
	}

	[Fact]
	public async Task A_card_shows_the_title_and_its_picture_and_drops_both_when_they_stop()
	{
		var (sam, alex) = await _w.Friends();
		var here = Entry(Severance);
		var page = Page(sam, titles: new FriendTitles(() => Task.FromResult<IndexSnapshot?>(Library(here))));
		var card = page.Friends.Single();
		Assert.Null(await alex.Status.ShareAsync(sam.Me, ShareLevel.Watching));
		alex.Status.Playing("episode", false, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Severance, 2, 1)));
		await Until(() => card.Now?.Item is not null);
		Assert.Equal(("Watching", "Severance", "Season 2, episode 1", here.Id), (card.State, card.Now!.Name, card.Episode, card.Now.Item!.Id));
		Assert.Contains("Watching Severance (S2 E1)", card.FullName, StringComparison.Ordinal); // Narrator hears it whole
		var now = card.Now;
		alex.Status.Playing("episode", true, () => Task.FromResult<WatchedTitle?>(new WatchedTitle(Severance, 2, 1)));
		await Task.Delay(300);
		Assert.Same(now, card.Now); // paused: the picture isn't drawn anew

		alex.Status.Stopped();
		await Until(() => card.Now is null);
		Assert.Equal(("Online", ""), (card.State, card.Episode));
	}

	[Fact]
	public async Task A_suggestions_titles_are_cards_found_in_the_library()
	{
		var (sam, alex) = await _w.Friends();
		sam.Social.Deliver(alex.Me.Id, "Alex", SuggestionPack.Create([Heat, Elsewhere], "Tonight?", DateTimeOffset.UtcNow), DateTimeOffset.UtcNow);
		var page = Page(sam, titles: new FriendTitles(() => Task.FromResult<IndexSnapshot?>(Library(Entry(Heat)))));
		var cards = page.Suggestions.Single().Cards;
		await Until(() => cards.All(c => c.Title.IsKnown));
		Assert.Equal((true, true), (cards[0].Title.CanPlay, cards[1].Title.IsMissing));
	}

	[Fact]
	public async Task Finding_a_title_to_suggest_takes_every_word_the_nearest_first_and_only_what_can_be_sent()
	{
		var titles = new FriendTitles(() => Task.FromResult<IndexSnapshot?>(Library(
			Entry(new PackTitle(PackTitle.Movie, "The Heat", 2013, Tmdb: "136795")), Entry(Heat), Entry(new PackTitle(PackTitle.Movie, "Heat of the home video")), Entry(Severance))));
		Assert.Equal(["Heat", "The Heat"], (await titles.SearchAsync("heat", null)).Select(t => t.Name)); // the third has no id a friend's library could know
		Assert.Equal(["The Heat"], (await titles.SearchAsync(" HEAT  the ", null)).Select(t => t.Name));
		Assert.Empty(await titles.SearchAsync("  ", null));
		Assert.Empty(await new FriendTitles(() => throw new IOException()).SearchAsync("heat", null));
	}

	[Fact]
	public async Task The_title_picker_sends_only_what_is_picked_and_still_on_its_list()
	{
		var pick = new SuggestTitleViewModel("Alex", (text, _) => Task.FromResult<IReadOnlyList<PackTitle>>(text == "heat" ? [Heat] : [])) { Rest = TimeSpan.Zero };
		Assert.Equal(("Suggest a title to Alex", false, false), (pick.Heading, pick.CanSend, pick.HasStatus));
		pick.Text = "heat";
		await pick.Searching;
		Assert.False(pick.CanSend); // found is not picked
		pick.Picked = pick.Found.Single();
		Assert.True(pick.CanSend);
		pick.Text = "heat 2";
		await pick.Searching;
		Assert.Equal((false, "No film or show found with that name in this library."), (pick.CanSend, pick.Status));
		pick.Text = "";
		await pick.Searching;
		Assert.False(pick.HasStatus);
	}

	// ---- reached, and fresh

	[Fact]
	public async Task What_waits_is_counted_once_and_goes_when_the_page_was_left()
	{
		var (sam, alex) = await _w.Friends();
		var waiting = new FriendsWaiting(sam.Social, sam.Inbox);
		var said = 0;
		waiting.Changed += () => Interlocked.Increment(ref said);
		Assert.Equal(0, waiting.Count);
		sam.Social.Deliver(alex.Me.Id, "Alex", SuggestionPack.Create([Heat], null, DateTimeOffset.UtcNow), DateTimeOffset.UtcNow);
		Assert.Equal((1, 1), (waiting.Count, Volatile.Read(ref said)));

		var pat = _w.Make("Pat");
		await pat.Inbox.SetEnabledAsync(true);
		Assert.True((await pat.Inbox.AcceptAsync(pat.Inbox.Ask(sam.Link))).Added);
		await Until(() => waiting.Count == 2 && Volatile.Read(ref said) == 2); // and Pat, who asks

		var page = new FriendsViewModel(sam.Social, inbox: sam.Inbox, presence: sam.Status, waiting: waiting);
		page.Load();
		Assert.Equal(2, waiting.Count); // still new while they are looked at
		page.Leave();
		Assert.Equal(1, waiting.Count); // the question waits until it is answered
		Assert.Equal(3, Volatile.Read(ref said));
	}

	/// <summary>The app's own pace asks once in 30 seconds to 15 minutes: the page doesn't wait for that.</summary>
	[Fact]
	public async Task Opening_the_page_asks_for_friends_status_now()
	{
		var (sam, alex) = await _w.Friends(samAtRealPace: true);
		await Until(() => _w.Relay.Count("GET slot", sam.Me) > 0);
		await Task.Delay(500); // at rest
		var before = _w.Relay.Count("GET slot", sam.Me);
		await Task.Delay(500);
		Assert.Equal(before, _w.Relay.Count("GET slot", sam.Me));
		var page = Page(sam);
		await Until(() => _w.Relay.Count("GET slot", sam.Me) > before);
		page.Leave();
		_ = alex;
	}

	// ---- a watch party

	private sealed class Party : IWatchParty
	{
		public PartyView Now { get; private set; } = PartyView.None;

		public event Action? Changed;

		public void Be(PartyView now)
		{
			Now = now;
			Changed?.Invoke();
		}

		public Task ActAsync() => Task.CompletedTask;

		public void Leave() => Be(PartyView.None);
	}

	[Fact]
	public async Task While_a_party_is_on_its_friend_says_so_and_no_card_offers_another()
	{
		var (sam, alex) = await _w.Friends();
		var pat = _w.Make("Pat");
		await pat.Inbox.SetEnabledAsync(true);
		await _w.Befriend(sam, pat);
		var party = new Party();
		var page = Page(sam, party: party);
		await Until(() => page.Friends.Count == 2);
		Assert.All(page.Friends, f => Assert.Equal((true, false), (f.CanWatch, f.InParty)));
		Assert.Null(await sam.Status.Adds(pat.Me, new PackTitle(PackTitle.Movie, "Heat", 1995, Tmdb: "949")));
		await Until(() => page.Lists.Count == 1 && page.Lists.Single().Shown.Count == 1);
		Assert.True(page.Lists.Single().Shown.Single().CanWatch);

		party.Be(new PartyView(PartyStage.WaitingForTitle, "Pat", "Waiting for Pat to start something.", "", "", true));
		var pats = page.Friends.Single(f => f.Name == "Pat");
		Assert.Equal("Waiting for Pat to start something.", pats.Party);
		Assert.Contains("Waiting for Pat to start something", pats.FullName, StringComparison.Ordinal);
		Assert.False(page.Friends.Single(f => f.Name != "Pat").InParty);
		Assert.False(page.CanWatch || page.Friends.Any(f => f.CanWatch));
		Assert.False(page.Lists.Single().Shown.Single().CanWatch); // nor a poster of a list: it opened the party's screen and dropped its film
		Assert.Equal((true, "Watch party"), (page.ShowsWatchTogether, page.WatchTogetherWords)); // the way back to the party's screen

		party.Be(party.Now with { Stage = PartyStage.Ended });
		Assert.True(page.CanWatch && page.Friends.All(f => f.CanWatch && !f.InParty) && page.Lists.Single().Shown.Single().CanWatch);
		Assert.Equal((false, "Watch together (Beta)"), (page.ShowsWatchTogether, page.WatchTogetherWords));

		page.Leave();
		party.Be(party.Now with { Stage = PartyStage.Watching });
		Assert.True(page.CanWatch); // a page that was left listens to nothing
		_ = alex;
	}

	[Theory]
	[InlineData(1048, 1, 1)]
	[InlineData(1048, 2, 1)] // one or two: each has the whole width
	[InlineData(1048, 3, 2)]
	[InlineData(1048, 40, 2)]
	[InlineData(600, 3, 1)] // a narrow window
	[InlineData(0, 3, 1)]
	public void More_than_two_friends_stand_in_columns(double room, int cards, int columns) => Assert.Equal(columns, CardGrid.Columns(room, cards, 440, 12, 2));

	/// <summary>The three choices on a card: beside each other, or one under the other. Two and one left a hole on every card of the grid.</summary>
	[Theory]
	[InlineData(1078, 3)]
	[InlineData(512, 3)] // a card in two columns
	[InlineData(400, 1)]
	public void The_choices_are_in_one_row_or_each_on_its_own(double room, int columns) => Assert.Equal(columns, CardGrid.Columns(room, 3, 160, 8, 1, inOneRow: true));
}
