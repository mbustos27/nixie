"""Nixie 1.11 (S8, "Silo, fully native"): the silo-native profile's catalog, pages, Home and user data, as Silo's /api/v2 answers them:
shaped by the OpenAPI and checked against the local Silo QA server's native port with GETs (2026-12-01). Routed from silonative.handle.

What the QA server showed, and the fake does too:
- Content ids: movie-tmdb-N, series-tmdb-N, season-tmdb-N-S, episode-tmdb-N-S-E (the QA server's shows are tvdb; the fake keeps B1's tmdb).
  Two titles the fake drew one Tmdb id for get ~2, ~3, so no content id names two titles. Person ids are positive integers.
- GET /catalog: one sort term (title, year, release_date, added_at, runtime; a comma or another field is 422 invalid_sort_field),
  default title order; limit 1-200 (50); an unknown query parameter is 422 unknown_parameter (window_cursor is one: the window cursor
  goes back as cursor=, beside seek=). The cursor is signed over the whole query except cursor, seek and skip_total, the profile
  too: another limit, sort, filter or image size is 400 invalid_cursor. seek=N (0-based) jumps with or without a cursor; past the end
  it answers no items, total 0, total_exact false. skip_total=true answers total 0, total_exact false. Search (q) is word prefixes,
  accents ignored, stop words alone match nothing ("the").
- catalog/items/{id}/episodes takes a SEASON's id; a series', a film's or an episode's is 404. Seasons and episodes carry no page.
- Every artwork URL is signed and expires (silonative_play.art_url); a card's user_state is the acting profile's own.
- User data: the primary profile's is the Jellyfin layer's (as on Silo, where the layer shows the primary profile); every other
  profile has its own. Marks, favourites, progress and dismissals show in every later read, and push user_state.changed frames on
  the events socket (silonative_events).
"""
import datetime
import hashlib
import hmac
import json
import os
import re
import time
import unicodedata
import urllib.parse

import silonative as sn

PARAMS = {   # each JSON route's query parameters (the OpenAPI): anything else is 422 unknown_parameter, as the QA server answers
    "catalog": {"source", "scope", "section_id", "library_id", "collection_id", "person_id", "q", "name_prefix", "match", "type", "genre",
                "status", "year_min", "year_max", "content_rating", "sort", "group", "skip_total", "image_size", "poster_width",
                "backdrop_width", "logo_width", "still_width", "photo_width", "limit", "cursor", "groups", "query_limit", "seek"},
    "filters": {"source", "scope", "section_id", "library_id", "library_ids", "collection_id", "person_id", "type", "skip_technical"},
    "item": {"image_size", "poster_width", "backdrop_width", "logo_width", "still_width", "photo_width", "library_id", "file_id"},
    "seasons": {"image_size", "poster_width", "backdrop_width", "logo_width", "still_width", "photo_width", "library_id", "include_artwork"},
    "person": {"prefetch"},
    "people": {"q", "limit", "media_scope"},
    "item_collections": {"library_id", "image_size", "poster_width", "backdrop_width", "logo_width", "still_width", "photo_width"},
    "collections": {"contains_item"},
    "collection_items": {"limit", "cursor"},
    "home": {"item_limit", "image_size", "poster_width", "backdrop_width", "logo_width", "still_width", "photo_width"},
    "progress": {"status", "library_id", "limit", "cursor"},
    "watchlist": {"image_size", "poster_width", "backdrop_width", "logo_width", "still_width", "photo_width", "limit", "cursor"},   # 1.12 (B6)
    "watchlist_titles": {"limit", "cursor"},
    "none": set(),
}
SORTS = {"title", "year", "release_date", "added_at", "runtime"}
# the request bodies' own fields (the OpenAPI: additionalProperties false; anything else is 422 at body.<key>)
SYNC_BODY = {"items"}
SYNC_ITEM = {"client_ref", "duration_ms", "force_overwrite", "media_item_id", "position_ms", "updated_at"}
STOP_WORDS = {"the", "a", "an", "of", "and", "in", "on", "to", "at", "for"}
LANG = {"eng": "en", "jpn": "ja", "spa": "es", "fre": "fr", "fra": "fr", "ger": "de"}
WIDTHS = [92, 154, 185, 300, 342, 500, 780, 1000, 1280, 1920]
IMAGE_SIZES = {"small": {"poster": 300, "backdrop": 300, "logo": 500, "still": 300, "photo": 185},
               "medium": {"poster": 500, "backdrop": 1280, "logo": 500, "still": 500, "photo": 500},
               "large": {"poster": 780, "backdrop": 1920, "logo": 800, "still": 1280, "photo": 780},
               "original": {"poster": 1000, "backdrop": 1920, "logo": 800, "still": 1280, "photo": 1000}}
SURFACE = {"list": "small", "home": "medium", "detail": "large"}
SECTION_CW, SECTION_MOVIES, SECTION_TV = "910000000000000001", "910000000000000002", "910000000000000003"


# ---------------------------------------------------------------------------------------------------- ids

def ids(outer):
    """{"cid": item id -> content id, "iid": content id -> item id, "pnum": person number -> person id}, made once a library size."""
    lib = outer.lib
    with sn._lock:
        c = outer.native_cache
        n = len(lib.items)
        if c.get("ids_n") == n and "ids" in c:
            return c["ids"]
        cid, iid = {}, {}

        def put(item_id, base):
            key, k = base, 1
            while key in iid:
                k += 1
                key = "%s~%d" % (base, k)
            cid[item_id], iid[key] = key, item_id
            return key

        items = lib.items
        for i in sorted(items):
            v = items[i]
            if v.get("kind") in ("movie", "series") and not v.get("playlist"):
                put(i, "%s-tmdb-%s" % ("movie" if v["kind"] == "movie" else "series", sn._tmdb(outer, v)))
        for i in sorted(items):
            v = items[i]
            if v.get("kind") == "season" and v.get("series") in cid:
                put(i, "season" + cid[v["series"]][len("series"):] + "-%d" % v["index"])
        for i in sorted(items):
            v = items[i]
            if v.get("kind") == "episode" and v.get("series") in cid:
                put(i, "episode" + cid[v["series"]][len("series"):] + "-%d-%d" % (v.get("parent_index") or 1, v["index"]))
        pnum = {str(int(p[:15], 16)): p for p in lib.people}
        c["ids"] = {"cid": cid, "iid": iid, "pnum": pnum}
        c["ids_n"] = n
        return c["ids"]


def item_of(outer, content_id):
    """The library item a content id names, or None."""
    iid = ids(outer)["iid"].get(urllib.parse.unquote(content_id or ""))
    return outer.lib.items.get(iid) if iid else None


def cid_of(outer, item):
    return ids(outer)["cid"].get(item["Id"])


def person_num(pid):
    return str(int(pid[:15], 16))


def _sort_title(item):
    import library
    return library.Library.sort_name(item)


def sort_title_of(item):
    """Nixie 1.14.4 (the review of fcb0914a): FAKESERVER_SORT_TITLES=1: about half the films and shows (by a hash of the name) carry
    Silo's own sort_title on their cards, as the QA server's do: a leading article moved to the end ("Matrix, The"), else the title as it
    is, its punctuation kept ("'Til Death"). None for the rest, and for every title without the option."""
    import os
    if not os.environ.get("FAKESERVER_SORT_TITLES") or item["kind"] not in ("movie", "series"):
        return None
    name = item["Name"]
    if int(hashlib.sha1(("sort_title:" + name).encode()).hexdigest(), 16) % 2:
        return None
    for article in ("The ", "A ", "An "):
        if name.startswith(article) and len(name) > len(article):
            return "%s, %s" % (name[len(article):], article.strip())
    return name


def title_key(item):
    """Nixie 1.14.4: the catalog's order by title. With FAKESERVER_REAL_TITLES, a database collation's (Postgres on glibc's en_US): the
    title without its leading article (or the sort_title the card carries), its case and accents, spaces and punctuation ignored at first
    (then the whole name breaks ties); else the layer's sort name, as before."""
    import os
    if not os.environ.get("FAKESERVER_REAL_TITLES"):
        return _sort_title(item)
    name = sort_title_of(item) or item["Name"]
    for article in ("The ", "A ", "An "):
        if name.startswith(article) and item["kind"] in ("movie", "series"):
            name = name[len(article):]
            break
    return ("".join(c for c in _norm(name) if c.isalnum()), name.lower())


# ---------------------------------------------------------------------------------------------------- user data

def store(outer, profile):
    """The acting profile's user data: item id -> {played, position (ticks), favorite, play_count, last_played}. The primary profile's
    is the Jellyfin layer's own (lib.user), every other profile's its own."""
    if not profile or profile == sn.PRIMARY:
        return outer.lib.user
    st = sn.state(outer)
    with st.lock:
        return st.userdata.setdefault(profile, {})


def ud(outer, profile, item_id):
    return store(outer, profile).get(item_id) or {}


def _ud_w(outer, profile, item_id):
    return store(outer, profile).setdefault(item_id, {"played": False, "position": 0, "favorite": False, "play_count": 0, "last_played": None})


def _utc(dt):
    if dt is None:
        return None
    if isinstance(dt, (int, float)):
        return sn.iso(dt)
    return dt.strftime("%Y-%m-%dT%H:%M:%S.") + "%03dZ" % (dt.microsecond // 1000)


def _now_dt():
    return datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)


def _seconds(outer):
    return outer.lib.runtime / 10_000_000


def episodes_of(outer, series_id):
    return outer.lib.episodes_of(series_id)


def series_rollup(outer, profile, series_item, season_id=None):
    """WatchRollup of a series or season for the profile."""
    eps = outer.lib.episodes_of(series_item["Id"], season_id)
    data = store(outer, profile)
    watched = sum(1 for e in eps if (data.get(e["Id"]) or {}).get("played"))
    going = sum(1 for e in eps if (data.get(e["Id"]) or {}).get("position") and not (data.get(e["Id"]) or {}).get("played"))
    return {"watched_count": watched, "unplayed_count": len(eps) - watched, "in_progress_count": going,
            "played": bool(eps) and watched == len(eps)}


