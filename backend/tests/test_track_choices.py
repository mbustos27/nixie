"""Nixie 1.12.3 (the play stream): the viewer's track choices kept across
restarts (BRIDGE.md section 4, "Kept track choices"; `track_choices`).

The owner: "save subtitles on/off between program restarts". The store on
its own, then through the bridge with test_bridge's stand-ins (nothing
imports ``player``): a pick kept, a restart (a new store on the same file
and a new bridge), a title without the language, a profile switch,
Settings clearing it, and both ways a pick arrives (``set_subtitle``, the
UI's menu and C; the shim's own menu calling ``set_streams``)."""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import json
import os
import re
import threading
import time
import unittest
from unittest import mock

# The module, not its classes: a TestCase imported by name would run twice.
from tests import test_bridge as tb
from tests import test_bridge_silo as tbs
from tests._tmpdirs import tmpfile

from jellyfin_mpv_shim import bridge_protocol as proto  # noqa: E402
from jellyfin_mpv_shim import skip_rules, track_choices  # noqa: E402
from jellyfin_mpv_shim.track_choices import TrackChoices  # noqa: E402

SERIES = "cd" * 16
USER = tb.SERVER["user"]["id"]
OTHER_USER = "fedcba9876543210fedcba9876543210"
ACCOUNT = skip_rules.account_key("S", USER)
EP1, EP2, FILM = "1" * 32, "2" * 32, "3" * 32


def _streams(subtitles=("eng", "jpn"), audio=("jpn", "eng")):
    streams = [{"Index": 0, "Type": "Video", "Codec": "h264"}]
    index = 1
    for lang in audio:
        streams.append({"Index": index, "Type": "Audio", "Language": lang,
                        "Codec": "aac", "DisplayTitle": lang.upper()})
        index += 1
    for lang in subtitles:
        streams.append({"Index": index, "Type": "Subtitle", "Language": lang,
                        "Codec": "subrip", "DisplayTitle": lang.upper()})
        index += 1
    return streams


def _forced_streams(forced=("jpn", "eng")):
    """A film with Japanese (1) and English (2) audio, full English (10) and
    Japanese (11) subtitles, and forced ones (21, 22, ...) in ``forced``."""
    streams = [{"Index": 0, "Type": "Video", "Codec": "h264"},
               {"Index": 1, "Type": "Audio", "Language": "jpn"},
               {"Index": 2, "Type": "Audio", "Language": "eng"},
               {"Index": 10, "Type": "Subtitle", "Language": "eng",
                "Codec": "subrip", "DisplayTitle": "English"},
               {"Index": 11, "Type": "Subtitle", "Language": "jpn",
                "Codec": "subrip", "DisplayTitle": "Japanese"}]
    for n, lang in enumerate(forced):
        streams.append({"Index": 21 + n, "Type": "Subtitle", "Language": lang,
                        "Codec": "subrip", "IsForced": True,
                        "DisplayTitle": lang.upper() + " Forced"})
    return streams


def _english_film():
    """`_forced_streams` with English audio only, and an English forced
    track (21)."""
    return [s for s in _forced_streams(forced=("eng",))
            if not (s["Type"] == "Audio" and s["Language"] == "jpn")]


def _index(streams, kind, lang):
    return next(s["Index"] for s in streams
                if s["Type"] == kind and s.get("Language") == lang)


class TrackVideo(tb.FakeVideo):
    """`media.Video` as the kept choices read it: the item's own source
    (`source_for_track_rules`) and the rule step (`resolve_tracks_for_
    negotiation`), which here decides nothing."""

    def __init__(self, item_id, streams, series=SERIES, aid=None, sid=None,
                 explicit=False):
        super().__init__(item_id, name="Ep", aid=aid, sid=sid)
        source = {"Id": "src-" + item_id, "MediaStreams": streams}
        self.item = {"Id": item_id, "Name": "Ep",
                     "Type": "Episode" if series else "Movie",
                     "RunTimeTicks": 100, "MediaSources": [source]}
        if series:
            self.item["SeriesId"] = series
        # the negotiated source (the same here)
        self.media_source = source
        self.explicit_tracks = explicit
        self.resolved = 0

    def source_for_track_rules(self):
        return self.media_source

    def resolve_tracks_for_negotiation(self):
        self.resolved += 1


class PickPM(tb.FakePM):
    """`PlayerManager` whose `set_streams` writes the pick as
    `Video.set_streams` does (no restart), and whose play() records the
    tracks it was handed -- what the negotiation posts."""

    def __init__(self, journal):
        super().__init__(journal)
        self.handed = []

    def play(self, video, *args, **kwargs):
        self.handed.append((video.item_id, video.aid, video.sid))
        return super().play(video, *args, **kwargs)

    def set_streams(self, aid, sid):
        with self._lock:
            self._note("set_streams", aid, sid)
            video = self._video
            if video is None:
                return
            if aid is not None:
                video.aid = aid
            if sid is not None:
                video.sid = sid
            video.explicit_tracks = True


class PickRuntime(tb.FakeRuntime):
    """Plays the ``play``'s item as the shim's start does: a new video,
    ``is_initial_play``, an explicit pick only with both indices."""

    def __init__(self, videos):
        super().__init__()
        self.videos = videos

    def start_player(self, window, defer_surface=False):
        result = super().start_player(window, defer_surface)
        pm = PickPM(self.journal)
        pm._player._force_window = self.pm._player._force_window
        self.pm = pm
        return result

    def start_playback(self, client, user_id, request):
        self.journal.append(("start_playback", request["itemIds"]))
        item_id = request["itemIds"][request["startIndex"]]
        aid, sid = request["audioStreamIndex"], request["subtitleStreamIndex"]
        video = self.videos[item_id]()
        if aid is not None and sid is not None:
            video.aid, video.sid, video.explicit_tracks = aid, sid, True
        elif sid is not None:
            video.sid = sid
        video.client = client
        self.pm.play(video, 0, is_initial_play=True)
        return True


