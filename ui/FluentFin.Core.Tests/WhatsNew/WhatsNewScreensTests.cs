using System.Globalization;
using System.Reactive.Linq;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.ViewModels;
using FluentFin.Core.WhatsNew;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests.WhatsNew;

/// <summary>Nixie 1.21: what Shuffle, the calendar page and On your other devices do with the engines: what they ask, play and say.</summary>
[Collection(SessionInfoCollection.Name)]
public sealed class WhatsNewScreensTests : IDisposable
{
	private static readonly Guid Show = Guid.NewGuid();
	private static readonly Guid Me = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<INavigationServiceCore> _navigation = new();
	private readonly List<string> _said = [];
	private readonly string _device = SessionInfo.DeviceId;
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-whatsnew-" + Guid.NewGuid().ToString("N"));

	public WhatsNewScreensTests()
	{
		_client.SetupGet(x => x.BaseUrl).Returns("http://localhost:1");
		_client.SetupGet(x => x.UserId).Returns(Me);
		ItemUserData.Refused += Said;
	}

	public void Dispose()
	{
		ItemUserData.Refused -= Said;
		SessionInfo.DeviceId = _device;
		if (Directory.Exists(_folder))
		{
			TestFolder.Delete(_folder);
		}
	}

	private void Said(object? sender, string text) => _said.Add(text);

