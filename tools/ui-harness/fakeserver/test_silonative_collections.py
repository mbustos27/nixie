"""Nixie 1.12 (silo, B5): the silo-native profile's collection writes (silonative_collections.py): Save as a Silo collection's routes, as
the OpenAPI shapes them and the local Silo QA server answered (2026-12-04). Standard library only:

    python -B -m unittest discover -s tools/ui-harness/fakeserver -p "test_silonative_collections.py"
"""
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import silonative_items  # noqa: E402
from test_silonative import Native  # noqa: E402


class CollectionWriteTests(Native):
    def setUp(self):
        self.tok = self.token()

    def make(self, name="Heists"):
        status, made, _ = self.call("/api/v2/collections", "POST", {"name": name, "collection_type": "manual"}, token=self.tok,
                                    headers={"X-Profile-Id": "prof-main"})
        self.assertEqual(201, status, made)
        return made

    def put(self, cid, content_id, position, **kw):
        return self.call("/api/v2/collections/%s/items/%s" % (cid, content_id), "PUT", {"position": position} if position is not None else {},
                         token=self.tok, headers={"X-Profile-Id": "prof-main"}, **kw)

    def test_capabilities_say_the_profile_may_make_collections_and_the_modes_say_not(self):
        caps = self.get("/api/v2/collections/capabilities", self.tok)[1]
        self.assertEqual(("available", True), (caps["state"], caps["allowed"]))
        self.modes(native_collections_allowed=False)
        self.assertFalse(self.get("/api/v2/collections/capabilities", self.tok)[1]["allowed"])
        self.modes(native_collections_state="disabled")
        self.assertEqual("disabled", self.get("/api/v2/collections/capabilities", self.tok)[1]["state"])

    def test_a_collection_is_made_then_filled_in_position_order_films_and_shows_only(self):
        made = self.make()
        self.assertEqual(("Heists", "manual", 0, "prof-main"), (made["name"], made["collection_type"], made["item_count"], made["creator_profile_id"]))
        _, film = self.film(0)
        _, other = self.film(1)
        _, show = self.film(0, kind="series")
        episode = next(silonative_items.cid_of(self.srv, v) for v in self.srv.lib.items.values() if v.get("kind") == "episode")
        self.assertEqual(204, self.put(made["id"], other, 5)[0])
        self.assertEqual(204, self.put(made["id"], film, 0)[0])
        self.assertEqual(204, self.put(made["id"], show, 1)[0])
        self.assertEqual(204, self.put(made["id"], film, 9)[0])   # held already: it stays where it is
        self.problem(self.put(made["id"], episode, 2), 404, "not_found")   # an episode isn't a collection's title (the QA server)
        self.problem(self.put(made["id"], "movie-tmdb-999999999", 3), 404, "not_found")
        self.problem(self.put("nope", film, 0), 404, "not_found")
        body = self.problem(self.put(made["id"], film, -1), 422, "validation_failed")
        self.assertEqual("body.position", body["errors"][0]["location"])
        self.problem(self.put(made["id"], film, None), 422, "validation_failed")

        listed = self.get("/api/v2/collections/%s/items" % made["id"], self.tok)[1]["items"]
        self.assertEqual([film, show, other], [x["media_item_id"] for x in listed])
        # a position is kept as given and the list is in its order (the QA server, 2026-12-04: no shift, no cap)
        self.assertEqual([0, 1, 5], [x["position"] for x in listed])
        one = self.get("/api/v2/collections/%s" % made["id"], self.tok)
        self.assertEqual((200, 3, "Heists"), (one[0], one[1]["item_count"], one[1]["name"]))
        self.assertIn(made["id"], [c["id"] for c in self.get("/api/v2/collections", self.tok)[1]["items"]])
        catalog = self.get("/api/v2/catalog?source=user_collection&type=video&collection_id=" + made["id"], self.tok)[1]["items"]
        self.assertEqual({film, show, other}, {c["content_id"] for c in catalog})
        self.problem(self.get("/api/v2/collections/nope", self.tok), 404, "not_found")

    def test_a_create_is_shaped_by_the_contract_and_the_modes_refuse_it(self):
        body = self.problem(self.call("/api/v2/collections", "POST", {"name": "", "collection_type": "manual"}, token=self.tok,
                                      headers={"X-Profile-Id": "prof-main"}), 422, "validation_failed")
        self.assertEqual(("body.name", "out_of_range"), (body["errors"][0]["location"], body["errors"][0]["code"]))
        body = self.problem(self.call("/api/v2/collections", "POST", {"name": "x", "Name": "y"}, token=self.tok,
                                      headers={"X-Profile-Id": "prof-main"}), 422, "validation_failed")
        self.assertEqual("body.Name", body["errors"][0]["location"])
        self.problem(self.call("/api/v2/collections", "POST", {"name": "x"}, token=self.tok), 422, "validation_failed")   # the profile is required
        self.modes(native_collections_create=403)
        self.problem(self.call("/api/v2/collections", "POST", {"name": "x"}, token=self.tok, headers={"X-Profile-Id": "prof-main"}), 403, "forbidden")

    def test_an_add_can_fail_from_the_nth_on(self):
        made = self.make("Part way")
        _, film = self.film(0)
        _, other = self.film(1)
        self.srv.nstate.collection_adds = 0
        self.modes(native_collection_item_fail=503, native_collection_item_fail_after=1)
        self.assertEqual(204, self.put(made["id"], film, 0)[0])
        self.problem(self.put(made["id"], other, 1), 503, "internal")


