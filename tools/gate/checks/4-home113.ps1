# The basics gate (Nixie 1.13, home: D1, Home's rows), asserted on what the user sees: the rows' titles as drawn, where each
# row stands, the hero's words and Narrator's names, and where the keyboard or the gamepad lands.
#   rows    Home's "New" rows: one "New films" (the fake's Movies and Documentaries) and one "New shows" (Shows and Anime), no
#           "New in" row of a film or show library, a library of another kind its own "New in" row; each title drawn once,
#           and no two of Home's row titles overlapping
#   lead    the best Made by Nixie row made from what the user watched (a title "Next in", "Next after", "More like" or "More
#           from"), when Home has one: on the next visit (rule 7: one that comes while Home shows the rows under its place waits
#           for it), right under the resume rows, above New films; the hero's pick slide says why it's there ("Made by Nixie -
#           <that row's title>", for Narrator too): the first slide (Drive-in: after the title under way it features; Editorial's
#           hero resumes what's under way first, so its pick line isn't asked there)
#   seeall  New films' See all by the keyboard (Enter) or the gamepad (A) (HM_INPUT): a page titled "New films" with more
#           cards than the row's 20 (the keyboard run's comes after a library and back, a visit that reads nothing again: the
#           saved page keeps every card read), nothing asked of the server for them; Back (the Back key, or B): Home again, New
#           films drawn, nothing else opened
# Dot-sourced by drive.ps1 (Kind then): every name here starts with hm / Hm. HM_PARTS chooses the parts. ASCII only.
. (Join-Path $PSScriptRoot '..\gate-common.ps1')

$hmTheme = Get-GateTheme
$hmPad = $env:HM_INPUT -eq 'gamepad'
$hmInput = if ($hmPad) { 'the gamepad' } else { 'the keyboard' }
$hmParts = @(("$(if ($env:HM_PARTS) { $env:HM_PARTS } else { 'rows,lead,seeall' })" -split ',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$hmA = [System.Windows.Automation.AutomationElement]
$hmCT = [System.Windows.Automation.ControlType]
$hmVk = @{ Enter = 0x0D; Back = 0xA6; A = 0xC3; B = 0xC4 }
$hmPersonal = '^(Next in|Next after|More like|More from) ' # NextInFranchiseBuilder, MoreLikeBuilder, MoreFromBuilder

function Hm-Lists { @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($hmA::ControlTypeProperty, $hmCT::List))) | Where-Object { try { $_.Cached.Name } catch { $false } }) }
function Hm-Rect($e) { if ($e) { try { $r = $e.Current.BoundingRectangle; if (-not $r.IsEmpty -and $r.Height -gt 0) { return $r } } catch {} }; $null }
function Hm-Say-Rect($r) { if ($r) { "{0},{1} {2}x{3}" -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height } else { 'not drawn' } }
# Home's row titles drawn now (Text elements), at each place of the page from the top to the bottom, then back to the top
function Hm-Titles([string[]]$Names) {
    $seen = @{}
    foreach ($p in 0, 20, 40, 60, 80, 100) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $p)
        Start-Sleep -Milliseconds 350
        foreach ($n in [OffscreenUi]::PresentTexts($script:hwnd, $script:ui.Id, $Names)) { $seen[$n] = 1 }
    }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
    Start-Sleep -Milliseconds 400
    @($seen.Keys)
}
# where Home's rows are drawn at each place of the page (0 to 100 %): for each place, the lists drawn (name -> its rectangle) and
# these titles drawn (name -> their rectangles). An element out of view has no rectangle, so rows are compared where both are drawn.
function Hm-Pass([string[]]$Titles) {
    $places = @()
    foreach ($p in 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100) {
        [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, $p)
        Start-Sleep -Milliseconds 300
        $lists = @{}
        foreach ($l in Hm-Lists) { $r = Hm-Rect $l; if ($r -and -not $lists.ContainsKey($l.Cached.Name)) { $lists[$l.Cached.Name] = $r } }
        $texts = @{}
        if ($Titles.Count) {
            foreach ($t in @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($hmA::ControlTypeProperty, $hmCT::Text))) |
                        Where-Object { try { $_.Cached.Name -in $Titles } catch { $false } })) {
                $r = Hm-Rect $t
                if ($r) { if (-not $texts.ContainsKey($t.Cached.Name)) { $texts[$t.Cached.Name] = @() }; $texts[$t.Cached.Name] += , $r }
            }
        }
        $places += , @{ At = $p; Lists = $lists; Texts = $texts }
    }
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
    Start-Sleep -Milliseconds 400
    $places
}
function Hm-Home {
    if ($script:page -ne 'home') { Open-Nav 'Home'; $script:page = 'home' }
    [void](Wait-Until { if (Find-Ui -Name 'See all New films' -OffscreenToo) { $true } } -Seconds 45 -PollMs 300)
    Start-Sleep -Seconds 2
}

