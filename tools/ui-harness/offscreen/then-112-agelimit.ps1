# Nixie 1.12 (B6's review, Major 3): "Not on this server" on a profile with age limits, against the fake server only. Signed in natively
# as the fake's PG profile "Kids" (FAKESERVER_SILO native_profiles "kids": the fake hides what's above PG from every list and page by
# the request's X-Profile-Id, as Silo does), its watchlist seeded with films on both sides of PG (native_watchlist_seed). Trakt's
# lists on (a run setting, named under step 0's guard; a dev build: NIXIE_OUTSIDE_BASE), so a trending collection has titles the
# library doesn't have.
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:SN_PROFILE='Kids'; $env:AL_LIMITS='read' (or 'refused')
#   $env:FAKESERVER_SILO='{"native_profiles": "kids", "native_watchlist_seed": 2}'
#   run-offscreen.ps1 ... (the whole line is under step 0's guard)
# AL_LIMITS 'read': the profile's limits are read (PG). 'refused': GET /api/v2/profiles answers 503 from just after Home's row is
# checked, so the limits can't be read when the page asks (unknown limits count as limits).
# Checks:
#   1. Home's row, named exactly "Your watchlist", holds the seeded films rated PG or under, and none above (nor anything else);
#   2. a trending collection's page opens, asks the server's rules (requests/status) and the profile's limits (read, or refused), and
#      offers no "Not on this server" section;
#   3. nothing is sent to the titles-by-TMDb-id routes (no add, no read: /api/v2/watchlist/titles), and the fake counted no such write;
#   4. 'refused' only: Home's row, read again under the refusal (a film put on in Silo's own app), still holds nothing above PG.
# Dot-sourced by drive.ps1: every name here starts with al / Al. ASCII only.
function Al-Settle([int]$Ms = 1200) { Start-Sleep -Milliseconds $Ms }
function Al-State { Invoke-Server '/__harness/silo-native' }
# Home's row: its name exactly "Your watchlist" (case and all), a list where the theme draws one
function Al-Row {
    $r = Find-Ui -Name 'Your watchlist' -Type 'List' -OffscreenToo
    if (-not $r) { $r = Find-Ui -Name 'Your watchlist' -OffscreenToo }
    if ($r -and $r.Current.Name -ceq 'Your watchlist') { $r } else { $null }
}
# the row brought into view, so its cards are drawn (a row below the fold draws only its first)
function Al-RowIntoView {
    $row = Al-Row
    if (-not $row) { return }
    $p = $null
    if ($row.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$p)) { try { $p.ScrollIntoView(); return } catch { } }
    try { [void][OffscreenUi]::SetFocus($row) } catch { }
}
function Al-RowCards {
    $row = Al-Row
    if (-not $row) { return @() }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) | ForEach-Object { try { $_.Current.Name } catch { '' } } | Where-Object { $_ })
}
# a card is a title's when its name is the title, or starts with it and a comma ("Title, 2008, on your watchlist")
function Al-IsTitle([string]$Card, [string]$Title) { $Card -ceq $Title -or $Card.StartsWith($Title + ',', [StringComparison]::Ordinal) }
function Al-Holds([string[]]$Cards, [string]$Title) { [bool]@($Cards | Where-Object { Al-IsTitle $_ $Title }).Count }
# the row holds every title wanted, and nothing else
function Al-RowIs([string[]]$Want) {
    $cards = @(Al-RowCards)
    if ($cards.Count -ne $Want.Count) { return $false }
    foreach ($t in $Want) { if (-not (Al-Holds $cards $t)) { return $false } }
    $true
}
function Al-CheckRow([string]$When, [string[]]$Under, [string[]]$Over) {
    $ok = Wait-Until { Al-RowIntoView; Al-RowIs $Under } -Seconds 30 -PollMs 400
    $cards = @(Al-RowCards)
    Check "age limit [$alCase]: $When, Home's row named exactly 'Your watchlist' holds the watchlist's films rated PG or under, and nothing else" ([bool]$ok) "row: $($cards -join ' | '); wanted: $($Under -join ', ')"
    $shown = @($Over | Where-Object { Al-Holds $cards $_ })
    Check "age limit [$alCase]: $When, ... and none of those above PG (Silo hides them from the profile)" ($cards.Count -gt 0 -and $shown.Count -eq 0) "above PG shown: $($shown -join ', '); the watchlist's above PG: $($Over -join ', ')"
}

