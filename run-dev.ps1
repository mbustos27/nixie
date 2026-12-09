<#
.SYNOPSIS
  Builds Nixie (ui\) and starts it for development, without Visual Studio and without MSIX packaging, on its own data
  folder.

.DESCRIPTION
  Nixie is released unpackaged: tools\release\build-release.ps1 publishes it and makes the portable zip and a per-user
  MSI (WiX, tools\release\installer). ui\publish.ps1 and ui\Installer (Inno Setup) are upstream FluentFin's and unused.
  So the plain build output runs as is: Nixie.exe in ui\FluentFin\bin\x64\<Configuration>\net10.0-windows10.0.19041.0\.
  The Windows App SDK is self-contained in that folder, nothing gets registered and no upstream file changes.

  The data folder (settings and saved sign-ins, Logs\ with the backend's mpv-backend.log, the journal, the mpv-backend\
  config) is the dev build's own (Nixie 1.12.5), so it never reads or changes an installed Nixie's:
    - -DataDir <folder> when given;
    - else FLUENTFIN_MPV_DATA_DIR when it is set (Nixie reads it itself);
    - else %LOCALAPPDATA%\Nixie-dev.
  -SharedData starts it on the installed copy's folder, %LOCALAPPDATA%\Nixie, as run-dev did before 1.12.5 (and as
  Nixie.exe does when it is started with no --data-dir): its saved servers and sign-ins, its settings and its logs. A
  FLUENTFIN_MPV_DATA_DIR in this shell is left out of Nixie's environment then (the shell keeps it).

  -SelfTest starts Nixie.exe --mpv-selftest: no login, the player page opens at once, the mpv backend starts with
  --dev, connects with only the video window and plays av://lavfi:testsrc. It checks the video without a Jellyfin
  server: with FluentFin's player controls (the default) in FluentFin's own mpv, with mpv's (Settings > Playback) in
  mpv's embedded window. It needs the backend's dev checkout (backend\.venv\Scripts\python.exe and
  backend\jellyfin_mpv_shim\bridge.py), or a backend command set in the data folder's Settings.

  A running copy of this build is closed first and given -CloseWaitSeconds (16) to exit before it is killed: closing
  Nixie can take ~12 s (the backend's final report, up to 10 s before the backend is killed, docs\BRIDGE.md
  section 3, then up to 2 s for a crash report), and killing it sooner cuts that report off.

  -DryRun says which Nixie.exe it would start, with which arguments and data folder, and does nothing else (no close,
  no build, no start).

.EXAMPLE
  .\run-dev.ps1
  .\run-dev.ps1 -SelfTest
  .\run-dev.ps1 -SelfTest -NoBuild
  .\run-dev.ps1 -DataDir C:\scratch\nixie-data
  .\run-dev.ps1 -SharedData
#>
# a mistyped parameter stops it (without this, it would land in $args and the build would start anyway)
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch]$SelfTest,
    [switch]$NoBuild,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [ValidateRange(1, 300)][int]$CloseWaitSeconds = 16,
    [string]$DataDir,
    [switch]$SharedData,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'ui\FluentFin\FluentFin.csproj'
$exe = Join-Path $root "ui\FluentFin\bin\x64\$Configuration\net10.0-windows10.0.19041.0\Nixie.exe"

