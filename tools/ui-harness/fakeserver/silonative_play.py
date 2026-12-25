"""Nixie 1.11 (S8, "Silo, fully native"): the silo-native profile's playback, media and artwork, as Silo's /api/v2 answers them (the
OpenAPI, the contract's playback docs; the QA server's capabilities and artwork read with GETs, 2026-12-01). Routed from silonative.

Playback (protocol v3):
- GET /playback/capabilities (the profile required; ETag, 304 on If-None-Match): installation_id, protocol_versions [3], deliveries.
- POST /playback/start: idempotent on playback_attempt_id plus the body (the same body replays its decision; another body is 409
  idempotency_conflict; an ended session's attempt is 201 adaptation_unavailable, terminal session_expired, retryable). The delivery is
  the mode's (native_delivery: original_http | server_remux_progressive | server_remux_hls | server_transcode_hls | terminal, the last a
  201 adaptation_unavailable with terminal {reason native_terminal_reason, retryable false}); a quality_preference naming a rung (720p,
  480p, 360p) transcodes to it (active_quality). installation_id other than the capabilities' is 409 installation_changed;
  protocol_version other than 3 is 422.
- POST /playback/{sid}/progress {installation_id, sequence, position, is_paused}: a higher sequence is applied (the resume position
  written), a lower one stale_sample, the same one with the same sample replayed, with another sample 409 progress_conflict. A session
  with no progress for native_idle_timeout seconds (45) has ended: 404, and its stop replays a server-minted receipt; one paused
  native_paused_timeout seconds is 410 playback_session_paused_timeout (the start listed paused_timeout_v1) or playback_session_ended;
  one the harness ended (an administrator) is 410 playback_session_ended.
- DELETE /playback/{sid} {installation_id, stop_id (a UUID), sequence?, position?}: the first stop wins and is stored; every later one,
  any stop_id, replays it (outcome replayed). Reports: outer.reports gets NativeStart, NativeProgress and NativeStop (position in ticks).
- POST /playback/{sid}/replan: a whole new plan for the same session (new plan_id and stream reference), idempotent on
  replan_request_id plus the body; a failed_plan_id that isn't the current plan is 409. 1.11.2: native_replan_terminal (a reason; ""
  off) refuses every replan as Silo refuses a change it can't make: 200 adaptation_unavailable with terminal {reason, retryable
  false}; the session goes on with the plan it had (its progress and stop as before). native_replan_media_fails (true) takes a
  replan, but its new plan's media then answers 500 (a stream the player can't load): the session stays open until a stop.
Media: the plan's URLs carry a signed stream reference st that alone authorizes the session's media while the session and its login
session live (native_st_ttl, 24 h); a Bearer or token= works too. GET /stream/{sid} is the fake's test video (Range honoured; a
server_remux_progressive stream answers 200 from the start whatever the Range); /playback/transcode/{sid}/master.m3u8 is a static
multivariant playlist whose media playlist (silo_rendition=video) lists the test video in segments cut at Matroska cluster bounds
(segment/{n}.mkv); /stream/{sid}/subtitles/{n}.vtt|.srt the plan's subtitle inventory. An expired st is 401 invalid_token, an ended
session's media 410 playback_session_ended. devlogs (the stall watch): native_stream_fault {"kind": "silent" | "close", "at_s",
"for_s"} breaks the stream mid-file once (_faulty_file): silent for for_s seconds with the connection open, or closed there and
slow to answer again for for_s seconds.
Artwork: every URL is signed (/api/v2/artwork/<key>?exp=&sig=) and expires after native_art_ttl seconds (a day); an expired or
tampered one is 404 not_found as the QA server answers (native_art_refusal 403 for the other answer). 1.12.1: native_art_host
"outside" hands the pictures out unsigned instead, as a real Silo that doesn't proxy them: items' and people's absolute on a second
host (OutsideArt, the fake's own second port, TMDb's path shape), collections' root-relative (/images/collection-templates/...). GET /watch/{id}/trickplay?file_id=
lists signed sheet URLs (404 "no seek-bar previews" when the media has none or native_trickplay is off).
"""
import hashlib
import hmac
import json
import math
import os
import re
import secrets
import threading
import time
import uuid

import silonative as sn

FEATURES = ["playback_plan_v3", "neutral_playback_v3_contract_v1", "embedded_subtitles_v1", "layout_aware_passthrough", "device_quirks_v1",
            "seek_reanchor_v1", "output_change_v1", "direct_stream_resume_v1", "software_video_decode_v1", "plan_invalidated_v1",
            "plan_source_duration_v1", "playback_plan_summary_v1", "subrip_sidecar_v1", "marker_thumbnails_v1", "plan_active_quality_v1",
            "paused_timeout_v1", "sequenced_progress_v1", "fixed_media_file_v1", "marker_segments_v1", "trickplay_v1"]
DELIVERIES = ["original_http", "server_remux_progressive", "server_remux_hls", "server_transcode_hls"]
RUNGS = [{"label": "720p", "display_name": "720p", "height": 720, "bitrate_kbps": 2000, "preserves_source": False},
         {"label": "480p", "display_name": "480p", "height": 480, "bitrate_kbps": 1000, "preserves_source": False},
         {"label": "360p", "display_name": "360p", "height": 360, "bitrate_kbps": 600, "preserves_source": False}]
START_REQUIRED = ["installation_id", "protocol_version", "client_features", "file_id", "profile_id", "playback_attempt_id",
                  "quality_preference", "subtitle_fidelity_preference", "client_capabilities", "client_playback_context"]
REPLAN_REQUIRED = ["installation_id", "protocol_version", "playback_attempt_id", "replan_request_id", "failed_plan_id", "plan_attempt_id",
                   "plan_attempt_key", "attempted_plan_keys", "attempt_count", "quality_preference", "position_seconds", "selected_tracks",
                   "client_capabilities", "client_playback_context"]
# the request bodies' own fields (the OpenAPI: additionalProperties false; anything else is 422 at body.<key>, as Silo answers)
START_BODY = {"allow_alternate_versions", "audio_track_id", "audio_track_index", "bandwidth_cap_kbps", "bandwidth_estimate_kbps",
              "bandwidth_estimate_source", "client_capabilities", "client_features", "client_playback_context", "file_id", "installation_id",
              "learned_limit", "metered", "observed_throughput_kbps", "playback_attempt_id", "profile_id", "progress_persistence",
              "protocol_version", "quality_preference", "start_position", "subtitle_fidelity_preference", "subtitle_track_id",
              "subtitle_track_index"}
PROGRESS_BODY = {"installation_id", "is_paused", "position", "sequence"}
STOP_BODY = {"installation_id", "is_paused", "position", "sequence", "stop_id"}
REPLAN_BODY = {"attempt_count", "attempted_plan_keys", "bandwidth_cap_kbps", "bandwidth_estimate_kbps", "bandwidth_estimate_source",
               "client_capabilities", "client_features", "client_playback_context", "failed_plan_id", "failure", "installation_id",
               "learned_limit", "local_mutations", "metered", "observed_throughput_kbps", "operation", "plan_attempt_id", "plan_attempt_key",
               "playback_attempt_id", "position_seconds", "protocol_version", "quality_preference", "replan_request_id", "selected_tracks"}
UUID_RE = re.compile(r"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")


def installation_id(outer):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, "fake-silo-installation:" + outer.server_id))


def _server_stop_id(sid, why):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, "fake-silo-stop:%s:%s" % (sid, why)))


