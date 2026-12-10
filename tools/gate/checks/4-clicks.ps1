# The basics gate (Nixie 1.12.2, "fewer clicks", F1 and F2): what a press of a Continue watching entry and a gamepad's B and Y do, in the
# job's theme, against the fake server (the Jellyfin profile, or its silo-native profile with NIXIE_FAKE_PROFILE=silo-native; never a
# real server nor the local Silo QA server). GATE_CLICKS names the job's case:
#   resume  (F1) a Continue watching entry (the shared card in Classic and Drive-in, Cinematic's still, Editorial's Up next line) plays on
#           a press, from the saved spot the server holds (set by the fake: /__harness/position), by a click's way (UI Automation's
#           Invoke: a card's click goes to the same Open as its Invoke, FluentFin.Tests' CardPressTests; a line is a button), Enter
#           (the keyboard put on it right after Home showed) and a gamepad's A; Narrator hears what the press does (its help text); its
#           menu's first entry is "Details", which opens the film's page and plays nothing; Up next's entry (the next episode) still
#           opens its page and plays nothing. On Silo: a title Silo can't play says so in words with Go back (Home), and the run ends
#           with the zero-Jellyfin check (silo111-common.ps1).
#   pad     (F2) a gamepad's B and Y, on Movies: B closes a card's menu and the Account menu first, the page staying; Y puts the keyboard
#           in the search box, B takes it back to the card it came from; typed into, the box's suggestions close on the first B and
#           the keyboard goes back on the second; a search run, B goes back to Movies; B on a film's page goes back (right after it
#           opened, the keyboard where the page put it); a held B goes back once; in the player B steps back one thing or, with the
#           bars up and the keyboard on the player, leaves as its Back button (1.12.5: PlayerEscape.ForPad);
#           Editorial: B closes a poster's details in place first.
#   double  (the Cinematic bug hunt's F6) a quick double press (Enter or A, 60 or 200 ms apart) on Movies' card of the film opens its page,
#           which stays, the keyboard on its Play, nothing played, one Back back to the card (not Editorial: its poster opens details in
#           place); on the film's Continue watching entry it plays the film once, the player staying.
#   reach   (the Cinematic bug hunt's F8; its row runs every theme since 1.13's qol stream) from Movies' grid at 1920 x 1080, the D-pad alone reaches a section, Sort,
#           Filter and View: Up, then Right along what it reached (a dozen Made by Nixie sections first; where a strip goes round to its
#           first, Left to its last and Up) and along the toolbar; Up from the grid's right-hand cards; after that walk, Up from the A to Z
#           reaches the section shown (All). The details count the presses (in any theme).
#   kept    (1.12.3, the restart sweep) Movies' sort (Sort and its menu by a click's way, Enter on the direction button) and view (the View
#           menu), and the server's collections' See all direction (Space), are the same after a restart (FAKESERVER_COLLECTIONS=1,
#           FAKESERVER_COLLIDE=1).
# The playing title is left by the Back key (one stop). Each entry's saved spot is set again before each press, and a newer one (the
# showcase documentary) leads Continue watching, so the film is a row's entry in every theme (Drive-in's screen and Editorial's hero
# show the newest, which their rows leave out).
#   GATE_CLICKS=resume|pad|double|reach|kept; run-offscreen.ps1 ... -Script wait:1 -NoA11y -Then tools\gate\checks\4-clicks.ps1
#   (Silo: NIXIE_FAKE_PROFILE=silo-native GATE_SILO_MODE=password -Before tools\gate\checks\2-silo111-add.ps1)
# Dot-sourced by drive.ps1: every name here starts with kc / Kc. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')
if (-not (Get-Command CK-Key -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\chord-keys.ps1') }
if (-not (Get-Command SrRows -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\search-common.ps1') }
$kcSilo = $env:NIXIE_FAKE_PROFILE -eq 'silo-native'
if ($kcSilo) { . (Join-Path $PSScriptRoot 'silo111-common.ps1') }
$kcCase = if ($env:GATE_CLICKS) { $env:GATE_CLICKS } else { 'resume' }
$kcId = if ($env:GATE_ID) { $env:GATE_ID } else { "clicks-$kcCase" }
$kcTheme = G2-Theme
$kcStart = Get-Epoch
$kcVk = @{ Enter = 0x0D; Apps = 0x5D; BackKey = 0xA6; R = 0x52; A = 0xC3; B = 0xC4; Y = 0xC6 }

function Kc-Check([string]$Case, [string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $kcId, $Case, $What) $Ok $Detail }
function Kc-Same([string]$A, [string]$B) { ($A -replace '-', '').ToLowerInvariant() -eq ($B -replace '-', '').ToLowerInvariant() }
function Kc-Focused { $f = Focused-Element; if ($f) { "$($f.type) '$($f.name)'" } else { 'nothing' } }
# the keyboard on the element: it, or (a card in a list) the list item of the same name that holds it
function Kc-HasFocus($Element) {
    if (G2-HasFocus $Element) { return $true }
    $f = Focused-Element
    try { [bool]($f -and $Element -and $f.name -and $f.name -eq $Element.Current.Name) } catch { $false }
}

# the fake's playback reports since a time (Playing, Progress, Stopped on Jellyfin; NativeStart, NativeProgress, NativeStop on Silo)
function Kc-Reports([double]$Since, [string[]]$Kinds) {
    @((Invoke-Server '/__harness/summary').reports | Where-Object { $_.t -ge $Since -and $_.kind -in $Kinds })
}
$kcStartKinds = if ($kcSilo) { @('NativeStart', 'NativeProgress') } else { @('Playing', 'Progress') }
$kcStopKinds = if ($kcSilo) { @('NativeStop') } else { @('Stopped') }

# a title's saved spot, as another device left it a moment ago (its last-played date now, so it leads Continue watching)
function Kc-Spot([string]$Id, [double]$Seconds) { Invoke-Server '/__harness/position' 'POST' @{ id = $Id; seconds = $Seconds } }

# --- Home's entries -------------------------------------------------------------------------------------------------------------------
$kcRows = @('Continue watching', 'Up next')
function Kc-RowEntry([string]$Title) {
    # the title's entry in a Continue watching row (Classic's and Drive-in's), Cinematic's Up next shelf or Editorial's Up next list: a list
    # item or a button named "<title>, ..."; in view or not. Never a "New in" row's card of the same film, nor a hero's buttons
    $kcCond = New-Object System.Windows.Automation.OrCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    foreach ($kcRow in $kcRows) {
        foreach ($kcList in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::List))) |
                Where-Object { try { $_.Cached.Name -eq $kcRow } catch { $false } })) {
            $kcHit = @($kcList.FindAll([System.Windows.Automation.TreeScope]::Descendants, $kcCond) | Where-Object { try { $_.Current.Name.StartsWith("$Title, ") } catch { $false } }) | Select-Object -First 1
            if ($kcHit) { return $kcHit }
        }
    }
    $null
}
function Kc-IsEpisodeOf([string]$Name, [string]$Show) { $Name -match ('^' + [regex]::Escape($Show) + '(, season \d+ episode \d+| S\d+ E\d+)') }
function Kc-ShowEntry([string]$Show) {
    # the show's next episode on Home, any theme's: a row's card or still, Drive-in's sign entry, Editorial's line; in view or not
    $kcOne = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    $kcTwo = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.OrCondition($kcOne, $kcTwo))) |
        Where-Object { try { Kc-IsEpisodeOf ([string]$_.Cached.Name) $Show } catch { $false } }) | Select-Object -First 1
}
function Kc-Find([scriptblock]$Entry) {
    # an entry, the page scrolled down a step at a time until it is there (rows below a hero are made as they come into view); then a
    # long shelf walked along by the keyboard (Right) from its first entry, as a user goes
    foreach ($kcStep in 0, 25, 50, 75, 100) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $kcStep)
        $kcAt = Wait-Until $Entry -Seconds $(if ($kcStep -eq 0) { 20 } else { 3 }) -PollMs 300
        if ($kcAt) { return $kcAt }
    }
    foreach ($kcRow in @('Up next', 'Continue watching')) {
        $kcList = Find-Ui -Name $kcRow -Type 'List' -OffscreenToo
        if (-not $kcList) { continue }
        $kcCond = New-Object System.Windows.Automation.OrCondition(
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)),
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        $kcFirst = $kcList.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $kcCond)
        if (-not $kcFirst) { continue }
        [void][OffscreenUi]::SetFocus($kcFirst)
        Start-Sleep -Milliseconds 300
        for ($kcI = 0; $kcI -lt 60; $kcI++) {
            if ($kcAt = & $Entry) { return $kcAt }
            Key 0x27
            Start-Sleep -Milliseconds 150
        }
    }
    $null
}
function Kc-OnHome { [bool](Find-Ui -Name 'Continue watching' -Type 'Text' -OffscreenToo) -or [bool](Find-Ui -Name 'Up next' -Type 'Text' -OffscreenToo -Contains) -or [bool](Find-Ui -Name 'Up next' -Type 'List' -OffscreenToo) }
function Kc-Home {
    if (-not (Kc-OnHome)) { Open-Nav 'Home' }
    $script:page = 'home'
    [void](Wait-Until { Kc-OnHome } -Seconds 20 -PollMs 300)
}

