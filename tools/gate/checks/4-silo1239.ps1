# The basics gate (Nixie 1.23.9, class 4, owner silo1239): what a native Silo sign-in sees when the server's collections can't be read,
# and on a Silo collection's page. Against the fake server's silo-native profile only (never a real server). The manifest's LatencyRule
# answers GET /api/v2/collections/server 403 from the start, so the list was never read. Checked, as drawn:
#   1. Collections says so in a warning under its heading, with Try again: the words are a refusal's ("refused the request"), never
#      "connection", never "No collections yet"; the heading and the warning are whole under the top bar, and stay whole when the
#      keyboard goes onto the page (a bar at the page's top was once hidden half under the title bar);
#   2. Try again by the keyboard (Enter) while Silo still refuses: one read, the warning again, still Collections;
#   3. Silo answers again (the rule cleared through the fake's /__harness/latency); Try again by the mouse: the warning is gone and
#      the server's collections show; still Collections (nothing underneath was opened);
#   4. a server collection's page there offers neither the Watched nor the Favorite button (Silo takes no mark for a collection: both
#      lit, sent nothing, and went back), and its titles show.
# A click is the dev build's pointer hook (posted clicks never reach WinUI off-screen), so the entry is Dev.
# Dot-sourced by drive.ps1: every name here starts with s9 / S9. ASCII only.
$s9Id = if ($env:GATE_ID) { $env:GATE_ID } else { 'silo1239' }
$s9Path = '/api/v2/collections/server'

if (-not ('S9Pointer' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class S9Pointer {
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  public static bool Send(IntPtr main, int kind, int x, int y) {
    return PostMessage(main, RegisterWindowMessage("NixieHarnessPointer"), (IntPtr)kind, (IntPtr)(long)((uint)(x & 0xFFFF) | ((uint)(y & 0xFFFF) << 16)));
  }
}
"@
}

function S9-Rect($e) { if ($e) { try { $r = $e.Current.BoundingRectangle; if (-not $r.IsEmpty) { return $r } } catch {} }; $null }
function S9-Say-Rect($r) { if ($r) { "{0},{1} {2}x{3}" -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height } else { 'not drawn' } }
function S9-Bar { Find-Ui -Id 'UnreadBar' }
function S9-Retry { Find-Ui -Id 'UnreadRetryButton' }
function S9-Heading { Find-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo }
function S9-Reads($Mark) { @(Get-Requests $Mark | Where-Object { $_.path -eq $s9Path }) }
# the texts drawn inside the warning
function S9-BarTexts {
    $bar = S9-Bar
    if (-not $bar) { return @() }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    @($bar.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) | ForEach-Object { try { "$($_.Current.Name)" } catch { '' } } | Where-Object { $_ })
}
# the top bar's bottom edge: the Back button's
function S9-TopBar { $b = Find-Ui -Name 'Back' -Type 'Button'; if ($b) { $r = [OffscreenUi]::RectOf($b); $r.Y + $r.Height } else { 0 } }
# the heading and the warning whole under the top bar, the warning under the heading
function S9-Whole {
    $top = S9-TopBar; $h = S9-Rect (S9-Heading); $w = S9-Rect (S9-Bar)
    [pscustomobject]@{
        Ok   = [bool]($h -and $w -and $h.Top -ge $top -and $w.Top -ge $h.Bottom - 1 -and $w.Height -gt 20 -and $w.Width -gt 200)
        Said = "top bar's bottom $top; heading $(S9-Say-Rect $h); warning $(S9-Say-Rect $w)"
    }
}
function S9-Tiles {
    $or = New-Object System.Windows.Automation.OrCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)), (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
    @([OffscreenUi]::Where($script:hwnd, $script:ui.Id, $or) | Where-Object { $n = try { "$($_.Current.Name)" } catch { '' }; $n -match ', collection' })
}

# ---- 1. the warning, drawn -------------------------------------------------------------------------------------------------
$s9Mark = Get-Mark
Open-Library 'Collections'
[void](Wait-Ui -Id 'TitleText' -Name 'Collections' -OffscreenToo -Seconds 30)
$s9Bar = Wait-Until { S9-Bar } -Seconds 90 -PollMs 300
Start-Sleep -Milliseconds 1500
$s9Texts = @(S9-BarTexts)
$s9All = $s9Texts -join ' | '
$s9Refused = @(S9-Reads $s9Mark | Where-Object { $_.status -eq 403 })
Check "${s9Id}: the fake refused the server's collections (403), as the manifest's rule says" ($s9Refused.Count -ge 1) "$($s9Refused.Count) read(s) answered 403"
Check "${s9Id}: Collections says the server's collections couldn't be loaded, in a warning with Try again" ([bool]$s9Bar -and $s9All -match "couldn't be loaded|Couldn't load" -and [bool](S9-Retry)) "warning: $([bool]$s9Bar); texts: $s9All; Try again: $([bool](S9-Retry))"
Check "${s9Id}: its words are a refusal's: 'refused the request', never 'connection', 'your server' or the server's settings" ($s9All -match 'refused the request' -and $s9All -notmatch 'connection|your server|dashboard|settings|log') $s9All
$s9None = Find-Ui -Name 'No collections yet' -Contains -OffscreenToo
Check "${s9Id}: and it is never 'No collections yet'" (-not $s9None) $(if ($s9None) { 'shown' } else { 'not shown' })
$s9W = S9-Whole
Check "${s9Id}: the heading and the warning are whole under the top bar, the warning under the heading" $s9W.Ok $s9W.Said
Shot "$s9Id-warning"
if (-not $s9Bar) { return }
$s9Before = @(S9-Tiles).Count   # the profile's own collections may show (their list was read): the server's are the ones missing

