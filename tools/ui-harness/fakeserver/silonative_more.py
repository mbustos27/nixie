"""Nixie 1.13 (silo2): more of Silo's own features, shaped as the OpenAPI says and as the local Silo QA server answered them
(2026-12-09, GETs only): Watch tonight, Popular and Recently added (GET /recommendations/watch-tonight, /popular, /recently-added),
the profile's favorites (GET /favorites), the profile's Home layout beyond the seasonal row (native_sections), the watch history
(GET /history, POST /history/remove), a show's kept audio (GET, PUT and DELETE /audio-prefs/{series_id}) and the household's title
standings (GET /capabilities/title-allowances, /catalog/items/{id}/title-allowances).

Each route is logged under its own name (native-watch-tonight, native-popular, native-recently-added, native-favorites,
native-history, native-history-remove, native-audio-prefs, native-allowances, native-settings) so a run counts them. Modes (SILO_DEFAULTS, POST
/__harness/silo):
- native_shelves on | off (404 for all three rows) | empty | down (503);
- native_sections: "" (the server's layout: silonative_seasonal's) or a comma list of section_type[:scope][!] (! hidden), in order,
  e.g. "favorites,continue_watching,watchlist!,recently_added:series!";
- native_history on | down (503 on the read) | refuse (403 on the remove);
- native_audio_prefs on | down (503);
- native_allowances available | disabled;
- native_settings on | down (503) | refuse (422 on a write). Nixie 1.21: the profile's own playback settings (GET /settings/values/effective,
  PUT and DELETE /settings/values/{key}), shaped as Nixie for TV's fake has them; the five keys Nixie follows, no others;
- native_settings_device {key: value}: set for this device alone (source "profile_device"), which beats the profile's value.
"""
import datetime
import os
import re
import threading
import urllib.parse

import silonative as sn

_lock = threading.Lock()

ROWS = {"/recommendations/watch-tonight": ("native-watch-tonight", 20), "/recommendations/popular": ("native-popular", 50),
        "/recommendations/recently-added": ("native-recently-added", 50)}


# the playback settings Nixie follows: Silo's default, and the check of a value
SETTINGS = {
    "playback.audio_language": (None, lambda v: v is None or isinstance(v, str) and bool(_SETTING_LANGUAGE.fullmatch(v))),
    "playback.subtitle_language": (None, lambda v: v is None or isinstance(v, str) and bool(_SETTING_LANGUAGE.fullmatch(v))),
    "playback.subtitle_mode": ("auto", lambda v: v in ("auto", "always", "off")),
    "playback.show_forced_subtitles": (True, lambda v: isinstance(v, bool)),
    "playback.auto_play_next": (True, lambda v: isinstance(v, bool)),
}
_SETTING_LANGUAGE = re.compile(r"[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*|x-silo-original")


def handles(route):
    return (route in ROWS or route.startswith("/settings/values/") or route == "/favorites" or route == "/history" or route == "/history/remove" or route.startswith("/audio-prefs/")
            or route == "/capabilities/title-allowances" or bool(re.fullmatch(r"/catalog/items/[^/]+/title-allowances", route)))


def route(outer, h, method, route_, uid, sid):
    """Answers a 1.13 route (`handles`); the profile's gate first (profile_scoped)."""
    profile = sn.viewer(outer, h, sid)
    if profile is None:
        return
    if route_ in ROWS:
        return _row(outer, h, method, route_, profile)
    if route_ == "/favorites":
        return _favorites(outer, h, method, profile)
    if route_ in ("/history", "/history/remove"):
        return _history(outer, h, method, route_, profile)
    if route_.startswith("/audio-prefs/"):
        return _audio(outer, h, method, urllib.parse.unquote(route_[len("/audio-prefs/"):]), profile)
    if route_.startswith("/settings/values/"):
        return _settings(outer, h, method, route_[len("/settings/values/"):], profile)
    return _allowances(outer, h, method, route_, profile)


def _items(outer):
    import silonative_items as items
    return items


def _titles(outer, profile):
    """The films and shows the profile may see, newest added first."""
    lib = outer.lib
    with lib.lock:
        pool = [i for i in lib.items.values() if i["kind"] in ("movie", "series") and sn.allowed(outer, profile, i)]
    pool.sort(key=lambda i: (i["created"], i["Id"]), reverse=True)
    return pool


def _limit(h, most, default=20):
    try:
        limit = int(h._one("limit") or default)
    except ValueError:
        return None
    return limit if 1 <= limit <= most else None