$alRefused = $env:AL_LIMITS -eq 'refused'
$alCase = if ($alRefused) { 'limits not read' } else { 'PG' }
$alStart = Get-Mark   # 1.12.2: counted by the fake's arrival number, not the PC's clock
Say "age limit: signed in natively as '$($env:SN_PROFILE)', its limits $(if ($alRefused) { 'refused from after the row check' } else { 'read' })"

# ---- 0. the guard (BH-170-q1): the app's outside requests go to the fake server, never to Trakt; else nothing more is done ---
$alLog = Get-ChildItem -LiteralPath (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
$alFake = $alLog -and (Select-String -LiteralPath $alLog.FullName -Pattern '\[outside\] harness run: every outside source goes to "?http://127\.0\.0\.1:' -Quiet)
Check 'age limit: the app sends its outside requests to the fake server' ([bool]$alFake) $(if ($alLog) { $alLog.Name } else { 'no app log' })
if (-not $alFake) { return }
# Run, once the guard holds (a dev build; the gate's rows are Dev = $true):
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Setting LookUpTrakt=true -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-112-agelimit.ps1

# ---- 1. Home's row: what the profile may see of its watchlist (the sign-in ends on Home) ------------------------------------
$alAsKids = Wait-Until { @(Get-Requests | Where-Object { $_.route -like 'native-home*' -and $_.profile -eq 'prof-kids' -and $_.status -eq 200 }).Count -ge 1 } -Seconds 30 -PollMs 400
$alAsOther = @(Get-Requests | Where-Object { $_.route -like 'native-home*' -and $_.profile -and $_.profile -ne 'prof-kids' })
Check 'age limit: Home is read as the profile picked, Kids (X-Profile-Id prof-kids), and as no other' ([bool]$alAsKids -and $alAsOther.Count -eq 0) "as another profile: $(@($alAsOther | ForEach-Object { $_.profile } | Sort-Object -Unique) -join ', ')"
[void](Wait-Until { @((Al-State).watchlist_seeded).Count -ge 2 } -Seconds 30 -PollMs 300)
$alSeed = @((Al-State).watchlist_seeded)
$alUnder = @($alSeed | Where-Object { -not $_.over_pg } | ForEach-Object { [string]$_.name })
$alOver = @($alSeed | Where-Object { $_.over_pg } | ForEach-Object { [string]$_.name })
Check 'age limit: the watchlist was seeded with films on both sides of PG (the fake''s native_watchlist_seed)' ($alUnder.Count -ge 1 -and $alOver.Count -ge 1) "$(@($alSeed | ForEach-Object { "$($_.name) ($($_.rating))" }) -join ', ')"
Al-CheckRow 'signed in' $alUnder $alOver
Shot 'agelimit-home'

# ---- 2. a trending collection's page: no titles the library lacks -----------------------------------------------------------
if ($alRefused) {
    [void](Invoke-Server '/__harness/silo' 'POST' @{ native_profiles_refuse = 503 })
    $alRefusedBefore = [int](Al-State).profiles_refused
    Say "the profiles read is refused (503) from now; refused so far: $alRefusedBefore"
}
Open-Nav 'Collections'
$alTile = Wait-Until { Find-Ui -Name 'Trending films, made by Nixie, trending, ' -Contains -OffscreenToo } -Seconds 90 -PollMs 300
Check "age limit [$alCase]: the Collections page has the Trending films tile (Trakt's list, with titles the library doesn't have)" ([bool]$alTile) $(if ($alTile) { $alTile.Current.Name } else { 'none' })
$alOpenedAt = Get-Mark
$alPage = $false
if ($alTile) {
    Say "trending tile ($(Invoke-Element $alTile))"
    $alPage = [bool](Wait-Until { $e = Find-Ui -Name 'Made by Nixie ' -Contains -Type 'Text'; if ($e -and $e.Current.Name -like '*Trending*') { $e } } -Seconds 15 -PollMs 200)
}
Check "age limit [$alCase]: the trending collection's page opens" $alPage ''
$alRules = Wait-Until { @(Get-Requests $alOpenedAt | Where-Object { $_.route -eq 'native-requests-status' }).Count -ge 1 } -Seconds 25 -PollMs 400
Check "age limit [$alCase]: the page asked the server's rules for titles it lacks (requests/status)" ([bool]$alRules) ''
$alLimitsStatus = if ($alRefused) { 503 } else { 200 }
$alLimits = Wait-Until { @(Get-Requests $alOpenedAt | Where-Object { $_.path -eq '/api/v2/profiles' -and $_.status -eq $alLimitsStatus }).Count -ge 1 } -Seconds 25 -PollMs 400
Check "age limit [$alCase]: ... and the profile's limits (GET /api/v2/profiles answered $alLimitsStatus)" ([bool]$alLimits) ''
if ($alRefused) {
    $alNow = [int](Al-State).profiles_refused
    Check 'age limit [limits not read]: the fake refused the profiles read while the page asked' ($alNow -gt $alRefusedBefore) "refused: $alRefusedBefore before, $alNow after"
}
Al-Settle 3000   # the section would come behind the cards
$alSection = Find-Ui -Name 'Not on this server' -Contains -OffscreenToo
Check "age limit [$alCase]: the page offers no 'Not on this server' section" (-not $alSection) $(if ($alSection) { $alSection.Current.Name } else { 'none' })
$alAdd = Find-Ui -Name ' to watchlist' -Type 'Button' -Contains -OffscreenToo
Check "age limit [$alCase]: ... and no title's Add to watchlist button" (-not $alAdd) $(if ($alAdd) { $alAdd.Current.Name } else { 'none' })
Shot 'agelimit-collection'

# ---- 3. nothing sent to the titles-by-TMDb-id routes ------------------------------------------------------------------------
# the log reaches the disk late: it's read once the page's own rules read is in it (above), and again after a pause
Al-Settle 1500
$alTitleRequests = @(Get-Requests $alStart | Where-Object { $_.path -like '/api/v2/watchlist/titles*' })
$alAdds = @($alTitleRequests | Where-Object { $_.method -in @('PUT', 'DELETE') })
Check "age limit [$alCase]: nothing was sent to the titles-by-TMDb-id add path (PUT or DELETE /api/v2/watchlist/titles/...)" ($alAdds.Count -eq 0) "$($alAdds.Count): $(@($alAdds | ForEach-Object { "$($_.method) $($_.path)" }) -join '; ')"
Check "age limit [$alCase]: ... nor any read of them (the section wasn't made)" ($alTitleRequests.Count -eq 0) "$($alTitleRequests.Count)"
$alWrites = [int](Al-State).watchlist_writes.title
Check "age limit [$alCase]: the fake took no write of a title by TMDb id" ($alWrites -eq 0) "$alWrites"

# ---- 4. 'refused': the row read again under the refusal ---------------------------------------------------------------------
if ($alRefused) {
    Open-Nav 'Home'
    Al-Settle 2000
    # the fake's spare film (rated PG or under, not on the watchlist) put on in Silo's own app: a live frame to Kids' socket, and the
    # row is read again while the profiles read is still refused
    $alSpare = (Al-State).watchlist_spare
    if (-not $alSpare) { Check 'age limit [limits not read]: the fake names a spare film rated PG or under' $false 'none' }
    else {
        $alMarkedAt = Get-Mark
        $alMarked = Invoke-Server '/__harness/silo-native' 'POST' @{ mark = @{ content_id = [string]$alSpare.content_id; watchlist = $true; profile = 'prof-kids' } }
        Say "put on in Silo's own app: $([string]$alSpare.name) ($([string]$alSpare.rating)); told $($alMarked.done.mark.told) socket(s)"
        $alReread = Wait-Until { @(Get-Requests $alMarkedAt | Where-Object { $_.route -eq 'native-watchlist' }).Count -ge 1 } -Seconds 25 -PollMs 400
        Check 'age limit [limits not read]: the row is read again after a film is put on in Silo''s own app' ([bool]$alReread) ''
        Al-CheckRow 'read again with the profiles read refused' (@([string]$alSpare.name) + $alUnder) $alOver
        Check 'age limit [limits not read]: the profiles read was still refused' ([int](Al-State).profiles_refused -gt $alRefusedBefore -and [int](Invoke-Server '/__harness/silo').native_profiles_refuse -eq 503) ''
        Shot 'agelimit-home-reread'
    }
}
