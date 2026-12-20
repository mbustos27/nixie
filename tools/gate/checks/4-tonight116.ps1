# The basics gate (Nixie 1.16, Collections' Tonight's pick): the pick's Play, Details and Another, and how fast the page and the pick
# come, on the fake server's silo-native profile only (never a real server). A -Then script of run-offscreen.ps1, after
# 2-silo111-add.ps1's sign-in (-Before); the manifest (tools\gate\manifest\tonight116.psd1) runs it with a real-sized library
# (FAKESERVER_BIG_LIBRARY=25000, about 25,000 titles) so the timings are the design rules' 1 to 3 at scale.
#   1. Collections opens: Tonight's pick shows (Play, Details, Another), the keyboard on Play, and its rows of unwatched titles;
#      the pick and its rows come in a stated time, from the index
#   2. Another (keyboard, Tab to it, Enter): the pick changes, no read of the library (only the one title's own item)
#   3. Details (keyboard): the pick's item page opens; Back returns to Collections, the pick as it was
#   4. Play (keyboard): the player page opens and the backend starts native playback of THAT title; Back leaves, to Collections
#   5. Play (mouse): the same, once more
# Dot-sourced by drive.ps1: every name here starts with t116 / T116-. ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')
. (Join-Path $PSScriptRoot '..\gate-common.ps1')
$t116Id = if ($env:GATE_ID) { $env:GATE_ID } else { 'tonight116' }
$t116A = [System.Windows.Automation.AutomationElement]

function T116-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "${t116Id}: $What" $Ok $Detail }
function T116-Focus {
    $cond = New-Object System.Windows.Automation.PropertyCondition($t116A::HasKeyboardFocusProperty, $true)
    $el = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond)) | Where-Object { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } | Select-Object -First 1
    if ($el) { $el.Cached.Name } else { '' }
}
function T116-Button([string]$Prefix) { [OffscreenUi]::FindButtonLike($script:hwnd, $script:ui.Id, $Prefix, '') }
function T116-PlayName { $b = T116-Button 'Play '; if ($b) { "$($b.Cached.Name)" } else { '' } }
function T116-Log([string]$Pattern) {
    @(Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | ForEach-Object {
            Get-Content -LiteralPath $_.FullName -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match $Pattern }
        })
}
# the ms a log line gives ("... made in 123 ms", "... rows in 123 ms"), the last one
function T116-Ms([string]$Pattern) { $l = @(T116-Log $Pattern) | Select-Object -Last 1; if ("$l" -match ' in (\d+) ms') { [int]$Matches[1] } else { -1 } }
# the content ids the native API was asked an item for since the mark
function T116-ItemsAsked($Mark) { @(S111-Requests 'native-item' $Mark | ForEach-Object { ($_.path -split '/')[-1] }) }
# the dev build's pointer hook (HarnessPointer.cs; run-offscreen sets NIXIE_HARNESS_POINTER=1): a click at a screen point
if (-not ('T116Pointer' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class T116Pointer {
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  public static bool Send(IntPtr main, int kind, int x, int y) {
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)kind, (IntPtr)(long)((uint)(x & 0xFFFF) | ((uint)(y & 0xFFFF) << 16)));
  }
}
"@
}
# the fake has had no request for $Seconds (the index's background reading at a first start has finished): what is asked after is the key's
function T116-Quiet([double]$Seconds = 2.5, [double]$Max = 60) {
    $end = (Get-Date).AddSeconds($Max); $n = -1; $since = Get-Date
    while ((Get-Date) -lt $end) {
        $now = (Get-Item -LiteralPath (Join-Path $Out 'server\requests.jsonl')).Length
        if ($now -ne $n) { $n = $now; $since = Get-Date } elseif (((Get-Date) - $since).TotalSeconds -ge $Seconds) { return $true }
        Start-Sleep -Milliseconds 300
    }
    $false
}
function T116-Leave {
    Key 0xA6
    $back = Wait-Until { if (T116-Button 'Play ') { $true } } -Seconds 20 -PollMs 200
    Start-Sleep -Milliseconds 800
    [bool]$back
}
# Play pressed one way or the other: the player page opens and a native start for the pick's title reaches the backend's report
function T116-PlayCase([string]$How, [string]$PickId, [scriptblock]$Press) {
    $at = Get-Epoch
    & $Press
    $gone = Wait-Until { if (-not (T116-Button 'Play ')) { $true } } -Seconds 30 -PollMs 200
    $start = Wait-Until { S111-Reports 'NativeStart' $at | Select-Object -First 1 } -Seconds 40 -PollMs 300
    $lit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 150
    T116-Check "Play ($How) opens the player page" ([bool]$gone -and [bool]$lit) "pick page gone: $([bool]$gone); video $lit% not black"
    $same = $start -and $PickId -and ("$($start.content_id)" -eq $PickId)
    T116-Check "Play ($How) starts native playback of that title (the backend's start names the pick's item)" ([bool]$same) $(if ($start) { "started $($start.content_id), pick $PickId" } else { "no start; pick $PickId" })
    Shot "tonight116-play-$How"
    T116-Check "Play ($How): Back leaves the player for Collections, the pick still there" (T116-Leave)
}

