"""FluentFin MPV (devlogs, 2026-12-06): playback stalls in the log.

The owner: "playback stops" while the window keeps working, and they nudge
it. ``playback_stalls`` watches the mpv the backend drives and says each
stall (a Warning when it begins, once more at 15 s, an Information line when
it ends), its kind, what was done in the minute after it and whether
playback moved again; and FFmpeg's retry lines keep their byte offset.

Nothing here imports ``player`` (no mpv is built): the watch is driven with
a fake clock, given positions and a fake property reader.
"""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import ast
import logging
import os
import subprocess
import sys
import unittest

from jellyfin_mpv_shim import bridge_protocol as proto
from jellyfin_mpv_shim import playback_stalls as stalls
from jellyfin_mpv_shim.playback_stalls import StallWatch

_BACKEND = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

#: A cache that ran dry (mpv paused for it).
DRY = {
    "cache-buffering-state": 0, "demuxer-cache-duration": 0.0,
    "demuxer-cache-state": {"underrun": True, "eof": False,
                            "raw-input-rate": 0, "fw-bytes": 0},
    "frame-drop-count": 3, "decoder-frame-drop-count": 0,
    "vo-delayed-frame-count": 1,
}
#: A cache with half a minute ahead.
FULL = {
    "cache-buffering-state": 100, "demuxer-cache-duration": 30.0,
    "demuxer-cache-state": {"underrun": False, "eof": False,
                            "raw-input-rate": 700000, "fw-bytes": 20000000},
    "frame-drop-count": 3, "decoder-frame-drop-count": 0,
    "vo-delayed-frame-count": 1,
}


class _Clock:
    def __init__(self):
        self.t = 5000.0

    def __call__(self):
        return self.t


#: 1.12.3 play: libmpv 0.42's curl stream in a silence: the last rate kept,
#: nothing more arriving (the gate's stall-seek, 8 Dec).
STALE = dict(DRY, **{"demuxer-cache-state": {
    "underrun": True, "eof": False, "raw-input-rate": 919, "fw-bytes": 7000}})


def _forward_grows(play, step=4096, every=1):
    """1.12.3 play: bytes arriving: the forward cache a little bigger every
    ``every`` reads of mpv's cache state."""
    state = dict(play.facts["demuxer-cache-state"])
    reads = [0]

    def read(name):
        if name != "demuxer-cache-state":
            return play.facts.get(name)
        reads[0] += 1
        if reads[0] % every == 0:
            state["fw-bytes"] = state.get("fw-bytes", 0) + step
        return dict(state)

    play.watch._read = read


class _Play:
    """A play the watch follows: time-pos and the sound, a step every
    ``POLL_S`` of the fake clock."""

    def __init__(self, case, facts=None):
        self.clock = _Clock()
        self.logger = logging.getLogger("test.stall.%x" % id(self))
        self.logger.propagate = False
        self.logger.setLevel(logging.DEBUG)
        self.watch = StallWatch(clock=self.clock, logger=self.logger)
        self.watch._on = True         # as attach leaves it for the external backend
        self.facts = dict(facts or DRY)
        self.watch._read = lambda name: self.facts.get(name)
        self.pos = 0.0
        self.sound = 0.0
        self.case = case

    def load(self, item="item-a"):
        self.watch.file_loaded(item)
        self.pos = self.sound = 0.0
        self.watch.step(self.pos, self.sound, read=False)

    def run(self, seconds, picture=True, sound=None):
        sound = picture if sound is None else sound
        for _ in range(int(round(seconds / stalls.POLL_S))):
            self.clock.t += stalls.POLL_S
            if picture:
                self.pos += stalls.POLL_S
            if sound:
                self.sound += stalls.POLL_S
            self.watch.step(self.pos, self.sound, read=False)

    def event(self, what, value):
        """mpv's observer (``what`` is the property), as attach registers it."""
        self.watch._push({"pause": "pause", "seeking": "seeking",
                          "paused-for-cache": "cache",
                          "eof-reached": "eof", "speed": "speed"}[what], value)

    def lines(self, run, *args, **kwargs):
        with self.case.assertLogs(self.logger, level="DEBUG") as seen:
            self.logger.debug("(start)")
            run(*args, **kwargs)
        return [r.getMessage() for r in seen.records][1:]

    def levels(self, run, *args, **kwargs):
        with self.case.assertLogs(self.logger, level="DEBUG") as seen:
            self.logger.debug("(start)")
            run(*args, **kwargs)
        return [(r.levelname, r.getMessage()) for r in seen.records][1:]


