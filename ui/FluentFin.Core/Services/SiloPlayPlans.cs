using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S5): one file's tracks as Jellyfin numbers them (a <c>MediaStream.Index</c>) and as Silo does (its ordinals), from the
/// file's version in <c>watch/{id}</c> or <c>catalog/items/{id}</c> (the same fields: <c>video_tracks</c>, <c>audio_tracks</c>,
/// <c>subtitle_tracks</c>). The numbering is the one Silo's Jellyfin layer gives the same file (checked on the QA server): the video tracks
/// first (0…), then the audio tracks in order, then each subtitle at its own <c>index</c> (embedded ones at their stream index, sidecars
/// after them). Silo addresses audio by its ordinal among the audio tracks, and subtitles by one combined ordinal: the sidecar files first,
/// then the embedded tracks in stream order, then downloaded ones (v3 §8). S2's media sources number the same way, so a track picked on
/// an item's page is the one asked for here.
/// </summary>
public sealed class SiloTrackMap
{
	private readonly List<int> _audio = [];
	private readonly List<(int Index, bool External)> _subtitles = [];

	/// <summary>The file's version as Silo answered it (a <c>FileVersion</c> or <c>WatchFileVersion</c>), kept for the media source.</summary>
	public JsonElement Version { get; }

	/// <summary>The file's id (<c>file_id</c>).</summary>
	public string FileId { get; }

	public int VideoCount { get; }

	private SiloTrackMap(JsonElement version)
	{
		Version = version.Clone();
		FileId = Text(version, "file_id") ?? "";
		VideoCount = Count(version, "video_tracks") is var v && v > 0 ? v : 1;
		var audio = Count(version, "audio_tracks");
		for (var i = 0; i < audio; i++)
		{
			_audio.Add(VideoCount + i);
		}

		var next = VideoCount + audio;
		if (version.TryGetProperty("subtitle_tracks", out var subs) && subs.ValueKind == JsonValueKind.Array)
		{
			foreach (var s in subs.EnumerateArray())
			{
				var index = s.TryGetProperty("index", out var x) && x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var n) ? n : next;
				_subtitles.Add((index, s.TryGetProperty("external", out var e) && e.ValueKind == JsonValueKind.True));
				next = Math.Max(next, index) + 1;
			}
		}
	}

	/// <summary>The map of a file's version.</summary>
	public static SiloTrackMap Of(JsonElement version) => new(version);

	/// <summary>The audio track's Silo ordinal of a Jellyfin index; null when no audio track has it.</summary>
	public int? AudioOrdinal(int index) => _audio.IndexOf(index) is >= 0 and var ordinal ? ordinal : null;

	/// <summary>The Jellyfin index of an audio ordinal; null when the file has no such track.</summary>
	public int? AudioIndex(int ordinal) => ordinal >= 0 && ordinal < _audio.Count ? _audio[ordinal] : null;

	public int AudioCount => _audio.Count;

	/// <summary>Each listed subtitle's Jellyfin index, in the version's own order.</summary>
	internal IReadOnlyList<int> SubtitleIndexes => [.. _subtitles.Select(s => s.Index)];

	/// <summary>The sidecars first (in index order), then the embedded tracks (in stream order): Silo's combined order.</summary>
	private List<int> CombinedOrder() =>
		[.. _subtitles.Where(s => s.External).OrderBy(s => s.Index).Select(s => s.Index), .. _subtitles.Where(s => !s.External).OrderBy(s => s.Index).Select(s => s.Index)];

	/// <summary>The subtitle's Silo combined ordinal of a Jellyfin index; null when no subtitle has it.</summary>
	public int? SubtitleOrdinal(int index) => CombinedOrder().IndexOf(index) is >= 0 and var ordinal ? ordinal : null;

	/// <summary>
	/// The Jellyfin index of a combined ordinal: the file's own subtitles, then ones the file's version doesn't list (downloaded after the
	/// scan) numbered after its last index.
	/// </summary>
	public int SubtitleIndex(int combined)
	{
		var order = CombinedOrder();
		if (combined >= 0 && combined < order.Count)
		{
			return order[combined];
		}

		var last = Math.Max(VideoCount + _audio.Count - 1, _subtitles.Count > 0 ? _subtitles.Max(s => s.Index) : -1);
		return last + 1 + (combined - order.Count);
	}

	/// <summary>Silo's id of a track (<c>file:{file_id}:{kind}:{ordinal}</c>).</summary>
	public string TrackId(string kind, int ordinal) => $"file:{FileId}:{kind}:{ordinal.ToString(CultureInfo.InvariantCulture)}";

	internal static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
		? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
		: null;

	private static int Count(JsonElement e, string name) => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : 0;
}

