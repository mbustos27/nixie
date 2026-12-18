"""Nixie 1.16 (memory limiter): ``set_memory_budget`` and the demuxer cache it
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

    def test_no_budget_leaves_mpv_alone(self):
        self.assertEqual(mb.cache_props(None, 80_000_000), {})

    def test_a_big_budget_never_raises_mpvs_default(self):
        self.assertEqual(mb.cache_props(4096, 20_000_000), {})

    def test_a_small_budget_lowers_both_caches(self):
        props = mb.cache_props(512, 8_000_000)  # 8 Mbps: 12 s is 12 MB
        self.assertEqual(props["demuxer-max-bytes"], 512 * MiB // 4)
        self.assertEqual(props["demuxer-max-back-bytes"], int(512 * MiB / 10))
        # 1024 MB: the forward quarter is over mpv's default, so only the back cache drops
        props = mb.cache_props(1024, 8_000_000)
        self.assertEqual(props["demuxer-max-bytes"], mb.MPV_DEFAULT)
        self.assertEqual(props["demuxer-max-back-bytes"], int(1024 * MiB / 10))

    def test_the_floor_is_the_files_own_readahead(self):
        # a 120 Mbps remux is 15 MB/s: 12 s of it is 180 MB, over mpv's own default,
        # so the cap is the default and the budget does not starve the file
        self.assertEqual(mb.cache_props(300, 120_000_000)["demuxer-max-bytes"], mb.MPV_DEFAULT)
        # 40 Mbps is 5 MB/s: 60 MB is more than 128 MB / 4 = 32 MB
        self.assertEqual(mb.cache_props(128, 40_000_000)["demuxer-max-bytes"], 60_000_000)

    def test_never_under_the_absolute_floor(self):
        props = mb.cache_props(64, None)  # under the protocol's range: the floor still holds
        self.assertEqual(props["demuxer-max-bytes"], mb.FLOOR)
        self.assertEqual(props["demuxer-max-back-bytes"], mb.BACK_FLOOR)

    def test_unknown_or_bad_bitrates_use_the_budget(self):
        for bitrate in (None, 0, -5, True, "8"):
            self.assertEqual(mb.cache_props(384, bitrate)["demuxer-max-bytes"], 96 * MiB)


class ValidateTest(unittest.TestCase):

    def test_values(self):
        self.assertIsNone(mb.validate({"mb": None}))
        self.assertEqual(mb.validate({"mb": 1024}), 1024)

    def test_refusals(self):
        for args in ({}, {"mb": "1024"}, {"mb": True}, {"mb": 10}, {"mb": 10 ** 9}, {"mb": 1.5}):
            with self.assertRaises(ValueError, msg=str(args)):
                mb.validate(args)


class CommandTest(BridgeCase):

    def setUp(self):
        super().setUp()
        self.addCleanup(mb.BUDGET.set, None)

    def test_needs_no_connect(self):
        # a setting of this PC, sent before the first play whatever the server
        self.assertIsNone(self.code("set_memory_budget", {"mb": 1024}))

    def test_sets_and_clears(self):
        self.connect_server()
        self.assertIsNone(self.code("set_memory_budget", {"mb": 1024}))
        self.assertEqual(mb.BUDGET.mb, 1024)
        self.assertIsNone(self.code("set_memory_budget", {"mb": None}))
        self.assertIsNone(mb.BUDGET.mb)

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
        self.addCleanup(mb.BUDGET.set, None)
        self.pm = types.SimpleNamespace(_player=_Mpv())
        self.video = types.SimpleNamespace(media_source={"Bitrate": 8_000_000})

    def test_writes_then_puts_back_what_mpv_had(self):
        mb.BUDGET.set(384)
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 96 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, int(384 * MiB / 10))
        mb.BUDGET.set(None)
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 150 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 150 * MiB)

    def test_nothing_written_without_a_budget(self):
        self.pm._player.demuxer_max_bytes = 77 * MiB  # the user's own mpv.conf
        self.apply(self.pm, self.video)
        self.assertEqual(self.pm._player.demuxer_max_bytes, 77 * MiB)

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
