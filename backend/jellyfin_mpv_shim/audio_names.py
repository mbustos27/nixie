"""Nixie 1.25.3: which audio track is a commentary, and the one to start with
when nobody picked (docs/BRIDGE.md section 4, "A commentary").

The same rule as Nixie for Android TV's ``AudioNames`` and the UI's
``AudioNames.cs``, with the same cases in each one's tests; change one and
change the others. A track is a commentary by its name. Some files have the
names of their tracks swapped, though: the normal audio is called
"Commentary" and the commentary has no name. So the name is not believed when

- the track has surround sound and more channels than every other track of its
  language (a commentary is stereo or mono), and no other of them is the
  file's default instead; or
- it alone is the default and comes first in its language, beside tracks with
  no name and as many channels: only the name speaks for a commentary then.

Works on a media source's own stream list; a track's name is its ``Title``
(what the file says), never ``DisplayTitle`` (what the server makes of it).
Names are never logged.
"""

import re
import unicodedata

from . import track_choices

_COMMENTARY = (
    "commentary", "audiokommentar", "kommentar", "commentaire", "commentaires",
    "comentario", "comentarios", "comentário", "comentários", "commento",
    "commenti", "commentaar", "komentarz", "komentář", "kommentár",
    "комментарий", "комментарии", "yorum",
)
_DESCRIPTION = (
    "audio descriptions", "audio description", "descriptive audio",
    "descriptive", "described", "visually impaired", "audiodeskription",
    "sehbehindert", "hörfilmfassung", "hörfilm", "ad", "description audio",
    "audiodescripción", "audiodescrizione", "audiodescrição",
    "audiodescriptie", "syntolkning", "synstolkning", "synstolking",
    "kuvailutulkkaus", "audiodeskrypcja", "audiopopis", "тифлокомментарий",
    "sesli betimleme",
)
#: A language's own name for itself, beside its English one.
_OWN_NAMES = {
    "ja": "日本語", "fr": "français", "de": "deutsch", "es": "español",
    "it": "italiano", "pt": "português", "ru": "русский", "zh": "中文",
    "ko": "한국어", "nl": "nederlands", "sv": "svenska", "no": "norsk",
    "da": "dansk", "fi": "suomi", "pl": "polski", "cs": "čeština",
    "sk": "slovenčina", "hu": "magyar", "el": "ελληνικά", "tr": "türkçe",
    "uk": "українська", "ro": "română", "hr": "hrvatski", "vi": "tiếng việt",
    "ca": "català",
}
_LAYOUTS = frozenset(("1.0", "2.0", "2.1", "4.0", "5.0", "5.1", "6.1", "7.1"))
_UNITS = frozenset(("ch", "channel", "channels", "kbps", "kbit", "kb", "khz",
                    "hz", "bit"))
_FORMATS = frozenset((
    "stereo", "mono", "surround", "dolby", "digital", "plus", "atmos",
    "truehd", "ac3", "eac3", "dd", "ddp", "dts", "dtshd", "dtshdma", "dtsx",
    "hd", "ma", "hra", "aac", "heaac", "flac", "pcm", "lpcm", "opus",
    "vorbis", "mp3", "mp2"))
_STEREO = 2
_SHORTEST_NAME = 3


def _fold(text):
    return "".join(c for c in unicodedata.normalize("NFKD", text)
                   if not unicodedata.combining(c)).casefold()


def _word(words):
    """``words`` as whole words of a folded text, any join between their
    parts ("audio description" is "audio-description" too)."""
    parts = (r"[\s\-_]*".join(re.escape(p) for p in _fold(w).split())
             for w in words)
    return re.compile(r"(?<![^\W_])(?:%s)(?![^\W_])" % "|".join(parts))


_COMMENTARY_WORD = _word(_COMMENTARY)
_DESCRIPTION_WORD = _word(_DESCRIPTION)


def says_commentary(name):
    return isinstance(name, str) and bool(_COMMENTARY_WORD.search(_fold(name)))


def says_description(name):
    return isinstance(name, str) and bool(
        _DESCRIPTION_WORD.search(_fold(name)))


class Track:
    """One audio stream as the rule reads it."""

    def __init__(self, at, stream):
        self.at = at
        self.index = stream.get("Index")
        self.language = track_choices.language_key(stream.get("Language"))
        self.tag = stream.get("Language")
        channels = stream.get("Channels")
        self.channels = channels if isinstance(channels, int) \
            and not isinstance(channels, bool) and channels > 0 else None
        self.default = stream.get("IsDefault") is True
        self.name = stream.get("Title") if isinstance(
            stream.get("Title"), str) else None
        self.description = says_description(self.name)
        self.commentary = says_commentary(self.name)
        #: named commentary, and not believed
        self.doubted = False

    @property
    def extra(self):
        return self.commentary or self.description


def read(source):
    """The audio tracks of a media source, in its order, each marked."""
    streams = (source or {}).get("MediaStreams") \
        if isinstance(source, dict) else None
    tracks = [Track(at, s) for at, s in enumerate(
        s for s in (streams or [])
        if isinstance(s, dict) and s.get("Type") == "Audio")]
    for track in [t for t in tracks if _doubted(t, tracks)]:
        track.doubted = True
    for track in tracks:
        track.commentary = track.commentary and not track.doubted
    return tracks


def _may_share(one, other):
    """A track without a language may be in any."""
    return one.language is None or other.language is None \
        or one.language == other.language


def _doubted(track, tracks):
    if not track.commentary or track.description:
        return False
    rivals = [t for t in tracks if t is not track and not t.description
              and _may_share(t, track)]
    if not rivals:
        return False
    return _biggest(track, rivals) or (
        track.at < rivals[0].at and _only_named(track, rivals))


