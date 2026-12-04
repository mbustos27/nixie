"""1.10 silo (B3): Silo's own markers (BRIDGE.md section 4 ``set_markers``;
section 5 ``segments`` with ``source: "silo"``): the args, the precedence
(Silo first; a learned rule yields, a marked one keeps the part), a late
marker, the held markers at an item's start, and the command over the
bridge with test_bridge's stand-ins (nothing imports ``player``)."""

# Run as a script, this is what puts the repo root on sys.path -- without
# it `jellyfin_mpv_shim` resolves to whatever is pip-installed. A no-op
# under `discover`; tests/test_module_paths.py is the guard.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import unittest

# The module, not its classes: a TestCase imported by name would run twice.
from tests import test_bridge_skip as tbs

from jellyfin_mpv_shim import bridge_protocol as proto  # noqa: E402
from jellyfin_mpv_shim import conf, intro_sources, silo_markers  # noqa: E402
from jellyfin_mpv_shim import skip_rules  # noqa: E402

T = 10_000_000
SERIES = tbs.SERIES
ACCOUNT = tbs.ACCOUNT
ITEM = "e" * 32


class Seg:
    def __init__(self, type, start, end, source="server"):
        self.type, self.start, self.end, self.source = type, start, end, source
        self.has_triggered = False


def make(t, s, e, so):
    return Seg(t, s, e, so)


SOURCE = "src-" + ITEM


class Vid:
    def __init__(self, intros=(), item_id=ITEM, source=None):
        self.item_id = item_id
        self.media_source = {"Id": source or "src-" + item_id}
        self.item = {"Id": item_id, "SeriesId": SERIES, "Type": "Episode",
                     "ParentIndexNumber": 1, "RunTimeTicks": 1400 * T,
                     "SeriesName": "Shadows"}
        self.intros = list(intros)


def kinds(video):
    return sorted((s.type, s.source) for s in video.intros)


class Settings(unittest.TestCase):
    def setUp(self):
        saved = {k: getattr(conf.settings, k) for k in (
            "segment_intro", "segment_outro", "segment_recap",
            "segment_preview", "segment_commercial")}
        self.addCleanup(lambda: [setattr(conf.settings, k, v)
                                 for k, v in saved.items()])
        for k in saved:
            setattr(conf.settings, k, "ask")
        silo_markers.clear()
        self.addCleanup(silo_markers.clear)


