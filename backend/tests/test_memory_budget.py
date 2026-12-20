"""Nixie 1.17 (memory limiter): ``set_memory_budget`` and the demuxer cache it
scales (`jellyfin_mpv_shim.memory_budget`, docs/BRIDGE.md section 4)."""

if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import types
import unittest

from tests.test_bridge import BridgeCase
from jellyfin_mpv_shim import memory_budget as mb

MiB = 1024 * 1024


class CachePropsTest(unittest.TestCase):

    def test_no_budget_is_the_ceiling_ahead_and_a_tenth_behind(self):
        props = mb.cache_props(None, 8_000_000)
        self.assertEqual(props["demuxer-max-bytes"], 150 * MiB)
        self.assertEqual(props["demuxer-max-back-bytes"], 15 * MiB)

    def test_a_big_budget_never_raises_the_ceiling(self):
        self.assertEqual(mb.cache_props(4096, 20_000_000)["demuxer-max-bytes"], 150 * MiB)

    def test_back_is_a_tenth_of_forward_with_a_15_mb_floor(self):
        props = mb.cache_props(None, None, 300)
        self.assertEqual(props["demuxer-max-bytes"], 300 * MiB)
        self.assertEqual(props["demuxer-max-back-bytes"], 30 * MiB)
        props = mb.cache_props(None, None, 75)
        self.assertEqual(props["demuxer-max-back-bytes"], 15 * MiB)  # 7.5 MB, floored
        props = mb.cache_props(None, None, 300 + 100)  # a tenth above the floor: 40 MB
        self.assertEqual(props["demuxer-max-back-bytes"], 40 * MiB)

    def test_a_small_budget_lowers_forward_to_a_quarter(self):
        self.assertEqual(mb.cache_props(384, 8_000_000)["demuxer-max-bytes"], 96 * MiB)

    def test_the_floor_is_twelve_seconds_of_the_files_bitrate(self):
        # 55 Mbps is 6.875 MB/s: 12 s is 82.5 MB, over the 64 MB a 256 MB budget gives
        props = mb.cache_props(256, 55_000_000)
        self.assertEqual(props["demuxer-max-bytes"], 55_000_000 // 8 * 12)
        # a 120 Mbps remux needs 180 MB, over the ceiling: the ceiling is the hard cap
        self.assertEqual(mb.cache_props(300, 120_000_000)["demuxer-max-bytes"], 150 * MiB)

    def test_never_under_the_absolute_floor(self):
        props = mb.cache_props(64, None)  # under the protocol's range: the floor still holds
        self.assertEqual(props["demuxer-max-bytes"], mb.FLOOR)
        self.assertEqual(props["demuxer-max-back-bytes"], mb.BACK_FLOOR)

    def test_unknown_or_bad_bitrates_use_the_budget(self):
        for bitrate in (None, 0, -5, True, "8"):
            self.assertEqual(mb.cache_props(384, bitrate)["demuxer-max-bytes"], 96 * MiB)


class ValidateTest(unittest.TestCase):

    def test_values(self):
        self.assertEqual(mb.validate({"mb": None}), (None, 150))
        self.assertEqual(mb.validate({"mb": 1024}), (1024, 150))
        self.assertEqual(mb.validate({"mb": 1024, "cacheMb": 75}), (1024, 75))
        self.assertEqual(mb.validate({"mb": None, "cacheMb": None}), (None, 150))

    def test_refusals(self):
        for args in ({}, {"mb": "1024"}, {"mb": True}, {"mb": 10}, {"mb": 10 ** 9}, {"mb": 1.5},
                     {"mb": None, "cacheMb": 5}, {"mb": None, "cacheMb": 5000},
                     {"mb": None, "cacheMb": True}, {"mb": None, "cacheMb": "150"}):
            with self.assertRaises(ValueError, msg=str(args)):
                mb.validate(args)


class CommandTest(BridgeCase):

    def setUp(self):
        super().setUp()
        self.addCleanup(mb.BUDGET.__init__)

    def test_needs_no_connect(self):
        # a setting of this PC, sent before the first play whatever the server
        self.assertIsNone(self.code("set_memory_budget", {"mb": 1024}))

    def test_sets_and_clears(self):
        self.connect_server()
        self.assertIsNone(self.code("set_memory_budget", {"mb": 1024}))
        self.assertEqual(mb.BUDGET.mb, 1024)
        self.assertIsNone(self.code("set_memory_budget", {"mb": None, "cacheMb": 75}))
        self.assertIsNone(mb.BUDGET.mb)
        self.assertEqual(mb.BUDGET.cache_mb, 75)

    def test_bad_args_keep_the_old_budget(self):
        self.connect_server()
        self.code("set_memory_budget", {"mb": 1024})
        self.assertEqual(self.code("set_memory_budget", {"mb": 5}), "bad_args")
        self.assertEqual(mb.BUDGET.mb, 1024)


class _Mpv:
    def __init__(self):
        self.demuxer_max_bytes = 150 * MiB
        self.demuxer_max_back_bytes = 150 * MiB


class ApplyTest(unittest.TestCase):
    """`PlayerManager._apply_memory_cap` on a stand-in player."""

    def setUp(self):
        from jellyfin_mpv_shim import player
        self.apply = player.PlayerManager._apply_memory_cap
        self.addCleanup(mb.BUDGET.__init__)
        self.pm = types.SimpleNamespace(_player=_Mpv())
        self.video = types.SimpleNamespace(media_source={"Bitrate": 8_000_000})

    def test_writes_then_puts_back_what_mpv_had(self):
        mb.BUDGET.set(384)
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 96 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 15 * MiB)  # a tenth is 9.6 MB: the floor
        from jellyfin_mpv_shim import player
        old = player.settings.network_buffer
        player.settings.network_buffer = "large"
        self.addCleanup(setattr, player.settings, "network_buffer", old)
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 150 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 150 * MiB)

    def test_no_budget_still_caps_once_the_ui_configured(self):
        mb.BUDGET.set(None)
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 150 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 15 * MiB)

    def test_nothing_written_before_the_ui_configured(self):
        self.pm._player.demuxer_max_bytes = 77 * MiB  # the user's own mpv.conf
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 77 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 150 * MiB)

    def test_the_users_own_buffer_preset_wins(self):
        from jellyfin_mpv_shim import player
        mb.BUDGET.set(384)
        old = player.settings.network_buffer
        player.settings.network_buffer = "large"
        self.addCleanup(setattr, player.settings, "network_buffer", old)
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 150 * MiB)


if __name__ == "__main__":
    unittest.main()