/// <summary>
/// Nixie 1.11 (silo, S5): a JSON number however it was made: parsed from text, or a <see cref="JsonValue"/> made from an <c>int</c> (whose
/// <c>TryGetValue&lt;long&gt;</c> says no). Null for anything else.
/// </summary>
internal static class SiloJson
{
	public static double? Number(JsonNode? node) =>
		node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

	public static long? Long(JsonNode? node) =>
		node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.ToJsonString() is var text
			? long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n
			: double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d is >= long.MinValue and <= long.MaxValue ? (long)d : null
			: null;

	public static string? Text(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

	public static int? Int(JsonNode? node) => Long(node) is { } n && n is >= int.MinValue and <= int.MaxValue ? (int)n : null;
}

/// <summary>A play Silo won't make: its reason, Nixie's plain words for it, and whether trying again can help. Silo's own message is for the log.</summary>
public sealed record SiloRefusal(string Reason, string Words, bool Retryable, string SiloMessage);

/// <summary>
/// Nixie 1.11 (silo, S5): a protocol v3 plan as the <c>PlaybackInfoResponse</c> Nixie's players and the backend already read (docs\BRIDGE.md
/// §7, <c>get_play_info</c>), and a terminal refusal as plain words.
/// </summary>
public static class SiloPlayPlans
{
	/// <summary>
	/// The plan as a <c>PlaybackInfoResponse</c> (Jellyfin's JSON, PascalCase): one media source whose <c>TranscodingUrl</c> (and
	/// <c>Path</c>) is the plan's stream URL, absolute and as Silo gave it (its signed reference <c>st</c> in it), its tracks numbered as
	/// <see cref="SiloTrackMap"/> does with each subtitle's delivery (embedded in the original file, else Silo's sidecar URL, else burned in),
	/// and <c>NixieSilo</c>: the delivery, the plan, the timeline (offset, where the player starts, the seek window), the stream's own headers,
	/// when its reference expires, why Silo chose it and what it does to the file, the quality rungs, and the subtitle Silo selected.
	/// </summary>
	public static JsonObject ToPlaybackInfo(SiloPlaybackPlan plan, string sessionId, SiloTrackMap tracks, string baseAddress, bool subtitlesOff = false)
	{
		ArgumentNullException.ThrowIfNull(plan);
		ArgumentNullException.ThrowIfNull(tracks);
		var url = SiloUrls.Resolve(baseAddress, plan.Stream.Url) ?? "";
		var original = plan.Delivery == SiloDeliveries.OriginalHttp;
		var hls = plan.Delivery is SiloDeliveries.RemuxHls or SiloDeliveries.TranscodeHls;
		var version = tracks.Version;
		var source = plan.Source;
		var duration = SiloJson.Number(source?["duration_seconds"]) is { } sec ? sec
			: version.TryGetProperty("duration_seconds", out var vd) && vd.TryGetDouble(out var vds) ? vds
			: version.TryGetProperty("duration", out var vd2) && vd2.TryGetDouble(out var vds2) ? vds2 : 0;

		var streams = new JsonArray();
		AddVideo(streams, version, tracks);
		AddAudio(streams, version, tracks);
		var selectedSubtitle = AddSubtitles(streams, plan, tracks, baseAddress, original);

		var selectedAudio = plan.SelectedTracks?.Audio?.Index is { } ordinal && tracks.AudioIndex((int)ordinal) is { } audioIndex ? audioIndex
			: tracks.AudioIndex(0);

		var silo = new JsonObject
		{
			["delivery"] = plan.Delivery,
			["planId"] = plan.PlanId,
			["timelineOffsetSeconds"] = plan.Timeline.TimelineOffsetSeconds,
			["playerStartSeconds"] = plan.Timeline.PlayerStartSeconds,
			["sourceStartSeconds"] = plan.Timeline.SourceStartSeconds,
			["canSeekAnywhere"] = plan.Timeline.CanSeekAnywhere,
			["seekRestoration"] = plan.Timeline.SeekRestoration,
			["decisionReason"] = plan.DecisionReason,
			["transformations"] = Names(plan),
			["qualities"] = new JsonArray([.. plan.AvailableQualities.Select(q => (JsonNode)new JsonObject
			{
				["label"] = q.Label,
				["name"] = q.DisplayName ?? q.Label,
				["height"] = q.Height,
				["bitrateKbps"] = q.BitrateKbps,
			})]),
			["subtitleMode"] = SubtitleMode(plan),
		};
		Put(silo, "seekWindowStartSeconds", plan.Timeline.SeekWindowStartSeconds);
		Put(silo, "seekWindowEndSeconds", plan.Timeline.SeekWindowEndSeconds);
		if (plan.ActiveQuality is { Length: > 0 } active)
		{
			silo["activeQuality"] = active;
		}

		if (plan.Stream.Headers.Count > 0)
		{
			// only the plan's own stream headers: never the session's token (Silo doesn't echo one; dropped here if it ever did)
			var headers = new JsonObject();
			foreach (var (name, value) in plan.Stream.Headers)
			{
				if (!name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) && !name.Equals("X-Profile-Token", StringComparison.OrdinalIgnoreCase))
				{
					headers[name] = value;
				}
			}

			if (headers.Count > 0)
			{
				silo["headers"] = headers;
			}
		}

