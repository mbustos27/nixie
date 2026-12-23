"""1.11 (silo, S6): the bridge on a Silo server (BRIDGE.md section 7).

The backend holds no Silo token and makes no request of its own: each
request the shim makes is a ``server_call`` the UI answers with a
``server_result`` (`bridge_silo.ServerCalls`, `SiloForwarder`), the requests
with nothing to say on Silo are answered in the backend, and everything else
is refused and never sent. The ``media.py`` branch plays the plan's URL as
given, with its timeline offset; the redactor covers Silo's signed
references.

Nothing here imports ``player`` (it would build a real mpv, docs/testing.md
section 1): the bridge is driven through `Bridge.handle_line` with the
stand-ins of ``test_bridge``, and a `Video` is built with ``__new__`` as the
other media tests do. A responder thread plays the UI's part.
"""

# Run as a script, this is what puts the repo root on sys.path -- without
# it `jellyfin_mpv_shim` resolves to whatever is pip-installed. A no-op
# under `discover`; tests/test_module_paths.py is the guard.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import io
import json
import logging
import os
import re
import sys
import threading
import time
import unittest
from types import SimpleNamespace as NS
from unittest import mock

sys.argv = [sys.argv[0]]

from jellyfin_apiclient_python.exceptions import HTTPException  # noqa: E402

from jellyfin_mpv_shim import bridge as bridge_mod  # noqa: E402
from jellyfin_mpv_shim import bridge_http  # noqa: E402
from jellyfin_mpv_shim import bridge_protocol as proto  # noqa: E402
from jellyfin_mpv_shim import bridge_silo  # noqa: E402
from tests import test_bridge as tb  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHIM = os.path.join(ROOT, "jellyfin_mpv_shim")

USER = "0123456789abcdef0123456789abcdef"
ITEM = "02c00103db0400000000000000000000"
SILO_URL = "http://127.0.0.1:8290"

#: A Silo connect: no accessToken at all.
SILO = {
    "server": {"url": SILO_URL, "id": "S", "name": "Silo", "kind": "silo"},
    "user": {"id": USER, "name": "alice"},
    "device": {"id": "dev-1", "name": "Desk"},
    "client": {"name": "Nixie", "version": "1.11.0"},
}

SERVER = {"url": SILO_URL, "userId": USER, "deviceId": "dev-1",
          "deviceName": "Desk", "clientName": "Nixie",
          "clientVersion": "1.11.0", "kind": "silo"}


def answer(call_id, result=None, error=None):
    if error is None:
        return {"callId": call_id, "ok": True, "result": result}
    return {"callId": call_id, "ok": False, "error": error}


class Ui:
    """The UI's half: every ``server_call`` written is recorded and answered
    from ``answers`` (op -> result, an error dict under ``"error"``, or a
    callable of the call's args), at once and synchronously. An op with no
    answer is left waiting."""

    def __init__(self, answers=None):
        self.calls = []
        self.answers = dict(answers or {})
        self.registry = None

    def send(self, data):
        self.calls.append(json.loads(json.dumps(data)))
        if data["op"] not in self.answers:
            return True
        reply = self.answers[data["op"]]
        if callable(reply):
            reply = reply(data["args"])
        if isinstance(reply, dict) and set(reply) == {"error"}:
            self.registry.answer(answer(data["callId"], error=reply["error"]))
        else:
            self.registry.answer(answer(data["callId"], reply))
        return True

    def ops(self):
        return [c["op"] for c in self.calls]


def forwarder(answers=None):
    ui = Ui(answers)
    calls = bridge_silo.ServerCalls(ui.send)
    ui.registry = calls
    client = bridge_silo.make_client(dict(SERVER), calls)
    return client, ui, calls


# ---------------------------------------------------------------------------


class ServerCallsTest(unittest.TestCase):
    """The calls themselves: ids, the answer, the bounds."""

    def setUp(self):
        self.sent = []
        self.calls = bridge_silo.ServerCalls(self.record)

    def record(self, data):
        self.sent.append(data)
        return True

    def call_soon(self, *args, **kwargs):
        box = {}

        def run():
            try:
                box["result"] = self.calls.call(*args, **kwargs)
            except bridge_silo.CallFailed as failed:
                box["failed"] = failed

        thread = threading.Thread(target=run, daemon=True)
        thread.start()
        return thread, box

    def wait_sent(self, n, timeout=5):
        deadline = time.monotonic() + timeout
        while len(self.sent) < n and time.monotonic() < deadline:
            time.sleep(0.01)
        self.assertGreaterEqual(len(self.sent), n, "not sent")

    def test_a_call_is_one_event_and_its_answer_is_the_result(self):
        thread, box = self.call_soon("get_item", {"itemId": ITEM}, 35)
        self.wait_sent(1)
        data = self.sent[0]
        self.assertEqual(set(data), {"callId", "op", "args", "timeoutMs"})
        self.assertEqual((data["callId"], data["op"], data["args"]),
                         (1, "get_item", {"itemId": ITEM}))
        self.assertEqual(data["timeoutMs"], 35000)
        self.assertTrue(self.calls.answer(answer(1, {"Id": ITEM})))
        thread.join(5)
        self.assertEqual(box, {"result": {"Id": ITEM}})
        # the next call has the next id, for the life of the process
        thread, box = self.call_soon("get_item", {"itemId": ITEM}, 35)
        self.wait_sent(2)
        self.assertEqual(self.sent[1]["callId"], 2)
        self.calls.answer(answer(2, None))
        thread.join(5)
        self.assertEqual(box, {"result": None})

    def test_an_error_answer_fails_the_call_with_its_code(self):
        thread, box = self.call_soon("session_progress", {"body": {}}, 35)
        self.wait_sent(1)
        self.calls.answer(answer(1, error={
            "code": "busy", "status": 503, "retryAfterMs": 2000,
            "message": "later"}))
        thread.join(5)
        failed = box["failed"]
        self.assertEqual((failed.code, failed.status, failed.retry_after_ms),
                         ("busy", 503, 2000))

    def test_an_answer_counts_once_and_a_late_one_is_dropped(self):
        self.assertFalse(self.calls.answer(answer(7, {})), "never sent")
        thread, box = self.call_soon("get_item", {}, 0.3)
        self.wait_sent(1)
        thread.join(5)
        self.assertEqual(box["failed"].code, "timeout")
        self.assertFalse(self.calls.answer(answer(1, {})), "timed out")
        thread, box = self.call_soon("get_item", {}, 35)
        self.wait_sent(2)
        self.assertTrue(self.calls.answer(answer(2, {})))
        self.assertFalse(self.calls.answer(answer(2, {})), "answered")
        thread.join(5)

    def test_timeout_ms_stays_in_the_protocol_bounds(self):
        thread, box = self.call_soon("get_item", {}, 0.2)
        self.wait_sent(1)
        thread.join(5)
        self.assertEqual(self.sent[0]["timeoutMs"], 1000)
        thread, box = self.call_soon("get_item", {}, 500)
        self.wait_sent(2)
        self.assertEqual(self.sent[1]["timeoutMs"], 120000)
        self.calls.answer(answer(2, {}))
        thread.join(5)

    def test_at_most_eight_are_in_flight_and_the_ninth_waits_unsent(self):
        threads = [self.call_soon("get_item", {"n": n}, 35)
                   for n in range(9)]
        self.wait_sent(8)
        time.sleep(0.3)
        self.assertEqual(len(self.sent), 8, "the ninth went out")
        self.assertEqual(len(self.calls.pending()), 8)
        self.calls.answer(answer(self.sent[0]["callId"], {}))
        self.wait_sent(9)
        for data in self.sent[1:]:
            self.calls.answer(answer(data["callId"], {}))
        for thread, box in threads:
            thread.join(5)
            self.assertIn("result", box)

    def test_a_retired_connection_is_waited_for_only_its_grace(self):
        owner = bridge_silo.SiloForwarder(self.calls, SERVER)
        thread, box = self.call_soon("session_stop", {}, 35, owner=owner)
        self.wait_sent(1)
        retired = time.monotonic()
        owner.retire(0.3)
        thread.join(5)
        self.assertEqual(box["failed"].code, "retired")
        self.assertLess(time.monotonic() - retired, 2.0)
        # a call made after the retirement still goes out (an old server's
        # Stopped report), with only the grace to wait
        thread, box = self.call_soon("session_stop", {}, 35, owner=owner)
        self.wait_sent(2)
        self.assertEqual(self.sent[1]["timeoutMs"], 1000)
        self.calls.answer(answer(self.sent[1]["callId"], None))
        thread.join(5)
        self.assertEqual(box, {"result": None})

    def test_the_shutdown_deadline_caps_every_call(self):
        self.calls.set_deadline(time.monotonic() + 3.0)
        thread, box = self.call_soon("session_stop", {}, 35)
        self.wait_sent(1)
        self.assertLessEqual(self.sent[0]["timeoutMs"], 3000)
        self.calls.set_deadline(time.monotonic() + 0.2)
        thread.join(5)
        self.assertEqual(box["failed"].code, "retired")

    def test_with_the_input_gone_nothing_is_waited_for(self):
        thread, box = self.call_soon("session_stop", {}, 35)
        self.wait_sent(1)
        started = time.monotonic()
        self.calls.close("stdin closed")
        thread.join(5)
        self.assertEqual(box["failed"].code, "retired")
        self.assertLess(time.monotonic() - started, 1.0)
        self.assertEqual(self.calls.pending(), [])
        # and a later one fails at once, unsent
        thread, box = self.call_soon("session_stop", {}, 35)
        thread.join(5)
        self.assertEqual(box["failed"].code, "retired")
        self.assertEqual(len(self.sent), 1)

    def test_a_call_that_cannot_be_written_fails_at_once(self):
        calls = bridge_silo.ServerCalls(lambda data: False)
        with self.assertRaises(bridge_silo.CallFailed) as caught:
            calls.call("get_item", {}, 35)
        self.assertEqual(caught.exception.code, "server_unreachable")
        self.assertEqual(calls.pending(), [])


