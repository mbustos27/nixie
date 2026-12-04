using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S0; S5 builds it): playback on Silo's own API, protocol v3 (briefs\111-plan.md "Playback"). Silo decides how an item
/// plays when it starts (there is no dry run): <see cref="StartAsync"/> returns a plan naming one delivery (<see cref="SiloDeliveries"/>);
/// a seek outside the plan's window, a track change and a quality change ask again (<see cref="ReplanAsync"/>). The play session is its own
/// report (no "playing" call): progress goes every 5 s with a rising <see cref="SiloProgressSample.Sequence"/> (a 409 is resent under the
/// next one), and the stop is a <c>DELETE</c> with a <see cref="SiloStopRequest.StopId"/> that stays the same for every retry of that stop
/// (Silo keeps the first). Silo ends a session after 45 s with no progress, or after 30 min paused. The DTOs serialize to the contract's
/// own field names (SiloPlaybackContractTests). Every member throws <see cref="SiloException"/> on a refusal; a start's terminal refusal
/// is not an exception but <see cref="SiloPlaybackDecision.Terminal"/>.
/// </summary>
public interface ISiloPlayback
{
	/// <summary><c>GET /api/v2/playback/capabilities</c>: whether this account may play, the deliveries and protocols, and this installation's id.</summary>
	Task<SiloPlaybackCapabilities> CapabilitiesAsync(CancellationToken cancellationToken = default);

	/// <summary><c>POST /api/v2/playback/start</c> (startPlayback): the plan of a new play session, or Silo's terminal refusal.</summary>
	Task<SiloPlaybackDecision> StartAsync(SiloStartRequest request, CancellationToken cancellationToken = default);

	/// <summary><c>POST /api/v2/playback/{session_id}/replan</c> (replanPlayback): a new plan for the same session.</summary>
	Task<SiloPlaybackDecision> ReplanAsync(string sessionId, SiloReplanRequest request, CancellationToken cancellationToken = default);

	/// <summary><c>POST /api/v2/playback/{session_id}/progress</c> (updatePlaybackProgress).</summary>
	Task<SiloPlaybackMutation> ProgressAsync(string sessionId, SiloProgressSample sample, CancellationToken cancellationToken = default);

	/// <summary><c>DELETE /api/v2/playback/{session_id}</c> (stopPlayback): safe to retry with the same <see cref="SiloStopRequest.StopId"/>.</summary>
	Task<SiloPlaybackMutation> StopAsync(string sessionId, SiloStopRequest stop, CancellationToken cancellationToken = default);

	/// <summary>
	/// The stream's credentials made fresh (its <see cref="SiloStream.HeaderRefreshUrl"/>), about 90 s before they run out and before a
	/// stream opens again. Never the session's access token: only what the stream itself needs.
	/// </summary>
	Task<SiloStreamCredentials> RefreshStreamAsync(SiloStream stream, CancellationToken cancellationToken = default);

	/// <summary>
	/// 1.11 (S7): a play session's stop that Silo took (<see cref="StopAsync"/> answered; once per session, never for a stop that failed).
	/// Silo's events socket doesn't say when playback stops, so the app's live rows hear it here (<see cref="SiloLive.PlaybackStopped"/>):
	/// the item's state is read again and goes out as the Jellyfin socket's UserDataChanged did after a stop report.
	/// </summary>
	event EventHandler<SiloPlaybackStopped>? Stopped;
}

/// <summary>
/// 1.11 (S7): <see cref="ISiloPlayback.Stopped"/>'s news: the play session that stopped, and the item it played (its content id, as the
/// start's plan named it: <c>movie-tmdb-603</c>, <c>episode-tvdb-73587-1-2</c>).
/// </summary>
public sealed record SiloPlaybackStopped(string SessionId, string ContentId);

/// <summary>The deliveries a plan names (<c>playback_plan.delivery</c>).</summary>
public static class SiloDeliveries
{
	/// <summary>The file as it is (direct play).</summary>
	public const string OriginalHttp = "original_http";

	/// <summary>Remuxed by Silo into one progressive stream.</summary>
	public const string RemuxProgressive = "server_remux_progressive";

	/// <summary>Remuxed by Silo into HLS.</summary>
	public const string RemuxHls = "server_remux_hls";

	/// <summary>Transcoded by Silo into HLS.</summary>
	public const string TranscodeHls = "server_transcode_hls";

