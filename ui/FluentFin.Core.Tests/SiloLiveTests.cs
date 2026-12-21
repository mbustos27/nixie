using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reactive.Subjects;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S7): live updates on Silo's own events socket (<see cref="SiloLive"/>, <see cref="SiloEventsSocket"/>), against a fake of
/// Silo's realtime API on localhost (<see cref="FakeSiloEvents"/>): the ticket only in the subprotocol, a new one every handshake, the
/// lifetime's end dialled again at once and anything else later each time, a session Silo ends or live updates that are off ending it,
/// frames into the app's UserDataChanged and LibraryChanged for the right Guids, and what it can't read a quiet reload.
/// </summary>
public sealed class SiloLiveTests : IDisposable
{
	private static readonly Guid User = Guid.Parse("5a1f0000-0000-4000-8000-000000000007");
	private const string Profile = "prof-a";
	private const string Film = "movie-tmdb-603";
	private static readonly Guid FilmId = SiloIds.Compat(SiloIdKind.Item, Film);

	private readonly FakeSiloEvents _fake = new();
	private readonly Subject<IOutboundWebSocketMessage> _stream = new();
	private readonly ConcurrentQueue<IOutboundWebSocketMessage> _messages = new();
	private readonly CoreListLogger<SiloLive> _log = new();
	private readonly ConcurrentQueue<TimeSpan> _waits = new();
	private readonly SiloSessions _sessions = new(null, null, null);
	private SiloLive? _live;

	public SiloLiveTests() => _stream.Subscribe(_messages.Enqueue);

	public void Dispose()
	{
		_live?.Dispose();
		_fake.Dispose();
	}

	private IReadOnlyList<UserItemDataDto> Changes => [.. _messages.OfType<UserDataChangedMessage>().SelectMany(x => x.Data?.UserDataList ?? [])];

	private int QuietReloads => _messages.OfType<UserDataChangedMessage>().Count(x => x.Data?.UserDataList is { Count: 0 });

	private IReadOnlyList<LibraryChangedMessage> Libraries => [.. _messages.OfType<LibraryChangedMessage>()];

	private async Task<SiloLive> StartAsync(Action<SiloLive>? tune = null, TimeSpan? shortestLifetime = null)
	{
		var target = new SiloLiveTarget(HomeCache.FileKey(_fake.Url, User), _fake.Url, Profile, User);
		await _sessions.KeepAsync(_fake.Url, User, new SiloKept { SiloUrl = _fake.Url, AccessToken = "fake-access-" + Guid.NewGuid().ToString("N"), ProfileId = Profile }, null, remember: false);
		var live = new SiloLive(_stream, _log)
		{
			TargetNow = () => target,
			HostOf = t => new SiloLive.SessionsHost(_sessions, t),
			Soon = TimeSpan.FromMilliseconds(20),
			ProgressQuiet = TimeSpan.FromMilliseconds(1500),
			CatalogWindow = TimeSpan.FromMilliseconds(300),
			ReloadEvery = TimeSpan.Zero,
		};
		// the fake ends a connection the moment a test says: a lifetime of any length counts here unless the test says otherwise
		live.CreateSocket = (host, listener) => new SiloEventsSocket(host, listener, _log) { Delay = RecordWait, Jitter = () => 0.5, ShortestLifetime = shortestLifetime ?? TimeSpan.Zero };
		tune?.Invoke(live);
		_live = live;
		live.Reconcile();
		return live;
	}

	// the socket's waits are recorded and kept short
	private Task RecordWait(TimeSpan wait, CancellationToken ct)
	{
		_waits.Enqueue(wait);
		return Task.Delay(TimeSpan.FromMilliseconds(30), ct);
	}

	internal static async Task Until(Func<bool> condition, string what, int milliseconds = 10_000)
	{
		var clock = Stopwatch.StartNew();
		while (!condition())
		{
			if (clock.ElapsedMilliseconds > milliseconds)
			{
				Assert.Fail("timed out waiting: " + what);
			}

			await Task.Delay(20);
		}
	}

