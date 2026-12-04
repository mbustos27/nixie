using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Kiota.Serialization.Json;

namespace FluentFin.Core.Services;

/// <summary>Nixie 1.11 (silo, S5): which player a play is for: what it can be trusted to do beyond its device profile.</summary>
public enum SiloPlayer
{
	/// <summary>The backend's mpv (the bridge): FFmpeg decodes, libass renders, libplacebo tone-maps; it picks its own audio track.</summary>
	Mpv,

	/// <summary>The built-in Flyleaf player.</summary>
	Flyleaf,

	/// <summary>The built-in Windows Media Player.</summary>
	WindowsMediaPlayer,
}

/// <summary>
/// Nixie 1.11 (silo, S5): what a player says it can do, in protocol v3's words: <see cref="Capabilities"/> (ClientCodecCapabilitiesV3),
/// <see cref="Context"/> (ClientPlaybackContextV3, with its three delivery classes), the <see cref="Features"/> Nixie keeps its promises
/// for, and the bandwidth cap. Made from a Jellyfin device profile by <see cref="SiloPlayCapabilities"/>.
/// </summary>
public sealed record SiloClientOffer(JsonObject Capabilities, JsonObject Context, IReadOnlyList<string> Features, long? BandwidthCapKbps);

/// <summary>
/// Nixie 1.11 (silo, S5): Nixie's device profiles (the backend's <c>get_profile</c>, sent in <c>get_play_info</c>'s body; Flyleaf's and the
/// Windows player's, <see cref="Contracts.Services.IDeviceProfileFactory"/>) translated into protocol v3's capabilities, once, for every
/// player path. The translation is lossy, and these are the losses (docs\SILO-PLAYBACK.md "Capabilities"):
/// <list type="number">
/// <item><b>Evidence is <c>declared</c></b>, for video and audio: Nixie can't enumerate a decoder's profiles, levels or sizes, so Silo
/// matches the flat codec lists (the web player's tier). No <c>exact</c> claim, so no validated audio passthrough either.</item>
/// <item><b>"Any" becomes a list.</b> A direct-play profile with no container or codec (the backend's: mpv plays what FFmpeg reads) becomes
/// fixed lists of the codecs and containers FFmpeg plays; anything off them is planned as a conversion.</item>
/// <item><b>Codec conditions kept:</b> a bit-depth ceiling, SDR only, no Dolby Vision, a width and height ceiling (as <c>video_decode</c>
/// bounds that narrow the lists, and <c>max_resolution</c>), and a codec ruled out (the backend's "transcode HEVC/AV1"). Every other
/// condition (levels, frame rates, bitrates, reference frames, audio channels) is dropped: Silo has no place for it.</item>
/// <item><b>HDR is the player's, not the display's.</b> Nixie can't read the screen's HDR from here, so <c>output.hdr_details</c> repeats
/// the player's; mpv tone-maps to whatever the screen is (<c>client_managed_dynamic_range_v1</c> on the original file), the built-in players
/// claim HDR10 and HLG only, and Dolby Vision is mpv's alone (profiles 5 and 8).</item>
/// <item><b>Subtitles become six switches</b> per delivery (sidecar and embedded, text and bitmap, ASS styling, fonts) instead of a format
/// list; sidecar font bundles aren't fetched, so fonts count only for mpv's original file.</item>
/// <item><b>Transcoding:</b> the transcoding profile's codecs become the <c>hls</c> class's (its container is <c>"hls"</c>, as Silo's web
/// player says it; Silo picks fMP4 or TS); its <c>ts</c> container and audio-channel ceiling are dropped.</item>
/// <item><b>Bitrate:</b> <c>MaxStreamingBitrate</c> becomes <c>bandwidth_cap_kbps</c> (none at 1 Gbps or more); <c>MaxStaticBitrate</c>
/// is dropped. A quality picked later is one of the plan's rungs (<c>available_qualities</c>), not a bitrate.</item>
/// </list>
/// </summary>
public static class SiloPlayCapabilities
{
	/// <summary>The client features Nixie keeps the promises of (Silo's v3 §2.1).</summary>
	public static IReadOnlyList<string> ClientFeatures { get; } =
	[
		"playback_plan_v3",
		"neutral_playback_v3_contract_v1",
		"seek_reanchor_v1",
		"direct_stream_resume_v1",
		"plan_source_duration_v1",
		"plan_active_quality_v1",
		"paused_timeout_v1",
	];

	/// <summary>What "any video codec" means: the ones FFmpeg's decoders play.</summary>
	public static IReadOnlyList<string> AnyVideo { get; } = ["h264", "hevc", "av1", "vp9", "vp8", "mpeg2video", "mpeg4", "vc1", "mpeg1video", "theora", "wmv3", "prores"];