	/// <summary>
	/// 1.11 (S0; the review's Major): asks for media Silo authorises by the plan URL's own signed reference (<c>st</c>), not by headers:
	/// <c>auth_header_refresh: false</c> on every delivery of a start's or replan's <c>client_playback_context.deliveries</c>
	/// (DeliveryCapabilityV3). Silo leaves <c>st</c> out of header-authenticated media, and the bridge carries no session token
	/// (docs/BRIDGE.md §7). The context, for chaining.
	/// </summary>
	public static JsonObject AskForSignedUrls(JsonObject clientPlaybackContext)
	{
		if (clientPlaybackContext["deliveries"] is JsonObject deliveries)
		{
			foreach (var (_, delivery) in deliveries)
			{
				if (delivery is JsonObject capability)
				{
					capability["auth_header_refresh"] = false;
				}
			}
		}

		return clientPlaybackContext;
	}
}

/// <summary>The replan operations (<c>operation</c>).</summary>
public static class SiloReplanOperations
{
	public const string FailureRecovery = "failure_recovery";
	public const string SeekReanchor = "seek_reanchor";
	public const string SeekFailureRecovery = "seek_failure_recovery";
	public const string TrackChange = "track_change";
	public const string QualityChange = "quality_change";
	public const string OutputChange = "output_change";
}

/// <summary>getPlaybackCapabilities' answer (PlaybackCapabilities).</summary>
public sealed record SiloPlaybackCapabilities
{
	[JsonPropertyName("allowed")] public bool Allowed { get; init; }

	/// <summary><c>available</c>, <c>disabled</c>, <c>not_configured</c> or <c>unsupported</c>.</summary>
	[JsonPropertyName("state")] public string State { get; init; } = "";

	[JsonPropertyName("deliveries")] public IReadOnlyList<string> Deliveries { get; init; } = [];

	[JsonPropertyName("features")] public IReadOnlyList<string> Features { get; init; } = [];

	[JsonPropertyName("protocol_versions")] public IReadOnlyList<int> ProtocolVersions { get; init; } = [];

	/// <summary>This installation's id, sent back with every start, progress and stop.</summary>
	[JsonPropertyName("installation_id")] public string? InstallationId { get; init; }

	[JsonPropertyName("revision")] public string Revision { get; init; } = "";
}

/// <summary>startPlayback's body (PlaybackStartBody), protocol v3.</summary>
public sealed record SiloStartRequest
{
	public const int Protocol = 3;

	[JsonPropertyName("protocol_version")] public int ProtocolVersion { get; init; } = Protocol;

	/// <summary>The version to play (a file id of the item's versions).</summary>
	[JsonPropertyName("file_id")] public required string FileId { get; init; }

	[JsonPropertyName("profile_id")] public required string ProfileId { get; init; }

	[JsonPropertyName("installation_id")] public required string InstallationId { get; init; }

	/// <summary>A fresh id for this attempt to play (a replan keeps it).</summary>
	[JsonPropertyName("playback_attempt_id")] public required string PlaybackAttemptId { get; init; }

	/// <summary>Where to start, in seconds.</summary>
	[JsonPropertyName("start_position")] public double? StartPositionSeconds { get; init; }

	[JsonPropertyName("audio_track_id")] public string? AudioTrackId { get; init; }

	[JsonPropertyName("audio_track_index")] public long? AudioTrackIndex { get; init; }

	[JsonPropertyName("subtitle_track_id")] public string? SubtitleTrackId { get; init; }

	[JsonPropertyName("subtitle_track_index")] public long? SubtitleTrackIndex { get; init; }

	/// <summary>False when the viewer picked the version (Silo may otherwise choose another).</summary>
	[JsonPropertyName("allow_alternate_versions")] public bool? AllowAlternateVersions { get; init; }

	[JsonPropertyName("bandwidth_cap_kbps")] public long? BandwidthCapKbps { get; init; }

	[JsonPropertyName("quality_preference")] public required string QualityPreference { get; init; }

	[JsonPropertyName("subtitle_fidelity_preference")] public required string SubtitleFidelityPreference { get; init; }

	/// <summary>ClientCodecCapabilitiesV3, translated from the player's device profile (S5).</summary>
	[JsonPropertyName("client_capabilities")] public required JsonObject ClientCapabilities { get; init; }

	/// <summary>ClientPlaybackContextV3: the app, the device, the output (S5).</summary>
	[JsonPropertyName("client_playback_context")] public required JsonObject ClientPlaybackContext { get; init; }

	[JsonPropertyName("client_features")] public IReadOnlyList<string> ClientFeatures { get; init; } = [];
}

