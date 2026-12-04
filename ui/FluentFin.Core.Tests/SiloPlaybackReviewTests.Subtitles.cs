using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.11 (silo, S5): the review's Major 2, the sidecar subtitles' address (<see cref="SiloPlaybackReviewTests"/>).</summary>
public sealed partial class SiloPlaybackReviewTests
{
	// ---- Major 2: sidecar subtitles keep Silo's own address ----

	[Fact]
	public void ASidecarOnSilosAddress_IsUsedAsItIs_AndIsExternalWhateverThePlayMethod()
	{
		var silo = new MediaStream
		{
			Index = 4, Type = MediaStream_Type.Subtitle, IsExternal = false, IsExternalUrl = true,
			DeliveryMethod = MediaStream_DeliveryMethod.External, DeliveryUrl = "http://silo.test:8290/api/v2/stream/s1/subtitles/1.vtt?file_id=13&st=a%2Bb.c",
		};
		Assert.True(silo.UsesDeliveryUrl(PlaybackProgressInfo_PlayMethod.DirectStream)); // a remux carries no embedded subtitle
		Assert.Equal(silo.DeliveryUrl, silo.DeliveryAddress("http://jellyfin.test:8096")); // never joined to the base, never decoded

		// Jellyfin's own, as before: a path joined to the server's address, and only a transcode's embedded one by its url
		var jellyfin = new MediaStream
		{
			Index = 4, Type = MediaStream_Type.Subtitle, IsExternal = false,
			DeliveryMethod = MediaStream_DeliveryMethod.External, DeliveryUrl = "/Videos/x/Subtitles/4/0/Stream.subrip?ApiKey=k",
		};
		Assert.False(jellyfin.UsesDeliveryUrl(PlaybackProgressInfo_PlayMethod.DirectStream));
		Assert.True(jellyfin.UsesDeliveryUrl(PlaybackProgressInfo_PlayMethod.Transcode));
		Assert.Equal("http://jellyfin.test:8096/Videos/x/Subtitles/4/0/Stream.subrip?ApiKey=k", jellyfin.DeliveryAddress("http://jellyfin.test:8096"));
	}

	[Fact]
	public void ASubtitlesLogLine_NeverCarriesTheStreamReference()
	{
		var described = new MediaStream { Index = 4, DeliveryUrl = "http://silo.test/api/v2/stream/s1/subtitles/1.vtt?file_id=13&st=SECRET&token=T" }.Describe();
		Assert.DoesNotContain("SECRET", described, StringComparison.Ordinal);
		Assert.DoesNotContain("token=T", described, StringComparison.Ordinal);
		Assert.Contains("file_id=13", described, StringComparison.Ordinal);
	}

}
