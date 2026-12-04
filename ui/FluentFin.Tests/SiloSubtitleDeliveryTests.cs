using System.Reactive.Linq;
using FluentFin.Contracts.Services;
using FluentFin.Core.Contracts.Services;
using FluentFin.Core.Settings;
using FluentFin.Services;
using FluentFin.ViewModels;
using Jellyfin.Sdk.Generated.Models;
using Jellyfin.Sdk.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.11 (silo, S5; the review's Major 2): a built-in player on a Silo plan opens a sidecar subtitle at Silo's own address, as Silo gave
/// it (its signed reference byte for byte), never joined to the server's address; and on a remux (DirectStream), where the stream carries no
/// embedded subtitle, Silo's sidecar of an embedded track is opened as a file, not looked for as a track.
/// </summary>
public sealed class SiloSubtitleDeliveryTests
{
	private const string Silo = "http://127.0.0.1:8290";
	private const string Sidecar = Silo + "/api/v2/stream/s-1/subtitles/1.vtt?file_id=13&embedded_stream_index=4&st=abc.DEF-ghi_jkl";

	private readonly Mock<IJellyfinClient> _client = new();
	private readonly Mock<IMediaPlayerController> _player = new();

	static SiloSubtitleDeliveryTests() => ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp();

	public SiloSubtitleDeliveryTests() => _client.SetupGet(x => x.BaseUrl).Returns(Silo);

	[Theory]
	[InlineData(PlaybackProgressInfo_PlayMethod.DirectStream)]
	[InlineData(PlaybackProgressInfo_PlayMethod.Transcode)]
	public async Task SilosSidecar_IsOpenedAtItsOwnAddress(PlaybackProgressInfo_PlayMethod playMethod)
	{
		var subtitle = new MediaStream
		{
			Index = 4, Type = MediaStream_Type.Subtitle, Codec = "subrip", IsExternal = false, IsExternalUrl = true,
			DeliveryMethod = MediaStream_DeliveryMethod.External, DeliveryUrl = Sidecar,
		};
		var source = new MediaSourceInfo
		{
			Id = "03000000000000000000000000000013",
			MediaStreams = [new MediaStream { Index = 0, Type = MediaStream_Type.Video, Codec = "h264" }, new MediaStream { Index = 1, Type = MediaStream_Type.Audio, Codec = "aac" }, subtitle],
		};
		var response = new MediaResponse(new Uri(Silo + "/api/v2/playback/transcode/s-1/master.m3u8?st=abc"), playMethod, "s-1", source.Id, source);

		await CreateViewModel().OpenSubtitlesWhenReady(_player.Object, new PlaylistItem { Title = "t", Dto = new BaseItemDto { Id = Guid.NewGuid() }, Media = response }, response, subtitle);

		_player.Verify(x => x.OpenExternalSubtitleTrack(Sidecar), Times.Once); // exactly Silo's, not BaseUrl + "/" + it, nor decoded
		_player.Verify(x => x.OpenInternalSubtitleTrack(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
	}

	private VideoPlayerViewModel CreateViewModel() => new(
		_client.Object,
		new TrickplayViewModel(_client.Object),
		NullLogger<VideoPlayerViewModel>.Instance,
		Observable.Empty<IOutboundWebSocketMessage>(),
		Mock.Of<INavigationService>(),
		Mock.Of<ISettings>(),
		Mock.Of<ITaskBarProgress>(),
		new Core.Mpv.MpvPlaybackService(new Mock<Core.Mpv.IMpvBackend> { DefaultValue = DefaultValue.Mock }.Object, _client.Object, NullLogger<Core.Mpv.MpvPlaybackService>.Instance),
		TestHomeCache.Unused());
}
