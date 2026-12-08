"""Starts the mpv backend's bridge from a given backend checkout, for the off-screen UI harness:

    <venv python.exe> -I -X pycache_prefix=<dir> run_backend.py <backend checkout> --config-dir ... --log-file ...

FluentFin runs this as its backend command (the MpvBackendCommand setting in the run's own data folder) and appends
--config-dir/--log-file. The checkout goes first on sys.path, so a worktree's backend runs even when the venv's editable
install points at another checkout. -I keeps the environment and the user site out; pycache_prefix keeps .pyc files out
of the checkout. argv carries no secret (docs/BRIDGE.md section 1).

Nixie 1.12.2 (the black player page): NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS=<ms> makes every state sample taken while a start
opens wait that long before it becomes events, as the monitor's reads of mpv did on 1.12.0's busy gate PC. A start that fails
meanwhile has its error queued before that sample is turned into events: the order that left 1.12.0's page black, made
certain instead of left to the PC's load (tools\gate\manifest\silo.psd1, silo-noplay). Harness only: the release backend has
no such switch.
"""
import os
import runpy
import sys
import time

if len(sys.argv) < 2 or not os.path.isfile(os.path.join(sys.argv[1], "jellyfin_mpv_shim", "bridge.py")):
    sys.stderr.write("run_backend.py: the first argument must be a backend checkout (with jellyfin_mpv_shim/bridge.py)\n")
    sys.exit(2)
checkout = os.path.abspath(sys.argv.pop(1))
sys.path.insert(0, checkout)


def slow_opening_samples(milliseconds):
    """The NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS hook (above): wraps bridge_state.Tracker.update. Returns the wrapper."""
    from jellyfin_mpv_shim import bridge_state

    original = bridge_state.Tracker.update

    def update(self, obs):
        if getattr(obs, "opening", None) is not None and getattr(obs, "pending", None) is None:
            time.sleep(milliseconds / 1000.0)
        return original(self, obs)

    bridge_state.Tracker.update = update
    sys.stderr.write("run_backend.py: the harness's slow opening samples: %d ms each\n" % milliseconds)
    return update


_slow = os.environ.get("NIXIE_HARNESS_SLOW_OPENING_SAMPLE_MS", "").strip()
if _slow:
    slow_opening_samples(int(_slow))
runpy.run_module("jellyfin_mpv_shim.bridge", run_name="__main__", alter_sys=True)
