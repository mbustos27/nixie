"""Nixie 1.12.3 (the play stream): the reopen after a silent stream, over the
bridge (BRIDGE.md section 5 ``reconnecting``). The stall watch decides when
(test_playback_stalls' ReopenTest); here, what the bridge does when asked:
the item restarts where it is with its tracks, a ``reconnecting`` event for
the UI's note, busy while a start or the last reopen is under way, nothing
when there is nothing to reopen, the words when a reopen finds no stream,
and ``stream_lost`` once the watch gives up.

Driven with test_bridge's stand-ins (nothing imports ``player``)."""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import unittest
from unittest import mock

# The module, not its classes: a TestCase imported by name would run twice.
from tests import test_bridge as tb

from jellyfin_mpv_shim import playback_stalls, skip_rules  # noqa: E402

A = tb.A


class ReopenBridgeTest(tb.BridgeCase):
    def setUp(self):
        super().setUp()
        saved = (playback_stalls.WATCH.on_silent,
                 playback_stalls.WATCH.on_give_up)
        self.addCleanup(self.restore_hooks, saved)
        self.connect_server()
        self.runtime.start_plays = True
        self.pm = self.runtime.pm
        self.assertTrue(self.send("play", {"itemIds": [A]})["ok"])
        self.run_plays()
        self.a = self.pm._video
        self.a.aid, self.a.sid = 1, 3
        self.a.item = {"Name": "Mac's Big Break", "Type": "Episode",
                       "SeriesName": "Sunny", "ParentIndexNumber": 6,
                       "IndexNumber": 4}

    @staticmethod
    def restore_hooks(saved):
        (playback_stalls.WATCH.on_silent,
         playback_stalls.WATCH.on_give_up) = saved

    def events(self, name):
        return [m["data"] for m in self.messages() if m.get("event") == name]

    def test_the_watch_is_wired_to_this_bridge(self):
        self.assertEqual(playback_stalls.WATCH.on_silent,
                         self.bridge._stream_silent)
        self.assertEqual(playback_stalls.WATCH.on_give_up,
                         self.bridge._stream_given_up)
        with mock.patch.object(playback_stalls.WATCH, "new_viewing") as seen:
            self.assertTrue(self.send("play", {"itemIds": [A]})["ok"])
        seen.assert_called_once_with()

    def test_a_silent_stream_is_reopened_where_it_is_with_its_tracks(self):
        self.assertTrue(self.bridge._stream_silent(1))
        self.assertEqual(self.events("reconnecting"),
                         [{"itemId": A, "attempt": 1, "of": 3}])
        before = self.pm.journal.count(("restart_playback",))
        self.run_plays()
        self.assertEqual(self.pm.journal.count(("restart_playback",)),
                         before + 1)
        self.assertIs(self.pm._video, self.a)
        # what the restart posts and where it starts: ReopenPositionTest
        self.assertEqual((self.a.aid, self.a.sid), (1, 3), "its tracks kept")
        self.assertEqual(self.events("error"), [])

    def test_a_start_under_way_is_busy_and_nothing_playing_is_nothing(self):
        # the review (1.12.3, Major): a start under way is "busy" (the watch
        # waits and asks again, counting none), not "nothing to reopen"
        busy = playback_stalls.BUSY
        with self.bridge._state_lock:
            self.bridge.opening = self.a
        self.assertEqual(self.bridge._stream_silent(1), busy,
                         "a start (or the reopen's restart) opening")
        with self.bridge._state_lock:
            self.bridge.opening = None
            self.bridge.pending = {"itemIds": [A], "index": 0}
        self.assertEqual(self.bridge._stream_silent(1), busy,
                         "a play waiting")
        with self.bridge._state_lock:
            self.bridge.pending = None
        self.assertTrue(self.send("stop")["ok"])
        self.pm.run_deferred()
        self.assertIsNone(self.pm._video)
        self.assertFalse(self.bridge._stream_silent(1), "stopped")
        self.assertEqual(self.events("reconnecting"), [])

    def test_a_reopen_queued_or_running_is_busy(self):
        # the review (1.12.3, finding 7): attempts 2 and 3 were taken while
        # 1 was still queued, and "stream lost" came before any reopen ran
        self.assertEqual(self.bridge._stream_silent(1),
                         playback_stalls.ASKED)
        self.assertEqual(self.bridge._stream_silent(2),
                         playback_stalls.BUSY, "the first still queued")
        seen = []
        self.pm.on_negotiate = lambda: seen.append(
            self.bridge._stream_silent(2))
        self.run_plays()
        self.assertEqual(seen, [playback_stalls.BUSY], "and while it runs")
        self.assertEqual(self.pm.journal.count(("restart_playback",)), 1)
        self.assertEqual(self.bridge._stream_silent(2),
                         playback_stalls.ASKED, "done: the next may go")
        self.assertEqual([e["attempt"] for e in self.events("reconnecting")],
                         [1, 2])

    def test_a_reopen_dropped_by_a_play_is_not_busy_for_ever(self):
        self.assertEqual(self.bridge._stream_silent(1),
                         playback_stalls.ASKED)
        # a play before the reopen ran: its job is dropped, its finally
        # never runs
        self.assertTrue(self.send("play", {"itemIds": [A]})["ok"])
        before = self.pm.journal.count(("restart_playback",))
        self.run_plays()
        self.assertEqual(self.pm.journal.count(("restart_playback",)), before,
                         "dropped")
        self.assertEqual(self.bridge._stream_silent(1),
                         playback_stalls.ASKED)

    def test_every_start_but_a_restart_is_a_new_viewing(self):
        # the review (1.12.3, finding 3): the count of reopens carried into
        # the next episode (the player names the outgoing item at its
        # file-loaded): the play hook says each start that is no restart
        b = tb.FakeVideo(tb.B, name="Next", client=self.a.client)
        with mock.patch.object(playback_stalls.WATCH, "new_viewing") as seen:
            self.pm.restart_playback()      # a reopen, a track change
            self.assertEqual(seen.call_count, 0, "a restart goes on")
            self.pm.queue_next = b
            self.assertTrue(self.send("next")["ok"])
            self.run_plays()
            self.pm.run_deferred()
            self.assertIs(self.pm._video, b)
            self.assertEqual(seen.call_count, 1, "the next item")
            self.pm.queue_next = tb.FakeVideo(A, name="Again",
                                              client=self.a.client)
            self.pm._queue_finished()       # the end: the auto-advance
            self.pm.run_deferred()
            self.assertEqual(seen.call_count, 2, "an auto-advance")

    def test_a_reopen_that_finds_no_stream_says_so(self):
        self.pm.on_negotiate = lambda: setattr(self.a, "play_method", None)
        self.pm.next_play = "fail"
        self.assertTrue(self.bridge._stream_silent(2))
        with self.assertLogs("bridge", "WARNING"):
            self.run_plays()
        # the tracker's next update says it (as a track change's)
        errors = [d for n, d in self.bridge.tracker.update(
            self.bridge._observe()) if n == "error"]
        self.assertEqual(len(errors), 1, errors)
        self.assertEqual(
            errors[0]["message"],
            '"Sunny — S6E4 · Mac\'s Big Break" could not be opened again '
            "after its stream stopped: the server offered no stream this "
            "player can play. Check this PC's connection, then play it "
            "again.")
        self.assertFalse(errors[0]["fatal"])

    def test_after_the_last_reopen_it_says_so_once(self):
        self.bridge._stream_given_up()
        error, = self.events("error")
        self.assertEqual(error["code"], "stream_lost")
        self.assertFalse(error["fatal"])
        self.assertEqual(
            error["message"],
            'The stream of "Sunny — S6E4 · Mac\'s Big Break" stopped, and '
            "opening it again 3 times didn't bring it back. Check this PC's "
            "connection, then play it again.")
        for raw in (A, "http", "ps-"):
            self.assertNotIn(raw, error["message"])

    def test_the_watch_waits_for_a_slow_reopen_through_the_bridge(self):
        """The review (1.12.3, Major), end to end: the reopen's restart
        still negotiating 20 s later is waited for (busy), not refused and
        forgotten; its file then never moves, and the next one is asked."""
        from tests.test_playback_stalls import DRY, _Play

        play = _Play(self, DRY)
        play.watch.on_silent = self.bridge._stream_silent
        play.watch.on_give_up = self.bridge._stream_given_up
        play.load()
        play.run(5)
        play.run(playback_stalls.SILENT_S, picture=False)
        self.assertEqual(len(self.events("reconnecting")), 1)

        def slow_negotiation():
            # the play worker is in the reopen's PlaybackInfo: 25 s pass
            play.run(playback_stalls.REOPEN_WAIT_S + 5, picture=False)
            play.watch.file_ended("stop")

        self.pm.on_negotiate = slow_negotiation
        self.run_plays()
        play.load()                         # the reopen's file
        self.assertEqual(len(self.events("reconnecting")), 1,
                         "nothing asked while it opened")
        play.run(playback_stalls.REOPEN_WAIT_S, picture=False)
        self.assertEqual([e["attempt"] for e in self.events("reconnecting")],
                         [1, 2], "its file never moved: the next one")
        self.assertEqual(self.events("error"), [])

    def test_the_watch_and_the_bridge_together(self):
        """A watch of its own, its hooks the bridge's: the silence, the
        reopen asked, the restart on the play worker."""
        from tests.test_playback_stalls import DRY, _Play

        play = _Play(self, DRY)
        play.watch.on_silent = self.bridge._stream_silent
        play.watch.on_give_up = self.bridge._stream_given_up
        play.load()
        play.run(5)
        play.run(playback_stalls.SILENT_S, picture=False)
        self.assertEqual(self.events("reconnecting"),
                         [{"itemId": A, "attempt": 1, "of": 3}])
        self.run_plays()
        self.assertIn(("restart_playback",), self.pm.journal)


