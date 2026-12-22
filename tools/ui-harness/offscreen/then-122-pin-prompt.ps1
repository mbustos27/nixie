# Nixie 1.22 (the PIN prompt, on screen): Silo stops taking the PIN proof of the profile in use, and what the person then sees, in the
# run's theme (NIXIE_LAYOUT), on the fake server's silo-native profile only (never a real server). The fake's
# POST /__harness/silo-native {end_proofs: true} ends every proof: the next request as the PIN profile is 403
# profile_verification_required, the sign-in goes on. A made-up PIN profile "Kid" (native_pin_name), PIN the fake's own.
#   1. a page load refused for the PIN: ONE prompt by itself, "Enter Kid's PIN", no text under it, the box "PIN", Continue / Not now,
#      the keyboard in the box
#   2. Not now (Escape): closed, the keyboard back on the page, nothing opens again by itself (another page, R); the page says
#      "Kid needs its PIN." with Enter PIN; the Account menu has Enter PIN only while the PIN is asked for
#   3. a wrong PIN: "That PIN isn't right.", the prompt stays, the keyboard in the box. The right PIN: closed, the page loads again in
#      place, Enter PIN leaves the Account menu. A scrolled Home, refreshed (R) while refused: its scroll offset before and after the PIN
#   4. mid-video: the notice, no prompt over the player, the video goes on; the prompt after the player is left; after the right PIN
#      the held place is sent once (the fake's record)
#   5. a play that could not start: "Kid needs its PIN before this can play." with Enter PIN on the message bar
#   6. the prompt whole inside the window with a 40-character name, at the window's size and at 500 x 400
# A prompt opens by itself only when the proof was refused a minute or more after a PIN was entered (SiloPinGate.Settle), so the run
# waits that minute out before each refusal that must open one.
#   NIXIE_FAKE_PROFILE=silo-native  FAKESERVER_SILO={"native_profiles":"pin","native_pin_name":"Kid","native_delivery":"original_http"}
#   NIXIE_LAYOUT=Classic|Cinematic
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -TimeoutSeconds 1500 -Before tools\gate\checks\2-silo111-add.ps1 -Then offscreen\then-122-pin-prompt.ps1
# Shots <theme>-pin-*.png. Dot-sourced by drive.ps1: every name here starts with pp / Pp-. ASCII only.
. (Join-Path $PSScriptRoot '..\..\gate\checks\silo111-common.ps1')

$ppTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Classic' }
$ppTag = $ppTheme.ToLowerInvariant()
$ppKid = 'Kid'
$ppLong = 'Wilhelmina Bartholomew-Featherstonehaugh'   # 40 characters: the longest a sentence keeps whole (SiloPinWords.NameMost)
$ppPin = '1234'                                        # the fake's (silonative.NATIVE_PIN)
$ppSettle = 63                                         # SiloPinGate.Settle is a minute
$script:ppLastPin = Get-Epoch

