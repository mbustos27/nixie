# Silo, fully native (1.11): playback (S5)

On a native Silo sign-in, every player path plays through Silo's own playback protocol, version 3. The mapping is
written once, in C#, and the bridge's mpv and the built-in players both use it. The contract is
`ui\FluentFin.Core\Services\ISiloPlayback.cs`; the seam is `docs\SILO-NATIVE.md`; the bridge side is `docs\BRIDGE.md` §7.

## The pieces

All of these are in `ui\FluentFin.Core\Services\`.

| File | What it does |
|---|---|
| `SiloPlayback.cs` | `ISiloPlayback`: the requests and their retries. It also has the transport seam (`ISiloTransport`), URL resolving (`SiloUrls`), previews (`SiloTrickplay`) and the `watch/{id}` read |
| `SiloPlays.cs` | The service the players use: start, replan, progress, stop, the heartbeat, previews and markers, and the bridge's bodies (`AskOf`, `ProgressAsync(JsonObject)`, `StopAsync(JsonObject)`) |
| `SiloPlaySession.cs` | One play session: its ids, its plan, its sequence, its one `stop_id`, its replan history, and how it ended |
| `SiloPlayPlans.cs` | A plan as Jellyfin's `PlaybackInfoResponse` (`ToPlaybackInfo`); a terminal refusal as words (`Refusal`); the track numbering (`SiloTrackMap`) |
| `SiloPlayCapabilities.cs` | Nixie's device profiles as v3 capabilities, and what that loses |
| `SiloClient.Playback.cs` | `SiloClient`'s playback members, for the built-in players and the crash rule |
| `SiloSessions.Playback.cs` | Requests with a JSON body (start, replan, progress, the stop's `DELETE`), through S1's one `SiloSessions.SendAsync`, refreshed as every read is; `/playback` isn't counted against the budget |
| `SiloClient.PlaybackSession.cs` (S10) | The wiring below |

**Wiring (done by S10).** S1's native session begins one `SiloPlays` per session (`SiloClient.BeginPlayback`, from
`BeginNativeCatalog`) over `SiloSessionTransport`, its `ContentIdOf` the catalog's `SiloIds` map (packed ids decode alone).
The built-in players' profiles and the selected player come from `SiloClient.UseBuiltInPlayers` (App start). The bridge's
dispatcher (S6) plays through that same `siloClient.Plays`, so a session the backend started is the one the crash rule's
`Stop(PlaybackStopInfo)` stops. Open plays are stopped (`SiloClient.StopPlaysAsync`, 3 s at most) at Sign out, Switch user
and Switch profile before the token goes, and at the close after the backend's own stop; Logout, Switch user and another
sign-in let a session's plays go (`EndPlaybackAsync`). `ISiloPlayback.Stopped` is raised once per session (Silo took the stop,
or ended the session) and reaches `SiloLive` through `SiloClient.PlaybackStopped`.

## Start

`SiloPlays.PlayInfoAsync(itemId, ask)` works in this order:

1. **Capabilities,** read once and kept with their `installation_id`. A `409 installation_changed` reads them again
   and makes a new attempt.
2. **The item's files** (`GET /api/v2/watch/{content id}`): its versions, with their tracks and markers.
3. **`POST /api/v2/playback/start`,** carrying:
   - a fresh `playback_attempt_id` (`nixie-<32 hex>`) and the profile;
   - the file, and `allow_alternate_versions: false` when a version was picked;
   - the tracks, as Silo's ordinals;
   - `bandwidth_cap_kbps`, `quality_preference: "auto"` and `subtitle_fidelity_preference: "compatible"`;
   - the translated capabilities;
   - `start_position`: the ask's, for mpv (absent asks Silo for the saved spot). The built-in players get the item's resume point
     (0 from the start), so Silo anchors the stream there. They seek in the stream's own time: `SiloPlayerTime`, by play session,
     gives the item's position less the plan's offset. They report in that time too; `SiloClient` adds the offset back.
4. **Retries.** A start with no answer (none at all, a 5xx, or a 429 or 503 within the budget) is sent again
   unchanged, for up to 60 s. Silo is idempotent on the attempt and its body. A 4xx ends the start.
5. **The answer.** A terminal answer becomes a `SiloRefusal` in plain words, and the `Refused` event fires; it is not an
   exception. `session_expired` with `retryable` gets one new attempt.
6. **A restart of a stopped play is refused** ("stopped"), as is a replan answered 404 because Nixie's own stop got there
   first: never a new session behind a stop.
7. **Signed URLs only** (BRIDGE.md §7). A playable plan whose media would need the session's token
   (`SiloStream.IsBridgeSafe()` false) has its session stopped and is refused as `header_authenticated`. That goes for
   a replan too. Neither mpv nor a built-in player carries the token.

`SiloPlays.PartsAsync(itemId, options)` gives a start's fields from that one translation. They are S6's
`SiloPlayParts`, field for field: the file, the profile, the capabilities and context, the tracks as Silo's
identities, the cap, and whether the version was picked. The ask type is `SiloPlayOptions`; S6 declares its own
`SiloPlayAsk`.

**"No subtitles" can't be said at a start:** a v3 index is 0 or more. If Silo burns one in anyway, a `track_change`
replan with no subtitle turns it off. Otherwise the player just doesn't show the one Silo picked, and the answer's
`DefaultSubtitleStreamIndex` is -1.

## The PlaybackInfoResponse

The response has one media source. It carries:
- **`PlaySessionId`:** Silo's `session_id`.
- **`Id`:** the file's media-source Guid (`SiloIds`, N format).
- **The URL:** `TranscodingUrl` and `Path` are the plan's stream URL, made absolute on Silo's address and otherwise
  byte for byte: its `st` is never decoded. A root-relative `/api/...` URL joins the address; another root-relative
  one is relative to the API root (`/api/v2`).
- **Flags:** `SupportsDirectPlay` is true for `original_http` only, and `SupportsTranscoding` is always true. S6's
  mapper says false for every delivery. Whichever S10 keeps must match the `media.py` branch: with the original file,
  mpv's track ids are the file's own.

**Tracks** use the numbering Silo's Jellyfin layer gives the same file (checked on the QA server): the video tracks
first, then the audio tracks, then each subtitle at its own `index`, with sidecars after the embedded ones. Silo
addresses audio by its ordinal among the audio tracks. It addresses subtitles by one combined ordinal: sidecars first,
then embedded tracks in stream order, then downloaded ones. `SiloTrackMap` converts between the two. **S2's media
sources must number tracks the same way** (the version's `subtitle_tracks[].index`), so a track picked on a page is the
one asked for.

Each subtitle stream says how it arrives:
- `Embed`: an embedded track of the original file;
- `External`: Silo's sidecar URL, absolute, with `IsExternalUrl`;
- `Encode`: burned in (a bitmap with no sidecar, or Silo's burn-in).

The built-in players open an `External` one with `IsExternalUrl` at exactly that address
(`SubtitleStreamExtensions.DeliveryAddress`): never joined to the server's, never decoded. Such a subtitle is loaded from
its address whatever the play method (`UsesDeliveryUrl`), so a remux's embedded tracks come from Silo's sidecars.
Jellyfin's relative paths keep their old rule. A subtitle's log line drops `st` and `token` (`WithoutToken`).

`NixieSilo` holds:
- the delivery and the plan id;
- the timeline: `timelineOffsetSeconds`, `playerStartSeconds`, `sourceStartSeconds`, `canSeekAnywhere`,
  `seekWindowStartSeconds` and `seekWindowEndSeconds` (each only when given), and `seekRestoration`;
- `decisionReason` and `transformations` (their names);
- the quality rungs (`qualities`: label, name, height, bitrate) and `activeQuality`;
- `subtitleMode`, `subtitleIndex`, and `subtitleArtifact` (URL, format, timing origin);
- `headers`, the plan's own stream headers, never `Authorization` or `X-Profile-Token` (the backend keeps them from mpv
  since 1.22.1: BRIDGE.md §7, "The headers");
- `expiresAt`.

## Replan

A restart of a live session is `POST /playback/{session}/replan`. The operation is the ask's own, or it's told from
what changed:
- the quality: `quality_change`. That's a bitrate cap that moved, since the backend sends its profile's bitrate with
  every ask; the same cap keeps the session's quality. The cap is worked out as the start's: the lower of the profile's
  and the body's bitrates;
- a track: `track_change`;
- a position: `seek_reanchor`;
- otherwise: `failure_recovery`.

The request carries:
- `replan_request_id`, fresh per replan and the same on every retry, since the body is the same;
- the current plan's `plan_id` (as `failed_plan_id`) and its `plan_attempt_key`;
- `plan_attempt_id`, this client's id for the plan, made when it loads;
- for failures, the keys tried so far (16 at most) and `attempt_count` (1 to 8). Only a failure the backend named counts
  toward the 8; a guessed one doesn't (BRIDGE.md §7);
- the restart's own device profile's capabilities (the backend's "always transcode" is an empty direct-play list),
  except on a seek, where Silo takes no new evidence (v3 §6).

Silo's plan identity is deterministic. A seek re-anchor of the same route keeps its `plan_id` and only moves its
timeline (seen live).

How the answer is read:
- **A 404:** Silo ended the session (45 s with no report, or a restart). The viewer goes on in a new start from where
  they were, with the same audio and, when one was picked, the same version.
- **A 410:** the session is over. `playback_session_paused_timeout` says to play again to carry on;
  `playback_session_ended` (an administrator) is never started again by itself.

**Quality is a rung, not a bitrate.** A bitrate the viewer allows (`MaxStreamingBitrate`) becomes the plan's highest
`available_qualities` rung within it. It becomes `auto` when there's no limit or the limit carries the file as it is.
`SiloPlays.QualityFor` does this.

`SiloPlaySession.NeedsReanchor(position)` says whether a seek must go through Silo: the plan can't seek anywhere, and
the spot is outside its window. An open-ended window sends every seek back to Silo (v3 §5).

## Progress and stop

**Progress** uses the next `sequence` every time. A `409 progress_conflict` is sent once more under the next one. Other
answers:
- `stale_sample`: nothing is lost;
- a 404: `Ended = Expired`, and a new start picks up;
- a 410: `Ended = PausedTimeout` or `AdminEnded`;
- a `409 installation_changed`: capabilities are read again.

The backend reports every 5 s, paused too. The built-in players report every 20 s, so `KeepAlive` fills in every 5 s,
moving a playing position on. The heartbeat:
- starts with a built-in player's **first own report**, never at `Playing()`, and never from the start's position;
- runs once per session;
- ends when the session stops, or when the player's own reports have stopped for 45 s (Silo then ends a player that's
  gone).

On the bridge the backend is the one reporter. A sample takes its sequence, and checks for a stop, under the stop's own
lock: no sample goes after the stop's.

**Stop** is `DELETE /playback/{session}` with the session's one `stop_id` (a UUID made with the session) and a final
sample:
- **Retries:** while Silo can't be reached or is busy, it's retried within its own 30 s bound. A caller that stops
  waiting doesn't cancel it.
- **A second stop:** the crash rule beside the backend's waits for the first, or gets its receipt if it's done; nothing
  is sent twice.
- **A failed stop** isn't cached. The session is kept, its reports end, and the next stop is sent again with the same
  `stop_id`.
- **A 404:** Silo no longer knew the session.
- **The built-in players' `Stop()`** stops the session they last *reported*, as `JellyfinClient` does, since the
  player asks for the next item's URL before it stops the one it played. With none reported, it stops the one
  `Playing()` was told of (a file that didn't open), with no sample.
- **Played** is Silo's own threshold; marking played explicitly is `POST /watched` (S4).
- **A play the backend let go (1.11.2):** the start opens the session, so a load that failed after Silo planned it (a
  first start, or a restart mpv couldn't open) left it open for up to 45 s. The bridge's dispatcher hears the backend's
  `reported`; one other than `sent` for a session still open here is stopped (`SiloPlays.StopLetGoAsync`): the same
  `stop_id`, the last spot Silo took, or no sample when it took none. `docs\BRIDGE.md` §7, "One reporter".

## Stream credentials: what was found

Checked on the QA server on 2026-12-01:
- **The reference.** A plan's URLs carry `st`, a signed reference that alone opens the session's media. It needs no
  bearer and no profile.
- **Its life.** It lives as long as the play session and the sign-in that started it, and 24 h at most
  (`expires_at`). Plans that use `st` say `header_refresh: "none"`.
- **Across a token refresh.** An access-token refresh doesn't touch `st`. An open progressive GET from before the
  refresh read to its end, and a new range GET after it was answered 206.
- **After a stop,** the stream answers 410.

So **mpv's progressive GET survives a token refresh,** and nothing has to be refreshed during an ordinary play.

**The 90 s refresh rides on the progress reports**, once per expiry, 90 s before the stream's credentials run out
(`CredentialsDue`):
- **`"session"`:** reads `header_refresh_url`, only on Silo's own address, and keeps the fresh credentials on the
  session.
- **`"none"`:** `st` lives with its plan, so only a new plan (a replan) gives a new URL.

Either way `SiloPlays.StreamRefreshed` tells the player side. **1.11.1 wires it** (`docs\BRIDGE.md` §7, "A stream link
that runs out"). Neither mpv's open GET nor a built-in player can take a new URL mid-stream, so the play restarts at its
spot on a new plan:
- **When:** once per plan, 90 s before its link runs out, and never in the plan's first half (`CredentialsDue`, from
  `PlanSince`), so a link that lives only minutes isn't restarted over and over.
- **mpv:** the bridge's dispatcher hears the plays it carries reports for and sends `refresh_stream`. The backend restarts
  the item where the viewer is, asked as a `seek_reanchor` replan, paused again if it was.
- **The built-in players:** `SiloClient.StreamDue` (built-in sessions only) reaches the player page, which reopens the
  play on `SiloClient.RestreamAsync`'s new plan at its spot, with its start's tracks, paused again if it was. The old
  stream's Stopped is the reopen's own (10 s), so no stop is reported for it.
- **Silo keeps the old limit:** the replan that answers a restart owed for a link (`SiloPlaySession.RestreamFor`) checks
  that the new plan's link runs out later. If not, the old session is stopped at the spot and a new start from there
  answers instead (a new `PlaySessionId`). If even that session's link runs out no later, it is marked
  (`RestreamGivenUp`) and gets no more restarts, so none repeats on every report.
- **Checked live on the QA server (2026-12-04, `LiveSiloStreamLinkTests`, opt-in):** a link lives 24 h from its plan, and
  the restart's `seek_reanchor` replan keeps the session and gives a new link that runs out 24 h from the replan (3 s
  later after a 3 s wait), for `original_http` and `server_remux_hls` alike; the new link opens with `st` alone (206,
  200). So on Silo the replan is what runs, and the fallback stays for a Silo that keeps the old limit (the fake's
  `KeepLinkOnReplan`).
- **Known limit (built-in players):** the reopen uses the tracks the play started with, not one changed in the player
  since.

**The built-in players can't send headers as Nixie wires them.** `IMediaPlayerController.Play` takes only a URL:
- Flyleaf opens it with `Open(url)`;
- the Windows player uses `MediaSource.CreateFromUri`;
- VLC gets the URL alone.

So a plan without `st` is refused for them too, as it is for mpv. Flyleaf also URL-decodes the whole URL before it
opens it. The QA server's `st` is URL-safe (no `%` or `+`, checked live), so that's harmless today; a `st` with either
would break there.

**Never logged:** `st=`, a token, or a header's value. Logs give the route, the status and the problem's code.
`MaskApiKey` masks `st=` too (the built-in players' error lines). `BridgeRedaction` masks it already (S0). **S6:** add
it to the backend's redacted query keys.

## Capabilities: what's lossy

`SiloPlayCapabilities.FromProfileJson` and `FromProfile` make one translation for the backend's `get_profile` (sent
in `get_play_info`'s body) and the built-in players' profiles:

1. **Evidence is `declared`** for video and audio. Silo matches flat codec lists, and there is no validated audio
   passthrough.
2. **"Any" becomes a list.** A direct-play profile that names no codec or container becomes fixed lists of what FFmpeg
   plays.
3. **Codec conditions kept:**
   - the bit-depth ceiling;
   - SDR only;
   - no Dolby Vision;
   - width and height ceilings (as `video_decode` bounds and `max_resolution`);
   - a codec ruled out.

   Everything else is dropped: levels, frame rates, bitrates and audio channels.
4. **HDR is the player's, not the screen's.**
   - mpv claims `client_managed_dynamic_range_v1` on the original file: it tone-maps to whatever screen it has.
   - Dolby Vision profiles 5 and 8 are mpv's alone.
   - The built-in players claim HDR10 and HLG.
5. **Subtitles become six switches** per delivery. Font bundles count only for mpv's original file.
6. **Transcoding:** the transcoding profile's codecs become the `hls` class. Its container is `"hls"`, as Silo's web
   player sends it; Silo refuses any HLS route otherwise ("cannot decode the planned transcode recipe", seen live).
7. **Bitrate:** `MaxStreamingBitrate` becomes `bandwidth_cap_kbps` (none at 1 Gbps or more). `MaxStaticBitrate` is
   dropped.
8. **mpv picks its own audio track** in the original file (`client_selected_audio_track_v1`).

## Previews and markers

- **Previews:** when a play starts on a file with previews (`trickplay_available`), `watch/{id}/trickplay` is read in
  the background. `TrickplayField(itemId)` is Jellyfin's `Trickplay` field for it, which `TrickplayTiles` reads (S2 can
  put it on the item). `GetTrickplayImage` returns the sheet's signed URL, read again near `expires_at`.
- **Markers:** the file's `marker_segments` become the built-in players' skip segments (`GetMediaSegments`). The
  bridge's mpv gets Silo's markers by `set_markers` (B3).

## For the other streams

- **S6:** S6's dispatcher (`wip/111-bridge`, `BridgeServerDispatcher`) plays through these, on `SiloClient.Plays`: one
  mapper and one session list. S6 removed its own (and `ISiloPlayRequests`), and added to `ReplanAsync` the restart
  after a replan's `410 playback_session_paused_timeout` (an administrator's end is still left). Its entry points:
  - `get_play_info`: `PlayInfoAsync(itemId, SiloPlays.AskOf(body, replan))`. Answer with `Response`, or with `refused`
    and `Refusal.Reason` (for the log; the words are `Refusal.Words`).
  - `session_progress`: `ProgressAsync(body)`. Answer `Unknown` or `Ended` as `not_found`, so the backend restarts
    with `get_play_info` `replan`; that is a new start from its position.
  - `session_stop`: `StopAsync(body)`.
  - `session_playing` and `close_transcode` are answered at once.
  - Send `StartTimeTicks` in the body (0 for "from the beginning"). Without it Silo starts at the saved spot.
- **S2:** number tracks as `SiloTrackMap` does, and put `TrickplayField` on the item.
- **Everyone:** a member made native is listed in your own `SiloClientTests.Sn.cs` (`NativeSn`), not in
  `SiloClientTests.cs`.
