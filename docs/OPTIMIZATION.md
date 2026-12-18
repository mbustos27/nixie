# Optimization: memory first, and what Rust is for

Measured and written 2026-12-18, 9:40 AM, on wip/optimization-rust (from main a2890f4f). The owner's report: Nixie holds a lot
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

## 4. The Rust rewrite, scoped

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
