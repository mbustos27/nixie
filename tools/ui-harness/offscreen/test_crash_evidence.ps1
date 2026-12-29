<#
  Tests crash-evidence.ps1: what the harness keeps when a process of its own ends in a crash.

    powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-harness\offscreen\test_crash_evidence.ps1 -Out <scratch folder>

  - From written-down events (no process started): the right process's events are picked, another process's are left out,
    and module, code, offset and the managed stack are read.
  - Live (left out with -NoLive): a throwaway Windows PowerShell, started here and held by its handle, ends itself with an
    access violation in native code (a write to address 8). crash.txt must then name the faulting module, the exception code
    0xc0000005 and the fault offset from the Application log. Nothing else is started or ended; run it off-screen
    (tools\backend-bench\hidden_run.py), as every harness run is.

  Prints PASS/FAIL per test; exit code 1 when any failed.
#>
param([string]$Out = (Join-Path $env:TEMP "nixie-crash-evidence-$PID"), [switch]$NoLive)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'crash-evidence.ps1')
$script:failed = 0
function Test([string]$Name, [bool]$Ok, [string]$Detail = '') {
    if (-not $Ok) { $script:failed++ }
    Write-Host ("{0} {1}{2}" -f $(if ($Ok) { 'PASS' } else { 'FAIL' }), $Name, $(if ($Detail) { ": $Detail" }))
}

