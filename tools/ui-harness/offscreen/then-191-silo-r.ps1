# Nixie 1.9.1 (silo): what R costs against a server that ignores MinDateLastSaved (the local Silo QA server): after Home has settled the
# index, R is pressed twice; the requests, bytes and index-like /Items reads of each are logged (Say) and checked as not a growing whole read.
$srStart = Get-Epoch
Start-Sleep -Seconds 20
function Sr-Cost([string]$Label, [double]$Since) {
    $r = @(Get-Requests $Since)
    $items = @($r | Where-Object { $_.route -eq 'items' -and $_.query.includeitemtypes })
    $delta = @($items | Where-Object { $_.query.mindatelastsaved })
    Say ("silo R {0}: {1} requests, {2} bytes; {3} index-like /Items reads ({4} bytes), {5} with MinDateLastSaved" -f $Label, $r.Count, ($r | Measure-Object bytes -Sum).Sum, $items.Count, ($items | Measure-Object bytes -Sum).Sum, $delta.Count)
    [pscustomobject]@{ Requests = $r.Count; Items = $items.Count; Delta = $delta.Count; Bytes = ($items | Measure-Object bytes -Sum).Sum }
}
$srOne = Get-Epoch
Key 0x52
Start-Sleep -Seconds 12
$a = Sr-Cost 'first' $srOne
$srTwo = Get-Epoch
Key 0x52
Start-Sleep -Seconds 12
$b = Sr-Cost 'second' $srTwo
Check 'silo: R twice: the second costs no more index reads than the first' ($b.Items -le $a.Items) "first $($a.Items) reads/$($a.Bytes) B, second $($b.Items) reads/$($b.Bytes) B; MinDateLastSaved sent $($a.Delta) and $($b.Delta) times"
