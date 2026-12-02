"""Nixie 1.9.1 (silo, step 2a): the fake's Silo-native face, from briefs/silo (auth-api.md, device-login.md, the OpenAPI).

The silo profile answers on one listener. A request whose Host header starts with "localhost" is Silo's OWN address (its web app and
/api/v2); the same listener reached as 127.0.0.1 is the Jellyfin-compatible layer, which is what connect-info's public_url names. So a
run types http://localhost:PORT into Add server and the app finds the layer at http://127.0.0.1:PORT by itself.

Modes (SILO_DEFAULTS, POST /__harness/silo): native_layer on | off | badurl | nourl, native_profiles one | pin (a second, PIN
profile "locked", PIN 1234), native_password_login (connect-info's password_login_available), native_box_sets some | on | off (each
library's box_sets_enabled in GET /api/v2/user/libraries; "some": off in Documentaries only). Tokens are random per run and never logged.

Nixie 1.10 (silo, B1): the "silo-native" profile (--profile silo-native; run-offscreen: NIXIE_FAKE_PROFILE=silo-native) is the silo
profile with Silo's native catalog too, built from the library the layer lists (FAKESERVER_BIG_LIBRARY and FAKESERVER_BIG_SHOWS for
the owner's scale): GET /api/v2/catalog (the profile's X-Profile-Id required, 200 a page at most, newest first, an opaque cursor),
each film and show with generated TMDb keywords (the categories' own and junk), critics' and audience scores on some, TMDb's and
IMDb's ratings, a show's networks; GET /api/v2/catalog/items/{id}/box-set (the big library's sequels make box sets: "X", "X 2",
"X 3"); POST /api/v2/auth/refresh. Each route is logged under its own name (native-catalog, native-box-set, native-refresh) so a
run counts them. A content id is "movie-tmdb-N" or "series-tmdb-N", N the layer's Tmdb provider id (smartdata.provider_ids).
"""
import hashlib
import json
import os
import re
import secrets
import threading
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
    refresh = secrets.token_hex(24)
    outer.native_refresh[refresh] = uid   # 1.10 (silo, B1): a refresh token, used once
    return {"access_token": token, "refresh_token": refresh, "expires_in": 900, "user": _account(outer, uid)}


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
    if route == "/auth/refresh" and method == "POST":   # 1.10 (silo, B1): refreshSession, each refresh token once
        h.route = "native-refresh"
        uid = outer.native_refresh.pop(str(h._body().get("refresh_token") or ""), None)
        if uid is None:
            return h._json(401, {"type": "https://siloserver.org/docs/api/v2/problems/session_expired", "status": 401})
        pair = _pair(outer, uid)
        pair.pop("user", None)
        return h._json(200, pair)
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
    if route == "/user/libraries" and method == "GET":   # 1.10.0: listUserLibraries, each library's own box_sets_enabled
        h.route = "native-libraries"
        lib = outer.lib
        kinds = {"movies": "movies", "tvshows": "series"}
        return h._json(200, {"items": [{"id": vid, "name": lib.items[vid]["Name"], "type": kinds.get(lib.items[vid].get("collection"), "mixed"),
                                        "sort_order": n, "box_sets_enabled": _box_sets_on(outer, vid)} for n, vid in enumerate(lib.views)]})
    if route == "/account/me" and method == "GET":   # 1.10 (B2's review of B0): getCurrentUser, whose account a native session is
        return h._json(200, _account(outer, uid))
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
    if outer.silo_native and (route == "/catalog" or route.startswith("/catalog/")) and method == "GET":
        if not h.headers.get("X-Profile-Id"):   # profile_scoped (the OpenAPI): 422 without the profile
            return h._json(422, {"type": "https://siloserver.org/docs/api/v2/problems/validation_failed", "status": 422,
                                 "detail": "The X-Profile-Id header is required."})
        if route == "/catalog":
            h.route = "native-catalog"
            return _catalog_page(outer, h)
        m = re.fullmatch(r"/catalog/items/([^/]+)/box-set", route)
        if m:
            h.route = "native-box-set"
            return h._json(200, _box_set(outer, urllib.parse.unquote(m.group(1))))
    return h._json(404, {"code": "not_found"})


# ---- Nixie 1.10 (silo, B1): the native catalog of the silo-native profile

HERE = os.path.dirname(os.path.abspath(__file__))
_FALLBACK_KEYWORDS = ["heist", "bank robbery", "serial killer", "time travel", "christmas", "ghost", "dystopia", "based on novel or book",
                      "coming of age", "cyberpunk", "kaiju", "whodunit", "murder mystery", "world war ii", "alien invasion"]