def next_episode(outer, profile, series_item, season_id=None):
    """The episode a series (or season) plays next: the one in progress (of several, the one played last: Nixie 1.23.1, it was the
    first in order, and only the server has the dates), else the first unwatched after the last watched, else the first."""
    eps = outer.lib.episodes_of(series_item["Id"], season_id)
    if not eps:
        return None
    data = store(outer, profile)
    started = [e for e in eps if (data.get(e["Id"]) or {}).get("position")]
    if started:
        dated = [e for e in started if (data.get(e["Id"]) or {}).get("last_played")]
        return max(dated, key=lambda e: data[e["Id"]]["last_played"]) if dated else started[0]
    last = max((k for k, e in enumerate(eps) if (data.get(e["Id"]) or {}).get("played")), default=None)
    if last is None:
        return eps[0]
    return next((e for e in eps[last + 1:] if not (data.get(e["Id"]) or {}).get("played")), eps[0])


def user_state(outer, profile, item):
    """CatalogItemUserState (played, is_favorite, in_watchlist, not_interested; a started, unfinished show's counts)."""
    d = ud(outer, profile, item["Id"])
    import silonative_watchlist
    out = {"played": bool(d.get("played")), "is_favorite": bool(d.get("favorite")),
           "in_watchlist": silonative_watchlist.on_watchlist(outer, profile, item), "not_interested": False}   # 1.12 (B6)
    if item["kind"] in ("series", "season"):
        roll = series_rollup(outer, profile, outer.lib.items[item["series"]] if item["kind"] == "season" else item,
                             item["Id"] if item["kind"] == "season" else None)
        out["played"] = roll["played"]
        if roll["watched_count"] and not roll["played"]:
            out["unplayed_count"], out["watched_count"] = roll["unplayed_count"], roll["watched_count"]
    cid = cid_of(outer, item)
    if cid and cid in (outer.native_not_interested.get(profile or "") or []):
        out["not_interested"] = True
    return out


def _progress_fields(outer, profile, item, resume=False):
    """position_seconds, duration_seconds and progress_updated_at of a started film or episode ({} otherwise). A browse card leaves them
    out while the item is played (the OpenAPI); a Continue Watching card (resume) has them for a rewatch too."""
    d = ud(outer, profile, item["Id"])
    if item["kind"] not in ("movie", "episode") or not d.get("position") or (d.get("played") and not resume):
        return {}
    out = {"position_seconds": round(d["position"] / 10_000_000, 3), "duration_seconds": _seconds(outer)}
    if d.get("last_played"):
        out["progress_updated_at"] = _utc(d["last_played"])
    return out


# ---------------------------------------------------------------------------------------------------- cards

def sizes(h, surface):
    """The artwork widths of an answer: the surface's default, image_size, or each *_width (the narrowest cached width at least that
    wide). None when image_size is not one Silo knows (the caller answers 422)."""
    out = dict(IMAGE_SIZES[SURFACE.get(surface, "small")])
    if h is None:
        return out
    size = h._one("image_size")
    if size:
        if size not in IMAGE_SIZES:
            return None
        out = dict(IMAGE_SIZES[size])
    for k in ("poster", "backdrop", "logo", "still", "photo"):
        v = h._one(k + "_width")
        if v:
            try:
                want = int(v)
            except ValueError:
                return None
            if not 1 <= want <= 7680:
                return None
            out[k] = next((w for w in WIDTHS if w >= want), WIDTHS[-1])
    return out


def posterless(item_id):
    """FAKESERVER_POSTERLESS=<percent>: that share of films and shows (by a hash of the id) has no poster on Silo (its cards send none)."""
    try:
        share = int(os.environ.get("FAKESERVER_POSTERLESS") or 0)
    except ValueError:
        share = 0
    return share > 0 and int(hashlib.sha1(("nopic:" + item_id).encode()).hexdigest(), 16) % 100 < share


def _thumbhash(seed):
    return sn.b64(hashlib.md5(("th:" + seed).encode()).digest() + b"\x00" * 5)[:28]


def _art(outer, item_id, what, width):
    import silonative_play
    return silonative_play.art_url(outer, "items/%s/%s" % (item_id, what), width)


def _language(code):
    return LANG.get(code, code[:2] if code else code)


def _date(dt):
    return dt.strftime("%Y-%m-%d") if dt else None


def card(outer, item, profile=None, surface="list", h=None, widths=None, resume=False):
    """A CatalogItem as Silo's lists send it, with the acting profile's user_state and signed artwork."""
    lib = outer.lib
    w = widths or sizes(h, surface) or IMAGE_SIZES["small"]
    kind = item["kind"]
    iid = item["Id"]
    out = {"content_id": cid_of(outer, item) or sn._content_id(outer, item), "type": kind, "title": item["Name"]}
    sort_title = sort_title_of(item)   # Nixie 1.14.4 (FAKESERVER_SORT_TITLES)
    if sort_title:
        out["sort_title"] = sort_title
    if kind in ("movie", "series"):
        out.update(sn._facts(outer, item))
        out.update(year=item.get("year"), genres=list(item.get("genres") or []), studios=list(item.get("studios") or []),
                   content_rating=item.get("rating") or "", status="matched", original_language="en", overview=item.get("overview") or "",
                   added_at=_utc(item["created"]), poster_url=_art(outer, iid, "poster", w["poster"]), poster_thumbhash=_thumbhash(iid + "p"),
                   backdrop_url=_art(outer, iid, "backdrop", w["backdrop"]), backdrop_thumbhash=_thumbhash(iid + "b"),
                   logo_url=_art(outer, iid, "logo", w["logo"]))
        if kind == "movie":
            out["play_content_id"] = out["content_id"]
            out["release_date"] = _date(item.get("premiere"))
        else:
            nxt = next_episode(outer, profile, item)
            out["play_content_id"] = cid_of(outer, nxt) if nxt else out["content_id"]
            out["show_status"] = "continuing" if item.get("status") == "Continuing" else "ended"
            eps = lib.episodes_of(iid)
            if eps:
                out["last_air_date"] = _date(max(e.get("premiere") or e["created"] for e in eps))
        if posterless(iid):
            out.pop("poster_url", None)
            out.pop("poster_thumbhash", None)
        out["overlay_summary"] = {"resolution": "720p", "audio": "AAC", "audio_channels": "Stereo", "video_codec": "H.264",
                                  "container": "MKV", "aspect_ratio": "16:9", "multi_audio": True, "multi_sub": True} if kind == "movie" else None
        if out["overlay_summary"] is None:
            out.pop("overlay_summary")
    elif kind in ("season", "episode"):
        series = lib.items[item["series"]]
        out.update(series_id=cid_of(outer, series), series_title=series["Name"], genres=list(series.get("genres") or []), keywords=[],
                   content_rating=series.get("rating") or "", status="matched", overview=item.get("overview") or "",
                   season_number=item["index"] if kind == "season" else item.get("parent_index"),
                   series_poster_url=_art(outer, series["Id"], "poster", w["poster"]), series_poster_thumbhash=_thumbhash(series["Id"] + "p"),
                   series_backdrop_url=_art(outer, series["Id"], "backdrop", w["backdrop"]), series_backdrop_thumbhash=_thumbhash(series["Id"] + "b"))
        if kind == "episode":
            season = lib.items[item["season"]]
            out.update(play_content_id=out["content_id"], episode_number=item["index"], runtime=int(round(_seconds(outer) / 60)),
                       release_date=_date(item.get("premiere")), added_at=_utc(item["created"]),
                       poster_url=_art(outer, season["Id"], "poster", w["poster"]), poster_thumbhash=_thumbhash(season["Id"] + "p"),
                       poster_is_episode_still=False, backdrop_url=_art(outer, iid, "still", w["backdrop"]),
                       backdrop_thumbhash=_thumbhash(iid + "s"), backdrop_is_episode_still=True,
                       season_poster_url=_art(outer, season["Id"], "poster", w["poster"]), season_poster_thumbhash=_thumbhash(season["Id"] + "p"))
        else:
            nxt = next_episode(outer, profile, series, item["Id"])
            out.update(play_content_id=cid_of(outer, nxt) if nxt else out["content_id"],
                       poster_url=_art(outer, iid, "poster", w["poster"]), poster_thumbhash=_thumbhash(iid + "p"))
    out.update(_progress_fields(outer, profile, item, resume))
    out["user_state"] = user_state(outer, profile, item)
    return out


# ---------------------------------------------------------------------------------------------------- the catalog list

def _norm(text):
    return "".join(c for c in unicodedata.normalize("NFKD", text or "") if not unicodedata.combining(c)).lower()


def _matches(q_words, title):
    words = re.findall(r"[a-z0-9]+", _norm(title))
    return all(any(w.startswith(q) for w in words) for q in q_words)


def _sort_key(outer, field):
    lib = outer.lib
    cids = ids(outer)["cid"]
    if field == "title":
        return lambda i: (title_key(lib.items[i]), cids.get(i, ""))
    if field == "added_at":
        return lambda i: (lib.items[i]["created"], cids.get(i, ""))
    if field == "year":
        return lambda i: (lib.items[i].get("year") or 0, _sort_title(lib.items[i]))
    if field == "release_date":
        return lambda i: (lib.items[i].get("premiere") or lib.items[i]["created"], cids.get(i, ""))
    return lambda i: (sn._facts(outer, lib.items[i]).get("runtime", 30) if lib.items[i]["kind"] in ("movie", "series") else 10,
                      _sort_title(lib.items[i]))


def _kinds(kind, q):
    if kind in ("video", None, ""):
        return ("movie", "series")
    if kind == "video_with_episodes":
        return ("movie", "series", "episode") if q else ("movie", "series")
    return (kind,)