class ForwarderTest(unittest.TestCase):
    """`SiloForwarder`: the apiclient's names, each sent as its op, answered
    in the backend, or refused."""

    def setUp(self):
        bridge_silo.REFUSED_CALLS.clear()

    def test_the_client_has_no_token_no_header_and_no_http(self):
        client, ui, _ = forwarder()
        self.assertTrue(bridge_silo.is_silo(client))
        self.assertIs(client.jellyfin, client.bridge_guard)
        self.assertFalse(client.config.data["auth.token"])
        self.assertEqual(client.http._get_authenication_header(), "")
        self.assertEqual(client.config.data["auth.server"], SILO_URL)
        with self.assertLogs("bridge", "ERROR"):
            with self.assertRaises(HTTPException):
                client.http.request({"type": "GET", "handler": "Users/Me"})
        with self.assertLogs("bridge", "ERROR"):
            with self.assertRaises(HTTPException):
                client.http.request_url({"handler": "Items/x"})
        self.assertEqual(ui.calls, [])
        # a Jellyfin client is not one
        self.assertFalse(bridge_silo.is_silo(NS(config=None)))
        self.assertFalse(bridge_silo.is_silo(None))

    def test_the_ops_go_out_as_the_contract_says(self):
        client, ui, _ = forwarder({
            "get_item": {"Id": ITEM, "Type": "Movie"},
            "get_play_info": {"MediaSources": [], "PlaySessionId": "s1"},
            "session_progress": None, "session_stop": None,
            "item_played": {"Played": True},
            "favorite": {"IsFavorite": True},
        })
        api = client.jellyfin
        dashed = "02c00103-db04-0000-0000-000000000000"
        self.assertEqual(api.get_item(dashed.upper(), fields="Chapters"),
                         {"Id": ITEM, "Type": "Movie"})
        self.assertEqual(api.last_status(), 200)
        api.get_play_info(ITEM, {"Name": "p"}, 2, -1, start_time_ticks=12345,
                          media_source_id="src",
                          replan={"playSessionId": "s0",
                                  "operation": "track_change"})
        report = {"ItemId": ITEM, "PlaySessionId": "s1", "PositionTicks": 5,
                  "NowPlayingQueue": [{"Id": "x"}] * 500}
        self.assertIsNone(api.session_progress(report))
        self.assertEqual(api.last_status(), 204)
        api.session_stop(report)
        api.item_played(ITEM, True)
        api.favorite(ITEM, False)
        self.assertEqual(ui.ops(), ["get_item", "get_play_info",
                                    "session_progress", "session_stop",
                                    "item_played", "favorite"])
        args = [c["args"] for c in ui.calls]
        self.assertEqual(args[0], {"itemId": ITEM, "fields": "Chapters"})
        self.assertEqual(args[1], {
            "itemId": ITEM,
            "body": {"AutoOpenLiveStream": True, "IsPlayback": True,
                     "DeviceProfile": {"Name": "p"},
                     "SubtitleStreamIndex": -1, "AudioStreamIndex": 2,
                     "StartTimeTicks": 12345, "MediaSourceId": "src"},
            "replan": {"playSessionId": "s0", "operation": "track_change"}})
        self.assertNotIn("UserId", json.dumps(args[1]))
        self.assertEqual(args[2], {"body": {"ItemId": ITEM,
                                            "PlaySessionId": "s1",
                                            "PositionTicks": 5}})
        self.assertEqual(args[4], {"itemId": ITEM, "played": True})
        self.assertEqual(args[5], {"itemId": ITEM, "favorite": False})

    def test_what_has_nothing_to_say_on_silo_is_answered_here(self):
        client, ui, _ = forwarder()
        api = client.jellyfin
        self.assertIsNone(api.session_playing({"ItemId": ITEM}))
        self.assertEqual(api.last_status(), 204)
        self.assertEqual(api.get_media_segments(ITEM, ["Intro"]),
                         {"Items": []})
        self.assertEqual(api.get_user_settings(), {"CustomPrefs": {}})
        self.assertEqual(api.get_ancestors(ITEM), [])
        self.assertIsNone(api.close_transcode("dev", "s1"))
        self.assertIsNone(api.close_live_stream("live"))
        sink = io.BytesIO()
        api.get_chapter_image(sink, ITEM, 0, tag="t")
        api.get_trickplay_tile(sink, ITEM, 320, 0, media_source_id="m")
        self.assertEqual(sink.getvalue(), b"")
        self.assertEqual(ui.calls, [], "none of them is sent")
        self.assertEqual(list(bridge_silo.REFUSED_CALLS), [])

    def test_the_user_is_connects_answer_with_no_call(self):
        client, ui, _ = forwarder({"get_user": {
            "Id": USER, "Name": "alice",
            "Policy": {"EnableVideoPlaybackTranscoding": False}}})
        api = client.jellyfin
        self.assertEqual(api.get_user(), {}, "nothing before connect's check")
        api.fetch_user(15)
        self.assertEqual(ui.ops(), ["get_user"])
        self.assertEqual(api.get_user()["Policy"],
                         {"EnableVideoPlaybackTranscoding": False})
        self.assertEqual(api.get_user(USER)["Name"], "alice")
        self.assertEqual(api.get_user("f" * 32), {})
        self.assertEqual(ui.ops(), ["get_user"], "Users/Me and Users/{id}: "
                         "no call")
        from jellyfin_mpv_shim import user_policy

        self.assertEqual(user_policy.policy_for(client),
                         {"EnableVideoPlaybackTranscoding": False})
        self.assertEqual(ui.ops(), ["get_user"])

    def test_anything_else_is_refused_loudly_and_never_sent(self):
        client, ui, _ = forwarder()
        api = client.jellyfin
        refused = [
            lambda: api.get_season("s", "x"),
            lambda: api.sessions(timeout=10, retry=1),
            lambda: api.post_capabilities({}),
            lambda: api.artwork(ITEM, "Primary", 300),
            lambda: api.download_url(ITEM),
            lambda: api.join_sync_play("g"),
            lambda: api._http("GET", "Users/Me", {}),
            lambda: api._get("Items"),
            lambda: api.get_items([ITEM]),
        ]
        for call in refused:
            with self.assertLogs("bridge", "ERROR") as logged:
                with self.assertRaises(HTTPException) as caught:
                    call()
            self.assertEqual(caught.exception.status, "ServerUnreachable")
            self.assertIn("not sent", " ".join(logged.output))
        self.assertEqual(ui.calls, [])
        self.assertEqual(list(bridge_silo.REFUSED_CALLS), [
            "get_season", "sessions", "post_capabilities", "artwork",
            "download_url", "join_sync_play", "_http", "_get", "get_items"])
        with self.assertRaises(AttributeError):
            api.__deepcopy__

    def test_each_error_is_the_http_answer_it_stands_for(self):
        expect = {
            ("auth_failed", 403): (403, 403),
            ("auth_failed", None): ("Unauthorized", 401),
            ("no_session", None): ("Unauthorized", 401),
            ("not_found", None): (404, 404),
            ("busy", 503): (503, 503),
            ("busy", None): (429, 429),
            ("conflict", None): (409, 409),
            ("refused", 422): (422, 422),
            ("refused", 500): (400, 400),
            ("update_required", None): (410, 410),
            ("timeout", None): ("ReadTimeout", None),
            ("server_unreachable", None): ("ServerUnreachable", None),
            ("unknown_op", None): ("ServerUnreachable", None),
            ("bad_args", None): ("ServerUnreachable", None),
            ("retired", None): ("ServerUnreachable", None),
            ("a_new_code", None): ("ServerUnreachable", None),
        }
        for (code, status), (raised, last) in expect.items():
            with self.subTest(code=code, status=status):
                error = {"code": code}
                if status is not None:
                    error["status"] = status
                client, ui, _ = forwarder({"get_item": {"error": error}})
                with self.assertRaises(HTTPException) as caught:
                    client.jellyfin.get_item(ITEM)
                self.assertEqual(caught.exception.status, raised)
                self.assertEqual(client.jellyfin.last_status(), last)
                self.assertEqual(caught.exception.bridge_call_code, code)
                # what connect calls it (BRIDGE.md section 3)
                self.assertEqual(
                    bridge_mod.classify_exception(caught.exception),
                    "auth_failed" if code in ("auth_failed", "no_session")
                    else "server_unreachable")

    def test_the_bridges_wrappers_read_the_forwarders_status(self):
        outcomes, refusals = [], []
        client, ui, _ = forwarder({"session_stop": None})
        bridge_http.watch_stops(client, lambda *a: outcomes.append(a))
        bridge_http.watch_refusals(client, lambda *a: refusals.append(a))
        bridge_http.check_play_info(client)
        client.jellyfin.session_stop({"ItemId": ITEM, "PlaySessionId": "s1"})
        self.assertEqual(outcomes, [(ITEM, "s1", "sent")])
        ui.answers["session_stop"] = {"error": {"code": "server_unreachable"}}
        with self.assertRaises(HTTPException):
            client.jellyfin.session_stop({"ItemId": ITEM,
                                          "PlaySessionId": "s2"})
        self.assertEqual(outcomes[-1], (ITEM, "s2", "failed"))
        # a refused report is said once per play session (BH-151-m8)
        ui.answers["session_progress"] = {"error": {"code": "auth_failed",
                                                    "status": 401}}
        with self.assertRaises(HTTPException):
            client.jellyfin.session_progress({"ItemId": ITEM,
                                              "PlaySessionId": "s3"})
        self.assertEqual(refusals, [(ITEM, "s3")])
        # an answer that is no PlaybackInfo is server_unreachable
        ui.answers["get_play_info"] = {"Nope": 1}
        with self.assertRaises(HTTPException) as caught:
            client.jellyfin.get_play_info(ITEM)
        self.assertEqual(caught.exception.status, "ServerUnreachable")
        self.assertTrue(caught.exception.bridge_answered)

    @staticmethod
    def dashed(n_format):
        """A Guid as the dispatcher sends it (its SDK writes them dashed)."""
        h = n_format
        return "%s-%s-%s-%s-%s" % (h[:8], h[8:12], h[12:16], h[16:20], h[20:])

    def test_episodes_are_narrowed_here_from_the_whole_list(self):
        season = "5" * 32
        series = "c1" + "0" * 30
        # what BridgeServerDispatcher really sends: Kiota's JSON, Guids with
        # dashes
        items = [{"Id": self.dashed("%032d" % n), "SeriesId":
                  self.dashed(series), "SeasonId": self.dashed(
                      season if n > 2 else "6" * 32)} for n in range(6)]
        client, ui, _ = forwarder({"get_episodes": {
            "Items": items, "TotalRecordCount": 6}})
        api = client.jellyfin
        whole = api.get_episodes("SER")["Items"]
        self.assertEqual([i["Id"] for i in whole],
                         ["%032d" % n for n in range(6)], "N format")
        self.assertEqual({i["SeriesId"] for i in whole}, {series})
        self.assertEqual(ui.calls[0]["args"], {"seriesId": "ser"})
        got = api.get_episodes("ser", season_id=season)
        self.assertEqual([i["Id"] for i in got["Items"]],
                         ["%032d" % n for n in (3, 4, 5)])
        self.assertEqual(got["TotalRecordCount"], 3)
        got = api.get_episodes("ser", start_item_id="%032d" % 4, limit=1)
        self.assertEqual([i["Id"] for i in got["Items"]], ["%032d" % 4])
        # the player's previous episode: `video.item_id` (N format, from
        # `play`) found in the list, as `PlayerManager` looks it up
        ids = [e.get("Id") for e in whole]
        self.assertEqual(ids.index("%032d" % 3), 3)

    def test_an_items_own_ids_are_n_format(self):
        client, ui, _ = forwarder({"get_item": {
            "Id": self.dashed(ITEM).upper(), "SeriesId": self.dashed("c1" * 16),
            "Name": "keep-this-1234-5678-dashes", "Type": "Episode"}})
        item = client.jellyfin.get_item(ITEM)
        self.assertEqual((item["Id"], item["SeriesId"]), (ITEM, "c1" * 16))
        self.assertEqual(item["Name"], "keep-this-1234-5678-dashes")


# ---------------------------------------------------------------------------


class SiloRuntime(tb.FakeRuntime):
    """`test_bridge`'s runtime with the real `ShimRuntime` server half for a
    Silo connect: the forwarder's client and the user check."""

    silo_calls = None
    on_report_refused = None
    on_session_ended = None
    _session_ended = bridge_mod.ShimRuntime._session_ended

    def make_client(self, server):
        self.journal.append(("make_client", server["url"]))
        if server.get("kind") != "silo":
            return super().make_client(server)
        client = bridge_mod.ShimRuntime.make_client(self, server)
        client.server = server
        self.clients.append(client)
        return client

    def verify_client(self, client, server):
        if not bridge_silo.is_silo(client):
            return super().verify_client(client, server)
        self.journal.append(("verify_client",))
        return bridge_mod.ShimRuntime.verify_client(self, client, server)

    def _report_refused(self, item_id, session):
        if self.on_report_refused is not None:
            self.on_report_refused(item_id, session)

    def retire_client(self, client, grace=None):
        self.journal.append(("retire_client", client.server["url"], grace))
        bridge_http.retire(client, grace)


