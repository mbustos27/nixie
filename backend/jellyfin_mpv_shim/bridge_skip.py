"""1.6 skip: the skip rules over the bridge (docs/BRIDGE.md section 4
``set_skip_options``' 1.6 fields, ``skip_rules``, ``add_skip_rule``,
``forget_skip_rules``, ``answer_skip_suggestion``; section 5
``skip_suggestion``).

1.10 silo (B3): and ``set_markers``, Silo's own markers of an item
(`silo_markers`).

Kept out of ``bridge.py`` so the protocol's skip half reads in one place:
``Bridge`` routes the four commands here and calls `account_connected`,
`apply_skip_options` and `suggestion_events` at their seams. The store is
`skip_rules.store()` (``skip-rules.json``, the backend its only writer).
"""

import logging

from . import bridge_protocol as proto
from . import bridge_silo  # 1.21.1: the item's position
from . import silo_markers, skip_rules
from .bridge_protocol import NO_PLAYBACK, NOT_CONNECTED, BridgeError

log = logging.getLogger("bridge_skip")


def account_connected(server):
    """``connect`` succeeded (``server`` is `validate_connect`'s): rules and
    learning are this account's from now on; 1.4's learned intros migrate
    to it if they have not yet."""
    key = None
    try:
        key = skip_rules.account_key(server.get("serverId"),
                                     server.get("userId"), server.get("url"))
    except Exception:
        log.debug("no account for the skip rules", exc_info=True)
    skip_rules.set_account(key)
    if key:
        try:
            skip_rules.store().migrate(key)
        except Exception:
            log.warning("could not migrate the learned intros",
                        exc_info=True)


def account_cleared():
    """No connection: nothing is learned for anyone."""
    skip_rules.set_account(None)


def apply_skip_options(options):
    """The 1.6 fields of a validated ``set_skip_options``: the segment types'
    actions (held in memory, as ``set_auto_play`` holds its own: a save of
    any other setting writes the user's own values, `conf.SESSION_ONLY`)
    and what a rule with no choice of its own does."""
    from . import conf

    actions = options.get("segmentActions")
    for kind, action in (actions or {}).items():
        key = conf.SEGMENT_SETTINGS.get(kind)
        if key is None:
            continue
        conf.SESSION_ONLY.setdefault(key, getattr(conf.settings, key))
        setattr(conf.settings, key, action)
    if options.get("ruleAction") is not None:
        skip_rules.OPTIONS.rule_action = options["ruleAction"]


def _account_for(bridge, args):
    """The account a list or forget is about: the connected one, or before
    ``connect`` the ``serverId`` and ``userId`` given."""
    given = proto.validate_skip_rules_account(args)
    if given is not None:
        return skip_rules.account_key(given["serverId"], given["userId"])
    if not bridge.connected:
        raise BridgeError(NOT_CONNECTED, "send connect first, or name the "
                                         "serverId and userId")
    account = skip_rules.current_account()
    if account is None:
        raise BridgeError(NOT_CONNECTED, "send connect first")
    return account


def cmd_skip_rules(bridge, args):
    """The account's shows with their rules, learned intros and refusal."""
    account = _account_for(bridge, args)
    return skip_rules.listing(skip_rules.store(), account)


def _playing_item(bridge):
    pm = bridge.runtime.pm
    video = bridge._playing(pm) if pm is not None else None
    return video, (getattr(video, "item", None) or {}) if video else {}


def cmd_add_skip_rule(bridge, args):
    """A rule the viewer marked (the player's "Skip a part every episode")
    for ``seriesId``, or the show playing. Applies to the episode playing
    too (`refresh_rules`)."""
    if not bridge.connected:
        raise BridgeError(NOT_CONNECTED, "send connect first")
    request = proto.validate_add_skip_rule(args)
    account = skip_rules.current_account()
    if account is None:
        raise BridgeError(NOT_CONNECTED, "send connect first")
    video, item = _playing_item(bridge)
    series = request["seriesId"]
    name = request["seriesName"]
    if series is None:
        series = skip_rules.series_id(item)
        if series is None:
            raise BridgeError(NO_PLAYBACK, "no episode of a show is playing")
    if name is None and skip_rules.series_id(item) == series:
        name = item.get("SeriesName") if isinstance(
            item.get("SeriesName"), str) else None
    key = "%s:%s" % (account, series)
    try:
        rule_id = skip_rules.store().add_rule(
            key, request["anchor"], request["startS"], request["endS"],
            request["action"], "marked", name)
    except ValueError as error:
        raise BridgeError(proto.BAD_ARGS, str(error))
    log.info("Skip rule %s added (%s, %.1f-%.1f s)", rule_id,
             request["anchor"], request["startS"], request["endS"])
    refresh_rules(bridge, series)
    return {"ruleId": rule_id}


