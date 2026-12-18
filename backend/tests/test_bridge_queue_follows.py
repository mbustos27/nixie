"""Nixie 1.13 (the start stream): an episode starts before the UI has read
its series' episodes. ``play`` goes out with the episode alone and says
``queueFollows``; the rest of the queue comes with ``set_queue`` (BRIDGE.md
section 4). Here: what the backend takes and refuses, the queue put around
the item playing with no restart, the ``next`` event's ``queueFollows`` and
the bar's Next meanwhile, no earlier episodes put in by the backend, and a
move made before the rest came -- the bridge's ``next``/``previous``, the
shim's own bar and keys, an end with auto play on -- waiting for it, at most
`QUEUE_FOLLOW_WAIT`, and let go at once by a stop or another play.

Driven with test_bridge's stand-ins (nothing imports ``player``)."""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import threading
import time
import unittest
from unittest import mock

# The module, not its classes: a TestCase imported by name would run twice.
from tests import test_bridge as tb

from jellyfin_mpv_shim import bridge as bridge_mod  # noqa: E402
from jellyfin_mpv_shim import media  # noqa: E402
from jellyfin_mpv_shim.conf import settings  # noqa: E402

A, B, C = tb.A, tb.B, tb.C
D = "d" * 32


class FakeMedia(tb.FakeQueue):
    """`media.Media` as far as this reaches: the queue, ``seq``, the flags,
    and the real `replace_queue` and `publish_queue`, run on this stand-in
    (so the in-place update and its flags are the shim's own)."""

    def __init__(self, ids, seq=0):
        super().__init__(ids, seq)
        self.has_next = seq < len(ids) - 1
        self.has_prev = seq > 0
        self.client = None
        self.user_id = None

    publish_queue = media.Media.publish_queue
    replace_queue = media.Media.replace_queue

    def ids(self):
        return [q["Id"] for q in self.queue]