class Responder:
    """The UI answering the bridge's ``server_call`` events through
    `Bridge.handle_line`, as its reader thread would get them."""

    def __init__(self, case, answers):
        self.case = case
        self.answers = answers
        self.seen = set()
        self.results = []
        self._stop = threading.Event()
        self._thread = threading.Thread(target=self.run, daemon=True)

    def __enter__(self):
        self._thread.start()
        return self

    def __exit__(self, *exc):
        self._stop.set()
        self._thread.join(5)

    def run(self):
        n = 10000
        while not self._stop.is_set():
            for message in self.case.messages():
                if message.get("event") != "server_call":
                    continue
                data = message["data"]
                if data["callId"] in self.seen:
                    continue
                self.seen.add(data["callId"])
                reply = self.answers.get(data["op"])
                if reply is None:
                    continue
                if callable(reply):
                    reply = reply(data["args"])
                args = (answer(data["callId"], error=reply["error"])
                        if isinstance(reply, dict) and set(reply) == {"error"}
                        else answer(data["callId"], reply))
                n += 1
                self.case.bridge.handle_line(json.dumps(
                    {"id": n, "cmd": "server_result", "args": args})
                    .encode() + b"\n")
                self.results.append(n)
            time.sleep(0.01)


class SiloBridgeCase(tb.BridgeCase):
    def setUp(self):
        super().setUp()
        self.runtime = SiloRuntime()
        self.bridge = bridge_mod.Bridge(proto.ProtocolWriter(self.sink),
                                        self.runtime, dev=self.dev)
        bridge_silo.REFUSED_CALLS.clear()

    def connect_silo(self, user=None, **answers):
        me = {"Id": user or USER, "Name": "alice", "Policy": {}}
        answers.setdefault("get_user", me)
        with Responder(self, answers):
            return self.connect(**SILO)

    def no_token_anywhere(self):
        text = bytes(self.sink.data).decode("utf-8")
        for secret in ("tok-abcdef-0123456789", "Token=", "accessToken"):
            self.assertNotIn(secret, text)


class ConnectSiloTest(SiloBridgeCase):
    def test_hello_says_the_backend_takes_silo(self):
        self.bridge.writer.event = mock.Mock()
        with mock.patch.object(self.bridge, "_spawn"):
            self.bridge.start(stdin=None)
        name, data = self.bridge.writer.event.call_args_list[0][0]
        self.assertEqual(name, "hello")
        self.assertEqual(data["serverKinds"], ["jellyfin", "silo"])

    def test_a_silo_connect_needs_no_token_and_checks_the_user_by_call(self):
        reply = self.connect_silo()
        self.assertTrue(reply["ok"], reply)
        self.assertTrue(self.bridge.connected)
        calls = [m["data"] for m in self.messages()
                 if m.get("event") == "server_call"]
        self.assertEqual([(c["op"], c["args"]) for c in calls],
                         [("get_user", {})])
        self.assertEqual(calls[0]["timeoutMs"], 15000)
        client = self.runtime.clients[0]
        self.assertTrue(bridge_silo.is_silo(client))
        self.assertEqual(self.bridge.server["kind"], "silo")
        self.no_token_anywhere()
        self.assertEqual(list(bridge_silo.REFUSED_CALLS), [])

    def test_a_token_sent_anyway_is_never_used(self):
        args = dict(SILO, accessToken="tok-abcdef-0123456789")
        with Responder(self, {"get_user": {"Id": USER}}):
            reply = self.connect(**args)
        self.assertTrue(reply["ok"], reply)
        client = self.runtime.clients[0]
        self.assertFalse(client.config.data["auth.token"])
        self.assertIsNone(self.bridge.server["token"])

    def test_the_users_check_fails_connect_as_section_3_says(self):
        cases = [
            ({"get_user": {"Id": "f" * 32}}, "auth_failed"),
            ({"get_user": {"error": {"code": "auth_failed",
                                     "status": 403}}}, "auth_failed"),
            ({"get_user": {"error": {"code": "no_session"}}}, "auth_failed"),
            ({"get_user": {"error": {"code": "server_unreachable"}}},
             "server_unreachable"),
            ({"get_user": {"error": {"code": "unknown_op"}}},
             "server_unreachable"),
            ({"get_user": None}, "server_unreachable"),
        ]
        for answers, code in cases:
            with self.subTest(answers=answers):
                with Responder(self, answers):
                    reply = self.connect(**SILO)
                self.assertFalse(reply["ok"])
                self.assertEqual(reply["error"]["code"], code)
                self.assertFalse(self.bridge.connected)

    def test_an_unknown_kind_is_bad_args_and_jellyfin_is_as_before(self):
        args = dict(SILO)
        args["server"] = dict(SILO["server"], kind="plex")
        self.assertEqual(self.code("connect", dict(
            args, protocol=1, window={"mode": "standalone"})), "bad_args")
        # a Jellyfin connect still needs its token, with or without a kind
        jellyfin = dict(SILO)
        jellyfin["server"] = dict(SILO["server"], kind="jellyfin")
        self.assertEqual(self.code("connect", dict(
            jellyfin, protocol=1, window={"mode": "standalone"})), "bad_args")
        self.assertEqual(self.code("connect", dict(
            jellyfin, protocol=1, window={"mode": "standalone"},
            accessToken="tok-abcdef-0123456789")), None)
        cfg = proto.validate_connect(dict(tb.SERVER, protocol=1))
        self.assertEqual(cfg["server"]["kind"], "jellyfin")
        self.assertEqual(cfg["server"]["token"], "tok-abcdef-0123456789")

    def test_server_result_is_read_beside_the_queue_and_checked(self):
        # before any connect: never not_connected
        self.assertEqual(self.send("server_result", {
            "callId": 3, "ok": True, "result": {}})["result"],
            {"accepted": False})
        bad = [
            {"callId": 0, "ok": True, "result": {}},
            {"callId": "1", "ok": True, "result": {}},
            {"callId": 1, "ok": "yes", "result": {}},
            {"callId": 1, "ok": True},
            {"callId": 1, "ok": True, "result": "text"},
            {"callId": 1, "ok": False},
            {"callId": 1, "ok": False, "error": {"message": "x"}},
            {"callId": 1, "ok": False, "error": {"code": 5}},
        ]
        for args in bad:
            with self.subTest(args=args):
                self.assertEqual(self.code("server_result", args), "bad_args")
        self.assertTrue(self.bridge._control_q.empty(), "never queued")


class EndedSessionTest(SiloBridgeCase):
    """Review Minor 2: a progress report answered not_found means Silo has
    ended the play session (no report in time, a long pause): the item
    restarts from where the viewer is, in a new session, so the later
    reports and the Stopped don't go to a dead one. Once per session; an
    administrator's end (refused, 410) is left alone."""

    def setUp(self):
        super().setUp()
        self.connect_silo()
        self.client = self.runtime.clients[-1]
        self.pm = self.runtime.pm
        self.video = tb.FakeVideo(tb.A, parent=tb.FakeQueue([tb.A]))
        self.pm.play(self.video)
        self.session = self.video.playback_info["PlaySessionId"]
        self.pm.restart_playback = mock.Mock()

    def report(self, session, error):
        with Responder(self, {"session_progress": {"error": error}}):
            with self.assertRaises(HTTPException):
                self.client.jellyfin.session_progress({
                    "ItemId": tb.A, "PlaySessionId": session,
                    "PositionTicks": 10})
        self.run_plays()

    def test_an_ended_session_restarts_the_item_once(self):
        self.report(self.session, {"code": "not_found"})
        self.pm.restart_playback.assert_called_once_with()
        self.report(self.session, {"code": "not_found"})
        self.pm.restart_playback.assert_called_once_with()

    def test_another_session_or_an_administrators_end_restarts_nothing(self):
        self.report("an-older-session", {"code": "not_found"})
        self.report(self.session, {"code": "refused", "status": 410,
                                   "message": "playback_session_ended"})
        self.report(self.session, {"code": "server_unreachable"})
        self.pm.restart_playback.assert_not_called()


class RefusedWordsTest(SiloBridgeCase):
    """BRIDGE.md section 7, Errors: a play Silo won't make comes back
    ``refused`` with the viewer's plain words, and the start's ``error`` says
    them -- not "400: the server call failed (refused)"."""

    WORDS = ("This account is already playing as many videos as the server "
             "allows. Stop playing on another device, then play this again.")

    def refused_start(self, words):
        error = {"code": "refused", "message": "stream_limit_reached"}
        if words is not None:
            error["words"] = words
        self.connect_silo()
        client = self.runtime.clients[-1]
        with Responder(self, {"get_play_info": {"error": error}}):
            with self.assertRaises(HTTPException) as caught:
                client.jellyfin.get_play_info(ITEM, {"Name": "p"})
        return bridge_mod.describe_exception(caught.exception)

    def test_the_start_says_the_uis_words(self):
        self.assertEqual(self.refused_start(self.WORDS), self.WORDS)

    def test_without_words_the_backend_says_its_own(self):
        self.assertEqual(self.refused_start(None),
                         "400: the server call failed (refused)")

    def test_words_that_break_the_rules_are_never_shown(self):
        for bad in ("Your Jellyfin server refused it.",
                    "Restart your server.", "x" * 301, 7, ""):
            with self.subTest(bad=bad):
                with self.assertLogs("bridge", "WARNING") if isinstance(
                        bad, str) and bad else _no_logs():
                    self.assertIsNone(proto.viewer_words(bad))
        self.assertEqual(proto.viewer_words("  One  line\nonly. "),
                         "One line only.")
        said = self.refused_start("Ask the server's admin about Jellyfin.")
        self.assertNotIn("Jellyfin", said)
        self.assertEqual(said, "400: the server call failed (refused)")


class RetryableTest(SiloBridgeCase):
    """1.22 (BRIDGE.md section 7, Errors): the UI says whether the same
    call can succeed later (``retryable``), so the backend never guesses
    from the code. It reaches the raised error as ``bridge_retryable``."""

    def raised(self, error):
        self.connect_silo()
        client = self.runtime.clients[-1]
        with Responder(self, {"get_play_info": {"error": error}}):
            with self.assertRaises(HTTPException) as caught:
                client.jellyfin.get_play_info(ITEM, {"Name": "p"})
        return caught.exception

    def test_the_uis_word_reaches_the_error(self):
        for said, kept in ((True, True), (False, False), (None, None),
                           ("yes", None), (1, None), (0, None)):
            with self.subTest(said=said):
                error = {"code": "refused", "status": 409}
                if said is not None:
                    error["retryable"] = said
                self.assertIs(self.raised(error).bridge_retryable, kept)

    def test_the_command_keeps_only_a_bool(self):
        for said, kept in ((True, True), (False, False), ("no", None),
                           (0, None), (None, None)):
            args = {"callId": 3, "ok": False,
                    "error": {"code": "busy", "retryable": said}}
            self.assertIs(proto.validate_server_result(args)["error"][
                "retryable"], kept)
        self.assertIsNone(proto.validate_server_result(
            {"callId": 3, "ok": False, "error": {"code": "busy"}})["error"][
                "retryable"], "an older UI: not said")


class _no_logs:
    def __enter__(self):
        return self

    def __exit__(self, *exc):
        return False


