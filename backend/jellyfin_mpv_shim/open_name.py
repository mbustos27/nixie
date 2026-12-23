"""FluentFin MPV (1.22.1): the access token is not in what mpv holds as a
file's NAME.

mpv's ``filename`` and ``path`` are the address it was told to load, query
included, and mpv's own pages print them where a person can read them: the
stats page's "File:" line (``i`` / ``I``), its track page and the track
list (``F9``) and the console for a subtitle sidecar, the classic bar's
title on a right-click. A transcode's address carries the token in its
query (the server writes it there), and so does a sidecar's. Seen on screen
with mpv's own controls, 2026-12-22.

Two halves, one rule -- mpv is told a name with no token in it:

* **The file.** `OpenName.load_name` hands the real address to
  ``open_name.lua`` (an ``on_load`` hook that writes
  ``stream-open-filename``) and answers the address without its token
  parameters, which is what the caller loads. ``path``, ``filename`` and
  the playlist hold that name; mpv opens the real address, and everything
  relative to it (HLS segments) resolves against the real one. When the
  script cannot confirm it holds the address -- an mpv without Lua or
  without ``user-data`` (before 0.36), a script that did not start -- the
  answer is the real address, as before: playback never depends on it.
* **A sidecar.** ``sub-add`` runs no hook, so a sidecar whose address
  carries a token is fetched by the backend (`OpenName.fetch`, on a thread
  of its own) and mpv is given the local file. ``requests`` sends the
  address's query nowhere but to that address, as mpv does. The fetch ends
  with its playback (`OpenName.stop`) and has a time limit in all.

1.23: the name is also without Silo's signed reference (``st``) and the
token's other spellings (`HIDDEN_KEYS`); a script that has answered once is
given the name however late a later answer is; the title mpv shows is never
the address (`title`), which is what is left when no hook is behind the
load; and no address is handed to yt-dlp (`NO_YTDL`).

What stays possible: a script of the user's own in mpv's config folder can
read ``stream-open-filename`` (before this it could read ``path``, and
``http-header-fields``).

Pure over a duck-typed player; tests/test_open_name.py.
"""

import logging
import os
import shutil
import socket
import threading
import time
import urllib.parse

log = logging.getLogger("open_name")

SCRIPT = "open_name.lua"
#: The script's name in mpv (the file's name, ``-`` and ``.`` as ``_``).
CLIENT = "open_name"
ACK = "user-data/fluentfin/open-name"
#: How long the script gets to acknowledge an address. It answers in about
#: a millisecond; past this the real address is loaded, as before.
ACK_WAIT = 0.5
#: mpv's "Failed to open <address>." line is its ``stream`` module's, and
#: names the address it opened, token and all; mpv's console (the backtick)
#: shows it. Kept off mpv's terminal and console; the backend's own log
#: still gets it (redacted), since that does not go through ``msg-level``.
#: After a failed load mpv's ``ytdl_hook`` hands the same address to
#: yt-dlp where one is installed, and prints what that answers.
QUIET = {"stream": "no", "ytdl_hook": "no"}
#: 1.23: and that hand-over itself is off. yt-dlp would get the address,
#: token and all, on its command line, where any process of the user's can
#: read it. An mpv this backend starts gets ``ytdl=no`` (`mpv_options`), so
#: the hook is not in it at all; one that is already running (the UI's own)
#: loaded the hook as it started, and is told this script option instead:
#: the hook's ``exclude`` is a list of Lua patterns, ``.`` matches every
#: http(s) address, and the hook reads the option again when it changes.
NO_YTDL = "ytdl_hook-exclude=."
#: Query parameters that are the access token (Jellyfin reads the first
#: two), in the other spellings a server or a proxy takes one by: the ones
#: `bridge_protocol`'s redaction knows. Matched whatever their case.
TOKEN_KEYS = frozenset({
    "apikey", "api_key", "access_token", "accesstoken", "x-emby-token",
    "x-mediabrowser-token", "x-emby-authorization", "authorization",
    "token", "refresh_token", "x-profile-token"})