class StallTimingTest(unittest.TestCase):

    def playing(self, facts=None):
        play = _Play(self, facts)
        play.load()
        play.run(5)
        return play

    def test_a_stall_begins_after_two_seconds_still(self):
        play = self.playing()
        play.event("paused-for-cache", True)
        self.assertEqual(play.lines(play.run, 1.5, picture=False), [])
        said = play.levels(play.run, 0.5, picture=False)
        self.assertEqual(len(said), 1, said)
        level, line = said[0]
        self.assertEqual(level, "WARNING")
        self.assertTrue(line.startswith("[stall] playback stopped at 0:00:05, 2.0 s ago: "
                                        + stalls.STREAM), line)
        for fact in ("paused-for-cache yes", "buffering 0%", "cache 0.0 s ahead",
                     "underrun yes", "eof no", "last input rate 0 B/s", "forward 0 B",
                     "frames dropped 3, decoder-dropped 0, delayed 1",
                     "sound stopped too", "stream warnings 0"):
            self.assertIn(fact, line)

    def test_its_end_says_how_long_it_lasted(self):
        play = self.playing()
        play.run(7.5, picture=False)
        play.event("paused-for-cache", False)
        said = play.levels(play.run, 0.5)
        self.assertEqual(len(said), 1, said)
        level, line = said[0]
        self.assertEqual(level, "INFO")
        self.assertTrue(line.startswith(
            "[stall] playback moved again after 8.0 s (%s; on its own; " % stalls.STREAM), line)
        self.assertIn("frames dropped +0", line)

    def test_said_once_more_at_fifteen_seconds_and_no_more(self):
        play = self.playing()
        play.run(2, picture=False)
        said = play.levels(play.run, 30, picture=False)
        self.assertEqual(len(said), 1, said)
        self.assertEqual(said[0][0], "WARNING")
        self.assertTrue(said[0][1].startswith("[stall] still stopped after 15 s: " + stalls.STREAM),
                        said[0][1])

    def test_no_stall_while_paused_seeking_starting_or_at_the_end(self):
        for name, setup in (
                ("paused", lambda p: p.event("pause", True)),
                ("seeking", lambda p: p.event("seeking", True)),
                ("at the end", lambda p: p.event("eof-reached", True))):
            with self.subTest(name):
                play = self.playing()
                setup(play)
                self.assertEqual(play.lines(play.run, 10, picture=False), [])
        with self.subTest("starting"):
            play = _Play(self)
            play.load()
            # never moved since the file loaded: a start (playback_timeout's)
            self.assertEqual(play.lines(play.run, 10, picture=False), [])

    def test_the_clock_starts_again_after_a_pause_and_a_seek(self):
        play = self.playing()
        play.event("pause", True)
        play.run(10, picture=False)
        play.event("pause", False)
        # resumed: two seconds from the resume, not from the last movement
        self.assertEqual([l for l in play.lines(play.run, 1.5, picture=False)
                          if "stopped at" in l], [])
        play2 = self.playing()
        play2.event("seeking", True)
        play2.run(3, picture=False)
        play2.event("seeking", False)
        play2.pos += 600       # landed far away: not a movement
        self.assertEqual([l for l in play2.lines(play2.run, 1.5, picture=False)
                          if "stopped at" in l], [])
        self.assertTrue(any("stopped at 0:10:05" in l
                            for l in play2.lines(play2.run, 1, picture=False)))


class SeekStallTest(unittest.TestCase):
    """The review (1.12.2, Major): mpv keeps ``seeking`` on until playback
    restarts, and libmpv's curl stream waits on a silent connection for ever
    (measured: a seek during a silence kept ``seeking`` on for all of it,
    paused-for-cache off, underrun on, the cache empty), so a seek that never
    lands wrote nothing."""

    def seeking(self, facts=None):
        play = _Play(self, facts)
        play.load()
        play.run(5)
        play.event("seeking", True)
        play.pos = 30.0           # time-pos is the seek's target while it seeks
        return play

    def test_a_seek_not_finished_after_fifteen_seconds_is_a_stall_and_its_end_is_said(self):
        play = self.seeking()
        self.assertEqual(play.lines(play.run, 14.5, picture=False), [])
        said = play.levels(play.run, 20.5, picture=False)
        self.assertEqual(len(said), 1, said)
        level, line = said[0]
        self.assertEqual(level, "WARNING")
        self.assertTrue(line.startswith("[stall] a seek has not finished after 15.0 s, at 0:00:30: "
                                        + stalls.STREAM + " ("), line)
        for fact in ("paused-for-cache no", "buffering 0%", "cache 0.0 s ahead", "underrun yes",
                     "last input rate 0 B/s", "frames dropped 3, decoder-dropped 0, delayed 1",
                     "sound stopped too", "stream warnings 0"):
            self.assertIn(fact, line)
        # playback restarts: the seek's end, how long it took
        play.event("seeking", False)
        said = play.levels(play.run, 0.5)
        self.assertEqual(len(said), 1, said)
        level, line = said[0]
        self.assertEqual(level, "INFO")
        self.assertTrue(line.startswith("[stall] the seek finished after 35.0 s (%s; on its own; "
                                        % stalls.STREAM), line)
        # then it plays on: no stall of its own for the jump
        self.assertEqual([l for l in play.lines(play.run, 5) if "stopped at" in l], [])

    def test_a_full_cache_is_a_hang_and_a_stop_ends_it(self):
        play = self.seeking(FULL)
        began = play.lines(play.run, 15, picture=False)
        self.assertEqual(1, len(began), began)
        self.assertIn(": " + stalls.HANG + " (", began[0])
        play.watch.file_ended("stop")
        ended = play.lines(play.watch.step, read=False)
        self.assertTrue(ended[0].startswith(
            "[stall] over after 15.0 s: the play ended (stop); the seek never finished (%s; "
            % stalls.HANG), ended)


