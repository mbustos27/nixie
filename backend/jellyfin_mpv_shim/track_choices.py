"""Nixie 1.12.3 (the play stream): the viewer's track choices, kept across
restarts (docs/BRIDGE.md section 4, "Kept track choices").

The owner: "save subtitles on/off between program restarts". Two memories,
per account (server and user), in ``track-choices.json`` in the backend's
config directory (Nixie's own data; the backend its only writer):

- **subtitles, profile-wide**: the last time the viewer turned subtitles off,
  or on (with the language, forced and hearing-impaired flags of the track
  they turned on). A play with no choice of its show's starts with
  subtitles off when they were off, or on in that language when the title
  has it; otherwise the profile's Subtitles mode picks, as before;
- **per show** (an episode's ``SeriesId``): the audio and the subtitles the
  viewer last picked in it, matched against each episode's own streams as
  the shim's ``remember_audio_track``/``remember_subtitle_track`` match the
  next episode (`player._rank_stream`: language, title, position, codec).
  Before this they lasted only until Nixie closed.

Only the viewer's own picks are kept (a ``set_audio``/``set_subtitle``, the
OSD menu or the bar: ``set_streams``), never what a start chose by itself.

A kept subtitle choice is the Subtitles mode's exception, so it holds only
while that mode is the one it was made under: the UI sends the profile's
mode with each ``play`` (``subtitleMode``), and a kept choice made under
another one is dropped; Settings forgets them at once when the mode is
changed there (``forget_subtitle_choices``). The audio per show stays.

Never a title, a path or a server address in the file: ids, languages,
codecs and the stream's own display title (to tell "English" from "English
SDH"); never logged.

Nixie 1.13 (silo2, #3): on Silo a show's audio is kept on Silo too, so it
follows the profile to its other devices (BRIDGE.md section 4, "On Silo, a
show's audio follows the profile"): `from_silo` and `to_silo` translate,
`newer_audio` picks the one that wins, `apply_kept` takes Silo's as
``silo_audio`` and `keep_pick` hands a kept audio pick to ``on_audio``.
"""

import json
import logging
import os
import re
import threading
import time

from . import audio_names, skip_rules

log = logging.getLogger("track_choices")

CHOICES_FILE = "track-choices.json"
FILE_VERSION = 1
#: Shows kept per account: the newest, by when the choice was made.
MAX_SHOWS = 500
#: 1.25.3: titles with a commentary of their own kept per account: the newest.
MAX_TITLES = 500
#: Accounts kept: the newest, by their last choice.
MAX_ACCOUNTS = 32
#: The longest text kept of a stream's field.
_MAX_TEXT = 120


def _text(value):
    if not isinstance(value, str):
        return None
    value = value.strip()
    return value[:_MAX_TEXT] if value else None


def _language(value):
    value = _text(value)
    if value is None or value.lower() == "und":
        return None
    return value.lower()


# 1.13 silo2 (the review's Major 1): one language, whatever form names it. Silo
# keeps a language in its two-letter form ("jpn" comes back "ja"), Silo's own
# app may save a regional one ("pt-BR"), and a stream's tag is mostly ISO 639-2
# (B or T: "fre" or "fra"). Each three-letter code here maps to its two-letter
# one; a region or script after "-" or "_" is left out of the key.
_TWO_LETTER = {
    "eng": "en", "jpn": "ja", "fre": "fr", "fra": "fr", "ger": "de",
    "deu": "de", "spa": "es", "ita": "it", "por": "pt", "pob": "pt",
    "rus": "ru", "chi": "zh", "zho": "zh", "kor": "ko", "dut": "nl",
    "nld": "nl", "swe": "sv", "nor": "no", "nob": "no", "nno": "no",
    "nb": "no", "nn": "no", "dan": "da", "fin": "fi", "pol": "pl",
    "cze": "cs", "ces": "cs", "slo": "sk", "slk": "sk", "hun": "hu",
    "gre": "el", "ell": "el", "tur": "tr", "ara": "ar", "heb": "he",
    "iw": "he", "hin": "hi", "tha": "th", "vie": "vi", "ind": "id",
    "in": "id", "may": "ms", "msa": "ms", "ukr": "uk", "rum": "ro",
    "ron": "ro", "bul": "bg", "hrv": "hr", "srp": "sr", "slv": "sl",
    "est": "et", "lav": "lv", "lit": "lt", "ice": "is", "isl": "is",
    "per": "fa", "fas": "fa", "tam": "ta", "tel": "te", "ben": "bn",
    "urd": "ur", "tgl": "tl", "fil": "tl", "cat": "ca", "baq": "eu",
    "eus": "eu", "glg": "gl", "wel": "cy", "cym": "cy", "gle": "ga",
    "mal": "ml", "kan": "kn", "mar": "mr", "guj": "gu", "pan": "pa",
    "afr": "af", "swa": "sw", "zul": "zu", "mon": "mn", "kaz": "kk",
    "uzb": "uz", "geo": "ka", "kat": "ka", "arm": "hy", "hye": "hy",
    "alb": "sq", "sqi": "sq", "mac": "mk", "mkd": "mk", "bos": "bs",
    "lat": "la", "tib": "bo", "bod": "bo", "khm": "km", "lao": "lo",
    "bur": "my", "mya": "my", "nep": "ne", "sin": "si", "amh": "am",
    "som": "so", "yor": "yo", "ibo": "ig", "hau": "ha", "mao": "mi",
    "mri": "mi", "yid": "yi", "ji": "yi",
}