class Args(unittest.TestCase):
    def ok(self, **marker):
        base = {"type": "Intro", "startTicks": 10 * T, "endTicks": 40 * T}
        base.update(marker)
        return {"itemId": ITEM.upper(), "mediaSourceId": SOURCE,
                "markers": [base]}

    def test_the_shape(self):
        out = proto.validate_set_markers({
            "itemId": "EEEEEEEE-EEEE-EEEE-EEEE-EEEEEEEEEEEE",
            "mediaSourceId": " 0300000000000000000000000000000f ",
            "markers": [
                {"type": "Intro", "startTicks": 10 * T, "endTicks": 40 * T,
                 "by": "manual"},
                {"type": "Outro", "startTicks": 1300 * T,
                 "endTicks": 1400 * T}]})
        self.assertEqual(out, {
            "itemId": ITEM, "mediaSourceId": "0300000000000000000000000000000f",
            "markers": [("Intro", 10.0, 40.0, "manual"),
                        ("Outro", 1300.0, 1400.0, "found")]})
        self.assertEqual(proto.validate_set_markers(
            {"itemId": ITEM, "mediaSourceId": SOURCE, "markers": []})[
                "markers"], [])

    def test_bad_args(self):
        two = self.ok()
        two["markers"].append(dict(two["markers"][0]))
        for args in ({}, {"itemId": ITEM, "mediaSourceId": SOURCE},
                     {"itemId": "nope", "mediaSourceId": SOURCE,
                      "markers": []},
                     {"itemId": ITEM, "markers": []},
                     {"itemId": ITEM, "mediaSourceId": "", "markers": []},
                     {"itemId": ITEM, "mediaSourceId": "x" * 129,
                      "markers": []},
                     {"itemId": ITEM, "mediaSourceId": 5, "markers": []},
                     {"itemId": ITEM, "mediaSourceId": SOURCE, "markers": {}},
                     {"itemId": ITEM, "mediaSourceId": SOURCE, "markers": [5]},
                     {"itemId": ITEM, "mediaSourceId": SOURCE, "markers": [dict(
                         type="Intro", startTicks=0, endTicks=T)] * 9},
                     self.ok(type="Commercial"), self.ok(type="intro"),
                     self.ok(by="someone"), self.ok(startTicks=-1),
                     self.ok(endTicks=10 * T), self.ok(endTicks=5 * T),
                     self.ok(startTicks=1.5), self.ok(startTicks=True),
                     self.ok(endTicks=2 ** 63), two):
            with self.assertRaises(proto.BridgeError, msg=args) as raised:
                proto.validate_set_markers(args)
            self.assertEqual(raised.exception.code, proto.BAD_ARGS, args)

    def test_segment_list_says_who_set_it_for_silo_only(self):
        out = proto.segment_list([
            ("Intro", 1, 2, "ask", "silo", {"by": "manual"}),
            ("Outro", 3, 4, "ask", "silo", {"by": "bogus"}),
            ("Recap", 5, 6, "ask", "server", {"by": "manual"})])
        self.assertEqual(out[0]["source"], "silo")
        self.assertEqual(out[0]["by"], "manual")
        self.assertNotIn("by", out[1])
        self.assertNotIn("by", out[2])
        self.assertNotIn("ruleId", out[0])


