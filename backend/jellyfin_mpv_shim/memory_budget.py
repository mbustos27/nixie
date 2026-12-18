"""Nixie 1.16 (memory limiter): the demuxer cache, scaled to the memory budget.

``set_memory_budget`` (docs/BRIDGE.md section 4) tells the backend how much memory the
user lets Nixie use, in MB, or null for no limit. mpv's demuxer cache is the one
large, adjustable part of a play (about 270 MB on top of idle at the defaults:
no ``demuxer-max-bytes`` is set, so mpv holds up to 150 MiB ahead and 150 MiB
behind). This turns the budget into those two numbers.

Rules:

* Only ever lowers mpv's own default (150 MiB). A big budget changes nothing.
* A share of the budget: a quarter ahead, a tenth behind (the rest of the
  budget is the shell, the index and the decoder).
* Never under what the file itself needs for ``MIN_AHEAD_SECONDS`` of readahead
  (from the item's bitrate), so a 4K remux on a jittery link keeps the cushion
  that stops it stalling. The floor wins over the budget: a stall is worse
  than 50 MB, and the budget is soft.
* Never under ``FLOOR`` (mpv cannot work in less).
* The user's own choice (``network_buffer`` other than ``default``) is left alone.
"""

import threading

MiB = 1024 * 1024
#: mpv's own default for both ``demuxer-max-bytes`` and ``demuxer-max-back-bytes``.
MPV_DEFAULT = 150 * MiB
#: The smallest forward cache this writes, and the smallest back cache.
FLOOR = 32 * MiB
BACK_FLOOR = 8 * MiB
#: Readahead the cap keeps whatever the budget says, in seconds of the file's own bitrate.
MIN_AHEAD_SECONDS = 12
#: The budget range the protocol accepts, in MB.
MIN_MB = 128
MAX_MB = 65536


class Budget:
    """The budget in MB, or None for no limit; held for the life of the backend."""

    def __init__(self):
        self._lock = threading.Lock()
        self._mb = None

    def set(self, mb):
        with self._lock:
            self._mb = mb

    @property
    def mb(self):
        with self._lock:
            return self._mb


BUDGET = Budget()


def validate(args):
    """``set_memory_budget`` args -> the budget in MB or None. Raises ValueError."""
    if "mb" not in args:
        raise ValueError("mb is required (an integer, or null for no limit)")
    value = args["mb"]
    if value is None:
        return None
    if not isinstance(value, int) or isinstance(value, bool) or not MIN_MB <= value <= MAX_MB:
        raise ValueError("mb must be an integer from %d to %d, or null" % (MIN_MB, MAX_MB))
    return value


def cache_props(budget_mb, bitrate_bps=None):
    """``{mpv property: bytes}`` for this budget and item, or ``{}`` to leave mpv alone."""
    if budget_mb is None:
        return {}
    ahead = int(budget_mb * MiB / 4)
    if isinstance(bitrate_bps, int) and not isinstance(bitrate_bps, bool) and bitrate_bps > 0:
        ahead = max(ahead, bitrate_bps // 8 * MIN_AHEAD_SECONDS)
    ahead = min(MPV_DEFAULT, max(FLOOR, ahead))
    back = min(MPV_DEFAULT, max(BACK_FLOOR, int(budget_mb * MiB / 10)))
    if ahead >= MPV_DEFAULT and back >= MPV_DEFAULT:
        return {}
    return {"demuxer-max-bytes": ahead, "demuxer-max-back-bytes": back}