	private GlobalCommands Commands(MediaPlayerType player = MediaPlayerType.Mpv)
	{
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.MediaPlayer).Returns(player);
		return new(_navigation.Object, _client.Object, Mock.Of<INavigationViewServiceCore>(), settings.Object) { Pick = _ => 0 };
	}

	private static BaseItemDto Episode(int season, int number, bool watched = false, Guid? seasonId = null) => new()
	{
		Id = Guid.NewGuid(), Name = $"Part {number}", SeriesName = "Copper Mine", ParentIndexNumber = season, IndexNumber = number, SeasonId = seasonId,
		UserData = new() { Played = watched },
	};

	private void Episodes(Guid show, params BaseItemDto[] episodes) =>
		_client.Setup(x => x.GetSeriesEpisodes(show)).ReturnsAsync(new BaseItemDtoQueryResult { Items = [.. episodes] });

	private QueuePlayRequest Queued() =>
		Assert.IsType<QueuePlayRequest>(Assert.Single(_navigation.Invocations, i => i.Method.Name == nameof(INavigationServiceCore.NavigateTo)).Arguments[1]);

	private static string[] Ids(params BaseItemDto[] items) => [.. items.Select(x => BridgePlayRequest.ToBridgeId(x.Id!.Value))];

	// ---- Shuffle ---------------------------------------------------------------------------------------------------

	[Fact]
	public async Task A_show_shuffles_its_episodes_not_watched_from_the_first_of_the_queue()
	{
		BaseItemDto seen = Episode(1, 1, watched: true), two = Episode(1, 2), three = Episode(1, 3), missing = Episode(1, 4);
		missing.LocationType = BaseItemDto_LocationType.Virtual;
		Episodes(Show, seen, two, three, missing);

		await Commands().Shuffle(new() { Id = Show, Name = "Copper Mine", Type = BaseItemDto_Type.Series });

		Assert.Equal(Ids(two, three).Order(), Queued().Queue.ItemIds.Order());
		Assert.Equal(0, Queued().Queue.StartIndex);
		Assert.Empty(_said);
	}

	[Fact]
	public async Task A_season_shuffles_its_own_episodes_only()
	{
		var season = Guid.NewGuid();
		BaseItemDto other = Episode(1, 1, seasonId: Guid.NewGuid()), own = Episode(2, 1, seasonId: season);
		Episodes(Show, other, own);

		await Commands().Shuffle(new() { Id = season, SeriesId = Show, IndexNumber = 2, Type = BaseItemDto_Type.Season });

		Assert.Equal(Ids(own), Queued().Queue.ItemIds);
	}

	[Fact]
	public async Task Nothing_to_shuffle_and_no_answer_are_said_and_play_nothing()
	{
		Episodes(Show);
		var show = new BaseItemDto { Id = Show, Name = "Copper Mine", Type = BaseItemDto_Type.Series };
		await Commands().Shuffle(show);
		Assert.Equal("There's nothing in Copper Mine to shuffle.", Assert.Single(_said));

		_client.Setup(x => x.GetSeriesEpisodes(Show)).ReturnsAsync((BaseItemDtoQueryResult?)null);
		await Commands().Shuffle(show);
		Assert.StartsWith("Couldn't shuffle Copper Mine. ", _said[1], StringComparison.Ordinal);
		Assert.DoesNotContain("select Try again", _said[1], StringComparison.OrdinalIgnoreCase); // a notice has no such button
		Assert.Equal(0, Opened);
	}

	private static IndexSnapshot Index(params IndexEntry[] entries) => new([], entries, new Dictionary<Guid, SeriesPlays>(), HasPeople: false, DateTimeOffset.UtcNow);

	private static BaseItemDto Library(Guid id, BaseItemDto_CollectionType? type = null) => new() { Id = id, Name = "Mixed", Type = BaseItemDto_Type.CollectionFolder, CollectionType = type };

	private static IndexEntry Entry(Guid library, string name, IndexKind kind, bool played = false, string? premiere = null) =>
		new() { Id = Guid.NewGuid(), Name = name, Kind = kind, LibraryId = library, Played = played, PremiereDate = premiere };

	[Fact]
	public async Task A_library_of_shows_reads_a_few_shows_never_all_of_them_and_no_watched_one()
	{
		var library = Guid.NewGuid();
		var shows = Enumerable.Range(0, 40).Select(x => Entry(library, $"Show {x}", IndexKind.Series, played: x == 0)).ToArray();
		_client.Setup(x => x.GetSeriesEpisodes(It.IsAny<Guid>())).ReturnsAsync(() => new BaseItemDtoQueryResult { Items = [Episode(1, 1), Episode(1, 2)] });

		var queue = await ShuffleSource.OfLibrary(_client.Object, Index(shows), Library(library), _ => 0);

		Assert.Equal(2 * ShuffleSource.ShowsRead, queue!.Count);
		_client.Verify(x => x.GetSeriesEpisodes(It.IsAny<Guid>()), Times.Exactly(ShuffleSource.ShowsRead));
		_client.Verify(x => x.GetSeriesEpisodes(shows[0].Id), Times.Never);
	}

	[Fact]
	public async Task A_film_library_shuffles_from_the_index_alone_and_only_its_own_films()
	{
		var library = Guid.NewGuid();
		var mine = Enumerable.Range(0, 150).Select(x => Entry(library, $"Film {x}", IndexKind.Movie)).ToArray();

		var queue = await ShuffleSource.OfLibrary(_client.Object, Index([.. mine, Entry(Guid.NewGuid(), "Other", IndexKind.Movie)]), Library(library), n => n - 1);

		Assert.Equal(ShuffleSource.Most, queue!.Count);
		Assert.DoesNotContain(queue, x => x.Name == "Other");
		_client.Verify(x => x.GetSeriesEpisodes(It.IsAny<Guid>()), Times.Never);
	}

	[Fact]
	public async Task A_library_of_shows_none_of_which_answered_is_a_failure_not_an_empty_library()
	{
		var library = Guid.NewGuid();
		_client.Setup(x => x.GetSeriesEpisodes(It.IsAny<Guid>())).ReturnsAsync((BaseItemDtoQueryResult?)null);
		Assert.Null(await ShuffleSource.OfLibrary(_client.Object, Index(Entry(library, "Show", IndexKind.Series)), Library(library), _ => 0));
	}

	private void Titles(Guid library, IReadOnlyList<BaseItemDto>? titles) =>
		_client.Setup(x => x.GetShuffleTitles(It.Is<BaseItemDto>(l => l.Id == library), ShuffleSource.Most, It.IsAny<CancellationToken>())).ReturnsAsync(titles);

	[Theory]
	[InlineData(null)]
	[InlineData(BaseItemDto_CollectionType.Unknown)]
	public async Task A_library_the_index_does_not_hold_is_asked_of_the_server_and_plays(BaseItemDto_CollectionType? type)
	{
		var library = Library(Guid.NewGuid(), type);
		BaseItemDto film = new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie }, episode = Episode(1, 1), folder = new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Folder };
		Episodes(Show, episode);
		Titles(library.Id!.Value, [film, new() { Id = Show, Type = BaseItemDto_Type.Series }, folder]);
		Assert.True(ShuffleSource.OffersLibrary(library));

		await WithoutIndex(() => Commands().ShuffleLibrary(library));

		Assert.Equal(Ids(film, episode).Order(), Queued().Queue.ItemIds.Order());
		Assert.Empty(_said);
		Assert.Equal(2, (await ShuffleSource.OfLibrary(_client.Object, Index(Entry(Guid.NewGuid(), "Other", IndexKind.Movie)), library, _ => 0))!.Count);
	}

	[Fact]
	public async Task A_library_the_server_does_not_answer_for_is_a_failure_and_an_empty_one_has_nothing()
	{
		var library = Library(Guid.NewGuid());
		Titles(library.Id!.Value, null);
		await WithoutIndex(() => Commands().ShuffleLibrary(library));
		Titles(library.Id!.Value, []);
		await WithoutIndex(() => Commands().ShuffleLibrary(library));

		Assert.StartsWith("Couldn't shuffle Mixed. ", _said[0], StringComparison.Ordinal);
		Assert.Equal("There's nothing in Mixed to shuffle.", _said[1]);
		Assert.Equal(0, Opened);
	}

	[Fact]
	public async Task A_library_the_server_is_too_slow_for_says_so_and_a_page_left_says_and_plays_nothing()
	{
		var library = Library(Guid.NewGuid());
		var asked = new List<CancellationToken>();
		var answer = new TaskCompletionSource<IReadOnlyList<BaseItemDto>?>();
		_client.Setup(x => x.GetShuffleTitles(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
			.Returns<BaseItemDto, int, CancellationToken>((_, _, token) => { asked.Add(token); return answer.Task; });
		var commands = Commands();
		commands.ShuffleWait = TimeSpan.FromMilliseconds(50);
		await WithoutIndex(() => commands.ShuffleLibrary(library));
		Assert.Matches("^Couldn't shuffle Mixed\\. .+ took too long to answer\\. Try again in a moment\\.$", Assert.Single(_said));

		commands.ShuffleWait = TimeSpan.FromMinutes(5);
		using var page = new CancellationTokenSource();
		await WithoutIndex(async () =>
		{
			var shuffle = commands.ShuffleLibrary(library, page.Token);
			await page.CancelAsync();
			await shuffle.WaitAsync(TimeSpan.FromSeconds(20));
		});
		Assert.Single(_said);
		Assert.Equal(0, Opened);
		Assert.All(asked, x => Assert.True(x.IsCancellationRequested));
	}

	// ---- 1.21.1: a slow server --------------------------------------------------------------------------------------

	/// <summary>What a slow server is asked by each of the two, and how it answers.</summary>
	private (Func<GlobalCommands, Task> Press, Action Answer) Slow(bool shuffle)
	{
		var answer = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		var show = Guid.NewGuid();
		_client.Setup(x => x.GetSeriesEpisodes(show)).Returns(answer.Task);
		var episode = Episode(1, 1);
		(episode.Name, episode.Type, episode.SeriesId) = ("Part 1", BaseItemDto_Type.Episode, show);
		return (shuffle ? c => c.Shuffle(new() { Id = show, Name = "Copper Mine", Type = BaseItemDto_Type.Series }) : c => c.ContinueHere(episode, TimeSpan.FromMinutes(3)),
			() => answer.TrySetResult(new() { Items = [episode] }));
	}

	private int Opened => _navigation.Invocations.Count(i => i.Method.Name == nameof(INavigationServiceCore.NavigateTo));

	[Theory]
	[InlineData(true, "^Couldn't shuffle Copper Mine\\. .+ took too long to answer\\. Try again in a moment\\.$")]
	[InlineData(false, "^Couldn't continue Part 1\\. .+ took too long to answer\\. Try again in a moment\\.$")]
	public async Task A_server_too_slow_for_a_shows_shuffle_or_a_continue_here_is_said_and_its_late_answer_plays_nothing(bool shuffle, string said)
	{
		var commands = Commands();
		commands.ShuffleWait = TimeSpan.FromMilliseconds(50);
		var (press, answer) = Slow(shuffle);

		await press(commands).WaitAsync(TimeSpan.FromSeconds(20));
		answer();
		await Task.Yield();

		Assert.Matches(said, Assert.Single(_said));
		Assert.Equal(0, Opened);
	}

	[Theory]
	[InlineData(true, "page")]
	[InlineData(true, "film")]
	[InlineData(true, "playlist")]
	[InlineData(true, "profile")]
	[InlineData(false, "page")]
	[InlineData(false, "film")]
	[InlineData(false, "playlist")]
	[InlineData(false, "profile")]
	public async Task An_answer_that_comes_after_the_user_moved_on_plays_and_says_nothing(bool shuffle, string moved)
	{
		var commands = Commands();
		var (press, answer) = Slow(shuffle);
		var user = SessionInfo.CurrentUser;
		try
		{
			var waiting = press(commands);
			Assert.False(waiting.IsCompleted);
			switch (moved)
			{
				case "page": // the player's opening is one too
					_navigation.Raise(x => x.PageChanged += null, EventArgs.Empty);
					break;
				case "film":
					await commands.Play(Film, null);
					break;
				case "playlist":
					await commands.PlayInOrder([Film], 0);
					break;
				default:
					SessionInfo.CurrentUser = new() { Id = Guid.NewGuid() };
					break;
			}

			var opened = Opened;
			answer();
			await waiting.WaitAsync(TimeSpan.FromSeconds(20));

			Assert.Equal(moved is "film" or "playlist" ? 1 : 0, opened);
			Assert.Equal(opened, Opened); // the film started meanwhile is not replaced
			Assert.Empty(_said);
		}
		finally
		{
			SessionInfo.CurrentUser = user;
		}
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task The_last_of_two_presses_is_the_one_that_plays(bool shuffleFirst)
	{
		var commands = Commands();
		var (first, firstAnswer) = Slow(shuffleFirst);
		var (second, secondAnswer) = Slow(!shuffleFirst);
		var one = first(commands);
		var two = second(commands);
		secondAnswer();
		await two.WaitAsync(TimeSpan.FromSeconds(20));
		firstAnswer();
		await one.WaitAsync(TimeSpan.FromSeconds(20));

		Assert.Equal(1, Opened);
		Assert.Empty(_said);
	}

	/// <summary>The menu's own command: it refused a second title's Shuffle while the first waited.</summary>
	[Fact]
	public void Another_titles_shuffle_can_be_pressed_while_one_waits()
	{
		var commands = Commands();
		_client.Setup(x => x.GetSeriesEpisodes(Show)).Returns(new TaskCompletionSource<BaseItemDtoQueryResult?>().Task);
		commands.ShuffleCommand.Execute(new BaseItemDto { Id = Show, Name = "Slow", Type = BaseItemDto_Type.Series });
		Assert.True(commands.ShuffleCommand.CanExecute(new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series }));
	}

	private static async Task WithoutIndex(Func<Task> act)
	{
		var before = SmartCollectionServices.Index;
		SmartCollectionServices.Index = null;
		try
		{
			await act();
		}
		finally
		{
			SmartCollectionServices.Index = before;
		}
	}

	[Fact]
	public void The_menu_has_shuffle_for_a_show_and_a_season_only()
	{
		static bool Has(BaseItemDto_Type type, bool shuffle = true) =>
			ItemMenu.For(new() { Id = Guid.NewGuid(), Type = type, UserData = new() }, null, includePlay: true, canEditSegments: false, shuffle: shuffle)
				.SelectMany(x => x).Any(x => x.Command == ItemMenuCommand.Shuffle);

		Assert.True(Has(BaseItemDto_Type.Series) && Has(BaseItemDto_Type.Season));
		Assert.False(Has(BaseItemDto_Type.Movie) || Has(BaseItemDto_Type.Episode) || Has(BaseItemDto_Type.BoxSet) || Has(BaseItemDto_Type.Playlist) || Has(BaseItemDto_Type.Series, shuffle: false));
	}

	[Theory]
	[InlineData(BaseItemDto_CollectionType.Movies, true)]
	[InlineData(BaseItemDto_CollectionType.Tvshows, true)]
	[InlineData(BaseItemDto_CollectionType.Music, false)]
	[InlineData(BaseItemDto_CollectionType.Livetv, false)]
	public void A_library_toolbar_offers_it_for_films_and_shows(BaseItemDto_CollectionType type, bool offered) =>
		Assert.Equal(offered, ShuffleSource.OffersLibrary(new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.CollectionFolder, CollectionType = type }));

	// ---- Continue here ---------------------------------------------------------------------------------------------

	[Fact]
	public async Task Continue_here_starts_an_episode_where_the_other_device_is_with_its_shows_queue()
	{
		BaseItemDto one = Episode(1, 1), two = Episode(1, 2), three = Episode(1, 3);
		Episodes(Show, one, two, three);
		(two.Type, two.SeriesId) = (BaseItemDto_Type.Episode, Show);

		await Commands().ContinueHere(two, TimeSpan.FromMinutes(12.5));

		var queue = Queued().Queue;
		Assert.Equal(Ids(one, two, three), queue.ItemIds);
		Assert.Equal((1, TimeSpan.FromMinutes(12.5).Ticks), (queue.StartIndex, queue.StartPositionTicks));
		Assert.Same(two, Queued().First);
	}

	[Fact]
	public async Task Continue_here_plays_the_title_alone_when_its_show_does_not_answer()
	{
		var episode = Episode(1, 2);
		(episode.Type, episode.SeriesId) = (BaseItemDto_Type.Episode, Show);
		_client.Setup(x => x.GetSeriesEpisodes(Show)).ReturnsAsync((BaseItemDtoQueryResult?)null);

		await Commands().ContinueHere(episode, TimeSpan.FromMinutes(3));

		Assert.Equal(Ids(episode), Queued().Queue.ItemIds);
		Assert.Equal(TimeSpan.FromMinutes(3).Ticks, Queued().Queue.StartPositionTicks);
	}

	[Fact]
	public async Task Continue_here_without_a_place_starts_at_the_servers_resume_point_and_never_restarts_the_film()
	{
		var play = Assert.Single(OtherDevices.Of([NoPlace("TV", Film)], Me, "this-pc", DateTimeOffset.UtcNow));
		Assert.Null(play.Position);

		await Commands().ContinueHere(Film, play.Position); // the server doesn't answer
		Assert.Equal(0, Opened);
		Assert.StartsWith("Couldn't continue Winter Light. ", Assert.Single(_said), StringComparison.Ordinal);

		_client.Setup(x => x.GetItem(Film.Id!.Value)).ReturnsAsync(new BaseItemDto { Id = Film.Id, UserData = new() { PlaybackPositionTicks = TimeSpan.FromMinutes(42).Ticks } });
		await Commands().ContinueHere(Film, play.Position);
		Assert.Equal(TimeSpan.FromMinutes(42).Ticks, Queued().Queue.StartPositionTicks);
	}

	[Fact]
	public async Task Continue_here_at_the_very_start_starts_there()
	{
		await Commands().ContinueHere(Film, TimeSpan.Zero);
		Assert.Equal(0, Queued().Queue.StartPositionTicks);
		_client.Verify(x => x.GetItem(It.IsAny<Guid>()), Times.Never);
	}

	private static SessionInfoDto NoPlace(string device, BaseItemDto item)
	{
		var session = Plays(device, item);
		session.PlayState = new() { IsPaused = false };
		return session;
	}

	// ---- On your other devices -------------------------------------------------------------------------------------

	private HomeViewModel Home(HomeCache cache, TimeProvider? time = null) => new(_client.Object, Observable.Never<IOutboundWebSocketMessage>(), Commands(), cache, null, time);

	private sealed class Moved : TimeProvider
	{
		public TimeSpan By { get; set; }

		public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + By;
	}

	[Fact]
	public async Task A_row_not_read_for_sixteen_minutes_goes()
	{
		SessionInfo.DeviceId = "this-pc";
		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync([Plays("TV", Film, 25)]);
		using var cache = Cache();
		var time = new Moved();
		var home = Home(cache, time);
		await home.OnNavigatedTo(null!);
		await home.RefreshOtherDevices();
		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync((List<SessionInfoDto>?)null);

		time.By = TimeSpan.FromMinutes(15);
		await home.RefreshOtherDevices();
		Assert.True(home.HasOtherDevices);
		time.By = TimeSpan.FromMinutes(17);
		await home.RefreshOtherDevices();
		Assert.False(home.HasOtherDevices);
	}

	[Fact]
	public async Task The_row_is_read_as_soon_as_the_pause_ends_on_the_pages_thread()
	{
		using var cache = Cache();
		var home = Home(cache);
		home.DevicesPause = new PauseGate();
		await home.OnNavigatedTo(null!);
		var queued = new List<Action>();
		var watch = home.RefreshAfterPause(queued.Add);
		home.DevicesPause.Set("display off", true);
		Assert.Empty(queued);
		home.DevicesPause.Set("display off", false);
		_client.Verify(x => x.GetActiveSessions(), Times.Never); // on the page's thread only
		Assert.Single(queued)();
		_client.Verify(x => x.GetActiveSessions(), Times.Once);

		watch.Dispose();
		home.DevicesPause.Set("standby", true);
		home.DevicesPause.Set("standby", false);
		Assert.Single(queued);
	}

	private HomeCache Cache() => new(_folder, Observable.Never<IOutboundWebSocketMessage>(), new CoreListLogger<HomeCache>(), TimeProvider.System);

	private static readonly BaseItemDto Film = new() { Id = Guid.NewGuid(), Name = "Winter Light", Type = BaseItemDto_Type.Movie, RunTimeTicks = TimeSpan.FromMinutes(100).Ticks };

	private static SessionInfoDto Plays(string device, BaseItemDto item, double minutes = 10, Guid? user = null) => new()
	{
		Id = device, UserId = user ?? Me, DeviceId = device, DeviceName = device, LastActivityDate = DateTimeOffset.UtcNow, NowPlayingItem = item,
		PlayState = new() { PositionTicks = TimeSpan.FromMinutes(minutes).Ticks },
	};

	[Fact]
	public async Task Home_shows_what_another_device_plays_and_not_this_pc_or_another_user()
	{
		SessionInfo.DeviceId = "this-pc";
		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync([Plays("TV", Film, 25), Plays("this-pc", Film), Plays("Tablet", Film, user: Guid.NewGuid())]);
		using var cache = Cache();
		var home = Home(cache);
		await home.OnNavigatedTo(null!);
		await home.RefreshOtherDevices();

		var card = Assert.Single(home.OtherDeviceCards);
		Assert.True(home.HasOtherDevices);
		Assert.Equal("Continue here: Winter Light, on TV, Playing at 25:00", card.Spoken);

		await card.Open();
		Assert.Equal(TimeSpan.FromMinutes(25).Ticks, Queued().Queue.StartPositionTicks);
	}

	[Fact]
	public async Task A_read_that_failed_leaves_the_row_and_its_card_as_they_are()
	{
		SessionInfo.DeviceId = "this-pc";
		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync([Plays("TV", Film, 25)]);
		using var cache = Cache();
		var home = Home(cache);
		await home.OnNavigatedTo(null!);
		await home.RefreshOtherDevices();
		var card = Assert.Single(home.OtherDeviceCards);

		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync((List<SessionInfoDto>?)null);
		await home.RefreshOtherDevices();
		Assert.Same(card, Assert.Single(home.OtherDeviceCards));
		Assert.True(home.HasOtherDevices);

		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync([]); // an answer with nothing playing does end it
		await home.RefreshOtherDevices();
		Assert.False(home.HasOtherDevices);
	}

	[Fact]
	public async Task With_the_display_off_or_the_window_minimised_nothing_is_asked()
	{
		SessionInfo.DeviceId = "this-pc";
		using var cache = Cache();
		var home = Home(cache);
		home.DevicesPause = new PauseGate();
		await home.OnNavigatedTo(null!);
		home.DevicesPause.Set("display off", true);
		await home.RefreshOtherDevices();
		_client.Verify(x => x.GetActiveSessions(), Times.Never);

		home.DevicesPause.Set("display off", false);
		await home.RefreshOtherDevices();
		_client.Verify(x => x.GetActiveSessions(), Times.Once);
	}

	[Fact]
	public void A_card_is_updated_in_place_and_goes_when_its_device_stops()
	{
		using var cache = Cache();
		var home = Home(cache);
		void Show(params SessionInfoDto[] sessions) => home.ShowOtherDevices(OtherDevices.Of(sessions, Me, "this-pc", DateTimeOffset.UtcNow));

		Show(Plays("TV", Film, 10));
		var card = home.OtherDeviceCards[0];
		var changed = new List<string?>();
		card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		Show(Plays("Phone", Film, 1), Plays("TV", Film, 11));

		Assert.Same(card, home.OtherDeviceCards[1]); // the keyboard's card stays the one it is on
		Assert.Equal("Playing at 11:00", card.Status);
		Assert.Contains(nameof(OtherDeviceCard.Status), changed);

		Show();
		Assert.Empty(home.OtherDeviceCards);
		Assert.False(home.HasOtherDevices);
	}

	[Fact]
	public async Task An_answer_for_a_home_left_is_dropped_and_a_home_left_asks_nothing()
	{
		SessionInfo.DeviceId = "this-pc";
		var answer = new TaskCompletionSource<List<SessionInfoDto>?>();
		_client.Setup(x => x.GetActiveSessions()).ReturnsAsync([]);
		using var cache = Cache();
		var home = Home(cache);
		await home.OnNavigatedTo(null!);
		await home.RefreshOtherDevices();
		_client.Setup(x => x.GetActiveSessions()).Returns(answer.Task);
		var asked = home.RefreshOtherDevices();
		await home.OnNavigatedFrom();
		answer.SetResult([Plays("TV", Film)]);
		await asked;
		Assert.Empty(home.OtherDeviceCards);

		_client.Invocations.Clear();
		await home.RefreshOtherDevices();
		_client.Verify(x => x.GetActiveSessions(), Times.Never);
	}

	[Fact]
	public void What_cannot_be_continued_opens_its_details()
	{
		using var cache = Cache();
		var home = Home(cache);
		var channel = new BaseItemDto { Id = Guid.NewGuid(), Name = "News", Type = BaseItemDto_Type.TvChannel };
		home.ShowOtherDevices(OtherDevices.Of([Plays("TV", channel)], Me, "this-pc", DateTimeOffset.UtcNow));
		Assert.Equal("Details", home.OtherDeviceCards[0].Action);
	}

	// ---- the calendar ----------------------------------------------------------------------------------------------

	private sealed class Noon : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

		public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
	}

	private static readonly DateOnly Today = new(2026, 12, 21);

	private static BaseItemDto Dated(BaseItemDto item, int days)
	{
		item.PremiereDate = new DateTimeOffset(Today.AddDays(days).ToDateTime(default), TimeSpan.Zero);
		return item;
	}

	private static BaseItemDto Aired(int number, int days, bool missing = false) => Dated(new()
	{
		Id = Guid.NewGuid(), Name = $"Part {number}", SeriesName = "Copper Mine", SeriesId = Show, ParentIndexNumber = 1, IndexNumber = number, SeriesPrimaryImageTag = "abc",
		Type = BaseItemDto_Type.Episode, LocationType = missing ? BaseItemDto_LocationType.Virtual : BaseItemDto_LocationType.FileSystem,
	}, days);

	private CalendarViewModel Calendar() => new(_client.Object, Commands(), index: null, new Noon());

	private void Releases(IReadOnlyList<BaseItemDto>? items, bool whole = true) =>
		_client.Setup(x => x.GetReleases(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync(items is null ? null : new ReleasesRead(items, whole));

	[Fact]
	public async Task The_calendar_has_the_coming_days_first_then_the_past_ones_newest_first()
	{
		BaseItemDto Named(string name, int days) => Dated(new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie }, days);
		Releases([Named("Old", -9), Named("Yesterday's", -1), Named("Now", 0), Named("Next", 5)]);
		var page = Calendar();
		await page.OnNavigatedTo(null!);

		Assert.Equal(["Coming up", "Recently released"], page.Sections.Select(x => x.Title));
		Assert.Equal(["Now", "Next", "Yesterday's", "Old"], page.Sections.SelectMany(x => x.Days).SelectMany(x => x.Rows).Select(x => x.Title));
		_client.Verify(x => x.GetReleases(Today.AddDays(-CalendarViewModel.DaysBack), Today.AddDays(CalendarViewModel.DaysAhead), It.IsAny<CancellationToken>()));
	}

	[Fact]
	public async Task Back_shows_the_calendar_as_it_was_with_its_opened_line_and_changes_only_what_changed()
	{
		BaseItemDto Named(string name, int days) => Dated(new() { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Movie }, days);
		BaseItemDto a = Named("Now", 0), b = Named("Next", 5);
		Releases([a, b]);
		var page = Calendar();
		Assert.False(page.CanKeep);
		await page.OnNavigatedTo(null!);
		var sections = page.Sections;
		var opened = sections[0].Days[1].Rows[0];
		await page.Open(opened);
		await page.OnNavigatedFrom();
		Assert.True(page.CanKeep);

		await page.Returned(null!, stale: false);
		await page.Returned(null!, stale: true); // read again, the same: the same lines
		Assert.Same(sections, page.Sections);
		Assert.Same(opened, page.Opened);

		Releases(null); // a refresh that fails leaves it
		await page.Returned(null!, stale: true);
		Assert.Same(sections, page.Sections);

		b.UserData = new() { Played = true };
		Releases([a, b]);
		await page.Returned(null!, stale: true);
		var now = page.Sections[0].Days[1].Rows[0];
		Assert.Equal("Watched", now.Note);
		Assert.NotSame(opened, now);
		Assert.True(CalendarViewModel.SameLine(now, opened));
		Assert.False(CalendarViewModel.SameLine(page.Sections[0].Days[0].Rows[0], opened));
	}

	[Fact]
	public void Back_to_Home_finds_a_play_on_another_device_as_it_finds_a_poster()
	{
		var film = new BaseItemDto { Id = Guid.NewGuid(), Name = "Heat", Type = BaseItemDto_Type.Movie };
		var play = OtherDevices.Of([Plays("TV", film)], Me, "this-pc", DateTimeOffset.UtcNow);
		Assert.Equal(film.Id, HomePlace.IdOf(new OtherDeviceCard(Assert.Single(play), _ => Task.CompletedTask)));
		Assert.Equal(film.Id, HomePlace.IdOf(BaseItemViewModel.FromDto(film)));
		Assert.Null(HomePlace.IdOf(null));
	}

	[Fact]
	public async Task A_season_out_at_once_is_one_line_with_the_shows_poster_and_opens_the_show()
	{
		var show = new BaseItemDto { Id = Show, Name = "Copper Mine", Type = BaseItemDto_Type.Series };
		_client.Setup(x => x.GetItem(Show)).ReturnsAsync(show);
		Releases([.. Enumerable.Range(1, 8).Select(x => Aired(x, 3, missing: true))]);
		var page = Calendar();
		await page.OnNavigatedTo(null!);

		var row = Assert.Single(Assert.Single(Assert.Single(page.Sections).Days).Rows);
		Assert.Equal("Copper Mine, S1 E1–E8, Not in the library yet", row.Spoken);
		Assert.Equal(Show, row.Picture[0].Dto.Id);
		Assert.Equal("abc", $"{row.Picture[0].Dto.ImageTags!.AdditionalData["Primary"]}");

		await page.Open(row);
		_client.Verify(x => x.GetItem(Show), Times.Once);
	}

	[Fact]
	public async Task No_answer_and_no_titles_are_two_messages()
	{
		Releases(null);
		var page = Calendar();
		await page.OnNavigatedTo(null!);
		Assert.True(page.State.IsFailed);

		Releases([]);
		await page.State.RetryCommand.ExecuteAsync(null);
		Assert.True(page.State.IsEmpty);
		Assert.Equal("Nothing on the calendar", page.State.Title);
	}

	[Fact]
	public async Task A_part_not_read_never_says_nothing_came_out_and_is_said_beside_what_was_read()
	{
		Releases([], whole: false);
		var page = Calendar();
		await page.OnNavigatedTo(null!);
		Assert.Equal((true, "Couldn't load the calendar"), (page.State.IsFailed, page.State.Title));

		Releases([Aired(1, 90)], whole: false); // Upcoming's only episode is past the days shown
		await page.State.RetryCommand.ExecuteAsync(null);
		Assert.True(page.State.IsFailed);

		Releases([Aired(1, 3)], whole: false);
		await page.State.RetryCommand.ExecuteAsync(null);
		Assert.True(page.State.HasProblem);
		Assert.Equal("Some of the calendar couldn't be loaded", page.State.Title);
		Assert.Single(page.Sections);

		Releases([Aired(1, 3)]);
		await page.State.RetryCommand.ExecuteAsync(null);
		Assert.False(page.State.HasProblem);
	}

	[Fact]
	public void On_silo_the_index_gives_the_films_of_the_days_shown()
	{
		var library = Guid.NewGuid();
		string Day(int days) => Today.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
		var films = CalendarViewModel.FilmsOf(Index(
			Entry(library, "In", IndexKind.Movie, premiere: Day(-14)), Entry(library, "Too old", IndexKind.Movie, premiere: Day(-15)),
			Entry(library, "Coming", IndexKind.Movie, premiere: Day(60)), Entry(library, "A show", IndexKind.Series, premiere: Day(0)),
			Entry(library, "No date", IndexKind.Movie)), Today);
		Assert.Equal(["In", "Coming"], films.Select(x => x.Name));
		Assert.Equal(["Coming up", "Recently released"], CalendarViewModel.SectionsOf(films, Today).Select(x => x.Title));
	}
}