class LateLookTest(unittest.TestCase):
    """The review (1.12.2, Minor): a look more than 4 s late (a sleep, a slow
    answer from mpv) or a speed above 8x moved time-pos further than 4 s and
    counted as "not moved": a false "stopped, 5.0 s ago"."""

    def playing(self):
        play = _Play(self)
        play.load()
        play.run(5)
        return play

    def test_a_late_look_that_moved_is_playing_on(self):
        with self.subTest("the watch's look came 6 s late"):
            play = self.playing()

            def late():
                play.clock.t += 6
                play.pos += 6
                play.sound += 6
                play.watch.step(play.pos, play.sound, read=False)
                play.run(3)
            self.assertEqual(play.lines(late), [])
        with self.subTest("mpv answered time-pos 6 s late"):
            play = self.playing()

            def slow(name):
                if name == "time-pos":
                    play.clock.t += 6
                    play.pos += 6.5
                    play.sound = play.pos
                    return play.pos
                return play.sound if name == "audio-pts" else play.facts.get(name)

            def late():
                play.watch._read = slow
                play.clock.t += 0.5
                play.watch.step()
                play.watch._read = play.facts.get
                play.run(3)
            self.assertEqual(play.lines(late), [])

    def test_after_a_long_gap_with_no_movement_the_two_seconds_start_again(self):
        play = self.playing()
        play.clock.t += 6          # a sleep: nothing watched, time-pos where it was
        self.assertEqual(play.lines(play.watch.step, play.pos, play.sound, read=False), [])
        said = play.lines(play.run, 2, picture=False)
        self.assertEqual(1, len(said), said)
        self.assertTrue(said[0].startswith("[stall] playback stopped at 0:00:05, 2.0 s ago: "), said[0])

    def test_speeds_above_eight_times_are_playing_on(self):
        for speed in (10, 16, 100):
            with self.subTest(speed=speed):
                play = self.playing()
                play.event("speed", speed)

                def fast():
                    for _ in range(12):
                        play.clock.t += stalls.POLL_S
                        play.pos += stalls.POLL_S * speed
                        play.sound += stalls.POLL_S * speed
                        play.watch.step(play.pos, play.sound, read=False)
                self.assertEqual(play.lines(fast), [])


class StallKindTest(unittest.TestCase):

    def kind_of_stall(self, facts, sound):
        play = _Play(self, facts)
        play.load()
        play.run(5)
        if facts.get("paused-for-cache"):
            play.event("paused-for-cache", True)
        said = play.lines(play.run, 2, picture=False, sound=sound)
        return said[0]

    def test_waiting_on_the_stream(self):
        self.assertIn(": " + stalls.STREAM + " (", self.kind_of_stall(DRY, sound=False))

    def test_a_stuck_picture_is_the_sound_moving_without_it(self):
        line = self.kind_of_stall(FULL, sound=True)
        self.assertIn(": " + stalls.PICTURE + " (", line)
        self.assertIn("sound moving", line)

    def test_both_stopped_with_the_cache_full_is_a_hang(self):
        line = self.kind_of_stall(FULL, sound=False)
        self.assertIn(": " + stalls.HANG + " (", line)
        for fact in ("paused-for-cache no", "buffering 100%", "cache 30.0 s ahead",
                     "underrun no", "last input rate 684 KB/s", "forward 19.1 MB"):
            self.assertIn(fact, line)

    def test_kind_rules(self):
        self.assertEqual(stalls.kind_of({"paused-for-cache": True, **FULL}, False), stalls.STREAM)
        self.assertEqual(stalls.kind_of({"demuxer-cache-duration": 0.4}, False), stalls.STREAM)
        self.assertEqual(stalls.kind_of({"demuxer-cache-duration": 9.0,
                                         "cache-buffering-state": 40}, False), stalls.STREAM)
        self.assertEqual(stalls.kind_of({"demuxer-cache-state": {"underrun": True,
                                                                 "cache-duration": 9.0}}, False),
                         stalls.STREAM)
        self.assertEqual(stalls.kind_of({"demuxer-cache-state": {"cache-duration": 9.0}}, False),
                         stalls.HANG)
        self.assertEqual(stalls.kind_of({}, False), stalls.STREAM)
        self.assertEqual(stalls.kind_of({}, True), stalls.PICTURE)


class NudgeTest(unittest.TestCase):

    def stalled(self):
        play = _Play(self)
        play.load("item-a")
        play.run(5)
        play.event("paused-for-cache", True)
        play.run(3, picture=False)
        return play

    def test_pause_and_resume_in_a_stall_then_it_moves(self):
        play = self.stalled()

        def nudge():
            play.event("pause", True)
            play.run(0.5, picture=False)
            play.event("pause", False)
            play.run(0.5, picture=False)
            play.event("paused-for-cache", False)
            play.run(0.5)
        said = play.lines(nudge)
        self.assertEqual(said[0], "[stall] nudge: paused, 3.0 s into the stall (still stopped)")
        self.assertEqual(said[1], "[stall] nudge: resumed, 3.5 s into the stall (still stopped)")
        self.assertTrue(said[2].startswith(
            "[stall] playback moved again after 4.5 s (%s; 1.0 s after resumed; " % stalls.STREAM),
            said[2])

    def test_a_stop_and_a_new_play_then_the_minute_after(self):
        play = self.stalled()

        def stop_and_replay():
            play.run(2, picture=False)
            play.watch.file_ended("stop")
            play.run(1, picture=False)
            play.load("item-a")
            play.run(3, picture=False)    # the new play's start
            play.run(1)                   # it moves
            play.run(60)
        said = play.lines(stop_and_replay)
        self.assertTrue(said[0].startswith(
            "[stall] over after 5.0 s: the play ended (stop); it never moved again (%s; "
            % stalls.STREAM), said[0])
        self.assertEqual(said[1], "[stall] nudge: a new play of the same title, 1.0 s after "
                                  "the stall ended (it never moved again)")
        self.assertEqual(said[2], "[stall] playback moved again, in a new play, 9.5 s after "
                                  "the stall began")
        self.assertEqual(said[3], "[stall] the minute after a stall (%s): a new play of the same "
                                  "title x1, the play ended (stop) x1; playback moved again: yes, "
                                  "9.5 s after it began" % stalls.STREAM)
        self.assertEqual(len(said), 4, said)

    def test_another_title_is_a_new_play(self):
        play = self.stalled()
        play.watch.file_ended("stop")
        play.watch.step(read=False)
        said = play.lines(play.load, "item-b")
        self.assertEqual(said, ["[stall] nudge: a new play, 0.0 s after the stall ended "
                                "(it never moved again)"])

    def test_a_seek_is_a_nudge_and_nothing_outside_a_minute_is(self):
        play = _Play(self)
        play.load()
        play.run(5)

        def seek(play):
            play.event("seeking", True)
            play.run(0.5, picture=False)
            play.event("seeking", False)
            play.run(1)
        with self.assertNoLogs(play.logger, level="DEBUG"):
            seek(play)
        stalled = self.stalled()
        said = stalled.lines(seek, stalled)
        self.assertEqual(said[0], "[stall] nudge: a seek, 3.0 s into the stall (still stopped)")