def _activity(outer, profile, kinds):
    """The profile's watch history: titles (or episodes) by their latest activity, newest first."""
    lib = outer.lib
    data = store(outer, profile)
    when = {}
    never = datetime.datetime(1970, 1, 1)
    with lib.lock:
        entries = [(k, dict(v)) for k, v in data.items()]
    for item_id, d in entries:
        if not (d.get("played") or d.get("position")):
            continue
        item = lib.items.get(item_id)
        if not item:
            continue
        t = d.get("last_played") or never
        if item["kind"] == "episode" and "episode" not in kinds:
            item_id = item["series"]
        elif item["kind"] not in kinds:
            continue
        if item_id not in when or when[item_id] < t:
            when[item_id] = t
    return [i for i, _ in sorted(when.items(), key=lambda x: x[1], reverse=True)]


def _pool(outer, h, profile, source, kinds, sort):
    """The ids a list reads, in order. A query list without a profile's data is made once (per query, library size and sort)."""
    lib = outer.lib
    q = h._one("q") or ""
    q_words = [w for w in re.findall(r"[a-z0-9]+", _norm(q)) if w not in STOP_WORDS]
    library_id = h._one("library_id")
    genre = h._one("genre")
    prefix = _norm(h._one("name_prefix") or "")
    ratings = set(h.q.get("content_rating") or [])
    try:
        y0, y1 = int(h._one("year_min") or 0), int(h._one("year_max") or 9999)
    except ValueError:
        return None
    limit_ok = sn.allows(outer, profile)   # 1.12 (B6, age limits): the profile's ceiling hides titles from every list

    def keep(i):
        v = lib.items[i]
        if limit_ok and not limit_ok(v):
            return False
        if library_id and v.get("view") != library_id:
            return False
        if genre and genre not in (v.get("genres") or (lib.items[v["series"]].get("genres") if v.get("series") else [])):
            return False
        if prefix and not _norm(_sort_title(v)).startswith(prefix):
            return False
        if ratings and v.get("rating") not in ratings:
            return False
        if not y0 <= (v.get("year") or 0) <= y1:
            return False
        if q and not _matches(q_words, v["Name"]):
            return False
        return True

    if q and not q_words:
        return []
    if source == "query":
        key = ("pool", kinds, library_id, genre, prefix, tuple(sorted(ratings)), y0, y1, tuple(q_words), sort, profile if limit_ok else None)
        with sn._lock:
            c = outer.native_cache
            sn._titles(outer)
            if key in c:
                return c[key]
        cids = ids(outer)["cid"]
        base = [i for i in cids if lib.items[i]["kind"] in kinds]
        pool = [i for i in base if keep(i)]
        field = (sort or "title").lstrip("-")
        pool.sort(key=_sort_key(outer, field), reverse=(sort or "").startswith("-"))
        with sn._lock:
            c = outer.native_cache
            pools = [k for k in c if isinstance(k, tuple) and k and k[0] == "pool"]
            if len(pools) > 32:
                c.pop(pools[0], None)
            c[key] = pool
        return pool
    if source == "favorites":
        data = store(outer, profile)
        pool = [i for i, d in list(data.items()) if d.get("favorite") and i in lib.items and lib.items[i]["kind"] in kinds + ("season",)
                and lib.items[i]["kind"] in kinds and keep(i)]
    elif source == "history":
        pool = [i for i in _activity(outer, profile, kinds) if keep(i)]
        if not sort:
            return pool
    elif source == "person":
        pid = ids(outer)["pnum"].get(h._one("person_id") or "")
        titles = _person_titles(outer).get(pid, [])
        pool = [i for i in titles if lib.items[i]["kind"] in kinds and keep(i)]
        if not sort:
            pool.sort(key=lambda i: (lib.items[i].get("premiere") or lib.items[i]["created"]), reverse=True)
            return pool
    elif source in ("library_collection", "user_collection"):
        members = _collection_members(outer, h._one("collection_id") or "")
        pool = [i for i in (members or []) if lib.items[i]["kind"] in kinds and keep(i)]
        if not sort:
            return pool
    elif source == "watchlist":   # 1.12 (B6): the profile's watchlist, newest entry first unless a sort is asked
        import silonative_watchlist
        silonative_watchlist._settle(outer, profile)
        listed, _ = silonative_watchlist._lists(outer, profile)
        pool = [i for i, _ in sorted(listed.items(), key=lambda x: -x[1]) if i in lib.items and lib.items[i]["kind"] in kinds and keep(i)]
        if not sort:
            return pool
    else:   # sections: catalog() pages them (_section_all)
        return []
    field = (sort or "title").lstrip("-")
    pool.sort(key=_sort_key(outer, field), reverse=(sort or "").startswith("-"))
    return pool


def _qhash(h, profile, route_name):
    """What a cursor is signed over: the whole query but cursor, seek and skip_total (the QA server's), and the profile."""
    parts = sorted((k, list(v)) for k, v in h.q.items() if k not in ("cursor", "seek", "skip_total"))
    return hashlib.sha256(json.dumps([route_name, profile, parts]).encode()).hexdigest()[:20]


def make_cursor(outer, qhash, offset):
    payload = sn.b64(json.dumps({"v": 1, "o": offset, "q": qhash, "s": int(time.time())}).encode())
    sig = sn.b64(hmac.new(sn.state(outer).secret, payload.encode(), hashlib.sha256).digest())
    return payload + "." + sig


def read_cursor(outer, text, qhash):
    """The offset a cursor names, or None for one malformed, tampered with or of another query."""
    try:
        payload, sig = text.split(".", 1)
        good = sn.b64(hmac.new(sn.state(outer).secret, payload.encode(), hashlib.sha256).digest())
        if not hmac.compare_digest(good, sig):
            return None
        body = json.loads(sn.unb64(payload))
        if body.get("q") != qhash:
            return None
        return int(body["o"])
    except (ValueError, KeyError, TypeError):
        return None


def cursor_refused(outer, h):
    """native_invalid_cursor N: the next N requests carrying a cursor answer 400 invalid_cursor (as after the server's restart)."""
    left = int(sn.mode(outer, "native_invalid_cursor", 0) or 0)
    if left > 0 and h._one("cursor"):
        outer.silo["native_invalid_cursor"] = left - 1
        sn.state(outer).cursor_refusals += 1
        sn.problem(h, 400, "invalid_cursor")
        return True
    return False


def _limit(h, default=50, most=200, name="limit"):
    v = h._one(name)
    if v is None or v == "":
        return default
    try:
        n = int(v)
    except ValueError:
        return None
    return n if 1 <= n <= most else None


def _unknown(h, op):
    bad = [k for k in h.q if k not in PARAMS[op]]
    if bad:
        sn.invalid(h, "query." + bad[0], "unknown_parameter", "unknown query parameter")
        return True
    return False


def catalog(outer, h, profile):
    """GET /api/v2/catalog (listCatalogItems)."""
    if _unknown(h, "catalog"):
        return
    source = h._one("source") or "query"
    kind = h._one("type") or "video"
    q = h._one("q") or ""
    h.route = ("native-search" if q else
               "native-catalog" if source == "query" and not (h._one("library_id") or h._one("genre") or h._one("name_prefix")) else
               "native-browse" if source == "query" else "native-catalog-" + source)
    if kind not in ("movie", "series", "episode", "video", "video_with_episodes"):
        return sn.invalid(h, "query.type", "invalid", "type is not one this server lists")
    if source not in ("query", "favorites", "history", "person", "library_collection", "user_collection", "watchlist", "section"):
        return sn.invalid(h, "query.source", "invalid_enum", "source is not one this server lists")
    if source == "person" and not h._one("person_id"):
        return sn.invalid(h, "query.person_id", "invalid", "person_id is required")
    if source in ("library_collection", "user_collection") and not h._one("collection_id"):
        return sn.invalid(h, "query.collection_id", "invalid", "collection_id is required")
    limit = _limit(h)
    if limit is None:
        return sn.invalid(h, "query.limit", "out_of_range", "expected number <= 200")
    sort = h._one("sort") or ""
    if "," in sort:
        return sn.invalid(h, "query.sort", "invalid_sort_field", "the catalog sorts by one field at a time")
    if sort and sort.lstrip("-") not in SORTS:
        return sn.invalid(h, "query.sort", "invalid_sort_field", "sort names a field this operation does not sort by, or names one twice")
    widths = sizes(h, "list")
    if widths is None:
        return sn.invalid(h, "query.image_size", "invalid_enum", "expected value to be one of \"small, medium, large, original\"")
    seek = h._one("seek")
    if seek is not None:
        try:
            seek = int(seek)
            if not 0 <= seek <= 10_000_000:
                raise ValueError
        except ValueError:
            return sn.invalid(h, "query.seek", "out_of_range", "expected number <= 10000000")
    qhash = _qhash(h, profile, "catalog")
    offset = 0
    if h._one("cursor"):
        if cursor_refused(outer, h):
            return
        offset = read_cursor(outer, h._one("cursor"), qhash)
        if offset is None:
            return sn.problem(h, 400, "invalid_cursor")
    if seek is not None:
        offset = seek
    if source == "section":   # 1.12.3 (has_more): a home section's cards, past its own limit (_section_all)
        pool = (_section_all(outer, profile, h._one("section_id") or "", widths) if h._one("scope") == "home" else None) or []
        made = lambda c: c   # noqa: E731
    else:
        pool = _pool(outer, h, profile, source, _kinds(kind, q), sort)
        made = lambda i: card(outer, outer.lib.items[i], profile, "list", widths=widths)   # noqa: E731
    if pool is None:
        return sn.invalid(h, "query.year_min", "invalid", "expected an integer")
    window = make_cursor(outer, qhash, 0)
    if offset >= len(pool) and offset > 0:
        return h._json(200, {"window_cursor": window, "items": [], "page": {"has_more": False}, "total": 0, "total_exact": False})
    page = pool[offset:offset + limit]
    more = offset + limit < len(pool)
    skip = (h._one("skip_total") or "").lower() == "true"
    body = {"window_cursor": window, "items": [made(x) for x in page],
            "page": {"has_more": True, "next_cursor": make_cursor(outer, qhash, offset + limit)} if more else {"has_more": False},
            "total": 0 if skip else len(pool), "total_exact": not skip}
    return h._json(200, body)


