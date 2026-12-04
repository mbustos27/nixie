using System.Text.Json.Nodes;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S5): Nixie's device profiles as protocol v3's capabilities (<see cref="SiloPlayCapabilities"/>): the backend's (mpv
/// plays what FFmpeg reads, narrowed by the viewer's "transcode" settings) and the built-in players'. What's kept, and what's lossy.
/// </summary>
public sealed class SiloPlayCapabilitiesTests
{
	/// <summary>The backend's <c>get_profile</c> as it sends it (utils.py), with every "transcode ..." setting on.</summary>
	private static JsonObject ShimProfile(bool settingsOn) => new()
	{
		["Name"] = "Nixie",
		["MaxStreamingBitrate"] = settingsOn ? 8_000_000 : 2_147_483_000_000L,
		["MaxStaticBitrate"] = 8_000_000,
		["TranscodingProfiles"] = new JsonArray(
			new JsonObject { ["Type"] = "Audio" },
			new JsonObject { ["Container"] = "ts", ["Type"] = "Video", ["Protocol"] = "hls", ["AudioCodec"] = "aac,mp3,ac3,opus,flac,vorbis", ["VideoCodec"] = "h264,h265,hevc,mpeg4,mpeg2video", ["MaxAudioChannels"] = "8" }),
		["DirectPlayProfiles"] = new JsonArray(new JsonObject { ["Type"] = "Video" }, new JsonObject { ["Type"] = "Audio" }, new JsonObject { ["Type"] = "Photo" }),
		["CodecProfiles"] = settingsOn
			? new JsonArray(
				Condition(null, ("LessThanEqual", "VideoBitDepth", "8")),
				Condition(null, ("NotEquals", "VideoRangeType", "DOVI")),
				Condition("hevc", ("Equals", "Width", "0")),
				Condition("h265", ("Equals", "Width", "0")),
				Condition(null, ("LessThanEqual", "Width", "1920"), ("LessThanEqual", "Height", "1080")))
			: new JsonArray(),
		["SubtitleProfiles"] = new JsonArray(
			new JsonObject { ["Format"] = "srt", ["Method"] = "External" },
			new JsonObject { ["Format"] = "ass", ["Method"] = "External" },
			new JsonObject { ["Format"] = "ass", ["Method"] = "Embed" },
			new JsonObject { ["Format"] = "pgssub", ["Method"] = "External" },
			new JsonObject { ["Format"] = "pgssub", ["Method"] = "Embed" }),
	};

	private static JsonObject Condition(string? codec, params (string Condition, string Property, string Value)[] conditions)
	{
		var o = new JsonObject
		{
			["Type"] = "Video",
			["Conditions"] = new JsonArray([.. conditions.Select(c => (JsonNode)new JsonObject { ["Condition"] = c.Condition, ["Property"] = c.Property, ["Value"] = c.Value })]),
		};
		if (codec is not null)
		{
			o["Codec"] = codec;
		}

		return o;
	}

	private static string[] Strings(JsonNode? array) => [.. ((JsonArray)array!).Select(x => (string)x!)];

	[Fact]
	public void Mpv_PlaysWhatFFmpegReads_AsFlatDeclaredLists()
	{
		var offer = SiloPlayCapabilities.FromProfileJson(ShimProfile(settingsOn: false), SiloPlayer.Mpv, "1.11.0");
		var caps = offer.Capabilities;
		Assert.Equal("declared", (string)caps["video_evidence"]!);
		Assert.Equal("declared", (string)caps["audio_evidence"]!);
		Assert.Equal(SiloPlayCapabilities.AnyVideo, Strings(caps["codecs_video"])); // "any" (no codec named) is FFmpeg's list
		Assert.Contains("truehd", Strings(caps["codecs_audio"]));
		Assert.Contains("mkv", Strings(caps["containers"]));
		Assert.True((bool)caps["hdr"]!);
		Assert.Equal([5, 8], ((JsonArray)caps["hdr_details"]!["dolby_vision_profiles"]!).Select(x => (int)x!).ToArray());
		Assert.Null(caps["max_resolution"]);
		Assert.Null(caps["video_decode"]);
		Assert.Null(offer.BandwidthCapKbps); // 2 Tbps is no cap

		var deliveries = offer.Context["deliveries"]!;
		var original = deliveries["original_http"]!;
		Assert.True((bool)original["enabled"]!);
		Assert.Contains("client_managed_dynamic_range_v1", Strings(original["validated_claims"])); // mpv tone-maps to the screen
		Assert.Contains("client_selected_audio_track_v1", Strings(original["validated_claims"]));  // and picks its own audio track
		Assert.True((bool)original["subtitles"]!["font_attachments"]!);
		Assert.True((bool)original["subtitles"]!["sidecar_bitmap"]!);
		Assert.Equal(["hls"], Strings(deliveries["hls"]!["containers"]));
		Assert.Equal(["h264", "hevc", "mpeg4", "mpeg2video"], Strings(deliveries["hls"]!["video_codecs"])); // the transcoding profile's, h265 named hevc
		Assert.False((bool)deliveries["hls"]!["subtitles"]!["embedded_text"]!);
		Assert.Equal("desktop", (string)offer.Context["form_factor"]!);
		Assert.Equal(3, (int)offer.Context["protocol_version"]!);
		Assert.Contains("paused_timeout_v1", offer.Features);
		Assert.DoesNotContain("header_authenticated_media_v1", offer.Features); // st-signed URLs: what mpv and the players open as they are
		Assert.All(((JsonObject)deliveries).Select(d => d.Value!), d => Assert.False((bool)d["auth_header_refresh"]!));
	}

