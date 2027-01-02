# The basics gate (Nixie 1.26, the Watch together lock): a film two friends agreed to watch only together. Play outside a party shows the panel and asks the
# server nothing; in the party it plays; the friend leaving stops it; ending takes both. The same relay and friend as watch123 (needs Node, npm ci in
# tools\friend-inbox, and the Core tests built).
@{
    Checks = @(
        @{
            Id       = 'lock126'
            Class    = 4
            Owner    = 'lock126'
            What     = 'Watched only together: a friend''s question waits on the Friends page and Yes locks the film for both; Play outside a party starts nothing and shows the panel with the keyboard on Invite; Invite and the friend''s Join start it; the friend leaving pauses it and nothing under the panel starts it again; once both end it, it plays alone'
            Kind     = 'script'
            Script   = 'tools\ui-harness\watchflow\run.ps1'
            Args     = @{ Then = 'then-126-lock.ps1' }
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 5
            Fails173 = 'new in 1.26 (the Watch together lock)'
        }
    )
}
