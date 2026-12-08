# The basics gate (1.12.3 small): an installer closing Nixie during a paused episode. Restart Manager sends WM_QUERYENDSESSION
# and WM_ENDSESSION with ENDSESSION_CLOSEAPP, ends no session, and waits for the app to close itself. 1.12.2 ran the stop
# (the place kept) but stayed open, black, until Restart Manager ended it. The harness plays Restart Manager: both messages,
# 15 s for Nixie to close, then each process of the copy still running ended. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'installer-close'; Class = 8; Owner = 'small1123'
        What = 'An episode paused, then an installer closing Nixie (Restart Manager): Nixie lets it close when asked, answers within 5 s, closes by itself with every process of the copy within 15 s, and the server has one Stopped, from the backend, at the paused spot; started again, Home, still signed in, Continue watching shows the episode and Resume goes on from that spot'
        Kind = 'then'; Then = 'tools\gate\checks\6-playback.ps1'; Steps = 'wait:1'
        Env = @{ G4_PARTS = 'closeapp' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 6
        Fails173 = 'new in 1.12.3 (the small stream): this branch with App''s closeApp line out failed on 2026-12-08 (Nixie still running 15 s after the close, ended by the harness: 2 rows); with it, 22/22, closed in 666 ms'
    }
) }
