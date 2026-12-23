"""The access token's value appears nowhere a whole bridge run writes or
shows (1.22.1).

The real bridge process, as FluentFin starts it, the real mpv, and a Jellyfin
stand-in on this machine. One run plays a direct play and one a transcode
whose address the server wrote the token into; both items have a subtitle
sidecar whose address carries it too, and a second item follows in the queue.
Then everything the run left is searched for the token's VALUE:

- every line the bridge wrote on stdout (responses and events), its stderr,
  its log file at the most detailed level (mpv's own lines among them), and
  every file in its config folder;
- what mpv holds where its own pages print from: ``filename`` and ``path``
  (the stats page's "File:" line, the classic bar's title), ``playlist``,
  and each track's title and ``external-filename`` (the stats page's track
  page, F9, the console).

The stand-in refuses a media request without the token, so "nowhere" is not
"never used": the test also asserts it was sent to the server.
"""

if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

sys.argv = [sys.argv[0]]

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
#: Hex, as Jellyfin's are.
TOKEN = "7c1e5a90b3d24f68a1c0e9d7b5f3a286"
USER = "0123456789abcdef0123456789abcdef"
ITEMS = ("a" * 32, "b" * 32)
SOURCE = "c" * 32
TICKS = 10_000_000
SRT = b"1\n00:00:00,000 --> 00:00:05,000\nbonjour\n"


class _Server:
    """A Jellyfin stand-in: enough for ``connect`` and ``play``."""

    def __init__(self, media, transcode):
        self.media, self.transcode = media, transcode
        self.asked = []         # (path with query, had the token)
        self.refused = []
        outer = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def log_message(self, *args):
                pass

            def _send(self, code, body=b"", kind="application/json",
                      extra=()):
                self.send_response(code)
                self.send_header("Content-Type", kind)
                self.send_header("Content-Length", str(len(body)))
                for name, value in extra:
                    self.send_header(name, value)
                self.end_headers()
                if self.command != "HEAD" and body:
                    try:
                        self.wfile.write(body)
                    except OSError:
                        pass

            def _route(self):
                length = int(self.headers.get("Content-Length") or 0)
                if length:
                    self.rfile.read(length)
                path = self.path.split("?", 1)[0].lower()
                has = TOKEN in self.path or TOKEN in (
                    self.headers.get("Authorization") or "")
                outer.asked.append((self.path, has))
                media = ("/stream" in path and path.startswith("/videos/")
                         ) or "/subtitles/" in path
                if media and not has:
                    outer.refused.append(path)
                    return self._send(401)
                found = re.fullmatch(
                    r"(?:/users/[0-9a-f]+)?/items/([0-9a-f]+)", path)
                if path == "/users/me":
                    body = {"Id": USER, "Name": "u", "Policy": {},
                            "Configuration": {}}
                elif found:
                    body = outer.item(found.group(1))
                elif path.endswith("/playbackinfo"):
                    body = {"MediaSources": [
                        outer.source(path.split("/")[2])],
                        "PlaySessionId": "session"}
                elif path.startswith("/mediasegments/"):
                    body = {"Items": [], "TotalRecordCount": 0,
                            "StartIndex": 0}
                elif path == "/system/endpoint":
                    body = {"IsLocal": True, "IsInNetwork": True}
                elif "/subtitles/" in path:
                    return self._send(200, SRT, "application/x-subrip")
                elif media:
                    return self._file()
                elif path.startswith("/sessions/") or "activeencodings" \
                        in path:
                    return self._send(204)
                else:
                    return self._send(404)
                self._send(200, json.dumps(body).encode())

            def _file(self):
                data = outer.media
                first, last = 0, len(data) - 1
                asked = self.headers.get("Range") or ""
                extra = [("Accept-Ranges", "bytes")]
                code = 200
                if asked.startswith("bytes="):
                    low, _, high = asked[6:].partition("-")
                    first = int(low or 0)
                    if high:
                        last = min(last, int(high))
                    code = 206
                    extra.append(("Content-Range", "bytes %d-%d/%d" % (
                        first, last, len(data))))
                self._send(code, data[first:last + 1], "video/x-matroska",
                           extra)

            do_GET = do_POST = do_HEAD = do_DELETE = _route

        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.httpd.daemon_threads = True
        self.url = "http://127.0.0.1:%d" % self.httpd.server_address[1]
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()

    def source(self, item_id):
        source = {
            "Protocol": "File", "Id": SOURCE, "Path": "/media/a.mkv",
            "Type": "Default", "Container": "mkv", "Size": len(self.media),
            "Name": "a", "IsRemote": False, "RunTimeTicks": 20 * TICKS,
            "SupportsTranscoding": True, "SupportsDirectStream": True,
            "SupportsDirectPlay": True, "IsInfiniteStream": False,
            "RequiresOpening": False, "RequiresClosing": False,
            "Bitrate": 500_000, "DefaultSubtitleStreamIndex": 1,
            "MediaStreams": [
                {"Codec": "mpeg4", "Type": "Video", "Index": 0, "Width": 160,
                 "Height": 120, "IsDefault": True, "IsExternal": False,
                 "IsInterlaced": False},
                {"Codec": "subrip", "Type": "Subtitle", "Index": 1,
                 "Language": "fre", "IsExternal": True,
                 "IsTextSubtitleStream": True, "SupportsExternalStream": True,
                 "DeliveryMethod": "External",
                 # as the server writes it: its own token in the address
                 "DeliveryUrl": "/Videos/%s/%s/Subtitles/1/0/Stream.srt"
                                "?ApiKey=%s" % (item_id, SOURCE, TOKEN)}],
            "MediaAttachments": [],
        }
        if self.transcode:
            source.update(
                SupportsDirectPlay=False, SupportsDirectStream=False,
                TranscodingSubProtocol="http", TranscodingContainer="mkv",
                TranscodingUrl="/videos/%s/stream.mkv?DeviceId=d"
                "&MediaSourceId=%s&VideoCodec=h264&ApiKey=%s&PlaySessionId=p"
                % (item_id, SOURCE, TOKEN))
        return source

    def item(self, item_id):
        return {"Name": "Film %d" % (ITEMS.index(item_id) + 1
                                     if item_id in ITEMS else 0),
                "ServerId": "d" * 32, "Id": item_id, "Type": "Movie",
                "MediaType": "Video", "IsFolder": False,
                "RunTimeTicks": 20 * TICKS, "Path": "/media/a.mkv",
                "Container": "mkv",
                "UserData": {"PlaybackPositionTicks": 0, "Played": False},
                "MediaSources": [self.source(item_id)],
                "MediaStreams": self.source(item_id)["MediaStreams"],
                "Chapters": []}

    def close(self):
        self.httpd.shutdown()
        self.httpd.server_close()