def _row(outer, h, method, route_, profile):
    name, most = ROWS[route_]
    h.route = name
    if method != "GET":
        return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if sn._unknown_params(h, sn.IMAGE_PARAMS | {"limit"} | ({"days"} if name != "native-watch-tonight" else set())):
        return
    mode = outer.silo.get("native_shelves", "on")
    if mode == "off":
        return sn.problem(h, 404, "not_found", "Not found")
    if mode == "down":
        return sn.problem(h, 503, "service_unavailable", "Recommendations are not available right now.")
    limit = _limit(h, most)
    if limit is None:
        return sn.invalid(h, "query.limit", "out_of_range", "limit must be 1 to %d" % most)
    items = _items(outer)
    marked = set(sn._marks(outer, profile))
    played = sn._played(outer) if not profile or profile == sn.PRIMARY else set()
    pool = [] if mode == "empty" else [i for i in _titles(outer, profile) if items.cid_of(outer, i) not in marked]
    if name == "native-popular":
        pool = sorted(pool, key=lambda i: sn._n("pop:" + i["Id"], 1 << 30))
    if name in ("native-popular", "native-recently-added"):
        pool = [i for i in pool if i["Id"] not in played]
    cards = [items.card(outer, i, profile, h=h) for i in pool[:limit]]
    if name == "native-watch-tonight":
        if os.environ.get("FAKESERVER_WT_EPISODES"):
            cards = _episode_cards(outer, items, profile, h, pool, limit)
        for c in cards:
            c["watch_tonight_source"] = "recommendation"
        return h._json(200, {"is_cold": not played, "items": cards})
    return h._json(200, {"items": cards})


def _favorites(outer, h, method, profile):
    h.route = "native-favorites"
    if method != "GET":
        return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if sn._unknown_params(h, sn.IMAGE_PARAMS | {"limit", "cursor"}):
        return
    limit = _limit(h, 200, 50)
    if limit is None:
        return sn.invalid(h, "query.limit", "out_of_range", "limit must be 1 to 200")
    items = _items(outer)
    data = items.store(outer, profile)
    lib = outer.lib
    with lib.lock:
        ids = [i for i, d in data.items() if d.get("favorite") and i in lib.items and lib.items[i]["kind"] in ("movie", "series")]
    ids.reverse()   # newest first: the last marked
    start = int(h._one("cursor") or 0)
    page = ids[start:start + limit]
    body = {"items": [items.card(outer, lib.items[i], profile, h=h) for i in page]}
    body["page"] = {"has_more": True, "next_cursor": str(start + limit)} if start + limit < len(ids) else {"has_more": False}
    return h._json(200, body)


# ---- the watch history: the profile's activity (silonative_items._activity), less what it removed

def _removed(outer, profile):
    """The removals: content id -> when (a watch before it is hidden)."""
    return outer.native_cache.setdefault(("history-removed", profile or ""), {})


def _history(outer, h, method, route_, profile):
    items = _items(outer)
    lib = outer.lib
    mode = outer.silo.get("native_history", "on")
    if route_ == "/history/remove":
        h.route = "native-history-remove"
        if method != "POST":
            return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
        if mode == "refuse":
            return sn.problem(h, 403, "permission_denied")
        body = h._body()
        if sn.unknown_body(h, body, {"targets"}):
            return
        targets = body.get("targets")
        if not isinstance(targets, list) or not targets:
            return sn.invalid(h, "body.targets", "required", "targets is required")
        now = datetime.datetime.now()
        for t in targets:
            if not isinstance(t, dict) or set(t) - {"content_id", "scope"} or t.get("scope", "item") not in ("item", "show"):
                return sn.invalid(h, "body.targets", "invalid", "A target is a content_id and a scope")
            item = items.item_of(outer, t.get("content_id") or "")
            if not item:
                return sn.problem(h, 404, "not_found", "Item not found")
            if t.get("scope") == "show" and item["kind"] in ("season", "episode"):
                item = lib.items[item["series"]]
            with _lock:
                _removed(outer, profile)[item["Id"]] = now
        return h._send(204)
    h.route = "native-history"
    if method != "GET":
        return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if sn._unknown_params(h, sn.IMAGE_PARAMS | {"limit", "cursor"}):
        return
    if mode == "down":
        return sn.problem(h, 503, "service_unavailable", "History is not available right now.")
    limit = _limit(h, 200, 50)
    if limit is None:
        return sn.invalid(h, "query.limit", "out_of_range", "limit must be 1 to 200")
    data = items.store(outer, profile)
    removed = _removed(outer, profile)
    never = datetime.datetime(1970, 1, 1)
    cards = []
    for iid in items._activity(outer, profile, ("movie", "series")):
        item = lib.items[iid]
        if not sn.allowed(outer, profile, item):
            continue
        # the latest watch: the film's own, or the show's latest episode
        latest, when = iid, (data.get(iid) or {}).get("last_played") or never
        if item["kind"] == "series":
            for ep in lib.episodes_of(iid):
                t = (data.get(ep["Id"]) or {}).get("last_played") or never
                if (data.get(ep["Id"]) or {}).get("played") or (data.get(ep["Id"]) or {}).get("position"):
                    if t >= when:
                        latest, when = ep["Id"], t
        if iid in removed and when <= removed[iid]:
            continue
        card = items.card(outer, item, profile, h=h)
        card["watch"] = {"media_item_id": items.cid_of(outer, lib.items[latest]), "watched_at": when.strftime("%Y-%m-%dT%H:%M:%S.000Z"),
                         "duration_seconds": 0, "completed": bool((data.get(latest) or {}).get("played")), "source": "playback"}
        cards.append(card)
    start = int(h._one("cursor") or 0)
    body = {"items": cards[start:start + limit]}
    body["page"] = {"has_more": True, "next_cursor": str(start + limit)} if start + limit < len(cards) else {"has_more": False}
    return h._json(200, body)