class RealRestartPM(tb.FakePM):
    """`PlayerManager.restart_playback` as the real one is: mpv's time,
    ``no_initial_timeline``, ``apply_memory=False``; and play() records
    what reached it -- the position and the tracks the negotiation
    posts."""

    def __init__(self, journal):
        super().__init__(journal)
        self.handed = []

    def play(self, video, *args, **kwargs):
        self.handed.append((args, dict(kwargs), video.aid, video.sid))
        return super().play(video, *args, **kwargs)

    def restart_playback(self):
        with self._lock:
            self._note("restart_playback")
            video = self._video
            if video is None:
                return False
            self.play(video, self._player.playback_time,
                      no_initial_timeline=True, apply_memory=False)
            return True


class ReopenPositionTest(tb.BridgeCase):
    """The review (1.12.3): "tracks kept" was a fake restart that never
    touched tracks. Here the restart is the real one's shape: the reopen
    asks for the item at mpv's position, with the tracks the viewer had,
    and the kept choices (a play's first item only) are not put over them."""

    def setUp(self):
        super().setUp()
        saved = (playback_stalls.WATCH.on_silent,
                 playback_stalls.WATCH.on_give_up)
        self.addCleanup(ReopenBridgeTest.restore_hooks, saved)
        original = self.runtime.start_player

        def start_player(window, defer_surface=False):
            result = original(window, defer_surface)
            pm = RealRestartPM(self.runtime.journal)
            pm._player._force_window = self.runtime.pm._player._force_window
            self.runtime.pm = pm
            return result

        self.runtime.start_player = start_player
        self.connect_server()
        self.runtime.start_plays = True
        self.pm = self.runtime.pm
        self.assertIsInstance(self.pm, RealRestartPM)
        self.assertTrue(self.send("play", {"itemIds": [A]})["ok"])
        self.run_plays()

    def test_the_reopen_plays_on_from_the_spot_with_its_tracks(self):
        from jellyfin_mpv_shim import track_choices

        video = self.pm._video
        video.aid, video.sid = 1, 3        # picked in the player
        self.pm._player.playback_time = 1234.5
        store = track_choices.TrackChoices()
        store.keep_subtitles(skip_rules.current_account(),
                             None, None)    # a kept "off" for the profile
        with mock.patch.object(track_choices, "store", return_value=store):
            self.assertEqual(self.bridge._stream_silent(1),
                             playback_stalls.ASKED)
            self.run_plays()
        args, kwargs, aid, sid = self.pm.handed[-1]
        self.assertEqual(args[:1], (1234.5,), "where it was")
        self.assertIs(kwargs.get("apply_memory"), False)
        self.assertTrue(kwargs.get("no_initial_timeline"))
        self.assertNotIn("is_initial_play", kwargs)
        self.assertEqual((aid, sid), (1, 3), "the tracks it had, posted")
        self.assertIs(self.pm._video, video)
        self.assertEqual((video.aid, video.sid), (1, 3))


if __name__ == "__main__":
    unittest.main()
