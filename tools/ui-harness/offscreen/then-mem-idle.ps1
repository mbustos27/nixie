# Nixie 1.16 (optimization): idle memory per process. Samples Nixie.exe and every process under it (the Python backend,
# mpv, WebView2 or any other child) at the moments in NIXIE_MEM_AT (seconds after this script starts; default
# 0,30,60,180), once Home (or the page the steps ended on) is up, and writes mem-idle.json and a table to the log.
# Per process: Private working set (Task Manager's "Memory" column), Working set (its "Working set" column) and Private
# bytes (commit). Counts only: process names and numbers, no paths, no titles, no addresses.
#   $env:NIXIE_FAKE_PROFILE='silo-native'; $env:NIXIE_LAYOUT='DriveIn'
#   run-offscreen.ps1 -DataDir <scratch>\data -Out <scratch>\run -Python $py -Script home -NoA11y -Then offscreen\then-mem-idle.ps1
# Dot-sourced by drive.ps1: every name here starts with mi.

$miAt = if ($env:NIXIE_MEM_AT) { @($env:NIXIE_MEM_AT -split ',' | ForEach-Object { [double]$_ }) } else { @(0, 30, 60, 180) }

$miStart = (Get-Process -Id $script:ui.Id).StartTime
function Mi-Snapshot {
    $all = @(Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId, Name, CreationDate)
    $perf = @{}
    foreach ($p in (Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -ErrorAction SilentlyContinue)) { $perf[[int]$p.IDProcess] = $p }
    $ids = New-Object System.Collections.Generic.HashSet[int]
    [void]$ids.Add([int]$script:ui.Id)
    $grew = $true
    while ($grew) {
        $grew = $false
        foreach ($p in $all) {
            # a child starts after its parent: a dead parent's pid reused by a stranger never links a process in
            if ($p.ProcessId -ne $script:ui.Id -and $p.CreationDate -ge $miStart -and $ids.Contains([int]$p.ParentProcessId) -and $ids.Add([int]$p.ProcessId)) { $grew = $true }
        }
    }
    $rows = @()
    foreach ($p in $all) {
        if (-not $ids.Contains([int]$p.ProcessId)) { continue }
        $pp = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
        if (-not $pp) { continue }
        $f = $perf[[int]$p.ProcessId]
        $rows += [ordered]@{
            pid = [int]$p.ProcessId; name = $p.Name
            privateWorkingSetMB = if ($f) { [Math]::Round($f.WorkingSetPrivate / 1MB, 1) } else { $null }
            workingSetMB = [Math]::Round($pp.WorkingSet64 / 1MB, 1)
            privateBytesMB = [Math]::Round($pp.PrivateMemorySize64 / 1MB, 1)
            handles = $pp.HandleCount; threads = $pp.Threads.Count
        }
    }
    $rows
}

$miRuns = @()
$miWatch = [Diagnostics.Stopwatch]::StartNew()
foreach ($miT in $miAt) {
    while ($miWatch.Elapsed.TotalSeconds -lt $miT) { Start-Sleep -Milliseconds 250 }
    $miRows = Mi-Snapshot
    $miTotal = [Math]::Round((($miRows | ForEach-Object { $_.privateWorkingSetMB } | Measure-Object -Sum).Sum), 1)
    $miTotalWs = [Math]::Round((($miRows | ForEach-Object { $_.workingSetMB } | Measure-Object -Sum).Sum), 1)
    $miRuns += [ordered]@{ atSeconds = $miT; totalPrivateWorkingSetMB = $miTotal; totalWorkingSetMB = $miTotalWs; processes = $miRows }
    Say "mem at +${miT}s: total private WS $miTotal MB, total WS $miTotalWs MB"
    foreach ($r in $miRows) { Say ("  {0,-22} pid {1,-6} privWS {2,8} MB  WS {3,8} MB  commit {4,8} MB  handles {5,5}  threads {6,3}" -f $r.name, $r.pid, $r.privateWorkingSetMB, $r.workingSetMB, $r.privateBytesMB, $r.handles, $r.threads) }
    if ($miT -eq $miAt[0]) { Shot 'mem-idle' }
}
$miRuns | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $Out 'mem-idle.json') -Encoding utf8
Check 'mem-idle: sampled the Nixie process tree' ($miRuns.Count -ge 1 -and @($miRuns[0].processes).Count -ge 1) "$($miRuns.Count) samples"