# the keyboard goes onto the page (Tab from where the navigation left it, as a user's first key): nothing is cut
Key 0x09
Start-Sleep -Milliseconds 900
Key 0x09
Start-Sleep -Milliseconds 900
$s9W = S9-Whole
Check "${s9Id}: after the keyboard goes onto the page (Tab, Tab) the heading and the warning are still whole" $s9W.Ok $s9W.Said

# ---- 2. Try again by the keyboard while Silo still refuses -------------------------------------------------------------------
$s9Mark = Get-Mark
$s9Button = S9-Retry
[void][OffscreenUi]::SetFocus($s9Button)
Start-Sleep -Milliseconds 400
Key 0x0D
[void](Wait-Until { if ((S9-Reads $s9Mark).Count -ge 1) { $true } } -Seconds 15 -PollMs 200)
Start-Sleep -Seconds 2
$s9Reads = @(S9-Reads $s9Mark)
$s9Again = Wait-Until { if ((S9-Bar) -and (S9-Retry)) { $true } } -Seconds 15 -PollMs 300
Check "${s9Id}: Try again by the keyboard (Enter) while Silo refuses: one read, the warning and Try again again, still Collections" ($s9Reads.Count -eq 1 -and [bool]$s9Again -and [bool](S9-Heading)) "$($s9Reads.Count) read(s) ($(@($s9Reads | ForEach-Object { $_.status }) -join ', ')); the warning again: $([bool]$s9Again); the heading: $([bool](S9-Heading))"
if (-not $s9Again) { return }

# ---- 3. Silo answers again: Try again by the mouse ---------------------------------------------------------------------------
[void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @() })
$s9Mark = Get-Mark
$s9R = S9-Rect (S9-Retry)
[void][S9Pointer]::Send($script:hwnd, 1, [int]($s9R.X + $s9R.Width / 2), [int]($s9R.Y + $s9R.Height / 2))
$s9Gone = Wait-Until { if (-not (S9-Bar)) { $true } } -Seconds 30 -PollMs 300
$s9Tiles = Wait-Until { $t = @(S9-Tiles); if ($t.Count -gt $s9Before) { $t } } -Seconds 30 -PollMs 400
$s9Reads = @(S9-Reads $s9Mark)
Check "${s9Id}: Try again by the mouse with Silo answering: the warning is gone, the server's collections show, still Collections" ([bool]$s9Gone -and @($s9Tiles).Count -gt $s9Before -and [bool](S9-Heading) -and @($s9Reads | Where-Object { $_.status -eq 200 }).Count -ge 1) "the warning gone: $([bool]$s9Gone); $(@($s9Tiles).Count) collection tile(s) ($s9Before before); reads: $(@($s9Reads | ForEach-Object { $_.status }) -join ', ')"
Shot "$s9Id-read"
if (@($s9Tiles).Count -eq 0) { return }

# ---- 4. a Silo collection's page: neither Watched nor Favorite ---------------------------------------------------------------
$s9Mark = Get-Mark
$s9Name = "$($s9Tiles[0].Current.Name)"
[void](Invoke-Element $s9Tiles[0])
$s9Order = Wait-Ui -Id 'OrderButton' -OffscreenToo -Seconds 30
$s9Cards = Wait-Until { $n = [OffscreenUi]::CountByClass($script:hwnd, $script:ui.Id, @('BaseItemDtoCard', 'EditorialPoster', 'EditorialStill')); $c = $n['BaseItemDtoCard'] + $n['EditorialPoster'] + $n['EditorialStill']; if ($c -gt 0) { $c } } -Seconds 30 -PollMs 300
Start-Sleep -Milliseconds 1200
$s9Fav = Find-Ui -Id 'FavoriteToggle' -OffscreenToo
$s9Watched = Find-Ui -Id 'WatchedToggle' -OffscreenToo
Check "${s9Id}: a server collection opens with its titles ('$s9Name')" ([bool]$s9Order -and [int]$s9Cards -gt 0) "the page: $([bool]$s9Order); cards: $([int]$s9Cards)"
Check "${s9Id}: its page offers neither Watched nor Favorite (Silo takes no mark for a collection)" ([bool]$s9Order -and -not $s9Fav -and -not $s9Watched) "Favorite: $(S9-Say-Rect (S9-Rect $s9Fav)); Watched: $(S9-Say-Rect (S9-Rect $s9Watched))"
$s9Marks = @(Get-Requests $s9Mark | Where-Object { $_.method -ne 'GET' -and $_.path -match 'favorite|played|watched' })
Check "${s9Id}: and no mark was sent for it" ($s9Marks.Count -eq 0) "$($s9Marks.Count) write(s): $(@($s9Marks | ForEach-Object { "$($_.method) $($_.path)" }) -join ', ')"
Shot "$s9Id-collection"
