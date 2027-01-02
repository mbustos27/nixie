"""The fake server's library: generated once from a seed (the same names, ids and artwork every run), the user's
watch state, and the queries FluentFin and the backend make (Jellyfin's DTO shapes).

Views: Movies (movies), Shows (tvshows), Documentaries (movies), Anime (tvshows). Every playable item streams the
same test video, so its runtime is that video's. A few items are fixed "showcase" ones the harness navigates to;
their names sort first in their library, so they are on the first page.
"""

import os
import datetime
import hashlib
import random
import threading
import uuid

import search as search_mod   # 1.5 search
import showcase as showcase_mod   # repo polish: the screenshots' curated library (FAKESERVER_SHOWCASE)
import smartdata   # 1.6 collections

TICKS = 10_000_000

ADJECTIVES = ["Silent", "Crimson", "Hidden", "Last", "Broken", "Golden", "Distant", "Frozen", "Burning", "Quiet",
              "Hollow", "Restless", "Electric", "Painted", "Forgotten", "Velvet", "Iron", "Midnight", "Lonely", "Wild",
              "Paper", "Glass", "Northern", "Sleeping", "Wandering", "Bright", "Secret", "Endless", "Falling", "Copper"]
NOUNS = ["Harbor", "Garden", "Signal", "Winter", "River", "Kingdom", "Machine", "Lighthouse", "Orchard", "Station",
         "Mirror", "Frontier", "Archive", "Comet", "Valley", "Promise", "Carnival", "Engine", "Canyon", "Island",
         "Letter", "Empire", "Shadow", "Horizon", "Theory", "Circus", "Tide", "Forest", "Bridge", "Crown"]
PLACES = ["Avalon", "Port Ellery", "Northgate", "Saltmarsh", "Cedar Falls", "Ravenmoor", "Kestrel Bay", "Old Mill",
          "Lowtown", "Brightwater", "Ashford", "Marrow Hill"]
FIRST = ["Ada", "Ben", "Clara", "Dev", "Elena", "Felix", "Grace", "Hugo", "Iris", "Jonah", "Kira", "Leo", "Maya",
         "Nico", "Olive", "Pavel", "Quinn", "Rosa", "Sami", "Tess", "Umar", "Vera", "Wes", "Yara", "Zane"]
LAST = ["Abbott", "Brandt", "Castillo", "Dorsey", "Ellison", "Fujita", "Garrow", "Hale", "Ibarra", "Jensen",
        "Kowalski", "Lindqvist", "Moreau", "Nakamura", "Okafor", "Petrov", "Quill", "Rasmussen", "Sato", "Thorne",
        "Ueda", "Varga", "Whitlock", "Xu", "Yilmaz", "Zielinski"]
GENRES = ["Action", "Adventure", "Animation", "Comedy", "Crime", "Drama", "Family", "Fantasy", "History", "Horror",
          "Mystery", "Romance", "Science Fiction", "Thriller", "War", "Western"]
DOC_GENRES = ["Documentary", "History", "Nature", "Science", "Music", "Sport"]
TAGS = ["based on novel", "time travel", "heist", "coming of age", "road trip", "found family", "space",
        "small town", "revenge", "dystopia", "friendship", "survival"]
MOVIE_RATINGS = ["G", "PG", "PG-13", "R", "NR"]
# Nixie 1.9 (stream text): the first sentence of a show's summary, so the categories' summary word lists (micro-genres.json's
# textAny: "office", "best friends", "hospital"...) have something to match; a show's own by a hash of its id (no draw of the
# fixture's random source, so every other value stays as it was), about a third with none of them
SHOW_THEMES = [
    "An office manager and his co-workers try to keep a struggling paper company afloat.",
    "Four best friends share an apartment, a coffee shop and too much of each other's lives.",
    "Two parents and their three kids outgrow a tiny house, and each other.",
    "A first-year teacher takes on the toughest class at a high school.",
    "Surgeons and nurses at a city hospital face long nights and harder choices.",
    "Detectives in a big-city precinct chase a killer through the homicide files.",
    "The crew of a starship explores the far reaches of space.",
    "Lawyers at a downtown law firm take a case that could ruin them.",
    "In a small town, the sheriff learns that everyone has a secret.",
    "After the outbreak, a band of survivors holds off the zombies.",
    "A time machine sends a teenager back in time to save her family.",
    "Aliens land outside a farming village, and nobody believes the one who saw them.",
    "A mafia family runs its empire from the back of a quiet restaurant.",
]
TV_RATINGS = ["TV-Y7", "TV-PG", "TV-14", "TV-MA"]
STUDIOS = ["Northlight Pictures", "Blue Kite Films", "Harborview Studios", "Paper Moon", "Ironwood Media",
           "Studio Kestrel", "Lantern House", "Seventh Wave"]

VIEWS = [  # name, collection type, how many top-level items
    ("Movies", "movies", 320),
    ("Shows", "tvshows", 72),
    ("Documentaries", "movies", 48),
    ("Anime", "tvshows", 28),
]

# Nixie 1.3.1: the showcase movie's (fake) YouTube trailer id
TRAILER_ID = "hArNeSs0001"

SHOWCASE = {"movie": "A Quiet Harbor", "series": "A Signal in Winter", "anime": "A Comet Over Avalon",
            "documentary": "A Field Guide to Rivers"}


def _id(*parts):
    return hashlib.md5(("ffh:" + ":".join(str(p) for p in parts)).encode("utf-8")).hexdigest()


def _critic(item_id, drawn):
    """1.7.3 fix round (BH-173-m3): the critics' rating a film keeps. The servers Nixie meets keep few or none (the one the
    owner uses, the QA throwaway), and every film having one hid Acclaimed's backing check from every harness run: two films
    in five have none (by their id, so the seed's draws, and every other name and number, stay as they were), and with
    FAKESERVER_PLAIN=1 none has one (the throwaway's shape: Acclaimed by the rating alone). Tags are 0 to 3 a title already."""
    import os
    if os.environ.get("FAKESERVER_PLAIN") or int(hashlib.sha1(item_id.encode()).hexdigest(), 16) % 5 < 2:
        return None
    return drawn


def _tag(item_id, kind):
    # Nixie 1.4.0: an image's tag (its kind is capitalised: Primary, Backdrop, Chapter3) changes with the flat art
    # (imagegen.ART), so a client asks for the new picture; "etag" and "src" never do
    if kind[:1].isupper():
        import imagegen
        kind += imagegen.art_key()
    return hashlib.md5(("tag:%s:%s" % (item_id, kind)).encode()).hexdigest()


def norm_id(value):
    """An id as the server keeps it: 32 lower-case hex digits, from N or D format."""
    return (value or "").replace("-", "").lower()


def iso(dt):
    return dt.strftime("%Y-%m-%dT%H:%M:%S.0000000Z")