class RetryTest(unittest.TestCase):

    def test_the_stream_warnings_in_a_stall_with_the_last_offset(self):
        play = _Play(self)
        play.load()
        play.run(5)
        play.event("paused-for-cache", True)
        play.run(2.5, picture=False)
        w = play.watch
        w.note_log("warn", "curl", "Stream error in the HTTP/2 framing layer, "
                                   "retrying (#1) from 52428800")
        w.note_log("warn", "ffmpeg", "https: Will reconnect at 52430000 in 0 second(s), "
                                     "error=End of file.")
        w.note_log("warn", "stream", "something else")
        # not the stream's: not counted
        w.note_log("warn", "ffmpeg/video", "h264: error while decoding MB 1 2")
        w.note_log("info", "curl", "retrying (#9) from 1")
        w.note_log("v", "cache", "reading at 1")
        play.event("paused-for-cache", False)
        said = play.lines(play.run, 0.5)
        self.assertIn("stream warnings 3 in this play, 3 in the stall, the last stream", said[0])
        w.note_log("error", "curl", "transfer failed (#2) from 1234")
        play.event("paused-for-cache", True)
        play.run(2.5, picture=False)
        w.note_log("warn", "curl", "retrying (#2) from 99")
        play.event("paused-for-cache", False)
        said = play.lines(play.run, 0.5)
        self.assertIn("stream warnings 5 in this play, 1 in the stall, the last curl #2 from byte 99", said[0])

    def test_a_break_logged_long_before_the_stall_is_in_its_lines(self):
        # the gate's closed stream (2026-12-06): mpv read ahead, curl's retry came while the file opened, 12 s before the stall
        play = _Play(self)
        w = play.watch
        w.note_log("warn", "curl", "Transferred a partial file, retrying (#1) from 1657909")
        play.load()
        play.run(12)
        play.event("paused-for-cache", True)
        began = play.lines(play.run, 2.5, picture=False)
        self.assertEqual(1, len(began), began)
        self.assertIn("; stream warnings 1 in this play, the last curl #1 from byte 1657909)", began[0])
        play.event("paused-for-cache", False)
        ended = play.lines(play.run, 0.5)
        self.assertIn("stream warnings 1 in this play, 0 in the stall, the last curl #1 from byte 1657909)", ended[0])
        # the next play counts its own
        w.file_ended("stop")
        play.load()
        play.run(5)
        play.event("paused-for-cache", True)
        again = play.lines(play.run, 2.5, picture=False)
        began = [line for line in again if line.startswith("[stall] playback stopped at")]
        self.assertEqual(1, len(began), again)
        self.assertIn("; stream warnings 0)", began[0])

    def test_ffmpeg_retry_offsets(self):
        play = _Play(self)
        w = play.watch
        w.note_log("warn", "ffmpeg", "https: Will reconnect at 52430000 in 1 second(s), error=x")
        w._drain()
        self.assertEqual(w._last_retry, "ffmpeg from byte 52430000")

    def test_stream_prefixes(self):
        for prefix, want in (("curl", True), ("stream", True), ("cache", True),
                             ("demux", True), ("ffmpeg", True), ("ffmpeg/demuxer", True),
                             ("lavf", True), ("mkv", True), ("ffmpeg/video", False),
                             ("ffmpeg/audio", False), ("vo/gpu-next", False),
                             ("cplayer", False), ("", False), (None, False)):
            with self.subTest(prefix):
                self.assertEqual(stalls.is_stream_prefix(prefix), want)