function Pp-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check "pin ($ppTheme): $What" $Ok $Detail }
function Pp-Shot([string]$Name) { Shot "$ppTag-pin-$Name" }
function Pp-Focus { $x = [string][OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($x) { $x | ConvertFrom-Json } }
function Pp-FocusText { $f = Pp-Focus; if ($f) { "$($f.type) '$($f.name)'$(if ($f.automationId) { " #$($f.automationId)" })" } else { 'nothing' } }
function Pp-Window { [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle }
function Pp-Inside($Rect, $Outer) { -not $Rect.IsEmpty -and $Rect.Width -ge 8 -and $Rect.Height -ge 8 -and $Rect.Left -ge $Outer.Left - 1 -and $Rect.Top -ge $Outer.Top - 1 -and $Rect.Right -le $Outer.Right + 1 -and $Rect.Bottom -le $Outer.Bottom + 1 }
function Pp-R($Rect) { if ($Rect -and -not $Rect.IsEmpty) { '{0:0},{1:0} {2:0}x{3:0}' -f $Rect.Left, $Rect.Top, $Rect.Width, $Rect.Height } else { 'none' } }
function Pp-Button([string]$Text) { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, $Text) }
function Pp-IsOpen { [bool](Pp-Button 'Not now') }
function Pp-Box { Find-Ui -Name 'PIN' -Type 'Edit' }
function Pp-EndProofs { [int](Invoke-Server '/__harness/silo-native' 'POST' @{ end_proofs = $true }).done.proofs_ended }
function Pp-PinChecks($Since) { @(S111-Requests 'native-verify-pin' $Since) }
function Pp-Refused($Since) { @(Get-Requests $Since | Where-Object { $_.status -eq 403 -and "$($_.ua)" -notmatch 'WindowsPowerShell' }) }
# waits out the minute after the last PIN, so the next refusal opens its prompt by itself
function Pp-Settle { $left = $ppSettle - ((Get-Epoch) - $script:ppLastPin); if ($left -gt 0) { Say ("pin: waiting {0:N0} s (a proof refused within a minute of a PIN opens nothing by itself)" -f $left); Start-Sleep -Milliseconds ([int]($left * 1000)) } }
# the prompt's own element (a ContentDialog), from its box
function Pp-Dialog {
    $e = Pp-Box
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    for ($i = 0; $i -lt 14 -and $e; $i++) {
        try { if ("$($e.Current.ClassName)" -match 'ContentDialog' -or $e.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window) { return $e } } catch { return $null }
        $e = $walker.GetParent($e)
    }
    $null
}
function Pp-Texts($Root) {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    @($Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $c) | ForEach-Object { try { if (-not $_.Current.IsOffscreen) { [string]$_.Current.Name } } catch { } } | Where-Object { $_ })
}
function Pp-Title([string]$Who) { "Enter $Who's PIN" }
# the prompt as it is drawn: its title, its words, the box, the buttons and the keyboard; -Label names the picture
function Pp-Look([string]$Who, [string]$Label, [string]$Where) {
    $title = Pp-Title $Who
    $dialog = Pp-Dialog
    $texts = if ($dialog) { @(Pp-Texts $dialog) } else { @() }
    $box = Pp-Box; $go = Pp-Button 'Continue'; $no = Pp-Button 'Not now'
    $extra = @($texts | Where-Object { $_ -notin @($title, 'PIN', 'Continue', 'Not now') })
    Pp-Check "${Where}: the prompt is titled ""$title"", with the box PIN, Continue and Not now, and no other words" `
        ([bool]$dialog -and ($texts -contains $title) -and [bool]$box -and [bool]$go -and [bool]$no -and $extra.Count -eq 0) "texts: $($texts -join ' | ')"
    $f = Pp-Focus
    Pp-Check "${Where}: the keyboard is in the PIN box when it opens" ($f -and $f.type -eq 'Edit' -and $f.name -eq 'PIN') (Pp-FocusText)
    $t = Find-Ui -Name $title -Type 'Text'
    if ($dialog -and $t -and $box -and $go -and $no) {
        # the dialog's own element is its layer over the whole window (the window's inside); the card is drawn round these parts
        $in = [OffscreenUi]::RectOf($dialog)
        $tr = [OffscreenUi]::RectOf($t); $br = [OffscreenUi]::RectOf($box); $gr = [OffscreenUi]::RectOf($go); $nr = [OffscreenUi]::RectOf($no)
        $whole = @($tr, $br, $gr, $nr | Where-Object { Pp-Inside $_ $in }).Count -eq 4
        $stacked = $tr.Bottom -le $br.Top + 1 -and $br.Bottom -le $gr.Top -and ($gr.Right -le $nr.Left + 1 -or $nr.Right -le $gr.Left + 1) -and [Math]::Abs($gr.Top - $nr.Top) -le 1
        Pp-Check "${Where}: nothing of the prompt is cut: the title, the box and both buttons are whole inside the window, one under the other, the buttons side by side" `
            ($whole -and $stacked) "inside $(Pp-R $in); title $(Pp-R $tr); box $(Pp-R $br); Continue $(Pp-R $gr); Not now $(Pp-R $nr)"
        Pp-Check "${Where}: the title starts where the box starts and is no wider than it (one card size for any name)" `
            ([Math]::Abs($tr.Left - $br.Left) -le 2 -and $tr.Width -le $br.Width + 2) "title $(Pp-R $tr); box $(Pp-R $br)"
        Say ("pin: {0}: the title is {1:0} px high ({2} line(s) of about 27 px)" -f $Where, $tr.Height, [int][Math]::Round($tr.Height / 27))
    }
    else { Pp-Check "${Where}: nothing of the prompt is cut: the title, the box and both buttons are whole inside the window, one under the other, the buttons side by side" $false 'a part is missing' }
    if ($Label) { Pp-Shot $Label }
}
# a wrong PIN's words: whole inside the window, between the box and the buttons
function Pp-Words($Words, [string]$Where) {
    $dialog = Pp-Dialog; $box = Pp-Box; $go = Pp-Button 'Continue'
    if (-not ($Words -and $dialog -and $box -and $go)) { Pp-Check "${Where}: the wrong PIN's words are whole, between the box and the buttons" $false 'a part is missing'; return }
    $w = [OffscreenUi]::RectOf($Words)
    Pp-Check "${Where}: the wrong PIN's words are whole, between the box and the buttons" ((Pp-Inside $w ([OffscreenUi]::RectOf($dialog))) -and $w.Top -ge [OffscreenUi]::RectOf($box).Bottom -and $w.Bottom -le [OffscreenUi]::RectOf($go).Top) `
        "words $(Pp-R $w); box $(Pp-R ([OffscreenUi]::RectOf($box))); Continue $(Pp-R ([OffscreenUi]::RectOf($go)))"
}
function Pp-WaitOpen([double]$Seconds = 20) { [bool](Wait-Until { if (Pp-IsOpen) { $true } } -Seconds $Seconds -PollMs 200) }
function Pp-WaitClosed([double]$Seconds = 15) { [bool](Wait-Until { if (-not (Pp-IsOpen)) { $true } } -Seconds $Seconds -PollMs 200) }
function Pp-Type([string]$Pin) { $b = Pp-Box; if ($b) { Set-ElementValue $b $Pin; Start-Sleep -Milliseconds 400 } }
# Account > Switch profile > <name>, with its PIN when it has one
function Pp-Switch([string]$Name, [string]$Pin) {
    $at = Get-Mark
    $acct = Wait-Until { Find-Ui -Name 'Account, ' -Type 'Button' -Contains } -Seconds 15 -PollMs 200
    if ($acct) { [void](Invoke-Element $acct) }
    $switch = Wait-Until { Find-Ui -Name 'Switch profile' -Contains } -Seconds 6 -PollMs 200
    if (-not $switch) { return $false }
    [void](Invoke-Element $switch)
    $item = Wait-Until { Find-Ui -Name $Name -Type 'ListItem' -Contains } -Seconds 10 -PollMs 200
    if (-not $item) { return $false }
    try { ($item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() } catch { [void](Invoke-Element $item) }
    if ($Pin) { $box = Wait-Until { Pp-Box } -Seconds 10 -PollMs 200; if ($box) { Set-ElementValue $box $Pin } }
    Start-Sleep -Milliseconds 400
    $go = Wait-Until { Pp-Button 'Continue' } -Seconds 5 -PollMs 200
    if ($go) { [void](Invoke-Element $go) } else { Key 0x0D }
    $want = if ($Pin) { 'prof-locked' } else { 'prof-main' }
    $read = Wait-Until { @(Get-Requests $at | Where-Object { $_.profile -eq $want -and $_.route -like 'native-home*' -and $_.status -eq 200 }) | Select-Object -First 1 } -Seconds 30 -PollMs 300
    $script:navPane = $null
    Start-Sleep -Seconds 3
    [bool]$read
}
function Pp-AccountEnterPin {
    # the Account menu's own Enter PIN (EnterPinItem), in view; the menu is left open
    $acct = Wait-Until { Find-Ui -Name 'Account, ' -Type 'Button' -Contains } -Seconds 10 -PollMs 200
    if (-not $acct) { return $null }
    [void](Invoke-Element $acct)
    [void](Wait-Until { Find-Ui -Name 'Settings' -Type 'Button' } -Seconds 6 -PollMs 150)
    Start-Sleep -Milliseconds 500
    $item = Find-Ui -Id 'EnterPinItem'
    if ($item -and -not $item.Current.IsOffscreen -and -not $item.Current.BoundingRectangle.IsEmpty) { $item }
}
function Pp-PageWords([string]$Who) { $t = Find-Ui -Name "$Who needs its PIN" -Type 'Text' -Contains; if ($t) { [string]$t.Current.Name } else { '' } }
# the page's own Enter PIN button (never the Account menu's)
function Pp-PageButton {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Enter PIN')
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $c) | Where-Object { try { $_.Cached.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Cached.AutomationId -ne 'EnterPinItem' -and -not $_.Current.IsOffscreen } catch { $false } }) | Select-Object -First 1
}
function Pp-Cards {
    $one = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'BaseItemDtoCard')
    $two = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'EditorialPoster')
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.OrCondition($one, $two))) | Where-Object { try { -not $_.Current.IsOffscreen } catch { $false } })
}

