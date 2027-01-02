# Bridge protocol (UI ⇄ backend), version 1

FluentFin (C#, `ui/`) is the face of the app: login, servers, libraries, item pages,
settings, the Jellyfin dashboard. jellyfin-mpv-shim (Python, `backend/`) is the
playback engine: PlaybackInfo and the transcode decision, track selection, mpv and its
options/shaders/SVP, mpv's bar (uosc, or the shim's OSC: trickplay, skip intro), progress reporting to the
server, next-episode handling.

The UI starts the backend as a **child process** and talks to it over **stdio**. This
file is the contract both sides build against. Change it here first, then on both sides.

## 1. Process and framing

- Started by the UI as
  `<python> -I -m jellyfin_mpv_shim.bridge --config-dir <dir> [--log-file <path>] [--log-level debug|verbose]`
  (dev, from `backend\.venv`), or in a release as the frozen
  `<app>\backend\fluentfin-mpv-backend.exe` with the same arguments (PyInstaller, one folder: the
  interpreter runs in that process, so the job holds it from its first instruction;
  `tools\release`). **argv and the environment carry no secrets.**
- <!-- devlogs --> `--log-level` (2026-12-06): passed by a UI whose own log is detailed (a dev build, a data folder of
  its own, `NIXIE_LOG_LEVEL`, or Settings > About > Detailed logs; README "Detailed logs"), never by an installed run
  with none of them. `debug` and `verbose`: the backend's log file at DEBUG and mpv's messages from `v`, never mpv's
  `debug` (FFmpeg's request dumps there carry every header); the file's first DEBUG line names these levels, whether
  anything plays or not. mpv's own lines lose every URL's query and every header value (`http-header-fields` keeps
  only its names; the UI's in-process mpv does the same). Either way the apiclient's, `requests`' and `urllib3`'s
  loggers stay at INFO or above (their debug lines carry request headers, bodies and query strings), and **stderr
  keeps the level it would have had without the flag**, so the UI's copy of it is unchanged. `info`, or no flag, is
  today's level (`mpv_log_level` in `conf.json`).
- `--log-file`: opened afresh at each start, after the earlier ones are kept: `mpv-backend.log` becomes
  `mpv-backend.log.1`, and so on up to `.5` (the oldest is dropped), in every run, so a restart no longer wipes the
  run before it. The current file is moved first; when it can't be (another window's backend still writes it),
  nothing is shifted or dropped and this run appends to it instead. One run's file takes only WARNING and up from
  45 MB and nothing at all from 50 MB (one line says each), so the backend's logs stay under about 300 MB. <!-- end devlogs -->
- Config dir: `%LOCALAPPDATA%\Nixie\mpv-backend\` (the UI passes it as `--config-dir`) — the shim's `conf.json`,
  `mpv.conf`, `input.conf`, shader packs live there. It is separate from a standalone
  jellyfin-mpv-shim install so the two never share a lock, credentials or settings.
  The UI's own data folder is `%LOCALAPPDATA%\Nixie\` (not upstream FluentFin's
  `%LOCALAPPDATA%\FluentFin\`), so this fork never shares saved servers, passwords or
  settings with an upstream FluentFin install. (It was `%LOCALAPPDATA%\Seaglass\` in 1.1.x and
  `%LOCALAPPDATA%\FluentFinMpv\` before 1.1.0; the UI copies the newest of them to `Nixie\` once at start-up,
  never moving or deleting the old one.) A dev or test run started with
  `Nixie.exe --data-dir <folder>` (or `FLUENTFIN_MPV_DATA_DIR=<folder>`) keeps both under
  that folder instead (`<folder>\mpv-backend\`, `<folder>\Logs\`; `tools/README.md`).
- Framing: UTF-8 JSON, **one object per line** (`\n`), no BOM.
  - UI → backend: the backend's **stdin**.
  - backend → UI: the backend's **stdout**, protocol only. At startup the bridge
    duplicates fd 1 for the protocol and points `sys.stdout` *and* fd 1 at stderr, so a
    stray `print` or a C library writing to stdout can never corrupt the stream.
  - **stderr** is free-form log text. The UI copies it to its own log file. Neither side
    ever logs an access token (redact `accessToken`, `api_key=`, `X-Emby-Token`,
    `Authorization` values). <!-- 1.11 silo --> 1.11: and Silo's credentials: `st=` (a stream's signed reference),
    `token=`, `X-Profile-Token` values, and every value of a `headers` object (`NixieSilo.headers`, §7). <!-- end 1.11 silo -->
- The UI puts the child in a Windows **Job Object with KILL_ON_JOB_CLOSE**, so the backend
  (and the mpv it may spawn) dies with the UI even on a crash.
- **stdin EOF = shutdown** (final progress report, then exit 0; same 8 s deadline as the
  `shutdown` command in §3, exit 1 when it runs out). <!-- 1.11 silo --> On a server connected as `"silo"` there is
  no final report after EOF: it would be a `server_call` nobody can answer (§7, "stdin EOF"). <!-- end 1.11 silo -->

## 2. Message shapes

```jsonc
// request, UI -> backend
{"id": 7, "cmd": "seek", "args": {"positionTicks": 6000000000}}
// response, backend -> UI (exactly one per request, same id)
{"id": 7, "ok": true, "result": {}}
{"id": 7, "ok": false, "error": {"code": "no_playback", "message": "Nothing is playing"}}
// event, backend -> UI (no id)
{"event": "position", "data": {"positionTicks": 6001234567, "durationTicks": 72000000000}}
```

- `id` is a positive integer chosen by the UI, unique per process lifetime.
- Unknown `cmd` → `unknown_cmd`. Missing/ill-typed args → `bad_args`. Unknown fields in
  `args` are ignored (forward compatibility). Unknown events are ignored by the UI.
- Times are Jellyfin **ticks** (100 ns), integers. Track indices are Jellyfin
  **MediaStream indices**, not mpv track ids. Subtitle index `-1` = off.
- Item ids, in `play` args and in every event, are Jellyfin ids in **N format** (32 lowercase
  hex digits, no dashes). Receivers still compare ids case- and dash-insensitively.
- A response means the command was **accepted**, not that its effect finished
  (`play` returns once the shim has the request, not when the file is open). Effects are
  observed through events.

- A line that is not a JSON object with a positive integer `id` gets **no response**; the
  backend emits `error {"code":"bad_args","fatal":false}` and keeps reading. A valid `id`
  with a missing or non-string `cmd`, or non-object `args`, is answered `bad_args`.
- Responses are matched by `id` and need not follow request order. Commands other than
  `ping`, `get_state`, `shutdown` <!-- 1.11 silo -->and `server_result` (1.11, §7)<!-- end 1.11 silo --> run in the order received. A command that needs a
  connection fails `not_connected` before its args are checked. <!-- 1.6 player --> `get_stats` (1.6) is
  read beside them, never in that order: it never delays another command (§4). <!-- end 1.6 player -->

Error codes: `not_connected`, `bad_args`, `unknown_cmd`, `auth_failed`,
`server_unreachable`, `mpv_failed`, `mpv_not_found`, `no_playback`, `window_locked`, `internal`,
`not_allowed` (1.6 player), `stream_lost` (1.12.3, an `error` event only: §5 `reconnecting`).
`mpv_not_found` (added in protocol 1 without a version bump) is `connect`'s answer when the mpv the backend
would start itself (`embedded`/`standalone`; never `attached`) cannot be found: no `mpv_ext_path` naming a
file, none on PATH, none in a WinGet install. Any other failure to start mpv stays `mpv_failed`. A UI that does not
know the code treats it as any failed `connect`; FluentFin says what to do (use its own controls, or install mpv).
<!-- 1.6 player -->
`not_allowed` (1.6, added in protocol 1 without a version bump) is the code of a non-fatal `error` event: the server will
not convert the video for this account, so a lower quality (`set_quality`) is not applied and the item plays on as it was.
Its message is written to be shown as it is. A UI that does not know the code shows it as any non-fatal `error`.
<!-- end 1.6 player -->

## 3. Lifecycle

1. Backend starts, emits `{"event":"hello","data":{"protocol":1,"backend":"jellyfin-mpv-shim","version":"<CLIENT_VERSION>","bridge":"<bridge version>"}}`
   once it is reading stdin. <!-- 1.11 silo --> 1.11: and `"serverKinds": ["jellyfin", "silo"]`, the server kinds it can connect as
   (§7); absent means `["jellyfin"]`. <!-- end 1.11 silo -->
2. UI sends `connect` (§4). Until it succeeds, every other command except `ping`,
   `get_state`, `shutdown` <!-- 1.11 silo -->and `server_result` (1.11: `connect`'s own `get_user` on Silo is answered by one, §7)<!-- end 1.11 silo --> fails with `not_connected`. The UI may start the backend and
   send it ahead of the first Play, with `prewarm` (§4); Nixie 1.16 does so when the first item, season or episode page is shown, not at sign-in (Home idle carries no backend), and a Play with no pre-warm starts it itself, and only `play` when the user does (with an
   `attached` window it starts the backend then and connects at the first play); it
   shuts such a backend down when the user signs out. A backend that dies while idle
   leaves nothing to report (§6) and is started again by the next `play`.
3. UI sends `play`, transport commands, etc. Backend emits events.
4. UI sends `shutdown` (or closes stdin). Backend stops playback, sends the final
   progress report, replies, exits 0 (1 if the shutdown deadline below ran out).

Ordering: a `play` response may arrive before or after the first `state` event it causes,
and `connect` may emit `state` (`idle`). The UI must not rely on either order.

`connect` may be sent again (server or user switch); it replaces the server client and
stops any playback first. `window` is required on the first `connect` and may be omitted
later. `connect` verifies the token with one request on the client that will play:
`GET /Users/Me`, whose `Id` must equal `connect.user.id`. A mismatch, 401 or 403 →
`auth_failed`; no connection, timeout, 5xx, an empty or non-JSON body → `server_unreachable`.
Either way the backend is **not connected**.

`shutdown` runs under **one overall deadline of 8 s** in the backend (control worker, player
lock, report lock and the final Stopped report all share it): it answers and exits within
~9 s even on a hung server (then without the final report, exit 1). The UI hides its window
at once and sends `shutdown` (after waiting up to 3 s for a backend still starting or a `connect` still unanswered;
one that is still not done then is killed as part of the close; a pending `play` is not
waited for: the backend runs `shutdown` alongside it, under its own deadline), then waits
up to 10 s from sending it for the process to exit, then kills the job — so the backend's
budget always fits inside the UI's. Measured with each server endpoint hung in turn: answer
and exit by 8.04 s, no mpv left behind; likewise with mpv itself not answering, alone or
while a slow PlaybackInfo holds the player lock (by 8.05 s; the backend ends an external
mpv by its process handle as a last resort). A slow (3 s per request) server still gets
the normal shutdown with its Stopped report and exit 0.

<!-- 1.12.3 logs -->
**Windows ending the session (1.12.3).** When Windows shuts down, restarts or signs the user out while something plays
or is paused, the stop and its place reach the server before the processes go:
- **Order.** The UI asks Windows to end it before other apps (`SetProcessShutdownParameters(0x3FF)`), and the backend
  asks to be ended after them (`0x100`, Windows only, at its start). So the backend and its mpv are still there while
  the UI handles the session's end.
- **The UI** runs its close's stop (this section's `shutdown`, then §6's report and §7's Silo stops) as soon as its main
  window gets `WM_ENDSESSION` with the session really ending, and holds that message until it is done, for at most
  **4 s** in all (Windows shows its "apps still closing" screen after 5 s). `WM_QUERYENDSESSION` only says so in the log:
  another app may still cancel the shutdown, and a cancelled one must find the video where it was. The close's stop runs
  once, whether the session's end or the window's close asks first.
- **An app's end alone** (`ENDSESSION_CLOSEAPP`, sent by Restart Manager when an installer replaces Nixie's files) ends no
  session, so Windows doesn't end the process: after the same stop, the UI closes itself the window's way (its services,
  then the window), queued behind the message. Before 1.12.3 it stayed open, black, with its stop spent.
- **The backend** changes nothing: `shutdown` sends its final Stopped report as always.
- **Windows' own end of the backend** has exit code `0x40010004`. The UI logs it as Windows ending the session, never as
  a crash, and it counts as §6's unexpected exit even after the UI's own `shutdown`: a session still open then (no
  `reported` yet) gets the UI's one Stopped report with the latest position.
<!-- end 1.12.3 logs -->

A server switch (`connect` to another server while the old one hangs) retires the old
client first: its requests get at most 2 s more (counted from the switch, or from the
request's own start if later), no retries, so the old server may lose its Stopped report. Measured: `connect` answers within 2.1 s, and the new server's first
Playing report arrives within ~4 s of `play` (one more 2 s wait for a transcode's stream
release). With `--dev`, a window-only `connect` succeeds with
`connected: false`: transport commands and `play_file` work, `play` still fails
`not_connected`. Its `window` part is fixed for the process lifetime: a
different `window` on a later `connect` fails with `window_locked`, and the UI restarts
the backend to change it.

## 4. Commands

| cmd | args | notes |
|---|---|---|
| `ping` | — | result `{}` |
| `connect` | see below | result `{"mpv": "<mpv version>", "mpvBackend": "libmpv" \| "external"}` |
| `play` | `itemIds: string[]` (required, ≥1), `startIndex: int=0`, `startPositionTicks: int=0`, `mediaSourceId: string?`, `audioStreamIndex: int?`, `subtitleStreamIndex: int?`, `subtitleMode: string?`, `queueFollows: bool?` | Mirrors the server's remote **Play/PlayNow** command and goes down the same path in the shim (`event_handler.start_playback`), so transcode decisions, remembered tracks, next-episode and progress reporting are the shim's own. Replaces anything playing. <!-- 1.12.3 play --> `subtitleMode` (1.12.3): the profile's Subtitles mode as the UI knows it (Jellyfin's `SubtitleMode` name, e.g. `Default`, `Smart`, `None`; letters and digits, at most 32, else `bad_args`), for the kept track choices below; left out or null: not known. Added in protocol 1 without a version bump. <!-- end 1.12.3 play --> <!-- 1.13 start --> `queueFollows` (1.13; true or false, left out or null = false, anything else `bad_args`): the UI is still reading the rest of the queue from the server and sends it with `set_queue` once it has it, so `itemIds` holds only what it has now (an item page's episode starts before the series' episode list is read). <!-- 1.23.1 play --> The UI (1.23.1) says it also for a queue it has read whole that starts at its first item (a series' or a season's Play with nothing watched), and sends the `set_queue` right behind the `play`: nothing is earlier than such a queue's first item, and said this way the backend does not read the series' episodes to find that out (all 400 of a long show a second time on every such Play). <!-- end 1.23.1 play --> Until that `set_queue` comes, `QUEUE_FOLLOW_WAIT` (20 s) passes, or another `play`, a `stop` or a `connect` comes, the item's `next` event says `"queueFollows": true` (§5) and **a move waits for the rest**: a `next` or `previous` (the command, and the backend's own bar and keys) and, with `set_auto_play` on, the item's end; then it goes on with the queue as it is. **The UI (1.14) holds a Next or Previous pressed before then** and sends it once the rest is in (the `next` event names a neighbour), or says why not, so a press never holds the play worker (an audio or subtitle switch made meanwhile goes at once) and a long show whose episodes take longer than `QUEUE_FOLLOW_WAIT` still moves on; the backend's wait stays for its own bar and keys, the item's end, and an older UI. No earlier episodes are put into such a play's queue by the backend (§5 `next`): the UI's queue has them. Added in protocol 1 without a version bump: an older backend ignores it (§2) and answers `set_queue` `unknown_cmd`, and the item plays alone. <!-- end 1.13 start --> |
<!-- 1.13 start -->
| `set_queue` | `itemIds: string[]` (required, ≥1), `index: int` (required) | **1.13 start.** The rest of the queue of the latest `play`, when that play said `queueFollows`: `itemIds` is the whole queue, and `itemIds[index]` is the item the play started (its `itemIds[startIndex]`). The queue becomes `itemIds` around that item, which goes on as it is: no restart, no report, its tracks and position kept. `state.queue` and a new `next` event (without `queueFollows`) follow, and a move waiting for the rest goes on with it. Applied once the item exists: at once while it plays, else as soon as its start is done (a start that failed takes none). Result `{"accepted": bool}`: `true` when a play waits for it (also one that comes after `QUEUE_FOLLOW_WAIT`: only the waiting stopped then); `false`, and nothing changed, when none does (the play didn't say `queueFollows`; another `play`, a `stop` or a `connect` came since; this play's `set_queue` came already) or `itemIds[index]` is not the play's item. The UI sends one for every play that said `queueFollows`, the picked item alone (`[id]`, `index` 0) when the rest couldn't be read or the item isn't in it: that ends the wait. Ids compare without case or dashes. `not_connected` before a `connect` with a server; `bad_args` for `itemIds` missing, empty or not item ids, or `index` missing or outside it. Added in protocol 1 without a version bump. |
<!-- end 1.13 start -->
| `pause` / `unpause` / `toggle_pause` | — | |
| `stop` | — | Stops and reports stop to the server. Answered at once; the stop and its report follow (a hung progress report never delays the answer or a following `connect`). State → `idle`. |
| `next` / `previous` | — | Within the queue. One at a time (1.2.0): while a `next`, a `previous`, a `play` or the backend's own advance is still opening its item, another `next`/`previous` is `no_playback` (until then the item being left still counted as playing, and a second move went on from it: an extra episode). A `next` from inside the item's end credits (an `Outro` segment starting in its second half) marks the item played, after its Stopped report (Jellyfin marks played only from 90 %, and credits often start earlier). |
| `seek` | `positionTicks: int` | Absolute. |
| `seek_relative` | `seconds: number` | Negative = back. |
| `set_audio` | `index: int` | Jellyfin stream index. |
| `set_subtitle` | `index: int` | `-1` = off. |
| `set_volume` | `volume: int` 0–100 | |
| `set_mute` | `muted: bool` | |
| `set_subtitle_size` | `percent: int` 50-200 | fluentfin-mpv: the subtitle text size in percent. Sets mpv's `sub-scale` to `percent / 100` now (text and ASS subtitles) and keeps it as the shim's own `subtitle_size` setting, so every later item starts with it and mpv's own controls use the same value. Always succeeds once connected, also with nothing playing. The UI sends its remembered value when it takes over the controls (§4 `set_controls`). Added in protocol 1 without a version bump. |
| `set_speed` | `speed: number` 0.5-2 | 1.2.0: the playback speed (mpv's `speed`; 1 is normal). Written to mpv now; mpv keeps it for every later item (it is not re-created between queue items) until the next `set_speed`, so the UI decides when it goes back to 1: FluentFin's controls keep it for the queue they play and send `1` when they take over a new playback (§4 `set_controls`). Not in `state`, and not held by the backend: an mpv the backend restarts starts at 1. Always succeeds once connected, also with nothing playing; `bad_args` outside 0.5-2 or not a number. Added in protocol 1 without a version bump: an older backend answers `unknown_cmd` and the speed stays 1. |
| `set_subtitle_delay` | `seconds: number` -30 to 30, `scale: number?` 0.9 to 1.1 (1.21) | 1.2.0: the subtitle delay in seconds (mpv's `sub-delay`; positive shows them later, negative earlier). Written to mpv now and kept by mpv for later items like `set_speed`: FluentFin's controls send `0` when they take over and when another item starts, so a delay is per item. Not in `state`. Always succeeds once connected; `bad_args` outside -30 to 30 or not a number. Added in protocol 1 without a version bump. **1.21:** `scale` (left out or null: 1) is what the file's times are multiplied by first, for a file made for another frame rate (mpv's `sub-speed`): a line the file has at `t` shows at `t * scale + seconds`, so it stays in step to the end with no further command. **1.21.1:** both are in the item's time; when the item plays as a stream that starts at `D` of it (`timelineOffsetSeconds`, §7), whose sidecar subtitles start there too, the backend adds `D * (scale - 1)` to mpv's `sub-delay`, now and again at every load, so a restart elsewhere keeps the timing. That sum may pass 30 seconds; `seconds` may not. Each `set_subtitle_delay` says both, so one without `scale` ends an earlier one's; until one has been sent, `sub-speed` is never written, and ending one puts back what it was before (an `mpv.conf`'s; 1.21.1). `bad_args` outside 0.9 to 1.1. |
| `set_fullscreen` | `fullscreen: bool` | Embedded and attached mode: tells the backend the UI's window state (for the OSC button); standalone mode: mpv goes fullscreen. |
| `set_controls` | `controls: "ui" \| "mpv"` (required), `subtitleInset: number = 0` (0 to 0.5) | Who draws the player controls. `"mpv"` (what a backend starts with): the shim's OSC, subtitles where mpv puts them. `"ui"`: the UI draws its own over the video, mpv's OSC is hidden and stays hidden (across items, and after mpv is restarted), and `subtitleInset` is the share of the video area's height the UI's bottom controls cover **now**: mpv's subtitles move up by that share of the window's height (`sub-pos`, from the value mpv had), and back with `0`. The UI sends it again whenever the controls or their height change. With `"mpv"`, `subtitleInset` is ignored. |
| `set_skip_options` | `onlineLookup: bool?`, `learnIntros: bool?`; 1.6 skip: `learnSkips: bool?`, `segmentActions: object?`, `ruleAction: string?` (each optional: left out or null = unchanged) | fluentfin-mpv: the Skip intro settings, held for every later item (a backend starts with `onlineLookup` false, `learnIntros` true). `onlineLookup`: when the server, the file's chapters gave no segment of a type, look the episode up online in the background (never delays playback; the answer is added to `segments` when it arrives). Sources: TheIntroDB and, for anime, AniSkip (MyAnimeList id, mapped through arm.haglund.dev when the server has none). What is sent: the show's public provider id, the season, the episode and the runtime, and a `Nixie/<version>` User-Agent (`Seaglass/<version>` before 1.2.0); never the server address, user, token, file path or a title. Only the episode being played is asked for, TheIntroDB answers are cached in memory for the session only, and a 429 pauses that service for its Retry-After. `learnIntros`: remember a forward seek of 30 to 150 s that starts in the first 10 minutes of an episode with no intro from any other source, per series and season, and offer it on later episodes of that season; 1.5.1: a season whose skips by hand of one part (the first of each episode, lengths within 15 s) are 10 s or more apart has an intro that moves, and is offered no learned spot (kept per server, user, show and season; from 1.6 with the season's learned intro in `skip-rules.json`, where 1.5.1's marks are migrated). Until 1.5 the learned ranges were in `learned-intros.json` in the backend's `--config-dir`, and the UI forgot them by deleting that file; from 1.6 they are in `skip-rules.json` (below) and forgotten with `forget_skip_rules`. Needs `connect` first (`not_connected`); `bad_args` for a non-bool. Added in protocol 1 without a version bump. **1.6 skip** (added in protocol 1 without a version bump; an older backend ignores the fields, §2): `learnSkips: bool?` is `learnIntros` renamed (Settings' "Learn skips from my seeks"; it wins when both are sent) and also turns on the suggestions (`skip_suggestion`, §5); the learned ranges and the skip rules now live in `skip-rules.json` (below), and `learned-intros.json` is migrated into it once, at the first `connect` that has an account, and renamed `learned-intros.json.migrated` (1.6.1: once for good, recorded in `skip-rules.json`; a `learned-intros.json` found after that, from a failed rename or a 1.5.1 run after a downgrade, is left alone, so intros forgotten since stay forgotten). `segmentActions: {type: "off"\|"ask"\|"always"}?` sets what the backend does with some of the segment types `Intro`, `Outro`, `Commercial`, `Preview`, `Recap` (others unchanged; a backend starts with `Commercial`, `Preview` and `Recap` off); held in memory for every later item, never written over the user's own settings. `ruleAction: "ask"\|"always"?`: what a skip rule with no action of its own does (a backend starts with `"ask"`, a Skip button). `bad_args` for an unknown type, action or a non-bool. |
| `set_auto_play` | `autoPlay: bool` | 1.2.0: whether the backend plays the next queue item by itself when an item ends (the shim's `auto_play` setting, true in a new config). Held for every later item, in memory (not written to `conf.json`); the `next` event's `autoPlay` follows it. The UI sends the user's choice (Jellyfin's "play the next episode automatically", `EnableNextEpisodeAutoPlay`) before every `play`, in either controls mode, and `false` while the user has cancelled the next item's countdown (FluentFin's controls), its own choice again when another item starts. With it off, an item's end is the end of playback (state `idle`). Needs `connect` first (a `--dev` backend takes it before one too), else `not_connected`; `bad_args` for a non-bool. Added in protocol 1 without a version bump: an older backend answers `unknown_cmd` and keeps its own setting. |
| `skip_segment` | — | fluentfin-mpv: skips the segment the backend offers now (`segments.current`, §5): seeks to that segment's end (not another one the position may also be in). Result `{"skipped": bool}`: `false`, and nothing done, when none is on offer or the backend's last sample of the position (about every 0.5 s) is outside it; `true` is the seek accepted, and it is left out if the position has left the segment by the time it would run. The backend's S key and its bar's Skip button do the same. Added in protocol 1 without a version bump. |
| `skip_rules` | `serverId: string?`, `userId: string?` (both or neither) | **1.6 skip.** The skip rules of the account connected (or, before `connect`, of `serverId` and `userId`: the ids Jellyfin shows any client, no secret, so Settings can list them without a playback). Result `{"shows": [{"seriesId", "name"?, "rules": [{"id", "anchor", "startS", "endS", "action", "origin", "created"}], "learnedIntros": [{"id", "season", "startS", "endS", "moves"}], "refused": bool}]}`, sorted by name. A rule's `anchor` is `"start"` (`startS` and `endS` are seconds from the episode's start) or `"end"` (seconds before the episode's end, `startS > endS >= 0`); `action` is `"ask"`, `"always"` or null (follows `set_skip_options.ruleAction`); `origin` is `"marked"` (the viewer marked it) or `"learned"` (a yes to a `skip_suggestion`); `created` is Unix seconds. `learnedIntros` are the one-seek intros per season (`set_skip_options.learnIntros`); `moves`: skips in that season were 10 s or more apart, so its spot is no longer offered (1.6.1: a season keeps its skips and this mark when its spot is taken back by the player's undo or a seek back into it, so such a season is listed too, with `startS` and `endS` of its last kept skip, or 0; `forget_skip_rules` with its id clears the mark). `refused`: the viewer answered "Never for this show". The rules live on this PC in `skip-rules.json` in the backend's `--config-dir`, keyed per server, user and show; the backend is its only writer (the UI asks it). **One exception, 1.23, read-only:** Settings' Find a setting reads the names of this account's shows from that file itself (`SkipRulesFile`: keys `"<server id>:<user id>:<series id>"`, the ids without dashes and in lower case; per show `name`, and whether it has `rules`, `intros`, a season marked `moves`, or `refused`), so that a word typed into the find starts no backend; the list itself still comes from this command when the person opens it. The UI opens the file shared for reading, writing and deleting, only for as long as reading its bytes takes, never writes or renames it, and takes a missing, held, oversized or unreadable file as no shows, with no message. A save that falls in that moment: Windows refuses `os.replace` while another handle is open, whatever it shares, so the backend writes the file in place (`durable.replace_file`'s path for a file another program holds, with its warning in the backend's log), which the UI's share allows. A change to the file's shape must keep those four fields or change `SkipRulesFile` and its tests with it. Without `connect` and without both ids: `not_connected`. Added in protocol 1 without a version bump. |
| `add_skip_rule` | `anchor: "start"\|"end"`, `startS: number`, `endS: number`, `action: "ask"\|"always"?`, `seriesId: string?`, `seriesName: string?` | **1.6 skip.** A part to skip in every episode of a show (the player's "Skip a part every episode"): `seriesId` (Jellyfin id) or, left out, the show playing (`no_playback` when no episode of a show plays). Times as in `skip_rules`, 0 to 4 h, at most 600 s long, `startS` before `endS` for `"start"` and farther from the end than `endS` for `"end"`; else `bad_args`. A rule within 2 s of one already there (same anchor) replaces it. Applies to the episode playing at once (a new `segments` follows). Result `{"ruleId"}`. Needs `connect` (`not_connected`). Added in protocol 1 without a version bump. |
| `forget_skip_rules` | `seriesId: string?`, `ruleId: string?`, and `serverId`/`userId` as `skip_rules` | **1.6 skip.** Forgets one rule or learned intro (`ruleId`, from `skip_rules`), one show's rules, learned intros, candidates and refusal (`seriesId`), or with neither all of the account's. Result `{"forgotten": <shows changed>}`; the episode playing loses a forgotten rule's segment at once. Connection as `skip_rules`. Added in protocol 1 without a version bump. |
| `answer_skip_suggestion` | `id: string` (the `skip_suggestion`'s), `answer: "yes"\|"not_now"\|"never"`, `action: "ask"\|"always"?` | **1.6 skip.** The viewer's answer to a `skip_suggestion` (§5): `yes` makes it a rule (`origin` `"learned"`, the two skips' average span; it applies to the episode playing at once), result `{"ruleId"}`; `not_now` drops it (the same skip in two more episodes asks again), `never` stops all suggestions for that show (until it is forgotten); result `{}` for both. `bad_args` for an id the backend does not know (any more): each is answered once. Needs `connect` (`not_connected`). Added in protocol 1 without a version bump. |
<!-- 1.10 silo -->
| `set_markers` | `itemId: string` (required), `mediaSourceId: string` (required: the version, `state.mediaSourceId`), `markers: [Marker]` (required, 0 to 8); Marker = `{"type": "Intro"\|"Outro"\|"Recap"\|"Preview", "startTicks": int, "endTicks": int, "by": "manual"\|"found"?}` | **1.10 silo (B3).** Silo's own markers of one version of an item, for a server that is Silo: the UI reads them through its kept native Silo session (`GET /api/v2/markers/files/{file id}` of the version playing, the file id from its `MediaSources[].Path`, `/silo/{file id}.{container}`), so the backend never talks to Silo's own API and holds no Silo token. `type`: Silo's intro is `Intro`, its credits `Outro`, its recap `Recap` and its preview `Preview`; `by`: `"manual"` when Silo's marker was set by hand, `"found"` when Silo's detection or a marker provider found it (left out: `"found"`). **Silo's whole say for that version:** the UI sends one for every version it reads, an empty list included; held in memory per account, item and version (they apply only to that version, while that account is connected), the newest 64. A set takes the place of the one before: a Silo segment of a type it no longer has goes, and what that segment had taken the place of comes back (an empty list: the version's segments are as they were without Silo). They take effect for that version: at once while it plays or opens (a new `segments` follows; a start that read its segments before they came gets them once it is done), else when it next starts. Ids compare without case or dashes. **Precedence per type:** `"silo"` before `"server"`, `"chapters"`, `"online"` and `"learned"` (those are not listed for a type Silo gives), and before a skip rule the viewer said yes to (`origin` `"learned"`): one that covers at least half of a Silo intro or credits is not listed for that item (Silo comes first where it has a marker; Nixie's learned skips fill what it has not), and when that rule skips by itself (`"always"`) Silo's segment does too (its `action` is `"always"` while the rule is there). A rule the viewer marked (`origin` `"marked"`) takes a Silo intro's or credits' place as it takes any other's (§5). Types set to off are not listed. A marker that arrives once the position is more than a second past its start is listed but not skipped by itself for that viewing (`"always"` makes no jump the viewer did not see coming); a later seek back before it does not re-arm it; while the item opens nothing of it has passed. Never delays playback: a `play` never waits for it. Result `{}`. Needs `connect` (`not_connected`), then `bad_args`: `itemId` not a Jellyfin id, `mediaSourceId` missing, empty or over 128 characters, `markers` not a list, more than 8, an unknown `type` or `by`, two of one type, ticks not integers from 0 to 2^63-1, or `endTicks` not after `startTicks`. Added in protocol 1 without a version bump: an older backend answers `unknown_cmd`, and the UI sends no more of them to it. |
<!-- end 1.10 silo -->
<!-- 1.6 player -->
| `set_quality` | `bitrate: int?` (bits per second, 100000 to 1000000000; null or left out = no cap), `original: bool = false` | 1.6: the quality of the item playing, for the rest of that item (not a setting: the next item starts with its default, `set_quality_defaults`). **Auto** (`bitrate` null, `original` false): what the backend does without a choice, the shim's own settings (today's behaviour). **Original** (`original` true): no cap at all, so the server sends the file as it is wherever this player can open it. **A cap** (`bitrate`): the profile's maximum bitrate, compared by the server with the file as jellyfin-web's quality menu does: a file under the cap still plays directly, one over it is converted down (Transcode). `original` true with a bitrate is `bad_args`. Answered at once; on the play worker the item then restarts at its position **as the same viewing**, exactly as a track change that needs a new stream (§5 `reported`: no second Playing, progress under the new `playSessionId`); a choice that is already in effect does nothing. Refused, with an `error` event `not_allowed` (non-fatal; message: `This server doesn't allow a lower quality for your account. Playing at the original quality.`) and the item playing on untouched: a cap under the file's bitrate for an account whose policy says it may not have video converted (`EnableVideoPlaybackTranscoding` false, read from `connect`'s `Users/Me` answer, no request of its own; an unknown policy does not refuse); and, after the restart, a cap the server ignored (the file still sent as it is although it is over the cap), whose choice then reads Original. A change that finds no stream is the §5 rule for a track or quality change that cannot be applied (`error` naming "the quality", the item plays on). Needs `connect` first (on a `--dev` backend, a `connect` with only its window will do) (`not_connected`, before the args are checked), then `bad_args`, then `no_playback` when nothing is playing. The choice in effect is in the `stream` event (§5). Added in protocol 1 without a version bump: an older backend answers `unknown_cmd`. |
| `set_quality_defaults` | `home: Quality?`, `away: Quality?` (each optional: left out or null = unchanged); Quality = `{"bitrate": int?, "original": bool}` as `set_quality`'s args | 1.6: the default quality at home and away, held in memory for every later item (a backend starts with Auto for both). Each item's **first** start takes the one for where its server is, by the shim's local-or-remote rule (the address it reaches the server at, `utils.is_local_domain`); a restart, a retry of the same item and the item playing now keep theirs. Auto is the shim's own settings, as without the command; the backend never changes a default by itself. The UI sends its Settings before every `play`. Needs `connect` first (a `--dev` backend takes it before one too), else `not_connected`; `bad_args` for anything else in either. Added in protocol 1 without a version bump. |
| `set_memory_budget` | `mb: int?` (128 to 65536 MB; null = no limit; the key is required), `cacheMb: int?` (32 to 1024, the forward cache ceiling; null or left out = 150) | Nixie 1.17 (memory limiter): the memory the user lets Nixie use (Settings' "Memory limit") and the video buffer (Settings' "Video buffer"), held for every later item (a backend starts unconfigured and leaves mpv's own sizes alone until the first `set_memory_budget`). When an item starts, mpv's demuxer cache is capped: forward `demuxer-max-bytes` is `cacheMb` (150 MB by default, measured: mpv.exe is about 265 MB plus its cache on 4K), or a quarter of `mb` when that is lower, but at least 12 seconds of the file's own bitrate (so a high-bitrate video on a slow link keeps its cushion) and at least 32 MiB (64 MiB when the file has no bitrate, e.g. live TV, whatever `mb` is). `cacheMb` is the hard cap and wins: above `cacheMb` / 12 s of bitrate (about 105 Mbps at 150 MB, about 52 Mbps at 75 MB) the cache holds fewer than 12 seconds. Back `demuxer-max-back-bytes` is a tenth of the forward cache, at least 15 MB and at least 10 seconds of the file's own bitrate (a 10-second skip-back stays in the cache; measured on 4K at 55 Mbps, 15 MB re-read 159 MB from the source after a 10 s skip-back and 69 MB re-read none, for 51 MB more memory), but never over half of `cacheMb` (mpv's own default is 150 MiB ahead and 50 MiB back). With `network_buffer` set to anything but `default` (the user's own choice, Large or Huge) nothing is written and nothing is restored: the preset's own sizes stand. Each write is read back; one mpv did not take is logged as a warning. Not a hard memory limit: the UI's own tidying (`MemoryTrimmer`) does the rest. Needs no `connect`; `bad_args` for anything else. The UI sends it before every `play`. Added in protocol 1 without a version bump: an older backend answers `unknown_cmd` (and an older one ignores `cacheMb`). |
| `get_stats` | — | 1.6: the Playback stats, read from mpv **when asked and only then** (the UI asks about once a second while its panel is open, never while it is closed): result `{"itemId", "playMethod", "transcodeReasons": [string], "container", "streamFormat", "videoCodec", "videoProfile", "streamVideoCodec", "sourceWidth", "sourceHeight", "width", "height", "frameRate", "hdr", "hardwareDecoding", "droppedFrames", "delayedFrames", "audioCodec", "audioChannels", "audioSampleRate", "audioTrack", "subtitleFormat", "subtitlesOff": bool, "streamBitrate", "measuredBitrate", "bufferSeconds", "bufferBytes", "networkSpeed", "isLocal": bool, "mpvVersion"}`, every field but the two bools nullable. From the server's negotiation: the play method and its reasons, the file's container, the video stream's codec, profile and size (`source…`) and its range type (`hdr`: the server's `VideoRangeType`, e.g. `SDR`, `HDR10`, `DOVI`), the audio track's title, the subtitle's codec, and `streamBitrate` (what the server sends: a transcode's target, else the file's own; bits per second). From mpv: `streamFormat` (`file-format`), `streamVideoCodec` (`video-format`: what mpv decodes, a transcode's own codec), `width`/`height` (the decoded picture), `frameRate`, `hardwareDecoding` (the decoder in use, null for software), `droppedFrames` (output and decoder drops), `delayedFrames`, the audio's codec, channels and sample rate as decoded, `measuredBitrate` (video plus audio, bits per second), `bufferSeconds` and `bufferBytes` (the demuxer's cache ahead), `networkSpeed` (bytes per second) and `mpvVersion`. No ids but the item's, no URL, path or header. Takes no lock (a quality restart may hold the player's). **It never delays another command:** it is read beside the command queue, one read at a time (a `get_stats` sent while one is still being read is answered at once with `mpv_failed`), and answered within 1.5 s: with what mpv has answered by then, or `mpv_failed` when mpv has not answered (no property is asked after that; a property read already sent to an mpv that does not answer can hold the next `get_stats` back, answered `mpv_failed` at once, until it returns). A `stop`, `play` or `connect` ends a read in progress: its `get_stats` is answered `no_playback` at once and mpv is asked nothing more for it; the shutdown answers it `internal` before its own answer. Needs `connect` (on a `--dev` backend, a `connect` with only its window will do) (`not_connected`), then `no_playback` when nothing is playing (a `play_file` playback included). Added in protocol 1 without a version bump: an older backend answers `unknown_cmd`, and the UI shows that the stats are not available. |
<!-- end 1.6 player -->
<!-- 1.11 silo -->
| `server_result` | `callId: int`, `ok: bool`, `result: object\|array\|null` (with `ok: true`) or `error: {"code", "message"?, "status"?, "retryAfterMs"?, "words"?, "retryable"?}` (with `ok: false`) | **1.11 silo.** The UI's answer to a `server_call` (§5, §7). Read beside the command queue like `ping` and `get_state`, never behind another command, and never `not_connected`. Result `{"accepted": bool}`. Added in protocol 1 without a version bump: only a backend whose `hello` lists `"silo"` in `serverKinds` sends `server_call`. |
| `refresh_stream` | `playSessionId: string` (required) | **1.11.1 silo.** The stream link of the Silo play session `playSessionId` runs out soon: the backend restarts the item playing on it where the viewer is, on a new plan (§7, "A stream link that runs out"). Result `{"restarted": bool}`: `false`, and nothing done, when no Silo item plays on that session. Added in protocol 1 without a version bump. |
<!-- end 1.11 silo -->
<!-- 1.12.3 play -->
| `forget_subtitle_choices` | `serverId: string?`, `userId: string?` (both or neither, as `skip_rules`) | **1.12.3.** The Subtitles mode or the preferred subtitle language was changed in Settings: the kept subtitles choices of the account connected (or, before `connect`, of `serverId` and `userId`) go, the profile-wide one and every show's ("Kept track choices" below); each show's kept audio stays. Result `{"forgotten": bool}` (whether any was kept). Without `connect` and without both ids: `not_connected`; a `userId` that is not a Jellyfin id: `bad_args`. Added in protocol 1 without a version bump: an older backend answers `unknown_cmd`. |
<!-- end 1.12.3 play -->
| `get_state` | — | result = the `state` snapshot (§5). |
| `shutdown` | — | result `{}`, then the process exits 0 (1 when the 8 s deadline in §3 ran out). |
| `play_file` | `url: string`, `title: string?` | **Dev only**: exists only when the bridge was started with `--dev`, otherwise `unknown_cmd`. Plays a local file or an mpv URL such as `av://lavfi:testsrc=size=1280x720:rate=30` in the same mpv/window with no server and no reporting, and still emits `state`/`position`/`ended`. Works before `connect` (but after the window is known — with `--dev`, `connect` may be sent with only `protocol` and `window`). Used to verify embedding without a Jellyfin server. |

Command details:
- `pause`, `unpause`, `toggle_pause`, `seek`, `seek_relative` → `no_playback` when nothing is
  playing or opening; `next`, `previous`, `set_audio`, `set_subtitle`, `skip_segment` →
  `no_playback` when nothing is playing. <!-- 1.6 player --> So are `set_quality` and `get_stats` (1.6). <!-- end 1.6 player --> `stop`, volume, mute, fullscreen, `set_subtitle_size`, `set_speed`, `set_subtitle_delay` and `set_controls` always succeed once
  connected (`set_controls` also on a `--dev` backend connected with only its window). With nothing
  playing, `set_volume` sets the volume the next item starts at, and `set_controls` holds for every
  item after it.
- `play` stream indices are a deliberate pick of both when **both** `audioStreamIndex` and
  `subtitleStreamIndex` are given (the UI sends both when the user picked the audio). With
  `subtitleStreamIndex` alone (1.25.3: the user changed only the subtitles) those subtitles
  play, and the audio is what a start nobody picked it for has: the title's or show's kept
  track, else the defaults; what is kept stays. `audioStreamIndex` alone is treated like a
  remote Play's (the subtitles are the defaults' or the kept ones), so a missing subtitle
  index never silently means "subtitles off".
- `connect.result.mpv` is mpv's `mpv-version` string verbatim. `Remux` is reported as
  `DirectStream`.
<!-- 1.12.3 play -->
- **Kept track choices (1.12.3).** The backend keeps the viewer's own track picks across
  restarts, per account (server and user), in `track-choices.json` in its `--config-dir`
  (Nixie's own data; the backend its only writer). A pick is a `set_audio` or `set_subtitle`
  that took (the UI's menu and its C, V and B keys), or the shim's own menu or the fallback
  bar's track buttons with `set_controls` `"mpv"` (all `set_streams`); what a start chose by
  itself is never kept. Not kept: with `"mpv"`, uosc's track menu and mpv's own keys (`J`,
  `v`, `#`) change mpv's track without the shim knowing (its `state` does not follow them
  either); with `"ui"` mpv's window gets no keys. Two memories: **the subtitles, profile-wide** (turned off, or turned
  on with the language, forced and hearing-impaired flags of that track) and, for an episode,
  **its show's audio and subtitles** (each track by language, display title, position and
  codec, matched against the next episode's streams as the shim's remembered tracks are; used
  only while the shim's `remember_audio_track` / `remember_subtitle_track` are on). The
  first item of a `play` (not its later items, a restart or a retry, which keep what they had)
  starts with its show's kept audio and subtitles, else with the profile-wide subtitles: off
  when they were off, on in that language when the item has a subtitle in it (the one whose
  flags match best, the source's default first among equals), otherwise as before (the
  server's default from the Subtitles mode). "Off" still starts a forced track, which carries
  only the lines in another language than the audio's: the source's forced default (the
  server's default subtitle, or one flagged default, that is forced), else a forced one in the
  language of the audio that plays; unless the track turned off was itself a forced one, which
  keeps the forced ones off too, or the `play`'s `subtitleMode` is `None` (the server starts no
  subtitle at all then, forced included). An explicit pick (`play` with both indices) wins
  over both. A kept subtitles choice holds only under the Subtitles mode it was made under: one
  made under another `subtitleMode` than the `play`'s is dropped (both known), and
  `forget_subtitle_choices` drops them all when Settings changes the mode or the preferred
  subtitle language. Mute, speed, the
  delays, the zoom and the stats panel are not kept. On Silo the same, through the same
  PlaybackInfo indices (§7).
  <!-- 1.25.3 -->
  **A commentary plays only for the title it was picked for (1.25.3).** A start nobody picked the
  audio of (no explicit pick, nothing kept) does not begin with a commentary or an audio description:
  when the server's default audio, or the one a language rule chose, is one, the backend names the
  normal audio of its language, else the first normal audio; otherwise it names nothing, as before. On
  Silo the UI does this for its starts (§7). A commentary a person picks (a `set_audio`, the shim's own
  menu, or an explicit `play`) is kept **for that item alone**, film or episode, by its id in the same
  file: every start of that item plays it again, also as a later item of a queue and after a restart
  of the app, while `remember_audio_track` is on, until a normal audio is picked there. It is not the
  show's kept audio, the next item does not get it (that goes on with the audio before it), and it is
  never sent as `set_audio_pref`. A show's audio kept before 1.25.3, or by Silo's own app, that is a
  commentary counts for its language only.
  A track is a commentary by its name (`Title`), unless the file's other facts speak against the name,
  for files with swapped names: it has surround sound and more channels than every other track of its
  language, and no other of them is the default instead; or it alone is the default and comes first,
  beside tracks with no name and as many channels. Then it is the normal audio, and a nameless track
  beside it is taken for the commentary. The one rule is in `audio_names.py`, the UI's `AudioNames.cs`
  and Nixie for Android TV, with the same cases in each one's tests.
  <!-- end 1.25.3 -->
  <!-- 1.13 silo2 -->
  **On Silo, a show's audio follows the profile (1.13).** With `connect.server.kind` `"silo"`, a show's
  kept audio is also kept on Silo, per show and per profile, so it follows the profile to its other
  devices (Silo's `audio-prefs`; §7's `get_audio_pref` and `set_audio_pref`). Per show only: the
  subtitles, and any library-wide language, stay on this PC.
  - **Reading it.** The first item of a `play` that is an episode, while `remember_audio_track` is on,
    asks `get_audio_pref` for its show before the kept choices are applied, and waits for what is left
    of 3 s since the `play` arrived, at least 0.25 s (1.14; before, 3 s from the ask). Nothing is asked
    when the item's media source lists one audio stream or none (nothing to choose); a source that
    lists no streams at all is asked for. The UI begins reading the show's audio as it sends the
    `play` (an episode, a season or a show, without both track indices) and answers the ask from that
    read, or from what it kept, so the start mostly waits for none of it (1.14). Its
    answer is matched as a kept audio is: the `trackSignature`'s language (else `audioLanguage`), its
    title and codec, and `audioTrackIndex` as the position among the item's audio streams. A language
    matches in any of its forms: "ja", "jpn" and "ja-JP" are one, "pt-BR" and "por" are one (Silo keeps
    the two-letter form; a stream's tag is mostly three letters). The newer of Silo's (`updatedAt`) and
    this PC's keep is tried first; equal, this PC's. One that matches none of the item's audio streams
    gives way to the other. No answer, a failure or a timeout: this PC's keep alone, as before.
    Nothing is asked on a restart, a retry or a later item.
  - **Writing it.** An audio pick kept for a show (above) is then sent as `set_audio_pref` once, off the
    command's thread, after this PC's keep, through one sender: one write at a time, and a show's pick
    made while one is in flight replaces any not sent yet, so the last pick lands last. A failure is
    logged (op and code) and not retried; this PC's keep stays the fallback.
    **`audioLanguage` is always a language Silo takes (1.14):** the stream's tag when it is a language
    code (ISO 639 or BCP 47: two or three letters, then subtags after `-` or `_`, as `eng`, `pt-BR`), a
    language's English name as its two-letter code (`English` is `en`), else `""` (a list such as
    `eng,jpn`, a word nothing maps, `und`). The tag itself stays in `trackSignature.language`, as sent.
    The UI sends `""` for any `audioLanguage` that isn't such a code (Silo answers 422 to one).
  <!-- end 1.13 silo2 -->
<!-- end 1.12.3 play -->

`connect` args:

```jsonc
{
  "protocol": 1,
  "server": {"url": "https://jf.example:8920", "id": "<ServerId>", "name": "Home"},
  "user":   {"id": "<UserId, N format>", "name": "alice"},
  "accessToken": "<token>",
  "device": {"id": "<DeviceId FluentFin uses>", "name": "<device name>"},
  "client": {"name": "FluentFin", "version": "1.0.0"},
  "window": {"mode": "embedded", "hwnd": 1311242},  // or {"mode": "attached", "ipc": "fluentfin-mpv-4242-0011223344556677"}, or {"mode": "standalone"}
  "prewarm": true                                    // optional, default false
}
```

<!-- 1.11 silo -->
- `server.kind` (1.11) is `"jellyfin"` or `"silo"`. Absent or null means `"jellyfin"`, which is everything before
  1.11; anything else is `bad_args`. The UI sends `accessToken` only when the kind is absent or exactly `"jellyfin"`.
  With `"silo"`, every server request is a `server_call` (§7).
<!-- end 1.11 silo -->
- `server.name` and `user.name` are optional. `window.hwnd` is the HWND as an **unsigned
  32-bit integer** (0 < hwnd ≤ 4294967295), never negative; the backend rejects anything
  else with `bad_args` (a negative or truncated value makes mpv open its own window).
  `window.ipc` (attached mode) is the name of a Windows named pipe without `\\.\pipe\`: 1 to 100
  characters from `A-Z a-z 0-9 . _ -`, the first a letter or a digit; anything else is `bad_args`.
- v1 has **no enqueue**: remote PlayNext/PlayLast are not supported with the mpv player
  (the UI tells the user); remote PlayNow becomes a `play`.
- The backend reuses **FluentFin's identity** (token, device id/name, client name), so the
  server sees one session — FluentFin's — playing. It talks to the server over **REST
  only and does not open the server websocket**: FluentFin owns the session websocket and
  forwards remote-control commands (Playstate, seek, volume) to the backend as bridge
  commands. Remote **Play** commands (casting to FluentFin) become a bridge `play`.
- `embedded`: mpv renders into `hwnd` (`wid`), a child window FluentFin owns and positions
  over the player page. mpv never resizes, moves, retitles or fullscreens that window;
  the shim's fullscreen key/double-click becomes a `fullscreen_request` event and the UI
  does it. `standalone`: mpv has its own top-level window, as the shim does today.
- `attached` (fluentfin-mpv player controls, added in protocol 1 without a version bump): mpv already
  runs **in the UI's process** (libmpv in composition mode: no window, the UI shows its video in its
  own XAML and draws its controls over it) and answers mpv's JSON IPC on the pipe `ipc`. The backend
  attaches to it as an IPC client (the shim's external backend with `mpv_ext_start=False`) and never
  starts, quits, resizes, retitles or fullscreens it, nor ends it on `shutdown` (it only closes its
  pipe). No construction option reaches that mpv: the UI creates it with what the backend would
  have given (`vo=gpu-next`, `gpu-context=d3d11`, `d3d11-output-mode=composition`, `idle`,
  `force-window`, `osc=no`, no input bindings, `input-ipc-server`, the backend's config dir for
  `mpv.conf`); everything the shim sets at runtime (title, hwdec per file, tracks, OSC scripts) it
  still sets. Full screen is the UI's, as embedded. The UI's mpv listens before `connect` and lives as
  long as the backend process: when that process ends for any reason (its `shutdown`, stdin EOF, a
  crash, a kill) the UI ends that mpv too, off its UI thread, so nothing plays on after the backend that
  played and reported it (on a `shutdown` whose final report ran out of time the backend only closed
  its pipe; the UI's end of the mpv is what stops it). The next `connect` gets a new mpv on a new pipe.
  An mpv that ended by itself is replaced on a new pipe as well, so the next `connect` has a different
  `window` and the UI restarts the backend (`window_locked`). A pipe that does not answer fails the
  first `connect` with `mpv_failed`. The UI sends `set_controls` `"ui"` for its controls.
- `prewarm` (true or false; absent or null = false; anything else is `bad_args`): the UI connects **ahead of
  playback** (after sign-in, so the first `play` skips the backend start and `connect`). With
  an `embedded` window, mpv is started **without its video output**: no window of mpv's
  exists inside `hwnd` (no input queues attached across the processes, no GPU surface) until
  the first `play` or `play_file` is accepted, which has mpv build it alongside that start
  (a start that then never reaches mpv leaves an idle, black one); from then on the surface
  stays for the process, exactly as without `prewarm`. Everything else
  is the ordinary `connect`: the same result, the same `Users/Me` check (the only request a
  pre-warmed backend makes while idle: it reports nothing), the window fixed for the
  process. Only the `connect` that starts mpv (the first one with a `window`) reads it; later
  ones, `standalone` and `attached` ignore it (an attached mpv is the UI's, and lives only as long as
  the backend it was offered to: whether one exists before the first play is the UI's choice.
  FluentFin then only starts the backend ahead, and sends `connect` at the first play, which
  makes a new mpv for that backend). A UI that never sends it
  gets today's behaviour, and a backend that does not know it ignores it (unknown fields, §2):
  the surface then exists from `connect` on.
- The backend must not bind any network port, start the tray, the in-player library
  browser, update checks, Discord presence, gamepad-to-browser navigation, or the
  single-instance listener of a standalone install.

## 5. Events

| event | data |
|---|---|
| `hello` | §3 |
| `state` | full snapshot, sent on any change of state, item, tracks chosen, volume, mute, fullscreen, queue position |
| `position` | `{"positionTicks", "durationTicks"}` ~every 500 ms while playing, only when changed |
| `item` | `{"itemId", "name", "type", "seriesName"?, "seasonNumber"?, "episodeNumber"?, "runTimeTicks"?}` when a queue item starts |
| `tracks` | `{"audio": [Track], "subtitle": [Track]}` when an item opens; Track = `{"index", "language"?, "title"?, "streamTitle"?, "codec"?, "channels"?, "isDefault", "isForced"?, "isHearingImpaired"?, "isExternal"}`. `title` is the server's `DisplayTitle` (or the stream's own title when there is none); `streamTitle` is only the stream's own title tag, absent when it has none ("SDH", "Commentary", "Signs & Songs"); `isHearingImpaired` is sent when the server says (Jellyfin 10.9+). `streamTitle` and `isHearingImpaired` were added in protocol 1 without a version bump: a UI that does not know them builds its labels from `title`. |
| `segments` | fluentfin-mpv: `{"itemId", "segments": [Segment], "current": int?}`; Segment = `{"type", "startTicks", "endTicks", "action", "source"}`. `source` is where it came from, by precedence per type: `"server"` (media segments), `"chapters"` (the file's chapters named Intro, Opening, OP, Recap, Previously, Credits, Ending, ED, End Credits and the like), `"online"` (`set_skip_options`) or `"learned"` (a range the viewer skipped by hand earlier in the season); the UI may say so quietly, as a tooltip. **1.10 silo (B3):** and first of all `"silo"`, Silo's own marker (`set_markers`, §4), which also carries `by` (`"manual"`/`"found"`). **1.6 skip:** chapters named Commercial, Ad break, Advertisement, Promo or Sponsor (whole words, any case) are `Commercial` segments with `source` `"chapters"`, each at most 5 minutes, any number per item. And `"rule"`: a show's skip rule (`skip_rules`, §4), which also carries `ruleId`, `origin` (`"marked"`/`"learned"`) and `anchor`; its `action` is the rule's own (or `set_skip_options.ruleAction`), whatever its type is set to, so it is listed with every type off. Its `type` is `Commercial` (the UI's "Skip extra"), or `Intro`/`Outro` when it covers at least half of an intro or credits segment from another source, which it then replaces (never two offers for one part; a learned range under a rule is dropped and the rule stays `Commercial`). An `"ask"` start rule is offered from 5 s before its start (a bumper is not the same length twice), an `"always"` one skips exactly its span. A rule's edge (the end of a start rule, the start of an end rule) may move once while the item plays (a new `segments`): it snaps to the nearest black frame or silence within 3 s (1.5 s once corrected), found in what mpv has already cached (`dump-cache` of those few seconds, analysed by a windowless, silent mpv, deleted at once; 1.6.1: that mpv is the libmpv the release ships, in a process of the backend's own, so no `mpv.exe` is needed; kept under the backend's own folder in the system's temp folder, whose leftovers (a crash) it removes as it next starts, and whose analysers it ends on a stop and at its exit; nothing more is read from the server); a seek of the viewer's within 15 s after the backend skipped a start rule's part moves that rule's end to where it lands. Items with no rule get exactly the segments they got before. `type` is Jellyfin's `MediaSegmentType` (`Intro`, `Outro`, `Commercial`, `Preview`, `Recap`); `action` is what the backend's settings do with it: `"ask"` (offer a skip) or `"always"` (the backend skips it by itself, in either controls mode). Types set to off are neither fetched nor listed. `current` is the index in `segments` of the one on offer now: an `ask` segment the position is in (start inclusive, end exclusive; 1.6 skip: not its last 0.1 s, as mpv's exact seek to a segment's end can land a frame short of it), else null; with `set_controls` `"mpv"` the backend's bar offers it too (a Skip button, a prompt, the S key), with `"ui"` only the UI does. Sent after `tracks` for every Jellyfin item that starts (an empty list included), and whenever the list or `current` changes; `current` follows the position at the backend's sampling (about every 0.5 s). Never for `play_file`. Added in protocol 1 without a version bump |
<!-- 1.6 player -->
| `stream` | 1.6: how the item is served and the quality chosen for it: `{"itemId", "playSessionId", "playMethod", "transcodeReasons": [string], "bitrate", "sourceBitrate", "sourceWidth", "sourceHeight", "quality": {"bitrate": int?, "original": bool}, "isLocal": bool}`. `playMethod` as in `state`; `transcodeReasons` the server's own words (`TranscodeReasons`, e.g. `ContainerBitrateExceedsLimit`), empty when it plays directly; `bitrate` what the server sends in bits per second (a transcode's target, else the file's own, null when unknown); `sourceBitrate`, `sourceWidth` and `sourceHeight` the file's (its first video stream), null when unknown; `quality` the choice in effect for this item (`set_quality`: Auto is `{"bitrate": null, "original": false}`); `isLocal` whether its server is at home (the rule `set_quality_defaults` uses). Sent after `segments` and `next` for every Jellyfin item that starts, and whenever it changes once no start or restart is negotiating (a quality or track change that took, a refused cap reading Original). Never for `play_file`. Added in protocol 1 without a version bump. |
<!-- end 1.6 player -->
| `next` | fluentfin-mpv: `{"itemId", "nextItemId"?, "previousItemId"?, "autoPlay": bool}` after `segments` for every Jellyfin item that starts, and whenever one of them changes: `state.queue`'s neighbours, which `next` and `previous` play (absent at an end of the queue). 1.2.0: an episode at the queue's start (one started from Next Up or Continue Watching) gets the series' earlier episodes put into the queue as it starts, in the background, so a later `next` (and `state.queue`) names a `previousItemId`; `previous` also still fills the queue itself when pressed before that, and `autoPlay`, whether the backend plays `nextItemId` by itself when this item ends (its `auto_play` setting; false without a next item). Ids only: the UI resolves names and artwork itself. Never for `play_file`. Added in protocol 1 without a version bump. <!-- 1.13 start --> **1.13:** and `"queueFollows": true` while the rest of the item's queue is still coming (`play`'s `queueFollows`, §4), absent otherwise: Next and Previous may be offered, and a press waits for the rest (1.14: in the UI, §4 `play`). Such an item gets no earlier episodes put in by the backend; its `next` event is sent again when the rest is in. <!-- end 1.13 start --> |
| `ended` | `{"itemId", "reason": "eof" \| "stopped" \| "error" \| "replaced"}` per item; after the last item, state → `idle` |
| `reported` | `{"itemId", "playSessionId", "outcome": "sent" \| "failed" \| "none"}` once the backend is **done with its Stopped report** for that play session: `sent` = the server accepted it (a 2xx status, not merely "no exception"), `failed` = it errored, timed out or was abandoned (old client retired, shutdown deadline), `none` = the session never reached the server (no Playing was sent, e.g. it failed while opening), so there is nothing to stop. 1.12.2: a Silo session Silo ended while mpv was paused is `sent` at once, with no Stopped (§7, "A session Silo ended"). At most one per `playSessionId` for the life of the process (a server that reuses ids gets one in all). Written on the backend's next state tick after the attempt ends, after that tick's `state` events, or directly within about 1 s if no tick completes (an mpv that stops answering); so a `state` sampled earlier can still show the session after its `reported` (the UI keeps it closed, §6). Everything pending is written before the `shutdown` answer or the EOF exit, and a session whose Stopped is still pending then gets `failed`. A restart (a track or quality change that renegotiates the stream) goes on as the same viewing: the server gets progress reports under the new `playSessionId`, no second Playing, and no Stopped for the old session (1.5; upstream sent Playing again, two starts on the server for one viewing). A restart that leaves the item on a new `playSessionId` gets `failed` for the old session when the restart's start has finished (which can be up to the playback timeout after the new PlaybackInfo), whether the new session then opened, was cancelled or failed to load. A restart that never got a usable stream (its PlaybackInfo request failed, or it returned no playable source or URL) keeps the old session, which goes on reporting and gets its normal Stopped. While a restart negotiates, `state` keeps showing the old `playSessionId`; the new one appears only once mpv has started loading the new stream (so a UI tracking sessions never drops the old one for a restart that then fails). After a server switch the old server's outcome may arrive after the `connect` answer (`failed` within the 2 s grace if it hangs). It can name a session the UI never saw in a `state` (e.g. `none` for one that failed before any snapshot); a UI ignores ids it is not tracking. A UI closes the session on **any** outcome value, including ones it does not know. Not tied to `ended` or `idle`, which can come earlier (a deferred `stop`) or later. Never for `play_file`. Added in protocol 1 without a version bump: a UI that ignores it loses nothing but the §6 crash rule's precision. |
| `skip_suggestion` | **1.6 skip:** `{"id", "itemId", "seriesId", "seriesName"?, "anchor": "start"\|"end", "startTicks", "endTicks"}` once per candidate: the viewer made the same forward seek of 10 s to 5 min near the start (first 10 minutes) or the end (last 10 minutes) of two episodes of a show (starts within 10 s, lengths within 10 % or 5 s), with `set_skip_options.learnSkips` on and the show not refused; seeks one after another (each leaving within 3 s of where the last landed, within 4 s of it) are one skip, judged 4 s after the last, or at once when it lands within 4 s of the item's end (so an end skip is asked while its episode still plays). Not asked again while it waits for an answer, also through the next item (a question about the promos after an episode stays up as the next one starts; the UI shows a question about the item playing or the one just before it); one still unanswered after that may be asked again at the next matching skip. App-made jumps never count (`skip_segment`, a segment skipped by itself, a seek to a chapter's start). `startTicks`/`endTicks` are the span in the item playing. The UI asks "Skip this every episode?" and answers with `answer_skip_suggestion`. Candidates are dropped after 30 days or 10 other episodes of the show. Never for `play_file`. Added in protocol 1 without a version bump. |
<!-- 1.11 silo -->
| `server_call` | **1.11 silo:** `{"callId", "op", "args", "timeoutMs"}`: on a server connected as `"silo"`, a request the backend asks the UI to make for it, answered by one `server_result` (§7). Never on a Jellyfin server. |
<!-- end 1.11 silo -->
<!-- 1.12.3 play -->
| `reconnecting` | **1.12.3:** `{"itemId", "attempt", "of"}`: the item's stream went silent and the backend reopens it where it is (the UI shows a short "Reconnecting" note). The backend's stall watch (an mpv it attaches to or starts: the external backend) sees playback stopped waiting on the stream with no bytes coming in for 10 s -- mpv's `demuxer-cache-state.raw-input-rate` 0, or the same as at the watch's last look (about every 0.5 s) with the forward cache (`fw-bytes`) not growing, as libmpv's curl stream keeps its last rate in a silence; a rate that moves is a live link, never silent; and the cache under a second ahead -- in a stall, or in a seek that has not finished after 15 s, which also waits until 30 s after the seek (a seek on a transcode has the server start its encoder again); never while paused, nor with the sound moving. It restarts the item at its position keeping its tracks, as a track change that needs a new stream does: the same viewing (§5 `reported`), a new `playSessionId`. `attempt` counts the reopens in a row, `of` is how many it makes (3). A reopen whose item has not moved 20 s after its file loaded (or after it was asked, if it never loads; paused time not counted) is silent again. While a start is under way (a `play` waiting or opening, a restart negotiating) or the last reopen is still queued or running, the next one waits (asked again every 5 s, counting none), so a slow PlaybackInfo neither spends a reopen nor ends them. After the third, a silent stream is said once more as an `error` `stream_lost`, not fatal, in plain words (`The stream of "…" stopped, and opening it again 3 times didn't bring it back. Check this PC's connection, then play it again.`), and nothing more is reopened; the item is left as it is. The count starts again after 60 s of playing since the last reopen (short rebuffers between them included), another item (a next, a previous or an auto-advance as well), or a `play`. A reopen that gets no stream is the rule for a track or quality change that cannot be applied (`error` naming the item: `"…" could not be opened again after its stream stopped: <cause>. Check this PC's connection, then play it again.`). Never for `play_file`. Added in protocol 1 without a version bump: a UI that does not know it shows nothing, and the item plays again once it is reopened. |
<!-- end 1.12.3 play -->
| `fullscreen_request` | `{"fullscreen": bool}` (embedded mode only) |
| `error` | `{"code", "message", "fatal": bool}`; `fatal` = the backend is about to exit. 1.6.1 (BH-151-m8): `auth_failed`, not fatal, when the server refuses a progress or Stopped report of the item playing (401 or 403: the sign-in ended mid-playback, or the account lost access), once per play session; playback goes on, and the place is not being saved on the server. The UI asks the server itself whether the sign-in ended (a 403 alone ends nothing) and, if it did, says so with Sign in again. 1.7.5: a play session with `auth_failed` whose `reported` is `failed` keeps the place the UI last saw (`position`), and after the next sign-in of the same server and user the UI writes it as the item's user data (by the server's resume rules), not as a playback report |

`ended.reason` is `replaced` when another item took over (`play`, `next`, `previous`). An
item that never opened gets no `item` or `ended`: only an `error` event and
`state: "error"` (also when it was the target of `next`, `previous` or an auto-advance: the
item before it, already reported stopped, does not stay current), which clears on the next `play`, `play_file`, `stop` or **successful**
`connect` that includes a server (a window-only or failed `connect` leaves it). Once that
`error` is sent, no `state` shows that start `opening` again: the next `state` for it is
`"error"` (1.12.2: a sample read while it still opened could follow its `error` on a busy PC,
and the UI took it for a new start and dropped its words), also for a start that failed before
the player took it (its item fetch or PlaybackInfo, while the `play` still waited). A UI that
sees `state: "error"` for an item it asked for treats it as that start's failure when nothing
played, and also when it names another item than the one that played: a next episode that
failed before it opened comes as `ended` (the one that played), `error`, then `state: "error"`
naming it, with no `opening` for it. 1.21.1: `state: "error"` naming the item that played means that item has failed
and nothing is loaded (its stream broke partway, or a restart's new stream would not load): the UI keeps the
error's words up with a way back, not a notice that goes away, until the next `opening`. A start
superseded by `stop`, `play` or `connect` reports no `error`, even if its request fails
later (so an old server's late failure never lands after a switch).
A track or quality change that cannot be applied (no usable stream for it) gets only an
`error` event (`mpv_failed`, or `server_unreachable` when the request itself failed) whose
message names the item. That message is written to be shown as it is (fluentfin-mpv, the event's
shape unchanged): what could not be changed (the audio track, the subtitles, the quality), the
item by the title the backend's bar shows, and the cause in plain words, e.g. `The audio track
of "Series — S6E4 · Episode" could not be changed: the server answered with an error. It goes
on playing as before.` No ids, URLs, status codes or exception text: those go to the backend's
log. The item plays on with the tracks it had and `state` keeps showing
the tracks actually playing. Known limit: for a **transcoded** item the server's old
transcode was already ended before the new one was negotiated (upstream behaviour), so it
plays on only as long as mpv's buffer lasts. A server answer that is not a usable PlaybackInfo (a 5xx, an empty
or non-JSON body) is `server_unreachable`, never `internal`.
`play_file` items have `itemId: null`.

Replacing playback: a `play` (or remote PlayNow) while an item is playing reports
**Stopped** for the outgoing item and releases its stream before the new one starts, exactly
as `next`/`previous` do, so the server closes that play session (resume point, played state,
transcode cleanup). Transport commands sent while `opening` are **queued** and applied once
the item has started (a `stop` in between drops them); they are not acknowledged and then lost.

`state` snapshot:

```jsonc
{
  "state": "idle" | "opening" | "playing" | "paused" | "error",
  "connected": true,
  "itemId": "…" | null, "mediaSourceId": "…" | null, "playSessionId": "…" | null,
  "playMethod": "DirectPlay" | "DirectStream" | "Transcode" | null,
  "positionTicks": 0, "durationTicks": null,
  "volume": 100, "muted": false,
  "audioStreamIndex": null, "subtitleStreamIndex": null,
  "queue": {"itemIds": [], "index": 0},
  "fullscreen": false,
  "window": "embedded" | "attached" | "standalone" | null
}
```

## 6. Responsibilities when the mpv player is selected

| Concern | Owner |
|---|---|
| Login, servers, users, browsing, item pages, settings, dashboard | UI |
| Session websocket, remote-control intake | UI (forwards to backend) |
| PlaybackInfo, device profile, direct play vs transcode, stream URL | backend |
| Track defaults and remembered tracks | backend (UI may pass explicit indices) |
| Progress / start / stop reports to the server | **backend only** — the UI must not also report. One exception: when the backend exits **unexpectedly** (crash or watchdog kill, not `shutdown`/EOF or a kill the UI's own close decided, whatever the exit code) while a play session is still **open**, the UI sends **one** Stopped report itself. A session is open from the first `state` that shows it (`opening`/`playing`/`paused` with a `playSessionId`) until a `reported` event for that `playSessionId` arrives — **not** until `idle` or `ended`, since a deferred `stop` answers and goes `idle` before its report is sent. The UI tracks only the latest session (a newer one replaces it; the backend reports the outgoing one itself). A session stays closed once its `reported` has arrived, even if a later `state` shows it again (a replacement that fails before mpv starts can leave the old item showing after its Stopped was sent), and a `reported` that arrives before any `state` of its session keeps that session from opening. Whether the exit was unexpected is decided by what happened **first**, the process exit or the UI's own shutdown, not by when the UI gets round to handling the exit. The report carries that session's `itemId`, `mediaSourceId`, `playSessionId` and the position from the latest `position` event **for that play session** (not the older `state` snapshot, and not a position of an earlier session of the same item), so the server closes the session and its transcode instead of waiting for its idle timeout. If no `position` event was seen for that session (e.g. it was still `opening`, whose snapshot always says 0, even when the same item played before), the report is sent with **`Failed = true`** and no position, so the server closes the session without overwriting the item's resume point. The report goes only to the server and user the session was played as: if the UI has since switched to another server or user, it is skipped and logged (the backend reports a switched-away session itself, §5). After `shutdown`/EOF, or a kill the UI's own close decided (a backend still starting, or with a `connect` unanswered, after 3 s), the UI never reports (<!-- 1.12.3 logs -->except when Windows ends the backend, exit code `0x40010004`, before the open session's `reported`: §3, "Windows ending the session"<!-- end 1.12.3 logs -->), even on exit 1 (the backend's report may still be in flight or its server hung); a session whose Stopped was still pending then gets none, an accepted cost of closing a hung backend. Once the close returns, any Stopped the UI owes has been attempted (it waits, bounded, for the exit it caused before deciding). Accepted cost: a backend that dies between sending its Stopped and emitting `reported` gets a second Stopped from the UI |
| Media segments (skip intro/credits), trickplay preview | backend: it fetches the segments and skips the types set to skip automatically, in either controls mode. 1.10 silo (B3): on a Silo server the UI reads Silo's own markers natively and hands them over (`set_markers`); it alone asks to save a skip back to Silo for the season playing, and writes it there itself, only after the viewer says yes, and never over a marker Silo has (one set or cleared by hand included). With `set_controls` `"mpv"` its bar offers the others (a Skip button and an on-screen prompt) and draws the trickplay previews; with `"ui"` it draws neither, and the UI offers the skip from the `segments` event with `skip_segment` (so the two never disagree about which segments to offer) and asks the server for trickplay tiles itself |
| Player controls, and all input over the video | mpv's bar (`"mpv"`: FluentFin's key map, the wheel as volume ±5 held to 0–100 and never a seek, `backend/docs/bridge.md` §4a; a volume or mute change made there reaches the UI in `state`), or the UI (`"ui"`: mpv's window gets no input, the UI sends commands) |
| Video surface | backend's mpv inside the UI's child window (embedded), or the UI's own in-process mpv the backend attaches to (attached) |
| Window, fullscreen, back navigation | UI |
| SyncPlay | Nixie 1.19 (Beta): the UI runs a group's commands on mpv with the existing `pause`, `unpause`, `seek` and `set_speed` commands and the `position` event; the Ready/Pause/Seek signals are group signals sent by the UI, not playback reports, so the backend stays the only reporter. No new command or event. The backend itself still never makes a SyncPlay request. |
| End of playback | UI leaves the player page when `state` goes to `idle` after its playback; if the last `ended` reason was `error`, it stays and shows the error. 1.21.1: a failure that leaves the backend's state at `error` never reaches `idle` (§5), so the UI also stays and shows the error, with a way back, when `state` is `error` for the item that played |

### Embedded input and hangs
mpv creates its `--wid` window **disabled** (`EnableWindow(FALSE)`), so the UI enables it on
the first mouse move and focuses it on click; the backend passes `--window-dragging=no`.
The two windows are in different processes and share an input queue, so a hung mpv can
freeze the UI's input: if mpv's window does not answer `SendMessageTimeout(SMTO_ABORTIFHUNG)`
for about 6–7 s (consecutive missed checks), the UI kills the backend's job and shows the
error. The kill path must never throw into the UI process. The backend must be **inside the
job from its first instruction** (created suspended or with `PROC_THREAD_ATTRIBUTE_JOB_LIST`,
then resumed): the venv `python.exe` is a launcher that starts the real interpreter at once,
and the interpreter puts mpv in a breakaway job of its own, so assigning the job after start
can leave the interpreter and mpv outside it. The host window also
hides while a flyout, dialog or notification is open over the video area (airspace).

<!-- 1.11 silo -->
## 7. Server calls (1.11 silo)

On a Silo server, Nixie 1.11 uses Silo's own API (`/api/v2`) and nothing of its Jellyfin layer. The backend holds no
Silo token (B3's rule). So with `connect.server.kind` `"silo"`, each request the shim would send its server goes to
the UI instead, as a `server_call` event, and the answer comes back as a `server_result` command. The UI makes the
request on Silo's own API and maps Silo's answer into the Jellyfin JSON the shim reads, or answers from what it knows
itself. The mapping is written once, in C# (`docs\SILO-NATIVE.md`). On a Jellyfin server (`kind` absent or
`"jellyfin"`) none of this happens: no `server_call` is ever sent.

### connect

- **`server.kind`**: `"jellyfin"` (the default: absent or null) or `"silo"`; anything else is `bad_args`.
- **`accessToken`** goes only with a kind that is absent or exactly `"jellyfin"`. With any other kind the UI sends none
  (`BridgeCommands.IsJellyfinKind`), and a backend never uses one it gets with `"silo"`.
- **With `"silo"`:**
  - `server.url` is Silo's own address. It's used for the log and the local-or-remote rule (`set_quality_defaults`).
  - The backend makes no HTTP request of its own to the server.
  - The token check of §3 (`GET /Users/Me`) is the `server_call` `get_user`. Its `Id` must equal `connect.user.id`,
    else `auth_failed`. A failed call fails `connect` as §3 says: `auth_failed` for `auth_failed` and `no_session`,
    and `server_unreachable` for anything else. <!-- 1.11 silo, S6 --> Its answer stands for the connection: every later
    read of the user or the account's policy (the shim's `Users/{id}` and `Users/Me`, `set_quality`'s refusal) is
    answered from it, with no call. <!-- end 1.11 silo, S6 -->
- **Which backends:** the UI sends `"silo"` only to a backend whose `hello` lists it in `serverKinds` (§3). An older
  backend has no `serverKinds` and is never connected as Silo.

### server_call (event, backend → UI)

```jsonc
{"event": "server_call", "data": {"callId": 12, "op": "get_play_info", "args": {"itemId": "02c00103db0400000000000000000000", "body": {}}, "timeoutMs": 20000}}
```

- **`callId`** is a positive integer the backend chooses. It's unique for the process's lifetime: a counter of its
  own, apart from the UI's command ids.
- **`op`** is one of the ops below. **`args`** is an object (`{}` when there are none) and never carries a token.
  Ids in it are in N format, as everywhere in this protocol.
- **`timeoutMs`** (1000 to 120000) is how long the backend waits for the answer: the timeout the shim gives that
  request today, plus 5 s for the UI's own retry (its one refresh after a 401).
- **At most 8 calls are in flight** per backend. A ninth waits inside the backend, unsent, until one ends.
- **One reporter.** The backend still decides every report (Playing, progress, Stopped) and when it goes. The UI
  only carries each one out, and never reports on its own. The one exception is §6's crash rule, which on Silo is the
  native stop with the session's `stop_id`.
  <!-- 1.11.2 silo -->
  **And a play the backend let go (1.11.2):** on Silo the start itself opens the play session, so a play whose load
  failed (a first start, or a restart Silo planned and mpv couldn't open: `stop()` sends nothing after an aborted load)
  had no stop, and Silo held the session open for up to 45 s (on an account limited to one stream, the next play was
  refused). So when a `reported` (§5) other than `sent` names a session the UI's playback still holds open, the UI
  stops it itself: the `DELETE` with its one `stop_id`, carrying the last spot Silo took, or no sample when Silo took
  none (its saved spot stays). A `sent` session, one already stopped, and one Silo ended itself get nothing.
  <!-- end 1.11.2 silo -->
<!-- 1.11 silo, S6 -->
- **Answered by the backend itself, never sent** (no request has anything to say on Silo): the Playing report (Silo's
  start is the report), media segments (`{"Items": []}`: Silo's markers come by `set_markers`), the display
  preferences (`{"CustomPrefs": {}}`: the skip lengths are this PC's), the ancestors (`[]`), the end of a transcode or
  a live stream (the stop ends it), chapter images and trickplay tiles (nothing is fetched; the UI draws trickplay).
  The ops `session_playing`, `get_media_segments`, `get_user_settings`, `get_ancestors` and `close_transcode` stay in
  the table below, and a UI still answers them so if they come.
- **Refused, never sent:** any other request the shim would make (SyncPlay, bulk subtitles, a photo's URL, the
  sessions list, capabilities). The backend logs it as an error, by name only, and the caller sees a failed request.
- **Logging:** the backend logs each call's op, `callId`, duration and outcome code, never its args or result.
<!-- end 1.11 silo, S6 -->

### server_result (command, UI → backend)

```jsonc
{"id": 41, "cmd": "server_result", "args": {"callId": 12, "ok": true, "result": {"MediaSources": []}}}
{"id": 42, "cmd": "server_result", "args": {"callId": 13, "ok": false, "error": {"code": "busy", "status": 429, "retryAfterMs": 5000}}}
```

- **Read beside the command queue,** like `ping` and `get_state` (§2). A `play` that waits for its `get_play_info`
  must not hold the answer behind itself. It works before `connect` succeeds (connect's own `get_user`), so it's
  never `not_connected`.
- **Result `{"accepted": true}`,** or `{"accepted": false}` for a `callId` the backend no longer waits for: one
  answered already, timed out, retired by a `connect` or a shutdown, or never sent. A late answer is dropped and
  never applied.
- **`bad_args`** for:
  - a `callId` that isn't a positive integer, or an `ok` that isn't a bool;
  - `ok: true` without `result` (an object, an array, or `null` for an op answered with nothing);
  - `ok: false` without an `error` object that has a string `code`.
- **Exactly one `server_result` per call.** A UI that can't answer (its session ended, or it doesn't know the op)
  answers `ok: false` with a code. It never stays silent.
- **Closing:** while the UI closes (§3), it keeps answering until the backend exits, because the shutdown's final
  Stopped report is itself a `server_call`. The backend caps that call's `timeoutMs` by what is left of its 8 s.
  <!-- 1.11 silo, S6 --> So the backend reads its input after `shutdown` as well, for `server_result` only (any other
  command then gets no answer, as before). At stdin EOF no answer can come ("stdin EOF", below).
  <!-- end 1.11 silo, S6 -->
- **No credential in a result.** A `result` never carries a token (`BridgeCommands.ServerResult` refuses one with
  `CarriesCredential`):
  - no key naming one (an access, refresh or profile token, an API key, `Authorization`, `X-Profile-Token`);
  - no URL with `token=`, `api_key=`, `ApiKey=` or `access_token=`. **`token=` is forbidden on the bridge**, though
    Silo's media routes take it.

  A call whose answer would carry one is answered `refused`.

### stdin EOF

On a server connected as `"silo"`, stdin's EOF means the UI is gone, and nobody can answer a `server_call`. So the
backend:
1. fails every call in flight at once (`retired`) and sends no new one, the final Stopped included;
2. writes to its log what that report would have said (item, play session, position), never a credential;
3. emits `reported` with `failed` for each open play session, in case anyone still reads stdout;
4. exits 0 at once, without waiting out the 8 s.

Silo ends such a session itself 45 s after its last progress, at the position that progress carried. A `shutdown`
command is different: the UI is still there, so the final Stopped goes as a `server_call`, under the 8 s deadline.

### Signed stream URLs only

Silo authorises a plan's media either by the URL's own signed reference (`st`) or by headers. With headers, it leaves
`st` out, so the media would need the session's token. The bridge carries none, so:
- **The UI asks for `st`:** every start and replan sends `auth_header_refresh: false` on each delivery of
  `client_playback_context.deliveries` (`SiloDeliveries.AskForSignedUrls`).
- **A plan without `st` is refused:** a `get_play_info` whose plan's stream URL has no `st`, or whose stream needs
  `Authorization` or `X-Profile-Token`, is answered `refused`, with the message `header_authenticated`
  (`SiloStream.IsBridgeSafe`). The UI never adds `token=`, `api_key=` or a session header to make one play.

### A stream link that runs out (1.11.1)

A plan's stream URL carries its own signed reference (`st`), and it lives with its plan, 24 h at most
(`NixieSilo.expiresAt`). mpv's open GET can't take a new URL, so a play that went on past it stopped when the link ran
out. So the item restarts at the spot on a new plan before then:
- **The UI** decides when, from the reports it carries out (`SiloPlays.StreamRefreshed`): once per plan, 90 s before
  its `expiresAt`, and never in its first half (a plan whose link lives only minutes is not restarted over and over).
  It then sends `refresh_stream` with the session. It never sends it on a Jellyfin connection.
- **The backend** restarts the item playing on that session where the viewer is, asked as `get_play_info` with
  `replan` `{"playSessionId", "operation": "seek_reanchor"}` (the restart a seek outside the plan's window makes), and
  it stays paused if it is paused when that restart runs (1.21.1: a pause or Play sent while it waits is the one
  kept). Result `{"restarted": true}` once the restart is queued; `{"restarted": false}`, and
  nothing done, when no Silo item plays on that session (another item, a later session, a Jellyfin item). Like every
  command, `not_connected` before `connect`.
- **The UI's answer to that replan** is the new plan, with its new link. When Silo kept the old limit (the new plan's
  link runs out no later than the old one's), the UI stops that session and answers with a new start from the same
  spot instead: a new `PlaySessionId`, which the backend takes as it takes any replan's answer. If even the new session's
  link runs out no later, that play gets no more restarts (logged), so none repeats on every report.
- A backend without the command answers `unknown_cmd`; the UI logs it, and the play stops at the link's end as in
  1.11.0.

### Errors

`error` is `{"code", "message"?, "status"?, "retryAfterMs"?, "words"?, "retryable"?}`. `message` is for the log only. No error carries a
token, a URL with credentials, or a response body.
<!-- 1.11 silo, S6 -->
- **`words`** (with `refused`, for `get_play_info`): the plain words to show the viewer for a play Silo won't make. They
  are the UI's own (`SiloPlays`' refusal, from Silo's `decision_reason` or terminal reason): what Nixie couldn't do and
  what the viewer can do on this PC. They never say "Jellyfin" or "your server" and give no advice for the server's
  administrator, and they are one line of at most 300 characters. The backend shows them as that start's `error`
  message, as it shows the Jellyfin path's "nothing can play here". It drops words that break those rules and says its
  own. A backend that doesn't know the field ignores it (§2).
<!-- end 1.11 silo, S6 -->
- **`retryable`** (1.22, a bool, with any code): the UI's word on whether the **same call can succeed later with
  nothing done by the viewer**. `true`: a passing condition (the server full, no room to convert, a node still
  starting, an answer that never came). `false`: asking again changes nothing (the item is gone, the account may not
  play it, Nixie needs an update, the sign-in ended). The UI knows which refusal it got; the code alone doesn't say
  (`refused` covers both a full server and a play the account may never make). The backend uses it for one thing: an
  ended session's restart that got no new session (below) is tried again unless the answer was `retryable: false`.
  Left out (an older UI), the backend goes by the code: `not_found` and `update_required` end the tries, every other
  code is tried again. A backend that doesn't know the field ignores it (§2). It never makes a call retry at once:
  the waits are the backend's.

| code | When | The backend treats it as |
|---|---|---|
| `server_unreachable` | no answer from Silo, a 5xx other than 503, or an answer that isn't Silo's JSON | a request that failed with no status |
| `auth_failed` | Silo refused the session (401 after the UI's one refresh, or 403) | an HTTP 401 or 403 (`status`) |
| `no_session` | the native session is gone (signed out meanwhile) | an HTTP 401 |
| `not_found` | 404 | an HTTP 404 |
| `busy` | 429 or 503, with `retryAfterMs` from Silo's Retry-After | an HTTP 429 or 503 with that Retry-After |
| `conflict` | a 409 the UI couldn't settle (progress resends once under the next `sequence` itself first) | an HTTP 409 |
| `refused` | any other 4xx (`status`); also a start's terminal refusal, whose `message` is Silo's own words | an HTTP error with that status |
| `update_required` | 410, or 426 `client_upgrade_required`: Nixie needs an update | an HTTP 410 |
| `unknown_op` | the UI has no answer for this op | a failed request, not retried |
| `bad_args` | args the UI couldn't read | a failed request, not retried |
| `timeout` | (the backend's own) no `server_result` within `timeoutMs` | a request that timed out |
| `retired` | (the backend's own) a `connect` replaced the call's connection, or a shutdown began | a failed request (as §3's 2 s grace) |

The UI waits out a Retry-After only within `timeoutMs`; a longer one is answered `busy` at once. Writes Silo marks
non-retryable (watched, sync) are sent once.

### Ops

Results are the JSON of the Jellyfin answer to that request (PascalCase, as the shim reads it), mapped by the UI from
Silo's answer. Ids in args and results are the Jellyfin layer's Guids (`SiloIds`), so the shim's ids, its queue and
its skip rules are the same on both kinds.

| op | args | result | The UI's native answer |
|---|---|---|---|
| `get_user` | `{}` | `UserDto` (`Id`, `Name`, `Policy`) | from its session, no request |
| `get_item` | `{"itemId", "fields"?}` | `BaseItemDto` | `catalog/items/{id}` |
| `get_episodes` | `{"seriesId"}` | `BaseItemDtoQueryResult` | the series' seasons and their episodes |
| `get_play_info` | `{"itemId", "body"}`, where `body` is the `PlaybackInfoDto` the shim builds; on a restart also `"replan": {"playSessionId", "operation"}` | `PlaybackInfoResponse` (below) | `playback/start`, or `playback/{sid}/replan` |
| `session_playing` | `{"body"}` (`PlaybackStartInfo`) | `null` | answered at once: Silo's start is the report |
| `session_progress` | `{"body"}` (`PlaybackProgressInfo`) | `null` | `playback/{sid}/progress` with the next `sequence` |
| `session_stop` | `{"body"}` (`PlaybackStopInfo`) | `null` | `DELETE playback/{sid}` with the session's one `stop_id`; 1.25.3: a short play's place is then kept (docs\SILO-NATIVE.md), for which the answer waits 2 s at most |
| `item_played` | `{"itemId", "played": bool}` | `UserItemDataDto` | `watched/{id}` POST or DELETE |
| `favorite` | `{"itemId", "favorite": bool}` | `UserItemDataDto` | `favorites/{id}` PUT or DELETE |
| `get_media_segments` | `{"itemId"}` | `{"Items": []}` | answered at once: Silo's markers come by `set_markers` (§4) |
| `get_user_settings` | `{}` | `DisplayPreferencesDto` | from this PC |
| `get_ancestors` | `{"itemId"}` | `BaseItemDto[]` | from the item's library |
| `close_transcode` | `{"playSessionId"}` | `null` | answered at once: the stop ends it |
| `get_audio_pref` | `{"seriesId"}` | `{"audioLanguage", "audioTrackIndex", "trackSignature"?, "updatedAt"?}`, or `null` when Silo keeps none for the show | `audio-prefs/{series_id}` GET (a 404 is `null`); 1.13 |
| `set_audio_pref` | `{"seriesId", "audioLanguage", "audioTrackIndex", "trackSignature"?}` | `null` | `audio-prefs/{series_id}` PUT; 1.13 |

<!-- 1.13 silo2 -->
**The show's audio (1.13; §4, "Kept track choices"):** `audioLanguage` is a string, `""` for none (the
track's language as the item's streams name it). `audioTrackIndex` is the track's position among the
item's audio streams (0-based), or -1 for none. `trackSignature` is `{"language"?, "title"?, "codec"?,
"default"?}`: the track's language and display title as the item's streams have them, its codec, and
whether it was the default; strings of at most 200 characters and a bool, nothing else. `updatedAt` is
the time Silo kept it, in whole seconds since 1970 (UTC), or `null` when Silo doesn't say. A UI
answers `unknown_op` when it has no native session for them; a backend that gets any failure keeps
using this PC's keep.
<!-- end 1.13 silo2 -->

**`get_play_info`'s answer** has one `MediaSources` entry, and its `PlaySessionId` is Silo's `session_id`. Its
`TranscodingUrl` is the plan's stream URL, absolute and as Silo gave it, with its own signed reference (`st`). The
entry also carries `"NixieSilo": {"delivery", "planId", "timelineOffsetSeconds", "canSeekAnywhere",
"seekWindowStartSeconds"?, "seekWindowEndSeconds"?, "headers"?, "expiresAt"?}`. The shim's `media.py` branch uses
the URL and the timeline offset as given (S6). `headers` holds only the plan's own stream headers, never an
`Authorization` header with the session's token and never `X-Profile-Token`. A plan that needs either is refused
("Signed stream URLs only", above). Every `headers` value is redacted in both sides' logs (§1).
<!-- 1.11 silo, S6 -->

**What the backend sends, and does with the answer** (S6, `backend\jellyfin_mpv_shim\bridge_silo.py` and the
`media.py` branch):
- **The ask.** `body` is the `PlaybackInfoDto` without `UserId` (the UI knows its user): `DeviceProfile`,
  `AudioStreamIndex` and `SubtitleStreamIndex` when the shim asks for a track, `MediaSourceId` when it pins a version,
  `IsPlayback` and `AutoOpenLiveStream`, and `StartTimeTicks` on every ask, 0 included: the item's position the play
  starts at. 0 is "from the beginning"; an ask with none would let Silo start at its own saved spot.
  `replan` comes on a restart of an item already playing on Silo (its `MediaSources[0]` had `NixieSilo`), with the
  session it plays on and the reason: `track_change` (an audio or subtitle change that needs a new stream),
  `quality_change` (`set_quality`), `seek_reanchor` (a seek the plan can't make, below), or `failure_recovery`
  (anything else: a failed start tried again, a session Silo ended). Its `StartTimeTicks` is then the item's
  position, the replan's `position_seconds`.
- **The URL** is `TranscodingUrl`, used exactly as given: no Jellyfin URL is built, no direct path is tried and no
  token is added. A root-relative URL is joined to `server.url`. Sidecar subtitles are each `MediaStreams` entry's
  `DeliveryUrl` with `IsExternalUrl: true`, also used as given. A URL with `token=`, `api_key=`, `ApiKey=` or
  `access_token=` in its query is never used and never logged: the item has no stream (or that subtitle no sidecar),
  and the log says why without the URL.
- **The headers** are not handed to mpv (1.23.1). mpv sends every `http-header-fields` line again to the host a
  redirect names and to every host an HLS playlist names, on each request of the file, and has no option that keeps
  a header to its origin; the backend makes no request on a Silo server, so it cannot follow the redirect itself.
  Every plan that reaches the backend is authorized by its URL's own `st` ("Signed stream URLs only", above), which
  mpv sends nowhere else. Each value is still registered with the redactor as the plan is read; the log gets only
  their count, and says they were kept back. An `Authorization`, `Cookie` or `X-Profile-Token` header that arrives
  anyway is dropped and logged as an error, by name. A stream that plays only with one of its plan's headers fails
  to open, as any refused stream does. Until 1.23.1 they were written to mpv's `http-header-fields` just before its
  `loadfile` and cleared by the next start; that path stays behind `bridge_silo.PLAN_HEADERS_TO_MPV` (off) and stays
  tested.
- **The timeline offset** (`timelineOffsetSeconds`, seconds): the item's position is mpv's time plus the offset. The
  backend adds it to every position it reports (progress, Stopped, `position`, `state`, `durationTicks`), and
  subtracts it from a `seek`, a skip's seek and the position a play or restart starts mpv at. Known limit: the
  shim's own seek-bar chapters, trickplay and learned-skip positions are mpv's time, which differ when the offset
  isn't 0.
- **A seek the plan can't make** (`seek`, `seek_relative`): its target (the item's position) is before the stream's
  start (the offset), or the plan can't seek anywhere (`canSeekAnywhere` false) and the target is outside its window
  (`seekWindowStartSeconds` to `seekWindowEndSeconds`; with no end, every seek is). Then mpv isn't asked: the item
  restarts at the target, asked as `replan` `seek_reanchor`. The rule is the UI's (`SiloPlaySession.NeedsReanchor`)
  plus the stream's start. Known limit: mpv's own seeks (its bar and keys, with `set_controls` `"mpv"`) and a skip's
  seek go to mpv as before.
- **Tracks:** a delivery other than `original_http` is a stream Silo made with the chosen audio and no other, so
  an audio change restarts it (a `track_change` replan), as on a Jellyfin transcode; `original_http` switches audio
  inside the file. Subtitles are what `MediaStreams` says: `Embed` (in the file), `External` (a sidecar of the plan,
  switched to without a restart), or `Encode` for one the plan has no sidecar for, which restarts with it.
- **How it plays** (`state.playMethod`, `stream`): `original_http` is `DirectPlay`, `server_remux_progressive` and
  `server_remux_hls` are `DirectStream`, and `server_transcode_hls` is `Transcode`.
- **A session Silo ended:** a `session_progress` answered `not_found` means Silo has ended that play session (no report
  in time, a long pause) or never knew it. The backend restarts the item playing it from where the viewer is, once per
  session: a restart asks `get_play_info` with `replan` of that session, which the UI makes a new start from that
  position. Its later reports and its Stopped then go to the new session. An administrator's end is answered `refused`
  (`status` 410), and the backend leaves it: the item plays on until its stream ends.
  <!-- 1.22: with `retryable` (Errors) the UI's word decides whether a try is the last: `false` ends them, `true`
  goes on, whatever the code; the codes named below are for an answer without it. -->
  **A restart that got no new session (1.21.1)** is tried again on a later `not_found`: after 30 s, then 60, 120 and
  240 s, then every 300 s, and never sooner than the `retryAfterMs` a `busy` answer gave. A `get_play_info` answered
  `not_found` or `update_required` ends the tries; `refused` doesn't, as it can pass (no room to transcode). Only the first failed try sends the non-fatal `error`;
  the first try shows `opening` while it asks, as any restart does. Since 1.22 a later try asks in the background: the
  state stays `playing` while it asks, and becomes `opening` only when the new plan loads.
  <!-- 1.12.2 hotfix -->
  **Only while it plays (1.12.2).** Silo ends a session that stays paused too long (`410 playback_session_paused_timeout`,
  which the UI answers `not_found` as any session Silo ended). When mpv is **paused** as the backend handles the end (on
  the play worker, after the answer), the backend restarts nothing: mpv stays paused on the same frame, no new session
  is opened, and no more progress and no Stopped go to the ended one. Its `reported` (§5) comes at once, once, as
  `sent`: Silo ended it at the last spot it took, which is the viewer's (progress goes every 5 s while paused). The
  next action that needs the stream restarts the item from the spot, a `replan` of the ended session as above (the UI
  makes it a new start there): Play (`unpause`, `toggle_pause`, or mpv's own unpause) plays on; a `seek` or
  `seek_relative` restarts at its target and stays paused; a track or quality change restarts it as any restart
  does, which since 1.21.1 ends in the pause it began in (a paused item stays paused through every restart; a pause
  or Play that arrives while a restart waits its turn is the one kept). A Play sent after such a change and before
  its restart has run still plays. Until the new session is open, each `pause`, `unpause` or `toggle_pause` is the
  viewer's latest word and the reopen ends in it (1.22): Play then Pause ends paused on the new session, Pause then
  Play plays. `next`, `previous`, `stop` and `play` go on as for any item, with no Stopped for the ended session. A restart that
  finds no stream leaves the item paused and ended, with a non-fatal `error` (the next Play tries again); since 1.22
  that holds for mpv's own unpause too, which is paused again rather than left running with no session. When mpv is
  playing, the restart above plays on as before. The UI never restarts a play by itself: it makes a new start only
  when the backend asks with `replan`.
  <!-- end 1.12.2 hotfix -->
<!-- end 1.11 silo, S6 -->

`NixieSilo` also carries (1.11, S5; a reader ignores what it doesn't know):
- the rest of the timeline: `playerStartSeconds`, `sourceStartSeconds` and `seekRestoration`;
- why and how: `decisionReason` and `transformations` (their names);
- the quality rungs: `qualities` (`label`, `name`, `height`, `bitrateKbps`) and `activeQuality`;
- the subtitle Silo selected: `subtitleMode`, `subtitleIndex` and `subtitleArtifact` (`url`, `format`,
  `timingOriginSeconds`).

The media source's tracks use the layer's numbering, and each subtitle says how it arrives: `Embed`, `External` with
an absolute `DeliveryUrl`, or `Encode`. `docs\SILO-PLAYBACK.md` has the mapping.

**A restart (`replan`) of a live session** sends `body.StartTimeTicks`: where the viewer is, in the item's time
(0 counts). It should name its `operation` (`seek_reanchor`, `track_change`, `quality_change`, `failure_recovery`,
`seek_failure_recovery`, `output_change`). With none, the UI tells it from what changed:
- a bitrate cap that moved (the profile's and the body's, the lower): `quality_change`;
- a track: `track_change`;
- else, with `StartTimeTicks`: `seek_reanchor`;
- else: `failure_recovery`.

A guessed `failure_recovery` doesn't count toward Silo's 8 failure replans; only a named one does. The capabilities
come from the restart's own `DeviceProfile`, except on a seek, where Silo takes no new evidence.

**Not sent on the Silo path:**
- `post_capabilities`, `sessions`, `close_live_stream` and SyncPlay's requests;
- trickplay tiles and chapter images (their URLs come in the item);
- bulk subtitles.

`artwork` and `download_url` build URLs and make no request; the Silo branch uses the URLs the item and the plan
carry.

**Logging:** neither side writes a `server_call` or `server_result` line in full. The UI logs the op, the `callId`,
the duration and the outcome's code. `st=`, `token=`, `X-Profile-Token` and `headers` values join the redacted forms
(§1): `BridgeRedaction` on the UI's side, the backend's redactor on its own (S6). <!-- 1.11 silo, S6 --> The
backend's also takes a signed URL's `sig=` and `signature=`, a `refresh_token`, and any `Bearer` value.
<!-- end 1.11 silo, S6 -->
<!-- end 1.11 silo -->
