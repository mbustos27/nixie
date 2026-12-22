# The basics gate (Nixie 1.21, Silo, your way): Settings > Playback's connection-speed check, and the Silo profile's settings under
# Audio and subtitles, on the fake server's silo-native profile only (never a real server). A -Then script of run-offscreen.ps1, after
# 2-silo111-add.ps1's sign-in (-Before); manifest\playback121.psd1.
#   1. Check speed (keyboard focus, then pressed): a result with a suggestion; both quality choices are still as they were
#   (after Use away and Save to Silo profile, which turn themselves off, the keyboard is still on them)
#   2. Use away: only "Quality away from home" changes, to the suggestion
#   3. each setting says where its value comes from; a switch turned here is "Only on this PC." and Silo is sent nothing
#   4. "Use profile's" puts the profile's value back; it stands beside its control, inside the window
#   5. Save to Silo profile: one write, and the setting comes from the profile
#   6. a value set on Silo for this device alone beats the profile's: the save says so, and this PC's choice stays
# Screenshots of each. Dot-sourced by drive.ps1: every name here starts with pb121 / Pb121-. ASCII only.
. (Join-Path $PSScriptRoot 'silo111-common.ps1')
$pb121Id = if ($env:GATE_ID) { $env:GATE_ID } else { 'playback121' }

