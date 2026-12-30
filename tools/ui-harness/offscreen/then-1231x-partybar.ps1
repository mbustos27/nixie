# Nixie 1.23.12 (Watch together): the party's bar in every state it has, on real pages, wide and narrow: drawn whole, inside the window, over nothing, its
# words not cut, the keyboard not taken as it comes and given back as it goes. The party is a dev build's stand-in (Services\HarnessParty.cs), read from the
# file NIXIE_HARNESS_PARTY names (set it before run-offscreen.ps1, outside the repository). Dot-sourced by drive.ps1: names start with pb / Pb. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
if (-not $env:NIXIE_HARNESS_PARTY) { throw 'NIXIE_HARNESS_PARTY is not set: a file outside the repository' }
$pbTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
function Pb-Set([string[]]$View) { [IO.File]::WriteAllText($env:NIXIE_HARNESS_PARTY, ($View -join "`n")); Start-Sleep -Milliseconds 900 }
function Pb-Rect([string]$Id, [string]$Type) { $e = Find-Ui -Id $Id -Type $Type; if ($e) { $e.Current.BoundingRectangle } }
function Pb-Focus { $f = Focused-Element; if ($f) { "$($f.type) '$($f.name)'" } else { 'nothing' } }
$pbLong = 'Alexandria-Montgomery Fitzwillia'   # 32 characters, the most a friend's name has
$pbStates = @(
    , @('Inviting', 'Sam', 'Waiting for Sam to join.', '', '', '1')
    , @('WaitingForTitle', 'Sam', 'Waiting for Sam to start something.', 'Whatever either of you plays starts for both.', '', '1')
    , @('Starting', $pbLong, "$pbLong is watching The Long Winter of the Northern Lighthouse Keepers S12 E104.", 'Starting it here.', '', '1')
    , @('TitleMissing', $pbLong, "$pbLong is watching something that isn't available here.", 'The party goes on.', '', '1')
    , @('AskToSwitch', $pbLong, "$pbLong started The Long Winter of the Northern Lighthouse Keepers S12 E104.", 'You''re watching something else.', 'Watch it too', '1')
    , @('Reconnecting', 'Sam', 'Reconnecting to Sam.', '', '', '1')
    , @('Ended', 'Sam', 'The watch party ended: Sam left.', '', '', '0')
)
function Pb-Look([string]$Size) {
    foreach ($v in $pbStates) {
        $before = Pb-Focus
        Pb-Set $v
        $line = Pb-Rect 'PartyBarLine' 'Text'; $leave = Pb-Rect 'PartyBarLeave' 'Button'; $act = Pb-Rect 'PartyBarAction' 'Button'
        $g = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$g)
        $all = @($line, $leave, $act | Where-Object { $_ })
        $inside = $all.Count -and -not @($all | Where-Object { $_.Left -lt $g.L -or $_.Right -gt $g.R -or $_.Bottom -gt $g.B -or $_.Width -lt 20 -or $_.Height -lt 12 }).Count
        $clash = @(for ($i = 0; $i -lt $all.Count; $i++) { for ($j = $i + 1; $j -lt $all.Count; $j++) { if ([System.Windows.Rect]::Intersect($all[$i], $all[$j]).Width -gt 1 -and [System.Windows.Rect]::Intersect($all[$i], $all[$j]).Height -gt 1) { 1 } } }).Count
        $want = [bool]$leave -eq ($v[5] -eq '1') -and [bool]$act -eq [bool]$v[4]
        Check "party bar [$pbTag] $Size $($v[0]): drawn whole, its buttons as they should be, nothing over another" ([bool]$line -and $inside -and -not $clash -and $want) ($(if ($line) { "line $([int]$line.Left)-$([int]$line.Right) x $([int]$line.Top)-$([int]$line.Bottom)" } else { 'no line' }) + "; Leave: $([bool]$leave); action: $([bool]$act)")
        $after = Pb-Focus
        Check "party bar [$pbTag] $Size $($v[0]): it takes no keyboard" ($after -eq $before) "before: $before; after: $after"
        Shot "bar-$Size-$($v[0])"
    }
}
Open-Nav 'Home'; Start-Sleep -Seconds 2
Pb-Look 'wide'
# the keyboard on Leave as the party goes: back on the page
Pb-Set $pbStates[1]
$pbLeave = Find-Ui -Id 'PartyBarLeave' -Type 'Button'
if ($pbLeave) { [void][OffscreenUi]::SetFocus($pbLeave); Start-Sleep -Milliseconds 400 }
$pbOn = Pb-Focus
Pb-Set @('')
Check "party bar [$pbTag]: gone with the party, and the keyboard is on the page again" ($pbOn -like "*Leave the watch party*" -and -not (Find-Ui -Id 'PartyBarLine' -Type 'Text') -and (Pb-Focus) -notin 'nothing', $pbOn) "on Leave: $pbOn; then: $(Pb-Focus)"
[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 640, 800); Start-Sleep -Seconds 1
Pb-Look 'narrow'
Pb-Set @('')
# the close with a party on, the bar in view (drive.ps1's close step: a clean exit, not the close crash): in the player with
# its question in Classic and Editorial, on a page in Cinematic and Drive-in
[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1280, 800); Start-Sleep -Seconds 1
if ($pbTag -match 'Classic|Editorial') {
    Step-Season $false
    [void](Invoke-Element (Find-EpisodeRow)); $script:page = 'player'
    [void](Wait-Until { Find-Ui -Id 'MpvLeaveButton' -OffscreenToo } -Seconds 40 -PollMs 300); Start-Sleep -Seconds 3
}
Pb-Set $pbStates[4]   # AskToSwitch
Shot 'bar-at-the-close'
Check "party bar [$pbTag]: in view as the app closes" ([bool](Find-Ui -Id 'PartyBarAction' -Type 'Button')) "on: $script:page"