		if (plan.ExpiresAt is { } expires)
		{
			silo["expiresAt"] = expires.ToString("O", CultureInfo.InvariantCulture);
		}

		if (plan.Subtitle?["artifact"] is JsonObject artifact && SiloUrls.Resolve(baseAddress, artifact["url"]?.GetValue<string>()) is { } artifactUrl)
		{
			silo["subtitleArtifact"] = new JsonObject
			{
				["url"] = artifactUrl,
				["format"] = artifact["format"]?.DeepClone(),
				["timingOriginSeconds"] = artifact["timing_origin_seconds"]?.DeepClone(),
			};
		}

		if (selectedSubtitle is { } subIndex)
		{
			silo["subtitleIndex"] = subIndex;
		}

		var mediaSource = new JsonObject
		{
			["Id"] = SiloIds.Compat(SiloIdKind.MediaSource, plan.EffectiveMediaFileId.Length > 0 ? plan.EffectiveMediaFileId : tracks.FileId).ToString("N"),
			["Protocol"] = "Http",
			["Type"] = "Default",
			["Path"] = url,
			["Container"] = plan.Stream.Container ?? SiloTrackMap.Text(version, "container"),
			["Size"] = version.TryGetProperty("file_size", out var size) && size.TryGetInt64(out var bytes) ? bytes : null,
			["Name"] = SiloTrackMap.Text(version, "edition_raw") ?? SiloTrackMap.Text(version, "resolution"),
			["IsRemote"] = true,
			["RunTimeTicks"] = duration > 0 ? (long)Math.Round(duration * TimeSpan.TicksPerSecond) : null,
			["Bitrate"] = SiloJson.Long(source?["bitrate_kbps"]) is { } kbps ? kbps * 1000 : null,
			["SupportsDirectPlay"] = original,
			["SupportsDirectStream"] = false,
			["SupportsTranscoding"] = true,
			["TranscodingUrl"] = url,
			["TranscodingSubProtocol"] = hls ? "hls" : "http",
			["TranscodingContainer"] = plan.Stream.Container,
			["RequiresOpening"] = false,
			["RequiresClosing"] = false,
			["IsInfiniteStream"] = false,
			["MediaStreams"] = streams,
			["DefaultAudioStreamIndex"] = selectedAudio,
			["NixieSilo"] = silo,
		};

		if (subtitlesOff)
		{
			mediaSource["DefaultSubtitleStreamIndex"] = -1;
		}
		else if (selectedSubtitle is { } shown)
		{
			mediaSource["DefaultSubtitleStreamIndex"] = shown;
		}

		return new JsonObject { ["PlaySessionId"] = sessionId, ["MediaSources"] = new JsonArray(mediaSource) };
	}

	private static JsonArray Names(SiloPlaybackPlan plan) => new([.. plan.Transformations.Select(t => (JsonNode)JsonValue.Create(t.Name)!)]);

	private static string SubtitleMode(SiloPlaybackPlan plan) => plan.Subtitle?["mode"] is JsonValue m && m.GetValueKind() == JsonValueKind.String ? m.GetValue<string>() : "off";

	private static void Put(JsonObject o, string name, double? value)
	{
		if (value is { } v)
		{
			o[name] = v;
		}
	}