class ShutdownSiloTest(SiloBridgeCase):
    def pending_call(self, op="session_stop"):
        box = {}

        def run():
            try:
                box["result"] = self.bridge.silo_calls.call(op, {}, 35)
            except bridge_silo.CallFailed as failed:
                box["failed"] = failed

        thread = threading.Thread(target=run, daemon=True)
        thread.start()
        deadline = time.monotonic() + 5
        while not self.bridge.silo_calls.pending() and \
                time.monotonic() < deadline:
            time.sleep(0.01)
        return thread, box, self.bridge.silo_calls.pending()[0]

    def test_the_answer_to_the_final_report_is_read_after_shutdown(self):
        thread, box, call_id = self.pending_call()
        lines = [json.dumps({"id": 1, "cmd": "shutdown"}),
                 json.dumps({"id": 2, "cmd": "ping"}),
                 json.dumps({"id": 3, "cmd": "server_result", "args": {
                     "callId": call_id, "ok": True, "result": None}})]
        stream = io.BytesIO(("\n".join(lines) + "\n").encode())
        self.bridge._read_loop(stream)
        thread.join(5)
        self.assertEqual(box, {"result": None})
        answers = {m.get("id"): m for m in self.messages() if "id" in m}
        self.assertEqual(answers[3]["result"], {"accepted": True})
        self.assertNotIn(2, answers, "nothing else is run after shutdown")
        self.assertEqual(self.bridge.shutdown_request_id, 1)

    def test_at_stdin_eof_nothing_waits_for_an_answer(self):
        thread, box, _ = self.pending_call()
        started = time.monotonic()
        self.bridge._read_loop(io.BytesIO(b""))
        thread.join(5)
        self.assertEqual(box["failed"].code, "retired")
        self.assertLess(time.monotonic() - started, 1.0)
        self.assertTrue(self.bridge._shutdown.is_set())

    def test_at_eof_the_report_that_cannot_go_is_logged_and_failed(self):
        """BRIDGE.md section 7, "stdin EOF": no call goes out, the log keeps
        what the Stopped would have said, its outcome is failed, at once."""
        outcomes = []
        client = bridge_silo.make_client(dict(SERVER), self.bridge.silo_calls)
        bridge_http.watch_stops(client, lambda *a: outcomes.append(a))
        self.bridge._read_loop(io.BytesIO(b""))
        written = len(self.messages())
        started = time.monotonic()
        with self.assertLogs("bridge", "WARNING") as logged:
            with self.assertRaises(HTTPException):
                client.jellyfin.session_stop({
                    "ItemId": ITEM, "PlaySessionId": "s9",
                    "PositionTicks": 123450000})
        self.assertLess(time.monotonic() - started, 0.5)
        self.assertIn("item %s, play session s9, at 12.3 s" % ITEM,
                      " ".join(logged.output))
        self.assertEqual(outcomes, [(ITEM, "s9", "failed")])
        self.assertEqual(len(self.messages()), written, "no server_call")

    def test_the_shutdown_sets_the_calls_deadline(self):
        self.bridge.request_shutdown("test", 0)
        with mock.patch.object(self.bridge.silo_calls,
                               "set_deadline") as deadline:
            self.bridge.stop()
        deadline.assert_called_once_with(self.bridge.shutdown_deadline)


class PositionsTest(SiloBridgeCase):
    """The timeline offset where the bridge reads and seeks."""

    def playing(self, offset, position):
        self.connect_server()
        pm = self.runtime.pm
        video = tb.FakeVideo(tb.A, parent=tb.FakeQueue([tb.A]))
        video.timeline_offset = offset
        pm.play(video)
        pm._player.playback_time = position
        pm._player.duration = 60.0
        return pm, video

    def test_position_and_duration_are_the_items(self):
        pm, video = self.playing(300.0, 12.5)
        obs = self.bridge._observe()
        self.assertEqual((obs.position, obs.duration), (312.5, 360.0))
        pm, video = self.playing(0.0, 12.5)
        obs = self.bridge._observe()
        self.assertEqual((obs.position, obs.duration), (12.5, 60.0))

    def test_a_frame_rate_stays_right_when_the_stream_restarts_elsewhere(
            self):
        """1.21.1: a 25 fps file over 23.976, put right at the start of the
        film; Silo restarts the stream 30 minutes in. The line the file has
        at 40:00 is at 10:00 of the new stream's sidecar and is said at
        40:00 * scale + 0.5 of the film. With the delay left as it was it
        showed 77 s early."""
        pm, video = self.playing(0.0, 12.5)
        player = pm._player
        scale = 25 / (24000 / 1001)
        self.assertIsNone(self.code("set_subtitle_delay",
                                    {"seconds": 0.5, "scale": scale}))
        self.assertAlmostEqual(player.sub_delay, 0.5)

        def shown_at(line):
            stream_line = line - video.timeline_offset
            return (stream_line * player.sub_speed + player.sub_delay
                    + video.timeline_offset)

        said_at = 2400 * scale + 0.5
        self.assertAlmostEqual(shown_at(2400), said_at)
        for offset in (1800.0, 5400.0, 0.0):
            video.timeline_offset = offset      # what the replan brings
            player.sub_speed = 1.0              # an mpv started again
            pm.play(video, 0, no_initial_timeline=True)
            self.assertAlmostEqual(shown_at(2400), said_at, msg=offset)

        # set again, and stepped, while the stream starts part-way
        video.timeline_offset = 1800.0
        self.assertIsNone(self.code("set_subtitle_delay",
                                    {"seconds": 0.6, "scale": scale}))
        self.assertAlmostEqual(shown_at(2400), said_at + 0.1)
        # a plain delay is the same in any stream
        self.assertIsNone(self.code("set_subtitle_delay", {"seconds": 1.5}))
        self.assertEqual((player.sub_speed, player.sub_delay), (1.0, 1.5))
        pm.play(video, 0, no_initial_timeline=True)
        self.assertEqual(player.sub_delay, 1.5)

    def silo_plan(self, video, offset, **timeline):
        """``video`` as the media.py branch leaves it: its plan and the
        PlaybackInfo it came in (a restart then asks a replan of it)."""
        plan = dict({"delivery": "server_transcode_hls", "planId": "p1",
                     "timelineOffsetSeconds": offset,
                     "canSeekAnywhere": False}, **timeline)
        video.silo_plan = plan
        video.timeline_offset = offset
        video.playback_info = {"PlaySessionId": "s1",
                               "MediaSources": [{"NixieSilo": plan}]}
        video.client = bridge_silo.make_client(dict(SERVER),
                                               self.bridge.silo_calls)

    def restarts(self, pm, act):
        """What the original play() is given by the restarts ``act`` causes:
        `restart_playback`'s call, through the bridge's hook."""
        seen = []
        original = type(pm).play

        def record(self_, v, *args, **kwargs):
            seen.append((args, kwargs, getattr(v, "silo_next_operation",
                                               None)))
            return original(self_, v, *args, **kwargs)

        def restart_playback():
            pm.play(pm._video, pm._player.playback_time,
                    no_initial_timeline=True, apply_memory=False)

        pm.restart_playback = restart_playback
        del pm.play     # connect's hook: put one round the recorder instead
        with mock.patch.object(type(pm), "play", record):
            self.bridge._install_hooks()
            act()
            self.run_plays()
        return seen

    def test_a_sample_mpv_did_not_answer_sends_no_position(self):
        """1.22 (the playback hunt's m4): the sample's failure is swallowed,
        and no position read as 0: a ``position`` event at 0, which the UI
        kept as the latest place and reported if the backend then died. No
        event; the next good sample's goes out."""
        pm, video = self.playing(0.0, 1234.5)
        events = self.bridge.tracker.update(self.bridge._observe())
        self.assertEqual([d["positionTicks"] for n, d in events
                          if n == "position"], [12345000000])
        for _ in range(3):
            obs = self.bridge._observe()
            obs.position = obs.duration = None      # mpv gave no answer
            obs.now += 60
            events = self.bridge.tracker.update(obs)
            self.assertEqual([d for n, d in events if n == "position"], [])
        pm._player.playback_time = 1240.0
        obs = self.bridge._observe()
        obs.now += 300
        events = self.bridge.tracker.update(obs)
        self.assertEqual([d["positionTicks"] for n, d in events
                          if n == "position"], [12400000000])

    def test_a_seek_is_mpvs_time_of_the_items_position(self):
        """Review Major 1: resumed at 1:00:00 on a transcode whose stream
        starts there, a seek inside the stream is mpv's; 2 minutes back --
        before the stream's start -- is a new plan there (seek_reanchor),
        never a clamp to mpv's 0 that snaps the bar back."""
        pm, video = self.playing(3600.0, 0.0)
        self.silo_plan(video, 3600.0, seekWindowStartSeconds=3600.0,
                       seekWindowEndSeconds=7200.0)
        seen = self.restarts(pm, lambda: (
            self.assertIsNone(self.code("seek", {"positionTicks":
                                                 37200000000})),
            self.assertIsNone(self.code("seek", {"positionTicks":
                                                 34800000000}))))
        self.assertIn(("seek", 120.0, True), self.runtime.journal)
        self.assertNotIn(("seek", 0.0, True), self.runtime.journal)
        self.assertEqual(len(seen), 1)
        args, kwargs, operation = seen[0]
        self.assertEqual(args, (3480.0,))
        self.assertEqual(operation, "seek_reanchor")
        self.assertEqual(video.silo_start_at, 3480.0)
        extra = bridge_silo.play_info_extra(video)
        self.assertEqual(extra["replan"], {"playSessionId": "s1",
                                           "operation": "seek_reanchor"})
        self.assertEqual(extra["start_time_ticks"], 34800000000)
        self.assertIsNone(video.silo_next_operation, "used once")

    def test_a_seek_outside_a_bounded_window_is_silos(self):
        pm, video = self.playing(0.0, 100.0)
        self.silo_plan(video, 0.0, seekWindowStartSeconds=0.0,
                       seekWindowEndSeconds=600.0)
        seen = self.restarts(pm, lambda: (
            self.code("seek", {"positionTicks": 5000000000}),      # 500 s
            self.code("seek", {"positionTicks": 9000000000}),      # 900 s
            self.code("seek_relative", {"seconds": 30}),           # 130 s
            self.code("seek_relative", {"seconds": 600})))         # 700 s
        self.assertIn(("seek", 500.0, True), self.runtime.journal)
        self.assertIn(("seek", 30.0, False), self.runtime.journal)
        self.assertEqual([(a, op) for a, _k, op in seen],
                         [((900.0,), "seek_reanchor"),
                          ((700.0,), "seek_reanchor")])

    def test_a_plan_that_seeks_anywhere_and_a_jellyfin_item_are_mpvs(self):
        pm, video = self.playing(0.0, 100.0)
        self.silo_plan(video, 0.0, canSeekAnywhere=True)
        seen = self.restarts(pm, lambda: self.code(
            "seek", {"positionTicks": 90000000000}))
        self.assertIn(("seek", 9000.0, True), self.runtime.journal)
        self.assertEqual(seen, [])
        self.assertFalse(bridge_silo.needs_reanchor(tb.FakeVideo(tb.B), 5))
        # an open-ended window takes every seek to Silo (S5's rule)
        video.silo_plan = {"canSeekAnywhere": False}
        self.assertTrue(bridge_silo.needs_reanchor(video, 5))

    def test_a_restart_starts_at_the_items_position(self):
        """`restart_playback` passes mpv's time of the plan it leaves; the
        play() hook makes it the item's, for the ask and the resume."""
        pm, video = self.playing(300.0, 12.5)
        video.client = bridge_silo.make_client(dict(SERVER),
                                               self.bridge.silo_calls)
        seen = []
        original = type(pm).play

        def record(self_, v, *args, **kwargs):
            seen.append((args, kwargs))
            return original(self_, v, *args, **kwargs)

        del pm.play     # connect's hook: put one round the recorder instead
        with mock.patch.object(type(pm), "play", record):
            self.bridge._install_hooks()
            pm.play(video, 12.5, no_initial_timeline=True)
        self.assertEqual(seen[-1], ((312.5,), {"no_initial_timeline": True}))
        self.assertEqual(video.silo_start_at, 312.5)
        # a first start's offset is the item's already, and a Jellyfin
        # restart is untouched
        other = tb.FakeVideo(tb.B)
        args, kwargs = bridge_silo.restart_position(other, (12.5,), {})
        self.assertEqual(args, (12.5,))
        args, kwargs = bridge_silo.restart_position(video, (), {"offset": 2})
        self.assertEqual(kwargs, {"offset": 302.0})

    def test_a_skip_compares_and_seeks_in_the_items_time(self):
        from jellyfin_mpv_shim.media import Intro

        pm, video = self.playing(300.0, 15.0)      # the item at 315 s
        video.intros = [Intro("Intro", 310.0, 370.0)]
        self.bridge.tracker.update(self.bridge._observe())
        self.assertEqual(self.send("skip_segment")["result"],
                         {"skipped": True})
        pm.run_deferred()
        self.assertIn(("seek", 70.0, "absolute"), pm._player.commands)


