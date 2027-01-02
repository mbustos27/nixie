using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Settings;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S5): what a play asks for, in Jellyfin's words: the bridge's <c>get_play_info</c> body (a <c>PlaybackInfoDto</c>,
/// <see cref="SiloPlays.AskOf"/>) or the built-in players' <c>GetMediaUrl</c>. Indexes are Jellyfin's (<see cref="SiloTrackMap"/>); a
/// subtitle index of -1 is "no subtitles"; positions are the item's, in seconds.
/// </summary>
public sealed record SiloPlayOptions
{
	/// <summary>The player's Jellyfin device profile as JSON (PascalCase); null for mpv's defaults.</summary>
	public JsonObject? DeviceProfile { get; init; }

	public SiloPlayer Player { get; init; } = SiloPlayer.Mpv;

	public int? AudioIndex { get; init; }

	public int? SubtitleIndex { get; init; }

	/// <summary>The version the viewer picked (its media-source id); null lets Silo choose.</summary>
	public Guid? MediaSourceId { get; init; }

	/// <summary>Where to start (or, on a replan, where the viewer is); null asks Silo for the saved spot.</summary>
	public double? StartSeconds { get; init; }

	/// <summary>The most bits per second the viewer allows (a quality picked as a bitrate); null for none beyond the profile's.</summary>
	public long? MaxBitrate { get; init; }

	/// <summary>A restart of this play session (the bridge's <c>replan.playSessionId</c>); null for a new play.</summary>
	public string? ReplanSessionId { get; init; }

	/// <summary>The replan's operation (<see cref="SiloReplanOperations"/>); null to tell it from what changed.</summary>
	public string? Operation { get; init; }

	/// <summary>A failure replan's classification (<c>failure.classification</c>).</summary>
	public string? FailureClass { get; init; }

	/// <summary>1.25.3: the session this start goes on from (Silo ended it, or its link ran out): one play for the viewer.</summary>
	internal SiloPlaySession? GoesOn { get; init; }
}

/// <summary>
/// The fields of a start that only the playback side knows (<see cref="SiloPlays.PartsAsync"/>): S6's <c>SiloPlayParts</c> field for field,
/// plus what this side keeps for the session (the content id, the track map, the item's files, the translated offer).
/// </summary>
public sealed record SiloStartParts(string FileId, string ProfileId, string QualityPreference, string SubtitleFidelityPreference, JsonObject ClientCapabilities,
	JsonObject ClientPlaybackContext)
{
	public IReadOnlyList<string> ClientFeatures { get; init; } = [];

	public SiloTrackIdentity? Audio { get; init; }

	public SiloTrackIdentity? Subtitle { get; init; }

	/// <summary>1.21: no subtitles, by the ask or by this PC's settings (a start can't say it: the plan's own are hidden).</summary>
	public bool SubtitlesOff { get; init; }

	public long? BandwidthCapKbps { get; init; }

	/// <summary>False when the viewer picked the version.</summary>
	public bool? AllowAlternateVersions { get; init; }

	internal string ContentId { get; init; } = "";

	internal SiloTrackMap Tracks { get; init; } = null!;

	internal JsonElement Watch { get; init; }

	internal SiloClientOffer Offer { get; init; } = null!;

	/// <summary>Never the capabilities (they are long): the file and the tracks.</summary>
	public override string ToString() => $"SiloStartParts {{ file: {FileId}, audio: {Audio?.Index}, subtitle: {Subtitle?.Index} }}";
}

/// <summary>The answer to a play: Jellyfin's <c>PlaybackInfoResponse</c> as JSON and its session, or Silo's refusal in plain words.</summary>
public sealed record SiloPlayInfo(JsonObject? Response, SiloRefusal? Refusal, SiloPlaySession? Session)
{
	/// <summary>Never the response (its URLs carry the stream's signed reference): the session and the refusal's reason.</summary>
	public override string ToString() => $"SiloPlayInfo {{ {(Session is null ? "no session" : Session.ToString())}, refusal: {Refusal?.Reason ?? "none"} }}";
}

/// <summary>
/// A session's stream credentials came due (90 s before they run out): <see cref="Credentials"/> are the fresh ones (<c>header_refresh:
/// "session"</c>), to give the player; null when the stream's own signed reference runs out with its plan (<c>"none"</c>), so only a new plan
/// (a replan) gives the player a new URL.
/// </summary>
public sealed record SiloStreamRefreshed(string SessionId, SiloStreamCredentials? Credentials)
{
	/// <summary>1.11.1: the player of the session (mpv through the bridge, or a built-in player), so each side restarts only its own.</summary>
	public SiloPlayer Player { get; init; }

	/// <summary>1.11.1: the item the session plays.</summary>
	public Guid ItemId { get; init; }

	/// <summary>Never a URL or a header's value.</summary>
	public override string ToString() => $"SiloStreamRefreshed {{ fresh: {Credentials is not null} }}";
}

/// <summary>What became of a progress report.</summary>
public enum SiloProgressOutcome
{
	/// <summary>Silo took it (<c>applied</c> or <c>replayed</c>).</summary>
	Taken,

	/// <summary>Silo had a later sample already (<c>stale_sample</c>): nothing lost.</summary>
	Stale,

	/// <summary>The session has ended (<see cref="SiloPlaySession.Ended"/> says how).</summary>
	Ended,

	/// <summary>No such session here.</summary>
	Unknown,
}

/// <summary>
/// Nixie 1.11 (silo, S5): playback on Silo for every player path, the mapping written once (briefs\111-plan.md, "Playback"):
/// <list type="bullet">
/// <item><b>Start</b> (<see cref="PlayInfoAsync"/>): capabilities (kept, with the <c>installation_id</c>), the item's files
/// (<c>watch/{id}</c>), then <c>POST /playback/start</c> with a fresh <c>playback_attempt_id</c>, the profile, the tracks as Silo's
/// ordinals, the bandwidth cap, and <c>allow_alternate_versions: false</c> when a version was picked. The plan becomes the
/// <c>PlaybackInfoResponse</c> the players read (<see cref="SiloPlayPlans.ToPlaybackInfo"/>); a terminal refusal, plain words
/// (<see cref="Refused"/>).</item>
/// <item><b>Replan</b>: a restart of a live session (a seek outside the window, a track or quality change, a failure) is
/// <c>/replan</c>, its request id kept for every retry; one of a session Silo has ended (404) is a new start from where the viewer
/// was.</item>
/// <item><b>Progress</b> (<see cref="ProgressAsync"/>): the next <c>sequence</c> each time; a <c>409 progress_conflict</c> is resent once
/// under the next one. The backend reports every 5 s, paused too; the built-in players' 20 s reports are filled in every 5 s by
/// <see cref="KeepAlive"/>.</item>
/// <item><b>Stop</b> (<see cref="StopAsync"/>): <c>DELETE</c> with the session's one <c>stop_id</c> and a final sample, retried for up to
/// 30 s; a second stop of the same session waits for the first. Played is Silo's threshold; marking played is <c>POST /watched</c> (S4).</item>
/// </list>
/// One reporter: on the bridge the backend decides every report and this carries it out; only the built-in players' heartbeat is the UI's.
/// </summary>
public sealed class SiloPlays(SiloPlayback playback, string appVersion, ILogger? logger = null)
{
	private readonly ILogger _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
	private readonly ConcurrentDictionary<string, SiloPlaySession> _sessions = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<Guid, SiloTrickplay> _trickplay = new();

	/// <summary>The protocol client underneath.</summary>
	public SiloPlayback Playback => playback;

	/// <summary>An item's native content id from its Guid (S2 sets the server's <see cref="SiloIds"/> map; packed ids decode alone).</summary>
	public Func<Guid, string?> ContentIdOf { get; set; } = id => SiloIds.Decode(id) is { Kind: SiloIdKind.Item } found ? found.NativeId : null;

	/// <summary>1.21: the playback settings in force; this PC's own languages and subtitles choose a start's tracks (<see cref="SiloTrackChoice"/>).</summary>
	public Func<SiloResolvedSettings?> Preferences { get; set; } = () => null;

	/// <summary>Silo refused a play: the words to show (never Silo's own, which go to the log).</summary>
	public event EventHandler<SiloRefusal>? Refused;

	/// <summary>A session's stream credentials came due and were made fresh, or need a new plan (<see cref="SiloStreamRefreshed"/>).</summary>
	public event EventHandler<SiloStreamRefreshed>? StreamRefreshed;

	/// <summary>The last refusal, for a page that asks after the fact.</summary>
	public SiloRefusal? LastRefusal { get; private set; }

	// ---- seams (tests) ----

	internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

	internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

	/// <summary>How often <see cref="KeepAlive"/> reports (Silo ends a session after 45 s with none).</summary>
	public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(5);

	/// <summary>A live or ending session by its id; null when none.</summary>
	public SiloPlaySession? Session(string? sessionId) => sessionId is not null && _sessions.TryGetValue(sessionId, out var s) ? s : null;

	/// <summary>
	/// Nixie 1.21 (subtitle tools): where the session's current plan serves the text subtitle at a Jellyfin index, an embedded one of the
	/// original file too (Silo gives each a sidecar link). Null for no such session or track, a picture subtitle, or one with no link.
	/// The link carries its own signed reference: never logged, and no token goes with it.
	/// </summary>
	internal Uri? SubtitleTextUrl(string? sessionId, int index)
	{
		if (Session(sessionId) is not { } session || session.Plan.Subtitle?["inventory"] is not JsonArray inventory)
		{
			return null;
		}

		var entry = inventory.OfType<JsonObject>().FirstOrDefault(e => SiloJson.Int(e["combined_index"]) is { } c and >= 0 && session.Tracks.SubtitleIndex(c) == index);
		return entry is not null && !SiloPlayPlans.IsBitmap(SiloJson.Text(entry["codec"]))
			&& Uri.TryCreate(SiloUrls.Resolve(playback.Transport.BaseAddress, SiloJson.Text(entry["url"])), UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
			? url : null;
	}

	/// <summary>The sessions not stopped yet.</summary>
	public IReadOnlyList<SiloPlaySession> Open => [.. _sessions.Values];

	// ---- start and replan ----

	/// <summary>
	/// A play's plan as Jellyfin's <c>PlaybackInfoResponse</c>: a new start, or a replan of <see cref="SiloPlayOptions.ReplanSessionId"/> when it
	/// still lives (a new start from where the viewer was when Silo has ended it). A refusal is an answer, not an exception; throws
	/// <see cref="SiloException"/> when Silo can't be reached or refuses the request itself.
	/// </summary>
	public async Task<SiloPlayInfo> PlayInfoAsync(Guid itemId, SiloPlayOptions ask, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(ask);
		if (StoppedOrStopping(ask.ReplanSessionId))
		{
			return Refuse(StoppedRefusal()); // a restart of a play Nixie stopped: never a new session behind the stop (the review's Minor 3)
		}

		if (Session(ask.ReplanSessionId) is { } live)
		{
			if (live.Ended == SiloPlayEnd.None)
			{
				return await ReplanAsync(live, ask, cancellationToken).ConfigureAwait(false);
			}

			if (live.Ended is SiloPlayEnd.AdminEnded)
			{
				return Refuse(new SiloRefusal("playback_session_ended", "The server ended this play.", Retryable: false, "playback_session_ended"));
			}

			// Silo ended it (45 s silent, a restart, a long pause): the viewer goes on from where they were, in a new session
			_logger.LogInformation("[silo] the play session ended on Silo ({How}): a new start from where the viewer was", live.Ended);
			ask = ask with { MediaSourceId = ask.MediaSourceId ?? (live.FixedFile ? FileGuid(live.Tracks.FileId) : null) };
			_sessions.TryRemove(live.SessionId, out _);
			if ((ask.StartSeconds ?? live.LastPosition) is { } at)
			{
				return await GoOnAsync(live, at, ask, cancellationToken).ConfigureAwait(false);
			}

			ask = ask with { GoesOn = live };
		}

		return await StartAsync(itemId, ask, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// The fields of a start (and of its replans) that only the playback side knows, from one translation: the version to play (its Silo file
	/// id), the profile, the player's capabilities in v3's terms, the tracks by Silo's ids, the bandwidth cap, whether the version was picked.
	/// Field for field what S6's dispatcher builds a request from (its <c>SiloPlayParts</c>). Reads the item's files (<c>watch/{id}</c>).
	/// Throws <see cref="SiloException"/>: 404 <c>unknown_item</c> or <c>no_file</c> when there is nothing to play.
	/// </summary>
	public async Task<SiloStartParts> PartsAsync(Guid itemId, SiloPlayOptions options, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(options);
		var contentId = ContentIdOf(itemId) ?? throw new SiloException(SiloFailure.Other, 404, code: "unknown_item");
		using var watch = await playback.WatchAsync(contentId, cancellationToken).ConfigureAwait(false);
		var versions = watch.RootElement.TryGetProperty("versions", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [];
		var picked = options.MediaSourceId is { } source && SiloIds.Decode(source) is { Kind: SiloIdKind.MediaSource } file ? file.NativeId : null;
		var version = versions.FirstOrDefault(x => SiloTrackMap.Text(x, "file_id") == picked);
		if (version.ValueKind != JsonValueKind.Object)
		{
			version = versions.FirstOrDefault();
		}

		if (version.ValueKind != JsonValueKind.Object)
		{
			throw new SiloException(SiloFailure.Other, 404, code: "no_file");
		}

		var tracks = SiloTrackMap.Of(version);
		var offer = SiloPlayCapabilities.FromProfileJson(options.DeviceProfile, options.Player, appVersion);
		// 1.21: a track nobody picked for this play is this PC's choice when it has one, else Silo's (the profile's own settings)
		var (audioIndex, subtitleIndex) = SiloTrackChoice.For(Preferences(), version, tracks, options.AudioIndex, options.SubtitleIndex);
		var audio = audioIndex is >= 0 and var a ? tracks.AudioOrdinal(a) : null;
		_logger.LogInformation("[silo] the start's audio: {Track} of {Count} ({Why})", audio is { } named ? $"track {named}" : "none named", tracks.AudioCount,
			SiloTrackChoice.Why(Preferences(), options.AudioIndex, audioIndex));
		var subtitle = subtitleIndex is >= 0 and var s ? tracks.SubtitleOrdinal(s) : null;
		return new SiloStartParts(tracks.FileId, playback.Transport.ProfileId, "auto", "compatible", offer.Capabilities, offer.Context)
		{
			ClientFeatures = offer.Features,
			Audio = audio is { } ao ? new SiloTrackIdentity { Id = tracks.TrackId("audio", ao), Index = ao } : null,
			Subtitle = subtitle is { } so ? new SiloTrackIdentity { Id = tracks.TrackId("subtitle", so), Index = so } : null,
			SubtitlesOff = subtitleIndex == PlaybackSelectionNoSubtitles,
			BandwidthCapKbps = Cap(offer.BandwidthCapKbps, options.MaxBitrate),
			AllowAlternateVersions = picked is not null ? false : null,
			ContentId = contentId,
			Tracks = tracks,
			Watch = watch.RootElement.Clone(),
			Offer = offer,
		};
	}

	private async Task<SiloPlayInfo> StartAsync(Guid itemId, SiloPlayOptions ask, CancellationToken cancellationToken)
	{
		var caps = await playback.CapabilitiesAsync(cancellationToken).ConfigureAwait(false);
		if (!caps.Allowed || !string.Equals(caps.State, "available", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(caps.InstallationId))
		{
			return Refuse(SiloPlayPlans.Unavailable(caps));
		}

		if (caps.ProtocolVersions.Count > 0 && !caps.ProtocolVersions.Contains(SiloStartRequest.Protocol))
		{
			throw new SiloException(SiloFailure.Other, 426, code: "client_upgrade_required"); // a Silo that no longer speaks v3: "update Nixie"
		}

		SiloStartParts parts;
		try
		{
			parts = await PartsAsync(itemId, ask, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException none) when (none.Code == "no_file")
		{
			return Refuse(new SiloRefusal("no_file", "The server has no file to play for this.", Retryable: false, "no versions"));
		}

		if (parts.SubtitlesOff)
		{
			ask = ask with { SubtitleIndex = PlaybackSelectionNoSubtitles }; // 1.21: off by this PC's settings goes the way of off by a pick
		}

		var began = Now(); // 1.25.3
		SiloStartRequest Request(string installation) => new()
		{
			FileId = parts.FileId,
			ProfileId = parts.ProfileId,
			InstallationId = installation,
			PlaybackAttemptId = "nixie-" + Guid.NewGuid().ToString("N"),
			// mpv: the backend's own start (none asks Silo for the saved spot). The built-in players: the item's resume point (0 from the
			// start), so Silo anchors the stream there; they seek to it in the stream's own time (SiloPlayerTime.PlayerPosition)
			StartPositionSeconds = ask.Player == SiloPlayer.Mpv ? ask.StartSeconds : Math.Max(0, ask.StartSeconds ?? 0),
			AudioTrackIndex = parts.Audio?.Index,
			AudioTrackId = parts.Audio?.Id,
			SubtitleTrackIndex = parts.Subtitle?.Index,
			SubtitleTrackId = parts.Subtitle?.Id,
			AllowAlternateVersions = parts.AllowAlternateVersions,
			BandwidthCapKbps = parts.BandwidthCapKbps,
			QualityPreference = parts.QualityPreference,
			SubtitleFidelityPreference = parts.SubtitleFidelityPreference,
			ClientCapabilities = (JsonObject)parts.ClientCapabilities.DeepClone(),
			ClientPlaybackContext = (JsonObject)parts.ClientPlaybackContext.DeepClone(),
			ClientFeatures = parts.ClientFeatures,
		};

		var request = Request(caps.InstallationId);
		SiloPlaybackDecision decision;
		try
		{
			decision = await playback.StartAsync(request, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException changed) when (changed.Status == 409 && changed.Code == "installation_changed")
		{
			// Silo was set up again: its capabilities (and installation) read again, and a new attempt
			playback.ForgetCapabilities();
			caps = await playback.CapabilitiesAsync(cancellationToken).ConfigureAwait(false);
			request = Request(caps.InstallationId ?? "");
			decision = await playback.StartAsync(request, cancellationToken).ConfigureAwait(false);
		}

		if (decision.Terminal is { Reason: "session_expired", Retryable: true })
		{
			request = request with { PlaybackAttemptId = "nixie-" + Guid.NewGuid().ToString("N") }; // the attempt's session ended: a new attempt, once
			decision = await playback.StartAsync(request, cancellationToken).ConfigureAwait(false);
		}

		if (decision.Plan is not { } plan || string.IsNullOrEmpty(decision.SessionId))
		{
			return Refuse(SiloPlayPlans.Refusal(decision.Terminal ?? new SiloTerminal { Reason = "adaptation_unavailable", Message = decision.Outcome }));
		}

		var session = new SiloPlaySession(itemId, parts.ContentId, request.PlaybackAttemptId, request.InstallationId, ask.Player, parts.Offer, parts.BandwidthCapKbps,
			parts.AllowAlternateVersions == false, decision.SessionId, plan, TracksOf(parts.Watch, plan, parts.Tracks), parts.Watch, "auto");
		session.Began = ask.GoesOn?.Began ?? began;
		if (Interlocked.Exchange(ref _lastPlay, session) is { } before && before.ContentId == session.ContentId)
		{
			session.Watched.Follows(before.Watched, goesOn: ReferenceEquals(before, ask.GoesOn)); // 1.25.3: the places this PC left
		}

		_sessions[session.SessionId] = session;
		session.LoadedAt(Now()); // 1.11.1: its link is never made new in the plan's first half
		if (ask.Player == SiloPlayer.Mpv)
		{
			// the backend's start is where it plays from. A built-in player's position is its own first report: a file that never
			// opens has none, and its stop then sends no sample (the review's Major 1: a heartbeat from the start's 0 saved 0:45)
			session.Report(plan.Timeline.SourceStartSeconds, paused: false, Now());
		}
		if (!plan.Stream.IsBridgeSafe())
		{
			return await RefuseUnsafeAsync(session, cancellationToken).ConfigureAwait(false);
		}

		_logger.LogInformation("[silo] play session started: {Delivery}, {Fixed}", plan.Delivery, session.FixedFile ? "the picked version" : "Silo's choice of version");

		// "no subtitles" can't be said at a start (v3: an index is 0 or more); a burned-in one is replanned away, the rest the player hides
		if (ask.SubtitleIndex == PlaybackSelectionNoSubtitles && SubtitleModeOf(plan) == "burn_in")
		{
			var off = await ReplanAsync(session, ask with { Operation = SiloReplanOperations.TrackChange, ReplanSessionId = session.SessionId }, cancellationToken).ConfigureAwait(false);
			if (off.Response is not null)
			{
				return off;
			}
		}

		if (session.Tracks.Version.TryGetProperty("trickplay_available", out var tp) && tp.ValueKind == JsonValueKind.True)
		{
			_ = LoadTrickplayAsync(itemId, parts.ContentId, session.Tracks.FileId); // the controls' previews: after the first frame matters, never before
		}

		return new SiloPlayInfo(SiloPlayPlans.ToPlaybackInfo(plan, session.SessionId, session.Tracks, playback.Transport.BaseAddress, ask.SubtitleIndex == PlaybackSelectionNoSubtitles),
			null, session);
	}

	/// <summary>
	/// docs\BRIDGE.md §7 "Signed stream URLs only": a plan whose media would need the session's token (no <c>st</c>, or an
	/// <c>Authorization</c> or <c>X-Profile-Token</c> header) can't play here, on mpv or a built-in player. Its session is stopped, not left
	/// to expire, and the play refused (<c>header_authenticated</c>).
	/// </summary>
	private async Task<SiloPlayInfo> RefuseUnsafeAsync(SiloPlaySession session, CancellationToken cancellationToken)
	{
		_logger.LogWarning("[silo] the plan's media needs the session's headers: refused, and its session stopped");
		try
		{
			await StopAsync(session.SessionId, session.LastPosition, session.LastPaused, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException failed)
		{
			_logger.LogInformation("[silo] that session couldn't be stopped ({Status}); Silo ends it by itself", failed.Status);
		}

		return Refuse(new SiloRefusal("header_authenticated", "The server sent this video in a form Nixie can't open. Try playing it again later.", Retryable: false,
			"header_authenticated"));
	}

	private const int PlaybackSelectionNoSubtitles = Contracts.Services.PlaybackSelection.NoSubtitles;

	private async Task<SiloPlayInfo> ReplanAsync(SiloPlaySession session, SiloPlayOptions ask, CancellationToken cancellationToken)
	{
		var plan = session.Plan;
		var tracks = session.Tracks;
		var audioOrdinal = ask.AudioIndex is >= 0 and var ai ? tracks.AudioOrdinal(ai) : null;
		var subtitleOrdinal = ask.SubtitleIndex is >= 0 and var si ? tracks.SubtitleOrdinal(si) : null;
		// the backend sends its device profile (and its bitrate) with every ask. The cap is worked out as the start's was (the profile's and the
		// body's, the lower), and a quality change is one asked for or a cap that moved: a seek or a track change with the same cap keeps the
		// session's quality, whatever the body's bitrate beside the profile's
		var newOffer = ask.DeviceProfile is { } profile ? SiloPlayCapabilities.FromProfileJson(profile, session.Player, appVersion) : null;
		var askedCap = newOffer is null && ask.MaxBitrate is null ? session.BandwidthCapKbps : Cap(newOffer?.BandwidthCapKbps ?? session.Offer.BandwidthCapKbps, ask.MaxBitrate);
		var capMoved = askedCap != session.BandwidthCapKbps;
		var quality = capMoved || ask.Operation == SiloReplanOperations.QualityChange
			? askedCap is { } kbps ? QualityFor(kbps * 1000, plan, session.Quality) : "auto"
			: session.Quality;
		var operation = ask.Operation ?? Infer(session, ask, audioOrdinal, subtitleOrdinal, quality);
		var failure = operation is SiloReplanOperations.FailureRecovery or SiloReplanOperations.SeekFailureRecovery;
		// only a failure the backend named counts toward Silo's 8 (docs\BRIDGE.md §7): a guessed one still names the plan's key as tried
		var counted = failure && ask.Operation is not null;
		if (counted && session.Failures >= 8)
		{
			return Refuse(SiloPlayPlans.Refusal(new SiloTerminal { Reason = "adaptation_exhausted", Message = "eight failure replans" }));
		}

		// the new device profile's capabilities (the backend's "always transcode" is an empty direct-play list), except on a seek: Silo
		// takes no new evidence on a seek (v3 §6)
		var seek = operation is SiloReplanOperations.SeekReanchor or SiloReplanOperations.SeekFailureRecovery;
		var offer = newOffer is not null && !seek ? newOffer : session.Offer;

		var audio = audioOrdinal is { } ao ? new SiloTrackIdentity { Id = tracks.TrackId("audio", ao), Index = ao } : session.Selected.Audio;
		var subtitle = ask.SubtitleIndex == PlaybackSelectionNoSubtitles ? null
			: subtitleOrdinal is { } so ? new SiloTrackIdentity { Id = tracks.TrackId("subtitle", so), Index = so }
			: session.Selected.Subtitle;
		var position = ask.StartSeconds ?? session.LastPosition ?? plan.Timeline.SourceStartSeconds;

		var request = new SiloReplanRequest
		{
			InstallationId = session.InstallationId,
			PlaybackAttemptId = session.AttemptId,
			ReplanRequestId = "nixie-rp-" + Guid.NewGuid().ToString("N"), // the same body, so the same id, for every retry of this replan
			PlanAttemptId = session.PlanAttemptId,
			PlanAttemptKey = plan.PlanAttemptKey,
			FailedPlanId = plan.PlanId,
			AttemptCount = failure ? Math.Min(8, session.Failures + 1) : 1,
			AttemptedPlanKeys = session.Attempted(addCurrent: failure),
			Operation = operation,
			PositionSeconds = Math.Max(0, position),
			QualityPreference = quality,
			SelectedTracks = new SiloSelectedTracks { Audio = audio, Subtitle = subtitle },
			BandwidthCapKbps = askedCap,
			ClientCapabilities = (JsonObject)offer.Capabilities.DeepClone(),
			ClientPlaybackContext = (JsonObject)offer.Context.DeepClone(),
			ClientFeatures = offer.Features,
			Failure = failure ? new JsonObject { ["classification"] = ask.FailureClass ?? "playback_failed" } : null,
		};

		SiloPlaybackDecision decision;
		try
		{
			decision = await playback.ReplanAsync(session.SessionId, request, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException gone) when (gone.Status == 404 && StoppedOrStopping(session.SessionId))
		{
			return Refuse(StoppedRefusal()); // Nixie's own stop got there first: no session behind it (the review's Minor 3)
		}
		catch (SiloException gone) when (gone.Status == 404 || gone.Status == 410 && gone.Code == "playback_session_paused_timeout")
		{
			// 1.11 (S6): a session Silo ended for a long pause starts again from where the viewer was, as one it forgot (404) does, and as
			// PlayInfoAsync does for one a progress report found so ended; an administrator's end (any other 410) is left, below
			// (S10: Silo's end of the old session is told, once)
			EndedBySilo(session, gone.Status == 404 ? SiloPlayEnd.Expired : SiloPlayEnd.PausedTimeout);
			_sessions.TryRemove(session.SessionId, out _);
			_logger.LogInformation("[silo] a replan found the session ended on Silo: a new start from where the viewer was");
			return await GoOnAsync(session, position, ask with
			{
				ReplanSessionId = null,
				AudioIndex = ask.AudioIndex ?? (audio?.Index is { } keptAudio ? tracks.AudioIndex((int)keptAudio) : null),
				MediaSourceId = ask.MediaSourceId ?? (session.FixedFile ? FileGuid(tracks.FileId) : null),
			}, cancellationToken).ConfigureAwait(false);
		}
		catch (SiloException ended) when (ended.Status == 410)
		{
			EndedBySilo(session, ended.Code == "playback_session_paused_timeout" ? SiloPlayEnd.PausedTimeout : SiloPlayEnd.AdminEnded);
			return Refuse(EndedRefusal(session));
		}

		if (counted)
		{
			session.Failures++;
		}

		if (decision.Plan is not { } next)
		{
			return Refuse(SiloPlayPlans.Refusal(decision.Terminal ?? new SiloTerminal { Reason = "adaptation_unavailable", Message = decision.Outcome }));
		}

		session.Quality = quality;
		session.BandwidthCapKbps = askedCap;
		session.Offer = offer;
		var owed = session.RestreamFor; // 1.11.1: asked for a new link (the old one runs out); Load forgets it
		session.Load(next, TracksOf(session.Watch, next, tracks));
		session.LoadedAt(Now());
		session.Report(position, session.LastPaused, Now());
		if (!next.Stream.IsBridgeSafe())
		{
			return await RefuseUnsafeAsync(session, cancellationToken).ConfigureAwait(false);
		}

		if (owed is { } oldLink && next.ExpiresAt is { } newLink && newLink <= oldLink)
		{
			// 1.11.1: Silo kept the session's limit, so this plan's link runs out with the old one: the play goes on in a new session from
			// the same spot (a new PlaySessionId, taken as any replan's answer), and the old one is stopped there
			_logger.LogInformation("[silo] the new plan's stream link runs out no later than the old one's: a new play session from the same spot");
			session.MovesOn = true;
			try
			{
				await StopAsync(session.SessionId, position, session.LastPaused, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception failed) when (failed is SiloException or OperationCanceledException)
			{
				_logger.LogInformation("[silo] the old play session couldn't be stopped ({Error}); Silo ends it by itself", failed is SiloException f ? $"{f.Status}, {f.Code ?? f.Failure.ToString()}" : "cancelled");
			}

			_sessions.TryRemove(session.SessionId, out _);
			var started = await GoOnAsync(session, position, ask with
			{
				ReplanSessionId = null,
				Operation = null,
				FailureClass = null,
				AudioIndex = ask.AudioIndex ?? (audio?.Index is { } keptAudio ? tracks.AudioIndex((int)keptAudio) : null),
				MediaSourceId = ask.MediaSourceId ?? (session.FixedFile ? FileGuid(tracks.FileId) : null),
			}, cancellationToken).ConfigureAwait(false);
			if (started.Session is { } fresh && fresh.Plan.ExpiresAt is { } freshLink && freshLink <= oldLink)
			{
				// the review's Minor 5: a new session's link ends no later either: once is enough, never a restart on every report after it
				fresh.GiveUpRestream();
				_logger.LogWarning("[silo] the new play session's stream link runs out no later than the old one's either: no more restarts for this play; it stops when its link runs out");
			}

			return started;
		}

		return new SiloPlayInfo(SiloPlayPlans.ToPlaybackInfo(next, session.SessionId, session.Tracks, playback.Transport.BaseAddress, ask.SubtitleIndex == PlaybackSelectionNoSubtitles),
			null, session);
	}

	/// <summary>A play gone on with in a new session. 1.25.3: when none comes back, the play ended here, and the old one's place is kept.</summary>
	private async Task<SiloPlayInfo> GoOnAsync(SiloPlaySession session, double position, SiloPlayOptions ask, CancellationToken cancellationToken)
	{
		SiloPlayInfo? started = null;
		try
		{
			return started = await StartAsync(session.ItemId, ask with { GoesOn = session, StartSeconds = position }, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			if (started?.Session is null)
			{
				session.MovesOn = false;
				await KeepPlaceAsync(session, position).ConfigureAwait(false);
			}
		}
	}

	private static string Infer(SiloPlaySession session, SiloPlayOptions ask, int? audio, int? subtitle, string quality)
	{
		if (!string.Equals(quality, session.Quality, StringComparison.Ordinal))
		{
			return SiloReplanOperations.QualityChange;
		}

		if (audio is { } a && session.Selected.Audio?.Index != a || subtitle is { } s && session.Selected.Subtitle?.Index != s
			|| ask.SubtitleIndex == PlaybackSelectionNoSubtitles && session.Selected.Subtitle is not null)
		{
			return SiloReplanOperations.TrackChange;
		}

		return ask.StartSeconds is not null ? SiloReplanOperations.SeekReanchor : SiloReplanOperations.FailureRecovery;
	}

	/// <summary>
	/// The quality preference for a bitrate the viewer allows: the plan's highest rung within it, or <c>auto</c> (the file as it is, Silo's
	/// own choice) when there's no limit, it carries the file, or no rung is offered. Silo's rungs replace Jellyfin's bitrate caps.
	/// </summary>
	public static string QualityFor(long? maxBitrate, SiloPlaybackPlan plan, string current)
	{
		if (maxBitrate is not { } bps || bps <= 0)
		{
			return current;
		}

		var kbps = bps / 1000;
		var sourceKbps = SiloJson.Long(plan.Source?["bitrate_kbps"]);
		if (kbps >= SiloPlayCapabilities.NoCapKbps || sourceKbps is { } source && kbps >= source || plan.AvailableQualities.Count == 0)
		{
			return "auto";
		}

		var fits = plan.AvailableQualities.Where(q => q.BitrateKbps is { } r && r <= kbps).OrderByDescending(q => q.BitrateKbps).FirstOrDefault();
		return (fits ?? plan.AvailableQualities.Where(q => q.BitrateKbps is not null).OrderBy(q => q.BitrateKbps).FirstOrDefault() ?? plan.AvailableQualities[^1]).Label;
	}

	private static long? Cap(long? profileCap, long? maxBitrate)
	{
		long? asked = maxBitrate is > 0 and var bps && bps / 1000 < SiloPlayCapabilities.NoCapKbps ? Math.Max(1, bps / 1000) : null;
		return asked is { } a && profileCap is { } p ? Math.Min(a, p) : asked ?? profileCap;
	}

	/// <summary>The track map of the plan's own file: the requested one's, or the version Silo moved to.</summary>
	private static SiloTrackMap TracksOf(JsonElement watch, SiloPlaybackPlan plan, SiloTrackMap requested)
	{
		if (plan.EffectiveMediaFileId.Length == 0 || plan.EffectiveMediaFileId == requested.FileId)
		{
			return requested;
		}

		if (watch.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array
			&& versions.EnumerateArray().FirstOrDefault(x => SiloTrackMap.Text(x, "file_id") == plan.EffectiveMediaFileId) is { ValueKind: JsonValueKind.Object } moved)
		{
			return SiloTrackMap.Of(moved);
		}

		return requested;
	}

	private static Guid FileGuid(string fileId) => SiloIds.Compat(SiloIdKind.MediaSource, fileId);

	private static string SubtitleModeOf(SiloPlaybackPlan plan) => plan.Subtitle?["mode"] is JsonValue m && m.GetValueKind() == JsonValueKind.String ? m.GetValue<string>() : "off";

	private SiloPlayInfo Refuse(SiloRefusal refusal)
	{
		LastRefusal = refusal;
		_logger.LogWarning("[silo] Silo won't play it: {Reason} (retryable {Retryable})", refusal.Reason, refusal.Retryable);
		Refused?.Invoke(this, refusal);
		return new SiloPlayInfo(null, refusal, null);
	}

	private static SiloRefusal EndedRefusal(SiloPlaySession session) => session.Ended == SiloPlayEnd.PausedTimeout
		? new SiloRefusal("playback_session_paused_timeout", "This play was paused for too long, so the server ended it. Play it again to carry on from where you left off.",
			Retryable: true, "playback_session_paused_timeout")
		: new SiloRefusal("playback_session_ended", "The server ended this play.", Retryable: false, "playback_session_ended");

	// ---- progress ----

	/// <summary>
	/// A progress sample of a session (the item's position, in seconds): the next sequence, a <c>409 progress_conflict</c> resent once
	/// under the one after. A <c>404</c> marks the session ended by Silo (a new start picks up from here), a <c>410</c> ended for good.
	/// Throws <see cref="SiloException"/> for anything else (no answer, busy): the next sample tries again.
	/// </summary>
	public Task<SiloProgressOutcome> ProgressAsync(string sessionId, double positionSeconds, bool paused, CancellationToken cancellationToken = default)
	{
		if (Session(sessionId) is not { } session)
		{
			return Task.FromResult(SiloProgressOutcome.Unknown);
		}

		session.Report(positionSeconds, paused, Now());
		return SendProgressAsync(session, positionSeconds, paused, cancellationToken);
	}

	private async Task<SiloProgressOutcome> SendProgressAsync(SiloPlaySession session, double positionSeconds, bool paused, CancellationToken cancellationToken)
	{
		for (var resend = 0; ; resend++)
		{
			// the sequence is taken under the stop's own lock: a sample never takes one after the stop's (the review's Minor 5)
			long sequence;
			lock (session)
			{
				if (session.Ended != SiloPlayEnd.None || session.StopTask is not null)
				{
					return SiloProgressOutcome.Ended;
				}

				sequence = session.NextSequence();
			}

			session.Watched.Sent(positionSeconds); // 1.25.3
			var sample = new SiloProgressSample { InstallationId = session.InstallationId, Sequence = sequence, PositionSeconds = Math.Max(0, positionSeconds), IsPaused = paused };
			try
			{
				var taken = await playback.ProgressAsync(session.SessionId, sample, cancellationToken).ConfigureAwait(false);
				session.Took(taken.Accepted ?? new SiloAcceptedSample { Sequence = sample.Sequence, PositionSeconds = sample.PositionSeconds, IsPaused = paused });
				if (session.TryBeginRefresh(Now()))
				{
					_ = RefreshStreamAsync(session); // the 90 s refresh rides on the reports: it's due only while the play goes on
				}

				return taken.Outcome == "stale_sample" ? SiloProgressOutcome.Stale : SiloProgressOutcome.Taken;
			}
			catch (SiloException conflict) when (conflict.Status == 409 && conflict.Code == "progress_conflict" && resend == 0)
			{
				_logger.LogInformation("[silo] a progress sequence was taken by another sample: sent again under the next");
			}
			catch (SiloException gone) when (gone.Status == 404)
			{
				EndedBySilo(session, SiloPlayEnd.Expired);
				_logger.LogInformation("[silo] the play session ended on Silo (no report in time, or a restart): a new start picks up from {Position}s",
					positionSeconds.ToString("0", CultureInfo.InvariantCulture));
				return SiloProgressOutcome.Ended;
			}
			catch (SiloException ended) when (ended.Status == 410)
			{
				EndedBySilo(session, ended.Code == "playback_session_paused_timeout" ? SiloPlayEnd.PausedTimeout : SiloPlayEnd.AdminEnded);
				_logger.LogInformation("[silo] the play session was ended on Silo ({Code})", ended.Code ?? "410");
				return SiloProgressOutcome.Ended;
			}
			catch (SiloException changed) when (changed.Status == 409 && changed.Code == "installation_changed")
			{
				playback.ForgetCapabilities();
				EndedBySilo(session, SiloPlayEnd.InstallationChanged);
				return SiloProgressOutcome.Ended;
			}
		}
	}

	/// <summary>How long the heartbeat goes on after the player's own last report (its reports come every 20 s, paused too).</summary>
	public static readonly TimeSpan HeartbeatGrace = TimeSpan.FromSeconds(45);

	/// <summary>
	/// The built-in players' heartbeat: their own reports come every 20 s, so between them the last position (moved on while playing) is
	/// reported every <see cref="Heartbeat"/>, paused too, until the session stops or ends, or the player's own reports stop coming for
	/// <see cref="HeartbeatGrace"/> (a player gone without its stop: Silo then ends the session by itself). Once per session. Not for the
	/// bridge: its backend reports itself.
	/// </summary>
	public void KeepAlive(SiloPlaySession session)
	{
		ArgumentNullException.ThrowIfNull(session);
		if (!session.TryBeginHeartbeat())
		{
			return;
		}

		var alive = session.Alive.Token;
		_ = Task.Run(async () =>
		{
			while (!alive.IsCancellationRequested && session.Ended == SiloPlayEnd.None)
			{
				try
				{
					await Delay(Heartbeat, alive).ConfigureAwait(false);
					if (session.Ended != SiloPlayEnd.None || session.StopTask is not null || session.LastPosition is not { } at)
					{
						continue;
					}

					var since = Now() - session.LastReportAt;
					if (since > HeartbeatGrace)
					{
						_logger.LogInformation("[silo] the player stopped reporting: the heartbeat ends, and Silo ends the play session by itself");
						break;
					}

					var moved = session.LastPaused ? 0 : Math.Max(0, since.TotalSeconds);
					await SendProgressAsync(session, at + moved, session.LastPaused, alive).ConfigureAwait(false); // the player's last report stays its own
				}
				catch (OperationCanceledException)
				{
					break;
				}
				catch (SiloException failed)
				{
					_logger.LogInformation("[silo] a heartbeat didn't get through ({Status}, {Code}); the next one tries again", failed.Status, failed.Code ?? failed.Failure.ToString());
				}
			}
		}, CancellationToken.None);
	}

	// ---- stop ----

	/// <summary>
	/// Stops a session: <c>DELETE</c> with its one <c>stop_id</c> and the final sample (the item's position), retried for up to 30 s. A stop
	/// already on its way is waited for, not sent twice. Silo's receipt, or null when there was no such session (or Silo no longer knew it).
	/// </summary>
	public Task<SiloPlaybackMutation?> StopAsync(string sessionId, double? positionSeconds, bool paused = false, CancellationToken cancellationToken = default) =>
		StopCoreAsync(sessionId, positionSeconds, paused, lastIfNone: true, cancellationToken);

	/// <summary>
	/// 1.11.2: a play the mpv backend let go without its stop (its load failed after Silo planned it; docs\BRIDGE.md §7, "One reporter"):
	/// stopped with its one <c>stop_id</c>, carrying the last spot Silo took, or no sample when Silo took none (its saved spot stays). As
	/// <see cref="StopAsync"/> otherwise: a stop on its way is waited for, nothing is sent twice.
	/// </summary>
	public Task<SiloPlaybackMutation?> StopLetGoAsync(string sessionId)
	{
		// the review's Minor 5: the spot Silo took, never LastPosition, which after a replan is the spot it asked for (a failed seek's
		// re-anchor would have saved the seek's target as the resume point)
		var taken = Session(sessionId)?.Accepted;
		return StopCoreAsync(sessionId, taken?.PositionSeconds, taken?.IsPaused ?? false, lastIfNone: false, default);
	}

	private Task<SiloPlaybackMutation?> StopCoreAsync(string sessionId, double? positionSeconds, bool paused, bool lastIfNone, CancellationToken cancellationToken)
	{
		Task<SiloPlaybackMutation?> stop;
		if (Session(sessionId) is not { } session)
		{
			// stopped a moment ago (the crash rule's stop after the backend's): its receipt, and nothing sent again
			stop = sessionId is not null && _stopped.TryGetValue(sessionId, out var done) ? done : Task.FromResult<SiloPlaybackMutation?>(null);
		}
		else
		{
			lock (session)
			{
				if (session.StopTask is { } running)
				{
					stop = running;
				}
				else
				{
					// made here, under the lock a progress sample takes its sequence under: no sample takes one after the stop's (Minor 5)
					var position = positionSeconds ?? (lastIfNone ? session.LastPosition : null);
					if (lastIfNone && positionSeconds is { } said)
					{
						// 1.22: the stop's own spot is the play's last, so a stop Silo refused (a PIN profile's proof) is sent again with it
						// (StopUnsentAsync), not with the progress report's before it
						session.Report(said, paused, Now());
					}

					session.PlayEnded ??= session.LastReportAt; // 1.25.3
					var request = new SiloStopRequest
					{
						InstallationId = session.InstallationId,
						StopId = session.StopId,
						Sequence = position is null ? null : session.NextSequence(),
						PositionSeconds = position is { } p ? Math.Max(0, p) : null,
						IsPaused = position is null ? null : paused,
					};
					stop = session.StopTask = StopNowAsync(session, request);
					_stopped[session.SessionId] = stop;
					_stoppedOrder.Enqueue(session.SessionId);
					while (_stoppedOrder.Count > 32 && _stoppedOrder.TryDequeue(out var oldest))
					{
						_stopped.TryRemove(oldest, out _);
					}
				}
			}
		}

		// a caller that stops waiting doesn't cancel the stop: it has its own 30 s (the review's Minor 4)
		return cancellationToken.CanBeCanceled ? stop.WaitAsync(cancellationToken) : stop;
	}

	// the last stops made (32 at most), so a second stop of an ended session answers with the first one's receipt
	private readonly ConcurrentDictionary<string, Task<SiloPlaybackMutation?>> _stopped = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<string> _stoppedOrder = new();

	private async Task<SiloPlaybackMutation?> StopNowAsync(SiloPlaySession session, SiloStopRequest stop)
	{
		await Task.Yield();
		if (stop.PositionSeconds is { } last)
		{
			session.Watched.Sent(last);
		}

		// its own bound, whoever asked: one caller's cancellation never leaves the others a cancelled stop
		using var own = new CancellationTokenSource(SiloPlayback.StopBudget);
		try
		{
			var receipt = await playback.StopAsync(session.SessionId, stop, own.Token).ConfigureAwait(false);
			session.Took(receipt.Accepted);
			await KeepPlaceAsync(session, stop.PositionSeconds).ConfigureAwait(false);
			Stopped(session);
			return receipt;
		}
		catch (SiloException gone) when (gone.Status == 404)
		{
			_logger.LogInformation("[silo] the stopped session was no longer known to Silo");
			await KeepPlaceAsync(session, stop.PositionSeconds).ConfigureAwait(false);
			Stopped(session);
			return null;
		}
		catch (Exception failed) when (failed is SiloException or OperationCanceledException)
		{
			// not stopped on Silo: the session is kept, so the next stop (the same stop_id) is sent again; its reports and heartbeat end
			// (1.11, S10: and no end is told: a stop that didn't get through is no end)
			session.End(SiloPlayEnd.Stopped);
			lock (session)
			{
				session.StopTask = null;
			}

			_stopped.TryRemove(session.SessionId, out _);
			_ = KeepPlaceAsync(session, stop.PositionSeconds); // 1.25.3: the play ended for the viewer all the same (not waited for)
			throw;
		}
	}

	// ---- a short play's place (1.25.3) ----

	/// <summary>How long a stop waits for its play's place: then Home, read right after the stop, has it. It goes on alone past that.</summary>
	internal TimeSpan PlaceWait { get; set; } = TimeSpan.FromSeconds(2);

	private SiloPlaySession? _lastPlay;
	// each place being kept, and its first try
	private readonly ConcurrentDictionary<Task, Task> _places = new();

	/// <summary>
	/// The places still being kept: the app's close and Sign out wait for them as they do for the stops (bounded). Not for one waiting to be
	/// tried a second time.
	/// </summary>
	public Task Places => Task.WhenAll(_places.Values);

	/// <summary>Tests: the second tries too.</summary>
	internal Task PlacesSettled => Task.WhenAll(_places.Keys);

	/// <summary>
	/// 1.25.3: the place of a short play, which Silo drops (<see cref="SiloShortPlay"/>). A place kept only after <see cref="PlaceWait"/> is
	/// told as the stop was (<see cref="ISiloPlayback.Stopped"/>), so the rows read the title again. Never throws.
	/// </summary>
	private async Task KeepPlaceAsync(SiloPlaySession session, double? position)
	{
		if (position is not { } at || session.MovesOn)
		{
			return;
		}

		if (SiloShortPlay.NotNeeded(at, session.Watched.Seconds, session.Watch, session.Tracks.FileId) is { } why)
		{
			_logger.LogInformation("[silo] the place: not needed, {Why}", why);
			return;
		}

		var end = new SiloPlayedTo(session.ContentId, at, session.Began, session.PlayEnded ?? Now(), session.Watched);
		var tried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var keeping = Task.Run(() => SiloShortPlay.KeepAsync(playback.Transport, end, playback.Delay, _logger, () => tried.TrySetResult()));
		_places[keeping] = tried.Task;
		_ = keeping.ContinueWith(done =>
		{
			tried.TrySetResult();
			_places.TryRemove(done, out _);
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		await Task.WhenAny(tried.Task, Task.Delay(PlaceWait)).ConfigureAwait(false);
		if (!keeping.IsCompleted)
		{
			_ = TellLateAsync(session, keeping);
		}
	}

	private async Task TellLateAsync(SiloPlaySession session, Task<bool> keeping)
	{
		if (await keeping.ConfigureAwait(false))
		{
			playback.RaiseStopped(new SiloPlaybackStopped(session.SessionId, session.ContentId));
		}
	}

	/// <summary>1.11 (S10): Silo said it ended the session (a 404, a 410, an installation that changed): it ends here too, and that is told once.</summary>
	private void EndedBySilo(SiloPlaySession session, SiloPlayEnd how)
	{
		session.End(how);
		Announce(session);
	}

	/// <summary>
	/// 1.11 (S10, S7's contract): <see cref="ISiloPlayback.Stopped"/>, once per session: the live rows read the item again (Silo's events
	/// socket doesn't say a play ended), as the Jellyfin socket's UserDataChanged did after a stop report.
	/// </summary>
	private void Announce(SiloPlaySession session)
	{
		if (session.TryAnnounceEnd())
		{
			playback.RaiseStopped(new SiloPlaybackStopped(session.SessionId, session.ContentId));
		}
	}

	// Silo took the stop, or no longer knew the session: it's over here, and that is told (1.11, S10)
	private void Stopped(SiloPlaySession session)
	{
		session.End(SiloPlayEnd.Stopped);
		_sessions.TryRemove(session.SessionId, out _);
		Announce(session);
	}

	/// <summary>Whether a play is stopped or on its way to be: a restart of it is refused, never a new session (the review's Minor 3).</summary>
	private bool StoppedOrStopping(string? sessionId) =>
		sessionId is not null && (_stopped.ContainsKey(sessionId) || Session(sessionId) is { } s && (s.StopTask is not null || s.Ended == SiloPlayEnd.Stopped));

	private static SiloRefusal StoppedRefusal() => new("stopped", "This play was stopped.", Retryable: false, "stopped");

	/// <summary>Every open session stopped at its last position (the crash rule, Sign out, closing): each at most 30 s, together.</summary>
	public async Task StopAllAsync(CancellationToken cancellationToken = default)
	{
		var stops = Open.Select(async s =>
		{
			try
			{
				await StopAsync(s.SessionId, s.LastPosition, s.LastPaused, cancellationToken).ConfigureAwait(false);
			}
			catch (SiloException failed)
			{
				_logger.LogWarning("[silo] a play session couldn't be stopped ({Status}, {Code}); Silo ends it by itself", failed.Status, failed.Code ?? failed.Failure.ToString());
			}
		});
		await Task.WhenAll(stops).ConfigureAwait(false);
		await Places.ConfigureAwait(false); // 1.25.3
	}

	/// <summary>
	/// Nixie 1.22: the stops that didn't get through (Silo refused them: a PIN profile's proof it no longer took; or no answer within
	/// 30 s) sent again, each with its one <c>stop_id</c> and the play's last spot: once the profile's PIN is entered again, so the
	/// place isn't left to the 45 s Silo waits before it ends a play at an older spot. A play Silo has ended meanwhile is let go (404).
	/// The sessions whose stop Silo took (their place is Silo's now: nothing else sends it, <see cref="RecentPlays"/>). Never throws.
	/// </summary>
	public async Task<IReadOnlyCollection<string>> StopUnsentAsync(CancellationToken cancellationToken = default)
	{
		List<string> taken = [];
		var sent = 0;
		foreach (var session in Open)
		{
			lock (session)
			{
				if (session.Ended != SiloPlayEnd.Stopped || session.StopTask is not null)
				{
					continue; // still playing, or its stop is on its way
				}
			}

			try
			{
				// (a null receipt: Silo had ended the play itself, at an older spot: its last place is still owed)
				if (await StopAsync(session.SessionId, session.LastPosition, session.LastPaused, cancellationToken).ConfigureAwait(false) is not null)
				{
					taken.Add(session.SessionId);
				}

				sent++;
			}
			catch (Exception failed) when (failed is SiloException or OperationCanceledException)
			{
				_logger.LogInformation("[silo] a stop sent again didn't get through ({Error}); Silo ends that play by itself",
					failed is SiloException s ? $"{s.Status}, {s.Code ?? s.Failure.ToString()}" : "cancelled");
			}
		}

		if (sent > 0)
		{
			_logger.LogInformation("[silo] {Count} stop(s) that hadn't got through were sent again", sent);
		}

		return taken;
	}

	// ---- the bridge's bodies ----

	/// <summary>
	/// A <c>get_play_info</c> body (the backend's <c>PlaybackInfoDto</c>) and its <c>replan</c> (<c>{"playSessionId", "operation"}</c>)
	/// as an ask: <c>DeviceProfile</c>, <c>AudioStreamIndex</c>, <c>SubtitleStreamIndex</c>, <c>MediaSourceId</c>, <c>StartTimeTicks</c>
	/// and <c>MaxStreamingBitrate</c>.
	/// </summary>
	public static SiloPlayOptions AskOf(JsonObject? body, JsonObject? replan = null, SiloPlayer player = SiloPlayer.Mpv)
	{
		body ??= [];
		return new SiloPlayOptions
		{
			Player = player,
			DeviceProfile = body["DeviceProfile"] as JsonObject,
			AudioIndex = Int(body, "AudioStreamIndex"),
			SubtitleIndex = Int(body, "SubtitleStreamIndex"),
			MediaSourceId = body["MediaSourceId"] is JsonValue m && m.GetValueKind() == JsonValueKind.String && Guid.TryParse(m.GetValue<string>(), out var g) ? g : null,
			StartSeconds = Long(body, "StartTimeTicks") is { } ticks ? ticks / (double)TimeSpan.TicksPerSecond : null,
			MaxBitrate = Long(body, "MaxStreamingBitrate") ?? (body["DeviceProfile"] is JsonObject p ? Long(p, "MaxStreamingBitrate") : null),
			ReplanSessionId = replan?["playSessionId"] is JsonValue r && r.GetValueKind() == JsonValueKind.String ? r.GetValue<string>() : null,
			Operation = replan?["operation"] is JsonValue o && o.GetValueKind() == JsonValueKind.String ? o.GetValue<string>() : null,
			FailureClass = replan?["failure"] is JsonValue f && f.GetValueKind() == JsonValueKind.String ? f.GetValue<string>() : null,
		};
	}

	/// <summary>A <c>session_progress</c> body (<c>PlaybackProgressInfo</c>: <c>PlaySessionId</c>, <c>PositionTicks</c>, <c>IsPaused</c>) carried out.</summary>
	public Task<SiloProgressOutcome> ProgressAsync(JsonObject body, CancellationToken cancellationToken = default) =>
		Text(body, "PlaySessionId") is { } sid
			? ProgressAsync(sid, (Long(body, "PositionTicks") ?? 0) / (double)TimeSpan.TicksPerSecond, body["IsPaused"] is JsonValue p && p.GetValueKind() == JsonValueKind.True, cancellationToken)
			: Task.FromResult(SiloProgressOutcome.Unknown);

	/// <summary>A <c>session_stop</c> body (<c>PlaybackStopInfo</c>: <c>PlaySessionId</c>, <c>PositionTicks</c>) carried out.</summary>
	public Task<SiloPlaybackMutation?> StopAsync(JsonObject body, CancellationToken cancellationToken = default) =>
		Text(body, "PlaySessionId") is { } sid
			? StopAsync(sid, Long(body, "PositionTicks") is { } t ? t / (double)TimeSpan.TicksPerSecond : null, paused: false, cancellationToken)
			: Task.FromResult<SiloPlaybackMutation?>(null);

	private static string? Text(JsonObject o, string name) => o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

	private static int? Int(JsonObject o, string name) => SiloJson.Int(o[name]);

	private static long? Long(JsonObject o, string name) => SiloJson.Long(o[name]);

	// ---- stream credentials ----

	/// <summary>
	/// A session's stream credentials 90 s before they run out: made fresh when the plan says <c>header_refresh: "session"</c>; with
	/// <c>"none"</c> (the URL's own <c>st</c>, which lives with the plan, 24 h at most) only a new plan gives a new one, so the event says so.
	/// Never logs a URL or a header's value.
	/// </summary>
	private async Task RefreshStreamAsync(SiloPlaySession session)
	{
		var stream = session.Plan.Stream;
		if (!string.Equals(stream.HeaderRefresh, "session", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(stream.HeaderRefreshUrl))
		{
			// 1.11.1: the player restarts at its spot on a new plan (the bridge's refresh_stream, a built-in player's own restart); that
			// replan checks the new link outlives this one (ReplanAsync)
			_logger.LogInformation("[silo] the stream's signed reference runs out soon: the player restarts at its spot on a new plan");
			session.OweRestream(session.CredentialsExpire);
			StreamRefreshed?.Invoke(this, new SiloStreamRefreshed(session.SessionId, null) { Player = session.Player, ItemId = session.ItemId });
			return;
		}

		try
		{
			var fresh = await playback.RefreshStreamAsync(stream).ConfigureAwait(false);
			session.Refreshed(fresh);
			StreamRefreshed?.Invoke(this, new SiloStreamRefreshed(session.SessionId, fresh) { Player = session.Player, ItemId = session.ItemId });
		}
		catch (SiloException failed)
		{
			_logger.LogWarning("[silo] the stream's headers couldn't be made fresh ({Status}, {Code})", failed.Status, failed.Code ?? failed.Failure.ToString());
		}
	}

	// ---- trickplay and markers ----

	private async Task LoadTrickplayAsync(Guid itemId, string contentId, string fileId)
	{
		try
		{
			if (await playback.TrickplayAsync(contentId, fileId).ConfigureAwait(false) is { } previews && previews.Sheets.Count > 0)
			{
				_trickplay[itemId] = previews;
				_logger.LogInformation("[silo] seek-bar previews: {Previews}", previews);
			}
		}
		catch (SiloException failed)
		{
			_logger.LogInformation("[silo] the seek-bar previews couldn't be read ({Status}, {Code})", failed.Status, failed.Code ?? failed.Failure.ToString());
		}
	}

	/// <summary>Reads an item's seek-bar previews now (a page that shows them before playing); true when it has some.</summary>
	public async Task<bool> PrepareTrickplayAsync(Guid itemId, string fileId, CancellationToken cancellationToken = default)
	{
		if (ContentIdOf(itemId) is not { } contentId)
		{
			return false;
		}

		var previews = await playback.TrickplayAsync(contentId, fileId, cancellationToken).ConfigureAwait(false);
		if (previews is { Sheets.Count: > 0 })
		{
			_trickplay[itemId] = previews;
			return true;
		}

		return false;
	}

	/// <summary>
	/// The item's previews as Jellyfin's <c>Trickplay</c> field (<c>{"&lt;mediaSourceId&gt;": {"&lt;width&gt;": {Width, Height, TileWidth,
	/// TileHeight, ThumbnailCount, Interval}}}</c>, what <see cref="Mpv.TrickplayTiles"/> reads); null when none was read.
	/// </summary>
	public JsonObject? TrickplayField(Guid itemId)
	{
		if (!_trickplay.TryGetValue(itemId, out var t) || t.ThumbnailWidth <= 0)
		{
			return null;
		}

		return new JsonObject
		{
			[FileGuid(t.FileId).ToString("N")] = new JsonObject
			{
				[t.ThumbnailWidth.ToString(CultureInfo.InvariantCulture)] = new JsonObject
				{
					["Width"] = t.ThumbnailWidth,
					["Height"] = t.ThumbnailHeight,
					["TileWidth"] = t.TileColumns,
					["TileHeight"] = t.TileRows,
					["ThumbnailCount"] = t.ThumbnailCount,
					["Interval"] = t.IntervalMs,
				},
			},
		};
	}

	/// <summary>
	/// A sheet of the item's previews: its signed URL, as Silo gave it; null when not known. Previews about to expire are read again in the
	/// background (the sheet asked for now still has its old URL, which works until then).
	/// </summary>
	public Uri? TrickplaySheet(Guid itemId, int sheet)
	{
		if (!_trickplay.TryGetValue(itemId, out var t))
		{
			return null;
		}

		if (t.ExpiresAt is { } expires && Now() >= expires - TimeSpan.FromSeconds(60) && ContentIdOf(itemId) is { } contentId)
		{
			_ = LoadTrickplayAsync(itemId, contentId, t.FileId);
		}

		return t.Sheets.FirstOrDefault(s => s.Index == sheet) is { } found && Uri.TryCreate(found.Url, UriKind.Absolute, out var url) ? url : null;
	}

	/// <summary>
	/// An item's skip segments (intro, credits, recap, preview) from its file's markers (<c>watch/{id}</c>'s <c>marker_segments</c>), as the
	/// built-in players read them; null when none could be read. The bridge's mpv gets Silo's markers by <c>set_markers</c> (B3) instead.
	/// </summary>
	public async Task<MediaSegmentDtoQueryResult?> SegmentsAsync(Guid itemId, IReadOnlyCollection<MediaSegmentType>? types, CancellationToken cancellationToken = default)
	{
		if (ContentIdOf(itemId) is not { } contentId)
		{
			return null;
		}

		using var watch = await playback.WatchAsync(contentId, cancellationToken).ConfigureAwait(false);
		var version = watch.RootElement.TryGetProperty("versions", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().FirstOrDefault() : default;
		var items = new List<MediaSegmentDto>();
		if (version.ValueKind == JsonValueKind.Object && version.TryGetProperty("marker_segments", out var markers) && markers.ValueKind == JsonValueKind.Array)
		{
			var n = 0;
			foreach (var m in markers.EnumerateArray())
			{
				MediaSegmentType? type = SiloTrackMap.Text(m, "kind") switch
				{
					"intro" => MediaSegmentType.Intro,
					"credits" => MediaSegmentType.Outro,
					"recap" => MediaSegmentType.Recap,
					"preview" => MediaSegmentType.Preview,
					_ => null,
				};
				if (type is not { } kind || types is { Count: > 0 } && !types.Contains(kind)
					|| !m.TryGetProperty("start_seconds", out var s) || !s.TryGetDouble(out var start) || !m.TryGetProperty("end_seconds", out var e) || !e.TryGetDouble(out var end))
				{
					continue;
				}

				items.Add(new MediaSegmentDto
				{
					Id = SiloIds.NameBased(itemId, $"segment:{n++}:{kind}"),
					ItemId = itemId,
					Type = Enum.Parse<MediaSegmentDto_Type>(kind.ToString()),
					StartTicks = (long)Math.Round(start * TimeSpan.TicksPerSecond),
					EndTicks = (long)Math.Round(end * TimeSpan.TicksPerSecond),
				});
			}
		}

		return new MediaSegmentDtoQueryResult { Items = items, TotalRecordCount = items.Count, StartIndex = 0 };
	}
}