class RetryLineRedactionTest(unittest.TestCase):
    """devlogs (the stall watch): FFmpeg's own lines of a broken transfer keep
    their byte offset; a header line of FFmpeg's still loses its value."""

    def test_ffmpegs_retry_lines_are_kept(self):
        for line in (
                "ffmpeg: https: Will reconnect at 52428800 in 0 second(s), error=End of file.",
                "ffmpeg: http: Stream ends prematurely at 1048576, should be 9437184",
                "ffmpeg: https: Failed to reconnect at 52428800.",
                "ffmpeg: https: HTTP error 503 Service Unavailable",
                "ffmpeg: tls: IO error: Connection reset by peer",
                "12:00:01 [WARNING] mpv: ffmpeg: https: Will reconnect at 7 in 1 second(s), error=x"):
            with self.subTest(line):
                self.assertEqual(proto.redact_mpv(line), line)

    def test_a_header_line_still_loses_its_value(self):
        for line, kept in (
                ("ffmpeg: X-Stream-Key: abcdef123456", "ffmpeg: X-Stream-Key: "),
                ("ffmpeg: https: request: GET /api/v2/stream/s?st=abcdef123456 HTTP/1.1",
                 "ffmpeg: https: "),
                ("ffmpeg: https: header='X-Stream-Key: abcdef123456'", "ffmpeg: https: ")):
            with self.subTest(line):
                said = proto.redact_mpv(line)
                self.assertNotIn("abcdef123456", said)
                self.assertTrue(said.startswith(kept), said)

    def test_a_query_in_a_kept_line_is_still_masked(self):
        said = proto.redact_mpv("ffmpeg: https: Opening 'https://127.0.0.1:1/s?st=abcdef123456' "
                                "for reading")
        self.assertNotIn("abcdef123456", said)
        self.assertIn("Opening 'https://127.0.0.1:1/s?", said)


class ReadAndAttachTest(unittest.TestCase):

    def test_read_property_on_both_backends(self):
        class Libmpv:
            def _get_property(self, name):
                return {"time-pos": 4.5}[name]

        class Ipc:
            def command(self, *args):
                assert args[0] == "get_property"
                return {"time-pos": 7.0}[args[1]]

        self.assertEqual(stalls.read_property(Libmpv(), "time-pos"), 4.5)
        self.assertEqual(stalls.read_property(Ipc(), "time-pos"), 7.0)
        self.assertIsNone(stalls.read_property(Libmpv(), "audio-pts"))
        self.assertIsNone(stalls.read_property(Ipc(), "audio-pts"))

    def test_attach_follows_the_six_properties(self):
        class Ipc:
            """python-mpv-jsonipc's shape: observers by bind_property_observer, reads by command."""

            def __init__(self):
                self.observers = {}

            def bind_property_observer(self, name, handler):
                self.observers.setdefault(name, []).append(handler)
                return len(self.observers)

            def command(self, *args):
                return {"time-pos": 3.5}.get(args[1]) if args[0] == "get_property" else None

        fake = Ipc()
        watch = StallWatch(clock=_Clock())
        watch._thread = object()      # no thread in a test
        watch.attach(fake)
        self.assertEqual(sorted(fake.observers), ["eof-reached", "idle-active", "pause",
                                                  "paused-for-cache", "seeking", "speed"])
        watch.file_loaded("x")
        fake.observers["pause"][0]("pause", True)
        fake.observers["paused-for-cache"][0]("paused-for-cache", True)
        watch.step(read=False)
        self.assertTrue(watch.paused)
        self.assertTrue(watch.cache_paused)
        self.assertTrue(watch.loaded)
        self.assertEqual(watch._read("time-pos"), 3.5)

    def test_a_libmpv_player_is_never_read_from_the_watchs_thread(self):
        class Libmpv:
            """python-mpv's shape: a read racing terminate() crashes the process, so none is made."""

            def __init__(self):
                self.reads = []
                self.observed = []

            def observe_property(self, name, handler):
                self.observed.append(name)

            def _get_property(self, name):
                self.reads.append(name)
                return 1.0

        fake = Libmpv()
        watch = StallWatch(clock=_Clock())
        watch._thread = object()
        watch.attach(fake)
        watch.file_loaded("x")
        watch.step()
        self.assertEqual((fake.observed, fake.reads), ([], []))
        self.assertFalse(watch.loaded)       # nothing queued for it
        self.assertEqual(list(watch._events), [])

    def test_a_new_mpv_ends_a_stall(self):
        play = _Play(self)
        play.load()
        play.run(5)
        play.run(3, picture=False)
        play.watch._thread = object()

        class Ipc:
            def bind_property_observer(self, name, handler):
                return 1

        said = play.lines(lambda: (play.watch.attach(Ipc()), play.watch.step(read=False)))
        self.assertTrue(said[0].startswith("[stall] over after 3.0 s: mpv was replaced"), said)


