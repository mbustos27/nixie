# Nixie 1.20 (hole punching): Settings > Other devices > Friends, advanced > Direct link, and the invite screen's direct invite, as drawn in the current
# NIXIE_LAYOUT theme. Nothing leaves this PC to a real STUN server: the list is set to 192.0.2.1 (TEST-NET-1, nobody answers), so the test says
# "blocked" and a direct invite is made for the same network only.
# Covers: the card is there with the switch OFF and its plain line (a STUN server sees this PC's IP); "Test my connection" is disabled while it is off;
# the screen offers no direct invite while it is off; turned on, the list holds Google's and Cloudflare's servers, Test says a plain result
# (and turning the switch off at once clears it); the screen offers "Make a direct invite", makes one with the answer box, refuses a wrong answer in
# words, Leave ends it, and Esc closes the screen.
# Run: run-offscreen.ps1 ... -Script home -Then <absolute path to this file>   (names here start with c120)

$c120Tag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { 'punch-' + $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'punch-classic' }

function C120-Pattern($El, $Pattern) { $p = $null; if ($El -and $El.TryGetCurrentPattern($Pattern, [ref]$p)) { return $p }; return $null }
function C120-Into($El) { $p = C120-Pattern $El ([System.Windows.Automation.ScrollItemPattern]::Pattern); if ($p) { try { $p.ScrollIntoView() } catch { } } }
function C120-On($El) { $p = C120-Pattern $El ([System.Windows.Automation.TogglePattern]::Pattern); [bool]($p -and $p.Current.ToggleState -eq 'On') }
function C120-Value($El) { $p = C120-Pattern $El ([System.Windows.Automation.ValuePattern]::Pattern); if ($p) { $p.Current.Value } else { $null } }
function C120-SetValue($El, [string]$Text) { $p = C120-Pattern $El ([System.Windows.Automation.ValuePattern]::Pattern); if ($p) { try { $p.SetValue($Text) } catch { } } }
function C120-Press($El) { $p = C120-Pattern $El ([System.Windows.Automation.InvokePattern]::Pattern); if ($p) { try { $p.Invoke(); return $true } catch { } }; $false }
function C120-Switch {
    Wait-Until {
        $all = ([OffscreenUi]::Root($script:hwnd, $script:ui.Id)).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Direct link')))
        foreach ($e in $all) { if (C120-Pattern $e ([System.Windows.Automation.TogglePattern]::Pattern)) { return $e } }
    } -Seconds 15 -PollMs 200
}
function C120-Expand {
    $root = [OffscreenUi]::Root($script:hwnd, $script:ui.Id)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsExpandCollapsePatternAvailableProperty, $true)
    foreach ($x in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        if ($x.Current.Name -like 'Friends, advanced*') { # the direct link's cards are in it
            C120-Into $x
            $p = C120-Pattern $x ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            if ($p -and $p.Current.ExpandCollapseState -ne 'Expanded') { try { $p.Expand() } catch { } }
            break
        }
    }
    Start-Sleep -Milliseconds 700
}
function C120-OpenSettings { Open-Nav 'Settings'; $script:page = 'nav:Settings'; Start-Sleep -Milliseconds 1500; C120-Expand }
function C120-OpenScreen {
    Open-Nav 'Friends'
    [void](Wait-Ui -Name 'Friends' -Type 'Text' -Seconds 15)
    Start-Sleep -Milliseconds 900
    $wt = Find-Ui -Name 'Watch together (Beta)' -OffscreenToo
    if ($wt) { [void](C120-Press $wt) }
    # 1.23: the older ways are under "Connect another way", closed
    $more = Wait-Ui -Name 'Connect another way' -Type 'Button' -Seconds 10
    if ($more) { try { $more.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } catch { }; Start-Sleep -Milliseconds 500 }
    return (Wait-Ui -Name 'Make an invite' -Type 'Button' -Seconds 10)
}

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080)
Start-Sleep -Milliseconds 800

