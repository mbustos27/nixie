"""FluentFin MPV (1.12.3 logs): a cancelled start's echoes in the log.

Back while a video starts sends ``stop``; the stream mpv is opening is cut,
and its demuxer complains ("corrupted STTS atom", "avformat_open_input()
failed"). Those lines, for a while after a stop that cancelled a start and
until the next play, are logged at info as that start's side effect; a load
that fails with no stop keeps mpv's level (`cancelled_start`).

Nothing here imports ``player`` (no mpv is built): the log handler's part is
in tests/test_playback_failure.py, which imports it already.
"""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import unittest
from unittest import mock

from tests.test_bridge import A, BridgeCase

from jellyfin_mpv_shim import cancelled_start  # noqa: E402


class Clock:
    def __init__(self):
        self.now = 100.0

    def __call__(self):
        return self.now


class EchoesTest(unittest.TestCase):

    def setUp(self):
        self.clock = Clock()
        self.echoes = cancelled_start.Echoes(self.clock)

    def test_nothing_is_an_echo_without_a_cancelled_start(self):
        """A load that fails with no stop: mpv's own level, as before."""
        self.assertIsNone(self.echoes.note("error", "lavf"))
        self.assertIsNone(self.echoes.note("error", "ffmpeg/demuxer"))

    def test_the_demuxers_loud_lines_after_a_cancel_are_its_echoes(self):
        self.echoes.cancelled()
        for level, prefix in (("error", "ffmpeg/demuxer"), ("error", "lavf"),
                              ("warn", "mkv"), ("fatal", "demux"),
                              ("warn", "ffmpeg"), ("error", "stream"),
                              ("warn", "demux/mkv"), ("warn", "cache"),
                              ("error", "file")):
            with self.subTest(level=level, prefix=prefix):
                self.assertEqual(self.echoes.note(level, prefix),
                                 cancelled_start.NOTE)

    def test_but_not_the_players_own_lines_nor_quiet_ones(self):
        self.echoes.cancelled()
        for level, prefix in (("error", "cplayer"), ("error", "vo/gpu-next"),
                              ("error", "ao/wasapi"), ("warn", "osd/libass"),
                              ("info", "lavf"), ("v", "ffmpeg/demuxer"),
                              ("error", None), ("error", ""),
                              ("error", "lavfi"), ("error", "streamer")):
            with self.subTest(level=level, prefix=prefix):
                self.assertIsNone(self.echoes.note(level, prefix))

    def test_the_window_ends_after_echo_s(self):
        self.echoes.cancelled()
        self.clock.now += cancelled_start.ECHO_S - 0.1
        self.assertIsNotNone(self.echoes.note("error", "lavf"))
        self.clock.now += 0.1
        self.assertIsNone(self.echoes.note("error", "lavf"))

    def test_and_at_the_next_start(self):
        """The next item's own load failure keeps its level."""
        self.echoes.cancelled()
        self.echoes.starting()
        self.assertIsNone(self.echoes.note("error", "lavf"))


class StopCancelsAStartTest(BridgeCase):
    """The bridge opens the window on a ``stop`` that cancels a start (asked
    before the stop cancels it), and closes it on the next ``play``."""

    def setUp(self):
        super().setUp()
        self.echoes = cancelled_start.Echoes()
        patcher = mock.patch.object(cancelled_start, "ECHOES", self.echoes)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.connect_server()

    def test_a_stop_while_it_starts_opens_the_window(self):
        self.runtime.pm._start_in_progress = True
        with self.assertLogs("bridge", "INFO") as logs:
            self.assertTrue(self.send("stop")["ok"])
        self.assertEqual(self.echoes.note("error", "lavf"),
                         cancelled_start.NOTE)
        self.assertTrue(any("cancels a start" in line
                            for line in logs.output))

    def test_a_stop_of_a_queued_play_opens_it_too(self):
        self.send("play", {"itemIds": [A]})
        self.send("stop")
        self.assertIsNotNone(self.echoes.note("error", "lavf"))

    def test_a_stop_with_nothing_starting_does_not(self):
        """A stop of what plays (or of nothing): mpv's level, as before."""
        self.assertFalse(self.runtime.pm._start_in_progress)
        self.assertTrue(self.send("stop")["ok"])
        self.assertIsNone(self.echoes.note("error", "lavf"))

    def test_the_next_play_closes_it(self):
        self.runtime.pm._start_in_progress = True
        self.send("stop")
        self.runtime.pm._start_in_progress = False
        self.send("play", {"itemIds": [A]})
        self.assertIsNone(self.echoes.note("error", "lavf"))


if __name__ == "__main__":
    unittest.main()
