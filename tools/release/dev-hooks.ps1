<#
  Nixie 1.12.2: the dev-build-only hooks a release package must not carry, looked for in an assembly's bytes (dot-source it):

    Find-DevHookTraces <Nixie.dll>   the names found (each as "<name> (<encoding>)"); none for a release build

  Today: the off-screen harness's simulated monitor (ui\FluentFin\Services\HarnessMonitor.cs), which FluentFin.csproj leaves out
  of a FluentFinMpvRelease build: its variable NIXIE_HARNESS_WORKAREA (a string literal: UTF-16 in the assembly) and its type
  name HarnessMonitor (UTF-8 in the metadata). verify-package.ps1 checks the package's app\Nixie.dll with it; a Debug build's
  Nixie.dll has both (the check's own proof, ui\FluentFin.Tests\HarnessMonitorTests.cs).
#>

$DevHookNames = @('NIXIE_HARNESS_WORKAREA', 'HarnessMonitor')

function Find-DevHookTraces([string]$Dll, [string[]]$Names = $DevHookNames) {
    if (-not (Test-Path -LiteralPath $Dll)) { throw "Find-DevHookTraces: no file at $Dll" }
    # each byte as one character (ISO-8859-1), so a byte sequence is found as a string
    $latin = [Text.Encoding]::GetEncoding(28591)
    $text = $latin.GetString([IO.File]::ReadAllBytes($Dll))
    foreach ($n in $Names) {
        foreach ($enc in @(@('UTF-8', [Text.Encoding]::UTF8), @('UTF-16', [Text.Encoding]::Unicode))) {
            if ($text.IndexOf($latin.GetString($enc[1].GetBytes($n)), [StringComparison]::Ordinal) -ge 0) { "$n ($($enc[0]))" }
        }
    }
}
