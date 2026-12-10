# The basics gate (Nixie 1.13), the brand stream's checks (wip/113-brand): Nixie's default accent is the logo's tube glow, and the
# tube inside the app follows the accent color (the window's icon, as Windows has it, and About's logo). The pattern:
# tools\gate\README.md. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'accent-brand'
        Class    = 2
        Owner    = 'brand113'
        What     = 'a new install shows the accent picker''s nine choices with Nixie (default) first and picked, and Play, the seek bar, the picked tab and the focused search box in Nixie''s fill (#FF801C, #A54D00 on light); the window''s big and small icons (WM_GETICON) and About''s logo glow in the choice after each pick (Nixie, Theme''s own, Teal, Theme''s own again exactly as before, Nixie again with the shipped icon) and after a restart (from the saved copy); in Cinematic, the cards'' progress bars leave the theme''s own pink (#F96985) under every other choice; a live Light/Dark switch shows the other side''s fill'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-113-accent.ps1'
        Steps    = 'home'
        Env      = @{ NIXIE_THEME = 'Dark'; ACCENT_SWATCH = 'Teal'; ACCENT_SWITCH = '0' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the window's Light/Dark switch, HarnessPointer kind 14)
        Minutes  = 15
        Fails173 = 'wip/113-brand''s first run: About''s logo rows failed in every case (Assets\Nixie-<size>.png were not copied beside Nixie.exe, so About''s icon was empty), until FluentFin.csproj copied them; its Cinematic shots then showed the cards'' progress bars still pink under Nixie and Teal (the copy of Cards.xaml in the app''s own resources was never recolored), until AccentTheme recolored it too; 1.13 before the brand stream: the start rows fail (Theme''s own picked, the tab pink) and the icon rows find no "[tube]" line'
    }
    @{
        Id       = 'settings-restart-brand'
        Class    = 7
        Owner    = 'brand113'
        What     = 'g4''s settings-restart in every theme, for the brand stream''s Settings page (About''s card now shows the tube): every switch, choice and number on Settings shows its new value at once and keeps it across a restart'
        Kind     = 'then'
        Then     = 'tools\gate\checks\7-settings.ps1'
        Steps    = 'wait:1'
        Env      = @{ G4_PARTS = 'updates,switches' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true
        Minutes  = 15
        Tier     = 'held'   # the same check as g4's settings-restart (Drive-in): run by name when Settings changes in every theme
        Fails173 = 'as g4''s settings-restart'
    }
) }
