# The basics gate (Nixie 1.13, stream silo2): more of Silo's own features as the user sees them, against the fake server only (never a
# real server, never the local Silo QA server: that one has its opt-in live check, ui\FluentFin.Core.Tests\LiveSiloUsedMoreTests.cs).
# One script, tools\ui-harness\offscreen\then-113-silo2.ps1, run twice: on the silo-native profile (signed in natively by
# before-110-silo-native.ps1) with a profile layout that places Popular and hides the watchlist, and on a Jellyfin sign-in, where none
# of it may show. The Silo run goes through all four themes itself (Settings' tiles), so each entry is one run. Its own file, so no
# other stream writes it.
@{ Checks = @(
    @{
        Id = 'silo2113-home'; Class = 3; Owner = 'silo2113'
        What = 'On a native Silo sign-in whose profile places Popular and hides the watchlist on Silo: Home has rows named exactly "Watch tonight", "Popular" and "Recently added", each with cards, and no "Your watchlist" row though the watchlist holds titles, in Drive-in, Cinematic, Editorial and Classic; Popular''s first card''s "Not interested" sends one PUT and the title leaves every Silo row at once; Account > "Watch history" opens a page of the profile''s titles with no top-bar section lit (not Home); a card''s "Remove from watch history" asks first, Cancel sends nothing, Remove sends one POST and the card leaves; Back returns to Home with Home lit; a library card has no such entry'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-113-silo2.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_sections": "continue_watching,trending_on_server,recently_added:movie,recently_added:series,watchlist!", "native_watchlist_seed": 2}' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 12
        Fails173 = 'not revert-run on an older build: 1.12.5 has none of Silo''s rows (the first row check fails, naming "Watch tonight") and no Watch history'
    }
    @{
        Id = 'silo2113-jellyfin'; Class = 3; Owner = 'silo2113'
        What = 'On a Jellyfin sign-in: no "Watch tonight", "Popular" or "Recently added" row from Silo on Home, no "FROM SILO" caption, no "Watch history" in the Account menu, and nothing asked of Silo''s rows, history, audio-prefs or title-allowances routes'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-113-silo2.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = @('Classic'); Sizes = 'none'; Minutes = 8
        Fails173 = 'cannot fail on an older build (none of it is there either): it guards the Jellyfin path from 1.13''s Silo features'
    }
) }
