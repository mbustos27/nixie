using System.Globalization;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Services;
using FluentFin.Core.Settings;
using FluentFin.Core.Tests;
using FluentFin.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11.1 (silo): a built-in player's play whose stream link runs out (Silo's signed reference lives with its plan, 24 h at most)
/// reopens at its spot on Silo's new plan, paused again if it was. Through the page's own wiring (the review's Minor 4): the page arrived at
/// with a built-in player, its play started by the player, the link made due by a report, the page's own subscription to
/// <see cref="SiloClient.StreamDue"/> reopening it; then the old stream's Stopped reports no stop, and (the review's Minor 3) while it
/// reopens no progress goes (the player may still say the old stream's time), and leaving then stops at the reopen's spot. The mpv player's
/// is the bridge's (<c>refresh_stream</c>).
/// </summary>
public sealed class SiloStreamLinkPageTests
{
	private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-02T08:00:00Z", CultureInfo.InvariantCulture);
	private static readonly TimeSpan Spot = TimeSpan.FromSeconds(86_300);

	static SiloStreamLinkPageTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<IMediaPlayerController> _player = new();
	private readonly Subject<Unit> _stopped = new();
	private readonly List<Uri> _opened = [];
	private DateTimeOffset _now = T0;
	private TimeSpan _position = TimeSpan.FromSeconds(30);
	private bool _playing = true;

	private (SiloClient Silo, SiloPlaybackFake Fake, BaseItemDto Film) Rig()
	{
		var fake = new SiloPlaybackFake { StreamLife = TimeSpan.FromHours(24), Now = () => _now };
		var api = new SiloApi(new HttpClient(fake), SiloPlaybackFake.Base);
		var playback = new SiloPlayback(new SiloApiTransport(api, "ACCESS-TOKEN-SECRET-77", SiloPlaybackFake.Profile)) { Delay = (_, _) => Task.CompletedTask, Now = () => _now };
		var silo = new SiloClient();
		silo.UsePlayback(new SiloPlays(playback, "1.11.1") { Now = () => _now }, builtInPlayer: () => SiloPlayer.WindowsMediaPlayer);
		var film = new BaseItemDto { Id = SiloPlaybackFake.Item, Name = "Pilot", Type = BaseItemDto_Type.Movie, MediaType = BaseItemDto_MediaType.Video };

		// the app's client, on a native Silo sign-in: its playback members are SiloClient's
		_client.Setup(x => x.GetItem(film.Id!.Value)).ReturnsAsync(film);
		_client.Setup(x => x.GetMediaUrl(It.IsAny<BaseItemDto>(), It.IsAny<PlaybackSelection?>())).Returns((BaseItemDto d, PlaybackSelection? s) => silo.GetMediaUrl(d, s));
		_client.Setup(x => x.Progress(It.IsAny<PlaybackProgressInfo>())).Returns((PlaybackProgressInfo i) => silo.Progress(i));
		_client.Setup(x => x.Stop()).Returns(() => silo.Stop());
		_client.Setup(x => x.Playing(It.IsAny<BaseItemDto>())).Returns(Task.CompletedTask);

		// the built-in player: its own time and state, and its Stopped as the old stream ends
		_player.SetupGet(x => x.Position).Returns(() => _position);
		_player.SetupGet(x => x.IsPlaying).Returns(() => _playing);
		_player.SetupGet(x => x.State).Returns(() => _playing ? MediaPlayerState.Playing : MediaPlayerState.Paused);
		_player.SetupGet(x => x.Stopped).Returns(_stopped);
		foreach (var never in new Action[]
		{
			() => _player.SetupGet(x => x.Playing).Returns(Observable.Never<Unit>()),
			() => _player.SetupGet(x => x.Paused).Returns(Observable.Never<Unit>()),
			() => _player.SetupGet(x => x.Ended).Returns(Observable.Never<Unit>()),
			() => _player.SetupGet(x => x.Errored).Returns(Observable.Never<Unit>()),
			() => _player.SetupGet(x => x.MediaLoaded).Returns(Observable.Never<Unit>()),
			() => _player.SetupGet(x => x.PositionChanged).Returns(Observable.Never<TimeSpan>()),
			() => _player.SetupGet(x => x.DurationChanged).Returns(Observable.Never<TimeSpan>()),
			() => _player.SetupGet(x => x.VolumeChanged).Returns(Observable.Never<double>()),
			() => _player.SetupGet(x => x.SubtitleText).Returns(Observable.Never<string>()),
		})
		{
			never();
		}

		_player.Setup(x => x.Play(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<int?>())).Returns((Uri u, int _, int? _) =>
		{
			lock (_opened)
			{
				_opened.Add(u);
			}

			return true;
		});
		return (silo, fake, film);
	}

