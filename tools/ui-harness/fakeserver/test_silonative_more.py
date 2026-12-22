"""Nixie 1.13 (silo2): silonative_more.py's routes, shaped as the OpenAPI says and as the local Silo QA server answered (2026-12-09).
Standard library only:

    python -B -m unittest discover -s tools/ui-harness/fakeserver -p "test_silonative_more.py"
"""
import datetime
import json
import os
import sys
import unittest
import urllib.parse

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import silonative_items  # noqa: E402
from test_silonative import MAIN, Native  # noqa: E402

KIDS = {"X-Profile-Id": "prof-kids"}


class ShelfTests(Native):
    """Watch tonight, Popular and Recently added: one page of cards each, less what the profile marked Not interested."""

    def setUp(self):
        self.tok = self.token()
        self.srv.native_not_interested.clear()

    def test_each_row_is_a_page_of_cards_and_watch_tonight_says_if_its_cold(self):
        for path, most in (("watch-tonight", 20), ("popular", 50), ("recently-added", 50)):
            status, body, _ = self.get("/api/v2/recommendations/%s?limit=5&image_size=medium&backdrop_width=1920" % path, self.tok)
            self.assertEqual(200, status, body)
            self.assertEqual(5, len(body["items"]))
            card = body["items"][0]
            self.assertIn(card["type"], ("movie", "series"))
            self.assertEqual({"played", "is_favorite", "in_watchlist", "not_interested"} - set(card["user_state"]), set())
            self.assertEqual(path == "watch-tonight", "is_cold" in body)
            self.problem(self.get("/api/v2/recommendations/%s?limit=%d" % (path, most + 1), self.tok), 422, "validation_failed")
            self.problem(self.get("/api/v2/recommendations/%s?Limit=5" % path, self.tok), 422, "validation_failed")

    def test_wt_episodes_sends_several_episodes_of_a_show_and_posterless_drops_the_poster(self):
        os.environ["FAKESERVER_WT_EPISODES"] = "1"
        os.environ["FAKESERVER_POSTERLESS"] = "100"
        try:
            body = self.get("/api/v2/recommendations/watch-tonight?limit=20", self.tok)[1]
            eps = [c for c in body["items"] if c["type"] == "episode"]
            self.assertGreaterEqual(len(eps), 4)
            self.assertGreater(len(eps), len({c["series_id"] for c in eps}))   # several episodes of one show
            shows = [c for c in self.get("/api/v2/recommendations/popular?limit=5", self.tok)[1]["items"]]
            self.assertTrue(all("poster_url" not in c for c in shows))
        finally:
            os.environ.pop("FAKESERVER_WT_EPISODES")
            os.environ.pop("FAKESERVER_POSTERLESS")

    def test_recently_added_is_newest_first_and_a_mark_leaves_every_row(self):
        body = self.get("/api/v2/recommendations/recently-added?limit=10", self.tok)[1]
        added = [c["added_at"] for c in body["items"]]
        self.assertEqual(sorted(added, reverse=True), added)
        first = body["items"][0]["content_id"]
        self.assertEqual(204, self.call("/api/v2/not-interested/" + urllib.parse.quote(first, safe=""), "PUT", token=self.tok, headers=MAIN)[0])
        for path, most in (("watch-tonight", 20), ("popular", 50), ("recently-added", 50)):
            cids = [c["content_id"] for c in self.get("/api/v2/recommendations/%s?limit=%d" % (path, most), self.tok)[1]["items"]]
            self.assertNotIn(first, cids, path)

    def test_the_modes(self):
        self.modes(native_shelves="off")
        self.problem(self.get("/api/v2/recommendations/popular", self.tok), 404, "not_found")
        self.srv.silo["native_shelves"] = "down"
        self.problem(self.get("/api/v2/recommendations/watch-tonight", self.tok), 503, "service_unavailable")
        self.srv.silo["native_shelves"] = "empty"
        self.assertEqual([], self.get("/api/v2/recommendations/recently-added", self.tok)[1]["items"])

    def test_a_limited_profile_sees_only_what_its_ceiling_allows(self):
        self.modes(native_profiles="kids")
        cards = self.get("/api/v2/recommendations/popular?limit=50", self.tok, headers=KIDS)[1]["items"]
        self.assertTrue(cards)
        self.assertTrue(all(c["content_rating"] in {"G", "TV-Y", "TV-G", "TV-Y7", "TV-Y7-FV", "PG", "TV-PG"} for c in cards), cards)

    def test_favorites_lists_the_profiles_films_and_shows_newest_first(self):
        film, film_cid = self.fresh(2)
        show, show_cid = self.fresh(1, "series")
        for cid in (film_cid, show_cid):
            self.assertEqual(204, self.call("/api/v2/favorites/" + urllib.parse.quote(cid, safe=""), "PUT", token=self.tok, headers=MAIN)[0])
        self.addCleanup(lambda: [self.call("/api/v2/favorites/" + urllib.parse.quote(c, safe=""), "DELETE", token=self.tok, headers=MAIN)
                                 for c in (film_cid, show_cid)])
        body = self.get("/api/v2/favorites?limit=50&image_size=medium", self.tok)[1]
        cids = [c["content_id"] for c in body["items"]]
        self.assertLess(cids.index(show_cid), cids.index(film_cid))
        self.assertTrue(all(c["user_state"]["is_favorite"] for c in body["items"]))
        self.assertFalse(body["page"]["has_more"])


