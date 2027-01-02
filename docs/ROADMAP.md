# Nixie roadmap

Updated 2027-01-02, 12:20 PM PT: **1.26.1 is released** (12:18 PM PT, tag v1.26.1, built on GitHub from d1149ab6).

- **Fixed in 1.26.1, player:** the first Play after Nixie starts freezes the window for less time (237 ms at most in the checks, 302 before), a gamepad's A presses Cancel on the loading screen, and an episode with a scene after its credits no longer moves on during the credits.
- **Fixed in 1.26.1 on Jellyfin:** Play follows a rewatch, and a film or an episode stopped after half a minute or more keeps its place. Silo had both already.
- **Not checked:** real libraries, a real gamepad, Windows shutting down during a short play.
- **Next on the PC, 1.26.2:** marks made by hand while a short play is being saved, no reads after sign-out, and previews after the credits when "Ads and previews the server marks" is off.
- **TV 1.6 is being built again:** Friends and Watch together, with the TV as its own friend. The lock comes after.

Updated 2027-01-02, 9:49 AM PT: **Nixie for TV 1.5.6 is released** (9:47 AM PT, tag v1.5.6). PC 1.26.1 is in its review fixes.

- **Released: TV 1.5.6.** Start over for a show or a season, Go to show opens the first season, Up next and Play follow a rewatch, normal audio instead of commentary, short plays keep their place on Silo. Not checked on a TV with a real server.
- **PC 1.26.1 also gets:** no moving on during credits with a scene after them, Play that follows a rewatch on Jellyfin, and short plays that keep their place on Jellyfin.

Updated 2027-01-02, 9:16 AM PT: **1.26.0 is released** (9:14 AM PT, tag v1.26.0, built on GitHub from 7d4a9e98). 1.26.1, a small fix release, comes next. TV 1.5.6 waits for the owner's signature.

