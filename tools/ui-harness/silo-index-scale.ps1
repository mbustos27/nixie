<#
.SYNOPSIS
  Nixie 1.11 (silo, S3): the library index's native whole read at the owner's scale (190,500 titles: 152,800 films, 37,700 shows), on
  the fake server's silo-native profile: its requests, its time, and the account's hour against Silo's request limits.
.DESCRIPTION
  - Takes an off-screen run slot first (offscreen\prepare.ps1's lock, NIXIE_HARNESS_PARALLEL: the same slots run-offscreen.ps1 takes),
    and waits for the memory as it does; gives the slot back at the end.
  - Runs silo_index_scale.py inside tools\backend-bench\hidden_run.py's kill-on-close job: the fake server (127.0.0.1 only) and the
    scale check (FluentFin.Core.Tests' LiveSiloIndexTests.TheWholeRead_AtScale_OnTheFakeServer, built first unless -NoBuild). No app,
    no window, no sound. When the run ends, the job ends whatever it started; nothing else is ever ended.
  - Output in -Out: scale.json (titles, facts, the whole read's requests and seconds, the account's requests this hour),
    server-routes.json (the fake server's own count of native requests by route), server\ (its request log), test.txt.
.EXAMPLE
  .\silo-index-scale.ps1 -Out C:\scratch\s3-scale
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)][string]$Out,
    [string]$Python,
    [string]$Cache = (Join-Path $env:TEMP 'fluentfin-mpv-harness'),
    [int]$Films = 152800,
    [int]$Shows = 37700,
    [switch]$NoBuild,
    [int]$QueueMinutes = 30,
    [int]$TimeoutSeconds = 1800
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $PSScriptRoot 'offscreen\prepare.ps1')
if (-not $Python) { $Python = Join-Path $repo 'backend\.venv\Scripts\python.exe' }
if (-not (Test-Path $Python)) { throw "-Python: no Python at $Python (give the backend venv's, an absolute path)" }
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null
$media = Join-Path $Cache 'media'
if (-not (Test-Path (Join-Path $media 'media.json'))) { throw "no test media at $media (run-offscreen.ps1 builds it once)" }
$project = Join-Path $repo 'ui\FluentFin.Core.Tests\FluentFin.Core.Tests.csproj'
if (-not $NoBuild) {
    & dotnet build $project -nologo -v:q -nodeReuse:false -p:UseSharedCompilation=false | Out-Host
    if ($LASTEXITCODE) { throw "the test project didn't build" }
}

$slots = Get-HarnessRunSlots
$minFree = Get-HarnessMinFreeGB
$queueUntil = [DateTime]::UtcNow.AddMinutes($QueueMinutes)
$runLock = Enter-HarnessRunSlot $slots ([TimeSpan]::Zero)
if (-not $runLock) {
    Write-Host "all $slots off-screen run slots on this machine are taken (NIXIE_HARNESS_PARALLEL): this one waits for one (at most $QueueMinutes min)"
    $runLock = Enter-HarnessRunSlot $slots ([TimeSpan]::FromMinutes($QueueMinutes))
    if (-not $runLock) { throw "the other off-screen runs kept the harness for $QueueMinutes min" }
}
try {
    $memory = Wait-HarnessMemory $minFree $queueUntil -OnWait { param($m) Write-Host "available memory: $($m.Ram) GB of RAM, $($m.Commit) GB of commit: waiting (NIXIE_HARNESS_MIN_FREE_GB)" }
    if (-not $memory.Ok) { throw "available memory stayed under $minFree GB for $QueueMinutes min" }
    Write-Host "off-screen slot $($runLock.Slot) of $slots; available memory: $($memory.Ram) GB of RAM, $($memory.Commit) GB of commit"
    $hidden = Join-Path $repo 'tools\backend-bench\hidden_run.py'
    & $Python -B -I $hidden --log (Join-Path $Out 'hidden_run.log') --timeout $TimeoutSeconds --desktop "ffh-s3-$PID" `
        -- $Python -B -I (Join-Path $PSScriptRoot 'silo_index_scale.py') --python $Python --media $media --out $Out --project $project --films $Films --shows $Shows | Out-Host
    $code = $LASTEXITCODE
}
finally {
    Exit-HarnessRunSlot $runLock
}

foreach ($name in 'scale.json', 'server-routes.json') {
    $file = Join-Path $Out $name
    if (Test-Path $file) { Write-Host "--- $name"; Get-Content $file -Raw | Out-Host }
}
exit $code
