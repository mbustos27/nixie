# The basics gate (Nixie 1.14.3, wip/1143-libflow): a big library loads smoothly. In 1.14.1 every page of a big library re-flowed
# every title into the Editorial grid's lines on the window's thread (and compared each line with the last): a Silo library of
# 10,500 shows held the window up to 1.2 s at a time while it loaded, and the working set climbed 1.7 to 3.1 GB
# (tools\gate\checks\4-libflow.ps1). Its own file, so no other stream writes it.
@{ Checks = @(
    @{
        Id       = 'libflow'
        Class    = 4
        Owner    = 'libflow1143'
        What     = 'the Archive of 20,000 titles opened in Editorial: while every page comes in (1,000 a page), the window never holds over 200 ms (a WM_NULL round trip every 15 ms), no [freeze] line, and the working set grows little per 1,000 titles'
        Kind     = 'then'
        Then     = 'tools\gate\checks\4-libflow.ps1'
        Steps    = 'wait:1'
        SignIn   = 'quickconnect'
        Settings = @('DetailedLogs=true')
        Env      = @{ FAKESERVER_BIG_LIBRARY = '20000'; LF_MAX_MS = '200'; LF_MB_PER_K = '15' }
        Themes   = @('Editorial')   # the page that re-flowed every title; the other themes' grids take a page's titles as they come
        Sizes    = 'none'
        Dev      = $false
        Minutes  = 10
        Fails173 = 'fill in: before (78e02042) and after'
    }
) }
