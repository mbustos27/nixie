"""FluentFin MPV (devlogs, 2026-12-06): playback stalls, in the log.

The owner: "playback stops", while "nixie keeps working". The window is fine
and the video stops; they nudge it (pause and resume, seek, stop and play
again), and nothing at Information said any of it. This watches the mpv the
backend drives -- mpv's own window, or the in-process mpv over its IPC pipe:
both are this module's ``attach`` -- and logs:

- a stall: playing (not paused, not seeking, past the start) while
  ``time-pos`` does not move for ``STALL_S`` or more. A Warning when it
  begins, once more at ``STILL_S``, an Information line when it ends, with
  how long it lasted;
- a seek that has not finished after ``SEEK_STUCK_S`` (the review, 1.12.2):
  mpv keeps ``seeking`` on until playback restarts, and libmpv's curl stream
  never gives up on a silent connection, so a seek into one waits for ever
  (measured: ``seeking`` on for the whole silence, the cache empty). A
  Warning with the same facts, and an Information line when it finishes;
- its kind (``kind_of``): waiting on the stream; a stuck picture (the sound
  moving, the picture not); a decoder or output hang (both stopped with the
  cache full);
- what was done in the ``NUDGE_S`` after it (pause and resume, seeks, a stop,
  a new play) and whether playback moved again after it;
- the stream's warnings mpv logged in the play (a retry's count and byte
  offset): mpv reads far ahead, so the break that starves it is often logged
  long before the stall, while the file opens or seconds into the play.

Logs only, but for one thing (1.12.3 play, the play row's "Decided 4:56 PM"):
a stall waiting on the stream with no bytes coming in for ``SILENT_S`` is a
silent connection, which libmpv's curl never gives up on (measured: 300 s on
one request) and FFmpeg's http only after 60 s. No bytes coming in: mpv's
input rate 0, or the same as at the last look with the forward cache not
growing (libmpv's curl keeps its last rate in a silence); a live link whose
rate moves is never silent, whatever the cache does. A stuck seek waits
``SEEK_SILENT_S`` from the seek (a transcode starts again at the new spot).
The watch asks for the play to be reopened where it is (``on_silent``, the
bridge's: a restart keeping the tracks), at most ``MAX_REOPENS`` times in a
row (a reopen whose play has not moved within ``REOPEN_WAIT_S`` of its file
loading counts as silent again; one still opening, or queued, is waited
for: ``BUSY``), then gives up once (``on_give_up``: a plain message).
``RECOVERED_S`` of playing after the last reopen (short rebuffers between
included), or another play (``new_viewing``, the bridge's for every start
that is not a restart), starts the count again. Never while paused.

Never a title, a path, a URL or an id. Out of ``player`` so its tests need
no mpv (importing ``player`` builds one); every reading and every decision is
on the watch's own thread, and mpv's callbacks only queue what happened.
"""

import collections
import logging
import re
import threading
import time

log = logging.getLogger("stall")

#: time-pos still this long while playing is a stall.
STALL_S = 2.0
#: A stall still going this long is said once more.
STILL_S = 15.0
#: What is done this long after a stall (from its end) is said, as a nudge.
NUDGE_S = 60.0
#: How often time-pos is read while a file plays.
POLL_S = 0.5
#: A forward step of time-pos between two reads that counts as playing on
#: (a seek jumps further, or back), on top of the time between the reads
#: times the speed (a late look, a slow answer from mpv, a fast speed).
MOVE_MAX_S = 4.0
#: A look this late after the last (the PC slept, the thread waited): what
#: happened in the gap is unknown, so the stall's 2 s start again from it.
LATE_S = 4.0
#: A seek still not finished this long is a stall.
SEEK_STUCK_S = 15.0
#: Cache ahead (s) at or past which a stall with both stopped is a hang.
CACHE_FULL_S = 1.0
# 1.12.3 play: the reopen after a silent stream
#: A stall (or a stuck seek) waiting on the stream with no bytes coming in
#: (`_silent`, `StallWatch._check_silent`) this long is a silent
#: connection: the play is reopened.
SILENT_S = 10.0
#: A stuck seek is reopened only this long after the seek began (and
#: `SILENT_S` silent): a seek on a transcode has the server start its
#: encoder again at the new spot, and a reopen at the seek's 15 s killed the
#: encoder it was waiting for (the review, 1.12.3).
SEEK_SILENT_S = 30.0
#: A reopen whose play has not moved this long after its file loaded (or,
#: never loading, after it was asked) failed.
REOPEN_WAIT_S = 20.0
#: A reopen the bridge could not ask yet (``BUSY``: a start, or the last
#: reopen, still under way) is asked again this long later, counting none.
BUSY_WAIT_S = 5.0
#: Reopens in a row before the watch gives up.
MAX_REOPENS = 3
#: This much playing after the last reopen (short rebuffers between
#: included) ends the run of reopens.
RECOVERED_S = 60.0
#: ``on_silent``'s answers: the reopen was asked; or not yet, a start or the
#: last reopen still under way (anything false: nothing plays to reopen).
ASKED = "asked"
BUSY = "busy"