class Precedence(Settings):
    def test_silo_takes_the_place_of_every_automatic_source(self):
        video = Vid([Seg("Intro", 12, 41), Seg("Outro", 1300, 1400,
                                               "chapters"),
                     Seg("Recap", 0, 30, "online"),
                     Seg("Commercial", 600, 620, "chapters")])
        learned = Seg("Intro", 5, 40, "learned")
        video.intros.append(learned)
        changed = silo_markers.apply(video, make, [
            ("Intro", 10.0, 40.0, "found"), ("Outro", 1290.0, 1400.0,
                                              "manual")])
        self.assertTrue(changed)
        self.assertEqual(kinds(video), [
            ("Commercial", "chapters"), ("Intro", "silo"), ("Outro", "silo"),
            ("Recap", "online")])
        intro, = [s for s in video.intros if s.type == "Intro"]
        self.assertEqual((intro.start, intro.end, intro.by),
                         (10.0, 40.0, "found"))

    def test_a_second_set_replaces_the_first(self):
        video = Vid()
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        silo_markers.apply(video, make, [("Intro", 11.0, 41.0, "manual")])
        intro, = video.intros
        self.assertEqual((intro.start, intro.by), (11.0, "manual"))

    def test_types_set_to_off_are_left_out(self):
        conf.settings.segment_recap = "off"
        video = Vid()
        silo_markers.apply(video, make, [("Recap", 0.0, 30.0, "found"),
                                         ("Preview", 1380.0, 1400.0,
                                          "found")])
        self.assertEqual(kinds(video), [("Preview", "silo")])

    def test_a_learned_rule_yields_and_a_marked_one_keeps_the_part(self):
        store = skip_rules.SkipStore()
        key = ACCOUNT + ":" + SERIES
        store.add_rule(key, "start", 9, 41, origin="learned")
        store.add_rule(key, "end", 100, 0, origin="marked")
        video = Vid()
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found"),
                                         ("Outro", 1300.0, 1400.0, "found")])
        skip_rules.add_rules(video, make, key, store)
        # the learned rule over Silo's intro is not listed; the marked one
        # over the credits takes them (Silo's is what it took over)
        self.assertEqual(kinds(video), [("Intro", "silo"), ("Outro", "rule")])
        rule, = [s for s in video.intros if s.source == "rule"]
        self.assertEqual(rule.replaced.source, "silo")
        self.assertEqual(skip_rules.taken_over(video.intros), [rule.replaced])

    def test_silo_arriving_after_the_rules(self):
        """A read that comes once the item plays: a learned rule that had
        taken the server's intro goes, a marked one keeps the credits."""
        store = skip_rules.SkipStore()
        key = ACCOUNT + ":" + SERIES
        store.add_rule(key, "start", 9, 41, origin="learned")
        store.add_rule(key, "end", 100, 0, origin="marked")
        video = Vid([Seg("Intro", 10, 40), Seg("Outro", 1300, 1400)])
        skip_rules.add_rules(video, make, key, store)
        self.assertEqual(kinds(video), [("Intro", "rule"), ("Outro", "rule")])
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found"),
                                         ("Outro", 1300.0, 1400.0, "found")])
        self.assertEqual(kinds(video), [("Intro", "silo"), ("Outro", "rule")])
        marked, = [s for s in video.intros if s.source == "rule"]
        self.assertEqual(marked.replaced.source, "silo")

    def test_a_marked_extra_over_a_silo_intro_becomes_the_intro(self):
        store = skip_rules.SkipStore()
        key = ACCOUNT + ":" + SERIES
        store.add_rule(key, "start", 9, 41, origin="marked")
        video = Vid()
        skip_rules.add_rules(video, make, key, store)
        self.assertEqual(kinds(video), [("Commercial", "rule")])
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        self.assertEqual(kinds(video), [("Intro", "rule")])

    def test_a_rule_over_little_of_it_leaves_both(self):
        store = skip_rules.SkipStore()
        key = ACCOUNT + ":" + SERIES
        store.add_rule(key, "start", 0, 12, origin="learned")
        video = Vid()
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        skip_rules.add_rules(video, make, key, store)
        self.assertEqual(kinds(video), [("Commercial", "rule"),
                                        ("Intro", "silo")])

    def test_learned_ranges_fill_what_silo_lacks(self):
        """A title Silo has no intro for still skips once Nixie learned it."""
        store = skip_rules.SkipStore()
        item = Vid().item
        store.learn_intro(skip_rules.show_key(item, ACCOUNT), 1, 30.0, 95.0)
        saved = skip_rules.current_account()
        skip_rules.set_account(ACCOUNT)
        self.addCleanup(skip_rules.set_account, saved)
        silo_markers.hold(ACCOUNT, ITEM, [("Outro", 1300.0, 1400.0,
                                           "found")], SOURCE)
        video = Vid()
        intro_sources.augment(video, make, store)
        self.assertEqual(kinds(video), [("Intro", "learned"),
                                        ("Outro", "silo")])
        # and where Silo has the intro, the learned guess is not offered
        silo_markers.hold(ACCOUNT, ITEM, [("Intro", 31.0, 96.0, "found")],
                          SOURCE)
        video = Vid()
        intro_sources.augment(video, make, store)
        self.assertEqual(kinds(video), [("Intro", "silo")])

    def test_an_empty_set_takes_silos_segments_away_and_what_they_outranked_comes_back(self):
        """The review's Major 1: what came last is Silo's whole say."""
        server = Seg("Intro", 12, 42)
        video = Vid([server, Seg("Outro", 1300, 1400, "chapters")])
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found"),
                                         ("Outro", 1290.0, 1400.0, "found")])
        self.assertEqual(kinds(video), [("Intro", "silo"), ("Outro", "silo")])
        self.assertTrue(silo_markers.apply(video, make, [
            ("Outro", 1290.0, 1400.0, "found")]))
        self.assertEqual(kinds(video), [("Intro", "server"), ("Outro", "silo")])
        self.assertIn(server, video.intros)
        self.assertTrue(silo_markers.apply(video, make, []))
        self.assertEqual(kinds(video), [("Intro", "server"),
                                        ("Outro", "chapters")])
        self.assertFalse(silo_markers.apply(video, make, []))

    def test_the_same_set_again_changes_nothing_and_keeps_what_was_skipped(self):
        video = Vid()
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        first = video.intros[0]
        first.has_triggered = True
        late = Seg("Intro", 0, 100, "chapters")    # read while they arrived
        video.intros.append(late)
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        self.assertEqual(video.intros, [first])
        self.assertTrue(first.has_triggered)
        self.assertIn(late, first.outranked)

    def test_a_learned_always_rule_keeps_skipping_by_itself_under_silo(self):
        """The review's Minor 7: Silo's marker takes the part, the viewer's
        "always" stays; forgetting the rule gives the part its type's own
        action again."""
        store = skip_rules.SkipStore()
        key = ACCOUNT + ":" + SERIES
        rule = store.add_rule(key, "start", 9, 41, "always", origin="learned")
        video = Vid()
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        skip_rules.add_rules(video, make, key, store)
        intro, = video.intros
        self.assertEqual((intro.source, intro.action), ("silo", "always"))
        # the rule there first, Silo's marker after: the same
        video = Vid()
        skip_rules.add_rules(video, make, key, store)
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        intro, = video.intros
        self.assertEqual((intro.source, intro.action), ("silo", "always"))
        # forgotten: refresh_rules takes the lent action back first
        store.forget(ACCOUNT, SERIES, rule)
        silo_markers.release_rule_actions(video.intros)
        skip_rules.add_rules(video, make, key, store)
        self.assertIsNone(video.intros[0].action)

    def test_the_online_answer_yields_to_silo(self):
        video = Vid()
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")])
        self.assertFalse(intro_sources.apply_online(video, make, "Intro",
                                                    8.0, 42.0))
        self.assertEqual(kinds(video), [("Intro", "silo")])