class QueueFollowsTest(tb.BridgeCase):
    def setUp(self):
        super().setUp()
        # What the shim's play_next/play_prev found when the bridge's hook
        # let them run: the queue around the item, and whether it had a next
        # (a previous). Patched before the connect installs the hooks, so
        # these are the "originals" the hooks call.
        self.moves = moves = []
        #: kind ("next", "previous", "end") -> what that move then does to
        #: the player (`advance_to`): none by default
        self.on_move = on_move = {}

        def mover(kind, flag):
            def move(pm):
                video = pm._video
                parent = getattr(video, "parent", None)
                moves.append((kind, parent.ids() if parent else None,
                              getattr(parent, "seq", None),
                              getattr(parent, flag, None)))
                if kind in on_move:
                    on_move[kind](pm)
            return move

        def finished(pm, has_lock, epoch=None):
            # the end of the item: what the shim's auto-advance found
            parent = getattr(pm._video, "parent", None)
            moves.append(("end", parent.ids() if parent else None,
                          getattr(parent, "seq", None),
                          getattr(parent, "has_next", None)))
            if "end" in on_move:
                on_move["end"](pm)

        for name, fn in (("play_next", mover("next", "has_next")),
                         ("play_prev", mover("previous", "has_prev")),
                         ("finished_callback", finished)):
            patcher = mock.patch.object(tb.FakePM, name, fn)
            patcher.start()
            self.addCleanup(patcher.stop)
        self.connect_server()
        self.pm = self.runtime.pm
        self.runtime.start_playback = self.start_playback
        #: False: the next start fails before its item plays.
        self.starts = True

    def start_playback(self, client, user_id, request):
        # As the shim's: a Media of the play's queue, its item played.
        self.runtime.journal.append(("start_playback", request["itemIds"]))
        if not self.starts:
            return False
        ids, seq = request["itemIds"], request["startIndex"]
        self.pm.play(tb.FakeVideo(ids[seq], client=client,
                                  parent=FakeMedia(ids, seq)))
        return True

    def play(self, item=A, follows=True):
        args = {"itemIds": [item]}
        if follows:
            args["queueFollows"] = True
        self.assertTrue(self.send("play", args)["ok"])
        self.run_plays()
        return self.pm._video

    def set_queue(self, ids, index):
        answer = self.send("set_queue", {"itemIds": ids, "index": index})
        self.assertTrue(answer["ok"], answer)
        return answer["result"]["accepted"]

    def following(self):
        """The ``next`` event a tick would send now (the last one sent if
        nothing changed)."""
        self.bridge.tracker.update(self.bridge._observe())
        self.bridge._push_offer()
        return self.bridge.tracker.following()

    def bar_next(self):
        return [c[2] for c in self.pm._player.commands
                if c[:2] == ("set", "user-data/fluentfin/next")][-1]

    def in_background(self, target):
        worker = threading.Thread(target=target, daemon=True)
        worker.start()
        return worker

    def plays(self):
        """The play worker on a thread of its own, through what is queued
        now (a move that waits holds it)."""
        return self.in_background(self.run_plays)

    @staticmethod
    def advance_to(item):
        """What a move's start does to the player: ``item`` plays, from the
        same queue, under a new epoch."""
        def advance(pm):
            with pm._lock:
                parent = pm._video.parent
                pm._video = tb.FakeVideo(item, client=pm._video.client,
                                         parent=parent)
                pm._play_epoch += 1
        return advance

    def held_after_its_wait(self, why, until):
        """`_await_follow` as it is, but the move named ``why`` then waits
        for ``until`` (set when the other move has gone): which of two moves
        woken by the same set_queue gets the player's lock first."""
        real = self.bridge._await_follow

        def await_follow(pm, reason):
            follow = real(pm, reason)
            if reason == why:
                until.wait(5)
            return follow
        return mock.patch.object(self.bridge, "_await_follow", await_follow)

    # -- taken and refused --------------------------------------------------

    def test_not_connected(self):
        self.bridge.connected = False
        self.assertEqual(self.code("set_queue", {"itemIds": [A], "index": 0}),
                         "not_connected")

    def test_the_rest_goes_around_the_item_playing_with_no_restart(self):
        a = self.play()
        entry = a.parent.queue[0]
        before = self.runtime.journal.count(("play", A))
        self.assertTrue(self.set_queue([C, A, B, D], 1))
        self.run_plays()
        self.assertIs(self.pm._video, a, "the same item plays on")
        self.assertEqual(a.parent.ids(), [C, A, B, D])
        self.assertEqual(a.parent.seq, 1)
        self.assertIs(a.parent.queue[1], entry, "its own entry kept")
        self.assertTrue(a.parent.has_next and a.parent.has_prev)
        ids = [q["PlaylistItemId"] for q in a.parent.queue]
        self.assertEqual(len(set(ids)), 4, "each entry its own playlist id")
        self.assertEqual(self.runtime.journal.count(("play", A)), before,
                         "no restart")
        self.assertNotIn(("report_stopped", A), self.runtime.journal)

    def test_the_rest_turns_keep_open_on_so_the_end_of_the_item_is_seen(self):
        # The 1.15.0 bug: the start (the item alone) sent keep-open off, and
        # the rest of the queue did not turn it on. mpv then unloaded the
        # file at its end: no eof-reached, so no next episode.
        a = self.play()
        handle = self.pm._player
        self.assertFalse(handle.keep_open, "the item alone: nothing next")
        self.assertTrue(self.set_queue([A, B, C], 0))
        self.run_plays()
        self.assertTrue(a.parent.has_next)
        self.assertTrue(handle.keep_open, "a next item now: hold the end")

    def test_ids_compare_without_case_or_dashes(self):
        a = self.play(tb.DASHED_N)
        self.assertTrue(self.set_queue([A, tb.DASHED], 1))
        self.run_plays()
        self.assertEqual(a.parent.ids(), [A, tb.DASHED_N])

    def test_refused_when_no_play_waits_for_one(self):
        cases = {
            "a play without queueFollows": lambda: self.play(follows=False),
            "the rest came already": lambda: (
                self.play(), self.set_queue([A, B], 0), self.run_plays()),
            "a stop since": lambda: (
                self.play(), self.send("stop"), self.pm.run_deferred()),
            "another play since": lambda: (
                self.play(), self.play(C, follows=False)),
        }
        for why, setup in cases.items():
            with self.subTest(why):
                setup()
                video = self.pm._video
                before = video.parent.ids() if video is not None else None
                self.assertFalse(self.set_queue([D, A], 1))
                self.run_plays()
                if video is not None:
                    self.assertEqual(video.parent.ids(), before,
                                     "nothing changed")

    def test_refused_when_its_item_is_not_the_plays(self):
        a = self.play()
        self.assertFalse(self.set_queue([A, B], 1))
        self.run_plays()
        self.assertEqual(a.parent.ids(), [A])
        self.assertTrue(self.set_queue([A, B], 0), "the right one still is")

    def test_the_item_alone_ends_the_wait(self):
        # the UI could not read the rest: [id], 0
        a = self.play()
        self.assertTrue(self.following().get("queueFollows"))
        self.assertTrue(self.set_queue([A], 0))
        self.run_plays()
        self.assertEqual(a.parent.ids(), [A])
        self.assertNotIn("queueFollows", self.following())
        self.assertFalse(self.bridge._queue_follows(a))

    def test_a_play_that_never_started_takes_none(self):
        self.starts = False
        self.assertTrue(self.send("play", {"itemIds": [A],
                                           "queueFollows": True})["ok"])
        self.assertTrue(self.set_queue([A, B], 0),
                        "taken: its start was still under way")
        self.run_plays()
        self.assertIsNone(self.pm._video)
        self.assertTrue(self.bridge._follow.done, "and never to be put in")

    def test_put_in_behind_a_start_still_under_way(self):
        # the UI's set_queue can come before the play's start has run
        self.assertTrue(self.send("play", {"itemIds": [A],
                                           "queueFollows": True})["ok"])
        self.assertTrue(self.set_queue([A, B, C], 0))
        self.run_plays()                    # the start, then the rest
        self.assertEqual(self.pm._video.parent.ids(), [A, B, C])

    # -- what the UI and the bar are told meanwhile -------------------------

    def test_the_next_event_says_the_rest_is_coming_then_names_it(self):
        with mock.patch.object(settings, "auto_play", True):
            self.play()
            self.assertEqual(self.following(),
                             {"itemId": A, "autoPlay": False,
                              "queueFollows": True})
            self.assertEqual(self.bar_next(), "1", "the bar's Next is on")
            self.assertTrue(self.set_queue([C, A, B], 1))
            self.run_plays()
            self.assertEqual(self.following(),
                             {"itemId": A, "nextItemId": B,
                              "previousItemId": C, "autoPlay": True})
            self.assertEqual(self.bar_next(), "1")

    def test_a_play_without_it_is_as_before(self):
        self.play(follows=False)
        self.assertEqual(self.following(), {"itemId": A, "autoPlay": False})
        self.assertEqual(self.bar_next(), "")

    def test_no_earlier_episodes_are_put_in_for_the_uis_queue(self):
        a = self.play()
        self.bridge._emit_tick(self.bridge._observe())
        self.assertEqual(self.runtime.__dict__.get("widened"), None,
                         "the UI sends the rest, earlier episodes too")
        self.set_queue([A], 0)
        self.run_plays()
        self.bridge._emit_tick(self.bridge._observe())
        self.assertEqual(self.runtime.__dict__.get("widened"), None)
        self.assertIs(self.pm._video, a)
        self.play(B, follows=False)
        self.bridge._emit_tick(self.bridge._observe())
        self.assertEqual(self.runtime.widened, [B], "as before for others")

    def test_the_wait_has_a_bound_and_a_late_rest_is_still_taken(self):
        with mock.patch.object(bridge_mod, "QUEUE_FOLLOW_WAIT", 0.3):
            a = self.play()
            self.assertTrue(self.following().get("queueFollows"))
            self.assertTrue(self.send("next")["ok"])
            began = time.monotonic()
            self.run_plays()                # waits out the 0.3 s
            self.assertGreaterEqual(time.monotonic() - began, 0.25)
            self.assertEqual(self.moves, [("next", [A], 0, False)])
            self.assertNotIn("queueFollows", self.following(),
                             "no longer said once it has passed")
            self.assertTrue(self.set_queue([A, B], 0), "still taken")
            self.run_plays()
            self.assertEqual(a.parent.ids(), [A, B])
            self.assertEqual(self.following()["nextItemId"], B)

    # -- a move before the rest came ----------------------------------------

    def test_a_next_before_the_rest_waits_for_it_then_moves_on(self):
        self.play()
        self.assertTrue(self.send("next")["ok"])
        worker = self.plays()
        time.sleep(0.3)
        self.assertTrue(worker.is_alive(), "the next waits")
        self.assertEqual(self.moves, [])
        self.assertTrue(self.set_queue([C, A, B], 1))
        worker.join(5)
        self.assertFalse(worker.is_alive())
        self.assertEqual(self.moves, [("next", [C, A, B], 1, True)])
        self.run_plays()                    # set_queue's own turn: nothing
        self.assertEqual(self.pm._video.parent.ids(), [C, A, B])

    def test_a_previous_before_the_rest_waits_for_it_too(self):
        self.play()
        self.assertTrue(self.send("previous")["ok"])
        worker = self.plays()
        time.sleep(0.2)
        self.assertTrue(worker.is_alive())
        self.assertTrue(self.set_queue([C, A], 1))
        worker.join(5)
        self.assertEqual(self.moves, [("previous", [C, A], 1, True)])

    def test_the_shims_own_bar_and_keys_wait_too(self):
        # they call play_next/play_prev on the player manager themselves
        self.play()
        worker = self.in_background(self.pm.play_next)
        time.sleep(0.2)
        self.assertTrue(worker.is_alive())
        self.assertTrue(self.set_queue([A, B], 0))
        worker.join(5)
        self.assertEqual(self.moves, [("next", [A, B], 0, True)])

    def test_a_stop_or_a_play_lets_a_waiting_next_go_at_once(self):
        for then in ("stop", "play"):
            with self.subTest(then=then):
                del self.moves[:]
                a = self.play()
                self.assertTrue(self.send("next")["ok"])
                worker = self.plays()
                time.sleep(0.2)
                self.assertTrue(worker.is_alive())
                began = time.monotonic()
                if then == "stop":
                    self.assertTrue(self.send("stop")["ok"])
                else:
                    self.assertTrue(self.send("play", {"itemIds": [C]})["ok"])
                worker.join(5)
                self.assertFalse(worker.is_alive())
                self.assertLess(time.monotonic() - began, 3)
                self.assertEqual(self.moves, [],
                                 "the next was for the play let go")
                self.assertEqual(a.parent.ids(), [A], "nothing put in")
                self.assertFalse(self.set_queue([A, B], 0),
                                 "and none taken after")
                self.run_plays()
                self.pm.run_deferred()
                self.assertEqual(a.parent.ids(), [A])

    def test_the_end_of_the_item_waits_only_with_auto_play_on(self):
        # and only the end of what plays now: a stale one (an earlier epoch)
        # held the shim's action thread until a newer play's rest came
        self.play()
        now = self.pm._play_epoch
        for auto, epoch, waits in ((True, now, True), (True, now - 1, False),
                                   (False, now, False)):
            with self.subTest(auto_play=auto, epoch=epoch - now):
                with mock.patch.object(settings, "auto_play", auto), \
                        mock.patch.object(self.bridge, "_await_follow",
                                          return_value=None) as w:
                    self.pm.finished_callback(False, epoch)
                self.assertEqual(w.call_args_list,
                                 [mock.call(self.pm, "The end of the item")]
                                 if waits else [])

    def test_an_end_with_auto_play_waits_for_the_rest(self):
        with mock.patch.object(settings, "auto_play", True):
            self.play()
            worker = self.in_background(
                lambda: self.pm.finished_callback(True, self.pm._play_epoch))
            time.sleep(0.2)
            self.assertTrue(worker.is_alive(), "the end waits")
            self.assertEqual(self.moves, [])
            self.assertTrue(self.set_queue([A, B], 0))
            worker.join(5)
            self.assertFalse(worker.is_alive())
            self.assertEqual(self.moves, [("end", [A, B], 0, True)],
                             "in before the end goes on to the next")

    # -- a next and the end, woken by the same rest -------------------------

    def test_an_end_that_went_first_leaves_a_waiting_next_nothing_to_do(self):
        # the item ends while the rest is coming, and Next was pressed
        # meanwhile: the end's auto-advance gets the lock first (A to B);
        # the next, from B, played C, B getting Playing and Stopped at once
        with mock.patch.object(settings, "auto_play", True):
            self.play()
            self.on_move["end"] = self.advance_to(B)
            ended = threading.Event()
            epoch = self.pm._play_epoch
            with self.held_after_its_wait("A next", ended):
                self.assertTrue(self.send("next")["ok"])
                nxt = self.plays()
                end = self.in_background(lambda: (
                    self.pm.finished_callback(True, epoch), ended.set()))
                time.sleep(0.3)
                self.assertTrue(nxt.is_alive() and end.is_alive(),
                                "both wait")
                self.assertTrue(self.set_queue([A, B, C], 0))
                end.join(5)
                nxt.join(5)
            self.assertFalse(nxt.is_alive() or end.is_alive())
            self.assertEqual(self.moves, [("end", [A, B, C], 0, True)],
                             "B plays, and no next from it")
            self.assertEqual(self.pm._video.item_id, B)

    def test_a_next_that_went_first_leaves_a_waiting_end_nothing_to_do(self):
        with mock.patch.object(settings, "auto_play", True):
            self.play()
            self.on_move["next"] = self.advance_to(B)
            moved = threading.Event()
            epoch = self.pm._play_epoch
            with self.held_after_its_wait("The end of the item", moved):
                self.assertTrue(self.send("next")["ok"])
                end = self.in_background(
                    lambda: self.pm.finished_callback(True, epoch))
                nxt = self.in_background(
                    lambda: (self.run_plays(), moved.set()))
                time.sleep(0.3)
                self.assertTrue(nxt.is_alive() and end.is_alive(),
                                "both wait")
                self.assertTrue(self.set_queue([A, B, C], 0))
                nxt.join(5)
                end.join(5)
            self.assertFalse(nxt.is_alive() or end.is_alive())
            self.assertEqual(self.moves, [("next", [A, B, C], 0, True)],
                             "B plays, and the end of A goes no further")
            self.assertEqual(self.pm._video.item_id, B)


if __name__ == "__main__":
    unittest.main()