	private VideoPlayerViewModel Page(SiloClient silo)
	{
		var settings = new Mock<ISettings>();
		settings.SetupGet(x => x.MediaPlayer).Returns(MediaPlayerType.WindowsMediaPlayer);
		settings.SetupGet(x => x.VolumeStep).Returns(5);
		return new(
			_client.Object,
			new TrickplayViewModel(_client.Object),
			NullLogger<VideoPlayerViewModel>.Instance,
			Observable.Empty<IOutboundWebSocketMessage>(),
			Mock.Of<INavigationService>(),
			settings.Object,
			Mock.Of<ITaskBarProgress>(),
			new Core.Mpv.MpvPlaybackService(new Mock<Core.Mpv.IMpvBackend> { DefaultValue = DefaultValue.Mock }.Object, _client.Object, NullLogger<Core.Mpv.MpvPlaybackService>.Instance),
			TestHomeCache.Unused(),
			null,
			silo)
		{ ListenToKeyboard = false };
	}

	private int Opened()
	{
		lock (_opened)
		{
			return _opened.Count;
		}
	}

	private static async Task Until(Func<bool> condition)
	{
		// a deadline, over as soon as it holds: 3 s was too short once on GitHub's runner (2026-12-21)
		for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(30) && !condition();)
		{
			await Task.Delay(10);
		}

		Assert.True(condition());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ABuiltInPlay_ReopensAtItsSpot_OnTheNewLink_AsItWas_AndItsOldStreamsStopReportsNoStop(bool paused)
	{
		var (silo, fake, film) = Rig();
		var vm = Page(silo);
		await vm.OnNavigatedTo(film);
		vm.MediaPlayer = _player.Object; // the page's player: it starts the play
		await Until(() => Opened() == 1 && fake.To("POST", "/progress").Any()); // the play, and the page's own first report (at 1 s)
		var first = vm.Playlist.SelectedItem!.Media!;

		_now = T0.AddHours(24) - TimeSpan.FromSeconds(80);
		_position = Spot;
		_playing = !paused;
		await silo.Progress(new PlaybackProgressInfo { SessionId = first.PlaybackSessionId, PositionTicks = Spot.Ticks, IsPaused = paused }); // a report: due
		await Until(() => Opened() == 2); // the page's own subscription reopened it

		var reopened = vm.Playlist.SelectedItem!.Media!;
		Assert.Equal(first.PlaybackSessionId, reopened.PlaybackSessionId); // the same play goes on
		Assert.NotEqual(first.Uri, reopened.Uri);
		Assert.Equal(reopened.Uri, _opened[1]);
		_player.Verify(x => x.SeekTo(Spot), Times.Once);
		_player.Verify(x => x.Pause(), paused ? Times.Once() : Times.Never());
		var replan = Assert.Single(fake.To("POST", "/replan"));
		Assert.Equal(("seek_reanchor", Spot.TotalSeconds), ((string)replan.Body!["operation"]!, replan.Body["position_seconds"]!.GetValue<double>()));

		_stopped.OnNext(Unit.Default); // the old stream let go: no stop report, the play goes on
		await Task.Delay(100);
		Assert.Empty(fake.To("DELETE", "/playback/"));
	}

	// the review's Minor 3: while it reopens, the player may still say the old stream's time: no report, and a leave stops at the spot
	[Fact]
	public async Task WhileItReopens_NoReportGoes_AndLeavingStopsAtTheReopensSpot()
	{
		var (silo, fake, film) = Rig();
		var vm = Page(silo);
		await vm.OnNavigatedTo(film);
		vm.MediaPlayer = _player.Object;
		await Until(() => Opened() == 1 && fake.To("POST", "/progress").Any());
		var first = vm.Playlist.SelectedItem!.Media!;
		_now = T0.AddHours(24) - TimeSpan.FromSeconds(80);
		_position = Spot;
		await silo.Progress(new PlaybackProgressInfo { SessionId = first.PlaybackSessionId, PositionTicks = Spot.Ticks });
		await Until(() => Opened() == 2);

		_position = TimeSpan.FromSeconds(172_600); // what a player can say mid-reopen (twice the spot): never saved
		await vm.OnNavigatedFrom();

		// the heartbeat may fill in meanwhile (at the last report's spot); the page's own report with the player's time never goes
		Assert.DoesNotContain(fake.To("POST", "/progress"), p => p.Body!["position"]!.GetValue<double>() > Spot.TotalSeconds + 60);
		var stop = Assert.Single(fake.To("DELETE", "/playback/"));
		Assert.Equal(Spot.TotalSeconds, stop.Body!["position"]!.GetValue<double>());
	}

	[Fact]
	public async Task ADueOfAnotherPlay_OrAPageWithNoPlay_ChangesNothing()
	{
		var (silo, fake, film) = Rig();
		var media = (await silo.GetMediaUrl(film))!;
		var vm = Page(silo);

		Assert.False(await vm.RestreamAsync(new SiloStreamRefreshed(media.PlaybackSessionId, null))); // no player yet
		var item = new PlaylistItem { Title = "Pilot", Dto = film, Media = media };
		vm.Playlist.Items.Add(item);
		vm.Playlist.SelectedItem = item;
		vm.MediaPlayer = _player.Object;
		Assert.False(await vm.RestreamAsync(new SiloStreamRefreshed("another-session", null)));
		_player.Verify(x => x.Play(It.IsAny<Uri>(), It.IsAny<int>(), It.IsAny<int?>()), Times.Never);
		Assert.Empty(fake.To("POST", "/replan"));
		Assert.False(vm.RestreamingNow);
	}
}
