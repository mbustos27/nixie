# The basics gate (Nixie 1.12.3, class 4, owner small1123): a Home row that fails alone (QOL pass 2, item 20). The fake server
# answers 500 to one library's "New in" read (Documentaries: the manifest's LatencyRule on /Items/Latest with its id) from the
# start, so nothing is saved for it. 1.12.2 took the row off the page and only logged it. Checked, as drawn:
#   1. the row keeps its place with its title, "Nixie couldn't load this row just now." and Try again (Narrator: "Try again: New
#      in Documentaries"), both drawn, side by side with no overlap; the other rows loaded (it failed alone);
#   2. the first press (GATE_RETRY_FIRST: 'mouse' or 'keyboard') while the server still fails: one request, the line and Try
#      again again, still Home (no item page, nothing else opened);
#   3. the server answers again (the rule cleared through the fake's /__harness/latency); the second press, by the other input:
#      one request, the line gone and the row's cards drawn under its title, still Home; by the keyboard, the keyboard on the
#      row's first card (the line it was on is gone).
#   The keyboard comes to Try again as a user's does, from the row above: Down (GATE_RETRY_KEYS=arrows, then Enter) or the
#   gamepad's D-pad down (GATE_RETRY_KEYS=gamepad, then A); before 1.12.3's ShelfRow.NextStop it went past the line to the row
#   below. After a failing keyboard press, Up and Down again: off the line to the row above and back; then Enter (or A) held,
#   its auto-repeats posted as a held key sends them: one request (the review of wip/1122-small, Minor 5: one a repeat, on a
#   server that fails at once). A click is the dev build's pointer hook (posted clicks never reach WinUI off-screen:
#   g2-common.ps1), so the entries are Dev.
#   2b. (1.14.5, BH-1123-m1) Home opened again (Movies, then Home) while the server still fails: the row's line and Try again in
#      its place (the saved page was fresh for five minutes and dropped the row), and no Continue watching or Next up read (the
#      page isn't refreshed whole for one row; the row alone is asked after its wait).
#   GATE_RETRY_MODE=undo (the review's Minor 3): the failing row is the page's last stop (GATE_RETRY_LIBRARY: Anime, the last
#   library), a Continue watching card removed by its menu shows Home's notice with Undo, and Down (or the D-pad) from Try again
#   goes to that Undo, as from a row (BH-112-M2: the gamepad's only way to it); Up from Undo comes back to Try again.
# Dot-sourced by drive.ps1: every name here starts with gc / Gc. ASCII only.
$gcId = if ($env:GATE_ID) { $env:GATE_ID } else { 'home-row-retry' }
$gcMode = if ($env:GATE_RETRY_MODE -eq 'undo') { 'undo' } else { 'presses' }
$gcFirst = if ($env:GATE_RETRY_FIRST -eq 'keyboard') { 'keyboard' } else { 'mouse' }
$gcSecond = if ($gcFirst -eq 'mouse') { 'keyboard' } else { 'mouse' }
$gcPad = $env:GATE_RETRY_KEYS -eq 'gamepad'
$gcDownVk = if ($gcPad) { 0xCC } else { 0x28 }   # VK_GAMEPAD_DPAD_DOWN, VK_DOWN
$gcUpVk = if ($gcPad) { 0xCB } else { 0x26 }     # VK_GAMEPAD_DPAD_UP, VK_UP
$gcPressVk = if ($gcPad) { 0xC3 } else { 0x0D }  # VK_GAMEPAD_A, Enter
$gcKeys = if ($gcPad) { 'the gamepad (D-pad, A)' } else { 'the keyboard (Down, Enter)' }
$gcPressName = if ($gcPad) { 'A' } else { 'Enter' }
# the failing library: its name and the first 8 of the fake's id of its view (library.py _id("view", <name>)); the manifest's
# LatencyRule fails the same id
$gcLibrary = if ($env:GATE_RETRY_LIBRARY) { $env:GATE_RETRY_LIBRARY } else { 'Documentaries' }
$gcLibraryId = if ($env:GATE_RETRY_LIBRARY_ID) { $env:GATE_RETRY_LIBRARY_ID } else { '4443d2c9' }
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\chord-keys.ps1') }
# Nixie 1.13 (D1): GATE_RETRY_ROW names a merged row ("New films": every film library's read failing, GATE_RETRY_LIBRARY_ID a
# pattern of their ids) and GATE_RETRY_READS its reads a press (one a library); by default a library's own row (the manifest's
# entries seed "A New in row for each library" on)
$gcRow = if ($env:GATE_RETRY_ROW) { $env:GATE_RETRY_ROW } else { "New in $gcLibrary" }
$gcPerPress = if ($env:GATE_RETRY_READS) { [int]$env:GATE_RETRY_READS } else { 1 }
$gcPerPressSaid = if ($gcPerPress -eq 1) { 'one request' } else { "$gcPerPress requests (one a library)" }
$gcLine = "Nixie couldn't load this row just now."
$gcButtonName = "Try again: $gcRow"

