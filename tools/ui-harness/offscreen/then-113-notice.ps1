# Nixie 1.13, the clear stream (pass 2: "an X and 'don't show again' on every notice kind"): Home in the current NIXIE_LAYOUT theme.
# C, the menu key, "Remove from Continue watching": the notice says so with Undo, "Don't show these again" and its X, drawn whole
# and apart. "Don't show these again" turns the kind off and does only that: the notice says so and where it comes back, with no
# Undo and no button for the kind, still Home, nothing put back or sent. The next removal is done and nothing is said.
# Settings > Appearance > Notices says what is off; "Show them again" brings it back, and Home's next removal says so again.
# Shots <tag>-notice-*.png. Dot-sourced by drive.ps1: every name here starts with n113.

$n113Tag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { 'notice-' + $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'notice-classic' }
$n113Off = 'Turned off: notices after a title leaves Continue watching or Up next. Settings > Appearance shows them again.'

function N113-Focus { $x = [string][OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($x) { $x | ConvertFrom-Json } }
function N113-Posts([double]$Since) { @(Get-Requests $Since | Where-Object { $_.route -eq 'user-data' -and $_.method -eq 'POST' }).Count }
function N113-Hide { Find-Ui -Name "Don't show these again" -Type 'Button' }

# C: the keyboard on Continue watching's first title; the menu key: its menu; Remove: it goes. The title's name, or $null.
# Editorial's C puts the keyboard on its hero's Resume (no menu there): its Up next column's lines are tried then, in order.
function N113-Remove {
    Key 0x43; Start-Sleep -Milliseconds 800   # C
    $n113At = N113-Focus
    Key 0x5D                                  # the menu key (Shift+F10 cannot be posted: WinUI reads the real Shift)
    $n113Entry = Wait-Ui -Name 'Remove from Continue watching' -Type 'MenuItem' -Seconds 3
    if (-not $n113Entry) {
        Key 0x1B; Start-Sleep -Milliseconds 400
        $n113List = Find-Ui -Id 'UpNextList'
        if ($n113List) {
            $n113Focusable = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsKeyboardFocusableProperty, $true)
            foreach ($n113Line in @($n113List.FindAll([System.Windows.Automation.TreeScope]::Descendants, $n113Focusable)) | Select-Object -First 6) {
                [void][OffscreenUi]::SetFocus($n113Line); Start-Sleep -Milliseconds 400
                $n113At = N113-Focus
                Key 0x5D
                $n113Entry = Wait-Ui -Name 'Remove from Continue watching' -Type 'MenuItem' -Seconds 2
                if ($n113Entry) { break }
                Key 0x1B; Start-Sleep -Milliseconds 300
            }
        }
    }
    if (-not $n113Entry) { return $null }
    [void](Invoke-Element $n113Entry)
    if ($n113At) { $n113At.Name } else { '(unnamed)' }
}

Start-Sleep -Seconds 2   # Home's own load is over (the step waited for its rows)

# ---- the notice, with the kind's button beside Undo and its X ------------------------------------------------------------------
$n113T0 = Get-Epoch
$n113First = N113-Remove
Check "notice ($n113Tag): C, the menu key and Remove from Continue watching take a title out" ([bool]$n113First) "$n113First"
$n113Notice = Wait-Ui -Name 'from Continue watching' -Type 'Text' -Contains -Seconds 4
$n113Undo = Find-Ui -Name 'Undo' -Type 'Button'
$n113Hide = N113-Hide
$n113Close = Find-Ui -Name 'Close the notice' -Type 'Button'
Check "notice ($n113Tag): the notice says so, with Undo, Don't show these again and its X" ($n113Notice -and $n113Undo -and $n113Hide -and $n113Close) "notice $([bool]$n113Notice), Undo $([bool]$n113Undo), hide $([bool]$n113Hide), X $([bool]$n113Close)"
if ($n113Hide) {
    Check "notice ($n113Tag): Narrator reads the button by its words, and hears where the notices come back" ($n113Hide.Current.Name -eq "Don't show these again" -and $n113Hide.Current.HelpText -like '*Settings > Appearance shows them again.') "$($n113Hide.Current.Name) / $($n113Hide.Current.HelpText)"
    $n113Win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
    $n113Rects = @($n113Undo, $n113Hide, $n113Close) | Where-Object { $_ } | ForEach-Object { [OffscreenUi]::RectOf($_) }
    $n113Apart = $n113Rects.Count -eq 3 -and $n113Rects[0].Right -le $n113Rects[1].Left -and $n113Rects[1].Right -le $n113Rects[2].Left
    $n113Inside = @($n113Rects | Where-Object { $_.Width -ge 8 -and $_.Height -ge 8 -and $_.Left -ge $n113Win.Left -and $_.Right -le $n113Win.Right -and $_.Bottom -le $n113Win.Bottom }).Count -eq 3
    Check "notice ($n113Tag): Undo, the button and the X are drawn whole inside the window, side by side, none over another" ($n113Apart -and $n113Inside) (($n113Rects | ForEach-Object { "$_" }) -join ' | ')
}
Shot "$n113Tag-notice-with-kind-1920"