# ---------------------------------------------------------------------------


def silo_video(plan=None, url="http://127.0.0.1:8290/api/v2/stream/s1?st=abc",
               streams=None, **source):
    from jellyfin_mpv_shim.media import Video

    client, ui, calls = forwarder()
    v = Video.__new__(Video)
    v.item_id = ITEM
    v.parent = NS(client=client, is_local=True, queue=[], seq=0)
    v.client = client
    v.item = {"Id": ITEM, "Type": "Movie", "Name": "Heat",
              "MediaSources": [{"Id": "m", "Path": "/silo/5.mkv"}]}
    v.aid = v.sid = None
    v.srcid = None
    v.trs_ovr = None
    v.explicit_tracks = False
    v.is_transcode = False
    v.subtitle_seq, v.subtitle_uid, v.subtitle_url = {}, {}, {}
    v.subtitle_enc, v.audio_seq, v.audio_uid = set(), {}, {}
    v.auth_via_header = False
    v.is_photo = False
    v.is_tv = False
    v.playback_info = None
    v.intros = []
    v.intro_tried = True
    v._tracks_resolved = True
    media_source = {
        "Id": "m", "Path": "/silo/5.mkv", "Protocol": "Http",
        "SupportsDirectPlay": True, "SupportsDirectStream": True,
        "SupportsTranscoding": True, "TranscodingUrl": url,
        "MediaStreams": streams or [],
        "NixieSilo": dict({"delivery": "original_http", "planId": "p1",
                           "timelineOffsetSeconds": 0,
                           "canSeekAnywhere": True}, **(plan or {}))}
    media_source.update(source)
    v.media_source = media_source
    return v, ui


class RefreshStreamTest(SiloBridgeCase):
    """1.11.1 (BRIDGE.md section 7, "A stream link that runs out"): the plan's
    stream URL carries a signed reference that lives with its plan, and
    mpv's open GET can't take a new URL, so before it runs out the UI sends
    ``refresh_stream`` and the item restarts where the viewer is, asked as
    ``seek_reanchor``, paused again if it was. Anything not playing on that
    Silo session is left alone."""

    playing = PositionsTest.playing
    silo_plan = PositionsTest.silo_plan
    restarts = PositionsTest.restarts

    def refresh(self, session="s1"):
        return self.send("refresh_stream", {"playSessionId": session})

    def test_the_item_restarts_where_it_is_as_a_reanchor(self):
        pm, video = self.playing(3600.0, 400.0)
        self.silo_plan(video, 3600.0, canSeekAnywhere=True)
        answers = []
        seen = self.restarts(pm, lambda: answers.append(self.refresh()))
        self.assertEqual(answers[0]["result"], {"restarted": True})
        self.assertEqual(len(seen), 1)
        args, kwargs, operation = seen[0]
        self.assertEqual(args, (4000.0,))           # the item's position
        self.assertEqual(operation, "seek_reanchor")
        self.assertEqual(kwargs.get("no_initial_timeline"), True)
        self.assertEqual(video.silo_start_at, 4000.0)
        self.assertIsNone(video.silo_next_operation, "used once")
        self.assertFalse(pm._player.pause, "it was playing: it plays on")

    def test_a_paused_item_is_paused_again_after_its_restart(self):
        pm, video = self.playing(0.0, 120.0)
        self.silo_plan(video, 0.0, canSeekAnywhere=True)
        pm._player.pause = True
        seen = self.restarts(pm, self.refresh)
        self.assertEqual(len(seen), 1)
        self.assertTrue(pm._player.pause)
        # 1.21.1: held through the start (``stay_paused``), not played and
        # then paused again (tests/test_bridge_paused_restart.py)
        self.assertEqual(seen[0][1].get("stay_paused"), True)
        self.assertNotIn(("pause_if_playing",), pm.journal)

    def test_another_session_or_a_jellyfin_item_restarts_nothing(self):
        pm, video = self.playing(0.0, 120.0)
        answers = []
        # a Jellyfin item: no Silo plan
        seen = self.restarts(pm, lambda: answers.append(self.refresh()))
        self.assertEqual(seen, [])
        self.silo_plan(video, 0.0, canSeekAnywhere=True)
        seen = self.restarts(pm, lambda: answers.append(
            self.refresh("an-older-session")))
        self.assertEqual(seen, [])
        self.assertEqual([a["result"] for a in answers],
                         [{"restarted": False}, {"restarted": False}])
        self.assertEqual(self.code("refresh_stream", {}), "bad_args")

    def test_before_connect_it_is_not_connected(self):
        self.assertEqual(self.code("refresh_stream",
                                   {"playSessionId": "s1"}),
                         "not_connected")


class PausedEndTest(SiloBridgeCase):
    """1.12.2 hotfix (BRIDGE.md section 7, "A session Silo ended"): Silo ends
    a session that stays paused too long (410 playback_session_paused_timeout,
    answered not_found). The restart always played on, so a paused show
    started again by itself, unwatched (the owner's 6 Dec log: 7 times, once
    for 11 minutes). Now a paused player stays paused with no new session;
    Play or a seek opens one from the spot; a playing one restarts as
    before."""

    playing = PositionsTest.playing
    silo_plan = PositionsTest.silo_plan
    restarts = PositionsTest.restarts

    def paused_at(self, seconds, paused=True):
        pm, video = self.playing(0.0, seconds)
        self.silo_plan(video, 0.0, canSeekAnywhere=True)
        pm._player.pause = paused
        return pm, video

    def end(self, pm):
        """Silo ended s1: a progress answered not_found, handed on as the
        reporting thread does (`bridge_silo.watch_ended`)."""
        return self.restarts(
            pm, lambda: self.bridge._silo_session_ended(tb.A, "s1"))

    def outcomes(self):
        self.bridge._flush_reported()
        return [(m["data"]["playSessionId"], m["data"]["outcome"])
                for m in self.messages() if m.get("event") == "reported"]

    @staticmethod
    def new_session_on_restart(pm, video):
        """The UI's answer to the replan: a new start, a new session."""
        pm.on_negotiate = lambda: video.playback_info.update(
            PlaySessionId="s2")

    def test_paused_it_stays_paused_with_no_new_session_and_is_sent(self):
        pm, video = self.paused_at(754.0)
        self.assertEqual(self.end(pm), [], "no restart")
        self.assertTrue(pm._player.pause, "still paused on its frame")
        self.assertFalse(pm.should_send_timeline, "no more progress")
        self.assertEqual(self.outcomes(), [("s1", "sent")])
        # a second not_found (a report already on its way) does nothing
        self.assertEqual(self.end(pm), [])
        # leaving sends no Stopped to the ended session, and no second word
        self.assertTrue(self.send("stop")["ok"])
        pm.run_deferred()
        self.assertNotIn(("report_stopped", tb.A), pm.journal)
        self.assertEqual(self.outcomes(), [("s1", "sent")])

    def test_play_opens_a_new_session_at_the_spot_and_plays(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)
        seen = self.restarts(pm, lambda: self.send("unpause"))
        self.assertEqual(len(seen), 1)
        args, kwargs, _operation = seen[0]
        self.assertEqual(args, (754.0,))            # from the spot
        self.assertEqual(kwargs.get("no_initial_timeline"), True)
        self.assertEqual(video.playback_info["PlaySessionId"], "s2")
        self.assertFalse(pm._player.pause, "it plays")
        self.assertTrue(pm.should_send_timeline, "the new session reports")
        # the ended one keeps its one outcome: never "failed" for the restart
        self.assertEqual(self.outcomes(), [("s1", "sent")])
        # Play once more does nothing more: nothing is parked now
        self.assertEqual(self.restarts(pm, lambda: self.send("unpause")), [])

    def test_toggle_pause_plays_it_too(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)
        seen = self.restarts(pm, lambda: self.send("toggle_pause"))
        self.assertEqual(len(seen), 1)
        self.assertFalse(pm._player.pause)

    def test_mpvs_own_unpause_opens_a_new_session_too(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)
        pm._player.pause = False        # mpv's own key or bar
        obs = self.bridge._observe()
        seen = self.restarts(pm, lambda: self.bridge._parked_step(obs))
        self.assertEqual(len(seen), 1)
        self.assertEqual(video.playback_info["PlaySessionId"], "s2")

    def test_a_seek_opens_a_new_session_at_its_target_and_stays_paused(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)
        seen = self.restarts(pm, lambda: self.send(
            "seek", {"positionTicks": 1800 * 10 ** 7}))
        self.assertEqual(len(seen), 1)
        args, _kwargs, operation = seen[0]
        self.assertEqual(args, (1800.0,))
        self.assertEqual(operation, "seek_reanchor")
        self.assertTrue(pm._player.pause, "paused at the target")
        self.assertNotIn(("seek", 1800.0, True), pm.journal, "not mpv's")
        self.assertEqual(self.outcomes(), [("s1", "sent")])

    def test_a_relative_seek_does_too(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)
        seen = self.restarts(pm, lambda: self.send(
            "seek_relative", {"seconds": -10}))
        self.assertEqual([s[0] for s in seen], [(744.0,)])
        self.assertTrue(pm._player.pause)

    def test_a_reopen_that_finds_no_stream_stays_paused_and_tries_again(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        pm.next_play = "fail"           # the UI found no stream
        seen = self.restarts(pm, lambda: self.send("unpause"))
        self.assertEqual(len(seen), 1)
        self.assertEqual(video.playback_info["PlaySessionId"], "s1")
        self.assertTrue(pm._player.pause)
        self.assertFalse(pm.should_send_timeline)
        words = self.bridge.tracker._errors[-1]["message"]
        self.assertIn("could not open again from where it was paused",
                      words)
        self.assertTrue(words.endswith("Press Play to try again."), words)
        self.new_session_on_restart(pm, video)
        self.assertEqual(len(self.restarts(
            pm, lambda: self.send("unpause"))), 1)
        self.assertFalse(pm._player.pause)

    def test_play_after_a_change_on_a_parked_item_still_plays(self):
        """1.21.1 (the review): parked, the viewer changes the quality (or
        seeks), then presses Play before that restart has run. The restart
        opens the new session and ends paused (it began paused); the Play,
        answered ok, was then dropped: its reopen found another session and
        did nothing."""
        for change in ("quality", "seek"):
            with self.subTest(change=change):
                self.bridge._silo_restarted.clear()
                pm, video = self.paused_at(754.0)
                self.end(pm)
                self.new_session_on_restart(pm, video)

                def act():
                    if change == "quality":
                        self.assertTrue(self.send(
                            "set_quality", {"bitrate": 4000000})["ok"])
                    else:
                        self.assertTrue(self.send(
                            "seek", {"positionTicks": 9000000000})["ok"])
                    self.assertTrue(self.send("unpause")["ok"])

                seen = self.restarts(pm, act)
                self.assertEqual(len(seen), 1, "one new session")
                self.assertEqual(video.playback_info["PlaySessionId"], "s2")
                self.assertFalse(pm._player.pause, "Play was lost")

    def test_a_change_alone_on_a_parked_item_stays_paused(self):
        """... and with no Play, it stays paused on the new session."""
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)
        seen = self.restarts(pm, lambda: self.send(
            "set_quality", {"bitrate": 4000000}))
        self.assertEqual(len(seen), 1)
        self.assertTrue(pm._player.pause)

    # -- 1.22: Play then Pause before the reopen: the last one wins -----------

    def test_presses_before_the_reopen_runs_end_in_the_last_one(self):
        """The second press was swallowed (the reopen was under way), and
        the reopen then played."""
        for presses, paused in ((("toggle_pause", "toggle_pause"), True),
                                (("unpause", "pause"), True),
                                (("toggle_pause", "pause"), True),
                                (("unpause", "toggle_pause"), True),
                                (("unpause", "pause", "unpause"), False),
                                (("pause", "unpause"), False),
                                (("toggle_pause",) * 3, False)):
            with self.subTest(presses=presses):
                self.bridge._silo_restarted.clear()
                pm, video = self.paused_at(754.0)
                self.end(pm)
                self.new_session_on_restart(pm, video)

                def act():
                    for press in presses:
                        self.assertTrue(self.send(press)["ok"])

                seen = self.restarts(pm, act)
                self.assertEqual(len(seen), 1, "one new session")
                self.assertEqual(video.playback_info["PlaySessionId"], "s2")
                self.assertEqual(bool(pm._player.pause), paused)

    def test_a_press_while_the_new_session_opens_is_the_last_word(self):
        """... and one that lands while the reopen is negotiating."""
        for first, then, paused in (("unpause", "pause", True),
                                    ("unpause", "toggle_pause", True)):
            with self.subTest(then=then):
                self.bridge._silo_restarted.clear()
                pm, video = self.paused_at(754.0)
                self.end(pm)

                def negotiate():
                    self.assertTrue(self.elsewhere(then)["ok"])
                    video.playback_info.update(PlaySessionId="s2")

                pm.on_negotiate = negotiate
                seen = self.restarts(pm, lambda: self.send(first))
                self.assertEqual(len(seen), 1)
                self.assertEqual(video.playback_info["PlaySessionId"], "s2")
                self.assertEqual(bool(pm._player.pause), paused)

    def test_mpvs_own_unpause_while_silo_refuses_asks_once(self):
        """1.22 (the playback hunt's m3): unpaused from mpv's own keys while
        Silo gives no new session, it ran on with the monitor asking Silo
        again on every half-second sample. It is paused again, as its
        message says, and asked once."""
        pm, video = self.paused_at(754.0)
        self.end(pm)
        pm._player.pause = False        # mpv's own key or bar
        asks = 0
        for _ in range(10):
            pm.next_play = "fail"       # Silo refuses, every time
            obs = self.bridge._observe()
            asks += len(self.restarts(
                pm, lambda: self.bridge._parked_step(obs)))
        pm.next_play = "load"
        self.assertEqual(asks, 1, "Silo was asked on every sample")
        self.assertTrue(pm._player.pause, "it ran on with no session")
        self.assertEqual(video.playback_info["PlaySessionId"], "s1")
        # Play still opens one, once Silo answers
        self.new_session_on_restart(pm, video)
        self.assertEqual(len(self.restarts(
            pm, lambda: self.send("unpause"))), 1)
        self.assertFalse(pm._player.pause)
        self.assertEqual(video.playback_info["PlaySessionId"], "s2")

    def test_play_then_pause_after_a_change_ends_paused(self):
        """With 1.21.1's owed Play: a quality change, Play, then Pause,
        all before the change's restart has run."""
        pm, video = self.paused_at(754.0)
        self.end(pm)
        self.new_session_on_restart(pm, video)

        def act():
            self.assertTrue(self.send("set_quality",
                                      {"bitrate": 4000000})["ok"])
            self.assertTrue(self.send("unpause")["ok"])
            self.assertTrue(self.send("pause")["ok"])

        self.assertEqual(len(self.restarts(pm, act)), 1)
        self.assertTrue(pm._player.pause, "the Pause was lost")

    def test_a_stream_link_coming_due_restarts_nothing(self):
        pm, video = self.paused_at(754.0)
        self.end(pm)
        answers = []
        seen = self.restarts(pm, lambda: answers.append(self.send(
            "refresh_stream", {"playSessionId": "s1"})))
        self.assertEqual(seen, [])
        self.assertEqual(answers[0]["result"], {"restarted": False})
        self.assertTrue(pm._player.pause)

    def test_playing_it_restarts_and_plays_on_as_before(self):
        pm, video = self.paused_at(754.0, paused=False)
        self.new_session_on_restart(pm, video)
        seen = self.end(pm)
        self.assertEqual(len(seen), 1)
        self.assertFalse(pm._player.pause)
        self.assertEqual(video.playback_info["PlaySessionId"], "s2")
        self.assertTrue(pm.should_send_timeline)


