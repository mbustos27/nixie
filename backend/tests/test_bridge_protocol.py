"""The bridge's wire protocol, with no player behind it.

`jellyfin_mpv_shim.bridge_protocol` is everything about the protocol that
can be checked without mpv: framing, stdout isolation, argument validation,
redaction and the Jellyfin <-> mpv translations. The contract is
``BRIDGE.md`` at the repository root (``../docs/BRIDGE.md`` from
``backend/``); docs/bridge.md is how the backend implements it.
"""

# Run as a script, this is what puts the repo root on sys.path -- without
# it `jellyfin_mpv_shim` resolves to whatever is pip-installed. A no-op
# under `discover`; tests/test_module_paths.py is the guard.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import io
import json
import logging
import os
import subprocess
import sys
import threading
import unittest

sys.argv = [sys.argv[0]]      # importing the shim reaches args.get_args()

from jellyfin_mpv_shim import bridge_protocol as proto  # noqa: E402
from jellyfin_mpv_shim.bridge_protocol import BridgeError  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

A = "a" * 32
B = "b" * 32


class FramingTest(unittest.TestCase):
    def test_one_compact_line_of_utf8(self):
        data = proto.encode_message({"event": "item", "data": {
            "name": "Amélie\nPart 2"}})
        self.assertTrue(data.endswith(b"\n"))
        self.assertEqual(data.count(b"\n"), 1,
                         "a newline inside a string must stay escaped")
        self.assertFalse(data.startswith(b"\xef\xbb\xbf"), "no BOM")
        self.assertIn("Amélie".encode("utf-8"), data)
        self.assertNotIn(b": ", data)
        self.assertEqual(json.loads(data)["data"]["name"], "Amélie\nPart 2")

    def test_a_lone_surrogate_is_replaced_and_the_line_is_valid_utf8(self):
        """What the server's JSON hands over for a badly decoded file name:
        ``json`` keeps the unpaired surrogate, and UTF-8 cannot encode it.
        It used to raise out of the writer and kill the writing thread."""
        lone, low, replacement = chr(0xD83D), chr(0xDE00), chr(0xFFFD)
        name = json.loads('{"Name": "Episode \\' 'ud83d broken"}')["Name"]
        self.assertEqual(name, "Episode " + lone + " broken")
        data = proto.encode_message({"event": "item", "data": {
            "name": name}})
        text = data.decode("utf-8")          # strict: valid UTF-8
        self.assertEqual(json.loads(text)["data"]["name"],
                         "Episode " + replacement + " broken")
        self.assertNotIn("\\" "ud", text, "no surrogate escape either: "
                         "System.Text.Json refuses an unpaired one")
        # A pair held as two code points (Python never joins them) is
        # rejoined, not replaced.
        pair = lone + low
        self.assertEqual(len(pair), 2)
        self.assertEqual(json.loads(proto.encode_message({"n": pair}))["n"],
                         chr(0x1F600))

    def test_nan_is_refused_rather_than_sent(self):
        with self.assertRaises(ValueError):
            proto.encode_message({"x": float("nan")})

    def test_a_request_round_trips(self):
        req = proto.decode_line(b'{"id": 7, "cmd": "seek", '
                                b'"args": {"positionTicks": 6000000000}}\n')
        self.assertEqual((req.id, req.cmd, req.args),
                         (7, "seek", {"positionTicks": 6000000000}))

    def test_args_default_to_empty(self):
        self.assertEqual(proto.decode_line(b'{"id":1,"cmd":"ping"}').args, {})
        self.assertEqual(
            proto.decode_line(b'{"id":1,"cmd":"ping","args":null}').args, {})

    def test_a_blank_line_is_nothing(self):
        self.assertIsNone(proto.decode_line(b"\r\n"))
        self.assertIsNone(proto.decode_line(b""))

    def test_bom_and_crlf_are_tolerated(self):
        req = proto.decode_line('﻿{"id":2,"cmd":"ping"}\r\n'
                                .encode("utf-8"))
        self.assertEqual((req.id, req.cmd), (2, "ping"))

    def test_lines_with_nobody_to_answer_are_framing_errors(self):
        for line in (b"garbage", b"[1, 2]", b'"ping"', b'{"cmd": "ping"}',
                     b'{"id": 0, "cmd": "ping"}', b'{"id": -3, "cmd": "x"}',
                     b'{"id": true, "cmd": "ping"}', b'{"id": "1", "cmd": "x"}',
                     b'{"id": 1.5, "cmd": "ping"}', b"\xff\xfe{}"):
            with self.subTest(line=line):
                with self.assertRaises(proto.FramingError):
                    proto.decode_line(line)

    def test_a_request_with_an_id_but_no_cmd_is_bad_args_for_that_id(self):
        for line in (b'{"id": 4}', b'{"id": 4, "cmd": ""}',
                     b'{"id": 4, "cmd": 12}',
                     b'{"id": 4, "cmd": "seek", "args": [1]}'):
            with self.subTest(line=line):
                with self.assertRaises(BridgeError) as caught:
                    proto.decode_line(line)
                self.assertEqual(caught.exception.code, proto.BAD_ARGS)
                self.assertEqual(caught.exception.request_id, 4)

    def test_repr_never_shows_args(self):
        req = proto.decode_line(b'{"id":1,"cmd":"connect","args":'
                                b'{"accessToken":"secret-token-value"}}')
        self.assertNotIn("secret", repr(req))


class _Sink(io.RawIOBase):
    """A raw stream that may write short, or break."""

    def __init__(self, chunk=None, broken=False):
        self.data = bytearray()
        self.chunk = chunk
        self.broken = broken

    def writable(self):
        return True

    def write(self, b):
        if self.broken:
            raise BrokenPipeError("gone")
        b = bytes(b)
        if self.chunk:
            b = b[:self.chunk]
        self.data += b
        return len(b)