class ReopenTest(unittest.TestCase):
    """1.12.3 play (the play row's "Decided 4:56 PM"): a stall waiting on the
    stream with raw input 0 for SILENT_S asks for a reopen, at most
    MAX_REOPENS in a row, then gives up once; never while paused, nor with
    bytes coming in or the cache full. The review (1.12.3): a busy answer
    is asked again and counts none, a reopen's wait counts from its file
    loading, the count follows the viewing (not the item), the minute is
    played time, a moving rate is a live link, a stuck seek waits 30 s."""

    def setUp(self):
        self.play = _Play(self)
        self.asked = []
        self.gave_up = []
        self.answer = True
        self.play.watch.on_silent = lambda n: self.asked.append(n) or self.answer
        self.play.watch.on_give_up = lambda: self.gave_up.append(True)
        self.play.load()
        self.play.run(5)

    def reopened(self, moving=3.0):
        """The bridge's restart, as the watch sees it: the file ends, the
        same title loads again and plays ``moving`` s."""
        self.play.watch.file_ended("stop")
        pos = self.play.pos
        self.play.load()
        self.play.pos = self.play.sound = pos
        self.play.run(moving)

    def test_a_silent_stall_asks_for_a_reopen_after_ten_seconds(self):
        play = self.play
        play.run(stalls.SILENT_S - 0.5, picture=False)
        self.assertEqual(self.asked, [])
        said = play.levels(play.run, 0.5, picture=False)
        self.assertEqual(self.asked, [1])
        self.assertIn(("WARNING", "[stall] the stream is silent (no bytes for "
                       "10 s): reopening the play where it is (1 of 3)"), said)
        play.run(stalls.REOPEN_WAIT_S - 1, picture=False)
        self.assertEqual(self.asked, [1], "once per stall")

    def test_three_in_a_row_then_it_gives_up_once(self):
        play = self.play
        for n in (1, 2, 3):
            play.run(stalls.SILENT_S, picture=False)
            self.assertEqual(self.asked, list(range(1, n + 1)))
            self.reopened()
        said = play.levels(play.run, stalls.SILENT_S, picture=False)
        self.assertEqual(self.asked, [1, 2, 3], "no fourth")
        self.assertEqual(self.gave_up, [True])
        self.assertIn(("WARNING", "[stall] the stream is still silent (no "
                       "bytes for 10 s) after 3 reopens in a row: no more "
                       "reopens"), said)
        self.reopened(moving=5)
        play.run(stalls.SILENT_S + 5, picture=False)
        self.assertEqual((self.asked, self.gave_up), ([1, 2, 3], [True]),
                         "said once")

    def test_a_reopen_that_never_moves_is_silent_again(self):
        play = self.play
        play.run(stalls.SILENT_S, picture=False)
        play.watch.file_ended("stop")
        play.load()
        play.run(stalls.REOPEN_WAIT_S - 0.5, picture=False)
        self.assertEqual(self.asked, [1])
        play.run(0.5, picture=False)
        self.assertEqual(self.asked, [1, 2])

    def test_paused_it_is_never_reopened(self):
        play = self.play
        play.run(3, picture=False)
        play.event("pause", True)
        play.run(60, picture=False)
        self.assertEqual(self.asked, [])
        # Play: the silence counts from there
        play.event("pause", False)
        play.run(stalls.SILENT_S - 1, picture=False)
        self.assertEqual(self.asked, [])
        play.run(1.5, picture=False)
        self.assertEqual(self.asked, [1])

    def test_the_reopens_wait_does_not_count_paused_time(self):
        play = self.play
        play.run(stalls.SILENT_S, picture=False)
        play.watch.file_ended("stop")
        play.load()
        play.event("pause", True)
        play.run(stalls.REOPEN_WAIT_S * 3, picture=False)
        self.assertEqual(self.asked, [1])

    def test_bytes_coming_in_or_a_full_cache_is_no_silence(self):
        trickle = dict(DRY, **{"demuxer-cache-state": dict(
            DRY["demuxer-cache-state"], **{"raw-input-rate": 4096})})
        for facts, grows in ((FULL, False), (trickle, True)):
            with self.subTest(facts=facts["demuxer-cache-state"]):
                play = _Play(self, facts)
                if grows:
                    _forward_grows(play)
                asked = []
                play.watch.on_silent = lambda n: asked.append(n) or True
                play.load()
                play.run(5)
                play.run(60, picture=False)
                self.assertEqual(asked, [])

    def test_a_stale_input_rate_with_nothing_arriving_is_silent(self):
        # libmpv 0.42's curl keeps its last rate while nothing arrives (the
        # gate's stall-seek, 8 Dec: "last input rate 919 B/s", forward 7 KB,
        # all 25 s): the forward cache not growing says it
        play = _Play(self, STALE)
        asked = []
        play.watch.on_silent = lambda n: asked.append(n) or True
        play.load()
        play.run(5)
        # the stall is said at 2 s; its first look after that compares
        play.run(stalls.STALL_S + stalls.SILENT_S, picture=False)
        self.assertEqual(asked, [])
        said = play.levels(play.run, 1.0, picture=False)
        self.assertEqual(asked, [1])
        self.assertIn(("WARNING", "[stall] the stream is silent (no bytes for "
                       "10 s): reopening the play where it is (1 of 3)"), said)

    def test_a_stale_rate_with_bytes_trickling_in_is_no_silence(self):
        play = _Play(self, STALE)
        _forward_grows(play, every=4)     # a packet every 2 s
        asked = []
        play.watch.on_silent = lambda n: asked.append(n) or True
        play.load()
        play.run(5)
        play.run(60, picture=False)
        self.assertEqual(asked, [])

    def test_a_stuck_picture_is_never_reopened(self):
        self.play.run(60, picture=False, sound=True)
        self.assertEqual(self.asked, [])

    def test_a_seek_into_a_silence_is_reopened_when_it_is_stuck(self):
        # the review (1.12.3): its own grace, SEEK_SILENT_S from the seek --
        # a seek on a transcode has the server start its encoder again, and
        # the reopen at the seek's 15.5 s killed it
        play = self.play
        play.event("seeking", True)
        play.run(stalls.SEEK_STUCK_S + 0.5, picture=False)
        self.assertEqual(self.asked, [], "said stuck, not reopened")
        play.run(stalls.SEEK_SILENT_S - stalls.SEEK_STUCK_S - 1.0,
                 picture=False)
        self.assertEqual(self.asked, [])
        said = play.levels(play.run, 0.5, picture=False)
        self.assertEqual(self.asked, [1], "silent since the seek began")
        self.assertIn(("WARNING", "[stall] the stream is silent (no bytes for "
                       "30 s): reopening the play where it is (1 of 3)"),
                      said)

    def test_a_seek_whose_bytes_come_late_waits_its_own_silence(self):
        play = self.play
        play.event("seeking", True)
        play.run(20, picture=False)
        _forward_grows(play, every=1)       # bytes 20 s after the seek
        play.run(1, picture=False)
        play.watch._read = lambda name: play.facts.get(name)
        play.run(stalls.SILENT_S - 1, picture=False)
        self.assertEqual(self.asked, [], "past 30 s, but silent only 9 s")
        play.run(1.5, picture=False)
        self.assertEqual(self.asked, [1])

    def test_a_live_link_whose_rate_moves_is_no_silence(self):
        # the review (1.12.3): a slow link bringing a big 4K keyframe: bytes
        # arrive (the rate changes each second) while the forward cache,
        # which holds whole packets, does not grow
        play = _Play(self, STALE)
        state = dict(play.facts["demuxer-cache-state"])

        def read(name):
            if name != "demuxer-cache-state":
                return play.facts.get(name)
            return dict(state, **{"raw-input-rate":
                                  30000 + int(play.clock.t) % 5 * 700})

        play.watch._read = read
        asked = []
        play.watch.on_silent = lambda n: asked.append(n) or True
        play.load()
        play.run(5)
        play.run(90, picture=False)
        self.assertEqual(asked, [])
        play.event("seeking", True)
        play.run(60, picture=False)
        self.assertEqual(asked, [], "nor a seek on it")

    def test_a_minute_of_playing_on_ends_the_run(self):
        play = self.play
        for _ in range(3):
            play.run(stalls.SILENT_S, picture=False)
            self.reopened()
        play.run(stalls.RECOVERED_S)
        play.run(stalls.SILENT_S, picture=False)
        self.assertEqual(self.asked, [1, 2, 3, 1])
        self.assertEqual(self.gave_up, [])

    def test_a_minute_of_playing_with_short_rebuffers_ends_the_run(self):
        # the review (1.12.3): any 2 s stall started the minute again, so a
        # long play with a rebuffer now and then never got its count back
        play = self.play
        for _ in range(3):
            play.run(stalls.SILENT_S, picture=False)
            self.reopened()
        trickle = dict(DRY, **{"demuxer-cache-state": dict(
            DRY["demuxer-cache-state"], **{"raw-input-rate": 50000})})
        for _ in range(3):
            play.run(25)
            play.facts = trickle
            _forward_grows(play)            # bytes arriving: no silence
            play.run(3, picture=False)
            play.facts = dict(DRY)
            play.watch._read = lambda name: play.facts.get(name)
        play.run(5)
        play.run(stalls.SILENT_S, picture=False)
        self.assertEqual(self.asked, [1, 2, 3, 1], "80 s played since")
        self.assertEqual(self.gave_up, [])

    def test_the_minute_counts_from_the_last_reopen(self):
        play = self.play
        play.run(stalls.SILENT_S, picture=False)
        self.reopened(moving=40)
        play.run(stalls.SILENT_S, picture=False)
        self.reopened(moving=40)
        play.run(stalls.SILENT_S, picture=False)
        self.assertEqual(self.asked, [1, 2, 3], "40 s since the last")

    def test_a_new_play_or_another_item_starts_the_count_again(self):
        """As the real player and the bridge do it: the play hook's
        `new_viewing` for every start that is not a restart, and the item
        at file-loaded the player's ``_video`` before the load -- None for a
        play's first, the outgoing one for the next."""
        play = _Play(self)
        asked, gave_up = [], []
        play.watch.on_silent = lambda n: asked.append(n) or True
        play.watch.on_give_up = lambda: gave_up.append(True)
        # a `play`: the hook's new viewing, then its file (no _video yet)
        play.watch.new_viewing()
        play.load(None)
        play.run(5)
        for _ in range(3):
            # each reopen of the first item: the same viewing, now named
            play.run(stalls.SILENT_S + 0.5, picture=False)
            play.watch.file_ended("stop")
            pos = play.pos
            play.load("ep1")
            play.pos = play.sound = pos
            play.run(3)
        self.assertEqual(asked, [1, 2, 3], "a reopen is no new title")
        play.run(stalls.SILENT_S + 0.5, picture=False)
        self.assertEqual(gave_up, [True])
        play.run(30)
        # the next episode by itself: its end, the hook's new viewing, its
        # file with the OUTGOING item's id
        play.watch.file_ended("eof")
        play.watch.new_viewing()
        play.load("ep1")
        play.run(20)
        play.run(stalls.SILENT_S + 0.5, picture=False)
        self.assertEqual(asked, [1, 2, 3, 1], "the next episode's count")
        self.assertEqual(gave_up, [True])
        # a `play` of the same title again
        play.watch.new_viewing()
        play.watch.file_ended("stop")
        play.load("ep1")
        play.run(3)
        play.run(stalls.SILENT_S + 0.5, picture=False)
        self.assertEqual(asked, [1, 2, 3, 1, 1])

    def _busy_play(self):
        """A watch whose hook answers as the bridge does: busy while the
        last reopen is still queued or opening (``self.queued``)."""
        play = _Play(self)
        self.calls, self.asked, self.gave_up = [], [], []
        self.queued = False

        def on_silent(n):
            self.calls.append(n)
            if self.queued:
                return stalls.BUSY
            self.asked.append(n)
            self.queued = True
            return stalls.ASKED

        play.watch.on_silent = on_silent
        play.watch.on_give_up = lambda: self.gave_up.append(True)
        play.load()
        play.run(5)
        self.play = play                    # for `reopened`
        return play

    def test_a_slow_reopen_is_waited_for_then_not_left_frozen(self):
        # the review (1.12.3, Major): the reopen's PlaybackInfo over 20 s
        # refused attempt 2 and cleared the wait; the reopened file then
        # never moved, and no stall begins while a file starts: frozen with
        # no word, for good
        play = self._busy_play()
        play.run(stalls.SILENT_S + 0.5, picture=False)
        self.assertEqual(self.asked, [1])
        said = play.levels(play.run, stalls.REOPEN_WAIT_S + 10, picture=False)
        self.assertEqual(self.asked, [1], "the slow one is waited for")
        self.assertGreater(len(self.calls), 1, "asked again meanwhile")
        self.assertEqual(self.gave_up, [])
        self.assertIn(("INFO", "[stall] the stream is silent (the reopened "
                       "play has not moved for 20 s), and a start is still "
                       "under way: reopening it is asked again in 5 s"), said)
        # the reopen's file loads at last, and never moves
        self.queued = False
        play.watch.file_ended("stop")
        play.load()
        play.run(stalls.REOPEN_WAIT_S - 0.5, picture=False)
        self.assertEqual(self.asked, [1], "20 s from its file loading")
        play.run(0.5, picture=False)
        self.assertEqual(self.asked, [1, 2])
        for _ in range(2):
            self.queued = False
            play.watch.file_ended("stop")
            play.load()
            play.run(stalls.REOPEN_WAIT_S, picture=False)
        self.assertEqual(self.asked, [1, 2, 3])
        self.assertEqual(self.gave_up, [True], "said once: stream_lost")

    def test_reopens_queued_back_to_back_never_give_up_before_one_ran(self):
        # the review (1.12.3, finding 7): the bridge took attempts 2 and 3
        # while 1 was still queued, and "stream lost" came before any ran
        play = self._busy_play()
        play.run(stalls.SILENT_S + 0.5, picture=False)
        play.run(3 * stalls.REOPEN_WAIT_S + 1, picture=False)
        self.assertEqual((self.asked, self.gave_up), ([1], []))
        # it runs: the file ends and loads again, and plays on
        self.queued = False
        self.reopened(moving=5)
        self.assertEqual((self.asked, self.gave_up), ([1], []))

    def test_the_old_file_moving_before_the_reopen_ran_still_waits_on_it(self):
        play = self._busy_play()
        play.run(stalls.SILENT_S + 0.5, picture=False)
        play.run(2)                         # the old connection's bytes back
        self.queued = False
        play.watch.file_ended("stop")       # the reopen runs anyway
        play.load()
        play.run(stalls.REOPEN_WAIT_S, picture=False)
        self.assertEqual(self.asked, [1, 2], "its file never moved")

    def test_nothing_to_reopen_spends_no_reopen(self):
        play = self.play
        self.answer = False
        play.run(stalls.SILENT_S, picture=False)
        self.assertEqual(self.asked, [1])
        self.answer = True
        self.reopened()
        play.run(stalls.SILENT_S, picture=False)
        self.assertEqual(self.asked, [1, 1])

    def test_without_a_hook_it_only_logs(self):
        play = _Play(self)
        play.load()
        play.run(5)
        said = play.lines(play.run, 60, picture=False)
        self.assertFalse([line for line in said if "reopen" in line], said)


