# The basics gate (Nixie 1.18, Mini player and chapters). Against the fake server only. The window as a small always-on-top player:
# the way in by P right after the play step (keyboard first) and by the button (mouse first), every way out (Esc, P, Back to full,
# Close, F, the page leaving), P pressed fast, the video playing on; the chapters on Editorial's paused column and Drive-in's bulbs,
# with a 24-chapter item. The scripts are ui-harness\offscreen\then-118-mini.ps1 and then-118-chapters.ps1.
@{ Checks = @(
    @{
        Id = 'mini-player'; Class = 6; Owner = 'mini118'
        What = 'P (keyboard first) and the Mini player button (mouse first) make the window a small always-on-top 16:9 player with Play/Pause, Seek, Back to full and Close inside it and the full bars gone; the video plays on; Esc, P, Back to full, F and Close each put the window back at its exact rectangle; P pressed three times quickly ends on, once more ends off'
        Kind = 'then'; Then = 'tools\gate\checks\6-mini118.ps1'; Steps = 'season,play'; Settings = @()
        Themes = 'all'; Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'new in 1.18: the base build has no Mini player button, so the first check fails'
    }
    @{
        Id = 'chapters-column'; Class = 6; Owner = 'mini118'
        What = 'Editorial''s paused chapter column lists the chapters (the one playing named so for Narrator), a click seeks and the video stays paused, Space plays and the keyboard is not left in the hidden column; with 24 chapters it scrolls, stays clear of the bars and its last chapter is reachable by keyboard'
        Kind = 'then'; Then = 'tools\gate\checks\6-chapters118.ps1'; Steps = 'season,play'; Settings = @()
        Env = @{ FAKE_CHAPTERS = '24' }
        Themes = @('Editorial', 'DriveIn'); Sizes = 'none'; Dev = $true; Minutes = 12
        Fails173 = 'new in 1.18: the base build has no chapter column or bulbs'
    }
    @{
        Id = 'silo-chapters'; Class = 6; Owner = 'mini118'
        What = 'On a native Silo sign-in (the fake''s silo-native profile), the episode''s chapters from Silo''s version reach the player: the bar''s Chapters button counts them, Editorial''s paused column lists them and a click seeks'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\6-silo-chapters118.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes = @('Editorial', 'DriveIn'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'new in 1.18: the base build has no chapter column'
    }
) }
