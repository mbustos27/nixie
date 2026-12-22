"""1.21.1, "paused stays paused".

Every start ended by unpausing (`PlayerManager._play_media`'s last act), and
a restart of the item playing is a start: a viewer who was paused and picked
a quality, an audio or subtitle track that needs a new stream, or a place
outside a Silo plan's window, got a film that began to play by itself. The
same family as the paused Silo show of 2026-12-07.

Now the bridge's play() hook says, for a restart, what the viewer last asked
for (`Bridge._restart_stays_paused`: mpv's pause, read as the restart
begins), and the start ends there (``stay_paused``).

`tests.test_bridge.FakePM.play` ends as the real start does: playing, unless
it was asked to stay paused. So every "stays paused" here fails without the
hook's line, and every "still starts" here fails if the hook says too much.
"""

# Run as a script, this is what puts the repo root on sys.path -- without
# it `jellyfin_mpv_shim` resolves to whatever is pip-installed. A no-op
# under `discover`; tests/test_module_paths.py is the guard.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import unittest

from jellyfin_mpv_shim import playback_stalls
from tests import test_bridge as tb
from tests import test_bridge_silo as ts
from tests.test_bridge_quality import QualityCase


class JellyfinRestartTest(QualityCase):
    """A quality change and a track change that needs a new stream, on a
    Jellyfin item (the hunt's orders 2 and 3)."""

    def paused(self):
        self.pm._player.pause = True

    def state(self):
        return self.bridge.tracker.snapshot(self.bridge._observe())["state"]

    def test_paused_a_quality_change_stays_paused(self):
        self.paused()
        self.server_converts()
        self.set_quality(8_000_000)
        self.assertEqual(self.a.playback_info["PlaySessionId"],
                         "ps-transcode", "the restart took")
        self.assertTrue(self.pm._player.pause,
                        "the film began to play by itself")
        self.assertEqual(self.state(), "paused")

    def test_paused_an_audio_or_subtitle_restart_stays_paused(self):
        self.pm.restart_on_tracks = True
        for cmd, args in (("set_audio", {"index": 3}),
                          ("set_subtitle", {"index": 2}),
                          ("set_subtitle", {"index": -1})):
            with self.subTest(cmd=cmd, args=args):
                self.paused()
                epoch = self.pm._play_epoch
                self.assertTrue(self.send(cmd, args)["ok"])
                self.run_plays()
                self.assertEqual(self.pm._play_epoch, epoch + 1,
                                 "the restart took")
                self.assertTrue(self.pm._player.pause)
                self.assertEqual(self.state(), "paused")

    def test_it_stays_paused_over_several_restarts(self):
        """A flag one restart leaves set is the next restart's bug."""
        self.paused()
        for n, bitrate in enumerate((8_000_000, 4_000_000, 2_000_000)):
            self.server_converts("ps-%d" % n)
            self.set_quality(bitrate)
            self.assertTrue(self.pm._player.pause, "restart %d played" % n)
        # ... and Play then plays, and the next restart plays on
        self.assertTrue(self.send("unpause")["ok"])
        self.assertFalse(self.pm._player.pause)
        self.server_sends_the_file()
        self.set_quality(original=True)
        self.assertFalse(self.pm._player.pause,
                         "a restart of a playing item ended paused")

    # -- the other way: these must still start playing ----------------------

    def test_playing_a_quality_or_track_change_plays_on(self):
        self.server_converts()
        epoch = self.pm._play_epoch
        self.set_quality(8_000_000)
        self.assertFalse(self.pm._player.pause)
        self.pm.restart_on_tracks = True
        self.send("set_audio", {"index": 3})
        self.run_plays()
        self.assertEqual(self.pm._play_epoch, epoch + 2, "both took")
        self.assertFalse(self.pm._player.pause)
        self.assertEqual(self.state(), "playing")

    def test_play_pressed_during_the_restart_plays(self):
        """Paused, a quality change, and Play (the viewer's, or a Watch
        together or SyncPlay group's play command: the same ``unpause``)
        while the new stream is opening: queued behind the start, and it
        plays."""
        self.paused()
        self.server_converts()
        self.pm.on_load = lambda: self.assertTrue(
            self.elsewhere("unpause")["ok"])
        self.set_quality(8_000_000)
        self.run_plays()            # what was queued during the start
        self.assertEqual(self.a.playback_info["PlaySessionId"],
                         "ps-transcode")
        self.assertFalse(self.pm._player.pause, "Play was undone")

    def test_pause_pressed_during_the_restart_pauses(self):
        self.server_converts()
        self.pm.on_load = lambda: self.assertTrue(
            self.elsewhere("pause")["ok"])
        self.set_quality(8_000_000)
        self.run_plays()
        self.assertTrue(self.pm._player.pause, "Pause was undone")

    def test_play_pressed_while_the_restart_waits_its_turn_plays(self):
        """A group's play command (or the viewer's) that lands before the
        play worker reaches the restart."""
        self.paused()
        self.server_converts()
        self.assertTrue(self.send("set_quality", {"bitrate": 8_000_000,
                                                  "original": False})["ok"])
        self.assertTrue(self.send("unpause")["ok"])
        self.run_plays()
        self.assertEqual(self.a.playback_info["PlaySessionId"],
                         "ps-transcode")
        self.assertFalse(self.pm._player.pause)

    def test_the_next_episode_starts_playing_whatever_mpvs_pause_was(self):
        """mpv pauses a file it keeps open at its end (keep-open), and a
        viewer may have paused in the credits and pressed Next: the next
        item is a start of its own, never "stay paused"."""
        for how in ("auto-advance", "next"):
            with self.subTest(how=how):
                current = self.pm._video
                following = tb.FakeVideo(tb.B if current.item_id == tb.A
                                         else tb.A)
                self.pm._player.pause = True
                self.pm.queue_next = following
                if how == "next":
                    self.assertTrue(self.send("next")["ok"])
                    self.run_plays()
                else:
                    self.pm.finished_callback(True, self.pm._play_epoch)
                self.assertIs(self.pm._video, following)
                self.assertFalse(self.pm._player.pause,
                                 "the next episode sat paused")

    def test_the_same_item_played_again_starts_playing(self):
        """A ``play`` of the item already playing is a new viewing (a new
        video), not a restart."""
        self.paused()
        self.assertTrue(self.send("play", {"itemIds": [tb.A]})["ok"])
        self.run_plays()
        self.assertIsNot(self.pm._video, self.a)
        self.assertFalse(self.pm._player.pause)

    def test_mpv_that_cannot_be_read_plays_on(self):
        class Unreadable(tb.FakeHandle):
            broken = 0

            @property
            def pause(self):
                if self.broken:
                    self.broken -= 1
                    raise TimeoutError("mpv did not answer")
                return self._pause

            @pause.setter
            def pause(self, value):
                self._pause = value

        handle = Unreadable()
        self.pm._player = handle
        self.server_converts()
        self.assertTrue(self.send("set_quality", {"bitrate": 8_000_000,
                                                  "original": False})["ok"])
        handle.broken = 1           # the restart's read, and no other
        self.run_plays()
        self.assertEqual(handle.broken, 0, "the restart read mpv's pause")
        self.assertEqual(self.a.playback_info["PlaySessionId"],
                         "ps-transcode")
        self.assertFalse(handle.pause)