STREAM = "waiting on the stream"
PICTURE = "a stuck picture"
HANG = "a decoder or output hang"

#: Read when a stall begins, when it is said again and when it ends.
FACT_PROPERTIES = (
    "cache-buffering-state", "demuxer-cache-duration", "demuxer-cache-state",
    "frame-drop-count", "decoder-frame-drop-count", "vo-delayed-frame-count",
)
_FRAME_COUNTS = (
    ("frame-drop-count", "dropped"),
    ("decoder-frame-drop-count", "decoder-dropped"),
    ("vo-delayed-frame-count", "delayed"),
)

#: The stream's modules (mpv's log prefixes, any part of one) whose warnings
#: a stall counts: not FFmpeg's decoders (``ffmpeg/video``, ``ffmpeg/audio``).
STREAM_PREFIXES = ("curl", "stream", "cache", "demux", "lavf", "mkv", "ffmpeg")
_DECODER_PREFIXES = ("ffmpeg/video", "ffmpeg/audio")


def is_stream_prefix(prefix):
    """Whether a log line's prefix is one of the stream's modules."""
    prefix = str(prefix or "")
    if prefix in _DECODER_PREFIXES:
        return False
    return any(part in STREAM_PREFIXES for part in prefix.split("/"))
#: A retry's count and byte offset, as mpv's curl stream and FFmpeg's http
#: say them (measured: mpv master's curl, 0.40's FFmpeg).
_RETRY_LINES = (
    re.compile(r"retrying \(#(?P<n>\d+)\) from (?P<at>\d+)"),
    re.compile(r"Will reconnect at (?P<at>\d+) in \d+ second"),
)


