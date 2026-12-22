# Nixie 1.22 (accessibility audit, FR-2): on the Friends page, Answer, Don't add, Dismiss and Remove take their own row out of its list.
# Where the keyboard lands afterwards, read from the running Nixie as a screen reader is told (the focused element's name):
# the same button of the row that takes its place, else of the row before, else the page's first control.
# tools\ui-harness\rowfocus\run.ps1 starts the relay, the friends (the Core test RowFocusHarnessPeer) and this:
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Setting FriendInboxRelay=<it> -Then offscreen\then-122-rowfocus.ps1   (NIXIE_ROWFOCUS_PEER=<folder>)
#   1. Robin's link adds Robin and turns the inbox on; four people ask (Ava, Ben, Cleo, Dev), Robin sends three suggestions;
#   2. Don't add on the first row: the next row's Don't add;
#   3. Answer on the last row, yes in its window: once the window has closed, the row before's Answer (the least sure case);
#   4. Answer on a row, no in its window: the row stays, and so does the keyboard;
#   5. Answer on the first of two, yes: the next row's Answer; on the only row, yes: the page's first control;
#   6. Dismiss on the first suggestion: the next one's Dismiss, with Undo offered; again; on the only one: the page's first control;
#   7. Remove on the first friend: the next one's Remove; on the last: the one before; a held Enter removes one friend, not all;
#      on the only friend: the page's first control.
# Every press is a key posted to the window, as the keyboard's (Enter), never a UI Automation Invoke: Invoke moves no focus.
# Dot-sourced by drive.ps1: every name here starts with rf / Rf. ASCII only.
. (Join-Path $PSScriptRoot 'states-common.ps1')
$rfPeer = $env:NIXIE_ROWFOCUS_PEER
if (-not $rfPeer) { throw 'NIXIE_ROWFOCUS_PEER is not set: run tools\ui-harness\rowfocus\run.ps1' }
$rfTag = "$env:NIXIE_LAYOUT $env:NIXIE_THEME".Trim()
$rfFirst = 'Watch together (Beta)'
function Rf-File([string]$Name) { Join-Path $rfPeer $Name }
function Rf-Read([string]$Name, [double]$Seconds = 30) { Wait-Until { if (Test-Path -LiteralPath (Rf-File $Name)) { , @(Get-Content -LiteralPath (Rf-File $Name)) } } -Seconds $Seconds -PollMs 200 }
function Rf-Has([string]$Text, [double]$Seconds = 0.5) { [bool](Wait-Ui -Name $Text -Contains -OffscreenToo -Seconds $Seconds) }
# the names of the page's buttons that start with $Prefix, top to bottom (the list's rows in order)
function Rf-Rows([string]$Prefix) {
    $isButton = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd)
    @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $isButton) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like "$Prefix*" })
}
function Rf-Focus([string]$Name) {
    $b = Wait-Ui -Name $Name -Type 'Button' -OffscreenToo -Seconds 8
    if (-not $b) { return $false }
    [void][OffscreenUi]::SetFocus($b); Start-Sleep -Milliseconds 500
    $f = Focused-Element
    [bool]($f -and $f.name -eq $Name)
}
# the focused element's name once it is $Want (up to $Seconds), else what has the focus at the end ('nothing' when nothing has)
function Rf-Lands([string]$Want, [double]$Seconds = 6) {
    $got = Wait-Until { $f = Focused-Element; if ($f -and $f.name -eq $Want) { $f.name } } -Seconds $Seconds -PollMs 150
    if ($got) { return $got }
    $f = Focused-Element
    if ($f) { "$($f.name) ($($f.type))" } else { 'nothing' }
}
# Enter on the button named $Press, then where the keyboard is; $Dialog: the button to press (by keyboard) in the window that opens first
function Rf-Step([string]$What, [string]$Press, [string]$Want, [string]$Dialog) {
    if (-not (Rf-Focus $Press)) { Check "rowfocus122 [$rfTag]: $What" $false "could not put the keyboard on '$Press'"; return }
    Key 0x0D
    if ($Dialog) {
        $d = Wait-Ui -Name $Dialog -Type 'Button' -Seconds 10
        if (-not $d) { Check "rowfocus122 [$rfTag]: $What" $false "the window with '$Dialog' did not open"; return }
        Start-Sleep -Milliseconds 600
        [void][OffscreenUi]::SetFocus($d); Start-Sleep -Milliseconds 300
        Key 0x0D
        [void](Wait-Until { -not (Find-Ui -Name $Dialog -Type 'Button') } -Seconds 10 -PollMs 150)
    }
    $got = Rf-Lands $Want
    Check "rowfocus122 [$rfTag]: $What" ($got -eq $Want) "the keyboard is on: $got (wanted: $Want)"
}

