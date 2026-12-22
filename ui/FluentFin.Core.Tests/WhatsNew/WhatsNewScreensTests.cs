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
		Assert.Empty(_navigation.Invocations);
	}

	private static IndexSnapshot Index(params IndexEntry[] entries) => new([], entries, new Dictionary<Guid, SeriesPlays>(), HasPeople: false, DateTimeOffset.UtcNow);

	private static IndexEntry Entry(Guid library, string name, IndexKind kind, bool played = false, string? premiere = null) =>
		new() { Id = Guid.NewGuid(), Name = name, Kind = kind, LibraryId = library, Played = played, PremiereDate = premiere };

	[Fact]
	public async Task A_library_of_shows_reads_a_few_shows_never_all_of_them_and_no_watched_one()
	{
		var library = Guid.NewGuid();
		var shows = Enumerable.Range(0, 40).Select(x => Entry(library, $"Show {x}", IndexKind.Series, played: x == 0)).ToArray();
		_client.Setup(x => x.GetSeriesEpisodes(It.IsAny<Guid>())).ReturnsAsync(() => new BaseItemDtoQueryResult { Items = [Episode(1, 1), Episode(1, 2)] });

		var queue = await ShuffleSource.OfLibrary(_client.Object, Index(shows), library, _ => 0);

		Assert.Equal(2 * ShuffleSource.ShowsRead, queue!.Count);
		_client.Verify(x => x.GetSeriesEpisodes(It.IsAny<Guid>()), Times.Exactly(ShuffleSource.ShowsRead));
		_client.Verify(x => x.GetSeriesEpisodes(shows[0].Id), Times.Never);
	}

	[Fact]
	public async Task A_film_library_shuffles_from_the_index_alone_and_only_its_own_films()
	{
		var library = Guid.NewGuid();
		var mine = Enumerable.Range(0, 150).Select(x => Entry(library, $"Film {x}", IndexKind.Movie)).ToArray();

		var queue = await ShuffleSource.OfLibrary(_client.Object, Index([.. mine, Entry(Guid.NewGuid(), "Other", IndexKind.Movie)]), library, n => n - 1);

		Assert.Equal(ShuffleSource.Most, queue!.Count);
		Assert.DoesNotContain(queue, x => x.Name == "Other");
		_client.Verify(x => x.GetSeriesEpisodes(It.IsAny<Guid>()), Times.Never);
	}

	[Fact]
	public async Task A_library_of_shows_none_of_which_answered_is_a_failure_not_an_empty_library()
	{
		var library = Guid.NewGuid();
		_client.Setup(x => x.GetSeriesEpisodes(It.IsAny<Guid>())).ReturnsAsync((BaseItemDtoQueryResult?)null);
		Assert.Null(await ShuffleSource.OfLibrary(_client.Object, Index(Entry(library, "Show", IndexKind.Series)), library, _ => 0));
		Assert.Empty((await ShuffleSource.OfLibrary(_client.Object, Index(), library, _ => 0))!);
	}

	[Fact]
	public async Task A_library_not_read_yet_says_so()
	{
		var before = SmartCollectionServices.Index;
		SmartCollectionServices.Index = null;
		try
		{
			await Commands().ShuffleLibrary(new() { Id = Guid.NewGuid(), Name = "Films" });
		}
		finally
		{
			SmartCollectionServices.Index = before;
		}

		Assert.Contains("still reading this library", Assert.Single(_said), StringComparison.Ordinal);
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

	// ---- On your other devices -------------------------------------------------------------------------------------

	private HomeViewModel Home(HomeCache cache) => new(_client.Object, Observable.Never<IOutboundWebSocketMessage>(), Commands(), cache);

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
		var answer = new TaskCompletionSource<List<SessionInfoDto>>();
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

	private void Releases(IReadOnlyList<BaseItemDto>? items) =>
		_client.Setup(x => x.GetReleases(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync(items);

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

		Assert.Single(titles!);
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
		Assert.Single((await _client.GetReleases(today.AddDays(-14), today.AddDays(60)))!);

		_server.Respond("/Shows/Upcoming", 500, "");
		Assert.Null(await _client.GetReleases(today.AddDays(-14), today.AddDays(60)));
	}
}