def filters(outer, h, profile):
    """GET /api/v2/catalog/filters (getCatalogFilters): the facets of the titles in scope."""
    if _unknown(h, "filters"):
        return
    h.route = "native-filters"
    lib = outer.lib
    kinds = _kinds(h._one("type") or "video", "")
    library_ids = set(h.q.get("library_ids") or []) | ({h._one("library_id")} if h._one("library_id") else set())
    key = ("filters", kinds, tuple(sorted(library_ids)), h._one("skip_technical") or "")
    with sn._lock:
        sn._titles(outer)
        found = outer.native_cache.get(key)
    if found is None:
        pool = [lib.items[i] for i in ids(outer)["cid"] if lib.items[i]["kind"] in kinds
                and (not library_ids or lib.items[i].get("view") in library_ids)]
        nets = {n for v in pool if v["kind"] == "series" for n in sn._facts(outer, v).get("networks", [])}
        found = {"genres": sorted({g for v in pool for g in (v.get("genres") or [])}),
                 "studios": sorted({s for v in pool for s in (v.get("studios") or [])}), "networks": sorted(nets),
                 "countries": ["US"], "original_languages": ["en"], "content_ratings": sorted({v.get("rating") for v in pool if v.get("rating")}),
                 "authors": [], "narrators": [], "series": []}
        if (h._one("skip_technical") or "").lower() != "true":
            found["technical"] = {"resolutions": ["720p"], "audio_languages": ["en", "ja"], "subtitle_languages": ["en", "es", "fr"]}
        with sn._lock:
            outer.native_cache[key] = found
    return h._json(200, found)


def conditional(outer, h, doc):
    """A capability read with its ETag: If-None-Match naming it is 304 with no body."""
    tag = '"%s"' % doc["revision"]
    if (h.headers.get("If-None-Match") or "").strip() in (tag, doc["revision"]):
        sn.state(outer).etag_hits += 1
        return h._send(304, b"", None, {"ETag": tag, "Cache-Control": "private, no-cache, no-transform"})
    return sn.ok(h, doc, headers={"ETag": tag, "Cache-Control": "private, no-cache, no-transform"})


def search_capabilities(outer, h):
    h.route = "native-search-caps"
    doc = {"revision": hashlib.sha256(b"fake-search-caps-1").hexdigest(), "state": "available", "allowed": True,
           "people_media_scope": True, "facet_value_search": True, "person_prefetch": True, "video_with_episodes_scope": True,
           "extended_query_rules": True, "show_title_rules": True, "letter_index": True, "box_sets": True, "item_collections": True,
           "provider": "postgres"}
    return conditional(outer, h, doc)


# ---------------------------------------------------------------------------------------------------- pages

def _listed_audio(outer, m):
    """Nixie 1.14: the audio tracks a file lists (SILO_DEFAULTS' native_audio_listed: 0 all, N the first N)."""
    listed = outer.silo.get("native_audio_listed") or 0
    return m["audio"][:listed] if isinstance(listed, int) and listed > 0 else m["audio"]


def version(outer, item):
    """The FileVersion of a film or episode: the fake's test media (file id: the layer's media-source id, B3's markers' file id)."""
    m = outer.media
    fid = outer.silo_source_id(item["Id"])
    seconds = m["duration_ms"] / 1000.0
    bitrate = int((m["video"]["bitrate"] + sum(a["bitrate"] for a in m["audio"])) / 1000)
    subs = [{"index": k, "title": s["title"], "embedded_title": s["title"], "language": _language(s["language"]), "codec": s["codec"],
             "default": False, "forced": False, "hearing_impaired": False, "external": False} for k, s in enumerate(m["subtitles"])]
    ext = m["external_subtitle"]
    subs.append({"index": len(subs), "title": ext["title"], "language": _language(ext["language"]), "codec": ext["codec"], "default": False,
                 "forced": False, "hearing_impaired": False, "external": True, "file_name": "test.%s.srt" % _language(ext["language"])})
    names = ["Opening", "The Arrival", "Complications", "Turning Point", "Confrontation", "Credits"]
    step = seconds / len(names)
    v = {"file_id": fid, "file_name": "%s.mkv" % re.sub(r"[^A-Za-z0-9 ._-]", "", item["Name"]).strip(), "resolution": "720p",
         "codec_video": m["video"]["codec"], "codec_audio": m["audio"][0]["codec"], "hdr": False, "container": "mkv",
         "file_size": m["size"], "duration": int(round(seconds)), "bitrate": bitrate, "added_at": _utc(item["created"]),
         "effective_audio_track_index": 0, "effective_audio_language": _language(m["audio"][0]["language"]),
         "video_tracks": [{"title": "H.264 / AVC", "codec": m["video"]["codec"], "profile": "High", "level": 40, "width": m["video"]["width"],
                           "height": m["video"]["height"], "aspect_ratio": "16:9", "interlaced": False, "frame_rate": "%.3f" % m["video"]["fps"],
                           "video_range_type": "SDR", "color_range": "tv", "bit_depth": 8, "pixel_format": "yuv420p",
                           "dv_config_present": False, "dv_bl_compat_id_present": False, "dv_enhancement_layer": "none", "hdr10_plus": False}],
         "audio_tracks": [{"title": a["title"], "embedded_title": a["title"], "language": _language(a["language"]), "codec": a["codec"],
                           "layout": "stereo", "channels": a["channels"], "sample_rate": 48000, "bitrate": a["bitrate"] // 1000,
                           "default": k == 0} for k, a in enumerate(_listed_audio(outer, m))],
         "subtitle_tracks": subs,
         "chapters": [{"index": k, "title": n, "start_seconds": round(k * step, 3), "end_seconds": round((k + 1) * step, 3),
                       "source": "embedded"} for k, n in enumerate(names)]}
    eff = sn.effective(outer, fid, item)
    for kind in sn.KINDS:
        seg = eff.get(kind) or {}
        if "start_seconds" in seg:
            v[kind] = {"start": seg["start_seconds"], "end": seg["end_seconds"]}
    return v


def _people(outer, item, w):
    cast, crew = [], []
    for k, p in enumerate(item.get("people") or []):
        entry = {"name": p["Name"], "person_id": person_num(p["Id"]), "tmdb_id": str(int(p["Id"][:6], 16)),
                 "photo_url": __import__("silonative_play").art_url(outer, "people/%s/profile" % p["Id"], w["photo"]),
                 "photo_thumbhash": _thumbhash(p["Id"])}
        if p.get("Type") == "Actor":
            cast.append(dict(entry, character=p.get("Role") or "", order=len(cast)))
        else:
            crew.append(dict(entry, job=p.get("Type") or "Crew"))
    return cast, crew


def detail(outer, item, profile, h):
    """GET /api/v2/catalog/items/{id} (getCatalogItem): a film's, show's, season's or episode's page."""
    w = sizes(h, "detail")
    lib = outer.lib
    out = card(outer, item, profile, "detail", widths=w)
    kind = item["kind"]
    out["cast"], out["crew"] = _people(outer, item if kind != "season" else lib.items[item["series"]], w)
    out.update(subtitles=[], themes={"owner_id": out["content_id"], "items": []}, keywords=out.get("keywords") or [])
    rating = float(item.get("community") or 6.0)
    out["ratings"] = [{"source": "tmdb", "name": "TMDB", "score": round(rating * 10, 2), "display": "%.1f" % rating}]
    out["rating_sources"] = [{"source": "tmdb", "score": round(rating * 10, 2), "votes": 100 + sn._n("v:" + item["Id"], 9000)}]
    if kind in ("movie", "episode"):
        v = version(outer, item)
        out["versions"] = [v]
        out["playback_variants"] = [{"variant_id": "default", "part_count": 1, "total_duration": v["duration"], "default_file_id": v["file_id"],
                                     "parts": [{"part_index": 1, "default_file_id": v["file_id"], "total_duration": v["duration"], "versions": [v]}]}]
        for kind_ in sn.KINDS:
            if kind_ in v:
                out[kind_] = v[kind_]
    else:
        out["versions"] = []
    if kind == "movie":
        out.update(tagline=item.get("tagline") or "", countries=["US"], original_title=item["Name"],
                   backdrop_urls=[_art(outer, item["Id"], "backdrop", w["backdrop"])])
        if item.get("showcase") == "movie" and not lib.trailer_none:
            # the layer's RemoteTrailers' video (POST /__harness/trailer {"url"} sets another; the harness's own id by default)
            found = re.search(r"[?&]v=([A-Za-z0-9_-]{6,})", lib.trailer_url or "")
            key = found.group(1) if found else __import__("library").TRAILER_ID
            out["videos"] = [{"kind": "trailer", "site": "youtube", "site_key": key, "name": "Official Trailer", "language": "en",
                              "is_official": True}]
            out["extras"] = [{"content_id": "extra-" + out["content_id"] + "-trailer", "kind": "trailer", "title": "Trailer",
                              "duration_seconds": int(_seconds(outer)), "file_id": int(outer.silo_source_id(item["Id"])[:7], 16),
                              "still_url": _art(outer, item["Id"], "thumb", w["still"]), "still_thumbhash": _thumbhash(item["Id"] + "t")}]
        else:
            out["videos"] = []
    elif kind == "series":
        eps = lib.episodes_of(item["Id"])
        out["user_data"] = series_rollup(outer, profile, item)
        out["season_count"] = len(lib.children.get(item["Id"], []))
        nxt = next_episode(outer, profile, item)
        if nxt:
            out["play_season_number"] = nxt.get("parent_index")
        if eps:
            out["first_air_date"] = _date(min(e.get("premiere") or e["created"] for e in eps))
        out.update(videos=[], original_title=item["Name"], tagline=item.get("tagline") or "", countries=["US"],
                   backdrop_urls=[_art(outer, item["Id"], "backdrop", w["backdrop"])])
    elif kind == "season":
        out["user_data"] = series_rollup(outer, profile, lib.items[item["series"]], item["Id"])
        out["episode_count"] = len(lib.children.get(item["Id"], []))
        out["videos"] = []
    else:
        out["play_season_number"] = item.get("parent_index")
        out["videos"] = []
        d = ud(outer, profile, item["Id"])
        if d.get("played") or d.get("position"):
            out["user_data"] = {"played": bool(d.get("played")), "watched_count": 1 if d.get("played") else 0,
                                "unplayed_count": 0 if d.get("played") else 1, "in_progress_count": 1 if d.get("position") and not d.get("played") else 0,
                                **({"position_seconds": round(d["position"] / 10_000_000, 3), "duration_seconds": _seconds(outer)} if d.get("position") else {})}
    return out


