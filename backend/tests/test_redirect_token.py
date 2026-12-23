"""Where the access token goes when a server answers with a redirect.

Two listeners on this machine only: the "server" answers every request with a
redirect to the other one, which records what arrives. `localhost` and
`127.0.0.1` are two host names for the same machine, so "another host" is
real without leaving it.

Two senders hold the token (docs/auth-headers.md):

- the API client's `requests.Session`, which sends
  ``Authorization: MediaBrowser Token="…"`` on every request;
- mpv, for the stream and the subtitle sidecars.

`requests` drops ``Authorization`` when a redirect changes the host or the
port, so the first one is a measurement that must stay true (a library update
that moved the token into another header would turn it into a leak).

mpv does not: it sends every ``http-header-fields`` line again wherever a
redirect or an HLS playlist points, and nothing switches that off. So mpv is
handed no header (`PlayerManager.AUTH_HEADER_TO_MPV`) and each address
carries the token in its own query, which mpv sends nowhere else. Measured
with the real binary and no window (``--vo=null``), given exactly what a
start hands it.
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
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from unittest import mock

sys.argv = [sys.argv[0]]

TOKEN = "a-saved-token-0123456789"
#: A Silo stream's signed reference (BRIDGE.md section 7), and a plan header.
TICKET = "a-signed-ticket-9876543210"
PLAN_VALUE = "a-plan-header-value-13579"
SECRETS = (TOKEN, TICKET, PLAN_VALUE)


class _Listener:
    """One loopback listener that records every request.

    ``redirect_to`` set: every path without a route is answered with a
    redirect to the same path there. ``routes`` maps a path (no query) to
    ``("redirect", address)`` or ``("bytes", data, content type)``; a
    ``bytes`` route answers Range requests as a file server does.
    ``require`` set: a request that carries none of those values, in its
    address or a header, is answered 401 and counted in ``refused``."""

    def __init__(self, redirect_to=None, status=302):
        self.seen = []          # (path, {header: value}, body)
        self.served = []        # paths answered with a body
        self.refused = []       # paths answered 401
        self.require = ()
        self.routes = {}
        outer = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def _answer(self):
                length = int(self.headers.get("Content-Length") or 0)
                body = self.rfile.read(length) if length else b""
                outer.seen.append(
                    (self.path, dict(self.headers.items()), body))
                route = outer.routes.get(self.path.split("?", 1)[0])
                if outer.require and not any(
                        value in self.path or any(
                            value in held for held in self.headers.values())
                        for value in outer.require):
                    outer.refused.append(self.path)
                    self.send_response(401)
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
                if route is not None and route[0] == "bytes":
                    self._bytes(route[1], route[2])
                    return
                if route is not None:
                    where = route[1]
                elif outer.redirect_to is not None:
                    where = outer.redirect_to + self.path
                else:
                    self.send_response(404)
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
                self.send_response(outer.status)
                self.send_header("Location", where)
                self.send_header("Content-Length", "0")
                self.end_headers()

            def _bytes(self, data, content_type):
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
                self.send_header("Content-Type", content_type)
                self.send_header("Content-Length", str(last - first + 1))
                self.end_headers()
                outer.served.append(self.path)
                if self.command != "HEAD":
                    try:
                        self.wfile.write(data[first:last + 1])
                    except OSError:
                        pass    # mpv closes a connection it is done with

            do_GET = do_POST = do_HEAD = do_DELETE = _answer

            def log_message(self, *args):   # stdout/stderr stay quiet
                pass

        self.redirect_to = redirect_to
        self.status = status
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.server.daemon_threads = True
        self.port = self.server.server_address[1]
        self.thread = threading.Thread(
            target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def close(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)


def _carries_token(seen):
    """The requests that carry a credential anywhere: any header (so a
    Referer or a Cookie too), the address and its query, the body."""
    return [path for path, headers, body in seen
            if any(secret in value for value in headers.values()
                   for secret in SECRETS)
            or any(secret in path for secret in SECRETS)
            or any(secret.encode() in body for secret in SECRETS)]


class RedirectTokenTest(unittest.TestCase):
    def setUp(self):
        self.other = _Listener()
        self.addCleanup(self.other.close)
        # the server is reached as `localhost`, and redirects to `127.0.0.1`
        self.server = _Listener(
            redirect_to="http://127.0.0.1:%d" % self.other.port)
        self.addCleanup(self.server.close)
        self.server_url = "http://localhost:%d" % self.server.port

    def test_api_client_does_not_carry_the_token_to_another_host(self):
        """Every request the backend makes itself, the seek pictures
        (trickplay tiles) among them. Another host name, and the same host
        name on another port."""
        from jellyfin_apiclient_python import JellyfinClient

        cases = [(status, self.server_url) for status in (301, 302, 307, 308)]
        cases.append((302, "http://127.0.0.1:%d" % self.server.port))
        for status, server_url in cases:
            with self.subTest(status=status, server=server_url.split(":")[1]):
                self.server.status = status
                self.server.seen.clear()
                self.other.seen.clear()
                client = JellyfinClient(allow_multiple_clients=True)
                self.addCleanup(client.stop)
                client.config.data["app.default"] = True
                client.config.app("tests", "1.0", "a-pc", "a-device")
                client.config.data["http.user_agent"] = "tests"
                client.config.data["auth.ssl"] = True
                client.config.data["auth.server"] = server_url
                client.config.data["auth.token"] = TOKEN
                client.config.data["auth.user_id"] = "u1"
                client.http.start_session()

                for request in (
                        {"type": "GET", "handler": "Users/Me"},
                        {"type": "POST", "handler": "Sessions/Playing",
                         "json": {"ItemId": "i1"}}):
                    try:
                        client.http.request(request)
                    except Exception:
                        pass    # the 404 at the end of the redirect
                try:
                    client.jellyfin.get_trickplay_tile(
                        io.BytesIO(), "i1", 320, 0, media_source_id="src")
                except Exception:
                    pass

                self.assertTrue(
                    _carries_token(self.server.seen),
                    "the server itself was asked, with the token")
                self.assertTrue(
                    any("rickplay" in path
                        for path, _h, _b in self.server.seen),
                    "the seek picture was asked for")
                self.assertTrue(self.other.seen, "the redirect was followed")
                self.assertEqual(
                    [], _carries_token(self.other.seen),
                    "the token arrived at the host a redirect named")


def _playlist(first, second):
    return ("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:1\n"
            "#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n"
            "#EXTINF:1.0,\n%s\n#EXT-X-DISCONTINUITY\n#EXTINF:1.0,\n%s\n"
            "#EXT-X-ENDLIST\n" % (first, second)).encode()


class MpvRedirectTest(unittest.TestCase):
    """What the REAL mpv sends to the host a redirect names, when it is given
    exactly what a start hands it (`PlayerManager.play`, the real ordering).

    mpv (ffmpeg's HTTP) has no option that scopes a header to an origin or
    stops it following redirects (measured 2026-12-22, mpv 0.41-dev on
    libavformat 62.3: ``max_redirects`` is not an option there). It sends
    every ``http-header-fields`` line again to a redirect's host and to every
    host an HLS playlist names, for the stream, each segment and each
    subtitle. It sends no Referer, so a token in an address's own query goes
    only where that address goes. Hence `PlayerManager.AUTH_HEADER_TO_MPV`:
    mpv holds no header of ours, and the redirect is still followed.

    Two listeners on this machine; the server is ``localhost``, the other
    host ``127.0.0.1``. No window (``--vo=null``)."""

    @classmethod
    def setUpClass(cls):
        cls.mpv = shutil.which("mpv")
        if cls.mpv is None:
            raise unittest.SkipTest("mpv is not on PATH")
        cls.folder = tempfile.mkdtemp(prefix="redirect-token-")
        cls.addClassCleanup(shutil.rmtree, cls.folder, True)
        cls.media = {}
        for name, container in (("clip.mkv", "matroska"),
                                ("seg.ts", "mpegts")):
            path = os.path.join(cls.folder, name)
            subprocess.run(
                [cls.mpv, "--no-config", "--no-terminal",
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
        # the server answers nothing without its credential: 401
        self.server.require = SECRETS
        self.server_url = "http://localhost:%d" % self.server.port
        self.other_url = "http://127.0.0.1:%d" % self.other.port

    # -- what a start hands mpv ------------------------------------------

    def _start(self, source, streams=(), pm=None):
        """``(header lines, url, sidecar urls, pm)`` of a real
        `PlayerManager.play` on a Jellyfin item of this server."""
        import test_auth_header_truth_table as table
        from jellyfin_mpv_shim.player import PlayerManager

        source = dict({"SupportsDirectPlay": False,
                       "SupportsDirectStream": False,
                       "SupportsTranscoding": False}, **source)
        video = table._video(source, list(streams),
                             header='MediaBrowser Token="%s"' % TOKEN,
                             token=TOKEN)
        video.client.config.data["auth.server"] = self.server_url
        if pm is None:
            pm = PlayerManager.__new__(PlayerManager)
            pm._player = table._FakePlayer()
            pm._mpv_alive = True
            pm.should_send_timeline = False
            pm.start_time = 0.0
            pm._load_cancelled = False
            pm._start_in_progress = False
            pm._track_memory = None
            pm.menu = None
        seen = {}
        pm._play_media = lambda video, url, *a, **k: seen.update(
            url=url, subs=dict(video.subtitle_url),
            headers=list(pm._player.http_header_fields or []))
        with mock.patch("jellyfin_mpv_shim.media.settings.direct_paths",
                        True):
            pm.play(video)
        self.assertIn("url", seen, "the start reached mpv")
        return seen["headers"], seen["url"], seen["subs"], pm

    def _mpv(self, url, headers=(), extra=()):
        args = [self.mpv, "--no-config", "--vo=null", "--ao=null",
                "--idle=no", "--no-terminal", "--network-timeout=5"]
        if headers:
            args.append("--http-header-fields=" + ",".join(headers))
        done = subprocess.run(
            args + list(extra) + [url],
            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL, timeout=60, check=False)
        return done.returncode

    def _nothing_of_ours_at_the_other_host(self, served):
        self.assertTrue(
            _carries_token(self.server.seen),
            "the server itself was asked, with its credential")
        for path in served:
            self.assertIn(path, [p.split("?", 1)[0]
                                 for p in self.other.served],
                          "the media was fetched from the other host")
        self.assertEqual(
            [], _carries_token(self.other.seen),
            "a credential arrived at the host a redirect named (a header, "
            "the address, a Referer or a cookie)")
        for _path, headers, _body in self.other.seen:
            names = {name.lower() for name in headers}
            self.assertFalse(
                names & {"authorization", "referer", "cookie"},
                "the other host was sent %s" % sorted(names))

    # -- Jellyfin ----------------------------------------------------------

    DIRECT = {"SupportsDirectStream": True}
    SIDECAR = {"Type": "Subtitle", "Index": 2, "IsExternal": True,
               "IsExternalUrl": False, "DeliveryMethod": "External",
               "DeliveryUrl": "/Videos/item1/src/Subtitles/2/0/Stream.srt"}

    def _direct_routes(self):
        self.server.routes["/Videos/item1/stream"] = (
            "redirect", self.other_url + "/store/clip.mkv")
        self.other.routes["/store/clip.mkv"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")

    def test_mpv_does_not_carry_the_header_to_another_host(self):
        """Direct play, the stream answered with a redirect to a store."""
        self._direct_routes()
        headers, url, _subs, _pm = self._start(self.DIRECT)
        self.assertEqual([], headers, "mpv was handed a header")
        self.assertEqual(0, self._mpv(url, headers))
        self._nothing_of_ours_at_the_other_host(["/store/clip.mkv"])

    def test_a_subtitle_redirected_to_another_host_carries_nothing(self):
        """The stream stays on the server; its sidecar is sent elsewhere."""
        self.server.routes["/Videos/item1/stream"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")
        self.server.routes[self.SIDECAR["DeliveryUrl"]] = (
            "redirect", self.other_url + "/store/sub.srt")
        self.other.routes["/store/sub.srt"] = (
            "bytes", b"1\n00:00:00,000 --> 00:00:01,000\nhello\n",
            "text/plain")
        headers, url, subs, _pm = self._start(self.DIRECT, [self.SIDECAR])
        self.assertIn(TOKEN, subs[2], "our own sidecar has its credential")
        self.assertEqual(
            0, self._mpv(url, headers, ["--sub-file=" + subs[2]]))
        self._nothing_of_ours_at_the_other_host(["/store/sub.srt"])

    def _transcode(self, url):
        return {"SupportsTranscoding": True, "TranscodingUrl": url}

    def test_hls_segments_redirected_to_another_host_carry_nothing(self):
        """The playlist is the server's; each segment is a request of its
        own, answered with a redirect. The server writes the token into the
        playlist's address and into each segment's, as Jellyfin does."""
        self.server.routes["/videos/item1/master.m3u8"] = (
            "bytes", _playlist("hls1/main/0.ts?ApiKey=" + TOKEN,
                               "hls1/main/1.ts?ApiKey=" + TOKEN),
            "application/vnd.apple.mpegurl")
        for n in (0, 1):
            self.server.routes["/videos/item1/hls1/main/%d.ts" % n] = (
                "redirect", self.other_url + "/store/%d.ts" % n)
            self.other.routes["/store/%d.ts" % n] = (
                "bytes", self.media["seg.ts"], "video/mp2t")
        headers, url, _subs, _pm = self._start(self._transcode(
            "/videos/item1/master.m3u8?MediaSourceId=src&ApiKey=" + TOKEN))
        self.assertEqual([], headers, "mpv was handed a header")
        self.assertEqual(0, self._mpv(url, headers))
        asked = [path.split("?", 1)[0]
                 for path in _carries_token(self.server.seen)]
        for path in ("/videos/item1/master.m3u8",
                     "/videos/item1/hls1/main/0.ts",
                     "/videos/item1/hls1/main/1.ts"):
            self.assertIn(path, asked,
                          "asked of the server itself, with the token")
        self._nothing_of_ours_at_the_other_host(["/store/0.ts", "/store/1.ts"])

    def test_hls_segments_the_playlist_names_on_another_host(self):
        """No redirect at all: the playlist itself names the other host. A
        transcode address the server wrote no token into gets ours, and the
        playlist is still answered."""
        self.server.routes["/videos/item1/master.m3u8"] = (
            "bytes", _playlist(self.other_url + "/store/0.ts",
                               self.other_url + "/store/1.ts"),
            "application/vnd.apple.mpegurl")
        for n in (0, 1):
            self.other.routes["/store/%d.ts" % n] = (
                "bytes", self.media["seg.ts"], "video/mp2t")
        headers, url, _subs, _pm = self._start(self._transcode(
            "/videos/item1/master.m3u8?MediaSourceId=src"))
        self.assertEqual([], headers, "mpv was handed a header")
        self.assertIn("ApiKey=" + TOKEN, url)
        self.assertEqual(0, self._mpv(url, headers))
        self._nothing_of_ours_at_the_other_host(["/store/0.ts", "/store/1.ts"])

    def test_an_hls_playlist_redirected_to_another_host(self):
        self.server.routes["/videos/item1/master.m3u8"] = (
            "redirect", self.other_url + "/store/main.m3u8")
        self.other.routes["/store/main.m3u8"] = (
            "bytes", _playlist("0.ts", "1.ts"),
            "application/vnd.apple.mpegurl")
        for n in (0, 1):
            self.other.routes["/store/%d.ts" % n] = (
                "bytes", self.media["seg.ts"], "video/mp2t")
        headers, url, _subs, _pm = self._start(self._transcode(
            "/videos/item1/master.m3u8?MediaSourceId=src&ApiKey=" + TOKEN))
        self.assertEqual(0, self._mpv(url, headers))
        self._nothing_of_ours_at_the_other_host(
            ["/store/main.m3u8", "/store/0.ts", "/store/1.ts"])

    def _own_segments(self, first, second):
        self.server.routes["/videos/item1/master.m3u8"] = (
            "bytes", _playlist(first, second),
            "application/vnd.apple.mpegurl")
        for n in (0, 1):
            self.server.routes["/videos/item1/hls1/main/%d.ts" % n] = (
                "bytes", self.media["seg.ts"], "video/mp2t")
        headers, url, _subs, _pm = self._start(self._transcode(
            "/videos/item1/master.m3u8?MediaSourceId=src&ApiKey=" + TOKEN))
        self.assertEqual([], headers, "mpv was handed a header")
        self._mpv(url, headers)
        return [path.split("?", 1)[0] for path in self.server.served]

    def test_relative_hls_segments_play_when_each_names_the_token(self):
        """Segments the playlist names by relative address, each with the
        token in its own query -- as Jellyfin writes them. The server
        refuses a segment without it; none is refused and both are served."""
        served = self._own_segments("hls1/main/0.ts?ApiKey=" + TOKEN,
                                    "hls1/main/1.ts?ApiKey=" + TOKEN)
        self.assertEqual([], self.server.refused)
        for n in (0, 1):
            self.assertIn("/videos/item1/hls1/main/%d.ts" % n, served)

    def test_a_relative_address_does_not_inherit_the_query(self):
        """The fact the test above stands on, measured: a segment the
        playlist names with no query is asked for with none, and a server
        that needs the token refuses it. A server whose playlists do not
        carry the token per segment cannot be played without the header."""
        served = self._own_segments("hls1/main/0.ts", "hls1/main/1.ts")
        self.assertIn("/videos/item1/hls1/main/0.ts",
                      [path.split("?", 1)[0] for path in self.server.refused])
        self.assertNotIn("/videos/item1/hls1/main/0.ts", served)

    def test_the_next_item_and_a_quality_restart_hand_mpv_no_header(self):
        """mpv is not re-created between items: three starts on one player
        (an item, the next one in the queue, and a restart as a transcode,
        which is what a quality change is), and after each of them mpv holds
        nothing -- not this start's header and not the last one's."""
        import test_auth_header_truth_table as table

        headers, url, _subs, pm = self._start(self.DIRECT)
        self.assertEqual([], headers)
        self.assertIn("ApiKey=" + TOKEN, url)
        pm._player.http_header_fields = [table.STALE]
        headers, url, _subs, pm = self._start(self.DIRECT, pm=pm)
        self.assertEqual([], headers)
        pm._player.http_header_fields = [table.STALE]
        headers, url, _subs, pm = self._start(self._transcode(
            "/videos/item1/master.m3u8?MediaSourceId=src&ApiKey=" + TOKEN),
            pm=pm)
        self.assertEqual([], headers)
        self.assertEqual(1, url.count(TOKEN),
                         "the server's own token was doubled")

    def test_a_transcode_address_keeps_the_spelling_the_server_wrote(self):
        """Decided 2026-12-22 (MR2): a ``TranscodingUrl`` the server wrote
        with the older ``api_key`` is used as written, and gets no
        ``ApiKey`` beside it. The server wrote that spelling, so it reads
        it (its own web client plays from the same address), and it copies
        the request's query into the playlists and segments it writes, so a
        second spelling would put the token in each of them twice. A newer
        server that has the old spelling switched off writes ``ApiKey``."""
        for spelling in ("api_key", "ApiKey"):
            with self.subTest(spelling):
                written = "/videos/item1/master.m3u8?%s=%s&VideoCodec=h264" % (
                    spelling, TOKEN)
                _headers, url, _subs, _pm = self._start(
                    {"SupportsTranscoding": True, "TranscodingUrl": written})
                self.assertEqual(self.server_url + written, url)

    # -- Silo ----------------------------------------------------------------

    def _silo(self, headers, path="/stream/p1/original"):
        """What a Silo plan hands mpv: the plan's address as given
        (`media.Video._silo_url`), and the header lines the bridge's load
        writes for it (`Bridge.load_url`, `bridge_silo.mpv_header_lines`).
        The server refuses any request without the signed reference."""
        from jellyfin_mpv_shim import bridge_silo

        self.server.require = (TICKET,)
        url = bridge_silo.stream_url(
            self.server_url, "%s?st=%s" % (path, TICKET))
        self.assertIsNotNone(url)
        plan = {"headers": bridge_silo.note_plan({"headers": headers})}
        self.assertEqual(headers, plan["headers"], "the plan keeps them")
        return url, bridge_silo.mpv_header_lines(plan)

    def _silo_direct_routes(self):
        self.server.routes["/stream/p1/original"] = (
            "redirect", self.other_url + "/store/clip.mkv")
        self.other.routes["/store/clip.mkv"] = (
            "bytes", self.media["clip.mkv"], "video/x-matroska")

    def _silo_hls_routes(self):
        """The playlist is the server's and stays there; each segment is a
        request of its own, answered with a redirect: the request nothing
        asked once before the load could have seen."""
        self.server.routes["/transcode/p1/master.m3u8"] = (
            "bytes", _playlist("segment/0.ts?st=" + TICKET,
                               "segment/1.ts?st=" + TICKET),
            "application/vnd.apple.mpegurl")
        for n in (0, 1):
            self.server.routes["/transcode/p1/segment/%d.ts" % n] = (
                "redirect", self.other_url + "/store/%d.ts" % n)
            self.other.routes["/store/%d.ts" % n] = (
                "bytes", self.media["seg.ts"], "video/mp2t")

    def test_a_silo_streams_signed_reference_stays_with_its_server(self):
        self._silo_direct_routes()
        url, headers = self._silo({})
        self.assertEqual([], headers)
        self.assertEqual(0, self._mpv(url, headers))
        self._nothing_of_ours_at_the_other_host(["/store/clip.mkv"])

    # A Silo plan's own stream headers were the one thing mpv was still
    # handed (BRIDGE.md section 7), and mpv sent them on to a redirect's
    # host as it does any header. They are never the session's credentials
    # (`bridge_silo._FORBIDDEN_HEADERS`; a plan that needs those is
    # refused), and every plan that reaches the backend is authorized by
    # `st`. Since 1.23.1 they are kept from mpv
    # (`bridge_silo.PLAN_HEADERS_TO_MPV`).

    def test_a_silo_plans_own_headers_stay_with_its_server(self):
        """The stream itself answered with a redirect to another host."""
        self._silo_direct_routes()
        url, headers = self._silo({"X-Plan-Stream": PLAN_VALUE})
        self.assertEqual(0, self._mpv(url, headers))
        self.assertEqual([], self.server.refused)
        self._nothing_of_ours_at_the_other_host(["/store/clip.mkv"])
        self.assertEqual([], headers, "mpv was handed a plan's header")

    def test_a_silo_plans_headers_stay_home_when_segments_are_redirected(self):
        """The first answer stays on the server, so a look before the load
        would have found nothing; the segments go elsewhere."""
        self._silo_hls_routes()
        url, headers = self._silo({"X-Plan-Stream": PLAN_VALUE},
                                  "/transcode/p1/master.m3u8")
        self.assertEqual(0, self._mpv(url, headers))
        self.assertEqual([], self.server.refused)
        self._nothing_of_ours_at_the_other_host(["/store/0.ts", "/store/1.ts"])
        for path, _headers, _body in self.other.seen:
            self.assertNotIn("st=", path)

    def test_a_silo_plans_headers_would_go_along(self):
        """The same two plays with the plan's headers handed to mpv, as they
        were before: the other host gets the value both times. What
        `bridge_silo.PLAN_HEADERS_TO_MPV` is for."""
        from jellyfin_mpv_shim import bridge_silo

        for routes, path in (
                (self._silo_direct_routes, "/stream/p1/original"),
                (self._silo_hls_routes, "/transcode/p1/master.m3u8")):
            with self.subTest(path):
                self.other.seen.clear()
                routes()
                with mock.patch.object(
                        bridge_silo, "PLAN_HEADERS_TO_MPV", True):
                    url, headers = self._silo(
                        {"X-Plan-Stream": PLAN_VALUE}, path)
                self.assertEqual(["X-Plan-Stream: " + PLAN_VALUE], headers)
                self.assertEqual(0, self._mpv(url, headers))
                self.assertTrue(_carries_token(self.other.seen))

    # -- why ---------------------------------------------------------------

    def test_mpv_itself_still_sends_a_header_it_holds_to_the_other_host(self):
        """The measurement the rule stands on. The day this fails, mpv has
        learned to keep a header to its origin, and the header can be handed
        to it again (docs/auth-headers.md section 5)."""
        self._direct_routes()
        line = 'Authorization: MediaBrowser Token="%s"' % TOKEN
        self.assertEqual(
            0, self._mpv(self.server_url + "/Videos/item1/stream", [line]))
        self.assertTrue(
            _carries_token(self.other.seen),
            "mpv kept a header it holds from a redirect's other host")

    def test_the_header_path_would_carry_it(self):
        """The same start with the header handed to mpv, as it was before:
        the token reaches the other host. What `AUTH_HEADER_TO_MPV` is for."""
        from jellyfin_mpv_shim.player import PlayerManager

        self._direct_routes()
        with mock.patch.object(PlayerManager, "AUTH_HEADER_TO_MPV", True):
            headers, url, _subs, _pm = self._start(self.DIRECT)
        self.assertEqual(1, len(headers))
        self.assertEqual(0, self._mpv(url, headers))
        self.assertTrue(_carries_token(self.other.seen))


if __name__ == "__main__":
    unittest.main()