class WriterTest(unittest.TestCase):
    def test_short_writes_are_completed(self):
        sink = _Sink(chunk=3)
        proto.ProtocolWriter(sink).event("hello", {"protocol": 1})
        self.assertEqual(json.loads(bytes(sink.data)),
                         {"event": "hello", "data": {"protocol": 1}})

    def test_concurrent_writers_never_interleave(self):
        sink = _Sink(chunk=5)
        writer = proto.ProtocolWriter(sink)

        def spam(n):
            for i in range(200):
                writer.event("position", {"thread": n, "i": i,
                                          "pad": "x" * 50})

        threads = [threading.Thread(target=spam, args=(n,)) for n in range(4)]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        lines = bytes(sink.data).split(b"\n")
        self.assertEqual(lines[-1], b"")
        self.assertEqual(len(lines) - 1, 800)
        for line in lines[:-1]:
            json.loads(line)

    def test_a_broken_pipe_closes_once_and_says_so_once(self):
        calls = []
        writer = proto.ProtocolWriter(_Sink(broken=True),
                                      on_broken=lambda: calls.append(1))
        self.assertFalse(writer.event("state", {}))
        self.assertFalse(writer.event("state", {}))
        self.assertTrue(writer.closed)
        self.assertEqual(calls, [1])

    def test_shapes(self):
        sink = _Sink()
        writer = proto.ProtocolWriter(sink)
        writer.respond(3)
        writer.respond(4, {"mpv": "v"})
        writer.fail(5, proto.NO_PLAYBACK, "Nothing is playing")
        writer.event("ended", {"itemId": "a", "reason": "eof"})
        got = [json.loads(line) for line in bytes(sink.data).splitlines()]
        self.assertEqual(got, [
            {"id": 3, "ok": True, "result": {}},
            {"id": 4, "ok": True, "result": {"mpv": "v"}},
            {"id": 5, "ok": False, "error": {"code": "no_playback",
                                             "message": "Nothing is playing"}},
            {"event": "ended", "data": {"itemId": "a", "reason": "eof"}},
        ])

    def test_a_line_of_backslashes_in_an_unclosed_quote_costs_nothing(self):
        # Nixie 1.23.2: the quoted-value patterns let a backslash be matched
        # two ways, and a line of them with no closing quote took time that
        # doubled with every two of them.
        import time
        tail = "\\" * 36  # about 6 s a pattern in the old shape
        began = time.monotonic()
        for key in ("accessToken", "token", "playSessionId"):
            line = '{"%s": "%s' % (key, tail)
            # Nixie 1.23.4: and the unclosed value goes, as a closed one does
            self.assertNotIn(tail, proto.redact(line))
        self.assertLess(time.monotonic() - began, 2.0)

    def test_a_plays_id_is_logged_by_its_short_name(self):
        # Nixie 1.23.2: in a query, as a quoted key's value, and in Silo's
        # paths; the same name the UI's log gives it; the API's own words
        # after /playback/ stay.
        sid = "4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b"
        name = proto.play_for_log(sid)
        self.assertRegex(name, r"^p-[0-9a-f]{8}$")
        self.assertEqual(name, "p-66d34a71")
        self.assertEqual(proto.play_for_log(name), name)
        self.assertEqual(proto.play_for_log(None), "(none)")
        for line in (
                "Playing: http://h/Videos/e1/stream.mkv?static=true"
                "&PlaySessionId=%s&MediaSourceId=m1",
                "{'PlaySessionId': '%s', 'ItemId': 'e1'}",
                '{"playSessionId": "%s"}',
                "Playing: http://h/api/v2/stream/%s",
                "http://h/api/v2/playback/transcode/%s/master.m3u8",
                "POST /api/v2/playback/%s/progress",
                "DELETE /api/v2/playback/%s"):
            logged = proto.redact(line % sid)
            self.assertNotIn(sid, logged)
            self.assertEqual(logged, line % name)
            self.assertEqual(proto.redact(logged), logged)
        for line in ("POST /api/v2/playback/start",
                     "GET /api/v2/playback/capabilities",
                     "POST /api/v2/playback/bandwidth-probe/results",
                     "GET /Videos/e1/stream.mkv"):
            self.assertEqual(proto.redact(line), line)

    def test_an_error_message_is_redacted(self):
        sink = _Sink()
        proto.ProtocolWriter(sink).fail(
            1, proto.SERVER_UNREACHABLE, "GET http://x/Items?api_key=abc123def")
        self.assertNotIn(b"abc123def", bytes(sink.data))


_ISOLATION_CHILD = r"""
import os, subprocess, sys
sys.path.insert(0, %r)
from jellyfin_mpv_shim.bridge_protocol import ProtocolWriter, isolate_stdout
out = isolate_stdout()
print("stray print")
sys.stdout.flush()
os.write(1, b"stray fd1\n")
if os.name == "nt":
    import ctypes
    from ctypes import wintypes
    k = ctypes.WinDLL("kernel32")
    k.GetStdHandle.argtypes = [wintypes.DWORD]
    k.GetStdHandle.restype = wintypes.HANDLE
    k.WriteFile.argtypes = [wintypes.HANDLE, ctypes.c_char_p, wintypes.DWORD,
                            ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p]
    h = k.GetStdHandle(wintypes.DWORD(-11 & 0xFFFFFFFF))
    n = wintypes.DWORD()
    k.WriteFile(h, b"stray native\n", 13, ctypes.byref(n), None)
subprocess.run([sys.executable, "-c", "print('stray child')"])
subprocess.run([sys.executable, "-c", "print('stray child2')"],
               stderr=subprocess.DEVNULL)
ProtocolWriter(out).event("ok", {"x": 1})
"""


class StdoutIsolationTest(unittest.TestCase):
    """BRIDGE.md section 1: nothing but protocol on stdout, whoever writes."""

    def test_only_the_protocol_reaches_stdout(self):
        done = subprocess.run(
            [sys.executable, "-I", "-c", _ISOLATION_CHILD % ROOT],
            capture_output=True, timeout=60)
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(done.stdout, b'{"event":"ok","data":{"x":1}}\n')
        for stray in (b"stray print", b"stray fd1"):
            self.assertIn(stray, done.stderr)
        if os.name == "nt":
            self.assertIn(b"stray native", done.stderr)


class _BadArgs:
    def bad(self, fn, *args):
        with self.assertRaises(BridgeError) as caught:
            fn(*args)
        self.assertEqual(caught.exception.code, proto.BAD_ARGS)
        return caught.exception.message


