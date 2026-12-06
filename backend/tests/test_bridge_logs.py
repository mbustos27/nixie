"""fluentfin-mpv (devlogs, 2026-12-06): the backend's detailed log.

``--log-level debug|verbose`` from a UI whose own log is detailed: the log
file at DEBUG, mpv asked for ``v`` (or ``debug``), stderr at the level it
would have had, and the loggers that print headers, bodies or query strings
kept quiet. And in every run, the earlier runs' log files kept (``.1`` to
``.5``) instead of wiped, each capped. docs/BRIDGE.md section 1.

Nothing here imports ``player`` (no mpv is built).
"""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import io
import logging
import os
import sys
import threading
import unittest
from unittest import mock

from tests import _tmpdirs

sys.argv = [sys.argv[0]]      # importing the shim reaches args.get_args()

from jellyfin_mpv_shim import bridge as bridge_mod  # noqa: E402
from jellyfin_mpv_shim import bridge_protocol as proto  # noqa: E402
from jellyfin_mpv_shim.conf import settings  # noqa: E402


class _LoggingCase(unittest.TestCase):
    """Puts the root logger, the quiet loggers and the hooks back after."""

    def setUp(self):
        root = logging.getLogger()
        saved = (list(root.handlers), root.level, threading.excepthook,
                 sys.excepthook, bridge_mod._stderr_handler,
                 {name: logging.getLogger(name).level
                  for name in bridge_mod.QUIET_LOGGERS})

        def restore():
            for handler in list(root.handlers):
                root.removeHandler(handler)
                handler.close()
            for handler in saved[0]:
                root.addHandler(handler)
            root.setLevel(saved[1])
            threading.excepthook, sys.excepthook = saved[2], saved[3]
            bridge_mod._stderr_handler = saved[4]
            for name, level in saved[5].items():
                logging.getLogger(name).setLevel(level)

        self.addCleanup(restore)
        self.folder = _tmpdirs.tmpdir("jms-bridge-logs-")
        self.log_path = os.path.join(self.folder, "mpv-backend.log")
        self.stderr = io.StringIO()

    def configure(self):
        with mock.patch.object(sys, "stderr", self.stderr):
            bridge_mod.configure_logging(self.log_path)

    def file_text(self, path=None):
        for handler in logging.getLogger().handlers:
            handler.flush()
        with open(path or self.log_path, encoding="utf-8") as fh:
            return fh.read()

    def close_handlers(self):
        root = logging.getLogger()
        for handler in list(root.handlers):
            root.removeHandler(handler)
            handler.close()


class LogLevelArgumentTest(unittest.TestCase):
    """``--log-level``: three values, none by default, and never read from
    the environment (the UI decides; a ``NIXIE_LOG_LEVEL`` on the PC must
    not reach a backend started without the flag)."""

    def test_the_three_values_are_taken(self):
        for value in ("info", "debug", "verbose"):
            with self.subTest(value=value):
                options = bridge_mod.parse_args(
                    ["--config-dir", "x", "--log-level", value])
                self.assertEqual(options.log_level, value)

    def test_none_by_default_whatever_the_environment_says(self):
        with mock.patch.dict(os.environ, {"NIXIE_LOG_LEVEL": "verbose"}):
            self.assertIsNone(
                bridge_mod.parse_args(["--config-dir", "x"]).log_level)

    def test_another_value_is_refused(self):
        with mock.patch.object(sys, "stderr", io.StringIO()), \
                self.assertRaises(SystemExit):
            bridge_mod.parse_args(["--config-dir", "x", "--log-level", "loud"])


class RuntimeLevelTest(unittest.TestCase):
    """`ShimRuntime.log_level` and what mpv is asked for, by the flag and
    the user's own ``mpv_log_level``."""

    def setUp(self):
        saved = settings.mpv_log_level
        self.addCleanup(setattr, settings, "mpv_log_level", saved)

    def runtime(self, detail, user_level):
        settings.mpv_log_level = user_level  # (drops an earlier override)
        runtime = bridge_mod.ShimRuntime("unused")
        runtime.log_detail = detail
        runtime._apply_log_detail()
        return runtime

    def test_without_the_flag_the_users_level_as_before(self):
        for detail in (None, "info"):
            with self.subTest(detail=detail):
                runtime = self.runtime(detail, "info")
                self.assertEqual(runtime.log_level(), logging.INFO)
                self.assertEqual(settings.mpv_log_level, "info")

    def test_debug_is_debug_and_mpv_at_v(self):
        runtime = self.runtime("debug", "info")
        self.assertEqual(runtime.log_level(), logging.DEBUG)
        self.assertEqual(settings.mpv_log_level, "v")
        self.assertEqual(runtime.user_log_level, logging.INFO)
        self.assertEqual(settings.dict()["mpv_log_level"], "info",
                         "the override never reaches conf.json")

    def test_verbose_asks_mpv_for_v_never_debug(self):
        """mpv's ``debug`` passes FFmpeg's request dumps (every header of
        every request) through: a detailed run stops at ``v`` (the review's
        Major, devlogs)."""
        self.runtime("verbose", "warn")
        self.assertEqual(settings.mpv_log_level, "v")

    def test_a_user_who_asked_for_more_keeps_it(self):
        runtime = self.runtime("debug", "debug")
        self.assertEqual(settings.mpv_log_level, "debug")
        self.assertEqual(runtime.log_level(), logging.DEBUG)