	private static void AddVideo(JsonArray streams, JsonElement version, SiloTrackMap tracks)
	{
		var list = version.TryGetProperty("video_tracks", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [];
		for (var i = 0; i < tracks.VideoCount; i++)
		{
			var t = i < list.Count ? list[i] : default;
			var range = Str(t, "video_range_type");
			streams.Add(new JsonObject
			{
				["Index"] = i,
				["Type"] = "Video",
				["Codec"] = Str(t, "codec") ?? SiloTrackMap.Text(version, "codec_video"),
				["Profile"] = Str(t, "profile"),
				["Level"] = Num(t, "level"),
				["Width"] = Num(t, "width"),
				["Height"] = Num(t, "height"),
				["BitDepth"] = Num(t, "bit_depth"),
				["AspectRatio"] = Str(t, "aspect_ratio"),
				["RealFrameRate"] = double.TryParse(Str(t, "frame_rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) ? fps : null,
				["IsInterlaced"] = t.ValueKind == JsonValueKind.Object && t.TryGetProperty("interlaced", out var il) && il.ValueKind == JsonValueKind.True,
				["VideoRange"] = range is null ? null : range.Equals("SDR", StringComparison.OrdinalIgnoreCase) ? "SDR" : "HDR",
				["VideoRangeType"] = range,
				["ColorTransfer"] = Str(t, "color_transfer"),
				["ColorPrimaries"] = Str(t, "color_primaries"),
				["ColorSpace"] = Str(t, "color_space"),
				["PixelFormat"] = Str(t, "pixel_format"),
				["DisplayTitle"] = Str(t, "title"),
				["IsDefault"] = i == 0,
				["IsExternal"] = false,
			});
		}
	}

	internal static void AddAudio(JsonArray streams, JsonElement version, SiloTrackMap tracks)
	{
		var list = version.TryGetProperty("audio_tracks", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().ToList() : [];
		for (var i = 0; i < list.Count; i++)
		{
			var t = list[i];
			var name = Str(t, "embedded_title") is { Length: > 0 } own ? own : Str(t, "title"); // 1.25.3: the name in the file first, as the commentary rule reads it
			streams.Add(new JsonObject
			{
				["Index"] = tracks.AudioIndex(i),
				["Type"] = "Audio",
				["Codec"] = Str(t, "codec"),
				["Profile"] = Str(t, "profile"),
				["Language"] = Str(t, "language"),
				["Title"] = name,
				["DisplayTitle"] = name ?? Str(t, "language"),
				["Channels"] = Num(t, "channels") is > 0 and var channels ? channels : null, // 0: not known
				["ChannelLayout"] = Str(t, "layout"),
				["SampleRate"] = Num(t, "sample_rate"),
				["BitRate"] = Num(t, "bitrate"),
				["BitDepth"] = Num(t, "bit_depth"),
				["IsDefault"] = t.TryGetProperty("default", out var def) && def.ValueKind == JsonValueKind.True,
				["IsExternal"] = false,
			});
		}
	}

	/// <summary>The plan's subtitle inventory as Jellyfin subtitle streams; the Jellyfin index of the one Silo selected, if any.</summary>
	private static int? AddSubtitles(JsonArray streams, SiloPlaybackPlan plan, SiloTrackMap tracks, string baseAddress, bool original)
	{
		var mode = SubtitleMode(plan);
		var selectedId = plan.Subtitle?["track_id"] is JsonValue id && id.GetValueKind() == JsonValueKind.String ? id.GetValue<string>() : null;
		int? selected = null;
		if (plan.Subtitle?["inventory"] is not JsonArray inventory)
		{
			return null;
		}

		// listed in Jellyfin's order (by index, as the layer lists them), not Silo's combined order (sidecars first)
		var ordered = inventory.OfType<JsonObject>().OrderBy(e => SiloJson.Int(e["combined_index"]) is { } c and >= 0 ? tracks.SubtitleIndex(c) : int.MaxValue);
		foreach (var entry in ordered)
		{
			var combined = SiloJson.Int(entry["combined_index"]) ?? -1;
			if (combined < 0)
			{
				continue;
			}

			var index = tracks.SubtitleIndex(combined);
			var embedded = Field(entry, "source") == "embedded";
			var trackId = Field(entry, "track_id");
			var url = SiloUrls.Resolve(baseAddress, Field(entry, "url"));
			var burnInOnly = Field(entry, "delivery") == "burn_in_only" || entry["unplayable"] is JsonValue u && u.GetValueKind() == JsonValueKind.True;
			var isSelected = mode != "off" && selectedId is not null && selectedId == trackId;
			var method = isSelected && mode == "burn_in" ? "Encode"
				: original && embedded ? "Embed"
				: url is not null && !burnInOnly ? "External"
				: "Encode";
			var stream = new JsonObject
			{
				["Index"] = index,
				["Type"] = "Subtitle",
				["Codec"] = Field(entry, "codec"),
				["Language"] = Field(entry, "language"),
				["Title"] = Field(entry, "label"),
				["DisplayTitle"] = Field(entry, "label") ?? Field(entry, "language"),
				["IsDefault"] = entry["default"] is JsonValue dv && dv.GetValueKind() == JsonValueKind.True,
				["IsForced"] = entry["forced"] is JsonValue fv && fv.GetValueKind() == JsonValueKind.True,
				["IsHearingImpaired"] = entry["hearing_impaired"] is JsonValue hv && hv.GetValueKind() == JsonValueKind.True,
				["IsExternal"] = !embedded,
				["IsTextSubtitleStream"] = !IsBitmap(Field(entry, "codec")),
				["SupportsExternalStream"] = url is not null,
				["DeliveryMethod"] = method,
			};

			if (method == "External" && url is not null)
			{
				stream["DeliveryUrl"] = url;
				stream["IsExternalUrl"] = true;
			}

			streams.Add(stream);
			if (isSelected)
			{
				selected = index;
			}
		}

		return selected;
	}

	private static string? Field(JsonObject o, string name) => o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

	private static readonly HashSet<string> s_bitmaps = new(["pgs", "pgssub", "hdmv_pgs_subtitle", "dvdsub", "dvd_subtitle", "dvbsub", "dvb_subtitle", "xsub", "vobsub"], StringComparer.OrdinalIgnoreCase);

	/// <summary>A picture-based subtitle codec (no text to restyle).</summary>
	internal static bool IsBitmap(string? codec) => codec is not null && s_bitmaps.Contains(codec);

	private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static long? Num(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

	// ---- refusals ----

	/// <summary>
	/// Nixie's words for Silo's terminal refusal: what Nixie couldn't do and what the viewer can do on this PC (docs\DESIGN-RULES.md rule
	/// 11). "The server", never "your server"; no advice for the server's administrator; the server's owner named only where the fault is the
	/// server's own (its file). Silo's own message goes to the log, not the words.
	/// </summary>
	public static SiloRefusal Refusal(SiloTerminal terminal)
	{
		ArgumentNullException.ThrowIfNull(terminal);
		var words = terminal.Reason switch
		{
			"stream_limit_reached" => "This account is already playing as many videos as the server allows. Stop playing on another device, then play this again.",
			"transcode_limit_reached" => "The server is already converting as many videos as this account may have converted at once. Stop playing on another device, then play this again.",
			"capacity_unavailable" or "route_capacity_unavailable" or "transcode_node_unavailable" or "route_capability_unavailable" or "route_preparation_failed"
				or "transcode_start_failed" or "internal_error" =>
				"The server couldn't get this video ready right now. Try again in a few minutes.",
			"source_metadata_incomplete" => "The server hasn't finished reading this file yet. Try again later.",
			"source_unreadable" or "source_unavailable" => "The server can't read this file: it may be missing or damaged. Only the server's owner can replace it.",
			"session_expired" => "This play ended on the server. Play it again to carry on from where you left off.",
			"subtitle_burn_in_source_unsupported" or "subtitle_codec_unsupported" or "subtitle_track_invalid" or "subtitle_track_unavailable"
				or "subtitle_unavailable_in_version" or "subtitle_conversion_unsupported" or "subtitle_artifact_unavailable" =>
				"These subtitles can't be shown with this video. Turn subtitles off or choose others, then play it again.",
			"audio_conversion_unsupported" or "track_unavailable" => "This audio track can't play here. Choose another audio track, then play it again.",
			"bitrate_policy_unavailable" => "This video is above the quality the server allows on this connection, and the server can't lower it.",
			"policy_denied" => "This account can't play this video.",
			_ => "This video can't play on this PC, and the server can't convert it into one that can.",
		};
		return new SiloRefusal(terminal.Reason, words, terminal.Retryable, terminal.Message);
	}

	/// <summary>The words for a refusal of the whole capability (<c>allowed: false</c>, or a state other than <c>available</c>).</summary>
	public static SiloRefusal Unavailable(SiloPlaybackCapabilities caps) =>
		new(caps.Allowed ? caps.State : "not_allowed",
			caps.Allowed ? "The server can't play videos right now." : "This account can't play videos on the server.", Retryable: false, SiloMessage: caps.State);
}
