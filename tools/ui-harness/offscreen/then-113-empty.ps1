# Nixie 1.13, the clear stream (pass 2: "empty rows that say why"): Home in the current NIXIE_LAYOUT theme when the server has
# nothing to continue and nothing up next. With the rows there, no line; the fake server's rules then answer both empty and R loads
# Home again: one line in their place says why (HomeViewModel.Watching.cs), drawn whole, read whole by Narrator; the rules off and
# R again: the rows come back and the line goes. Shots <tag>-home-empty-rows-1920.png. Dot-sourced by drive.ps1: every name here
# starts with e113.

$e113Tag = if ($env:SG_SHOT_TAG) { $env:SG_SHOT_TAG } elseif ($env:NIXIE_LAYOUT) { 'empty-' + $env:NIXIE_LAYOUT.ToLowerInvariant() } else { 'empty-classic' }
$e113Text = "Nothing to continue or up next. A film or an episode you stop part-way through, and the next episode of a show you're watching, appear here."

# the fake server's rules, replaced as a whole (states-common.ps1's Set-Rules): none = every answer as before
function E113-Rules([object[]]$Rules = @()) {
    $list = @($Rules | ForEach-Object { , @([string]$_[0], [string]$_[1]) })
    [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = $list })
}

function E113-Note { Find-Ui -Name 'Nothing to continue or up next' -Contains -Type 'Text' -OffscreenToo }

Start-Sleep -Seconds 2   # Home's own load is over (the step waited for its rows)
Check "empty rows ($e113Tag): with something to continue, no line" (-not (E113-Note)) ''

try {
    E113-Rules @(@('/UserItems/Resume', 'empty'), @('/Shows/NextUp', 'empty'))
    Key 0x52   # R: Home loaded again from the server
    $e113Note = Wait-Until { E113-Note } -Seconds 20 -PollMs 200
    $e113Win = [System.Windows.Automation.AutomationElement]::FromHandle($script:hwnd).Current.BoundingRectangle
    $e113R = if ($e113Note) { [OffscreenUi]::RectOf($e113Note) }
    Check "empty rows ($e113Tag): the server has nothing to continue or up next: one line in their place says why" ([bool]$e113Note) ''
    Check "empty rows ($e113Tag): Narrator reads the whole line" ($e113Note -and $e113Note.Current.Name -eq $e113Text) $(if ($e113Note) { $e113Note.Current.Name } else { 'no line' })
    Check "empty rows ($e113Tag): the line is drawn inside the window, not cut at its sides" ($e113R -and $e113R.Height -ge 14 -and $e113R.Width -ge 200 -and $e113R.Left -ge $e113Win.Left -and $e113R.Right -le $e113Win.Right) "line $e113R, window $e113Win"
    Check "empty rows ($e113Tag): Home still says nothing went wrong" (-not (Find-Ui -Name "couldn't be loaded" -Contains -Type 'Text')) ''
    if ($e113Note -and $e113Note.Current.IsOffscreen) {
        # where the rows would be: below the first screen in a theme whose hero fills it (Cinematic's sits on its foot)
        Key 0x22; Start-Sleep -Milliseconds 700   # Page Down
    }
    Shot "$e113Tag-home-empty-rows-1920"
}
finally {
    E113-Rules @()
}

Key 0x52   # R again: the rows come back from the server
$e113Gone = Wait-Until { if (-not (E113-Note)) { $true } } -Seconds 20 -PollMs 200
Check "empty rows ($e113Tag): something to continue again: the line goes" ([bool]$e113Gone) ''