# --- the resume case's parts ------------------------------------------------------------------------------------------------------------
$kcFilm = $fixture.movie
$kcLead = $fixture.documentary
$kcSaved = 0.0
function Kc-Arrange {
    # the film's saved spot, then a newer one (the documentary) to lead Continue watching; Home asked again (R): the film's entry
    $script:kcSaved = [math]::Round(0.4 * [double]$kcRuntime, 1)
    [void](Kc-Spot $kcFilm.id $script:kcSaved)
    Start-Sleep -Milliseconds 50
    [void](Kc-Spot $kcLead.id ([math]::Round(0.25 * [double]$kcRuntime, 1)))
    Kc-Home
    Key $kcVk.R
    Start-Sleep -Milliseconds 1500
    Kc-Find { Kc-RowEntry $kcFilm.name }
}
function Kc-Leave([string]$Case, [double]$Since) {
    # the Back key leaves the player: Home again, one stop
    $kcAt = Get-Epoch
    Key $kcVk.BackKey
    $kcHome = Wait-Until { Kc-OnHome } -Seconds 20 -PollMs 300
    [void](Wait-Until { @(Kc-Reports $kcAt $kcStopKinds).Count } -Seconds 15 -PollMs 500)
    Start-Sleep -Milliseconds 800
    $kcStops = @(Kc-Reports $Since $kcStopKinds | Where-Object { Kc-Same $_.item $kcFilm.id })
    Kc-Check $Case 'the Back key leaves the player: Home again, one stop' ([bool]$kcHome -and $kcStops.Count -eq 1) "Home $([bool]$kcHome); $($kcStops.Count) stop(s)"
    $script:page = 'home'
}
function Kc-Press([string]$Case, [scriptblock]$How) {
    # one press of the film's Continue watching entry: it plays at once (no page between), from the saved spot
    $kcEntry = Kc-Arrange
    Kc-Check $Case "the film's Continue watching entry is on Home" ([bool]$kcEntry) "$($kcFilm.name)"
    if (-not $kcEntry) { Shot "clicks-$Case-noentry"; return }
    $kcName = $kcEntry.Current.Name
    $kcAt = Get-Epoch
    $kcDid = & $How $kcEntry
    $kcGot = Wait-Until { $r = @(Kc-Reports $kcAt $kcStartKinds | Where-Object { Kc-Same $_.item $kcFilm.id }); if ($r) { , $r } } -Seconds 40 -PollMs 500
    $kcPage = [bool](Find-Ui -Name 'Full details' -Type 'Button' -Contains) -or [bool](Find-Ui -Name "Mark $($kcFilm.name) as watched" -Type 'Button')
    if ($kcGot) { Start-Sleep -Seconds 3; $kcGot = @(Kc-Reports $kcAt $kcStartKinds | Where-Object { Kc-Same $_.item $kcFilm.id }) }
    $kcPos = @($kcGot | ForEach-Object { [double]$_.position / 1e7 })
    $kcNear = @($kcPos | Where-Object { $_ -ge $script:kcSaved - 5 -and $_ -le $script:kcSaved + 30 })
    Kc-Check $Case "$Case on the entry plays the film at once, from the saved spot (no page between)" ($kcPos.Count -ge 1 -and $kcNear.Count -ge 1 -and -not $kcPage) `
        ("'{0}' ({1}): {2}; saved at {3:N0} s{4}" -f $kcName, $kcDid, $(if ($kcPos.Count) { 'reported at ' + (($kcPos | ForEach-Object { '{0:N0} s' -f $_ }) -join ', ') } else { 'nothing played in 40 s' }), $script:kcSaved, $(if ($kcPage) { '; a page opened' } else { '' }))
    Shot "clicks-$Case-playing"
    if ($kcPos.Count) { Kc-Leave $Case $kcAt } else { Kc-Home }
}

# --- the pad case's parts ---------------------------------------------------------------------------------------------------------------
function Kc-Library {
    Open-Library $fixture.movie.library
    $script:page = "library:$($fixture.movie.library)"
    Wait-Until { Find-MediaCard $fixture.movie.name } -Seconds 30 -PollMs 200
}
function Kc-FilmPage {
    # the film's page from Movies' card (Editorial: its details in place, then Full details); Movies first when a failed step left
    # the run elsewhere, so the next steps still run
    if (-not (Kc-OnLibrary)) { [void](Kc-Library) }
    # (Editorial: Back to Movies can bring a poster's details in place back open, and a press on the poster would close them)
    $kcFull = Find-Ui -Name 'Full details' -Type 'Button' -Contains
    if ($kcFull) { Say "Full details ($(Invoke-Element $kcFull))" } else { Open-Card $fixture.movie.name }
    $kcOpen = Wait-ItemPage $fixture.movie.name
    $script:page = 'movie'
    $kcOpen
}
# the film's own page: its title (a text of the film's name, or the logo named after it, as Wait-ItemPage reads it), and not Editorial's
# details in place (which have Full details). Not a watched toggle: a card has one of its own ("Mark <film> as watched")
function Kc-OnFilmPage {
    ([bool](Find-Ui -Name $fixture.movie.name -Type 'Text') -or [bool](Find-Ui -Name $fixture.movie.name -Id 'LogoImage')) -and
        -not (Find-Ui -Name 'Full details' -Type 'Button' -Contains)
}
# Movies: its toolbar's Sort (Home shows the film's card too), the film's card, and not the film's page
function Kc-OnLibrary { [bool](Find-Ui -Id 'SortButton') -and [bool](Find-MediaCard $fixture.movie.name) -and -not (Kc-OnFilmPage) }
function Kc-HeldB {
    # a held B as a gamepad sends it: a press, its auto-repeats (lParam bit 30), then up
    $kcT = CK-Target
    [void][ChordKeys]::Key($kcT, $kcVk.B, $false, $false, $false, $false, $true)
    for ($kcI = 0; $kcI -lt 5; $kcI++) { Start-Sleep -Milliseconds 70; [void][ChordKeys]::Key($kcT, $kcVk.B, $false, $false, $false, $true, $true) }
    [ChordKeys]::Up($kcT, $kcVk.B)
}
function Kc-Type([string]$Text) {
    # characters as WM_CHAR to the window WinUI reads keys from (search-common.ps1's way), into the box that has the keyboard
    $kcKw = [OffscreenUi]::KeyWindow($script:hwnd, $script:ui.Id)
    foreach ($kcCh in $Text.ToCharArray()) { [void][SgSearch.W]::PostMessage($kcKw, 0x0102, [IntPtr][int]$kcCh, [IntPtr]1); Start-Sleep -Milliseconds 80 }
}
function Kc-InSearch { $f = Focused-Element; [bool]($f -and $f.type -eq 'Edit' -and $f.name -like 'Search*') }
# the player is still there: its Play/Pause (its bar faded after a few seconds: a pointer move over the video shows it, through the dev
# build's pointer hook) or mpv's own video window
function Kc-InPlayer {
    if ((Find-Ui -Id 'PlayPauseButton') -or (Get-VideoWindow)) { return $true }
    $kcR = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$kcR)
    [void][G2Pointer]::Send($script:hwnd, 4, [int](($kcR.L + $kcR.R) / 2), [int](($kcR.T + $kcR.B) / 2))
    [bool](Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 3 -PollMs 150)
}
# the player now, without waking its bar (its Play/Pause or mpv's video window)
function Kc-InPlayerNow { [bool]((Find-Ui -Id 'PlayPauseButton' -OffscreenToo) -or (Get-VideoWindow)) }
# what has the keyboard: its automation id, name and type
function Kc-FocusInfo {
    $kcCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::HasKeyboardFocusProperty, $true)
    foreach ($kcE in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $kcCond))) {
        try { $kcC = $kcE.Cached; if ($kcC.HasKeyboardFocus -and $kcC.ControlType -ne [System.Windows.Automation.ControlType]::Window) { return [pscustomobject]@{ id = $kcC.AutomationId; name = $kcC.Name; type = $kcC.ControlType.ProgrammaticName -replace '^ControlType\.', '' } } } catch { }
    }
    [pscustomobject]@{ id = ''; name = ''; type = 'nothing' }
}
# two presses of a key, the second $Gap ms after the first went down (a quick double press, as a hurried thumb gives it)
# a double press; returns the real gap between the two key-downs in ms (a loaded machine can make the harness late: a gap far past the
# one asked for is no double press, and the case is tried once more)
function Kc-Twice([int]$Vk, [int]$Gap) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Key $Vk
    Start-Sleep -Milliseconds ([Math]::Max(0, $Gap - 35))
    $real = [int]$sw.ElapsedMilliseconds
    Key $Vk
    $real
}
function Kc-Late([int]$Real, [int]$Gap) { $Real -gt $Gap + 150 }
# --- the kept and keptbig cases' parts --------------------------------------------------------------------------------------------------
function Kc-Name([string]$Id) { $e = Find-Ui -Id $Id -Type 'Button' -OffscreenToo; if ($e) { try { $e.Current.Name } catch { '' } } else { '' } }
function Kc-Words { $t = Find-Ui -Id 'SortText' -OffscreenToo; if ($t) { try { $t.Current.Name } catch { '' } } else { '' } }
function Kc-Pick([string]$ButtonId, [string]$Item) {
    # the button by a click's way (UI Automation's Invoke, as a click: no dev hook, so the release package runs it too), then the
    # menu's item (its Invoke: a menu item's click)
    [void](Invoke-Element (Find-Ui -Id $ButtonId -Type 'Button'))
    $kcI = Wait-Until { @(G2-MenuItems | Where-Object { try { $_.Current.Name -eq $Item } catch { $false } })[0] } -Seconds 5 -PollMs 150
    if ($kcI) { [void](Invoke-Element $kcI) } else { G2-CloseFlyouts }
    Start-Sleep -Milliseconds 900
    [bool]$kcI
}
# what has the keyboard, with its bounds ({type, name, rect: [x, y, w, h]}), or $null
function Kc-FocusRect { $f = [OffscreenUi]::Focused($script:hwnd, $script:ui.Id); if ($f) { $f | ConvertFrom-Json } else { $null } }
# whether a rect ([x, y, w, h], screen pixels) is inside the window, below its top bar: a card the user can see
function Kc-InView($Rect) {
    if (-not $Rect) { return $false }
    $kcW = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$kcW)
    $kcMid = $Rect[1] + $Rect[3] / 2
    ($Rect[3] -gt 0) -and ($kcMid -gt $kcW.T + 60) -and ($kcMid -lt $kcW.B) -and ($Rect[0] -ge $kcW.L - 2) -and ($Rect[0] + $Rect[2] -le $kcW.R + 2)
}
# the library grid's cards in view, top row first, left to right: their names (a card's list item; the window's top bar left out)
function Kc-CardsInView {
    $kcW = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$kcW)
    $kcCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @(@([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $kcCond)) | ForEach-Object {
            try {
                $kcC = $_.Cached; $kcR = $kcC.BoundingRectangle
                if (-not $kcC.IsOffscreen -and $kcC.Name -and -not $kcR.IsEmpty -and $kcR.Height -gt 40 -and ($kcR.Y + $kcR.Height / 2) -gt $kcW.T + 60 -and ($kcR.Y + $kcR.Height / 2) -lt $kcW.B) {
                    [pscustomobject]@{ name = $kcC.Name; top = [int]$kcR.Y; left = [int]$kcR.X }
                }
            } catch { }
        } | Sort-Object { [int]($_.top / 20) }, left | ForEach-Object { $_.name })
}
# the library's count line while pages come ("Loading... 1,200 of 152,800 movies"), or the A to Z's readout where a theme has no count line
# 1.12.3 keptbig: the library pages after the first (startindex above 0) the fake answered in the sort since $Since (epoch seconds): the pages
# still coming, in any theme (Classic's count line says it; Cinematic's page has none)
function Kc-PagesSince([double]$Since, [string]$SortBy) {
    $kcLog = Join-Path $Out 'server\requests.jsonl'
    if (-not (Test-Path -LiteralPath $kcLog)) { return 0 }
    @(Get-Content -LiteralPath $kcLog -Encoding utf8 | ForEach-Object { try { $_ | ConvertFrom-Json } catch { } } | Where-Object {
        $_.t -ge $Since -and $_.path -eq '/Items' -and $_.query.parentid -and [int]("0" + ($_.query.startindex | Select-Object -First 1)) -gt 0 -and
        (($_.query.sortby | Select-Object -First 1) -split ',')[0] -eq $SortBy }).Count
}

function Kc-CountLine {
    $kcT = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) |
        ForEach-Object { try { $_.Current.Name } catch { '' } } | Where-Object { $_ -match '\d[\d,]* (films|movies|titles)\b' -or $_ -match '^Loading' }) | Select-Object -First 1
    "$kcT"
}

switch ($kcCase) {
    'resume' {
        $kcRuntime = (Kc-Spot $kcFilm.id 0).runtime_seconds
        Kc-Check 'setup' 'the fake names the film, a documentary to lead Continue watching, and a show with a next episode' ([bool]$kcFilm -and [bool]$kcLead -and $kcRuntime -gt 60) `
            "film '$($kcFilm.name)', lead '$($kcLead.name)', $kcRuntime s each"
        # a click's way: Invoke (a card's and a still's click is their Invoke's Open; a line is a button: the pointer hook clicks it so)
        Kc-Press 'a click' { param($e) $how = Invoke-Element $e; Start-Sleep -Milliseconds 10; $how }
        # the keyboard first, right after Home showed: put on the entry, then Enter
        Kc-Press 'Enter' { param($e) [void][OffscreenUi]::SetFocus($e); Start-Sleep -Milliseconds 400; $on = Kc-Focused; Key $kcVk.Enter; "the keyboard on $on" }
        Kc-Press 'A' { param($e) [void][OffscreenUi]::SetFocus($e); Start-Sleep -Milliseconds 400; $on = Kc-Focused; Key $kcVk.A; "the keyboard on $on" }

        # what Narrator hears, and the menu: Details first, which opens the page and plays nothing
        $kcEntry = Kc-Arrange
        if ($kcEntry) {
            $kcHelp = [string]$kcEntry.Current.HelpText
            Kc-Check 'Narrator' 'the entry says what its press does (its help text: Resume or Play the film)' ($kcHelp -match ('^(Resume|Play) ' + [regex]::Escape($kcFilm.name))) "'$($kcEntry.Current.Name)': help text '$kcHelp'"
            [void][OffscreenUi]::SetFocus($kcEntry)
            Start-Sleep -Milliseconds 400
            $kcMark = G2-PageMark $kcEntry
            Key $kcVk.Apps
            $kcNames = @(Wait-Until { $n = @(G2-MenuNames); if ($n.Count) { , $n } } -Seconds 6 -PollMs 200)
            Kc-Check 'the menu' 'the entry''s menu has "Details" first, and no Play (the press plays)' ($kcNames.Count -ge 2 -and $kcNames[0] -eq 'Details' -and $kcNames -notcontains 'Play') ($kcNames -join ' | ')
            Shot 'clicks-menu'
            $kcDetails = G2-PopupItem 'Details'
            if (-not $kcDetails) { $kcDetails = @(G2-MenuItems | Where-Object { $_.Cached.Name -eq 'Details' })[0] }
            $kcAt = Get-Epoch
            if ($kcDetails) {
                [void](Invoke-Element $kcDetails)
                $kcPage = Wait-ItemPage $kcFilm.name
                Start-Sleep -Seconds 2
                $kcPlayed = @(Kc-Reports $kcAt $kcStartKinds)
                Kc-Check 'the menu' 'Details opens the film''s page and plays nothing' ([bool]$kcPage -and $kcPlayed.Count -eq 0 -and (Kc-OnFilmPage)) "page $([bool]$kcPage); $($kcPlayed.Count) start(s)"
                Key $kcVk.BackKey
                [void](Wait-Until { Kc-OnHome } -Seconds 15 -PollMs 300)
            }
            else { G2-Key 0x1B; Kc-Check 'the menu' 'Details opens the film''s page' $false 'no Details in the menu' }
        }
        else { Kc-Check 'the menu' "the film's Continue watching entry is on Home" $false '' }

        # Up next (the next episode) still opens its page: nothing plays
        Kc-Home
        $kcShow = $fixture.series.name
        $kcNext = Kc-Find { Kc-ShowEntry $kcShow }
        if ($kcNext) {
            [void][OffscreenUi]::SetFocus($kcNext)
            Start-Sleep -Milliseconds 400
            $kcNextName = $kcNext.Current.Name
            $kcAt = Get-Epoch
            Key $kcVk.Enter
            $kcLeft = Wait-Until { if (-not (Kc-ShowEntry $kcShow) -or (Find-Ui -Name 'Full details' -Type 'Button' -Contains)) { $true } } -Seconds 10 -PollMs 300
            Start-Sleep -Seconds 3
            $kcPlayed = @(Kc-Reports $kcAt $kcStartKinds)
            $kcEp = Find-Ui -Name 'as watched' -Type 'Button' -Contains
            Kc-Check 'Up next' 'Enter on the next episode opens its page and plays nothing (unchanged)' ([bool]$kcLeft -and $kcPlayed.Count -eq 0 -and -not (Find-Ui -Id 'PlayPauseButton')) `
                ("'{0}': {1}; {2} start(s); {3}" -f $kcNextName, $(if ($kcLeft) { 'Home left' } else { 'still Home' }), $kcPlayed.Count, $(if ($kcEp) { $kcEp.Current.Name } else { 'no Mark button' }))
            Shot 'clicks-upnext'
            Key $kcVk.BackKey
            [void](Wait-Until { Kc-OnHome } -Seconds 15 -PollMs 300)
        }
        else { Kc-Check 'Up next' "the show's next episode is on Home" $false $kcShow }

        if ($kcSilo) {
            # a title Silo can't play: the press says so in words, never "Jellyfin", with Go back (Home)
            [void](S111-Modes @{ native_delivery = 'terminal' })
            $kcEntry = Kc-Arrange
            if ($kcEntry) {
                [void](Invoke-Element $kcEntry)
                $kcBack = Wait-Until { [OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back') } -Seconds 30 -PollMs 300
                $kcTexts = @(S111-Texts)
                $kcWhy = @($kcTexts | Where-Object { $_ -match "can.t (be )?play|isn.t playable" })
                Kc-Check "can't play" 'a press on a title Silo can''t play says why in words, offers Go back, never says Jellyfin' ([bool]$kcBack -and $kcWhy.Count -ge 1 -and -not @($kcTexts | Where-Object { $_ -match 'Jellyfin' }).Count) "words: $($kcWhy | Select-Object -First 1)"
                Shot 'clicks-cantplay'
                if ($kcBack) { [void](Invoke-Element $kcBack); Kc-Check "can't play" 'Go back returns to Home' ([bool](Wait-Until { Kc-OnHome } -Seconds 15 -PollMs 300)) '' }
            }
            else { Kc-Check "can't play" "the film's Continue watching entry is on Home" $false '' }
            [void](S111-Modes @{ native_delivery = 'original_http' })
        }
        [void](Kc-Spot $kcFilm.id 0)
        [void](Kc-Spot $kcLead.id 0)
    }
    'pad' {
        # B closes the innermost thing first: a card's menu (its own window: the key goes there, as a gamepad's does), then the page stays
        $kcCard = Kc-Library
        Kc-Check 'setup' 'Movies shows the film' ([bool]$kcCard) $fixture.movie.name
        if (-not $kcCard) { break }
        Start-Sleep -Milliseconds 800
        [void][OffscreenUi]::SetFocus($kcCard)
        Start-Sleep -Milliseconds 400
        $kcMark = G2-PageMark $kcCard
        Key $kcVk.Apps
        $kcOpen = Wait-Until { G2-MenuOpen } -Seconds 6 -PollMs 200
        G2-Key $kcVk.B
        $kcShut = Wait-Until { if (-not (G2-MenuOpen)) { $true } } -Seconds 5 -PollMs 200
        Start-Sleep -Milliseconds 600
        $kcSame = G2-SamePage $kcMark $kcCard
        Kc-Check 'a menu' 'B on a card''s open menu closes it; the page stays, the keyboard back on the card' ([bool]$kcOpen -and [bool]$kcShut -and $kcSame.Ok -and (Kc-OnLibrary) -and (Kc-HasFocus $kcCard)) `
            ("menu opened {0}, closed {1}; {2}; the keyboard on {3}" -f [bool]$kcOpen, [bool]$kcShut, $kcSame.Detail, (Kc-Focused))
        if (G2-MenuOpen) { G2-Key 0x1B; Start-Sleep -Milliseconds 400 }

        # the Account menu (a flyout of the top bar)
        # (drawn in the main window, no popup window of its own: its server's name, AccountServerName, says it is open)
        $kcAcct = G2-OpenAccount
        if ($kcAcct) {
            $kcOpen = Wait-Until { Find-Ui -Id 'AccountServerName' } -Seconds 5 -PollMs 200
            G2-Key $kcVk.B
            $kcShut = Wait-Until { if (-not (Find-Ui -Id 'AccountServerName') -and -not (G2-MenuOpen)) { $true } } -Seconds 5 -PollMs 200
            Start-Sleep -Milliseconds 600
            Kc-Check 'the Account menu' 'B on the open Account menu closes it; Movies stays' ([bool]$kcOpen -and [bool]$kcShut -and (Kc-OnLibrary)) "opened $([bool]$kcOpen), closed $([bool]$kcShut); the keyboard on $(Kc-Focused)"
            if (-not $kcShut) { G2-CloseFlyouts }
        }
        else { Kc-Check 'the Account menu' 'the top bar has the Account button' $false '' }

        # Y: the search box; B: back to the card it came from
        $kcCard = Find-MediaCard $fixture.movie.name
        [void][OffscreenUi]::SetFocus($kcCard)
        Start-Sleep -Milliseconds 400
        $kcFrom = Kc-Focused
        Key $kcVk.Y
        $kcIn = Wait-Until { Kc-InSearch } -Seconds 4 -PollMs 150
        Kc-Check 'Y' 'Y puts the keyboard in the search box' ([bool]$kcIn) "from $kcFrom to $(Kc-Focused)"
        Key $kcVk.B
        $kcBack = Wait-Until { Kc-HasFocus $kcCard } -Seconds 4 -PollMs 150
        Kc-Check 'Y, then B' 'B from the search box takes the keyboard back to the card it came from; Movies stays' ([bool]$kcBack -and (Kc-OnLibrary)) "the keyboard on $(Kc-Focused)"

        # typed into: the list of suggestions closes on the first B, the keyboard back on the card on the second
        Key $kcVk.Y
        [void](Wait-Until { Kc-InSearch } -Seconds 4 -PollMs 150)
        Kc-Type 'sunny'
        $kcListed = Wait-Until { if ((SrRows).Count -gt 0) { $true } } -Seconds 10 -PollMs 150
        Shot 'clicks-suggestions'
        Key $kcVk.B
        $kcClosed = Wait-Until { if ((SrRows).Count -eq 0) { $true } } -Seconds 4 -PollMs 150
        Start-Sleep -Milliseconds 400
        Kc-Check 'suggestions' 'B with the suggestions listed closes them, the keyboard staying in the box' ([bool]$kcListed -and [bool]$kcClosed -and (Kc-InSearch) -and (Kc-OnLibrary)) `
            ("listed {0}; closed {1}; the keyboard on {2}" -f [bool]$kcListed, [bool]$kcClosed, (Kc-Focused))
        Key $kcVk.B
        $kcBack = Wait-Until { Kc-HasFocus $kcCard } -Seconds 4 -PollMs 150
        Kc-Check 'suggestions' 'a second B takes the keyboard back to the card' ([bool]$kcBack -and (Kc-OnLibrary)) "the keyboard on $(Kc-Focused)"

        # a search run: B goes back to Movies
        Key $kcVk.Y
        [void](Wait-Until { Kc-InSearch } -Seconds 4 -PollMs 150)
        $kcBox = SrBox
        if ($kcBox -and (SrText)) { try { Set-ElementValue $kcBox '' } catch { } }
        Kc-Type 'sunny'
        Start-Sleep -Milliseconds 400
        Key $kcVk.Enter
        $kcResults = Wait-Until { if ((Find-Ui -Name 'Results for' -Type 'Text' -Contains) -and -not (Find-Ui -Name 'Searching' -Type 'Text' -Contains)) { $true } } -Seconds 20 -PollMs 200
        Start-Sleep -Milliseconds 800
        $kcOn = Kc-Focused
        Key $kcVk.B
        $kcBackAt = Wait-Until { if (-not (Find-Ui -Name 'Results for' -Type 'Text' -Contains) -and (Kc-OnLibrary)) { $true } } -Seconds 10 -PollMs 200
        Kc-Check 'a search' 'a search run, B goes back to Movies' ([bool]$kcResults -and [bool]$kcBackAt) ("results {0}; B with the keyboard on {1}: {2}" -f [bool]$kcResults, $kcOn, $(if ($kcBackAt) { 'Movies' } else { 'not Movies' }))

        # B on the film's page, right after it opened (the keyboard where the page put it)
        $kcPage = Kc-FilmPage
        $kcOn = Kc-Focused
        Key $kcVk.B
        $kcBackAt = Wait-Until { if (Kc-OnLibrary) { $true } } -Seconds 10 -PollMs 200
        Kc-Check 'a page' 'B on the film''s page, right after it opened, goes back to Movies' ([bool]$kcPage -and [bool]$kcBackAt) ("page {0}; B with the keyboard on {1}" -f [bool]$kcPage, $kcOn)
        Shot 'clicks-pad-back'

        # Editorial: a poster's details in place close first
        if ($kcTheme -eq 'Editorial') {
            if (-not (Kc-OnLibrary)) { [void](Kc-Library) }
            # (Back to Movies may have brought them back open already: a press on the poster would close them)
            $kcFull = Find-Ui -Name 'Full details' -Type 'Button' -Contains
            if (-not $kcFull) {
                [void](Invoke-Element (Find-MediaCard $fixture.movie.name))
                $kcFull = Wait-Until { Find-Ui -Name 'Full details' -Type 'Button' -Contains } -Seconds 5 -PollMs 150
            }
            Key $kcVk.B
            $kcGone = Wait-Until { if (-not (Find-Ui -Name 'Full details' -Type 'Button' -Contains)) { $true } } -Seconds 5 -PollMs 150
            Start-Sleep -Milliseconds 600
            Kc-Check 'Editorial details' 'B closes a poster''s details in place first; Movies stays' ([bool]$kcFull -and [bool]$kcGone -and (Kc-OnLibrary)) "details shown $([bool]$kcFull), closed $([bool]$kcGone)"
        }

        # a held B goes back once (the film's page to Movies, never on to Home)
        $kcPage = Kc-FilmPage
        Start-Sleep -Milliseconds 800
        Kc-HeldB
        Start-Sleep -Seconds 2
        $kcLib = Kc-OnLibrary
        Kc-Check 'a held B' 'a held B goes back once: Movies, not Home' ([bool]$kcPage -and $kcLib -and -not (Kc-OnHome)) ("page {0}; then {1}" -f [bool]$kcPage, $(if ($kcLib) { 'Movies' } elseif (Kc-OnHome) { 'Home (more than one Back)' } else { 'elsewhere' }))

        # the player: B steps back one thing at a time, then leaves as the player's Back button (1.12.5: the window stream's rule,
        # PlayerEscape.ForPad, which replaced 1.12.2's "B is the player's Esc, never Back"; window-gamepad checks each step)
        $kcPage = Kc-FilmPage
        $kcPlay = Wait-Ui -Name 'Play' -Type 'Button' -Contains -Seconds 10
        if ($kcPlay) {
            $kcAt = Get-Epoch
            [void](Invoke-Element $kcPlay)
            $kcGot = Wait-Until { @(Kc-Reports $kcAt $kcStartKinds).Count } -Seconds 40 -PollMs 500
            [void](Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 20 -PollMs 200)
            $kcBAt = Get-Epoch
            Key $kcVk.B
            # the player still there (the bar's title names the film too, so no page test): in a window the player's Esc shows its
            # controls, so its Play/Pause is there just after B, also on a release package (no pointer hook to wake the bar)
            Start-Sleep -Milliseconds 600
            $kcStill = [bool](Wait-Until { Find-Ui -Id 'PlayPauseButton' } -Seconds 1.5 -PollMs 100)
            Start-Sleep -Milliseconds 2400
            $kcStops = @(Kc-Reports $kcBAt $kcStopKinds)
            if (-not $kcStill) { $kcStill = Kc-InPlayer }
            # 1.12.5 (the release gate: Cinematic left the player here, Play having put the keyboard on the player, not the bars):
            # with the keyboard on the bars B takes it off them (the player stays and plays on, no stop); with the bars up and the
            # keyboard on the player B leaves to the film's page, one Stopped. Where Play leaves the keyboard is a theme's own, so
            # either is right; a stop while staying, a second stop, or leaving to anywhere but the film's page is not
            $kcOnFilm = $false
            if (-not $kcStill) {
                $kcOnFilm = [bool](Wait-Until { Kc-OnFilmPage } -Seconds 10 -PollMs 300)
                [void](Wait-Until { @(Kc-Reports $kcBAt $kcStopKinds).Count } -Seconds 15 -PollMs 500)
                Start-Sleep -Milliseconds 1500
                $kcStops = @(Kc-Reports $kcBAt $kcStopKinds)
            }
            $kcB = if ($kcStill) { $kcStops.Count -eq 0 } else { $kcOnFilm -and $kcStops.Count -eq 1 }
            Kc-Check 'the player' 'B in the player steps back or leaves as its Back button (PlayerEscape.ForPad): still in it, playing, no stop; or on the film''s page with one Stopped' ([bool]$kcGot -and $kcB) "started $([bool]$kcGot); still the player $kcStill; on the film's page $kcOnFilm; $($kcStops.Count) stop(s)"
            Shot 'clicks-pad-player'
            if ($kcStill) {
                Key $kcVk.BackKey
                [void](Wait-Until { Kc-OnFilmPage } -Seconds 20 -PollMs 300)
                [void](Wait-Until { @(Kc-Reports $kcBAt $kcStopKinds).Count } -Seconds 15 -PollMs 500)
            }
        }
        else { Kc-Check 'the player' 'the film''s page has Play' $false '' }
    }
    'double' {
        # the Cinematic bug hunt's F6: a quick double press (Enter or a gamepad's A, 60 or 200 ms apart). On a card that opens a page: the
        # page stays, the keyboard on its Play, nothing plays, one Back returns to the card. (Editorial: a poster's press opens its
        # details in place, no page: its part is the Continue watching line's.)
        $kcRuntime = (Kc-Spot $kcFilm.id 0).runtime_seconds
        if ($kcTheme -ne 'Editorial') {
            foreach ($kcWay in @(@('Enter', $kcVk.Enter, 60), @('Enter', $kcVk.Enter, 200), @('A', $kcVk.A, 60), @('A', $kcVk.A, 200))) {
                $kcLabel = '{0} twice, {1} ms apart' -f $kcWay[0], $kcWay[2]
                for ($kcTry = 1; $kcTry -le 2; $kcTry++) {
                    if (-not (Kc-OnLibrary)) { [void](Kc-Library) }
                    $kcCard = Find-MediaCard $fixture.movie.name
                    if (-not $kcCard) { break }
                    [void][OffscreenUi]::SetFocus($kcCard)
                    Start-Sleep -Milliseconds 500
                    $kcCardName = $kcCard.Current.Name
                    $kcAt = Get-Epoch
                    $kcGap = Kc-Twice $kcWay[1] $kcWay[2]
                    $kcPage = Wait-Until { if (Kc-OnFilmPage) { $true } } -Seconds 10 -PollMs 200
                    Start-Sleep -Seconds 3
                    if ($kcTry -eq 2 -or -not (Kc-Late $kcGap $kcWay[2])) { break }
                    # the harness was late: no double press; back to Movies and once more
                    Say "${kcId} [$kcLabel]: the presses went $kcGap ms apart (the harness late): once more"
                    if (Kc-InPlayerNow) { Key $kcVk.BackKey; [void](Wait-Until { Kc-OnFilmPage } -Seconds 15 -PollMs 300) }
                    if (Kc-OnFilmPage) { Key $kcVk.BackKey; [void](Wait-Until { if (Kc-OnLibrary) { $true } } -Seconds 10 -PollMs 200); Start-Sleep -Milliseconds 800 }
                }
                if (-not $kcCard) { Kc-Check $kcLabel 'Movies shows the film' $false ''; continue }
                $kcOnPage = Kc-OnFilmPage
                $kcOn = Kc-FocusInfo
                $kcPlayed = @(Kc-Reports $kcAt $kcStartKinds)
                Kc-Check $kcLabel "a double press on the film's card opens its page, which stays, the keyboard on its Play; nothing plays" ([bool]$kcPage -and $kcOnPage -and $kcPlayed.Count -eq 0 -and $kcOn.name -match '^(Play|Resume)\b' -and -not (Kc-InPlayerNow)) `
                    ("page {0}, still {1}; the keyboard on {2} '{3}'; {4} start(s); the presses {5} ms apart" -f [bool]$kcPage, $kcOnPage, $kcOn.type, $kcOn.name, $kcPlayed.Count, $kcGap)
                Shot ("clicks-double-{0}-{1}" -f $kcWay[0], $kcWay[2])
                if ($kcPlayed.Count -or (Kc-InPlayerNow)) { Key $kcVk.BackKey; [void](Wait-Until { Kc-OnFilmPage } -Seconds 15 -PollMs 300) }
                if (Kc-OnFilmPage) {
                    Key $kcVk.BackKey
                    $kcBack = Wait-Until { if (Kc-OnLibrary) { $true } } -Seconds 10 -PollMs 200
                    Start-Sleep -Milliseconds 800
                    Kc-Check $kcLabel 'one Back returns to Movies, the keyboard on the card' ([bool]$kcBack -and (Kc-HasFocus $kcCard)) "the keyboard on $(Kc-Focused) ('$kcCardName')"
                }
            }
        }

        # Continue watching (F1): a double press plays the film once, and the player stays
        foreach ($kcWay in @(@('Enter', $kcVk.Enter, 200), @('A', $kcVk.A, 60))) {
            $kcLabel = 'Continue watching, {0} twice, {1} ms apart' -f $kcWay[0], $kcWay[2]
            for ($kcTry = 1; $kcTry -le 2; $kcTry++) {
                $kcEntry = Kc-Arrange
                if (-not $kcEntry) { break }
                [void][OffscreenUi]::SetFocus($kcEntry)
                Start-Sleep -Milliseconds 500
                $kcAt = Get-Epoch
                $kcGap = Kc-Twice $kcWay[1] $kcWay[2]
                [void](Wait-Until { @(Kc-Reports $kcAt $kcStartKinds).Count } -Seconds 40 -PollMs 500)
                Start-Sleep -Seconds 4
                if ($kcTry -eq 2 -or -not (Kc-Late $kcGap $kcWay[2])) { break }
                # the harness was late: no double press; out of the player (its stop reported) and once more
                Say "${kcId} [$kcLabel]: the presses went $kcGap ms apart (the harness late): once more"
                $kcOutAt = Get-Epoch
                if (Kc-InPlayerNow) { Key $kcVk.BackKey }
                [void](Wait-Until { Kc-OnHome } -Seconds 20 -PollMs 300)
                [void](Wait-Until { @(Kc-Reports $kcOutAt $kcStopKinds).Count } -Seconds 15 -PollMs 500)
                Start-Sleep -Milliseconds 800
            }
            if (-not $kcEntry) { Kc-Check $kcLabel "the film's Continue watching entry is on Home" $false ''; continue }
            $kcFirsts = @(Kc-Reports $kcAt @($kcStartKinds[0]))
            $kcOthers = @(Kc-Reports $kcAt $kcStartKinds | Where-Object { -not (Kc-Same $_.item $kcFilm.id) })
            $kcStops = @(Kc-Reports $kcAt $kcStopKinds)
            $kcStill = Kc-InPlayer
            Kc-Check $kcLabel 'a double press on the entry plays the film once, nothing else, and the player stays (no stop)' ($kcFirsts.Count -eq 1 -and $kcOthers.Count -eq 0 -and $kcStops.Count -eq 0 -and $kcStill) `
                ("{0} start(s) ({1}); {2} of another title; {3} stop(s); the player {4}; the presses {5} ms apart" -f $kcFirsts.Count, (($kcFirsts | ForEach-Object { $_.item }) -join ', '), $kcOthers.Count, $kcStops.Count, $(if ($kcStill) { 'shows' } else { 'gone' }), $kcGap)
            Shot ("clicks-double-cw-{0}" -f $kcWay[0])
            Kc-Leave $kcLabel $kcAt
        }
        [void](Kc-Spot $kcFilm.id 0)
        [void](Kc-Spot $kcLead.id 0)
    }
    'reach' {
        # the Cinematic bug hunt's F8: from Movies' grid, the D-pad alone reaches a section, Sort, Filter and View (at 1920 x 1080). The fake
        # makes a dozen Made by Nixie sections, as a big library gets, so Right walks a long line of them first (up to 60 presses; the
        # details count them)
        $kcSize = G2-Size '1920x1080'
        $kcPad = @{ Up = 0xCB; Down = 0xCC; Left = 0xCD; Right = 0xCE }
        $kcGot = [ordered]@{ section = $null; Sort = $null; Filter = $null; View = $null }
        $kcSeen = New-Object System.Collections.Generic.List[string]
        $kcSections = New-Object System.Collections.Generic.HashSet[string]
        function Kc-IsSection($f) { $f.id -like 'Preset-*' -or ($f.type -eq 'TabItem' -and $kcSections.Contains($f.name)) }
        function Kc-Note([string]$Path, [int]$Step) {
            $f = Kc-FocusInfo
            $kcSeen.Add(('{0}#{1}: {2} {3}' -f $Path, $Step, $f.id, $f.name))
            $hit = if ($f.id -eq 'SortButton') { 'Sort' } elseif ($f.id -eq 'FilterButton') { 'Filter' } elseif ($f.id -eq 'ViewButton') { 'View' } elseif ($f.name -match '^All\b' -and $f.type -in @('Button', 'TabItem', 'RadioButton', 'ListItem')) { 'section' } else { $null }
            if ($hit -and -not $kcGot[$hit]) { $kcGot[$hit] = '{0}, {1} press(es)' -f $Path, $Step }
            # what the walk passes before Sort, from the first section on, are the sections
            if ($kcGot.section -and -not $kcGot.Sort -and $f.type -in @('Button', 'TabItem', 'RadioButton', 'ListItem')) { [void]$kcSections.Add($f.name) }
            $f
        }
        function Kc-Start([int]$Right) {
            if (-not (Kc-OnLibrary)) { [void](Kc-Library) }
            $c = Find-MediaCard $fixture.movie.name
            [void][OffscreenUi]::SetFocus($c)
            Start-Sleep -Milliseconds 500
            for ($i = 0; $i -lt $Right; $i++) { Key $kcPad.Right; Start-Sleep -Milliseconds 350 }
        }
        [void](Kc-Library)
        Start-Sleep -Milliseconds 800
        # Up from the grid, then Right along what it reached: the sections, then (Cinematic: Right from the last section) the toolbar. Where the
        # strip goes round to its first section again (the other themes: their toolbar sits above the strip's right end), Left back to the
        # last section, Up, and along the toolbar both ways
        Kc-Start 0
        $kcN = 0
        for ($kcI = 1; $kcI -le 6; $kcI++) { Key $kcPad.Up; Start-Sleep -Milliseconds 400; $kcN++; $kcF = Kc-Note 'up' $kcN; if ($kcGot.section) { break } }
        $kcFirst = $kcF.name
        $kcRound = $false
        $kcPrev = $null
        for ($kcI = 1; $kcI -le 60 -and $kcGot.section; $kcI++) {
            Key $kcPad.Right; Start-Sleep -Milliseconds 300; $kcN++; $kcF = Kc-Note 'right' $kcN
            if ($kcGot.View) { break }
            if ($kcF.name -eq $kcFirst) { $kcRound = $true; break }
            if ($null -ne $kcPrev -and $kcF.name -eq $kcPrev) { break }   # 1.13 (qol): the row's end (Editorial's More filters, after its genres)
            $kcPrev = $kcF.name
        }
        if ($kcRound) {
            Key $kcPad.Left; Start-Sleep -Milliseconds 300; $kcN++; [void](Kc-Note 'left' $kcN)
            Key $kcPad.Up; Start-Sleep -Milliseconds 400; $kcN++; [void](Kc-Note 'up' $kcN)
        }
        elseif ($kcGot.section -and -not $kcGot.View -and (Kc-FocusInfo).id -notin @('SortButton', 'DirectionButton', 'FilterButton', 'ViewButton')) {
            Key $kcPad.Up; Start-Sleep -Milliseconds 400; $kcN++; [void](Kc-Note 'up' $kcN)   # 1.13 (qol): Up from the row's end
        }
        # along the toolbar: Right to its end, then Left to its start (a press that leaves it is taken back)
        $kcBar = @('SortButton', 'DirectionButton', 'FilterButton', 'ViewButton')
        if ((Kc-FocusInfo).id -in $kcBar) {
            foreach ($kcWay in @(@('Right', 'Left'), @('Left', 'Right'))) {
                for ($kcI = 1; $kcI -le 5 -and -not ($kcGot.Sort -and $kcGot.Filter -and $kcGot.View); $kcI++) {
                    Key $kcPad[$kcWay[0]]; Start-Sleep -Milliseconds 300; $kcN++; $kcF = Kc-Note $kcWay[0].ToLowerInvariant() $kcN
                    if ($kcF.id -notin $kcBar) { Key $kcPad[$kcWay[1]]; Start-Sleep -Milliseconds 300; $kcN++; [void](Kc-Note $kcWay[1].ToLowerInvariant() $kcN); break }
                }
            }
        }
        # Cinematic (F8): after that walk, Up from the A to Z goes to the section shown, though the walk left the sections' one tab stop on the
        # last section it passed (the A to Z given the keyboard by UI Automation: a card given it so keeps WinUI's line from the walk, and its
        # Up goes back to where the walk ended)
        $kcUpAgain = $null
        if ($kcTheme -eq 'Cinematic') {
            if (-not (Kc-OnLibrary)) { [void](Kc-Library) }
            $kcA = Find-Ui -Name 'Jump to A' -Type 'Button'
            if ($kcA) { [void][OffscreenUi]::SetFocus($kcA); Start-Sleep -Milliseconds 500 }
            [void](Kc-Note 'letters' 0)
            Key $kcPad.Up; Start-Sleep -Milliseconds 400
            $kcUpAgain = Kc-Note 'letters-up' 1
        }
        # from the grid's right-hand cards: Up
        Kc-Start 4
        for ($kcI = 1; $kcI -le 6; $kcI++) { Key $kcPad.Up; Start-Sleep -Milliseconds 400; [void](Kc-Note 'right4-up' ($kcI + 4)) }
        Shot "clicks-reach-$kcTheme"
        $kcMissing = @($kcGot.Keys | Where-Object { -not $kcGot[$_] })
        Kc-Check 'reach' ("the D-pad alone reaches the library's sections, Sort, Filter and View from its grid ({0})" -f $kcSize) ($kcMissing.Count -eq 0) `
            ("{0}{1}" -f (($kcGot.Keys | ForEach-Object { "$_ $(if ($kcGot[$_]) { $kcGot[$_] } else { 'never' })" }) -join '; '), $(if ($kcMissing.Count) { '; reached: ' + ($kcSeen -join ' | ') } else { '' }))
        if ($kcTheme -eq 'Cinematic') {
            Kc-Check 'reach' "after that walk, Up from the A to Z reaches the section shown (All)" ([bool]($kcUpAgain -and (Kc-IsSection $kcUpAgain) -and $kcUpAgain.name -match '^All\b')) `
                ("reached: {0}" -f (($kcSeen | Where-Object { $_ -like 'letters*' }) -join ' | '))
        }
        if ($kcGot.Sort) {
            # the walk only moved the keyboard: nothing opened
            Kc-Check 'reach' 'Movies stays (the walk opened nothing)' (Kc-OnLibrary) (Kc-Focused)
        }
    }
    'kept' {
        # 1.12.3 (the restart sweep, 2026-12-07): what the user picks for Movies (its sort, by Sort and its menu (a click's way: Invoke), then Enter on
        # the direction button; its view, by the View menu) and for See all of the server's collections (its direction, Space) is there
        # again after Nixie closes and starts on the same data folder (the remembered sign-in): the buttons say so, Sort's words too
        . (Join-Path $PSScriptRoot 'g4-common.ps1')
        function Kc-Movies {
            # Movies opened anew (from the top bar), its toolbar there
            Open-Library $fixture.movie.library
            $script:page = "library:$($fixture.movie.library)"
            [void](Wait-Ui -Id 'SortButton' -Type 'Button' -Seconds 30)
            Start-Sleep -Milliseconds 1200
        }
        function Kc-SeeAll {
            # See all of the server's collections (FAKESERVER_COLLIDE: its row ends in See all), its direction button there
            Open-Nav 'Collections'
            $kcSee = Wait-Until { Find-Ui -Name 'See all' -Contains -Type 'Hyperlink' -OffscreenToo } -Seconds 40 -PollMs 400
            if (-not $kcSee) { return $null }
            [void](Invoke-Element $kcSee)
            [void](Wait-Ui -Id 'TitleText' -Name "The server's collections" -OffscreenToo -Seconds 20)
            [void](Wait-Until { Find-Ui -Id 'GridDirectionButton' -OffscreenToo } -Seconds 20 -PollMs 300)
            Start-Sleep -Milliseconds 1500   # its transition over
            Find-Ui -Id 'GridDirectionButton' -OffscreenToo
        }

        G4-SignInRemembered
        Kc-Movies
        $kcFirst = @{ sort = Kc-Name 'SortButton'; words = Kc-Words; dir = Kc-Name 'DirectionButton'; view = Kc-Name 'ViewButton' }
        $kcSorted = Kc-Pick 'SortButton' 'Date added'
        $kcDir = Find-Ui -Id 'DirectionButton' -Type 'Button'
        if ($kcDir) { [void][OffscreenUi]::SetFocus($kcDir); Start-Sleep -Milliseconds 400; Key $kcVk.Enter; Start-Sleep -Milliseconds 900 }
        $kcSort = Kc-Name 'SortButton'
        Kc-Check 'kept' 'Movies: Date added by Sort and its menu (a click''s way), then Enter on the direction button: oldest first, said' `
            ($kcSorted -and $kcSort -eq 'Date added, oldest first, Sort' -and (Kc-Name 'DirectionButton') -eq 'Oldest first, switch to newest first') `
            ("before: '{0}'; then '{1}', the direction '{2}', the words '{3}'" -f $kcFirst.sort, $kcSort, (Kc-Name 'DirectionButton'), (Kc-Words))
        $kcViewed = Kc-Pick 'ViewButton' 'Large posters'
        $kcList = $false
        [void](Invoke-Element (Find-Ui -Id 'ViewButton' -Type 'Button'))
        $kcHasList = [bool](Wait-Until { @(G2-MenuItems | Where-Object { try { $_.Current.Name -eq 'List' } catch { $false } })[0] } -Seconds 4 -PollMs 150)
        G2-CloseFlyouts
        if ($kcHasList) { $kcList = Kc-Pick 'ViewButton' 'List' }
        $kcView = Kc-Name 'ViewButton'
        Kc-Check 'kept' 'Movies: the View menu changes the view (Large posters, then List where the theme offers it), said' `
            ($kcViewed -and $kcView -and $kcView -ne $kcFirst.view -and ($kcList -eq $kcHasList) -and (-not $kcHasList -or $kcView -eq 'View: list')) "'$($kcFirst.view)' -> '$kcView' (List offered: $kcHasList)"
        $kcBefore = @{ sort = $kcSort; words = Kc-Words; dir = Kc-Name 'DirectionButton'; view = $kcView }
        Shot 'clicks-kept-movies-before'

        $kcGrid = Kc-SeeAll
        $kcGridWas = if ($kcGrid) { $kcGrid.Current.Name } else { '' }
        if ($kcGrid) { [void][OffscreenUi]::SetFocus($kcGrid); Start-Sleep -Milliseconds 400; Key 0x20; Start-Sleep -Milliseconds 900 }
        $kcGridNow = Kc-Name 'GridDirectionButton'
        Kc-Check 'kept' "See all of the server's collections: Space on its direction button reverses it, said" ([bool]$kcGrid -and $kcGridWas -like 'A to Z*' -and $kcGridNow -like 'Z to A*') "'$kcGridWas' -> '$kcGridNow'"
        Shot 'clicks-kept-grid-before'

        $kcR = G4-Restart 'kept'
        Kc-Check 'kept' 'closed and started again on the same data folder: Home, signed in by the remembered sign-in' ($kcR.Page -eq 'home') "page '$($kcR.Page)'; exit $($kcR.Code)"
        if ($kcR.Page -eq 'home') {
            Kc-Movies
            $kcAfter = @{ sort = Kc-Name 'SortButton'; words = Kc-Words; dir = Kc-Name 'DirectionButton'; view = Kc-Name 'ViewButton' }
            Kc-Check 'kept' 'after the restart, Movies opens in the sort it was left in: Sort and the direction button say so, and so do Sort''s words' `
                ($kcAfter.sort -eq $kcBefore.sort -and $kcAfter.dir -eq $kcBefore.dir -and $kcAfter.words -and $kcAfter.words -eq $kcBefore.words) `
                ("'{0}' / '{1}' / '{2}' (before the restart: '{3}' / '{4}' / '{5}')" -f $kcAfter.sort, $kcAfter.dir, $kcAfter.words, $kcBefore.sort, $kcBefore.dir, $kcBefore.words)
            Kc-Check 'kept' 'after the restart, Movies opens in the view it was left in' ($kcAfter.view -eq $kcBefore.view) "'$($kcAfter.view)' (before: '$($kcBefore.view)')"
            Shot 'clicks-kept-movies-after'
            $kcGrid = Kc-SeeAll
            $kcGridAfter = if ($kcGrid) { $kcGrid.Current.Name } else { '' }
            Kc-Check 'kept' "after the restart, See all of the server's collections runs as it was left (Z to A), its button says so" ($kcGridAfter -like 'Z to A*') "'$kcGridAfter'"
            Shot 'clicks-kept-grid-after'
        }
    }
    'keptbig' {
        # 1.12.3 (the review's Major): a kept sort on a big library opens on a grid that stays put. Date added (newest first) picked once
        # on the Archive (FAKESERVER_BIG_LIBRARY, real scale: its pages come for about a minute), then the Archive opened anew from Home:
        # the first card the user sees is the newest title and stays the first while the pages come (none lands above it); the keyboard
        # the arrival put on it stays on it, in view; Right moves it to a card in view, and Enter opens that card's own page
        $kcBig = [int]("0$env:FAKESERVER_BIG_LIBRARY" -replace '\D', '')
        Kc-Check 'setup' 'FAKESERVER_BIG_LIBRARY makes a big Archive (25,000 titles or more)' ($kcBig -ge 25000) "'$env:FAKESERVER_BIG_LIBRARY'"
        Open-Library 'Archive'
        [void](Wait-Ui -Id 'SortButton' -Type 'Button' -Seconds 40)
        Start-Sleep -Milliseconds 1500
        $kcPicked = Kc-Pick 'SortButton' 'Date added'
        $kcSort = Kc-Name 'SortButton'
        Kc-Check 'keptbig' 'the Archive: Date added by Sort and its menu (one pick), newest first, said' ($kcPicked -and $kcSort -eq 'Date added, newest first, Sort') "'$kcSort'"
        $kcNewest = @((Invoke-Server '/__harness/newest?view=Archive&n=6').names)
        Open-Nav 'Home'
        $script:page = 'home'
        Start-Sleep -Milliseconds 2500
        $kcOpened = Get-Epoch
        Open-Library 'Archive'
        $kcF0 = Wait-Until { $f = Kc-FocusRect; if ($f -and $f.type -eq 'ListItem') { $f } } -Seconds 40 -PollMs 100
        $kcAt = Ms $kcOpened (Get-Epoch)
        $kcLoading0 = Kc-CountLine
        $kcCards0 = @(Kc-CardsInView)
        $kcSortNow = Wait-Until { $n = Kc-Name 'SortButton'; if ($n) { $n } } -Seconds 10 -PollMs 250
        Say ("keptbig: the keyboard on {0} after {1} ms; the count '{2}'; Sort '{3}'; in view first: {4}" -f $(if ($kcF0) { "'$($kcF0.name)'" } else { 'nothing' }), $kcAt, $kcLoading0, $kcSortNow, (($kcCards0 | Select-Object -First 4) -join ' | '))
        Shot 'clicks-keptbig-opened'
        Kc-Check 'keptbig' 'the Archive opened anew keeps Date added, newest first, said' ($kcSortNow -eq 'Date added, newest first, Sort') "'$kcSortNow'"
        $kcShown = Get-Epoch
        Kc-Check 'keptbig' 'the first card in view is the newest title in the Archive (as the server orders it)' `
            ($kcCards0.Count -gt 0 -and $kcNewest.Count -gt 0 -and $kcCards0[0].StartsWith($kcNewest[0])) ("first in view '{0}'; the newest '{1}'" -f ($kcCards0 | Select-Object -First 1), ($kcNewest | Select-Object -First 1))
        # while the pages come: every second for 20 s (or until every title is in), the keyboard's card and the first card in view
        $kcMoved = @(); $kcLeft = @(); $kcSamples = 0
        for ($kcI = 0; $kcI -lt 20; $kcI++) {
            Start-Sleep -Milliseconds 1000
            $kcSamples++
            $kcF = Kc-FocusRect
            $kcFirst = @(Kc-CardsInView) | Select-Object -First 1
            if (-not $kcF -or -not $kcF0 -or $kcF.name -ne $kcF0.name -or -not (Kc-InView $kcF.rect)) {
                $kcLeft += ("{0} s: {1}" -f ($kcI + 1), $(if ($kcF) { "'$($kcF.name)' at [$($kcF.rect -join ',')], in view $(Kc-InView $kcF.rect)" } else { 'nothing' }))
            }
            if ($kcCards0.Count -and $kcFirst -ne $kcCards0[0]) { $kcMoved += ("{0} s: '{1}'" -f ($kcI + 1), $kcFirst) }
            if ($kcLoading0 -and (Kc-CountLine) -notmatch 'Loading') { break }
        }
        # the case is real: pages in the sort (the server's Date added, newest first) still came after the grid showed; Classic's count line says so too
        $kcLater = Kc-PagesSince $kcShown 'DateCreated'
        Kc-Check 'keptbig' 'the pages still come when the grid shows (the case is real)' ($kcLater -gt 0 -and ($kcLoading0 -match 'Loading' -or -not $kcLoading0)) "$kcLater pages by Date added came after it showed; the count line then '$kcLoading0'"
        Shot 'clicks-keptbig-after-pages'
        Kc-Check 'keptbig' 'while the pages come, the first card in view stays the newest title (no title lands above it)' ($kcCards0.Count -gt 0 -and $kcMoved.Count -eq 0) `
            ("{0} samples; {1}; the count now '{2}'" -f $kcSamples, $(if ($kcMoved.Count) { 'moved: ' + (($kcMoved | Select-Object -First 4) -join '; ') } else { 'it stayed' }), (Kc-CountLine))
        Kc-Check 'keptbig' 'while the pages come, the keyboard stays on the card the arrival gave it, in view' ([bool]$kcF0 -and $kcLeft.Count -eq 0) `
            $(if ($kcLeft.Count) { 'left or out of view: ' + (($kcLeft | Select-Object -First 4) -join '; ') } elseif ($kcF0) { "on '$($kcF0.name)' throughout" } else { 'no card had the keyboard' })
        # Right, then Enter: on the card the user sees
        $kcView = @(Kc-CardsInView)
        Key 0x27   # Right
        Start-Sleep -Milliseconds 700
        $kcOn = Kc-FocusRect
        $kcSeen = [bool]$kcOn -and (Kc-InView $kcOn.rect) -and $kcView.Count -ge 2 -and $kcOn.name -eq $kcView[1]
        Kc-Check 'keptbig' 'Right moves the keyboard to the next card in view' $kcSeen ("on '{0}' (in view {1}); in view: {2}" -f $kcOn.name, $(if ($kcOn) { Kc-InView $kcOn.rect } else { $false }), (($kcView | Select-Object -First 3) -join ' | '))
        $kcTitle = @($kcNewest | Where-Object { $kcOn -and $kcOn.name.StartsWith($_) }) | Select-Object -First 1
        if (-not $kcTitle -and $kcOn) { $kcTitle = ($kcOn.name -split ', ')[0] }
        Key $kcVk.Enter
        $kcPage = if ($kcTitle) { Wait-ItemPage $kcTitle 20 } else { $null }
        Kc-Check 'keptbig' 'Enter opens the page of the card the keyboard is on (in view)' ([bool]$kcPage) "'$kcTitle'"
        Shot 'clicks-keptbig-enter'
        if ($kcPage) { Key $kcVk.BackKey; Start-Sleep -Milliseconds 1500 }
    }
    default { Kc-Check 'setup' 'GATE_CLICKS names a case (resume, pad, double, reach, kept or keptbig)' $false "'$kcCase'" }
}

if ($kcSilo) { [void](Test-SiloZeroCompat $kcId) }
