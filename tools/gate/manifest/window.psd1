# The basics gate, Nixie 1.12.3's window checks (wip/1122-window, Part 2a; the owner, 2026-12-06: "there are just issues in
# windowed mode sometimes so we need to test more for that"). One script, tools\gate\checks\8-window.ps1, its parts by G4_PARTS.
# Its own file, so no other stream writes it. The pattern: tools\gate\README.md. Snap rectangles are Windows' own, set with
# SetWindowPos; a DPI change can't be made off-screen (a hand check on a PC with a 100 % and a 150 % monitor).
@{ Checks = @(
    @{
        Id       = 'window-restart'
        Class    = 8
        Owner    = 'window'
        What     = 'closed and started again, the window opens as it was: a normal 1280 x 760 and a 900 x 600 window and the left half''s snap rectangle at the same place to the pixel, not maximised; maximised on its monitor (and Restore then gives the window before maximising); minimised from a normal window or from maximised opens as that window, never minimised; closed in full screen opens as the window before it; on the other monitor, normal and maximised, when there is one; with its saved monitor gone and its place off every screen, on the main monitor inside its work area at its size'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'restart' }
        Themes   = @('Classic')
        Sizes    = 'none'   # it sizes the window itself
        Dev      = $true    # the player's keys and the pointer hook (full screen at the close)
        Minutes  = 10
        Fails173 = '1.12.2 and 862d5846 (the hunt, W-M1): opens maximised on the main monitor every time (ActivationService''s Maximize; WinUIEx''s PersistenceId keeps nothing unpackaged); the revert check: wip/1122-window with ShowMainWindow''s Maximize back and WindowPlacementKeeper''s Open, Follow and SaveNow out'
    }
    @{
        Id       = 'window-fullscreen'
        Class    = 6
        Owner    = 'window'
        What     = 'full screen and back by F, Esc, F11, a double click and the button, from maximised, a normal 1280 x 720 window, the left half''s and the bottom-right quarter''s snap rectangles, through a minimise while full screen, and on the other monitor (normal and maximised): the very same rectangle (0 px), maximised state and monitor'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'fullscreen' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the double click, the button)
        Minutes  = 8
        Fails173 = '862d5846 (the hunt, W-m1): the left half''s snap rectangle (-7,0) comes back at 0,0, the bottom-right quarter 7 px up and left, over its neighbours; the revert check: wip/1122-window with WindowPlacementKeeper''s put-back after full screen out'
    }
    @{
        Id       = 'window-minsize'
        Class    = 6
        Owner    = 'window'
        What     = 'the window takes a quarter snap of a 1080p screen at 125 % (779 x 418 view pixels, at 96 dpi here) and stops at its minimum, 500 x 400; at both, in the player, its Back sits above the seek bar and Play/Pause, all inside the window'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'minsize' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the keyboard on the player)
        Minutes  = 5
        Fails173 = '862d5846 (the hunt, W-m3): MinHeight 500 view pixels: asked for 779 x 418, the window is 779 x 500 (625 pixels at 125 %, taller than the quarter''s 516); the revert check: MainWindow.xaml''s MinHeight back to 500'
    }
    @{
        Id       = 'window-edges'
        Class    = 4
        Owner    = 'window'
        What     = 'at 1280 x 720, 640 x 520 and 779 x 418, in the player and on Settings, and on the other monitor when there is one: every edge and corner resizes (WM_NCHITTEST, the top edge over the tabs, search and account too), the top bar''s blank drags, its tabs, search and account click, and the player''s band drags; after a move to a monitor with other scaling it is a hand check (the display''s settings are never changed)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'edges' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the keyboard on the player)
        Minutes  = 6
        Fails173 = 'none off-screen (the hunt, W-M4, reasoned: both monitors here are 96 dpi): a guard for the click-through areas, which a DPI change now sets again (ScaleWatch; WindowKeptTests fails without it)'
    }
    @{
        Id       = 'window-bars'
        Class    = 6
        Owner    = 'window'
        What     = 'the player''s bars, maximised (nothing in More) and at 1280 x 720, 1100 x 700, the left half and the bottom-right quarter (snap rectangles), 800 x 600, 640 x 520, 500 x 500 and 500 x 400: Back, the seek bar, the volume, Play/Pause and Full screen always there; every control inside the window, no two overlapping, each the control hit at its own centre (not clipped, not under another: Cinematic''s tabs never over Back); the seek bar 120 px or more; every action (Skip parts, Chapters, Speed, Quality, Audio and subtitles, Previous and Next, the 10-second buttons) on the bar or in More; More''s Speed opens the speed menu and nothing else happens'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'bars' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the bars up, More''s clicks)
        Minutes  = 7
        Fails173 = '862d5846 (the hunt, W-M2): no narrow layout: at the half and quarter snaps Skip parts is gone in Drive-in and Cinematic, from 800 px Chapters, Speed and Quality go, at 500 px Drive-in has no seek bar and Cinematic no volume or full screen, its tabs over Back; the revert check: wip/1122-window with the fold (FoldMask) never set'
    }
    @{
        Id       = 'window-gamepad'
        Class    = 6
        Owner    = 'window'
        What     = 'in the player at 960 x 600 with a gamepad alone: from the player the D-pad shows the bars with the keyboard on Play/Pause (no seek); the D-pad walks the bar to Full screen, back to the volume and up to the player''s Back, and down again, never seeking; A on Forward 10 seconds presses it (not play and pause); LB and RB seek 10 s, LT and RT the volume; "Skip this every episode?" is reached by Up and answered by A; at 640 x 520 A on More opens its menu and B closes it only, and with F1''s sheet open (windowed and full screen) B closes the sheet only: never full screen ended or the player left under them; B leaves full screen as Esc; B takes the keyboard off the bars and hides them, the next B shows them, the third leaves the player (the season page back)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'gamepad' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the keyboard on the player)
        Minutes  = 7
        Fails173 = '862d5846 (the hunt, W-M3): the D-pad seeks and changes the volume, the keyboard never leaves Play/Pause, A plays and pauses, B neither leaves full screen nor the player, "Skip this every episode?" out of reach; the revert check: wip/1122-window with MpvPlayerKeys'' bar step and VideoPlayerPage''s OnGamepadB out; dc08052c (the review of wip/1122-window): B under F1''s sheet ends full screen, or leaves the player with the sheet up; the second B off the bars leaves the player'
    }
    @{
        Id       = 'window-pages'
        Class    = 5
        Owner    = 'window'
        What     = 'the season page, the film page, Home, a library and Settings at 1280 x 720, the left half, the bottom-right quarter, 500 x 500 and the minimum, 500 x 400 (scrolled top to bottom there): the season page''s Play and season picker; the film page''s Audio and Subtitle choosers (and Editorial''s Trailer, Watched, Favourite and More) inside the window''s width; Home''s hero pager clear of its buttons; a library''s Sort, its direction, Filter and View all shown, inside and apart; every control on Settings inside the window''s width; the title bar''s account button inside on each'
        Kind     = 'then'
        Then     = 'tools\gate\checks\8-window.ps1'
        Steps    = 'season,play'
        SignIn   = 'quickconnect'
        Settings = @()
        Env      = @{ G4_PARTS = 'pages' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the player's keys (out of it to the pages)
        Minutes  = 9
        Fails173 = '862d5846 (the hunt, W-m2): at 500 x 500 the choosers end past the window''s edge (MinWidth 360), Home''s pager lies over More info (Classic, Drive-in, Cinematic), a library''s Filter is cut and View gone (Classic, Drive-in, Editorial), Editorial''s film page hides Watched, Favourite and More'
    }
) }