# ---- 1. the page -------------------------------------------------------------------------------------------------------------------
$t116T0 = Get-Date
Open-Nav 'Collections'
$t116Title = Wait-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo -Seconds 30
$t116TitleMs = [int]((Get-Date) - $t116T0).TotalMilliseconds
# ---- 0. the first read (1.16.1: the heading cut): while the first read still chooses the pick, the heading is whole under the top bar;
# sampled every 150 ms from the title's arrival to the pick's. (The collections' own tiles not moving is checks\4-collections1161.ps1's)
$t116Bk0 = Find-Ui -Name 'Back' -Type 'Button'
$t116Bar0 = if ($t116Bk0) { $rb0 = [OffscreenUi]::RectOf($t116Bk0); $rb0.Y + $rb0.Height } else { 0 }
$t116HeadMin = [double]::MaxValue; $t116Samples = 0; $t116Cut = @()
$t116End = (Get-Date).AddSeconds(90)
while ((Get-Date) -lt $t116End) {
    if (T116-Button 'Play ') { break }
    $h0 = Find-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo
    if ($h0) { $hr0 = [OffscreenUi]::RectOf($h0); $t116Samples++; if ($hr0.Y -lt $t116HeadMin) { $t116HeadMin = $hr0.Y }; if ($hr0.Y -lt $t116Bar0) { $t116Cut += "y $($hr0.Y) under the bar's bottom $t116Bar0" } }
    Start-Sleep -Milliseconds 150
}
T116-Check 'first read: the "Collections" heading is never cut under the top bar while the pick is still being chosen' ($t116Samples -gt 0 -and $t116Cut.Count -eq 0) "$t116Samples samples; top bar's bottom $t116Bar0; lowest heading y $t116HeadMin; $($t116Cut | Select-Object -First 2)"
$t116Name = Wait-Until { $n = T116-PlayName; if ($n -match '^Play \S') { $n } } -Seconds 90 -PollMs 100
$t116Play = [bool]$t116Name
$t116PickMs = [int]((Get-Date) - $t116T0).TotalMilliseconds
[void](Wait-Until { if ((T116-Focus) -eq $t116Name) { $true } } -Seconds 4 -PollMs 100)
$t116Details = T116-Button 'Details for '
$t116Another = T116-Button 'Another pick'
T116-Check "Collections shows Tonight's pick: Play, Details for, Another pick" ([bool]$t116Play -and [bool]$t116Details -and [bool]$t116Another) "Play: '$t116Name'"
T116-Check 'the keyboard arrives on Play' ((T116-Focus) -eq $t116Name) "focus: '$(T116-Focus)'"
$t116Rows = @(@("Movies you haven't watched", 'Shows to start', 'Added lately, not watched yet') | Where-Object { Find-Ui -Name $_ -Type 'List' -OffscreenToo })
# the page opens at its top: nothing scrolled (the pick taking the keyboard once scrolled the page up, the heading cut under the top bar)
$t116Best = $null
foreach ($sc in @([OffscreenUi]::ScrollState($script:hwnd, $script:ui.Id))) { $q = $sc -split '\|'; $rc = $q[2] -split ',' | ForEach-Object { [double]$_ }; if ($q[6] -eq 'True' -and (-not $t116Best -or $rc[2] * $rc[3] -gt $t116Best.Area)) { $t116Best = [pscustomobject]@{ Area = $rc[2] * $rc[3]; V = [double]$q[4] } } }
$t116Head = Find-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo
$t116HeadRect = if ($t116Head) { [OffscreenUi]::RectOf($t116Head) } else { $null }
T116-Check 'the page is at its top, the heading "Collections" whole, while the pick has the keyboard' ($t116Best -and $t116Best.V -le 0.1) $(if ($t116Best) { "scrolled $($t116Best.V) %; heading at y $($t116HeadRect.Y), height $($t116HeadRect.Height)" } else { 'no scroller' })
T116-Check 'rows of unwatched titles stand above the tiles (at least two of the three)' ($t116Rows.Count -ge 2) ($t116Rows -join '; ')
Shot 'tonight116-page'

