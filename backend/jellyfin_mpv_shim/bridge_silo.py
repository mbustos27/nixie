"""1.11 (silo, S6): a Silo server's requests go to the UI (BRIDGE.md section 7).

On a server ``connect`` names ``"kind": "silo"`` the backend holds no Silo
token (B3's rule) and makes no request of its own. `make_client` builds a
client whose ``jellyfin`` is a `SiloForwarder`:

- each request the shim makes that Silo has an answer for is a
  ``server_call`` event, and the UI's ``server_result`` command is the
  answer (`ServerCalls`: the call ids, at most `MAX_IN_FLIGHT` in flight,
  the timeouts, a connect's retirement and the shutdown's deadline);
- the requests that have nothing to say on Silo are answered here (the
  Playing report, media segments, display preferences, ancestors, the end of
  a transcode, chapter images, trickplay tiles, the user's policy);
- anything else is refused: logged as an error by name, counted in
  `REFUSED`, never sent, and raised to the caller as a failed request.

The client's own HTTP layer refuses every request too, and it builds no
``Authorization`` header, so nothing of this process reaches the server.

The forwarder is also the client's ``bridge_guard`` (`bridge_http`): its
``last_status`` (per calling thread) and ``retire`` are what `watch_stops`,
`watch_refusals`, `check_play_info` and a server switch read, so those work
unchanged on both kinds.

The ``media.py`` branch reads `is_silo`, `plan_of`, `stream_url`,
`note_plan`, `play_method_of`, `offset_of`, `play_info_extra`, `note_asked`,
`item_time` and `stream_time` (BRIDGE.md section 7, "What the backend sends,
and does with the answer").

No shim imports: the apiclient's exception, the protocol module and the
standard library.
"""

import collections
import functools
import logging
import math
import re
import threading
import time
import urllib.parse

from . import bridge_protocol as proto

log = logging.getLogger("bridge")

KIND_SILO = proto.KIND_SILO

#: The apiclient's own request timeout (``http.timeout``), and the UI's one
#: refresh and replay on top of it: a call's ``timeoutMs`` (BRIDGE.md
#: section 7).
REQUEST_TIMEOUT = 30.0
UI_RETRY = 5.0

#: The bounds of ``timeoutMs``.
MIN_TIMEOUT_MS = 1000
MAX_TIMEOUT_MS = 120000

#: Calls in flight per backend; the next waits, unsent, for one to end.
MAX_IN_FLIGHT = 8

#: How long a call of a retired connection is still waited for, from the
#: later of the retirement and its own start (as `bridge_http.RETIRED_WAIT`).
RETIRED_WAIT = 2.0

#: How often a waiting caller looks at the retirement, the deadline and the
#: input's end.
_POLL = 0.05

# The error codes of BRIDGE.md section 7.
SERVER_UNREACHABLE = "server_unreachable"
AUTH_FAILED = "auth_failed"
NO_SESSION = "no_session"
NOT_FOUND = "not_found"
BUSY = "busy"
CONFLICT = "conflict"
REFUSED = "refused"
UPDATE_REQUIRED = "update_required"
UNKNOWN_OP = "unknown_op"
BAD_ARGS = "bad_args"
TIMEOUT = "timeout"
RETIRED = "retired"

#: The requests refused (never sent), newest last: their names only. Tests
#: read it; a request in it is a path of the shim this module does not cover.
REFUSED_CALLS = collections.deque(maxlen=64)

#: Report fields the UI never needs, left out of the ``body`` (the queue can
#: be a whole series).
_REPORT_DROPPED = ("NowPlayingQueue",)


class CallFailed(Exception):
    """A call that ended without a result: the UI's error, or the backend's
    own (``timeout``, ``retired``)."""

    def __init__(self, code, message=None, status=None, retry_after_ms=None,
                 words=None, retryable=None):
        super().__init__(code)
        self.code = code
        self.message = message
        self.status = status
        self.retry_after_ms = retry_after_ms
        #: With ``refused``: the plain words the viewer is shown.
        self.words = words
        #: 1.22: the UI's word on whether the same call can succeed later
        #: (True, False), or None when it gave none.
        self.retryable = retryable if isinstance(retryable, bool) else None


def _n(value):
    """An id in N format, as everywhere in the protocol."""
    return str(value).strip().replace("-", "").lower()


#: An item's own id fields, which the shim compares as Jellyfin writes them.
_ID_KEYS = ("Id", "SeriesId", "SeasonId", "ParentId")

_DASHED_GUID = re.compile(
    r"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-"
    r"[0-9A-Fa-f]{12}$")


