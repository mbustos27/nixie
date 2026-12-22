using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Threading.Channels;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.21 (friend inbox): packs pushed by the socket, the 30-second poll while it is down, and the two together.</summary>
public sealed class FriendInboxLiveTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);
	private readonly InboxIdentity _alice = InboxIdentity.Create("Alice");
	private readonly InboxIdentity _bob = InboxIdentity.Create("Bob");
	private readonly Relay _relay = new();
	private readonly FakeSocket _socket = new();
	private readonly ManualTime _time = new();
	private readonly Channel<InboxArrival> _got = Channel.CreateUnbounded<InboxArrival>();

	internal static SuggestionPack Pack(string film) => SuggestionPack.Create([new PackTitle(PackTitle.Movie, film, 2001, Tmdb: "7")], null, Now);

	private string Sealed(string film, DateTimeOffset? at = null) => SealedPack.Seal(Pack(film), _alice, _bob.Me, at ?? Now)!;

	private InboxPoller Poller() =>
		new(new InboxClient(new HttpClient(_relay), new Uri("https://relay.example"), _bob, () => Now), _bob, () => [_alice.Me], new InboxSchedule(() => 0.5), () => Now);

	private InboxLive Live(InboxPoller? poller = null) =>
		new(poller ?? Poller(), _socket, i => _got.Writer.TryWrite(i)) { Time = _time, Jitter = () => 0.5 };

	private Task<string> NextFilm() => NextFilm(_got);

	internal static async Task<string> NextFilm(Channel<InboxArrival> got)
	{
		using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		return (await got.Reader.ReadAsync(bound.Token)).Pack!.Titles[0].Name;
	}

	internal static async Task Until(Func<bool> what)
	{
		for (var i = 0; i < 1000 && !what(); i++)
		{
			await Task.Delay(10);
		}

		Assert.True(what());
	}

	[Fact]
	public async Task A_pushed_pack_arrives_without_a_poll_and_is_reported_read()
	{
		await using var live = Live();
		live.Start();
		var line = await _socket.Accept();
		await Until(() => live.State == InboxLiveState.Live && _relay.Lists == 1 && _time.Waiting > 0);
		line.Push(4, Sealed("Pushed"));
		Assert.Equal("Pushed", await NextFilm());
		await Until(() => line.Read.Contains(4));
		Assert.Equal(1, _relay.Lists); // the one at the start
	}

	[Fact]
	public async Task While_the_socket_is_down_the_box_is_asked_every_thirty_seconds()
	{
		_socket.Refuse(InboxFailure.Offline);
		await using var live = Live();
		live.Start();
		await Until(() => _relay.Lists == 1 && _time.HasWaitOf(TimeSpan.FromSeconds(30)));
		Assert.Equal(InboxLiveState.Polling, live.State);
		_relay.Boxed.Enqueue((3, Sealed("Polled")));
		_time.Advance(TimeSpan.FromSeconds(29));
		Assert.Equal(1, _relay.Lists);
		_time.Advance(TimeSpan.FromSeconds(1));
		Assert.Equal("Polled", await NextFilm());
		await Until(() => _relay.Deleted.Contains(3));
	}

	[Fact]
	public async Task A_dropped_socket_is_followed_by_a_read_at_once_and_a_new_connection()
	{
		var poller = Poller();
		await using var live = Live(poller);
		live.Start();
		var line = await _socket.Accept();
		line.Push(5, Sealed("One"));
		await NextFilm();
		await Until(() => _relay.Lists == 1 && _time.Waiting > 0); // 30 s or 30 min, by whether the socket or the first read was quicker
		_relay.Boxed.Enqueue((6, Sealed("Missed")));
		line.Drop();
		Assert.Equal("Missed", await NextFilm()); // no time passed
		await Until(() => _time.HasWaitOf(TimeSpan.FromSeconds(1)));
		_time.Advance(TimeSpan.FromSeconds(1));
		await _socket.Accept();
		Assert.Equal(2, _socket.Opens);
	}

	[Fact]
	public async Task A_pack_that_comes_by_the_socket_and_by_a_poll_counts_once()
	{
		var poller = Poller();
		var got = new List<InboxArrival>();
		_relay.Boxed.Enqueue((9, Sealed("Twice")));
		Assert.Equal(InboxTaken.Kept, poller.Take(new InboxPackRow(9, Sealed("Twice")), got.Add));
		var step = await poller.ReadAsync(got.Add);
		Assert.Single(got);
		Assert.Equal((0, 0), (step.Count, step.Dropped));
		Assert.Contains(9, _relay.Deleted);
	}

	[Fact]
	public async Task A_pushed_pack_that_cannot_be_saved_stays_on_the_relay_and_arrives_with_the_next_read()
	{
		var fail = true;
		await using var live = new InboxLive(Poller(), _socket, i =>
		{
			if (fail)
			{
				fail = false;
				throw new IOException("the disk is full");
			}

			_got.Writer.TryWrite(i);
		}) { Time = _time, Jitter = () => 0.5 };
		live.Start();
		var line = await _socket.Accept();
		await Until(() => live.State == InboxLiveState.Live && _relay.Lists == 1 && _time.Waiting > 0);
		var text = Sealed("Held");
		_relay.Boxed.Enqueue((4, text));
		line.Push(4, text);
		line.Push(5, Sealed("Next"));
		Assert.Equal("Next", await NextFilm());
		await Until(() => line.Read.Contains(5));
		Assert.DoesNotContain(4, line.Read);
		line.Drop(); // the box is read at once
		Assert.Equal("Held", await NextFilm());
		await Until(() => _relay.Deleted.Contains(4));
	}

	[Fact]
	public async Task A_suggestion_goes_out_at_once_and_a_relay_that_says_wait_still_delivers()
	{
		_socket.Refuse(InboxFailure.Offline);
		await using var live = Live();
		live.Start();
		await Until(() => _relay.Lists == 1 && _time.HasWaitOf(TimeSpan.FromSeconds(30)));
		Assert.True(live.Send(_alice.Me, Pack("Out")));
		await Until(() => _relay.Puts == 1); // no time passed

		_relay.PutStatus = HttpStatusCode.TooManyRequests;
		_relay.RetryAfter = TimeSpan.FromMinutes(40);
		live.Send(_alice.Me, Pack("Held"));
		await Until(() => _relay.Puts == 2);
		_relay.Boxed.Enqueue((2, Sealed("In")));
		await Until(() => _time.HasWaitOf(TimeSpan.FromSeconds(30)));
		_time.Advance(TimeSpan.FromSeconds(30));
		Assert.Equal("In", await NextFilm());
		Assert.Equal(2, _relay.Puts); // not before the 40 minutes
	}

	[Fact]
	public async Task A_friends_full_box_does_not_hold_back_what_is_for_another()
	{
		_socket.Refuse(InboxFailure.Offline);
		var full = InboxIdentity.Create("Full").Me;
		_relay.Full = InboxRequests.BoxPath(full);
		await using var live = Live();
		live.Start();
		await Until(() => _relay.Lists == 1 && _time.HasWaitOf(TimeSpan.FromSeconds(30)));
		live.Send(full, Pack("Stuck"));
		await Until(() => _relay.Puts == 1 && _time.HasWaitOf(TimeSpan.FromSeconds(30)));
		live.Send(_alice.Me, Pack("Out"));
		await Until(() => _relay.Puts == 3); // the full box asked once more, and Alice's: no time passed
		await Task.Delay(100);
		Assert.Equal(3, _relay.Puts); // and the full one isn't asked over and over
	}

	[Fact]
	public async Task A_relay_that_says_wait_for_years_is_dialed_again_after_six_hours()
	{
		_socket.Refuse(InboxFailure.Busy, TimeSpan.FromSeconds(int.MaxValue));
		await using var live = Live();
		live.Start();
		await Until(() => _time.HasWaitOf(TimeSpan.FromHours(6)));
	}

	[Fact]
	public async Task A_relay_that_cannot_answer_keeps_the_queue()
	{
		_relay.PutStatus = HttpStatusCode.ServiceUnavailable;
		var poller = Poller();
		poller.Enqueue(_alice.Me, Pack("Kept"));
		Assert.Equal(InboxFailure.Offline, (await poller.SendAsync()).Failure);
		Assert.Equal(1, poller.Waiting);
	}

	[Fact]
	public async Task A_refused_signature_is_not_dialed_again_for_five_minutes()
	{
		_socket.Refuse(InboxFailure.Refused);
		await using var live = Live();
		live.Start();
		await Until(() => _time.HasWaitOf(TimeSpan.FromMinutes(5)));
		Assert.Equal(1, _socket.Opens);
	}

	[Fact]
	public async Task Stopping_closes_the_socket_and_starting_again_opens_one()
	{
		await using var live = Live();
		live.Start();
		live.Start(); // once is enough
		var line = await _socket.Accept();
		await live.StopAsync();
		Assert.True(line.Closed);
		Assert.Equal(InboxLiveState.Stopped, live.State);
		Assert.Equal(0, _time.Waiting); // no timer left behind
		live.Start();
		await _socket.Accept();
		Assert.Equal(2, _socket.Opens);
	}

	[Fact]
	public void The_waits_between_dials_double_to_a_minute()
	{
		Assert.Equal([1, 2, 4, 32, 60, 60], new[] { 1, 2, 3, 6, 7, 40 }.Select(n => InboxLive.Backoff(n, 0.5).TotalSeconds));
		Assert.Equal(48, InboxLive.Backoff(9, 0).TotalSeconds);
	}

	// ---- watch codes
	[Fact]
	public void A_watch_invite_and_its_answer_travel_sealed_and_an_expired_or_foreign_code_does_not_arrive()
	{
		var code = WatchInvite.Create("203.0.113.7", 45000, "Alice", Now).ToCode();
		var got = new List<InboxArrival>();
		var poller = Poller();
		var text = SealedPack.SealWatch(code, _alice, _bob.Me, Now)!;
		Assert.DoesNotContain(code, text);
		Assert.Equal(InboxTaken.Kept, poller.Take(new InboxPackRow(1, text), got.Add));
		Assert.Equal(code, got[0].WatchCode);
		Assert.Null(got[0].Pack);

		var answer = "NXA1-" + Base64Url.Encode(Encoding.UTF8.GetBytes("{}"));
		Assert.Equal(InboxTaken.Kept, poller.Take(new InboxPackRow(2, SealedPack.SealWatch(answer, _alice, _bob.Me, Now)!), got.Add));

		var old = WatchInvite.Create("203.0.113.7", 45000, "Alice", Now - TimeSpan.FromHours(1)).ToCode();
		Assert.Equal(InboxTaken.Dropped, poller.Take(new InboxPackRow(3, SealedPack.SealWatch(old, _alice, _bob.Me, Now)!), got.Add));
		Assert.Null(SealedPack.SealWatch("https://example.com", _alice, _bob.Me));
		Assert.Equal(2, got.Count);
	}

	// ---- stand-ins
	private sealed class FakeSocket : IInboxSocket
	{
		private readonly Channel<Line> _accepted = Channel.CreateUnbounded<Line>();
		private InboxFailure _refuse;
		private TimeSpan? _retryAfter;
		private int _opens;

		public int Opens => Volatile.Read(ref _opens);

		public void Refuse(InboxFailure why, TimeSpan? retryAfter = null) => (_refuse, _retryAfter) = (why, retryAfter);

		public async Task<Line> Accept()
		{
			using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			return await _accepted.Reader.ReadAsync(bound.Token);
		}

		public Task<InboxCall<IInboxConnection>> OpenAsync(CancellationToken ct)
		{
			Interlocked.Increment(ref _opens);
			if (_refuse != InboxFailure.None)
			{
				return Task.FromResult(new InboxCall<IInboxConnection>(null, _refuse, _retryAfter));
			}

			var line = new Line();
			_accepted.Writer.TryWrite(line);
			return Task.FromResult(InboxCall<IInboxConnection>.Ok(line));
		}
	}

	private sealed class Line : IInboxConnection
	{
		private readonly Channel<InboxPackRow> _rows = Channel.CreateUnbounded<InboxPackRow>();

		public ConcurrentQueue<long> Read { get; } = new();

		public bool Closed { get; private set; }

		public void Push(long id, string body) => _rows.Writer.TryWrite(new InboxPackRow(id, body));

		public void Drop() => _rows.Writer.Complete();

		public async Task<InboxPackRow?> ReadAsync(CancellationToken ct) =>
			await _rows.Reader.WaitToReadAsync(ct) && _rows.Reader.TryRead(out var row) ? row : null;

		public Task ReadDoneAsync(long id, CancellationToken ct)
		{
			Read.Enqueue(id);
			return Task.CompletedTask;
		}

		public ValueTask DisposeAsync()
		{
			Closed = true;
			return ValueTask.CompletedTask;
		}
	}

	private sealed class Relay : HttpMessageHandler
	{
		private int _lists;
		private int _puts;

		public ConcurrentQueue<(long Id, string Body)> Boxed { get; } = new();

		public ConcurrentQueue<long> Deleted { get; } = new();

		public int Lists => Volatile.Read(ref _lists);

		public int Puts => Volatile.Read(ref _puts);

		public HttpStatusCode PutStatus { get; set; } = HttpStatusCode.Created;

		public TimeSpan? RetryAfter { get; set; }

		/// <summary>The path of a box that is full.</summary>
		public string? Full { get; set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":1}") };
			if (request.Method == HttpMethod.Put)
			{
				answer.StatusCode = request.RequestUri!.AbsolutePath == Full ? HttpStatusCode.TooManyRequests : PutStatus;
				answer.Headers.RetryAfter = RetryAfter is { } wait ? new(wait) : null;
				Interlocked.Increment(ref _puts);
			}
			else if (request.Method == HttpMethod.Get)
			{
				var since = long.Parse(request.RequestUri!.Query.Split("since=")[1]);
				var rows = Boxed.Where(b => b.Id > since && !Deleted.Contains(b.Id)).Select(b => $"{{\"id\":{b.Id},\"body\":\"{b.Body}\",\"created\":1}}");
				answer.Content = new StringContent($"{{\"packs\":[{string.Join(",", rows)}]}}");
				Interlocked.Increment(ref _lists);
			}
			else
			{
				Deleted.Enqueue(long.Parse(request.RequestUri!.AbsolutePath.Split('/')[^1]));
			}

			return Task.FromResult(answer);
		}
	}

	/// <summary>A clock that moves only when told to; its timers fire then.</summary>
	private sealed class ManualTime : TimeProvider
	{
		private readonly Lock _gate = new();
		private readonly List<Timer> _timers = [];
		private DateTimeOffset _now = Now;

		public int Waiting
		{
			get
			{
				lock (_gate)
				{
					return _timers.Count;
				}
			}
		}

		public bool HasWaitOf(TimeSpan wait)
		{
			lock (_gate)
			{
				return _timers.Any(t => (t.At - _now - wait).Duration() < TimeSpan.FromMilliseconds(5));
			}
		}

		public override DateTimeOffset GetUtcNow()
		{
			lock (_gate)
			{
				return _now;
			}
		}

		public override long TimestampFrequency => TimeSpan.TicksPerSecond;

		public override long GetTimestamp() => GetUtcNow().UtcTicks;

		public void Advance(TimeSpan by)
		{
			List<Timer> due;
			lock (_gate)
			{
				_now += by;
				due = [.. _timers.Where(t => t.At <= _now)];
				_timers.RemoveAll(due.Contains);
			}

			due.ForEach(t => t.Fire());
		}

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			var timer = new Timer(this, callback, state);
			timer.Change(dueTime, period);
			return timer;
		}

		private sealed class Timer(ManualTime owner, TimerCallback callback, object? state) : ITimer
		{
			public DateTimeOffset At { get; private set; }

			public void Fire() => callback(state);

			public bool Change(TimeSpan dueTime, TimeSpan period)
			{
				lock (owner._gate)
				{
					owner._timers.Remove(this);
					if (dueTime >= TimeSpan.Zero)
					{
						At = owner._now + dueTime;
						owner._timers.Add(this);
					}
				}

				return true;
			}

			public void Dispose()
			{
				lock (owner._gate)
				{
					owner._timers.Remove(this);
				}
			}

			public ValueTask DisposeAsync()
			{
				Dispose();
				return ValueTask.CompletedTask;
			}
		}
	}
}

