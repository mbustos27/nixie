"""Nixie 1.11 (S8): the silo-native profile's native API (silonative.py, silonative_items.py, silonative_play.py, silonative_events.py):
every route and mode the 1.11 streams test against, shaped as the OpenAPI says and as the local Silo QA server answered (2026-12-01).
Standard library only, no mpv (test_fakeserver.make_media's stand-in media):

    python -B -m unittest discover -s tools/ui-harness/fakeserver -p "test_silonative.py"
"""
import base64
import hashlib
import http.client
import json
import os
import re
import shutil
import socket
import struct
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock
import urllib.parse
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import server  # noqa: E402
import silonative  # noqa: E402
import silonative_events  # noqa: E402
import silonative_items  # noqa: E402
import silonative_play  # noqa: E402
import silonative_seasonal  # noqa: E402
from test_fakeserver import CREDS, make_media  # noqa: E402

PROBLEM = "https://siloserver.org/docs/api/v2/problems/"
MAIN = {"X-Profile-Id": "prof-main"}


class Native(unittest.TestCase):
    """One fake server with the silo-native profile per class; helpers that speak to Silo's own address (Host: localhost)."""

    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.mkdtemp(prefix="ffh-native111-")
        cls.srv = server.Server(os.path.join(cls.tmp, "out"), make_media(os.path.join(cls.tmp, "media")), CREDS,
                                profile=server.PROFILE_SILO_NATIVE)
        threading.Thread(target=cls.srv.serve, daemon=True).start()

    @classmethod
    def tearDownClass(cls):
        cls.srv.httpd.shutdown()
        cls.srv.httpd.server_close()
        cls.srv.log_file.close()
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def call(self, path, method="GET", body=None, token=None, headers=None, host="localhost", raw=False):
        """(status, body (JSON when it is), headers) of a request to the fake at Silo's own address (or the layer's, host 127.0.0.1)."""
        conn = http.client.HTTPConnection("127.0.0.1", self.srv.port, timeout=15)
        h = {"Host": "%s:%d" % (host, self.srv.port)}
        if token:
            h["Authorization"] = "Bearer " + token
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            h["Content-Type"] = "application/json"
        h.update(headers or {})
        conn.request(method, path, body=data, headers=h)
        r = conn.getresponse()
        payload = r.read()
        hdrs = {k.lower(): v for k, v in r.getheaders()}
        conn.close()
        if not raw and payload and "json" in (hdrs.get("content-type") or ""):
            payload = json.loads(payload)
        return r.status, payload, hdrs

    def login(self):
        status, pair, _ = self.call("/api/v2/auth/login", "POST", {"username": CREDS["username"], "password": CREDS["password"]})
        self.assertEqual(200, status)
        return pair

    def token(self):
        return self.login()["access_token"]

    def get(self, path, token, headers=MAIN, **kw):
        return self.call(path, token=token, headers=headers, **kw)

    def modes(self, **values):
        """Set silo modes for one test, restored after it."""
        for k, v in values.items():
            self.addCleanup(self.srv.silo.__setitem__, k, self.srv.silo.get(k))
            self.srv.silo[k] = v

    def problem(self, answer, status, code):
        s, body, hdrs = answer
        if isinstance(body, bytes):
            body = json.loads(body) if body else {}
        self.assertEqual(status, s, body)
        self.assertEqual(PROBLEM + code, body["type"], body)
        self.assertIn("application/problem+json", hdrs["content-type"])
        self.assertEqual({"type", "title", "status", "detail", "instance"} - set(body), set())
        self.assertEqual(status, body["status"])
        return body

    def film(self, n=0, kind="movie"):
        """The n-th film (or show) of the library by item id, and its content id."""
        items = sorted((v for v in self.srv.lib.items.values() if v.get("kind") == kind), key=lambda v: v["Id"])
        item = items[n]
        return item, silonative_items.cid_of(self.srv, item)

    def fresh(self, n=0, kind="movie"):
        """film(), with the item's (and a show's episodes') seeded user data gone, so the test starts from nothing."""
        item, cid = self.film(n, kind)
        for i in [item["Id"]] + [e["Id"] for e in self.srv.lib.descendants(item["Id"])]:
            self.srv.lib.user.pop(i, None)
        return item, cid

    def episode(self, series_n=0, k=0):
        series, _ = self.film(series_n, "series")
        ep = self.srv.lib.episodes_of(series["Id"])[k]
        return ep, silonative_items.cid_of(self.srv, ep)


# ------------------------------------------------------------------------------------------------ sign-in and session

class AuthTests(Native):
    def test_identity_is_public_and_system_info_links_it(self):
        status, ident, hdrs = self.call("/api/v2/system/identity")
        self.assertEqual(200, status)
        self.assertEqual(str(uuid.UUID(ident["server_id"])), ident["server_id"])
        self.assertEqual("no-cache", hdrs["cache-control"])
        self.assertEqual(ident, self.call("/api/v2/system/identity")[1])
        info = self.call("/api/v2/system/info")[1]
        self.assertEqual((2, "/api/v2/system/identity"), (info["api_major"], info["links"]["identity"]))

    def test_refusals_are_rfc9457_problems_matched_by_the_last_segment_of_type(self):
        self.problem(self.call("/api/v2/account/me"), 401, "authentication_required")
        self.problem(self.call("/api/v2/account/me", token="x" * 48), 401, "invalid_token")
        body = self.problem(self.call("/api/v2/auth/login", "POST", {"username": CREDS["username"], "password": "wrong"}), 401, "invalid_token")
        self.assertEqual("Invalid username or password.", body["detail"])
        _, _, hdrs = self.call("/api/v2/account/me")
        self.assertEqual("no-store", hdrs["cache-control"])
        token = self.token()
        body = self.problem(self.call("/api/v2/catalog?type=video", token=token), 422, "validation_failed")
        self.assertEqual("header.x-profile-id", body["errors"][0]["location"])
        self.problem(self.get("/api/v2/catalog?type=video", token, {"X-Profile-Id": "nobody"}), 404, "not_found")

    def test_refresh_rotates_the_refresh_token_and_the_old_access_token_lives_on(self):
        pair = self.login()
        self.assertEqual(28800, pair["expires_in"])   # the QA server's access lifetime
        status, new, _ = self.call("/api/v2/auth/refresh", "POST", {"refresh_token": pair["refresh_token"]})
        self.assertEqual(200, status)
        self.assertEqual({"access_token", "refresh_token", "expires_in"}, set(new))
        self.assertNotEqual(pair["refresh_token"], new["refresh_token"])
        body = self.problem(self.call("/api/v2/auth/refresh", "POST", {"refresh_token": pair["refresh_token"]}), 401, "session_expired")
        self.assertIn("revoked", body["detail"])
        self.assertEqual(200, self.call("/api/v2/account/me", token=pair["access_token"])[0])   # until its own expiry
        self.assertEqual(200, self.call("/api/v2/account/me", token=new["access_token"])[0])
        third = self.call("/api/v2/auth/refresh", "POST", {"refresh_token": new["refresh_token"]})[1]
        self.assertEqual(200, self.call("/api/v2/account/me", token=third["access_token"])[0])
        self.assertIn(2, [s["refreshes"] for s in self.call("/__harness/silo-native", host="127.0.0.1")[1]["login_sessions"]])

    def test_a_short_token_expires_and_a_refresh_brings_the_session_back(self):
        self.modes(native_token_ttl=1)
        pair = self.login()
        self.assertEqual(1, pair["expires_in"])
        time.sleep(1.2)
        self.problem(self.call("/api/v2/account/me", token=pair["access_token"]), 401, "invalid_token")
        new = self.call("/api/v2/auth/refresh", "POST", {"refresh_token": pair["refresh_token"]})[1]
        self.assertEqual(200, self.call("/api/v2/account/me", token=new["access_token"])[0])

    def test_a_refresh_token_past_its_life_ends_the_session(self):
        self.modes(native_refresh_ttl=1)
        pair = self.login()
        time.sleep(1.2)
        self.problem(self.call("/api/v2/auth/refresh", "POST", {"refresh_token": pair["refresh_token"]}), 401, "session_expired")

    def test_the_harness_expires_every_access_token(self):
        pair = self.login()
        done = self.call("/__harness/silo-native", "POST", {"expire_tokens": True}, host="127.0.0.1")[1]["done"]
        self.assertGreaterEqual(done["expired"], 1)
        self.problem(self.call("/api/v2/account/me", token=pair["access_token"]), 401, "invalid_token")
        self.assertEqual(200, self.call("/api/v2/auth/refresh", "POST", {"refresh_token": pair["refresh_token"]})[0])

    def test_sign_out_ends_the_access_and_refresh_tokens(self):
        pair = self.login()
        self.assertEqual(204, self.call("/api/v2/auth/logout", "POST", token=pair["access_token"])[0])
        self.problem(self.call("/api/v2/account/me", token=pair["access_token"]), 401, "invalid_token")
        self.problem(self.call("/api/v2/auth/refresh", "POST", {"refresh_token": pair["refresh_token"]}), 401, "session_expired")

    def test_device_sign_in_cancel_and_approve(self):
        token = self.token()
        start = self.call("/api/v2/auth/device/start", "POST", {})[1]
        self.assertRegex(start["user_code"], r"^\d{4}-\d{4}$")
        self.assertEqual((200, {"status": "canceled"}), self.call("/api/v2/auth/device/cancel", "POST", {"device_code": start["device_code"]})[:2])
        self.assertEqual("canceled", self.call("/api/v2/auth/device/poll", "POST", {"device_code": start["device_code"]})[1]["status"])
        self.problem(self.call("/api/v2/auth/device/approve", "POST", {"code": start["user_code"]}, token=token), 404, "not_found")
        self.problem(self.call("/api/v2/auth/device/cancel", "POST", {"device_code": "nope"}), 404, "not_found")
        start = self.call("/api/v2/auth/device/start", "POST", {})[1]
        self.problem(self.call("/api/v2/auth/device/approve", "POST", {"code": start["user_code"]}), 401, "authentication_required")
        self.problem(self.call("/api/v2/auth/device/approve", "POST", {}, token=token), 422, "validation_failed")
        self.assertEqual((200, {"status": "approved"}), self.call("/api/v2/auth/device/approve", "POST", {"code": start["user_code"]}, token=token)[:2])
        self.problem(self.call("/api/v2/auth/device/approve", "POST", {"code": start["user_code"]}, token=token), 409, "conflict")
        poll = self.call("/api/v2/auth/device/poll", "POST", {"device_code": start["device_code"]})[1]
        self.assertEqual("consumed", poll["status"])
        self.assertEqual(200, self.call("/api/v2/account/me", token=poll["tokens"]["access_token"])[0])
        self.assertEqual({"status": "consumed"}, self.call("/api/v2/auth/device/cancel", "POST", {"device_code": start["device_code"]})[1])

    def test_the_account_and_the_pin_profile_with_its_proof(self):
        token = self.token()
        me = self.call("/api/v2/account/me", token=token)[1]
        self.assertEqual({"id", "username", "email", "role", "permissions", "download_allowed", "password_change_required"}, set(me))
        self.modes(native_profiles="pin")
        profiles = self.call("/api/v2/profiles", token=token)[1]
        self.assertEqual([("prof-main", False, True), ("prof-locked", True, False)], [(p["id"], p["has_pin"], p["is_primary"]) for p in profiles["items"]])
        self.assertIn("subtitle_mode", profiles["items"][0])
        locked = {"X-Profile-Id": "prof-locked"}
        body = self.problem(self.get("/api/v2/catalog?type=video&limit=1", token, locked), 403, "profile_verification_required")
        self.assertIn("X-Profile-Token", body["detail"])
        self.assertEqual({"valid": False, "expires_at": None}, self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "0000"}, token=token)[1])
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=token)[1]
        self.assertTrue(proof["valid"])
        with_proof = dict(locked, **{"X-Profile-Token": proof["profile_token"]})
        self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=1", token, with_proof)[0])
        other = self.token()   # the proof is the login session's own
        self.problem(self.get("/api/v2/catalog?type=video&limit=1", other, with_proof), 403, "profile_verification_required")
        self.problem(self.call("/api/v2/profiles/nobody/verify-pin", "POST", {"pin": "1234"}, token=token), 404, "not_found")

    def test_the_harness_ends_every_pin_proof_and_the_pin_gives_a_new_one(self):
        # Nixie 1.22: a proof Silo stops taking mid-session (the PIN prompt's checks): the session and its tokens go on
        token = self.token()
        self.modes(native_profiles="pin")
        locked = {"X-Profile-Id": "prof-locked"}
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=token)[1]
        with_proof = dict(locked, **{"X-Profile-Token": proof["profile_token"]})
        self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=1", token, with_proof)[0])
        done = self.call("/__harness/silo-native", "POST", {"end_proofs": True}, host="127.0.0.1")[1]["done"]
        self.assertGreaterEqual(done["proofs_ended"], 1)
        self.problem(self.get("/api/v2/catalog?type=video&limit=1", token, with_proof), 403, "profile_verification_required")
        self.assertEqual(200, self.call("/api/v2/account/me", token=token)[0])   # still signed in
        again = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=token)[1]
        self.assertNotEqual(proof["profile_token"], again["profile_token"])
        self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=1", token, dict(locked, **{"X-Profile-Token": again["profile_token"]}))[0])

    def test_the_pin_profile_takes_a_name(self):
        # Nixie 1.22 (the PIN prompt's on-screen checks): native_pin_name, "locked" without it
        token = self.token()
        self.modes(native_profiles="pin")
        self.assertEqual("locked", self.call("/api/v2/profiles", token=token)[1]["items"][1]["name"])
        self.modes(native_pin_name="Kid")
        self.assertEqual(("prof-locked", "Kid", True), tuple(self.call("/api/v2/profiles", token=token)[1]["items"][1][k] for k in ("id", "name", "has_pin")))

    def test_the_layer_user_of_a_profile_and_another_devices_play(self):
        # Nixie 1.22 (a video started under the PIN prompt): native_layer_profile names the test user on the Jellyfin layer as Silo
        # names a household profile's layer user; POST /__harness/remote-play sends Jellyfin's Play to every connected socket
        uid = next(u for u, v in self.srv.users.items() if v["name"].lower() == CREDS["username"].lower())
        self.assertEqual(self.srv.users[uid]["name"], self.srv.user_dto(uid)["Name"])
        self.modes(native_layer_profile="Kid")
        self.assertEqual(self.srv.users[uid]["name"] + "#Kid", self.srv.user_dto(uid)["Name"])

        class Socket:
            user_id, got = uid, []

            def send_json(self, obj):
                self.got.append(obj)
        ws = Socket()
        self.srv.sockets.append(ws)
        self.addCleanup(self.srv.sockets.remove, ws)
        item = next(k for k, v in self.srv.lib.items.items() if v.get("kind") == "movie")
        self.assertEqual(400, self.call("/__harness/remote-play", "POST", {"id": "nothing"}, host="127.0.0.1")[0])
        self.assertEqual((200, {"sockets": 1}), self.call("/__harness/remote-play", "POST", {"id": item}, host="127.0.0.1")[:2])
        # and a video's markers are the profile's too: no proof, no markers (a 200 here ended the app's asking for the PIN)
        self.modes(native_profiles="pin")
        self.problem(self.call("/api/v2/markers/files/any", token=self.token(), headers={"X-Profile-Id": "prof-locked"}), 403, "profile_verification_required")
        self.assertEqual(("Play", [item], "PlayNow", 0),
                         (ws.got[0]["MessageType"], ws.got[0]["Data"]["ItemIds"], ws.got[0]["Data"]["PlayCommand"], ws.got[0]["Data"]["StartPositionTicks"]))

    def test_five_wrong_pins_lock_the_profile_for_five_minutes_the_right_one_too(self):
        token = self.token()
        self.modes(native_profiles="pin")
        self.addCleanup(self.srv.nstate.pin_fails.clear)
        for _ in range(5):
            self.assertFalse(self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "9999"}, token=token)[1]["valid"])
        answer = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=token)
        self.problem(answer, 429, "rate_limited")
        self.assertTrue(250 <= int(answer[2]["retry-after"]) <= 300)
        self.assertIn("prof-locked", self.call("/__harness/silo-native", host="127.0.0.1")[1]["pin_locked"])

    def test_a_device_id_outside_silos_characters_is_422(self):
        body = self.problem(self.call("/api/v2/system/info", headers={"X-Silo-Device-Id": "my pc!"}), 422, "validation_failed")
        self.assertEqual("header.x-silo-device-id", body["errors"][0]["location"])
        self.assertEqual(200, self.call("/api/v2/system/info", headers={"X-Silo-Device-Id": "nixie.desktop:A-1_b"})[0])


# ------------------------------------------------------------------------------------------------ pressure

class PressureTests(Native):
    def test_a_burst_of_429s_with_retry_after_then_answers_and_counts_who_came_back_early(self):
        token = self.token()
        self.modes(native_burst={"count": 2, "retry_after": 2, "match": "^/catalog"})
        first = self.get("/api/v2/catalog?type=video&limit=1", token)
        self.problem(first, 429, "rate_limited")
        self.assertEqual("2", first[2]["retry-after"])
        self.problem(self.get("/api/v2/catalog?type=video&limit=1", token), 429, "rate_limited")   # at once: early
        self.assertEqual(200, self.get("/api/v2/account/me", token, {})[0])   # another route is served
        time.sleep(2.1)
        self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=1", token)[0])
        burst = self.call("/__harness/silo-native", host="127.0.0.1")[1]["burst"]
        self.assertEqual((2, 1, 0), (burst["sent"], burst["early"], burst["left"]))

    def test_a_retry_that_waited_out_retry_after_is_not_early_when_the_pc_clock_steps_back(self):
        # 1.12.2: "early" is judged by a monotonic clock; Windows stepping the clock back (1.92 s in 1.12.0's gate) made the
        # fake count a request that had waited the whole Retry-After as early
        token = self.token()
        before = self.call("/__harness/silo-native", host="127.0.0.1")[1]["burst"]   # the class's server counts on from its other tests
        self.modes(native_burst={"count": 2, "retry_after": 1, "match": "^/catalog"})
        self.problem(self.get("/api/v2/catalog?type=video&limit=1", token), 429, "rate_limited")
        real = time.time
        with mock.patch.object(time, "time", lambda: real() - 3600):   # the PC clock goes back an hour
            time.sleep(1.2)
            self.problem(self.get("/api/v2/catalog?type=video&limit=1", token), 429, "rate_limited")
            time.sleep(1.2)
            self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=1", token)[0])
        burst = self.call("/__harness/silo-native", host="127.0.0.1")[1]["burst"]
        self.assertEqual((2, 0, 0), (burst["sent"] - before["sent"], burst["early"] - before["early"], burst["left"]))

    def test_a_burst_of_503s(self):
        token = self.token()
        self.modes(native_burst={"count": 1, "retry_after": 1, "status": 503})
        answer = self.get("/api/v2/account/me", token, {})
        self.problem(answer, 503, "dependency_unavailable")
        self.assertEqual("1", answer[2]["retry-after"])

    def test_the_hourly_session_quota_refuses_when_spent_and_spares_playback_and_sign_out(self):
        self.modes(native_quota={"burst": 3, "per_hour": 3600})
        token = self.token()
        for _ in range(3):
            self.assertEqual(200, self.get("/api/v2/account/me", token, {})[0])
        answer = self.get("/api/v2/account/me", token, {})
        self.problem(answer, 429, "rate_limited")
        self.assertEqual("1", answer[2]["retry-after"])
        self.assertEqual(200, self.get("/api/v2/playback/capabilities", token)[0])   # /playback is exempt
        time.sleep(1.1)
        self.assertEqual(200, self.get("/api/v2/account/me", token, {})[0])   # refilled one
        mine = max(self.call("/__harness/silo-native", host="127.0.0.1")[1]["login_sessions"], key=lambda s: s["quota_429"])
        self.assertEqual(1, mine["quota_429"])
        self.assertEqual(204, self.call("/api/v2/auth/logout", "POST", token=token)[0])

    def test_client_upgrade_required_410_and_426_on_every_route(self):
        token = self.token()
        for status in (410, 426):
            self.modes(native_upgrade=status)
            self.problem(self.call("/api/v2/system/info"), status, "client_upgrade_required")
            self.problem(self.get("/api/v2/catalog?type=video", token), status, "client_upgrade_required")
        self.srv.silo["native_upgrade"] = 0
        self.assertEqual(200, self.call("/api/v2/system/info")[0])

    def test_invalid_cursor_mode_refuses_the_next_cursors_once(self):
        token = self.token()
        self.modes(native_invalid_cursor=1)
        first = self.get("/api/v2/catalog?type=video&limit=5", token)[1]
        cursor = urllib.parse.quote(first["page"]["next_cursor"])
        self.problem(self.get("/api/v2/catalog?type=video&limit=5&cursor=" + cursor, token), 400, "invalid_cursor")
        self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=5&cursor=" + cursor, token)[0])
        self.assertEqual(1, self.call("/__harness/silo-native", host="127.0.0.1")[1]["cursor_refusals"])


