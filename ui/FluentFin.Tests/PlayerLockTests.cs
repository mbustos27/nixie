using System.Reactive;
using System.Reactive.Linq;
using FluentFin.Contracts.Services;
using FluentFin.Core;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Social;
using FluentFin.Core.Social.Inbox;
using FluentFin.Core.Social.Locks;
using FluentFin.Services;
using FluentFin.Tests.Mpv;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.26 (Watch together lock): the player page with a title that two friends watch only together. Nothing of a player runs while it is held, whichever
/// player is chosen, and leaving the page then stops and reports nothing.
/// </summary>
[Collection(SavedSignInCollection.Name)]
public sealed class PlayerLockTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "nixie-playerlock-" + Guid.NewGuid().ToString("N"));
	private readonly Core.Services.HomeCache _homeCache;
	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<IMediaPlayerController> _player = new();
	private readonly Mock<ISettings> _settings = new();
	private readonly Mock<Core.Mpv.IMpvBackend> _backend = new() { DefaultValue = DefaultValue.Mock };
	private readonly TaskCompletionSource _playing = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly InboxAddress _alex = InboxIdentity.Create("Alex").Me;
	private readonly FriendInbox _inbox;
	private readonly WatchTogetherSession _session = new(null, timer: false);
	private readonly WatchFlow _flow;
	private WatchLocks? _locks;

	static PlayerLockTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public PlayerLockTests()
	{
		Directory.CreateDirectory(_folder);
		_homeCache = TestHomeCache.In(_folder);
		var social = new SocialStore(Path.Combine(_folder, "social.json"), b => b, b => b);
		_inbox = new FriendInbox(Mock.Of<ILocalSettingsService>(), social, new FileInboxStore(Path.Combine(_folder, FileInboxStore.FileName), b => b, b => b), FriendInbox.ClaimFile(_folder));
		_flow = new WatchFlow(_session, social, _inbox);
		_client.SetupGet(x => x.BaseUrl).Returns("http://jf:8096");
		_client.Setup(x => x.GetMediaUrl(It.IsAny<BaseItemDto>(), It.IsAny<PlaybackSelection?>()))
			.ReturnsAsync(new MediaResponse(new Uri("http://jf:8096/videos/x/stream"), PlaybackProgressInfo_PlayMethod.DirectPlay, "session", "source", new MediaSourceInfo { MediaStreams = [] }));
		_client.Setup(x => x.Playing(It.IsAny<BaseItemDto>())).Callback(() => _playing.TrySetResult()).Returns(Task.CompletedTask);
		_player.DefaultValue = DefaultValue.Empty;
		foreach (var timed in new System.Linq.Expressions.Expression<Func<IMediaPlayerController, IObservable<TimeSpan>>>[] { x => x.DurationChanged, x => x.PositionChanged })
		{
			_player.SetupGet(timed).Returns(Observable.Never<TimeSpan>());
		}

		foreach (var plain in new System.Linq.Expressions.Expression<Func<IMediaPlayerController, IObservable<Unit>>>[] { x => x.Playing, x => x.Paused, x => x.Ended, x => x.Errored, x => x.Stopped, x => x.MediaLoaded })
		{
			_player.SetupGet(plain).Returns(Observable.Never<Unit>());
		}

		_player.SetupGet(x => x.VolumeChanged).Returns(Observable.Never<double>());
		_player.SetupGet(x => x.SubtitleText).Returns(Observable.Never<string>());
		VideoPlayerViewModel.LockPanelOf = () => new WatchLockPanel(_flow, _session, new FriendsSwitch(_inbox));
	}

	private sealed class Kept(params LockEntry[] all) : ILockStore
	{
		public LockLoad Read() => new(all);

		public bool Save(IReadOnlyList<LockEntry> entries) => true;
	}

	private LockEntry Entry(BaseItemDto item, bool agreed) => new(new string('a', 32), _alex.ToCode(), _alex.Id, "Alex", new PackTitle(PackTitle.Movie, "Example Film", Tmdb: "1001"),
		agreed ? new(LockWord.Ask, 1) : new(), agreed ? new(LockWord.Yes, 1) : new(LockWord.Ask, 1), agreed ? "p" : null, item.Id);

	private WatchLocks Use(LockEntry entry)
	{
		_locks = new WatchLocks(new Kept(entry), _inbox, () => "p");
		WatchLockGate.App = new WatchLockGate(_locks, new LockParty(_session, _flow), id => _client.Object.GetItem(id));
		return _locks;
	}

	public void Dispose()
	{
		WatchLockGate.App = null;
		_locks?.Dispose();
		_flow.Dispose();
		_session.Dispose();
		_homeCache.Dispose();
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	private VideoPlayerViewModel Page(MediaPlayerType player)
	{
		_settings.SetupGet(x => x.MediaPlayer).Returns(player);
		return new(_client.Object, new TrickplayViewModel(_client.Object), NullLogger<VideoPlayerViewModel>.Instance, Observable.Never<IOutboundWebSocketMessage>(), Mock.Of<INavigationService>(),
			_settings.Object, Mock.Of<ITaskBarProgress>(), new Core.Mpv.MpvPlaybackService(_backend.Object, _client.Object, NullLogger<Core.Mpv.MpvPlaybackService>.Instance), _homeCache)
		{
			ListenToKeyboard = false,
			MediaPlayer = _player.Object,
		};
	}

	/// <summary>The built-in players' cast button: the picker asks the gate, as it opens and at the press.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task A_held_title_is_sent_to_no_device_picked_from_a_player(bool agreed)
	{
		var film = new FakeLibrary(_client).AddMovie(resumeTicks: 0);
		_client.Setup(x => x.GetControllableSessions()).ReturnsAsync([new SessionInfoDto { Id = "tv" }]);
		_client.Setup(x => x.PlayOnSession(It.IsAny<string>(), It.IsAny<IEnumerable<Guid?>>())).ReturnsAsync(true);
		Use(Entry(film, agreed));
		List<string> said = [];
		void Hear(object? sender, string text) => said.Add(text);
		ItemUserData.Refused += Hear;
		try
		{
			Assert.Equal(agreed, await Dialogs.ViewModels.SessionPickerViewModel.IsHeldAsync(film));
			var picker = new Dialogs.ViewModels.SessionPickerViewModel(_client.Object);
			await picker.Initialize(film);
			picker.SelectedSesion = picker.Sessions.Single();
			await picker.PlayOnSession();
			Assert.Equal(agreed, picker.WasHeld);
			_client.Verify(x => x.PlayOnSession("tv", It.IsAny<IEnumerable<Guid?>>()), Times.Exactly(agreed ? 0 : 1));
			Assert.Equal(agreed ? 2 : 0, said.Count);
			Assert.All(said, line => Assert.Equal("You and Alex watch this only together.", line));
		}
		finally
		{
			ItemUserData.Refused -= Hear;
		}
	}

	[Theory]
	[InlineData(MediaPlayerType.Mpv)]
	[InlineData(MediaPlayerType.Vlc)]
	[InlineData(MediaPlayerType.Flyleaf)]
	[InlineData(MediaPlayerType.WindowsMediaPlayer)]
	public async Task A_held_title_starts_in_no_player_and_leaving_reports_nothing(MediaPlayerType player)
	{
		var film = new FakeLibrary(_client).AddMovie(resumeTicks: 5_000_000);
		Use(Entry(film, agreed: true));
		var page = Page(player);
		_backend.Invocations.Clear();
		var back = 0;
		page.GoBack = () => ++back > 0;

		var opening = page.OnNavigatedTo(new PlaybackRequest(film, null));
		await Task.Delay(300);

		Assert.False(opening.IsCompleted);
		Assert.Equal((true, "You and Alex watch this only together.", "Friends is off.", "Turn on"), (page.LockPanel!.IsOpen, page.LockPanel.Line, page.LockPanel.Detail, page.LockPanel.PrimaryText));
		page.LockPanel.NotNowCommand.Execute(null);
		Assert.Equal(1, back);
		await page.OnNavigatedFrom();
		await opening.WaitAsync(TimeSpan.FromSeconds(10));

		_player.Verify(x => x.Play(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<int?>()), Times.Never);
		_client.Verify(x => x.Playing(It.IsAny<BaseItemDto>()), Times.Never);
		_client.Verify(x => x.Stop(), Times.Never);
		Assert.Empty(_backend.Invocations.Where(i => i.Method.Name == nameof(Core.Mpv.IMpvBackend.SendAsync)));
		Assert.Null(page.LockPanel);
	}

	// 1.26.1: the first title goes out at once; the rest follows once it was looked at, without the locked one
	[Fact]
	public async Task Another_devices_mixed_list_plays_on_past_a_locked_title_and_says_so()
	{
		(SessionInfo.BaseUrl, SessionInfo.ServerId, SessionInfo.AccessToken) = ("http://jf:8096", "server-1", "the-token");
		SessionInfo.CurrentUser = new UserDto { Id = Guid.NewGuid(), Name = "alice" };
		SignInState.SignedIn();
		_settings.SetupGet(x => x.Servers).Returns([new() { Id = "server-1", DisplayName = "Home" }]);
		var library = new FakeLibrary(_client);
		BaseItemDto[] list = [library.AddMovie(), library.AddMovie(), library.AddMovie()];
		_locks = new WatchLocks(new Kept(Entry(list[1], agreed: true)), _inbox, () => "p");
		var look = new TaskCompletionSource();
		WatchLockGate.App = new WatchLockGate(_locks, new LockParty(_session, _flow), async id =>
		{
			if (id != list[0].Id)
			{
				await look.Task;
			}

			return list.Single(x => x.Id == id);
		});
		var backend = new RecordingBackend();
		_settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.Mpv);
		var page = new VideoPlayerViewModel(_client.Object, new TrickplayViewModel(_client.Object), NullLogger<VideoPlayerViewModel>.Instance, Observable.Never<IOutboundWebSocketMessage>(), Mock.Of<INavigationService>(),
			_settings.Object, Mock.Of<ITaskBarProgress>(), new Core.Mpv.MpvPlaybackService(backend, _client.Object, NullLogger<Core.Mpv.MpvPlaybackService>.Instance), _homeCache) { ListenToKeyboard = false };
		List<string> said = [];
		void Hear(object? sender, string text) => said.Add(text);
		ItemUserData.Refused += Hear;
		try
		{
			await page.OnNavigatedTo(Core.Mpv.BridgePlayRequest.FromPlaylist(list.Select(x => x.Id!.Value), 0, 0, null)).WaitAsync(TimeSpan.FromSeconds(10));
			Assert.Equal(["set_fullscreen", "play"], backend.Commands);
			Assert.Equal(list[0].Id!.Value.ToString("N"), (string?)Assert.Single(backend.Args("play")["itemIds"]!.AsArray()));
			look.SetResult();
			await page.RestOfQueueHandedOver.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.Equal([list[0].Id!.Value.ToString("N"), list[2].Id!.Value.ToString("N")], backend.Args("set_queue")["itemIds"]!.AsArray().Select(x => (string?)x));
			Assert.Equal("Skipped Example Film: you and Alex watch it together.", Assert.Single(said));
			Assert.NotEqual(true, page.LockPanel?.IsOpen);
		}
		finally
		{
			ItemUserData.Refused -= Hear;
			await page.OnNavigatedFrom();
		}
	}

	[Fact]
	public async Task Once_it_may_play_the_play_that_waited_starts()
	{
		var film = new FakeLibrary(_client).AddMovie(resumeTicks: 5_000_000);
		var locks = Use(Entry(film, agreed: true));
		var page = Page(MediaPlayerType.Vlc);
		var opening = page.OnNavigatedTo(new PlaybackRequest(film, null));
		await Task.Delay(100);
		Assert.True(page.LockPanel!.IsOpen);

		locks.Forget(_alex.Id);
		await _playing.Task.WaitAsync(TimeSpan.FromSeconds(10));
		await opening.WaitAsync(TimeSpan.FromSeconds(10));
		_player.Verify(x => x.SeekTo(TimeSpan.FromTicks(5_000_000)), Times.Once);
		Assert.False(page.LockPanel?.IsOpen == true);
		await page.OnNavigatedFrom();
	}

	[Fact]
	public async Task A_lock_agreed_while_it_plays_pauses_it_and_shows_why()
	{
		var film = new FakeLibrary(_client).AddMovie(resumeTicks: 0);
		var question = Entry(film, agreed: false);
		var locks = Use(question);
		var page = Page(MediaPlayerType.Vlc);
		await page.OnNavigatedTo(new PlaybackRequest(film, null));
		await _playing.Task.WaitAsync(TimeSpan.FromSeconds(10));
		var plays = true;
		_player.SetupGet(x => x.IsPlaying).Returns(() => plays);
		_player.Setup(x => x.Pause()).Callback(() => plays = false);

		Assert.True(locks.Answer(question, yes: true, film.Id).Done);
		for (var i = 0; i < 100 && (plays || page.LockPanel?.IsOpen != true); i++)
		{
			await Task.Delay(100);
		}

		Assert.False(plays);
		Assert.True(page.LockPanel!.IsOpen);
		await page.OnNavigatedFrom();
	}

	[Fact]
	public async Task A_party_with_somebody_else_does_not_start_a_held_title_here()
	{
		var film = new BaseItemDto { Id = Guid.NewGuid(), Type = BaseItemDto_Type.Movie };
		var navigation = new Mock<INavigationServiceCore>();
		string? said = null;
		var starter = new PartyStarter(navigation.Object, () => false, () => true, act => act(), () => null, () => null, () => { }, NullLogger.Instance)
		{
			HeldBy = item => Task.FromResult<LockEntry?>(Entry(item, agreed: true)),
			Say = text => said = text,
		};
		Assert.False(await starter.StartAsync(new(film), TimeSpan.Zero, false, () => true));
		Assert.Equal("You and Alex watch this only together.", said);
		navigation.Verify(x => x.NavigateTo(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>()), Times.Never);
	}
}