class ReopenAfterAnOutageTest(tb.BridgeCase):
    """The silent stream's reopen (`_stream_silent`): playing, it plays on;
    paused, it stays paused."""

    def setUp(self):
        super().setUp()
        saved = (playback_stalls.WATCH.on_silent,
                 playback_stalls.WATCH.on_give_up)

        def restore():
            (playback_stalls.WATCH.on_silent,
             playback_stalls.WATCH.on_give_up) = saved

        self.addCleanup(restore)
        self.connect_server()
        self.runtime.start_plays = True
        self.pm = self.runtime.pm
        self.send("play", {"itemIds": [tb.A]})
        self.run_plays()

    def reopen(self):
        epoch = self.pm._play_epoch
        self.assertEqual(self.bridge._stream_silent(1), playback_stalls.ASKED)
        self.run_plays()
        self.assertEqual(self.pm._play_epoch, epoch + 1, "the reopen took")

    def test_playing_it_plays_on(self):
        self.reopen()
        self.assertFalse(self.pm._player.pause)

    def test_paused_it_stays_paused(self):
        self.pm._player.pause = True
        self.reopen()
        self.assertTrue(self.pm._player.pause)


class SiloRestartTest(ts.SiloBridgeCase):
    """Silo's restarts: a seek outside the plan's window (the hunt's order
    1), and the stream link that runs out, with a Pause or a Play pressed
    while that one waits on the play worker (M4, both orders)."""

    playing = ts.PositionsTest.playing
    silo_plan = ts.PositionsTest.silo_plan
    restarts = ts.PositionsTest.restarts

    def windowed(self, paused):
        """A remux whose window is 0 to 600 s, at 100 s."""
        pm, video = self.playing(0.0, 100.0)
        self.silo_plan(video, 0.0, seekWindowStartSeconds=0.0,
                       seekWindowEndSeconds=600.0)
        pm._player.pause = paused
        return pm, video

    def test_paused_a_seek_outside_the_window_stays_paused(self):
        pm, video = self.windowed(paused=True)
        for cmd, args, target in (
                ("seek", {"positionTicks": 9000000000}, 900.0),
                ("seek_relative", {"seconds": 600}, 700.0)):
            with self.subTest(cmd=cmd):
                seen = self.restarts(pm, lambda: self.send(cmd, args))
                self.assertEqual([(a, op) for a, _k, op in seen],
                                 [((target,), "seek_reanchor")])
                self.assertEqual(seen[0][1].get("stay_paused"), True)
                self.assertTrue(pm._player.pause,
                                "it played from the place sought")

    def test_paused_a_seek_on_an_open_ended_window_stays_paused(self):
        """An open-ended window takes every seek to Silo: every seek of a
        paused converted play started it."""
        pm, video = self.playing(0.0, 100.0)
        self.silo_plan(video, 0.0)
        pm._player.pause = True
        seen = self.restarts(pm, lambda: self.send(
            "seek", {"positionTicks": 3000000000}))
        self.assertEqual(len(seen), 1)
        self.assertTrue(pm._player.pause)

    def test_playing_a_seek_outside_the_window_plays_on(self):
        pm, video = self.windowed(paused=False)
        seen = self.restarts(pm, lambda: self.send(
            "seek", {"positionTicks": 9000000000}))
        self.assertEqual(len(seen), 1)
        self.assertNotIn("stay_paused", seen[0][1])
        self.assertFalse(pm._player.pause)

    def refresh(self):
        answer = self.send("refresh_stream", {"playSessionId": "s1"})
        self.assertEqual(answer["result"], {"restarted": True})

    def test_a_pause_while_the_link_refresh_waits_is_kept(self):
        """M4, order 1: asked while playing, the play worker busy; Pause
        lands on mpv at once; then the restart runs."""
        pm, video = self.windowed(paused=False)

        def act():
            self.refresh()                      # queued, not run
            self.assertTrue(self.send("pause")["ok"])
            self.assertTrue(pm._player.pause, "Pause reached mpv (control)")

        seen = self.restarts(pm, act)
        self.assertEqual(len(seen), 1, "the restart ran")
        self.assertTrue(pm._player.pause, "the Pause was undone")

    def test_a_play_while_the_link_refresh_waits_is_kept(self):
        """M4, order 2: asked while paused; Play before the job runs."""
        pm, video = self.windowed(paused=True)

        def act():
            self.refresh()
            self.assertTrue(self.send("unpause")["ok"])
            self.assertFalse(pm._player.pause, "Play reached mpv (control)")

        seen = self.restarts(pm, act)
        self.assertEqual(len(seen), 1)
        self.assertFalse(pm._player.pause, "the Play was undone")

    def crossing(self, first, then):
        pm, video = self.windowed(paused=first)

        def act():
            self.send("seek", {"positionTicks": 9000000000})
            self.assertTrue(self.send(then)["ok"])

        self.assertEqual(len(self.restarts(pm, act)), 1)
        return pm

    def test_a_pause_while_a_seek_restart_waits_is_kept(self):
        self.assertTrue(self.crossing(False, "pause")._player.pause)

    def test_a_play_while_a_seek_restart_waits_is_kept(self):
        self.assertFalse(self.crossing(True, "unpause")._player.pause)

    def test_a_restart_that_finds_no_stream_leaves_the_pause_alone(self):
        pm, video = self.windowed(paused=True)
        for paused in (True, False):
            with self.subTest(paused=paused):
                pm._player.pause = paused
                pm.next_play = "fail"
                self.restarts(pm, lambda: self.send(
                    "seek", {"positionTicks": 9000000000}))
                self.assertEqual(bool(pm._player.pause), paused)


if __name__ == "__main__":
    unittest.main()
