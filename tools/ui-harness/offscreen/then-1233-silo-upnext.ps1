# Nixie 1.23.3: Home's Up next on a native Silo sign-in whose next episodes are in Silo's Continue Watching row (its Next Up mode
# "combined": no Next Up row listed). 1.12.3 showed that row as it was, so Next up was always empty: Drive-in's sign said "Nothing up
# next" and Classic had no Up next row. Against the fake server's silo-native profile only (never a real server nor the Silo QA one):
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:NIXIE_LAYOUT='DriveIn'   # or Classic, Cinematic, Editorial
#   run-offscreen.ps1 ... -Script wait:3 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-1233-silo-upnext.ps1
# What it checks, as the user sees it and as the app's log says it (counts only):
#   1. the log's line per row: Next up's says its cards were taken from Continue watching's row and shows at least one; Continue
#      watching's counts no next episode;
#   2. Drive-in: the sign lists as many entries as the line says (4 at most), its link counts them all, and no "Nothing up next";
#      any other theme: an "Up next" heading is on Home (Editorial: "UP NEXT", and one of its lines says "Next episode");
#   3. Continue watching is still on Home.
# Dot-sourced by drive.ps1: every name here starts with un / Un. ASCII only.
$unTag = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'theme' }

function Un-Line([string]$Row) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match ('\[INF\] \[silo\] Home: ' + $Row + ': Silo''s row ') }
        }) | Select-Object -Last 1
}

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080); Start-Sleep -Milliseconds 1500
[void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0); Start-Sleep -Milliseconds 800

# 1. the log's line per row
$unNext = Wait-Until { $l = Un-Line 'Next up'; if ($l) { $l } } -Seconds 40 -PollMs 500
$unCont = Un-Line 'Continue watching'
Check "silo-upnext ($unTag): a line for Next up" ([bool]$unNext) $(if ($unNext) { ($unNext -split '\] \[silo\] ')[1] } else { 'none' })
Check "silo-upnext ($unTag): Next up's cards are taken from Continue watching's row" ("$unNext" -match "not listed, its cards taken from Continue watching's row \(Silo lists no separate one\)")
$unN = if ("$unNext" -match '; (\d+) shown \(0 in progress, (\d+) up next') { [int]$Matches[1] } else { -1 }
Check "silo-upnext ($unTag): Next up shows at least one next episode" ($unN -ge 1) "shown: $unN"
Check "silo-upnext ($unTag): Continue watching counts no next episode" ("$unCont" -match '; \d+ shown \(\d+ in progress, 0 up next') $(if ($unCont) { ($unCont -split '\] \[silo\] ')[1] } else { 'none' })
Check "silo-upnext ($unTag): no address in the lines" (-not ("$unNext $unCont" -match 'http|127\.0\.0\.1|localhost|sig='))

# 2. what the theme shows
$unTitle = if ($env:NIXIE_LAYOUT -eq 'Editorial') { 'UP NEXT' } else { 'Up next' } # Editorial's heading is in capitals
$unHeading = Wait-Until { Find-Ui -Name $unTitle -Type 'Text' } -Seconds 30 -PollMs 300
Check "silo-upnext ($unTag): Home shows Up next" ([bool]$unHeading) ''
Start-Sleep -Milliseconds 1500
Check "silo-upnext ($unTag): Home doesn't say Nothing up next" (-not (Find-Ui -Name 'Nothing up next' -Type 'Text')) ''
if ($env:NIXIE_LAYOUT -eq 'Editorial') {
    # Editorial's lines beside the hero keep places for next episodes: one of them says so
    $unNextLine = Wait-Until { Find-Ui -Name 'Next episode' -Contains } -Seconds 10 -PollMs 300
    Check "silo-upnext ($unTag): Up next's lines hold a next episode" ([bool]$unNextLine) ''
}
if ($env:NIXIE_LAYOUT -eq 'DriveIn' -and $unHeading) {
    $unLink = Find-Ui -Name 'All of Up next (' -Contains
    $unH = [OffscreenUi]::RectOf($unHeading)
    $unBottom = if ($unLink) { ([OffscreenUi]::RectOf($unLink)).Top } else { $unH.Bottom + 400 }
    $unCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $unEntries = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $unCond) | Where-Object {
            $r = $_.Current.BoundingRectangle
            -not $r.IsEmpty -and $r.Top -gt $unH.Bottom -and $r.Bottom -le $unBottom + 2 -and [Math]::Abs(($r.Left + $r.Width / 2) - ($unH.Left + $unH.Width / 2)) -lt 260 -and (-not $unLink -or $_.Current.Name -ne $unLink.Current.Name)
        })
    $unLinkN = if ($unLink -and $unLink.Current.Name -match '\((\d+)\+?\)') { [int]$Matches[1] } else { -1 }
    Check "silo-upnext ($unTag): the sign lists the line's next episodes (4 at most)" ($unEntries.Count -eq [Math]::Min($unN, 4)) "$($unEntries.Count) entries for $unN shown"
    Check "silo-upnext ($unTag): the sign's link counts them all" ($unLinkN -eq $unN) "link N $unLinkN, line $unN"
}

# 3. Continue watching is still there
$unContinue = Find-Ui -Name 'Continue watching' -Contains -OffscreenToo
Check "silo-upnext ($unTag): Continue watching still shows" ([bool]$unContinue) ''
Shot "silo-upnext-$unTag"
