# The basics gate (Nixie 1.23.10, class 4, owner lib12310): a library page on a native Silo sign-in, as drawn. Against the fake
# server's silo-native profile only (never a real server). The library is the Shows Archive (FAKESERVER_BIG_SHOWS shows), its pages
# slowed by a latency rule so the read lasts long enough to be stopped part way. Checked:
#   1. Silo refuses the library (403, a rule set here): the page says it couldn't load this library, in a refusal's words
#      ("refused the request"), never "connection"; Try again is there. (1.23.9 and before: "Check this PC's connection".)
#   2. Silo answers again; Try again by the keyboard (Enter): the library shows and reads on ("Loading...").
#   3. A pause Silo asks for part way (a 429 with Retry-After 15 s, shorter than the reader waits out): the page never says the rest
#      didn't load and offers no "Load the rest"; no catalog request comes before the pause is over. (Before: the read stopped for good
#      3 s after the 429.) 1.23.11: while it is waited out the count says so ("Silo asked Nixie to wait a moment ... so far").
#   4. A pause longer than the reader waits (Retry-After 125 s; it waits 120): the read stops; the count says "... the rest didn't
#      load" and the toolbar shows "Load the rest", whole, beside Sort, never over it. 1.23.11: the count says why and until when
#      ("... the rest didn't load ... Silo asked Nixie to wait until 4:36 PM").
#   5. Load the rest by the keyboard (Enter on it) while Silo's pause still runs: the button goes, the keyboard is on Sort (never on
#      nothing), the count says Nixie is waiting and until when (1.23.11: "Silo asked Nixie to wait until 4:36 PM ... so far"; it
#      said "Loading..." as a load that is stuck does), no catalog request comes before Silo's pause is over, and the read goes on
#      after it ("Loading..." again).
#   6. The same again (another 125 s), Load the rest by the mouse: the button goes, the count says it waits, and every show comes:
#      the count says the library's size, with no "didn't load".
#   7. Sort's menu offers neither "Date played" nor "Play count" (Silo's cards carry neither), and still offers Title and Date added.
# A click is the dev build's pointer hook (posted clicks never reach WinUI off-screen), so the entry is Dev.
# Dot-sourced by drive.ps1: every name here starts with lb / Lb. ASCII only.
. (Join-Path $PSScriptRoot 'g2-common.ps1')        # G2-Click, G2-MenuNames, G2-CloseFlyouts, G2-Focused, G2-Theme
. (Join-Path $PSScriptRoot 'silo111-common.ps1')   # S111-Modes, S111-Native, S111-Texts
$lbId = if ($env:GATE_ID) { $env:GATE_ID } else { 'lib12310' }
$lbTheme = G2-Theme
$lbLibrary = 'Shows Archive'
$lbSize = if ($env:FAKESERVER_BIG_SHOWS) { [int]$env:FAKESERVER_BIG_SHOWS } else { 0 }
$lbPageMs = if ($env:LB_PAGE_MS) { [int]$env:LB_PAGE_MS } else { 2000 }
$lbShort = 15    # a pause the reader waits out
$lbLong = 125    # one it doesn't (LibraryPageReader.PauseMost is 120 s)
# the library page's own reads (by title): the index's reads of the same library are newest first, and are left alone (a refused index
# read is a failure of its own, which the run's end counts)
$lbPages = '^/api/v2/catalog\?library_id=[^&]+&type=series&sort=title&'