	/// <summary>What "any audio codec" means.</summary>
	public static IReadOnlyList<string> AnyAudio { get; } =
		["aac", "ac3", "eac3", "truehd", "dts", "mp3", "mp2", "flac", "alac", "opus", "vorbis", "pcm_s16le", "pcm_s24le", "pcm_s16be", "pcm_bluray", "wmav2"];

	/// <summary>What "any container" means.</summary>
	public static IReadOnlyList<string> AnyContainer { get; } =
		["mkv", "mp4", "m4v", "mov", "webm", "avi", "ts", "m2ts", "mpegts", "flv", "ogg", "ogv", "wmv", "asf", "3gp", "mpg", "mpeg", "vob"];

	/// <summary>The progressive class: Silo remuxes into MP4 (or Matroska).</summary>
	public static IReadOnlyList<string> ProgressiveContainers { get; } = ["mp4", "mkv", "webm"];

	/// <summary>A bandwidth cap at or over this (1 Gbps) is no cap.</summary>
	public const long NoCapKbps = 1_000_000;

	private static readonly string[] TextSubtitles = ["srt", "subrip", "vtt", "webvtt", "ass", "ssa", "mov_text", "ttml", "smi", "sub", "microdvd", "text"];
	private static readonly string[] BitmapSubtitles = ["pgs", "pgssub", "hdmv_pgs_subtitle", "dvdsub", "dvd_subtitle", "dvbsub", "dvb_subtitle", "idx", "xsub"];

	/// <summary>A Jellyfin <see cref="DeviceProfile"/> (the built-in players'), translated.</summary>
	public static SiloClientOffer FromProfile(DeviceProfile? profile, SiloPlayer player, string appVersion) => FromProfileJson(ProfileJson(profile), player, appVersion);

	/// <summary>A Jellyfin <see cref="DeviceProfile"/> as the JSON it is sent as (PascalCase); null for none.</summary>
	public static JsonObject? ProfileJson(DeviceProfile? profile)
	{
		if (profile is null)
		{
			return null;
		}

		using var writer = new JsonSerializationWriter();
		writer.WriteObjectValue(null, profile);
		using var content = writer.GetSerializedContent();
		return JsonNode.Parse(content) as JsonObject;
	}

	/// <summary>A Jellyfin device profile as its JSON (PascalCase: the backend's, in <c>get_play_info</c>'s <c>body.DeviceProfile</c>), translated.</summary>
	public static SiloClientOffer FromProfileJson(JsonObject? profile, SiloPlayer player, string appVersion)
	{
		var facts = Facts.Of(profile);
		var mpv = player == SiloPlayer.Mpv;
		var video = facts.Video(facts.DirectVideo);
		var audio = facts.Audio(facts.DirectAudio);
		var hdr = !facts.SdrOnly;
		var dolbyVision = hdr && mpv && !facts.NoDolbyVision;
		var hdrDetails = new JsonObject
		{
			["hdr10"] = hdr,
			["hdr10_plus"] = hdr,
			["hlg"] = hdr,
			["dolby_vision_profiles"] = Array(dolbyVision ? [5, 8] : []),
		};

		var capabilities = new JsonObject
		{
			["video_evidence"] = "declared",
			["audio_evidence"] = "declared",
			["codecs_video"] = Array(video),
			["codecs_video_hardware"] = new JsonArray(),
			["codecs_audio"] = Array(audio),
			["containers"] = Array(facts.DirectContainers ?? AnyContainer),
			["hdr"] = hdr,
			["hdr_details"] = hdrDetails.DeepClone(),
		};

		if (facts.MaxHeight is { } height)
		{
			capabilities["max_resolution"] = height <= 480 ? "480p" : height <= 720 ? "720p" : height <= 1080 ? "1080p" : height <= 2160 ? "2160p" : "4320p";
		}

		if (facts.MaxBitDepth is not null || facts.MaxWidth is not null || facts.MaxHeight is not null)
		{
			var bounds = new JsonArray();
			foreach (var codec in video)
			{
				var entry = new JsonObject { ["codec"] = codec, ["hardware"] = false };
				if (facts.MaxBitDepth is { } depth)
				{
					entry["bit_depths"] = Array(Enumerable.Range(8, Math.Max(1, depth - 7)).Where(x => x is 8 or 10 or 12).ToArray());
				}

				if (facts.MaxWidth is { } w)
				{
					entry["max_width"] = w;
				}

				if (facts.MaxHeight is { } h)
				{
					entry["max_height"] = h;
				}

				bounds.Add(entry);
			}

			capabilities["video_decode"] = bounds;
		}

		var original = Delivery(facts.DirectPlay, facts.DirectContainers ?? AnyContainer, video, audio, Subtitles(facts, embedded: true, fonts: mpv), hdrDetails);
		var claims = (JsonArray)original["validated_claims"]!;
		if (mpv && hdr && !facts.NoDolbyVision)
		{
			claims.Add("client_managed_dynamic_range_v1"); // mpv tone-maps HDR and Dolby Vision to the screen it has
		}

		if (mpv)
		{
			claims.Add("client_selected_audio_track_v1"); // mpv selects the audio track of the original file itself
		}

		var hlsVideo = facts.Video(facts.HlsVideo);
		var hlsAudio = facts.Audio(facts.HlsAudio);
		var context = new JsonObject
		{
			["protocol_version"] = SiloStartRequest.Protocol,
			["form_factor"] = "desktop",
			["app_version"] = string.IsNullOrWhiteSpace(appVersion) ? "0" : appVersion,
			["device"] = new JsonObject
			{
				["platform"] = "windows",
				["os_version"] = Environment.OSVersion.Version.ToString(),
				["platform_details"] = new JsonObject { ["player"] = player.ToString().ToLowerInvariant() },
			},
			["output"] = new JsonObject { ["hdr_details"] = hdrDetails.DeepClone() },
			["deliveries"] = new JsonObject
			{
				["original_http"] = original,
				["progressive"] = Delivery(facts.DirectPlay, ProgressiveContainers, video, audio, Subtitles(facts, embedded: true, fonts: false), hdrDetails),
				["hls"] = Delivery(facts.Hls, ["hls"], hlsVideo.Count > 0 ? hlsVideo : ["h264"], hlsAudio.Count > 0 ? hlsAudio : ["aac"],
					Subtitles(facts, embedded: false, fonts: false), hdrDetails),
			},
		};

		long? cap = facts.MaxStreamingBitrate is > 0 and var bps && bps / 1000 < NoCapKbps ? Math.Max(1, bps / 1000) : null;
		return new SiloClientOffer(capabilities, SiloDeliveries.AskForSignedUrls(context), ClientFeatures, cap); // S0's rule: media by st, never by headers
	}