# the speed at scale (design rules 1 to 3): the numbers are in the detail; the bounds are loose (a busy PC), a regression is seconds
$t116Made = T116-Ms "Collections: Tonight's pick and \d+ rows made in"
$t116Shown = T116-Ms 'Collections: \d+ rows in \d+ ms'
T116-Check 'the page title shows within 6 s of the click, the pick within 20 s (a real-sized library)' ($t116TitleMs -lt 6000 -and $t116PickMs -lt 20000) "title $t116TitleMs ms, pick $t116PickMs ms after the click; rows built in $t116Shown ms; library $env:FAKESERVER_BIG_LIBRARY"
T116-Check 'the pick and its rows are made in under 2 s, off the UI thread, from the saved index' ($t116Made -ge 0 -and $t116Made -lt 2000) "$t116Made ms"

# ---- 1b. a card of the title rows, and the way back (on-screen check, review m3) ------------------------------------------------------
# Down from the pick into the first row, Enter opens that title, Back returns the keyboard to that same card; then Up goes to the pick
# again (the rows' last used card is remembered: a later leave by the pick's Details must not return to it)
Key 0x28; Start-Sleep -Milliseconds 500
$t116Card = T116-Focus
T116-Check 'Down from the pick reaches a card of the first row (not Play, Details or Another)' ($t116Card -and $t116Card -notmatch '^(Play |Details for |Another pick)') "focus: '$t116Card'"
Key 0x0D
$t116Left = Wait-Until { if (-not (T116-Button 'Play ')) { $true } } -Seconds 20 -PollMs 200
Start-Sleep -Milliseconds 500
Key 0xA6
$t116BackRow = Wait-Until { if (T116-Button 'Play ') { $true } } -Seconds 20 -PollMs 200
[void](Wait-Until { if ((T116-Focus) -eq $t116Card) { $true } } -Seconds 4 -PollMs 100)
T116-Check 'Enter on a row card leaves the page; Back returns the keyboard to that same card' ([bool]$t116Left -and [bool]$t116BackRow -and (T116-Focus) -eq $t116Card) "left: $([bool]$t116Left); back: $([bool]$t116BackRow); focus '$(T116-Focus)', was '$t116Card'"
[void][OffscreenUi]::SetFocus((T116-Button 'Play ')); Start-Sleep -Milliseconds 400
T116-Check 'the keyboard goes back to Play' ((T116-Focus) -eq $t116Name) "focus: '$(T116-Focus)'"