#: 1.23: Silo's signed stream reference, and a signed address's signature.
#: Not the sign-in token, but whoever reads one off the screen can open the
#: stream, so a name does not show it either. A sidecar that carries only
#: one of these is still mpv's to fetch (`carries_token`): the backend asks
#: a Silo server nothing (`bridge_silo`).
#: 1.23.1: and the play's own id (`PlaySessionId`, `media.py`). A Silo
#: server reached through its Jellyfin-compatible layer serves the stream to
#: a request that carries nothing else, so it is kept off mpv's pages as the
#: others are. The UI's frame reader has the same list
#: (`FrameStreamRules.HiddenKeys`; a test there reads both).
SIGNED_KEYS = frozenset({"st", "sig", "signature", "playsessionid"})
#: Every parameter a name is shown without.
HIDDEN_KEYS = TOKEN_KEYS | SIGNED_KEYS
#: A sidecar larger than this is not ours to hold (text is a few hundred KB).
SIDECAR_LIMIT = 64 * 1024 * 1024
#: Connect, and the longest silence while reading: the server answers an
#: embedded track only after extracting it, which can take minutes
#: (docs/track-selection.md section 7).
SIDECAR_TIMEOUT = (10, 600)
#: The whole fetch, from its start: past this it is given up, however
#: steadily the server answers. The silence above is per read, so without
#: this a server sending a byte now and then held a thread for ever.
SIDECAR_TOTAL = 900


def shown_name(url, keys=HIDDEN_KEYS):
    """``url`` without its credential parameters (`HIDDEN_KEYS`: the token
    in every spelling, Silo's ``st``); ``url`` itself when it has none, or
    is not an http(s) address. The rest of the query is kept byte for
    byte, in order."""
    if not isinstance(url, str):
        return url
    scheme, sep, _rest = url.partition("://")
    if not sep or scheme.lower() not in ("http", "https"):
        return url
    head, mark, tail = url.partition("?")
    if not mark:
        return url
    query, hash_mark, fragment = tail.partition("#")
    kept = [part for part in query.split("&")
            if urllib.parse.unquote(part.partition("=")[0]).lower()
            not in keys]
    if len(kept) == len(query.split("&")):
        return url
    out = head + ("?" + "&".join(kept) if kept else "")
    return out + hash_mark + fragment


def carries_token(url):
    """Whether ``url`` carries the sign-in token (`TOKEN_KEYS`): what makes
    a sidecar the backend's to fetch. A Silo ``st`` alone does not."""
    return shown_name(url, TOKEN_KEYS) != url


def plain_name(url):
    """A name for ``url`` that says only what the file is called: the last
    part of an http(s) address's path, with no query, fragment or user
    part (the host when the path is empty). Anything else is itself."""
    if not isinstance(url, str):
        return url
    scheme, sep, _rest = url.partition("://")
    if not sep or scheme.lower() not in ("http", "https"):
        return url
    try:
        parts = urllib.parse.urlsplit(url)
        tail = [part for part in parts.path.split("/") if part]
        name = urllib.parse.unquote(tail[-1]) if tail else parts.hostname
    except ValueError:
        name = None
    return name or "stream"


def title(wanted, url):
    """1.23: what mpv is told to show as the title of ``url`` (its
    ``force-media-title``): ``wanted``, or a plain name where there is none
    or it is an address. Never empty: with no title mpv shows the file's
    name, and that is the whole address, query and token, whenever the
    hook is not behind the load (no Lua, a script that did not start)."""
    if (isinstance(wanted, str) and wanted.strip() and wanted != url
            and shown_name(wanted) == wanted):
        return wanted
    return plain_name(url)


def same_file(held, added):
    """Whether mpv's ``external-filename`` is what was added: the same
    string, or for a local file the same path (mpv writes a path its own
    way: other slashes, another case of the drive letter)."""
    if held == added:
        return True
    if not isinstance(held, str) or not isinstance(added, str):
        return False
    if "://" in held or "://" in added:
        return False
    return (os.path.normcase(os.path.normpath(held))
            == os.path.normcase(os.path.normpath(added)))