# ---- Settings, switch off (the default) ---------------------------------------------------------------------------------------
C120-OpenSettings
$c120Sw = C120-Switch
Check "direct link ($c120Tag): Settings has the Direct link switch, and it is off on a new install" ($c120Sw -and -not (C120-On $c120Sw)) $(if (-not $c120Sw) { 'no switch' })
if (-not $c120Sw) { return }
C120-Into $c120Sw
Check "direct link ($c120Tag): the card's plain line says a STUN server sees this PC's IP" ([bool](Find-Ui -Name 'sees your IP' -Contains -OffscreenToo)) ''
C120-Expand
$c120Test = Find-Ui -Name 'Test my connection' -Type 'Button' -OffscreenToo
Check "direct link ($c120Tag): Test my connection is there, and cannot be pressed while the switch is off" ([bool]$c120Test -and -not $c120Test.Current.IsEnabled) $(if (-not $c120Test) { 'no button' } else { "enabled: $($c120Test.Current.IsEnabled)" })
Shot "$c120Tag-settings-off"

# ---- the invite screen with the switch off ------------------------------------------------------------------------------------
$c120Make = C120-OpenScreen
Check "direct link ($c120Tag): the invite screen opens" ([bool]$c120Make) ''
Check "direct link ($c120Tag): with the switch off the screen offers no direct invite" (-not (Find-Ui -Name 'Make a direct invite' -Contains -OffscreenToo)) ''
Key 0x1B
Start-Sleep -Milliseconds 800
Check "direct link ($c120Tag): Esc closes the screen" (-not (Find-Ui -Name 'Make an invite' -OffscreenToo)) ''

# ---- Settings, switch on: the list, the test, the way out -----------------------------------------------------------------------
C120-OpenSettings
$c120Sw = C120-Switch
[void](Invoke-Element $c120Sw)
Start-Sleep -Milliseconds 700
Check "direct link ($c120Tag): the switch turns on" (C120-On $c120Sw) ''
C120-Expand
$c120Box = Find-Ui -Name 'STUN servers, one per line' -OffscreenToo
$c120Default = C120-Value $c120Box
Check "direct link ($c120Tag): the list holds Google's and Cloudflare's servers" ($c120Default -like '*stun.l.google.com:19302*' -and $c120Default -like '*stun.cloudflare.com:3478*') "$c120Default"
$c120Test = Find-Ui -Name 'Test my connection' -Type 'Button' -OffscreenToo
Check "direct link ($c120Tag): Test my connection can be pressed now" ([bool]$c120Test -and $c120Test.Current.IsEnabled) ''
C120-SetValue $c120Box '192.0.2.1:3478'
[void][OffscreenUi]::SetFocus($c120Test) # the box keeps its text when the focus leaves
Start-Sleep -Milliseconds 500
C120-Into $c120Test
[void](C120-Press $c120Test)
Start-Sleep -Milliseconds 400
Check "direct link ($c120Tag): while it tests, the button waits and the card says Testing" ([bool](Find-Ui -Name 'Testing' -Contains -OffscreenToo)) ''
$c120Said = Wait-Ui -Name 'blocks the kind of traffic' -Contains -OffscreenToo -Seconds 20
Check "direct link ($c120Tag): the result is a plain sentence that says what to do (use the same server's Watch together)" ([bool]$c120Said) ''
Shot "$c120Tag-settings-tested"
# the way out: the switch off clears the result and disables the button; the list is kept
[void](Invoke-Element $c120Sw)
Start-Sleep -Milliseconds 700
$c120Test = Find-Ui -Name 'Test my connection' -Type 'Button' -OffscreenToo
Check "direct link ($c120Tag): the switch off clears the result and disables Test" (-not (C120-On $c120Sw) -and -not (Find-Ui -Name 'blocks the kind of traffic' -Contains -OffscreenToo) -and [bool]$c120Test -and -not $c120Test.Current.IsEnabled) ''
Check "direct link ($c120Tag): the list is kept when it is turned off" ((C120-Value (Find-Ui -Name 'STUN servers, one per line' -OffscreenToo)) -like '*192.0.2.1*') ''
[void](Invoke-Element $c120Sw)
Start-Sleep -Milliseconds 600