#: 1.14 (1.13's known issue: Silo answered 422 to an audio language of
#: "English" or "eng,jpn"): Silo's ``AudioPreferenceUpdate.audio_language``
#: pattern (its OpenAPI): an ISO 639 code or a BCP 47 tag, or nothing.
_SILO_LANGUAGE = re.compile(
    r"(?:[A-Za-z]{2,3}(?:[-_][0-9A-Za-z]{1,8})*|[XxIi](?:[-_][0-9A-Za-z]{1,8})+)?")

#: 1.14: a language's English name, as a stream's tag sometimes has it
#: ("English", "Japanese"), to its two-letter code.
_LANGUAGE_NAMES = {
    "english": "en", "japanese": "ja", "french": "fr", "german": "de",
    "spanish": "es", "castilian": "es", "italian": "it", "portuguese": "pt",
    "russian": "ru", "chinese": "zh", "mandarin": "zh", "korean": "ko",
    "dutch": "nl", "flemish": "nl", "swedish": "sv", "norwegian": "no",
    "danish": "da", "finnish": "fi", "polish": "pl", "czech": "cs",
    "slovak": "sk", "hungarian": "hu", "greek": "el", "turkish": "tr",
    "arabic": "ar", "hebrew": "he", "hindi": "hi", "thai": "th",
    "vietnamese": "vi", "indonesian": "id", "malay": "ms",
    "ukrainian": "uk", "romanian": "ro", "bulgarian": "bg",
    "croatian": "hr", "serbian": "sr", "slovenian": "sl", "estonian": "et",
    "latvian": "lv", "lithuanian": "lt", "icelandic": "is", "persian": "fa",
    "farsi": "fa", "tamil": "ta", "telugu": "te", "bengali": "bn",
    "urdu": "ur", "tagalog": "tl", "filipino": "tl", "catalan": "ca",
    "basque": "eu", "galician": "gl", "welsh": "cy", "irish": "ga",
    "malayalam": "ml", "kannada": "kn", "marathi": "mr", "gujarati": "gu",
    "punjabi": "pa", "afrikaans": "af", "swahili": "sw", "latin": "la",
}


def silo_language(tag):
    """1.14: ``tag`` as Silo's ``audio_language`` takes it: the tag itself
    when it is a language code ("eng", "pt-BR"), a language's English name as
    its two-letter code ("English" is "en"), else "" (a list such as
    "eng,jpn", a word nothing maps, "und"): no language, the tag kept in the
    signature, which `rank` matches."""
    text = _text(tag)
    if text is None or text.lower() == "und":
        return ""
    if _SILO_LANGUAGE.fullmatch(text):
        return text
    return _LANGUAGE_NAMES.get(text.split("(", 1)[0].strip().lower(), "")


def language_key(value):
    """The language ``value`` names, as one key: "ja", "jpn" and "ja-JP"
    are all "ja"; "pt-BR", "por" and "pt" are all "pt". None for none."""
    value = _language(value)
    if value is None:
        return None
    base = value.replace("_", "-").split("-", 1)[0]
    return _TWO_LETTER.get(base, base) or None


def _streams(source, stream_type):
    return [s for s in ((source or {}).get("MediaStreams") or [])
            if isinstance(s, dict) and s.get("Type") == stream_type]


def describe(source, index, stream_type):
    """The stream ``index`` of ``source`` as kept: what `rank` matches a later
    episode's streams by. None when ``source`` has no such stream. 1.25.3: an
    audio name that is not believed (`audio_names`) is left out."""
    streams = _streams(source, stream_type)
    doubted = stream_type == "Audio" and audio_names.is_doubted(index, source)
    for rel, stream in enumerate(streams):
        if stream.get("Index") == index:
            return {
                "language": _language(stream.get("Language")),
                "title": None if doubted
                else _text(stream.get("DisplayTitle")),
                "codec": _text(stream.get("Codec")),
                "rel": rel,
                "forced": stream.get("IsForced") is True,
                "hearingImpaired": stream.get("IsHearingImpaired") is True,
            }
    return None