JUNK_KEYWORDS = ["duringcreditsstinger", "aftercreditsstinger", "woman director", "sequel", "remake", "friendship", "revenge", "love"]
NETWORKS = ["HBO", "BBC One", "Netflix", "AMC", "FX", "NBC", "CBS", "Channel 4", "tvN", "Adult Swim", "Showtime", "ITV1", "FOX", "ABC (US)"]
_lock = threading.Lock()   # the catalog caches are each server's own (outer.native_cache)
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
    return "%s-tmdb-%s" % ("movie" if item["kind"] == "movie" else "series", _tmdb(outer, item))


def _titles(outer):
    """The films and shows newest first (by when each was added), made once a library size (the titles harness adds remake it)."""
    items = outer.lib.items
    with _lock:
        _cache = outer.native_cache
        n = len(items)
        if _cache.get("titles_n") != n:
            titles = [i for i, v in items.items() if v.get("kind") in ("movie", "series") and not v.get("playlist")]
            titles.sort(key=lambda i: (items[i]["created"], i), reverse=True)
            _cache["titles"], _cache["titles_n"] = titles, n
            _cache.pop("by_cid", None)
            _cache.pop("box_sets", None)
        return _cache["titles"]


def _card(outer, item):
    iid = item["Id"]
    words = _rule_keywords()
    k = _n("k:" + iid, 7)   # 0 to 6 of the categories' keywords, and some junk
    keywords = sorted({words[_n("w%d:%s" % (j, iid), len(words))] for j in range(k)} | {JUNK_KEYWORDS[_n("j:" + iid, len(JUNK_KEYWORDS))]})
    card = {"content_id": _content_id(outer, item), "type": "movie" if item["kind"] == "movie" else "series", "title": item["Name"],
            "year": item.get("year"), "keywords": keywords, "genres": list(item.get("genres") or []), "studios": list(item.get("studios") or []),
            "status": "matched", "tmdb_id": _tmdb(outer, item), "imdb_id": "tt%07d" % (int(iid[6:12], 16) % 10000000),
            "rating_tmdb": round(float(item.get("community") or 6.0) - 0.3, 3), "rating_imdb": item.get("community"),
            "added_at": item["created"].strftime("%Y-%m-%dT%H:%M:%S.000Z"), "user_state": {"played": False, "is_favorite": False}}
    if _n("c:" + iid, 4) == 0:
        card["rating_rt_critic"] = 20 + _n("cv:" + iid, 80)
    if _n("a:" + iid, 3) == 0:
        card["rating_rt_audience"] = 30 + _n("av:" + iid, 70)
    if item["kind"] == "series":
        card["networks"] = [NETWORKS[_n("n:" + iid, len(NETWORKS))]]
    else:
        card["runtime"] = 80 + _n("r:" + iid, 70)
    return card


def _catalog_page(outer, h):
    if (h._one("type") or "") not in ("video", "movie", "series"):
        return h._json(422, {"type": "https://siloserver.org/docs/api/v2/problems/validation_failed", "status": 422})
    try:
        limit = int(h._one("limit") or 50)
        start = int(h._one("cursor") or 0)
    except ValueError:
        return h._json(400, {"type": "https://siloserver.org/docs/api/v2/problems/invalid_cursor", "status": 400})
    if not 1 <= limit <= 200:
        return h._json(422, {"type": "https://siloserver.org/docs/api/v2/problems/validation_failed", "status": 422})
    titles = _titles(outer)
    kind = h._one("type")
    if kind != "video":
        titles = [i for i in titles if outer.lib.items[i]["kind"] == kind]
    page = titles[start:start + limit]
    more = start + limit < len(titles)
    body = {"items": [_card(outer, outer.lib.items[i]) for i in page], "total": len(titles), "total_exact": True, "window_cursor": "w",
            "page": {"has_more": True, "next_cursor": str(start + limit)} if more else {"has_more": False}}
    return h._json(200, body)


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


def _box_set(outer, content_id):
    sets, by_member, by_cid = _box_sets(outer)
    iid = by_cid.get(content_id)
    if iid is None or iid not in by_member or not _box_sets_on(outer, outer.lib.items[iid].get("view")):
        return {}   # in no box set, or in a library with box sets off ("box_set is absent")
    key = by_member[iid]
    on = [m for m in sets[key] if _box_sets_on(outer, outer.lib.items[m].get("view"))]   # the films the box set's library shows
    if len(on) < 2:
        return {}
    members = sorted(on, key=lambda m: (outer.lib.items[m].get("year") or 0, outer.lib.items[m]["Name"]))
    first = outer.lib.items[members[0]]["Name"]
    set_id, title = (key[1], first + " Box Set") if key[0] == "tmdb" else (str(100000 + _n("set:" + key[1], 900000)), key[1] + " Box Set")
    return {"box_set": {"id": set_id, "title": title, "library_id": "fake-movies",
                        "movie_count": len(members), "played_count": 0,
                        "items": [_card(outer, outer.lib.items[m]) for m in members]}}
