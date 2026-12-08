"""FluentFin MPV (1.12.3 logs): a cancelled start's echoes, in the log.

Back while a video is starting sends ``stop``; mpv is still opening the
stream, the stop cuts it, and the demuxer says so: "Expected element ... not
found", "corrupted STTS atom", "avformat_open_input() failed". Logged as mpv
said them (error, warn), they read as a broken file after every cancelled
start. For ``ECHO_S`` after a ``stop`` that cancelled a start, until the next
``play``, the demuxer's and the stream's warnings and errors are logged at
info, saying what they are. Anything else -- a load that fails with no stop,
mpv's own player lines -- keeps its level.

Logs only: the lines still count where they counted (``last_mpv_error``, the
stream-failure check); only the level and the words change. Out of
``player`` so its tests need no mpv (importing ``player`` builds one).
"""

import threading
import time

#: How long after a cancelled start mpv's demuxer lines are its side effect.
#: The cut stream fails within a second; a stalled network read, a few.
ECHO_S = 10.0

#: What the line says it is.
NOTE = "after a cancelled start: its side effect, not a fault"

#: mpv's levels that are raised to the log as warnings or errors.
_LOUD = ("fatal", "error", "warn")

#: mpv's demuxer and stream modules (and FFmpeg's, all "ffmpeg..."): the ones
#: that read the stream a stop cuts.
_DEMUXERS = ("lavf", "mkv", "demux", "file", "cache", "stream", "curl")


def is_demuxer(prefix):
    """Whether an mpv log prefix is a demuxer's, a stream's or FFmpeg's."""
    if not prefix:
        return False
    prefix = str(prefix)
    return (prefix.startswith("ffmpeg")
            or prefix in _DEMUXERS
            or prefix.startswith("demux/")
            or prefix.startswith("stream/"))


class Echoes:
    """The window after a cancelled start (``cancelled``), closed by the
    next start (``starting``) or after ``ECHO_S``."""

    def __init__(self, clock=time.monotonic):
        self._clock = clock
        self._lock = threading.Lock()
        self._until = None

    def cancelled(self):
        """A ``stop`` cancelled a start: its echoes come now."""
        with self._lock:
            self._until = self._clock() + ECHO_S

    def starting(self):
        """A new start: its own lines are its own."""
        with self._lock:
            self._until = None

    def note(self, level, prefix):
        """What a loud demuxer line in the window is (``NOTE``), else None:
        the line is logged as mpv said it."""
        if level not in _LOUD or not is_demuxer(prefix):
            return None
        with self._lock:
            until = self._until
        if until is None or self._clock() >= until:
            return None
        return NOTE


#: The backend's: the bridge opens and closes it, the mpv log handler reads it.
ECHOES = Echoes()