def _usable(source, stream_type, kept):
    """1.25.3: the streams `rank` may pick, by Index; None: all of them. A
    commentary is never carried from title to title (`audio_names`), an audio
    description only when one was kept."""
    if stream_type != "Audio":
        return None
    description = audio_names.says_description(kept.get("title"))
    return {t.index for t in audio_names.read(source)
            if not t.commentary and (description or not t.description)}


def rank(kept, source, stream_type):
    """The stream of ``source`` that best matches ``kept`` (a `describe`), as
    `player._rank_stream` matches the previous episode's: +2 language, +2
    display title, +1 position among the streams of its type, +1 codec; a
    match needs 3. Its Index, or None. 1.13 silo2: the language matches in
    any of its forms (`language_key`); of two streams that score the same,
    the one whose tag is the kept one exactly ("pt-br" over "pt-pt") wins.
    1.25.3: audio is never matched to a commentary; of one kept before that (or
    by Silo's own app) only the language counts; and the match is the normal
    audio of a file with swapped names (`audio_names.normal`)."""
    if not isinstance(kept, dict):
        return None
    usable = _usable(source, stream_type, kept)
    least = 3
    if usable is not None and audio_names.says_commentary(kept.get("title")):
        kept = {"language": kept.get("language")}
        least = 2
    best_score, best_exact, best_index = 0, False, None
    kept_language = kept.get("language")
    kept_key = language_key(kept_language)
    for rel, stream in enumerate(_streams(source, stream_type)):
        if usable is not None and stream.get("Index") not in usable:
            continue
        score = 0
        if kept.get("codec") and kept["codec"] == _text(stream.get("Codec")):
            score += 1
        if kept.get("rel") == rel:
            score += 1
        if kept.get("title") and kept["title"] == _text(
                stream.get("DisplayTitle")):
            score += 2
        if kept_key and kept_key == language_key(stream.get("Language")):
            score += 2
        exact = bool(kept_language) and _language(kept_language) ==             _language(stream.get("Language"))
        if score >= least and (score, exact) > (best_score, best_exact):
            best_score, best_exact = score, exact
            best_index = stream.get("Index")
    if usable is not None and best_index is not None and \
            not audio_names.says_description(kept.get("title")):
        return audio_names.instead(best_index, source)
    return best_index


def _name_of(source, index):
    return next((_text(s.get("Title")) for s in _streams(source, "Audio")
                 if s.get("Index") == index), None)


def title_track(kept, source):
    """1.25.3: the audio of ``source`` picked by hand for this very title
    (`TrackChoices.keep_title_audio`): the same track where it was, else the
    only one like it (another version of the title). Its Index, or None."""
    if not isinstance(kept, dict):
        return None
    same = [s.get("Index") for s in _streams(source, "Audio")
            if language_key(s.get("Language")) == language_key(
                kept.get("language"))
            and _text(s.get("Title")) == kept.get("name")
            and _text(s.get("Codec")) == kept.get("codec")]
    if kept.get("index") in same:
        return kept["index"]
    return same[0] if len(same) == 1 else None


def by_language(kept, source):
    """A subtitle of ``source`` in the kept choice's language: the one whose
    forced and hearing-impaired flags match it best, the source's default
    first among equals, then the first. None when it has none in that
    language (the Subtitles mode then picks)."""
    language = (kept or {}).get("language")
    if not language:
        return None
    default = (source or {}).get("DefaultSubtitleStreamIndex")
    best = None
    for stream in _streams(source, "Subtitle"):
        if _language(stream.get("Language")) != language:
            continue
        score = (
            (stream.get("IsForced") is True) == bool(kept.get("forced")),
            (stream.get("IsHearingImpaired") is True)
            == bool(kept.get("hearingImpaired")),
            stream.get("Index") == default,
        )
        score = (score[0] + score[1], score[2])
        if best is None or score > best[0]:
            best = (score, stream.get("Index"))
    return None if best is None else best[1]


def _audio_language(source, aid):
    """The language of the audio that plays: ``aid``, else the source's
    default audio, else its first."""
    audio = _streams(source, "Audio")
    for index in (aid, (source or {}).get("DefaultAudioStreamIndex")):
        if index is None:
            continue
        for stream in audio:
            if stream.get("Index") == index:
                return _language(stream.get("Language"))
    return _language(audio[0].get("Language")) if audio else None


def forced_track(source, aid=None):
    """1.12.3 play (the review): the forced subtitle a kept "off" still
    starts with -- a forced track carries only the lines in another language
    than the audio's (a film's alien or foreign speech), which "subtitles
    off" never meant to hide. The source's forced default (the server's
    default subtitle, or a track flagged default, that is forced), else a
    forced one in the language of the audio that plays (``aid``). Its
    Index, or None."""
    forced = [s for s in _streams(source, "Subtitle")
              if s.get("IsForced") is True]
    if not forced:
        return None
    default = (source or {}).get("DefaultSubtitleStreamIndex")
    for stream in forced:
        if stream.get("Index") == default:
            return stream.get("Index")
    for stream in forced:
        if stream.get("IsDefault") is True:
            return stream.get("Index")
    language = _audio_language(source, aid)
    if language:
        for stream in forced:
            if _language(stream.get("Language")) == language:
                return stream.get("Index")
    return None