# --- exit codes ---------------------------------------------------------------------------------------------------------
Test 'an access violation''s exit code reads 0xC0000005' ((Format-ExitCode -1073741819) -eq '0xC0000005') (Format-ExitCode -1073741819)
Test 'crash exit codes: an access violation, a fail-fast, a stowed exception, .NET''s unhandled exception, FailFast' `
    ((Test-CrashExitCode -1073741819) -and (Test-CrashExitCode -1073740791) -and (Test-CrashExitCode -1073741189) -and (Test-CrashExitCode -532462766) -and (Test-CrashExitCode -2146232797))
Test 'not crash exit codes: 0, 1 (ended by the harness), 3, none' (-not (Test-CrashExitCode 0) -and -not (Test-CrashExitCode 1) -and -not (Test-CrashExitCode 3) -and -not (Test-CrashExitCode $null))

# --- written-down events ------------------------------------------------------------------------------------------------
function New-Event([string]$Provider, [int]$Id, [int]$ProcessId, [string]$Message) {
    [pscustomobject]@{ ProviderName = $Provider; Id = $Id; ProcessId = $ProcessId; TimeCreated = [datetime]'2026-01-02 03:04:05'; Message = $Message }
}
$faultText = "Faulting application name: Example.exe, version: 1.0.0.0, time stamp: 0x00000000`r`nFaulting module name: Example.Native.dll, version: 3.1.2.0, time stamp: 0x11111111`r`nException code: 0xc0000005`r`nFault offset: 0x000000000012abcd`r`nFaulting process id: {0}`r`nFaulting application start time: 0x1DC0000000000000`r`nFaulting application path: X:\example\Example.exe`r`nFaulting module path: X:\example\Example.Native.dll"
$runtimeText = "Application: Example.exe`r`nCoreCLR Version: 10.0.0.0`r`n.NET Version: 10.0.0`r`nDescription: The process was terminated due to an unhandled exception.`r`nException Info: System.AccessViolationException: Attempted to read or write protected memory.`r`nStack:`r`n   at System.Runtime.EH.DispatchEx(System.Runtime.StackFrameIterator ByRef)`r`n   at Example.Player.Hide(IntPtr)`r`n   at Example.Page.OnNavigatedFrom()"
$events = @(
    (New-Event 'Application Error' 1000 900 ($faultText -f '0x1e61' -replace 'Example\.Native\.dll', 'Other.dll')),   # another process (7777 = 0x1e61)
    (New-Event '.NET Runtime' 1026 7777 ($runtimeText -replace 'Example\.Player\.Hide', 'Other.Method')),
    (New-Event 'Application Error' 1000 901 ($faultText -f '0x4d2')),                                                 # ours (1234 = 0x4d2); written by Windows Error Reporting's process
    (New-Event '.NET Runtime' 1026 1234 $runtimeText),
    (New-Event 'Application Error' 1000 902 ($faultText -f '0x4d20' -replace 'Example\.Native\.dll', 'Longer.dll'))   # a pid that only starts with ours
)
$e = ConvertFrom-CrashEvents $events 1234
Test 'events: the faulting module, code and offset are the process''s own' ($e.Found -and $e.Module -eq 'Example.Native.dll' -and $e.Code -eq '0xc0000005' -and $e.Offset -eq '0x000000000012abcd') "$($e.Module) $($e.Code) $($e.Offset)"
Test 'events: the .NET stack is the process''s own, in order' ($e.Stack.Count -eq 3 -and $e.Stack[1] -eq 'at Example.Player.Hide(IntPtr)' -and $e.Exception -like 'System.AccessViolationException*') ($e.Stack -join ' | ')
$summary = Format-CrashSummary $e
Test 'summary: module, code, offset and the first frames that are the app''s' ($summary -match 'faulting module Example\.Native\.dll, exception code 0xc0000005, fault offset 0x000000000012abcd' -and $summary -match 'stack: at Example\.Player\.Hide < at Example\.Page\.OnNavigatedFrom' -and $summary -notmatch 'EH\.DispatchEx') $summary
$none = ConvertFrom-CrashEvents $events 4321
Test 'events: a process with no event has no evidence, and the summary says so' (-not $none.Found -and -not $none.Module -and (Format-CrashSummary $none) -match 'no Application Error or \.NET Runtime event for process 4321') (Format-CrashSummary $none)
$native = ConvertFrom-CrashEvents @($events[2]) 1234
Test 'summary: a fault with no .NET event says there is no .NET stack' ((Format-CrashSummary $native) -match 'faulting module Example\.Native\.dll.*no \.NET stack') (Format-CrashSummary $native)

# --- a run's processes (proc_audit.py's records) ----------------------------------------------------------------------------
$ft = ([datetime]'2026-01-02 03:04:05.250Z').ToUniversalTime().ToFileTimeUtc()
$procs = @(
    [pscustomobject]@{ pid = 1234; image = 'X:\pkg\app\Example.exe'; commandLine = 'Example.exe --data-dir d'; created = $ft - 100000000 },
    [pscustomobject]@{ pid = 50; image = 'X:\pkg\app\backend\helper.exe'; commandLine = 'helper.exe'; created = $ft - 90000000 },
    [pscustomobject]@{ pid = 60; image = 'X:\Windows\System32\WerFault.exe'; commandLine = 'X:\Windows\system32\WerFault.exe -u -p 1234 -s 2044'; created = $ft }
)
$crashed = @(Find-CrashedProcesses $procs @())
Test 'a run: the process Windows Error Reporting was started for is a crash, dated by that start, before any event is in' ($crashed.Count -eq 1 -and $crashed[0].Id -eq 1234 -and $crashed[0].Name -eq 'Example.exe' -and $crashed[0].TakenAt -eq '03:04:05.250 UTC' -and -not $crashed[0].Evidence.Found) "$($crashed.Count): $($crashed[0].Name)#$($crashed[0].Id) at $($crashed[0].TakenAt)"
$crashed = @(Find-CrashedProcesses @($procs[0], $procs[1]) $events)
Test 'a run: a process with an event of its own is a crash without Windows Error Reporting seen' ($crashed.Count -eq 1 -and $crashed[0].Id -eq 1234 -and -not $crashed[0].TakenAt -and $crashed[0].Evidence.Module -eq 'Example.Native.dll') "$($crashed.Count)"
$crashed = @(Find-CrashedProcesses @($procs[0], $procs[1]) @($events[0], $events[1], $events[4]))
Test 'a run: processes ended on purpose, beside other programs'' crashes, are no crash' ($crashed.Count -eq 0) "$($crashed.Count)"

# --- dumps ------------------------------------------------------------------------------------------------------------
New-Item -ItemType Directory -Force $Out | Out-Null
$dumpDir = Join-Path $Out 'dumps'
if (Test-Path $dumpDir) { Remove-Item -Recurse -Force $dumpDir }
$kept = @{ a = $env:DOTNET_DbgEnableMiniDump; b = $env:DOTNET_DbgMiniDumpType; c = $env:DOTNET_DbgMiniDumpName }
try {
    [void](Enable-HarnessCrashDumps $dumpDir)
    Test 'dumps: .NET is asked for a small dump, named by program and process, in the run''s own folder' ($env:DOTNET_DbgEnableMiniDump -eq '1' -and $env:DOTNET_DbgMiniDumpType -eq '1' -and $env:DOTNET_DbgMiniDumpName -eq (Join-Path $dumpDir '%e.%p.dotnet.dmp') -and (Test-Path $dumpDir)) $env:DOTNET_DbgMiniDumpName
}
finally { $env:DOTNET_DbgEnableMiniDump = $kept.a; $env:DOTNET_DbgMiniDumpType = $kept.b; $env:DOTNET_DbgMiniDumpName = $kept.c }
foreach ($n in 'Example.1234.dotnet.dmp', 'Example.exe.1234.dmp', 'Example.exe.12345.dmp', 'Example.123.dotnet.dmp') { [IO.File]::WriteAllText((Join-Path $dumpDir $n), 'x') }
$found = @(Find-CrashDumps 1234 @($dumpDir, (Join-Path $Out 'no-such-folder')) | ForEach-Object { Split-Path -Leaf $_ } | Sort-Object)
Test 'dumps: only the process''s own are found (.NET''s and Windows Error Reporting''s)' (($found -join ',') -eq 'Example.1234.dotnet.dmp,Example.exe.1234.dmp') ($found -join ',')

# --- live: a throwaway process that ends in an access violation -------------------------------------------------------------
if (-not $NoLive) {
    $crashFile = Join-Path $Out 'crash.txt'
    if (Test-Path $crashFile) { Remove-Item $crashFile }
    $ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    # a write to address 8 inside kernel32's RtlMoveMemory: a fault in native code, which .NET never hands to a catch
    $crasher = 'Add-Type -Namespace T -Name N -MemberDefinition ''[DllImport("kernel32.dll")] public static extern void RtlMoveMemory(IntPtr d, byte[] s, IntPtr n);''; [T.N]::RtlMoveMemory([IntPtr]8, (New-Object byte[] 4), [IntPtr]4)'
    $since = Get-Date
    $p = Start-Process -FilePath $ps -ArgumentList @('-NoProfile', '-NonInteractive', '-EncodedCommand', [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($crasher))) -PassThru -WindowStyle Hidden
    $null = $p.Handle   # held: the exit code is read through it, and nothing is ever ended by pid
    $exited = $p.WaitForExit(120000)
    $code = if ($exited) { $p.ExitCode } else { $null }
    Test 'live: the throwaway process ended by itself with an access violation' ($exited -and (Format-ExitCode $code) -eq '0xC0000005') "exit code $(Format-ExitCode $code)"
    if ($exited) {
        $said = Save-CrashEvidence $p.Id $since $code $crashFile 'the throwaway process' -WaitSeconds 60
        $text = if (Test-Path $crashFile) { Get-Content -LiteralPath $crashFile -Raw } else { '' }
        Test 'live: the summary names the faulting module, the access violation and the offset' ($said -match 'faulting module \S+\.(dll|exe), exception code 0xc0000005, fault offset 0x[0-9a-f]+') $said
        Test 'live: crash.txt has the process, its exit code and the Application Error event''s text' ($text -match "process $($p.Id), exit code 0xC0000005" -and $text -match '--- Application Error 1000' -and $text -match '(?m)^Faulting module name: \S+' -and $text -match '(?m)^Fault offset: 0x') "$crashFile ($($text.Length) characters)"
    }
    else { Test 'live: crash.txt' $false 'the throwaway process did not end within 120 s; it is left alone (it ends with this script''s job off-screen)' }
    $p.Dispose()
}

Write-Host ("{0}" -f $(if ($script:failed) { "$($script:failed) FAILED" } else { 'all passed' }))
if ($script:failed) { exit 1 }