function Lb-Check([string]$What, [bool]$Ok, [string]$Detail = '') { Check ('{0} [{1}]: {2}' -f $lbId, $lbTheme, $What) $Ok $Detail }
function Lb-Texts { @(S111-Texts) }
# the count the page shows: the text that says how many shows are in ("Loading... 1,200 of 12,500 shows", "... the rest didn't load")
function Lb-Counts { @(Lb-Texts | Where-Object { $_ -match '\d[\d,]* (of [\d,]+ )?shows' }) }
function Lb-Stopped { @(Lb-Texts | Where-Object { $_ -match "the rest didn.t load" }) }
function Lb-Loading { @(Lb-Texts | Where-Object { $_ -match '^Loading' }) }
# 1.23.11: the count while a pause the server asked for is waited out: "<server> asked Nixie to wait a moment" (up to a minute) or
# "... to wait until 4:36 PM", then how far the library came ("... 1,200 of 12,500 shows so far"). Never "your server".
function Lb-Waiting { @(Lb-Texts | Where-Object { $_ -match '^\S.* asked \S+ to wait (a moment|until \d{1,2}:\d\d).* \d[\d,]* of [\d,]+ \S+ so far$' -and $_ -notmatch 'your server' }) }
# the stopped count that says why: "... the rest didn't load ... <server> asked Nixie to wait until 4:36 PM"
function Lb-StoppedWhy { @(Lb-Stopped | Where-Object { $_ -match 'asked \S+ to wait (a moment|until \d{1,2}:\d\d)' }) }
function Lb-Button { Find-Ui -Id 'LoadRestButton' -Type 'Button' }
function Lb-Sort { Find-Ui -Id 'SortButton' -Type 'Button' }
function Lb-Rect($e) { if ($e) { try { $r = $e.Current.BoundingRectangle; if (-not $r.IsEmpty) { return $r } } catch {} }; $null }
function Lb-Say($r) { if ($r) { '{0},{1} {2}x{3}' -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height } else { 'not drawn' } }
function Lb-PageReads($Mark) { @(Get-Requests $Mark | Where-Object { "$($_.path)$(if ($_.query) { '?' + $_.query })" -match 'catalog' -and "$($_.query)" -match 'type=series' }) }
function Lb-Rules($Value) { [void](Invoke-Server '/__harness/latency' 'POST' @{ rules = @(, @($lbPages, $Value)) }) }
function Lb-Burst([int]$Seconds) { [void](S111-Modes @{ native_burst = @{ count = 1; retry_after = $Seconds; match = '^/catalog' } }) }
# the catalog requests that came during the pause Silo asked for after $Mark: after its 429 and before its Retry-After was over. One
# that arrived within a second of the 429 was on its way when the 429 was answered (the library's pages and the index's are read side
# by side; a request sent can't be taken back) and is not counted. -1 when no 429 was sent.
# (The log's "t" is when the fake answered, after the rule's delay: a request arrived at t - ms. The 429 is found by its time, not by the
# mark's arrival number: the request it answers may have arrived, and waited its delay, before the mark.)
function Lb-Early($Mark, [int]$Seconds) {
    $all = @(Get-Requests 0 | Where-Object { "$($_.path)" -match '^/api/v2/catalog' -and $_.t -ge $Mark.T })
    $asked = @($all | Where-Object { $_.route -eq 'native-burst' }) | Select-Object -First 1
    if (-not $asked) { return -1 }
    @($all | Where-Object { $came = $_.t - $_.ms / 1000.0; $came -gt $asked.t + 1 -and $came -lt $asked.t + $Seconds }).Count
}

if ($lbSize -lt 2000) { Lb-Check 'the library''s size is set (FAKESERVER_BIG_SHOWS, at least 2,000)' $false "it is '$lbSize'"; return }
Start-Sleep -Seconds 3   # (Home's own work settles)

# ---- 1. Silo refuses the library --------------------------------------------------------------------------------------------
Lb-Rules 'status:403'
$lbMark = Get-Mark
Open-Library $lbLibrary
$lbFailed = Wait-Until { if (@(Lb-Texts | Where-Object { $_ -match "Couldn.t load this library" }).Count) { $true } } -Seconds 60 -PollMs 300
Start-Sleep -Milliseconds 800
$lbAll = (Lb-Texts | Where-Object { $_ -match 'refused|connection|busy|problem answering|asked .* to wait|Couldn.t load' }) -join ' | '
$lbRetry = Find-Ui -Id 'RetryButton' -Type 'Button'
Lb-Check 'Silo refusing the library (403): the page says it couldn''t load this library, with Try again' ([bool]$lbFailed -and [bool]$lbRetry) "said: $lbAll; Try again: $([bool]$lbRetry)"
Lb-Check 'its words are a refusal''s: "refused the request", never "connection" or "your server"' ($lbAll -match 'refused the request' -and $lbAll -notmatch 'connection|your server') $lbAll
Shot "$lbId-refused"
if (-not $lbRetry) { Lb-Rules $lbPageMs; return }

