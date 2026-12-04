# Nixie 1.11 (S8): checks\silo111-common.ps1 decides as it should, with drive.ps1's helpers stubbed (no app, no harness run, no
# server): Test-SiloZeroCompat, S111-SignedInAt and S111-KeptSession.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\gate\tests\test-silo111-common.ps1      (exit 0: every case passed)
# ASCII only.
$ErrorActionPreference = 'Stop'
$script:failed = 0
function T([string]$Name, [bool]$Ok, [string]$Detail = '') {
    if ($Ok) { Write-Host "PASS $Name" } else { Write-Host "FAIL $Name $Detail"; $script:failed++ }
}

# drive.ps1's helpers, as the checks see them; the fake's counter as a list of the requests it counted (kind, arrival time)
$script:checks = New-Object System.Collections.Generic.List[object]
function Check([string]$Name, [bool]$Ok, [string]$Detail = '') { $script:checks.Add([pscustomobject]@{ Name = $Name; Ok = $Ok; Detail = $Detail }) }
function Say([string]$Text) { }
$script:counted = @()
$script:log = @()
function Invoke-Server([string]$Path, [string]$Method = 'GET', $Body = $null) {
    if ($Path -notmatch '^/__harness/silo-compat(\?since=([\d.]+))?$') { throw "unexpected $Path" }
    $all = @($script:counted)
    $out = [ordered]@{ layer = @($all | Where-Object { $_.kind -eq 'layer' }).Count; probe = @($all | Where-Object { $_.kind -eq 'probe' }).Count
        handoff = @($all | Where-Object { $_.kind -eq 'handoff' }).Count; first = @($all | Select-Object -First 20)
    }
    if ($Matches[2]) {
        $since = [double]::Parse($Matches[2], [Globalization.CultureInfo]::InvariantCulture)
        $late = @($all | Where-Object { $_.t -ge $since })
        $out.since = [pscustomobject]@{ t = $since; layer = @($late | Where-Object { $_.kind -eq 'layer' }).Count
            probe = @($late | Where-Object { $_.kind -eq 'probe' }).Count; handoff = @($late | Where-Object { $_.kind -eq 'handoff' }).Count
        }
    }
    [pscustomobject]$out
}
function Get-Requests([double]$Since = 0) { @($script:log | Where-Object { $_.t -ge $Since }) }
function C([string]$Kind, [double]$T, [string]$Path = '/System/Info/Public') { [pscustomobject]@{ kind = $Kind; t = $T; method = 'GET'; path = $Path; status = 200 } }

$env:GATE_ID = 'silo111-test'
. (Join-Path $PSScriptRoot '..\checks\silo111-common.ps1')

function Run-Case($Counted, [double]$SignedInAt) {
    $script:checks.Clear()
    $script:counted = @($Counted)
    [void](Test-SiloZeroCompat 'case' $SignedInAt)
    $script:checks[0]
}

# --- Test-SiloZeroCompat
$r = Run-Case @() 5
T 'nothing counted: passes, named "<id> [<case>]: ..."' ($r.Ok -and $r.Name -like 'silo111-test `[case`]: no Jellyfin-layer request*') $r.Name
$r = Run-Case @(C 'layer' 1 '/Users/{id}/Items') 5
T 'one layer request, even before the sign-in: fails, and names it' (-not $r.Ok -and $r.Detail -like '*layer 1*GET /Users/{id}/Items*') $r.Detail
$r = Run-Case @(C 'handoff' 9 '/api/v2/compat/connect-info') 5
T 'a handoff call (compat/connect-info): fails' (-not $r.Ok -and $r.Detail -like '*handoff calls 1*') $r.Detail
$r = Run-Case @(C 'probe' 3) 5
T 'a Jellyfin path asked of Silo''s own address before the sign-in (telling the address apart): passes' ($r.Ok) $r.Detail
$r = Run-Case @(C 'probe' 6) 5
T 'the same after the sign-in, by its arrival time: fails' (-not $r.Ok -and $r.Detail -like '*after the sign-in 1*') $r.Detail
$script:s1aSignedInAt = 8
$r = Run-Case @(C 'probe' 9) 0
T 'without -SignedInAt, the Before''s sign-in time is used' (-not $r.Ok) $r.Detail
$script:s1aSignedInAt = 0

# --- S111-SignedInAt: the app's own native sign-in answered 200, after Add server
$script:log = @(
    [pscustomobject]@{ t = 1.0; status = 200; report = [pscustomobject]@{ signin = 'login' }; ua = 'old run' },
    [pscustomobject]@{ t = 4.0; status = 401; report = [pscustomobject]@{ problem = 'invalid_token' }; ua = '' },
    [pscustomobject]@{ t = 5.0; status = 200; report = [pscustomobject]@{ signin = 'login' }; ua = 'Mozilla/5.0 (Windows NT; Windows NT 10.0; en-US) WindowsPowerShell/5.1' },
    [pscustomobject]@{ t = 6.5; status = 200; report = [pscustomobject]@{ signin = 'device' }; ua = '' },
    [pscustomobject]@{ t = 7.0; status = 200; report = $null; ua = '' })