if (-not ('GcPointer' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class GcPointer {
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  public static bool Send(IntPtr main, int kind, int x, int y) {
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)kind, (IntPtr)(long)((uint)(x & 0xFFFF) | ((uint)(y & 0xFFFF) << 16)));
  }
}
"@
}

function Gc-Button { Find-Ui -Name $gcButtonName -Type 'Button' }
# the row's line in view: the page scrolled down in steps until Try again is drawn (Home's rows exist once scrolled to)
function Gc-ScrollToButton {
    foreach ($p in 0, 15, 30, 45, 60, 75, 90, 100) {
        $b = Gc-Button
        if ($b -and -not $b.Current.IsOffscreen -and -not $b.Current.BoundingRectangle.IsEmpty) { return $b }
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $p)
        Start-Sleep -Milliseconds 400
    }
    $b = Gc-Button
    if ($b -and -not $b.Current.IsOffscreen) { return $b }
    $null
}
function Gc-Rect($e) { if ($e) { try { $r = $e.Current.BoundingRectangle; if (-not $r.IsEmpty) { return $r } } catch {} }; $null }
function Gc-Say-Rect($r) { if ($r) { "{0},{1} {2}x{3}" -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height } else { 'not drawn' } }
function Gc-Focused { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { $f | ConvertFrom-Json } }
function Gc-Say-Focused { $j = Gc-Focused; if ($j) { "'$($j.name)' ($($j.type)) at $(@($j.rect) -join ',')" } else { 'nothing' } }
# the Latest reads of the failing library since a mark (any status: a failing one comes back with no route)
function Gc-Reads($Mark) {
    @(Get-Requests $Mark | Where-Object {
            $_.path -match '/Items/Latest$' -and (Get-Origin $_) -eq 'ui' -and
            (@($_.query.PSObject.Properties | Where-Object { $_.Name -ieq 'parentid' } | ForEach-Object { $_.Value }) -join ' ') -match $gcLibraryId
        })
}
# an item page opened (the press reached a card underneath): its Full details
function Gc-ItemPage { Find-Ui -Name 'Full details' -Type 'Button' -Contains }
$gcCardClasses = [System.Windows.Automation.Condition[]]@('BaseItemDtoCard', 'EditorialPoster', 'EditorialStill' | ForEach-Object {
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty, $_) })
function Gc-Cards { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, [System.Windows.Automation.OrCondition]::new($gcCardClasses)) | ForEach-Object { $r = Gc-Rect $_; if ($r) { [pscustomobject]@{ E = $_; R = $r } } }) }
# the card of the row just above the line, nearest the line's column
function Gc-CardAbove($LineRect) {
    $above = @(Gc-Cards | Where-Object { $_.R.Bottom -le $LineRect.Top })
    if (-not $above) { return $null }
    $lowest = ($above | ForEach-Object { $_.R.Top } | Measure-Object -Maximum).Maximum
    ($above | Where-Object { [Math]::Abs($_.R.Top - $lowest) -lt 4 } | Sort-Object { [Math]::Abs(($_.R.Left + $_.R.Width / 2) - $LineRect.Left) } | Select-Object -First 1).E
}
# Try again reached and pressed: by the hook's click, or by the keys from the row above (a card there given the focus first)
function Gc-Press([string]$How, $Button) {
    $r = Gc-Rect $Button
    if ($How -eq 'mouse') {
        [void][GcPointer]::Send($script:hwnd, 1, [int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
        return @{ How = 'clicked'; Reached = $true }
    }
    $card = Gc-CardAbove $r
    if (-not $card) { return @{ How = 'no card above the line'; Reached = $false } }
    [void][OffscreenUi]::SetFocus($card)
    Start-Sleep -Milliseconds 400
    $from = Gc-Say-Focused
    Key $gcDownVk
    $on = Wait-Until { $j = Gc-Focused; if ($j -and $j.name -eq $gcButtonName) { $j } } -Seconds 3 -PollMs 150
    $reached = [bool]$on
    $where = Gc-Say-Focused
    if ($reached) { Key $gcPressVk }
    @{ How = "from $from, down: the keyboard on $where"; Reached = $reached }
}
# the press key held: its down, then auto-repeats (lParam bit 30, as Windows sends a held key's) a little apart, then its up
function Gc-Hold([int]$Repeats = 6) {
    [void][ChordKeys]::Key((CK-Target), $gcPressVk, $false, $false, $false, $false, $true)
    for ($i = 0; $i -lt $Repeats; $i++) {
        Start-Sleep -Milliseconds 150
        [void][ChordKeys]::Key((CK-Target), $gcPressVk, $false, $false, $false, $true, $true)
    }
    Start-Sleep -Milliseconds 150
    [ChordKeys]::Up((CK-Target), $gcPressVk)
}
# Continue watching's first card removed by its menu (the menu key; Shift+F10 can't be posted): Home's notice with Undo
function Gc-RemoveFromContinue {
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
    Start-Sleep -Milliseconds 600
    $list = Find-Ui -Name 'Continue watching' -Type 'List'
    if (-not $list) { return 'no Continue watching row' }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    $card = $list.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if (-not $card) { return 'no card in Continue watching' }
    [void][OffscreenUi]::SetFocus($card)
    Start-Sleep -Milliseconds 500
    Key 0x5D
    $item = Wait-Ui -Name 'Remove from Continue watching' -Type 'MenuItem' -Seconds 4
    if (-not $item) { Key 0x1B; return 'no "Remove from Continue watching" in its menu' }
    [void](Invoke-Element $item)
    if (-not (Wait-Ui -Name 'Undo' -Type 'Button' -Seconds 4)) { return 'no Undo after the removal' }
    $null
}

# ---- 1. the line in the row's place, drawn -----------------------------------------------------------------------------------
$gcLoaded = Wait-Until { $n = [OffscreenUi]::CountByClass($script:hwnd, $script:ui.Id, @('BaseItemDtoCard', 'EditorialPoster', 'EditorialStill', 'Shimmer'))
    if (($n['BaseItemDtoCard'] + $n['EditorialPoster'] + $n['EditorialStill']) -gt 0 -and $n['Shimmer'] -eq 0) { $n } } -Seconds 60 -PollMs 250
Check "${gcId}: Home's other rows loaded (the row failed alone)" ([bool]$gcLoaded) $(if ($gcLoaded) { "$($gcLoaded['BaseItemDtoCard'] + $gcLoaded['EditorialPoster'] + $gcLoaded['EditorialStill']) cards, no placeholder" } else { 'placeholders left or no card' })
$gcButton = Wait-Until { Gc-ScrollToButton } -Seconds 30 -PollMs 500
$gcText = Find-Ui -Name $gcLine -Type 'Text'
$gcTitle = Find-Ui -Name $gcRow -Type 'Text' -OffscreenToo
$gcB = Gc-Rect $gcButton; $gcT = Gc-Rect $gcText
$gcApart = $gcB -and $gcT -and ($gcT.Right -le $gcB.Left -or $gcB.Right -le $gcT.Left -or $gcT.Bottom -le $gcB.Top -or $gcB.Bottom -le $gcT.Top)
Check "${gcId}: '$gcRow' keeps its place: its title, '$gcLine' and Try again (named '$gcButtonName'), drawn apart" ([bool]$gcButton -and [bool]$gcText -and [bool]$gcTitle -and $gcApart) `
    "title: $([bool]$gcTitle); line $(Gc-Say-Rect $gcT); Try again $(Gc-Say-Rect $gcB)"
Shot "$gcId-line"
if (-not $gcButton) { return }

# ---- undo: Down from Try again, the page's last stop, to the notice's Undo -------------------------------------------------------
if ($gcMode -eq 'undo') {
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 100)
    Start-Sleep -Milliseconds 800
    $gcLineR = Gc-Rect (Gc-Button)
    $gcBelow = @(Gc-Cards | Where-Object { $gcLineR -and $_.R.Top -ge $gcLineR.Bottom })
    Check "${gcId}: '$gcRow' is the page's last row (no card drawn below its line, the page at its end)" ([bool]$gcLineR -and $gcBelow.Count -eq 0) `
        "$($gcBelow.Count) card(s) below the line at $(Gc-Say-Rect $gcLineR)"
    Shot "$gcId-end"
    # Try again found first: the notice shows for 10 s from the removal, and finding the line again (scrolled, read through UI
    # Automation) took 25 s under load
    $gcButton = Gc-Button
    $gcNo = Gc-RemoveFromContinue
    $gcAt = Get-Date
    Check "${gcId}: a Continue watching card removed by its menu: Home's notice with Undo" (-not $gcNo) $(if ($gcNo) { $gcNo } else { 'Undo shown' })
    if ($gcNo -or -not $gcButton) { return }
    [void][OffscreenUi]::SetFocus($gcButton)
    $gcOn = Wait-Until { $j = Gc-Focused; if ($j -and $j.name -eq $gcButtonName) { $j } } -Seconds 3 -PollMs 100
    $gcOnSaid = Gc-Say-Focused
    Key $gcDownVk
    $gcUndo = Wait-Until { $j = Gc-Focused; if ($j -and $j.name -eq 'Undo') { $j } } -Seconds 3 -PollMs 100
    Check "${gcId}: by $gcKeys, Down from Try again (the page's last stop) goes to the notice's Undo" ([bool]$gcOn -and [bool]$gcUndo) `
        ("on Try again: {0}; Down: {1} ({2:0.0} s after the removal)" -f $gcOnSaid, (Gc-Say-Focused), ((Get-Date) - $gcAt).TotalSeconds)
    Shot "$gcId-undo"
    if ($gcUndo) {
        Key $gcUpVk
        $gcBack = Wait-Until { $j = Gc-Focused; if ($j -and $j.name -eq $gcButtonName) { $j } } -Seconds 3 -PollMs 150
        Check "${gcId}: by $gcKeys, Up from the notice's Undo comes back to Try again" ([bool]$gcBack) "Up: $(Gc-Say-Focused)"
    }
    return
}

# ---- 2. the first press while the server still fails -----------------------------------------------------------------------
$gcMark = Get-Mark
$gcP = Gc-Press $gcFirst $gcButton
Say "${gcId}: first press by $gcFirst ($($gcP.How)), the server still failing"
if ($gcFirst -eq 'keyboard') { Check "${gcId}: by $gcKeys, Down from the row above stops at Try again (not the row past it)" $gcP.Reached $gcP.How }
[void](Wait-Until { if ((Gc-Reads $gcMark).Count -ge $gcPerPress) { $true } } -Seconds 10 -PollMs 200)
Start-Sleep -Seconds 2
$gcReads = @(Gc-Reads $gcMark)
$gcAgain = Wait-Until { $b = Gc-Button; $t = Find-Ui -Name $gcLine -Type 'Text'; if ($b -and $t) { $b } } -Seconds 10 -PollMs 200
Check "${gcId}: Try again by $gcFirst while the server fails: $gcPerPressSaid, the line and Try again again, still Home" ($gcReads.Count -eq $gcPerPress -and [bool]$gcAgain -and -not (Gc-ItemPage)) `
    "$($gcReads.Count) request(s) ($(@($gcReads | ForEach-Object { $_.status }) -join ', ')); the line again: $([bool]$gcAgain); an item page: $([bool](Gc-ItemPage))"
if (-not $gcAgain) { return }
if ($gcFirst -eq 'keyboard' -and $gcP.Reached) {
    # the way off the line and back: Up to the row above, Down to Try again
    $gcLineTop = (Gc-Rect $gcAgain).Top
    Key $gcUpVk
    $gcUp = Wait-Until { $j = Gc-Focused; if ($j -and $j.rect -and $j.rect[1] + $j.rect[3] -le $gcLineTop -and $j.name -ne $gcButtonName) { $j } } -Seconds 3 -PollMs 150
    $gcUpSaid = Gc-Say-Focused
    Key $gcDownVk
    $gcBack = Wait-Until { $j = Gc-Focused; if ($j -and $j.name -eq $gcButtonName) { $j } } -Seconds 3 -PollMs 150
    Check "${gcId}: by $gcKeys, Up from Try again goes to the row above, Down comes back to it" ([bool]$gcUp -and [bool]$gcBack) "Up: $gcUpSaid; Down: $(Gc-Say-Focused)"
    if ($gcBack) {
        # held: the server fails at once, so each repeat would come after the answer
        $gcMark = Get-Mark
        Gc-Hold
        Start-Sleep -Seconds 2
        $gcReads = @(Gc-Reads $gcMark)
        $gcStill = Wait-Until { $b = Gc-Button; $t = Find-Ui -Name $gcLine -Type 'Text'; if ($b -and $t) { $b } } -Seconds 5 -PollMs 200
        Check "${gcId}: $gcPressName held on Try again (6 auto-repeats) while the server fails: $gcPerPressSaid, the line and Try again again" ($gcReads.Count -eq $gcPerPress -and [bool]$gcStill) `
            "$($gcReads.Count) request(s) ($(@($gcReads | ForEach-Object { $_.status }) -join ', ')); the line again: $([bool]$gcStill)"
    }
}

# ---- 2b. Nixie 1.14.5 (BH-1123-m1): Home opened again within five minutes, the server still failing ----------------------------
# The saved page was taken for fresh and never keeps a failed row: the row was gone, its Try again with it, and nothing was asked.
# Movies, then Home, on the top bar: the row's line and Try again in its place; and (the review of wip/1145-minors, Minor 5) the page
# not asked again whole for it: no Continue watching or Next up read (that row alone is asked, after its wait: HomeViewModelTests).
$gcMark = Get-Mark
try {
    Open-Nav 'Movies'; $script:page = 'library:Movies'
    Start-Sleep -Seconds 2
    Open-Nav 'Home'; $script:page = 'home'
    $gcNav = ''
}
catch { $gcNav = " (the top bar: $($_.Exception.Message))" }
$gcRevisit = Wait-Until { Gc-ScrollToButton } -Seconds 20 -PollMs 500
Start-Sleep -Seconds 2
$gcReads = @(Gc-Reads $gcMark)
$gcWhole = @(Get-Requests $gcMark | Where-Object { (Get-Origin $_) -eq 'ui' -and $_.path -match '/(UserItems/Resume|Shows/NextUp)$' })
Check "${gcId}: Home opened again (Movies, then Home) while the server fails: '$gcRow' keeps its line and Try again in its place, and the page isn't asked again whole" `
    ([bool]$gcRevisit -and [bool](Find-Ui -Name $gcLine -Type 'Text') -and $gcWhole.Count -eq 0 -and -not $gcNav) `
    "the row asked $($gcReads.Count) time(s) ($(@($gcReads | ForEach-Object { $_.status }) -join ', ')); Continue watching / Next up read $($gcWhole.Count) time(s); Try again: $(Gc-Say-Rect (Gc-Rect $gcRevisit))$gcNav"
Shot "$gcId-revisit"
if (-not $gcRevisit) { return }

# ---- 3. the server answers again: the second press, by the other input ------------------------------------------------------
[void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
$gcButton = Wait-Until { Gc-ScrollToButton } -Seconds 10 -PollMs 300
$gcAbove = Gc-Rect $gcButton
$gcMark = Get-Mark
$gcP = Gc-Press $gcSecond $gcButton
Say "${gcId}: second press by $gcSecond ($($gcP.How)), the server answering"
if ($gcSecond -eq 'keyboard') { Check "${gcId}: by $gcKeys, Down from the row above stops at Try again (not the row past it)" $gcP.Reached $gcP.How }
$gcGone = Wait-Until { if (-not (Gc-Button) -and -not (Find-Ui -Name $gcLine -Type 'Text' -OffscreenToo)) { $true } } -Seconds 15 -PollMs 200
Start-Sleep -Seconds 2
$gcReads = @(Gc-Reads $gcMark)
$gcTitleR = Gc-Rect (Find-Ui -Name $gcRow -Type 'Text')
# the row's cards: a card drawn just under its title (where the line was)
$gcCards = @(Gc-Cards | Where-Object { $gcTitleR -and $_.R.Top -ge $gcTitleR.Top -and $_.R.Top -le $gcTitleR.Bottom + 160 })
Check "${gcId}: Try again by $gcSecond with the server answering: $gcPerPressSaid, the line gone, the row's cards under its title, still Home" `
    ([bool]$gcGone -and $gcReads.Count -eq $gcPerPress -and $gcCards.Count -gt 0 -and -not (Gc-ItemPage)) `
    "the line gone: $([bool]$gcGone); $($gcReads.Count) request(s) ($(@($gcReads | ForEach-Object { $_.status }) -join ', ')); $($gcCards.Count) card(s) under '$gcRow' (title $(Gc-Say-Rect $gcTitleR)); an item page: $([bool](Gc-ItemPage))"
if ($gcSecond -eq 'keyboard') {
    # a card (a list item: Editorial's posters too), never the row's See all, under the title where the line was
    # and the first: the leftmost of the row's cards drawn
    $gcFirstLeft = if ($gcCards) { ($gcCards | ForEach-Object { $_.R.Left } | Measure-Object -Minimum).Minimum } else { -1000 }
    $gcOn = Wait-Until { $j = Gc-Focused; if ($j -and $j.type -eq 'ListItem' -and $j.rect -and $gcTitleR -and $j.rect[1] -ge $gcTitleR.Top -and $j.rect[1] -le $gcTitleR.Bottom + 160 -and
            [Math]::Abs($j.rect[0] - $gcFirstLeft) -le 30) { $j } } -Seconds 5 -PollMs 200
    Check "${gcId}: by $gcKeys, the keyboard goes on to the row's first card (the line it was on is gone)" ([bool]$gcOn) `
        "the keyboard on: $(Gc-Say-Focused); Try again was at $(Gc-Say-Rect $gcAbove)"
}
Shot "$gcId-cards"