def season_dto(outer, profile, season, w):
    series = outer.lib.items[season["series"]]
    nxt = next_episode(outer, profile, series, season["Id"])
    eps = outer.lib.children.get(season["Id"], [])
    first = outer.lib.items[eps[0]] if eps else None
    return {"content_id": cid_of(outer, season), "play_content_id": cid_of(outer, nxt) if nxt else cid_of(outer, season),
            "season_number": season["index"], "title": season["Name"], "overview": season.get("overview") or series.get("overview") or "",
            "air_date": _date(first.get("premiere")) if first else None, "episode_count": len(eps),
            "poster_url": _art(outer, season["Id"], "poster", w["poster"]), "poster_thumbhash": _thumbhash(season["Id"] + "p"),
            "user_data": series_rollup(outer, profile, series, season["Id"])}


def episode_dto(outer, profile, ep, w):
    m = outer.media
    out = {"content_id": cid_of(outer, ep), "season_number": ep.get("parent_index"), "episode_number": ep["index"], "title": ep["Name"],
           "overview": ep.get("overview") or "", "air_date": _date(ep.get("premiere")), "runtime": int(round(_seconds(outer) / 60)),
           "tmdb_id": str(int(ep["Id"][:6], 16)),
           "ratings": [{"source": "tmdb", "name": "TMDB", "score": round(float(ep.get("community") or 6) * 10), "display": "%.1f" % float(ep.get("community") or 6)}],
           "still_is_episode_still": True, "still_url": _art(outer, ep["Id"], "still", w["still"]), "still_thumbhash": _thumbhash(ep["Id"] + "s"),
           "files": [{"file_id": outer.silo_source_id(ep["Id"]), "resolution": "720p", "codec_video": m["video"]["codec"], "hdr": False,
                      "audio_channels": 2, "container": "mkv", "file_size": m["size"]}],
           "overlay_summary": {"resolution": "720p", "audio": "AAC", "audio_channels": "Stereo", "video_codec": "H.264", "container": "MKV",
                               "aspect_ratio": "16:9", "multi_audio": True, "multi_sub": True}}
    d = ud(outer, profile, ep["Id"])
    if d.get("played") or d.get("position"):
        out["user_data"] = {"played": bool(d.get("played")), "watched_count": 1 if d.get("played") else 0,
                            "unplayed_count": 0 if d.get("played") else 1, "in_progress_count": 1 if d.get("position") and not d.get("played") else 0}
        if d.get("position") and not d.get("played"):
            out["user_data"].update(position_seconds=round(d["position"] / 10_000_000, 3), duration_seconds=_seconds(outer), is_in_progress=True)
    return out


def _person_titles(outer):
    lib = outer.lib
    with sn._lock:
        sn._titles(outer)
        c = outer.native_cache
        if "person_titles" not in c:
            out = {}
            for i in ids(outer)["cid"]:
                v = lib.items[i]
                if v["kind"] in ("movie", "series"):
                    for p in v.get("people") or []:
                        out.setdefault(p["Id"], []).append(i)
            c["person_titles"] = out
        return c["person_titles"]


def person(outer, h, num):
    h.route = "native-person"
    if _unknown(h, "person"):
        return
    if not re.fullmatch(r"[1-9][0-9]{0,18}", num):
        return sn.invalid(h, "path.id", "invalid", "expected a positive integer identifier")
    pid = ids(outer)["pnum"].get(num)
    p = outer.lib.people.get(pid) if pid else None
    if not p:
        return sn.problem(h, 404, "not_found", "Person not found")
    return h._json(200, person_dto(outer, pid))


def person_dto(outer, pid):
    """A Person, as getPerson and listPeople answer one."""
    import silonative_play
    p = outer.lib.people[pid]
    born = 1940 + sn._n("born:" + pid, 60)
    return {"id": person_num(pid), "name": p["Name"], "bio": "%s is an actor the harness made up." % p["Name"],
            "birth_date": "%d-%02d-%02d" % (born, 1 + sn._n("m:" + pid, 12), 1 + sn._n("d:" + pid, 28)),
            "birthplace": "Harbor Town", "tmdb_id": str(int(pid[:6], 16)), "imdb_id": "nm%07d" % (int(pid[6:12], 16) % 10000000),
            "photo_url": silonative_play.art_url(outer, "people/%s/profile" % pid, 500), "photo_thumbhash": _thumbhash(pid)}


MEDIA_SCOPES = {"video": ("movie", "series"), "video_with_episodes": ("movie", "series", "episode"), "movie": ("movie",),
                "series": ("series",), "episode": ("episode",), "audiobook": (), "ebook": (), "manga": ()}


def _people_kinds(outer):
    """person id -> the kinds of title they have credits in (movie, series, episode), made once a library size."""
    lib = outer.lib
    with sn._lock:
        sn._titles(outer)
        c = outer.native_cache
        if "people_kinds" not in c:
            out = {}
            for v in lib.items.values():
                if v.get("kind") in ("movie", "series", "episode"):
                    for p in v.get("people") or []:
                        out.setdefault(p["Id"], set()).add(v["kind"])
            c["people_kinds"] = out
        return c["people_kinds"]


def people(outer, h):
    """GET /api/v2/catalog/people (listPeople), as the QA server answered it (2026-12-02): {"items": [Person]} by name, no page; each
    word of q must start a word of the name (case and accents ignored, the first eight distinct words), empty q the first people;
    limit 1-100 (20); media_scope keeps the people with credits there."""
    h.route = "native-people"
    if _unknown(h, "people"):
        return
    limit = _limit(h, 20, 100)
    if limit is None:
        v = h._one("limit")
        low = v is not None and v.lstrip("-").isdigit() and int(v) < 1
        return sn.invalid(h, "query.limit", "out_of_range", "expected number >= 1" if low else "expected number <= 100")
    scope = h._one("media_scope")
    if scope is not None and scope not in MEDIA_SCOPES:
        return sn.invalid(h, "query.media_scope", "invalid_enum",
                          "expected value to be one of \"video, video_with_episodes, movie, series, episode, audiobook, ebook, manga\"")
    q = h._one("q") or ""
    if len(q) > 200:
        return sn.invalid(h, "query.q", "too_long", "expected length <= 200")
    words = list(dict.fromkeys(re.findall(r"[a-z0-9]+", _norm(q))))[:8]
    kinds = _people_kinds(outer) if scope is not None else None
    found = []
    for pid, p in outer.lib.people.items():
        if words and not _matches(words, p["Name"]):
            continue
        if kinds is not None and not (kinds.get(pid, set()) & set(MEDIA_SCOPES[scope])):
            continue
        found.append((_norm(p["Name"]), pid))
    found.sort()
    return sn.ok(h, {"items": [person_dto(outer, pid) for _, pid in found[:limit]]})


# ---------------------------------------------------------------------------------------------------- collections

def collections_data(outer):
    """The account's personal collections: three, made once a library size; "Everything Big" holds more than a page (250 films)."""
    lib = outer.lib
    with sn._lock:
        sn._titles(outer)
        c = outer.native_cache
        if "collections" not in c:
            cids = ids(outer)["cid"]
            movies = sorted((i for i in cids if lib.items[i]["kind"] == "movie"), key=lambda i: sn._n("col:" + i, 1 << 30))
            series = sorted((i for i in cids if lib.items[i]["kind"] == "series"), key=lambda i: sn._n("col:" + i, 1 << 30))
            made = "2026-11-20T10:00:00.000Z"
            c["collections"] = {
                "col-weekend": {"name": "Weekend Films", "items": movies[:12], "created_at": made},
                "col-shows": {"name": "Shows to Finish", "items": series[:6], "created_at": made},
                "col-big": {"name": "Everything Big", "items": movies[:250], "created_at": made},
            }
        return c["collections"]


def curated_elsewhere(outer):
    """1.13.1 (native_curated_elsewhere): the server's curated collections shown in one library (the first with box sets on) that draw
    their titles from others, as a smart collection's rules may since Silo #3711 (the owner's Silo, 2026-12-09: a streaming service's
    list opened empty, read with the library_id it is listed in): "Streaming Picks" (3 of that library's films, 3 shows of another) and
    "Weeknight Series" (4 shows, none of the library's own). {library view: {id: {"name", "items"}}}; {} when the mode is off."""
    if not sn.mode(outer, "native_curated_elsewhere", False):
        return {}
    lib = outer.lib
    with sn._lock:
        sn._titles(outer)
        c = outer.native_cache
        if "curated_elsewhere" not in c:
            shown = next((v for v in lib.views if sn._box_sets_on(outer, v)), None)
            cids = ids(outer)["cid"]
            films = sorted((i for i in cids if lib.items[i]["kind"] == "movie" and lib.items[i].get("view") == shown),
                           key=lambda i: sn._n("cur:" + i, 1 << 30))
            shows = sorted((i for i in cids if lib.items[i]["kind"] == "series" and lib.items[i].get("view") != shown),
                           key=lambda i: sn._n("cur:" + i, 1 << 30))
            c["curated_elsewhere"] = {} if shown is None or len(films) < 3 or len(shows) < 7 else {shown: {
                "lc-streaming-picks": {"name": "Streaming Picks", "items": films[:3] + shows[:3]},
                "lc-weeknight-series": {"name": "Weeknight Series", "items": shows[3:7]},
            }}
        return c["curated_elsewhere"]


