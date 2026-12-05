"""Nixie 1.12 (Silo extras, B6): the silo-native profile's watchlist, as Silo's /api/v2 answers it (the OpenAPI's listWatchlist,
listWatchlistTitles, addToWatchlist, deleteWatchlistEntry, getWatchlistEntry, getWatchlistMembership, addWatchlistTitle and
deleteWatchlistTitle). Routed from silonative_items.route.

- Per profile (the primary's and every other's apart): the library's titles on it (content id -> when added), and the titles the library
  doesn't have, kept by TMDb id ((media_type, tmdb id) -> title, year, when added).
- GET /watchlist: catalog cards (each with the profile's user_state, in_watchlist true), newest entry first; a series watched to the end
  is left out. limit 1-200 (50), a signed cursor; image_size and the *_width parameters as the catalog's.
- GET /watchlist/titles: WatchlistTitle entries, newest first (limit 1-200, cursor). An entry whose TMDb id the library has moves to the
  library's watchlist first (with its date), as Silo's does, both here and at GET /watchlist.
- PUT/DELETE /watchlist/{id}: 204, a film or a show (another kind is 422 at path.item_id, an unknown id 404); adding one already there
  or removing one that isn't succeeds and changes nothing (and sends no frame). A change sends user_state.changed ("watchlist", with
  in_watchlist) to the profile's sockets.
- PUT /watchlist/titles/{movie|series}/{tmdb}: WatchlistTitleEntry; a title the library has goes onto the library's watchlist (item_id
  answered). DELETE: 204, from both lists. Another media type, or an id that isn't a positive integer, is 422.
- GET /watchlist/{id}: the entry, or 404 when it isn't on it; GET /watchlist/{id}/membership: is_member, 200 either way.
- GET /requests/status (getRequestStatus): the FeatureStatus a client reads before it offers titles by TMDb id. The harness's
  {"native_requests": ...}: "on" (the default: titles kept, an add doesn't request), "watchlist" (an add requests it too:
  watchlist_requests, and the answer's request.requested_by_viewer), "off" (requests disabled: watchlist_titles_supported false and
  every /watchlist/titles operation 409 capability_disabled, as the QA server answers) or "blocked" (the profile may not request: 403).
  A title added under "watchlist" carries the profile's own request (requested_by_viewer, a request_id and its state): "pending" until
  {"native_request_state": "approved"} (or "processing") says it went on; a DELETE withdraws it with the entry.
- The harness: {"native_watchlist_refuse": N} answers the next N writes 503 (a refusal the app must say in its words).
  Counts in state(outer).watchlist_writes ({"item": n, "title": n}) for the gate.
- 1.12 (B6, age limits): a profile's content-rating ceiling (silonative.allows: native_profiles "kids") hides the titles above it here
  too: GET /watchlist leaves them out (they stay on the watchlist), and an entry's routes answer 404 for one, as for an unknown id.
  {"native_watchlist_seed": N} starts each profile's watchlist with N films rated PG or under and N above it, newest first in turn
  (seed; GET /__harness/silo-native's watchlist_seeded names them, with their ratings), so a run sees what a ceiling hides.
"""
import re
import time
import urllib.parse

import silonative as sn
import silonative_items as items

UNOWNED_BASE = 9_500_000   # outside_tmdb_trending's titles the library doesn't have ("Elsewhere N")


def _lists(outer, profile):
    """(library entries {item id: added epoch}, outside titles {(media_type, tmdb): {...}}) of the profile."""
    st = sn.state(outer)
    key = profile or sn.PRIMARY
    with st.lock:
        lib = getattr(st, "watchlist", None)
        if lib is None:
            lib = st.watchlist = {}
            st.watchlist_titles = {}
            st.watchlist_writes = {"item": 0, "title": 0}
        known = key in lib
    start = {} if known else seed(outer)   # made outside the lock (it reads the catalog's ids)
    with st.lock:
        return lib.setdefault(key, start), st.watchlist_titles.setdefault(key, {})


