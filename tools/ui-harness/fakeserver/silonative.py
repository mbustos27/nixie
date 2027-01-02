"""Nixie 1.9.1 (silo, step 2a): the fake's Silo-native face, from briefs/silo (auth-api.md, device-login.md, the OpenAPI).

The silo profile answers on one listener. A request whose Host header starts with "localhost" is Silo's OWN address (its web app and
/api/v2); the same listener reached as 127.0.0.1 is the Jellyfin-compatible layer, which is what connect-info's public_url names. So a
run types http://localhost:PORT into Add server and the app finds the layer at http://127.0.0.1:PORT by itself.

Modes (SILO_DEFAULTS, POST /__harness/silo): native_layer on | off | badurl | nourl, native_profiles one | pin (a second, PIN
profile "locked", PIN 1234) | kids (1.12: a second profile "Kids" with a PG ceiling: allows), native_profiles_refuse (1.12: GET /profiles
answers that status), native_password_login (connect-info's password_login_available), native_box_sets some | on | off (each
library's box_sets_enabled in GET /api/v2/user/libraries; "some": off in Documentaries only). Tokens are random per run and never logged.

Nixie 1.10 (silo, B1): the "silo-native" profile (--profile silo-native; run-offscreen: NIXIE_FAKE_PROFILE=silo-native) is the silo
profile with Silo's native catalog too, built from the library the layer lists (FAKESERVER_BIG_LIBRARY and FAKESERVER_BIG_SHOWS for
the owner's scale): GET /api/v2/catalog (the profile's X-Profile-Id required, 200 a page at most, newest first, an opaque cursor),
each film and show with generated TMDb keywords (the categories' own and junk), critics' and audience scores on some, TMDb's and
IMDb's ratings, a show's networks; GET /api/v2/catalog/items/{id}/box-set (the big library's sequels make box sets: "X", "X 2",
"X 3"); POST /api/v2/auth/refresh. Each route is logged under its own name (native-catalog, native-box-set, native-refresh) so a
run counts them.

Nixie 1.10 (silo, B3): Silo's markers, as the local Silo QA server answered them (2026-12-01): GET and PUT
/api/v2/markers/files/{file id} (the file id is the one in the layer's /silo/{file id}.mkv paths; X-Profile-Id required; routes
native-markers and native-markers-put), GET /api/v2/account/me (native-account). Mode native_markers: "episodes" (each episode has
Silo's intro, 0:12-0:52, found by Silo, and its credits, the last 45 s), "intro", or "none" (the QA server's: no detection). A PUT
needs the marker_edit permission (native_permissions) or an admin (native_role) on the primary profile (403 otherwise), keeps
credits to 0:15-7:30 (422), and is a manual marker; null clears one (kept as Silo keeps a clear: manual, no times). The layer's
/MediaSegments mirror the effective markers, as Silo's do (FAKESERVER_NO_SEGMENTS=1: none there, so only the native read gives them). A content id is "movie-tmdb-N" or "series-tmdb-N", N the layer's Tmdb provider id (smartdata.provider_ids).

Nixie 1.11 (S8, "Silo, fully native"): the rest of the native API the 1.11 streams test against, shaped as the OpenAPI says and checked
against the local Silo QA server's native port with GETs (2026-12-01). This module: RFC 9457 problem bodies on every refusal
(application/problem+json, matched by the last segment of type), system/identity, token lifetimes (native_token_ttl, 28,800 s as the
QA server; an expired token is 401 invalid_token) and refresh-token rotation (each used once; native_refresh_ttl), sign-out ending the
login session, device cancel and approve, the viewer gate (X-Profile-Id required where the contract says: 422; unknown: 404; a PIN
profile without its X-Profile-Token, bound to the login session: 403 profile_verification_required; five wrong PINs lock it five
minutes), the device-id charset (422), the pressure modes (native_burst: 429 or 503 bursts with Retry-After, counting requests that
came back early; native_quota: the hourly session bucket, /stream and /playback exempt; native_upgrade: 410 or 426
client_upgrade_required on every route) and the zero-Jellyfin counter (count_compat: every request to the layer, and every Jellyfin
path asked of Silo's own address; GET /__harness/silo-compat; the request log's "compat"). silonative_items.py: the catalog list (q,
sources, one sort term, signed cursors, seek, the window cursor, native_invalid_cursor), filters, search capabilities, item, show,
season, episode and person pages, collections, Home and user data; silonative_play.py: playback (start, progress, stop, replan),
the stream, HLS, subtitles, trickplay and signed artwork; silonative_events.py: the events socket. GET/POST /__harness/silo-native
reads the native state and ends sessions, expires tokens or makes a mark "in Silo's own web app".
"""
import base64
import collections
import hashlib
import hmac
import json
import os
import re
import secrets
import threading
import time
import urllib.parse
import uuid

NATIVE_PIN = "1234"
PAGE = b'<!doctype html><html><head><title>Silo</title><script type="module" src="/assets/silo-app.js"></script></head><body></body></html>'
PRIMARY = "prof-main"   # the account's primary profile (the Jellyfin layer's user data is this profile's)
LOCKED = "prof-locked"  # the PIN profile (native_profiles "pin")
KIDS = "prof-kids"      # 1.12 (B6, age limits): the PG profile (native_profiles "kids")
KIDS_CEILING = "PG"
# 1.12 (B6, age limits): a US content rating's minimum age, as Silo compares a profile's ceiling "by minimum age" (the app's
# SiloProfileLimits.AgeOf has the same list)
RATING_AGE = {"G": 0, "TV-Y": 0, "TV-G": 0, "TV-Y7": 7, "TV-Y7-FV": 7, "PG": 10, "TV-PG": 10, "PG-13": 13, "TV-14": 14, "R": 17,
              "TV-MA": 17, "NC-17": 18}


def is_native(outer, headers):
    """True for a request to Silo's own address (the silo profile, Host starting with localhost)."""
    return bool(outer.silo) and (headers.get("Host") or "").lower().startswith("localhost")


# ---- Nixie 1.11 (S8): what every route shares. RFC 9457 problem bodies as Silo writes them (type .../problems/<code>, title, status,
# detail, instance; errors for a validation failure), Content-Type application/problem+json and Cache-Control no-store, as the local
# Silo QA server answered them (2026-12-01). Clients match the last segment of type.

PROBLEMS = "https://siloserver.org/docs/api/v2/problems/"
TITLES = {"authentication_required": "Authentication required", "invalid_token": "Invalid token", "session_expired": "Session expired",
          "validation_failed": "Validation failed", "not_found": "Not found", "invalid_cursor": "Invalid cursor",
          "rate_limited": "Rate limited", "permission_denied": "Permission denied", "profile_verification_required":
          "Profile verification required", "progress_conflict": "Playback progress conflict", "installation_changed":
          "Playback installation changed", "idempotency_conflict": "Idempotency conflict", "conflict": "Conflict",
          "playback_session_ended": "Playback session ended", "playback_session_paused_timeout": "Playback session paused too long",
          "client_upgrade_required": "Client upgrade required", "dependency_unavailable": "Dependency unavailable",
          "login_failed": "Invalid credentials", "precondition_failed": "Precondition failed", "bad_request": "Bad request",
          "token_refresh_required": "Token refresh required"}
DETAILS = {"authentication_required": "Authentication is required.", "invalid_token": "The credential is invalid or expired.",
           "invalid_cursor": "The cursor is malformed, tampered with, or belongs to a different query.",
           "rate_limited": "Too many requests; retry after the Retry-After delay.", "not_found": "Not found",
           "client_upgrade_required": "This app is too old for this server; update it.",
           "profile_verification_required": "The declared profile is locked; verify it and retry with X-Profile-Token."}


def problem(h, status, code, detail="", errors=None, headers=None):
    """An RFC 9457 answer, as Silo's: the code is the last segment of type. Logged (the request log's report.problem), never a secret."""
    body = {"type": PROBLEMS + code, "title": TITLES.get(code, code.replace("_", " ").capitalize()), "status": status,
            "detail": detail or DETAILS.get(code, TITLES.get(code, code)), "instance": "urn:silo:request:" + secrets.token_hex(12)}
    if errors:
        body["errors"] = errors
    hdr = {"Cache-Control": "no-store"}
    hdr.update(headers or {})
    if h.extra is None:
        h.extra = {"problem": code}
    return h._send(status, json.dumps(body).encode("utf-8"), "application/problem+json", hdr)


def invalid(h, location, code, detail, status=422):
    """422 validation_failed at one location (header.x-profile-id, query.limit, body, path.id ...), as Silo names them."""
    return problem(h, status, "validation_failed", detail, [{"location": location, "code": code, "detail": detail}])


IMAGE_PARAMS = {"image_size", "poster_width", "backdrop_width", "logo_width", "still_width", "photo_width"}


def _unknown_params(h, known):
    """422 unknown_parameter for a query key the route doesn't take (case-sensitive, as Silo's). True when answered."""
    bad = [k for k in h.q if k not in known]
    if bad:
        invalid(h, "query." + bad[0], "unknown_parameter", "unknown query parameter")
        return True
    return False


