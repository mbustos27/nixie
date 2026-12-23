using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend inbox): the inbox as the app runs it: off until turned on, held by sleep, and two PCs from a link to a suggestion, over a stand-in relay.</summary>
public sealed class FriendInboxAppTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "nixie-inboxapp-" + Guid.NewGuid().ToString("N"));
	private readonly StandInRelay _relay = new();
	private readonly List<Pc> _pcs = [];

	public void Dispose()
	{
		foreach (var pc in _pcs)
		{
			pc.Inbox.DisposeAsync().AsTask().GetAwaiter().GetResult();
		}

		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private sealed record Pc(FriendInbox Inbox, SocialStore Social, Memory Settings, string Folder, ConcurrentQueue<string> Said)
	{
		public string Link => FriendLink.ToNixieLink(Inbox.Book!.Me.Me);
	}

	private bool _socketFails;

	private Pc Make(string name, string? folder = null, Memory? settings = null)
	{
		folder ??= Path.Combine(_dir, name);
		settings ??= new Memory();
		var social = new SocialStore(Path.Combine(folder, "social.json"), b => b, b => b);
		social.Identity(name).Dispose();
		var said = new ConcurrentQueue<string>();
		var inbox = new FriendInbox(settings, social, new FileInboxStore(Path.Combine(folder, FileInboxStore.FileName), Flip, Flip), FriendInbox.ClaimFile(folder))
		{
			NewHttp = () => new HttpClient(_relay, false),
			NewSocket = (_, me) => _socketFails ? throw new InvalidOperationException("no socket") : _relay.SocketFor(me.Me),
			ClaimAgainEvery = TimeSpan.FromMilliseconds(50),
		};
		inbox.Said += (text, _) => said.Enqueue(text);
		var pc = new Pc(inbox, social, settings, folder, said);
		_pcs.Add(pc);
		return pc;
	}

	private static byte[] Flip(byte[] b) => [.. b.Select(x => (byte)(x ^ 0x5a))];

	private static SuggestionPack Heat() => SuggestionPack.Create([new PackTitle(PackTitle.Movie, "Heat", 1995, Tmdb: "949")], "This one", DateTimeOffset.UtcNow);

	private static Task Until(Func<bool> what) => FriendInboxLiveTests.Until(what);

	private async Task<(Pc Sam, Pc Bob)> Friends()
	{
		var (sam, bob) = (Make("Sam"), Make("Bob"));
		await sam.Inbox.SetEnabledAsync(true);
		var question = bob.Inbox.Ask(sam.Link);
		Assert.Equal(("Add Sam?", true), (question.Text, bob.Inbox.NeedsTurningOn(question)));
		var (added, text) = await bob.Inbox.AcceptAsync(question);
		Assert.True(added, text);
		await Until(() => !sam.Said.IsEmpty); // said a moment after the list has them
		Assert.Contains("Bob wants to add you as a friend. Open Friends to answer.", sam.Said);
		Assert.Equal("You and Bob are friends now.", (await sam.Inbox.AcceptAsync(sam.Inbox.Book!.Asking().Single())).Text);
		await Until(() => bob.Inbox.Recipients().Count == 1);
		return (sam, bob);
	}

	/// <summary>1.21.1: the eleventh request was dropped and nothing said so; each of the ten had a notice of its own, over a film too.</summary>
	[Fact]
	public async Task Ten_who_ask_at_once_are_one_line_and_the_page_says_one_was_missed()
	{
		var sam = Make("Sam");
		await sam.Inbox.SetEnabledAsync(true);
		var page = new FriendsViewModel(sam.Social, inbox: sam.Inbox);
		void Asks(int i) => sam.Inbox.Book!.Received(InboxIdentity.Create("P" + i).Me, new FriendHello("P" + i, true), DateTimeOffset.UtcNow);
		for (var i = 0; i < FriendRequests.MaxAsking; i++)
		{
			Asks(i);
		}

		page.Load();
		Assert.Equal((true, false), (page.ShowsAsking, page.AskMissed));
		Asks(99);
		page.Load();
		Assert.Equal((FriendRequests.MaxAsking, true, true), (page.Asking.Count, page.AskMissed, page.ShowsAsking));
		Assert.Contains("open their link", page.AskMissedText, StringComparison.Ordinal);

		await Until(() => !sam.Said.IsEmpty);
		await Task.Delay(300);
		Assert.Equal("P0 and 9 others want to add you as a friend. Open Friends to answer.", Assert.Single(sam.Said));
	}

	/// <summary>1.21.1: a request during a film was thrown away and never said again.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task A_request_during_a_film_is_said_once_after_it_or_at_the_next_start(bool closed)
	{
		const string Line = "Bob wants to add you as a friend. Open Friends to answer.";
		var sam = Make("Sam");
		await sam.Inbox.SetEnabledAsync(true);
		var film = true;
		sam.Inbox.CanSay = () => !film;
		sam.Inbox.Book!.Received(InboxIdentity.Create("Bob").Me, new FriendHello("Bob", true), DateTimeOffset.UtcNow);
		await Task.Delay(1500);
		Assert.Empty(sam.Said);

		if (closed)
		{
			await sam.Inbox.DisposeAsync(); // Nixie closed with the film still on
			sam = Make("Sam", sam.Folder, sam.Settings);
			await sam.Inbox.StartAsync();
		}
		else
		{
			film = false;
			sam.Inbox.SayWhoAsks();
			sam.Inbox.SayWhoAsks();
		}

		await Until(() => !sam.Said.IsEmpty);
		sam.Inbox.SayWhoAsks();
		await Task.Delay(1500);
		Assert.Equal(Line, Assert.Single(sam.Said));

		await sam.Inbox.DisposeAsync();
		var next = Make("Sam", sam.Folder, sam.Settings);
		await next.Inbox.StartAsync();
		await Task.Delay(1500);
		Assert.Empty(next.Said); // said is said
	}

	[Fact]
	public async Task Off_which_is_the_default_nothing_is_contacted_and_no_key_is_made()
	{
		var sam = Make("Sam");
		Assert.False(sam.Inbox.Enabled);
		await sam.Inbox.StartAsync();
		await sam.Inbox.Hold(FriendInbox.Sleep, true);
		await sam.Inbox.Hold(FriendInbox.Sleep, false);
		_ = sam.Inbox.Ask("https://nixie-app.pages.dev/f#NXI1-nonsense");
		Assert.Equal((0, null, "Off."), (_relay.Calls, sam.Inbox.Book, sam.Inbox.StatusText));
		Assert.False(File.Exists(Path.Combine(sam.Folder, FileInboxStore.FileName)));
	}

	[Fact]
	public async Task From_a_link_to_a_suggestion_in_the_others_inbox()
	{
		var (sam, bob) = await Friends();
		await Until(() => bob.Inbox.State == InboxLiveState.Live);
		Assert.Equal("Sending it to Sam.", bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat()));
		await Until(() => sam.Social.Inbox().Count == 1);
		var item = sam.Social.Inbox().Single();
		Assert.Equal(("Bob", "Heat", "This one"), (item.FromName, item.Pack.Titles.Single().Name, item.Pack.Note));
		await Until(() => sam.Said.Contains("Bob suggests Heat."));

		var page = new FriendsViewModel(sam.Social, inbox: sam.Inbox);
		page.Load();
		Assert.Equal("From Bob", page.Suggestions.Single().Heading);
		Assert.Equal(("Bob", "In your friend inbox"), (page.Friends.Single().Name, page.Friends.Single().Note));

		// the same again, put away: a friend can't push it back
		sam.Social.Dismiss(item.PackId);
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat());
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat() with { Titles = [new PackTitle(PackTitle.Movie, "Ronin", 1998, Tmdb: "8195")] });
		await Until(() => sam.Social.Inbox().Count == 1);
		Assert.Equal("Ronin", sam.Social.Inbox().Single().Pack.Titles.Single().Name);
		page.Leave();
	}

	[Fact]
	public async Task Sleep_closes_the_connection_waking_reads_what_came_and_what_waited_goes_out()
	{
		var (sam, bob) = await Friends();
		await Until(() => sam.Inbox.State == InboxLiveState.Live);
		await sam.Inbox.Hold(FriendInbox.Sleep, true);
		Assert.Equal((InboxLiveState.Stopped, 0), (sam.Inbox.State, _relay.Open(sam.Inbox.Book!.Me.Me)));
		Assert.Contains("once it is connected", sam.Inbox.Suggest(sam.Inbox.Recipients().Single(), Heat()));
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat());
		await Until(() => _relay.Waiting(sam.Inbox.Book!.Me.Me) == 1);
		Assert.Empty(sam.Social.Inbox());

		await sam.Inbox.Hold(FriendInbox.Offline, true);
		await sam.Inbox.Hold(FriendInbox.Sleep, false);
		Assert.Equal(InboxLiveState.Stopped, sam.Inbox.State); // awake, and still offline
		Assert.StartsWith("This PC is offline.", sam.Inbox.StatusText);
		await sam.Inbox.Hold(FriendInbox.Offline, false);
		await Until(() => sam.Social.Inbox().Count == 1 && bob.Social.Inbox().Count == 1);
	}

	[Fact]
	public async Task Turned_off_it_stops_and_turned_on_again_it_has_the_same_link_and_friends()
	{
		var (sam, bob) = await Friends();
		var link = sam.Link;
		await sam.Inbox.SetEnabledAsync(false);
		Assert.Null(sam.Inbox.Book);
		var calls = _relay.CallsBy(link);
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat());
		await Until(() => bob.Inbox.State == InboxLiveState.Live && _relay.Packs > 0);
		Assert.Equal((calls, 0), (_relay.CallsBy(link), sam.Social.Inbox().Count));
		await sam.Inbox.SetEnabledAsync(true);
		Assert.Equal((link, "Bob"), (sam.Link, sam.Inbox.Recipients().Single().Name));
		await Until(() => sam.Social.Inbox().Count == 1);
	}

	[Fact]
	public async Task A_pack_read_before_a_restart_does_not_come_again()
	{
		var (sam, bob) = await Friends();
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat());
		await Until(() => sam.Social.Inbox().Count == 1);
		var replayed = _relay.Taken.Last(t => t.To == sam.Inbox.Book!.Me.Me.BoxHash).Body;
		var me = sam.Inbox.Book!.Me.Me;
		await sam.Inbox.DisposeAsync();
		sam.Social.RemoveFriend(bob.Inbox.Book!.Me.Me.Id); // the store itself would know it otherwise

		var again = Make("Sam", sam.Folder, sam.Settings);
		await again.Inbox.StartAsync();
		_relay.Put(me.BoxHash, replayed);
		await Until(() => _relay.Waiting(me) == 0);
		Assert.Empty(again.Social.Inbox());
	}

	[Fact]
	public async Task A_suggestion_that_cannot_be_saved_stays_on_the_relay()
	{
		var (sam, bob) = await Friends();
		var file = Path.Combine(sam.Folder, "social.json");
		File.Delete(file);
		Directory.CreateDirectory(file); // no write gets there
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat());
		await Until(() => _relay.Packs > 0 && _relay.Waiting(sam.Inbox.Book!.Me.Me) == 1);
		await Task.Delay(100);
		Assert.Equal((1, 0), (_relay.Waiting(sam.Inbox.Book!.Me.Me), sam.Social.Inbox().Count));
		Directory.Delete(file);
		await sam.Inbox.Hold(FriendInbox.Sleep, true);
		await sam.Inbox.Hold(FriendInbox.Sleep, false);
		await Until(() => sam.Social.Inbox().Count == 1 && _relay.Waiting(sam.Inbox.Book!.Me.Me) == 0);
	}

	[Fact]
	public async Task One_window_of_a_data_folder_runs_it()
	{
		var first = Make("Sam");
		var second = Make("Sam", first.Folder, first.Settings);
		await first.Inbox.SetEnabledAsync(true);
		await second.Inbox.StartAsync();
		Assert.Equal((null, FriendInbox.OtherWindowText), (second.Inbox.Book, second.Inbox.StatusText));
		var changes = 0;
		second.Inbox.Changed += () => Interlocked.Increment(ref changes);
		await Task.Delay(300);
		Assert.Equal(0, changes); // looking again is no news
		await first.Inbox.DisposeAsync();
		await Until(() => second.Inbox.Book is not null); // by itself: nobody starts it a second time
		Assert.NotNull(second.Inbox.Book);
		Assert.True(changes > 0);
	}

	[Fact]
	public async Task A_start_that_fails_says_so_and_lets_go_of_the_folder()
	{
		_socketFails = true;
		var sam = Make("Sam");
		await sam.Inbox.SetEnabledAsync(true);
		Assert.Equal((FriendInbox.NotStartedText, null), (sam.Inbox.StatusText, sam.Inbox.Book));
		var other = Make("Sam", sam.Folder, sam.Settings);
		_socketFails = false;
		await other.Inbox.StartAsync();
		Assert.NotNull(other.Inbox.Book);
	}

	[Fact]
	public async Task What_a_removed_friend_sent_before_is_a_strangers()
	{
		var (sam, bob) = await Friends();
		using var session = new WatchTogetherSession();
		using var screen = new WatchTogetherViewModel(session, sam.Social, sam.Inbox);
		using var host = bob.Social.Identity("Bob");
		var code = WatchInvite.Create("127.0.0.1", 47820, "Bob", DateTimeOffset.UtcNow).Signed(host).ToCode();
		bob.Inbox.SendWatch(bob.Inbox.Recipients().Single(), code);
		await Until(() => screen.JoinText == code);
		var page = new FriendsViewModel(sam.Social, inbox: sam.Inbox);
		page.Load();
		await page.RemoveFriendCommand.ExecuteAsync(page.Friends.Single().Id);

		Assert.Null(sam.Inbox.WaitingInvite);
		Assert.Equal("", screen.FromInbox);
		await screen.JoinCommand.ExecuteAsync(null); // still in the open screen's box
		Assert.True(screen.HasJoinQuestion);
		using var later = new WatchTogetherViewModel(session, sam.Social, sam.Inbox);
		Assert.Equal("", later.JoinText);
		page.Leave();
	}

	[Fact]
	public async Task A_suggestion_the_relay_turns_down_is_said()
	{
		var (sam, bob) = await Friends();
		await Until(() => bob.Inbox.State == InboxLiveState.Live);
		_relay.TurnsDown = true;
		bob.Inbox.Suggest(bob.Inbox.Recipients().Single(), Heat());
		await Until(() => bob.Said.Contains("Nixie couldn't send that to Sam."));
		Assert.Contains("Nixie couldn't send that to Sam.", bob.Said);
		Assert.Empty(sam.Social.Inbox());
	}

	/// <summary>1.21.1: an answer to an earlier invite stayed in the box, and the right one never got in.</summary>
	[Fact]
	public async Task An_answer_that_is_no_good_makes_room_for_the_right_one()
	{
		var (sam, bob) = await Friends();
		using var session = new WatchTogetherSession(timer: false) { Punch = LoopbackPunch() };
		using var screen = new WatchTogetherViewModel(session, sam.Social, sam.Inbox);
		void Send() => bob.Inbox.SendWatch(bob.Inbox.Recipients().Single(), Answer());
		string Answer() => Social.Punch.PunchAnswer.Create(["127.0.0.1:50001"], "Bob").ToCode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
		Send();
		await Until(() => sam.Inbox.WaitingAnswer is not null);
		await screen.CreateDirectInviteCommand.ExecuteAsync(null);
		Assert.Equal((true, ""), (screen.AwaitingAnswer, screen.AnswerText)); // that one was for an earlier invite

		Send();
		await Until(() => screen.AnswerText.Length > 0);
		var first = screen.AnswerText;
		Send();
		await Until(() => screen.AnswerText != first);
		Assert.NotEqual(first, screen.AnswerText); // the newer one takes its place

		screen.TakeAnswerCommand.Execute(null);
		Assert.Equal((Social.Punch.PunchText.NotYourAnswer, "", null), (screen.Notice, screen.AnswerText, sam.Inbox.WaitingAnswer));
		screen.AnswerText = "typed";
		Send();
		await Until(() => sam.Inbox.WaitingAnswer is not null);
		Assert.Equal("typed", screen.AnswerText); // the user's own stays
		screen.TakeAnswerCommand.Execute(null);
		Assert.Equal(sam.Inbox.WaitingAnswer!.WatchCode, screen.AnswerText); // it was no good: the one that waited is next, not lost
		screen.LeaveCommand.Execute(null);
		Assert.Equal(("", null), (screen.AnswerText, sam.Inbox.WaitingAnswer));
	}

	/// <summary>1.21.1: a later answer from another friend pushed the right one out.</summary>
	[Fact]
	public async Task Each_friends_newest_answer_waits_its_turn()
	{
		var (sam, bob) = await Friends();
		var casey = Make("Casey");
		await casey.Inbox.AcceptAsync(casey.Inbox.Ask(sam.Link));
		await Until(() => sam.Inbox.Book!.Asking().Count == 1);
		await sam.Inbox.AcceptAsync(sam.Inbox.Book!.Asking().Single());
		await Until(() => casey.Inbox.Recipients().Count == 1);
		using var session = new WatchTogetherSession(timer: false) { Punch = LoopbackPunch() };
		using var screen = new WatchTogetherViewModel(session, sam.Social, sam.Inbox);
		await screen.CreateDirectInviteCommand.ExecuteAsync(null);
		async Task<string> Send(Pc from, byte[] secret)
		{
			var code = Social.Punch.PunchAnswer.Create(["203.0.113.20:50001"], from.Inbox.Book!.Me.Me.Name).ToCode(secret);
			var said = sam.Said.Count;
			from.Inbox.SendWatch(from.Inbox.Recipients().Single(), code);
			await Until(() => sam.Said.Count > said);
			await Task.Delay(50); // the screen hears of it right after
			return code;
		}

		await Send(bob, new byte[16]);
		var wrong = await Send(bob, new byte[16]);
		var right = await Send(casey, WatchInvite.TryParse(screen.InviteCode)!.Secret);
		Assert.Equal((wrong, "Bob sent this answer. Press Connect."), (screen.AnswerText, screen.FromInbox));
		screen.TakeAnswerCommand.Execute(null);
		Assert.Equal((Social.Punch.PunchText.NotYourAnswer, right, "Casey sent this answer. Press Connect."), (screen.Notice, screen.AnswerText, screen.FromInbox));
		screen.TakeAnswerCommand.Execute(null);
		Assert.Equal(("", ""), (screen.Notice, screen.AnswerText));
	}

	private static Social.Punch.PunchService LoopbackPunch()
	{
		var net = new Punch.FakeInternet();
		net.Stun("198.51.100.1");
		return new(() => true, () => "198.51.100.1:3478")
		{
			PortFactory = net.Nat("203.0.113.10", Punch.NatMode.PortRestricted).Open,
			LocalOverride = port => [new IPEndPoint(IPAddress.Parse("192.168.1.10"), port)],
			StunWithin = TimeSpan.FromSeconds(2),
		};
	}

	/// <summary>1.21.1: the lists were emptied and filled at each change, and the keyboard lost its place.</summary>
	[Fact]
	public async Task The_friends_pages_rows_stay_when_something_changes()
	{
		var (sam, bob) = await Friends();
		var page = new FriendsViewModel(sam.Social, inbox: sam.Inbox);
		page.Load();
		var row = page.Friends.Single();
		var moves = new ConcurrentQueue<System.Collections.Specialized.NotifyCollectionChangedAction>();
		page.Friends.CollectionChanged += (_, e) => moves.Enqueue(e.Action);
		var casey = Make("Casey");
		await casey.Inbox.AcceptAsync(casey.Inbox.Ask(sam.Link));
		await Until(() => page.Asking.Count == 1);
		var asking = page.Asking.Single();
		await sam.Inbox.AcceptAsync(sam.Inbox.Ask(FriendLink.ToNixieLink(InboxIdentity.Create("Pat").Me)));
		await Until(() => page.Friends.Count == 2);
		Assert.Same(row, page.Friends[0]);
		Assert.Same(asking, page.Asking.Single());
		Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Add], moves);

		// The rows are moved by hand from here on. The request to Pat may still be going out; when it has, the inbox says so and the page
		// would read its rows again on another thread, putting them back in order under this test (it failed about every second run).
		await Until(() => sam.Inbox.Book!.Due().Count == 0);
		page.Leave(); // the page no longer follows the inbox
		await Task.Delay(100); // a reload that had begun is done
		var pat = page.Friends[1];
		var told = new List<string?>();
		pat.PropertyChanged += (_, e) => told.Add(e.PropertyName);
		RowsInPlace.Update(page.Friends, [new FriendRow(pat.Id, pat.Name, "In your friend inbox"), new FriendRow(row.Id, row.Name, row.Note)], r => r.Id, (old, now) => { old.Note = now.Note; return true; });
		Assert.Equal((pat, row, "In your friend inbox"), (page.Friends[0], page.Friends[1], pat.Note));
		Assert.Contains(nameof(FriendRow.Note), told);
		page.Leave();
	}

	[Fact]
	public async Task Removing_and_turning_down_write_off_the_calling_thread_and_the_page_is_read_meanwhile()
	{
		var (sam, _) = await Friends();
		var slow = new SlowStore();
		await using var inbox = new FriendInbox(new Memory(), sam.Social, slow, () => new MemoryStream()) { NewHttp = () => new HttpClient(_relay, false), NewSocket = (_, me) => _relay.SocketFor(me.Me) };
		await inbox.SetEnabledAsync(true);
		await inbox.AcceptAsync(inbox.Ask(FriendLink.ToNixieLink(InboxIdentity.Create("Pat").Me)));
		var page = new FriendsViewModel(sam.Social, inbox: inbox);
		page.Load();
		slow.Gate.Reset();
		var removing = page.RemoveFriendCommand.ExecuteAsync(page.Friends.Single(f => f.Name == "Pat").Id); // comes back at once
		Assert.False(removing.IsCompleted);
		Assert.Single(inbox.Book!.Friends()); // not held up by the write
		slow.Gate.Set();
		await removing;
		Assert.Empty(inbox.Book.Friends());
		page.Leave();
	}

	private sealed class SlowStore : IInboxStore
	{
		private readonly MemoryInboxStore _inner = new();
		public ManualResetEventSlim Gate { get; } = new(true);
		public InboxLoad Load() => _inner.Load();
		public bool SetAside() => _inner.SetAside();
		public bool Save(InboxSaved saved) => Gate.Wait(TimeSpan.FromSeconds(5)) && _inner.Save(saved);
	}

	[Theory]
	[InlineData("http://relay.example")]
	[InlineData("not an address")]
	public async Task A_relay_without_https_is_refused_in_words(string relay)
	{
		var sam = Make("Sam");
		sam.Settings.SaveSetting(SettingKeys.FriendInboxRelay, relay);
		await sam.Inbox.SetEnabledAsync(true);
		Assert.Equal((FriendInbox.BadRelayText, 0), (sam.Inbox.StatusText, _relay.Calls));
	}

	[Fact]
	public async Task A_yes_to_the_own_link_adds_nobody_although_the_inbox_was_off_when_it_was_asked()
	{
		var sam = Make("Sam");
		await sam.Inbox.SetEnabledAsync(true);
		var own = sam.Link;
		await sam.Inbox.SetEnabledAsync(false);
		var question = sam.Inbox.Ask(own);
		Assert.Equal(AddKind.Ask, question.Kind);
		Assert.Equal((false, "That's your own link. Send it to a friend."), await sam.Inbox.AcceptAsync(question));
		Assert.Empty(sam.Inbox.Book!.Friends());
	}

	[Fact]
	public async Task The_question_shows_the_key_and_what_the_relay_sees_until_the_inbox_is_on()
	{
		var (sam, bob) = (Make("Sam"), Make("Bob"));
		await sam.Inbox.SetEnabledAsync(true);
		var vm = new AddFriendViewModel(bob.Inbox) { Question = bob.Inbox.Ask(sam.Link) };
		Assert.Equal(("Add Sam?", sam.Inbox.Book!.Me.Me.Fingerprint, true, "Turn on and add"), (vm.Title, vm.Fingerprint, vm.TurnsOn, vm.AddText));
		Assert.False(bob.Inbox.Enabled); // looking changes nothing
		Assert.True(await vm.AddAsync());
		Assert.Equal((true, "Add"), (bob.Inbox.Enabled, new AddFriendViewModel(bob.Inbox) { Question = vm.Question }.AddText));
		Assert.Equal("", new AddFriendViewModel(bob.Inbox) { Question = bob.Inbox.Ask("hello") }.AddText);
	}

	[Fact]
	public async Task The_friends_page_gives_the_link_asks_for_a_pasted_one_and_answers_who_asks()
	{
		var (sam, bob) = (Make("Sam"), Make("Bob"));
		await sam.Inbox.SetEnabledAsync(true);
		var page = new FriendsViewModel(sam.Social, inbox: sam.Inbox);
		page.Load();
		Assert.StartsWith("https://nixie-app.pages.dev/f#NXI1-", page.MyLink);
		Assert.Equal($"Your key: {sam.Inbox.Book!.Me.Me.Fingerprint}", page.MyKey);
		page.SaveNameCommand.Execute("Samantha");
		Assert.Equal("Samantha", FriendLink.TryParse(page.MyLink)!.Name);

		var theirs = new FriendsViewModel(bob.Social, inbox: bob.Inbox);
		theirs.Load();
		Assert.Equal((true, false), (theirs.InboxIsOff, theirs.HasLink));
		var before = AddFriendViewModel.ShowScreen;
		try
		{
			AddQuestion? shown = null;
			AddFriendViewModel.ShowScreen = async q =>
			{
				shown = q;
				return (await bob.Inbox.AcceptAsync(q)).Text;
			};
			await theirs.PasteCommand.ExecuteAsync(page.MyLink);
			Assert.Equal("Add Samantha?", shown!.Text);
			Assert.Equal(("Samantha", "Hasn't added you yet"), (theirs.Friends.Single().Name, theirs.Friends.Single().Note));
			await Until(() => page.Asking.Count == 1);
			await page.DeclineCommand.ExecuteAsync(page.Asking.Single().Question);
			Assert.False(page.HasAsking);
			Assert.Empty(sam.Inbox.Book.Friends());
		}
		finally
		{
			AddFriendViewModel.ShowScreen = before;
			page.Leave();
			theirs.Leave();
		}
	}

	[Fact]
	public async Task A_friends_watch_invite_is_filled_in_and_never_joined_by_itself()
	{
		var (sam, bob) = await Friends();
		using var session = new WatchTogetherSession();
		using var screen = new WatchTogetherViewModel(session, sam.Social, sam.Inbox);
		using var host = bob.Social.Identity("Bob");
		var code = WatchInvite.Create("127.0.0.1", 47820, "Bob", DateTimeOffset.UtcNow).Signed(host).ToCode();
		bob.Inbox.SendWatch(bob.Inbox.Recipients().Single(), code);
		await Until(() => screen.JoinText == code);
		Assert.Equal("Bob sent this invite. Press Join to watch with them.", screen.FromInbox);
		Assert.False(session.IsActive); // nothing is joined by itself

		// another code in the box is a stranger's, as ever
		using var other = SocialIdentity.Create("Bob");
		screen.JoinText = WatchInvite.Create("127.0.0.1", 47821, "Bob", DateTimeOffset.UtcNow).Signed(other).ToCode();
		await screen.JoinCommand.ExecuteAsync(null);
		Assert.True(screen.HasJoinQuestion);
		screen.CancelJoinCommand.Execute(null);

		// the friend's own: their key sealed it, so Join is all it takes (nobody listens there)
		screen.JoinText = code;
		await screen.JoinCommand.ExecuteAsync(null);
		Assert.Equal((false, true, false), (screen.HasJoinQuestion, screen.HasNotice, session.IsActive));
		Assert.Null(sam.Inbox.WaitingInvite);
	}

	// ---- the file

	[Fact]
	public void The_file_keeps_everything_but_never_the_key_in_the_clear()
	{
		var path = Path.Combine(_dir, "s", FileInboxStore.FileName);
		var store = new FileInboxStore(path, Flip, Flip);
		Assert.Equal(new InboxLoad(null), store.Load());
		var bob = InboxIdentity.Create("Bob");
		var at = new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);
		var saved = new InboxSaved(InboxIdentity.Create("Sam").ExportSeed(), "Sam", new Dictionary<string, DateTimeOffset> { ["a"] = at },
			[new InboxContact("Bob", bob.Me.PublicKey, InboxLink.Mutual, true, true, at)]);
		Assert.True(store.Save(saved));
		var back = store.Load().Saved!;
		Assert.Equal((Convert.ToHexString(saved.Seed), "Sam", at), (Convert.ToHexString(back.Seed), back.Name, back.Seen["a"]));
		var contact = back.Contacts.Single();
		Assert.Equal((bob.Me.Id, InboxLink.Mutual, true, true, at), (contact.Address.Id, contact.Link, contact.HelloDue, contact.AskBack, contact.LastHello));
		var text = File.ReadAllText(path);
		Assert.DoesNotContain(Base64Url.Encode(saved.Seed), text);
		Assert.DoesNotContain(Convert.ToBase64String(saved.Seed), text);
	}

	[Theory]
	[InlineData("{")]
	[InlineData("null")]
	[InlineData("{\"Seed\":\"AAAA\",\"Name\":\"Sam\"}")]
	public async Task A_file_that_cannot_be_read_turns_it_off_in_words_and_is_left_as_it_is(string content)
	{
		var sam = Make("Sam");
		var path = Path.Combine(sam.Folder, FileInboxStore.FileName);
		File.WriteAllText(path, content);
		await sam.Inbox.SetEnabledAsync(true);
		Assert.Equal((FriendRequests.UnreadableText, content), (sam.Inbox.StatusText, File.ReadAllText(path)));
	}

	[Fact]
	public async Task A_damaged_file_gives_way_to_the_last_good_one_and_is_kept()
	{
		var (sam, bob) = await Friends();
		var link = sam.Link;
		await sam.Inbox.DisposeAsync();
		var path = Path.Combine(sam.Folder, FileInboxStore.FileName);
		File.WriteAllText(path, new string('\0', 400)); // what a power cut leaves
		var again = Make("Sam", sam.Folder, sam.Settings);
		await again.Inbox.StartAsync();
		Assert.Equal((link, bob.Inbox.Book!.Me.Me.Id), (again.Link, again.Inbox.Book!.Friends().Single().Id));
		Assert.Single(Directory.GetFiles(sam.Folder, "inbox.json.unreadable-*"));
	}

	/// <summary>1.21.1: a whole file another program had open counted as damaged, and the offered new key set it aside.</summary>
	[Fact]
	public async Task A_file_in_use_is_not_damaged_and_is_read_again_by_itself()
	{
		var (sam, _) = await Friends();
		var link = sam.Link;
		await sam.Inbox.DisposeAsync();
		var again = Make("Sam", sam.Folder, sam.Settings);
		using (new FileStream(Path.Combine(sam.Folder, FileInboxStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
		{
			await again.Inbox.StartAsync();
			Assert.Equal((FriendRequests.BusyText, false), (again.Inbox.StatusText, again.Inbox.NeedsNewKey));
			await again.Inbox.MakeNewKeyAsync();
		}

		await Until(() => again.Inbox.Book is not null);
		Assert.Equal((link, 1), (again.Link, again.Inbox.Book!.Friends().Count));
		Assert.Empty(Directory.GetFiles(sam.Folder, "*.unreadable-*"));
	}

	/// <summary>1.21.1: damaged when the button came up, in use when it is pressed: it stays.</summary>
	[Fact]
	public async Task A_new_key_leaves_a_file_that_is_in_use_by_then()
	{
		var sam = Make("Sam");
		var path = Path.Combine(sam.Folder, FileInboxStore.FileName);
		File.WriteAllText(path, "{");
		await sam.Inbox.SetEnabledAsync(true);
		Assert.True(sam.Inbox.NeedsNewKey);
		using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete)) // it could be moved, not read
		{
			await sam.Inbox.MakeNewKeyAsync();
			Assert.Equal((FriendRequests.BusyText, true), (sam.Inbox.StatusText, File.Exists(path)));
		}
	}

	[Fact]
	public async Task A_new_key_is_made_only_when_asked_and_the_old_file_is_kept()
	{
		var sam = Make("Sam");
		var path = Path.Combine(sam.Folder, FileInboxStore.FileName);
		var screen = new FriendInboxSettingsViewModel(sam.Inbox);
		await screen.MakeNewKeyCommand.ExecuteAsync(null); // off: nothing
		File.WriteAllText(path, "{");
		await sam.Inbox.SetEnabledAsync(true);
		Assert.True(screen.NeedsNewKey);
		Assert.Contains("Friends must add you again", screen.NewKeyNote);
		await screen.MakeNewKeyCommand.ExecuteAsync(null);
		Assert.False(screen.NeedsNewKey);
		Assert.NotNull(sam.Inbox.Book);
		Assert.Equal("{", File.ReadAllText(Directory.GetFiles(sam.Folder, "inbox.json.unreadable-*").Single()));
	}

	[Fact]
	public void Links_that_come_before_the_window_wait_for_it()
	{
		var links = new HeldLinks();
		var opened = new List<string?>();
		links.Put("a");
		links.Put(null);
		links.Open(opened.Add);
		links.Put("b");
		Assert.Equal(["a", null, "b"], opened);
	}

	[WindowsFact(NeedsWindows.Dpapi)]
	public void The_apps_file_is_protected_for_this_windows_user()
	{
		if (!OperatingSystem.IsWindows())
		{
			return;
		}

		var seed = InboxIdentity.Create("Sam").ExportSeed();
		Assert.True(FileInboxStore.ForApp(_dir).Save(new InboxSaved(seed, "Sam", new Dictionary<string, DateTimeOffset>(), [])));
		Assert.Equal(seed, FileInboxStore.ForApp(_dir).Load().Saved!.Seed);
		Assert.DoesNotContain(Base64Url.Encode(seed), File.ReadAllText(Path.Combine(_dir, FileInboxStore.FileName)));
	}

	/// <summary>Boxes in memory, and a push to the box's open socket as a pack is put.</summary>
	internal sealed class StandInRelay : HttpMessageHandler // 1.23: WatchFlowTests' two PCs use it too
	{
		private readonly Lock _lock = new();
		private readonly List<(long Id, string To, string Body)> _packs = [];
		private readonly Dictionary<string, List<Line>> _lines = [];
		private readonly ConcurrentQueue<string> _keys = new();
		private long _next;

		public List<(string To, string Body)> Taken { get; } = [];
		public int Calls => _keys.Count;
		public int Packs { get { lock (_lock) { return _packs.Count; } } }

		public bool TurnsDown { get; set; }

		/// <summary>1.23: the relay can't be reached (nothing is lost: what is sent stays queued on the PC).</summary>
		public bool Down { get; set; }

		public int CallsBy(string link) => _keys.Count(k => k == Base64Url.Encode(FriendLink.TryParse(link)!.Inbox!.PublicKey));

		public int Waiting(InboxAddress box) { lock (_lock) { return _packs.Count(p => p.To == box.BoxHash); } }

		public int Open(InboxAddress box) { lock (_lock) { return _lines.GetValueOrDefault(box.BoxHash)?.Count ?? 0; } }

		private readonly List<(string To, string Body)> _held = [];

		/// <summary>1.23: what is sent to this box stays on its way (a slow relay) until <see cref="Release"/>.</summary>
		public string? Holds { get; set; }

		public void Release()
		{
			(string To, string Body)[] late;
			lock (_lock)
			{
				Holds = null;
				late = [.. _held];
				_held.Clear();
			}

			foreach (var (to, body) in late)
			{
				Put(to, body);
			}
		}

		public void Put(string box, string body)
		{
			lock (_lock)
			{
				if (box == Holds)
				{
					_held.Add((box, body));
					return;
				}

				var row = (++_next, box, body);
				_packs.Add(row);
				Taken.Add((box, body));
				_lines.GetValueOrDefault(box)?.ForEach(l => l.Rows.Writer.TryWrite(new InboxPackRow(row.Item1, body)));
			}
		}

		private void Remove(long id) { lock (_lock) { _packs.RemoveAll(p => p.Id == id); } }

		public IInboxSocket SocketFor(InboxAddress me) => new Socket(this, me);

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
		{
			if (Down)
			{
				throw new HttpRequestException("the relay can't be reached");
			}

			_keys.Enqueue(request.Headers.GetValues("X-Key").Single());
			var path = request.RequestUri!.AbsolutePath.Split('/'); // "", box, hash, id
			if (request.Method == HttpMethod.Put && TurnsDown)
			{
				return new HttpResponseMessage(HttpStatusCode.BadRequest);
			}

			if (request.Method == HttpMethod.Put)
			{
				Put(path[2], await request.Content!.ReadAsStringAsync(ct));
				return Json("{\"id\":1}");
			}

			if (request.Method == HttpMethod.Delete)
			{
				Remove(long.Parse(path[3]));
				return Json("{}");
			}

			lock (_lock)
			{
				return Json(JsonSerializer.Serialize(new { packs = _packs.Where(p => p.To == path[2]).Select(p => new { id = p.Id, body = p.Body }) }));
			}
		}

		private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

		private sealed class Socket(StandInRelay relay, InboxAddress me) : IInboxSocket
		{
			public Task<InboxCall<IInboxConnection>> OpenAsync(CancellationToken ct)
			{
				relay._keys.Enqueue(Base64Url.Encode(me.PublicKey));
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

		private sealed class Line(StandInRelay relay, string box) : IInboxConnection
		{
			public Channel<InboxPackRow> Rows { get; } = Channel.CreateUnbounded<InboxPackRow>();

			public async Task<InboxPackRow?> ReadAsync(CancellationToken ct) => await Rows.Reader.ReadAsync(ct);

			public Task ReadDoneAsync(long id, CancellationToken ct)
			{
				relay.Remove(id);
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

	internal sealed class Memory : ILocalSettingsService
	{
		private readonly ConcurrentDictionary<string, object?> _all = new();

		public JsonNode? ReadSettingRaw(string key) => null;
		public T ReadSetting<T>(string key, T defaultValue) => _all.TryGetValue(key, out var value) ? (T)value! : defaultValue;
		public void SaveSetting<T>(string key, T value) => _all[key] = value;
		public void RemoveSetting(string key) => _all.TryRemove(key, out _);
		public byte[] GetEntropyBytes() => [1];
	}
}