def seed(outer):
    """1.12 (B6, age limits): a profile's watchlist as it starts under {"native_watchlist_seed": N}: N films rated PG or under and N above
    it (a ceiling's own age, silonative.RATING_AGE), in turn, the first newest; the same films for every profile. Named in
    state(outer).watchlist_seeded ({name, rating, content_id, over_pg}) for the harness, with the next film rated PG or under
    (watchlist_spare: one a run puts on in Silo's own app). Empty without the mode."""
    n = int(sn.mode(outer, "native_watchlist_seed", 0) or 0)
    if n <= 0:
        return {}
    st = sn.state(outer)
    lib = outer.lib
    top = sn.RATING_AGE[sn.KIDS_CEILING]
    films = [lib.items[i] for i in sorted(items.ids(outer)["cid"]) if lib.items[i]["kind"] == "movie"]
    rated = [(f, sn.RATING_AGE.get((f.get("rating") or "").upper())) for f in films]
    under_all = [f for f, age in rated if age is not None and age <= top]
    under = under_all[:n]
    over = [f for f, age in rated if age is not None and age > top][:n]
    picked = [f for pair in zip(under, over) for f in pair]
    now = time.time()
    listed = {f["Id"]: now - k for k, f in enumerate(picked)}
    with st.lock:
        if not getattr(st, "watchlist_seeded", None):
            st.watchlist_seeded = [{"name": f["Name"], "rating": f.get("rating"), "content_id": items.cid_of(outer, f),
                                    "over_pg": sn.RATING_AGE[(f.get("rating") or "").upper()] > top} for f in picked]
            spare = under_all[n] if len(under_all) > n else None
            st.watchlist_spare = None if spare is None else {"name": spare["Name"], "rating": spare.get("rating"),
                                                             "content_id": items.cid_of(outer, spare)}
    return listed


def on_watchlist(outer, profile, item):
    """Whether the library title is on the profile's watchlist (a card's user_state.in_watchlist)."""
    st = sn.state(outer)
    lib = (getattr(st, "watchlist", None) or {}).get(profile or sn.PRIMARY) or {}
    return item["Id"] in lib


def _by_tmdb(outer, media_type, tmdb):
    """The library's film or show with that TMDb id, or None."""
    want = "%s-tmdb-%d" % (media_type, tmdb)
    iid = items.ids(outer)["iid"].get(want)
    return outer.lib.items.get(iid) if iid else None


def _settle(outer, profile):
    """Outside titles the library has now move to the library's watchlist, with their dates (Silo does so before it lists either)."""
    lib, titles = _lists(outer, profile)
    with sn.state(outer).lock:
        for key in list(titles):
            item = _by_tmdb(outer, key[0], key[1])
            if item is not None:
                lib.setdefault(item["Id"], titles.pop(key)["added"])


def _name(tmdb):
    if tmdb >= UNOWNED_BASE:
        place = (tmdb - UNOWNED_BASE) % 100_000
        return "Elsewhere %d" % place, 2001 + place % 25
    return "TMDb title %d" % tmdb, None


def _refused(outer, h):
    left = int(sn.mode(outer, "native_watchlist_refuse", 0) or 0)
    if left > 0:
        outer.silo["native_watchlist_refuse"] = left - 1
        sn.problem(h, 503, "service_unavailable", "The watchlist couldn't be changed right now.")
        return True
    return False


def _page(outer, h, profile, route_name, pool):
    """(page, page info) of a list, or None when its limit or cursor is refused (answered)."""
    limit = items._limit(h)
    if limit is None:
        sn.invalid(h, "query.limit", "out_of_range", "expected number <= 200")
        return None
    qhash = items._qhash(h, profile, route_name)
    offset = 0
    if h._one("cursor"):
        if items.cursor_refused(outer, h):
            return None
        offset = items.read_cursor(outer, h._one("cursor"), qhash)
        if offset is None:
            sn.problem(h, 400, "invalid_cursor")
            return None
    more = offset + limit < len(pool)
    return pool[offset:offset + limit], ({"has_more": True, "next_cursor": items.make_cursor(outer, qhash, offset + limit)} if more else {"has_more": False})


