using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;
using static FluentFin.Core.Tests.Journal.Events;

namespace FluentFin.Core.Tests;

/// <summary>
/// sg-cw: a Continue Watching that keeps up with the player. Home is made by the player's Back before the player is left, so it
/// asked the server before the backend's Stopped report had reached it, and a play that put an item in Continue Watching (or
/// took it out) showed only after R. <see cref="RecentPlays"/> now shows a play the moment it ends, and the server's answers
/// once it has it (read again while it has not caught up).
/// </summary>
public sealed class RecentPlaysTests : IDisposable
{
	static RecentPlaysTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private const string Server = "https://jellyfin.example";
	private static readonly Guid User = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
	private static readonly long Runtime = 45 * Minute;

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<ILocalSettingsService> _settings = new();
	private readonly Subject<IOutboundWebSocketMessage> _socket = new();
	private readonly Subject<BridgeEvent> _events = new();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "fluentfin-rewatch-test-" + Guid.NewGuid().ToString("N"));
	private readonly ManualClock _clock = new();
	private readonly HomeCache _cache;
	private readonly RecentPlays _plays;
	private readonly Dictionary<Guid, BaseItemDto> _server = [];
	private int _resumeAsks;
	private int _nextUpAsks;
	private Func<BaseItemDto[]> _resume = () => [];
	private Func<BaseItemDto[]> _nextUp = () => [];

	public RecentPlaysTests()
	{
		_cache = new HomeCache(_folder, _socket, new CoreListLogger<HomeCache>(), _clock);
		_client.SetupGet(x => x.BaseUrl).Returns(Server);
		_client.SetupGet(x => x.UserId).Returns(User);
		_client.Setup(x => x.GetUserViews()).ReturnsAsync([]);
		_client.Setup(x => x.GetContinueWatching()).ReturnsAsync(() => { Interlocked.Increment(ref _resumeAsks); return new BaseItemDtoQueryResult { Items = [.. _resume()] }; });
		_client.Setup(x => x.GetNextUp()).ReturnsAsync(() => { Interlocked.Increment(ref _nextUpAsks); return new BaseItemDtoQueryResult { Items = [.. _nextUp()] }; });
		_client.Setup(x => x.GetItem(It.IsAny<Guid>())).ReturnsAsync((Guid id) => _server.TryGetValue(id, out var dto) ? Copy(dto) : null);
		_client.Setup(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>())).ReturnsAsync(true);
		_settings.Setup(x => x.ReadSetting(ContinueWatchingRules.HideAfterDays.Name, It.IsAny<int>())).Returns(0);
		_reads = _client.As<IHomeReads>();
		_plays = new RecentPlays(_events, _client.Object, _clock, ui: null) { CatchUpRetries = [TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(30)] };
	}

	public void Dispose()
	{
		_plays.Dispose();
		_cache.Dispose();
		if (Directory.Exists(_folder))
		{
			TestFolder.Delete(_folder); // a save may still be writing behind a test that ended
		}
	}

	private async Task<HomeViewModel> Home(RecentPlays? plays = null)
	{
		var home = new HomeViewModel(_client.Object, _socket, new GlobalCommands(Mock.Of<INavigationServiceCore>(), _client.Object, Mock.Of<INavigationViewServiceCore>(),
			Mock.Of<Settings.ISettings>()), _cache, _settings.Object, _clock, plays ?? _plays);
		await home.OnNavigatedTo(null!);
		return home;
	}

	private static BaseItemDto Episode(string name, int index, bool played = false, long position = 0) => new()
	{
		Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Episode, SeriesName = "Iron Lighthouses", ParentIndexNumber = 1, IndexNumber = index,
		RunTimeTicks = Runtime,
		UserData = new UserItemDataDto { Played = played, PlaybackPositionTicks = position, PlayedPercentage = position > 0 ? 100.0 * position / Runtime : null },
	};

	private static BaseItemDto Copy(BaseItemDto dto, long? position = null, bool? played = null) => new()
	{
		Id = dto.Id, Name = dto.Name, Type = dto.Type, SeriesName = dto.SeriesName, ParentIndexNumber = dto.ParentIndexNumber, IndexNumber = dto.IndexNumber,
		RunTimeTicks = dto.RunTimeTicks,
		UserData = new UserItemDataDto
		{
			Played = played ?? dto.UserData?.Played, PlaybackPositionTicks = position ?? dto.UserData?.PlaybackPositionTicks,
			PlayedPercentage = (position ?? dto.UserData?.PlaybackPositionTicks) is > 0 and var p ? 100.0 * p / Runtime : null,
		},
	};

	// the backend's events of one play of the item: playing, its positions, then the end (docs/BRIDGE.md §5)
	private void Play(BaseItemDto item, string session, long to, string reason = "stopped")
	{
		_events.OnNext(State("playing", item.Id!.Value, session, Runtime));
		_events.OnNext(Position(0, Runtime));
		_events.OnNext(Position(to, Runtime));
		_events.OnNext(Ended(item.Id!.Value, reason));
	}

	private static List<string?> Names(IEnumerable<BaseItemViewModel> items) => [.. items.Select(x => x.Dto.Name)];

	private static bool Until(Func<bool> test) => SpinWait.SpinUntil(test, TimeSpan.FromSeconds(5));

	// ---- RecentPlays: the backend's events

	[Theory]
	[InlineData(20, 45, "stopped", PlayGuess.Resumable)]
	[InlineData(42, 45, "stopped", PlayGuess.Watched)]   // past 90 %
	[InlineData(1, 45, "stopped", PlayGuess.NoResumePoint)] // under 5 %
	[InlineData(2, 4, "stopped", PlayGuess.Watched)]     // a short item (under 5 minutes) is watched once started
	[InlineData(10, 45, "eof", PlayGuess.Watched)]
	public void APlay_IsGuessedAsJellyfinsDefaultRulesWould(int minutes, int runtimeMinutes, string reason, PlayGuess guess)
	{
		var play = new RecentPlay(Guid.NewGuid(), "ps", minutes * Minute, runtimeMinutes * Minute, reason, null, Server, User, _clock.GetUtcNow());
		Assert.Equal(guess, play.Guess);
		Assert.Equal(PlayGuess.Unknown, (play with { RuntimeTicks = null, EndedReason = "stopped" }).Guess);
	}

	private readonly Mock<IHomeReads> _reads;

	// Nixie 1.26: what was played to its end here counts for a show started over before the server's lists say so; a play left half way doesn't
	[Theory]
	[InlineData(43, true)]
	[InlineData(20, false)]
	public async Task APlayToTheEnd_IsSaidToBeFinishedHere(int minutes, bool finished)
	{
		var item = Episode("Pilot", 1);
		_server[item.Id!.Value] = Copy(item, played: true, position: finished ? 0 : minutes * Minute);
		Play(item, "ps-1", minutes * Minute);
		_events.OnNext(Reported(item.Id!.Value, "ps-1", "sent"));
		await _plays.CatchingUp;
		_reads.Verify(x => x.FinishedHere(It.Is<BaseItemDto>(y => y.Id == item.Id)), finished ? Times.Once() : Times.Never());
	}

	// ---- Nixie 1.26.1: a short play keeps its place, as on Silo

	private static readonly long Second = TimeSpan.FromSeconds(1).Ticks;

	// watched for so many seconds (the backend's positions), stopped, and the server's answers: its place cleared, then what is written
	private async Task<RecentPlay> ShortPlay(BaseItemDto item, int seconds, string? reason = "stopped", Action? beforeReported = null)
	{
		var id = item.Id!.Value;
		_client.Setup(x => x.SetResumePosition(id, It.IsAny<long>())).ReturnsAsync((Guid _, long at) => { _server[id] = Copy(_server[id], position: at); return true; });
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);
		_events.OnNext(State("playing", id, "ps-1", Runtime));
		for (var at = 0; at <= seconds; at += 5)
		{
			_events.OnNext(Position(at * Second, Runtime));
			_clock.Advance(TimeSpan.FromSeconds(5));
		}

		if (reason is not null)
		{
			_events.OnNext(Ended(id, reason));
		}

		_server.TryAdd(id, Copy(item, position: 0));
		beforeReported?.Invoke();
		_events.OnNext(Reported(id, "ps-1", "sent"));
		await _plays.PlacesAsync();
		await _plays.CatchingUp;
		return seen.Last(x => x.Reported);
	}

	[Fact]
	public async Task AShortPlay_TheServerCleared_KeepsItsPlace_AndHomeShowsIt()
	{
		var item = Episode("Pilot", 1);
		_resume = () => _server.TryGetValue(item.Id!.Value, out var dto) && dto.UserData!.PlaybackPositionTicks > 0 ? [Copy(dto)] : [];
		var home = await Home();

		var play = await ShortPlay(item, 65);

		_client.Verify(x => x.SetResumePosition(item.Id!.Value, 65 * Second), Times.Once());
		Assert.Equal((PlayGuess.Resumable, 65 * Second), (play.Guess, play.ServerData!.PlaybackPositionTicks));
		Assert.True(Until(() => home.ContinueItems.Count == 1), "it is not in Continue watching");
		Assert.Equal(65 * Second, home.ContinueItems[0].Dto.UserData!.PlaybackPositionTicks);
	}

	// the review of 1.26.1: a close only shuts the backend down, which reports the play with no `ended` before it
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AShortPlay_TheCloseStopped_KeepsItsPlace(bool closing)
	{
		var item = Episode("Pilot", 1);
		await ShortPlay(item, 65, reason: null, beforeReported: () =>
		{
			if (closing)
			{
				_plays.Closing();
			}
		});
		_client.Verify(x => x.SetResumePosition(item.Id!.Value, 65 * Second), closing ? Times.Once() : Times.Never());
	}

	[Fact]
	public async Task TheClose_WaitsForThePlace_NotForTheWindowsThread()
	{
		var ui = new Mock<IScheduler>(); // never runs what it is given: Windows ending the session holds the UI thread
		using var plays = new RecentPlays(_events, _client.Object, _clock, ui.Object) { CatchUpRetries = [] };
		var item = Episode("Pilot", 1);
		await ShortPlay(item, 65);
		var watch = System.Diagnostics.Stopwatch.StartNew();
		await plays.PlacesAsync();
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"{watch.ElapsedMilliseconds} ms");
		Assert.False(plays.CatchingUp.IsCompleted);
		_client.Verify(x => x.SetResumePosition(item.Id!.Value, 65 * Second), Times.AtLeastOnce());
	}

	[Theory]
	[InlineData("before the report", false)]
	[InlineData("during the read", false)]
	[InlineData("during the read, its season", false)]
	[InlineData("during the read, another one", true)]
	public async Task AMarkByHandSinceTheStop_IsNotUndoneByThePlace(string when, bool written)
	{
		var item = Episode("Pilot", 1);
		var id = item.Id!.Value;
		_server[id] = Copy(item, position: 0);
		void Mark()
		{
			if (when.EndsWith("season", StringComparison.Ordinal))
			{
				ItemUserData.SayMarked(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season }, [id]);
			}
			else
			{
				ItemUserData.SayMarked(when.EndsWith("another one", StringComparison.Ordinal) ? Episode("Second", 2) : item);
			}
		}

		var reads = 0;
		_client.Setup(x => x.GetItem(id)).ReturnsAsync(() =>
		{
			var answer = Copy(_server[id]);
			if (reads++ == 0 && when.StartsWith("during", StringComparison.Ordinal))
			{
				Mark(); // the answer was made before it
			}

			return answer;
		});
		await ShortPlay(item, 65, beforeReported: when == "before the report" ? Mark : null);
		_client.Verify(x => x.SetResumePosition(id, It.IsAny<long>()), written ? Times.Once() : Times.Never());
	}

	[Theory]
	[InlineData(1)]
	[InlineData(int.MaxValue)]
	public async Task AShortPlaysPlace_NotReadBack_IsReadAgain_AndNeverSaidToBeGone(int failures)
	{
		var item = Episode("Pilot", 1);
		var id = item.Id!.Value;
		_server[id] = Copy(item, position: 0);
		_client.Setup(x => x.GetItem(id)).ReturnsAsync(() =>
			_server[id].UserData!.PlaybackPositionTicks > 0 && failures-- > 0 ? throw new HttpRequestException("no answer") : Copy(_server[id]));
		var play = await ShortPlay(item, 65);
		var readAgain = failures < 1000;
		Assert.Equal((readAgain, readAgain ? 65 * Second : null), (play.PlaceKept, play.ServerData?.PlaybackPositionTicks));
	}

	[Theory]
	[InlineData("another device went further")]
	[InlineData("another device finished it")]
	[InlineData("opened and closed")]
	[InlineData("left for the next one")]
	[InlineData("not read")]
	[InlineData("started again")]
	public async Task AShortPlaysPlace_IsNotWritten(string why)
	{
		var item = Episode("Pilot", 1);
		var id = item.Id!.Value;
		var play = await ShortPlay(item, why == "opened and closed" ? 20 : 65, why == "left for the next one" ? "replaced" : "stopped", () =>
		{
			switch (why)
			{
				case "another device went further": _server[id] = Copy(item, position: 20 * Minute); break;
				case "another device finished it": _server[id] = Copy(item, position: 0, played: true); break;
				case "not read": _server.Remove(id); break;
				case "started again": _events.OnNext(State("playing", id, "ps-2", Runtime)); break;
			}
		});

		_client.Verify(x => x.SetResumePosition(It.IsAny<Guid>(), It.IsAny<long>()), Times.Never());
		Assert.False(play.PlaceKept);
		Assert.Equal(why == "another device went further" ? 20 * Minute : why == "not read" ? null : 0, play.ServerData?.PlaybackPositionTicks);
	}

	[Fact]
	public async Task AShortPlaysPlace_TheServerDoesntTake_IsNotSaidToBeKept()
	{
		var item = Episode("Pilot", 1);
		_server[item.Id!.Value] = Copy(item, position: 0);
		_client.Setup(x => x.GetItem(item.Id!.Value)).ReturnsAsync(Copy(item, position: 0)); // it answers the write, and drops it
		var play = await ShortPlay(item, 65);
		Assert.Equal((false, PlayGuess.NoResumePoint), (play.PlaceKept, play.Guess));
	}

	// Nixie 1.26: an episode left a moment ago, then its show started over: it isn't laid over Home's rows at its old place
	[Fact]
	public void AShowStartedOver_TakesTheLastPlaysAway_AMarkDoesnt()
	{
		Play(Episode("Pilot", 1), "ps-1", 20 * Minute);
		Assert.Single(_plays.Recent(Server, User));
		ItemUserData.PublishStartOver(Guid.NewGuid(), new UserItemDataDto { Played = true }, StartOverStep.Undone, mixed: true);
		Assert.Single(_plays.Recent(Server, User));
		ItemUserData.PublishStartOver(Guid.NewGuid(), new UserItemDataDto { Played = false }, StartOverStep.Done, mixed: false);
		Assert.Empty(_plays.Recent(Server, User));
	}

	[Fact]
	public void APlay_SaysHowLongItWasWatched_NotItsJumpsNorItsPauses() // 1.25.3
	{
		var item = Guid.NewGuid();
		var second = TimeSpan.FromSeconds(1).Ticks;
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);
		BridgeEvent At(string state, int seconds)
		{
			var e = State(state, item, "ps-1", Runtime);
			e.Data!["positionTicks"] = seconds * second;
			return e;
		}

		void After(int seconds, BridgeEvent e)
		{
			_clock.Advance(TimeSpan.FromSeconds(seconds));
			_events.OnNext(e);
		}

		After(0, State("playing", item, "ps-1", Runtime));
		After(0, Position(0, Runtime));
		After(10, Position(10 * second, Runtime));
		After(1, Position(600 * second, Runtime)); // a jump
		After(0, At("paused", 600));
		After(300, Position(60 * second, Runtime)); // back, while paused
		After(0, At("playing", 60));
		After(5, Position(65 * second, Runtime));
		After(0, Ended(item, "stopped"));
		Assert.Equal(TimeSpan.FromSeconds(16), Assert.Single(seen).Watched);
	}

	[Fact]
	public async Task AServersOwnResumeRules_AreTheGuesses()
	{
		// QA servers: an ordinary user reads /System/Configuration (200 on 10.11.11 and 12.4.0); one set to resume items of 30 s
		_client.Setup(x => x.GetConfiguration()).ReturnsAsync(new ServerConfiguration { MinResumePct = 5, MaxResumePct = 90, MinResumeDurationSeconds = 30 });
		var minute = TimeSpan.FromMinutes(1).Ticks;
		var item = Episode("Pilot", 1);
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);

		_events.OnNext(State("playing", item.Id!.Value, "ps-1", minute));
		await Task.Delay(200); // the rules are read as the play starts
		_events.OnNext(Position(minute / 2, minute));
		_events.OnNext(Ended(item.Id!.Value, "stopped"));

		Assert.Equal(PlayGuess.Resumable, Assert.Single(seen).Guess); // by Jellyfin's defaults (5 minutes) a 1-minute item is watched
		Assert.Equal(PlayGuess.Watched, (seen[0] with { Rules = null }).Guess);
	}

	[Fact]
	public void AnEndedPlay_SaysWhereItStopped_BeforeItIsReported()
	{
		var item = Episode("Pilot", 1);
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);

		Play(item, "ps-1", 20 * Minute);

		var play = Assert.Single(seen);
		Assert.Equal((item.Id!.Value, (long?)(20 * Minute), (long?)Runtime, false, PlayGuess.Resumable), (play.ItemId, play.PositionTicks, play.RuntimeTicks, play.Reported, play.Guess));
		Assert.True(play.IsOf(Server, User));
		Assert.Equal([play], _plays.Recent(Server, User));
		Assert.Empty(_plays.Recent("https://elsewhere.example", User));
		Assert.Empty(_plays.Recent(Server, Guid.NewGuid()));
	}

	[Fact]
	public async Task AReportedPlay_IsReadFromTheServer_AgainWhileTheServerDoesNotShowIt()
	{
		var item = Episode("Pilot", 1, played: true);
		// the server has not caught up at the first read (still watched, no resume point); at the next it has. 1.7.5: by the read,
		// not by a 10 ms wait the first read could miss under load (it failed about 1 run in 3 alone, fx1)
		var reads = 0;
		_client.Setup(x => x.GetItem(item.Id!.Value)).ReturnsAsync(() =>
			Interlocked.Increment(ref reads) == 1 ? Copy(item) : Copy(item, position: 20 * Minute + TimeSpan.FromSeconds(1).Ticks));
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);
		Play(item, "ps-1", 20 * Minute);

		_events.OnNext(Reported(item.Id!.Value, "ps-1", "sent"));
		await _plays.CatchingUp;

		var reported = seen.Last();
		Assert.True(reported.Reported);
		Assert.Equal(20 * Minute + TimeSpan.FromSeconds(1).Ticks, reported.ServerData!.PlaybackPositionTicks);
		_client.Verify(x => x.GetItem(item.Id!.Value), Times.Exactly(2));
	}

	[Fact]
	public async Task AServerThatNeverShowsThePlay_IsBelievedAfterTheRetries()
	{
		var item = Episode("Pilot", 1, played: true);
		_server[item.Id!.Value] = item;
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);
		Play(item, "ps-1", 20 * Minute);

		_events.OnNext(Reported(item.Id!.Value, "ps-1", "sent"));
		await _plays.CatchingUp;

		Assert.Equal([false, true], seen.Select(x => x.Reported));
		Assert.Equal(0, seen[1].ServerData!.PlaybackPositionTicks);
		_client.Verify(x => x.GetItem(item.Id!.Value), Times.Exactly(3));
	}

	[Fact]
	public async Task AReportTheServerNeverGot_IsReportedAtOnce_WithoutAsking()
	{
		var item = Episode("Pilot", 1);
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);
		Play(item, "ps-1", 20 * Minute);

		_events.OnNext(Reported(item.Id!.Value, "ps-1", "failed"));
		await _plays.CatchingUp;

		Assert.Equal([null, "failed"], seen.Select(x => x.Outcome));
		_client.Verify(x => x.GetItem(It.IsAny<Guid>()), Times.Never);
	}

	[Fact]
	public void ANewBackend_ForgetsTheOldOnesSessions()
	{
		var item = Episode("Pilot", 1);
		var seen = new List<RecentPlay>();
		using var _ = _plays.Changes.Subscribe(seen.Add);
		_events.OnNext(State("playing", item.Id!.Value, "ps-1", Runtime));
		_events.OnNext(Position(20 * Minute, Runtime));

		_events.OnNext(Hello());
		_events.OnNext(Ended(item.Id!.Value, "stopped"));
		_events.OnNext(Reported(item.Id!.Value, "ps-1", "sent"));

		Assert.Empty(seen);
	}

	[Fact]
	public async Task OnceTheServerHasThePlay_EverySurfaceShowingTheItemGetsItsUserData()
	{
		var item = Episode("Pilot", 1, played: true);
		_server[item.Id!.Value] = Copy(item, position: 20 * Minute);
		using var plays = new RecentPlays(_events, _client.Object, _clock, ImmediateScheduler.Instance);
		var published = new List<ItemUserDataChangedEventArgs>();
		void OnChanged(object? sender, ItemUserDataChangedEventArgs e)
		{
			if (e.ItemId == item.Id)
			{
				lock (published)
				{
					published.Add(e);
				}
			}
		}

		ItemUserData.Changed += OnChanged;
		try
		{
			Play(item, "ps-1", 20 * Minute);
			_events.OnNext(Reported(item.Id!.Value, "ps-1", "sent"));
			await plays.CatchingUp;
		}
		finally
		{
			ItemUserData.Changed -= OnChanged;
		}

		var e = Assert.Single(published);
		Assert.Equal((20 * Minute, false), (e.UserData.PlaybackPositionTicks, e.Failed));
	}

	// Nixie 1.26.1: in flight as the window goes; Home isn't told either. (1.26:) the server's answer about the last play came 45 ms after the window had closed; the card told of it ended Nixie in an access violation
	[Fact]
	public async Task OnceTheWindowIsGone_NoCardIsToldOfAPlay()
	{
		var item = Episode("Pilot", 1, played: true);
		_server[item.Id!.Value] = Copy(item, position: 20 * Minute);
		using var plays = new RecentPlays(_events, _client.Object, _clock, ImmediateScheduler.Instance);
		var told = 0;
		void OnChanged(object? sender, ItemUserDataChangedEventArgs e) => told += e.ItemId == item.Id ? 1 : 0;

		using var window = WindowLife.ForTest();
		var answer = new TaskCompletionSource<BaseItemDto?>();
		_client.Setup(x => x.GetItem(item.Id!.Value)).Returns(answer.Task);
		ItemUserData.Changed += OnChanged;
		try
		{
			Play(item, "ps-1", 20 * Minute);
			_events.OnNext(Reported(item.Id!.Value, "ps-1", "sent"));
			using var home = plays.Changes.Subscribe(_ => told++);
			window.Gone();
			answer.SetResult(_server[item.Id!.Value]);
			await plays.CatchingUp;
		}
		finally
		{
			ItemUserData.Changed -= OnChanged;
		}

		Assert.Equal(0, told);
	}

	// ---- Home: the play at once, then the server's answers

	[Fact]
	public async Task APlayEnded_PutsTheEpisodeAtTheFrontOfContinueWatching_AtOnce_ThoughHomeHadNoCardForIt()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true); // a show watched to the end, its first episode played again
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		var home = await Home();

		Play(pilot, "ps-1", 20 * Minute);

		Assert.True(Until(() => Names(home.ContinueItems) is ["Pilot", "Other"]), $"shown: {string.Join(", ", Names(home.ContinueItems))}");
		Assert.EndsWith("44% watched", ItemLabels.CardName(home.ContinueItems[0]));
		Assert.Equal(1, _resumeAsks); // nothing asked again yet: the backend has not reported it
	}

	[Fact]
	public async Task AnAnswerAskedBeforeTheReport_DoesNotUndoThePlay()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		var answer = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		_client.Setup(x => x.GetContinueWatching()).Returns(answer.Task); // Home's first answer, asked as the player closed
		var navigated = Home();

		Play(pilot, "ps-1", 20 * Minute);
		await Task.Delay(200);
		answer.SetResult(new BaseItemDtoQueryResult { Items = [other] }); // the server before the Stopped report
		var home = await navigated;

		Assert.True(Until(() => Names(home.ContinueItems) is ["Pilot", "Other"]), $"shown: {string.Join(", ", Names(home.ContinueItems))}");
	}

	[Fact]
	public async Task OnceReported_HomeAsksForBothRowsAgain_AndShowsTheServersAnswer()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		var home = await Home();
		Play(pilot, "ps-1", 20 * Minute);
		Assert.True(Until(() => home.ContinueItems.Count == 2));

		var stored = Copy(pilot, position: 20 * Minute + TimeSpan.FromSeconds(2).Ticks);
		_server[pilot.Id!.Value] = stored;
		_resume = () => [stored, other];
		_nextUp = () => [Episode("Second", 2, played: true)]; // the show watched again: the episode after the one played
		_events.OnNext(Reported(pilot.Id!.Value, "ps-1", "sent"));
		await _plays.CatchingUp;

		Assert.True(Until(() => home.NextUpItems.Count == 1 && home.ContinueItems.FirstOrDefault()?.Dto.UserData?.PlaybackPositionTicks == stored.UserData!.PlaybackPositionTicks),
			"the server's answer did not replace the play");
		Assert.Equal((2, 2), (_resumeAsks, _nextUpAsks));
		Assert.Equal(["Second"], Names(home.NextUpItems));
	}

	[Fact]
	public async Task AWatchedPlay_LeavesBothRowsAtOnce_AndTheNextEpisodeComesWithTheServersAnswer()
	{
		var second = Episode("Second", 2);
		var third = Episode("Third", 3);
		_server[second.Id!.Value] = second;
		_nextUp = () => [second];
		var home = await Home();
		Assert.Equal(["Second"], Names(home.NextUpItems));

		Play(second, "ps-1", 43 * Minute); // past 90 %
		Assert.True(Until(() => home.NextUpItems.Count == 0), "the episode played to its end stayed up next");

		_server[second.Id!.Value] = Copy(second, played: true, position: 0);
		_nextUp = () => [third];
		_events.OnNext(Reported(second.Id!.Value, "ps-1", "sent"));
		await _plays.CatchingUp;

		Assert.True(Until(() => Names(home.NextUpItems) is ["Third"]), $"up next: {string.Join(", ", Names(home.NextUpItems))}");
		Assert.Empty(home.ContinueItems);
	}

	[Fact]
	public async Task APlayAsAnotherUserOrOnAnotherServer_ChangesNothing()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		_client.SetupGet(x => x.UserId).Returns(Guid.NewGuid()); // the backend played as someone else
		Play(pilot, "ps-1", 20 * Minute);
		_client.SetupGet(x => x.UserId).Returns(User);

		var home = await Home();
		Play(Episode("Unseen", 9), "ps-2", 20 * Minute); // an item Home cannot find: no card

		await Task.Delay(300);
		Assert.Equal(["Other"], Names(home.ContinueItems));
	}

	[Fact]
	public async Task HomeMadeAfterThePlayEnded_ShowsItAtOnce()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		Play(pilot, "ps-1", 20 * Minute); // the player closed before Home was made (Back from the series page, then Home)

		var home = await Home();

		Assert.True(Until(() => Names(home.ContinueItems) is ["Pilot", "Other"]), $"shown: {string.Join(", ", Names(home.ContinueItems))}");
	}

	[Fact]
	public async Task RemovingAPlayedEpisode_BeforeItIsReported_DoesNotBringItBack()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		var home = await Home();
		Play(pilot, "ps-1", 20 * Minute);
		Assert.True(Until(() => home.ContinueItems.Count == 2));

		await home.RemoveFromContinueWatching(home.ContinueItems[0].Dto);
		Play(Episode("Unseen", 9), "ps-2", 20 * Minute); // anything that shows the row again: another play ends
		await Task.Delay(300);

		Assert.Equal(["Other"], Names(home.ContinueItems));
	}

	[Fact]
	public async Task ALookupThatCameLate_HasHomeAskUpNextAgain_ForItsProfileAlone() // 1.25.3
	{
		_nextUp = () => [Episode("Silo's", 1)];
		var home = await Home();
		Assert.True(Until(() => Names(home.NextUpItems) is ["Silo's"]));
		_nextUp = () => [Episode("The rewatch's", 2)];
		var asked = _nextUpAsks;
		HomeReads.SayLate(HomeCache.FileKey(Server, Guid.NewGuid()));
		await Task.Delay(200);
		Assert.Equal(asked, _nextUpAsks);

		HomeReads.SayLate(HomeCache.FileKey(Server, User));
		Assert.True(Until(() => Names(home.NextUpItems) is ["The rewatch's"]), string.Join(", ", Names(home.NextUpItems)));
	}

	// ---- the review of wip/continue-watching

	[Fact]
	public async Task APlayOfAnotherUser_ArrivingWhileHomeIsShown_ChangesNothing()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		var home = await Home();

		// played as someone else (a switch of user since), then on another server: Home is this server's and this user's
		await home.OnPlay(new RecentPlay(pilot.Id!.Value, "ps-1", 20 * Minute, Runtime, "stopped", null, Server, Guid.NewGuid(), _clock.GetUtcNow()));
		await home.OnPlay(new RecentPlay(pilot.Id!.Value, "ps-2", 20 * Minute, Runtime, "stopped", null, "https://elsewhere.example", User, _clock.GetUtcNow()));
		Assert.Equal(["Other"], Names(home.ContinueItems));

		await home.OnPlay(new RecentPlay(pilot.Id!.Value, "ps-3", 20 * Minute, Runtime, "stopped", null, Server, User, _clock.GetUtcNow()));
		Assert.Equal(["Pilot", "Other"], Names(home.ContinueItems)); // the same play as this user: shown
	}

	[Fact]
	public async Task TheServersMessageAboutAPlayedItem_EndsItsLocalUpdate()
	{
		var other = Episode("Other", 5, position: 10 * Minute);
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = pilot;
		_resume = () => [other];
		var home = await Home();
		Play(pilot, "ps-1", 20 * Minute); // a resume point by Jellyfin's rules
		Assert.True(Until(() => Names(home.ContinueItems) is ["Pilot", "Other"]));

		_socket.OnNext(Changed(pilot.Id!.Value, 0, played: true)); // the server's word: watched, no resume point (its own rules)
		Assert.True(Until(() => Names(home.ContinueItems) is ["Other"]), $"shown: {string.Join(", ", Names(home.ContinueItems))}");

		Play(Episode("Unseen", 9), "ps-2", 20 * Minute); // anything that shows the row again: another play ends
		await Task.Delay(300);
		Assert.Equal(["Other"], Names(home.ContinueItems)); // the guess does not come back over the server's word
	}

	[Fact]
	public async Task AnAnswerAskedBeforeTheServersMessage_DoesNotPutAWatchedEpisodeBackUpNext()
	{
		// the reviewer's case: Home's first answers, asked as the player closed (before the Stopped report), come after the
		// server's message about the episode just watched to its end
		var second = Episode("Second", 2);
		_server[second.Id!.Value] = second;
		var resume = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		var nextUp = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		_client.Setup(x => x.GetContinueWatching()).Returns(resume.Task);
		_client.Setup(x => x.GetNextUp()).Returns(nextUp.Task);
		var navigated = Home();

		Play(second, "ps-1", 43 * Minute); // past 90 %: watched
		await Task.Delay(200);
		_socket.OnNext(Changed(second.Id!.Value, 0, played: true));
		await Task.Delay(200);
		resume.SetResult(new BaseItemDtoQueryResult { Items = [Episode("Other", 5, position: 10 * Minute)] });
		nextUp.SetResult(new BaseItemDtoQueryResult { Items = [second] }); // the server before the Stopped report
		var home = await navigated;
		await Task.Delay(300);

		Assert.DoesNotContain("Second", Names(home.NextUpItems));
	}

	[Fact]
	public async Task APlayTheServerHas_DropsTheSeasonListsKeptForSwitching()
	{
		// Nixie 1.4.1 integration (sg-cw x season speed): a season's kept list (asked ahead or seen) holds the episode's old
		// state; once the play is the server's, the next click on that season must ask again, not show the old progress
		var season = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, Name = "Season 1" };
		var pilot = Episode("Pilot", 1, played: true);
		_server[pilot.Id!.Value] = Copy(pilot, position: 20 * Minute);
		var listsAsked = 0;
		_client.Setup(x => x.GetItems(It.Is<BaseItemDto>(p => p.Id == season.Id), It.IsAny<bool>()))
			.ReturnsAsync(() => { Interlocked.Increment(ref listsAsked); return new BaseItemDtoQueryResult { Items = [Copy(pilot)] }; });
		using var kept = new SeriesEpisodes(_client.Object, () => 0, TimeProvider.System, subscribe: true);
		using var plays = new RecentPlays(_events, _client.Object, _clock, ImmediateScheduler.Instance);
		await kept.GetList(season);
		Assert.True(kept.HasList(season.Id!.Value));

		Play(pilot, "ps-1", 20 * Minute);
		_events.OnNext(Reported(pilot.Id!.Value, "ps-1", "sent"));
		await plays.CatchingUp;

		Assert.False(kept.HasList(season.Id!.Value));
		await kept.GetList(season);
		Assert.Equal(2, listsAsked);
	}

	private static UserDataChangedMessage Changed(Guid id, long ticks, bool played = false) => new()
	{
		Data = new UserDataChangeInfo { UserDataList = [new UserItemDataDto { ItemId = id, PlaybackPositionTicks = ticks, Played = played }] },
	};
}
