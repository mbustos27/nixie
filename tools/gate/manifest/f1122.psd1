# The basics gate, Nixie 1.12.2's focusclick checks (wip/1122-focusclick). Class 6: the player's controls with another window
# in front. The owner (2026-12-06): "lets work on pausing from out of focus like clicking into on the pause button". The
# pattern: tools\gate\README.md.
@{ Checks = @(
    @{
        Id       = 'focus-click'
        Class    = 6
        Owner    = 'focusclick'
        What     = 'with another window in front, the cursor coming over the player shows the bars (taking no focus) and one click works: Pause with the bars faded and Play with them up reach the bridge (toggle_pause); the seek bar seeks, Next starts the next episode, the volume opens, full screen goes full screen, none of them pausing; a click on the video pauses and a double click is full screen with the play state kept; after each click Nixie is in front with the keyboard; a cursor over the other window where it covers the player wakes nothing'
        Kind     = 'then'
        Then     = 'tools\gate\checks\6-focus-click.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true   # the pointer hook's clicks and its cursor (kind 11)
        Minutes  = 12
        Fails173 = '1.12.1 (the bars woke for the cursor only with Nixie in front): with the fix reverted (the wake asking InFront again; since the review, MpvPlayerControls.CursorWakesNow, whose unit tests fail too), the bars stay hidden while the cursor comes over Nixie in the background, and the first click where Pause, the seek bar, Next, the volume or full screen shows lands on the video (Classic, 2026-12-06: 59 of 78; the bars never shown in 8 cases, and Pause, the seek bar, Next, the volume and full screen each reached the video, the last four pausing instead of their own action)'
    }
) }