# ---- 2. Another (keyboard) ---------------------------------------------------------------------------------------------------------
$t116Settled = T116-Quiet
$t116Mark1 = Get-Mark
$t116KeyAt = Get-Date
Key 0x09; Start-Sleep -Milliseconds 250; Key 0x09; Start-Sleep -Milliseconds 250
$onAnother = (T116-Focus) -eq 'Another pick'
$t116EnterAt = Get-Date
$t116EnterEpoch = Get-Epoch
Key 0x0D
$t116Changed = Wait-Until { $n = T116-PlayName; if ($n -and $n -ne $t116Name) { $n } } -Seconds 15 -PollMs 50
$t116AnotherMs = [int]((Get-Date) - $t116EnterAt).TotalMilliseconds
T116-Check 'Tab, Tab reaches Another pick; Enter changes the pick, within 1.5 s' ($onAnother -and [bool]$t116Changed -and $t116AnotherMs -lt 1500) "'$t116Name' -> '$t116Changed' in $t116AnotherMs ms after Enter"
Start-Sleep -Milliseconds 1500
$t116Name = $t116Changed
$t116Reads = @(Get-Requests $t116Mark1 | Where-Object { $_.t -ge $t116EnterEpoch -and $_.t -le $t116EnterEpoch + 1.0 } | Where-Object { $_.route -like 'native-catalog*' -or $_.route -like 'native-browse*' -or $_.route -like 'native-search*' })
T116-Check 'Another reads no library: no catalog, browse or search request in the second after the key' ($t116Reads.Count -eq 0) "$($t116Reads.Count) request(s) ($(($t116Reads | ForEach-Object { $_.route }) -join ', ')); items asked: $(T116-ItemsAsked $t116Mark1)"
T116-Check 'the keyboard stays on Another pick' ((T116-Focus) -eq 'Another pick') "focus: '$(T116-Focus)'"
$t116Pick = (T116-ItemsAsked $t116Mark1 | Select-Object -Last 1)
T116-Check 'the new pick''s own item was asked for (its id for the Play checks)' ([bool]$t116Pick) "$t116Pick"
Shot 'tonight116-another'

# ---- 3. Details (keyboard) ---------------------------------------------------------------------------------------------------------
Key 0x25; Start-Sleep -Milliseconds 300   # Left: Another to Details
$t116Plain = $t116Name -replace '^Play ', ''
$onDetails = (T116-Focus) -eq "Details for $t116Plain"
Key 0x0D
$t116Page = Wait-ItemPage $t116Plain 30
T116-Check 'Left from Another reaches Details; Enter opens the pick''s item page' ($onDetails -and [bool]$t116Page) "on Details: $onDetails"
Shot 'tonight116-details'
Key 0xA6
$t116Back = Wait-Until { if (T116-Button 'Play ') { $true } } -Seconds 20 -PollMs 200
Start-Sleep -Milliseconds 800
$t116Now = Wait-Until { $n = T116-PlayName; if ($n -match '^Play \S') { $n } } -Seconds 5 -PollMs 150
T116-Check 'Back from Details returns to Collections with the same pick' ([bool]$t116Back -and $t116Now -eq $t116Name) "now '$t116Now', was '$t116Name'"
# (review m3) the keyboard comes back to the pick, not to the row card used earlier in the visit
[void](Wait-Until { if ((T116-Focus) -match '^(Play |Details for |Another pick)') { $true } } -Seconds 4 -PollMs 100)
T116-Check 'Back from Details puts the keyboard on the pick (not on a card of the rows used earlier)' ((T116-Focus) -match '^(Play |Details for |Another pick)') "focus: '$(T116-Focus)'"

# ---- 4. Play, mouse ----------------------------------------------------------------------------------------------------------------
T116-PlayCase 'mouse' $t116Pick {
    $r = [OffscreenUi]::RectOf((T116-Button 'Play '))
    $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    Say "mouse: Play at $x,$y (button $($r.Width) x $($r.Height))"
    [void][T116Pointer]::Send($script:hwnd, 1, $x, $y)
}

# ---- 5. Play, keyboard (second: a click first on the page as it was left, then the keys) --------------------------------------------------------------------------------------------------------------
T116-PlayCase 'keyboard' $t116Pick {
    [void][OffscreenUi]::SetFocus((T116-Button 'Play ')); Start-Sleep -Milliseconds 400
    Key 0x0D
}