	[Fact]
	public async Task AWatchlistFrame_MarksTheTitleAtOnce_AndOneWithoutTheFlag_IsReadForIt()
	{
		// 1.12 (Silo extras, B6): an add or removal in Silo's own apps (or another Nixie) shows on this one's cards, Home's row and the library
		var heard = new ConcurrentQueue<(Guid Id, bool On)>();
		const string Other = "movie-tmdb-949";
		_fake.Items[Other] = FakeSiloEvents.Film(Other, watchlist: true);
		_fake.Items[Film] = FakeSiloEvents.Film(Film, favorite: true, watchlist: true);
		await StartAsync(live => live.WatchlistHeard = (id, on) => heard.Enqueue((id, on)));
		await Until(() => _fake.Open == 1, "the socket");

		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Film, "watchlist", inWatchlist: true));
		await Until(() => heard.Count == 1, "the frame's mark");
		Assert.Equal((FilmId, true), heard.Single());
		Assert.False(_fake.Reads.ContainsKey(Film)); // the frame said it: nothing read

		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Other, "watchlist")); // no flag: the title's state says
		await Until(() => heard.Count == 2, "the read's mark");
		Assert.Equal((SiloIds.Compat(SiloIdKind.Item, Other), true), heard.Last());
		Assert.Equal(1, _fake.Reads[Other]);

		await _fake.SendAsync(FakeSiloEvents.UserState("prof-other", Film, "watchlist", inWatchlist: false)); // another profile's: never this one's
		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Film, "favorite", favorite: true));
		await Until(() => Changes.Any(x => x.ItemId == FilmId), "the next frame");
		Assert.DoesNotContain(heard, x => x is { Id: var id, On: false } && id == FilmId);
	}

	[Fact]
	public async Task TheTicketGoesOnlyInTheSubprotocol_AndAMarkInAnotherAppBecomesUserDataChanged_ForItsGuid()
	{
		_fake.Items[Film] = FakeSiloEvents.Film(Film, favorite: true, position: 1620);
		await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");

		var asked = _fake.Requests.ToList();
		Assert.Equal("/api/v2/events/capabilities", asked[0].PathAndQuery);
		var ticketAsk = Assert.Single(asked, x => x.PathAndQuery == "/api/v2/events/ws-ticket");
		Assert.Equal(("POST", true, Profile), (ticketAsk.Method, ticketAsk.Bearer, ticketAsk.Profile));
		var handshake = Assert.Single(asked, x => x.PathAndQuery.StartsWith("/api/v2/events/ws?", StringComparison.Ordinal));
		var ticket = Assert.Single(_fake.Issued);
		Assert.Equal("/api/v2/events/ws?channels=user_state,catalog", handshake.PathAndQuery); // nothing else in the address
		Assert.DoesNotContain(ticket, handshake.PathAndQuery);
		Assert.Equal(["silo.events.v2", "silo.ticket." + ticket], handshake.Protocols!.Split(',', StringSplitOptions.TrimEntries));
		Assert.False(handshake.Bearer); // the ticket alone: no session token on the socket

		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Film, "favorite", favorite: true));
		await Until(() => Changes.Count == 1, "the change");
		var change = Changes[0];
		Assert.Equal(FilmId, change.ItemId);
		Assert.Equal(Guid.Parse("02c00103-db04-0000-0000-000000000000"), FilmId); // the layer's Guid of movie-tmdb-603 (SiloIdsTests' QA fixture)
		Assert.Equal((true, false, 1620L * TimeSpan.TicksPerSecond, 30d), (change.IsFavorite, change.Played, change.PlaybackPositionTicks, change.PlayedPercentage));
		Assert.Equal(User, Assert.Single(_messages.OfType<UserDataChangedMessage>()).Data!.UserId);
		Assert.Equal(1, _fake.Reads[Film]);

		// never a ticket or a token in a log line
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains(ticket, StringComparison.Ordinal) || x.Message.Contains("fake-access", StringComparison.Ordinal));
	}

	[Fact]
	public async Task TheLifetimesEnd_IsDialledAgainAtOnce_WithANewTicket()
	{
		await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		await Until(() => _fake.Accepted == 2 && _fake.Open == 1, "the socket again");
		Assert.Empty(_waits); // at once
		Assert.Equal(2, _fake.Issued.Distinct().Count());
		Assert.Equal(1, _fake.Count("/api/v2/events/capabilities")); // capabilities once a sign-in
	}

	/// <summary>
	/// 1.12.3 logs: Silo ends each connection at its lifetime (5 minutes), and each end and reconnect was two lines, about 220 a day.
	/// One that reconnects is counted, the count logged once an hour; the first connection still says so.
	/// </summary>
	[Fact]
	public async Task ALifetimesEnd_ThatReconnects_IsCounted_AndTheCountIsLoggedOnceAnHour()
	{
		var clock = new ManualClock();
		await StartAsync(live => live.CreateSocket = (host, listener) =>
			new SiloEventsSocket(host, listener, _log) { Delay = RecordWait, Jitter = () => 0.5, ShortestLifetime = TimeSpan.Zero, Time = clock });
		await Until(() => _fake.Open == 1, "the socket");
		for (var n = 2; n <= 4; n++)
		{
			clock.Advance(TimeSpan.FromMinutes(5));
			await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
			await Until(() => _fake.Accepted == n && QuietReloads == n - 1, $"connection {n}");
		}

		Assert.Single(_log.Entries, x => x.Message == "[silo] live updates: connected");
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("the socket closed", StringComparison.Ordinal));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("renewed", StringComparison.Ordinal));
		Assert.Empty(_waits); // each at once, as before

		clock.Advance(TimeSpan.FromMinutes(45)); // an hour since the socket started
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		await Until(() => _fake.Accepted == 5 && QuietReloads == 4, "connection 5");
		var count = Assert.Single(_log.Entries, x => x.Message.Contains("renewed the connection", StringComparison.Ordinal));
		Assert.Equal("[silo] live updates: Silo renewed the connection 4 time(s) in the last 60 min (each at its lifetime's end, connected again at once)", count.Message);
		Assert.Equal(LogLevel.Information, count.Level);

		clock.Advance(TimeSpan.FromMinutes(5));
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		await Until(() => _fake.Accepted == 6 && QuietReloads == 5, "connection 6");
		Assert.Single(_log.Entries, x => x.Message.Contains("renewed the connection", StringComparison.Ordinal)); // the next hour's, later
		Assert.Single(_log.Entries, x => x.Message == "[silo] live updates: connected");
	}

	// the socket on a clock the test moves (how long a connection lasted is read from it)
	private Task<SiloLive> StartOnAsync(ManualClock clock) => StartAsync(live => live.CreateSocket = (host, listener) =>
		new SiloEventsSocket(host, listener, _log) { Delay = RecordWait, Jitter = () => 0.5, ShortestLifetime = TimeSpan.Zero, Time = clock });

	/// <summary>
	/// 1.12.3 (the logs review's Minor 2): a "lifetime's end" well short of the lifetime (here 20 s of 300) is no routine renewal: said at
	/// once, with how long it lasted, and the reconnect says "connected", so a storm of them shows in the log as it happens, not in the
	/// hour's count. It is still dialled again at once.
	/// </summary>
	[Fact]
	public async Task ALifetimesEnd_ShortOfTheLifetime_IsSaidAtOnce_NotCounted()
	{
		var clock = new ManualClock();
		await StartOnAsync(clock);
		await Until(() => _fake.Open == 1, "the socket");
		for (var n = 2; n <= 3; n++)
		{
			clock.Advance(TimeSpan.FromSeconds(20));
			await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
			await Until(() => _fake.Accepted == n && QuietReloads == n - 1, $"connection {n}");
		}

		await Until(() => _log.Entries.Count(x => x.Message == "[silo] live updates: connected") == 3, "each reconnect's line");
		Assert.Equal(2, _log.Entries.Count(x => x.Message == "[silo] live updates: the socket closed (closed 4003 lifetime_ended) after 20 s, short of its lifetime; again at once"));
		Assert.Empty(_waits); // at once, as before

		clock.Advance(TimeSpan.FromHours(1)); // an hour on: the next renewal's count has none of them
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		await Until(() => _fake.Accepted == 4 && QuietReloads == 3, "connection 4");
		var count = Assert.Single(_log.Entries, x => x.Message.Contains("renewed the connection", StringComparison.Ordinal));
		Assert.StartsWith("[silo] live updates: Silo renewed the connection 1 time(s) in the last ", count.Message);
	}

	/// <summary>1.12.3 (the logs review's Minor 2): a ticket naming a short lifetime: an end near it (here 38 s of 40) is a renewal, counted.</summary>
	[Fact]
	public async Task ALifetimesEnd_NearAShortLifetime_IsARenewal()
	{
		_fake.MaxConnectionSeconds = 40;
		var clock = new ManualClock();
		await StartOnAsync(clock);
		await Until(() => _fake.Open == 1, "the socket");

		clock.Advance(TimeSpan.FromSeconds(38));
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		await Until(() => _fake.Accepted == 2 && QuietReloads == 1, "connection 2");

		Assert.Single(_log.Entries, x => x.Message == "[silo] live updates: connected");
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("the socket closed", StringComparison.Ordinal));
		Assert.True(SiloEventsSocket.IsRenewal(TimeSpan.FromSeconds(60), 300));
		Assert.True(SiloEventsSocket.IsRenewal(TimeSpan.FromSeconds(36), 40));
		Assert.False(SiloEventsSocket.IsRenewal(TimeSpan.FromSeconds(59), 300));
		Assert.False(SiloEventsSocket.IsRenewal(TimeSpan.FromSeconds(30), 0)); // no lifetime named: a minute at least
	}

	/// <summary>1.12.3 logs: a lifetime's end whose reconnect fails is logged at once, with the failure, and waited out as before.</summary>
	[Fact]
	public async Task ALifetimesEnd_WhoseReconnectFails_IsLoggedAtOnce()
	{
		var clock = new ManualClock();
		await StartOnAsync(clock);
		await Until(() => _fake.Open == 1, "the socket");
		_fake.HandshakeStatus = 401;

		clock.Advance(TimeSpan.FromMinutes(5)); // the connection lived its lifetime
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");

		await Until(() => _log.Entries.Any(x => x.Message.Contains("handshake refused", StringComparison.Ordinal)), "the failure");
		Assert.Contains(_log.Entries, x => x.Message == "[silo] live updates: the socket closed (closed 4003 lifetime_ended) at its lifetime's end, and dialling again failed");
		Assert.Contains(_log.Entries, x => x.Message.StartsWith("[silo] live updates: the socket closed (handshake refused", StringComparison.Ordinal)
			&& x.Message.EndsWith("again in about 1 s", StringComparison.Ordinal));
		await Until(() => _waits.Count >= 1, "the wait");
		Assert.Equal(1, _waits.First().TotalSeconds, 6);

		_fake.HandshakeStatus = 0;
		await Until(() => _fake.Open == 1, "the socket again");
		await Until(() => _log.Entries.Count(x => x.Message == "[silo] live updates: connected") == 2, "its connected line"); // after a failure: said
	}

	/// <summary>1.12.3 logs: a lifetime's end whose new ticket fails is logged at once too.</summary>
	[Fact]
	public async Task ALifetimesEnd_WhoseNewTicketFails_IsLoggedAtOnce()
	{
		var clock = new ManualClock();
		await StartOnAsync(clock);
		await Until(() => _fake.Open == 1, "the socket");
		_fake.TicketStatus = 503;

		clock.Advance(TimeSpan.FromMinutes(5)); // the connection lived its lifetime
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");

		await Until(() => _log.Entries.Any(x => x.Message.Contains("its new ticket failed", StringComparison.Ordinal)), "the failure");
		var line = Assert.Single(_log.Entries, x => x.Message.Contains("its new ticket failed", StringComparison.Ordinal));
		Assert.StartsWith("[silo] live updates: the socket closed (closed 4003 lifetime_ended) at its lifetime's end, and its new ticket failed (503", line.Message);
		_fake.TicketStatus = 200;
		await Until(() => _fake.Accepted == 2 && _fake.Open == 1, "the socket again");
	}

	[Fact]
	public async Task EveryReconnect_EvenAtOnce_IsAQuietReload_ForTheMarksMadeInItsGap()
	{
		await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		await Task.Delay(200);
		Assert.Equal((0, 0), (QuietReloads, Libraries.Count)); // the first connection: nothing missed
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended"); // dialled again at once
		await Until(() => _fake.Accepted == 2 && QuietReloads == 1 && Libraries.Count == 1, "the reconnect's quiet reloads");
		Assert.Empty(_waits);
	}

	// a host whose budget holds a pause: the order of its waits and its tickets
	private sealed class OrderedHost(ISiloEventsHost inner, SiloBudget budget, ConcurrentQueue<string> order) : ISiloEventsHost
	{
		public string SiloUrl => inner.SiloUrl;

		public SiloBudget? Budget => budget;

		public Task<JsonDocument> GetAsync(string pathAndQuery, CancellationToken cancellationToken) => inner.GetAsync(pathAndQuery, cancellationToken);

		public Task<SiloEventsTicket> TicketAsync(CancellationToken cancellationToken)
		{
			order.Enqueue("ticket");
			return inner.TicketAsync(cancellationToken);
		}
	}

	[Fact]
	public async Task TheBudgetsPause_IsWaitedOutBeforeTheTicket_NotBetweenItAndTheHandshake()
	{
		var order = new ConcurrentQueue<string>();
		var budget = SiloBudget.Fresh("s7-order");
		budget.Delay = (_, _) =>
		{
			order.Enqueue("wait");
			return Task.CompletedTask;
		};
		budget.HoldFor(TimeSpan.FromMinutes(1)); // a pause a 429 asked for
		await StartAsync(live => live.HostOf = t => new OrderedHost(new SiloLive.SessionsHost(_sessions, t), budget, order));
		await Until(() => _fake.Open == 1, "the socket");
		Assert.Equal(["wait", "ticket"], order.Take(2)); // a ticket lasts 30 s: fetched once the pause is over
	}

	[Fact]
	public async Task ALifetimeOfSeconds_IsNotDialledAgainAtOnce_SoItCanNeverLoop()
	{
		await StartAsync(shortestLifetime: TimeSpan.FromSeconds(10)); // the app's: a 4003 after a connection of seconds
		for (var n = 1; n <= 3; n++)
		{
			await Until(() => _fake.Accepted == n && _fake.Open == 1, $"connection {n}");
			await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		}

		await Until(() => _waits.Count >= 3, "three waits");
		Assert.Equal([1, 2, 4], _waits.Take(3).Select(x => x.TotalSeconds)); // waits like any other end
	}

	[Fact]
	public async Task ARefusedHandshake_WaitsLongerEachTime_WithANewTicketEachTime_AndAGoodConnectionStartsOver()
	{
		_fake.HandshakeStatus = 401; // a stale ticket's answer
		await StartAsync();
		await Until(() => _waits.Count >= 5, "five waits");
		Assert.Equal([1, 2, 4, 8, 16], _waits.Take(5).Select(x => x.TotalSeconds));
		Assert.Equal(_fake.Issued.Count, _fake.Issued.Distinct().Count()); // never a ticket twice
		Assert.True(_fake.Issued.Count >= 5);
		Assert.Equal(0, _fake.Accepted);

		_fake.HandshakeStatus = 0;
		await Until(() => _fake.Open == 1, "the socket");
		var before = _waits.Count;
		await _fake.CloseAsync(SiloEventsSocket.LifetimeEnded, "lifetime_ended");
		await Until(() => _fake.Accepted == 2, "the socket again");
		Assert.Equal(before, _waits.Count); // the lifetime's end: at once, the count starts over
	}

	[Fact]
	public void TheWaits_Double_UpToAMinute_WithinTwentyPercent()
	{
		Assert.Equal([1, 2, 4, 8, 16, 32, 60, 60], Enumerable.Range(1, 8).Select(n => SiloEventsSocket.Backoff(n, 0.5).TotalSeconds));
		Assert.Equal(0.8, SiloEventsSocket.Backoff(1, 0).TotalSeconds, 6);
		Assert.Equal(72, SiloEventsSocket.Backoff(30, 1).TotalSeconds, 6);
	}

	[Fact]
	public async Task ASessionSiloRefuses_EndsTheSocket_AndNothingDialsAgain()
	{
		_fake.TicketStatus = 401;
		var live = await StartAsync();
		await Until(() => live.Socket is { Running: false }, "the end");
		await Task.Delay(300);
		Assert.Equal(1, _fake.Count("/api/v2/events/ws-ticket", "POST"));
		Assert.Equal(0, _fake.Count("/api/v2/events/ws?"));
	}

	[Fact]
	public async Task TwoSignInChangesAtOnce_TheNewerTargetWins_AndOnlyItsSocketRuns()
	{
		// the review's Minor 2: a change that read its target (A) and was slow to apply it must never undo a newer change (B)
		var key = HomeCache.FileKey(_fake.Url, User);
		await _sessions.KeepAsync(_fake.Url, User, new SiloKept { SiloUrl = _fake.Url, AccessToken = "fake-access-" + Guid.NewGuid().ToString("N"), ProfileId = Profile }, null, remember: false);
		SiloLiveTarget a = new(key, _fake.Url, "prof-a", User), b = new(key, _fake.Url, "prof-b", User);
		var truth = a;
		var calls = 0;
		using var aRead = new ManualResetEventSlim();
		using var aGoesOn = new ManualResetEventSlim();
		var live = new SiloLive(_stream, _log)
		{
			TargetNow = () =>
			{
				var seen = truth;
				if (Interlocked.Increment(ref calls) == 1)
				{
					aRead.Set(); // A has read its target...
					aGoesOn.Wait(TimeSpan.FromSeconds(10)); // ...and is slow to apply it
				}

				return seen;
			},
			HostOf = t => new SiloLive.SessionsHost(_sessions, t),
		};
		live.CreateSocket = (host, listener) => new SiloEventsSocket(host, listener, _log) { Delay = RecordWait, Jitter = () => 0.5 };
		_live = live;

		var changeA = Task.Run(live.Reconcile);
		Assert.True(aRead.Wait(TimeSpan.FromSeconds(10)));
		truth = b; // the sign-in changed again meanwhile
		var changeB = Task.Run(live.Reconcile);
		await Task.Delay(300);
		aGoesOn.Set();
		await Task.WhenAll(changeA, changeB);

		Assert.Equal(b, live.Target);
		await Until(() => _fake.Open == 1, "the newer target's socket");
		await Task.Delay(500);
		Assert.Equal(1, _fake.Open); // nothing left running unseen
	}

	[Fact]
	public async Task ClosingTheApp_ClosesTheSocket_AndNothingDialsAgain()
	{
		var live = await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		var clock = Stopwatch.StartNew();
		await live.CloseAsync();
		Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3.5), $"bounded ({clock.ElapsedMilliseconds} ms)");
		await Until(() => _fake.ClientCloses.Contains(1000), "a normal close");
		await Until(() => _fake.Open == 0, "closed");
		Assert.False(live.Running);

		live.Reconcile(); // a sign-in change after the close starts nothing
		await Task.Delay(500);
		Assert.Equal(1, _fake.Accepted);
	}

	[Fact]
	public async Task ASignInMadeAgain_AfterSiloRefusedTheSession_DialsAgain()
	{
		_fake.TicketStatus = 401;
		var live = await StartAsync();
		await Until(() => live.Socket is { Running: false }, "the end");
		await Task.Delay(300);
		Assert.Equal(1, _fake.Count("/api/v2/events/ws-ticket", "POST")); // its own end never dials again

		_fake.TicketStatus = 200;
		live.Reconcile(); // a sign-in made again (SiloSessions.Changed, the client's Initialize)
		await Until(() => _fake.Open == 1, "the socket again");
		Assert.True(live.Running);
	}

	[Theory]
	[InlineData("disabled", 200)]
	[InlineData("not_configured", 200)]
	[InlineData("available", 404)] // a Silo with no events API
	public async Task LiveUpdatesThatAreOff_EndQuietly_WithNoTicket(string state, int status)
	{
		_fake.CapsState = state;
		_fake.CapsStatus = status;
		var live = await StartAsync();
		await Until(() => live.Socket is { Running: false }, "the end");
		Assert.Equal(0, _fake.Count("/api/v2/events/ws-ticket", "POST"));
		Assert.Contains(_log.Entries, x => x.Message.Contains("live updates are off", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ATicketRefusedForNow_IsAskedAgainLater_AfterWhatSiloAskedFor()
	{
		_fake.TicketStatus = 503;
		_fake.TicketRetryAfter = 2; // longer than the first backoff (1 s)
		await StartAsync();
		await Until(() => _fake.Count("/api/v2/events/ws-ticket", "POST") >= 3, "three tickets asked");
		Assert.True(_waits.Count >= 2);
		Assert.Equal([2, 2], _waits.Take(2).Select(x => x.TotalSeconds)); // the longer of the two, once (not 2 + 1)
		_fake.TicketStatus = 200;
		await Until(() => _fake.Open == 1, "the socket");
	}

	[Fact]
	public async Task ASilo_ThatTakesNoDeclaredChannels_GetsASubscribeFrame()
	{
		_fake.Declared = false;
		await StartAsync();
		await Until(() => !_fake.ClientFrames.IsEmpty, "the subscribe frame");
		Assert.Equal("/api/v2/events/ws", _fake.Requests.Single(x => x.PathAndQuery.StartsWith("/api/v2/events/ws", StringComparison.Ordinal) && x.Method == "GET" && x.Protocols is not null).PathAndQuery);
		var frame = JsonNode.Parse(Assert.Single(_fake.ClientFrames))!;
		Assert.Equal("subscribe", (string?)frame["type"]);
		Assert.Equal(["user_state", "catalog"], frame["channels"]!.AsArray().Select(x => (string?)x));
	}

	[Fact]
	public async Task AFrameOfAnUnknownKind_IsLoggedByItsKindOnly_AndAnUnreadableOne_IsAQuietReload()
	{
		await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		await _fake.SendAsync("""{"type":"mystery","secret":"payload-xyz-1234"}""");
		await _fake.SendAsync(FakeSiloEvents.Event("downloads", "download.ready", new JsonObject { ["secret"] = "payload-xyz-1234" }));
		await Task.Delay(300);
		Assert.Empty(_messages); // nothing for the pages
		Assert.Contains(_log.Entries, x => x.Level == LogLevel.Debug && x.Message.Contains("mystery", StringComparison.Ordinal));
		Assert.DoesNotContain(_log.Entries, x => x.Message.Contains("payload-xyz", StringComparison.Ordinal));

		await _fake.SendAsync("not json {");
		await Until(() => QuietReloads == 1, "the quiet reload");
		await _fake.SendAsync(FakeSiloEvents.Event("catalog", "catalog.something.new", new JsonObject()));
		await Until(() => Libraries.Count == 1, "the catalog's quiet reload");
		Assert.Empty(Libraries[0].Data!.ItemsAdded!);
		await _fake.SendAsync(FakeSiloEvents.Event("user_state", "user_state.changed", new JsonObject { ["profile_id"] = Profile, ["content_id"] = "../../admin" }));
		await Until(() => QuietReloads == 2, "a frame with a content id that isn't one");
		Assert.Empty(_fake.Reads);
		Assert.Empty(Changes);
	}

	[Fact]
	public async Task ABurstOfCatalogChanges_IsOneLibraryChanged_WithTheirGuids_AndALibrarysOwnChange_ReadsTheViewsAgain()
	{
		var views = 0;
		await StartAsync(live => live.OnLibrariesChanged = () => Interlocked.Increment(ref views));
		await Until(() => _fake.Open == 1, "the socket");
		await _fake.SendAsync(FakeSiloEvents.Catalog("movie-tmdb-1", "added", "5"));
		await _fake.SendAsync(FakeSiloEvents.Catalog("series-tvdb-73587", "added", "5"));
		await _fake.SendAsync(FakeSiloEvents.Catalog("movie-tmdb-2", "removed"));
		await Until(() => Libraries.Count == 1, "the library message");
		await Task.Delay(500);
		var info = Assert.Single(Libraries).Data!;
		Assert.Equal(new[] { SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-1"), SiloIds.Compat(SiloIdKind.Item, "series-tvdb-73587") }.Select(x => x.ToString("N")).Order(), info.ItemsAdded!.Order());
		Assert.Equal([SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-2").ToString("N")], info.ItemsRemoved!);
		Assert.Equal([SiloIds.Compat(SiloIdKind.Library, "5").ToString("N")], info.FoldersAddedTo!);
		Assert.Empty(Changes);
		Assert.Equal(0, views); // titles alone never read the views again

		await _fake.SendAsync(FakeSiloEvents.Event("catalog", "catalog.library.changed", new JsonObject { ["library_id"] = "5" }));
		await Until(() => Libraries.Count == 2, "the library's change");
		Assert.Equal(1, views);
	}

	[Fact]
	public async Task Progress_IsReadOnceItsQuiet_OrAtOnceWhenItsPlayStopped()
	{
		_fake.Items[Film] = FakeSiloEvents.Film(Film, position: 600);
		await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		for (var i = 0; i < 6; i++) // a play elsewhere: progress every 200 ms (Silo's is 5 s; the quiet wait here 1.5 s)
		{
			await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Film, "progress"));
			await Task.Delay(200);
		}

		Assert.False(_fake.Reads.ContainsKey(Film)); // not read while it plays
		await Until(() => Changes.Count == 1, "one read once quiet");
		Assert.Equal(1, _fake.Reads[Film]);
		Assert.Equal(600L * TimeSpan.TicksPerSecond, Assert.Single(Changes).PlaybackPositionTicks);

		_fake.Items[Film] = FakeSiloEvents.Film(Film, played: true);
		var clock = Stopwatch.StartNew();
		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Film, "progress", stopped: true));
		await Until(() => Changes.Count == 2, "the stopped play's read");
		Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(1200), $"read at once, not after the quiet wait ({clock.ElapsedMilliseconds} ms)");
		Assert.Equal((true, 0L), (Changes[1].Played, Changes[1].PlaybackPositionTicks)); // out of Continue Watching
	}

	// the review's Major 1: 70 titles marked at once, their frames spread over 2 s (each read already out of the wait when the next comes)
	private async Task SendMarksAsync(int count, int first = 1000)
	{
		for (var i = 0; i < count; i++)
		{
			var film = $"movie-tmdb-{first + i}";
			_fake.Items[film] = FakeSiloEvents.Film(film, played: true);
			await _fake.SendAsync(FakeSiloEvents.UserState(Profile, film, "watched", played: true));
			await Task.Delay(30); // longer than the soon wait (20 ms here)
		}
	}

	private int ReadsMade => _fake.Reads.Values.Sum();

	[Fact]
	public async Task ABurstOfMarks_OnASlowServer_StaysCounted_UntilItsReadsFinish_ThenIsAQuietReload()
	{
		_fake.HoldReads = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var live = await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		await SendMarksAsync(70);
		await Until(() => QuietReloads >= 1, "the quiet reload past the cap");
		_fake.HoldReads.SetResult();
		await live.Settled();
		await Task.Delay(300);
		Assert.InRange(ReadsMade, 1, SiloLive.MostPendingReads); // never one per title: the queue of reads is capped too
		Assert.Equal(ReadsMade, Changes.Count);
	}

	[Fact]
	public async Task AWindowsWorthOfReads_ThenMarksAreAQuietReload_UntilTheWindowHasRoom()
	{
		var clock = DateTimeOffset.UtcNow;
		var live = await StartAsync(live => live.Now = () => clock);
		await Until(() => _fake.Open == 1, "the socket");
		await SendMarksAsync(60); // a fast server: every read finished before the next mark
		await live.Settled();
		await Until(() => QuietReloads >= 1, "the quiet reload past the window's reads");
		Assert.InRange(ReadsMade, SiloLive.MostPendingReads - 2, SiloLive.MostPendingReads);
		var before = ReadsMade;

		clock += live.ReadWindow; // the window has room again: a mark is read
		await SendMarksAsync(1, first: 5000);
		await Until(() => ReadsMade == before + 1, "the next window's read");
	}

	[Fact]
	public async Task OnceTheHoursRequestsAreSpent_AMarkAndAStop_AreAQuietReload_NotARead()
	{
		_fake.Items[Film] = FakeSiloEvents.Film(Film, played: true);
		var live = await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		var budget = SiloBudget.For(HomeCache.FileKey(_fake.Url, User)); // the account's, as SiloSessions keeps it
		while (!budget.Spent)
		{
			budget.Count();
		}

		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, Film, "watched", played: true));
		await Until(() => QuietReloads == 1, "the quiet reload");
		live.PlaybackStopped(Film);
		await Until(() => QuietReloads == 2, "the stop's quiet reload");
		await live.Settled();
		Assert.Empty(_fake.Reads);
	}

	[Fact]
	public async Task AnEpisodesMark_ReadsTheEpisodeAndItsSeries_AnotherProfilesChangesNothing()
	{
		const string episode = "episode-tvdb-73587-1-2", series = "series-tvdb-73587";
		_fake.Items[episode] = FakeSiloEvents.Film(episode, played: true);
		_fake.Items[series] = new JsonObject
		{
			["content_id"] = series, ["type"] = "series",
			["user_state"] = new JsonObject { ["played"] = false, ["is_favorite"] = false, ["unplayed_count"] = 6, ["watched_count"] = 4 },
			["user_data"] = new JsonObject { ["position_seconds"] = 120, ["played"] = false, ["watched_count"] = 4, ["unplayed_count"] = 6, ["in_progress_count"] = 1 },
		};
		await StartAsync();
		await Until(() => _fake.Open == 1, "the socket");
		await _fake.SendAsync(FakeSiloEvents.UserState("prof-other", episode, "watched", series, played: true));
		await _fake.SendAsync(FakeSiloEvents.UserState(Profile, episode, "watched", series, played: true));
		await Until(() => Changes.Count == 2, "the episode and its series");
		var byId = Changes.ToDictionary(x => x.ItemId!.Value);
		Assert.True(byId[SiloIds.Compat(SiloIdKind.Item, episode)].Played);
		var show = byId[SiloIds.Compat(SiloIdKind.Item, series)];
		Assert.Equal((6, 0L), (show.UnplayedItemCount, show.PlaybackPositionTicks)); // a series has no position of its own
		await Task.Delay(300);
		Assert.Equal(1, _fake.Reads[episode]); // the other profile's frame read nothing
	}

	[Fact]
	public async Task APlayThatStopped_ReadsTheItemAtOnce_EvenWithLiveUpdatesOff()
	{
		_fake.CapsState = "disabled";
		_fake.Items[Film] = FakeSiloEvents.Film(Film, position: 3000);
		var live = await StartAsync();
		var playback = new Mock<ISiloPlayback>();
		using var watching = live.Watch(playback.Object);
		await Until(() => live.Socket is { Running: false }, "live updates off");
		playback.Raise(x => x.Stopped += null, playback.Object, new SiloPlaybackStopped("play-1", Film));
		await Until(() => Changes.Count == 1, "the stopped play's state");
		Assert.Equal((FilmId, 3000L * TimeSpan.TicksPerSecond), (Changes[0].ItemId!.Value, Changes[0].PlaybackPositionTicks!.Value));

		watching.Dispose();
		playback.Raise(x => x.Stopped += null, playback.Object, new SiloPlaybackStopped("play-2", Film));
		await Task.Delay(300);
		Assert.Single(Changes);
	}

	[Fact]
	public void TheStateOfADetail_MapsAsJellyfinsUserData()
	{
		var film = JsonDocument.Parse(FakeSiloEvents.Film(Film, favorite: true, position: 2700).ToJsonString()).RootElement;
		var data = SiloLive.UserDataOf(Film, film)!;
		Assert.Equal((FilmId, Film, true, false, 2700L * TimeSpan.TicksPerSecond, 50d), (data.ItemId!.Value, data.Key, data.IsFavorite!.Value, data.Played!.Value, data.PlaybackPositionTicks!.Value, data.PlayedPercentage!.Value));
		Assert.Null(data.UnplayedItemCount);

		var unstarted = SiloLive.UserDataOf(Film, JsonDocument.Parse(FakeSiloEvents.Film(Film).ToJsonString()).RootElement)!;
		Assert.Equal((0L, (double?)null), (unstarted.PlaybackPositionTicks!.Value, unstarted.PlayedPercentage));

		// no viewer's state (no profile): nothing said, never a guess that clears real marks
		Assert.Null(SiloLive.UserDataOf(Film, JsonDocument.Parse("""{"content_id":"movie-tmdb-603","type":"movie"}""").RootElement));

		var season = SiloIds.Compat(SiloIdKind.Season, "season-tvdb-73587-1");
		Assert.Equal(season, SiloLive.UserDataOf("season-tvdb-73587-1", JsonDocument.Parse("""{"type":"season","user_state":{"played":false,"is_favorite":false,"unplayed_count":3}}""").RootElement)!.ItemId);
	}
}