/// <summary>replanPlayback's body (PlaybackReplanBody).</summary>
public sealed record SiloReplanRequest
{
	[JsonPropertyName("protocol_version")] public int ProtocolVersion { get; init; } = SiloStartRequest.Protocol;

	[JsonPropertyName("installation_id")] public required string InstallationId { get; init; }

	[JsonPropertyName("playback_attempt_id")] public required string PlaybackAttemptId { get; init; }

	/// <summary>The same id for every retry of one replan.</summary>
	[JsonPropertyName("replan_request_id")] public required string ReplanRequestId { get; init; }

	[JsonPropertyName("plan_attempt_id")] public required string PlanAttemptId { get; init; }

	[JsonPropertyName("plan_attempt_key")] public required string PlanAttemptKey { get; init; }

	[JsonPropertyName("failed_plan_id")] public required string FailedPlanId { get; init; }

	[JsonPropertyName("attempt_count")] public long AttemptCount { get; init; }

	[JsonPropertyName("attempted_plan_keys")] public IReadOnlyList<string> AttemptedPlanKeys { get; init; } = [];

	/// <summary><see cref="SiloReplanOperations"/>.</summary>
	[JsonPropertyName("operation")] public string? Operation { get; init; }

	[JsonPropertyName("position_seconds")] public double PositionSeconds { get; init; }

	[JsonPropertyName("quality_preference")] public required string QualityPreference { get; init; }

	[JsonPropertyName("selected_tracks")] public required SiloSelectedTracks SelectedTracks { get; init; }

	[JsonPropertyName("bandwidth_cap_kbps")] public long? BandwidthCapKbps { get; init; }

	[JsonPropertyName("client_capabilities")] public required JsonObject ClientCapabilities { get; init; }

	[JsonPropertyName("client_playback_context")] public required JsonObject ClientPlaybackContext { get; init; }

	[JsonPropertyName("client_features")] public IReadOnlyList<string>? ClientFeatures { get; init; }

	/// <summary>FailureV3, when the replan follows a failure.</summary>
	[JsonPropertyName("failure")] public JsonObject? Failure { get; init; }
}

/// <summary>SelectedTracksV3: the audio and subtitle tracks, by id (and index).</summary>
public sealed record SiloSelectedTracks
{
	[JsonPropertyName("audio")] public SiloTrackIdentity? Audio { get; init; }

	[JsonPropertyName("subtitle")] public SiloTrackIdentity? Subtitle { get; init; }
}

/// <summary>TrackIdentityV3.</summary>
public sealed record SiloTrackIdentity
{
	[JsonPropertyName("id")] public required string Id { get; init; }

	[JsonPropertyName("index")] public long? Index { get; init; }
}

/// <summary>startPlayback's and replanPlayback's answer (PlaybackDecision): a plan, or a terminal refusal.</summary>
public sealed record SiloPlaybackDecision
{
	[JsonPropertyName("outcome")] public string Outcome { get; init; } = "";

	[JsonPropertyName("protocol_version")] public int ProtocolVersion { get; init; }

	[JsonPropertyName("session_id")] public string? SessionId { get; init; }

	[JsonPropertyName("playback_plan")] public SiloPlaybackPlan? Plan { get; init; }

	/// <summary>Silo won't play it: its own words (<see cref="SiloTerminal.Message"/>), and whether trying again can help.</summary>
	[JsonPropertyName("terminal")] public SiloTerminal? Terminal { get; init; }

	[JsonPropertyName("server_features")] public IReadOnlyList<string> ServerFeatures { get; init; } = [];

	/// <summary>1.11 (S0, the review): never a URL (a plan's subtitles carry <c>st=</c>): the outcome, the session and the plan's delivery.</summary>
	public override string ToString() => $"SiloPlaybackDecision {{ outcome: {Outcome}, session: {SessionId}, plan: {Plan?.ToString() ?? "none"}, terminal: {Terminal?.Reason ?? "none"} }}";
}

/// <summary>TerminalV3.</summary>
public sealed record SiloTerminal
{
	[JsonPropertyName("reason")] public string Reason { get; init; } = "";

	[JsonPropertyName("message")] public string Message { get; init; } = "";

	[JsonPropertyName("retryable")] public bool Retryable { get; init; }
}

/// <summary>PlaybackPlan: the one way this session plays. The parts S5 maps into a PlaybackInfoResponse; the rest stays as JSON.</summary>
public sealed record SiloPlaybackPlan
{
	[JsonPropertyName("plan_id")] public string PlanId { get; init; } = "";

	[JsonPropertyName("plan_attempt_key")] public string PlanAttemptKey { get; init; } = "";

