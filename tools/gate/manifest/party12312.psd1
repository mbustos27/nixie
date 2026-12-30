# The basics gate (Nixie 1.23.12, Watch together): a party between two real copies of Nixie on this PC, each with its own data folder and fake server, over a
# relay on this PC. Before it, a friend who joined with no title saw nothing on any page, and nothing opened when the other one started a film.
# Needs Node and npm ci in tools\friend-inbox. Two copies of Nixie at once: about twice a run's memory.
@{
    Checks = @(
        @{
            Id       = 'party12312'
            Class    = 4
            Owner    = 'party12312'
            What     = 'A watch party between two copies of Nixie: Join shows the party bar at once on any page; a film or an episode the one starts, the other''s Nixie starts by itself in step, with its window behind or minimized; the next episode follows; either one pauses, plays and seeks; Back out of the player keeps the party and the bar brings the person back; Leave says why on both sides; whoever starts first leads; a title that is not in the library is said without its name'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchparty\run.ps1'
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 12
            Fails173 = 'new in 1.23.12: before it, no page shows a party and nothing starts by itself'
        }
        @{
            Id       = 'party12312-silo'
            Class    = 4
            Owner    = 'party12312'
            What     = 'The same story with both copies signed in to a Silo server''s own API: the look-up over the native library and its age limits, the start, the reports'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchparty\run.ps1'
            Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native' }
            Themes   = @('Classic')
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 14
            Fails173 = 'new'
        }
        @{
            Id       = 'party12312-silo-address'
            Class    = 4
            Owner    = 'party12312'
            What     = 'Both at a Silo server''s Jellyfin address with no Silo sign-in: the bar says what is needed and names nothing; the same title opened by hand goes together'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchparty\run.ps1'
            Env      = @{ NIXIE_FAKE_PROFILE = 'silo' }
            Themes   = @('Editorial')
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 10
            Fails173 = 'before the fix: "tries again by itself", for ever'
        }
        @{
            Id       = 'party12312-silo-too'
            Class    = 4
            Owner    = 'party12312'
            What     = 'At a Silo server''s Jellyfin address, B signs in to Silo too during the party, from Settings: the film the bar waited for starts by itself; then the whole story'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchparty\run.ps1'
            Env      = @{ NIXIE_FAKE_PROFILE = 'silo-native'; NIXIE_PARTY_SILO_TOO = '1' }
            Themes   = @('DriveIn')
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 14
            Fails173 = 'new'
        }
        @{
            Id       = 'party12312-direct'
            Class    = 4
            Owner    = 'party12312'
            What     = 'The same story over a direct link'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchparty\run.ps1'
            Env      = @{ NIXIE_PARTY_DIRECT = '1' }
            Themes   = @('Cinematic')
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 12
            Fails173 = 'as party12312'
        }
        @{
            Id       = 'party12312-cases'
            Class    = 4
            Owner    = 'party12312'
            What     = 'Skip by the one who follows, a leader who closes at 1.5x, a stream that stops, the watch screen open as the film comes, the question in the player reached by Tab, Back while loading, Leave before the film opens'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchparty\run.ps1'
            Env      = @{ NIXIE_PARTY_PART = 'cases' }
            Themes   = @('Classic')
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 14
            Fails173 = 'new'
        }
    )
}