/// <summary>Nixie 1.21 (calendar): what Jellyfin is asked for, on the wire.</summary>
[Collection(SessionInfoCollection.Name)]
public sealed class ReleasesRequestTests : IAsyncLifetime
{
	private readonly ConcurrentFakeJellyfin _server = new();
	private JellyfinClient _client = null!;

	public async Task InitializeAsync()
	{
		_server.Start();
		_client = new JellyfinClient(new CoreListLogger<JellyfinClient>(), Mock.Of<IObserver<IOutboundWebSocketMessage>>(), Mock.Of<IJumpListService>(), Mock.Of<IDeviceProfileFactory>(), Mock.Of<ISettings>(), TestHomeCache.Unused());
		await _client.Initialize(_server.BaseUrl, new AuthenticationResult { AccessToken = "fake-token-calendar-0123456789", ServerId = "fake-server", User = new UserDto { Id = Guid.NewGuid(), Name = "alice" } });
	}

	public Task DisposeAsync()
	{
		_server.Dispose();
		return Task.CompletedTask;
	}

	private static string One(Guid id, string name) => $$"""{"Items":[{"Id":"{{id:N}}","Name":"{{name}}","Type":"Movie"}],"TotalRecordCount":1}""";

	[Fact]
	public async Task The_past_the_coming_and_the_missing_episodes_are_asked_apart_and_one_title_is_kept_once()
	{
		var both = Guid.NewGuid();
		_server.Respond("/Items", 200, One(both, "Film"));
		_server.Respond("/Shows/Upcoming", 200, One(both, "Film"));
		var today = DateOnly.FromDateTime(DateTime.Now);

		var titles = await _client.GetReleases(today.AddDays(-14), today.AddDays(60));

		Assert.Single(titles!.Items);
		Assert.True(titles.Whole);
		var items = _server.ApiRequests.Where(x => x.Path == "/Items").Select(x => string.Join("&", x.Query.AllKeys.Select(k => $"{k}={x.Query[k]}"))).ToList();
		Assert.Equal(2, items.Count);
		Assert.All(items, x => Assert.Contains("limit=300", x, StringComparison.OrdinalIgnoreCase));
		Assert.Contains(items, x => x.Contains($"minPremiereDate={today:yyyy-MM-dd}", StringComparison.OrdinalIgnoreCase));
		Assert.Contains(items, x => x.Contains($"maxPremiereDate={today.AddDays(-1):yyyy-MM-dd}", StringComparison.OrdinalIgnoreCase) && x.Contains("Descending", StringComparison.Ordinal));
		Assert.Single(_server.ApiRequests, x => x.Path == "/Shows/Upcoming");
	}

