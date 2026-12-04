"""Nixie 1.11 (S8, "Silo, fully native"): the silo-native profile's realtime socket, as Silo's docs/realtime-api.md describes it (read
at the commit briefs\\silo\\SOURCE.txt names; ideas only) and the QA server's capabilities answered (2026-12-01):

- GET /api/v2/events/capabilities (authenticated, no profile needed): schema_version 1, subscribe_frame, declared_channels, a 5 s
  subscribe grace, the channel list. native_events "disabled" answers state disabled, allowed false (and the socket 503).
- POST /api/v2/events/ws-ticket (a profile optional, its PIN proof checked): a single-use ticket of 43 base64url characters that
  expires in 30 s, max_connection_seconds (native_ws_lifetime, 300), protocol silo.events.v2.
- GET /api/v2/events/ws: offer the subprotocols "silo.events.v2, silo.ticket.<ticket>"; the server selects silo.events.v2. A ticket
  unknown, used or expired is 401 text/plain. Frames: hello {schema_version, connection_id, available_channels, required_action};
  a subscribe {channels} (or ?channels= declared on the URL) is answered subscribed, then a snapshot per channel (data null); none
  within the grace closes with 1008 after an error frame. user_state.changed events reach the connections of the profile that made the
  change: {"type":"event","channel":"user_state","event":"user_state.changed","event_id","timestamp","data":{profile_id, content_id,
  series_id?, change (watched | favorite | progress | home_dismissal | not_interested), played?, is_favorite?, playback_stopped?}}.
  catalog.item.changed reaches every catalog subscriber when the harness adds or removes titles. The connection closes with 4003
  lifetime_ended at max_connection_seconds or when its access token expires, and 4002 credential_invalid when its login session
  signs out.
"""
import base64
import hashlib
import json
import secrets
import socket
import struct
import threading
import time

import silonative as sn

WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
CHANNELS = ["catalog", "jobs", "sessions", "tasks", "scans", "history_import", "user_state", "user_settings", "settings", "notifications",
            "download_preparations", "downloads"]
USER_CHANNELS = ["catalog", "user_state", "user_settings", "notifications", "downloads"]
GRACE = 5


def capabilities(outer, h):
    import silonative_items
    h.route = "native-events-caps"
    on = sn.mode(outer, "native_events", "available") == "available"
    doc = {"revision": hashlib.sha256(("events:%s" % on).encode()).hexdigest(), "state": "available" if on else "disabled", "allowed": on,
           "schema_version": 1, "subscribe_frame": True, "declared_channels": True, "subscribe_grace_period_seconds": GRACE,
           "max_requested_channels": 32, "channels": CHANNELS}
    return silonative_items.conditional(outer, h, doc)


def ticket(outer, h, uid, sid, profile):
    h.route = "native-events-ticket"
    if sn.mode(outer, "native_events", "available") != "available":
        return sn.problem(h, 403, "permission_denied", "Realtime events are off on this server.")
    st = sn.state(outer)
    t = sn.b64(secrets.token_bytes(32))   # 43 characters
    life = int(sn.mode(outer, "native_ws_lifetime", 300))
    with st.lock:
        now = time.time()
        for k in [k for k, v in st.tickets.items() if v["exp"] <= now]:
            st.tickets.pop(k, None)
        st.tickets[t] = {"uid": uid, "sid": sid, "profile": profile or "", "exp": now + 30}
    return sn.ok(h, {"ticket": t, "expires_in": 30, "max_connection_seconds": life, "protocol": "silo.events.v2"})