class ValidationTest(_BadArgs, unittest.TestCase):

    def test_play_defaults(self):
        self.assertEqual(proto.validate_play({"itemIds": [A, B]}), {
            "itemIds": [A, B], "startIndex": 0, "startPositionTicks": 0,
            "mediaSourceId": None, "audioStreamIndex": None,
            "subtitleStreamIndex": None,
            "subtitleMode": None,   # 1.12.3 play
            "queueFollows": False})     # 1.13 start

    def test_play_accepts_the_full_shape(self):
        got = proto.validate_play({
            "itemIds": [A, B], "startIndex": 1,
            "startPositionTicks": 50, "mediaSourceId": "m",
            "audioStreamIndex": 2, "subtitleStreamIndex": -1,
            "somethingNew": True})
        self.assertEqual((got["startIndex"], got["subtitleStreamIndex"],
                          got["mediaSourceId"]), (1, -1, "m"))

    def test_play_refusals(self):
        for args in ({}, {"itemIds": []}, {"itemIds": A},
                     {"itemIds": [1]}, {"itemIds": [""]}, {"itemIds": ["a"]},
                     {"itemIds": [A], "startIndex": 1},
                     {"itemIds": [A], "startIndex": -1},
                     {"itemIds": [A], "startIndex": True},
                     {"itemIds": [A], "startPositionTicks": 1.5},
                     {"itemIds": [A], "startPositionTicks": -1},
                     {"itemIds": [A], "audioStreamIndex": -1},
                     {"itemIds": [A], "subtitleStreamIndex": -2},
                     {"itemIds": [A], "mediaSourceId": 3},
                     {"itemIds": [A], "queueFollows": 1},       # 1.13 start
                     {"itemIds": [A], "queueFollows": "true"}):
            with self.subTest(args=args):
                self.bad(proto.validate_play, args)

    def test_play_queue_follows(self):
        # 1.13 start: the rest of the queue comes later, with set_queue
        for given, taken in ((True, True), (False, False), (None, False)):
            with self.subTest(given=given):
                self.assertIs(proto.validate_play({
                    "itemIds": [A], "queueFollows": given})["queueFollows"],
                    taken)

    def test_set_queue(self):
        # 1.13 start (BRIDGE.md section 4): ids in N format, whatever the
        # case and dashes; the play's item at the index
        dashed = "AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA"
        self.assertEqual(proto.validate_set_queue(
            {"itemIds": [B, dashed], "index": 1, "somethingNew": 1}),
            {"itemIds": [B, A], "index": 1})
        self.assertEqual(proto.validate_set_queue(
            {"itemIds": [A], "index": 0}), {"itemIds": [A], "index": 0})
        for args in ({}, {"index": 0}, {"itemIds": [A]},
                     {"itemIds": [], "index": 0}, {"itemIds": A, "index": 0},
                     {"itemIds": [A, "a"], "index": 0},
                     {"itemIds": [A, None], "index": 0},
                     {"itemIds": [A], "index": 1},
                     {"itemIds": [A], "index": -1},
                     {"itemIds": [A], "index": True},
                     {"itemIds": [A], "index": "0"},
                     {"itemIds": [A], "index": None}):
            with self.subTest(args=args):
                self.bad(proto.validate_set_queue, args)

    def test_scalars(self):
        self.assertEqual(proto.get_int({"v": 5}, "v", minimum=0, maximum=100),
                         5)
        self.bad(proto.get_int, {"v": 101}, "v", None, 0, 100)
        self.bad(proto.get_int, {"v": False}, "v")
        self.bad(proto.get_int, {}, "v")
        self.assertEqual(proto.get_number({"s": -2.5}, "s"), -2.5)
        for value in (True, "1", float("inf"), None):
            self.bad(proto.get_number, {"s": value}, "s")
        self.assertIs(proto.get_bool({"b": False}, "b"), False)
        for value in (0, "true", None):
            self.bad(proto.get_bool, {"b": value}, "b")


class ConnectValidationTest(_BadArgs, unittest.TestCase):
    def full(self, **changes):
        args = {
            "protocol": 1,
            "server": {"url": "https://jf.example:8920/", "id": "S",
                       "name": "Home"},
            "user": {"id": "u" * 32, "name": "alice"},
            "accessToken": "tok-123456",
            "device": {"id": "dev-1", "name": "Desk"},
            "client": {"name": "FluentFin", "version": "1.0.0"},
            "window": {"mode": "standalone"},
        }
        args.update(changes)
        return args

    def test_the_full_shape(self):
        got = proto.validate_connect(self.full())
        self.assertEqual(got["window"], {"mode": "standalone", "hwnd": None})
        server = got["server"]
        self.assertEqual(server["url"], "https://jf.example:8920")
        self.assertEqual((server["userId"], server["token"],
                          server["deviceId"], server["deviceName"],
                          server["clientName"], server["clientVersion"]),
                         ("u" * 32, "tok-123456", "dev-1", "Desk",
                          "FluentFin", "1.0.0"))

    def test_the_protocol_must_be_ours(self):
        for value in (2, 0, "1", True, None):
            with self.subTest(value=value):
                self.bad(proto.validate_connect, self.full(protocol=value))
        args = self.full()
        del args["protocol"]
        self.bad(proto.validate_connect, args)

    def test_server_part_is_all_or_nothing(self):
        for key in ("server", "user", "accessToken", "device", "client"):
            with self.subTest(missing=key):
                args = self.full()
                del args[key]
                self.bad(proto.validate_connect, args)

    def test_nested_fields(self):
        for changes in ({"server": {"url": "jf.example"}},
                        {"server": {"url": "ftp://jf.example"}},
                        {"server": {}},
                        {"user": {"name": "alice"}},
                        {"device": {"id": "d"}},
                        {"client": {"version": "1"}},
                        {"accessToken": ""},
                        {"accessToken": 5}):
            with self.subTest(changes=changes):
                self.bad(proto.validate_connect, self.full(**changes))

    def test_the_message_names_the_nested_key(self):
        message = self.bad(proto.validate_connect,
                           self.full(device={"id": "d"}))
        self.assertIn("device.name", message)

    def test_window_only_is_dev_only(self):
        args = {"protocol": 1, "window": {"mode": "standalone"}}
        self.bad(proto.validate_connect, args)
        got = proto.validate_connect(args, dev=True)
        self.assertEqual(got, {"window": {"mode": "standalone", "hwnd": None},
                               "server": None, "prewarm": False})

    def test_prewarm_is_an_optional_bool(self):
        """BRIDGE.md section 4: absent or null is false; anything but a
        bool is refused, so a UI's typo never silently means "build the
        video output now" (or "do not")."""
        self.assertIs(proto.validate_connect(self.full())["prewarm"], False)
        self.assertIs(proto.validate_connect(
            self.full(prewarm=None))["prewarm"], False)
        for value in (True, False):
            with self.subTest(value=value):
                self.assertIs(proto.validate_connect(
                    self.full(prewarm=value))["prewarm"], value)
        self.assertIs(proto.validate_connect(
            {"protocol": 1, "window": {"mode": "standalone"},
             "prewarm": True}, dev=True)["prewarm"], True)
        for value in ("yes", "true", 1, 0, [], {}):
            with self.subTest(value=value):
                message = self.bad(proto.validate_connect,
                                   self.full(prewarm=value))
                self.assertIn("prewarm", message)

    def test_window_shapes(self):
        self.assertIsNone(proto.validate_connect(
            self.full(window=None))["window"])
        self.assertEqual(proto.validate_window(
            {"mode": "embedded", "hwnd": 1311242}),
            {"mode": "embedded", "hwnd": 1311242})
        for window in ({"mode": "embedded"}, {"mode": "embedded", "hwnd": 0},
                       {"mode": "embedded", "hwnd": "12"},
                       {"mode": "embedded", "hwnd": True},
                       {"mode": "fullscreen"}, {}, "standalone"):
            with self.subTest(window=window):
                self.bad(proto.validate_window, window)

    def test_attached_window_shapes(self):
        """fluentfin-mpv player controls: the UI's own mpv on a named pipe
        (BRIDGE.md section 4). The name goes to python-mpv-jsonipc, which
        prefixes ``\\\\.\\pipe\\``: no separators, no path, no prefix."""
        for name in ("fluentfin-mpv-4242-0011223344556677", "a", "A.b_c-9",
                     "x" * 100):
            with self.subTest(name=name):
                self.assertEqual(
                    proto.validate_window({"mode": "attached", "ipc": name,
                                           "hwnd": 5}),
                    {"mode": "attached", "hwnd": None, "ipc": name})
        for name in ("", "x" * 101, "-lead", ".lead", r"\\.\pipe\mpv",
                     "a/b", "a b", "a:b", None, 5, ["a"]):
            with self.subTest(name=name):
                self.bad(proto.validate_window,
                         {"mode": "attached", "ipc": name})
        self.bad(proto.validate_window, {"mode": "attached"})
        self.assertEqual(proto.validate_connect(self.full(
            window={"mode": "attached", "ipc": "p1"}))["window"],
            {"mode": "attached", "hwnd": None, "ipc": "p1"})

    def test_the_handle_range_is_0_exclusive_to_2_to_the_32(self):
        """BRIDGE.md: 0 < hwnd <= 4294967295. mpv reads a negative or
        out-of-range wid as "no window" and opens its own, so a
        sign-extended handle is refused, not reinterpreted."""
        for value in (1, 0x80000001, 0xFFFFFFFF):
            self.assertEqual(proto.normalize_hwnd(value), value)
        for value in (0, -2, -(1 << 31), 1 << 32, 1 << 40, None, 3.0, True):
            with self.subTest(value=value):
                self.assertIsNone(proto.normalize_hwnd(value))
                self.bad(proto.validate_window,
                         {"mode": "embedded", "hwnd": value})

    def test_item_ids(self):
        self.assertEqual(proto.normalize_item_id(
            "1234ABCD-5678-90ef-ABCD-1234567890EF"),
            "1234abcd567890efabcd1234567890ef")
        self.assertEqual(proto.normalize_item_id(A), A)
        for value in ("a", A + "0", A.replace("a", "g"), None, 5, ""):
            with self.subTest(value=value):
                self.assertIsNone(proto.normalize_item_id(value))
        self.assertIsNone(proto.item_id_out(None))
        self.assertEqual(proto.item_id_out(A.upper()), A)