def _number(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    if value != value or value in (float("inf"), float("-inf")):
        return None
    return value


def read_property(player, name):
    """One property of ``player``, None when mpv has no answer. libmpv
    reads in this process (``_get_property``, any name); the external
    backend asks over its IPC (``get_property``). As ``quality``'s, without
    importing it."""
    try:
        getter = getattr(type(player), "_get_property", None)
        if getter is not None:
            return getter(player, name)
        return player.command("get_property", name)
    except Exception:
        return None


def kind_of(facts, sound_moving):
    """The stall's kind: the sound moving while the picture is not is a stuck
    picture; a cache that ran dry (mpv paused for it, an underrun, under a
    second ahead) is waiting on the stream; both stopped with the cache full
    is a decoder or output hang."""
    if sound_moving:
        return PICTURE
    state = facts.get("demuxer-cache-state")
    state = state if isinstance(state, dict) else {}
    ahead = _number(facts.get("demuxer-cache-duration"))
    if ahead is None:
        ahead = _number(state.get("cache-duration"))
    buffering = _number(facts.get("cache-buffering-state"))
    if (facts.get("paused-for-cache") is True or state.get("underrun") is True
            or (ahead is not None and ahead < CACHE_FULL_S)
            or (buffering is not None and buffering < 100)):
        return STREAM
    if ahead is None:
        # nothing says the cache is full: the stream is the likelier
        return STREAM
    return HANG


def _yes(value):
    return "?" if value is None else ("yes" if value else "no")


def _bytes(value):
    value = _number(value)
    if value is None:
        return "?"
    if value >= 1048576:
        return "%.1f MB" % (value / 1048576.0)
    if value >= 1024:
        return "%.0f KB" % (value / 1024.0)
    return "%d B" % value


def describe(facts, sound_moving, frames_from=None):
    """The facts a stall line carries: the cache's, the frames' (since the
    file began, or ``+N`` since ``frames_from``) and the sound's."""
    state = facts.get("demuxer-cache-state")
    state = state if isinstance(state, dict) else {}
    ahead = _number(facts.get("demuxer-cache-duration"))
    buffering = _number(facts.get("cache-buffering-state"))
    parts = [
        "paused-for-cache %s" % _yes(facts.get("paused-for-cache")),
        "buffering %s" % ("?" if buffering is None else "%d%%" % buffering),
        "cache %s ahead" % ("?" if ahead is None else "%.1f s" % ahead),
        "underrun %s" % _yes(state.get("underrun")),
        "eof %s" % _yes(state.get("eof")),
        "last input rate %s/s" % _bytes(state.get("raw-input-rate")),
        "forward %s" % _bytes(state.get("fw-bytes")),
    ]
    frames = []
    for name, said in _FRAME_COUNTS:
        now = _number(facts.get(name))
        if now is None:
            frames.append("%s ?" % said)
        elif frames_from is not None and _number(frames_from.get(name)) is not None:
            frames.append("%s +%d" % (said, now - frames_from[name]))
        else:
            frames.append("%s %d" % (said, now))
    parts.append("frames " + ", ".join(frames))
    parts.append("sound %s" % (
        "?" if sound_moving is None else "moving" if sound_moving else "stopped too"))
    return "; ".join(parts)


def _at(seconds):
    if seconds is None:
        return "?"
    seconds = int(max(0, seconds))
    return "%d:%02d:%02d" % (seconds // 3600, seconds // 60 % 60, seconds % 60)


def _cache_state(facts):
    state = facts.get("demuxer-cache-state")
    return state if isinstance(state, dict) else {}


def _dry(facts):
    """1.12.3 play: the cache not full (under `CACHE_FULL_S` ahead, or not
    known)."""
    ahead = _number(facts.get("demuxer-cache-duration"))
    if ahead is None:
        ahead = _number(_cache_state(facts).get("cache-duration"))
    return ahead is None or ahead < CACHE_FULL_S


def _forward_bytes(facts):
    """1.12.3 play: the bytes the cache holds ahead (``fw-bytes``)."""
    return _number(_cache_state(facts).get("fw-bytes"))


def _input_rate(facts):
    """1.12.3 play: mpv's input rate (``raw-input-rate``, bytes a second)."""
    return _number(_cache_state(facts).get("raw-input-rate"))


def _silent(facts):
    """1.12.3 play: no bytes coming in (raw input 0) and the cache not full:
    what a silent connection looks like on one look. Unknown is not silent.
    (libmpv 0.42's curl stream keeps its last rate while nothing arrives:
    `StallWatch._check_silent` also takes a rate unchanged since the last
    look, with the forward cache not growing.)"""
    return _input_rate(facts) == 0 and _dry(facts)


class _Stall:
    __slots__ = ("began", "pos", "kind", "facts", "retries", "said_still",
                 "nudges", "last_nudge", "ended", "how", "moved_again", "seek",
                 "silent_since", "reopened", "forward", "rate")

    def __init__(self, began, pos, kind, facts, retries, seek=False):
        self.began = began
        self.pos = pos
        self.kind = kind
        self.facts = facts
        self.retries = retries
        self.seek = seek
        # a stuck seek is first said at 15 s: no second line
        self.said_still = seek
        self.nudges = collections.Counter()
        self.last_nudge = None
        self.ended = None
        self.how = None
        self.moved_again = None
        # 1.12.3 play: silent from when it began (its first look said so),
        # until a look that saw bytes; and whether it asked for a reopen
        self.silent_since = began if (kind == STREAM and _silent(facts)) \
            else None
        self.reopened = False
        #: the forward cache's bytes and mpv's input rate at the last look
        #: (`_check_silent`)
        self.forward = _forward_bytes(facts)
        self.rate = _input_rate(facts)


class StallWatch:
    """The watch. ``attach`` it to each mpv the backend builds; the player's
    handlers tell it of a file loaded (``file_loaded``), a file ended
    (``file_ended``) and each mpv log line (``note_log``)."""

    def __init__(self, clock=time.monotonic, logger=None):
        self._clock = clock
        self._log = logger or log
        self._events = collections.deque()
        self._wake = threading.Event()
        self._thread = None
        self._read = lambda name: None
        self._player = None
        # watching an mpv (the external backend's); nothing is queued before
        self._on = False
        # the watch thread's own (``step``), never touched elsewhere
        self.paused = False
        self.seeking = False
        self.cache_paused = False
        self.at_end = False
        self.idle = True
        self.loaded = False
        self.speed = 1.0
        self._seek_at = None      # when the seek going on began
        self._look_at = None      # the last look's time
        self._item = None
        self._starting = False
        self._pos = None
        self._sound = None
        self._sound_at = None
        self._moved_at = None
        self._clear_at = None
        self._was_seeking = False
        self._retries = 0
        self._play_base = 0       # _retries when this play's opening began
        self._last_retry = None
        self._stall = None
        self._after = None
        self._stopped_item = None
        # 1.12.3 play: the reopen after a silent stream. ``on_silent(n)``
        # asks for the n-th reopen in a row (``ASKED`` or True: asked;
        # ``BUSY``: not yet) and ``on_give_up()`` says there will be no
        # more; both called on the watch's thread, so they only queue (the
        # bridge's)
        self.on_silent = None
        self.on_give_up = None
        self._reopens = 0           # in a row
        # a wait under way, until the play moves: from when, and how long
        # (a reopen asked: `REOPEN_WAIT_S`, again from its file loading; a
        # busy answer: `BUSY_WAIT_S`)
        self._reopen_at = None
        self._reopen_wait_s = REOPEN_WAIT_S
        # a reopen asked whose file has not loaded yet (its wait is armed
        # again when it does, even after the old file moved meanwhile)
        self._reopen_pending = False
        # the last answer was busy: its reason, asked again with it
        self._busy_why = None
        self._busy_said = False
        self._played = 0.0          # playing since the last reopen (s)
        self._gave_up = False

    # -- what mpv and the player say (any thread: queued only) -------------

    def _push(self, what, value=None):
        if not self._on and what != "mpv":
            return
        self._events.append((self._clock(), what, value))
        self._wake.set()

    def file_loaded(self, item=None):
        """A file loaded (mpv's file-loaded); ``item`` tells a play of the
        same title again from another in the nudge's words (compared only,
        never logged). Only the words: the player hands the item it had
        before the load (``_video`` is set after it), the outgoing one for a
        new item, so the run of reopens follows `new_viewing` instead."""
        self._push("loaded", item)

    def file_ended(self, reason):
        """A file ended (mpv's end-file), with its reason (stop, eof, error,
        quit, redirect, or None)."""
        self._push("ended", reason)

    def new_viewing(self):
        """1.12.3 play: a start that is not a restart (the bridge's play
        hook: a ``play``, a next or previous item, an auto-advance): the run
        of reopens starts again, the same title included. A restart (a
        reopen, a track or quality change) goes on with it."""
        self._push("viewing")

    def note_log(self, level, prefix, text):
        """One of mpv's log lines: a warning or worse from the stream's
        modules is counted for the play it falls in (from the last one's end:
        a stream's opening is the next play's), with a retry's count and byte
        offset."""
        if level not in ("fatal", "error", "warn") or not is_stream_prefix(prefix):
            return
        prefix = str(prefix)
        text = str(text or "")
        for pattern in _RETRY_LINES:
            found = pattern.search(text)
            if found:
                self._push("retry", (prefix, found.groupdict().get("n"),
                                     found.group("at")))
                return
        self._push("retry", (prefix, None, None))

    def _flag(self, what):
        return lambda _name, value: self._push(what, value)

    def attach(self, player):
        """Follows ``player`` (a new mpv: what the last one said is
        forgotten) and starts the watch's thread once.

        Only the external backend (python-mpv-jsonipc: mpv's own window, or
        the in-process mpv over its pipe -- the bridge's two). libmpv is
        never read from this thread: python-mpv's terminate() clears the
        handle before the core says it is shut down, and a read in that
        window hands NULL to mpv_get_property, which no except can catch
        (mpris.py's _position_us)."""
        self._push("mpv", None)
        self._player = player
        if not hasattr(type(player), "bind_property_observer"):
            self._on = False
            self._read = lambda name: None
            self._log.debug("[stall] not watched: a libmpv player")
            return
        self._on = True
        self._read = lambda name: read_property(player, name)
        from .mpv_events import observe

        for prop, what in (("pause", "pause"), ("seeking", "seeking"),
                           ("paused-for-cache", "cache"),
                           ("eof-reached", "eof"), ("idle-active", "idle"),
                           ("speed", "speed")):
            try:
                observe(player, prop, self._flag(what))
            except Exception:
                self._log.debug("[stall] could not follow %s", prop,
                                exc_info=True)
        if self._thread is None:
            self._thread = threading.Thread(target=self._run,
                                            name="stall-watch", daemon=True)
            self._thread.start()

    # -- the watch's thread ------------------------------------------------

    def _run(self):
        while True:
            if self.loaded and not self.idle:
                timeout = POLL_S
            elif self._stall is not None or self._after is not None:
                timeout = 1.0
            else:
                timeout = None
            self._wake.wait(timeout)
            self._wake.clear()
            try:
                self.step()
            except Exception:
                self._log.debug("[stall] a step failed", exc_info=True)

    def step(self, pos=None, sound=None, read=True):
        """One look: what happened since the last, then time-pos and the
        sound's position (read from mpv while a file plays, unless given)."""
        self._drain()
        now = asked = self._clock()
        if read and self.loaded and not self.idle and not self.paused:
            pos = _number(self._read("time-pos"))
            sound = _number(self._read("audio-pts"))
            now = self._clock()
        elif read:
            pos, sound = self._pos, self._sound
        self._look(now, pos, sound, asked)

    def _drain(self):
        while self._events:
            at, what, value = self._events.popleft()
            self._apply(at, what, value)

    def _apply(self, at, what, value):
        if what == "pause":
            value = bool(value)
            if value != self.paused:
                self.paused = value
                if not value:
                    self._clear_at = at
                if self.loaded and not self._starting:
                    self._nudge(at, "paused" if value else "resumed")
        elif what == "seeking":
            value = bool(value)
            if value != self.seeking:
                self.seeking = value
                if value:
                    self._was_seeking = True
                    self._seek_at = at
                    if self.loaded and not self._starting:
                        self._nudge(at, "a seek")
                else:
                    self._clear_at = at
                    self._seek_at = None
                    if self._stall is not None and self._stall.seek:
                        self._end(at, None)     # playback restarted
        elif what == "speed":
            value = _number(value)
            self.speed = value if value is not None and value > 0 else 1.0
        elif what == "cache":
            self.cache_paused = bool(value)
        elif what == "eof":
            self.at_end = bool(value)
            if self.at_end and self._stall is not None:
                self._end(at, "at the file's end")
        elif what == "idle":
            self.idle = bool(value)
        elif what == "loaded":
            self.loaded, self.at_end, self.idle = True, False, False
            self._starting = True
            self._pos = self._sound = self._sound_at = None
            self._moved_at = self._clear_at = at
            self._nudge(at, "a new play of the same title"
                        if value is not None and value == self._stopped_item
                        else "a new play")
            if self._reopen_pending or self._reopen_at is not None:
                # 1.12.3 play (the review): the reopen's file loaded (or a
                # restart's, the stream silent): its wait counts from here,
                # not from the ask -- a PlaybackInfo over 20 s refused the
                # next one, and a file that never moved then sat "starting"
                # (no stall while it starts) frozen with no word
                self._reopen_pending = False
                self._busy_said, self._busy_why = False, None
                self._reopen_at = at
                self._reopen_wait_s = REOPEN_WAIT_S
            self._item = value
        elif what == "ended":
            reason = str(value) if value else "unknown"
            if self.loaded:
                if self._stall is not None:
                    self._nudge(at, "the play ended (%s)" % reason, say=False)
                    self._end(at, "the play ended (%s)" % reason)
                else:
                    self._nudge(at, "the play ended (%s)" % reason)
            self._stopped_item = self._item
            self.loaded = False
            self._starting = False
            self._new_play_warnings()
        elif what == "viewing":
            self._reopens_over()        # 1.12.3 play
        elif what == "retry":
            self._retries += 1
            prefix, n, offset = value
            self._last_retry = "%s%s%s" % (
                prefix, " #%s" % n if n else "",
                " from byte %s" % offset if offset else "")
        elif what == "mpv":
            # a new mpv: what the last one said is over
            if self._stall is not None:
                self._end(at, "mpv was replaced")
            self.loaded, self.paused, self.seeking = False, False, False
            self.cache_paused, self.at_end, self.idle = False, False, True
            self.speed, self._seek_at = 1.0, None
            self._new_play_warnings()
            self._reopens_over()        # 1.12.3 play

    def _look(self, now, pos, sound, asked=None):
        self._look_inner(now, pos, sound, asked)
        self._reopen_wait(now)      # 1.12.3 play

    def _look_inner(self, now, pos, sound, asked=None):
        last, self._look_at = self._look_at, now
        self._close_after(now)
        if not self.loaded or self.idle:
            self._pos, self._sound = pos, sound
            return
        # the review (1.12.2): a look that came late (a sleep, a slow answer
        # from mpv) or a fast speed moves time-pos further than MOVE_MAX_S
        passed = 0.0 if last is None else max(0.0, now - last)
        step_max = MOVE_MAX_S + passed * max(self.speed, 1.0)
        if last is not None and (now if asked is None else asked) - last >= LATE_S:
            # nothing was watched in the gap: the clocks start again here
            self._clear_at = now
            if self._seek_at is not None:
                self._seek_at = now
        compare = not self._was_seeking and not self.seeking
        moved = (compare and pos is not None and self._pos is not None
                 and 0 < pos - self._pos <= step_max)
        if (sound is not None and self._sound is not None
                and 0 < sound - self._sound <= step_max):
            self._sound_at = now
        self._pos, self._sound = pos, sound
        if not self.seeking:
            self._was_seeking = False
        if moved:
            self._moved_at = now
            self._moved_on(now, passed)     # 1.12.3 play
            if self._starting:
                self._starting = False
                if self._after is not None and self._after.moved_again is None:
                    self._after.moved_again = now
                    self._log.info(
                        "[stall] playback moved again, in a new play, %.1f s "
                        "after the stall began", now - self._after.began)
            if self._stall is not None:
                self._end(now, None)
            return
        if self._stall is not None:
            self._check_silent(now)     # 1.12.3 play
            if (self._stall is not None and not self._stall.said_still
                    and now - self._stall.began >= STILL_S):
                self._still(now)
            return
        if self._starting or self.at_end:
            return
        if self.seeking:
            # mpv's seeking stays on until playback restarts (paused or not)
            if self._seek_at is not None and now - self._seek_at >= SEEK_STUCK_S:
                self._begin(now, self._seek_at, seek=True)
            return
        if self.paused:
            return
        since = max(self._moved_at or now, self._clear_at or now)
        if now - since >= STALL_S:
            self._begin(now, since)

    def _sound_moving(self, now):
        if self._sound is None:
            return None
        return self._sound_at is not None and now - self._sound_at <= 2 * POLL_S

    def _facts(self):
        facts = {name: self._read(name) for name in FACT_PROPERTIES}
        facts["paused-for-cache"] = self.cache_paused
        return facts

    def _new_play_warnings(self):
        """The next play's stream warnings start here (its opening is in it)."""
        self._play_base = self._retries
        self._last_retry = None

    def _retry_note(self, stall, during=True):
        """The play's stream warnings, how many came in the stall
        (``during``), and the last one."""
        count = self._retries - self._play_base
        if count <= 0:
            return "stream warnings 0"
        note = "stream warnings %d in this play" % count
        if during:
            note += ", %d in the stall" % (self._retries - stall.retries)
        return "%s, the last %s" % (note, self._last_retry)

    def _begin(self, now, since, seek=False):
        if self._after is not None:
            self._close_after(now, force=True)
        facts = self._facts()
        sound = self._sound_moving(now)
        stall = _Stall(since, self._pos, kind_of(facts, sound), facts,
                       self._retries, seek)
        self._stall = stall
        if seek:
            self._log.warning(
                "[stall] a seek has not finished after %.1f s, at %s: %s (%s; %s)",
                now - since, _at(stall.pos), stall.kind, describe(facts, sound),
                self._retry_note(stall, during=False))
            return
        self._log.warning(
            "[stall] playback stopped at %s, %.1f s ago: %s (%s; %s)",
            _at(stall.pos), now - since, stall.kind, describe(facts, sound),
            self._retry_note(stall, during=False))

    def _still(self, now):
        stall = self._stall
        stall.said_still = True
        facts = self._facts()
        sound = self._sound_moving(now)
        kind = kind_of(facts, sound)
        self._log.warning(
            "[stall] still stopped after %.0f s: %s%s (%s; %s)",
            now - stall.began, kind,
            "" if kind == stall.kind else ", began as %s" % stall.kind,
            describe(facts, sound, stall.facts),
            self._retry_note(stall))

    def _end(self, now, how):
        stall, self._stall = self._stall, None
        stall.ended = now
        stall.how = how
        lasted = now - stall.began
        if how is None:
            stall.moved_again = now
            facts = self._facts()
            last = stall.last_nudge
            self._log.info(
                "[stall] %s after %.1f s (%s; %s; %s; %s)",
                "the seek finished" if stall.seek else "playback moved again",
                lasted, stall.kind,
                "on its own" if last is None
                else "%.1f s after %s" % (now - last[0], last[1]),
                describe(facts, self._sound_moving(now), stall.facts),
                self._retry_note(stall))
        else:
            self._log.info(
                "[stall] over after %.1f s: %s; %s (%s; %s)",
                lasted, how,
                "the seek never finished" if stall.seek else "it never moved again",
                stall.kind, self._retry_note(stall))
        self._after = stall

    def _nudge(self, at, what, say=True):
        """Something done during a stall or in the minute after it: counted
        for the minute's line, and said now (``say``)."""
        stall = self._stall or self._after
        if stall is None:
            return
        stall.nudges[what] += 1
        stall.last_nudge = (at, what)
        if not say:
            return
        if self._stall is not None:
            where = "%.1f s into the stall (still stopped)" % (at - stall.began)
        else:
            where = "%.1f s after the stall ended%s" % (
                at - stall.ended,
                " (it never moved again)" if stall.moved_again is None else "")
        self._log.info("[stall] nudge: %s, %s", what, where)

    def _close_after(self, now, force=False):
        stall = self._after
        if stall is None or (not force and now - stall.ended < NUDGE_S):
            return
        self._after = None
        done = ", ".join("%s x%d" % (what, n)
                         for what, n in sorted(stall.nudges.items()) if n)
        self._log.info(
            "[stall] the minute after a stall (%s): %s; playback moved again: "
            "%s", stall.kind, done or "nothing done",
            "no" if stall.moved_again is None
            else "yes, %.1f s after it began" % (stall.moved_again - stall.began))

    # -- 1.12.3 play: the reopen after a silent stream ----------------------

    def _check_silent(self, now):
        """A look during a stall: silent (no bytes coming in, the cache not
        full) for `SILENT_S` asks for a reopen, once per stall; a stuck seek
        also waits `SEEK_SILENT_S` from the seek. No bytes coming in: mpv's
        input rate 0, or the same as at the last look with the forward cache
        no bigger -- libmpv 0.42's curl stream keeps its last rate while
        nothing arrives (measured 2026-12-06; the gate's stall-seek, 8 Dec:
        "last input rate 919 B/s", forward 7 KB, all 25 s of a silence). A
        rate that moves is a live link (the review, 1.12.3: a slow one
        bringing a big 4K keyframe grows no forward cache until it is
        whole), whatever the cache does. Never while paused, nor for a stuck
        picture (the sound moving)."""
        stall = self._stall
        if stall is None or stall.reopened or self.on_silent is None:
            return
        if self.paused or stall.kind == PICTURE:
            stall.silent_since = None
            return
        facts = {name: self._read(name) for name in (
            "demuxer-cache-state", "demuxer-cache-duration")}
        forward, before = _forward_bytes(facts), stall.forward
        if forward is not None:
            stall.forward = forward
        rate, rate_before = _input_rate(facts), stall.rate
        stall.rate = rate
        grew = forward is not None and before is not None and forward > before
        stale = rate is not None and rate == rate_before
        if grew or not _dry(facts) or not (rate == 0 or stale):
            stall.silent_since = None
            return
        if stall.silent_since is None:
            stall.silent_since = now
        if now - stall.silent_since < SILENT_S:
            return
        if stall.seek and now - stall.began < SEEK_SILENT_S:
            return
        stall.reopened = True
        self._silent_stream("no bytes for %.0f s" % (
            now - stall.silent_since), now)

    def _silent_stream(self, why, now):
        """Asks for the next reopen in a row, or gives up once. A ``BUSY``
        answer (a start, or the last reopen, still under way) counts none
        and asks again `BUSY_WAIT_S` later."""
        self._reopen_at = None
        if self._reopens >= MAX_REOPENS:
            if not self._gave_up:
                self._gave_up = True
                self._log.warning(
                    "[stall] the stream is still silent (%s) after %d reopens "
                    "in a row: no more reopens", why, MAX_REOPENS)
                self._call(self.on_give_up)
            return
        attempt = self._reopens + 1
        answer = self._call(self.on_silent, attempt)
        if answer == BUSY:
            (self._log.debug if self._busy_said else self._log.info)(
                "[stall] the stream is silent (%s), and a start is still "
                "under way: reopening it is asked again in %.0f s", why,
                BUSY_WAIT_S)
            self._busy_said = True
            self._busy_why = why
            self._reopen_at, self._reopen_wait_s = now, BUSY_WAIT_S
            return
        self._busy_said, self._busy_why = False, None
        if answer:
            self._log.warning(
                "[stall] the stream is silent (%s): reopening the play where "
                "it is (%d of %d)", why, attempt, MAX_REOPENS)
            self._reopens = attempt
            self._reopen_pending = True
            self._reopen_at, self._reopen_wait_s = now, REOPEN_WAIT_S
            self._played = 0.0
        else:
            self._log.info("[stall] the stream is silent (%s), and nothing "
                           "plays to reopen", why)

    def _reopen_wait(self, now):
        """After each look: a reopen whose play has not moved within
        `REOPEN_WAIT_S` of its file loading (paused time not counted) is
        silent again; a busy answer is asked again after `BUSY_WAIT_S`."""
        if self._reopen_at is None:
            return
        if self.paused:
            self._reopen_at = now
            return
        if now - self._reopen_at >= self._reopen_wait_s:
            self._silent_stream(
                self._busy_why if self._busy_why is not None
                else "the reopened play has not moved for %.0f s"
                % REOPEN_WAIT_S, now)

    def _moved_on(self, now, passed):
        """Playback moved: no wait goes on; `RECOVERED_S` of playing since
        the last reopen, counted across short stalls, ends the run of
        reopens (the review, 1.12.3: a 2 s rebuffer started the minute
        again, and a long play with a few never got its count back)."""
        self._reopen_at = None
        self._busy_said, self._busy_why = False, None
        if not self._reopens and not self._gave_up:
            return
        self._played += min(max(passed, 0.0), LATE_S)
        if self._played >= RECOVERED_S:
            self._log.info("[stall] played on for %.0f s since the last "
                           "reopen: the run of reopens is over", RECOVERED_S)
            self._reopens_over()

    def _reopens_over(self):
        self._reopens = 0
        self._reopen_at = None
        self._reopen_wait_s = REOPEN_WAIT_S
        self._reopen_pending = False
        self._busy_said, self._busy_why = False, None
        self._played = 0.0
        self._gave_up = False

    def _call(self, hook, *args):
        if hook is None:
            return False
        try:
            answer = hook(*args)
            return answer if answer in (ASKED, BUSY) else bool(answer)
        except Exception:
            self._log.warning("[stall] the reopen hook failed", exc_info=True)
            return False


#: The backend's one watch.
WATCH = StallWatch()