# ---- a show's kept audio: each profile its own

TWO_LETTER = {"jpn": "ja", "eng": "en", "fre": "fr", "fra": "fr", "ger": "de", "deu": "de", "spa": "es", "ita": "it", "kor": "ko",
              "chi": "zh", "zho": "zh", "por": "pt", "rus": "ru"}

# Silo's AudioPreferenceUpdate.audio_language (its OpenAPI): an ISO 639 code or a BCP 47 tag, blanks around it, or nothing
_AUDIO_LANGUAGE = re.compile(r"\s*(?:[A-Za-z]{2,3}(?:[-_][0-9A-Za-z]{1,8})*|[XxIi](?:[-_][0-9A-Za-z]{1,8})+)?\s*")


def _audio(outer, h, method, series_cid, profile):
    h.route = "native-audio-prefs"
    if sn._unknown_params(h, set()):
        return
    if outer.silo.get("native_audio_prefs", "on") == "down":
        return sn.problem(h, 503, "service_unavailable", "Audio preferences are not available right now.")
    item = _items(outer).item_of(outer, series_cid)
    if not item or item["kind"] != "series":
        return sn.problem(h, 404, "not_found", "Series not found")
    kept = outer.native_cache.setdefault(("audio-prefs", profile or ""), {})
    if method == "GET":
        pref = kept.get(series_cid)
        return h._json(200, pref) if pref else sn.problem(h, 404, "not_found", "No audio preference")
    if method == "DELETE":
        kept.pop(series_cid, None)
        return h._send(204)
    if method != "PUT":
        return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
    body = h._body()
    if sn.unknown_body(h, body, {"audio_language", "audio_track_index", "track_signature"}):
        return
    index = body.get("audio_track_index")
    if not isinstance(index, int) or isinstance(index, bool) or index < -1:
        return sn.invalid(h, "body.audio_track_index", "invalid", "audio_track_index is required")
    signature = body.get("track_signature")
    if signature is not None and (not isinstance(signature, dict)
                                  or set(signature) - {"language", "title", "embedded_title", "codec", "channels", "layout", "default"}):
        return sn.invalid(h, "body.track_signature", "invalid", "Not a track signature")
    language = body.get("audio_language")
    if language is not None and (not isinstance(language, str) or not _AUDIO_LANGUAGE.fullmatch(language)):
        # Silo's own pattern (Nixie 1.14, BH-113 m4: Silo answers 422 to "English" or "eng,jpn")
        return sn.invalid(h, "body.audio_language", "pattern", "audio_language is not a language code")
    language = (language or "").strip()
    language = TWO_LETTER.get(language.lower(), language)   # Silo keeps the two-letter form; the signature as sent (QA, 2026-12-09)
    pref = {"profile_id": profile or sn.PRIMARY, "series_id": series_cid, "audio_language": language,
            "audio_track_index": index, "updated_at": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.000Z")}
    if signature is not None:
        pref["track_signature"] = signature
    kept[series_cid] = pref
    return h._send(204)


# ---- the profile's own playback settings (Nixie 1.21)

def _settings(outer, h, method, key, profile):
    h.route = "native-settings"
    mode = outer.silo.get("native_settings", "on")
    if mode == "down":
        return sn.problem(h, 503, "service_unavailable", "Settings are not available right now.")
    own = outer.native_cache.setdefault(("settings", profile or ""), {})
    if key == "effective":
        if method != "GET":
            return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
        if sn._unknown_params(h, {"keys"}):
            return
        device = outer.silo.get("native_settings_device") or {}
        items = [{"key": k, "value": device.get(k, own.get(k, default)), "source": "profile_device" if k in device else "profile" if k in own else "default"}
                 for k, (default, _) in SETTINGS.items()]
        return h._json(200, {"revision": 30, "items": items})
    if key not in SETTINGS:
        return sn.problem(h, 404, "not_found", "No such setting")
    if method not in ("PUT", "DELETE"):
        return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if mode == "refuse":
        return sn.invalid(h, "body.value", "invalid", "Not a value of this setting")
    if method == "DELETE":
        if key not in own:
            return sn.problem(h, 404, "not_found", "The profile has no value of its own")
        del own[key]
        return h._send(204)
    body = h._body()
    if sn.unknown_body(h, body, {"value"}):
        return
    if "value" not in body or not SETTINGS[key][1](body["value"]):
        return sn.invalid(h, "body.value", "invalid", "Not a value of this setting")
    own[key] = body["value"]
    return h._json(200, {"key": key, "value": body["value"]})


# ---- the household's title standings (a household manager's: the primary profile)

def _allowances(outer, h, method, route_, profile):
    h.route = "native-allowances"
    if method != "GET":
        return sn.problem(h, 405, "method_not_allowed", "This route takes no such method.")
    if sn._unknown_params(h, set()):
        return
    state = outer.silo.get("native_allowances", "available")
    manager = (profile or sn.PRIMARY) == sn.PRIMARY
    if route_ == "/capabilities/title-allowances":
        return h._json(200, {"revision": "r-" + state, "state": state, "allowed": state == "available" and manager})
    if state != "available" or not manager:
        return sn.problem(h, 403, "permission_denied", "Household managers only.")
    cid = urllib.parse.unquote(route_.split("/")[3])
    item = _items(outer).item_of(outer, cid)
    if not item or item["kind"] not in ("movie", "series"):
        return sn.problem(h, 404, "not_found", "Item not found")
    out = []
    for p in sn._profiles(outer):
        if p["id"] == (profile or sn.PRIMARY):
            continue
        out.append({"profile_id": p["id"], "name": p["name"], "max_content_rating": p.get("max_content_rating") or "",
                    "max_advisory_age": p.get("max_advisory_age"),
                    "state": "within_limits" if sn.allowed(outer, p["id"], item) else "above_limit"})
    return h._json(200, {"items": out})


# ---- the profile's Home layout (native_sections)

def sections(outer, h, profile):
    """GET /profile/sections/settings with native_sections set: the sections it lists, in order (True); False leaves it to the
    seasonal row's."""
    spec = str(outer.silo.get("native_sections") or "")
    if not spec:
        return False
    h.route = "native-section-settings"
    out = []
    for n, part in enumerate(x.strip() for x in spec.split(",") if x.strip()):
        hidden = part.endswith("!")
        kind, _, scope = part.rstrip("!").partition(":")
        out.append({"id": "sec-%d-%s" % (n, kind), "section_type": kind, "title": kind.replace("_", " ").title(), "default_title": kind,
                    "featured": False, "item_limit": 100, "hidden": hidden, "is_custom": False, "customized": hidden, "position": n,
                    "config": {"media_scope": scope} if scope else {}})
    h._json(200, {"items": out})
    return True


def _episode_cards(outer, items, profile, h, pool, limit):
    """FAKESERVER_WT_EPISODES=1: Watch tonight as a real Silo sends it when it recommends the next episodes: four episodes of the
    newest show (the one Home's hero and Up next take), two of the next, then a film or two, and each other show's card."""
    shows = [i for i in pool if i["kind"] == "series"]
    cards = []
    for show, count in zip(shows[:2], (4, 2)):
        for e in outer.lib.episodes_of(show["Id"])[:count]:
            cards.append(items.card(outer, e, profile, h=h))
    cards += [items.card(outer, i, profile, h=h) for i in pool if i["kind"] == "movie"][:2]
    cards += [items.card(outer, i, profile, h=h) for i in shows[2:5]]
    return cards[:limit]