# ---- 0. the PIN profile "Kid" in use ------------------------------------------------------------------------------------------
Pp-Check "the long name is 40 characters" ($ppLong.Length -eq 40) "$($ppLong.Length)"
Start-Sleep -Seconds 2
$ppIn = Pp-Switch $ppKid $ppPin
$script:ppLastPin = Get-Epoch
Pp-Check "setup: Account > Switch profile > $ppKid with its PIN: Home is read as the PIN profile" $ppIn
if (-not $ppIn) { Pp-Shot 'setup-failed'; throw "the PIN profile '$ppKid' could not be switched to" }
$ppSize = [OffscreenUi]::WindowGeometry($script:hwnd)
Say "pin: the window is $($ppSize -join ',')"

# ---- 1. a page load refused: one prompt, by itself ---------------------------------------------------------------------------
Pp-Settle
$ppM1 = Get-Mark
[void](Pp-EndProofs)
Open-Library 'Movies'
$ppOpened = Pp-WaitOpen 25
Pp-Check '1: a page load refused for the PIN opens the prompt by itself' $ppOpened "refused requests: $(@(Pp-Refused $ppM1).Count)"
if ($ppOpened) {
    Start-Sleep -Milliseconds 700
    Pp-Look $ppKid '1-prompt' '1'
    Start-Sleep -Seconds 3
    $ppMany = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Not now'))) | Where-Object { try { $_.Cached.ControlType -eq [System.Windows.Automation.ControlType]::Button } catch { $false } }).Count
    Pp-Check '1: one prompt for every refused request, and the PIN is checked by nobody yet' ($ppMany -eq 1 -and @(Pp-PinChecks $ppM1).Count -eq 0) "prompts: $ppMany; refused requests so far: $(@(Pp-Refused $ppM1).Count); PIN checks: $(@(Pp-PinChecks $ppM1).Count)"

    # ---- 2. Not now ------------------------------------------------------------------------------------------------------------
    Key 0x1B   # Escape is Not now
    $ppClosed = Pp-WaitClosed
    Start-Sleep -Milliseconds 800
    $ppF = Pp-Focus
    Pp-Check '2: Escape closes it (Not now), and the keyboard is back on the page (an element of the window, in view)' ($ppClosed -and $ppF -and $ppF.rect -and $ppF.type -ne 'Edit') (Pp-FocusText)
    $ppWords = Pp-PageWords $ppKid
    $ppBtn = Pp-PageButton
    Pp-Check "2: the page says ""$ppKid needs its PIN."" with its own Enter PIN button" ($ppWords -eq "$ppKid needs its PIN." -and [bool]$ppBtn) "words: '$ppWords'; button: $([bool]$ppBtn)"
    Pp-Shot '2-page-needs-pin'
    $ppM2 = Get-Mark
    Open-Library 'Shows'
    Start-Sleep -Seconds 6
    Key 0x52   # R
    Start-Sleep -Seconds 5
    Pp-Check '2: closed with Not now, it does not open again by itself (another page refused, then R)' (-not (Pp-IsOpen) -and @(Pp-Refused $ppM2).Count -ge 1) "refused requests since: $(@(Pp-Refused $ppM2).Count); page: '$(Pp-PageWords $ppKid)'"
    $ppItem = Pp-AccountEnterPin
    Pp-Check '2: the Account menu shows Enter PIN while the PIN is asked for' ([bool]$ppItem) $(if ($ppItem) { "'$($ppItem.Current.Name)' $(Pp-R ([OffscreenUi]::RectOf($ppItem)))" } else { 'not in the menu' })
    Pp-Shot '2-account-menu'

    # ---- 3. a wrong PIN, then the right one ------------------------------------------------------------------------------------
    $ppM3 = Get-Mark
    if ($ppItem) { [void](Invoke-Element $ppItem) } else { Key 0x1B }
    $ppAsked = Pp-WaitOpen 10
    Start-Sleep -Milliseconds 700
    Pp-Check '3: Account > Enter PIN opens the prompt, the keyboard in its box' ($ppAsked -and (Pp-Focus).name -eq 'PIN') (Pp-FocusText)
    Pp-Type '0000'
    Key 0x0D   # Enter is Continue
    $ppWrong = Wait-Ui -Name "That PIN isn't right." -Contains -Seconds 10
    Start-Sleep -Milliseconds 800
    $ppF = Pp-Focus
    Pp-Check "3: a wrong PIN (Enter): ""That PIN isn't right."", the prompt stays open, the keyboard is in the box, one check" `
        ([bool]$ppWrong -and (Pp-IsOpen) -and $ppF -and $ppF.type -eq 'Edit' -and $ppF.name -eq 'PIN' -and @(Pp-PinChecks $ppM3).Count -eq 1) "said: '$(if ($ppWrong) { $ppWrong.Current.Name })'; focus: $(Pp-FocusText); PIN checks: $(@(Pp-PinChecks $ppM3).Count)"
    Pp-Words $ppWrong '3'
    Pp-Shot '3-wrong-pin'
    # a second wrong PIN, then Enter where the keyboard is: in the box it is Continue (checked again); on Not now it would close the prompt
    Pp-Type '9999'
    Key 0x0D
    Start-Sleep -Seconds 3
    Pp-Check '3: another wrong PIN and Enter: checked too, and the prompt is still open (Enter went to the box, not to Not now)' ((Pp-IsOpen) -and @(Pp-PinChecks $ppM3).Count -eq 2) "open: $(Pp-IsOpen); PIN checks: $(@(Pp-PinChecks $ppM3).Count); focus: $(Pp-FocusText)"
    $ppWrong2 = Find-Ui -Name "That PIN isn't right." -Contains
    $ppF = Pp-Focus
    Pp-Check '3: after the second wrong PIN the words are shown again and the keyboard is in the box' `
        ([bool]$ppWrong2 -and -not $ppWrong2.Current.IsOffscreen -and $ppF -and $ppF.type -eq 'Edit' -and $ppF.name -eq 'PIN') "said: '$(if ($ppWrong2) { $ppWrong2.Current.Name })'; focus: $(Pp-FocusText)"
    Pp-Words $ppWrong2 '3, the second wrong PIN'
    Pp-Shot '3-wrong-pin-twice'
    $ppNo = Pp-Button 'Not now'
    if ($ppNo) { [void](Invoke-Element $ppNo) }
    $ppClosed = Pp-WaitClosed
    Start-Sleep -Milliseconds 800
    $ppF = Pp-Focus
    Pp-Check '3: Not now (the button) closes it, and the keyboard is back on the Account button it was asked from' ($ppClosed -and $ppF -and "$($ppF.name)" -like 'Account, *') (Pp-FocusText)
    Pp-Check '3: still asked for: the page keeps its words and its button' ((Pp-PageWords $ppKid) -eq "$ppKid needs its PIN." -and [bool](Pp-PageButton)) "words: '$(Pp-PageWords $ppKid)'"

    $ppBtn = Pp-PageButton
    if ($ppBtn) { [void][OffscreenUi]::SetFocus($ppBtn); Start-Sleep -Milliseconds 400; Key 0x0D }   # the page's button, by the keyboard
    $ppAsked = Pp-WaitOpen 10
    if (-not $ppAsked -and $ppBtn) { Say 'pin: Enter on the page''s Enter PIN opened nothing; invoking it'; [void](Invoke-Element $ppBtn); $ppAsked = Pp-WaitOpen 10 }
    Start-Sleep -Milliseconds 700
    Pp-Check '3: the page''s Enter PIN opens the prompt, the keyboard in its box' ($ppAsked -and (Pp-Focus).name -eq 'PIN') (Pp-FocusText)
    Pp-Type $ppPin
    $ppGo = Pp-Button 'Continue'
    if ($ppGo) { [void](Invoke-Element $ppGo) }
    $ppClosed = Pp-WaitClosed
    $script:ppLastPin = Get-Epoch
    $ppLoaded = Wait-Until { if (-not (Pp-PageWords $ppKid) -and @(Pp-Cards).Count -ge 1) { $true } } -Seconds 25 -PollMs 300
    Start-Sleep -Milliseconds 800
    $ppF = Pp-Focus
    $ppChecks = @(Pp-PinChecks $ppM3)
    Pp-Check '3: the right PIN (Continue) closes it and the same page loads again in place (its titles, no words), three PIN checks in all' ($ppClosed -and [bool]$ppLoaded -and $ppChecks.Count -eq 3) "titles in view: $(@(Pp-Cards).Count); PIN checks: $($ppChecks.Count)"
    Pp-Check '3: after it the keyboard is on an element of the window, in view' ($ppF -and $ppF.rect -and $ppF.type -ne 'Window') (Pp-FocusText)
    Pp-Shot '3-page-reloaded'
    $ppItem = Pp-AccountEnterPin
    Pp-Check '3: Enter PIN has left the Account menu' (-not $ppItem -and [bool](Find-Ui -Name 'Settings' -Type 'Button')) "menu open: $([bool](Find-Ui -Name 'Settings' -Type 'Button'))"
    Pp-Shot '3-account-menu-after'
    Key 0x1B; Start-Sleep -Milliseconds 800
}

