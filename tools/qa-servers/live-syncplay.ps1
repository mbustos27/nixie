<#
.SYNOPSIS
  Opt-in live check (Nixie 1.19, Watch together): a SyncPlay group on a running local QA Jellyfin server, two devices, and the
  messages the server sends: do they carry what Nixie's SyncPlayDriver and SyncPlayRunner read (Command, When, PositionTicks,
  EmittedAt)?

.DESCRIPTION
  No password is typed or handled here: both devices sign in with Quick Connect, and the ordinary QA user approves each code through
  qaproxy.py's /__harness/quickconnect/approve (the tap holds the QA credentials; this script never reads them). So both devices are
  the one QA user (two sessions), which SyncPlay allows. Start the server first (qa.ps1 start -Version 10.11) and the tap:

    python -I -B qaproxy.py --upstream http://127.0.0.1:8196 --out <dir> --ready-file <dir>\ready.json

  then run:  .\live-syncplay.ps1 -Version 10.11 -Tap http://127.0.0.1:<the tap's port>
  Read-only apart from one group (left at the end) and two sessions (signed out at the end). Starts and stops nothing.
#>
[CmdletBinding(PositionalBinding = $false)]
param([ValidateSet('10.11', '12')][string]$Version = '10.11', [Parameter(Mandatory)][string]$Tap)
. (Join-Path $PSScriptRoot 'qa-common.ps1')
$base = Get-QaUrl $Version
function Sign-In([string]$Device) {
    $init = (Invoke-Qa $Version '/QuickConnect/Initiate' 'POST' -Device $Device).Json
    $a = Invoke-RestMethod -Method Post -Uri "$Tap/__harness/quickconnect/approve" -Body (@{ code = $init.Code } | ConvertTo-Json) -ContentType 'application/json'
    if (-not $a.approved) { throw "the tap did not approve the Quick Connect code" }
    $r = Invoke-Qa $Version '/Users/AuthenticateWithQuickConnect' 'POST' @{ Secret = $init.Secret } -Device $Device
    if ($r.Status -ne 200) { throw "Quick Connect sign-in failed (HTTP $($r.Status))" }
    [pscustomobject]@{ Token = $r.Json.AccessToken; UserId = $r.Json.User.Id; Device = $Device; Messages = New-Object System.Collections.Concurrent.ConcurrentQueue[string]; Socket = $null }
}
Add-Type -TypeDefinition @"
using System; using System.Collections.Concurrent; using System.Net.WebSockets; using System.Text; using System.Threading; using System.Threading.Tasks;
public static class QaSocketPump {
    public static void Start(ClientWebSocket ws, ConcurrentQueue<string> queue) {
        Task.Run(async () => {
            var buf = new byte[65536];
            try {
                while (ws.State == WebSocketState.Open) {
                    var sb = new StringBuilder(); WebSocketReceiveResult r;
                    do { r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None); sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count)); } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    queue.Enqueue(sb.ToString());
                }
            } catch (Exception) { }
        });
    }
}
"@
function Open-Socket($s) {
    $ws = New-Object Net.WebSockets.ClientWebSocket
    $ws.ConnectAsync([Uri](($base -replace '^http', 'ws') + "/socket?api_key=$([Uri]::EscapeDataString($s.Token))&deviceId=nixie-qa-$($s.Device)"), [Threading.CancellationToken]::None).Wait()
    $s.Socket = $ws
    [QaSocketPump]::Start($ws, $s.Messages)
}
function Wait-Message($s, [string]$Command, [int]$Seconds = 15) {
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    while ([DateTime]::UtcNow -lt $until) {
        foreach ($m in $s.Messages.ToArray()) {
            $j = try { $m | ConvertFrom-Json } catch { $null }
            if ($j -and $j.MessageType -eq 'SyncPlayCommand' -and $j.Data.Command -eq $Command) { return $j.Data }
        }
        Start-Sleep -Milliseconds 100
    }
    $null
}
function Api($s, [string]$Path, [string]$Method = 'POST', $Body = $null) { Invoke-Qa $Version $Path $Method $Body -Token $s.Token -Device $s.Device }
$rows = New-Object System.Collections.ArrayList
function Row([string]$What, [bool]$Ok, [string]$Detail = '') { [void]$rows.Add([pscustomobject]@{ Check = $What; Result = $(if ($Ok) { 'PASS' } else { 'FAIL' }); Detail = $Detail }) }
$a = $null; $b = $null
try {
    $a = Sign-In 'qa-syncplay-a'; $b = Sign-In 'qa-syncplay-b'
    $movie = (Api $a "/Items?userId=$($a.UserId)&recursive=true&includeItemTypes=Movie&limit=1" 'GET').Json.Items | Select-Object -First 1
    Row 'a movie to play' ([bool]$movie)
    Open-Socket $a; Open-Socket $b
    $utc = Api $a '/GetUtcTime' 'GET'
    Row 'GetUtcTime answers with both times' ($utc.Status -eq 200 -and $utc.Json.RequestReceptionTime -and $utc.Json.ResponseTransmissionTime) "HTTP $($utc.Status)"
    $new = Api $a '/SyncPlay/New' 'POST' @{ GroupName = 'Nixie QA watch' }
    Row 'New group' ($new.Status -eq 204 -or $new.Status -eq 200) "HTTP $($new.Status)"
    $groups = (Api $b '/SyncPlay/List' 'GET').Json
    $gid = ($groups | Where-Object { $_.GroupName -eq 'Nixie QA watch' } | Select-Object -First 1).GroupId
    Row 'the second device sees the group' ([bool]$gid)
    $join = Api $b '/SyncPlay/Join' 'POST' @{ GroupId = $gid }
    Row 'Join' ($join.Status -in 200, 204) "HTTP $($join.Status)"
    $q = Api $a '/SyncPlay/SetNewQueue' 'POST' @{ PlayingQueue = @($movie.Id); PlayingItemPosition = 0; StartPositionTicks = 600000000 }
    Row 'SetNewQueue' ($q.Status -in 200, 204) "HTTP $($q.Status)"
    Start-Sleep -Milliseconds 800
    # a PlayQueue update names the playlist item both clients are to load
    $pq = $null
    foreach ($m in $a.Messages.ToArray()) { $j = try { $m | ConvertFrom-Json } catch { $null }; if ($j -and $j.MessageType -eq 'SyncPlayGroupUpdate' -and $j.Data.Type -eq 'PlayQueue') { $pq = $j.Data.Data } }
    Row 'the queue update has the playing item and its playlist item id' ([bool]($pq -and $pq.Playlist[0].ItemId -and $pq.Playlist[0].PlaylistItemId -and $pq.PlayingItemIndex -eq 0)) ''
    if (-not $pq) {
        $seen = foreach ($m in $a.Messages.ToArray()) { $j = try { $m | ConvertFrom-Json } catch { $null }; if ($j) { "$($j.MessageType)/$($j.Data.Type)" } }
        Row 'messages the first device saw' $false (($seen | Select-Object -Unique) -join ', ')
        throw 'no queue update: cannot go on'
    }
    $pli = $pq.Playlist[0].PlaylistItemId
    # Nixie reports its ping to the group (VideoPlayerViewModel.Watch.cs): without one, the server's start time was a minute ahead
    foreach ($s in @($a, $b)) { [void](Api $s '/SyncPlay/Ping' 'POST' @{ Ping = 20 }) }
    foreach ($s in @($a, $b)) { $rd = Api $s '/SyncPlay/Ready' 'POST' @{ When = [DateTime]::UtcNow.ToString('o'); PositionTicks = 600000000; IsPlaying = $true; PlaylistItemId = $pli }; Row "Ready from $($s.Device)" ($rd.Status -in 200, 204) "HTTP $($rd.Status) $($rd.Text)" }
    $ua = Wait-Message $a 'Unpause' 8; $ub = Wait-Message $b 'Unpause' 8
    $u = if ($ua) { $ua } else { $ub }
    Row 'a device gets Unpause once both are Ready' ([bool]$u) ''
    # On 10.11.11 with two sessions of ONE user, only the session whose Ready came first got the group's commands; the other
    # got the queue and the state update only. A second ordinary user (needs a password sign-in: not done here) would say
    # whether that is the server's rule for one user's two devices or a bug in how this script sends Ready.
    Row 'both devices get it (informational: see the note above)' ([bool]($ua -and $ub)) ''
    if ($u) {
        Row 'Unpause carries When, PositionTicks and EmittedAt' ([bool]($u.When -and $null -ne $u.PositionTicks -and $u.EmittedAt)) ''
        $when = [DateTimeOffset]::Parse($u.When); $emit = [DateTimeOffset]::Parse($u.EmittedAt)
        Row 'When is not before EmittedAt (a wait, not a past time)' ($when -ge $emit) ("{0:N0} ms" -f ($when - $emit).TotalMilliseconds)
        $nowUtc = [DateTimeOffset]::UtcNow
        Row 'When and EmittedAt against this PC clock (the server is local, so the clocks agree)' $true ("When is {0:N0} ms from now, EmittedAt {1:N0} ms ago" -f ($when - $nowUtc).TotalMilliseconds, ($nowUtc - $emit).TotalMilliseconds)
        Row 'the server times are ISO 8601 with a zone (read as UTC by Nixie)' ($u.When -match 'Z$|[+-]\d\d:\d\d$') "$($u.When)"
    }
    [void](Api $a '/SyncPlay/Pause' 'POST')
    $pa = Wait-Message $a 'Pause' 8; $pb = Wait-Message $b 'Pause' 8
    $pp = if ($pa) { $pa } else { $pb }
    Row 'Pause reaches a device with a position' ([bool]($pp -and $null -ne $pp.PositionTicks)) ''
    [void](Api $a '/SyncPlay/Seek' 'POST' @{ PositionTicks = 1200000000 })
    $sa = Wait-Message $a 'Seek' 8; $sb = Wait-Message $b 'Seek' 8
    $sk = if ($sa) { $sa } else { $sb }
    Row 'Seek reaches a device at the asked position' ([bool]($sk -and [long]$sk.PositionTicks -eq 1200000000)) ''
}
catch { Row 'stopped' $false $_.Exception.Message }
finally {
    foreach ($s in @($a, $b)) {
        if ($s) {
            try { [void](Api $s '/SyncPlay/Leave' 'POST') } catch {}
            try { if ($s.Socket) { $s.Socket.Dispose() } } catch {}
            try { [void](Api $s '/Sessions/Logout' 'POST') } catch {}
        }
    }
}
$rows | Format-Table -AutoSize | Out-String -Width 200
if ($rows | Where-Object Result -eq 'FAIL') { exit 1 }