def _n_ids(item):
    """``item`` with its own ids in N format: the UI's answers carry Guids
    with dashes (its SDK writes them so), and the shim compares ids as
    Jellyfin writes them, 32 lowercase hex digits (`PlayerManager`'s
    previous episode looks the playing one up in its series' list)."""
    out = dict(item)
    for key in _ID_KEYS:
        value = out.get(key)
        if isinstance(value, str) and _DASHED_GUID.match(value):
            out[key] = _n(value)
    return out


def _http_exception(status, message):
    from jellyfin_apiclient_python.exceptions import HTTPException

    return HTTPException(status, message)


def exception_for(code, status=None):
    """``(exception, last status)`` for a failed call: what the apiclient
    raises for the HTTP answer the error stands for (BRIDGE.md section 7,
    "The backend treats it as"), so every caller handles it as it handles
    that answer from a Jellyfin server. The exception's message names the
    code only: the UI's ``message`` is for the log."""
    why = "the server call failed (%s)" % code
    if code in (AUTH_FAILED, NO_SESSION):
        status = status if status in (401, 403) else 401
        return _http_exception(
            "Unauthorized" if status == 401 else 403, why), status
    if code == NOT_FOUND:
        return _http_exception(404, why), 404
    if code == BUSY:
        status = status if status in (429, 503) else 429
        return _http_exception(status, why), status
    if code == CONFLICT:
        return _http_exception(409, why), 409
    if code == REFUSED:
        status = status if proto._is_int(status) and 400 <= status < 500 \
            else 400
        return _http_exception(status, why), status
    if code == UPDATE_REQUIRED:
        return _http_exception(410, why), 410
    if code == TIMEOUT:
        return _http_exception("ReadTimeout", why), None
    # server_unreachable, unknown_op, bad_args, retired, and a code this
    # version does not know: a failed request with no status
    return _http_exception("ServerUnreachable", why), None


class _Call:
    __slots__ = ("id", "op", "owner", "started", "done", "answer")

    def __init__(self, op, owner):
        self.id = None
        self.op = op
        self.owner = owner
        self.started = time.monotonic()
        self.done = threading.Event()
        self.answer = None


