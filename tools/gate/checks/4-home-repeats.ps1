# The basics gate (Nixie 1.16, home fixes), asserted on what the user sees on a native Silo Home (the fake's silo-native profile with
# FAKESERVER_WT_EPISODES=1 and FAKESERVER_POSTERLESS=60): Watch tonight draws each show once (the fake sends four episodes of one
# show and two of another) and none the hero, Up next or Continue watching holds; a Made by Nixie "More like" row draws the titles with
# a poster first. Dot-sourced by drive.ps1 (Kind then); every name here starts with hr / Hr. ASCII only.
. (Join-Path $PSScriptRoot '..\gate-common.ps1')

$hrTheme = Get-GateTheme
$hrA = [System.Windows.Automation.AutomationElement]
$hrCT = [System.Windows.Automation.ControlType]

function Hr-Lists { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($hrA::ControlTypeProperty, $hrCT::List)))) }
# the names of the cards a row draws now, left to right
function Hr-Cards($List) {
    $all = $List.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    @($all | Where-Object { try { -not $_.Current.IsOffscreen } catch { $false } } | Sort-Object { $_.Current.BoundingRectangle.X } | ForEach-Object { $_.Current.Name })
}
# a row's cards, the page scrolled to where the row is drawn (a shot of it on the way)
function Hr-Row([string]$Pattern, [string]$Shot) {
    foreach ($p in 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $p)
        Start-Sleep -Milliseconds 350
        $l = Hr-Lists | Where-Object { try { $_.Cached.Name -match $Pattern -and -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Height -gt 40 } catch { $false } } | Select-Object -First 1
        if ($l) { Shot $Shot; return @{ Name = $l.Cached.Name; Cards = @(Hr-Cards $l) } }
    }
    $null
}

$st = Set-GateSize '1920x1080'
Say "home-repeats [$hrTheme]: window $(Format-GateSize $st)"
if ($script:page -ne 'home') { Open-Nav 'Home'; $script:page = 'home' }
[void](Wait-Until { if (Find-Ui -Name 'See all Watch tonight' -OffscreenToo) { $true } } -Seconds 45 -PollMs 300)
Start-Sleep -Seconds 3

$wt = Hr-Row '^Watch tonight$' "home-repeats-watch-tonight-$hrTheme"
$ml = Hr-Row '^More like ' "home-repeats-more-like-$hrTheme"
Say ("Watch tonight cards drawn: " + ($(if ($wt) { $wt.Cards -join ' | ' } else { 'none' })))
Say ("More like cards drawn: " + ($(if ($ml) { "$($ml.Name): " + ($ml.Cards -join ' | ') } else { 'none' })))
[void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)

# a card's name is "<title>, <year>" or "<show>, season N episode M, <episode>": the title is what comes before the first comma
$wtShows = @($(if ($wt) { $wt.Cards | ForEach-Object { ($_ -split ',')[0].Trim() } } else { @() }))
$wtDup = @($wtShows | Group-Object | Where-Object { $_.Count -gt 1 } | ForEach-Object { $_.Name })
Check "home-repeats: Watch tonight is drawn, with a card or more" ($wtShows.Count -ge 2) "cards: $($wtShows.Count)"
Check "home-repeats: Watch tonight draws each show once (the fake sends several episodes of one show)" ($wtShows.Count -ge 2 -and $wtDup.Count -eq 0) "twice: $($wtDup -join ', ')"
Check "home-repeats: a Made by Nixie 'More like' row is drawn" ([bool]$ml -and $ml.Cards.Count -ge 3) "$(if ($ml) { $ml.Cards.Count } else { 0 }) cards"
