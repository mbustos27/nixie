using System.Collections.Concurrent;
using System.Net;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Relay;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Tests;

/// <summary>
/// After 1.23.11 (docs/WATCH-TOGETHER.md, "Both sides"): two PCs, each with its party, its library and its player, over the relay's room and over a direct
/// link; and one of them against a Nixie 1.23. The first real use is the first test: the friend had no player open when the host pressed play.
/// </summary>
[Collection("DirectLinkStatics")]
public sealed class WatchPartyTests : IDisposable
{
	private static readonly WatchTitleRef Film = new(false, "tmdb:603,imdb:tt0133093");
	private static readonly RelayTiming Quick = new() { Idle = TimeSpan.FromSeconds(20), Retry = TimeSpan.FromMilliseconds(400), LongestRetry = TimeSpan.FromMilliseconds(400) };

	private readonly WatchRelayTests.Room _room = new();
	private readonly List<Pc> _pcs = [];

	public void Dispose()
	{
		foreach (var pc in _pcs)
		{
			pc.Party?.Dispose();
			pc.Session.Dispose();
		}
	}

	/// <summary>An episode as many of a Silo server's are: no id of its own, its show's, and its numbers.</summary>
	private static WatchTitleRef Episode(int number, string show = "tvdb:81189") => new(true, null, show, 2, number);

	private sealed class Player(WatchTitleRef? title) : IWatchPlayer
	{
		private DateTimeOffset _at = DateTimeOffset.UtcNow;
		private TimeSpan _pos;

		public ConcurrentQueue<string> Log { get; } = [];

		public bool Paused { get; private set; }

		public double Speed { get; private set; } = 1;

		public WatchTitleRef? Title { get; set; } = title;

		public string? TitleKey => Title?.Key;

		public string? Name { get; set; } = "The film";

		public bool Loading { get; set; }

		public event Action<WatchMove>? Moved;

		public TimeSpan Position
		{
			get => Paused || Loading ? _pos : _pos + (DateTimeOffset.UtcNow - _at) * Speed;
			set => (_pos, _at) = (value, DateTimeOffset.UtcNow);
		}

		public Task SeekAsync(TimeSpan position)
		{
			Log.Enqueue("seek");
			Position = position;
			return Task.CompletedTask;
		}

		public Task SetPausedAsync(bool paused)
		{
			Log.Enqueue(paused ? "pause" : "play");
			Slow?.Invoke();
			Position = Position;
			Paused = paused;
			return Task.CompletedTask;
		}

		public Task SetSpeedAsync(double speed)
		{
			Position = Position;
			Speed = speed;
			return Task.CompletedTask;
		}

		/// <summary>What happens while the player does what it was told.</summary>
		public Action? Slow { get; set; }

		/// <summary>The person's own press: the player has it, then says so.</summary>
		public void Press(bool paused)
		{
			Position = Position;
			Paused = paused;
			Moved?.Invoke(new WatchMove(paused));
		}

		public void Seek(TimeSpan to)
		{
			Position = to;
			Moved?.Invoke(new WatchMove(Position: to));
		}
	}

	/// <summary>One library: which titles it has. A look can be held back, as a slow server's is.</summary>
	private sealed class Library : IWatchTitles
	{
		public Func<WatchTitleRef, bool> Has { get; set; } = _ => true;

		public Func<WatchTitleRef, Task>? Wait { get; set; }

		public ConcurrentQueue<WatchTitleRef> Asked { get; } = [];

		public ConcurrentQueue<TitleLookup> Answers { get; } = [];

		/// <summary>It can't be looked in before a sign-in to Silo too.</summary>
		public Func<bool> Needs { get; set; } = () => false;

		public string NoAnswerFrom => Needs() ? "age limit" : "";

		public Task<FoundTitle?> FindAsync(WatchTitleRef title, CancellationToken cancellationToken = default) => Task.FromResult<FoundTitle?>(null);

		public Task OpenAsync(FoundTitle found) => Task.CompletedTask;

		public async Task<(FoundTitle? Found, TitleLookup Why)> LookAsync(WatchTitleRef title, CancellationToken cancellationToken = default)
		{
			Asked.Enqueue(title);
			if (Wait is { } wait)
			{
				await wait(title);
			}

			if (Answers.TryDequeue(out var why))
			{
				return (null, why);
			}

			if (Needs())
			{
				return (null, TitleLookup.NeedsSilo);
			}

			return !Has(title) ? (null, TitleLookup.NotHere) : (new FoundTitle(title.IsEpisode
				? new BaseItemDto { Type = BaseItemDto_Type.Episode, SeriesName = "The Show", ParentIndexNumber = title.Season, IndexNumber = title.Episode }
				: new BaseItemDto { Type = BaseItemDto_Type.Movie, Name = "The film" }, title.Season, title.Episode), TitleLookup.Found);
		}
	}

	private sealed class Pc : IWatchStarter, ILogger<WatchTogetherSession>, ILogger<WatchParty>
	{
		public required WatchTogetherSession Session { get; set; }

		public WatchParty? Party { get; set; }

		public Library Library { get; } = new();

		public Player? Player => Session.Player as Player;

		public ConcurrentQueue<(string? Name, TimeSpan At, bool Paused)> Started { get; } = [];

		public ConcurrentQueue<string> Log { get; } = [];

		public ConcurrentQueue<PartyView> Views { get; } = [];

		public bool BusyWithOther { get; set; }

		/// <summary>The app's player as a start leaves it: the title asked for, still loading or not.</summary>
		public bool OpensLoading { get; set; }

		/// <summary>And which title it has isn't read yet.</summary>
		public bool OpensUnread { get; set; }

		public bool CanStart { get; set; } = true;

		/// <summary>The app has the start, and nothing is opened yet.</summary>
		public Task Reads { get; set; } = Task.CompletedTask;

		/// <summary>The app is still opening its player page.</summary>
		public Task PageOpens { get; set; } = Task.CompletedTask;