class ServerCalls:
    """One backend's server calls (BRIDGE.md section 7): a ``callId`` counter
    for the process, the calls waiting for their ``server_result``, at most
    `MAX_IN_FLIGHT` of them sent at once.

    ``send(data)`` writes one ``server_call`` event. A call gives up --
    ``retired`` -- at the shutdown's deadline (`set_deadline`), once no answer
    can come (`close`: stdin reached its end), and `RETIRED_WAIT` after its
    connection was retired (its owner's ``retired_until``); and ``timeout``
    when its own time is up."""

    def __init__(self, send):
        self._send = send
        self._lock = threading.Lock()
        self._next = 0
        self._pending = {}
        self._slots = threading.Semaphore(MAX_IN_FLIGHT)
        self._deadline = None
        self._closed = None

    # -- the bridge's side --------------------------------------------------

    def set_deadline(self, deadline):
        """The shutdown's deadline (``time.monotonic()``): no call is waited
        for past it, and each one's ``timeoutMs`` is capped by what is left."""
        with self._lock:
            if self._deadline is None or deadline < self._deadline:
                self._deadline = deadline

    def close(self, why):
        """No answer can come any more (stdin reached its end): every call
        still waiting fails now, and any later one at once (``retired``)."""
        with self._lock:
            if self._closed is None:
                self._closed = why
            waiting = list(self._pending.values())
            self._pending.clear()
        for call in waiting:
            call.done.set()
        if waiting:
            log.info("%d server call(s) left without an answer: %s",
                     len(waiting), why)

    @property
    def closed(self):
        """Why no answer can come any more (`close`), or None."""
        with self._lock:
            return self._closed

    def pending(self):
        """The ids of the calls waiting for an answer."""
        with self._lock:
            return sorted(self._pending)

    def answer(self, answer):
        """A validated ``server_result`` (`bridge_protocol.
        validate_server_result`). False -- and dropped -- for a call no
        longer waited for: answered already, given up on, or never sent."""
        with self._lock:
            call = self._pending.pop(answer["callId"], None)
            if call is None:
                return False
            call.answer = answer
        call.done.set()
        return True

    # -- the forwarder's side ----------------------------------------------

    def call(self, op, args, timeout, owner=None):
        """Send one call and wait for its answer: the ``result``, or
        `CallFailed`. ``timeout`` in seconds; ``owner`` the connection's
        forwarder (its retirement ends the wait)."""
        call = _Call(op, owner)
        limit = call.started + max(0.0, timeout)
        given_up = self._take_slot(call, limit)
        if given_up is not None:
            self._log(call, given_up[0])
            raise CallFailed(*given_up)
        try:
            result = self._run(call, args, limit)
        except CallFailed as failed:
            self._log(call, failed.code, failed.message)
            raise
        finally:
            self._slots.release()
        self._log(call, "ok")
        return result

    def _log(self, call, outcome, message=None):
        level = logging.DEBUG if call.op == "session_progress" \
            and outcome == "ok" else logging.INFO
        log.log(level, "server call %s (%s): %s in %d ms%s", call.op,
                call.id if call.id is not None else "unsent", outcome,
                (time.monotonic() - call.started) * 1000,
                " (%s)" % proto.redact(message) if message else "")

    def _give_up(self, call, limit):
        """``(code, why)`` when the call is not waited for any more, else
        None."""
        now = time.monotonic()
        with self._lock:
            closed, deadline = self._closed, self._deadline
        if closed is not None:
            return RETIRED, closed
        if deadline is not None and now >= deadline:
            return RETIRED, "the backend is shutting down"
        owner = call.owner
        until = owner.retired_until(call.started) if owner is not None \
            else None
        if until is not None and now >= until:
            return RETIRED, "a connect replaced this connection"
        if now >= limit:
            return TIMEOUT, "no answer in time"
        return None

    def _ends(self, call, limit):
        """When the call is given up at the latest (for its ``timeoutMs``)."""
        ends = [limit]
        with self._lock:
            if self._deadline is not None:
                ends.append(self._deadline)
        owner = call.owner
        until = owner.retired_until(call.started) if owner is not None \
            else None
        if until is not None:
            ends.append(until)
        return min(ends)

    def _take_slot(self, call, limit):
        while not self._slots.acquire(timeout=_POLL):
            given_up = self._give_up(call, limit)
            if given_up is not None:
                return given_up
        return None

    def _run(self, call, args, limit):
        with self._lock:
            if self._closed is not None:
                raise CallFailed(RETIRED, self._closed)
            self._next += 1
            call.id = self._next
            self._pending[call.id] = call
        left = self._ends(call, limit) - time.monotonic()
        timeout_ms = int(min(MAX_TIMEOUT_MS,
                             max(MIN_TIMEOUT_MS, round(left * 1000))))
        try:
            sent = self._send({"callId": call.id, "op": call.op,
                               "args": args, "timeoutMs": timeout_ms})
        except Exception:
            log.debug("could not write a server call", exc_info=True)
            sent = False
        if sent is False:
            with self._lock:
                self._pending.pop(call.id, None)
            raise CallFailed(SERVER_UNREACHABLE,
                             "the call could not be written")
        while not call.done.wait(_POLL):
            given_up = self._give_up(call, limit)
            if given_up is None:
                continue
            with self._lock:
                self._pending.pop(call.id, None)
                answered = call.answer is not None
            if not answered:
                raise CallFailed(*given_up)
            break
        answer = call.answer
        if answer is None:      # `close` woke it
            with self._lock:
                why = self._closed or "no answer can come"
            raise CallFailed(RETIRED, why)
        if answer["ok"]:
            return answer["result"]
        error = answer["error"]
        raise CallFailed(error["code"], error.get("message"),
                         error.get("status"), error.get("retryAfterMs"),
                         error.get("words"), error.get("retryable"))


def _report(data):
    """A report's body as the UI gets it: the shim's own, less the queue."""
    if not isinstance(data, dict):
        return {}
    return {k: v for k, v in data.items() if k not in _REPORT_DROPPED}


class LatestSender:
    """1.13 silo2 (the review's Minor): writes sent one at a time on one
    thread, in turn. A key's newer write replaces one of it not sent yet, so
    picks made quickly (tracks cycled with B) send at most the one in flight
    and the last, and the last lands last. Each write is a callable that
    handles its own failure; one that raises anyway is logged."""

    def __init__(self, name):
        self._name = name
        self._lock = threading.Lock()
        self._pending = collections.OrderedDict()
        self._running = False

    def put(self, key, write):
        with self._lock:
            self._pending.pop(key, None)
            self._pending[key] = write
            if self._running:
                return
            self._running = True
        threading.Thread(target=self._run, name=self._name,
                         daemon=True).start()

    def _run(self):
        while True:
            with self._lock:
                if not self._pending:
                    self._running = False
                    return
                _, write = self._pending.popitem(last=False)
            try:
                write()
            except Exception:
                log.warning("A write to Silo failed", exc_info=True)


