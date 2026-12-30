using System.Reactive.Subjects;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Mpv;
using FluentFin.Core.Services;
using FluentFin.Core.SmartCollections;
using FluentFin.Core.Social;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>After 1.23.11 (Watch together): an episode as a Silo server gives it, with no id of its own, from the player that has it to the library that looks for it.</summary>
[Collection(CollectionNamesSerial.Name)]
public sealed class WatchTitlesTests : IDisposable
{
	private static readonly Guid Show = Guid.Parse("00000001-1231-0000-0000-000000000000");
	private static readonly Guid Five = Guid.Parse("00000005-1231-0000-0000-000000000000");

	private static readonly Guid User = Guid.Parse("00000009-1231-0000-0000-000000000000");

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-watchtitles-" + Guid.NewGuid().ToString("N"));
	private readonly Subject<IOutboundWebSocketMessage> _messages = new();
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly HomeCache _home;
	private LibraryIndex? _index;
	private UserPolicy _policy = new() { AuthenticationProviderId = "own" };
	private bool _shown = true;
	private readonly List<BaseItemDto> _opened = [];

	public WatchTitlesTests()
	{
		_home = new HomeCache(Path.Combine(_folder, "HomeCache"), _messages, new CoreListLogger<HomeCache>(), TimeProvider.System);
		_client.SetupGet(x => x.BaseUrl).Returns("http://server.test");
		_client.SetupGet(x => x.UserId).Returns(User);
		_client.Setup(x => x.GetUserViewsOrNull()).ReturnsAsync([new BaseItemDto { Id = Guid.NewGuid(), Name = "Shows", Type = BaseItemDto_Type.CollectionFolder, CollectionType = BaseItemDto_CollectionType.Tvshows }]);
		_client.Setup(x => x.GetIndexCheck(It.IsAny<CancellationToken>())).ReturnsAsync("1:newest");
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((BaseItemDto _, int start, int limit, bool total, CancellationToken _) => new BaseItemDtoQueryResult { Items = start == 0 ? [Series()] : [], TotalRecordCount = total ? 1 : null });
		_client.Setup(x => x.GetLibraryPeoplePage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new BaseItemDtoQueryResult { Items = [], TotalRecordCount = 0 });
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _shown ? [Series()] : []);
		_client.Setup(x => x.GetSeriesEpisodes(Show)).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Episode(Guid.NewGuid(), 4), Episode(Five, 5)] });
	}

	public void Dispose()
	{
		ServerKind.Forget("http://server.test");
		_index?.Dispose();
		_home.Dispose();
		TestFolder.Delete(_folder);
	}

	private static BaseItemDto Series() => new()
	{
		Id = Show,
		Name = "The Show",
		SortName = "the show",
		Type = BaseItemDto_Type.Series,
		ProviderIds = new BaseItemDto_ProviderIds { AdditionalData = new Dictionary<string, object> { ["Tvdb"] = "81189", ["Tmdb"] = "1396" } },
	};

	private static BaseItemDto Episode(Guid id, int number) => new() { Id = id, Type = BaseItemDto_Type.Episode, Name = "An episode", SeriesId = Show, SeriesName = "The Show", ParentIndexNumber = 2, IndexNumber = number };

	private async Task<WatchTitles> Library(Func<string, string?, CancellationToken, Task<SiloProfileLimits?>>? limits = null, Func<CancellationToken, Task<SiloProfileLimits?>>? native = null)
	{
		_index = new LibraryIndex(_client.Object, _home, Path.Combine(_folder, "LibraryIndex"), _messages, new CoreListLogger<LibraryIndex>(), TimeProvider.System) { PeopleWanted = () => false, ProfileLimits = native };
		_home.SignedIn("http://server.test", User, "srv", "qa");
		await _index.GetAsync();
		await _index.Settled.WaitAsync(TimeSpan.FromSeconds(20));
		return new WatchTitles(new SuggestionNames(_client.Object, _index, _home, () => new UserDto { Name = "qa", Policy = _policy }) { LayerLimits = limits ?? ((_, _, _) => Task.FromResult<SiloProfileLimits?>(null)) }, _index, _client.Object, _opened.Add);
	}

	private static MpvControlsViewModel Controls() => new((_, _) => Task.CompletedTask) { DurationTicks = TimeSpan.FromHours(1).Ticks };

	[Fact]
	public async Task An_episode_with_no_id_of_its_own_is_known_by_its_show_and_found_to_play_in_the_other_library()
	{
		var controls = Controls();
		using var title = new WatchTitle(controls, id => Task.FromResult<BaseItemDto?>(id == Show ? Series() : Episode(id, 5)));
		var player = new MpvWatchPlayer(controls, title);
		Assert.True(player.Loading); // no item yet: which title it is can't be said
		controls.OnItem(new BridgeItem(Guid.NewGuid().ToString("N"), "An episode", "Episode", "The Show", 2, 5));
		controls.IsOpening = false;
		Assert.Null(player.TitleKey); // all a party of 1.23.11 had
		Assert.Equal(new WatchTitleRef(true, null, "tmdb:1396,tvdb:81189", 2, 5), player.Title);
		Assert.Equal(("The Show S2 E5", false), (player.Name, player.Loading));

		var (found, why) = await (await Library()).LookAsync(WatchTitleRef.TryParse(player.Title!.ToText())!);
		Assert.Equal((TitleLookup.Found, Five), (why, found!.Item.Id));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task A_read_that_answers_nothing_is_made_again_and_not_for_ever(bool theShow)
	{
		var (controls, reads, fails) = (Controls(), 0, 1);
		// as Silo's own API answers through the client: a read that failed is null, not an exception
		using var title = new WatchTitle(controls, id =>
		{
			var isShow = id == Show;
			if (isShow == theShow)
			{
				reads++;
			}

			var episode = Episode(id, 5);
			episode.ProviderIds = new() { AdditionalData = new Dictionary<string, object> { ["Tvdb"] = "5005" } }; // its own id, which the friend's library may not have
			return Task.FromResult(isShow == theShow && reads <= fails ? null : isShow ? Series() : episode);
		}) { Again = TimeSpan.FromMilliseconds(10) };
		controls.OnItem(new BridgeItem(Guid.NewGuid().ToString("N"), "An episode", "Episode", "The Show", 2, 5));
		Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => title.IsRead, 5000)));
		Assert.Equal("tmdb:1396,tvdb:81189", title.Ref?.SeriesKey);
		Assert.Equal(2, reads);

		(reads, fails) = (0, int.MaxValue);
		controls.OnItem(new BridgeItem(Guid.NewGuid().ToString("N"), "Another", "Episode", "The Show", 2, 5));
		Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => title.IsRead, 5000)));
		await Task.Delay(60);
		Assert.Equal((3, theShow), (reads, title.Ref is not null)); // the party says so; with the show missing, the episode's own id still goes
	}

	[Fact]
	public async Task On_silos_own_api_a_title_is_asked_of_silo_before_it_is_opened_or_named()
	{
		bool? there = true;
		_client.As<ISiloTitleCheck>().Setup(x => x.IsThereAsync(Show, It.IsAny<CancellationToken>())).ReturnsAsync(() => there); // the read by ids is the index's own answer there
		var (here, five) = (await Library(), new WatchTitleRef(true, null, "tvdb:81189", 2, 5));
		Assert.Equal(TitleLookup.Found, (await here.LookAsync(five)).Why);
		there = false;
		Assert.Equal((null, TitleLookup.NotHere), await here.LookAsync(five));
		there = null;
		Assert.Equal((null, TitleLookup.NoAnswer), await here.LookAsync(five));
	}

	[Fact]
	public async Task What_is_not_found_says_why()
	{
		var here = await Library();
		Assert.Equal(TitleLookup.NoEpisode, (await here.LookAsync(new(true, null, "tvdb:81189", 2, 9))).Why);
		Assert.Equal(TitleLookup.NotHere, (await here.LookAsync(new(true, null, "tvdb:1", 2, 5))).Why);
		Assert.Equal(TitleLookup.NoIds, (await here.LookAsync(new(true, "tmdb:5", null, 2, 5))).Why);
		_client.Setup(x => x.GetSeriesEpisodes(Show)).ThrowsAsync(new HttpRequestException("down"));
		Assert.Equal(TitleLookup.NoAnswer, (await here.LookAsync(new(true, null, "tvdb:81189", 2, 5))).Why);
	}

	[Fact]
	public async Task A_file_of_two_episodes_is_found_by_either_number_and_a_missing_episode_is_not_here()
	{
		var both = Episode(Guid.NewGuid(), 6);
		both.IndexNumberEnd = 7;
		var missing = Episode(Guid.NewGuid(), 8);
		missing.LocationType = BaseItemDto_LocationType.Virtual;
		_client.Setup(x => x.GetSeriesEpisodes(Show)).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Episode(Five, 5), both, missing] });
		var here = await Library();
		Assert.Same(both, (await here.LookAsync(new(true, null, "tvdb:81189", 2, 6))).Found!.Item);
		Assert.Same(both, (await here.LookAsync(new(true, null, "tvdb:81189", 2, 7))).Found?.Item);
		Assert.Equal([Five, both.Id!.Value], (await here.LookAsync(new(true, null, "tvdb:81189", 2, 6))).Found!.Queue); // the missing one can't play
		Assert.Equal((null, TitleLookup.NoEpisode), await here.LookAsync(new(true, null, "tvdb:81189", 2, 8)));
		Assert.Equal(TitleLookup.NoEpisode, (await here.LookAsync(new(true, null, "tvdb:81189", 3, 7))).Why);
	}

	[Fact]
	public async Task A_title_that_left_the_server_since_the_library_was_read_is_not_here_and_no_answer_is_asked_again()
	{
		var here = await Library();
		Assert.Equal(TitleLookup.Found, (await here.LookAsync(new(true, null, "tvdb:81189", 2, 5))).Why);
		_shown = false;
		Assert.Equal((null, TitleLookup.NotHere), await here.LookAsync(new(true, null, "tvdb:81189", 2, 5)));
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));
		Assert.Equal((null, TitleLookup.NoAnswer), await here.LookAsync(new(true, null, "tvdb:81189", 2, 5)));
	}

	[Fact]
	public async Task A_check_or_a_season_that_did_not_answer_is_asked_again_and_a_limit_is_not()
	{
		_policy = new() { AuthenticationProviderId = "silo-local" };
		var limits = Task.FromException<SiloProfileLimits?>(new HttpRequestException("down"));
		var here = await Library((_, _, _) => limits);
		var five = new WatchTitleRef(true, null, "tvdb:81189", 2, 5);
		Assert.Equal((null, TitleLookup.NoAnswer), await here.LookAsync(five));
		limits = Task.FromResult<SiloProfileLimits?>(new(null, 10, false));
		Assert.Equal((null, TitleLookup.NotHere), await here.LookAsync(five)); // with a limit nothing can be named there: not a matter of time
		limits = Task.FromResult<SiloProfileLimits?>(SiloProfileLimits.None);
		Assert.Equal(TitleLookup.Found, (await here.LookAsync(five)).Why);

		var nine = five with { Episode = 9 };
		Assert.Equal(TitleLookup.NoEpisode, (await here.LookAsync(nine)).Why);
		_client.Setup(x => x.GetSeriesEpisodes(Show)).ReturnsAsync(new BaseItemDtoQueryResult { Items = [Episode(Five, 5)], TotalRecordCount = 2 });
		Assert.Equal(TitleLookup.NoAnswer, (await here.LookAsync(nine)).Why);
	}

	/// <summary>
	/// Two copies on Silo's Jellyfin address (2026-12-30): the first title was found, its page then showed that the server is a Silo server, and nothing was found again.
	/// Whoever plays first has read a page before the first look.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Through_silos_jellyfin_address_a_look_says_it_needs_silo_and_works_once_silo_has_answered(bool ledFirst)
	{
		SiloProfileLimits? limits = null;
		var here = await Library((_, _, _) => Task.FromResult(limits));
		var five = new WatchTitleRef(true, null, "tvdb:81189", 2, 5);
		if (!ledFirst)
		{
			Assert.Equal(TitleLookup.Found, (await here.LookAsync(five)).Why); // the server isn't known to be Silo yet
		}

		ServerKind.Note(new BaseItemDto { Path = "/silo/1.mkv" }, new CoreListLogger<WatchTitlesTests>(), "http://server.test"); // the page of the title that plays
		var four = five with { Episode = 4 };
		Assert.Equal((null, TitleLookup.NeedsSilo), await here.LookAsync(four));
		Assert.Equal("age limit, no Silo session", here.NoAnswerFrom);

		limits = SiloProfileLimits.None; // they signed in to Silo too
		Assert.Equal((TitleLookup.Found, 4), await here.LookAsync(four) is var (found, why) ? (why, found?.Item.IndexNumber) : default);
		Assert.Equal("", here.NoAnswerFrom);
		limits = null; // known in this run
		Assert.Equal(TitleLookup.Found, (await here.LookAsync(five)).Why);
	}

	[Theory]
	[InlineData(SiloFailure.Unreachable, TitleLookup.NoAnswer, "age limit, SiloException Unreachable")]
	[InlineData(SiloFailure.Busy, TitleLookup.NoAnswer, "age limit, SiloException Busy")]
	[InlineData(SiloFailure.Refused, TitleLookup.NeedsSilo, "age limit, no Silo session, SiloException Refused")]
	public async Task A_silo_session_that_does_not_answer_is_asked_again_and_a_refused_one_needs_a_new_sign_in(SiloFailure failure, TitleLookup why, string from)
	{
		_policy = new() { AuthenticationProviderId = "silo-local" };
		var here = await Library((_, _, _) => Task.FromException<SiloProfileLimits?>(new SiloException(failure)));
		Assert.Equal((null, why), await here.LookAsync(new(true, null, "tvdb:81189", 2, 5)));
		Assert.Equal(from, here.NoAnswerFrom);
	}

	[Fact]
	public async Task The_log_can_say_which_step_gave_no_answer()
	{
		var here = await Library();
		var five = new WatchTitleRef(true, null, "tvdb:81189", 2, 5);
		_client.Setup(x => x.GetSeriesEpisodes(Show)).ThrowsAsync(new HttpRequestException("http://a.server/A title"));
		await here.LookAsync(five);
		Assert.Equal("the show's episodes, HttpRequestException", here.NoAnswerFrom); // the kind, never the message
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<BaseItemDto>?)null);
		await here.LookAsync(five);
		Assert.Equal("the title itself", here.NoAnswerFrom);
	}

	/// <summary>
	/// A native Silo sign-in, whole: the title that plays is read from Silo's own API as the player's page reads it, and looked for in an index read from the same API.
	/// </summary>
	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)] // a profile with an age limit, whose index was read under it
	public async Task On_a_native_silo_sign_in_films_and_episodes_are_found_one_after_another(bool savedEarlier, bool limited)
	{
		var fake = new FakeSiloCatalog()
			.Route("/api/v2/user/libraries", "user-libraries")
			.Route("/api/v2/catalog/items/movie-tmdb-194", "item-movie")
			.Route("/api/v2/catalog/items/series-tvdb-73587", "item-series")
			.Route("/api/v2/catalog/items/episode-*", "item-episode")
			.Route("/api/v2/catalog/items/season-*", "season-episodes")
			.Route("/api/v2/catalog/series/series-tvdb-73587/seasons", "series-seasons")
			.Route("/api/v2/catalog", (_, query) => SiloFixtures.Fixture(query["cursor"] is not null ? "catalog-empty" : query["library_id"] == "2" ? "catalog-series-p1" : "catalog-movies-p1"));
		SiloClient Client()
		{
			var budget = SiloBudget.Fresh();
			budget.Delay = (_, _) => Task.CompletedTask;
			var made = new SiloClient();
			made.BeginCatalog(fake.Read, budget, new SiloIds(Path.Combine(_folder, "ids"), "qa-server"), usePictures: false);
			return made;
		}

		var silo = Client();
		_client.Setup(x => x.GetUserViewsOrNull()).Returns(async () => await silo.GetUserViewsOrNull() is { } views ? [.. views.Take(2)] : null);
		_client.Setup(x => x.GetLibraryIndexPage(It.IsAny<BaseItemDto>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
			.Returns(async (BaseItemDto library, int start, int limit, bool _, CancellationToken cancel) =>
			{
				// the first page of each library as the index reads it from Silo, taken as the whole library
				var page = start > 0 ? null : await silo.GetLibraryIndexPage(library, 0, limit, false, cancel);
				return new BaseItemDtoQueryResult { Items = page?.Items ?? [], TotalRecordCount = page?.Items?.Count ?? 3 };
			});
		_client.Setup(x => x.GetItemsByIds(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).Returns((IReadOnlyList<Guid> ids, CancellationToken cancel) => silo.GetItemsByIds(ids, cancel));
		_client.Setup(x => x.GetSeriesEpisodes(It.IsAny<Guid>())).Returns((Guid id) => silo.GetSeriesEpisodes(id));
		var limits = limited ? new SiloProfileLimits("PG", null, false) : SiloProfileLimits.None;
		var here = await Library(native: _ => Task.FromResult<SiloProfileLimits?>(limits));
		silo.IndexLookup = _index!.Known;
		if (savedEarlier)
		{
			// the next run: the index from its file, and nothing read from Silo yet
			await _index.Settled.WaitAsync(TimeSpan.FromSeconds(20));
			_index.Dispose();
			silo.EndCatalog();
			silo = Client();
			here = await Library(native: _ => Task.FromResult<SiloProfileLimits?>(limits));
			silo.IndexLookup = _index!.Known;
		}

		var (film, pilot) = (SiloIds.Compat(SiloIdKind.Item, "movie-tmdb-194"), SiloIds.Compat(SiloIdKind.Item, "episode-tvdb-73587-1-1"));
		foreach (var plays in new[] { film, pilot, film, pilot })
		{
			var sent = await WatchTitleRef.OfAsync((await silo.GetItem(plays))!, id => silo.GetItem(id));
			var (found, why) = await here.LookAsync(WatchTitleRef.TryParse(sent!.ToText())!);
			Assert.Equal((TitleLookup.Found, plays, ""), (why, found?.Item.Id, here.NoAnswerFrom));
		}
	}

	[Fact]
	public async Task On_a_native_silo_sign_in_limits_that_do_not_answer_are_asked_again()
	{
		SiloProfileLimits? limits = null;
		var here = await Library(native: _ => Task.FromResult(limits));
		var five = new WatchTitleRef(true, null, "tvdb:81189", 2, 5);
		Assert.Equal((null, TitleLookup.NoAnswer), await here.LookAsync(five));
		Assert.Equal("age limit", here.NoAnswerFrom);
		limits = SiloProfileLimits.None;
		Assert.Equal(TitleLookup.Found, (await here.LookAsync(five)).Why);
	}

	[Fact]
	public async Task A_title_the_profile_may_not_see_is_not_here()
	{
		_policy = new() { AuthenticationProviderId = "own", MaxParentalRating = 10 };
		_shown = false; // the server doesn't give it to this profile now, though the saved titles have it
		var (found, why) = await (await Library()).LookAsync(new(true, null, "tvdb:81189", 2, 5));
		Assert.Equal((null, TitleLookup.NotHere), (found, why));
	}

	[Fact]
	public async Task A_page_whose_episodes_come_late_does_not_open_when_it_is_no_longer_wanted()
	{
		var library = await Library();
		var slow = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		_client.Setup(x => x.GetSeriesEpisodes(Show)).Returns(slow.Task);
		var wanted = true;
		var opening = library.OpenAsync(new FoundTitle(Series(), 2, 5), () => wanted);
		wanted = false; // the title is being played by now: its page would cover the player
		slow.SetResult(new BaseItemDtoQueryResult { Items = [Episode(Five, 5)] });
		await opening;
		Assert.Empty(_opened);
	}

	[Fact]
	public void The_persons_presses_are_told_and_the_partys_are_not()
	{
		var controls = Controls();
		var player = new MpvWatchPlayer(controls, () => null);
		var moves = new List<WatchMove>();
		player.Moved += moves.Add;
		player.SetPausedAsync(true);
		player.SeekAsync(TimeSpan.FromMinutes(5));
		player.SetPausedAsync(false);
		Assert.Empty(moves);
		controls.TogglePause();
		controls.SeekTo(TimeSpan.FromMinutes(9).Ticks);
		Assert.Equal([new WatchMove(true), new WatchMove(Position: TimeSpan.FromMinutes(9))], moves);
	}

	[Fact]
	public void Skip_and_the_servers_remote_control_are_the_persons_too()
	{
		var controls = Controls();
		controls.IsPaused = false;
		var player = new MpvWatchPlayer(controls, () => null);
		var moves = new List<WatchMove>();
		player.Moved += moves.Add;
		controls.OnSegments(new BridgeSegments(null, [new BridgeSegment("Intro", 0, TimeSpan.FromSeconds(90).Ticks, Bridge.SegmentActions.Ask)], 0));
		controls.SkipSegment();
		controls.SkipSegment(); // nothing on offer any more
		Assert.Equal([new WatchMove(Position: TimeSpan.FromSeconds(90))], moves);

		moves.Clear();
		controls.RemoteAsked(new BridgeCommand(Bridge.Commands.TogglePause));
		controls.RemoteAsked(new BridgeCommand(Bridge.Commands.Unpause));
		controls.RemoteAsked(new BridgeCommand(Bridge.Commands.Seek, BridgeCommands.Seek(TimeSpan.FromMinutes(9).Ticks)));
		controls.RemoteAsked(new BridgeCommand(Bridge.Commands.SetVolume, BridgeCommands.Volume(5)));
		Assert.Equal([new WatchMove(true), new WatchMove(false), new WatchMove(Position: TimeSpan.FromMinutes(9))], moves);
		moves.Clear();
		controls.RemoteAsked(new BridgeCommand(Bridge.Commands.SeekRelative, BridgeCommands.SeekRelative(-30)));
		Assert.InRange(Assert.Single(moves).Position!.Value.TotalSeconds, 505, 515);
	}

	private sealed class Clock : TimeProvider
	{
		public long Seconds { get; set; }

		public override long TimestampFrequency => 1;

		public override long GetTimestamp() => Seconds;
	}

	[Fact]
	public void A_playing_video_whose_position_stands_still_has_run_dry_but_not_at_its_end_and_not_paused()
	{
		var clock = new Clock();
		var controls = Controls();
		(controls.IsOpening, controls.IsPaused) = (false, false);
		var player = new MpvWatchPlayer(controls, () => null, clock);
		void At(double minutes) => controls.OnPosition(new BridgePosition(TimeSpan.FromMinutes(minutes).Ticks, null));
		At(10);
		Assert.False(player.Loading);
		clock.Seconds = 2;
		Assert.False(player.Loading);
		clock.Seconds = 4;
		Assert.True(player.Loading);
		Thread.Sleep(60); // the seek bar's own reckoning runs on; the party's word doesn't
		Assert.True(controls.PositionNowTicks > TimeSpan.FromMinutes(10).Ticks);
		Assert.Equal(TimeSpan.FromMinutes(10), player.Position);
		_ = controls.SetPausedForWatch(true);
		Assert.False(player.Loading);
		Assert.Equal(TimeSpan.FromMinutes(10), player.Position); // the pause is where the video stands
		_ = controls.SetPausedForWatch(false);
		Assert.True(player.Loading); // no stream came with it
		At(10.1);
		Assert.False(player.Loading);
		clock.Seconds = 20;
		controls.IsPaused = true;
		Assert.False(player.Loading);
		controls.IsPaused = false;
		At(59.95);
		Assert.False(player.Loading);
		clock.Seconds = 60;
		Assert.False(player.Loading);
	}
}