def unknown_body(h, body, allowed, where="body"):
    """1.11 (the review): a request body's schema has additionalProperties false: a key outside it (Jellyfin's position_ticks, say)
    is 422 at body.<key>, as Silo answers it. True when answered."""
    if not isinstance(body, dict):
        invalid(h, where, "invalid", "a JSON object is required")
        return True
    bad = sorted(k for k in body if k not in allowed)
    if bad:
        invalid(h, "%s.%s" % (where, bad[0]), "unknown_field", "unknown field")
        return True
    return False


def ok(h, obj, status=200, headers=None):
    """A JSON answer with Silo's Cache-Control: no-store (or the headers given)."""
    hdr = {"Cache-Control": "no-store"}
    hdr.update(headers or {})
    return h._send(status, json.dumps(obj).encode("utf-8"), "application/json", hdr)


def iso(t):
    """An epoch time as Silo writes instants: RFC 3339 UTC with milliseconds."""
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(t)) + ".%03dZ" % int((t % 1) * 1000)


def b64(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def unb64(text):
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


class State:
    """Nixie 1.11 (S8): the silo-native profile's own state, one per server (Server.nstate). Tokens, tickets, PINs and stream
    references are random or signed per run and never logged or answered by a harness route."""

    def __init__(self):
        self.lock = threading.RLock()
        self.secret = secrets.token_bytes(32)          # signs cursors, stream references and artwork URLs
        self.token_meta = {}       # access token -> {"sid": login session, "exp": epoch}
        self.sessions = {}         # login session id -> {"uid", "refresh", "refresh_exp", "bucket", "bucket_t", "spent", "q429"}
        self.profile_tokens = {}   # X-Profile-Token -> {"profile", "sid"}
        self.pin_fails = {}        # profile -> [wrong count, first wrong at, locked until]
        self.userdata = {}         # profile -> {item id -> user data}, for every profile but the primary (whose is the layer's)
        self.dismissals = {}       # profile -> {(surface, content id): epoch}
        self.plays = {}            # playback session id -> its state (silonative_play)
        self.attempts = {}         # playback_attempt_id -> (request digest, decision, session id)
        self.tickets = {}          # events ticket -> {"uid", "sid", "profile", "exp"}
        self.sockets = []          # open events sockets (silonative_events.NativeSocket)
        self.compat = []           # Jellyfin-layer requests on the silo-native profile (the zero counter), newest last
        self.compat_counts = collections.Counter()
        self.burst_left = 0        # native_burst: answers still to refuse
        self.burst_until = {}      # token or address -> when its Retry-After ends (a request before it counts early); time.monotonic(),
                                   # never the PC clock: a clock stepped back made a late request look early (1.12.2)
        self.burst_early = 0
        self.burst_sent = 0
        self.cursor_refusals = 0   # native_invalid_cursor answers given
        self.cursor_mode_seen = None
        self.burst_mode_seen = None
        self.collections = None    # the personal collections (silonative_items), made once a library size
        self.etag_hits = 0         # conditional reads answered 304
        self.events_sent = collections.Counter()
        self.profiles_refused = 0  # 1.12 (B6, age limits): GET /profiles answered native_profiles_refuse


def state(outer):
    st = getattr(outer, "nstate", None)
    if st is None:
        st = outer.nstate = State()
    return st


def mode(outer, key, default=None):
    v = (outer.silo or {}).get(key)
    return default if v is None else v


def _profiles(outer):
    """The account's profiles, as GET /api/v2/profiles lists them (the QA server's shape)."""
    base = {"avatar": "", "avatar_source": "none", "is_child": False, "max_content_rating": "", "max_advisory_age": None,
            "require_advisory_age": False, "requests_allowed": True, "quality_preference": "", "language": "",
            "preferred_metadata_language": "", "subtitle_language": "", "subtitle_mode": "auto", "auto_skip_intro": False,
            "auto_skip_credits": False, "auto_skip_recap": False, "auto_play_next_preview": False, "show_forced_subtitles": True,
            "library_restrictions_enabled": False, "allowed_library_ids": [], "max_playback_quality": "",
            "created_at": "2026-11-28T12:08:10.000Z", "updated_at": "2026-11-28T12:08:10.000Z"}
    items = [dict(base, id=PRIMARY, name="Main", has_pin=False, is_primary=True)]
    if outer.silo.get("native_profiles") == "pin":
        # 1.22: native_pin_name names it (the PIN prompt's checks: "Kid", a 40-character name)
        items.append(dict(base, id=LOCKED, name=str(outer.silo.get("native_pin_name") or "locked"), has_pin=True, is_primary=False))
    if outer.silo.get("native_profiles") == "kids":   # 1.12 (B6, age limits): a child's profile with a content-rating ceiling
        items.append(dict(base, id=KIDS, name="Kids", has_pin=False, is_primary=False, is_child=True, max_content_rating=KIDS_CEILING))
    return items


def allows(outer, profile):
    """1.12 (B6, age limits): the acting profile's (X-Profile-Id) content-rating ceiling, as Silo applies it to every list and page: a
    test on a library item, or None when the profile has none. By minimum age (seasons and episodes carry their show's rating); a title
    with no rating, or one whose age isn't known (NR), is hidden under a ceiling, as Silo's "a title with neither does not match"."""
    found = next((p for p in _profiles(outer) if p["id"] == (profile or PRIMARY)), None)
    ceiling = (found or {}).get("max_content_rating") or ""
    if not ceiling:
        return None
    top = RATING_AGE.get(ceiling.upper())

    def ok(item):
        age = RATING_AGE.get((item.get("rating") or "").upper())
        return top is not None and age is not None and age <= top
    return ok


def allowed(outer, profile, item):
    """Whether the profile may see the library item (allows)."""
    ok = allows(outer, profile)
    return ok is None or bool(item and ok(item))


def _account(outer, uid):
    s = outer.silo or {}
    return {"id": uid, "username": outer.users[uid]["name"], "email": "", "role": s.get("native_role") or "user",
            "permissions": list(s.get("native_permissions") or []), "download_allowed": True, "password_change_required": False}


def _pair(outer, uid, sid=None):
    """A token pair: a new login session (or the one refreshed). The access token lives native_token_ttl seconds (28,800 on the QA
    server), the refresh token native_refresh_ttl; each refresh token is good once (rotation)."""
    st = state(outer)
    ttl = int(mode(outer, "native_token_ttl", 28800))
    token, refresh = secrets.token_hex(24), secrets.token_hex(24)
    now = time.time()
    with st.lock:
        if sid is None:
            sid = uuid.uuid4().hex
            st.sessions[sid] = {"uid": uid, "spent": 0, "q429": 0, "bucket": None, "bucket_t": now, "refreshes": 0}
        sess = st.sessions[sid]
        sess.update(refresh=refresh, refresh_exp=now + float(mode(outer, "native_refresh_ttl", 2592000)))
        outer.native_tokens[token] = uid
        outer.native_refresh[refresh] = uid   # 1.10 (silo, B1): a refresh token, used once
        st.token_meta[token] = {"sid": sid, "exp": now + ttl}
    return {"access_token": token, "refresh_token": refresh, "expires_in": ttl, "user": _account(outer, uid)}


def _bearer(h):
    auth = h.headers.get("Authorization") or ""
    return auth[7:] if auth.lower().startswith("bearer ") else ""


def login_session(outer, token):
    """The live login session id an access token belongs to, or None (unknown, expired or signed out)."""
    st = state(outer)
    meta = st.token_meta.get(token)
    if not meta or token not in outer.native_tokens or meta["exp"] <= time.time() or meta["sid"] not in st.sessions:
        return None
    return meta["sid"]


def _authenticate(outer, h, token):
    """(uid, login session id) for the request's access token, or answers 401: authentication_required without one,
    invalid_token for one unknown or expired (as the QA server answers both)."""
    if not token:
        problem(h, 401, "authentication_required")
        return None, None
    sid = login_session(outer, token)
    if sid is None:
        problem(h, 401, "invalid_token")
        return None, None
    return outer.native_tokens[token], sid


def viewer(outer, h, sid, required=True):
    """The acting profile (X-Profile-Id), as Silo's viewer gate checks it: absent and required, 422 at header.x-profile-id; unknown,
    404 Profile not found; a PIN profile without its X-Profile-Token for this login session, 403 profile_verification_required.
    Answers and returns None when refused; "" when absent and not required."""
    profile = h.headers.get("X-Profile-Id") or ""
    if not profile:
        if required:
            invalid(h, "header.x-profile-id", "required", "The X-Profile-Id header is required.")
            return None
        return ""
    known = {p["id"]: p for p in _profiles(outer)}
    if profile not in known:
        problem(h, 404, "not_found", "Profile not found")
        return None
    if known[profile]["has_pin"]:
        proof = state(outer).profile_tokens.get(h.headers.get("X-Profile-Token") or "")
        if not proof or proof["profile"] != profile or proof["sid"] != sid:
            problem(h, 403, "profile_verification_required")
            return None
    return profile


DEVICE_ID = re.compile(r"^[A-Za-z0-9._:-]{1,128}$")
QUOTA_EXEMPT = ("/stream/", "/playback/", "/auth/logout", "/auth/provider-logout")


def _pressure(outer, h, method, route):
    """The modes that refuse before a route runs: client_upgrade_required (native_upgrade 410 | 426), a device id Silo can't take (422),
    a burst of 429s or 503s with Retry-After (native_burst). True when answered."""
    st = state(outer)
    up = int(mode(outer, "native_upgrade", 0) or 0)
    if up in (410, 426):
        h.route = "native-upgrade"
        return problem(h, up, "client_upgrade_required") or True
    dev = h.headers.get("X-Silo-Device-Id")
    if dev is not None and not DEVICE_ID.match(dev):
        return invalid(h, "header.x-silo-device-id", "invalid", "The device id allows only letters, digits and . _ : -") or True
    burst = mode(outer, "native_burst")
    if burst:
        with st.lock:
            if burst is not st.burst_mode_seen:   # a new burst setting: its count starts again
                st.burst_mode_seen, st.burst_left = burst, int(burst.get("count") or 1)
            who = _bearer(h) or h.client_address[0]
            rx = burst.get("match") or ""
            if not rx or re.search(rx, route):
                wait = st.burst_until.get(who)
                if wait and time.monotonic() < wait:
                    st.burst_early += 1   # asked again before Retry-After ended
                if st.burst_left > 0:
                    st.burst_left -= 1
                    st.burst_sent += 1
                    after = int(burst.get("retry_after") or 2)
                    st.burst_until[who] = time.monotonic() + after
                    status = int(burst.get("status") or 429)
                    h.route = "native-burst"
                    if status == 503:
                        problem(h, 503, "dependency_unavailable", "The server can't check this now; retry after the Retry-After delay.",
                                headers={"Retry-After": str(after)})
                    else:
                        problem(h, 429, "rate_limited", headers={"Retry-After": str(after)})
                    return True
    return False


def _quota(outer, h, sid, route):
    """The hourly session quota (auth-api.md "Session quota"), when native_quota {"burst": N, "per_hour": R} is on: each native request
    of a login session spends one token of its bucket (stream, playback and sign-out exempt); an empty bucket is 429 rate_limited with
    Retry-After until the next token. Counted in every mode (the harness reads each session's spent)."""
    if route.startswith(QUOTA_EXEMPT):
        return False
    st = state(outer)
    q = mode(outer, "native_quota")
    with st.lock:
        sess = st.sessions.get(sid)
        if sess is None:
            return False
        sess["spent"] += 1
        if not q:
            return False
        size, rate = float(q.get("burst") or 30000), float(q.get("per_hour") or 10000) / 3600.0
        now = time.time()
        if sess.get("bucket") is None:
            sess["bucket"], sess["bucket_t"] = size, now
        sess["bucket"] = min(size, sess["bucket"] + (now - sess["bucket_t"]) * rate)
        sess["bucket_t"] = now
        if sess["bucket"] >= 1:
            sess["bucket"] -= 1
            return False
        sess["q429"] += 1
        after = max(1, int((1 - sess["bucket"]) / rate + 0.999)) if rate > 0 else 3600
    h.route = "native-quota"
    problem(h, 429, "rate_limited", headers={"Retry-After": str(after)})
    return True


def handle(outer, h, method, path):
    """Answer a request to Silo's own address. Returns after answering."""
    p = path.rstrip("/") or "/"
    s = outer.silo
    # Nixie 1.11 (S8, the review): Silo's paths and query keys are case-sensitive, as Silo's router is: /API/V2/... is 404, Limit= an
    # unknown parameter (422 where a route checks them); the request log keeps its lower-cased copy for redaction
    if not p.startswith("/api/v2/"):
        if p.startswith("/images/collection-templates/"):   # Nixie 1.12.1: a collection's unsigned picture (native_art_host "outside")
            import silonative_play
            return silonative_play.static_art(outer, h, method, p)
        if p.lower().startswith("/api/"):
            h.route = "native"
            return problem(h, 404, "not_found", "Not found")
        h.route = "native-page"
        return h._send(200, PAGE, "text/html; charset=utf-8")
    h.q = dict(getattr(h, "q_raw", None) or h.q)
    h.route = "native"
    route = p[len("/api/v2"):]
    st = state(outer)
    if _pressure(outer, h, method, route):
        return
    import silonative_items as items_mod
    import silonative_play as play_mod
    import silonative_events as events_mod
    if route == "/system/info" and method == "GET":
        return h._json(200, {"server_version": "1.0.0-fake", "api_major": 2, "contract_digest": "fake", "links": {
            "openapi": "/api/v2/openapi.json", "capabilities": "/api/v2/capabilities", "identity": "/api/v2/system/identity"}})
    if route == "/system/identity" and method == "GET":   # getServerIdentity (public)
        h.route = "native-identity"
        return ok(h, {"server_id": str(uuid.UUID(outer.server_id.replace("-", "")))}, headers={"Cache-Control": "no-cache"})
    if route == "/auth/login" and method == "POST":
        body = h._body()
        name = str(body.get("username") or "").lower()
        uid = next((u for u, v in outer.users.items() if v["name"].lower() == name), None)
        if s.get("lock_after") and outer.native_fails[name] >= s["lock_after"]:
            return problem(h, 429, "rate_limited", headers={"Retry-After": "900"})
        if uid is None or not secrets.compare_digest(outer.users[uid]["password"], str(body.get("password") or "")):
            outer.native_fails[name] += 1
            return problem(h, 401, "invalid_token", "Invalid username or password.")   # the contract's login_invalid_credentials
        h.extra = {"signin": "login"}   # 1.11 (S8): when a native sign-in succeeded (the gate's probe window opens here)
        return h._json(200, _pair(outer, uid))
    if route == "/auth/refresh" and method == "POST":   # 1.10 (silo, B1): refreshSession; 1.11: the refresh token rotates
        h.route = "native-refresh"
        given = str(h._body().get("refresh_token") or "")
        with st.lock:
            uid = outer.native_refresh.pop(given, None)
            sid = next((k for k, v in st.sessions.items() if v.get("refresh") == given), None) if uid is not None else None
            sess = st.sessions.get(sid) if sid else None
            if uid is None or sess is None or sess.get("refresh_exp", 0) <= time.time():
                return problem(h, 401, "session_expired", "Session has been revoked.")
            sess["refreshes"] = sess.get("refreshes", 0) + 1
        pair = _pair(outer, uid, sid)
        pair.pop("user", None)
        return h._json(200, pair)
    if route == "/auth/device/start" and method == "POST":
        code = "".join(secrets.choice("0123456789") for _ in range(8))
        dev = secrets.token_hex(16)
        outer.native_devices[dev] = {"code": code, "state": "pending", "uid": None}
        return h._json(201, {"device_code": dev, "user_code": code[:4] + "-" + code[4:], "match_code": "a b",
                             "verification_uri": outer.url.replace("127.0.0.1", "localhost") + "/activate",
                             "verification_uri_complete": "", "expires_at": iso(time.time() + 900), "expires_in": 900, "interval": 1,
                             "device_name": "", "device_platform": "", "client_purpose": "device_login", "temporary": False})
    if route == "/auth/device/poll" and method == "POST":
        entry = outer.native_devices.get(str(h._body().get("device_code") or ""))
        if not entry:
            return problem(h, 404, "not_found", "Device login not found")
        if entry["state"] == "approved":
            entry["state"] = "consumed"
            h.extra = {"signin": "device"}   # 1.11 (S8): the device sign-in's tokens handed over
            return h._json(200, {"status": "consumed", "poll_after": 1, "opened": True, "profile_id": "", "profile_token": "",
                                 "temporary": False, "tokens": _pair(outer, entry["uid"])})
        return h._json(200, {"status": entry["state"], "poll_after": 1, "opened": False, "profile_id": "", "profile_token": "",
                             "temporary": False})
    if route == "/auth/device/cancel" and method == "POST":   # cancelDeviceLogin (public): the waiting code ends
        h.route = "native-device-cancel"
        entry = outer.native_devices.get(str(h._body().get("device_code") or ""))
        if not entry:
            return problem(h, 404, "not_found", "Device login not found")
        if entry["state"] in ("pending", "approved"):
            entry["state"] = "canceled"
        return ok(h, {"status": entry["state"]})
    if route == "/auth/device/approve" and method == "POST":   # approveDeviceLogin: a signed-in login session decides
        h.route = "native-device-approve"
        uid, _ = _authenticate(outer, h, _bearer(h))
        if uid is None:
            return
        body = h._body()
        code = re.sub(r"\D", "", str(body.get("code") or ""))
        if not code and not body.get("token"):
            return invalid(h, "body.code", "required", "code or token is required")
        entry = next((e for e in outer.native_devices.values() if e["code"] == code), None)
        if not entry or entry["state"] in ("canceled", "denied", "expired"):
            return problem(h, 404, "not_found", "Device login not found")
        if entry["state"] != "pending":
            return problem(h, 409, "conflict", "This device login was already decided.")
        entry["state"], entry["uid"] = "approved", uid
        return ok(h, {"status": "approved"})
    if route == "/auth/device/deny" and method == "POST":   # denyDeviceLogin: authenticated, as approve (1.11, the review)
        h.route = "native-device-deny"
        uid, _ = _authenticate(outer, h, _bearer(h))
        if uid is None:
            return
        code = re.sub(r"\D", "", str(h._body().get("code") or ""))
        if not code:
            return invalid(h, "body.code", "required", "code or token is required")
        entry = next((e for e in outer.native_devices.values() if e["code"] == code), None)
        if not entry or entry["state"] in ("canceled", "expired"):
            return problem(h, 404, "not_found", "Device login not found")
        if entry["state"] not in ("pending", "denied"):
            return problem(h, 409, "conflict", "This device login was already decided.")
        entry["state"] = "denied"
        return h._json(200, {"status": "denied"})
    # media by URL: the plan's URLs authorize themselves (st), signed artwork is public (exp, sig), the socket takes its ticket
    if route.startswith("/artwork/") or route.startswith("/item-posters/"):
        return play_mod.artwork(outer, h, method, p)
    if route.startswith("/stream/") or route.startswith("/playback/transcode/"):
        return play_mod.media(outer, h, method, p[len("/api/v2"):])
    if route == "/events/ws":
        return events_mod.connect(outer, h)
    token = _bearer(h)
    uid, sid = _authenticate(outer, h, token)
    if uid is None:
        return
    if route == "/auth/logout" and method == "POST":
        signed_out(outer, token)
        return h._send(204)
    if _quota(outer, h, sid, route):
        return
    if route == "/profiles" and method == "GET":
        if viewer(outer, h, sid, required=False) is None:
            return
        refuse = int(mode(outer, "native_profiles_refuse", 0) or 0)
        if refuse:   # 1.12 (B6, age limits): the profiles (and so their limits) can't be read now
            st = state(outer)
            with st.lock:
                st.profiles_refused += 1
            h.route = "native-profiles-refused"
            return problem(h, refuse, "dependency_unavailable" if refuse == 503 else "internal_error",
                           "The server can't read the profiles now." if refuse == 503 else "Internal error")
        return h._json(200, {"items": _profiles(outer), "avatar_upload_enabled": False, "max_profiles": 5,
                             "max_advisory_age_supported": True, "require_advisory_age_supported": True,
                             "requests_allowed_supported": True})
    if route == "/user/libraries" and method == "GET":   # 1.10.0: listUserLibraries, each library's own box_sets_enabled
        h.route = "native-libraries"
        if viewer(outer, h, sid, required=False) is None:   # 1.11 (the review): a named PIN profile needs its proof
            return
        if _unknown_params(h, {"include_hidden"}):
            return
        lib = outer.lib
        kinds = {"movies": "movies", "tvshows": "series"}
        return h._json(200, {"items": [{"id": vid, "name": lib.items[vid]["Name"], "type": kinds.get(lib.items[vid].get("collection"), "mixed"),
                                        "sort_order": n, "box_sets_enabled": _box_sets_on(outer, vid)} for n, vid in enumerate(lib.views)]})
    if route == "/account/me" and method == "GET":   # 1.10 (B2's review of B0): getCurrentUser, whose account a native session is
        h.route = "native-account"   # 1.10 (silo, B3): and its role and permissions (marker_edit); one route, both kept (1.11 base)
        return h._json(200, _account(outer, uid))
    m = re.fullmatch(r"/profiles/([^/]+)/verify-pin", route)
    if m and method == "POST":
        h.route = "native-verify-pin"
        return _verify_pin(outer, h, sid, m.group(1))
    if route == "/compat/connect-info" and method == "GET":
        layer = s.get("native_layer", "on")
        url = {"on": outer.url, "badurl": "http://127.0.0.1:9", "nourl": ""}.get(layer, "")
        return h._json(200, {"jellyfin": {"enabled": layer != "off", "pending_restart": False, "public_url": url, "server_name": "Fake Silo"},
                             "account": {"password_login_available": bool(s.get("native_password_login")), "directory_login_available": False}})
    if route == "/auth/device/approve-handoff" and method == "POST":
        # the viewer gate (1.11, the review): a PIN profile's X-Profile-Token must be the proof verify-pin gave this login session
        if viewer(outer, h, sid) is None:
            return
        code = str(h._body().get("code") or "")
        with outer.lock:
            entry = next((e for e in outer.quick.values() if e["code"] == code), None)
            if entry:
                entry["user"] = uid
        return h._json(200, {"status": "approved"}) if entry else problem(h, 404, "not_found", "No such code.")
    m = re.fullmatch(r"/markers/files/([^/]+)", route)
    if outer.silo_native and m and method in ("GET", "PUT"):   # 1.10 (silo, B3): getFileMarkers, setFileMarkers
        h.route = "native-markers" if method == "GET" else "native-markers-put"
        # profile_scoped (the OpenAPI): 422 without the profile. 1.22: through the viewer gate like the other profile routes, so a PIN
        # profile without its proof is 403 here too (it answered 200, and the app took that as "Silo takes the proof again": a
        # video's own markers read ended the asking for the PIN). No real Silo has been seen answering this route without a proof.
        # Only a profile the account has goes through the gate: for any other, the answers stay as the QA server gave them
        # (2026-12-01: an admin's PUT with a profile that is not the primary one is 403, not the gate's 404).
        profile = h.headers.get("X-Profile-Id")
        if (not profile or any(p["id"] == profile for p in _profiles(outer))) and viewer(outer, h, sid) is None:
            return
        if _unknown_params(h, set()):
            return
        return _markers(outer, h, method, urllib.parse.unquote(m.group(1)), uid)
    if route == "/events/capabilities" and method == "GET":   # authenticated, no profile needed (the QA server's)
        return events_mod.capabilities(outer, h)
    m = re.fullmatch(r"/catalog/items/([^/]+)/box-set", route)
    if outer.silo_native and m and method == "GET":   # 1.10 (silo, B1): getCatalogItemBoxSet
        if viewer(outer, h, sid) is None:   # profile_scoped (the OpenAPI): 422 without the profile
            return
        h.route = "native-box-set"
        if _unknown_params(h, {"library_id"} | IMAGE_PARAMS):
            return
        return h._json(200, _box_set(outer, urllib.parse.unquote(m.group(1))))
    # Nixie 1.13 (silo2): Silo's rows, favorites, the watch history, a show's kept audio, the household's title standings
    import silonative_more
    if outer.silo_native and silonative_more.handles(route):
        return silonative_more.route(outer, h, method, route, uid, sid)
    # Nixie 1.10 (silo, B2): the recommendations and Not interested (similar's cards carry the profile's own state since 1.11)
    if outer.silo_native and (route.startswith("/recommendations/") or route.startswith("/not-interested") or route == "/capabilities/not-interested"):
        if viewer(outer, h, sid) is None:   # profile_scoped
            return
        known = (IMAGE_PARAMS | {"limit"} if route.startswith("/recommendations/") else
                 IMAGE_PARAMS | {"limit", "cursor"} if route == "/not-interested" else set())
        if _unknown_params(h, known):   # 1.11 (the review): Silo's query keys, case-sensitive
            return
        return _recs(outer, h, method, route)
    # Nixie 1.12 (silo, B7): Seasonal Picks' holidays and the profile's Home rows (silonative_seasonal; the row's cards are
    # silonative_items' /home/sections/{id}/items)
    if outer.silo_native and route in ("/sections/seasonal-themes", "/profile/sections/settings") and method == "GET":
        import silonative_seasonal
        profile = viewer(outer, h, sid)   # profile_scoped
        if profile is None:
            return
        if _unknown_params(h, {"scope", "library_id"} if route == "/profile/sections/settings" else set()):
            return
        if route == "/profile/sections/settings" and silonative_more.sections(outer, h, profile):   # 1.13 (silo2): native_sections
            return
        return silonative_seasonal.themes(outer, h) if route == "/sections/seasonal-themes" else silonative_seasonal.settings(outer, h, profile)

    # Nixie 1.12 (silo, B4): the profile's ratings
    if outer.silo_native and (route == "/ratings" or route.startswith("/ratings/")):
        h.route = "native-ratings"
        if viewer(outer, h, sid) is None:   # profile_scoped
            return
        if _unknown_params(h, {"limit", "cursor"} if route == "/ratings" else set()):
            return
        return _ratings(outer, h, method, route)
    if outer.silo_native:
        # Nixie 1.11 (S8): the rest of the native API (silonative_items: catalog, pages, home, user data; silonative_play: playback;
        # silonative_events: the socket's ticket)
        if route == "/events/ws-ticket" and method == "POST":
            profile = viewer(outer, h, sid, required=False)
            if profile is None:
                return
            return events_mod.ticket(outer, h, uid, sid, profile)
        if route.startswith("/playback/") or route.startswith("/watch/"):
            if play_mod.route(outer, h, method, route, uid, sid):
                return
        elif items_mod.route(outer, h, method, route, uid, sid):
            return
    return problem(h, 404, "not_found", "Not found")


# ---- Nixie 1.11 (S8): the zero-Jellyfin counter. On the silo-native profile every request to the Jellyfin layer (the listener reached as
# 127.0.0.1, the harness's own /__harness/ routes aside) is a "layer" request; a Jellyfin path asked of Silo's own address (not /api/,
# not its web app's pages) a "probe"; and a native call whose only use is the Jellyfin layer (compat/connect-info, approve-handoff) a
# "handoff". Each is counted when it arrives, so a request the server holds (the layer's /socket) counts at once. A 1.11 run on a
# native Silo server makes no layer or handoff request, and no probe after it signs in (tools\gate\checks\silo111-common.ps1's
# Test-SiloZeroCompat fails the run on any). (S10: connect-info was let through for a while when S1 read it at sign-in; S1's
# cc4e3eb2 dropped that read, so it counts again.)

WEB_APP = re.compile(r"^/(?:$|activate\b|assets/|images/collection-templates/|favicon\.ico$|manifest\.webmanifest$|robots\.txt$)", re.I)
HANDOFF = ("/api/v2/compat/connect-info", "/api/v2/auth/device/approve-handoff")
_IDS = re.compile(r"[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}")


def count_compat(outer, h, path):
    """Counts a request as it arrives: its record (kind layer | probe | handoff, filled in with its route and status when it is
    answered), or None for a request that isn't one."""
    if path.lower().startswith("/__harness/"):
        return None
    if is_native(outer, h.headers):
        clean = path.rstrip("/") or "/"
        if clean in HANDOFF:
            kind = "handoff"
        elif path.lower().startswith("/api/") or WEB_APP.match(path):
            return None
        else:
            kind = "probe"
    else:
        kind = "layer"
    record = {"t": round(time.time(), 4), "kind": kind, "method": h.command, "path": _IDS.sub("{id}", path), "route": None,
              "status": None, "ua": (h.headers.get("User-Agent") or "")[:60]}
    st = state(outer)
    with st.lock:
        st.compat_counts[kind] += 1
        st.compat.append(record)
        del st.compat[:-500]
    return record


def annotate(outer, h, path, entry):
    """The request log entry of a counted request (compat: its kind; arrived: when it came) and a native one's acting profile."""
    if h.compat is not None:
        h.compat.update(route=entry["route"], status=entry["status"])
        entry["compat"] = h.compat["kind"]
        entry["arrived"] = h.compat["t"]
    if is_native(outer, h.headers) and h.headers.get("X-Profile-Id"):
        entry["profile"] = h.headers["X-Profile-Id"][:40]


def compat_summary(outer, since=None):
    """The counter: every kind's count, the paths, the first and last requests; with since (epoch), the counts of the requests that
    arrived at or after it."""
    st = state(outer)
    with st.lock:
        by = collections.Counter("%s %s" % (c["method"], c["path"]) for c in st.compat)
        out = {"layer": st.compat_counts["layer"], "probe": st.compat_counts["probe"], "handoff": st.compat_counts["handoff"],
               "by_path": dict(by.most_common(40)), "first": [dict(c) for c in st.compat[:20]], "last": [dict(c) for c in st.compat[-20:]]}
        if since is not None:
            late = [c for c in st.compat if c["t"] >= float(since)]
            out["since"] = {"t": float(since), **{k: sum(1 for c in late if c["kind"] == k) for k in ("layer", "probe", "handoff")},
                            "first": [dict(c) for c in late[:10]]}
        return out


def compat_reset(outer):
    st = state(outer)
    with st.lock:
        st.compat.clear()
        st.compat_counts.clear()


def harness(outer, body):
    """GET /__harness/silo-native: the native API's state, never a token, ticket, PIN proof or stream reference. POST actions:
    {"end_session": id | "all"} (an administrator ends playback: 410 from then on), {"expire_tokens": true} (every access token expires
    now: the next request is 401 invalid_token, a refresh works), {"mark": {"content_id", "played": bool | "favorite": bool | "watchlist": bool,
    "profile"}} (a mark made in Silo's own web app: the user data changes and the socket hears user_state.changed; 1.12: "watchlist" puts a
    film or show on the profile's watchlist or takes it off)."""
    import silonative_items
    import silonative_play
    import silonative_events
    st = state(outer)
    done = {}
    if body.get("end_session"):
        done["ended"] = silonative_play.end_session(outer, str(body["end_session"]))
    if body.get("expire_tokens"):
        with st.lock:
            for meta in st.token_meta.values():
                meta["exp"] = time.time() - 1
        done["expired"] = len(st.token_meta)
    if body.get("end_proofs"):
        # Nixie 1.22: {"end_proofs": true}: Silo stops taking every PIN proof it issued (expired or revoked on its side): the next
        # request as a PIN profile is 403 profile_verification_required; the login sessions and their tokens go on, and the PIN
        # (verify-pin) gives a new proof
        with st.lock:
            done["proofs_ended"] = len(st.profile_tokens)
            st.profile_tokens.clear()
    mark = body.get("mark")
    if isinstance(mark, dict):
        item = silonative_items.item_of(outer, str(mark.get("content_id") or ""))
        profile = str(mark.get("profile") or PRIMARY)
        if not item:
            done["mark"] = "no such content id"
        else:
            cid = silonative_items.cid_of(outer, item)
            with outer.lib.lock:
                targets = [item] if item["kind"] in ("movie", "episode") else outer.lib.descendants(item["Id"])
                if "played" in mark:
                    for t in targets:
                        if t["kind"] in ("movie", "episode"):
                            silonative_items._ud_w(outer, profile, t["Id"]).update(played=bool(mark["played"]), position=0,
                                                                                    last_played=silonative_items._now_dt())
                if "favorite" in mark:
                    silonative_items._ud_w(outer, profile, item["Id"])["favorite"] = bool(mark["favorite"])
            told = 0
            if "played" in mark:
                told += silonative_events.user_state(outer, profile, cid, "watched", played=bool(mark["played"]))
            if "favorite" in mark:
                told += silonative_events.user_state(outer, profile, cid, "favorite", is_favorite=bool(mark["favorite"]))
            if "watchlist" in mark and item["kind"] in ("movie", "series"):   # 1.12 (Silo extras, B6)
                import silonative_watchlist
                listed, _ = silonative_watchlist._lists(outer, profile)
                with st.lock:
                    if mark["watchlist"]:
                        listed.setdefault(item["Id"], time.time())
                    else:
                        listed.pop(item["Id"], None)
                told += silonative_events.user_state(outer, profile, cid, "watchlist", in_watchlist=bool(mark["watchlist"]))
            done["mark"] = {"content_id": cid, "told": told}
    # 1.13.1 (native_curated_elsewhere): each curated collection, the library it is listed in and its titles' names (read before st.lock:
    # curated_elsewhere takes the catalog's own lock)
    curated = [{"id": cid, "name": col["name"], "library_id": vid, "titles": [outer.lib.items[i]["Name"] for i in col["items"]]}
               for vid, cols in silonative_items.curated_elsewhere(outer).items() for cid, col in cols.items()]
    now = time.time()
    with st.lock:
        plays = []
        for sid_, p in st.plays.items():
            silonative_play._expire(outer, p)
            plays.append({"session_id": sid_, "content_id": silonative_items.cid_of(outer, outer.lib.items[p["item_id"]]) if p["item_id"] in outer.lib.items else None,
                          "profile": p["profile"], "delivery": p["delivery"], "ended": p["ended"], "accepted": p["accepted"],
                          "stop_id_kind": None if not p["receipt"] else ("client" if p["ended"] == "stopped" else "server"),
                          "replans": len(p["replans"]), "plans": len(p["plan_ids"]), "idle_s": round(now - p["last_seen"], 1)})
        sessions = [{"refreshes": s.get("refreshes", 0), "spent": s.get("spent", 0), "quota_429": s.get("q429", 0),
                     "bucket": None if s.get("bucket") is None else round(s["bucket"], 2)} for s in st.sessions.values()]
        out = {"done": done, "login_sessions": sessions, "plays": plays,
               "sockets": [{"profile": w.profile or PRIMARY, "channels": sorted(w.channels)} for w in st.sockets],
               "events": dict(st.events_sent), "event_log": list(getattr(st, "event_log", []))[-50:],
               "burst": {"sent": st.burst_sent, "early": st.burst_early, "left": st.burst_left},
               "cursor_refusals": st.cursor_refusals, "etag_304": st.etag_hits,
               "watchlist_writes": dict(getattr(st, "watchlist_writes", None) or {"item": 0, "title": 0}),   # 1.12 (B6)
               "watchlist_seeded": list(getattr(st, "watchlist_seeded", None) or []),   # 1.12 (B6, age limits)
               "watchlist_spare": getattr(st, "watchlist_spare", None),
               "profiles_refused": st.profiles_refused,
               "curated_elsewhere": curated,   # 1.13.1 (native_curated_elsewhere)
               "pin_locked": sorted(k for k, v in st.pin_fails.items() if v[2] > now),
               "compat": {"layer": st.compat_counts["layer"], "probe": st.compat_counts["probe"]}}
    return out


def titles_changed(outer, added, removed):
    """The harness added or removed titles: catalog.item.changed (added | removed) to the native socket's catalog subscribers."""
    import silonative_items
    import silonative_events
    old = dict((outer.native_cache.get("ids") or {}).get("cid") or {})
    gone = [old[i] for i in removed if i in old]
    fresh = silonative_items.ids(outer)["cid"]
    for i in added:
        if i in fresh:
            silonative_events.catalog(outer, fresh[i], "added", outer.lib.items[i].get("view"))
    for cid in gone:
        silonative_events.catalog(outer, cid, "removed")


def signed_out(outer, token):
    """POST /auth/logout: the login session ends (its access and refresh tokens, its profile proofs and stream references); its
    sockets close with 4002 credential_invalid."""
    st = state(outer)
    with st.lock:
        meta = st.token_meta.pop(token, None)
        outer.native_tokens.pop(token, None)
        if not meta:
            return
        sid = meta["sid"]
        sess = st.sessions.pop(sid, None)
        for t in [t for t, m in st.token_meta.items() if m["sid"] == sid]:
            st.token_meta.pop(t, None)
            outer.native_tokens.pop(t, None)
        if sess:
            outer.native_refresh.pop(sess.get("refresh"), None)
        for k in [k for k, v in st.profile_tokens.items() if v["sid"] == sid]:
            st.profile_tokens.pop(k, None)
    import silonative_events
    silonative_events.close_session(outer, sid, 4002, "credential_invalid")


def _verify_pin(outer, h, sid, profile):
    """verifyProfilePIN: a match issues an X-Profile-Token bound to this login session; a wrong PIN is 200 valid false; the fifth wrong
    one in five minutes locks the profile for five minutes, every check then 429 rate_limited with the seconds left (auth-api.md)."""
    st = state(outer)
    known = {p["id"]: p for p in _profiles(outer)}
    if profile not in known:
        return problem(h, 404, "not_found", "Profile not found")
    now = time.time()
    with st.lock:
        fails = st.pin_fails.get(profile)
        if fails and fails[2] > now:
            return problem(h, 429, "rate_limited", "This profile is locked after too many wrong PINs.",
                           headers={"Retry-After": str(int(fails[2] - now + 0.999))})
        if fails and now - fails[1] > 300:
            fails = None
        good = known[profile]["has_pin"] and str(h._body().get("pin")) == NATIVE_PIN
        if good:
            st.pin_fails.pop(profile, None)
            token = "pt-" + secrets.token_hex(16)
            st.profile_tokens[token] = {"profile": profile, "sid": sid}
            return h._json(200, {"valid": True, "expires_at": None, "profile_token": token})
        fails = fails or [0, now, 0]
        fails[0] += 1
        if fails[0] >= 5:
            fails[2] = now + 300
        st.pin_fails[profile] = fails
    return h._json(200, {"valid": False, "expires_at": None})


# ---- Nixie 1.10 (silo, B1): the native catalog of the silo-native profile

HERE = os.path.dirname(os.path.abspath(__file__))
_FALLBACK_KEYWORDS = ["heist", "bank robbery", "serial killer", "time travel", "christmas", "ghost", "dystopia", "based on novel or book",
                      "coming of age", "cyberpunk", "kaiju", "whodunit", "murder mystery", "world war ii", "alien invasion"]
JUNK_KEYWORDS = ["duringcreditsstinger", "aftercreditsstinger", "woman director", "sequel", "remake", "friendship", "revenge", "love"]
NETWORKS = ["HBO", "BBC One", "Netflix", "AMC", "FX", "NBC", "CBS", "Channel 4", "tvN", "Adult Swim", "Showtime", "ITV1", "FOX", "ABC (US)"]
_lock = threading.RLock()   # the catalog caches are each server's own (outer.native_cache); re-entered by the id map (1.11)
_words = {}


def _rule_keywords():
    """The categories' own film keywords (Data\\micro-genres.json), so the native keywords make categories; a few when the file isn't there."""
    if "keywords" not in _words:
        path = os.path.join(HERE, "..", "..", "..", "ui", "FluentFin.Core", "SmartCollections", "Data", "micro-genres.json")
        words = set()
        try:
            with open(path, encoding="utf-8-sig") as f:
                for c in json.load(f)["categories"]:
                    if c.get("kind") == "films":
                        words.update(c["rule"].get("keywordsAny", []) + c["rule"].get("keywordsAll", []))
        except (OSError, ValueError, KeyError):
            pass
        _words["keywords"] = sorted(words) or _FALLBACK_KEYWORDS
    return _words["keywords"]


def _n(seed, mod):
    return int(hashlib.md5(seed.encode()).hexdigest()[:8], 16) % mod


def _tmdb(outer, item):
    import smartdata
    return smartdata.provider_ids(outer.lib, item)["Tmdb"]


def _content_id(outer, item):
    """A title's content id: movie-tmdb-N or series-tmdb-N, N its Tmdb id (1.11: seasons and episodes too, season-tmdb-N-S and
    episode-tmdb-N-S-E as the QA server's season-tvdb-N-S; two titles the fake gave one Tmdb id get ~2, ~3: silonative_items.ids)."""
    import silonative_items
    cid = silonative_items.ids(outer)["cid"].get(item["Id"])
    return cid or "%s-tmdb-%s" % ("movie" if item["kind"] == "movie" else "series", _tmdb(outer, item))


def _titles(outer):
    """The films and shows newest first (by when each was added), made once a library size (the titles harness adds remake it)."""
    items = outer.lib.items
    with _lock:
        _cache = outer.native_cache
        n = len(items)
        if _cache.get("titles_n") != n:
            titles = [i for i, v in items.items() if v.get("kind") in ("movie", "series") and not v.get("playlist")]
            titles.sort(key=lambda i: (items[i]["created"], i), reverse=True)
            for k in [k for k in _cache if k not in ("titles", "titles_n")]:
                _cache.pop(k, None)   # everything else made from the library is made again (box sets, the id map, sorted pools)
            _cache["titles"], _cache["titles_n"] = titles, n
        return _cache["titles"]


def _facts(outer, item):
    """1.10 (silo, B1): a title's generated facts (keywords from the categories' own, critics on some, networks on shows)."""
    iid = item["Id"]
    words = _rule_keywords()
    k = _n("k:" + iid, 7)   # 0 to 6 of the categories' keywords, and some junk
    keywords = sorted({words[_n("w%d:%s" % (j, iid), len(words))] for j in range(k)} | {JUNK_KEYWORDS[_n("j:" + iid, len(JUNK_KEYWORDS))]})
    facts = {"keywords": keywords, "tmdb_id": _tmdb(outer, item), "imdb_id": "tt%07d" % (int(iid[6:12], 16) % 10000000),
             "rating_tmdb": round(float(item.get("community") or 6.0) - 0.3, 3), "rating_imdb": item.get("community")}
    if _n("c:" + iid, 4) == 0:
        facts["rating_rt_critic"] = 20 + _n("cv:" + iid, 80)
    if _n("a:" + iid, 3) == 0:
        facts["rating_rt_audience"] = 30 + _n("av:" + iid, 70)
    if item["kind"] == "series":
        facts["networks"] = [NETWORKS[_n("n:" + iid, len(NETWORKS))]]
    else:
        facts["runtime"] = 80 + _n("r:" + iid, 70)
    return facts


def _card(outer, item, profile=None, surface="list"):
    """A CatalogItem card (1.11: silonative_items.card: the profile's own user_state, signed artwork, play_content_id ...)."""
    import silonative_items
    return silonative_items.card(outer, item, profile, surface)


def _base(name):
    """A sequel's franchise ("The Silent Harbor 3" -> "The Silent Harbor"); None for a title that isn't one."""
    m = re.fullmatch(r"(.+) (\d+)", name or "")
    return m.group(1) if m else None


def _box_sets(outer):
    """The box sets: each TMDb collection the fixture files films in (smartdata's franchises: its id is the box set's), and the big
    library's sequels ("X", "X 2", "X 3": an id made from the name); two films at least, as a library's box_set_min_movies."""
    _titles(outer)   # a library that changed makes them again
    with _lock:
        _cache = outer.native_cache
        if "box_sets" not in _cache:
            items = outer.lib.items
            sets = {}
            names = {v["Name"]: i for i, v in items.items() if v.get("kind") == "movie"}
            for i, v in items.items():
                if v.get("kind") != "movie":
                    continue
                if v.get("tmdb_collection"):
                    sets.setdefault(("tmdb", v["tmdb_collection"]), []).append(i)
                elif _base(v["Name"]) in names:
                    key = ("seq", _base(v["Name"]))
                    if key not in sets:
                        sets[key] = [names[_base(v["Name"])]]
                    sets[key].append(i)
            by_member = {}
            for key, members in sets.items():
                if len(members) >= 2:
                    for m in members:
                        by_member[m] = key
            _cache["box_sets"], _cache["box_members"] = sets, by_member
            _cache["by_cid"] = {_content_id(outer, items[i]): i for i, v in items.items() if v.get("kind") == "movie"}
        return _cache["box_sets"], _cache["box_members"], _cache["by_cid"]


def _box_sets_on(outer, vid):
    """Nixie 1.10.0: a library's box_sets_enabled (native_box_sets): movie and mixed libraries only; "some" is every one but
    Documentaries (a library with them off beside ones with them on), "on" every one, "off" none."""
    view = outer.lib.items.get(vid) or {}
    if view.get("collection") not in ("movies", None):
        return False
    mode = (outer.silo or {}).get("native_box_sets", "some")
    return mode == "on" or (mode == "some" and view.get("Name") != "Documentaries")


def _box_set_named(outer, key, films):
    """(id, title, its films by year then name) of a box set as its library shows it, or None when it shows fewer than two (1.12, m8:
    _box_set's and collections/server's). A TMDb collection's id is TMDb's; a sequels' one is made from the name."""
    on = [m for m in films if _box_sets_on(outer, outer.lib.items[m].get("view"))]   # the films the box set's library shows
    if len(on) < 2:
        return None
    members = sorted(on, key=lambda m: (outer.lib.items[m].get("year") or 0, outer.lib.items[m]["Name"]))
    first = outer.lib.items[members[0]]["Name"]
    set_id, title = (key[1], first + " Box Set") if key[0] == "tmdb" else (str(100000 + _n("set:" + key[1], 900000)), key[1] + " Box Set")
    return set_id, title, members


def _box_set(outer, content_id):
    sets, by_member, by_cid = _box_sets(outer)
    iid = by_cid.get(content_id)
    if iid is None or iid not in by_member or not _box_sets_on(outer, outer.lib.items[iid].get("view")):
        return {}   # in no box set, or in a library with box sets off ("box_set is absent")
    named = _box_set_named(outer, by_member[iid], sets[by_member[iid]])
    if named is None:
        return {}
    set_id, title, members = named
    return {"box_set": {"id": set_id, "title": title, "library_id": "fake-movies",
                        "movie_count": len(members), "played_count": 0,
                        "items": [_card(outer, outer.lib.items[m]) for m in members]}}


# ---- Nixie 1.10 (silo, B2): the recommendations of the silo-native profile
#
# GET /api/v2/recommendations/for-you/rows: one "cluster" row per genre of the titles the user played (two or more played of it), each
# up to `limit` unplayed titles of that genre and the played ones' kind, and a "popular" row (no taste cluster, which Nixie leaves out);
# GET /recommendations/because-watched/{content_id} and /similar/{content_id}: unplayed titles of its kind sharing its first genre (two
# different orders); GET /capabilities/not-interested; GET, PUT and DELETE /not-interested[/{content_id}] (an episode's or season's is
# 422, as the contract says). Each route is logged under its own name (native-recs-rows, native-recs-because, native-recs-similar,
# native-capability, native-not-interested) so a run counts them. SILO_DEFAULTS' native_recs (on | off | empty) and native_not_interested
# (available | disabled) set the modes.


def _played(outer):
    """The titles the user played: a film played, a show with an episode played (the layer's user data); ids."""
    lib = outer.lib
    with lib.lock:
        marks = [(i, dict(u)) for i, u in lib.user.items() if u.get("played")]
    out = set()
    for iid, _ in marks:
        item = lib.items.get(iid)
        if not item:
            continue
        if item["kind"] == "movie":
            out.add(iid)
        elif item["kind"] == "episode" and item.get("series"):
            out.add(item["series"])
        elif item["kind"] == "series":
            out.add(iid)
    return out


def _genre_pools(outer):
    """Each (kind, genre)'s titles in a fixed order of their own (a hash), and each content id's title: made once a library size."""
    _titles(outer)
    with _lock:
        _cache = outer.native_cache
        if "genre_pools" not in _cache:
            items = outer.lib.items
            pools = {}
            for iid in _cache["titles"]:
                item = items[iid]
                for g in item.get("genres") or []:
                    pools.setdefault((item["kind"], g), []).append(iid)
            for key in pools:
                pools[key].sort(key=lambda i: _n("p:" + i, 1 << 30))
            _cache["genre_pools"] = pools
            _cache["cid_title"] = {_content_id(outer, items[i]): i for i in _cache["titles"]}
        return _cache["genre_pools"], _cache["cid_title"]


def _unplayed_of(outer, kind, genre, played, skip, limit, start=0, profile=None):
    pools, _ = _genre_pools(outer)
    pool = pools.get((kind, genre), [])
    out = []
    marked = set(_marks(outer, profile))
    limit_ok = allows(outer, profile)   # 1.12 (B6, age limits): what the profile's ceiling hides is never recommended
    n = len(pool)
    for k in range(n):
        iid = pool[(start + k) % n]
        if iid in played or iid in skip or _content_id(outer, outer.lib.items[iid]) in marked or (limit_ok and not limit_ok(outer.lib.items[iid])):
            continue
        out.append(iid)
        if len(out) >= limit:
            break
    return out


def _cards_body(outer, ids, profile=None):
    return {"items": [_card(outer, outer.lib.items[i], profile) for i in ids]}


def _limit(h, most=50):
    try:
        limit = int(h._one("limit") or 20)
    except ValueError:
        return None
    return limit if 1 <= limit <= most else None


def _marks(outer, profile):
    """The content ids a profile marked Not interested, newest first (each profile its own: Silo's marks are the acting profile's)."""
    return outer.native_not_interested.setdefault(profile or "", [])


def _recs(outer, h, method, route):
    s = outer.silo
    profile = h.headers.get("X-Profile-Id")
    mode = s.get("native_recs", "on")
    if route == "/capabilities/not-interested" and method == "GET":
        h.route = "native-capability"
        state = s.get("native_not_interested", "available")
        return h._json(200, {"revision": "r-" + state, "state": state, "allowed": state == "available"})
    if route.startswith("/not-interested"):
        h.route = "native-not-interested"
        if s.get("native_not_interested", "available") != "available":
            return problem(h, 403, "permission_denied")
        if route == "/not-interested" and method == "GET":
            limit = _limit(h, 200)
            if limit is None:
                return problem(h, 422, "validation_failed")
            _, by_cid = _genre_pools(outer)
            ids = [by_cid[c] for c in _marks(outer, profile) if c in by_cid]
            start = int(h._one("cursor") or 0)
            page = ids[start:start + limit]
            more = start + limit < len(ids)
            body = _cards_body(outer, page, profile)
            body["page"] = {"has_more": True, "next_cursor": str(start + limit)} if more else {"has_more": False}
            return h._json(200, body)
        m = re.fullmatch(r"/not-interested/([^/]+)", route)
        if not m:
            return problem(h, 404, "not_found", "Not found")
        cid = urllib.parse.unquote(m.group(1))
        _, by_cid = _genre_pools(outer)
        if cid not in by_cid:
            # an episode's, a season's or one the catalog hasn't: the contract refuses those
            return (invalid(h, "path.item_id", "invalid", "Not interested takes a movie or a series") if cid.startswith(("episode-", "season-"))
                    else problem(h, 404, "not_found", "Item not found"))
        with _lock:
            marks = _marks(outer, profile)
            if method == "PUT":
                changed = cid not in marks
                if cid in marks:
                    marks.remove(cid)
                marks.insert(0, cid)
                if changed:   # 1.11 (S8): the socket's user_state.changed, change not_interested (catalog-api.md)
                    import silonative_events
                    silonative_events.user_state(outer, profile, cid, "not_interested", not_interested=True)
                return h._send(204)
            if method == "DELETE":
                if cid in marks:
                    marks.remove(cid)
                    import silonative_events
                    silonative_events.user_state(outer, profile, cid, "not_interested", not_interested=False)
                return h._send(204)
            if method == "GET":
                return h._json(200, {"item_id": cid, "marked_at": "2026-12-01T12:00:00.000Z"}) if cid in marks else problem(h, 404, "not_found", "Not found")
        return problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if method != "GET":
        return problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if mode == "off":
        h.route = "native-recs-off"
        return problem(h, 404, "not_found", "Not found")
    limit = _limit(h)
    if limit is None:
        return problem(h, 422, "validation_failed")
    items = outer.lib.items
    played = _played(outer)
    if route == "/recommendations/for-you/rows":
        h.route = "native-recs-rows"
        if mode == "empty":
            return h._json(200, {"items": []})
        by_genre = {}
        for iid in played:
            item = items.get(iid)
            if item and item.get("genres"):
                by_genre.setdefault(item["genres"][0], []).append(item["kind"])
        rows = []
        for genre, kinds in sorted(by_genre.items(), key=lambda x: (-len(x[1]), x[0])):
            if len(kinds) < 2:
                continue
            kind = max(set(kinds), key=kinds.count)
            ids = _unplayed_of(outer, kind, genre, played, set(), limit, profile=profile)
            if ids:
                rows.append({"type": "cluster", "key": str(len(rows)), "kind": "cluster", "title": "Because you enjoy " + genre,
                             "title_key": "recommendations.cluster", "items": [_card(outer, items[i], profile) for i in ids]})
            if len(rows) >= 8:
                break
        _, by_cid = _genre_pools(outer)
        popular = [i for i in list(by_cid.values())[:limit] if i not in played]
        rows.append({"type": "popular", "key": "popular", "title": "Popular", "items": [_card(outer, items[i], profile) for i in popular]})
        return h._json(200, {"items": rows})
    m = re.fullmatch(r"/recommendations/(because-watched|similar)/([^/]+)", route)
    if m:
        h.route = "native-recs-" + ("because" if m.group(1) == "because-watched" else "similar")
        _, by_cid = _genre_pools(outer)
        iid = by_cid.get(urllib.parse.unquote(m.group(2)))
        if iid is None:
            return problem(h, 404, "not_found", "Not found")
        if mode == "empty":
            return h._json(200, {"items": []})
        item = items[iid]
        genres = item.get("genres") or []
        if not genres:
            return h._json(200, {"items": []})
        start = _n(("b:" if h.route.endswith("because") else "s:") + iid, 1 << 20)
        return h._json(200, _cards_body(outer, _unplayed_of(outer, item["kind"], genres[0], played, {iid}, limit, start, profile=profile), profile))
    h.route = "native-recs"
    return problem(h, 404, "not_found", "Not found")
# ---- Nixie 1.12 (silo, B4): the profile's ratings, as the QA server answers them
#
# GET /api/v2/ratings?limit=&cursor=: {items: [{item_id, rating, rated_at}], page: {has_more, next_cursor?}}, the most recently rated
# first (limit 1-200, default 50; anything else 422). GET /ratings/{content_id}: the entry, or 404 when it has none. PUT with {"rating": n}
# (1-10, else 422; any other key 422): 204. DELETE: 204, rated or not. A film's or a show's only: a season's or an episode's is 404, as one
# the catalog hasn't. Each profile its own. Logged as native-ratings; SILO_DEFAULTS' native_ratings (on | down) sets the mode.

def _ratings_of(outer, profile):
    """A profile's ratings: content id -> {"rating", "rated_at", "seq"} (each profile its own: Silo's are the acting profile's)."""
    return outer.native_ratings.setdefault(profile or "", {})


def _rating_entry(cid, r):
    return {"item_id": cid, "rating": r["rating"], "rated_at": r["rated_at"]}


def _ratings(outer, h, method, route):
    profile = h.headers.get("X-Profile-Id")
    if outer.silo.get("native_ratings", "on") == "down":
        return problem(h, 503, "service_unavailable", "Ratings are not available right now.")
    if route == "/ratings":
        if method != "GET":
            return problem(h, 405, "method_not_allowed", "This route takes no such method.")
        try:
            limit = int(h._one("limit") or 50)
            start = int(h._one("cursor") or 0)
        except ValueError:
            return problem(h, 422, "validation_failed")
        if not 1 <= limit <= 200 or start < 0:
            return problem(h, 422, "validation_failed")
        with _lock:
            rated = sorted(_ratings_of(outer, profile).items(), key=lambda x: -x[1]["seq"])
        page = rated[start:start + limit]
        more = start + limit < len(rated)
        return h._json(200, {"items": [_rating_entry(c, r) for c, r in page],
                             "page": {"has_more": True, "next_cursor": str(start + limit)} if more else {"has_more": False}})
    m = re.fullmatch(r"/ratings/([^/]+)", route)
    if not m:
        return problem(h, 404, "not_found", "Not found")
    cid = urllib.parse.unquote(m.group(1))
    _, by_cid = _genre_pools(outer)
    if cid not in by_cid:   # a season's, an episode's (the QA server's 404) or one the catalog hasn't
        return problem(h, 404, "not_found", "Item not found")
    with _lock:
        ratings = _ratings_of(outer, profile)
        if method == "GET":
            return h._json(200, _rating_entry(cid, ratings[cid])) if cid in ratings else problem(h, 404, "not_found", "Not found")
        if method == "DELETE":
            ratings.pop(cid, None)
            return h._send(204)
        if method == "PUT":
            body = h._body()
            if unknown_body(h, body, {"rating"}):
                return
            score = body.get("rating")
            if isinstance(score, bool) or not isinstance(score, int) or not 1 <= score <= 10:
                return invalid(h, "body.rating", "out_of_range", "rating must be between 1 and 10")
            seq = 1 + max((r["seq"] for r in ratings.values()), default=0)
            now = time.time()
            ratings[cid] = {"rating": score, "rated_at": time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(now)) + ".%03dZ" % (now * 1000 % 1000), "seq": seq}
            return h._send(204)
    return problem(h, 405, "method_not_allowed", "This route takes no such method.")


