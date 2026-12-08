# The basics gate (devlogs, 2026-12-06): Settings > About > Detailed logs and the detailed log, class 7 (settings). A gate
# run has a data folder, so its log is detailed in any build, release package included. NIXIE_LOG_LEVEL decides instead when
# a job has it; the gate leaves the PC's own out of every job (the owner's is set for the user), so the check runs both ways
# on purpose (the review's Minor): 'devlogs' without it (the switch's steps) and 'devlogs-env' with it (the switch shows its
# choice and can't be changed). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'devlogs'; Class = 7; Owner = 'devlogs'
        What = 'Settings > About shows the Detailed logs switch on screen, named for Narrator, with its words ("Keeps a fuller log on this PC to help track down problems. Nothing is sent anywhere.") and why this copy logs in full either way; off by default, turned on it reads on and is saved, turned off again it reads off and is saved off, the page kept; the app log has its [run] line (version, level and why, Windows, display, themes; no folder, server or user), Debug lines ending with their class and thread, the server''s requests by path only (no query, token, header or address) and the Settings page shown; the backend, when it ran, at DEBUG'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-devlogs.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = 'all'; Sizes = 'none'; Minutes = 10
        Fails173 = 'main before devlogs (ab053a64): no Detailed logs switch, no [run] line and no Debug line (Serilog at Information): the switch, header and Debug checks fail'
    },
    @{
        Id = 'devlogs-env'; Class = 7; Owner = 'devlogs'
        What = 'With NIXIE_LOG_LEVEL=debug, as the owner''s PC has it: Settings > About shows the Detailed logs switch on, with its words and "Set on this PC by NIXIE_LOG_LEVEL.", and it can''t be changed; the app log has its [run] line (level debug, set by NIXIE_LOG_LEVEL), Debug lines ending with their class and thread, the server''s requests by path only; the backend, when it ran, at DEBUG'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-devlogs.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_LOG_LEVEL = 'debug' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'main before devlogs (ab053a64): no Detailed logs switch and no Debug line (NIXIE_LOG_LEVEL not read): the switch, header and Debug checks fail'
    },
    # devlogs (the freeze watch; the owner: "freezing randomly"): the UI thread kept busy on purpose by the dev build's hook
    @{
        Id = 'freeze'; Class = 7; Owner = 'devlogs'; Dev = $true
        What = 'The freeze watch is on; the UI thread kept busy 1.5 s (the dev build''s hook) is one Warning when it ends, "[freeze] the window didn''t answer for N ms", with the GC''s pause and collections, the heap, the working set, the CPU, the page, the last input (a Tab), the video and the named work; a 6 s block is said once at 5 s and at its end; no title in any [freeze] line'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-freeze.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = @('Classic'); Sizes = 'none'; Minutes = 6
        Fails173 = 'main before the freeze watch: no [freeze] line at all (nothing watches the UI thread): every check fails'
    },
    # devlogs (the stall watch; the owner: "playback stops"): Silo's stream breaks mid-file (the fake's native_stream_fault)
    @{
        Id = 'stall-silent'; Class = 6; Owner = 'devlogs'
        What = 'A film Silo plays as it is (original_http) whose stream goes silent 12 s in with its connection open, for 35 s: the backend''s log says the stall, a Warning (waiting on the stream) after the break; 1.12.3: after 10 s of no bytes it reopens the play where it is (a Warning, 1 of 3), the page says "Reconnecting" above the video, and playback moves again by itself before the old connection''s bytes come back, Silo hearing the film go on past the spot; no stream-lost words; one stop on leaving; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "original_http", "native_stream_fault": {"kind": "silent", "at_s": 12, "for_s": 35}}'; GATE_SILO111 = 'stall' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'main before the stall watch: no [stall] line (nothing watched playback): the stall checks fail. 1.12.2 (no reopen): the stall waits out the 35 s silence: the reopen, Reconnecting and moved-by-itself checks fail'
    },
    # the review (1.12.2, Major): a seek into the silence. mpv keeps seeking on until playback restarts, so no ordinary stall
    @{
        Id = 'stall-seek'; Class = 6; Owner = 'devlogs'
        What = 'As stall-silent, the stream silent 20 s in for 45 s, and Right x6 (a spot past what mpv holds) asked in the silence: the backend''s log says the seek not finished after 15 s (a Warning, waiting on the stream, with the same facts); 1.12.3: silent all along, the play is reopened 30 s after the seek, its own grace (1 of 3; the review: at 15.5 s it killed a transcode still starting), the page says "Reconnecting", and playback moves again by itself before the old connection''s bytes come back; no ordinary stall beside it; one stop on leaving'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "original_http", "native_stream_fault": {"kind": "silent", "at_s": 20, "for_s": 45}}'; GATE_SILO111 = 'stall-seek' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'devlogs before the review (3b301a43): a seek is never a stall, so nothing is said while it waits (the seek checks fail). 1.12.2 (no reopen): the seek waits out the silence: the reopen checks fail. 220368cd (reopened at the seek''s 15.5 s): the 30 s grace check fails'
    },
    @{
        Id = 'stall-close'; Class = 6; Owner = 'devlogs'
        What = 'As stall-silent, the stream closed 12 s in and Silo slow to answer again for 25 s: mpv''s retry line at Warning with its count and byte offset, the stall (waiting on the stream) naming it among the play''s stream warnings, and its end once bytes flow again (1.12.3: by mpv''s own retry, or by the reopen after 10 s of no bytes, its new play moving once Silo answers)'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "original_http", "native_stream_fault": {"kind": "close", "at_s": 12, "for_s": 25}}'; GATE_SILO111 = 'stall' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'main before the stall watch: no [stall] line: the stall checks fail'
    }
) }
