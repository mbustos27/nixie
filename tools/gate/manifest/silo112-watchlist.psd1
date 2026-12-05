# The basics gate (Nixie 1.12, "Silo extras", stream B6): the Silo watchlist as the user sees it, against the fake server only (never a
# real server, never the local Silo QA server: that one has its opt-in live check, ui\FluentFin.Core.Tests\LiveSiloWatchlistTests.cs).
# One script, tools\ui-harness\offscreen\then-112-watchlist.ps1, run twice: on the silo-native profile (signed in natively by
# before-110-silo-native.ps1), and on a Jellyfin sign-in, where none of it may show. The Silo run goes through all four themes itself
# (Settings' tiles), so each entry is one run. Its own file, so no other stream writes it.
# 1.12 (B6's review, Major 3): tools\ui-harness\offscreen\then-112-agelimit.ps1, signed in as the fake's PG profile "Kids", its limits
# read, and then not readable. Classic only: the section is on the one Collection page every theme shares, and the row holds what
# Silo answers (the four themes' rows are B6's own entry below).
@{ Checks = @(
    @{
        Id = 'silo112-watchlist'; Class = 3; Owner = 'silo112-watchlist'
        What = 'On a native Silo sign-in: a film''s menu offers "Add to watchlist" (not Remove); picked, one PUT, the notice says so and the card''s name has the mark; the notice''s Undo pressed at once sends one DELETE, says "Undone." and the mark goes; added again, the library''s "On your watchlist only" filter shows that film alone and the "Added to watchlist" sort puts it first; Home''s row named exactly "Your watchlist" holds the film, marked, in Drive-in, Cinematic, Editorial and Classic; the row card''s "Remove from watchlist" sends one DELETE and the row goes; a live frame from Silo''s own app brings it back without a reload and takes it off again; the writes were PUT, DELETE, PUT, DELETE and nothing more'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-112-watchlist.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 12
        Fails173 = 'not revert-run on an older build: 1.11.2 has no watchlist (the menu check fails, naming "Add to watchlist"); the script''s first run found a title added while Home wasn''t shown never reaching a fresh saved Home''s row (fixed in 94b3c3b1)'
    }
    @{
        Id = 'silo112-watchlist-jellyfin'; Class = 3; Owner = 'silo112-watchlist'
        What = 'On a Jellyfin sign-in: no "Your watchlist" row on Home, no watchlist entry in a film''s menu, no "On your watchlist only" filter, no "Added to watchlist" sort, and no watchlist route asked'
        Kind = 'then'; Then = 'tools\ui-harness\offscreen\then-112-watchlist.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{}
        Themes = @('Classic'); Sizes = 'none'; Minutes = 8
        Fails173 = 'cannot fail on an older build (none of it is there either): it guards the Jellyfin path from the watchlist'
    }
    @{
        Id = 'silo112-watchlist-agelimit'; Class = 3; Owner = 'silo112-watchlist'
        What = 'Signed in natively as a PG profile ("Kids"; the fake hides what''s above PG from it by X-Profile-Id, as Silo does) whose watchlist holds films on both sides of PG: Home''s row named exactly "Your watchlist" holds those rated PG or under and nothing else; a trending collection''s page (Trakt''s list, with titles the library lacks) asks the server''s rules and the profile''s limits, then offers no "Not on this server" section and no title''s Add button; nothing is sent to, or read from, /api/v2/watchlist/titles'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-112-agelimit.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @('LookUpTrakt=true')
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_profiles": "kids", "native_watchlist_seed": 2}'; SN_PROFILE = 'Kids'; AL_LIMITS = 'read' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Dev = $true   # Trakt's list from the fake server (NIXIE_OUTSIDE_BASE): a dev build's
        Fails173 = 'not revert-run on an older build: 1.11.2 has no watchlist (the row check fails); with the hide on limits undone (WatchlistTitleRules.Limited always false) the section shows and its check fails'
    }
    @{
        Id = 'silo112-watchlist-agelimit-unread'; Class = 3; Owner = 'silo112-watchlist'
        What = 'The same PG profile with its limits not readable (GET /api/v2/profiles answers 503 from just after Home''s row is checked): the trending page asks and is refused, offers no "Not on this server" section and sends nothing to /api/v2/watchlist/titles; a film rated PG or under, put on in Silo''s own app, reaches Home''s row, read again under the refusal, still with nothing above PG'
        Kind = 'then'; Before = 'tools\ui-harness\offscreen\before-110-silo-native.ps1'; Then = 'tools\ui-harness\offscreen\then-112-agelimit.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @('LookUpTrakt=true')
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_profiles": "kids", "native_watchlist_seed": 2}'; SN_PROFILE = 'Kids'; AL_LIMITS = 'refused' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Dev = $true   # Trakt's list from the fake server (NIXIE_OUTSIDE_BASE): a dev build's
        Fails173 = 'not revert-run on an older build: 1.11.2 has no watchlist; with limits that can''t be read counted as none, or the hide on limits undone, the section shows and its check fails'
    }
) }
