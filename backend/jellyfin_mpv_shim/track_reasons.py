"""Nixie 1.25.3: one log line per start that says which tracks it asks for and
which rule chose each ("the wrong track played" could not be told from the log:
it had the index only). Indexes and rules, never a track's or an item's name."""

import logging

from . import audio_names

log = logging.getLogger("track_reasons")

LEFT = "left to the server"
RULE = "a language rule"


class Reasons:
    """Made once the kept choices and the language rule have run
    (`PlayerManager.play`), then told after each later step: a step that
    changed a track is that track's reason."""

    def __init__(self, video):
        self._video = video
        picked = getattr(video, "explicit_tracks", False)
        audio = {audio_names.TITLE: "picked in this title before",
                 audio_names.SHOW: "kept for the show"}.get(
                     audio_names.kept(video), RULE)
        kept_subtitle = getattr(video, "nixie_subtitles_kept", False)
        self._why = {
            "aid": "picked for this play" if picked else audio,
            "sid": "picked for this play"
            if picked or getattr(video, "nixie_subtitle_picked", False)
            else "kept" if kept_subtitle else RULE}
        self._seen = self._now()

    def _now(self):
        return {key: getattr(self._video, key, None) for key in ("aid", "sid")}

    def after(self, why):
        now = self._now()
        for key, value in now.items():
            if value != self._seen[key]:
                self._why[key] = why
        self._seen = now

    def _said(self, key):
        value = self._seen[key]
        if value is None:
            return LEFT
        return "%s (%s)" % ("off" if value == -1 else "track %s" % value,
                            self._why[key])

    def say(self):
        log.info("Tracks of this start: audio %s, subtitles %s",
                 self._said("aid"), self._said("sid"))
