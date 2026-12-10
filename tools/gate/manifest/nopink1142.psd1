# The basics gate (Nixie 1.14.2), the no-pink stream's check (wip/1142-pink): with the accent Nixie, no theme pink is left in the
# chrome of Home, a title page, the player and Settings, in each theme, dark, its own palette. The pattern: tools\gate\README.md.
# Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'accent-nopink'
        Class    = 7
        Owner    = 'nopink1142'
        What     = 'with the accent Nixie (a new install''s), dark, the theme''s own palette and black art: on Home, the series page, the player and Settings no pixel of the top bar and the rule under it, and no text''s glyphs (kickers, headings, numbers, highlights), is in the themes'' own accent hue (OKLCH 330-35, chroma 0.06+, lightness 0.35+); the whole page holds at most 60 pixels of hue 330-28 (a page''s blends of the orange over the plum ground reach 33-38) outside the pickers'' pictures (the horizon line, the arc, the hills), but Drive-in''s Home, where (1.14.3) of the lit colored pixels at most 10% are in hue 330-28 (its sun, stars and sparkles) and half at least within 15 degrees of the accent''s (its sky, hills and lot)'
        Kind     = 'then'
        Then     = 'tools\ui-harness\offscreen\then-1142-nopink.ps1'
        Steps    = 'home'
        Env      = @{ NIXIE_THEME = 'Dark'; FAKESERVER_ART = 'black' }
        Themes   = 'all'
        Sizes    = 'none'
        Minutes  = 12
        Fails173 = '1.14.1 (main 39ec43b8): Editorial''s sunset rule under the top bar, TONIGHT, the 01/02/03 numbers and "min left" in rose, Cinematic''s horizon and kickers, Drive-in''s kickers, Classic''s hills (the hunt''s batch 1, docs\bughunt\1142-pink.md; 1.14.2 (78e02042): Drive-in''s sky, hills and lot (96% of Home''s lit colored pixels in hue 330-28))'
    }
) }