class EndedSessionTriesAgainTest(SiloBridgeCase):
    """1.21.1 (the playback hunt's M5): Silo dropped the session (it
    restarted, or the network was away too long) and the restart's ask for a
    new plan failed too, Silo still busy. The session was marked handled
    before the restart was tried and never unmarked, so every later
    not_found was dropped: nothing more was saved for the rest of the
    viewing. A restart that leaves the ended session in place is tried
    again on a later not_found, at most every `Bridge.SILO_RETRY_S`."""

    playing = PositionsTest.playing
    silo_plan = PositionsTest.silo_plan
    restarts = PositionsTest.restarts

    def setUp(self):
        super().setUp()
        self.pm, self.video = self.playing(0.0, 754.0)
        self.silo_plan(self.video, 0.0, canSeekAnywhere=True)

    def end(self, session="s1"):
        return self.restarts(self.pm, lambda: self.bridge._silo_session_ended(
            tb.A, session))

    def later(self):
        """`SILO_RETRY_S` on (nothing to move when no retry is owed)."""
        retry = getattr(self.bridge, "_silo_retry", None)
        if retry is not None:
            self.bridge._silo_retry = (
                retry[0], time.monotonic() - 1.0) + tuple(retry[2:])

    def wait_now(self):
        """Seconds until the next try, from now (rounded)."""
        return round(self.bridge._silo_retry[1] - time.monotonic())

    def errors(self):
        """The ``error`` events of the tracker's next update."""
        return [d for n, d in self.bridge.tracker.update(
            self.bridge._observe()) if n == "error"]

    @staticmethod
    def silo_error(code, retry_after_ms=None, retryable=None):
        error, _ = bridge_silo.exception_for(code)
        error.bridge_call_code = code
        error.bridge_retry_after_ms = retry_after_ms
        error.bridge_retryable = retryable
        return error

    def test_a_restart_that_got_no_session_is_tried_again_later(self):
        self.pm.next_play = "fail"              # Silo busy: no new plan
        self.assertEqual(len(self.end()), 1)
        self.assertEqual(self.video.playback_info["PlaySessionId"], "s1")
        # the reports go on being answered not_found: not at once ...
        for _ in range(3):
            self.assertEqual(self.end(), [], "asked again within the wait")
        # ... but once the wait is over, and Silo answers now
        self.later()
        self.pm.on_negotiate = lambda: self.video.playback_info.update(
            PlaySessionId="s2")
        self.assertEqual(len(self.end()), 1, "never tried again")
        self.assertEqual(self.video.playback_info["PlaySessionId"], "s2")
        self.assertTrue(self.pm.should_send_timeline,
                        "progress goes on, on the new session")
        self.assertFalse(self.pm._player.pause)
        # a late not_found for the session it left restarts nothing
        self.later()
        self.assertEqual(self.end(), [])

    def test_while_silo_is_away_it_asks_less_and_less_often(self):
        """The review: one ask per wait, the waits 30, 60, 120, 240 s and
        then 300 s each, and the viewer told by the first failure only."""
        waits, notices = [], []
        self.errors()
        for _ in range(7):
            self.pm.next_play = "fail"
            self.assertEqual(len(self.end()), 1)
            self.assertEqual(self.end(), [], "asked again within the wait")
            waits.append(self.wait_now())
            notices.append(len(self.errors()))
            self.later()
        self.assertEqual(waits, [30, 60, 120, 240, 300, 300, 300])
        self.assertEqual(notices, [1, 0, 0, 0, 0, 0, 0],
                         "the same notice again on every try")

    # -- 1.22: the playback hunt's m1 ------------------------------------------

    def test_a_reopen_queued_behind_another_restart_does_nothing(self):
        """After a wake or an outage the ended session's restart and the
        silent stream's reopen can be queued back to back: the video
        restarted twice. The reopen is for the session it was asked for."""
        from jellyfin_mpv_shim import playback_stalls

        pm, video = self.pm, self.video
        pm.on_negotiate = lambda: video.playback_info.update(
            PlaySessionId="s2")

        def act():
            self.bridge._silo_session_ended(tb.A, "s1")
            self.assertEqual(self.bridge._stream_silent(1),
                             playback_stalls.ASKED)

        seen = self.restarts(pm, act)
        self.assertEqual(len(seen), 1, "the video restarted twice")
        self.assertEqual(video.playback_info["PlaySessionId"], "s2")
        # the control: with no other restart ahead of it, the reopen runs
        self.assertEqual(len(self.restarts(
            pm, lambda: self.bridge._stream_silent(2))), 1)

    def test_the_servers_own_wait_is_kept_when_longer(self):
        self.pm.next_play = self.silo_error(bridge_silo.BUSY, 90000)
        self.assertEqual(len(self.end()), 1)
        self.assertEqual(self.wait_now(), 90)
        self.later()
        self.pm.next_play = self.silo_error(bridge_silo.BUSY, 1000)
        self.assertEqual(len(self.end()), 1)
        self.assertEqual(self.wait_now(), 60, "the second wait is 60 s")

    def test_a_final_answer_from_the_new_plan_ends_the_tries(self):
        for code in (bridge_silo.UPDATE_REQUIRED, bridge_silo.NOT_FOUND):
            with self.subTest(code=code):
                self.bridge._silo_restarted.clear()
                self.bridge._silo_retry = None
                self.pm.next_play = self.silo_error(code)
                self.assertEqual(len(self.end()), 1)
                self.assertIsNone(self.bridge._silo_retry)
                for _ in range(3):
                    self.later()
                    self.assertEqual(self.end(), [], "asked again")

    def test_a_passing_refusal_is_asked_again_and_then_takes(self):
        # Silo coming up again refuses for want of room, then has it
        self.pm.next_play = self.silo_error(bridge_silo.REFUSED)
        self.assertEqual(len(self.end()), 1)
        self.assertIsNotNone(self.bridge._silo_retry)
        self.later()
        self.pm.on_negotiate = lambda: self.video.playback_info.update(
            PlaySessionId="s2")
        self.assertEqual(len(self.end()), 1)
        self.assertEqual(self.video.playback_info["PlaySessionId"], "s2")
        self.later()
        self.assertEqual(self.end(), [])

    # -- 1.22: `retryable`, the UI's word --------------------------------------

    def test_the_uis_no_ends_the_tries_whatever_the_code(self):
        for code in (bridge_silo.REFUSED, bridge_silo.BUSY, "a_new_code"):
            with self.subTest(code=code):
                self.bridge._silo_restarted.clear()
                self.bridge._silo_retry = None
                self.pm.next_play = self.silo_error(code, retryable=False)
                self.assertEqual(len(self.end()), 1)
                self.assertIsNone(self.bridge._silo_retry)
                for _ in range(3):
                    self.later()
                    self.assertEqual(self.end(), [], "asked again")

    def test_the_uis_yes_goes_on_whatever_the_code(self):
        for code in (bridge_silo.REFUSED, bridge_silo.NOT_FOUND,
                     bridge_silo.UPDATE_REQUIRED):
            with self.subTest(code=code):
                self.bridge._silo_restarted.clear()
                self.bridge._silo_retry = None
                self.pm.next_play = self.silo_error(code, retryable=True)
                self.assertEqual(len(self.end()), 1)
                self.assertEqual(self.wait_now(), 30)
                self.later()
                self.pm.next_play = "fail"
                self.assertEqual(len(self.end()), 1, "never asked again")

    def test_the_wait_starts_over_for_another_session(self):
        for _ in range(3):
            self.pm.next_play = "fail"
            self.end()
            self.later()
        self.video.playback_info.update(PlaySessionId="s7")
        self.pm.next_play = "fail"
        self.assertEqual(len(self.end("s7")), 1)
        self.assertEqual(self.wait_now(), 30)

    # -- 1.22: a later try asks in the background ------------------------------

    def test_a_later_try_does_not_show_opening_while_it_asks(self):
        self.assertEqual(self.state_while_asking("fail"), "opening",
                         "the first try is a restart like any other")
        for _ in range(3):
            self.later()
            self.assertEqual(self.state_while_asking("fail"), "playing",
                             "opening again on every try")
        self.assertIsNone(self.bridge._quiet_start, "left set")

    def test_a_later_try_that_gets_its_plan_shows_the_load(self):
        self.state_while_asking("fail")
        self.later()
        loading = []
        self.pm.on_load = lambda: loading.append(
            self.bridge.tracker.snapshot(self.bridge._observe())["state"])
        self.assertEqual(self.state_while_asking("load", new="s2"),
                         "playing")
        self.assertEqual(loading, ["opening"])
        self.assertIsNone(self.bridge._quiet_start)
        self.assertEqual(self.video.playback_info["PlaySessionId"], "s2")
        # and the next session's first try is shown as ever
        self.assertEqual(self.state_while_asking("load", "s2", new="s3"),
                         "opening")

    def test_a_restart_that_took_is_done_for_good(self):
        self.pm.on_negotiate = lambda: self.video.playback_info.update(
            PlaySessionId="s2")
        self.assertEqual(len(self.end()), 1)
        self.later()
        self.assertEqual(self.end(), [])

    def state_while_asking(self, outcome, ended="s1", new=None):
        """The state a sample reads while the restart for ``ended`` asks
        for its plan (``outcome``: what that ask then does; ``new``: the
        session its answer brings)."""
        seen = []

        def negotiate():
            seen.append(self.bridge.tracker.snapshot(
                self.bridge._observe())["state"])
            if new is not None:
                self.video.playback_info.update(PlaySessionId=new)

        self.pm.next_play = outcome
        self.pm.on_negotiate = negotiate
        self.end(ended)
        self.assertEqual(len(seen), 1, "the restart never asked")
        return seen[0]

    def test_one_parked_while_paused_is_not_tried_again(self):
        self.pm._player.pause = True
        self.assertEqual(self.end(), [])
        # a parked session is done: Play or a seek opens the next
        self.later()
        self.assertEqual(self.end(), [])
        self.assertTrue(self.pm._player.pause)


