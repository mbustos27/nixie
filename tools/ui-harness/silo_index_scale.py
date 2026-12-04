"""Nixie 1.11 (silo, S3): the library index's native whole read at the owner's scale, on the fake server's silo-native profile.

    python silo_index_scale.py --python PY --media DIR --out DIR --project CSPROJ [--films N] [--shows N]

Run by silo-index-scale.ps1 inside tools\\backend-bench\\hidden_run.py's kill-on-close job, under the off-screen runs' lock. It starts
the fake server (127.0.0.1 only; Silo's own address is the same listener as http://localhost:PORT) with FAKESERVER_BIG_LIBRARY and
FAKESERVER_BIG_SHOWS, runs the scale check (LiveSiloIndexTests.TheWholeRead_AtScale_OnTheFakeServer, already built) against it, counts
the server's own log of native requests by route, and ends the server it started (its own process handle; nothing else).
Writes <out>\\scale.json (the check's counts and durations) and <out>\\server-routes.json; prints one summary line. No title, id or
token is written.
"""
import argparse
import collections
import json
import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--python", required=True)
    ap.add_argument("--media", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--project", required=True, help="FluentFin.Core.Tests.csproj, built")
    ap.add_argument("--films", type=int, default=152800)
    ap.add_argument("--shows", type=int, default=37700)
    a = ap.parse_args()

    server_out = os.path.join(a.out, "server")
    os.makedirs(server_out, exist_ok=True)
    ready = os.path.join(server_out, "ready.json")
    env = dict(os.environ, FAKESERVER_BIG_LIBRARY=str(a.films), FAKESERVER_BIG_SHOWS=str(a.shows))
    began = time.time()
    with open(os.path.join(server_out, "stdout.txt"), "wb") as out, open(os.path.join(server_out, "stderr.txt"), "wb") as err:
        server = subprocess.Popen([a.python, "-B", "-I", os.path.join(HERE, "fakeserver", "server.py"), "--out", server_out, "--media", a.media,
                                   "--ready-file", ready, "--profile", "silo-native"], env=env, stdout=out, stderr=err)
        try:
            while not os.path.exists(ready):
                if server.poll() is not None:
                    print("the fake server ended before it was ready (see server\\stderr.txt)")
                    return 2
                if time.time() - began > 900:
                    print("the fake server wasn't ready in 15 min")
                    return 2
                time.sleep(0.5)
            port = json.load(open(ready, encoding="utf-8"))["port"]
            started = round(time.time() - began, 1)
            test_env = dict(os.environ, NIXIE_SILO_INDEX_SCALE_URL="http://localhost:%d" % port,
                            NIXIE_SILO_INDEX_SCALE_CREDENTIALS=os.path.join(HERE, "fakeserver", "credentials.json"),
                            NIXIE_SILO_INDEX_SCALE_OUT=os.path.join(a.out, "scale.json"))
            with open(os.path.join(a.out, "test.txt"), "wb") as log:
                code = subprocess.run(["dotnet", "test", a.project, "--no-build", "-nologo", "--filter",
                                       "FullyQualifiedName~LiveSiloIndexTests.TheWholeRead_AtScale_OnTheFakeServer"],
                                      env=test_env, stdout=log, stderr=subprocess.STDOUT).returncode
        finally:
            server.terminate()
            try:
                server.wait(30)
            except subprocess.TimeoutExpired:
                server.kill()

    routes = collections.Counter()
    statuses = collections.Counter()
    with open(os.path.join(server_out, "requests.jsonl"), encoding="utf-8") as f:
        for line in f:
            entry = json.loads(line)
            if str(entry.get("route") or "").startswith("native"):
                routes[entry["route"]] += 1
                statuses[entry.get("status")] += 1
    json.dump({"routes": routes, "statuses": {str(k): v for k, v in statuses.items()}, "serverReadySeconds": started},
              open(os.path.join(a.out, "server-routes.json"), "w", encoding="utf-8"), indent=1)
    scale = json.load(open(os.path.join(a.out, "scale.json"), encoding="utf-8")) if os.path.exists(os.path.join(a.out, "scale.json")) else {}
    print("scale check: test exit %d; %s; server's native requests by route: %s; statuses %s" % (
        code, json.dumps(scale), dict(routes), dict(statuses)))
    return code


if __name__ == "__main__":
    sys.exit(main())