def _runtime(detail, user_level=logging.INFO):
    """A stand-in `ShimRuntime` for `apply_log_level`."""
    runtime = mock.Mock(spec=["log_level", "log_detail", "user_log_level"])
    runtime.log_detail = detail
    runtime.user_log_level = user_level
    runtime.log_level.return_value = (
        logging.DEBUG if detail in ("debug", "verbose") else user_level)
    return runtime


class ApplyLogLevelTest(_LoggingCase):
    """`apply_log_level`: the file at DEBUG, stderr at the user's level,
    the header-printing loggers quiet."""

    def runtime(self, detail, user_level=logging.INFO):
        return _runtime(detail, user_level)

    def test_a_detailed_run_writes_debug_to_the_file_not_to_stderr(self):
        self.configure()
        bridge_mod.apply_log_level(self.runtime("debug"))
        logging.getLogger("bridge.test").debug("a debug line")
        logging.getLogger("bridge.test").info("an info line")
        text = self.file_text()
        self.assertIn("a debug line", text)
        self.assertIn("an info line", text)
        self.assertNotIn("a debug line", self.stderr.getvalue())
        self.assertIn("an info line", self.stderr.getvalue())

    def test_a_detailed_run_says_so_at_debug_played_or_not(self):
        """The file's first DEBUG line, before anything plays (the gate's
        devlogs check opens Settings only: a backend that made no player
        wrote no DEBUG line at all)."""
        for detail in ("debug", "verbose"):
            with self.subTest(detail=detail):
                self.configure()
                bridge_mod.apply_log_level(self.runtime(detail))
                text = self.file_text()
                self.assertRegex(
                    text, r"\[\s*DEBUG\] bridge: Detailed log \(--log-level "
                          r"%s\): this file at DEBUG, stderr at INFO, mpv at "
                    % detail)
                self.assertNotIn("Detailed log", self.stderr.getvalue())
                self.close_handlers()

    def test_an_installed_run_is_as_before(self):
        self.configure()
        bridge_mod.apply_log_level(self.runtime(None))
        logging.getLogger("bridge.test").debug("a debug line")
        logging.getLogger("bridge.test").info("an info line")
        self.assertNotIn("a debug line", self.file_text())
        self.assertNotIn("Detailed log", self.file_text())
        self.assertIn("an info line", self.stderr.getvalue())
        self.assertEqual(bridge_mod._stderr_handler.level, logging.NOTSET)

    def test_headers_bodies_and_queries_stay_out_of_a_detailed_log(self):
        """The apiclient's debug lines carry the request's headers and
        body; requests' and urllib3's the query string."""
        self.configure()
        bridge_mod.apply_log_level(self.runtime("verbose"))
        secret = "0123456789abcdef0123456789abcdef"
        logging.getLogger("Jellyfin.jellyfin_apiclient_python.http").debug(
            "--->[ http ] {'headers': {'X-Emby-Authorization': '%s'}}",
            secret)
        logging.getLogger("JELLYFIN.jellyfin_apiclient_python.client").debug(
            "a body %s", secret)
        logging.getLogger("urllib3.connectionpool").debug(
            "GET /Items?api_key=%s", secret)
        logging.getLogger("requests").info("requests %s", secret)
        self.assertNotIn(secret, self.file_text())
        self.assertNotIn(secret, self.stderr.getvalue())

    def test_a_token_in_a_debug_line_is_redacted(self):
        self.configure()
        bridge_mod.apply_log_level(self.runtime("debug"))
        secret = "fedcba9876543210fedcba9876543210"
        proto.add_secret(secret)
        self.addCleanup(proto._secrets.clear)
        logging.getLogger("bridge.test").debug(
            "stream http://server/Videos/1/stream?api_key=%s&static=true",
            secret)
        text = self.file_text()
        self.assertIn("static=true", text)
        self.assertNotIn(secret, text)