def cmd_forget_skip_rules(bridge, args):
    """Forgets one rule, one show's, or (neither given) all of the
    account's."""
    account = _account_for(bridge, args)
    request = proto.validate_forget_skip_rules(args)
    changed = skip_rules.store().forget(account, request["seriesId"],
                                        request["ruleId"])
    if changed:
        refresh_rules(bridge, request["seriesId"])
    return {"forgotten": changed}


def cmd_answer_skip_suggestion(bridge, args):
    """The viewer's answer to a ``skip_suggestion``: ``yes`` (a rule, which
    applies to the episode playing too), ``not_now``, ``never`` (no more
    suggestions for that show). ``bad_args`` for a suggestion not known (any
    more)."""
    if not bridge.connected:
        raise BridgeError(NOT_CONNECTED, "send connect first")
    request = proto.validate_skip_suggestion_answer(args)
    account = skip_rules.current_account()
    if account is None:
        raise BridgeError(NOT_CONNECTED, "send connect first")
    try:
        bridge.learner.answered(request["id"])
    except Exception:
        log.debug("the watcher did not take the answer", exc_info=True)
    result = skip_rules.store().answer(account, request["id"],
                                       request["answer"], request["action"])
    if result is None:
        raise BridgeError(proto.BAD_ARGS, "no such skip suggestion")
    if result.get("ruleId"):
        refresh_rules(bridge, None)
    return result


def refresh_rules(bridge, series):
    """The episode playing gets its show's rules again (after one was added
    or forgotten), on the action thread; the next ``segments`` shows them.
    ``series`` None: whatever show is playing."""
    pm = bridge.runtime.pm
    video = bridge._playing(pm) if pm is not None else None
    if video is None:
        return
    item = getattr(video, "item", None) or {}
    if series is not None and skip_rules.series_id(item) != series:
        return

    def run():
        if pm._video is not video:
            return
        try:
            from .media import Intro

            key = skip_rules.show_key(item)
            before = {getattr(s, "rule_id", None): s for s in video.intros
                      if getattr(s, "source", None) == skip_rules.SOURCE_RULE}
            kept = [s for s in video.intros
                    if getattr(s, "source", None) != skip_rules.SOURCE_RULE]
            # 1.7.5: what the rules took over comes back first: a rule kept
            # takes its Intro or Outro over again, a forgotten one's returns
            kept += [s for s in skip_rules.taken_over(video.intros)
                     if not any(s is k for k in kept)]
            video.intros[:] = kept
            # 1.10 silo (B3): the action a learned rule lent Silo's segment
            # goes; the rule lends it again below if it is still there
            silo_markers.release_rule_actions(video.intros)
            if key is not None:
                skip_rules.add_rules(video, Intro, key, skip_rules.store())
                # 1.6.1: what this episode already did with each rule (an
                # "always" part skipped stays skipped: no re-arm on a Yes
                # or an Add mid-episode)
                try:
                    # 1.21.1: the item's position (a Silo plan's offset)
                    position = bridge_silo.item_time(
                        video, pm._player.playback_time)
                except Exception:
                    position = None
                for segment in video.intros:
                    if getattr(segment, "source", None) == \
                            skip_rules.SOURCE_RULE:
                        skip_rules.carry_rule_state(
                            before.get(segment.rule_id), segment, position)
        except Exception:
            log.debug("could not refresh the skip rules", exc_info=True)

    try:
        pm.put_task(run)
        bridge.poke()
    except Exception:
        log.debug("could not queue the skip rules' refresh", exc_info=True)


