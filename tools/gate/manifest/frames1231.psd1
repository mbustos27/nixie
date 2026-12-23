# The basics gate (Nixie 1.23.1, the player's own seek-bar frames after the redirect fix). The real frame reader (a second, hidden
# libmpv core) against the fake server: tools\ui-harness\offscreen\then-115-frames.ps1, which no job ran until now. From 1.23 mpv's
# `path` is the playing file's name, without the token, and from 1.23.1 mpv is handed no Authorization header: a reader that took its
# address and headers from those asks the server as nobody. Needs a build with libmpv beside it (run-gate.ps1 -LibmpvDir, or
# NIXIE_LIBMPV_DIR): the job's first row fails without one. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'frames-reader'; Class = 6; Owner = 'frames1231'
        What = 'Nixie''s own seek-bar frames on a direct play, the build with libmpv beside it: the switch off, a burst of moves over the seek bar reads nothing; on, a burst of 20 moves makes at most 6 reads of the stream and the frame arrives with its time; every read of the stream is signed in, the reader''s too (none anonymous: it opens the address mpv opens, not the file''s name); the same place again reads nothing'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-115-frames.ps1'; Steps = 'season,play'; SignIn = 'quickconnect'; Settings = @()
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'not revert-run in the harness: FrameReaderTests (the real libmpv, the backend''s own script, a server that refuses a request without the token) is the revert check; a build with no libmpv fails the first row'
    }
) }