# ---- Don't show these again: the kind off, and only that ----------------------------------------------------------------------
$n113Posted = Wait-Until { if ((N113-Posts $n113T0) -ge 1) { $true } } -Seconds 5
$n113T1 = Get-Epoch
if ($n113Hide) { [void](Invoke-Element $n113Hide) }
$n113Said = Wait-Ui -Name $n113Off -Type 'Text' -Seconds 4
Check "notice ($n113Tag): Don't show these again: the notice says the kind is off, and where it comes back" ([bool]$n113Said) $(if ($n113Said) { $n113Said.Current.Name })
Start-Sleep -Milliseconds 600
Check "notice ($n113Tag): ... with no Undo and no button for the kind on it" (-not (Find-Ui -Name 'Undo' -Type 'Button') -and -not (N113-Hide)) ''
Check "notice ($n113Tag): ... and nothing else: still Home (its own notice), nothing put back or sent to the server" ($n113Posted -and (N113-Posts $n113T1) -eq 0 -and (Find-Ui -Id 'NoticeCloseButton') -and -not (Find-Ui -Name 'Removed' -Type 'Text' -Contains)) "posts after it: $(N113-Posts $n113T1)"
Shot "$n113Tag-notice-kind-off-1920"
$n113X = Find-Ui -Name 'Close the notice' -Type 'Button'
if ($n113X) { [void](Invoke-Element $n113X) }
[void](Wait-Until { if (-not (Find-Ui -Name $n113Off -Type 'Text')) { $true } } -Seconds 4)

# ---- the kind off: the next removal is done, and nothing is said ---------------------------------------------------------------
$n113T2 = Get-Epoch
$n113Second = N113-Remove
$n113Done = Wait-Until { if ((N113-Posts $n113T2) -ge 1) { $true } } -Seconds 5
Start-Sleep -Milliseconds 1500
Check "notice ($n113Tag): the kind off, the next removal is done and no notice says it" ($n113Second -and $n113Done -and -not (Find-Ui -Name 'from Continue watching' -Type 'Text' -Contains) -and -not (Find-Ui -Name 'Undo' -Type 'Button')) "$n113Second; posted $([bool]$n113Done)"

# ---- 1.14.1 (BH-1141-m1): the kind off, Ctrl+Z still undoes it (the notice's usual 10 s): the title back, its resume point sent back
# (a second user-data POST), still with nothing drawn. Until then the removal was kept nowhere: Ctrl+Z did nothing, the resume point was lost
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'chord-keys.ps1') }
$n113T3 = Get-Epoch
if ($n113Second) { CK-Key 'Ctrl+Z' }
$n113Undone = Wait-Until { if ((N113-Posts $n113T3) -ge 1) { $true } } -Seconds 5
$n113Returned = if ($n113Second) { Wait-Ui -Name $n113Second -Seconds 4 -OffscreenToo }
Check "notice ($n113Tag): the kind off, Ctrl+Z still undoes the removal: the title back and its resume point sent back, with no notice drawn" ($n113Second -and $n113Undone -and $n113Returned -and -not (Find-Ui -Name 'from Continue watching' -Type 'Text' -Contains) -and -not (Find-Ui -Name 'Undo' -Type 'Button')) "$n113Second; sent back $([bool]$n113Undone); on screen $([bool]$n113Returned); focus $(CK-Focus)"

# ---- Settings > Appearance > Notices: what is off, and the way back ------------------------------------------------------------
Open-Nav 'Settings'
$n113Line = Wait-Ui -Name 'Turned off: notices after a title leaves Continue watching or Up next' -Contains -Seconds 10 -OffscreenToo
Check "notice ($n113Tag): Settings > Appearance says which notices are off" ([bool]$n113Line) $(if ($n113Line) { $n113Line.Current.Name })
$n113Again = Find-Ui -Name 'Show them again' -Type 'Button' -OffscreenToo
if ($n113Again) { [void](Invoke-Element $n113Again) }
$n113Back = Wait-Ui -Name 'Every notice shows.' -Contains -Seconds 4 -OffscreenToo
Check "notice ($n113Tag): Show them again: every notice shows, and the line says so" ([bool]$n113Back) $(if ($n113Back) { $n113Back.Current.Name })
Shot "$n113Tag-notice-settings-1920"

Open-Nav 'Home'
Start-Sleep -Seconds 2
$n113Third = N113-Remove
$n113Again2 = Wait-Ui -Name 'from Continue watching' -Type 'Text' -Contains -Seconds 4
Check "notice ($n113Tag): back on Home, the next removal says so again, with the button" ($n113Third -and $n113Again2 -and (N113-Hide)) "$n113Third"