# ---- 3b. Home's saved copy under the refusal, scrolled, then the PIN from the Account menu: its scroll offset before and after -----
# Two other ways in were tried and say nothing about the PIN: R alone, with nothing refused, takes a scrolled Home back to its top
# (measured: 18.37% -> 0.00%), and coming back to Home with the Back key reads nothing (no refusal, no prompt). So: Home is opened
# while the proof is refused (its saved copy shows), the prompt is closed with Not now, Home is scrolled, and the PIN is entered from
# the Account menu: Home is read again behind what it shows.
function Pp-PageAt {
    # where the page is: its scroll offset (percent), and the top title in view with its top edge
    $card = Pp-Cards | Where-Object { $r = [OffscreenUi]::RectOf($_); -not $r.IsEmpty -and $r.Height -ge 8 -and $r.Top -ge 60 } | Sort-Object { [OffscreenUi]::RectOf($_).Top }, { [OffscreenUi]::RectOf($_).Left } | Select-Object -First 1
    @{ Scroll = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, -1); Card = $(if ($card) { [string]$card.Current.Name } else { '' }); Top = $(if ($card) { [int][OffscreenUi]::RectOf($card).Top } else { -1 }) }
}
Pp-Settle
$ppM4 = Get-Mark
[void](Pp-EndProofs)
Open-Nav 'Home'; $script:page = 'home'
$ppOpened = Pp-WaitOpen 25
Start-Sleep -Milliseconds 700
Pp-Check '3b: Home opened while the proof is refused: the prompt opens by itself (a second refusal, its own prompt), the keyboard in its box' ($ppOpened -and (Pp-Focus).name -eq 'PIN') "refused requests: $(@(Pp-Refused $ppM4).Count); focus: $(Pp-FocusText)"
if ($ppOpened) {
    Pp-Shot '3b-home-prompt'
    Key 0x1B
    [void](Pp-WaitClosed)
    Start-Sleep -Seconds 2
    $ppHomeWords = Pp-PageWords $ppKid
    $ppHomeCards = @(Pp-Cards).Count
    $ppHomeBtn = [bool](Pp-PageButton)
    Say "pin: Home under the refusal: words '$ppHomeWords'; its own Enter PIN button: $ppHomeBtn; titles in view: $ppHomeCards"
    Pp-Check '3b: Not now on Home: it says the profile needs its PIN (a button of its own, or the way to the Account menu''s)' `
        ($ppHomeWords -eq "$ppKid needs its PIN." -and $ppHomeBtn -or $ppHomeWords -eq "$ppKid needs its PIN. Choose Enter PIN in the Account menu.") "words: '$ppHomeWords'; button: $ppHomeBtn; titles in view: $ppHomeCards"
    Pp-Shot '3b-home-refused'
    if ($ppHomeCards -ge 2) {
        foreach ($ppPct in 45, 60) { [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $ppPct); Start-Sleep -Milliseconds 1500; if (@(Pp-Cards).Count -ge 2) { break } }
        $ppH0 = Pp-PageAt
        Pp-Shot '3b-home-before'
        $ppF0 = Pp-FocusText
        $ppItem = Pp-AccountEnterPin
        if ($ppItem) { [void](Invoke-Element $ppItem) }
        $ppAsked = Pp-WaitOpen 10
        Start-Sleep -Milliseconds 700
        $ppDuring = [OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, -1)
        Pp-Type $ppPin
        Key 0x0D
        $ppClosed = Pp-WaitClosed
        $script:ppLastPin = Get-Epoch
        Start-Sleep -Seconds 8
        $ppH1 = Pp-PageAt
        $ppReread = @(Get-Requests $ppM4 | Where-Object { $_.route -like 'native-home*' -and $_.status -eq 200 }).Count
        # the refusal's bar at Home's top leaves with the PIN, so the titles under it close up by its room (31 px seen in Cinematic,
        # 64 px in Classic) and the offset's percent rises with the shorter page: the same title still in view, moved up by the
        # bar's room at most, never down
        $ppMoved = $ppH0.Top - $ppH1.Top
        Pp-Check '3b: Home scrolled down, then the right PIN from the Account menu: Home is read again and stays where it was scrolled (the same title in view, moved up by no more than the refusal''s bar that leaves, 80 px)' `
            ($ppAsked -and $ppClosed -and $ppReread -ge 1 -and $ppH0.Scroll -gt 5 -and $ppH1.Scroll -ge $ppH0.Scroll - 0.5 -and $ppH1.Scroll -le $ppH0.Scroll + 8 -and $ppH1.Card -eq $ppH0.Card -and $ppMoved -ge -2 -and $ppMoved -le 80) `
            ("scroll before {0:N2}%, with the prompt open {1:N2}%, after the PIN {2:N2}%; the top title in view '{3}' at {4} -> '{5}' at {6} ({8} px up); Home reads answered 200 since: {7}" -f $ppH0.Scroll, $ppDuring, $ppH1.Scroll, $ppH0.Card, $ppH0.Top, $ppH1.Card, $ppH1.Top, $ppReread, $ppMoved)
        Pp-Check '3b: Home shows its titles, with no words about the PIN left' (@(Pp-Cards).Count -ge 1 -and -not (Pp-PageWords $ppKid)) "titles in view: $(@(Pp-Cards).Count); words: '$(Pp-PageWords $ppKid)'"
        $ppF1 = Pp-FocusText
        # the refusal's own Enter PIN button leaves with the refusal: from it the keyboard can only go to another element of the page
        $ppGone = $ppF0 -like "Button 'Enter PIN'*"
        Pp-Check '3b: after it the keyboard is back where it was before the Account menu (on the Account button the menu opened from, or, when it was on the refusal''s Enter PIN button that is gone, on a named element of the page)' `
            ($ppF1 -ne 'nothing' -and $ppF1 -notlike 'Window*' -and $ppF1 -notlike "* ''*" -and ($ppF1 -eq $ppF0 -or $ppF1 -like "Button 'Account, *" -or $ppGone)) "before the menu: $ppF0; after the PIN: $ppF1"
        Pp-Shot '3b-home-after'
    }
    else {
        # Home keeps no titles under the refusal: nothing is scrolled, the PIN is entered and Home loads
        Pp-Check '3b: Home scrolled down, then the right PIN from the Account menu: Home is read again and stays where it was scrolled (the same offset, the same title at the same height)' $false "Home shows no titles under the refusal ($ppHomeCards in view): there is no scrolled place to keep"
        $ppItem = Pp-AccountEnterPin
        if ($ppItem) { [void](Invoke-Element $ppItem) }
        if (Pp-WaitOpen 10) { Pp-Type $ppPin; Key 0x0D; [void](Pp-WaitClosed); $script:ppLastPin = Get-Epoch; Start-Sleep -Seconds 6 }
    }
}
[void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)