def _collection_members(outer, cid):
    col = collections_data(outer).get(cid)
    if col:
        return col["items"]
    for cols in curated_elsewhere(outer).values():
        if cid in cols:
            return cols[cid]["items"]
    sets, _, _ = sn._box_sets(outer)
    for key, members in sets.items():
        set_id = key[1] if key[0] == "tmdb" else str(100000 + sn._n("set:" + key[1], 900000))
        if set_id == cid:
            return members
    return None


def _collection_dto(outer, cid, col, n, contains=None):
    import silonative_play
    out = {"id": cid, "name": col["name"], "description": "", "collection_type": "manual", "created_at": col["created_at"],
           "updated_at": col["created_at"], "creator_profile_id": sn.PRIMARY, "profile_id": sn.PRIMARY, "group_id": None,
           "include_in_server_collections": False, "is_shared": False, "item_count": len(col["items"]), "last_sync_at": None,
           "last_sync_message": "", "last_sync_status": "", "next_sync_at": None, "poster_is_collage": True,
           "poster_thumbhash": _thumbhash(cid), "poster_url": silonative_play.art_url(outer, "collections/%s/poster" % cid, 500),
           "query_definition": None, "sort_config": None, "sort_order": n, "source_url": "", "sync_cadence": "", "sync_schedule": ""}
    if contains is not None:
        out["contains"] = contains
    return out


def collections(outer, h, profile):
    h.route = "native-collections"
    if _unknown(h, "collections"):
        return
    data = collections_data(outer)
    want = h._one("contains_item")
    iid = ids(outer)["iid"].get(want) if want else None
    items = [_collection_dto(outer, k, v, n, (iid in v["items"]) if want else None) for n, (k, v) in enumerate(data.items())]
    return h._json(200, {"items": items, "groups": []})


def server_order(set_id):
    """1.12 (the bug hunt's m8): where a box set sits in its library's collections, the order the server's owner set: fixed, and not by
    name (the QA server, 2026-12-04: collections/server follows the library's manual order, not the names)."""
    return sn._n("order:" + set_id, 1 << 30)


def server_collections(outer, h, profile):
    """GET /collections/server (listServerCollections; 1.12, the bug hunt's m8: it was a 404, so Nixie's "Silo's collections in Silo's
    own order" never ran here): each library's collections, for each library with box sets on, its box sets in the owner's order
    (server_order). A box set is in the library of its first film; it opens by catalog?source=library_collection (_collection_members)."""
    h.route = "native-collections-server"
    if _unknown(h, "none"):
        return
    import silonative_play
    lib = outer.lib
    sets, _, _ = sn._box_sets(outer)
    per = {}
    for key, films in sets.items():
        named = sn._box_set_named(outer, key, films)
        if named is None:
            continue
        set_id, title, members = named
        per.setdefault(lib.items[members[0]].get("view"), []).append(
            {"id": set_id, "title": title, "item_count": len(members), "featured": False, "poster_is_collage": False,
             "poster_thumbhash": _thumbhash(set_id), "poster_url": silonative_play.art_url(outer, "collections/%s/poster" % set_id, 500)})
    for vid, cols in curated_elsewhere(outer).items():   # 1.13.1: shown here, their titles from other libraries too
        for set_id, col in cols.items():
            per.setdefault(vid, []).append(
                {"id": set_id, "title": col["name"], "item_count": len(col["items"]), "featured": False, "poster_is_collage": True,
                 "poster_thumbhash": _thumbhash(set_id), "poster_url": silonative_play.art_url(outer, "collections/%s/poster" % set_id, 500)})
    libraries = []
    for vid in lib.views:
        if not sn._box_sets_on(outer, vid) or vid not in per:
            continue
        cards = sorted(per[vid], key=lambda c: server_order(c["id"]))
        libraries.append({"library_id": vid, "library_name": lib.items[vid]["Name"], "total_count": len(cards), "collections": cards})
    return h._json(200, {"libraries": libraries})


def collection_items(outer, h, profile, cid):
    h.route = "native-collection-items"
    if _unknown(h, "collection_items"):
        return
    col = collections_data(outer).get(cid)
    if not col:
        return sn.problem(h, 404, "not_found", "Collection not found")
    limit = _limit(h)
    if limit is None:
        return sn.invalid(h, "query.limit", "out_of_range", "expected number <= 200")
    qhash = _qhash(h, profile, "collection:" + cid)
    offset = 0
    if h._one("cursor"):
        if cursor_refused(outer, h):
            return
        offset = read_cursor(outer, h._one("cursor"), qhash)
        if offset is None:
            return sn.problem(h, 400, "invalid_cursor")
    lib = outer.lib
    members = [i for i in col["items"] if sn.allowed(outer, profile, lib.items.get(i))]   # 1.12 (B6, age limits)
    page = members[offset:offset + limit]
    more = offset + limit < len(members)
    return h._json(200, {"items": [{"added_at": col["created_at"], "collection_id": cid, "media_item_id": cid_of(outer, lib.items[i]),
                                    "position": col.get("positions", {}).get(i, offset + k), "title": lib.items[i]["Name"]}   # B5: as given (Silo)
                                   for k, i in enumerate(page)],
                         "page": {"has_more": True, "next_cursor": make_cursor(outer, qhash, offset + limit)} if more else {"has_more": False}})


def item_collections(outer, h, profile, item):
    """GET /catalog/items/{id}/collections: the box set the title is in (source library) and the personal collections that hold it
    (source user); preview_items are the members of the only one, when there is one."""
    h.route = "native-item-collections"
    import silonative_play
    lib = outer.lib
    w = sizes(h, "list")
    if w is None:
        return sn.invalid(h, "query.image_size", "invalid_enum", "expected value to be one of \"small, medium, large, original\"")
    cards, previews = [], []
    if item["kind"] == "movie":
        box = sn._box_set(outer, cid_of(outer, item)).get("box_set")
        if box:
            cards.append({"id": box["id"], "source": "library", "title": box["title"], "item_count": box["movie_count"],
                          "poster_url": silonative_play.art_url(outer, "collections/%s/poster" % box["id"], 500),
                          "poster_is_collage": False, "poster_thumbhash": _thumbhash(box["id"]), "library_id": item.get("view")})
            previews = [ids(outer)["iid"][c["content_id"]] for c in box["items"] if c["content_id"] in ids(outer)["iid"]]
    for k, col in collections_data(outer).items():
        if item["Id"] in col["items"]:
            cards.append({"id": k, "source": "user", "title": col["name"], "item_count": len(col["items"]),
                          "poster_url": silonative_play.art_url(outer, "collections/%s/poster" % k, 500), "poster_is_collage": True,
                          "poster_thumbhash": _thumbhash(k), "creator_profile_id": sn.PRIMARY})
            if not previews:
                previews = col["items"][:20]
    if len(cards) != 1:
        previews = []
    return h._json(200, {"items": cards, "preview_items": [card(outer, lib.items[i], profile, "list", widths=w) for i in previews[:20]]})


# ---------------------------------------------------------------------------------------------------- Home

def _dismissed(outer, profile, surface, key, last):
    t = (sn.state(outer).dismissals.get(profile or sn.PRIMARY) or {}).get((surface, key))
    if t is None:
        return False
    last_t = last.replace(tzinfo=datetime.timezone.utc).timestamp() if isinstance(last, datetime.datetime) else (last or 0)
    return last_t <= t


def continue_watching(outer, profile, w):
    """Continue Watching: in-progress films and episodes (item_source in_progress) and each started show's next episode (next_up),
    newest activity first, less what the profile dismissed (until it plays the item, or the show, again)."""
    lib = outer.lib
    data = store(outer, profile)
    never = datetime.datetime(1970, 1, 1)
    with lib.lock:
        entries = [(k, dict(v)) for k, v in data.items()]
    rows = []
    last_by_series = {}
    limit_ok = sn.allows(outer, profile)   # 1.12 (B6, age limits)
    for item_id, d in entries:
        item = lib.items.get(item_id)
        if not item or item["kind"] not in ("movie", "episode") or (limit_ok and not limit_ok(item)):
            continue
        t = d.get("last_played") or never
        if item["kind"] == "episode" and (d.get("played") or d.get("position")):
            if t >= last_by_series.get(item["series"], never):
                last_by_series[item["series"]] = t
        if d.get("position"):   # in progress, a rewatch too (as the layer's resume list)
            key = cid_of(outer, item)
            if _dismissed(outer, profile, "continue_watching", key, t):
                continue
            # an episode's dismissal from either row drops its whole show from both (dismissHomeItem), until it's played again
            # (1.12, B8: a next_up dismissal hid only the Next up card here)
            show = cid_of(outer, lib.items[item["series"]]) if item["kind"] == "episode" else None
            if show and (_dismissed(outer, profile, "continue_watching", show, t) or _dismissed(outer, profile, "next_up", show, t)):
                continue
            rows.append((t, item, "in_progress"))
    going = {r[1].get("series") for r in rows if r[1]["kind"] == "episode"}
    for sid, t in last_by_series.items():
        if sid in going:
            continue
        series = lib.items.get(sid)
        if not series:
            continue
        eps = lib.episodes_of(sid)
        last = max((k for k, e in enumerate(eps) if (data.get(e["Id"]) or {}).get("played")), default=None)
        if last is None or last + 1 >= len(eps):
            continue
        nxt = eps[last + 1]
        if (data.get(nxt["Id"]) or {}).get("played") or (data.get(nxt["Id"]) or {}).get("position"):
            continue
        if _dismissed(outer, profile, "next_up", cid_of(outer, series), t) or _dismissed(outer, profile, "continue_watching", cid_of(outer, series), t):
            continue
        rows.append((t, nxt, "next_up"))
    rows.sort(key=lambda r: r[0], reverse=True)
    out = []
    for t, item, src in rows:
        c = card(outer, item, profile, "home", widths=w, resume=src == "in_progress")
        c["item_source"] = src
        out.append(c)
    return out


