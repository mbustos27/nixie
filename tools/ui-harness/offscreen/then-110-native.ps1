# Nixie 1.10 (silo, B0/B1): Silo's native catalog in the library index at the owner's scale, against the fake server's silo-native
# profile. Run with the -Before script that signs in at Silo's own address with "Remember me" (both sessions kept):
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_BIG_LIBRARY='152800'; $env:FAKESERVER_BIG_SHOWS='37700'
#   $env:FAKESERVER_COLLECTIONS='1'; $env:FAKESERVER_FRANCHISES190='1'
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-110-native.ps1
# Checks:
#   1. the native session is kept on this PC as the Jellyfin token is (DPAPI-protected in the settings, never in the clear);
#   2. the index's whole read, then Silo's whole native read behind it: one page per 200 titles of the catalog (a few tries more at
#      most), box sets within the day's lookups, no busy answer (429/503) from either side;
#   3. a relaunch on the same data folder: the native session is used again with no new sign-in, and no whole native read comes (at
#      most once a day per server and user); what it reads of the catalog (what was added) stays within its caps (10 pages);
#   4. the Collections page at that size: then-190-scroll.ps1's full scrolls (SN_SCROLL=0 skips them), with SC_BUDGET_MS from the
#      environment (the brief's bar: no frame over 50 ms; that script's default, 2 s of them, is the 190 gate's).
# Durations and counts only. Dot-sourced by drive.ps1: every name here starts with sn / Sn. ASCII only.
function Sn-Lines([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content $_.FullName -ErrorAction SilentlyContinue | ForEach-Object { $_ -replace ' \{[\w.-]+ t\d+\}$', '' } | Where-Object { $_ -match $Pattern }
        })
}
function Sn-At([string]$Line) {
    try { [DateTimeOffset]::ParseExact($Line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture) } catch { [DateTimeOffset]::MinValue }
}
function Sn-Wait([string]$Pattern, [DateTimeOffset]$Since, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $l = @(Sn-Lines $Pattern | Where-Object { (Sn-At $_) -ge $Since })
        if ($l.Count -ge 1) { return $l }
        Start-Sleep -Milliseconds 1000
    }
    @(Sn-Lines $Pattern | Where-Object { (Sn-At $_) -ge $Since })
}
function Sn-Routes([double]$Since, [string]$Route) { @(Get-Requests $Since | Where-Object { $_.route -eq $Route }) }

$snIndexSeconds = if ($env:SC_INDEX_SECONDS) { [int]$env:SC_INDEX_SECONDS } else { 1800 }
$snSince = if ($script:snSignedInAt) { $script:snSignedInAt } else { 0 }
$snStart = [DateTimeOffset]::MinValue

# 1. kept as the Jellyfin token is
# 1.11 (S10): a native sign-in is the session itself ("the native session is the sign-in (kept on this PC)"); 1.10 kept it beside
# the layer's ("... kept beside the Jellyfin sign-in (on this PC ...)")
$snKept = Sn-Wait '\[silo\] the native session (is kept beside the Jellyfin sign-in|is the sign-in)' $snStart 60
Check 'silo-native: the native session is kept on this PC' (@($snKept | Where-Object { $_ -match 'on this PC' }).Count -ge 1) ($snKept | Select-Object -First 1)
$snSettings = Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw -Encoding utf8 | ConvertFrom-Json
$snUser = @(@($snSettings.Servers | Where-Object { $null -ne $_ })[0].Users | Where-Object { $_.Silo })[0]
$snBlob = if ($snUser) { [Convert]::FromBase64String([string]$snUser.Silo) } else { [byte[]]@() }
# a DPAPI blob begins 01 00 00 00 D0 8C 9D DF (its version and provider); the session's JSON in the clear would begin with '{'
$snDpapi = $snBlob.Length -gt 8 -and $snBlob[0] -eq 1 -and $snBlob[4] -eq 0xD0 -and $snBlob[5] -eq 0x8C -and $snBlob[6] -eq 0x9D -and $snBlob[7] -eq 0xDF
Check 'silo-native: the kept session is DPAPI-protected in the settings (never in the clear)' $snDpapi "$($snBlob.Length) bytes"
Check 'silo-native: the settings file holds no token in the clear' (-not ((Get-Content -LiteralPath (Join-Path $DataDir 'LocalSettings.json') -Raw) -match 'access_token|refresh_token|AccessToken'))