# ---- 4. mid-video --------------------------------------------------------------------------------------------------------------
$ppFilm = $fixture.movie.name
$ppBox = Wait-Ui -Name 'Search' -Type 'Edit' -Contains -Seconds 10
if ($ppBox) {
    [void][OffscreenUi]::SetFocus($ppBox)
    try { ($ppBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($ppFilm) } catch { }
    Start-Sleep -Milliseconds 600
    Key 0x0D
    Open-Card $ppFilm
}
$ppPage = Wait-ItemPage $ppFilm
Pp-Check '4: the film''s page opens (as the PIN profile)' ([bool]$ppPage) $ppFilm
Start-Sleep -Seconds 2
$ppPlayAt = Get-Epoch
$ppPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
if ($ppPlay) { [void](Invoke-Element $ppPlay) }
$ppLit = Wait-Until { $v = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7); if ($v -gt 20) { $v } } -Seconds 60 -PollMs 100
$ppStart = Wait-Until { S111-Reports 'NativeStart' $ppPlayAt | Select-Object -First 1 } -Seconds 20 -PollMs 300
Pp-Check '4: the film plays (the picture, Silo''s own start)' ([bool]$ppLit -and [bool]$ppStart) "$ppLit% not black"
if ($ppStart) {
    $ppSid = $ppStart.play_session
    [void](Wait-Until { S111-Reports 'NativeProgress' $ppPlayAt | Where-Object { $_.play_session -eq $ppSid } | Select-Object -First 1 } -Seconds 25 -PollMs 300)
    Pp-Settle
    $ppM5 = Get-Mark; $ppEndAt = Get-Epoch
    [void](Pp-EndProofs)
    $ppNoticeWords = "$ppKid needs its PIN again. Your place is saved once you enter it."
    $ppNotice = Wait-Ui -Name $ppNoticeWords -Seconds 40 -PollMs 150
    $ppOver = Pp-IsOpen
    Pp-Shot '4-notice'
    Pp-Check "4: the proof ended while the video plays: the notice says ""$ppNoticeWords""" ([bool]$ppNotice) $(if ($ppNotice) { "after $('{0:N1}' -f ((Get-Epoch) - $ppEndAt)) s, $(Pp-R ([OffscreenUi]::RectOf($ppNotice)))" } else { "refused requests: $(@(Pp-Refused $ppM5).Count)" })
    # the video goes on: watched for 14 s, the prompt looked for throughout
    $ppSeen = $ppOver; $ppFrom = Get-Epoch
    while ((Get-Epoch) - $ppFrom -lt 14) { if (Pp-IsOpen) { $ppSeen = $true }; Start-Sleep -Milliseconds 400 }
    # (a request refused for the proof is logged before its route is named: by its path)
    $ppTries = @(Get-Requests $ppM5 | Where-Object { $_.path -match '/playback/[^/]+/progress$' -and $_.status -eq 403 })
    $ppLit2 = [OffscreenUi]::RegionLit($script:hwnd, $script:ui.Id, 0.3, 0.3, 0.7, 0.7)
    $ppStopsMid = @(Get-Requests $ppM5 | Where-Object { $_.method -eq 'DELETE' -and $_.path -match '/playback/[^/]+$' }).Count
    Pp-Check '4: NO prompt opens over the player (looked for from the refusal on, 14 s and more)' (-not $ppSeen) "a prompt seen: $ppSeen"
    Pp-Check '4: the video plays on (the picture, its reports still tried, no stop, still the player)' ($ppLit2 -gt 20 -and $ppTries.Count -ge 2 -and $ppStopsMid -eq 0 -and -not (Wait-ItemPage $ppFilm 0.3)) "$ppLit2% not black; reports refused since: $($ppTries.Count); stops: $ppStopsMid"
    Pp-Shot '4-playing-on'

    Key 0xA6   # the Back key leaves the player
    $ppOpened = Pp-WaitOpen 30
    Start-Sleep -Milliseconds 800
    $ppBackOn = [bool](Wait-ItemPage $ppFilm 5)
    Pp-Check '4: after the player is left the prompt comes, on the film''s page, the keyboard in its box' ($ppOpened -and $ppBackOn -and (Pp-Focus).name -eq 'PIN') "prompt: $ppOpened; the film's page: $ppBackOn; focus: $(Pp-FocusText)"
    Pp-Shot '4-prompt-after-player'
    Start-Sleep -Seconds 3   # the leave's own stop is refused first
    $ppRefusedStops = @(Get-Requests $ppM5 | Where-Object { $_.method -eq 'DELETE' -and $_.path -match '/playback/[^/]+$' -and $_.status -eq 403 }).Count
    $ppM6 = Get-Mark
    Pp-Type $ppPin
    Key 0x0D
    $ppClosed = Pp-WaitClosed
    $script:ppLastPin = Get-Epoch
    Start-Sleep -Seconds 10
    $ppStops = @(S111-Reports 'NativeStop' $ppPlayAt | Where-Object { $_.play_session -eq $ppSid })
    # every write after the PIN, but the PIN's own check and the live updates' ticket (the socket connects again: no place in it)
    $ppWrites = @(Get-Requests $ppM6 | Where-Object { $_.method -ne 'GET' -and $_.route -notin @('native-verify-pin', 'native-events-ticket') -and "$($_.ua)" -notmatch 'WindowsPowerShell' })
    $ppTaken = @($ppWrites | Where-Object { $_.status -lt 300 })
    $ppPlace = if ($ppStops.Count) { [double]$ppStops[0].position / 1e7 } else { -1 }
    $ppPlayed = (Get-Epoch) - $ppPlayAt
    Pp-Check '4: after the right PIN the held place is sent exactly once (the fake''s record: one stop taken for the play, at the spot, nothing else written)' `
        ($ppClosed -and $ppStops.Count -eq 1 -and $ppPlace -gt 3 -and $ppPlace -lt $ppPlayed -and @($ppTaken | Where-Object { $_.route -eq 'native-playback-stop' }).Count -eq 1 -and $ppTaken.Count -eq 1) `
        ("stops the fake took for the play: {0}, at {1:N1} s; refused before the PIN: {2}; writes after the PIN: {3}" -f $ppStops.Count, $ppPlace, $ppRefusedStops, (($ppWrites | ForEach-Object { "$($_.method) $($_.route) $($_.status)" }) -join ', '))
    $ppFake = @((S111-Native).plays | Where-Object { $_.session_id -eq $ppSid })
    Pp-Check '4: the fake holds the play as stopped by the app' ($ppFake.Count -eq 1 -and $ppFake[0].ended -eq 'stopped') "ended: $($ppFake[0].ended); stop id from: $($ppFake[0].stop_id_kind)"
    Start-Sleep -Milliseconds 500
    $ppF = Pp-Focus
    Pp-Check '4: after it the keyboard is on an element of the film''s page, in view' ($ppF -and $ppF.rect -and $ppF.type -ne 'Window') (Pp-FocusText)
    Pp-Shot '4-after-pin'
}