	[Fact]
	public void TheViewersTranscodeSettings_NarrowWhatIsDeclared()
	{
		var offer = SiloPlayCapabilities.FromProfileJson(ShimProfile(settingsOn: true), SiloPlayer.Mpv, "1.11.0");
		var caps = offer.Capabilities;
		Assert.DoesNotContain("hevc", Strings(caps["codecs_video"]));                                    // "transcode HEVC"
		Assert.DoesNotContain("hevc", Strings(offer.Context["deliveries"]!["hls"]!["video_codecs"])); // not even copied into HLS
		Assert.Equal("1080p", (string)caps["max_resolution"]!);                                         // "transcode 4K"
		var bounds = ((JsonArray)caps["video_decode"]!).OfType<JsonObject>().ToList();
		Assert.All(bounds, b =>
		{
			Assert.Equal([8], ((JsonArray)b["bit_depths"]!).Select(x => (int)x!).ToArray());            // "transcode Hi10P"
			Assert.Equal(1920, (int)b["max_width"]!);
			Assert.Equal(1080, (int)b["max_height"]!);
		});
		Assert.Empty((JsonArray)caps["hdr_details"]!["dolby_vision_profiles"]!);                           // "transcode Dolby Vision"
		Assert.DoesNotContain("client_managed_dynamic_range_v1", Strings(offer.Context["deliveries"]!["original_http"]!["validated_claims"]));
		Assert.True((bool)caps["hdr"]!);                                                                  // HDR10 still plays
		Assert.Equal(8000, offer.BandwidthCapKbps);
	}

	[Fact]
	public void SdrOnly_ClaimsNoHdr()
	{
		var profile = ShimProfile(settingsOn: false);
		((JsonArray)profile["CodecProfiles"]!).Add(Condition(null, ("Equals", "VideoRangeType", "SDR")));
		var caps = SiloPlayCapabilities.FromProfileJson(profile, SiloPlayer.Mpv, "1.11.0").Capabilities;
		Assert.False((bool)caps["hdr"]!);
		Assert.False((bool)caps["hdr_details"]!["hdr10"]!);
	}

	[Fact]
	public void AlwaysTranscode_TurnsTheOriginalFileOff()
	{
		var profile = ShimProfile(settingsOn: false);
		profile["DirectPlayProfiles"] = new JsonArray();
		var offer = SiloPlayCapabilities.FromProfileJson(profile, SiloPlayer.Mpv, "1.11.0");
		Assert.False((bool)offer.Context["deliveries"]!["original_http"]!["enabled"]!);
		Assert.False((bool)offer.Context["deliveries"]!["progressive"]!["enabled"]!);
		Assert.True((bool)offer.Context["deliveries"]!["hls"]!["enabled"]!);
	}

	[Fact]
	public void Flyleaf_ItsOwnLists_NoDolbyVision_ItsCap()
	{
		var offer = SiloPlayCapabilities.FromProfile(DeviceProfiles.Flyleaf, SiloPlayer.Flyleaf, "1.11.0");
		var caps = offer.Capabilities;
		Assert.Contains("vp9", Strings(caps["codecs_video"]));
		Assert.Contains("webm", Strings(caps["containers"]));
		Assert.DoesNotContain("truehd", Strings(caps["codecs_audio"])); // not in its direct-play list
		Assert.Empty((JsonArray)caps["hdr_details"]!["dolby_vision_profiles"]!);
		Assert.DoesNotContain("client_managed_dynamic_range_v1", Strings(offer.Context["deliveries"]!["original_http"]!["validated_claims"]));
		Assert.DoesNotContain("client_selected_audio_track_v1", Strings(offer.Context["deliveries"]!["original_http"]!["validated_claims"]));
		Assert.Equal(12000, offer.BandwidthCapKbps);
		Assert.Equal("flyleaf", (string)offer.Context["device"]!["platform_details"]!["player"]!);
	}

	[Fact]
	public void NoProfile_IsMpvsDefaults()
	{
		var offer = SiloPlayCapabilities.FromProfileJson(null, SiloPlayer.Mpv, "");
		Assert.True((bool)offer.Context["deliveries"]!["original_http"]!["enabled"]!);
		Assert.Equal("0", (string)offer.Context["app_version"]!); // the contract requires one
		Assert.Null(offer.BandwidthCapKbps);
	}
}
