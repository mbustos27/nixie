# The basics gate (1.12.3 logs): Windows ending the session (a shutdown, a restart, a sign-out) during a paused episode. 1.12.2
# lost the place: Windows ended the backend before its Stopped, and the log said "[ERR] The mpv backend stopped unexpectedly"
# (exit code 0x40010004). The harness plays Windows: WM_QUERYENDSESSION and WM_ENDSESSION to Nixie's window, then each process
# of the copy ended with Windows' exit code. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'session-end'; Class = 8; Owner = 'logs1123'
        What = 'An episode paused, then Windows ending the session: Nixie lets it end when asked, holds the end under 5 s while the stop goes out, and once Windows ends every process of the copy the server has one Stopped, from the backend, at the paused spot; started again, Home, still signed in, Continue watching shows the episode and Resume goes on from that spot'
        Kind = 'then'; Then = 'tools\gate\checks\6-playback.ps1'; Steps = 'wait:1'
        Env = @{ G4_PARTS = 'sessionend' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'new in 1.12.3 (the logs stream): this branch with App''s SessionEndWatch.Start line out failed 19/20 on 2026-12-08, 0 Stopped (the place lost); with it, 20/20'
    }
) }