class MediaBranchTest(unittest.TestCase):
    def setUp(self):
        bridge_silo.REFUSED_CALLS.clear()
        self.addCleanup(proto._secrets.clear)

    def url(self, v):
        from jellyfin_mpv_shim import media

        with mock.patch.object(media.settings, "direct_paths", True), \
                mock.patch.object(media.settings, "remote_direct_paths",
                                  True), \
                mock.patch("os.path.isfile", return_value=True):
            v.map_streams()
            return v._get_url_from_source()

    def test_the_plans_url_is_played_as_given(self):
        v, _ = silo_video()
        url = self.url(v)
        self.assertEqual(url, "http://127.0.0.1:8290/api/v2/stream/s1?st=abc")
        self.assertNotIn("ApiKey", url)
        self.assertFalse(v.direct_path, "never the file's path")
        self.assertEqual((v.play_method, v.is_transcode),
                         ("DirectPlay", False))

    def test_a_root_relative_url_is_joined_to_the_server(self):
        v, _ = silo_video(url="/api/v2/playback/transcode/s1/master.m3u8"
                              "?st=abc")
        self.assertEqual(self.url(v), SILO_URL + "/api/v2/playback/transcode"
                         "/s1/master.m3u8?st=abc")

    def test_each_delivery_plays_as_the_contract_says(self):
        for delivery, method, transcode, title in (
                ("original_http", "DirectPlay", False, "Heat"),
                ("server_remux_progressive", "Remux", True, "Heat"),
                ("server_remux_hls", "Remux", True, "Heat"),
                ("server_transcode_hls", "Transcode", True,
                 "Heat (Transcode)")):
            with self.subTest(delivery=delivery):
                v, _ = silo_video({"delivery": delivery})
                self.url(v)
                self.assertEqual((v.play_method, v.is_transcode),
                                 (method, transcode))
                self.assertEqual(proto.play_method_name(v), {
                    "Remux": "DirectStream"}.get(method, method))
                self.assertEqual(v.get_proper_title(), title,
                                 "a remux is not called a transcode")

    def test_a_url_with_a_token_is_never_used_or_logged(self):
        for url in ("http://127.0.0.1:8290/api/v2/stream/s1?st=a&token=SECRET1",
                    "http://127.0.0.1:8290/api/v2/stream/s1?api_key=SECRET1",
                    "/api/v2/stream/s1?Token=SECRET1",
                    "ftp://127.0.0.1/x?st=a", "stream/s1?st=a", ""):
            with self.subTest(url=url):
                v, _ = silo_video(url=url)
                with self.assertLogs("bridge", "ERROR") as logged:
                    self.assertIsNone(self.url(v))
                self.assertNotIn("SECRET1", " ".join(logged.output))
                self.assertIsNone(v.silo_plan)

    def test_sidecars_are_used_as_given_and_one_with_a_token_dropped(self):
        streams = [
            {"Index": 3, "Type": "Subtitle", "DeliveryMethod": "External",
             "IsExternalUrl": True,
             "DeliveryUrl": SILO_URL + "/api/v2/stream/s1/subtitles/0.vtt"
                                       "?st=abc"},
            {"Index": 4, "Type": "Subtitle", "DeliveryMethod": "External",
             "IsExternalUrl": False,
             "DeliveryUrl": "/api/v2/stream/s1/subtitles/1.vtt?st=abc"},
            {"Index": 5, "Type": "Subtitle", "DeliveryMethod": "External",
             "IsExternalUrl": True,
             "DeliveryUrl": SILO_URL + "/sub.vtt?token=SECRET2"},
        ]
        v, _ = silo_video(streams=streams)
        with self.assertLogs("bridge", "ERROR"):
            self.url(v)
        self.assertEqual(v.subtitle_url, {
            3: SILO_URL + "/api/v2/stream/s1/subtitles/0.vtt?st=abc",
            4: SILO_URL + "/api/v2/stream/s1/subtitles/1.vtt?st=abc"})

    def test_the_plans_headers_are_safe_and_never_logged(self):
        v, _ = silo_video({"headers": {
            "X-Silo-Stream": "hdr-value-123456",
            "Authorization": "Bearer session-token-abcdef",
            "X-Profile-Token": "pin-proof-abcdef",
            "Cookie": "c=1"}})
        with self.assertLogs("bridge", "ERROR") as logged:
            self.url(v)
        self.assertEqual(v.silo_plan["headers"],
                         {"X-Silo-Stream": "hdr-value-123456"})
        for secret in ("session-token-abcdef", "pin-proof-abcdef"):
            self.assertNotIn(secret, " ".join(logged.output))
        # every value kept is redacted from now on, whatever logs it
        self.assertEqual(proto.redact("x hdr-value-123456 y"),
                         "x REDACTED y")

    def test_header_values_never_reach_the_log(self):
        """Every header value is a secret from the moment the answer
        arrives, the ones never handed to mpv too, and the decision log
        names the headers without their values."""
        from jellyfin_mpv_shim import media

        headers = {"Cookie": "cookie-secret-123456",
                   "X-Silo-Stream": "hdr-value-654321"}
        v, ui = silo_video({"headers": headers})
        source = dict(v.media_source)
        ui.answers["get_play_info"] = lambda args: {
            "PlaySessionId": "s1", "MediaSources": [dict(source)]}
        v.media_source = None
        with mock.patch.object(media.settings, "log_decisions", True), \
                mock.patch.object(media.conf, "any_segment_wanted",
                                  return_value=False), \
                mock.patch.object(media.intro_sources, "augment"), \
                mock.patch.object(media, "get_profile",
                                  return_value={"Name": "p"}):
            with self.assertLogs("media", "INFO") as logged:
                with self.assertLogs("bridge", "ERROR"):    # the Cookie
                    self.assertTrue(v.get_playback_url())
        raw = " ".join(logged.output)   # the records, before any redaction
        self.assertIn("Media Decision", raw)
        self.assertIn("X-Silo-Stream", raw)
        for value in headers.values():
            self.assertNotIn(value, raw)
            self.assertEqual(proto.redact("a %s b" % value), "a REDACTED b")
        self.assertEqual(v.silo_plan["headers"],
                         {"X-Silo-Stream": "hdr-value-654321"})
        # a Jellyfin answer logs exactly as before
        plain = {"MediaSources": [{"Id": "m", "Path": "/x"}]}
        self.assertIs(bridge_silo.for_log(plain), plain)

    def test_the_timeline_offset_is_kept_and_applied(self):
        from jellyfin_mpv_shim.media import Intro

        v, _ = silo_video({"timelineOffsetSeconds": 300.5})
        self.url(v)
        self.assertEqual(v.timeline_offset, 300.5)
        self.assertEqual(v.item_time(10.0), 310.5)
        self.assertEqual(v.stream_time(310.5), 10.0)
        self.assertEqual(v.stream_time(5.0), 0.0)
        self.assertIsNone(v.item_time(None))
        v.intros = [Intro("Intro", 305.0, 360.0)]
        self.assertIs(v.get_current_intro(10.0)[1], v.intros[0],
                      "mpv's 10 s is the item's 310.5 s")
        self.assertIsNone(v.get_current_intro(100.0)[1])
        for bad in ("12", None, float("nan"), True):
            with self.subTest(bad=bad):
                w, _ = silo_video({"timelineOffsetSeconds": bad})
                self.url(w)
                self.assertEqual(w.timeline_offset, 0.0)

    def test_a_jellyfin_video_is_untouched(self):
        self.assertEqual(bridge_silo.item_time(NS(), 5.0), 5.0)
        self.assertEqual(bridge_silo.stream_time(NS(timeline_offset=0), 5.0),
                         5.0)
        self.assertEqual(bridge_silo.item_time(mock.Mock(), 5.0), 5.0,
                         "a stand-in's offset is no number")
        from jellyfin_mpv_shim.media import Video

        self.assertIsNone(Video.silo_plan)
        self.assertEqual(Video.timeline_offset, 0.0)

    def test_the_ask_says_where_and_why(self):
        from jellyfin_mpv_shim import media

        v, ui = silo_video()
        source = dict(v.media_source)
        ui.answers["get_play_info"] = lambda args: {
            "PlaySessionId": "s%d" % len(ui.calls),
            "MediaSources": [dict(source)]}
        v.media_source = None
        v.silo_start_at = 300.0

        def negotiate():
            with mock.patch.object(media.conf, "any_segment_wanted",
                                   return_value=False), \
                    mock.patch.object(media.intro_sources, "augment"), \
                    mock.patch.object(media, "get_profile",
                                      return_value={"Name": "p"}):
                return v.get_playback_url()

        self.assertTrue(negotiate())
        first = ui.calls[-1]["args"]
        self.assertEqual(first["body"]["StartTimeTicks"], 3000000000)
        self.assertNotIn("replan", first, "a first start is a start")
        # a quality change, a track change, a failure tried again
        v.trs_ovr = (2000, False)
        negotiate()
        self.assertEqual(ui.calls[-1]["args"]["replan"],
                         {"playSessionId": "s1",
                          "operation": "quality_change"})
        v.aid = 3
        negotiate()
        self.assertEqual(ui.calls[-1]["args"]["replan"]["operation"],
                         "track_change")
        self.assertEqual(ui.calls[-1]["args"]["replan"]["playSessionId"],
                         "s2")
        negotiate()
        self.assertEqual(ui.calls[-1]["args"]["replan"]["operation"],
                         "failure_recovery")
        self.assertEqual(ui.ops(), ["get_play_info"] * 4,
                         "no other request: no close_transcode, no segments")
        # every ask says where the viewer is, restarts included
        self.assertEqual([c["args"]["body"]["StartTimeTicks"]
                          for c in ui.calls], [3000000000] * 4)

        # "play from the beginning" is a start at 0, never Silo's saved spot
        # (an ask with no start); so is a start that was never noted
        for start in (0.0, None):
            with self.subTest(start=start):
                w, wui = silo_video()
                wsource = dict(w.media_source)
                wui.answers["get_play_info"] = lambda args: {
                    "PlaySessionId": "z", "MediaSources": [dict(wsource)]}
                w.media_source = None
                if start is not None:
                    w.silo_start_at = start
                v, ui = w, wui
                self.assertTrue(negotiate())
                self.assertEqual(wui.calls[-1]["args"]["body"]
                                 ["StartTimeTicks"], 0)

    def test_an_audio_change_on_a_stream_silo_made_asks_again(self):
        """The shim's own rule for a transcode; subtitles are sidecars of
        the plan (or, with no URL, ``Encode``: a new plan to show them)."""
        streams = [
            {"Index": 3, "Type": "Subtitle", "DeliveryMethod": "External",
             "IsExternalUrl": True,
             "DeliveryUrl": SILO_URL + "/api/v2/stream/s1/subtitles/0.vtt"
                                       "?st=abc"},
            {"Index": 4, "Type": "Subtitle", "DeliveryMethod": "Encode"}]
        for delivery, restarts in (("original_http", False),
                                   ("server_remux_progressive", True),
                                   ("server_remux_hls", True),
                                   ("server_transcode_hls", True)):
            with self.subTest(delivery=delivery):
                v, _ = silo_video({"delivery": delivery}, streams=streams)
                self.url(v)
                self.assertEqual(v.set_streams(2, None), restarts)
                self.assertFalse(v.set_streams(2, None), "no change")
                self.assertFalse(v.set_streams(None, 3), "a sidecar: no")
                self.assertTrue(v.set_streams(None, 4), "no URL: a new plan")

    def test_trickplay_and_chapter_images_fetch_nothing(self):
        v, ui = silo_video()
        self.url(v)
        v.item["Chapters"] = [{"StartPositionTicks": 0, "Name": "a",
                               "ImageTag": "t"}]
        self.assertIsNone(v.get_bif())
        self.assertEqual(list(v.get_chapter_images()), [])
        self.assertEqual(list(v.get_hls_tile_images(320, 3)), [])
        self.assertEqual(ui.calls, [])
        self.assertEqual(list(bridge_silo.REFUSED_CALLS), [])

    def test_the_start_is_noted_for_a_silo_video_only(self):
        v, _ = silo_video()
        bridge_silo.note_start(v, 42.5)
        self.assertEqual(v.silo_start_at, 42.5)
        bridge_silo.note_start(v, None)
        self.assertEqual(v.silo_start_at, 0.0)
        other = NS(client=NS())
        bridge_silo.note_start(other, 42.5)
        self.assertFalse(hasattr(other, "silo_start_at"))


