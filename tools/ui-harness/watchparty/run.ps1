<#
.SYNOPSIS
  A watch party between two real copies of Nixie on this PC, off-screen: each with its own data folder and its own fake server, a relay on this PC
  (tools\friend-inbox in Cloudflare's runtime) between them, and run-offscreen.ps1 with offscreen\then-1231x-party.ps1. Nothing leaves this PC.
.DESCRIPTION
  watchflow\run.ps1 plays the friend with a Core test; here the friend is Nixie too, so what the friend sees and what their player does is checked.
  Needs Node, once: npm ci in tools\friend-inbox. Ends only what it started. One off-screen slot, two copies (about twice a run's memory).
  NIXIE_PARTY_DIRECT=1: both have Direct link on. NIXIE_FAKE_PROFILE=silo-native: both are signed in to Silo's own API (by code), the whole
  story. NIXIE_FAKE_PROFILE=silo: both at Silo's Jellyfin address with no Silo sign-in, where the age limit can't be read: what the bar says then.
  NIXIE_FAKE_PROFILE=silo-native with NIXIE_PARTY_SILO_TOO=1: there, and signing in to Silo too, B during the party: the whole story.
  -Part (or NIXIE_PARTY_PART): all, join (up to the friend's film starting by itself: the short look), or cases (after join: Skip by
  the one who follows, a leader who closes at another speed, a leader's stream that stops, Leave before the film opens, a friend who watches something
  else, the watch screen open as the film comes).
.EXAMPLE
  $env:NIXIE_LAYOUT = 'Cinematic'
  tools\ui-harness\watchparty\run.ps1 -Exe <Nixie.exe> -Out <scratch> -Python <python.exe>
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Out,
    [Parameter(Mandatory)][string]$Python,
    # the gate's own (tools\gate\README.md, Kind 'script')
    [string]$Theme,
    [string]$Cache,
    [string]$Backend,
    [ValidateSet('', 'all', 'join', 'cases')][string]$Part,
    # how long the run waits for an off-screen slot and the memory (run-offscreen.ps1)
    [int]$QueueMinutes = 30
)
$ErrorActionPreference = 'Stop'
if ($Theme) { $env:NIXIE_LAYOUT = $Theme }
if ($Part) { $env:NIXIE_PARTY_PART = $Part }
# a port of its own: runs at once don't share a relay
$listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
$listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$Out = [IO.Path]::GetFullPath($Out)
if (Test-Path -LiteralPath (Join-Path $Out 'run')) { throw "${Out}: give a new folder" }
New-Item -ItemType Directory -Force $Out | Out-Null
$relay = $null
$code = 1
$env:PORT = "$port"
if ($env:NIXIE_FAKE_PROFILE -like 'silo*') { $env:FAKESERVER_NO_EPISODE_IDS = '1' }
$env:NIXIE_PARTY_RELAY = "http://127.0.0.1:$port"
$env:NIXIE_PARTY_DATA_B = Join-Path $Out 'data-b'
try {
    $relay = Start-Process -FilePath (Get-Command node.exe).Source -ArgumentList 'test/runtime.js' -WorkingDirectory (Join-Path $repo 'tools\friend-inbox') -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $Out 'relay.log') -RedirectStandardError (Join-Path $Out 'relay-errors.log')
    $until = [DateTime]::UtcNow.AddSeconds(60)
    while (-not (Select-String -LiteralPath (Join-Path $Out 'relay.log') -Pattern 'relay on' -Quiet -ErrorAction SilentlyContinue)) {
        if ($relay.HasExited -or [DateTime]::UtcNow -gt $until) { throw "the relay did not start (see $Out\relay-errors.log)" }
        Start-Sleep -Milliseconds 300
    }
    $settings = @("FriendInboxRelay=http://127.0.0.1:$port")
    if ($env:NIXIE_PARTY_DIRECT -eq '1') { $settings += 'DirectLink=true', 'StunServers=192.0.2.1:3478' }   # TEST-NET: no real STUN server is asked
    $more = @{}
    if ($env:NIXIE_FAKE_PROFILE -eq 'silo-native' -and $env:NIXIE_PARTY_SILO_TOO -ne '1') { $env:GATE_SILO_MODE = 'code'; $more.Before = Join-Path $repo 'tools\gate\checks\2-silo111-add.ps1' }
    if ($Cache) { $more.Cache = $Cache }
    if ($Backend) { $more.Backend = $Backend }
    & (Join-Path $PSScriptRoot '..\run-offscreen.ps1') @more -Exe $Exe -DataDir (Join-Path $Out 'data') -Out (Join-Path $Out 'run') -Python $Python -Script 'wait:1', 'close' -NoA11y `
        -TimeoutSeconds 1500 -QueueMinutes $QueueMinutes -Setting $settings -Then (Join-Path $PSScriptRoot '..\offscreen\then-1231x-party.ps1')
    $code = $LASTEXITCODE
    Copy-Item -LiteralPath (Join-Path $Out 'run\result.json') -Destination $Out -ErrorAction SilentlyContinue
}
finally {
    if ($relay -and -not $relay.HasExited) { $relay.Kill() }
}
exit $code
