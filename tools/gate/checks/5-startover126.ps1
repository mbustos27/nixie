# The basics gate (Nixie 1.26, class 5, owner startover126): Start over, as the person meets it, against the fake Jellyfin server. The
# showcase series is watched, all of it, but its last episode, stopped at 60 s. Checked, as drawn:
#   1. the show's More menu has Start over, and no Undo of one; it asks first, and Cancel sends nothing;
#   2. Start over: every episode unwatched with no resume point, by one request for the show; the notice has Undo, and is still there
#      after 15 s; Play names the first episode;
#   3. Undo: each episode as it was, its resume point too, and the notice says so;
#   4. a season's own menu (the menu key on it), by the keyboard alone: Start season over; then "Undo start over" from the same menu.
#   5. Nixie closed in the middle of an Undo (each of its requests takes 7 s): the notice says "Putting it back" meanwhile; the next start,
#      signed in as the same one, puts the rest back and says so.
# The question, the menus and the notices are inside the window, none of their words cut. Shots <id>-<theme>-*.png.
# Dot-sourced by drive.ps1: every name here starts with so / So-. ASCII only.
. (Join-Path $PSScriptRoot 'g3-common.ps1')
$soId = if ($env:GATE_ID) { $env:GATE_ID } else { 'startover126' }
$soShow = $fixture.series.name

function So-Items { @(Invoke-Server '/__harness/userdata' 'POST' @{ series = $fixture.series.id }).episodes }
function So-State { (@(So-Items) | ForEach-Object { "$($_.season)x$($_.index):$($_.played):$($_.position)" }) -join ' ' }
function So-Sent([double]$Since) { @(Get-Requests $Since | Where-Object { $_.route -in 'played', 'user-data' -and $_.method -in 'POST', 'DELETE' }) }
function So-Focus { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { ($f | ConvertFrom-Json).name } else { 'nothing' } }
function So-More { Wait-Until { @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | Where-Object { try { $_.Cached.ControlType.ProgrammaticName -eq 'ControlType.Button' -and $_.Cached.Name -eq "More options for $soShow" } catch { } }) | Select-Object -First 1 } -Seconds 10 -PollMs 300 }
function So-OpenMore([string]$Entry) {
    $b = So-More
    if ($b) { [void][OffscreenUi]::SetFocus($b); G3-Settle 400; Key 0x0D }
    Wait-Ui -Name $Entry -Type 'MenuItem' -Seconds 5
}
function So-OpenSeason([string]$Entry) {
    $t = G3-SeasonTab $soSeason
    if ($t) { [void][OffscreenUi]::SetFocus($t); G3-Settle 500; Key 0x5D }
    Wait-Ui -Name $Entry -Type 'MenuItem' -Seconds 5
}
# a card of the show on Home at an episode other than the one it was at before the reset
function So-Halfway {
    @([OffscreenUi]::All($script:hwnd, $script:ui.Id) | ForEach-Object { try { $_.Cached.Name } catch { } } |
        Where-Object { $_ -match [regex]::Escape($soShow) -and $_ -match '\bS\d+,? E\d+\b' -and $_ -notmatch "\bS$($soLast.season),? E$($soLast.index)\b" }) | Select-Object -First 1
}
# an element whole inside the window
function So-Inside($e) {
    if (-not $e) { return $false }
    $r = $e.Current.BoundingRectangle; $w = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
    -not $r.IsEmpty -and $r.Width -ge 8 -and $r.Height -ge 8 -and $r.Left -ge $w.Left -and $r.Right -le $w.Right -and $r.Top -ge $w.Top -and $r.Bottom -le $w.Bottom
}
function So-Ask { Wait-Until { Find-Ui -Id 'PrimaryButton' -Type 'Button' } -Seconds 15 -PollMs 200 }
# a menu is a window of its own, which the window's shot leaves out: each on its own too
function So-Shot([string]$What, [switch]$Menu) {
    Shot (Safe-Name "$soId-$g3Theme-$What")
    if (-not $Menu) { return }
    $main = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    $popup = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'Microsoft.UI.Content.PopupWindowSiteBridge')
    $i = 0
    foreach ($w in @($main.FindAll([System.Windows.Automation.TreeScope]::Children, $popup))) {
        $h = [IntPtr]$w.Current.NativeWindowHandle
        if ($h -eq [IntPtr]::Zero -or -not [OffscreenUi]::IsWindowVisible($h)) { continue }
        $i++
        $file = Join-Path $Out ("shots\{0:00}-{1}-menu{2}.png" -f $script:shotN, (Safe-Name "$soId-$g3Theme-$What"), $i)
        try { Say "menu $What -> $file ($([OffscreenUi]::Shot($h, $script:ui.Id, $file)))" } catch { Say "menu ${What}: no shot" }
    }
}

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1600, 900); G3-Settle 1500
$soAll = @((Invoke-Server '/__harness/played' 'POST' @{ series = $fixture.series.id; played = $true }).episodes | Sort-Object season, index)
$soLast = $soAll[$soAll.Count - 1]
[void](Invoke-Server '/__harness/played' 'POST' @{ id = $soLast.id; played = $false })
[void](Invoke-Server '/__harness/position' 'POST' @{ id = $soLast.id; seconds = 60 })
$soFirst = @($soAll | Where-Object { $_.season -ge 1 })[0]
$soSeason = $soLast.season
$soWas = So-State
Step-Series $false
G3-Settle 2000

