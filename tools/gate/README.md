# The basics gate (Nixie 1.7.5, design rule 12)

One command runs every basic path at real shape, off-screen, and fails on any failure with a one-line reason each.
`tools\release\verify-package.ps1` runs it, so a failing gate fails the release build. What it covers: the basics
sweep's classes 1-8 (sign-in and sessions; servers; every menu; rows, the top bar and the way up; item pages; playback
and the player's controls; settings; lifecycle).

## The command

    tools\gate\run-gate.ps1 -Exe <Nixie.exe> -Out <scratch outside the repo> -Python <absolute venv python>
        [-DevExe <a Debug Nixie.exe of the same code> | -Build] [-Backend <backend dir>]
        [-Checks id,id] [-Classes 1,2] [-Owners g2] [-Themes Classic,Cinematic] [-Parallel 3] [-QueueMinutes 120] [-List]

- `-Exe`: the release package's `app\Nixie.exe` or a Debug build, alike. A release package is told by its `Nixie.dll`
  carrying `FluentFinMpvRelease` (as build-release.ps1 checks). It never listens to the harness's dev hooks (the harness
  pointer's clicks, `FLUENTFIN_MPV_GLASS_ALWAYS_ACTIVE`, the fake update feed, `NIXIE_PRESETS`), so a check marked
  `Dev = $true` runs on `-DevExe`, or on the gate's own build (`-Build`: this checkout's Debug x64 into
  `<Cache>\gate-build`, off-screen, as `run-offscreen.ps1 -Build` builds). A Dev check with a release `-Exe` and neither
  fails ("needs a dev build of the same code"): a check never passes by being skipped.
- `-List` parses every manifest and prints the checks (id, class, owner, kind, themes, dev, tier, its expected minutes);
  exit 0. Run it after adding an entry.