# ---- 5. a play that could not start --------------------------------------------------------------------------------------------
if (Wait-ItemPage $ppFilm 5) {
    $ppM7 = Get-Mark
    [void](Pp-EndProofs)
    $ppPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
    if (-not $ppPlay) { $ppPlay = Wait-Ui -Name 'Resume' -Type 'Button' -Contains -Seconds 3 }
    if ($ppPlay) { [void](Invoke-Element $ppPlay) }
    $ppStartWords = "$ppKid needs its PIN before this can play."
    $ppSaid = Wait-Ui -Name $ppStartWords -Seconds 40 -PollMs 200
    Start-Sleep -Milliseconds 800
    $ppBar = Find-Ui -Id 'MpvSignInAgainButton'
    $ppWin = Pp-Window
    Pp-Check "5: a play that could not start says ""$ppStartWords"" with Enter PIN on the message bar, both in view" `
        ([bool]$ppSaid -and $ppBar -and $ppBar.Current.Name -eq 'Enter PIN' -and (Pp-Inside ([OffscreenUi]::RectOf($ppBar)) $ppWin) -and (Pp-Inside ([OffscreenUi]::RectOf($ppSaid)) $ppWin)) `
        "said: $([bool]$ppSaid); button: '$(if ($ppBar) { $ppBar.Current.Name })' $(if ($ppBar) { Pp-R ([OffscreenUi]::RectOf($ppBar)) }); refused requests: $(@(Pp-Refused $ppM7).Count)"
    Start-Sleep -Seconds 3
    Pp-Check '5: no prompt opens by itself over the player page' (-not (Pp-IsOpen))
    Pp-Shot '5-could-not-start'
    if ($ppBar) {
        [void](Invoke-Element $ppBar)
        $ppAsked = Pp-WaitOpen 10
        Start-Sleep -Milliseconds 700
        Pp-Check '5: the bar''s Enter PIN opens the prompt, the keyboard in its box' ($ppAsked -and (Pp-Focus).name -eq 'PIN') (Pp-FocusText)
        Pp-Shot '5-prompt'
        Pp-Type $ppPin
        Key 0x0D
        $ppClosed = Pp-WaitClosed
        $script:ppLastPin = Get-Epoch
        Start-Sleep -Seconds 3
        $ppF = Pp-Focus
        Pp-Check '5: the right PIN closes it, and the keyboard is on an element of the window, in view' ($ppClosed -and $ppF -and $ppF.rect -and $ppF.type -ne 'Window') (Pp-FocusText)
        Pp-Shot '5-after-pin'
    }
    if (-not (Wait-ItemPage $ppFilm 1)) { Key 0xA6; Start-Sleep -Seconds 3 }   # the player's page is left
    Say "pin: after the refused start, back on the film's page: $([bool](Wait-ItemPage $ppFilm 5))"
}
else { Pp-Check '5: on the film''s page for the play that cannot start' $false 'not on the film''s page' }