# ---- 6. mouse first (on-screen check 1.16): no key has been pressed since the page was entered --------------------------------------------
function T116-Click($El) { $r = [OffscreenUi]::RectOf($El); $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2); Say "mouse: click at $x,$y ($($r.Width) x $($r.Height))"; [void][T116Pointer]::Send($script:hwnd, 1, $x, $y) }
function T116-SayCards([string]$When) {
    $li = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($t116A::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | Where-Object { -not $_.Cached.IsOffscreen -and $_.Cached.BoundingRectangle.Y -gt 400 -and $_.Cached.BoundingRectangle.Y -lt 900 })
    $cond = New-Object System.Windows.Automation.PropertyCondition($t116A::HasKeyboardFocusProperty, $true)
    $fo = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond)) | Where-Object { $_.Cached.ControlType -ne [System.Windows.Automation.ControlType]::Window } | Select-Object -First 1
    Say ("cards ${When}: " + (($li | ForEach-Object { $r = $_.Cached.BoundingRectangle; "{0}@{1:N0},{2:N0}" -f $_.Cached.Name, $r.X, $r.Y }) -join ' | ') + $(if ($fo) { $fr = $fo.Cached.BoundingRectangle; "; focus '{0}'@{1:N0},{2:N0}" -f $fo.Cached.Name, $fr.X, $fr.Y } else { '; no focus' }))
}
function T116-OnPick { (T116-Focus) -match '^(Play |Details for |Another pick)' }
function T116-Reenter {
    Open-Nav 'Home'; Start-Sleep -Milliseconds 800
    Open-Nav 'Collections'
    [void](Wait-Until { $n = T116-PlayName; if ($n -match '^Play \S') { $n } } -Seconds 60 -PollMs 150)
    Start-Sleep -Milliseconds 800
}
if ($env:T116_MOUSE -ne '0') {
    # a row card by mouse; Back by key and by mouse; the card is not what the keyboard returns to unless the mouse opened it
    foreach ($how in @('key', 'mouse')) {
        T116-Reenter
        $name = T116-PlayName
        $card = Find-Ui -Name $t116Card
        if (-not $card) { T116-Check "mouse first ($how): the first row's card is there to click" $false "no element named '$t116Card'"; continue }
        T116-SayCards "before the click ($how)"
        $clicked = "$($card.Cached.Name)"
        T116-Click $card
        $left = Wait-Until { if (-not (T116-Button 'Play ')) { $true } } -Seconds 20 -PollMs 200
        Start-Sleep -Milliseconds 600
        if ($how -eq 'key') { Key 0xA6 }
        else {
            $bk = Find-Ui -Name 'Back' -Type 'Button'
            if ($bk) { T116-Click $bk } else { Key 0xA6 }
        }
        $back = Wait-Until { if (T116-Button 'Play ') { $true } } -Seconds 20 -PollMs 200
        Start-Sleep -Milliseconds 800
        $f = T116-Focus
        T116-Check "mouse first: a row card opened by a click, Back by $how returns to Collections with the pick as it was" ([bool]$left -and [bool]$back -and (T116-PlayName) -eq $name) "left $([bool]$left), back $([bool]$back), pick '$(T116-PlayName)' was '$name'"
        T116-SayCards "after Back by $how"
        # what the user sees: the keyboard is on that card (the click focused it) or on the pick; never lost to the window
        T116-Check "mouse first: after Back by $how the keyboard is on the card clicked or on the pick, not nowhere" ($f -eq $clicked -or (T116-OnPick)) "focus: '$f', clicked '$clicked'"
        Key 0x28; Start-Sleep -Milliseconds 300
        T116-Check "mouse first: a key after Back by $how moves the keyboard (arrows work)" ([bool](T116-Focus)) "focus: '$(T116-Focus)'"
    }
    # Details by mouse, Back by key and by mouse
    foreach ($how in @('key', 'mouse')) {
        T116-Reenter
        $name = T116-PlayName
        $plain = $name -replace '^Play ', ''
        $det = T116-Button 'Details for '
        T116-Click $det
        $pg = Wait-ItemPage $plain 30
        Start-Sleep -Milliseconds 500
        if ($how -eq 'key') { Key 0xA6 } else { $bk = Find-Ui -Name 'Back' -Type 'Button'; if ($bk) { T116-Click $bk } else { Key 0xA6 } }
        $back = Wait-Until { if (T116-Button 'Play ') { $true } } -Seconds 20 -PollMs 200
        Start-Sleep -Milliseconds 800
        T116-Check "mouse first: Details by click opens the pick's page; Back by $how returns with the same pick" ([bool]$pg -and [bool]$back -and (T116-PlayName) -eq $name) "page $([bool]$pg), back $([bool]$back), pick '$(T116-PlayName)' was '$name'"
        $f = T116-Focus
        T116-Check "mouse first: after Details and Back by $how the keyboard is on the pick (or nowhere yet, never a row card)" ((T116-OnPick) -or -not $f) "focus: '$f'"
        Key 0x09; Start-Sleep -Milliseconds 300
        T116-Check "mouse first: Tab after Back by $how lands inside the page" ([bool](T116-Focus)) "focus: '$(T116-Focus)'"
    }
}

