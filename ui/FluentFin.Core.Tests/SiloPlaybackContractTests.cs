using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentFin.Core.Services;

namespace FluentFin.Core.Tests;

/// <summary>
/// Nixie 1.11 (silo, S0): <see cref="ISiloPlayback"/>'s DTOs speak Silo's playback contract, protocol v3. The fixture is the field names of
/// the contract's schemas ("Silo API" version 2, contract digest d822beee…; each schema's properties, then its required ones): every DTO
/// field is one of its schema's, and a request sends every field its schema requires.
/// </summary>
public sealed class SiloPlaybackContractTests
{
	private static readonly Dictionary<string, (string[] Properties, string[] Required)> Contract = new()
	{
		["PlaybackCapabilities"] = (["allowed", "bandwidth_probe_automatic", "bandwidth_probe_max_age_seconds", "bandwidth_probe_target_kbps", "bandwidth_probe_url", "deliveries", "features", "installation_id", "protocol_versions", "revision", "state"], ["allowed", "deliveries", "features", "protocol_versions", "revision", "state"]),
		["PlaybackStartBody"] = (["allow_alternate_versions", "audio_track_id", "audio_track_index", "bandwidth_cap_kbps", "bandwidth_estimate_kbps", "bandwidth_estimate_source", "client_capabilities", "client_features", "client_playback_context", "file_id", "installation_id", "learned_limit", "metered", "observed_throughput_kbps", "playback_attempt_id", "profile_id", "progress_persistence", "protocol_version", "quality_preference", "start_position", "subtitle_fidelity_preference", "subtitle_track_id", "subtitle_track_index"], ["client_capabilities", "client_features", "client_playback_context", "file_id", "installation_id", "playback_attempt_id", "profile_id", "protocol_version", "quality_preference", "subtitle_fidelity_preference"]),
		["PlaybackReplanBody"] = (["attempt_count", "attempted_plan_keys", "bandwidth_cap_kbps", "bandwidth_estimate_kbps", "bandwidth_estimate_source", "client_capabilities", "client_features", "client_playback_context", "failed_plan_id", "failure", "installation_id", "learned_limit", "local_mutations", "metered", "observed_throughput_kbps", "operation", "plan_attempt_id", "plan_attempt_key", "playback_attempt_id", "position_seconds", "protocol_version", "quality_preference", "replan_request_id", "selected_tracks"], ["attempt_count", "attempted_plan_keys", "client_capabilities", "client_playback_context", "failed_plan_id", "installation_id", "plan_attempt_id", "plan_attempt_key", "playback_attempt_id", "position_seconds", "protocol_version", "quality_preference", "replan_request_id", "selected_tracks"]),
		["SelectedTracksV3"] = (["audio", "subtitle"], []),
		["TrackIdentityV3"] = (["id", "index"], ["id"]),
		["PlaybackDecision"] = (["outcome", "playback_plan", "protocol_version", "server_features", "session_id", "terminal"], ["outcome", "protocol_version", "server_features"]),
		["TerminalV3"] = (["message", "reason", "retryable"], ["message", "reason", "retryable"]),
		["PlaybackPlan"] = (["active_quality", "applied_quirks", "available_qualities", "bandwidth_limit", "claims", "decision_reason", "degradation_warnings", "delivery", "effective_media_file_id", "effective_recipe", "expires_at", "plan_attempt_key", "plan_id", "protocol_version", "requested_media_file_id", "runtime_corrections", "selected_tracks", "session_id", "source", "stream", "subtitle", "subtitle_fidelity_policy", "timeline", "transformations"], ["applied_quirks", "available_qualities", "claims", "decision_reason", "degradation_warnings", "delivery", "effective_media_file_id", "effective_recipe", "plan_attempt_key", "plan_id", "protocol_version", "requested_media_file_id", "runtime_corrections", "selected_tracks", "source", "stream", "subtitle", "subtitle_fidelity_policy", "timeline", "transformations"]),
		["StreamV3"] = (["container", "header_refresh", "header_refresh_url", "headers", "mime_type", "parallel_range_url", "protocol", "url"], ["header_refresh", "headers", "protocol", "url"]),
		["TimelineV3"] = (["can_seek_anywhere", "player_start_seconds", "seek_restoration", "seek_window_end_seconds", "seek_window_start_seconds", "source_start_seconds", "stream_origin_seconds", "timeline_offset_seconds"], ["can_seek_anywhere", "player_start_seconds", "seek_restoration", "source_start_seconds", "stream_origin_seconds", "timeline_offset_seconds"]),
		["AvailableQualityV3"] = (["bitrate_kbps", "display_name", "height", "label", "preserves_source"], ["label", "preserves_source"]),
		["PlaybackProgressBody"] = (["installation_id", "is_paused", "position", "sequence"], ["installation_id", "is_paused", "position", "sequence"]),
		["PlaybackStopBody"] = (["installation_id", "is_paused", "position", "sequence", "stop_id"], ["installation_id", "stop_id"]),
		["PlaybackMutation"] = (["accepted", "history_id", "outcome", "stop_id"], ["outcome"]),
		["PlaybackAccepted"] = (["is_paused", "position", "sequence"], ["is_paused", "position", "sequence"]),
		// the review's Major: a delivery's capability, where auth_header_refresh asks for header-authenticated media (or, false, for st)
		["DeliveryCapabilityV3"] = (["audio_decode_codecs", "audio_passthrough_codecs", "auth_header_refresh", "containers", "enabled", "failure_reason", "features", "hdr_details", "max_channels", "max_channels_by_codec", "subtitles", "supported_on_device", "transformations", "validated_claims", "video_codecs"], ["enabled", "supported_on_device", "containers", "video_codecs", "audio_decode_codecs", "audio_passthrough_codecs", "subtitles", "features", "auth_header_refresh", "validated_claims", "transformations"]),
	};