# ---- 6. a 40-character name, at the window's size and at 500 x 400 -------------------------------------------------------------
[void](S111-Modes @{ native_pin_name = $ppLong })
$ppOut = Pp-Switch 'Main' ''
$ppBack = if ($ppOut) { Pp-Switch $ppLong $ppPin } else { $false }
$script:ppLastPin = Get-Epoch
Pp-Check '6: the PIN profile, renamed to 40 characters, is switched to again' ($ppOut -and $ppBack) "to Main: $ppOut; back: $ppBack"
if ($ppBack) {
    Pp-Settle
    $ppM8 = Get-Mark
    [void](Pp-EndProofs)
    Open-Library 'Movies'
    $ppOpened = Pp-WaitOpen 25
    if (-not $ppOpened) { $ppBtn = Pp-PageButton; if ($ppBtn) { [void](Invoke-Element $ppBtn); $ppOpened = Pp-WaitOpen 10 } }
    Start-Sleep -Milliseconds 800
    if ($ppOpened) {
        Pp-Look $ppLong '6-long-name' '6, the window''s size'
        $ppT = Find-Ui -Name (Pp-Title $ppLong) -Type 'Text'
        $ppD = Pp-Dialog
        if ($ppT -and $ppD) {
            $ppTr = [OffscreenUi]::RectOf($ppT); $ppDr = [OffscreenUi]::RectOf($ppD)
            Pp-Check '6, the window''s size: the 40-character title is whole inside the window, on one or two lines' ((Pp-Inside $ppTr $ppDr) -and $ppTr.Height -le 64) "title $(Pp-R $ppTr); prompt $(Pp-R $ppDr)"
        }
        [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 500, 400)
        Start-Sleep -Seconds 2
        Say "pin: the window is now $(([OffscreenUi]::WindowGeometry($script:hwnd)) -join ',')"
        Pp-Check '6, 500 x 400: the prompt is still open after the window shrank, the keyboard in its box' ((Pp-IsOpen) -and (Pp-Focus).name -eq 'PIN') (Pp-FocusText)
        Pp-Look $ppLong '6-long-name-500x400' '6, 500 x 400'
        $ppT = Find-Ui -Name (Pp-Title $ppLong) -Type 'Text'
        $ppD = Pp-Dialog
        if ($ppT -and $ppD) {
            $ppTr = [OffscreenUi]::RectOf($ppT); $ppDr = [OffscreenUi]::RectOf($ppD)
            Pp-Check '6, 500 x 400: the 40-character title is whole inside the window, on at most three lines' ((Pp-Inside $ppTr $ppDr) -and $ppTr.Height -le 96) "title $(Pp-R $ppTr); prompt $(Pp-R $ppDr)"
        }
        Pp-Type '0000'
        Key 0x0D
        $ppWrong = Wait-Ui -Name "That PIN isn't right." -Contains -Seconds 10
        Start-Sleep -Milliseconds 800
        Pp-Words $ppWrong '6, 500 x 400'
        Pp-Check '6, 500 x 400: after the wrong PIN the keyboard is in the box' ((Pp-Focus).name -eq 'PIN') (Pp-FocusText)
        Pp-Shot '6-long-name-500x400-wrong'
        Key 0x1B
        Pp-Check '6, 500 x 400: Escape closes it' (Pp-WaitClosed)
        Start-Sleep -Milliseconds 800
        Pp-Shot '6-page-500x400'
    }
    else { Pp-Check '6: the prompt opens for the renamed profile' $false "refused requests: $(@(Pp-Refused $ppM8).Count)"; Pp-Shot '6-no-prompt' }
    [OffscreenUi]::Resize($script:hwnd, $script:ui.Id, [int]$ppSize[0], [int]$ppSize[1])
    Start-Sleep -Seconds 1
}
$ppAll = @($checks.Keys | Where-Object { $_ -like "pin ($ppTheme):*" })
Say ("pin ({0}): {1} of {2} checks passed" -f $ppTheme, @($ppAll | Where-Object { $checks[$_].ok }).Count, $ppAll.Count)
