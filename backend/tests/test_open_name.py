"""The access token is not in what mpv holds as a file's name (1.22.1).

mpv's own pages print ``filename`` (the stats page's "File:" line, the
classic bar's title on a right-click) and a track's ``external-filename``
and title (the stats page's track page, F9, the console). With mpv's own
controls a person could read the token there on a transcode, and on any item
with a subtitle sidecar (seen on screen, 2026-12-22). `open_name` keeps it
out of all of them: the file is loaded by a name without the token and a
hook hands mpv the address; a sidecar is fetched by the backend.

The first half is pure. `MpvNameTest` runs the real mpv with the real script
and no window, against two listeners on this machine.
"""

if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

sys.argv = [sys.argv[0]]

from jellyfin_mpv_shim import open_name  # noqa: E402

TOKEN = "0123456789abcdef0123456789abcdef"
BASE = "http://server.invalid:8096/Videos/i1/"


class _Listener:
    """A loopback listener that records every request. ``routes`` maps a
    path (no query) to ``("redirect", address)`` or ``("bytes", data,
    content type)``. With ``require`` set, a request that carries none of
    those values in its address or a header is answered 401.

    ``("held", data, content type)`` answers nothing until `release` (a
    server still extracting the track); ``("slow", ...)`` sends the headers
    and half the bytes, then waits the same way. `waiting` is set once such
    a request is parked."""

    def __init__(self):
        self.release = threading.Event()
        self.waiting = threading.Event()
        self.seen = []          # (path, {header: value})
        self.served = []
        self.refused = []
        self.require = ()
        self.routes = {}
        outer = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def _plain(self, code, location=None):
                self.send_response(code)
                if location:
                    self.send_header("Location", location)
                self.send_header("Content-Length", "0")
                self.end_headers()

            def _answer(self):
                outer.seen.append((self.path, dict(self.headers.items())))
                route = outer.routes.get(self.path.split("?", 1)[0])
                if outer.require and not any(
                        value in self.path or any(
                            value in held for held in self.headers.values())
                        for value in outer.require):
                    outer.refused.append(self.path)
                    return self._plain(401)
                if route is None:
                    return self._plain(404)
                if route[0] == "redirect":
                    return self._plain(302, route[1])
                if route[0] == "held":
                    outer.waiting.set()
                    outer.release.wait(60)
                data = route[1]
                first, last = 0, len(data) - 1
                asked = self.headers.get("Range") or ""
                if asked.startswith("bytes="):
                    low, _, high = asked[6:].partition("-")
                    first = int(low or 0)
                    if high:
                        last = min(last, int(high))
                    self.send_response(206)
                    self.send_header("Content-Range", "bytes %d-%d/%d" % (
                        first, last, len(data)))
                else:
                    self.send_response(200)
                self.send_header("Accept-Ranges", "bytes")
                self.send_header("Content-Type", route[2])
                self.send_header("Content-Length", str(last - first + 1))
                self.end_headers()
                outer.served.append(self.path)
                if self.command != "HEAD":
                    try:
                        body = data[first:last + 1]
                        if route[0] == "slow":
                            self.wfile.write(body[:len(body) // 2])
                            self.wfile.flush()
                            body = body[len(body) // 2:]
                            outer.waiting.set()
                            outer.release.wait(60)
                        self.wfile.write(body)
                    except OSError:
                        pass    # mpv closes a connection it is done with

            do_GET = do_HEAD = _answer

            def log_message(self, *args):
                pass

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.server.daemon_threads = True
        # a client that hangs up (a canceled fetch) is not this run's news
        self.server.handle_error = lambda *args: None
        self.port = self.server.server_address[1]
        self.thread = threading.Thread(
            target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def close(self):
        self.release.set()
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)


def _sidecar_threads():
    return sorted(t.name for t in threading.enumerate()
                  if t.name.startswith("sidecar-"))


def _until(test, seconds=10.0):
    """Poll ``test`` (0.02 s apart) for ``seconds`` at most."""
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        if test():
            return True
        time.sleep(0.02)
    return bool(test())


def _playlist(first, second):
    return ("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:1\n"
            "#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n"
            "#EXTINF:1.0,\n%s\n#EXT-X-DISCONTINUITY\n#EXTINF:1.0,\n%s\n"
            "#EXT-X-ENDLIST\n" % (first, second)).encode()


class ShownNameTest(unittest.TestCase):
    def test_the_token_parameter_goes_and_nothing_else_changes(self):
        cases = [
            ("stream?static=true&MediaSourceId=s1&ApiKey=" + TOKEN,
             "stream?static=true&MediaSourceId=s1"),
            ("master.m3u8?api_key=" + TOKEN + "&VideoCodec=h264&a=b%20c",
             "master.m3u8?VideoCodec=h264&a=b%20c"),
            ("stream.mkv?DeviceId=d&APIKEY=" + TOKEN + "&Tag=x+y",
             "stream.mkv?DeviceId=d&Tag=x+y"),
            ("Stream.srt?ApiKey=" + TOKEN, "Stream.srt"),
            ("Stream.srt?Api%4Bey=" + TOKEN, "Stream.srt"),
            ("stream?a=1&ApiKey=" + TOKEN + "#t=5", "stream?a=1#t=5"),
            ("stream?ApiKey=" + TOKEN + "&api_key=" + TOKEN, "stream"),
        ]
        for given, wanted in cases:
            with self.subTest(given=given.replace(TOKEN, "<token>")):
                name = open_name.shown_name(BASE + given)
                self.assertEqual(BASE + wanted, name)
                self.assertNotIn(TOKEN, name)
                self.assertTrue(open_name.carries_token(BASE + given))

    def test_an_address_without_one_is_itself(self):
        for url in (BASE + "stream?static=true&MediaSourceId=s1",
                    BASE + "stream", BASE + "stream?apikeys=1&myApiKey=2",
                    "C:/films/a film.mkv", "/films/a?ApiKey=" + TOKEN,
                    "smb://host/a.mkv?ApiKey=" + TOKEN, "", None,
                    BASE + "stream?stage=1&first=2&best=3&mytoken=4"):
            with self.subTest(url=url):
                self.assertEqual(url, open_name.shown_name(url))
                self.assertFalse(open_name.carries_token(url))

    def test_a_silo_signed_reference_is_not_in_the_name(self):
        """1.23: ``st`` is not the sign-in token, but it opens the stream,
        and mpv's pages print the name."""
        silo = "http://server.invalid/api/v2/stream/s1"
        cases = [
            (silo + "?st=" + TOKEN, silo),
            (silo + "/master.m3u8?profile=p1&st=" + TOKEN + "&v=2",
             silo + "/master.m3u8?profile=p1&v=2"),
            (silo + "?ST=" + TOKEN + "#t=5", silo + "#t=5"),
            (silo + "?exp=9&sig=" + TOKEN + "&Signature=" + TOKEN,
             silo + "?exp=9"),
        ]
        for given, wanted in cases:
            with self.subTest(given=given.replace(TOKEN, "<signed>")):
                self.assertEqual(wanted, open_name.shown_name(given))
                # a sidecar with only a signed reference stays mpv's to
                # fetch: the backend asks a Silo server nothing
                self.assertFalse(open_name.carries_token(given))

    def test_every_spelling_of_a_credential_goes(self):
        for key in ("api_key", "ApiKey", "access_token", "AccessToken",
                    "X-Emby-Token", "x-mediabrowser-token", "token", "Token",
                    "X-Emby-Authorization", "refresh_token",
                    "X-Profile-Token", "st", "sig", "signature",
                    "PlaySessionId", "playsessionid"):
            with self.subTest(key=key):
                url = BASE + "stream?a=1&%s=%s&b=2" % (key, TOKEN)
                self.assertEqual(BASE + "stream?a=1&b=2",
                                 open_name.shown_name(url))
        for key in sorted(open_name.TOKEN_KEYS):
            self.assertTrue(open_name.carries_token(
                BASE + "Stream.srt?%s=%s" % (key, TOKEN)), key)

    def test_a_plain_name_and_a_title_never_hold_an_address(self):
        """1.23: what mpv is told to show when it has no title of its own.
        Without one it shows the file's name, which is the whole address
        whenever the hook is not behind the load."""
        url = BASE + "stream.mkv?static=true&ApiKey=" + TOKEN
        plain = open_name.plain_name
        self.assertEqual("stream.mkv", plain(url))
        self.assertEqual("a film.mkv", plain(
            "https://user:%s@h.invalid/x/a%%20film.mkv?st=%s#%s"
            % (TOKEN, TOKEN, TOKEN)))
        self.assertEqual("h.invalid", plain("http://h.invalid/?st=" + TOKEN))
        self.assertEqual("h.invalid", plain("http://h.invalid"))
        for other in ("C:/films/a film.mkv", "av://lavfi:testsrc", "", None):
            self.assertEqual(other, plain(other))
        title = open_name.title
        self.assertEqual("Film 1", title("Film 1", url))
        self.assertEqual("Re://Zero", title("Re://Zero", url))
        for missing in (None, "", "   ", url, BASE + "x?st=" + TOKEN):
            with self.subTest(missing=str(missing).replace(TOKEN, "<t>")):
                got = title(missing, url)
                self.assertEqual("stream.mkv", got)
                self.assertNotIn(TOKEN, got)

    def test_same_file(self):
        same = open_name.same_file
        self.assertTrue(same("http://a/b.srt", "http://a/b.srt"))
        self.assertFalse(same("http://a/b.srt", "http://a/B.srt"))
        self.assertFalse(same(None, "x.srt"))
        self.assertTrue(same(os.path.join("d", "sub", "x.srt"),
                             "d/sub/x.srt"))
        self.assertFalse(same("d/sub/x.srt", "d/sub/y.srt"))


ATTACHED = [("load-script", "open_name.lua")]


class _Player:
    """Records commands; ``acks`` decides what the script would answer."""

    def __init__(self, script=True, answers=True):
        self.commands = []
        self.script, self.answers = script, answers
        self.ack = None

    def command(self, *args):
        self.commands.append(args)
        if args[0] == "script-message-to":
            if not self.script:
                raise RuntimeError("no such client")
            if self.answers:
                self.ack = args[3]


class LoadNameTest(unittest.TestCase):
    URL = BASE + "stream?static=true&ApiKey=" + TOKEN
    NAME = BASE + "stream?static=true"

    def names(self, player, attach=True):
        names = open_name.OpenName()
        if attach:
            self.assertTrue(names.attach(player, "open_name.lua"))
        return names

    def test_the_name_is_loaded_once_the_script_holds_the_address(self):
        player = _Player()
        names = self.names(player)
        got = names.load_name(player, self.URL, lambda: player.ack)
        self.assertEqual(self.NAME, got)
        sent = [c for c in player.commands if c[0] == "script-message-to"]
        self.assertEqual(1, len(sent))
        self.assertEqual(("script-message-to", "open_name", "open-name"),
                         sent[0][:3])
        self.assertEqual((self.NAME, self.URL), sent[0][4:])

    def test_every_way_the_script_can_be_missing_loads_the_address(self):
        """Playback never depends on the hook: without it the load is
        today's."""
        silent = _Player(answers=False)
        gone = _Player(script=False)
        other = _Player()

        def raising():
            raise RuntimeError("no user-data on this mpv")

        cases = {
            "never attached": (lambda: self.names(other, attach=False),
                               other, lambda: other.ack),
            "the script does not answer": (lambda: self.names(silent),
                                           silent, lambda: silent.ack),
            "mpv has no such script": (lambda: self.names(gone), gone,
                                       lambda: gone.ack),
            "the property cannot be read": (lambda: self.names(silent),
                                            silent, raising),
            "another mpv than the one attached": (
                lambda: self.names(_Player()), other, lambda: other.ack),
        }
        for label, (make, player, read) in cases.items():
            with self.subTest(label):
                started = time.monotonic()
                got = make().load_name(player, self.URL, read, wait=0.05)
                self.assertEqual(self.URL, got)
                self.assertLess(time.monotonic() - started, 2.0)

    def test_a_script_that_answered_before_gets_the_name_however_late(self):
        """1.23: a late answer is not a missing script. mpv hands a script
        its messages and hooks in order, so one that is running holds the
        address before the load's hook (`MpvNameTest` runs it). Before
        this, 500 ms without an answer put the address in mpv's name."""
        player = _Player()
        names = self.names(player)
        self.assertEqual(self.NAME, names.load_name(
            player, self.URL, lambda: player.ack))
        player.answers = False
        second = self.URL + "&n=2"
        self.assertEqual(self.NAME + "&n=2", names.load_name(
            player, second, lambda: player.ack, wait=0.05))
        self.assertEqual((self.NAME + "&n=2", second),
                         player.commands[-1][4:], "the script was told")
        # a new mpv's script has answered nothing yet
        again = _Player(answers=False)
        self.assertTrue(names.attach(again, "open_name.lua"))
        self.assertEqual(second, names.load_name(
            again, second, lambda: again.ack, wait=0.05))
        # and a script that is gone is not trusted on its past
        player = _Player()
        names = self.names(player)
        names.load_name(player, self.URL, lambda: player.ack)
        player.script = False
        self.assertEqual(second, names.load_name(
            player, second, lambda: player.ack, wait=0.05))
        player.script, player.answers = True, False
        self.assertEqual(second, names.load_name(
            player, second, lambda: player.ack, wait=0.05))

    def test_no_address_is_handed_to_yt_dlp(self):
        player = _Player()
        self.assertTrue(open_name.no_ytdl(player))
        self.assertEqual([("change-list", "script-opts", "append",
                           "ytdl_hook-exclude=.")], player.commands)

        class Refusing(_Player):
            def command(self, *args):
                raise RuntimeError("no such option")

        self.assertFalse(open_name.no_ytdl(Refusing()))

    def test_the_player_is_made_without_yt_dlp(self):
        """``ytdl=no`` at construction, on either backend and whatever the
        controls: the hook is loaded as mpv starts, or never."""
        from jellyfin_mpv_shim import mpv_options

        for style in ("mpv", "mpvtk", "default"):
            for ext_mpv in (True, False):
                with self.subTest(style=style, ext_mpv=ext_mpv):
                    built = mpv_options.build_mpv_options(
                        style, [], ext_mpv, False)
                    self.assertIs(False, built.get("ytdl"))

    def test_a_refused_script_is_not_attached(self):
        class Refusing(_Player):
            def command(self, *args):
                if args[0] == "load-script":
                    raise RuntimeError("no Lua")
                super().command(*args)

        player = Refusing()
        names = open_name.OpenName()
        self.assertFalse(names.attach(player, "open_name.lua"))
        self.assertEqual(self.URL, names.load_name(
            player, self.URL, lambda: player.ack, wait=0.05))
        self.assertEqual([], player.commands)

    def test_an_address_without_a_token_is_not_sent_anywhere(self):
        player = _Player()
        names = self.names(player)
        self.assertEqual(self.NAME, names.load_name(
            player, self.NAME, lambda: player.ack))
        self.assertEqual(ATTACHED, player.commands)

    def test_the_quiet_keeps_the_rest_of_msg_level(self):
        """mpv's console shows its ``stream`` module's "Failed to open
        <address>." (`MpvNameTest` measures it)."""
        wrote = []
        self.assertTrue(open_name.quiet(lambda: {"all": "warn"},
                                        wrote.append))
        self.assertEqual([{"all": "warn", "stream": "no",
                           "ytdl_hook": "no"}], wrote)
        self.assertTrue(open_name.quiet(lambda: None, wrote.append))
        self.assertEqual({"stream": "no", "ytdl_hook": "no"}, wrote[-1])

    def test_a_refused_quiet_is_not_an_error(self):
        def refuse(_levels):
            raise RuntimeError("no such option")

        self.assertFalse(open_name.quiet(dict, refuse))

    def test_the_player_loads_the_name(self):
        """`PlayerManager._load_url`, the one place a stream is loaded."""
        from jellyfin_mpv_shim import player as player_mod

        class Mpv(_Player):
            played = None

            def play(self, url):
                self.played = url

        pm = player_mod.PlayerManager.__new__(player_mod.PlayerManager)
        pm._player = Mpv()
        pm._loadfile_index = None
        pm._names().attach(pm._player, "open_name.lua")
        pm._read_open_ack = lambda: pm._player.ack
        pm._load_url(self.URL, {})
        self.assertEqual(self.NAME, pm._player.played)

    def start(self, title, script):
        """`PlayerManager._play_media` up to its load wait, against an mpv
        whose ``media-title`` is its forced title, else the address it was
        given (a stream has no title tag). Answers every title it showed
        from the moment it had the file, and what it was given."""
        from unittest import mock

        from jellyfin_mpv_shim import player as player_mod

        class Reached(Exception):
            pass

        class Mpv(_Player):
            def __init__(self, **kwargs):
                object.__setattr__(self, "seen", [])
                object.__setattr__(self, "url", None)
                object.__setattr__(self, "force_media_title", "")
                super().__init__(**kwargs)

            def __setattr__(self, name, value):
                object.__setattr__(self, name, value)
                if self.url is not None and name == "force_media_title":
                    self.seen.append(self.force_media_title or self.url)

            def play(self, url):
                object.__setattr__(self, "url", url)
                self.seen.append(self.force_media_title or url)

        class Video:
            is_photo = False
            client = None
            item = {"Id": "a" * 32, "Type": "Movie", "MediaType": "Video"}
            media_source = {"Path": "/media/a.mkv", "MediaStreams": []}

            def get_proper_title(self):
                return title

        pm = player_mod.PlayerManager.__new__(player_mod.PlayerManager)
        pm._player = Mpv(script=script, answers=script)
        pm._lock = threading.RLock()
        pm._video = None
        pm.menu = mock.Mock()
        pm.trickplay = None
        pm.repeat_mode = "off"
        pm.fullscreen_disable = True
        pm._aspect_override = None
        pm._deinterlace_override = None
        pm._load_generation = 0
        pm._load_failed = threading.Event()
        pm._load_completed = threading.Event()
        pm._load_cancelled = False
        pm._failed_playback = None
        pm._loadfile_index = None
        pm._names().attach(pm._player, "open_name.lua")
        pm._read_open_ack = lambda: pm._player.ack
        for name in ("_ensure_mpv", "resume_colorspace_hint",
                     "_apply_render_presets", "_notify_load_start",
                     "_sync_window_geometry"):
            setattr(pm, name, lambda *args: None)
        with mock.patch.object(player_mod, "wait_property",
                               side_effect=Reached()), \
                self.assertRaises(Reached):
            pm._play_media(Video(), self.URL, 0)
        return pm._player.url, pm._player.seen

    def test_without_the_hook_the_title_is_still_never_the_address(self):
        """1.23, the fallback: no hook behind the load, so mpv holds the
        address, and it showed it as the title whenever the item gave none
        (``media-title`` is the file's name then). A plain name instead."""
        for title, shown in (("Film 1", "Film 1"), ("", "stream"),
                             (None, "stream"), (self.URL, "stream")):
            with self.subTest(title=str(title).replace(TOKEN, "<token>")):
                given, seen = self.start(title, script=False)
                self.assertEqual(self.URL, given, "the fallback: the address")
                self.assertEqual([shown], sorted(set(seen)))
        # and with the hook, the same title over the name
        given, seen = self.start("", script=True)
        self.assertEqual(self.NAME, given)
        self.assertEqual(["stream"], sorted(set(seen)))

    def test_the_dev_load_shows_no_address_either(self):
        import inspect

        from jellyfin_mpv_shim import bridge

        dev = inspect.getsource(bridge.Bridge.cmd_play_file)
        self.assertIn("force_media_title = open_name.title(title, url)", dev)
        self.assertNotIn("title or url", dev)


class SidecarTest(unittest.TestCase):
    def setUp(self):
        self.other = _Listener()
        self.addCleanup(self.other.close)
        self.server = _Listener()
        self.addCleanup(self.server.close)
        self.server.require = (TOKEN,)
        self.folder = tempfile.mkdtemp(prefix="open-name-")
        self.addCleanup(shutil.rmtree, self.folder, True)
        self.names = open_name.OpenName()
        self.names.folder(self.folder)
        self.url = ("http://localhost:%d/Videos/i1/s1/Subtitles/2/0/"
                    "Stream.srt?ApiKey=%s" % (self.server.port, TOKEN))

    def test_the_file_has_a_name_that_says_nothing(self):
        path = self.names.sidecar_path(self.url, 2)
        self.assertTrue(path.endswith("/sidecars/subtitle-0-2.srt"), path)
        # the next play's sidecar of the same index is another file
        self.assertTrue(self.names.sidecar_path(self.url, 2, 7).endswith(
            "/sidecars/subtitle-7-2.srt"))
        self.assertNotIn(TOKEN, path)
        odd = self.names.sidecar_path(
            "http://h/Stream.%s?ApiKey=x" % ("a" * 30), 3)
        self.assertTrue(odd.endswith("subtitle-0-3.srt"), odd)
        # each start empties it
        with open(path, "w", encoding="utf-8") as handle:
            handle.write("old")
        self.names.folder(self.folder)
        self.assertFalse(os.path.exists(path))

    def test_fetched_from_the_server_with_its_token(self):
        self.server.routes["/Videos/i1/s1/Subtitles/2/0/Stream.srt"] = (
            "bytes", b"1\n00:00:00,000 --> 00:00:01,000\nhi\n",
            "application/x-subrip")
        path = self.names.sidecar_path(self.url, 2)
        open_name.fetch_sidecar(self.url, path)
        with open(path, "rb") as handle:
            self.assertIn(b"hi", handle.read())
        self.assertEqual([], self.server.refused)

    def test_a_redirect_to_another_host_gets_no_token(self):
        self.server.routes["/Videos/i1/s1/Subtitles/2/0/Stream.srt"] = (
            "redirect", "http://127.0.0.1:%d/store/a.srt" % self.other.port)
        self.other.routes["/store/a.srt"] = (
            "bytes", b"1\n00:00:00,000 --> 00:00:01,000\nhi\n",
            "application/x-subrip")
        path = self.names.sidecar_path(self.url, 2)
        open_name.fetch_sidecar(self.url, path)
        self.assertTrue(os.path.getsize(path) > 10)
        self.assertTrue(self.other.seen, "the redirect was followed")
        for seen_path, headers in self.other.seen:
            self.assertNotIn(TOKEN, seen_path)
            self.assertNotIn(TOKEN, json.dumps(headers))
            self.assertFalse(
                {name.lower() for name in headers}
                & {"authorization", "referer", "cookie"})

    def test_a_refusal_raises_and_leaves_no_file(self):
        url = self.url.replace(TOKEN, "wrong")
        path = self.names.sidecar_path(url, 2)
        with self.assertRaises(Exception):
            open_name.fetch_sidecar(url, path)
        self.assertFalse(os.path.exists(path))


SRT = b"1\n00:00:00,000 --> 00:00:01,000\nhi\n" * 400
ROUTE = "/Videos/i1/s1/Subtitles/2/0/Stream.srt"


class StoppedFetchTest(unittest.TestCase):
    """A fetch that playback no longer wants is ended, not left to the
    server's pace (600 s of silence per read), and its file goes with it."""

    def setUp(self):
        self.server = _Listener()
        self.addCleanup(self.server.close)
        self.folder = tempfile.mkdtemp(prefix="open-name-")
        self.addCleanup(shutil.rmtree, self.folder, True)
        self.names = open_name.OpenName()
        self.sidecars = self.names.folder(self.folder)
        self.addCleanup(self.names.stop, 5)
        self.url = "http://localhost:%d%s?ApiKey=%s" % (
            self.server.port, ROUTE, TOKEN)
        self.done = []

    def start(self, kind, **more):
        self.server.routes[ROUTE] = (kind, SRT, "application/x-subrip")
        path = self.names.sidecar_path(self.url, 2, 1)
        self.names.fetch(self.url, path, self.done.append, index=2, **more)
        return path

    def nothing_is_left(self):
        self.assertTrue(_until(lambda: not _sidecar_threads()),
                        "still running: %s" % _sidecar_threads())
        self.assertEqual([], os.listdir(self.sidecars))
        self.assertEqual(0, self.names.in_flight())

    def test_a_stop_ends_a_fetch_the_server_has_not_answered(self):
        self.start("held")
        self.assertTrue(self.server.waiting.wait(10))
        started = time.monotonic()
        self.assertTrue(self.names.stop(wait=10), "the thread ended")
        self.assertLess(time.monotonic() - started, 5)
        self.assertEqual(["Canceled"], self.done)
        self.nothing_is_left()

    def test_a_stop_in_the_middle_of_the_file_leaves_no_part_of_it(self):
        path = self.start("slow")
        self.assertTrue(self.server.waiting.wait(10))
        self.assertTrue(_until(lambda: os.path.exists(path + ".part")),
                        "the first half is on disk")
        self.assertTrue(self.names.stop(wait=10))
        self.assertEqual(["Canceled"], self.done)
        self.nothing_is_left()

    def test_a_stop_deletes_what_was_already_fetched(self):
        path = self.start("bytes")
        self.assertTrue(_until(lambda: self.done == [None]))
        self.assertTrue(os.path.getsize(path) == len(SRT))
        self.assertTrue(self.names.stop())
        self.nothing_is_left()

    def test_the_whole_fetch_has_a_time_limit(self):
        self.assertLessEqual(open_name.SIDECAR_TOTAL, 1800)
        self.start("slow", total=0.5)
        self.assertTrue(_until(lambda: self.done == ["Canceled"]),
                        "given up by itself: %r" % self.done)
        self.nothing_is_left()

    def test_a_fetch_that_was_not_stopped_is_whole(self):
        path = self.start("bytes")
        self.assertTrue(_until(lambda: self.done == [None]))
        with open(path, "rb") as handle:
            self.assertEqual(SRT, handle.read())
        self.assertTrue(_until(lambda: not _sidecar_threads()))


class _SubMpv:
    """What a sidecar's add touches. It records who called, and whether the
    player's lock was held."""

    def __init__(self, lock):
        self.lock = lock
        self.adds = []      # (path, thread name, lock held, callback)
        self.track_list = []
        self.sub = None

    def command_async(self, name, *args, callback=None):
        assert name == "sub-add", name
        self.adds.append((args[0], threading.current_thread().name,
                          self.lock._is_owned(), callback))


class PlayerSidecarTest(unittest.TestCase):
    """`PlayerManager._fetch_sidecar`: the fetch can outlive everything it
    was started for. A probe showed a command to an mpv that has shut down
    is an access violation every time, so the fetch's thread never talks to
    mpv; the add is the action thread's, after it has looked."""

    def setUp(self):
        from jellyfin_mpv_shim import player as player_mod
        from jellyfin_mpv_shim.media import Video

        self.server = _Listener()
        self.addCleanup(self.server.close)
        self.folder = tempfile.mkdtemp(prefix="open-name-")
        self.addCleanup(shutil.rmtree, self.folder, True)
        names = open_name.OpenName()
        self.sidecars = names.folder(self.folder)
        pm = player_mod.PlayerManager.__new__(player_mod.PlayerManager)
        pm._lock = threading.RLock()
        pm._player = self.mpv = _SubMpv(pm._lock)
        pm._mpv_alive = True
        pm._stop_owed = False
        pm.external_subtitles = {}
        pm._pending_subs = {}
        pm._play_epoch = pm._sidecar_epoch = 4
        pm._open_names = names
        self.queued = []
        # The action thread, held still: a task runs when the test drains.
        pm.put_task = lambda func, *args: self.queued.append((func, args))
        self.pm = pm
        self.addCleanup(self.server.release.set)
        video = Video.__new__(Video)
        video.sid, video.secondary_sid = 2, None
        video.subtitle_seq = {}
        video.subtitle_url = {
            index: "http://localhost:%d/Videos/i1/s1/Subtitles/%d/0/"
                   "Stream.srt?ApiKey=%s" % (self.server.port, index, TOKEN)
            for index in (1, 2)}
        pm._video = self.video = video
        self.route(2, "held")

    def route(self, index, kind):
        self.server.routes["/Videos/i1/s1/Subtitles/%d/0/Stream.srt"
                           % index] = (kind, SRT, "application/x-subrip")

    def add(self, index=2):
        with self.pm._lock:
            self.pm._add_external_sub(index)

    def fetched(self):
        """Let the server answer, and wait for the fetch to hand over."""
        self.server.release.set()
        self.assertTrue(_until(lambda: not _sidecar_threads()),
                        "the fetch ended")

    def drain(self):
        while self.queued:
            func, args = self.queued.pop(0)
            func(*args)

    def nothing_reached_mpv(self, mpv=None):
        self.assertEqual([], (mpv or self.mpv).adds,
                         "a command was sent to mpv")
        self.assertEqual({}, self.pm._pending_subs)
        self.assertEqual({}, self.pm.external_subtitles)
        self.assertEqual([], os.listdir(self.sidecars),
                         "the fetched file was left behind")

    def test_the_add_is_the_action_threads_under_the_lock(self):
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        self.fetched()
        self.assertEqual([], self.mpv.adds,
                         "the fetch's own thread talked to mpv")
        self.assertEqual(1, len(self.queued),
                         "the fetch handed its file to the action thread")
        self.drain()
        self.assertEqual(1, len(self.mpv.adds))
        path, thread, locked, landed = self.mpv.adds[0]
        self.assertEqual(threading.current_thread().name, thread)
        self.assertTrue(locked, "the add was sent without the player's lock")
        self.assertTrue(path.endswith("/sidecars/subtitle-4-2.srt"), path)
        self.assertNotIn(TOKEN, path)
        with open(path, "rb") as handle:
            self.assertEqual(SRT, handle.read())
        # and it lands as mpv's own add does
        self.mpv.track_list = [{"type": "sub", "id": 7, "external": True,
                                "external-filename": path}]
        landed(None, None)
        self.drain()
        self.assertEqual(7, self.mpv.sub)
        self.assertEqual({2: 7}, self.pm.external_subtitles)

    def test_mpv_closed_or_crashed_while_it_was_fetched(self):
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        self.assertTrue(self.pm._mark_mpv_dead())
        self.fetched()
        self.drain()
        self.nothing_reached_mpv()

    def test_mpv_shut_down_before_the_player_was_told(self):
        """The handle's own shutdown mark, set before `_mpv_alive` drops."""
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        self.mpv._jms_shutdown_seen = True
        self.fetched()
        self.drain()
        self.nothing_reached_mpv()

    def test_mpv_was_restarted_while_it_was_fetched(self):
        first = self.mpv
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        self.pm._mark_mpv_dead()
        self.pm._player = second = _SubMpv(self.pm._lock)
        self.pm._mpv_alive = True
        self.fetched()
        self.drain()
        self.nothing_reached_mpv(first)
        self.nothing_reached_mpv(second)

    def test_a_stop_after_the_fetch_ended_but_before_its_turn(self):
        """The plain Stop: mpv is alive and idle, and gets no subtitle."""
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        self.fetched()
        self.pm._end_playback()
        self.assertIsNone(self.pm._video)
        self.drain()
        self.nothing_reached_mpv()

    def test_a_new_play_before_its_turn(self):
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        self.fetched()
        self.pm._play_epoch += 1            # play(): the next item
        self.pm.external_subtitles, self.pm._pending_subs = {}, {}
        self.drain()
        self.nothing_reached_mpv()

    def test_a_fetch_that_failed_sends_nothing_and_can_be_retried(self):
        self.server.routes.clear()          # 404
        with self.assertLogs("player", "WARNING") as logged:
            self.add()
            self.assertTrue(_until(lambda: len(self.queued) >= 1))
            self.drain()
        self.assertNotIn(TOKEN, "\n".join(logged.output))
        self.nothing_reached_mpv()
        self.route(2, "bytes")
        self.add()
        self.fetched()
        self.drain()
        self.assertEqual(1, len(self.mpv.adds))

    def test_after_a_stop_no_fetch_is_running_and_the_folder_is_empty(self):
        """One sidecar already added, one the server has not answered."""
        self.route(1, "bytes")
        self.add(1)
        self.assertTrue(_until(lambda: len(self.queued) >= 1))
        self.drain()
        self.assertEqual(1, len(self.mpv.adds))
        self.add(2)
        self.assertTrue(self.server.waiting.wait(10))
        self.assertEqual(1, len(os.listdir(self.sidecars)))
        self.assertTrue(_sidecar_threads())
        self.pm._end_playback()
        self.assertTrue(_until(lambda: not _sidecar_threads(), 5),
                        "still running after the stop: %s"
                        % _sidecar_threads())
        self.assertEqual([], os.listdir(self.sidecars))
        self.drain()
        self.assertEqual(1, len(self.mpv.adds), "nothing more reached mpv")
        self.assertNotIn(2, self.pm._pending_subs)

    def test_on_exit_the_wait_is_short_and_the_folder_is_empty(self):
        self.route(2, "slow")
        self.add()
        self.assertTrue(self.server.waiting.wait(10))
        started = time.monotonic()
        self.pm._drop_sidecars(wait=1.0)
        self.assertLess(time.monotonic() - started, 3)
        self.assertEqual([], os.listdir(self.sidecars))
        self.assertEqual([], _sidecar_threads())


class MpvNameTest(unittest.TestCase):
    """The real mpv with the real script: what it holds as the name, what it
    asks the server, and that a relative address still resolves against the
    real one."""

    @classmethod
    def setUpClass(cls):
        mpv = shutil.which("mpv")
        if mpv is None:
            raise unittest.SkipTest("mpv is not on PATH")
        try:
            import python_mpv_jsonipc
        except Exception:
            raise unittest.SkipTest("python-mpv-jsonipc is not installed")
        cls.ipc = python_mpv_jsonipc
        cls.folder = tempfile.mkdtemp(prefix="open-name-mpv-")
        cls.addClassCleanup(shutil.rmtree, cls.folder, True)
        cls.media = {}
        for name, container in (("clip.mkv", "matroska"),
                                ("seg.ts", "mpegts")):
            path = os.path.join(cls.folder, name)
            subprocess.run(
                [mpv, "--no-config", "--no-terminal",
                 "av://lavfi:testsrc=duration=1:size=160x120:rate=10",
                 "--o=" + path, "--of=" + container, "--ovc=mpeg4",
                 "--oac=no", "--audio=no"],
                stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL, timeout=120, check=False)
            try:
                with open(path, "rb") as handle:
                    cls.media[name] = handle.read()
            except OSError:
                cls.media[name] = b""
            if len(cls.media[name]) < 1000:
                raise unittest.SkipTest("this mpv could not make " + name)

    def setUp(self):
        self.other = _Listener()
        self.addCleanup(self.other.close)
        self.server = _Listener()
        self.addCleanup(self.server.close)
        self.server.require = (TOKEN,)
        self.server_url = "http://localhost:%d" % self.server.port
        from jellyfin_mpv_shim.utils import get_resource

        self.player = self.ipc.MPV(
            start_mpv=True, vo="null", ao="null", config=False, idle=True,
            terminal=False, network_timeout=5,
            script=get_resource(open_name.SCRIPT))
        self.addCleanup(self.player.terminate)
        self.names = open_name.OpenName()
        # the script came in on the command line; mark it attached
        self.names._player, self.names._loaded = self.player, True

    def read(self, name):
        try:
            return self.player.command("get_property", name)
        except Exception:
            return None

    def play(self, url):
        name = self.names.load_name(
            self.player, url, lambda: self.read(open_name.ACK), wait=5)
        self.assertNotEqual(url, name, "the script answered")
        self.assertNotIn(TOKEN, name)
        self.player.command("loadfile", name)
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            if self.read("duration") is not None:
                return name
            time.sleep(0.05)
        self.fail("mpv did not open the file (refused: %d)"
                  % len(self.server.refused))

    def test_a_failed_open_is_not_named_on_mpvs_terminal(self):
        """What mpv's console (the backtick) shows is what its terminal
        gets. A load that fails prints "Failed to open <address>." with the
        address mpv opened, the token in it; with `open_name.QUIET` it does
        not. The first half is the measurement: the day it fails, mpv no
        longer prints the address and the quiet can go."""
        gone = "%s/Videos/gone/stream.mkv?ApiKey=%s" % (self.server_url, TOKEN)

        def said(*options):
            done = subprocess.run(
                [shutil.which("mpv"), "--no-config", "--vo=null", "--ao=null",
                 "--force-window=no", "--ytdl=no", "--network-timeout=5",
                 "--idle=no"] + list(options) + [gone],
                stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT, timeout=60, check=False)
            return done.stdout.decode("utf-8", "replace")

        self.assertIn(TOKEN, said(), "mpv no longer names the address")
        self.assertNotIn(TOKEN, said("--msg-level=" + ",".join(
            "%s=%s" % pair for pair in open_name.QUIET.items())))

    def test_the_real_mpv_takes_the_quiet(self):
        self.player.command("set_property", "msg-level", {"ffmpeg": "error"})
        self.assertTrue(open_name.quiet(
            lambda: self.read("msg-level"),
            lambda v: self.player.command("set_property", "msg-level", v)))
        self.assertEqual({"ffmpeg": "error", "stream": "no",
                          "ytdl_hook": "no"}, self.read("msg-level"))

    def held(self):
        """Every property one of mpv's own pages prints."""
        return json.dumps([self.read(p) for p in (
            "filename", "path", "media-title", "playlist", "track-list",
            "filename/no-ext")])

    def test_the_name_has_no_token_and_the_server_is_asked_with_it(self):
        self.server.routes["/Videos/i1/stream"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        url = (self.server_url + "/Videos/i1/stream?static=true"
               "&MediaSourceId=s1&ApiKey=" + TOKEN)
        name = self.play(url)
        self.assertEqual(name, self.read("path"))
        self.assertEqual("stream?static=true&MediaSourceId=s1",
                         self.read("filename"))
        self.assertNotIn(TOKEN, self.held())
        self.assertEqual([], self.server.refused,
                         "every request carried the token")
        self.assertTrue(self.server.served)

    def test_relative_hls_segments_resolve_against_the_real_address(self):
        self.server.routes["/videos/i1/main.m3u8"] = (
            "bytes", _playlist("hls/0.ts?ApiKey=" + TOKEN,
                                        "hls/1.ts?ApiKey=" + TOKEN),
            "application/vnd.apple.mpegurl")
        for index in (0, 1):
            self.server.routes["/videos/i1/hls/%d.ts" % index] = (
                "bytes", self.media["seg.ts"], "video/mp2t")
        name = self.play(self.server_url + "/videos/i1/main.m3u8"
                         "?MediaSourceId=s1&api_key=" + TOKEN)
        self.assertEqual("main.m3u8?MediaSourceId=s1", self.read("filename"))
        self.assertNotIn(TOKEN, self.held())
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline and not any(
                "/hls/1.ts" in path for path in self.server.served):
            time.sleep(0.05)
        self.assertTrue(any("/hls/0.ts" in p for p in self.server.served))
        self.assertEqual([], self.server.refused)
        self.assertNotIn(TOKEN, name)

    def test_a_redirect_still_carries_nothing_to_the_other_host(self):
        self.server.routes["/Videos/i1/stream"] = (
            "redirect",
            "http://127.0.0.1:%d/store/clip.mkv" % self.other.port)
        self.other.routes["/store/clip.mkv"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        self.play(self.server_url + "/Videos/i1/stream?static=true&ApiKey="
                  + TOKEN)
        self.assertTrue(self.other.served, "played from the other host")
        for path, headers in self.other.seen:
            self.assertNotIn(TOKEN, path)
            self.assertNotIn(TOKEN, json.dumps(headers))
        self.assertNotIn(TOKEN, self.held())

    def test_a_silo_signed_reference_is_not_in_what_mpv_shows(self):
        """1.23: ``st`` opens the stream, so it is not in the name; mpv
        still asks the server with it."""
        self.server.routes["/api/v2/stream/s1"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        name = self.play(self.server_url + "/api/v2/stream/s1?profile=p&st="
                         + TOKEN)
        self.assertEqual(self.server_url + "/api/v2/stream/s1?profile=p",
                         name)
        self.assertEqual("s1?profile=p", self.read("filename"))
        self.assertNotIn(TOKEN, self.held())
        self.assertEqual([], self.server.refused)
        self.assertTrue(self.server.served)

    def test_a_late_answer_still_opens_the_address(self):
        """1.23: once the script has answered on this mpv, a load whose
        answer is never read is still given the name, and mpv still asks
        the server with the token: the script takes its messages before
        the hooks made after them. (Before, 500 ms without an answer put
        the address in mpv's name.)"""
        self.server.routes["/Videos/i1/stream"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        url = (self.server_url + "/Videos/i1/stream?static=true&ApiKey="
               + TOKEN)
        self.play(url)
        for index in range(8):
            del self.server.served[:], self.server.refused[:]
            asked = "%s&n=%d" % (url, index)
            name = self.names.load_name(self.player, asked, lambda: None,
                                        wait=0)
            self.assertEqual(open_name.shown_name(asked), name)
            self.player.command("loadfile", name)
            self.assertTrue(_until(
                lambda: self.server.served or self.server.refused))
            self.assertEqual([], self.server.refused, "load %d" % index)
            self.assertNotIn(TOKEN, self.held())

    def bare(self, **options):
        """An mpv with no script of ours: no Lua, or one that did not
        start."""
        player = self.ipc.MPV(
            start_mpv=True, vo="null", ao="null", config=False, idle=True,
            terminal=False, network_timeout=5, **options)
        self.addCleanup(player.terminate)
        return player

    def test_without_the_script_mpv_shows_a_title_and_no_address(self):
        """1.23, the fallback: the load is the address (nothing else would
        open), so what mpv shows as the title must not be it. The player
        sets `open_name.title` first, and the window's title, the OSC's and
        the playlist (F8) show that.

        The second half is the measurement of what is left: ``filename``
        and ``path`` ARE the address there, and no option changes them
        (only a hook does). The stats page's "File:" line reads
        ``filename``. The day those two assertions fail, mpv has a way and
        the fallback can be made whole."""
        self.server.routes["/Videos/i1/stream"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        url = (self.server_url + "/Videos/i1/stream?static=true&ApiKey="
               + TOKEN)
        self.player = self.bare()
        names = open_name.OpenName()
        names.attach(self.player, os.path.join(
            self.folder, "no-such-script.lua"))
        loaded = names.load_name(
            self.player, url, lambda: self.read(open_name.ACK), wait=0.2)
        self.assertEqual(url, loaded, "the fallback: the address")
        for wanted in ("", None, url):
            self.player.command("set_property", "force-media-title",
                                open_name.title(wanted, url))
            self.player.command("loadfile", loaded)
            self.assertTrue(_until(
                lambda: self.read("duration") is not None, 20))
            self.assertEqual("stream", self.read("media-title"))
            shown = [self.player.command("expand-text", text) for text in (
                "${media-title}", "${playlist}",
                "${?media-title:${media-title} - }Nixie")]
            self.assertNotIn(TOKEN, json.dumps(shown))
            self.assertIn("stream - Nixie", shown)
            self.player.command("stop")
            self.assertTrue(_until(lambda: self.read("idle-active")))
        self.player.command("loadfile", loaded)
        self.assertTrue(_until(lambda: self.read("duration") is not None, 20))
        self.assertIn(TOKEN, self.read("filename") or "",
                      "mpv's filename is no longer the address's")
        self.assertIn(TOKEN, self.read("path") or "")

    def yt_dlp(self, told, **options):
        """What mpv's ``ytdl_hook`` did with an address that failed to
        open: its lines in mpv's log."""
        log_file = os.path.join(tempfile.mkdtemp(dir=self.folder), "mpv.log")
        player = self.bare(log_file=log_file, **options)
        if told:
            self.assertTrue(open_name.no_ytdl(player))
        player.command("loadfile", "%s/Videos/gone/stream.mkv?ApiKey=%s"
                       % (self.server_url, TOKEN))

        def text():
            try:
                with open(log_file, encoding="utf-8",
                          errors="replace") as handle:
                    return handle.read()
            except OSError:
                return ""

        self.assertTrue(_until(lambda: "loading failed" in text(), 20),
                        "the load failed")
        time.sleep(1.0)     # the hook runs after the failure
        player.terminate()
        return [line for line in text().splitlines() if "[ytdl_hook]" in line]

    def test_an_address_that_fails_to_open_goes_to_no_yt_dlp(self):
        """1.23. The first half is the measurement: left alone, mpv starts
        yt-dlp with the address on its command line, token and all (where
        none is installed the start fails, after the try). Neither an mpv
        made with ``ytdl=no`` (`mpv_options`) nor one that is told
        `NO_YTDL` while running (the UI's own) tries."""
        tried = "Starting subprocess"
        alone = self.yt_dlp(False)
        self.assertTrue([line for line in alone if tried in line],
                        "mpv no longer hands a failed address to yt-dlp")
        self.assertEqual([], self.yt_dlp(False, ytdl=False),
                         "ytdl=no: the hook is not loaded")
        told = self.yt_dlp(True)
        self.assertEqual([], [line for line in told if tried in line])
        self.assertTrue([line for line in told if "excluded" in line],
                        "the hook says it left the address alone")

    def test_without_the_hook_the_name_alone_is_refused(self):
        """Why the acknowledgement matters: the name is not an address the
        server answers."""
        self.server.routes["/Videos/i1/stream"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        self.player.command(
            "loadfile", self.server_url + "/Videos/i1/stream?static=true")
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline and not self.server.refused:
            time.sleep(0.05)
        self.assertTrue(self.server.refused)
        self.assertEqual([], self.server.served)


if __name__ == "__main__":
    unittest.main()