#: The Subtitles mode under which the server starts no subtitle at all, not
#: even a forced one (Jellyfin's ``SubtitlePlaybackMode.None``).
NO_SUBTITLES_MODE = "None"


def _off(video, source, kept, mode=None):
    """A kept "off" on ``video``: subtitles off, but for a forced track
    (`forced_track`) unless the one turned off was forced itself
    (``forcedOff``) or the Subtitles mode is "None", which starts none
    either. What was applied, for the log."""
    forced = None if (kept.get("forcedOff") or mode == NO_SUBTITLES_MODE)         else forced_track(source, getattr(video, "aid", None))
    video.sid = -1 if forced is None else forced
    return "" if forced is None else ", a forced track on"


def _mode_differs(kept, mode):
    """A kept subtitle choice made under another Subtitles mode than ``mode``
    (both known)."""
    made = kept.get("mode") if isinstance(kept, dict) else None
    return isinstance(made, str) and isinstance(mode, str) and made != mode


def _clean_subtitle(value):
    if not isinstance(value, dict):
        return None
    if value.get("off") is True:
        out = {"off": True, "forcedOff": value.get("forcedOff") is True}
    elif isinstance(value.get("rel"), int) or value.get("language"):
        out = {k: value.get(k) for k in ("language", "title", "codec")}
        out["rel"] = value.get("rel") if isinstance(value.get("rel"), int) \
            else None
        out["forced"] = value.get("forced") is True
        out["hearingImpaired"] = value.get("hearingImpaired") is True
    else:
        return None
    out["mode"] = value.get("mode") if isinstance(value.get("mode"), str) \
        else None
    out["at"] = value.get("at") if isinstance(value.get("at"), int) else 0
    return out


def _clean_audio(value):
    if not isinstance(value, dict):
        return None
    out = {k: value.get(k) for k in ("language", "title", "codec")}
    out["rel"] = value.get("rel") if isinstance(value.get("rel"), int) else None
    out["at"] = value.get("at") if isinstance(value.get("at"), int) else 0
    return out


def _clean_title(value):
    if not isinstance(value, dict) or not isinstance(value.get("index"), int):
        return None
    out = {k: _text(value.get(k)) for k in ("language", "name", "codec")}
    out["index"] = value["index"]
    out["at"] = value.get("at") if isinstance(value.get("at"), int) else 0
    return out


def _clean_profile(value):
    """The profile-wide subtitles: ``{"on": bool, "language", "forced",
    "hearingImpaired", "forcedOff", "mode", "at"}``, or None."""
    if not isinstance(value, dict) or not isinstance(value.get("on"), bool):
        return None
    return {
        "on": value["on"],
        "language": _language(value.get("language")) if value["on"] else None,
        "forced": value.get("forced") is True,
        "hearingImpaired": value.get("hearingImpaired") is True,
        # turned off from a forced track: the forced ones stay off too
        "forcedOff": not value["on"] and value.get("forcedOff") is True,
        "mode": value.get("mode") if isinstance(value.get("mode"), str)
        else None,
        "at": value.get("at") if isinstance(value.get("at"), int) else 0,
    }


def _clean_account(value):
    """One account as read from the file, each part on its own: a show (or
    the profile-wide subtitles) that does not read is dropped, never the
    account, nor the others (the review, 1.12.3)."""
    if not isinstance(value, dict):
        return None
    shows = {}
    kept = value.get("shows")
    for series, show in (kept.items() if isinstance(kept, dict) else ()):
        try:
            if not isinstance(series, str) or not isinstance(show, dict):
                continue
            audio = _clean_audio(show.get("audio"))
            subtitle = _clean_subtitle(show.get("subtitle"))
        except Exception:
            continue
        if audio or subtitle:
            shows[series] = {"audio": audio, "subtitle": subtitle}
    try:
        subtitles = _clean_profile(value.get("subtitles"))
    except Exception:
        subtitles = None
    titles = value.get("titles")
    titles = {k: _clean_title(v) for k, v in (
        titles.items() if isinstance(titles, dict) else ())
        if isinstance(k, str)}
    return {"subtitles": subtitles, "shows": shows,
            "titles": {k: v for k, v in titles.items() if v}}


def _latest(show):
    return max((part or {}).get("at", 0)
               for part in (show.get("audio"), show.get("subtitle")))