$st = Set-GateSize '1920x1080'
Say "home113 [$hmTheme]: window $(Format-GateSize $st); parts $($hmParts -join ','); input $hmInput"
Hm-Home

# ---- rows: New films, New shows, and another kind's own row ------------------------------------------------------------------------
if ('rows' -in $hmParts) {
    $kinds = $fixture.view_kinds
    $views = @($fixture.views | Where-Object { $_ -notin @('Collections', 'Playlists') })
    $merged = @($views | Where-Object { $kinds.$_ -in @('movies', 'tvshows') })
    $own = @($views | Where-Object { $kinds.$_ -notin @('movies', 'tvshows') } | ForEach-Object { "New in $_" })
    $gone = @($merged | ForEach-Object { "New in $_" })
    $want = @(@('New films', 'New shows') + $own)
    $drawn = Hm-Titles @($want + $gone)
    $missing = @($want | Where-Object { $_ -notin $drawn })
    $extra = @($gone | Where-Object { $_ -in $drawn })
    Check "home113 rows ($hmTheme): one New films row and one New shows row for the film and show libraries ($($merged -join ', ')), no New in row of theirs; another kind keeps its own" `
        ($missing.Count -eq 0 -and $extra.Count -eq 0) "drawn: $($drawn -join ', '); missing: $($missing -join ', '); not wanted: $($extra -join ', ')"
    # each title drawn, once at each place, and apart from the other rows' titles and lists (none drawn over another)
    $places = Hm-Pass @('New films', 'New shows')
    $said = @(); $twice = @(); $over = @(); $drawnAt = @{}
    foreach ($pl in $places) {
        foreach ($n in @($pl.Texts.Keys)) {
            $rs = @($pl.Texts[$n])
            $drawnAt[$n] = 1
            if ($rs.Count -gt 1) { $twice += "'$n' x$($rs.Count) at $($pl.At) %" }
            foreach ($l in @($pl.Lists.Keys)) { if ($l -ne $n -and $rs[0].IntersectsWith($pl.Lists[$l])) { $over += "'$n' over the list '$l' at $($pl.At) %" } }
        }
        if ($pl.Texts['New films'] -and $pl.Texts['New shows'] -and @($pl.Texts['New films'])[0].IntersectsWith(@($pl.Texts['New shows'])[0])) { $over += "the two titles at $($pl.At) %" }
        if ($pl.Texts.Count) { $said += "$($pl.At) %: $(@($pl.Texts.Keys | ForEach-Object { "'$_' $(Hm-Say-Rect @($pl.Texts[$_])[0])" }) -join ', ')" }
    }
    $never = @(@('New films', 'New shows') | Where-Object { -not $drawnAt.ContainsKey($_) })
    Check "home113 rows ($hmTheme): New films and New shows are each drawn, once, apart from every other row" ($never.Count -eq 0 -and $twice.Count -eq 0 -and $over.Count -eq 0) `
        "never drawn: $($never -join ', '); twice: $($twice -join '; '); over: $($over -join '; '); $($said -join '; ')"
    Shot "home113-rows-$hmTheme"
}

