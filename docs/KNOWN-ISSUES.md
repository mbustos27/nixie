# Known issues at the integration baseline

Recorded at the baseline commit (2026-11-14), after seven review/fix rounds on each side.
The final pre-commit reviews found nothing of medium severity or above left open; everything
below is low severity, an accepted cost of the contract, or not verified yet. Each entry
says where it lives so it can be picked up later. Entries marked "fixed" say what is left.

## Nixie 1.26.1: left open on Jellyfin

- A mark by hand, or Remove from Continue watching, in the moment a short play's place is being written can get the place back.
- After a sign-out, up to two reads of a short play's place can still go out.
- With "Ads and previews the server marks" off, the backend sends no Preview segments, so a preview after the credits counts as a scene.

- **Up next on Home after an unwatched episode inside a rewatch.** Home's Up next is Jellyfin's own answer. Its rewatch half names only
  episodes already watched, so with an unwatched one next (a season started over, one skipped the first time) Home's card is
  past it. The show's page is right (`JellyfinRewatch`, `ItemPlay.StartIndex`). Home would need that show's episodes: one more request
  for each show on the row.
- **A watched episode played again for a minute.** Jellyfin 12 keeps it marked watched, dates it now and clears its place, and
  nothing in its answer tells that from one played to its end. So Play goes on with the episode after it, and its place isn't kept
  (`RecentPlays.KeepPlaceAsync` leaves a watched title alone: another device may have finished it).
- **A short play's place after a quality or track change.** The half minute is counted from the change on.
- **Two people on one account.** One is further on in a show, the other starts it again from the first season: that is a rewatch to
  Nixie, so the first one's Play goes on where the other is. Nothing in Jellyfin's answer tells the two apart.
- **Seasons watched out of order, with an episode started twice.** Jellyfin counts starts. When one of the last two episodes was opened
  twice the first time, an earlier season watched after a later one counts as a rewatch (`JellyfinRewatch`).

## Nixie 1.26.1: left open in a watch party

- **A scene after the credits, when the friend's side leads.** An older Nixie, or Nixie TV, moves on to the next episode ten seconds into
  the credits. When that side leads, this one follows it to the next episode (`WatchParty` starts the title the leader went on to), so
  neither sees the scene. When this side leads, both stay for it.

## Nixie 1.15.1: Home fixes (wip/home-fix-1.15.1)

- **Watch tonight repeated shows and held the hero's.** Silo sends several episodes of one show; each drew the show's poster. Now one card per show (the first, in Silo's order), and the shows the hero, Up next and Continue watching hold leave the row (kept if one card is left). Tests: SiloUsedMoreTests (2), HomeTitlesTests. Gate: home-repeats-silo.
- **A Made by Nixie row could be mostly blank tiles.** Titles with no poster filled it. Now titles with a poster lead (a franchise or an award keeps its order); one without follows only to reach 3 cards. Tests: HomeTitlesTests.
- **Cards past the first 12 of a row could stay blank on Silo.** The ask reads 12 picture addresses inline; the rest are read behind the row (same session budget, pauses and cap) and each card is made again in place. Tests: SiloIndexReadsTests (2). Left: not seen on screen (the fake keeps the addresses across a restart).

## Nixie 1.14.5: left open

- **Big libraries at 190,000 titles.** While the library loads, the window still holds now and then, up to about 2 s
  (16 holds over 100 ms in the Silo 190k gate check), at moments the paging doesn't cause. Suspects: memory (16 to 23 MB
  per 1,000 titles) and the library index reading the same library alongside. A filter change at 190,000 titles holds
  the window 120 to 380 ms, about 150 ms of it the Filter menu's counts made again over every title. The
  libflow-silo-190k and libflow-190k checks report these holds rather than fail on them.
- **Two windows and the server list.** Two windows that both change the server list or sign in each save the whole list;
  the later one wins (Settings.cs:90/239, JellyfinAuthenticationService.cs:574/600, SiloSessions.cs:855/875,
  SiloSessions.Native.cs:193).
- **Pop-up messages on older Jellyfin.** Jellyfin 10.11 and older don't say who sent a pop-up message, so Nixie 1.14.5
  shows none of them on those servers, even from your own phone.
## Fix queue (next fix release)
For the next fix release now: 1.7.5 took this whole queue but the lines below (its section lists each item with its fix
and test); its bug hunt's queued items are first below, and what 1.7.5 itself left is in its section's Left. 1.8.0 was
a feature release (Collections, better) and took none of it; what it left is in its section's Left, and it fixed two
older bugs on the way (Home saved under another server, from 1.7.5's Left, and a start ended by another copy's
install, since 1.5). 1.7.4 was
the basics release (its section) and took none of it; 1.7.3 took Made by Nixie's four P0s, 1.7.1's queue, the rule 11
sweep and the rename's code constants (its section).

**1.15 (Seek and sleep), left open after its review and bug hunt** (none held the release; the Majors were fixed):

- Still watching: Continue pressed at the very end can advance twice; gamepad stick drift counts as input and can keep
  the question from ever coming; right and middle clicks and the mouse's Back button don't count as input; a Next or
  Previous that never changes the item leaves the count reset flag set; no log line says whether it asked, was answered
  or timed out.
- Frame previews: the reader doesn't copy the main player's TLS and network settings; the context record's text form
  holds the stream address (nothing logs it); a path containing "hls" or "remux" is refused as not direct play; three
  timeouts turn previews off for the whole play; a slow link can make a pause wait up to 3 seconds while the reader
  stops; the picture can be up to 10 seconds from the labeled time; the Settings words don't say the reader opens a
  second connection.
- Report a problem: the button waits up to 4 seconds for the server with nothing shown, a double click can open two
  tabs, and Save a log reads on the UI thread.
- Frame previews on Silo are off until a QA Silo server can measure what a second reader costs.
- The Journal loads every entry at once (not measured with a large journal).

**Fixed in 1.7.5** (its section): everything 1.7.3 left (BH-171-m5; streams I's, B's, M1's and M2's Minors; the
integration's four), the 1.7.0 bug hunt's BH-170-q2, q3 and q5, Drive-in's item board under 1400 px, the 1.6.1 bug
hunt's BH-161-q1 to q4, a window opened while the copy's last one is still closing (`ClaimWindow`), Home's row names,
the 1.5.1 bug hunt's BH-151-m4 and m8, the skip rule mid-episode (`refresh_rules`), the sign-in ending's words, the
Collections page's arrival focus and Save as playlist's check by name. Settled with no change to the app: Check now
after the release notes (the harness's click missed the button out of view), Trakt's empty-body GET with
`Content-Type` (Trakt takes it: 1.7.5's live check) and `CollectionViewModel.Nixie.cs:220` (1.7.3 had already fixed
it). ShelfRow's keyboard jump has its cause (a UI Automation scroll only) and moved to 1.7.5's Left. Drive-in's Up next
count was fixed in 1.7.3 (its stream C).

**Checked in the code, 2026-12-21:** much of the list below, and of 1.15's above, was fixed since and stayed on the list. Fixed: from 1.15,
the stick drift, the right, middle and Back clicks, Report a problem's wait and double click, Save a log on the UI thread, the reader's TLS
settings and its Settings words; BH-1123-m1 to m4; BH-175-m3, m4 and q2 to q4; 1.8.0's nits BH-180-q2 to q4; the raw words of a refused start;
where a rating is kept; the genre read across sign-ins; the watchlist row's keyboard. Still open: a film has no stars on Jellyfin; a
person's first row is cut at its top at 900 x 600 (seen again off-screen: the page opens scrolled to the focused card plus its 24 px margin). The
rest wasn't looked at. The Journal's sync line, cut at its left there, is fixed.

Still queued:
- From 1.12.5's checks and its pre-release bug hunt (the 1.12.5 section, "Queued for the next fix release"): nine Minors,
  BH-1123-m1 to m5 and four found by the feature review, and a gap in the fake server; and for 1.13, a test for the
  touch and pen fix's wiring (its item 7).
- From the 1.7.5 bug hunt (`docs\reports\Bug hunt 2026-11-24 (1.7.5).md`, on `5853c835`; its new Major, BH-175-M1, was
  fixed before the build: the 1.7.5 section):
  - **BH-175-M2: CLOSED by 1.12.5's checks** (its section: collection, film, Back, 25 rounds by keys in Classic, 0.5 MB
    a round). It was a Major (older: 1.7.3 the same): a film page opened from a collection costs 6 to 15 MB of private
    bytes that never come back, though no page stays alive. Collection, film, Back, 25 rounds in Classic: about 12.4 MB
    a round on 1.7.5's candidate (334 to 643 MB), about 15 MB on 1.7.3, and 6 to 8 MB a round once BH-175-M1 was
    fixed. The cause isn't found: native memory, or managed memory no page holds (decoded pictures, the backdrop's
    composition surfaces, a static cache). Take a memory snapshot over 20 rounds (WPR, or `dotnet-gcdump` and VMMap);
    the leak check should then bound private bytes over N rounds (say, under 3 MB a round after the first five).
  - BH-175-m3 (Minor, reasoned): a title removed from a film or show library while one is added to a library the index
    skips (a mixed library) keeps the removed title in Made by Nixie until the day's read. The server's check counts
    films and shows in every library (`JellyfinClient_Index.cs:105-121`), the titles saved since are read from the
    indexed libraries only (`:135-140`), so `before + added == after` holds (`IndexRead.cs:249`). Fix: count the check
    over the indexed libraries only, or read incrementally only when every library is indexed. Check: a fifth case in
    `ALibraryChange_TheTitlesSavedSinceCantExplain_ReadsEveryTitle`.
  - BH-175-m4 (Minor, reasoned): closing during a film and reopening at once with a saved password can lose the resume
    position. The close frees the window's device slot first (`CloseSequence.cs:24`), so the new copy takes the same
    device id; signing in by name ends the older sessions of that device and user, and the closing copy's Stopped
    report is refused. Its recovery (`RecentPlays._owed`, `:140`) lives in memory and dies with that process. Fix: free
    the slot after the backend's reports (`WaitForReportsAsync`), or resume a saved token before signing in by name.
    Check: g4's lifecycle quick restart with a password sign-in and a film playing.
  - BH-175-q1 (nit, harness): the leak counter (`NavigationService.CountLivePages`, `:833`) counts a page kept whole
    once per visit ("LibraryPage 37" after 74 moves), so a leak check on Home, a library or search would fail falsely.
    Skip an instance already held.
  - BH-175-q2 (nit): `LoadState.RefreshBehindAsync` checks its run only for `Set(outcome)`; `MovieViewModel.Returned`
    and `SeriesViewModel.Returned` write before that, so an older refresh behind that ends last overwrites a newer one.
  - BH-175-q3 (nit): `NavigationService.Replay` publishes old changes again to every listener, and
    `RecentPlays.OnUserDataChanged` drops a place still owed on any change, so a Back to a page kept from before a mark
    can drop a refused stop's place before Sign in again sends it.
  - BH-175-q4 (nit, fake): the fake server ignores `MinDateLastSaved`, so no harness or gate run takes the incremental
    read, and only the throwaway 12.4 was checked to honour the filter, not 10.11. Fix: the fake honours it, and
    `LiveIndexTests` gets the 10.11 QA server.
- From the 1.7 streams (2026-11-21), noted, not faults:
  - Trakt's box office is asked again daily, though it changes once a week: Trakt's lists are kept at most a day
    (`ui\FluentFin.Core\Outside\TraktLists.cs`, `FreshUntil`, its Use Policy), so it is one request a day while Trakt
    is on. Found by stream T; noted so nobody "fixes" it into a week-old list.
  - Wikidata's lists have few Golden Globe, BAFTA and César winners (Wikidata's own gaps); the Awards row shows what it
    has. Found by stream K's live check.
- Left out of 1.5.1, 1.6.1, 1.7.0 and 1.7.5 (a feature):
  - **Music in search, with playback** (BH-151-M2): songs and albums were taken out of search because nothing plays
    them.
- From the 1.6.1 streams:
  - Two windows of one copy (each its own device id): unit tests only (the window slots). No harness run opens a second
    window; since 1.7.5 the gate's lifecycle check restarts with the old copy still in its close (one device id).