class TrackChoices:
    """`CHOICES_FILE`: re-read when it changes on disk, written whole and
    atomically (`durable.replace_file`). With no path it only lives in
    memory (tests, and a backend with no config directory yet)."""

    def __init__(self, path=None, clock=time.time):
        self.path = path
        self._clock = clock
        self._lock = threading.RLock()
        self._accounts = {}
        self._stamp = None
        #: The file could not be read just now (not its content: the disk,
        #: a lock another program holds): what is in memory is kept, and
        #: nothing is written over the file until a read works again.
        self._unread = False

    # -- disk --------------------------------------------------------------

    def _load(self):
        if not self.path:
            return
        try:
            stamp = os.stat(self.path).st_mtime_ns
        except FileNotFoundError:
            if self._stamp is not None:
                self._accounts = {}     # deleted underneath us
            self._stamp = None
            self._unread = False
            return
        except OSError:
            self._could_not_read()
            return
        if stamp == self._stamp:
            self._unread = False
            return
        try:
            with open(self.path, "r", encoding="utf-8") as handle:
                text = handle.read()
        except OSError:
            # the review (1.12.3): a read error is not a bad file: the
            # choices in memory stay, and the next save would have written
            # only them over every account's
            self._could_not_read()
            return
        self._unread = False
        try:
            data = json.loads(text)
            accounts = data.get("accounts") if isinstance(data, dict) \
                else None
            if not isinstance(accounts, dict):
                raise ValueError("no accounts")
        except Exception:
            log.warning("%s is unreadable; kept track choices start over (a "
                        "copy is kept beside it)", CHOICES_FILE)
            self._accounts = {}
            try:
                os.replace(self.path, self.path + ".corrupt")
            except OSError:
                pass
            self._stamp = None
            return
        self._accounts = {}
        for key, value in accounts.items():
            # each account on its own (`_clean_account`)
            account = _clean_account(value) if isinstance(key, str) \
                else None
            if account is not None:
                self._accounts[key] = account
        self._stamp = stamp

    def _could_not_read(self):
        if not self._unread:
            log.warning("%s could not be read just now; the kept track "
                        "choices in memory are used, and none is saved until "
                        "it can be", CHOICES_FILE)
        self._unread = True

    def _save(self):
        if not self.path or self._unread:
            return
        try:
            from . import durable

            self._trim()
            data = {"version": FILE_VERSION, "accounts": self._accounts}
            durable.replace_file(
                self.path, json.dumps(data, indent=1, sort_keys=True))
            self._stamp = os.stat(self.path).st_mtime_ns
        except Exception:
            log.warning("could not save the kept track choices",
                        exc_info=True)

    def _trim(self):
        for account in self._accounts.values():
            shows = account["shows"]
            if len(shows) > MAX_SHOWS:
                keep = sorted(shows, key=lambda s: _latest(shows[s]),
                              reverse=True)[:MAX_SHOWS]
                account["shows"] = {s: shows[s] for s in keep}
            titles = account["titles"]
            if len(titles) > MAX_TITLES:
                keep = sorted(titles, key=lambda t: titles[t]["at"],
                              reverse=True)[:MAX_TITLES]
                account["titles"] = {t: titles[t] for t in keep}
        if len(self._accounts) > MAX_ACCOUNTS:
            def last(key):
                account = self._accounts[key]
                profile = account.get("subtitles") or {}
                return max([profile.get("at", 0)] + [
                    _latest(s) for s in account["shows"].values()] + [
                    t["at"] for t in account["titles"].values()])
            keep = sorted(self._accounts, key=last,
                          reverse=True)[:MAX_ACCOUNTS]
            self._accounts = {k: self._accounts[k] for k in keep}

    def _account(self, account, create=False):
        entry = self._accounts.get(account)
        if entry is None and create:
            entry = self._accounts[account] = {"subtitles": None, "shows": {},
                                               "titles": {}}
        return entry

    def _now(self):
        return int(self._clock())

    # -- reading -----------------------------------------------------------

    def subtitles(self, account, mode=None):
        """The profile-wide subtitles of ``account``, or None; one made under
        another Subtitles mode than ``mode`` is dropped."""
        if not account:
            return None
        with self._lock:
            self._load()
            entry = self._account(account)
            kept = entry.get("subtitles") if entry else None
            if kept is None:
                return None
            if _mode_differs(kept, mode):
                entry["subtitles"] = None
                self._save()
                log.info("A kept subtitles choice was made under another "
                         "Subtitles mode: dropped.")
                return None
            return dict(kept)

    def show(self, account, series, mode=None):
        """``{"audio", "subtitle"}`` kept for the show ``series`` of
        ``account``, or None; its subtitles made under another Subtitles
        mode than ``mode`` are dropped (its audio stays)."""
        series = skip_rules._norm_id(series)
        if not account or not series:
            return None
        with self._lock:
            self._load()
            entry = self._account(account)
            show = (entry or {}).get("shows", {}).get(series)
            if show is None:
                return None
            if show.get("subtitle") and _mode_differs(show["subtitle"], mode):
                show["subtitle"] = None
                if not show.get("audio"):
                    del entry["shows"][series]
                self._save()
                log.info("A show's kept subtitles were made under another "
                         "Subtitles mode: dropped.")
            return {"audio": dict(show["audio"]) if show.get("audio") else None,
                    "subtitle": dict(show["subtitle"])
                    if show.get("subtitle") else None}

    def title_audio(self, account, item_id):
        """1.25.3: the commentary picked by hand for the title ``item_id``, or
        None."""
        item_id = skip_rules._norm_id(item_id)
        if not account or not item_id:
            return None
        with self._lock:
            self._load()
            kept = (self._account(account) or {}).get("titles", {}).get(
                item_id)
            return dict(kept) if kept else None

    # -- writing -----------------------------------------------------------

    def keep_title_audio(self, account, item_id, picked):
        """1.25.3: the viewer picked a commentary (``picked``: its index,
        language, name and codec) in the title ``item_id``: kept for that title
        alone. None: a normal audio, which ends it. Whether anything
        changed."""
        item_id = skip_rules._norm_id(item_id)
        if not account or not item_id:
            return False
        with self._lock:
            self._load()
            entry = self._account(account, create=picked is not None)
            if picked is None:
                if entry is None or item_id not in entry["titles"]:
                    return False
                del entry["titles"][item_id]
            else:
                entry["titles"][item_id] = _clean_title(
                    dict(picked, at=self._now()))
            self._save()
            return True

    def keep_subtitles(self, account, series, described, mode=None,
                       forced_off=False):
        """The viewer turned subtitles off (``described`` None) or on, to the
        stream ``described`` (`describe`): for ``account``, and for the show
        ``series`` when it is one. ``forced_off``: the track turned off was
        a forced one, so a later start keeps the forced ones off too."""
        if not account:
            return
        now = self._now()
        if described is None:
            profile = {"on": False, "language": None, "forced": False,
                       "hearingImpaired": False,
                       "forcedOff": bool(forced_off)}
            show = {"off": True, "forcedOff": bool(forced_off)}
        else:
            profile = {"on": True, "language": described.get("language"),
                       "forced": bool(described.get("forced")),
                       "hearingImpaired": bool(
                           described.get("hearingImpaired"))}
            show = dict(described)
        profile.update(mode=mode, at=now)
        show.update(mode=mode, at=now)
        series = skip_rules._norm_id(series)
        with self._lock:
            self._load()
            entry = self._account(account, create=True)
            entry["subtitles"] = profile
            if series:
                kept = entry["shows"].setdefault(
                    series, {"audio": None, "subtitle": None})
                kept["subtitle"] = _clean_subtitle(show)
            self._save()

    def keep_audio(self, account, series, described):
        """The viewer picked the audio ``described`` in an episode of the show
        ``series``."""
        series = skip_rules._norm_id(series)
        if not account or not series or not described:
            return
        audio = {k: described.get(k) for k in ("language", "title", "codec",
                                               "rel")}
        audio["at"] = self._now()
        with self._lock:
            self._load()
            entry = self._account(account, create=True)
            kept = entry["shows"].setdefault(
                series, {"audio": None, "subtitle": None})
            kept["audio"] = audio
            self._save()

    def forget_subtitles(self, account):
        """Settings changed the Subtitles mode: the account's kept subtitles
        go, profile-wide and in every show (the audio per show stays).
        Whether anything was kept."""
        if not account:
            return False
        with self._lock:
            self._load()
            entry = self._account(account)
            if entry is None:
                return False
            changed = entry.get("subtitles") is not None
            entry["subtitles"] = None
            for series in list(entry["shows"]):
                show = entry["shows"][series]
                if show.get("subtitle") is not None:
                    changed = True
                    show["subtitle"] = None
                    if not show.get("audio"):
                        del entry["shows"][series]
            if changed:
                self._save()
            return changed


