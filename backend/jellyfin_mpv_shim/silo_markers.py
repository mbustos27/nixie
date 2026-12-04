"""1.10 silo (B3): Silo's own markers of an item's version (docs/BRIDGE.md
section 4 ``set_markers``; section 5 ``segments`` with ``source: "silo"``).

The UI reads them through its kept native Silo session and hands them over:
the backend never talks to Silo's own API and holds no Silo token. They are
held here, in memory, per account, item and version (a film's extended cut
has its own credits), for the newest `HELD` versions, and laid over the
segments of that version when it starts (`intro_sources.augment`, and again
once its start is done: `bridge_skip.after_start`) or at once while it plays
or opens (`bridge_skip.cmd_set_markers`). What came last is Silo's whole say
for that version: an empty set takes away the Silo segments it had, and
what they had taken the place of comes back.

Precedence per type: silo > server > chapters > online > learned. A skip
rule the viewer said yes to (origin ``"learned"``) yields to a Silo intro or
credits it covers at least half of: Silo comes first where it has a marker,
and Nixie's learned skips fill what it has not. Such a rule set to skip by
itself ("always") still skips that part by itself (the Silo segment carries
its action). A rule the viewer marked (origin ``"marked"``) is the viewer's
own word for the part and takes its place, as it takes any other segment's
(`skip_rules.add_rules`).

Nothing here raises into playback: every entry point catches and logs.
"""

import logging
import threading
from collections import OrderedDict

log = logging.getLogger("silo_markers")

SOURCE_SILO = "silo"
#: The segment types Silo's markers map to: intro, credits, recap, preview.
TYPES = ("Intro", "Outro", "Recap", "Preview")
#: Where Silo's marker came from: set by hand, or found (Silo's detection
#: or a marker provider).
BY = ("manual", "found")
MAX_MARKERS = 8
#: The versions whose markers are held (the newest).
HELD = 64
#: The sources a Silo marker of the same type takes the place of.
OUTRANKS = ("server", "chapters", "online", "learned")
#: A marker that arrives once the position is this far past its start is
#: listed but not skipped by itself: no jump the viewer did not see coming.
LATE_MARGIN = 1.0

_lock = threading.Lock()
#: (account, item id, version id) -> [(type, start, end, by)]
_held = OrderedDict()


def _id(value):
    return str(value or "").strip().replace("-", "").lower()


def _key(account, item_id, source_id):
    return (account or "", _id(item_id), _id(source_id))


def hold(account, item_id, markers, source_id=None):
    """Keeps ``markers`` (``[(type, start, end, by)]``, seconds; empty: Silo
    has none) as Silo's for version ``source_id`` of ``item_id`` of
    ``account`` (the newest `HELD` versions)."""
    with _lock:
        key = _key(account, item_id, source_id)
        _held.pop(key, None)
        _held[key] = list(markers or ())
        while len(_held) > HELD:
            _held.popitem(last=False)


def held(account, item_id, source_id=None):
    """Silo's markers held for the version, or None when none came."""
    with _lock:
        markers = _held.get(_key(account, item_id, source_id))
        return list(markers) if markers is not None else None


def clear():
    with _lock:
        _held.clear()


def video_item_id(video):
    item = getattr(video, "item", None) or {}
    return getattr(video, "item_id", None) or item.get("Id")


def video_source_id(video):
    """The version a video plays (the media source the negotiation chose,
    else the one asked for); None when not known yet."""
    source = getattr(video, "media_source", None)
    if isinstance(source, dict) and source.get("Id"):
        return source["Id"]
    return getattr(video, "srcid", None)


def is_version(video, item_id, source_id):
    """Whether ``video`` is that item's version (ids compared without case
    or dashes)."""
    return (video is not None and _id(video_item_id(video)) == _id(item_id)
            and _id(video_source_id(video)) == _id(source_id))


def _overlap(a_start, a_end, b_start, b_end):
    return max(0.0, min(a_end, b_end) - max(a_start, b_start))


def _rule_span(segment):
    start = getattr(segment, "rule_start", None)
    end = getattr(segment, "rule_end", None)
    if start is None or end is None:
        return segment.start, segment.end
    return start, end


def covering_rule(segments, start, end):
    """The rule segment among ``segments`` that covers at least half of
    ``start``..``end`` (`skip_rules.add_rules`' test), or None."""
    span = max(0.001, end - start)
    for segment in segments:
        if getattr(segment, "source", None) != "rule":
            continue
        rule_start, rule_end = _rule_span(segment)
        if _overlap(rule_start, rule_end, start, end) >= 0.5 * span:
            return segment
    return None


def carry_rule_action(segment, rule_id, action):
    """A learned rule set to skip by itself yielded to Silo's ``segment``:
    the part is still skipped by itself (`skip_rules.add_rules`). Taken off
    again before the rules are laid over anew (`release_rule_actions`)."""
    if action == "always":
        segment.action = "always"
        segment.action_from_rule = rule_id


def release_rule_actions(segments):
    """Before the rules are laid over again (`bridge_skip.refresh_rules`):
    the actions Silo's segments carried for learned rules go (a rule
    forgotten leaves the part to its type's own action)."""
    for segment in segments:
        if getattr(segment, "action_from_rule", None):
            segment.action = None
            segment.action_from_rule = None