# Nixie 1.12.5: the dev build's own data folder (Nixie.exe --data-dir), unless -SharedData or FLUENTFIN_MPV_DATA_DIR says
# otherwise. Nixie reads the variable itself, and a --data-dir would win over it, so none is passed then
if ($DataDir -and $SharedData) { throw '-DataDir and -SharedData: one or the other' }
$dataArguments = @()
if ($SharedData) {
    # and no FLUENTFIN_MPV_DATA_DIR for Nixie (below)
    $dataFolder = Join-Path $env:LOCALAPPDATA 'Nixie'
    $dataSays = "the installed copy's, $dataFolder (-SharedData)"
}
elseif (-not $DataDir -and "$env:FLUENTFIN_MPV_DATA_DIR".Trim()) {
    $dataFolder = "$env:FLUENTFIN_MPV_DATA_DIR".Trim()
    $dataSays = "$dataFolder (FLUENTFIN_MPV_DATA_DIR)"
}
else {
    $dataFolder = if ($DataDir) { $DataDir } else { Join-Path $env:LOCALAPPDATA 'Nixie-dev' }
    # a full path (a relative one from this shell's location), with no trailing backslash but a drive root's ("D:" alone
    # is that drive's current folder)
    $dataFolder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($dataFolder)
    if ($dataFolder -ne [IO.Path]::GetPathRoot($dataFolder)) { $dataFolder = $dataFolder.TrimEnd('\', '/') }
    # quoted, with the backslashes before the closing quote doubled: "D:\\" reaches Nixie as D:\ (a single one would
    # escape the quote)
    $dataArguments = @('--data-dir', ('"' + ($dataFolder -replace '(\\+)$', '$1$1') + '"'))
    $dataSays = "$dataFolder$(if (-not $DataDir) { ' (the dev build''s own; -SharedData for the installed copy''s)' })"
}

$arguments = @()
if ($SelfTest) { $arguments += '--mpv-selftest' }
$arguments += $dataArguments

# Nixie gets this shell's environment, but with -SharedData none of its FLUENTFIN_MPV_DATA_DIR: Nixie would use that
# folder, not the installed copy's. It is taken out only around the start (or -DryRun's report of it) and put back, so
# the shell keeps it
$leftOut = if ($SharedData -and "$env:FLUENTFIN_MPV_DATA_DIR".Trim()) { $env:FLUENTFIN_MPV_DATA_DIR }
function Invoke-WithNixiesEnvironment([scriptblock]$Action) {
    if ($null -eq $leftOut) { return & $Action }
    $env:FLUENTFIN_MPV_DATA_DIR = $null
    try { & $Action } finally { $env:FLUENTFIN_MPV_DATA_DIR = $leftOut }
}
if ($null -ne $leftOut) { $dataSays += "; this shell's FLUENTFIN_MPV_DATA_DIR ($($leftOut.Trim())) left out of Nixie's environment" }

if ($DryRun) {
    Invoke-WithNixiesEnvironment {
        Write-Host "Would start: $exe $($arguments -join ' ')"
        Write-Host "With FLUENTFIN_MPV_DATA_DIR: $(if ($null -ne $env:FLUENTFIN_MPV_DATA_DIR) { $env:FLUENTFIN_MPV_DATA_DIR } else { '(none)' })"
    }
    Write-Host "Data: $dataSays"
    return
}

# a fresh .NET SDK install is not on the PATH of shells that were open before it
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
}

# a running copy of this build locks its files. Each candidate's handle is taken first and kept (the Process object
# caches it), so its pid cannot go to another process while it is checked, closed, waited for and killed: the path is
# read for that pid, and WaitForExit and Kill use that same handle
$running = @(Get-Process Nixie -ErrorAction SilentlyContinue | Where-Object {
        try { $null = $_.Handle; $_.Path -eq $exe } catch { $false }
    })
foreach ($process in $running) {
    Write-Host "Closing the running dev build (pid $($process.Id))"
    $null = $process.CloseMainWindow()
    if (-not $process.WaitForExit($CloseWaitSeconds * 1000)) {
        Write-Warning "The running dev build did not exit within $CloseWaitSeconds s; killing it"
        try { $process.Kill() } catch [InvalidOperationException] {}   # it exited meanwhile
    }
}

if (-not $NoBuild) {
    # restore uses ..\nuget.config (nuget.org and the CommunityToolkit Labs feed)
    & dotnet build $project -c $Configuration -p:Platform=x64 -nologo -v:minimal
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
}

if (-not (Test-Path $exe)) { throw "Not built: $exe" }

if ($SelfTest) {
    $python = Join-Path $root 'backend\.venv\Scripts\python.exe'
    $bridge = Join-Path $root 'backend\jellyfin_mpv_shim\bridge.py'
    foreach ($needed in $python, $bridge) {
        if (-not (Test-Path $needed)) { Write-Warning "The self-test needs $needed (or a backend command in Settings); the player page will show the error." }
    }
}

$started = Invoke-WithNixiesEnvironment {
    if ($arguments.Count -gt 0) { Start-Process -FilePath $exe -ArgumentList $arguments -PassThru } else { Start-Process -FilePath $exe -PassThru }
}
Write-Host "Started Nixie (pid $($started.Id))$(if ($SelfTest) { ' in mpv self-test mode' })"
Write-Host "Data: $dataSays"
Write-Host "Logs: $(Join-Path $dataFolder 'Logs') (Nixie's log*.txt with the backend's stderr, mpv-backend.log from the backend)"