def suggestion_events(watcher):
    """``[("skip_suggestion", data)]`` for what the watcher found."""
    out = []
    for suggestion in watcher.take_suggestions():
        try:
            out.append(("skip_suggestion",
                        proto.skip_suggestion_payload(suggestion)))
        except Exception:
            log.debug("unusable skip suggestion", exc_info=True)
    return out


def segment_extra(segment):
    """What a rule's segment (1.10 silo: or Silo's marker) adds to the
    ``segments`` event, else None."""
    source = getattr(segment, "source", None)
    if source == silo_markers.SOURCE_SILO:      # 1.10 silo (B3)
        return {"by": getattr(segment, "by", None)}
    if source != skip_rules.SOURCE_RULE:
        return None
    return {"ruleId": getattr(segment, "rule_id", None),
            "origin": getattr(segment, "origin", None),
            "anchor": getattr(segment, "anchor", None)}


# -- 1.10 silo (B3): Silo's own markers (BRIDGE.md section 4 ``set_markers``)

def cmd_set_markers(bridge, args):
    """Silo's markers of an item's version, read by the UI through its kept
    native session: held for the account (`silo_markers.hold`), and laid over
    that version's segments at once while it plays, or while it opens (the
    review's Major 2: its start may have read the segments already), on the
    action thread (the next ``segments`` shows them); else when it next
    starts (`intro_sources.augment`, and `after_start` once it is done)."""
    if not bridge.connected:
        raise BridgeError(NOT_CONNECTED, "send connect first")
    request = proto.validate_set_markers(args)
    item, source = request["itemId"], request["mediaSourceId"]
    silo_markers.hold(skip_rules.current_account(), item, request["markers"],
                      source)
    pm = bridge.runtime.pm
    if pm is None:
        return {}
    playing = getattr(pm, "_video", None)
    opening = getattr(bridge, "opening", None)
    if silo_markers.is_version(playing, item, source):
        video, loading = playing, False
    elif silo_markers.is_version(opening, item, source):
        video, loading = opening, True
    else:
        return {}
    markers = request["markers"]

    def run():
        if pm._video is not video and getattr(bridge, "opening",
                                              None) is not video:
            return
        try:
            from .media import Intro

            # during a start mpv's position can still be the outgoing
            # item's: nothing of this item has passed yet
            try:
                position = (None if loading or pm._video is not video
                            or bridge._starting(pm)
                            else pm._player.playback_time)
            except Exception:
                position = None
            if silo_markers.apply(video, Intro, markers, position):
                log.info("Silo's markers laid over the item's segments (%s)",
                         ", ".join(m[0] for m in markers) or "none")
        except Exception:
            log.debug("could not lay Silo's markers over the item",
                      exc_info=True)

    try:
        pm.put_task(run)
        bridge.poke()
    except Exception:
        log.debug("could not queue Silo's markers", exc_info=True)
    return {}


def after_start(bridge, pm, video):
    """A start of ``video`` is done (the bridge's play hook): the markers held
    for its version are laid over again, on the action thread. They may have
    come after its segments were read (`augment`) and before it was the item
    playing; and a lower source's segment that arrived meanwhile goes under
    Silo's. Nothing is queued when none are held for that version (a real
    Jellyfin: its starts are as they were) or while the backend shuts down.
    Never raises."""
    try:
        shutting = getattr(bridge, "_shutdown", None)
        if shutting is not None and shutting.is_set():
            return
        if silo_markers.held(skip_rules.current_account(),
                             silo_markers.video_item_id(video),
                             silo_markers.video_source_id(video)) is None:
            return
    except Exception:
        return

    def run():
        if pm._video is not video:
            return
        try:
            from .media import Intro

            if silo_markers.apply_held(video, Intro,
                                       skip_rules.current_account()):
                log.info("Silo's markers laid over the item's segments once "
                         "its start was done")
        except Exception:
            log.debug("could not lay Silo's markers over the started item",
                      exc_info=True)

    try:
        pm.put_task(run)
        bridge.poke()
    except Exception:
        log.debug("could not queue Silo's markers after a start", exc_info=True)