_store = None
_store_path = object()
_store_lock = threading.Lock()


def store():
    """The store in the backend's config directory (in memory before one is
    known)."""
    global _store, _store_path
    from . import conf

    base = os.path.dirname(conf.config_path) if conf.config_path else None
    path = os.path.join(base, CHOICES_FILE) if base else None
    with _store_lock:
        if _store is None or path != _store_path:
            _store, _store_path = TrackChoices(path), path
        return _store


# -- applying them, and keeping them ------------------------------------------

def _remembers():
    """The shim's ``remember_audio_track``/``remember_subtitle_track``: the
    per-show choices follow them, as the next episode's memory does
    (`player._apply_remembered_tracks`). The profile-wide on/off does not:
    it is the owner's own ask."""
    from .conf import settings

    return (bool(getattr(settings, "remember_audio_track", True)),
            bool(getattr(settings, "remember_subtitle_track", True)))


# -- 1.13 silo2 (#3): a show's audio kept on Silo too -----------------------

#: How long a play's first item waits for Silo's kept audio of its show (s),
#: counted from the ``play``'s arrival (1.14).
SILO_AUDIO_WAIT = 3.0

#: 1.14: the least a play waits for it, however late its start: the UI's
#: answer of a read it began with the play is a round trip.
SILO_AUDIO_LEAST = 0.25