# ---- 1. the lists
$rfRobin = @(Rf-Read 'robin.txt' 60)
Open-Nav 'Home'; Start-Sleep -Milliseconds 1500
$rfLink = Start-Process -FilePath $Exe -ArgumentList @('--data-dir', ('"' + $DataDir + '"'), '--link', ('"' + $rfRobin[0] + '"')) -PassThru
$null = $rfLink.Handle
if (-not $rfLink.WaitForExit(20000)) { try { $rfLink.Kill() } catch { } }
$rfAdd = Wait-Ui -Name 'Turn on and add' -Type 'Button' -Seconds 15
if ($rfAdd) { [void](Invoke-Element $rfAdd) }
Check "rowfocus122 [$rfTag]: Robin is added (the inbox is on)" (Rf-Has 'Added Robin' 15) ''
Open-Nav 'Friends'
[void](Wait-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo -Seconds 15)
$rfMine = Wait-Until { $b = Find-Ui -Name 'Your friend link' -Type 'Edit' -OffscreenToo; if ($b) { $v = $b.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; if ($v) { $v } } } -Seconds 10 -PollMs 200
[IO.File]::WriteAllText((Rf-File 'app-link.txt'), "$rfMine")
[void](Rf-Read 'asked.txt' 60)
[void](Rf-Read 'suggested.txt' 60)
$rfAsking = Wait-Until { $r = @(Rf-Rows 'Answer '); if ($r.Count -ge 4) { , $r } } -Seconds 40 -PollMs 300
Check "rowfocus122 [$rfTag]: four people ask, with the page open" ($rfAsking -and $rfAsking.Count -eq 4) "$($rfAsking -join ' | ')"
$rfSuggest = Wait-Until { $r = @(Rf-Rows 'Dismiss the suggestion'); if ($r.Count -ge 3) { , $r } } -Seconds 40 -PollMs 300
Check "rowfocus122 [$rfTag]: three suggestions show" ($rfSuggest -and $rfSuggest.Count -eq 3) "$(@($rfSuggest).Count)"
Start-Sleep -Milliseconds 700
Shot 'rowfocus-lists'

if ($rfAsking -and $rfAsking.Count -eq 4) {
    $rfWho = @($rfAsking | ForEach-Object { $_ -replace '^Answer ', '' })   # in the list's order
    # ---- 2. Don't add, first row
    Rf-Step "Don't add on the first row: the next row's Don't add" "Don't add $($rfWho[0])" "Don't add $($rfWho[1])"
    Check "rowfocus122 [$rfTag]: and that row is gone" (-not (Find-Ui -Name "Answer $($rfWho[0])" -Type 'Button' -OffscreenToo)) ''
    # ---- 3. Answer, last row, yes: after the window closes
    Rf-Step "Answer on the last row, then Add: the row before's Answer, once the window has closed" "Answer $($rfWho[3])" "Answer $($rfWho[2])" 'Add'
    Shot 'rowfocus-after-answer'
    # ---- 4. Answer, no: nothing goes
    Rf-Step "Answer, then Don't add in its window: the row stays and the keyboard is back on its Answer" "Answer $($rfWho[1])" "Answer $($rfWho[1])" "Don't add"
    # ---- 5. Answer, first of two, yes; then the only row
    Rf-Step "Answer on the first of two, then Add: the next row's Answer" "Answer $($rfWho[1])" "Answer $($rfWho[2])" 'Add'
    Rf-Step "Answer on the only row, then Add: the page's first control" "Answer $($rfWho[2])" $rfFirst 'Add'
}

