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
    # A Home row that fails alone (QOL pass 2, item 20): the fake answers 500 to Documentaries' "New in" read from the start (its
    # view id's first 8 characters in the query), so nothing is saved for it. Mouse, keyboard and gamepad over the four themes, each
    # input both first (the server still failing) and second (it answers): tools\gate\checks\4-home-row-retry.ps1. Dev: a click is
    # the dev build's pointer hook.
    @{
        Id = 'home-row-retry'; Class = 4; Owner = 'small1123'
        What = 'A Home row that fails alone keeps its place: its title, "Nixie couldn''t load this row just now." and Try again (Narrator: "Try again: New in Documentaries"), drawn apart, the other rows loaded; Try again clicked while the server still fails: one request, the line again, still Home; once it answers, Down from the row above stops at Try again (not the row past it) and Enter: one request, the line gone, the row''s cards under its title, the keyboard on its first card, still Home'
        Kind = 'then'; Then = 'tools\gate\checks\4-home-row-retry.ps1'; Steps = 'wait:1'
        Env = @{ GATE_RETRY_FIRST = 'mouse'; GATE_RETRY_KEYS = 'arrows' }
        RunArgs = @{ LatencyRule = '/Items/Latest\?.*parentid=4443d2c9=status:500' }
        Themes = @('Classic', 'Editorial'); Sizes = 'none'; Dev = $true; Minutes = 5
        Fails173 = 'new in 1.12.3 (the small stream): with HomeViewModel''s failed-row path reverted to 1.12.2''s (the row taken off the page) it failed on 2026-12-08 (no title, line or Try again drawn); before the hand-on fix the keyboard went to the next row''s See all (Classic, Editorial), and in Editorial to the row''s own See all before RowRetryLine looked inside the shelf; with all of it, 12/12 in each theme'
    }
    @{
        Id = 'home-row-retry-keys'; Class = 4; Owner = 'small1123'
        What = 'home-row-retry with the inputs the other way and the gamepad: D-pad down from the row above stops at Try again and A presses it while the server still fails: one request, the line and Try again again, still Home; D-pad up goes to the row above and down comes back; once it answers, Try again clicked: one request, the line gone, the row''s cards under its title, still Home'
        Kind = 'then'; Then = 'tools\gate\checks\4-home-row-retry.ps1'; Steps = 'wait:1'
        Env = @{ GATE_RETRY_FIRST = 'keyboard'; GATE_RETRY_KEYS = 'gamepad' }
        RunArgs = @{ LatencyRule = '/Items/Latest\?.*parentid=4443d2c9=status:500' }
        Themes = @('DriveIn', 'Cinematic'); Sizes = 'none'; Dev = $true; Minutes = 5
        Fails173 = 'new in 1.12.3 (the small stream): as home-row-retry; with ShelfRow.NextStop''s lines left out it failed on 2026-12-08 (Drive-in: D-pad down went past the line to the row below); with it, 12/12 in each theme'
    }
) }