/// <summary>
/// The real socket and client against the real Worker in Cloudflare's runtime on this PC. Opt-in: <c>npm run relay</c> in
/// tools/friend-inbox, then <c>NIXIE_INBOX_RELAY=http://127.0.0.1:8787</c>. Loopback only.
/// </summary>
[Trait("Category", "LiveTrending")] // 1.20.1: a class the release build leaves out, so it doesn't count as "not run"
public sealed class LiveInboxRelayTests
{
	private readonly InboxIdentity _alice = InboxIdentity.Create("Alice");
	private readonly InboxIdentity _bob = InboxIdentity.Create("Bob");
	private readonly Channel<InboxArrival> _got = Channel.CreateUnbounded<InboxArrival>();

	private string Sealed(string film, DateTimeOffset at) => SealedPack.Seal(FriendInboxLiveTests.Pack(film), _alice, _bob.Me, at)!;

	private Task<string> NextFilm() => FriendInboxLiveTests.NextFilm(_got);

	[InboxRelayFact]
	public async Task The_real_socket_gets_a_push_from_the_real_worker()
	{
		var relay = new Uri(Environment.GetEnvironmentVariable(InboxRelayFactAttribute.Variable)!);
		Assert.True(relay.IsLoopback);
		using var http = InboxClient.NewHttp();
		static DateTimeOffset Clock() => DateTimeOffset.UtcNow;
		var poller = new InboxPoller(new InboxClient(http, relay, _bob, Clock), _bob, () => [_alice.Me], new InboxSchedule());
		await using var live = new InboxLive(poller, new InboxSocket(relay, _bob, Clock), i => _got.Writer.TryWrite(i));
		var alice = new InboxClient(http, relay, _alice, Clock);
		Assert.True((await alice.PutAsync(_bob.Me, Sealed("Waiting", Clock()))).IsOk);
		live.Start();
		Assert.Equal("Waiting", await NextFilm());
		await FriendInboxLiveTests.Until(() => live.State == InboxLiveState.Live);
		await Task.Delay(300); // the start's own read is over: what comes now is pushed

		var watch = System.Diagnostics.Stopwatch.StartNew();
		Assert.True((await alice.PutAsync(_bob.Me, Sealed("Pushed", Clock()))).IsOk);
		Assert.Equal("Pushed", await NextFilm());
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.ElapsedMilliseconds} ms"); // a poll is 30 s away

