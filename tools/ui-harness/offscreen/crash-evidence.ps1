# Crash evidence (1.23.11): what Windows and .NET wrote down about a process of the harness's that ended in a crash.
# 1.23.10's package check lost a run to Nixie.exe ending 0xC0000005 just after the player was left, and nothing had kept the
# faulting module or a stack, so the cause could not be named.
#
# Three sources, none of which changes a machine-wide setting:
#   - the Application log's "Application Error" event (1000) for the process: faulting module, exception code, fault offset;
#   - the ".NET Runtime" events (1023, 1025, 1026) the crashing process wrote itself: the exception and its managed stack;
#   - a small dump by .NET's own createdump.exe (the package ships it), asked for with environment variables only this run's
#     processes get (Enable-HarnessCrashDumps). A fail-fast (0xC0000409, 0xC000027B) goes past .NET, so that kind leaves a
#     dump only where Windows Error Reporting's LocalDumps is set, which needs the machine's registry: the release workflow
#     sets it on its own throwaway runner when a run ticks crash_dumps (.github\workflows\release.yml, which names the
#     folder in NIXIE_CRASH_DUMPS), never on a PC. No script here writes the registry.
# Reading the Application log needs no administrator.

# an exit code as Windows shows it (0xC0000005), from the signed number .NET's Process.ExitCode gives
function Format-ExitCode($Code) {
    if ($null -eq $Code) { return 'not read' }
    '0x{0:X8}' -f [BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$Code), 0)
}

# an exit code only a crash leaves: an NTSTATUS error (0xC0000005 access violation, 0xC0000409 fail-fast, 0xC000027B stowed
# exception), .NET's unhandled exception (0xE0434352) or an HRESULT failure (0x80131623 FailFast)
function Test-CrashExitCode($Code) {
    if ($null -eq $Code) { return $false }
    [BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$Code), 0) -ge 0x80000000L
}

# The evidence in $Events (objects with Id, ProviderName, ProcessId, TimeCreated, Message: Get-WinEvent's, or a test's) for
# the process $ProcessId. An Application Error event names the faulting process in its text; a .NET Runtime event (1023,
# 1025, 1026 only) was written by the crashing process, so the event's own ProcessId is the one. Events of any other process
# are left out: another copy of the same program may crash beside the run, and Windows gives a finished process's id to the
# next program that starts. So an id alone is not enough where more is known:
#   -Name     the program's file name (Nixie.exe): the event must name it (Faulting application name / Application);
#   -Created  when the process started (a FILETIME, UTC): an Application Error event must give that start time, to the
#             second, and a .NET Runtime event must be no older than it.
function ConvertFrom-CrashEvents($Events, [int]$ProcessId, [string]$Name, [long]$Created = 0) {
    $hex = '0x{0:x}' -f $ProcessId
    $named = if ($Name) { [regex]::Escape($Name) } else { $null }
    $fault = $null; $runtime = @()
    foreach ($e in @($Events)) {
        $text = [string]$e.Message
        if ([string]$e.ProviderName -eq 'Application Error' -and [int]$e.Id -eq 1000) {
            if ($fault -or $text -notmatch "(?im)^Faulting process id:\s*$hex\s*$") { continue }
            if ($named -and $text -notmatch "(?im)^Faulting application name:\s*$named\s*,") { continue }
            if ($Created -and $text -match '(?im)^Faulting application start time:\s*0x([0-9a-f]+)\s*$') {
                if ([Math]::Abs([Convert]::ToInt64($Matches[1], 16) - $Created) -gt 10000000) { continue }
            }
            $fault = $e
        }
        elseif ([string]$e.ProviderName -eq '.NET Runtime' -and [int]$e.Id -in 1023, 1025, 1026 -and [int]$e.ProcessId -eq $ProcessId) {
            if ($named -and $text -notmatch "(?im)^Application:\s*$named\s*$") { continue }
            if ($Created -and ([datetime]$e.TimeCreated).ToUniversalTime().ToFileTimeUtc() -lt $Created - 10000000) { continue }
            $runtime += $e
        }
    }
    $field = {
        param([string]$Pattern)
        if ($fault -and ([string]$fault.Message) -match $Pattern) { $Matches[1].Trim() } else { $null }
    }
    $stack = @()
    foreach ($e in $runtime) {
        $stack += @(([string]$e.Message -split "`r?`n") | Where-Object { $_ -match '^\s+at ' } | ForEach-Object { $_.Trim() })
    }
    [pscustomobject]@{
        ProcessId = $ProcessId
        Found     = [bool]$fault -or $runtime.Count -gt 0
        Module    = & $field '(?im)^Faulting module name:\s*([^,\r\n]+)'
        Code      = & $field '(?im)^Exception code:\s*(\S+)'
        Offset    = & $field '(?im)^Fault offset:\s*(\S+)'
        Exception = $(foreach ($e in $runtime) { if (([string]$e.Message) -match '(?im)^Exception Info:\s*(.+)$') { $Matches[1].Trim(); break } })
        Stack     = @($stack)
        Events    = @(@($fault) + $runtime | Where-Object { $_ })
    }
}