	public static TheoryData<Type, string> Dtos => new()
	{
		{ typeof(SiloPlaybackCapabilities), "PlaybackCapabilities" },
		{ typeof(SiloStartRequest), "PlaybackStartBody" },
		{ typeof(SiloReplanRequest), "PlaybackReplanBody" },
		{ typeof(SiloSelectedTracks), "SelectedTracksV3" },
		{ typeof(SiloTrackIdentity), "TrackIdentityV3" },
		{ typeof(SiloPlaybackDecision), "PlaybackDecision" },
		{ typeof(SiloTerminal), "TerminalV3" },
		{ typeof(SiloPlaybackPlan), "PlaybackPlan" },
		{ typeof(SiloStream), "StreamV3" },
		{ typeof(SiloTimeline), "TimelineV3" },
		{ typeof(SiloQuality), "AvailableQualityV3" },
		{ typeof(SiloProgressSample), "PlaybackProgressBody" },
		{ typeof(SiloStopRequest), "PlaybackStopBody" },
		{ typeof(SiloPlaybackMutation), "PlaybackMutation" },
		{ typeof(SiloAcceptedSample), "PlaybackAccepted" },
	};

	private static IEnumerable<string> FieldsOf(Type dto) =>
		dto.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name).OfType<string>();

	[Theory]
	[MemberData(nameof(Dtos))]
	public void EveryField_IsOneOfTheContracts(Type dto, string schema)
	{
		var fields = FieldsOf(dto).ToList();
		Assert.NotEmpty(fields);
		Assert.All(fields, field => Assert.Contains(field, Contract[schema].Properties));
		// and every public property is a field (none goes out under a C# name)
		Assert.Equal(dto.GetProperties(BindingFlags.Public | BindingFlags.Instance).Length, fields.Count);
	}

	private static readonly JsonSerializerOptions Sent = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	private static void SendsTheRequired(object body, string schema)
	{
		var sent = JsonSerializer.SerializeToNode(body, Sent)!.AsObject().Select(x => x.Key).ToList();
		Assert.All(Contract[schema].Required, field => Assert.Contains(field, sent));
	}

	[Fact]
	public void TheRequests_SendWhatTheContractRequires_ProtocolThree()
	{
		var start = new SiloStartRequest
		{
			FileId = "5",
			ProfileId = "564f6caf",
			InstallationId = "inst",
			PlaybackAttemptId = "attempt",
			QualityPreference = "auto",
			SubtitleFidelityPreference = "auto",
			ClientCapabilities = new JsonObject(),
			ClientPlaybackContext = new JsonObject(),
		};
		SendsTheRequired(start, "PlaybackStartBody");
		Assert.Equal(3, JsonSerializer.SerializeToNode(start, Sent)!["protocol_version"]!.GetValue<int>());

		SendsTheRequired(new SiloReplanRequest
		{
			InstallationId = "inst",
			PlaybackAttemptId = "attempt",
			ReplanRequestId = "replan",
			PlanAttemptId = "plan-attempt",
			PlanAttemptKey = "key",
			FailedPlanId = "plan",
			QualityPreference = "auto",
			SelectedTracks = new SiloSelectedTracks { Audio = new SiloTrackIdentity { Id = "a1" } },
			ClientCapabilities = new JsonObject(),
			ClientPlaybackContext = new JsonObject(),
			Operation = SiloReplanOperations.SeekReanchor,
		}, "PlaybackReplanBody");
		SendsTheRequired(new SiloProgressSample { InstallationId = "inst", Sequence = 4, PositionSeconds = 61.5 }, "PlaybackProgressBody");
		SendsTheRequired(new SiloStopRequest { InstallationId = "inst", StopId = "stop-1" }, "PlaybackStopBody");
		SendsTheRequired(new SiloTrackIdentity { Id = "a1" }, "TrackIdentityV3");
	}

	[Fact]
	public void APlan_ReadsAsSiloSendsIt()
	{
		const string answer = """
			{"outcome":"plan","protocol_version":3,"server_features":["replan"],"session_id":"s-1",
			 "playback_plan":{"plan_id":"p-1","plan_attempt_key":"k","protocol_version":3,"delivery":"server_transcode_hls","decision_reason":"codec",
			  "requested_media_file_id":"5","effective_media_file_id":"5","session_id":"s-1","expires_at":"2026-12-01T23:00:00Z",
			  "stream":{"url":"/api/v2/playback/transcode/s-1/master.m3u8?st=abc","protocol":"hls","headers":{"X-Stream":"v"},"header_refresh":"none"},
			  "timeline":{"timeline_offset_seconds":120.5,"player_start_seconds":0,"source_start_seconds":120.5,"stream_origin_seconds":120.5,"can_seek_anywhere":false,
			   "seek_window_start_seconds":0,"seek_window_end_seconds":600,"seek_restoration":"replan"},
			  "available_qualities":[{"label":"1080p","preserves_source":true}],"subtitle":{"mode":"none","inventory":[]},"source":{"media_file_id":"5"},
			  "applied_quirks":[],"claims":{},"degradation_warnings":[],"effective_recipe":{},"runtime_corrections":[],"selected_tracks":{},"subtitle_fidelity_policy":"x","transformations":[]}}
			""";
		var decision = JsonSerializer.Deserialize<SiloPlaybackDecision>(answer)!;
		Assert.Equal("s-1", decision.SessionId);
		Assert.Null(decision.Terminal);
		var plan = decision.Plan!;
		Assert.Equal(SiloDeliveries.TranscodeHls, plan.Delivery);
		Assert.Equal(120.5, plan.Timeline.TimelineOffsetSeconds);
		Assert.Equal(600, plan.Timeline.SeekWindowEndSeconds);
		Assert.Equal("v", plan.Stream.Headers["X-Stream"]);
		Assert.Equal("1080p", Assert.Single(plan.AvailableQualities).Label);
		Assert.IsType<JsonObject>(plan.Subtitle);

		// a stream's record never says its URL's signed reference or a header's value
		Assert.DoesNotContain("st=", plan.Stream.ToString(), StringComparison.Ordinal);
		Assert.DoesNotContain("\"v\"", plan.Stream.ToString(), StringComparison.Ordinal);
		var credentials = new SiloStreamCredentials(plan.Stream.Url, plan.Stream.Headers, plan.ExpiresAt);
		Assert.DoesNotContain("abc", credentials.ToString(), StringComparison.Ordinal);
	}

	[Fact]
	public void APlansRecord_NeverSaysAUrl()
	{
		// the review's Minor 8: the subtitles' URLs carry st= too
		var plan = new SiloPlaybackPlan
		{
			PlanId = "p-1",
			Delivery = SiloDeliveries.OriginalHttp,
			Stream = new SiloStream { Url = "/api/v2/stream/s-1?st=stream-secret", Protocol = "http" },
			Subtitle = JsonNode.Parse("""{"mode":"artifact","artifact":{"url":"/api/v2/stream/s-1/subtitles/2?st=subtitle-secret","format":"webvtt"}}""")!.AsObject(),
			Source = JsonNode.Parse("""{"media_file_id":"5"}""")!.AsObject(),
		};
		var decision = new SiloPlaybackDecision { Outcome = "plan", SessionId = "s-1", Plan = plan };
		foreach (var text in new[] { plan.ToString(), decision.ToString() })
		{
			Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
			Assert.DoesNotContain("st=", text, StringComparison.Ordinal);
			Assert.Contains("original_http", text, StringComparison.Ordinal);
		}
	}

	[Theory]
	// the review's Major: the bridge takes a stream authorised by its own signed reference, and nothing else
	[InlineData("/api/v2/stream/s-1?st=abc", true)]
	[InlineData("http://127.0.0.1:8290/api/v2/playback/transcode/s-1/master.m3u8?gen=2&st=abc", true)]
	[InlineData("/api/v2/stream/s-1", false)] // header-authenticated media: Silo leaves st out
	[InlineData("/api/v2/stream/s-1?st=", false)]
	[InlineData("/api/v2/stream/s-1?st=abc&token=def", false)]
	[InlineData("/api/v2/stream/s-1?st=abc&api_key=def", false)]
	[InlineData("/api/v2/stream/s-1?st=abc&ApiKey=def", false)]
	public void AStreamIsBridgeSafe_OnlyWithItsOwnReference(string url, bool safe) =>
		Assert.Equal(safe, new SiloStream { Url = url, Protocol = "http" }.IsBridgeSafe());

	[Theory]
	[InlineData("Authorization")]
	[InlineData("authorization")]
	[InlineData("X-Profile-Token")]
	public void AStreamThatNeedsASessionHeader_IsNotBridgeSafe(string header) =>
		Assert.False(new SiloStream { Url = "/api/v2/stream/s-1?st=abc", Headers = new Dictionary<string, string> { [header] = "x" } }.IsBridgeSafe());

	[Fact]
	public void TheUi_AsksForSignedUrls_OnEveryDelivery()
	{
		var context = JsonNode.Parse("""
			{"app_version":"1.11.0","protocol_version":3,"form_factor":"desktop","device":{},"output":{},
			 "deliveries":{"original_http":{"enabled":true,"auth_header_refresh":true},"server_transcode_hls":{"enabled":true}}}
			""")!.AsObject();
		Assert.Same(context, SiloDeliveries.AskForSignedUrls(context));
		Assert.False(context["deliveries"]!["original_http"]!["auth_header_refresh"]!.GetValue<bool>());
		Assert.False(context["deliveries"]!["server_transcode_hls"]!["auth_header_refresh"]!.GetValue<bool>());
		Assert.True(context["deliveries"]!["original_http"]!["enabled"]!.GetValue<bool>()); // nothing else changes
		Assert.Contains("auth_header_refresh", Contract["DeliveryCapabilityV3"].Properties);
		Assert.Same(context, SiloDeliveries.AskForSignedUrls(context)); // again: the same
	}

	[Fact]
	public void ATerminalRefusal_IsAnAnswer_NotAPlan()
	{
		var decision = JsonSerializer.Deserialize<SiloPlaybackDecision>("""{"outcome":"terminal","protocol_version":3,"server_features":[],"terminal":{"reason":"quality_limit","message":"This title is above your profile's quality limit.","retryable":false}}""")!;
		Assert.Null(decision.Plan);
		Assert.Equal("quality_limit", decision.Terminal!.Reason);
		Assert.False(decision.Terminal.Retryable);
	}
}
