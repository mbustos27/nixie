using FluentFin.Contracts.ViewModels;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Moq;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.23.12, the title pages' hunt: what a film's, an episode's, a show's and a season's page says after a play or a mark,
/// and when part of it couldn't be loaded.
/// </summary>
[Collection(SessionInfoCollection.Name)]
public sealed class TitlePages12312Tests
{
	private const long At1234 = 7_540_000_000; // 12:34

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<INavigationServiceCore> _navigation = new();
	private readonly List<object?> _opened = [];

	public TitlePages12312Tests()
	{
		SessionInfo.GroupId = null;
		SessionInfo.RemoteSessionId = null!;
		_navigation.Setup(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()))
			.Callback<string, object?, bool>((_, p, _) => _opened.Add(p)).Returns(true);
	}

	// ---- a film's and an episode's page -------------------------------------------------------------------------------------

	private static BaseItemDto Title(string page, long ticks, Guid? id = null, int versions = 1) => new()
	{
		Id = id ?? Guid.NewGuid(),
		Name = "A title",
		Type = page == "movie" ? BaseItemDto_Type.Movie : BaseItemDto_Type.Episode,
		RunTimeTicks = TimeSpan.FromMinutes(100).Ticks,
		UserData = new UserItemDataDto { PlaybackPositionTicks = ticks },
		MediaStreams =
		[
			new MediaStream { Index = 0, Type = MediaStream_Type.Video },
			new MediaStream { Index = 1, Type = MediaStream_Type.Audio, IsDefault = true },
			new MediaStream { Index = 2, Type = MediaStream_Type.Subtitle, Language = "eng" },
		],
		MediaSources = [.. Enumerable.Range(0, versions).Select(_ => new MediaSourceInfo { DefaultAudioStreamIndex = 1, DefaultSubtitleStreamIndex = 2 })],
	};

	/// <summary>The page, and what its Play button shows: the words it was last told (a binding reads them only when told).</summary>
	private sealed class Shown
	{
		public required INavigationAware Vm { get; init; }

		public required Func<(string Play, bool FromStart, string Left)> Now { get; init; }

		public required Func<BaseItemDto?> Dto { get; init; }

		public required Func<int> Subtitle { get; init; }

		public required LoadState State { get; init; }

		public required Func<Task> Play { get; init; }

		public required Func<Task> FromStart { get; init; }

		public string Label { get; set; } = "";

		public bool PlayFromStart { get; set; }

		public string Left { get; set; } = "";

		public IKeptOnBack Kept => (IKeptOnBack)Vm;

		public void Listen(System.ComponentModel.INotifyPropertyChanged vm)
		{
			(Label, PlayFromStart, Left) = Now();
			vm.PropertyChanged += (_, e) =>
			{
				var now = Now();
				Label = e.PropertyName == "PlayLabel" ? now.Play : Label;
				PlayFromStart = e.PropertyName == "HasResumePoint" ? now.FromStart : PlayFromStart;
				Left = e.PropertyName == "PlayNote" ? now.Left : Left;
			};
		}
	}

	private Shown Page(string page)
	{
		var commands = new GlobalCommands(_navigation.Object, _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<ISettings>());
		Shown shown;
		if (page == "movie")
		{
			var vm = new MovieViewModel(_client.Object, commands);
			shown = new Shown
			{
				Vm = vm, Now = () => (vm.PlayLabel, vm.HasResumePoint, vm.PlayNote), Dto = () => vm.Dto, Subtitle = () => vm.SelectedSubtitleIndex, State = vm.State,
				Play = () => vm.PlayCommand.ExecuteAsync(null), FromStart = () => vm.PlayFromBeginningCommand.ExecuteAsync(null),
			};
			shown.Listen(vm);
			return shown;
		}

		var episode = new EpisodeViewModel(_client.Object, commands);
		shown = new Shown
		{
			Vm = episode, Now = () => (episode.PlayLabel, episode.HasResumePoint, episode.PlayNote), Dto = () => episode.Dto, Subtitle = () => episode.SelectedSubtitleIndex, State = episode.State,
			Play = () => episode.PlayCommand.ExecuteAsync(null), FromStart = () => episode.PlayFromBeginningCommand.ExecuteAsync(null),
		};
		shown.Listen(episode);
		return shown;
	}

	private void Answers(BaseItemDto item) => _client.Setup(x => x.GetItem(item.Id!.Value)).ReturnsAsync(item);

	private async Task<Shown> Open(string page, BaseItemDto item)
	{
		Answers(item);
		var shown = Page(page);
		await shown.Vm.OnNavigatedTo(item);
		return shown;
	}

	[Theory, InlineData("movie"), InlineData("episode")]
	public async Task MarkedWatched_ThePageOffersPlay_AndNoPlayFromStart(string page)
	{
		var item = Title(page, At1234);
		var shown = await Open(page, item);
		Assert.Equal(("Resume at 12:34", true, "1 h 28 m left"), (shown.Label, shown.PlayFromStart, shown.Left));

		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), true)).ReturnsAsync(new UserItemDataDto { ItemId = item.Id, Played = true, PlaybackPositionTicks = 0 });
		Assert.True(await ItemUserData.SetPlayedAsync(_client.Object, shown.Dto()!, true));

		Assert.Equal(("Play", false, ""), (shown.Label, shown.PlayFromStart, shown.Left));
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory, InlineData("movie"), InlineData("episode")]
	public async Task TheProgressReset_FromAnotherCopyOfTheTitle_ThePageOffersPlay(string page)
	{
		var item = Title(page, At1234);
		var shown = await Open(page, item);

		// the menu of a card of the same title, elsewhere in the window: its own copy
		_client.Setup(x => x.SetResumePosition(item.Id!.Value, 0)).Callback(() => Answers(Title(page, 0, item.Id))).ReturnsAsync(true);
		Assert.True(await ItemUserData.ResetProgressAsync(_client.Object, Title(page, At1234, item.Id)));

		Assert.Equal(("Play", false), (shown.Label, shown.PlayFromStart));
		Assert.Equal(0, shown.Dto()!.UserData!.PlaybackPositionTicks);
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory]
	[InlineData("movie", "after the page's refresh")]
	[InlineData("episode", "after the page's refresh")]
	[InlineData("movie", "before the page's refresh")]
	[InlineData("episode", "before the page's refresh")]
	[InlineData("movie", "while the page's refresh is on its way")]
	[InlineData("episode", "while the page's refresh is on its way")]
	public async Task StoppedPartWay_ThePageOffersResume_WheneverTheServersPlaceComes(string page, string when)
	{
		var item = Title(page, 0);
		var id = item.Id!.Value;
		var shown = await Open(page, item);
		Assert.Equal(("Play", false), (shown.Label, shown.PlayFromStart));
		await shown.Vm.OnNavigatedFrom(); // the player

		// the page's header puts what it hears on the page's record too, before or after the page itself
		void Header(object? s, ItemUserDataChangedEventArgs e)
		{
			if (e.ItemId == id)
			{
				shown.Dto()!.UserData = e.UserData;
			}
		}

		var place = new UserItemDataDto { ItemId = id, PlaybackPositionTicks = At1234 };
		ItemUserData.Changed += Header;
		try
		{
			switch (when)
			{
				case "after the page's refresh":
					Answers(Title(page, 0, id));
					await shown.Kept.Returned(item, stale: true);
					ItemUserData.Publish(id, place);
					break;
				case "before the page's refresh":
					ItemUserData.Publish(id, place);
					Answers(Title(page, At1234, id));
					await shown.Kept.Returned(item, stale: true);
					break;
				default:
					var held = new TaskCompletionSource<BaseItemDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
					_client.Setup(x => x.GetItem(id)).Returns(held.Task);
					var back = shown.Kept.Returned(item, stale: true);
					ItemUserData.Publish(id, place);
					Answers(Title(page, At1234, id));
					held.SetResult(Title(page, 0, id)); // read before the play's stop reached the server
					await back;
					break;
			}
		}
		finally
		{
			ItemUserData.Changed -= Header;
		}

		Assert.Equal(("Resume at 12:34", true), (shown.Label, shown.PlayFromStart));
		Assert.Equal(At1234, shown.Dto()!.UserData!.PlaybackPositionTicks);
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory, InlineData("movie"), InlineData("episode")]
	public async Task OpenedJustAfterItsPlay_ThePlaceToldWhileItLoads_IsShown(string page)
	{
		var item = Title(page, 0);
		var id = item.Id!.Value;
		var held = new TaskCompletionSource<BaseItemDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_client.Setup(x => x.GetItem(id)).Returns(held.Task);
		var shown = Page(page);
		var opening = shown.Vm.OnNavigatedTo(item);
		ItemUserData.Publish(id, new UserItemDataDto { ItemId = id, PlaybackPositionTicks = At1234 });
		Answers(Title(page, At1234, id));
		held.SetResult(Title(page, 0, id));
		await opening;

		Assert.Equal("Resume at 12:34", shown.Label);
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory, InlineData("movie"), InlineData("episode")]
	public async Task AnotherTitlesMark_ARefusedOne_AndAPageLeft_ChangeNothing(string page)
	{
		var item = Title(page, At1234);
		var shown = await Open(page, item);

		ItemUserData.Publish(Guid.NewGuid(), new UserItemDataDto { Played = true });
		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), true)).ReturnsAsync((UserItemDataDto?)null);
		Assert.False(await ItemUserData.SetPlayedAsync(_client.Object, shown.Dto()!, true));
		Assert.Equal("Resume at 12:34", shown.Label);

		await shown.Vm.OnNavigatedFrom();
		ItemUserData.Publish(item.Id!.Value, new UserItemDataDto { Played = true });
		Assert.Equal("Resume at 12:34", shown.Label); // read again as it comes back, not while it isn't shown
	}

	[Theory, InlineData("movie"), InlineData("episode")]
	public async Task PlayWithNothingLoaded_OpensNoPlayer(string page)
	{
		var item = Title(page, 0);
		_client.Setup(x => x.GetItem(item.Id!.Value)).ReturnsAsync((BaseItemDto?)null);
		var shown = Page(page);
		await shown.Vm.OnNavigatedTo(item);
		Assert.True(shown.State.IsFailed);

		await shown.Play();
		await shown.FromStart();

		Assert.Empty(_opened);
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory, InlineData("movie"), InlineData("episode")]
	public async Task ATitleWithTwoVersions_ShowsItsDefaultSubtitle(string page)
	{
		var shown = await Open(page, Title(page, 0, versions: 2));
		Assert.Equal(1, shown.Subtitle()); // 0 is Off
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory]
	[InlineData("movie", null)]
	[InlineData("episode", null)]
	[InlineData("movie", 2)]
	[InlineData("episode", 2)]
	public async Task ATitleWithNoTracksListed_Opens(string page, int? subtitle)
	{
		var item = Title(page, 0);
		item.MediaStreams = [];
		item.MediaSources = [new MediaSourceInfo { DefaultSubtitleStreamIndex = subtitle }];
		var shown = await Open(page, item);
		Assert.Equal(LoadStatus.Loaded, shown.State.Status);
		await shown.Vm.OnNavigatedFrom();
	}

	// ---- a show's and a season's page ------------------------------------------------------------------------------------------

	private readonly BaseItemDto _series = new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Series, Name = "A show", UserData = new UserItemDataDto() };
	private readonly List<Guid> _ids = [.. Enumerable.Range(0, 13).Select(_ => Guid.NewGuid())]; // a season at real shape
	private BaseItemDto? _season;

	private BaseItemDto Season => _season ??= new() { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Season, Name = "Season 1", IndexNumber = 1, SeriesId = _series.Id, UserData = new UserItemDataDto() };

	private List<BaseItemDto> Episodes(int watched) => [.. _ids.Select((id, i) => new BaseItemDto
	{
		Id = id, Type = BaseItemDto_Type.Episode, Name = $"Part {i + 1}", IndexNumber = i + 1, ParentIndexNumber = 1, SeasonId = Season.Id, SeriesId = _series.Id,
		UserData = new UserItemDataDto { Played = i < watched, IsFavorite = i == 0 },
	})];

	private static BaseItemDtoQueryResult List(IEnumerable<BaseItemDto> items) => new() { Items = [.. items] };

	private void ServeShow(Func<int> watched)
	{
		Answers(_series);
		Answers(Season);
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>()))
			.ReturnsAsync((BaseItemDto parent, bool _) => List(parent.Id == _series.Id ? [Season] : Episodes(watched())));
		_client.Setup(x => x.GetSeriesEpisodes(_series.Id!.Value)).ReturnsAsync(() => List(Episodes(watched())));
	}

	private static async Task Until(Func<bool> done)
	{
		for (var i = 0; i < 250 && !done(); i++)
		{
			await Task.Delay(20);
		}
	}

	[Fact]
	public async Task TheSeasonsRefused_ThePageSaysSo_AndTryAgainShowsThem()
	{
		ServeShow(() => 2);
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((BaseItemDtoQueryResult?)null);
		_client.Setup(x => x.GetSeriesEpisodes(_series.Id!.Value)).ReturnsAsync((BaseItemDtoQueryResult?)null);
		var vm = new SeriesViewModel(_client.Object);
		await vm.OnNavigatedTo(_series);

		Assert.True(vm.State.IsLoaded);
		Assert.True(vm.HasEpisodeSection);
		Assert.False(vm.HasSelectedSeason); // no "Season details" link to nothing
		Assert.Equal(("Couldn't load the seasons.", true, "Try again"), (vm.EpisodesMessage, vm.EpisodesFailed, vm.EpisodesRetryText));

		// still refused: it still says so
		await vm.RetrySeasonCommand.ExecuteAsync(null);
		Assert.Equal(("Couldn't load the seasons.", true, false), (vm.EpisodesMessage, vm.EpisodesFailed, vm.IsLoadingEpisodes));

		ServeShow(() => 2);
		await vm.RetrySeasonCommand.ExecuteAsync(null);
		Assert.Equal(("", false, false), (vm.EpisodesMessage, vm.EpisodesFailed, vm.SeasonsFailed));
		Assert.Equal(Season.Id, vm.SelectedSeason?.Id);
		Assert.Equal(13, vm.Episodes.Count);
		Assert.Contains("E3", vm.PlayTarget.Label, StringComparison.Ordinal);
		await vm.OnNavigatedFrom();
	}

	/// <summary>The review of the title pages' fixes: Try again was disabled while it worked, and the section went away before a season was chosen.</summary>
	[Fact]
	public async Task TryAgainOnTheSeasons_StaysPressable_AndTheSectionStays_WhileTheyLoad()
	{
		ServeShow(() => 2);
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((BaseItemDtoQueryResult?)null);
		var vm = new SeriesViewModel(_client.Object);
		await vm.OnNavigatedTo(_series);

		var seasons = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		var asked = 0;
		ServeShow(() => 2);
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).Returns(() =>
		{
			asked++;
			return seasons.Task;
		});
		var hidden = 0;
		vm.PropertyChanged += (_, _) => hidden += vm.HasEpisodeSection ? 0 : 1;
		var first = vm.RetrySeasonCommand.ExecuteAsync(null);
		Assert.True(vm.RetrySeasonCommand.CanExecute(null)); // the button keeps the keyboard
		Assert.True(vm.EpisodesFailed);
		await vm.RetrySeasonCommand.ExecuteAsync(null); // pressed again: nothing more is asked
		Assert.Equal(1, asked);

		seasons.SetResult(List([Season]));
		await first;
		Assert.Equal((0, false, Season.Id, false), (hidden, vm.SeasonsFailed, vm.SelectedSeason?.Id, vm.EpisodesFailed));
		await vm.OnNavigatedFrom();
	}

	/// <summary>The review: Back tells a kept page the marks made while it was away once more: the page took each for a new one and read itself twice.</summary>
	[Theory]
	[InlineData("movie")]
	[InlineData("episode")]
	public async Task AMarkToldAgainAfterBack_IsShown_AndReadsTheTitleOnce(string page)
	{
		var item = Title(page, 0);
		var id = item.Id!.Value;
		var shown = await Open(page, item);
		await shown.Vm.OnNavigatedFrom();
		var asked = 0;
		var answer = new TaskCompletionSource<BaseItemDto?>();
		_client.Setup(x => x.GetItem(id)).Returns(() =>
		{
			asked++;
			return answer.Task;
		});
		var back = shown.Kept.Returned(item, stale: true);
		ItemUserData.PublishAgain(id, new UserItemDataDto { ItemId = id, PlaybackPositionTicks = At1234 });
		Assert.Equal(("Resume at 12:34", true), (shown.Label, shown.PlayFromStart));
		answer.SetResult(Title(page, At1234, id));
		await back;
		Assert.Equal(1, asked);
		Assert.Equal(("Resume at 12:34", true), (shown.Label, shown.PlayFromStart));
		await shown.Vm.OnNavigatedFrom();
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AMarkToldAgainAfterBackToAShow_MovesPlay_AndReadsTheSeasonsOnce(bool whileRefreshing)
	{
		ServeShow(() => 2);
		var vm = new SeriesViewModel(_client.Object);
		await vm.OnNavigatedTo(_series);
		await vm.OnNavigatedFrom();
		var seasons = new TaskCompletionSource<BaseItemDtoQueryResult?>();
		var asked = 0;
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).Returns((BaseItemDto parent, bool _) =>
		{
			asked += parent.Id == _series.Id ? 1 : 0;
			return parent.Id == _series.Id ? seasons.Task : Task.FromResult<BaseItemDtoQueryResult?>(List(Episodes(2)));
		});
		var back = ((IKeptOnBack)vm).Returned(_series, stale: true);
		if (!whileRefreshing)
		{
			seasons.SetResult(List([Season]));
			await back;
		}

		ItemUserData.PublishAgain(_ids[2], new UserItemDataDto { ItemId = _ids[2], Played = true });
		seasons.TrySetResult(List([Season]));
		await back;
		await Until(() => vm.PlayTarget.Label.Contains("E4", StringComparison.Ordinal));
		Assert.Contains("E4", vm.PlayTarget.Label, StringComparison.Ordinal);
		Assert.Equal(1, asked);
		await vm.OnNavigatedFrom();
	}

	[Fact]
	public async Task PlayWithNoTitle_OpensNoPlayer()
	{
		var navigation = new Mock<INavigationServiceCore>();
		var commands = new GlobalCommands(navigation.Object, _client.Object, Mock.Of<INavigationViewServiceCore>(), Mock.Of<FluentFin.Core.Settings.ISettings>());
		await commands.PlayDtoCommand.ExecuteAsync(null);
		Assert.Empty(navigation.Invocations);
	}

	/// <summary>The review: the title answered, then was told a new place, and the read asked again for it failed: the answer in hand was dropped.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ASecondReadThatFails_KeepsTheFirstAnswer_WithWhatWasTold(bool throws)
	{
		var id = Guid.NewGuid();
		var own = new OwnUserData(() => null, () => { });
		own.Listen(id);
		try
		{
			var asked = 0;
			var read = await own.Read(() =>
			{
				if (++asked > 1)
				{
					return throws ? Task.FromException<BaseItemDto?>(new HttpRequestException()) : Task.FromResult<BaseItemDto?>(null);
				}

				ItemUserData.Publish(id, new UserItemDataDto { ItemId = id, PlaybackPositionTicks = At1234 });
				return Task.FromResult<BaseItemDto?>(new BaseItemDto { Id = id, Name = "Kept 12312", UserData = new UserItemDataDto() });
			});
			Assert.Equal((2, "Kept 12312", At1234), (asked, read?.Name, read?.UserData?.PlaybackPositionTicks ?? -1));
		}
		finally
		{
			own.Stop();
		}
	}

	[Fact]
	public async Task TheSeasonsRefused_ThenBackOrAMark_ShowsThemWhenTheServerHasThem()
	{
		foreach (var way in new[] { "back", "mark" })
		{
			ServeShow(() => 2);
			_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync((BaseItemDtoQueryResult?)null);
			var vm = new SeriesViewModel(_client.Object);
			await vm.OnNavigatedTo(_series);
			Assert.True(vm.SeasonsFailed);

			ServeShow(() => 2);
			if (way == "back")
			{
				await vm.OnNavigatedFrom();
				await ((IKeptOnBack)vm).Returned(_series, stale: true);
			}
			else
			{
				ItemUserData.Publish(_series.Id!.Value, new UserItemDataDto { Played = false });
				await Until(() => vm.Episodes.Count == 13);
			}

			Assert.Equal((true, "", 13), (vm.HasSelectedSeason, vm.EpisodesMessage, vm.Episodes.Count));
			await vm.OnNavigatedFrom();
		}
	}

	[Fact]
	public async Task AShowWithNoSeasons_IsNotSaidToHaveFailed()
	{
		ServeShow(() => 0);
		_client.Setup(x => x.GetItems(It.IsAny<BaseItemDto>(), It.IsAny<bool>())).ReturnsAsync(List([]));
		var vm = new SeriesViewModel(_client.Object);
		await vm.OnNavigatedTo(_series);
		Assert.Equal((false, false, ""), (vm.HasEpisodeSection, vm.SeasonsFailed, vm.EpisodesMessage));
		await vm.OnNavigatedFrom();
	}

	[Fact]
	public async Task AnEpisodeMarkedWhileTheShowsEpisodesLoad_PlayGoesToTheNext()
	{
		ServeShow(() => 0);
		var held = new TaskCompletionSource<BaseItemDtoQueryResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_client.Setup(x => x.GetSeriesEpisodes(_series.Id!.Value)).Returns(held.Task);
		using var kept = new SeriesEpisodes(_client.Object, () => 0, TimeProvider.System, subscribe: true);
		var vm = new SeasonViewModel(_client.Object, kept);
		var opening = vm.OnNavigatedTo(Season);
		await Until(() => vm.Episodes is { Count: 13 });

		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), true)).ReturnsAsync(new UserItemDataDto { ItemId = _ids[0], Played = true });
		Assert.True(await ItemUserData.SetPlayedAsync(_client.Object, vm.Episodes[0], true));
		held.SetResult(List(Episodes(0))); // read before the mark
		await opening;
		await Until(() => vm.PlayTarget.Label.Contains("E2", StringComparison.Ordinal));

		Assert.Contains("E2", vm.PlayTarget.Label, StringComparison.Ordinal);
		_client.Verify(x => x.GetSeriesEpisodes(_series.Id!.Value), Times.Once); // no second download of the whole show
		await vm.OnNavigatedFrom();
	}

	[Theory, InlineData("series"), InlineData("season")]
	public async Task APlayToldWhileBacksRefreshIsOnItsWay_ReachesPlayAndTheRow(string page)
	{
		var watched = 0;
		var changes = 0;
		ServeShow(() => watched);
		using var kept = new SeriesEpisodes(_client.Object, () => changes, TimeProvider.System, subscribe: true);
		INavigationAware vm = page == "series" ? new SeriesViewModel(_client.Object, kept) : new SeasonViewModel(_client.Object, kept);
		string Play() => vm is SeriesViewModel s ? s.PlayTarget.Label : ((SeasonViewModel)vm).PlayTarget.Label;
		List<BaseItemDto> Rows() => vm is SeriesViewModel s ? s.Episodes : ((SeasonViewModel)vm).Episodes;
		await vm.OnNavigatedTo(page == "series" ? _series : Season);
		Assert.Contains("E1", Play(), StringComparison.Ordinal);
		await vm.OnNavigatedFrom();
		changes++;

		// the rows on screen put what they hear on their episode
		void Row(object? s, ItemUserDataChangedEventArgs e)
		{
			if (Rows().FirstOrDefault(x => x.Id == e.ItemId) is { } row)
			{
				row.UserData = e.UserData;
			}
		}

		var held = new TaskCompletionSource<BaseItemDtoQueryResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_client.Setup(x => x.GetItems(It.Is<BaseItemDto>(d => d.Id == Season.Id), It.IsAny<bool>())).Returns(held.Task);
		ItemUserData.Changed += Row;
		try
		{
			var back = ((IKeptOnBack)vm).Returned(page == "series" ? _series : Season, stale: true);
			await Task.Delay(50); // Play's own read is in; the season's list isn't
			watched = 1;
			ItemUserData.Publish(_ids[0], new UserItemDataDto { ItemId = _ids[0], Played = true });
			var stale = List(Episodes(0));
			_client.Setup(x => x.GetItems(It.Is<BaseItemDto>(d => d.Id == Season.Id), It.IsAny<bool>())).ReturnsAsync(() => List(Episodes(watched)));
			held.SetResult(stale);
			await back.WaitAsync(TimeSpan.FromSeconds(10));
		}
		finally
		{
			ItemUserData.Changed -= Row;
		}

		Assert.Contains("E2", Play(), StringComparison.Ordinal);
		Assert.Equal(true, Rows()[0].UserData?.Played);

		// and it goes on listening once back
		ItemUserData.Publish(_ids[1], new UserItemDataDto { ItemId = _ids[1], Played = true });
		await Until(() => Play().Contains("E3", StringComparison.Ordinal));
		Assert.Contains("E3", Play(), StringComparison.Ordinal);
		await vm.OnNavigatedFrom();
	}

	// ---- refusals ------------------------------------------------------------------------------------------------------------------

	[Fact]
	public async Task AResetTheServerRefused_SaysSo()
	{
		var film = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie, Name = "Reset 12312", UserData = new UserItemDataDto { PlaybackPositionTicks = At1234 } };
		_client.Setup(x => x.SetResumePosition(film.Id!.Value, 0)).ReturnsAsync(false);
		var said = new List<string>();
		void Hear(object? s, string text) => said.Add(text);
		ItemUserData.Refused += Hear;
		try
		{
			Assert.False(await ItemUserData.ResetProgressAsync(_client.Object, film));
		}
		finally
		{
			ItemUserData.Refused -= Hear;
		}

		Assert.StartsWith("Couldn't reset the watch progress of Reset 12312: ", Assert.Single(said, x => x.Contains("Reset 12312", StringComparison.Ordinal)), StringComparison.Ordinal);
		Assert.Equal(At1234, film.UserData!.PlaybackPositionTicks);
	}

	[Fact]
	public void AFavoriteTheServerDidntTake_IsSaidInTheButtonsWords()
	{
		var film = new BaseItemDto { Name = "Heat", Type = BaseItemDto_Type.Movie };
		Assert.Equal("Couldn't add Heat to your favorites", ItemUserData.FavoriteNotTaken(film, true));
		Assert.Equal("Couldn't remove Heat from your favorites", ItemUserData.FavoriteNotTaken(film, false));
	}

	[Fact]
	public async Task ASeasonMarksUndo_KeepsTheHeart_WhereTheServersAnswerDoesntSay()
	{
		ServeShow(() => 0);
		_client.Setup(x => x.SetPlayed(It.IsAny<BaseItemDto>(), true)).ReturnsAsync(new UserItemDataDto { ItemId = Season.Id, Played = true });
		_client.Setup(x => x.SetUserData(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<long>()))
			.ReturnsAsync((Guid id, bool played, long ticks) => new UserItemDataDto { ItemId = id, Played = played, PlaybackPositionTicks = ticks, IsFavorite = null }); // as Silo's
		UndoOffer? offer = null;
		void Offered(object? s, UndoOffer o) => offer = o;
		var hearts = new Dictionary<Guid, bool?>();
		void Hear(object? s, ItemUserDataChangedEventArgs e)
		{
			if (e.Partial)
			{
				hearts[e.ItemId] = e.UserData.IsFavorite;
			}
		}

		ItemUserData.UndoOffered += Offered;
		ItemUserData.Changed += Hear;
		try
		{
			Assert.True(await ItemUserData.SetPlayedAsync(_client.Object, Season, true));
			Assert.True(await offer!.Undo());
		}
		finally
		{
			ItemUserData.UndoOffered -= Offered;
			ItemUserData.Changed -= Hear;
		}

		Assert.True(hearts[_ids[0]]);
		Assert.False(hearts[_ids[1]]);
	}
}