# ---- 6. Dismiss (before the friends are removed: a friend's suggestions go with the friend)
$rfSuggest = @(Rf-Rows 'Dismiss the suggestion')
if ($rfSuggest.Count -ge 3) {
    # the three have one name (all from Robin): told apart by their place, so the keyboard is put on each by Tab from the one before
    $rfAll = { @(Rf-Rows 'Dismiss the suggestion').Count }
    [void](Rf-Focus $rfSuggest[0])
    Key 0x0D; Start-Sleep -Milliseconds 1200
    $rfF = Focused-Element
    Check "rowfocus122 [$rfTag]: Dismiss on the first suggestion: the next one's Dismiss" ($rfF -and $rfF.name -eq $rfSuggest[1] -and (& $rfAll) -eq 2) "the keyboard is on: $(if ($rfF) { $rfF.name } else { 'nothing' }); $(& $rfAll) left"
    Check "rowfocus122 [$rfTag]: and Undo is offered" ([bool](Find-Ui -Name 'Undo dismiss' -Type 'Button' -OffscreenToo)) ''
    Key 0x0D; Start-Sleep -Milliseconds 1200
    $rfF = Focused-Element
    Check "rowfocus122 [$rfTag]: Dismiss again: the one that is left" ($rfF -and $rfF.name -eq $rfSuggest[2] -and (& $rfAll) -eq 1) "the keyboard is on: $(if ($rfF) { $rfF.name } else { 'nothing' }); $(& $rfAll) left"
    Key 0x0D
    $rfGot = Rf-Lands $rfFirst
    Check "rowfocus122 [$rfTag]: Dismiss on the only suggestion: the page's first control" ($rfGot -eq $rfFirst -and (& $rfAll) -eq 0) "the keyboard is on: $rfGot"
    Shot 'rowfocus-no-suggestions'
} else {
    Check "rowfocus122 [$rfTag]: suggestions to dismiss" $false "$($rfSuggest.Count) show"
}

# ---- 7. Remove
$rfFriends = Wait-Until { $r = @(Rf-Rows 'Remove '); if ($r.Count -ge 4) { , $r } } -Seconds 20 -PollMs 300
Check "rowfocus122 [$rfTag]: four friends to remove (Robin and the three added)" ($rfFriends -and $rfFriends.Count -eq 4) "$($rfFriends -join ' | ')"
if ($rfFriends -and $rfFriends.Count -eq 4) {
    Rf-Step "Remove on the first friend: the next one's Remove" $rfFriends[0] $rfFriends[1]
    Rf-Step "Remove on the last friend: the one before's Remove" $rfFriends[3] $rfFriends[2]
    # a held Enter: the press, then four of the keyboard's repeats (bit 30: the key was down), then the key up
    if (Rf-Focus $rfFriends[1]) {
        Key 0x0D
        $rfScan = [OffscreenUi]::ScanCode(0x0D)
        foreach ($rfI in 1..4) {
            Start-Sleep -Milliseconds 120
            [void][OffscreenUi]::PostMessage($script:lastKeyWindow, 0x0100, [IntPtr]0x0D, [IntPtr][long](1 -bor ($rfScan -shl 16) -bor (1 -shl 30)))
        }
        [void][OffscreenUi]::PostMessage($script:lastKeyWindow, 0x0101, [IntPtr]0x0D, [IntPtr][long](1 -bor ($rfScan -shl 16) -bor (1 -shl 30) -bor 0x80000000))
        Start-Sleep -Milliseconds 1500
        $rfLeft = @(Rf-Rows 'Remove ')
        Check "rowfocus122 [$rfTag]: a held Enter removes one friend, not the list" ($rfLeft.Count -eq 1 -and $rfLeft[0] -eq $rfFriends[2]) "left: $($rfLeft -join ' | ')"
        $rfGot = Rf-Lands $rfFriends[2]
        Check "rowfocus122 [$rfTag]: and the keyboard is on the friend that is left" ($rfGot -eq $rfFriends[2]) "the keyboard is on: $rfGot"
    }
    Rf-Step "Remove on the only friend: the page's first control" $rfFriends[2] $rfFirst
    Shot 'rowfocus-no-friends'
}
[IO.File]::WriteAllText((Rf-File 'stop'), '')