def _biggest(track, rivals):
    if track.channels is None or track.channels <= _STEREO:
        return False
    if not track.default and any(t.default for t in rivals):
        return False
    return all(t.channels is not None and t.channels < track.channels
               for t in rivals)


def _only_named(track, rivals):
    main = [t for t in rivals if not t.commentary]
    if not track.default or track.channels is None or not main:
        return False
    return all(not t.default and t.channels == track.channels
               and _nameless(t, t.tag or track.tag) for t in main)


def _nameless(track, tag):
    """No name, or one that only repeats the language and the format
    ("English Stereo", "DTS 5.1 @ 768 kbps")."""
    if not track.name:
        return True
    text = _fold(track.name)
    key = track_choices.language_key(tag)
    known = [n for n, code in track_choices._LANGUAGE_NAMES.items()
             if code == key]
    known += [w for w in (_OWN_NAMES.get(key), tag, key)
              if isinstance(w, str) and w.strip()]
    if known:
        text = _word(known).sub(" ", text)
    words = [re.sub(r"[-+:]", "", w).strip(".")
             for w in re.split(r"[\s/|,@_()\[\]]+", text)]
    words = [w for w in words if w]
    left = [w for n, w in enumerate(words)
            if not _says_format(w, words[n + 1] if n + 1 < len(words)
                                else None)]
    return not any(c.isdigit() for w in left for c in w) and sum(
        c.isalpha() for w in left for c in w) < _SHORTEST_NAME


def _says_format(word, following):
    """"stereo", "5.1", "ddp5.1", "6ch", and "768" before "kbps"; any other
    number is part of a name."""
    if word in _FORMATS or word in _UNITS:
        return True
    start = re.match(r"[0-9.]*", word).group()
    if start:
        unit = word[len(start):]
        return unit in _UNITS if unit else (
            start in _LAYOUTS or following in _UNITS)
    return any(word.endswith(x) and word[:-len(x)] in _FORMATS
               for x in _LAYOUTS)


def _find(tracks, index):
    return None if index is None else next(
        (t for t in tracks if t.index == index), None)


def normal(pick, tracks):
    """The track to start instead of ``pick``, which nobody chose by hand:
    beside a doubted name, a nameless track of its language is likely the
    commentary, so the doubted one plays. Else ``pick``."""
    if pick.extra or pick.doubted:
        return pick
    doubted = [t for t in tracks if t.doubted and _may_share(t, pick)]
    main = next((t for t in doubted if t.language == pick.language),
                doubted[0] if doubted else None)
    if main is not None and _nameless(pick, pick.tag or main.tag):
        return main
    return pick


def instead(index, source):
    """The Index to start with when a rule or the server picked ``index``: the
    normal audio of its language for a commentary or an audio description,
    else the first normal audio; ``index`` when the file has none."""
    tracks = read(source)
    pick = _find(tracks, index)
    if pick is None:
        return index
    if not pick.extra:
        return normal(pick, tracks).index
    main = [t for t in tracks if not t.extra]
    chosen = next((t for t in main if pick.language is not None
                   and t.language == pick.language),
                  main[0] if main else None)
    return index if chosen is None else normal(chosen, tracks).index


def is_odd(index, source):
    """``index`` is not a normal audio: a commentary, or a nameless track
    beside one whose name is not believed. Picked by hand it holds for its
    own title only."""
    tracks = read(source)
    track = _find(tracks, index)
    return track is not None and (
        track.commentary or normal(track, tracks) is not track)


def is_doubted(index, source):
    track = _find(read(source), index)
    return track is not None and track.doubted


def settle(video):
    """Before a start's negotiation, over the shim's own rule and under the
    remembered tracks: a start nobody picked the audio of does not begin with
    a commentary. Names a track only when the one that would start is not the
    normal audio, so every other start is left to the server as before; on
    Silo, where the UI names the start's tracks, only a track a rule chose.
    Whether it named one."""
    if getattr(video, "explicit_tracks", False) or kept(video) is not None:
        return False
    finder = getattr(video, "source_for_track_rules", None)
    source = (finder() if finder is not None else None) or {}
    index = getattr(video, "aid", None)
    if index is None:
        from . import bridge_silo

        if bridge_silo.is_silo(getattr(video, "client", None)):
            return False
        index = source.get("DefaultAudioStreamIndex")
        if index is None:
            tracks = read(source)
            index = next((t.index for t in tracks if t.default),
                         tracks[0].index if tracks else None)
    chosen = instead(index, source)
    if chosen is None or chosen == index:
        return False
    video.aid = chosen
    return True


#: What `track_choices.apply_kept` chose for a start, on the video.
SHOW, TITLE = "show", "title"


def mark_kept(video, which):
    video.nixie_audio_kept = (getattr(video, "aid", None), which)


def kept(video):
    """`SHOW` or `TITLE` while the audio the video starts with is a kept
    choice; None otherwise."""
    mark = getattr(video, "nixie_audio_kept", None)
    if not isinstance(mark, tuple) or mark[0] != getattr(video, "aid", None):
        return None
    return mark[1]


def remembered(memory, before, video):
    """What the next item's audio is matched against: ``(source, index)`` of
    ``video``, or of the last item or moment before it that played a normal
    audio (``before``; None at the start of a queue, where ``memory`` is
    None). A commentary is its own title's."""
    source = getattr(video, "media_source", None) or {}
    index = getattr(video, "aid", None)
    if is_odd(index, source):
        return before if memory is not None else None
    return source, index