# The processes of a run ($Procs: tools\release\proc_audit.py's records, with pid, image, commandLine and created as a
# FILETIME) that ended in a crash: Windows Error Reporting's WerFault.exe was started for one (-p <pid>), or $Events hold an
# Application Error or .NET Runtime event of its. Each with its name, when Windows Error Reporting took it (UTC; that is
# when it faulted, the process itself stays for seconds more) and the events' evidence. A process ended on purpose has neither.
function Find-CrashedProcesses($Procs, $Events) {
    $taken = @{}; $takenAt = @{}
    foreach ($p in @($Procs)) {
        if ([IO.Path]::GetFileName("$($p.image)") -ieq 'WerFault.exe' -and "$($p.commandLine)" -match '(?:^|\s)-p\s+(\d+)') {
            $takenAt[[int]$Matches[1]] = [long]$p.created
            $taken[[int]$Matches[1]] = [DateTime]::FromFileTimeUtc([long]$p.created).ToString('HH:mm:ss.fff') + ' UTC'
        }
    }
    foreach ($p in @($Procs)) {
        $id = [int]$p.pid
        if ([IO.Path]::GetFileName("$($p.image)") -ieq 'WerFault.exe') { continue }
        $name = [IO.Path]::GetFileName("$($p.image)")
        $created = [long]$p.created
        $evidence = ConvertFrom-CrashEvents $Events $id $name $created
        # Windows Error Reporting was started for this process only if it started after it (the id may have been another's before)
        $wasTaken = $taken.ContainsKey($id) -and $takenAt[$id] -ge $created
        if (-not $wasTaken -and -not $evidence.Found) { continue }
        [pscustomobject]@{ Id = $id; Name = $name; Created = $created; TakenAt = $(if ($wasTaken) { $taken[$id] }); Evidence = $evidence }
    }
}

# Reads the Application log for $ProcessId's crash since $Since. Windows writes the event a moment after the process is gone
# (Windows Error Reporting holds it first), so this asks again for up to $WaitSeconds until the Application Error event is in.
function Get-CrashEvidence([int]$ProcessId, [datetime]$Since, [double]$WaitSeconds = 10, [string]$Name, [long]$Created = 0) {
    $until = (Get-Date).AddSeconds($WaitSeconds)
    do {
        $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error', '.NET Runtime'; StartTime = $Since.AddSeconds(-2) } -ErrorAction SilentlyContinue)
        $evidence = ConvertFrom-CrashEvents $events $ProcessId $Name $Created
        if ($evidence.Module) { break }
        if ((Get-Date) -lt $until) { Start-Sleep -Milliseconds 500 }
    } while ((Get-Date) -lt $until)
    $evidence
}