# ---- 1. the menu and the question ---------------------------------------------------------------------------------------------------------
$soEntry = So-OpenMore 'Start over'
G3-Check $soId 'show' 'its More menu has Start over, and no Undo of one' ($soEntry -and -not (Find-Ui -Name 'Undo start over' -Type 'MenuItem')) ''
G3-Check $soId 'show' 'the entry is whole inside the window' (So-Inside $soEntry) ''
So-Shot 'show-menu' -Menu
$soAt = Get-Epoch
if ($soEntry) { [void](Invoke-Element $soEntry) }
$soYes = So-Ask
$soWords = (@(G3-Texts '(?i)(over\?$|^Clears every)') | ForEach-Object { $_.Cached.Name }) -join ' | '
G3-Check $soId 'show' 'it asks first, saying what goes and that Undo is there' ($soYes -and $soWords -match [regex]::Escape("Start $soShow over?") -and $soWords -match 'Clears every watched mark and resume point of the show') $soWords
G3-Check $soId 'show' 'both answers are whole inside the window' ((So-Inside $soYes) -and (So-Inside (Find-Ui -Id 'CloseButton' -Type 'Button'))) ''
So-Shot 'show-question'
Key 0x1B
[void](Wait-Until { -not (Find-Ui -Id 'PrimaryButton' -Type 'Button') } -Seconds 5)
G3-Settle 800
G3-Check $soId 'show' 'Escape sends nothing' (@(So-Sent $soAt).Count -eq 0 -and (So-State) -eq $soWas) "sent: $(@(So-Sent $soAt).Count)"

# ---- 2. started over ----------------------------------------------------------------------------------------------------------------------
$soEntry = So-OpenMore 'Start over'
if ($soEntry) { [void](Invoke-Element $soEntry) }
$soYes = So-Ask
$soAt = Get-Epoch
if ($soYes) { [void](Invoke-Element $soYes) }
$soNotice = Wait-Ui -Name 'Started over. Undo is there for 30 seconds.' -Type 'Text' -Seconds 15
$soShown = Get-Epoch
G3-Settle 700   # the notice slides in
$soUndo = Find-Ui -Name 'Undo' -Type 'Button'
G3-Check $soId 'show' 'the notice says so, with its Undo, both whole inside the window' ((So-Inside $soNotice) -and (So-Inside $soUndo)) $(if ($soNotice) { $soNotice.Current.Name } else { 'no notice' })
So-Shot 'show-notice'
$soNow = So-State
$soSent = @(So-Sent $soAt)
G3-Check $soId 'show' 'every episode is unwatched with no resume point, by one request' ($soNow -notmatch ':True:|:[1-9]\d*( |$)' -and $soSent.Count -eq 1 -and $soSent[0].method -eq 'DELETE') "sent: $($soSent.Count)"
$soPlay = Wait-Until { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, 'Play', "S$($soFirst.season) E$($soFirst.index)") } -Seconds 8 -PollMs 300
G3-Check $soId 'show' 'Play names the first episode, without a refresh' ([bool]$soPlay) $(if ($soPlay) { $soPlay.Current.Name } else { 'not found' })
Start-Sleep -Milliseconds ([int][Math]::Max(0, 15000 - 1000 * ((Get-Epoch) - $soShown)))
$soUndo = Find-Ui -Name 'Undo' -Type 'Button'
G3-Check $soId 'show' 'the Undo is still there 15 s later' ([bool]$soUndo) ''

# ---- 3. undone ------------------------------------------------------------------------------------------------------------------------------
if ($soUndo) { [void](Invoke-Element $soUndo) }
$soSaid = Wait-Ui -Name 'Back as it was.' -Type 'Text' -Seconds 30
G3-Check $soId 'show' 'Undo puts each episode back, and says so' ($soSaid -and (So-State) -eq $soWas) "said: $([bool]$soSaid); as before: $((So-State) -eq $soWas)"
So-Shot 'show-undone'
$soX = Find-Ui -Name 'Close the notice' -Type 'Button'
if ($soX) { [void](Invoke-Element $soX) }
G3-Settle 1500

