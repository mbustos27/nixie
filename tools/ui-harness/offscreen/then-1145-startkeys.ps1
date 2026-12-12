# Nixie 1.14.5 (BH-1123-m2): Esc and a gamepad's B on the player's loading screen (a start under way) and on its error screen (a start
# that failed before anything played) are the screen's own button: Cancel, then Go back. Until 1.14.5 B did nothing on either, and Esc
# nothing on the error screen (its Go back worked). The silo profile's PlaybackInfo answers 4 s late with no version that can play
# (FAKESERVER_SILO '{"playback": "nocompat", "playback_delay_ms": 4000}'), so the loading screen stays up long enough to press a key
# on it, then the error screen shows. Each press starts from the film's page: Play, wait for that screen, the key (posted as a user's
# key or a gamepad's B), then the film's page must be back within 6 s with nothing of the player over it (no Cancel, no Go back), and
# the app's log names the button the key pressed ("[input] B on the loading screen: its Cancel").
# Run after `-Script login,home,library,movie`; dot-sourced by drive.ps1; every name starts with sk. ASCII only.
$skTheme = if ($env:NIXIE_LAYOUT) { $env:NIXIE_LAYOUT } else { 'Default' }

# the app's "[input] <key> on the loading screen: its <button>" lines so far (today's log)
function Sk-Said {
    $file = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $file) { return @() }
    @(Select-String -LiteralPath $file.FullName -Pattern '\[input\] (Esc|B) on the loading screen: its (Cancel|Go back)' -ErrorAction SilentlyContinue | ForEach-Object { $_.Matches[0].Value })
}
function Sk-Words { foreach ($w in @('no version', 'stream limit')) { $e = Find-Ui -Name $w -Contains; if ($e) { return $e.Current.Name } }; '' }
# the player's screen now: 'error' (the words), 'loading' (its Cancel), 'stopped' (Go back, no words) or ''
function Sk-Screen {
    if (Sk-Words) { return 'error' }
    if ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Cancel')) { return 'loading' }
    if ([OffscreenUi]::FindButton($script:hwnd, $script:ui.Id, 'Go back')) { return 'stopped' }
    ''
}
function Sk-OnFilm { [bool](Find-Ui -Name 'Play' -Type 'Button' -Contains) -and -not (Sk-Screen) }
# back to the film's page by the screen's own button, so the next case starts where it should (the words first: Go back)
function Sk-Recover {
    [void](Wait-Until { if ((Sk-Screen) -in @('error', 'stopped')) { $true } } -Seconds 8 -PollMs 200)
    $b = Find-Ui -Name 'Go back' -Type 'Button'
    if ($b) { [void](Invoke-Element $b) }
    [void](Wait-Until { if (Sk-OnFilm) { $true } } -Seconds 6 -PollMs 200)
}
# a build with no libmpv beside it plays in mpv's own window, which covers the loading screen: the cases need Nixie's controls
$skLog = Get-ChildItem (Join-Path $DataDir 'Logs') -Filter 'log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1

$skCases = @(
    @{ Screen = 'loading'; Key = 'B'; Vk = 0xC4; Button = 'Cancel' },
    @{ Screen = 'loading'; Key = 'Esc'; Vk = 0x1B; Button = 'Cancel' },
    @{ Screen = 'error'; Key = 'B'; Vk = 0xC4; Button = 'Go back' },
    @{ Screen = 'error'; Key = 'Esc'; Vk = 0x1B; Button = 'Go back' }
)
foreach ($c in $skCases) {
    $skName = "1145 $skTheme | start keys: $($c.Key) on the $($c.Screen) screen is its $($c.Button), back to the film's page"
    $skPlay = Wait-Until { if (Sk-OnFilm) { Find-Ui -Name 'Play' -Type 'Button' -Contains } } -Seconds 12 -PollMs 200
    if (-not $skPlay) { Check $skName $false "not on the film's page before Play (the screen: '$(Sk-Screen)')"; continue }
    $skBefore = @(Sk-Said).Count
    [void](Invoke-Element $skPlay)
    $skAt = Get-Epoch
    $skSeen = Wait-Until { if ((Sk-Screen) -eq $c.Screen) { $true } } -Seconds 12 -PollMs 100
    if (-not $skSeen) {
        $skNoLib = $skLog -and (Select-String -LiteralPath $skLog.FullName -Pattern 'libmpv-2.dll was not found' -Quiet -ErrorAction SilentlyContinue)
        Check $skName $false ("the $($c.Screen) screen never showed (the screen: '$(Sk-Screen)')" + $(if ($skNoLib) { "; the build has no libmpv (mpv's own window covers the loading screen): run-gate -LibmpvDir" } else { '' }))
        Sk-Recover
        continue
    }
    Say ("start keys: the {0} screen {1:0.0} s after Play; {2}" -f $c.Screen, ((Get-Epoch) - $skAt), $c.Key)
    Key $c.Vk
    $skBack = Wait-Until { if (Sk-OnFilm) { $true } } -Seconds 6 -PollMs 150
    $skLines = @(Sk-Said)
    $skNew = if ($skLines.Count -gt $skBefore) { ($skLines[$skBefore..($skLines.Count - 1)]) -join '; ' } else { '' }
    $skWant = "[input] $($c.Key) on the loading screen: its $($c.Button)"
    # a plain substring: "[input]" in a -like pattern is a character class, and never matched
    Check $skName ([bool]$skBack -and $skNew.Contains($skWant)) ("the film's page {0}; the app's log: '{1}'; the screen now: '{2}'" -f $(if ($skBack) { 'back' } else { 'not back' }), $skNew, (Sk-Screen))
    if (-not $skBack) {
        Capture-Page "startkeys-$($c.Screen)-$($c.Key)"
        Sk-Recover
    }
    Start-Sleep -Seconds 1
}