class ServerCollectionTests(Native):
    """1.12 (the bug hunt's m8): GET /collections/server, which the fake answered 404, so Silo's own collection order never ran."""

    def setUp(self):
        self.tok = self.token()

    def test_each_library_with_box_sets_on_lists_its_box_sets_in_the_owners_order_not_by_name(self):
        status, body, _ = self.get("/api/v2/collections/server", self.tok)
        self.assertEqual(200, status, body)
        libraries = body["libraries"]
        self.assertTrue(libraries)
        named = {self.srv.lib.items[vid]["Name"]: vid for vid in self.srv.lib.views}
        off = {name for name, vid in named.items() if not silonative_items.sn._box_sets_on(self.srv, vid)}
        self.assertTrue({"Documentaries", "Shows"} <= off)   # box sets off ("some"), and shows' libraries never have them
        self.assertIn("Movies", [x["library_name"] for x in libraries])
        self.assertEqual(set(), off & {x["library_name"] for x in libraries})
        everyone = []
        for library in libraries:
            self.assertEqual(named[library["library_name"]], library["library_id"])
            cards = library["collections"]
            self.assertEqual(len(cards), library["total_count"])
            for card in cards:   # the OpenAPI's LibraryCollectionCard, its required fields
                self.assertEqual(set(), {"id", "title", "poster_url", "item_count", "poster_is_collage"} - set(card))
                self.assertGreaterEqual(card["item_count"], 2)
                self.assertTrue(card["title"].endswith("Box Set"))
            self.assertEqual([silonative_items.server_order(c["id"]) for c in cards], sorted(silonative_items.server_order(c["id"]) for c in cards))
            everyone += cards
        titles = [c["title"] for c in everyone]
        self.assertGreaterEqual(len(titles), 3)
        self.assertNotEqual(sorted(titles, key=str.casefold), titles)   # the order isn't the names'
        # a box set listed opens as a library collection, with as many titles as it says
        first = everyone[0]
        opened = self.get("/api/v2/catalog?source=library_collection&type=video&collection_id=" + first["id"], self.tok)
        self.assertEqual((200, first["item_count"]), (opened[0], len(opened[1]["items"])))
        # each is the box set its films' pages name (catalog/items/{id}/box-set)
        sets, by_member, by_cid = silonative_items.sn._box_sets(self.srv)
        member = next(cid for cid, iid in by_cid.items() if iid in by_member and silonative_items.sn._box_set(self.srv, cid))
        box = silonative_items.sn._box_set(self.srv, member)["box_set"]
        self.assertIn((box["id"], box["title"], box["movie_count"]), [(c["id"], c["title"], c["item_count"]) for c in everyone])

    def test_curated_collections_shown_in_one_library_hold_titles_of_others(self):
        """1.13.1 (native_curated_elsewhere): the owner's Silo's shape (2026-12-09, a streaming service's list that opened empty): listed
        in Movies, its titles in Shows too. Read with the library it is listed in, only that library's titles (none for Weeknight
        Series: the owner's 200 empty), as Silo answers (the QA server, 2026-12-09); read without it, all of them."""
        listed = str(self.get("/api/v2/collections/server", self.tok)[1])
        self.assertNotIn("lc-streaming-picks", listed)   # off by default: the other checks' Collections stay as they were
        self.modes(native_curated_elsewhere=True)
        libraries = self.get("/api/v2/collections/server", self.tok)[1]["libraries"]
        cards = {c["id"]: (lib["library_id"], c) for lib in libraries for c in lib["collections"]}
        shown, picks = cards["lc-streaming-picks"]
        also, weeknight = cards["lc-weeknight-series"]
        self.assertEqual(("Movies", shown), (self.srv.lib.items[shown]["Name"], also))
        self.assertEqual(("Streaming Picks", 6, "Weeknight Series", 4), (picks["title"], picks["item_count"], weeknight["title"], weeknight["item_count"]))

        def read(cid, library=None):
            status, body, _ = self.get("/api/v2/catalog?source=library_collection&collection_id=%s&image_size=medium%s"
                                       % (cid, "&library_id=" + library if library else ""), self.tok)
            self.assertEqual(200, status, body)
            return sorted(c["type"] for c in body["items"])

        self.assertEqual(["movie"] * 3 + ["series"] * 3, read("lc-streaming-picks"))
        self.assertEqual(["movie"] * 3, read("lc-streaming-picks", shown))
        self.assertEqual(["series"] * 4, read("lc-weeknight-series"))
        self.assertEqual([], read("lc-weeknight-series", shown))
        # the harness's state names them, for the UI check (then-1131-silo-collections.ps1)
        state = silonative_items.sn.harness(self.srv, {})["curated_elsewhere"]
        self.assertEqual([("lc-streaming-picks", "Streaming Picks", shown, 6), ("lc-weeknight-series", "Weeknight Series", shown, 4)],
                         [(c["id"], c["name"], c["library_id"], len(c["titles"])) for c in state])

    def test_box_sets_off_lists_no_library_and_a_query_parameter_is_refused(self):
        self.modes(native_box_sets="off")
        self.assertEqual((200, {"libraries": []}), self.get("/api/v2/collections/server", self.tok)[:2])
        self.problem(self.get("/api/v2/collections/server?limit=5", self.tok), 422, "validation_failed")
        self.assertEqual(401, self.call("/api/v2/collections/server")[0])


if __name__ == "__main__":
    unittest.main()