def _request(outer=None, requested=False, tmdb=0):
    """RequestMediaState: the profile's own request when the watchlist made one (its state from native_request_state)."""
    if not requested:
        return {"requestable": False, "following": False, "requested_by_viewer": False}
    return {"requestable": False, "following": True, "requested_by_viewer": True, "request_id": "req-%d" % tmdb,
            "state": str(sn.mode(outer, "native_request_state", "pending") or "pending")}


def _requests(outer):
    return str(sn.mode(outer, "native_requests", "on") or "on")


def status(outer, h):
    """GET /requests/status: the FeatureStatus (every required field), as the profile sees it."""
    h.route = "native-requests-status"
    if items._unknown(h, "none"):
        return
    mode = _requests(outer)
    on = mode in ("on", "watchlist")
    h._json(200, {"requests_enabled": mode != "off", "rating_restrictions_enforced": True, "follow_supported": on,
                  "season_requests_supported": on, "missing_seasons_requestable": on, "download_progress_supported": False,
                  "watchlist_titles_supported": on, "watchlist_requests": mode == "watchlist", "discover_rows_supported": False,
                  "remove_failed_supported": on, "revision": "fake-" + mode, "state": "disabled" if mode == "off" else "available",
                  "allowed": mode != "blocked"})


def _titles_refused(outer, h):
    """The /watchlist/titles operations while requests are off (409 capability_disabled) or the profile may not request (403)."""
    mode = _requests(outer)
    if mode == "off":
        sn.problem(h, 409, "capability_disabled", "Requests are disabled on this server.")
        return True
    if mode == "blocked":
        sn.problem(h, 403, "forbidden", "This profile may not request titles.")
        return True
    return False


