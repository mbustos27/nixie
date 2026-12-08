"""Nixie 1.12.3 (the play stream): the reopen after a silent stream, over the
bridge (BRIDGE.md section 5 ``reconnecting``). The stall watch decides when
(test_playback_stalls' ReopenTest); here, what the bridge does when asked:
the item restarts where it is with its tracks, a ``reconnecting`` event for
the UI's note, nothing when there is nothing to reopen, the words when a
reopen finds no stream, and ``stream_lost`` once the watch gives up.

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

from jellyfin_mpv_shim import playback_stalls  # noqa: E402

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
        self.assertEqual((self.a.aid, self.a.sid), (1, 3), "its tracks kept")
        self.assertEqual(self.events("error"), [])

    def test_nothing_to_reopen(self):
        with self.bridge._state_lock:
            self.bridge.opening = self.a
        self.assertFalse(self.bridge._stream_silent(1), "a start under way")
        with self.bridge._state_lock:
            self.bridge.opening = None
        self.assertTrue(self.send("stop")["ok"])
        self.pm.run_deferred()
        self.assertIsNone(self.pm._video)
        self.assertFalse(self.bridge._stream_silent(1), "stopped")
        self.assertEqual(self.events("reconnecting"), [])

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


if __name__ == "__main__":
    unittest.main()