class SiloForwarder:
    """``client.jellyfin`` on a Silo server, and that client's
    ``bridge_guard``. The apiclient's method names and signatures, for what
    the shim calls in bridge mode (BRIDGE.md section 7's ops); everything
    else is refused (`__getattr__`)."""

    def __init__(self, calls, server):
        self._calls = calls
        self._user_id = server.get("userId")
        #: ``connect``'s ``get_user`` answer: every later read of the user
        #: and the policy (no call).
        self._user = None
        self._caller = threading.local()
        self._lock = threading.Lock()
        self._retired_at = None
        self._grace = RETIRED_WAIT

    # -- the guard (bridge_http) --------------------------------------------

    @property
    def retired(self):
        with self._lock:
            return self._retired_at is not None

    def retire(self, grace=None):
        """A connect replaced this connection (or a shutdown abandons it):
        a call is waited for at most ``grace`` (default `RETIRED_WAIT`) more,
        from the later of now and its own start."""
        with self._lock:
            if self._retired_at is not None:
                return
            self._grace = RETIRED_WAIT if grace is None else grace
            self._retired_at = time.monotonic()

    def retired_until(self, started):
        with self._lock:
            if self._retired_at is None:
                return None
            return max(started, self._retired_at) + self._grace

    def last_status(self):
        """The status the last call of this thread stands for (204 or 200
        answered, the error's otherwise); None for no answer."""
        return getattr(self._caller, "status", None)

    # -- one call -----------------------------------------------------------

    def _call(self, op, args, timeout=None):
        self._caller.status = None
        try:
            result = self._calls.call(
                op, args, REQUEST_TIMEOUT + UI_RETRY if timeout is None
                else timeout, owner=self)
        except CallFailed as failed:
            error, status = exception_for(failed.code, failed.status)
            error.bridge_call_code = failed.code
            # the viewer's words for a play Silo won't make (BRIDGE.md
            # section 7, Errors): `describe_exception` shows them
            error.bridge_words = failed.words
            # 1.21.1: the wait the server asked for with ``busy``
            error.bridge_retry_after_ms = failed.retry_after_ms
            error.bridge_retryable = failed.retryable       # 1.22
            self._caller.status = status
            raise error
        self._caller.status = 204 if result is None else 200
        return result

    def _answered(self, result=None):
        """A request answered here, with no call."""
        self._caller.status = 204 if result is None else 200
        return result

    # -- the ops (BRIDGE.md section 7) --------------------------------------

    def fetch_user(self, timeout):
        """``connect``'s user check: the ``get_user`` call. Its answer
        stands for the connection (`get_user`)."""
        me = self._call("get_user", {}, timeout)
        if isinstance(me, dict):
            self._user = dict(me)
        return me

    def get_user(self, user_id=None):
        """``Users/Me`` and ``Users/{id}`` (the policy): connect's answer."""
        user = self._user or {}
        if user_id is not None and _n(user_id) != _n(user.get("Id", "")):
            return self._answered({})
        return self._answered(dict(user))

    def get_item(self, item_id, fields=None):
        args = {"itemId": _n(item_id)}
        if fields:
            args["fields"] = str(fields)
        item = self._call("get_item", args)
        if not isinstance(item, dict):
            self._caller.status = None
            raise _http_exception("ServerUnreachable",
                                  "the item's answer was not an item")
        return _n_ids(item)

    def get_episodes(self, series_id, season_id=None, start_item_id=None,
                     fields=None, limit=None):
        """The series' episodes (``get_episodes``); a season, a start and a
        limit are applied here, to the whole list the UI sends."""
        result = self._call("get_episodes", {"seriesId": _n(series_id)})
        if not isinstance(result, dict):
            return result
        # the ids as the shim compares them: N format (the UI's answer has
        # Guids with dashes; `PlayerManager` matches `video.item_id`)
        items = [_n_ids(i) for i in result.get("Items") or ()
                 if isinstance(i, dict)]
        result = dict(result, Items=items)
        narrowed = False
        if season_id is not None:
            items = [i for i in items
                     if _n(i.get("SeasonId") or "") == _n(season_id)]
            narrowed = True
        if start_item_id is not None:
            ids = [_n(i.get("Id") or "") for i in items]
            if _n(start_item_id) in ids:
                items = items[ids.index(_n(start_item_id)):]
            narrowed = True
        if limit is not None:
            items = items[:max(0, int(limit))]
            narrowed = True
        if not narrowed:
            return result
        return dict(result, Items=items, TotalRecordCount=len(items))

    def get_play_info(self, item_id, profile=None, aid=None, sid=None,
                      start_time_ticks=None, is_playback=True,
                      media_source_id=None, replan=None):
        """PlaybackInfo: the apiclient's body less ``UserId`` (the UI knows
        its user); ``replan`` on a restart (`play_info_extra`)."""
        body = {"AutoOpenLiveStream": is_playback, "IsPlayback": is_playback}
        if profile is not None:
            body["DeviceProfile"] = profile
        if sid is not None:
            body["SubtitleStreamIndex"] = sid
        if aid is not None:
            body["AudioStreamIndex"] = aid
        if start_time_ticks is not None:
            # 0 is a start too: "from the beginning", not Silo's saved spot
            body["StartTimeTicks"] = int(start_time_ticks)
        if media_source_id:
            body["MediaSourceId"] = media_source_id
        args = {"itemId": _n(item_id), "body": body}
        if replan:
            args["replan"] = dict(replan)
        info = self._call("get_play_info", args)
        register_plan_secrets(info)
        return info

    def session_playing(self, data):
        """Silo's start is the report: nothing to send."""
        return self._answered()

    def session_progress(self, data):
        return self._call("session_progress", {"body": _report(data)})

    def session_stop(self, data):
        try:
            return self._call("session_stop", {"body": _report(data)})
        except Exception:
            if self._calls.closed is not None:
                # BRIDGE.md section 7, "stdin EOF": nobody can carry it; the
                # log keeps what it would have said (Silo ends the session
                # itself at its last progress), then `reported` says failed
                body = data if isinstance(data, dict) else {}
                ticks = body.get("PositionTicks")
                log.warning(
                    "The Stopped report was not sent (the UI is gone): item "
                    "%s, play session %s, at %s s.", body.get("ItemId"),
                    body.get("PlaySessionId"),
                    "%.1f" % (ticks / proto.TICKS_PER_SECOND)
                    if proto._is_int(ticks) else "an unknown position")
            raise

    def item_played(self, item_id, watched, date=None):
        return self._call("item_played", {"itemId": _n(item_id),
                                          "played": bool(watched)})

    def favorite(self, item_id, option=True):
        return self._call("favorite", {"itemId": _n(item_id),
                                       "favorite": bool(option)})

    # 1.13 silo2 (#3): a show's audio kept on Silo (BRIDGE.md section 4,
    # "On Silo, a show's audio follows the profile", and section 7's ops)

    def get_audio_pref(self, series_id, timeout=None):
        """Silo's kept audio of the show: ``{audioLanguage, audioTrackIndex,
        trackSignature?, updatedAt?}``, or None when it keeps none."""
        result = self._call("get_audio_pref", {"seriesId": _n(series_id)},
                            timeout)
        return dict(result) if isinstance(result, dict) else None

    def set_audio_pref(self, series_id, pref, timeout=None):
        """Keeps ``pref`` (`track_choices.to_silo`'s) for the show on Silo."""
        args = {k: pref[k] for k in ("audioLanguage", "audioTrackIndex",
                                     "trackSignature") if k in pref}
        args["seriesId"] = _n(series_id)
        return self._call("set_audio_pref", args, timeout)

    # -- answered here: nothing to ask Silo ---------------------------------

    def get_media_segments(self, item_id, include_segment_types=None):
        """Silo's markers come by ``set_markers`` (BRIDGE.md section 4)."""
        return self._answered({"Items": []})

    def get_user_settings(self, client="emby"):
        """The skip lengths are this PC's: the shim's defaults."""
        return self._answered({"CustomPrefs": {}})

    def get_ancestors(self, item_id):
        return self._answered([])

    def close_transcode(self, device_id, play_session_id):
        """The stop ends it."""
        return self._answered()

    def close_live_stream(self, live_id):
        return self._answered()

    def get_chapter_image(self, dest_file, item_id, index, tag=None,
                          max_width=None, quality=None):
        """Nothing is fetched: no bytes are written."""
        return self._answered()

    def get_trickplay_tile(self, dest_file, item_id, width, index,
                           media_source_id=None):
        """The UI draws trickplay: no bytes are written."""
        return self._answered()

    # -- everything else: refused, never sent ------------------------------

    def _refused(self, name, *args, **kwargs):
        REFUSED_CALLS.append(name)
        log.error("Refused a server request this backend does not make on "
                  "Silo: %s. It was not sent.", name)
        self._caller.status = None
        raise _http_exception("ServerUnreachable",
                              "%s is not available on this server" % name)

    def __getattr__(self, name):
        if name.startswith("__"):
            raise AttributeError(name)
        return functools.partial(self._refused, name)


