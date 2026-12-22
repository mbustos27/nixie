# Nixie 1.21 (what's new): Shuffle, the calendar and Home's "On your other devices" as drawn in the current NIXIE_LAYOUT and NIXIE_THEME.
# Covers: a play on another device comes to Home by itself (the row's own timer) and its place is updated in place; the row's card is glass with a
# name for Narrator; a library's toolbar has Shuffle and it plays; the Account menu's Calendar opens with a season on one line, says what isn't in the
# library yet, says so when the server's reads fail (never "nothing came out"), takes the keyboard, and the arrows move along its lines; a show's menu has Shuffle; Continue here starts where the other device is.
# Run: FAKESERVER_WHATSNEW=1, run-offscreen.ps1 ... -Script login -Then <absolute path to this file>   (names here start with w121)

$w121Tag = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'classic' }
$w121New = (Invoke-Server '/__harness/sessions').whats_new
if (-not $w121New) { Check "what's new ($w121Tag): the fake server has the dated titles (FAKESERVER_WHATSNEW=1)" $false ''; return }

function W121-Into($El) { $p = $null; if ($El -and $El.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$p)) { try { $p.ScrollIntoView() } catch { } } }
function W121-Focused { try { [System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name } catch { '' } }
# the keyboard's element by the window's own tree (a private desktop has no foreground window to ask)
function W121-FocusName {
    $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    $e = @(([OffscreenUi]::Root($script:hwnd, $script:ui.Id)).FindAll([System.Windows.Automation.TreeScope]::Descendants, $c)) | Select-Object -Last 1
    if ($e) { $e.Current.Name } else { W121-Focused }
}
function W121-Rules([object[]]$Rules) { [void](Invoke-WebRequest -Uri "$($script:serverUrl)/__harness/latency" -Method POST -UseBasicParsing -ContentType 'application/json' -Body (ConvertTo-Json -Depth 4 -Compress @{ rules = $Rules })) }
function W121-Plays($Mark) { Wait-Until { @(Get-Requests $Mark | Where-Object { $_.route -eq 'report-playing' }) | Select-Object -First 1 } -Seconds 60 -PollMs 250 }
function W121-LeavePlayer {
    Start-Sleep -Milliseconds 1500
    $mark = Get-Mark
    Key 0xA6
    $gone = Wait-Until { @(Get-Requests $mark | Where-Object { $_.route -eq 'report-stopped' }) | Select-Object -First 1 } -Seconds 8 -PollMs 200
    if (-not $gone) { $b = Find-Ui -Id 'BackButton'; if ($b) { [void](Invoke-Element $b) } }
    Start-Sleep -Milliseconds 2000
}

[OffscreenUi]::Resize($script:hwnd, $script:ui.Id, 1920, 1080)
Start-Sleep -Milliseconds 800

# ---- Home: the row comes by itself ----------------------------------------------------------------------------------------------
$w121Film = $w121New.films[0]
Check "what's new ($w121Tag): Home has no row while nothing plays elsewhere" (-not (Find-Ui -Name 'Continue here' -Contains -OffscreenToo)) ''
[void](Invoke-WebRequest -Uri "$($script:serverUrl)/__harness/sessions" -Method POST -UseBasicParsing -ContentType 'application/json' -Body (ConvertTo-Json -Depth 4 -Compress @{ sessions = @(
    @{ device = 'Living room TV'; id = $w121New.film_ids[0]; seconds = 95; paused = $false }, @{ device = 'Tablet'; id = $w121New.aired_id; seconds = 40; paused = $true }) }))
$w121Card = Wait-Ui -Name "Continue here: $w121Film, on Living room TV" -Contains -OffscreenToo -Seconds 45 -PollMs 500
Check "what's new ($w121Tag): the row comes to Home by itself, its card named for what a press does" ([bool]$w121Card) $(if ($w121Card) { $w121Card.Current.Name } else { 'no card in 45 s' })
Check "what's new ($w121Tag): the row's title is On your other devices" ([bool](Find-Ui -Name 'On your other devices' -OffscreenToo)) ''
if ($w121Card) {
    W121-Into $w121Card
    [void][OffscreenUi]::SetFocus($w121Card)
    Start-Sleep -Milliseconds 1500
    $w121Box = $w121Card.Current.BoundingRectangle
    Check "what's new ($w121Tag): the card is drawn at its size, in the page's view" ($w121Box.Width -gt 300 -and $w121Box.Height -gt 120 -and -not $w121Card.Current.IsOffscreen) "$([int]$w121Box.Width) x $([int]$w121Box.Height)"
    # (a row out of the page's view draws only its first card)
    Check "what's new ($w121Tag): the paused episode on the tablet has its own card" ([bool](Find-Ui -Name 'on Tablet, Paused at 0:40' -Contains)) ''
    Shot "$w121Tag-home-other-devices"
    [void](Invoke-WebRequest -Uri "$($script:serverUrl)/__harness/sessions" -Method POST -UseBasicParsing -ContentType 'application/json' -Body (ConvertTo-Json -Depth 4 -Compress @{ sessions = @(
        @{ device = 'Living room TV'; id = $w121New.film_ids[0]; seconds = 125; paused = $false }, @{ device = 'Tablet'; id = $w121New.aired_id; seconds = 40; paused = $true }) }))
    $w121Moved = Wait-Ui -Name 'on Living room TV, Playing at 2:05' -Contains -OffscreenToo -Seconds 45 -PollMs 500
    Check "what's new ($w121Tag): the place is updated while Home is on screen, the keyboard still on the card" ([bool]$w121Moved -and (W121-FocusName) -like '*on Living room TV*') "focus: $(W121-FocusName)"
    # a read that fails takes neither the row nor the keyboard away
    $w121Mark = Get-Mark
    W121-Rules @(, @('^/Sessions$', 'status:500'))
    $w121Failed = Wait-Until { @(Get-Requests $w121Mark | Where-Object { $_.route -eq 'sessions' -or $_.path -like '/Sessions*' } | Where-Object { [int]$_.status -eq 500 }) | Select-Object -First 1 } -Seconds 45 -PollMs 500
    Start-Sleep -Milliseconds 1200
    Check "what's new ($w121Tag): a failed read leaves the row and the keyboard on its card" ([bool]$w121Failed -and [bool](Find-Ui -Name 'on Living room TV' -Contains -OffscreenToo) -and (W121-FocusName) -like '*on Living room TV*') "failed read: $([bool]$w121Failed), focus: $(W121-FocusName)"
    W121-Rules @()
}

# ---- the calendar ---------------------------------------------------------------------------------------------------------------
# both reads of the dated titles fail and Upcoming has none: said as not read
W121-Rules @(@('^/Items\?.*premieredate', 'status:500'), @('^/Shows/Upcoming', 'empty'))
Open-Nav 'Calendar'
$w121Unread = Wait-Ui -Name "Couldn't load the calendar" -Contains -OffscreenToo -Seconds 15
Check "what's new ($w121Tag): a calendar the server couldn't give says so, not that nothing came out" ([bool]$w121Unread -and -not (Find-Ui -Name 'Nothing on the calendar' -Contains -OffscreenToo)) ''
Shot "$w121Tag-calendar-unread"
W121-Rules @()
Open-Nav 'Home'
Start-Sleep -Milliseconds 800
Open-Nav 'Calendar'
$script:page = 'nav:Calendar'
$w121Coming = Wait-Ui -Name 'Coming up' -OffscreenToo -Seconds 15
Check "what's new ($w121Tag): the Account menu's Calendar opens, with Coming up" ([bool]$w121Coming) ''
Start-Sleep -Milliseconds 1500
$w121Line = Find-Ui -Name "$($w121New.season), S" -Contains -Type 'Button' -OffscreenToo
Check "what's new ($w121Tag): a season out at once is one line that says it isn't in the library yet" ([bool]$w121Line -and $w121Line.Current.Name -like "*E1*$([char]0x2013)*E$($w121New.season_episodes), Not in the library yet") $(if ($w121Line) { $w121Line.Current.Name } else { 'no line' })
Check "what's new ($w121Tag): the past days are under Recently released" ([bool](Find-Ui -Name 'Recently released' -OffscreenToo) -and [bool](Find-Ui -Name "$($w121New.films[0]), Film" -Contains -OffscreenToo)) ''
Check "what's new ($w121Tag): arriving, the keyboard is on the first line" ((W121-FocusName) -like "$($w121New.films[1]), Film*") "focus: $(W121-FocusName)"
$w121Title = Find-Ui -Name 'Calendar' -Type 'Text' -OffscreenToo
$w121Row = Find-Ui -Name "$($w121New.films[1]), Film" -Contains -Type 'Button' -OffscreenToo
if ($w121Title -and $w121Row) {
    $w121Apart = [Math]::Abs($w121Title.Current.BoundingRectangle.Left - $w121Row.Current.BoundingRectangle.Left)
    Check "what's new ($w121Tag): at 1920 the calendar's lines start under its title" ($w121Apart -le 12) "$([int]$w121Apart) px apart"
}
Shot "$w121Tag-calendar"
$w121First = Find-Ui -Name "$($w121New.films[1]), Film" -Contains -Type 'Button' -OffscreenToo
if ($w121First) {
    [void][OffscreenUi]::SetFocus($w121First)
    Start-Sleep -Milliseconds 500
    $w121Before = W121-FocusName
    Key 0x28
    Start-Sleep -Milliseconds 700
    Check "what's new ($w121Tag): Down goes to the next line" ((W121-FocusName) -and (W121-FocusName) -ne $w121Before) "$w121Before -> $(W121-FocusName)"
}
if ($w121Line) {
    [void](Invoke-Element $w121Line)
    Check "what's new ($w121Tag): the season's line opens its show" ([bool](Wait-ItemPage $w121New.season 15)) ''
    Start-Sleep -Milliseconds 1200
    # the show's own menu
    $w121More = Find-Ui -Name 'More options' -Contains -Type 'Button' -OffscreenToo
    if ($w121More) { [void](Invoke-Element $w121More) }
    $w121Item = Wait-Ui -Name 'Shuffle' -Type 'MenuItem' -Seconds 6
    Check "what's new ($w121Tag): the show's More options has Shuffle" ([bool]$w121Item) $(if (-not $w121More) { 'no More options' })
    if ($w121Item) {
        $w121Mark = Get-Mark
        [void](Invoke-Element $w121Item)
        Check "what's new ($w121Tag): the show's Shuffle plays" ([bool](W121-Plays $w121Mark)) ''
        W121-LeavePlayer
    }
    # Back from the show: the calendar as it was, the keyboard on the line opened (it went to the first)
    if (-not (Find-Ui -Name 'Coming up' -OffscreenToo)) { Key 0xA6 }
    [void](Wait-Ui -Name 'Coming up' -OffscreenToo -Seconds 15)
    Start-Sleep -Milliseconds 1500
    Check "what's new ($w121Tag): Back to the calendar puts the keyboard on the line opened" ((W121-FocusName) -like "$($w121New.season), S*") "focus: $(W121-FocusName)"
    Shot "$w121Tag-calendar-back"
}

# ---- a library's Shuffle ---------------------------------------------------------------------------------------------------------
Open-Library 'Movies'
$w121Shuffle = Wait-Ui -Id 'ShuffleButton' -Seconds 20 -OffscreenToo
Check "what's new ($w121Tag): a film library's toolbar has Shuffle" ([bool]$w121Shuffle -and $w121Shuffle.Current.Name -eq 'Shuffle') ''
Start-Sleep -Milliseconds 2500
Shot "$w121Tag-library"
if ($w121Shuffle) {
    $w121Mark = Get-Mark
    [void](Invoke-Element $w121Shuffle)
    Check "what's new ($w121Tag): the library's Shuffle plays" ([bool](W121-Plays $w121Mark)) ''
    W121-LeavePlayer
}

# ---- Continue here ---------------------------------------------------------------------------------------------------------------
Open-Nav 'Home'
$w121Card = Wait-Ui -Name "Continue here: $w121Film, on Living room TV" -Contains -OffscreenToo -Seconds 45 -PollMs 500
Check "what's new ($w121Tag): the row is there again on Home" ([bool]$w121Card) ''
if ($w121Card) {
    $w121Mark = Get-Mark
    # by keyboard: the row remembers the card that had it, and Back returns there
    W121-Into $w121Card
    [void][OffscreenUi]::SetFocus($w121Card)
    Start-Sleep -Milliseconds 700
    Key 0x0D
    [void](W121-Plays $w121Mark)
    $w121At = Wait-Until { @((Invoke-Server '/__harness/summary').reports) | Where-Object { $_ -and "$($_.item)" -eq "$($w121New.film_ids[0])" -and [double]$_.position -ge 1200000000 } | Select-Object -First 1 } -Seconds 30 -PollMs 1000
    Check "what's new ($w121Tag): Continue here starts at the other device's place (2:05)" ([bool]$w121At) $(if ($w121At) { "$([math]::Round([double]$w121At.position / 1e7, 1)) s" } else { 'no report at 2:00 or later' })
    Shot "$w121Tag-continued"
    W121-LeavePlayer
    Start-Sleep -Milliseconds 2500
    Check "what's new ($w121Tag): Back from the player puts the keyboard on the card pressed" ((W121-FocusName) -like "*$w121Film, on Living room TV*") "focus: $(W121-FocusName)"
    Shot "$w121Tag-continued-back"
}

# ---- a button that turns itself off keeps the keyboard -----------------------------------------------------------------------------
# every episode read fails: a show library's Shuffle has nothing to play
W121-Rules @(, @('^/Shows/[^/]+/Episodes', 'status:500'))
Open-Library 'Shows'
$w121Shuffle = Wait-Ui -Id 'ShuffleButton' -Seconds 20 -OffscreenToo
Start-Sleep -Milliseconds 2000
if ($w121Shuffle) {
    [void][OffscreenUi]::SetFocus($w121Shuffle)
    Start-Sleep -Milliseconds 400
    Key 0x0D
    $w121Told = Wait-Ui -Name "Couldn't shuffle" -Contains -OffscreenToo -Seconds 20
    Check "what's new ($w121Tag): a Shuffle that fails says so, with no word of a button it hasn't" ([bool]$w121Told -and $w121Told.Current.Name -notmatch 'select Try again') $(if ($w121Told) { $w121Told.Current.Name } else { 'nothing said' })
    Check "what's new ($w121Tag): the keyboard is still on Shuffle" ((W121-FocusName) -eq 'Shuffle') "focus: $(W121-FocusName)"
}
W121-Rules @()

# ---- 1.21.1: a slow server: a show's Shuffle must not take over from what was started while it waited -------------------------------
Step-Season $false
Start-Sleep -Milliseconds 1500
W121-Rules @(, @('^/Shows/[^/]+/Episodes', 8000))
$w121More = Find-Ui -Name 'More options' -Contains -Type 'Button' -OffscreenToo
if ($w121More) { [void](Invoke-Element $w121More) }
$w121Item = Wait-Ui -Name 'Shuffle' -Type 'MenuItem' -Seconds 6
$w121Mark = Get-Mark
if ($w121Item) { [void](Invoke-Element $w121Item) }
Open-Library 'Movies'
$w121Shuffle = Wait-Ui -Id 'ShuffleButton' -Seconds 6 -OffscreenToo
if ($w121Shuffle) { [void](Invoke-Element $w121Shuffle) }
$w121Plays = [bool](W121-Plays $w121Mark)
Start-Sleep -Seconds 10
$w121Asked = @(Get-Requests $w121Mark | Where-Object { $_.path -match '^/Shows/[^/]+/Episodes' -and $_.ms -ge 7000 }).Count
$w121Count = @(Get-Requests $w121Mark | Where-Object { $_.route -eq 'report-playing' }).Count
Check "what's new ($w121Tag): a season's Shuffle that answers late leaves the film started meanwhile playing" ([bool]$w121Item -and $w121Plays -and $w121Asked -ge 1 -and $w121Count -eq 1) "menu item $([bool]$w121Item), film played $w121Plays, late answers $w121Asked, plays started $w121Count"
W121-Rules @()
W121-LeavePlayer