		var bob = new InboxClient(http, relay, _bob, Clock);
		var left = -1;
		for (var i = 0; i < 100 && left != 0; i++)
		{
			await Task.Delay(20);
			left = (await bob.ListAsync(0)).Value!.Count;
		}

		Assert.Equal(0, left); // read, so gone from the relay

		// a clock ten minutes off is refused as that, not as offline
		var late = await new InboxSocket(relay, _bob, () => Clock() - TimeSpan.FromMinutes(10)).OpenAsync(default);
		Assert.Equal(InboxFailure.Refused, late.Failure);
	}

	/// <summary>
	/// Two inboxes with keys made for this test, on the relay the app uses (NIXIE_LIVE_INBOX=1; opt-in): a link, a yes on each side, a suggestion.
	/// What they send is read, so the relay keeps nothing of it.
	/// </summary>
	[LiveInboxFact]
	public async Task Two_throwaway_inboxes_meet_on_the_apps_own_relay()
	{
		var folder = Path.Combine(Path.GetTempPath(), "nixie-liveinbox-" + Guid.NewGuid().ToString("N"));
		(FriendInbox Inbox, SocialStore Social) Make(string name)
		{
			var own = Path.Combine(folder, name);
			var social = new SocialStore(Path.Combine(own, "social.json"), b => b, b => b);
			social.Identity(name).Dispose();
			return (new FriendInbox(new FriendInboxAppTests.Memory(), social, new FileInboxStore(Path.Combine(own, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(own)), social);
		}

		var (alice, bob) = (Make("Alice"), Make("Bob"));
		await using (alice.Inbox)
		await using (bob.Inbox)
		{
			await alice.Inbox.SetEnabledAsync(true);
			await FriendInboxLiveTests.Until(() => alice.Inbox.State == InboxLiveState.Live);
			Assert.True((await bob.Inbox.AcceptAsync(bob.Inbox.Ask(FriendLink.ToNixieLink(alice.Inbox.Book!.Me.Me)))).Added);
			await FriendInboxLiveTests.Until(() => alice.Inbox.Book.Asking().Count == 1);
			Assert.True((await alice.Inbox.AcceptAsync(alice.Inbox.Book.Asking()[0])).Added);
			await FriendInboxLiveTests.Until(() => bob.Inbox.Recipients().Count == 1);
			bob.Inbox.Suggest(bob.Inbox.Recipients()[0], FriendInboxLiveTests.Pack("Heat"));
			await FriendInboxLiveTests.Until(() => alice.Social.Inbox().Count == 1);
			await Task.Delay(1500); // the read notice reaches the relay
		}

		Directory.Delete(folder, true);
	}
}

/// <summary>A fact that runs only with <c>NIXIE_LIVE_INBOX=1</c>.</summary>
public sealed class LiveInboxFactAttribute : FactAttribute
{
	public LiveInboxFactAttribute()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_LIVE_INBOX") != "1")
		{
			Skip = "opt-in: two throwaway keys on the relay the app uses (NIXIE_LIVE_INBOX=1)";
		}
	}
}

/// <summary>A fact that runs only with a local relay's address in <c>NIXIE_INBOX_RELAY</c>.</summary>
public sealed class InboxRelayFactAttribute : FactAttribute
{
	public const string Variable = "NIXIE_INBOX_RELAY";

	public InboxRelayFactAttribute()
	{
		if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
		{
			Skip = $"opt-in: needs a local relay (tools/friend-inbox, npm run relay) named in {Variable}";
		}
	}
}
