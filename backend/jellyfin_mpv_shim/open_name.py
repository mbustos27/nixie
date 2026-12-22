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
  carries a token is fetched by the backend (`fetch_sidecar`, on a thread
  of its own) and mpv is given the local file. ``requests`` sends the
  address's query nowhere but to that address, as mpv does.

What stays possible: a script of the user's own in mpv's config folder can
read ``stream-open-filename`` (before this it could read ``path``, and
``http-header-fields``).

Pure over a duck-typed player; tests/test_open_name.py.
"""

import logging
import os
import shutil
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
#: Query parameters that are the access token (Jellyfin reads both).
TOKEN_KEYS = frozenset({"apikey", "api_key"})
#: A sidecar larger than this is not ours to hold (text is a few hundred KB).
SIDECAR_LIMIT = 64 * 1024 * 1024
#: Connect, and the longest silence while reading: the server answers an
#: embedded track only after extracting it, which can take minutes
#: (docs/track-selection.md section 7).
SIDECAR_TIMEOUT = (10, 600)


def shown_name(url):
    """``url`` without its token parameters; ``url`` itself when it has
    none, or is not an http(s) address. The rest of the query is kept
    byte for byte, in order."""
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
            not in TOKEN_KEYS]
    if len(kept) == len(query.split("&")):
        return url
    out = head + ("?" + "&".join(kept) if kept else "")
    return out + hash_mark + fragment


def carries_token(url):
    return shown_name(url) != url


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
        self._seq = 0
        self._folder = None

    # -- the file --------------------------------------------------------

    def attach(self, player, script_path):
        """Load the script into a new mpv. A refusal is logged and means
        `load_name` answers the real address."""
        with self._lock:
            self._player, self._loaded = player, False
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
        address, else ``url``. ``read_ack()`` reads `ACK` from mpv."""
        name = shown_name(url)
        if name == url:
            return url
        with self._lock:
            if not self._loaded or self._player is not player:
                return url
            self._seq += 1
            ident = "%d-%d" % (os.getpid(), self._seq)
        try:
            player.command("script-message-to", CLIENT, "open-name", ident,
                           name, url)
        except Exception:
            log.info("mpv has no %s script; it is told the address as it is.",
                     CLIENT)
            return url
        asked = time.monotonic()
        deadline = asked + wait
        while True:
            try:
                if read_ack() == ident:
                    return name
            except Exception:
                pass    # not set yet, or an mpv without user-data
            if time.monotonic() >= deadline:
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


def fetch_sidecar(url, path, verify=True, get=None):
    """``url``'s bytes into ``path``. Raises on anything but a whole 2xx
    answer. No header of ours is sent: the address carries its credential,
    and a redirect's address is the server's to write."""
    if get is None:
        import requests

        get = requests.get
    with get(url, stream=True, timeout=SIDECAR_TIMEOUT,
             verify=verify) as answer:
        answer.raise_for_status()
        size = 0
        partial = path + ".part"
        with open(partial, "wb") as out:
            for chunk in answer.iter_content(64 * 1024):
                size += len(chunk)
                if size > SIDECAR_LIMIT:
                    raise ValueError("the sidecar is larger than %d bytes"
                                     % SIDECAR_LIMIT)
                out.write(chunk)
    os.replace(partial, path)
    return path