# ---- the invite screen with the switch on --------------------------------------------------------------------------------------
$c120Make = C120-OpenScreen
$c120Direct = Wait-Ui -Name 'Make a direct invite' -Contains -Type 'Button' -Seconds 5
Check "direct link ($c120Tag): with the switch on the screen offers Make a direct invite" ([bool]$c120Direct) ''
if ($c120Direct) {
    [void](C120-Press $c120Direct)
    $c120Inv = Wait-Ui -Name 'Invite for your friend' -OffscreenToo -Seconds 25
    Check "direct link ($c120Tag): it makes an invite with no address or port typed" ([bool]$c120Inv -and ((C120-Value $c120Inv) -like 'NXW1-*')) ''
    $c120AnswerBox = Wait-Ui -Name "Paste your friend's answer" -Type 'Edit' -OffscreenToo -Seconds 5
    Check "direct link ($c120Tag): a box waits for the friend's answer" ([bool]$c120AnswerBox) ''
    Check "direct link ($c120Tag): it says the invite works for 10 minutes, and that only the same network can connect (no STUN answer)" ([bool](Find-Ui -Name '10 minutes' -Contains -OffscreenToo) -and [bool](Find-Ui -Name 'same network' -Contains -OffscreenToo)) ''
    $c120Connect = Find-Ui -Name 'Connect' -Type 'Button' -OffscreenToo
    Check "direct link ($c120Tag): Connect waits until something is pasted" ([bool]$c120Connect -and -not $c120Connect.Current.IsEnabled) ''
    C120-SetValue $c120AnswerBox 'NXA1-not-an-answer'
    Start-Sleep -Milliseconds 500
    $c120Connect = Find-Ui -Name 'Connect' -Type 'Button' -OffscreenToo
    if ($c120Connect -and $c120Connect.Current.IsEnabled) { [void](C120-Press $c120Connect) }
    Start-Sleep -Milliseconds 600
    Check "direct link ($c120Tag): a wrong answer is refused in words, and the invite stays" ([bool](Find-Ui -Name "That isn't the answer" -Contains -OffscreenToo) -and [bool](Find-Ui -Name 'Invite for your friend' -OffscreenToo)) ''
    Shot "$c120Tag-direct-invite"
    $c120Leave = Find-Ui -Name 'Leave the watch party' -OffscreenToo
    Check "direct link ($c120Tag): Leave is there while the invite waits" ([bool]$c120Leave) ''
    if ($c120Leave) { [void](C120-Press $c120Leave) }
    Start-Sleep -Milliseconds 700
    Check "direct link ($c120Tag): Leave ends it, says so, and the answer box goes" ([bool](Find-Ui -Name 'You left the watch party.' -Contains -OffscreenToo) -and -not (Find-Ui -Name "Paste your friend's answer" -Type 'Edit' -OffscreenToo)) ''
}
Key 0x1B
Start-Sleep -Milliseconds 800
Check "direct link ($c120Tag): Esc closes the screen and Friends is still there" (-not (Find-Ui -Name 'Make an invite' -OffscreenToo) -and [bool](Find-Ui -Name 'Add a friend' -Type 'Button' -OffscreenToo)) "screen gone: $(-not (Find-Ui -Name 'Make an invite' -OffscreenToo)); Add a friend there: $([bool](Find-Ui -Name 'Add a friend' -Type 'Button' -OffscreenToo))"

# leave the switch as a new install has it
C120-OpenSettings
$c120Sw = C120-Switch
if ($c120Sw -and (C120-On $c120Sw)) { [void](Invoke-Element $c120Sw); Start-Sleep -Milliseconds 500 }
Check "direct link ($c120Tag): the switch is back off" ($c120Sw -and -not (C120-On $c120Sw)) ''