def watch_ended(client, on_ended):
    """Wrap ``client.jellyfin.session_progress`` so a progress report the UI
    answers ``not_found`` -- Silo has ended that play session (no report in
    time, a long pause) or never knew it -- calls ``on_ended(item_id,
    play_session_id)`` before the call raises as it did. ``on_ended`` runs
    on the reporting thread and must only hand it on (`Bridge.
    _silo_session_ended` restarts the item from where the viewer is)."""
    api = client.jellyfin
    original = api.session_progress

    def session_progress(data):
        try:
            return original(data)
        except Exception as error:
            if getattr(error, "bridge_call_code", None) == NOT_FOUND:
                body = data if isinstance(data, dict) else {}
                try:
                    on_ended(body.get("ItemId"), body.get("PlaySessionId"))
                except Exception:
                    log.debug("could not hand on an ended play session",
                              exc_info=True)
            raise

    api.session_progress = session_progress
    return session_progress


def _refuse_http(*args, **kwargs):
    """The Silo client's own HTTP layer: nothing goes out."""
    REFUSED_CALLS.append("http")
    log.error("Refused an HTTP request on a Silo connection: the backend "
              "makes none of its own. It was not sent.")
    raise _http_exception("ServerUnreachable",
                          "the backend makes no requests on this server")