class LoadHeadersTest(SiloBridgeCase):
    """What the bridge's wrapper of the player's ``_load_url`` does with a
    plan's stream headers: keeps them from mpv (1.23.1: mpv sends a header
    on to a redirect's host), and, with the switch on, writes them for that
    file as it did before."""

    def _loads(self):
        self.connect_server()
        pm = self.runtime.pm
        loads = []

        def load_url(url, options):
            loads.append((url, list(pm._player.http_header_fields)))

        pm._load_url = load_url
        self.bridge._install_hooks()
        video = tb.FakeVideo(tb.A)
        video.silo_plan = {"headers": {"X-Silo-Stream": "v-123456"}}
        self.bridge._local.start = {"video": video}
        return pm, loads

    def test_the_headers_are_kept_from_mpv(self):
        pm, loads = self._loads()
        pm._player.http_header_fields = []      # as every start leaves it
        with self.assertLogs("bridge", "INFO") as logged:
            pm._load_url("http://h/s?st=1", {})
        self.assertEqual(loads, [("http://h/s?st=1", [])])
        said = " ".join(logged.output)
        self.assertIn("1 stream header(s); mpv is not handed them", said)
        self.assertNotIn("v-123456", said)
        self.assertNotIn("X-Silo-Stream", said)

    def test_the_headers_are_written_just_before_the_load(self):
        """The path behind `bridge_silo.PLAN_HEADERS_TO_MPV`, kept."""
        pm, loads = self._loads()
        with mock.patch.object(bridge_silo, "PLAN_HEADERS_TO_MPV", True), \
                self.assertLogs("bridge", "INFO") as logged:
            pm._load_url("http://h/s?st=1", {})
        self.assertEqual(loads, [("http://h/s?st=1",
                                  ["X-Silo-Stream: v-123456"])])
        self.assertNotIn("v-123456", " ".join(logged.output))
        # a Jellyfin item's load is untouched
        pm._player.http_header_fields = ["Authorization: x"]
        self.bridge._local.start = {"video": tb.FakeVideo(tb.B)}
        pm._load_url("http://jf/v", {})
        self.assertEqual(loads[-1], ("http://jf/v", ["Authorization: x"]))


# ---------------------------------------------------------------------------


class RedactionTest(unittest.TestCase):
    """Every pattern Silo adds (BRIDGE.md section 7, "Logging"): on Silo the
    backend is never handed a token, so these are the whole protection."""

    def setUp(self):
        self.addCleanup(proto._secrets.clear)

    def check(self, text, secret):
        out = proto.redact(text)
        self.assertNotIn(secret, out, text)
        self.assertIn("REDACTED", out)
        return out

    def test_signed_references_and_tokens_in_urls(self):
        for text, secret in (
                ("GET /api/v2/stream/s1?st=AbC.dEf-123", "AbC.dEf-123"),
                ("/x.m3u8?a=1&st=sig_value_1&b=2", "sig_value_1"),
                ("/artwork/k?exp=17&sig=deadbeef99", "deadbeef99"),
                ("/x?signature=Zm9vYmFy", "Zm9vYmFy"),
                ("/x?token=plain-token-77", "plain-token-77"),
                ("/x?Token=plain-token-78", "plain-token-78"),
                ("refresh_token=rt-12345678", "rt-12345678"),
                ("X-Profile-Token=pin-777777", "pin-777777")):
            with self.subTest(text=text):
                self.check(text, secret)

    def test_headers_quoted_pairs_and_bearer(self):
        for text, secret in (
                ("X-Profile-Token: pin-proof-1", "pin-proof-1"),
                ("{'X-Profile-Token': 'pin-proof-2'}", "pin-proof-2"),
                ('{"token": "tok-in-json-3"}', "tok-in-json-3"),
                ('{"st": "st-in-json-4"}', "st-in-json-4"),
                ('{"refresh_token": "rt-in-json-5"}', "rt-in-json-5"),
                ("Authorization: Bearer eyJhbGciOi.payload.sig",
                 "eyJhbGciOi"),
                ("failed with bearer abcdef0123456789 attached",
                 "abcdef0123456789")):
            with self.subTest(text=text):
                self.check(text, secret)

    def test_ordinary_words_stay(self):
        for text in ("first=1&last=2", "dist=3 list=4", "test=5",
                     '{"last": "kept"}', "position_seconds=12",
                     "the stream's start"):
            with self.subTest(text=text):
                self.assertEqual(proto.redact(text), text)

    def test_a_plans_header_values_are_secrets(self):
        kept = bridge_silo.note_plan({"headers": {"X-Stream-Key": "k-999999"}})
        self.assertEqual(kept, {"X-Stream-Key": "k-999999"})
        self.assertEqual(proto.redact("value k-999999 seen"),
                         "value REDACTED seen")

    def test_a_server_call_line_never_carries_a_token(self):
        """The bridge writes nothing of a Silo session's: the forwarder's
        args are the shim's own ids and bodies (BRIDGE.md section 7)."""
        client, ui, _ = forwarder({"get_item": {"Id": ITEM}})
        client.jellyfin.get_item(ITEM)
        line = proto.encode_message({"event": "server_call",
                                     "data": ui.calls[0]})
        for word in (b"Token", b"accessToken", b"Authorization", b"Bearer"):
            self.assertNotIn(word, line)


# ---------------------------------------------------------------------------


class CoverageTest(unittest.TestCase):
    """Every ``client.jellyfin.<name>(`` the shim makes in a module bridge
    mode can reach is forwarded, answered here, or refused on purpose -- a
    new one fails here until it is decided (docs/testing.md section 4)."""

    #: Modules bridge mode never runs: the library browser, downloads, the
    #: standalone client manager, SyncPlay, bulk subtitles, MPRIS.
    NOT_IN_BRIDGE = ("mpvtk_browser", "sync", "clients.py", "syncplay.py",
                     "bulk_subtitle.py", "mpris.py", "bridge_http.py",
                     "bridge_silo.py")

    #: Reached in bridge mode and refused on Silo on purpose (BRIDGE.md
    #: section 7): a photo's URL (Silo has none), SyncPlay (not with the mpv
    #: player in v1; the OSC's SyncPlay menu included) and the Jellyfin
    #: user check (`verify_client` asks `fetch_user` on Silo).
    REFUSED_ON_PURPOSE = {"artwork", "download_url", "reset_queue_sync_play",
                          "get_sync_play", "join_sync_play",
                          "leave_sync_play", "_http"}

    def test_every_call_is_decided(self):
        calls = set()
        pattern = re.compile(r"\.jellyfin\.([A-Za-z_]+)\(")
        for folder, _dirs, files in os.walk(SHIM):
            rel = os.path.relpath(folder, SHIM)
            if rel.split(os.sep)[0] in self.NOT_IN_BRIDGE:
                continue
            for name in files:
                if not name.endswith(".py") or name in self.NOT_IN_BRIDGE:
                    continue
                with open(os.path.join(folder, name), encoding="utf-8") as f:
                    calls.update(pattern.findall(f.read()))
        decided = {n for n in vars(bridge_silo.SiloForwarder)
                   if not n.startswith("_")}
        undecided = calls - decided - self.REFUSED_ON_PURPOSE
        self.assertEqual(undecided, set(),
                         "decide these for Silo in bridge_silo.SiloForwarder")
        self.assertIn("get_play_info", calls, "the scan found the shim's calls")

    def test_the_player_names_the_wrappers_stand_on(self):
        with open(os.path.join(SHIM, "player.py"), encoding="utf-8") as f:
            source = f.read()
        self.assertIn("def _load_url(self, url, options):", source)
        self.assertIn("def _apply_resume_offset(self, offset, video=None):",
                      source)


if __name__ == "__main__":
    unittest.main()
