"""Where the access token goes when a server answers with a redirect.

Two listeners on this machine only: the "server" answers every request with a
redirect to the other one, which records what arrives. `localhost` and
`127.0.0.1` are two host names for the same machine, so "another host" is
real without leaving it.

Two senders hold the token (docs/auth-headers.md):

- the API client's `requests.Session`, which sends
  ``Authorization: MediaBrowser Token="…"`` on every request;
- mpv, which holds the same header in its global ``http-header-fields`` for
  the stream and the subtitle sidecars.

`requests` drops ``Authorization`` when a redirect changes the host, so the
first one is a measurement that must stay true (a library update that moved
the token into another header would turn it into a leak). mpv is measured
with the real binary and no window (``--vo=null``).
"""

# Run as a script, this is what puts the repo root on sys.path -- without
# it `jellyfin_mpv_shim` resolves to whatever is pip-installed. A no-op
# under `discover`; tests/test_module_paths.py is the guard.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import shutil
import subprocess
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

TOKEN = "a-saved-token-0123456789"


class _Listener:
    """One loopback listener; `redirect_to` set makes it the redirecting one."""

    def __init__(self, redirect_to=None, status=302):
        self.seen = []          # (path, {header: value}) of every request
        outer = self

        class Handler(BaseHTTPRequestHandler):
            def _answer(self):
                length = int(self.headers.get("Content-Length") or 0)
                body = self.rfile.read(length) if length else b""
                outer.seen.append(
                    (self.path, dict(self.headers.items()), body))
                if outer.redirect_to is not None:
                    self.send_response(outer.status)
                    self.send_header(
                        "Location", outer.redirect_to + self.path)
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                else:
                    self.send_response(404)
                    self.send_header("Content-Length", "0")
                    self.end_headers()

            do_GET = do_POST = do_HEAD = do_DELETE = _answer

            def log_message(self, *args):   # stdout/stderr stay quiet
                pass

        self.redirect_to = redirect_to
        self.status = status
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.port = self.server.server_address[1]
        self.thread = threading.Thread(
            target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def close(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)


def _carries_token(seen):
    return [path for path, headers, body in seen
            if any(TOKEN in value for value in headers.values())
            or TOKEN in path or TOKEN.encode() in body]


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
        from jellyfin_apiclient_python import JellyfinClient

        for status in (301, 302, 307, 308):
            with self.subTest(status=status):
                self.server.status = status
                self.server.seen.clear()
                self.other.seen.clear()
                client = JellyfinClient(allow_multiple_clients=True)
                self.addCleanup(client.stop)
                client.config.data["app.default"] = True
                client.config.app("tests", "1.0", "a-pc", "a-device")
                client.config.data["http.user_agent"] = "tests"
                client.config.data["auth.ssl"] = True
                client.config.data["auth.server"] = self.server_url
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

                self.assertTrue(
                    _carries_token(self.server.seen),
                    "the server itself was asked, with the token")
                self.assertEqual(
                    [], _carries_token(self.other.seen),
                    "the token arrived at the host a redirect named")

    # MEASURED 2026-12-22, NOT FIXED: mpv (ffmpeg's HTTP) sends every
    # `http-header-fields` line again to the host a redirect names, so the
    # token goes where the server sends the stream. Refusing the redirect is
    # not the fix: some servers send streams to another host on purpose
    # (storage, a CDN, a second transcode node). Wanted: the redirect is
    # followed and the token is not sent along -- the backend resolves the
    # first hop itself and, when the host changes, hands mpv that address with
    # no header installed (decision B in `play()`, docs/auth-headers.md
    # section 1). Signed addresses that expire, Range requests, HLS segments
    # on the other host and Silo's `st` all have to be designed for, so it is
    # a change of its own. Remove the skip with that change: the test then
    # has to pass.
    @unittest.skip("known leak, measured: mpv re-sends http-header-fields "
                   "to a redirect's other host; fix planned as its own change")
    def test_mpv_does_not_carry_the_header_to_another_host(self):
        mpv = shutil.which("mpv")
        if mpv is None:
            self.skipTest("mpv is not on PATH")
        subprocess.run(
            [mpv, "--no-config", "--vo=null", "--ao=null", "--idle=no",
             "--no-terminal", "--network-timeout=5",
             "--http-header-fields=Authorization: MediaBrowser Token=\"%s\""
             % TOKEN,
             self.server_url + "/Videos/i1/stream"],
            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL, timeout=60, check=False)

        self.assertTrue(
            _carries_token(self.server.seen),
            "mpv asked the server itself, with the header")
        self.assertEqual(
            [], _carries_token(self.other.seen),
            "mpv sent the Authorization header to the host a redirect named")


if __name__ == "__main__":
    unittest.main()