# ------------------------------------------------------------------------------------------------ the catalog

class CatalogTests(Native):
    def read_all(self, token, query, limit=200):
        seen, cursor, pages = [], None, 0
        while True:
            q = "/api/v2/catalog?%s&limit=%d" % (query, limit) + ("&cursor=" + urllib.parse.quote(cursor) if cursor else "")
            status, page, _ = self.get(q, token)
            self.assertEqual(200, status, page)
            pages += 1
            seen.extend(page["items"])
            if not page["page"]["has_more"]:
                return seen, pages, page
            cursor = page["page"]["next_cursor"]

    def test_pages_in_title_order_by_signed_cursors_and_every_card_is_whole(self):
        token = self.token()
        seen, pages, last = self.read_all(token, "type=video")
        titles = [v for v in self.srv.lib.items.values() if v.get("kind") in ("movie", "series")]
        self.assertEqual((len(titles), 3), (len(seen), pages))
        self.assertEqual(len({c["content_id"] for c in seen}), len(seen))
        names = [self.srv.lib.sort_name(self.srv.lib.items[silonative_items.ids(self.srv)["iid"][c["content_id"]]]) for c in seen]
        self.assertEqual(sorted(names), names)
        film = next(c for c in seen if c["type"] == "movie")
        for key in ("content_id", "play_content_id", "title", "year", "genres", "keywords", "status", "poster_url", "backdrop_url",
                    "logo_url", "added_at", "user_state", "tmdb_id"):
            self.assertIn(key, film)
        self.assertEqual({"played", "is_favorite", "in_watchlist", "not_interested"}, set(film["user_state"]) & {"played", "is_favorite", "in_watchlist", "not_interested"})
        self.assertRegex(film["poster_url"], r"^/api/v2/artwork/fake/items/[0-9a-f]{32}/poster/w300\.[0-9a-f]{32}\.png\?exp=\d+&sig=[A-Za-z0-9_-]{22}$")
        show = next(c for c in seen if c["type"] == "series")
        self.assertRegex(show["play_content_id"], r"^episode-tmdb-")
        self.assertIn(show["show_status"], ("continuing", "ended"))

    def test_the_cursor_is_signed_over_the_whole_query_but_seek_and_skip_total(self):
        token = self.token()
        first = self.get("/api/v2/catalog?type=video&limit=10", token)[1]
        c = urllib.parse.quote(first["page"]["next_cursor"])
        same = self.get("/api/v2/catalog?type=video&limit=10&cursor=" + c, token)[1]
        self.assertEqual(10, len(same["items"]))
        skip = self.get("/api/v2/catalog?type=video&limit=10&skip_total=true&cursor=" + c, token)[1]
        self.assertEqual([x["content_id"] for x in same["items"]], [x["content_id"] for x in skip["items"]])
        self.assertEqual((0, False), (skip["total"], skip["total_exact"]))
        for other in ("limit=11", "limit=10&sort=-year", "limit=10&image_size=medium", "limit=10&genre=Drama"):
            self.problem(self.get("/api/v2/catalog?type=video&%s&cursor=%s" % (other, c), token), 400, "invalid_cursor")
        self.problem(self.get("/api/v2/catalog?type=video&limit=10&cursor=" + c[:-3] + "AAA", token), 400, "invalid_cursor")
        self.problem(self.get("/api/v2/catalog?type=video&limit=10&cursor=garbage", token), 400, "invalid_cursor")
        self.modes(native_profiles="pin")
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=token)[1]["profile_token"]
        self.problem(self.get("/api/v2/catalog?type=video&limit=10&cursor=" + c, token,
                              {"X-Profile-Id": "prof-locked", "X-Profile-Token": proof}), 400, "invalid_cursor")   # the profile's own

    def test_seek_jumps_with_or_without_the_window_cursor_and_past_the_end_is_empty(self):
        token = self.token()
        whole = [c["content_id"] for c in self.read_all(token, "type=video&sort=-added_at")[0]]
        first = self.get("/api/v2/catalog?type=video&limit=5&sort=-added_at", token)[1]
        w = urllib.parse.quote(first["window_cursor"])
        jump = self.get("/api/v2/catalog?type=video&limit=5&sort=-added_at&seek=300&cursor=" + w, token)[1]
        self.assertEqual(whole[300:305], [c["content_id"] for c in jump["items"]])
        bare = self.get("/api/v2/catalog?type=video&limit=5&sort=-added_at&seek=300", token)[1]
        self.assertEqual(whole[300:305], [c["content_id"] for c in bare["items"]])
        on = self.get("/api/v2/catalog?type=video&limit=5&sort=-added_at&cursor=" + urllib.parse.quote(jump["page"]["next_cursor"]), token)[1]
        self.assertEqual(whole[305:310], [c["content_id"] for c in on["items"]])
        body = self.problem(self.get("/api/v2/catalog?type=video&limit=5&seek=3&window_cursor=" + w, token), 422, "validation_failed")
        self.assertEqual(("query.window_cursor", "unknown_parameter"), (body["errors"][0]["location"], body["errors"][0]["code"]))
        past = self.get("/api/v2/catalog?type=video&limit=5&seek=50000", token)[1]
        self.assertEqual(([], 0, False, False), (past["items"], past["total"], past["total_exact"], past["page"]["has_more"]))

    def test_one_sort_term_of_the_fields_silo_sorts_by(self):
        token = self.token()
        self.problem(self.get("/api/v2/catalog?type=video&sort=title,year", token), 422, "validation_failed")
        for bad in ("rating", "random", "-bogus"):
            body = self.problem(self.get("/api/v2/catalog?type=video&sort=" + bad, token), 422, "validation_failed")
            self.assertEqual("invalid_sort_field", body["errors"][0]["code"])
        years = [c["year"] for c in self.get("/api/v2/catalog?type=movie&sort=-year&limit=100", token)[1]["items"]]
        self.assertEqual(sorted(years, reverse=True), years)
        added = [c["added_at"] for c in self.get("/api/v2/catalog?type=video&sort=-added_at&limit=100", token)[1]["items"]]
        self.assertEqual(sorted(added, reverse=True), added)
        self.problem(self.get("/api/v2/catalog?type=video&limit=201", token), 422, "validation_failed")
        self.problem(self.get("/api/v2/catalog?type=audiobook", token), 422, "validation_failed")

    def test_search_by_word_prefix_accents_ignored_and_stop_words_alone_find_nothing(self):
        token = self.token()
        added = self.srv.lib.add_titles([{"name": "Amélie of the Harbour", "library": "Movies"}])
        self.addCleanup(self.srv.lib.remove_titles, ["Amélie of the Harbour"])
        found = self.get("/api/v2/catalog?type=video&q=amelie", token)
        self.assertEqual("native-search", self.last_route())
        self.assertEqual(["Amélie of the Harbour"], [c["title"] for c in found[1]["items"]])
        self.assertEqual(1, len(self.get("/api/v2/catalog?type=video&q=harb%20amel", token)[1]["items"]))
        self.assertEqual([], self.get("/api/v2/catalog?type=video&q=the", token)[1]["items"])
        ep, cid = self.episode(0, 0)
        word = re.findall(r"[A-Za-z]{4,}", ep["Name"])[0]
        eps = self.get("/api/v2/catalog?type=episode&limit=200&q=" + word, token)[1]["items"]
        hit = next(c for c in eps if c["content_id"] == cid)
        self.assertEqual(("episode", ep["index"]), (hit["type"], hit["episode_number"]))
        self.assertRegex(hit["series_id"], r"^series-tmdb-")
        self.assertTrue(added)

    def last_route(self):
        with open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8") as f:
            return json.loads(f.readlines()[-1])["route"]

    def test_favorites_history_and_a_persons_titles(self):
        token = self.token()
        film, cid = self.fresh(3)
        self.assertEqual(204, self.call("/api/v2/favorites/" + cid, "PUT", token=token, headers=MAIN)[0])
        self.addCleanup(self.call, "/api/v2/favorites/" + cid, "DELETE", None, token, MAIN)
        favs = self.get("/api/v2/catalog?source=favorites&type=video&limit=200", token)[1]["items"]
        self.assertIn(cid, [c["content_id"] for c in favs])
        self.assertTrue(next(c for c in favs if c["content_id"] == cid)["user_state"]["is_favorite"])
        ep, ecid = self.episode(5, 1)
        self.assertEqual(204, self.call("/api/v2/watched/" + ecid, "POST", token=token, headers=MAIN)[0])
        hist = [c["content_id"] for c in self.get("/api/v2/catalog?source=history&type=video&limit=50", token)[1]["items"]]
        self.assertEqual(silonative_items.cid_of(self.srv, self.srv.lib.items[ep["series"]]), hist[0])   # newest activity first, as its show
        detail = self.get("/api/v2/catalog/items/" + cid, token)[1]
        person = detail["cast"][0]
        listed = self.get("/api/v2/catalog?source=person&type=video&person_id=" + person["person_id"], token)[1]["items"]
        self.assertIn(cid, [c["content_id"] for c in listed])
        self.problem(self.get("/api/v2/catalog?source=person&type=video", token), 422, "validation_failed")

    def test_library_genre_letter_and_year_filters(self):
        token = self.token()
        docs = next(v for v in self.srv.lib.views if self.srv.lib.items[v]["Name"] == "Documentaries")
        page = self.get("/api/v2/catalog?type=video&limit=200&library_id=" + docs, token)
        self.assertEqual(48, page[1]["total"])
        self.assertEqual("native-browse", self.last_route())
        genre = self.srv.lib.items[self.film(0)[0]["Id"]]["genres"][0]
        got = self.get("/api/v2/catalog?type=movie&limit=200&genre=" + urllib.parse.quote(genre), token)[1]["items"]
        self.assertTrue(got and all(genre in c["genres"] for c in got))
        letters = self.get("/api/v2/catalog?type=video&limit=200&name_prefix=m", token)[1]["items"]
        self.assertTrue(letters and all(self.srv.lib.sort_name(self.srv.lib.items[silonative_items.ids(self.srv)["iid"][c["content_id"]]]).startswith("m") for c in letters))
        years = self.get("/api/v2/catalog?type=movie&limit=200&year_min=2000&year_max=2005", token)[1]["items"]
        self.assertTrue(all(2000 <= c["year"] <= 2005 for c in years))

    def test_filters_and_search_capabilities_with_their_etag(self):
        token = self.token()
        f = self.get("/api/v2/catalog/filters?type=video", token)[1]
        for key in ("genres", "studios", "networks", "countries", "original_languages", "content_ratings", "authors", "narrators", "series", "technical"):
            self.assertIn(key, f)
        self.assertTrue(f["genres"] and f["networks"])
        self.assertNotIn("technical", self.get("/api/v2/catalog/filters?type=video&skip_technical=true", token)[1])
        status, caps, hdrs = self.get("/api/v2/catalog/search/capabilities", token)
        self.assertEqual((200, "available", True), (status, caps["state"], caps["allowed"]))
        status, body, _ = self.get("/api/v2/catalog/search/capabilities", token, dict(MAIN, **{"If-None-Match": hdrs["etag"]}), raw=True)
        self.assertEqual((304, b""), (status, body))

    def test_an_unknown_query_parameter_is_422(self):
        token = self.token()
        for path in ("/api/v2/catalog?type=video&offset=10", "/api/v2/catalog/filters?limit=2", "/api/v2/home/sections?limit=2",
                     "/api/v2/progress?offset=1"):
            body = self.problem(self.get(path, token), 422, "validation_failed")
            self.assertEqual("unknown_parameter", body["errors"][0]["code"], path)


# ------------------------------------------------------------------------------------------------ pages

class PagesTests(Native):
    def test_a_films_page_versions_tracks_chapters_cast_and_trailer(self):
        token = self.token()
        showcase = next(v for v in self.srv.lib.items.values() if v.get("showcase") == "movie")
        cid = silonative_items.cid_of(self.srv, showcase)
        status, d, _ = self.get("/api/v2/catalog/items/" + cid, token)
        self.assertEqual(200, status)
        for key in ("cast", "crew", "versions", "ratings", "subtitles", "content_id", "type", "title", "genres", "keywords", "status"):
            self.assertIn(key, d)   # the OpenAPI's required fields
        v = d["versions"][0]
        self.assertEqual(self.srv.silo_source_id(showcase["Id"]), v["file_id"])   # B3's markers' file id
        self.assertEqual((2, 3, 6), (len(v["audio_tracks"]), len(v["subtitle_tracks"]), len(v["chapters"])))
        self.assertEqual(["en", "ja"], [a["language"] for a in v["audio_tracks"]])
        self.assertTrue(v["subtitle_tracks"][-1]["external"])
        self.assertEqual(600, v["duration"])
        self.assertEqual(v["file_id"], d["playback_variants"][0]["default_file_id"])
        self.assertTrue(d["cast"] and all(re.fullmatch(r"[1-9]\d*", c["person_id"]) for c in d["cast"]))
        self.assertEqual(("trailer", "youtube"), (d["videos"][0]["kind"], d["videos"][0]["site"]))
        self.assertEqual("trailer", d["extras"][0]["kind"])
        self.assertRegex(d["poster_url"], r"/poster/w780\.")   # a detail page's large artwork
        self.problem(self.get("/api/v2/catalog/items/movie-tmdb-0", token), 404, "not_found")
        self.problem(self.call("/api/v2/catalog/items/" + cid, token=token), 422, "validation_failed")
        self.assertEqual([v], self.get("/api/v2/catalog/items/%s/versions" % cid, token)[1]["items"])

    def test_a_show_its_seasons_and_a_seasons_episodes_the_shows_own_id_lists_none(self):
        token = self.token()
        series, scid = self.film(2, "series")
        d = self.get("/api/v2/catalog/items/" + scid, token)[1]
        self.assertEqual(([], "series"), (d["versions"], d["type"]))
        self.assertEqual({"watched_count", "unplayed_count", "in_progress_count", "played"}, set(d["user_data"]))
        self.assertEqual(len(self.srv.lib.children[series["Id"]]), d["season_count"])
        seasons = self.get("/api/v2/catalog/series/%s/seasons" % scid, token)[1]
        self.assertNotIn("page", seasons)
        first = seasons["items"][0]
        self.assertRegex(first["content_id"], r"^season-tmdb-\d+(~\d+)?-1$")
        self.assertRegex(first["play_content_id"], r"^episode-tmdb-")
        eps = self.get("/api/v2/catalog/items/%s/episodes" % first["content_id"], token)[1]
        self.assertEqual(first["episode_count"], len(eps["items"]))
        e = eps["items"][0]
        self.assertEqual((1, 1), (e["season_number"], e["episode_number"]))
        self.assertEqual(self.srv.silo_source_id(silonative_items.ids(self.srv)["iid"][e["content_id"]]), e["files"][0]["file_id"])
        self.assertIn("/still/", e["still_url"])
        self.problem(self.get("/api/v2/catalog/items/%s/episodes" % scid, token), 404, "not_found")   # the QA server's answer
        self.problem(self.get("/api/v2/catalog/items/%s/episodes" % e["content_id"], token), 404, "not_found")
        by_number = self.get("/api/v2/catalog/series/%s/seasons/1/episodes" % scid, token)[1]
        self.assertEqual([x["content_id"] for x in eps["items"]], [x["content_id"] for x in by_number["items"]])
        self.problem(self.get("/api/v2/catalog/series/%s/seasons" % self.film(0)[1], token), 404, "not_found")
        season = self.get("/api/v2/catalog/items/" + first["content_id"], token)[1]
        self.assertEqual(("season", first["episode_count"]), (season["type"], season["episode_count"]))
        by_num = self.get("/api/v2/catalog/series/%s/seasons/1" % scid, token)[1]
        self.assertEqual((first["content_id"], 1), (by_num["content_id"], by_num["season_number"]))
        self.problem(self.get("/api/v2/catalog/series/%s/seasons/99" % scid, token), 404, "not_found")

    def test_an_episodes_page_has_its_show_and_silos_markers(self):
        token = self.token()
        ep, cid = self.episode(1, 0)
        d = self.get("/api/v2/catalog/items/" + cid, token)[1]
        self.assertEqual(("episode", ep["index"]), (d["type"], d["episode_number"]))
        self.assertEqual(silonative_items.cid_of(self.srv, self.srv.lib.items[ep["series"]]), d["series_id"])
        self.assertEqual({"start": 12.0, "end": 52.0}, d["intro"])   # B3's markers (native_markers episodes)
        self.assertIn("credits", d["versions"][0])

    def test_a_person(self):
        token = self.token()
        cast = self.get("/api/v2/catalog/items/" + self.film(1)[1], token)[1]["cast"]
        status, p, _ = self.get("/api/v2/catalog/people/" + cast[0]["person_id"], token)
        self.assertEqual((200, cast[0]["name"], cast[0]["person_id"]), (status, p["name"], p["id"]))
        self.assertIn("photo_url", p)
        self.problem(self.get("/api/v2/catalog/people/abc", token), 422, "validation_failed")
        self.problem(self.get("/api/v2/catalog/people/12345", token), 404, "not_found")

    def test_people_search_by_word_prefixes_in_name_order(self):
        """GET /catalog/people (listPeople), as the QA server answered it: {"items"} only, by name, each word a name word's start."""
        token = self.token()
        film, cid = self.film(4)
        actor = next(p for p in film["people"] if p["Type"] == "Actor")
        first, last = actor["Name"].split(" ", 1)
        status, found, hdrs = self.get("/api/v2/catalog/people?q=" + urllib.parse.quote(first[:3].upper()), token)
        self.assertEqual((200, ["items"], "no-store"), (status, sorted(found), hdrs["cache-control"]))
        self.assertIn(actor["Name"], [p["name"] for p in found["items"]])
        self.assertTrue(all(any(w.lower().startswith(first[:3].lower()) for w in p["name"].split()) for p in found["items"]))
        both = self.get("/api/v2/catalog/people?q=" + urllib.parse.quote("%s %s" % (last, first[:2])), token)[1]["items"]
        hit = next(p for p in both if p["name"] == actor["Name"])
        self.assertEqual(self.get("/api/v2/catalog/people/" + hit["id"], token)[1], hit)   # the same Person as its own page
        self.assertEqual([], self.get("/api/v2/catalog/people?q=%s%%20zzzz" % first, token)[1]["items"])
        everyone = self.get("/api/v2/catalog/people", token)[1]["items"]
        self.assertEqual(20, len(everyone))   # limit's default
        names = [p["name"].lower() for p in self.get("/api/v2/catalog/people?limit=100", token)[1]["items"]]
        self.assertEqual(sorted(names), names)
        self.assertEqual(3, len(self.get("/api/v2/catalog/people?q=&limit=3", token)[1]["items"]))
        movies = self.get("/api/v2/catalog/people?media_scope=movie&limit=100&q=" + urllib.parse.quote(actor["Name"]), token)[1]["items"]
        self.assertIn(actor["Name"], [p["name"] for p in movies])
        self.assertEqual([], self.get("/api/v2/catalog/people?media_scope=audiobook", token)[1]["items"])
        for bad, where, code in (("limit=101", "query.limit", "out_of_range"), ("limit=0", "query.limit", "out_of_range"),
                                 ("media_scope=bogus", "query.media_scope", "invalid_enum"), ("Limit=2", "query.Limit", "unknown_parameter"),
                                 ("offset=2", "query.offset", "unknown_parameter")):
            body = self.problem(self.get("/api/v2/catalog/people?" + bad, token), 422, "validation_failed")
            self.assertEqual((where, code), (body["errors"][0]["location"], body["errors"][0]["code"]), bad)
        self.problem(self.call("/api/v2/catalog/people?q=a", token=token), 422, "validation_failed")   # the profile is required

    def test_collections_their_items_past_a_page_and_a_titles_own(self):
        token = self.token()
        cols = self.get("/api/v2/collections", token)[1]
        self.assertEqual(["Weekend Films", "Shows to Finish", "Everything Big"], [c["name"] for c in cols["items"]])
        big = next(c for c in cols["items"] if c["name"] == "Everything Big")
        self.assertEqual(250, big["item_count"])
        first = self.get("/api/v2/collections/%s/items?limit=200" % big["id"], token)[1]
        self.assertEqual(200, len(first["items"]))
        rest = self.get("/api/v2/collections/%s/items?limit=200&cursor=%s" % (big["id"], urllib.parse.quote(first["page"]["next_cursor"])), token)[1]
        self.assertEqual((50, False), (len(rest["items"]), rest["page"]["has_more"]))
        self.assertEqual(list(range(200, 250)), [x["position"] for x in rest["items"]])
        member = first["items"][0]["media_item_id"]
        withc = self.get("/api/v2/collections?contains_item=" + member, token)[1]["items"]
        self.assertTrue(next(c for c in withc if c["id"] == big["id"])["contains"])
        own = self.get("/api/v2/catalog/items/%s/collections" % member, token)[1]
        self.assertIn(big["id"], [c["id"] for c in own["items"] if c["source"] == "user"])
        self.problem(self.get("/api/v2/collections/nope/items", token), 404, "not_found")
        listed = self.get("/api/v2/catalog?source=user_collection&type=video&limit=200&collection_id=" + big["id"], token)[1]
        self.assertEqual(200, len(listed["items"]))
        sets, by_member, _ = silonative._box_sets(self.srv)
        sequel = next(v for v in self.srv.lib.items.values() if v.get("kind") == "movie" and v["Id"] in by_member
                      and silonative._box_set(self.srv, silonative_items.cid_of(self.srv, v)))
        boxed = self.get("/api/v2/catalog/items/%s/collections" % silonative_items.cid_of(self.srv, sequel), token)[1]
        self.assertIn("library", [c["source"] for c in boxed["items"]])

    def test_similar_cards_carry_the_profiles_own_state(self):
        token = self.token()
        genre = next(v["genres"][0] for v in self.srv.lib.items.values() if v.get("kind") == "movie" and v.get("genres"))
        film = next(v for v in self.srv.lib.items.values() if v.get("kind") == "movie" and (v.get("genres") or [None])[0] == genre)
        cards = self.get("/api/v2/recommendations/similar/%s?limit=5" % silonative_items.cid_of(self.srv, film), token)[1]["items"]
        self.assertTrue(cards)
        self.assertEqual({"played", "is_favorite", "in_watchlist", "not_interested"}, set(cards[0]["user_state"]) & {"played", "is_favorite", "in_watchlist", "not_interested"})
        self.assertIn("poster_url", cards[0])