# ---- Nixie 1.10 (silo, B3): Silo's markers

KINDS = ("intro", "credits", "recap", "preview")
_LAYER_TYPES = {"intro": "Intro", "credits": "Outro", "recap": "Recap", "preview": "Preview"}


def _file_item(outer, file_id):
    """The episode or film whose version has this file id (the silo profile's /silo/{file id}.mkv), or None."""
    resolved = outer.silo_resolve("/" + file_id).lstrip("/")
    item = outer.lib.items.get(resolved)
    return item if item is not None and item.get("kind") in ("movie", "episode") and resolved != file_id else None


def _found(outer, item):
    """What Silo found for the file by itself (the mode native_markers), kind -> segment."""
    mode = (outer.silo or {}).get("native_markers", "episodes")
    if mode == "none" or item.get("kind") != "episode":
        return {}
    rt = outer.lib.runtime / 10_000_000
    out = {"intro": {"start_seconds": 12.0, "end_seconds": 52.0, "source": "detected", "confidence": 0.92,
                     "algorithm": "chromaprint:v1", "detected_at": "2026-11-30T12:00:00.000Z"}}
    if mode == "episodes":
        end = rt - outer.lib.outro_after
        out["credits"] = {"start_seconds": round(end - 45.0, 3), "end_seconds": round(end, 3), "source": "detected", "confidence": 0.88,
                          "algorithm": "blackframe:v1", "detected_at": "2026-11-30T12:00:00.000Z"}
    return out