class RedactionTest(unittest.TestCase):
    TOKEN = "f3a9c0de11223344556677889900aabb"

    def setUp(self):
        proto.add_secret(self.TOKEN)
        self.addCleanup(proto._secrets.clear)

    def assertClean(self, text):
        self.assertNotIn(self.TOKEN, text)
        self.assertNotIn("other-secret", text)

    def test_every_spelling(self):
        lines = [
            '{"accessToken": "other-secret"}',
            "{'AccessToken': 'other-secret'}",
            "headers {'X-Emby-Token': 'other-secret', 'Accept': 'json'}",
            "X-Emby-Token: other-secret",
            "x-mediabrowser-token=other-secret&x=1",
            "GET /Videos/1/stream?api_key=other-secret&Static=true",
            "GET /Videos/1/stream?ApiKey=other-secret",
            'Authorization: MediaBrowser Client="FluentFin", '
            'Token="other-secret"',
            '{"Authorization": "MediaBrowser Device=\\"d\\", '
            'Token=\\"other-secret\\""}',
            "{'X-Emby-Authorization': 'MediaBrowser Token=\"other-secret\"'}",
            'mpv: Token=\\"other-secret\\"',
            "the literal %s anywhere" % self.TOKEN,
            "url-encoded " + self.TOKEN,
        ]
        for line in lines:
            with self.subTest(line=line):
                self.assertClean(proto.redact(line))

    # Nixie 1.23.4: a quoted value whose quote is never closed on its line (a
    # line cut short, a text that ends inside the value) and one that ends in
    # a backslash matched nothing, and the value stayed in the log.
    QUOTED_KEYS = (
        '"accessToken": "%s', "'X-Emby-Token': '%s", '"api_key": "%s',
        'Authorization="%s', '"token": "%s', "'st': '%s", 'sig="%s',
        '"refresh_token": "%s', "'x-profile-token': '%s")
    PLAY = "4f1c0ffee9d84b5a9c3b2a1d0e9f8a7b"

    def _endings(self):
        """(name, what follows the unclosed value, a later line that must
        stay as it is)"""
        after = "12:00:01 [info] the next line 'stays' as it \"is\""
        return (
            ("the text ends", "", None),
            ("a backslash ends the text", "\\", None),
            ("the line ends, a quote follows later", "\n", after),
            ("the line ends, no quote follows", "\n", "12:00:01 plain"),
            ("a backslash ends the line", "\\\n", after),
            ("a Windows line end", "\r\n", after),
            ("a backslash before a Windows line end", "\\\r\n", after),
            ("an escaped quote and no closing one", "\\\"x\n", after),
        )

    def test_an_unclosed_quote_never_keeps_a_token(self):
        for key in self.QUOTED_KEYS:
            for name, ending, after in self._endings():
                with self.subTest(key=key, ending=name):
                    ending = ending.replace('"', key[-3])
                    text = "12:00:00 [debug] {" + key % "other-secret" + ending
                    logged = proto.redact(text + (after or ""))
                    self.assertClean(logged)
                    self.assertIn("REDACTED", logged)
                    if after:  # the value never takes the next line with it
                        self.assertTrue(logged.endswith(after), logged)
                        self.assertEqual(logged.count("\n"), 1)
                    self.assertEqual(proto.redact(logged), logged)

    def test_an_unclosed_quote_never_keeps_the_registered_token(self):
        for name, ending, after in self._endings():
            with self.subTest(ending=name):
                logged = proto.redact('{"accessToken": "%s%s%s' % (
                    self.TOKEN, ending, after or ""))
                self.assertClean(logged)

    def test_an_unclosed_quote_never_keeps_a_plays_id(self):
        short = proto.play_for_log(self.PLAY)
        for key in ('"playSessionId": "%s', "'PlaySessionId': '%s",
                    '"play_session_id": "%s'):
            for name, ending, after in self._endings():
                if "escaped" in name:
                    continue  # the id would be another id: its own row below
                with self.subTest(key=key, ending=name):
                    logged = proto.redact(
                        "{" + key % self.PLAY + ending + (after or ""))
                    self.assertNotIn(self.PLAY, logged)
                    self.assertIn(short, logged)
                    if after:
                        self.assertTrue(logged.endswith(after), logged)
                    self.assertEqual(proto.redact(logged), logged)
        logged = proto.redact('{"playSessionId": "%s\\"x\nnext "line"'
                              % self.PLAY)
        self.assertNotIn(self.PLAY, logged)
        self.assertTrue(logged.endswith('\nnext "line"'), logged)

    def test_a_closed_quote_is_masked_as_before(self):
        for line, want in (
                ('{"accessToken": "other-secret", "name": "kept"}',
                 '{"accessToken": "REDACTED", "name": "kept"}'),
                ("{'st': 'other-secret', 'n': 1}",
                 "{'st': 'REDACTED', 'n': 1}"),
                ('{"token": "other\\"secret", "name": "kept"}',
                 '{"token": "REDACTED", "name": "kept"}'),
                ('{"token": "other-secret\\\\"}', '{"token": "REDACTED"}'),
                ('{"token": ""}', '{"token": "REDACTED"}'),
                ('{"playSessionId": "%s", "n": 1}' % self.PLAY,
                 '{"playSessionId": "%s", "n": 1}'
                 % proto.play_for_log(self.PLAY))):
            with self.subTest(line=line):
                self.assertEqual(proto.redact(line), want)

    # Nixie 1.23.4: a quoted Authorization value with the scheme's quoted
    # Token inside it in the same quotes. The pair's pattern ends the value
    # at the quote after `Token=`, so the scheme's own pattern runs first.
    def test_a_quoted_token_inside_a_value_in_the_same_quotes(self):
        e = '\\"'
        for line in (
                'Authorization="MediaBrowser Token="other-secret""',
                '{%sAuthorization%s: %sMediaBrowser Token=%sother-secret%s%s}'
                % (e, e, e, e, e, e),
                'Authorization="MediaBrowser Client="c", Token="other-secret',
                "X-Emby-Authorization='MediaBrowser Token='other-secret''"):
            with self.subTest(line=line):
                logged = proto.redact(line)
                self.assertClean(logged)
                self.assertIn("REDACTED", logged)
                self.assertEqual(proto.redact(logged), logged)

    def test_a_header_and_mpvs_header_fields_are_masked_as_before(self):
        for line, want in (
                ('Authorization: MediaBrowser Client="c", '
                 'Token="other-secret"', 'Authorization: REDACTED'),
                ('send MediaBrowser Client="c", Token="other-secret", V="1"',
                 'send MediaBrowser Client="c", Token="REDACTED", V="1"'),
                ('mpv: Token=\\"other-secret\\" kept',
                 'mpv: Token=\\"REDACTED\\" kept'),
                ('Set property: http-header-fields=["Authorization: '
                 'MediaBrowser Token=\\"other-secret\\""] -> 1',
                 'Set property: http-header-fields=[Authorization: REDACTED'),
                ("Setting option 'http-header-fields' = 'X-Emby-Token: "
                 "other-secret' (flags = 4)",
                 "Setting option 'http-header-fields' = "
                 "[X-Emby-Token: REDACTED"),
                ("GET /x?token=other-secret&n=1 took 35 ms",
                 "GET /x?token=REDACTED&n=1 took 35 ms")):
            with self.subTest(line=line):
                self.assertEqual(proto.redact(line), want)

    # Nixie 1.23.4: an empty parameter at the end of a quoted address. The
    # quote after `=` closes the address; it opens no value, and the status
    # and the time after it stay.
    def test_an_empty_parameter_ending_a_quoted_address_hides_nothing(self):
        e = '\\"'
        for line in (
                '"GET /x?api_key=" 200 in 35 ms',
                "'GET /x?token=' 200 in 35 ms",
                '"GET /x?st=" 200 in 35 ms\nnext "line"',
                '"GET /x?PlaySessionId=" 200 in 35 ms',
                '%sGET /x?sig=%s 200 in 35 ms' % (e, e),
                'opened "http://h/v?X-Emby-Token="'):
            with self.subTest(line=line):
                self.assertEqual(proto.redact(line), line)

    def test_a_value_ending_a_quoted_address_is_still_masked(self):
        short = proto.play_for_log(self.PLAY)
        for line, want in (
                ('"GET /x?api_key=other-secret" 200 in 35 ms',
                 '"GET /x?api_key=REDACTED" 200 in 35 ms'),
                ('api_key="other-secret" 200 in 35 ms',
                 'api_key="REDACTED" 200 in 35 ms'),
                ('token="other-secret', 'token="REDACTED'),
                ('sig="other secret" 200', 'sig="REDACTED" 200'),
                ('st = "other-secret" 200', 'st = "REDACTED" 200'),
                ('"GET /x?PlaySessionId=%s" 200 in 35 ms' % self.PLAY,
                 '"GET /x?PlaySessionId=%s" 200 in 35 ms' % short),
                ('PlaySessionId="%s" took 35 ms' % self.PLAY,
                 'PlaySessionId="%s" took 35 ms' % short)):
            with self.subTest(line=line):
                self.assertEqual(proto.redact(line), want)

    # Nixie 1.23.4: JSON inside a JSON string (a body or an event logged as
    # text) has a backslash before every quote, and no quoted pattern matched.
    def test_a_secret_in_escaped_json_is_masked(self):
        e = '\\"'
        for line, want in (
                ('body: "{%stoken%s: %sother-secret%s, %sname%s: %skept%s}"'
                 % ((e,) * 8),
                 'body: "{%stoken%s: %sREDACTED%s, %sname%s: %skept%s}"'
                 % ((e,) * 8)),
                ('{%sst%s:%sother-secret%s,%sn%s:1}' % ((e,) * 6),
                 '{%sst%s:%sREDACTED%s,%sn%s:1}' % ((e,) * 6)),
                ('{%ssig%s: %sother-secret%s}' % ((e,) * 4),
                 '{%ssig%s: %sREDACTED%s}' % ((e,) * 4)),
                ('{%saccessToken%s: %sother-secret%s}' % ((e,) * 4),
                 '{%saccessToken%s: %sREDACTED%s}' % ((e,) * 4)),
                ('{%sX-Emby-Token%s: %sother-secret%s}' % ((e,) * 4),
                 '{%sX-Emby-Token%s: %sREDACTED%s}' % ((e,) * 4)),
                ('{%srefresh_token%s: %sother-secret%s}' % ((e,) * 4),
                 '{%srefresh_token%s: %sREDACTED%s}' % ((e,) * 4)),
                # a bare key and an escaped quoted value
                ('token=%sother-secret%s&x=1' % (e, e),
                 'token=%sREDACTED%s&x=1' % (e, e)),
                ('api_key=%sother-secret%s' % (e, e),
                 'api_key=%sREDACTED%s' % (e, e)),
                # escaped twice (a string in a string in a string)
                ('{\\\\\\"token\\\\\\": \\\\\\"other-secret\\\\\\"}',
                 '{\\\\\\"token\\\\\\": \\\\\\"REDACTED\\\\\\"}'),
                # a quote inside the value has more backslashes: not its end
                ('{%stoken%s: %sother\\\\\\"secret%s, %sn%s: 1}' % ((e,) * 6),
                 '{%stoken%s: %sREDACTED%s, %sn%s: 1}' % ((e,) * 6)),
                # cut short: to the line's end, the next line kept
                ('{%stoken%s: %sother-secret\nnext "line"' % ((e,) * 3),
                 '{%stoken%s: %sREDACTED\nnext "line"' % ((e,) * 3)),
                ('{%stoken%s: %sother-secret\\' % ((e,) * 3),
                 '{%stoken%s: %sREDACTED' % ((e,) * 3))):
            with self.subTest(line=line):
                logged = proto.redact(line)
                self.assertClean(logged)
                self.assertEqual(logged, want)
                self.assertEqual(proto.redact(logged), logged)

    def test_a_plays_id_in_escaped_json_is_its_short_name(self):
        e = '\\"'
        short = proto.play_for_log(self.PLAY)
        for line in ('{%splaySessionId%s: %s{id}%s, %sn%s: 1}' % ((e,) * 6),
                     "{\\'PlaySessionId\\': \\'{id}\\'}",
                     '{%splay_session_id%s:%s{id}%s}' % ((e,) * 4),
                     'playSessionId=%s{id}%s' % (e, e),
                     'PlaySessionId="{id}"'):
            with self.subTest(line=line):
                logged = proto.redact(line.replace("{id}", self.PLAY))
                self.assertNotIn(self.PLAY, logged)
                self.assertEqual(logged, line.replace("{id}", short))
                self.assertEqual(proto.redact(logged), logged)

    def test_escaped_json_with_no_secret_stays_as_it_is(self):
        e = '\\"'
        for line in ('{%sname%s: %skept%s, %sitemId%s: %sabc%s}' % ((e,) * 8),
                     '{%slast%s: %sx%s, %shost%s: %sy%s}' % ((e,) * 8),
                     'path C:\\\\dir\\\\"file" and a "quoted" word',
                     'Playing item 1234 (token bucket full, st and sig)',
                     'GET /Items?list=1&host=jf&first=2&test=3'):
            with self.subTest(line=line):
                self.assertEqual(proto.redact(line), line)

    def test_a_long_hostile_line_costs_its_length(self):
        import time
        n = 20000
        e = '\\"'
        lines = (
            # backslashes with no quote after a key, many times over
            ('token: ' + '\\' * 200 + ' ') * (n // 200),
            # an escaped value that never closes, of backslashes
            '{%stoken%s: %s' % (e, e, e) + '\\' * n,
            # many backslashes before the opening quote, and as many inside
            'token: ' + '\\' * n + '"' + '\\' * n,
            ('a' + '\\' * 99) * (n // 100) + '"',
            # escaped openers that never close, one after another
            ('{%stoken%s: %sx ' % (e, e, e)) * (n // 20),
            ('playSessionId=' + '\\' * 100 + ' ') * (n // 100),
            ('{%sst%s:%s' % (e, e, e) + '\\\\\\"') * (n // 10),
        )
        began = time.monotonic()
        for line in lines:
            for text in (line, line + "\n" + line):
                proto.redact(text)
        self.assertLess(time.monotonic() - began, 2.0)

    def test_whole_authorization_value_goes(self):
        """BRIDGE.md: Authorization *values* -- the device and client are
        not secret, but the line is one value and goes as one."""
        text = proto.redact("Authorization: MediaBrowser Client=\"FluentFin\"")
        self.assertEqual(text, "Authorization: REDACTED")

    def test_ordinary_text_survives(self):
        text = "Playing item 1234 at 00:12:00 (token bucket full)"
        self.assertEqual(proto.redact(text), text)

    def test_short_values_are_not_registered(self):
        proto.add_secret("abc")
        self.assertEqual(proto.redact("abc abc"), "abc abc")

    def test_the_formatter_covers_arguments_and_tracebacks(self):
        stream = io.StringIO()
        handler = logging.StreamHandler(stream)
        handler.setFormatter(proto.RedactingFormatter("%(message)s"))
        logger = logging.getLogger("test_bridge_redaction")
        logger.propagate = False
        logger.addHandler(handler)
        self.addCleanup(logger.removeHandler, handler)
        logger.warning("connecting with %s", {"accessToken": self.TOKEN})
        logger.warning("headers %s", {"X-Emby-Token": "other-secret"})
        try:
            raise RuntimeError("request failed for token " + self.TOKEN)
        except RuntimeError:
            logger.exception("boom")
        text = stream.getvalue()
        self.assertClean(text)
        self.assertIn("REDACTED", text)
        self.assertIn("RuntimeError", text)


class TicksAndTracksTest(unittest.TestCase):
    def test_ticks(self):
        self.assertEqual(proto.seconds_to_ticks(1.5), 15_000_000)
        self.assertEqual(proto.seconds_to_ticks(0), 0)
        self.assertIsNone(proto.seconds_to_ticks(None))
        self.assertIsNone(proto.seconds_to_ticks(float("nan")))
        self.assertEqual(proto.ticks_to_seconds(6_000_000_000), 600.0)
        for seconds in (0.0, 0.1, 59.97, 7199.123456):
            self.assertAlmostEqual(
                proto.ticks_to_seconds(proto.seconds_to_ticks(seconds)),
                seconds, places=6)

    def video(self, **kw):
        class V:
            pass
        v = V()
        v.aid, v.sid, v.is_transcode = None, None, False
        # Jellyfin index -> mpv id is *_seq; mpv id -> Jellyfin index *_uid.
        v.audio_uid = {1: 1, 2: 4}
        v.subtitle_uid = {1: 5, 2: 7}
        v.subtitle_url = {9: "http://jf/Videos/x/Subtitles/9/Stream.srt"}
        v.subtitle_enc = {11}
        for key, value in kw.items():
            setattr(v, key, value)
        return v

    def test_audio_follows_mpv_through_the_shims_own_map(self):
        v = self.video(aid=1)
        self.assertEqual(proto.audio_index_from_mpv(v, 2), 4)
        self.assertEqual(proto.audio_index_from_mpv(v, "2"), 4)
        self.assertEqual(proto.audio_index_from_mpv(v, False), 1)
        self.assertEqual(proto.audio_index_from_mpv(v, "auto"), 1)
        self.assertEqual(proto.audio_index_from_mpv(v, 7), 1)
        self.assertIsNone(proto.audio_index_from_mpv(None, 2))

    def test_a_transcode_reports_what_was_negotiated(self):
        v = self.video(aid=4, is_transcode=True)
        self.assertEqual(proto.audio_index_from_mpv(v, 1), 4)

    def test_subtitles(self):
        v = self.video(sid=5)
        self.assertEqual(proto.subtitle_index_from_mpv(v, 2), 7)
        self.assertEqual(proto.subtitle_index_from_mpv(v, False), -1)
        self.assertEqual(proto.subtitle_index_from_mpv(v, "no"), -1)
        # A sidecar the shim added: index -> mpv id in external_subtitles.
        self.assertEqual(proto.subtitle_index_from_mpv(v, 3, {9: 3}), 9)
        # Loading: selected, no mpv track yet -- mpv shows nothing meanwhile.
        loading = self.video(sid=9)
        self.assertEqual(proto.subtitle_index_from_mpv(loading, False, {}), 9)
        # Burned in by the server: mpv has no track for it at all.
        burned = self.video(sid=11)
        self.assertEqual(proto.subtitle_index_from_mpv(burned, False), 11)
        # Off as a decision.
        self.assertEqual(proto.subtitle_index_from_mpv(self.video(sid=-1),
                                                       False), -1)
        self.assertIsNone(proto.subtitle_index_from_mpv(None, 1))

    def test_play_methods(self):
        v = self.video(play_method="Remux", playback_info={})
        self.assertEqual(proto.play_method_name(v), "DirectStream")
        for shim, wire in (("DirectPlay", "DirectPlay"),
                           ("DirectStream", "DirectStream"),
                           ("Transcode", "Transcode")):
            self.assertEqual(proto.play_method_name(
                self.video(play_method=shim)), wire)
        self.assertEqual(proto.play_method_name(
            self.video(play_method=None, is_transcode=True)), "Transcode")
        self.assertIsNone(proto.play_method_name(
            self.video(play_method=None, playback_info=None)))

    def test_tracks_payload(self):
        source = {"MediaStreams": [
            {"Index": 0, "Type": "Video", "Codec": "h264"},
            {"Index": 1, "Type": "Audio", "Language": "eng", "Codec": "aac",
             "Channels": 2, "IsDefault": True, "DisplayTitle": "English"},
            {"Index": 2, "Type": "Audio", "Codec": "ac3", "Channels": 6},
            {"Index": 3, "Type": "Subtitle", "Language": "fre",
             "Codec": "subrip", "IsForced": True, "IsExternal": True},
            {"Index": 4, "Type": "Subtitle", "Title": "Signs"},
        ]}
        self.assertEqual(proto.tracks_payload(source), {
            "audio": [
                {"index": 1, "isDefault": True, "isExternal": False,
                 "language": "eng", "title": "English", "codec": "aac",
                 "channels": 2},
                {"index": 2, "isDefault": False, "isExternal": False,
                 "codec": "ac3", "channels": 6},
            ],
            "subtitle": [
                {"index": 3, "isDefault": False, "isExternal": True,
                 "language": "fre", "codec": "subrip", "isForced": True},
                {"index": 4, "isDefault": False, "isExternal": False,
                 "title": "Signs", "streamTitle": "Signs"},
            ]})
        self.assertEqual(proto.tracks_payload(None),
                         {"audio": [], "subtitle": []})

    def test_tracks_carry_the_stream_title_and_hearing_impaired(self):
        # fluentfin-mpv player controls: labels built by the UI ("English
        # (SDH)", "English . Commentary") need the stream's own title tag
        # apart from the server's DisplayTitle, and the SDH flag.
        source = {"MediaStreams": [
            {"Index": 1, "Type": "Audio", "Language": "eng",
             "DisplayTitle": "Commentary - English - AAC - Stereo",
             "Title": "Commentary", "Channels": 2},
            {"Index": 2, "Type": "Subtitle", "Language": "eng",
             "DisplayTitle": "English (SDH) - SUBRIP", "Title": "SDH",
             "IsHearingImpaired": True, "IsForced": False},
            {"Index": 3, "Type": "Subtitle", "Language": "eng",
             "DisplayTitle": "English - SUBRIP", "Title": "  ",
             "IsHearingImpaired": False},
            {"Index": 4, "Type": "Subtitle", "Language": "jpn"},
        ]}
        tracks = proto.tracks_payload(source)
        audio, = tracks["audio"]
        self.assertEqual((audio["title"], audio["streamTitle"]),
                         ("Commentary - English - AAC - Stereo",
                          "Commentary"))
        self.assertNotIn("isHearingImpaired", audio)
        sdh, plain, bare = tracks["subtitle"]
        self.assertEqual((sdh["streamTitle"], sdh["isHearingImpaired"]),
                         ("SDH", True))
        # A blank tag is no title; a false flag is still said.
        self.assertNotIn("streamTitle", plain)
        self.assertIs(plain["isHearingImpaired"], False)
        # A server that does not know the flag (before 10.9) sends nothing.
        self.assertNotIn("isHearingImpaired", bare)
        self.assertNotIn("streamTitle", bare)

    def test_validate_controls(self):
        self.assertEqual(proto.validate_controls({"controls": "mpv"}),
                         ("mpv", 0.0))
        self.assertEqual(proto.validate_controls(
            {"controls": "ui", "subtitleInset": 0.18}), ("ui", 0.18))
        self.assertEqual(proto.validate_controls(
            {"controls": "ui", "subtitleInset": None}), ("ui", 0.0))
        self.assertEqual(proto.validate_controls(
            {"controls": "ui", "subtitleInset": 0}), ("ui", 0.0))
        # mpv draws nothing of the UI's: its inset is ignored.
        self.assertEqual(proto.validate_controls(
            {"controls": "mpv", "subtitleInset": 0.3}), ("mpv", 0.0))
        for args in ({}, {"controls": "UI"}, {"controls": 1},
                     {"controls": "ui", "subtitleInset": 0.51},
                     {"controls": "ui", "subtitleInset": -0.01},
                     {"controls": "ui", "subtitleInset": "0.2"},
                     {"controls": "ui", "subtitleInset": True},
                     {"controls": "ui", "subtitleInset": float("nan")}):
            with self.subTest(args=args):
                with self.assertRaises(BridgeError) as caught:
                    proto.validate_controls(args)
                self.assertEqual(caught.exception.code, "bad_args")

    def test_validate_speed_and_subtitle_delay(self):
        """1.2.0: ``set_speed`` 0.5-2, ``set_subtitle_delay``
        -30..30 s, numbers only, as floats."""
        self.assertEqual(proto.validate_speed({"speed": 1.5}), 1.5)
        self.assertEqual(proto.validate_speed({"speed": 2}), 2.0)
        self.assertIsInstance(proto.validate_speed({"speed": 1}), float)
        self.assertEqual(proto.validate_speed({"speed": 0.5}), 0.5)
        self.assertEqual(
            proto.validate_subtitle_delay({"seconds": -0.3}), -0.3)
        self.assertEqual(
            proto.validate_subtitle_delay({"seconds": 30}), 30.0)
        self.assertEqual(
            proto.validate_subtitle_delay({"seconds": 0}), 0.0)
        # 1.21: the frame rate's scale, optional
        self.assertEqual(proto.validate_subtitle_scale({}), 1.0)
        self.assertEqual(proto.validate_subtitle_scale({"scale": None}), 1.0)
        self.assertEqual(
            proto.validate_subtitle_scale({"scale": 25 / 24}), 25 / 24)
        for check, args in (
                (proto.validate_speed, {}),
                (proto.validate_speed, {"speed": 0.49}),
                (proto.validate_speed, {"speed": 2.01}),
                (proto.validate_speed, {"speed": "1.5"}),
                (proto.validate_speed, {"speed": True}),
                (proto.validate_speed, {"speed": None}),
                (proto.validate_speed, {"speed": float("nan")}),
                (proto.validate_subtitle_scale, {"scale": 0.89}),
                (proto.validate_subtitle_scale, {"scale": 1.11}),
                (proto.validate_subtitle_scale, {"scale": "1"}),
                (proto.validate_subtitle_scale, {"scale": True}),
                (proto.validate_subtitle_delay, {}),
                (proto.validate_subtitle_delay, {"seconds": 30.1}),
                (proto.validate_subtitle_delay, {"seconds": -30.1}),
                (proto.validate_subtitle_delay, {"seconds": "0.1"}),
                (proto.validate_subtitle_delay, {"seconds": False}),
                (proto.validate_subtitle_delay,
                 {"seconds": float("inf")})):
            with self.subTest(check=check.__name__, args=args):
                with self.assertRaises(BridgeError) as caught:
                    check(args)
                self.assertEqual(caught.exception.code, "bad_args")

    def test_item_payload(self):
        self.assertEqual(proto.item_payload("e1", {
            "Name": "Pilot", "Type": "Episode", "SeriesName": "Show",
            "ParentIndexNumber": 1, "IndexNumber": 2,
            "RunTimeTicks": 12_000_000_000}), {
            "itemId": "e1", "name": "Pilot", "type": "Episode",
            "seriesName": "Show", "seasonNumber": 1, "episodeNumber": 2,
            "runTimeTicks": 12_000_000_000})
        # A music video's ordinals are disc and track, not S/E.
        self.assertEqual(proto.item_payload("m1", {
            "Name": "Song", "Type": "MusicVideo", "IndexNumber": 3}),
            {"itemId": "m1", "name": "Song", "type": "MusicVideo"})


class SegmentsAndNextTest(unittest.TestCase):
    """fluentfin-mpv: the ``segments`` and ``next`` payloads (BRIDGE.md
    section 5)."""

    def test_segment_list(self):
        segments = proto.segment_list([
            ("Intro", 10.0, 70.5, "ask"),
            ("Outro", 1300, 1380, "always"),
            ("Recap", 0, 20, "off"),             # off: never listed
            ("Preview", 5, 5, "ask"),            # empty
            ("Commercial", 40, 30, "ask"),       # backwards
            ("Intro", None, 30, "ask"),          # no start
            ("Intro", 1, float("nan"), "ask"),   # no end
            (None, 1, 2, "ask"),                 # no type
            ("Intro", 1, 2, "Ask"),              # not an action
        ])
        self.assertEqual(segments, [
            {"type": "Intro", "startTicks": 100_000_000,
             "endTicks": 705_000_000, "action": "ask",
             "source": "server"},
            {"type": "Outro", "startTicks": 13_000_000_000,
             "endTicks": 13_800_000_000, "action": "always",
             "source": "server"}])
        self.assertEqual(proto.segment_list(None), [])

    def test_times_are_held_to_what_a_long_can_hold(self):
        """Reviewer: a server's segment past 2^63-1 ticks (or before 0)
        went out as it was, and the UI's ``long`` parse would throw."""
        big = 2 ** 63 - 1
        self.assertEqual(proto.segment_list([
            ("Intro", -5, 30, "ask"),
            ("Outro", 100, 1e30, "always"),
            ("Recap", 1e30, 2e30, "ask"),       # empty once held: dropped
            ("Preview", -20, -10, "ask"),       # likewise
        ]), [
            {"type": "Intro", "startTicks": 0, "endTicks": 300_000_000,
             "action": "ask", "source": "server"},
            {"type": "Outro", "startTicks": 1_000_000_000, "endTicks": big,
             "action": "always", "source": "server"}])

    def test_the_offer_is_an_ask_segment_from_its_start_to_before_its_end(self):
        segments = proto.segment_list([("Recap", 0, 20, "always"),
                                       ("Intro", 10, 70, "ask"),
                                       ("Outro", 100, 130, "ask")])
        # Overlapping an always segment: the ask one is the offer.
        # 1.6 skip: up to a tenth of a second before the end (an exact seek
        # to the end can land a frame short: OFFER_END_SLACK_TICKS)
        for position, offered in ((0, None), (9.99, None), (10, 1),
                                  (69.85, 1), (69.95, None), (70, None),
                                  (99, None), (100, 2), (129.5, 2),
                                  (130, None), (None, None)):
            with self.subTest(position=position):
                self.assertEqual(proto.offered_segment(segments, position),
                                 offered)
        self.assertIsNone(proto.offered_segment([], 5))

    def test_segments_payload(self):
        self.assertEqual(proto.segments_payload(
            "A" * 32, [], None),
            {"itemId": "a" * 32, "segments": [], "current": None})

    def test_next_payload(self):
        ids = ["a" * 32, "b" * 32, "c" * 32]
        self.assertEqual(proto.next_payload(
            ids[1], {"itemIds": ids, "index": 1}, True),
            {"itemId": ids[1], "nextItemId": ids[2],
             "previousItemId": ids[0], "autoPlay": True})
        self.assertEqual(proto.next_payload(
            ids[0], {"itemIds": ids, "index": 0}, False),
            {"itemId": ids[0], "nextItemId": ids[1], "autoPlay": False})
        # The last item: nothing to play by itself, whatever the setting.
        self.assertEqual(proto.next_payload(
            ids[2], {"itemIds": ids, "index": 2}, True),
            {"itemId": ids[2], "previousItemId": ids[1], "autoPlay": False})
        for queue in (None, {}, {"itemIds": [], "index": 0},
                      {"itemIds": ids, "index": 3},
                      {"itemIds": ids, "index": "1"}):
            with self.subTest(queue=queue):
                self.assertEqual(proto.next_payload(ids[0], queue, True),
                                 {"itemId": ids[0], "autoPlay": False})
        # 1.13 start: the rest of the queue still coming says so, with
        # what is known already
        self.assertEqual(proto.next_payload(
            ids[0], {"itemIds": ids[:1], "index": 0}, True, True),
            {"itemId": ids[0], "autoPlay": False, "queueFollows": True})
        self.assertNotIn("queueFollows", proto.next_payload(
            ids[0], {"itemIds": ids[:1], "index": 0}, True, False))


if __name__ == "__main__":
    unittest.main()