def make_client(server, calls):
    """The client for a Silo ``connect`` (`ShimRuntime.make_client`): the
    apiclient's ``JellyfinClient`` for what the shim reads off it (the
    server's address, the user, the device), with no token, no
    ``Authorization`` header and no HTTP of its own, and a `SiloForwarder`
    as its ``jellyfin`` and ``bridge_guard``."""
    from jellyfin_apiclient_python import JellyfinClient

    client = JellyfinClient(allow_multiple_clients=True)
    client.config.data["app.default"] = True
    client.config.app(server["clientName"], server["clientVersion"],
                      server["deviceName"], server["deviceId"])
    client.config.data["http.user_agent"] = "%s/%s" % (
        server["clientName"], server["clientVersion"])
    # No token: none exists on this side. An empty one (falsy) keeps every
    # "add the token" path a no-op (`Video.reauthorize_sidecars`).
    client.config.auth(server["url"], server["userId"], "", True)
    client.logged_in = True
    forwarder = SiloForwarder(calls, server)
    client.jellyfin = forwarder
    client.bridge_guard = forwarder
    client.http.request = _refuse_http
    client.http.request_url = _refuse_http
    # mpv gets no Authorization header from this client
    # (`PlayerManager._apply_auth_headers` reads none and clears it).
    client.http._get_authenication_header = lambda: ""
    client.nixie_silo = True
    return client


def is_silo(client):
    """Whether ``client`` is a Silo connection's (`make_client`)."""
    return getattr(client, "nixie_silo", False) is True


# ---------------------------------------------------------------------------
# The media.py branch (BRIDGE.md section 7, "What the backend sends, and does
# with the answer")


#: How each delivery plays: ``(play method, is_transcode)``. Remuxes are
#: jellyfin-web's "Remux" (the protocol's DirectStream). Every stream Silo
#: makes carries the audio it was asked for and no other, so it counts as a
#: transcode for the tracks: an audio change asks again (the shim's own rule
#: for a transcode, `Video.set_streams`), and mpv is never told to pick an
#: audio track by the file's numbering (`configure_streams`).
_DELIVERIES = {
    "original_http": ("DirectPlay", False),
    "server_remux_progressive": ("Remux", True),
    "server_remux_hls": ("Remux", True),
    "server_transcode_hls": ("Transcode", True),
}

#: Headers a plan never hands mpv: the session's credentials, whatever came.
_FORBIDDEN_HEADERS = frozenset({
    "authorization", "proxy-authorization", "cookie", "x-profile-token",
    "x-emby-token", "x-emby-authorization", "x-mediabrowser-token",
})

#: Query keys a stream URL never carries on Silo: a URL with one is not
#: used, and never logged.
_FORBIDDEN_QUERY = frozenset({
    "token", "api_key", "apikey", "access_token", "x-emby-token",
})


def plan_of(media_source):
    """The ``NixieSilo`` part of a media source the UI answered, or None."""
    plan = (media_source or {}).get("NixieSilo") if isinstance(
        media_source, dict) else None
    return plan if isinstance(plan, dict) else None


def carries_token(url):
    """Whether ``url``'s query names a token (`_FORBIDDEN_QUERY`)."""
    try:
        query = urllib.parse.urlsplit(url).query
        keys = [k for k, _ in urllib.parse.parse_qsl(
            query, keep_blank_values=True)]
    except Exception:
        return True
    return any(k.strip().lower() in _FORBIDDEN_QUERY for k in keys)


def stream_url(server_url, url, what="stream"):
    """``url`` as mpv gets it: an absolute http(s) URL as given, or a
    root-relative one joined to ``server_url``. None -- logged, never the
    URL -- for anything else, and for a URL that carries a token."""
    if not isinstance(url, str) or not url.strip():
        log.error("The Silo %s has no URL.", what)
        return None
    url = url.strip()
    try:
        parts = urllib.parse.urlsplit(url)
    except ValueError:
        log.error("The Silo %s's URL could not be read; not used.", what)
        return None
    if parts.scheme:
        if parts.scheme.lower() not in ("http", "https") or not parts.netloc:
            log.error("The Silo %s's URL is not http(s); not used.", what)
            return None
    elif url.startswith("/") and not url.startswith("//"):
        url = urllib.parse.urljoin(server_url or "", url)
    else:
        log.error("The Silo %s's URL is neither absolute nor root-relative; "
                  "not used.", what)
        return None
    if carries_token(url):
        log.error("The Silo %s's URL carries a token in its query; not used "
                  "(only its own signed reference may authorize it).", what)
        return None
    return url