# one line for a check's detail: module, code and offset, and where the managed stack starts
function Format-CrashSummary($Evidence) {
    if (-not $Evidence.Found) { return "no Application Error or .NET Runtime event for process $($Evidence.ProcessId) in the Application log" }
    $parts = @()
    if ($Evidence.Module) { $parts += "faulting module $($Evidence.Module), exception code $($Evidence.Code), fault offset $($Evidence.Offset)" }
    else { $parts += 'no Application Error event (module and offset unknown)' }
    if ($Evidence.Exception) { $parts += $Evidence.Exception.Substring(0, [Math]::Min(120, $Evidence.Exception.Length)) }
    $frames = @($Evidence.Stack | Where-Object { $_ -notmatch '^at System\.Runtime\.EH\.' } | Select-Object -First 3)
    if ($frames) { $parts += 'stack: ' + (($frames | ForEach-Object { $f = $_ -replace '[\[(].*$', ''; $f.Substring(0, [Math]::Min(100, $f.Length)) }) -join ' < ') }
    else { $parts += 'no .NET stack (the fault was outside managed code, or a fail-fast)' }
    $parts -join '; '
}

# Asks .NET, for the processes this one starts from now on, to write a small dump (thread stacks and the module list, no
# heap) into $Folder when one of them ends in an unhandled exception or a fatal error. Environment variables only: nothing
# outside this process tree is changed, and it needs no administrator. Returns the folder.
function Enable-HarnessCrashDumps([string]$Folder) {
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $env:DOTNET_DbgEnableMiniDump = '1'
    $env:DOTNET_DbgMiniDumpType = '1'
    $env:DOTNET_DbgMiniDumpName = Join-Path $Folder '%e.%p.dotnet.dmp'
    $Folder
}

# the dumps of process $ProcessId in $Folders: .NET's (<exe>.<pid>.dotnet.dmp) and Windows Error Reporting's (<exe>.<pid>.dmp)
function Find-CrashDumps([int]$ProcessId, [string[]]$Folders) {
    foreach ($folder in @($Folders | Where-Object { $_ -and (Test-Path -LiteralPath $_) })) {
        Get-ChildItem -LiteralPath $folder -Filter "*.$ProcessId.*dmp" -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }
    }
}

# Reads the evidence for $ProcessId (which ended with $ExitCode), appends it to $File (crash.txt) with the events' full text and
# any dump found, and returns the one-line summary. Never throws: evidence that can't be read says so in the summary.
function Save-CrashEvidence([int]$ProcessId, [datetime]$Since, $ExitCode, [string]$File, [string]$What = 'the app', [string[]]$DumpFolders = @(), [double]$WaitSeconds = 10, [string]$Name, [long]$Created = 0) {
    try {
        $evidence = Get-CrashEvidence $ProcessId $Since $WaitSeconds $Name $Created
        $dumps = @(Find-CrashDumps $ProcessId $DumpFolders)
        $summary = Format-CrashSummary $evidence
        if ($dumps) { $summary += "; dump: $(($dumps | ForEach-Object { Split-Path -Leaf $_ }) -join ', ')" }
        $lines = @("=== $What, process $ProcessId, exit code $(Format-ExitCode $ExitCode), read $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss')) UTC", $summary)
        foreach ($d in $dumps) { $lines += "dump: $d" }
        foreach ($e in $evidence.Events) {
            $lines += ''
            $lines += "--- $($e.ProviderName) $($e.Id), $(([datetime]$e.TimeCreated).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss.fff')) UTC"
            $lines += ([string]$e.Message).TrimEnd()
        }
        $lines += ''
        New-Item -ItemType Directory -Force (Split-Path -Parent $File) | Out-Null
        Add-Content -LiteralPath $File -Value $lines -Encoding utf8
        "$summary ($(Split-Path -Leaf $File))"
    }
    catch { "the crash evidence could not be read: $($_.Exception.Message)" }
}