# ---- 2. Silo answers again (slow pages): Try again by the keyboard ------------------------------------------------------------
Lb-Rules $lbPageMs
[void][OffscreenUi]::SetFocus($lbRetry)
Start-Sleep -Milliseconds 400
Key 0x0D
$lbUp = Wait-Until { if (@(Lb-Loading).Count -and (Lb-Sort)) { $true } } -Seconds 60 -PollMs 300
Lb-Check 'Silo answering again, Try again by the keyboard (Enter): the library shows and reads on ("Loading...")' ([bool]$lbUp) "the count: $((Lb-Counts) -join ' | ')"
if (-not $lbUp) { return }

# ---- 3. a pause the reader waits out ----------------------------------------------------------------------------------------
$lbBefore = (S111-Native).burst
$lbMark = Get-Mark
Lb-Burst $lbShort
$lbSaidStopped = $false; $lbOffered = $false; $lbSaidWait = ''
$lbUntil = [DateTime]::UtcNow.AddSeconds($lbShort + 12)
while ([DateTime]::UtcNow -lt $lbUntil) {
    if (@(Lb-Stopped).Count) { $lbSaidStopped = $true }
    if (Lb-Button) { $lbOffered = $true }
    if (-not $lbSaidWait) { $lbSaidWait = "$(@(Lb-Waiting) | Select-Object -First 1)" }
    Start-Sleep -Milliseconds 700
}
$lbB = (S111-Native).burst
$lbSent = [int]$lbB.sent - [int]$lbBefore.sent
$lbEarly = Lb-Early $lbMark $lbShort
Lb-Check "a pause of $lbShort s Silo asks for part way (a 429): the page never says the rest didn't load, and offers no Load the rest" ($lbSent -eq 1 -and -not $lbSaidStopped -and -not $lbOffered -and @(Lb-Loading).Count -ge 1) "429s sent: $lbSent; said stopped: $lbSaidStopped; offered: $lbOffered; the count: $((Lb-Counts) -join ' | ')"
Lb-Check 'and no catalog request came before the pause was over' ($lbEarly -eq 0) "early: $lbEarly"
Lb-Check 'while it was waited out the count said that Silo asked Nixie to wait a moment, and how far the library came' ($lbSaidWait -match 'to wait a moment') "said: '$lbSaidWait'"

# ---- 4. a pause longer than the reader waits: stopped, said so, with Load the rest --------------------------------------------
function Lb-Stop([string]$Tag) {
    $before = (S111-Native).burst
    $mark = Get-Mark
    Lb-Burst $lbLong
    $at = Get-Epoch
    $button = Wait-Until { Lb-Button } -Seconds 90 -PollMs 300
    Start-Sleep -Milliseconds 800
    $stopped = (Lb-Stopped) -join ' | '
    $b = Lb-Rect (Lb-Button); $s = Lb-Rect (Lb-Sort)
    $w = New-Object OffscreenUi+RECT; [void][OffscreenUi]::GetWindowRect($script:hwnd, [ref]$w)
    $whole = [bool]($b -and $s -and $b.Width -ge 28 -and $b.Height -ge 24 -and $b.Left -ge $w.L -and $b.Right -le $w.R -and $b.Top -ge $w.T -and ($b.Right -le $s.Left + 1 -or $b.Left -ge $s.Right - 1))
    Lb-Check "$Tag a pause of $lbLong s (longer than the reader waits): the count says the rest didn't load, and Load the rest shows" ([bool]$button -and $stopped -match "\d[\d,]* of [\d,]+ shows . the rest didn.t load") "the button: $([bool]$button); the count: $stopped"
    Lb-Check "$Tag the count says why and until when (Silo asked Nixie to wait until a time)" (@(Lb-StoppedWhy).Count -ge 1) "the count: $stopped"
    Lb-Check "$Tag Load the rest is whole in the window, beside Sort and never over it" $whole "Load the rest $(Lb-Say $b); Sort $(Lb-Say $s); the window $($w.L),$($w.T) to $($w.R),$($w.B)"
    $name = if ($button) { try { "$($button.Current.Name)" } catch { '' } } else { '' }
    Lb-Check "$Tag Narrator's name for it is 'Load the rest'" ($name -eq 'Load the rest') "'$name'"
    [pscustomobject]@{ Button = $button; At = $at; Sent = ([int](S111-Native).burst.sent - [int]$before.sent); Mark = $mark }
}
$lbStop = Lb-Stop 'first:'
Shot "$lbId-stopped"
if (-not $lbStop.Button) { return }