- **The budget (2 hours, 1.7.5).** The jobs run **longest first** on `-Parallel` slots (default `NIXIE_HARNESS_PARALLEL`, 3), by
  each job's own run time measured before: `tools\gate\timings.json` (`"<id>|<theme>": seconds`, committed) and any
  `-Timings <an earlier gate.json>`; a job never measured counts a quarter of its `Minutes`. Before the jobs start the
  runner prints the plan (`gate: plan: <slot-minutes>, about <N> min real time on <P> slots, the longest job ...; budget
  -Budget (120) min`, "OVER by" when it doesn't fit) and warns when fewer slots are free than it will use (other runs, the
  TV's emulator). The end line gives the **real time** beside the plan. `-SaveTimings` writes this run's own run times
  into `timings.json` (commit it after a full run on a quiet machine).
- `Tier = 'nightly'` in an entry keeps it out of a release run (`-Nightly`, or the entry named in `-Checks`, runs it);
  every entry is `release` by default. Use it only for a variant of a check (another theme or size) whose class stays
  covered on every release build.
- `Tier = 'held'` (1.11): kept out of release runs and `-Nightly` runs alike; it runs only when named in `-Checks`. For a set
  of checks written ahead of the feature they check (the app can't pass them yet), so no run turns red before it lands; the
  stream that lands the feature sets them to `release`.
- Exit **0** every job passed, **1** a job failed, **2** the gate couldn't run (bad input, a manifest error).
- `-Python` absolute (a relative one fails under another working folder); `-Backend` defaults to this checkout's
  `backend\`.
- A revert check: `-Exe` an older build, `-Backend` that build's own `backend\`, `-Checks <id> -Themes Classic`; record
  that it fails, and why.

## Files

    tools\gate\run-gate.ps1                the runner
    tools\gate\run-job.ps1                 one job in its own hidden PowerShell (the runner's; checks don't call it)
    tools\gate\gate-common.ps1             helpers a check may dot-source
    tools\gate\manifest\<owner>.psd1       each owner's checks (g1.psd1, g2.psd1, g3.psd1, g4.psd1, back.psd1, c180.psd1, m181.psd1,
                                           c190.psd1, s190.psd1, silo.psd1, silo111.psd1, silo112-collections.psd1,
                                           silo112-hide.psd1, silo112-watchlist.psd1, sess1122.psd1, h1122.psd1, devlogs.psd1,
                                           f1122.psd1, logs1123.psd1, clicks1122.psd1, play1123.psd1,
                                           buttons1123.psd1, small1123.psd1, window.psd1, nopink1142.psd1,
                                           collections122.psd1, pictures122.psd1, upnext1233.psd1, overlap1236.psd1, silo1239.psd1, lib12310.psd1, home12311.psd1, titlepages12312.psd1, startover126.psd1, again1261.psd1): one file
                                           per owner, so no two streams write the same file; the runner reads them all
    tools\gate\checks\<class>-<name>.ps1   a check's own script, e.g. 1-signin-methods.ps1

## A manifest entry (a PowerShell data file, read with `Import-PowerShellDataFile`)

    @{ Checks = @(
        @{
            Id       = 'signin-sessions'     # unique, [a-z0-9-]; every Check name of the run starts with it
            Class    = 1                      # the basics sweep's class, 1-8
            Owner    = 'g1'
            What     = 'one line: what the user sees that the check asserts'
            Kind     = 'then'                 # 'then' or 'script' (below)
            Then     = 'tools\ui-harness\offscreen\then-174-sessions.ps1'   # repo-relative (Kind then)
            Before   = ''                     # optional, repo-relative: run-offscreen.ps1 -Before
            Steps    = 'wait:1'               # run-offscreen.ps1 -Script (the sign-in always comes first)
            SignIn   = 'quickconnect'         # or 'password' (the fake server's generated test user)
            Settings = @()                    # run-offscreen.ps1 -Setting Name=Value
            RunArgs  = @{ WithoutMpv = $true }  # run-offscreen.ps1's other parameters: Latency, LatencyRule, WithoutMpv,
                                              # GlassFollowsActivity, TabStops, QaServer
            Env      = @{ SS_PARTS = 'bs6' }  # environment for the run: the fake server's shapes (FAKESERVER_*), a script's parts;
                                              # NIXIE_LOG_LEVEL only from here or -JobEnv (the PC's own, even the
                                              # user's, never reaches a job: devlogs and devlogs-env run both ways)
            Themes   = 'all'                  # 'all' (Classic, DriveIn, Cinematic, Editorial) or @('Cinematic')
            Sizes    = 'gate'                 # GATE_SIZES: 'gate' = 1280x720,max (the sizes that matter); 'none' (one
                                              # size: the window as it opens, maximised); or 'WxH,WxH'
            Tier     = 'release'              # (optional) 'nightly': a variant kept out of release runs; 'held': only by name (above)
            Dev      = $false                 # needs a dev build's hooks (above)
            Minutes  = 20                     # the run's time limit
            Fails173 = 'what fails on 1.7.3 (its revert check), or why it can''t'
        }
    ) }

- **Kind `then`**: the runner runs `tools\ui-harness\run-offscreen.ps1 -Exe <exe> -DataDir <Out>\data\<id>-<theme>
  -Out <Out>\runs\<id>\<theme> -Script <Steps> -Then <Then> -NoA11y` (and `RunArgs`) with `NIXIE_LAYOUT=<theme>`,
  `GATE_ID`, `GATE_THEME`, `GATE_SIZES`, `GATE_OUT` (the run's folder) and the entry's `Env` set. The `-Then` script is dot-sourced by `offscreen\drive.ps1`, with
  its helpers (`Check`, `Say`, `Find-Ui`, `Wait-Ui`, `Invoke-Element`, `Key`, `Open-Nav`, `Open-Card`, `Step-Close`,
  `Start-App`, `Shot`, `Capture-Page`, `Invoke-Server`, `Get-Requests`; `offscreen\states-common.ps1`'s `Set-Rules`,
  `Submit-Address`, `Focused-Element`, `Capture-State`). **It reports through drive.ps1's `Check`**, into result.json's
  `checks`. Existing then-scripts are registered as they are, not rewritten.
- **Counting requests after an action (1.12.2)**: take a mark with `Get-Mark` just before the action and pass it to
  `Get-Requests` (or `S111-Requests`, `S111-Wait`): it counts by the fake's arrival number (each request's `n`; `GET
  /__harness/mark`), never by the PC's clock. Windows may step the clock back: 1.12.0's `silo112-hide` counted 2 requests
  where 1 was wanted when it went back 1.92 s between a hide and its Undo. An epoch from `Get-Epoch` still works for the
  rest (the app's log lines, reports, durations).
- **Kind `script`**: `Script = 'tools\...\x.ps1'`, `Args = @{ Name = 'value' }`. Called as `powershell -File <Script>
  -Out <dir> -Exe <exe> -Python <py> -Cache <dir> -Backend <dir> -Theme <theme> [-<Name> <value> ...]`. It takes its
  slots through `run-offscreen.ps1` (or `offscreen\prepare.ps1`'s `Enter-HarnessRunSlot` and `Exit-HarnessRunSlot`, for a
  run that isn't run-offscreen.ps1's), exits 0 when it passed, and writes `<Out>\result.json` with
  `{ "checks": { "<id>: <what>": { "ok": true, "detail": "..." } } }` (drive.ps1's shape). A wrapper such as
  rows-gate.ps1 or keys-matrix.ps1, which takes `-Themes`, gets a small `checks\<class>-<name>.ps1` that maps `-Theme`
  to it.

## What a check asserts, and how it names it

- What the user sees: focus, the page shown, the item reached and in view, opacity and Visibility together. Never an
  internal flag.
- Where rule 12 says: four themes (`Themes = 'all'`); the sizes (`Get-GateSizes`, `Set-GateSize`); a live resize
  (`Invoke-GateLiveResize`).
- It fails on the build where the bug lived (its revert check, in `Fails173`).
- Check names are `"<id>: <what the user sees>"`, with the case in brackets where a run loops:
  `"signin-methods [password, restart]: Home, signed in as the user"`.

## gate-common.ps1

Dot-source it from a `then` script in `tools\gate\checks\`: `. (Join-Path $PSScriptRoot '..\gate-common.ps1')`.

- `Get-GateSizes`: GATE_SIZES as a list; `gate` = 1280x720 and max. A page check runs at those two; everything else at
  one size (`Sizes = 'none'`: the window as it opens, maximized).
- **`max` is the display's size, not a fixed one.** A maximized window fills the display the run gets, which has the
  PC's virtual display's size: 2560 x 1392 with the 2560 x 1440 monitor on, 1920 x 1032 with it off (the
  1920 x 1080 one). So the same gate run is a 2560 run or a 1920 run; each check names the size it got.
- `Set-GateSize <'WxH'|'max'>`: the window restored and sized (or maximised) and the layout settled; returns
  `@{ W; H; ClientW; ClientH; Dpi; Max; Simulated; Label }`, which the check names in its detail.
- **The simulated 2K monitor (1.12.2; the owner: "just simulate 2k"):** `run-offscreen.ps1 -Monitor 2560x1392` (or
  `NIXIE_HARNESS_MONITOR`; the default is `real` since 1.12.3, when it stopped being on for every run) asks a dev build for that
  work area (`NIXIE_HARNESS_WORKAREA`). The entries that need the size ask for it in their `Env` (`rows`, `rows190`, `monitor2k`). Its hook
  (`ui\FluentFin\Services\HarnessMonitor.cs`) makes every maximise that misses the work area (a 1920 x 1080 display, the only
  one with the monitors off) a normal window whose client area is exactly the work area, at the monitor's corner: Windows
  keeps a maximised window inside its monitor whatever `WM_GETMINMAXINFO` answers. So `rows`, `rows190` and `monitor2k` run
  at the 2560 monitor's size at `max` whatever the PC's displays are, and the display's settings are never touched.
  `Get-GateWindowState` counts that window as maximised (`Simulated`). Each run says the size it got (drive.log's "window
  size:" line, result.json's `display.window`), and the gate's report adds it to each job (`window` in gate.json). A
  release package carries none of it (the file is left out of its build; `tools\release\verify-package.ps1` scans
  `app\Nixie.dll`); the `monitor2k` check (Dev) fails when a dev build doesn't get the size, on each smaller monitor that's on,
  or at a DPI other than 96 (a scaled display lays the same pixels out narrower), and checks that past such a display's
  right edge UI Automation still counts the cards as on screen and a click (the pointer hook) still lands. The simulated
  window is 2576 x 1400 (a normal window: no top border); maximised on the real 2560 monitor it is 2576 x 1408; the client
  area is 2560 x 1392 either way. `NIXIE_HARNESS_ON_MONITOR=smallest` (drive.ps1) maximises a run's window on the PC's
  smallest monitor, so the simulated monitor is used as with the 2560 monitor off.
- `Invoke-GateLiveResize [-Steps 6]`: the window's size dragged through several sizes in a row without waiting (a live
  resize), then back where it was.
- `Get-GateTheme`: the run's theme.
- `Format-GateSize $state`: "1280x720 (client 1264x681, 96 dpi)", for a check's detail.
- **DPI:** the private desktop has the monitors' own scale. 150% can't be set off-screen without changing the user's
  display, so the gate runs at the PC's scale and `Set-GateSize` reports it.

## Slots

The runner holds no slot itself. It starts at most `-Parallel` jobs at once (default `NIXIE_HARNESS_PARALLEL`, 3). Each
job is a `run-offscreen.ps1` in its own hidden PowerShell, which takes one of the machine's slots for its run and gives
it back when the run ends; a job waits up to `-QueueMinutes` (120) for one, since other runs share them. A job is one
check in one theme. A job that failed while Windows minimized its window (a monitor dropping off the bus: result.json's
`display.events`) runs once more.

## The report

- Console: `PASS|FAIL <id> [<theme>] (<passed>/<checks>, <seconds> s)` as each job ends; at the end `gate: <passed>/<jobs>
  jobs passed in <minutes> min`, and one line per failed job: `FAIL <id> [<theme>]: <the first failed check, without the
  id>: <its detail> (+N more)`.
- `<Out>\gate.json`: `{ exe, dev_exe, release_package, started, minutes, slots, jobs: [ { id, class, owner, theme, ok,
  reason, passed, checks, seconds, exit, out } ] }`.
- `<Out>\gate.md`: one row per check, one column per theme (PASS, FAIL or -), the failures under it.
- Each job's own folder: `<Out>\runs\<id>\<theme>\` (result.json, drive.log, shots), its console
  `<Out>\runs\<id>\<theme>.console.txt`, and the app's logs in `<Out>\data\<id>-<theme>\Logs`.

## Who registers which existing script

- g1: sign-in (`then-174-sessions`, `then-174-qc-remember`), closes (`then-173-close*`), the self-test (the off-screen
  `tools\release\selftest-offscreen.ps1`; `tools\ui-harness\selftest-gate.ps1` runs on the desktop, so it can't be here).
- g2: menus (`before-174-servermenu`).
- g3: rows (`rows-gate`), Collections (`then-160-collections`), stress (`then-174-scrollstress`); back's `back-gate.ps1`
  in `manifest\back.psd1` at its merge.
- g4: the player's controls (`then-174-hud`), `keys-matrix`.
- c180 (1.8, BH-180-m3): `then-180-week`, `then-180-tiles`, `then-180-reverse`, `then-180-focus` (BH-180-M1), `then-180-off`
  (BH-180-M2); nightly `then-180-census` and `then-180-first-row`. test_gate checks every `then-18x` and `then-19x` script is
  in a manifest.
- c190 (1.9, the ui stream): `then-190-collections` (categories190: the Categories row, the Franchises row's order and the
  twins' years, the Categories switch), and rows190 (`4-rows.ps1` on the Collections page, every row; `RG_WAIT_ROW`), on a
  25,000-film library with `FAKESERVER_FRANCHISES190`.
- s190 (1.9, the scroll stream; release blocker): `then-190-scroll` (scroll190: a full scroll of the Collections page by the wheel,
  Page Down and Page Up, the keys and the D-pad; nightly scroll190-nav: See all's grid and mixed input, kept out of release
  runs by WinUI's known input fail-fast after a page change; both timed in frames by the dev build's frame clock,
  `HarnessFrames`) at 190,992 titles (`FAKESERVER_BIG_LIBRARY=152800`, `FAKESERVER_BIG_SHOWS=37700`).
- silo (1.10, the Silo profile): Silo compatibility on the fake server's silo profiles only (`NIXIE_FAKE_PROFILE=silo` or
  `silo-native`), never a real server nor the local Silo QA server, one theme a job and the four over the set, about 15 to 20
  slot-minutes. Its own scripts: `checks\2-silo-add.ps1` (a `-Before`: Add server at Silo's own address by code or password,
  `GATE_SILO_MODE`, the code approved through the fake's native API) with `checks\2-silo-add-then.ps1` (what was kept, a
  restart), `checks\8-silo-native.ps1` (`then-110-native` on a small library, `SN_SCROLL=0`, and every title tied),
  `checks\5-silo-trailer.ps1` (the server's trailer wins; TMDb only on the press, through the fake TMDb) and
  `checks\4-silo-cap.ps1` (the 1,000-row cap: the index's pages end to end, End to a 2,500-film library's last title). As they
  are: `before-110-silo-native`, `then-110-alongside`, `then-191-noplay`, and 1.9.1's QA-server checks `then-191-silo-live`,
  `then-191-silo-r` and `then-191-silo-next` on the fake.
- silo111 (1.11, "Silo, fully native", stream S8): the release gate's Silo-native profile, on the fake server's `silo-native` profile
  only (its native API: `fakeserver\silonative*.py`). **On in release runs since 1.11's b2** (S10, 2026-12-03: each passed on
  the release candidate's build in two runs; until then every entry was `Tier = 'held'`). 20 jobs, one theme each: Add
  server by password and by code with a restart, and while Silo's system/info takes 12 s (`GATE_SILO_SLOW_INFO`: its page
  still opens Silo's sign-in), a PIN profile switch, browsing (paging past a page, the letter jump, filters, search), the film, show, season, episode and person pages,
  marks with their socket echo, play by each delivery (direct, progressive remux, HLS remux, transcode), a track and a quality
  change, the next episode, a token refresh mid-play, a refusal's words, 426 client_upgrade_required, a 429 burst waited out,
  expired artwork read again (in a live Home, in the saved Home after a restart, and in the heroes), and (1.12.1) artwork
  handed out unsigned on another host, as a real Silo hands out TMDb's posters (`silo111-images-outside`, Classic and DriveIn). `checks\2-silo111-add.ps1` (a `-Before`: Add server at Silo's own address, signed in natively,
  never asked for Silo's Jellyfin address) and `checks\8-silo111-native.ps1` (`GATE_SILO111` names the case). Every job ends with
  `Test-SiloZeroCompat` (`checks\silo111-common.ps1`): it fails on any request to Silo's Jellyfin layer in the run, and on a
  Jellyfin path asked of Silo's own address after the sign-in; `tests\test-silo111-common.ps1` tests how it decides.
