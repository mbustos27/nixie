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
        props = mb.cache_props(64, 1_000_000)  # a tiny budget and a 1 Mbps file: the floor still holds
        self.assertEqual(props["demuxer-max-bytes"], mb.FLOOR)
        self.assertEqual(props["demuxer-max-back-bytes"], mb.BACK_FLOOR)

    def test_an_unknown_bitrate_is_never_starved_even_by_the_dev_override(self):
        # NIXIE_MEMORY_BUDGET_MB=128 gives a quarter of 32 MiB; live TV and strm have no Bitrate
        for bitrate in (None, 0, True):
            self.assertEqual(mb.cache_props(128, bitrate)["demuxer-max-bytes"], mb.UNKNOWN_BITRATE_FLOOR)
        self.assertEqual(mb.cache_props(128, 8_000_000)["demuxer-max-bytes"], 32 * MiB)  # a known one may

    def test_the_ceiling_is_the_hard_cap_so_twelve_seconds_holds_only_below_it(self):
        mbps55 = 55_000_000 // 8
        small = mb.cache_props(None, 55_000_000, 75)["demuxer-max-bytes"]
        self.assertEqual(small, 75 * MiB)                    # 11.4 s, not 12 s: the ceiling wins
        self.assertLess(small, mbps55 * 12)
        standard = mb.cache_props(None, 55_000_000)["demuxer-max-bytes"]
        self.assertEqual(standard, 150 * MiB)
        self.assertGreaterEqual(standard, mbps55 * 12)       # 12 s fit under Standard
        self.assertEqual(mb.cache_props(None, 120_000_000)["demuxer-max-bytes"], 150 * MiB)  # 10 s of a UHD remux

    def test_the_back_cache_holds_a_ten_second_skip_back_under_half_the_ceiling(self):
        mbps55 = 55_000_000 // 8
        props = mb.cache_props(None, 55_000_000)
        self.assertEqual(props["demuxer-max-back-bytes"], mbps55 * 10)   # 68.75 MB, not 15
        self.assertEqual(mb.cache_props(None, 8_000_000)["demuxer-max-back-bytes"], 15 * MiB)  # a low bitrate: the floor
        self.assertEqual(mb.cache_props(None, 400_000_000)["demuxer-max-back-bytes"], 75 * MiB)  # bounded: half the ceiling
        self.assertEqual(mb.cache_props(None, 55_000_000, 75)["demuxer-max-back-bytes"], 37 * MiB + 512 * 1024)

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
        self.demuxer_readahead_secs = 1


class _Refusing(_Mpv):
    """An mpv whose property write does not take (a wrong name or a rejected value)."""

    demuxer_max_back_bytes = 150 * MiB

    def __setattr__(self, name, value):
        if name != "demuxer_max_back_bytes":
            object.__setattr__(self, name, value)


def _player_stand_in(mpv):
    """The real render-preset and memory-cap methods on a stand-in with an mpv attached."""
    from jellyfin_mpv_shim import player
    pm = types.SimpleNamespace(
        _player=mpv, _render_written=set(), menu=None,
        _render_pristine={"demuxer-max-bytes": 150 * MiB, "demuxer-max-back-bytes": 150 * MiB,
                          "demuxer-readahead-secs": 1})
    for name in ("_apply_render_preset", "_apply_render_presets", "_pack_applied", "_apply_memory_cap"):
        setattr(pm, name, types.MethodType(getattr(player.PlayerManager, name), pm))
    return pm