class OpenName:
    """The hook's state for one `PlayerManager`: which mpv has the script,
    and the folder the fetched sidecars are in."""

    def __init__(self):
        self._lock = threading.Lock()
        self._player = None     # the handle the script was loaded into
        self._loaded = False
        self._proven = False    # the script has answered on this handle
        self._seq = 0
        self._folder = None
        self._fetches = []      # `SidecarFetch`es in flight

    # -- the file --------------------------------------------------------

    def attach(self, player, script_path):
        """Load the script into a new mpv. A refusal is logged and means
        `load_name` answers the real address."""
        with self._lock:
            self._player, self._loaded = player, False
            self._proven = False
        try:
            player.command("load-script", script_path)
        except Exception:
            log.warning("mpv did not take %s; it is told the address as it "
                        "is.", SCRIPT, exc_info=True)
            return False
        with self._lock:
            if self._player is player:
                self._loaded = True
        return True

    def load_name(self, player, url, read_ack, wait=ACK_WAIT):
        """What to load for ``url``: its name once the script holds the
        address, else ``url``. ``read_ack()`` reads `ACK` from mpv.

        1.23: a script that has answered before on this mpv is running, and
        mpv hands a script its messages and its hooks in the order they
        were made. The message was taken (the command returned), so the
        address is held before the load's hook runs, however late the
        answer is: a late answer from such a script loads the name all the
        same. Only a script that never answered gets the address."""
        name = shown_name(url)
        if name == url:
            return url
        with self._lock:
            if not self._loaded or self._player is not player:
                return url
            self._seq += 1
            ident = "%d-%d" % (os.getpid(), self._seq)
            proven = self._proven
        try:
            player.command("script-message-to", CLIENT, "open-name", ident,
                           name, url)
        except Exception:
            log.info("mpv has no %s script; it is told the address as it is.",
                     CLIENT)
            with self._lock:
                if self._player is player:
                    self._proven = False
            return url
        asked = time.monotonic()
        deadline = asked + wait
        while True:
            try:
                if read_ack() == ident:
                    with self._lock:
                        if self._player is player:
                            self._proven = True
                    return name
            except Exception:
                pass    # not set yet, or an mpv without user-data
            if time.monotonic() >= deadline:
                if proven:
                    log.info("%s is slow to answer (%d ms); it holds the "
                             "address already, and mpv is told the name.",
                             CLIENT, wait * 1000)
                    return name
                log.warning("%s did not answer within %d ms; mpv is told "
                            "the address as it is.", CLIENT, wait * 1000)
                return url
            # Each read is a round trip to mpv, which is wait enough for
            # the first 20 ms; a sleep on Windows is 15 ms at its shortest
            # and was the whole cost of this on a first play.
            if time.monotonic() - asked > 0.02:
                time.sleep(0.005)

    # -- sidecars --------------------------------------------------------

    def folder(self, base):
        """The folder for fetched sidecars under ``base``, emptied: called
        at each start, so it never holds more than one item's."""
        path = os.path.join(base, "sidecars")
        shutil.rmtree(path, ignore_errors=True)
        os.makedirs(path, exist_ok=True)
        with self._lock:
            self._folder = path
        return path

    def sidecar_path(self, url, index, play=0):
        """Where sidecar ``index`` of play ``play`` goes: its extension is
        the address's (mpv reads the format from it), its name says nothing.
        The play is in the name because a fetch outlives its play (a server
        can take minutes to answer), and the next item's sidecar of the same
        index must not be written to the same file."""
        with self._lock:
            folder = self._folder
        if folder is None:
            return None
        tail = urllib.parse.urlsplit(url).path.rsplit("/", 1)[-1]
        ext = os.path.splitext(tail)[1].lower()
        if not (1 < len(ext) <= 6 and ext[1:].isalnum()):
            ext = ".srt"
        return os.path.join(
            folder, "subtitle-%s-%s%s" % (play, index, ext)).replace(
            "\\", "/")

    def fetch(self, url, path, done, verify=True, index=0,
              total=SIDECAR_TOTAL):
        """Fetch ``url`` into ``path`` on a thread of its own, which `stop`
        can end. ``done(error)`` is called on that thread when it is over,
        with None or the failure's class name (never its text: a requests
        error's text holds the address). ``done`` must not touch mpv: the
        thread knows nothing of whether mpv is still there."""
        job = SidecarFetch(url, path, verify=verify, total=total)

        def run():
            error = None
            try:
                job.run()
            except Exception as failure:
                error = type(failure).__name__
            finally:
                with self._lock:
                    if job in self._fetches:
                        self._fetches.remove(job)
            done(error)

        job.thread = threading.Thread(
            target=run, name="sidecar-%s" % index, daemon=True)
        with self._lock:
            self._fetches.append(job)
        job.thread.start()
        return job

    def in_flight(self):
        with self._lock:
            return len(self._fetches)

    def stop(self, wait=0.0):
        """Playback ended, or the app is going: every fetch in flight is
        canceled and the folder's files are deleted (a partial one can be
        `SIDECAR_LIMIT` large). With ``wait``, that many seconds at most for
        the threads to end. A file still held open is deleted by its own
        fetch as it ends. Answers whether no fetch is left running."""
        with self._lock:
            jobs = list(self._fetches)
            folder = self._folder
        for job in jobs:
            job.cancel("stopped")
        deadline = time.monotonic() + max(0.0, wait)
        for job in jobs:
            thread = job.thread
            if thread is None or thread is threading.current_thread():
                continue
            left = deadline - time.monotonic()
            if left > 0:
                thread.join(left)
        if folder is not None:
            try:
                held = os.listdir(folder)
            except OSError:
                held = []
            for name in held:
                discard(os.path.join(folder, name))
        return not any(job.thread is not None and job.thread.is_alive()
                       for job in jobs)