class _Bridge:
    def __init__(self, folder):
        self.config = os.path.join(folder, "config")
        os.makedirs(self.config)
        with open(os.path.join(self.config, "mpv.conf"), "w",
                  encoding="utf-8") as handle:
            handle.write("ao=null\n")
        with open(os.path.join(self.config, "conf.json"), "w",
                  encoding="utf-8") as handle:
            json.dump({"mpv_log_level": "debug"}, handle)
        self.log = os.path.join(folder, "bridge.log")
        self.err_path = os.path.join(folder, "stderr.txt")
        self.err = open(self.err_path, "wb")
        self.proc = subprocess.Popen(
            [sys.executable, "-E", "-s", "-m", "jellyfin_mpv_shim.bridge",
             "--config-dir", self.config, "--log-file", self.log],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=self.err,
            cwd=ROOT)
        self.lines, self.messages = [], []
        self.cond = threading.Condition()
        self.ids = 0
        self.reader = threading.Thread(target=self._read, daemon=True)
        self.reader.start()

    def _read(self):
        for raw in self.proc.stdout:
            with self.cond:
                self.lines.append(raw)
                try:
                    self.messages.append(json.loads(raw.decode("utf-8")))
                except ValueError:
                    pass
                self.cond.notify_all()
        with self.cond:
            self.cond.notify_all()

    def wait(self, test, timeout, since=0):
        deadline = time.monotonic() + timeout
        with self.cond:
            while True:
                for message in self.messages[since:]:
                    if test(message):
                        return message
                left = deadline - time.monotonic()
                if left <= 0 or (self.proc.poll() is not None
                                 and not self.reader.is_alive()):
                    return None
                self.cond.wait(min(left, 0.2))

    def request(self, cmd, args=None, timeout=60):
        self.ids += 1
        ident = self.ids
        message = {"id": ident, "cmd": cmd}
        if args is not None:
            message["args"] = args
        self.proc.stdin.write((json.dumps(message) + "\n").encode())
        self.proc.stdin.flush()
        return self.wait(lambda m: m.get("id") == ident, timeout)

    def playing(self, item_id, since):
        return self.wait(
            lambda m: m.get("event") == "state"
            and (m.get("data") or {}).get("state") == "playing"
            and ((m.get("data") or {}).get("itemId") or "").replace(
                "-", "") == item_id, 60, since)

    def close(self):
        if self.proc.poll() is None:
            self.proc.kill()
        try:
            self.proc.wait(20)
        except subprocess.TimeoutExpired:
            pass
        self.reader.join(5)
        self.err.close()