function Pb121-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "${pb121Id}: $What" $Ok $Detail }
# focused, and scrolled into view (focus alone doesn't scroll on a private desktop)
function Pb121-Show($Element) {
    [void][OffscreenUi]::SetFocus($Element)
    $p = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$p)) { try { $p.ScrollIntoView() } catch { } }
    Start-Sleep -Milliseconds 400
    # a little further, so its whole card shows in the pictures
    $at = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, -1)
    if ($at -ge 0) { [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, [Math]::Min(100, $at + 2)) }
    Start-Sleep -Milliseconds 900
}
# the keyboard's element, by the window's own tree (a private desktop has no foreground window to ask)
function Pb121-Focus {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    $e = @(([OffscreenUi]::Root($script:hwnd, $script:ui.Id)).FindAll([System.Windows.Automation.TreeScope]::Descendants, $c)) | Select-Object -Last 1
    if ($e) { [string]$e.Current.Name } else { '' }
}
function Pb121-Text([string]$Part) { $t = Find-Ui -Name $Part -Type 'Text' -Contains -OffscreenToo; if ($t) { [string]$t.Current.Name } else { '' } }
function Pb121-Button([string]$Name) { Find-Ui -Name $Name -Type 'Button' -OffscreenToo }
function Pb121-Choice([string]$Name) {
    $c = Find-Ui -Name $Name -Type 'ComboBox' -OffscreenToo
    if (-not $c) { return '' }
    $p = $null
    if ($c.TryGetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern, [ref]$p)) { (@($p.Current.GetSelection()) | ForEach-Object { $_.Current.Name }) -join ';' } else { '' }
}
# the countdown's switch (a ToggleSwitch is a Button to UI Automation, its state after its name), never its "Use profile's"
function Pb121-Switch {
    foreach ($e in @([OffscreenUi]::All($script:hwnd, $script:ui.Id))) {
        try {
            $p = $null
            if ("$($e.Cached.Name)" -like 'Next episode countdown*' -and $e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { return $e }
        } catch {}
    }
}
function Pb121-On { $p = $null; $e = Pb121-Switch; if ($e -and $e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { "$($p.Current.ToggleState)" } else { '' } }
function Pb121-Writes($Mark) { @(S111-Requests 'native-settings' $Mark | Where-Object { $_.method -ne 'GET' }) }
$pb121Use = 'Use the Silo profile''s next episode countdown'
$pb121Line = 'Off: it waits for you.'

# drive.ps1 may start on Home; its pictures are what a Silo's speed is measured with
Start-Sleep -Seconds 2
Open-Nav 'Settings'
$pb121Go = Wait-Ui -Name 'Check speed' -Type 'Button' -OffscreenToo -Seconds 30
Pb121-Check 'Settings has Check speed' ([bool]$pb121Go)
if ($pb121Go) {
    Pb121-Show $pb121Go
    Shot 'speed-1-before'
    $pb121Was = "$(Pb121-Choice 'Quality at home') / $(Pb121-Choice 'Quality away from home')"
    [void](Invoke-Element $pb121Go)
    $pb121Done = Wait-Until { $t = @(S111-Texts | Where-Object { $_ -match '^About [\d.]+ [kM]bps$' })[0]; if ($t) { $t } else { $n = Pb121-Text 'measure the connection'; if ($n) { $n } } } -Seconds 40 -PollMs 300
    $pb121Away = Wait-Ui -Name 'Use the suggested quality away from home' -Type 'Button' -OffscreenToo -Seconds 5
    if ($pb121Away) { Pb121-Show $pb121Away }
    Shot 'speed-2-result'
    Pb121-Check 'the check shows a rate and a suggested quality' ("$pb121Done" -match '^About ' -and [bool]$pb121Away) "$pb121Done; $(Pb121-Text 'Suggested: ')"
    Pb121-Check 'nothing changes until the user chooses' ("$(Pb121-Choice 'Quality at home') / $(Pb121-Choice 'Quality away from home')" -eq $pb121Was) $pb121Was
    if ($pb121Away) {
        $pb121Home = Pb121-Choice 'Quality at home'
        [void](Invoke-Element $pb121Away)
        $pb121Said = Wait-Until { $t = Pb121-Text 'Quality away from home is now '; if ($t) { $t } } -Seconds 8
        $pb121Now = Pb121-Choice 'Quality away from home'
        $pb121Kept = Pb121-Focus
        Pb121-Check 'after Use away the keyboard is still on it' ($pb121Kept -eq 'Use the suggested quality away from home') "focus: $pb121Kept"
        Key 0x09; Start-Sleep -Milliseconds 500
        $pb121Next = Pb121-Focus
        Pb121-Check 'and Tab goes on from there' ($pb121Next -and $pb121Next -ne $pb121Kept) "focus: $pb121Next"
        Shot 'speed-3-applied'
        Pb121-Check 'Use away sets the quality away from home only' ([bool]$pb121Said -and "$pb121Said" -eq "Quality away from home is now $pb121Now." -and (Pb121-Choice 'Quality at home') -eq $pb121Home) "$pb121Said shown: $pb121Now; at home: $pb121Home"
    }
}

$pb121Mark = Get-Mark
$pb121Save = Wait-Ui -Name 'Save to Silo profile' -Type 'Button' -OffscreenToo -Seconds 20
$pb121From = Pb121-Text $pb121Line
Pb121-Check 'the Silo profile card shows, and a setting nobody set says it is Silo''s default' ([bool]$pb121Save -and $pb121From -like '*Silo''s default.') $pb121From
$pb121Toggle = Pb121-Switch
if ($pb121Toggle -and $pb121Save) {
    Pb121-Show $pb121Toggle
    Shot 'silo-1-profile'
    $pb121First = Pb121-On
    [void](Invoke-Element $pb121Toggle)
    $pb121Back = Wait-Ui -Name $pb121Use -Type 'Button' -OffscreenToo -Seconds 10
    Start-Sleep -Milliseconds 500
    Shot 'silo-2-this-pc'
    Pb121-Check 'a switch turned here is only on this PC, and Silo is sent nothing' ([bool]$pb121Back -and (Pb121-Text $pb121Line) -like '*Only on this PC.' -and @(Pb121-Writes $pb121Mark).Count -eq 0) `
        "$(Pb121-Text $pb121Line); writes: $(@(Pb121-Writes $pb121Mark).Count)"
    if ($pb121Back) {
        $pb121B = $pb121Back.Current.BoundingRectangle; $pb121S = (Pb121-Switch).Current.BoundingRectangle; $pb121W = [OffscreenUi]::Root($script:hwnd, $script:ui.Id).Current.BoundingRectangle
        Pb121-Check 'Use profile''s stands left of its switch, whole, in the window' ($pb121B.Width -gt 0 -and $pb121B.Right -le $pb121S.Left + 1 -and $pb121B.Left -ge $pb121W.Left -and $pb121S.Right -le $pb121W.Right) "button $pb121B; switch $pb121S; window $pb121W"
        [void](Invoke-Element $pb121Back)
        $pb121Gone = Wait-Until { if (-not (Pb121-Button $pb121Use)) { $true } } -Seconds 10
        Pb121-Check 'Use profile''s puts the profile''s value back' ([bool]$pb121Gone -and (Pb121-On) -eq $pb121First -and @(Pb121-Writes $pb121Mark).Count -eq 0) "switch $(Pb121-On), was $pb121First"

        [void](Invoke-Element (Pb121-Switch))
        [void](Wait-Ui -Name $pb121Use -Type 'Button' -OffscreenToo -Seconds 10)
        $pb121Save = Pb121-Button 'Save to Silo profile'
        Pb121-Show $pb121Save
        [void](Invoke-Element $pb121Save)
        $pb121Said = Wait-Until { $t = Pb121-Text 'Saved to your Silo profile'; if ($t) { $t } } -Seconds 15
        Pb121-Check 'after Save to Silo profile the keyboard is still on it' ((Pb121-Focus) -eq 'Save to Silo profile') "focus: $(Pb121-Focus)"
        Shot 'silo-3-saved'
        $pb121Sent = @(Pb121-Writes $pb121Mark)
        Pb121-Check 'Save to Silo profile writes that one setting, and it comes from the profile' ([bool]$pb121Said -and $pb121Sent.Count -eq 1 -and (Pb121-Text $pb121Line) -like '*From your Silo profile.' -and (Pb121-On) -ne $pb121First) `
            "$pb121Said; writes: $($pb121Sent.Count); $(Pb121-Text $pb121Line)"

        [void](S111-Modes @{ native_settings_device = @{ 'playback.auto_play_next' = ($pb121First -ne 'On') } })
        [void](Invoke-Element (Pb121-Switch))
        [void](Wait-Ui -Name $pb121Use -Type 'Button' -OffscreenToo -Seconds 10)
        $pb121Save = Pb121-Button 'Save to Silo profile'
        Pb121-Show $pb121Save
        [void](Invoke-Element $pb121Save)
        $pb121Said = Wait-Until { $t = Pb121-Text 'another value on this device'; if ($t) { $t } } -Seconds 15
        Shot 'silo-4-device'
        Pb121-Check 'a save the device''s own value beats says so, and this PC''s choice stays' ([bool]$pb121Said -and (Pb121-Text $pb121Line) -like '*Only on this PC.' -and (Pb121-On) -eq $pb121First) `
            "$pb121Said; $(Pb121-Text $pb121Line); switch $(Pb121-On)"
        [void](S111-Modes @{ native_settings_device = @{} })
    }
}
else { Pb121-Check 'the next episode countdown''s switch is there' $false }
[void](Test-SiloZeroCompat 'settings')