def _recent(outer, profile, kind, w, limit):
    limit_ok = sn.allows(outer, profile)   # 1.12 (B6, age limits)
    titles = [i for i in sn._titles(outer) if outer.lib.items[i]["kind"] == kind and not (limit_ok and not limit_ok(outer.lib.items[i]))]
    return [card(outer, outer.lib.items[i], profile, "home", widths=w) for i in titles[:limit]], len(titles)


SECTION_OWN_LIMIT = 100   # 1.12.3 (has_more): a home section's own item_limit on the QA server (2026-12-08)


def section(outer, profile, sid, w, item_limit, with_more):
    # 1.12.3 (has_more), as the QA server answers (2026-12-08): the section's own limit (a setting; Continue watching's is
    # native_continue_limit) caps its cards and total_count and sends no has_more; the request's item_limit only lowers it, and has_more
    # says that it did. The fake used to say has_more when its own limit cut the section, which hid Nixie reading on only on has_more
    own = (sn.mode(outer, "native_continue_limit") if sid == SECTION_CW else None) or SECTION_OWN_LIMIT
    limit = min(own, item_limit) if item_limit else own
    if sid == SECTION_CW:
        cards = continue_watching(outer, profile, w)
        total = len(cards)
        cards = cards[:limit]
        out = {"id": sid, "section_type": "continue_watching", "title": "Continue Watching", "title_key": "home.section.continueWatching"}
    elif sid in (SECTION_MOVIES, SECTION_TV):
        cards, total = _recent(outer, profile, "movie" if sid == SECTION_MOVIES else "series", w, limit)
        out = {"id": sid, "section_type": "recently_added", "title": "Recently Added Movies" if sid == SECTION_MOVIES else "Recently Added TV"}
    elif sid == "910000000000000009":   # Nixie 1.12 (silo, B7): the Seasonal Picks row (silonative_seasonal.SECTION_SEASONAL)
        import silonative_seasonal
        out, cards, total = silonative_seasonal.section(outer, profile, w, limit)
    else:
        return None
    total = min(total, own)
    out.update(featured=False, item_limit=limit, total_count=total, is_custom=False, customized=False, items=cards)
    if with_more and item_limit and total > len(cards):
        out["has_more"] = True
    return out


def _section_all(outer, profile, sid, w):
    """1.12.3 (has_more): a home section's cards past its own limit, all of them in its order, as the catalog's source=section pages
    them on the QA server (Continue watching and the two Recently Added); None for a section the fake doesn't page."""
    if sid == SECTION_CW:
        return continue_watching(outer, profile, w)
    if sid in (SECTION_MOVIES, SECTION_TV):
        return _recent(outer, profile, "movie" if sid == SECTION_MOVIES else "series", w, None)[0]
    return None


def home(outer, h, profile, sid=None):
    if _unknown(h, "home"):
        return
    item_limit = _limit(h, None, 100, "item_limit")
    if h._one("item_limit") and item_limit is None:
        return sn.invalid(h, "query.item_limit", "out_of_range", "expected number <= 100")
    w = sizes(h, "home")
    if w is None:
        return sn.invalid(h, "query.image_size", "invalid_enum", "expected value to be one of \"small, medium, large, original\"")
    if sid is None:
        h.route = "native-home"
        return h._json(200, {"sections": [section(outer, profile, s, w, item_limit, False) for s in (SECTION_CW, SECTION_MOVIES, SECTION_TV)]})
    h.route = "native-home-section"
    out = section(outer, profile, sid, w, item_limit, True)
    return h._json(200, out) if out else sn.problem(h, 404, "not_found", "Section not found")


def dismissal(outer, h, method, profile, surface, content_id):
    h.route = "native-dismissal"
    import silonative_events
    if surface not in ("continue_watching", "next_up"):
        return sn.invalid(h, "path.surface", "invalid_enum", "expected value to be one of \"continue_watching, next_up\"")
    item = item_of(outer, content_id)
    if not item:
        return sn.problem(h, 404, "not_found", "Item not found")
    st = sn.state(outer)
    mine = st.dismissals.setdefault(profile or sn.PRIMARY, {})
    series = outer.lib.items.get(item.get("series")) if item.get("series") else None
    if method == "DELETE":
        with st.lock:
            for key in (content_id, cid_of(outer, series) if series else None):
                mine.pop((surface, key), None)
        silonative_events.user_state(outer, profile, content_id, "home_dismissal", series_id=cid_of(outer, series) if series else None)
        return h._send(204)
    body = h._body()
    if sn.unknown_body(h, body, {"progress_updated_at", "series_id"}):   # HomeDismissal: additionalProperties false
        return
    if surface == "continue_watching" and not body.get("progress_updated_at"):
        return sn.invalid(h, "body.progress_updated_at", "invalid", "progress_updated_at is required")
    if surface == "next_up" and not body.get("series_id"):
        return sn.invalid(h, "body.series_id", "invalid", "series_id is required")
    now = time.time()
    with st.lock:
        if surface == "next_up":
            mine[("next_up", body["series_id"])] = now
        elif item["kind"] == "episode" and series:   # an episode's dismissal drops its whole show
            mine[("continue_watching", cid_of(outer, series))] = now
        else:
            mine[("continue_watching", content_id)] = now
    silonative_events.user_state(outer, profile, content_id, "home_dismissal", series_id=cid_of(outer, series) if series else None)
    return h._send(204)


# ---------------------------------------------------------------------------------------------------- user data writes

def progress(outer, h, profile):
    """GET /api/v2/progress (listProgress): the profile's resume positions and finished items, newest first."""
    h.route = "native-progress"
    if _unknown(h, "progress"):
        return
    status = h._one("status")
    if status and status not in ("in_progress", "completed"):
        return sn.invalid(h, "query.status", "invalid_enum", "expected value to be one of \"in_progress, completed\"")
    limit = _limit(h)
    if limit is None:
        return sn.invalid(h, "query.limit", "out_of_range", "expected number <= 200")
    lib = outer.lib
    data = store(outer, profile)
    never = datetime.datetime(1970, 1, 1)
    with lib.lock:
        entries = [(k, dict(v)) for k, v in data.items()]
    rows = []
    for item_id, d in entries:
        item = lib.items.get(item_id)
        if not item or item["kind"] not in ("movie", "episode") or not (d.get("played") or d.get("position")):
            continue
        done = bool(d.get("played")) and not d.get("position")   # a rewatch under way is in progress again
        if status == "in_progress" and done or status == "completed" and not done:
            continue
        if h._one("library_id") and item.get("view") != h._one("library_id"):
            continue
        rows.append((d.get("last_played") or never, item, d))
    rows.sort(key=lambda r: (r[0], r[1]["Id"]), reverse=True)
    qhash = _qhash(h, profile, "progress")
    offset = 0
    if h._one("cursor"):
        if cursor_refused(outer, h):
            return
        offset = read_cursor(outer, h._one("cursor"), qhash)
        if offset is None:
            return sn.problem(h, 400, "invalid_cursor")
    page = rows[offset:offset + limit]
    more = offset + limit < len(rows)
    return h._json(200, {"items": [{"media_item_id": cid_of(outer, item), "position_seconds": round((d.get("position") or 0) / 10_000_000, 3),
                                    "duration_seconds": _seconds(outer), "completed": bool(d.get("played")) and not d.get("position"),
                                    "updated_at": _utc(t if t != never else lib.now)} for t, item, d in page],
                         "page": {"has_more": True, "next_cursor": make_cursor(outer, qhash, offset + limit)} if more else {"has_more": False}})


def _parse_time(text):
    import library
    dt = library.Library.parse_date(text)
    return dt


def sync_progress(outer, h, profile):
    """POST /api/v2/sync/progress (syncProgress): up to 100 positions in ms; each answered on its own; the newest write wins."""
    h.route = "native-sync-progress"
    import silonative_events
    body = h._body()
    if sn.unknown_body(h, body, SYNC_BODY):
        return
    rows = body.get("items")
    if not isinstance(rows, list) or not rows:
        return sn.invalid(h, "body.items", "required", "items is required")
    if len(rows) > 100:
        return sn.invalid(h, "body.items", "out_of_range", "at most 100 items")
    for k, row in enumerate(rows):
        if sn.unknown_body(h, row, SYNC_ITEM, "body.items[%d]" % k):
            return
    lib = outer.lib
    results, ok_n = [], 0
    seconds = _seconds(outer)
    for k, row in enumerate(rows):
        cid = str((row or {}).get("media_item_id") or "")
        base = {"index": k, "media_item_id": cid}
        if row.get("client_ref"):
            base["client_ref"] = row["client_ref"]
        item = item_of(outer, cid)
        pos, dur = row.get("position_ms"), row.get("duration_ms")
        fail = None
        if not item:
            fail = (404, "not_found", "Item not found")
        elif item["kind"] not in ("movie", "episode"):
            fail = (422, "validation_failed", "a season or series has no single position")
        elif not isinstance(pos, int) or pos < 0 or not isinstance(dur, int) or dur < 0:
            fail = (422, "validation_failed", "position_ms and duration_ms are whole numbers of 0 or more")
        if fail:
            results.append(dict(base, status="failure", failure={"type": sn.PROBLEMS + fail[1], "title": sn.TITLES.get(fail[1], fail[1]),
                                                                  "status": fail[0], "detail": fail[2]}))
            continue
        when = _parse_time(row.get("updated_at")) if row.get("updated_at") else _now_dt()
        with lib.lock:
            d = _ud_w(outer, profile, item["Id"])
            newer = row.get("force_overwrite") or not d.get("last_played") or when >= d["last_played"]
            if newer:
                full = dur or seconds * 1000
                if pos >= 0.9 * full:
                    d.update(played=True, position=0, play_count=d.get("play_count", 0) + 1)
                else:
                    d["position"] = pos * 10_000
                d["last_played"] = when
        if newer:
            silonative_events.user_state(outer, profile, cid, "progress",
                                         series_id=cid_of(outer, lib.items[item["series"]]) if item.get("series") else None)
        results.append(dict(base, status="success"))
        ok_n += 1
    return h._json(200, {"items": results, "summary": {"total": len(rows), "succeeded": ok_n, "failed": len(rows) - ok_n}})