def effective(outer, file_id, item):
    """The file's effective markers: a manual one (or a manual clear) wins over what Silo found."""
    found = _found(outer, item)
    manual = outer.native_markers.get(file_id, {})
    return {k: dict(manual[k]) if k in manual else dict(found.get(k, {})) for k in KINDS}


def _file_markers(outer, file_id, item):
    eff = effective(outer, file_id, item)
    occurrences = sorted(({"kind": k, "start_seconds": v["start_seconds"], "end_seconds": v["end_seconds"]}
                          for k, v in eff.items() if "start_seconds" in v and "end_seconds" in v),
                         key=lambda x: x["start_seconds"])
    return {"file_id": file_id, **eff, "marker_segments": occurrences}


def layer_segments(outer, item):
    """The layer's /MediaSegments of an item: its version's effective markers, as Silo's layer serves them."""
    if os.environ.get("FAKESERVER_NO_SEGMENTS"):
        return []
    file_id = outer.silo_source_id(item["Id"])
    out = []
    for kind, v in effective(outer, file_id, item).items():
        if "start_seconds" in v and "end_seconds" in v:
            out.append({"Id": hashlib.md5(("seg:%s:%s" % (file_id, kind)).encode()).hexdigest(), "ItemId": item["Id"],
                        "Type": _LAYER_TYPES[kind], "StartTicks": int(v["start_seconds"] * 10_000_000),
                        "EndTicks": int(v["end_seconds"] * 10_000_000)})
    return sorted(out, key=lambda s: s["StartTicks"])