class ApplyTest(unittest.TestCase):
    """`PlayerManager._apply_memory_cap` on a stand-in player."""

    def setUp(self):
        from jellyfin_mpv_shim import player
        self.addCleanup(mb.BUDGET.__init__)
        self.addCleanup(setattr, player.settings, "network_buffer", player.settings.network_buffer)
        player.settings.network_buffer = "default"
        self.pm = _player_stand_in(_Mpv())
        self.video = types.SimpleNamespace(media_source={"Bitrate": 8_000_000})

    def _play(self):
        # what _play_media does, in its order: the render presets, then the cap
        self.pm._apply_render_presets()
        self.pm._apply_memory_cap(self.video)

    def test_writes_the_cap(self):
        mb.BUDGET.set(384)
        self._play()
        self.assertEqual(self.pm._player.demuxer_max_bytes, 96 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 15 * MiB)  # 9.6 MB: the floor (1 MB/s x 10 s is 9.5 MB)

    def test_no_budget_still_caps_once_the_ui_configured(self):
        mb.BUDGET.set(None)
        self._play()
        self.assertEqual(self.pm._player.demuxer_max_bytes, 150 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 15 * MiB)

    def test_nothing_written_before_the_ui_configured(self):
        self.pm._player.demuxer_max_bytes = 77 * MiB  # the user's own mpv.conf
        self._play()
        self.assertEqual(self.pm._player.demuxer_max_bytes, 77 * MiB)
        self.assertEqual(self.pm._player.demuxer_max_back_bytes, 150 * MiB)

    def test_a_large_or_huge_preset_chosen_after_a_cap_is_not_reset(self):
        # the review's M1: item 1 gets the cap, the user then picks Large, item 2 must get Large's 400/100, not 150/150
        from jellyfin_mpv_shim import player
        mb.BUDGET.set(384)
        self._play()
        self.assertEqual(self.pm._player.demuxer_max_bytes, 96 * MiB)
        for preset, ahead, back in (("large", 400, 100), ("huge", 1024, 200)):
            player.settings.network_buffer = preset
            self._play()
            self.assertEqual((self.pm._player.demuxer_max_bytes, self.pm._player.demuxer_max_back_bytes),
                             (ahead * MiB, back * MiB), preset)
        # and back to default: mpv's own sizes are back from the render preset, then the cap writes again
        player.settings.network_buffer = "default"
        self._play()
        self.assertEqual(self.pm._player.demuxer_max_bytes, 96 * MiB)

    def test_a_property_mpv_does_not_take_is_a_warning(self):
        mb.BUDGET.set(384)
        self.pm = _player_stand_in(_Refusing())
        with self.assertLogs("player", level="WARNING") as logs:
            self.pm._apply_memory_cap(self.video)
        self.assertIn("demuxer-max-back-bytes", "\n".join(logs.output))


class RealMpvTest(unittest.TestCase):
    """The property names reach a real python-mpv build (skipped where libmpv cannot start)."""

    def test_the_cap_reads_back_from_a_real_mpv(self):
        import glob
        import os
        root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
        dlls = glob.glob(os.path.join(root, "ui", "**", "libmpv-2.dll"), recursive=True)
        for path in ([os.environ["FLUENTFIN_TEST_LIBMPV_DIR"]] if os.environ.get("FLUENTFIN_TEST_LIBMPV_DIR")
                     else [os.path.dirname(dll) for dll in dlls[:1]]):
            os.environ["PATH"] = path + os.pathsep + os.environ["PATH"]  # libmpv from a UI build, if there is one
        try:
            import mpv
            player = mpv.MPV(vo="null", ao="null", idle=True)
        except Exception as exc:  # no libmpv here
            self.skipTest("no real mpv: %s" % exc)
        self.addCleanup(player.terminate)
        mb.BUDGET.set(512)
        self.addCleanup(mb.BUDGET.__init__)
        pm = _player_stand_in(player)
        pm._apply_memory_cap(types.SimpleNamespace(media_source={"Bitrate": 55_000_000}))
        props = mb.cache_props(512, 55_000_000)
        self.assertEqual(player.demuxer_max_bytes, props["demuxer-max-bytes"])
        self.assertEqual(player.demuxer_max_back_bytes, props["demuxer-max-back-bytes"])


if __name__ == "__main__":
    unittest.main()