# ------------------------------------------------------------------------------------------------ Home and user data

class HomeAndUserDataTests(Native):
    def setUp(self):
        self.tok = self.token()

    def sync(self, cid, ms, when=None, force=False):
        row = {"media_item_id": cid, "position_ms": ms, "duration_ms": 600000}
        if when:
            row["updated_at"] = when
        if force:
            row["force_overwrite"] = True
        return self.call("/api/v2/sync/progress", "POST", {"items": [row]}, token=self.tok, headers=MAIN)

    def cw(self):
        return {c["content_id"]: c for c in self.get("/api/v2/home/sections/%s/items" % silonative_items.SECTION_CW, self.tok)[1]["items"]}

    def test_home_sections_their_limits_and_a_sections_items(self):
        status, home, _ = self.get("/api/v2/home/sections?item_limit=2", self.tok)
        self.assertEqual(200, status)
        self.assertEqual(["continue_watching", "recently_added", "recently_added"], [s["section_type"] for s in home["sections"]])
        self.assertTrue(all(len(s["items"]) <= 2 and "has_more" not in s for s in home["sections"]))
        movies = self.get("/api/v2/home/sections/%s/items?item_limit=3" % silonative_items.SECTION_MOVIES, self.tok)[1]
        self.assertEqual((3, True, "Recently Added Movies"), (len(movies["items"]), movies["has_more"], movies["title"]))
        added = [c["added_at"] for c in movies["items"]]
        self.assertEqual(sorted(added, reverse=True), added)
        self.problem(self.get("/api/v2/home/sections/999/items", self.tok), 404, "not_found")
        self.problem(self.get("/api/v2/home/sections?item_limit=101", self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/home/sections?image_size=huge", self.tok), 422, "validation_failed")

    def test_a_section_cut_at_its_own_limit_says_no_has_more_and_the_catalog_pages_past_it(self):
        # 1.12.3 (has_more), as the QA server answers (2026-12-08): a section's own item_limit caps its cards and total_count with no
        # has_more; has_more only when the request's item_limit cut it; catalog?source=section&scope=home pages past the own limit
        for n in range(40, 46):
            self.sync(self.fresh(n)[1], 60000 + n)
        cw = "/api/v2/home/sections/%s/items" % silonative_items.SECTION_CW
        every = [c["content_id"] for c in self.get(cw + "?item_limit=100", self.tok)[1]["items"]]
        self.assertGreaterEqual(len(every), 6)
        whole = self.get(cw + "?item_limit=100", self.tok)[1]
        self.assertEqual((100, len(every), False), (whole["item_limit"], whole["total_count"], "has_more" in whole))
        try:
            self.assertEqual(200, self.call("/__harness/silo", "POST", {"native_continue_limit": 4}, host="127.0.0.1")[0])
            for asked in ("?item_limit=100", ""):
                own = self.get(cw + asked, self.tok)[1]
                self.assertEqual((every[:4], 4, 4, False), ([c["content_id"] for c in own["items"]], own["item_limit"], own["total_count"],
                                                            "has_more" in own), asked)
            cut = self.get(cw + "?item_limit=2", self.tok)[1]
            self.assertEqual((2, 2, 4, True), (len(cut["items"]), cut["item_limit"], cut["total_count"], cut.get("has_more")))
            past = self.get("/api/v2/catalog?source=section&scope=home&section_id=%s&limit=100&skip_total=true&seek=4"
                            % silonative_items.SECTION_CW, self.tok)[1]
            self.assertEqual(every[4:], [c["content_id"] for c in past["items"]])
            self.assertTrue(all(c["item_source"] in ("in_progress", "next_up") for c in past["items"]))
            self.assertFalse(past["page"]["has_more"])
            for bad in (0, -1, "20", True):
                self.assertEqual(400, self.call("/__harness/silo", "POST", {"native_continue_limit": bad}, host="127.0.0.1")[0], bad)
        finally:
            self.call("/__harness/silo", "POST", {"native_continue_limit": None}, host="127.0.0.1")

    def test_continue_watching_has_in_progress_and_next_up_cards(self):
        film, cid = self.fresh(10)
        self.assertEqual("success", self.sync(cid, 120000)[1]["items"][0]["status"])
        card = self.cw()[cid]
        self.assertEqual(("in_progress", 120.0, 600.0), (card["item_source"], card["position_seconds"], card["duration_seconds"]))
        self.assertIn("progress_updated_at", card)
        series, scid = self.fresh(7, "series")
        eps = self.srv.lib.episodes_of(series["Id"])
        self.assertEqual(204, self.call("/api/v2/watched/" + silonative_items.cid_of(self.srv, eps[0]), "POST", token=self.tok, headers=MAIN)[0])
        nxt = self.cw()[silonative_items.cid_of(self.srv, eps[1])]
        self.assertEqual(("next_up", scid), (nxt["item_source"], nxt["series_id"]))
        self.assertEqual(silonative_items.cid_of(self.srv, eps[1]), self.get("/api/v2/catalog/items/" + scid, self.tok)[1]["play_content_id"])

    def test_of_two_episodes_in_progress_the_series_plays_the_one_played_last(self):
        # Nixie 1.23.1: the episode rows carry no dates, so only play_content_id says which (it was the first in order)
        series, scid = self.fresh(8, "series")
        eps = self.srv.lib.episodes_of(series["Id"])
        named = lambda: self.get("/api/v2/catalog/items/" + scid, self.tok)[1]["play_content_id"]
        try:
            for e in (eps[1], eps[3]):
                self.srv.lib.report(e["Id"], 600_000_000)
                time.sleep(0.02)
            self.assertEqual(silonative_items.cid_of(self.srv, eps[3]), named())
            time.sleep(0.02)
            self.srv.lib.report(eps[1]["Id"], 700_000_000)
            self.assertEqual(silonative_items.cid_of(self.srv, eps[1]), named())
            first = self.get("/api/v2/catalog/series/%s/seasons" % scid, self.tok)[1]["items"][0]
            rows = self.get("/api/v2/catalog/items/%s/episodes" % first["content_id"], self.tok)[1]["items"]
            self.assertTrue([r for r in rows if (r.get("user_data") or {}).get("is_in_progress")])
            self.assertFalse([r for r in rows if "progress_updated_at" in (r.get("user_data") or {}) or "progress_updated_at" in r])
        finally:
            for e in (eps[1], eps[3]):
                self.srv.lib.report(e["Id"], 0)

    def test_dismissals_hide_until_played_again(self):
        film, cid = self.fresh(11)
        self.sync(cid, 60000)
        card = self.cw()[cid]
        self.problem(self.call("/api/v2/home/dismissals/continue_watching/" + cid, "PUT", {}, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.problem(self.call("/api/v2/home/dismissals/everywhere/" + cid, "PUT", {}, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.assertEqual(204, self.call("/api/v2/home/dismissals/continue_watching/" + cid, "PUT",
                                        {"progress_updated_at": card["progress_updated_at"]}, token=self.tok, headers=MAIN)[0])
        self.assertNotIn(cid, self.cw())
        time.sleep(0.05)
        self.sync(cid, 90000)   # played again
        self.assertIn(cid, self.cw())
        series, scid = self.fresh(8, "series")
        eps = self.srv.lib.episodes_of(series["Id"])
        self.call("/api/v2/watched/" + silonative_items.cid_of(self.srv, eps[0]), "POST", token=self.tok, headers=MAIN)
        nxt = silonative_items.cid_of(self.srv, eps[1])
        self.assertIn(nxt, self.cw())
        self.problem(self.call("/api/v2/home/dismissals/next_up/" + nxt, "PUT", {}, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.assertEqual(204, self.call("/api/v2/home/dismissals/next_up/" + nxt, "PUT", {"series_id": scid}, token=self.tok, headers=MAIN)[0])
        self.assertNotIn(nxt, self.cw())
        self.assertEqual(204, self.call("/api/v2/home/dismissals/next_up/" + nxt, "DELETE", token=self.tok, headers=MAIN)[0])
        # undismissing names the card; the dismissal of the show was by its id
        self.call("/api/v2/home/dismissals/next_up/" + scid, "DELETE", token=self.tok, headers=MAIN)
        silonative.state(self.srv).dismissals["prof-main"].pop(("next_up", scid), None)
        self.assertIn(nxt, self.cw())

    def test_an_episodes_dismissal_from_either_row_drops_the_whole_show_from_both(self):
        # 1.12 (B8): dismissHomeItem: "Dismissing an episode or series drops the whole show: every card of it leaves both rows"
        series, scid = self.fresh(9, "series")
        eps = self.srv.lib.episodes_of(series["Id"])
        under = silonative_items.cid_of(self.srv, eps[1])
        self.sync(under, 60000)
        self.assertEqual("in_progress", self.cw()[under]["item_source"])
        self.assertEqual(204, self.call("/api/v2/home/dismissals/next_up/" + under, "PUT", {"series_id": scid}, token=self.tok, headers=MAIN)[0])
        self.assertNotIn(under, self.cw())   # a next_up dismissal takes its show's card under way too
        self.assertEqual(204, self.call("/api/v2/home/dismissals/next_up/" + under, "DELETE", token=self.tok, headers=MAIN)[0])
        self.assertIn(under, self.cw())

    def test_progress_lists_newest_first_by_status(self):
        a, acid = self.fresh(20)
        b, bcid = self.fresh(21)
        self.sync(acid, 30000, "2026-11-30T10:00:00.000Z", force=True)
        self.sync(bcid, 40000, "2026-11-30T11:00:00.000Z", force=True)
        rows = self.get("/api/v2/progress?status=in_progress&limit=200", self.tok)[1]["items"]
        mine = [r["media_item_id"] for r in rows if r["media_item_id"] in (acid, bcid)]
        self.assertEqual([bcid, acid], mine)
        row = next(r for r in rows if r["media_item_id"] == acid)
        self.assertEqual({"media_item_id", "position_seconds", "duration_seconds", "completed", "updated_at"}, set(row))
        self.assertEqual((30.0, False), (row["position_seconds"], row["completed"]))
        self.call("/api/v2/watched/" + bcid, "POST", token=self.tok, headers=MAIN)
        done = [r["media_item_id"] for r in self.get("/api/v2/progress?status=completed&limit=200", self.tok)[1]["items"]]
        self.assertIn(bcid, done)
        self.problem(self.get("/api/v2/progress?status=paused", self.tok), 422, "validation_failed")
        page = self.get("/api/v2/progress?limit=1", self.tok)[1]
        self.assertTrue(page["page"]["has_more"])
        self.assertEqual(1, len(self.get("/api/v2/progress?limit=1&cursor=" + urllib.parse.quote(page["page"]["next_cursor"]), self.tok)[1]["items"]))

    def test_sync_progress_answers_each_item_and_the_newest_write_wins(self):
        film, cid = self.fresh(30)
        series, scid = self.film(1, "series")
        rows = [{"media_item_id": cid, "position_ms": 50000, "duration_ms": 600000, "updated_at": "2026-11-30T12:00:00.000Z", "client_ref": "a"},
                {"media_item_id": "movie-tmdb-0", "position_ms": 1, "duration_ms": 2},
                {"media_item_id": scid, "position_ms": 1, "duration_ms": 2}]
        status, out, _ = self.call("/api/v2/sync/progress", "POST", {"items": rows}, token=self.tok, headers=MAIN)
        self.assertEqual(200, status)
        self.assertEqual(["success", "failure", "failure"], [r["status"] for r in out["items"]])
        self.assertEqual("a", out["items"][0]["client_ref"])
        self.assertEqual((404, 422), (out["items"][1]["failure"]["status"], out["items"][2]["failure"]["status"]))
        self.assertEqual({"total": 3, "succeeded": 1, "failed": 2}, out["summary"])
        self.sync(cid, 10000, "2026-11-29T12:00:00.000Z")   # older: kept as it was
        self.assertEqual(50.0, self.cw()[cid]["position_seconds"])
        self.sync(cid, 10000, "2026-11-29T12:00:00.000Z", force=True)
        self.assertEqual(10.0, self.cw()[cid]["position_seconds"])
        self.sync(cid, 590000)   # past 90 %: finished
        self.assertTrue(self.get("/api/v2/catalog/items/" + cid, self.tok)[1]["user_state"]["played"])
        self.problem(self.call("/api/v2/sync/progress", "POST", {"items": [rows[0]] * 101}, token=self.tok, headers=MAIN), 422, "validation_failed")

    def test_clearing_a_position_takes_it_out_of_continue_watching(self):
        film, cid = self.fresh(31)
        self.sync(cid, 70000)
        self.assertIn(cid, self.cw())
        self.assertEqual(204, self.call("/api/v2/progress/%s/position" % cid, "DELETE", token=self.tok, headers=MAIN)[0])
        self.assertNotIn(cid, self.cw())
        self.assertEqual(204, self.call("/api/v2/progress/%s/position" % cid, "DELETE", token=self.tok, headers=MAIN)[0])   # no-op
        self.problem(self.call("/api/v2/progress/%s/position" % self.film(0, "series")[1], "DELETE", token=self.tok, headers=MAIN), 422, "validation_failed")
        self.problem(self.call("/api/v2/progress/movie-tmdb-0/position", "DELETE", token=self.tok, headers=MAIN), 404, "not_found")

    def test_favourites_and_marks_show_in_every_later_read(self):
        film, cid = self.fresh(40)
        self.assertEqual(204, self.call("/api/v2/favorites/" + cid, "PUT", token=self.tok, headers=MAIN)[0])
        self.assertEqual(204, self.call("/api/v2/favorites/" + cid, "PUT", token=self.tok, headers=MAIN)[0])   # again: the same
        self.assertTrue(self.get("/api/v2/catalog/items/" + cid, self.tok)[1]["user_state"]["is_favorite"])
        self.assertTrue(self.srv.lib.user[film["Id"]]["favorite"])   # the primary profile's data is the layer's
        self.assertEqual(204, self.call("/api/v2/favorites/" + cid, "DELETE", token=self.tok, headers=MAIN)[0])
        self.assertFalse(self.get("/api/v2/catalog/items/" + cid, self.tok)[1]["user_state"]["is_favorite"])
        self.problem(self.call("/api/v2/favorites/movie-tmdb-0", "PUT", token=self.tok, headers=MAIN), 404, "not_found")
        series, scid = self.fresh(9, "series")
        self.assertEqual(204, self.call("/api/v2/watched/" + scid, "POST", token=self.tok, headers=MAIN)[0])
        self.assertTrue(all(self.srv.lib.user[e["Id"]]["played"] for e in self.srv.lib.episodes_of(series["Id"])))
        self.assertTrue(self.get("/api/v2/catalog/items/" + scid, self.tok)[1]["user_data"]["played"])
        seasons = self.get("/api/v2/catalog/series/%s/seasons" % scid, self.tok)[1]["items"]
        self.assertTrue(all(s["user_data"]["played"] for s in seasons))
        self.assertEqual(204, self.call("/api/v2/watched/" + scid, "DELETE", token=self.tok, headers=MAIN)[0])
        self.assertFalse(self.get("/api/v2/catalog/items/" + scid, self.tok)[1]["user_state"]["played"])
        self.problem(self.call("/api/v2/watched/movie-tmdb-0", "POST", token=self.tok, headers=MAIN), 404, "not_found")

    def test_each_profile_has_its_own_user_data(self):
        self.modes(native_profiles="pin")
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=self.tok)[1]["profile_token"]
        locked = {"X-Profile-Id": "prof-locked", "X-Profile-Token": proof}
        film, cid = self.fresh(50)
        self.assertEqual(204, self.call("/api/v2/watched/" + cid, "POST", token=self.tok, headers=locked)[0])
        self.assertTrue(self.get("/api/v2/catalog/items/" + cid, self.tok, locked)[1]["user_state"]["played"])
        self.assertFalse(self.get("/api/v2/catalog/items/" + cid, self.tok)[1]["user_state"]["played"])
        self.assertFalse((self.srv.lib.user.get(film["Id"]) or {}).get("played"))


# ------------------------------------------------------------------------------------------------ playback

def start_body(srv, profile, file_id, attempt=None, **extra):
    body = {"installation_id": silonative_play.installation_id(srv), "protocol_version": 3, "client_features": ["paused_timeout_v1"],
            "file_id": file_id, "profile_id": profile, "playback_attempt_id": attempt or str(uuid.uuid4()), "quality_preference": "auto",
            "subtitle_fidelity_preference": "allow_simplified_rendering",
            "client_capabilities": {"video_evidence": "declared", "audio_evidence": "declared", "codecs_video": ["h264"],
                                    "codecs_video_hardware": [], "codecs_audio": ["aac", "ac3"], "containers": ["mkv", "mp4"], "hdr": False},
            "client_playback_context": {"protocol_version": 3, "form_factor": "desktop", "app_version": "1.11.0", "device": {"platform": "windows"},
                                        "output": {}, "deliveries": {}}}
    body.update(extra)
    return body


class PlaybackTests(Native):
    def setUp(self):
        self.tok = self.token()
        self.item, self.cid = self.fresh(60)
        self.fid = self.srv.silo_source_id(self.item["Id"])

    def start(self, **extra):
        status, d, _ = self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.fid, **extra), token=self.tok, headers=MAIN)
        self.assertEqual(201, status, d)
        return d

    def progress(self, sid, seq, pos, paused=False, body=None):
        return self.call("/api/v2/playback/%s/progress" % sid, "POST", body or {"installation_id": silonative_play.installation_id(self.srv),
                                                                              "sequence": seq, "position": pos, "is_paused": paused},
                         token=self.tok, headers=MAIN)

    def stop(self, sid, stop_id=None, **sample):
        body = {"installation_id": silonative_play.installation_id(self.srv), "stop_id": stop_id or str(uuid.uuid4())}
        body.update(sample)
        return self.call("/api/v2/playback/" + sid, "DELETE", body, token=self.tok, headers=MAIN)

    def media(self, url, **headers):
        return self.call(url, headers=headers, raw=True)

    def test_capabilities_with_the_installation_and_deliveries(self):
        status, caps, hdrs = self.get("/api/v2/playback/capabilities", self.tok)
        self.assertEqual((200, [3]), (status, caps["protocol_versions"]))
        self.assertEqual(["original_http", "server_remux_progressive", "server_remux_hls", "server_transcode_hls"], caps["deliveries"])
        self.assertIn("sequenced_progress_v1", caps["features"])
        self.assertEqual(silonative_play.installation_id(self.srv), caps["installation_id"])
        self.assertEqual(304, self.get("/api/v2/playback/capabilities", self.tok, dict(MAIN, **{"If-None-Match": hdrs["etag"]}), raw=True)[0])
        self.problem(self.call("/api/v2/playback/capabilities", token=self.tok), 422, "validation_failed")

    def test_start_answers_each_delivery_and_a_terminal_refusal(self):
        for delivery in ("original_http", "server_remux_progressive", "server_remux_hls", "server_transcode_hls"):
            self.modes(native_delivery=delivery)
            d = self.start()
            plan = d["playback_plan"]
            self.assertEqual(("playable", delivery, d["session_id"]), (d["outcome"], plan["delivery"], plan["session_id"]))
            for key in ("protocol_version", "plan_id", "plan_attempt_key", "delivery", "stream", "timeline", "selected_tracks", "effective_recipe",
                        "claims", "subtitle", "transformations", "applied_quirks", "runtime_corrections", "available_qualities",
                        "degradation_warnings", "decision_reason", "requested_media_file_id", "effective_media_file_id", "source",
                        "subtitle_fidelity_policy"):
                self.assertIn(key, plan)   # the OpenAPI's required plan fields
            hls = delivery.endswith("_hls")
            self.assertRegex(plan["stream"]["url"], r"^/api/v2/%s\?st=[A-Za-z0-9_-]+\.[A-Za-z0-9_-]{22}$" % (
                "playback/transcode/%s/master\\.m3u8" % d["session_id"] if hls else "stream/" + d["session_id"]))
            self.assertEqual(("hls" if hls else "http_progressive", "none"), (plan["stream"]["protocol"], plan["stream"]["header_refresh"]))
            self.assertEqual(3, len(plan["subtitle"]["inventory"]))
        self.modes(native_delivery="terminal", native_terminal_reason="source_unreadable")
        d = self.start()
        self.assertEqual(("adaptation_unavailable", "source_unreadable", False), (d["outcome"], d["terminal"]["reason"], d["terminal"]["retryable"]))
        self.assertNotIn("session_id", d)

    def test_a_rung_as_the_quality_preference_transcodes_to_it(self):
        d = self.start(quality_preference="480p")
        plan = d["playback_plan"]
        self.assertEqual(("server_transcode_hls", "480p", 480), (plan["delivery"], plan["active_quality"], plan["effective_recipe"]["height"]))

    def test_start_refusals_and_the_attempts_idempotency(self):
        bad = start_body(self.srv, "prof-main", self.fid, protocol_version=2)
        body = self.problem(self.call("/api/v2/playback/start", "POST", bad, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.assertEqual("protocol_version must be 3", body["detail"])
        missing = start_body(self.srv, "prof-main", self.fid)
        missing.pop("client_capabilities")
        self.problem(self.call("/api/v2/playback/start", "POST", missing, token=self.tok, headers=MAIN), 422, "validation_failed")
        self.problem(self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.fid, installation_id="old"), token=self.tok,
                               headers=MAIN), 409, "installation_changed")
        self.problem(self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-other", self.fid), token=self.tok, headers=MAIN),
                     422, "validation_failed")
        self.problem(self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", "nope"), token=self.tok, headers=MAIN), 404, "not_found")
        attempt = str(uuid.uuid4())
        first = self.start(playback_attempt_id=attempt)
        self.assertEqual(first, self.start(playback_attempt_id=attempt))
        self.problem(self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.fid, attempt, start_position=5),
                               token=self.tok, headers=MAIN), 409, "idempotency_conflict")

    def test_progress_by_sequence_applied_stale_replayed_and_conflict(self):
        sid = self.start()["session_id"]
        self.assertEqual({"outcome": "applied", "accepted": {"sequence": 2, "position": 30.0, "is_paused": False}}, self.progress(sid, 2, 30)[1])
        stale = self.progress(sid, 1, 10)[1]
        self.assertEqual(("stale_sample", 2), (stale["outcome"], stale["accepted"]["sequence"]))
        self.assertEqual("replayed", self.progress(sid, 2, 30)[1]["outcome"])
        self.problem(self.progress(sid, 2, 31), 409, "progress_conflict")
        self.assertEqual("applied", self.progress(sid, 3, 25)[1]["outcome"])   # a higher sequence wins even backward
        rows = self.get("/api/v2/progress?status=in_progress&limit=200", self.tok)[1]["items"]
        self.assertEqual(25.0, next(r for r in rows if r["media_item_id"] == self.cid)["position_seconds"])
        self.problem(self.progress(sid, 4, 1, body={"sequence": 4, "position": 1, "is_paused": False}), 422, "validation_failed")
        self.problem(self.progress(sid, 4, 1, body={"installation_id": "old", "sequence": 4, "position": 1, "is_paused": False}), 409, "installation_changed")
        self.problem(self.progress(sid, 0, 1), 422, "validation_failed")
        self.problem(self.progress("nope", 1, 1), 404, "not_found")
        kinds = [r["kind"] for r in self.srv.summary()["reports"] if r.get("play_session") == sid]
        self.assertEqual(["NativeStart", "NativeProgress", "NativeProgress"], kinds)

    def test_a_session_with_no_progress_for_the_idle_time_ends(self):
        self.modes(native_idle_timeout=1)
        attempt = str(uuid.uuid4())
        d = self.start(playback_attempt_id=attempt)
        sid = d["session_id"]
        self.assertEqual("applied", self.progress(sid, 1, 5)[1]["outcome"])
        time.sleep(1.3)
        self.problem(self.progress(sid, 2, 6), 404, "not_found")
        stop = self.stop(sid)[1]
        self.assertEqual("replayed", stop["outcome"])
        self.assertEqual(str(uuid.uuid5(uuid.NAMESPACE_URL, "fake-silo-stop:%s:expiry" % sid)), stop["stop_id"])
        again = self.start(playback_attempt_id=attempt)
        self.assertEqual(("adaptation_unavailable", "session_expired", True), (again["outcome"], again["terminal"]["reason"], again["terminal"]["retryable"]))
        self.problem(self.media(d["playback_plan"]["stream"]["url"]), 410, "playback_session_ended")

    def test_a_session_paused_too_long_is_410(self):
        self.modes(native_paused_timeout=1)
        sid = self.start()["session_id"]
        self.progress(sid, 1, 5, paused=True)
        time.sleep(1.2)
        self.problem(self.progress(sid, 2, 5, paused=True), 410, "playback_session_paused_timeout")
        quiet = self.start(client_features=[])["session_id"]   # without paused_timeout_v1
        self.progress(quiet, 1, 5, paused=True)
        time.sleep(1.2)
        self.problem(self.progress(quiet, 2, 5, paused=True), 410, "playback_session_ended")

    def test_an_administrator_ends_a_session(self):
        d = self.start()
        sid = d["session_id"]
        ended = self.call("/__harness/silo-native", "POST", {"end_session": sid}, host="127.0.0.1")[1]["done"]["ended"]
        self.assertEqual([sid], ended)
        self.problem(self.progress(sid, 1, 5), 410, "playback_session_ended")
        self.problem(self.media(d["playback_plan"]["stream"]["url"]), 410, "playback_session_ended")
        self.assertEqual("replayed", self.stop(sid)[1]["outcome"])

    def test_the_first_stop_wins_and_every_retry_replays_its_receipt(self):
        sid = self.start()["session_id"]
        self.progress(sid, 1, 100)
        self.problem(self.stop(sid, "not-a-uuid"), 422, "validation_failed")
        self.problem(self.stop(sid, str(uuid.uuid5(uuid.NAMESPACE_URL, "fake-silo-stop:%s:expiry" % sid))), 400, "bad_request")
        self.problem(self.stop(sid, sequence=2), 422, "validation_failed")
        stop_id = str(uuid.uuid4())
        first = self.stop(sid, stop_id, sequence=2, position=140.0, is_paused=False)[1]
        self.assertEqual(("stopped", stop_id, 140.0), (first["outcome"], first["stop_id"], first["accepted"]["position"]))
        self.assertIn("history_id", first)
        again = self.stop(sid, str(uuid.uuid4()))[1]
        self.assertEqual(("replayed", stop_id, first["history_id"]), (again["outcome"], again["stop_id"], again["history_id"]))
        stops = [r for r in self.srv.summary()["reports"] if r["kind"] == "NativeStop" and r["play_session"] == sid]
        self.assertEqual([1400000000], [r["position"] for r in stops])   # one stop, at its spot (ticks)
        self.assertEqual(140.0, next(r for r in self.get("/api/v2/progress?limit=200", self.tok)[1]["items"] if r["media_item_id"] == self.cid)["position_seconds"])
        self.problem(self.progress(sid, 3, 150), 404, "not_found")
        done = self.start()["session_id"]
        self.stop(done, sequence=1, position=580.0)   # past 90 %: played
        self.assertTrue(self.get("/api/v2/catalog/items/" + self.cid, self.tok)[1]["user_state"]["played"])

    def test_replan_gives_a_whole_new_plan_for_the_same_session(self):
        attempt = str(uuid.uuid4())
        d = self.start(playback_attempt_id=attempt)
        sid, plan = d["session_id"], d["playback_plan"]

        def body(**extra):
            b = start_body(self.srv, "prof-main", self.fid)
            for k in ("file_id", "profile_id", "subtitle_fidelity_preference"):
                b.pop(k)
            b.update(playback_attempt_id=attempt, replan_request_id=str(uuid.uuid4()),
                     failed_plan_id=plan["plan_id"], plan_attempt_id=str(uuid.uuid4()), plan_attempt_key=plan["plan_attempt_key"],
                     attempted_plan_keys=[plan["plan_attempt_key"]], attempt_count=1, position_seconds=200.0,
                     selected_tracks={"audio": {"id": "file:%s:audio:1" % self.fid, "index": 1}, "subtitle": {"id": "x", "index": 0}},
                     operation="track_change")
            b.update(extra)
            return b
        first = body()
        status, new, _ = self.call("/api/v2/playback/%s/replan" % sid, "POST", first, token=self.tok, headers=MAIN)
        self.assertEqual(200, status, new)
        p2 = new["playback_plan"]
        self.assertEqual(sid, new["session_id"])
        self.assertNotEqual((plan["plan_id"], plan["stream"]["url"]), (p2["plan_id"], p2["stream"]["url"]))
        self.assertEqual((1, 0, "sidecar"), (p2["selected_tracks"]["audio"]["index"], p2["selected_tracks"]["subtitle"]["index"], p2["subtitle"]["mode"]))
        self.assertEqual(200.0, p2["timeline"]["player_start_seconds"])
        self.assertEqual(new, self.call("/api/v2/playback/%s/replan" % sid, "POST", first, token=self.tok, headers=MAIN)[1])   # replayed
        self.problem(self.call("/api/v2/playback/%s/replan" % sid, "POST", dict(first, position_seconds=1.0), token=self.tok, headers=MAIN),
                     409, "idempotency_conflict")
        self.problem(self.call("/api/v2/playback/%s/replan" % sid, "POST", body(), token=self.tok, headers=MAIN), 409, "conflict")   # superseded
        plan = p2
        q = self.call("/api/v2/playback/%s/replan" % sid, "POST", body(operation="quality_change", quality_preference="360p"),
                      token=self.tok, headers=MAIN)[1]["playback_plan"]
        self.assertEqual(("server_transcode_hls", "360p"), (q["delivery"], q["active_quality"]))
        self.stop(sid)
        plan = q
        self.problem(self.call("/api/v2/playback/%s/replan" % sid, "POST", body(), token=self.tok, headers=MAIN), 404, "not_found")

    def test_a_refused_replan_keeps_the_session_and_its_plan_and_its_stop_is_one(self):
        # 1.11.2: native_replan_terminal refuses every change as Silo refuses one it can't make
        self.modes(native_delivery="server_transcode_hls", native_replan_terminal="burn_in_unavailable")
        attempt = str(uuid.uuid4())
        d = self.start(playback_attempt_id=attempt)
        sid, plan = d["session_id"], d["playback_plan"]
        b = start_body(self.srv, "prof-main", self.fid)
        for k in ("file_id", "profile_id", "subtitle_fidelity_preference"):
            b.pop(k)
        b.update(playback_attempt_id=attempt, replan_request_id=str(uuid.uuid4()), failed_plan_id=plan["plan_id"],
                 plan_attempt_id=str(uuid.uuid4()), plan_attempt_key=plan["plan_attempt_key"], attempted_plan_keys=[],
                 attempt_count=1, position_seconds=60.0, selected_tracks={"audio": {"id": "file:%s:audio:1" % self.fid, "index": 1}},
                 operation="track_change")
        status, refused, _ = self.call("/api/v2/playback/%s/replan" % sid, "POST", b, token=self.tok, headers=MAIN)
        self.assertEqual(200, status, refused)
        self.assertEqual(("adaptation_unavailable", "burn_in_unavailable", False),
                         (refused["outcome"], refused["terminal"]["reason"], refused["terminal"]["retryable"]))
        self.assertNotIn("playback_plan", refused)
        self.assertEqual(200, self.media(plan["stream"]["url"])[0])   # the plan it had plays on
        self.assertEqual(200, self.progress(sid, 1, 61)[0])
        self.stop(sid)
        self.assertEqual(1, len([r for r in self.srv.reports if r.get("kind") == "NativeStop" and r.get("play_session") == sid]))
        replans = [r for r in self.srv.reports if r.get("kind") == "NativeReplan" and r.get("play_session") == sid]
        self.assertEqual([("track_change", "burn_in_unavailable")], [(r["operation"], r["refused"]) for r in replans])

    def test_a_replan_whose_stream_fails_is_taken_and_its_session_stays_open_until_a_stop(self):
        # 1.11.2: native_replan_media_fails: Silo takes the replan, but the player can't load its new stream
        self.modes(native_delivery="server_transcode_hls", native_replan_media_fails=True)
        attempt = str(uuid.uuid4())
        d = self.start(playback_attempt_id=attempt)
        sid, plan = d["session_id"], d["playback_plan"]
        self.assertEqual(200, self.media(plan["stream"]["url"])[0])   # the start's stream plays
        b = start_body(self.srv, "prof-main", self.fid)
        for k in ("file_id", "profile_id", "subtitle_fidelity_preference"):
            b.pop(k)
        b.update(playback_attempt_id=attempt, replan_request_id=str(uuid.uuid4()), failed_plan_id=plan["plan_id"],
                 plan_attempt_id=str(uuid.uuid4()), plan_attempt_key=plan["plan_attempt_key"], attempted_plan_keys=[],
                 attempt_count=1, position_seconds=60.0, selected_tracks={"audio": {"id": "file:%s:audio:1" % self.fid, "index": 1}},
                 operation="track_change")
        status, taken, _ = self.call("/api/v2/playback/%s/replan" % sid, "POST", b, token=self.tok, headers=MAIN)
        self.assertEqual((200, "playable", sid), (status, taken["outcome"], taken["session_id"]))
        self.problem(self.media(taken["playback_plan"]["stream"]["url"]), 500, "internal_error")
        self.assertEqual(200, self.progress(sid, 1, 61)[0])   # open until a stop
        self.stop(sid)
        self.assertEqual(1, len([r for r in self.srv.reports if r.get("kind") == "NativeStop" and r.get("play_session") == sid]))

    def test_the_stream_answers_its_bytes_by_its_signed_reference(self):
        d = self.start()
        url = d["playback_plan"]["stream"]["url"]
        with open(self.srv.media["path"], "rb") as f:
            whole = f.read()
        status, data, hdrs = self.media(url)
        self.assertEqual((200, whole), (status, data))
        status, data, hdrs = self.media(url, Range="bytes=100-199")
        self.assertEqual((206, whole[100:200], "bytes 100-199/%d" % len(whole)), (status, data, hdrs["content-range"]))
        self.assertEqual(200, self.call(url, "HEAD", raw=True)[0])
        bare = url.split("?")[0]
        self.problem(self.media(bare), 401, "authentication_required")
        # a Bearer or token= instead: header-authenticated media needs the profile selector too (1.11, the review)
        body = self.problem(self.call(bare, token=self.tok, raw=True), 422, "validation_failed")
        self.assertEqual("header.x-profile-id", body["errors"][0]["location"])
        self.assertEqual(200, self.call(bare, token=self.tok, headers=MAIN, raw=True)[0])
        self.problem(self.media(bare + "?token=" + self.tok), 422, "validation_failed")
        self.assertEqual(200, self.media(bare + "?token=" + self.tok, **MAIN)[0])
        self.modes(native_profiles="pin")
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=self.tok)[1]["profile_token"]
        self.problem(self.call(bare, token=self.tok, headers={"X-Profile-Id": "prof-locked"}, raw=True), 403, "profile_verification_required")
        self.problem(self.call(bare, token=self.tok, headers={"X-Profile-Id": "prof-locked", "X-Profile-Token": proof}, raw=True),
                     403, "permission_denied")   # another profile's session
        self.problem(self.media(url[:-4] + "AAAA"), 401, "invalid_token")
        other = self.start()["session_id"]
        self.problem(self.media("/api/v2/stream/%s?%s" % (other, url.split("?")[1])), 401, "invalid_token")   # another session's st
        st = urllib.parse.unquote(url.split("st=")[1])
        with open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8") as f:
            log = f.read()
        self.assertNotIn(st, log)   # a credential: the request log redacts it
        self.assertIn('"st": ["<redacted>"]', log)

    def test_an_expired_stream_reference_is_401_and_a_replan_gives_a_new_one(self):
        self.modes(native_st_ttl=1)
        d = self.start()
        time.sleep(1.2)
        body = self.problem(self.media(d["playback_plan"]["stream"]["url"]), 401, "invalid_token")
        self.assertIn("expired", body["detail"])

    def test_signing_out_ends_the_sessions_stream_references(self):
        pair = self.login()
        status, d, _ = self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.fid), token=pair["access_token"], headers=MAIN)
        url = d["playback_plan"]["stream"]["url"]
        self.assertEqual(206, self.media(url, Range="bytes=0-9")[0])
        self.call("/api/v2/auth/logout", "POST", token=pair["access_token"])
        self.problem(self.media(url), 401, "invalid_token")

    # devlogs (2026-12-06, the stall watch): a stream that breaks mid-file
    def fault_log(self, want):
        """The faulty stream's log entries, once ``want`` of them holds (each is written when its response ends; up to 5 s)."""
        deadline = time.monotonic() + 5
        while True:
            with open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8") as f:
                entries = [json.loads(line) for line in f if line.strip()]
            found = [e for e in entries if e.get("route") == "native-stream" and (e.get("report") or {}).get("range_from") is not None]
            if want(found) or time.monotonic() > deadline:
                return found
            time.sleep(0.1)

    def test_the_stream_fault_is_a_setting_the_harness_and_a_runs_start_can_set(self):
        good = {"kind": "silent", "at_s": 12, "for_s": 35}
        self.addCleanup(self.srv.silo.__setitem__, "native_stream_fault", self.srv.silo.get("native_stream_fault"))
        status, answer, _ = self.call("/__harness/silo", "POST", {"native_stream_fault": good}, host="127.0.0.1")
        self.assertEqual((200, good), (status, answer["native_stream_fault"]))
        for bad in ({"kind": "slow"}, {"kind": "close", "at_s": -1}, {"kind": "close", "every": 3}, "silent"):
            self.assertEqual(400, self.call("/__harness/silo", "POST", {"native_stream_fault": bad}, host="127.0.0.1")[0], bad)
        self.assertEqual(200, self.call("/__harness/silo", "POST", {"native_stream_fault": None}, host="127.0.0.1")[0])
        self.assertTrue(server.stream_fault_ok({"kind": "close", "at_s": 12, "for_s": 25}))
        self.assertIn("native_stream_fault", server.SILO_DEFAULTS, "FAKESERVER_SILO takes only the defaults' names")

    def test_a_stream_that_goes_silent_mid_file_keeps_its_connection_and_then_sends_the_rest(self):
        self.modes(native_stream_fault={"kind": "silent", "at_s": 120, "for_s": 1.5})
        url = self.start()["playback_plan"]["stream"]["url"]
        with open(self.srv.media["path"], "rb") as f:
            whole = f.read()
        at = len(whole) * 120 // 600
        conn = http.client.HTTPConnection("127.0.0.1", self.srv.port, timeout=15)
        conn.request("GET", url, headers={"Host": "localhost:%d" % self.srv.port})
        r = conn.getresponse()
        got, gaps, last = b"", [], time.monotonic()
        while True:
            chunk = r.read1(65536)
            if not chunk:
                break
            now = time.monotonic()
            gaps.append((now - last, len(got)))
            last = now
            got += chunk
        conn.close()
        self.assertEqual(whole, got)
        gap, before = max(gaps)
        self.assertGreaterEqual(gap, 1.3)
        self.assertEqual(at, before)            # the silence began at the fault's byte
        entry = [e for e in self.fault_log(lambda f: any(e["report"].get("fault") == "silent" for e in f))
                 if e["report"].get("fault") == "silent"][-1]["report"]
        self.assertEqual(("silent", at), (entry["fault"], entry["fault_at"]))
        self.assertGreaterEqual(entry["silent_until"] - entry["silent_from"], 1.4)
        # once: the next read is whole at once
        t0 = time.monotonic()
        self.assertEqual((200, whole), self.media(url)[:2])
        self.assertLess(time.monotonic() - t0, 1.0)

    def test_a_stream_that_closes_mid_file_answers_again_only_after_its_quiet_time(self):
        self.modes(native_stream_fault={"kind": "close", "at_s": 120, "for_s": 1.5})
        url = self.start()["playback_plan"]["stream"]["url"]
        with open(self.srv.media["path"], "rb") as f:
            whole = f.read()
        at = len(whole) * 120 // 600
        conn = http.client.HTTPConnection("127.0.0.1", self.srv.port, timeout=15)
        conn.request("GET", url, headers={"Host": "localhost:%d" % self.srv.port})
        r = conn.getresponse()
        self.assertEqual(len(whole), int(r.getheader("Content-Length")))
        with self.assertRaises(http.client.IncompleteRead) as cut:
            r.read()
        conn.close()
        self.assertEqual(whole[:at], cut.exception.partial)
        t0 = time.monotonic()
        status, data, hdrs = self.media(url, Range="bytes=%d-" % at)
        waited = time.monotonic() - t0
        self.assertEqual((206, whole[at:]), (status, data))
        self.assertGreaterEqual(waited, 1.0)
        log = self.fault_log(lambda f: len(f) >= 2 and f[-1]["report"].get("range_from") == at and "fault_wait_ms" in f[-1]["report"])
        self.assertEqual(("close", at), (log[-2]["report"]["fault"], log[-2]["report"]["fault_at"]))
        self.assertEqual(at, log[-1]["report"]["range_from"])
        self.assertGreater(log[-1]["report"]["fault_wait_ms"], 900)
        # after the quiet time: at once
        t0 = time.monotonic()
        self.assertEqual(206, self.media(url, Range="bytes=0-9")[0])
        self.assertLess(time.monotonic() - t0, 1.0)

    def test_a_progressive_remux_answers_from_the_start_whatever_the_range(self):
        self.modes(native_delivery="server_remux_progressive")
        url = self.start()["playback_plan"]["stream"]["url"]
        status, data, hdrs = self.media(url, Range="bytes=1000-")
        self.assertEqual((200, os.path.getsize(self.srv.media["path"])), (status, len(data)))

    def test_hls_a_static_master_playlist_and_its_segments_make_the_whole_file(self):
        self.modes(native_delivery="server_transcode_hls")
        d = self.start()
        url = d["playback_plan"]["stream"]["url"]
        status, master, hdrs = self.media(url)
        self.assertEqual((200, "application/vnd.apple.mpegurl"), (status, hdrs["content-type"]))
        text = master.decode()
        self.assertTrue(text.startswith("#EXTM3U"))
        variant = [line for line in text.splitlines() if line and not line.startswith("#")][0]
        self.assertRegex(variant, r"^master\.m3u8\?silo_rendition=video&st=")
        base = url.split("?")[0].rsplit("/", 1)[0] + "/"
        media = self.media(base + variant)[1].decode()
        self.assertIn("#EXT-X-ENDLIST", media)
        segs = [line for line in media.splitlines() if line and not line.startswith("#")]
        self.assertGreater(len(segs), 1)
        data = b"".join(self.media(base + s)[1] for s in segs)
        with open(self.srv.media["path"], "rb") as f:
            self.assertEqual(f.read(), data)
        total = sum(float(x) for x in re.findall(r"#EXTINF:([\d.]+),", media))
        self.assertAlmostEqual(600.0, total, places=1)
        self.problem(self.media("/api/v2/stream/%s?%s" % (d["session_id"], url.split("?")[1])), 404, "not_found")
        self.modes(native_delivery="original_http")
        direct = self.start()
        self.problem(self.media("/api/v2/playback/transcode/%s/master.m3u8?%s" % (direct["session_id"], direct["playback_plan"]["stream"]["url"].split("?")[1])),
                     404, "not_found")

    def test_subtitles_by_the_plans_inventory(self):
        d = self.start()
        inv = d["playback_plan"]["subtitle"]["inventory"]
        # Silo's combined order: the external file first (docs/SILO-PLAYBACK.md); each link gives its own track
        self.assertEqual(["external", "embedded", "embedded"], [x["source"] for x in inv])
        status, vtt, hdrs = self.media(inv[1]["url"])
        self.assertEqual((200, "text/vtt"), (status, hdrs["content-type"]))
        self.assertTrue(vtt.startswith(b"WEBVTT"))
        self.assertIn(b"[English]", vtt)
        ext = self.media(inv[0]["url"])[1]
        self.assertIn(b"Francais", ext)
        srt = self.media(inv[0]["url"].replace("/0.vtt?", "/0.srt?"))
        self.assertEqual("application/x-subrip", srt[2]["content-type"])
        self.problem(self.media(inv[0]["url"].replace("/0.vtt?", "/9.vtt?")), 404, "not_found")
        st = inv[0]["url"].split("st=")[1]
        self.assertEqual([], json.loads(self.media("/api/v2/stream/%s/subtitles/0/fonts?st=%s" % (d["session_id"], st))[1])["items"])

    def test_trickplay_and_the_watch_read(self):
        status, t, _ = self.get("/api/v2/watch/%s/trickplay?file_id=%s" % (self.cid, self.fid), self.tok)
        self.assertEqual(200, status)
        self.assertEqual((self.fid, 10000, 320, 10, 10), (t["file_id"], t["interval_ms"], t["thumbnail_width"], t["tile_columns"], t["tile_rows"]))
        sheet = self.media(t["sheets"][0]["url"])
        self.assertEqual((200, "image/jpeg"), (sheet[0], sheet[2]["content-type"]))
        self.problem(self.get("/api/v2/watch/%s/trickplay" % self.cid, self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/watch/%s/trickplay?file_id=other" % self.cid, self.tok), 404, "not_found")
        self.assertEqual(200, self.get("/api/v2/watch/%s/trickplay?file_id=%s" % (self.cid, self.fid), self.tok, {})[0])   # a profile is optional
        self.modes(native_trickplay=False)
        body = self.problem(self.get("/api/v2/watch/%s/trickplay?file_id=%s" % (self.cid, self.fid), self.tok), 404, "not_found")
        self.assertIn("seek-bar previews", body["detail"])
        w = self.get("/api/v2/watch/" + self.cid, self.tok)[1]
        self.assertEqual((self.fid, False, 600), (w["versions"][0]["file_id"], w["versions"][0]["trickplay_available"], w["versions"][0]["duration_seconds"]))

    def test_signed_artwork_expires_and_is_refused_as_silo_refuses_it(self):
        card = self.get("/api/v2/catalog?type=video&limit=1", self.tok)[1]["items"][0]
        status, png, hdrs = self.media(card["poster_url"])
        self.assertEqual((200, "image/png"), (status, hdrs["content-type"]))
        self.assertTrue(png.startswith(b"\x89PNG"))
        self.assertRegex(hdrs["cache-control"], r"^private, max-age=\d+, immutable, no-transform$")
        self.problem(self.media(card["poster_url"][:-2] + "zz"), 404, "not_found")
        self.problem(self.media(card["poster_url"].split("?")[0]), 404, "not_found")   # unsigned
        self.modes(native_art_ttl=1)
        fresh = self.get("/api/v2/catalog?type=video&limit=1", self.tok)[1]["items"][0]["poster_url"]
        self.assertEqual(card["poster_url"].split("?")[0], fresh.split("?")[0])   # the path, a client's image key, stays
        self.assertEqual(200, self.media(fresh)[0])
        time.sleep(2.2)
        self.problem(self.media(fresh), 404, "not_found")
        self.modes(native_art_refusal=403)
        self.problem(self.media(fresh), 403, "permission_denied")
        refusals = [json.loads(line).get("report", {}).get("problem") for line in open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8")]
        self.assertIn("artwork_expired", refusals)

    def test_a_signed_item_poster_link(self):
        exp = int(time.time()) + 60
        path = "/api/v2/item-posters/" + self.cid
        status, png, hdrs = self.media("%s?exp=%d&sig=%s" % (path, exp, silonative_play._sign(self.srv, "%s|%d" % (path, exp))))
        self.assertEqual((200, "image/png"), (status, hdrs["content-type"]))
        self.problem(self.media("%s?exp=%d&sig=%s" % (path, exp, "x" * 22)), 404, "not_found")

    def test_outside_art_is_unsigned_on_a_second_host_and_a_collections_on_silos_own(self):
        # 1.12.1: native_art_host "outside", as the owner's real Silo answered (2026-12-04): posters on image.tmdb.org, unsigned
        self.modes(native_art_host="outside")
        self.addCleanup(lambda: getattr(self.srv, "art_outside", None) and (self.srv.art_outside.close(), setattr(self.srv, "art_outside", None)))
        card = self.get("/api/v2/catalog?type=video&limit=1", self.tok)[1]["items"][0]
        m = re.fullmatch(r"http://127\.0\.0\.1:(\d+)(/t/p/w\d+/items~[0-9a-f]{32}~poster\.[0-9a-f]{12}\.png)", card["poster_url"])
        self.assertTrue(m, card["poster_url"])
        port, path = int(m.group(1)), m.group(2)
        self.assertNotEqual(self.srv.port, port)   # another host: its own port
        self.assertNotIn("?", card["backdrop_url"])
        self.assertTrue(card["backdrop_url"].startswith("http://127.0.0.1:%d/t/p/" % port))

        def outside(headers, at=path):
            conn = http.client.HTTPConnection("127.0.0.1", port, timeout=15)
            conn.request("GET", at, headers=headers)
            r = conn.getresponse()
            body, ctype = r.read(), r.getheader("Content-Type")
            conn.close()
            return r.status, body, ctype

        status, png, ctype = outside({})   # anyone, no token, no signature
        self.assertEqual((200, "image/png"), (status, ctype))
        self.assertTrue(png.startswith(b"\x89PNG"))
        self.assertEqual(404, outside({}, "/t/p/w300/nothing.png")[0])
        self.assertEqual(200, outside({"Authorization": "Bearer x", "X-Profile-Id": "prof-main"})[0])   # answered, and noted
        # 1.12.2 (the 1.12.1 review's Minor b): Silo's own headers by their prefix, x-silo-device-id and x-silo-device-name among them
        self.assertEqual(200, outside({"X-Silo-Device-Id": "d", "X-Silo-Device-Name": "n", "X-Profile-Anything": "p", "User-Agent": "Nixie/1"})[0])
        with open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8") as f:
            log = [json.loads(line) for line in f]
        seen = [e for e in log if e.get("route") == "outside-art" and e["path"] == path]
        self.assertEqual([[], ["authorization", "x-profile-id"], ["x-profile-anything", "x-silo-device-id", "x-silo-device-name"]],
                         [e["credentials"] for e in seen[-3:]])
        self.assertEqual("Nixie/1", seen[-1]["ua"])
        self.assertFalse(silonative_play.outside_forbidden("User-Agent"))
        self.assertTrue(silonative_play.outside_forbidden("X-SILO-Anything"))
        self.assertEqual("127.0.0.1:%d" % port, seen[-1]["host"])

        # a collection's: root-relative and unsigned on Silo's own address, answered with no token; Silo's web path, not a Jellyfin probe
        self.call("/__harness/silo-compat", "POST", {"reset": True}, host="127.0.0.1")
        cols = self.get("/api/v2/collections", self.tok)[1]["items"]
        url = cols[0]["poster_url"]
        self.assertRegex(url, r"^/images/collection-templates/w\d+/collections~[^~/]+~poster\.[0-9a-f]{12}\.png$")
        status, png, hdrs = self.media(url)
        self.assertEqual((200, "image/png"), (status, hdrs["content-type"]))
        self.assertEqual(404, self.media("/images/collection-templates/w500/nothing.png")[0])
        self.assertEqual(0, self.call("/__harness/silo-compat", host="127.0.0.1")[1]["probe"])

        # the mode is checked where it is set
        self.assertEqual(400, self.call("/__harness/silo", "POST", {"native_art_host": "elsewhere"}, host="127.0.0.1")[0])


# ------------------------------------------------------------------------------------------------ realtime

class Ws:
    """A test client for Silo's events socket: the ticket handshake, frames as dicts."""

    def __init__(self, test, ticket, query="", protocols=None):
        self.sock = socket.create_connection(("127.0.0.1", test.srv.port), timeout=10)
        key = base64.b64encode(os.urandom(16)).decode()
        offered = protocols if protocols is not None else "silo.events.v2, silo.ticket." + ticket
        req = ("GET /api/v2/events/ws%s HTTP/1.1\r\nHost: localhost:%d\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: %s\r\n"
               "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: %s\r\n\r\n" % (query, test.srv.port, key, offered))
        self.sock.sendall(req.encode())
        head = b""
        while b"\r\n\r\n" not in head:
            chunk = self.sock.recv(1)
            if not chunk:
                break
            head += chunk
        self.status = int(head.split(b" ")[1]) if head else 0
        self.headers = {k.lower(): v for k, _, v in (l.decode().partition(": ") for l in head.split(b"\r\n")[1:] if l)}
        self.buf = b""

    def _exact(self, n):
        while len(self.buf) < n:
            chunk = self.sock.recv(65536)
            if not chunk:
                raise ConnectionError("closed")
            self.buf += chunk
        out, self.buf = self.buf[:n], self.buf[n:]
        return out

    def frame(self):
        b1, b2 = self._exact(2)
        n = b2 & 0x7F
        if n == 126:
            n = struct.unpack(">H", self._exact(2))[0]
        elif n == 127:
            n = struct.unpack(">Q", self._exact(8))[0]
        payload = self._exact(n)
        if b1 & 0x0F == 8:
            return {"close": struct.unpack(">H", payload[:2])[0] if len(payload) >= 2 else None, "reason": payload[2:].decode()}
        return json.loads(payload)

    def send(self, obj):
        payload = json.dumps(obj).encode()
        mask = os.urandom(4)
        n = len(payload)
        head = bytes([0x81]) + (bytes([0x80 | n]) if n < 126 else bytes([0x80 | 126]) + struct.pack(">H", n))
        self.sock.sendall(head + mask + bytes(c ^ mask[i % 4] for i, c in enumerate(payload)))

    def until(self, pred, seconds=5):
        self.sock.settimeout(seconds)
        while True:
            f = self.frame()
            if pred(f):
                return f

    def close(self):
        try:
            self.sock.close()
        except OSError:
            pass


class EventsTests(Native):
    def setUp(self):
        self.tok = self.token()

    def ticket(self, headers=MAIN, token=None):
        status, t, _ = self.call("/api/v2/events/ws-ticket", "POST", token=token or self.tok, headers=headers)
        self.assertEqual(200, status, t)
        return t

    def open(self, query="", headers=MAIN):
        ws = Ws(self, self.ticket(headers)["ticket"], query)
        self.addCleanup(ws.close)
        self.assertEqual((101, "silo.events.v2"), (ws.status, ws.headers.get("sec-websocket-protocol")))
        return ws

    def test_capabilities_and_a_tickets_shape(self):
        status, caps, hdrs = self.call("/api/v2/events/capabilities", token=self.tok)   # no profile needed
        self.assertEqual((200, "available", 1, 5), (status, caps["state"], caps["schema_version"], caps["subscribe_grace_period_seconds"]))
        self.assertIn("user_state", caps["channels"])
        self.assertEqual(304, self.call("/api/v2/events/capabilities", token=self.tok, headers={"If-None-Match": hdrs["etag"]}, raw=True)[0])
        t = self.ticket()
        self.assertRegex(t["ticket"], r"^[A-Za-z0-9_-]{43}$")
        self.assertEqual((30, 300, "silo.events.v2"), (t["expires_in"], t["max_connection_seconds"], t["protocol"]))
        self.modes(native_events="disabled")
        self.assertEqual(("disabled", False), tuple(self.call("/api/v2/events/capabilities", token=self.tok)[1][k] for k in ("state", "allowed")))
        self.problem(self.call("/api/v2/events/ws-ticket", "POST", token=self.tok, headers=MAIN), 403, "permission_denied")

    def test_the_handshake_a_subscribe_and_marks_echoed_as_user_state_frames(self):
        ws = self.open()
        hello = ws.frame()
        self.assertEqual(("hello", 1, "subscribe"), (hello["type"], hello["schema_version"], hello["required_action"]))
        self.assertIn("user_state", hello["available_channels"])
        ws.send({"type": "subscribe", "request_id": "r1", "channels": ["user_state", "jobs"]})
        sub = ws.frame()
        self.assertEqual(("subscribed", "r1", ["user_state"]), (sub["type"], sub["request_id"], sub["channels"]))
        self.assertEqual("jobs", sub["rejected"][0]["channel"])
        snap = ws.frame()
        self.assertEqual(("snapshot", "user_state", None), (snap["type"], snap["channel"], snap["data"]))
        film, cid = self.fresh(70)
        self.call("/api/v2/favorites/" + cid, "PUT", token=self.tok, headers=MAIN)
        ev = ws.until(lambda f: f.get("type") == "event")
        self.assertEqual(("user_state", "user_state.changed"), (ev["channel"], ev["event"]))
        self.assertEqual({"profile_id": "prof-main", "content_id": cid, "change": "favorite", "is_favorite": True}, ev["data"])
        self.call("/api/v2/watched/" + cid, "POST", token=self.tok, headers=MAIN)
        ev = ws.until(lambda f: f.get("type") == "event")
        self.assertEqual(("watched", True), (ev["data"]["change"], ev["data"]["played"]))
        status, d, _ = self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.srv.silo_source_id(film["Id"])),
                                 token=self.tok, headers=MAIN)
        self.call("/api/v2/playback/" + d["session_id"], "DELETE", {"installation_id": silonative_play.installation_id(self.srv),
                                                                    "stop_id": str(uuid.uuid4()), "sequence": 1, "position": 30.0}, token=self.tok, headers=MAIN)
        ev = ws.until(lambda f: f.get("type") == "event" and f["data"].get("playback_stopped"))
        self.assertEqual("progress", ev["data"]["change"])

    def test_watchlist_changes_are_user_state_frames_with_in_watchlist_and_a_repeat_sends_none(self):
        """1.12 (Silo extras, B6): an add or removal (here or in Silo's own apps) is a "watchlist" frame carrying in_watchlist."""
        ws = self.open("?channels=user_state")
        ws.frame()
        film, cid = self.fresh(72)
        self.addCleanup(self.call, "/api/v2/watchlist/" + cid, "DELETE", None, self.tok, MAIN)
        self.assertEqual(204, self.call("/api/v2/watchlist/" + cid, "PUT", token=self.tok, headers=MAIN)[0])
        ev = ws.until(lambda f: f.get("type") == "event")
        self.assertEqual({"profile_id": "prof-main", "content_id": cid, "change": "watchlist", "in_watchlist": True}, ev["data"])
        sent = self.srv.nstate.events_sent["watchlist"]
        self.assertEqual(204, self.call("/api/v2/watchlist/" + cid, "PUT", token=self.tok, headers=MAIN)[0])   # already there
        self.assertEqual(sent, self.srv.nstate.events_sent["watchlist"])
        told = self.call("/__harness/silo-native", "POST", {"mark": {"content_id": cid, "watchlist": False}}, host="127.0.0.1")[1]["done"]["mark"]
        self.assertEqual(1, told["told"])
        ev = ws.until(lambda f: f.get("type") == "event")
        self.assertEqual(("watchlist", False), (ev["data"]["change"], ev["data"]["in_watchlist"]))
        self.assertFalse(self.get("/api/v2/catalog/items/" + cid, self.tok)[1]["user_state"]["in_watchlist"])

    def test_a_ticket_is_single_use_and_the_subprotocols_are_required(self):
        t = self.ticket()["ticket"]
        first = Ws(self, t)
        self.addCleanup(first.close)
        self.assertEqual(101, first.status)
        again = Ws(self, t)
        self.addCleanup(again.close)
        self.assertEqual(401, again.status)
        bare = Ws(self, self.ticket()["ticket"], protocols="silo.events.v2")
        self.addCleanup(bare.close)
        self.assertEqual(401, bare.status)

    def test_declared_channels_reach_only_the_profiles_own_events_and_marks_made_in_silos_web_app(self):
        ws = self.open("?channels=user_state,catalog")
        self.assertEqual("none", ws.frame()["required_action"])
        self.modes(native_profiles="pin")
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=self.tok)[1]["profile_token"]
        film, cid = self.fresh(71)
        self.call("/api/v2/favorites/" + cid, "PUT", token=self.tok, headers={"X-Profile-Id": "prof-locked", "X-Profile-Token": proof})
        told = self.call("/__harness/silo-native", "POST", {"mark": {"content_id": cid, "played": True}}, host="127.0.0.1")[1]["done"]["mark"]
        self.assertEqual(1, told["told"])
        ev = ws.until(lambda f: f.get("type") == "event")
        self.assertEqual(("watched", cid), (ev["data"]["change"], ev["data"]["content_id"]))   # the PIN profile's favourite never came
        self.assertTrue(self.get("/api/v2/catalog/items/" + cid, self.tok)[1]["user_state"]["played"])
        self.srv.lib.add_titles([{"name": "A Late Arrival", "library": "Movies"}])
        self.addCleanup(self.srv.lib.remove_titles, ["A Late Arrival"])
        silonative.titles_changed(self.srv, [i for i, v in self.srv.lib.items.items() if v["Name"] == "A Late Arrival"], [])
        ev = ws.until(lambda f: f.get("type") == "event" and f["channel"] == "catalog")
        self.assertEqual(("catalog.item.changed", "added"), (ev["event"], ev["data"]["change"]))

    def test_the_socket_closes_at_its_lifetime_on_sign_out_and_without_a_subscribe(self):
        self.modes(native_ws_lifetime=1)
        ws = self.open("?channels=user_state")
        self.assertEqual({"close": 4003, "reason": "lifetime_ended"}, ws.until(lambda f: "close" in f))
        self.srv.silo["native_ws_lifetime"] = 300
        pair = self.login()
        t = self.call("/api/v2/events/ws-ticket", "POST", token=pair["access_token"], headers=MAIN)[1]["ticket"]
        ws = Ws(self, t, "?channels=user_state")
        self.addCleanup(ws.close)
        ws.frame()
        self.call("/api/v2/auth/logout", "POST", token=pair["access_token"])
        self.assertEqual({"close": 4002, "reason": "credential_invalid"}, ws.until(lambda f: "close" in f))
        old = silonative_events.GRACE
        silonative_events.GRACE = 0.5
        self.addCleanup(setattr, silonative_events, "GRACE", old)
        ws = self.open()
        err = ws.until(lambda f: f.get("type") == "error")
        self.assertEqual("bad_request", err["code"])
        self.assertEqual(1008, ws.until(lambda f: "close" in f)["close"])


# ------------------------------------------------------------------------------------------------ the zero-Jellyfin counter

class ReviewFixTests(Native):
    """S8's review (2026-12-01): request bodies' closed schemas, what counts as playback activity, the PIN gaps, problem bodies on the
    1.10 routes, the counter on arrival with its handoff kind, case-sensitive paths and keys, and the stop's own sample."""

    def setUp(self):
        self.tok = self.token()
        self.item, self.cid = self.fresh(80)
        self.fid = self.srv.silo_source_id(self.item["Id"])

    def start(self, **extra):
        status, d, _ = self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.fid, **extra), token=self.tok, headers=MAIN)
        self.assertEqual(201, status, d)
        return d

    def post(self, path, body, method="POST"):
        return self.call(path, method, body, token=self.tok, headers=MAIN)

    def unknown_at(self, answer, location):
        body = self.problem(answer, 422, "validation_failed")
        self.assertEqual((location, "unknown_field"), (body["errors"][0]["location"], body["errors"][0]["code"]))

    def test_a_field_outside_a_bodys_schema_is_422_at_that_field(self):
        inst = silonative_play.installation_id(self.srv)
        self.unknown_at(self.post("/api/v2/playback/start", start_body(self.srv, "prof-main", self.fid, position_ticks=0)), "body.position_ticks")
        sid = self.start()["session_id"]
        self.unknown_at(self.post("/api/v2/playback/%s/progress" % sid, {"installation_id": inst, "sequence": 1, "position": 1,
                                                                           "is_paused": False, "PositionTicks": 10}), "body.PositionTicks")
        self.unknown_at(self.post("/api/v2/playback/%s/replan" % sid, {"installation_id": inst, "play_session_id": sid}), "body.play_session_id")
        self.unknown_at(self.post("/api/v2/playback/" + sid, {"installation_id": inst, "stop_id": str(uuid.uuid4()), "failed": False}, "DELETE"),
                        "body.failed")
        row = {"media_item_id": self.cid, "position_ms": 1, "duration_ms": 2, "position_ticks": 3}
        self.unknown_at(self.post("/api/v2/sync/progress", {"items": [row]}), "body.items[0].position_ticks")
        self.unknown_at(self.post("/api/v2/sync/progress", {"items": [], "UserId": "x"}), "body.UserId")
        self.unknown_at(self.post("/api/v2/home/dismissals/next_up/" + self.cid, {"series_id": "s", "ItemId": "x"}, "PUT"), "body.ItemId")
        self.assertEqual("applied", self.post("/api/v2/playback/%s/progress" % sid, {"installation_id": inst, "sequence": 1, "position": 1,
                                                                                    "is_paused": False})[1]["outcome"])

    def test_only_accepted_progress_keeps_a_session_alive(self):
        self.modes(native_idle_timeout=1)
        inst = silonative_play.installation_id(self.srv)
        sid = self.start()["session_id"]

        def sample(seq, pos):
            return self.post("/api/v2/playback/%s/progress" % sid, {"installation_id": inst, "sequence": seq, "position": pos, "is_paused": False})
        self.assertEqual("applied", sample(5, 10)[1]["outcome"])
        time.sleep(0.6)
        self.assertEqual("stale_sample", sample(4, 9)[1]["outcome"])   # refused: no activity
        self.problem(sample(5, 11), 409, "progress_conflict")         # refused: no activity
        time.sleep(0.6)
        self.problem(sample(6, 12), 404, "not_found")   # 1.2 s since the last accepted sample: the session ended

    def test_the_pin_gaps_libraries_the_handoff_and_deny(self):
        self.modes(native_profiles="pin")
        locked = {"X-Profile-Id": "prof-locked"}
        self.problem(self.call("/api/v2/user/libraries", token=self.tok, headers=locked), 403, "profile_verification_required")
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=self.tok)[1]["profile_token"]
        self.assertEqual(200, self.call("/api/v2/user/libraries", token=self.tok, headers=dict(locked, **{"X-Profile-Token": proof}))[0])
        self.assertEqual(200, self.call("/api/v2/user/libraries", token=self.tok)[0])   # the profile stays optional there
        qc = self.call("/QuickConnect/Initiate", "POST", host="127.0.0.1")[1]
        self.problem(self.call("/api/v2/auth/device/approve-handoff", "POST", {"code": qc["Code"]}, token=self.tok,
                               headers=dict(locked, **{"X-Profile-Token": "pt-made-up"})), 403, "profile_verification_required")
        self.assertEqual(200, self.call("/api/v2/auth/device/approve-handoff", "POST", {"code": qc["Code"]}, token=self.tok,
                                        headers=dict(locked, **{"X-Profile-Token": proof}))[0])
        start = self.call("/api/v2/auth/device/start", "POST", {})[1]
        self.problem(self.call("/api/v2/auth/device/deny", "POST", {"code": start["user_code"]}), 401, "authentication_required")
        self.problem(self.call("/api/v2/auth/device/deny", "POST", {"code": "0000-0000"}, token=self.tok), 404, "not_found")
        self.assertEqual({"status": "denied"}, self.call("/api/v2/auth/device/deny", "POST", {"code": start["user_code"]}, token=self.tok)[1])
        self.assertEqual("denied", self.call("/api/v2/auth/device/poll", "POST", {"device_code": start["device_code"]})[1]["status"])

    def test_the_1_10_routes_refuse_with_problem_bodies(self):
        self.modes(native_recs="off")
        self.problem(self.get("/api/v2/recommendations/for-you/rows?limit=5", self.tok), 404, "not_found")
        self.srv.silo["native_recs"] = "on"
        self.problem(self.get("/api/v2/recommendations/for-you/rows?limit=99", self.tok), 422, "validation_failed")
        self.problem(self.call("/api/v2/recommendations/for-you/rows", "POST", {}, token=self.tok, headers=MAIN), 405, "method_not_allowed")
        self.problem(self.call("/api/v2/not-interested/episode-tmdb-1-1-1", "PUT", token=self.tok, headers=MAIN), 422, "validation_failed")
        self.problem(self.call("/api/v2/not-interested/" + self.cid, token=self.tok, headers=MAIN), 404, "not_found")
        self.modes(native_not_interested="disabled")
        self.problem(self.get("/api/v2/not-interested?limit=5", self.tok), 403, "permission_denied")
        self.problem(self.get("/api/v2/markers/files/nope", self.tok), 404, "not_found")
        self.problem(self.call("/api/v2/markers/files/" + self.fid, "PUT", {"intro": {"start_seconds": 1, "end_seconds": 9}}, token=self.tok,
                               headers=MAIN), 403, "permission_denied")
        self.modes(native_role="admin")
        self.problem(self.call("/api/v2/markers/files/" + self.fid, "PUT", {"opening": None}, token=self.tok, headers=MAIN), 422, "validation_failed")

    def test_paths_and_query_keys_are_case_sensitive(self):
        self.problem(self.call("/API/V2/system/info"), 404, "not_found")
        self.problem(self.call("/api/v2/System/Info", token=self.tok), 404, "not_found")
        body = self.problem(self.get("/api/v2/catalog?type=video&Limit=5", self.tok), 422, "validation_failed")
        self.assertEqual(("query.Limit", "unknown_parameter"), (body["errors"][0]["location"], body["errors"][0]["code"]))
        self.problem(self.get("/api/v2/recommendations/similar/%s?Limit=5" % self.cid, self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/catalog/items/%s/box-set?Library_Id=1" % self.cid, self.tok), 422, "validation_failed")
        self.problem(self.call("/api/v2/user/libraries?Include_Hidden=true", token=self.tok), 422, "validation_failed")
        self.assertEqual(200, self.get("/api/v2/catalog?type=video&limit=5", self.tok)[0])
        log = open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8").read()
        status, d, _ = self.call("/api/v2/playback/start", "POST", start_body(self.srv, "prof-main", self.fid), token=self.tok, headers=MAIN)
        url = d["playback_plan"]["stream"]["url"]
        self.call(url.replace("?st=", "?ST="), raw=True)   # a credential in another case is still redacted in the log
        log = open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8").read()
        self.assertNotIn(urllib.parse.unquote(url.split("st=")[1]), log)

    def test_the_stop_report_carries_the_stops_own_sample(self):
        inst = silonative_play.installation_id(self.srv)
        sid = self.start()["session_id"]
        self.post("/api/v2/playback/%s/progress" % sid, {"installation_id": inst, "sequence": 1, "position": 40, "is_paused": False})
        self.post("/api/v2/playback/" + sid, {"installation_id": inst, "stop_id": str(uuid.uuid4()), "sequence": 2, "position": 47.5}, "DELETE")
        bare = self.start()["session_id"]
        self.post("/api/v2/playback/%s/progress" % bare, {"installation_id": inst, "sequence": 1, "position": 40, "is_paused": False})
        self.post("/api/v2/playback/" + bare, {"installation_id": inst, "stop_id": str(uuid.uuid4())}, "DELETE")
        stops = {r["play_session"]: r for r in self.srv.summary()["reports"] if r["kind"] == "NativeStop"}
        self.assertEqual({"sequence": 2, "position": 475000000}, stops[sid]["sample"])
        self.assertIsNone(stops[bare]["sample"])
        self.assertEqual(400000000, stops[bare]["position"])   # the receipt still names the last accepted progress


class WatchlistTests(Native):
    """1.12 (Silo extras, B6): the watchlist's routes (silonative_watchlist), as the OpenAPI names them."""

    def setUp(self):
        self.tok = self.token()

    def put(self, path, method="PUT", headers=MAIN):
        return self.call(path, method, token=self.tok, headers=headers)

    def listed(self, query="", headers=MAIN):
        status, body, _ = self.get("/api/v2/watchlist?limit=200" + query, self.tok, headers)
        self.assertEqual(200, status, body)
        return [c["content_id"] for c in body["items"]], body

    def on(self, cid):
        self.addCleanup(self.call, "/api/v2/watchlist/" + cid, "DELETE", None, self.tok, MAIN)
        self.assertEqual(204, self.put("/api/v2/watchlist/" + cid)[0])

    def tmdb_of(self, n, kind="movie"):
        for k in range(n, n + 40):
            item, cid = self.film(k, kind)
            if "~" not in cid:
                return item, cid, int(cid.rsplit("-", 1)[1])
        self.fail("no title with a plain TMDb id")

    def test_library_titles_newest_first_their_cards_marked_and_writes_repeatable(self):
        _, a = self.fresh(90)
        _, b = self.fresh(91)
        self.on(a)
        time.sleep(0.01)
        self.on(b)
        ids, body = self.listed()
        self.assertEqual([b, a], [i for i in ids if i in (a, b)])   # newest entry first
        self.assertEqual({"items", "page"}, set(body))
        self.assertTrue(all(c["user_state"]["in_watchlist"] for c in body["items"]))
        self.assertTrue(self.get("/api/v2/catalog/items/" + a, self.tok)[1]["user_state"]["in_watchlist"])
        self.assertIn(a, [c["content_id"] for c in self.get("/api/v2/catalog?source=watchlist&type=video&limit=200", self.tok)[1]["items"]])
        self.assertEqual(204, self.put("/api/v2/watchlist/" + a)[0])   # already there: succeeds
        self.assertEqual(a, self.get("/api/v2/watchlist/" + a, self.tok)[1]["item_id"])
        self.assertEqual(True, self.get("/api/v2/watchlist/%s/membership" % a, self.tok)[1]["is_member"])
        self.assertEqual(204, self.put("/api/v2/watchlist/" + a, "DELETE")[0])
        self.assertEqual(204, self.put("/api/v2/watchlist/" + a, "DELETE")[0])   # not there: succeeds
        self.assertNotIn(a, self.listed()[0])
        self.assertFalse(self.get("/api/v2/catalog/items/" + a, self.tok)[1]["user_state"]["in_watchlist"])
        self.problem(self.get("/api/v2/watchlist/" + a, self.tok), 404, "not_found")
        self.assertEqual({"item_id": a, "is_member": False}, self.get("/api/v2/watchlist/%s/membership" % a, self.tok)[1])

    def test_paging_limits_kinds_and_unknown_parameters(self):
        cids = [self.fresh(100 + k)[1] for k in range(5)]
        for cid in cids:
            self.on(cid)
        status, first, _ = self.get("/api/v2/watchlist?limit=2", self.tok)
        self.assertEqual((200, 2, True), (status, len(first["items"]), first["page"]["has_more"]))
        second = self.get("/api/v2/watchlist?limit=2&cursor=" + urllib.parse.quote(first["page"]["next_cursor"]), self.tok)[1]
        self.assertEqual(2, len(second["items"]))
        self.assertFalse({c["content_id"] for c in first["items"]} & {c["content_id"] for c in second["items"]})
        self.problem(self.get("/api/v2/watchlist?limit=201", self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/watchlist?offset=2", self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/watchlist/titles?image_size=small", self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/watchlist?limit=2&cursor=bogus", self.tok), 400, "invalid_cursor")
        self.assertEqual(200, self.get("/api/v2/watchlist?limit=2&image_size=medium&backdrop_width=780", self.tok)[0])
        _, ecid = self.episode(2, 0)
        self.problem(self.put("/api/v2/watchlist/" + ecid), 422, "validation_failed")
        self.problem(self.put("/api/v2/watchlist/movie-tmdb-1"), 404, "not_found")

    def test_a_show_watched_to_the_end_is_left_out_of_the_list_but_stays_on_it(self):
        show, cid = self.fresh(3, "series")
        self.on(cid)
        self.assertIn(cid, self.listed()[0])
        self.assertEqual(204, self.call("/api/v2/watched/" + cid, "POST", token=self.tok, headers=MAIN)[0])
        self.addCleanup(self.call, "/api/v2/watched/" + cid, "DELETE", None, self.tok, MAIN)
        self.assertNotIn(cid, self.listed()[0])
        self.assertTrue(self.get("/api/v2/watchlist/%s/membership" % cid, self.tok)[1]["is_member"])

    def test_titles_by_tmdb_id_kept_apart_and_one_the_library_has_goes_to_its_watchlist(self):
        outside = 9_500_000 + 7
        self.addCleanup(self.call, "/api/v2/watchlist/titles/movie/%d" % outside, "DELETE", None, self.tok, MAIN)
        status, entry, _ = self.put("/api/v2/watchlist/titles/movie/%d" % outside)
        self.assertEqual(200, status, entry)
        self.assertEqual(("movie", outside), (entry["media_type"], entry["tmdb_id"]))
        self.assertNotIn("item_id", entry)
        self.assertTrue({"media_type", "tmdb_id", "added_at", "request"} <= set(entry))
        titles = self.get("/api/v2/watchlist/titles?limit=50", self.tok)[1]["items"]
        mine = next(t for t in titles if t["tmdb_id"] == outside)
        self.assertEqual(("Elsewhere 7", 2008, "active", "movie"), (mine["title"], mine["year"], mine["status"], mine["media_type"]))
        self.assertEqual({"requestable", "following", "requested_by_viewer"}, set(mine["request"]))
        film, cid, tmdb = self.tmdb_of(110)
        self.addCleanup(self.call, "/api/v2/watchlist/" + cid, "DELETE", None, self.tok, MAIN)
        status, entry, _ = self.put("/api/v2/watchlist/titles/movie/%d" % tmdb)
        self.assertEqual((200, cid), (status, entry.get("item_id")))
        self.assertIn(cid, self.listed()[0])
        self.assertNotIn(tmdb, [t["tmdb_id"] for t in self.get("/api/v2/watchlist/titles", self.tok)[1]["items"]])
        self.assertEqual(204, self.put("/api/v2/watchlist/titles/movie/%d" % tmdb, "DELETE")[0])   # from the library's watchlist too
        self.assertNotIn(cid, self.listed()[0])
        self.assertEqual(204, self.put("/api/v2/watchlist/titles/movie/%d" % outside, "DELETE")[0])
        self.assertNotIn(outside, [t["tmdb_id"] for t in self.get("/api/v2/watchlist/titles", self.tok)[1]["items"]])
        self.problem(self.put("/api/v2/watchlist/titles/tv/5"), 422, "validation_failed")
        self.problem(self.put("/api/v2/watchlist/titles/movie/0"), 422, "validation_failed")

    def test_another_profiles_watchlist_is_its_own_and_a_refusal_is_a_503(self):
        self.modes(native_profiles="pin")
        _, cid = self.fresh(120)
        self.on(cid)
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=self.tok)[1]["profile_token"]
        kid = {"X-Profile-Id": "prof-locked", "X-Profile-Token": proof}
        self.assertNotIn(cid, self.listed(headers=kid)[0])
        self.assertFalse(self.get("/api/v2/catalog/items/" + cid, self.tok, kid)[1]["user_state"]["in_watchlist"])
        self.modes(native_watchlist_refuse=1)
        _, other = self.fresh(121)
        self.problem(self.put("/api/v2/watchlist/" + other), 503, "service_unavailable")
        self.assertNotIn(other, self.listed()[0])
        self.assertEqual(204, self.put("/api/v2/watchlist/" + other, "DELETE")[0])   # the refusal was the one

    def test_request_status_says_whether_titles_are_kept_and_with_requests_off_or_blocked_they_are_refused(self):
        required = {"requests_enabled", "rating_restrictions_enforced", "follow_supported", "season_requests_supported", "missing_seasons_requestable",
                    "download_progress_supported", "watchlist_titles_supported", "watchlist_requests", "discover_rows_supported",
                    "remove_failed_supported", "revision", "state", "allowed"}
        status, body, _ = self.get("/api/v2/requests/status", self.tok)
        self.assertEqual(200, status, body)
        self.assertTrue(required <= set(body))
        self.assertEqual((True, False, "available"), (body["watchlist_titles_supported"], body["watchlist_requests"], body["state"]))
        self.problem(self.get("/api/v2/requests/status?x=1", self.tok), 422, "validation_failed")
        outside = 9_500_000 + 11
        self.addCleanup(self.call, "/api/v2/watchlist/titles/movie/%d" % outside, "DELETE", None, self.tok, MAIN)
        self.modes(native_requests="watchlist")   # an add requests it too
        self.assertTrue(self.get("/api/v2/requests/status", self.tok)[1]["watchlist_requests"])
        self.assertTrue(self.put("/api/v2/watchlist/titles/movie/%d" % outside)[1]["request"]["requested_by_viewer"])
        self.modes(native_requests="off")   # as the QA server: requests disabled
        body = self.get("/api/v2/requests/status", self.tok)[1]
        self.assertEqual((False, False, "disabled"), (body["watchlist_titles_supported"], body["requests_enabled"], body["state"]))
        self.problem(self.get("/api/v2/watchlist/titles", self.tok), 409, "capability_disabled")
        self.problem(self.put("/api/v2/watchlist/titles/movie/%d" % outside), 409, "capability_disabled")
        self.problem(self.put("/api/v2/watchlist/titles/movie/%d" % outside, "DELETE"), 409, "capability_disabled")
        self.assertEqual(200, self.get("/api/v2/watchlist", self.tok)[0])   # the library's watchlist is still there
        self.modes(native_requests="blocked")
        body = self.get("/api/v2/requests/status", self.tok)[1]
        self.assertEqual((False, False), (body["watchlist_titles_supported"], body["allowed"]))
        self.problem(self.get("/api/v2/watchlist/titles", self.tok), 403, "forbidden")
        self.modes(native_requests="on")
        self.assertIn(outside, [t["tmdb_id"] for t in self.get("/api/v2/watchlist/titles", self.tok)[1]["items"]])   # the entry was kept

    def test_the_watchlist_settings_are_set_by_a_gate_run_and_checked(self):
        # 1.12.2: native_requests, native_request_state and native_watchlist_refuse were read but never declared, so POST /__harness/silo
        # and FAKESERVER_SILO refused them as unknown settings: only these tests could set them, never a gate run
        names = ("native_requests", "native_request_state", "native_watchlist_refuse")
        self.assertEqual(("on", "pending", 0), tuple(server.SILO_DEFAULTS[k] for k in names))
        self.addCleanup(self.call, "/__harness/silo", "POST", dict(zip(names, ("on", "pending", 0))), None, None, "127.0.0.1")
        status, modes, _ = self.call("/__harness/silo", "POST", {"native_requests": "off", "native_request_state": "approved",
                                                                 "native_watchlist_refuse": 2}, host="127.0.0.1")
        self.assertEqual(200, status, modes)
        self.assertEqual(("off", "approved", 2), tuple(modes[k] for k in names))
        self.assertEqual("disabled", self.get("/api/v2/requests/status", self.tok)[1]["state"])
        _, cid = self.fresh(140)
        self.addCleanup(self.call, "/api/v2/watchlist/" + cid, "DELETE", None, self.tok, MAIN)
        self.problem(self.put("/api/v2/watchlist/" + cid), 503, "service_unavailable")
        self.problem(self.put("/api/v2/watchlist/" + cid), 503, "service_unavailable")
        self.assertEqual(204, self.put("/api/v2/watchlist/" + cid)[0])   # the two refusals were the ones asked
        for bad in ({"native_requests": "maybe"}, {"native_request_state": "done"}, {"native_watchlist_refuse": -1},
                    {"native_watchlist_refuse": "2"}, {"native_watchlist_refuse": True}):
            status, why, _ = self.call("/__harness/silo", "POST", bad, host="127.0.0.1")
            self.assertEqual(400, status, bad)
            self.assertIn(list(bad)[0], why["error"])
        self.assertEqual("off", self.call("/__harness/silo", host="127.0.0.1")[1]["native_requests"])   # a refused setting changed nothing

    def test_the_watchlist_settings_are_taken_from_a_runs_start_and_checked(self):
        old = os.environ.get("FAKESERVER_SILO")
        self.addCleanup(lambda: os.environ.__setitem__("FAKESERVER_SILO", old) if old is not None else os.environ.pop("FAKESERVER_SILO", None))
        out = os.path.join(self.tmp, "start-%s" % uuid.uuid4().hex[:6])
        os.environ["FAKESERVER_SILO"] = json.dumps({"native_requests": "blocked", "native_watchlist_refuse": 1})
        srv = server.Server(out, self.srv.media, CREDS, profile=server.PROFILE_SILO_NATIVE)
        try:
            self.assertEqual(("blocked", "pending", 1), (srv.silo["native_requests"], srv.silo["native_request_state"], srv.silo["native_watchlist_refuse"]))
        finally:
            srv.httpd.server_close()
            srv.log_file.close()
        os.environ["FAKESERVER_SILO"] = json.dumps({"native_request_state": "lost"})
        with self.assertRaises(ValueError):
            server.Server(out + "-bad", self.srv.media, CREDS, profile=server.PROFILE_SILO_NATIVE)

    def test_a_title_added_with_requests_on_carries_the_profiles_own_request_pending_until_it_goes_on(self):
        outside = 9_500_000 + 12
        self.addCleanup(self.call, "/api/v2/watchlist/titles/movie/%d" % outside, "DELETE", None, self.tok, MAIN)
        self.modes(native_requests="watchlist")
        request = self.put("/api/v2/watchlist/titles/movie/%d" % outside)[1]["request"]
        self.assertEqual((True, "pending", "req-%d" % outside), (request["requested_by_viewer"], request["state"], request["request_id"]))
        listed = lambda: next(t for t in self.get("/api/v2/watchlist/titles", self.tok)[1]["items"] if t["tmdb_id"] == outside)["request"]
        self.assertEqual("pending", listed()["state"])
        self.modes(native_request_state="approved")
        self.assertEqual("approved", listed()["state"])
        self.modes(native_requests="on")   # a title added without requests carries none
        plain = 9_500_000 + 13
        self.addCleanup(self.call, "/api/v2/watchlist/titles/movie/%d" % plain, "DELETE", None, self.tok, MAIN)
        self.assertEqual(False, self.put("/api/v2/watchlist/titles/movie/%d" % plain)[1]["request"]["requested_by_viewer"])
        self.assertEqual(204, self.put("/api/v2/watchlist/titles/movie/%d" % outside, "DELETE")[0])   # withdrawn with the entry
        self.assertNotIn(outside, [t["tmdb_id"] for t in self.get("/api/v2/watchlist/titles", self.tok)[1]["items"]])


class AgeLimitTests(Native):
    """1.12 (B6, age limits): native_profiles "kids" (a PG profile), the ceiling Silo applies to every list and page by the request's
    X-Profile-Id, the watchlist's seed (native_watchlist_seed) and a profiles read that fails (native_profiles_refuse)."""
    KIDS = {"X-Profile-Id": "prof-kids"}
    ALLOWED = {"G", "TV-Y", "TV-G", "TV-Y7", "TV-Y7-FV", "PG", "TV-PG"}

    @classmethod
    def setUpClass(cls):
        super().setUpClass()
        cls.srv.silo.update(native_profiles="kids", native_watchlist_seed=2)

    def setUp(self):
        self.tok = self.token()

    def every(self, path, headers):
        out, cursor = [], ""
        while True:
            status, body, _ = self.get(path + ("&cursor=" + urllib.parse.quote(cursor) if cursor else ""), self.tok, headers)
            self.assertEqual(200, status, body)
            out += body["items"]
            if not body["page"].get("has_more"):
                return out
            cursor = body["page"]["next_cursor"]

    def test_the_kids_profile_is_listed_with_its_ceiling_and_every_list_and_page_hides_what_is_above_it(self):
        kids = next(p for p in self.call("/api/v2/profiles", token=self.tok)[1]["items"] if p["id"] == "prof-kids")
        self.assertEqual(("Kids", "PG", True, False, False), (kids["name"], kids["max_content_rating"], kids["is_child"], kids["has_pin"], kids["is_primary"]))
        mains = self.every("/api/v2/catalog?type=movie&limit=200", MAIN)
        theirs = self.every("/api/v2/catalog?type=movie&limit=200", self.KIDS)
        self.assertTrue(theirs and all(c["content_rating"] in self.ALLOWED for c in theirs))
        over = [c for c in mains if c["content_rating"] not in self.ALLOWED]
        self.assertTrue(over)   # the primary profile has no ceiling: it sees them all
        self.assertEqual({c["content_id"] for c in mains if c["content_rating"] in self.ALLOWED}, {c["content_id"] for c in theirs})
        hidden = over[0]["content_id"]
        self.problem(self.get("/api/v2/catalog/items/" + hidden, self.tok, self.KIDS), 404, "not_found")
        self.assertEqual(200, self.get("/api/v2/catalog/items/" + hidden, self.tok)[0])
        self.assertNotIn(hidden, [c["content_id"] for c in self.every("/api/v2/catalog?type=movie&limit=200&q=" + urllib.parse.quote(over[0]["title"]), self.KIDS)])
        home = self.get("/api/v2/home/sections?item_limit=50", self.tok, self.KIDS)[1]
        cards = [c for sec in home["sections"] for c in sec["items"]]
        self.assertTrue(cards and all(c["content_rating"] in self.ALLOWED for c in cards))
        shows = self.every("/api/v2/catalog?type=series&limit=200", self.KIDS)
        self.assertTrue(shows and all(c["content_rating"] in self.ALLOWED for c in shows))

    def test_the_seeded_watchlist_shows_each_profile_only_what_its_ceiling_allows(self):
        mains = [c["content_id"] for c in self.every("/api/v2/watchlist?limit=200", MAIN)]
        theirs = self.every("/api/v2/watchlist?limit=200", self.KIDS)
        seeded = self.call("/__harness/silo-native", host="127.0.0.1")[1]["watchlist_seeded"]
        self.assertEqual([False, True, False, True], [t["over_pg"] for t in seeded])   # in turn, newest first
        self.assertEqual([t["content_id"] for t in seeded], mains)
        self.assertEqual([t["content_id"] for t in seeded if not t["over_pg"]], [c["content_id"] for c in theirs])
        self.assertTrue(all(c["content_rating"] in self.ALLOWED and c["user_state"]["in_watchlist"] for c in theirs))
        hidden = next(t["content_id"] for t in seeded if t["over_pg"])
        self.problem(self.get("/api/v2/watchlist/" + hidden, self.tok, self.KIDS), 404, "not_found")
        self.problem(self.call("/api/v2/watchlist/" + hidden, "PUT", token=self.tok, headers=self.KIDS), 404, "not_found")
        self.assertEqual(hidden, self.get("/api/v2/watchlist/" + hidden, self.tok)[1]["item_id"])   # the primary's own entry
        spare = self.call("/__harness/silo-native", host="127.0.0.1")[1]["watchlist_spare"]   # a film a run puts on in Silo's own app
        self.assertIn(spare["rating"], self.ALLOWED)
        self.assertNotIn(spare["content_id"], mains)
        self.addCleanup(self.call, "/__harness/silo-native", "POST", {"mark": {"content_id": spare["content_id"], "watchlist": False, "profile": "prof-kids"}},
                        host="127.0.0.1")
        self.call("/__harness/silo-native", "POST", {"mark": {"content_id": spare["content_id"], "watchlist": True, "profile": "prof-kids"}}, host="127.0.0.1")
        self.assertEqual(spare["content_id"], self.every("/api/v2/watchlist?limit=200", self.KIDS)[0]["content_id"])   # newest first

    def test_a_profiles_read_can_be_refused_and_is_counted(self):
        before = self.call("/__harness/silo-native", host="127.0.0.1")[1]["profiles_refused"]
        self.modes(native_profiles_refuse=503)
        self.problem(self.call("/api/v2/profiles", token=self.tok), 503, "dependency_unavailable")
        self.assertEqual(before + 1, self.call("/__harness/silo-native", host="127.0.0.1")[1]["profiles_refused"])
        self.assertEqual(200, self.get("/api/v2/watchlist?limit=5", self.tok, self.KIDS)[0])   # the rest is answered
        self.modes(native_profiles_refuse=0)
        self.assertEqual(200, self.call("/api/v2/profiles", token=self.tok)[0])

    def test_the_new_modes_are_settable_by_a_run(self):
        self.assertTrue({"native_profiles_refuse", "native_watchlist_seed"} <= set(server.SILO_DEFAULTS))
        self.assertEqual((0, 0), (server.SILO_DEFAULTS["native_profiles_refuse"], server.SILO_DEFAULTS["native_watchlist_seed"]))


class CompatCounterTests(Native):
    def test_native_requests_count_nothing_and_every_layer_request_and_probe_is_counted(self):
        began = time.time()
        self.call("/__harness/silo-compat", "POST", {"reset": True}, host="127.0.0.1")
        token = self.token()
        self.get("/api/v2/catalog?type=video&limit=5", token)
        self.call("/", raw=True)   # Silo's web app
        self.call("/__harness/fixture", host="127.0.0.1")
        self.assertEqual((0, 0), tuple(self.call("/__harness/silo-compat", host="127.0.0.1")[1][k] for k in ("layer", "probe")))
        self.call("/System/Info/Public", host="127.0.0.1")
        self.call("/Users/%s/Items" % ("0" * 32), host="127.0.0.1")
        self.call("/System/Info/Public", raw=True)   # a Jellyfin path asked of Silo's own address
        summary = self.call("/__harness/silo-compat", host="127.0.0.1")[1]
        self.assertEqual((2, 1), (summary["layer"], summary["probe"]))
        self.assertEqual(["GET /System/Info/Public", "GET /Users/{id}/Items", "GET /System/Info/Public"], ["%s %s" % (c["method"], c["path"]) for c in summary["first"]])
        self.assertEqual(["layer", "layer", "probe"], [c["kind"] for c in summary["first"]])
        log = [json.loads(line) for line in open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8")]
        self.assertEqual(3, sum(1 for e in log if e.get("compat") and e["t"] >= began))
        self.assertEqual("prof-main", next(e for e in log if e["path"] == "/api/v2/catalog")["profile"])   # a native read's acting profile
        self.assertEqual(2, self.srv.summary()["silo_compat"]["layer"])
        self.call("/__harness/silo-compat", "POST", {"reset": True}, host="127.0.0.1")
        self.assertEqual(0, self.call("/__harness/silo-compat", host="127.0.0.1")[1]["layer"])

    def test_a_request_counts_when_it_arrives_and_handoff_calls_are_their_own_kind(self):
        self.call("/__harness/silo-compat", "POST", {"reset": True}, host="127.0.0.1")
        self.call("/__harness/latency", "POST", {"rules": [["^/System/Endpoint$", 1500]]}, host="127.0.0.1")
        self.addCleanup(self.call, "/__harness/latency", "POST", {"rules": []}, None, None, "127.0.0.1")
        held = threading.Thread(target=self.call, args=("/System/Endpoint",), kwargs={"host": "127.0.0.1"})
        held.start()
        time.sleep(0.5)
        during = self.call("/__harness/silo-compat", host="127.0.0.1")[1]
        self.assertEqual((1, None), (during["layer"], during["first"][0]["status"]))   # counted while still unanswered
        held.join()
        self.assertEqual(401, self.call("/__harness/silo-compat", host="127.0.0.1")[1]["first"][0]["status"])   # filled in when answered
        token = self.token()
        mark = time.time()
        self.call("/api/v2/compat/connect-info", token=token)
        qc = self.call("/QuickConnect/Initiate", "POST", host="127.0.0.1")[1]
        self.call("/api/v2/auth/device/approve-handoff", "POST", {"code": qc["Code"]}, token=token, headers=MAIN)
        self.call("/API/V2/system/info")   # a mis-cased native call: 404, not a Jellyfin probe
        summary = self.call("/__harness/silo-compat?since=%.3f" % mark, host="127.0.0.1")[1]
        self.assertEqual((2, 2, 0), (summary["handoff"], summary["layer"], summary["probe"]))
        self.assertEqual({"t": round(mark, 3), "layer": 1, "probe": 0, "handoff": 2}, {k: summary["since"][k] for k in ("t", "layer", "probe", "handoff")})
        log = [json.loads(line) for line in open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8")]
        handoff = [e for e in log if e.get("compat") == "handoff"]
        self.assertEqual(2, len(handoff))
        self.assertTrue(all(e["arrived"] <= e["t"] for e in handoff))
        self.assertEqual(400, self.call("/__harness/silo-compat?since=soon", host="127.0.0.1")[0])

    def test_the_silo_profile_alone_has_no_counter(self):
        tmp = tempfile.mkdtemp(prefix="ffh-native111-silo-")
        self.addCleanup(shutil.rmtree, tmp, True)
        srv = server.Server(os.path.join(tmp, "out"), make_media(os.path.join(tmp, "media")), CREDS, profile=server.PROFILE_SILO)
        self.addCleanup(srv.log_file.close)
        self.addCleanup(srv.httpd.server_close)
        self.assertNotIn("silo_compat", srv.summary())


# ------------------------------------------------------------------------------------------------ Nixie 1.12 (silo, B7): Seasonal Picks

class SeasonalPicksTests(Native):
    def setUp(self):
        self.tok = self.token()

    def row(self):
        return self.get("/api/v2/home/sections/%s/items?image_size=small" % silonative_seasonal.SECTION_SEASONAL, self.tok)[1]

    def test_the_holidays_the_rows_and_the_row_in_season(self):
        themes = self.get("/api/v2/sections/seasonal-themes", self.tok)[1]
        self.assertEqual(12, themes["max_custom_holidays"])
        by_key = {t["key"]: t for t in themes["themes"]}
        self.assertEqual(("12-01", "12-31", "Christmas Favorites"), (by_key["christmas"]["start"], by_key["christmas"]["end"], by_key["christmas"]["vibes"][0]["title"]))
        self.assertNotIn("start", by_key["easter"])   # a holiday that moves has no window
        rows = self.get("/api/v2/profile/sections/settings", self.tok)[1]["items"]
        self.assertEqual([silonative_seasonal.SECTION_SEASONAL], [r["id"] for r in rows if r["section_type"] == "seasonal_themed"])
        self.modes(native_seasonal="christmas")
        row = self.row()
        self.assertEqual(("seasonal_themed", "Christmas Favorites", "home.section.seasonal.christmas.favorites"), (row["section_type"], row["title"], row["title_key"]))
        self.assertTrue(row["items"])
        self.assertTrue(all(c["type"] in ("movie", "series") and c["content_id"] for c in row["items"]))
        self.assertEqual(row["items"], self.row()["items"])   # the same picks each read
        self.assertEqual(3, len(self.get("/api/v2/home/sections/%s/items?item_limit=3" % silonative_seasonal.SECTION_SEASONAL, self.tok)[1]["items"]))

    def test_out_of_season_an_admins_title_and_no_holidays_route(self):
        self.modes(native_seasonal="none")
        row = self.row()
        self.assertEqual(([], "Seasonal Picks", "home.section.seasonalPicks"), (row["items"], row["title"], row["title_key"]))   # the QA server's
        self.srv.silo["native_seasonal"] = "untitled:halloween"
        row = self.row()
        self.assertEqual(("Holiday Picks", False), (row["title"], "title_key" in row))
        self.assertTrue(row["items"])
        self.srv.silo["native_seasonal"] = "off"
        self.problem(self.get("/api/v2/sections/seasonal-themes", self.tok), 404, "not_found")

    def test_silos_windows_by_date_with_a_short_holiday_first(self):
        import datetime
        at = lambda m, d: datetime.datetime(2026, m, d, 12, tzinfo=datetime.timezone.utc)   # noqa: E731
        self.assertEqual(("halloween", None), silonative_seasonal.in_season(self.srv, at(10, 31)))
        self.assertEqual(("thanksgiving", None), silonative_seasonal.in_season(self.srv, at(11, 25)))
        self.assertEqual(("christmas", None), silonative_seasonal.in_season(self.srv, at(12, 4)))
        self.assertEqual(("new_year", None), silonative_seasonal.in_season(self.srv, at(12, 31)))   # the short holiday first
        self.assertEqual((None, None), silonative_seasonal.in_season(self.srv, at(11, 10)))

    def test_the_routes_are_profile_scoped_and_take_only_their_keys(self):
        self.problem(self.call("/api/v2/sections/seasonal-themes", token=self.tok, headers={}), 422, "validation_failed")
        self.problem(self.get("/api/v2/sections/seasonal-themes?limit=5", self.tok), 422, "validation_failed")
        self.assertEqual(200, self.get("/api/v2/profile/sections/settings?scope=home", self.tok)[0])


class RatingsTests(Native):
    """Nixie 1.12 (silo, B4): /api/v2/ratings as the QA server answered it (2026-12-04): a film's or a show's 1-10, PUT and DELETE 204,
    GET of one not rated 404, a season's or an episode's 404, the list newest first in pages, each profile its own."""

    def setUp(self):
        self.tok = self.token()
        self.film_item, self.film_cid = self.film(3)
        self.show_item, self.show_cid = self.film(1, "series")
        self.srv.native_ratings.clear()

    def put(self, cid, rating, headers=MAIN):
        return self.call("/api/v2/ratings/" + urllib.parse.quote(cid, safe=""), "PUT", {"rating": rating}, token=self.tok, headers=headers)

    def test_a_rating_is_set_read_replaced_and_cleared(self):
        self.problem(self.get("/api/v2/ratings/" + self.film_cid, self.tok), 404, "not_found")
        self.assertEqual(204, self.put(self.film_cid, 7)[0])
        status, entry, _ = self.get("/api/v2/ratings/" + self.film_cid, self.tok)
        self.assertEqual((200, self.film_cid, 7), (status, entry["item_id"], entry["rating"]))
        self.assertRegex(entry["rated_at"], r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$")
        self.assertEqual(204, self.put(self.film_cid, 9)[0])
        self.assertEqual(9, self.get("/api/v2/ratings/" + self.film_cid, self.tok)[1]["rating"])
        self.assertEqual(204, self.call("/api/v2/ratings/" + self.film_cid, "DELETE", token=self.tok, headers=MAIN)[0])
        self.problem(self.get("/api/v2/ratings/" + self.film_cid, self.tok), 404, "not_found")
        self.assertEqual(204, self.call("/api/v2/ratings/" + self.film_cid, "DELETE", token=self.tok, headers=MAIN)[0])   # not rated: 204 still

    def test_scores_outside_1_to_10_and_other_keys_are_422(self):
        for bad in (0, 11, -1, 7.5, "7", True, None):
            self.problem(self.put(self.film_cid, bad), 422, "validation_failed")
        body = self.problem(self.call("/api/v2/ratings/" + self.film_cid, "PUT", {"rating": 5, "Rating": 5}, token=self.tok, headers=MAIN),
                            422, "validation_failed")
        self.assertEqual("body.Rating", body["errors"][0]["location"])
        self.assertEqual({}, self.srv.native_ratings.get("prof-main", {}))

    def test_a_season_or_an_episode_is_404_and_a_show_is_rated(self):
        ep, ep_cid = self.episode(1, 0)
        self.problem(self.put(ep_cid, 6), 404, "not_found")
        self.problem(self.put("season-tmdb-1-1", 6), 404, "not_found")
        self.problem(self.put("movie-tmdb-does-not-exist", 6), 404, "not_found")
        self.assertEqual(204, self.put(self.show_cid, 8)[0])

    def test_the_list_is_newest_first_in_pages_with_a_checked_limit(self):
        cids = [self.film(n)[1] for n in range(5)]
        for n, cid in enumerate(cids):
            self.assertEqual(204, self.put(cid, n + 1)[0])
        self.put(cids[0], 10)   # rated again: newest
        status, page1, _ = self.get("/api/v2/ratings?limit=2", self.tok)
        self.assertEqual(200, status)
        self.assertEqual([(cids[0], 10), (cids[4], 5)], [(e["item_id"], e["rating"]) for e in page1["items"]])
        self.assertEqual({"item_id", "rating", "rated_at"}, set(page1["items"][0]))
        self.assertTrue(page1["page"]["has_more"])
        seen = [e["item_id"] for e in page1["items"]]
        cursor = page1["page"]["next_cursor"]
        while cursor:
            page = self.get("/api/v2/ratings?limit=2&cursor=" + urllib.parse.quote(cursor), self.tok)[1]
            seen += [e["item_id"] for e in page["items"]]
            cursor = page["page"].get("next_cursor") if page["page"]["has_more"] else None
        self.assertEqual([cids[0], cids[4], cids[3], cids[2], cids[1]], seen)
        for limit in (0, 201, "x"):
            self.problem(self.get("/api/v2/ratings?limit=%s" % limit, self.tok), 422, "validation_failed")
        self.problem(self.get("/api/v2/ratings?Limit=5", self.tok), 422, "validation_failed")
        self.assertEqual(200, self.get("/api/v2/ratings?limit=200", self.tok)[0])

    def test_each_profile_has_its_own_and_one_is_needed(self):
        self.modes(native_profiles="pin")
        self.put(self.film_cid, 9)
        proof = self.call("/api/v2/profiles/prof-locked/verify-pin", "POST", {"pin": "1234"}, token=self.tok)[1]["profile_token"]
        locked = {"X-Profile-Id": "prof-locked", "X-Profile-Token": proof}
        self.assertEqual([], self.get("/api/v2/ratings", self.tok, headers=locked)[1]["items"])
        self.assertEqual(204, self.put(self.film_cid, 2, headers=locked)[0])
        self.assertEqual([(self.film_cid, 9)], [(e["item_id"], e["rating"]) for e in self.get("/api/v2/ratings", self.tok)[1]["items"]])
        self.assertEqual([(self.film_cid, 2)], [(e["item_id"], e["rating"]) for e in self.get("/api/v2/ratings", self.tok, headers=locked)[1]["items"]])
        self.problem(self.get("/api/v2/ratings", self.tok, headers={"X-Profile-Id": "prof-locked"}), 403, "profile_verification_required")
        body = self.problem(self.call("/api/v2/ratings", token=self.tok), 422, "validation_failed")   # no profile: profile_scoped
        self.assertEqual("header.x-profile-id", body["errors"][0]["location"])

    def test_down_is_503_on_every_ratings_route_and_the_log_names_them(self):
        self.modes(native_ratings="down")
        self.problem(self.get("/api/v2/ratings", self.tok), 503, "service_unavailable")
        self.problem(self.put(self.film_cid, 5), 503, "service_unavailable")
        self.srv.silo["native_ratings"] = "on"
        self.assertEqual(204, self.put(self.film_cid, 5)[0])
        with open(os.path.join(self.tmp, "out", "requests.jsonl"), encoding="utf-8") as f:
            log = [json.loads(line) for line in f]
        self.assertIn("native-ratings", {e.get("route") for e in log})


class RealTitlesTests(unittest.TestCase):
    """Nixie 1.14.4: FAKESERVER_REAL_TITLES gives the big shows library real-world title shapes, and the catalog then orders titles as
    Silo's database does (glibc's en_US: punctuation, spaces and case passed over at first), not as the layer's sort names do."""

    def item(self, name, kind="series"):
        return {"Name": name, "kind": kind}

    def test_without_it_the_order_is_the_layers_as_before(self):
        import silonative_items
        with mock.patch.dict(os.environ, {}, clear=False):
            os.environ.pop("FAKESERVER_REAL_TITLES", None)
            self.assertEqual(silonative_items._sort_title(self.item("'Til Death")), silonative_items.title_key(self.item("'Til Death")))

    def test_with_it_punctuation_is_passed_over_as_silos_database_does(self):
        import silonative_items
        names = ["Wednesday", "'Til Death", "\"Weird Al\" Yankovic", "Tabloid", "...And Justice", "Andor", "The Office", ".hack", "Ice"]
        with mock.patch.dict(os.environ, {"FAKESERVER_REAL_TITLES": "1"}):
            order = sorted(names, key=lambda n: silonative_items.title_key(self.item(n)))
        self.assertEqual(["...And Justice", "Andor", ".hack", "Ice", "The Office", "Tabloid", "'Til Death", "Wednesday", "\"Weird Al\" Yankovic"], order)

    def test_sort_titles_are_silos_shape_on_about_half_and_order_the_catalog(self):
        import silonative_items
        names = ["The Office", "'Til Death", "Andor", "\"Weird Al\" Yankovic"] + ["Silent River %d" % i for i in range(400)]
        with mock.patch.dict(os.environ, {"FAKESERVER_REAL_TITLES": "1"}):
            os.environ.pop("FAKESERVER_SORT_TITLES", None)
            self.assertEqual([None] * len(names), [silonative_items.sort_title_of(self.item(n)) for n in names])   # off: none
        with mock.patch.dict(os.environ, {"FAKESERVER_REAL_TITLES": "1", "FAKESERVER_SORT_TITLES": "1"}):
            sent = {n: silonative_items.sort_title_of(self.item(n)) for n in names}
            self.assertIsNone(silonative_items.sort_title_of(self.item("Pilot", kind="episode")))
            keys = {n: silonative_items.title_key(self.item(n)) for n in names}
        self.assertTrue(150 <= sum(1 for v in sent.values() if v) <= 250)
        for n, v in sent.items():
            self.assertIn(v, (None, n, n[4:] + ", The"))   # Silo's shape: the title, or its article moved to the end
        # the order is by the sort title when there is one, punctuation and spaces passed over
        self.assertEqual("tildeath", keys["'Til Death"][0])
        self.assertTrue(keys["The Office"][0] in ("office", "officethe"))

    def test_real_titles_are_stable_and_a_few_begin_with_punctuation(self):
        import library
        names = ["%s %s %d" % ("Silent", "River", i) for i in range(3000)]
        shaped = [library.Library.real_title(n) for n in names]
        self.assertEqual(shaped, [library.Library.real_title(n) for n in names])   # by a hash: no random draw
        lead = [s for s in shaped if not s[0].isalnum()]
        self.assertTrue(5 <= len(lead) <= 60, len(lead))
        self.assertGreater(sum(1 for s, n in zip(shaped, names) if s == n), 2500)   # most names as they are


if __name__ == "__main__":
    unittest.main()