def note_plan(plan):
    """The plan's own stream headers, safe for mpv: a header carrying the
    session's credentials is dropped (logged by name, as an error); every
    value kept is registered for redaction (`bridge_protocol.add_secret`)
    before anything could log it."""
    headers = (plan or {}).get("headers")
    kept = {}
    if not isinstance(headers, dict):
        return kept
    for name, value in headers.items():
        if not isinstance(name, str) or not isinstance(value, str):
            continue
        proto.add_secret(value)     # every value, the dropped ones too
        if name.strip().lower() in _FORBIDDEN_HEADERS:
            log.error("The Silo plan names a %s header; it is not handed to "
                      "mpv.", name.strip())
            continue
        if any(c in name + value for c in "\r\n"):
            log.error("The Silo plan has a header that is not one line; it "
                      "is not handed to mpv.")
            continue
        proto.add_secret(value)
        kept[name.strip()] = value
    return kept


#: 1.23.1 (redirects): whether a plan's own stream headers are handed to mpv.
#: Off. mpv (ffmpeg's HTTP) sends every ``http-header-fields`` line again to
#: the host a redirect names and to every host an HLS playlist names, for the
#: stream, each segment, every seek and reconnect, and has no option that
#: keeps a header to its origin (measured, tests/test_redirect_token.py). The
#: backend makes no request on a Silo server, so it cannot follow a redirect
#: itself, and asking once before the load would cover only the first request
#: anyway. Every plan that gets here is authorized by its address's own
#: signed reference (``st``; the UI refuses any other, BRIDGE.md section 7,
#: "Signed stream URLs only"), which mpv sends nowhere else. The path stays,
#: and stays tested, for the day mpv can scope a header.
PLAN_HEADERS_TO_MPV = False


def mpv_header_lines(plan):
    """The ``http-header-fields`` lines mpv gets for a Silo ``plan``'s
    stream: none (`PLAN_HEADERS_TO_MPV`). The log gets the count of what was
    kept back, never a name's value."""
    headers = plan.get("headers") if isinstance(plan, dict) else None
    if not isinstance(headers, dict) or not headers:
        return []
    if not PLAN_HEADERS_TO_MPV:
        log.info("The Silo plan names %d stream header(s); mpv is not handed "
                 "them (it would send them on to any other host a redirect "
                 "or a playlist names). The stream's address carries its own "
                 "signed reference.", len(headers))
        return []
    return ["%s: %s" % (name, value) for name, value in headers.items()]


def register_plan_secrets(info):
    """Every value of every plan's ``headers`` in a PlaybackInfo answer,
    registered for redaction as the answer arrives -- kept or not, before
    anything could log it (BRIDGE.md section 1: every ``headers`` value)."""
    sources = info.get("MediaSources") if isinstance(info, dict) else None
    for source in sources if isinstance(sources, list) else ():
        headers = (plan_of(source) or {}).get("headers")
        if isinstance(headers, dict):
            for value in headers.values():
                if isinstance(value, str):
                    proto.add_secret(value)


def for_log(answer):
    """A PlaybackInfo answer or a media source as a log line may show it:
    each plan's headers by name only. Anything with no plan headers is
    returned as it is (a Jellyfin answer logs exactly as before)."""
    def plain(source):
        plan = plan_of(source)
        headers = (plan or {}).get("headers")
        if not isinstance(headers, dict) or not headers:
            return source
        return dict(source, NixieSilo=dict(
            plan, headers=sorted(str(k) for k in headers)))

    if not isinstance(answer, dict):
        return answer
    if "NixieSilo" in answer:
        return plain(answer)
    sources = answer.get("MediaSources")
    if not isinstance(sources, list) or not any(
            plan_of(s) for s in sources):
        return answer
    return dict(answer, MediaSources=[plain(s) for s in sources])


def play_method_of(delivery):
    """``(play method, is_transcode)`` for a plan's delivery; an unknown one
    is counted as a transcode (a stream Silo made)."""
    return _DELIVERIES.get(delivery, ("Transcode", True))


def offset_of(plan):
    """The plan's ``timelineOffsetSeconds``: what is added to mpv's time to
    give the item's position. 0 for none or anything not a finite number."""
    value = (plan or {}).get("timelineOffsetSeconds")
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return 0.0
    value = float(value)
    return value if math.isfinite(value) else 0.0


def _offset(video):
    value = getattr(video, "timeline_offset", 0.0)
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return 0.0
    return float(value) if math.isfinite(value) else 0.0


