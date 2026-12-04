using System.Text.Json;
using System.Text.Json.Nodes;
using FluentFin.Core.Contracts.Services;
using Jellyfin.Sdk.Generated.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Serialization.Json;

namespace FluentFin.Core.Services;

/// <summary>
/// Nixie 1.11 (silo, S5): <see cref="SiloClient"/>'s playback members on Silo's own API (protocol v3), through <see cref="Plays"/>: the one
/// <see cref="SiloPlays"/> the bridge's dispatcher (S6) uses too, so a session the backend started is the one the crash rule stops.
/// <list type="bullet">
/// <item><see cref="GetMediaUrl"/>: the built-in players' start, at the item's resume point, so Silo anchors the stream there (the player
/// seeks in the stream's own time: <see cref="SiloPlayerTime"/>).</item>
/// <item><see cref="Playing"/>: no report (Silo's start is the report), and no heartbeat yet.</item>
/// <item><see cref="Progress"/>: the session's next sample, in the item's time (the plan's offset added). The first of a built-in player's
/// session starts its 5 s heartbeat (the review's Major 1: never from a position the player didn't give).</item>
/// <item><see cref="Stop(PlaybackStopInfo)"/>: the session's one stop.</item>
/// <item><see cref="Stop()"/>: the session the built-in player last reported (as on Jellyfin; the backend stops its own); else the one it
/// started playing and never reported (a file that didn't open), with no sample.</item>
/// <item><see cref="GetTrickplayImage"/>: a sheet's signed URL, from the previews read when the play started.</item>
/// <item><see cref="GetMediaSegments"/>: the file's markers as skip segments.</item>
/// </list>
/// Like <see cref="JellyfinClient"/>'s, these never throw out to a page: a failure is logged (never a URL's <c>st</c> or a token) and is
/// nothing to play, no report, no segments.
/// </summary>
public sealed partial class SiloClient
{
	// the built-in player's last start; the one Playing() was told of; and the one it last reported, which Stop() stops first: as
	// JellyfinClient's "current item", since the player asks for the next item's URL before it stops the one it played
	private SiloPlaySession? _builtInSession;
	private string? _playingSession;
	private string? _reportedSession;

	/// <summary>Playback on Silo (S1/S10 wire it with the native session: <see cref="UsePlayback"/>); null until then.</summary>
	public SiloPlays? Plays { get; private set; }

	private IDeviceProfileFactory? _profiles;
	private Func<SiloPlayer> _builtInPlayer = () => SiloPlayer.Flyleaf;

	/// <summary>
	/// Wires playback: the session's <see cref="SiloPlays"/>, the built-in players' device profiles, and which built-in player is selected.
	/// </summary>
	public void UsePlayback(SiloPlays plays, IDeviceProfileFactory? profiles = null, Func<SiloPlayer>? builtInPlayer = null)
	{
		// 1.11.1: a built-in player's link that runs out is told on (StreamDue), once however often this is called
		if (Plays is { } before && !ReferenceEquals(before, plays))
		{
			before.StreamRefreshed -= ForwardStreamDue;
		}

		plays.StreamRefreshed -= ForwardStreamDue;
		plays.StreamRefreshed += ForwardStreamDue;
		Plays = plays;
		_profiles = profiles;
		_builtInPlayer = builtInPlayer ?? _builtInPlayer;
	}

	public async Task<MediaResponse?> GetMediaUrl(BaseItemDto dto, PlaybackSelection? selection = null)
	{
		if (dto.Id is not { } id || dto.Type is not (BaseItemDto_Type.Episode or BaseItemDto_Type.Movie) || dto.MediaType is not BaseItemDto_MediaType.Video)
		{
			return null;
		}

		if (Plays is not { } plays)
		{
			_logger.LogWarning("[silo] no native session to play {ItemId} with", id);
			return null;
		}

		try
		{
			if (_profiles is not null)
			{
				await _profiles.PrepareAsync();
			}

			var ask = new SiloPlayOptions
			{
				Player = _builtInPlayer(),
				DeviceProfile = SiloPlayCapabilities.ProfileJson(_profiles?.GetDeviceProfile()),
				AudioIndex = selection?.AudioStreamIndex,
				SubtitleIndex = selection?.SubtitleStreamIndex,
				// the resume point the player seeks to (PlaylistItem.TakeStartPosition's): Silo anchors the stream there, so a remux's
				// window starts at it instead of the player waiting for the stream to get there (the review's Minor 8)
				StartSeconds = dto.UserData?.PlaybackPositionTicks is > 0 and var resume ? resume / (double)TimeSpan.TicksPerSecond : 0,
			};
			return Respond(await plays.PlayInfoAsync(id, ask));
		}
		catch (Exception ex) when (ex is SiloException or JsonException or HttpRequestException or OperationCanceledException)
		{
			_logger.LogWarning("[silo] {ItemId} couldn't be started ({Error})", id, ex is SiloException s ? $"{s.Status}, {s.Code ?? s.Failure.ToString()}" : ex.GetType().Name);
			return null;
		}
	}