def _may_edit(outer, h):
    s = outer.silo or {}
    if "marker_edit" in (s.get("native_permissions") or []):
        return True
    return s.get("native_role") == "admin" and h.headers.get("X-Profile-Id") == "prof-main"


def _markers(outer, h, method, file_id, uid):
    item = _file_item(outer, file_id)
    if item is None:
        return problem(h, 404, "not_found", "Media file not found")
    if method == "GET":
        return h._json(200, _file_markers(outer, file_id, item))
    if not _may_edit(outer, h):
        return problem(h, 403, "permission_denied", "Marker editing permission required")
    body = h._body()
    if not isinstance(body, dict) or any(k not in KINDS for k in body):
        return problem(h, 422, "validation_failed")
    rt = outer.lib.runtime / 10_000_000
    staged = {}
    for kind, seg in body.items():
        if seg is None:
            staged[kind] = {"source": "manual", "confidence": 1, "algorithm": "manual:v1"}
            continue
        if not isinstance(seg, dict):
            return problem(h, 422, "validation_failed")
        start = seg.get("start_seconds", 0.0 if kind in ("intro", "recap") else None)
        end = seg.get("end_seconds", rt if kind in ("credits", "preview") else None)
        if not isinstance(start, (int, float)) or not isinstance(end, (int, float)) or start < 0 or end <= start:
            return problem(h, 422, "validation_failed", "%s marker: end must be greater than start" % kind)
        if kind == "credits" and not 15 <= end - start <= 450:
            return problem(h, 422, "validation_failed", "credits marker: credits must run between 0:15 and 7:30")
        staged[kind] = {"start_seconds": float(start), "end_seconds": float(end), "source": "manual", "confidence": 1,
                        "algorithm": "manual:v1"}
    with _lock:
        outer.native_markers.setdefault(file_id, {}).update(staged)
    return h._json(200, _file_markers(outer, file_id, item))