def item_time(video, seconds):
    """mpv's time as ``video``'s position (its plan's timeline offset added).
    Unchanged for a video with no offset -- every Jellyfin one -- and for
    anything not a number."""
    offset = _offset(video)
    if not offset or isinstance(seconds, bool) or not isinstance(
            seconds, (int, float)):
        return seconds
    return seconds + offset


def stream_time(video, seconds):
    """``video``'s position as mpv's time (never before the stream's start).
    Unchanged as `item_time` is."""
    offset = _offset(video)
    if not offset or isinstance(seconds, bool) or not isinstance(
            seconds, (int, float)):
        return seconds
    return max(0.0, seconds - offset)


def _number(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    value = float(value)
    return value if math.isfinite(value) else None


def needs_reanchor(video, item_seconds):
    """Whether a seek to ``item_seconds`` (the item's position) must go to
    Silo -- a restart there with ``seek_reanchor`` -- rather than to mpv
    (BRIDGE.md section 7): it is before the stream's own start (the plan's
    timeline offset), or the plan can't seek anywhere and it is outside the
    plan's window. An open-ended window takes every seek to Silo. The rule
    is S5's `SiloPlaySession.NeedsReanchor`, plus the stream's start. False
    for a video with no Silo plan (every Jellyfin one)."""
    plan = getattr(video, "silo_plan", None)
    target = _number(item_seconds)
    if not isinstance(plan, dict) or target is None:
        return False
    if target < _offset(video):
        return True
    if plan.get("canSeekAnywhere") is True:
        return False
    end = _number(plan.get("seekWindowEndSeconds"))
    start = _number(plan.get("seekWindowStartSeconds")) or 0.0
    return end is None or target < start or target > end


def restart_position(video, args, kwargs):
    """A restart's ``play(video, offset, ...)`` arguments with the offset as
    the item's position: `PlayerManager.restart_playback` passes mpv's time
    of the plan it leaves. Unchanged when the video has no offset."""
    if not _offset(video):
        return args, kwargs
    if args:
        return (item_time(video, args[0]),) + tuple(args[1:]), kwargs
    if "offset" in kwargs:
        kwargs = dict(kwargs, offset=item_time(video, kwargs["offset"]))
    return args, kwargs


def note_start(video, offset):
    """The bridge's ``play()`` hook: where this play starts in the item
    (seconds), for the ask's ``StartTimeTicks``. A Silo video only."""
    if not is_silo(getattr(video, "client", None)):
        return
    try:
        value = float(offset or 0)
    except (TypeError, ValueError):
        value = 0.0
    video.silo_start_at = value if math.isfinite(value) and value > 0 else 0.0


def _operation(video):
    """Why a restart asks again: a quality change, a track change, or a
    failure being retried (BRIDGE.md section 7)."""
    asked = getattr(video, "silo_asked", None)
    if not isinstance(asked, tuple) or len(asked) != 3:
        return "failure_recovery"
    if asked[0] != getattr(video, "trs_ovr", None):
        return "quality_change"
    if asked[1:] != (getattr(video, "aid", None), getattr(video, "sid", None)):
        return "track_change"
    return "failure_recovery"


def play_info_extra(video):
    """The Silo half of ``video``'s PlaybackInfo ask (keyword arguments of
    `SiloForwarder.get_play_info`): where the play starts, and on a restart
    of an item playing on Silo the session and the reason.

    The start goes on every ask, 0 included (BRIDGE.md section 7): an ask
    with none lets Silo start at its own saved spot, so "play from the
    beginning" would resume, and a replan with none can't say where the
    viewer is."""
    start = getattr(video, "silo_start_at", None)
    if isinstance(start, bool) or not isinstance(start, (int, float)) \
            or not math.isfinite(start):
        start = 0.0
    extra = {"start_time_ticks":
             int(round(max(0.0, start) * proto.TICKS_PER_SECOND))}
    # the restart's reason when the bridge knows it (a seek outside the
    # plan's window, `Bridge._reanchor_soon`), used once
    forced = getattr(video, "silo_next_operation", None)
    if forced is not None:
        video.silo_next_operation = None
    before = getattr(video, "playback_info", None)
    sources = before.get("MediaSources") if isinstance(before, dict) else None
    session = before.get("PlaySessionId") if isinstance(before, dict) \
        else None
    if sources and plan_of(sources[0]) is not None and session:
        extra["replan"] = {"playSessionId": str(session),
                           "operation": forced or _operation(video)}
    return extra


def note_asked(video):
    """What a negotiation that took was for (`_operation` compares the next
    restart with it): the quality override and the tracks."""
    video.silo_asked = (getattr(video, "trs_ovr", None),
                        getattr(video, "aid", None),
                        getattr(video, "sid", None))
