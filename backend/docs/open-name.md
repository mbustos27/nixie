# The token is not in a file's name (FluentFin MPV, 1.22.1)

**Before you touch how a stream or a subtitle sidecar reaches mpv**
(`PlayerManager._load_url`, `_add_external_sub`), read this.

## What was wrong (seen on screen, 2026-12-22, in the released 1.21.1)

mpv's `filename` and `path` are the address it was told to load, query
included. A transcode's address has the access token in its query (the server
writes it into `TranscodingUrl`), and so does a subtitle sidecar's. mpv's own
pages print both, so with mpv's own controls (the Settings choice, and the
fallback on a PC with no libmpv beside the exe) a person could read the token
on the video:

| Key | What it shows | Reads |
|---|---|---|
| `i` / `I` | the stats page's "File:" line | `filename` |
| `I` then `5` | the track page: the sidecar's whole address | `track-list/N/external-filename` |
| F9, and the backtick (the console's "Track added" lines) | the sidecar's title, which is its address's last part | `track-list/N/title` |
| right-click on the classic bar's title | the file name | `filename` |

With Nixie's own controls (the default) mpv runs inside Nixie and takes no
key, so none of these can be reached there.

## The rule: mpv is told a name with no token in it

`open_name.py`, `open_name.lua`.

- **The file.** `_load_url` loads the address WITHOUT its credential
  parameters (`shown_name`, any case: `ApiKey`, `api_key` and the token's
  other spellings, and from 1.23 Silo's signed reference `st` and a signed
  address's `sig` / `signature`, and from 1.23.1 the play's own
  `PlaySessionId`; the rest of the query byte for byte). Before that it hands the real address to `open_name.lua`, whose
  `on_load` hook writes it to `stream-open-filename`. mpv opens the real
  address; `path`, `filename` and the playlist hold the name. HLS segments
  resolve against the real address.
- **The acknowledgement.** The script answers each address by writing its id
  to `user-data/fluentfin/open-name`, and the name is loaded only after the
  backend has read that id back. Without it (no Lua, an mpv before 0.36, a
  script that did not start, 500 ms without an answer) the real address is
  loaded, as before 1.22.1: playback never depends on the hook, and a name
  loaded with no hook behind it would be refused by the server (401).
- **A late answer is not a missing script (1.23).** Once the script has
  answered on this mpv it is running, and mpv hands a script its messages and
  its hooks in the order they were made: the address is held before the
  load's hook runs. So 500 ms without an answer from such a script still
  loads the name. Only a script that has never answered on this mpv gets
  the address.
- **The title is never the address (1.23).** With no title mpv shows the
  file's name, which is the address when no hook is behind the load. Every
  load sets `force-media-title` first, to `open_name.title`: the item's
  title, or where it has none the last part of the address's path with no
  query (`plain_name`). The window's title, the bar's and the playlist (F8)
  show that.
- **A sidecar.** `sub-add` runs no hook. A sidecar whose address carries a
  token is fetched by the backend on a thread of its own and mpv is given the
  file (`<config folder>/sidecars/subtitle-<play>-<index>.<ext>`, emptied at each
  start). The fetch sends no header of ours and uses the server's certificate
  setting (`auth.ssl`). A sidecar with no token in its address goes to mpv as
  before.
- **The fetch's thread never talks to mpv.** It can outlive everything it was
  started for: the server may take minutes, and meanwhile mpv closes, crashes
  or is re-created. A command to an mpv handle that has shut down reads freed
  memory (a probe got an access violation every time), and `_play_epoch`
  changes only on a new play, so it does not tell. The thread only queues
  `_sidecar_fetched` (`put_task`); that runs on the action thread under
  `_lock` and sends `sub-add` only when mpv is alive, it is the same handle,
  the same video is still playing and the play is the same. Otherwise the
  file is deleted and nothing is sent.
- **A fetch ends with its playback.** `_end_playback`, the next `play()` and
  `terminate()` call `_drop_sidecars` (`OpenName.stop`): every fetch in
  flight is canceled and the folder's files are deleted, a partial one too.
  A read that waits on the server is ended by closing the fetch's own socket
  (`SidecarFetch`, which is why the fetch has a session of its own). A fetch
  also gives up by itself after `SIDECAR_TOTAL` (900 s) in all.

- **A load that fails.** mpv's `stream` module prints "Failed to open
  <address>." with the address it opened, and the console shows mpv's
  messages. `open_name.quiet` adds `stream=no` and `ytdl_hook=no` to mpv's
  `msg-level`, which keeps that line, and whatever yt-dlp answers when mpv
  hands it the failed address, off mpv's terminal and console. The backend's log still gets it
  (redacted): its copy of mpv's messages does not go through `msg-level`.
- **No address goes to yt-dlp (1.23).** Left alone, mpv's `ytdl_hook` starts
  yt-dlp with an http(s) address that failed to open as an argument
  (measured: "Starting subprocess: [yt-dlp, ..."), so the token would be on
  another process's command line. An mpv the backend starts is made with
  `ytdl=no` (`mpv_options.build_mpv_options`): the hook is never loaded.
  An mpv that was already running (the UI's own, attached to) loaded the
  hook as it started, so `_init_mpv` also appends the script option
  `ytdl_hook-exclude=.` (`open_name.no_ytdl`), which has the hook leave
  every http(s) address alone; it reads the option again when it changes.
  Nothing plays through yt-dlp: a YouTube trailer plays in the UI's own
  page. What it ends: upstream's `direct_paths` with a `.strm` that names a
  page only yt-dlp can open (off by default, and no setting of Nixie's
  turns it on).

## What it does not cover

- An mpv with no Lua, or older than 0.36, or whose script never answered:
  the address is loaded as it is. `filename` and `path` ARE the address
  then, and nothing but a hook changes them (measured,
  `test_without_the_script_mpv_shows_a_title_and_no_address`): the stats
  page's "File:" line and a right-click on the classic bar's title show it,
  as before. The title does not (above). The log says so ("it is told the
  address as it is").
- `stream-open-filename` and `stream-path` still hold the address. No page of
  mpv's prints them; a script of the user's own in mpv's config folder can
  read them (before, it could read `path` and `http-header-fields`).
  Nixie's own seek-bar frame reader reads `stream-open-filename` for the same
  reason mpv does: the name alone carries no credential
  (`ui\FluentFin\Mpv\MpvFrameReader.cs`, `PathOf`; in memory only, never
  logged). **Anything that opens the playing file a second time must read
  `stream-open-filename`, not `path`.**
- A Silo SIDECAR's signed reference (`st`) is still in what mpv holds for
  that track (the stats page's track page): the stream's is out of the name
  from 1.23, but a sidecar is not fetched by the backend unless it carries
  the sign-in token (`carries_token`). The backend asks a Silo server
  nothing, and a Silo plan's sidecars may need the plan's own headers.
- A second reader of the playing file that takes the address from
  `stream-open-filename` only when it is the name plus token parameters
  must know the same parameters as `shown_name` (`HIDDEN_KEYS`).
- A sidecar the server takes longer than 600 s of silence to answer, or
  900 s in all, is given up (mpv's own limit was its `network-timeout`).
- A backend that is killed (not stopped) leaves its sidecar files; the next
  play that fetches one empties the folder.
- The check and the `sub-add` are under `_lock`, as every command to mpv is;
  an mpv that dies between the two is the window every command has
  (docs/mpv-backends.md section 8).

## Tests

`tests/test_open_name.py` (the name, every way the hook can be missing, the
sidecar fetch and its redirect, a fetch that ends after mpv died, after a
stop and after a new play, a stop that leaves no thread and no file, and
the real mpv with the real script) and
`tests/test_bridge_token_nowhere.py` (a whole bridge run, direct play and
transcode: the token's value in no line, log or file, and in nothing mpv's
pages print from).