def _same(a, kind, start, end, by):
    return (getattr(a, "source", None) == SOURCE_SILO and a.type == kind
            and abs(a.start - start) < 0.001 and abs(a.end - end) < 0.001
            and getattr(a, "by", None) == by)


def apply(video, make_segment, markers, position=None):
    """Lays Silo's ``markers`` (its whole say for this version) over
    ``video.intros``. Each takes the place of the same type's segments from
    the server, the chapters, the online sources and the learned ranges
    (kept on it, ``outranked``), and of a learned rule over it; a marked rule
    over a Silo intro or credits keeps the part (Silo's marker is what it
    took over). A Silo segment of a type the set no longer has goes, and what
    it had taken the place of comes back. Types set to off are left out.
    ``position`` (seconds, None at an item's start): a marker more than
    `LATE_MARGIN` past its start already is not skipped by itself. Returns
    whether ``video.intros`` changed. Never raises."""
    try:
        from . import conf

        changed = False
        wanted = [(k, float(s), float(e), b if b in BY else "found")
                  for k, s, e, b in markers or ()
                  if conf.segment_action(k) != "off"]
        kinds = {k for k, _s, _e, _b in wanted}
        # what Silo no longer gives: its segments go, what they outranked
        # comes back (a rule that had taken one over keeps the part)
        for old in list(video.intros):
            if (getattr(old, "source", None) == SOURCE_SILO
                    and old.type not in kinds):
                video.intros.remove(old)
                video.intros.extend(getattr(old, "outranked", None) or ())
                changed = True
        for rule in video.intros:
            replaced = getattr(rule, "replaced", None)
            if (getattr(rule, "source", None) == "rule"
                    and getattr(replaced, "source", None) == SOURCE_SILO
                    and replaced.type not in kinds):
                rule.replaced = next(iter(getattr(replaced, "outranked", None)
                                          or ()), None)
        for kind, start, end, by in wanted:
            existing = next((s for s in video.intros
                             if _same(s, kind, start, end, by)), None)
            if existing is not None:
                # already laid over, as it is: a lower source's segment of
                # that type that came since (a start's chapters, read while
                # the markers arrived) goes under it
                for other in list(video.intros):
                    if (other is not existing and other.type == kind
                            and getattr(other, "source", "server")
                            in OUTRANKS):
                        video.intros.remove(other)
                        existing.outranked = (getattr(existing, "outranked",
                                                      None) or []) + [other]
                        changed = True
                continue
            if any(getattr(s, "source", None) == "rule"
                   and _same(getattr(s, "replaced", None) or s, kind, start,
                             end, by) for s in video.intros):
                continue            # a marked rule holds this very marker
            segment = make_segment(kind, start, end, SOURCE_SILO)
            segment.by = by
            segment.outranked = []
            triggered = False
            for other in list(video.intros):
                source = getattr(other, "source", "server")
                if other.type != kind or source not in OUTRANKS + (
                        SOURCE_SILO,):
                    continue
                video.intros.remove(other)
                changed = True
                if source == SOURCE_SILO:
                    segment.outranked.extend(getattr(other, "outranked",
                                                     None) or ())
                else:
                    segment.outranked.append(other)
                if (getattr(other, "has_triggered", False)
                        and _overlap(other.start, other.end, start, end) > 0):
                    triggered = True
            rule = (covering_rule(video.intros, start, end)
                    if kind in ("Intro", "Outro") else None)
            if rule is not None and getattr(rule, "origin", None) != "learned":
                # the viewer's own word for the part: Silo's marker is what
                # the rule took over (back in its place if the rule goes)
                if rule.type == "Commercial":
                    rule.type = kind
                old = getattr(rule, "replaced", None)
                if old is not None and getattr(old, "source", None) not in (
                        SOURCE_SILO, "rule"):
                    segment.outranked.append(old)
                rule.replaced = segment
                segment.has_triggered = triggered or bool(
                    getattr(rule, "has_triggered", False))
                changed = True
                continue
            if rule is not None:
                video.intros.remove(rule)
                triggered = triggered or bool(getattr(rule, "has_triggered",
                                                      False))
                old = getattr(rule, "replaced", None)
                if old is not None and getattr(old, "source", None) not in (
                        SOURCE_SILO, "rule"):
                    segment.outranked.append(old)
                carry_rule_action(segment, getattr(rule, "rule_id", None),
                                  getattr(rule, "action", None))
            if (isinstance(position, (int, float))
                    and position - start > LATE_MARGIN):
                triggered = True
            segment.has_triggered = triggered
            video.intros.append(segment)
            changed = True
        return changed
    except Exception:
        log.debug("could not lay Silo's markers over the segments",
                  exc_info=True)
        return False


def apply_held(video, make_segment, account):
    """At an item's start (`intro_sources.augment`) and once it is done
    (`bridge_skip.after_start`): the markers held for its version, if any
    came. Returns whether ``video.intros`` changed. Never raises."""
    try:
        markers = held(account, video_item_id(video), video_source_id(video))
        if markers is not None:
            return apply(video, make_segment, markers)
    except Exception:
        log.debug("could not apply the held Silo markers", exc_info=True)
    return False
