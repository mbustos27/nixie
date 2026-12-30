<#
.SYNOPSIS
  The Friends page in each of its states (off, nobody yet, a request, online, watching, away, suggestions, five friends), in the real Nixie,
  off-screen: a relay on this PC (tools\friend-inbox in Cloudflare's runtime), five friends played by the Core test FriendsPageHarnessPeer, and
  run-offscreen.ps1 with offscreen\then-124-friends.ps1. Nothing leaves this PC. A copy of inbox\run.ps1 with another peer and another check.
.DESCRIPTION
  Needs Node, once: npm ci in tools\friend-inbox; and ui\FluentFin.Core.Tests built (Debug). Ends only what it started.
.EXAMPLE
  $env:NIXIE_LAYOUT = 'Cinematic'   # screenshots of each state at 1920 and in a narrow window are in <scratch>\run\shots
  tools\ui-harness\friends\run.ps1 -Exe <Nixie.exe> -Out <scratch> -Python <python.exe>
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Out,
    [Parameter(Mandatory)][string]$Python,
    # the gate's own (tools\gate\README.md, Kind 'script')
    [string]$Theme,
    [string]$Cache,
    [string]$Backend
)
$ErrorActionPreference = 'Stop'
if ($Theme) { $env:NIXIE_LAYOUT = $Theme }
# a port of its own: runs at once don't share a relay
$listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
$listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$Out = [IO.Path]::GetFullPath($Out)
$peer = Join-Path $Out 'peer'
if (Test-Path -LiteralPath $peer) { throw "${Out}: give a new folder" }
New-Item -ItemType Directory -Force $peer | Out-Null
$relay = $null; $friends = $null
$env:PORT = "$port"
$env:NIXIE_FRIENDS_PEER = $peer
$env:NIXIE_INBOX_RELAY = "http://127.0.0.1:$port"
try {
    $relay = Start-Process -FilePath (Get-Command node.exe).Source -ArgumentList 'test/runtime.js' -WorkingDirectory (Join-Path $repo 'tools\friend-inbox') -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $Out 'relay.log') -RedirectStandardError (Join-Path $Out 'relay-errors.log')
    $until = [DateTime]::UtcNow.AddSeconds(60)
    while (-not (Select-String -LiteralPath (Join-Path $Out 'relay.log') -Pattern 'relay on' -Quiet -ErrorAction SilentlyContinue)) {
        if ($relay.HasExited -or [DateTime]::UtcNow -gt $until) { throw "the relay did not start (see $Out\relay-errors.log)" }
        Start-Sleep -Milliseconds 300
    }
    $friends = Start-Process -FilePath (Get-Command dotnet.exe).Source -WindowStyle Hidden -PassThru `
        -ArgumentList @('test', ('"' + (Join-Path $repo 'ui\FluentFin.Core.Tests') + '"'), '--no-build', '--filter', 'FullyQualifiedName~FriendsPageHarnessPeer') `
        -RedirectStandardOutput (Join-Path $Out 'friends.log') -RedirectStandardError (Join-Path $Out 'friends-errors.log')
    $more = @{}
    if ($Cache) { $more.Cache = $Cache }
    if ($Backend) { $more.Backend = $Backend }
    & (Join-Path $PSScriptRoot '..\run-offscreen.ps1') @more -Exe $Exe -DataDir (Join-Path $Out 'data') -Out (Join-Path $Out 'run') -Python $Python -Script 'wait:1', 'close' -NoA11y `
        -Setting "FriendInboxRelay=http://127.0.0.1:$port", 'FriendInbox=true' -Then (Join-Path $PSScriptRoot '..\offscreen\then-124-friends.ps1')
    $code = $LASTEXITCODE
    Copy-Item -LiteralPath (Join-Path $Out 'run\result.json') -Destination $Out -ErrorAction SilentlyContinue
}
finally {
    [IO.File]::WriteAllText((Join-Path $peer 'stop'), '')
    if ($friends -and -not $friends.WaitForExit(20000)) { $friends.Kill() }
    if ($relay -and -not $relay.HasExited) { $relay.Kill() }
}
exit $code
