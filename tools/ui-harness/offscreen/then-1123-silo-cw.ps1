# Nixie 1.12.3 (hotfix, "Match Silo"): Home's Continue watching on a native Silo sign-in is Silo's own Continue Watching row as it is, live
# on the local Silo QA server's OWN API only (127.0.0.1:8290; never another server), after before-191-silo-add.ps1's sign-in. Off-screen and
# silent (run-offscreen.ps1). Any theme (NIXIE_LAYOUT); what it checks, as the user sees it and as the app's log says it:
#   1. Home shows Continue watching (Editorial: the hero tile and its "Continue watching" list);
#   2. the app's log has one line per row at the normal level, Continue watching's found by its title key, with no names or addresses;
#   3. the cards it shows are as many as Silo's own row holds of films and episodes (read as the same profile, its own session).
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-191-silo-add.ps1 -Then offscreen\then-1123-silo-cw.ps1
# Accounts: F:\Dev\silo-qa\qa-credentials.json, read here, never printed, logged or on a command line.
# Dot-sourced by drive.ps1: every name here starts with cw / Cw. ASCII only.
$cwOwn = 'http://127.0.0.1:8290'

function Cw-Lines([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}

# Silo's own Continue Watching row as the QA user's primary profile (the harness's own session, signed out at once): its cards
function Cw-SilosRow {
    $creds = Get-Content -LiteralPath 'F:\Dev\silo-qa\qa-credentials.json' -Raw -Encoding utf8 | ConvertFrom-Json
    $login = Invoke-RestMethod -Method Post -Uri "$cwOwn/api/v2/auth/login" -ContentType 'application/json' -TimeoutSec 15 -Body (@{ username = $creds.user.username; password = $creds.user.password } | ConvertTo-Json)
    $creds = $null
    $bearer = @{ Authorization = "Bearer $($login.access_token)" }
    try {
        $profiles = Invoke-RestMethod -Uri "$cwOwn/api/v2/profiles" -Headers $bearer -TimeoutSec 15
        $primary = @($profiles.items | Where-Object { $_.is_primary }) | Select-Object -First 1
        $h = @{ Authorization = $bearer.Authorization; 'X-Profile-Id' = "$($primary.id)" }
        $all = Invoke-RestMethod -Uri "$cwOwn/api/v2/home/sections?image_size=small&item_limit=1" -Headers $h -TimeoutSec 20
        $row = @($all.sections | Where-Object { $_.section_type -eq 'continue_watching' -and $_.title_key -eq 'home.section.continueWatching' }) | Select-Object -First 1
        if (-not $row) { return @() }
        $items = Invoke-RestMethod -Uri "$cwOwn/api/v2/home/sections/$([uri]::EscapeDataString($row.id))/items?image_size=small&item_limit=100" -Headers $h -TimeoutSec 20
        @($items.items)
    }
    finally {
        try { [void](Invoke-RestMethod -Method Post -Uri "$cwOwn/api/v2/auth/logout" -Headers $bearer -TimeoutSec 10) } catch { }
        $login = $null; $bearer = $null
    }
}

# 1. Home's Continue watching, as the theme shows it
$cwShown = Wait-Until { foreach ($n in @('Continue watching', 'Continue Watching')) { $c = Find-Ui -Name $n -Contains; if ($c) { return $c } } } -Seconds 40 -PollMs 300
Check 'silo-cw: Home shows Continue watching' ([bool]$cwShown) $(if ($cwShown) { $cwShown.Current.Name } else { 'none' })
Start-Sleep -Seconds 2
Shot 'silo-cw-home'

# 2. the log's line per row
$cwLine = Wait-Until { $l = @(Cw-Lines '\[INF\] \[silo\] Home: Continue watching: Silo''s row ') | Select-Object -Last 1; if ($l) { $l } } -Seconds 30 -PollMs 500
Check 'silo-cw: a normal-level line for Continue watching' ([bool]$cwLine) $(if ($cwLine) { ($cwLine -split '\] \[silo\] ')[1] } else { 'none' })
Check 'silo-cw: Continue watching found by its title key' ("$cwLine" -match 'found by its title key')
$cwNext = @(Cw-Lines '\[INF\] \[silo\] Home: Next up: Silo''s row ') | Select-Object -Last 1
Check 'silo-cw: a normal-level line for Next up' ([bool]$cwNext) $(if ($cwNext) { ($cwNext -split '\] \[silo\] ')[1] } else { 'none' })
Check 'silo-cw: no address in the lines' (-not ("$cwLine $cwNext" -match 'http|127\.0\.0\.1|sig='))

# 3. as many cards as Silo's own row holds of films and episodes
$cwSilo = @(Cw-SilosRow)
$cwVideo = @($cwSilo | Where-Object { $_.type -in @('movie', 'episode', 'series', 'season') })
$cwKinds = '{0} in progress, {1} up next' -f @($cwVideo | Where-Object { $_.item_source -eq 'in_progress' }).Count, @($cwVideo | Where-Object { $_.item_source -eq 'next_up' }).Count
$cwCount = if ("$cwLine" -match '; (\d+) shown \(') { [int]$Matches[1] } else { -1 }
Check "silo-cw: the row shows Silo's row as it is ($($cwVideo.Count) cards: $cwKinds)" ($cwCount -eq $cwVideo.Count -and "$cwLine" -match [regex]::Escape("($cwKinds)")) "app: $cwCount shown"