	[JsonPropertyName("protocol_version")] public int ProtocolVersion { get; init; }

	[JsonPropertyName("session_id")] public string? SessionId { get; init; }

	/// <summary><see cref="SiloDeliveries"/>.</summary>
	[JsonPropertyName("delivery")] public string Delivery { get; init; } = "";

	[JsonPropertyName("decision_reason")] public string DecisionReason { get; init; } = "";

	[JsonPropertyName("requested_media_file_id")] public string RequestedMediaFileId { get; init; } = "";

	[JsonPropertyName("effective_media_file_id")] public string EffectiveMediaFileId { get; init; } = "";

	[JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; init; }

	[JsonPropertyName("stream")] public SiloStream Stream { get; init; } = new();

	[JsonPropertyName("timeline")] public SiloTimeline Timeline { get; init; } = new();

	[JsonPropertyName("selected_tracks")] public SiloSelectedTracks? SelectedTracks { get; init; }

	[JsonPropertyName("active_quality")] public string? ActiveQuality { get; init; }

	[JsonPropertyName("available_qualities")] public IReadOnlyList<SiloQuality> AvailableQualities { get; init; } = [];

	/// <summary>1.11 (S5): what Silo does to the file on the way (TransformationV3: <c>video_to_h264</c>, <c>audio_to_aac</c>...); empty for the file as it is.</summary>
	[JsonPropertyName("transformations")] public IReadOnlyList<SiloTransformation> Transformations { get; init; } = [];

	/// <summary>SubtitleDecisionV3 (the inventory, the one artifact), as JSON.</summary>
	[JsonPropertyName("subtitle")] public JsonObject? Subtitle { get; init; }

	/// <summary>PlaybackSource (the file's own codecs and size), as JSON.</summary>
	[JsonPropertyName("source")] public JsonObject? Source { get; init; }

	/// <summary>1.11 (S0, the review): never a URL (the stream's and the subtitles' carry <c>st=</c>): the plan, its delivery and its timeline offset.</summary>
	public override string ToString() => $"SiloPlaybackPlan {{ plan: {PlanId}, delivery: {Delivery}, offset: {Timeline.TimelineOffsetSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} s, {Stream} }}";
}

/// <summary>StreamV3: where the session's media is. Its URL carries its own signed reference (<c>st</c>), used as it is.</summary>
public sealed record SiloStream
{
	[JsonPropertyName("url")] public string Url { get; init; } = "";

	[JsonPropertyName("protocol")] public string Protocol { get; init; } = "";

	[JsonPropertyName("container")] public string? Container { get; init; }

	[JsonPropertyName("mime_type")] public string? MimeType { get; init; }

	/// <summary>The stream's own headers, to send with each media request.</summary>
	[JsonPropertyName("headers")] public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

	[JsonPropertyName("header_refresh")] public string HeaderRefresh { get; init; } = "";

	[JsonPropertyName("header_refresh_url")] public string? HeaderRefreshUrl { get; init; }

	[JsonPropertyName("parallel_range_url")] public string? ParallelRangeUrl { get; init; }

	/// <summary>Never the URL's signed reference or a header's value: a stream's record in a log says only its protocol.</summary>
	public override string ToString() => $"SiloStream {{ protocol: {Protocol}, headers: {Headers.Count} }}";

	/// <summary>
	/// 1.11 (S0; the review's Major): whether the bridge may hand this stream to the backend (docs/BRIDGE.md §7): its URL carries its own
	/// signed reference (<c>st</c>) and no account credential (<c>token=</c>, <c>api_key=</c>, <c>ApiKey=</c>, <c>access_token=</c>), and its
	/// headers name no <c>Authorization</c> and no <c>X-Profile-Token</c>. A plan whose stream isn't is answered <c>refused</c>.
	/// </summary>
	public bool IsBridgeSafe()
	{
		if (!Uri.TryCreate(new Uri("http://silo.invalid/"), Url, out var uri))
		{
			return false;
		}

		var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
		return !string.IsNullOrEmpty(query["st"])
			&& !query.AllKeys.Any(key => key is not null && (key.Equals("token", StringComparison.OrdinalIgnoreCase) || key.Equals("api_key", StringComparison.OrdinalIgnoreCase)
				|| key.Equals("apikey", StringComparison.OrdinalIgnoreCase) || key.Equals("access_token", StringComparison.OrdinalIgnoreCase)))
			&& !Headers.Keys.Any(name => name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("X-Profile-Token", StringComparison.OrdinalIgnoreCase));
	}
}

