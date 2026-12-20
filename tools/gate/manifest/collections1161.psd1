# The basics gate (Nixie 1.16.1, Collections' first read): the server's collections shown before Tonight's pick arrives stay where they are
# when it does, and the "Collections" heading is not cut under the top bar. Fake server only (box sets, 25,000 titles), Classic (one page
# serves every theme). The job's script is checks\4-collections1161.ps1.
@{ Checks = @(
    @{
        Id = 'collections1161'; Class = 4; Owner = 'collections1161'
        What = 'Collections'' first read on a 25,000-title library: the heading is whole under the top bar throughout, and the first server collection the user sees does not move when Tonight''s pick arrives (its space is kept)'
        Kind = 'then'; Then = 'tools\gate\checks\4-collections1161.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ FAKESERVER_COLLECTIONS = '1'; FAKESERVER_BIG_LIBRARY = '25000' }
        Themes = @('Classic'); Sizes = 'none'; Dev = $true; Minutes = 8
        Fails173 = 'not revert-run on an older build: before 1.16 there is no pick, so the arrival check fails; on the 1.16 build the shift and the cut heading fail (see the 1.16.1 gate result)'
    }
) }