	private static JsonObject Delivery(bool enabled, IReadOnlyList<string> containers, IReadOnlyList<string> video, IReadOnlyList<string> audio, JsonObject subtitles, JsonObject hdr) => new()
	{
		["enabled"] = enabled,
		["supported_on_device"] = true,
		["containers"] = Array(containers),
		["video_codecs"] = Array(video),
		["audio_decode_codecs"] = Array(audio),
		["audio_passthrough_codecs"] = new JsonArray(),
		["hdr_details"] = hdr.DeepClone(),
		["subtitles"] = subtitles,
		["features"] = new JsonArray(),
		["auth_header_refresh"] = false,
		["validated_claims"] = new JsonArray(),
		["transformations"] = new JsonArray(),
	};

	private static JsonObject Subtitles(Facts facts, bool embedded, bool fonts)
	{
		bool Any(IEnumerable<string> formats, IEnumerable<string> kinds) => formats.Any(f => kinds.Contains(f, StringComparer.OrdinalIgnoreCase));
		return new JsonObject
		{
			["sidecar_text"] = Any(facts.SubExternal, TextSubtitles),
			["ass_styling"] = Any(facts.SubExternal.Concat(facts.SubEmbed), ["ass", "ssa"]),
			["embedded_text"] = embedded && Any(facts.SubEmbed, TextSubtitles),
			["embedded_bitmap"] = embedded && Any(facts.SubEmbed, BitmapSubtitles),
			["sidecar_bitmap"] = Any(facts.SubExternal, BitmapSubtitles),
			["font_attachments"] = fonts && Any(facts.SubEmbed, ["ass", "ssa"]),
		};
	}

