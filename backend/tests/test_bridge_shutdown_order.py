"""1.12.3 logs: Windows ends the backend after the UI when the session ends.

docs/BRIDGE.md section 3, "Windows ending the session": the UI asks
Windows to end it first (0x3FF) and the backend asks to be ended last
(0x100), so the backend and its mpv are still there while the UI's close
sends the stop and its place. On 6 Dec Windows ended the backend first
(exit code 0x40010004) and the stop never reached the server.

Nothing here imports ``player`` (no mpv is built).
"""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import inspect
import sys
import unittest
from unittest import mock

sys.argv = [sys.argv[0]]      # importing the shim reaches args.get_args()

from jellyfin_mpv_shim import bridge as bridge_mod  # noqa: E402


class AskWindowsToEndLastTest(unittest.TestCase):
    def test_on_windows_the_lowest_level_an_app_may_ask_for(self):
        kernel32 = mock.Mock()
        kernel32.SetProcessShutdownParameters.return_value = 1

        self.assertTrue(bridge_mod.ask_windows_to_end_last("win32", kernel32))

        kernel32.SetProcessShutdownParameters.assert_called_once_with(0x100, 0)
        self.assertEqual(0x100, bridge_mod.SHUTDOWN_LEVEL)

    def test_elsewhere_nothing_is_asked(self):
        kernel32 = mock.Mock()

        self.assertFalse(bridge_mod.ask_windows_to_end_last("linux", kernel32))

        kernel32.SetProcessShutdownParameters.assert_not_called()

    def test_a_windows_that_refuses_changes_nothing_else(self):
        refusing = mock.Mock()
        refusing.SetProcessShutdownParameters.return_value = 0
        failing = mock.Mock()
        failing.SetProcessShutdownParameters.side_effect = OSError("no")

        self.assertFalse(bridge_mod.ask_windows_to_end_last("win32", refusing))
        self.assertFalse(bridge_mod.ask_windows_to_end_last("win32", failing))

    @unittest.skipUnless(sys.platform == "win32", "Windows only")
    def test_windows_keeps_the_level_asked_for(self):
        # the real call, read back: this process's level, put back after
        import ctypes
        from ctypes import wintypes

        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        level, flags = wintypes.DWORD(), wintypes.DWORD()
        self.assertTrue(kernel32.GetProcessShutdownParameters(
            ctypes.byref(level), ctypes.byref(flags)))
        self.addCleanup(kernel32.SetProcessShutdownParameters,
                        level.value, flags.value)

        self.assertTrue(bridge_mod.ask_windows_to_end_last())

        after = wintypes.DWORD()
        self.assertTrue(kernel32.GetProcessShutdownParameters(
            ctypes.byref(after), ctypes.byref(flags)))
        self.assertEqual(0x100, after.value)

    def test_the_bridge_asks_at_its_start_before_reading_its_input(self):
        source = inspect.getsource(bridge_mod.main)

        asked = source.index("ask_windows_to_end_last()")
        self.assertLess(asked, source.index("bridge.start(stdin)"))


if __name__ == "__main__":
    unittest.main()
