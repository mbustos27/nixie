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
) }
