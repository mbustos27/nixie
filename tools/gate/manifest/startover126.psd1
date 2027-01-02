# The basics gate (Nixie 1.26, Start over): a whole show or one season started over for a rewatch, with its Undo. The job's script is
# checks\5-startover126.ps1. Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id = 'startover126'; Class = 5; Owner = 'startover126'
        What = 'Start over on a show''s page and in a season''s menu: it asks first and a No sends nothing; every episode is unwatched with no resume point; Play goes to the first episode; Undo is there for its 30 s, in the notice and the menu, and puts each episode back as it was; closed in the middle of an Undo, the next start finishes it'
        Kind = 'then'; Then = 'tools\gate\checks\5-startover126.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ }
        Themes = 'all'; Sizes = 'none'; Minutes = 8
        Fails173 = 'new in 1.26: no Start over before it'
    }
) }