def discard(path):
    """Delete a sidecar's file; a missing one, or one still open, is not an
    error (its fetch deletes it as it ends)."""
    if not path:
        return
    try:
        os.remove(path)
    except OSError:
        pass


class Canceled(Exception):
    """A fetch ended by `SidecarFetch.cancel`: a stop, or its time limit."""


class SidecarFetch:
    """One sidecar on its way to a file, and the way to end it early.

    A read that waits on the server cannot be told to stop; closing its
    socket from here is what ends it. So the fetch's own connections are
    kept (`_hold`), which needs a session of our own making. Where that
    cannot be made (another urllib3), the fetch still runs and a cancel
    takes effect at the next chunk or the read's own timeout."""

    def __init__(self, url, path, verify=True, total=SIDECAR_TOTAL, get=None):
        self.url, self.path, self.verify = url, path, verify
        self.total = total
        self.thread = None
        self.reason = None
        self._get = get
        self._lock = threading.Lock()
        self._canceled = threading.Event()
        self._held = []

    @property
    def canceled(self):
        return self._canceled.is_set()

    def cancel(self, reason="canceled"):
        with self._lock:
            if self._canceled.is_set():
                return
            self.reason = reason
            self._canceled.set()
            held = list(self._held)
        for connection in held:
            _shut(connection)

    def _hold(self, connection):
        """A connection of this fetch, just made (the fetch's thread)."""
        with self._lock:
            self._held.append(connection)
            late = self._canceled.is_set()
        if late:
            _shut(connection)

    def _check(self):
        if self._canceled.is_set():
            raise Canceled(self.reason)

    def run(self):
        """``url``'s bytes into ``path``. Raises on anything but a whole 2xx
        answer, `Canceled` when it was ended; then no file is left."""
        partial = self.path + ".part"
        limit = threading.Timer(
            self.total, self.cancel,
            ("it took longer than %d s" % self.total,))
        limit.daemon = True
        limit.name = "sidecar-limit"
        limit.start()
        session = None
        try:
            self._check()
            get = self._get
            if get is None:
                session = _session(self)
                if session is not None:
                    get = session.get
                else:
                    import requests

                    get = requests.get
            with get(self.url, stream=True, timeout=SIDECAR_TIMEOUT,
                     verify=self.verify) as answer:
                self._check()
                answer.raise_for_status()
                size = 0
                with open(partial, "wb") as out:
                    for chunk in answer.iter_content(64 * 1024):
                        self._check()
                        size += len(chunk)
                        if size > SIDECAR_LIMIT:
                            raise ValueError(
                                "the sidecar is larger than %d bytes"
                                % SIDECAR_LIMIT)
                        out.write(chunk)
            self._check()
            os.replace(partial, self.path)
            if self._canceled.is_set():
                # ended between the last chunk and here: `stop` has emptied
                # the folder already, so this file is ours to take back
                discard(self.path)
                raise Canceled(self.reason)
            return self.path
        except Canceled:
            raise
        except Exception:
            if self._canceled.is_set():
                # the closed socket's error, not the server's
                raise Canceled(self.reason) from None
            raise
        finally:
            limit.cancel()
            discard(partial)
            if session is not None:
                try:
                    session.close()
                except Exception:
                    pass