class WiringTest(unittest.TestCase):
    """player.py hands the watch each mpv, each file's start and end and each
    log line (read from its source: importing it builds an mpv)."""

    def test_player_wires_the_watch(self):
        with open(os.path.join(_BACKEND, "jellyfin_mpv_shim", "player.py"),
                  encoding="utf-8") as f:
            tree = ast.parse(f.read())
        calls = {}
        for node in ast.walk(tree):
            if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
                for inner in ast.walk(node):
                    if (isinstance(inner, ast.Call) and isinstance(inner.func, ast.Attribute)
                            and isinstance(inner.func.value, ast.Attribute)
                            and inner.func.value.attr == "WATCH"):
                        calls.setdefault(inner.func.attr, set()).add(node.name)
        self.assertEqual(calls, {
            "attach": {"_bind_mpv_handlers"},
            "file_loaded": {"_on_file_loaded"},
            "file_ended": {"_on_end_file"},
            "note_log": {"mpv_log_handler"},
        })

    def test_the_watch_imports_no_player(self):
        code = ("import sys; sys.path.insert(0, %r); "
                "import jellyfin_mpv_shim.playback_stalls; "
                "print('jellyfin_mpv_shim.player' in sys.modules)" % _BACKEND)
        out = subprocess.run([sys.executable, "-I", "-c", code],
                             capture_output=True, text=True, timeout=60)
        self.assertEqual(out.stdout.strip(), "False", out.stderr)


if __name__ == "__main__":
    unittest.main()
