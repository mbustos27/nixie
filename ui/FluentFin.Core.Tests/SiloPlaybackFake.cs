using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S5): Silo's playback routes as protocol v3 and Silo's playback-api.md answer them (shapes as the QA server's, read
/// 2026-12-01): capabilities, an item's files (<c>watch/{id}</c>), start (idempotent on the attempt and body), replan, sequenced progress,
/// a stop whose first receipt every later one replays, previews and a header refresh. Test-only (S8's fake serves the harness).
/// Knobs make each refusal and failure the tests need.
/// </summary>
internal sealed class SiloPlaybackFake : HttpMessageHandler
{
	public const string Base = "http://silo.test:8290";
	public const string Installation = "a724886b-9551-4b0b-a5c0-d2e2e6b02c91";
	public const string Profile = "564f6caf-0000-4000-8000-000000000001";
	public const string Content = "episode-tvdb-73587-1-2";
	public static readonly Guid Item = SiloIds.Compat(SiloIdKind.Item, Content);

	private readonly Lock _lock = new();
	private readonly Dictionary<string, Play> _plays = new(StringComparer.Ordinal);
	private readonly Dictionary<string, (string Digest, string Answer)> _attempts = new(StringComparer.Ordinal);
	private int _plans;

	public readonly List<(string Method, string Path, JsonObject? Body)> Requests = [];

	// ---- knobs ----
	public string Delivery = SiloDeliveries.OriginalHttp;
	public string? Terminal;
	public bool TerminalRetryable;
	public string InstallationNow = Installation;
	public readonly Queue<HttpStatusCode> StartFailures = new();
	public readonly Queue<HttpStatusCode> ReplanFailures = new();
	/// <summary>1.11 (S6): a replan answered with this status and problem code (an ended session's 410s).</summary>
	public readonly Queue<(int Status, string Code)> ReplanAnswers = new();
	public readonly Queue<HttpStatusCode> StopFailures = new();

	/// <summary>
	/// 1.12 (load-proof tests): while set, a stop's <c>DELETE</c> waits for it before Silo reads it, so a test acts while the stop is on
	/// its way however busy the machine is (without it, a stop can be answered before the test's next line runs).
	/// </summary>
	public TaskCompletionSource? HoldStops;

	public readonly Queue<(int Status, string Code)> ProgressAnswers = new();
	public bool EndEverySession404;
	public string HeaderRefresh = "none";
	public bool Trickplay = true;
	public int CapabilityReads;

	/// <summary>Plans whose media needs the session's headers (header-authenticated: no <c>st</c> in the URL).</summary>
	public bool NoStreamReference;

	/// <summary>1.11.1: each plan's link lives this long from <see cref="Now"/> (<c>expires_at</c>); null: 2030, as before.</summary>
	public TimeSpan? StreamLife;

	/// <summary>1.11.1: a replan's plan keeps the session's first link limit (a Silo that bounds <c>st</c> by its session).</summary>
	public bool KeepLinkOnReplan;

	/// <summary>1.11.1 (the review's Minor 5): every plan's link, a new session's too, runs out at this moment (a Silo whose links all end together).</summary>
	public DateTimeOffset? FixedLinkExpiry;

	/// <summary>1.11.1: the fake's clock for <see cref="StreamLife"/>.</summary>
	public Func<DateTimeOffset> Now = () => DateTimeOffset.UtcNow;

	// ---- the profile's progress (1.25.3), as the QA Silo keeps it (2027-01-01) ----

	/// <summary>What the progress list holds of <see cref="Content"/>.</summary>
	public sealed record Entry(double Position, double Duration, bool Completed, DateTimeOffset Updated);

	public Entry? Held;

	/// <summary>A spot under this share of the length is dropped with no word of it (what was held stays), unless the write says no length.</summary>
	public double MinResume = 0.05;

	/// <summary>The type <c>watch/{id}</c> gives, and the file's length (s); from nine tenths of it the title is watched.</summary>
	public string Type = "episode";

	public const double Length = 1320;

	/// <summary>The <c>sync/progress</c> items as they came.</summary>
	public readonly List<JsonObject> Syncs = [];

	public readonly Queue<HttpStatusCode> HeldFailures = new();
	public readonly Queue<HttpStatusCode> SyncFailures = new();

	/// <summary>While set, a read of the progress list waits for it.</summary>
	public TaskCompletionSource? HoldReads;

	private void Keep(JsonObject? body)
	{
		if (body?["position"] is not { } said)
		{
			return;
		}

		var at = said.GetValue<double>();
		if (at >= Length * 0.9)
		{
			Held = new(0, Length, true, Now());
		}
		else if (at >= Length * MinResume)
		{
			Held = new(at, Length, Held?.Completed == true, Now());
		}
	}

	// last write wins on updated_at, never after now; the limit only with a length; "success" whatever became of it
	private HttpResponseMessage Sync(JsonObject body)
	{
		foreach (var item in body["items"]!.AsArray().Select(x => x!.AsObject()))
		{
			Syncs.Add(item);
			var at = item["position_ms"]!.GetValue<long>() / 1000.0;
			var length = item["duration_ms"]!.GetValue<long>() / 1000.0;
			var dated = item["updated_at"] is { } said ? DateTimeOffset.Parse(said.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture) : Now();
			dated = dated > Now() ? Now() : dated;
			if ((length <= 0 || at >= length * MinResume) && (item["force_overwrite"]?.GetValue<bool>() == true || Held is null || dated > Held.Updated))
			{
				Held = new(at, length, Held?.Completed == true, dated);
			}
		}

		return Json(200, new JsonObject { ["items"] = new JsonArray(new JsonObject { ["status"] = "success", ["index"] = 0 }) });
	}

	private sealed class Play
	{
		public required string Sid;
		public required string File;
		public long LastSequence;
		public JsonObject? Accepted;
		public JsonObject? Receipt;
		public string PlanId = "";
		public DateTimeOffset? LinkExpires;
		public readonly Dictionary<string, string> Replans = new(StringComparer.Ordinal);
	}

	public IEnumerable<(string Method, string Path, JsonObject? Body)> To(string method, string pathPart)
	{
		lock (_lock)
		{
			return [.. Requests.Where(r => r.Method == method && r.Path.Contains(pathPart, StringComparison.Ordinal))];
		}
	}

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var text = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
		var body = string.IsNullOrEmpty(text) ? null : JsonNode.Parse(text) as JsonObject;
		var path = request.RequestUri!.PathAndQuery;
		var method = request.Method.Method;
		if (method == "DELETE" && HoldStops is { } hold)
		{
			await hold.Task.WaitAsync(cancellationToken);
		}

		if (HoldReads is { } held && method == "GET" && path.StartsWith("/api/v2/progress", StringComparison.Ordinal))
		{
			await held.Task.WaitAsync(cancellationToken);
		}

		lock (_lock)
		{
			Requests.Add((method, path, body));
			return Answer(method, request.RequestUri.AbsolutePath, path, body, text ?? "");
		}
	}

	private HttpResponseMessage Answer(string method, string path, string pathAndQuery, JsonObject? body, string text)
	{
		if (method == "GET" && path == "/api/v2/playback/capabilities")
		{
			CapabilityReads++;
			return Json(200, new JsonObject
			{
				["allowed"] = true,
				["state"] = "available",
				["installation_id"] = InstallationNow,
				["protocol_versions"] = new JsonArray(3),
				["features"] = new JsonArray("playback_plan_v3", "sequenced_progress_v1", "fixed_media_file_v1", "trickplay_v1", "paused_timeout_v1"),
				["deliveries"] = new JsonArray(SiloDeliveries.OriginalHttp, SiloDeliveries.RemuxProgressive, SiloDeliveries.RemuxHls, SiloDeliveries.TranscodeHls),
				["revision"] = "r1",
			});
		}

		if (method == "GET" && path == $"/api/v2/watch/{Content}")
		{
			var watch = Watch();
			watch["type"] = Type;
			return Json(200, watch);
		}

		if (method == "GET" && path == "/api/v2/progress")
		{
			return HeldFailures.TryDequeue(out var failed) ? Problem((int)failed, "internal_error") : Json(200, new JsonObject
			{
				["items"] = Held is not { } entry ? new JsonArray() : new JsonArray(new JsonObject
				{
					["media_item_id"] = Content,
					["position_seconds"] = entry.Position,
					["duration_seconds"] = entry.Duration,
					["completed"] = entry.Completed,
					["updated_at"] = entry.Updated.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture),
				}),
			});
		}

		if (method == "POST" && path == "/api/v2/sync/progress")
		{
			return SyncFailures.TryDequeue(out var failed) ? Problem((int)failed, "internal_error") : Sync(body!);
		}

		if (method == "GET" && path == $"/api/v2/watch/{Content}/trickplay")
		{
			return Trickplay ? Json(200, new JsonObject
			{
				["file_id"] = "13",
				["expires_at"] = "2030-01-01T00:00:00Z",
				["interval_ms"] = 10000,
				["thumbnail_count"] = 9,
				["thumbnail_width"] = 320,
				["thumbnail_height"] = 180,
				["tile_columns"] = 3,
				["tile_rows"] = 2,
				["sheets"] = new JsonArray(
					new JsonObject { ["index"] = 1, ["url"] = "/api/v2/artwork/trickplay/13/1/1.1.jpg?exp=1893456000&sig=SIGSECRET1" },
					new JsonObject { ["index"] = 0, ["url"] = "/api/v2/artwork/trickplay/13/1/0.1.jpg?exp=1893456000&sig=SIGSECRET0" }),
			}) : Problem(404, "not_found");
		}

		if (method == "GET" && path == "/api/v2/playback/stream-headers")
		{
			return Json(200, new JsonObject { ["headers"] = new JsonObject { ["X-Stream-Key"] = "fresh-key" }, ["expires_at"] = "2030-01-01T00:00:00Z" });
		}

		if (method == "POST" && path == "/api/v2/playback/start")
		{
			if (StartFailures.TryDequeue(out var failure))
			{
				return Problem((int)failure, failure == HttpStatusCode.ServiceUnavailable ? "dependency_unavailable" : "internal_error");
			}

			if ((string?)body?["installation_id"] != InstallationNow)
			{
				return Problem(409, "installation_changed");
			}

			if ((int?)body?["protocol_version"] != 3 || body?["client_playback_context"]?["protocol_version"]?.GetValue<int>() != 3)
			{
				return Problem(422, "validation_failed");
			}

			var attempt = (string)body!["playback_attempt_id"]!;
			if (_attempts.TryGetValue(attempt, out var known))
			{
				return known.Digest == text ? Raw(201, known.Answer) : Problem(409, "idempotency_conflict");
			}

			JsonObject decision;
			if (Terminal is { } reason)
			{
				decision = new JsonObject
				{
					["outcome"] = "adaptation_unavailable",
					["protocol_version"] = 3,
					["server_features"] = new JsonArray(),
					["terminal"] = new JsonObject { ["reason"] = reason, ["message"] = "Silo's own words, maybe naming an admin", ["retryable"] = TerminalRetryable },
				};
				Terminal = TerminalRetryable ? null : Terminal; // a retryable one plays on the next attempt
			}
			else
			{
				var sid = Guid.NewGuid().ToString("D");
				var play = new Play { Sid = sid, File = (string)body["file_id"]! };
				_plays[sid] = play;
				var position = body["start_position"]?.GetValue<double>() ?? 7.5;
				decision = Playable(play, position, (int?)body["audio_track_index"], (int?)body["subtitle_track_index"], (string?)body["quality_preference"] ?? "auto");
			}

			_attempts[attempt] = (text, decision.ToJsonString());
			return Json(201, decision);
		}

		if (path.StartsWith("/api/v2/playback/", StringComparison.Ordinal) && path.Split('/') is [_, _, _, _, var id, ..] && id != "capabilities" && id != "start")
		{
			var rest = path[("/api/v2/playback/" + id).Length..];
			if (!_plays.TryGetValue(id, out var play))
			{
				return Problem(404, "not_found");
			}

			if (method == "POST" && rest == "/replan")
			{
				if (ReplanAnswers.TryDequeue(out var answer))
				{
					return Problem(answer.Status, answer.Code);
				}

				if (ReplanFailures.TryDequeue(out var failure))
				{
					return Problem((int)failure, "dependency_unavailable");
				}

				if (EndEverySession404 && play.Receipt is null)
				{
					return Problem(404, "not_found");
				}

				var rid = (string)body!["replan_request_id"]!;
				if (play.Replans.TryGetValue(rid, out var replayed))
				{
					return Raw(200, replayed);
				}

				if ((string?)body["failed_plan_id"] != play.PlanId)
				{
					return Problem(409, "conflict");
				}

				var position = body["position_seconds"]!.GetValue<double>();
				var tracks = body["selected_tracks"] as JsonObject;
				var decision = Playable(play, position, (int?)tracks?["audio"]?["index"], (int?)tracks?["subtitle"]?["index"], (string?)body["quality_preference"] ?? "auto");
				play.Replans[rid] = decision.ToJsonString();
				return Json(200, decision);
			}

			if (method == "POST" && rest == "/progress")
			{
				if (ProgressAnswers.TryDequeue(out var forced))
				{
					return Problem(forced.Status, forced.Code);
				}

				if (EndEverySession404 || play.Receipt is not null)
				{
					return Problem(404, "not_found");
				}

				var seq = body!["sequence"]!.GetValue<long>();
				var sample = new JsonObject { ["sequence"] = seq, ["position"] = body["position"]!.GetValue<double>(), ["is_paused"] = body["is_paused"]!.GetValue<bool>() };
				if (seq < play.LastSequence)
				{
					return Json(200, new JsonObject { ["outcome"] = "stale_sample", ["accepted"] = play.Accepted!.DeepClone() });
				}

				if (seq == play.LastSequence)
				{
					return play.Accepted!.ToJsonString() == sample.ToJsonString()
						? Json(200, new JsonObject { ["outcome"] = "replayed", ["accepted"] = sample })
						: Problem(409, "progress_conflict");
				}

				play.LastSequence = seq;
				play.Accepted = sample;
				Keep(body);
				return Json(200, new JsonObject { ["outcome"] = "applied", ["accepted"] = sample.DeepClone() });
			}

			if (method == "DELETE" && rest.Length == 0)
			{
				if (StopFailures.TryDequeue(out var failure))
				{
					return failure == 0 ? throw new HttpRequestException("connection reset") : Problem((int)failure, "dependency_unavailable");
				}

				var stopId = (string?)body?["stop_id"];
				if (!Guid.TryParseExact(stopId, "D", out _))
				{
					return Problem(422, "validation_failed");
				}

				if (play.Receipt is null)
				{
					Keep(body);
				}

				if (play.Receipt is { } stored)
				{
					var again = (JsonObject)stored.DeepClone();
					again["outcome"] = "replayed";
					return Json(200, again);
				}

				if (body!["sequence"] is { } s && s.GetValue<long>() > play.LastSequence)
				{
					play.LastSequence = s.GetValue<long>();
					play.Accepted = new JsonObject { ["sequence"] = play.LastSequence, ["position"] = body["position"]!.GetValue<double>(), ["is_paused"] = false };
				}

				play.Receipt = new JsonObject { ["outcome"] = "stopped", ["stop_id"] = stopId, ["history_id"] = "h-1" };
				if (play.Accepted is { } accepted)
				{
					play.Receipt["accepted"] = accepted.DeepClone();
				}

				return Json(200, play.Receipt);
			}
		}

		return Problem(404, "not_found");
	}

	private JsonObject Playable(Play play, double position, int? audio, int? subtitle, string quality)
	{
		var n = ++_plans;
		play.PlanId = $"plan:{n:x32}";
		if (StreamLife is { } life && (play.LinkExpires is null || !KeepLinkOnReplan))
		{
			play.LinkExpires = Now() + life;
		}

		play.LinkExpires = FixedLinkExpiry ?? play.LinkExpires;

		var sid = play.Sid;
		var delivery = Delivery;
		var hls = delivery is SiloDeliveries.RemuxHls or SiloDeliveries.TranscodeHls;
		var url = hls ? $"/api/v2/playback/transcode/{sid}/master.m3u8?st=STSECRET{n}" : $"/api/v2/stream/{sid}?st=STSECRET{n}" + (delivery == SiloDeliveries.RemuxProgressive ? "&seek=3.5" : "");
		if (NoStreamReference)
		{
			url = url[..url.IndexOf('?')]; // header-authenticated media: the URL carries no credential
		}

		var anchored = delivery is SiloDeliveries.RemuxProgressive or SiloDeliveries.RemuxHls;
		var timeline = new JsonObject
		{
			["source_start_seconds"] = position,
			["stream_origin_seconds"] = anchored ? 2 : 0,
			["player_start_seconds"] = anchored ? position - 2 : position,
			["timeline_offset_seconds"] = anchored ? 2 : 0,
			["can_seek_anywhere"] = !anchored,
			["seek_restoration"] = anchored ? "source_position" : "player_position",
		};
		if (anchored)
		{
			timeline["seek_window_start_seconds"] = 2;
		}

		var inventory = new JsonArray(
			Sub(0, "external", "srt", "fr", "Français", null, $"/api/v2/stream/{sid}/subtitles/0.vtt?file_id={play.File}&external_subtitle_key=k&st=STSECRET{n}"),
			Sub(1, "embedded", "subrip", "en", "English", 4, $"/api/v2/stream/{sid}/subtitles/1.vtt?file_id={play.File}&embedded_stream_index=4&st=STSECRET{n}"),
			Sub(2, "embedded", "subrip", "es", "Español", 5, $"/api/v2/stream/{sid}/subtitles/2.vtt?file_id={play.File}&embedded_stream_index=5&st=STSECRET{n}"),
			Sub(3, "embedded", "hdmv_pgs_subtitle", "en", "English (signs)", 6, null));
		var subtitleDecision = new JsonObject { ["mode"] = "off", ["inventory"] = inventory };
		var selected = new JsonObject { ["audio"] = new JsonObject { ["id"] = $"file:{play.File}:audio:{audio ?? 0}", ["index"] = audio ?? 0 } };
		if (subtitle is { } s)
		{
			selected["subtitle"] = new JsonObject { ["id"] = $"file:{play.File}:subtitle:{s}", ["index"] = s };
			subtitleDecision["track_id"] = $"file:{play.File}:subtitle:{s}";
			subtitleDecision["mode"] = s == 3 ? "burn_in" : "render";
			if (s != 3 && !(delivery == SiloDeliveries.OriginalHttp && s > 0))
			{
				subtitleDecision["artifact"] = new JsonObject { ["format"] = "vtt", ["mime_type"] = "text/vtt", ["timing_origin_seconds"] = 0, ["url"] = inventory[s]!["url"]!.DeepClone() };
			}
		}

		var transcode = delivery == SiloDeliveries.TranscodeHls || quality != "auto";
		var plan = new JsonObject
		{
			["protocol_version"] = 3,
			["plan_id"] = play.PlanId,
			["plan_attempt_key"] = $"v3:{n:x16}",
			["session_id"] = sid,
			["expires_at"] = play.LinkExpires is { } link ? link.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) : "2030-01-01T00:00:00Z",
			["delivery"] = transcode && delivery == SiloDeliveries.OriginalHttp ? SiloDeliveries.TranscodeHls : delivery,
			["stream"] = new JsonObject
			{
				["url"] = url,
				["protocol"] = hls ? "hls" : "http_progressive",
				["container"] = hls ? "hls" : delivery == SiloDeliveries.RemuxProgressive ? "mp4" : "mkv",
				["headers"] = new JsonObject(),
				["header_refresh"] = HeaderRefresh,
				["header_refresh_url"] = HeaderRefresh == "session" ? "/api/v2/playback/stream-headers" : null,
			},
			["timeline"] = timeline,
			["selected_tracks"] = selected,
			["effective_recipe"] = new JsonObject(),
			["claims"] = new JsonObject(),
			["subtitle"] = subtitleDecision,
			["transformations"] = transcode
				? new JsonArray(new JsonObject { ["name"] = "video_to_h264", ["executor"] = "server", ["recipe_version"] = "2", ["validated_claims"] = new JsonArray("h264_decode") },
					new JsonObject { ["name"] = "audio_to_aac", ["executor"] = "server", ["recipe_version"] = "4", ["validated_claims"] = new JsonArray("audio_decode") })
				: new JsonArray(),
			["applied_quirks"] = new JsonArray(),
			["runtime_corrections"] = new JsonArray(),
			["available_qualities"] = new JsonArray(
				new JsonObject { ["label"] = "720p-medium", ["display_name"] = "720p Medium", ["height"] = 720, ["bitrate_kbps"] = 2000, ["preserves_source"] = false },
				new JsonObject { ["label"] = "480p", ["display_name"] = "480p", ["height"] = 480, ["bitrate_kbps"] = 1500, ["preserves_source"] = false },
				new JsonObject { ["label"] = "360p", ["display_name"] = "360p", ["height"] = 360, ["bitrate_kbps"] = 300, ["preserves_source"] = false }),
			["degradation_warnings"] = new JsonArray(),
			["decision_reason"] = transcode ? (quality != "auto" ? "quality_fixed_rung" : "codec_transcode") : delivery == SiloDeliveries.OriginalHttp ? "validated_original_playback" : "container_normalization",
			["requested_media_file_id"] = play.File,
			["effective_media_file_id"] = play.File,
			["source"] = new JsonObject { ["media_file_id"] = play.File, ["duration_seconds"] = 1320.0, ["bitrate_kbps"] = 8000, ["container"] = "mkv", ["dv_enhancement_layer"] = "none", ["hdr10_plus"] = false },
			["subtitle_fidelity_policy"] = "allow_simplified_rendering",
		};
		if (quality != "auto")
		{
			plan["active_quality"] = quality;
		}

		return new JsonObject
		{
			["outcome"] = "playable",
			["protocol_version"] = 3,
			["server_features"] = new JsonArray("playback_plan_v3"),
			["session_id"] = sid,
			["playback_plan"] = plan,
		};
	}

	private static JsonObject Sub(int combined, string source, string codec, string language, string label, int? stream, string? url)
	{
		var o = new JsonObject
		{
			["track_id"] = $"file:13:subtitle:{combined}",
			["combined_index"] = combined,
			["source"] = source,
			["codec"] = codec,
			["language"] = language,
			["label"] = label,
			["forced"] = false,
			["default"] = false,
			["hearing_impaired"] = false,
			["delivery"] = url is null ? "burn_in_only" : "sidecar",
		};
		if (stream is { } s)
		{
			o["stream_index"] = s;
		}

		if (url is not null)
		{
			o["url"] = url;
		}

		return o;
	}

	/// <summary>The item's files as the QA server's episode with 3 audio tracks, 3 embedded subtitles and a sidecar (V0 A1-A3 S4-S6, S7 external), and a second version.</summary>
	public static JsonObject Watch() => new()
	{
		["content_id"] = Content,
		["type"] = "episode",
		["title"] = "Where Is Everybody?",
		["subtitles"] = new JsonArray(),
		["versions"] = new JsonArray(
			new JsonObject
			{
				["file_id"] = "13",
				["container"] = "mkv",
				["codec_video"] = "h264",
				["codec_audio"] = "aac",
				["resolution"] = "480p",
				["hdr"] = false,
				["file_size"] = 4_200_000,
				["duration_seconds"] = 1320,
				["bitrate"] = 8_000_000,
				["trickplay_available"] = true,
				["video_tracks"] = new JsonArray(new JsonObject { ["codec"] = "h264", ["width"] = 640, ["height"] = 360, ["bit_depth"] = 8, ["video_range_type"] = "SDR", ["frame_rate"] = "24.000", ["interlaced"] = false, ["dv_config_present"] = false, ["dv_bl_compat_id_present"] = false }),
				["audio_tracks"] = new JsonArray(
					new JsonObject { ["title"] = "English", ["language"] = "en", ["codec"] = "aac", ["channels"] = 2, ["layout"] = "stereo", ["default"] = true },
					new JsonObject { ["title"] = "Français", ["language"] = "fr", ["codec"] = "ac3", ["channels"] = 6, ["layout"] = "5.1", ["default"] = false },
					new JsonObject { ["title"] = "Commentary", ["language"] = "en", ["codec"] = "aac", ["channels"] = 2, ["layout"] = "stereo", ["default"] = false }),
				["subtitle_tracks"] = new JsonArray(
					new JsonObject { ["index"] = 4, ["external"] = false, ["codec"] = "subrip", ["language"] = "en", ["default"] = false, ["forced"] = false, ["hearing_impaired"] = false },
					new JsonObject { ["index"] = 5, ["external"] = false, ["codec"] = "subrip", ["language"] = "es", ["default"] = false, ["forced"] = false, ["hearing_impaired"] = false },
					new JsonObject { ["index"] = 6, ["external"] = false, ["codec"] = "hdmv_pgs_subtitle", ["language"] = "en", ["default"] = false, ["forced"] = false, ["hearing_impaired"] = false },
					new JsonObject { ["index"] = 7, ["external"] = true, ["codec"] = "srt", ["language"] = "fr", ["default"] = false, ["forced"] = false, ["hearing_impaired"] = false }),
				["marker_segments"] = new JsonArray(
					new JsonObject { ["kind"] = "intro", ["start_seconds"] = 10.0, ["end_seconds"] = 70.5 },
					new JsonObject { ["kind"] = "credits", ["start_seconds"] = 1250.0, ["end_seconds"] = 1320.0 }),
			},
			new JsonObject
			{
				["file_id"] = "14",
				["container"] = "mp4",
				["codec_video"] = "hevc",
				["codec_audio"] = "eac3",
				["resolution"] = "2160p",
				["hdr"] = true,
				["file_size"] = 9_000_000,
				["duration_seconds"] = 1320,
				["bitrate"] = 40_000_000,
				["trickplay_available"] = false,
				["video_tracks"] = new JsonArray(new JsonObject { ["codec"] = "hevc", ["width"] = 3840, ["height"] = 2160, ["bit_depth"] = 10, ["video_range_type"] = "HDR10" }),
				["audio_tracks"] = new JsonArray(new JsonObject { ["title"] = "English", ["language"] = "en", ["codec"] = "eac3", ["channels"] = 6, ["default"] = true }),
				["subtitle_tracks"] = new JsonArray(),
			}),
	};

	private static HttpResponseMessage Json(int status, JsonNode body) => Raw(status, body.ToJsonString());

	private static HttpResponseMessage Raw(int status, string json) =>
		new((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	public static HttpResponseMessage Problem(int status, string code)
	{
		var response = new HttpResponseMessage((HttpStatusCode)status)
		{
			Content = new StringContent($$"""{"type":"https://silo.test/problems/{{code}}","title":"x","status":{{status}},"detail":"x","instance":"urn:silo:request:1"}""",
				Encoding.UTF8, "application/problem+json"),
		};
		return response;
	}
}
