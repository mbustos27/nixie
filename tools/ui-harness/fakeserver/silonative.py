"""Nixie 1.9.1 (silo, step 2a): the fake's Silo-native face, from briefs/silo (auth-api.md, device-login.md, the OpenAPI).

The silo profile answers on one listener. A request whose Host header starts with "localhost" is Silo's OWN address (its web app and
/api/v2); the same listener reached as 127.0.0.1 is the Jellyfin-compatible layer, which is what connect-info's public_url names. So a
run types http://localhost:PORT into Add server and the app finds the layer at http://127.0.0.1:PORT by itself.

Modes (SILO_DEFAULTS, POST /__harness/silo): native_layer on | off | badurl | nourl, native_profiles one | pin (a second, PIN
profile "locked", PIN 1234), native_password_login (connect-info's password_login_available). Tokens are random per run and never logged.
"""
import json
import re
import secrets
import urllib.parse

NATIVE_PIN = "1234"
PAGE = b'<!doctype html><html><head><title>Silo</title><script type="module" src="/assets/silo-app.js"></script></head><body></body></html>'


def is_native(outer, headers):
    """True for a request to Silo's own address (the silo profile, Host starting with localhost)."""
    return bool(outer.silo) and (headers.get("Host") or "").lower().startswith("localhost")


def _profiles(outer):
    items = [{"id": "prof-main", "name": "Main", "has_pin": False, "is_primary": True}]
    if outer.silo.get("native_profiles") == "pin":
        items.append({"id": "prof-locked", "name": "locked", "has_pin": True, "is_primary": False})
    return items


def _account(outer, uid):
    return {"id": uid, "username": outer.users[uid]["name"], "email": "", "role": "user", "permissions": [],
            "download_allowed": True, "password_change_required": False}


def _pair(outer, uid):
    token = secrets.token_hex(24)
    outer.native_tokens[token] = uid
    return {"access_token": token, "refresh_token": secrets.token_hex(24), "expires_in": 900, "user": _account(outer, uid)}


def _bearer(h):
    auth = h.headers.get("Authorization") or ""
    return auth[7:] if auth.lower().startswith("bearer ") else ""


def handle(outer, h, method, path):
    """Answer a request to Silo's own address. Returns after answering."""
    p = path.rstrip("/") or "/"
    low = p.lower()
    s = outer.silo
    if not low.startswith("/api/v2/"):
        h.route = "native-page"
        return h._send(200, PAGE, "text/html; charset=utf-8")
    h.route = "native"
    route = low[len("/api/v2"):]
    if route == "/system/info" and method == "GET":
        return h._json(200, {"server_version": "1.0.0-fake", "api_major": 2, "contract_digest": "fake", "links": {}})
    if route == "/auth/login" and method == "POST":
        body = h._body()
        name = str(body.get("username") or "").lower()
        uid = next((u for u, v in outer.users.items() if v["name"].lower() == name), None)
        if s.get("lock_after") and outer.native_fails[name] >= s["lock_after"]:
            return h._send(429, b'{"code":"rate_limited"}', "application/json", {"Retry-After": "900"})
        if uid is None or not secrets.compare_digest(outer.users[uid]["password"], str(body.get("password") or "")):
            outer.native_fails[name] += 1
            return h._json(401, {"code": "login_failed"})
        return h._json(200, _pair(outer, uid))
    if route == "/auth/device/start" and method == "POST":
        code = "".join(secrets.choice("0123456789") for _ in range(8))
        dev = secrets.token_hex(16)
        outer.native_devices[dev] = {"code": code, "state": "pending", "uid": None}
        return h._json(201, {"device_code": dev, "user_code": code[:4] + "-" + code[4:], "match_code": "a b",
                             "verification_uri": outer.url.replace("127.0.0.1", "localhost") + "/activate",
                             "verification_uri_complete": "", "expires_at": "", "expires_in": 900, "interval": 1,
                             "device_name": "", "device_platform": "", "client_purpose": "device_login", "temporary": False})
    if route == "/auth/device/poll" and method == "POST":
        entry = outer.native_devices.get(str(h._body().get("device_code") or ""))
        if not entry:
            return h._json(404, {"code": "not_found"})
        if entry["state"] == "approved":
            entry["state"] = "consumed"
            return h._json(200, {"status": "consumed", "poll_after": 1, "opened": True, "profile_id": "", "profile_token": "",
                                 "temporary": False, "tokens": _pair(outer, entry["uid"])})
        return h._json(200, {"status": entry["state"], "poll_after": 1, "opened": False, "profile_id": "", "profile_token": "",
                             "temporary": False})
    if route == "/auth/device/approve" and method == "POST":
        uid = outer.native_tokens.get(_bearer(h))
        if uid is None:
            return h._json(401, None)
        code = re.sub(r"\D", "", str(h._body().get("code") or ""))
        entry = next((e for e in outer.native_devices.values() if e["code"] == code and e["state"] == "pending"), None)
        if not entry:
            return h._json(404, {"code": "not_found"})
        entry["state"], entry["uid"] = "approved", uid
        return h._json(200, {"status": "approved"})
    if route == "/auth/device/deny" and method == "POST":
        code = re.sub(r"\D", "", str(h._body().get("code") or ""))
        entry = next((e for e in outer.native_devices.values() if e["code"] == code), None)
        if entry:
            entry["state"] = "denied"
        return h._json(200, {"status": "denied"})
    uid = outer.native_tokens.get(_bearer(h))
    if uid is None:
        return h._json(401, {"code": "authentication_required"})
    if route == "/profiles" and method == "GET":
        return h._json(200, {"items": _profiles(outer), "avatar_upload_enabled": False})
    m = re.fullmatch(r"/profiles/([^/]+)/verify-pin", route)
    if m and method == "POST":
        ok = m.group(1) == "prof-locked" and str(h._body().get("pin")) == NATIVE_PIN
        return h._json(200, {"valid": ok, "expires_at": None, **({"profile_token": "pt-" + secrets.token_hex(8)} if ok else {})})
    if route == "/compat/connect-info" and method == "GET":
        layer = s.get("native_layer", "on")
        url = {"on": outer.url, "badurl": "http://127.0.0.1:9", "nourl": ""}.get(layer, "")
        return h._json(200, {"jellyfin": {"enabled": layer != "off", "pending_restart": False, "public_url": url, "server_name": "Fake Silo"},
                             "account": {"password_login_available": bool(s.get("native_password_login")), "directory_login_available": False}})
    if route == "/auth/device/approve-handoff" and method == "POST":
        profile = h.headers.get("X-Profile-Id")
        if not profile:
            return h._json(422, {"code": "validation_failed"})
        if profile == "prof-locked" and not (h.headers.get("X-Profile-Token") or "").startswith("pt-"):
            return h._json(403, {"code": "permission_denied"})
        code = str(h._body().get("code") or "")
        with outer.lock:
            entry = next((e for e in outer.quick.values() if e["code"] == code), None)
            if entry:
                entry["user"] = uid
        return h._json(200, {"status": "approved"}) if entry else h._json(404, {"code": "not_found"})
    if route == "/auth/logout" and method == "POST":
        outer.native_tokens.pop(_bearer(h), None)
        return h._send(204)
    return h._json(404, {"code": "not_found"})
