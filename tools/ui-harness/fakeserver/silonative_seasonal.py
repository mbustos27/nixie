"""Nixie 1.12 (silo, B7): Silo's Seasonal Picks on the silo-native profile, shaped by the OpenAPI and as the local Silo QA server
answered (2026-12-04, GETs only):

- GET /api/v2/sections/seasonal-themes (listSeasonalThemes, profile_scoped): the holidays a Seasonal Picks row can follow, in calendar
  order, each with its default window (MM-DD) and its vibes (the first is the default; each a public MDBList list with its row title);
- GET /api/v2/profile/sections/settings: the profile's Home rows with their types and configs; one is the server's Seasonal Picks row
  (section_type seasonal_themed, SECTION_SEASONAL);
- GET /api/v2/home/sections/SECTION_SEASONAL/items (silonative_items.section): the row's cards for the holiday in season, titled with
  its vibe's title and the key home.section.seasonal.<theme>.<vibe> (Silo's docs/architecture/seasonal-picks.md); out of season, no
  cards, "Seasonal Picks" and home.section.seasonalPicks (the QA server's answer). Silo drops an empty seasonal row from
  /home/sections; this fake keeps that list as it was (three rows), so the row is read by its id, as Nixie does.

SILO_DEFAULTS' native_seasonal: date (Silo's windows on today's date, UTC, 12 hours' grace after the last day) | off (the holidays
route answers 404, as a Silo that has none) | none (out of season) | a theme key ("christmas", "thanksgiving", "halloween", "new_year")
| untitled:<theme> (in season under a title an administrator typed: no title_key). The cards: the titles whose generated keywords
name the holiday, then every ninth film, up to the row's limit, as Silo fills a short list from its recommendations.
"""
import datetime

import silonative as sn

SECTION_SEASONAL = "910000000000000009"

# (key, name, when, start, end, [(vibe key, vibe title)]): the QA server's catalog, abridged (each theme's first vibes)
THEMES = [
    ("valentines", "Valentine's Day", "Feb 7–14", "02-07", "02-14", [("romcoms", "Valentine's Rom-Coms")]),
    ("easter", "Easter", "Palm Sunday to Easter Monday", None, None, [("family", "Easter Movies")]),
    ("halloween", "Halloween", "October", "10-01", "10-31", [("favorites", "Halloween Favorites"), ("family", "Family Halloween")]),
    ("thanksgiving", "Thanksgiving", "Nov 22–30", "11-22", "11-30", [("favorites", "Thanksgiving Movies"), ("feel_good", "Feel-Good Favorites")]),
    ("christmas", "Christmas", "December", "12-01", "12-31", [("favorites", "Christmas Favorites"), ("family", "Family Christmas")]),
    ("new_year", "New Year's Eve", "Dec 31–Jan 1", "12-31", "01-01", [("party", "New Year's Party")]),
]
# the order Silo picks the theme in season by (short holidays first, then month-long ones)
PICK_ORDER = ["valentines", "new_year", "thanksgiving", "easter", "halloween", "christmas"]
WORDS = {"christmas": ("christmas", "santa claus"), "thanksgiving": ("thanksgiving",), "halloween": ("halloween",), "new_year": ("new year",)}


def themes(outer, h):
    """GET /sections/seasonal-themes."""
    h.route = "native-seasonal-themes"
    if outer.silo.get("native_seasonal", "date") == "off":
        return sn.problem(h, 404, "not_found", "Not found")
    out = []
    for key, name, when, start, end, vibes in THEMES:
        theme = {"key": key, "name": name, "when": when, "dates_editable": True,
                 "vibes": [{"key": v, "name": t, "title": t, "description": "", "list_url": "https://mdblist.com/lists/example/%s-%s" % (key, v)}
                           for v, t in vibes]}
        if start:
            theme.update(start=start, end=end)
        out.append(theme)
    return h._json(200, {"themes": out, "max_custom_holidays": 12})


def settings(outer, h, profile):
    """GET /profile/sections/settings: the profile's Home rows (the server's layout: no override saved)."""
    import silonative_items as items
    h.route = "native-section-settings"
    rows = [(items.SECTION_CW, "continue_watching", "Continue Watching", {"continue_type": "watching"}),
            (items.SECTION_MOVIES, "recently_added", "Recently Added Movies", {"media_scope": "movie"}),
            (items.SECTION_TV, "recently_added", "Recently Added TV", {"media_scope": "series"}),
            (SECTION_SEASONAL, "seasonal_themed", "Seasonal Picks", {"enabled_themes": [t[0] for t in THEMES]})]
    return h._json(200, {"items": [{"id": sid, "section_type": kind, "title": title, "default_title": title, "featured": False, "item_limit": 100,
                                    "hidden": False, "is_custom": False, "customized": False, "position": n, "config": config}
                                   for n, (sid, kind, title, config) in enumerate(rows)]})


def in_season(outer, now=None):
    """(theme key, typed title or None) of the row now, or (None, None) out of season."""
    mode = str(outer.silo.get("native_seasonal", "date"))
    if mode in ("off", "none"):
        return None, None
    if mode.startswith("untitled:"):
        return mode.split(":", 1)[1], "Holiday Picks"
    if mode != "date":
        return mode, None
    now = now or datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(hours=12)   # Silo's 12 hours' grace
    today = now.strftime("%m-%d")
    for key in PICK_ORDER:
        start, end = next((t[3], t[4]) for t in THEMES if t[0] == key)
        if start and (start <= today <= end if start <= end else (today >= start or today <= end)):
            return key, None
    return None, None


def section(outer, profile, w, limit):
    """The Seasonal Picks row's cards and title (silonative_items.section's SECTION_SEASONAL)."""
    import silonative_items as items
    theme, typed = in_season(outer)
    out = {"id": SECTION_SEASONAL, "section_type": "seasonal_themed"}
    if theme is None:
        out.update(title="Seasonal Picks", title_key="home.section.seasonalPicks")
        return out, [], 0
    vibe_key, vibe_title = next(t[5][0] for t in THEMES if t[0] == theme)
    if typed:
        out["title"] = typed
    else:
        out.update(title=vibe_title, title_key="home.section.seasonal.%s.%s" % (theme, vibe_key))
    lib = outer.lib
    titles = sn._titles(outer)   # first: a library of another size drops what the cache made of the last one
    with sn._lock:
        picks = outer.native_cache.get("seasonal:" + theme)
    if picks is None:
        words = WORDS.get(theme, ())
        named = [i for i in titles if any(k in words for k in sn._facts(outer, lib.items[i])["keywords"])]
        films = sorted(i for i in titles if lib.items[i]["kind"] == "movie")
        picks = list(dict.fromkeys(named + films[PICK_ORDER.index(theme) % 9::9]))[:100]
        with sn._lock:
            outer.native_cache["seasonal:" + theme] = picks
    limit_ok = sn.allows(outer, profile)   # 1.12 (B6, age limits): what the profile's ceiling hides isn't picked
    if limit_ok:
        picks = [i for i in picks if limit_ok(lib.items[i])]
    cards = [items.card(outer, lib.items[i], profile, "home", widths=w) for i in picks[:limit]]
    return out, cards, len(picks)