class MpvLineRedactionTest(_LoggingCase):
    """mpv's own lines at ``v`` (the ``mpv`` logger, `mpv_log_handler`'s
    ``prefix: text``) echo the stream headers it was given and the signed
    links it opens: no header value and no signature reaches the file,
    whatever they are called (the review's Major, devlogs)."""

    SECRET = "SECRETVALUE1234567890abcdef"

    def setUp(self):
        super().setUp()
        self.configure()
        bridge_mod.apply_log_level(_runtime("debug"))

    def logged(self, line, logger="mpv"):
        """What this one line wrote to the file (each subtest its own)."""
        before = len(self.file_text())
        logging.getLogger(logger).debug(line)
        written = self.file_text()[before:]
        self.assertTrue(written.strip(), "nothing written for %r" % line)
        return written

    def test_no_header_value_and_no_signature(self):
        s = self.SECRET
        lines = [
            'cplayer: Set property: http-header-fields=["X-Stream-Key: %s"]'
            ' -> 1' % s,
            'cplayer: Set property: http-header-fields=["X-Silo-Stream-Token:'
            ' %s","X-Other: %s"] -> 1' % (s, s),
            "cplayer: Setting option 'http-header-fields' = 'X-Stream-Key: "
            "%s' (flags = 4)" % s,
            "cplayer: Setting option 'http-header-fields' = 'Authorization: "
            'MediaBrowser Client="Nixie", Token="%s"\' (flags = 4)' % s,
            "ffmpeg: Opening 'https://cdn.example/seg/1.ts?exp=1765000000&"
            "sig=%s' for reading" % s,
            "ffmpeg: Opening 'https://cdn.example/seg/1.ts?signature=%s' for "
            "reading" % s,
            "cplayer: Playing: https://silo.example/api/v2/stream/s-1/"
            "master.m3u8?exp=1765000000&sig=%s" % s,
            "cplayer: Run command: loadfile, flags=64, args=[url=\"https://"
            "silo.example/api/v2/stream/s-1?exp=1765000000&sig=%s\"]" % s,
            "stream: stream-open: https://cdn.example/v.mp4?X-Amz-Signature="
            "%s&X-Amz-Expires=300" % s,
            "ffmpeg: X-Stream-Key: %s" % s,
            "ffmpeg/demuxer: Authorization: Bearer-ish %s" % s,
        ]
        for line in lines:
            with self.subTest(line=line):
                text = self.logged(line)
                self.assertNotIn(s, text)
        self.assertIn(proto._REDACTED, self.file_text())

    def test_header_names_and_url_paths_stay(self):
        text = self.logged(
            'cplayer: Set property: http-header-fields=["X-Stream-Key: %s",'
            '"X-Other: b"] -> 1' % self.SECRET)
        self.assertIn("http-header-fields=[X-Stream-Key: REDACTED, "
                      "X-Other: REDACTED]", text)
        text = self.logged("ffmpeg: Opening 'https://cdn.example/seg/1.ts?"
                           "exp=1&sig=%s' for reading" % self.SECRET)
        self.assertIn("Opening 'https://cdn.example/seg/1.ts?REDACTED' for "
                      "reading", text)

    def test_any_logger_loses_a_header_fields_value_and_a_signature(self):
        s = self.SECRET
        for line in ('set http-header-fields=["X-Stream-Key: %s"]' % s,
                     "GET /seg/1.ts?exp=1&sig=%s" % s,
                     "GET /seg/1.ts?signature=%s" % s,
                     "refresh_token=%s" % s):
            with self.subTest(line=line):
                self.assertNotIn(s, self.logged(line, "bridge.test"))

    def test_what_is_no_credential_stays(self):
        for line in ("cplayer: Set property: volume=80 -> 1",
                     "cplayer: could not clear http-header-fields"):
            with self.subTest(line=line):
                self.assertIn(line, self.logged(line))