class NativeSocket:
    def __init__(self, conn, rfile, uid, sid, profile):
        self.conn, self.rfile, self.uid, self.sid, self.profile = conn, rfile, uid, sid, profile
        self.lock = threading.Lock()
        self.channels = set()
        self.closed = False
        self.close_code = None
        self.id = "01" + secrets.token_hex(12).upper()

    def send_frame(self, opcode, payload):
        n = len(payload)
        header = bytes([0x80 | opcode]) + (bytes([n]) if n < 126 else
                                           (bytes([126]) + struct.pack(">H", n) if n < 65536 else bytes([127]) + struct.pack(">Q", n)))
        try:
            with self.lock:
                self.conn.sendall(header + payload)
        except OSError:
            self.closed = True

    def send_json(self, obj):
        self.send_frame(1, json.dumps(obj).encode("utf-8"))

    def close(self, code, reason):
        if self.closed:
            return
        self.close_code = code
        self.send_frame(8, struct.pack(">H", code) + reason.encode("utf-8"))
        self.closed = True

    def _exact(self, n):
        data = b""
        while len(data) < n:
            chunk = self.rfile.read(n - len(data))
            if not chunk:
                raise ConnectionError("closed")
            data += chunk
        return data

    def read(self):
        """One client frame (opcode, payload); (None, b"") when the peer went away or the server ended the connection."""
        try:
            b1, b2 = self._exact(2)
            opcode, length = b1 & 0x0F, b2 & 0x7F
            if length == 126:
                length = struct.unpack(">H", self._exact(2))[0]
            elif length == 127:
                length = struct.unpack(">Q", self._exact(8))[0]
            mask = self._exact(4) if b2 & 0x80 else None
            payload = self._exact(length)
        except (ConnectionError, OSError, ValueError):
            return None, b""
        if mask:
            payload = bytes(c ^ mask[i % 4] for i, c in enumerate(payload))
        return opcode, payload

    def end(self, code, reason):
        """The server ends the connection (its lifetime, a sign-out, no subscribe in time): a close frame, then the socket shut, so the
        handler's blocking read returns."""
        self.close(code, reason)
        try:
            self.conn.shutdown(socket.SHUT_RDWR)
        except OSError:
            pass


def _refuse(h, status, text):
    h.route = "native-events-ws"
    h.close_connection = True
    return h._send(status, text.encode(), "text/plain; charset=utf-8", {"Connection": "close"})


def connect(outer, h):
    """GET /api/v2/events/ws: the ticket handshake, then frames until the lifetime ends, the client closes or the session signs out."""
    st = sn.state(outer)
    h.route = "native-events-ws"
    if sn.mode(outer, "native_events", "available") != "available":
        return _refuse(h, 503, "Realtime events are off.")
    key = h.headers.get("Sec-WebSocket-Key")
    if not key or "websocket" not in (h.headers.get("Upgrade") or "").lower():
        return _refuse(h, 400, "Handshake refused.")
    offered = [p.strip() for p in (h.headers.get("Sec-WebSocket-Protocol") or "").split(",") if p.strip()]
    tickets = [p[len("silo.ticket."):] for p in offered if p.startswith("silo.ticket.")]
    if "silo.events.v2" not in offered or len(tickets) != 1:
        return _refuse(h, 401, "Handshake refused.")
    with st.lock:
        t = st.tickets.pop(tickets[0], None)   # single use
    if not t or t["exp"] <= time.time() or t["sid"] not in st.sessions:
        return _refuse(h, 401, "Handshake refused.")
    accept = base64.b64encode(hashlib.sha1((key + WS_GUID).encode()).digest()).decode()
    h.status = 101
    h.send_response(101)
    h.send_header("Upgrade", "websocket")
    h.send_header("Connection", "Upgrade")
    h.send_header("Sec-WebSocket-Accept", accept)
    h.send_header("Sec-WebSocket-Protocol", "silo.events.v2")
    h.end_headers()
    h.wfile.flush()
    ws = NativeSocket(h.connection, h.rfile, t["uid"], t["sid"], t["profile"])
    life = float(sn.mode(outer, "native_ws_lifetime", 300))
    opened = time.time()
    token_exp = min((m["exp"] for m in st.token_meta.values() if m["sid"] == t["sid"]), default=opened + life)
    ends = min(opened + life, max(token_exp, opened + 1))
    allowed = USER_CHANNELS
    declared = h.q.get("channels")
    with st.lock:
        st.sockets.append(ws)
    h.extra = {"socket": ws.id, "profile": t["profile"]}
    def grace():
        if not ws.channels and not ws.closed:
            ws.send_json({"type": "error", "code": "bad_request", "message": "subscribe is required within %ds" % GRACE})
            ws.end(1008, "subscribe required")

    timers = [threading.Timer(max(0.0, ends - time.time()), ws.end, (4003, "lifetime_ended")), threading.Timer(GRACE, grace)]
    try:
        if declared is not None:
            wanted = [c.strip() for v in declared for c in v.split(",") if c.strip()]
            ws.channels = {c for c in wanted if c in allowed}
        ws.send_json({"type": "hello", "schema_version": 1, "connection_id": ws.id, "available_channels": allowed,
                      "required_action": "none" if ws.channels else "subscribe"})
        for c in sorted(ws.channels):
            ws.send_json({"type": "snapshot", "channel": c, "timestamp": _now(), "data": None})
        for timer in timers:
            timer.daemon = True
            timer.start()
        while not ws.closed:
            opcode, payload = ws.read()
            if opcode is None:
                break
            if opcode == 8:
                ws.close(1000, "")
                break
            if opcode == 9:
                ws.send_frame(10, payload)
                continue
            if opcode != 1:
                continue
            try:
                msg = json.loads(payload)
            except ValueError:
                ws.send_json({"type": "error", "code": "bad_request", "message": "Malformed JSON"})
                ws.close(1008, "malformed json")
                break
            if not isinstance(msg, dict) or msg.get("type") != "subscribe":
                ws.send_json({"type": "error", "code": "bad_request", "message": "Unknown message type"})
                ws.close(1008, "unknown message type")
                break
            asked = [c for c in (msg.get("channels") or []) if isinstance(c, str)]
            good = [c for c in asked if c in allowed]
            rejected = [{"channel": c, "code": "not_allowed", "message": "This connection can't subscribe to %s." % c} for c in asked if c not in allowed]
            ws.channels |= set(good)
            reply = {"type": "subscribed", "channels": sorted(ws.channels)}
            if msg.get("request_id"):
                reply["request_id"] = msg["request_id"]
            if rejected:
                reply["rejected"] = rejected
            ws.send_json(reply)
            for c in good:
                ws.send_json({"type": "snapshot", "channel": c, "timestamp": _now(), "data": None})
    except (ConnectionError, OSError):
        pass
    finally:
        for timer in timers:
            timer.cancel()
        with st.lock:
            if ws in st.sockets:
                st.sockets.remove(ws)
        h.close_connection = True