# 2. the whole reads, both sides
$snTitles = Sn-Wait 'Library index: \d+ titles in \d+ libraries' $snStart $snIndexSeconds
Check 'silo-native: the index read every title' ($snTitles.Count -ge 1) ($snTitles | Select-Object -First 1)
# 1.11 (S10, S3's design): on a native sign-in the index's own read IS Silo's catalog (its pages carry the facts), so 1.10's
# second, native whole read behind the titles is never made; the index's read is the one that must be a page per 200 titles
$snNative = @(Sn-Lines '\[silo\] the native session is the sign-in').Count -ge 1
if ($snNative) {
    $snWhole = @($snTitles)
    Check "silo-native: Silo's native catalog was read whole (the index's own read, 1.11)" ($snTitles.Count -ge 1) ($snTitles | Select-Object -First 1)
    $snSeen = if (($snTitles | Select-Object -First 1) -match 'Library index: (\d+) titles in') { [int]$Matches[1] } else { 0 }
    $snLibs = if (($snTitles | Select-Object -First 1) -match 'titles in (\d+) libraries') { [int]$Matches[1] } else { 1 }
    # the index's list pages (S3: fixed pages of 200, the fake's native-browse or native-catalog route; Home's and the counts' reads
    # ask other sizes): a page per 200 titles of each library, so at most one more per library, and a few tries more at most
    $snPages = @(Get-Requests $snSince | Where-Object { $_.route -in @('native-browse', 'native-catalog') -and "$(@($_.query.limit)[0])" -eq '200' }).Count
    $snLeast = [Math]::Ceiling($snSeen / 200.0)
    Check 'silo-native: the whole native read was one page per 200 titles (a few tries more at most)' ($snSeen -gt 0 -and $snPages -ge $snLeast -and $snPages -le $snLeast + $snLibs + 2) "$snPages pages of 200 for $snSeen titles in $snLibs libraries (at least $snLeast)"
}
else {
    $snWhole = Sn-Wait "Library index: Silo's catalog read whole" $snStart 900
    Check "silo-native: Silo's native catalog was read whole behind the titles" (@($snWhole | Where-Object { $_ -notmatch 'stopped' }).Count -ge 1) ($snWhole | Select-Object -First 1)
    $snSeen = if (($snWhole | Select-Object -First 1) -match 'read whole: (\d+) titles, (\d+) index titles') { [int]$Matches[1] } else { 0 }
    $snPages = (Sn-Routes $snSince 'native-catalog').Count
    $snLeast = [Math]::Ceiling($snSeen / 200.0)
    Check 'silo-native: the whole native read was one page per 200 titles (a few tries more at most)' ($snSeen -gt 0 -and $snPages -ge $snLeast -and $snPages -le $snLeast + 6) "$snPages pages for $snSeen titles (at least $snLeast)"
}
$snBoxes = Sn-Wait "Library index: Silo's box sets" $snStart 600
$snBoxAsks = (Sn-Routes $snSince 'native-box-set').Count
Check "silo-native: films' box sets asked within the day's lookups (300)" ($snBoxes.Count -ge 1 -and $snBoxAsks -le 300) "$snBoxAsks asked; $($snBoxes | Select-Object -First 1)"
$snBusy = @(Get-Requests $snSince | Where-Object { $_.status -in 429, 503 })
Check 'silo-native: no busy answer (429, 503) on either side' ($snBusy.Count -eq 0) "$($snBusy.Count)"
# the busiest minute of the account's requests, native and layer together (Silo's default allowance: 24,000 a minute)
$snPerMinute = @(Get-Requests $snSince | Group-Object { [Math]::Floor([double]$_.t / 60) } | ForEach-Object { $_.Count } | Measure-Object -Maximum).Maximum
Check "silo-native: the account's busiest minute stayed within Silo's allowance" ([double]$snPerMinute -le 24000) "$snPerMinute requests"
foreach ($l in @(Sn-Lines "Library index: (\d+ titles in|Silo's)")) { Say "TIMING first-start $l" }
Shot 'sn-first-start'