class KeptLogsTest(_LoggingCase):
    """The earlier runs' logs: ``.1`` to ``.5``, in every run."""

    def write(self, path, text):
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(text)

    def test_a_restart_keeps_the_run_before(self):
        self.configure()
        logging.getLogger("bridge.test").warning("the first run")
        self.close_handlers()
        self.configure()
        logging.getLogger("bridge.test").warning("the second run")
        self.assertIn("the first run", self.file_text(self.log_path + ".1"))
        self.assertNotIn("the first run", self.file_text())
        self.assertIn("the second run", self.file_text())

    def test_five_are_kept_and_the_oldest_dropped(self):
        for n in range(1, 6):
            self.write("%s.%d" % (self.log_path, n), "run -%d" % n)
        self.write(self.log_path, "run 0")
        self.assertTrue(bridge_mod.keep_earlier_logs(self.log_path))
        self.assertFalse(os.path.exists(self.log_path))
        for n in range(1, 6):
            with open("%s.%d" % (self.log_path, n), encoding="utf-8") as fh:
                self.assertEqual(fh.read(), "run %d" % -(n - 1) if n > 1
                                 else "run 0")
        self.assertFalse(os.path.exists(self.log_path + ".6"))

    def test_a_first_run_has_nothing_to_keep(self):
        self.assertTrue(bridge_mod.keep_earlier_logs(self.log_path))
        self.assertEqual(os.listdir(self.folder), [])

    @unittest.skipUnless(os.name == "nt", "Windows keeps an open file")
    def test_a_file_another_backend_writes_is_appended_to(self):
        """Two windows of one copy share the folder: the second backend
        can't move the first one's open log, and must not wipe it."""
        holder = open(self.log_path, "a", encoding="utf-8")
        self.addCleanup(holder.close)
        holder.write("the other window's line\n")
        holder.flush()
        self.configure()
        logging.getLogger("bridge.test").warning("this run")
        text = self.file_text()
        self.assertIn("the other window's line", text)
        self.assertIn("this run", text)

    @unittest.skipUnless(os.name == "nt", "Windows keeps an open file")
    def test_a_held_file_loses_no_kept_log_over_several_starts(self):
        """The review's Major (devlogs): with the current log held, the
        older ones were shifted (and the oldest deleted) before the move
        that failed, so each start lost one. Now nothing moves unless the
        current log could, over any number of starts."""
        for n in range(1, 6):
            self.write("%s.%d" % (self.log_path, n), "run -%d" % n)
        holder = open(self.log_path, "a", encoding="utf-8")
        self.addCleanup(holder.close)
        holder.write("run 0")
        holder.flush()
        for start in range(5):
            with self.subTest(start=start):
                self.assertFalse(bridge_mod.keep_earlier_logs(self.log_path))
                for n in range(1, 6):
                    with open("%s.%d" % (self.log_path, n),
                              encoding="utf-8") as fh:
                        self.assertEqual(fh.read(), "run -%d" % n)
                self.assertEqual(
                    sorted(os.listdir(self.folder)),
                    sorted(["mpv-backend.log"] + ["mpv-backend.log.%d" % n
                                                  for n in range(1, 6)]))
        holder.close()
        self.assertTrue(bridge_mod.keep_earlier_logs(self.log_path))
        with open(self.log_path + ".1", encoding="utf-8") as fh:
            self.assertEqual(fh.read(), "run 0")
        with open(self.log_path + ".5", encoding="utf-8") as fh:
            self.assertEqual(fh.read(), "run -4")
        self.assertFalse(os.path.exists(self.log_path))
        self.assertFalse(os.path.exists(self.log_path + ".moving"))


class CappedFileTest(_LoggingCase):
    """One run's file stops taking lines below WARNING at its cap."""

    def test_past_the_cap_only_warnings_and_errors(self):
        handler = bridge_mod.CappedFileHandler(self.log_path, mode="w",
                                               cap=400)
        handler.setFormatter(logging.Formatter("%(levelname)s %(message)s"))
        logger = logging.getLogger("bridge.capped")
        logger.propagate = False
        logger.setLevel(logging.DEBUG)
        logger.addHandler(handler)
        self.addCleanup(logger.removeHandler, handler)
        self.addCleanup(handler.close)
        self.addCleanup(setattr, logger, "propagate", True)
        for n in range(40):
            logger.debug("filler line %02d", n)
        logger.info("an info line after the cap")
        logger.error("an error after the cap")
        handler.flush()
        with open(self.log_path, encoding="utf-8") as fh:
            text = fh.read()
        self.assertLess(text.count("filler line"), 40)
        self.assertEqual(text.count("only warnings and errors"), 1)
        self.assertNotIn("an info line after the cap", text)
        self.assertIn("an error after the cap", text)

    def test_at_the_cap_nothing_more_warnings_included(self):
        """The review's Nit (devlogs): past the cap warnings went on with no
        limit; now the file stops at its cap and says so once."""
        handler = bridge_mod.CappedFileHandler(self.log_path, mode="w",
                                               cap=400)
        handler.setFormatter(logging.Formatter("%(levelname)s %(message)s"))
        logger = logging.getLogger("bridge.capped2")
        logger.propagate = False
        logger.setLevel(logging.DEBUG)
        logger.addHandler(handler)
        self.addCleanup(logger.removeHandler, handler)
        self.addCleanup(handler.close)
        self.addCleanup(setattr, logger, "propagate", True)
        for n in range(200):
            logger.error("an error line %03d", n)
        handler.flush()
        with open(self.log_path, encoding="utf-8") as fh:
            text = fh.read()
        self.assertLess(text.count("an error line"), 30)
        self.assertNotIn("an error line 199", text)
        self.assertEqual(text.count("nothing more is written"), 1)
        self.assertLess(os.path.getsize(self.log_path), 400 + 200)


if __name__ == "__main__":
    unittest.main()
