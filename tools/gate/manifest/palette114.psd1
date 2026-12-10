# The basics gate (Nixie 1.14), the palette stream's checks (wip/114-palette): Settings > Appearance > Palette, each of a theme's
# four palettes as drawn on Settings, Home, a title page and the player bar, in all four themes. The pattern: tools\gate\README.md.
# Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'palette114'
        Class    = 7
        Owner    = 'palette114'
        What     = 'a new install shows the theme''s four palettes with its own first and picked; each other palette, picked in Settings, is shown selected and saved for the theme, and Settings, Home and the series page lose the theme''s own ground for one in the palette''s tone (a gray one for OLED black, Noir and Graphite) with the Palette heading at 4.5:1 or more as drawn, while the player bar''s Play/Pause keeps its exact fill (the player stays as it is); the theme''s own picked again puts every page''s ground back exactly; the arrows move between the chips without picking and Space picks; the pick survives a restart, drawn as before; a live Light/Dark switch draws the palette''s other side with the heading readable; Find a setting "palette" keeps the chips and hides the rest'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-114-palette.ps1'
        Steps    = 'home'
        Env      = @{ NIXIE_THEME = 'Dark'; PALETTE_SWITCH = '0' }
        Themes   = 'all'
        Sizes    = 'none'
        Dev      = $true    # the pointer hook (the window's Light/Dark switch, HarnessPointer kind 14)
        Minutes  = 25
        Fails173 = '1.13.0 has no Palette list in Settings: the first row throws ("no ''Palette'' list in Settings")'
    }
) }
