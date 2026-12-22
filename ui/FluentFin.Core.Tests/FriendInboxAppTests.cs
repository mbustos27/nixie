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
			NewSocket = (_, me) => _relay.SocketFor(me.Me),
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
		await Until(() => sam.Inbox.Book!.Asking().Count == 1);
		Assert.Contains("Bob wants to add you as a friend. Open Friends to answer.", sam.Said);
		Assert.Equal("You and Bob are friends now.", (await sam.Inbox.AcceptAsync(sam.Inbox.Book!.Asking().Single())).Text);
		await Until(() => bob.Inbox.Recipients().Count == 1);
		return (sam, bob);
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
		await first.Inbox.DisposeAsync();
		await second.Inbox.StartAsync();
		Assert.NotNull(second.Inbox.Book);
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
			page.DeclineCommand.Execute(page.Asking.Single().Question);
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
	private sealed class StandInRelay : HttpMessageHandler
	{
		private readonly Lock _lock = new();
		private readonly List<(long Id, string To, string Body)> _packs = [];
		private readonly Dictionary<string, List<Line>> _lines = [];
		private readonly ConcurrentQueue<string> _keys = new();
		private long _next;

		public List<(string To, string Body)> Taken { get; } = [];
		public int Calls => _keys.Count;
		public int Packs { get { lock (_lock) { return _packs.Count; } } }

		public int CallsBy(string link) => _keys.Count(k => k == Base64Url.Encode(FriendLink.TryParse(link)!.Inbox!.PublicKey));

		public int Waiting(InboxAddress box) { lock (_lock) { return _packs.Count(p => p.To == box.BoxHash); } }

		public int Open(InboxAddress box) { lock (_lock) { return _lines.GetValueOrDefault(box.BoxHash)?.Count ?? 0; } }

		public void Put(string box, string body)
		{
			lock (_lock)
			{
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
			_keys.Enqueue(request.Headers.GetValues("X-Key").Single());
			var path = request.RequestUri!.AbsolutePath.Split('/'); // "", box, hash, id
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
