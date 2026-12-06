# The basics gate (Nixie 1.12, "Silo extras", stream B8): Home's "Hide show from Continue watching and Next up" on a native Silo server,
# against the fake server's silo-native profile only (never a real server, never the local Silo QA server: that one has its opt-in live
# check, ui\FluentFin.Core.Tests\LiveSiloHideTests.cs). The job's case is in checks\8-silo111-native.ps1 ('hide'); it ends with the
# zero-Jellyfin check, as every silo111 job. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'silo112-hide'; Class = 3; Owner = 'silo112-hide'
        What = 'In every theme, on a Next up entry and then on a Continue watching one (a card, DriveIn''s sign entry, Editorial''s Up next line), the menu key: "Hide show from Continue watching and Next up" with its help text (until watched again; a connected watch service may be told it was dropped); chosen: the show leaves Home at once with the notice "<show> is hidden from Continue watching and Next up until you watch it again. If a watch service is connected, Silo may tell it you dropped the show.", one native dismissal PUT on the row''s surface, nothing else written, the keyboard kept on Home''s entries, no page opened; Undo (Enter with the keyboard on it, then a click) puts the entry back with one DELETE, the keyboard back on it after the Enter; 1.12 (the 1.12 bug hunt): hidden again, the gamepad only: X (Y until 1.12.2, which made Y search) with the keyboard where the hide left it puts it back (one DELETE, the keyboard on the show''s entry); hidden again, D-pad Down a press at a time reaches the notice''s Undo, D-pad Up goes back to the bottom row, Down goes straight to it again, and A puts it back (one DELETE, the keyboard on the show''s entry); two notices (the hide, then a film taken off the watchlist from Home''s "Your watchlist" row): the window''s above Home''s, texts and Undo buttons not overlapping, Ctrl+Z undoes the watchlist''s (one PUT, no dismissal request), then X the hide''s (one DELETE); no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; GATE_SILO111 = 'hide' }
        Themes = @('Classic', 'DriveIn', 'Cinematic', 'Editorial'); Sizes = 'none'; Minutes = 12
        Fails173 = 'not revert-run on an older build: 1.11.2 has no such entry (the menu check fails, naming it)'
    }
) }