# ---- lead: the best personal row, right after the resume rows (the next visit); the hero says why its pick is there ----------------
if ('lead' -in $hmParts) {
    # the next visit, as a user's (a library, then Home's tab): a lead row that came while Home showed the rows under its place
    # stayed with the other Nixie rows that visit (rule 7, no jump), and leads from the next
    $firstLead = @(Hm-Lists | Where-Object { $_.Cached.Name -match $hmPersonal } | ForEach-Object { $_.Cached.Name })
    Say "home113 lead [$hmTheme]: the first visit's rows made from what the user watched: $($firstLead -join ', ')"
    Open-Library $fixture.movie.library
    Start-Sleep -Seconds 2
    $script:page = 'library'
    Hm-Home
    [void][OffscreenUi]::ScrollPage($script:hwnd, $script:ui.Id, 0)
    Start-Sleep -Milliseconds 500
    $lists = Hm-Lists
    $lead = $lists | Where-Object { $_.Cached.Name -match $hmPersonal } | Select-Object -First 1
    $resume = @($lists | Where-Object { $_.Cached.Name -match '^(Continue watching|Continue Watching|Up next|Next Up|Coming up)' })
    $films = $lists | Where-Object { $_.Cached.Name -eq 'New films' } | Select-Object -First 1
    if (-not $lead) {
        # no row made from what the fixture's user watched on either visit: none to lead; one seen on the first visit must lead now
        Check "home113 lead ($hmTheme): a row made from what the user watched leads Home on the next visit" ($firstLead.Count -eq 0) `
            "the first visit's: $($firstLead -join ', '); lists now: $(@($lists | ForEach-Object { $_.Cached.Name }) -join ' | ')"
    }
    else {
        # compared where both are drawn, the page scrolled through: each resume row above the lead, the lead above New films, and
        # no other list between the last resume row and the lead
        $leadName = $lead.Cached.Name
        $resumeNames = @($resume | ForEach-Object { $_.Cached.Name })
        $bad = @(); $seenFilms = $false; $seenResume = $false; $said = @()
        foreach ($pl in Hm-Pass @()) {
            $lr = $pl.Lists[$leadName]
            if (-not $lr) { continue }
            $said += "$($pl.At) %: the lead $(Hm-Say-Rect $lr)"
            if ($pl.Lists['New films']) { $seenFilms = $true; if ($lr.Bottom -gt $pl.Lists['New films'].Top + 1) { $bad += "New films above it at $($pl.At) % ($(Hm-Say-Rect $pl.Lists['New films']))" } }
            $lastResume = $null
            foreach ($rn in $resumeNames) {
                if ($pl.Lists[$rn]) {
                    $seenResume = $true
                    if ($pl.Lists[$rn].Bottom -gt $lr.Top + 1) { $bad += "'$rn' under it at $($pl.At) % ($(Hm-Say-Rect $pl.Lists[$rn]))" }
                    if ($null -eq $lastResume -or $pl.Lists[$rn].Bottom -gt $lastResume) { $lastResume = $pl.Lists[$rn].Bottom }
                }
            }
            foreach ($on in @($pl.Lists.Keys)) {
                if ($on -eq $leadName -or $on -in $resumeNames) { continue }
                $or = $pl.Lists[$on]
                if ($or.Bottom -le $lr.Top + 1 -and ($null -eq $lastResume -or $or.Top -ge $lastResume - 1)) { $bad += "'$on' between the resume rows and it at $($pl.At) %" }
            }
        }
        Check "home113 lead ($hmTheme): '$leadName' right under the resume rows ($($resumeNames -join ', ')), above New films" `
            ($bad.Count -eq 0 -and $seenFilms -and ($seenResume -or $resumeNames.Count -eq 0)) `
            "$(if ($bad.Count) { "wrong: $($bad -join '; ')" } else { 'in order' }); seen with New films: $seenFilms, with a resume row: $seenResume; $($said -join '; ')"
        if ($hmTheme -ne 'Editorial') {
            # the slide that says it, through the hero's dots ("Slide 1 of 5: <title>"; Drive-in's "Feature 1 of 5: <title>")
            $why = "Made by Nixie $([char]0x00B7) $($lead.Cached.Name)"
            $dots = @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, (New-Object System.Windows.Automation.PropertyCondition($hmA::ControlTypeProperty, $hmCT::Button))) |
                    Where-Object { try { $_.Cached.Name -match '^(Slide|Feature) \d+ of \d+: ' } catch { $false } })
            $said = $null; $at = ''
            foreach ($d in $dots) {
                [void](Invoke-Element $d)
                $said = Wait-Until { Find-Ui -Name $why -OffscreenToo } -Seconds 3 -PollMs 250
                if ($said) { $at = $d.Cached.Name; break }
            }
            $place = $at -match '^(Slide|Feature) 1 of ' -or ($hmTheme -eq 'DriveIn' -and $at -match '^Feature 2 of ')
            Check "home113 lead ($hmTheme): the hero's pick slide says why it's there ('$why', for Narrator too), its first (Drive-in: after the title under way)" ([bool]$said -and $place) `
                "$(if ($said) { "on '$at', drawn $(Hm-Say-Rect (Hm-Rect $said))" } else { "on none of $($dots.Count) slides" })"
        }
    }
    Start-Sleep -Milliseconds 1200 # the slide's cross-fade over, for the eye
    Shot "home113-lead-$hmTheme"
}