class Late(Settings):
    def test_a_marker_past_its_start_is_not_skipped_by_itself(self):
        video = Vid()
        silo_markers.apply(video, make, [
            ("Recap", 0.0, 20.0, "found"), ("Intro", 30.0, 60.0, "found"),
            ("Outro", 1300.0, 1400.0, "found")], position=31.5)
        triggered = {s.type: s.has_triggered for s in video.intros}
        self.assertEqual(triggered, {"Recap": True, "Intro": True,
                                     "Outro": False})

    def test_at_the_start_nothing_is_late(self):
        for position in (None, 0.0, 0.9):
            video = Vid()
            silo_markers.apply(video, make, [("Recap", 0.0, 20.0, "found")],
                               position=position)
            self.assertFalse(video.intros[0].has_triggered, position)

    def test_a_part_already_skipped_stays_skipped(self):
        skipped = Seg("Intro", 10, 40)
        skipped.has_triggered = True
        video = Vid([skipped])
        silo_markers.apply(video, make, [("Intro", 10.0, 40.0, "found")],
                           position=5.0)
        self.assertTrue(video.intros[0].has_triggered)


class Held(Settings):
    def test_per_account_and_version_and_capped(self):
        silo_markers.hold("a", ITEM, [("Intro", 1.0, 2.0, "found")], "V-1")
        self.assertIsNone(silo_markers.held("b", ITEM, "V-1"))
        self.assertIsNone(silo_markers.held("a", ITEM, "V-2"))
        self.assertEqual(silo_markers.held("a", ITEM.upper(), "v1"),
                         [("Intro", 1.0, 2.0, "found")])
        for n in range(silo_markers.HELD):
            silo_markers.hold("a", "%032x" % n, [], "V-1")
        self.assertIsNone(silo_markers.held("a", ITEM, "V-1"),
                          "the oldest goes")
        self.assertEqual(silo_markers.held("a", "%032x" % 1, "V-1"), [])

    def test_another_versions_markers_never_apply(self):
        """The review's Major 1: a film's cuts have their own credits."""
        saved = skip_rules.current_account()
        skip_rules.set_account(ACCOUNT)
        self.addCleanup(skip_rules.set_account, saved)
        silo_markers.hold(ACCOUNT, ITEM, [("Outro", 6720.0, 7200.0, "found")],
                          "version-1")
        longer = Vid([Seg("Outro", 7920, 8400)], source="version-2")
        intro_sources.augment(longer, make, skip_rules.SkipStore())
        self.assertEqual([(s.start, s.source) for s in longer.intros
                          if s.type == "Outro"], [(7920, "server")])
        first = Vid([Seg("Outro", 6700, 7200)], source="VERSION-1")
        intro_sources.augment(first, make, skip_rules.SkipStore())
        self.assertEqual([(s.start, s.source) for s in first.intros
                          if s.type == "Outro"], [(6720.0, "silo")])

    def test_augment_lays_the_held_markers_first(self):
        saved = skip_rules.current_account()
        skip_rules.set_account(ACCOUNT)
        self.addCleanup(skip_rules.set_account, saved)
        silo_markers.hold(ACCOUNT, ITEM, [("Intro", 10.0, 40.0, "manual")],
                          SOURCE)
        video = Vid([Seg("Intro", 12, 42)])
        video.item["Chapters"] = [
            {"Name": "Opening", "StartPositionTicks": 60 * T},
            {"Name": "A", "StartPositionTicks": 150 * T}]
        intro_sources.augment(video, make, skip_rules.SkipStore())
        self.assertEqual(kinds(video), [("Intro", "silo")])
        # another account's are not this one's
        skip_rules.set_account("s:" + "02" * 16)
        video = Vid([Seg("Intro", 12, 42)])
        intro_sources.augment(video, make, skip_rules.SkipStore())
        self.assertEqual(kinds(video), [("Intro", "server")])