/// <summary>
/// Nixie 1.11 (silo, S7): the socket follows the native sign-in (the app's <see cref="SiloLive"/>, with <see cref="SiloClient.LiveTarget"/>): on
/// with the native session, again for another profile, off at sign-out, at a Jellyfin sign-in and when the sign-in ended.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class SiloLiveSignInTests : IDisposable
{
	private static readonly Guid User = Guid.Parse("5a1f0000-0000-4000-8000-000000000008");
	private readonly FakeSiloEvents _fake = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-silolive-" + Guid.NewGuid().ToString("N"));

	public void Dispose()
	{
		_fake.Dispose();
		try
		{
			TestFolder.Delete(_folder); // a save may still be writing behind a test that ended
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private SiloKept Kept(string profile) => new() { SiloUrl = _fake.Url, AccessToken = "fake-access-" + Guid.NewGuid().ToString("N"), ProfileId = profile };

	[Fact]
	public async Task TheSocket_FollowsTheNativeSignIn_AProfileSwitch_SignOut_AJellyfinSignIn_AndAnEndedSignIn()
	{
		using var kind = SessionInfo.KindForTests(ServerSessionKind.Silo);
		SignInState.SignedIn();
		var stream = new Subject<IOutboundWebSocketMessage>();
		var homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), stream, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var sessions = new SiloSessions(null, null, homeCache);
		var client = new SiloClient();
		await client.Initialize(_fake.Url, new AuthenticationResult { ServerId = "silo-test", User = new UserDto { Id = User, Name = "viewer" } });
		using var live = new SiloLive(stream, client, sessions, homeCache, new CoreListLogger<SiloLive>());
		live.CreateSocket = (host, listener) => new SiloEventsSocket(host, listener) { Delay = (_, ct) => Task.Delay(30, ct) };
		homeCache.SignedIn(_fake.Url, User, "silo-test", "viewer"); // the native client's Initialize says so (S1)
		Assert.Null(live.Target); // no native session yet: nothing to listen with

		await sessions.KeepAsync(_fake.Url, User, Kept("prof-a"), null, remember: false);
		await SiloLiveTests.Until(() => _fake.Open == 1, "on with the native session");
		Assert.Equal("prof-a", _fake.Requests.Last(x => x.PathAndQuery == "/api/v2/events/ws-ticket").Profile);

		// a library's own change: S2's ForgetViews, so the top bar reads the views again
		var views = 0;
		client.UserViewsChanged += (_, _) => Interlocked.Increment(ref views);
		await _fake.SendAsync(FakeSiloEvents.Event("catalog", "catalog.library.changed", new JsonObject { ["library_id"] = "5" }));
		await SiloLiveTests.Until(() => views == 1, "the views read again");

		// another profile of the same sign-in: a new socket, its ticket the new profile's; the old one closed
		await sessions.KeepAsync(_fake.Url, User, Kept("prof-b"), null, remember: false);
		await SiloLiveTests.Until(() => _fake.Accepted == 2 && _fake.Open == 1 && _fake.ClientCloses.Count == 1, "again for the other profile");
		Assert.Equal("prof-b", _fake.Requests.Last(x => x.PathAndQuery == "/api/v2/events/ws-ticket").Profile);
		Assert.Equal(1000, _fake.ClientCloses.Single()); // a normal close

		// sign-out: off, and nothing dials again
		await sessions.SignOutAsync();
		await SiloLiveTests.Until(() => _fake.Open == 0, "off at sign-out");
		await Task.Delay(500);
		Assert.Equal(2, _fake.Accepted);
		Assert.False(live.Running);

		// Switch user (the title bar's LeaveAsync): off too, as the Jellyfin socket stops then
		await sessions.KeepAsync(_fake.Url, User, Kept("prof-a"), null, remember: false);
		await SiloLiveTests.Until(() => _fake.Accepted == 3 && _fake.Open == 1, "on again");
		await sessions.LeaveAsync();
		await SiloLiveTests.Until(() => _fake.Open == 0, "off at Switch user");
		Assert.False(live.Running);

		// a native sign-in again, then a Jellyfin one: off
		await sessions.KeepAsync(_fake.Url, User, Kept("prof-a"), null, remember: false);
		await SiloLiveTests.Until(() => _fake.Accepted == 4 && _fake.Open == 1, "on again");
		SessionInfo.Kind = ServerSessionKind.Jellyfin;
		homeCache.SignedIn(_fake.Url, Guid.NewGuid(), "jellyfin", "someone");
		await SiloLiveTests.Until(() => _fake.Open == 0, "off at a Jellyfin sign-in");
		Assert.Null(live.Target);
		Assert.Null(sessions.Describe(HomeCache.FileKey(_fake.Url, User))); // 1.10's rule: another sign-in ended the run's native session

		// native once more (its session kept first, then the client's Initialize), then the sign-in ends (SignInState): off
		SessionInfo.Kind = ServerSessionKind.Silo;
		await sessions.KeepAsync(_fake.Url, User, Kept("prof-a"), null, remember: false);
		homeCache.SignedIn(_fake.Url, User, "silo-test", "viewer");
		await SiloLiveTests.Until(() => _fake.Accepted == 5 && _fake.Open == 1, "on with the native sign-in");
		try
		{
			Assert.True(SignInState.MarkEnded());
			await SiloLiveTests.Until(() => _fake.Open == 0, "off when the sign-in ended");
		}
		finally
		{
			SignInState.SignedIn();
		}
	}

	[Fact]
	public async Task AJellyfinSignIn_StartsNothing()
	{
		using var kind = SessionInfo.KindForTests(ServerSessionKind.Jellyfin);
		var stream = new Subject<IOutboundWebSocketMessage>();
		var homeCache = new HomeCache(Path.Combine(_folder, "HomeCache"), stream, new CoreListLogger<HomeCache>(), TimeProvider.System);
		var sessions = new SiloSessions(null, null, homeCache);
		var client = new SiloClient();
		await client.Initialize(_fake.Url, new AuthenticationResult { User = new UserDto { Id = User, Name = "viewer" } });
		using var live = new SiloLive(stream, client, sessions, homeCache);
		await sessions.KeepAsync(_fake.Url, User, Kept("prof-a"), null, remember: false); // a 1.10 session kept beside a Jellyfin sign-in
		homeCache.SignedIn(_fake.Url, User, null, "viewer");
		await Task.Delay(300);
		Assert.Null(live.Target);
		Assert.Empty(_fake.Requests);
	}
}