	// a plan as the built-in player opens it: its URL, how it plays, its session (the one Stop() stops), its media source
	private MediaResponse? Respond(SiloPlayInfo info)
	{
		if (info.Response?["MediaSources"] is not JsonArray { Count: > 0 } sources || info.Session is not { } session)
		{
			return null;
		}

		using var doc = JsonDocument.Parse(sources[0]!.ToJsonString());
		var source = new JsonParseNode(doc.RootElement).GetObjectValue(MediaSourceInfo.CreateFromDiscriminatorValue);
		if (source?.TranscodingUrl is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
		{
			return null;
		}

		_builtInSession = session;
		SiloPlayerTime.Note(session.SessionId, session.Plan.Timeline.TimelineOffsetSeconds); // the player seeks in the stream's own time
		var method = session.Plan.Delivery switch
		{
			SiloDeliveries.OriginalHttp => PlaybackProgressInfo_PlayMethod.DirectPlay,
			SiloDeliveries.RemuxProgressive or SiloDeliveries.RemuxHls => PlaybackProgressInfo_PlayMethod.DirectStream,
			_ => PlaybackProgressInfo_PlayMethod.Transcode,
		};
		return new MediaResponse(uri, method, session.SessionId, source.Id ?? "", source);
	}

	// ---- 1.11.1: a stream link that runs out (docs\BRIDGE.md §7) ----

	/// <summary>
	/// 1.11.1: a built-in player's play whose stream link runs out within 90 s (Silo's signed reference lives with its plan): the player
	/// restarts at its spot on a new plan (<see cref="RestreamAsync"/>). mpv's are the bridge's (<c>refresh_stream</c>), never told here.
	/// </summary>
	public event EventHandler<SiloStreamRefreshed>? StreamDue;

	private void ForwardStreamDue(object? sender, SiloStreamRefreshed e)
	{
		if (e.Player != SiloPlayer.Mpv && e.Credentials is null)
		{
			StreamDue?.Invoke(this, e);
		}
	}

	/// <summary>
	/// 1.11.1: the built-in player's play of <paramref name="sessionId"/> on a new stream link, from <paramref name="playerPosition"/> (the
	/// player's own time): a <c>seek_reanchor</c> replan there, so Silo's new plan carries a new link (a new session from the same spot when
	/// Silo kept the old limit). As <see cref="GetMediaUrl"/> answers; null when it can't (no such built-in session, a refusal: logged), and
	/// the play then goes on until its link runs out.
	/// </summary>
	public async Task<MediaResponse?> RestreamAsync(string sessionId, TimeSpan playerPosition)
	{
		if (Plays is not { } plays || plays.Session(sessionId) is not { Player: not SiloPlayer.Mpv } session)
		{
			return null;
		}

		try
		{
			var info = await plays.PlayInfoAsync(session.ItemId, new SiloPlayOptions
			{
				Player = session.Player,
				ReplanSessionId = sessionId,
				Operation = SiloReplanOperations.SeekReanchor,
				StartSeconds = Math.Max(0, playerPosition.TotalSeconds) + session.Plan.Timeline.TimelineOffsetSeconds, // the item's time
			});
			if (Respond(info) is not { } fresh)
			{
				_logger.LogWarning("[silo] the play couldn't go on on a new stream link ({Reason}); it stops when its link runs out", info.Refusal?.Reason ?? "no stream");
				return null;
			}

			if (fresh.PlaybackSessionId != sessionId)
			{
				// a new session took over (Silo kept the old one's limit): the old one is stopped; Stop() stops the new one from now on
				_playingSession = fresh.PlaybackSessionId;
				if (_reportedSession == sessionId)
				{
					_reportedSession = null;
				}

				SiloPlayerTime.Forget(sessionId);
			}

			_logger.LogInformation("[silo] the play goes on on a new stream link from its spot ({How})", fresh.PlaybackSessionId == sessionId ? "the same session" : "a new session");
			return fresh;
		}
		catch (Exception ex) when (ex is SiloException or JsonException or HttpRequestException or OperationCanceledException)
		{
			_logger.LogWarning("[silo] the play couldn't go on on a new stream link ({Error}); it stops when its link runs out", ex is SiloException s ? $"{s.Status}, {s.Code ?? s.Failure.ToString()}" : ex.GetType().Name);
			return null;
		}
	}

	/// <summary>Not used in Nixie (docs\SILO-NATIVE.md): Silo's downloads are another API; nothing.</summary>
	public Uri? GetStreamUrl(BaseItemDto dto) => null;

	/// <summary>A sheet of the item's seek-bar previews: its signed URL as Silo gave it; <c>about:blank</c> when none was read.</summary>
	public Uri GetTrickplayImage(BaseItemDto dto, int index, int resolution) =>
		dto?.Id is { } id && Plays?.TrickplaySheet(id, index) is { } sheet ? sheet : new Uri("about:blank");

	/// <summary>
	/// Silo's start is the report: nothing is sent, and no heartbeat starts here (a file that fails to open still gets this call). The session
	/// is the one <see cref="Stop()"/> stops if the player never reports it.
	/// </summary>
	public Task Playing(BaseItemDto dto)
	{
		if (_builtInSession is { } session && session.ItemId == dto?.Id)
		{
			_playingSession = session.SessionId;
		}

		return Task.CompletedTask;
	}

	/// <summary>
	/// The built-in player's report, in its own time: the item's position is it plus the plan's offset. The first report of a built-in
	/// player's session starts the session's heartbeat, from that position.
	/// </summary>
	public async Task Progress(PlaybackProgressInfo info)
	{
		if (Plays is not { } plays || info is null || (info.PlaySessionId ?? info.SessionId) is not { } sessionId)
		{
			return;
		}

		var session = plays.Session(sessionId);
		var position = (info.PositionTicks ?? 0) / (double)TimeSpan.TicksPerSecond + OffsetOf(session);
		try
		{
			if (await plays.ProgressAsync(sessionId, position, info.IsPaused == true) != SiloProgressOutcome.Unknown)
			{
				_reportedSession = sessionId;
				if (session is { Player: not SiloPlayer.Mpv })
				{
					plays.KeepAlive(session); // once per session; never from a position the player didn't give
				}
			}
		}
		catch (Exception ex) when (ex is SiloException or OperationCanceledException)
		{
			_logger.LogInformation("[silo] a progress report didn't get through ({Error})", ex is SiloException s ? $"{s.Status}, {s.Code ?? s.Failure.ToString()}" : "cancelled");
		}
	}

	/// <summary>A stop: the backend's (the crash rule: the item's position) or a built-in player's (its own time: the plan's offset added).</summary>
	public Task Stop(PlaybackStopInfo dto)
	{
		if (Plays is not { } plays || dto is null || (dto.PlaySessionId ?? dto.SessionId) is not { } sessionId)
		{
			return Task.CompletedTask;
		}

		double? position = dto.PositionTicks is { } ticks ? ticks / (double)TimeSpan.TicksPerSecond + OffsetOf(plays.Session(sessionId)) : null;
		return StopSessionAsync(plays, sessionId, position);
	}

	/// <summary>
	/// The play the built-in player last reported, stopped at its last position (already the item's): what <see cref="JellyfinClient"/>'s
	/// <c>Stop()</c> stops (its "current item"), never the one just started for the next item, and never the backend's (it stops its own).
	/// With none reported, the one it was playing (a file that didn't open): with no sample, so Silo's saved spot stays as it is.
	/// </summary>
	public Task Stop()
	{
		if (Plays is not { } plays || (plays.Session(_reportedSession) ?? plays.Session(_playingSession)) is not { } session)
		{
			return Task.CompletedTask;
		}

		return StopSessionAsync(plays, session.SessionId, session.LastPosition);
	}

	private async Task StopSessionAsync(SiloPlays plays, string sessionId, double? position)
	{
		try
		{
			await plays.StopAsync(sessionId, position);
		}
		catch (Exception ex) when (ex is SiloException or OperationCanceledException)
		{
			_logger.LogWarning("[silo] the stop of a play didn't get through within 30 s ({Error}); Silo ends it by itself",
				ex is SiloException s ? $"{s.Status}, {s.Code ?? s.Failure.ToString()}" : "cancelled");
		}
		finally
		{
			if (_builtInSession?.SessionId == sessionId)
			{
				_builtInSession = null;
			}

			if (_reportedSession == sessionId)
			{
				_reportedSession = null;
			}

			SiloPlayerTime.Forget(sessionId);
			if (_playingSession == sessionId)
			{
				_playingSession = null;
			}
		}
	}

	// a built-in player's time is the stream's: the item's is it plus the plan's offset (0 unless Silo anchored the stream mid-file)
	private static double OffsetOf(SiloPlaySession? session) =>
		session is { Player: not SiloPlayer.Mpv } built ? built.Plan.Timeline.TimelineOffsetSeconds : 0;

	public async Task<MediaSegmentDtoQueryResult?> GetMediaSegments(BaseItemDto dto, MediaSegmentType[]? types = null)
	{
		if (dto?.Id is not { } id || Plays is not { } plays)
		{
			return null;
		}

		try
		{
			return await plays.SegmentsAsync(id, types);
		}
		catch (SiloException ex)
		{
			_logger.LogInformation("[silo] the skip segments of {ItemId} couldn't be read ({Status}, {Code})", id, ex.Status, ex.Code ?? ex.Failure.ToString());
			return null;
		}
	}
}