/// <summary>TimelineV3: how the stream's time maps to the item's (a transcode can start mid-file).</summary>
public sealed record SiloTimeline
{
	[JsonPropertyName("timeline_offset_seconds")] public double TimelineOffsetSeconds { get; init; }

	[JsonPropertyName("player_start_seconds")] public double PlayerStartSeconds { get; init; }

	[JsonPropertyName("source_start_seconds")] public double SourceStartSeconds { get; init; }

	[JsonPropertyName("stream_origin_seconds")] public double StreamOriginSeconds { get; init; }

	[JsonPropertyName("can_seek_anywhere")] public bool CanSeekAnywhere { get; init; }

	[JsonPropertyName("seek_window_start_seconds")] public double? SeekWindowStartSeconds { get; init; }

	[JsonPropertyName("seek_window_end_seconds")] public double? SeekWindowEndSeconds { get; init; }

	[JsonPropertyName("seek_restoration")] public string SeekRestoration { get; init; } = "";
}

/// <summary>1.11 (S5): TransformationV3: one named, versioned change Silo makes to the media, and who makes it.</summary>
public sealed record SiloTransformation
{
	[JsonPropertyName("name")] public string Name { get; init; } = "";

	[JsonPropertyName("executor")] public string Executor { get; init; } = "";

	[JsonPropertyName("recipe_version")] public string RecipeVersion { get; init; } = "";
}

/// <summary>AvailableQualityV3: a rung the viewer may pick.</summary>
public sealed record SiloQuality
{
	[JsonPropertyName("label")] public string Label { get; init; } = "";

	[JsonPropertyName("display_name")] public string? DisplayName { get; init; }

	[JsonPropertyName("bitrate_kbps")] public long? BitrateKbps { get; init; }

	[JsonPropertyName("height")] public int? Height { get; init; }

	[JsonPropertyName("preserves_source")] public bool PreservesSource { get; init; }
}

/// <summary>updatePlaybackProgress's body (PlaybackProgressBody): every 5 s, the sequence rising by one each time.</summary>
public sealed record SiloProgressSample
{
	[JsonPropertyName("installation_id")] public required string InstallationId { get; init; }

	/// <summary>One more than the last one Silo took; a 409 (progress_conflict) is resent under the next one.</summary>
	[JsonPropertyName("sequence")] public required long Sequence { get; init; }

	/// <summary>The item's position in seconds (the timeline offset already added).</summary>
	[JsonPropertyName("position")] public required double PositionSeconds { get; init; }

	[JsonPropertyName("is_paused")] public bool IsPaused { get; init; }
}

/// <summary>stopPlayback's body (PlaybackStopBody): the stop, with its final sample.</summary>
public sealed record SiloStopRequest
{
	[JsonPropertyName("installation_id")] public required string InstallationId { get; init; }

	/// <summary>The same for every retry of this stop (made once per session): Silo keeps the first and answers the rest with it.</summary>
	[JsonPropertyName("stop_id")] public required string StopId { get; init; }

	[JsonPropertyName("sequence")] public long? Sequence { get; init; }

	[JsonPropertyName("position")] public double? PositionSeconds { get; init; }

	[JsonPropertyName("is_paused")] public bool? IsPaused { get; init; }
}

/// <summary>Progress's and stop's answer (PlaybackMutation).</summary>
public sealed record SiloPlaybackMutation
{
	[JsonPropertyName("outcome")] public string Outcome { get; init; } = "";

	[JsonPropertyName("stop_id")] public string? StopId { get; init; }

	[JsonPropertyName("history_id")] public string? HistoryId { get; init; }

	[JsonPropertyName("accepted")] public SiloAcceptedSample? Accepted { get; init; }
}

/// <summary>PlaybackAccepted: the sample Silo took.</summary>
public sealed record SiloAcceptedSample
{
	[JsonPropertyName("sequence")] public long Sequence { get; init; }

	[JsonPropertyName("position")] public double PositionSeconds { get; init; }

	[JsonPropertyName("is_paused")] public bool IsPaused { get; init; }
}

/// <summary>A stream's fresh credentials: the URL to use from now on and its headers, until <see cref="ExpiresAt"/>.</summary>
public sealed record SiloStreamCredentials(string Url, IReadOnlyDictionary<string, string> Headers, DateTimeOffset? ExpiresAt)
{
	/// <summary>Never the URL or a header's value (each can carry the stream's signed reference).</summary>
	public override string ToString() => $"SiloStreamCredentials {{ headers: {Headers.Count}, expires: {ExpiresAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} }}";
}
