"""make_icons.py's own checks (no drawing): where a run writes.

    backend\\.venv\\Scripts\\python.exe -I -m unittest discover -s tools\\icons -p "test_*.py"

The review of wip/113-brand (2026-12-09): a preview run with --out pointed elsewhere still overwrote the committed installer
panels (and the small SVGs). main() is run here with the drawing stubbed out, so only the folders it picks are seen.
"""
import os
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I leaves the script's folder off the path
import make_icons  # noqa: E402


class Destinations(unittest.TestCase):
    def run_main(self, *argv):
        seen = {}
        with mock.patch.object(make_icons, "check_plate"), \
                mock.patch.object(make_icons, "write_desktop", side_effect=lambda out, small=make_icons.HERE: seen.update(out=out, small=small)), \
                mock.patch.object(make_icons, "write_installer", side_effect=lambda folder=make_icons.INSTALLER: seen.update(panels=folder)), \
                mock.patch.object(sys, "argv", ["make_icons.py", *argv]):
            make_icons.main()
        return seen

    def test_a_preview_run_writes_nothing_committed(self):
        with tempfile.TemporaryDirectory() as preview:
            seen = self.run_main("--out", preview)
        self.assertEqual(seen["out"], preview)
        self.assertEqual(seen["small"], preview, "the small SVGs go under --out, not over tools/icons/small-*.svg")
        self.assertEqual(seen["panels"], preview, "the panels go under --out, not over tools/release/installer")

    def test_the_default_run_writes_into_the_checkout(self):
        seen = self.run_main()
        self.assertEqual(os.path.normcase(seen["out"]), os.path.normcase(make_icons.ASSETS))
        self.assertEqual(os.path.normcase(seen["small"]), os.path.normcase(make_icons.HERE))
        self.assertEqual(os.path.normcase(seen["panels"]), os.path.normcase(make_icons.INSTALLER))

    def test_installer_names_the_panels_folder_outright(self):
        with tempfile.TemporaryDirectory() as preview, tempfile.TemporaryDirectory() as panels:
            seen = self.run_main("--out", preview, "--installer", panels)
        self.assertEqual(seen["panels"], panels)
        self.assertEqual(seen["small"], preview)


if __name__ == "__main__":
    unittest.main()