# ---- seeall: New films' See all by the keyboard or the gamepad, then Back ----------------------------------------------------------
if ('seeall' -in $hmParts) {
    Hm-Home
    $link = Wait-Until { Find-Ui -Name 'See all New films' -OffscreenToo } -Seconds 20 -PollMs 300
    $mark = Get-Mark
    $opened = $null
    if ($link) {
        [void][OffscreenUi]::SetFocus($link)
        Start-Sleep -Milliseconds 400
        Key $(if ($hmPad) { $hmVk.A } else { $hmVk.Enter })
        $opened = Wait-Until { if (-not (Find-Ui -Name 'See all New films' -OffscreenToo) -and (Find-Ui -Name 'New films' -Type 'Text')) { $true } } -Seconds 15 -PollMs 250
    }
    Start-Sleep -Seconds 2
    $n = [OffscreenUi]::CountByClass($script:hwnd, $script:ui.Id, @('BaseItemDtoCard', 'EditorialPoster', 'EditorialStill'))
    $cards = $n['BaseItemDtoCard'] + $n['EditorialPoster'] + $n['EditorialStill']
    $asked = @(Get-Requests $mark | Where-Object { (Get-Origin $_) -eq 'ui' -and $_.path -match '/Items(/Latest)?$' })
    # 1.14.1 (BH-1141-m2): and the rest, read once the page is open: its libraries' films by date added, newest first (the row reads 16 a
    # library); the row's own read (Latest) isn't asked again
    $again = @($asked | Where-Object { $_.path -match '/Latest$' })
    $rest = @($asked | Where-Object { $_.path -notmatch '/Latest$' -and (@($_.query.sortBy) -join ',') -match '^DateCreated' -and (@($_.query.sortOrder) -join ',') -match '^Descending' })
    $other = @($asked | Where-Object { $_.path -notmatch '/Latest$' -and $rest -notcontains $_ })
    Check "home113 seeall ($hmTheme): New films' See all by $hmInput opens a page of every new film (more than the row's 20, after a visit that read nothing again too), the rest read newest first, the row not asked again" `
        ([bool]$opened -and $cards -gt 20 -and $again.Count -eq 0 -and $rest.Count -ge 1 -and $other.Count -eq 0) "opened: $([bool]$opened); $cards cards; the row again $($again.Count), the rest $($rest.Count), other $($other.Count): $(@($other | ForEach-Object { $_.path }) -join ', ')"
    Shot "home113-seeall-$hmTheme"
    if ($opened) {
        Key $(if ($hmPad) { $hmVk.B } else { $hmVk.Back })
        $back = Wait-Until { Find-Ui -Name 'See all New films' -OffscreenToo } -Seconds 15 -PollMs 250
        $item = Find-Ui -Name 'Full details' -Type 'Button' -Contains
        Check "home113 seeall ($hmTheme): Back by $hmInput is Home again, New films there, nothing else opened" ([bool]$back -and -not $item) "Home: $([bool]$back); an item page: $([bool]$item)"
        $script:page = 'home'
    }
}