		public async Task<bool> StartAsync(FoundTitle title, TimeSpan position, bool paused, Func<bool> still)
		{
			Started.Enqueue((WatchTitle.NameOf(title.Item), position, paused));
			await Reads;
			if (!still())
			{
				return false;
			}

			await PageOpens;
			if (!CanStart)
			{
				return false;
			}

			var last = Library.Asked.Last();
			BusyWithOther = false;
			// where this profile left it, not where the party is: the party's place must win
			Session.Player = new Player(OpensUnread ? null : last) { Position = TimeSpan.FromMinutes(3), Loading = OpensLoading || OpensUnread, Name = WatchTitle.NameOf(title.Item) };
			if (paused && Session.Player is { } held)
			{
				await held.SetPausedAsync(true);
			}

			return true;
		}

		/// <summary>The person presses play here.</summary>
		public Player Play(WatchTitleRef title, double minute = 0)
		{
			var player = new Player(title) { Position = TimeSpan.FromMinutes(minute) };
			Session.Player = player;
			return player;
		}

		public string Line => Party!.Now.Line;

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;


		void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Log.Enqueue($"{logLevel}: {formatter(state, exception)}");
	}

	private Pc Make(WatchTogetherSession? session = null)
	{
		var pc = new Pc { Session = null! };
		pc.Session = session ?? new WatchTogetherSession(timer: false, log: pc) { Relay = _room.Relay(timing: Quick) };
		(pc.Session.HoldGap, pc.Session.HoldLeast) = (TimeSpan.Zero, TimeSpan.Zero);
		pc.Party = new WatchParty(pc.Session, pc.Library, pc, pc) { OwnNext = TimeSpan.FromMilliseconds(200), LeftAfter = TimeSpan.FromMilliseconds(200) };
		pc.Party.Changed += () => pc.Views.Enqueue(pc.Party.Now);
		_pcs.Add(pc);
		return pc;
	}

	/// <summary>Sam invites, Bob joins: connected, and nothing plays on either PC.</summary>
	private async Task<(Pc Sam, Pc Bob)> Together(bool relay = true)
	{
		var (sam, bob) = (Make(), Make());
		if (relay)
		{
			Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
			Assert.Null(await bob.Session.JoinAsync(sam.Session.InviteCode, "Bob", knownHost: "Sam"));
		}
		else
		{
			var code = sam.Session.Host("127.0.0.1", 0, "Sam", IPAddress.Loopback);
			Assert.Null(await bob.Session.JoinAsync(code, "Bob", knownHost: "Sam"));
		}

		await Until(() => sam.Party!.Now.Stage == PartyStage.WaitingForTitle && bob.Party!.Now.Stage == PartyStage.WaitingForTitle && bob.Session.HasClock, sam, bob);
		return (sam, bob);
	}

	private static Task Until(Func<bool> done, params Pc[] pcs) => WatchRelayTests.Until(done, [.. pcs.Select(p => p.Session)]);