class StoreTest(unittest.TestCase):
    def setUp(self):
        self.path = tmpfile(track_choices.CHOICES_FILE)
        self.store = TrackChoices(self.path)

    def restart(self):
        return TrackChoices(self.path)

    def test_off_is_kept_across_a_restart(self):
        self.store.keep_subtitles(ACCOUNT, None, None, "Default")
        kept = self.restart().subtitles(ACCOUNT, "Default")
        self.assertEqual((kept["on"], kept["language"]), (False, None))

    def test_on_keeps_the_language_of_the_track_turned_on(self):
        streams = _streams()
        source = {"MediaStreams": streams}
        described = track_choices.describe(
            source, _index(streams, "Subtitle", "jpn"), "Subtitle")
        self.store.keep_subtitles(ACCOUNT, SERIES, described, "Default")
        kept = self.restart().subtitles(ACCOUNT, "Default")
        self.assertEqual((kept["on"], kept["language"]), (True, "jpn"))
        show = self.restart().show(ACCOUNT, SERIES, "Default")
        self.assertEqual(show["subtitle"]["language"], "jpn")

    def test_another_profile_has_its_own(self):
        self.store.keep_subtitles(ACCOUNT, None, None)
        other = skip_rules.account_key("S", OTHER_USER)
        self.assertIsNone(self.restart().subtitles(other))
        self.assertIsNone(self.restart().subtitles(
            skip_rules.account_key("T", USER)), "another server")

    def test_another_subtitles_mode_drops_it(self):
        self.store.keep_subtitles(ACCOUNT, SERIES, None, "Default")
        self.store.keep_audio(ACCOUNT, SERIES, {"language": "jpn", "rel": 0})
        self.assertIsNone(self.store.subtitles(ACCOUNT, "Smart"))
        self.assertIsNone(self.store.show(ACCOUNT, SERIES, "Smart")["subtitle"])
        self.assertEqual(self.store.show(ACCOUNT, SERIES, "Smart")["audio"]
                         ["language"], "jpn", "the audio stays")
        # dropped for good, also under the first mode again
        self.assertIsNone(self.restart().subtitles(ACCOUNT, "Default"))
        # an unknown mode (an older UI) drops nothing
        self.store.keep_subtitles(ACCOUNT, None, None, "Default")
        self.assertIsNotNone(self.store.subtitles(ACCOUNT, None))

    def test_forget_subtitles_keeps_the_audio(self):
        self.store.keep_subtitles(ACCOUNT, SERIES, None, "Default")
        self.store.keep_audio(ACCOUNT, SERIES, {"language": "jpn", "rel": 0})
        self.assertTrue(self.store.forget_subtitles(ACCOUNT))
        fresh = self.restart()
        self.assertIsNone(fresh.subtitles(ACCOUNT, "Default"))
        show = fresh.show(ACCOUNT, SERIES, "Default")
        self.assertIsNone(show["subtitle"])
        self.assertEqual(show["audio"]["language"], "jpn")
        self.assertFalse(fresh.forget_subtitles(ACCOUNT), "nothing left")

    def test_an_unreadable_file_starts_over_and_keeps_a_copy(self):
        with open(self.path, "w", encoding="utf-8") as handle:
            handle.write("{not json")
        self.assertIsNone(self.restart().subtitles(ACCOUNT))
        self.assertTrue(os.path.exists(self.path + ".corrupt"))

    def test_a_read_error_keeps_what_is_kept_and_writes_nothing(self):
        # the review (1.12.3): one read error (a lock another program held)
        # was taken for a bad file: every account's choices went, and the
        # next save wrote only the new one over them
        other = skip_rules.account_key("S", OTHER_USER)
        self.store.keep_subtitles(ACCOUNT, SERIES, None, "Default")
        self.store.keep_subtitles(other, None, None, "Default")
        with open(self.path, encoding="utf-8") as handle:
            before = handle.read()
        reader = self.restart()
        self.assertIsNotNone(reader.subtitles(ACCOUNT, "Default"))
        stamp = os.stat(self.path).st_mtime_ns
        os.utime(self.path, ns=(stamp + 10 ** 9, stamp + 10 ** 9))
        third = skip_rules.account_key("T", USER)
        with mock.patch.object(track_choices, "open", create=True,
                               side_effect=PermissionError(13, "locked")):
            with self.assertLogs("track_choices", "WARNING"):
                kept = reader.subtitles(ACCOUNT, "Default")
            reader.keep_subtitles(third, None, None, "Default")
        self.assertIsNotNone(kept, "the cache stays")
        self.assertFalse(os.path.exists(self.path + ".corrupt"))
        with open(self.path, encoding="utf-8") as handle:
            self.assertEqual(handle.read(), before, "nothing written over")
        # read again once it can be: the file's, both accounts
        fresh = self.restart()
        self.assertIsNotNone(fresh.subtitles(ACCOUNT, "Default"))
        self.assertIsNotNone(fresh.subtitles(other, "Default"))

    def test_a_bad_part_drops_only_itself(self):
        good = skip_rules.account_key("S", OTHER_USER)
        data = {"version": 1, "accounts": {
            ACCOUNT: {"subtitles": {"on": False, "mode": "Default", "at": 1},
                      "shows": ["not", "a", "map"]},
            good: {"subtitles": {"on": True, "language": "jpn", "at": 1},
                   "shows": {SERIES: {"audio": {"language": "jpn", "rel": 0},
                                      "subtitle": "bad"},
                             "x" * 32: 7}},
        }}
        with open(self.path, "w", encoding="utf-8") as handle:
            json.dump(data, handle)
        fresh = self.restart()
        self.assertEqual(fresh.subtitles(ACCOUNT, "Default")["on"], False,
                         "its profile-wide choice, with its shows dropped")
        self.assertEqual(fresh.subtitles(good)["language"], "jpn")
        show = fresh.show(good, SERIES)
        self.assertEqual((show["audio"]["language"], show["subtitle"]),
                         ("jpn", None))
        self.assertFalse(os.path.exists(self.path + ".corrupt"))

    def test_the_file_holds_no_title_and_no_address(self):
        streams = _streams()
        described = track_choices.describe(
            {"MediaStreams": streams}, _index(streams, "Subtitle", "eng"),
            "Subtitle")
        self.store.keep_subtitles(ACCOUNT, SERIES, described, "Default")
        with open(self.path, encoding="utf-8") as handle:
            text = handle.read()
        data = json.loads(text)
        self.assertEqual(list(data["accounts"]), [ACCOUNT])
        for word in ("http", "jf.example", "Name", "Path", "Ep"):
            self.assertNotIn(word, text)

    def test_shows_are_bounded(self):
        ticks = iter(range(1000, 2000))
        store = TrackChoices(self.path, clock=lambda: next(ticks))
        with mock.patch.object(track_choices, "MAX_SHOWS", 3):
            for n in range(5):
                store.keep_audio(ACCOUNT, "%032x" % n,
                                 {"language": "eng", "rel": 0})
            fresh = self.restart()
            fresh._load()
            shows = fresh._accounts[ACCOUNT]["shows"]
        self.assertEqual(len(shows), 3)
        self.assertNotIn("%032x" % 0, shows, "the oldest went")