def route(outer, h, method, r, profile):
    """The watchlist's routes. True when answered."""
    import silonative_events
    if r == "/watchlist" and method == "GET":
        h.route = "native-watchlist"
        if items._unknown(h, "watchlist"):
            return True
        widths = items.sizes(h, "list")
        if widths is None:
            sn.invalid(h, "query.image_size", "invalid_enum", "expected value to be one of \"small, medium, large, original\"")
            return True
        _settle(outer, profile)
        lib, _ = _lists(outer, profile)
        pool = []
        limit_ok = sn.allows(outer, profile)   # 1.12 (B6, age limits): what the profile's ceiling hides stays on it, unlisted
        for iid, _added in sorted(lib.items(), key=lambda x: -x[1]):
            item = outer.lib.items.get(iid)
            if item is None or (limit_ok and not limit_ok(item)):
                continue
            if item["kind"] == "series" and items.series_rollup(outer, profile, item)["played"]:
                continue   # a series watched to the end is left out (it stays on the watchlist)
            pool.append(iid)
        page = _page(outer, h, profile, "watchlist", pool)
        if page is None:
            return True
        cards, info = page
        h._json(200, {"items": [items.card(outer, outer.lib.items[i], profile, "list", widths=widths) for i in cards], "page": info})
        return True
    if r == "/watchlist/titles" and method == "GET":
        h.route = "native-watchlist-titles"
        if items._unknown(h, "watchlist_titles") or _titles_refused(outer, h):
            return True
        _settle(outer, profile)
        _, titles = _lists(outer, profile)
        pool = sorted(titles.items(), key=lambda x: -x[1]["added"])
        page = _page(outer, h, profile, "watchlist_titles", pool)
        if page is None:
            return True
        entries, info = page
        out = []
        for (media, tmdb), v in entries:
            e = {"media_type": media, "tmdb_id": tmdb, "title": v["title"], "added_at": sn.iso(v["added"]), "status": "active",
                 "request": _request(outer, v.get("requested", False), tmdb)}
            if v.get("year"):
                e["year"] = v["year"]
            out.append(e)
        h._json(200, {"items": out, "page": info})
        return True
    m = re.fullmatch(r"/watchlist/titles/([^/]+)/([^/]+)", r)
    if m and method in ("PUT", "DELETE"):
        h.route = "native-watchlist-title" if method == "PUT" else "native-watchlist-title-delete"
        if items._unknown(h, "none") or _titles_refused(outer, h):
            return True
        media, raw = m.group(1), m.group(2)
        if media not in ("movie", "series"):
            sn.invalid(h, "path.media_type", "invalid_enum", "expected value to be one of \"movie, series\"")
            return True
        if not raw.isdigit() or int(raw) < 1:
            sn.invalid(h, "path.tmdb_id", "invalid", "expected integer >= 1")
            return True
        if _refused(outer, h):
            return True
        tmdb = int(raw)
        lib, titles = _lists(outer, profile)
        st = sn.state(outer)
        item = _by_tmdb(outer, media, tmdb)
        now = time.time()
        with st.lock:
            st.watchlist_writes["title"] += 1
            if method == "DELETE":
                titles.pop((media, tmdb), None)
                was = item is not None and lib.pop(item["Id"], None) is not None
            elif item is not None:
                was = item["Id"] not in lib
                lib.setdefault(item["Id"], now)
            else:
                name, year = _name(tmdb)
                titles.setdefault((media, tmdb), {"title": name, "year": year, "added": now, "requested": _requests(outer) == "watchlist"})
                was = False
        if item is not None and was:
            silonative_events.user_state(outer, profile, items.cid_of(outer, item), "watchlist", in_watchlist=method == "PUT")
        if method == "DELETE":
            h._send(204)
            return True
        added = lib.get(item["Id"]) if item is not None else titles[(media, tmdb)]["added"]
        requested = item is None and titles[(media, tmdb)].get("requested", False)
        body = {"media_type": media, "tmdb_id": tmdb, "added_at": sn.iso(added), "request": _request(outer, requested, tmdb)}
        if item is not None:
            body["item_id"] = items.cid_of(outer, item)
        h._json(200, body)
        return True
    m = re.fullmatch(r"/watchlist/([^/]+)(/membership)?", r)
    if m and m.group(1) != "titles":
        item = items.item_of(outer, urllib.parse.unquote(m.group(1)))
        if item is not None and not sn.allowed(outer, profile, item):   # 1.12 (B6, age limits): hidden from this profile
            item = None
        lib, _ = _lists(outer, profile)
        if method == "GET":
            h.route = "native-watchlist-membership" if m.group(2) else "native-watchlist-entry"
            if items._unknown(h, "none"):
                return True
            if item is None:
                sn.problem(h, 404, "not_found", "Item not found")
                return True
            added = lib.get(item["Id"])
            if m.group(2):
                body = {"item_id": items.cid_of(outer, item), "is_member": added is not None}
                if added is not None:
                    body["added_at"] = sn.iso(added)
                h._json(200, body)
            elif added is None:
                sn.problem(h, 404, "not_found", "Not on the watchlist")
            else:
                h._json(200, {"item_id": items.cid_of(outer, item), "added_at": sn.iso(added)})
            return True
        if method in ("PUT", "DELETE") and not m.group(2):
            h.route = "native-watchlist-put" if method == "PUT" else "native-watchlist-delete"
            if items._unknown(h, "none"):
                return True
            if item is None:
                sn.problem(h, 404, "not_found", "Item not found")
                return True
            if item["kind"] not in ("movie", "series"):
                sn.invalid(h, "path.item_id", "invalid", "a film or a show goes on the watchlist")
                return True
            if _refused(outer, h):
                return True
            st = sn.state(outer)
            with st.lock:
                st.watchlist_writes["item"] += 1
                if method == "PUT":
                    changed = item["Id"] not in lib
                    lib.setdefault(item["Id"], time.time())
                else:
                    changed = lib.pop(item["Id"], None) is not None
            if changed:   # a retry changes nothing and sends nothing
                silonative_events.user_state(outer, profile, items.cid_of(outer, item), "watchlist", in_watchlist=method == "PUT")
            h._send(204)
            return True
    return False