def _now():
    t = time.time()
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(t)) + ".%03dZ" % int((t % 1) * 1000)


def _event(channel, event, data):
    return {"type": "event", "channel": channel, "event": event, "event_id": "01" + secrets.token_hex(12).upper(), "timestamp": _now(),
            "data": data}


def user_state(outer, profile, content_id, change, series_id=None, **flags):
    """user_state.changed to the profile's own connections (the primary profile's when none is named). Logged for the harness."""
    st = sn.state(outer)
    data = {"profile_id": profile or sn.PRIMARY, "content_id": content_id, "change": change}
    if series_id:
        data["series_id"] = series_id
    for k in ("played", "is_favorite", "in_watchlist", "not_interested"):
        if k in flags and flags[k] is not None:
            data[k] = bool(flags[k])
    if flags.get("playback_stopped"):
        data["playback_stopped"] = True
    frame = _event("user_state", "user_state.changed", data)
    with st.lock:
        st.events_sent[change] += 1
        log = getattr(st, "event_log", None)
        if log is None:
            log = st.event_log = []
        log.append({"t": round(time.time(), 3), "change": change, "content_id": content_id, "profile": data["profile_id"]})
        del log[:-200]
        targets = [ws for ws in st.sockets if "user_state" in ws.channels and (ws.profile or sn.PRIMARY) == data["profile_id"]]
    for ws in targets:
        ws.send_json(frame)
    return len(targets)


def catalog(outer, content_id, change, library_id=None):
    """catalog.item.changed to every catalog subscriber (the harness's titles added or removed)."""
    st = sn.state(outer)
    data = {"content_id": content_id, "change": change}
    if library_id:
        data["library_id"] = library_id
    frame = _event("catalog", "catalog.item.changed", data)
    with st.lock:
        st.events_sent["catalog:" + change] += 1
        targets = [ws for ws in st.sockets if "catalog" in ws.channels]
    for ws in targets:
        ws.send_json(frame)
    return len(targets)


def close_session(outer, login_sid, code, reason):
    st = sn.state(outer)
    with st.lock:
        targets = [ws for ws in st.sockets if ws.sid == login_sid]
    for ws in targets:
        ws.end(code, reason)