class SectionsTests(Native):
    def setUp(self):
        self.tok = self.token()

    def test_native_sections_lists_the_profiles_layout_hidden_ones_too(self):
        self.modes(native_sections="favorites,continue_watching,watchlist!,recently_added:series!")
        body = self.get("/api/v2/profile/sections/settings?scope=home", self.tok)[1]["items"]
        self.assertEqual([("favorites", False, 0), ("continue_watching", False, 1), ("watchlist", True, 2), ("recently_added", True, 3)],
                         [(s["section_type"], s["hidden"], s["position"]) for s in body])
        self.assertEqual({"media_scope": "series"}, body[3]["config"])

    def test_with_none_set_the_servers_layout_and_its_seasonal_row_stay(self):
        body = self.get("/api/v2/profile/sections/settings?scope=home", self.tok)[1]["items"]
        self.assertIn("seasonal_themed", [s["section_type"] for s in body])


class HistoryTests(Native):
    """The watch history: the profile's titles by their latest watch, newest first, in pages; Remove hides a title's watches up to now."""

    def setUp(self):
        self.tok = self.token()
        self.srv.native_cache.pop(("history-removed", "prof-main"), None)

    def read_all(self, headers=MAIN):
        out, cursor = [], ""
        while True:
            body = self.get("/api/v2/history?limit=200" + ("&cursor=" + cursor if cursor else ""), self.tok, headers)[1]
            out += body["items"]
            if not body["page"]["has_more"]:
                return out
            cursor = body["page"]["next_cursor"]

    def watch(self, item, minutes_ago=0):
        when = datetime.datetime.now() - datetime.timedelta(minutes=minutes_ago)
        with self.srv.lib.lock:
            self.srv.lib.user.setdefault(item["Id"], {}).update(played=True, play_count=1, last_played=when)
        self.addCleanup(self.srv.lib.user.pop, item["Id"], None)

    def test_the_history_is_newest_first_with_each_entrys_latest_watch(self):
        film, film_cid = self.fresh(4)
        show, show_cid = self.fresh(2, "series")
        ep = self.srv.lib.episodes_of(show["Id"])[0]
        self.watch(film, minutes_ago=5)
        self.watch(ep, minutes_ago=1)
        entries = self.read_all()
        cids = [e["content_id"] for e in entries]
        self.assertEqual([show_cid, film_cid], cids[:2])
        self.assertEqual(silonative_items.cid_of(self.srv, ep), entries[0]["watch"]["media_item_id"])
        self.assertRegex(entries[0]["watch"]["watched_at"], r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$")
        self.problem(self.get("/api/v2/history?limit=201", self.tok), 422, "validation_failed")

    def test_remove_hides_a_title_until_its_next_watch(self):
        film, film_cid = self.fresh(5)
        self.watch(film, minutes_ago=1)
        self.assertIn(film_cid, [e["content_id"] for e in self.read_all()])
        status = self.call("/api/v2/history/remove", "POST", {"targets": [{"content_id": film_cid, "scope": "item"}]}, token=self.tok, headers=MAIN)[0]
        self.assertEqual(204, status)
        self.assertNotIn(film_cid, [e["content_id"] for e in self.read_all()])
        self.srv.lib.user[film["Id"]]["last_played"] = datetime.datetime.now() + datetime.timedelta(minutes=1)
        self.assertIn(film_cid, [e["content_id"] for e in self.read_all()])

    def test_remove_checks_its_body_and_the_modes(self):
        _, film_cid = self.film(0)
        for bad in ({}, {"targets": []}, {"targets": [{"content_id": film_cid, "scope": "all"}]}, {"targets": [film_cid]},
                    {"targets": [{"content_id": film_cid}], "extra": 1}):
            self.problem(self.call("/api/v2/history/remove", "POST", bad, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.problem(self.call("/api/v2/history/remove", "POST", {"targets": [{"content_id": "movie-tmdb-nope"}]}, token=self.tok, headers=MAIN),
                     404, "not_found")
        self.modes(native_history="refuse")
        self.problem(self.call("/api/v2/history/remove", "POST", {"targets": [{"content_id": film_cid}]}, token=self.tok, headers=MAIN),
                     403, "permission_denied")
        self.srv.silo["native_history"] = "down"
        self.problem(self.get("/api/v2/history", self.tok), 503, "service_unavailable")
        with open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8") as f:
            routes = {json.loads(line).get("route") for line in f}
        self.assertLessEqual({"native-history", "native-history-remove"}, routes)


class AudioPrefTests(Native):
    """A show's kept audio: GET 404 until set, PUT 204 with Silo's body, DELETE 204, each profile its own; a film's is 404."""

    def setUp(self):
        self.tok = self.token()
        self.show, self.show_cid = self.film(1, "series")
        self.path = "/api/v2/audio-prefs/" + urllib.parse.quote(self.show_cid, safe="")
        self.srv.native_cache.pop(("audio-prefs", "prof-main"), None)

    def test_set_read_and_clear(self):
        self.problem(self.get(self.path, self.tok), 404, "not_found")
        body = {"audio_language": "jpn", "audio_track_index": 1, "track_signature": {"language": "jpn", "title": "Japanese", "codec": "aac"}}
        self.assertEqual(204, self.call(self.path, "PUT", body, token=self.tok, headers=MAIN)[0])
        status, pref, _ = self.get(self.path, self.tok)
        # Silo keeps the language's two-letter form, the signature as sent (the QA server, 2026-12-09)
        self.assertEqual((200, "ja", "jpn", 1, "Japanese"),
                         (status, pref["audio_language"], pref["track_signature"]["language"], pref["audio_track_index"], pref["track_signature"]["title"]))
        self.assertEqual(self.show_cid, pref["series_id"])
        self.assertRegex(pref["updated_at"], r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$")
        self.assertEqual(204, self.call(self.path, "DELETE", token=self.tok, headers=MAIN)[0])
        self.problem(self.get(self.path, self.tok), 404, "not_found")

    def test_bad_bodies_a_film_and_the_mode(self):
        for bad in ({"audio_language": "jpn"}, {"audio_track_index": -2}, {"audio_track_index": "1"}, {"audio_track_index": 1, "x": 1},
                    {"audio_track_index": 1, "track_signature": {"path": "C:/x"}}):
            self.problem(self.call(self.path, "PUT", bad, token=self.tok, headers=MAIN), 422, "validation_failed")
        _, film_cid = self.film(0)
        self.problem(self.get("/api/v2/audio-prefs/" + film_cid, self.tok), 404, "not_found")
        self.modes(native_audio_prefs="down")
        self.problem(self.get(self.path, self.tok), 503, "service_unavailable")

    def test_the_language_is_a_code_or_nothing_as_silos_pattern_says(self):
        # Nixie 1.14 (BH-113 m4): Silo answers 422 to a language that is a word or a list
        for bad in ("English", "eng,jpn", "jap/eng", "e", 5):
            body = {"audio_language": bad, "audio_track_index": 0}
            problem = self.problem(self.call(self.path, "PUT", body, token=self.tok, headers=MAIN), 422, "validation_failed")
            self.assertEqual("body.audio_language", problem["errors"][0]["location"], bad)
        for good, kept in (("eng", "en"), (" pt-BR ", "pt-BR"), ("es-419", "es-419"), ("x-silo-original", "x-silo-original"), ("", "")):
            self.assertEqual(204, self.call(self.path, "PUT", {"audio_language": good, "audio_track_index": 0}, token=self.tok, headers=MAIN)[0], good)
            self.assertEqual(kept, self.get(self.path, self.tok)[1]["audio_language"], good)

    def test_a_file_can_list_one_audio_track(self):
        # Nixie 1.14: the gate's quick start with nothing to choose (FAKESERVER_SILO native_audio_listed)
        show = next(v for v in self.srv.lib.items.values() if v.get("showcase") == "movie")
        cid = silonative_items.cid_of(self.srv, show)
        for listed, languages in ((0, ["en", "ja"]), (1, ["en"])):
            self.modes(native_audio_listed=listed)
            status, d, _ = self.get("/api/v2/catalog/items/" + cid, self.tok)
            self.assertEqual((200, languages), (status, [a["language"] for a in d["versions"][0]["audio_tracks"]]))


class SettingsTests(Native):
    """Nixie 1.21: the profile's own playback settings: the default under each profile's value, a key at a time."""

    PATH = "/api/v2/settings/values/"

    def setUp(self):
        self.tok = self.token()
        self.srv.native_cache.pop(("settings", "prof-main"), None)

    def effective(self):
        status, body, _ = self.get(self.PATH + "effective?keys=playback.audio_language&keys=playback.auto_play_next", self.tok)
        self.assertEqual(200, status)
        return {i["key"]: (i["value"], i["source"]) for i in body["items"]}

    def test_a_value_is_set_read_and_taken_away(self):
        self.assertEqual((None, "default"), self.effective()["playback.audio_language"])
        status, body, _ = self.call(self.PATH + "playback.audio_language", "PUT", {"value": "ja"}, token=self.tok, headers=MAIN)
        self.assertEqual((200, "ja"), (status, body["value"]))
        self.assertEqual(("ja", "profile"), self.effective()["playback.audio_language"])
        self.assertEqual(204, self.call(self.PATH + "playback.audio_language", "DELETE", token=self.tok, headers=MAIN)[0])
        self.problem(self.call(self.PATH + "playback.audio_language", "DELETE", token=self.tok, headers=MAIN), 404, "not_found")
        self.assertEqual((None, "default"), self.effective()["playback.audio_language"])

    def test_a_value_set_for_the_device_beats_the_profiles(self):
        self.modes(native_settings_device={"playback.audio_language": "en"})
        self.assertEqual(200, self.call(self.PATH + "playback.audio_language", "PUT", {"value": "ja"}, token=self.tok, headers=MAIN)[0])
        self.assertEqual(("en", "profile_device"), self.effective()["playback.audio_language"])
        self.srv.silo["native_settings_device"] = {}
        self.assertEqual(("ja", "profile"), self.effective()["playback.audio_language"])

    def test_bad_values_and_the_modes(self):
        for key, bad in (("playback.audio_language", {"value": "English language"}), ("playback.subtitle_mode", {"value": "smart"}),
                         ("playback.auto_play_next", {"value": "yes"}), ("playback.auto_play_next", {"value": True, "x": 1}), ("playback.auto_play_next", {})):
            self.problem(self.call(self.PATH + key, "PUT", bad, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.problem(self.call(self.PATH + "ui.theme", "PUT", {"value": "x"}, token=self.tok, headers=MAIN), 404, "not_found")
        self.modes(native_settings="refuse")
        self.problem(self.call(self.PATH + "playback.auto_play_next", "PUT", {"value": False}, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.modes(native_settings="down")
        self.problem(self.get(self.PATH + "effective", self.tok), 503, "service_unavailable")


class AllowanceTests(Native):
    """The household's title standings: a manager's (the primary profile's) only; each other profile within its limits or above them."""

    def setUp(self):
        self.tok = self.token()

    def test_the_capability_and_the_standings(self):
        self.modes(native_profiles="kids")
        cap = self.get("/api/v2/capabilities/title-allowances", self.tok)[1]
        self.assertEqual(("available", True), (cap["state"], cap["allowed"]))
        lib = self.srv.lib
        above = next(i for i in sorted(lib.items.values(), key=lambda v: v["Id"]) if i["kind"] == "movie" and i.get("rating") == "R")
        cid = silonative_items.cid_of(self.srv, above)
        rows = self.get("/api/v2/catalog/items/%s/title-allowances" % urllib.parse.quote(cid, safe=""), self.tok)[1]["items"]
        self.assertEqual([("Kids", "above_limit", "PG")], [(r["name"], r["state"], r["max_content_rating"]) for r in rows])

    def test_a_profile_not_a_manager_and_the_mode(self):
        self.modes(native_profiles="kids", native_allowances="available")
        self.assertFalse(self.get("/api/v2/capabilities/title-allowances", self.tok, headers=KIDS)[1]["allowed"])
        _, cid = self.film(0)
        self.problem(self.get("/api/v2/catalog/items/%s/title-allowances" % cid, self.tok, headers=KIDS), 403, "permission_denied")
        self.srv.silo["native_allowances"] = "disabled"
        self.assertEqual(("disabled", False), tuple(self.get("/api/v2/capabilities/title-allowances", self.tok)[1][k] for k in ("state", "allowed")))


if __name__ == "__main__":
    unittest.main()
