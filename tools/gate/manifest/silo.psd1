# The basics gate (Nixie 1.10, the Silo profile): Silo compatibility at every release, on the fake server's silo profiles only
# (NIXIE_FAKE_PROFILE=silo: Silo's Jellyfin layer, its 1,000-row cap, its refusals and PlaybackInfo answers; silo-native: that
# with Silo's own API at http://localhost:PORT, its native sign-in, catalog and box sets), never a real server and never the
# local Silo QA server, so it runs on any PC. The pattern: tools\gate\README.md. A lean set, one theme a job and the four themes
# over the set (Classic: silo-add-code, silo-refresh; Drive-in: silo-alongside, silo-noplay, silo-next; Cinematic: silo-native,
# silo-play, silo-noplay-limit; Editorial: silo-trailer, silo-cap): 10 jobs, 7.9 slot-minutes of runs (1 Dec 2026, a Debug
# build of 1.10's candidate, 3 slots: 3.2 min real time), under the 15 to 20 asked. 1.12.2: silo-noplay in all four themes (its
# black page was Drive-in's in 1.12.0's gate), and silo-noplay-next (Drive-in: the next episode can't play), 14 jobs.
# Every way in: Add server at Silo's own address by code (silo-add-code) and by password (silo-native's Before), each with a
# restart; Sign in to Silo too on a server added through its layer (silo-alongside). Silo's catalog in the index (silo-native),
# the trailer lookup (silo-trailer), playback that can't start (silo-noplay: no version; silo-noplay-limit: the stream limit) and
# that does (silo-play, silo-next), R (silo-refresh), and the row cap (silo-cap). 1.9.1's Silo scripts (then-191-*) are
# registered here as they are, on the fake (then-191-silo-next.ps1 knows Drive-in's "Season 1, current season" now).
@{ Checks = @(
    @{
        Id       = 'silo-add-code'
        Class    = 2
        Owner    = 'silo'
        What     = 'Add server with Silo''s own address opens the Silo sign-in; Remember me ticked; Use a code instead shows the code, Narrator reads it digit by digit; approved on another device (the fake''s native API), the sign-in is native (1.11: never asks to use Silo''s Jellyfin address), Home opens with its rows read natively; the server kept at Silo''s own address, the native session DPAPI-protected on this PC; a restart opens Home signed in with no page asking, the kept native session in use again, no sign-in again; no Jellyfin-layer request in the whole run (Test-SiloZeroCompat)'
        Kind     = 'then'
        Before   = 'tools\gate\checks\2-silo-add.ps1'
        Then     = 'tools\gate\checks\2-silo-add-then.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'code' }
        Themes   = @('Classic')
        Sizes    = 'none'
        Minutes  = 10
        Fails173 = 'not revert-run; by what each build has: 1.9.0 has no Silo sign-in (Silo''s own address is not a Jellyfin server to it), and 1.9.1 keeps no native session (B0 is 1.10), so "the native session is kept on this PC" and the restart''s "in use again" fail'
    }
    @{
        Id       = 'silo-alongside'
        Class    = 1
        Owner    = 'silo'
        What     = 'then-110-alongside.ps1 as it is: on a Silo server added through its Jellyfin layer (Quick Connect), Settings offers Sign in to Silo too; its dialog asks Silo''s own address, starts the Username with the Jellyfin user''s name, signs in with no new layer sign-in and no handoff; the card says where, the native catalog is read; Sign out of Silo ends the native session only'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-110-alongside.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes   = @('DriveIn')
        Sizes    = 'none'
        Minutes  = 10
        Fails173 = 'not revert-run; 1.9.1 has no Sign in to Silo too (B0 is 1.10): its first check fails'
    }
    @{
        Id       = 'silo-native'
        Class    = 8
        Owner    = 'silo'
        What     = 'Add server with Silo''s own address by password (before-110-silo-native.ps1, Remember me; 1.11: signed in natively, never asked to use Silo''s Jellyfin address), then then-110-native.ps1 on a small library: the native session kept on this PC (DPAPI); the index''s titles, then Silo''s whole native read behind them, one page per 200 titles, box sets within the day''s lookups, no busy answer (429, 503) on either side; every title of the index tied to Silo''s catalog; a relaunch signs in with the kept sessions, shows the saved index at once and reads no whole native catalog again (at most once a day); Settings'' Silo card says where, with Sign out of Silo; no Jellyfin-layer request in the whole run (Test-SiloZeroCompat)'
        Kind     = 'then'
        Before   = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'
        Then     = 'tools\gate\checks\8-silo-native.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; SN_SCROLL = '0' }
        Themes   = @('Cinematic')
        Sizes    = 'none'
        Minutes  = 15
        Fails173 = 'not revert-run; 1.9.1 reads no native catalog (B1 is 1.10): "kept beside the Jellyfin sign-in" and "read whole" fail; the first harness run of B1 found native bodies sent chunked (05f0d785): the native sign-in was refused'
    }
    @{
        Id       = 'silo-posters'
        Class    = 8
        Owner    = 'silo'
        What     = 'Nixie 1.21.1 (then-1211-silo-posters.ps1): started again with no picture address known, Collections draws every poster and cover from top to bottom, and a collection made by Nixie of 28 titles every one of its posters; the card given the keyboard while they were blank keeps it, and the page does not scroll'
        Kind     = 'then'
        Before   = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'
        Then     = 'tools\ui-harness\offscreen\then-1211-silo-posters.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_COLLECTIONS = '1'; FAKESERVER_REAL_SHAPE = '1' }
        Themes   = @('Classic')
        Sizes    = 'none'
        Minutes  = 8
        Fails173 = 'not revert-run; 1.21.0 asks for 12 of a collection''s posters and never for a cover''s'
    }
    @{
        Id       = 'silo-trailer'
        Class    = 5
        Owner    = 'silo'
        What     = 'on a Silo server''s film: with a trailer listed, Enter on Trailer plays the server''s own at once and TMDb is asked nothing; with none listed, the button still shows, drawing the page asks TMDb nothing, the press opens the theatre looking and TMDb''s trailer plays (one request to the fake TMDb, the Bearer only, no api_key), a second press asks nothing; Esc closes each with the keyboard back on Trailer'
        Kind     = 'then'
        Then     = 'tools\gate\checks\5-silo-trailer.ps1'
        Steps    = 'movie'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Dev      = $true   # the fake TMDb: a release package ignores NIXIE_OUTSIDE_BASE (the check stops before a press then)
        Minutes  = 10
        Fails173 = 'not revert-run; 1.9.1 has no TMDb lookup (B11 is 1.10): with none listed the film has no Trailer button'
    }
    @{
        Id       = 'silo-noplay'
        Class    = 6
        Owner    = 'silo'
        What     = 'then-191-noplay.ps1: Play on a film Silo can''t play (PlaybackInfo NoCompatibleStream), looked at from the click on: a waiting state (the loading screen, its Cancel) until the words, never a black page with neither; the words within 8 s, still there 2 s later; Go back, never left on Starting playback; Go back returns to the film''s page; played again, the title bar''s Nixie button leads Home. 1.12.2: with the backend''s state samples slow while a start opens (NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS, run_backend.py), as on 1.12.0''s busy gate PC, every theme'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-191-noplay.ps1'
        Steps    = 'movie'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo'; FAKESERVER_SILO = '{"playback": "nocompat"}'; NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS = '600' }
        Themes   = 'all'
        Sizes    = 'none'
        Minutes  = 8
        Fails173 = 'before 54ccb413 (1.9.1) an error after the backend''s opening state left the player page black, with no words and no Go back. Revert-run on 1.12.1 (5 Dec 2026: its release package and its own backend, with the slow samples, Drive-in): 5 of 13 checks failed, as 1.12.0''s gate did: the page showed the player''s bar for 2 s, then black, never the words, no Go back'
    }
    @{
        Id       = 'silo-noplay-limit'
        Class    = 6
        Owner    = 'silo'
        What     = 'then-191-noplay.ps1, Silo''s other refusal: Play on a film over the account''s stream limit (PlaybackInfo 400 PlaybackUnavailable): as silo-noplay (a waiting state, never black; the words within 8 s and staying; Go back; the title bar''s Nixie button leads Home), with the stream limit''s words and the same slow samples'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-191-noplay.ps1'
        Steps    = 'movie'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo'; FAKESERVER_SILO = '{"playback": "unavailable"}'; NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS = '600' }
        Themes   = @('Cinematic')
        Sizes    = 'none'
        Minutes  = 8
        Fails173 = 'not revert-run; as silo-noplay (54ccb413), with the stream limit''s words'
    }
    @{
        Id       = 'silo-cap'
        Class    = 4
        Owner    = 'silo'
        What     = 'Silo''s 1,000-row cap with a 2,500-film library: the index''s pages of every library lie end to end (no hole, no title read twice, none over the cap), the big library read past the cap page after page, the index holds every film and show the server has; Libraries > Archive, End takes the keyboard to its last title by name, in view'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-silo-cap.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo'; FAKESERVER_BIG_LIBRARY = '2500' }
        Themes   = @('Editorial')
        Sizes    = 'none'
        Minutes  = 10
        Fails173 = 'no build has read with a hole at Silo''s cap of 1,000 (the index''s and the library page''s pages are 1,000 or fewer; 2b50fe3d reads on after a short page): it guards a page size raised past the cap, and a read with no Limit (Silo answers 24 rows)'
    }
    @{
        Id       = 'silo-play'
        Class    = 6
        Owner    = 'silo'
        What     = 'then-191-silo-live.ps1 as it is, on the fake: Play on a Silo film shows the video, Playing and progress reported by the backend only (none refused), a seek, the Back key leaves with one Stopped by the backend, and Home then lists the film (Continue watching from Silo''s resume)'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-191-silo-live.ps1'
        Steps    = 'movie'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo' }
        Themes   = @('Cinematic')
        Sizes    = 'none'
        Minutes  = 10
        Fails173 = 'not revert-run; 1.9.1''s Silo sweep check (the QA server), on the fake here'
    }
    @{
        Id       = 'silo-refresh'
        Class    = 8
        Owner    = 'silo'
        What     = 'then-191-silo-r.ps1 as it is, on the fake (Silo ignores MinDateLastSaved): after Home has settled the index, R twice, and the second costs no more index reads than the first'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-191-silo-r.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo' }
        Themes   = @('Classic')
        Sizes    = 'none'
        Minutes  = 8
        Fails173 = 'not revert-run; 1.9.1''s Silo sweep check (the QA server), on the fake here'
    }
    @{
        Id       = 'silo-next'
        Class    = 6
        Owner    = 'silo'
        What     = 'then-191-silo-next.ps1 as it is, on the fake: Season 1''s Play, the Next media key starts the second episode, each start reports Playing by the backend only, no PlaybackInfo or report refused'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-191-silo-next.ps1'
        Steps    = 'series'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo' }
        Themes   = @('DriveIn')
        Sizes    = 'none'
        Minutes  = 10
        Fails173 = 'not revert-run; 1.9.1''s Silo sweep check (the QA server), on the fake here'
    }
    @{
        Id       = 'silo-noplay-next'
        Class    = 6
        Owner    = 'silo'
        What     = 'then-1122-noplay-next.ps1 (1.12.2, the play stream''s review, Major 1): Season 1''s Play, the first episode plays; then every PlaybackInfo is refused (no version) and the Next media key starts the second episode, which fails before any "opening" of it (the slow samples): the words with Go back within 8 s, never a black page, the keyboard on Go back, still there 10 s later (past the old 8-second notice), Go back returns to the show''s page'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-1122-noplay-next.ps1'
        Steps    = 'series'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ NIXIE_FAKE_PROFILE = 'silo'; NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS = '600' }
        Themes   = @('DriveIn')
        Sizes    = 'none'
        Minutes  = 10
        Fails173 = 'revert-run on 1.12.1 (5 Dec 2026: its release app with the 1.12.2 backend, which sends no "opening" after a start''s error, and the slow samples, Drive-in): 4 of 14 checks failed: the error only as the 8-second notice over the player''s bar, then black with no words and no Go back, the keyboard on nothing'
    }
) }
