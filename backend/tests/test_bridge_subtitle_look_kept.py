"""1.12.3 small (QOL pass 1, item 5): the subtitles' position and style are
kept between restarts, as their size is.

Checked, not changed: the shim's own menu (mpv's controls, Video Playback
Profiles > Subtitles) sets ``subtitle_position`` and ``subtitle_color`` and
saves conf.json at once (`OSDMenu.sub_settings_handle`); every item start
applies them (`PlayerManager.update_subtitle_visuals`), and with Nixie's
controls the bar's lift is made from that same position
(`Bridge._subtitle_base`). The bridge's run-only overrides never name them,
so a save made while those overrides are on writes the viewer's choice.
Nixie's own controls set only the size (``set_subtitle_size``), and mpv's
``r``/``R`` nudges are mpv's for the item: neither is a kept choice.

No player is imported (importing ``player.py`` starts an mpv window): the
menu runs on a mocked player manager, the settings are a fresh object on a
scratch conf.json.
"""

# Run as a script, this is what puts the repo root on sys.path -- without
# it `jellyfin_mpv_shim` resolves to whatever is pip-installed. A no-op
# under `discover`; tests/test_module_paths.py is the guard.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import json
import os
import shutil
import sys
import tempfile
import types
import unittest
from unittest import mock

sys.argv = [sys.argv[0]]

from jellyfin_mpv_shim import bridge as bridge_mod  # noqa: E402
from jellyfin_mpv_shim import conf  # noqa: E402
from jellyfin_mpv_shim.menu import OSDMenu  # noqa: E402

#: The shim's table (``player.SUBTITLE_POS``), not imported: see above.
SUBTITLE_POS = {"top": 0, "bottom": 100, "middle": 80}

#: Yellow, one of the menu's colours (``#AARRGGBB`` as the shim keeps it).
YELLOW = "#FFFFEE00"


class SubtitleLookKeptTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.path = os.path.join(self.tmp, "conf.json")
        self.addCleanup(setattr, conf, "config_path", conf.config_path)

    def _start(self):
        """A start as the bridge makes it: conf.json read, then every
        run-only override the bridge applies (an embedded, attached run)."""
        fresh = conf.Settings()
        self.assertIsNot(fresh.load(self.path), False)
        with mock.patch.object(conf, "settings", fresh):
            for key, value in (bridge_mod.ShimRuntime.HEADLESS_OVERRIDES
                               + bridge_mod.ShimRuntime.EMBEDDED_OVERRIDES
                               + bridge_mod.ShimRuntime.attached_overrides(
                                   r"\\.\pipe\scratch")):
                bridge_mod.ShimRuntime._override(key, value)
        return fresh

    def _choose(self, settings, name, value):
        """The menu's own handler, as a pick in mpv's controls runs it."""
        pm = mock.Mock()
        pm.osc_bridge = None
        pm.get_osd_settings.return_value = ("#000000", 40, "outline")
        pm.get_video.return_value.is_transcode = False
        with mock.patch("jellyfin_mpv_shim.menu.settings", settings):
            menu = OSDMenu(pm, mock.Mock())
            menu.menu_action = lambda *a, **k: None
            menu.video_preferences_menu = lambda *a, **k: None
            menu.menu_list = [("label", menu.sub_settings_handle, name, value)]
            menu.menu_selection = 0
            menu.sub_settings_handle()
        pm.update_subtitle_visuals.assert_called()   # applied at once too

    def test_position_and_colour_chosen_come_back_on_the_next_start(self):
        first = self._start()
        self.assertEqual((first.subtitle_position, first.subtitle_color),
                         ("bottom", "#FFFFFFFF"))
        self._choose(first, "subtitle_position", "top")
        self._choose(first, "subtitle_color", YELLOW)

        with open(self.path, encoding="utf-8-sig") as fh:
            on_disk = json.load(fh)
        self.assertEqual((on_disk["subtitle_position"],
                          on_disk["subtitle_color"]), ("top", YELLOW))

        again = self._start()   # the next start of the app
        self.assertEqual((again.subtitle_position, again.subtitle_color),
                         ("top", YELLOW))

    def test_a_save_under_the_bridges_overrides_keeps_the_choice(self):
        """Nixie's size choice (``set_subtitle_size``) and the volume save
        while the overrides are on: the position and colour stay."""
        first = self._start()
        self._choose(first, "subtitle_position", "middle")
        self._choose(first, "subtitle_color", YELLOW)
        again = self._start()
        again.subtitle_size = 130   # ShimRuntime.set_subtitle_size's write
        again.save()

        third = self._start()
        self.assertEqual((third.subtitle_position, third.subtitle_color,
                          third.subtitle_size), ("middle", YELLOW, 130))
        self.assertNotIn("subtitle_position",
                         [k for k, _v in bridge_mod.ShimRuntime.HEADLESS_OVERRIDES
                          + bridge_mod.ShimRuntime.EMBEDDED_OVERRIDES])

    def test_the_table_here_is_the_players(self):
        """Read from player.py's source, never imported (see above)."""
        import ast

        path = os.path.join(os.path.dirname(conf.__file__), "player.py")
        with open(path, encoding="utf-8") as fh:
            tree = ast.parse(fh.read())
        found = [ast.literal_eval(node.value) for node in tree.body
                 if isinstance(node, ast.Assign)
                 and any(getattr(t, "id", None) == "SUBTITLE_POS"
                         for t in node.targets)]
        self.assertEqual(found, [SUBTITLE_POS])

    def test_nixies_controls_lift_from_the_kept_position(self):
        first = self._start()
        self._choose(first, "subtitle_position", "top")
        again = self._start()
        stub = types.SimpleNamespace(runtime=types.SimpleNamespace(
            player_module=types.SimpleNamespace(SUBTITLE_POS=SUBTITLE_POS)))
        with mock.patch.object(conf, "settings", again):
            self.assertEqual(bridge_mod.Bridge._subtitle_base(stub), 0.0)


if __name__ == "__main__":
    unittest.main()