# 3. a relaunch: the kept sessions sign in, and no whole native read within the day
Start-Sleep -Seconds 4
Step-Close 'relaunch'
$snAgain = [DateTimeOffset]::Now
$snAgainAt = Get-Epoch
$script:navPane = $null
Start-App 'relaunch_window_ms'
$snShell = Wait-Until { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { $p } } -Seconds 90 -PollMs 200
Check 'silo-native: the relaunch signs in with the remembered sign-in, no page asks' ([bool]$snShell)
if ($snShell) { $script:navPane = $snShell; $script:page = 'home' }
$snAgainUsed = Sn-Wait '\[silo\] (the kept native session of this server and user is in use again|the native session is the sign-in)' $snAgain 60
Check 'silo-native: the kept native session is used again after the relaunch' ($snAgainUsed.Count -ge 1)
$snSaved = Sn-Wait 'Library index: the saved one \(\d+ titles' $snAgain 120
Check 'silo-native: the saved index shows at once' ($snSaved.Count -ge 1) ($snSaved | Select-Object -First 1)
Start-Sleep -Seconds 45   # the start's check, marks and (when due) what Silo added since
$snWholeAgain = @(Sn-Lines "Library index: Silo's catalog read whole" | Where-Object { (Sn-At $_) -ge $snAgain })
Check 'silo-native: no whole native read after the relaunch (at most once a day)' ($snWholeAgain.Count -eq 0) "$($snWholeAgain.Count)"
$snPagesAgain = (Sn-Routes $snAgainAt 'native-catalog').Count
Check "silo-native: the relaunch's native reads stay within the cap of what was added (10 pages)" ($snPagesAgain -le 10) "$snPagesAgain pages"
Check 'silo-native: no native sign-in again (no login, no device code)' (@(Get-Requests $snAgainAt | Where-Object { $_.route -eq 'native' -and $_.path -match 'auth/(login|device)' }).Count -eq 0)
foreach ($l in @(Sn-Lines "Library index: (the saved one|Silo's)" | Where-Object { (Sn-At $_) -ge $snAgain })) { Say "TIMING next-start $l" }

# 3b. Settings, the server's details: the Silo card says where Nixie is signed in to Silo, with Sign out of Silo (and no Sign in too)
Open-Nav 'Settings'
if ($snNative) {
    # 1.11 (S10, S1's rule): on a native sign-in the Silo card isn't shown: the sign-in is Silo's itself (the card is a Jellyfin
    # sign-in's Silo extras), so Settings offers neither Sign in to Silo too nor Sign out of Silo (the Account menu signs out)
    $snSettings = Wait-Ui -Name 'Settings' -Contains -Seconds 20
    Start-Sleep -Seconds 2
    Check 'silo-native: Settings opens on a native sign-in' ([bool]$snSettings)
    Check 'silo-native: no Silo card on a native sign-in (no Sign in to Silo too, no Sign out of Silo)' `
        (-not (Find-Ui -Name 'Sign in to Silo too' -Type 'Button' -OffscreenToo) -and -not (Find-Ui -Name 'Sign out of Silo' -Type 'Button' -OffscreenToo))
}
else {
    $snOut = Wait-Ui -Name 'Sign out of Silo' -Type 'Button' -OffscreenToo -Seconds 20
    Check "silo-native: Settings shows the Silo card with Sign out of Silo" ([bool]$snOut)
    $snWords = Find-Ui -Name 'Signed in to Silo at' -Contains -OffscreenToo
    Check "silo-native: the Silo card says where (Silo's own address)" ([bool]$snWords) $(if ($snWords) { ($snWords.Current.Name -replace 'localhost:\d+', 'localhost:PORT') } else { '' })
    Check 'silo-native: no Sign in to Silo too while signed in to Silo' (-not (Find-Ui -Name 'Sign in to Silo too' -Type 'Button' -OffscreenToo))
}
Shot 'sn-settings'

# 4. the Collections page at that size
if ($env:SN_SCROLL -ne '0') { . (Join-Path $PSScriptRoot 'then-190-scroll.ps1') }