# ---- 5. Load the rest by the keyboard ----------------------------------------------------------------------------------------
[void][OffscreenUi]::SetFocus($lbStop.Button)
Start-Sleep -Milliseconds 400
Key 0x0D
$lbGone = Wait-Until { if (-not (Lb-Button)) { $true } } -Seconds 15 -PollMs 200
Start-Sleep -Milliseconds 600
$lbFocus = "$([OffscreenUi]::Focused($script:hwnd, $script:ui.Id))"   # (the focused element as JSON, its name in it)
Lb-Check 'Load the rest by the keyboard (Enter) while Silo''s pause runs: the button goes and the count says Nixie is waiting, until when, and how far it came, with no "didn''t load"' ([bool]$lbGone -and @(Lb-Waiting).Count -ge 1 -and -not @(Lb-Stopped).Count) "gone: $([bool]$lbGone); the count: $((Lb-Counts) -join ' | ')"
Lb-Check 'and the keyboard is on Sort, not on nothing' ($lbFocus -match ', Sort') "focus: $lbFocus"
# the rest of Silo's pause is waited out (it is under two minutes by now), then the read goes on by itself
$lbWait = [Math]::Max(1, $lbLong + 6 - ((Get-Epoch) - $lbStop.At))
Start-Sleep -Seconds $lbWait
$lbEarly = Lb-Early $lbStop.Mark $lbLong
$lbOn = Wait-Until { if (@(Lb-Loading).Count -and -not @(Lb-Stopped).Count) { $true } } -Seconds 20 -PollMs 300
Lb-Check 'no catalog request came before Silo''s pause was over, and the read went on after it' ($lbEarly -eq 0 -and [bool]$lbOn -and -not (Lb-Button)) "early: $lbEarly; the count: $((Lb-Counts) -join ' | ')"

# ---- 6. stopped again; Load the rest by the mouse; every show comes ------------------------------------------------------------
$lbStop = Lb-Stop 'second:'
if (-not $lbStop.Button) { return }
G2-Click $lbStop.Button
$lbGone = Wait-Until { if (-not (Lb-Button)) { $true } } -Seconds 15 -PollMs 200
Start-Sleep -Milliseconds 600
Lb-Check 'Load the rest by the mouse while Silo''s pause runs: the button goes and the count says Nixie is waiting, with no "didn''t load"' ([bool]$lbGone -and @(Lb-Waiting).Count -ge 1 -and -not @(Lb-Stopped).Count) "gone: $([bool]$lbGone); the count: $((Lb-Counts) -join ' | ')"
Lb-Rules 0   # the pages as fast as the fake answers from here: only the pause is waited
$lbAllIn = "{0:N0} shows" -f $lbSize
$lbDone = Wait-Until { if (@(Lb-Texts | Where-Object { $_ -match ('^' + [regex]::Escape($lbAllIn) + '\b') }).Count) { $true } } -Seconds ($lbLong + 150) -PollMs 1000
$lbEarly = Lb-Early $lbStop.Mark $lbLong
Lb-Check "every show comes: the count says '$lbAllIn', with no 'didn't load' and no Load the rest" ([bool]$lbDone -and -not @(Lb-Stopped).Count -and -not (Lb-Button)) "the count: $((Lb-Counts) -join ' | ')"
Lb-Check 'and again no catalog request came before Silo''s pause was over' ($lbEarly -eq 0) "early: $lbEarly"
Shot "$lbId-all-in"
[void](S111-Modes @{ native_burst = $null })

# ---- 7. Sort offers only what Silo's cards can be sorted by -------------------------------------------------------------------
[void](Invoke-Element (Lb-Sort))
$lbMenu = Wait-Until { $n = @(G2-MenuNames); if ($n.Count -ge 3) { $n } } -Seconds 8 -PollMs 200
$lbNames = @($lbMenu) -join ', '
Lb-Check 'Sort''s menu offers neither Date played nor Play count on a native Silo library, and still Title and Date added' (@($lbMenu).Count -ge 3 -and $lbNames -notmatch 'Date played|Play count' -and $lbNames -match 'Title' -and $lbNames -match 'Date added') "menu: $lbNames"
Shot "$lbId-sort"
G2-CloseFlyouts