T 'S111-SignedInAt: the first 200 sign-in after Add server, the harness''s own and a refused one left out' ((S111-SignedInAt 2) -eq 6.5) "$(S111-SignedInAt 2)"
T 'S111-SignedInAt: 0 when the app never signed in' ((S111-SignedInAt 8) -eq 0)

# --- S111-KeptSession: 1.10's DPAPI check, and no token in the clear in either case
$dir = Join-Path ([IO.Path]::GetTempPath()) ('s111-kept-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $dir | Out-Null
try {
    $dpapiBlob = [Convert]::ToBase64String([byte[]](1, 0, 0, 0, 0xD0, 0x8C, 0x9D, 0xDF, 1, 2, 3))
    $clearBlob = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('{"x":1}'))
    $cases = @(
        @{ Name = 'a DPAPI blob, no token in the clear: kept'; Json = '{"Servers":[{"Users":[{"Name":"u","Silo":"' + $dpapiBlob + '"}]}]}'; Dpapi = $true; Clear = $false },
        @{ Name = 'a blob in the clear (JSON): not DPAPI'; Json = '{"Servers":[{"Users":[{"Name":"u","Silo":"' + $clearBlob + '"}]}]}'; Dpapi = $false; Clear = $false },
        @{ Name = 'SiloKept''s PascalCase AccessToken in the clear: caught'; Json = '{"Servers":[{"Users":[{"Name":"u","Silo":"' + $dpapiBlob + '"}]}],"SiloKept":{"AccessToken":"x"}}'; Dpapi = $true; Clear = $true },
        @{ Name = 'RefreshToken in the clear: caught'; Json = '{"Servers":[],"RefreshToken":"x"}'; Dpapi = $false; Clear = $true },
        @{ Name = 'no settings file: nothing kept'; Json = $null; Dpapi = $false; Clear = $false })
    foreach ($c in $cases) {
        $f = Join-Path $dir 'LocalSettings.json'
        if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force }
        if ($null -ne $c.Json) { [IO.File]::WriteAllText($f, $c.Json) }
        $k = S111-KeptSession $f
        T "S111-KeptSession: $($c.Name)" ($k.Dpapi -eq $c.Dpapi -and $k.Clear -eq $c.Clear) "dpapi $($k.Dpapi), clear $($k.Clear)"
    }
}
finally { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }

# --- 8-silo111-native.ps1's Sx-Leave (lifted from the script, its helpers stubbed): the stop must carry its own sample
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot '..\checks\8-silo111-native.ps1'), [ref]$null, [ref]$null)
$leave = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Sx-Leave' }, $true)
. ([scriptblock]::Create($leave.Extent.Text))
function Key([int]$Vk) { }
function Get-Epoch { 100.0 }
function Start-Sleep([int]$Seconds) { }
function Wait-Until([scriptblock]$Block, [int]$Seconds, [int]$PollMs) { & $Block }
$sxCase = 'play'
$script:reports = @()
function S111-Reports([string]$Kind, [double]$Since = 0) { @($script:reports | Where-Object { $_.kind -eq $Kind -and $_.t -ge $Since }) }
function Run-Leave($Reports) { $script:checks.Clear(); $script:reports = $Reports; Sx-Leave 0 's1'; $script:checks[0] }
$prog = [pscustomobject]@{ kind = 'NativeProgress'; play_session = 's1'; position = 400000000; t = 90 }
$r = Run-Leave @($prog, [pscustomobject]@{ kind = 'NativeStop'; play_session = 's1'; position = 430000000; sample = [pscustomobject]@{ sequence = 9; position = 430000000 }; t = 101 })
T 'Sx-Leave: a stop with its own sample 3 s past the last progress: passes' ($r.Ok) $r.Detail
$r = Run-Leave @($prog, [pscustomobject]@{ kind = 'NativeStop'; play_session = 's1'; position = 400000000; sample = $null; t = 101 })
T 'Sx-Leave: a stop that carried no sample (the receipt only repeats the progress): fails' (-not $r.Ok -and $r.Detail -like '*none (a stop must carry one)*') $r.Detail
$r = Run-Leave @($prog, [pscustomobject]@{ kind = 'NativeStop'; play_session = 's1'; position = 100000000; sample = [pscustomobject]@{ sequence = 9; position = 100000000 }; t = 101 })
T 'Sx-Leave: a stop 30 s before the last progress: fails' (-not $r.Ok) $r.Detail

if ($script:failed) { Write-Host "$($script:failed) failed"; exit 1 }
Write-Host 'all passed'
exit 0