def _sign(outer, text):
    return sn.b64(hmac.new(sn.state(outer).secret, text.encode(), hashlib.sha256).digest())[:22]


# ---------------------------------------------------------------------------------------------------- artwork

def art_url(outer, ref, width):
    """A signed artwork URL for ref (items/<id>/<poster|backdrop|logo|still|thumb>, people/<id>/profile, collections/<id>/poster), as
    Silo's: the path names the picture and stays the same (a client's image tag), only exp and sig change. It expires after
    native_art_ttl seconds; within a slice of that it is the same URL (exp rounded up), so a page read twice asks for one picture.
    Nixie 1.12.1: native_art_host "outside" answers as a real Silo that doesn't proxy its pictures (the owner's, 2026-12-04): an item's
    and a person's picture is an absolute, UNSIGNED URL on another host (TMDb's image.tmdb.org shape, /t/p/w<width>/<name>, served by
    the fake's second listener, OutsideArt), and a collection's a root-relative, unsigned /images/collection-templates/... on Silo's
    own address."""
    import imagegen
    tag = hashlib.md5(("%s|%s" % (ref, imagegen.ART)).encode()).hexdigest()
    if sn.mode(outer, "native_art_host", "signed") == "outside":
        name = ref.replace("/", "~")   # one path segment (no id has a ~)
        if ref.startswith("collections/"):
            return "/images/collection-templates/w%d/%s.%s.png" % (width, name, tag[:12])
        return "%s/t/p/w%d/%s.%s.png" % (outside_art(outer).url, width, name, tag[:12])
    ttl = max(1, int(sn.mode(outer, "native_art_ttl", 86400)))
    grain = max(1, ttl // 8)
    exp = ((int(time.time()) + ttl) // grain + 1) * grain
    path = "/api/v2/artwork/fake/%s/w%d.%s.png" % (ref, width, tag)
    return "%s?exp=%d&sig=%s" % (path, exp, _sign(outer, "%s|%d" % (path, exp)))


# ---- Nixie 1.12.1: pictures Silo hands out unsigned (native_art_host "outside")

# what a picture request to another host must never carry: a token, a cookie, Silo's own headers (the profile, the device)
OUTSIDE_FORBIDDEN = ("authorization", "cookie", "x-profile-id", "x-profile-token", "x-device-id", "x-emby-authorization",
                     "x-emby-token", "x-mediabrowser-token")
# 1.12.2 (the 1.12.1 review's Minor b): and any of Silo's own headers by their prefix (x-silo-device-id and x-silo-device-name were missed)
OUTSIDE_FORBIDDEN_PREFIXES = ("x-silo-", "x-profile-")


def outside_forbidden(name):
    """Whether a header (any case) is one a picture request to another host must never carry."""
    low = name.lower()
    return low in OUTSIDE_FORBIDDEN or low.startswith(OUTSIDE_FORBIDDEN_PREFIXES)
_OUTSIDE_PATH = re.compile(r"/t/p/w(\d+)/((?:items|people|collections)~[^~/]+~[a-z]+)\.[0-9a-f]+\.png")
_STATIC_PATH = re.compile(r"/images/collection-templates/w(\d+)/(collections~[^~/]+~poster)\.[0-9a-f]+\.png")


def _bytes_of(outer, name, width):
    space, key, what = name.split("~")
    return _art_bytes(outer, "/api/v2/artwork/fake/%s/%s/%s/w%d.0.png" % (space, key, what, width))


def static_art(outer, h, method, path):
    """GET /images/collection-templates/... on Silo's own address (native_art_host "outside"): a collection's picture, unsigned and
    public, as a real Silo's static collection pictures are; no token needed."""
    h.route = "native-static-art"
    if method not in ("GET", "HEAD"):
        return sn.problem(h, 405, "method_not_allowed", "Use GET.")
    m = _STATIC_PATH.fullmatch(path)
    data, ctype = _bytes_of(outer, m.group(2), int(m.group(1))) if m else (None, None)
    if data is None:
        return sn.problem(h, 404, "not_found", "Not found")
    return h._send(200, data, ctype, {"Cache-Control": "public, max-age=86400"})


class OutsideArt:
    """The fake's second listener (127.0.0.1, its own port): the picture host a real Silo's unsigned URLs point at (TMDb's, TVDB's).
    It answers anyone, as they do, and logs each request into the run's requests.jsonl (route outside-art, the host, the status) with
    the names of any credential headers it carried ("credentials": OUTSIDE_FORBIDDEN's), so a run can check none went there."""

    def __init__(self, outer):
        from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
        art = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def log_message(self, fmt, *args):
                pass

            def do_HEAD(self):
                self._answer("HEAD")

            def do_GET(self):
                self._answer("GET")

            def _answer(self, method):
                t0 = time.perf_counter()
                arrived = outer.arrive()   # 1.12.2: the run's one arrival sequence (the gate counts by it, not by the PC's clock)
                path = self.path.split("?", 1)[0]
                status, sent = 404, 0
                try:
                    m = _OUTSIDE_PATH.fullmatch(path)
                    data, ctype = _bytes_of(outer, m.group(2), int(m.group(1))) if m else (None, None)
                    if data is None:
                        data, ctype = b"Not Found", "text/plain"
                    else:
                        status = 200
                    self.send_response(status)
                    self.send_header("Content-Type", ctype)
                    self.send_header("Content-Length", str(len(data)))
                    self.send_header("Cache-Control", "public, max-age=31536000")
                    self.end_headers()
                    if method == "GET":
                        self.wfile.write(data)
                        sent = len(data)
                except (ConnectionError, OSError):
                    self.close_connection = True
                finally:
                    carried = sorted({k.lower() for k in self.headers.keys() if outside_forbidden(k)})
                    outer.record({"t": round(time.time(), 4), "n": arrived, "method": method, "path": path, "query": {}, "status": status,
                                  "bytes": sent, "ms": round((time.perf_counter() - t0) * 1000, 1), "delay_ms": 0, "client": "",
                                  "ua": self.headers.get("User-Agent") or "", "auth": False, "route": "outside-art", "auth_form": "none",
                                  "host": art.host, "credentials": carried})

        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.httpd.daemon_threads = True
        self.port = self.httpd.server_address[1]
        self.host = "127.0.0.1:%d" % self.port
        self.url = "http://" + self.host
        threading.Thread(target=self.httpd.serve_forever, kwargs={"poll_interval": 0.2}, daemon=True).start()

    def close(self):
        self.httpd.shutdown()
        self.httpd.server_close()


_outside_lock = threading.Lock()


def outside_art(outer):
    """The fake's outside picture host, started the first time a URL names it (a run that never asks has no second listener)."""
    with _outside_lock:
        art = getattr(outer, "art_outside", None)
        if art is None:
            art = outer.art_outside = OutsideArt(outer)
        return art


def _sheet_url(outer, file_id, n):
    ttl = max(1, int(sn.mode(outer, "native_art_ttl", 86400)))
    grain = max(1, ttl // 8)
    exp = ((int(time.time()) + ttl) // grain + 1) * grain
    path = "/api/v2/artwork/trickplay/%s/1/%d.1.jpg" % (file_id, n)
    return "%s?exp=%d&sig=%s" % (path, exp, _sign(outer, "%s|%d" % (path, exp))), exp


def artwork(outer, h, method, path):
    """GET /api/v2/artwork/{key}?exp=&sig= (public) and /item-posters/{content_id}?exp=&sig=: a signed URL's picture until exp, then
    404 not_found "Artwork not found." (the QA server's; native_art_refusal 403 answers permission_denied instead)."""
    h.route = "native-artwork"
    if method not in ("GET", "HEAD"):
        return sn.problem(h, 405, "method_not_allowed", "Use GET.")
    exp, sig = h._one("exp") or "", h._one("sig") or ""
    refused = int(sn.mode(outer, "native_art_refusal", 404) or 404)

    def refuse(why):
        h.extra = {"problem": "artwork_" + why}
        if refused == 403:
            return sn.problem(h, 403, "permission_denied", "The artwork link has expired.")
        return sn.problem(h, 404, "not_found", "Artwork not found.")

    try:
        e = int(exp)
    except ValueError:
        return refuse("unsigned")
    if not hmac.compare_digest(_sign(outer, "%s|%d" % (path, e)), sig):
        return refuse("tampered")
    if e <= time.time():
        return refuse("expired")
    data, ctype = _art_bytes(outer, path)
    if data is None:
        return sn.problem(h, 404, "not_found", "Artwork not found.")
    return h._send(200, data, ctype, {"Cache-Control": "private, max-age=%d, immutable, no-transform" % max(0, e - int(time.time())),
                                      "ETag": '"%s"' % hashlib.md5(path.encode()).hexdigest()})


def _art_bytes(outer, path):
    import imagegen
    import showcase as showcase_mod
    lib = outer.lib
    m = re.fullmatch(r"/api/v2/artwork/trickplay/([^/]+)/1/(\d+)\.1\.jpg", path)
    if m:
        t = outer.media.get("trickplay") or {}
        sheet = os.path.join(t.get("dir", ""), "%s.jpg" % m.group(2))
        if not os.path.exists(sheet):
            return None, None
        with open(sheet, "rb") as f:
            return f.read(), "image/jpeg"
    m = re.fullmatch(r"/api/v2/artwork/fake/(items|people|collections)/([^/]+)/([a-z]+)/w(\d+)\.[0-9a-f]+\.png", path)
    if not m:
        m2 = re.fullmatch(r"/api/v2/item-posters/([^/]+)", path)
        if not m2:
            return None, None
        import silonative_items
        item = silonative_items.item_of(outer, m2.group(1))
        return _art_bytes(outer, "/api/v2/artwork/fake/items/%s/poster/w500.0.png" % item["Id"]) if item else (None, None)
    space, key, what, width = m.group(1), m.group(2), m.group(3), int(m.group(4))
    if space == "collections":
        import silonative_items
        col = silonative_items.collections_data(outer).get(key) or next(
            (c[key] for c in silonative_items.curated_elsewhere(outer).values() if key in c), None)   # 1.13.1
        name = col["name"] if col else "Box Set"
        return imagegen.render("col:" + key, name, "Collection", width, int(width * 1.5)), "image/png"
    item = lib.items.get(key)
    if not item:
        return None, None
    kind = {"poster": "Primary", "backdrop": "Backdrop", "logo": "Logo", "still": "Primary" if item["kind"] == "episode" else "Thumb",
            "thumb": "Thumb", "profile": "Primary"}.get(what)
    if not kind or kind in (item.get("omit") or ()):
        return None, None
    if "art" in item:
        f = showcase_mod.art_file(item, kind)
        if not f:
            return None, None
        with open(f, "rb") as fh:
            return fh.read(), showcase_mod.content_type(f)
    photo = outer.photo(item, kind)
    if photo:
        return photo, "image/jpeg"
    return outer.image(item, kind, None, {"maxwidth": [str(width)]}), "image/png"


# ---------------------------------------------------------------------------------------------------- capabilities

def capabilities(outer, h):
    import silonative_items
    h.route = "native-playback-caps"
    doc = {"revision": hashlib.sha256(("caps:" + ",".join(FEATURES)).encode()).hexdigest(), "state": "available", "allowed": True,
           "installation_id": installation_id(outer), "protocol_versions": [3], "features": FEATURES, "deliveries": DELIVERIES,
           "bandwidth_probe_automatic": False}
    return silonative_items.conditional(outer, h, doc)


# ---------------------------------------------------------------------------------------------------- plans

def _st(outer, play):
    """A stream reference for the session: signed, bound to its login session, valid until play["st_exp"]."""
    payload = sn.b64(json.dumps({"p": play["sid"], "l": play["login"], "e": play["st_exp"]}).encode())
    return payload + "." + _sign(outer, "st|" + payload)


def _read_st(outer, text):
    """(session id, login session, expiry) of a stream reference, or None for one malformed or tampered with."""
    try:
        payload, sig = text.split(".", 1)
        if not hmac.compare_digest(_sign(outer, "st|" + payload), sig):
            return None
        d = json.loads(sn.unb64(payload))
        return d["p"], d["l"], float(d["e"])
    except (ValueError, KeyError, TypeError):
        return None


def _segments(outer):
    """The test video cut for HLS: [(start byte, end byte, seconds)], at Matroska cluster bounds about every 6 s (segment 0 holds the
    file's head); equal byte slices when the file isn't one media.py can read (the unit tests' stand-in). Made once a file."""
    m = outer.media
    key = (m["path"], m["size"])
    st = sn.state(outer)
    cached = getattr(st, "segments", None)
    if cached and cached[0] == key:
        return cached[1]
    total = m["duration_ms"] / 1000.0
    cuts = []
    try:
        import media as media_mod
        with open(m["path"], "rb") as f:
            buf = f.read()
        clusters = []
        for eid, s, e in media_mod.elements(buf, 0, len(buf)):
            if eid != media_mod.SEGMENT:
                continue
            for header, cid, cs, ce in media_mod.elements(buf, s, e, with_header=True):
                if cid == media_mod.CLUSTER:
                    t = 0
                    for tid, ts, te in media_mod.elements(buf, cs, ce):
                        if tid == media_mod.TIMESTAMP:
                            t = media_mod._uint_of(buf, ts, te)
                            break
                    clusters.append((header, t / 1000.0))
        if len(clusters) >= 2:
            starts = [0]
            times = [0.0]
            for pos, t in clusters[1:]:
                if t - times[-1] >= 6.0:
                    starts.append(pos)
                    times.append(t)
            ends = starts[1:] + [len(buf)]
            times.append(total)
            cuts = [(starts[k], ends[k], max(0.001, times[k + 1] - times[k])) for k in range(len(starts))]
    except (OSError, ValueError, IndexError, KeyError):
        cuts = []
    if not cuts:
        n = max(1, min(10, m["size"] // (256 * 1024)))
        step = m["size"] // n
        cuts = [(k * step, (k + 1) * step if k < n - 1 else m["size"], total / n) for k in range(n)]
    st.segments = (key, cuts)
    return cuts


def _plan(outer, play, delivery, position, tracks, quality):
    """A whole PlaybackPlan for the session's current state (a new plan id and stream reference each time)."""
    m = outer.media
    fid = play["file_id"]
    sid = play["sid"]
    play["st_exp"] = time.time() + float(sn.mode(outer, "native_st_ttl", 86400))
    st = _st(outer, play)
    seconds = m["duration_ms"] / 1000.0
    hls = delivery in ("server_remux_hls", "server_transcode_hls")
    if hls:
        stream = {"url": "/api/v2/playback/transcode/%s/master.m3u8?st=%s" % (sid, st), "protocol": "hls", "container": "mkv",
                  "mime_type": "application/vnd.apple.mpegurl", "headers": {}, "header_refresh": "none"}
    else:
        stream = {"url": "/api/v2/stream/%s?st=%s" % (sid, st), "protocol": "http_progressive", "container": "mkv",
                  "mime_type": "video/x-matroska", "headers": {}, "header_refresh": "none"}
    seekable = delivery in ("original_http", "server_remux_hls")
    timeline = {"source_start_seconds": position, "stream_origin_seconds": 0, "player_start_seconds": position, "timeline_offset_seconds": 0,
                "can_seek_anywhere": seekable, "seek_restoration": "player_position" if seekable else "replan"}
    if not seekable:
        timeline.update(seek_window_start_seconds=0, seek_window_end_seconds=seconds)
    audio = tracks.get("audio") if isinstance(tracks.get("audio"), dict) else None
    a_index = audio.get("index", 0) if audio else 0
    if not isinstance(a_index, int) or not 0 <= a_index < len(m["audio"]):
        a_index = 0
    selected = {"audio": {"id": "file:%s:audio:%d" % (fid, a_index), "index": a_index}}
    sub = tracks.get("subtitle") if isinstance(tracks.get("subtitle"), dict) else None
    inventory = _inventory(outer, play, st, delivery)
    subtitle = {"mode": "off", "inventory": inventory}
    if sub is not None and isinstance(sub.get("index"), int) and 0 <= sub["index"] < len(inventory):
        chosen = inventory[sub["index"]]
        selected["subtitle"] = {"id": chosen["track_id"], "index": sub["index"]}
        subtitle["track_id"] = chosen["track_id"]
        if chosen["source"] == "embedded" and delivery in ("original_http", "server_remux_progressive"):
            subtitle.update(mode="embedded", embedded={"stream_index": chosen["stream_index"], "container_track_id": str(chosen["stream_index"] + 1)})
        else:
            subtitle.update(mode="sidecar", artifact={"format": "vtt", "mime_type": "text/vtt", "timing_origin_seconds": 0, "url": chosen["url"]})
    rung = next((r for r in RUNGS if r["label"] == quality), None)
    v = m["video"]
    recipe = {"video_codec": "h264", "audio_codec": "aac", "width": v["width"], "height": v["height"], "frame_rate": float(v["fps"]),
              "bitrate_kbps": int(v["bitrate"] / 1000), "dynamic_range": "sdr", "audio_channels": 2, "audio_layout": "stereo"}
    if rung:
        recipe.update(height=rung["height"], width=int(rung["height"] * 16 / 9), bitrate_kbps=rung["bitrate_kbps"])
    if hls:
        recipe["segment_container"] = "mkv"
    plan = {"protocol_version": 3, "plan_id": "plan:" + secrets.token_hex(16), "plan_attempt_key": "v3:" + secrets.token_hex(8),
            "session_id": sid, "expires_at": sn.iso(play["st_exp"]), "delivery": delivery, "stream": stream, "timeline": timeline,
            "selected_tracks": selected, "effective_recipe": recipe,
            "claims": {"video": {"hdr10": False, "hdr10_plus": False, "hlg": False, "dolby_vision": False},
                       "audio": {"codec": "aac", "passthrough": False, "atmos_preserved": False, "reason": "client_decode_supported"},
                       "subtitles": {"ass_styling_preserved": False, "bitmap_overlay": False, "bitmap_sidecar": False}},
            "subtitle": subtitle,
            "transformations": [] if delivery == "original_http" else [
                {"executor": "api", "name": "transcode" if delivery == "server_transcode_hls" else "remux", "recipe_version": "1", "validated_claims": []}],
            "applied_quirks": [], "runtime_corrections": [], "available_qualities": RUNGS, "degradation_warnings": [],
            "decision_reason": {"original_http": "validated_original_playback", "server_remux_progressive": "container_remux",
                                "server_remux_hls": "container_remux", "server_transcode_hls": "quality_preference" if rung else "codec_transcode"}[delivery],
            "requested_media_file_id": fid, "effective_media_file_id": fid,
            "source": {"media_file_id": fid, "duration_seconds": seconds, "container": "mkv", "video_codec": v["codec"], "video_profile": "high",
                       "video_level": 40, "bit_depth": 8, "width": v["width"], "height": v["height"], "frame_rate": float(v["fps"]),
                       "bitrate_kbps": int(v["bitrate"] / 1000), "dynamic_range": "sdr", "hdr10_plus": False, "dv_enhancement_layer": "none",
                       "audio_codec": m["audio"][0]["codec"], "audio_channels": 2, "audio_layout": "stereo"},
            "subtitle_fidelity_policy": "allow_simplified_rendering"}
    if rung:
        plan["active_quality"] = rung["label"]
    play.update(delivery=delivery, plan=plan, quality=quality, tracks=selected)
    play["plan_ids"].append(plan["plan_id"])
    return plan


def _inventory(outer, play, st, delivery):
    """The plan's subtitle inventory in Silo's combined order (the external file first, then the embedded tracks:
    docs/SILO-PLAYBACK.md, read on the QA server), each with a sidecar URL numbered by it."""
    m = outer.media
    fid, sid = play["file_id"], play["sid"]
    ext = m["external_subtitle"]
    out = [{"track_id": "file:%s:subtitle:0" % fid, "combined_index": 0, "source": "external", "codec": ext["codec"],
            "language": ext["language"], "label": ext["title"], "forced": False, "default": False, "hearing_impaired": False,
            "delivery": "sidecar", "url": "/api/v2/stream/%s/subtitles/0.vtt?file_id=%s&st=%s" % (sid, fid, st)}]
    for k, s in enumerate(m["subtitles"]):
        out.append({"track_id": "file:%s:subtitle:%d" % (fid, k + 1), "combined_index": k + 1, "source": "embedded", "codec": s["codec"],
                    "language": s["language"], "label": s["title"], "forced": False, "default": False, "hearing_impaired": False,
                    "delivery": "embedded" if delivery in ("original_http", "server_remux_progressive") else "sidecar", "stream_index": k,
                    "url": "/api/v2/stream/%s/subtitles/%d.vtt?file_id=%s&embedded_stream_index=%d&st=%s" % (sid, k + 1, fid, k, st)})
    return out


def _decision(play, plan=None, terminal=None):
    d = {"protocol_version": 3, "server_features": FEATURES}
    if terminal:
        d.update(outcome="adaptation_unavailable", terminal=terminal)
    else:
        d.update(outcome="playable", session_id=play["sid"], playback_plan=plan)
    return d


def _digest(body):
    return hashlib.sha256(json.dumps(body, sort_keys=True).encode()).hexdigest()


def _expire(outer, play):
    """Ends a live session that went quiet (no progress for native_idle_timeout s) or stayed paused (native_paused_timeout s)."""
    if play["ended"]:
        return
    now = time.time()
    idle = float(sn.mode(outer, "native_idle_timeout", 45))
    paused = float(sn.mode(outer, "native_paused_timeout", 1800))
    if now - play["last_seen"] > idle:
        _end(outer, play, "expired", _server_stop_id(play["sid"], "expiry"))
    elif play.get("paused_since") and now - play["paused_since"] > paused:
        _end(outer, play, "paused", _server_stop_id(play["sid"], "paused"))


def _end(outer, play, why, stop_id):
    play["ended"] = why
    play["receipt"] = {"stop_id": stop_id, **({"accepted": dict(play["accepted"])} if play.get("accepted") else {})}
    with outer.lock:
        outer.reports.append({"kind": "NativeEnded", "why": why, "item": play["item_id"], "play_session": play["sid"], "client": "native",
                              "position": int((play.get("accepted") or {}).get("position", play["start"]) * 10_000_000), "t": round(time.time(), 3)})


def _write_position(outer, play, position, stopped=False):
    """The resume position (or played, past 90 % at a stop), in the profile's own user data."""
    import silonative_items
    import silonative_events
    lib = outer.lib
    item = lib.items.get(play["item_id"])
    seconds = outer.media["duration_ms"] / 1000.0
    with lib.lock:
        d = silonative_items._ud_w(outer, play["profile"], play["item_id"])
        if stopped and position >= 0.9 * seconds:
            d.update(played=True, position=0, play_count=d.get("play_count", 0) + 1)
        else:
            d["position"] = int(position * 10_000_000)
        d["last_played"] = silonative_items._now_dt()
    series = lib.items.get(item.get("series")) if item and item.get("series") else None
    silonative_events.user_state(outer, play["profile"], silonative_items.cid_of(outer, item), "progress",
                                 series_id=silonative_items.cid_of(outer, series) if series else None,
                                 **({"playback_stopped": True} if stopped else {}))


def _ended_answer(outer, h, play):
    """The answer for progress or replan of an ended session: 410 for one ended by an administrator or a long pause, 404 otherwise."""
    if play["ended"] == "admin":
        return sn.problem(h, 410, "playback_session_ended", "An administrator ended this playback session.")
    if play["ended"] == "paused":
        if "paused_timeout_v1" in play["features"]:
            return sn.problem(h, 410, "playback_session_paused_timeout", "The playback session stayed paused too long.")
        return sn.problem(h, 410, "playback_session_ended", "The playback session ended.")
    return sn.problem(h, 404, "not_found", "Playback session not found")


def start(outer, h, uid, sid, profile):
    import silonative_items
    h.route = "native-playback-start"
    body = h._body()
    if sn.unknown_body(h, body, START_BODY):
        return
    if body.get("protocol_version") != 3:
        return sn.invalid(h, "body", "invalid", "protocol_version must be 3")
    missing = [k for k in START_REQUIRED if k not in body]
    if missing:
        return sn.invalid(h, "body." + missing[0], "required", "%s is required" % missing[0])
    if body["installation_id"] != installation_id(outer):
        return sn.problem(h, 409, "installation_changed", "Playback installation changed; refresh capabilities")
    if str(body["profile_id"]) != profile:
        return sn.invalid(h, "body.profile_id", "invalid", "profile_id must be the authenticated profile")
    attempt = str(body["playback_attempt_id"] or "")
    if not attempt:
        return sn.invalid(h, "body.playback_attempt_id", "required", "playback_attempt_id is required")
    st = sn.state(outer)
    digest = _digest(body)
    with st.lock:
        known = st.attempts.get(attempt)
    if known:
        if known[0] != digest:
            return sn.problem(h, 409, "idempotency_conflict", "This attempt id was used with another request.")
        play = st.plays.get(known[2]) if known[2] else None
        if play:
            _expire(outer, play)
            if play["ended"]:
                return h._json(201, _decision(play, terminal={"reason": "session_expired", "message": "The playback session ended; start a new attempt.",
                                                               "retryable": True}))
        return h._json(201, known[1])
    fid = str(body["file_id"])
    item = _item_of_file(outer, fid)
    if not item:
        return sn.problem(h, 404, "not_found", "Media file not found")
    position = body.get("start_position") or 0
    if not isinstance(position, (int, float)) or position < 0:
        return sn.invalid(h, "body.start_position", "out_of_range", "start_position is 0 or more")
    delivery = sn.mode(outer, "native_delivery", "original_http")
    quality = str(body.get("quality_preference") or "auto")
    if delivery == "terminal":
        reason = sn.mode(outer, "native_terminal_reason", "no_compatible_route")
        decision = _decision(None, terminal={"reason": reason, "retryable": False,
                                             "message": "This file can't play on this device, and the server can't change it for this device."})
        with st.lock:
            st.attempts[attempt] = (digest, decision, None)
        h.extra = {"terminal": reason}
        return h._json(201, decision)
    if any(r["label"] == quality for r in RUNGS):
        delivery = "server_transcode_hls"
    if delivery not in DELIVERIES:
        delivery = "original_http"
    psid = str(uuid.uuid4())
    now = time.time()
    play = {"sid": psid, "uid": uid, "login": sid, "profile": profile, "item_id": item["Id"], "file_id": fid, "attempt": attempt,
            "features": list(body.get("client_features") or []), "start": float(position), "last_seen": now, "paused_since": None,
            "ended": None, "receipt": None, "accepted": None, "payloads": {}, "replans": {}, "plan_ids": [], "st_exp": 0}
    tracks = {}
    if isinstance(body.get("audio_track_index"), int):
        tracks["audio"] = {"index": body["audio_track_index"]}
    if isinstance(body.get("subtitle_track_index"), int) and body["subtitle_track_index"] >= 0:
        tracks["subtitle"] = {"index": body["subtitle_track_index"]}
    plan = _plan(outer, play, delivery, float(position), tracks, quality)
    decision = _decision(play, plan)
    with st.lock:
        st.plays[psid] = play
        st.attempts[attempt] = (digest, decision, psid)
    with outer.lock:
        outer.sessions.append(psid)
        outer.reports.append({"kind": "NativeStart", "item": item["Id"], "content_id": silonative_items.cid_of(outer, item), "delivery": delivery,
                              "position": int(float(position) * 10_000_000), "play_session": psid, "client": "native", "t": round(now, 3),
                              "audio": body.get("audio_track_index")})   # Nixie 1.14: the audio the start asked for (None: Silo's default)
    h.extra = {"item": item["Id"], "play_session": psid, "delivery": delivery}
    return h._json(201, decision)


def _item_of_file(outer, fid):
    """The film or episode a file id names (the version's file_id, or an extra's whole-number file id)."""
    import silonative_items
    item = sn._file_item(outer, fid)
    if item:
        return item
    if fid.isdigit():
        for i in silonative_items.ids(outer)["cid"]:
            v = outer.lib.items[i]
            if v["kind"] == "movie" and v.get("showcase") == "movie" and int(outer.silo_source_id(i)[:7], 16) == int(fid):
                return v
    return None


def _play(outer, h, psid, profile, body):
    """The session for a progress, stop or replan: answers 404 (unknown), 403 (another profile's) or 409 (another installation)."""
    play = sn.state(outer).plays.get(psid)
    if not play:
        sn.problem(h, 404, "not_found", "Playback session not found")
        return None
    if play["profile"] != profile:
        sn.problem(h, 403, "permission_denied", "This playback session belongs to another profile.")
        return None
    if isinstance(body, dict) and body.get("installation_id") not in (None, installation_id(outer)):
        sn.problem(h, 409, "installation_changed", "Playback installation changed; refresh capabilities")
        return None
    if isinstance(body, dict) and "installation_id" not in body:
        sn.invalid(h, "body.installation_id", "required", "installation_id is required")
        return None
    return play


def progress(outer, h, psid, profile):
    h.route = "native-playback-progress"
    body = h._body()
    if sn.unknown_body(h, body, PROGRESS_BODY):
        return
    play = _play(outer, h, psid, profile, body)
    if play is None:
        return
    with sn.state(outer).lock:
        _expire(outer, play)
        if play["ended"]:
            return _ended_answer(outer, h, play)
        seq, pos, paused = body.get("sequence"), body.get("position"), body.get("is_paused")
        if not isinstance(seq, int) or isinstance(seq, bool) or seq < 1:
            return sn.invalid(h, "body.sequence", "out_of_range", "sequence is a whole number of 1 or more")
        if not isinstance(pos, (int, float)) or isinstance(pos, bool) or pos < 0 or not isinstance(paused, bool):
            return sn.invalid(h, "body.position", "invalid", "position is 0 or more and is_paused true or false")
        sample = {"sequence": seq, "position": float(pos), "is_paused": paused}
        last = (play["accepted"] or {}).get("sequence", 0)
        now = time.time()
        if seq < last:   # refused samples (stale, a conflict) don't keep the session alive: only accepted ones are activity
            h.extra = {"play_session": psid, "outcome": "stale_sample"}
            return h._json(200, {"outcome": "stale_sample", "accepted": dict(play["accepted"])})
        if seq == last:
            if play["payloads"].get(seq) == _digest(sample):
                play["last_seen"] = now
                h.extra = {"play_session": psid, "outcome": "replayed"}
                return h._json(200, {"outcome": "replayed", "accepted": dict(play["accepted"])})
            return sn.problem(h, 409, "progress_conflict", "The sequence already has different progress")
        play["accepted"] = sample
        play["last_seen"] = now
        play["payloads"] = {seq: _digest(sample)}
        play["paused_since"] = (play["paused_since"] or now) if paused else None
    _write_position(outer, play, float(pos))
    with outer.lock:
        outer.reports.append({"kind": "NativeProgress", "item": play["item_id"], "position": int(float(pos) * 10_000_000), "paused": paused,
                              "play_session": psid, "sequence": seq, "client": "native", "t": round(time.time(), 3)})
    h.extra = {"play_session": psid, "outcome": "applied", "sequence": seq}
    return h._json(200, {"outcome": "applied", "accepted": dict(sample)})


def stop(outer, h, psid, profile):
    h.route = "native-playback-stop"
    body = h._body()
    if sn.unknown_body(h, body, STOP_BODY):
        return
    play = _play(outer, h, psid, profile, body)
    if play is None:
        return
    stop_id = str(body.get("stop_id") or "")
    if not UUID_RE.match(stop_id):
        return sn.invalid(h, "body.stop_id", "invalid", "stop_id is a canonical UUID")
    if stop_id in (_server_stop_id(psid, w) for w in ("expiry", "paused", "admin", "abort")):
        return sn.problem(h, 400, "bad_request", "That stop id is the server's own.")
    if ("sequence" in body) != ("position" in body):
        return sn.invalid(h, "body", "invalid", "sequence and position come together or not at all")
    with sn.state(outer).lock:
        _expire(outer, play)
        if play["ended"]:
            h.extra = {"play_session": psid, "outcome": "replayed"}
            return h._json(200, {"outcome": "replayed", **play["receipt"]})
        seq, pos = body.get("sequence"), body.get("position")
        if seq is not None:
            if not isinstance(seq, int) or seq < 1 or not isinstance(pos, (int, float)) or pos < 0:
                return sn.invalid(h, "body.sequence", "invalid", "sequence is 1 or more and position 0 or more")
            if seq > (play["accepted"] or {}).get("sequence", 0):
                play["accepted"] = {"sequence": seq, "position": float(pos), "is_paused": bool(body.get("is_paused"))}
        play["ended"] = "stopped"
        final = (play["accepted"] or {}).get("position", play["start"])
        play["receipt"] = {"stop_id": stop_id, **({"accepted": dict(play["accepted"])} if play["accepted"] else {})}
        if final > 0:
            play["receipt"]["history_id"] = str(uuid.uuid4())
    _write_position(outer, play, float(final), stopped=True)
    with outer.lock:
        # the stop's own final sample, apart from the last progress (null when the stop carried none)
        outer.reports.append({"kind": "NativeStop", "item": play["item_id"], "position": int(float(final) * 10_000_000), "play_session": psid,
                              "sample": None if seq is None else {"sequence": seq, "position": int(float(pos) * 10_000_000)},
                              "client": "native", "t": round(time.time(), 3)})
    h.extra = {"play_session": psid, "outcome": "stopped", "position": final}
    return h._json(200, {"outcome": "stopped", **play["receipt"]})


def replan(outer, h, psid, profile):
    h.route = "native-playback-replan"
    body = h._body()
    if sn.unknown_body(h, body, REPLAN_BODY):
        return
    play = _play(outer, h, psid, profile, body)
    if play is None:
        return
    if body.get("protocol_version") != 3:
        return sn.invalid(h, "body", "invalid", "protocol_version must be 3")
    missing = [k for k in REPLAN_REQUIRED if k not in body]
    if missing:
        return sn.invalid(h, "body." + missing[0], "required", "%s is required" % missing[0])
    st = sn.state(outer)
    with st.lock:
        _expire(outer, play)
        if play["ended"]:
            return _ended_answer(outer, h, play)
        rid = str(body["replan_request_id"])
        digest = _digest(body)
        if rid in play["replans"]:
            if play["replans"][rid][0] != digest:
                return sn.problem(h, 409, "idempotency_conflict", "This replan id was used with another request.")
            return h._json(200, play["replans"][rid][1])
        if body["failed_plan_id"] != play["plan"]["plan_id"]:
            return sn.problem(h, 409, "conflict", "The plan was superseded; replan the current one.")
        pos = body.get("position_seconds")
        if not isinstance(pos, (int, float)) or pos < 0:
            return sn.invalid(h, "body.position_seconds", "out_of_range", "position_seconds is 0 or more")
        op = body.get("operation") or "failure_recovery"
        refuse = str(sn.mode(outer, "native_replan_terminal", "") or "")
        if refuse:
            # 1.11.2: the change refused; the session and its plan stay as they were
            decision = _decision(play, terminal={"reason": refuse, "retryable": False,
                                                 "message": "The server can't make this change for this play."})
            play["replans"][rid] = (digest, decision)
            play["last_seen"] = time.time()
            with outer.lock:
                outer.reports.append({"kind": "NativeReplan", "operation": op, "refused": refuse, "item": play["item_id"],
                                      "play_session": psid, "position": int(float(pos) * 10_000_000), "client": "native",
                                      "t": round(time.time(), 3)})
            h.extra = {"play_session": psid, "operation": op, "terminal": refuse}
            return h._json(200, decision)
        quality = str(body.get("quality_preference") or "auto")
        delivery = play["delivery"]
        if any(r["label"] == quality for r in RUNGS):
            delivery = "server_transcode_hls"
        elif op == "quality_change":
            delivery = sn.mode(outer, "native_delivery", "original_http")
            delivery = delivery if delivery in DELIVERIES else "original_http"
        elif op == "failure_recovery" and delivery != "server_transcode_hls":
            delivery = "server_transcode_hls"   # a route that failed falls back to a transcode
        tracks = body.get("selected_tracks") if isinstance(body.get("selected_tracks"), dict) else {}
        play["last_seen"] = time.time()
        if sn.mode(outer, "native_replan_media_fails", False):
            play["media_fails"] = True   # 1.11.2: the new plan's stream can't be loaded
        plan = _plan(outer, play, delivery, float(pos), tracks, quality)
        decision = _decision(play, plan)
        play["replans"][rid] = (digest, decision)
    with outer.lock:
        outer.reports.append({"kind": "NativeReplan", "operation": op, "delivery": delivery, "item": play["item_id"], "play_session": psid,
                              "position": int(float(pos) * 10_000_000), "client": "native", "t": round(time.time(), 3)})
    h.extra = {"play_session": psid, "operation": op, "delivery": delivery}
    return h._json(200, decision)


def end_session(outer, psid):
    """The harness's administrator ends a session (POST /__harness/silo-native {"end_session": id | "all"}): progress and replan are
    410 playback_session_ended from now on; a stop replays the server's receipt. The ids ended."""
    st = sn.state(outer)
    ended = []
    with st.lock:
        for sid_, play in st.plays.items():
            if (psid in ("all", sid_)) and not play["ended"]:
                _end(outer, play, "admin", _server_stop_id(sid_, "admin"))
                ended.append(sid_)
    return ended


# ---------------------------------------------------------------------------------------------------- media

def _media_auth(outer, h, psid):
    """Who may read the session's media: a Bearer or token= of the live login session that owns it, or its stream reference st alone
    while the session and its login session live. Answers and returns None when refused."""
    st = sn.state(outer)
    play = st.plays.get(psid)
    if not play:
        sn.problem(h, 404, "not_found", "Playback session not found")
        return None
    _expire(outer, play)
    token = sn._bearer(h) or h._one("token") or ""
    if token:
        login = sn.login_session(outer, token)
        if login is None:
            sn.problem(h, 401, "invalid_token")
            return None
        if outer.native_tokens.get(token) != play["uid"]:
            sn.problem(h, 403, "permission_denied", "This playback session belongs to another account.")
            return None
        # header-authenticated media needs the profile selector too (playback-api.md: "the Authorization header and the profile
        # selector"); the session's own profile, with its PIN proof (1.11, the review)
        selected = sn.viewer(outer, h, login, required=True)
        if selected is None:
            return None
        if selected != play["profile"]:
            sn.problem(h, 403, "permission_denied", "This playback session belongs to another profile.")
            return None
        how = "bearer" if sn._bearer(h) else "token"
    else:
        ref = h._one("st")
        if not ref:
            sn.problem(h, 401, "authentication_required")
            return None
        read = _read_st(outer, ref)
        if read is None or read[0] != psid:
            sn.problem(h, 401, "invalid_token", "The stream reference is not this session's.")
            return None
        if read[1] not in st.sessions:
            sn.problem(h, 401, "invalid_token", "The login session that started playback has ended.")
            return None
        if read[2] <= time.time():
            h.extra = {"play_session": psid, "problem": "st_expired"}
            sn.problem(h, 401, "invalid_token", "The stream reference has expired.")
            return None
        how = "st"
    if play["ended"]:
        sn.problem(h, 410, "playback_session_ended", "The playback session ended.")
        return None
    if play.get("media_fails"):
        h.extra = {"play_session": psid, "problem": "replan_media_fails"}
        sn.problem(h, 500, "internal_error", "The stream could not be made.")
        return None
    h.extra = {"play_session": psid, "auth": how}
    return play


# devlogs (2026-12-06, the stall watch; the owner: "playback stops"): a stream that breaks mid-file. native_stream_fault
# {"kind": "silent" | "close", "at_s": media seconds (12), "for_s": seconds (25)}: the first response that reaches the byte at at_s
# (of the file's duration) sends up to it, then
#   silent: nothing more for for_s seconds, the connection left open, and then the rest;
#   close:  the connection closed there (the client was promised more), and any request in the next for_s seconds answered only
#           when they are over (a server slow to come back).
# Once for each mode set (FAKESERVER_SILO's: once a run). The response's log entry says what it did (report: fault, fault_at, silent_from/silent_until; a later request's
# fault_wait_ms; range_from).
_FAULT_LOCK = threading.Lock()
_FAULTS = {}


def _faulty_file(outer, h, fault, path, ctype):
    size = os.path.getsize(path)
    seconds = (outer.media.get("duration_ms") or 600000) / 1000.0
    at = max(1, min(size - 1, int(size * float(fault.get("at_s", 12)) / seconds)))
    for_s = float(fault.get("for_s", 25))
    kind = fault["kind"]
    with _FAULT_LOCK:
        state = _FAULTS.setdefault((id(outer), id(fault)), {"fired": None, "until": 0.0})
        wait = state["until"] - time.time() if kind == "close" and state["fired"] else 0.0
    report = h.extra if isinstance(h.extra, dict) else {}
    h.extra = report
    if wait > 0:
        report["fault_wait_ms"] = int(wait * 1000)
        time.sleep(wait)
    start, end, code = 0, size - 1, 200
    m = re.match(r"bytes=(\d*)-(\d*)", h.headers.get("Range") or "")
    if m:
        if m.group(1):
            start = int(m.group(1))
            if m.group(2):
                end = min(int(m.group(2)), size - 1)
        elif m.group(2):
            start = max(0, size - int(m.group(2)))
        code = 206
    report["range_from"] = start
    if start >= size:
        return h._send(416, b"", None, {"Content-Range": "bytes */%d" % size})
    h.status = code
    h.send_response(code)
    h.send_header("Content-Type", ctype)
    h.send_header("Accept-Ranges", "bytes")
    h.send_header("Content-Length", str(end - start + 1))
    if code == 206:
        h.send_header("Content-Range", "bytes %d-%d/%d" % (start, end, size))
    h.end_headers()
    if h.method == "HEAD":
        return
    with open(path, "rb") as f:
        f.seek(start)
        pos = start
        while pos <= end:
            n = min(262144, end + 1 - pos)
            with _FAULT_LOCK:
                fire = state["fired"] is None and pos < at <= pos + n
                if fire:
                    state["fired"] = time.time()
                    state["until"] = state["fired"] + for_s
            if fire:
                part = f.read(at - pos)
                h.wfile.write(part)
                h.sent += len(part)
                pos = at
                h.wfile.flush()
                report.update({"fault": kind, "fault_at": at})
                if kind == "close":
                    h.close_connection = True
                    return
                report["silent_from"] = round(state["fired"], 3)
                time.sleep(for_s)
                report["silent_until"] = round(time.time(), 3)
                continue
            chunk = f.read(n)
            if not chunk:
                break
            h.wfile.write(chunk)
            h.sent += len(chunk)
            pos += len(chunk)


def media(outer, h, method, path):
    """/api/v2/stream/{sid}[/subtitles/{track}[/fonts]] and /api/v2/playback/transcode/{sid}/master.m3u8 | segment/{n}.mkv."""
    if method not in ("GET", "HEAD"):
        return sn.problem(h, 405, "method_not_allowed", "Use GET.")
    m = re.fullmatch(r"/stream/([^/]+)", path)
    if m:
        h.route = "native-stream"
        play = _media_auth(outer, h, m.group(1))
        if play is None:
            return
        if play["delivery"] in ("server_remux_hls", "server_transcode_hls"):
            return sn.problem(h, 404, "not_found", "This session's media is its HLS playlist.")
        if play["delivery"] == "server_remux_progressive" and h.headers.get("Range"):
            del h.headers["Range"]   # one forward-only response from the origin, whatever the Range (playback-api.md)
        fault = sn.mode(outer, "native_stream_fault")
        if isinstance(fault, dict) and fault.get("kind") in ("silent", "close"):
            return _faulty_file(outer, h, fault, outer.media["path"], "video/x-matroska")
        return h._file(outer.media["path"], "video/x-matroska")
    m = re.fullmatch(r"/stream/([^/]+)/subtitles/(\d+)(?:\.(vtt|srt|ass))?(/fonts)?", path)
    if m:
        h.route = "native-subtitles"
        play = _media_auth(outer, h, m.group(1))
        if play is None:
            return
        if m.group(4):
            return sn.ok(h, {"items": []})
        n = int(m.group(2))
        base = 1 + len(outer.media["audio"])
        if n > len(outer.media["subtitles"]):
            return sn.problem(h, 404, "not_found", "Subtitle track not found")
        fmt = "srt" if m.group(3) == "srt" else "vtt"
        text = outer.subtitle_text(base + (n - 1 if n else len(outer.media["subtitles"])), fmt)   # combined order: _inventory
        if text is None:
            return sn.problem(h, 404, "not_found", "Subtitle track not found")
        return h._send(200, text.encode("utf-8"), "text/vtt" if fmt == "vtt" else "application/x-subrip", {"Cache-Control": "private, max-age=60"})
    m = re.fullmatch(r"/playback/transcode/([^/]+)/(master\.m3u8|segment/(\d+)\.mkv)", path)
    if m:
        h.route = "native-hls" if m.group(2) == "master.m3u8" else "native-segment"
        play = _media_auth(outer, h, m.group(1))
        if play is None:
            return
        if play["delivery"] not in ("server_remux_hls", "server_transcode_hls"):
            return sn.problem(h, 404, "not_found", "This session has no HLS playlist.")
        cuts = _segments(outer)
        st = h._one("st") or ""
        q = ("?st=" + st) if st else ""
        if m.group(2) == "master.m3u8":
            v = outer.media["video"]
            if h._one("silo_rendition") == "video":
                lines = ["#EXTM3U", "#EXT-X-VERSION:3", "#EXT-X-PLAYLIST-TYPE:VOD",
                         "#EXT-X-TARGETDURATION:%d" % int(math.ceil(max(c[2] for c in cuts))), "#EXT-X-MEDIA-SEQUENCE:0"]
                for k, (_, _, secs) in enumerate(cuts):
                    lines += ["#EXTINF:%.3f," % secs, "segment/%d.mkv%s" % (k, q)]
                lines.append("#EXT-X-ENDLIST")
            else:
                rung = next((r for r in RUNGS if r["label"] == play.get("quality")), None)
                height = rung["height"] if rung else v["height"]
                lines = ["#EXTM3U", "#EXT-X-VERSION:3",
                         '#EXT-X-STREAM-INF:BANDWIDTH=%d,RESOLUTION=%dx%d,CODECS="avc1.640028,mp4a.40.2"' % (
                             (rung["bitrate_kbps"] * 1000) if rung else v["bitrate"] + 128000, int(height * 16 / 9), height),
                         "master.m3u8?silo_rendition=video" + (("&st=" + st) if st else "")]
            return h._send(200, ("\n".join(lines) + "\n").encode(), "application/vnd.apple.mpegurl", {"Cache-Control": "no-store"})
        k = int(m.group(3))
        if k >= len(cuts):
            return sn.problem(h, 404, "not_found", "Segment not found")
        start_b, end_b, _ = cuts[k]
        with open(outer.media["path"], "rb") as f:
            f.seek(start_b)
            data = f.read(end_b - start_b)
        return h._send(200, data, "video/x-matroska", {"Cache-Control": "private, max-age=3600"})
    return sn.problem(h, 404, "not_found", "Not found")


# ---------------------------------------------------------------------------------------------------- watch, trickplay

def trickplay(outer, h, item, profile):
    h.route = "native-trickplay"
    bad = [k for k in h.q if k != "file_id"]
    if bad:
        return sn.invalid(h, "query." + bad[0], "unknown_parameter", "unknown query parameter")
    fid = h._one("file_id")
    if not fid:
        return sn.invalid(h, "query.file_id", "required", "required query parameter is missing")
    if not item or item["kind"] not in ("movie", "episode") or outer.silo_source_id(item["Id"]) != fid:
        return sn.problem(h, 404, "not_found", "Media file not found")
    t = outer.media.get("trickplay") or {}
    if not t.get("ok") or not sn.mode(outer, "native_trickplay", True):
        return sn.problem(h, 404, "not_found", "This file has no seek-bar previews.")
    sheets, exp = [], 0
    for n in range(max(1, int(t.get("sheets") or 1))):
        url, exp = _sheet_url(outer, fid, n)
        sheets.append({"index": n, "url": url})
    return h._json(200, {"file_id": fid, "interval_ms": t["interval_ms"], "thumbnail_width": t["width"], "thumbnail_height": t["height"],
                         "tile_columns": t["tile"], "tile_rows": t["tile"], "thumbnail_count": t["thumbnails"], "sheets": sheets,
                         "expires_at": sn.iso(exp)})


def watch(outer, h, item, profile):
    """GET /api/v2/watch/{id} (getWatch): what the player needs of a film or episode: its versions with their markers and whether they
    have previews."""
    import silonative_items
    h.route = "native-watch"
    if not item or item["kind"] not in ("movie", "episode"):
        return sn.problem(h, 404, "not_found", "Item not found")
    c = silonative_items.card(outer, item, profile, "detail")
    v = silonative_items.version(outer, item)
    v["duration_seconds"] = v.pop("duration")
    eff = sn.effective(outer, v["file_id"], item)
    v["marker_segments"] = sorted(({"kind": k, "start_seconds": s["start_seconds"], "end_seconds": s["end_seconds"]}
                                   for k, s in eff.items() if "start_seconds" in s), key=lambda x: x["start_seconds"])
    v["trickplay_available"] = bool((outer.media.get("trickplay") or {}).get("ok")) and bool(sn.mode(outer, "native_trickplay", True))
    out = {k: c[k] for k in ("content_id", "type", "title", "overview", "poster_url", "poster_thumbhash", "backdrop_url", "backdrop_thumbhash",
                             "series_id", "series_title", "season_number", "episode_number") if k in c}
    out.update(year=item.get("year"), versions=[v], subtitles=[],
               playback_variants=[{"variant_id": "default", "part_count": 1, "total_duration_seconds": v["duration_seconds"],
                                   "default_file_id": v["file_id"], "parts": [{"part_index": 1, "default_file_id": v["file_id"],
                                                                               "total_duration_seconds": v["duration_seconds"], "versions": [v]}]}])
    return h._json(200, out)


def route(outer, h, method, r, uid, sid):
    """/playback/* and /watch/*. True when answered."""
    import silonative_items
    if r.startswith("/watch/"):
        profile = sn.viewer(outer, h, sid, required=False)
        if profile is None:
            return True
        m = re.fullmatch(r"/watch/([^/]+)(/trickplay)?", r)
        if not m or method != "GET":
            return False
        item = silonative_items.item_of(outer, m.group(1))
        if m.group(2):
            trickplay(outer, h, item, profile or sn.PRIMARY)
        else:
            watch(outer, h, item, profile or sn.PRIMARY)
        return True
    profile = sn.viewer(outer, h, sid)
    if profile is None:
        return True
    if r == "/playback/capabilities" and method == "GET":
        capabilities(outer, h)
        return True
    if r == "/playback/start" and method == "POST":
        start(outer, h, uid, sid, profile)
        return True
    m = re.fullmatch(r"/playback/([^/]+)(/progress|/replan)?", r)
    if m:
        if m.group(2) == "/progress" and method == "POST":
            progress(outer, h, m.group(1), profile)
            return True
        if m.group(2) == "/replan" and method == "POST":
            replan(outer, h, m.group(1), profile)
            return True
        if not m.group(2) and method == "DELETE":
            stop(outer, h, m.group(1), profile)
            return True
    return False
