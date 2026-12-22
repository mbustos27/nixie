# Nixie 1.22: a poster that doesn't come is asked for again, and a card without one says its title (before: an empty box until the page was
# made again). Against the fake server only. Off-screen and silent (run-offscreen.ps1); any theme (NIXIE_LAYOUT).
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then offscreen\then-122-pictures.ps1
# $env:FAKESERVER_NO_BLURHASH = '1' (as Silo: no blurred preview); $env:PC_BLUR = '1' instead: with one, it shows behind the name.
# Every picture answers 503 while Movies opens. Checks:
#   1. the cards on screen have their title's name drawn in the poster's place;
#   2. the pictures answer again: each card draws its own within 45 s, with the page left alone, but the one title whose file is gone,
#      which keeps its name;
#   3. the page left, the log counts its blank cards, and names none.
# Dot-sourced by drive.ps1: every name here starts with pc / Pc. ASCII only.
$pcPagesWere = $env:BK_PAGES; $env:BK_PAGES = 'none'
. (Join-Path $PSScriptRoot 'then-174-back.ps1')   # its helpers only
$env:BK_PAGES = $pcPagesWere
Add-Type -AssemblyName System.Drawing

function Pc-Colors($Bmp, [int]$X0, [int]$X1, [int]$Top, [int]$Bottom) {
    $seen = @{}
    for ($x = [Math]::Max(0, $X0); $x -lt [Math]::Min($Bmp.Width, $X1); $x += 2) {
        for ($y = [Math]::Max(0, $Top); $y -lt [Math]::Min($Bmp.Height, $Bottom); $y += 2) { $c = $Bmp.GetPixel($x, $y); $seen["$($c.R),$($c.G),$($c.B)"] = 1 }
    }
    $seen.Count
}
# each card wholly on screen: the colors of its poster's upper half (a picture is a gradient, no picture is flat) and of where the name goes
# (not the row the window's bottom cuts: its name is below, and its colors are few)
function Pc-Look([string]$Shot) {
    $cards = @(Pc-LookAll $Shot)
    $tall = ($cards | Measure-Object Height -Maximum).Maximum
    $cards | Where-Object { $_.Height -ge $tall - 24 }
}
function Pc-LookAll([string]$Shot) {
    Shot $Shot
    $file = Get-ChildItem $Out -Recurse -Filter "*$Shot*.png" | Sort-Object LastWriteTime | Select-Object -Last 1
    $win = $bkA::FromHandle($script:hwnd).Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap $file.FullName
    try {
        foreach ($e in @(Bk-Cards)) {
            $r = $e.Cached.BoundingRectangle
            if ($e.Cached.IsOffscreen -or $r.IsEmpty -or $r.Width -lt 60 -or $r.Top -lt $win.Top + 60 -or $r.Bottom -gt $win.Bottom - 4 -or $r.Left -lt $win.Left -or $r.Right -gt $win.Right - 4) { continue }
            $x = $r.X - $win.X; $y = $r.Y - $win.Y; $poster = [Math]::Min($r.Height, $r.Width * 1.5)
            [pscustomobject]@{ Name = $e.Cached.Name
                Top = Pc-Colors $bmp ([int]($x + $r.Width * 0.5)) ([int]($x + $r.Width * 0.5 + 2)) ([int]($y + $poster * 0.08)) ([int]($y + $poster * 0.45))
                Words = Pc-Colors $bmp ([int]($x + $r.Width * 0.12)) ([int]($x + $r.Width * 0.88)) ([int]($y + $poster * 0.5)) ([int]($y + $poster - 4)); Height = $r.Height }
        }
    } finally { $bmp.Dispose() }
}
# Cinematic draws a shade over each still: 14 colors with no picture, over 30 with one; its shade alone is 21 where the name goes
$pcFlat = if ($env:NIXIE_LAYOUT -eq 'Cinematic') { 24 } else { 6 }
$pcWords = if ($env:NIXIE_LAYOUT -eq 'Cinematic') { 40 } else { 6 }
function Pc-Say($Cards) { "$(@($Cards).Count) on screen: $((@($Cards) | ForEach-Object { "$($_.Name.Substring(0, [Math]::Min(18, $_.Name.Length))) $($_.Top)/$($_.Words)" } | Select-Object -First 10) -join ' | ')" }
$pcTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }

[void](Invoke-Server '/__harness/pictures' 'POST' @{ fail = $true })
Open-Library 'Movies'
$pcHas = Wait-Until { @(Bk-Cards).Count -ge 4 } -Seconds 40 -PollMs 300
Check "pictures [$pcTheme]: Movies has cards" ([bool]$pcHas)
Start-Sleep -Seconds 3
$pcBlank = @(Pc-Look "pictures-none-$pcTheme")
if ($env:PC_BLUR) {
    # the server sent a blurred preview: it stays, the name over it (1.21.1 drew the preview alone)
    Check "pictures [$pcTheme]: the blurred preview shows behind the name" ($pcBlank.Count -ge 3 -and @($pcBlank | Where-Object { $_.Top -lt 12 -or $_.Words -lt 60 }).Count -eq 0) (Pc-Say $pcBlank)
    [void](Invoke-Server '/__harness/pictures' 'POST' @{ fail = $false })
    return
}
$pcFailed = @($pcBlank | Where-Object { $_.Top -lt $pcFlat })   # one seen on Home has its picture still
Check "pictures [$pcTheme]: (at least three cards got no picture)" ($pcFailed.Count -ge 3) (Pc-Say $pcBlank)
Check "pictures [$pcTheme]: a card with no picture says its title" ($pcFailed.Count -ge 3 -and @($pcFailed | Where-Object { $_.Words -lt $pcWords }).Count -eq 0) (Pc-Say $pcFailed)

# one title's file is gone for good
$pcGone = if ($pcFailed.Count) { ($pcFailed[0].Name -split ',')[0].Trim() } else { 'none' }
[void](Invoke-Server '/__harness/pictures' 'POST' @{ fail = $false; missing = '^' + [regex]::Escape($pcGone) + '$' })
$pcLast = $null
$pcAll = Wait-Until { $script:pcSeen = @(Pc-Look "pictures-came-$pcTheme"); @($script:pcSeen | Where-Object { $_.Top -lt $pcFlat }).Count -le 1 } -Seconds 45 -PollMs 4000
$pcStill = @($script:pcSeen | Where-Object { $_.Top -lt $pcFlat })
Check "pictures [$pcTheme]: each comes when the server answers, the page left alone" ([bool]$pcAll -and $script:pcSeen.Count -ge 4) (Pc-Say $script:pcSeen)
Check "pictures [$pcTheme]: the one whose file is gone keeps its name" ($pcStill.Count -eq 1 -and $pcStill[0].Name.StartsWith($pcGone) -and $pcStill[0].Words -ge $pcWords) (Pc-Say $pcStill)

Open-Nav 'Home'
$pcLine = Wait-Until { Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object { Select-String -LiteralPath $_.FullName -Pattern '\[pictures\] \w*Library\w*: of \d+ cards' } | Select-Object -Last 1 } -Seconds 15 -PollMs 500
Check "pictures [$pcTheme]: the page left, the log counts its blank cards" ([bool]$pcLine -and $pcLine.Line -match '[1-9]\d* that came when asked again') "$(if ($pcLine) { $pcLine.Line -replace '^.*\[pictures\]', '[pictures]' })"
Check "pictures [$pcTheme]: ... and names none" ([bool]$pcLine -and $pcLine.Line -notlike "*$pcGone*")
[void](Invoke-Server '/__harness/pictures' 'POST' @{ missing = '' })