class Library:
    def __init__(self, server_id, user_id, runtime_ticks, seed=20261115, now=None):
        self.server_id = server_id
        self.user_id = user_id
        self.runtime = runtime_ticks
        #: how long the end credits (the Outro segment) run, to the end; POST /__harness/segments changes it
        self.outro_seconds = 40
        #: Nixie 1.26.1: a scene of that many seconds after the credits, which end before it (the same POST's outro_after)
        self.outro_after = 0
        #: Nixie 1.26.1: a play stopped under this share of the title loses its place, as on Jellyfin (0: off; POST /__harness/resume)
        self.min_resume_pct = 0
        #: Nixie 1.4.0: the showcase movie's trailer link instead of the harness's YouTube id (POST /__harness/trailer {"url"})
        self.trailer_url = None
        #: Nixie 1.10 (B11): the showcase movie lists no trailer either (POST /__harness/trailer {"none": true}): the app's
        #: Trailer button then asks TMDb (the outside fake) by the movie's Tmdb id
        self.trailer_none = False
        self.now = now or datetime.datetime(2026, 11, 14, 20, 0, 0)
        self.lock = threading.RLock()
        self.items = {}          # id -> item dict
        self.children = {}       # id -> [child ids] in order
        self.views = []          # view ids
        self.people = {}         # id -> person item
        self.loose = []          # 1.5.1 fixes (BH-150-m7): searchable items in no library view (FAKESERVER_SEARCH=sunny)
        self.user = {}           # item id -> user data dict (played, position, favorite, play_count, last_played)
        self.rng = random.Random(seed)
        self._names = set()
        # 1.5 search: how /Items?searchTerm=, /Search/Hints and /Persons match (search.py): Jellyfin 12.4's built-in
        # provider, or "loose" (any word, as a search plugin may answer; FAKESERVER_SEARCH_MODE)
        import os
        self.search = search_mod.Search(os.environ.get("FAKESERVER_SEARCH_MODE", "stock"))
        # the optional fixtures the generated library may add (_build): off here, so the curated showcase library, which adds
        # none of them, still answers GET /__harness/fixture
        self.long_episode = self.overlap = self.whats_new = None
        self._build()

    # ---------------------------------------------------------------- generation
    def _name(self, kind):
        rng = self.rng
        for _ in range(1000):
            pattern = rng.randrange(6)
            a, n, n2, p = rng.choice(ADJECTIVES), rng.choice(NOUNS), rng.choice(NOUNS), rng.choice(PLACES)
            name = ["The %s %s" % (a, n), "%s of %s" % (n, p), "%s %ss" % (a, n), "Return to %s" % p,
                    "The %s and the %s" % (n, n2), "%s %s" % (a, p)][pattern]
            if kind == "documentary":
                name = rng.choice(["Inside the %s", "The Story of the %s", "Life on the %s", "Chasing the %s"]) % n + \
                    (" (Part %d)" % rng.randint(2, 3) if rng.random() < 0.1 else "")
            if name not in self._names and not name.startswith("A "):
                self._names.add(name)
                return name
        raise RuntimeError("ran out of names")

    def _overview(self, name, kind):
        rng = self.rng
        who = "%s %s" % (rng.choice(FIRST), rng.choice(LAST))
        what = rng.choice(["a missing map", "an old promise", "a stolen engine", "a letter never sent",
                           "the last ferry", "a broken treaty", "a voice on the radio", "a forgotten song"])
        where = rng.choice(PLACES)
        if kind == "documentary":
            return "A close look at %s, filmed over four seasons around %s." % (name.lower(), where)
        return ("When %s finds %s in %s, a quiet life turns into a race against time. %s follows the people who "
                "cannot let it go, and what it costs them." % (who, what, where, name))

    def _person(self):
        rng = self.rng
        name = "%s %s" % (rng.choice(FIRST), rng.choice(LAST))
        pid = _id("person", name)
        if pid not in self.people:
            self.people[pid] = {"Id": pid, "Name": name, "Type": "Person", "kind": "person", "created": self.now,
                                "parent": None, "view": None}
            self.items[pid] = self.people[pid]
        return self.people[pid]

    def _common(self, item_id, kind, name, parent, view, created, year, genres, rating):
        rng = self.rng
        cast = []
        for i in range(rng.randint(4, 9)):
            person = self._person()
            cast.append({"Name": person["Name"], "Id": person["Id"], "Role": "%s %s" % (rng.choice(FIRST), rng.choice(LAST)),
                         "Type": "Actor" if i < 6 else rng.choice(["Director", "Writer", "Producer"]),
                         "PrimaryImageTag": _tag(person["Id"], "Primary")})
        return {"Id": item_id, "kind": kind, "Name": name, "parent": parent, "view": view, "created": created,
                "year": year, "premiere": datetime.datetime(year, rng.randint(1, 12), rng.randint(1, 28)),
                "genres": genres, "tags": rng.sample(TAGS, rng.randint(0, 3)), "rating": rating,
                "community": round(rng.uniform(4.8, 9.1), 1), "critic": _critic(item_id, rng.randint(28, 99)),
                "people": cast, "studios": rng.sample(STUDIOS, rng.randint(1, 2)),
                "overview": self._overview(name, kind), "tagline": rng.choice(
                    ["Some doors stay open.", "Nothing stays buried.", "Every road ends somewhere.",
                     "The tide always returns.", "Listen closely.", ""])}

    def rename_views(self, renames):
        """The harness renames libraries (POST /__harness/libraries): the ids of the views renamed."""
        changed = []
        for vid in self.views:
            new = renames.get(self.items[vid]["Name"])
            if new:
                self.items[vid]["Name"] = str(new)
                changed.append(vid)
        return changed

    def add_views(self, names):
        """The harness adds empty libraries of movies (POST /__harness/libraries): their ids."""
        added = []
        for name in names:
            vid = _id("view", name)
            if vid in self.items:
                continue
            self.items[vid] = {"Id": vid, "kind": "view", "Name": name, "collection": "movies", "parent": None,
                               "view": vid, "created": self.now}
            self.views.append(vid)
            self.children[vid] = []
            added.append(vid)
        return added

    # Nixie 1.8.1 (BH-175-q4) -----------------------------------------------------------------------------------------------
    @staticmethod
    def saved_at(item):
        """When the server last saved an item (Jellyfin's DateLastSaved): a harness change's time ("saved"), else when it was
        added ("created")."""
        return item.get("saved") or item["created"]

    @staticmethod
    def parse_date(value):
        """An ISO 8601 time as the SDK sends it ("2026-11-24T08:00:00.0000000+00:00", "...Z"; a "+" read as a space by the
        query's decoding), as a naive UTC datetime (the fixture's own); None when there is none or it can't be read."""
        text = (value or "").strip()
        if not text:
            return None
        if len(text) > 6 and text[-6] == " " and text[-3] == ":":
            text = text[:-6] + "+" + text[-5:]
        try:
            dt = datetime.datetime.fromisoformat(text.replace("Z", "+00:00"))
        except ValueError:
            return None
        return dt.astimezone(datetime.timezone.utc).replace(tzinfo=None) if dt.tzinfo is not None else dt

    def add_titles(self, titles):
        """The harness adds films (POST /__harness/titles {"add": [{"name", "library"}]}), saved now, as a scan would; a
        library not there is made, a mixed one (no CollectionType: the index skips it) with "collection": null. Their ids."""
        added = []
        now = _utcnow()
        for t in titles:
            name, view_name = str(t.get("name") or ""), str(t.get("library") or "Movies")
            if not name:
                continue
            vid = _id("view", view_name)
            if vid not in self.items:
                self.items[vid] = {"Id": vid, "kind": "view", "Name": view_name, "collection": t.get("collection", "movies"),
                                   "parent": None, "view": vid, "created": now}
                self.views.append(vid)
                self.children[vid] = []
            mid = _id("movie", view_name, name)
            if mid in self.items:
                continue
            saved, self.rng = self.rng, random.Random(sum(map(ord, name)))
            try:
                item = self._common(mid, "movie", name, vid, vid, now, 2026, ["Drama"], "PG-13")
            finally:
                self.rng = saved
            item.update(showcase=None, saved=now)
            self.items[mid] = item
            self.children[vid].append(mid)
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
            added.append(mid)
        return added

    def change_seasons(self, series_id, add=(), remove=()):
        """The harness adds seasons to a show and takes them away by number (POST /__harness/seasons {"series": id, "add": [0],
        "remove": [0]}), as a scan does (Nixie 1.23.7: a refresh that finds one more season). An added season has no episodes
        (nothing to play or count); season 0 is "Specials", listed first as Jellyfin lists it. The ids added and removed."""
        series = self.get(series_id)
        if not series or series["kind"] != "series":
            return None
        sid, added, removed = series["Id"], [], []
        for number in remove:
            season_id = _id("season", sid, int(number))
            if season_id in self.items and season_id in self.children.get(sid, []):
                for did in [d["Id"] for d in self.descendants(season_id)] + [season_id]:
                    self.items.pop(did, None)
                    self.children.pop(did, None)
                self.children[sid].remove(season_id)
                removed.append(season_id)
        for number in add:
            number = int(number)
            season_id = _id("season", sid, number)
            if season_id in self.items:
                continue
            self.items[season_id] = {"Id": season_id, "kind": "season", "Name": "Season %d" % number if number else "Specials",
                                     "parent": sid, "view": series["view"], "series": sid, "index": number, "created": _utcnow(),
                                     "year": series["year"], "premiere": datetime.datetime(series["year"], 9, 1), "overview": "",
                                     "genres": [], "tags": [], "rating": series["rating"], "people": [], "studios": []}
            self.children[season_id] = []
            self.children[sid].append(season_id)
            added.append(season_id)
        self.children[sid].sort(key=lambda i: self.items[i]["index"])
        return added, removed

    def remove_titles(self, names):
        """The harness removes films and shows by name (POST /__harness/titles {"remove": ["name"]}): their ids."""
        wanted = {str(n) for n in names}
        gone = [i for i, item in self.items.items() if item["kind"] in ("movie", "series") and item["Name"] in wanted]
        for iid in gone:
            under = [d["Id"] for d in self.descendants(iid)]
            for kids in self.children.values():
                if iid in kids:
                    kids.remove(iid)
            for did in under + [iid]:
                self.items.pop(did, None)
                self.children.pop(did, None)
        return gone
    # end 1.8.1

    def _build(self):
        # repo polish: FAKESERVER_SHOWCASE=<manifest> builds the curated screenshot library (showcase.py) instead of the
        # generated one; off by default, so every other run's fixture is unchanged
        import os
        manifest = showcase_mod.path_from(os.environ.get("FAKESERVER_SHOWCASE"))
        if manifest:
            showcase_mod.build(self, showcase_mod.load(manifest), _id, _tag)
            return
        rng = self.rng
        start = self.now - datetime.timedelta(days=3 * 365)
        span = (self.now - start).total_seconds()
        for view_name, ctype, count in VIEWS:
            vid = _id("view", view_name)
            self.items[vid] = {"Id": vid, "kind": "view", "Name": view_name, "collection": ctype, "parent": None,
                               "view": vid, "created": start}
            self.views.append(vid)
            self.children[vid] = []
            doc = view_name == "Documentaries"
            for n in range(count):
                showcase = None
                if n == 0:
                    showcase = {"Movies": "movie", "Shows": "series", "Anime": "anime",
                                "Documentaries": "documentary"}[view_name]
                name = SHOWCASE[showcase] if showcase else self._name("documentary" if doc else ctype)
                created = start + datetime.timedelta(seconds=rng.uniform(0, span))
                if showcase:
                    created = self.now - datetime.timedelta(days=2 + len(self.views))
                year = rng.randint(1978, 2026)
                if ctype == "movies":
                    mid = _id("movie", view_name, name)
                    genres = rng.sample(DOC_GENRES if doc else GENRES, rng.randint(1, 3))
                    if doc and "Documentary" not in genres:
                        genres.insert(0, "Documentary")
                    item = self._common(mid, "movie", name, vid, vid, created, year, genres, rng.choice(MOVIE_RATINGS))
                    item["showcase"] = showcase
                    self.items[mid] = item
                    self.children[vid].append(mid)
                else:
                    self._series(vid, view_name, name, created, year, showcase)
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
        self._seed_user_data()
        # UXCAP (the library and collections review's captures): env switches for the library/collections UX capture; off by default, and generated
        # after everything else with their own random sources, so the default fixture is unchanged
        import os
        # 1.6 topbar: FAKESERVER_VIEWS=<n> lists only the first n of the four default libraries (1 to 4; their items stay, so
        # the showcase fixture holds), and FAKESERVER_HUB_VIEWS=1 puts three "[HUB] …" hub libraries first in the server's
        # order, as the owner's server does (the top bar's default favourites must not be them)
        shown = self.int_of(os.environ.get("FAKESERVER_VIEWS"), 0)
        if 0 < shown < len(self.views):
            del self.views[shown:]
        if os.environ.get("FAKESERVER_HUB_VIEWS"):
            self._hub_views()
        # end 1.6 topbar
        if os.environ.get("FAKESERVER_COLLECTIONS"):
            self._collections()
        big = self.int_of(os.environ.get("FAKESERVER_BIG_LIBRARY"), 0)
        if big > 0:
            self._big_library(big)
        # 1.4.0 topbar: FAKESERVER_EXTRA_VIEWS=<n> adds n small movie libraries (the top bar's fold with 9 views)
        extra = self.int_of(os.environ.get("FAKESERVER_EXTRA_VIEWS"), 0)
        for name in self.EXTRA_VIEW_NAMES[:max(0, extra)]:
            self._small_library(name, 8)
        # season speed: FAKESERVER_BIG_SERIES=<seasons>x<episodes> (or <seasons>, 20 episodes each) adds a second showcase
        # series to Shows, BIG_SERIES_NAME, for switching between many long seasons (tools\ui-harness\offscreen\
        # then-season-switch.ps1); "A Signal in Winter" stays the first card and the showcase
        big_series = self.big_series_size(os.environ.get("FAKESERVER_BIG_SERIES"))
        if big_series:
            self._big_series(*big_series)
        # 1.5 search: FAKESERVER_SEARCH=sunny adds the search titles (a show and its near-misses, a person)
        if os.environ.get("FAKESERVER_SEARCH") == "sunny":
            self._search_fixture()
        # 1.6 collections: TmdbCollection ids, countries, recurring directors, a show left a while ago, and (with
        # FAKESERVER_COLLECTIONS) the admin's box set with its franchise's Tmdb id (smartdata.py)
        smartdata.apply(self, _id("view", "Movies"))
        # Nixie 1.9 (stream text): FAKESERVER_BIG_SHOWS=<n> adds a big shows library after smartdata's picks ("Shows Archive"), summaries and all (the rest as it was)
        big_shows = self.int_of(os.environ.get("FAKESERVER_BIG_SHOWS"), 0)
        if big_shows > 0:
            self._big_shows(big_shows)
        # Nixie 1.7.5 (the basics gate, g3): FAKESERVER_REAL_SHAPE=1 adds the real-shaped titles (seasons of 13 and 24
        # episodes, long titles and names, a cast of 48, a person in 40 films, a box set of 40); after everything else,
        # with random sources of its own, so the rest of the fixture is unchanged
        if os.environ.get("FAKESERVER_REAL_SHAPE"):
            self._real_shape()
        # Nixie 1.23.1 (the Up next pass): FAKESERVER_LONG_EPISODE=1 gives the showcase series' S1 E6 a name that runs past two lines
        # of a board (the player's Up next names it near the end of S1 E5); the fixture's "long_episode" says which. Nothing else changes.
        self.long_episode = self._long_episode() if os.environ.get("FAKESERVER_LONG_EPISODE") else None
        # The 1.23.6 overlap hunt: FAKESERVER_OVERLAP=1 adds the titles that show text over pictures and cut text (_overlap); last, with
        # random sources of its own, so the rest of the fixture is unchanged
        self.overlap = self._overlap() if os.environ.get("FAKESERVER_OVERLAP") else None
        # Nixie 1.21 (what's new): FAKESERVER_WHATSNEW=1 dates a few titles around today, for the calendar (_whats_new)
        self.whats_new = self._whats_new() if os.environ.get("FAKESERVER_WHATSNEW") else None

    LONG_EPISODE_NAME = ("The Night the Harbor Lights Went Out and Nobody on the Northern Shore Could Say for Certain Whether "
                         "the Lighthouse Keeper's Unreasonably Long Letter Had Ever Reached the Mainland at All")

    # The overlap hunt's titles (FAKESERVER_OVERLAP=1). Every generated film and show has a logo and a backdrop, so no page ever drew a
    # long title in words, and none was without a picture. Names start with "A R", "A S", "A T": the first page of their library.
    OVERLAP_FILM = "A Remarkably Long Road Back to the Northern Lighthouse at Kestrel Bay"
    OVERLAP_TAGLINE = ("Some roads are longer on the way home than they ever were on the way out, and the people who wait at the end of "
                       "them have been counting every single mile, every winter, and every letter that never arrived, since the day "
                       "the ferry left without saying when it might be coming back.")
    OVERLAP_BARE = "A Room Without a Backdrop"
    OVERLAP_NONE = "A Room Without Any Picture"
    OVERLAP_LOGO_LIGHT = "A Snow Field at Noon"
    OVERLAP_LOGO_DARK = "A Shore at Midnight"
    OVERLAP_SERIES = "A Thoroughly Complete Account of the Harbor Signal Company"
    OVERLAP_SEASONS, OVERLAP_EPISODES, OVERLAP_AT = 14, 4, (12, 3)

    def _overlap(self):
        saved, self.rng = self.rng, random.Random(1236)
        try:
            movies, shows = _id("view", "Movies"), _id("view", "Shows")

            def film(name, tone, omit=(), **more):
                fid = _id("movie", "Movies", name)
                item = self._common(fid, "movie", name, movies, movies, self.now - datetime.timedelta(days=700), 2018, ["Adventure", "Drama", "Mystery"], "PG-13")
                item.update(tone=tone, omit=tuple(omit), overview=item["overview"] + " " + self.OVERLAP_TAGLINE, **more)
                self.items[fid] = item
                self.children[movies].append(fid)
                return item
            long_film = film(self.OVERLAP_FILM, "light", ("Logo",), tagline=self.OVERLAP_TAGLINE)
            bare = film(self.OVERLAP_BARE, "light", ("Logo", "Backdrop", "Thumb", "Banner"))
            none = film(self.OVERLAP_NONE, "light", ("Logo", "Backdrop", "Thumb", "Banner", "Primary"))
            snow = film(self.OVERLAP_LOGO_LIGHT, "light")
            shore = film(self.OVERLAP_LOGO_DARK, "dark")
            self.children[movies].sort(key=lambda i: self.sort_name(self.items[i]))

            names = ["The Night the Signal Lamps Were Lit Twice and Nobody at the Company Would Say Why", "Lanterns",
                     "What the Second Clerk Wrote in the Margin of the Harbor Company's Oldest Ledger", "The Ferry"]
            self._series(shows, "Shows", self.OVERLAP_SERIES, self.now - datetime.timedelta(days=3000), 2009, None,
                         seasons=self.OVERLAP_SEASONS, episodes=self.OVERLAP_EPISODES, episode_name=lambda e: names[(e - 1) % len(names)])
            self.children[shows].sort(key=lambda i: self.sort_name(self.items[i]))
            sid = _id("series", "Shows", self.OVERLAP_SERIES)
            self.items[sid].update(tone="light", omit=("Logo",), tagline=self.OVERLAP_TAGLINE)
            at, current = 0, None
            for s, season_id in enumerate(self.children[sid], 1):
                self.items[season_id]["tone"] = "light"
                for e, eid in enumerate(self.children[season_id], 1):
                    self.items[eid]["tone"] = "light"
                    if (s, e) < self.OVERLAP_AT:
                        at += 1
                        self._ud(eid).update(played=True, play_count=1, position=0, last_played=self.now - datetime.timedelta(days=2, minutes=-at))
                    elif (s, e) == self.OVERLAP_AT:
                        current = self.items[eid]
                        self._ud(eid).update(played=False, position=int(self.runtime * 0.4), last_played=self.now - datetime.timedelta(minutes=5))
            # the first of Continue watching: the long film, then the long show's episode, then the film with no backdrop
            for item, minutes in ((long_film, 2), (bare, 8), (none, 10)):
                self._ud(item["Id"]).update(played=False, position=int(self.runtime * 0.3), last_played=self.now - datetime.timedelta(minutes=minutes))

            def ref(item):
                return {"id": item["Id"], "name": item["Name"]}
            season = self.items[current["season"]]
            return {"film": ref(long_film), "bare": ref(bare), "none": ref(none), "logo_light": ref(snow), "logo_dark": ref(shore),
                    "series": ref(self.items[sid]), "season": ref(season), "episode": dict(ref(current), season=self.OVERLAP_AT[0], index=self.OVERLAP_AT[1])}
        finally:
            self.rng = saved

    def _long_episode(self):
        """Nixie 1.23.1: the showcase series' sixth episode of its first season, renamed (`LONG_EPISODE_NAME`); its fixture entry."""
        series = next(item for item in self.items.values() if item.get("showcase") == "series")
        season = self.items[self.children[series["Id"]][0]]
        episode = self.items[self.children[season["Id"]][5]]
        episode["Name"] = self.LONG_EPISODE_NAME
        return {"id": episode["Id"], "name": episode["Name"], "season": episode["parent_index"], "index": episode["index"]}

    # Nixie 1.21 (what's new): titles that came out lately and ones to come, by this PC's own day (the calendar asks by it)
    def _whats_new(self):
        today = datetime.datetime.combine(datetime.date.today(), datetime.time())
        films = [i for i in self.items.values() if i["kind"] == "movie" and not i.get("showcase")]
        films = films[:3]
        shows = [i for i in self.items.values() if i["kind"] == "series" and not i.get("showcase")][:2]
        for film, days in zip(films, (-6, 0, 12)):
            film["premiere"] = today + datetime.timedelta(days=days)
        # the first show's last season comes out at once in five days: the server knows its episodes and has no file yet
        coming = self.episodes_of(shows[0]["Id"])
        coming = [e for e in coming if e["season"] == coming[-1]["season"]]
        for e in coming:
            e.update(premiere=today + datetime.timedelta(days=5), missing=True)
        # the second one had an episode yesterday
        aired = self.episodes_of(shows[1]["Id"])[-1]
        aired["premiere"] = today - datetime.timedelta(days=1)
        return {"films": [f["Name"] for f in films], "season": shows[0]["Name"], "season_episodes": len(coming), "aired": shows[1]["Name"],
                "film_ids": [f["Id"] for f in films], "aired_id": aired["Id"]}

    def upcoming(self, limit):
        """GET /Shows/Upcoming: the episodes from yesterday on, soonest first, those with no file among them."""
        since = datetime.datetime.combine(datetime.date.today(), datetime.time()) - datetime.timedelta(days=1)
        found = sorted((i for i in self.items.values() if i["kind"] == "episode" and i["premiere"] >= since), key=lambda i: (i["premiere"], i["parent_index"], i["index"]))
        return {"Items": [self.dto(i) for i in found[:limit]], "TotalRecordCount": len(found), "StartIndex": 0}

    # 1.6 collections: smartdata's helpers
    def _person_named(self, name):
        pid = _id("person", name)
        if pid not in self.people:
            self.people[pid] = {"Id": pid, "Name": name, "Type": "Person", "kind": "person", "created": self.now,
                                "parent": None, "view": None}
            self.items[pid] = self.people[pid]
        return dict(self.people[pid], PrimaryImageTag=_tag(pid, "Primary"))

    @staticmethod
    def studio_id(name):
        return _id("studio", name)

    def create_playlist(self, name, ids, public=True):
        """POST /Playlists: a playlist of these items (the ones that exist), in the Playlists view when there is one; public
        unless asked otherwise, as Jellyfin makes one whose IsPublic is left out."""
        with self.lock:
            pvid = _id("view", "Playlists")
            view = pvid if pvid in self.items else None
            plid = new_guid()
            # as Jellyfin: a show sent to a playlist is every one of its episodes, in order
            members = []
            for i in ids:
                item = self.items.get(i)
                if not item:
                    continue
                if item["kind"] == "series":
                    members.extend(e["Id"] for e in self.episodes_of(i))
                elif item["kind"] in ("movie", "episode"):
                    members.append(i)
            years = [self.items[m]["year"] for m in members if self.items[m].get("year")] or [self.now.year]
            self.items[plid] = {"Id": plid, "kind": "boxset", "playlist": True, "Name": name, "parent": view, "view": view,
                                "created": _utcnow(), "year": min(years), "premiere": self.now, "genres": [], "tags": [],
                                "rating": None, "people": [], "studios": [], "overview": "", "tagline": "",
                                "community": None, "critic": None, "public": bool(public)}
            self.children[plid] = members
            if view:
                self.children[view].append(plid)
            return plid
    # end 1.6 collections

    # 1.5 search: "it's always sunny" as the owner typed it, among films that share its words
    SEARCH_FILMS = ["It's Always Fair Weather", "Always", "Sunny", "It", "It's a Wonderful Life", "Little Miss Sunshine",
                    "Sunny Side Up", "Always Be My Maybe", "It Follows", "Philadelphia", "The Philadelphia Story",
                    "Amélie", "M*A*S*H", "Se7en", "WALL·E"]
    SEARCH_WORDS = ["Harbor", "Engine", "Lantern", "Orchard", "Station", "Signal", "Window", "Weather", "Summer",
                    "Mirror", "Garden", "Highway"]
    SEARCH_PERSON = "Sunny Holm"

    def _search_fixture(self):
        rng = random.Random(150)
        movies, shows = _id("view", "Movies"), _id("view", "Shows")
        person = {"Id": _id("person", self.SEARCH_PERSON), "Name": self.SEARCH_PERSON, "Type": "Person", "kind": "person",
                  "created": self.now, "parent": None, "view": None}
        self.people[person["Id"]] = person
        self.items[person["Id"]] = person
        names = list(self.SEARCH_FILMS)
        for word in self.SEARCH_WORDS:
            names += ["Sunny %s" % word, "Always %s" % word, "It Came from the %s" % word]
        for n, name in enumerate(names):
            mid = _id("movie", "Movies", "search", name)
            created = self.now - datetime.timedelta(days=rng.randint(30, 900))
            item = self._common(mid, "movie", name, movies, movies, created, rng.randint(1934, 2025),
                                rng.sample(GENRES, rng.randint(1, 2)), rng.choice(MOVIE_RATINGS))
            item["showcase"] = None
            if name == "Amélie":
                item["original"] = "Le Fabuleux Destin d'Amélie Poulain"
            if n % 7 == 0:
                item["people"].insert(0, {"Name": person["Name"], "Id": person["Id"], "Role": "Herself", "Type": "Actor",
                                          "PrimaryImageTag": _tag(person["Id"], "Primary")})
            self.items[mid] = item
            self.children[movies].append(mid)
        gang = ["The Gang Gets Started", "The Gang Finds a Dead Guy", "Charlie Gets Crippled", "The Gang Goes Jihad",
                "Hundred Dollar Baby", "The Gang Gives Back"]
        self._series(shows, "Shows", "It's Always Sunny in Philadelphia", self.now - datetime.timedelta(days=40), 2005,
                     None, seasons=2, episodes=6, episode_name=lambda e: gang[(e - 1) % len(gang)])
        self._series(shows, "Shows", "Sunny Days", self.now - datetime.timedelta(days=60), 2017, None, seasons=1,
                     episodes=3, episode_name=lambda e: ["Always Sunny", "It's a Sunny Day", "Rain"][e - 1])
        # 1.6.1 (BH-150-m3): the person is a guest star in two episodes of It's Always Sunny (credited on them only, as
        # Jellyfin credits a guest): "With Sunny Holm" shows the show once, "in 2 episodes"
        sunny = _id("series", "Shows", "It's Always Sunny in Philadelphia")
        for eid in self.children[self.children[sunny][0]][:2]:
            self.items[eid]["people"].insert(0, {"Name": person["Name"], "Id": person["Id"], "Role": "Guest", "Type": "GuestStar",
                                                 "PrimaryImageTag": _tag(person["Id"], "Primary")})
        for vid in (movies, shows):
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
        # 1.5.1 fixes (BH-150-m7): a home video, a music video, an album and its song, which search found none of; in no
        # view, so no library page, tab or Home row changes (only search, the hints and /Items by id or type see them)
        album = _id("musicalbum", "Sunny Side Songs")
        for kind, name in (("video", "Sunny Beach Day"), ("musicvideo", "Sunny Afternoon"), ("musicalbum", "Sunny Side Songs"),
                           ("audio", "Sunny Morning")):
            iid = album if kind == "musicalbum" else _id(kind, name)
            # (no self.rng: the search runs' other titles stay as they were)
            item = {"Id": iid, "kind": kind, "Name": name, "parent": None, "view": None, "showcase": None,
                    "created": self.now - datetime.timedelta(days=20), "year": 2019, "premiere": datetime.datetime(2019, 6, 1),
                    "genres": ["Music"], "tags": [], "rating": "", "community": 7.0, "critic": 70, "people": [], "studios": [],
                    "overview": "%s, for search." % name, "tagline": ""}
            if kind == "audio":
                item.update(album=album, album_name="Sunny Side Songs", parent=album)
            self.items[iid] = item
            self.loose.append(iid)
        self.children[album] = [_id("audio", "Sunny Morning")]

    # UXCAP (the library and collections review's captures): a "Collections" view (boxsets) of BoxSets made of the Movies library's titles
    COLLECTION_NAMES = ["The Harbor Collection", "Kestrel Bay Trilogy", "Midnight Stories", "The Northgate Saga",
                        "Copper and Glass", "Winter Films", "Ravenmoor Quartet", "The Lighthouse Pictures",
                        "Saltmarsh Double Feature", "Electric Machines", "Frontier Classics", "Endless Summer Set"]

    def _collections(self):
        rng = random.Random(4242)
        vid = _id("view", "Collections")
        self.items[vid] = {"Id": vid, "kind": "view", "Name": "Collections", "collection": "boxsets", "parent": None,
                           "view": vid, "created": self.now - datetime.timedelta(days=900)}
        self.views.append(vid)
        self.children[vid] = []
        movies_view = _id("view", "Movies")
        pool = list(self.children[movies_view])
        showcase = next(i for i in pool if self.items[i].get("showcase") == "movie")
        for n, name in enumerate(self.COLLECTION_NAMES):
            bid = _id("boxset", name)
            members = rng.sample(pool, rng.choice([2, 3, 3, 4, 5, 6, 8, 12]))
            if n == 0 and showcase not in members:
                members[0] = showcase
            members.sort(key=lambda i: (self.items[i]["premiere"], self.sort_name(self.items[i])))
            created = self.now - datetime.timedelta(days=rng.randint(3, 700))
            years = [self.items[m]["year"] for m in members]
            genres = sorted({g for m in members for g in self.items[m]["genres"]})[:3]
            self.items[bid] = {"Id": bid, "kind": "boxset", "Name": name, "parent": vid, "view": vid, "created": created,
                               "year": min(years), "premiere": min(self.items[m]["premiere"] for m in members),
                               "genres": genres, "tags": [], "rating": self.items[members[0]]["rating"], "people": [],
                               "studios": [], "overview": "%d films, %d-%d." % (len(members), min(years), max(years)),
                               "tagline": "", "community": None, "critic": None}
            self.children[vid].append(bid)
            self.children[bid] = members
        # 1.6.1 (bug hunt BH-160-M2): FAKESERVER_COLLIDE=1 adds "Winter Films (4K)" beside "Winter Films": two names that
        # would read the same tidied ("(4K)" is an end tag), each kept as the server has it; off by default
        import os
        if os.environ.get("FAKESERVER_COLLIDE"):
            name = "Winter Films (4K)"
            bid = _id("boxset", name)
            members = sorted(rng.sample(pool, 3), key=lambda i: (self.items[i]["premiere"], self.sort_name(self.items[i])))
            years = [self.items[m]["year"] for m in members]
            self.items[bid] = {"Id": bid, "kind": "boxset", "Name": name, "parent": vid, "view": vid, "created": self.now,
                               "year": min(years), "premiere": min(self.items[m]["premiere"] for m in members),
                               "genres": [], "tags": [], "rating": self.items[members[0]]["rating"], "people": [],
                               "studios": [], "overview": "Three films, in 4K.", "tagline": "",
                               "community": None, "critic": None}
            self.children[vid].append(bid)
            self.children[bid] = members
        # 1.6 colpage: FAKESERVER_LONG_TITLE=1 adds a box set whose name runs two lines (the Collection page's header: the
        # title's wrap, the marquee board, the stage beside it); off by default, so the default fixture is unchanged
        import os
        if os.environ.get("FAKESERVER_LONG_TITLE"):
            name = "The Extraordinarily Long Franchise of Copper, Glass and Every Sequel After"
            bid = _id("boxset", name)
            members = sorted(rng.sample(pool, 4), key=lambda i: (self.items[i]["premiere"], self.sort_name(self.items[i])))
            years = [self.items[m]["year"] for m in members]
            self.items[bid] = {"Id": bid, "kind": "boxset", "Name": name, "parent": vid, "view": vid, "created": self.now,
                               "year": min(years), "premiere": min(self.items[m]["premiere"] for m in members),
                               "genres": [], "tags": [], "rating": self.items[members[0]]["rating"], "people": [],
                               "studios": [], "overview": "Four films and a title too long for one line.", "tagline": "",
                               "community": None, "critic": None}
            self.children[vid].append(bid)
            self.children[bid] = members
            # and a long set (24 films): Back to a deep card, Up through the grid (the review's focus under Cinematic's bar)
            name = "Anthology of Twenty-Four"
            bid = _id("boxset", name)
            members = sorted(rng.sample(pool, min(24, len(pool))), key=lambda i: (self.items[i]["premiere"], self.sort_name(self.items[i])))
            years = [self.items[m]["year"] for m in members]
            self.items[bid] = {"Id": bid, "kind": "boxset", "Name": name, "parent": vid, "view": vid, "created": self.now,
                               "year": min(years), "premiere": min(self.items[m]["premiere"] for m in members),
                               "genres": [], "tags": [], "rating": self.items[members[0]]["rating"], "people": [],
                               "studios": [], "overview": "Twenty-four films.", "tagline": "", "community": None, "critic": None}
            self.children[vid].append(bid)
            self.children[bid] = members
        # end 1.6 colpage
        self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
        # Nixie 1.4.0 (shared stream): a "Playlists" view with one playlist, its items in the user's own order (neither by name
        # nor by date: the page must keep it); a boxset-like item whose Type is Playlist
        pvid = _id("view", "Playlists")
        self.items[pvid] = {"Id": pvid, "kind": "view", "Name": "Playlists", "collection": "playlists", "parent": None,
                            "view": pvid, "created": self.now - datetime.timedelta(days=800)}
        self.views.append(pvid)
        pid = _id("playlist", "Rainy Sunday")
        members = rng.sample(pool, 5)
        years = [self.items[m]["year"] for m in members]
        self.items[pid] = {"Id": pid, "kind": "boxset", "playlist": True, "Name": "Rainy Sunday", "parent": pvid, "view": pvid,
                           "created": self.now - datetime.timedelta(days=12), "year": min(years),
                           "premiere": min(self.items[m]["premiere"] for m in members), "genres": [], "tags": [],
                           "rating": self.items[members[0]]["rating"], "people": [], "studios": [],
                           "overview": "Five films for a wet afternoon, in the order they were added.", "tagline": "",
                           "community": None, "critic": None}
        self.children[pvid] = [pid]
        self.children[pid] = members
        # Nixie 1.4.0 integration (item 15, real playlists): a playlist as servers make them, of episodes and films mixed, in
        # the user's order; one of a single item; and an empty one (the page's empty state)
        shows = _id("view", "Shows")
        episodes = [i for s in self.children.get(shows, []) for season in self.children.get(s, [])
                    for i in self.children.get(season, [])][:40]
        mixed = rng.sample(episodes, min(3, len(episodes))) + rng.sample(pool, 2)
        rng.shuffle(mixed)
        for name, kids, days, overview in (("Season Openers", mixed, 30, "First episodes and a couple of films, for a long evening."),
                                           ("One for the Road", rng.sample(pool, 1), 5, ""),
                                           ("Nothing Yet", [], 1, "")):
            plid = _id("playlist", name)
            years = [self.items[m]["year"] for m in kids if "year" in self.items[m]] or [self.now.year]
            self.items[plid] = {"Id": plid, "kind": "boxset", "playlist": True, "Name": name, "parent": pvid, "view": pvid,
                                "created": self.now - datetime.timedelta(days=days), "year": min(years),
                                "premiere": min((self.items[m]["premiere"] for m in kids if "premiere" in self.items[m]),
                                                default=self.now - datetime.timedelta(days=days)),
                                "genres": [], "tags": [], "rating": None, "people": [], "studios": [], "overview": overview,
                                "tagline": "", "community": None, "critic": None}
            self.children[pvid].append(plid)
            self.children[plid] = list(kids)
        self.children[pvid].sort(key=lambda i: self.sort_name(self.items[i]))

    def collections_of(self, item_id):
        """Nixie 1.4.0: the box sets an item is in (GET /Items/{id}/Collections, Jellyfin 10.11)."""
        return [self.items[b] for b, kids in self.children.items()
                if b in self.items and self.items[b]["kind"] == "boxset" and not self.items[b].get("playlist") and item_id in kids]

    # 1.4.0 topbar: the extra views' names (FAKESERVER_EXTRA_VIEWS), long and short, as real servers name them
    EXTRA_VIEW_NAMES = ["Concerts", "Kids and Family", "Stand-up Specials", "Classics", "Home Videos", "4K Remasters"]

    # 1.6 topbar: the hubs (FAKESERVER_HUB_VIEWS), first in the server's order: two of movies and one of shows
    HUB_VIEWS = [("[HUB] Trending Movies", "movies"), ("[HUB] Kids Movies", "movies"), ("[HUB] Trending Shows", "tvshows")]

    def _hub_views(self):
        before = list(self.views)
        for name, ctype in self.HUB_VIEWS:
            self._small_library(name, 6)
            self.items[_id("view", name)]["collection"] = ctype
        hubs = [v for v in self.views if v not in before]
        self.views[:] = hubs + before
    # end 1.6 topbar

    def _small_library(self, view_name, n):
        saved = self.rng
        self.rng = random.Random(sum(map(ord, view_name)))
        try:
            rng = self.rng
            vid = _id("view", view_name)
            start = self.now - datetime.timedelta(days=3 * 365)
            self.items[vid] = {"Id": vid, "kind": "view", "Name": view_name, "collection": "movies", "parent": None,
                               "view": vid, "created": start}
            self.views.append(vid)
            self.children[vid] = []
            for _ in range(n):
                name = self._name("movies")
                mid = _id("movie", view_name, name)
                item = self._common(mid, "movie", name, vid, vid, start + datetime.timedelta(days=rng.randint(0, 900)),
                                    rng.randint(1950, 2026), rng.sample(GENRES, rng.randint(1, 3)), rng.choice(MOVIE_RATINGS))
                item["showcase"] = None
                self.items[mid] = item
                self.children[vid].append(mid)
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
        finally:
            self.rng = saved

    # Nixie 1.9 (stream text)
    @staticmethod
    def show_theme(item_id):
        """A show's theme sentence (SHOW_THEMES) by a hash of its id, or None (about a third): no random draw."""
        k = int(hashlib.sha1(("theme:" + item_id).encode()).hexdigest(), 16) % (len(SHOW_THEMES) + 6)
        return SHOW_THEMES[k] if k < len(SHOW_THEMES) else None

    def _big_shows(self, n):
        """FAKESERVER_BIG_SHOWS=<n>: a big shows library ("Shows Archive") of n shows, a season of one episode each, every
        summary themed or plain and about 8 % with none (the survey's 4,975 shows; with FAKESERVER_BIG_LIBRARY=25877 the
        owner's library's shape). Its own random source, after everything else: the rest of the fixture is unchanged."""
        saved = self.rng
        self.rng = random.Random(9191)
        try:
            rng = self.rng
            vid = _id("view", "Shows Archive")
            start = self.now - datetime.timedelta(days=6 * 365)
            span = (self.now - start).total_seconds()
            self.items[vid] = {"Id": vid, "kind": "view", "Name": "Shows Archive", "collection": "tvshows", "parent": None,
                               "view": vid, "created": start}
            self.views.append(vid)
            self.children[vid] = []
            import os
            real = bool(os.environ.get("FAKESERVER_REAL_TITLES"))   # Nixie 1.14.4: real-world title shapes (real_title)
            for i in range(n):
                name = "%s %s %d" % (rng.choice(ADJECTIVES), rng.choice(NOUNS), i + 1)
                if real:
                    name = self.real_title(name)
                self._names.add(name)
                self._series(vid, "Shows Archive", name, start + datetime.timedelta(seconds=rng.uniform(0, span)),
                             rng.randint(1960, 2026), None, seasons=1, episodes=1)
                sid = _id("series", "Shows Archive", name)
                if int(hashlib.sha1(("plain:" + sid).encode()).hexdigest(), 16) % 12 == 0:
                    self.items[sid]["overview"] = ""   # no summary (rule 4: unknown, never "not workplace")
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
        finally:
            self.rng = saved
    # end 1.9 (stream text)

    # Nixie 1.14.4 (the owner's library of 12,500 shows held the window after every page in 1.14.3; the fake's titles were all "Adjective
    # Noun N", in the same order on the server and in the app): FAKESERVER_REAL_TITLES=1 gives the big shows library real-world title shapes,
    # by a hash of the name (no random draw: the rest of the fixture is unchanged): about 1 in 150 begins with punctuation ('Til, "Weird",
    # (500), ...And, #1, .hack, ¡Ay!), about 1 in 20 has it inside (a hyphen, a colon, an apostrophe), about 1 in 40 begins with a digit, a
    # lower-case letter or an accent. Silo's catalog then sorts by title as a database's collation does (silonative_items.title_key: case,
    # accents, spaces and punctuation ignored at first), not as the app does: a title that begins with punctuation is among its letter's on the
    # server and among the numbers and signs, the grid's first rows, in the app.
    REAL_LEADS = ["'", '"', "(", "...", "#", ".", "¡", "¿", "*", "[", "&"]
    REAL_INNER = ["-", ": ", "'s ", "! ", ", ", "/"]

    @classmethod
    def real_title(cls, name):
        """A real-world shape of a generated show's name (FAKESERVER_REAL_TITLES), by a hash of it; most names as they are."""
        h = int(hashlib.sha1(("real:" + name).encode()).hexdigest(), 16)
        k = h % 600
        words = name.split(" ")
        if k < 4:   # punctuation first
            lead = cls.REAL_LEADS[(h >> 12) % len(cls.REAL_LEADS)]
            close = {"(": ")", "[": "]", '"': '"', "¡": "!", "¿": "?"}.get(lead, "")
            return "%s%s%s %s" % (lead, words[0], close, " ".join(words[1:]))
        if k < 34:   # punctuation inside
            return "%s%s%s" % (words[0], cls.REAL_INNER[(h >> 12) % len(cls.REAL_INNER)], " ".join(words[1:]))
        if k < 39:
            return "%d %s" % (2 + (h >> 12) % 98, name)
        if k < 44:
            return words[0][0].lower() + name[1:]
        if k < 49:
            return {"A": "Á", "E": "É", "O": "Ö", "U": "Ü", "I": "Í"}.get(name[0], "É") + name[1:]
        return name

    # UXCAP (the library and collections review's captures): a big movies library ("Archive") of n titles, for density and scrolling
    def _big_library(self, n):
        saved = self.rng
        self.rng = random.Random(9090)
        try:
            rng = self.rng
            vid = _id("view", "Archive")
            start = self.now - datetime.timedelta(days=6 * 365)
            span = (self.now - start).total_seconds()
            self.items[vid] = {"Id": vid, "kind": "view", "Name": "Archive", "collection": "movies", "parent": None,
                               "view": vid, "created": start}
            self.views.append(vid)
            self.children[vid] = []
            # 1.4.0 integration (the big-library stream: the owner's 25,842 films): past the generator's few thousand names,
            # sequels ("The Silent Harbor 2"), so FAKESERVER_BIG_LIBRARY=25000 works; a smaller library is as it was
            sequels, bases = None, None
            for _ in range(n):
                if sequels is None:
                    try:
                        name = self._name("movies")
                    except RuntimeError:
                        sequels, bases = {}, sorted(self._names)
                if sequels is not None:
                    base = rng.choice(bases)
                    sequels[base] = sequels.get(base, 1) + 1
                    name = "%s %d" % (base, sequels[base])
                    while name in self._names:
                        sequels[base] += 1
                        name = "%s %d" % (base, sequels[base])
                    self._names.add(name)
                created = start + datetime.timedelta(seconds=rng.uniform(0, span))
                year = rng.randint(1930, 2026)
                mid = _id("movie", "Archive", name)
                item = self._common(mid, "movie", name, vid, vid, created, year, rng.sample(GENRES, rng.randint(1, 3)),
                                    rng.choice(MOVIE_RATINGS))
                item["showcase"] = None
                self.items[mid] = item
                self.children[vid].append(mid)
                r = rng.random()
                if r < 0.3:
                    self._ud(mid).update(played=True, play_count=1,
                                         last_played=self.now - datetime.timedelta(days=rng.randint(2, 900)))
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
        finally:
            self.rng = saved

    # season speed: the big series (FAKESERVER_BIG_SERIES); its name sorts right after "A Signal in Winter"
    BIG_SERIES_NAME = "A Tide of Seasons"

    @classmethod
    def big_series_size(cls, value):
        """FAKESERVER_BIG_SERIES's (seasons, episodes): "10x20", or "10" for 20 episodes each; None when unset or not
        positive (each count at most 99)."""
        text = (value or "").strip().lower()
        if not text:
            return None
        seasons, _, episodes = text.partition("x")
        s, e = cls.int_of(seasons, 0), cls.int_of(episodes, 20) if episodes else 20
        return (min(s, 99), min(e, 99)) if s > 0 and e > 0 else None

    def _big_series(self, seasons, episodes):
        """Many long seasons, every episode with a name of its own in the series (a row shows which season it is) and a
        Primary image; nothing watched, so the page opens on Season 1. Made after everything else with a random source of
        its own (the default fixture is unchanged), old enough to stay out of Home's "New in Shows"."""
        saved = self.rng
        self.rng = random.Random(5150)
        try:
            vid = _id("view", "Shows")
            # never a film's or a show's name (a card of one on the page must not read as an episode)
            names = ["The %s %s" % (a, n) for a in ADJECTIVES for n in NOUNS if "The %s %s" % (a, n) not in self._names]
            self.rng.shuffle(names)
            taken = iter(names)

            def unique(_):
                try:
                    return next(taken)
                except StopIteration:   # more than 900 episodes: numbered
                    return "Chapter %d" % self.rng.randrange(10 ** 6)

            self._series(vid, "Shows", self.BIG_SERIES_NAME, self.now - datetime.timedelta(days=3000), 2010, "big_series",
                         seasons=seasons, episodes=episodes, episode_name=unique)
            self.children[vid].sort(key=lambda i: self.sort_name(self.items[i]))
            # Nixie 1.7.4 (the rows stream): the series and its seasons have a long cast of long names, so Cast & crew runs
            # past the window's edge at 2560 wide and a name must wrap or trim within its photo
            sid = _id("series", "Shows", self.BIG_SERIES_NAME)
            cast = self._long_cast()
            for item_id in [sid] + list(self.children[sid]):
                self.items[item_id]["people"] = [dict(p) for p in cast]
        finally:
            self.rng = saved

    # Nixie 1.7.4: made-up names of the lengths a real server has ("Thomas McDonell" and "Christopher Larkin" ran together
    # under their photos in 1.7.x); the first two as long as those (one line each, wider than the photo), the rest longer,
    # two with no space to break at
    LONG_CAST = ["Thomas McDowell", "Christopher Lorkin", "Maximiliano Bartholomew-Featherstone",
                 "Anneliese van der Westhuizen", "Oluwaseun Adebayo-Richardson", "Siobhan Fitzgerald-Donnellan",
                 "Jean-Baptiste Delacroix-Moreau", "Wilhelmina Hargreaves-Pemberton", "Bartholomew Fairweather",
                 "Konstantinos Papadopoulos", "Guadalupe Hernandez de la Fuente", "Alexandria Montgomery-Whitfield",
                 "Rhiannon Llewellyn-Bowen", "Sebastianvanderbiltashworth", "Priyanka Venkataraman",
                 "Kalanikupuapaikalaninui"]
    LONG_ROLES = ["Commander Evangeline Ashcroft-Reyes", "Dr. Montgomery", "The Lighthouse Keeper's Apprentice"]

    def _long_cast(self):
        cast = []
        for i, name in enumerate(self.LONG_CAST):
            person = self._person_named(name)
            kind = "Actor" if i < 13 else ["Director", "Writer", "Producer"][i - 13]
            cast.append({"Name": name, "Id": person["Id"], "Type": kind, "PrimaryImageTag": person["PrimaryImageTag"],
                         "Role": self.LONG_ROLES[i % len(self.LONG_ROLES)] if kind == "Actor" else ""})
        return cast

    # Nixie 1.7.5 (the basics gate, g3; rule 12: "a fixture smaller than real life hides the bug"): FAKESERVER_REAL_SHAPE=1.
    # Names start with "A " so they sort right after the showcase titles in their library (on its first page) and never
    # before them: " a very ..." after " a signal ..." and " a tide ..." in Shows, " a voyage ..." after " a quiet ..." in Movies.
    REAL_SERIES_NAME = "A Very Long-Running Chronicle of the Lighthouse Keeper's Apprentice and the Ferry to Port Ellery"
    REAL_FILM_NAME = "A Voyage of Altogether Unlikely Length: The Copper Lighthouse (Director's Extended Edition)"
    # (a box set's sort name keeps its article: "the forty-film ..." sorts among the others, never first)
    REAL_COLLECTION_NAME = "The Forty-Film Collection, Gathered Over Many Years, with a Name Long Enough to Wrap"
    #: the person credited in REAL_PERSON_FILMS films of Movies (and in the series and the film): "With <name>"'s 40 and more
    REAL_PERSON = "Anneliese van der Westhuizen"
    REAL_PERSON_FILMS = 40
    #: episodes per season (a real season of 13 and one of 24: the friend's 13 stopped at E7 of 13 in 1.7.x)
    REAL_SEASONS = (13, 24)
    REAL_CAST = 48
    #: the episode in progress (season, episode): the first card of Continue watching, for the way up from an episode
    REAL_IN_PROGRESS = (2, 6)
    # episode names as real shows have them: short, long, and long without a place to break
    REAL_EPISODE_WORDS = ["The Night the Ferry Never Came Back to Port Ellery and Nobody in Town Said a Single Word",
                          "Pilot", "Lanterns", "What the Lighthouse Keeper's Apprentice Found Beneath the Old Mill",
                          "Part One", "Saltmarsh", "An Unexpectedly Long Conversation About the Weather",
                          "Notwithstandingeverythingthathappenedbefore", "The Return", "Kestrel Bay, Again",
                          "Everything We Said We Would Never Do, We Did, and Then We Did It Again", "Brightwater"]

    def _real_shape(self):
        saved = self.rng
        self.rng = random.Random(1750)
        try:
            rng = self.rng
            shows, movies = _id("view", "Shows"), _id("view", "Movies")
            # the series: Season 1 of 13 episodes, Season 2 of 24, every episode named within the series, the long cast
            words = list(self.REAL_EPISODE_WORDS)
            sid = _id("series", "Shows", self.REAL_SERIES_NAME)
            used = {}

            def episode_name(e):
                # a name of its own in the series: a word's second use is its "Part 2", as real shows name them
                season = len(self.children.get(sid, []))
                if e > self.REAL_SEASONS[season - 1]:
                    return "(dropped below)"   # past this season's length: removed once the series is made
                word = words[(e - 1 + season * 5) % len(words)]
                used[word] = used.get(word, 0) + 1
                return word if used[word] == 1 else "%s, Part %d" % (word, used[word])

            self._series(shows, "Shows", self.REAL_SERIES_NAME, self.now - datetime.timedelta(days=2500), 2011, "real_series",
                         seasons=len(self.REAL_SEASONS), episodes=max(self.REAL_SEASONS), episode_name=episode_name)
            for s, season_id in enumerate(self.children[sid]):
                for eid in self.children[season_id][self.REAL_SEASONS[s]:]:
                    del self.items[eid]
                del self.children[season_id][self.REAL_SEASONS[s]:]
            self.children[shows].sort(key=lambda i: self.sort_name(self.items[i]))
            cast = self._long_cast()
            for item_id in [sid] + list(self.children[sid]):
                self.items[item_id]["people"] = [dict(p) for p in cast]
            # watched: all of Season 1, Season 2 to E5, E6 in progress (the newest resume point: Continue watching's first)
            done_season, done_episode = self.REAL_IN_PROGRESS
            when = self.now - datetime.timedelta(days=2)
            for s, season_id in enumerate(self.children[sid], 1):
                for e, eid in enumerate(self.children[season_id], 1):
                    if s < done_season or e < done_episode:
                        self._ud(eid).update(played=True, play_count=1, position=0,
                                             last_played=when + datetime.timedelta(minutes=s * 100 + e))
                    elif s == done_season and e == done_episode:
                        self._ud(eid).update(played=False, position=int(self.runtime * 0.4),
                                             last_played=self.now - datetime.timedelta(minutes=30))
            # the film: a long title and a cast of 48 (the long cast and more, double-barrelled), in Movies
            fid = _id("movie", "Movies", self.REAL_FILM_NAME)
            film = self._common(fid, "movie", self.REAL_FILM_NAME, movies, movies, self.now - datetime.timedelta(days=400), 2019,
                                ["Adventure", "Drama", "Mystery"], "PG-13")
            film["showcase"] = "real_film"
            film["countries"] = ["United Kingdom"]
            people = list(cast)
            while len(people) < self.REAL_CAST:
                name = "%s %s-%s" % (rng.choice(FIRST), rng.choice(LAST), rng.choice(LAST))
                if any(p["Name"] == name for p in people):
                    continue
                person = self._person_named(name)
                people.append({"Name": name, "Id": person["Id"], "Type": "Actor", "PrimaryImageTag": person["PrimaryImageTag"],
                               "Role": "%s %s, %s" % (rng.choice(FIRST), rng.choice(LAST), rng.choice(self.LONG_ROLES))})
            film["people"] = [dict(p) for p in people]
            self.items[fid] = film
            self.children[movies].append(fid)
            self.children[movies].sort(key=lambda i: self.sort_name(self.items[i]))
            # the person in 40 films of Movies besides (credited last, so each film's own first names stay as they were)
            person = self._person_named(self.REAL_PERSON)
            pool = [i for i in self.children[movies] if self.items[i]["kind"] == "movie" and not self.items[i].get("showcase")
                    and not any(p.get("Id") == person["Id"] for p in self.items[i]["people"])]
            for mid in rng.sample(pool, min(self.REAL_PERSON_FILMS, len(pool))):
                self.items[mid]["people"] = list(self.items[mid]["people"]) + [
                    {"Name": person["Name"], "Id": person["Id"], "Role": rng.choice(self.LONG_ROLES), "Type": "Actor",
                     "PrimaryImageTag": person["PrimaryImageTag"]}]
            # with FAKESERVER_COLLECTIONS: a box set of 40 films with a long name
            cvid = _id("view", "Collections")
            if cvid in self.items:
                bid = _id("boxset", self.REAL_COLLECTION_NAME)
                films = [i for i in self.children[movies] if self.items[i]["kind"] == "movie"]
                members = sorted(rng.sample(films, min(40, len(films))),
                                 key=lambda i: (self.items[i]["premiere"], self.sort_name(self.items[i])))
                years = [self.items[m]["year"] for m in members]
                self.items[bid] = {"Id": bid, "kind": "boxset", "Name": self.REAL_COLLECTION_NAME, "parent": cvid, "view": cvid,
                                   "created": self.now - datetime.timedelta(days=5), "year": min(years),
                                   "premiere": min(self.items[m]["premiere"] for m in members), "genres": [], "tags": [],
                                   "rating": self.items[members[0]]["rating"], "people": [], "studios": [],
                                   "overview": "Forty films, %d-%d." % (min(years), max(years)), "tagline": "",
                                   "community": None, "critic": None}
                self.children[cvid].append(bid)
                self.children[bid] = members
                self.children[cvid].sort(key=lambda i: self.sort_name(self.items[i]))
        finally:
            self.rng = saved

    def real_shape_fixture(self):
        """The real-shaped titles for GET /__harness/fixture (FAKESERVER_REAL_SHAPE): the series' seasons and episodes, the
        episode in progress, the film and its cast's size, the person and their films, the box set; None when off."""
        sid = next((i for i, item in self.items.items() if item.get("showcase") == "real_series"), None)
        if not sid:
            return None
        fid = next(i for i, item in self.items.items() if item.get("showcase") == "real_film")
        pid = _id("person", self.REAL_PERSON)
        bid = _id("boxset", self.REAL_COLLECTION_NAME)
        s, e = self.REAL_IN_PROGRESS
        current = self.items[self.children[self.children[sid][s - 1]][e - 1]]
        return {"series": {"id": sid, "name": self.items[sid]["Name"], "library": "Shows",
                           "seasons": [{"id": season, "name": self.items[season]["Name"], "index": self.items[season]["index"],
                                        "episodes": [{"id": ep, "name": self.items[ep]["Name"], "index": self.items[ep]["index"]}
                                                     for ep in self.children[season]]}
                                       for season in self.children[sid]],
                           "cast": [{"name": p["Name"], "role": p["Role"] or ("" if p["Type"] == "Actor" else p["Type"])}
                                    for p in self.items[sid]["people"]]},
                "in_progress": {"id": current["Id"], "name": current["Name"], "season": s, "index": e},
                "film": {"id": fid, "name": self.items[fid]["Name"], "library": "Movies", "cast": len(self.items[fid]["people"])},
                "person": {"id": pid, "name": self.REAL_PERSON,
                           "films": sum(1 for i in self.items.values() if i["kind"] == "movie"
                                        and any(p.get("Id") == pid for p in i.get("people") or []))},
                "collection": {"id": bid, "name": self.items[bid]["Name"], "count": len(self.children[bid])}
                if bid in self.items else None}

    def big_series_fixture(self):
        """The big series for GET /__harness/fixture: its seasons in order, each with its episodes' ids and names; None
        when FAKESERVER_BIG_SERIES is off."""
        sid = next((i for i, item in self.items.items() if item.get("showcase") == "big_series"), None)
        if not sid:
            return None
        return {"id": sid, "name": self.items[sid]["Name"], "library": "Shows",
                "seasons": [{"id": s, "name": self.items[s]["Name"], "index": self.items[s]["index"],
                             "episodes": [{"id": e, "name": self.items[e]["Name"], "index": self.items[e]["index"]}
                                          for e in self.children[s]]}
                            for s in self.children[sid]],
                # Nixie 1.7.4: its seasons' cast in order (the long names), with the role the app shows under each
                "cast": [{"name": p["Name"], "role": p["Role"] or ("" if p["Type"] == "Actor" else p["Type"])}
                         for p in self.items[sid]["people"]]}

    def _series(self, vid, view_name, name, created, year, showcase, seasons=None, episodes=None, episode_name=None):
        rng = self.rng
        sid = _id("series", view_name, name)
        genres = rng.sample(["Animation"] + GENRES if view_name == "Anime" else GENRES, rng.randint(1, 3))
        if view_name == "Anime" and "Animation" not in genres:
            genres.insert(0, "Animation")
        series = self._common(sid, "series", name, vid, vid, created, year, genres, rng.choice(TV_RATINGS))
        series["showcase"] = showcase
        if not showcase:   # Nixie 1.9 (stream text): a theme the word lists can match (the showcase's summary as it was)
            theme = self.show_theme(sid)
            if theme:
                series["overview"] = theme + " " + series["overview"]
        series["status"] = rng.choice(["Continuing", "Ended"])
        self.items[sid] = series
        self.children[vid].append(sid)
        self.children[sid] = []
        if seasons is None:
            seasons = 3 if showcase else rng.choice([1, 1, 2, 2, 3, 3, 4, 5, 6])
        for s in range(1, seasons + 1):
            season_id = _id("season", sid, s)
            season_year = min(2026, year + s - 1)
            self.items[season_id] = {"Id": season_id, "kind": "season", "Name": "Season %d" % s, "parent": sid,
                                     "view": vid, "series": sid, "index": s, "created": created, "year": season_year,
                                     "premiere": datetime.datetime(season_year, 9, 1), "overview": "",
                                     "genres": [], "tags": [], "rating": series["rating"], "people": [], "studios": []}
            self.children[sid].append(season_id)
            self.children[season_id] = []
            for e in range(1, (episodes or (8 if showcase else rng.randint(6, 13))) + 1):
                eid = _id("episode", season_id, e)
                ep_name = episode_name(e) if episode_name else \
                    rng.choice(["The %s", "%s", "A %s Apart", "Under the %s", "After the %s", "The %s Problem"]) % rng.choice(NOUNS)
                ep_created = created + datetime.timedelta(days=(s - 1) * 120 + e * 7)
                if ep_created > self.now:
                    ep_created = self.now - datetime.timedelta(hours=rng.randint(1, 500))
                ep = self._common(eid, "episode", ep_name, season_id, vid, ep_created, season_year, series["genres"],
                                  series["rating"])
                ep.update(series=sid, season=season_id, index=e, parent_index=s,
                          premiere=datetime.datetime(season_year, 9, 1) + datetime.timedelta(days=7 * (e - 1)))
                ep["people"] = ep["people"][:4]
                self.items[eid] = ep
                self.children[season_id].append(eid)

    def _seed_user_data(self):
        rng = random.Random(7)
        movies = [i for i in self.items.values() if i["kind"] == "movie"]
        for m in movies:
            if m.get("showcase"):
                continue
            r = rng.random()
            if r < 0.25:
                self._ud(m["Id"]).update(played=True, play_count=rng.randint(1, 3),
                                         last_played=self.now - datetime.timedelta(days=rng.randint(2, 600)))
            elif r < 0.29:
                self._ud(m["Id"]).update(position=int(self.runtime * rng.uniform(0.15, 0.8)),
                                         last_played=self.now - datetime.timedelta(hours=rng.randint(2, 300)))
            if rng.random() < 0.08:
                self._ud(m["Id"])["favorite"] = True
        series = [i for i in self.items.values() if i["kind"] == "series"]
        for s in series:
            if s.get("showcase") == "series":
                # S1E1-E3 watched, E4 next up, nothing resumable: playing the showcase episode starts at 0
                eps = self.episodes_of(s["Id"])
                for k, e in enumerate(eps[:3]):
                    self._ud(e["Id"]).update(played=True, play_count=1,
                                             last_played=self.now - datetime.timedelta(days=3, hours=-k))
                continue
            if s.get("showcase") or rng.random() > 0.3:
                continue
            eps = self.episodes_of(s["Id"])
            watched = rng.randint(1, max(1, len(eps) - 1))
            when = self.now - datetime.timedelta(days=rng.randint(1, 60))
            for k, e in enumerate(eps[:watched]):
                self._ud(e["Id"]).update(played=True, play_count=1, last_played=when + datetime.timedelta(minutes=k))
            if rng.random() < 0.35 and watched < len(eps):
                self._ud(eps[watched]["Id"]).update(position=int(self.runtime * rng.uniform(0.2, 0.7)),
                                                    last_played=when + datetime.timedelta(minutes=watched + 1))
            if rng.random() < 0.1:
                self._ud(s["Id"])["favorite"] = True

    def _ud(self, item_id):
        return self.user.setdefault(item_id, {"played": False, "position": 0, "favorite": False, "play_count": 0,
                                              "last_played": None})

    # ---------------------------------------------------------------- lookups
    def get(self, item_id):
        return self.items.get(norm_id(item_id))

    def showcase(self):
        found = {}
        for item in self.items.values():
            if item.get("showcase"):
                found[item["showcase"]] = item
        series = found["series"]
        season = self.items[self.children[series["Id"]][0]]
        episode = self.items[self.children[season["Id"]][0]]
        # Nixie 1.4.0 (R in a grid): three letters ending in R that start a Movies title ("Mir" of "Mirror of Avalon"), for
        # the keys matrix's "m", "i", "r" within a second (R a letter of the word, not Refresh)
        movies = sorted(self.items[i]["Name"] for i in self.children.get(found["movie"]["view"], [])
                        if self.items[i]["kind"] == "movie")
        r_word = next((n[:3] for n in movies if len(n) > 3 and n[:3].isalpha() and n[2] in "rR" and n[0] not in "rR"
                       and not n.startswith("The ")), None)
        return {"movie": {"id": found["movie"]["Id"], "name": found["movie"]["Name"],
                          "library": self.items[found["movie"]["view"]]["Name"], "r_word": r_word},
                "series": {"id": series["Id"], "name": series["Name"], "library": self.items[series["view"]]["Name"]},
                "season": {"id": season["Id"], "name": season["Name"]},
                "episode": {"id": episode["Id"], "name": episode["Name"], "index": 1},
                # repo polish: optional, as a showcase manifest (FAKESERVER_SHOWCASE) may have neither
                "anime": {"id": found["anime"]["Id"], "name": found["anime"]["Name"],
                          "library": self.items[found["anime"]["view"]]["Name"]} if "anime" in found else None,
                "documentary": {"id": found["documentary"]["Id"], "name": found["documentary"]["Name"],
                                "library": self.items[found["documentary"]["view"]]["Name"]} if "documentary" in found else None,
                "views": [self.items[v]["Name"] for v in self.views],
                # Nixie 1.13 (D1): each view's kind (Home's "New films" and "New shows" are of the film and show libraries;
                # another kind keeps its own "New in" row)
                "view_kinds": {self.items[v]["Name"]: self.items[v]["collection"] for v in self.views},
                # UXCAP: the collections (FAKESERVER_COLLECTIONS) and the big library (FAKESERVER_BIG_LIBRARY), when on
                "collections": [{"id": b, "name": self.items[b]["Name"], "count": len(self.children[b]),
                                 "first": self.items[self.children[b][0]]["Name"]}
                                for v in self.views if self.items[v].get("collection") == "boxsets" for b in self.children[v]],
                # (Nixie 1.7.5, g3: its first and last titles by name, as a library sorted by name shows them)
                "big": [{"name": self.items[v]["Name"], "count": len(self.children[v]),
                         "first": self.items[self.children[v][0]]["Name"] if self.children[v] else None,
                         "last": self.items[self.children[v][-1]]["Name"] if self.children[v] else None} for v in self.views
                        if self.items[v]["Name"] == "Archive"],
                # season speed: the big series (FAKESERVER_BIG_SERIES), None when off
                "big_series": self.big_series_fixture(),
                "overlap": self.overlap,   # the overlap hunt's titles (FAKESERVER_OVERLAP), null when off
                "long_episode": self.long_episode,   # Nixie 1.23.1: null unless FAKESERVER_LONG_EPISODE
                # Nixie 1.7.5 (the basics gate): the real-shaped titles (FAKESERVER_REAL_SHAPE), None when off
                "real_shape": self.real_shape_fixture(),
                # Nixie 1.13 (F5, See all): how long the Home rows' whole lists are (their rows read 12 and 24 of them)
                "rows": {"resume": self.resume(10 ** 6)["TotalRecordCount"],
                         "next_up": self.next_up(10 ** 6, rewatching=True)["TotalRecordCount"]}}

    def episodes_of(self, series_id, season_id=None):
        out = []
        for season in self.children.get(series_id, []):
            if season_id and season != season_id:
                continue
            out.extend(self.items[e] for e in self.children.get(season, []))
        return out

    def descendants(self, item_id):
        out = []
        stack = list(reversed(self.children.get(item_id, [])))
        while stack:
            cid = stack.pop()
            out.append(self.items[cid])
            stack.extend(reversed(self.children.get(cid, [])))
        return out

    @staticmethod
    def sort_name(item):
        name = item["Name"]
        # Jellyfin's own sort names: episodes and seasons by their numbers, so SortName lists them in order
        if item["kind"] == "episode":
            return "%03d - %04d - %s" % (item["parent_index"], item["index"], name.lower())
        if item["kind"] == "season":
            return "%04d" % item["index"]
        for article in ("The ", "A ", "An "):
            if name.startswith(article) and item["kind"] in ("movie", "series"):
                # Jellyfin strips leading articles; the showcase names keep theirs ("A ...") to sort first
                return name[len(article):].lower() if article != "A " else " " + name.lower()
        return name.lower()

    def runtime_of(self, item):
        """repo polish: an item's runtime as its page shows it: the showcase manifest's "runtime" (a film's, or a series'
        for its episodes) when it gives one, else the test video's. Playback still streams the test video."""
        minutes = item.get("runtime_minutes")
        if minutes is None and item.get("series"):
            minutes = self.items[item["series"]].get("runtime_minutes")
        return int(minutes * 60 * TICKS) if minutes else self.runtime

    # ---------------------------------------------------------------- user data
    def user_data(self, item):
        iid = item["Id"]
        with self.lock:
            ud = dict(self.user.get(iid) or {"played": False, "position": 0, "favorite": False, "play_count": 0,
                                             "last_played": None})
        out = {"PlaybackPositionTicks": ud["position"], "PlayCount": ud["play_count"], "IsFavorite": ud["favorite"],
               "Played": ud["played"], "Key": iid, "ItemId": iid}
        if ud["last_played"]:
            out["LastPlayedDate"] = iso(ud["last_played"])
        if ud["position"] and self.runtime:
            out["PlayedPercentage"] = round(100.0 * ud["position"] / self.runtime_of(item), 2)   # repo polish: runtime_of
        if item["kind"] in ("series", "season", "boxset"):
            eps = ([self.items[c] for c in self.children.get(iid, [])] if item["kind"] == "boxset"   # UXCAP
                   else self.episodes_of(item["series"] if item["kind"] == "season" else iid,
                                         iid if item["kind"] == "season" else None))
            unplayed = sum(1 for e in eps if not (self.user.get(e["Id"]) or {}).get("played"))
            out["UnplayedItemCount"] = unplayed
            out["Played"] = unplayed == 0
        return out

    def report(self, item_id, position_ticks=None, stopped=False):
        """A playback report: the resume point, and played once past 90 % (Jellyfin's default)."""
        item = self.get(item_id)
        if not item:
            return None
        with self.lock:
            ud = self._ud(item["Id"])
            ud["last_played"] = _utcnow()
            if position_ticks is not None:
                ud["position"] = max(0, int(position_ticks))
            if stopped and self.runtime and ud["position"] >= 0.9 * self.runtime:
                ud.update(played=True, position=0, play_count=ud["play_count"] + 1)
            elif stopped and self.runtime and ud["position"] < self.min_resume_pct / 100 * self.runtime:
                ud["position"] = 0   # Nixie 1.26.1: as Jellyfin's MinResumePct; off until POST /__harness/resume
        return item

    def set_played(self, item_id, played):
        item = self.get(item_id)
        if not item:
            return None
        targets = [item] + (self.descendants(item["Id"]) if item["kind"] in ("series", "season", "boxset") else [])
        with self.lock:
            for t in targets:
                if t["kind"] in ("movie", "episode"):
                    ud = self._ud(t["Id"])
                    ud.update(played=played, position=0, last_played=_utcnow() if played else None,
                              play_count=ud["play_count"] + 1 if played else ud["play_count"])
        return item

    def set_played_days_ago(self, item, days):
        """Nixie 1.26.1: when the item's watched episodes were last played (an hour apart, in order)."""
        for k, t in enumerate(self.episodes_of(item["Id"]) if item["kind"] == "series" else [item]):
            self._ud(t["Id"])["last_played"] = _utcnow() - datetime.timedelta(days=days) + datetime.timedelta(hours=k)

    def set_position(self, item_id, ticks):
        """The user's resume point, as Jellyfin's POST /UserItems/{id}/UserData sets it (0: out of Continue Watching)."""
        item = self.get(item_id)
        if item and item["kind"] in ("movie", "episode"):
            with self.lock:
                self._ud(item["Id"])["position"] = max(0, int(ticks))
        return item

    def set_favorite(self, item_id, favorite):
        item = self.get(item_id)
        if item:
            with self.lock:
                self._ud(item["Id"])["favorite"] = favorite
        return item

    # ---------------------------------------------------------------- DTOs
    def image_tags(self, item):
        iid, kind = item["Id"], item["kind"]
        if "art" in item:   # repo polish (showcase): only the pictures it has files for (a backdrop is BackdropImageTags)
            return {k: _tag(iid, k) for k in item["art"] if k != "Backdrop"}
        tags = {"Primary": _tag(iid, "Primary")}
        if kind in ("movie", "series"):
            tags.update(Logo=_tag(iid, "Logo"), Thumb=_tag(iid, "Thumb"), Banner=_tag(iid, "Banner"))
        if kind == "boxset":   # UXCAP
            tags.update(Thumb=_tag(iid, "Thumb"))
        for gone in item.get("omit") or ():   # the overlap hunt: an item without some of its pictures
            tags.pop(gone, None)
        return tags

    def dto(self, item, detail=False):
        from imagegen import blurhash_cached as blurhash
        iid, kind = item["Id"], item["kind"]
        types = {"view": "CollectionFolder", "movie": "Movie", "series": "Series", "season": "Season",
                 "episode": "Episode", "person": "Person", "boxset": "BoxSet",
                 # 1.5.1 fixes (BH-150-m7)
                 "video": "Video", "musicvideo": "MusicVideo", "musicalbum": "MusicAlbum", "audio": "Audio"}
        d = {"Name": item["Name"], "ServerId": self.server_id, "Id": iid, "Etag": _tag(iid, "etag")[:16],
             "DateCreated": iso(item["created"]), "CanDelete": False, "CanDownload": kind in ("movie", "episode"),
             "SortName": self.sort_name(item), "Type": "Playlist" if item.get("playlist") else types[kind], "LocationType": "Virtual" if item.get("missing") else "FileSystem",
             "IsFolder": kind in ("view", "series", "season", "boxset"), "ImageTags": {}, "BackdropImageTags": [],
             "ImageBlurHashes": {}}
        if item.get("original"):   # 1.5 search: the original title (fields=OriginalTitle)
            d["OriginalTitle"] = item["original"]
        if kind == "person":
            d.update(ImageTags={"Primary": _tag(iid, "Primary")}, PrimaryImageAspectRatio=2 / 3,
                     ImageBlurHashes={"Primary": {_tag(iid, "Primary"): blurhash(iid + "Primary")}})
            return self._showcase_images(item, d)
        if kind == "view":
            d.update(CollectionType=item["collection"], ImageTags={"Primary": _tag(iid, "Primary")},
                     PrimaryImageAspectRatio=16 / 9, ChildCount=len(self.children.get(iid, [])),
                     ImageBlurHashes={"Primary": {_tag(iid, "Primary"): blurhash(iid + "Primary")}},
                     Path="/media/%s" % item["Name"].lower(), ParentId=None)
            return self._showcase_images(item, d)
        tags = self.image_tags(item)
        d["ImageTags"] = tags
        # 1.22: FAKESERVER_NO_BLURHASH=1: no blurred previews, as Silo sends none
        d["ImageBlurHashes"] = {k: {v: blurhash(iid + k)} for k, v in tags.items()} if os.environ.get("FAKESERVER_NO_BLURHASH") != "1" else {}
        d["ParentId"] = item["parent"]
        d["UserData"] = self.user_data(item)
        d["PremiereDate"] = iso(item["premiere"])
        d["ProductionYear"] = item["year"]
        d["OfficialRating"] = item["rating"]
        d["Genres"] = item["genres"]
        d["GenreItems"] = [{"Name": g, "Id": _id("genre", g)} for g in item["genres"]]
        d["Tags"] = item["tags"]
        d["Overview"] = item["overview"]
        if kind == "boxset":   # UXCAP: Jellyfin's BoxSet: a folder of films, with a backdrop
            d.update(PrimaryImageAspectRatio=2 / 3, ChildCount=len(self.children.get(iid, [])),
                     MediaType="Video" if item.get("playlist") else "Unknown",   # 1.4.0: a video playlist, as Jellyfin says
                     BackdropImageTags=[_tag(iid, "Backdrop")], CommunityRating=None)
            d["ImageBlurHashes"]["Backdrop"] = {d["BackdropImageTags"][0]: blurhash(iid + "Backdrop")}
            d.pop("CommunityRating")
        if kind in ("movie", "series", "episode"):
            d["CommunityRating"] = item["community"]
            d["BackdropImageTags"] = [_tag(iid, "Backdrop")] if kind != "episode" else []
            if d["BackdropImageTags"]:
                d["ImageBlurHashes"]["Backdrop"] = {d["BackdropImageTags"][0]: blurhash(iid + "Backdrop")}
        if kind in ("video", "musicvideo", "audio", "musicalbum"):   # 1.5.1 fixes (BH-150-m7)
            d.update(MediaType={"audio": "Audio", "musicalbum": "Unknown"}.get(kind, "Video"), RunTimeTicks=self.runtime_of(item),
                     PrimaryImageAspectRatio=1.0 if kind in ("audio", "musicalbum") else 16 / 9,
                     IsFolder=kind == "musicalbum")
            if kind == "audio":
                d.update(AlbumId=item["album"], Album=item["album_name"])
        if kind == "movie":
            d.update(CriticRating=item["critic"], PrimaryImageAspectRatio=2 / 3, MediaType="Video",
                     VideoType="VideoFile", RunTimeTicks=self.runtime_of(item), Container="mkv", HasSubtitles=True,
                     Width=1280, Height=720, IsHD=True)
        elif kind == "series":
            d.update(PrimaryImageAspectRatio=2 / 3, Status=item["status"], AirDays=["Sunday"],
                     RunTimeTicks=self.runtime_of(item), ChildCount=len(self.children.get(iid, [])),
                     RecursiveItemCount=len(self.episodes_of(iid)), MediaType="Unknown")
            if item["status"] == "Ended":
                d["EndDate"] = iso(datetime.datetime(min(2026, item["year"] + 4), 6, 1))
        elif kind in ("season", "episode"):
            series = self.items[item["series"]]
            d.update(SeriesId=series["Id"], SeriesName=series["Name"], SeriesPrimaryImageTag=_tag(series["Id"], "Primary"),
                     ParentBackdropItemId=series["Id"], ParentBackdropImageTags=[_tag(series["Id"], "Backdrop")],
                     ParentLogoItemId=series["Id"], ParentLogoImageTag=_tag(series["Id"], "Logo"),
                     ParentThumbItemId=series["Id"], ParentThumbImageTag=_tag(series["Id"], "Thumb"),
                     IndexNumber=item["index"])
            if kind == "season":
                d.update(PrimaryImageAspectRatio=2 / 3, ChildCount=len(self.children.get(iid, [])), MediaType="Unknown")
            else:
                season = self.items[item["season"]]
                d.update(SeasonId=season["Id"], SeasonName=season["Name"], ParentIndexNumber=item["parent_index"],
                         PrimaryImageAspectRatio=16 / 9, MediaType="Video", VideoType="VideoFile",
                         RunTimeTicks=self.runtime_of(item), Container="mkv", HasSubtitles=True, Width=1280, Height=720)
        if detail:
            d["People"] = item["people"]
            d["Studios"] = [{"Name": s, "Id": _id("studio", s)} for s in item["studios"]]
            d["ProviderIds"] = {"Tmdb": str(int(iid[:6], 16)), "Imdb": "tt%07d" % (int(iid[6:12], 16) % 10000000)}
            if kind == "episode" and os.environ.get("FAKESERVER_NO_EPISODE_IDS") == "1":
                d["ProviderIds"] = {}   # many episodes of a Silo server have no id of their own (a watch party knows them by their show)
            smartdata.detail(self, d, item)   # 1.6 collections: TmdbCollection, a box set's Tmdb, ProductionLocations
            d["ExternalUrls"] = []
            d["Taglines"] = [item["tagline"]] if item.get("tagline") else []
            # Nixie 1.3.1: the showcase movie has a YouTube trailer (the app plays it in its theatre window from the fake
            # server's own page, GET /__harness/trailer/<id>: no run ever contacts YouTube)
            d["RemoteTrailers"] = [{"Url": self.trailer_url or "https://www.youtube.com/watch?v=" + TRAILER_ID, "Name": "Trailer"}] \
                if item.get("showcase") == "movie" and not self.trailer_none else []
            d["LockedFields"] = []
            d["LockData"] = False
            d["Path"] = self.path(item)
            if kind in ("movie", "episode"):
                d["Chapters"] = self.chapters(item)
        return self._showcase_images(item, d)

    def _showcase_images(self, item, d):
        """repo polish (showcase): an item of the showcase manifest advertises only the pictures it has files for (its own,
        and its series' for a season or an episode), so the app never asks for a generated one. Others are unchanged."""
        if "Backdrop" in (item.get("omit") or ()):   # the overlap hunt
            d["BackdropImageTags"] = []
            d["ImageBlurHashes"].pop("Backdrop", None)
        if "Logo" in ((self.items.get(item.get("series") or "") or {}).get("omit") or ()):
            d.pop("ParentLogoItemId", None)
            d.pop("ParentLogoImageTag", None)
        if "art" not in item:
            return d
        art = item["art"]
        if not art.get("Primary"):
            d["ImageTags"].pop("Primary", None)
        if "BackdropImageTags" in d and not art.get("Backdrop"):
            d["BackdropImageTags"] = []
        series = self.items.get(item.get("series") or "")
        if series:
            sart = series.get("art") or {}
            for kind, keys in (("Primary", ("SeriesPrimaryImageTag",)), ("Logo", ("ParentLogoItemId", "ParentLogoImageTag")),
                               ("Thumb", ("ParentThumbItemId", "ParentThumbImageTag")),
                               ("Backdrop", ("ParentBackdropItemId", "ParentBackdropImageTags"))):
                if not sart.get(kind):
                    for key in keys:
                        d.pop(key, None)
        d["ImageBlurHashes"] = {k: v for k, v in d.get("ImageBlurHashes", {}).items()
                                if (k == "Backdrop" and d.get("BackdropImageTags")) or k in d.get("ImageTags", {})}
        for chapter in d.get("Chapters") or []:
            chapter.pop("ImageTag", None)
        return d

    # 1.5 season: Jellyfin sends only the image types a request asks for (EnableImageTypes; EnableImages=false: none): an
    # item's own ImageTags and backdrops, and those it inherits from its show (ParentLogo..., ParentBackdrop..., ParentThumb...).
    # Without the parameter, every type (Jellyfin's default). This fake sent the show's logo tag in every list, so it never
    # showed that a list asked without Logo gave a season page a header that changed a moment after opening (review M1).
    PARENT_IMAGES = {"logo": ("ParentLogoItemId", "ParentLogoImageTag"), "backdrop": ("ParentBackdropItemId", "ParentBackdropImageTags"),
                     "thumb": ("ParentThumbItemId", "ParentThumbImageTag")}

    @classmethod
    def keep_image_types(cls, d, query):
        enable = [v.lower() for v in query.get("enableimages", [])]
        asked = [t.strip().lower() for v in query.get("enableimagetypes", []) for t in v.split(",") if t.strip()]
        if "false" in enable:
            asked, limited = [], True
        else:
            limited = bool(asked)
        if not limited or not isinstance(d, dict):
            return d
        d["ImageTags"] = {k: v for k, v in (d.get("ImageTags") or {}).items() if k.lower() in asked}
        d["ImageBlurHashes"] = {k: v for k, v in (d.get("ImageBlurHashes") or {}).items() if k.lower() in asked}
        if "backdrop" not in asked:
            d["BackdropImageTags"] = []
        for kind, fields in cls.PARENT_IMAGES.items():
            if kind not in asked:
                for field in fields:
                    d.pop(field, None)
        return d
    # end 1.5 season

    def path(self, item):
        kind = item["kind"]
        if kind == "movie":
            view = self.items[item["view"]]["Name"].lower()
            return "/media/%s/%s (%d)/%s (%d).mkv" % (view, item["Name"], item["year"], item["Name"], item["year"])
        if kind == "episode":
            series = self.items[item["series"]]
            return "/media/%s/%s/Season %02d/%s S%02dE%02d.mkv" % (
                self.items[item["view"]]["Name"].lower(), series["Name"], item["parent_index"], series["Name"],
                item["parent_index"], item["index"])
        if kind == "series":
            return "/media/%s/%s" % (self.items[item["view"]]["Name"].lower(), item["Name"])
        return ""

    def chapters(self, item):
        names = ["Opening", "The Arrival", "Complications", "Turning Point", "Confrontation", "Credits"]
        # FAKE_CHAPTERS=24 (Nixie 1.18): a real-shape item for the chapter column's scrolling and the bulbs' merging
        count = int(os.environ.get("FAKE_CHAPTERS", "0") or 0)
        if count > len(names):
            names = names[:1] + ["Chapter %d: A Rather Long Chapter Title Number %d" % (k + 1, k + 1) for k in range(1, count - 1)] + ["Credits"]
        step = self.runtime // len(names)
        return [{"StartPositionTicks": k * step, "Name": n, "ImageTag": _tag(item["Id"], "Chapter%d" % k),
                 "ImageDateModified": iso(item["created"])} for k, n in enumerate(names)]

    def segments(self, item):
        """Intro and credits as MediaSegments: episodes have both, movies only credits."""
        rt = self.runtime
        out = []
        if item["kind"] == "episode":
            out.append({"Id": _id("seg", item["Id"], "intro"), "ItemId": item["Id"], "Type": "Intro",
                        "StartTicks": 10 * TICKS, "EndTicks": 40 * TICKS})
        if item["kind"] in ("episode", "movie"):
            end = rt - int(self.outro_after * TICKS)
            out.append({"Id": _id("seg", item["Id"], "outro"), "ItemId": item["Id"], "Type": "Outro",
                        "StartTicks": max(0, end - int(self.outro_seconds * TICKS)), "EndTicks": end})
        return out

    # ---------------------------------------------------------------- queries
    def query(self, q, silo=None):
        """GET /Items: q holds lower-cased keys with lists of values. silo (Nixie 1.9.1, the "silo" profile; None: Jellyfin):
        {"cap": rows per page, "default": rows with no Limit, "delta": honour|ignore|refuse for MinDateLastSaved*,
        "compound": more than the first SortBy key counts}; jellycompat-api.md 267-284, 409-411. A refused read raises Refused."""
        def one(key, default=None):
            v = q.get(key)
            return v[0] if v else default

        def many(key):
            return [x for v in q.get(key, []) for x in v.split(",") if x]

        def flag(key):
            v = one(key)
            return None if v is None else v.lower() == "true"

        types = {t.lower() for t in many("includeitemtypes")}
        exclude = {t.lower() for t in many("excludeitemtypes")}
        recursive = flag("recursive") or False
        parent = norm_id(one("parentid"))
        ids = [norm_id(i) for i in many("ids")]
        term = (one("searchterm") or "").lower()

        if silo:
            if silo.get("delta") == "refuse" and (one("mindatelastsaved") or one("mindatelastsavedforuser")):
                raise Refused(400)
        if ids:
            pool = [self.items[i] for i in ids if i in self.items]
        elif parent:
            if parent not in self.items:
                return {"Items": [], "TotalRecordCount": 0, "StartIndex": 0}
            pool = self.descendants(parent) if recursive else [self.items[c] for c in self.children.get(parent, [])]
        elif recursive or term:
            pool = [d for v in self.views for d in self.descendants(v)] + list(self.people.values()) +                 [self.items[i] for i in self.loose]   # 1.5.1 fixes (BH-150-m7)
        else:
            pool = [self.items[v] for v in self.views]

        kind_of = {"movie": "movie", "series": "series", "season": "season", "episode": "episode",
                   "person": "person", "collectionfolder": "view", "boxset": "boxset",
                   "playlist": "boxset",   # 1.4.0: the fake's playlist is a boxset-like item (Type Playlist)
                   "video": "video", "musicvideo": "musicvideo", "musicalbum": "musicalbum", "audio": "audio"}   # 1.5.1 fixes
        # UXCAP: a film in a collection is under two views; a recursive pool lists it once
        seen = set()
        pool = [i for i in pool if not (i["Id"] in seen or seen.add(i["Id"]))]
        if types:
            wanted = {kind_of.get(t) for t in types}
            pool = [i for i in pool if i["kind"] in wanted]
            # 1.6 collections: as Jellyfin, BoxSet lists box sets and Playlist playlists (the fake keeps both as "boxset")
            if "boxset" in wanted and not ({"boxset", "playlist"} <= types):
                pool = [i for i in pool if i["kind"] != "boxset" or bool(i.get("playlist")) == ("playlist" in types)]
        elif term:
            pool = [i for i in pool if i["kind"] in ("movie", "series", "episode", "person", "boxset")]
        else:
            pool = [i for i in pool if i["kind"] != "person"]
        if silo:   # no playlists on Silo (jellycompat-api.md 1038): none is listed
            pool = [i for i in pool if not i.get("playlist")]
        if exclude:
            gone = {kind_of.get(t) for t in exclude}
            pool = [i for i in pool if i["kind"] not in gone]
        # Nixie 1.8.1 (BH-175-q4): only what the server saved since (Jellyfin's MinDateLastSaved: a title added, whatever its
        # DateCreated, or changed); the fake answered every title, so no harness run took the index's read of a change
        honour = not silo or silo.get("delta") == "honour"   # the contract is silent: "ignore" is the silo profile's default
        saved_since = self.parse_date(one("mindatelastsaved")) if honour else None
        if saved_since is not None:
            pool = [i for i in pool if self.saved_at(i) >= saved_since]
        # Nixie 1.9 (the index's load): MinDateLastSavedForUser as 10.11.11 and 12.4.0 answer it (tools\qa-servers\
        # live-user-data-since.ps1): by the title's own save date, not the user's data (a film marked played a minute ago
        # isn't among them), so a client can't take it for the user's marks
        saved_for_user = self.parse_date(one("mindatelastsavedforuser")) if honour else None
        if saved_for_user is not None:
            pool = [i for i in pool if self.saved_at(i) >= saved_for_user]
        # Nixie 1.21 (calendar): MinPremiereDate and MaxPremiereDate, both ends kept; an episode with no file isn't listed (as a user who
        # hasn't "Display missing episodes within seasons" on)
        first, last = self.parse_date(one("minpremieredate")), self.parse_date(one("maxpremieredate"))
        if first is not None or last is not None:
            pool = [i for i in pool if i.get("premiere") and not i.get("missing") and (first is None or i["premiere"] >= first) and (last is None or i["premiere"] <= last)]
        # 1.5 search: matched as 12.4 matches (search.py), not as one plain substring of the name
        raw_term = one("searchterm") or ""
        # 1.5 search: a person's titles (/Items?personIds=)
        person_ids = {norm_id(p) for p in many("personids")}
        if person_ids:
            pool = [i for i in pool if any(norm_id(p.get("Id")) in person_ids for p in i.get("people") or [])]
        for key, field in (("genres", "genres"), ("tags", "tags")):
            if silo and key == "tags":
                continue   # populated tag facets are outside Silo's subset (jellycompat-api.md 409-411): the filter is ignored
            values = {x for v in q.get(key, []) for x in v.split("|") if x}
            if values:
                pool = [i for i in pool if values & set(i.get(field) or [])]
        years = {int(y) for y in many("years") if y.isdigit()}
        if years:
            pool = [i for i in pool if i.get("year") in years]
        ratings = set(x for v in q.get("officialratings", []) for x in v.split("|") if x)
        if ratings:
            pool = [i for i in pool if i.get("rating") in ratings]
        filters = {f.lower() for f in many("filters")}
        if flag("isfavorite") or "isfavorite" in filters:
            pool = [i for i in pool if (self.user.get(i["Id"]) or {}).get("favorite")]
        if flag("isplayed") is True or "isplayed" in filters:
            pool = [i for i in pool if self.user_data(i).get("Played")]
        if flag("isplayed") is False or "isunplayed" in filters:
            pool = [i for i in pool if not self.user_data(i).get("Played")]
        if "isresumable" in filters:
            pool = [i for i in pool if (self.user.get(i["Id"]) or {}).get("position")]
        if many("mediatypes"):
            if "video" in {m.lower() for m in many("mediatypes")}:
                pool = [i for i in pool if i["kind"] in ("movie", "episode")]
        if one("namestartswith"):
            prefix = one("namestartswith").lower()
            pool = [i for i in pool if self.sort_name(i).lstrip().startswith(prefix)]
        start = self.int_of(one("startindex"), 0)
        limit = self.int_of(one("limit"), None)
        sort_keys = many("sortby")
        if silo:
            # jellycompat-api.md 267-284: a series or season's children and Ids with a filter/search/sort get a 1,000-row
            # page when no Limit is sent, every other /Items read 24; an explicit Limit is capped at 1,000
            cap = silo.get("cap") or 1000
            if limit is None:
                parent_kind = (self.items.get(parent) or {}).get("kind") if parent else None
                if parent_kind in ("series", "season") or (ids and (term or sort_keys)):
                    limit = cap
                elif not ids:
                    limit = silo.get("default") or 24
            else:
                limit = min(max(limit, 0), cap)
            sort_keys = [k for k in sort_keys if k.lower() != "criticrating"]   # not served without the plugin (339-348)
            if not silo.get("compound"):
                sort_keys = sort_keys[:1]
        if term:
            # 1.5 search: by score, then sort name (12.4 ignores sortBy when searching); at most three times the limit
            pool = self.search.rank(pool, raw_term, self.sort_name, limit)
        elif not (all(i["kind"] == "view" for i in pool) and not many("sortby")):   # views keep their order
            # Nixie 1.12.3: each key its own direction, as Jellyfin pairs SortBy with SortOrder (one direction: every key's)
            pool = self.sort(pool, sort_keys, ",".join(many("sortorder")) or "Ascending")
        total = len(pool)
        page = pool[start:start + limit if limit is not None else None]
        # 1.5 search (review m5): SortName and OriginalTitle only when asked for (fields=), as Jellyfin answers: a client
        # that stops asking for them sees them go
        fields = {f.lower() for f in many("fields")}
        # 1.6 collections: ProviderIds, Studios, People and ProductionLocations only when asked for (smartdata.with_fields)
        return {"Items": [smartdata.with_fields(self, self.with_fields(self.dto(i), fields), i, fields) for i in page],
                "TotalRecordCount": total, "StartIndex": start}

    @staticmethod
    def with_fields(d, fields):
        """1.5 search: a /Items answer's item: the optional fields Jellyfin sends only when asked for."""
        if "sortname" not in fields:
            d.pop("SortName", None)
        if "originaltitle" not in fields:
            d.pop("OriginalTitle", None)
        return d

    # 1.5 search ---------------------------------------------------------------------------------------------------
    def hints(self, q):
        """GET /Search/Hints: None for a missing term (the server's 400), else its answer (one limit, people in)."""
        term = (q.get("searchterm") or [""])[0]
        if not term.strip():
            return None
        include_people = (q.get("includepeople") or ["true"])[0].lower() != "false"
        kinds = {"movie", "series", "season", "episode", "boxset", "video", "musicvideo", "musicalbum", "audio"} |             ({"person"} if include_people else set())   # 1.5.1 fixes (BH-150-m7): videos and music too, as Jellyfin
        pool = [i for i in self.items.values() if i["kind"] in kinds]
        limit = self.int_of((q.get("limit") or [None])[0], None)
        ranked = self.search.rank(pool, term, self.sort_name, None)
        if limit is not None:
            ranked = ranked[:limit]
        return {"SearchHints": [search_mod.hint(self, i) for i in ranked], "TotalRecordCount": len(ranked)}

    def persons(self, q, cap=None):
        """GET /Persons: people whose name holds the term (all of them without one)."""
        term = (q.get("searchterm") or [""])[0]
        pool = list(self.people.values())
        if term.strip():
            c = search_mod.clean(term)
            pool = [p for p in pool if c and c in search_mod.clean(p["Name"])]
        pool.sort(key=lambda p: p["Name"].lower())
        limit = self.int_of((q.get("limit") or [None])[0], None)
        if cap:
            limit = cap if limit is None else min(limit, cap)
        page = pool[:limit] if limit is not None else pool
        return {"Items": [self.dto(p) for p in page], "TotalRecordCount": len(pool), "StartIndex": 0}

    @staticmethod
    def int_of(value, default):
        try:
            return int(value)
        except (TypeError, ValueError):
            return default

    def sort(self, pool, keys, order):
        """The pool in the keys' order. order: "Ascending", "Descending", or one per key ("Descending,Ascending"), as Jellyfin
        pairs them (Nixie 1.12.3: the library's pages in the kept sort, its ties by title): a key without its own direction takes
        the first one."""
        keys = [k.lower() for k in keys] or ["sortname"]
        orders = [o.strip().lower() for o in (order or "Ascending").split(",") if o.strip()] or ["ascending"]

        def value(i, k):
            ud = self.user.get(i["Id"]) or {}
            if k in ("sortname", "name"):
                return self.sort_name(i)
            if k == "datecreated":
                return i["created"].timestamp()
            if k == "premieredate":
                return i.get("premiere", i["created"]).timestamp()
            if k == "productionyear":
                return i.get("year") or 0
            if k == "communityrating":
                return i.get("community") or 0
            if k == "criticrating":
                return i.get("critic") or 0
            if k == "runtime":   # Nixie 1.12.3
                return self.runtime_of(i) if i["kind"] in ("movie", "series", "episode", "video", "musicvideo", "audio") else 0
            if k == "dateplayed" or k == "datelastcontentadded":
                return (ud.get("last_played") or datetime.datetime(1970, 1, 1)).timestamp()
            if k == "playcount":
                return ud.get("play_count", 0)
            if k in ("indexnumber", "parentindexnumber"):
                return (i.get("parent_index") or 0, i.get("index") or 0)
            if k == "random":
                return random.random()
            return 0

        # a stable sort per key, the last key first: each key's own direction, the earlier keys deciding
        out = list(pool)
        for n in range(len(keys) - 1, -1, -1):
            descending = (orders[n] if n < len(orders) else orders[0]).startswith("desc")
            out.sort(key=lambda i, k=keys[n]: value(i, k), reverse=descending)
        return out

    # Nixie 1.13 (F5, See all): start, as Jellyfin's StartIndex (See all reads past the row's 12 in pages from it)
    def resume(self, limit=12, media_video=True, parent=None, start=0):
        pool = [i for i in self.items.values() if i["kind"] in ("movie", "episode")
                and (self.user.get(i["Id"]) or {}).get("position")]
        if parent:
            allowed = {d["Id"] for d in self.descendants(norm_id(parent))}
            pool = [i for i in pool if i["Id"] in allowed]
        pool.sort(key=lambda i: self.user[i["Id"]].get("last_played") or datetime.datetime(1970, 1, 1), reverse=True)
        return {"Items": [self.dto(i) for i in pool[start:start + limit]], "TotalRecordCount": len(pool), "StartIndex": start}

    # Nixie 1.13 (F5, See all): start, as Jellyfin's StartIndex (See all reads past the row's 24 in pages from it)
    def next_up(self, limit=24, series_id=None, rewatching=False, start=0):
        rows = []
        never = datetime.datetime(1970, 1, 1)
        for s in self.items.values():
            if s["kind"] != "series" or (series_id and s["Id"] != norm_id(series_id)):
                continue
            eps = self.episodes_of(s["Id"])
            ud = [self.user.get(e["Id"]) or {} for e in eps]
            last = None
            for k, e in enumerate(eps):
                if ud[k].get("played"):
                    last = k
            # sg-cw: EnableRewatching, as Jellyfin's TVSeriesManager: also the next *watched* episode after the one last
            # played (by date), so a show watched again comes back; both candidates sorted by their last-played date
            if rewatching and last is not None:
                played = [k for k in range(len(eps)) if ud[k].get("played")]
                recent = max(played, key=lambda k: (ud[k].get("last_played") or never, k))
                again = next((k for k in range(recent + 1, len(eps)) if ud[k].get("played") and not ud[k].get("position")), None)
                if again is not None:
                    rows.append((ud[recent].get("last_played") or never, eps[again]))
            if last is None or last + 1 >= len(eps):
                if series_id and last is None and eps:
                    rows.append((never, eps[0]))
                continue
            nxt = eps[last + 1]
            if ud[last + 1].get("position"):
                continue   # resumable: in Continue Watching instead (EnableResumable=false)
            rows.append((ud[last].get("last_played") or never, nxt))
        rows.sort(key=lambda r: r[0], reverse=True)
        return {"Items": [self.dto(e) for _, e in rows[start:start + limit]], "TotalRecordCount": len(rows), "StartIndex": start}

    def latest(self, parent, limit=16, fields=()):
        # Nixie 1.14 (the review of D1, Major 1): as Jellyfin, a show with new episodes comes as its series, ordered by its newest
        # episode's date added, and says that date (DateLastMediaAdded) only when the request's fields ask for it
        view = self.get(parent)
        if not view or view["kind"] != "view":
            return []
        kids = [self.items[c] for c in self.children[view["Id"]]]

        def newest(s):
            eps = self.episodes_of(s["Id"]) if s["kind"] == "series" else []
            return max((e["created"] for e in eps), default=s["created"])
        kids.sort(key=newest, reverse=True)
        asked = {f.lower() for f in fields}
        out = []
        for i in kids[:limit]:
            d = smartdata.with_fields(self, self.dto(i), i, asked)   # 1.14 (Minor 3): ProviderIds only when asked
            if i["kind"] == "series" and "datelastmediaadded" in asked:
                d["DateLastMediaAdded"] = iso(newest(i))
            out.append(d)
        return out

    def similar(self, item_id, limit=12):
        item = self.get(item_id)
        if not item or not item.get("view"):
            return {"Items": [], "TotalRecordCount": 0, "StartIndex": 0}
        if item["kind"] in ("season", "episode"):
            item = self.items[item["series"]]
        peers = [self.items[c] for c in self.children[item["view"]] if c != item["Id"]]
        genres = set(item.get("genres") or [])
        peers.sort(key=lambda p: (-len(genres & set(p.get("genres") or [])), self.sort_name(p)))
        return {"Items": [self.dto(p) for p in peers[:limit]], "TotalRecordCount": len(peers), "StartIndex": 0}

    def filters(self, parent):
        pool = self.descendants(norm_id(parent)) if parent else [i for i in self.items.values() if i["kind"] != "person"]
        pool = [i for i in pool if i["kind"] in ("movie", "series")]
        return {"Genres": sorted({g for i in pool for g in i["genres"]}),
                "Tags": sorted({t for i in pool for t in i["tags"]}),
                "OfficialRatings": sorted({i["rating"] for i in pool}),
                "Years": sorted({i["year"] for i in pool}, reverse=True)}

    def seasons(self, series_id):
        s = self.get(series_id)
        kids = [self.items[c] for c in self.children.get(s["Id"], [])] if s else []
        return {"Items": [self.dto(k) for k in kids], "TotalRecordCount": len(kids), "StartIndex": 0}

    def episodes(self, series_id, season_id=None, start=0, limit=None, cap=None):
        s = self.get(series_id)
        eps = self.episodes_of(s["Id"], norm_id(season_id) or None) if s else []
        if cap:   # the silo profile: a 1,000-row page with no Limit, an explicit Limit capped at 1,000, Limit=0 only the count
            limit = cap if limit is None else min(limit, cap)
            page = eps[start:start + limit]
            return {"Items": [self.dto(e) for e in page], "TotalRecordCount": len(eps), "StartIndex": start}
        page = eps[start:start + limit if limit else None]
        return {"Items": [self.dto(e) for e in page], "TotalRecordCount": len(eps), "StartIndex": start}

    def counts(self):
        kinds = {}
        for i in self.items.values():
            kinds[i["kind"]] = kinds.get(i["kind"], 0) + 1
        return kinds


class Refused(Exception):
    """The silo profile refuses a read (the HTTP status in .status)."""
    def __init__(self, status):
        super().__init__(status)
        self.status = status


def _utcnow():
    return datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)


def new_guid():
    return uuid.uuid4().hex
