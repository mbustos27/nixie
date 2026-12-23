using System.Net;
using System.Text;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend inbox): adding a friend by link, from "Add Sam?" to mutual, over a stand-in relay with a box per person.</summary>
public sealed class FriendRequestsTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);

	private readonly Relay _relay = new();
	private int _ticks;

	private DateTimeOffset Tick() => Now.AddSeconds(++_ticks);

	private sealed class Pc
	{
		public required MemoryInboxStore Store { get; init; }
		public required FriendRequests Book { get; init; }
		public required InboxPoller Poller { get; init; }
		public List<SuggestionPack> Kept { get; } = [];
		public string Link => FriendLink.ToNixieLink(Book.Me.Me);
		
		public async Task<InboxPollResult> Poll()
		{
			var result = await Poller.PollAsync();
			Kept.AddRange(result.Received.Select(r => r.Pack!));
			Book.Keep(Poller);
			return result;
		}
	}

	private Pc Open(string name, MemoryInboxStore? store = null)
	{
		store ??= new MemoryInboxStore();
		var book = FriendRequests.Open(store, name).Requests!;
		var client = new InboxClient(new HttpClient(_relay, false), new Uri("https://relay.example"), book.Me, () => Now);
		return new Pc { Store = store, Book = book, Poller = new InboxPoller(client, book.Me, book.Friends, new InboxSchedule(() => 0.5), Tick, book.Seen(), book) };
	}

	private static SuggestionPack Pack() => SuggestionPack.Create([new PackTitle(PackTitle.Movie, "Heat", 1995, Tmdb: "949")], null, Now);

	private static string[] Names(IEnumerable<InboxAddress> people) => [.. people.Select(p => p.Name)];

	private async Task<(Pc Sam, Pc Bob)> Friends()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		Assert.True(bob.Book.Accept(bob.Book.Ask(sam.Link)));
		await bob.Poll();
		await sam.Poll();
		Assert.True(sam.Book.Accept(sam.Book.Asking().Single()));
		await sam.Poll();
		await bob.Poll();
		return (sam, bob);
	}

	[Fact]
	public async Task One_yes_on_each_side_makes_it_mutual_and_a_suggestion_then_arrives()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		var question = bob.Book.Ask(sam.Link);
		Assert.Equal((AddKind.Ask, "Add Sam?"), (question.Kind, question.Text));
		Assert.Empty(bob.Book.Friends()); // asking adds nobody

		Assert.True(bob.Book.Accept(question));
		Assert.Equal(["Sam"], Names(bob.Book.Friends()));
		Assert.Empty(bob.Book.CanSuggestTo()); // Sam would drop it still
		await bob.Poll();

		await sam.Poll();
		Assert.Equal(["Bob"], Names(sam.Book.Asking().Select(q => q.Person!.Inbox!)));
		Assert.Empty(sam.Book.Friends());
		Assert.True(sam.Book.Accept(sam.Book.Asking().Single()));
		Assert.Equal(["Bob"], Names(sam.Book.CanSuggestTo()));

		Assert.True(sam.Poller.Enqueue(bob.Book.Me.Me, Pack()));
		await sam.Poll(); // the answer and the first suggestion on one tick
		await bob.Poll();
		Assert.Equal(["Sam"], Names(bob.Book.CanSuggestTo()));
		Assert.Equal("Heat", Assert.Single(bob.Kept).Titles[0].Name);

		// and then it is quiet: nobody goes on answering
		var puts = _relay.Puts;
		for (var i = 0; i < 3; i++)
		{
			await sam.Poll();
			await bob.Poll();
		}

		Assert.Equal(puts, _relay.Puts);
		Assert.All(_relay.Boxes.Values, Assert.Empty);
	}

	[Fact]
	public async Task Both_opening_each_others_link_need_no_further_question()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		sam.Book.Accept(sam.Book.Ask(bob.Link));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		for (var i = 0; i < 4; i++)
		{
			await sam.Poll();
			await bob.Poll();
		}

		Assert.Equal((1, 1), (sam.Book.CanSuggestTo().Count, bob.Book.CanSuggestTo().Count));
		Assert.Empty(sam.Book.Asking());
		Assert.Empty(bob.Book.Asking());
		Assert.True(_relay.Puts <= 4);
	}

	[Fact]
	public async Task Opening_the_link_of_someone_who_asked_is_the_second_yes()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		await bob.Poll();
		await sam.Poll();
		Assert.True(sam.Book.Accept(sam.Book.Ask(bob.Link)));
		Assert.Empty(sam.Book.Asking());
		Assert.Single(sam.Book.CanSuggestTo());
	}

	[Fact]
	public async Task A_decline_is_silent_and_lasts_until_the_link_is_opened()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		await bob.Poll();
		await sam.Poll();
		Assert.True(sam.Book.Decline(sam.Book.Asking().Single()));
		var puts = _relay.Puts;

		bob.Book.Accept(bob.Book.Ask(sam.Link)); // Bob asks again
		await bob.Poll();
		await sam.Poll();
		Assert.Empty(sam.Book.Asking());
		Assert.Empty(sam.Book.Friends());
		Assert.Equal(puts + 1, _relay.Puts); // Bob's; Sam's PC said nothing

		Assert.True(sam.Book.Accept(sam.Book.Ask(bob.Link)));
		Assert.Single(sam.Book.Friends());
	}

	[Fact]
	public async Task A_removed_friend_is_dropped_and_an_answer_from_them_adds_nobody()
	{
		var (sam, bob) = await Friends();
		Assert.True(sam.Book.Remove(bob.Book.Me.Me));
		bob.Poller.Enqueue(sam.Book.Me.Me, Pack());
		_relay.Put(sam.Book.Me.Me, FriendHello.Seal(new("Bob", WantsAnswer: false), bob.Book.Me, sam.Book.Me.Me, Now.AddDays(1)));
		await bob.Poll();
		await sam.Poll();
		Assert.Empty(sam.Kept);
		Assert.Empty(sam.Book.Asking());
	}

	[Fact]
	public async Task A_friend_who_lost_their_list_is_told_again_when_they_re_add()
	{
		var (sam, bob) = await Friends();
		bob.Book.Remove(sam.Book.Me.Me);
		Assert.True(bob.Book.Accept(bob.Book.Ask(sam.Link)));
		await bob.Poll();
		await sam.Poll();
		await sam.Poll();
		await bob.Poll();
		Assert.Single(bob.Book.CanSuggestTo());
		Assert.Empty(sam.Book.Asking());
	}

	[Fact]
	public async Task An_accept_made_offline_survives_a_restart()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		_relay.Offline = true;
		Assert.Equal(InboxFailure.Offline, (await bob.Poll()).Failure);
		_relay.Offline = false;

		var again = Open("Someone", bob.Store);
		Assert.Equal(("Bob", bob.Book.Me.Me.BoxHash), (again.Book.Me.Me.Name, again.Book.Me.Me.BoxHash));
		await again.Poll();
		await sam.Poll();
		Assert.Equal(["Bob"], Names(sam.Book.Asking().Select(q => q.Person!.Inbox!)));
	}

	[Fact]
	public void Links_that_are_no_question_say_why()
	{
		var sam = Open("Sam");
		Assert.Equal(AddKind.Yourself, sam.Book.Ask(sam.Link).Kind);
		foreach (var junk in new[] { null, "", "hello", "nixie://friend?code=junk", "nixie://friend", "nixie://friend?code=%" })
		{
			var q = sam.Book.Ask(junk);
			Assert.Equal(AddKind.NotALink, q.Kind);
			Assert.False(sam.Book.Accept(q));
		}

		Assert.False(sam.Book.Accept(sam.Book.Ask(sam.Link)));
		Assert.False(sam.Book.Decline(sam.Book.Ask(sam.Link)));
		Assert.Empty(sam.Book.Friends());
	}

	[Fact]
	public async Task A_mutual_friends_link_is_already_and_another_person_of_that_name_is_pointed_out()
	{
		var (sam, bob) = await Friends();
		Assert.Equal(AddKind.Already, sam.Book.Ask(bob.Link).Kind);
		var other = sam.Book.Ask(FriendLink.ToNixieLink(InboxIdentity.Create("bob").Me));
		Assert.Equal(AddKind.Ask, other.Kind);
		Assert.Contains("someone else", other.Detail);
	}

	[Fact]
	public void A_1_19_friend_code_goes_to_the_friends_list_and_has_no_inbox()
	{
		var added = new List<Friend>();
		var book = FriendRequests.Open(new MemoryInboxStore(), "Sam", f => { added.Add(f); return true; }).Requests!;
		using var pat = SocialIdentity.Create("Pat");
		var q = book.Ask("nixie://friend?code=" + pat.Me.ToCode());
		Assert.Equal("Add Pat?", q.Text);
		Assert.Empty(added);
		Assert.True(book.Accept(q));
		Assert.Equal("Pat", Assert.Single(added).Name);
		Assert.Empty(book.Friends());
		Assert.Empty(book.Due());
	}

	[Fact]
	public void A_key_that_cannot_be_read_is_never_replaced_and_one_that_cannot_be_kept_is_not_used()
	{
		var damaged = new MemoryInboxStore { Unreadable = true };
		Assert.Equal((null, FriendRequests.UnreadableText), FriendRequests.Open(damaged, "Sam"));
		Assert.Equal(0, damaged.Saves);

		var shortSeed = new MemoryInboxStore { Saved = new InboxSaved([1, 2], "Sam", new Dictionary<string, DateTimeOffset>(), []) };
		Assert.Null(FriendRequests.Open(shortSeed, "Sam").Requests);
		Assert.Equal(0, shortSeed.Saves);

		Assert.Equal((null, FriendRequests.NotSavedText), FriendRequests.Open(new MemoryInboxStore { Full = true }, "Sam"));
	}

	[Fact]
	public async Task A_yes_that_cannot_be_saved_is_undone_and_an_ask_that_came_meanwhile_is_kept()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		await bob.Poll();

		sam.Store.Full = true;
		await sam.Poll();
		Assert.Equal(["Bob"], Names(sam.Book.Asking().Select(q => q.Person!.Inbox!)));
		Assert.False(sam.Book.Accept(sam.Book.Ask(bob.Link)));
		Assert.Empty(sam.Book.Friends());

		sam.Store.Full = false;
		Assert.True(sam.Book.Accept(sam.Book.Ask(FriendLink.ToNixieLink(InboxIdentity.Create("Pat").Me))));
		Assert.Single(Open("Sam", sam.Store).Book.Asking()); // Bob's ask was written with Pat's
	}

	[Fact]
	public async Task The_packs_read_and_the_friends_survive_a_restart()
	{
		var (sam, bob) = await Friends();
		var again = Open("Sam", sam.Store);
		Assert.Equal(["Bob"], Names(again.Book.CanSuggestTo()));
		bob.Poller.Enqueue(again.Book.Me.Me, Pack());
		await bob.Poll();
		var text = _relay.Boxes[again.Book.Me.Me.BoxHash].Single().Body;
		await again.Poll();
		Assert.Single(again.Kept);

		var third = Open("Sam", sam.Store);
		_relay.Put(third.Book.Me.Me, text); // brought back after another restart
		await third.Poll();
		Assert.Empty(third.Kept);
	}

	[Fact]
	public async Task A_hello_wakes_the_sender()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		var woken = 0;
		bob.Book.HelloDue += () => woken++;
		sam.Book.HelloDue += () => woken += 10;
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		Assert.Equal(1, woken);
		await bob.Poll();
		await sam.Poll();
		sam.Book.Accept(sam.Book.Asking().Single());
		Assert.Equal(11, woken);
		await sam.Poll();
		await bob.Poll();
		Assert.Equal(11, woken); // an answer needs none back
	}

	[Fact]
	public async Task A_friends_full_box_does_not_stop_this_one_being_read()
	{
		var (sam, bob) = await Friends();
		_relay.Put(sam.Book.Me.Me, SealedPack.Seal(Pack(), bob.Book.Me, sam.Book.Me.Me, Now)!);
		sam.Poller.Enqueue(bob.Book.Me.Me, Pack());
		_relay.PutStatus = HttpStatusCode.TooManyRequests;
		var result = await sam.Poll();
		Assert.Equal((InboxFailure.None, 1), (result.Failure, result.Waiting));
		Assert.Single(sam.Kept);
	}

	[Fact]
	public async Task A_full_box_holds_back_only_its_own_packs_and_not_the_pace()
	{
		var (sam, bob) = await Friends();
		var pat = Open("Pat");
		_relay.Full.Add(bob.Book.Me.Me.BoxHash);
		sam.Poller.Enqueue(bob.Book.Me.Me, Pack());
		sam.Poller.Enqueue(bob.Book.Me.Me, Pack());
		sam.Poller.Enqueue(pat.Book.Me.Me, Pack());
		var result = await sam.Poll();
		Assert.Equal((InboxFailure.None, 1, 2, TimeSpan.FromMinutes(30)), (result.Failure, result.Sent, result.Waiting, result.NextIn));
	}

	/// <summary>
	/// 1.23 (the memory review's m6): what waited for the relay had no end. A friend whose box stays full kept every pack queued for as long as
	/// Nixie ran: now no more than the cap waits for one friend (the oldest goes), and a watch invite that ran out goes too.
	/// </summary>
	[Fact]
	public async Task A_full_box_keeps_no_more_than_the_cap_waiting_for_its_friend_and_an_invite_that_ran_out_goes()
	{
		var (sam, bob) = await Friends();
		var pat = Open("Pat");
		_relay.Full.Add(bob.Book.Me.Me.BoxHash);
		for (var i = 0; i < InboxPoller.MostPerFriend + 25; i++)
		{
			Assert.True(sam.Poller.Enqueue(bob.Book.Me.Me, Pack()));
		}

		Assert.True(sam.Poller.Enqueue(pat.Book.Me.Me, Pack()));
		Assert.Equal((InboxPoller.MostPerFriend, 1), (sam.Poller.OutgoingTo(bob.Book.Me.Me), sam.Poller.OutgoingTo(pat.Book.Me.Me))); // another friend's are not counted in
		var result = await sam.Poll();
		Assert.Equal((1, InboxPoller.MostPerFriend), (result.Sent, sam.Poller.Outgoing));

		// an invite takes the oldest pack's place; when it has run out it is no use to anyone, and goes
		Assert.True(sam.Poller.EnqueueWatch(bob.Book.Me.Me, WatchInvite.CreateRoom("Sam", Tick()).ToCode()));
		Assert.Equal(InboxPoller.MostPerFriend, sam.Poller.OutgoingTo(bob.Book.Me.Me));
		await sam.Poll();
		Assert.Equal(InboxPoller.MostPerFriend, sam.Poller.OutgoingTo(bob.Book.Me.Me)); // still good: it waits

		_ticks += (int)WatchInvite.Lifetime.TotalSeconds + 5;
		await sam.Poll();
		Assert.Equal(InboxPoller.MostPerFriend - 1, sam.Poller.OutgoingTo(bob.Book.Me.Me));

		// and when the box has room again, what waited is sent in its order
		_relay.Full.Clear();
		result = await sam.Poll();
		Assert.Equal((InboxPoller.MostPerFriend - 1, 0), (result.Sent, sam.Poller.Outgoing));
	}
	[Fact]
	public async Task An_old_hello_handed_over_again_does_nothing()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		await bob.Poll();
		var old = _relay.Boxes[sam.Book.Me.Me.BoxHash].Single().Body;
		await sam.Poll();
		sam.Book.Accept(sam.Book.Asking().Single());
		sam.Book.Remove(bob.Book.Me.Me);

		_relay.Put(sam.Book.Me.Me, old);
		await sam.Poll();
		Assert.Empty(sam.Book.Asking()); // removed, and not back

		sam.Book.Accept(sam.Book.Ask(bob.Link));
		_relay.Put(sam.Book.Me.Me, old);
		await sam.Poll();
		Assert.Empty(sam.Book.CanSuggestTo()); // re-added, and Bob hasn't said yes to that

		bob.Book.Accept(bob.Book.Ask(sam.Link)); // a new one does count
		await bob.Poll();
		await sam.Poll();
		Assert.Single(sam.Book.CanSuggestTo());
	}

	[Fact]
	public async Task A_hello_whose_sending_cannot_be_saved_goes_out_once()
	{
		var (sam, bob) = (Open("Sam"), Open("Bob"));
		bob.Book.Accept(bob.Book.Ask(sam.Link));
		bob.Store.Full = true;
		for (var i = 0; i < 3; i++)
		{
			await bob.Poll();
		}

		Assert.Equal(1, _relay.Puts);
		bob.Store.Full = false;
		bob.Book.Accept(bob.Book.Ask(sam.Link)); // asked for again by hand: that one goes
		await bob.Poll();
		Assert.Equal(2, _relay.Puts);
	}

	[Fact]
	public void An_ask_that_became_an_answer_stays_due_when_the_ask_was_in_flight()
	{
		var (sam, bob) = (Open("Sam").Book, InboxIdentity.Create("Bob").Me);
		sam.Accept(sam.Ask(FriendLink.ToNixieLink(bob)));
		var ask = sam.Due().Single();
		sam.Received(bob, new FriendHello("Bob", true), Now);
		sam.HelloSent(ask.To, ask.Hello);
		Assert.False(sam.Due().Single().Hello.WantsAnswer);
	}

	[Fact]
	public async Task Someone_who_asks_under_a_friends_name_is_pointed_out()
	{
		var (sam, _) = await Friends();
		sam.Book.Received(InboxIdentity.Create("BOB").Me, new FriendHello("BOB", true), Now);
		Assert.Contains("someone else", sam.Book.Asking().Single().Detail);
	}

	[Fact]
	public void At_most_ten_people_ask_at_once_and_the_friends_list_has_an_end()
	{
		var sam = Open("Sam").Book;
		for (var i = 0; i < FriendRequests.MaxAsking + 5; i++)
		{
			sam.Received(InboxIdentity.Create("P" + i).Me, new FriendHello("P" + i, true), Now);
		}

		Assert.Equal(FriendRequests.MaxAsking, sam.Asking().Count);
		Assert.True(sam.AskMissed);
		for (var i = 0; i < FriendRequests.MaxFriends; i++)
		{
			Assert.True(sam.Accept(sam.Ask(FriendLink.ToNixieLink(InboxIdentity.Create("F" + i).Me))));
		}

		Assert.False(sam.Accept(sam.Ask(FriendLink.ToNixieLink(InboxIdentity.Create("One more").Me))));
		Assert.False(sam.Accept(sam.Asking()[0]));
	}

	[Fact]
	public void A_hello_opens_only_for_its_reader_and_only_when_its_sender_signed_it()
	{
		var (sam, bob, eve) = (InboxIdentity.Create("Sam"), InboxIdentity.Create("Bob"), InboxIdentity.Create("Eve"));
		var text = FriendHello.Seal(new("Bob\u202E", true), bob, sam.Me, Now);
		var opened = FriendHello.Open(text, sam)!.Value;
		Assert.Equal(("Bob", bob.Me.BoxHash, true), (opened.From.Name, opened.From.BoxHash, opened.Hello.WantsAnswer));
		Assert.Null(FriendHello.Open(text, eve));
		Assert.False(SealedPack.Open(text, sam, [bob.Me]).IsOk); // a hello is no suggestion

		var json = "{\"n\":\"Bob\",\"ask\":true}"u8.ToArray();
		Assert.Null(FriendHello.Open(SealedPack.SealBytes(SealedPack.KindHello, json, eve, sam.Me, bob.Me.PublicKey, Now), sam));
		Assert.Null(FriendHello.Open(SealedPack.SealBytes(SealedPack.KindPack, json, bob, sam.Me, null, Now), sam));
		foreach (var bad in new[] { "null", "[]", "{}", "{\"n\":null}", "{\"n\":\" \"}", "x" })
		{
			Assert.Null(FriendHello.Open(SealedPack.SealBytes(SealedPack.KindHello, Encoding.UTF8.GetBytes(bad), bob, sam.Me, null, Now), sam));
		}
	}

	[Theory]
	[InlineData(0xEC, 0xFF, 0x7F)] // y = -1, order 2
	[InlineData(0x00, 0x00, 0x00)] // y = 0, order 4
	public void A_link_with_a_small_order_key_is_no_link(byte first, byte middle, byte last)
	{
		byte[] key = [first, .. Enumerable.Repeat(middle, 30), last];
		Assert.Null(InboxAddress.TryParse(new InboxAddress("Eve", key).ToCode()));
	}

	[Fact]
	public void What_is_saved_prints_no_names()
	{
		var store = new MemoryInboxStore();
		FriendRequests.Open(store, "Samantha");
		Assert.DoesNotContain("Samantha", store.Saved!.ToString());
	}

	/// <summary>The Worker's three calls with a box per person.</summary>
	private sealed class Relay : HttpMessageHandler
	{
		private long _id;

		public Dictionary<string, List<(long Id, string Body)>> Boxes { get; } = [];
		public int Puts { get; private set; }
		public bool Offline { get; set; }
		public HashSet<string> Full { get; } = [];
		public HttpStatusCode PutStatus { get; set; } = HttpStatusCode.Created;

		public void Put(InboxAddress to, string body) => Box(to.BoxHash).Add((++_id, body));

		private List<(long Id, string Body)> Box(string hash) => Boxes.TryGetValue(hash, out var box) ? box : Boxes[hash] = [];

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (Offline)
			{
				throw new HttpRequestException("offline");
			}

			var path = request.RequestUri!.AbsolutePath.Split('/');
			var box = Box(path[2]);
			var body = "{}";
			if (request.Method == HttpMethod.Put)
			{
				if (PutStatus != HttpStatusCode.Created || Full.Contains(path[2]))
				{
					return new HttpResponseMessage(Full.Contains(path[2]) ? HttpStatusCode.TooManyRequests : PutStatus);
				}

				Puts++;
				box.Add((++_id, await request.Content!.ReadAsStringAsync(cancellationToken)));
				body = $"{{\"id\":{_id}}}";
			}
			else if (request.Method == HttpMethod.Delete)
			{
				box.RemoveAll(p => p.Id == long.Parse(path[3]));
			}
			else
			{
				var since = long.Parse(request.RequestUri.Query.Split("since=")[1]);
				body = $"{{\"packs\":[{string.Join(",", box.Where(p => p.Id > since).Select(p => $"{{\"id\":{p.Id},\"body\":\"{p.Body}\",\"created\":1}}"))}]}}";
			}

			return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
		}
	}
}
