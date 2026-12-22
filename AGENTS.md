# AGENTS.md: working on Nixie for Windows

This file is for AI coding agents (and anyone else) changing this repository. People contributing by hand should read
[CONTRIBUTING.md](CONTRIBUTING.md) as well; the two agree. Nixie for TV is a separate app in
[mbustos27/nixie-tv](https://github.com/mbustos27/nixie-tv), with its own guide.

## 1. What Nixie is

Nixie is a Windows app for Jellyfin and Silo servers. You browse in a WinUI 3 interface with four themes, and video
plays in mpv inside Nixie's own window.

- **The UI** (`ui/`, C#, .NET 10, WinUI 3) is a fork of [FluentFin](https://github.com/insomniachi/FluentFin). It
  handles sign-in, servers, browsing, the item pages, settings, the Journal and the player's own controls.
- **The backend** (`backend/`, Python 3.14) is a fork of
  [jellyfin-mpv-shim](https://github.com/jellyfin/jellyfin-mpv-shim). It is the playback engine: PlaybackInfo, direct
  play or transcode, track choice, mpv, skips, trickplay, and progress reports to the server.
- **The bridge:** the UI starts the backend as a child process in a kill-on-close Job Object and talks to it in JSON
  lines over stdin and stdout. The contract is [docs/BRIDGE.md](docs/BRIDGE.md).
- **mpv:** by default the UI runs libmpv in its own process (FluentFin's controls) and the backend attaches to it.
  With mpv's own controls, the backend runs `mpv.exe` embedded in the UI's window.
- **Servers:** Jellyfin (10.11 and 12), and Silo natively since 1.11. On a Silo sign-in every call goes to Silo's own
  API (`/api/v2`) and the backend holds no Silo token: it asks the UI through `server_call` (BRIDGE.md §7,
  [docs/SILO-NATIVE.md](docs/SILO-NATIVE.md), [docs/SILO-PLAYBACK.md](docs/SILO-PLAYBACK.md)).

### The folders that matter

| Folder | What |
|---|---|
| `ui/FluentFin/` | The app: `Views/`, `Controls/`, `Themes/` (Classic, DriveIn, Cinematic, Editorial), `Mpv/` (the player page and libmpv), `Services/` (including the harness's dev-only hooks, `Harness*.cs`), `Strings/en-us/` |
| `ui/FluentFin.Core/` | Everything without XAML: server clients (`Services/ServerClient.cs`, `SiloClient`), the bridge client (`Mpv/`), settings, the Journal, outside lists, updates, `KnownFolders.cs`, `AppVersion.cs` |
| `ui/FluentFin.Core.Tests/`, `ui/FluentFin.Tests/` | The two UI test projects |
| `backend/jellyfin_mpv_shim/` | The shim; bridge mode is `bridge.py` and `bridge_*.py` ([backend/docs/bridge.md](backend/docs/bridge.md)) |
| `backend/tests/`, `backend/tools/bridge_smoke.py` | The backend's suite and the bridge smoke test |
| `tools/ui-harness/` | The off-screen harness (`run-offscreen.ps1`, `offscreen/`), the fake Jellyfin and Silo server (`fakeserver/`), the end-to-end harness (`e2e/`) |
| `tools/gate/` | The basics gate: every basic path, off-screen, on every release build |
| `tools/backend-bench/` | `run_suite.py` and `hidden_run.py`: the only way to run backend tests |
| `tools/qa-servers/` | Local, loopback-only Jellyfin test servers ([docs/QA-SERVERS.md](docs/QA-SERVERS.md)) |
| `tools/release/` | The release build, package checks, installer and upgrade tests |
| `vendor/libmpv/` | Where a dev build finds libmpv (not in git: [vendor/libmpv/VENDORED.md](vendor/libmpv/VENDORED.md)) |
| `site/` | The public site for Cloudflare Pages: download, what's new, roadmap, friend invites ([site/README.md](site/README.md)) |
| `tools/friend-inbox/`, `tools/cloudflare/` | The friend inbox relay (a Cloudflare Worker), and the pinned wrangler and rules its and the site's deploy workflow uses (`.github/workflows/cloudflare.yml`). Agents deploy only when the maintainer asks, and never the relay while its finding in `docs/SECURITY-REVIEW.md` is open |
| `docs/` | Design rules, the protocol, releases, known issues, the roadmap |

C# namespaces, projects and folders stay `FluentFin.*` so upstream merges still apply. The product name is Nixie.

## 2. Build, run and test

You need Windows 10 or 11 x64, the .NET 10 SDK, Python 3.14 and, for the backend's tests, `mpv.exe` on PATH
(`winget install mpv-player.mpv-CI.MSVC`). Run everything from the repository root.

```powershell
py -3.14 -m venv backend\.venv                     # once
backend\.venv\Scripts\pip install -e backend[all]   # once
dotnet build ui\FluentFin.sln -c Debug -p:Platform=x64
```

A fresh mpv or .NET install isn't on the PATH of shells opened before it:

```powershell
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
```

**libmpv.** FluentFin's own player controls need libmpv. Copy a release zip's `app\libmpv\` folder into
`vendor\libmpv\msys2-20261116-mpv-0.42.0-2\`, or pass `-p:LibmpvDir=<folder>` to the build. Without it the app
switches to mpv's controls, which need `mpv.exe` on PATH.

### Tests

Use absolute paths for the Python you hand to any runner: a relative one breaks under another working folder.

```powershell
$py = (Resolve-Path backend\.venv\Scripts\python.exe).Path   # from a worktree: the main checkout's venv
$env:FLUENTFIN_MPV_TEST_PYTHON = $py                          # FluentFin.Tests' fake servers need it

dotnet test ui\FluentFin.Core.Tests
dotnet test ui\FluentFin.Tests -p:Platform=x64
```

- Neither test project is in `FluentFin.sln`, so building the solution doesn't rebuild them. Let `dotnet test` build
  them; never use `--no-build`. `FluentFin.Tests` does not build without `-p:Platform=x64`.
- `FluentFin.Core.Tests` also runs on Linux (a cloud container): the commands, the rules for a new test and every test skipped
  there are in [docs/CORE-TESTS-LINUX.md](docs/CORE-TESTS-LINUX.md).
- Tests in the categories `LiveOutside`, `LiveIndex` and `LiveTrending` are opt-in live checks. Leave them off unless
  you are asked to run one.

**The backend runs off-screen only.** Importing `player.py` opens real mpv windows, which stay on the desktop after
the run. A bare `python -m unittest` or `bridge_smoke.py` on a desktop stops at once with exit status 3
(`backend/jellyfin_mpv_shim/offscreen_guard.py`). `NIXIE_TESTS_ON_DESKTOP=1` exists for a person at their own desktop.
Agents never set it.

```powershell
# the whole suite, in parallel
& $py tools\backend-bench\run_suite.py --root backend --python $py --sandbox <scratch>\env --log <scratch>\suite.log
# some modules, serially
& $py tools\backend-bench\run_suite.py --root backend --python $py --sandbox <scratch>\env --log <scratch>\suite.log `
    --serial -- -k test_bridge -k test_window_embed
# the bridge smoke test
& $py -I tools\backend-bench\hidden_run.py --log <scratch>\smoke.log --env APPDATA=<scratch>\a `
    --env LOCALAPPDATA=<scratch>\l -- $py backend\tools\bridge_smoke.py --this-checkout --out <scratch>\out
# the end-to-end harness: the UI's close and crash handling against the real backend
tools\ui-harness\e2e\run.ps1 -Out <scratch> -Python $py
```

- Always pass `--sandbox`. Its default is a folder inside the repository.
- **Known failures:** 8 environmental ones (`test_mpvtk_pilfont` x2, `test_audio_settings` x6). Long modules such as
  `test_shell_*` can pass the 300 s per-module limit on a busy PC: rerun one alone before calling it a regression
  (`run_suite.py ... --serial --timeout 1500 -- -k <module>`).
- Run the e2e harness after any change to crash, close or report handling, on either side.
- `backend/STARTHERE.md` comes from upstream. Its required-reading table applies before you edit backend player code.
  Its commands (`xvfb-run`, `gen_pkg.sh`, `build-win.bat`) are not how Nixie builds or tests.

### Data folders

| Copy | Program | Data |
|---|---|---|
| Installed (MSI, per user) | `%LOCALAPPDATA%\Programs\Nixie` | `%LOCALAPPDATA%\Nixie` |
| Portable zip | where it was unzipped | `%LOCALAPPDATA%\Nixie` |
| Dev build, from `run-dev.ps1` | `ui\FluentFin\bin\x64\Debug\net10.0-windows10.0.19041.0\Nixie.exe` | `%LOCALAPPDATA%\Nixie-dev`, its own (`-DataDir`, `FLUENTFIN_MPV_DATA_DIR`; `-SharedData` for the installed copy's) |
| Dev build, started any other way | the same | **`%LOCALAPPDATA%\Nixie`, the installed copy's**, unless given `--data-dir` or `FLUENTFIN_MPV_DATA_DIR` |
| Harness run | `-Exe`, or what `-Build` made | `-DataDir` (the harness refuses the real folders) |

The data folder holds `LocalSettings.json` (saved servers and sign-ins), `Logs\`, the Journal and `mpv-backend\` (the
backend's `conf.json` and `mpv.conf`). The old names `Seaglass` and `FluentFinMpv` are copied once to `Nixie` and
left as they were (never into a folder given with `--data-dir`).

`run-dev.ps1` gives the dev build its own data folder, so it never reads or changes an installed Nixie's. `Nixie.exe`
itself picks its folder the same way whatever build it is: started by hand, from Visual Studio or by another script, a
dev build uses the installed copy's folder unless given `Nixie.exe --data-dir <folder>` or `FLUENTFIN_MPV_DATA_DIR`:

```powershell
.\run-dev.ps1                          # build (Debug) and launch, on %LOCALAPPDATA%\Nixie-dev
.\run-dev.ps1 -SelfTest                # play mpv's test pattern in the player page, with no server
.\run-dev.ps1 -NoBuild -DataDir <scratch>\nixie-data
.\run-dev.ps1 -DryRun                  # say what it would start, and on which data folder; nothing else
```

`run-dev.ps1` opens a window on the desktop and first closes any running copy of this checkout's dev build. Agents use
the off-screen harness instead, unless a person asks for `run-dev.ps1`.

## 3. The off-screen harness and the basics gate

`tools\ui-harness\run-offscreen.ps1` runs the real `Nixie.exe` on a private desktop, inside a kill-on-close job, with
its own data folder. It runs against the fake server (or a local QA server), with the real backend and silent mpv. It
signs in by Quick Connect, drives the app through UI Automation and posted messages (never `SendInput`), and writes
screenshots, accessibility scans and `result.json`. Nothing reaches the user's desktop. Every option is in
[tools/README.md](tools/README.md).

```powershell
$env:NIXIE_LAYOUT = 'Cinematic'
tools\ui-harness\run-offscreen.ps1 -DataDir <scratch>\data -Out <scratch>\run -Python $py -Build `
    -Script home,nav:Settings,close -NoA11y
```

**The lock.**
- Every off-screen run of Nixie takes a slot through `run-offscreen.ps1`. A script that isn't a `run-offscreen.ps1`
  run takes one with `offscreen\prepare.ps1`'s `Enter-HarnessRunSlot` and `Exit-HarnessRunSlot`.
- There are `NIXIE_HARNESS_PARALLEL` slots (1 to 8, default 3), named mutexes shared by every checkout on the PC. A
  run also waits for `NIXIE_HARNESS_MIN_FREE_GB` of free memory.
- Never copy the harness into a lock-free variant, and never start Nixie under `hidden_run.py` yourself.
- Don't raise the slot count unless the maintainer asks. If you wait too long for a slot, say so instead of going
  around the lock.

**The four themes:** `NIXIE_LAYOUT` = `DriveIn` (the app's default), `Cinematic`, `Editorial` or `Classic`. Each one
lays out Home, the item pages and the player's controls its own way. `NIXIE_THEME` = `Dark` or `Light` picks the app
theme. Check a visible change in all four, in dark and light.

**Data shapes:** the fake server takes `FAKESERVER_*` variables (for example `FAKESERVER_BIG_SERIES=24x13`,
`FAKESERVER_COLLECTIONS=1`); Silo runs on its profiles (`NIXIE_FAKE_PROFILE=silo` or `silo-native`); `-QaServer
10.11|12` runs against a local QA Jellyfin.

### The basics gate

[tools/gate/README.md](tools/gate/README.md) has the full reference. The gate runs every check of
`tools\gate\manifest\*.psd1` in the themes it names, one job per check and theme, through the harness's slots.

```powershell
tools\gate\run-gate.ps1 -List                                    # parse every manifest, show the checks
tools\gate\run-gate.ps1 -Exe <Nixie.exe> -Out <scratch> -Python $py -Checks <id> -Themes Classic
powershell -NoProfile -ExecutionPolicy Bypass -File tools\gate\test_gate.ps1 -Out <scratch>   # the runner's own tests
```

**Adding a check:**
1. Write `tools\gate\checks\<class>-<name>.ps1`, or register an existing `offscreen\then-*.ps1` as it is.
   - `offscreen\drive.ps1` dot-sources a `then` script. Load the helpers with
     `. (Join-Path $PSScriptRoot '..\gate-common.ps1')`.
   - Don't reuse `drive.ps1`'s variable names at the top level (`offscreen\test_then_names.ps1` checks this).
2. Report with `Check "<id>: <what the user sees>" $ok $detail`.
   - Assert what is drawn and reached: focus, the page shown, opacity and Visibility together, bounds with no overlap
     or clipping. Never an internal flag.
   - Use the sizes from `Get-GateSizes` and `Set-GateSize`, and `Invoke-GateLiveResize` for a live resize.
3. Add an entry to your own manifest file, `tools\gate\manifest\<owner>.psd1`. There is one file per owner, so two
   streams never edit the same file.
   - The fields: `Id`, `Class`, `Owner`, `What`, `Kind`, `Then` or `Script`, `Steps`, `Env`, `Themes`, `Sizes`,
     `Minutes`, `Dev`, and an optional `Tier`.
   - `Fails173` says what fails on the build without the fix: the check's revert check.
4. Run `-List`, run the check in each of its themes, then do the revert check: `-Exe <the older build> -Backend <its
   backend> -Checks <id> -Themes Classic`. Record that it fails, and why.

A fix to a basic path (design rule 12) adds a permanent gate check. Checks marked `Dev = $true` need a dev build:
release packages ignore the harness's hooks.

**A flake** is a failure that passes when that one check is run again alone (`-Checks <id> -Themes <theme>`). Rerun
only that check, never the whole gate, and record it. A failure that repeats when run alone is a real failure.

**Checks that depend on the display:**
- `max` means maximized on the monitor the run gets: 2560 x 1392 only when a 2560 x 1440 monitor is on. With smaller
  or sleeping monitors, the row checks run at a smaller size and can fail for that reason alone.
- A monitor that drops off (powered off or asleep) makes Windows minimize the window. `drive.ps1` records it in
  `display.events`, and the gate reruns that job once.
- 150% DPI can't be set off-screen; the gate runs at the PC's own scale and names it.
- Never change the display mode, scaling or monitors to make a check run. Say which checks ran at which size, and
  rerun the display-dependent ones when the display is back.

## 4. Rules for every change

**The design rules** ([docs/DESIGN-RULES.md](docs/DESIGN-RULES.md); each comes from a real bug):
1. The first screen waits only for what it shows. Saved data comes first; background work starts after.
2. Time new paths against a real Jellyfin at scale (the QA servers, or a throwaway one with about 25,000 items).
   Timings from the fake don't count.
3. No whole-library work between a key press and its answer.
4. Nothing destructive runs on "not loaded yet".
5. Sleep, standby, minimize and offline release players, sockets and timers, and retries back off.
6. Device facts come from the real source (the display mode, not the UI size). Test 4K, HDR and Dolby Vision.
7. Views open at their final size, with no jump.
8. Every page has a way up to its parent, whatever opened it.
9. A switch turned off also stops the work it started.
10. Detailed logs record the durations of paths users wait on: durations only, no titles or names.
11. The user is not the server's admin. See section 5.
12. Every basic path is a release gate, at real shape: each sign-in method across a restart, servers, menus, rows,
    the player's controls, the top bar, text that fits.

The visual rules (glass, tokens, motion) are in [docs/design/DESIGN.md](docs/design/DESIGN.md).

**Tests come with every change.**
- Every fix has a test that fails without it. Revert the fix in a scratch copy, see the test fail, and say so.
- Where a reviewer left a repro, run it before and after.
- One revert check per fix is enough. No mutation runs unless a maintainer asks.

**Try what users will do:**
- **Input order:** keyboard first, right after navigation (focus still where the last page left it); mouse first;
  mixed sequences; held keys auto-repeating; double clicks; gamepad.
- **Ways out:** every mode or flag you add has a way out by each kind of input, and on leaving the page. Test the
  way out.
- **Seams:** all four themes; a theme switch mid-state; R to refresh; leaving and coming back; the app losing and
  regaining activation.
- **Window states:** windowed, maximized, full screen, resized, another DPI.
- **Menus:** each menu item does what it says and nothing else (no navigation, no click reaching what's under it).
- **Data:** null, empty, 1 and 10,000 items; seasons of 13 to 24 episodes; long names; 2 servers; 2 users.
- **Outside services** (GitHub, YouTube, TMDb, Trakt and the others in [PRIVACY.md](PRIVACY.md)): check their current
  documented rules, verify once against the real public endpoint (read-only and muted), show Nixie's own message for
  every refusal, and add an opt-in live check next to the fake.

**The bridge protocol is the contract.**
- Change [docs/BRIDGE.md](docs/BRIDGE.md) first, then both sides in the same change, with tests on both sides.
- The backend's stdout carries protocol only; anything else goes to stderr or the log.
- **One reporter:** with the mpv player, only the backend reports playback to the server. The one exception is
  BRIDGE.md §6's crash rule.

**Keep upstream mergeable.**
- Keep diffs to upstream files small, and mark them with a comment (`fluentfin-mpv:` or `Nixie <version>:`). The base
  commits are in [docs/UPSTREAM.md](docs/UPSTREAM.md).
- `ui/CLAUDE.md` is upstream FluentFin's. Its graphify steps don't apply here (there is no `graphify-out`). Leave the
  file as it is.

**Words.**
- US English (color, favorite, license), even where older docs differ.
- Sentence case in UI text ("Continue watching", not "Continue Watching").
- Plain words, and a Narrator name on every control.
- Say "the server" or "the server you use", never "your server".
- An error says what Nixie couldn't do and what the user can do on this PC. It keeps showing the saved copy.

## 5. Secrets and privacy

The repository is public.
- **Never log, print, commit or paste** tokens, passwords, Quick Connect codes, API keys, server addresses, user
  names, PC names or home-folder paths. That covers code, tests, docs, screenshots, commit messages and anything you
  report.
- **A token never leaves the `connect` message:** not argv, not the environment, not logs, not events.
- **Redaction** ([BridgeRedaction.cs](ui/FluentFin.Core/Mpv/BridgeRedaction.cs) and the backend's log sanitizing):
  - masked: `accessToken`, `api_key=`, `X-Emby-Token` and `Authorization` values; on Silo, `st=`, `token=`,
    `X-Profile-Token` and every value of a `headers` object;
  - keep `BridgeRedactionTests`, `BridgeRedactionSiloTests` and the backend's `test_log_sanitization` passing, and
    extend them when you add a credential;
  - never give mpv a `log-file`: it writes request headers, token included.
- **Never use a real server.** Test only against the fake server and the local QA servers.
  - No requests to someone's own server, not even read-only probes.
  - Never type or send a password to a real server. On the QA servers the tools approve Quick Connect.
  - The QA accounts file lives outside the repository. Never print it.
- **The user is not the server's admin** (design rule 11):
  - no advice, doc or app text sends anyone to the server's dashboard, logs, scans, plugins, metadata or restarts;
  - problems are diagnosed from Nixie's own logs and a test server;
  - test as an ordinary user (the QA servers' ordinary user, or the fake server's `--not-admin`).
- **Outside keys** come from environment variables, set on the release build PC and as GitHub repository
  secrets for `release.yml`:
  - `NIXIE_TMDB_TOKEN`, and `NIXIE_TRAKT_CLIENT_ID` (else `NIXIE_LIVE_TRAKT_CLIENT_ID`);
  - the build writes them into `Nixie.dll` only, and a gate fails it if they show up anywhere else;
  - check that one is set by its length or prefix only, never by printing it;
  - never put a key in the repository, a test, or a command line someone can read.
- Opt-in live checks (`NIXIE_LIVE_*`, `tools\live\`) stay off by default. Run one only when asked: read-only and muted.

## 6. Releases

**Kinds** (the release rules in [docs/ROADMAP.md](docs/ROADMAP.md)):
- **Feature releases** (1.13, 1.14) carry their planned features only.
- **Fix releases** (x.y.1, then x.y.2 and so on) clear the fix queue in [docs/KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md).
- **Hotfixes:** a Blocker ships at once as a hotfix from the last release; the maintainer may hotfix a Major too.

**Triage of every finding:** a Blocker becomes a hotfix; a Major in a feature's own new code is fixed before that
feature merges; everything else goes to the fix queue and doesn't hold the feature.

**Checks per release:** run what the change touches. All four themes only where two changes meet, or for shared code
(the player, the bridge, the shell, navigation). The basics gate on the release package always runs.

**Every release ships an installer:**
- `Nixie-<version>-win-x64.msi` and the portable `.zip`, each with its `.sha256`;
- the corresponding sources;
- a `Seaglass-<version>-win-x64.msi` copy for old updaters.

The steps ([docs/RELEASE.md](docs/RELEASE.md) has the details):
1. **Version:** set it in `ui\FluentFin\FluentFin.csproj`, `ui\FluentFin\Package.appxmanifest`,
   `ui\FluentFin.Tests\AppVersionTests.cs` and `build-release.ps1`'s `-Version` default. Add a `CHANGELOG.md` section.
2. **Build** from a clean `main` with the suites passing:
   `.\tools\release\build-release.ps1 -RequireProductionTraktId -RequireAppTmdbToken`.
3. **Verify:** `.\tools\release\verify-package.ps1 -Zip dist\Nixie-<version>-win-x64.zip -Out <scratch>`. This
   includes the basics gate. Then a local Defender scan. Never upload release files to an online scanner without the
   maintainer's OK.
4. **Upgrade test** in Windows Sandbox, run by the maintainer. Agents run `upgrade-test-sandbox.ps1` only with
   `-DryRun`, and never run `upgrade-test.ps1`, which installs into the current Windows account.
5. **Publish** (the maintainer): tag `v<version>`, then the GitHub release with its assets.

**Desktop and TV keep pace.** Every desktop release has a matching Nixie for TV release
([mbustos27/nixie-tv](https://github.com/mbustos27/nixie-tv)) with the same features, as far as a TV and remote
allow. A user-visible change here needs its TV counterpart planned.

**CHANGELOG style:**
- A `## <version>` heading, then one line saying what the release is ("A hotfix: ...", "A fix release: ...").
- Bullets that open with a bold sentence saying what changed for the viewer, in plain words, then why.
- A **Verified** part: tests with counts, the review, the gate, the Defender scan.
- Known limits point to KNOWN-ISSUES.
- No server names, user names or titles from anyone's library.
- The GitHub release notes and the app's "What's new" are this section, so keep it to simple Markdown.

## 7. How agents work here

- **Work in a git worktree** on a `wip/<topic>` branch, never on `main`:
  `git worktree add ..\nixie-wt\<topic> -b wip/<topic> main`.
  - A worktree has no venv: use the main checkout's Python, by absolute path.
  - libmpv isn't in git: pass `-p:LibmpvDir=<folder>` to builds, or `-LibmpvDir` / `NIXIE_LIBMPV_DIR` to the gate.
- **Never push**, and don't create, rename or delete anything on GitHub (repositories, tags, releases) unless asked.
  Maintainers review, merge and push.
- **Never create a repository named `fluentfin-mpv`** under the `mbustos27` account. The old name redirects to
  `mbustos27/nixie`, and installed copies before 1.7.1 find their updates through that redirect.
- **Commit only when asked.**
  - Keep each commit to one topic.
  - Write the message in a file outside the repository and use `git commit -F <file>`: a subject line, then what
    changed, why, and the tests run with their counts.
  - Stage files by name, never `git add -A`.
  - Never commit `docs/reports/`, `docs/research_notes/` or `docs/bughunt/` (local working notes), build output,
    screenshots under `shots/`, videos or logs.
  - Never amend or rewrite commits that aren't yours, and don't skip hooks.
- **End only processes you started.** Prove it with the Process object or handle you started, membership in your own
  Job Object, or a unique marker in the command line (your scratch folder) together with a start time after your
  script began. Never end a process by name, and never by a parent-pid walk alone (Windows reuses pids). If something
  else was ended, say so at once.
- **Never touch an installed Nixie or its data folder** (`%LOCALAPPDATA%\Programs\Nixie`, `%LOCALAPPDATA%\Nixie`,
  `Seaglass`, `FluentFinMpv`): don't start it, close it, update it, or read or write its files. Dev and test runs use
  `--data-dir` (or `-DataDir`) in a scratch folder outside the repository; clean up what you made.
- **The harness's dev hooks never run in a release build.** `Services/Harness*.cs` and the other harness switches
  (`NIXIE_HARNESS_POINTER`, `FLUENTFIN_MPV_GLASS_ALWAYS_ACTIVE`, `NIXIE_UPDATE_API`, `NIXIE_TRAILER_EMBED_BASE`,
  `NIXIE_PRESETS`) listen only in a dev build under the harness.
  - Every hook checks `AppVersion.IsReleasePackage` and stays inert in a release package.
  - A new hook does the same, with a test that a release build ignores it.
- **Nothing visible on the user's desktop:** no windows, no sound, no input. Tell the user before anything that must
  show (the Sandbox test does).

## 8. Controlling a running Nixie

**Nothing exists for this today.**
- Agents must not drive someone's running Nixie: no UI Automation, posted messages, `SendInput`, harness hooks or
  edits to its settings file.
- The harness drives only the copies it starts itself, on a private desktop, with their own data folders.
- Don't build an ad-hoc control channel.

**Planned:** command-line control, a `nixiectl` command that talks to Nixie over a local named pipe.
- Off by default: a switch in Settings turns it on, and only the same Windows account can open the pipe.
- It covers what's playing, play and pause, seek, tracks, search, resume and update. It never handles sign-in,
  servers, deleting, or any secret.
- Status: the "Command-line control" row of [docs/ROADMAP.md](docs/ROADMAP.md). This section will say how to use it
  once it ships.

## 9. Where to find things

| Need | Read |
|---|---|
| What the app does, every key | [docs/FEATURES.md](docs/FEATURES.md), [docs/SHORTCUTS.md](docs/SHORTCUTS.md) |
| The UI-backend protocol | [docs/BRIDGE.md](docs/BRIDGE.md), [backend/docs/bridge.md](backend/docs/bridge.md) |
| Design rules, visual rules | [docs/DESIGN-RULES.md](docs/DESIGN-RULES.md), [docs/design/DESIGN.md](docs/design/DESIGN.md) |
| Silo | [docs/SILO-NATIVE.md](docs/SILO-NATIVE.md), [docs/SILO-PLAYBACK.md](docs/SILO-PLAYBACK.md) |
| Test tools and harnesses | [tools/README.md](tools/README.md), [tools/gate/README.md](tools/gate/README.md), [docs/QA-SERVERS.md](docs/QA-SERVERS.md) |
| Backend internals (read before editing player code) | [backend/STARTHERE.md](backend/STARTHERE.md) and the docs it marks required |
| What's open, the fix queue, hand checks | [docs/KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md) |
| What's planned, the release rules | [docs/ROADMAP.md](docs/ROADMAP.md) |
| Releases | [docs/RELEASE.md](docs/RELEASE.md), [CHANGELOG.md](CHANGELOG.md), [tools/release/VENDORED.md](tools/release/VENDORED.md) |
| Upstream | [docs/UPSTREAM.md](docs/UPSTREAM.md) |
| Privacy, security, contributing | [PRIVACY.md](PRIVACY.md), [SECURITY.md](SECURITY.md), [CONTRIBUTING.md](CONTRIBUTING.md) |
| The TV journal's design | [docs/JOURNAL.md](docs/JOURNAL.md) |