def clear_position(outer, h, profile, content_id):
    """DELETE /api/v2/progress/{id}/position (clearResumePosition): Remove from Continue Watching. No position is a no-op 204."""
    h.route = "native-clear-position"
    import silonative_events
    item = item_of(outer, content_id)
    if not item:
        return sn.problem(h, 404, "not_found", "Item not found")
    if item["kind"] not in ("movie", "episode"):
        return sn.invalid(h, "path.media_item_id", "invalid", "a season or series has no single resume position")
    lib = outer.lib
    with lib.lock:
        d = store(outer, profile).get(item["Id"])
        had = bool(d and d.get("position"))
        if had:
            d["position"] = 0
            d["last_played"] = _now_dt()
    if had:
        silonative_events.user_state(outer, profile, content_id, "progress",
                                     series_id=cid_of(outer, lib.items[item["series"]]) if item.get("series") else None)
    return h._send(204)


def favorite(outer, h, method, profile, content_id):
    h.route = "native-favorite"
    import silonative_events
    item = item_of(outer, content_id)
    if not item:
        return sn.problem(h, 404, "not_found", "Item not found")
    on = method == "PUT"
    with outer.lib.lock:
        d = _ud_w(outer, profile, item["Id"])
        changed = bool(d.get("favorite")) != on
        d["favorite"] = on
    if changed:   # a retry changes no row and sends nothing
        silonative_events.user_state(outer, profile, content_id, "favorite", is_favorite=on)
    return h._send(204)


def watched(outer, h, method, profile, content_id):
    """POST/DELETE /api/v2/watched/{id}: a film, episode, season or series (the last two expand to their episodes)."""
    h.route = "native-watched"
    import silonative_events
    item = item_of(outer, content_id)
    if not item:
        return sn.problem(h, 404, "not_found", "Item not found")
    lib = outer.lib
    played = method == "POST"
    targets = [item] if item["kind"] in ("movie", "episode") else lib.descendants(item["Id"])
    now = _now_dt()
    with lib.lock:
        for t in targets:
            if t["kind"] not in ("movie", "episode"):
                continue
            d = _ud_w(outer, profile, t["Id"])
            d.update(played=played, position=0, last_played=now if played else d.get("last_played"),
                     play_count=d.get("play_count", 0) + 1 if played else d.get("play_count", 0))
    series = lib.items.get(item.get("series")) if item.get("series") else (item if item["kind"] == "series" else None)
    silonative_events.user_state(outer, profile, content_id, "watched", series_id=cid_of(outer, series) if series and series is not item else None,
                                 played=played)
    return h._send(204)


# ---------------------------------------------------------------------------------------------------- routing

def route(outer, h, method, route_, uid, sid):
    """The catalog, pages, Home and user-data routes. True when answered (a refusal included)."""
    lib = outer.lib
    r = route_
    if not (r == "/catalog" or r == "/watchlist" or r == "/requests/status" or r.startswith(("/catalog/", "/collections", "/home/", "/progress", "/sync/", "/favorites/", "/watched/",
                                                                  "/watchlist/"))):
        return False
    profile = sn.viewer(outer, h, sid)
    if profile is None:
        return True
    if r == "/requests/status" and method == "GET":   # 1.12 (Silo extras, B6): whether titles by TMDb id are kept
        import silonative_watchlist
        silonative_watchlist.status(outer, h)
        return True
    if r == "/watchlist" or r.startswith("/watchlist/"):   # 1.12 (Silo extras, B6)
        import silonative_watchlist
        if not silonative_watchlist.route(outer, h, method, r, profile):
            sn.problem(h, 404, "not_found", "Not found")
        return True
    if r == "/catalog" and method == "GET":
        catalog(outer, h, profile)
        return True
    if r == "/catalog/filters" and method == "GET":
        filters(outer, h, profile)
        return True
    if r == "/catalog/search/capabilities" and method == "GET":
        if not _unknown(h, "none"):
            search_capabilities(outer, h)
        return True
    m = re.fullmatch(r"/catalog/items/([^/]+)(/versions|/episodes|/collections)?", r)
    if m and method == "GET":
        item = item_of(outer, m.group(1))
        if item and not sn.allowed(outer, profile, item):   # 1.12 (B6, age limits): hidden from this profile
            item = None
        sub = m.group(2) or ""
        h.route = "native-item" + sub.replace("/", "-")
        if _unknown(h, "item_collections" if sub == "/collections" else "item"):
            return True
        if not item:
            sn.problem(h, 404, "not_found", "Item not found")
            return True
        w = sizes(h, "list" if sub else "detail")
        if w is None:
            sn.invalid(h, "query.image_size", "invalid_enum", "expected value to be one of \"small, medium, large, original\"")
            return True
        if sub == "":
            h._json(200, detail(outer, item, profile, h))
        elif sub == "/versions":
            h._json(200, {"items": [version(outer, item)] if item["kind"] in ("movie", "episode") else []})
        elif sub == "/episodes":
            if item["kind"] != "season":   # the QA server: a series', film's or episode's id is 404
                sn.problem(h, 404, "not_found", "Item not found")
            else:
                h._json(200, {"items": [episode_dto(outer, profile, lib.items[e], w) for e in lib.children.get(item["Id"], [])]})
        else:
            if item["kind"] not in ("movie", "series"):
                sn.problem(h, 404, "not_found", "Item not found")
            else:
                item_collections(outer, h, profile, item)
        return True
    m = re.fullmatch(r"/catalog/series/([^/]+)/seasons(?:/(\d+)(/episodes)?)?", r)
    if m and method == "GET":
        h.route = "native-seasons" if not m.group(2) else "native-season-episodes"
        if _unknown(h, "seasons"):
            return True
        series = item_of(outer, m.group(1))
        w = sizes(h, "list")
        if not series or series["kind"] != "series" or not sn.allowed(outer, profile, series):   # 1.12 (B6, age limits)
            sn.problem(h, 404, "not_found", "Item not found")
            return True
        if w is None:
            sn.invalid(h, "query.image_size", "invalid_enum", "expected value to be one of \"small, medium, large, original\"")
            return True
        seasons = [lib.items[s] for s in lib.children.get(series["Id"], [])]
        if not m.group(2):
            h._json(200, {"items": [season_dto(outer, profile, s, w) for s in seasons]})
            return True
        season = next((s for s in seasons if s["index"] == int(m.group(2))), None)
        if not season:
            sn.problem(h, 404, "not_found", "Season not found")
        elif m.group(3):
            h._json(200, {"items": [episode_dto(outer, profile, lib.items[e], w) for e in lib.children.get(season["Id"], [])]})
        else:
            h._json(200, season_dto(outer, profile, season, w))
        return True
    if r == "/catalog/people" and method == "GET":   # listPeople (S2's find: the QA server has it)
        people(outer, h)
        return True
    m = re.fullmatch(r"/catalog/people/([^/]+)", r)
    if m and method == "GET":
        person(outer, h, m.group(1))
        return True
    if r.startswith("/collections"):   # 1.12 (silo, B5): the collection writes (silonative_collections)
        import silonative_collections
        if silonative_collections.route(outer, h, method, r):
            return True
    if r == "/collections" and method == "GET":
        collections(outer, h, profile)
        return True
    if r == "/collections/server" and method == "GET":   # 1.12 (the bug hunt's m8)
        server_collections(outer, h, profile)
        return True
    m = re.fullmatch(r"/collections/([^/]+)/items", r)
    if m and method == "GET":
        collection_items(outer, h, profile, urllib.parse.unquote(m.group(1)))
        return True
    if r == "/home/sections" and method == "GET":
        home(outer, h, profile)
        return True
    m = re.fullmatch(r"/home/sections/([^/]+)/items", r)
    if m and method == "GET":
        home(outer, h, profile, m.group(1))
        return True
    m = re.fullmatch(r"/home/dismissals/([^/]+)/([^/]+)", r)
    if m and method in ("PUT", "DELETE"):
        dismissal(outer, h, method, profile, m.group(1), urllib.parse.unquote(m.group(2)))
        return True
    if r == "/progress" and method == "GET":
        progress(outer, h, profile)
        return True
    if r == "/sync/progress" and method == "POST":
        sync_progress(outer, h, profile)
        return True
    m = re.fullmatch(r"/progress/([^/]+)/position", r)
    if m and method == "DELETE":
        clear_position(outer, h, profile, urllib.parse.unquote(m.group(1)))
        return True
    m = re.fullmatch(r"/favorites/([^/]+)", r)
    if m and method in ("PUT", "DELETE"):
        favorite(outer, h, method, profile, urllib.parse.unquote(m.group(1)))
        return True
    m = re.fullmatch(r"/watched/([^/]+)", r)
    if m and method in ("POST", "DELETE"):
        watched(outer, h, method, profile, urllib.parse.unquote(m.group(1)))
        return True
    return False