# ---- 4. one season, by the keyboard ------------------------------------------------------------------------------------------------------
$soEntry = So-OpenSeason 'Start season over'
G3-Check $soId 'season' 'its own menu (the menu key) has Start season over, whole inside the window' (So-Inside $soEntry) "keyboard on: $(So-Focus)"
So-Shot 'season-menu' -Menu
if ($soEntry) { [void][OffscreenUi]::SetFocus($soEntry); G3-Settle 300; Key 0x0D }
$soYes = So-Ask
G3-Settle 500
So-Shot 'season-question'
if ($soYes) { [void][OffscreenUi]::SetFocus($soYes); G3-Settle 300; Key 0x0D }
$soNotice = Wait-Ui -Name 'Season started over. Undo is there for 30 seconds.' -Type 'Text' -Seconds 15
$soNow = @(So-Items)
$soIn = @($soNow | Where-Object { $_.season -eq $soSeason -and ($_.played -or $_.position) }).Count
$soOut = @($soNow | Where-Object { $_.season -ne $soSeason -and -not $_.played }).Count
G3-Check $soId 'season' 'that season alone started over, and the notice says so' ((So-Inside $soNotice) -and $soIn -eq 0 -and $soOut -eq 0) "left in it: $soIn; lost elsewhere: $soOut"
So-Shot 'season-notice'
$soEntry = So-OpenSeason 'Undo start over'
G3-Check $soId 'season' 'its menu now has Undo start over' ([bool]$soEntry) ''
So-Shot 'season-menu-undo' -Menu
if ($soEntry) { [void][OffscreenUi]::SetFocus($soEntry); G3-Settle 300; Key 0x0D }
$soSaid = Wait-Ui -Name 'Back as it was.' -Type 'Text' -Seconds 30
G3-Check $soId 'season' 'it puts the season back' ($soSaid -and (So-State) -eq $soWas) "said: $([bool]$soSaid); as before: $((So-State) -eq $soWas)"

# ---- 5. closed in the middle of an Undo ----------------------------------------------------------------------------------------------------
$soX = Find-Ui -Name 'Close the notice' -Type 'Button'
if ($soX) { [void](Invoke-Element $soX) }
G3-Settle 1500
$soEntry = So-OpenMore 'Start over'
if ($soEntry) { [void](Invoke-Element $soEntry) }
$soYes = So-Ask
if ($soYes) { [void](Invoke-Element $soYes) }
[void](Wait-Ui -Name 'Started over. Undo is there for 30 seconds.' -Type 'Text' -Seconds 15)
G3-Settle 700
[void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @('(PlayedItems|UserData)', 7000)) })
$soUndo = Find-Ui -Name 'Undo' -Type 'Button'
if ($soUndo) { [void](Invoke-Element $soUndo) }
$soWork = Wait-Ui -Name ('Putting it back' + [char]0x2026) -Type 'Text' -Seconds 5
G3-Settle 700
G3-Check $soId 'close' 'while the Undo is being sent the notice says so, whole inside the window' (So-Inside $soWork) ''
So-Shot 'undo-under-way'
Step-Close "$soId-close"
$soCut = So-State
[void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
G3-Check $soId 'close' 'the close came before everything was back' ($soCut -ne $soWas) ''
$script:navPane = $null
Start-App 'startover_restart_ms'
$soPage = Wait-Until {
    if (Find-Ui -Id 'TxtUrl' -Type 'Edit') { 'server' }
    elseif ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Use Quick Connect')) { 'signin' }
    else { $p = [OffscreenUi]::NavPane($script:hwnd, $script:ui.Id); if ($p -and ([OffscreenUi]::NavItem($p, 'Home') -or (Find-Ui -Id 'TopTabsMenu'))) { 'home' } }
} -Seconds 30 -PollMs 150
if ($soPage -eq 'server') { Step-SignIn $false } elseif ($soPage -eq 'signin') { Step-SignIn $false -OnSignInPage }
$script:page = 'home'
$soHalf = Wait-Until { So-Halfway } -Seconds 3 -PollMs 200
$soSaid = Wait-Ui -Name 'Back as it was.' -Type 'Text' -Seconds 45
G3-Settle 700
G3-Check $soId 'close' 'the next start puts the rest back, and says so' ($soSaid -and (So-State) -eq $soWas) "opened on: $soPage; said: $([bool]$soSaid); as before: $((So-State) -eq $soWas)"
[void](Wait-Until { if (-not (So-Halfway)) { $true } } -Seconds 10 -PollMs 300)
$soLeft = So-Halfway
G3-Check $soId 'close' 'Home, read while half of it was back, has no next episode of that any more' (-not $soLeft) "before: $(if ($soHalf) { $soHalf } else { 'none shown' }); after: $(if ($soLeft) { $soLeft } else { 'none' })"
So-Shot 'undo-finished-after-restart'