- **Released: the Watch together lock (1.26.0).** Two friends agree that a film or show plays only in a watch party together. Both need 1.26. Not checked: two real homes.
- **Released: Start over (1.26.0)** for a show or a season, with Undo for 30 seconds. On Silo, Play and Up next go to its first episode.
- **Changed on Silo (1.26.0):** an earlier season marked unwatched by hand no longer moves Play back to it; Play goes on after what was watched last.
- **Fixed in 1.26.0:** on a busy PC a video could play with a black picture (also in 1.25.3 and older; the publish run's own check found it, so the package was rebuilt), a crash as Nixie closed, a start over that a mark by mistake ended, a list from another device that stopped at a locked title.
- **Next: 1.26.1:** the first Play after Nixie starts holds the window a shorter time (237 ms at most in the checks, 302 before), and a gamepad's A presses Cancel on the loading screen again.
- **TV 1.6 (Friends, then the lock) stays on hold** while the PC goes first.

Updated 2027-01-02, 1:39 AM PT: **1.25.3 is released** (1:38 AM PT, tag v1.25.3, built on GitHub from 317c317c). TV 1.5.6 is built and waits for the owner's signature.

- **Released: rewatching, commentary and short plays (1.25.3).** On Silo, Up next and Play follow a show being watched again, a hidden show stays hidden until it is watched again, and a short play keeps its place. The normal audio starts instead of a commentary. The log says more. Not checked: a real server of someone's own.
- **Known, minor:** a show watched to its end and hidden on another device can still show in Up next; a commentary can still start when nothing but the channel count tells the tracks apart.
- **1.26, in review: the Watch together lock.** Built and tested in all four themes.
- **1.26, being built: Start over on the PC** for a show or a season, with Undo, as in TV 1.5.6. Go to show on the first season, and a rare failed update download with two windows open.
- **TV 1.6 (Friends) is on hold** while the PC goes first (the owner, 2027-01-02).

Updated 2027-01-01, 10:53 PM PT: **Watch together lock, asked for by the owner; 1.25.3 and TV 1.5.6 are in their last checks.**

- **Being built for 1.26: the Watch together lock** (the owner, 2027-01-01: "a watch together lock system that lets both friends decide that they can only watch the show when in watch together with at least that other friend"). Defaults: both must say yes first; a show means every episode; Play outside a party with that friend offers to invite them; ending it takes both too, or one alone after 3 days with no answer; removing the friend ends it. It holds in Nixie only, not in other apps. TV: with Friends in TV 1.6.
- **1.25.3 (fix release), in review:** Up next and Play follow a show being watched again on Silo, the normal audio starts instead of a commentary, a short play keeps its place on Silo, and the log says more about why.
- **TV 1.5.6, in its last checks:** the same fixes, Go to show opens the first season, and Start over for a show or a season. Then it waits for the owner's signature.
- **TV 1.6, being built:** Friends and Watch together. The TV joins as its own friend with its own key (the owner, 2027-01-01).

Updated 2026-12-30, 11:41 PM PT: **1.25.2 is released** (11:39 PM PT, tag v1.25.2, built on GitHub from 79727e21).

- **Released: a fix for Our list (1.25.2).** A title a friend added just before Friends was turned off is there when it is turned on again. Not checked: two homes through the real friend server.
- **Known, minor:** if the first read after turning Friends on fails, an unanswered request to start a list can still arrive late (the friend's next change, or up to 15 days).

Updated 2026-12-30, 4:10 PM PT: **1.25.1 is released** (4:08 PM PT, tag v1.25.1, built on GitHub from 40bd6e2e).

- **Released: the desktop fix release (1.25.1).** A title a friend adds to Our list while Friends is off here shows within seconds of turning it on (was up to an hour); lists come back sooner when their file is busy or damaged; Home's Play names the right title after the player; Back to a show keeps the episode height; dates month first and 12-hour times in the last places.
- **TV 1.5.5 (fix release):** released 2026-12-30 at 9:30 PM PT and installed on the box. What desktop 1.24.1 fixed, where the TV had it too, 1.5.4's leftovers, and the highlight lost in Library after a letter jump or a new sort. Checked on the emulator with stand-in servers, not yet on a TV with a real server.

Updated 2026-12-30, 11:53 AM PT: **1.25.0 is released** (11:52 AM PT, tag v1.25.0, built on GitHub from 20b1f193).

- **Released: Friends, one modern page (1.25.0).** One switch, a large card for the friend with the art of what they watch, suggestions as posters, and Our list, which two friends share. Our list needs 1.25.0 on both PCs. Checked with two copies of the app on fake servers; not yet between two homes.

Updated 2026-12-30, 10:26 AM PT: **1.24.1 is released** (10:25 AM PT, tag v1.24.1, built on GitHub from 95c8298d).

- **Released: fixes for Home and the title pages (1.24.1).** Resume and Play from start show right after a stop and clear when a title is marked watched. Seasons that couldn't be loaded offer Try again. Back to Home reads failed rows again. A title is said gone only by the server's own answer about it. Dates are month first.

Updated 2026-12-30, 5:01 AM PT: **1.24.0 is released** (5:00 AM PT, tag v1.24.0, built on GitHub from 80dd7799; eight files).

- **Released: Watch together, reworked (1.24.0).** What one person in a party starts opens and plays on the other's PC at the same place, and the next episode follows. Either side pauses, plays and moves. A party bar is on every page in the four themes, a question comes first when something else is playing, and the log says what a party did without names or titles. Both PCs need 1.24.0. Checked with two copies of the app on fake servers; not yet between two homes. Left for later: a leader who pauses and plays during their own stall leaves the other side paused until the stream moves.
- **TV 1.5.4 (fix release with "Made by Nixie"):** released 2026-12-30 at 7:44 AM PT and installed on the box. Not tried on a real server yet: VobSub and DVB subtitles, and the server drawing subtitles into the picture.

Updated 2026-12-29, 1:40 AM PT: **1.23.11 is released** (1:35 AM PT, tag v1.23.11, built on GitHub from f44a4d1b; eight files). **Development from the coordinating session is paused** by the owner from this release until they say to resume; the queue below is where it picks up.

- **What's in it:** 1.23.10's three known issues fixed (a library says when the server asked it to wait and until when; a season, episode or collection that is gone is said gone; "Load the rest" after an error). Home keeps its saved rows and says so when a read fails, keeps keyboard focus on the same title when a row updates (Classic, Cinematic, Drive-in), shows the new position after a stop on Silo, and brings the next episode to Up next after a mark. Watch party end no longer flashes "Connecting…". The release check keeps a crash's module, code, offset and stack and repeats the play-and-leave path.
- **The 1.23.10 crash:** not reproduced in 300 play/quit/back rounds and 60 cold starts on the published 1.23.10; no cause found, no app change. Clue kept: the fault falls where the season page applies its changes after Back.
- **Checks:** three independent reviews (known-issue fixes, crash tooling, Home), their Majors fixed and not reviewed a second time; final tree Core 12,198 passed, 0 failed, 34 skipped, app 3,022 passed, 0 failed, 11 skipped; scan of 3,547 added lines, 0 hits; build run 52477792058; checksums OK on 3 installers; Defender no threats on 8 files; package check 164 of 164 in the build run and again in the publish run 52490015946; published digests match.
- **Not checked:** a real server; the new library and "gone" messages by eye; Home fixes in Editorial; a mouse or gamepad; no leak between sign-ins was shown by a run (code reading only).
- **Queue (paused):**
  - Desktop: Home review Minors H5 to H9 and the hunt's m7 (REL-12311-home-review.md, FIX-12311-home.md); the 1.23.11 review's leftover Minors; next shipped-area review "Title pages"; two harness name-check scripts that fail (then-114-palette, then-118-chapters); the backend venv lacks `pefile` for 7 release-tool tests.
  - TV 1.5.4: "Made by Nixie" collections (other session's branch wip/tv-made-by-nixie, 2 review Majors sent back: lineup rebuilt when picture links expire, wrong watched mark); the flaky Home test (cause known); 1.5.2 and 1.5.3 review Minors; about 6 parity rows with desktop's Silo fixes; correct the 1.5.3 known-issue line in CHANGELOG; TV parity for 1.23.11's Home fixes.

Updated 2026-12-28, 10:40 PM PT: **Nixie for TV 1.5.3 is released** (10:38 PM PT, tag v1.5.3 on 6fedf153 of nixie-tv; signed by the owner) and installed on the owner's TV.

- **What's in it:** on Silo, picture subtitles (PGS, VobSub, DVB) inside the played file are read from the file by the TV's player; when the player lists no fitting track, Nixie asks the server for a burn-in, and a failed ask never ends a play. Match frame rate keeps the video's mode for 12 seconds after the player closes, so a next video at the same rate causes no black screen. The loading tube counts at 600 ms per digit with a fade.
- **Why 1.5.2 was not enough:** on the real server the session is direct play of the original file and the picture subtitles are streams of that file; 1.5.2 treated them as separate files and gave up. The first 1.5.3 build still missed them: the player lists a parsed track under its own cue format and keeps the file's format in the codecs field. The second build reads that field.
- **Seen on the real TV and Silo server (owner, 10:37 PM):** PGS shows; the log says "read from the file, found by stream_index (13 text tracks, 3 of them pictures)". The frame-rate hold was seen in the log (held 12 s, restored once).
- **Checks:** app tests 1,173 run, 2 failed in the known flaky Home test (rerun alone 10 of 10 passed); other modules were run on the commit before the last one-file fix (2,159 passed, 0 failed, 10 skipped); detekt clean; release check 12 of 12; same contents as the tested unsigned build; Defender no threats; published digests match; the short link serves the file.
- **Not checked:** VobSub and DVB on a real file; the burn-in path on a real server (the server answered the ask with the same plan); the cross-fade of the loading tube by eye.
- **Left for TV 1.5.4:** "Made by Nixie" collections on TV (other session's branch wip/tv-made-by-nixie; review found 2 Majors, sent back), the flaky Home test (cause found: view-model work returning to Main after the test resets it), review Minors, about 6 parity rows with desktop's Silo fixes. The CHANGELOG's 1.5.3 known-issue line says "not yet on a TV with a real Silo server"; the release notes were corrected by hand, the file is to be corrected in 1.5.4.

Updated 2026-12-28, 1:25 PM PT: **Nixie for TV 1.5.2 is released** (1:21 PM PT, tag v1.5.2 on d7535079 of nixie-tv; signed by the owner; there is no 1.5.1).

- **What's in it:** picture subtitles (PGS, VobSub, DVB) that a server has as separate files show when picked: Nixie asks the server to draw them into the picture, so the title reloads for a moment. When the server can't, the title plays without them and Nixie says so. In 1.5.0 picking them showed nothing. Text subtitles are unchanged.
- **Why this way:** Media3 reads picture subtitles only from inside the video file, not from separate files; other TV clients burn them in too.
- **Checks:** one read-only review said DO NOT SHIP (0 Blockers, 3 Majors); the Majors and two Minors were fixed with tests that failed first and were not reviewed a second time. 2,296 unit tests, 0 failed, detekt clean. Release check all PASS; the signed file has the same code as the tested build; Defender found no threats; scan 0 hits; published digests equal the checked file; the short link serves the new file.
- **Known issues:** burned-in subtitles make the server convert the video while they are on. Silo has no way to be told "subtitles off" at a start, so a title whose Silo default is a picture file Silo can't burn in shows the failure card (needs a change on Silo's side).
- **Not checked:** a real TV, a real Jellyfin server, a real Silo server; stand-ins only. Why the owner's server sends picture subtitles as files is not known; the new log line per play (kinds and deliveries, no titles or addresses) will show it.
- **On the owner's box:** not installed yet at 1:25 PM: someone was watching, and an install would stop the episode. The app offers the update itself when it is next opened.

Earlier, 2026-12-28, 10:24 AM PT: **Nixie for TV 1.5.0 is released** (10:21 AM PT, tag v1.5.0 on 59cbc243 of nixie-tv; signed by the owner, who typed the keystore password in a terminal tab this session opened).

- **What's in it:** up to three "For you" rows on a Silo profile's Home, with See all; and the fix for a title that waited minutes to start: picture subtitles (PGS, VobSub, DVB) sent as separate files are no longer read as text.
- **Checks:** unit tests 2,291 run, 0 failed, 10 skipped, and detekt clean, on 637e3f71; release check all PASS (release key, version 1050099 above 1.4.2, ARM only, 16 KB pages); the signed file has the same entries and the same code as the unsigned build that was checked; Defender found no threats; scan of the 6,909 added lines: 0 real hits; published digests equal the checked file; the short link serves the new file.
- **On the owner's box:** installed over the main app at 10:21 AM PT while the box was asleep (1.4.2 to 1.5.0), no launch and no key presses. The subtitle fix was seen working there only in the test copy (owner, 12-27 night); the signed build was not opened after install.
- **Not checked:** the For you rows on the box; the fix on the emulator.
- **Parity still owed on TV:** desktop's Silo ratings, watchlist, collections and library fixes, friend status and Watch together; TV 1.6 and 1.7 branches re-merge next.

Earlier, 2026-12-28, 12:58 AM PT: **1.23.10 is released** (12:53 AM PT, tag v1.23.10, built on GitHub from 5749abf8; eight files). Fixes from a review of libraries on Silo, and the small problems the 1.23.9 reviews left.

- **Libraries (Silo):** a failed read says why; a big library waits out the server's pauses and offers "Load the rest"; "Date played" and "Play count" are hidden where they cannot sort; watched updates the Unwatched count; a library's view is kept per server and user.
- **Collections, pins, watchlist, seasons:** a failed collections read is asked once, not 8 times, and is forgotten on a profile switch or PIN entry; a damaged pins file is kept aside; two windows saving pins no longer lose a save; a title with a request under way can be removed; the first wheel notch counts after coming Back.
- **Checks:** two read-only reviews, both SHIP (0 Blockers, 0 Majors); the two issues each review flagged were fixed with tests that failed first, and not reviewed a second time. Final tree: Core 12,106 passed, app 3,020 passed, 0 failed (11 player-library tests skipped). Scan of the 2,952 added lines: 0 hits. Checksums OK, Defender found no threats in the 8 files, package check 154 of 154 on the build; published digests equal the checked files.
- **Known issue found by the publish check:** once, in the "mpv's controls" mode with mpv installed, Nixie crashed (access violation) about half a second after mpv was quit and Nixie returned to the season page. The same files passed the same check an hour before and again on a rerun alone; first time in about 25 release runs. 1.23.10's player-side changes do not run at that moment, so it is read as older than 1.23.10 (inferred, not proven). A code-only hunt found no cause: the check saved no crash module or stack. Nixie's own controls share the return to the season page and may be exposed.
- **Queued for the next fix release:** make the release check save a crash's module and stack, and a play, quit, back loop of 100 rounds; the Minors left open in the two 1.23.10 reviews (a long server wait looks like a stuck load, a gone title said to be refused, no "Load the rest" after an error); the party chip test that fails under load. Next shipped area to review: Home and rows, then Title pages.
- **TV:** the picture-subtitle fix was installed on the box's test copy at 10:46 PM PT on 12-27, and the owner confirmed the title that would not start now starts. The release (1.5.0, 637e3f71) still waits for the owner's signature.
- **Not checked:** a real server, a real mouse, wheel or gamepad, 150% scaling, high contrast, the light theme, a screen reader. No matching TV release yet.

Earlier, 2026-12-27, 8:59 PM PT: **1.23.9 is released** (8:57 PM PT, tag v1.23.9, built on GitHub from e0059f27; eight files). It fixes 1.23.8's two known issues and nine problems a review found in ratings, the watchlist and collections.

- **Seasons:** Drive-in keeps the strip where you scrolled it when late episodes arrive; Editorial's arrow-key Down from the top bar goes back to the season Up left from (the coordinator's call while the owner was away: only when the keyboard came from the season list); a scroll that joins a glide is kept; no leftover gap before Season 1.
- **Silo extras and Collections (the shipped-feature review, areas "Silo extras" and "Collections with Made by Nixie"; 4 Majors, 5 Minors, all fixed):** a rating made just before close or changed mid-send is sent at the next sync; a collection list that could not be read says so with Try again, and a refusal is called a refusal; no Watched or Favorite on a Silo collection's page; pins and saved filters never say saved when not written and are never written over an unread file; watchlist: a refused Watched does not stay lit, a slow read does not bring back a removed title, a removal says when its request stays; Save makes no second collection.
- **Checks:** independent reviews of both branches (Silo: ship; seasons: do not ship for a wheel notch at the strip's end that kept a picked season cut, fixed, then ship); Core 12,043 passed, 0 failed, 34 skipped on the release tree; app 3,017 passed, 1 failed, 11 skipped (a player start-up timing test in code the release does not touch; its classes passed 3 of 3 alone); season gates in the fix run Drive-in 67/67 and 228/228, Editorial 63/63 and 259/259; new gate `silo1239` 20/20 in Classic and Cinematic; a scan of the 2,910 added lines found no secret or personal data; `.sha256` matched; Defender found no threats in the 8 files; package check 154 of 154; published digests equal the checked files.
- **Known issues:** a touchpad swipe or finger pan that joins a glide after a pick can still be undone; two windows saving pins in the same instant can lose one save.
- **Queued for the next fix release:** six Minors from the Silo review (categories chosen again after an unreadable file, a damaged pins file written over, a pending-request title not removable while the list is refused, a failure waiting behind the spinner, a Silo collection page opened before its session keeps both buttons, "The server's collections" wording); three from the seasons review (stale glide target after Back, a scroll-bar press that stays armed in Editorial, a gate claim for Editorial without a kept log); a refused collections list asked 8 times in two seconds at start; two timing tests that fail under load. Libraries is the next shipped area to review.
- **Not checked:** a real mouse, wheel, touchpad, pen or finger, 150% scaling, high contrast, the light theme, a real gamepad, a screen reader, a real server; the new notices on screen except the collections one; Cinematic and Classic after the last season fix; `silo1239` against a 1.23.8 build.
- **TV 1.5.0 still waits for the owner's signature**, rebuilt 2026-12-27 9:53 PM PT with one more fix (`wip/tv-15-remerge` 637e3f71; unsigned file `Nixie-TV-1.5.0-unsigned-637e3f71.apk` in `_apk`): picture subtitles (PGS, VobSub, DVB) sent as separate files are no longer read as text. Found from the box's log, read-only, at the owner's word ("Hot fix tv use adb it's not loading", then "QUICK FIX"): at 9:10 PM a title's decoder opened and got no picture for 2 minutes 7 seconds, and the next title's start flooded the log with rejected subtitle lines. The link between the two is inferred; the first title's own lines were lost. 2,291 tests, 0 failed, 10 skipped; detekt clean; not run on the emulator or the box after the fix. Trade-off: such a subtitle picked in the player may not show. The box still runs 1.4.1. TV 1.6 re-merge not started: the build drive has about 11 GB free.
- **Parity:** the Silo ratings, watchlist and collections fixes should be checked against TV's own code in the next TV release; the season work is mouse and keyboard only.

Updated 2026-12-27, 8:02 AM PT: **1.23.8 is released** (8:01 AM PT, tag v1.23.8, built on GitHub from 07b2cb77; eight files). It fixes 1.23.7's three known issues: picking and browsing seasons with the mouse in Drive-in and Editorial.

- **In it:** a mouse-picked season settles when the mouse leaves (Drive-in strip, Editorial list); a click no longer shifts Drive-in's tubes under the mouse; a middle season number is no longer cut on long shows; Editorial's fast arrow keys after Enter no longer jump back; Up from the first season reaches the top bar on wide windows; seasons you scroll to after a pick stay put.
- **Checks:** three independent reviews (two said do not ship, each for a case where browsing after a pick was undone; both fixed; the third said ship); Core 11,949 passed, app 2,997 passed with 11 player-library tests skipped in the release run (all 3,008 passed in the fix run); season gates Drive-in 224/224 and 41/41, Editorial 252/252 and 38/38; a scan of the 1,689 added lines found no secret or personal data; the built files matched their `.sha256`, Defender found no threats in 8 files, the package check passed 154 of 154, and the published digests equal the checked files.
- **Known issues:** Drive-in: pick a season, move away, come back and scroll while its episodes still load, and the strip can move back. Editorial: the arrow keys' Down from the top bar does not return to the season list (Tab and a gamepad do; owner call whether to change).
- **Queued for the next fix release (third review's minors):** a click during a wheel glide can be read as a browse and leave a number cut; a scroll that merges into a glide is still undone; a leftover gap of up to a season's width after late episodes.
- **Not checked:** a real mouse, pen or finger (a test hook stands in), 150% scaling, high contrast, the light theme, a real gamepad, a screen reader, a real server; Cinematic and Classic were not rerun (unchanged).
- **TV 1.5.0 is built and waits for the owner's signature** (`wip/tv-15-remerge` b88f7d02: 1.4.2 plus For you on Silo, Undo keeping its place, Back while a library opens; 2,286 tests, 53 of 53 on the emulator in each of three themes; unsigned file in `_apk`). Not pushed.
- **Parity:** 1.23.8 is mouse-only season work with no TV counterpart.

Updated 2026-12-27, 1:02 AM PT: **Nixie for TV 1.4.2 is released** (1:00 AM PT, tag v1.4.2 on b0467107 of `nixie-tv`; signed by the owner; three files). Season and show are one press from an episode, Up next on Silo is fixed, and words no longer overlap in Drive-in.

- **Checks on the signed file:** the release checker passed every line (release key, version 1.4.2 / 1040299, ARM only, FFmpeg decoder, TMDB trailers on, 16 KB alignment); Defender found no threats; the published digests and the short link's download equal the `.sha256`. A scan of the 6,037 added lines found no secret or personal data.
- **Checked before:** 117 of 117 on-screen checks on the emulator in three themes, 2,162 tests, and Drive-in's pages and menus on the real box (12-25, nothing played).
- **Not checked:** Cinematic and Editorial on the real box; installing the update on the box (it offers itself when Nixie comes to the front).
- **Not in it:** the 1.5.1 work (For you, Undo in Continue watching). A 1.5.1 file was signed on 12-27 from its 12-22 branch, which lacks 1.4.2; it is not published. 1.5 to 1.7 are re-merged on top of 1.4.2 next.
- **In progress since 1:10 AM PT (local branches, nothing pushed):** desktop 1.23.8 (`wip/1238`: the season strip and list follow-ups the 1.23.7 review queued, plus its three known issues) and TV 1.5.0 (`wip/tv-15-remerge`: the 1.5 work re-merged on top of 1.4.2, to be signed by the owner).
- **Parity:** this TV release covers the season and Up next work; desktop 1.23.x's friend status and one-click Watch together have no TV match yet.

Updated 2026-12-26, 4:58 PM PT: **1.23.7 is released** (4:57 PM PT, tag v1.23.7, built on GitHub from f301d3df). Nine desktop releases since the entry below: 1.22.0, then 1.23.0 to 1.23.7. Each passed an independent review, the full tests, a hash check and a Defender scan before it went out.

- **1.22.0 (12-22, 12:20 PM PT):** better Collections, easier subtitles, safer sign-in away from home.
- **1.23.0 (12-23, 3:54 AM PT):** friends you can see online, Watch together in one click, a tidier Settings, less memory used.
- **1.23.1 (12-23, 11:05 AM PT):** Play starts without freezing the window, Drive-in has an Up next board in the player, Play on a show starts the episode that is really next, and the player no longer passes the sign-in on when a server redirects a video. Back keeps the keyboard where it was.
- **1.23.2 (12-23, 3:49 PM PT):** an episode resumed in its credits no longer jumps to the next one; Nixie hears the PC going to sleep and waking (it never did before); the log no longer holds play ids.
- **1.23.3 (12-24, 2:22 AM PT):** Up next is no longer empty on Silo profiles that mix next episodes into Continue watching (the owner: "why is up next always empty", then "do what's recommended"). Next episodes go to Up next; Continue watching keeps what is part-way through. This reverses 1.12.3's "match Silo".
- **1.23.4 (12-24, 3:16 PM PT):** the friend inbox comes back after sleep in more cases; Home on Silo says "Some of Home couldn't be loaded" again when one row fails; logs mask tokens and play ids in cut-off lines, escaped JSON and nested quotes.

- **1.23.5 (12-24, 6:13 PM PT):** memory. Measured cause: Windows' default heap kept memory Nixie had already freed; nothing was leaking. One manifest line asks for the newer heap: no growth with each page opened. On the real package, six 20-minute 4K HEVC 10-bit plays (three software-decoded, three with d3d11va): memory returned to its starting level after each play, and Nixie rested at 415 to 462 MB after a play against 520 to 529 MB on 1.23.4. No crash or hang. Software decoding is what every user runs (the backend sets it). The way back: 1.23.4 stays on the releases page.
- **The stalls seen in that run are explained (12-24 evening):** the 5:45 PM event was the PC's monitors switching off. With the monitors off a plain 10-minute play on 1.23.5 had no dropped frame, underrun or freeze. Three side-by-side pairs, 1.23.5 against 1.23.4 under the same load: dropped frames 13/12, 287/280 and 27/45; the 1.3 s and 1.7 s freezes never came back in 12 plays. Verdict: the same on both; the stalls came from the PC's load. **1.23.5 stays.** Watch item: all four audio underruns ever seen were on 1.23.5, at the two moments the PC had the least free memory, and 1.23.5 takes 8 to 14 times more page faults. The way back is prepared and unused. Side finding, both versions, Minor: after the monitor changes mid-play, the player keeps the old monitor's refresh rate and HDR state until the next play.
- **The first 1.23.5 build failed on GitHub** on a timing test (`ConnectionSpeedViewModelTests`, unrelated to the change); the second passed. `wip/1236-test-races` (tests only, 28 files) fixes that test and the other timing-flaky ones; it ships in 1.23.6. Left over: four wall-clock budget tests, one order dependency, one Watch together test.

**1.23.7 (12-26, 4:57 PM PT, the latest): 1.23.6's known issues, fixed.** Six fixes in two themes.

- **Editorial:** Up and Down leave the season list from its ends (gamepad and arrow keys); a season picked with a screen reader is scrolled into view; the first poster's focus ring is whole; in a narrow window Home's picture is no longer dimmed past its title; a clicked season line does not move under the mouse.
- **Drive-in:** the first and last season of a long show no longer show a cut number; the strip keeps the current season in view when a show gains a season; no gap is left after "SEASON" once all seasons fit.
- **Checks on f301d3df:** independent review (ship with conditions, both met); Core 11,915 passed, 0 failed; app 2,999 passed, 0 failed; fake server 322; on-screen gate in four themes (Classic 99/99, Cinematic 122/122, Editorial 220/220, Drive-in 188/188), Editorial rows 156/156; scan of 1,099 added lines, 0 real hits; package: three hashes match, Defender found no threats in 8 files, 154 package checks, 0 failed.
- **Known issues:** Editorial at 1400 px and wider: Up from the first season line stays there (Left and Tab leave). Drive-in: after a season is picked with the mouse the strip is not settled until the keyboard leaves it; a middle season can still show a cut number at some widths.
- **Not checked:** real mouse clicks, 150% scaling, high contrast, the light theme, a real gamepad, a screen reader itself, a real server.
- **Queued from the review:** a fast keyboard walk in Editorial's season list can be pulled back; the gate's seam check finds a line but not a step; Drive-in's keyboard-on-current-tube rule has no behavior test; let a mouse pick block only the pass right after it.
- **Night note:** a session restart stopped both fix agents minutes after they started (12-25, about 11:30 PM); they were resumed at 12:31 PM on 12-26.

**1.23.6 (12-25, 12:30 PM PT): words over pictures, in four themes.** After the TV overlap, the same hunt ran on desktop with fixtures that carry pictures, long titles and 14 seasons: 14 findings (7 Major, 7 Minor, no Blocker); the TV's framed-picture bug is not on desktop.

- **Fixed, 12 of 14:** Classic's top bar tabs over scrolled content (the bar's shade is lighter in Dark than first cut: 0.72); the current season always in view on the season strip; titles and details readable over light pictures in Drive-in, Cinematic and Editorial; Editorial's season list scrolls, with Up, Down, Home, End, Page Up and Page Down, and Tab leaves it in one step; the season list stays where it was after an episode is marked watched.
- **Pictures kept bright (the standing rule: really glassy):** three review rounds. Cinematic's film page at full width is exactly as bright as in 1.23.5. Drive-in's hero shade follows the words and fades out past them (right third of the picture 120 against 148 in 1.23.5; 98 as first cut). A bug from that reshaping, found by the reviewer reading the code before release: two pieces of code set the shade's colors; fixed so only its position moves.
- **The release build's timing-flaky tests are reliable** (tests only), including the one that failed the first 1.23.5 build.
- **Checks on the released tree:** Core 11,898 and app 2,970 tests, 0 failed; Drive-in overlap 141/141, page-leak and Back arrival pass; on the package from GitHub: hashes match, Defender clean on 8 files, 154 of 154 package checks. Overlap checks for Editorial (176/176), Cinematic (114/114) and Classic last ran before the final Drive-in-only change.
- **Known, not fixed:** Editorial's clipped focus ring; on a long show the first and last seasons can still show a cut number in Drive-in at some widths; in Editorial on a narrow window the D-pad does not leave the season list (same in 1.23.5) and the wordless part of Home's picture is dimmer; a screen-reader pick of an off-screen season may not scroll to it (unconfirmed).
- **Not checked:** 2K, 150% scaling, high-contrast mode, Light mode beyond Classic's bar, a real server.
- **Night of 12-25:** work stopped for 48 minutes when another app on the PC grew past 22 GB of memory; the built package then waited about 4.5 hours because a watch on the GitHub build failed unnoticed.
- **Product edges found by the test work, queued:** a stray "answered your invite" notice when an answer arrives more than 20 s late; no goodbye when a friend leaves during the Watch together handshake (the host waits 45 s); the connection check can begin one extra read in its last millisecond.

**Nixie for TV, 12-24 evening: both branches merged into `wip/tv-next` and walked on the owner's TV** (the owner: "tv is free"; a separate test copy, pages and menus only, nothing played). No TV release matches desktop 1.23.x yet.

- **Works on the box, three themes:** Up next fills on Silo; the card menu's "Go to Season N" lands on the season with the episode focused in under 2.5 s; the trail's Left, Right, Down and Back.
- **Found on the box (the owner: "really review all uiux choices", "review overlapping images and text"):** in Drive-in the billboard picture covers the episode page's title, metadata and description, and a long show title runs under it; "Go to show" lands with focus on the favorite heart; in Editorial the episode page once opened with focus on the show crumb, not Resume; the trail is small and its last crumb nearly invisible; Remove in the card menu is drawn like the focused button; empty badges after the quality badge.
- **Why no check saw the overlap:** the fake servers serve no pictures. Rule from now on: fixtures carry backdrops, and a check fails when text meets a framed picture. The same hunt runs on desktop, four themes (`wip/1236-overlap-hunt`).
- **Fixed since, on the emulator (`wip/tv-next`, version 1.4.2):** the overlap in Drive-in; first focus on Resume or Play on every page; one episode code everywhere ("S3 E4"); the card menu names the episode; a calmer resting Play; Home's top picture fitted above the first row; a clearer trail.
- **TV 1.4.2 was released 12-27, 1:00 AM PT (see the top).** Before that it waited for the owner's signing (`wip/tv-next`, c03f5207; steps in `briefs\123-social\RELEASE-1.4.2-OWNER-STEPS.md`). Final emulator round: 117 of 117 on-screen checks in three themes, 2,162 tests, review conditions met (the Undo fix, a resting Play that cannot be mistaken for an "on" Favorite, changelog touch-ups). **On the real box, 12-25, Drive-in, pages and menus only, nothing played:** Home's top picture fits above the first row; the card menu opens on Cancel with the episode code on its own line; the episode page has no overlap and opens on Resume; the trail goes to the season with that episode focused, Back returns; "Go to show" opens without overlap. Not walked on the box: Cinematic and Editorial (a second try at 11:14 PM was stopped unsent: the test copy held someone's paused episode). Open for the owner: keep or drop the episode page's "Go to show" button; "Go to show" lands on the season tab, not Resume; 1.5 to 1.7 branches are re-merged after 1.4.2.
- **Owner's rule, 12-24:** on the live server a test copy only opens pages and menus; it never plays or changes watch state.

The two source branches:

- **Up next on Silo** (`wip/tv-silo-upnext`): the same split as desktop 1.23.3, the rewatching switch, at most one more page read for Home and the launcher.
- **From an episode to its season and show** (`wip/tv-episode-trail`; the owner, 12-24: "tv needs better ways to get to the season from an episode and subsequently the whole show"): a trail on the episode page, Show › Season › Episode, each one press; "Go to Season 2" and "Go to show" in the card menu on Home and See all. The season is 2 presses away (no way before), the show 3 (4 to 5 before). The season opens with that episode focused.
- **Owed before a TV release:** the on-screen checks in three themes (the new trail check has never run), the version and changelog, the owner's signing, and the owner's "TV is free".

**Never checked by anyone:** a real sleep and wake (the sleep code runs on real PCs since 1.23.2); a real Silo server for 1.23.3's Up next; Watch together between two real PCs; a real server for 1.23.1's redirect fix; the full basics gate on 1.23.x.

**Queue (small):** a show page and a season page have no return-path check; five timing-sensitive tests fail now and then under load (each passes alone); the two logs still disagree on a few rare line shapes; the log masking knows no key named "password" (no line that logs one was found); up to five more requests for Home on a Silo profile with very many next episodes; a screen reader raises handle counts per page (a lead, not measured further); Pillow's `ImageMath` alert on GitHub (not used by Nixie, no fixed version yet).

**Open owner calls (none blocking):** drop "(Beta)" on Watch together; whether Join starts playback or opens the page; a Friends group in Settings; the 250 ms play-start limit; Up next's name and thumbnail in the other themes.

Updated 2026-12-22, 9:51 AM PT: **1.21.1 is released** (9:51 AM PT, tag v1.21.1, built on GitHub from 48632b89): fixes only, plus the scrolling track lists, the sign-in redirect check and Friends' age limit.

- **1.22, built and tested, not released:** stronger Collections (series found by title, This week repeats less, posters retried), subtitles on by language with C, one name for Subtitle timing, Silo asks for a profile's PIN again, ask first before a sign-in goes to an unencrypted home address on another network, accessibility names. Left for 1.22.1: 20 small things.
- **Open, for 1.22.1:** the player still sends its sign-in along when a server hands a video over to another address. A fix is in work for 1.22.1.
- **TV 1.5.1** (For you on Silo, with Undo and Back fixes) is in its last on-screen checks; **TV 1.6** is ready and goes with desktop 1.22.
- **Still open from 1.21.1's list:** a person's first row is cut at 900 x 600; several addresses together can fill a friend's inbox.

Updated 2026-12-21, 11:47 PM PT: **1.21.0 is released** (11:45 PM PT, tag v1.21.0, built on GitHub from c12350b8). Its package passed all 153 checks, and updating from 1.20.1 all of its own.

- **1.22, in work:** themes and categories on Silo servers that send no keywords (the first try matched everyday words and went back), fewer repeated rows, franchises without box sets, rows that stay put during a visit. Idea: poster addresses from Silo's list pages, 200 titles a request.

Updated 2026-12-21, 11:19 PM PT: **1.22 is about stronger Collections** (the owner: "use the logs to really strengthen our collections in the next release"). In progress.

- **From real use:** Nixie's own logs show which kinds of collection run short of titles, what drops them, how often rows repeat and how long they take. The five changes the numbers support best come first.
- **1.21.1 stays fixes only.**

Updated 2026-12-21, 10:18 PM PT: **1.21 is merged into one build on the owner's PC** (local branch `wip/rel-1.21`; not pushed, no version bump, not released).

- **New since the entries below:** the mini player in any size, kept at its edge and monitor; "Suggest to a friend" on Jellyfin's cards; Shuffle in mixed libraries.
- **Friends and Watch together:** a removed friend's invite asks first, a second window takes over the inbox, links clicked while Nixie starts are kept, the player says why a party ended, a damaged key file has a way back.
- **Silo settings:** each says where its value comes from, also a value set for one device; a pick is never lost. Checked on the real QA Silo, 10 of 10.
- **1.20.1's open Minors are fixed,** and so are the first PC bug hunt's ten findings.
- **Checked:** 10,240 Core tests pass; 2 failed (a test's made-up list name; a port in use) and pass after a fix and a rerun. 2,671 of 2,671 UI tests. Backend tests and the basics gate on this build are still running.
- **Queued for 1.21.1:** on monitors of different sizes the mini player can open on the other one; a person's first row is cut at 900 x 600; several addresses together can fill a friend's inbox.
- **Not checked:** two real PCs, a real router, a browser opening a link, Narrator by ear, 150% scaling.
- **TV:** 1.5 (For you on Silo) is built and has one focus fix left; its speed check and the friend inbox are built and in checks.

Updated 2026-12-21, 7:34 PM PT: **Subtitle tools are in the player** (for 1.21; no release, no tag). The engine merged at 1:36 PM now has its screen.

- **Sync by ear:** press "I hear it" and "I see it" on the same line, or pick the line just heard from the track's own text, on Silo and Jellyfin.
- **Drift:** two lines at least 10 minutes apart tell a plain delay from a file made for another frame rate (23.976, 24, 25). The backend then sets mpv's `sub-speed` once, and the subtitles hold to the end.
- **Search:** Jellyfin only, best match first. Silo shows "Not available on Silo".
- **Checked on GitHub's Windows runner:** the Core, UI and backend bridge tests, and Nixie itself off-screen in the four themes and on the fake Silo server: sync by a picked line, Reset, search, Esc, the keyboard.
- **Also fixed:** the Audio and subtitles menu cut off its size and delay Resets.
- **Not checked:** a real server, a real file that drifts, the basics gate on a PC. **TV pair: not built.**

Updated 2026-12-21, 6:44 PM PT: **Check speed and your Silo profile's settings are in Settings > Playback** (for 1.21; not released).

- **Check speed:** up to 12 seconds, then a suggested quality. Nothing changes until you press Use at home or Use away. Nixie knows of no speed route on Silo, so it reads small pictures again; a fast connection can read low, and the card says so.
- **Silo profile settings:** five of about 77, as four controls. Each says whether its value comes from this PC, the Silo profile or the default. Only "Save to Silo profile" writes to Silo, and the players now follow the result.
- **New: off-screen checks on GitHub.** The check `playback121` passed 19 of 19 in each of the four themes, dark, against the test server, with screenshots. Older tests that time work now run alone, so a busy runner no longer fails them.
- **Not checked:** a real server, a gamepad, Narrator by ear, 150% scaling.
- **Next:** the TV pair (the same source labels and speed check), not started; the subtitle tools' screen.

Updated 2026-12-21, 5:56 PM PT: **Shuffle, the release calendar and "On your other devices" have their screens** (for 1.21; no release, no tag). They use 1.17's three engines.

- **Shuffle:** in a show's and a season's menu, and in the toolbar of film and show libraries.
- **Calendar**, in the Account menu: 14 days back, 60 ahead, a season on one line. On Silo it shows films only, from the index on this PC.
- **On your other devices:** a Home row with Continue here, read every 30 seconds while Home is on screen. Jellyfin only.
- **Checked on GitHub's Windows runners, against the fake server:** 9,805 Core and 2,656 UI tests, and 24 of 24 checks of the running app in each of the four themes, dark. Light was looked at once, before two small fixes.
- **Not checked:** a real Jellyfin or Silo server, windows wider than 1024 px, the basics gate, Narrator.
- **Not built, for want of a documented Silo endpoint:** Silo's notifications, its calendar, its session list, and problem reports to the server's admins.
- **TV pair: not done.**

Updated 2026-12-21, 5:36 PM PT: **The friend inbox is in the app** (for 1.21; on `main`, not released; off until turned on).

- **Add by link:** opening a friend's link asks "Add Sam?" and shows their key. Enter is the no. The installer registers `nixie://`; the portable zip doesn't, so paste the link in Friends there.
- **Send and receive:** "Suggest to a friend" asks who gets it; Watch together has a Send. A suggestion shows in Home's "Suggested by friends" row by itself. A watch invite is filled in, never joined.
- **Off means off:** no key is made and nothing is contacted. Sleep and offline close the connection. The key is encrypted for the Windows account.
- **Checked on GitHub's Windows runner:** the Core and UI tests, the installer's build, and Nixie itself off-screen in the four themes against a relay on the same machine.
- **Not checked:** two real PCs, a real browser opening a link, a real sleep, Windows Sandbox's install and uninstall.
- **When 1.21 ships:** change the invite page (`site/public/f.html`), which says no Nixie opens these links yet. It goes online from `main`, so not before.
- **TV pair:** Nixie for TV needs the same (receive, Home row, add by code). Not started.

Updated 2026-12-21, 4:15 PM PT: **1.20.1 RELEASED** (tag v1.20.1 on 78c8208f; MSI, zip, sources, Seaglass MSI, 8 assets), the first release built on GitHub, with the owner's PC off (the owner: "just release without pc tests").

- **Fixed since the review below:** both open Majors. Leaving the mini player leaves nothing over the video; in a SyncPlay group on mpv your own pause, play and seek reach the group.
- **Checked on GitHub's Windows runner:** 9,775 Core, 2,655 UI and 722 backend bridge tests, and 152 of 152 package checks on the published files, off-screen against a test server.
- **Not run:** the basics gate, the upgrade test in Windows Sandbox, a Defender scan, all four themes, a real server, SyncPlay with two people.
- **Still open:** the Minors and the "Likely, not proven" list below, for the next fix release.
- **TV pair: not done.** No Nixie for TV release goes with 1.20.1 yet.
- **Next, on the PC:** the gate and the Sandbox upgrade test on the published files.

Updated 2026-12-21, 2:37 PM PT: **The friend inbox relay is online** (2:37 PM PT; the owner added the Workers permission and a `workers.dev` name). No release contacts it, so nothing changes for anybody yet.

- **Checked live with throwaway keys:** PUT, GET, DELETE, the websocket (a push arrived 202 ms after the PUT was sent) and four refusals (a copy, a changed body, no signature, another key).
- **Updates are by hand only.** A push to `main` tests it and never deploys it.
- **The address stays as it is** (the owner, 2:44 PM PT). The workflow's log hides the account's `workers.dev` name.
- **Not checked:** the free plan's counters, sockets across a deploy, Nixie itself against the live relay.

Updated 2026-12-21, 2:36 PM PT: **The Core tests pass on Linux, so cloud work can be checked** (tests and one internal seam in `TmdbToken`; nothing the app does changes; not run on Windows yet).

- **Before:** 75 failures, then the test host crashed and about 1,800 tests never ran. **Now:** the run ends. The last full one had 9,708 passes and 1 failure, a test that raced with its own index read; fixed, and it passes alone.
- **Skipped off Windows, each with its reason:** 49 test methods (DPAPI, Windows PowerShell, .NET Framework's compiler, named events and kernel32). The list is [CORE-TESTS-LINUX.md](CORE-TESTS-LINUX.md), and a test keeps it whole. On Windows they all still run.
- **Also fixed:** tests that shared static state or deleted a folder still being written, which could fail on Windows too. More such rare ones may be left on a busy container.

Updated 2026-12-21, 2:23 PM PT: **The relay is ready to go online; it needs one more token permission.** Its last blocking finding is fixed (2:14 PM). The first real run was refused by Cloudflare and created nothing: the token has Cloudflare Pages only. The owner adds **Workers Scripts: Edit** ([steps](../tools/friend-inbox/README.md)). After a deploy the workflow now checks the live relay with throwaway keys, and a dry run now notices a missing Workers permission.

Updated 2026-12-21, 2:14 PM PT: **Seven more findings of the security review fixed, the last Medium too** ([SECURITY-REVIEW.md](SECURITY-REVIEW.md); cloud tests only, no Windows build or run, nothing deployed).

- **Flood limits on the relay:** in one inbox, 40 packs a day from one sender and 60 from one address; 300 requests a minute from one address. A copied request is refused, friend sync's too. The relay no longer waits for a fix, but nothing uses it yet.
- **Friend inbox:** a suggestion that couldn't be saved is no longer lost, a bad id can't block later ones, and links have a key fingerprint for the "Add Sam?" dialog.
- **Watch together** (for the next desktop release): asks before joining somebody who isn't an added friend; the names shown can't be changed on the way.
- **Open: 4** (1 Low, 3 Info). The Low: several addresses together can still fill an inbox, or use up the free plan's day.
- **Next, on a Windows PC:** build and look at the new question in the Watch together window.

## 1.20.1: bugs found in 1.16.0 to 1.20.0

Updated 2026-12-21, 2:07 PM PT: **Reviewed by reading, fixed in Core** (cloud only). Released in 1.20.1, see the top.

**Fixed, with 21 tests that fail without the fixes:**

- **Watch together (Blocker):** a direct link never kept two players in step: the title was read before any item had loaded.
- **Watch together and SyncPlay (Blocker):** a friend's or group's command changed the player's controls from a background thread, which WinUI refuses.
- **Watch together:** a host who closes the player no longer holds the guest; the guest hears the host's speed; an answered invite isn't dropped mid-connection; late packets, the last party's clock and an open router port are gone.
- **Silo (Major):** a group left over from another server or user made Play do nothing; posters were blank in Collections' title rows, Tonight's pick, and Home's Suggested and extras rows.
- **Friends:** suggested titles were cut at 32 characters; a locked `social.json` could be overwritten; a dismissed suggestion could never come back; index cards had no "Suggest to a friend".
- **Home:** the TVmaze row left most shows out; Suggested and extras rows ignored watched and favorite changes, and an extras row could miss its settings.
- **Chapters:** the last episode's chapters could stay for the next one.
- **Release build:** the opt-in tests of the friend inbox and friend sync sat in a category the release build refuses. They are in `LiveTrending` now.

**Open (needs Windows, or a decision):**

- **Minor:** the first Esc or B in the mini player near an episode's end cancels a countdown you can't see. `ui/FluentFin/Views/VideoPlayerPage.xaml.cs:669` and `:748`.
- **Minor:** the player never says why a party ended. `ui/FluentFin/ViewModels/VideoPlayerViewModel.Watch.cs:109`.
- **Minor:** with Windows low on memory the trim repeats every 30 seconds; a lower limit can wait up to 10 minutes. `ui/FluentFin/Services/MemoryTrimmer.cs:117` and `:100`.
- **Minor:** a refusal from TVmaze, AniList or MDBList is never shown. `ui/FluentFin.Core/Outside/Extras.cs:231`.
- **Minor:** Jellyfin's library, search and Continue watching cards have no "Suggest to a friend": they don't ask for the shared ids. Time it at 25,000 titles first. `JellyfinClient_Items.cs:50`, `JellyfinClient_Search.cs:22`, `JellyfinClient_User.cs:44`.
- **Likely, not proven:** a snapped window isn't snapped after the mini player (`VideoPlayerPage.MiniPlayer.cs:104`, `:239`); a router that grants another port is ignored (`ui/FluentFin.Core/Social/MonoNatOpener.cs:36`); a code pasted with line breaks is cut (`ui/FluentFin.Plugins/Social/Views/FriendsPage.xaml:78`).
- **Decision:** the memory limit replaces cache sizes you set in `mpv.conf` (`backend/jellyfin_mpv_shim/player.py:4065`; documented). Default: keep it. Also, mpv's own back cache is 50 MiB, not the 150 in `memory_budget.py:32` and BRIDGE.md.

Nothing was found in the Journal's Undo, its S2 E4 rows or ratings.

Updated 2026-12-21, 2:18 PM PT: **The site is online: [nixie-app.pages.dev](https://nixie-app.pages.dev)** (2:17 PM PT; the owner added the two secrets, the dry run passed first).

- Home offers 1.20.0; What's new and Roadmap load too. The invite page and the four themes were not looked at live.
- **From now on** a push to `main` that changes `site/` updates it after its tests.
- **The relay is still offline,** waiting for the open Medium in [SECURITY-REVIEW.md](SECURITY-REVIEW.md).

Updated 2026-12-21, 2:04 PM PT: **Friend sync: the relay's next layer, engine built** (1.21 idea, off by default; nothing deployed, no Cloudflare account, no screens). The owner: go as far as the free plan allows, there are only two users.

- **Your own devices:** what you're watching and where you stopped, across servers (Silo and Jellyfin): "Resume at 43:10 from Laptop". Nothing is written to a server.
- **Friends, each one by choice:** online or away, or also what they're watching and where they are.
- **Shared watchlists:** both edit, offline too, and vote; a title everyone voted for is a match.
- **Watch together goes on when a direct link can't be made:** both sides move to a relayed, end-to-end encrypted socket by themselves.
- **The relay holds only sealed text,** in the same box as the inbox, and only from keys its owner let in, signed and sealed the way the security review below asks. Turning it off deletes it. It can still tell who writes to whom, and when someone is online.
- **Tests:** 31 Node (inbox and slots), 10 in Cloudflare's own runtime run locally, 36 new Core tests, and Nixie's client against the real Worker over loopback. Each of seven guards taken out fails its test.
- **Not built:** every screen and switch, key storage, PRIVACY.md's words, the TV pair. **Not checked:** Windows, Cloudflare's real network, real Silo data.

Updated 2026-12-21, 2:04 PM PT: **Friend inbox: adding a friend by link, engine built** (Core only: no dialog, no Windows UI run, nothing deployed).

- **One yes on each side:** open Sam's link, "Add Sam?", yes; Sam's Nixie asks "Add Bob?", yes, and both are friends. The notes between them are sealed like packs.
- **Safe with a shared link:** nobody is added without a yes, a second "Sam" is said to be someone else, at most 10 people can ask at once, and a replayed note does nothing.
- **Storage interface** for the inbox key and the list of friends. A key that can't be read is never replaced. The Windows (DPAPI) store is still to do.
- **Goes out at once** over the live inbox: two people went from link to friends to a delivered suggestion in well under a second, against the real Worker in Cloudflare's local runtime.
- **PRIVACY.md** describes the opt-in, marked as planned.
- **Next, on a Windows PC:** the dialog, the Settings switch, the DPAPI store, the installer's `nixie://` handler, the Home row; then the TV pair.

Updated 2026-12-21, 1:56 PM PT: **The deploy workflow puts up the site only.** The relay waits for the open Medium in [SECURITY-REVIEW.md](SECURITY-REVIEW.md) (anyone with a person's address can fill their box).

- **A push to `main` never deploys the relay.** It is still tested. By hand it needs its own box ticked, off by default.
- **The token needs less:** Cloudflare Pages: Edit only. Workers Scripts comes when the relay does.
- **Next:** the owner's five steps in `site/README.md`; the rate limit, then the relay.

Updated 2026-12-21, 1:53 PM PT: **Security review of the friend inbox and Direct link** ([SECURITY-REVIEW.md](SECURITY-REVIEW.md); cloud tests only, no Windows run, nothing deployed).

- **Fixed: 14** (5 Medium, 7 Low, 2 Info). Every Medium is in the friend inbox, which isn't deployed. 5 (3 Low, 2 Info) are in 1.20.0's Watch together and go out with the next desktop release.
- **Open: 10** (1 Medium, 5 Low, 4 Info). The Medium blocks deploying the relay: anyone with a person's address can fill their box. The default is Cloudflare rate limiting by IP address.
- **Changed before anyone uses it:** what a relay request signs, and how a pack is laid out. Friend sync and the TV pair must use the new ones.

Updated 2026-12-21, 1:49 PM PT: **The site and the friend inbox relay can be deployed from GitHub** (`.github/workflows/cloudflare.yml`); still nothing is online. The owner has a Cloudflare account now.

- **Runs** by hand (dry run on by default) or on a push to `main` that touches them. The tests come first, every time.
- **The first deploy is always by hand.** A push only updates what is already online; without the two secrets it only tests.
- **Token:** Cloudflare Pages: Edit and Workers Scripts: Edit, on one account. No D1, no database, no id to paste.
- **Tests:** 10 for the deploy rules, 17 site, 14 + 4 relay; actionlint clean. **Not checked:** a real token and Cloudflare's own answers.
- **Next, the owner:** the five steps in `site/README.md`.

Updated 2026-12-21, 1:44 PM PT: **Friend inbox: suggestions and watch invites arrive at once** (1.21, still off; nothing deployed, no Cloudflare account, no screens). The owner: there are only two users, so go as far as the free plan allows.

- **Push:** the relay keeps each person's box in its own SQLite-backed Durable Object, in place of D1, and sends a pack down the owner's websocket as it stores it. The relay still holds only sealed text, and every request, the socket's too, is signed.
- **When the socket is down:** Nixie reads the box at once, then every 30 seconds (it was every 30 minutes). Behind an open socket it still checks every 30 minutes.
- **Watch invites** and the answer to a direct one now travel sealed, like suggestions. An invite that ran out isn't delivered.
- **Room:** 16 KB a pack, so all 50 titles fit (about a dozen did); 200 packs a box; 120 writes an hour.
- **Fixed on the way:** the relay draft could not have started on Cloudflare (its entry file exported plain values); a 5xx from the relay threw away what was queued; a wait the relay asked for could be cut by a tenth.
- **Tests:** 14 Node, 4 in Cloudflare's own runtime run locally, 270 Core inbox and social tests, and Nixie's real socket against the real Worker over loopback. The revert check (no read when the socket drops) fails its test.
- **Not built:** the Settings switch, "Add Sam?", the Home row, the `nixie://` handler, key storage, starting and stopping with sleep, PRIVACY.md's words, the TV pair. **Not checked:** Cloudflare's real network and the free plan's counters.

Updated 2026-12-21, 1:42 PM PT: **1.16's Silo profile settings, engine built** (Core only: no Settings page, no Windows UI run, no real Silo asked).

- **Five settings** follow the profile: audio language, subtitle language, subtitle mode, forced subtitles, play the next episode. They use the routes and keys Nixie for TV already ships. Silo's other 72 or so aren't in either repository, so none was guessed.
- **What wins:** this PC's own choice, then the Silo profile's, then Nixie's default. A saved copy stands in when Silo can't be read.
- **An update keeps** what somebody chose on this PC; what nobody touched follows Silo.
- **Next:** wire it into Settings > Playback and the players on a Windows PC, then check it on the QA Silo.

Updated 2026-12-21, 1:42 PM PT: **Privacy policy, features and shortcuts brought up to 1.20.** PRIVACY.md now names what 1.19 and 1.20 can contact: TVmaze, AniList and MDBList, the direct link's STUN servers (Google and Cloudflare), your router, and what a Watch together friend sees. All of it is off until turned on or used. The friend inbox relay is left out on purpose: nothing is deployed and no release contacts it; its words go in when it ships.

Updated 2026-12-21, 1:42 PM PT: **The site's name is `nixie-app`** (`nixie-app.pages.dev`; a default the owner can change, not checked that it is free). Still not deployed.

Updated 2026-12-21, 1:41 PM PT: **The small site is built (`site/`), not deployed** (merged 1:42 PM; no Cloudflare account touched). Plain HTML, CSS and JavaScript for Cloudflare Pages, with no build step:

- **Download:** the newest installer, zip and SHA-256 from GitHub Releases, with a saved copy when GitHub is away.
- **What's new** and a **public roadmap** in short bullets.
- **Invite page (`/f#<code>`):** "Add Sam?", Open in Nixie (`nixie://friend?code=`), Copy code. The code stays in the browser; the page can't send a request from script. It also turns a 1.20 friend code into a link.
- **Four themes** (Drive-in, Cinematic, Editorial, Classic), each its own layout, in dark and light. Pages seen once open offline.

17 lint and unit tests and 13 browser checks pass; the browser checks also passed on Cloudflare's own local runtime (`wrangler pages dev`). **Open:** the installer doesn't register `nixie://` yet, so the page tells 1.20 users to copy the code; the deploy waits for the owner.

Updated 2026-12-21, 1:38 PM PT: **Docs matched to main.** The changelog has an Unreleased section for the six merges since 1.20.0 that add code or a design (the seventh was this roadmap's own fixes), README's feature list and What's next are current, and `docs/README.md` lists every document. Corrected here: 1.20.0 and 1.16.0 are published (2026-12-20, 2:37 PM and 10:41 AM PT), TV 1.4 is released, the memory limiter is shipped, and 1.20 and 1.21 have rows. The six entries below that were stamped in UTC now carry Pacific time from their commits.

Updated 2026-12-21, 1:35 PM PT: **1.16's Silo subtitle tools, engine built** (merged 1:36 PM; Core only: no player UI, no Windows UI run, no server asked).

- **Sync** (`SubtitleSync`): the delay from two presses (when a line is said, when it is shown) or from picking the line just heard. It is for the player's own subtitle delay (±30 s), so it works on Silo and Jellyfin alike; past 30 s it answers nothing rather than guess.
- **Timing** (`SubtitleSync.Fit`): two lines at least 10 minutes apart tell a plain delay from a file made for another frame rate (23.976, 24, 25), with the delay for any position. Another cut of the title is refused.
- **Lines** (`SubtitleCues`): reads SubRip and WebVTT, and lists the lines near a position.
- **Search** (`SubtitleSearch`): ranks results (this very file, the asked-for kind, people before machines, release name, frame rate, downloads). **Jellyfin only for now:** Silo's own search isn't in the repository's contract notes, so none was guessed and a Silo sign-in gets "not available", never "none found".
- 29 Core tests pass; the revert check (searching on Silo anyway) fails 1. **Not built:** the player's menu, reading a track's text from the server, sending a drifting file's delay as it plays, Silo's search and download, the TV pair.

Updated 2026-12-21, 1:19 PM PT: **Friend inbox, client core built** (merged 1:26 PM; idea still off: nothing deployed, no Cloudflare account, no WinUI). In `FluentFin.Core/Social/Inbox`: an Ed25519 inbox key and `NXI1-` address (the 1.19 friend code's P-256 key can't sign for the relay), packs sealed to one recipient (X25519 from the Ed25519 key, HKDF, AES-GCM, Brotli, sender-signed, cut to the relay's 4 KB by dropping titles from the end; unknown or forged senders dropped), request signing matching tools/friend-inbox/src/worker.js byte for byte (a golden signature made by node's WebCrypto), `nixie://friend?code=` and `https://<site>/f#<code>` parsing, an HTTP client for the three relay calls, and a poller with a 30-minute pace (10% spread), backoff to 6 hours, Retry-After honored, and outgoing packs sent together on the tick. 22 new Core tests pass (129 Social/pack tests and the Worker's 10 still pass); revert check: skipping the sender-signature check fails the forged-sender test. Adds BouncyCastle.Cryptography 2.6.2 (Ed25519 and X25519 are not in .NET's own library). **Not done:** Settings switch and "Add Sam?" dialog, the installer's `nixie://` handler, the Home row, storing the key and last pack id, PRIVACY.md wording, a test against real D1 and Workers, the TV pair. The relay's 4 KB limit is in characters, so packs carry about a dozen titles with all three ids.

Updated 2026-12-21, 1:19 PM PT: **1.17's Silo extras: three engines built, no screens yet** (merged 1:20 PM; Core only, no Windows UI run and no server asked). In `FluentFin.Core/WhatsNew`:

- **Shuffle** (`ShuffleOrder`): each title once, only the unwatched (all of them when every one is watched), and two episodes of one show never in a row while another show is left. A show alone is its episodes out of order.
- **Calendar** (`ReleaseCalendar`): films and episodes by day ("Today", "Tomorrow", "Friday", "Fri, Jan 8"), a season out at once as one line ("S1 E1–E8"). The release day stays the one the server wrote, so it never slips a day in the Americas.
- **On your other devices** (`OtherDevices`): one row per device, the user's own sessions only, never this PC's, none silent for over 16 minutes; "Paused at 12:34" and where Continue here starts. Its input is Jellyfin's session list.
- **Not built, for want of a documented Silo endpoint:** notifications (the events socket names a `notifications` channel, its messages are not in the repository's notes), Silo's calendar read, Silo's session list (`SiloClient` answers an empty one) and reporting a problem to the server's admins. Also open: every screen and button, and the TV pair.

60 tests pass; with the show-spreading taken out, 7 of the 20 shuffle tests fail. Still not scheduled for a release.

Updated 2026-12-21, 12:50 PM PT: **Friend inbox relay Worker draft written (tools/friend-inbox), not deployed.** Signed PUT/GET/DELETE, 4 KB packs, 50 per box, 20 writes an hour per sender, 30-day sweep; 10 Node tests pass against an in-memory D1 stand-in (real D1 untested). No Cloudflare account touched. Still needed: a throwaway-account measurement (the Nixie client core followed at 1:19 PM).

Updated 2026-12-21, 12:48 PM PT: **Friend inbox and link site: one-page design written (docs/FRIEND-INBOX.md), still nothing built or deployed.** Defaults taken: a free `pages.dev` address, opt-in wording that says the server sees which key wrote to which key, 30-minute poll (about 48,000 Worker requests a day per 1,000 users against the 100,000 free limit; arithmetic, not measured). No Cloudflare account touched.

Updated 2026-12-21, 12:28 PM PT: **1.16's connection-speed check, engine built** (merged 12:47 PM; no Windows UI run). `ConnectionSpeedCheck` (Core) times up to 4 bounded reads of what the signed-in server already serves, leaves the first out (it pays for connecting), takes the median of the rest, and suggests the highest quality cap at or under 70% of the rate (Original when the link beats every cap, the lowest cap when none fits, Auto when nothing was learned). Nothing is saved and no quality setting moves by itself. 23 Core tests pass; the revert check (keeping the first probe) fails 4 of them. **Not built:** the Settings button and result card, the probe's read of a real server resource (a Silo-native speed endpoint was not in the repository's contract notes, so none was guessed), and the TV pair. Profile settings and subtitle tools stay on the 1.16.x and 1.17 lines.

Updated 2026-12-21, 12:00 PM: **Roadmap corrections and the TV pairs for desktop 1.16 and 1.20.** (1) **TV 1.5 "For you on Silo" is built, not released:** it is on local `wip/tv15-foryou`, unpushed; the row now says so, and the line "shipped the same day" is gone. (2) **TV 1.4.1 is published** (v1.4.1, 2026-12-20, 8:25 AM PT); the 12-19 entry's "not yet signed or published" is superseded below. (3) **New TV rows, with a default for each** (see the table): TV 1.6 takes the Collections page, chapters and Journal Undo; the memory limit needs nothing on TV (already sized for a 2 GB box); the mini player, Friends, Watch together and the direct link do not fit a TV and stay desktop-only. The defaults stand until the owner overrides them.

Updated 2026-12-20, 5:40 PM: **Friends, streamlined, and a small free Cloudflare site and database (idea, the owner: "streamline the friends process", "think about hosting a small website on cloudflare", "or database"; nothing built).** (1) **Add a friend by link, not by pasted code:** "Copy my link" gives a short web link; the friend opens it, the page offers "Open in Nixie", Nixie shows "Add Sam?" and the add is mutual after one accept. (2) **A friend inbox on a free Cloudflare D1 database behind the relay's Worker:** suggestions and watch invites arrive in the friend's Home row on their own, as sealed packs only the friend can open; the server keeps no names, titles or accounts, only ciphertext addressed to a key hash, deleted after 30 days or when read; opt-in, off by default (it tells the server which key wrote to which key). (3) **A small static site on Cloudflare Pages (a free pages.dev address, no domain bought):** the download page, what's new, the roadmap, and the landing page for friend and watch invite links. (4) Free-plan fit is unmeasured: D1 free is 5 million reads and 100,000 writes a day; polling must be slow and batched. Needs 1.21's relay Worker deployed first, and a `nixie://` link handler in the installer. Owner decisions open: pages.dev address vs a bought domain, mailbox opt-in wording.

Updated 2026-12-20: **Nixie 1.20.0 released, one release for four streams** (published 2:37 PM PT, tag v1.20.0; the owner: everything ships together as 1.20.0; wip/rel-1.20 = 1.19's branch + wip/120-punch + main's 1.16.0; package built from a clean worktree and verified). It carries the memory limiter (1.17), the mini player and chapters (1.18), Friends and Watch together (1.19) and the hole-punched direct link (1.20). The separate 1.17, 1.18 and 1.19 versions are not published; their CHANGELOG sections stay below as history. The Silo extras planned for 1.17 (notifications, calendar, shuffle, On your other devices) are not in it.

Updated 2026-12-20: **Nixie 1.16.0 released** (published 10:41 AM PT, tag v1.16.0; wip/rel-1.16 merged to main, version bumped, package built from a clean worktree and verified). It carries the Collections page (Tonight's pick, rows of unwatched titles), Silo's Favorites kept whole, Home rows redrawn from their whole lists, Back from Details, 1.15.1's queued fixes, and the instant Remove server that also forgets that server's sorts and filters. Profile settings, subtitle tools and the connection check are not in it and stay on the 1.16.x and 1.17 lines. Next: 1.16.1 (fixes only).

Updated 2026-12-19, 6:20 PM: **Where everything stands.** (1) **Nixie for TV 1.4.0 is published** (v1.4.0, signed by the owner, on GitHub; "Still watching?" after 3 episodes or 2.5 hours, Silo's own seek previews, "Skip intro (0:45)", smoother Home and library on a 2 GB box). The QA gate passed 42 of 42 on the emulator in three themes. The emulator walk afterwards found two real bugs that 1.4.0 shipped with: on "Still watching?" the first OK only moved the focus and Back needed two presses, and the seek preview could cover the Skip pill. Both are fixed on `wip/tv141-fixes`; **TV 1.4.1** (fixes only, plus the gate's Play Store fix so Cinematic stops failing) was built on `wip/rel-tv-1.4.1` and **published 2026-12-20, 8:25 AM PT** (v1.4.1). Still unchecked: Silo seek previews on a real Silo server. (2) **Nixie 1.16 Silo, your way, with the Collections page** is on `wip/rel-1.16`: the review's three Majors are fixed (the "You keep going back to X" row hidden on Silo, Silo's Favorites kept whole on Home, Home rows redrawn from their whole lists), the first on-screen check found and fixed one more (Back from the pick's Details landed on a row card), and `tonight116` passes 32 of 32 and `week180` 20 of 20 in all four themes; 1.15's queued Minors (`wip/fix-115q`, 11 fixes) are merged in, so 1.16 carries them (the owner: "Merge, one release", 2026-12-19). Home now keeps one card per show, each title in one row, rows poster-first. Final-build checks (mouse-first Back, 1920 x 1080 at 150% DPI, `rows190`, `back`) are running; the late pick pushing Silo's collections down and a clipped heading are queued Minors. Open decision: the ranking weight for new titles (it ranks a title 11 months old below one 13 months old; fixing it breaks the 1.9 Acclaimed test). (3) **TV 1.5 For you** (`wip/tv15-foryou`): D-pad focus passes in three themes; not covered: See all, a profile with fewer than three taste clusters, a Jellyfin profile. (4) **1.17 memory limiter** (`wip/mem-limiter`, not started): measured on one synthetic 4K HEVC 10-bit file (no real 4K or Dolby Vision on this PC; GPU memory not measured): mpv is about 265 MB fixed plus its cache with hardware decode, 790 MB fixed with software decode; cap the forward cache at 150 MB, the back cache at a tenth of it (floor 15 MB, saves about 137 MB per player), keep a floor of 12 s; a frame preview costs about 0.25 s and 3.5 MB, and a second reader can stall the main stream on a tight link (62 Mbps shared: 2 stalls in 45 s), so previews run only with about 10 s buffered. (5) The memory guard (scheduled task "Nixie mem-guard", every 2 minutes) ends only our own idle build servers and an old emulator when free RAM is under 4 GB. Order: TV 1.4.1 sign and publish, then 1.16 with TV 1.5, then fixes-only 1.16.1, then 1.17.

Updated 2026-12-19: **1.15.1's fixes merged into 1.16** on wip/rel-1.16 (not released): the 12 commits of wip/fix-115q join the Collections work. Home's repeats now follow both rules: a show is one card (an episode counts as its show), a title is in one row of Home (Silo's rows first, the profile's own Favorites kept whole), a Made by Nixie row takes the titles with a poster first, and Watch tonight leaves the shows the hero, Up next and Continue watching hold.

Updated 2026-12-18, 5:15 PM: **Order of the next items** (the owner asked for the roadmap to be checked for usefulness and for an iterative process; x.y.1 releases carry fixes only, so the memory limiter moves to 1.17). 1. **TV 1.4** release candidate (built, 1.15's TV pair). 2. **1.16 Silo, your way** with the Collections page, paired with **TV 1.5**; then **1.16.1**, its fix release (fixes only). 3. **Real 4K mpv cache measurement** on a QA server, whenever one is up; it does not block 1.16. 4. **1.17** carries the memory limiter and mpv's cache cap (a Settings feature) beside Silo, what's new. Each step ends in something shippable, and each release's measurement or review decides the next.

Updated 2026-12-18, 4:55 PM: **Roadmap review.** **Nixie 1.15.1 is RELEASED** (tag v1.15.1 on 5a23401b, main, published 4:47 PM, 8 assets). **1.15.0 was never published on its own:** wip/rel-1.15 merged to main (a2890f4f) but only 1.15.1 was tagged, so 1.15.1 is the first release with seek-bar previews, "Still watching?" and the filled-in Report a problem, plus the Home fixes, the memory work and the next-episode fix. It was one combined release at the owner's "quick push 1.15.1", not the usual feature release then x.y.1 split. **TV owes the 1.15 pair:** TV 1.4 (wip/tv14-speed, 8 commits, and wip/tv14-parity, 15 commits including speed) is built and not merged or released; TV 1.5 (For you on Silo, wip/tv15-foryou, 7 commits) waits behind it, with its emulator focus check still to run. Open on wip branches, none merged: the Collections page (wip/116-collections-page, 6 commits, for 1.16) and the memory limiter prototype (wip/mem-limiter bdc9b4d4). wip/optimization-1151 is merged into main. Stale entries fixed in this pass: the 1.15 Player row (its shipped parts are 1.15), the Optimization row (stages 0 to 0c shipped; it now sits under 1.16), the 1.16 status, the missing 1.14, 1.15.0, 1.15.1, TV 1.3 and TV 1.4/1.5 rows, TV rows that still said built or planned, Fire TV's wait for the 8 Dec reset, and README's What's next.

Updated 2026-12-18, 2:50 PM: **Nixie 1.15.1 combined and released** on wip/rel-1.15.1, on top of 1.15.0, which main already held but never published (the owner: "quick push 1.15.1"). It holds the three Home fixes, the memory work (idle 451 to 233 MB at 25,000 titles; the idle player ends 90 s after a play; the backend starts at the first item page), and the next-episode keep-open fix. No Collections page and no other features. **TV needs no 1.15.1:** the Home rows, the mpv memory work and the keep-open change are desktop-only code with no TV counterpart; Nixie for TV stays on its 1.4 line.

Updated 2026-12-18, 12:10 PM: **Optimization stage 0c** (wip/optimization-rust, not merged): the next Play after the 90 s idle release is playing in 459 ms, against 336 to 600 ms for a warm or first play, so the default stays; Home's pictures cost 0 to 8 MB of its memory (a 1 x 1 picture test), so nothing to fix there. Rust stage 1 stays no-go.

Updated 2026-12-17, 11:58 AM: **Three Home fixes for 1.15.1, on wip/home-fix-1.15.1** (from the owner's Silo Home screenshot; not merged or released): Silo's Watch tonight shows each show once (an episode counts as its show) and leaves the shows the hero, Up next and Continue watching hold; a Made by Nixie row shows titles with a poster first (one without follows only to fill a row to 3); and the pictures of a row's cards past the first 12 are read behind the row on Silo, so no tile stays blank. The same fixes are on wip/home-posters-repeats for 1.16, where they join 1.16's one-title-per-screen rule.

Updated 2026-12-16: **Collections page top built** on wip/116-collections-page (not merged or released): Tonight's pick (Play, Details, Another) and three rows of unwatched titles to play (a "You keep going back to <show>" row first), new each day, above the collection tiles. Silo keeps no play counts, so there the show is picked by episodes watched and how lately. Updated 2026-12-15, 5:54 PM: **1.16 collections built** on wip/116-collections (not merged or released): newer titles rank a little higher (never brand-new ones), at most 30% of a row is over 25 years old (classics, decade, award and franchise rows aside), awards list newest first, and a title shows in one row of Home only. 8,981 Core tests pass; not yet checked on screen.

Older history (before 2026-12-18, 11:15 AM, back to 2026-11-22) is in [ROADMAP-ARCHIVE.md](ROADMAP-ARCHIVE.md).

**Rule from 2026-12-06, 9:55 PM: TV keeps pace with desktop** (the owner: "Let's also work on bringing the TV app to parity with the desktop app. Every desktop release should have a TV release. We should make them the same, basically."). Every desktop release ships with a TV release that carries the same features, as far as a TV and remote allow. A parity audit runs after the Tue 8 Dec reset: it lists what Nixie TV lacks next to desktop (features, settings, Silo extras, Collections, Journal, the logs and freeze watch, the fixes) and how each fits a remote. Each gap is then placed in the TV release paired with a desktop release. TV 1.1.1 and TV 1.2 are the first pairs (with 1.12.3 and 1.13). TV keeps its own version numbers (the owner, 9:59 PM: "Keep TV's own").

These are
the planned releases in order, with the backburner ideas placed where they fit. Version numbers past 1.6 are a guide.
**Sizes are calendar time at the measured pace** (below): several streams in parallel, each building in hours, plus a
fixed tail of about 2 to 2.5 hours per release (half a day before 2026-11-22). A date past today is an estimate, not a promise; usage, the 3 test slots
and the owner's own steps are the real limits.

| Release | Name | What | Status (estimate at the measured pace) |
|---|---|---|---|
| 1.4.0 | Consistency | The library layer for all four themes, plus the contrast floor and big libraries | **Released** 2026-11-20 |
| 1.4.1 | Continue Watching | Rewatched shows come back, Home updates as the player closes, faster season switching | **Released** 2026-11-20 |
| 1.5.0 | Search and updates | Better search and a responsive updater (both musts), plus the 1.4.0 follow-up fixes | **Released** 2026-11-21 |
| 1.5.1 | Fixes | The fix queue 1.5.0 left: the bug hunt's findings, the learned "Skip intro" at 0:00, small leftovers | **Released** 2026-11-21 |
| 1.6 | Collections | Favourite libraries in the top bar, tidy names, smart collections from the server's data, the Collection page, and theme polish (Drive-in's look on the shared pages, Editorial's list view), skipping repeated extras (its own stream), and the player's quality choice and playback stats (its own stream) | **Released** 2026-11-21, a day early (before its Sandbox upgrade test, at the owner's call; the test passed right after) |
| 1.6.1 | Fixes | Clears what 1.6's reviews and bug hunt queue up, and anything 1.5.1 didn't finish | **Released** 2026-11-22 00:16 (started 2026-11-21 18:10, 3 streams; its Sandbox upgrade test passed before publishing) |
| 1.7 | Discover | Trending, awards and finer genres from outside sources, opt-in | **Released** 2026-11-22 08:37 (https://github.com/mbustos27/nixie/releases/tag/v1.7.0; started 2026-11-21 19:40, 3 streams). The release carries Nixie's own TMDb key and the Trakt Production Client ID, never the repository; TMDb trending was checked live with it. Its Sandbox upgrade test ran right after publishing, at the owner's call, and passed (08:41-08:54) |
| 1.7.1 | Fixes | The library index on a big server: "Nixie is reading your libraries" took minutes on the owner's server (the owner, 2026-11-22: "figure out why and release 1.7.1 quick fix bc thats the whole thing"). The saved index shows at once and is read again behind it only when stale; a first read comes two pages of 1,000 at a time and shows its rows as it goes | **Released** 2026-11-22 15:27 (https://github.com/mbustos27/nixie/releases/tag/v1.7.1; 1 stream, a review, a bug hunt through a proxy slowing every request by 3-10 s, two re-reviews and three fix rounds). Measured on a test Jellyfin with 25,736 films, not yet on the owner's server. Its Sandbox upgrade test ran right after publishing, as 1.7.0's did, and passed (15:29-15:41); the owner's test copy is 1.7.1 now |
| 1.7.2 | Hotfix | "Couldn't load your collections" on the owner's server with 1.7.1 (their test copy, 2026-11-22 20:09): the saved index from 1.7.0 lists titles twice, a genre-mix builder (1.6 code) throws on a repeat, and 1.7.1 builds Made by Nixie inside the page's load, so the whole page failed. 1.7.0 met the same throw after its read and quietly showed no Made by Nixie. The fix: a saved index keeps each title once, no builder throws on a repeat, one failing builder can't take the page down, and the error card no longer sends the user to the server | **Released** 2026-11-22 21:21 (https://github.com/mbustos27/nixie/releases/tag/v1.7.2; started 20:15; a review found no Blocker or Major). The version is 1.7.2, not 1.7.1.1: Windows Installer ignores a fourth number. Its Sandbox upgrade test ran right after publishing and passed (21:23-21:36); the owner's test copy is 1.7.2 |
| 1.7.3 | Fixes | **Made by Nixie, fewer and better** (the owner: "too many, too generic"; "Yes, plan 1.7.3"): no directors, actors, studios, networks, decades, countries or genre pairs as collections; a title counted once across its libraries and copies; "Acclaimed, not seen yet" and "Under 90 minutes". The owner's answers ("Yes, all three"): the actors-and-directors pass stops, pins of those kinds go, the library preset strip keeps decades, genre mixes and countries. Plus the queued fixes: the rename's constants, Up next's count, the rows' 40 px jump, the reading line's total, the Collections page's arrival focus, Drive-in's logo crop, errors that blame the server only when it is the server's fault, "the server" wording everywhere, and the slow exit under load | **Released** 2026-11-23 02:44 (https://github.com/mbustos27/nixie/releases/tag/v1.7.3; started 2026-11-22 21:20, 5 streams, `briefs\173-plan.md`). The builders' Major, the bug hunt's two and the re-review's one were fixed before the build, with every Minor; the close crash (since 1.6.1) was found and fixed. Its Sandbox upgrade test ran right after publishing and passed (02:45-02:59) |
| 1.7.4 | Basics | A tester's four Majors: a Quick Connect sign-in forgotten at restart, a server's "…" opening its sign-in (Remove can't be pressed), the player's controls stuck almost invisible in a window after a size change, a season's episode row that can't scroll. Two Minors from the same screenshot: the top bar lighting "Home" on a season page, cast names running together. And what the desktop basics sweep finds (the owner: "Like test all basic functions"). Each fix brings its own permanent test. Also, if ready in time (else first in 1.7.5): **Back to a page you just left is instant** (the owner, 2026-11-23: "going back to the collection from a movie in the collection makes u wait for the collection to load again"): the page as it was (items, scroll, focus, Order and Hide watched) with no loading state, on every page, refreshing behind it only if needed | **Running** (three fix streams since 2026-11-22 23:00, merged in the integration; the basics sweep of 1.7.3 found four sign-in Majors (Sign out not sticking, automatic sign-in with one server and one user only, a failed start saying nothing, a refused password retried at every start) and the integration a close crash from Classic's or Cinematic's Home: all in 1.7.4). The integration stalled 03:48-08:05 when a session ended. **Released** 2026-11-23 23:13 (https://github.com/mbustos27/nixie/releases/tag/v1.7.4), after a pause for the owner's work; "Back is instant" moved to 1.7.5. Its Sandbox upgrade test ran right after publishing and passed (23:14-23:27) |
| 1.7.5 | Fixes and the basics gate | **Every remaining desktop fix** (the owner: "Fix all noticed issues and pointed out issues"): each Minor in KNOWN-ISSUES from 1.7.2's and 1.7.3's reviews and hunt, the slow lookup with many pinned collections, reading only what changed since the last read (BH-171 m5), and the error copy's last gaps. **The basics gate** (the owner: "Testing should catch these kinds of things"; rule 12): sign-in by each method across a restart, servers, every menu item pressed (nothing else may happen), page checks at real sizes (1280×720 to 2560×1392, 100% and 150% DPI, a live resize, four themes), the player's controls after each interruption, real-shaped fixtures. It fails the release build like any other gate | **Released** 25 Nov, 3:09 AM (https://github.com/mbustos27/nixie/releases/tag/v1.7.5), with "Back is instant" (the owner, 23 Nov). Eight streams from 8:14 AM on 24 Nov (two session restarts stopped them; both caught and resumed), each reviewed as it merged, a bug hunt, then the basics gate's first run on a release package: it found one app bug (a kept season page showing an episode's old progress after playback) and five faults in its own checks, all fixed before the final build. Its Sandbox upgrade test passed right after publishing (3:13–3:28 AM). The gate is required from 1.7.5 on |
| 1.8 | Collections, better | **Collections P1, its own release** (the owner, 2026-11-22: "Yes, with P1", then "Yes, on its own"): the lineup assembler, anchors with "Next in" and "More from", the weekly Spotlight, and titles with reason lines and award badges, on top of 1.7.3's fewer, better collections. Also **a reverse toggle for the sort** (the owner, 2026-11-23: "we should be able to reverse the direction of the sort in collections"): next to Order on the Collection page (collections, playlists and Made by Nixie) and on the Collections page's grid; it reverses whichever order is chosen, survives Back, Forward and R like Order and Hide watched, works in every theme, is reachable by keyboard and gamepad, and its Narrator name says the direction | **Released** 25 Nov, 8:21 AM (https://github.com/mbustos27/nixie/releases/tag/v1.8.0): the weekly lineup; Next in, More like and More from with the index's people step; the Spotlight and the reverse toggle; titles, reason lines and badges; a switch for each new kind. Home's first Made by Nixie row shows in about 1 s on a first start (11–15 s before). Four streams, each reviewed as it merged; the bug hunt's two Majors (This week losing the keyboard, the switches) and its memory fix (858 MB to 200 MB) went in before the build. The basics gate found no app bug. Also fixed: a start that ended because another copy was updating (since 1.5). Its Sandbox upgrade test passed right after publishing (8:22–8:36 AM). Next: 1.8.1, Back to Drive-in's Collections under load and the queued Minors |
| TV 1.0 | Google TV | A separate app based on Glacier (a local fork), with Nixie's three themes, and Continue watching published for third-party home screens (Google TV's own filters it) | **Released** 2026-11-25 2:25 PM as Nixie for TV 1.0.0 (https://github.com/mbustos27/nixie-tv/releases/tag/v1.0.0, a public repository; signed with the owner's release key, made that day). On the TV: `is.gd/nixietv` in Downloader, or the Downloader code `6673217`; both lead to `releases/latest/download/nixie-tv.apk`, which every full release attaches. Before it: built, reviewed and bug-hunted 2026-11-21; the owner's TV session that evening; two fix rounds timed on a real Jellyfin 12.4 with 25,736 films; Home as Continue watching then Up next, with Collections in the top bar; the TV basics gate (39 checks a theme, 117/117 on the box's build); the owner's re-check of build 10104 ("All good", 2026-11-25); the privacy scrub of shared logs; a one-commit public history on Glacier 0.10.1. 1.0.0 went onto the owner's box by adb beside the debug build at 2:37 PM; the owner skipped their own check after sign-in ("just publish"). 1.0.1 takes the short link in Settings › System |
| Repos | Both repositories alike | The owner, 2026-11-25 at about 2:54 PM: "Yes, fix both" (the work ran 2:56 to 3:30 PM): the desktop and TV repositories with the same community files, security settings, banner, screenshots and social preview | **Done** 2026-11-25 3:30 PM, except the owner's two social preview uploads. **Desktop** (`mbustos27/nixie`): secret scanning, private reporting, Dependabot alerts and a ruleset on main (no force pushes or deletion), turned on by the parent session; SECURITY, CONTRIBUTING, CODE_OF_CONDUCT, a pull request template, "A security problem" first in the issue chooser and a "Nixie for TV" README section (588f8932, 3:01 PM); community health 100%; the About text names the TV app. **TV** (`mbustos27/nixie-tv`): the banner, badges and "How it differs from Glacier" (#1, 3:07 PM) and the Fire TV install steps (#2, 3:10 PM), both merged by another session at the owner's asks; one line there corrected, since the Fire TV emulator checks (F0) haven't run (40dc7a98, 3:10 PM); the social preview, brand notes and the true server versions: Jellyfin 12.0 or newer, an older server marked "not supported" with Connect anyway (61ace61c, 3:12 PM); nine theme screenshots, public-domain films and art only (a5424569, 3:30 PM). C: was cleared the same afternoon for 1.8.1's gate: 21.1 GB free at 3:23 PM, 150.4 GB at 3:33 PM (finished worktrees and scratch copies). **Waiting on the owner:** Settings › General › Social preview on each repository, with its `docs\brand\social-preview.png` |
| 1.8.1 | Fixes | The queued desktop fixes (`briefs\181-plan.md`): Back to Drive-in's Collections under load, Back with a popup open, Editorial's library scroll, the film page's memory (BH-175-M2, a Major since 1.7.3), and the queued Minors | **Released** 2026-11-25 9:41 PM (https://github.com/mbustos27/nixie/releases/tag/v1.8.1; started 1:41 PM, 3 streams: back, mem, minors). Made by Nixie tuned on the owner's real library (picks by what was watched most recently, More like without started titles, "You watched 36 of 39 episodes", Christmas from a fixed 20 November, franchises of 3 or more films), Back to Collections at once, pages come back to by Back no longer holding 6 to 15 MB, Narrator's place in a Collection, one device across a quick reopen, no whole-library read on a mixed library. Its bug hunt found an old first-start settings race (Made by Nixie, Collections and the Movies and Shows tabs broken until a restart, 1 in 9 first starts): fixed in a hotfix before publishing. Gate 92 of 98 on the release package, no app bug (the 2560 monitor off; a Back cell slow only under load). Left for the next fix release: docs\KNOWN-ISSUES.md, "Nixie 1.8.1". Its Sandbox upgrade test passed right after publishing (9:50 to 10:04 PM, every check, the owner's OK for its window and for downloading 1.8.0's installer) |
| TV 1.0.1 | Fixes | What 1.0.0 left | **Released** 2026-11-28 2:31 PM (https://github.com/mbustos27/nixie-tv/releases/tag/v1.0.1, from `258744da`). The owner signed it at 2:22 PM with the release key (certificate db0f2377…), and the release checks passed. All three files' digests matched, and `is.gd/nixietv` and the Downloader code `6673217` lead to 1.0.1. CI's Android lint was red on one clock-code fallback that never runs on Android; the owner said "Publish", and 1.0.2 drops it. Before it: **built, waiting on the owner's signature** (2026-11-27): main pushed to `258744da` at 1:49 AM after its review fixes (detekt green), and the unsigned release APK made at 1:52 AM. Then the release checks, the tag `v1.0.1`, the 3 files and the two links (`is.gd/nixietv`, the Downloader code) checked. It brings the original file when a device refuses the playback, the refusal remembered for 24 hours, a link test, the install link, and 12- or 24-hour clocks. Before it, **queued:** the short link in Settings › System beside the source link; "Ends at" following the TV's 12- or 24-hour setting (it is always 24-hour now, found by the screenshots 2026-11-25); a basics-gate check for an older server's "not supported" and Connect anyway (no test covers it); `nixie-release` rebuilt in the main checkout before the release (its copy there is from 11-21). Fire TV's F0, the emulator checks, can ride with it |
| TV 1.0.2 | Fixes and Silo | Silo compatibility for TV, and what 1.0.1 left | **Released** 2026-11-29 11:23 AM (https://github.com/mbustos27/nixie-tv/releases/tag/v1.0.2, from `cab925b5`, CI green). The owner signed it at 11:22 AM with the release key (certificate db0f2377…). All three files' digests matched, and `is.gd/nixietv` and the Downloader code `6673217` lead to 1.0.2. It brings: typing a Silo server's own address signs in, with a code on the TV, a password, and profiles with PINs (native Silo 2a); Silo's page cap no longer loses every second thousand of a big library; wait words for a busy server; refusals said plainly; older Silo's 10.12.0 accepted; CI's lint green again; a build-only library updated for a security alert |
| TV 1.0.3 | Trailers and fixes | Nixie's own trailer lookup, and why the in-app update missed 1.0.1 | **Released** 2026-12-01 1:36 PM (https://github.com/mbustos27/nixie-tv/releases/tag/v1.0.3; signed by the owner at 1:24 PM; APK from `ae18d813`, tag `487e17a5` with CI green; 3 digests matched; `is.gd/nixietv` and code `6673217` lead to it). It brings: TMDB trailers on a press (on by default, its own switch), the update check again on return after 6 hours (the box never got 1.0.1 because the check ran once per process), Watch Next row counts in the log (the empty row didn't reproduce on the emulator). Before it: **Decided** 2026-11-29, 11:46 AM (the owner: "did tv lose trailers?", then "Yes, add it"), after the Monday 1 December reset. TV didn't lose trailers; it only ever showed the server's (YouTube `RemoteTrailers` and local trailers). Silo lists them only from its own catalog's videos, so a thin catalog shows none. **The lookup:** when the server lists no trailer, Nixie asks TMDb by the title's TMDb id (`/movie/{id}/videos` or `/tv/{id}/videos`): YouTube, a Trailer or else a Teaser, official first, in the app's language then English, cached per title, with TMDb credited. The server's trailers stay first. **Privacy, decided:** look up only when Trailer is pressed. The button shows whenever a TMDb id exists, an honest "No trailer found" otherwise, and nothing goes to TMDb on a page draw (as TV-S9 keeps YouTube from learning anything before the press); no prefetch setting in the first cut. **Key:** TV gets a TMDb token at build time from an environment variable, never in the repo, checked by length and prefix only. **Tests:** the local Silo QA server (no trailers: the fallback) and the Jellyfin QA server with `RemoteTrailers` (the server's list wins); never the owner's server. **Also:** the owner's box stayed on 1.0.0 and never took 1.0.1 through the in-app update (1.0.2 was installed over it by adb on 2026-11-29). Read its log read-only to see why **On by default, decided 2026-12-01** (the owner: "Keep it on"): the lookup only runs on a Trailer press for a title the server lists no trailer for, so it is on by default on desktop (its own switch in Settings > Playback) and TV; README and PRIVACY name it as the one exception to "online lookups stay off until you turn them on". |
| Silo | Silo compatibility | Nixie for Windows and for TV working well with Silo servers through Silo's Jellyfin-compatible API (`briefs\silo-plan.md`) | **Planned** 2026-11-28 (the owner: "lets get silo compat"). Silo emulates Jellyfin 12.1 as a supported subset: no `/Playlists`, no Tags filter, a 1,000-row page cap, a rate limiter answering 429 with `Retry-After`, `PlaybackUnavailable` when nothing fits, Quick Connect supported. Steps: a local Silo QA server (WSL 2 and Docker Engine on F:, bound to 127.0.0.1, the QA media read-only; about 1.8 GB of downloads, waiting on the owner's yes, and Virtual Machine Platform needs a restart); a compat sweep of desktop (harness and basics gate) and TV (the emulator) before the Monday 1 December reset, with a gap report marking each area works, degraded or broken; then fixes and a "silo" fake-server profile in the release gate in desktop 1.9.1 and TV 1.0.2; Silo's own extras (Similar, recommendations, markers) only on a detected Silo server, in a feature release; a referential README line ("with Silo servers through Silo's Jellyfin-compatible API", no logo) once it works. About 18 to 33 agent-hours. **Phase 2, native Silo** (planned 2026-11-28, 1:18 PM, `briefs\silo-plan.md`). The owner's server admin's flyers say their provider is moving every account to Silo, at a new address that Jellyfin apps don't reach, with Jellyfin apps kept only "as a last resort" at the old addresses. The owner's try of the new address in b4 got the generic error; 1.9.1 now says plainly that it's Silo's own address. **2a**: typing a Silo address works. Nixie recognises it with one public request, signs in natively (password or a device code), asks Silo's `compat/connect-info` where Jellyfin apps go, and signs in there by Quick Connect approved natively. Desktop 8–12 and TV 6–9 agent-hours; recommended in 1.9.1 and TV 1.0.2 right after the Monday reset. **2b**: Silo's markers, recommendations, Similar, collections and watchlist beside the Jellyfin path, as a feature release (desktop 20–30, TV 15–20). **2c**: fully native, only if the Jellyfin layer goes away (desktop 120–180, TV 80–120). Moonfin (GPL-3.0) is a reference for ideas only. Tested on the local QA server only. **The owner: "just do it now"** (2026-11-28): 2a started at 1:37 PM in 1.9.1 (`wip/191-native`), desktop first, then TV 1.0.2. 2b is "1.10 Silo" (its row). The local QA server now stays up by itself: WSL's idle shutdown is off. It hands out its Jellyfin address and has a PIN profile for these tests |
| 1.9.1 | Fixes | 1.9.0's fix release: Silo compatibility's safe fixes, and each category's own order | **Released** 2026-12-01 5:54 PM (https://github.com/mbustos27/nixie/releases/tag/v1.9.1; `0c229075`, tag `v1.9.1`). It was held before its tag for reruns of the gate's misses, which found a This week regression (the new order triggered a row `Move` the repeater doesn't follow). That was fixed and reviewed twice, and the gate gained `focus180-shifted`. Gate 110 of 114 with no app bug, Defender clean, all 8 digests matched. The Sandbox upgrade test from 1.9.0 passed every check (5:55 to 6:09 PM), including 1.9.0's own Restart to update saying "Updated". Before it: **Started** 2026-11-28. **Silo** (the owner: "do what we can", then "Yes, install it"): contract audits of desktop and TV (`briefs\silo\audit-desktop.md`, `audit-tv.md`); a "silo" profile in the fake servers; desktop fixes on `wip/191-silo` (box sets and long series read past a 1,000-row page, the index waits out a busy server's `Retry-After` instead of halving pages, the backend waits too, sign-in words for a locked name or a busy server, Quick Connect stops on 404 and waits out 429, PlaybackUnavailable and NoCompatibleStream said plainly, Save as playlist says the server has no playlists and the offer goes, the own player plays the version the server lists, short index pages read on); TV fixes on `wip/tv102-silo` for TV 1.0.2 (the whole-list read lost every second thousand at Silo's cap, three reads cut to 24 rows, Retry-After, PlaybackUnavailable, the file's own source id, 10.12.0 accepted). The local Silo QA server is up (WSL 2 and Docker Engine on F:, 127.0.0.1 only, Silo pinned by digest; 7 films, 2 series and 11 episodes); the live sweep is running. **Each category's own order** (the owner, 2026-11-28 about 4 AM: "the categories themselves shouldnt be alphabetical they need to be individually sorted"): in 1.9.0 every Made by Nixie collection except More like, More from, Spotlight, Trending (their list order) and franchises (release order) opens A to Z. 1.9.1: categories by fit × quality; decades, networks, genres, Acclaimed and holidays by quality; each with unwatched first and started or finished titles last; More like by closeness; A to Z still in the Order menu with the reverse toggle, kept across Back, each collection's default its own (`wip/191-order`). Both go into the owner's next test build (b4). No release before the owner's go. **Progress, 2026-11-28 morning:** **Order:** done, reviewed and fixed. R keeps a collection's order together with its direction; holidays' tiles match their pages; "Best for you" ranks by likeness to what they watched lately × quality; Unfinished series stays most recently left first; a show's watch state copes with Silo's counts. **Silo:** reviewed twice and fixed. On real Jellyfin only a refusal that names its reason reads as nothing to play, and a 401 still ends the session; waits happen only with `Retry-After`; gap reads only for a cap-shaped page. **Live sweeps on the local Silo:** desktop and TV work for Quick Connect sign-in, Home, libraries, playback with progress and stop reports, and resume. Silo ignores `MinDateLastSaved`, so R costs 16 requests and 13 KB there, which is bounded. `/Users/Me` answers, `/Playlists` is 404, and Silo is detected by its `/silo/` paths. TV needed no further change. **b4:** built at 6:15 AM from `wip/rel-1.9.1` (`e7616b5a`), Defender clean, beside b3 on the same data copy. **What's left before 1.9.1's release** is in `briefs\191-todo.md`: two Minors from the re-review, the black player page when nothing can play (real Jellyfin too), a temporary-password message, live checks not yet run. They're after the Monday reset |
| 1.9 | Collections 2 | Netflix-style categories: named micro-genres like "Gritty 1970s Crime Dramas" or "Hong Kong Action Movies" in place of Franchise, Keyword and Highly rated, chosen for the viewer (`briefs\collections2-plan.md`) | **Released** 2026-11-27 6:16 PM (https://github.com/mbustos27/nixie/releases/tag/v1.9.0; `93de2611`, tag `v1.9.0`). The Sandbox upgrade test from 1.8.1 passed every check (6:16 to 6:30 PM), including 1.8.1's own Restart to update saying "Updated". Next: 1.10 Player and 1.11 Social, both on hold; taste clusters (R4) after the weekly usage reset (Monday 2026-11-30) if the owner wants them. Before it: **Approved** (the owner, 2026-11-25, after the 4:27 PM plan: "yes do that", to the plan as recommended): step 1 for films and shows is 1.9; keyword collections become the categories' parents (provisional until the owner reviews the names); one Categories row of about 12 on the Collections page, up to 2 in This week, Home unchanged; the step 2 local-model pilot after step 1, off by default; no online AI ever sees the library; a note to TMDb about its AI terms, drafted for the owner to send. **The owner reviews the list of category names before it ships.** Folded in from the 2026-11-25 review: the Franchises row ordered by relevance, a Spotlight weighted by taste, very new titles and concert films scored more cautiously, and a Thanksgiving row. **Started at 4:34 PM** (`briefs\190-plan.md`): the catalogue (about 400 drafted, the best 200 to 300 kept, a names list for the owner) and the matcher, new files only and no harness slots until 1.8.1 ships; wiring, lineup, UI and the shows' text pass after it. About 34 to 52 agent-hours, 1.5 to 2 days with 3 streams. **The catalogue and the matcher are done** (300 categories of 447 drafted, 194 films and 106 shows; the matcher runs 300 rules in about 5 ms after a 35 ms build), and the owner's review page for the names is up. **Phase 2 started at 10:08 PM**, after 1.8.1 shipped: four streams (wire, lineup, text for the shows' summaries, ui), not waiting for the names review. **Names: shipped as drafted** (the owner, 2026-11-26 shortly before 9:40 PM: "Ship as drafted"): the 300 names as they are in the catalogue; renames and drops can come in 1.9.1 or later, and the review page stays up. The summary word lists were tightened after their review (no category renamed). Resumed 2026-11-26 at 9:23 PM after a shutdown at about 1 AM; the four streams' review fixes are done, ui's last gate runs finishing, then the merged review, a bug hunt and the offline run on the owner's library, and straight on to the release. **The owner's test copy** (the owner, 9:47 PM: "if we have a test build close current nixie and open the 1.9"): 1.9 as built at 5d30aeef, opened at 9:53 PM on a copy of their data, their 1.8.1 closed normally. Their first note (9:56 PM): "already i dont think the categories should be alphabetical": Categories' See all opens in the lineup's "For you" order (fit to what they watch × quality), A to Z still a choice, sent to the ui stream; landed in `384e8fdb` and in the second test build (b2, opened by the owner at 11:03 PM). All of 1.9 merged at 10:24 PM (`a278808a`). The pre-release checks: the integrated review (merges clean; the week saved before the summary pass covered the shows), the bug hunt (show categories ranked below films for lack of critics' ratings; the same week-save), and the offline run on the owner's current library (about 152,800 films and 37,700 shows with thin metadata: 20 of the 87 shows they played land in a shown category, at least 27 after the fixes). A fix stream started at 10:46 PM. **Two more from the owner's test copy:** "scrolling the collections page takes a longgg time" (a release blocker: a stream measuring wheel distance against frame time at 190,000 titles, with a timed full-scroll gate check, started at 11:05 PM), and, shortly after 11 PM, "we need some way to like sort by rating of the category or like popularity or something": Categories' See all gets For you, Top rated (the titles' community ratings, smoothed by size), Most titles (no honest popularity exists for an account that isn't the server's admin) and A to Z, started at 11:06 PM. Both go into a third test build (b3) and the release. **Then the owner: "and i feel like the long list of categories isnt very useful", "do a full critical review".** An independent review (`briefs\collections2-critical-review.md`) found it half useful: the 12-tile row works (7 of 12 point at shows they watch), but See all is a long list of filters, and its "For you" is mostly the weekly draw because the quality score is flat on this library. **The owner: "hold for the rebuild". 1.9 is held** for a "because you watched" rebuild inside 1.9 (`briefs\190-plan.md` Phase 3, written at 11:31 PM): one More like per show played in the last 30 days, category reasons that name the played shows inside, filter-only categories kept out of the row without 2 or more played shows, and the Spotlight from their taste; taste clusters from their 87 played shows as a stretch. The bar is the offline run on their library: clearly more than 27 of the 87 shows they played in a shown category, aiming for 45. Kept: See all showing only the categories their history supports, plus the explore pick, without the draw; fixes A–I; the scroll fix; For you and A to Z. The Top rated and Most titles sorts stay out unless Top rated is made fair per kind. **The rebuild** (2026-11-27, merged by 4:01 AM): More like rows for what they watched in the last 30 days (3 episodes or a finish), reasons that name the played titles inside, filter-only categories out of the row without 2 or more played titles, up to 6 taste categories carried week to week, and the Spotlight from the nearest by likeness. Reviewed, and its Blocker, Major and Minors fixed (test data anonymised). The offline run on the owner's library: 31 of the 87 shows they played in a shown category (20 in 1.8), short of the 45 aimed for; the most the made categories allow there is 33, so the rest needs clusters or catalogue reach (KNOWN-ISSUES, 1.9's Left). The owner was asked (via the parent, 1:28 AM) whether clusters go in now or after Monday's reset. **Also in 1.9:** the scroll fix (a full step per wheel notch at any speed, Page Down; a timed release check, 33 of 33 in every theme) and the library index fix, asked for by the parent at 1:32 AM because of server load (a whole read at most once a day per server and user, deltas otherwise, played marks and favourites at the start and on R: 13 requests and 163 KB where it made about 200 and 329 MB on 190,000 titles). A third test build (b3) for the owner at 2:13 AM. **The owner, 2026-11-27 at about 3:55 PM: "Ship 1.9".** Built at 4:08 PM (Core 6,329 and UI 1,896 tests passed); the basics gate 99 of 110 jobs with no app bug among the misses; Defender clean; published at 6:16 PM with all 8 files' digests matched |
| 1.10 | Silo | Silo's own features built into what Nixie already has (native Silo 2b, `briefs\silo-plan.md` "Phase 2b"), only on a server detected as Silo, through the native session from 1.9.1's 2a | **Released** 2026-12-01 9:47 PM (https://github.com/mbustos27/nixie/releases/tag/v1.10.0; `547dfca4`, tag `v1.10.0`). The gate: 118 of 124 jobs, all 10 new Silo checks passing; on their own rerun, the misses were Back's known timing under load (3 pages, as in 1.9.1), and 1.7.3's Drive-in crash in a scroll stress; the Editorial scroll check passed in all four themes. Its Sandbox upgrade test from 1.9.1 passed (9:47 to 10:02 PM, all 3 legs, with 1.9.1's own Restart to update bringing 1.10.0 and "Updated"). **1.10.1** follows with the Silo sign-in's words (no "Jellyfin address" on the Silo path), already reviewed. **Scope set 2026-12-01** (the owner, asked "Ship 1.10 with the first three parts, or wait for B2–B5?": "Ship first three soon"): 1.10 ships **B0** (the kept Silo session), **B1** (Silo's catalog in the index) and **B11** (Nixie's own TMDb trailer lookup), as merged on `wip/rel-1.10` (Core 6,535, UI 1,998). Its release run follows 1.9.1's publish, with 1.9.1's row fix merged in. The owner's test copy "Nixie 1.10 b1 test" comes from the release candidate. B2–B10 and the TV halves of B0 and B1 move to **1.11 "Silo 2"**. Before that: **Decided** 2026-11-28 (the owner: "ya we want to be able to use those silo features", "and expand upon them", "based on all the work we've done"). Each item says which Nixie part it strengthens and whether it mirrors or expands. **B0** the kept native session (desktop 6–8 agent-hours, TV 5–6). **B1** Silo's native metadata in the index: keywords, TMDb ids, critics' and audience ratings, box sets; this lifts Collections 2's thin-metadata ceiling (31 of 87), the flat quality score and Franchises (12–18, TV 4–6). **B2** recommendations and Similar as candidates that Nixie re-ranks, with its reasons, freshness and per-category order; Silo's taste clusters become the cluster rows (14–20, TV 6–9). **B3** markers combined with Nixie's own skip learning (8–12, TV 6–8). **B4** ratings in the Journal, the taste and a My rating sort (5–7, TV 3–4). **B5** collections, with Save as a Silo collection in place of playlists (8–10, TV 4–6). **B6** watchlist; **B7** seasonal picks for the empty holiday rows; **B8** home dismissals; **B9** profiles with "Who's watching", TV first; **B10** native realtime. B0–B5: about 53–75 desktop and 28–39 TV; all of it 73–103 and 46–61. Starts after the Monday 1 December 5 AM reset, once 2a is done, B0–B1 first. The bar: mechanics live on the local Silo QA server; scale on the fake server's silo-native profile at 190,000 titles; on a copy of the owner's own index, with their OK, clearly past 31 of 87, aiming for 45. **B11 (added 2026-11-29, the owner: "Yes, add it"): Nixie's own trailer lookup** on desktop, the same as TV 1.0.3's (TMDb by id when the server lists none, looked up only on the Trailer press, the server's trailers first; desktop already has its TMDb token). Silo's own trailer refresh can join it once B0 is in **On by default, decided 2026-12-01** (the owner: "Keep it on"): the lookup only runs on a Trailer press for a title the server lists no trailer for, so it is on by default on desktop (its own switch in Settings > Playback) and TV; README and PRIVACY name it as the one exception to "online lookups stay off until you turn them on". |
| 1.10.1 | Fixes | The Silo sign-in's words: no "Jellyfin address" or "Choose a Jellyfin server" on the way to Silo (the owner, testing 1.10's release candidate: "why are we still connecting to a jellyfin address") | **Released** 2026-12-02 12:10 AM (https://github.com/mbustos27/nixie/releases/tag/v1.10.1; `fc10b2db`, tag `v1.10.1`). Reviewed and fixed (a doubled heading, untested progress lines, a "jellyfin" example address); a test checks every word the Silo path can show. The gate: 120 of 124 (Back's known timing on 3 pages; one Drive-in item-buttons job under load passed 48 of 48 on its own). Its Sandbox upgrade test from 1.10.0 passed (12:11 to 12:27 AM, all 3 legs, "Updated") |
| 1.11 | Silo, fully native | **Nixie works at a Silo server's own address alone, with no Jellyfin address** (the plan's 2c): sign-in, profiles, catalog, libraries and paging, images, playback negotiation and streams (the app negotiates; the player backend reaches Silo only through the app), subtitles, progress and realtime, all on Silo's own API, about 50 of its ~600 operations. Real Jellyfin is untouched. From "Silo 2" (`briefs\silo-plan.md` "Phase 2b"): B2 and B3 ride along (built), and B8 dismissals, B9 profiles and B10 realtime are part of the native path; B4 ratings, B5 Save as a Silo collection, B6 watchlist and B7 seasonal picks wait until after the core (about 15–20 agent-hours; the owner can pull them in). Nixie for TV goes native in its own release, **TV 1.1**, after desktop's core | **Released** 2026-12-03 11:40 PM (https://github.com/mbustos27/nixie/releases/tag/v1.11.0; `3fedc315`, tag `v1.11.0`). Ten streams, each reviewed and fixed; on a Silo server no request reaches Silo's Jellyfin layer (every Silo gate check counts zero). The owner's test builds: b1 opened 2026-12-02 11:36 AM (it found that typing a Silo address could fail to open Silo's sign-in; fixed in b2 with a new gate check), b2 (the release candidate) opened 2026-12-03 9:05 PM. The gate: 133 of 144 jobs with 22 new Silo checks; the misses were the 2560 monitor being unavailable (8 row checks), a menus and a Back check that passed when rerun (the Back run hit the rare close crash known since 1.6), and the audio and quality check, which passed 17 of 17 on the gate's own build. Its Sandbox upgrade test from 1.10.1 passed (11:40 to 11:54 PM, all 3 legs, "Updated"). Two overnight stops (the PC shut down from the Start menu on 12-02 at 12:36 AM and 11:57 AM) moved the release from the planned 3 December morning to that night. **Sped up 2026-12-01, 11:45 PM** (the owner: "speed this up"): every stream now runs at once against the setup's contracts and the fake server (sign-in, catalog, playback, bridge, index, Home, live updates, images), with reviews alongside; the owner's test build "Nixie 1.11 b1 test" opens early, as soon as sign-in, Home, browse and play work together on native Silo (without Made by Nixie and live updates), aiming at **Wednesday 2 December, morning**; the release candidate becomes b2, and the release aims at **Thursday 3 December** (late Wednesday if the test build needs nothing). The setup found that Silo's Jellyfin-layer ids are computed from its native ids (42 of 42 on the QA server), so the owner's index, Journal, learned skips and saved collections carry over with no remap. **Approved and started 2026-12-01, 7:57 PM** (the owner, asked "Start 1.11 on this plan, or add the four extras (ratings, Silo collections, watchlist, seasonal rows) to it as well?": "Start it". So the plan runs as planned below, and B4–B7 stay after the core for the owner to pull in later; TV 1.1 follows as its own release). **Decided 2026-12-01, evening** (the owner, asked "Plan fully native Silo, with no Jellyfin address, after 1.11?": "it should be the entire point of 1.11", "i was under the impression that would be the point of 1.10"). 1.10 ships as built (Silo's features alongside its Jellyfin address); 1.11's point is native Silo. B2 (recommendations) and B3 (markers), already built on the native session, ride along. **Planned 2026-12-01, 7:45 PM** (`briefs\silo-plan.md`, "Phase 3: native"): a router behind Nixie's existing server interface sends each call to the untouched Jellyfin client or a new Silo client that maps Silo's answers into the models every page already reads (Moonfin's approach, read for ideas, no code copied); the app negotiates playback (start, replan, progress, stop) and the backend keeps its player logic; the fake server's Silo profile gains the native routes, a playable stream, and a check that no Jellyfin-layer request is made. **Desktop 144–214 agent-hours** (24–32 already built in B0–B3), 11 streams, at most 5 at once, critical path 60–90; S0 Wednesday 2 December, likely release **6–9 December**, bounded by the weekly limit (resets Tuesday 8 December). **TV 1.1: 98–136 agent-hours**, hooks in Glacier's repositories rather than an interface, starting once desktop's sign-in and playback work on the QA server, aiming at 11–14 December. Before that: **Decided** 2026-12-01 (the owner: "Ship first three soon"; 1.10 took B0, B1 and B11). B2, recommendations and Similar as candidates Nixie re-ranks, with Silo's taste clusters as the cluster rows, and B3, Silo's markers combined with Nixie's learned skips, are being built now (`wip/110-recs`, `wip/110-markers`). Then B4 ratings, B5 collections, B6 watchlist, B7 seasonal picks, B8 home dismissals, B9 profiles, B10 native realtime, and on TV the kept session and Silo's catalog. The bar: an offline run on a copy of the owner's index, with their OK, once their 1.10 has read Silo's native fields; clearly past 31 of 87, aiming for 45 |
| 1.11.1 | Fixes | 1.11's fix release: two Nixie windows no longer undo each other's Silo sign-in (a Major in the basics); a play longer than 24 hours goes on (a replan before the link runs out; seen live: Silo extends the link 24 h on a replan); a saved Silo address that now leads to another server is added as a new one | **Released** 2026-12-04 4:23 AM (https://github.com/mbustos27/nixie/releases/tag/v1.11.1; `a28a5474`, tag `v1.11.1`). Reviewed (no Majors; six Minors fixed). The gate: 134 of 145 (the 2560 monitor unavailable, Back under load, a restart check under load that passed 40 of 40 when rerun). Its Sandbox upgrade test from 1.11.0 passed (4:23 to 4:38 AM, all 3 legs, "Updated"). Checked before publishing, at the parent's question: desktop respects a Silo profile's age limits everywhere (live on the QA Silo: a PG profile saw 3 of 9 titles, a hidden title's page and playback got 404), and a refused or failed mid-play change always stops its session |
| 1.11.2 | Fixes | A profile given a stricter age limit rebuilds its library index at once (its Made by Nixie rows could show newly hidden titles' cards for up to a day; they never opened or played); a Silo session is stopped when mpv can't load a stream Silo accepted (it blocked a one-stream account for up to 45 s); the test server can refuse a replan, with two new gate checks | **Released** 2026-12-04 8:39 AM (https://github.com/mbustos27/nixie/releases/tag/v1.11.2; `68235451`, tag `v1.11.2`). Reviewed: one Major (Home waited for the limits check) and five Minors, all fixed. The gate: 139 of 147, whose only misses were the 2560 monitor being unavailable; the two new Silo replan checks passed. The gate took 223 minutes, against 1.11.1's 130: TV integration's emulator and builds loaded the PC, and one test slot was busy at the start. Its Sandbox upgrade test from 1.11.1 passed (8:39 to 8:53 AM, all 3 legs, "Updated") |
| 1.12 | Silo extras | **Decided 2026-12-04** (the owner, asked whether Silo's extras come this week: "Yes, this week"; `briefs\112-plan.md`). Five of Silo's own features, each only on a Silo server: **B4** ratings synced with Silo (the Journal's rating, liked titles as Made by Nixie anchors, a My rating sort); **B5** Save as a Silo collection in place of playlists, and Silo's library collections on the Collections page; **B6** the watchlist (a Home row, a mark on cards, a filter and sort, Discover's titles added by TMDb id); **B7** seasonal picks filling the holiday rows on a library with no tags; **B8** Hide from Next up, whose words say it hides the whole show from both rows and may tell a connected watch service it was dropped, with Undo. Jellyfin servers are unchanged | **Released** 2026-12-04 8:51 PM (https://github.com/mbustos27/nixie/releases/tag/v1.12.0; `8bc5c43f`, tag `v1.12.0`). The merged review's Major and Minors and the bug hunt's two Majors (Silo's refusals said to check the PC's connection; no gamepad Undo for a hide) were fixed in three streams, and the parts together were reviewed again. The gate found a real pause on the Collections page's first scroll in Editorial on a busy PC (up to 2 s): fixed before publishing with a per-genre digest (Editorial's memory at 190,000 titles from about 3.4 GB to 1.35 GB; its longest frame then 57 ms). The release build: Core 7,577 and UI 2,171 tests passed; Defender found no threats. The basics gate on the release package: **148 of 157**. Its misses: the 8 row checks that need the 2560 monitor on, which was off (the owner: "No, publish first": rows and rows190 in all four themes run on the same package once the monitor is on, and any miss becomes a 1.12.1 fix), and one no-play check in Drive-in (the player page stayed black 8 s under load; it passed twice alone; 1.12 didn't change the player page). A hide check once failed when Windows stepped the PC clock back 1.9 s; it passed 4 of 4 rerun. Its Sandbox upgrade test from 1.11.2 passed (8:51 to 9:05 PM, all 3 legs, "Updated"). **1.12.2: detailed logs, built 2026-12-06** (the owner: "make sure we have very detailed logs on our dev environment", then "basically my version of nixie should have more logs"; the one piece built during the pause, branch `wip/1122-devlogs`, head `3b301a43` with the freeze watch, merged first at resume after a review). Until then, Nixie dropped all its debug lines, the in-process mpv logged only warnings, and each start overwrote the player's log. Now one level decides how much the app, mpv and the player log. It comes from `NIXIE_LOG_LEVEL` (any build), a "Detailed logs" switch in Settings › About (off by default), or automatically in dev and test copies. A detailed log adds each server request (path and timing only), page changes, inputs and the class that wrote each line, and the player and mpv in detail. Every start writes one `[run]` line. The player keeps its last 5 logs, and logs are capped at about 2 GB. The owner's PC has `NIXIE_LOG_LEVEL=debug`, so their installed copy runs detailed from 1.12.2 on. Reviewed: two Majors, kept player logs lost beside a held file and Silo header values or `sig=` reaching mpv's lines, fixed and checked. On the local Silo QA server, the stream's signed value and the saved tokens appear 0 times in either log. **1.12.2: playback stalls, found 2026-12-06** (the owner: "Its also kinda been freezing randomly lately", then "playback stops" and "nixie keeps working"). The video stops while the rest of the app keeps working. Their 6 Dec log shows them nudging it by hand at 8:52 AM, 9:35 AM, 2:34 PM, 3:03 PM and 3:10 PM: pause and play within a second, then seeks, then stop and replay. None of these left a line at the old log level. The only trace is one HTTP/2 stream error on Silo's stream, which mpv retried at 8:27 AM. Windows shows no hangs. The devlogs branch adds a freeze watch: the window not answering for over 1 s, and a playback stall detector in the backend's mpv. The detector logs when time stops moving while playing, what kind of stall it is (waiting on the stream, a stuck picture, or a decoder or output hang), and what the viewer did to restart it. Its fake-Silo test of a connection that goes silent shows whether mpv ever reconnects on its own. **Decided 4:56 PM, from that test:** the in-process libmpv 0.42 (curl) never times out or reconnects when a connection goes silent. It stayed paused for a whole 300 s probe, and `network-timeout` changed nothing, which matches the owner's stops. So 1.12.2's play stream reopens a stuck stream at the same place automatically, which is what the owner now does by hand. It stops after 3 reopens in a row, adding about 1 to 2 points. **1.12.2: one click on Pause from the background, started 2026-12-06, 7:04 PM** (the owner: "lets work on pausing from out of focus like clicking into on the pause button"; built during the pause at the owner's word, branch `wip/1122-focusclick`). When another window is in front and the owner clicks Nixie's Pause once, the video pauses and Nixie comes to the front. The first click used to be lost. **Built 7:51 PM** (`c7ce89b0`, reviewed at resume). The bars came up for the pointer only while Nixie was in front, so a first click on a background Nixie landed on the video and paused it, even on the seek bar, Next, the volume or full screen. Now the bars come up whenever the pointer is over Nixie's window, so each control does its own job and Nixie comes to the front. The gate check `focus-click` passes 78/78 in each theme. **1.12.3 (the queued fix release; 1.12.2 is tonight's hotfix): matching player buttons and windowed-mode testing, added 2026-12-06 9:52 PM.** First, the owner sent a screenshot with "make these consistent make it the first one": Back 10 and Forward 10 have heavier icons than Previous, so every bar button gets Previous's look in all four themes, and Play keeps its accent fill. The Skip pills (intro, recap and credits) also get an X that hides them for that segment without skipping (the owner, 10:26 PM: "skip intro button needs an x to get rid of it"), with the same on TV 1.1.1. Second, the owner: "there are just issues in windowed mode sometimes so we need to test more for that". A bug hunt on Nixie in a window covers resizing, snapping, maximize and minimize, full screen and back, monitors with different scaling, dragging, the video staying inside the window, and the bars at narrow widths. Each finding gets a permanent gate check, and it starts after Tuesday's reset. **1.12.3: subtitles on or off remembered between restarts, added 2026-12-07 8:34 AM** (the owner: "save subtitles on/off between program restarts"). Today a play starts with what the profile's Subtitles mode picks (Settings, kept on the server), and turning subtitles on or off in the player lasts only until Nixie closes. Nixie will keep the last on/off choice, and the language of the last subtitles turned on, per profile; the next play starts that way when the title has that language, and changing the Subtitles mode in Settings clears it. It goes in the play stream, and TV 1.1.1 gets the same. Then the owner, 8:16 PM: "Look for other things like that": a sweep of every choice Nixie forgets when it restarts (player, window, libraries, settings; desktop and TV), with each real gap placed in 1.12.3 or TV 1.1.1. It started early at the owner's word (10:46 PM: "we could use our last little bit of usage to start it"). **Done 10:48 PM**, a read-only sweep: three real gaps on desktop, all for 1.12.3. The audio and subtitle choice per show is kept only until Nixie closes (TV already keeps it): the play stream. Collections' reversed sort, and maybe the library sort and grid or list view: the clicks stream. The window's size, position and monitor (no saving code found): the window hunt. Mute, speed, the delays, zoom, the stats panel, full screen, always on top and the search box stay per session by design. Volume, subtitle size and every Settings item are already kept. TV keeps nearly everything per profile; its 1.1.1 check covers the subtitles. **1.12.2: a paused show plays again by itself, Major, found 2026-12-06 9:29 PM** (the owner's bug report: "friend was watching show and the show unpaused after idling"). When a show stays paused for about 15 min, Silo ends its play session. Nixie's backend then restarts playback and forgets to pause again, so the show plays on with no one watching. The owner's own 6 Dec log has it twice, at 8:43 AM and 9:08 AM. The restart also loses that play's Journal entry. The fix: stay paused on the same frame and start a new session only when the viewer presses Play. It's first in the play stream, with a TV check for TV 1.1.1. **Fixed in the 1.12.2 hotfix, released 2026-12-07 1:23 AM** (its row); the play stream keeps the TV check. **1.12.2 and TV 1.1.1: the new logo, added 2026-12-06, 8:30 PM** (the owner: "update logo make this go out next release", then "review the logo critically", then "Ship with the fixes"). The new logo is an orange N lit inside a glass nixie tube, replacing the burgundy play button in a tube. It shipped with fixes from the critical review: as given, the tube vanished below 64 px and the icon read as an orange N on a black square, close to Netflix's N and Plex's colours. The fixes crop to the tube, put it on a rounded plate with see-through corners, brighten the glass rim, hand-draw 16–32 px, and make all sizes from one script. Desktop gets every asset, the installer and the README. TV 1.1.1 gets the launcher icon and a banner, and there are new GitHub preview images for the owner to upload. **Merged into 1.12.3 2026-12-07 1:50 AM** (`5df02aa9`) after its tests passed (Core 7,584; UI all, with the backend Python; TV app 604); a parent check of the build and installer paths stood in for a review agent (the week at 97%). The TV half waits on `wip/tv-logo` for the TV 1.1.1 branch. **Idea, for the owner later:** the app's accent colour follows the orange logo; it stays burgundy for now. **1.12.2: a logs stream added 2026-12-06** (the owner: "Add to the plans", after a review of their Silo logs): when Windows shuts down or signs out while a video plays or is paused, the stop and its place reach the server first (on 6 Dec, Windows ended the player before its stop reached Silo, and the log called it an unexpected stop); one library read runs its summaries pass once (on 4 Dec it ran twice: 41 extra requests, and the second run's pages were 4 times slower); and small cleanups (a caught error in the Journal's filters, a missing FFMpeg folder looked for at each start, the hidden-shows note, mpv's warnings after a cancelled start, the live-updates log). About 2 to 3 more points; it starts when dev resumes. **1.12.2: paused 2026-12-05, 9:49 PM** (the owner: "pause dev"): sess and art are merged into `wip/rel-1.12.2`; play, rows and clicks stopped at a safe point with their handoffs; nothing is built; it resumes only at the owner's word. **1.12.2: started 2026-12-05, 6:51 PM** (the owner: "continue work"; five streams, `briefs\1122-plan.md`; a Cinematic bug hunt added at 7:05 PM, the owner: "cinematic mode definitely needs more testing", with its Blockers and Majors fixed before the gate and new Cinematic gate rows; likely out Sun 6 Dec, early morning; about 10 to 12 points of usage, from 83%; the Speed and Small lists and Silo's contract drift stay queued). Before that, **1.12.2** (queued, beside the next release; renumbered 2026-12-05, when 1.12.1 became the poster fix, its row): the fewer-clicks fixes F1 (desktop: Continue watching plays on click, Enter or A) and F2 (gamepad B is Back everywhere, Y opens search), placed here 2026-12-05 (1.13's row); the black player page (a Major); a leftover Jellyfin websocket that keeps redialing after a switch from a Jellyfin sign-in to a native Silo one (a Major, likely since 1.11, from the owner's own 1.12.0 log at 11:50 PM), with a gate check for that switch; an empty space in Up next after the gamepad's Undo of a hide in Cinematic on a very wide window (a Major, found in 1.12.1's gate, in 1.12.0 too); 1.12.1's review Minors; a dev-build hook that sizes the window as the 2560 monitor would (WM_GETMINMAXINFO), so the row checks run with the monitors off, the normal gate step from now on (the owner: "just simulate 2k"); refusals of the played and favourite toggles still say to check the PC's connection (Jellyfin and Silo); a genre read across a sign-in switch; gate request checks that don't trust the PC clock; focus after the last title leaves Home's watchlist row; and the smaller items in `docs\KNOWN-ISSUES.md` ("Nixie 1.12"). **Its cost, measured**: the week's usage went from 63% at 8:57 AM to 78% at 8:54 PM, about 15 points against the 20 estimated. **Integrated** 2026-12-04 by 11:48 AM (all five reviewed, fixed and merged; both suites passed twice in full under load); the merged review found one Major (Save as a Silo collection ignored the My rating order) and six Minors, being fixed now. The release package is rebuilt after the fixes and gets its own Defender scan and full basics gate, so it's likely out **about 5:30 to 6:30 PM** (re-dated at 12:00 PM). **Started** 2026-12-04, 8:53 AM: five streams at once, each reviewed as it merges, then the release run. Likely out **Fri 4 Dec, about 4:30 to 5 PM**, with 1.12.1 beside the next release. **Its cost, measured** (re-checked at 8:58 AM at the parent's flag): the week's usage rose about 3 points an hour while streams ran (50% at about 4:40 AM, 62% at 8:42 AM; about 8 points in the hour after the 9 streams of 1.11 started on 12-01), so 1.12 costs about **20 points (15 to 25)**: from 63% at 8:57 AM to about **83% tonight**. Its 3-hour gate runs with nothing else on the PC. Nixie for TV gets B6–B8 as **TV 1.2** (its row) |
| 1.12.1 | Posters on Silo | Out of turn, a Blocker fix: on a Silo server that hands out TMDb's and TVDB's own picture addresses unsigned (the owner's: 413 of 415), 1.11 and 1.12.0 left almost every card blank, because Nixie took each unsigned address for a saved one to sign again and read the item again instead (up to 400 an hour). Nixie now fetches such a picture as it was given, with nothing of the sign-in sent along; failed pictures are logged by site and reason; the test server can serve pictures from a second host, with a basics-gate check | **Released** 2026-12-05 3:52 AM (https://github.com/mbustos27/nixie/releases/tag/v1.12.1; `b826dc5e`, tag `v1.12.1`). Found from the owner's own 1.12.0 window and log (11:50 PM: "all blank"); cause proven at 12:20 AM with a test that fails on 1.12.0; reviewed (nothing to hold it). The gate: 154 of 159, with the 2560 monitor on, so all row checks ran at full size and passed (1.12.0's missing 8). Rerun alone and passed: rows in Classic (a known WinUI crash under load) and Back's timing in three themes. silo112-hide in Cinematic fails the same way on 1.12.0 at this window size: a 1.12.2 Major. Its Sandbox upgrade test from 1.12.0 passed (3:52 to 4:06 AM, all 3 legs, "Updated"). Nixie for TV 1.1.0 passes such addresses through unchanged (code read) |
| 1.12.2 | Hotfix | Out of turn, a Major fix (the owner's bug report, 2026-12-06 9:29 PM: "friend was watching show and the show unpaused after idling", then "Hotfix tonight"): Silo ends a play that stays paused about 15 min, and Nixie's backend restarted it without pausing again, so the show played on with no one watching (7 times in the owner's 6 Dec log, once for 11 min), and the Journal dropped each of those plays. Now a paused show stays paused on its frame and nothing more goes to the ended play; Play carries on from the same spot in a new play, and a seek waits there paused. The app's stream-link refresh no longer restarts an ended play either | **Released** 2026-12-07 1:23 AM (https://github.com/mbustos27/nixie/releases/tag/v1.12.2; `0f41b5ae`, tag `v1.12.2`, merged into main as `a70e4da9`). Built from main in one stream, 9:38 PM to 1:14 AM. New tests fail without the fix (7 of 8 backend tests and the app's stream-link test). The release build: Core 7,590, UI 2,181 and backend bridge 653 tests passed; smoke 75/75, end-to-end 26/26; Defender found no threats. A new gate check, `h1122-paused`, passed 20/20 on the package. The basics gate: 156 of 160. Back's timing in Drive-in and Editorial missed with three apps at once and passed alone; silo112-hide in Cinematic is the known old gap (1.12.3). The parent read the code change; no separate review agent ran (the week's usage was at 96%). Its Sandbox upgrade test from 1.12.1 passed (1:24 to 1:38 AM, all 3 legs, "Updated"). The queued fix release is now 1.12.3 |
| 1.12.3 | Hotfix | Out of turn, a Blocker fix (the owner, 2026-12-08 6:44 PM: a user's Silo Continue watching was gone in Nixie but still on Silo's own page). On a Silo server, Continue watching shows Silo's own row in Silo's order (titles under way and next episodes); Next up shows on its own only when the Silo profile keeps it separate (the owner's call: "Match Silo"); a title watched again stays; the films and shows row is picked over Continue listening and reading; one log line per row. **Released** 2026-12-08 9:37 PM (https://github.com/mbustos27/nixie/releases/tag/v1.12.3; `aaef253b`, tag `v1.12.3`, merged into main as `69232621`). Built from v1.12.2 on `wip/hotfix-cw`: review (one Major, fixed in `aaef253b`), tests (Core 7,606, UI 2,181, bridge 653), Defender clean, verify-package 150 of 150, Home rows in all four themes. The hotfix's gate rows passed except Editorial's Silo Hide check: the show just watched is now Editorial's hero, which has no Hide (as in 1.12.2). The owner chose to publish; the check now reads a show on a line (`7161e39e`, test-only, 37 of 37), and **Hide on Editorial's hero is queued for 1.12.4**. Sandbox upgrade test from 1.12.2: legs 1 and 2 passed (the old flow, and Restart to update); leg 3 stopped when the Sandbox closed at the start of its 1.12.2 reinstall, with no result. Its path, 1.12.2's own Restart to update giving "Updated", shows in the reporting user's own log at 9:50 PM. TV gets the same fix as TV 1.2.1. |
| 1.12.4 | Hotfix | Out of turn, a Major fix (a user's report, 2026-12-08 9:54 PM: pausing and unpausing by click unresponsive; the owner: "Hotfix tonight"). The user's log (1.12.3, Editorial, Silo): all 36 toggles reached the backend at once, but three times two came back to back from one gesture (56, 148 and 344 ms apart), cancelling each other; the suspect is Space's shortcut on key-down plus the focused Play button's click on key-up. A full library read from 0 (about 194,000 titles) also ran under the first play after the update. The fix: one gesture is exactly one pause or play, by key, mouse, pen, touch or gamepad, and a log line says what triggered each. Built from main (1.12.3) on `wip/hotfix-pause`; started 9:57 PM. **Released 2026-12-09, 1:05 AM** (https://github.com/mbustos27/nixie/releases/tag/v1.12.4, from `48a0d880`; the main merge right after). The cause, reproduced: a double click whose second press lands on Play/Pause (both on the button, or the first on the picture, which brings the controls up under the pointer) toggled twice. The review found one Major (the real mouse path was never run by the harness), fixed by checking the click's time against Nixie's own clock and logging each ignored second press; re-reviewed clean. Gate: player-pause-once 39/39, player-controls 270/270, playback-basics 58/58 in Classic and Editorial; package checks 150/150; Defender clean. Published without a hands-on test (the owner: "Publish without me"). Left for 1.12.5: touch and pen double taps use the mouse's box; a freeze of over 0.5 s right after the first click. The owner's own Nixie was updated at 1:07 AM (closed with the stop sent; Nixie's updater installed the 1.12.3 it had fetched, then 1.12.4 over it). After publishing: the full basics gate 148/148 (Back alone: 38/38, slowest 785 ms, so 1.12.3's slow Back was the load), and the Sandbox upgrade test from 1.12.3 passed all three legs at 4:47 AM |
| 1.12.5 | Fixes | The queued fix release (the 1.12.2 fixes, renumbered as the hotfixes took 1.12.2 to 1.12.4): subtitles and each show's tracks kept between restarts, a silent stream reopens by itself, a title that can't play always says why, one click on Pause works while Nixie is in the background, a touch or pen double tap pauses or plays once, the Skip pills' X, matching round player buttons, a player bar that fits a narrow window, the gamepad on the player's bars, your place saved when Windows or an installer closes Nixie mid-play and when Restart to update closes it (it used to skip the stop report and crash on the way out), and a sort on a big library no longer freezes the window. On Silo, Continue watching reads past Silo's own limit of 20, in Silo's order. Run-dev now keeps its own data folder. | **Released 2026-12-09, 7:35 AM** (https://github.com/mbustos27/nixie/releases/tag/v1.12.5, from `ed709737`; main merge `063b6d7a`). The 1.12.3 and 1.12.4 hotfixes were merged forward (nine conflicts, reviewed clean, every line from both sides kept). Checks: Core 8,093 and UI 2,419 passed; the player, pause-once, playback, Silo Continue watching and sort checks in the themes the merge touched; Restart to update during a play 17/17 (13/17 before the fix); package checks 151/151; Defender clean; the Sandbox upgrade test from 1.12.4 passed all three legs (7:27 AM). Left for 1.13 (KNOWN-ISSUES): tests for the touch/pen wiring and for the close's save-then-close order; the server's raw error words, the stars, two layouts cut at 900 x 600 |
| TV 1.1 | Silo, fully native | **Nixie for TV works at a Silo server's own address alone**, like desktop 1.11: about 45 of Silo's operations; one-line `// Nixie:` hooks in Glacier's repositories hand each call to Nixie's own Silo classes, which map Silo's answers into Glacier's models; a tripwire client fails any call left on the Jellyfin path in tests. No interface extraction, so upstream merges stay small. Includes the TV halves of B0, B8, B9 (a "Who's watching" profile picker with PIN profiles) and B10 | **Released** 2026-12-04 9:46 AM (https://github.com/mbustos27/nixie-tv/releases/tag/v1.1.0; APK from `a1314bc5`, tag `e8d7ab2a`). The owner was away, so their sign-when-ready script signed the final build at 9:12 AM, 16 seconds after its checksum appeared (the release key, certificate db0f2377…); every release check passed and the signed APK matched the unsigned one file for file. The tag's CI failed one test that asserted too early after a stop (a race in the test, not the app); `e0d97917` makes it wait, with CI green. All 3 digests matched, and `is.gd/nixietv` leads to 1.1.0. The README now says native Silo. Before that: **Release candidate, waiting for the owner's signature** (2026-12-04): built from midnight to about 10 AM. Groundwork plus five streams (browse, Home and launcher, details and search, playback, edges and profiles), each reviewed and fixed, then integration: an emulator pass on the QA Silo (0 Jellyfin-layer requests in the server's log), the fake at 25,000 titles with an age limit, and the TV Jellyfin basics gate 119 of 120 (its miss passed alone twice). The owner's call, 2026-12-04: "TV only", so on TV a PIN profile asks for its PIN again after every restart; that change is going into 1.1.0 now. The signing request is due about 9:45 AM, and it's out about 10 AM once signed. **Planned** 2026-12-01, 7:45 PM (`briefs\silo-plan.md`, "Phase 3: native"; inventory in `briefs\silo\native-tv-plan.md`): its own release after desktop's core. 98–136 agent-hours (8–12 fewer with desktop's lessons), critical path 50–70. It starts once desktop 1.11's sign-in merges, and its playback once desktop's works on the QA server; mostly after the 8 December weekly reset, aiming at 11–14 December. The owner signs it, as always. Until then TV 1.0.2's Silo sign-in (through the Jellyfin layer) keeps working as long as the provider keeps that layer on |
| TV 1.1.1 | Fixes | **No audio, reported 2026-12-08 7:37 AM** (the owner: "TV SOMETIMES HAS NO AUDIO"). Hunt done 7:56 AM (`nixie-tv-wt\briefs-tv-audio-2026-12-08.md`, from the code and the box's log; the box was re-paired by the owner). Most likely: **TrueHD titles**. With the default "TrueHD and DTS-HD" setting, Nixie packs TrueHD raw for a TV that can't take it; the box's sound chip is bypassed, the picture plays on with no sound and no error, and the playback check misses it. Fix in TV 1.1.1's fix round, after its review: pack only when the HDMI output itself lists TrueHD (else let the box decode it to Dolby Digital Plus), let the E-AC-3 setting convert when there's no real bitstream path, judge "decoded" from the right track, and one log line per play naming the audio path. Workaround until then: "TrueHD and DTS-HD" = Android. The 6-channel sound seen at 7:38 AM is mixed to stereo by Android, not silent (5.1 is lost; a later fix). **Decided 2026-12-05** (the owner: "Separate TV 1.1.1 (Recommended)"): the fewer-clicks fixes for TV. **F1** Continue watching episodes and Up next play on OK, with details in the menu; **F3** the episode page gets "Go to show" and the season chips (rule 8); **F4** the first Back from a page's content focuses the top bar on the current section, and Back from the bar goes Home | **Never published on its own:** folded into TV 1.2.0 (2026-12-09), released 2026-12-10, 9:45 AM. **Planned 2026-12-05, 6:50 PM** (`briefs\tv111-plan.md`, one stream): it starts once 1.12.2's streams have merged if the week's usage is at most about 92% then, else at the Tue 8 Dec 5 AM reset; either way it's signed with TV 1.2. Before that, **Placed 2026-12-05, 1:49 PM**: built beside TV 1.2 from the Tue 8 Dec 5 AM reset and signed with it, so likely **Tue 8 Dec, evening**, once the owner signs. **Added since** (the pair of desktop 1.12.3, by the parity rule): the new logo (`wip/tv-logo`), an X on the Skip pills, a check that a show paused on Silo stays paused (desktop's 1.12.2 hotfix), and subtitles on or off remembered between restarts (2026-12-07 8:34 AM; `briefs\tv111-plan.md`) |
| TV 1.2 | Silo extras on TV | B6 (a Watchlist row), B7 (Silo's seasonal rows) and B8 (Hide from Next up, with words that say it hides the whole show and may tell a watch service it was dropped), on Silo profiles only. Jellyfin servers are unchanged. **Added 2026-12-05** (the owner's fewer-clicks decision, "Fixes plus D1 and D2", placed here): **F5** See all on every row that holds more (TV has none today) and **F6** search that opens on the system keyboard's key (voice where it has it), with a search intent declared (needs a check on the box) | **Released** inside TV 1.2.0 (2026-12-10, 9:45 AM, v1.2.0). **Planned 2026-12-05, 6:50 PM** (`briefs\tv12-plan.md`): four streams (rows: B6, B7 and F5; hide: B8; search: F6 and the Movies-with-collections and cold-start speed items; checks: Continue watching's row count, the contract drift and the second-host picture test), starting at the Tue 8 Dec 5 AM reset. **Placed 2026-12-05, 1:49 PM**: F5 and F6 join it (about 16 to 22 points, from 12 to 16); with TV 1.1.1 beside it, both likely ready to sign **Tue 8 Dec, evening**. **Queue added 2026-12-05, 11:20 AM** (from the owner's box after Nixie's own updater installed 1.1.0 at 11:13 AM: the update, the move to the native sign-in and Home all worked, with no crash and no web addresses in the log): the Movies page with collections takes about 3.5 s from the server on each open (plain Movies about 0.3 s); Google TV's Continue watching holds fewer rows after the move to native Silo (check that's intended); a skipped-frames stall at the first frame after a cold start; Silo's contract drift, shared with desktop; and a test that loads a picture from a second host with no sign-in sent (desktop 1.12.1's lesson). **Re-checked 2026-12-04, 9:06 PM**: desktop 1.12.0 is out and used about 15 points, so 22% of the week is left, kept for a 1.12 hotfix and the row checks; the start is unchanged. **Decided 2026-12-04** (the owner: "Yes, after 1.1"). Queued after desktop 1.12 and TV 1.1.0's publish. What 1.12 leaves of this week's usage (about 15%) is kept for a 1.12 hotfix, so it starts at the reset, **Tue 8 Dec 5 AM**: three streams of about 3 to 4 hours, then a review, an emulator pass on the local Silo and the TV basics gate, about 7 hours to the signing request (about 12 to 16 points of usage). Likely out **Tue 8 Dec, early afternoon**, once the owner signs |
| TV 1.2.0, all in one | Fixes and Silo extras | **Decided 2026-12-09, 7:55 AM** (the owner: "shouldn't we just merge it all into one tv release so we only have to sign once"): TV 1.1.1, 1.2.0 and 1.2.1 were never published, and the 1.2.1 build already holds the other two, so they become **one release, TV 1.2.0, signed once**. The three unsigned builds were set aside (`nixie-tv-wt\_apk\superseded-2026-12-09`). Added to it: **a DTS title starts in stereo** (queued 7:44 AM, the owner: "Add it to the list of things to fix"). The owner's log (TV 1.1.0, onn 4K Plus, Silo): at the first start a DTS-HD 5.1 track went to the box's own DTS decoder (`c2.amlogic.audio.decoder.dtshd`), which gives only 2 channels; after switching to another track and back, Nixie's FFmpeg decoder took it and gave 6 channels, the surround the owner's sound system expects. Fix: DTS always through FFmpeg, at the start and after a switch. Workaround until then: switch the audio track away and back. Masked facts: `nixie-tv-wt\briefs-tv-audio-2026-12-09.md`. Also the quick parity fixes from desktop 1.12.4 and 1.12.5 (the bigger ones are listed for the next TV release) | **RELEASED** 2026-12-10, 9:45 AM (mbustos27/nixie-tv v1.2.0, signed by the owner). The "waiting for the signature" text below is history. **Built, waiting for the owner's signature** (2026-12-09, 9:59 AM: `nixie-tv-wt\_apk\Nixie-TV-1.2.0-unsigned-d097f9f7.apk`, SHA-256 d0eb29c2…6f37, versionCode 1020099, the code the 1.1.0 updater expects). Built on `wip/rel-tv-1.2-all` (41ac9aa7, e8c5b103, b88af2c1, d097f9f7). Added: DTS and DTS-HD always through FFmpeg (the passthrough check still comes first, so a sink that takes DTS still gets the bitstream); one press of OK or Play/Pause is one pause or play; Watched and Favorite say why they failed. Checks: 1,876 unit tests, detekt and lint clean; Drive-in basics 50/50; in Cinematic and Editorial every check this release touches passed, the DTS check in all three themes (on the emulator; not yet seen on the owner's box). Review: no Blocker or Major. Left for the next TV release: a silent stream reopening by itself, Home row Try again, PIN words, Silo picture refetch, the crash page (`docs\PARITY-1.12.md`); and the review's Minors: a test that the player really wires the DTS selector in, DTS-UHD on a box with no decoder for it (in Known issues), a no-op held-OK guard |
| TV 1.3.0 | Nixie's color on TV | Nixie's orange by default, the warm charcoal logo, the accent across every theme (Drive-in's whole sky too), 16 palettes | **RELEASED** 2026-12-10, 11:49 AM (mbustos27/nixie-tv v1.3.0, signed by the owner) |
| TV 1.4 | Speed and parity | Speed pass (stall log, grid cards that compose only when their values change, picture memory sized for a 2 GB box, a Music tab that no longer flashes) and the parity debt: "Still watching?", Back over the countdown, the Skip pill's length, Next after a late episode list, a stream that stops early reopens at the same spot, the bug form's Theme | **RELEASED** 2026-12-19 (mbustos27/nixie-tv v1.4.0, signed by the owner), Silo's own seek previews included. Its QA gate passed 42 of 42 on the emulator in three themes. Box run 3 numbers: 12-12 6:11 PM entry. Still unchecked: those previews on a real Silo server. Its two bugs are fixed in TV 1.4.1 |
| TV 1.4.1 | Fixes | On "Still watching?" the first OK only moved the focus and Back needed two presses, and the seek preview could cover the Skip pill; both fixed (`wip/tv141-fixes`), plus the gate's Play Store fix so Cinematic stops failing | **RELEASED** 2026-12-20, 8:25 AM PT (mbustos27/nixie-tv v1.4.1). TV 1.4.0 was published before it, 2026-12-19 |
| TV 1.5 | For you on Silo | Silo's For you rows on Home, the taste rules and recency weight with an old-title cap ported from desktop's C# with golden cases | **Built, not merged** (wip/tv15-foryou, 7 commits). Emulator focus check still to run. **Not released.** Ships after TV 1.4.1, as the pair of desktop 1.16 (which shipped 2026-12-20 without it) |
| TV 1.6 | Pair of desktop 1.16 and 1.20 (proposed) | **Default, proposed 2026-12-21:** (1) the **Collections page** (desktop 1.16: Tonight's pick, rows of unwatched titles; fits, D-pad friendly); (2) the friend inbox, built on `wip/tv16-inbox`, not released. **Corrected 2026-12-21:** chapters are already on TV, and TV has no Journal, so Journal Undo doesn't apply. Not on TV: **mini player** (no windows), **Friends, Watch together and the direct link** (pasted links, accounts and PC-to-PC connections; a remote is the wrong tool), and the **memory limit** (desktop mpv cache; TV 1.4 already sizes pictures for a 2 GB box) | **Not started.** After TV 1.5. Override by saying which to drop or add |
| 1.13 | Fewer clicks | **Accent colors, added 2026-12-08 9:53 PM** (the owner, from users asking to change the theme's colors, the player buttons and more: "simple, simple. Just change the color"): Settings, beside the theme, gets "Accent color": the theme's own (default) or Red, Orange, Amber, Green, Teal, Blue, Violet or Pink; each theme keeps its own pick; it recolours the accent everywhere (the player's buttons and seek bar, focus, picked tabs and chips, buttons, progress bars) and never the backgrounds or pictures; text on it stays at 4.5:1. No custom colour for now. TV gets the same nine choices in its matching release (``wip/113-accent``, ``wip/tv13-accent``). **Gamepad reach, 2026-12-08 6:10 AM** (left by 1.12.3's clicks stream): reaching Sort on a library page takes about 20 presses in Classic and Drive-in, and Editorial can't reach Sort, Filter or the genre chips at all; folded into the qol stream. **Feature review, 2026-12-07 11:17 PM** (the owner: "make sure we're actually reviewing the current features"; `briefs\feature-review-2026-12-07.md`). A review of every feature already shipped, desktop 1.12.2 and TV 1.1.0: 38 features in 12 areas. Solid: sign-in, updates, Made by Nixie and native Silo. Worst for a viewer: a black page after a failed start, Back that lands late or low in Drive-in and Editorial, Home rows that fail without a word, and the page called Diary while everything else says Journal (1.13's clear stream already makes it Journal). Still open from earlier promises: Cinematic's Undo gap, a rare Season page crash, the libmpv-missing message, and memory growth on Back (KNOWN-ISSUES and 1.8.1's notes disagree). Placed: 1.12.3 gains the libmpv words, a crash note for the Season page, the Silo categories line checked, and a review step of 9 checks in the running app before its build. 1.13's clear stream gains words for Saved and Pinned, private playlists, short awards rows, where stars are kept and what Silo doesn't have, and the qol stream one name for the next-episode switch. 1.14 lists speed in the keyboard help and checks the player on a real desktop. TV 1.1.1 gains 12-hour clocks in music and Live TV, Silo profile pictures, and quality that steps back up. The parity audit starts from the review's list: TV lacks Made by Nixie, the Collections page, the Journal and the online lists; desktop lacks TV's music, Live TV and requests pages (the owner's call). **From now, every release reviews shipped features too** ("Every release" below). **QOL pass 2, 2026-12-07 11:11 PM** (the owner: "one more pass", then "ways to make the app more understandable" and "most people arent going to schlep to the settings to activate things like tmdb"; `briefs\qol-pass-2-2026-12-07.md`). A new 1.13 stream, clear: TMDb exports and Wikidata go on by default (public files, no key), and Trakt, TMDb trending and the online intro lookup become one-click offers right where they help, each keeping its explicit yes. Plain words everywhere: one word per thing, menus that say the result, Skip pills that say what they skip, empty rows that say why, a sentence under each Settings switch, and names on icon-only buttons. Also an offline banner, skeleton rows while Home loads, an X on every toast, and Skip this version on updates. Pass 2 found that Mark watched already exists on desktop, so it's dropped, and that five other items are partly there. 1.12.3 gains five small fixes: a retry on a row that fails alone, clearer PIN words, an Undo after Hide, a description for skip learning, and subtitle position kept. TV 1.1.1 gains four. The Silo items need the Silo operation list read first. **QOL pass, 2026-12-07 10:53 PM** (the owner: "full QOL pass think of all the things that have been suggested by the one user we've had so far", then "use that to extrapolate more" and "also think about maximizing silo functionality"; report and placement in `briefs\qol-pass-2026-12-07.md`). It collected 21 suggestions from the owner and the friend, and found 8 patterns, 32 new gaps and 18 Silo features Nixie doesn't use yet (Silo lists 970 operations; Nixie uses about 50). Placed: two small checks in 1.12.3 (subtitle position and style kept; a retry with words on a failed Home row). A sleep timer, audio delay, speed kept per show as a switch, keep on top, chapter keys, pause on minimise, AI subtitle translation, signed-in devices and an Upcoming row go in 1.14. Journal export, notifications, requests, profile export and onboarding go in 1.15, and downloads after it. TV gets Hide from Continue watching on Jellyfin in TV 1.1.1, and speed, subtitle delay, a button-help card and the rest in TV 1.2. **Decided 10:57 PM** (the owner: "Fold into 1.13"): the QOL batch (autoplay Cancel and Play now, Back keeping its place, Mark watched everywhere, recent and wider search, Settings search, each library keeping its view, gamepad hints, trailer and theme-music switches, season watched counts, a per-library audio default, and Silo's Not interested, Watch tonight, Popular and Recently added rows, audio prefs, Favorites, Because you watched, title allowances, History and Home layout) is in 1.13 as two more streams, qol and silo2 (`briefs\113-plan.md`). 1.13 moves about a day later, and is dated again after the Tue 8 Dec reset. **Added 2026-12-06 9:52 PM: switches for the player's habits** (the owner: "let's work on making ease of use features toggleable, such as double click to full screen"). The switches cover double-click for full screen, a click on the video to pause, the wheel for volume, the bars and the cursor hiding by themselves. Each is on by default as today, in Settings › Playback. **Placed 2026-12-05** (the owner: "Before Player (Recommended)"): this release is D1, D2 and F5 on desktop; F1 (desktop) and F2 go into 1.12.2, F1 (TV), F3 and F4 into TV 1.1.1, F5 (TV) and F6 into TV 1.2. **Decided 2026-12-05** (the owner, after the fewer-clicks research, `docs\reports\Nixie browsing with fewer clicks.md`: "Fixes plus D1 and D2"). **Fixes:** **F1** resume rows play on select (desktop Continue watching on click, Enter or A, as `docs\SHORTCUTS.md` already says; on TV, Continue watching episodes and Up next play on OK); **F2** (desktop) gamepad B is Back everywhere and Y opens search; **F3** (TV) the episode page gets "Go to show" and the season chips (rule 8); **F4** (TV) the first Back from content focuses the top bar on the current section, and Back from the bar goes Home; **F5** (both) See all on every row that holds more, and desktop's More like this See all goes deeper from the index's similarity; **F6** (TV) search opens on the system keyboard's key (voice where it has it) and the app declares a search intent (needs a check on the box). **D1** (desktop Home): one "New films" and one "New shows" row replace the per-library "New in" rows (those move behind a setting); the best personal row comes first after the resume rows; categories join Home's three-row Nixie budget with a "for you" lift of at least 1.5; the top pick becomes one hero slide with its reason line. This reverses 1.9's "Home unchanged" (2026-11-25). **D2** (desktop Movies and Shows): a "For you" view beside "All", remembered per library: Genres tiles, New in this library, Because you watched, 3 to 5 categories of that type, and franchises. This reverses 1.8's "no Browse by" and 1.9's categories kept out of library presets. **Not approved, kept as ideas:** D3 linked title pages, D4 merged tabs, T1 TV Home rows, T2 a TV For you tab, T3 Made by Nixie on TV. TV 1.2's own Silo watchlist and seasonal rows are unchanged. Nothing here uses TMDb: no TMDb-fed recommendation rows until TMDb answers in writing | **RELEASED** 2026-12-09, 8:10 PM (v1.13.0; hotfix 1.13.1 at 9:51 PM). Everything below is the plan it shipped from. **Added 2026-12-06** (the owner: "Add to the plans", after a review of their Silo logs): **episode starts that don't wait for the whole episode list** (a fifth stream, start; today play goes out only after up to 250 episodes are read, 76 to 1,367 ms on the owner's server, and on 5 Dec the owner backed out of two starts after 2 to 3 s of a black page); **Home's Made by Nixie rows kept between visits** (in home; today they're rebuilt each time, 2.8 s median and 7.5 s at a start, and the rows shown are then swapped); and, if usage allows, **a lighter daily library read** (index; otherwise the fix release beside 1.14). Today the full read is about 191,000 titles in 200 requests on a server that isn't the owner's; the change re-reads only a library whose count doesn't add up, does the full read weekly, and asks Silo's empty For you once a day. **Re-estimated:** about 22 to 30 points, or 25 to 34 with the index stream; likely out Wed 9 Dec late evening or Thu 10 Dec morning, counted from when dev resumes. **Cinematic polish folded in 2026-12-05, 9:36 PM** (the owner: "Fold into 1.13", their own exception to features-first, since these are fixes in a feature release). A fourth stream, cine, takes the feel study's leftovers, all rated quick: arrow routing on Cinematic's hero and library stage and Down from the top bar; the library stage swapping only its words while steps come fast, with a shorter art cross-fade at rest; one focus hand-over per move, and stills that don't re-animate when nothing changed; Home's next row drawn before the keyboard arrives; a resize keeping the keyboard's place; three Minors if they fit. It merges first, and home and foryou rebase onto it. The feel study's measurements are rerun against Classic at the end. **Re-estimated:** about **19 to 26 points** (from 15 to 20), likely out **Wed 9 Dec, evening to late evening**. **Planned 2026-12-05, 6:50 PM** (`briefs\113-plan.md`): three streams (home: D1; foryou: D2; seeall: F5), from main after 1.12.2 is out, starting at the Tue 8 Dec 5 AM reset. **Placed 2026-12-05, 1:49 PM** (the owner chose the proposed placement): D1, D2 and F5 (desktop) are **1.13**, before the Player, now 1.14, and Social, now 1.15. 81% of this week's usage was used at 1:48 PM, and what's left stays the hotfix reserve until the reset. The plans are written Monday evening (about 1 to 2 points); its three streams start at the reset, **Tue 8 Dec 5 AM**, beside 1.12.2, TV 1.1.1 and TV 1.2, then integration on Wednesday and its 2-hour basics gate with nothing else running: likely out **Wed 9 Dec, evening** (about 15 to 20 points). **Proposed 2026-12-05, 1:48 PM.** |
| In 1.13 | Cinematic polish | **Placed 2026-12-05, 9:36 PM** (the owner: "Fold into 1.13"; the 1.13 row). **Proposed 2026-12-05, 7:07 PM** (the owner: "cinematic mode definitely needs more testing", then "things just feel clunky"): the bigger fixes from 1.12.2's Cinematic feel study (`briefs\1122-hunt-brief.md`, Part 2), each keeping Cinematic glassy and themed, within DESIGN-RULES. The quick, safe ones ship in 1.12.2 if usage allows | **In 1.13** as its fourth stream, cine (placed 9:36 PM). The study came in at 8:27 PM: its four Majors and the cut-off card are fixed in 1.12.2. Before that: **Waiting** for the study (about 11 PM) and then the owner's placement: after 1.13, or folded into it. The release order doesn't change without their OK |
| Not placed yet | Themes on every page | Search, Person, Collections (with the Made by Nixie pages), Settings and the Journal get each theme's own look, as Home, Library, Film, Series, Season and Episode already do; today they're one shared layout, so leaving Drive-in's Home for one of them drops the theme (found by the feature review, 2026-12-07). Glassy and themed, per DESIGN-RULES; TV's matching screens by the parity rule | **Decided 2026-12-08, just after midnight** (the owner: "Yes, plan it"). **Planning:** a read-only plan (`briefs\themed-pages-plan-2026-12-08.md`) covers the pages, how each theme carries onto them, tests, TV, the size, and a placement; 1.13's qol and clear streams touch the same pages (Search, Settings, the Journal's name), so the placement weighs that. Placed with the owner once the plan is in. **Plan in, 2026-12-08 12:26 AM:** today Search, Person, Collections, a collection, Libraries, See all and Settings take each theme's ground, gutter and titles but not its layout, and the Journal takes no theme at all. The plan is one page each with a kit of themed building blocks (page frame, section, line, switch, settings card) rather than four copies; Settings is first split into sections, and in Drive-in and Cinematic it shows one section at a time under a top strip, while Editorial and Classic keep one scroll. Admin, sign-in and dialogs stay shared. About 19 to 23 points on desktop and 5 to 7 on TV (TV has no Journal). Recommended: its own release after 1.13, as 1.14 "Every page, every theme", with Player and Social renumbered 1.15 and 1.16; inside 1.13 it would collide with four streams editing the same Settings and Search files. **Waiting** on the owner's placement |
| 1.14 to 1.14.5 | Nixie's color, Home, For you, then fixes | Released: 1.14.0 2026-12-10, 2:25 AM (palettes, Nixie's own color, Home that leads with you, For you in Movies and Shows); hotfixes 1.14.2 to 1.14.4 on 12-10; 1.14.5 2026-12-11, 7:04 PM (big libraries, remote control from your own account only). | **Released.** Left open for 190,000-title libraries: KNOWN-ISSUES, "Nixie 1.14.5: left open" |
| 1.15.0 | Seek and sleep | Previews on the seek bar (the server's own, or Nixie-made on Jellyfin direct play, off by default); "Still watching?" after 3 episodes or 2.5 hours; Report a problem fills in versions and saves a masked log | **Merged to main 2026-12-15 (a2890f4f), never tagged or published on its own;** shipped inside 1.15.1. Frame previews stay off on Silo (no second reader checked there). TV pair: TV 1.4, released 2026-12-19 |
| 1.15.1 | Fixes and memory | Home: Watch tonight once per show, Made by Nixie rows lead with posters, pictures past a row's first 12 on Silo; idle 451 to 233 MB at 25,000 titles (stage 0 to 0c), the idle player ends 90 s after a play, the backend starts at the first item page; the next episode follows on | **RELEASED** 2026-12-18, 4:47 PM (tag v1.15.1 on 5a23401b; MSI, zip, sources, Seaglass MSI, 8 assets). Desktop-only code, so no TV 1.15.1; the 1.15.0 features it carries are paired by TV 1.4 (released 2026-12-19). Queue: KNOWN-ISSUES "Fix queue" (Still watching?: Continue at the very end can advance twice; stick drift counts as input) |
| Player (details) | Frame previews, Still watching?, Report a problem, mini player, chapters | **Renumbered 2026-12-11** (was 1.14; 1.14 shipped as palettes, Nixie's color, Home and For you). **Renumbered 2026-12-05** (was 1.13; Fewer clicks goes first, the owner: "Before Player (Recommended)"). **Renumbered 2026-12-04** (was 1.12; Silo extras go first). **Renumbered 2026-12-01** (was 1.11; Silo 2 goes first). **Renumbered 2026-11-28** (was 1.10; Silo goes first). A floating picture-in-picture player, chapter extras, and a filled-in Report a problem (all decided 2026-11-22; planned as 1.8 until the collections release went first) | **Fixed 2026-12-18:** this row was numbered 1.15 and read as unfinished. Frame previews, "Still watching?" and the filled-in Report a problem **shipped as 1.15** (in 1.15.1; see its rows). The mini player and chapters are **1.18**; the text below stays as their plan. **Added 2026-12-07 11:17 PM** (the feature review, `briefs\feature-review-2026-12-07.md`): speed is listed in the keyboard help, and the player's controls get a check on a real desktop (hover, Tab order, Narrator names, 150 % scaling, HDR), with the owner. **Added 2026-12-06** (the owner: "Add to the plans", after a review of their Silo logs): **"Still watching?"**. After 3 episodes in a row, or about 2.5 hours, without a press, the player pauses and asks. On 6 Dec, autoplay ran 8 episodes from 12:04 to 2:37 AM with no pause, seek or skip, and all of them now count as watched. **Added 2026-12-06, 6:44 PM** (the owner: "scrubbing should have frame preview", then "and scrolling over the bar"): **frame previews on the seek bar**, while dragging and while the pointer moves over it. Today the bar shows a picture only when the server made preview images (Jellyfin's trickplay, or Silo's when `trickplay_available` is true; `MpvPlayerControls.ShowPreview`, `SiloPlays.LoadTrickplayAsync`). The owner's Silo plays have none, so they see only the time. Nixie makes its own when the server has none: a hidden, small second player opens the same stream at the hovered spot, decodes the nearest keyframe at about 320 px wide, and keeps the frames it made for that play. It goes easy on a server that isn't the owner's: one request at a time, only after the pointer rests about 150 ms, keyframes only, nothing fetched ahead, and the server's own previews first when they exist. To check before building: whether Silo counts a second reader of the stream as another play or limits streams per account (fakes hide this, so read Silo's docs and the QA server's rules), the cost on a slow link, and that it never stalls the main stream. The wheel over the player stays volume (the owner, 2026-12-06 7:04 PM: "Stay volume"). **TV too, added 9:48 PM** (the owner: "make sure nixie tv also has the frame scrubbing"). Nixie TV already shows the server's previews while seeking (Glacier's trickplay in `PlayerOsd.kt` and `PlayerOverlays.kt`, and Silo's through `SiloMapper`), so it has the same gap when the server has none. The TV release after TV 1.2, timed with desktop 1.14, makes its own frames while the D-pad seeks: one keyframe at a time at a small size, cached for the play, with the server's previews first. Check first on the onn 4K Plus whether a second decode next to a 4K or HDR stream is allowed (hardware decoder slots) and what it costs, and never stall the main video. **Re-dated 2026-12-05, 1:49 PM**: still **on hold** until the owner's go. From a go, it starts after 1.13 (Fewer clicks) is out, about Wed 9 to Thu 10 Dec, so likely out about **Fri 11 Dec**; this week's usage may not cover all of it, in which case it finishes after the Tue 15 Dec reset. **Checked 2026-12-04, 8:58 AM**: a feature release of five streams costs about 20 points of the week's usage (1.12's measured cost), so the player's 16 hours cost about 25 to 35 and can't fit in what 1.12 leaves (about 15%, kept for a 1.12 hotfix). From a go, it starts at the reset, Tue 8 Dec 5 AM, beside TV 1.2. **Re-dated 2026-12-04, 8:44 AM** (the owner: "update all dates in the roadmap for a more accurate timeline"; measured pace: TV 1.1 took midnight to about 10 AM, 1.11.1 4.4 h, 1.11.2 6.25 h; 62% of the week's usage used, reset Tue 8 Dec 5:00 AM). Still **on hold** until the owner's go. From a go: about 16 h (the 30-minute PiP trial, setup, then streams of about 12, 7 and 3 h side by side, plus the 2–2.5 h release tail). A release this size needs more usage than is left this week, so with a go now it's likely out **Tue 8 Dec, evening**, with 1.12.2 about 5 h after (1.12.1 became the poster fix of 2026-12-05). The old ETAs below (late November) were before Collections 2 and Silo went first. Before that: **On hold** (the owner, 24 Nov: "lets focus on this for now": 1.7.5, TV 1.0 and 1.8 first). The plan, unchanged (`briefs\180-plan.md`): the 30-minute PiP spike on 23 Nov beside 1.7.3; chapters and Report a problem may start on 23 Nov once 1.7.3 merges, if usage allows; PiP after the weekly reset. PiP waits for 1.7.3's stream C (`App.xaml.cs`, the main window), Report a problem for B (Settings). ETA: 25 Nov (24 Nov is full: 1.8 first, 1.7.5 beside it, and the 3 test slots and the CPU are the limit). If it is ready before the collections release, the two numbers swap. **Renumbered 2026-11-25** (was 1.9; Collections 2 goes first) |
| 1.16 | Silo, your way | **Decided 2026-12-11, 4:53 PM** (the owner: "yes", Silo first). Your Silo profile's own settings (77; desktop follows none today, TV 5), Silo's subtitle tools (sync, timing, search), and a connection-speed check like Silo's own apps; with the TV pair. `briefs\silo-first-gaps.md` | **1.16.0 RELEASED** 2026-12-20, 10:41 AM PT (tag v1.16.0). Collections page, merged: recency in ordering, an old-title cap, newest awards first, one shown-set per screen, Tonight's pick and rows of unwatched titles, with its gate check tonight116. Profile settings (5 of about 77) and the connection check are in Settings on main since 2026-12-21, for 1.21; the subtitle tools have an engine and no screen. TV pair: TV 1.5, not released (built on `wip/tv15-foryou`, unpushed). Then **1.16.1**, its fix release (fixes only; the Collections page's review findings and the 1.15 Still watching? queue). After 1.15 |
| Optimization | Memory first, then Rust | **Moved up 2026-12-18, 9:45 AM** (the owner: "bump up the optimization section"). Stage 0, no Rust: **built 2026-12-18, 10:40 AM** (GC settings, compacting trim when minimized or idle, shared strings in the index; 25,000 titles 451 to 236 MB, small library 204 to 167 MB). Stage 0b: Home's pictures and libmpv's start-up. Stage 1 (the index in Rust): no-go. Stage 2: the backend in Rust (about 20 MB, for start-up and package size too); stage 3 stays the 2.0 spike. Numbers: docs/OPTIMIZATION.md | **Stages 0, 0b and 0c RELEASED in 1.15.1** (2026-12-18, 4:47 PM; idle 451 to 233 MB at 25,000 titles; Rust index stage no-go). **The memory limiter and mpv's cache cap RELEASED in 1.20.0** (2026-12-20; Standard keeps up to 150 MB ahead, Small 75 MB; not checked on real 4K, Dolby Vision or a real network). **Left:** stage 2, the backend in Rust (about 20 MB), deferred. **Placed 2026-12-18, 5:15 PM:** the memory limiter and the cache cap go in **1.17** (a Settings feature, so not a 1.16.1 fix); the real 4K measurement runs whenever a QA server is up and does not block 1.16. |
| 1.16.1 | Fixes | 1.16's fix release: the Collections page's review findings and the queued 1.15 fixes (Still watching?: Continue at the very end can advance twice; stick drift counts as input). Fixes only | **Not started.** 1.20.0 shipped first and is the latest version, so this fix release needs a number above it |
| 1.17 | Silo, what's new | **Decided 2026-12-11, 4:53 PM** (the owner: "yes"). Silo's notifications, calendar, shuffle, reporting a problem with a title to the server's admins, and **On your other devices** (what plays on each of your devices, with Continue here; your own sessions only, Silo and Jellyfin, both apps; `briefs\remote-sessions-plan.md` option A) | After 1.16.1. **Also carries the memory limiter and mpv's cache cap** (moved from the 1.16.1 plan, 2026-12-18, 5:15 PM; prototype on wip/mem-limiter, needs the 4K measurement). **2026-12-20: the memory limiter shipped inside 1.20; the Silo extras in this row are not scheduled.** **2026-12-21: shuffle, the calendar and On your other devices built, engines and desktop screens, for 1.21; notifications, problem reports, and Silo's own calendar and session list wait for Silo's endpoints.** |
| 1.18 | Mini player and chapters | **Decided 2026-12-11** (was 1.16; Silo work goes first). Nixie's own window as an always-on-top mini player, Drive-in's chapter bulbs, Editorial's paused chapter column | After 1.17 **Shipped inside 1.20 (2026-12-20).** |
| 1.19 | Social | **Renumbered 2026-12-11** (was 1.15, then 1.16; Silo work goes first). **Renumbered 2026-12-05** (was 1.14; Fewer clicks goes first). **Renumbered 2026-12-04** (was 1.13; Silo extras go first). **Renumbered 2026-12-01** (was 1.12; Silo 2 goes first). **Renumbered 2026-11-28** (was 1.11). On Silo, Silo's watch-together rooms and shared collections are natural pieces of it. Friends and suggestions through the shared server, the Diary fixes, Discover extras | **Re-dated 2026-12-05, 1:49 PM**: still **on hold**; about 1 to 1.5 days after the Player (1.14), so likely the week of the Tue 15 Dec reset. **Re-dated 2026-12-04, 8:44 AM** (the owner: "update all dates in the roadmap for a more accurate timeline"). Still **on hold**. About 1 to 1.5 days after the player release, so likely **Wed 9 to Thu 10 Dec**. The "27–28 Nov" below was before Collections 2 and Silo went first. Before that: **On hold** (the owner, 24 Nov: 1.7.5, TV 1.0 and 1.8 first). **Research done** 2026-11-22 (`docs\reports\Nixie 1.9 social research.md`, local): an ordinary user can share a private playlist with chosen people on the same server since Jellyfin 10.9, no admin needed; a friend code covers users the server hides; 11 Diary findings are open (about 14.5 h); TVmaze, AniList and MDBList all allow a free app. **Decided 2026-11-22** (the owner, "Yes, all ten"; see "Decided for Social, 1.10" below; planned as 1.9 until 2026-11-22). About 64 h of agent work, 1 to 1.5 days in parallel streams after the player release (1.9), in the new usage week: about 27–28 Nov. **Renumbered 2026-11-25** (was 1.10) **Shipped inside 1.20 (2026-12-20).** |
| 1.20 | One release for four streams | The memory limiter (1.17), the mini player and chapters (1.18), Friends and Watch together (1.19), and a direct link that connects two PCs through their routers with no port to open | **RELEASED** 2026-12-20, 2:37 PM PT (tag v1.20.0). 1.17.0, 1.18.0 and 1.19.0 were never published on their own. Not checked: the direct link between two real routers. TV pair: TV 1.6 (proposed) |
| 1.20.1 | Fixes | The bugs found in a review of 1.16.0 to 1.20.0, and 1.20.0's five security fixes. Fixes only | **RELEASED** 2026-12-21, 4:15 PM PT (tag v1.20.1), built on GitHub. Open: the Minors at the top, the gate and the Sandbox upgrade test, and a TV pair |
| 1.21 | Friend inbox and link site | Add a friend by link; suggestions and watch invites that arrive on their own as sealed packs; a small free site. Design: `docs/FRIEND-INBOX.md` | **RELEASED** 2026-12-21, 11:45 PM PT (tag v1.21.0), built on GitHub. Before release: **built, on main, off until turned on.** The relay and the site are online. Left: the invite page's words when it ships, a run on two real PCs, the TV pair |
| Later | Command-line control | A `nixiectl` command on the PC and a local-only channel in the app, so Claude (or a script) can run the installed Nixie: what's playing, play and pause, seek, tracks, search, resume, update with resume at the same spot, logs with names masked, theme and accent. Never sign-in, servers, deleting or any secret. Nixie for TV matched over adb. | **Planning started 2026-12-09, 12:08 AM** (the owner: "Start planning full cli controls for you to control my nixie and everything like that full suite"). **Off by default, decided 2026-12-09, 12:17 AM** (the owner: "Off by default"): a switch on each device, turned on once. TV plan done (`briefs\cli-plan-tv.md` in the coordinator's folder: a locked provider reached only by adb, about 47 agent hours). Placement after the plan |
| 2.0 | Rust | A time-boxed spike, then go or no-go | **Re-dated 2026-12-04, 8:44 AM** (the owner: "update all dates in the roadmap for a more accurate timeline"): not scheduled. The spike is about 1 day (about 3 agent-days in parallel), whenever the owner picks it. Before that: the spike (about 1 day) in a scratch worktree, any day from the weekly reset (24 Nov); it conflicts with nothing but usage. If go, a rewrite of 1 to 2 weeks even at this pace |
| Fire TV | Fire TV | The same TV app on Amazon's Fire OS devices (not Vega OS, which runs no Android apps), **sideloaded only** | **Checked 2026-12-18: still not started** (TV 1.4 and 1.5 come first; the 8 Dec reset it waited for has passed). **Re-dated 2026-12-04, 8:44 AM** (the owner: "update all dates in the roadmap for a more accurate timeline"): not started. Its first step (F0, about half a day) waits for the Tue 8 Dec reset (this week's usage goes to 1.12; checked 8:58 AM), then it ships in the next TV release the owner signs. The "24–25 Nov" below is old. Before that: **Planned, sooner** (`Dev\nixie-tv\docs\FIRE-TV-PLAN.md`): its compatibility work (about half a day, on Android TV emulators: no device, no Appstore, at the owner's call) starts on a branch once streams T, R and M merge, after the weekly reset, instead of after TV 1.0 ships. The same GitHub APK with its updater. What an emulator can't prove is listed as known gaps. ETA: 24–25 Nov |

**The shorter timeline (the owner, 2026-11-22: "review the whole roadmap to shorten the timeline"; adopted: "Yes, with P1"):**
- **Each release's tail, about 2 to 2.5 hours instead of half a day:**
  - each stream is reviewed as it merges, not after all of them;
  - the bug hunt runs beside the last stream hour and the build;
  - the release build's own test run is the final pass (no full pass and then a rebuild of the same commit), and
    only the gates a fix touches run again;
  - fix rounds only for a Blocker or a Major in new code;
  - publish, then the owner's test copy, then the Sandbox;
  - no TV emulator or TV build on the PC during a desktop release build (that load once pushed verify-package's
    exit check past 20 s).
- **No serial gates between releases:**
  - 1.8 and 1.9 don't wait for TV 1.0 (different repositories; they share only the 3 test slots and usage);
  - Social's research ran first (done 2026-11-22);
  - the TV repository's contents are prepared beside the TV streams;
  - Fire TV starts once T, R and M merge;
  - the Rust spike runs any day in a scratch worktree.
- **Checked for overlaps:** a 1.8 or 1.9 stream starts only after the 1.7.3 stream that owns its files merges:
  - PiP waits for C (`App.xaml.cs`, the main window);
  - P1 waits for M1 and M2;
  - Report a problem waits for B (Settings).
  On TV, the Report a problem QR waits for D (diagnostics). Desktop final passes keep first call on the test slots.
- **The real limit is usage.** The weekly limit was at 71% on 2026-11-22 evening and resets 24 Nov at about 05:00. In
  order:
  1. the work in flight (1.7.3; TV's T, R, M and D);
  2. cheap work beside it (the PiP spike, Social's research);
  3. the heavy streams after the reset (1.8's collections P1, 1.9's PiP, the Rust spike, Fire TV).
  At 99% everything stops until the reset.

**Measured pace (1.5 on 2026-11-20, 1.6 and 1.5.1 on 2026-11-21, from the work ledger):**

| Step | Measured | Notes |
|---|---|---|
| A stream builds its items | **1 to 3.5 hours** (median about 2.5) | 1.5: search 1 h 55, updater 2 h 27, fixes 3 h 17, season 3 h 22, qacheck 3 h 21. 1.6: colpage 2 h 32, player 2 h 34. 1.5.1's fixes 1 h 07. Items once sized M to L each took one stream an afternoon |
| A review | **10 to 35 minutes** | One reviewer per stream, read-only |
| Fixing a review's Blockers and Majors | **1 to 2.5 hours** | Usually 1 to 4 Majors per stream |
| Integration, final pass, baseline and the release build | **about 2.5 hours** | 1.5: 17:54 to 20:30, every gate in four themes on both test servers |
| The bug hunt | **25 to 70 minutes** | Beside the final pass |
| The Sandbox upgrade test and publishing | **about 30 minutes** | When Sandbox works; on 2026-11-20 it stuck until a PC restart, which moved 1.5.0 to the next morning |
| **A feature release, end to end** | **about 9 to 10 hours of work**, so about a day | 1.5: launched 11:39, release build at 20:30, published the next morning (the Sandbox restart). 1.6: launched 08:12, published 17:50 the same day |
| **A fix release** | **about half a day** | 1.5.1: launched 08:12, fixes in at 09:19, review and hunt by 10:26. 1.6.1: launched 18:10, published 00:16 (about 6 hours, with the hunt beside the build) |

**What actually limits the pace:**
- **Usage:** on 2026-11-20, 1.5 took the weekly allowance to 100% and the owner reset it by hand; on 2026-11-21, after
  the reset, eight agents ran at once from about 15%. More parallel streams spend it faster, not slower.
- **The 3 off-screen test slots:** every stream's harness runs, the final passes, and now the TV emulator share them.
  Waits of up to 30 minutes were seen, and one hunt probe gave up waiting.
- **The owner's own steps:** hand checks, a restart when Sandbox sticks, the TV session, the release key, registrations
  (Trakt), and decisions (the skip questions, social).

**Split (owner, 2026-11-20: "Yes, split it"):** the second review found 1.5 too big at about 40 items, with four streams
editing the same files. 1.5 now ships search, the updater and the fixes; the top bar, tidy names, collections and the
Collection page become 1.6.

**Hotfixes:** a Blocker ships right away as a 1.x.y hotfix. Everything else waits for the next planned release.

## Release rules (from 1.6; the owner, 2026-11-20: "yes")
The owner noticed that fixes kept pushing features down the road, and that releases were mostly fixes. 1.5's running
fix streams finish as planned. From 1.6:
1. **Two kinds of release:**
   - **feature releases** (1.6, 1.7, …) carry their planned features only;
   - **fix releases** follow each feature release and clear its fix queue: 1.5.1, then 1.6.1, 1.7.1, and so on (the
     owner, 2026-11-21: "shouldnt there 1.5.x fix builds?"). A fix release runs as one stream beside the next feature
     release's streams; when usage is short the feature gets it first, and what a fix release doesn't finish moves to
     the next one.
2. **Every finding is triaged** (reviews, bug hunts, the owner's reports):
   - a **Blocker** ships right away as a hotfix;
   - a **Major in the feature's own new code** is fixed before that feature merges;
   - **everything else**, including old bugs a review or hunt turns up, goes to the **fix queue** (a section in
     KNOWN-ISSUES) for the next fix release, and doesn't hold the feature.
3. **Features get usage first.** When usage is short, fixes outside the feature wait, not the feature.
4. **A release ships with its known Minors listed** in KNOWN-ISSUES, instead of fixing them all first.

**In practice:** reviewers and the pre-release hunt label each finding Blocker, Major-in-new-code or queue; streams fix
only the first two; the integrator moves queue items into KNOWN-ISSUES' fix queue.

5. **Only the checks that matter, every time** (the owner, 2026-12-08 7:20 PM: "We should probably only do the checks that matter all the time", after a 257-job full gate in four themes ran for hours):
   - Run the checks for **what the change touches**, and in all four themes only **where two changes meet**. Everything else runs once, in Classic.
   - **Don't run a check again** when it already passed on the same tree, for example a stream's own checks after a merge whose tree check matches.
   - **A failure that passes when run alone** is a flake: rerun only that check alone, never the whole gate.
   - **The basics gate on the release package stays** for every release (design rule 12).
   - **Full four-theme gates** only when the owner asks, or when a change touches shared code: the player, the bridge, the shell or navigation.

## 1.4.1: Continue Watching (released 2026-11-20)
- **A rewatched show comes back.** Up next now asks for rewatches. Jellyfin 12.4 keeps an episode marked watched while
  it's rewatched, so in-progress watched items stay in Continue Watching. A show appears once across both rows.
- **Home updates the moment the player closes,** then confirms with the server.
- **Faster season switching:**
  - seen seasons ask the server nothing;
  - the seasons on either side load ahead;
  - the last click wins;
  - Classic's and Drive-in's season buttons keep the keyboard on the current season;
  - Editorial downloads each still once.
- **The local Jellyfin test servers' tools** (`tools\qa-servers\`).

## 1.4.0: Consistency (released 2026-11-20)
The full list is CHANGELOG `## 1.4.0`:
- filters you can see, a sort that names its direction, one A to Z, poster sizes and a list view;
- one Collection page, and "Part of" on film pages;
- every library as a top-bar tab with one lit destination;
- one accent and one highlight per meaning, and one button system;
- Up next and Chapters in every theme;
- a film page opens on Play.

**Late fixes:**
- the crash on Back to a Collection page;
- pages taking the keyboard;
- YouTube trailers (Error 153);
- **big libraries load a page at a time.** A 25,842-film library used to time out and never load.
- Editorial's freeze after a far scroll, and its leftover brief pauses;
- **the contrast floor** (plan item 3, never assigned until the roadmap review found it):
  - Drive-in Light's top bar at 4.5:1 (DI-B1, a Blocker in the default theme);
  - plates under Cinematic's controls on artwork (C-M2, C-M9);
  - a test over the worst-case art in all four themes.

**Checks by hand at release:**
- in the player, press Space before any click, then move the mouse;
- Esc inside YouTube's player;
- a real trailer plays.

## 1.5: Search and updates (released 2026-11-21)
Three parallel streams (search, the updater, fixes), each owning its files, as in 1.4.0. The musts go first.

**Progress (2026-11-20, 13:30):**
- **Search is done** (7 commits, in review; 14:45):
  - the why: Jellyfin 12.4 caps a search's total at 3 times its limit, and its built-in search can't match 300 films
    for "it's always sunny", so the owner's server must run a looser search plugin (`docs\research\search.md`);
  - the test servers now hold a "QA Search" library of 3,035 films and 29 shows;
  - its live check passes 12 of 12 on both test servers.
- The search review found no Blocker but three Majors, which the search stream is fixing before the merge:
  - "star" put *Starman* above *Star Wars* (word breaks);
  - the test servers' smoke check broke on the new library;
  - checks reported but never rerun.
- **The updater is done** (9 commits, in review; 15:15). All ten items are in, including the Sandbox test script,
  which so far has only run as a dry run. The keyboard check passes in all four themes. Its review found no Blocker and
  a sound download path. The one Major is fixed: a failed install turned back into "ready" and reinstalled silently at
  every close.
- **The fixes stream is done** (in review; 15:45):
  - the Alt ding is gone: Alt+Enter and Alt+X now get a silent answer;
  - T5 is fixed at launch and after a page change;
  - the rewatching switch;
  - the button leftovers.

  Its review found two Majors, being fixed: the rewatching switch took up to 5 minutes to reach Home, and a server
  behind a reverse proxy counted as local. Local or remote is now decided from the server's address alone.
- **Search and the updater are merged** into the 1.5 branch, and it builds clean (16:40).
- **Qacheck is done** (in review):
  - a playlist now plays as a playlist on both test servers (Play used to queue the first episode's show);
  - the sub-path and trailing-slash cases pass;
  - the fake server refuses the old token forms.

  Found, not fixed (the track code): a track change during a transcode reports a second start.
- **Season is done** (in review): season switching is about twice as fast, with pictures arriving with the rows. For
  example, Drive-in's next season went from 448 ms rows and 1.24 s pictures to 290 ms for both.
- **The owner reset the weekly limit at 100%** (17:00). Fixes and season finished their review fixes: no Blockers, all
  Majors fixed. Qacheck is fixing the transcode's double start, which was already in 1.4.1 and inflates play counts on
  the server.
- **The integration has started** (17:20): it merges fixes, season and qacheck, sets version 1.5.0, and runs the final
  checks. A performance baseline is new this release: start-up, first Home paint and memory, for 1.4.1 against 1.5.0.
  Then the release build, the bug hunt, the Sandbox upgrade test, and publish.
- **All five streams merged**, and version 1.5.0 is set (18:00).
- **The bug hunt found no Blocker** (`docs\reports\Bug hunt 2026-11-20 (1.5.0).md`). It found 3 Majors, all older than
  1.5:
  - Classic Home's error notice drawn under the top bar;
  - a refused sign-in reading as a dead server;
  - Enter, Enter on a show going back.
- **Its 8 Minors:** 5 are new in 1.5, among them:
  - "With <name>" opening on Back;
  - a home server reached by name counting as remote;
  - a test-only install switch working in release builds.
- **The owner: "Ship now, queue them"** (2026-11-20, 18:30). 1.5.0 ships without the fix round:
  - all 11 hunt findings go to KNOWN-ISSUES' fix queue for 1.6.1, and the noticeable ones are listed as known issues in
    the 1.5.0 notes;
  - the fix round had already committed fixes for 8 of them (m1–m6, m8, M1 and M3) before it stopped, but not finished
    their tests. They're kept on `wip/150-huntfix` as the start of 1.6.1;
  - M2 (a refused sign-in) and m7 (search and home videos) have no fix yet.
- **The final pass passed** (overnight): the keyboard check in all four themes, the contrast floor, 40 of 41 theme
  scripts (Cinematic's placeholder check at 1920 wide fails the same way in 1.4.1), search, playlists, a transcode and
  the smoke check on both test servers, both UI suites, Core, and the end-to-end and bridge checks. The release package
  passed its 121 checks, and Defender found nothing.
- **The first baseline** (median of 5 runs, 1.4.1 against 1.5.0): the window shows in 962 against 1,016 ms, Home first
  paints in 1,132 against 1,138 ms, and memory after the browse script is 575 against 584 MB (`docs\RELEASE.md`,
  "Baseline").
- **The Sandbox upgrade test didn't finish.** It installed 1.4.1 as a standard user, then stopped on a bug in the test
  script, not in Nixie: Windows PowerShell won't start a program with an empty argument list (fixed on main). The second
  try found Windows Sandbox itself stuck, which only a PC restart clears.
- **The owner: "Publish now"** (2026-11-21). **1.5.0 is released**
  (github.com/mbustos27/nixie/releases/tag/v1.5.0). Its notes say the upgrade test is still to run.
- **The Sandbox upgrade test passed** (2026-11-21, 07:45 to 07:53, after the owner's restart). As a standard user:
  1.4.1 installs and copies the Seaglass folder; 1.5.0 installs over it by the old flow and keeps the data; 1.5.0's
  Restart to update installs the test build and opens Nixie again, once. No 1.5.1 needed. The test's own three faults
  (a log check that a quiet start can't meet, results lost to a Windows PowerShell 5.1 quirk, the tester's exit code)
  are fixed on main with a permanent check. Still to watch: the "Updated" notice, first seen for real on 1.5.0 to 1.5.1.
- The fixes stream finished the backend and privacy items in its first half hour:
  - private certificates;
  - split-season anime;
  - "Search online";
  - chapters retry;
  - BH-140-m5;
  - no `checkip` call;
  - the Jellyseerr inventory.

  BH-140-m8 had already been fixed in 1.4.0.
- To ship sooner (owner: "Yes, split it"), the rest of fixes runs in three streams:
  - **fixes:** the Alt ding, T5, the rewatching switch, the button leftovers;
  - **season:** the season-speed leftovers;
  - **qacheck:** real playlists and a transcode on the test servers, the sub-path and trailing-slash checks, the fake
    server's strict auth.
- **The Alt ding went first.** Off-screen test runs were making Windows' error sound on the owner's PC.
- **Usage:** the owner resets the weekly limit by hand when it reaches 100%.
- **Target:** late on 2026-11-20, or 2026-11-21.

**Search stream (a must for 1.5, owner 2026-11-19: "search is pretty bad")**

On the owner's server, "it's always sunny" gives "Movies (100 of 295)": a fixed Movies group first, full of unrelated
films, with the show itself nowhere in view.

Today each type is asked separately (`/Items?searchTerm=`, `Limit=100`, no sort), and the groups always come in a fixed
order (`JellyfinClient.Search`, `SearchResultsViewModel`). The UX review's CL-m9 is the same finding.

- **Best match first:** an exact or near-exact title of any type leads as a top result. The groups follow in the order
  of their best match, not Movies first.
- **Ranking on the PC:** a whole title beats a title's start, which beats all the words, which beats some of them.
  - Apostrophes, punctuation and accents count as equal ("it's" = "its").
  - Original and sort titles count too.
  - Episodes lead to their show.
- **Weak matches stay out of the way:** show the strong matches, then "N weaker matches" on request, not 295 films.
- **Type chips:** All, Shows, Movies, Episodes, Collections.
- **Ask the server better before ranking** (review 2026-11-20). Re-ranking the server's first 100 per type can't
  surface a title the server never returned, so query Shows and `/Search/Hints` first, merge them, then rank.
- **Find out why the server returns 295 films:** compare `/Items` and `/Search/Hints` on the local test servers (10.11
  and 12). The test servers hold about 1,100 items, so first seed a few thousand titles there, including near-misses
  like "It's Always Fair Weather".
- **People:** a person result opens a "With <name>" list, a library filtered by that person, until the person
  collections arrive. People search for actors.
- **Tests:**
  - a fixture of tricky titles (apostrophes, "The", numbers, unicode, one-word titles);
  - a live check on the test servers, with the large seeded library;
  - search keeps its keyboard rules (Ctrl+F, /, Down into the suggestions, Enter, Esc).

**Updater stream (a must for 1.5, owner 2026-11-20: "definitely add to the roadmap a more responsive in app updater")**

What it does today:
- **Checking:** 20 s after start, then once every 24 hours while Nixie is open (`UpdateNoticeService`,
  `UpdateGate.Interval`), so a release published while Nixie is open waits up to a day.
- **"Download and install":** downloads the whole installer before showing anything, runs msiexec with its full window,
  and closes Nixie without reopening it.

The plan:
- **Find updates sooner:**
  - every few hours while Nixie is open;
  - when the window comes back after a while (focus, waking from sleep);
  - within GitHub's 60 requests an hour, honouring its Retry-After.
- **Show every step** (owner: "things like download progress time and other things otherwise now you just click check
  update and wait"):
  - **Check now:** says it's checking ("Checking for updates…"), then answers at once: "You're up to date · checked just
    now", "1.4.2 is available · 187 MB", or the reason it couldn't check.
  - **Downloading:** a progress bar with MB done of total, speed, time left, and Cancel.
  - **Then:** "Checking the download…", "Ready to install", "Installing…", each named as it happens.
- **Get it ready in the background:** download as soon as an update is found (a setting), with the same progress where it
  shows (Settings, the notice). Check it against its `.sha256` **and** against the digest GitHub's API reports for that
  asset, since the hash file sits beside the installer. There's no code signing.
- **One click:** "Restart to update" closes Nixie, installs quietly, and reopens Nixie where you were. "Install when I
  close Nixie" stays an opt-in, off by default. That the per-user installer needs no admin prompt is unproven until the
  Sandbox test shows it.
- **Afterwards:** "Updated to 1.x · What's new", with the release notes in the app.
- **Failures** say what went wrong, with Retry, and the release page as a fallback.
- **Tests:**
  - a fake release that appears while Nixie is open is found within the new interval;
  - progress, a checksum mismatch, and a resumed download;
  - the install-and-reopen handoff proven in Windows Sandbox (on since 2026-11-20), never in the owner's account.
- **The new updater can't update itself into 1.5** (review 2026-11-20). 1.4.1 users reach 1.5 through the old flow,
  which closes Nixie without reopening it. The Sandbox test covers both legs:
  - 1.4.1 to 1.5, the old flow;
  - 1.5 to a test build numbered higher, the new flow.

  The first real-world use of the new flow is 1.5 to 1.5.1, so watch it.

**Fixes stream** (bug hunts and the library review):
- **Private certificates:** a server with a private or company certificate plays, not only browses. Check both the
  backend's TLS and libmpv's.
- **Split-season anime** get the right skip times.
- **mpv's controls:** no "Search online" for subtitles, and no bundled subtitle key.
- **One-click updates** survive a repository rename.
- **The ledger's minors:**
  - collections and playlists of home videos or music videos (BH-140-m5);
  - a failed chapters fetch lasting all session (m7);
  - the Collection page unsubscribing (m8).
- **Season pages, the rest of the speed work** (after 1.4.1):
  - stills that arrive 0.4–0.9 s after the rows;
  - Drive-in's 0.4–0.7 s to build its rows;
  - a new season page waiting for the season item;
  - a far season costing a round trip.
- **T5:** Home never wears both the focus box and the underline at launch.
- **No Windows "ding" on Alt shortcuts:** Alt+Enter likely plays Windows' error sound, because the window has no menu
  to handle Alt+key (`WM_MENUCHAR`). Nixie should swallow it. Found 2026-11-19 while tracing system sounds during
  keyboard-matrix runs; not yet confirmed.
- **The button review's leftovers** in KNOWN-ISSUES.
- **Privacy:**
  - stop the backend's `checkip.amazonaws.com` lookup on every play (an upstream jellyfin-mpv-shim habit). Ask the
    server for its own address instead, or drop the check;
  - take stock of what the bundled Jellyseerr plugin calls before 1.7 promises "nothing about you leaves the PC".
- **Real playlists and a transcode through Nixie itself** on the test servers. The servers' own smoke checks pass, but
  Nixie's playlist page (the old X2 Blocker) has never run against a real server.
- **Checked:** a reverse proxy on a sub-path, and an address ending in "/".

**Test tooling, in place:**
- off-screen test runs 3 at a time;
- local Jellyfin test servers 10.11 and 12 (`tools\qa-servers\`);
- the fake server refuses what Jellyfin 12 refuses, and gets one owner, since the desktop streams and the TV app all
  change it.

**New checks from 1.5 on** (see "Every release"):
- real-server checks;
- the upgrade test in Windows Sandbox;
- accessibility by hand;
- the performance baseline.

## 1.5.1: Fixes (released 2026-11-21)
The first fix release (the owner, 2026-11-21). One stream from v1.5.0 (`wip/151-fixes`), with 1.5.0's gates: the full
suites, a review, the bug hunt, the release build, and the Sandbox upgrade test from 1.5.0 to 1.5.1, the first real
check of the "Updated" notice.
- **The bug hunt's fixes already written** on `wip/150-huntfix` (M1, M3, m1 to m6, m8): finish their full suites and
  harness runs, review them, one revert check per fix.
- **The two the fix round didn't reach:**
  - M2: a refused sign-in reads as a dead server (and the per-PC device id behind it);
  - m7: search doesn't find home videos, music videos or audio.
- **Sunny's learned "Skip intro" at 0:00:** skips 10 s or more apart mark the show as "moves", and its fixed spot is no
  longer offered.
- **If small:** Display's date-added choice, show-level anime ids for seasons 2 and on, sentence case for row names.
- **Usage:** 1.6 gets it first. Anything not ready by 1.5.1's build waits for 1.6.1.

**Progress (2026-11-21):**
- **The fixes are in** (09:15, 14 commits): the hunt's fixes, M2 (sign in again; a device id per copy, and a 1.5.0
  sign-in still works), m7 (search finds home videos, music videos, albums and songs), Sunny's "moves", Display's
  date-added choice and show-level anime ids. Version 1.5.1 is set. The suites pass, and the sign-in check passes in
  all four themes on both test servers.
- **The Sandbox test gains a leg** where 1.5.0's own Restart to update installs the real 1.5.1 and must report
  "Updated".
- **Left for 1.6.1:** sentence case for row names (61 names across 16 test scripts, over the hour's limit) and the
  episode search for "With <name>".
- **The review and the bug hunt found no Blocker** (`docs\reports\Bug hunt 2026-11-21 (1.5.1).md`). Three Majors in
  this release's own code, being fixed:
  - "moves" was judged across seasons, so a show whose intro sits elsewhere in season 2 would lose its learned Skip in
    every season. It's judged within a season now;
  - search offered songs and albums, but an album can't play yet. Music leaves search for 1.5.1 and comes back with
    playback in 1.6.1;
  - the Sandbox test's new leg looked for `Updated` without the quotes Nixie's log puts around it.
- **The rest go to 1.6.1's queue,** among them: the saved-password sign-in has no test; the live-updates connection
  keeps redialing with a refused sign-in; a portable copy counts as a new device; time watched is lost when the sign-in
  ends mid-playback.
- **The final pass passed** (14:00): the keyboard check in all four themes, 43 of 44 theme runs (Cinematic's placeholder
  check, the 1.5.0 issue), every run on both test servers, both UI suites, the backend and the bridge. The release
  package passed its 121 checks, Defender found nothing, and 1.5.1 measures the same as 1.5.0 in the baseline.
- **The Sandbox upgrade test passed every check** (13:58 to 14:12, as a standard user): 1.5.0 to 1.5.1 by the old flow,
  1.5.1's own Restart to update, and, the first real check of it, **1.5.0's Restart to update installing 1.5.1, which
  opens again and logs "Updated"**.
- **1.5.1 is released** (2026-11-21, 22:19 UTC; github.com/mbustos27/nixie/releases/tag/v1.5.1), squashed onto
  main as `fa95aa0`.
- **From launch to release:** about 6 hours (08:12 to 14:19): fixes 1 hour, review and hunt 1 hour, their fixes and the
  final pass with the build about 3.5 hours (the test slots were shared with six streams), the Sandbox test and
  publishing 30 minutes.

## 1.6: Collections (released 2026-11-21)
**Started 2026-11-21** (the owner: "Start 1.6"), every branch from v1.5.0:
- the top bar, collections and colpage streams;
- **theme polish goes to colpage,** which already owns the Collection page, the library pages and their headers;
- the skip stream: step 0 and the skip rules first. Until the owner answers its open questions (below), it builds the
  plan's defaults: a Skip button, not skipping by itself, and rules per show;
- Google TV phase 0 beside them (below);
- **the player stream** (added the same day; below).

**Player: quality and playback stats (added 2026-11-21, about M, a stream of its own).** The owner: "we need to be able
to adjust the quality of the stream adjust bitrate that kind of things and also have a little activatable for nerds
window like in youtube that is toggleable in the settings it will be a button thats toggleable".
- **Quality, in every theme's player:** Auto (today's behaviour and the default), Original (direct play, no transcode),
  and caps like Jellyfin's own list (about 120, 80 and 60 Mbps for 4K; 40, 20, 10 and 8 for 1080p; 6 and 4 for 720p;
  3 and 1.5 for 480p). The menu says what's playing now ("Direct play · 1080p · 12 Mbps", "Transcoding · 8 Mbps") with
  the server's reason. A change picks up at the same position as the same viewing, through a new `set_quality` bridge
  command (the backend can already renegotiate: the shim's `trs_ovr`). Settings: a default for home and one for away,
  using 1.5's local or remote rule.
- **The owner's server isn't theirs:** a lower quality makes it transcode, and their account may not be allowed to. A
  refusal is said in plain words and playback goes on. Nixie never moves the default away from Auto by itself.
- **Playback stats** (Nixie's own name, not YouTube's): a Settings switch, off by default, puts a button in the player
  that opens and closes a small glass panel over the video, in each theme's style. It shows the play method and the
  server's transcode reasons; the container; video codec and profile, resolution (source to output), frame rate, HDR
  and hardware decoding; dropped and delayed frames; audio codec, channels, sample rate and track; the subtitle
  format; the server's and the measured bitrate; buffer ahead (seconds and MB) and network speed; local or remote and
  the mpv version. It updates about once a second while open and reads nothing while closed. A Copy button for bug
  reports never includes the token. A toggle key that clashes with no other.
- **Gates:** the keyboard matrix in four themes, contrast, shots, the QA servers (one transcode, one direct play), and a
  review (the bridge and player files are sensitive).
- **Shares the player controls, Settings and the bridge with the skip stream:** each keeps its own marked blocks, and
  the integrator merges them one after the other.

The top bar, tidy names, collections and the Collection page touch the same pages (the Collection page, its cards and
chips, the top bar's Collections destination, the fake server), so they're built together. Theme polish joins them
(release rules, 2026-11-20), since it's on the same pages.

**Theme polish** (was 1.6.1):
- **Drive-in's own look** on the Libraries and Collection pages.
- **Editorial's list view** (from the backburner).

**Top bar stream** (decided 2026-11-19):
- favourite libraries in the top bar, starting from the pins 1.3 users made, which are still stored
  (`TopNavigation.cs`, `PinsSetting`);
- one Collections destination;
- a "Libraries ▾" with a single meaning.

**Collections streams** (`docs\reports\Nixie smart collections plan.md`, phases 0 and 1):
- **Check the data first:** run `live-server-index.ps1` on the test servers. Ship each kind of collection only where most
  titles carry its data (TMDb collection ids, keyword tags).
- **Tidy collection names:** "[HUB] Marvel" shows as "Marvel". Titles like "[REC]", "+1" and "#Alive" stay as they
  are. The owner's server also names **libraries** "[HUB] Trending Movies", "[HUB] Kids Movies" and so on, and they fill
  the top bar. Tidy library names the same way.
- **The collections:**
  - franchises, decades, directors, actors, studios, genre mixes and keywords like "Heist";
  - "Highly rated and unwatched", short films and unfinished series.
- **Where they show:**
  - one Collections page;
  - up to three Home rows;
  - a presets strip in each library;
  - "Save as collection".
- **The Collection page and cards:**
  - one meaning per card chip (LB1);
  - one Unwatched control (LB2, LB3);
  - a header backdrop and a themed header (C1, C5);
  - room for titles in Drive-in and Editorial (L2, C4, LB4);
  - a long Play label no longer pushes Shuffle off the line (C6);
  - no "6 films" three times (C2).
- **"Save as playlist":** an explicit button that copies a Nixie collection to the server as the user's own playlist.

**Skip repeated extras (proposed for 1.6, 2026-11-20; plan written):**
- **What the owner sees:** on their server, "What We Do in the Shadows" episodes carry FX network extras (bumpers,
  promos) baked into the files. The owner: "we need a way to like cut a general bit i guess or learn what we skip".
- **What Nixie has today:**
  - **it already learns one skip:** a forward jump of 30 to 150 s in an episode's first 10 minutes is offered as "Skip
    intro" on that season's later episodes. Nothing shorter or longer, nothing at the end or mid-episode, one per
    season, and none once the server, the chapters or the online lookup gave an intro;
  - it reads the server's own "Commercial" and "Preview" segments, but they're off with no switch in Settings, and the
    owner's server likely marks none. The owner isn't an admin there, so a server plugin (Intro Skipper) is out.
- **Recommended** (a stream of its own: the player, Settings and the backend's skip files, none of the collections
  work's):
  - **Step 0 (S):** a Settings switch for the server's ad and preview segments, and file chapters named like
    "Commercial" or "Ad break" count as ads.
  - **Skip rules (M):**
    - a per-show **"Skip this part every episode"** the user marks once in the player, measured from the start or
      before the end;
    - **learned skips:** after the same skip in two episodes of a show, Nixie asks "Skip this every episode?";
    - kept on the PC per server, user and show, shown with the Skip pill every theme already has;
    - Settings' "Learn intros from my skips" becomes "Learn skips from my seeks", with a list of rules to forget.
  - **The bridge** (`docs\BRIDGE.md`): commands to list, add and forget rules, a `skip_suggestion` event, and a
    `"rule"` segment source.
- **Release fit (release rules: a planned feature, so a feature release):** all of it is 1.6's skip stream, a stream of
  its own (about L): step 0 (S), the skip rules (M) with their margin (S), then audio-matched intros (M). What doesn't
  fit becomes the first item of 1.7, not a 1.6.x.
- **Intros that move (the owner, 2026-11-20):** "certain shows such as its always sunny in philadelphia has the title
  theme at random points in the first 6-7 minutes". The intro follows a cold open whose length changes every episode.
  - **Position rules can't catch it,** and today's learned skip misleads: it offers the last episode's spot during the
    cold open, and a skip elsewhere never corrects it that season. The fix (S; in 1.5.1 since 2026-11-21, and kept by the
    skip stream's rewrite): skips 10 s or more apart mark the show "moves", and its fixed spot is no longer offered.
  - **Evidence (the owner, 2026-11-20):** "Skip intro" shows on Sunny today, "but its sometimes right at the
    beginning", where pressing it skips the cold open. Most likely the learned skip (a forward jump near 0:00 in an
    earlier episode of that season); chapters, TheIntroDB or the server can also put an intro at 0:00. The pill's
    tooltip tells them apart, as does whether it shows before any skip in a season, and Settings > "Forget learned
    intros" removes a learned one. Workaround until 1.5.1: forget learned intros, and turn learning off. It's in
    1.5.1, not a hotfix: it's a button that never skips by itself, and seeking back undoes it.
  - **Try first, no build:** turn on "Look up intros online". TheIntroDB has Sunny with a time per episode (checked:
    S1E1 1:44–2:12, S5E3 1:37–2:08, S12E1 2:07–2:31), but its times are for its own copy, so a bumper before the
    episode in the owner's files would make them early. A constant shift can be taught by one correction (S).
  - **Audio matching becomes a real need** (M, 1.6's skip stream, after the rules): learn the theme's sound once, from
    a skip or a mark, out of what mpv has already read ahead; recognise it in later episodes in the first 10 minutes,
    so the Skip pill shows at the title card. No extra download beyond normal playback. Costs a fingerprint tool
    (`fpcalc`, a few MB) in the installer and temporary files during those 10 minutes.
  - **The two-day spike moves ahead** (S): a test tool and generated media on the local test servers, no shipped
    files. It checks whether mpv can save the read-ahead audio only, how far ahead it reaches, the tool's speed and
    licence, and hits and false hits. It runs once usage allows (1.5 has the usage until it ships).
  - Scanning whole episodes stays out: gigabytes from a server that isn't the owner's.
- **Plan:** `docs\reports\Nixie repeated extras skip plan.md`.
- **The owner answered (2026-11-20): the extras sit before and after the episode**, not mid-episode.
  - So the skip rules cover them: two rules per show, one measured from the start and one from before the end.
  - The audio-matching spike isn't needed for this case (Sunny's moving intro needs it; above).
  - Today's learned skip can't catch either part: it only looks in the first 10 minutes, for jumps of 30 to 150 s, and
    stops once an intro is known.
- **The owner's second answer (2026-11-20):** the extras' length **varies a bit** from episode to episode. A rule with a
  fixed end would land a little early, showing some promo, or a little late, cutting the episode. So the rules get a
  margin (proposed, adds about S):
  - **a Skip button by default,** not skipping by itself, so the viewer sees where it lands;
  - **the end snaps** to the nearest black frame or silence within a few seconds of the rule's end. It reads only that
    stretch of the file (a few MB), never the whole episode;
  - **each correction teaches the rule:** a seek back or forward right after a skip moves the rule's end.
- **Still to ask the owner:**
  - whether the player's Chapters list shows a chapter at the extras or at Sunny's theme;
  - a Skip button, or skip by itself;
  - one rule for the whole show, or per season;
  - Sunny's 0:00 "Skip intro": what its tooltip says, and whether it's gone after "Forget learned intros";
  - with "Look up intros online" on, whether it lands on Sunny's title card;
  - a fingerprint tool in the installer, and temporary files while watching: OK?

**Released (2026-11-21):**
- **Five streams** were reviewed with no Blocker, and every Major was fixed: the top bar, collections, the Collection
  page with theme polish, skipping repeated parts, and quality with Playback stats. They were then integrated with 1.5.1:
  1.5.1's per-season rule for intros that move now runs inside the skip learner.
- **The final pass:**
  - the keyboard matrix (2,314 rows) and the contrast floor (4,408 labels), in all four themes;
  - both QA servers, e2e and the bridge smoke test;
  - 54 of 58 theme runs; the 4 that failed are queued for 1.6.1;
  - the integration found one gap and fixed it: a Nixie collection's page showed neither "Made by Nixie" nor where it
    came from.
- **The package:** verify-package passed 121/121, and Defender found nothing (22 minutes). The baseline matches 1.5.1,
  except that Home's first cards come about 115 ms later.
- **1.6.0 is released** (2026-11-22, 01:50 UTC, which is 17:50 on 2026-11-21 in California;
  github.com/mbustos27/nixie/releases/tag/v1.6.0). It was squashed onto main as `ab57230` and tagged `v1.6.0`.
  Its 8 assets match their digests. It was published before its Sandbox upgrade test, at the owner's call (Decided,
  below); the test from 1.5.1 runs right after.
- **After publishing:** the bug hunt and a review of the three integration commits found no Blocker. Their findings
  are in 1.6.1 (below).
- **The Sandbox test's first run:** legs 1 and 2 passed every check (1.5.1 to 1.6.0 by the old flow, and 1.6.0's own
  Restart to update). Leg 3 failed on a fault in the test: it started 1.5.1's install switch without the test's marker,
  which 1.5.1 itself requires. The fix is `f71865a`, with a test.
- **The Sandbox upgrade test passed every check** on its second run (18:08 to 18:20, as a standard user):
  - 1.5.1 to 1.6.0 by the old flow;
  - 1.6.0's own Restart to update;
  - **1.5.1's Restart to update installing 1.6.0, which opens again and logs "Updated"**.

  The release notes say so.
- **From launch to release:** about 9.5 hours (08:12 to 17:50). The streams took about 4 hours; reviews and their
  fixes about 2.5 hours. Integration, the final pass and the build ran alongside, about 5 hours, sharing the test slots
  with the TV work. Defender took 22 minutes.

## 1.6.1: Fixes (released 2026-11-22)
- **Released 2026-11-22 00:16:** https://github.com/mbustos27/nixie/releases/tag/v1.6.1 (squash c7182f6, tag
  v1.6.1, 8 assets matching their digests).
  - **Each stream's review:** no Blocker or Major. Their Minors were fixed before the merge: a crumb test on the real
    navigation service, tidy names before the list is read, a separate device id per install kind, the locked id file,
    a skip rule added inside its part, the snap at below-normal priority.
  - **The bug hunt beside the build (the owner: "Hunt beside the build"):** no Blocker or Major; four items queued for
    1.7.1. The device id held in every case tried, and the skip snap found the cut in 0.6 s with no mpv on the PC.
  - **The final pass:**
    - the keyboard matrix (2,322) and the contrast floor (4,408 labels);
    - 62 of 63 theme runs green (the one left is Cinematic's old skeleton), all QA runs green;
    - Core 5,141, UI 1,621, the backend with only its 8 known environmental failures;
    - verify-package 134/134, with the new skip-snap and install-switch checks;
    - Defender clean.
  - **The Sandbox upgrade test passed before publishing** (23:55 to 00:08), all three legs, ending in 1.6.0's Restart to
    update installing 1.6.1, which said "Updated".
  - **Launch to release:** 18:10 to 00:16, about 6 hours.
  - **An owner finding** (no link from an episode to its series or season) shipped as a known issue. It's fixed in 1.7.
- Clears the fix queue in KNOWN-ISSUES: the Minors and old bugs that 1.6's reviews and hunt put there, and the owner's
  reports. No features.
- Also anything 1.5.1 didn't finish. (1.5.0's own queue moved to 1.5.1 on 2026-11-21.)
- **What 1.6.0's checks found** (2026-11-21, after publishing; no Blocker):
  - **the bug hunt:**
    - skip rules never snap to the cut on most PCs, because snapping needs a separate mpv that the package doesn't
      include;
    - collections whose tidy names match read the same outside the Collections page;
    - three smaller items;
  - **the review of the merges:** "See all", then Back, then the same "See all" does nothing (an older cause, which
    also affects the library tabs), plus four smaller items.

  The two hunt Majors are in the release's Known issues.
- **Started 2026-11-21 18:10, in three streams** (brief `briefs\161-fixes.md`):
  - **navigation and collections:** Back, tidy names everywhere, seasonal rows by the local date, Save as playlist,
    release-notes focus, the top bar's and collections' queue;
  - **skipping and the player:** snapping with the shipped libmpv, 1.5.1's "moves" marks kept through forget and undo,
    migrating once, the skip and stats queue, the sign-in ending mid-playback;
  - **the older queue:** the device id kept in the data folder, the sign-in-ended leftovers, Display's Save, "/" in
    search, guest roles in "With <name>", the Collection page's queue.

  Then one review as integration starts, a short bug hunt beside the integration and the build (Decided), the Sandbox
  test and publishing.
- **Not in 1.6.1:** sentence case for Home's row names (61 names in the test scripts), and music in search with playback
  (a feature, for 1.7).

## 1.7: Discover (released 2026-11-22)
Plan phases 2 and 3 (`docs\reports\Nixie smart collections plan.md`). Each source is off until the user turns it on. Nixie fetches public lists and matches them on the
PC. It never sends the library or the watch history. Each source gets its current terms checked, a live check beside
its test fake, and Nixie's own message when it refuses.

- **TMDb's daily export files:** franchise and keyword names. No key.
- **Wikidata:** awards and finer genres. No key. Its query endpoint moves by June 2027, so the endpoint is a setting.
- **Trakt:** trending, popular, anticipated and box office, with the Client ID only and no sign-in. A live check doesn't
  count as use, so the 2026-11-19 registration lapses on 2026-12-19 unless a build in regular use calls it first (see
  "Trakt's registration" below).
- **TMDb trending,** with each user's own token at first.
- **Started 2026-11-21 19:40, in two streams beside 1.6.1** (brief `briefs\170-discover.md`). 1.6.1 keeps priority on the
  test slots and usage.
  - **the keyless sources:** the shared outside layer (Nixie's User-Agent, one request at a time, pauses on 429, a
    cache with each source's maximum age, a "Look up lists online" section in Settings with a "What is sent" card per
    source), TMDb's daily export files (franchise and keyword names), and Wikidata (awards and finer genres, the
    endpoint as a setting);
  - **trending:** Trakt (trending, popular, anticipated, box office; the Client ID built into the release, no sign-in)
    and TMDb trending (each user's own token, kept with DPAPI), shown as "Trending this week in your library" on Home and
    as rows on the Collections page; plus `PRIVACY.md`, which Trakt's Production request needs.
  - **the way up from an episode** (the owner's finding on 1.6.0, added 2026-11-21 evening, third stream
    `sg170-upnav`): "notice how theres no back to series or back to season when we go from the continue watching". In
    every theme, an episode reached from Continue watching, search, Up next or a collection shows only the library crumb.
    1.7 adds `Shows › <Series> › Season <n>` on episode pages and `Shows › <Series>` on season pages, as buttons
    reachable by keyboard and gamepad, in all four themes. 1.6.1 lists it as a known issue. If 1.7 slips past
    2026-11-23, this branch ships on its own as 1.6.2.
  - Every request is chosen from the settings alone, never from the library; a permanent test proves no request carries
    anything from it.
  - A terms re-check of all four sources runs first; what it finds overrides the plan's table.
- **Trakt's registration:** 1.7 now ships before 2026-12-19, so a 1.7 build in regular use may keep the 2026-11-19
  registration alive. The trending stream's live check tells whether it still answers; the owner registers again (a few
  minutes) only if it doesn't.
- **Before 1.7 ships, the owner requests Trakt Production access** (a few minutes, the drafted fields in the plan's
  Appendix A). Trakt's staff said on 2026-11-17 that an app should do this before launch, and that an app nobody signs
  in to gets read-only Production access. The Production Client ID is the one the release carries. The request needs
  `PRIVACY.md`'s URL, so `PRIVACY.md` goes on main ahead of the release.
- **The terms re-check (2026-11-21):** no term changed. The plan had Trakt's paging (read its headers instead of
  assuming 250) and box office (an unpaged top 10, updated Mondays) wrong, and left out Wikidata's limit of 30 failed
  queries a minute. Wikidata's old service runs through June 2027, with no shutdown date.

## 1.8: Collections, better (its own release)
- **Collections P1** (the owner, 2026-11-22: "Yes, with P1", then "Yes, on its own"): from `docs\reports\Useful Made by
  Nixie collections.md` (local), on top of 1.7.3's P0 work. Sizes in `briefs\173-plan.md`: the lineup assembler (7 h),
  anchors with "Next in" and "More from" (6 h; the people pass comes back, the top 3 billed only), the weekly Spotlight
  (3.5 h), and titles with reason lines and award badges in four themes (4.5 h). P2 and P3 aren't approved.
- **Version numbers:** 1.8 is this release, 1.9 the player, 1.10 Social. The updater and the installer compare
  versions as numbers (`UpdateVersion.cs`), so 1.10 comes after 1.9. If the player is ready first, the numbers swap.

## Player: previews, Still watching? and Report a problem shipped as 1.15; the mini player and chapters are 1.18 (from the backburner; 1.14 until 2026-12-11; planned as 1.8 until 2026-11-22, 1.9 until 2026-11-25, 1.10 until 2026-11-28, 1.11 until 2026-12-01, 1.12 until 2026-12-04, then 1.13 until 2026-12-05)
- **Mini player decided 2026-12-11, 2:36 PM** (the owner: "Yes, that's fine", to no browsing while it's up): Nixie's own window becomes the mini player, an always-on-top OverlappedPresenter at a small 16:9 size, restored exactly on exit; not a second window and not CompactOverlay. The spike (`briefs\spike-pip-2026-12-11.md`, `wip/spike-pip` 2f5df856) passed 33/33 on both video paths with no reload or jump; about 10 h. Offered on the default video path only. Needs: the 31 px height fix, the switch cover, the minimum-size and saved-place fixes, and a hand check of dragging and resizing. Now in **1.16 Mini player and chapters**. The old plan below is kept for history.
- **A floating picture-in-picture player** (the owner, 2026-11-22: "Yes, floating PiP"): a small always-on-top player
  window you can move and resize, while the rest of Nixie, or other apps, stays usable.
  - **The plan** (`briefs\180-plan.md`, 2026-11-22, from the player code):
    - **Hosting:** the default composition swap chain moves to a panel in a new unowned, always-on-top WinUI window.
      The code already allows one panel to take over from another, and the backend never touches an attached mpv's
      window, so there's no reload, no position jump and no audio change. It's not CompactOverlay, because Windows
      picks its sizes; and not the backend's child window, which is tied to the main window and can't carry
      controls. PiP is offered only on that default path.
    - **Enter:** "Mini player (P)" beside Full screen (P confirmed by the owner, 2026-11-22). The main window goes back
      to the item page, and playback isn't stopped.
    - **Restore:** the same player at the same place, with tracks, quality, skip rules and stats as they were, and no
      new play sent.
    - **Close:** one stop, reported to the server once.
    - **Keys:** the PiP opens without taking the keyboard. When focused, it takes the player's keys; the main window
      keeps its own, and only media keys reach the PiP. Esc in the PiP shows the controls and never closes.
    - **Edge cases:** closing Nixie closes the PiP; sign-out or a new Play closes it without a second stop; Up next
      plays on inside it; the skip question waits for the full player.
    - **Tests:** a harness script that drives both windows and counts the server's reports.
  - **The order:**
    1. A 30-minute spike: the live swap chain in a second window, switched and back with no jump. If it fails, the
       fallback (the main window shrinks into the mini player, losing browsing) goes back to the owner.
    2. A shared setup commit.
    3. Two streams: PiP (about 12 hours) and chapter extras (about 7).
  - Starts after 1.7 and TV 1.0, when usage and the 3 test slots allow.
- **Frame previews on the seek bar** (the owner, 2026-12-06: "scrubbing should have frame preview", "and scrolling over the bar"): while dragging and while the pointer rests on the bar. The server's previews first; when it has none (the owner's Silo), Nixie makes its own: a small hidden second player, keyframes only, about 320 px, one request at a time after a 150 ms rest, cached for the play. Check first whether Silo counts a second reader as another play. The wheel over the player stays volume. **TV too** ("make sure nixie tv also has the frame scrubbing"), checked first on the onn 4K Plus for a second decoder slot.
- **"Still watching?"** (the owner, 2026-12-06: "Add to the plans"): after 3 episodes in a row, or about 2.5 hours, without a press, the player pauses and asks.
- **Drive-in's chapter bulbs.**
- **Editorial's paused side column** with a chapter scrubber.
- **Report a problem, filled in** (the owner, 2026-11-22: "yes"). Today Settings › About › Report a problem opens a
  blank issue.
  - **The form:** it opens the bug report form (`?template=bug.yml`) with its fields filled from the link: version,
    theme, colours, glass, Windows, the server's Jellyfin version and the install kind. Dropdown values match the
    form's option text exactly. Never the server address, user name or token.
  - **"Save a log for this report":** the recent log lines, anonymised as the TV's Diagnostics does it (server
    addresses, names, user names and tokens removed), saved to a file, and the folder opens so the user can drag the
    file into the form. The form's "Log lines" help text says so.
  - **Nothing is sent by Nixie;** the user submits it in their browser. People without a GitHub account may get a
    Discussions fallback.
  - **The link is built from the release's repository name,** so it follows the rename to `mbustos27/nixie`.
  - **Checked once against GitHub's real form,** read only and never submitted (design rule 2): a fake can't show
    whether GitHub takes the values.

## 1.19: Social (research done; 1.15 and 1.16 until 2026-12-11; planned as 1.9 until 2026-11-22, 1.10 until 2026-11-25, 1.11 until 2026-11-28, 1.12 until 2026-12-01, 1.13 until 2026-12-04, then 1.14 until 2026-12-05)
- **The journal's social side:** friends, and suggesting shows to each other, **through the shared server** (for
  example shared playlists), so nothing about what you watch leaves it. A Trakt sign-in for friends anywhere would send
  watch history off the PC and need an https redirect on a domain the project controls, so it's only an explicit
  exception.
- **The Diary fixes from the UX review.**
- **Discover extras to pick from:**
  - MDBList (the user's own key);
  - anime trending (AniList);
  - "Airing this week" (TVmaze).

## 2.0: Rust (a time-boxed spike first)
- **A spike of about 3 agent-days.** Go only if:
  - libmpv embeds with real glass on Windows;
  - one theme's library and player pass the keyboard matrix;
  - start-up time and memory are no worse than today.
- **Otherwise no rewrite.**

## Nixie for Google TV (a separate app, based on Glacier: phase 1 started 2026-11-21)
**The base is now Glacier** (the owner, 2026-11-21: "https://github.com/Glacier-Jellyfin/glacier-androidtv use this as a
base"), asked right after "why are we waiting for google tv we're on low usage". Glacier is a GPL-3.0 Jellyfin client
for Android TV in Kotlin and Compose for TV, with Media3 and the Jellyfin SDK, released weekly (v0.10.1 on 2026-11-18).
It already has what the plan's phases 2 and 4 would have built: adaptive playback, skip intro and credits, the
next-episode countdown, careful audio and subtitle tracks, trickplay, versions, profiles, music, photos, live TV, an
updater, and an FFmpeg audio decoder for 32-bit ARM too (DTS and TrueHD, which the owner's box can't pass through).
- **Nixie for TV is a local fork of it:** Glacier's history kept with a fetch-only `upstream` remote, based on v0.10.1;
  rebranded (Nixie's name, application id, banner and icon; no Glacier name or art in the UI); the GPL-3.0 licence and
  every notice kept, and the README and About screen say it's based on Glacier. The updater points at Nixie's own
  releases or is off, Glacier's store CI and any telemetry are off, and nothing is pushed anywhere. The phase 0
  skeleton stays on the branch `nixie-skeleton`.
- **Nixie's look is a theme layer** on Glacier's design system: Drive-in first (sign-in with Quick Connect on nixie
  tubes, the top bar, Home), then Cinematic and Editorial. Glacier's screens change through that layer and small marked
  hooks, and `DIVERGENCE.md` lists every change and why.
- **The upstream-merge rule:** merge Glacier's `main` at each of its releases that builds; Nixie's changes stay in the
  theme layer and marked hooks, so the merge stays small; DIVERGENCE.md is updated at each merge.
- **Phase 1 (started 2026-11-21): Nixie on Glacier:** the fork, the rebrand, the licence credit, everything outbound off,
  Drive-in's sign-in, top bar and Home, an emulator check (Quick Connect by D-pad against the test server, then Home),
  and `docs\GLACIER-BASE.md`: what Glacier covers, feature by feature, against the plan, and the phases re-estimated.
- **Re-estimate (provisional, until GLACIER-BASE.md):** most of the playback and browse work is done, so TV 1.0 is
  mostly Nixie's three themes and Nixie's own features: roughly phase 1 about 2–3 agent-days, the three themes across
  the rest about 5–8, hardening and release about 2–3, so about 9–14 agent-days instead of 19–25.
- **The fork's survey** (`Dev\nixie-tv\docs\GLACIER-BASE.md`, 2026-11-21): Glacier covers most of the plan's phases 1,
  2 and 4; in the plan's agent-days, 19–25 becomes 14–21 (phase 1 2–3, phase 2 4–6, the themes 3–5, hardening 2–3,
  Nixie's own features 3–4). At the measured pace with parallel streams that's the **2 to 4 days** below.
  - **Jellyfin 12.0 or newer for TV 1.0:** Glacier's SDK (1.9.4) needs it. The owner's server is 12.4.0; the 10.11
    test server becomes a "too old" check. The desktop app keeps supporting 10.11.
  - **The FFmpeg decoder's native part** (DTS and TrueHD on the onn box) needs Glacier's 18 MB CI build plus the NDK and
    CMake (about 2 GB); it's built in phase 2, and the release checker refuses a release without it.
  - **Phase 1's exit check passed** (2026-11-21, 11:59, on the emulator): Quick Connect first, its code on nixie tubes,
    signed in by D-pad only, Home in Drive-in with Resume focused, Back from a row returns to the top and the bar, and
    Back on the bar asks "Quit Nixie?". On the same day: the rebrand, the theme contract, Drive-in's sign-in, top bar
    and Home, Cinematic and Editorial built in parallel and merged, screenshot tests that need no emulator, and a
    contrast test every theme must pass (it caught Drive-in's buttons at 3.0:1; now 5.1:1). 521 unit tests pass.
  - **Phase 2 done the same afternoon** (main green, 609 unit tests): the contract for library pages, item pages and
    the player's chrome, filled by all three themes (Drive-in's marquee and tubes; Cinematic's film-strip seek bar and
    full-bleed stages; Editorial's ruler seek bar, colophon facts and numbered episodes, with item pictures printed in
    one dark rose tone so text holds 4.5:1 over any image, a look the owner can judge on the TV); Settings > Appearance
    switches themes live and keeps focus; **trailers play through Nixie's own origin**
    (`https://io.github.mbustos27.nixie.tv/trailer`, as on the desktop) with no Error 153 on the emulator; the play
    features merged (skips from four sources, credits as watched, the server's autoplay, Play labels, search ranking).
  - **Hardening done the same day** (main green, 714 unit tests): the home features and the search fix merged; text up
    to 1.3x in every theme; glass tiers (boxes of 2 GB or less, like the owner's onn, get pre-blurred images and no soft
    shadows); a 2 GB emulator held Home, a library, a movie and a series at about 185 MB; a start-up profile ships in
    the release build; the updater's files are `Nixie-TV-<version>.apk` with no check at start. No sign-in shortcut in
    the app: a test script signs in to the test server by Quick Connect instead.
  - **A review of the whole app** found the network side clean (no telemetry, tokens only in headers, lookups off by
    default, trailers on Nixie's origin), and two Blockers about Glacier's name and credit, being fixed: the share-log
    screen pointed at Glacier's issue tracker, and the licence file dropped Glacier's copyright from files taken from
    it. Also two Majors in the home code (holding OK on a card removed it; focus jumped when a row changed).
  - **The review's fixes and a bug hunt done the same evening** (main green): Glacier's tracker and copyright fixed; the
    hunt (no Blocker) found five Majors, all fixed: focus on Home after Undo, Back and a live change; search showing
    bare episodes; and the TV test server breaking whenever the desktop fake changed (it now keeps its own pinned copy).
    On the 2 GB emulator the player used about 211 MB (peak 272), with no crash. The debug build for the session is
    built.
  - **The owner's TV session done (2026-11-21, evening, on the onn. 4K Plus;** `Dev\nixie-tv\docs\TV-SESSION-RESULTS.md`):
    - **Good:** episodes, playing a movie, subtitles, typing in search, Editorial.
    - **Four findings:** a big library's first load is slow (TV-S1); scrolling it is slow, with 11% janky frames from
      layout and draw work, not images (TV-S2); the trailer controls feel odd (TV-S3); search results take far too
      long (TV-S4).
    - **Memory was fine:** about 230 to 320 MB.
    - **Not seen:** DTS and TrueHD, Skip intro, Up next.
    - **The owner delegated the open decisions** ("make all these decisions"):
      - the TV themes follow the desktop's design ("keep the design philosophy of desktop");
      - Nixie debug stays installed;
      - the release key is made at TV 1.0's release by the owner (keytool asks the passphrase itself);
      - **releases live in a public `mbustos27/nixie-tv`**, a GPL-3.0 fork of Glacier with credit, created when 1.0 is
        ready.
  - **The fix round started 2026-11-21 evening** (brief `briefs\tv-fix-session.md`), in two streams measured against a
    big fake library:
    - library paging and the scroll (TV-S1, S2);
    - search and the trailer player (TV-S4, S3);
    - **Continue watching for other home screens** (Watch Next; the owner, 2026-11-21: "yes"). Google TV's own home
      filters it, but Projectivy, Plume and LtvLauncher show it, searchable. The rows are kept in step with resume
      points, removed when finished, on removal (and put back on Undo) and on sign-out, with a setting to turn them off
      and no telemetry. A separate session is installing such a launcher on the owner's box for the re-check.

    Then a review, a short emulator hunt, the owner's quick re-check on the box, the key and the repository, and **TV
    1.0**.
  - **The fix round merged** (nixie-tv `main` at `aff8d55b`, with the A–Z fix; 824 JVM tests) and **went onto the
    owner's box on 2026-11-22** (build 10099, over Nixie debug, same key).
    - **Good:** playback is responsive.
    - **Wrong on their real server** (about 25,800 films; the fake had answered everything at once):
      - Home takes about a minute on every start (TV-S6, a Blocker for 1.0);
      - Movies' first row takes about 10 s (0.66 s on the fake);
      - a trailer takes about 25 s and opens small, then jumps to full screen (TV-S9);
      - Quit doesn't work while Home is still loading (TV-S10, Major).
    - **From their anonymised log:**
      - Continue watching on the launcher is emptied at every start;
      - a paused player is held all night in standby;
      - playback assumes a 1080p display on their 4K TV (TV-S7, TV-S8).
  - **A second fix round, running (2026-11-22),** each stream timed against a throwaway real Jellyfin with about 25,000
    items, never the owner's server:
    - H: Home and start-up (TV-S6, S10, Watch Next);
    - L: the library's first page and an A–Z jump by offset;
    - P: 4K, standby and the trailer (TV-S7 to S9).

    Detailed logs now record the waits' durations, so the next re-check on the box gives numbers without adb.
  - **Report a problem for TV 1.0** (the owner, 2026-11-22: "yes"): Settings › Diagnostics gets a "Report a problem"
    QR beside the log-download QR. It opens the TV repository's issue form, filled in with the device model, Android
    version, app version, theme and server version, and never a server address. `mbustos27/nixie-tv` gets its own issue
    forms when it's created at 1.0.
  - **Open a section from outside: remote buttons and launchers** (the owner, 2026-11-23: "lets put that on the
    roadmap"; not scheduled, after TV 1.0 unless the owner moves it). Today another app can only open Nixie's Home or one
    title (`OPEN_TITLE`, used by the Watch Next cards). The owner maps the onn remote's spare buttons with tvQuickActions
    Pro and wants them to land in Nixie sections. Plan: an `OPEN_SECTION` action on the exported `MainActivity` with a
    `section` extra for the existing top-bar targets (home, search, movies, shows, libraries, favorites, collections,
    livetv, settings) plus **resume** (play the first Continue watching item, Home when there is none); unknown values go
    to Home; it works from a cold start and while open; Settings keeps its parental PIN and nothing skips sign-in. Static
    app shortcuts (Resume, Search, Favorites, Movies, Shows) so mappers and launchers can pick them from a list. Until
    then the buttons open plain Nixie (box setup: `Dev\tv-research\docs\LAUNCHER-SETUP.md`).
  - **Media keys in the video player** (found 2026-11-23 on the owner's box: "CH+/CH− did nothing"; not scheduled,
    after TV 1.0 unless the owner moves it). The owner maps the remote's channel buttons to fast-forward and rewind
    with tvQuickActions, which sends media keys. While Nixie plays a video, Android reports "Media button session is
    null": the video player has no active `MediaSession` (only `music/MusicService.kt` has one), so play/pause,
    fast-forward, rewind, next and previous from any remote, phone or mapper go nowhere. Plan: a Media3
    `MediaSession` for the video player while it plays (released on exit), with fast-forward/rewind mapped to the
    player's own seek steps, plus a check that a media key reaches it.
  - **Fire TV, planned 2026-11-21** (the owner: "also plan amazon fire tv release"; `Dev\nixie-tv\docs\FIRE-TV-PLAN.md`):
    - **One codebase and one repository.** Fire OS 7, 8, 14 and 16 only; Amazon's Vega OS sticks run no APKs and allow
      no sideloading, and Amazon says future sticks will be Vega.
    - **Nixie already fits:** minSdk 28 (Fire OS 7), 32-bit ARM libraries, no Google services, and the FFmpeg decoder
      (Fire TV passes through only Dolby).
    - **Reworked the same evening at the owner's calls:** no device ("lets just emulate it i dont want to buy one") and
      no Appstore ("we'll do this sideload only on firetvb").
    - **F0 compatibility** (about half a day): Fire OS detection with a debug switch "Behave as Fire OS", Watch Next
      hidden on Fire OS (Fire's own row needs an Amazon partnership), the manifest, 16 KB-aligned libraries, refresh rate
      matching behind a setting, and Amazon's test criteria as tests. It's tested on two Android TV emulators without
      Google APIs, at API 28 (Fire OS 7) and API 30 (Fire OS 8, Amazon's own advice). No Fire OS emulator exists, and
      Amazon's free cloud Fire TVs need a developer account the owner chose not to make.
    - **F1 sideload:** the same GitHub APK with its updater, and a README section for Fire TV (the devices, Downloader,
      the known gaps).
    - **Known gaps, said plainly** ("built for, not yet tried on a device"): HDMI passthrough, HDR and Dolby Vision
      output, refresh-rate switching, real-box speed and memory, Fire's launcher, the sideload and updater flow on Fire
      OS, remote buttons and the screensaver. Each is handled by shared code checked on the onn box and the emulators,
      and by user reports.
    - **Nothing for the owner to buy or sign up for.**
  - **Next (was):** those fixes, a bug hunt on the emulator, then **the owner's 20-minute TV session** (frame timing and the
    player on the real box, the three themes, a trailer, one sign-in to their own server by Quick Connect, done by the
    owner), then the release key and where TV releases live (a GitHub repo of the owner's choosing).
  - **Running (2026-11-21):** phase 1 (Drive-in, screenshot tests, the exit check), Cinematic, Editorial, and two
    feature streams: **home** (a device id per Quick Connect attempt, Continue Watching with Undo, two rows, the hero
    rule, live rows from the server's websocket, Undo after marking watched) and **play** (skips from four sources,
    credits count as watched, the server's autoplay, Play labels, search ranking). After 1.0: Made by Nixie rows, the
    quality choice and stats, skip rules for extras.
- **Sped up (the owner, 2026-11-21: "Yes, speed it up"):** in calendar time at the measured pace, phase 1 lands today
  and **TV 1.0 in about 2 to 4 days**. As soon as phase 1 commits Drive-in's theme contract, **Cinematic, Editorial and
  "Nixie features on TV"** (what GLACIER-BASE.md shows Glacier lacking against desktop Nixie, split further if long)
  start as parallel streams under the same fork rules. Most checks run as JVM screenshot and UI tests, so the one
  emulator slot isn't the bottleneck; desktop final passes still go first. **The owner's real-TV check** is one batched
  session of about 20 minutes near the end (wireless debugging has to be turned back on after a TV restart), and the
  release key is their 10 minutes at the very end.

Phase 0 needed about 30 minutes of the owner's time: the TV test is done; the release key waits until a release.
**Downloads approved** (the owner, 2026-11-21: "it can download whatever is needed"): Android SDK components, system
images, the NDK if needed, and Gradle/Maven dependencies, from official sources only (sdkmanager, Google's Maven, Maven
Central, the Gradle plugin portal, the projects' own GitHub releases), each one logged with its size. Not covered: the
release key (the owner makes it), anything on the owner's TV, and any account sign-in.
Plan: `docs\reports\Nixie Google TV architecture.md`, which replaces the earlier draft (`Nixie Google TV plan.md`); its
own-build phases below are kept for the record, and the Glacier base above replaces phases 1, 2 and 4's building work.
All three themes are in 1.0, because adding layouts to finished screens is the main risk. It builds from 1.4.0's
behaviour.

| Phase (the plan before the Glacier base) | What | Effort |
|---|---|---|
| **0. Groundwork** (first) | The repo, version catalog, banner and icon, the release key and its backups, fake-server profiles, a home-screen row test on the owner's TV | About 1 agent-day, 30 min of the owner's time |
| **1. Foundation** | Network, tokens, focus, the theme contract, Drive-in's sign-in, top bar and Home | 4–5 agent-days |
| **2. Browse and player** | Libraries, search, item pages, the Media3 player and its track rules | 7–9 agent-days |
| **3. Cinematic, Editorial, switching** | | 4–6 agent-days |
| **4. Harden and release** | Low-memory check on the Chromecast, release script, update checker, a review, the owner's couch pass | 3–4 agent-days, 1–2 h of the owner's time |

That's about 19–25 agent-days.

**Phase 0 (2026-11-21): done but the release key.** The repo `Dev\nixie-tv` (local, no remote): the planned modules,
flavors, the TV manifest, a nixie-tube banner and icon, a debug build with the Watch Next test and a device-facts
probe, `nixie-release` (the release checks, Rust), and test-server profiles for Jellyfin 12, 10.11 and 10.10. The
owner ran the TV steps the same day:
- **The TV:** an onn. 4K Plus Streaming (Android 14, the Google TV launcher), paired over wireless debugging.
- **The debug banner shows** in Your apps.
- **Watch Next doesn't show:** the app added its test program, but the launcher logged "Watch next verification data
  is empty" and filtered it out. So, as the plan says, **home-screen Continue watching is dropped for 1.0**, and
  Google's partner-only Engage isn't attempted. Continue Watching inside Nixie is unaffected.
- **The box's facts** (`testing\devices\onn-4k-plus.json`):
  - **32-bit ARM only** (armeabi-v7a): any native library needs a 32-bit ARM build, which the build and the release
    checker already require;
  - 1.9 GB of memory, 256 MB per app;
  - 4K at 59.94 with HDR10, HLG and HDR10+;
  - hardware AVC, HEVC, VP9, AV1, Dolby Vision, MPEG-2 and VC-1;
  - passthrough AC3, E-AC3 with Atmos, TrueHD and AC-4, but no DTS.
- **Still the owner's, when a release needs them:** creating the release key, its two backups, and signing and
  installing the first signed build.

**Fitting it on this PC:**
- The emulator and Gradle need about 6–8 GB (about 21 GB free on C: on 2026-11-21), and the emulator takes one of the 3
  off-screen test slots while it runs.
- Phase 1 started 2026-11-21: weekly usage was at 15%, so the earlier wait for the reset no longer applies.

## Decided for 1.5 and 1.6 (2026-11-20, the owner: "Make 1.5 choices")
Since the split, tidy names, favourites and the Made by Nixie rows ship in 1.6. Rewatching has been on since 1.4.1, and its Settings switch rides 1.5 with the rest.
- **Release pace:** one planned release at a time, about weekly at most; a Blocker ships right away as a hotfix.
  Nothing else ships in between, so update notices stay rare.
- **The upgrade test runs in Windows Sandbox** (this PC runs Windows 11 Pro), never in the owner's account. Sandbox is
  on (2026-11-20). Its window shows on the desktop while the test runs, so it comes with a heads-up and plays no media.
- **The updater:**
  - checks every 4 hours while Nixie is open, and when the window comes back after an hour or more away (focus or
    waking from sleep);
  - the installed copy downloads an update in the background as soon as it finds one;
  - it installs only when you click "Restart to update", or when you've ticked "Install when I close Nixie" (off by
    default);
  - the portable zip can't update itself, so it shows the update with a link to the release page.
- **Search:** a best match first, then groups ordered by their best match, with weak matches behind "Show N more".
  Person results open a "With <name>" list (changed after the 2026-11-20 review: people search for actors).
- **Rewatching in Up next:** on by default, with a Settings switch ("Include shows I'm rewatching") to turn it off.
- **Tidy names:** collection and library names are tidied ("[HUB] Trending Movies" reads "Trending Movies").
  Playlists keep their names, since people name those themselves.
- **Favourites in the top bar:** start from the pins people made in 1.3. With no pins, the Movies and Shows libraries
  (by their kind), then the most opened, never just the server's order. On a server whose first libraries are
  "[HUB] Trending …", that order would fill the bar with hubs. A star on each library (in "Libraries ▾" and on the
  Libraries page) adds or removes it. Diary moves from the content tabs into the account menu (T4).
- **Made by Nixie Home rows:** "Highly rated, not watched" and "Unfinished series" are on by default, plus a seasonal row
  in season. Each can be turned off in Settings, and the other kinds rotate one a day.

## Decided for 1.6 and 1.7
- **1.6.0 ships before its upgrade test** (the owner, 2026-11-21: "Do asap and notify me when we have the GitHub
  link"). 1.6 changed neither the updater nor the installer (new settings, and one line of build-release.ps1), so the
  Sandbox test runs right after publishing, as it did for 1.5.0. A failure there makes a hotfix.
- **1.6.1's bug hunt runs beside the build** (the owner, 2026-11-21: "Hunt beside the build"). The review still runs as
  integration starts. The short hunt starts on the integration branch once the three streams are merged, in parallel
  with the final pass and the build, instead of before them (that wait was up to an hour). A Blocker it finds still
  stops the release. A Major in 1.6.1's own new code that's quick to fix is fixed before the build finishes; everything
  else goes to the next fix queue in KNOWN-ISSUES.
- **The repository becomes `mbustos27/nixie`** (the owner, 2026-11-22, on whether to stage it: "its early on we can just
  update it"). The order:
  1. 1.7 is published under the current name, so its Sandbox leg (1.6.1's Restart to update installing 1.7) stays as
     tested.
  2. The repository is renamed right after.
  3. 1.5.0 and later already follow GitHub's redirect for a renamed repository (BH-140X-m3), so installed copies keep
     updating. The owner's own copy checking for 1.7 after the rename is the first real-world check of that.
  4. 1.4.1 and earlier would need one manual download.
  5. The next fix release switches every old-name place to the new name: never before the rename, since the API
     URL would 404. That is 1.7.3: 1.7.1 became the library-index fix alone, at the owner's call, and 1.7.2 its hotfix.
  6. A new repository named `fluentfin-mpv` is never created, because it would break every redirect. The local folder
     `Dev\fluentfin-mpv` keeps its name, and only the git remote changes.
  - **Done 2026-11-22, right after 1.7.0:**
    - renamed to `mbustos27/nixie`, with the same repository id;
    - the old API address answers 301 to it, and followed it gives v1.7.0;
    - the old page and download links answer 301;
    - the docs' links switched on main.

    The owner's installed copy finding 1.7.0 is the real-world check. 1.7.3 switches the code's constants (the
    updater's repository, the installer's links, the sources link); until then they follow the redirect.
- **1.7.0's Sandbox test runs after publishing** (the owner, 2026-11-22: "sandbox test after publishing and opening
  test build"). The order: build, verify-package, Defender, publish, open the release build on the owner's desktop
  as their test copy, then the Sandbox. As with 1.5.0 and 1.6.0, a failure there makes a hotfix.
- **Twelve design rules, for desktop and TV** (the owner, 2026-11-22: "remember the issues we have and make them a part of
  the design philosophy to look for things like that"): [DESIGN-RULES.md](DESIGN-RULES.md), each from a real bug.
  - The first screen waits only for what it shows.
  - Time against a real Jellyfin at scale.
  - No whole-library work on an interaction path.
  - Nothing destructive on "not loaded yet".
  - Standby releases what it holds.
  - Device facts come from the real source.
  - No layout jump.
  - A way up from every page.
  - A switch turned off stops in-flight work.
  - Detailed logs record durations.
  - The user is not the server's admin (the owner, 2026-11-22: "always remember im not a jellyfin server admin"; added after 1.7.1's Collections card).
  - Every basic path is a release gate, at real shape (the owner, 2026-11-22: "Testing should catch these kinds of things"; added after a tester's six basics bugs).

  Every TV and desktop brief carries them, and the bug hunts check them as class 12.
- **A filled-in Report a problem in the player release (1.9; 1.8 when decided) and TV 1.0** (the owner, 2026-11-22: "yes"): the issue form opens filled in
  with the app's and the server's versions, with an anonymised log to attach, and nothing sent by Nixie.
- **P opens the mini player (1.9; 1.8 when decided)** (the owner, 2026-11-22, asked "Should P open 1.8's mini player?": "Yes, P"). Plain P is
  free: the app's shortcut maps use P only as Shift+P (Previous, `MpvControlsViewModel.cs:1882`,
  `AppShortcuts.cs:191`), and the keys matrix has no P case.
- **The pop-out player (1.9; 1.8 when decided) is a floating picture-in-picture window** (the owner, 2026-11-22, asked whether it meant that:
  "Yes, floating PiP"). It's a small always-on-top window you can move and resize, beside chapter extras. It no longer waits for TV 1.0
  (the shorter timeline).
- **Fire TV is sideloaded only and tested by emulation** (the owner, 2026-11-21: "lets just emulate it i dont want to
  buy one", then "we'll do this sideload only on firetvb", meaning Fire TV). There's no Amazon Appstore build, listing,
  account or review, and no Fire TV device. Fire TV gets the same GitHub APK with its updater, tested on Android TV
  emulators at Fire OS 7's and 8's levels, with what an emulator can't prove listed as known gaps.
- **TV 1.0 publishes Continue watching for third-party home screens** (the owner, 2026-11-21, asked whether 1.0 should
  or leave it for later: "yes also lets start another session to install a new launcher on my android tv"). Google
  TV's own home filters uncertified apps' Watch Next (phase 0), so this serves launchers like Projectivy. It's a small
  stream in the TV fix round, so 1.0 isn't held for it.
- **1.7 starts beside 1.6.1** (the owner, 2026-11-21: "We can start 1.7"). The release rules run each fix release beside
  the next feature release, and weekly usage was at 38%, so there was no reason to wait. 1.6.1 is close to its release,
  so it keeps priority on the test slots and usage. The keyless sources (TMDb's export files, Wikidata) and TMDb trending
  with each user's own token start at once; Trakt needs only its Client ID, never a sign-in, and any registration is the
  owner's own step.
- **TMDb (1.7):** ~~each user brings their own token at first~~. **Changed 2026-11-22:** the owner read PRIVACY.md's
  table ("this seems not great") and agreed to three fixes ("ya lets do that"):
  1. **Nixie's own TMDb token** (the v4 Read Access Token, sent as `Authorization: Bearer`) is baked into the release
     build like the Trakt Client ID: never in the repository, and the release refuses to build without it. A user's
     own token stays as an optional override. The owner registers the TMDb app and sets it themselves.
  2. **"Kept at most" reads as Nixie's own copy of public lists,** not stored data, in PRIVACY.md and the Settings
     cards alike.
  3. **A gentler refresh:** TMDb export files weekly instead of daily, trending daily, Wikidata weekly.
- **Save as playlist (1.6):** yes, as an explicit button that copies a Nixie collection to the server as the user's own
  playlist (an ordinary user can). Nothing is written to the server otherwise.

- **TV Home (TV 1.0):** the owner, 2026-11-22: "the goal of home tv loading should be continue watching then up next and then that on one page basically and then an easier way to access collections". Home shows Continue watching, then Up next, on one screen and nothing else; Favorites, each library, Music and Live TV stay in the top bar, and **Collections** gets its own top-bar entry (every collection on the server, A to Z). Home asks the server for those two rows only. Stream T (`briefs\tv-home-two-rows.md`, branch `tv-home-two-rows`).

## Decided for Social, 1.11 (2026-11-22, the owner: "Yes, all ten"; planned as 1.9 then, 1.10 until 2026-11-25)
From `docs\reports\Nixie 1.9 social research.md` (local), each the recommended answer:
1. **Suggestions** go through playlists between friends on the same server (a private playlist shared with chosen
   people works for an ordinary user since Jellyfin 10.9; no admin step).
2. **Friends** come from the server's login-screen user list, plus friend codes for users the server hides.
3. **One picks playlist per sender**, read-only for the friend.
4. **No sharing of what you watch** in this release.
5. **Suggestions show** as a Home row plus a Friends page.
6. **All three Discover extras:** TVmaze, AniList and MDBList (the user's own key, stripped from logged URLs), in no set
   order, so they can be built side by side (the owner: "tvmaze doesnt need to be first per se"). A one-word "TVmaze" in
   another thread was curiosity (the owner: "i was simply curious about it", then "i want all 10 reccs").
7. **AniList's id map** comes from Kometa's MIT-licensed file, matched on this PC.
8. **TVmaze:** one full schedule a day.
9. **The Diary** is restyled in all four themes now (its 11 open findings).
10. **Star ratings sent to Jellyfin** are tested on our QA servers first, then kept or removed.

## Still open (later releases)
- **Dynamic theme** (backburner; the owner, 2026-12-10: "color scheme appealing to the posters currently on screen", "dynamic theme"; then "it should change all the colors"): a new choice, Dynamic (likely a Palette choice beside each theme's four), that builds the whole palette from the artwork in front of you (Home and title pages' hero, the posters in view on grids, the player's art): grounds, panels, glass, borders, scrims, the drawn scenes and the accent, keeping each theme's lightness steps and light or dark character, so text keeps 4.5:1 and pictures stay untouched; colors picked off the UI thread from the posters already loaded and cached per title, changed only when scrolling settles, cross-faded, no flicker; desktop and TV together. Plan: briefs\dynamic-theme-plan.md (outside the repo). No release number yet.
- Skip repeated extras: one skip stream in 1.6 (the rules with their margin, then audio-matched intros once the spike
  passes); audio intros become 1.7's first item if 1.6 is full. Waits on the owner: chapters, a button or skip by
  itself, per show or per season, how Sunny behaves today and with online lookup on, and the fingerprint tool.
- Friends through the server only, or a Trakt exception (Social, 1.10).
- Rust: the index stage is a no-go (docs/OPTIMIZATION.md 3b); the backend in Rust (about 20 MB, start-up, package size) and the whole-app spike (2.0) stay open.

## Every release
- **Bug hunts** before every release and every Sunday, including the outside services Nixie talks to and the fakes the
  tests use instead.
- **Gates:**
  - the keyboard matrix in four themes;
  - the UI and core tests;
  - the off-screen checks;
  - the contrast test;
  - a review;
  - package checks and a Defender scan.
- **Real-server checks** (from 1.5) on the local test servers:
  - a transcode and its restart on a track change;
  - real playlists;
  - the admin actions.
- **The upgrade test** (from 1.5): Seaglass to Nixie, and the previous release to this one, in a sandbox, never the
  owner's account.
- **A baseline:** start-up time, first Home paint, and memory after browsing, measured the same way each release. It
  shows regressions, and gives the Rust spike something real to beat.
- **Hand checks are recorded:** each release's checks by hand get a pass or fail line in KNOWN-ISSUES or the release
  notes. 1.4.0's three (Space before any click, Esc in YouTube's player, a real trailer) are still unrecorded.
- **Shipped features reviewed in turn** (from 1.12.3; the owner, 2026-12-07: "make sure we're actually reviewing the
  current features"): each release's bug hunt, and the weekly one, also reviews two or three areas of what already
  shipped, in turn, from the 12-area inventory in `briefs\feature-review-2026-12-07.md`. For each feature: the clicks to
  reach it, the same words everywhere, all four themes and TV, the words when it fails, a way to undo, and tests that
  check what a viewer sees. Each area comes round again within four to six releases.
- **Accessibility by hand, every minor release:**
  - Narrator by ear;
  - 125 and 150 % scaling;
  - high contrast in each theme.
- **Downloads:** an installer and a portable zip, plus a `Seaglass-<version>` copy of the installer for old updaters.

## Not planned
- Performance-only optimization passes: dropped 2026-11-14, **brought back 2026-12-18** for memory (see Optimization above).
- Code signing.

Visual version: the "Nixie Roadmap" artifact.
