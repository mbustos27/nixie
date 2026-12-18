# Optimization: memory first, and what Rust is for

Measured and written 2026-12-18, 9:40 AM; stage 0 added 10:35 AM; on wip/optimization-rust (from main a2890f4f). The owner's report: Nixie holds a lot
of memory at idle. Nothing here is released.

## 1. How it was measured

- `tools/ui-harness/offscreen/then-mem-idle.ps1` (new): samples `Nixie.exe` and every process it started at chosen seconds
  and writes `mem-idle.json`. Columns: private working set (Task Manager's "Memory"), working set, commit, handles, threads.
- Runs: off-screen harness, fake Silo server (`NIXIE_FAKE_PROFILE=silo-native`), Quick Connect sign-in, a fresh data folder,
  `NIXIE_LAYOUT` per theme. Debug build and Release build (the numbers agree within 3%).
- Not measured: an installed copy (rule: never touch it), a real server, a real library's posters. The fake server's
  library is small unless `FAKESERVER_BIG_LIBRARY=25000`.

## 2. The numbers (MB, private working set, 60 s and 120 s after Home: they do not move)

| Case | Nixie.exe | Python backend | Total |
|---|---|---|---|
| Signed-out server page | 85 to 99 | none yet | 85 to 99 |
| Home idle, DriveIn (Release) | 204 | 25 | 230 |
| Home idle, Cinematic / Editorial / Classic (Debug) | 174 / 197 / 193 | 25 | 200 / 223 / 219 |
| Playing an episode (DriveIn, Debug) | 483 | 35 | 519 |
| 25,000-title library, Home then the library (Release) | 451 | 25 | 477 |
| The same with GC settings below | 393 | 25 | 419 |

- **No separate mpv.exe and no WebView2 process** with FluentFin's own controls: libmpv runs inside `Nixie.exe`, so mpv's
  memory is in the first column. The backend is one Python process (plus a 0.6 MB launcher stub).
- Total working set (including shared DLL pages) is about twice the private figure: 470 MB idle, 720 MB with 25,000 titles.
- The GC settings were `DOTNET_gcConcurrent=0`, `DOTNET_GCConserveMemory=7`, `DOTNET_TieredPGO=0`. At a small library they
  change nothing (203 vs 205). With 25,000 titles: 451 to 393 in one run (noisy; one run each).

## 3. Top causes, in order of megabytes

1. **The library index held in memory: about +245 MB at 25,000 titles** (451 vs 204 with the small library). The saved file
   is 21 MB, so memory is about 10 times the file: roughly 10 KB per title. `LibraryIndex._memory` keeps the whole
   `IndexSnapshot` for the life of the process; each `IndexEntry` is a record with about ten strings, four string arrays and an
   `IndexPerson[]` of records, none of it shared between titles (every title holds its own copy of "Drama", "United States",
   "PG-13" and a director's name), plus `Known()`'s per-snapshot dictionary. The cause is the shape of the data, not a leak
   (the number did not grow over 120 s). Hypothesis, not yet measured: interning and a column layout bring it to about a third.
2. **Playing adds about +270 MB to Nixie.exe** (483 vs 211, both Debug): libmpv's decoder, GPU surfaces and its demuxer cache (no
   `demuxer-max-bytes` is set, so mpv's default forward cache applies). Not idle, but it is the peak the owner sees while a
   video plays.
3. **The WinUI 3 shell: 85 to 99 MB before any sign-in**, and +105 MB more by Home with a tiny library (theme art, row
   controls, images, libmpv initialized, HTTP stacks). Windows App SDK is self-contained (app folder 772 MB on disk). This part
   only shrinks by trimming what Home creates, or by replacing WinUI.
4. **The Python backend: 25 MB idle, 35 MB playing.** Interpreter, `requests`, `pillow`, `urllib3`, `websocket-client`. Small.
5. Handles stay near 3,000 and do not climb; threads fall from about 90 to 60 over two minutes. No leak found in 2 minutes
   (a long soak is not done).

## 3b. Stage 0 result (2026-12-18, 10:35 AM): the cause was the GC heap's committed memory, not the live index

A heap dump (`dotnet-gcdump`) and runtime counters (`dotnet-counters`) corrected section 3's first cause:

- The live managed objects are small: **26 MB** (small library) and **74 MB** (25,000 titles). The saved index's entries are
  only about 36 MB of that (1.5 KB a title) before interning and 17 MB after.
- What the runtime kept **committed** was far larger: 64 MB (small) and **227 MB** (25,000 titles), of which the large object
  heap held 15 and **103 MB**: the load's and save's buffers (the 21 MB saved file as bytes, as text, and copies), left in place
  until a full compacting collection, plus a gen 0 budget sized from this PC's large cache.
- So the index is not what costs the memory; **a Rust index would save at most about 50 MB of 450 and is not worth starting.**

What stage 0 did (all in this branch, each with a test and a revert check):

| Change | Where | Effect, 25,000 titles (Nixie.exe, MB) | Effect, small library |
|---|---|---|---|
| `System.GC.ConserveMemory=5` and `System.GC.Gen0MaxBudget=16 MB` | `ui/FluentFin/runtimeconfig.template.json` | 451 to 329 (run alone) | 204 to 186 |
| `MemoryTrim`: one compacting collection with the large object heap compacted, then the working set emptied when in the background | `FluentFin.Core/MemoryTrim.cs`, `Services/MemoryTrimmer.cs` | with the above: 329 to **236** | 186 to **167** |
| `IndexPool`: titles share "Drama", "PG-13", a director's name and identical genre lists | `SmartCollections/IndexPool.cs`, `IndexEntry.cs` | entries 36 to 17 MB (the heap dump); 451 to 444 on its own | none |

- **When the trim runs:** the window minimised, the display off or standby (4 s later, with the working set emptied); or open
  with no key or mouse for 60 s, first 45 s after start and then every 10 minutes (the collection only); never while a player
  page is open; never twice within 30 s. A trim paused the process for 48 to 55 ms in the runs. `NIXIE_NO_TRIM=1` turns it
  off for a before-and-after measurement; `NIXIE_TRIM_IDLE_SECONDS` sets the idle wait (0 in the harness).
- **Not done:** mpv's cache cap. The test video's bitrate never fills mpv's default 150 MiB, so a cap can't be measured here, and
  a smaller one risks stalls on a high-bitrate Silo stream. It needs a real 4K remux on a QA server and an owner's call.
- **Not done:** `ConcurrentGarbageCollection=false` (a blocking gen 2 pause on the UI thread is a cost; not tried alone) and
  `TieredPGO=false` (no separate effect measured).
- **What is left in Nixie.exe:** about 167 MB with a small library, of which the managed heap is about 22 MB and the shell
  before sign-in is 85 to 99 MB. The other 60 to 70 MB appears after Home is shown. The 88 pictures Home asks for are the likely part
  (each decoded to its card's width), then libmpv's start-up. Not measured yet: this is stage 0b's first question.

### Stage 1 and 2, decided on this result

- **Stage 1 (the index in Rust): no-go.** The saving is under 50 MB at 25,000 titles and the idle trim already reaches the same.
- **Stage 2 (the backend in Rust): still about 20 MB** (25 of 230 idle), now about 11% of the idle total instead of 4%. It is
  worth doing for start-up time and package size (the PyInstaller folder), not for memory first.
- **Next for memory (stage 0b, no Rust):** measure Home's pictures (decode sizes, how many stay alive off-screen) and libmpv's
  start-up on a signed-in Home; try starting libmpv at the first play instead of at launch.

## 3c. Stage 0b result (2026-12-18, 11:15 AM): after a play, and what each page costs

Same harness, Release build, DriveIn, small library, fake Silo server, 100 s after the last step (Nixie.exe, MB private working set).

| Case | Trim off | Trim on |
|---|---|---|
| Home | 178 | about 167 |
| Home, then one season page | 217 | not measured |
| A play, then leaving the player (10 s later; the mpv inside Nixie still alive) | 284 | not measured |
| The same, 90 s later with the idle release (the mpv inside Nixie ended, the backend started ahead again) | 257 | **237** |

- **libmpv is not made at launch.** It is made at the first play (the pre-warm only starts the Python backend, 25 MB). So
  "start libmpv at first play" was already so; the finding is the other end: it lived until Nixie closed.
- **The change:** `MpvPrewarm` now ends the backend (and with it the mpv inside Nixie) 90 s after a play ends with nothing playing since
  and no player page open, then starts the backend ahead again. Saving about **27 MB** after a play (284 to 257), 47 MB with the trim on
  (against the 284 before). A second play after the release worked (the harness's play checks passed: 15 of 15), the e2e harness
  (52 scenario lines, no FAIL) and `MpvIdleReleaseTests` (4 tests; with the shutdown removed the first one fails) pass.
- **Cost:** the next Play after a release makes the mpv core again. The log reads 83 ms from the press to "backend already running";
  the core's own start was not timed separately (unmeasured).
- **A page costs about 40 MB** (Home to a season page: 178 to 217). The frame keeps Home whole on purpose (1.7.5, for Back) and drops
  the others; the 40 MB is the season page's pictures and controls while it is shown. Not changed.
- **Home's pictures could not be isolated** without a native profiler (the decoded bitmaps are not in the managed heap, and Home asks
  for 88 pictures in both libraries). What would show it: a harness run with the fake server's pictures made 1 pixel, to compare.
  Left for a next pass; no change made.

## 3d. Stage 0c result (2026-12-18, 12:10 PM): the next Play after a release, and what Home's pictures cost

**Next Play after the idle release** (Release build, fake Silo, harness; one sample each, a loaded PC):

| Play | Connected at | Playing at |
|---|---|---|
| First play after sign-in (core made fresh) | 418 ms | 600 ms |
| Warm second and third play (core reused) | 75 to 83 ms | 336 and 399 ms |
| First play after the 90 s release (core made fresh again) | 389 ms | 459 ms |

A release costs about 60 to 120 ms against a warm play and is no worse than the very first play. The 90 s default stays, with no Settings value.

**The 1-pixel picture test.** `FAKESERVER_TINY_IMAGES=1` makes the fake server answer every picture with a 1 x 1 PNG. Home idle, trim off, 8 s after Home (Nixie.exe private working set, MB; two samples each):

| Theme | Normal pictures | 1 x 1 pictures | Pictures cost |
|---|---|---|---|
| Drive-in | 185 / 181 | 184 / 184 | 0 |
| Cinematic | 160 / 158 | 152 / 153 | about 6 |

Home asks for about 88 pictures. Their decoded bitmaps cost 0 to 8 MB, so decode sizes are not worth a fix: `ImageSizes.DecodeWidth` already decodes at the shown size. The rest of Home's 160 to 185 MB is the runtime, WinUI and libmpv's DLLs (stage 3's territory). Nothing changed in the app.

## 3e. Lazy backend (2026-12-18, 1:05 PM; wip/mem-backend-lazy-gc, from wip/optimization-rust)

Release builds of the base (wip/optimization-rust a8124639, "before") and of this change ("after"), off-screen harness, DriveIn, fake Silo
(`NIXIE_FAKE_PROFILE=silo-native`), trim off (`NIXIE_NO_TRIM=1`), small library, MB private working set.

**Change 1: the Python backend starts when an item page opens.** `MpvPrewarm.SignedIn()` now only arms the pre-warm; the shell
calls `ItemPageOpened()` for the first movie, series, season or episode page (themed ones too), which starts the backend as before
(2 s delay, connect with `prewarm`). Home idle carries no backend. A Play with no pre-warm (Play straight from a Home row, or
after the 90 s idle release, which no longer starts the backend ahead until the next item page) starts and connects it itself.

| Home idle, 60 s after Home | Nixie.exe | Python backend | Total |
|---|---|---|---|
| Before, run 1 | 187.4 | 25.6 (+0.6 launcher stub) | 215.0 |
| Before, run 2 | 184.9 | 25.2 (+0.6) | 211.5 |
| After, run 1 | 191.2 | none | **191.2** |
| After, run 2 | 179.6 | none | **179.6** |

Saving: **24 to 32 MB of the total** (about 26 MB being the backend itself); Nixie.exe's own figure moves 5 to 10 MB between
runs, so only the missing process is solid.

**First Play** (season step, then Play; 3 runs each; ms after Play was pressed): the pre-warm had finished by the time the harness
pressed Play in all six runs (it takes 350 to 450 ms after the page opens; the harness takes several seconds between), so this is
the item-page path, not the cold one.

| | Backend running at | Connected at | Playing at |
|---|---|---|---|
| Before (3 runs) | 336 / 343 / 349 | 551 / 453 / 460 | 765 / 574 / 579 |
| After (3 runs) | 326 / 333 / 345 | 433 / 440 / 457 | 555 / 556 / 575 |

No difference beyond run-to-run noise. **The cold Play** (backend never pre-warmed, what a Play from Home now does) is the e2e
harness's `cold_play`, at the backend level: playing **634 ms** after `PlayAsync` against **164 ms** pre-warmed (WAN profile 758 vs 227):
**about 470 to 530 ms slower, once**, until the first item page of the session. Not measured through the full UI.

**Tests:** `MpvPrewarmTests` (2 new: `SignedIn_AloneStartsNothing_TheFirstItemPageStartsItOnce`,
`AnItemPage_BeforeSignIn_OrAfterSignOut_StartsNothing`), `MpvIdleReleaseTests` (updated), `ShellPrewarmTests` (updated, with the page-name rule)
: 19 pass, with `MemoryStage0Tests` 3 pass, on this branch (cherry-picked from wip/mem-backend-lazy-gc; numbers above were measured on wip/optimization-rust). Revert check: with
`SignedIn()` also starting the backend, 3 tests fail (`SignedIn_AloneStartsNothing...`, `ShellPrewarmTests...`, `MpvIdleReleaseTests...`). The e2e harness (the real backend, crash and close handling, `tools\ui-harness\e2e`):
**26 of 26 PASS**, including `cold_play`, `prewarm_*`, `signout_*` and the kill and close scenarios; its driver now calls `ItemPageOpened`
after `SignedIn` (an older Core without it still works).

**Not verified:** a Play through the full UI with no pre-warm (cold, measured only at the backend level); a real server; the other
three themes (the change is shared code, the page rule matches the themed page names by suffix and is unit-tested, not driven in
Cinematic, Editorial and Classic); an installed copy; Silo and Jellyfin Home rows' Play button (no item page): it takes the cold path.

## 4. The Rust rewrite, scoped (written before the heap dump; read with 3b)

**What the numbers say: rewriting the Python backend in Rust is the smallest memory win (about 20 MB of 230 at idle, about
4% with a big library).** The big-memory part is the C# index. Rust earns its keep first there, and it also makes the later
stages possible. Order by saved megabytes per week of work:

| Stage | What | Expected saving | Time (agent-days, in parallel streams) | Risk |
|---|---|---|---|---|
| 0, no Rust | Index compaction in C# (intern strings, drop fields no builder reads, columns instead of records, release the snapshot when no page needs it); GC settings in `runtimeconfig`; trim the working set on minimize and after 60 s idle (rule 5); cap mpv's cache; lazy imports in the backend | 25,000 titles: 451 to about 250 (target; unmeasured). Small library: 204 to about 180. Playing: about -60 | 2 to 3 | Low. Each item has its own test and revert check |
| 1 | `nixie-index`: the index, its saved file and the builders' queries as a Rust library (cdylib) called from C# | Beyond stage 0: 25,000 titles to about 130 (index about 20 MB instead of about 100). Faster load of the saved index | 5 to 7 | Medium: FFI boundary, a second toolchain in the release build, Defender false positives on new native code |
| 2 | The backend in Rust (`nixie-backend.exe`): the bridge protocol, PlaybackInfo, track choice, skips, progress reports, libmpv control | About 20 MB idle; start-up faster; the PyInstaller folder (Python runtime plus wheels) goes away from the package | 8 to 12 | High: 8,700 lines in the bridge modules alone, plus player, skip and Silo `server_call` behavior to match; the backend suite must be ported or run against both |
| 3 | The UI shell off WinUI | Up to 90 MB, only if replaced | The 2.0 spike's question; no go today | Very high: glass, four themes, accessibility, Narrator, all of it again |

- **Go/no-go:** stage 0 goes now. Stage 1 goes if stage 0's measured saving at 25,000 titles is under 40% (if it is
  larger, the index may no longer be the problem). Stage 2 is decided after stage 1, on startup time and package size as
  much as memory. Stage 3 stays a spike (the existing 2.0 criteria).
- **First action in a worktree, 1 day:** a stage 0 branch with the index compaction alone, measured with
  `then-mem-idle.ps1` on `FAKESERVER_BIG_LIBRARY=25000` before and after. That number decides whether stage 1 is worth it.

## 5. Unverified

- All numbers are the harness's fake Silo server and a Debug/Release build on this PC; no installed copy and no real library.
  An installed copy with real posters may differ, mostly in the image decode cost (not measured at scale).
- The cause of the 10x is read from code and from the file size; no heap dump was taken (no dotnet-gcdump here).
- Stage savings are estimates; stage 0's first measurement replaces them.
- Playing was measured at the test pattern's size, not a 4K HDR file.