def audio_count(source):
    """1.14: how many audio streams a media source lists; None when it lists
    no streams at all (not known before the negotiation)."""
    streams = (source or {}).get("MediaStreams") if isinstance(
        source, dict) else None
    if not isinstance(streams, list) or not streams:
        return None
    return sum(1 for s in streams
               if isinstance(s, dict) and s.get("Type") == "Audio")


def remembers_audio():
    """The shim's ``remember_audio_track``: a show's audio is kept and used
    only while it is on (here and on Silo alike)."""
    return _remembers()[0]


def _seconds(value):
    return value if isinstance(value, int) and not isinstance(value, bool) \
        and value >= 0 else 0


def from_silo(pref):
    """Silo's kept audio of a show (``get_audio_pref``'s answer) as a kept
    audio, matched by `rank` as this PC's is: the signature's language (else
    ``audioLanguage``), title and codec, and ``audioTrackIndex`` as the
    track's position among the audio streams; ``at``, ``updatedAt``. None
    for none, or for "no track" (-1)."""
    if not isinstance(pref, dict):
        return None
    index = pref.get("audioTrackIndex")
    if not isinstance(index, int) or isinstance(index, bool) or index < 0:
        return None
    signature = pref.get("trackSignature")
    signature = signature if isinstance(signature, dict) else {}
    return {
        "language": _language(signature.get("language"))
        or _language(pref.get("audioLanguage")),
        "title": _text(signature.get("title")),
        "codec": _text(signature.get("codec")),
        "rel": index,
        "at": _seconds(pref.get("updatedAt")),
    }


def to_silo(described):
    """A kept audio (`describe`'s) as ``set_audio_pref``'s args, less the
    show's id."""
    described = described or {}
    signature = {}
    for key in ("language", "title", "codec"):
        text = _text(described.get(key))
        if text is not None:
            signature[key] = text
    rel = described.get("rel")
    return {
        # 1.14: a language Silo takes, or none (the tag stays in the signature)
        "audioLanguage": silo_language(signature.get("language")),
        "audioTrackIndex": rel if isinstance(rel, int)
        and not isinstance(rel, bool) and rel >= 0 else -1,
        "trackSignature": signature,
    }


def newer_audio(here, silo):
    """The show's audio that wins: the newer of this PC's (``here``) and
    Silo's; equal, this PC's. Either may be None."""
    if silo is None:
        return here
    if here is None:
        return silo
    return silo if _seconds(silo.get("at")) > _seconds(here.get("at")) \
        else here


def apply_title(video, account, store_=None):
    """1.25.3: any start of a title that is not a restart: the commentary picked
    by hand for it before, over the shim's own rule. Whether there was one. Not
    over an explicit pick, which is kept for the title here instead."""
    if video is None or not account:
        return False
    store_ = store_ or store()
    finder = getattr(video, "source_for_track_rules", None)
    source = (finder() if finder is not None else None) or {}
    if getattr(video, "explicit_tracks", False):
        keep_title(video, getattr(video, "aid", None), source, account, store_)
        return False
    if not remembers_audio():
        return False
    item = getattr(video, "item", None) or {}
    index = title_track(store_.title_audio(account, item.get("Id")), source)
    if index is None:
        return False
    resolve = getattr(video, "resolve_tracks_for_negotiation", None)
    if resolve is not None:
        resolve()
    video.aid = index
    audio_names.mark_kept(video, audio_names.TITLE)
    return True


def keep_title(video, aid, source, account, store_):
    """1.25.3: the audio ``aid`` a person picked on ``video``: kept for the
    title alone when it is no normal audio, which ends such a pick. Whether it
    is the title's alone."""
    item_id = (getattr(video, "item", None) or {}).get("Id")
    if aid is None or audio_count(source) is None:
        return False
    if not audio_names.is_odd(aid, source):
        store_.keep_title_audio(account, item_id, None)
        return False
    described = describe(source, aid, "Audio") or {}
    store_.keep_title_audio(account, item_id, {
        "index": aid, "language": described.get("language"),
        "name": _name_of(source, aid), "codec": described.get("codec")})
    return True


