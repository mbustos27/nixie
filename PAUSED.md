# sg115-frames (wip/115-frames from wip/rel-1.15 25f2b276)

Done and committed: F1 hidden reader `ui\FluentFin\Mpv\MpvFrameReader.cs` (second libmpv core: vo=null, no audio or subtitles, hwdec=no, 128 KiB read ahead, keyframe seeks, ~320 px JPEG via screenshot-to-file; the main core's headers are copied as a node so commas survive; address never in argv, env or logs). F2 `FramePreviews.cs` (10 s buckets, 25 MB cache, `FrameStreamRules.IsDirectPlay`). F3 manners (150 ms rest, one request at a time, off for the play after a refusal or 3 broken frames, release on pause/minimize/standby/switch off/10 s idle). F4 `FramePreviewsTests.cs` (52 incl. trickplay) and `FrameReaderTests.cs` (live check runs only with libmpv beside the build and NIXIE_FRAMES_MEDIA set; passed locally against a pacing HTTP server: Authorization header with commas intact, small reads, a 429 gives FrameRefusedException).

Contract: implements the bar's `IFramePreviews.FrameAtAsync`; `MpvControlsViewModel.Previews.cs` here is a superset of the bar branch's file (same enum/FramePreviews/MakeFramePreviews/PreviewKindAt/FrameAtAsync, plus PlayingStreamAddress, FrameContextNow, ReleaseFrames, ResetFrames, pause hook). Expect a trivial merge conflict in that file; take this one.

Left: wiring (not in this stream's files): page creates `new FramePreviews(new MpvFrameReader(logger, () => MpvFrameReader.SourceFrom(core)), controls.FrameContextNow, logger)`, sets controls.FramePreviews, PlayingStreamAddress (main core `path`), calls ReleaseFrames on window minimize and system suspend, ResetFrames when the item changes, disposes both on page unload. Harness row then-115-frames.ps1 needs that wiring. P1 (QA-server count of plays/bandwidth for a real burst) not run; plan says only on local QA servers. Not merged, not pushed.

## 1.15 integration (frames, bar, report merged; still not merged)
- Merged wip/115-frames, wip/115-bar, wip/115-report. IFramePreviews/Previews.cs took frames' version (FrameAtAsync is in frames' FramePreviews). Bar and test fakes got the full interface.
- Page wiring: ui\FluentFin\Views\VideoPlayerPage.Frames.cs (reader, FramePreviews, PlayingStreamAddress from the main core's path, release on minimize/suspend, reset on item change in MpvControlsViewModel.OnItem, dispose on detach). MakeFramePreviews default stays off.
- Report's LiveReportFormTests moved to the LiveTrending category (release build left it counted as "not run").
- Tests: Core 8939 (3 failed in the full run: 2 passed alone, the Outside launch test fixed); FluentFin.Tests theme/contract/frame filter 275 pass. Harness then-115-bar: Classic and Cinematic all PASS.
- Gaps: then-115-frames.ps1 was never written by the frames stream (does not exist); the real reader is not exercised by the harness. P1 burst not run: QA servers (8296/8290/8096) are down.

## 1.15 integration, round 2
- Merged wip/115-still (conflicts: Settings.cs, SettingsViewModel.cs, both kept). Added tools\ui-harness\offscreen\then-115-frames.ps1 (real reader vs the fake server's requests.jsonl; hook modes 6/7): switch off 8 moves = 0 reads; fast 20-move burst = 3 reads; same spot again = 0.
- Full Core.Tests 8979 (1 fail: FramePreviews refusal test, a race, fixed) and FluentFin.Tests 2605 pass.
- Gate: player-hud and player-pause-once Classic PASS, still-watching Cinematic PASS (22/22), then-115-bar Cinematic PASS. playback-basics Classic fails 1 check (Play/Pause clicked again) identically at base 25f2b276: baseline. Gate builds need -LibmpvDir (vendor\libmpv\...) or they show a false "no pipe".

## 1.15 integration, round 3 (review and bug hunt fixes; not merged, not pushed)
- Review Majors 1-4 and Queue 5: fixed, one commit each, each with a test and a revert check.
- Bug hunt M1 (Esc/B answer the asking question, after panels and full screen), M2 (a press only answers: shield plus answered-press guard), M3 (keyboard back to the player), M4 (frame previews only on Jellyfin static=true streams; Silo off until a QA server can measure it: add to ROADMAP).
- Gate: still-watching 4 themes 32/32, still-esc and still-padb 4 themes pass (they fail on the old build); then-115-bar Classic 23/23.
- Left: review Queue 6-11; bug hunt q1-q10.