	private static JsonArray Array(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v)!)]);

	private static JsonArray Array(IEnumerable<int> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v)!)]);

	/// <summary>The device profile's facts Silo has a place for.</summary>
	private sealed class Facts
	{
		public bool DirectPlay;
		public IReadOnlyList<string>? DirectContainers, DirectVideo, DirectAudio;
		public bool Hls;
		public IReadOnlyList<string>? HlsVideo, HlsAudio;
		public int? MaxBitDepth, MaxWidth, MaxHeight;
		public bool SdrOnly, NoDolbyVision;
		public readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase);
		public readonly List<string> SubEmbed = [], SubExternal = [];
		public long? MaxStreamingBitrate;

		/// <summary>A codec list ("any" when null), less the codecs ruled out.</summary>
		public IReadOnlyList<string> Video(IReadOnlyList<string>? list) => [.. (list ?? AnyVideo).Where(c => !Excluded.Contains(c))];

		public IReadOnlyList<string> Audio(IReadOnlyList<string>? list) => list ?? AnyAudio;

		public static Facts Of(JsonObject? profile)
		{
			var facts = new Facts();
			if (profile is null)
			{
				// no profile: what mpv plays
				facts.DirectPlay = true;
				facts.Hls = true;
				facts.SubEmbed.AddRange(["srt", "ass", "pgssub"]);
				facts.SubExternal.AddRange(["srt", "ass"]);
				return facts;
			}

			facts.MaxStreamingBitrate = Long(profile, "MaxStreamingBitrate");
			// a direct-play profile that names no container (or codec) plays any; otherwise the union of the profiles' lists
			HashSet<string> containers = new(StringComparer.OrdinalIgnoreCase), video = new(StringComparer.OrdinalIgnoreCase), audio = new(StringComparer.OrdinalIgnoreCase);
			bool anyContainer = false, anyVideo = false, anyAudio = false;
			foreach (var direct in Objects(profile, "DirectPlayProfiles").Where(x => Is(x, "Type", "Video")))
			{
				facts.DirectPlay = true;
				anyContainer |= Add(containers, List(direct, "Container"));
				anyVideo |= Add(video, List(direct, "VideoCodec"));
				anyAudio |= Add(audio, List(direct, "AudioCodec"));
			}

			facts.DirectContainers = anyContainer || containers.Count == 0 ? null : [.. containers];
			facts.DirectVideo = anyVideo || video.Count == 0 ? null : [.. video];
			facts.DirectAudio = anyAudio || audio.Count == 0 ? null : [.. audio];

			foreach (var transcode in Objects(profile, "TranscodingProfiles").Where(x => Is(x, "Type", "Video") && (Is(x, "Protocol", "hls") || Is(x, "Protocol", "Hls"))))
			{
				facts.Hls = true;
				facts.HlsVideo = Normalized(List(transcode, "VideoCodec")) is { Count: > 0 } v ? v : facts.HlsVideo;
				facts.HlsAudio = Normalized(List(transcode, "AudioCodec")) is { Count: > 0 } a ? a : facts.HlsAudio;
			}

			foreach (var codecProfile in Objects(profile, "CodecProfiles").Where(x => Is(x, "Type", "Video")))
			{
				var codecs = Normalized(List(codecProfile, "Codec"));
				foreach (var condition in Objects(codecProfile, "Conditions"))
				{
					var property = Text(condition, "Property");
					var op = Text(condition, "Condition");
					var value = Text(condition, "Value") ?? "";
					int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number);
					switch (property, op)
					{
						case ("Width", "Equals") when number == 0 && codecs.Count > 0:
							foreach (var c in codecs)
							{
								facts.Excluded.Add(c);
							}

							break;
						case ("VideoBitDepth", "LessThanEqual"):
							facts.MaxBitDepth = Math.Min(facts.MaxBitDepth ?? int.MaxValue, number);
							break;
						case ("Width", "LessThanEqual"):
							facts.MaxWidth = Math.Min(facts.MaxWidth ?? int.MaxValue, number);
							break;
						case ("Height", "LessThanEqual"):
							facts.MaxHeight = Math.Min(facts.MaxHeight ?? int.MaxValue, number);
							break;
						case ("VideoRangeType", "Equals") when value.Equals("SDR", StringComparison.OrdinalIgnoreCase):
							facts.SdrOnly = true;
							break;
						case ("VideoRangeType", "NotEquals") when value.StartsWith("DOVI", StringComparison.OrdinalIgnoreCase):
							facts.NoDolbyVision = true;
							break;
					}
				}
			}

			foreach (var sub in Objects(profile, "SubtitleProfiles"))
			{
				var format = Text(sub, "Format");
				if (string.IsNullOrEmpty(format))
				{
					continue;
				}

				switch (Text(sub, "Method"))
				{
					case "Embed":
						facts.SubEmbed.Add(format);
						break;
					case "External":
						facts.SubExternal.Add(format);
						break;
				}
			}

			return facts;
		}

		// adds a profile's list to the union; true when it names none (any)
		private static bool Add(HashSet<string> union, IReadOnlyList<string> list)
		{
			var normalized = Normalized(list);
			union.UnionWith(normalized);
			return normalized.Count == 0;
		}

		private static IReadOnlyList<string> Normalized(IReadOnlyList<string> list) =>
			[.. list.Select(x => x.Trim().ToLowerInvariant() switch { "h265" => "hevc", var other => other }).Where(x => x.Length > 0).Distinct()];

		private static IReadOnlyList<string> List(JsonObject o, string name) => Text(o, name) is { } text ? text.Split(',', StringSplitOptions.RemoveEmptyEntries) : [];

		private static IEnumerable<JsonObject> Objects(JsonObject o, string name) => o[name] is JsonArray a ? a.OfType<JsonObject>() : [];

		private static bool Is(JsonObject o, string name, string value) => string.Equals(Text(o, name), value, StringComparison.OrdinalIgnoreCase);

		private static string? Text(JsonObject o, string name) => o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

		private static long? Long(JsonObject o, string name) => SiloJson.Long(o[name]);
	}
}