	private static async Task Ticking(TimeSpan time, params Pc[] pcs)
	{
		for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed < time;)
		{
			foreach (var pc in pcs)
			{
				pc.Session.Tick();
			}

			await Task.Delay(20);
		}
	}

	private static bool Near(Pc a, Pc b) => a.Player is { } x && b.Player is { } y && Math.Abs((x.Position - y.Position).TotalSeconds) < 1.5;

	private static async Task InStep(Pc leads, Pc follows)
	{
		await Until(() => follows.Session.InStep && Near(leads, follows) && follows.Player!.Paused == leads.Player!.Paused && !leads.Session.IsHolding, leads, follows);
	}

	// ---- pressing play is enough

	[Theory]
	[InlineData(true, true, false)]
	[InlineData(true, true, true)]
	[InlineData(true, false, false)] // the one who joined presses play first
	[InlineData(false, true, true)]
	[InlineData(false, false, true)]
	public async Task Pressing_play_starts_it_on_the_other_PC_too_where_no_player_was_open(bool relay, bool hostStarts, bool episode)
	{
		var (sam, bob) = await Together(relay);
		Assert.Equal(("Waiting for Bob to start something.", "Waiting for Sam to start something."), (sam.Line, bob.Line));
		var (leads, follows) = hostStarts ? (sam, bob) : (bob, sam);
		Assert.Null(follows.Session.Player);

		leads.Play(episode ? Episode(5) : Film, minute: 40);
		await InStep(leads, follows);

		var start = Assert.Single(follows.Started);
		Assert.InRange(start.At.TotalMinutes, 39.9, 40.5); // at the leader's place, not where this profile left it
		Assert.InRange(follows.Player!.Position.TotalMinutes, 39.9, 40.5);
		Assert.Empty(leads.Started);
		Assert.Equal(PartyStage.Watching, follows.Party!.Now.Stage);
		Assert.StartsWith(episode ? "The Show S2 E5 · " : "The film · ", follows.Party.Now.Detail);
		await Until(() => leads.Party!.Now.Detail.EndsWith("In sync."), leads, follows);
		Assert.True(leads.Session.Leads && follows.Session.Follows);
	}

	/// <summary>Over a punched link: its datagrams are small (600 bytes) and may be lost, and its two ends may both lead.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Over_a_punched_link_it_starts_too_and_either_side_controls(bool hostStarts)
	{
		var (host, guest, _) = WatchRelayTests.Party(FluentFin.Core.Tests.Punch.NatMode.PortRestricted, null, null, TimeSpan.FromSeconds(30));
		var (sam, bob) = (Make(host), Make(guest));
		await WatchRelayTests.ExchangeAsync(host, guest);
		await Until(() => bob.Party!.Now.Stage == PartyStage.WaitingForTitle && guest.HasClock, sam, bob);
		var (leads, follows) = hostStarts ? (sam, bob) : (bob, sam);
		leads.Play(Episode(5, "tmdb:12345678,imdb:tt12345678,tvdb:12345678"), minute: 40);
		await InStep(leads, follows);
		follows.Player!.Press(paused: true);
		await Until(() => leads.Player!.Paused, sam, bob);
		leads.Player!.Press(paused: false);
		await Until(() => !follows.Player.Paused, sam, bob);
	}

	[Fact]
	public async Task A_leader_who_stops_while_the_title_is_opening_here_is_not_pulled_back_by_it()
	{
		var (sam, bob) = await Together();
		var page = new TaskCompletionSource();
		bob.PageOpens = page.Task;
		sam.Play(Film);
		await Until(() => bob.Started.Count == 1, sam, bob);
		sam.Session.Player = null;
		await Until(() => !bob.Session.Follows, sam, bob);
		page.SetResult(); // the film opens here after all: the party did that, not Bob
		await Until(() => bob.Player is not null, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(400), sam, bob);
		Assert.False(bob.Session.Leads);
		Assert.Empty(sam.Started);

		bob.Play(Episode(1)); // and this is Bob
		await InStep(bob, sam);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task The_speed_is_what_it_was_when_the_party_is_over_whoever_led(bool hostLeads)
	{
		var (sam, bob) = await Together();
		var (leads, follows) = hostLeads ? (sam, bob) : (bob, sam);
		var player = leads.Play(Film, minute: 10);
		await InStep(leads, follows);
		await player.SetSpeedAsync(1.5);
		await Until(() => follows.Player!.Speed > 1.4, sam, bob);
		follows.Party!.Leave();
		await Until(() => follows.Player!.Speed == 1);
		Assert.Equal(1.5, player.Speed);
	}

	[Fact]
	public async Task The_next_episode_follows_and_a_player_that_goes_on_by_itself_is_not_started_twice()
	{
		var (sam, bob) = await Together();
		var player = sam.Play(Episode(5));
		await InStep(sam, bob);

		// Sam's player goes on by itself: a moment with no title, then the next one
		(player.Title, player.Loading) = (null, true);
		await Ticking(TimeSpan.FromMilliseconds(200), sam, bob);
		(player.Title, player.Loading, player.Position) = (Episode(6), false, TimeSpan.Zero);
		bob.BusyWithOther = true; // whatever the app says of an episode watched together: this is its next
		await Until(() => bob.Started.Count == 2, sam, bob);
		await InStep(sam, bob);
		Assert.Equal("The Show S2 E6", bob.Started.Last().Name);

		// and now Bob's own player gets there first
		player.Title = Episode(7);
		bob.Player!.Title = Episode(7);
		await Until(() => bob.Session.InStep && bob.Session.Want!.Key.Contains(";7"), sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(500), sam, bob);
		Assert.Equal(2, bob.Started.Count);
	}

	[Fact]
	public async Task A_film_opened_while_the_leader_is_between_two_episodes_is_not_replaced_without_a_press()
	{
		var (sam, bob) = await Together();
		var player = sam.Play(Episode(5));
		await InStep(sam, bob);
		(player.Title, player.Loading) = (null, true);
		await Ticking(TimeSpan.FromMilliseconds(200), sam, bob);
		var own = bob.Play(new WatchTitleRef(false, "tmdb:1")); // Bob opens something of his own meanwhile
		bob.BusyWithOther = true;
		await Ticking(TimeSpan.FromMilliseconds(200), sam, bob);
		(player.Title, player.Loading, player.Position) = (Episode(6), false, TimeSpan.Zero);
		await Until(() => bob.Party!.Now.Stage == PartyStage.AskToSwitch, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(400), sam, bob);
		Assert.Single(bob.Started);
		Assert.Same(own, bob.Player);
		await bob.Party!.ActAsync();
		await InStep(sam, bob);
	}

	[Fact]
	public async Task A_friend_already_at_the_same_title_just_follows()
	{
		var (sam, bob) = await Together();
		bob.BusyWithOther = true;
		bob.Session.Leave(null);
		await Until(() => !sam.Session.IsActive, sam);
		bob.Play(new WatchTitleRef(false, "imdb:tt0133093"), minute: 5); // the other server knows one id of it
		sam.Play(Film, minute: 40);
		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		Assert.Null(await bob.Session.JoinAsync(sam.Session.InviteCode, "Bob", knownHost: "Sam"));
		await InStep(sam, bob);
		Assert.True(sam.Session.Leads);
		Assert.Empty(bob.Started);
	}

	[Fact]
	public async Task Somebody_watching_something_else_is_asked_once_and_nothing_is_replaced_without_a_press()
	{
		var (sam, bob) = await Together();
		var other = bob.Play(new WatchTitleRef(false, "tmdb:1"));
		bob.Session.Leave(null);
		await Until(() => !sam.Session.IsActive, sam);
		bob.BusyWithOther = true;
		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		Assert.Null(await bob.Session.JoinAsync(sam.Session.InviteCode, "Bob", knownHost: "Sam"));
		sam.Play(Film, minute: 10);
		await Until(() => bob.Party!.Now.Stage == PartyStage.AskToSwitch, sam, bob);
		Assert.Equal(("Sam started The film.", WatchParty.WatchToo), (bob.Line, bob.Party!.Now.Action));
		await Ticking(TimeSpan.FromMilliseconds(400), sam, bob);
		Assert.Empty(bob.Started);
		Assert.Empty(other.Log);
		Assert.False(sam.Player!.Paused); // and Sam doesn't wait for the answer

		await Task.WhenAll(bob.Party.ActAsync(), bob.Party.ActAsync()); // a double press
		await InStep(sam, bob);
		Assert.Single(bob.Started);
		Assert.Equal("", bob.Party.Now.Action);
	}

	[Fact]
	public async Task A_title_that_is_not_here_is_said_and_never_named_and_the_next_one_is_followed()
	{
		var (sam, bob) = await Together();
		bob.Library.Has = title => title != Film;
		sam.Play(Film);
		await Until(() => bob.Party!.Now.Stage == PartyStage.TitleMissing && sam.Party!.Now.Detail.Contains("isn't available"), sam, bob);
		Assert.Equal("Sam is watching something that isn't available here.", bob.Line);
		Assert.DoesNotContain(bob.Views, v => (v.Line + v.Detail).Contains("The film"));
		await Until(() => !sam.Player!.Paused, sam, bob);
		Assert.True(bob.Session.IsActive);

		sam.Play(new WatchTitleRef(false, "tmdb:2"));
		await InStep(sam, bob);
		Assert.Single(bob.Started);
	}

	[Fact]
	public async Task A_library_that_is_not_read_yet_is_asked_again_and_the_leader_is_not_paused_for_it()
	{
		var (sam, bob) = await Together();
		bob.Party!.LookAgain = TimeSpan.FromMilliseconds(100);
		bob.Library.Answers.Enqueue(TitleLookup.NotRead);
		bob.Library.Answers.Enqueue(TitleLookup.NoAnswer);
		sam.Play(Film);
		await InStep(sam, bob);
		Assert.Equal(3, bob.Library.Asked.Count);
		Assert.Contains(bob.Views, v => v.Detail.Contains("tries again"));
	}

	/// <summary>Bob's player takes a moment to pause, and Sam's next title is heard of in that moment: it was taken for one Bob was in already, never looked for, and he "left" it.</summary>
	[Fact]
	public async Task A_next_title_that_comes_while_the_last_one_is_still_worked_on_is_started_too()
	{
		var (sam, bob) = await Together();
		sam.Play(Film);
		await InStep(sam, bob);
		var came = false;
		bob.Player!.Slow = () =>
		{
			if (!came)
			{
				sam.Play(Episode(5));
				came = SpinWait.SpinUntil(() =>
				{
					sam.Session.Tick();
					return bob.Session.Want?.Ref == Episode(5);
				}, TimeSpan.FromSeconds(10));
			}
		};
		((Player)sam.Session.Player!).Press(paused: true);
		await Until(() => came, sam, bob);
		await InStep(sam, bob);
		Assert.Equal(["The film", "The Show S2 E5"], bob.Started.Select(s => s.Name));
	}

	/// <summary>Through Silo's Jellyfin address with no Silo session: the bar says what to do, the log says it once, and the title starts once they have.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)] // the side that led first
	public async Task A_library_that_needs_a_silo_sign_in_says_so_and_starts_the_title_after_it(bool ledFirst)
	{
		var (sam, bob) = await Together();
		var (first, second) = ledFirst ? (bob, sam) : (sam, bob);
		first.Play(Film);
		await InStep(first, second);
		var before = bob.Library.Asked.Count;

		bob.Party!.LookAgain = TimeSpan.FromMilliseconds(100);
		var needs = true;
		bob.Library.Needs = () => needs;
		if (ledFirst)
		{
			(bob.Session.Player, sam.Session.Player) = (null, null); // both are done with it
			await Until(() => sam.Party!.Now.Stage == PartyStage.WaitingForTitle && bob.Party.Now.Stage == PartyStage.WaitingForTitle, sam, bob);
		}

		sam.Play(Episode(5));
		await Until(() => bob.Library.Asked.Count >= before + 4, sam, bob);
		Assert.Equal(("Sam is watching something.", "Nixie can't look for it here until you sign in to Silo too, in Settings."), (bob.Line, bob.Party.Now.Detail));
		Assert.Single(bob.Log, x => x.Contains("NeedsSilo (age limit)"));
		await Until(() => sam.Party!.Now.Detail.EndsWith("It isn't available to Bob."), sam, bob);

		needs = false;
		await InStep(sam, bob);
		Assert.Equal(PartyStage.Watching, bob.Party.Now.Stage);
	}

	[Fact]
	public async Task A_leader_who_changes_titles_quickly_and_a_late_answer_start_only_the_last_one()
	{
		var (sam, bob) = await Together();
		var slow = new TaskCompletionSource();
		bob.Library.Wait = title => title == Film ? slow.Task : Task.CompletedTask;
		var player = sam.Play(Film);
		await Until(() => bob.Library.Asked.Count == 1, sam, bob);
		player.Title = new WatchTitleRef(false, "tmdb:2");
		await Until(() => bob.Library.Asked.Count == 2, sam, bob);
		slow.SetResult(); // the server's answer for the first, when it is no longer the title
		await InStep(sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(200), sam, bob);
		Assert.Single(bob.Started);
		Assert.Equal("tmdb:2", bob.Player!.TitleKey);
	}

	[Fact]
	public async Task A_switch_of_profile_while_the_title_is_looked_for_starts_nothing()
	{
		var (sam, bob) = await Together();
		bob.Session.Leave(null);
		await Until(() => !sam.Session.IsActive, sam);
		var who = "one";
		bob.Session.Identity = () => who;
		var slow = new TaskCompletionSource();
		bob.Library.Wait = _ => slow.Task;
		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		Assert.Null(await bob.Session.JoinAsync(sam.Session.InviteCode, "Bob", knownHost: "Sam"));
		sam.Play(Film);
		await Until(() => bob.Library.Asked.Count == 1, sam, bob);
		who = "a child";
		slow.SetResult(); // before the party's next step has seen the switch
		await bob.Party!.Working;
		Assert.Empty(bob.Started);
		await Until(() => bob.Party.Now.Stage == PartyStage.Ended, bob);
		Assert.Contains("switched server or user", bob.Line);
	}

	[Fact]
	public async Task When_the_leader_stops_the_film_goes_on_and_either_may_start_the_next()
	{
		var (sam, bob) = await Together();
		sam.Play(Film);
		await InStep(sam, bob);
		sam.Session.Player = null;
		await Until(() => bob.Party!.Now.Stage == PartyStage.WaitingForTitle, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.False(bob.Player!.Paused);
		Assert.Empty(sam.Started); // the film Bob still has open is not something he started
		Assert.False(bob.Session.Leads);

		bob.Play(Episode(1));
		await InStep(bob, sam);
		Assert.True(bob.Session.Leads);
		Assert.Single(sam.Started);
	}

	[Fact]
	public async Task Somebody_who_leaves_the_title_is_not_pulled_back_and_can_come_back_with_a_press()
	{
		var (sam, bob) = await Together();
		var player = sam.Play(Episode(5));
		await InStep(sam, bob);
		bob.Session.Player = null;
		await Until(() => bob.Party!.Now.Action == WatchParty.WatchToo && sam.Party!.Now.Detail.EndsWith("Bob isn't watching it."), sam, bob);
		player.Title = Episode(6);
		await Until(() => bob.Library.Asked.Count == 2 && bob.Party!.Now.Action == WatchParty.WatchToo, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.Single(bob.Started);
		await bob.Party!.ActAsync();
		await InStep(sam, bob);
		Assert.Equal(2, bob.Started.Count);
	}

	[Fact]
	public async Task Both_pressing_play_at_once_agree_on_the_hosts_and_the_other_is_asked()
	{
		var (sam, bob) = await Together();
		sam.Play(Film);
		bob.Play(new WatchTitleRef(false, "tmdb:2"));
		bob.BusyWithOther = true;
		sam.Session.Tick();
		bob.Session.Tick(); // both lead, neither having heard the other
		await Until(() => sam.Session.Leads && bob.Session.Follows && bob.Party!.Now.Stage == PartyStage.AskToSwitch, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.True(sam.Session.Leads && bob.Session.Follows);
		Assert.Empty(sam.Started);
		Assert.Empty(bob.Started);
	}

	[Fact]
	public async Task A_title_that_cannot_be_started_is_said_with_a_way_to_try_again()
	{
		var (sam, bob) = await Together();
		bob.CanStart = false;
		sam.Play(Film);
		await Until(() => bob.Party!.Now.Action == WatchParty.TryAgain, sam, bob);
		Assert.Equal("Nixie couldn't start The film.", bob.Line);
		bob.CanStart = true;
		await bob.Party!.ActAsync();
		await InStep(sam, bob);
	}

	// ---- either side pauses, plays and seeks

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task The_one_who_follows_pauses_plays_and_seeks_and_both_go_along_with_no_echo(bool relay)
	{
		var (sam, bob) = await Together(relay);
		sam.Play(Film, minute: 20);
		await InStep(sam, bob);

		bob.Player!.Press(paused: true);
		await Until(() => sam.Player!.Paused && sam.Line == "Bob paused." && bob.Line == "You paused.", sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(400), sam, bob);
		Assert.True(sam.Player!.Paused && bob.Player.Paused); // nothing undoes it
		Assert.True(sam.Session.Leads);

		bob.Player.Press(paused: false);
		bob.Player.Seek(TimeSpan.FromMinutes(50)); // two things before the leader has done the first
		await Until(() => !sam.Player.Paused && sam.Player.Position.TotalMinutes > 49, sam, bob);
		await InStep(sam, bob);
		var (samDid, bobDid) = (sam.Player.Log.Count, bob.Player.Log.Count);
		await Ticking(TimeSpan.FromMilliseconds(600), sam, bob);
		Assert.Equal((samDid, bobDid), (sam.Player.Log.Count, bob.Player.Log.Count)); // no back and forth

		sam.Player.Press(paused: true);
		await Until(() => bob.Player.Paused && bob.Line == "Sam paused." && sam.Line == "You paused.", sam, bob);
		sam.Player.Press(paused: false);
		await Until(() => !bob.Player.Paused && bob.Line == "Sam pressed play.", sam, bob);
	}

	// ---- waiting for each other

	[Fact]
	public async Task The_leaders_video_waits_for_a_side_that_loads_and_goes_on_with_it()
	{
		var (sam, bob) = await Together();
		bob.OpensLoading = true;
		sam.Play(Film, minute: 10);
		await Until(() => sam.Party!.Now is { Stage: PartyStage.Holding, Line: "Waiting for Bob to load." } && sam.Player!.Paused && bob.Party!.Now.Stage == PartyStage.Holding, sam, bob);
		bob.Player!.Loading = false;
		await Until(() => !sam.Player!.Paused && !bob.Player.Paused, sam, bob);
		await InStep(sam, bob);

		// and the other way round: the leader's own stream runs dry
		sam.Player!.Loading = true;
		await Until(() => bob.Player.Paused && bob.Line == "Waiting for Sam to load.", sam, bob);
		sam.Player.Loading = false;
		await Until(() => !bob.Player.Paused, sam, bob);
		Assert.DoesNotContain(bob.Views, v => v.Line == "Sam paused."); // nobody did
	}

	[Fact]
	public async Task The_wait_has_an_end_and_the_leaders_own_play_ends_it_too()
	{
		var (sam, bob) = await Together();
		sam.Session.HoldMost = TimeSpan.FromMilliseconds(300);
		bob.OpensLoading = true;
		sam.Play(Film);
		await Until(() => sam.Session.IsHolding, sam, bob);
		await Until(() => !sam.Session.IsHolding, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.False(sam.Player!.Paused); // and not again for the same load

		bob.Player!.Loading = false;
		await InStep(sam, bob);
		sam.Session.HoldMost = TimeSpan.FromMinutes(1);
		bob.Player.Loading = true;
		await Until(() => sam.Session.IsHolding, sam, bob);
		sam.Player.Press(paused: false);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.False(sam.Player.Paused);
	}

	[Fact]
	public async Task A_party_that_ends_while_a_video_waits_lets_it_play_on()
	{
		var (sam, bob) = await Together();
		bob.OpensLoading = true;
		sam.Play(Film);
		await Until(() => sam.Session.IsHolding, sam, bob);
		bob.Party!.Leave();
		await Until(() => !sam.Session.IsActive && !sam.Player!.Paused, sam);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task A_leader_that_keeps_loading_is_waited_for_so_long_or_until_the_person_here_presses_play(bool presses)
	{
		var (sam, bob) = await Together();
		sam.Play(Film, minute: 10);
		await InStep(sam, bob);
		bob.Session.HoldMost = presses ? TimeSpan.FromMinutes(1) : TimeSpan.FromMilliseconds(400);
		sam.Player!.Loading = true; // and stays so: the stream is lost
		await Until(() => bob.Player!.Paused && bob.Line == "Waiting for Sam to load.", sam, bob);
		if (presses)
		{
			bob.Player!.Press(paused: false);
		}

		await Until(() => !bob.Player!.Paused && bob.Line == "Sam is still loading.", sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(600), sam, bob);
		Assert.False(bob.Player!.Paused); // and not paused again for the same load

		// a pause and a play in between: both go along, and the same load isn't waited for once more
		bob.Player.Press(paused: true);
		await Until(() => sam.Player.Paused, sam, bob);
		sam.Player.Loading = false; // a paused player says nothing of its stream
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.True(bob.Player.Paused && sam.Player.Paused);
		sam.Player.Loading = true;
		bob.Player.Press(paused: false);
		await Until(() => !sam.Player.Paused, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(600), sam, bob);
		Assert.False(bob.Player.Paused);

		sam.Player.Loading = false;
		await Until(() => !bob.Line.EndsWith("loading."), sam, bob);
		await InStep(sam, bob);
		Assert.Equal(PartyStage.Watching, bob.Party!.Now.Stage);
	}

	[Theory]
	[InlineData("stops")]
	[InlineData("leaves")]
	[InlineData("is left")]
	[InlineData("drops")]
	public async Task A_video_paused_only_for_a_leader_that_loads_plays_on_when_the_leader(string goes)
	{
		var (sam, bob) = await Together();
		sam.Play(Film, minute: 10);
		await InStep(sam, bob);
		sam.Player!.Loading = true;
		await Until(() => bob.Player!.Paused, sam, bob);
		switch (goes)
		{
			case "stops":
				sam.Session.Player = null;
				break;
			case "leaves":
				sam.Party!.Leave();
				break;
			case "is left":
				bob.Party!.Leave();
				break;
			default:
				bob.Session.SilentAfter = TimeSpan.FromMilliseconds(100);
				await Until(() => bob.Session.IsReconnecting, bob); // Sam's Nixie says nothing more
				bob.Session.HoldMost = TimeSpan.FromMilliseconds(300);
				await Until(() => !bob.Player!.Paused, bob);
				return;
		}

		await Until(() => !bob.Player!.Paused, sam, bob);
	}

	[Fact]
	public async Task A_video_started_paused_for_a_side_that_loads_plays_on_when_the_leader_gives_up()
	{
		var (sam, bob) = await Together();
		bob.OpensLoading = true;
		sam.Play(Film).Loading = true;
		await Until(() => bob.Player is { Paused: true }, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(200), sam, bob);
		sam.Session.Player = null;
		await Until(() => !bob.Player!.Paused, sam, bob);
	}

	[Fact]
	public async Task A_pause_somebody_pressed_stays_when_the_leader_stops()
	{
		var (sam, bob) = await Together();
		sam.Play(Film, minute: 10);
		await InStep(sam, bob);
		sam.Player!.Loading = true;
		await Until(() => bob.Player!.Paused, sam, bob);
		sam.Player.Loading = false;
		sam.Player.Press(paused: true);
		await Until(() => bob.Line == "Paused." || bob.Line == "Sam paused.", sam, bob);
		sam.Session.Player = null;
		await Until(() => !bob.Session.Follows, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.True(bob.Player!.Paused);
	}

	[Fact]
	public async Task The_speed_is_what_it_was_when_the_leader_stops_and_the_party_goes_on()
	{
		var (sam, bob) = await Together();
		sam.Play(Film, minute: 10);
		await InStep(sam, bob);
		await sam.Player!.SetSpeedAsync(1.5);
		await Until(() => bob.Player!.Speed > 1.4, sam, bob);
		sam.Session.Player = null;
		await Until(() => bob.Player!.Speed == 1, sam, bob);
		Assert.True(bob.Session.IsActive);
	}

	// ---- a start called off, and two leads at once

	[Theory]
	[InlineData("leaves")]
	[InlineData("the party ends")]
	[InlineData("another title")]
	[InlineData("another profile")]
	public async Task A_start_under_way_opens_nothing_once_it_has_lost_its_reason(string why)
	{
		var who = "one";
		var (sam, bob) = (Make(), Make());
		bob.Session.Identity = () => who;
		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		Assert.Null(await bob.Session.JoinAsync(sam.Session.InviteCode, "Bob", knownHost: "Sam"));
		var reads = new TaskCompletionSource();
		bob.Reads = reads.Task;
		var player = sam.Play(Film);
		await Until(() => bob.Started.Count == 1, sam, bob);
		switch (why)
		{
			case "leaves":
				bob.Party!.Leave();
				break;
			case "the party ends":
				sam.Party!.Leave();
				await Until(() => !bob.Session.IsActive, bob);
				break;
			case "another title":
				bob.Library.Has = title => title == Film;
				player.Title = new WatchTitleRef(false, "tmdb:2");
				await Until(() => bob.Library.Asked.Count == 2, sam, bob);
				break;
			default:
				who = "a child"; // before the party's next step has seen it
				break;
		}

		reads.SetResult();
		await bob.Party!.Working;
		await Task.Delay(100);
		Assert.Null(bob.Session.Player);
	}

	[Fact]
	public async Task Closing_the_player_while_the_title_opens_is_leaving_it_and_the_next_one_does_not_open()
	{
		var (sam, bob) = await Together();
		bob.OpensUnread = true;
		sam.Play(Episode(5));
		await Until(() => bob.Player is not null && bob.Party!.Now.Stage == PartyStage.Starting, sam, bob);
		bob.Session.Player = null; // Back, on the loading screen
		await Until(() => bob.Party!.Now.Action == WatchParty.WatchToo && sam.Party!.Now.Detail.EndsWith("Bob isn't watching it."), sam, bob);
		sam.Player!.Title = Episode(6);
		await Until(() => bob.Library.Asked.Count == 2 && bob.Party!.Now.Action == WatchParty.WatchToo, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(300), sam, bob);
		Assert.Single(bob.Started);
	}

	[Fact]
	public async Task A_player_that_is_slow_to_say_what_it_went_on_to_is_not_opened_over()
	{
		var (sam, bob) = await Together();
		sam.Play(Episode(5));
		await InStep(sam, bob);
		(bob.Player!.Title, bob.Player.Loading) = (null, true); // its own next episode, being read
		sam.Player!.Title = Episode(6);
		await Until(() => bob.Library.Asked.Count == 2, sam, bob);
		await Ticking(TimeSpan.FromMilliseconds(600), sam, bob); // three times what it has with nothing opening
		Assert.Single(bob.Started);
		(bob.Player.Title, bob.Player.Loading) = (Episode(6), false);
		await InStep(sam, bob);
		Assert.Single(bob.Started);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task When_both_start_and_one_backs_out_unheard_the_others_is_followed(bool hostStays)
	{
		var (sam, bob) = await Together();
		var (stays, goes) = hostStays ? (sam, bob) : (bob, sam);
		await Until(() => new[] { sam, bob }.All(pc => pc.Log.Any(l => l.Contains("speaks version 2"))), sam, bob);
		_room.Loses = true;
		stays.Play(Film);
		goes.Play(new WatchTitleRef(false, "tmdb:2"));
		sam.Session.Tick();
		bob.Session.Tick();
		Assert.True(sam.Session.Leads && bob.Session.Leads);
		goes.Session.Player = null;
		goes.Session.Tick();
		_room.Loses = false;
		await InStep(stays, goes);
		Assert.True(stays.Session.Leads && goes.Session.Follows);
	}

	// ---- a drop, and the end

	[Fact]
	public async Task A_short_drop_is_said_on_both_sides_and_the_party_goes_on_by_itself()
	{
		var (sam, bob) = await Together();
		sam.Play(Film, minute: 10);
		await InStep(sam, bob);
		_room.DropAll();
		await Until(() => sam.Views.Any(v => v.Line == "Reconnecting to Bob.") && bob.Views.Any(v => v.Line == "Reconnecting to Sam."), sam, bob);
		await Until(() => sam.Party!.Now.Stage == PartyStage.Watching && bob.Party!.Now.Stage == PartyStage.Watching, sam, bob);
		sam.Player!.Press(paused: true);
		await Until(() => bob.Player!.Paused, sam, bob);
		Assert.Single(bob.Started);
		Assert.Contains(bob.Log, l => l.Contains("reconnected after"));
	}

	[Fact]
	public async Task The_end_says_why_on_both_sides_for_a_moment()
	{
		var (sam, bob) = await Together();
		sam.Party!.EndedFor = bob.Party!.EndedFor = TimeSpan.FromMilliseconds(300);
		bob.Party.Leave();
		Assert.Equal((PartyStage.Ended, "You left the watch party.", false), (bob.Party.Now.Stage, bob.Line, bob.Party.Now.CanLeave));
		await Until(() => sam.Party.Now.Stage == PartyStage.Ended, sam);
		Assert.Equal("The watch party ended: Bob left.", sam.Line);
		await Until(() => sam.Party.Now == PartyView.None && bob.Party.Now == PartyView.None);
	}

	[Fact]
	public void The_inviting_side_has_the_bar_from_the_invite_on()
	{
		var sam = Make();
		Assert.Equal(PartyView.None, sam.Party!.Now);
		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		Assert.Equal(new PartyView(PartyStage.Inviting, "Bob", "Waiting for Bob to join…", PartyText.RoomNeeds, "", true), sam.Party.Now);
		sam.Party.Leave();
		Assert.Equal(PartyStage.Ended, sam.Party.Now.Stage);
	}

	// ---- an older Nixie on the other side: only what 1.23 sent and understood

	[Fact]
	public async Task A_host_on_1_23_leads_as_it_did_and_the_bar_says_what_it_cannot_do()
	{
		var bob = Make();
		var invite = WatchInvite.CreateRoom("Sam", DateTimeOffset.UtcNow);
		using var old = _room.Relay(timing: Quick).Host(invite.Secret, "Sam");
		var heard = new ConcurrentQueue<string>();
		old.Heard += (type, _) => heard.Enqueue(type);
		Assert.Null(await bob.Session.JoinAsync(invite.ToCode(), "Bob", knownHost: "Sam"));
		await Until(() => bob.Session.IsConnected, bob);
		var position = TimeSpan.FromMinutes(10);
		Task Says(bool paused) => old.SendStateAsync(new LinkState(position.Ticks, paused, 1, "tmdb:603,imdb:tt0133093", DateTimeOffset.UtcNow.UtcTicks));
		await Says(paused: true);
		await Until(() => bob.Session.InStep && bob.Player!.Paused, bob); // a film by its IMDb id is started for them too
		Assert.Equal(new WatchTitleRef(false, "imdb:tt0133093"), bob.Library.Asked.Single());
		Assert.True(bob.Session.FriendIsOlder);
		Assert.Contains("only Sam can pause", bob.Party!.Now.Detail);

		bob.Player!.Press(paused: false); // an older host can't be asked: its word stands, as in 1.23
		await Until(() => bob.Player.Paused, bob);
		Assert.DoesNotContain("do", heard);
		Assert.Contains("ping", heard);
	}

	[Fact]
	public async Task A_friend_on_1_23_follows_as_it_did_and_the_host_never_waits_for_it()
	{
		var sam = Make();
		sam.Session.OlderAfter = TimeSpan.FromMilliseconds(200);
		Assert.Null(sam.Session.HostRoom("Sam", with: "Bob"));
		var invite = WatchInvite.TryParse(sam.Session.InviteCode)!;
		using var old = _room.Relay(timing: Quick).Guest(invite.Secret, "Bob", TimeSpan.FromSeconds(30));
		var states = new ConcurrentQueue<LinkState>();
		old.HostState += states.Enqueue;
		old.Start();
		await Until(() => sam.Session.IsConnected, sam);
		sam.Play(Film, minute: 10);
		await Until(() => states.Any(s => s.TitleId == Film.Key && !s.Paused && s.PositionTicks > 0) && sam.Session.FriendIsOlder, sam);
		Assert.Contains("Bob's Nixie is older", sam.Party!.Now.Detail);
		sam.Player!.Press(paused: true);
		await Until(() => states.Last().Paused, sam);
		sam.Session.Player = null;
		await Until(() => states.Last() is { TitleId: null, Paused: true }, sam);
	}

	// ---- the wire and the log

	[Fact]
	public void A_state_keeps_the_five_fields_1_23_reads_and_a_hostile_one_brings_nothing_in()
	{
		static LinkState? Read(string json) => LinkWire.ReadState(LinkWire.Read(json)!.Value.Body);
		var state = new LinkState(5, true, 1.5, "tmdb:1", 7) { Version = 2, Epoch = 3, Title = Episode(5).ToText(), Hold = LinkHold.Waiting, Ack = 9 };
		Assert.Equal(state, Read(LinkWire.State(state)));
		Assert.Equal("""{"t":"state","pos":5,"paused":true,"speed":1.5,"title":"tmdb:1","at":7}""", LinkWire.State(new LinkState(5, true, 1.5, "tmdb:1", 7)));
		var unnamed = state with { Title = null, TitleId = null, Unnamed = true };
		Assert.Equal(unnamed, Read(LinkWire.State(unnamed)));
		// the longest a title can be still fits a punched link's datagram
		var longest = new WatchTitleRef(true, "tmdb:12345678901234567890,imdb:tt12345678901234567,tvdb:1", "tmdb:12345678901234567890,imdb:tt12345678901234567,tvdb:1", 9999, 99999);
		Assert.InRange(LinkWire.State(state with { TitleId = longest.Key, Title = longest.ToText(), PositionTicks = LinkWire.MaxPositionTicks, AtTicks = LinkWire.MaxClockTicks }).Length, 1, 560);

		const string five = "\"t\":\"state\",\"pos\":5,\"paused\":true,\"speed\":1,\"title\":null,\"at\":7";
		Assert.Equal(0, Read("{" + five + ",\"v\":2,\"e\":99999999999}")!.Version); // a lead nobody could follow
		Assert.Equal(0, Read("{" + five + ",\"v\":\"2\",\"e\":1}")!.Version);
		Assert.Null(Read("{" + five + ",\"v\":2,\"e\":1,\"ref\":\"m;<b>\"}")!.Title);
		Assert.Equal((0L, LinkHold.None), (Read("{" + five + ",\"v\":2,\"e\":1,\"k\":-1,\"h\":7}")!.Ack, Read("{" + five + ",\"v\":2,\"e\":1,\"h\":7}")!.Hold));

		static LinkDo? Do(string json) => LinkWords.ReadDo(LinkWire.Read(json)!.Value.Body);
		var ask = new LinkDo(4, 3, false, 12, 7);
		Assert.Equal(ask, Do(LinkWords.Do(ask)));
		Assert.Null(Do("""{"t":"do","n":1,"e":1,"at":7}"""));
		Assert.Null(Do("""{"t":"do","n":0,"e":1,"at":7,"paused":true}"""));
		Assert.Null(Do("""{"t":"do","n":1,"e":1,"at":-7,"paused":true}"""));
		Assert.Null(Do("""{"t":"do","n":1,"e":1,"at":7,"pos":999999999999999999}"""));
		static LinkMe? Me(string json) => LinkWords.ReadMe(LinkWire.Read(json)!.Value.Body);
		var me = new LinkMe(2, PartyPlace.Loading, 3, TimeSpan.FromMilliseconds(-1200));
		Assert.Equal(me, Me(LinkWords.Me(me)));
		Assert.Equal(new LinkMe(2, PartyPlace.None, 0, TimeSpan.Zero), Me("""{"t":"me","v":2,"e":0,"w":"later","d":-9223372036854775808}"""));
		Assert.Null(Me("""{"t":"me","v":0,"e":0}"""));
	}

	[Fact]
	public void The_same_episode_is_known_by_its_show_and_a_film_is_never_an_episode()
	{
		Assert.True(Episode(5).IsSame(new WatchTitleRef(true, "tmdb:9", "imdb:tt1,tvdb:81189", 2, 5)));
		Assert.False(Episode(5).IsSame(Episode(6)));
		Assert.False(Episode(5).IsSame(Episode(5, "tvdb:2")));
		Assert.False(new WatchTitleRef(true, null, "tvdb:1").IsSame(new WatchTitleRef(true, null, "tvdb:1"))); // no number: no telling which
		Assert.False(new WatchTitleRef(true, "tmdb:603").IsSame(Film));
		Assert.False(Film.IsSame(null));
	}

	[Fact]
	public async Task The_log_says_what_happened_and_names_nobody_and_nothing()
	{
		var (sam, bob) = await Together();
		sam.Play(Film, minute: 10);
		await InStep(sam, bob);
		bob.Player!.Press(paused: true);
		await Until(() => sam.Player!.Paused, sam, bob);
		bob.Session.Leave(PartyText.Removed("Sam"));
		await Until(() => !sam.Session.IsActive, sam);
		foreach (var part in new[] { "connected through the relay as the guest", "speaks version 2", "the friend started something and leads", "the friend's film: Found", "started the friend's title here: True", "brought into step", "paused by this side", "over (Guest, was connected)" })
		{
			Assert.Contains(bob.Log, l => l.StartsWith("Information: [watch party]") && l.Contains(part));
		}

		Assert.Contains(sam.Log, l => l.Contains("paused by the friend"));
		Assert.All(sam.Log.Concat(bob.Log), l => Assert.DoesNotMatch("Sam|Bob|603|tt0133093|The film|relay\\.invalid", l));
	}
}