def _shut(connection):
    """End a connection another thread may be reading. ``shutdown`` alone
    does not end a waiting read on Windows (measured); closing the handle
    does. ``sock.close()`` would not close it: the response's file object
    holds a reference, and the handle stays open until that goes. So the
    handle is taken off the socket object (which then holds none, and the
    reader's next look at it fails) and closed here."""
    sock = getattr(connection, "sock", None)
    if sock is None:
        return
    try:
        sock.shutdown(socket.SHUT_RDWR)
    except Exception:
        pass
    try:
        handle = sock.detach()
        if handle is not None and handle != -1:
            socket.close(handle)
    except Exception:
        pass


def _session(fetch):
    """A ``requests`` session whose connections ``fetch`` is told of, or
    None where this urllib3 has no place to ask for that. Nothing else
    differs from ``requests.get``: no header of ours, the same redirects,
    proxies and certificates."""
    try:
        import requests
        from requests.adapters import HTTPAdapter
        from urllib3.connection import HTTPConnection, HTTPSConnection
        from urllib3.connectionpool import (HTTPConnectionPool,
                                            HTTPSConnectionPool)

        def held(base):
            class Held(base):
                def connect(self):
                    super().connect()
                    fetch._hold(self)

            return Held

        class Plain(HTTPConnectionPool):
            ConnectionCls = held(HTTPConnection)

        class Tls(HTTPSConnectionPool):
            ConnectionCls = held(HTTPSConnection)

        pools = {"http": Plain, "https": Tls}

        class Adapter(HTTPAdapter):
            def init_poolmanager(self, *args, **kwargs):
                super().init_poolmanager(*args, **kwargs)
                self.poolmanager.pool_classes_by_scheme = pools

            def proxy_manager_for(self, *args, **kwargs):
                manager = super().proxy_manager_for(*args, **kwargs)
                manager.pool_classes_by_scheme = pools
                return manager

        session = requests.Session()
        session.mount("http://", Adapter())
        session.mount("https://", Adapter())
        return session
    except Exception:
        log.debug("no session of our own for a sidecar; a stop ends its "
                  "fetch at the next chunk", exc_info=True)
        return None


def quiet(read, write):
    """`QUIET` added to mpv's ``msg-level``, the rest of it kept (it is one
    option: mpv has no "append" for it). ``read()`` answers the option as a
    map, ``write(map)`` sets it. A refusal is logged: the name still holds,
    and only mpv's console after a failed load would name the address."""
    try:
        levels = dict(read() or {})
        levels.update(QUIET)
        write(levels)
        return True
    except Exception:
        log.warning("mpv did not take msg-level %s.", sorted(QUIET),
                    exc_info=True)
        return False


def no_ytdl(player):
    """`NO_YTDL` on ``player``. Appended, so the user's other script
    options stay. A refusal is logged."""
    try:
        player.command("change-list", "script-opts", "append", NO_YTDL)
        return True
    except Exception:
        log.warning("mpv did not take %s.", NO_YTDL, exc_info=True)
        return False


def fetch_sidecar(url, path, verify=True, get=None):
    """``url``'s bytes into ``path``. Raises on anything but a whole 2xx
    answer. No header of ours is sent: the address carries its credential,
    and a redirect's address is the server's to write."""
    return SidecarFetch(url, path, verify=verify, get=get).run()