- From 1.8.1's back stream (`wip/181-back`), left open:
  - Drive-in's Home kept whole is slow to come back under load: its own layout. In the branch's gate run (three gate
    jobs at once, beside other runs) Back to it at 1280 x 720 put its place back in 1,565 ms ("home's Loaded 1372, ...
    rows tall enough 1560"); the same Home visit before it made its Made by Nixie rows in 1,682 ms, against 189 ms
    elsewhere in that run. 1.8.0's code does the same: Drive-in, home, 1280 x 720 and max in turn, two runs side by side
    at 4:44 PM: 1.8.0 placed it in 205 to 667 ms ("home's Loaded" 95 to 540), the branch in 270 to 743 ms (93 to 637).
    In the back check's whole sequence, alone on this PC (one gate job, 5:35 and 5:49 PM), the branch put it back in
    1,242 ms ("home's Loaded 1094") and 1.8.0's code in 1,142 ms ("home's Loaded 991"): each time the Home visit just
    before made its lineup in 1.4 and 1.9 s ("made in 1410 / 1860 ms from the index in memory", against about 150 ms at
    the run's start), so the app is slow there late in a long run (not traced: most likely the heap after many pages,
    BH-175-M2's ground, the mem stream's). Side by side, the Collections cell then the Home cell: without the kept
    Collections page 194, 284 and 773 ms, with it 206, 462 and 681 ms. Not the branch's, but the cell sits at the 1.2 s
    limit in Drive-in at 1280 x 720: it failed the branch's three full runs (1,269 to 1,565 ms) and passed 1.8.0's one
    (1,178 ms).
  - Editorial's library at max (1.7.5's release gate: Back put the grid at 1,253 px, then it moved to 302 px): never
    reproduced here (1.8.0's code: 10 of 10 at max on a 1920 monitor, 8 of 8 at 2560 x 1392). The branch holds the
    grid's bring-into-view and the bar's clearance until Back's scroll lands, by the collection page's rule, and logs
    "[perf] back: EditorialLibraryPage held ... while its place landed" when it does; in the gate's six Editorial Backs
    it never engaged. So nothing shows the fix works yet: the next gate run's Editorial library at max, with that line,
    decides.
  - Drive-in's series page at 1280 x 720: Back's scroll lands 70 px low (434 to 504 px) as the episode row left from is
    brought into view; the back check fails it on its 48 px tolerance. 1.8.0's code the same (2 of 3 cells).
  - The back check's misses under load: the app's own times are in each row now ("the app: ..."). The branch's gate run
    on `87b11835` had the series and film pages without a place line of their own (only "shown as it was", the view
    model's part: Classic's film page at 1,340 ms and Drive-in's series at 1,321 ms by the check had no app time to
    compare); `43351cee` gives the item pages one.

## Hand checks, recorded
From 1.5, one line per check and release: pass, fail, or not run. They need a real desktop and real hands (off-screen
runs post keys and cannot move the real cursor or hear sound).
- **1.5.0**
  - Space before any click in the player, then move the mouse (the controls must come back): not run, for the owner.
  - Esc inside YouTube's player in the trailer theatre (the theatre must close): not run, for the owner.
  - One real trailer plays in the theatre, with sound: not run, for the owner.
  - Restart to update on a real install: not run on the owner's own install; the Sandbox upgrade test below covers it
    off the owner's account.
  - The Sandbox upgrade test (`upgrade-test-sandbox.ps1`): **passed on 2026-11-21, after the release** (1.5.0 shipped
    first, owner: "Publish now"; the first two tries failed on the test script and a stuck Sandbox). As a standard user
    at medium integrity:
    - leg 1: 1.4.1 installs, copies the Seaglass folder at its first start; 1.5.0 installs over it by the old flow,
      reopens nothing, keeps the data, leaves the Seaglass folder alone, and starts;
    - leg 2: Restart to update closes Nixie, the helper installs 1.5.90 quietly and opens Nixie once, without the
      switch, and the reopened Nixie logs the result (installer exit 0).

    Its three failures were the test's own, fixed on main: a start with no server logs nothing (the leg 1 log check
    is gone; leg 2's line proves the log), Windows PowerShell 5.1 threw on `@($checks)` so no results.json was written
    and the Sandbox didn't shut down, and the tester's exit code read empty. The test build is 1.5.0's files in an
    installer numbered 1.5.90, so the reopened app logs "None", not "Updated": the "Updated" notice is first seen for
    real on 1.5.0 to 1.5.1.
- **1.5.1**
  - The Sandbox upgrade test with its new leg 3 (1.5.0's own Restart to update to 1.5.1, the "Updated" line): **passed
    on 2026-11-21** (every check, as a standard user; `docs\ROADMAP.md`).
  - Sign in again on a real server after signing Nixie out there (Dashboard > Devices): not run, for the owner (the QA
    servers passed it off-screen: `then-signin.ps1` on 10.11.11 and 12.4.0).

- **1.6.0**
  - A skip rule on a real show with extras (Shift+S over a bumper, then the next episode offers it): not run, for the
    owner.
  - The Playback stats panel over real video (the numbers move, Copy has no token): not run, for the owner.
  - A quality change on the owner's server: never tested by us (the server isn't ours); not run, for the owner. The QA
    servers' quality run covers the code path.
  - The Sandbox upgrade test (1.5.1 to 1.6.0, its three legs): **passed on 2026-11-21, after the release**, on its
    second run (the first run's leg 3 failed on the test's own fault, fixed in `f71865a`; `docs\ROADMAP.md`).

- **1.6.1**
  - A skip rule snapping on a real show (Shift+S over a bumper, then the next episode's skip lands on the cut, with
    the package's own player and no separate mpv): not run, for the owner.
  - The device id kept across the owner's real upgrade (1.6.0 to 1.6.1: the saved sign-in still works, and the
    server's Devices page lists Nixie once, not twice): not run, for the owner.
  - Sign in again mid-playback on the owner's server: never tested by us (the server isn't ours, and ending a sign-in
    there is the owner's to do); not run, for the owner.

- **1.7.4** (each is what an off-screen run can't press; the harness drives the code behind it):
  - A real mouse drag along a row (press a card, move more than 10 px sideways, let go): the row follows, and the card
    under the press doesn't open. Off-screen the pointer hook moves the row through its drag steps without pressing a
    card (`HarnessPointer`), and a posted press never reaches WinUI there, so the capture that keeps the card's click
    away (`EdgeScroller.Content_PointerMoved`) is untested (the rows review's m1): not run, for the owner.
  - A precision touchpad's two-finger sideways swipe on a row (DirectManipulation's pan; the harness posts a tilt wheel,
    as a legacy touchpad sends it): not run, for the owner.
  - A real Shift+wheel over a row (a posted Shift never reaches WinUI off-screen, so `rows-gate.ps1` records n/t): not
    run, for the owner.
  - A real tap and a double tap on a saved server's "…" (More options) on the server list: the menu opens with Remove
    and nothing else, and the server's sign-in doesn't open under it (the hook clicks through the automation peer, not
    WinUI's tap; `RowButtonTapTests` checks the button keeps both): not run, for the owner.

- **1.7.5** (the basics gate runs off-screen at this PC's 96 dpi and posts its input; these need a real desktop):
  - A display at 150 % scale (DPI) for what is drawn over video or laid out by size: the player's controls, rows and
    their arrows, the top bar, the sign-in pages (the gate can't set the scale off-screen): not run, for the owner.
  - Windows' text size (Settings > Accessibility > Text size) at 125 % and 150 % on tiles and cards: names and counts
    whole, nothing cut or overlapping (changing it changes the owner's desktop, so no off-screen run does): not run,
    for the owner.
  - A real right-click on each card kind and on an item page: its menu, nothing opened under it (off-screen the menu
    key and gamepad Menu raise the same `ContextRequested`; the pointer hook has no right button): not run, for the
    owner.
  - A precision touchpad's two-finger sideways swipe on a row, and its coasting at a page's end (the harness posts a
    tilt wheel, as a legacy touchpad sends it): not run, for the owner.

- **1.8.0** (Made by Nixie's tiles and the direction button):
  - Windows' text size (Settings > Accessibility > Text size) at 125 % and 150 % on Made by Nixie's tiles (This week,
    the Collections page's rows) and Home's Made by Nixie rows: the title, the reason, the count's lines and the badges
    whole inside the tile, nothing cut or overlapping. The words area is computed from the text size (124, 154 and 184
    px at 100, 125 and 150 %); no off-screen run can set it: not run, for the owner.
  - A real Narrator pass on This week and the direction button: each tile read as its title, "made by Nixie", its kind,
    its reason and count, and its badges; the button as "Newest first, switch to oldest first", and the new words after
    a press (off-screen runs read the UI Automation names, not what Narrator says): not run, for the owner.

## Nixie 1.12.5: the fix release's checks
Checked 2026-12-08 and 09 on `wip/rel-1.12.2` at `e0425e50` (the merged streams: logs, clicks, rows, play, buttons, small,
window), a Debug build, against the fake server, before the release build. The release was numbered 1.12.3, then
1.12.4: 1.12.3 is the hotfix for Silo's empty Continue watching (from `v1.12.2`), 1.12.4 the hotfix for a pause or play
click counted twice (from 1.12.3).

**Suites:** Core 7,971 passed (25 skipped), UI 2,403 passed (10 skipped), the gate's own tests 58 of 58.

**Integration (2026-12-09, 5:36 to 6:31 AM):** `main` at `de04aee8` (the 1.12.3 and 1.12.4 hotfixes) merged in
(`7b1426c4`), then `wip/1124-sort` at `272ea347` (`18f4d509`); the version is 1.12.5; touch and pen double taps fixed (the
1.12.4 section's item). Silo's Continue watching keeps both rules: 1.12.3's one row in Silo's order, and this branch's
read past a section's own limit (`HoldsMore`), which no release had yet. Suites on the final code: Core 8,085 passed (25
skipped), UI 2,408 (10 skipped), the gate's own tests 58 of 58. Gate on a Debug build of it (fake server, the 2560
monitor off, so 1920 x 1032): `player-pause-once` 39 of 39, `player-controls` 263 of 263 and `playback-basics` 58 of 58 in
all four themes; `silo112-hide` 38 of 38 in all four; `silo-cw-own-limit` 14 of 14 in Classic and Cinematic;
`silo111-marks` 16 of 16 in Drive-in and Cinematic; `sort-big` 26 of 26 in Classic. `playback-basics` in Cinematic first
failed 57 of 58, alone too: its "after the seeks" row read mpv's time 6 ms before the seek bar's click sent its seek (a
gate-tool race, fixed in `d91dd5d3`; then 58 of 58 in all four). 1.12.3's `then-1123-silo-cw.ps1` on the local Silo QA
server: 15 of 15 in Classic and Editorial (3 cards, as Silo's own row).

**Integration, round 2 (2026-12-09, 6:33 to 6:52 AM):** `wip/1125-small` at `475732af` merged in (`2160f2a9`): Restart to
update closes through `App.CloseCleanly()`, which now keeps the window's place and starts this branch's one close
(1.12.3's `AppCloseOnce`, shared with the close button and Restart Manager's close), so the three are one close, run once;
run-dev's own data folder. Suites: Core 8,093 passed (25 skipped), UI 2,419, the gate's own tests 58 of 58. Gate on a
Debug build of the merge (1920 x 1032): `update-restart-playing` 17 of 17 in Classic and Editorial; `player-pause-once`
39 of 39 and `playback-basics` 58 of 58 in Classic and Cinematic. The integration review's Minor on `d91dd5d3`: the shown
time holds a seek's target for 2 s only, so a seek the backend dropped would have passed "after the seeks"; the row now
also wants mpv's own position within 25 s of the click's place (`4a7dfd13`). Revert check: a scratch copy with a wrong
place failed that row alone, 57 of 58 (shown 359 s, mpv 359.9 s, the place about 60 s).

**Gate:** a reduced run at the coordinator's call ("speed it up", 7:20 PM), on a Debug build of `e0425e50` against the
fake server, one job at a time beside the 1.12.3 and 1.12.4 hotfixes' runs: the checks where this release's parts meet
in all four themes (`window-*`, `skip-hide`, `player-buttons`, `clicks-pad`, `clicks-resume`, `home-row-retry*`,
`menus`, `back`, `kept-subtitles`, `stall-*`), every other release check once (Classic, or its first theme), and
`rows`, `rows190`, `player-controls` and `settings-restart` kept from the full run started earlier on `e0425e50`.
Counting reruns: Classic 88 of 88, Drive-in 39 of 39, Cinematic 35 of 35, Editorial 31 of 31. Before the reruns:
- `back` in all four themes, beside the hotfixes' runs: Back in 1.3 to 2.1 s against 1.2 (Drive-in 5 rows, Editorial 4,
  Classic 2, Cinematic 1). Alone on the PC, 4:35 to 5:33 AM, each 38 of 38; the slowest Back 1,161 ms (Drive-in's
  series at 1280 x 720), then Editorial 834, Cinematic 721 and Classic 578. Classic and Cinematic ran at 1920 x 1032
  (the 2560 monitor was off by then); Drive-in and Editorial at 2560 x 1392.
- `kept-subtitles` in Cinematic, 18 of 22: a gate-tool gap. It read only the shared Audio and subtitles menu, and
  Cinematic's bar opens the theme's own panel; mpv's subtitle track was right each time. Fixed in `1e3da101` (22 of 22).
  The repository runs it in Classic only.
- `clicks-pad` in Cinematic: its player row still expected 1.12.2's B ("never leaves"); fixed in `a871be6a` (17 of 17).
  `menus` in Classic and Cinematic: a Continue watching film's menu has "Details"; fixed in `47ea944d`.
- Passed on a rerun: `clicks-resume` in Classic (the fake sent nothing for the stream once; Minor 1's words), `silo-cap`
  in Editorial (End's keyboard move waited past its 30 s).
- 12 Silo checks of one chunk (`silo111-*`, `silo112-*`) never started the first time (a typo in the run's list); they
  ran after it, 12 of 12.

**Feature review (plan step 4b), one line a check:**
- **PASS: a start the server refuses, on Jellyfin, in all four themes.** The words show 0.9 to 1.7 s after the press (the
  fake answers PlaybackInfo with 500), Go back has the keyboard, and Back and the Nixie button leave. The words are raw
  (Minor 1 below).
- **PASS: a start the server refuses, on native Silo, in all four themes.** 0.9 to 1.1 s: "This video can't play on this
  PC, and the server can't convert it into one that can." No "Jellyfin" anywhere on the page.
- **PASS: one Home row failing alone, in all four themes.** Drive-in and Cinematic 12 of 12 (a scratch check: the row's
  words and Try again, which brings it back); the gate's `home-row-retry` family, 11 of 11 jobs, covers all four themes
  by mouse, keys, gamepad, arrows and Undo.
- **PASS: BH-175-M2 closed.** Collection, film, Back, 25 rounds by keys in Classic: 395.1 MB at round 5, 405.1 MB at round
  25, so 0.5 MB a round (1.7.5's candidate: 12.4). Its line in the fix queue is closed.
- **PASS: Drive-in Home and series Back, the Editorial library at max, and Cinematic's Undo.** Alone on the PC (no
  other harness run, 4:35 to 4:59 AM): `back` in Drive-in 38 of 38 (series Back 1,161 ms at 1280 x 720 and 1,003 at max,
  against 1,200; Home 277 and 366) and in Editorial 38 of 38 (the library at max 545 ms). Beside the hotfixes' runs
  they missed (series 1,778 ms, the library at max 1,648), so those misses are load. Cinematic's Undo: `silo112-hide`
  37 of 37 at 2576 x 1408, with another run on the PC: the show comes back into its place in Up next with the keyboard
  on it, no empty space. 1.12.1's Major B8 is closed (its line below).
- **PASS: autoplay.** Esc during the countdown shows the bars and never leaves; the prompt keeps counting and the next
  episode plays, as it says. A gamepad's B with the bars hidden shows them, the same; with the bars shown it leaves to the
  season page and no next episode starts (B as Back, one step a press). The switch turned off was not checked end to
  end: the fake answers the save (`POST /Users/Configuration`) with 404, so the server's setting stayed on and the next
  episode played as it says (item 5 below). By the code the page then shows its "Your change didn't reach" bar; the
  run's shot shows only the page's top. The app's part, the setting sent before each play (`set_auto_play`), has its
  unit test, and the code is unchanged since 1.12.2 but for the subtitle lines.
- **PASS: speed, subtitle delay and Quality.** After the next episode: the speed kept (1.5), the delay back to 0 and
  Quality back to Auto, each as `docs\BRIDGE.md` says. After a restart: speed 1, delay 0, Quality Auto, and Resume from the
  place left (12 s). At normal speed the speed button is named "Playback speed" alone, by design.
- **FAIL (Minor 2): stars.** Films on Silo, and seasons and episodes on Jellyfin, show "Your rating" stars ("Not rated"),
  and none says where the rating is kept. A film on Jellyfin has no stars at all. Only the Diary's Journal settings say
  "Send my star ratings to Jellyfin" (off). Silo's season and episode were not reached (the scratch check's way to them).
- **PASS, with Minors 3 and 4: the shared pages.** Search, a person, Collections, Settings and the Diary, beside Home, a
  library and a film, in all four themes at 1280 x 720 and 900 x 600: each opens, drawn, with nothing past the right edge.
  Shots for the owner: `F:\Dev\scratch-rel1123-4b\runs\shared\<theme>\shots`.
- **PASS: Hide from Next up on Silo, then Undo and "show again", in all four themes** (25 of 25 each, a scratch check
  around the gate's `silo112-hide` part): the show leaves Home with one dismissal, Undo brings it back with one DELETE and
  the keyboard with it, and once the notice is gone the show's page's More options offers "Show in Continue watching and
  Next up again", which brings it back to Home with one DELETE.

**Queued for the next fix release** (Minors; none holds the release):
1. A start the server refuses on Jellyfin shows the backend's raw words, "ServerUnreachable: the server answered
   PlaybackInfo with HTTP 500" (`describe_exception`'s text as it is; the same since 1.0.0). A stream that sends nothing
   shows mpv's own "loading failed" (seen once in the gate's `clicks-resume` in Classic, under load; its rerun passed).
   Rule 11 wants what Nixie couldn't do and what the user can do on this PC, as Silo's words already say.
2. The stars don't say where a rating is kept (Nixie's Diary, or the server), and a film on Jellyfin has none.
3. At 900 x 600 the person page's first row of cards is cut at its top, under the heading, in every theme.
4. At 900 x 600 the Diary's sync note is cut at its left ("…n other apps are approximate…"), in every theme.
5. Harness: the fake Jellyfin has no `POST /Users/Configuration` (the form 10.9 and later take), so no check can save a
   Playback setting on Jellyfin (autoplay off, the audio and subtitle languages, the Subtitles mode). Fix: the fake keeps
   the user's configuration; then a check turns autoplay off and plays an episode to its end.
6. From the pre-release bug hunt on `e0425e50` (its report is outside the repository):
   - **BH-1123-m1:** reopening Home within 5 minutes drops a row that failed on its own, its Try again too; no request is
     made (`HomeViewModel.cs:264-270` and `:195-225`). Check: a revisit in `home-row-retry`.
   - **BH-1123-m2:** a gamepad's B does nothing on the player's loading screen, and Esc nothing on its error screen
     (`VideoPlayerPage.xaml.cs:610` and `:698`). Fix: both run `LeaveMpvCommand` there; a row for each screen and key.
   - **BH-1123-m3:** with two windows open, a move in one writes the whole settings copy it holds, wiping a setting the
     other just saved, such as a sign-in (`LocalSettingsService.cs:154`; 1.12.5 writes on every move,
     `WindowPlacementKeeper.cs:274`). Check: a two-service unit test.
   - **BH-1123-m4:** Down from Home's hero skips a failed row's Try again (`ShelfRow.xaml.cs:880` steps between rows only,
     unlike `NextStop`). Reasoned.
   - **BH-1123-m5 (harness):** skip-hide's 'pad (B)' row (`6-skip-hide.ps1:246`) asserts that a second B never leaves the
     player, but by the window stream's rule (`PlayerEscape.ForPad`) B leaves once the bars are up with the keyboard on the
     player, as the hunt's probe saw. The row passed in all four themes in 1.12.5's gate (59 of 59 each): its second B
     comes with the bars hidden, where B shows them. Its words are stale and it holds only then. Fix: assert `ForPad`'s
     rule for the bars' state at the press, both states.
7. **For 1.13 (the integration review's Minor):** the touch and pen fix's wiring has no test. `MpvPlayerControls`
   reads the press's device (`PressDeviceOf(point.PointerDeviceType)`, `MpvPlayerControls.xaml.cs:654`) and the window's
   scale (`XamlRoot.RasterizationScale`, `:682`) and hands both to the view model; `PlayPauseTapTests` builds the box by
   hand from them, so a press that lost its device or its scale on the way would still pass. Fix: move the device and
   scale step (the point to pixels, the device, the scale, 1 when it is 0) into one static function and test that.

## Nixie 1.12.4: one click, one play or pause
A hotfix built from 1.12.3. A double click whose second press landed on Play/Pause (both presses on it, or the first on the
picture, which brought the bars up under the pointer) played or paused twice, so a user's clicks seemed to do nothing. The
second press of a double click no longer plays or pauses again, and every play or pause has its log line ("[player] pause
asked by ..."), as has every second click it leaves alone (the gap, and the clock it was read on: the pointer's own time,
or the app's when the pointer's is 0, goes back or is far from it). Off-screen runs drive the clicks through the dev build's
pointer hook, so WinUI's own press, release and click order is checked by hand with a real mouse.

**1.12.5** adds to the queue:
- **Minor (review): CLOSED in 1.12.5.** Touch and pen used the mouse's double-click box (`SM_CXDOUBLECLK` by `SM_CYDOUBLECLK`,
  4 by 4 pixels by default), while Windows' double tap allows a bigger box, so two quick taps a few pixels apart on Play/Pause
  each played or paused (as in 1.12.3) where Windows would call them a double tap (`MpvPlayerControls.PressAt`). Neither Win32
  nor WinUI gives a double tap's box (`GetSystemMetrics` has the mouse's only; `UISettings` a double-click time and no box), so
  a touch or pen press (`PointerDeviceType`) now gets one touch target, the smallest Windows' touch guidance asks for: 40 by 40
  effective pixels at the window's scale, never smaller than the mouse's (`DoublePressBox`). The mouse keeps the system's
  rectangle. Tests: `PlayPauseOnceTests` (a double tap 12 and 9 pixels apart pauses once, by touch and pen; a tap on the
  video then on Play/Pause come under it; the mouse's two clicks 12 pixels apart stay two; taps a touch target or the
  double-click time apart are two; the box) and `PlayPauseTapTests` (the device read from the press). Revert check: with
  1.12.4's box for every device, 3 of them fail. Off-screen runs drive a mouse only, so a real finger and pen are a hand
  check.

## Nixie 1.12.1: posters on Silo
Released 2026-12-05 at 3:52 AM (`b826dc5e`, tag `v1.12.1`), out of turn as a Blocker fix. The owner's first real use of
native Silo on desktop (1.12.0, 2026-12-04 at 11:50 PM) showed almost every card blank. Their Silo hands out TMDb's and
TVDB's own picture addresses unsigned (413 of their 415 noted addresses), and `SiloArtKeeper` (new in 1.11) took each
unsigned address for a saved one to sign again: it read the item again instead of fetching the picture (at most 400 an
hour, the log's "400 this hour already"), got the same address back and gave up. The fake signed every picture, so no test
or gate had seen an unsigned one. The fix fetches an unsigned address as it is, with no token, cookie or Silo header, and
tries a list saved by 1.12.0 as it is first; failed picture requests are logged by host and reason only. The fake can serve
pictures from a second host (`silo111-images-outside`, in the basics gate; 1.12.0 shows no picture there). Sign-out no
longer warns about a missing hidden-shows folder. Nixie for TV 1.1.0 passes absolute picture addresses to its loader
unchanged (code read, not checked on a real Silo).

**Gate:** 154 of 159 jobs, with the 2560 monitor on, so `rows` and `rows190` ran at full size and passed in all four themes
(1.12.0's missing 8; `rows` in Classic on its rerun). The misses:
- `rows` in Classic: the gate's Debug build crashed in `Microsoft.UI.Xaml.dll` (0xc000027b at 0x3a9dbd, during `ScrollPage`,
  "Unrecognized error"), the signature seen 9 times in 14 days since 1.7.3, under load. It passed 55 of 55 alone.
- `back` in Cinematic (4,559 ms, 4,304 of them putting the season page's place back), Drive-in and Editorial (1,276 to
  1,446 ms), against 1,200, with no requests after Back. Each passed 38 of 38 alone.
- `silo112-hide` in Cinematic: after A on the notice's Undo, Silo takes the Undo (one DELETE, 204), but Up next shows an
  empty space where the show's card should be, and the keyboard lands on the next card. It fails the same way alone and
  on the 1.12.0 package with 1.12.0's harness at this window size (2576 x 1408; it passed at 1920 in 1.12.0's gate), so
  1.12.1 didn't cause it. Shot: `_verify1121-rerun-hide\runs\silo112-hide\Cinematic\shots\09-silo112-hide-pad-a.png`.

The review found nothing to hold the release. Its Sandbox upgrade test from 1.12.0 passed right after publishing (3:52 to
4:06 AM, all 3 legs; the reopened 1.12.1 logged "Updated").

**1.12.2** adds to the queue below:
- **Major (1.12.0, B8): CLOSED by 1.12.5's checks** (its section: `silo112-hide` in Cinematic 37 of 37 at 2576 x 1408).
  It was the empty space in Up next after the gamepad's Undo in Cinematic on a very wide window, above.
- **From the review (Minors):** a Silo-hosted picture saved by 1.12.0 is signed again only on 401, 403, 404 or 410; any
  other refusal leaves it blank until the page reads it again (count any 4xx when it isn't known whether it was public).
  The gate's list of sign-in headers misses `x-silo-device-id` and `x-silo-device-name` (check `x-silo-*` and
  `x-profile-*` by prefix; the app sends none today). `Newer()`'s unsigned path and a refused 1.12.0-saved outside address
  have no test. `open` isn't worked out again when the address changes (`SiloArtKeeper.cs:247`).
- **Nits:** a refused public address is asked again at each load (one GET, no item read); picture requests send no
  User-Agent (TMDb and TVDB don't need one today).
- **TV 1.2:** a guard test that loads an unsigned picture from a second local host through the app's image loader, with no
  Authorization header (TV's fakes serve same-host signed pictures, and its live tests never fetch one).

## Nixie 1.12: Silo extras
Released 2026-12-04 at 8:51 PM (`8bc5c43f`, tag `v1.12.0`). Five of Silo's own features, each only on a Silo server, planned
in `briefs\112-plan.md`: B4 ratings synced with Silo, B5 Save as a Silo collection and Silo's library collections, B6 the
watchlist, B7 Silo's seasonal picks, B8 Hide from Next up with Undo. Jellyfin servers are unchanged. Each stream was
reviewed; the merged review (one Major, six Minors) and the bug hunt (`sg112-rel-bughunt.md` beside the worktrees: two
Majors, nine Minors, four nits) were fixed in three streams, and the parts together were reviewed again.

**Gate:** 148 of 157 jobs on the release package, with new checks for each of B4 to B8. The misses:
- the 2560 x 1440 monitor was off (this PC's display was 1920 x 1080), so the 8 row checks at full size didn't run at that
  size. The owner: "No, publish first". `rows` and `rows190` in all four themes run on the same package once the monitor
  is on; any miss becomes a 1.12.1 fix. Done in 1.12.1's gate with the monitor on: all passed (its section);
- `silo-noplay` in Drive-in: the player page stayed black for 8 s under load instead of saying the film can't play. It
  passed twice alone; 1.12 didn't change the player page. Shot: `_verify1120b\Gate\runs\silo-noplay\DriveIn\shots\02-noplay.png`.

Two misses on the way were settled before publishing:
- `scroll190` in Editorial found a real pause (up to 2 s) on the Collections page's first scroll on a busy PC: Editorial's
  genre strip kept all 190,992 items. A per-genre digest fixed it (`bda1dedd`; Editorial's memory from about 3.4 GB to
  1.35 GB; its longest frame then 57 ms), and `scroll190` gained a heap check (`SC_HEAP_MB`, 1,000 MB).
- `silo112-hide` in Editorial counted 2 requests where 1 was wanted: Windows stepped the PC clock back 1.92 s at 3:41:46 PM
  (Kernel-General event 1) inside the check's request window. It passed 4 of 4 rerun.

Its Sandbox upgrade test from 1.11.2 passed right after publishing (8:51 to 9:05 PM, all 3 legs; the reopened 1.12.0 logged
"Updated").

**1.12.2** (queued, beside the next release; renumbered 2026-12-05, when 1.12.1 became the poster fix, its section above):
- **Major:** the black player page above, when a film can't play on a busy PC. The title bar's Nixie button still leads
  Home.
- **Major, likely since 1.11 (found in the owner's own 1.12.0 log, 2026-12-04 11:46 to 11:54 PM):** after a switch from a
  Jellyfin sign-in to a native Silo one, the Jellyfin websocket keeps redialing the old server: 14 "Connecting" /
  "Disconnected" pairs over 4 minutes, its backoff growing to about 86 s, while Silo's own live updates connected fine.
  The sign-out never logs "the sign-in ended: the websocket stops", and a native sign-in skips `JellyfinClient.Initialize`,
  so `StartWebSocketConnection`'s `StopWebSocket` never runs (`JellyfinClient_WebSocket.cs:17-41`, `JellyfinClient.cs:73`).
  The result is repeated refused connections to a server that isn't the owner's. Gate gap: the Silo checks start from a
  fresh native sign-in and never switch. Fix: stop the Jellyfin socket on sign-out and when a native Silo sign-in takes
  over. Check: a harness row for a Jellyfin sign-in, sign-out, then native Silo, with no Jellyfin socket attempt after the
  switch.
- **Fixed in 1.12.1 (the same log):** "[silo-art] not reading an item again for its pictures: 400 this hour already", 3.5
  minutes into a first native sign-in. It wasn't the cap: each blank poster cost an item read (1.12.1's section).
- **The gate:** a dev-build hook that sizes the window as the 2560 monitor would (`WM_GETMINMAXINFO`), so the row checks
  run with the monitors off, the normal gate step from now on (the owner: "just simulate 2k"); request checks that don't
  trust the PC clock; the fake's watchlist settings (B6) settable from a gate run.
- **Words:** a refused played or favourite toggle still says to check this PC's connection when the server answered (on
  Jellyfin and on Silo: `ItemUserData.RefusedText`); 1.12's "refused it" and "busy just now" words cover Silo's new
  features only.
- **Minor, older (1.11):** a genre read that starts under one sign-in keeps reading under the next and caches under the
  first one's key (check `SignInState.Generation` per page).
- **Minor:** when the last title leaves Home's watchlist row, the keyboard lands on the next row's See all.
- **Speed:** WinUI full collections every 10 to 40 s during the first library index read, up to 0.8 s (all themes); the
  genre read still pulls about 327 MB of JSON beside the index; collections/server and collections are read 8 times in a
  second on a first start (no shared read; Jellyfin's box sets the same).
- **Small:** a show that comes back by being watched still offers Show again (harmless); the watchlist marks' list is never
  pruned on Jellyfin; `scroll190`'s "end reached" and keys rows are flaky under load; a non-number `SC_HEAP_MB` stops the
  script; `EditorialThemeTests`' Clear() can race `LibraryPageReaderTests`; no fixture with a full tie in the genre digest.
  (The sign-out warning about a missing hidden-shows folder, from the owner's log, was fixed in 1.12.1.)
- **To look at (the owner's log):** Silo said its contract differs from the one Nixie was built against (a newer server
  build; used as `api_major` 2), so diff the OpenAPI against the current Silo build. On the first native sign-in, the
  titles pass took 126.5 s for 191,500 titles in 200 requests, and the people pass kept 558 of 191,028, so More from and
  Spotlight's director and actor picks stay empty until the people are read again within the hour. The first Home rows
  came in 3 s. Expected for a first sign-in, but the people pass may deserve a look.

**Left (later):**
- **No list of hidden shows on the server:** Silo's API has no read for home dismissals, so Nixie keeps each profile's hides
  on this PC. A show hidden from another app or PC can't be shown again from Nixie until an episode is played.
- **Checked in 1.12.3:** Silo passes a profile's ratings of films and shows on to a watch service, unchanged (1 to 10),
  when the profile connected one in Silo with its ratings sent (Silo's `WatchProviderSettings.export_ratings_enabled`;
  read from Silo's operations, not tried against a watch service). The Diary's note on a Silo sign-in now says so. (The
  bug hunt's other open items, the age-limit path and Editorial's hide by gamepad, are gate checks now.)

## Nixie 1.11: Silo, fully native
Released 2026-12-03 at 11:40 PM (`3fedc315`, tag `v1.11.0`). On a Silo server, Nixie uses only Silo's own API (`/api/v2`),
with no request to its Jellyfin layer. The streams were planned in `briefs\silo-plan.md` ("Phase 3: native") and
`briefs\111-plan.md`: S0 the seam, S1 sign-in, S2 the catalog, S3 the library index, S4 Home, S5 playback, S6 the player's
bridge, S7 live updates, S8 the test server's Silo API, S9 pictures, then integration. Each was reviewed and its findings
fixed. Silo's Jellyfin-layer ids are computed from its native ids, so the index, Journal, skips and saved collections carry
over (42 of 42 matched on the QA server).

**The owner's test builds:** b1 found that typing a Silo server's own address could fail to open Silo's sign-in (the check
shared one 10 s budget; it logged nothing). b2 opens Silo's sign-in on a Silo page or a saved Silo address even when
`system/info` fails, follows one same-host redirect, accepts Silo's JSON whatever its content type, logs every outcome, and
the gate gained `silo111-add-slow`.

**Gate:** 133 of 144 jobs, with 22 new Silo checks. The misses were these:
- the 2560 x 1440 monitor wasn't available, so 8 row checks at full size didn't run at that size;
- `menus` and `back` in Classic passed when rerun; the Back run hit the close crash in `coreclr.dll` at `0x35916f`, known
  since 1.6 and not seen since 2026-11-24;
- `silo111-tracks` couldn't open the player's menus on the release package, which can't move the pointer. It now runs on
  the gate's dev build (`Dev = $true`) and passed 17 of 17.

**1.11.1** (released 2026-12-04 at 4:23 AM, `a28a5474`, tag `v1.11.1`) fixed three of these:
- two windows' token saves;
- a play longer than 24 hours, which now replans at its spot before the link runs out;
- a saved Silo address that now leads to another server.

Its review's six Minors were fixed too. Its gate was 134 of 145: the 2560 monitor was unavailable, Back was slow under
load, and a restart check missed under load and passed 40 of 40 when rerun. Its Sandbox upgrade from 1.11.0 passed.

**1.11.2** (released 2026-12-04 at 8:39 AM, `68235451`, tag `v1.11.2`) carries the following:
- a profile given a stricter age limit rebuilds its index at once;
- a Silo session is stopped when mpv can't load a replan Silo accepted;
- the fake's replan refusal, with the gate cases `silo111-replan-refused` and `silo111-replan-lost`.

**Left (later):**
- **Quick Connect on a Silo server** approves Silo's own codes, not other Jellyfin apps' six-digit codes.
- **Going back to 1.10.1** needs one new sign-in there (`docs\SILO-NATIVE.md`).
- **A saved Silo address that now points to another server** can't be re-added by typing it; remove its row first.
- **The 1.10 layer token** stays valid but unused on Silo (Nixie never contacts the layer).
- **Not an issue, shipped in 1.12.0 (its section):** Silo's home dismissals (B8) are in `SiloClient.Home` but not wired up in
  1.11. Nixie never had "Hide from Next up" (not on Jellyfin either), and Silo's dismissal hides the whole show from
  both Continue watching and Next up and can tell a connected watch service (Trakt) the show was dropped. The owner
  chose it for 1.12, "Silo extras" (2026-12-04), with words that say exactly that, and Undo.
- **People-based rows** on a new large library fill from played and favourite titles first, then at 600 titles an hour.
- **Silo's own playback refusals** that the OpenAPI doesn't name (`stale_sample`, `paused_timeout`) are handled from
  what the QA server answered.

## Nixie 1.10: Silo
Released 2026-12-01 at 9:47 PM (`547dfca4`, tag `v1.10.0`). It has three streams, each reviewed and fixed:
- **B0 and B1,** the kept Silo session and Silo's catalog in the index. Their review found 2 Majors, both fixed: a native
  session could follow another user's sign-in, and an unfinished delta read polled again on every visit.
- **B11,** Nixie's own TMDb trailer lookup. It's on by default (the owner: "Keep it on"), and README and PRIVACY name it
  as the one exception.
- **The gate's Silo manifest,** 10 checks.

Two fixes went in before the build:
- box sets are read only where `user/libraries` says `box_sets_enabled`, instead of being switched off after 25 misses;
- the player's messages lost their "MPV:" prefix.

**Gate:** 118 of 124 jobs, with all 10 Silo checks passing. The misses were rerun on their own:
- Back went over 1.2 s on three pages, as in 1.9.1 (1,518 to 2,667 ms on the rerun; above).
- scroll190 in Editorial passed in all four themes on the rerun, so the miss was load from unit-test runs alongside.
- One scroll stress in Drive-in hit 1.7.3's library crash (below in 1.7.x).

**Left:**
- **The Silo sign-in's words** still say "Jellyfin address" (the owner, testing 1.10's release candidate: "why are we
  still connecting to a jellyfin address"). **Fixed in 1.10.1** (released 2026-12-02 at 12:10 AM, `fc10b2db`, tag
  `v1.10.1`): the Silo path never shows the word, and a test enforces it. Its gate was 120 of 124 (Back's known timing on
  3 pages, and one Drive-in item-buttons job under load that passed 48 of 48 on its own), and its Sandbox upgrade from
  1.10.0 passed. 1.11 makes Nixie work at a Silo server's own address alone.
- **1.9.1's list below is still open,** except where 1.11's native path replaces it.

## Nixie 1.9.1: Silo, each collection's order, fixes
Released 2026-12-01 at 5:54 PM (`0c229075`, tag `v1.9.1`). Four streams, each reviewed and fixed:
- each Made by Nixie collection's own order;
- Silo compatibility (contract audits in `briefs\silo\`, a "silo" profile in the fake server);
- signing in at a Silo server's own address (native Silo 2a);
- the leftovers.

The release was held before its tag for reruns of the first gate's misses on 1.9.0 and 1.9.1. They found a regression:
This week's new order triggered `ObservableCollection.Move` on a row the WinUI repeater doesn't follow. Narrator read
wrong places, and End could land on an undrawn tile. It was fixed and reviewed twice (`RowMemory`: the keyboard follows
its tile; the timers are held by the row and end with it; no card text in its log; never out of a dialog). The gate
gained `focus180-shifted`.

**Gate:** 110 of 114 jobs, with no app bug. Back went over 1.2 s on three pages under load (above). One scroll stress hit
1.7.3's Drive-in library crash (`Microsoft.UI.Xaml.dll` +0x3a9dbd, E_UNEXPECTED, below in 1.7.x; Windows' crash record
matches).

**Left (1.10.1 or later):**
- **Latent `Move` callers:** `UpNextShelf.Apply` and `DriveInHome.Sync` (truly latent: their kept items never swap), and
  `ManageLibraryViewModel` (admin-only).
- **A temporary-password 401** is detected only from a body with a known length (16 KB at most); a chunked body falls
  back to "wrong password".
- **Halving under load:** the library page reader and the user-data reads still halve their pages on a busy server.
  Only the index pages wait out `Retry-After`.
- **Closing Nixie during the first full read** of a new server means the next start reads everything again.
- **Silo behind a proxy that redirects** isn't recognised (the Silo client follows no redirects).
- **Not live-checked:** the temporary-password case on Silo (its admin API needs the primary profile's header), and
  Save as playlist live (the QA library is too small).
- **Audit items 10 and 11:** Silo quirks switched off by detection, and the favourites fallback.
- **Checked in 1.12.3: "many film categories stay empty" on Silo** (the release notes' known issue). On the local Silo QA
  server (`LiveSiloCategoriesTests`, opt-in): the Jellyfin-compatible layer sends keywords for 0 of 7 films; Silo's own
  catalog, as the index reads it since 1.11, for 6 of 7, and the index lays them over its titles. The cause is gone on a
  native sign-in. Not shown there: categories themselves (each needs 8 unwatched films; the QA library has 7) and
  critics' scores (the QA server has none on either side). A real-size check needs a big Silo library.

## Nixie 1.9: Collections 2
Released 2026-11-27 at 6:16 PM (`93de2611`, tag `v1.9.0`). Six streams for the categories, each reviewed when done and
again after its fixes; an independent critical review (`briefs\collections2-critical-review.md`) that led to the
"because you watched" rebuild (`briefs\190-plan.md` Phase 3), reviewed in turn; the scroll fix and the library index fix
(a whole read at most once a day), each reviewed and fixed; a bug hunt (`docs\bughunt\BH-190.md`, local); and offline
runs on the owner's library (`docs\reports\Collections 2 on the owner's library 2026-11-26.md` and
`docs\reports\Collections 2 rebuild on the owner's library 2026-11-27.md`, local). CHANGELOG.md has what it brings.

**Fixed before release** (from the merged 1.9 at `a278808a`, on `wip/190-fix`): the week kept before the summaries' pass
read the shows (BH-190-M2); a missing episode length failing every length rule; started shows leading a category's tiles
with "none watched"; show categories ranked below film ones (BH-190-M1); a two-minute wait before every summaries pass
with no Made by Nixie row on Home (BH-190-m1); finished franchises leading the Franchises row (BH-190-m4); a few catalogue
lines (documentaries, talk, reality and news out of seven show categories); two nits. Then the rebuild's review: two
streams' test helpers with one name broke the Core tests at the merge (renamed); More like anchored on a show with one
episode, or on a streaming platform's studio alone (now 3 episodes or a finish, and a studio or network alone isn't a
shared feature); a near-flat Spotlight draw (now weighted by place); taste categories kept for months (now at most 6
carried over); weeks kept before the rebuild reset once; owner-shaped test data anonymised. The index stream's review:
a partial favourites page unmarking favourites, and an uncapped delta read after a mass re-save (both Majors), and its
Minors.

**The rebuild's bar, on the owner's library:** clearly more than 27 of the 87 shows they played in a shown category,
aiming for 45. Reached 31 (20 in 1.8). The most any 12 of the made categories can hold there is 33: the gap to 45 is
the catalogue (below).

**Left (1.9.1 or later):**
- **Taste clusters (R4)**, the plan's next step when the core misses the bar: group the played shows by likeness into 5
  to 8 rows, each named by its anchor titles. They don't need catalogue rules, so they reach shows no category holds (30
  of the 87 there fit no rule). Deferred to after the weekly usage reset (Monday 2026-11-30), if the owner wants it.
- **The catalogue's reach** (about 10 to 15 more played shows there): production-company prefixes for networks and ISO
  country codes (both below), a ceiling for the two biggest word-list categories (868 and 1,055 shows), word lists that
  take the wrong summaries (a horror series in a family-sitcom list, a thriller in a workplace-comedy list), and filter
  categories holding one played show, which the row's rule keeps out.
- **The row is near static week to week:** with up to 6 taste categories carried over, most weeks change only the rest
  and the explore pick. The owner's call.
- **Two sitcom-theme tiles can open on the same posters:** the row has no first-posters rule like This week's.
- **The release gate's misses** (99 of 110 jobs): the rows checks at 2560 × 1392 didn't run (the large monitor was off,
  8 jobs), and focus180's setup case again (3 jobs; in 1.8.1's Left).
- **A WinUI input crash, 1 run in 3,** when the harness's synthetic wheel scrolls right after See all (the nightly
  scroll190-nav check; the release tier's scroll check passed 33 of 33 in each theme). Seen only with the synthetic
  wheel.
- **The index reads only what changed, so two things wait for the day's whole read:** a played mark removed on another
  device, and a title removed from the server (opening it says the server doesn't have it any more). Removals by id
  cost about a whole read, and `MinDateLastSavedForUser` doesn't narrow anything on Jellyfin 10.11 or 12.4.
- **Country codes against names.** Some servers give films ISO codes ("IT", "KR", "HK") where the catalogue says "Italy".
  The owner's library does, so its 27 country rules match nothing. Map the 12 countries the catalogue uses in
  `MicroGenreMatcher.cs` (`Clean` and the posting lists): about 21 more film categories there (Spaghetti Westerns, Hong
  Kong Action, South Korean Thrillers). Its shows have countries too: a country form of "South Korean TV Dramas" would
  catch the Korean dramas played there.
- **Network rules against production companies.** Most of that library's shows list production companies as studios
  ("FX Productions", "20th Century Fox Television"), so the network rules miss them (three FX
  comedies played there). Add the production arms to the rules' `studiosAny`, or match a studio whose key starts with
  the network's (`MicroGenreMatcher.KeyOf`).
- **The quality score with no backing data.** A server with no critics, no tags and no lists runs the score in plain
  mode, where the confidence is only "in two or more libraries": k is 0 for nearly every title, so the score is the
  kind's mean, the new-title and concert caution has nothing to halve (2026 titles lead 5 categories there), and shows
  (mean 6.96) push films (5.98) out of Acclaimed (19 of 20 shows). Give every rated title a base confidence
  (`QualityScore.Backing`), rank mixed lists by the distance from each kind's mean (`HighlyRatedBuilder`), and make the
  backing gate per kind. It moves every ranking: re-tune on both libraries. (Fix G ranks the categories by their place
  within their kind, which doesn't need the score fixed.)
- **Done before 1.9 shipped: the Spotlight's taste on a big library.** 11,812 candidates there; those with a taste of 2 or
  more held 25 % of the draw, so the pick was close to random. Phase 3 (R5) draws from the nearest by likeness only (the
  top 1 to 5 %), the rebuild's fix weighs each of them by its place (`SpotlightBuilder.NearestDecay`: the 20 most alike
  get most of the weeks), and a show sampled once no longer counts toward the nearness.
- **A fixed cap beside the 1 % ceiling.** 1 % of 152,849 films lets a 1,315-film "History Documentaries" through. Cap the
  ceiling (about 400 films and 150 shows) in `MicroGenreBuilder.CeilingOf` and the lineup's `CategoryCeiling`.
- **Going back to 1.8.1** can name keywords outside the allowlist until 1.8.1's daily read rewrites the index (1.9's
  index keeps the matchable keywords beside the allowlist). The installer blocks downgrades, so this needs a manual
  reinstall or a portable copy. 1.8.1 doesn't know `LibraryIndex\Summaries` either,
  so a sign-out under it leaves that user's matches (category ids per title id) on this PC (BH-190-q3).
- **BH-190-m2: a show's summary is read once.** A show the server re-identifies, or whose overview is edited or filled in
  later, keeps its first summary's categories until the word lists change (`TextPass.Plan` asks a title again only when
  it had no summary). Re-ask by id the titles whose index entry changed (a stamp of name, year and provider ids), or a
  slow rotation (a thirtieth a day).
- **BH-190-m3: the fake server's shows nearly all have a summary.** Its blank-overview shows keep a tagline, which the
  pass counts as a summary: 1.3 % unknown to the app, not about 8 %, so the harness barely runs rule 4's unknown path.
  Blank the tagline with the overview in `_big_shows` and give generated shows taglines rarely (real servers: 0 of 31).
- **From the offline run, for later:** word lists too broad on a big library (School Comedies 868 shows; Paranormal
  Investigation takes nature documentaries; LEGO Series takes Rick & Steve: changing a list reads the summaries once); no
  seasonal row on a library without tags (Christmas and Thanksgiving are tag-only); "Superhero Series" and "Superhero
  Anime" in one row (different families, one theme); More like by people alone drifts (a sitcom's More like offered a
  cast member's crime drama).
- **A server that refuses the summaries' read** (HTTP 401 or 403 on the lean request) never has a week's categories kept
  (fix A waits for the summaries): the row is chosen again at each build (it can move as plays come in) until the
  next sign-in lets the pass try again.
- **The census tool** (`tools\collections\Census`) keeps its own matcher: it doesn't know fix B's rule (a length keeps
  the titles of no length where most of their kind have none), so it undercounts length rules on such a library.
- **BH-190 nits:** the pass's logged duration includes the time it was paused, and "the pass waits" is logged once for
  each page in flight (q1); Categories off keeps the weekly history of the categories shown, as a sign-out doesn't (q2).

## Nixie 1.8.1: the fix release
Released 2026-11-25 at 9:41 PM (`eae19dd6`, tag `v1.8.1`). Three streams (back, mem, minors), each reviewed when done and
again after its fixes, a second review of the collection fixes, a bug hunt (`docs\bughunt\BH-181.md`, local) and a
hotfix for its Major. CHANGELOG.md has what it fixed.

**Fixed** (beyond the 1.8.1 queue): BH-181-M1, a first start's settings race in `LocalSettingsService` (one lock for
every read and write, a temp file per write; `drive.ps1` now fails a run whose app log shows XAML's unhandled exception or
a failed index read); BH-181-m1, "Next after" the very film offered (now the film watched last); Made by Nixie's fixes
from the offline run on the owner's library (`docs\reports\Made by Nixie on the owner's library 2026-11-25.md`, local).

**Left (the next fix release):**
- **A reopen during a close freezes the new window up to about 2.3 s** (new in 1.8.1): the startup sign-in runs on the UI
  thread and waits on `InstallDeviceId`'s lock while the slot claim waits for the closing copy (`InstallDeviceId.cs:73-111`,
  `App.xaml.cs:146-151`, `DefaultActivationHandler.cs:75`). Fix: expose the startup claim as a Task and await it before
  `Authenticate`.
- **The lifecycle gate's restart-playing-wait passed without waiting in Cinematic and Editorial**, and `-Quick` made slot 1
  unseen by its "one device" check (`8-lifecycle.ps1:67-102`, `g4-common.ps1:200-208`). Fix: require the closing copy's
  `[close] … slot (0): kept until…` line and a claim time no shorter than the let-go delay; read `[device] … slot 0` from the
  new copy's log. App hardening: decide `owed` and release the slot before `sender.Hide()` (`App.xaml.cs:533-547`).
- **Closing during Windows Media Player playback** still frees the slot while its Stopped is owed (`CloseSequence.cs:34`):
  add `IJellyfinClient.HasUpstreamPlayback` (`_currentItem is not null`) to `owed`.
- **A crash of the closing copy during the wait** keeps the starting copy waiting out the 3 s (`InstallDeviceId.cs:353-358`):
  also wait on the closing process's handle.
- **A play dated ahead of the PC's clock** ranks as "dated" until the clock passes it, then "fresh", moving Home's first row
  (`Hold.cs:41`): allow a small future tolerance.
- **No page-level test** that a two-film franchise pinned in 1.8.0 lands in Saved after the update (only `Find` is tested).
- **BH-181-m2:** Christmas with fewer than 8 unwatched titles never reaches This week or Home, though Settings promises it
  from 20 November.
- **BH-181-q1 to q5** (nits): See all, a tile, Back, Back loses See all (since 1.7.4); See all's grid tiles say no place to
  Narrator; the Collections page's check behind Back isn't newest-only; a reopen past 3 s is slot 1 for its run (as
  designed); the per-library counts' edge cases. Details in the report.
- **The focus180 gate check can't set up its case** when the people read finishes before This week shows (seen in the
  release gate in Cinematic, and alone in Cinematic and Drive-in): hold the people read in the fake server until the tile
  has the keyboard.
- **Drive-in's Home Back at 1280 × 720 or maximised** late in a long run (1.1 to 1.9 s under load; 38 of 38 alone), 1.8.0
  too: in the back stream's entry above.
- **For the owner's call:** each library's preset strip still offers two-film franchise pairs nobody started
  (`NixiePresets.cs:90-91`); the 3+ rule covers the Collections page and its count.
- **TV:** the new reason-line wording and the collection rules (`ReasonLine`, the franchise floor, Christmas from
  20 November) are desktop only; Nixie for TV needs the same in 1.0.1.

## Nixie 1.8.0: Collections, better
- **The plan** (the owner, 2026-11-22: "Yes, with P1", a release of its own before the player; 2026-11-23: "we should be
  able to reverse the direction of the sort in collections"): the four P1 items of the local report
  `docs\reports\Useful Made by Nixie collections.md` and the reverse toggle. P2 and P3 aren't approved: no Browse by, no
  new library filters, no item-page links, no themes table, no National Film Registry or Criterion lists, nothing on the
  TV. Four streams cut from 1.7.5's fx1 at `794e9a1b`, no two writing the same file: t (titles, reason lines and badges;
  the shared API first), a (anchors, and the people step in the index), s (the Spotlight, then the reverse toggle on the
  Collection page), l (the lineup, Home, This week and See all's toggle).
- **Merged** (2026-11-25, 3:12 AM, `wip/rel-1.8` from main's `7f7a7176`, 1.7.5): `41a6ccbd` records `wip/rel-1.7.5`
  (`0629ba5e`) as merged (`-s ours`): 1.7.5 is on main as one squash, so the streams bring only their own changes. Then
  t (`48a93ea0`, its head `884b84c9`), a (`a6760988`, `59032b9a`), s (`c4bcad68`, `cd64b5eb`) and l (`aaee58b2`,
  `b7170408`). After them: `wip/175-lifefix` (`9a15e5b3`: `c5d80392` and its review's fixes, `8cf35b1e`), these docs
  (`1dcf4ec8`), and the bug hunt's fixes, `wip/180-fix-a` (`3710ae88`: `099f23df`) and `wip/180-fix-l` (`35850e11`:
  `22de103e`).
  - Conflicts: at a's merge, `LibraryIndex.cs` (a's people-only read kept beside 1.7.5's saved-since read). Inside the
    streams: s merged a (`d654896e`: the ids test's list in `SmartCollectionsTests`, both builders kept); l merged t, a
    and s (`b14446ad`: `MoreLikeBuilder`, a's finished rule kept in `AnchorData.LikeOf`); l and s merged
    `wip/rel-1.7.5` at `ece995d8` (`LibraryIndex.ReadFromServer`: a's people-only read kept).
  - Outside a stream's own files, as agreed: `SmartCollectionCatalog.cs` (a's and s's builders, a line each in
    `PublishedBuilders` and `IdPrefixes`), the census and ids tests in `SmartCollectionsTests.cs`, Home's fixtures in
    `CollectionsPageTests.cs` and `TrendingPagesTests.cs` (the lineup's floors), `FluentFin.Core.csproj` (one
    `EmbeddedResource` line for the Spotlight's studios), and four lines of 1.7.5 back's `HomeViewModel.cs` (l: the
    midnight hooks in `Returned` and `LoadSections`).
- **P1-1, the lineup** (l, `SmartCollections\CollectionLineup.cs`): kinds map to slots (keywords to themes, awards to
  canon, Acclaimed, Under 90, Seasonal, Unfinished, Trending for Home's merged row only, the four new kinds to their
  own); franchises, saved filters, popular lists and on-demand kinds have no slot (no evidence). Floors: 8 unwatched,
  a franchise 2 owned and 1 unwatched, a person 5, a canon 10 or 10 % and 5 unwatched; a theme's ceiling max(30, 1 % of
  films); artwork in 6 of the first 8 posters where at least half the index has a poster (the throwaway 12.4 has 140 of
  25,736: no artwork gate there); coherence drops the bottom third of themes and canon; greedy novelty (Jaccard > 0.5
  with a better one taken, or more than half the first 8 posters shown already); caps (Next in 1, More like 2, More
  from 1, Spotlight 1; Acclaimed only while no canon is taken); 10 slots; seeds by FNV-1a over the local date (daily
  slots the day, themes and the Spotlight the ISO week, canon and seasonal the month, the personal slots 3-day
  buckets). The lineup itself takes 25 to 87 ms at 25,000 titles. `CollectionLineupTests`, `HomeLineupTests`.
  - Home: at most 3 rows (default 2, `CollectionsHomeLineupRows`; "A third row of picks"), personal first, then
    seasonal, trending or the Spotlight, then the lineup's order; Unfinished series apart and not counted. "This week's
    picks" is its own stored switch (`NixieHomeRow.Picks`): 1.7's "A collection a day" (`Rotating`) turned off hid one
    row a day, and as the first build read it, every personal row (the review's Minor 4); turned off, it now hides
    nothing.
  - The Collections page (after 1.7.5's back merged): This week first under Made by Nixie, the lineup's tiles in order,
    never a See all; a collection This week holds is the lineup's version everywhere on the page. A kept page counts a
    new local date as stale (This week made again on Back).
  - Its review (`b2981456`; no Blocker or Major): five Minors, fixed in `9a4ff917` and `c19126bb` (canon and Acclaimed
    could both be lost; the artwork gate dropped a small Next in, now only rows of 8 or more; the caps untested; the old
    switch above, and a filter after the cap; Home's rows swapped while shown, now replaced in place), and the second
    midnight path (`HomeViewModel.cs`'s fresh branch, wired in `b7170408`).
- **Home's first Made by Nixie row** (the coordinator's perf Major on l: with a's slots, Home's first row came 9.3 s,
  then 15.5 s after the index read on the fake 25,000; most of it the fake's pages twice as slow that run, Nixie's own
  share about 0.4 s): `9a4ff917` shows the first row from a first read's first pages, puts the saved index behind the
  saved page, keeps a's anchors and More like's alike titles per index (warm 186 to 307 ms down to 60 to 92 ms), and
  logs "Home: its first Made by Nixie row in N ms since Home opened, from X" once a visit. `then-180-first-row.ps1`,
  first start, three runs each: before 14,352 / 14,700 / 15,636 ms and 14,726 / 12,412 / 11,341 ms (the whole read);
  after 1,187 / 798 / 2,112 ms and 1,034 / 1,002 / 1,015 ms. Next start, from the saved page: 210 to 624 ms. `56b47345`
  starts s's `BuildLaterAsync` beside the build: the rows first, the Spotlight after, in place.
  - Its re-review (`b7170408`): a Major, older than l (since before 1.7.5): `SaveShown` read the session when it saved,
    not when the fill began, so a sign-out and a sign-in elsewhere during a fill saved the first server's Home as the
    other's, fresh (the Spotlight's wait widened the window to 1.5 to 3.5 s; reproduced). A fill now notes its server
    and user when it starts and swaps or saves only while that session is signed in. Six Minors: Back kept a
    first-pages row (a kept Home is filled while hidden); a first read's pages are titles A and 0 to 9 (only a full
    Acclaimed or Under 90 minutes shows from them, never saved); the midnight hook was unwired (wired); the first week's
    Spotlight was kept before the people came (kept only once `PeopleCovered`); the Collections page waited for the
    Spotlight (it shows first); a failed rebuild cleared the rows (the lineup without the Spotlight stays). A row taking
    a new lineup's collection keeps its cards for the same titles (`NixieHomeRowViewModel.Take`), and `ShelfRow` hands
    the keyboard to the card in a replaced one's place (`RowPaging.FocusAfterReplace`).
- **P1-2, anchors** (a, `SmartCollections\Anchors\`): finished is a film played or a show at 90 % of its episodes;
  rewatched a finished title played twice or more; favourites count, but don't start a franchise. `Hold`: 3 calendar
  days, a title finished in the last 3 days first. `PeopleIndex` (directors and the top 3 billed), `TitleSimilarity`
  (IDF cosine over namespaced features). Six candidates a kind at most, best first; More like and More from keep their
  own order on their page; none in a library's presets strip (`Whole`); census notes with each kind's time.
  `AnchorsTests` (20), `PeoplePassTests` (6), `IndexOnABigServerTests.People180.cs` (5).
  - **The people step** (1.7.3 dropped the people pass, the owner's answer 1; P1-2 and the Spotlight need it, so it
    comes back behind the titles, once, then by id): directors and the top 3 billed (`IndexEntry.PeopleOf`),
    `PlayCount` and `LastPlayed`, read behind the titles in the same read; the titles never wait. An index saved
    before 1.8 reads only its people. Later reads ask for new titles' people by id (`GetPeopleByIds`), at most hourly;
    R during the step reads the titles again. `PeopleCovered` (98 % of the titles' people in, none due): More from and
    a person's Spotlight wait for it. Person ids aren't saved: about 168 bytes a title (19.3 to 23.4 MB at 25,738
    titles), a start's load 206 ms (`SavedIndexSize180Tests`).
  - Its review: two Majors, fixed in `0d659a8f`: a rewatch was any title started twice (`PlayCount` counts starts),
    now only a finished one, with no count said; a step cut short (a failed page, R, a close, a sign-in elsewhere) kept
    nothing and began again (1.7.1's whole people pass took 682 s on the owner's server), now it keeps what came, saves
    every minute and asks for the rest by id. Its four Minors (calendar days in the hold; the 90 % rule in More from
    and More like; a sign-in elsewhere cancels the running read; a test of the people-only read). The re-review (no
    Blocker or Major): four Minors, fixed in `59032b9a` (a test of the cut-short keep; `PeopleCovered` instead of a
    flag set on partial people; a 401 or 403 in the step keeps what came; index writes in order, an older one never
    after a newer one).
- **P1-3, the Spotlight** (s, `SpotlightBuilder.cs`, `SpotlightStudios.cs`, and
  `SmartCollections\Data\spotlight-studios.json` with 30 studios that have a house style, embedded): a director with 6
  films, an actor top-3 billed in 8 titles, or a listed studio with 6; 5 unwatched; their best 6 at or above the
  catalogue's 70th percentile of the shrunk score; coherence; one a week from Monday by the ISO week, directors and
  actors in turn, never the same twice running;
  `Reason.Until` the Sunday. It is made after Home's first rows (`SmartCollectionCatalog.BuildLaterAsync`,
  `LaterReady`), and the week's pick is kept in `SmartCollectionStore`. `SpotlightTests` (23),
  `SpotlightPeople180Tests` (25,000 titles with people: a person picked, never the long tail; gates 137 ms, the pick
  4 ms).
  - Its review: two Majors, fixed: a show 90 % watched counted as unwatched (`dcefa64b`, `AnchorFinder.Finished`), and
    Home's first Nixie row waited for the Spotlight's build (`cd64b5eb`: Home's build 294 to 397 ms with it, 149 to 259
    without). Four Minors, fixed: the pick could change mid-week or come again (kept for the week), Newest first began
    with the undated films (last both ways, `d6ca53dd`), the Order button's width moved the toolbar (216 and 140 px,
    `b0c0d330`), and a clock before 2001 (`eb81adfb`).
- **P1-4, titles, reason lines and badges** (t): `NixieTitles` (Next in, More like, More from, Spotlight; `Check`
  refuses "Your" and any word about the viewer), `ReasonLine`, `ReasonCount` and `ReasonFacts` (a reason may say what
  the user did with a title, a title never), the end date absolute ("until Sun Nov 29") so a saved Home page is never
  wrong the next day; `AwardFacts` from Wikidata's award lists (won beats nominated, at most 2 badges a tile, a
  collection of an award shows none of itself), trending tiles included; the tiles in four themes (the words area from
  Windows' text size: 124, 154 and 184 px at 100, 125 and 150 %; badges on up to two lines; the count's parts on their
  own lines); `TileAutomationName`. Every existing builder's reason, no `Why` starting with "Your", and Home's
  trending row "Trending on this server" (`TrendingCollections.HomeRowTitle`). A saved filter's tile says its library and what it
  keeps (1.7 said "0 titles" on every one; `f704e998`). `BuildAll` at 26,000 titles, median of 5: 85 to 94 ms without
  award lists, 115 to 122 ms with 9.
  - Its review: one Major in l's file, which l had already (`NixieRowKey` without the reason and badges kept a 1.7.x
    saved row without its reason line after the upgrade; in since `f76ec19c`, with its test). Minors, fixed in
    `d58d6774` to `884b84c9`: badges cut with "…", the count line cut, the timing test's 20 s bound (now 4 times a
    reference work timed in the same run: a 10 times slowdown fails), and the sizes 1280 × 720 and 2560 × 1392 checked.
- **The reverse toggle** (s on the Collection page, `87d4b426`; l on the Collections page's See all, `4e94c586`;
  `ViewModels\SortDirection.cs`): `Reversed` per user and view for the session (`SortDirections.Remember` on the user's
  press only, `Recall` on Back, Forward and R), the order mirrored, undated films last both ways, then Hide watched; its
  words from what the order runs by (`OrderRuns`), its Narrator name "Newest first, switch to oldest first", both
  directions' words in one cell so its width never changes (rule 7). Save as playlist takes the order shown.
  `CollectionReverse180Tests` (11), `SortDirectionTests` (27).
- **Off-screen runs** (each on its stream's own build, before the integration): `then-180-tiles.ps1` (t) 18 checks a
  theme in all four at 1920 and 1100 px wide; at 1280 × 720 and 2560 × 1392 no failure, with a per-size check of the
  words inside the tile (Cinematic's and Drive-in's first franchise search timed out and skipped 4 checks, which the
  per-size check covered; a skip fails since `884b84c9`); `then-180-reverse.ps1` (s) 22 of 22 in each theme on
  `cd64b5eb` (keyboard first, a click, three quick presses, gamepad A, Narrator names, every order both ways with no
  toolbar move, Back, Forward, R, a playlist);
  l's This week check (Home's rows, This week at 1920 and 1280, See all's button by keyboard, its name, its bounds on
  the flip, kept after Back) 13 of 13 in each theme on `4e94c586`; `then-180-census.ps1` (s) passes on the fake 25,000
  (17 collections in 289 ms; no Spotlight there: the fake has no people and no listed studio).
- **Live, on the throwaway 12.4** (a's `LiveIndexTests`, opt-in; 25,738 titles, durations only): first rows 0.84 s,
  the titles in 8.3 s, the people step 9.5 s behind them (36 pages), 100 titles' people by id 78 ms; a restart's saved
  index 189 ms and the Collections page 1.86 s; as an account with 1,000 films watched, 1,000 anchors, More like in
  85 ms, the published build 303 ms, the Collections page 2.0 s.
- **Since 1.5, found by 1.7.5's release gate** (`c5d80392`, from `wip/175-lifefix`, reviewed for 1.8): the update
  helper's lock (`Local\Nixie-update-install`) is one for the whole Windows session, so any copy's install ended every
  Nixie starting meanwhile, on any data folder, and its reopen request went to an Updates folder that helper never
  reads, so it never came back. `UpdateHandoff.StartEndsForInstall`: a start ends only for the installed copy (its files
  are the ones replaced) or a copy whose data folder handed the install over; any other goes on and logs "another
  copy's install is under way". `AnotherCopysInstall_DoesNotEndAPortableCopysStart` fails with the old rule; the
  lifecycle gate with its check's fix (`a2f8186b`): 4 of 4 themes, 27 of 27.
  - Its review's three findings, fixed in `8cf35b1e`, each with a test that fails with its fix reverted: an installed
    copy started on another data folder ran against half-installed files (a major upgrade removes the registry's
    `InstallFolder` and writes it back near its end), so the helper also holds a lock named for its program folder
    (`UpdateHandoff.FolderMutexName`), and a start ends while its own folder's is held; a finished `pending.json` (one
    with `install-result.txt`) no longer counts as handed over; the call site passes `IsMsiInstall()` and its program
    folder, not `CanSelfUpdate`.
- **The 1.8 bug hunt** (the local report `docs\reports\Bug hunt 2026-11-25 (1.8).md`, on `aaee58b2`: 13 off-screen runs
  on the fake server, at 25,470 titles and real shape). Its two Majors and three Minors were fixed before the build
  (`22de103e`, `099f23df`), with their tests:
  - BH-180-M1: the people coming in remade This week, and the keyboard on one of its tiles went to the title bar's Back
    (Classic and Drive-in; Enter or a gamepad's A then left the page). The Collections page's rows are kept by what they
    are and take a newer row's tiles in place (`CollectionsRow.Take`); `ShelfRow` follows its card through tiles put in
    and moved (`RowPaging.IndexAfterInsert`, `IndexAfterMove`). `then-180-focus.ps1`.
  - BH-180-M2 (rule 9): with every kind switched off, Home still had two Made by Nixie rows, This week four tiles, and
    the people step read every library: 1.8's four kinds had no switch. Settings > Collections has one each for Next in,
    More like, More from and Spotlight (`SmartCollectionKinds.Switched`; More from's and Spotlight's say they read the
    titles' people); every switch off is Made by Nixie off, and the page says so again. The people step runs only while
    More from or the Spotlight is on (`CollectionSettings.PeopleWanted`); turning both off stops a running one, and
    turning one back on starts it (`LibraryIndex.PeopleSwitched`). `then-180-off.ps1`.
  - BH-180-m1: a pin of last week's Spotlight, or of a pick that moved on, vanished from Saved. A pin Nixie no longer
    makes is looked for by its id (any kind; a Spotlight among its candidates), else kept in Saved under the title kept
    with the pin (`SmartCollectionStore.PinnedTitles`), "Ended", and its page says "This collection has ended" and how
    to unpin it.
  - BH-180-m2 (rule 2): the people step held every page whole (each title's whole cast and crew, image tags and
    blurhashes) until it ended, and every save built the whole index as a tree. `IndexPages` keeps ids only for the
    people and hands each page over as it comes (`PageCame`); the index is streamed to its file (`UserFiles.WriteAs`).
    At 25,000 titles with 40 people each: the step's peak above the titles 858 to 200 MB, 2.6 to 1.0 s; with R halfway,
    670 to 207 MB; halfway through, no page still held (`PeopleStepMemory180Tests`). On our QA Jellyfin 12.4 (3,073
    titles, their real casts): 3.5 to 2.7 s.
  - BH-180-m3: 1.8's off-screen checks weren't in any gate manifest. `tools\gate\manifest\c180.psd1`: week180 (Home's
    rows, This week, See all's direction; four themes at the gate's sizes), tiles and reverse (four themes, sizing the
    window themselves), focus180 (four themes) and off180 (Classic); census and first-row nightly. `test_gate.ps1` fails
    on a `then-18x` script in no manifest. `then-180-week.ps1` and `then-180-first-row.ps1` are in the repository now.
  - Its six nits are left (below).
- **Suites:** the release build (`cd11a3b5`): Core 5,961 passed, UI 1,861 passed, none failed; backend's ran; Defender:
  no threats (folder, MSI, zip). **The release gate** (verify-package, 4:40 to 7:20 AM): 78 of 91 jobs in 160 min,
  beside a TV gate run. Triage (`wip/180-gatefix`, check fixes only, `0f21a073`, `d666e075`):
  - `tiles` ×4 and `collections` Classic: the checks expected 1.7.5's Home rows (Acclaimed). 1.8's lineup puts Next
    in, More like and Unfinished series there, so the checks now ask the lineup. Rerun: tiles 25 of 25 in four themes,
    collections 35 of 35. A Home with no lineup rows still fails them.
  - `item-buttons` Editorial: a harness race (its Space went to Play, which takes the keyboard on arrival); 46 of 46.
  - `scrollstress` Drive-in: the `0xc0000409` fail-fast in `Microsoft.UI.Input.dll` (1.7.5's known crash), its
    second sighting, inside WinUI.
  - `back`: Cinematic's series cell was load (the app showed it in 14–17 ms). Drive-in's Collections cell put the
    keyboard back on the tile in 1.3–1.5 s in the full runs, against 155–163 ms alone on 1.7.5 and on 1.8. Not proven
    load or code: a follow-up for 1.8.1 (This week's refresh on Back is the suspect).
  - `rows` ×4 at 2560 × 1392: the large monitor was off.
- **Left:**
  - The bug hunt's six nits:
    - BH-180-q1: a Switch user during the Spotlight's build (about 0.2 to 0.7 s) saves user A's pick as user B's week
      (harmless: B's build skips an id it doesn't have); `MakeLater` should pass its store's key.
    - BH-180-q2: every tile has the Nixie words' height, so a server collection's or a playlist's tile has about 85 px
      empty below its two lines, and those rows are taller.
    - BH-180-q3: some words read oddly: "Shares Germany, …" (a country as a shared trait), and without TMDb's
      franchise names "Next in The Frontier and the Mirror films".
    - BH-180-q4: after a restart just after midnight, a Home page saved under 5 minutes before it shows yesterday's
      lineup until the next visit (`s_nixieDay` is empty in a new process).
    - BH-180-q5: `SmartCollectionCatalog.LaterReady` has no subscriber in the app (dead code, or a test-only seam).
    - BH-180-q6 (by design): on a first start, Home's rows are made before the people are in and aren't made again when
      they publish, so More from and the Spotlight reach Home at a later visit or R (This week takes them at once). On
      the next start Home swaps two of its rows about 2 s after it opens: each upgrade's users see that once.
  - Next: midnight, the week's turn (Sunday to Monday) and a clock change were only read from the code
    (`RefreshNixieIfNewDay`, `CollectionsViewModel.Returned`'s new date, `SpotlightWeek` and the ISO-week seeds): dev
    builds have no clock hook, and no run touched the system clock. A `NIXIE_HARNESS_NOW` (dev builds only) would let
    one off-screen check cross both.
  - A title finished on this PC reaches the personal picks at the index's next read of plays, not at once: the index
    doesn't hear `ItemUserData.Changed`.
  - Home's row taking a new lineup's collection with the keyboard on it: unit and source tests only (`RowPagingTests`,
    `NixieHomeRowViewModel.Take`); the gate's focus180 checks This week's, not Home's.
  - Next in and More from made nothing on the throwaway 12.4 (no franchises there, and people on 3 titles: its
    metadata is offline), so neither has been seen on real data. The lineup wasn't timed cold on the throwaway itself
    (its shape in a unit test: 105 ms).
  - 125 % and 150 % text size and Narrator itself can't run off-screen: 1.8.0's hand checks (Hand checks, recorded).

## Nixie 1.7.5: Back is instant, every remaining fix, and the basics gate
- **Merged** (2026-11-24, `wip/rel-1.7.5` from main's `d0a61039`: `c7b5f72d`, 1.7.4 plus docs, with the roadmap's
  repair): eight streams cut from `c7b5f72d`. The fix streams merged after their reviews and again after their fix
  rounds; the gate streams merged as they finished, and again with the bugs their checks found, with one combined
  review of their app fixes and the runner after (below). fx1 (`487c47f1`, its Minors `88481d60`), fx2 (`ce9e8b31`,
  its Major and Minors `5793c559`), back (`ece995d8`, its Majors `c4208db6`, its re-review's Blocker `05892548`), g3
  (`de76a2cc`, the Undo notice `30b2b876`), fx3 (`8168e622`, its Blocker `6e2a5f84`), g4 (`cff4fed5`, its three bugs
  `3aa0c91b`), g2 (`76c06d06`, More options `e72e3fb9`), g1 (`34f39c6b`, Switch user `5853c835`). back took
  `wip/174-back`'s own commits by cherry-pick (`caba80c7..5689ed6e`, now `948a2540..820dd524`): its merge base was
  before 1.7.4, so a merge would have replayed 1.7.4 against itself.
  - Conflicts: fx3's and back's new `Ui175Tests.cs` (an add/add at fx3's merge, a rename at back's second): fx3's keeps
    the name, back's is `Ui175BackTests`. The rest merged by itself: fx1's additions to fx2's `JellyfinClient_Index.cs`
    and `IJellyfinClient.cs`, and one line of `build-release.ps1` (the LiveTrending category left out of the release
    build, as LiveOutside and LiveIndex); fx2's changes to `ItemUserData.cs` and `UndoToast.cs`, which the brief gave
    fx3 by mistake (fx3 never touched them).
  - g3's manifest had a 0x04 byte where `checks\4` was (an edit ate the backslash and the 4); `run-gate.ps1 -List`
    refused it, and `38a7b853` put it back.
- **1.7.3's closing guard on every new timer and frame handler** (`UiDispatch.Tick`, `App.IsClosing`): back's timers,
  now held by their pages, do nothing once the app is closing (the search results' place and the Collections page's
  arrival focus tick through `UiDispatch.Tick`; Home's restore, in four themes, checks `App.IsClosing` first). fx3 put
  the frame-driven callbacks outside the player page (`Storyboard.Completed` and `ImageOpened` of Home's heroes,
  Cinematic's preview stage, the backdrop's fades and pictures, a picture's fade in, the theme switch's fade) through
  `UiDispatch.Frame` and `UiDispatch.Routed`; no `CompositionTarget.Rendering` handler exists outside the player page,
  whose three were guarded already. `Ui173Tests` scans every `Rendering`, `Completed`
  and `ImageOpened` handler (17) with comments stripped (a guard named only in a comment passed before). The close's
  watch (`CloseWatch`, below) is a thread pool timer that only logs.
- **Fixed in 1.7.5, from the fix queue** (each with a test that fails with its fix reverted):
  - BH-171-m5 (fx1): a library's change is read as the titles the server saved since the index's last read, less a
    day (`MinDateLastSaved`: 12.4's `/Items` has no `MinDateCreated`, and `DateCreated` can be a file's), merged into
    the saved index. Every title is read as before when the check's count isn't explained, the libraries changed, the
    index is an older revision, a page failed, or more than 5 pages came. The throwaway 12.4 (25,736 films) honours
    the filter: 0.21 s in 2 requests, against 9.5 s in 28 for every title. One request a library (23 on the owner's
    server, against about 57 for every title). Its review's Minor (a removal hidden behind an older-dated addition, the
    count the same) is why it reads by the date saved, not added.
  - Stream I's Minors (fx1): the plays-only read only when no check is due (`00916b90`); "titles" while the total is
    only "about" (`IndexProgress.Text`, Core); the old-format flag cleared once a read of every title is in, with a read
    begun this run holding the retry for the hour (`db6d0a84`); `LibraryIds` saved only for titles in two or more
    libraries (`ce99c788`).
  - M1's and M2's Minors (fx1, first, for 1.8's builders): `Find` collapses an index once a batch (one collapse for 8
    pins on 36,000 entries; reverted, 8); `RetiredCollections.ForgetAsync` is one locked store call (said once, the file
    written once; reverted, 6 times); `NixiePresets.For` makes the strip's kinds through `BuildKinds`.
  - BH-170-q2, q3, q5 (fx1): `LiveTrendingSourcesTests` (category LiveTrending) through the app's own requests: 22 of 22
    answered 200, and Trakt takes the empty-body GET with `Content-Type` (`OutsideSource.cs:347-353` stays). Keys
    checked by length only; the guards never print one (its review's Minor). A per-source generation that `Forget`
    moves, with the cache cleared under the same lock (its review's Minor). `OutsideLists.Same` compares names, words
    and items.
  - B's Minors and the 5xx copy (fx2): `AnswerTrace` (the load's answers, seen by the innermost handler) and
    `LoadState.CauseOf`: a 200 with HTML (a `JsonException`, or Kiota's exception for a text/html answer) or a 511 is
    the connection, and a page that swallowed a 5xx gets the server's words (`CheckServer`). `LoadStateAnswerTests`.
    `live-release-check.ps1` warns on a 200 for an unknown API version; `upgrade-test.ps1` has the new repository name
    (its address checked, the script not run).
  - The integration's four: `CollectionsViewModel.ReadIndex` waits for its pages' pending show before `IsReadStopped`
    (back, `CollectionsReadStoppedTests`); the README's Collections screenshot retaken from 1.7.4's page, with its alt
    text (fx3); the 403 copy already said "the server's owner" in 1.7.3, now pinned by a test (fx2); `upgrade-test.ps1`
    (above).
  - Drive-in's item board (fx3): its top is 40 px at every width (`ItemStage.BoardMargin`); `Ui175Tests` checks its
    lights from 1100 to 2560 px (1100, 1280 and 1399 fail with the old 20 px).
  - BH-161-q1, q3 (back): "With <name>" pages a person's episodes (200, then 500 at a time, up to 2,200), shows its
    first page at once and reads the rest behind it (stopped when the page is left, read on by Back), and says "or more"
    by each show's own first year (one `GetItemsByIds` request). `PersonEpisodesTests`.
  - BH-161-q2 and `ClaimWindow` (fx2): a duplicate key is read as its last value and the file written again
    (`ReadLastWins`); `Current` claims a window slot whatever the id's source; the close frees the window's slot first
    (`ReleaseWindow` at the start of `CloseSequence.RunAsync`). `CloseSequenceDeviceSlotTests`. The gate's lifecycle
    check restarts twice, once with the old copy still closing: one device id.
  - BH-161-q4 and BH-151-m4 (fx2): the DLL search flags go in as `winmode`; the skip store (`skip_rules.py`, which
    replaced intro_sources' save in 1.6) keeps unknown keys, a newer format number and a show with only unknown marks.
  - `bridge_skip.refresh_rules` (fx2): a rule's segment keeps what it replaced, and `skip_rules.taken_over` gives it
    back before `add_rules`.
  - BH-151-m8 (fx2): `RecentPlays` keeps a play the server refused for an ended sign-in and sends its place (`SetPlace`)
    after a new sign-in of the same server and user. Its review's Major (a place refused after Sign in again was held
    and written up to 12 h later, at an unrelated sign-in): a refusal notes the sign-in's generation, a stop refused
    after a newer sign-in is sent at once, and the item's next play or a mark drops what is pending. Live check
    (`tools\qa-servers\live-175-owner-and-place.ps1`) on QA 12.4.0 and 10.11.11.
  - The sign-in ending's words (fx2): `ServerPower.NotTaken` (restart and shut down; the restart's polling stops), the
    scan, delete and scheduled task notices, and the toggles' reason in the Undo notice (`ItemUserData.RefusedText`):
    an ended sign-in, the server's 5xx, or the connection. "Sign in again with Switch user in the account menu." where
    no Sign in again button is near (its review's Minor). `SignInEndedWordsTests`.
  - Save as playlist (fx2): an earlier save is found by its id first (`SavedPlaylists`), and a playlist of that name
    counts only if it is the user's own (`IsOwnPlaylist`: one they can edit that isn't shared with them).
  - Home's row names (fx3): "Continue watching" in Classic's and Drive-in's Home (the row, Classic's loading title, See
    all's grid), the card menu's "Remove from Continue watching", the removal notice, the shortcuts' help and Settings,
    with the harness scripts that find them. `HomeRowNameTests` (XAML, code and TextBlocks).
  - Check now after the release notes (fx3): the harness's, not the app's. In each failing then-update run the harness
    never clicked: the notes' screenshots resized the window and left Check now out of view, where the harness's finder
    skips it. then-update scrolls it into view now; a loop of 20: 20 checks sent in Classic.
  - The Collections page's arrival focus (back): its retry timer held by the page, 40 tries, and a line when they stop
    (`[focus] CollectionsPage: the arrival focus stops trying after N ms: <why>`). Under load, 28 of 28 in Drive-in and
    Cinematic at 1920 and 1100 px wide, every first try taking the tile: the race didn't happen in those runs, so only
    `Ui175BackTests` checks the fix.
  - 1.7.4's two Back lines (back): search results shown by Back are searched again behind them when they may be out of
    date (`SearchBackRefreshTests`), and a big library left mid-read is kept and reads on from where it stopped
    (`PageKeepTests`).
- **Back is instant** (back, from `wip/174-back`): the view models of the last four pages left (`PageKeep`, keyed by
  their history entry and the session), given back to the page Back or Forward makes (`IKeptOnBack.Returned`),
  refreshed behind only when stale (a change counted meanwhile, or kept over 5 minutes). 1.7.5 adds Home, the
  libraries and the search results kept whole by the frame (`NavigationCacheMode`), each used only for its own history
  entry and dropped on a new Home visit, R, a theme switch, sign-in and sign-out. The place's line, `[perf] back:
  <Page>'s place put back in N ms`, names its steps (page loaded, scroll asked, view at place, card made, page kept
  whole). `NIXIE_HARNESS_LEAKS=1` logs the live pages after each navigation (`then-175-leak.ps1`).
  - Its review's three Majors: a big library dropped a page that came as it was left (1,000 of 1,200 on Back); a kept
    Collections page never read its pins, saved filters or settings again (a removed saved filter stayed);
    `SeasonPillFocus` and two more handlers kept every series page alive. The re-review's Blocker: `NavigationService`
    cleared the cache, then noted the dropped page, so Movies, Shows, Back showed Shows' cards under Movies' title,
    idle, with no Try again (a library's folder and a second search too); and its Minors (Home dropped by any library
    or search visit, a person's read behind not stopped on leave). Each fixed with a test that fails without it. The
    leak check: 50 rounds of series and episode keep 2 series pages (Classic and Drive-in); with the fixes reverted, 51.
  - Off-screen, `back-gate.ps1` (every answer held 2.5 s, the limit 1.2 s): its 6:45 PM run on `eb638b6d` had 63 of 68
    cells, with samesearch failing in all four themes (the Back key did nothing while the keyboard was in the search box:
    fixed, `1f6df4e4`, `BackKeysInTextTests`) and Editorial's film page at 1.8 s (fixed, `a980ca05`: 263 ms). The final
    grid on `971d5595`: every cell within 1.2 s in all four themes on a quiet run. Under two Android emulators' load,
    128 of 140; the 9 over 1.2 s logged their page shown within 20 ms (load) and passed on quieter runs. Closest to the
    limit: a film page (809 ms quiet, rebuilt on Back) and the Collections page (about 1.0 s in Drive-in and Editorial).
    The release gate runs every Back cell in four themes at 1280×720 and maximised (`manifest\back.psd1`); the arrival
    and leak checks are nightly.
- **The basics gate** (g1 to g4; rule 12): `tools\gate\run-gate.ps1` runs each manifest's checks
  (`tools\gate\manifest\g1.psd1` to `g4.psd1`; the pattern in `tools\gate\README.md`), each check in each of its themes
  a job in its own hidden PowerShell through `run-offscreen.ps1`'s slots, longest first by `timings.json`.
  verify-package runs it (its Gate run; `-GateSlots 5` on a quiet machine, else 3; a budget of 2 h). 30 checks, 70
  jobs on every release build; 7 variants (10 jobs: extra themes and sizes) are `Tier = 'nightly'` (`-Nightly`).
  drive.ps1's end-of-run close checks the exit code (1.7.4's Left; on 1.7.3 it caught a `0xC0000005` at a close).
  - g1, class 1: the sign-in methods (password, Quick Connect, a saved user picked) across a close, an abrupt end and
    an update; a wrong password; a sign-in revoked on the server; Sign out and back in; two users and switching; Quick
    Connect remembered; the closes; the self-test.
  - g2, classes 2 and 3: two servers added, switched, removed through their "…" by mouse, keyboard and gamepad, the one
    in use removed and re-added; the saved server's menu; every menu and context menu on every card kind and page
    (each item does what it says, nothing else happens, Escape closes it with the keyboard back); Continue watching's.
  - g3, classes 4 and 5: every row to its last card at full size (1280 x 720 nightly), the top bar lit on each page,
    every entry, the way up, search, Collections, the scroll stress, each item page's buttons kept after R, the trailer.
    The fake server's real shape (`FAKESERVER_REAL_SHAPE=1`): seasons of 13 and 24 episodes, long names, a film with a
    cast of 48, a person in 40 films, a box set of 40 and a library of 5,000.
  - g4, classes 6 to 8: playback, the player's controls after each interruption, mpv's own controls, every Settings
    switch across a restart, a theme switch on a series', a season's and a film's page, minimise, offline and two quick
    restarts, the hud, the keys overlay, the update check at start.
  - Revert checks: on the 1.7.3 build, signin-methods and signin-qc-remember fail (Quick Connect forgotten at the
    restart), servers 5 of 52 (where 1.7.4's fixes live), topbar 7 of 36 (a show's pages from Home lit Home), rows 13 of
    24 (Cinematic at 2576 x 1408), playback-basics, and lifecycle offline in Editorial (the film page's buttons behind
    its message); with 1.7.4's bars settle reverted, player-controls fails; on 1.7.4's code, item-buttons fails Back
    under the Undo notice in all four themes, and the theme switch crashed 3 of 3.
  - 1.7.4's gaps closed: Cinematic and Editorial at full size, 2576 x 1408 (rows 105 of 105 and 64 of 64); the server
    menu's flake after Escape (menus found by their popups' own window handles: 33 of 33 in each theme).
- **Real bugs the gate found, fixed before the build** (each with its test and the gate's check):
  - The Undo notice held the window's keys for its 10 s: Back, R and the rest did nothing after a season or show was
    marked (`WindowShortcuts.HasOpenPopup` asks `ArrivalFocus.CountsAsMenu`; `PageRefreshTests`). g3.
  - A non-admin's More options on a series' and a season's page did nothing (`JellyfinFlyoutConverter.ApplyPageMenu`
    in the five headers; `PageMenuTests`, 6 fail with the headers reverted). g2.
  - Editorial: Escape on an episode's menu put the keyboard on Up next's episode (back's `EditorialEpisodeGrid` guard;
    the menus check fails without it). g2.
  - A theme switch on a Drive-in film or series page ended Nixie ("Cannot find a Resource with the Name/Key
    DriveInBoardTextBrush"): `ThemeResources` shows the page again with the new dictionary, whoever chose it, and
    keeps the outgoing one at the lowest priority until the next switch. `ThemeSwitchTests`; 25 of 25 pairs in each
    theme. g4.
  - A film page showed its content behind "Couldn't load this movie" (Editorial: Play, Watched, Favourite, an empty
    Audio list): every theme's film page hides it (`ItemRowConverters.ItemContent`, `G4FixTests`). g4.
  - At 1280 x 720 an item page opened from Home arrived scrolled, its crumbs under the top bar: Play taking the keyboard
    brought itself into view (`ItemPagePlace.HoldTop`). g3, fixed by back.
  - Switch user ended a Quick Connect session, so switching back needed a new code. Decided: Switch user keeps the
    leaving user's saved sign-in, only Sign out forgets it, and a saved user picked from the list signs in at once.
    `QuickConnectRememberedTests` (3; all fail with the fix reverted); signin-methods 28 of 28. g1.
- **Fixed before the build, from the 1.7.5 bug hunt** (`docs\reports\Bug hunt 2026-11-24 (1.7.5).md`, on `5853c835`):
  - BH-175-M1 (Major, new in 1.7.5): every Back to a film page kept the old film page alive, and a return from the
    player the same (MoviePage 7, 12 and 22 after 5, 10 and 20 rounds of a film, More like this, Back, in Classic and
    Drive-in; 10 to 13 MB each). Back keeps the film's view model and hands it to each new page, and the "More like
    this" row (`ShelfRow` over `MovieViewModel.Similar`) subscribed to its `CollectionChanged` and never let go. The row
    now hears its items only from its Loaded to its Unloaded (`LoadedSourceWatch`, held by `WhileLoaded.Hold`; fx3,
    `635af517`, merged in `c640d4ed`). `Ui175Tests`: rows that showed a kept collection and left are collected, and a
    kept page shown again hears its items once (both fail with Unloaded not letting go). `then-175-leakfilm.ps1`:
    MoviePage 3 from round 5 to 20 in Classic, 3 throughout in Drive-in. Private bytes still grow 6 to 8 MB a round:
    BH-175-M2, older, queued.
- **The crash trail** (fx3): `UiTrail` keeps the last things done in the window (navigation keys by name, "typing" in
  a text box with no count and never a character; the wheel, presses, focus moves and pages by type and `x:Name`, no
  titles), written with every first-chance line. XAML's `UnhandledException` and
  `CoreApplication.UnhandledErrorDetected` log the exception's type, HRESULT, XAML's message, the stack and the trail
  (`CrashTrail`); what happens next is unchanged. Its review's Blocker, fixed before the build and never released: the
  first version noted every key, so a first-chance line after a refused password held its last characters.
  `before-175-trailkeys.ps1`: 6 of 6; 4 of 6 on the first version, whose trail held the whole test password.
- **Two crashes seen under stress, both pre-existing**: neither happened more on 1.7.5 than on 1.7.4, and neither came
  in fx3's A/B. In Cinematic at 2560 x 1392, three scroll stress runs on 1.7.4 (`e6e3f6cf`) and three on 1.7.5
  (`8168e622`) were all clean; at 1280 x 720, Drive-in and Cinematic on 1.7.5 were clean (14 of 14 each). No run had a
  WER event.
  - The fail-fast `0xc0000409` (`FAST_FAIL_FATAL_APP_EXIT`, code 7) in `Microsoft.UI.Input.dll` 10.0.27200.1054
    +0x4e49f came once, at 3:44 PM, in an fx3 build's Cinematic scroll stress at 2560 x 1392 (the season page's mixed
    bursts: posted wheel, UI Automation jumps, Page Down, End, Home). That build was 1.7.4 with fx3's work to 2:20 PM.
    It is the one such crash among 230 of Nixie's on this PC in ten days. The trail's wheel note asked the input stack
    for the pointer then; it no longer does.
  - `0xc000027b` in `Microsoft.UI.Xaml.dll` +0x3a9dbd is 1.7.3's Drive-in library crash (a stowed `E_UNEXPECTED`). It
    came twice on 2026-11-24 (3:21 PM and 3:55 PM) on g4's build, whose app code is 1.7.4's. fx3's scroll stress in
    Drive-in at 2560 x 1392: 14 of 14, no crash.
  - The crash trail can't log them: a native fail-fast ends the process before any handler runs. Only the Application
    log's WER events and a Report.wer remain (no dump). A first-chance line just before would carry the last things
    done in the window.
- **A close took 25 s, once** (g4's settings run, Drive-in, after the switches on Settings): `MainWindow.Close()` took
  24,999 ms with nothing logged in between and nothing in Windows' Application log; not again in two more runs (1.3 s,
  5.0 s). Cause not found. The close now logs the page it closes on, the window's Closed handlers done, its content
  unloaded, and every 3 s while it lasts "still closing after N ms; the last step: …" (`Services\CloseWatch.cs`,
  `G4FixTests`).
- **The gate-fix review** (the gate streams' app fixes and the runner, after the merge): two Majors in the new Switch user code, fixed
  before the build (`03f1cf25`): picking a saved user sent a password the server had refused through the typed path,
  never forgetting it, so three picks could lock the account; and the kept user's live connection stayed open after
  Switch user, so a cast could play with no page. Six Minors in the gate, fixed: a later PASS hid an earlier FAIL, a
  crash after the last check passed a run, part selectors leaked from the shell, a non-admin's missing More options
  passed on the film page, one close step ran outside its try, and verify-package could leave the gate out quietly.
  Every other review of 1.7.5 (fx1, fx2, back and its re-review, fx3, the bug hunt) had its Blockers and Majors fixed
  before the build, each with a test that fails without its fix.
- **Suites:** the release build (`44a43a10`): Core 5,724 passed; UI 1,846 of 1,847 (one timing test passed alone);
  backend 571. verify-package's package runs: 142 checks, 0 failed. Defender: no threats (folder, MSI, zip).
- **The release gate on the final package** (the jobs that failed on the first, rerun, 2:00 to 3:00 AM): menus,
  topbar, playback-basics and lifecycle 4 of 4 themes; back 133 of 140 cells. Six of the seven misses were the check's
  reading under load (the app logged each page shown in 4 to 33 ms). The seventh, Editorial's library at max: Back put
  the scroll back to 1,253 px in 543 ms, then the page moved to 302 px as the focused card (the one left) was brought
  into view, so the card is in view but the scroll isn't the one left. A Minor for the next release.
- **Since 1.5, found by the gate's lifecycle check:** a start ends ("an install is under way") when another copy's
  update helper holds the install lock, even one that isn't this copy's; fixed for 1.8 (`c5d80392`: a start ends only
  for an install of its own copy).
- **The release gate's first run** (verify-package on the first 1.7.5 build, 9:55 PM to 1:20 AM): 55 of 74 jobs passed, in
  204.9 min on 3 slots shared with two TV emulator gates, so well over the 2 h budget. Triage of the 19 failed jobs:
  - One app bug, fixed before the release build (`3b2452a7`): after playback, Back to a kept season page showed the
    episode's old progress ("1% watched" for 20 %), because Back's replay missed the play's own update.
    `playback-basics` 56 of 56 in four themes on the fix.
  - Check bugs, fixed (`bdeaef8f`, `98c3ec2d`, `a2f8186b`, `1a604967`, `db10eff5`): the top bar's lit-tab read,
    Back's sign-out log filter, Cinematic's tracks panel, the quick restart's wait (the new copy was at Home, signed in;
    the close now takes about 0.2 s), and the menus check when Nixie's player controls don't show.
  - Load: Back cells at 2.5–4.7 s whose app log shows the page shown in 6–29 ms.
  - Environment: the 2560 × 1440 monitor dropped off twice, so the rows checks at "max" ran at 1936 × 1048, and one
    Drive-in menus run and one Cinematic restart lost their window as it dropped. `run-gate.ps1` now retries a run
    that a monitor change ended.
- **Left:**
  - The rows checks at 2560 × 1392 didn't run on the release package (the large monitor kept dropping off); every other
    size passed. Rerun them at max once that monitor stays on.
  - Back with a popup open (the search box's suggestions) is ignored in about 1 of 17 samesearch cells, here and on
    the back branch; the check now names the popup. A Minor for the next fix release.
  - The gate's 2 h budget needs a quiet machine: with the TV gates running it took 205 min.
  - The gate's real time isn't measured yet. g1's full run (80 jobs on 3 slots, 5:49 PM) got no slot (fx3's run and
    the TV gates' two emulators held them) and was ended at 6:05 PM. The plan's estimate, from each job's measured time:
    about 73 min on 5 slots, 122 on 3. The TV gates hold a desktop slot for each emulator's whole life. <gate result and
    time>.
  - `back-gate.ps1` isn't in the gate yet (no `manifest\back.psd1`; g3 left its slot).
  - A library shown by Back isn't asked again when it may be out of date (it would be a read of the whole library: rule
    3); R reads it. A library left before its first page came loads again on Back.
  - A folder in a library has no Back check: the fake server has no folder, and the re-review's Blocker reached a
    library's folder too (its fix covers it; no run shows it).
  - "With <name>" wasn't timed on a real server with a person past 200 episodes (none of ours has one).
  - Signing out and into another server while Home is still filling can save the first server's Home page as the
    second's, shown at the next visit until it refreshes (`HomeViewModel.SaveShown` reads the session when it saves,
    not when the fill began). A short window, since before 1.7.5; fixed in 1.8.
  - The change read (fx1) costs one request a library (23 on the owner's server). A removal at the same time as an
    addition in a library the index skips (the count matches) isn't caught until the day's read (BH-175-m3, queued),
    nor a change while this PC's clock is more than a day ahead of the server's. The fake server ignores
    `MinDateLastSaved` and answers every title (BH-175-q4, queued).
  - Three paths keep the connection's words on a 5xx (fx2): the series page's episode list, `ServerFolderPicker` (an
    administrator's), and calls through Flurl (not traced). No harness check of the toggles' notice (the fake server
    can't refuse a favourite). `SignedIn()` after the new API client in `Initialize`: reasoned, not tested.
  - A UI Automation scroll of a row (Narrator's scroll, not the wheel) moves the keyboard to the page's first stop;
    telling it from Narrator's own SetFocus isn't possible at that point. fx3's guard against it also refused
    Narrator's SetFocus to that stop, worse for a Narrator user than the move, which no mouse, wheel, keyboard or
    gamepad user meets, so the guard was dropped (`3ff61efe`, merged in `d8d00130`): `ShelfRow` is as it was before
    `86902122`, and `Ui175Tests` checks that no row cancels a focus move. then-175-fx3 (13 of 13) checks the wheel, a
    resize, the arrows and Narrator's SetFocus to the first stop, and says the scroll's move. Other pages whose grid is
    in a ScrollView (a library, a collection, search results, a person's titles) may do the same to a card.
  - The scroll stress ran at 2560 x 1392 in all four themes, and at 1280 x 720 in Drive-in and Cinematic; Classic and
    Editorial at 1280 x 720 weren't run (the slots).
  - 150 % DPI can't be set off-screen (every monitor here is 96 dpi): the gate runs at this PC's scale and says so. A
    right-click and Shift+F10 can't be posted off-screen (the menu key and gamepad Menu raise the same
    `ContextRequested`), nor a real tap after a click. Hand checks, 1.7.5.

## Nixie 1.7.4: the basics
- **Merged** (2026-11-23, `wip/rel-1.7.4` from main's `2075a75e`, 1.7.3 as released): `wip/174-signin`, `wip/174-hud`
  and `wip/174-rows`, in that order. The three were cut from `5a064051`, 1.7.3's head before its two fix rounds, and
  main has 1.7.3 squashed (`30630d72`, the same code as `wip/rel-1.7.3`'s `7341e732`), so their merge base here was
  `fb5e2daf` and every 1.7.3 change would have merged against itself. `f1977959` records `7341e732` as an ancestor with
  no file changes (`-s ours`); each branch then merged against `5a064051`, and only its own changes met the fix rounds'.
  - Conflicts: one, `tools\README.md` (both new rows kept). `HarnessPointer.cs` merged by itself (the hud's kinds 5 to
    8 beside the rows' hover and drag), as did `ShelfRow.xaml.cs` and `EditorialHomePage.xaml.cs` (1.7.3's closing
    guards kept in their timers). `CinematicTabStrip.cs`, `HarnessPresetSource.cs`, the Collections page, the Settings
    page and `then-160-collections.ps1` didn't conflict: the 1.7.4 branches don't touch the last four, and only the
    rows touch the tab strip, which the fix rounds didn't.
  - One test met 1.7.3's fix round: `BarsSettleTests` read `OnTick` up to its first `}`, which is now the closing guard's
    block; it reads the whole method.
- **1.7.3's closing guard on every new timer** (`UiDispatch.Tick`, `App.IsClosing`): 1.7.4 adds one timer, the bars'
  settle (`MpvPlayerControls.Bars.cs`). `SettleBarsLater` does nothing once the app is closing or the player has gone,
  and `OnBarsSettle` ticks through `UiDispatch.Tick`. `EdgeScroller`, `LeadPanel` and `CastCard` have no timer (a drag's
  steps in the harness only). `Ui173Tests` lists the settle beside 1.7.3's player-page guards, and its scan finds 30
  `Tick` handlers (1.7.3: 29).
- **The reviews' Minors, fixed at the integration** (no Blocker or Major in either review; each with a test that fails
  with its fix reverted):
  - The hud's m1: the Next episode button has the bars' fade and takes clicks, so left faint a click meant for the video
    started the next episode. The settle takes it, each element only while it shows.
  - The hud's m2: the settle under the closing guard (above).
  - The hud's m4, for 1.9's picture in picture: an `Unloaded` that comes after the player's new `Loaded` (a move) no
    longer stops its heartbeat and settle.
  - The rows' m2: a press that leaves the row before it is a drag is forgotten (`RowDrag.Left`): released outside the
    row, a left button held over it later started a drag from the old press, and the row jumped.
  - The rows' m3: at a page's end the plain wheel goes to the row only once the page has stopped and the wheel has
    rested 300 ms (`RowPaging.WheelStaysWithPage`, a timestamp): a fast spin or a touchpad's coasting slid the row while
    the page still moved.
  - The rows' m4: `CastCard`'s template is parsed once.
  - The rows' m5: an item page opened from Home keeps Home lit while its library is asked, then lights the library's tab
    or nothing, in one change (it went Home, nothing, then Shows); a failed lookup lights nothing, never Home.
  - The rows' m1 (drag versus click) stays a hand check (above).
- **A crash at the close from an item page (and Home's heroes), found at the integration:** closing from a film's page in
  Classic or Cinematic ended in `0xc0000005` with 4.5 to 5 s to exit (`then-173-close.ps1`, 2 of 2 runs each on the
  merged build). The page's hero (`ItemHero`) or stage (`CinematicItemStage`) cleared the window's backdrop in its
  `Unloaded`, which runs in the window's teardown; `MainWindow.UpdateBackdrop` then read `Window.SystemBackdrop` from the
  gone window (the .NET stack in the Application log). Home's heroes (`HomeHero`, `CinematicHero`) clear it the same way:
  1.7.3's fix round guarded their timers, not their `Unloaded`. The Application log holds 129 such crashes in two days,
  from the streams' builds and from 1.7.3's own package in the bug hunt's Classic runs (which reported every check
  passed: `drive.ps1`'s end-of-run close in its `finally` doesn't check the exit code). Fixed: `AmbientBackdrop.Set` and
  `MainWindow.UpdateBackdrop` do nothing once `App.IsClosing`; `Ui173Tests.TheClose_NothingChangesTheBackdrop_InTheWindowsTeardown`
  fails with either guard removed. Off-screen (`then-173-close.ps1`), without the guards: a film's page in Classic
  `0xC0000005` 2 of 2, in Cinematic 2 of 2, Classic's Home reached from a season page (the bug hunt's order)
  `0xC0000005` (HomeHero's stack); Home as the first page closed cleanly in Classic and Cinematic (2 of 2 each: the
  timing decides). With them: each of those exits 0 in 0.2 to 0.3 s.
- **Drive-in's library crash under fast scrolling: not reproduced.** The one crash was the rows stream's run
  `g1-pre-DriveIn` on 1.7.3's `5a064051` (2026-11-23 00:16): `0xc000027b` in `Microsoft.UI.Xaml.dll`, a stowed
  `E_UNEXPECTED`, no managed frame and no line in the app's log, mid-session, as `then-174-rows.ps1` began the Movies
  library's "Jump to a letter" row and stepped the page's scroll through UI Automation. No other run of any stream
  crashed there. `then-174-scrollstress.ps1` (new: 30 parts of wheel bursts, UI Automation jumps 20 ms apart, page keys,
  tilt bursts and overlapping drags on the A to Z strip and a 24-season show's rows, the season tubes switched in a
  glide, at 2560 x 1392) ran clean on the merged build and on that same `5a064051` exe: alive throughout, no first-chance
  line, no `[ui]` failure, a close in 0.35 to 0.45 s with exit code 0. The rows gate's Drive-in run repeats the crashed
  run's steps (below). The backdrop guard above doesn't explain it: that crash is an access violation in `coreclr.dll` at
  a close, this one a stowed exception in XAML with the window still in use. If it comes again, the first-chance trail
  logs only exceptions with a FluentFin frame outside the close, so the next one may say no more.
- **Off-screen, through `run-offscreen.ps1`'s lock, on the final build** (Debug, libmpv beside it):
  - `rows-gate.ps1`, four themes, at "max", 1920 x 1080 and 1280 x 720: 824 of 831. Classic 156 of 156 and Drive-in 207
    of 207, whose "max" was 2576 x 1408; Cinematic 266 of 269 and Editorial 195 of 199, whose "max" was 1936 x 1048 (the
    2560 x 1440 monitor had dropped off the bus by 09:02, so those two weren't run at 2560). Drive-in's run went through
    the Movies library's "Jump to a letter" row at each size with no crash. Cinematic's three were Home at 1280 x 720
    ("Up next" keys and D-pad, "New in Movies" D-pad: the focus short of the last of 36 within the gate's 4 s, as in the
    rows stream's first gate run); the page alone again, 19 of 19. Editorial's four are one fault, open (Left).
  - `then-174-hud.ps1`: 600 of 600 (as on the merged build before the backdrop guard).
  - `before-174-servermenu.ps1`: 33 of 33 (as before the backdrop guard). Its first run on the final build, beside two
    rows-gate runs, had 15 of 25: once the first menu had closed with Escape, UI Automation found no menu after any later
    press (the shot shows the list, the keyboard on the "…"). A flake to watch in 1.7.5's gate.
  - `then-174-qc-remember.ps1` (fake server): 23 of 23.
  - The close checks, each exit code 0: Drive-in's Home (`then-173-close-home.ps1`) 282 ms; Home in Classic, Cinematic and
    Editorial; Classic's Home reached from a season page; a film's page in Classic, Cinematic and Drive-in; the player page
    with Nixie's controls and with mpv's, and with no mpv (`then-173-close-nompv.ps1`); 0.19 to 0.32 s each.
  - `then-160-collections.ps1` in Drive-in: 34 of 34.
  - `then-174-scrollstress.ps1` (above): 14 of 14 on the merged build and on 1.7.3's base.
- **Suites:** Core 5,619 passed, 2 skipped. UI 1,695 passed, 10 skipped; of four full runs, one had
  `DashboardPowerTests.ANo_CancelOrEscape_SendsNothing("shutdown")` fail and two had three failures
  (`QuickConnectTests.AnApprovedCode_SignsInWithProgress_AndAFailedSignIn_IsSaidOnThePage`,
  `MpvBackendHostPrewarmTests.APlayAfterThePrewarm_StartsAndConnectsNothing` and one more), with harness runs or another
  stream's builds beside them; each passes alone (three times), and the fourth run passed whole.
- **Left:**
  - `drive.ps1`'s end-of-run close (its `finally`, for a run whose steps have no `close`) doesn't check the exit code, so
    a crash at that close passes the run (the bug hunt's Classic runs above). For 1.7.5's gate: the same check as
    `Step-Close`.
  - Drive-in's library crash (above): not reproduced, nothing to fix yet.
  - The four hand checks (Hand checks, 1.7.4).
  - The hud's picture-in-picture note (m4) is in the code; 1.9 should move the player once in the harness and check the
    bars still settle.
  - 1.7.3's `CompositionTarget.Rendering` handlers outside the player page are still unguarded at the close (1.7.3's
    Left); none was seen to fire there.

- **Signing in and out** (`wip/174-sessions`, `8dc66022`, `e5444ef4`, `ed13f521`; the basics sweep of 1.7.3, its four
  Majors and three Minors, then its review's Major and three Minors): Sign out forgets the saved password or token;
  the start signs in as the last remembered user only; a failed start says why within 10 s; a refused password (a 401)
  is forgotten and never sent again by itself, while a 403 keeps it; picking a remembered name ticks Remember me, and an
  unticked box never deletes a saved sign-in; removing the server in use signs out first; the username is filled in.
  `then-174-sessions.ps1` 97/97. Left as they are:
  - Going back to 1.7.3 uses its old rule for the automatic sign-in (one server, one saved user).
  - A 401 from a proxy in front of Jellyfin also forgets the saved password (Jellyfin's own 401 can't be told apart).
- **Fixed at the integration, after the pause:** Editorial's library genre strip took End to the last tab without bringing the
  strip to its end, and to a tab that can't take the keyboard (`EditorialTabButton.cs`: `KeyTarget`, `EdgeOffset`). 10 tests in
  `EditorialTabKeysTests`; the revert check fails 3 of them.
- **Open, for 1.7.5:**
  - 1.7.3 crashed once on Drive-in's library while a script scrolled the page fast: 0xc000027b in XAML, mid-session, not
    at a close. `then-174-scrollstress.ps1` didn't reproduce it on the merged build, nor on the exact 1.7.3 exe that
    crashed. The backdrop guard doesn't explain it. Kept as a stress check in the gate.
  - Cinematic and Editorial weren't run at 2560 × 1392 at the integration (the large display went away mid-run).
## Nixie 1.7.3: Made by Nixie, fewer and better
- **Merged** (2026-11-22, `wip/rel-1.7.3` from main's `fb5e2daf`): streams I (index), B (copy and rename), M1 (builders)
  and M2 (surfaces), with no textual conflicts; stream C (UI) merged after them (`eda146e5`): the close crash from the player page (since 1.6.1, `0xc000027b` after a NullReferenceException in `TitleBarControl.ApplyCaptionHeight`; Windows Error Reporting made the close 3 to 20 s), the Collections arrival focus, the reading line's space, Drive-in's Up next, the library art's crop. At the integration M2's stand-in for M1's API
  went, there is one list of the seven kinds no longer published (`SmartCollectionCatalog.OnDemandOnly`; M2's
  `SmartCollectionKinds.Retired` went), and the tests that crossed streams were brought up to date (below).
- **"Acclaimed, not seen yet" on a server with few critics' ratings and tags** (M1's review: a title needs a critics'
  rating, five or more tags, or an outside list to be acclaimed). Since the fix round, an index with none of these
  anywhere ranks by the rating alone; one title with them makes the rule apply, so Acclaimed can be short there. The
  census line says which way it was made, with the counts; the owner's server is the first real check.
- **Fixed before the release build, from the 1.7.3 bug hunt** (`docs\reports\Bug hunt 2026-11-23 (1.7.3).md`; two Majors in
  new code, and the owner asked for every Minor and nit too), each with a test that fails with its fix reverted:
  - BH-173-M1: after the update "Acclaimed, not seen yet" went from Home and Collections, possibly for an hour. 1.7.2's
    index keeps no critics' ratings or tag counts, so nothing was backed; and its read again waited out 1.7.2's hourly
    limit. An index saved before 1.7.3 (`IndexSnapshot.BackingKnown`), or one with nothing that can back a rating
    (`RatingBacking`, BH-173-m1), ranks Acclaimed by the rating alone, with the copies and outside lists as confidence;
    the old format wins over a note of a read an older version began (`Reads.Revision`), so the first start after the
    update reads again at once.
  - BH-173-M2: saved filters on "Highly rated" or "Short films" kept at most 20 titles and changed meaning ("Comedy +
    Short films": 100 titles, then 0), and the empty page said the titles had left the server. A saved filter's preset
    has every title of its rule (`BuildContext.Whole`, `SavedFilterPresets`); one saved before 1.7.3 (`SavedFilter.Revision`
    0) keeps 1.7.2's two rules; an empty saved filter says "No titles in <library> match this filter now".
  - BH-173-m1: on a server with no tags or critics' ratings Acclaimed never came (above), the census line now says the
    mode and the backing counts, and a Collections page with no Made by Nixie collection says so in its line, with what
    Nixie looks for (or that every kind is turned off).
  - BH-173-m2, q4: `CollectionsKindsOff` is no longer rewritten at start. Decades, genre mixes and countries turned off
    stay off in the library strip, with their switches back (Settings > Collections > Made by Nixie filters in
    libraries); directors, actors, studios and networks turned off stay off after a return to 1.7.2. The pins and saved
    filters 1.7.3 removed don't come back there (a CHANGELOG line says so).
  - BH-173-m3: two films in five of the fake server have no critics' rating (by id, so the fixture's names stay);
    `FAKESERVER_PLAIN=1` gives none, the throwaway's shape.
  - BH-173-m4: `HarnessPresetSource` lists 1.7.3's kinds of chip, and `then-160-colpage.ps1` ends on its last one.
  - BH-173-q1: Acclaimed's switch says "Titles with more behind their rating come first", not that few raters count less.
  - BH-173-q2: a 403 says the server doesn't let the account open it (its owner can change that), a 404 or 410 is the
    server's (an address it doesn't have: never "removed", the re-review), a 400 is Nixie's own; none says "Check this
    PC's connection".
  - BH-173-q3: an index entry's lists read `null` from a damaged file are empty (`InLibrary` and the load's `Once` threw).
- **The close crash, its second trigger** (the coordinator, from verify-package's NoMpv run of the first build: APPCRASH
  `0xc000027b` in `CoreMessagingXP.dll`, a stowed `E_UNEXPECTED` from `combase.dll`, 5.7 s to exit; stream C's review saw
  it on any close from the player page on a busy PC, 4 of 4): what ran in the window's teardown read XAML there, which
  answers `E_UNEXPECTED`, and the exception out of a dispatcher callback ended the app. Found with the first-chance trail
  kept alive through the close (it asked `Application.Current` for its logger, which the teardown no longer answers): the
  Drive-in player's dressing retry (`DriveInPlayer.DressBar`, a 250 ms timer for 10 s while mpv's own controls, or no
  mpv, leave its controls null), then the title bar's queued relayout once the player page gave the chrome back
  (`TitleBarControl.Relayout`). Fixed: `UiDispatch.Tick` (a tick that does nothing once `App.IsClosing` and never throws),
  the player page's `OnUnloaded` and property handlers, the video host's resync, the controls' heartbeat, the title bar's
  layout methods, `TrailerTheater.CaptionBack`, and every other timer tick of the app (a no-op once closing; the
  re-review found Drive-in Home's hero, `OutdoorScreen`, missed, and `Ui173Tests` now scans all 28 `Tick` handlers). Checked off-screen: no mpv 0.2 s exit 0 (3.2 to 4.1 s, `0xC000027B` before), and three closes at once
  (no mpv, mpv's controls playing, Nixie's controls playing) 0.2 to 0.5 s, exit 0. `drive.ps1`'s Step-Close and the
  self-test now check exit code 0, so verify-package's runs fail on a crash that ends within the wait.
- **The fix round's re-review** (one Major, five Minors; each fixed with a test that fails with its fix reverted):
  - BH-173-M2's other half: a library's Nixie filters (the strip) kept the 20-title cap while a saved filter didn't
    ("Under 90 minutes" + Comedy: 0 titles in the library, 80 once saved). The strip builds with `whole: true`.
  - Drive-in Home's hero timer had no closing check (above); `then-173-close-home.ps1` closes from Drive-in's Home just
    before the hero's next advance.
  - The note of the last read was stamped with 1.7.3's revision when a read began, so an upgrade read that failed or was
    closed part way held 1.7.2's index for the hour, across restarts: it is stamped when the read is in.
  - 1.7.2 rewrites the saved filters' file with the fields it knows, so a 1.7.3 filter's `Revision` went at a 1.7.2 save:
    a new filter's id says its revision too ("saved:r3-…"), which 1.7.2 keeps.
  - A 404 said "This isn't on the server any more" for any address the server lacks: the server's words now.
  - Privacy: the host's default Event Log provider sent Warning and Error lines to the Windows Application log, past the
    token masking (none was found there): the default providers are cleared (`NixieLogging`).
- **Left (seen in the fix round, not taken):**
  - `CompositionTarget.Rendering` handlers outside the player page (Home's heroes) aren't guarded at the close; none was
    seen to fire there.
  - The Collections page's arrival focus missed once under load (Drive-in, `then-160-collections`, 1 of 2 runs with three
    runs at once; the rerun passed): opened from the Libraries page's Collections tile, the first try logged "could not
    take the keyboard" and no retry was logged after it, so the keyboard stayed on Back. Stream C's retry
    (`CollectionsPage.TakeArrivalFocus`) gives up without a line when `NextArrivalTry` says None or the user is taken to
    have acted; say which in the log first.
- **Fixed in 1.7.3** (the owner on 1.7.2's Made by Nixie: "too many, too generic"; the four P0s of the local report
  `docs\reports\Useful Made by Nixie collections.md`):
  - P0-1: one census line per whole index, each kind's candidates, then past its floor, then past its cap (counts only).
  - P0-2: a title in two libraries counts in both (`IndexEntry.LibraryIds`, `InLibrary`: a library's presets and a saved
    filter's preset items). Copies count once (`CanonicalTitles`: TMDb, IMDb, TheTVDB, then name and year for titles
    with no ids), so two files of one film no longer make a franchise.
  - P0-3: Nixie publishes franchises, keywords, awards and the picks only. Decades, directors, actors, studios, networks,
    genre mixes and countries are made on demand (`Find`, `BuildKinds`). The presets strip keeps decades, genre mixes and
    countries; pins and saved filters of the other four are removed once at start (the owner's answer 2); Home's saved
    rows of the seven are never painted; their Settings switches went (the strip's three came back in the fix round, and
    `CollectionsKindsOff` keeps every name).
  - P0-4: "Acclaimed, not seen yet" (a score shrunk toward the mean by how much backs each rating; the best 20
    unwatched) and "Under 90 minutes" (unwatched films of 60 to 90 minutes, best first, 20). The ids stay, so settings,
    pins and Home's saved page carry over.
  - 1.7.2's review Minors: a trending failure no longer takes Made by Nixie with it (the page and Home), and the page's
    load failure is logged with its own cause.
- **Fixed in 1.7.3, from 1.7.1's queue** (that section): m3 (no people pass at all, the owner's answer 1, so a read asks
  the server for about half as much), q1 (the reading line's "about" total from the first page), M1's other half
  (`PlaysDue`: played episodes that didn't come are asked again, at most hourly), and a title in two libraries (P0-2).
  The saved index has `"Revision": 3`: an older one shows at once and is read again once, behind it.
- **The rule 11 sweep** (stream B and the integration): "the server", never "your server", in the app, the README,
  FEATURES.md, PRIVACY.md, the package README, the installer and the issue forms. Nothing says "Check that the server is
  running" or sends the user to the server's dashboard (the sign-in page's and Settings' Quick Connect messages, the bug
  form's server version); `ServerWordsTests` scans all of them. `LoadState.RunAsync` words a failure by whose it is:
  this PC's connection (HTTP errors, timeouts), the server (5xx, naming its owner) or Nixie.
- **The rename's constants:** `mbustos27/nixie` in the update check, Settings > About, the installer's links and the
  User-Agent. 1.7.2 and older update through GitHub's redirect (the live release check passed against it).
- **Fixed before the build, from the streams' reviews** (no Blocker; one Major), each with a test that fails with its fix
  reverted:
  - M1's Major: low-confidence titles led "Acclaimed, not seen yet". Artwork counted a whole point of confidence and
    nearly every rated title has a poster, so with no critics' ratings an obscure 9.8 with two tags outranked an 8.6 with
    24 (the reviewer's probe: all 20 places obscure). Artwork no longer counts, and Acclaimed takes only a title a
    critics' rating, five or more tags or an outside list backs.
  - M1's Minors: placeholder ids (TMDb or TheTVDB 0, an IMDb id that isn't "tt" and digits) merged different films; a
    show in two libraries, watched in one and half-watched in the other, was played with no episodes left (a regression
    from 1.7.2): a show is played only when every copy is, with the most episodes left of its copies.
  - M2's review: a test for a saved filter's preset in a title's second library (`CollectionSources`' `InLibrary`).
  - B's review: the bug form (where Report a problem leads) said "your server's address" and "Jellyfin's Dashboard shows
    it"; `ServerWordsTests` scans the issue forms and PRIVACY.md now.
- **Tests brought up to date at the integration** (each an expectation 1.7.3 made out of date; none hides a failure):
  - `IndexOnABigServerTests.AfterAFirstRead_EveryTileHoldsTheWholeIndexsCollection_InTheRowsThatStayed`: Picks' first
    tile is now Acclaimed, 20 titles early and after, so the tile that grows is the Keywords row's "Heists".
  - `AFirstReadThatStopped_SaysSo_UnderTheRowsItMade`: waits for the rows (a race since 1.7.1; queued above).
  - `SmartCollectionsTests.PresetLabels_AreShort`: the HighlyRated label is "Acclaimed" (and ShortFilms' is checked).
  - `ServerWordsTests`: M2's `CollectionSettings.cs` is no longer skipped.
  - With M1's backing rule: fixtures whose rated titles had no backing get ten tags or a critics' rating (their
    expectation, a Picks row or an Acclaimed collection, is unchanged), and the census test's HighlyRated counts are
    5/0/0 (five rated, none backed).
- **Left for 1.7.4:** the fix queue above (BH-171-m5, the reviews' Minors, the 5xx wording on most pages).
- **Stream C** (the Collections page's arrival focus, m4, Drive-in's Up next count and logo art, the slow exit) merges
  after this integration; its lines go here then.

## Nixie 1.7.2: the Collections page hotfix
- **Fixed** (`wip/172-fix`): on the owner's server 1.7.1's Collections page showed "Couldn't load your collections" at
  once, and Try again kept failing. The saved index, written by 1.7.0 (whose read kept repeats), listed one title twice;
  1.7.1 shows the saved index at once, `GenreMixBuilder` threw on the repeated id (`ToDictionary`), and the page's load
  awaited that build beside the server's sets, so the whole page failed. Home lost its Made by Nixie rows the same way.
  Now the saved index keeps each title once as it is read (logged with a count only), no builder throws on a repeated
  id (the genre mixes; a library's presets on a repeated library), a builder that throws leaves out only its own kind
  (logged once per kind: the kind and the exception's type), and a Made by Nixie that can't be made never fails the
  page: the server's collections and playlists show without it, as 1.7.0 showed them.
- **Copy:** the error card says "{App} couldn't get it from {server} just now. Check this PC's connection, then select
  Try again." (it said "Check that the server is running": the user may not be the server's admin), and the page's first
  section is "The server's collections". The app's other "your server" strings, Settings' "Your change didn't reach …
  Check that the server is running" and the sign-in page's "Can't reach …" are left for the 1.7.3 sweep, as is the
  README's "Your server's collections and playlists". Fixed in 1.7.3 (the sweep).
- **Verified:** `RepeatedTitleTests` (a format 2 and a format 1 saved index with a title twice: the page with the server's
  sets, playlists and Made by Nixie, Home's rows, the title once), each failing with its fix reverted (all three reverted:
  the page's error card, as on the owner's server); the Collections harness off-screen in Classic, 33 checks.
- **The saved file keeps its repeat until the next read writes it** (a day, R, or a change the check confirms); every
  read since 1.7.1 keeps each title once.
- **Other builders still count a title listed twice** where they don't throw (decades, countries, highly rated, short
  films, franchises' "two or more"), on an index built by hand; the app's own indexes no longer have repeats. Fixed in
  1.7.3: every builder counts a title once (`CanonicalTitles`).

## Nixie 1.7.1: the library index on a big server
- **Fixed** (stream I, `wip/171-index`): "Nixie is reading your libraries" took minutes. On the owner's server (this
  PC's 1.6.1 log: 34,001 titles in 23 libraries) the index took 1,198 s, one page after another (pages sized for 2 s
  each, so ~275 titles a request there), and it was read again at every start and after any library change; 1.7.0's
  new index format threw the 1.6 index away. Now the saved index (1.6's too) shows at once and is read again behind it
  only when stale; pages of 1,000 come two at a time; a first read shows rows as its pages come.
- **Not measured on a big remote server.** The numbers are the throwaway 25,736-film instance on this PC (loopback,
  synthetic films with no people, tags or studios): titles 3.0 s and people 5.2 s for a first read. A real server with
  full metadata answers each page much more slowly (the owner's took ~3 s for ~275 titles); there the first read is
  still minutes, but it shows its first rows after the first page, says how far it has got, and happens once.
- **The daily refresh is still the whole library**, titles and people, in the background (two pages at a time). A
  change between two refreshes is read only when the server's check (how many films and shows, and the newest one
  added) differs: an edited tag, a new poster or a title watched on another device waits for the daily refresh or R.
  A change the check confirms reads the titles only (review M2): a film added then has no actors or directors until the
  daily refresh or R. (1.7.3: no read asks for people any more, so the daily refresh is titles and plays.)
- **A people pass closed midway starts again from its first page** (review M2 saved the titles before it, not its own
  pages): on the owner's server (682 s of people in 1.6.1's log) a Nixie never left open that long never finishes it.
  It is tried at most once an hour, counted across restarts; the people the index had are kept meanwhile. (Gone in
  1.7.3: there is no people pass.)
- **A page Nixie gave up on may still run on the server** (review M3): after 45 s the request is cancelled on this PC,
  but Jellyfin may finish it anyway. A page that ran out of time halves the pages after it (never below 250, kept on this
  PC for the next read), and three quick full pages in a row double them again, up to 1,000.
- **The Collections page's first row waits for the server's box sets** (`GetBoxSets`, which asks each box set's
  ChildCount): ~700 ms for 492 box sets on the throwaway instance, likely seconds on a big server. The saved index's
  collections are made meanwhile; keeping the box sets with the saved index would take the wait away.
- **Pages at fixed offsets:** a film added or removed on the server during a read can move one title across two pages:
  a repeat is dropped (by id); a title skipped that way comes at the next read.
- **The people pass still asks each title's whole cast** (Jellyfin's `People` field has no limit); Nixie keeps the
  directors and the first five actors. It now runs after the titles are in and saved, with no images or user data.
  (Gone in 1.7.3: there is no people pass.)
- **A first read that stops part way starts again from its first page** at the next ask, at once (BH-171-m1): the
  page now says "Nixie couldn't finish reading your libraries. It will try again next time." under the rows it made,
  but the pages read so far are not kept and there is no back-off between tries.
- **The server's check counts every film and show of the user**, in libraries the index skips too (BH-171-m5): Jellyfin's
  `/Items` takes one `ParentId`, so asking per indexed library would be one request per library (23 on the owner's
  server) instead of one. A change in a skipped library reads the titles of the indexed ones.
- **Fixed in 1.7.3** (the 1.7.1 bug hunt, `BH-171-*`; 1.7.2 was a hotfix alone), but m5, and stream C's three, which
  merge after the integration:
  - m3: the people pass runs with the Actors and Directors kinds off, and nothing turns the index off. **Fixed in 1.7.3:**
    there is no people pass (the owner's answer 1).
  - m4: when the reading line goes, every row moves up 40 px under the keyboard focus and the pointer (four themes).
    **Stream C of 1.7.3** (not merged yet).
  - m5: a library that changes every day (most big servers) still means a titles read about once a start; read only
    what was added since the saved newest (`MinDateCreated`) instead. **Not fixed: queued for 1.7.4.**
  - q1: the reading line has no total until every library's first page is in (84 s at 3-10 s a request, 23 libraries).
    **Fixed in 1.7.3:** "200 of about 2,600 films" from the first page (its "about" can be off: queued for 1.7.4).
  - M1's other half: a first read whose played-episodes request fails keeps no plays until the next read. **Fixed in
    1.7.3:** they are asked again, at most hourly (`PlaysDue`).
  - The Collections page's arrival focus can stay on Back (1 of 7 Drive-in runs under load, from the server's
    collections tile; eed7bc12's code): `TakeArrivalFocus` tried 1 ms after the rows, before Loaded, and returned
    through its `!IsLoaded` branch with neither the Loaded retry nor the timer running after it. The log says "the
    section's first tile could not take the keyboard on arrival (it was on Button PART_BackButton)" with no retry.
    **Stream C of 1.7.3** (not merged yet).
  - A title the server lists in two libraries counts under the first one only (1.7.1's read keeps each id once; 1.7.0
    kept one entry per library). On the server the owner uses, 3,167 of 34,006 titles sit in more than one library, so
    a library's own presets can miss titles it shares with another. An entry with all its libraries fixes it; whole-index
    builders then count each title once. **Fixed in 1.7.3** (P0-2).
  - Drive-in's Libraries page: a library tile whose server artwork is a logo on a dark card shows only the card's top
    strip (the crop is anchored to the top). Seen on the owner's 1.7.1 test copy; 1.7.1 didn't change that page.
    **Stream C of 1.7.3** (not merged yet).
- **Fixed before the build (1.7.1 blocker, review and bug hunt, 2026-11-22):** the Collections page's first read was over
  before its Made by Nixie rows were in (a race a cold start lost; the rows came a moment later); rows that stayed kept
  their first page's collections through the whole read (M1); a read again was saved only after its people, so closing
  Nixie mid-read read every title again at the next start, and the once-an-hour limit was forgotten at each start (M2);
  people pages stayed at 1,000 after timing out (M3; with the app's client the timeout was never even seen); a library
  change's read dated the index anew, so the day's read of the people never came; R during a read read everything again
  after it; new outside lists brought back a stopped first read's reading line. From the bug hunt: a refresh whose
  played episodes failed saved no plays (BH-171-M1); a read whose check failed was read again at every start, and the
  check had no time limit (m5); a switch of user during the saved index's disk read gave it to the new user (m6); a late
  ask after a sign-out read with the ended sign-in (m7); a refused page was tried three times (q3); the first Made by
  Nixie rows' time is logged (q2).

## Nixie 1.7.0: Discover
- **Merged** (2026-11-22, `wip/rel-1.7.0` from 1.6.1's build commit `9a50a01`): keyless (`0d0c8eb`), upnav (`7a83843`),
  trending (`4bbf744`), then `main` twice (1.6.1 as released, its Sandbox line and the roadmap). main's 1.6.1 is a
  squash of `9a50a01`, so git's merge base was the older `7093f7c` and every file 1.6.1 touched conflicted with itself:
  merged as this branch's tree plus what main has beyond `9a50a01` (docs only), checked by comparing the two diffs.
  Conflicts in the stream merges: CHANGELOG; `CollectionsViewModel.MadeByNixie` (trending's body with 1.6.1's local
  date, BH-160-m1); `OutsidePrivacyTests` (keyless rewrote it to run the app's whole path with two libraries and an empty
  one after trending had added its sources to the older version: trending's sources, fake and hosts carried into the
  rewrite, the page's trending collections through `TrendingServices.Collections`, each family of requests compared in
  its own order since the trending sources refresh beside the lists).
- **Trakt's labels** (the coordinator, from Trakt's API Use Policy of 2026-10-20: "Label discovery lists accurately so
  users understand what they represent"): Trakt's trending is what is watched right now and only TMDb's is the week's,
  so the Collections row is "Trending" (not "Trending this week"), Home's row "Trending in your library", and a trending
  collection's why line says each source's window for the sources that are on ("Trakt: watched right now · TMDb: this
  week"). "Box office this week" stays: Trakt's box office is the weekend's.
- **The bug hunt's fixes, before the build:** BH-170-M1 (Wikidata or TMDb's export files turned off mid-round kept
  asking: 11 of 12 queries, 1 of 2 files; now the switch is read before each request and when the answer comes back,
  and again before the round's lists are published), q4 (a trending match under way at sign-out isn't kept after it)
  and q1 (then-170-keyless turns nothing on unless the app's log says every source goes to the fake, with a source test
  over every then-*.ps1). Queued above: q2, q3, q5.
- **Known gaps (not verified, by us or anyone):** TMDb trending has never been asked live (no token on the build PC
  while it was made; its fake follows TMDb's documented answers); QLever has never been queried live (the live check
  asked query.wikidata.org, and query-next.wikidata.org refused it, as expected until it opens); the crumbs' lookup
  path (an episode that arrives without its series or season ids), Specials (season 0), long names and the gamepad order
  are unit-tested only: the fake server always sends the ids and has no season 0.
- **The owner's steps:** Trakt's Production Client ID (Trakt staff: request Production access before launch, with
  PRIVACY.md's URL on main), set on the build PC on 2026-11-22, and Nixie's own TMDb token (the owner's call the same
  day: built into the release like Trakt's ID, the user's own token still wins), `NIXIE_TMDB_TOKEN`. The release build
  refuses to run without either (`-RequireProductionTraktId`, `-RequireAppTmdbToken`) and says only which it took
  ("Trakt: Production ID", "TMDb: app token"), never a value.
- **Hand checks for 1.7 (not run, for the owner):** the four sources on your own server's libraries (Awards, franchise
  names, Trending in your library); TMDb trending with Nixie's key and with your own token; the crumbs on a real show
  with Specials and a long name; a gamepad on the crumbs.
- **The release's final pass, trimmed** (2026-11-22; "verify once": 1.6.1's full pass ran on `9a50a01` hours before, and
  1.7 changes no file under `backend\`, nor the installer, the updater or `verify-package`): off-screen, Debug x64
  builds of the branch, the fake server's strict auth on in every run, the bug hunt beside it on `a244319`. The shared
  pages and the keys matrix ran on `b79cef1` (the merges, Trakt's labels and the version); 1.7's own lists scripts on
  `ac65f13` (the hunt's fixes in) and again on `73678958` (Nixie's own TMDb token, the weekly export files, the reworded
  cards and TMDB's logo merged). The keys matrix 568/568 in Classic and Drive-in, 612/612 in Cinematic and 574/574 in
  Editorial (2,322 rows; Classic's M after a theme switch and two of Cinematic's "the bars are drawn" rows failed once
  under the full load, in the player 1.7 doesn't touch, and passed with the two themes rerun alone); the contrast floor
  in four themes, Dark and Light, 4,408 labels and none under its floor; then-170-keyless 28/28 and then-170-trending
  30/30 in each theme (28/28 before the TMDb merge), then-170-upnav 34/34 in each theme and in Editorial Light;
  then-160-collections 33/33, then-topbar160 119/119, then-search 36/36 and then-140-arrival (20/20, Editorial 19/19) in
  each theme, then-140-checks 71/71 but Cinematic's known 1.5.0 skeleton (21 px at 1920, 70/71). On the QA servers
  (10.11.11 and 12.4.0): then-search-live 14/14 on each and the smoke 20/20. FluentFin.Core.Tests 5,476 and
  FluentFin.Tests 1,630 after the TMDb merge, all passed (the live check skipped unless asked; MpvBackendHost's crash
  test, a timing test under load, passed alone 22/22), one of them after a test fix the merge needed (below); the bridge
  smoke 75/75; the fake server's tests 105, the QA tools' 23 and the release tools' 27 (7 more need `pefile`, which only
  the build's venv has).
- **Found and fixed in the pass:** the merge of the weekly export files (`2cd31272`) with keyless's cut-file test
  (`3ef30a5`, which the trending branch never had): the test made the list stale one day on, still fresh now; it moves a
  week on.
- **Skipped, by the trimmed brief:** the full backend suite, the end-to-end harness and the QA servers' playback runs
  (the playlist and transcode run, the quality run, the skip live check): nothing they cover changed since 1.6.1's pass.
- **The owner's test zip** (2026-11-22, from `390ac99e`, before the TMDb merge): `build-release -SkipTests`, the
  Production Trakt ID, no TMDb app token yet; not verified by `verify-package` (the release build is).

## Nixie 1.6.1: the fix release
- **Merged** (2026-11-21, `wip/rel-1.6.1`): skip, older, nav (with its review follow-ups). `verify-package.ps1` keeps
  both streams' checks, each with its own pass lines: skip's (the bundled backend's `--nixie-skip-check` snaps a rule to
  the cut with only the package's libmpv, no mpv.exe on PATH) and older's InstallSwitch run (the packaged Nixie.exe
  refuses `--install-update` without the upgrade test's marker and lets it through with it; nothing is installed). The
  fake server's `library.py` and its tests keep both older's and nav's changes.
- **Known issue (the owner's finding, 2026-11-21; ships in 1.6.1, not fixed):** an episode opened from Continue
  watching, search, Up next or a collection shows only the library above its title (for example "Shows ›"), with no
  link to its series or season, in every theme. Use Back, or search for the show. Fixed in 1.7.0 (the way up from an
  episode: Shows › series › Season n over the title, in every theme).
- **Left for 1.7.1:** the place and watched state of a playback whose sign-in ended (BH-151-m8, the rest: 1.6.1 says
  so in the player and offers Sign in again, but sending the last position after it is a new server call), and the
  items above from the 1.6.1 streams, its reviews and its bug hunt.
- **The release's final pass** (2026-11-21, off-screen, a Debug x64 build of the branch at `dcf706b`, the fake server's
  strict auth on in every run; the bug hunt beside it on the same commit): the keys matrix 568/568 in Classic and
  Drive-in, 612/612 in Cinematic and 574/574 in Editorial (2,322 rows, "/" leaving the search box empty among them); the
  contrast floor in four themes, Dark and Light, 4,408 labels and none under its floor; 63 theme runs (1.6.0's 58 with
  the 1.6 streams' scripts, then-signin in four themes, and then-160-collections with the colliding tidy names and
  Settings > Collections) and a full update flow in Drive-in: all green but Cinematic's 1.5.0 skeleton (21 px at 1920),
  once the reruns below were in. The full update flow passes in Classic now (40/40), as do the release notes' first
  focus on Close and Editorial's Made by Nixie arrival in every theme. Rerun alone after a load failure: arrival in
  Drive-in (a search suggestion not listed in time, then three R presses 2.5 s apart where one load outlasted the
  gap: 20/20 on the third run), Restart to update in Drive-in (Check now after the notes, above: 31/31 on the rerun) and
  then-160-collections in Drive-in (the Collections tile's focus on Back, queued above: 33/33 on the rerun). On the QA
  servers (10.11.11 and 12.4.0): then-search-live 14/14 on each (its first live run with "With <name>"'s episodes),
  the playlist and transcode run 44/44 (alone), the quality run 16/16, the skip live check 14/14 (snapping with
  libmpv), the smoke 10/10, live-save-playlist and live-server-index all passed. FluentFin.Core.Tests 5,141 and
  FluentFin.Tests 1,621, all passed (the process and pipe timing tests that failed under load passed alone); the
  end-to-end harness 26/26, the transitions check 4/4
  and the bridge smoke 75/75; the backend suite (7,042 tests in 304 modules) with only the 8 environment failures once
  the 6 modules its 300 s limit cut under load were run alone (`test_shell_playback` 165 in 949 s) and the one real
  failure was fixed (below); the fake server's tests 75, the QA tools' 23 and the release tools' 21 (7 more need
  `pefile`, which only the build's venv has); `verify-package` on a dry run's package 134/134, the skip snap check
  and the `--install-update` refusal among them.
- **Found and fixed in the pass:** `backend\tests\test_skip_rules.py:778` (a review follow-up) wrote its empty rules
  file in text mode, which the repository's own `test_no_platform_text_reads` refuses: "wb" now. And the harness:
  then-160-player counted the Playback stats' `get_stats` lines in the backend log, which 1.6.1 logs at DEBUG, so it
  read 0 in every theme and its "never asked while closed" checks passed on nothing; a new -Before script,
  `before-backend-debug.ps1`, has the run's backend log at DEBUG, and the script checks that it does (46/46 in four
  themes: 3 questions in 3 s open, none closed).

## Nixie 1.6.0: collections
- **Merged** (2026-11-21, `wip/rel-1.6.0`): colpage, topbar, skip, player, collections, then main with 1.5.1.
- **Esc in the player** closes the innermost thing first: an open menu or flyout (the skip mark sheet is one), the
  Playback stats, Cinematic's panel, then the "Skip this every episode?" question as Not now, then the page's own Esc
  (leaving full screen). Not "hide the controls" before that: in a window Esc shows them, and F shows the bars, so it
  would never leave full screen. Cinematic's panel holds the bars as a menu does but is no flyout
  (`MpvControlsViewModel.FlyoutOpened`): the keys matrix's new Esc rows caught Esc dead under it at the merge.
- **Collections** opens the collections stream's page from the top bar (`GlobalCommands.OpenCollections`); topbar's
  interim route (the server's box-set view, else the Libraries page lit as Collections) and its in-place re-light are
  retired. Collections chosen on a "See all" or the server's box-set view opens the page. The top bar's tabs and the
  Libraries page's tiles use the tidy library names.
- **Intros that move:** 1.5.1's rule (per season, the first hand skip of each episode, the same part 10 s or more apart)
  in the skip stream's learner (`SkipStore.note_hand_skip`), replacing that stream's first form of the rule; 1.5.1's
  marks in `learned-intros.json` ("seasons") migrate with the ranges into `skip-rules.json`.
- **The release's final pass** (2026-11-21, off-screen, Debug x64 builds of the branch, the fake server's strict auth on
  in every run): the keys matrix 566/566 in Classic and Drive-in, 610/610 in Cinematic and 572/572 in Editorial (the new
  Esc rows among them); the contrast floor in four themes, Dark and Light, 4,408 labels and none under its
  floor; 58 theme runs (then-140-checks, arrival, then-search, then-update, the season switch, rewatch, paging and T5 in
  four themes, search in Cinematic Light, the full update flow and Restart to update, and the 1.6 streams' own:
  then-topbar160 in four themes and its hub fixture, then-160-colpage in four themes with the long title and the list
  view, then-160-skip, then-160-player and then-160-collections in four themes): 54 green once the harness knew the
  Collections page and the reruns were in, the other four queued above (Drive-in's skeleton, Editorial's Made by Nixie
  focus, the release notes' focus in Classic) or the 1.5.0 issue (Cinematic's skeleton, 21 px at 1920). On the QA
  servers (10.11.11 and 12.4.0): then-search-live 14/14, the playlist and transcode run 44/44 (run alone: beside the skip
  live check, which plays the same seeded episodes as the same user, the server's activity log counted both), the
  quality run 16/16, the skip live check 14/14, the smoke 20/20, live-save-playlist 10/10 and live-server-index 12/12 on
  each. FluentFin.Core.Tests 5,055 and FluentFin.Tests 1,592, all passed (two process timing tests alone); the
  end-to-end harness 26/26, the transitions check 4/4 and the bridge smoke 75/75; the backend suite (6,733 tests in 304
  modules) with only the 8 environment failures once the 8 modules its 300 s limit cut under the harness load were run
  alone, all passed (`test_shell_playback` 165 in 1,078 s); the fake server's tests 74, the QA tools' 23 and the release
  tools' 20 (`test_libmpv_stub` needs `pefile`, which only the build's venv has); the package from a dry run of
  `build-release` 121/121 in `verify-package`.
- **Found and fixed in the pass:** a Nixie collection's page drew neither its eyebrow ("Made by Nixie · Franchise") nor
  its why line, in every theme: each stream had left drawing them to the other (fixed at the integration, with a test).
  And the harness itself: the server's Collections and Playlists views now open the Collections page (`drive.ps1`'s
  `Find-MediaCard`, then-140-checks, then-topbar160 and then-160-collections, whose page markers were a Text any top bar
  tab also has), the tidy library names in the top bar's menu (then-topbar160's hub fixture), and the contrast run's
  crops (a Made by Nixie row's name made a path over Windows' 260 characters; a preset clipped to 5 px at the edge of
  Cinematic's scrolling strip was measured as a label).

## Nixie 1.5.1: the fix release
- **The release's final pass** (2026-11-21, off-screen, a Debug x64 build of the branch after its review fixes, the fake
  server's strict auth on in every run): the keys matrix 538/538 in Classic, Drive-in and Editorial and 576/576 in
  Cinematic; 44 theme runs (then-140-checks, arrival, then-search in four themes and Cinematic Light, then-update in four
  themes with the full flow and Restart to update, the season switch with its latency rules, rewatch, paging, T5, the Alt
  keys, Classic's states, then-signin in four themes) all green but the skeleton check (Cinematic at 1920, the 1.5.0
  issue below) and one Editorial season run that stopped on a screenshot's GDI+ error and passed 83/83 run again; on the
  QA servers (10.11.11 and 12.4.0) then-search-live 14/14, the playlist and transcode run 44/44, then-signin 16/16 and
  the smoke 20/20 on each; FluentFin.Core.Tests 4,598 and FluentFin.Tests 1,559, all passed; the end-to-end harness 26/26,
  the transitions check 4/4 and the bridge smoke 75/75; the backend suite (5,885 tests in 300 modules) with only the 8
  environment failures (`test_audio_settings` 6, `test_mpvtk_pilfont` 2) once the 20 modules its 300 s limit cut under
  the harness load were run again alone, all passed (`test_shell_playback` 165 in 1,509 s); the release build's own run of
  the suites (and the bridge tests, 472) green, after a first try beside those reruns lost one UI test to the load.
- **What it fixed:** the 1.5.0 bug hunt's three Majors (BH-150-M1 Classic Home's notice under the top bar, M2 a refused
  sign-in read as a dead server and the per-PC device id, M3 Enter, Enter on a show) and its Minors m1, m2, m4 to m8 (m3
  in part), "Skip intro" at 0:00 on shows whose intro moves, Display's date-added choice, and show-level anime ids for
  later seasons. CHANGELOG.md has them in words.
- **Signing in again** (BH-150-M2): the app takes a sign-in as ended only when the server answers 401 to the request and
  again to `GET /Users/Me` (Jellyfin also answers 401 with a good token, for Quick Connect turned off). A proxy in front
  of the server that answers 401 on every path for its own sign-in reads as an ended sign-in too; a 403 never does.
  Pages that loaded before the sign-in ended keep their content until they load again (R); the player and every load
  after it say it.
- **The device id after the update:** each copy is a new device on the server (the PC's id hashed with the copy's data
  and program folders and the Windows user). The 1.5.0 entry stays in the server's Devices list until removed there,
  its token unused (Nixie never stored it). A portable copy unzipped to a new folder for each version is a new device
  each time, and so is a copy run with another `--data-dir`.
- **Intros that move:** the mark is per season, from the viewer's own skips, the first in each episode, in the intro's
  window (the first 10 minutes, a 30 to 150 s jump), compared only with skips of a similar length (within 15 s: a recap
  skipped in one episode is not the intro of the next). A viewer who jumps into a scene in the first 10 minutes, as far
  as they usually skip the intro, marks the season too, and loses its learned spot (the button that never skips by
  itself). A hand skip that overshoots the intro by much more than usual is taken for another part and missed. The 1.6
  skip stream rewrites the learner and keeps the rule.
- **Search's new kind** (Videos: home videos and music videos) is one request more per search. Songs and albums are left
  out (BH-151-M2): an album found would open with Play off, as Nixie plays no music; music search comes with playback.
- **Not checked live:** Display's date-added choice against a real server (`POST /System/Configuration/metadata` changes
  the shared QA servers' settings); the code path is the client's own, unit-tested.

## Never verified
- **Parts of a real Jellyfin server.** The automated tests use fake servers and fake tokens.
  The user's own server (remote, HTTPS, signed in as a user who is not an administrator) has
  been in use since: sign-in, browsing and playback work, played with FluentFin's own player
  controls (the user's report, 2026-11-15). Its first try (2026-11-14) found the slow start
  (one play request per season, 31 s for a 250-episode show), fixed the same day in round 7.
  Still not seen on a real server: a real **transcode** and its restart on a track change,
  and the server's handling of a duplicate Stopped.
- **A real sign-out in the app shell** (Log out / Switch user while a video plays). Covered
  by view-model tests and the end-to-end harness (`tools\ui-harness\e2e`, scenarios
  `signout_*`), not by driving FluentFin itself: its data folder can't be redirected, so a
  fake login would land in the real FluentFin settings.
- **The libmpv path.** The release bundles MSYS2's mpv 0.42.0 as libmpv (`vendor\libmpv\VENDORED.md`),
  tested off-screen and by the user on their server. mpv's controls still run an external mpv (mpv-CI via winget).
- **A rare crash opening a Season page** (seen twice: a dev-harness Debug run on 2026-11-15 and one release
  verification run on 2026-11-16; reruns of the same scenario pass). FluentFin ends with a WinUI stowed exception
  (COMException 0x80004005, 0xc000027b in Microsoft.UI.Xaml.dll via combase.dll) even though
  `App_UnhandledException` marks it handled. No dump was kept; under investigation for 1.0.1. **1.12.3:** a crash's
  note now names the page and the kind of item it was opened for ("page: SeasonPage, for a Season"; never its name or
  id: `UiDispatch.NotePage`), so the next one says where it was. One repro try, on 2026-12-08 off-screen: the 190,000-title
  fake (`FAKESERVER_BIG_LIBRARY=152800`, `FAKESERVER_BIG_SHOWS=37700`), a series' Season 1 opened 7 times in each theme
  with Back between, while the index was still reading the big library: no crash in any of the four themes (28 opens). Not
  reproduced; it stays here.
- **The admin Playback Reporting charts page** uses SkiaSharp's native view, which needs the Microsoft
  Visual C++ runtime (MSVCP140, VCRUNTIME140, VCRUNTIME140_1). The release zip doesn't ship it, so that page
  needs the VC++ Redistributable on PCs without it (found from the DLL imports, not seen failing).
- **Upstream's FFmpeg DLLs in `ui\FluentFin\FFMpeg\`** (for the Flyleaf player, build N-126175-g0056dd32fd) are
  in the repository and its source archive, as upstream FluentFin ships them; the release zip leaves them out.
  Their exact source is upstream FFmpeg at that commit; a SOURCES row or `export-ignore` is due in 1.0.1.
- **With libmpv unavailable and mpv not installed**, the page still says "Switch to FluentFin's controls",
  which is already the setting; a separate message is due in 1.0.1
  (`ui\FluentFin.Core\Mpv\MpvNotFoundMessage.cs`). **Fixed:** 1.2.0 says only "Install mpv" after the fallback (Nixie's
  controls chosen, libmpv not loading), and 1.12.3 says the same when mpv's controls are the setting on such a PC
  (`VideoPlayerViewModel.Mpv.cs`, `NixieControlsCantHelp`; tests in `VideoPlayerViewModelMpvTests.MpvNotFound.cs`).
- **"Player controls: FluentFin"** (the default; mpv's are the other choice; docs\research\player-controls.md). Built
  and measured off-screen only (`tools\ui-harness\composition-spike`, `tools\ui-harness\fluentfin-controls`).
  Not seen on the real desktop: the real mouse (hover, wheel event, clicks, hidden pointer), Tab order
  and Narrator, menus over the video, light/high-contrast themes; a DPI change, independent flip and
  HDR on an HDR display (Windows HDR is off on every display here). Its libmpv (`vendor\libmpv`) is
  downloaded per checkout, not in git: without it (or with one too old for composition output) FluentFin falls back to
  mpv's controls and says so.

## Player controls: FluentFin's (`ui\FluentFin\Mpv\MpvCompositionVideo.cs` and around)
- **One crash domain**: mpv runs inside FluentFin, so an mpv or GPU-driver crash ends the app (a
  `quit` only ends the core; the next playback makes a new one on a new pipe and restarts the backend).
  The mpv choice keeps mpv out of process.
- **No trickplay or Up Next card yet** with FluentFin's controls. Skip intro/credits is there
  (2026-11-16, skip-ui: a Skip button bottom right, above the seek bar, while the backend's
  `segments` event offers one, also with the bars hidden, and the S key, `skip_segment`), and
  the Next button follows the `next` event (disabled at the end of the queue, the next episode
  named in its tooltip). Which segments are offered is the backend's settings' (ask/always/off); Settings > Playback's *Show Skip intro
  and Skip credits* only hides the button (S still skips). Trickplay tiles still have no bridge
  path (the UI would ask the server). The shim skips by itself the segment types its settings set
  to always.
- **What the shim's command line gave mpv is not there in attached mode**: thumbfast/mouse scripts
  (unused: mpv's OSC is off) and `tls_*` client certificates (a server that needs one will not stream).
  `hwdec` follows the shim's setting as on the other path (its default is `no`).
- **The display is read when a playback starts**: a window moved to a display with another HDR state
  or refresh rate mid-playback keeps the first one's until the next playback.
- **The composition probe can run on the UI thread** (whether libmpv loads and does composition output):
  when no pre-warm ran first, the player page's first start runs it there, about 27 ms once warm.
- **Dev builds only: two FFmpegs with the same DLL names.** A dev build has Flyleaf's `FFMpeg\avcodec-63.dll`
  and the others beside libmpv's own in `libmpv\`; Windows loads a module of a name only once per process,
  so after Flyleaf has played, libmpv can be handed Flyleaf's FFmpeg. The release ships no Flyleaf FFmpeg
  (`tools\release\build-release.ps1`), so it cannot happen there.
- **A pause or volume change can be undone for a moment by a state echo**: volume and mute are held
  for 1.5 s after a change (the wheel's case, measured); pause is not, a stale `state` can flip the
  button back until the next one.
- **A volume above 100** (an mpv.conf's `volume=130`) stays until it is lowered: `set_volume` is 0-100,
  so a step up (wheel, Up) leaves it, only unmuting; a step down sets it within 0-100.
- **Full screen cover** (1.1.3): with FluentFin's controls a black cover lies over the whole window (the title bar row too) while
  the presenter changes, so the half-done layout (old XAML layout in the new window size) never shows; the screen is black for
  about 40-75 ms going in and 65-90 ms going out (it waits for the picture's hold to end), at most 300 ms (the UI thread's limit;
  500 ms the compositor's own, for a stuck UI thread). 1.1.2 cloaked the window instead, which showed whatever is behind it
  for 60-95 ms. To compare on a real screen: `NIXIE_FULLSCREEN=cover` (default), `cloak` (1.1.2's) or `none`
  (`SEAGLASS_FULLSCREEN`, its name before 1.2.0, still works); `FLUENTFIN_NO_CLOAK=1` still means none. Not judged on a real desktop yet (off-screen captures read the window's own surface).
  mpv's own controls are not hidden. Numbers and frame strips: `docs\research\fullscreen-smoothness.md`.
  **The 300 ms limit can lift the cover early** when mpv is slow to draw its first frame of the new size: the held, scaled
  picture then shows until it does (seen once in 24 off-screen switches, a switch out that waited about 640 ms for mpv).
- **Full screen and back**: mpv renders at a new size 2 to 5 frames after the panel took it; until it has
  presented a frame of that size, the panel holds its old frame scaled to where the new picture goes (the user saw
  the picture jump by the title bar's height and then snap). Left: mpv presents on its own thread, so its first new
  frame can meet the hold, or the hold's end come just before it, for up to one frame; and WinAppSDK passes a
  maximized window through its normal size (here 1920x1023) for about 5 ms on the way in and out, seen in one
  picture of the way out. With mpv's own controls the video is mpv's window in the backend's process: that one
  flash, and about 60 ms of mpv's old picture stretched in its resized window, remain there.
  `FLUENTFIN_MPV_VIDEO_TRACE=1` logs, per frame for 2 s after a change, the panel, the swap chain and the hold.
- **Keys off-screen**: a key message posted to FluentFin reaches WinUI only through the window's
  `InputSiteWindowClass` child (the thread's focus window), not its `DesktopChildSiteBridge`; the
  fluentfin-controls harness posts there (Space, F, Escape through the page's key path).

## Nixie 1.5.0: search, updates, fixes
- **The release's final pass** (2026-11-20, off-screen, a Debug x64 build of the merged tree, the fake server's strict
  auth on in every run): the keys matrix 538/538 in Classic, Drive-in and Editorial and 576/576 in Cinematic; the
  contrast matrix's 16 runs, 4,129 labels, none under its floor; 41 theme runs (then-140-checks, arrival, then-search in
  four themes and Cinematic Light, then-update in four themes with the full flow and Restart to update, the season
  switch with its latency rules, rewatch, paging, T5, the Alt keys, Classic's states) all green but the skeleton check
  below; on the QA servers (10.11.11 and 12.4.0) then-search-live 14/14, the playlist and transcode run 44/44 and the
  smoke 20/20 on each; FluentFin.Core.Tests 4,560 and FluentFin.Tests 1,548, all passed; the end-to-end harness 26/26,
  the transitions check 4/4 and the bridge smoke 75/75; the backend suite with only the 8 environment failures v1.4.1
  has too (`test_audio_settings` 6, `test_mpvtk_pilfont` 2) once the 8 modules the suite's 300 s limit cut under that
  load were run again alone: 7 passed (`test_shell_library` 314, `test_live_tv` 258, `test_shell_settings` 170,
  `test_shell_books` 147, `test_list_page` 126, `test_dpi_matrix` 25, `test_playlist_edit` 8), and `test_shell_playback`
  passed all 165 once it ran alone with no time limit (the first run, cut at 20 minutes, had reached 119 with none
  failing; its layout sweeps rebuild the player bar hundreds of times).
  The bug hunt ran beside it; its findings are in the Fix queue above, none fixed in 1.5.0.
- **Cinematic's library placeholders can stand off the grid.** then-140-checks' skeleton check (Cinematic, 1920 wide)
  failed in the final pass and again alone: on the first visit to Movies the placeholders stood 21 px below the cards
  that replaced them, so the cards move up as they land. The app logs the same mismatch ("[layout] library skeleton:
  differs from the grid", 11 to 76 px apart) 3 or 4 times a run, in 1.4.1's runs too, where the check's own visit
  happened to match. The other themes and Cinematic at 1100 wide match.
- **UI timing tests under load:** a few FluentFin.Tests timing tests (`JobProcessTests.ExitedAt` most often; the updater
  stream saw five while the keys matrix ran beside them) can fail on a busy PC and pass alone. All 1,548 passed in the
  final pass beside three harness runs; the release build runs a failed test once more on its own.
- **Season switching, what is left after 1.5** (`then-season-switch.ps1` on the fake server's 10x20 series, four themes,
  with its latency rules; the 1.5 season stream measured before and after):
  - **The stills of a season not asked ahead still come after its rows,** 0.1 to 0.3 s now (0.5 to 1.1 s before 1.5).
    WinUI starts a picture's download only once its row is laid out and drawn; pictures now come 6 at a time (WinINet gave
    the app 2). The seasons either side of the one shown have their stills asked ahead (into WinINet's cache, which WinUI
    reads), so a click to one of them shows its pictures with its rows; a far season (Season 1 to 9) and a season page
    opened from far away do not, and neither does Editorial (it sizes its stills to its layout, so it cannot ask ahead).
  - **Drive-in's rows are still the slowest to build,** though no longer by much: its tube numbers are made of far fewer
    objects (the same drawing), which took most of its GC pauses away; a rare one still lands in a switch.
  - **A season page shows the season it was opened with first:** its name, overview and pictures from the pill or link,
    with the picker and the kept rows, and the server's season replaces it a moment later (cast and details come then). A
    link that carries only the season's id shows the rows first and the header when the season comes.
  - **A far season can still cost a round trip.** A show of at most 12 seasons has every season asked ahead, one at a
    time (1.5); a longer one asks only the seasons either side, so a jump further away waits for the server once. After an
    episode is played (or five minutes), a season further away is not asked ahead again (that was up to 11 requests a
    time): it is asked when shown, one round trip.

## Nixie 1.4.1: Continue Watching and season switching
- Season switching: what is left after 1.5 is under Nixie 1.5.0 above.

## Nixie 1.4.0: the consistency release
- **Editorial has no list view.** Its View menu offers the poster sizes only; the other three themes have the list.
- **Drive-in's chapter bulbs come later.** Drive-in has the Chapters menu in the player's bar like every theme, but no
  bulbs on its console's scrubber yet.
- **To check by hand at each release** (off-screen runs cannot do them):
  - **the lost-overlay fix:** open the player, press Space before any click, then move the mouse: the controls must come
    back. Off-screen, posted mouse moves are not real cursor moves, so the 1.3.1 case was never reproduced there; the fix
    hears every pointer move and polls the cursor every 250 ms, and logs a line if the case recurs;
  - **Esc inside YouTube's player in the trailer theatre:** the web view has the keyboard there, and Esc must still close
    the theatre.
  - **One real trailer plays in the theatre, with sound** (off-screen runs are muted; `then-trailer-live.ps1` is the opt-in
    off-screen check against real YouTube, `NIXIE_LIVE_YOUTUBE=1`).
- **Trailers depend on YouTube's embed rules.** The theatre plays a trailer inside Nixie's own page at
  `https://io.github.mbustos27.nixie` (YouTube's form for an app's identity). If YouTube changes what it accepts again,
  trailers show Nixie's message ("YouTube refused to play it here") with Watch on YouTube, rather than YouTube's error page.
  The app learns the player's state by reading Nixie's page every 300 ms (1 s once it plays); the page has no way to call
  the app. YouTube reports a video it no longer has with the same code as one its owner keeps on YouTube (150), so that
  message says both. No real video that refuses embedding was found for the live check (five official music videos all
  played); the message was checked live with a missing video's 150, and off-screen with the harness's 150 and 153.
- **R in a grid is Refresh first** (the coordinator's rule; the user asked for R to refresh): a first R refreshes, so a
  title that starts with R cannot be typed. Within a second of another letter R is a letter of the title. The R titles are
  on the A to Z's R, and on the A to Z a letter key presses that letter.
- **The skeleton and [perf] probes** (`LibraryProbe`) log one line per library opened; they measure, they never change
  the layout.
- **Still open, from the outside-services bug hunt** (`docs\reports\Bug hunt 2026-11-19 (outside services).md`; none blocks
  1.4.0; planned for 1.4.1, they wait for the next release: 1.4.1 has Continue Watching and season switching only):
  - **M1 (fixed in 1.5: truststore in the backend; libmpv's stream and a transcode's playlists and segments already
    read the Windows store through libcurl's native CA, and FFmpeg's GnuTLS, used only for what libcurl does not open,
    trusts the same stores; pinned by `LibmpvTlsTests`): a certificate Windows trusts but Mozilla's list does not: sign-in
    works, playback fails.** The UI checks the
    server's chain against the Windows store, the backend against certifi's bundle, so a home or private CA (or an
    HTTPS-inspecting antivirus root) browses but nothing plays (`SSLError: CERTIFICATE_VERIFY_FAILED`). Fix: `truststore`
    in the frozen backend (`truststore.inject_into_ssl()` in `backend_entry.py` and the bridge's main).
  - **m1 (fixed in 1.5: no answer for a split season or season 0; ARM has no episode offsets): split-season anime get the wrong part's skip times, or none** ("Look intros up online"): a TVDB season with more
    than one MAL entry (Attack on Titan's Season 3 and 3 Part II) is looked up as the first (`intro_online.py`
    `mal_id_for`). Fix: no answer when a season maps to several entries, or for season 0.
  - **m2 (fixed in 1.5: patched out with the key): mpv's controls offer "Search online" for subtitles,** which fails (uosc's `ziggy` is not shipped), and the
    vendored uosc still carries its OpenSubtitles key. Fix: patch `download_command` out of the subtitles opener.
  - **m3 (fixed in 1.5: the updater follows GitHub's redirect, `UpdateSource.Repository`; 1.1 to 1.4 still do not,
    docs\RELEASE.md section 5): renaming the GitHub repository would silently end one-click updates** in every installed copy (the release
    check accepts only `/mbustos27/fluentfin-mpv/` downloads). Never rename or transfer the repository without a release
    that accepts both paths first.
  - **m4 (fixed in 1.5: strict auth is the fake server's default, `--auth strict`; every run checks no request used a
    legacy form): the fake server accepts legacy auth** (`X-Emby-Token`, `api_key`) that Jellyfin 12 refuses, and reports 10.10.7:
    a regression to a legacy form would pass every harness run. Fix: a strict-auth mode by default in the harness.
  - The sub-path and trailing-slash server run (done in 1.5: `tools\qa-servers\subpath-probe.ps1` against both QA servers,
    behind `/jellyfin` and with a "/" typed at the end).

## Nixie 1.3.0: the layout themes
- **Editorial has no paused side column** (synopsis, cast and chapters beside a paused video), nor its segmented chapter
  scrubber: the theme no longer promises them (1.4.0). Its player is the shared one; chapters are in the bar's Chapters
  menu in every theme (1.4.0).
- **Back after a switch lands at a page's start.** A switch keeps the place on the page it happens on (Settings, or Home
  under "Choose a look"). The pages behind it are rebuilt in the new layout when Back reaches them, so Home comes back
  with the focus on the Home tab and its rows at their start, as Classic's Home always does after Back (seen off-screen:
  Drive-in without a switch returns to the focused card). Keeping each page's place in the history is for a later release.
- **Drive-in's scrubber has no chapter bulbs yet**: the player's view model has no chapters for it.
- **Checked off-screen only (Dark, Full; the switch Drive-in, Cinematic, Editorial, Classic and back on Home and a series
  page: the search text kept, the 200 ms crossfade logged, none with motion reduced); still to check by hand:**
  - high contrast in each theme (the harness cannot force a high-contrast theme; the dictionaries' HighContrast values
    are checked by tests, never seen);
  - the crossfade and Narrator's "Theme changed to ..." on a real screen, by eye and by ear;
  - Light + Solid after changing Glass while the app runs (the fix for dark parts of a light window was seen at start-up
    only), and each theme at 125 to 150 % scaling (Drive-in's small nixie digits).

## Nixie 1.2.0: the rename from Seaglass
- **The MSI upgrade from Seaglass to Nixie was not installed for real** on this PC: `upgrade-test.ps1` installs into the
  account it runs in, so it was not run (also not `-SelfCheck`). What is checked: the MSI keeps the upgrade code, builds,
  and holds exactly the zip's files (`build-release.ps1`), the zip passes `verify-package.ps1`, and the script parses.
  Run `upgrade-test.ps1` on a test account or a VM before publishing: Seaglass 1.1.3's MSI, then Nixie's over it.
- **Seaglass 1.1.x's "Download and install"** only finds an asset named `Seaglass-<version>-win-x64.msi`; the build
  makes one (a hard link of the Nixie MSI) for the release to carry (`docs\RELEASE.md` section 5). Not tried from a
  running Seaglass against a real release.
- **The data folder copy** (Seaglass, else FluentFinMpv, to Nixie) is tested on temporary folders only
  (`LegacyDataFolderTests`), never on a user's real folders; a Seaglass still running during Nixie's first start is
  covered for the journal (a SQLite backup) but its other files are copied as they are at that moment.
- **Pinned shortcuts**: a taskbar or Start pin of Seaglass points at `Programs\Seaglass\app\Seaglass.exe`, which the
  upgrade removes; the pin is left broken until it is pinned again (Windows does not move pins between programs).
- **Internal names that still say Seaglass or FluentFin** are compatibility names only: the `SEAGLASS_*` variables, the
  old data folder and registry key the copy reads, the Seaglass-named MSI the 1.1.x updater looks for, and the package
  identity (`Package.appxmanifest`'s `FluentFinMpv`) and release marker (`FluentFinMpvRelease`), which did not change.

## Nixie 1.2.0: the top bar, the desert look, the button system, the player, the administration
- **Checked off-screen only; still to see on a real screen and by hand:**
  - the glass and the dusk scene in a real, active window (the harness's window is never the active one, so it forces
    the active look), the scene's 20 s of motion and its rest, and the wordmark's glow at real sizes and DPIs;
  - the top bar on a real desktop: dragging the window by its empty middle, the caption buttons, the tabs folding as
    the window narrows (the drag regions are checked with WM_NCHITTEST off-screen);
  - Narrator by ear: the tabs ("Home, tab item, 1 of 6"), "Remove {server}", "Show more" expanded or collapsed, the
    states' announcements;
  - Windows' real high-contrast themes (the HighContrast dictionaries are checked by tests, never seen);
  - the player between episodes with sound (the harness plays digital silence), the Next countdown, and the speed and
    subtitle delay against a real file.
- **The harness ran at 2560 x 1440 and 1920 x 1080** (the display changed during the integration). Four scripts assumed
  the larger screen and were made size-proof (then-continue, then-wheel, then-rows, then-admin's hero menu); a real 4K
  or 125-150 % scaled screen was not tried.
- **The server administration never ran against a real server.** Restart, Shut down and every delete were tried against
  the fake server (each asks first and sends exactly one request), not against Jellyfin.
- **The Windows Media Player bar** (the legacy player's controls) is not driven by any harness script; its new labels
  and Tab stops are checked by tests only.
- **The player's audio and subtitle menus keep the server's track titles** ("English - Dolby Digital - 5.1"): the item
  pages' plain words ("English (5.1)") need the channel count, which the bridge's track list does not carry yet.
- **There is no in-app theme setting:** the app follows Windows' light or dark choice (`NIXIE_THEME` forces one for
  screenshots).
- **Button review verdicts left for a later release:** done in 1.5: the off switch for Home's N and C keys (L1, L2),
  Ctrl+Z in the shortcuts sheet (L3), the Filter button's name "Filter (2 on)" (L25), an Undo after Reset watch progress
  (L38), a visible hint on the disabled Sign in (S2), "Refresh" for an empty folder in the picker (S19), Select disabled
  while loading or failed (S20) and Save disabled until something changed, with "Saved" or why not (S22; the NFO and
  transcoding pages keep their own Save, always on). Still open: sentence case for the row names ("Continue watching",
  L6: "Next Up" became "Up next" in 1.4.0; the rest waits because the search stream's then-search.ps1 finds the row by
  name).
- **Tests that can fail under load and pass alone:** `ItemUndoTests` can take an Undo offer from `ItemToggleTests` running
  at the same time (the offer is a static event); `JobProcessTests.ExitedAt` and a few bridge timing tests. The release
  build runs a failed test once more on its own.

## Seaglass 1.1.3: rail, Settings, item menus, keyboard, glass, player
- **Checks only a real screen and real hands can settle.** The off-screen harness posts keys to the window and reads UI
  Automation (`then-rows`, `then-wheel`, `then-season`, `then-library`, `then-volume`, `fullscreen-burst`); it cannot
  post Shift (WinUI reads the keyboard's real state) or drive a touchpad, a gamepad or Narrator's voice. Still to try by
  hand: Shift+Tab out of a row, a grid
  and an episode list back to where it came from; Shift+F10 on a card and on an episode row (the harness uses the Menu
  key); a touchpad's two-finger swipe and a gamepad's D-pad and A/B in rows, grids and episode lists; Narrator by ear
  (a card's "12 of 320", an episode's "S1E4 Title, watched", "4 of 8"); holding an arrow key in a 320-card grid (real
  key repeat). In the player: the full-screen cover against `SEAGLASS_FULLSCREEN=cloak` in a dark room (which one is
  calmer to the eye), holding F or Esc with the keyboard's real repeat, a real double click on the video while playing
  (posted clicks do nothing off-screen: `VideoClicksTests` only), the wheel-volume bar with a real notched wheel and a
  touchpad, and the player's menus on the shared glass over a playing video.
- **Copy Download URL is removed** (it put the access token on the clipboard). A token copied with an earlier version
  stays valid until that sign-in ends; signing out ends it (`/Sessions/Logout`).
- **Delete's question is tested as behaviour** (`ItemMenu.RunAsync`: nothing runs without the yes); the delete request
  after the yes is upstream FluentFin's, unchanged, and was not run against a real server here.
- **Jellyseerr** (Settings > Integrations) was not tried against a real Jellyseerr: the fake server has none.
- **Menus and tooltips are windows of their own**: their system backdrop never shows in an off-screen capture
  (PrintWindow draws them over black), so their colours were measured as the worst case and the look over real content
  is still to see on a screen, in both themes.
- **The accent on artwork** is wired on cards' and episode rows' progress bars and on the episode row's watched mark.
  The card's own corner badge (watched check or unplayed count, `CardBadgeBackground`) keeps its own colours. In the
  light theme the episode's watched mark is now the light aqua: about 1.8:1 against a very bright thumbnail around it
  (4.2:1 with the old deep aqua), while its dark check has 7.7:1 on it (measured; 4.2:1 before). Measurements:
  `docs\design\DESIGN.md`, 1.1.3.

## UI (`ui\FluentFin.Core\Mpv`, `ui\FluentFin`)
- **Play on a season starts at the series' first unplayed episode**, not the season's
  (`MpvQueue`): what FluentFin's own player does, kept so the mpv path starts where the old
  path did. The queue follows the server's series order (`GET /Shows/{id}/Episodes`, as
  jellyfin-web plays a series), where FluentFin's playlist went season folder by folder: it
  differs from the old path only for specials the server places within a season (they play
  there) and for missing episodes (left out). An episode the server's list does not have
  plays alone (the old path started at the first unplayed episode instead).
- **Sign-out with a slow or hung server**: after the 2 s bound the token is revoked while
  the backend's Stopped is still pending, so it fails with 401 (accepted cost, bounded).
- **A cast during a sign-out** (fixed 2026-11-15, signout-ux: no `play` goes out while a
  sign-out runs, and no page that exists when it ends ever plays; the sign-out's stop takes
  whatever generation is newest under the service's gate). Left: the cast still opens a
  player page that shows nothing until the sign-out navigates away (≤ ~2 s), and that page,
  removed with the shell, sends a `stop` to the idle backend after the token is revoked
  (nothing plays, so no server request).
- **Sign-out feedback** (fixed 2026-11-15, signout-ux): a progress ring and "Stopping
  playback…" / "Signing out…" in the title bar from the click until the logout request
  returns; Log out and Switch user are disabled meanwhile, and one invoked anyway does
  nothing. Never seen on screen yet (see the visual check below). A logout request that hangs
  keeps both disabled until it returns (upstream's own command already did that for itself).
- **A track or quality change that cannot be applied** (fixed 2026-11-15, signout-ux): a
  non-fatal `error` once the item plays is shown above the video for 8 s as a dismissable
  warning with the backend's own text, and playback is not touched. That text is the user's
  since osc-polish (the visual check showed the item id and "ServerUnreachable ... HTTP 500"):
  `MPV: The audio track of "Series — S6E4 · Episode" could not be changed: the server
  answered with an error. It goes on playing as before.` The backend says which change it was
  (audio, subtitles, quality; "track or quality change" when it cannot tell) and keeps ids,
  URLs and status codes in its log. The "MPV: " prefix is the UI's. Showing it pushes the video area down while it is up (airspace: XAML cannot
  draw over mpv's window). The same notice is all a failed `next` / auto-advance gets (its
  item never opened, `state: error`): once it hides, the page stays on a stopped video
  until the user leaves.
- **Visual check still to do** (the user was using FluentFin, so neither was seen): sign out
  while a video plays and look at the title bar (ring and text, then the login page), open
  the account flyout again during the wait (both items greyed out) -- since 1.1.4 the Account
  menu is hidden on the player page, so the title bar no longer offers a sign-out while a
  video plays (the stop-and-report path stays for any other way in); make a track or quality
  change fail and look at the warning above the video (readable, closable, gone after 8 s,
  the video resizes back).
- **A kill that never takes but whose job close does end the backend**: the crash's own
  Stopped from FluentFin can come after the close has returned and be cut off (trade-off of
  not waiting twice for the same exit).
- **Settings > Playback with the MPV player** (2026-11-15): languages and subtitle mode reach
  it through the server (the per-item default tracks the backend falls back to), but four
  settings do not: *Show Skip intro and Skip credits*, *Change the volume with the mouse
  wheel* and *Volume step* are kept on this PC and used by the built-in players and
  FluentFin's controls only (mpv's own controls ignore them: the bridge has no field for them,
  v1), and *Play the next episode automatically* is the
  server's per-user setting, which the backend does not read (it uses its own `auto_play`,
  on); since 1.1.3 its card is shown only with Windows Media Player, which follows it. The cards say so. Needs a bridge field or command, or the backend reading the user's
  configuration at `connect`.
- **The mpv loading screen ends when the backend takes `play`**: from then on mpv's window
  covers the page while the item opens (PlaybackInfo, stream start), black until the first
  frame. Keeping the window hidden but sized until `playing` would need an `MpvVideoHost`
  change and a harness check.
- **Test gaps**: nothing automated drives a real root-frame sign-out, and the player page's
  `Unloaded` hook is covered only through its rule (`FluentFin\Mpv\PlayerPageRemoval.cs`,
  tests in `VideoPlayerViewModelMpvTests.PageRemoval.cs`; signout-ux), not through WinUI
  raising `Unloaded` on a real page; four reviewer mutations survive
  (the sign-out wait's 2 s bound, the redundant `_mpvLeaving` early return, the
  `ExitHandled` term in `Owed`, the re-check after subscribing in `WaitForStopReportsAsync`).

## mpv's bar in bridge mode (uosc, `backend\fluentfin`, osc-polish)
- **Seen off-screen only** (`tools\backend-harness\osc\osc_harness.py` on a private desktop,
  PrintWindow shots at 100 % and 150 % text size, windowed and full screen): not yet with the real
  mouse on the user's desktop, nor at a real 150 % display scale (the harness sets uosc's scale;
  mpv's own HiDPI scale on top of it is not measured), nor in light or high-contrast themes.
- **uosc's icons take the accent**: uosc has one foreground colour for icons, sliders and the
  seek bar's fill, so FluentFin's accent fills the elapsed time and also tints the icons (white
  icons would make the fill white too).
- **uosc's own menus** (audio, subtitles, chapters) list mpv's tracks, as the fork's buttons
  cycle them: a track mpv cannot see (a transcode's burned-in subtitle) is not in them, and a
  pick there is mpv's, not a renegotiation (FluentFin's own pickers and remote `set_audio`/
  `set_subtitle` go through the shim). Its subtitle menu also offers Load and Download, which
  need uosc's helper (`ziggy`, not vendored) and fail.
- **The Skip prompt is mpv's OSD message** ("Skip Intro  (S)", top left, 4 s) beside the bar's
  Skip button; uosc has no toast of its own. The button and prompt text come from the shim's own
  translations, the bar's tooltips are uosc's English.
- **Attached mode keeps the fork**: FluentFin's in-process mpv gets no construction option, so no
  `osd-fonts-dir` for uosc's icon font. `MpvInProcessCore` would need it (and `volume-max=100`) to
  run uosc there; with FluentFin's controls mpv's bar is hidden anyway.
- **A frozen backend** (`fluentfin-mpv-backend.exe`, later) must ship `backend\fluentfin\mpv`
  beside the package (`fluentfin_bar.ASSETS`); without it the bar falls back to the fork.
- **A uosc whose start fails** (a broken file) is found 2 s after it loaded and the fork
  loads instead (`fluentfin_bar.load`): for those 2 s, and for a uosc that fails later, there is
  no bar. A uosc that is merely slower than 2 s to start is taken for running.
- **The restore after a hide is deferred 150 ms** (`fluentfin.lua`): a `sub-pos` the bridge writes
  with `set_controls` "ui" lands within that and is kept; a later one is not told apart from the
  shim's. The race it closes was seen once in about ten runs and cannot be forced in a test.

## Start-up and pre-warm (stream `startup-perf`)
- **The window before the automatic sign-in was run, off-screen only**: the real Nixie.exe
  (Release, private desktop, its own data folder, the dev-harness fake server; before = main with
  the same data-dir change, 5 runs each, interleaved, on a machine busy with other test runs)
  shows its window 910 ms after the process started against 1469 ms before (850 / 1438 ms at
  50 ms per request), and the sign-in request now goes out after the window, not before; the
  first home row is asked for ~100 ms sooner; the pre-warm then takes ~0.6 s in the background
  with no window of mpv's inside FluentFin's. Never looked at on the user's desktop: the
  "Signing in to …" line was timed, not seen. Not run at all: the lazy Flyleaf start (the first
  Flyleaf play now starts FFmpeg: ~128 ms warm, ~0.9 s the first time after an install; unit
  tests only) and time-to-first-frame in the app (the e2e harness times PlayAsync to `playing`,
  below).
- **Pre-warm follows sign-in only**: choosing the MPV player in Settings while signed in does
  not pre-warm (the first play starts the backend, as before; the next sign-in pre-warms).
  Choosing another player leaves an idle pre-warmed backend running until sign-out or close.
- **With FluentFin's player controls (attached) the pre-warm only starts the backend**: the
  `connect` needs FluentFin's in-process mpv, which is made at the first play, so that play
  still waits for the connect (~0.5 s on a real server) and the in-process mpv. The setting is
  read when the pre-warm runs (2 s after sign-in): switching to FluentFin's controls after a
  pre-warm that connected restarts the backend at the next play (the window changed), as any
  switch of that setting does. Never run with libmpv here (this worktree has none): unit tests
  only.
- **A pre-warmed backend's first play** has mpv build its video output then, alongside the
  start's server requests (the price of no mpv window, GPU surface or attached input queues
  while idle): e2e PlayAsync to `playing` 165 ms loopback / 224 ms at 40 ms per request,
  against 66 / 198 ms with the output built at `connect` and ~640 / ~850 ms cold. If that
  first-play difference matters more than ~40 MB and the attached queues while idle, the UI
  can drop `prewarm` from its pre-warm `connect` (one argument in `MpvBackendHost.PrewarmAsync`).
- **mpv before 0.41** keeps the output after the first file only because `force-window` is
  stored (it is not acted on while idle there); only mpv 0.41 is installed, so untested.
- **O7 (players and subscriptions never disposed) not done**: it does not apply to the mpv
  player (no IMediaPlayerController is made; leaving the page stops playback and the backend
  stays, by design), and for VLC, Flyleaf and the Windows player the report's dispose-order
  risk needs its playback matrix and soak on a real server, which could not run here.

## Backend (`backend\jellyfin_mpv_shim\bridge*.py`, marked upstream diffs)
- **A hung trickplay fetch can push `shutdown` past its 8 s deadline** (pre-existing
  upstream: `trickplay.stop()` joins with no timeout, called from `terminate`). Seen at
  ~11 s, after the Stopped was already delivered; the UI kills the backend at 10 s, so no
  server state is lost, but BRIDGE.md §3's ~9 s bound does not hold for that endpoint.
  Fix: run `terminate` on a thread joined to the deadline.
- **A failed track/quality change on a transcoded item plays on only as long as mpv's
  buffer lasts** (upstream ends the old transcode before negotiating the new one; BRIDGE.md
  §5 "Known limit").
- **A `play` that fails leaves a stale `replaced` mark** on the item that plays on; if that
  item is later lost without another mark, `ended.reason` says `replaced` instead of
  `stopped` (cosmetic; the UI acts only on `error`).

- **A held end that runs at a `stop` or shutdown skips the finished callback's
  interrupted-stream branch** (`_end_held`): for a stream that failed mid-item while a `play`
  was pending, the position reported is right but the "server stopped sending it" notice is
  missing.
- **If you add `log-file=` to the backend's `mpv.conf`, that log gets your access token.** (`%LOCALAPPDATA%\Nixie\mpv-backend\mpv.conf`.)
  mpv's log records the request headers the backend sets, and the token is one of them. Don't share that log, and
  remove `log-file=` when you are done. Since 1.2.0 the backend's own log warns about it at every start (without the
  token). Not fixed: hiding that line from mpv's log needs a change in mpv. The off-screen harness never writes
  `log-file` and removes one it finds in its own data folder's `mpv.conf`.
- **`play_file` (`--dev` only) does not end a held end** (`cmd_play_file`): a `play_file`
  that supersedes a `play` whose item's end is held (the last item at its end) calls only
  `stop()`, which returns early there, so that item stays current under the file with no
  Stopped until something else ends it: a later `play` reports it and a `stop` ends it
  (`_end_held`), but the shutdown reports it with mpv's position in the file, not the
  item's. Fix if it matters: `_end_held(pm)` after that `stop()`.

## Test harnesses (`tools\`)
- **`Send-Keys` checks focus, then sends** (`tools\ui-harness\common.ps1`): the keys (f,
  Esc, q) go to whatever window is in front when they are injected, so a focus change in
  that instant could still send them elsewhere. Run the UI harnesses only when you are not
  typing in another app.
- Process-age matching uses `-ge` on creation times, and CIM times pass through local time
  (`ToFileTime`): during the DST fall-back hour matching fails safe (nothing is tracked and
  cleanup falls back to the job object).
- `backend\tools\bridge_smoke.py` waits only 5 s for `state: paused` after `pause`; with a
  build running alongside it missed once (1 of ~15 runs, 2026-11-14) and passed on rerun.
- `run-dev.ps1` and `rundev-close.ps1` close every running copy of **this checkout's** dev
  build by design: don't run them while you are using the dev build.

## Privacy note (upstream behaviour, unchanged)
- Fixed in 1.5: the shim asked `checkip.amazonaws.com` for the public IPv4 address on each play when the
  server address was a public IPv4 (its `is_local` check). It now decides from the server's address and this PC's name
  lookup, with no request: loopback, private and link-local addresses, a single-label name, `.local`, `.lan`,
  `.home.arpa`, `.internal` names, and any name that resolves to a private address (split DNS at home) are local;
  anything else is remote.
- **A home server reached by a public address, or by a name that resolves to one (hairpin NAT, no split DNS), counts as
  remote** since 1.5, so its plays keep the remote bitrate cap: the backend's `remote_kbps` (10,000 kbps by default) in `conf.json` in the data folder's
  `mpv-backend` folder. Raise it there if that is wrong for you (Nixie has no setting for it in its own Settings).

## Release package (`tools\release`, docs\RELEASE.md)
- **Not code-signed**: SmartScreen warns on the first start ("More info", "Run anyway"), and
  `backend\fluentfin-mpv-backend.exe` is an unsigned PyInstaller build. Needs a code-signing certificate.
- **libmpv's DLLs**: the release's `libmpv\` folder is our own build (`tools\release\libmpv`, `vendor\libmpv\VENDORED.md`),
  libmpv-2.dll and every DLL it loads; Libmpv.cs loads them from that folder only. `tools\release\libmpv_check.py`
  checks the folder against its BUILD-MANIFEST.txt and lists any graphics-driver DLL it imports (`vulkan-1.dll` and
  the like), which README.txt then names as a requirement. On a PC where libmpv does not load, FluentFin falls back to
  mpv's controls and says why.
- **mpv's controls need mpv.exe on PATH** (or a WinGet install): the package has no mpv.exe. Without one the
  backend's `connect` answers `mpv_not_found` (BRIDGE.md section 2) and the player page says to switch to
  FluentFin's controls or install mpv, with the winget line (`Core\Mpv\MpvNotFoundMessage`). When FluentFin fell back
  to mpv's controls because libmpv would not load, the first of those does not help on that PC. (Since 1.2.0 the page
  then says only to install mpv; since 1.12.3 also when mpv's controls are the setting and libmpv would not load.)
- **Only the MPV and Windows Media Player players**: the release leaves out libvlc and Flyleaf's FFmpeg, and FluentFin
  offers only the players whose libraries are there (`Core\Settings\MediaPlayerAvailability`); a saved VLC or Flyleaf
  choice plays with MPV and stays saved. Their managed assemblies (LibVLCSharp, FlyleafLib) still ship: the XAML
  references them. A dev build has both libraries and offers all four.
- **The backend is English only**: the shim's `.mo` catalogs are built by `gen_pkg.sh`, not in git, not shipped.
- **Encrypted DVDs aren't supported** (irrelevant for a Jellyfin client: nothing it plays from a server needs it). The
  release has no libdvdcss (DVD decryption): libmpv-2.dll imports libdvdread-8.dll (and libdvdnav-4.dll), and
  libdvdread-8.dll imports seven functions of `libdvdcss-2.dll`, so the `libmpv\` folder ships our stub of that name
  instead, GPL-3.0, its source in the release's sources. It has libdvdcss's functions and every call fails.
  `build-release.ps1 -LibmpvExclude` (default `libdvdcss-2.dll`) leaves the real one and its source package out and
  keeps only a DLL that BUILD-MANIFEST.txt marks a stub (its owner says "stub" and is no MSYS2 package);
  `libmpv_check.py` fails the build on the real one, or on a stub missing a function the folder imports from it, and
  `verify-package.ps1` checks the unzipped folder again.
- **libmpv's sources**: every DLL of the `libmpv\` folder has its source in the release's sources (`dist\sources\libmpv`:
  the MSYS2 source packages with their signatures, mpv's tarball; `tools\release\sources.py` fails the build when a
  DLL's source is missing). The MSYS2 packages' signatures are copied, not checked by the build.
- **Verified off-screen only**: the zip, unzipped outside the repo, against the fake server with nothing on
  PATH but Windows (`verify-package.ps1`), on this PC. Not yet run on a PC without the .NET SDK or a GPU driver.

## This PC's test environment
- 8 environmental failures in the backend suite: `test_mpvtk_pilfont` ×2 (an installed font
  Pillow cannot read), `test_audio_settings` ×6 (the fake player models the libmpv path
  only).
- The long `test_shell_*`, `test_live_tv`, `test_dpi_matrix` and `test_playlist_edit`
  modules can exceed the parallel runner's 300 s per-module limit when the machine is busy
  (late on 2026-11-14 even when idle); each passes alone with
  `run_suite.py --serial --timeout 1500 -- -k <module>`, and timed side by side they are
  exactly as fast on the baseline as on the pre-round copies.