class OverTheBridge(tbs.SkipBridgeCase):
    def setUp(self):
        super().setUp()
        silo_markers.clear()
        self.addCleanup(silo_markers.clear)
        saved = (conf.settings.segment_intro, conf.settings.segment_outro)
        self.addCleanup(lambda: (setattr(conf.settings, "segment_intro",
                                         saved[0]),
                                 setattr(conf.settings, "segment_outro",
                                         saved[1])))
        conf.settings.segment_intro = "ask"
        conf.settings.segment_outro = "ask"

    MARKERS = [{"type": "Intro", "startTicks": 10 * T, "endTicks": 40 * T,
                "by": "manual"}]

    def mark(self, item=ITEM, markers=None, source=None):
        return self.send("set_markers", {
            "itemId": item, "mediaSourceId": source or "src-" + item,
            "markers": self.MARKERS if markers is None else markers})

    def test_not_connected_before_args(self):
        self.assertEqual(self.code("set_markers", {"x": 1}), "not_connected")

    def test_bad_args_once_connected(self):
        self.connect_server()
        self.assertEqual(self.code("set_markers", {"itemId": ITEM}),
                         "bad_args")

    def test_while_playing_they_apply_now(self):
        from jellyfin_mpv_shim.media import Intro

        self.connect_server()
        pm, video = self.play_episode(ITEM, 12.0)
        video.intros[:] = [Intro("Intro", 12.0, 42.0, "server")]
        self.tick()
        answer = self.mark(ITEM.upper(), source=("src-" + ITEM).upper())
        self.assertEqual(answer.get("result"), {}, answer)
        pm.run_deferred()
        data, = [d for n, d in self.tick() if n == "segments"]
        self.assertEqual(data["segments"], [{
            "type": "Intro", "startTicks": 10 * T, "endTicks": 40 * T,
            "action": "ask", "source": "silo", "by": "manual"}])
        self.assertEqual(data["current"], 0)
        # Skip skips Silo's part
        self.assertEqual(self.send("skip_segment")["result"],
                         {"skipped": True})
        pm.run_deferred()
        self.assertIn(("seek", 40.0, "absolute"), pm._player.commands)

    def test_another_items_are_held_for_its_start(self):
        self.connect_server()
        pm, video = self.play_episode(ITEM, 12.0)
        other = "f" * 32
        self.assertEqual(self.mark(other)["result"], {})
        pm.run_deferred()
        self.assertNotIn("silo", [s.source for s in video.intros])
        pm, video = self.play_episode(other, 0.0)
        self.assertEqual(kinds(video), [("Intro", "silo")])

    def test_during_a_start_the_outgoing_items_position_is_not_late(self):
        """mpv's position can still be the item before's while this one
        opens: a marker that arrives then is not taken as passed (an
        "always" intro of this item is still skipped)."""
        self.connect_server()
        conf.settings.segment_intro = "always"
        pm, video = self.play_episode(ITEM, 1300.0)   # the last item's
        pm._start_in_progress = True
        try:
            self.mark()
            pm.run_deferred()
        finally:
            pm._start_in_progress = False
        intro, = [s for s in video.intros if s.source == "silo"]
        self.assertFalse(intro.has_triggered)

    def test_markers_that_come_mid_load_after_its_segments_were_read(self):
        """The review's Major 2, in the real order: the start reads the
        segments (augment) with nothing held yet, the markers come while it
        loads (the item opening, the last one still playing), then it plays:
        they are laid over."""
        from jellyfin_mpv_shim import intro_sources
        from jellyfin_mpv_shim.media import Intro

        self.connect_server()
        pm, _last = self.play_episode("f" * 32, 1300.0)
        video = tbs.episode_video(ITEM)
        intro_sources.augment(video, Intro, self.store)
        self.assertNotIn("silo", [s.source for s in video.intros])
        self.bridge.opening = video
        pm._start_in_progress = True
        try:
            self.assertEqual(self.mark()["result"], {})
            pm.run_deferred()
        finally:
            pm._start_in_progress = False
            self.bridge.opening = None
        intro, = [s for s in video.intros if s.source == "silo"]
        self.assertFalse(intro.has_triggered, "nothing of it had passed")
        # and when they come before the item is opening at all: laid over once
        # its start is done
        later = tbs.episode_video("d" * 32)
        intro_sources.augment(later, Intro, self.store)
        self.mark("d" * 32)
        pm.run_deferred()
        self.assertNotIn("silo", [s.source for s in later.intros])
        pm.play(later)
        pm.run_deferred()
        self.assertIn("silo", [s.source for s in later.intros])

    def test_another_versions_markers_are_held_not_laid(self):
        self.connect_server()
        pm, video = self.play_episode(ITEM, 5.0)
        self.mark(source="another-cut")
        pm.run_deferred()
        self.assertNotIn("silo", [s.source for s in video.intros])

    def test_an_empty_set_takes_silos_intro_away_while_it_plays(self):
        from jellyfin_mpv_shim.media import Intro

        self.connect_server()
        pm, video = self.play_episode(ITEM, 5.0)
        video.intros[:] = [Intro("Intro", 12.0, 42.0, "server")]
        self.mark()
        pm.run_deferred()
        self.assertEqual([s.source for s in video.intros], ["silo"])
        self.mark(markers=[])
        pm.run_deferred()
        self.assertEqual([s.source for s in video.intros], ["server"])

    def test_a_late_always_intro_does_not_jump(self):
        self.connect_server()
        conf.settings.segment_intro = "always"
        pm, video = self.play_episode(ITEM, 25.0)
        pm.run_deferred()       # its start is done (`after_start`: none held)
        self.mark()
        pm.run_deferred()
        intro, = [s for s in video.intros if s.source == "silo"]
        self.assertTrue(intro.has_triggered)


if __name__ == "__main__":
    unittest.main()
