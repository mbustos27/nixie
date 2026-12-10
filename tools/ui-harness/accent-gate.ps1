<#
.SYNOPSIS
  Nixie 1.13: Settings > Appearance > Accent color, as drawn, in all four layout themes (release rule 5), against the fake server.

.DESCRIPTION
  For each theme runs run-offscreen.ps1 -Script home -Then offscreen\then-113-accent.ps1 with -Setting LayoutTheme=<theme> (the
  saved choice, not NIXIE_LAYOUT, so the theme picker works) and NIXIE_THEME=<-Mode>: a swatch picked in Settings colors the top
  bar's picked tab, the player bar's Play/Pause, the seek bar's played part and the focused search box's underline, by hue and
  exactly (the fill the app's log names); a new install starts in Nixie (1.13 brand), checked the same way; "Theme's own"
  picked again puts each part back to exactly its color when it was first picked; the window's icon (WM_GETICON) and About's
  logo glow in the choice, after each pick and after the restart; the swatch survives a restart; a live Light/Dark switch of the window (the dev build's hook; the PC's setting untouched) shows the other side's fill
  on a Settings switch, and back; in Classic (-SwitchIn) also a theme switch shows the other theme's own choice (Nixie) and back. Each run's rows are in
  <Out>\<theme>\accent\accent.json; the grid goes to <Out>\accent.md; the player shot (swatch on, bar up) of each theme is copied
  to -Shots as <theme>-<swatch>-player.png. A failed check fails the gate (exit 1). Off-screen and silent, through
  run-offscreen.ps1's lock (-QueueMinutes); needs -Exe (a build with libmpv beside it: FluentFin's player controls).

.EXAMPLE
  .\accent-gate.ps1 -Out C:\scratch\accent -Exe C:\scratch\build\bin\FluentFin\debug\Nixie.exe -Python C:\...\python.exe -Shots C:\scratch\shots
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)][string]$Out,
    [Parameter(Mandatory)][string]$Exe,
    [string]$Python,
    [string]$Cache,
    [string[]]$Themes = @('Classic', 'DriveIn', 'Cinematic', 'Editorial'),
    [string]$Swatch = 'Teal',
    [ValidateSet('Dark', 'Light')][string]$Mode = 'Dark',
    [string]$SwitchIn = 'Classic',
    [string]$Shots,
    [int]$QueueMinutes = 120,
    [int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null
$Themes = @($Themes | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$runner = Join-Path $PSScriptRoot 'run-offscreen.ps1'
$then = Join-Path $PSScriptRoot 'offscreen\then-113-accent.ps1'

$saved = @{ NIXIE_THEME = $env:NIXIE_THEME; NIXIE_LAYOUT = $env:NIXIE_LAYOUT; ACCENT_SWATCH = $env:ACCENT_SWATCH; ACCENT_SHOTS = $env:ACCENT_SHOTS; ACCENT_SWITCH = $env:ACCENT_SWITCH }
$results = [ordered]@{}
try {
    Remove-Item Env:NIXIE_LAYOUT -ErrorAction SilentlyContinue
    $env:NIXIE_THEME = $Mode; $env:ACCENT_SWATCH = $Swatch
    if ($Shots) { $env:ACCENT_SHOTS = [IO.Path]::GetFullPath($Shots) } else { Remove-Item Env:ACCENT_SHOTS -ErrorAction SilentlyContinue }
    foreach ($theme in $Themes) {
        $env:ACCENT_SWITCH = if ($theme -eq $SwitchIn) { '1' } else { '0' }
        $runOut = Join-Path $Out $theme
        $data = Join-Path $Out "data-$theme"
        foreach ($dir in @($runOut, $data)) { if (Test-Path $dir) { Remove-Item -Recurse -Force $dir } }
        $runArgs = [ordered]@{ DataDir = $data; Out = $runOut; Script = 'home'; Then = $then; Exe = $Exe; TimeoutSeconds = $TimeoutSeconds
            QueueMinutes = $QueueMinutes; Setting = @("LayoutTheme=$theme") }
        if ($Python) { $runArgs.Python = $Python }
        if ($Cache) { $runArgs.Cache = $Cache }
        Write-Host "== $theme ($Mode, $Swatch) -> $runOut"
        & $runner @runArgs -NoA11y | Out-Host
        $file = Join-Path $runOut 'accent\accent.json'
        $results[$theme] = if (Test-Path $file) { @(Get-Content $file -Raw -Encoding utf8 | ConvertFrom-Json | ForEach-Object { $_ }) } else { @() }
        # the run's own checks (sign-in, play, leave, close) count too
        $result = Join-Path $runOut 'result.json'
        if (Test-Path $result) {
            $checks = (Get-Content $result -Raw -Encoding utf8 | ConvertFrom-Json).checks
            foreach ($p in $checks.PSObject.Properties) {
                if (-not $p.Value.ok -and $p.Name -notlike 'accent | *') { $results[$theme] += [pscustomobject]@{ case = 'run'; check = $p.Name; ok = $false; detail = $p.Value.detail } }
            }
        }
    }
}
finally {
    foreach ($k in $saved.Keys) { if ($null -eq $saved[$k]) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue } else { Set-Item "Env:$k" $saved[$k] } }
}

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("# Nixie 1.13: Accent color ($Swatch, $Mode)")
$lines.Add('')
$lines.Add("Run $(Get-Date -Format 'yyyy-MM-dd h:mm tt') off-screen against the fake server (tools\ui-harness\accent-gate.ps1, offscreen\then-113-accent.ps1).")
$lines.Add('')
$lines.Add('| Theme | Passed | Failed |')
$lines.Add('|---|---|---|')
foreach ($theme in $results.Keys) {
    $r = $results[$theme]
    $lines.Add(('| {0} | {1}/{2} | {3} |' -f $theme, @($r | Where-Object ok).Count, $r.Count, ((@($r | Where-Object { -not $_.ok }) | ForEach-Object { "$($_.case): $($_.check)" }) -join '; ')))
}
$failures = foreach ($theme in $results.Keys) { foreach ($row in $results[$theme] | Where-Object { -not $_.ok }) { "- $theme | $($row.case) | $($row.check): $($row.detail)" } }
if ($failures) { $lines.Add(''); $lines.Add('## Failures'); $lines.Add(''); foreach ($f in $failures) { $lines.Add($f) } }
$table = Join-Path $Out 'accent.md'
[IO.File]::WriteAllLines($table, [string[]]$lines, [Text.UTF8Encoding]::new($false))
Write-Host "grid: $table"
foreach ($theme in $results.Keys) { $r = $results[$theme]; Write-Host ("  {0,-10} {1}/{2} accent checks passed" -f $theme, @($r | Where-Object ok).Count, $r.Count) }
if (@($failures).Count -or @($results.Values | Where-Object { $_.Count -eq 0 }).Count -or $results.Count -lt $Themes.Count) { exit 1 }