# ---- 7. 1920 x 1080 at 150 %: the layout is 1280 x 720 view pixels (DPI cannot be set off-screen), the pick's panel whole ----------------
if ($env:T116_LAYOUT -ne '0') {
    $t116Size = Set-GateSize '1280x720'
    T116-Reenter
    $rects = [ordered]@{}
    foreach ($n in @('Play ', 'Details for ', 'Another pick')) { $b = T116-Button $n; if ($b) { $rects[$n.Trim()] = [OffscreenUi]::RectOf($b) } }
    $hd = Find-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo
    $hr = if ($hd) { [OffscreenUi]::RectOf($hd) } else { $null }
    $cl = [GateWindow]::ClientOnScreen($script:hwnd)
    $bad = @()
    foreach ($k in $rects.Keys) { $r = $rects[$k]; if ($r.X -lt $cl[0] -or $r.Y -lt $cl[1] -or $r.X + $r.Width -gt $cl[2] -or $r.Y + $r.Height -gt $cl[3]) { $bad += "$k outside the window ($($r.X),$($r.Y) $($r.Width)x$($r.Height))" } }
    $ks = @($rects.Keys)
    for ($i = 0; $i -lt $ks.Count; $i++) { for ($j = $i + 1; $j -lt $ks.Count; $j++) {
        $a = $rects[$ks[$i]]; $b = $rects[$ks[$j]]
        if ($a.X -lt $b.X + $b.Width -and $b.X -lt $a.X + $a.Width -and $a.Y -lt $b.Y + $b.Height -and $b.Y -lt $a.Y + $a.Height) { $bad += "$($ks[$i]) overlaps $($ks[$j])" } } }
    T116-Check "at $(Format-GateSize $t116Size) (the layout of 1920 x 1080 at 150 %): Play, Details and Another are whole inside the window and apart" ($rects.Count -eq 3 -and $bad.Count -eq 0) (($bad -join '; ') + " found: $($rects.Keys -join ',')")
    # the heading is whole and clear of the top bar: its top is at or below the Back button's bottom
    $bkb = Find-Ui -Name 'Back' -Type 'Button'
    $barBottom = if ($bkb) { $rb = [OffscreenUi]::RectOf($bkb); $rb.Y + $rb.Height } else { $cl[1] + 48 }
    T116-Check 'the "Collections" heading is whole and clear of the top bar at 1280 x 720 view pixels' ($hr -and $hr.Y -ge $barBottom -and $hr.Height -ge 20) $(if ($hr) { "heading y $($hr.Y), height $($hr.Height); top bar's bottom $barBottom; client top $($cl[1])" } else { 'no heading' })
    Shot 'tonight116-1280x720'
    [void](Set-GateSize 'max')
}

Test-SiloZeroCompat -Case 'tonight116'
