# The basics gate (Nixie 1.14.3, wip/1143-libflow): a big library loads smoothly. In 1.14.1 every page of a big library re-flowed
# every title into the Editorial grid's lines on the window's thread (and compared each line with the last): a Silo library of
# 10,500 shows held the window up to 1.2 s at a time while it loaded, and the working set climbed 1.7 to 3.1 GB
# (tools\gate\checks\4-libflow.ps1). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'libflow'
        Class    = 4
        Owner    = 'libflow1143'
        What     = 'the Archive of 20,000 titles opened in Editorial: while every page comes in after the first screen (1,000 a page), the window never holds over 200 ms (a WM_NULL round trip every 15 ms) and FreezeWatch says no hitch; the first screen holds it at most 1 s; the working set grows at most 25 MB per 1,000 titles (a guard: 18.5 before the fix, 14.4 after)'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '20000'; LF_MAX_MS = '200'; LF_MB_PER_K = '25' }
        Themes   = @('Editorial')   # the page that re-flowed every title; the other themes' grids take a page's titles as they come
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 10
        Fails173 = 'run on 1.14.2''s 78e02042 (a Debug build, this PC, 2026-12-10): while the 20,000 loaded the window held 518 ms at most (7 holds over 100 ms, a [freeze] hitch at the last page), 18.5 MB per 1,000 titles; on this branch 122 ms at most (3 over 100 ms, none), 14.4 MB. The first screen (the page made and its first rows drawn) held 438 to 512 ms in both'
    }
) }
