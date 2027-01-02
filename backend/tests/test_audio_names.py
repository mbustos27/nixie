"""Nixie 1.25.3: which audio track is a commentary and which one starts
(`audio_names`, docs/BRIDGE.md section 4). The same cases as the UI's
AudioNamesTests and Nixie for Android TV's AudioNamesTest."""

# Run as a script, this is what puts the repo root on sys.path.
if __name__ == "__main__":
    import os
    import sys

    sys.path.insert(0, os.path.dirname(
        os.path.dirname(os.path.abspath(__file__))))

import unittest

from jellyfin_mpv_shim import audio_names


def sound(title, channels, default=False, language="eng", codec="ac3"):
    return {"Type": "Audio", "Title": title, "Channels": channels,
            "IsDefault": default, "Language": language, "Codec": codec}


def file(*sounds):
    """A source with the audio from index 1."""
    return {"MediaStreams": [{"Type": "Video", "Index": 0}] + [
        dict(s, Index=n + 1) for n, s in enumerate(sounds)]}


def starts(source, pick=None):
    """What starts when the server picks the default (else the first)."""
    tracks = audio_names.read(source)
    if pick is None:
        pick = next((t for t in tracks if t.default), tracks[0]).index
    return audio_names.instead(pick, source)


C = "Commentary"
RIGHT = file(sound(None, 6, True), sound(C, 2))
SWAPPED = file(sound(C, 6, True), sound(None, 2))


class AudioNamesTest(unittest.TestCase):
    def check(self, *cases):
        for wanted, *sounds in cases:
            with self.subTest(sounds=[(s["Title"], s["Channels"],
                                       s["IsDefault"]) for s in sounds]):
                self.assertEqual(starts(file(*sounds)), wanted)

    def test_the_main_track_starts_whatever_the_flags(self):
        self.check(
            (1, sound(None, 6, True), sound(C, 2)),
            (1, sound("Surround", 6), sound(C, 2, True)),
            (2, sound(C, 2, True), sound(None, 6)),
            (1, sound(None, 2), sound(C, 2, True)),
            (2, sound(C, 2, True), sound(None, 1)))
        self.assertTrue(audio_names.is_odd(2, RIGHT))

    def test_swapped_names(self):
        self.assertEqual(starts(SWAPPED), 1)
        self.assertEqual(starts(SWAPPED, 2), 1)
        self.assertFalse(audio_names.is_odd(1, SWAPPED))
        self.assertTrue(audio_names.is_odd(2, SWAPPED))
        named = file(sound(C, 6, True), sound("English Stereo", 2))
        self.assertEqual(starts(named, 2), 1)
        for default in (True, False):
            big = sound(C, 6, default, codec="dts")
            small = sound(None, 2)
            self.assertEqual(starts(file(big, small), 2), 1)
            self.assertEqual(starts(file(small, big), 1), 2)

    def test_both_stereo(self):
        self.check((1, sound(C, 2, True), sound(None, 2)),
                   (2, sound(C, 2, True), sound("Original mix", 2)),
                   (2, sound(C, 2, True), sound(None, 2, True)))

    def test_every_track_named_commentary(self):
        self.check((1, sound(C, 6, True), sound(C, 2)),
                   (2, sound(C, 2), sound("Commentary 2", 2, True)),
                   (1, sound(C, 6, True)))

    def test_three_commentaries(self):
        three = (sound("Commentary 1", 2), sound("Commentary 2", 2, True),
                 sound("Commentary 3", 2))
        self.check((1, sound(None, 6), *three), (4, *three, sound(None, 6)))

    def test_each_language_on_its_own(self):
        german = sound(None, 6, True, "ger")
        both = file(german, sound(C, 6), sound(None, 2))
        self.assertEqual(starts(both), 1)
        self.assertEqual(starts(both, 3), 2)
        right = file(german, sound(None, 2, True), sound(C, 6))
        self.assertEqual(starts(right, 3), 2)
        self.check((1, sound(C, 6, True), sound(None, 2, language=None)))

    def test_an_audio_description_is_no_main_track(self):
        self.check((2, sound("Audio Description", 6, True), sound(None, 2)),
                   (1, sound(C, 6, True), sound("Audio Description", 6),
                    sound(None, 2)))

    def test_unknown_channels_the_name_counts(self):
        self.check((2, sound(C, None, True), sound(None, None)))

    def test_a_number_in_a_name_is_no_format(self):
        for name in ("Original 1977 mix", "Track 2", "Take 5.1"):
            self.check((2, sound(C, 2, True), sound(name, 2)))
        for name in ("DTS 5.1 @ 768 kbps", "AC3 2.0",
                     "English (Stereo) 48 kHz", "E-AC-3 6ch", "DDP5.1", "2.0"):
            self.check((1, sound(C, 2, True), sound(name, 2)))

    def test_words(self):
        for name in ("Director's Commentary", "AUDIOKOMMENTAR", "Comentário",
                     "Комментарий", "English_Commentary"):
            self.assertTrue(audio_names.says_commentary(name), name)
        for name in (None, "", "Commentaryless", "Main"):
            self.assertFalse(audio_names.says_commentary(name), name)
        for name in ("audio-description", "Hörfilm", "German AD"):
            self.assertTrue(audio_names.says_description(name), name)
        self.assertFalse(audio_names.says_description("Advanced"))


if __name__ == "__main__":
    unittest.main()