class ApplyTest(unittest.TestCase):
    """`apply_kept` on a play's first item."""

    def setUp(self):
        self.store = TrackChoices()

    def video(self, streams=None, series=SERIES, **kw):
        return TrackVideo(EP1, streams or _streams(), series=series, **kw)

    def test_off_starts_off(self):
        self.store.keep_subtitles(ACCOUNT, None, None)
        video = self.video(series=None)
        self.assertEqual(track_choices.apply_kept(video, ACCOUNT, None,
                                                  self.store),
                         ["subtitles off"])
        self.assertEqual(video.sid, -1)
        self.assertEqual(video.resolved, 1, "the rule ran first")

    def test_on_starts_in_that_language(self):
        self.store.keep_subtitles(ACCOUNT, None, {"language": "jpn",
                                                  "rel": 1})
        streams = _streams(subtitles=("eng", "fre", "jpn"))
        video = self.video(streams, series=None)
        track_choices.apply_kept(video, ACCOUNT, None, self.store)
        self.assertEqual(video.sid, _index(streams, "Subtitle", "jpn"))

    def test_a_title_without_the_language_keeps_the_modes_pick(self):
        self.store.keep_subtitles(ACCOUNT, None, {"language": "jpn",
                                                  "rel": 1})
        video = self.video(_streams(subtitles=("eng", "fre")), series=None)
        self.assertEqual(track_choices.apply_kept(video, ACCOUNT, None,
                                                  self.store), [])
        self.assertIsNone(video.sid, "the server's default decides")

    def test_the_flags_of_the_track_turned_on_pick_among_one_language(self):
        streams = _streams(subtitles=("eng",))
        streams.append({"Index": 9, "Type": "Subtitle", "Language": "eng",
                        "IsHearingImpaired": True, "DisplayTitle": "SDH"})
        self.store.keep_subtitles(ACCOUNT, None, {
            "language": "eng", "hearingImpaired": True, "rel": 0})
        video = self.video(streams, series=None)
        track_choices.apply_kept(video, ACCOUNT, None, self.store)
        self.assertEqual(video.sid, 9)

    def test_an_explicit_pick_wins(self):
        self.store.keep_subtitles(ACCOUNT, SERIES, None)
        video = self.video(sid=3, aid=1, explicit=True)
        self.assertEqual(track_choices.apply_kept(video, ACCOUNT, None,
                                                  self.store), [])
        self.assertEqual((video.aid, video.sid), (1, 3))

    def test_the_shows_choice_goes_over_the_profiles(self):
        streams = _streams()
        source = {"MediaStreams": streams}
        # the show: Japanese audio, English subtitles on
        self.store.keep_audio(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Audio", "jpn"), "Audio"))
        self.store.keep_subtitles(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Subtitle", "eng"), "Subtitle"))
        # then, in a film, subtitles off: profile-wide off
        self.store.keep_subtitles(ACCOUNT, None, None)
        # the next episode lists its streams in another order
        reordered = _streams(subtitles=("jpn", "eng"), audio=("eng", "jpn"))
        video = self.video(reordered)
        applied = track_choices.apply_kept(video, ACCOUNT, None, self.store)
        self.assertEqual(applied, ["show audio", "show subtitles"])
        self.assertEqual(video.aid, _index(reordered, "Audio", "jpn"))
        self.assertEqual(video.sid, _index(reordered, "Subtitle", "eng"))
        # a film (no show) takes the profile's off
        film = self.video(series=None)
        track_choices.apply_kept(film, ACCOUNT, None, self.store)
        self.assertEqual(film.sid, -1)

    def test_the_shows_choice_follows_the_shims_remember_switches(self):
        streams = _streams()
        source = {"MediaStreams": streams}
        self.store.keep_audio(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Audio", "eng"), "Audio"))
        self.store.keep_subtitles(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Subtitle", "jpn"), "Subtitle"))
        self.store.keep_subtitles(ACCOUNT, None, None)  # then off, in a film
        from jellyfin_mpv_shim.conf import settings
        with mock.patch.object(settings, "remember_audio_track", False), \
                mock.patch.object(settings, "remember_subtitle_track", False):
            video = self.video()
            applied = track_choices.apply_kept(video, ACCOUNT, None,
                                               self.store)
        # neither of the show's; the profile-wide off still holds
        self.assertEqual(applied, ["subtitles off"])
        self.assertEqual((video.aid, video.sid), (None, -1))

    def test_no_account_applies_nothing(self):
        self.store.keep_subtitles(ACCOUNT, None, None)
        video = self.video()
        self.assertEqual(track_choices.apply_kept(video, None, None,
                                                  self.store), [])
        self.assertIsNone(video.sid)

    # -- the review (1.12.3, Major): a kept "off" and forced subtitles -------

    def test_off_still_starts_the_sources_forced_default(self):
        streams = _forced_streams()
        source_default = 21
        for series in (None, SERIES):
            with self.subTest(show=bool(series)):
                store = TrackChoices()
                store.keep_subtitles(ACCOUNT, series, None)
                video = self.video(streams, series=series)
                video.media_source["DefaultSubtitleStreamIndex"] = \
                    source_default
                applied = track_choices.apply_kept(video, ACCOUNT, None,
                                                   store)
                self.assertEqual(video.sid, source_default)
                self.assertTrue(applied[0].endswith("a forced track on"),
                                applied)

    def test_off_starts_a_forced_one_in_the_audios_language(self):
        streams = _forced_streams()
        video = self.video(streams, series=None, aid=2)   # English audio
        self.store.keep_subtitles(ACCOUNT, None, None)
        track_choices.apply_kept(video, ACCOUNT, None, self.store)
        self.assertEqual(video.sid, 22, "the English forced track")
        video = self.video(streams, series=None, aid=1)   # Japanese audio
        track_choices.apply_kept(video, ACCOUNT, None, self.store)
        self.assertEqual(video.sid, 21, "the Japanese forced track")

    def test_off_with_no_forced_track_for_it_is_off(self):
        streams = _forced_streams(forced=("fre",))
        video = self.video(streams, series=None, aid=2)
        self.store.keep_subtitles(ACCOUNT, None, None)
        self.assertEqual(track_choices.apply_kept(video, ACCOUNT, None,
                                                  self.store),
                         ["subtitles off"])
        self.assertEqual(video.sid, -1)

    def test_off_under_the_mode_none_starts_no_forced_track(self):
        # the server's "None" starts no subtitle at all, forced included
        self.store.keep_subtitles(ACCOUNT, None, None, "None")
        video = self.video(_forced_streams(), series=None, aid=2)
        track_choices.apply_kept(video, ACCOUNT, "None", self.store)
        self.assertEqual(video.sid, -1)

    def test_a_forced_track_turned_off_keeps_the_forced_ones_off(self):
        streams = _forced_streams()
        for series in (None, SERIES):
            with self.subTest(show=bool(series)):
                store = TrackChoices()
                store.keep_subtitles(ACCOUNT, series, None, forced_off=True)
                video = self.video(streams, series=series, aid=2)
                track_choices.apply_kept(video, ACCOUNT, None, store)
                self.assertEqual(video.sid, -1)


class BridgeKeptTest(tb.BridgeCase):
    """Through the bridge: the pick kept, then a restart."""

    def setUp(self):
        super().setUp()
        self.path = tmpfile(track_choices.CHOICES_FILE)
        self.use_store(TrackChoices(self.path))
        saved = skip_rules.current_account()
        self.addCleanup(skip_rules.set_account, saved)
        self.streams = {EP1: _streams(), EP2: _streams(subtitles=("jpn", "eng")),
                        FILM: _streams(subtitles=("fre",))}
        self.restart_bridge()

    def use_store(self, store):
        patcher = mock.patch.object(track_choices, "store",
                                    return_value=store)
        patcher.start()
        self.addCleanup(patcher.stop)

    def restart_bridge(self, user=USER):
        """Nixie closed and opened: a new backend, its store read from the
        file again."""
        self.use_store(TrackChoices(self.path))
        self.runtime = PickRuntime({
            EP1: lambda: TrackVideo(EP1, self.streams[EP1]),
            EP2: lambda: TrackVideo(EP2, self.streams[EP2]),
            FILM: lambda: TrackVideo(FILM, self.streams[FILM], series=None),
        })
        self.sink = tb.Sink()
        self.bridge = tb.bridge_mod.Bridge(proto.ProtocolWriter(self.sink),
                                           self.runtime)
        self.next_id = 0
        server = dict(tb.SERVER)
        server["user"] = {"id": user, "name": "u"}
        self.assertTrue(self.connect(**server)["ok"])

    def play(self, item_id, mode="Default", **extra):
        args = {"itemIds": [item_id], "subtitleMode": mode}
        args.update(extra)
        self.assertTrue(self.send("play", args)["ok"])
        self.run_plays()
        return self.runtime.pm.handed[-1]

    def pick_subtitle(self, index):
        self.assertTrue(self.send("set_subtitle", {"index": index})["ok"])
        self.run_plays()

    def test_off_with_the_menu_or_c_then_a_restart_plays_off(self):
        # the UI's menu and C both send set_subtitle
        self.assertEqual(self.play(EP1)[2], None, "nothing kept yet")
        self.pick_subtitle(-1)
        self.restart_bridge()
        self.assertEqual(self.play(FILM)[2], -1)
        self.assertEqual(self.play(EP2)[2], -1)

    def test_on_then_a_restart_plays_on_in_that_language(self):
        self.play(FILM)
        self.pick_subtitle(_index(self.streams[FILM], "Subtitle", "fre"))
        self.restart_bridge()
        # a show with no French: the Subtitles mode's pick (none here)
        self.assertIsNone(self.play(EP1)[2])
        self.streams[EP2] = _streams(subtitles=("jpn", "fre", "eng"))
        self.assertEqual(self.play(EP2)[2],
                         _index(self.streams[EP2], "Subtitle", "fre"))

    def test_the_shims_own_menu_is_a_pick_too(self):
        self.play(EP1)
        # the OSD menu and the bar call set_streams on the player
        self.runtime.pm.set_streams(None, -1)
        self.restart_bridge()
        self.assertEqual(self.play(FILM)[2], -1)

    def test_a_start_s_own_tracks_are_never_kept(self):
        # the details page's pick (both indices) is the start's, not a
        # choice made in the player: nothing is kept
        self.play(EP1, audioStreamIndex=2, subtitleStreamIndex=-1)
        self.restart_bridge()
        self.assertIsNone(self.play(FILM)[2])
        self.assertIsNone(track_choices.store().subtitles(ACCOUNT))

    def test_the_show_keeps_its_audio_and_subtitles(self):
        self.play(EP1)
        jpn_audio = _index(self.streams[EP1], "Audio", "jpn")
        self.assertTrue(self.send("set_audio", {"index": jpn_audio})["ok"])
        self.run_plays()
        self.pick_subtitle(_index(self.streams[EP1], "Subtitle", "eng"))
        self.restart_bridge()
        _, aid, sid = self.play(EP2)
        self.assertEqual(aid, _index(self.streams[EP2], "Audio", "jpn"))
        self.assertEqual(sid, _index(self.streams[EP2], "Subtitle", "eng"))

    def test_a_profile_switch_has_its_own(self):
        self.play(FILM)
        self.pick_subtitle(-1)
        self.restart_bridge(user=OTHER_USER)
        self.assertIsNone(self.play(FILM)[2], "the other profile's: none")
        self.restart_bridge(user=USER)
        self.assertEqual(self.play(FILM)[2], -1)

    def test_settings_changing_the_mode_clears_it(self):
        self.play(FILM)
        self.pick_subtitle(-1)
        # Settings: the mode changed (the backend started for it, no connect)
        self.runtime = tb.FakeRuntime()
        self.sink = tb.Sink()
        self.bridge = tb.bridge_mod.Bridge(proto.ProtocolWriter(self.sink),
                                           self.runtime)
        self.next_id = 0
        answer = self.send("forget_subtitle_choices",
                           {"serverId": "S", "userId": USER})
        self.assertEqual(answer["result"], {"forgotten": True})
        self.restart_bridge()
        self.assertIsNone(self.play(FILM)[2])

    def test_off_from_a_full_track_still_plays_the_forced_one(self):
        # the review (1.12.3, Major): after subtitles were turned off once,
        # every film started without the forced track that translates its
        # foreign-language lines
        self.streams[FILM] = _english_film()
        self.play(FILM)
        self.pick_subtitle(10)              # full English on
        self.pick_subtitle(-1)              # then off (C)
        self.restart_bridge()
        self.assertEqual(self.play(FILM)[2], 21,
                         "the English forced track (English audio)")
        self.assertEqual(self.play(EP1)[2], -1, "a show with none: off")

    def test_off_from_a_forced_track_keeps_it_off(self):
        self.streams[FILM] = _english_film()
        self.play(FILM)
        self.pick_subtitle(21)              # the forced one
        self.pick_subtitle(-1)              # turned off
        self.restart_bridge()
        self.assertEqual(self.play(FILM)[2], -1)

    def test_a_play_under_another_mode_drops_it(self):
        self.play(FILM)
        self.pick_subtitle(-1)
        self.restart_bridge()
        self.assertIsNone(self.play(FILM, mode="Always")[2])
        self.assertIsNone(self.play(FILM, mode="Default")[2], "dropped")

    def test_forget_needs_an_account(self):
        self.sink = tb.Sink()
        self.bridge = tb.bridge_mod.Bridge(proto.ProtocolWriter(self.sink),
                                           tb.FakeRuntime())
        self.next_id = 0
        self.assertEqual(self.code("forget_subtitle_choices", {}),
                         "not_connected")
        self.assertEqual(self.code("forget_subtitle_choices",
                                   {"serverId": "S"}), "bad_args")
        self.assertEqual(self.code("forget_subtitle_choices",
                                   {"serverId": "S", "userId": "x"}),
                         "bad_args")


class SiloKeptTest(tbs.SiloBridgeCase):
    """Silo the same: a Silo profile is an account of its own (the server's
    id and the profile's), set at its ``connect`` as a Jellyfin one is."""

    def setUp(self):
        super().setUp()
        self.store = TrackChoices(tmpfile(track_choices.CHOICES_FILE))
        patcher = mock.patch.object(track_choices, "store",
                                    return_value=self.store)
        patcher.start()
        self.addCleanup(patcher.stop)
        saved = skip_rules.current_account()
        self.addCleanup(skip_rules.set_account, saved)

    def test_a_silo_profile_keeps_and_gets_its_own(self):
        self.assertTrue(self.connect_silo()["ok"])
        account = skip_rules.account_key("S", tbs.USER)
        self.assertEqual(skip_rules.current_account(), account)
        picked = TrackVideo(EP1, _streams(), sid=-1)
        self.bridge._keep_pick(picked, None, -1)
        self.assertEqual(self.store.subtitles(account, None)["on"], False)
        video = TrackVideo(FILM, _streams(), series=None)
        self.bridge._apply_kept(video)
        self.assertEqual(video.sid, -1)
        # another profile of the same Silo has none
        self.assertIsNone(self.store.subtitles(
            skip_rules.account_key("S", OTHER_USER), None))

    def test_on_in_a_language_and_a_shows_pick_on_silo(self):
        # the review (1.12.3): SiloKeptTest covered only "off"
        self.assertTrue(self.connect_silo()["ok"])
        account = skip_rules.account_key("S", tbs.USER)
        streams = _streams(subtitles=("eng", "jpn"), audio=("jpn", "eng"))
        jpn_audio = _index(streams, "Audio", "jpn")
        eng_subs = _index(streams, "Subtitle", "eng")
        picked = TrackVideo(EP1, streams, aid=jpn_audio, sid=eng_subs)
        self.bridge._keep_pick(picked, jpn_audio, eng_subs, -1)
        self.assertEqual(self.store.subtitles(account, None)["language"],
                         "eng")
        # the next episode lists its streams in another order
        reordered = _streams(subtitles=("jpn", "eng"), audio=("eng", "jpn"))
        episode = TrackVideo(EP2, reordered)
        self.bridge._apply_kept(episode)
        self.assertEqual((episode.aid, episode.sid),
                         (_index(reordered, "Audio", "jpn"),
                          _index(reordered, "Subtitle", "eng")))
        # a film (no show): on in English, which it has
        film_streams = _streams(subtitles=("fre", "eng"))
        film = TrackVideo(FILM, film_streams, series=None)
        self.bridge._apply_kept(film)
        self.assertEqual(film.sid, _index(film_streams, "Subtitle", "eng"))

    def test_off_on_silo_keeps_a_forced_track(self):
        self.assertTrue(self.connect_silo()["ok"])
        picked = TrackVideo(EP1, _streams(), sid=-1)
        self.bridge._keep_pick(picked, None, -1,
                               _index(_streams(), "Subtitle", "eng"))
        film = TrackVideo(FILM, _english_film(), series=None)
        self.bridge._apply_kept(film)
        self.assertEqual(film.sid, 21)


# -- 1.13 silo2 (#3): a show's audio kept on Silo too ------------------------


def _pref(lang="jpn", index=0, title="JPN", codec="aac", at=2_000_000_000):
    """Silo's kept audio as the UI answers ``get_audio_pref``."""
    return {"audioLanguage": lang, "audioTrackIndex": index,
            "trackSignature": {"language": lang, "title": title,
                               "codec": codec},
            "updatedAt": at}


class SiloAudioTest(unittest.TestCase):
    """`from_silo`, `to_silo`, `newer_audio` and `apply_kept`'s
    ``silo_audio``: the newer of this PC's and Silo's wins."""

    def setUp(self):
        self.store = TrackChoices(clock=lambda: 1_000_000_000)

    def test_to_silo_sends_a_language_silos_pattern_takes(self):
        # 1.14 (1.13's known issue, BH-113 m4): Silo answered 422 to a tag
        # that names a language as a word or a list, and the pick was lost
        # there. Silo's AudioPreferenceUpdate.audio_language (its OpenAPI)
        pattern = re.compile(r"^[\s\v\x85]*(?:[A-Za-z]{2,3}(?:[-_][0-9A-Za-z]"
                             r"{1,8})*|[XxIi](?:[-_][0-9A-Za-z]{1,8})+)?"
                             r"[\s\v\x85]*$")
        for tag, sent in (("eng", "eng"), ("pt-BR", "pt-BR"), ("es-419", "es-419"),
                          ("English", "en"), ("japanese", "ja"),
                          ("Portuguese (Brazil)", "pt"), ("eng,jpn", ""),
                          ("jap/eng", ""), ("Klingon", ""), ("und", ""),
                          (None, "")):
            with self.subTest(tag=tag):
                args = track_choices.to_silo({"language": tag, "rel": 0})
                self.assertEqual(args["audioLanguage"], sent)
                self.assertRegex(args["audioLanguage"], pattern)
                if tag is not None:
                    self.assertEqual(args["trackSignature"]["language"], tag,
                                     "the tag itself stays, for `rank`")

    def test_from_silo_and_back(self):
        kept = track_choices.from_silo(_pref())
        self.assertEqual(kept, {"language": "jpn", "title": "JPN",
                                "codec": "aac", "rel": 0,
                                "at": 2_000_000_000})
        self.assertEqual(track_choices.to_silo(kept),
                         {"audioLanguage": "jpn", "audioTrackIndex": 0,
                          "trackSignature": {"language": "jpn",
                                             "title": "JPN",
                                             "codec": "aac"}})
        # no signature: the language Silo keeps; no time: the oldest
        bare = track_choices.from_silo({"audioLanguage": "ENG",
                                        "audioTrackIndex": 1})
        self.assertEqual((bare["language"], bare["rel"], bare["at"]),
                         ("eng", 1, 0))
        for nothing in (None, [], {}, {"audioTrackIndex": -1},
                        {"audioTrackIndex": True}, {"audioTrackIndex": "1"}):
            with self.subTest(nothing=nothing):
                self.assertIsNone(track_choices.from_silo(nothing))

    def test_the_newer_wins_and_equal_is_this_pcs(self):
        here, silo = {"at": 5}, {"at": 6}
        self.assertIs(track_choices.newer_audio(here, silo), silo)
        self.assertIs(track_choices.newer_audio(silo, here), silo)
        self.assertIs(track_choices.newer_audio(here, {"at": 5}), here)
        self.assertIs(track_choices.newer_audio(None, silo), silo)
        self.assertIs(track_choices.newer_audio(here, None), here)

    def test_silos_newer_choice_picks_the_audio(self):
        streams = _streams(audio=("eng", "jpn"))
        source = {"MediaStreams": streams}
        # this PC kept English, long ago
        self.store.keep_audio(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Audio", "eng"), "Audio"))
        video = TrackVideo(EP1, streams)
        silo = track_choices.from_silo(_pref("jpn", index=1))
        applied = track_choices.apply_kept(video, ACCOUNT, None, self.store,
                                           silo_audio=silo)
        self.assertEqual(applied, ["show audio (Silo's)"])
        self.assertEqual(video.aid, _index(streams, "Audio", "jpn"))

    def test_this_pcs_newer_choice_wins_over_silos(self):
        streams = _streams(audio=("eng", "jpn"))
        source = {"MediaStreams": streams}
        self.store.keep_audio(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Audio", "eng"), "Audio"))
        video = TrackVideo(EP1, streams)
        older = track_choices.from_silo(_pref("jpn", index=1, at=5))
        applied = track_choices.apply_kept(video, ACCOUNT, None, self.store,
                                           silo_audio=older)
        self.assertEqual(applied, ["show audio"])
        self.assertEqual(video.aid, _index(streams, "Audio", "eng"))

    def test_silos_choice_with_none_kept_here_and_the_remember_switch(self):
        streams = _streams(audio=("eng", "jpn"))
        silo = track_choices.from_silo(_pref("jpn", index=1))
        video = TrackVideo(EP1, streams)
        self.assertEqual(track_choices.apply_kept(
            video, ACCOUNT, None, self.store, silo_audio=silo),
            ["show audio (Silo's)"])
        self.assertEqual(video.aid, _index(streams, "Audio", "jpn"))
        from jellyfin_mpv_shim.conf import settings
        with mock.patch.object(settings, "remember_audio_track", False):
            off = TrackVideo(EP1, streams)
            self.assertEqual(track_choices.apply_kept(
                off, ACCOUNT, None, self.store, silo_audio=silo), [])
            self.assertIsNone(off.aid)

    # the review's Major 1: Silo keeps "ja" for "jpn"; its own app may save "pt-BR"

    def test_a_language_in_any_form_is_one_key(self):
        key = track_choices.language_key
        for same in (("ja", "jpn", "JA", "ja-JP", "ja_JP"), ("pt", "por", "pt-BR", "pt-br", "pt_PT", "pob"),
                     ("fr", "fre", "fra"), ("de", "ger", "deu"), ("zh", "chi", "zho", "zh-Hant")):
            with self.subTest(same=same):
                self.assertEqual({key(x) for x in same}, {same[0]})
        self.assertNotEqual(key("ja"), key("ko"))
        self.assertEqual(key("tlh"), "tlh")  # one not in the table: itself
        for nothing in (None, "", "  ", "und", 5):
            self.assertIsNone(key(nothing))

    def test_silos_two_letter_choice_matches_a_three_letter_track(self):
        streams = _streams(audio=("eng", "jpn"))
        source = {"MediaStreams": streams}
        self.store.keep_audio(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Audio", "eng"), "Audio"))
        # picked again in Silo's own app: its form, no signature of Nixie's
        silo = track_choices.from_silo({"audioLanguage": "ja",
                                        "audioTrackIndex": 1,
                                        "updatedAt": 2_000_000_000})
        video = TrackVideo(EP1, streams)
        self.assertEqual(track_choices.apply_kept(
            video, ACCOUNT, None, self.store, silo_audio=silo),
            ["show audio (Silo's)"])
        self.assertEqual(video.aid, _index(streams, "Audio", "jpn"))

    def test_a_regional_choice_matches_its_language(self):
        streams = _streams(audio=("eng", "por"))
        silo = track_choices.from_silo({
            "audioLanguage": "pt", "audioTrackIndex": 1,
            "trackSignature": {"language": "pt-BR", "title": "Portugues (Brasil)"},
            "updatedAt": 2_000_000_000})
        video = TrackVideo(EP1, streams)
        self.assertEqual(track_choices.apply_kept(
            video, ACCOUNT, None, self.store, silo_audio=silo),
            ["show audio (Silo's)"])
        self.assertEqual(video.aid, _index(streams, "Audio", "por"))
        # two tracks of the language: the one tagged as kept wins the tie
        both = [{"Index": 0, "Type": "Video"},
                {"Index": 1, "Type": "Audio", "Language": "pt-PT", "Codec": "aac"},
                {"Index": 2, "Type": "Audio", "Language": "pt-BR", "Codec": "aac"}]
        self.assertEqual(track_choices.rank({"language": "pt-br", "codec": "aac"},
                                            {"MediaStreams": both}, "Audio"), 2)
        self.assertEqual(track_choices.rank({"language": "pt-pt", "codec": "aac"},
                                            {"MediaStreams": both}, "Audio"), 1)

    def test_silos_newer_choice_that_matches_nothing_keeps_this_pcs(self):
        streams = _streams(audio=("eng", "jpn"))
        source = {"MediaStreams": streams}
        # Japanese kept here; Silo's newer choice names a track this episode lacks
        self.store.keep_audio(ACCOUNT, SERIES, track_choices.describe(
            source, _index(streams, "Audio", "jpn"), "Audio"))
        silo = track_choices.from_silo(_pref("ko", index=5, title="Korean",
                                             codec="eac3"))
        video = TrackVideo(EP1, streams)
        self.assertEqual(track_choices.apply_kept(
            video, ACCOUNT, None, self.store, silo_audio=silo), ["show audio"])
        self.assertEqual(video.aid, _index(streams, "Audio", "jpn"))
        # and this PC's newer one that matches nothing gives way to Silo's
        store = TrackChoices(clock=lambda: 3_000_000_000)
        store.keep_audio(ACCOUNT, SERIES, {"language": "kor", "title": "KOR",
                                           "codec": "eac3", "rel": 5})
        older = track_choices.from_silo(_pref("ja", index=1, at=5))
        video = TrackVideo(EP1, streams)
        self.assertEqual(track_choices.apply_kept(
            video, ACCOUNT, None, store, silo_audio=older),
            ["show audio (Silo's)"])
        self.assertEqual(video.aid, _index(streams, "Audio", "jpn"))

    def test_a_kept_audio_pick_is_handed_on_and_a_subtitle_isnt(self):
        streams = _streams()
        heard = []
        jpn = _index(streams, "Audio", "jpn")
        video = TrackVideo(EP1, streams, aid=jpn)
        track_choices.keep_pick(video, jpn, None, ACCOUNT, store_=self.store,
                                on_audio=lambda *a: heard.append(a))
        self.assertEqual(heard, [(SERIES, track_choices.describe(
            {"MediaStreams": streams}, jpn, "Audio"))])
        eng = _index(streams, "Subtitle", "eng")
        video.sid = eng
        track_choices.keep_pick(video, None, eng, ACCOUNT, store_=self.store,
                                on_audio=lambda *a: heard.append(a))
        self.assertEqual(len(heard), 1, "a subtitle pick isn't sent")
        # a film has no show: nothing kept per show, nothing handed on
        film = TrackVideo(FILM, streams, series=None, aid=jpn)
        track_choices.keep_pick(film, jpn, None, ACCOUNT, store_=self.store,
                                on_audio=lambda *a: heard.append(a))
        self.assertEqual(len(heard), 1)
        from jellyfin_mpv_shim.conf import settings
        with mock.patch.object(settings, "remember_audio_track", False):
            track_choices.keep_pick(video, jpn, None, ACCOUNT,
                                    store_=self.store,
                                    on_audio=lambda *a: heard.append(a))
        self.assertEqual(len(heard), 1, "nothing sent with the switch off")


class SiloAudioBridgeTest(tbs.SiloBridgeCase):
    """The bridge's half: ``get_audio_pref`` before an episode's first start,
    ``set_audio_pref`` after a kept audio pick, on Silo only."""

    def setUp(self):
        super().setUp()
        self.store = TrackChoices(tmpfile(track_choices.CHOICES_FILE),
                                  clock=lambda: 1_000_000_000)
        patcher = mock.patch.object(track_choices, "store",
                                    return_value=self.store)
        patcher.start()
        self.addCleanup(patcher.stop)
        saved = skip_rules.current_account()
        self.addCleanup(skip_rules.set_account, saved)
        self.assertTrue(self.connect_silo()["ok"])
        self.account = skip_rules.account_key("S", tbs.USER)

    def video(self, answers, item=EP1, series=SERIES, **kw):
        client, ui, _ = tbs.forwarder(answers)
        video = TrackVideo(item, _streams(audio=("eng", "jpn")),
                           series=series, **kw)
        video.client = client
        return video, ui

    def test_an_episodes_first_start_asks_silo_and_its_newer_choice_wins(self):
        streams = _streams(audio=("eng", "jpn"))
        self.store.keep_audio(self.account, SERIES, track_choices.describe(
            {"MediaStreams": streams}, _index(streams, "Audio", "eng"),
            "Audio"))
        video, ui = self.video({"get_audio_pref": _pref("jpn", index=1)})
        self.bridge._apply_kept(video)
        self.assertEqual(ui.ops(), ["get_audio_pref"])
        call = ui.calls[0]
        self.assertEqual(call["args"], {"seriesId": SERIES})
        self.assertEqual(call["timeoutMs"], 3000)
        self.assertEqual(video.aid, _index(streams, "Audio", "jpn"))

    def test_none_on_silo_or_a_failure_keeps_this_pcs(self):
        streams = _streams(audio=("eng", "jpn"))
        self.store.keep_audio(self.account, SERIES, track_choices.describe(
            {"MediaStreams": streams}, _index(streams, "Audio", "eng"),
            "Audio"))
        for answer in (None, {"error": {"code": "busy", "status": 429}},
                       {"error": {"code": "unknown_op"}}):
            with self.subTest(answer=answer):
                video, ui = self.video({"get_audio_pref": answer})
                self.bridge._apply_kept(video)
                self.assertEqual(ui.ops(), ["get_audio_pref"])
                self.assertEqual(video.aid, _index(streams, "Audio", "eng"))

    def test_one_audio_track_asks_nothing_but_unknown_streams_do(self):
        # 1.14 (1.13's known issue: every Silo episode start waited for it):
        # one audio track or none leaves nothing to choose
        for audio, asked in ((("eng",), []), ((), []),
                             (None, ["get_audio_pref"])):
            with self.subTest(audio=audio):
                client, ui, _ = tbs.forwarder({"get_audio_pref": None})
                video = TrackVideo(EP1, [] if audio is None
                                   else _streams(audio=audio))
                video.client = client
                self.bridge._apply_kept(video)
                self.assertEqual(ui.ops(), asked)

    def test_the_wait_is_whats_left_since_the_play_arrived(self):
        # 1.14: the UI began reading it when it sent the play; a start
        # that came late waits only what is left of the 3 s, at least the
        # least (a round trip for the UI's answer)
        for ago, least, most in ((2.4, 0.4, 1.2), (60.0, 0.2, 0.9)):
            with self.subTest(ago=ago):
                video, ui = self.video({})  # Silo never answers
                self.bridge._local.play_arrived = time.monotonic() - ago
                try:
                    began = time.monotonic()
                    self.bridge._apply_kept(video)
                    waited = time.monotonic() - began
                finally:
                    self.bridge._local.play_arrived = None
                self.assertEqual(ui.ops(), ["get_audio_pref"])
                self.assertGreater(waited, least)
                self.assertLess(waited, most, "waited the whole 3 s")

    def test_a_plays_start_counts_the_wait_from_the_plays_arrival(self):
        # 1.14: the play worker's start knows when its play arrived, and
        # forgets it after (a later next or restart asks nothing anyway)
        seen, original = [], self.runtime.start_playback

        def start_playback(client, user_id, request):
            seen.append(getattr(self.bridge._local, "play_arrived", None))
            return original(client, user_id, request)
        self.runtime.start_playback = start_playback
        before = time.monotonic()
        self.assertTrue(self.send("play", {"itemIds": [EP1]})["ok"])
        sent = time.monotonic()
        time.sleep(0.1)  # the start runs later than the play arrived
        self.run_plays()
        self.assertEqual(len(seen), 1)
        self.assertIsNotNone(seen[0])
        self.assertTrue(before <= seen[0] <= sent, (before, seen[0], sent))
        self.assertIsNone(getattr(self.bridge._local, "play_arrived", None))

    def test_a_film_or_an_explicit_pick_asks_nothing(self):
        for kw in ({"series": None}, {"explicit": True, "aid": 1, "sid": -1}):
            with self.subTest(kw=kw):
                video, ui = self.video({"get_audio_pref": _pref()}, **kw)
                self.bridge._apply_kept(video)
                self.assertEqual(ui.ops(), [])

    def test_a_kept_audio_pick_is_sent_to_silo_once(self):
        sent = []
        video, ui = self.video({"set_audio_pref": lambda a: sent.append(a)})
        jpn = _index(video.media_source["MediaStreams"], "Audio", "jpn")
        video.aid = jpn
        self.bridge._keep_pick(video, jpn, None)
        deadline = time.monotonic() + 5
        while not sent and time.monotonic() < deadline:
            time.sleep(0.01)
        self.assertEqual(sent, [{"seriesId": SERIES, "audioLanguage": "jpn",
                                 "audioTrackIndex": 1,
                                 "trackSignature": {"language": "jpn",
                                                    "title": "JPN",
                                                    "codec": "aac"}}])
        self.assertEqual(self.store.show(self.account, SERIES)["audio"]
                         ["language"], "jpn", "this PC keeps it too")
        time.sleep(0.05)
        self.assertEqual(ui.ops(), ["set_audio_pref"])

    def test_picks_made_quickly_send_one_at_a_time_and_the_last_lands_last(self):
        # the review's Minor: tracks cycled with B; Silo's first answer held
        held, sent = threading.Event(), []

        def answer(args):
            sent.append(args["audioLanguage"])
            if len(sent) == 1:
                held.wait(5)
            return None
        video, ui = self.video({"set_audio_pref": answer})
        streams = video.media_source["MediaStreams"]
        deadline = time.monotonic() + 5
        for n, lang in enumerate(("jpn", "eng", "jpn", "eng")):
            aid = _index(streams, "Audio", lang)
            video.aid = aid
            self.bridge._keep_pick(video, aid, None)
            while n == 0 and not sent and time.monotonic() < deadline:
                time.sleep(0.01)  # the first is in flight, held by Silo
        time.sleep(0.1)
        self.assertEqual(sent, ["jpn"], "one write at a time")
        held.set()
        while len(sent) < 2 and time.monotonic() < deadline:
            time.sleep(0.01)
        time.sleep(0.1)
        self.assertEqual(sent, ["jpn", "eng"], "the one in flight, then the last")
        self.assertEqual(self.store.show(self.account, SERIES)["audio"]
                         ["language"], "eng")

    def test_a_refused_send_keeps_this_pcs(self):
        video, ui = self.video({"set_audio_pref": {"error": {
            "code": "server_unreachable"}}})
        jpn = _index(video.media_source["MediaStreams"], "Audio", "jpn")
        video.aid = jpn
        with self.assertLogs("bridge", "INFO") as logs:
            self.bridge._keep_pick(video, jpn, None)
            deadline = time.monotonic() + 5
            while not any("did not keep" in x for x in logs.output) \
                    and time.monotonic() < deadline:
                time.sleep(0.01)
        self.assertTrue(any("server_unreachable" in x for x in logs.output))
        self.assertEqual(self.store.show(self.account, SERIES)["audio"]
                         ["language"], "jpn")

    def test_jellyfin_asks_and_sends_nothing(self):
        video = TrackVideo(EP1, _streams())  # no Silo client
        self.bridge._apply_kept(video)
        self.assertIsNone(self.bridge._silo_audio_sender(video))
        self.assertIsNone(self.bridge._silo_audio(video))


class PlayArgsTest(unittest.TestCase):
    def test_subtitle_mode(self):
        base = {"itemIds": [EP1]}
        self.assertIsNone(proto.validate_play(base)["subtitleMode"])
        self.assertEqual(proto.validate_play(
            dict(base, subtitleMode="OnlyForced"))["subtitleMode"],
            "OnlyForced")
        for bad in ("", "Only Forced", "x" * 33, 5, True, "a/b"):
            with self.assertRaises(proto.BridgeError, msg=repr(bad)):
                proto.validate_play(dict(base, subtitleMode=bad))


def _commented(commentary="eng", main="eng", swapped=False, first=True):
    """A normal audio (surround, the default) and a commentary (stereo):
    Index 1 and 2, or 2 and 1 with ``first`` False. ``swapped``: the names
    are on the wrong tracks."""
    names = ("Commentary", None) if swapped else (None, "Commentary")
    sounds = [{"Type": "Audio", "Language": main, "Codec": "ac3",
               "Channels": 6, "Title": names[0], "IsDefault": True,
               "DisplayTitle": "%s 5.1" % (names[0] or main)},
              {"Type": "Audio", "Language": commentary, "Codec": "ac3",
               "Channels": 2, "Title": names[1], "IsDefault": False,
               "DisplayTitle": "%s Stereo" % (names[1] or commentary)}]
    if not first:
        sounds.reverse()
    return [{"Index": 0, "Type": "Video"}] + [
        dict(s, Index=n + 1) for n, s in enumerate(sounds)]


class CommentaryTest(BridgeKeptTest):
    """1.25.3: a picked commentary is its own title's alone."""

    def pick_audio(self, index):
        self.assertTrue(self.send("set_audio", {"index": index})["ok"])
        self.run_plays()

    def audio(self, item_id):
        return self.play(item_id)[1]

    def test_it_holds_for_its_title_after_a_restart_not_for_the_next(self):
        for swapped in (False, True):
            with self.subTest(swapped=swapped):
                for item in (EP1, EP2, FILM):
                    self.streams[item] = _commented(swapped=swapped)
                for item in (EP1, FILM):
                    self.play(item)
                    self.pick_audio(2)
                self.restart_bridge()
                self.assertEqual(self.audio(EP1), 2)
                self.assertEqual(self.audio(FILM), 2)
                self.assertNotEqual(self.audio(EP2), 2, "the next one")
                # the normal audio picked there ends it
                for item in (EP1, FILM):
                    self.play(item)
                    self.pick_audio(1)
                self.restart_bridge()
                self.assertNotEqual(self.audio(EP1), 2)
                self.assertNotEqual(self.audio(FILM), 2)

    def test_one_picked_on_the_items_page_holds_too(self):
        self.streams[FILM] = _commented()
        self.play(FILM, audioStreamIndex=2, subtitleStreamIndex=-1)
        self.restart_bridge()
        self.assertEqual(self.audio(FILM), 2)

    def test_subtitles_alone_picked_on_the_page_play_and_keep_the_audio(self):
        from jellyfin_mpv_shim import track_choices as choices

        subs = [{"Index": 10, "Type": "Subtitle", "Language": "eng",
                 "Codec": "subrip", "DisplayTitle": "English"},
                {"Index": 11, "Type": "Subtitle", "Language": "jpn",
                 "Codec": "subrip", "DisplayTitle": "Japanese"}]
        for item in (EP1, FILM):
            self.streams[item] = _commented() + [dict(s) for s in subs]
            self.play(item)
            self.pick_audio(2)
        choices.store().keep_subtitles(ACCOUNT, None, {"language": "eng"})
        self.restart_bridge()
        for item in (EP1, FILM):
            for picked in (11, -1):
                with self.subTest(item=item, picked=picked):
                    self.assertEqual(
                        self.play(item, subtitleStreamIndex=picked)[1:],
                        (2, picked))
            # the next start: the kept ones again, and the commentary still
            self.assertEqual(self.play(item)[1:], (2, 10))

    def test_one_in_another_language_leaves_the_shows_language(self):
        japanese = {"Index": 3, "Type": "Audio", "Language": "jpn",
                    "Codec": "ac3", "Channels": 2, "DisplayTitle": "Japanese"}
        for item in (EP1, EP2):
            self.streams[item] = _commented() + [dict(japanese)]
        self.play(EP1)
        self.pick_audio(3)
        self.play(EP2)
        self.pick_audio(2)
        self.restart_bridge()
        self.assertEqual(self.audio(EP2), 2)
        self.assertEqual(self.audio(EP1), 3)

    def test_a_wrong_choice_kept_before_loses(self):
        kept = track_choices.store()
        for swapped, title in ((False, "Commentary Stereo"),
                               (True, "eng Stereo")):
            with self.subTest(swapped=swapped):
                self.streams[EP1] = _commented(swapped=swapped)
                kept.keep_audio(ACCOUNT, SERIES, {
                    "language": "eng", "title": title, "codec": "ac3",
                    "rel": 1})
                self.assertEqual(self.audio(EP1), 1)

    def test_the_position_never_picks_one(self):
        self.streams[EP1] = _commented()
        self.streams[EP2] = _commented(first=False)
        self.play(EP1)
        self.pick_audio(1)
        self.restart_bridge()
        self.assertEqual(self.audio(EP2), 2)

    def test_the_remember_switch_off_keeps_to_the_normal_audio(self):
        from jellyfin_mpv_shim.conf import settings

        self.streams[FILM] = _commented()
        self.play(FILM)
        self.pick_audio(2)
        with mock.patch.object(settings, "remember_audio_track", False):
            self.assertIsNone(self.audio(FILM))

    def test_silo_never_hears_of_it(self):
        sent = []
        store = track_choices.store()
        for index, told in ((2, 0), (1, 1)):
            video = TrackVideo(EP1, _commented())
            video.aid = index
            track_choices.keep_pick(
                video, index, None, ACCOUNT, store_=store,
                on_audio=lambda *a: sent.append(a))
            self.assertEqual(len(sent), told)

    def test_titles_are_bounded_and_a_bad_one_drops_only_itself(self):
        store = TrackChoices(self.path, clock=iter(range(10000)).__next__)
        picked = {"index": 2, "language": "eng", "name": None, "codec": "ac3"}
        with mock.patch.object(track_choices, "MAX_TITLES", 2):
            for item in (EP1, EP2, FILM):
                store.keep_title_audio(ACCOUNT, item, picked)
        with open(self.path, encoding="utf-8") as handle:
            data = json.load(handle)
        titles = data["accounts"][ACCOUNT]["titles"]
        self.assertEqual(set(titles), {EP2, FILM})
        titles[EP2] = ["bad"]
        with open(self.path, "w", encoding="utf-8") as handle:
            json.dump(data, handle)
        again = TrackChoices(self.path)
        self.assertIsNone(again.title_audio(ACCOUNT, EP2))
        self.assertEqual(again.title_audio(ACCOUNT, FILM)["index"], 2)


if __name__ == "__main__":
    unittest.main()