def apply_kept(video, account, mode=None, store_=None, silo_audio=None):
    """A play's first item (``is_initial_play``, not a restart): its tracks
    from the kept choices, before the negotiation -- the show's audio and
    subtitles, else the profile-wide subtitles. Never over an explicit pick
    (the details page's). Returns what was applied, for the log: a list of
    ``"show audio"``, ``"show subtitles"``, ``"subtitles off"``,
    ``"subtitles on"``. 1.13 silo2 (#3): ``silo_audio``, the show's audio as
    Silo keeps it (`from_silo`): the newer of it and this PC's is used
    (``"show audio (Silo's)"`` when it was Silo's)."""
    if video is None or getattr(video, "explicit_tracks", False) or not account:
        return []
    store_ = store_ or store()
    # The shim's own rule first (the chain's step 1), so the kept choice goes
    # over it and the negotiation does not run it again (`_tracks_resolved`).
    resolve = getattr(video, "resolve_tracks_for_negotiation", None)
    if resolve is not None:
        resolve()
    finder = getattr(video, "source_for_track_rules", None)
    source = (finder() if finder is not None else None) or {}
    item = getattr(video, "item", None) or {}
    applied = []
    subtitles_decided = False
    remember_audio, remember_subtitle = _remembers()
    show = store_.show(account, skip_rules.series_id(item), mode)
    # 1.13 silo2 (#3): this PC's audio of the show, or Silo's when newer. The
    # review's Major 1: the newer one that matches none of this episode's
    # tracks gives way to the other, so a choice Silo's own app saved in a form
    # nothing here matches never drops this PC's.
    here_audio = (show or {}).get("audio")
    newer = newer_audio(here_audio, silo_audio)
    other = here_audio if newer is silo_audio else silo_audio
    audio, used = None, None
    # 1.25.3: the title's own commentary (`apply_title`) stays
    by_title = audio_names.kept(video) == audio_names.TITLE
    for choice in ((newer, other) if remember_audio and not by_title else ()):
        audio = rank(choice, source, "Audio") if choice else None
        if audio is not None:
            used = choice
            break
    if audio is not None:
        video.aid = audio
        audio_names.mark_kept(video, audio_names.SHOW)  # 1.25.3
        applied.append("show audio" + (" (Silo's)" if used is silo_audio
                                       else ""))
    if show:
        subtitle = show.get("subtitle") if remember_subtitle else None
        if subtitle and subtitle.get("off"):
            applied.append("show subtitles off" + _off(video, source,
                                                       subtitle, mode))
            subtitles_decided = True
        elif subtitle:
            match = rank(subtitle, source, "Subtitle")
            if match is not None:
                video.sid = match
                subtitles_decided = True
                applied.append("show subtitles")
    if not subtitles_decided:
        kept = store_.subtitles(account, mode)
        if kept and not kept["on"]:
            applied.append("subtitles off" + _off(video, source, kept,
                                                  mode))
        elif kept:
            match = by_language(kept, source)
            if match is not None:
                video.sid = match
                applied.append("subtitles on")
    return applied


def keep_pick(video, aid, sid, account, mode=None, store_=None,
              sid_before=None, on_audio=None):
    """The viewer's pick on ``video`` (``set_streams``' ``aid``/``sid``, each
    None when not changed), once it took: kept for the account and the
    show. ``sid_before``: the subtitle it changed from (a forced one turned
    off keeps the forced ones off). 1.13 silo2 (#3): ``on_audio(series,
    described)`` hears an audio pick kept for a show, after it is kept here
    (the bridge sends it to Silo). Returns what was kept, for the log."""
    if video is None or not account:
        return []
    store_ = store_ or store()
    source = getattr(video, "media_source", None) or {}
    series = skip_rules.series_id(getattr(video, "item", None) or {})
    kept = []
    if sid is not None and getattr(video, "sid", None) == sid:
        if sid == -1:
            was = describe(source, sid_before, "Subtitle") \
                if sid_before is not None and sid_before != -1 else None
            forced_off = bool(was and was.get("forced"))
            store_.keep_subtitles(account, series, None, mode,
                                  forced_off=forced_off)
            kept.append("subtitles off" + (", forced too" if forced_off
                                           else ""))
        else:
            described = describe(source, sid, "Subtitle")
            if described is not None:
                store_.keep_subtitles(account, series, described, mode)
                kept.append("subtitles on")
    if aid is not None and getattr(video, "aid", None) == aid:
        # 1.25.3: a commentary is this title's alone: not the show's audio, and
        # never sent to Silo
        if keep_title(video, aid, source, account, store_):
            kept.append("this title's audio")
            return kept
        described = describe(source, aid, "Audio") if series else None
        if described is not None:
            store_.keep_audio(account, series, described)
            kept.append("show audio")
            if on_audio is not None and remembers_audio():
                on_audio(series, described)  # 1.13 silo2 (#3)
    return kept