	[Fact]
	public async Task One_read_refused_keeps_the_others_and_all_refused_is_no_answer()
	{
		_server.Respond("/Items", 500, "");
		_server.Respond("/Shows/Upcoming", 200, One(Guid.NewGuid(), "Coming"));
		var today = DateOnly.FromDateTime(DateTime.Now);
		var some = await _client.GetReleases(today.AddDays(-14), today.AddDays(60));
		Assert.Single(some!.Items);
		Assert.False(some.Whole);

		_server.Respond("/Shows/Upcoming", 200, """{"Items":[],"TotalRecordCount":0}""");
		some = await _client.GetReleases(today.AddDays(-14), today.AddDays(60));
		Assert.Equal((0, false), (some!.Items.Count, some.Whole)); // empty, and not known to be

		_server.Respond("/Shows/Upcoming", 500, "");
		Assert.Null(await _client.GetReleases(today.AddDays(-14), today.AddDays(60)));
	}

	[Fact]
	public async Task Sessions_that_could_not_be_read_are_no_answer_not_an_empty_list()
	{
		_server.Respond("/Sessions", 500, "");
		Assert.Null(await _client.GetActiveSessions());
		_server.Respond("/Sessions", 200, "[]");
		Assert.Empty((await _client.GetActiveSessions())!);
	}

	[Fact]
	public async Task A_mixed_librarys_shuffle_asks_for_a_random_page_of_films_shows_and_videos()
	{
		var library = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.CollectionFolder };
		_server.Respond("/Items", 200, One(Guid.NewGuid(), "Film"));
		Assert.Single((await _client.GetShuffleTitles(library, 100))!);

		var asked = Assert.Single(_server.ApiRequests, x => x.Path == "/Items").Query;
		Assert.Equal(("Random", "IsUnplayed", "100", "true"), (asked["sortBy"], asked["filters"], asked["limit"], asked["recursive"]?.ToLowerInvariant()));
		Assert.Equal("Movie,Series,Video", asked["includeItemTypes"]);

		_server.Respond("/Items", 500, "");
		Assert.Null(await _client.GetShuffleTitles(library, 100));
	}
}