def _pipes():
    try:
        return set(os.listdir("\\\\.\\pipe\\"))
    except OSError:
        return set()


class _Mpv:
    """A second connection to the run's mpv, to read what it holds: of the
    pipes that appeared with the run, the one whose mpv plays from
    ``server`` (another run on this machine may have started an mpv too)."""

    def __init__(self, names, server):
        self.handle = None
        for name in names:
            try:
                self.handle = open("\\\\.\\pipe\\" + name, "r+b", buffering=0)
            except OSError:
                continue
            if str(self.get("path") or "").startswith(server):
                return
            self.handle.close()
            self.handle = None

    def get(self, name):
        self.handle.write((json.dumps(
            {"command": ["get_property", name], "request_id": 9}) + "\n"
        ).encode())
        data = b""
        deadline = time.monotonic() + 5
        while time.monotonic() < deadline:
            data += self.handle.read(65536)
            for line in data.split(b"\n"):
                try:
                    message = json.loads(line)
                except ValueError:
                    continue
                if message.get("request_id") == 9:
                    return message.get("data")
        return None


@unittest.skipUnless(sys.platform == "win32", "reads mpv over its named pipe")
class TokenNowhereTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        mpv = shutil.which("mpv")
        if mpv is None:
            raise unittest.SkipTest("mpv is not on PATH")
        cls.folder = tempfile.mkdtemp(prefix="token-nowhere-")
        cls.addClassCleanup(shutil.rmtree, cls.folder, True)
        clip = os.path.join(cls.folder, "clip.mkv")
        subprocess.run(
            [mpv, "--no-config", "--no-terminal",
             "av://lavfi:testsrc=duration=20:size=160x120:rate=10",
             "--o=" + clip, "--of=matroska", "--ovc=mpeg4", "--oac=no",
             "--audio=no"], stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            timeout=180, check=False)
        try:
            with open(clip, "rb") as handle:
                cls.media = handle.read()
        except OSError:
            cls.media = b""
        if len(cls.media) < 1000:
            raise unittest.SkipTest("this mpv could not make the clip")

    def run_once(self, transcode):
        folder = tempfile.mkdtemp(dir=self.folder)
        server = _Server(self.media, transcode)
        self.addCleanup(server.close)
        before = _pipes()
        bridge = _Bridge(folder)
        self.addCleanup(bridge.close)
        held = {}
        self.assertIsNotNone(
            bridge.wait(lambda m: m.get("event") == "hello", 60))
        answer = bridge.request("connect", {
            "protocol": 1,
            "server": {"url": server.url, "id": "d" * 32, "name": "s"},
            "user": {"id": USER, "name": "u"},
            "accessToken": TOKEN,
            "device": {"id": "a-device", "name": "A PC"},
            "client": {"name": "FluentFin", "version": "0.0.1"},
            "window": {"mode": "standalone"}}, 120)
        self.assertTrue(answer and answer.get("ok"), "connect")
        self.assertTrue((bridge.request("set_controls", {"controls": "mpv"})
                         or {}).get("ok"))
        mpv = None
        for step, item in enumerate(ITEMS):
            mark = len(bridge.messages)
            if step == 0:
                answer = bridge.request("play", {
                    "itemIds": list(ITEMS), "startIndex": 0,
                    "subtitleStreamIndex": 1})
            else:
                answer = bridge.request("next")
            self.assertTrue(answer and answer.get("ok"), "item %d" % step)
            self.assertIsNotNone(bridge.playing(item, mark),
                                 "item %d plays" % step)
            if mpv is None:
                mpv = _Mpv(sorted(p for p in _pipes() - before
                                  if "mpv" in p.lower()), server.url)
                self.assertIsNotNone(mpv.handle,
                                     "the run's mpv answers on its pipe")
                self.addCleanup(mpv.handle.close)
            deadline = time.monotonic() + 15
            tracks = []
            while time.monotonic() < deadline:
                tracks = mpv.get("track-list") or []
                if any(t.get("external") and t.get("selected")
                       for t in tracks):
                    break
                time.sleep(0.1)
            self.assertTrue(any(t.get("external") and t.get("selected")
                                for t in tracks),
                            "item %d: the sidecar is loaded and shown" % step)
            if step == 0:
                # mpv's console would name an address that failed to open
                levels = mpv.get("msg-level") or {}
                self.assertEqual(("no", "no"), (levels.get("stream"),
                                                levels.get("ytdl_hook")))
                # 1.23: and no address is handed to yt-dlp. The player was
                # made without the hook, and is told to leave every address
                # alone as well (what an mpv it did not start relies on).
                self.assertIs(False, mpv.get("ytdl"))
                self.assertEqual(".", (mpv.get("script-opts") or {}).get(
                    "ytdl_hook-exclude"))
                # a seek still lands: the name is not what mpv reads from
                self.assertTrue((bridge.request(
                    "seek", {"positionTicks": 10 * 10_000_000})
                    or {}).get("ok"), "seek")
                deadline = time.monotonic() + 20
                at = None
                while time.monotonic() < deadline:
                    at = mpv.get("time-pos")
                    if isinstance(at, (int, float)) and 9 <= at <= 19:
                        break
                    time.sleep(0.1)
                self.assertTrue(isinstance(at, (int, float))
                                and 9 <= at <= 19, "the seek landed")
            for name in ("filename", "path", "playlist", "track-list",
                         "media-title", "filename/no-ext"):
                held["%d %s" % (step, name)] = json.dumps(mpv.get(name))
            # the stats page reads these; it is open while the next loads
            bridge.request("get_state")
        self.assertTrue((bridge.request("shutdown") or {}).get("ok"))
        bridge.proc.wait(60)
        bridge.close()
        return server, bridge, held

    def check(self, transcode):
        server, bridge, held = self.run_once(transcode)
        value = TOKEN.encode()
        # the token was in play: the server got it on the media requests
        media = [path for path, has in server.asked
                 if has and "/videos/" in path.lower()]
        self.assertTrue([p for p in media if "/stream" in p.lower()],
                        "the stream was asked with the token")
        self.assertTrue([p for p in media if "/subtitles/" in p.lower()],
                        "the sidecar was asked with the token")
        self.assertEqual([], server.refused)
        self.assertGreater(len(bridge.lines), 10)
        for index, line in enumerate(bridge.lines):
            self.assertNotIn(value, line, "stdout line %d" % index)
        for label, path in (("the log", bridge.log),
                            ("stderr", bridge.err_path)):
            with open(path, "rb") as handle:
                data = handle.read()
            self.assertGreater(len(data), 1000, label)
            self.assertEqual(0, data.count(value), label)
        with open(bridge.log, "rb") as handle:
            self.assertIn(b"mpv:", handle.read(),
                          "mpv's own lines are in the log")
        for root, _dirs, names in os.walk(bridge.config):
            for name in names:
                with open(os.path.join(root, name), "rb") as handle:
                    self.assertNotIn(value, handle.read(),
                                     "a file in the config folder: " + name)
        # the fetched sidecars went with the playback: none is left on disk
        sidecars = os.path.join(bridge.config, "sidecars")
        self.assertTrue(os.path.isdir(sidecars), "sidecars were fetched")
        self.assertEqual([], os.listdir(sidecars))
        for label, text in held.items():
            self.assertNotIn(TOKEN, text, "mpv's " + label)
        self.assertEqual(6 * len(ITEMS), len(held))

    def test_a_direct_play(self):
        self.check(transcode=False)

    def test_a_transcode(self):
        self.check(transcode=True)


if __name__ == "__main__":
    unittest.main()
