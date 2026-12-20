"""Nixie 1.17 (memory limiter): the demuxer cache, capped and scaled to the memory budget.

``set_memory_budget`` (docs/BRIDGE.md section 4) tells the backend how much memory the
user lets Nixie use, in MB (or null), and optionally the forward cache ceiling.
mpv's demuxer cache is the one large, adjustable part of a play. Measured on 4K
HEVC 10-bit at 55 Mbps: mpv.exe is about 265 MB plus its cache, one for one, and
its own default holds 150 MiB ahead *and* 150 MiB behind.

Rules:

* The forward cache is capped at ``cacheMb`` (default 150 MB, ``DEFAULT_CACHE_MB``)
  and a budget lowers it further (a quarter of the budget).
* The back cache is a tenth of the forward cache, at least 15 MB (it only
  serves rewinding inside the buffer; 150/15 saves 137 MB at no cost to playback).
* The forward cache is never under ``MIN_AHEAD_SECONDS`` of the item's own
  bitrate (from its media source), so a 4K remux on a jittery link keeps its
  cushion, and never under ``FLOOR``. The ceiling still wins: it is the hard cap.
* The user's own choice (``network_buffer`` other than ``default``) is left alone.
"""

import threading

MiB = 1024 * 1024
#: The forward cache ceiling when the UI does not say (mpv's own default is 150 MiB too).
DEFAULT_CACHE_MB = 150
#: mpv's own default for both ``demuxer-max-bytes`` and ``demuxer-max-back-bytes``.
MPV_DEFAULT = 150 * MiB
#: The smallest forward cache this writes, and the smallest back cache.
FLOOR = 32 * MiB
BACK_FLOOR = 15 * MiB
#: The back cache as a share of the forward cache.
BACK_RATIO = 10
#: Readahead the cap keeps whatever the budget says, in seconds of the file's own bitrate.
MIN_AHEAD_SECONDS = 12
#: The budget range the protocol accepts, in MB, and the ceiling's.
MIN_MB = 128
MAX_MB = 65536
MIN_CACHE_MB = 32
MAX_CACHE_MB = 1024


class Budget:
    """The budget in MB (or None) and the forward ceiling in MB; held for the life of the backend."""

    def __init__(self):
        self._lock = threading.Lock()
        self._mb = None
        self._cache_mb = DEFAULT_CACHE_MB
        self._configured = False

    def set(self, mb, cache_mb=DEFAULT_CACHE_MB):
        with self._lock:
            self._mb = mb
            self._cache_mb = cache_mb
            self._configured = True

    @property
    def configured(self):
        """True once the UI has sent ``set_memory_budget`` (a standalone shim keeps mpv's own sizes)."""
        with self._lock:
            return self._configured

    @property
    def mb(self):
        with self._lock:
            return self._mb

    @property
    def cache_mb(self):
        with self._lock:
            return self._cache_mb


BUDGET = Budget()


def _int_in(value, low, high):
    return isinstance(value, int) and not isinstance(value, bool) and low <= value <= high


def validate(args):
    """``set_memory_budget`` args -> ``(budget MB or None, ceiling MB)``. Raises ValueError."""
    if "mb" not in args:
        raise ValueError("mb is required (an integer, or null for no limit)")
    value = args["mb"]
    if value is not None and not _int_in(value, MIN_MB, MAX_MB):
        raise ValueError("mb must be an integer from %d to %d, or null" % (MIN_MB, MAX_MB))
    cache = args.get("cacheMb")
    if cache is None:
        cache = DEFAULT_CACHE_MB
    elif not _int_in(cache, MIN_CACHE_MB, MAX_CACHE_MB):
        raise ValueError("cacheMb must be an integer from %d to %d, or null" % (MIN_CACHE_MB, MAX_CACHE_MB))
    return value, cache


def cache_props(budget_mb, bitrate_bps=None, cache_mb=DEFAULT_CACHE_MB):
    """``{mpv property: bytes}`` for this budget, ceiling and item."""
    ceiling = max(FLOOR, int(cache_mb) * MiB)
    ahead = ceiling if budget_mb is None else int(budget_mb * MiB / 4)
    if isinstance(bitrate_bps, int) and not isinstance(bitrate_bps, bool) and bitrate_bps > 0:
        ahead = max(ahead, bitrate_bps // 8 * MIN_AHEAD_SECONDS)
    ahead = min(ceiling, max(FLOOR, ahead))
    back = min(ceiling, max(BACK_FLOOR, ahead // BACK_RATIO))
    return {"demuxer-max-bytes": ahead, "demuxer-max-back-bytes": back}
