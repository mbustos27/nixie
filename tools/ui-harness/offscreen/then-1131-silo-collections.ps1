# Nixie 1.13.1 (hotfix): a Silo server collection whose titles live in other libraries opens with them. The owner's Silo, 2026-12-09:
# every library collection opened "No films in this collection you can see", because Nixie read it with the library_id it is listed in,
# which Silo applies as a filter on its titles (Silo #3711: a collection draws from its rules' libraries). Against the fake server's
# silo-native profile only, with its curated collections listed in Movies whose titles are in Shows too (native_curated_elsewhere).
# Off-screen and silent (run-offscreen.ps1); any theme (NIXIE_LAYOUT; the hotfix's gate: Classic).
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:FAKESERVER_SILO='{"native_curated_elsewhere": true}'
#   run-offscreen.ps1 ... -Script wait:1 -NoA11y -Before offscreen\before-110-silo-native.ps1 -Then offscreen\then-1131-silo-collections.ps1
# Checks, for "Weeknight Series" (4 shows, none of Movies': the owner's empty page) and "Streaming Picks" (3 of Movies' films, 3 shows):
#   1. the Collections page lists it, and it opens;
#   2. its page shows every one of its titles as a card, the first one drawn (on screen, a real size), and no empty text;
#   3. its titles were read by source=library_collection with no library_id, answered 200.
# Dot-sourced by drive.ps1: every name here starts with cx / Cx. ASCII only.
function Cx-Settle([int]$Ms = 1200) { Start-Sleep -Milliseconds $Ms }
# a card of the page holding the title: "Title, ...", or with its place first ("1, Title, ...")
function Cx-Card([string]$Title) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $cond)) | Where-Object {
        $n = try { $_.Current.Name } catch { '' }
        $n -ceq $Title -or $n.StartsWith("$Title, ", [StringComparison]::Ordinal) -or $n -match ('^\d+, ' + [regex]::Escape($Title) + '(,|$)')
    } | Select-Object -First 1
}
function Cx-Drawn($Element) {
    if (-not $Element) { return $false }
    $b = $Element.Current.BoundingRectangle
    -not $Element.Current.IsOffscreen -and $b.Width -gt 20 -and $b.Height -gt 20
}

$cxState = Invoke-Server '/__harness/silo-native'
$cxSets = @($cxState.curated_elsewhere)
Check 'silo collections: the fake lists its curated collections drawn from other libraries (native_curated_elsewhere)' ($cxSets.Count -eq 2) "$($cxSets.Count)"
if ($cxSets.Count -ne 2) { return }

foreach ($cxSet in @($cxSets | Sort-Object { $_.name -ne 'Weeknight Series' })) {
    $cxName = [string]$cxSet.name
    $cxTitles = @($cxSet.titles | ForEach-Object { [string]$_ })
    Open-Library 'Collections'
    Cx-Settle 2000
    $cxAt = Get-Mark
    try { Open-Card $cxName -Seconds 60 } catch { Check "silo collections: '$cxName' is on the Collections page" $false $_.Exception.Message; continue }
    $cxAll = Wait-Until { $c = @($cxTitles | Where-Object { Cx-Card $_ }); if ($c.Count -eq $cxTitles.Count) { $c } } -Seconds 30 -PollMs 400
    Cx-Settle 800
    $cxFound = @($cxTitles | Where-Object { Cx-Card $_ })
    Check "silo collections: '$cxName' shows all $($cxTitles.Count) of its titles as cards" ($cxFound.Count -eq $cxTitles.Count) "shown $($cxFound.Count): $($cxFound -join ' | '); missing: $(@($cxTitles | Where-Object { $_ -notin $cxFound }) -join ' | ')"
    $cxFirst = Cx-Card $cxTitles[0]
    Check "silo collections: ... its first card is drawn (on screen, a real size)" (Cx-Drawn $cxFirst) $(if ($cxFirst) { "$($cxFirst.Current.Name) $($cxFirst.Current.BoundingRectangle)" } else { 'none' })
    $cxEmpty = Find-Ui -Name 'in this collection you can see' -Contains -OffscreenToo
    Check "silo collections: ... and no empty text" (-not $cxEmpty) $(if ($cxEmpty) { $cxEmpty.Current.Name } else { '' })
    $cxReads = @(Get-Requests $cxAt | Where-Object { $_.path -eq '/api/v2/catalog' -and $_.query.source -contains 'library_collection' -and $_.query.collection_id -contains $cxSet.id })
    $cxNarrowed = @($cxReads | Where-Object { $null -ne $_.query.library_id })
    Check "silo collections: ... read by source=library_collection, answered 200, never with a library_id" ($cxReads.Count -ge 1 -and $cxNarrowed.Count -eq 0 -and @($cxReads | Where-Object { $_.status -ne 200 }).Count -eq 0) "reads $($cxReads.Count), with library_id $($cxNarrowed.Count), statuses $(@($cxReads | ForEach-Object { $_.status }) -join ',')"
    Shot "silo-collection-$(($cxName -replace '[^A-Za-z]', '').ToLowerInvariant())"
}
