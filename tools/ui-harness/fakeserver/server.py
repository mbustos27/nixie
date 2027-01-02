"""A realistic fake Jellyfin server on 127.0.0.1 for running Nixie against: FluentFin's pages (login, home,
libraries, item pages, search) and the mpv backend's playback (PlaybackInfo, direct play with two audio and three
subtitle tracks, media segments, trickplay, progress reports). Standard library only.

    python server.py --out <dir> [--media <dir> | --mpv <mpv.exe> --media <dir>] [--port 0]
                     [--latency MS] [--latency-rule REGEX=MS|hang ...] [--jitter MS] [--ready-file <file>]

- Login: the generated test credentials in credentials.json (this folder), never real ones, or Quick Connect with no
  password at all: the client asks for a code (POST /QuickConnect/Initiate), the harness approves the code the client
  shows (POST /__harness/quickconnect/approve {"code": ...}, as a user would on another device), and the client's
  next GET /QuickConnect/Connect sees it and signs in (POST /Users/AuthenticateWithQuickConnect). Either way each
  sign-in gets a fresh random access token; tokens and Quick Connect secrets are never printed or logged. A signed-in
  client approves another device's code with POST /QuickConnect/Authorize?code=... (Settings > Other devices).
- Nixie 1.10 (silo, B1): --profile silo-native is the silo profile with Silo's native catalog (keywords, critics, box sets) at its own
  address too (silonative.py); with FAKESERVER_BIG_LIBRARY=152800 FAKESERVER_BIG_SHOWS=37700, the owner's scale (190,992 titles).
- Nixie 1.11 (S8): and Silo's whole native API for "Silo, fully native" (silonative.py and silonative_items, _play, _events): sign-in
  and sessions, the catalog and its pages, Home, user data, playback with a playable stream and HLS, signed artwork, the events socket,
  the pressure modes (SILO_DEFAULTS' native_*), and the zero-Jellyfin counter (GET/POST /__harness/silo-compat; summary.json's
  silo_compat; the request log's "compat"), with GET/POST /__harness/silo-native for the native state and its actions.
- Nixie 1.9.1 (silo): --profile silo (run-offscreen: NIXIE_FAKE_PROFILE=silo) answers as a Silo server's Jellyfin API does
  (briefs/silo/jellycompat-api.md, no live Silo yet): version 12.1.0, a 1,000-row page cap with the full TotalRecordCount, 24 rows
  with no Limit except a series' or season's children, MinDateLastSaved ignored (or honoured/refused), no /Playlists, /Devices
  or SyncPlay groups (404), Tags ignored, Quick Connect codes of six digits and 64-character upper-case secrets, name#profile,
  a 401 with a body for a temporary password, 429 for a locked name, 503 busy, media-source ids of their own and PlaybackInfo's
  PlaybackUnavailable/NoCompatibleStream. POST /__harness/silo {...} or FAKESERVER_SILO='{...}' (a run's start) sets the modes
  (SILO_DEFAULTS). A latency rule 'status:429;retry-after=N;count=M' sends Retry-After (and X-RateLimit-* on a 429) for M requests.
- Library: library.py (several views, hundreds of movies and shows with seasons and episodes, continue watching, next
  up, latest), artwork from imagegen.py at real sizes (posters 1000x1500, backdrops 1920x1080, ...), resized to the
  fillHeight/fillWidth/maxHeight/maxWidth asked for, as Jellyfin does.
- Media: media.py's test video (built with --mpv into --media when missing).
- Latency: --latency for every request, --latency-rule REGEX=MS for the paths matching REGEX (first match wins,
  'hang' = never answer, 'status:NNN' = answer that status (400-599) at once, 'empty' = 200 with no items); also
  POST /__harness/latency {"default": ms, "rules": [["regex", ms], ...]} while running. A REGEX with "\\?" in it is
  matched against the path and its query string, unquoted ('^/Items\\?.*ParentId=' = the item lists of one parent).
- FAKESERVER_SHOWCASE=<manifest.json or its folder> (repo polish): the README screenshots' curated library (showcase.py)
  instead of the generated one: its films, series and collections with their own files for pictures, nothing generated;
  GET /__harness/showcase lists its credits and problems. Off by default.
- FAKESERVER_BIG_SHOWS=<n> (Nixie 1.9, the summaries' pass): a "Shows Archive" library of n shows, each a season of one
  episode, every show's summary themed for the categories' word lists or plain, about 8 % with none; with
  FAKESERVER_BIG_LIBRARY=25877 and FAKESERVER_BIG_SHOWS=4975, the survey's library shape (30,852 titles). Every
  generated show's summary begins with a theme sentence about two times in three (library.py's SHOW_THEMES).
- FAKESERVER_BIG_SERIES=<seasons>x<episodes> (e.g. 10x20): a second showcase series in Shows, "A Tide of Seasons", every
  episode named uniquely in it; the fixture's "big_series" lists its seasons and episodes (null when off). Nixie 1.7.4: the
  series and its seasons have a cast of 16 with long names (library.py's LONG_CAST; the fixture's "big_series"."cast").
- FAKESERVER_REAL_SHAPE=1 (Nixie 1.7.5, the basics gate; rule 12's real shape): after everything else, with random sources
  of its own (the rest unchanged): "A Very Long-Running Chronicle of ..." in Shows (Season 1 of 13 episodes, Season 2 of 24,
  long names and one with no space to break at, the long cast; Season 1 and S2 E1-E5 watched, S2 E6 in progress: Continue
  watching's first card), a film with a long title and a cast of 48 in Movies, LONG_CAST's "Anneliese van der Westhuizen"
  in 40 films besides, and with FAKESERVER_COLLECTIONS a box set of 40 with a long name. Their names sort right after
  the showcase titles. The fixture's "real_shape" names them (null when off).
- Segments: POST /__harness/segments {"outro_seconds": N}: the end credits (Outro) run the last N seconds (40).
  {"outro_after": N}: they end N seconds before the end, with a scene after them (0; Silo's own marker too).
- Streams: POST /__harness/streams {"stall_after": bytes}: a media answer stops there, its connection open; {"encode_subtitle": true} serves the last embedded subtitle as burnt in
  ("Encode"), so picking it renegotiates the stream (a track change that can fail, with a PlaybackInfo rule).
- Request log: <out>/requests.jsonl, one line per request (time, method, path, query with keys/tokens redacted,
  status, bytes, total ms, injected delay, client); <out>/summary.json on shutdown and on GET /__harness/summary.
  1.12.2: each line's "n" is the request's arrival number, in order on both listeners; GET /__harness/mark answers its own
  {"n"}, so a gate check counts what came after it by "n", never by the PC's clock (drive.ps1's Get-Mark).
  Unknown endpoints answer 404 and are listed there as unhandled.
- Control (127.0.0.1 only, no auth): GET /__harness/fixture (the showcase items the UI harness navigates to),
  GET /__harness/trailer/<id> (Nixie 1.3.1: a still page standing in for YouTube's trailer embed),
  GET /__harness/release/latest and POST /__harness/release {"version"} (Nixie 1.3.1: GitHub's latest-release answer for
  the app's update check; FAKESERVER_RELEASE sets the version at start, 0.0.1 by default; Nixie 1.5: as strict as GitHub,
  with the installer to download, a rename, rate limits and failures: release.py),
  GET /__harness/summary, POST /__harness/latency, POST /__harness/streams, POST /__harness/shutdown,
  GET /__harness/quickconnect (the codes waiting, never their secrets), POST /__harness/quickconnect/approve,
  POST /__harness/libraries {"rename": {"old": "new"}, "add": ["name"]} (the views change; clients hear LibraryChanged),
  POST /__harness/seasons {"series": id, "add": [0], "remove": [0]} (Nixie 1.23.7: a show gains or loses seasons by number,
  0 is Specials; LibraryChanged),
  POST /__harness/titles {"add": [{"name", "library", "collection"}], "remove": ["name"]} (Nixie 1.8.1: films added, saved
  now, in a library made if it isn't there, "collection": null a mixed one; titles removed by name; LibraryChanged),
  POST /__harness/search {"mode": "stock" | "loose"} (1.5: search as 12.4's built-in provider, or any word as a plugin),
  POST /__harness/art {"art": "white"|"black"|"detail"|""} (Nixie 1.4.0: every image one flat colour from now on, as FAKESERVER_ART
  sets it at start; the image tags change with it, so a client that reads an item again asks for the new picture).
  POST /__harness/played {"series": id, "played": true} (sg-cw: the test user marks a series watched; answers its
  episodes; "days_ago": N dates them so), POST /__harness/resume {"min_pct": N} (Nixie 1.26.1: a play stopped under N percent
  loses its place, as on Jellyfin; 0, the default, keeps it), POST /__harness/lag {"stopped_ms": N} (sg-cw: Stopped reports applied N ms after they are answered).
- Next Up honours EnableRewatching (sg-cw), as Jellyfin's TVSeriesManager does.
- Devices (1.5.1 fixes, BH-150-M2): as Jellyfin, a sign-in ends the same user's older sessions on the same device id (the
  DeviceId of its Authorization header), so two copies that send one id sign each other out. POST /__harness/revoke
  {"device": id?} ends the test user's sessions (all of them, as "sign out of all devices", a removed device or a new
  password; or one device's); POST /__harness/signin {"device": id} signs the test user in from another copy with that id
  (no token answered); GET /__harness/devices lists the signed-in device ids with their client and user (never a token).
"""

import argparse
import base64
import collections
import datetime
import hashlib
import html
import json
import os
import random
import re
import secrets
import socket
import struct
import sys
import threading
import time
import urllib.parse
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import imagegen  # noqa: E402

TINY_PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==")
import library  # noqa: E402
import media as media_mod  # noqa: E402
import admin  # noqa: E402  (Nixie 1.2.0: the administration endpoints)
import release as release_mod  # noqa: E402  # 1.5 updater: the fake GitHub release (release.py)
import outside as outside_mod  # noqa: E402  # 1.7 keyless: the outside sources' fakes (outside.py)
import silonative  # noqa: E402  # Nixie 1.9.1 (silo 2a): the silo profile's own-address face
import showcase as showcase_mod  # noqa: E402  # repo polish: the screenshots' curated library (FAKESERVER_SHOWCASE)
from release import release_answer  # noqa: E402,F401  # 1.5 updater: kept importable from here

# Nixie 1.3.1: the trailer embed's stand-in (GET /__harness/trailer/<id>): a still frame of a "film" with a play bar, made of
# CSS only (nothing loaded from anywhere), so the theatre window's screenshots show a picture where the video goes.
# Nixie 1.4.0: it is a frame in the app's own wrapper page now (as YouTube's embed is), and speaks the IFrame Player API's
# messages the way YouTube's does: when the wrapper says it is listening, it answers ready, then as the mode says (POST
# /__harness/trailer {"mode"}): "play" playing (state 3, then 1), "error150"/"error153" that error, "hang" nothing at all.
# It posts only to the origin the embed was given (origin=), as YouTube does: a wrong origin hears nothing.
# Nixie 1.4.0 (review): like YouTube, it sends state changes and errors only after the page subscribed to them (the IFrame
# Player API's addEventListener command for onStateChange, onError): a page that never subscribes hears ready and nothing
# else, so the harness's 150/153 checks fail. "ad" stands for a pre-roll ad: answered, unstarted (-1) for 12 s, then playing.
# {"slow": n} makes the page's own load take n s (an image it waits for), as YouTube's frame often does. On every load it
# asks GET /__harness/trailer-seen when its storage still holds the mark of an earlier load (the app's web view is
# InPrivate: no earlier load is ever seen). Like YouTube's player it has a control the keyboard can reach (Pause), so a Tab
# into the theatre's video stays there.
TRAILER_MODES = ("play", "error150", "error153", "hang", "ad")
TRAILER_PAGE = """<!doctype html><html><head><meta charset="utf-8"><title>Harness trailer {id}</title><style>
html,body{margin:0;height:100%;overflow:hidden;background:#000;font-family:Segoe UI,sans-serif}
.f{position:absolute;inset:0;background:linear-gradient(180deg,#1c0512 0%,#500723 38%,#c9305a 62%,#f5b3a6 78%,#3a0f1f 79%,#12040a 100%)}
.s{position:absolute;left:62%;top:44%;width:16vw;height:16vw;margin:-8vw;border-radius:50%;background:linear-gradient(#fff4ee,#f5a8a5 50%,#f96985)}
.t{position:absolute;left:6%;bottom:22%;color:#fff4ee;font-size:4.2vw;font-weight:600;letter-spacing:.3vw;text-shadow:0 .3vw 1vw #000}
.k{display:block;font-size:1.4vw;letter-spacing:.5vw;color:#f7aa9c}
.b{position:absolute;left:0;right:0;bottom:0;height:12%;background:linear-gradient(transparent,rgba(0,0,0,.8))}
.p{position:absolute;left:3%;right:3%;bottom:5%;height:.5vw;background:rgba(255,255,255,.35)}
.p i{display:block;width:34%;height:100%;background:#f96985}
.e{position:absolute;inset:0;background:#000;color:#fff;font-size:2vw;display:flex;align-items:center;justify-content:center}
.c{position:absolute;left:3%;bottom:9%;padding:.4vw 1.2vw;border:0;border-radius:.4vw;background:rgba(0,0,0,.6);color:#fff;font:600 1.2vw Segoe UI,sans-serif}
</style></head><body><div class="f"></div><div class="s"></div>
<div class="t"><span class="k">HARNESS TRAILER &middot; {id}</span>A Quiet Harbor</div><div class="b"></div><div class="p"><i></i></div>
<button class="c" type="button">Pause</button>{error}{slow}
<script>
(function () {
  try {
    if (localStorage.getItem("nixieHarnessSeen")) { new Image().src = "/__harness/trailer-seen"; }
    localStorage.setItem("nixieHarnessSeen", "1");
  } catch (x) { }
  var mode = "{mode}", q = new URLSearchParams(location.search), origin = q.get("origin");
  if (!origin) { return; }
  function post(m) { m.id = 1; m.channel = "widget"; parent.postMessage(JSON.stringify(m), origin); }
  var told = false, subs = {}, ran = false;
  function run() {
    var need = mode.indexOf("error") === 0 ? "onError" : "onStateChange";
    if (ran || mode === "hang" || !subs[need]) { return; }
    ran = true;
    setTimeout(function () {
      if (mode === "play") {
        post({ event: "onStateChange", info: 3 });
        post({ event: "onStateChange", info: 1 });
      } else if (mode === "ad") {
        post({ event: "onStateChange", info: -1 });
        setTimeout(function () { post({ event: "onStateChange", info: 3 }); post({ event: "onStateChange", info: 1 }); }, 12000);
      } else {
        post({ event: "onError", info: mode === "error150" ? 150 : 153 });
      }
    }, 300);
  }
  window.addEventListener("message", function (e) {
    if (e.source !== parent) { return; }
    var d; try { d = JSON.parse(e.data); } catch (x) { return; }
    if (!d || mode === "hang") { return; }
    if (d.event === "listening" && !told) {
      told = true;
      post({ event: "initialDelivery", info: { playerState: -1 } });
      post({ event: "onReady" });
    }
    if (d.event === "command" && d.func === "addEventListener" && d.args && typeof d.args[0] === "string") {
      subs[d.args[0]] = true;
      run();
    }
  });
})();
</script></body></html>"""


def trailer_page(vid, mode, slow=0):
    """The stand-in for the embed of `vid` in `mode` (TRAILER_MODES): the id escaped, the mode one of the fixed ones; with
    `slow` seconds, an image the page's load waits for (GET /__harness/trailer-slow answers after that long)."""
    mode = mode if mode in TRAILER_MODES else "play"
    error = ('<div class="e">Harness stand-in: YouTube error %s</div>' % mode[5:]) if mode.startswith("error") else ""
    wait = '<img alt="" style="display:none" src="/__harness/trailer-slow?s=%d">' % int(slow) if slow else ""
    return (TRAILER_PAGE.replace("{id}", html.escape(vid[:32])).replace("{mode}", mode).replace("{error}", error)
            .replace("{slow}", wait)).encode("utf-8")


TRANSPARENT_GIF = base64.b64decode("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7")

TICKS = library.TICKS
TOKEN_RE = re.compile(r'Token="([^"]*)"')
CLIENT_RE = re.compile(r'Client="([^"]*)"')
SECRET_KEYS = {"api_key", "apikey", "token", "x-emby-token", "pw", "password", "secret",
               "st", "sig"}   # Nixie 1.11 (S8): Silo's stream reference and artwork signature are credentials too
WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
# 1.5 qacheck (BH-140X-m4): how the token may be sent. "strict", the default, as Jellyfin 12 (EnableLegacyAuthorization off,
# its default from v12; tools\qa-servers\live-auth.ps1 checks it against 12.4.0): only "Authorization: MediaBrowser ...
# Token=..." and the ApiKey query parameter; X-Emby-Authorization, X-Emby-Token, X-MediaBrowser-Token, the "Emby" scheme
# and api_key are not read (a request with only those is anonymous: 401 where a token is needed). "legacy" reads them all,
# as 10.x does by default, for a run that needs the old forms (run-offscreen.ps1: NIXIE_FAKE_LEGACY_AUTH=1).
AUTH_STRICT, AUTH_LEGACY = "strict", "legacy"
VERSIONS = {AUTH_STRICT: "12.4.0", AUTH_LEGACY: "10.11.11"}
# Nixie 1.9.1 (silo): --profile silo (run-offscreen: NIXIE_FAKE_PROFILE=silo) makes the fake answer as a Silo server's Jellyfin
# API does, from briefs\silo\jellycompat-api.md (not from a live Silo, none exists yet). The Jellyfin profile is the default and
# is unchanged. POST /__harness/silo sets the modes below at run time.
PROFILE_JELLYFIN, PROFILE_SILO = "jellyfin", "silo"
PROFILE_SILO_NATIVE = "silo-native"   # Nixie 1.10 (silo, B1): the silo profile with Silo's native catalog too (silonative.py)
SILO_VERSION = "12.1.0"
SILO_DEFAULTS = {
    "cap": 1000,              # rows per page (an explicit Limit above it gets this many)
    "default": 24,            # rows when /Items names no Limit (a series' or season's children get the cap)
    "delta": "ignore",        # MinDateLastSaved / MinDateLastSavedForUser: honour | ignore | refuse (the contract is silent)
    "compound": False,        # more than the first SortBy key counts
    "playback": "ok",         # PlaybackInfo: ok | unavailable (400) | unavailable200 | nocompat (200, no sources, ErrorCode)
    "playback_item": "",      # limit the playback mode to this item id ("" = every item)
    "playback_delay_ms": 0,   # 1.14.5 (BH-1123-m2): PlaybackInfo answers this late (the loading screen stays up to press a key on it)
    "temp_password": [],      # names whose sign-in is 401 with a body (a temporary password)
    "locked": [],             # names whose sign-in is 429 with Retry-After
    "lock_after": 5,          # wrong passwords before a name is locked (0 = never)
    "busy": 0,                # the next N password sign-ins answer 503 with Retry-After: 1
    "authorize_budget": 0,    # Quick Connect approvals before 429 (0 = no limit)
    "refuse": [],             # more routes answered 404: users-me, favorite, search-hints, plugins
    # 1.9.1 (silo 2a), Silo's own address (Host: localhost, silonative.py): connect-info's Jellyfin layer on | off | badurl | nourl,
    # the profiles one | pin (a PIN profile "locked", PIN 1234), and whether the account's password works on the layer
    "native_layer": "on",
    "native_profiles": "one",
    # 1.22 (the PIN prompt's on-screen checks): the PIN profile's name ("" = "locked"), settable mid-run
    "native_pin_name": "",
    # 1.22 (a video started under the PIN prompt): the test user's name on the Jellyfin layer is "<name>#<this>", as Silo names the
    # layer user of a household profile ("" = the bare account name: the primary profile). With native_pin_name the same, "Sign in to
    # Silo too" keeps a session of the PIN profile beside the Jellyfin sign-in.
    "native_layer_profile": "",
    "native_password_login": False,
    # 1.12 (B6, age limits): native_profiles "kids" adds the profile "Kids" with a PG ceiling (every native list and page hides what's
    # above it); GET /api/v2/profiles answers this status instead (0 off: the profiles' limits can't be read); each profile's watchlist
    # starts with N titles rated PG or under and N above (silonative_watchlist.seed; GET /__harness/silo-native's watchlist_seeded)
    "native_profiles_refuse": 0,
    "native_watchlist_seed": 0,
    # 1.12 (B6, the watchlist: silonative_watchlist.py), settable from a gate run since 1.12.2 (they were read, never declared, so only the
    # fake's own tests could set them): requests on (titles kept, an add doesn't request) | watchlist (an add requests it too) | off
    # (requests disabled: every /watchlist/titles operation 409 capability_disabled, as the QA server) | blocked (the profile may not
    # request: 403); the state of a request a watchlist add made (pending | approved | processing); the next N watchlist writes answered 503
    "native_requests": "on",
    "native_request_state": "pending",
    "native_watchlist_refuse": 0,
    # 1.10.0 (silo-native): each library's box_sets_enabled (listUserLibraries): some (every movie library but Documentaries, so a run
    # sees a library with box sets on and one with them off) | on | off
    "native_box_sets": "some",
    # 1.13.1: curated server collections shown in one library that draw their titles from others (Silo #3711; the owner's Silo,
    # 2026-12-09, a streaming service's list that opened empty): "Streaming Picks" and "Weeknight Series" in the first library with
    # box sets on (silonative_items.curated_elsewhere). Asked with library_id, a collection lists only that library's titles, as Silo
    "native_curated_elsewhere": False,
    # 1.12.3 (has_more): the Continue watching section's own item_limit (a setting on the server or the profile; None: the QA server's
    # 100). As the QA server answers (2026-12-08), it caps the section's cards and total_count with no has_more; has_more is sent only
    # when the request's item_limit cut the section, and the catalog's source=section pages go past it (silonative_items.section)
    "native_continue_limit": None,
    # 1.10 (silo, B2): the recommendations (silonative.py): on | off (404, as a Silo with its engine off) | empty (every list empty),
    # and Not interested's capability: available | disabled
    "native_recs": "on",
    "native_not_interested": "available",
    # 1.12 (silo, B7): Seasonal Picks (silonative_seasonal.py): date (Silo's windows on today's date) | off (no holidays route: 404) |
    # none (out of season) | a theme key (christmas, thanksgiving, halloween, new_year) | untitled:<theme> (a title an admin typed)
    "native_seasonal": "date",
    # 1.12 (silo, B4): the profile's ratings (/api/v2/ratings, silonative.py): on | down (503 on every ratings route, as a Silo that
    # can't answer)
    "native_ratings": "on",
    # 1.13 (silo2, silonative_more.py): Watch tonight, Popular and Recently added: on | off (404) | empty | down (503); the profile's Home
    # layout: "" (the server's, silonative_seasonal) or a comma list of section_type[:media_scope][!] (! hidden), in order; the watch
    # history: on | down (503 on the read) | refuse (403 on the remove); a show's kept audio: on | down; the household's title standings:
    # available | disabled
    "native_shelves": "on",
    "native_sections": "",
    "native_history": "on",
    "native_audio_prefs": "on",
    "native_settings": "on",
    # Nixie 1.21: values set for this device alone ({key: value}); they beat the profile's, as on the QA server
    "native_settings_device": {},
    # Nixie 1.14: how many of the test media's audio tracks a film's or an episode's file lists in the catalog (0: all; 1: one, as an
    # episode with one language, which no Silo kept audio of its show can change)
    "native_audio_listed": 0,
    "native_allowances": "available",
    # 1.10 (silo, B3): Silo's markers on the silo-native profile (silonative.py): episodes | intro | none (the QA server's, no detection),
    # and who may write them: the account's role (user | admin: an admin may on the primary profile) and its permissions (marker_edit)
    "native_markers": "episodes",
    "native_role": "user",
    "native_permissions": [],
    # Nixie 1.11 (S8, silo-native; silonative*.py): sign-in and session: the access token's life (s; 28,800 on the QA server; a
    # short one tests expiry) and the refresh token's (each refresh rotates it)
    "native_token_ttl": 28800,
    "native_refresh_ttl": 2592000,
    # pressure: the hourly session quota ({"burst": N, "per_hour": R}: enforced; null: counted only), a burst of refusals
    # ({"count": M, "retry_after": S, "status": 429 | 503, "match": "regex of the route under /api/v2"}), every request refused as
    # too old an app (410 | 426, client_upgrade_required; 0 off), and the next N requests with a cursor answered invalid_cursor
    "native_quota": None,
    "native_burst": None,
    "native_upgrade": 0,
    "native_invalid_cursor": 0,
    # playback: how the server delivers (original_http | server_remux_progressive | server_remux_hls | server_transcode_hls |
    # terminal: a refusal with native_terminal_reason), a session's end after so many seconds with no progress, or paused, and the
    # life of a plan's stream reference (st)
    "native_delivery": "original_http",
    "native_terminal_reason": "no_compatible_route",
    "native_idle_timeout": 45,
    "native_paused_timeout": 1800,
    "native_st_ttl": 86400,
    "native_replan_terminal": "",   # 1.11.2: a reason refuses every replan (adaptation_unavailable); "" off
    "native_replan_media_fails": False,   # 1.11.2: a replan is taken, but its new stream answers 500 (the player can't load it)
    # devlogs (stall watch): the original file breaks at at_s seconds of its length for for_s seconds: {"kind": "silent", ...} stops
    # sending bytes but keeps the connection; {"kind": "close", ...} closes it, and a new request waits out the rest (silonative_play)
    "native_stream_fault": None,
    # media: the life of a signed artwork URL, how an expired one is refused (404 as the QA server; 403), seek-bar previews
    "native_art_ttl": 86400,
    "native_art_refusal": 404,
    # 1.12.1: where the pictures are: signed (every one signed on Silo's own address, as the QA server's) | outside (as a real Silo that
    # doesn't proxy them: items' and people's absolute and unsigned on a second host, the fake's own second port; collections'
    # root-relative and unsigned, /images/collection-templates/...; silonative_play.art_url)
    "native_art_host": "signed",
    "native_trickplay": True,
    # realtime: available | disabled, and a socket's life (s)
    "native_events": "available",
    "native_ws_lifetime": 300,
}
# 1.12.2: the settings with a fixed set of values, checked where they are set (POST /__harness/silo, FAKESERVER_SILO)
SILO_CHOICES = {
    "native_requests": ("on", "watchlist", "off", "blocked"),
    "native_request_state": ("pending", "approved", "processing"),
}


def silo_choice_error(body):
    """1.12.2: why the silo settings in body can't be taken (a value not among its choices; a count that isn't one), or None."""
    for key, choices in SILO_CHOICES.items():
        if key in body and body[key] not in choices:
            return "%s is %s" % (key, " | ".join(choices))
    refuse = body.get("native_watchlist_refuse", 0)
    if isinstance(refuse, bool) or not isinstance(refuse, int) or refuse < 0:
        return "native_watchlist_refuse is a count (0 or more)"
    own = body.get("native_continue_limit")
    if own is not None and (isinstance(own, bool) or not isinstance(own, int) or own < 1):
        return "native_continue_limit is null or a count (1 or more)"
    return None


NATIVE_DELIVERIES = ("original_http", "server_remux_progressive", "server_remux_hls", "server_transcode_hls", "terminal")


def stream_fault_ok(fault):
    """devlogs (stall watch): native_stream_fault is None or {"kind": "silent" | "close", "at_s": s >= 0, "for_s": s >= 0}."""
    if fault is None:
        return True
    if not isinstance(fault, dict) or set(fault) - {"kind", "at_s", "for_s"} or fault.get("kind") not in ("silent", "close"):
        return False
    return all(isinstance(fault.get(k, 0), (int, float)) and fault.get(k, 0) >= 0 for k in ("at_s", "for_s"))
SILO_REFUSED = ("/playlists", "/devices", "/syncplay/")
SILO_ROUTES = {"users-me": "/users/me", "favorite": "/userfavoriteitems", "search-hints": "/search/hints",
               "plugins": "/plugins"}
HEX32 = re.compile(r"[0-9a-f]{32}")


def auth_token(headers, query, mode):
    """(token or None, the form it came in, Client= of the header read). Forms: "header" (Authorization: MediaBrowser),
    "apikey" (?ApiKey=), "none", or "legacy:<form>" for one only a legacy server reads (strict mode then gives no token).
    query: lower-cased keys (the server's own parse; ASP.NET reads query keys case-insensitively, so apikey is ApiKey)."""
    auth = headers.get("Authorization") or ""
    scheme = auth.split(" ", 1)[0].lower() if auth else ""
    if auth and scheme == "mediabrowser":
        m = TOKEN_RE.search(auth)
        cm = CLIENT_RE.search(auth)
        if m and m.group(1):
            return m.group(1), "header", cm.group(1) if cm else ""
    if (query.get("apikey") or [""])[0]:
        cm = CLIENT_RE.search(auth) if scheme == "mediabrowser" else None
        return query["apikey"][0], "apikey", cm.group(1) if cm else ""
    legacy = []
    if auth and scheme != "mediabrowser" and TOKEN_RE.search(auth):
        legacy.append(("scheme-" + scheme, TOKEN_RE.search(auth).group(1), CLIENT_RE.search(auth)))
    x = headers.get("X-Emby-Authorization") or ""
    if x and TOKEN_RE.search(x):
        legacy.append(("x-emby-authorization", TOKEN_RE.search(x).group(1), CLIENT_RE.search(x)))
    for h in ("X-Emby-Token", "X-MediaBrowser-Token"):
        if headers.get(h):
            legacy.append((h.lower(), headers.get(h), None))
    if (query.get("api_key") or [""])[0]:
        legacy.append(("query-api_key", query["api_key"][0], None))
    client_m = CLIENT_RE.search(auth) or CLIENT_RE.search(x)
    client = client_m.group(1) if client_m else ""
    if legacy:
        form, token, cm = legacy[0]
        if mode == AUTH_LEGACY:
            return token, "legacy:" + form, (cm.group(1) if cm else client)
        return None, "legacy:" + form, "" if scheme != "mediabrowser" else client
    return None, "none", client if mode == AUTH_LEGACY or scheme == "mediabrowser" else ""


BASE_SIZES = {  # (kind, image type) -> (width, height); None kind = any
    ("movie", "Primary"): (1000, 1500), ("series", "Primary"): (1000, 1500), ("season", "Primary"): (1000, 1500),
    ("person", "Primary"): (500, 750), ("episode", "Primary"): (1280, 720), ("view", "Primary"): (960, 540),
    (None, "Backdrop"): (1920, 1080), (None, "Thumb"): (1280, 720), (None, "Logo"): (800, 310),
    (None, "Banner"): (1000, 185), (None, "Chapter"): (1280, 720), (None, "Art"): (1000, 562),
    (None, "Disc"): (1000, 1000), (None, "Primary"): (1000, 1500),
}


def rule_value(value):
    """A rule's value: ms (a number) of delay, 'hang' (never answer), 'status:NNN' (answer NNN at once: a failing
    server; 400-599 only, as the answer has a JSON body) or 'empty' (200 with no items: an empty library). Anything else
    is a ValueError."""
    s = str(value).strip().lower()
    if s in ("hang", "empty"):
        return s
    if s.startswith("status:"):
        code, *opts = s.split(":", 1)[1].split(";")
        if not code.isdigit() or not 400 <= int(code) <= 599:
            raise ValueError("status:%s is not an HTTP error status (400-599)" % code)
        # Nixie 1.9.1 (silo): status:429;retry-after=N;count=M: sends Retry-After (and X-RateLimit-* on a 429) for the next M
        # matching requests (every one without count), then the rule is spent
        kept = []
        for o in opts:
            k, _, v = o.strip().partition("=")
            if k not in ("retry-after", "count") or not v.isdigit() or (k == "count" and int(v) < 1):
                raise ValueError("status:%s: %r is not retry-after=N or count=M (N, M whole numbers)" % (code, o))
            kept.append("%s=%d" % (k, int(v)))
        return ";".join(["status:%d" % int(code)] + kept)
    return float(value)


class Server:
    def __init__(self, out, media_meta, credentials, latency=0.0, rules=(), jitter=0.0, port=0, seed=20261115,
                 admin=True, auth=AUTH_STRICT, profile=PROFILE_JELLYFIN):
        self.out = out
        if auth not in VERSIONS:
            raise ValueError("auth must be %s or %s" % (AUTH_STRICT, AUTH_LEGACY))
        if profile not in (PROFILE_JELLYFIN, PROFILE_SILO, PROFILE_SILO_NATIVE):
            raise ValueError("profile must be %s, %s or %s" % (PROFILE_JELLYFIN, PROFILE_SILO, PROFILE_SILO_NATIVE))
        self.auth = auth            # 1.5 qacheck: AUTH_STRICT (Jellyfin 12) or AUTH_LEGACY
        self.profile = profile
        self.silo = dict(SILO_DEFAULTS) if profile in (PROFILE_SILO, PROFILE_SILO_NATIVE) else None   # Nixie 1.9.1: the silo profile's modes
        self.silo_native = profile == PROFILE_SILO_NATIVE   # 1.10 (silo, B1): and Silo's native catalog
        self.native_refresh = {}    # 1.10: refresh token -> user id (never logged)
        self.native_cache = {}      # 1.10: the native catalog's order and box sets, made once a library size
        self.native_not_interested = {}   # 1.10 (silo, B2): by profile (X-Profile-Id), the content ids marked Not interested, newest first
        self.native_ratings = {}    # 1.12 (silo, B4): by profile (X-Profile-Id), content id -> {"rating", "rated_at", "seq"}
        self.native_markers = {}    # 1.10 (silo, B3): the manual markers written (file id -> kind -> segment)
        self.user_config = {}       # 1.14.5: a user's saved Configuration keys (POST /Users/Configuration), over the defaults
        self.nstate = silonative.State()   # 1.11 (S8): the native API's sessions, plays, sockets and the zero-Jellyfin counter
        if self.silo and os.environ.get("FAKESERVER_SILO"):
            # a run's starting modes (the same names as POST /__harness/silo): FAKESERVER_SILO='{"playback": "nocompat"}'
            start = json.loads(os.environ["FAKESERVER_SILO"])
            unknown = [k for k in start if k not in SILO_DEFAULTS]
            if unknown:
                raise ValueError("FAKESERVER_SILO: unknown setting %s" % unknown)
            if silo_choice_error(start):   # 1.12.2
                raise ValueError("FAKESERVER_SILO: " + silo_choice_error(start))
            if start.get("native_art_host", "signed") not in ("signed", "outside"):   # 1.12.1
                raise ValueError("FAKESERVER_SILO: native_art_host is signed | outside")
            if not stream_fault_ok(start.get("native_stream_fault")):   # devlogs (stall watch)
                raise ValueError("FAKESERVER_SILO: native_stream_fault is null or {kind: silent | close, at_s, for_s}")
            self.silo.update(start)
        self.silo_fails = collections.Counter()   # wrong passwords per name (the silo lock)
        self.native_tokens, self.native_devices = {}, {}   # 1.9.1 (silo 2a): the native sessions and device codes (never logged)
        self.native_fails = collections.Counter()           # wrong native passwords per name
        self.silo_authorized = 0
        self._src_map = (0, {})
        self.rule_used = collections.Counter()    # 1.9.1: requests a count= rule has answered
        self.version = SILO_VERSION if self.silo else VERSIONS[auth]
        os.makedirs(out, exist_ok=True)
        self.media = media_meta
        self.creds = credentials
        self.server_id = library.norm_id(hashlib.md5(b"ffh-server").hexdigest())
        self.users = {}
        for entry in [credentials] + ([credentials["second_user"]] if credentials.get("second_user") else []):
            uid = hashlib.md5(("ffh-user:" + entry["username"]).encode()).hexdigest()
            self.users[uid] = {"name": entry["username"], "password": entry["password"]}
        self.user_id = next(iter(self.users))
        self.admin = admin
        runtime = int(media_meta["duration_ms"]) * 10_000
        self.lib = library.Library(self.server_id, self.user_id, runtime, seed=seed)
        self.lib.no_collection_ids = profile == PROFILE_SILO_NATIVE   # 1.10 (silo, B1): franchises come as native box sets
        self.tokens = {}            # token -> user id (never logged)
        self.token_device = {}      # 1.5.1 fixes (BH-150-M2): token -> (device id, client) it was given to (never logged)
        self.quick = {}             # Quick Connect secret -> {code, user (once approved), client...} (never logged)
        self.lock = threading.Lock()
        self.latency = latency
        self.rules = [(re.compile(r, re.I), rule_value(ms)) for r, ms in rules]
        self.jitter = jitter
        self.pictures_fail = False      # POST /__harness/pictures (1.22): every picture answers 503
        self.pictures_missing = None    # ... and these titles' always 404
        self.stall_after = 0            # POST /__harness/streams {"stall_after": bytes}: a media answer stops there and stays open (0: never)
        self.encode_subtitle = False    # POST /__harness/streams: the last embedded subtitle burnt in (a restart to pick)
        # Nixie 1.3.1: the version GET /__harness/release/latest answers (the app's update check in a harness run)
        # 1.5 updater: the whole fake release (release.py): the installer, a rename, rate limits, failures
        self.release = release_mod.FakeRelease(os.environ.get("FAKESERVER_RELEASE") or "0.0.1")
        # 1.7 keyless: the outside sources (TMDb export files, Wikidata; stream T adds its own), as strict as the real ones
        self.outside = outside_mod.FakeOutside(self.lib)
        # Nixie 1.4.0: how the trailer stand-in answers (POST /__harness/trailer {"mode"}: TRAILER_MODES)
        self.trailer_mode = "play"
        self.trailer_slow = 0
        self.seq = 0
        self.arrivals = 0           # 1.12.2: every request's arrival number, in order (entries' "n"; GET /__harness/mark)
        self.counts = collections.Counter()
        self.unhandled = collections.Counter()
        self.sessions = []          # PlaySessionIds issued
        self.reports = []           # playback reports: kind, item, position, play session, client
        self.sockets = []
        self.stopped_lag = 0.0      # sg-cw: POST /__harness/lag: a Stopped report is applied this many seconds after it is answered
        self.playing_elsewhere = [] # Nixie 1.21 (On your other devices): POST /__harness/sessions: what other devices play
        self.refuse_playlists = 0   # 1.6 collections: POST /__harness/playlists {"refuse": 403}: POST /Playlists answers that
        self.image_cache = collections.OrderedDict()
        self.started = time.time()
        self.log_file = open(os.path.join(out, "requests.jsonl"), "a", encoding="utf-8")
        self.httpd = ThreadingHTTPServer(("127.0.0.1", port), self._handler())
        self.httpd.daemon_threads = True
        self.port = self.httpd.server_address[1]
        self.url = "http://127.0.0.1:%d" % self.port
        self._srt = {}

    # ------------------------------------------------------------------ plumbing
    def serve(self):
        self.httpd.serve_forever(poll_interval=0.2)

    def stop(self):
        self.write_summary()
        threading.Thread(target=self.httpd.shutdown, daemon=True).start()
        if getattr(self, "art_outside", None) is not None:   # 1.12.1: the outside picture host (silonative_play.OutsideArt)
            threading.Thread(target=self.art_outside.close, daemon=True).start()

    def delay_for(self, path, query=""):
        # season speed: a rule with "\?" in its regex is matched against the path and its query string, unquoted
        # ("/Items?ParentId=..."), so it can pick out one kind of list request; any other rule against the path alone
        for n, (rx, ms) in enumerate(self.rules):
            if rx.search(path + "?" + query if "\\?" in rx.pattern else path):
                if isinstance(ms, str) and ";count=" in ms:   # 1.9.1: a rule with count=M answers M requests, then is spent
                    with self.lock:
                        if self.rule_used[n] >= int(ms.split(";count=")[1].split(";")[0]):
                            continue
                        self.rule_used[n] += 1
                return ms
        return self.latency

    def arrive(self):
        """1.12.2: the next arrival number (a request's "n" in requests.jsonl, given when it arrives, on either listener). A gate check
        counts the requests after a mark (GET /__harness/mark) by it, never by the PC's clock, which Windows may step back."""
        with self.lock:
            self.arrivals += 1
            return self.arrivals

    def record(self, entry):
        with self.lock:
            self.seq += 1
            entry["seq"] = self.seq
            self.counts[entry.get("route") or "?"] += 1
            if entry.get("unhandled"):
                self.unhandled["%s %s" % (entry["method"], entry["pattern"])] += 1
            self.log_file.write(json.dumps(entry) + "\n")
            self.log_file.flush()

    def summary(self):
        with self.lock:
            out = {"url": self.url, "uptime_s": round(time.time() - self.started, 1), "requests": self.seq,
                   "by_route": dict(self.counts.most_common()), "unhandled": dict(self.unhandled.most_common()),
                   "play_sessions": list(self.sessions), "reports": list(self.reports),
                   # Nixie 1.12.2 (sess): the session sockets open now (/socket, 101), none the server closed
                   "jellyfin_sockets": sum(1 for ws in self.sockets if not ws.closed),
                   "latency": {"default_ms": self.latency, "rules": [[r.pattern, ms] for r, ms in self.rules],
                               "jitter_ms": self.jitter}}
        if self.silo_native:   # Nixie 1.11 (S8): what the zero-Jellyfin check reads
            out["silo_compat"] = silonative.compat_summary(self)
        return out

    def write_summary(self):
        with open(os.path.join(self.out, "summary.json"), "w", encoding="utf-8") as f:
            json.dump(self.summary(), f, indent=2)

    # ------------------------------------------------------------------ model helpers
    # 1.5.1 fixes (BH-150-M2): sign-ins and devices, as Jellyfin keeps them
    def quick_get(self, secret):
        """The Quick Connect request for a secret; Silo matches the secret in any case (jellycompat-api.md 894)."""
        entry = self.quick.get(secret)
        if entry or not self.silo:
            return entry
        low = secret.lower()
        return next((e for k, e in self.quick.items() if k.lower() == low), None)

    def uid_of(self, name):
        """The id of the user called name (None: the test user)."""
        name = (name or self.creds["username"]).lower()
        return next((u for u, v in self.users.items() if v["name"].lower() == name), self.user_id)

    def other_sessions(self):
        """GET /Sessions (Nixie 1.21): the test user's other devices, as /__harness/sessions set them, heard from now."""
        now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.0000000Z")
        return [{"Id": "other-%d" % n, "UserId": self.user_id, "UserName": self.creds["username"], "Client": "Nixie for TV", "DeviceId": "other-device-%d" % n,
                 "DeviceName": s.get("device") or "TV", "LastActivityDate": now, "LastPlaybackCheckIn": now, "ApplicationVersion": "1.0.0", "IsActive": True,
                 "NowPlayingItem": self.lib.dto(self.lib.get(str(s["id"]))),
                 "PlayState": {"PositionTicks": int(float(s.get("seconds") or 0) * 1e7), "IsPaused": bool(s.get("paused")), "CanSeek": True}}
                for n, s in enumerate(self.playing_elsewhere)]

    def sessions_on(self, uid, device):
        """The user's sessions on the device id (what a sign-in from it ends)."""
        with self.lock:
            return sum(1 for t, u in self.tokens.items() if u == uid and self.token_device.get(t, ("", ""))[0] == device)

    def sign_in(self, uid, device, client):
        """A new token for uid, given to device: as Jellyfin's AuthenticateNewSession, the user's older sessions on the same
        device id end first (no device id, nothing ends). The token is never logged."""
        token = secrets.token_hex(16)
        with self.lock:
            if device:
                for old in [t for t, u in self.tokens.items() if u == uid and self.token_device.get(t, ("", ""))[0] == device]:
                    self.tokens.pop(old, None)
                    self.token_device.pop(old, None)
            self.tokens[token] = uid
            self.token_device[token] = (device, client or "")
        return token

    def user_dto(self, uid):
        u = self.users[uid]
        now = library.iso(datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None))
        name = u["name"]
        layer = str((self.silo or {}).get("native_layer_profile") or "")
        if layer and name.lower() == str(self.creds["username"]).lower():
            name = "%s#%s" % (name, layer)   # 1.22: the layer user of a household profile
        return {"Name": name, "ServerId": self.server_id, "ServerName": "Harness Jellyfin (fake)", "Id": uid,
                "HasPassword": True, "HasConfiguredPassword": True, "HasConfiguredEasyPassword": False,
                "EnableAutoLogin": False, "LastLoginDate": now, "LastActivityDate": now,
                "Configuration": {"AudioLanguagePreference": "", "PlayDefaultAudioTrack": True,
                                  "SubtitleLanguagePreference": "", "DisplayMissingEpisodes": False,
                                  "GroupedFolders": [], "SubtitleMode": "Default", "DisplayCollectionsView": False,
                                  "EnableLocalPassword": False, "OrderedViews": [], "LatestItemsExcludes": [],
                                  "MyMediaExcludes": [], "HidePlayedInLatest": True, "RememberAudioSelections": True,
                                  "RememberSubtitleSelections": True, "EnableNextEpisodeAutoPlay": True,
                                  "CastReceiverId": "F007D354", **self.user_config.get(uid, {})},
                "Policy": {"IsAdministrator": self.admin and uid == self.user_id, "IsHidden": False,
                           "IsDisabled": False, "EnableAllFolders": True, "EnableMediaPlayback": True,
                           "EnableAudioPlaybackTranscoding": True, "EnableVideoPlaybackTranscoding": True,
                           "EnablePlaybackRemuxing": True, "EnableContentDeletion": False,
                           "EnableContentDownloading": True, "EnableRemoteControlOfOtherUsers": False,
                           "EnableSharedDeviceControl": True, "EnableRemoteAccess": True,
                           "EnableLiveTvManagement": False, "EnableLiveTvAccess": False,
                           "EnableSyncTranscoding": True, "EnableMediaConversion": True,
                           "EnableUserPreferenceAccess": True, "EnablePublicSharing": True,
                           "AccessSchedules": [], "BlockUnratedItems": [], "EnabledDevices": [],
                           "EnabledChannels": [], "EnabledFolders": [], "BlockedTags": [], "AllowedTags": [],
                           "InvalidLoginAttemptCount": 0, "LoginAttemptsBeforeLockout": -1, "MaxActiveSessions": 0,
                           # 1.21: FAKESERVER_SUBTITLE_SEARCH=1: the account may search for subtitles (its results: RemoteSearch below)
                           "EnableSubtitleManagement": os.environ.get("FAKESERVER_SUBTITLE_SEARCH") == "1",
                           "RemoteClientBitrateLimit": 0, "SyncPlayAccess": "CreateAndJoinGroups",
                           # 1.24: a Silo server's Jellyfin address names its own (docs/SILO-NATIVE.md, userPolicyResponse)
                           "AuthenticationProviderId": "silo-local" if self.silo else "Jellyfin.Server.Implementations.Users.DefaultAuthenticationProvider",
                           "PasswordResetProviderId": "Jellyfin.Server.Implementations.Users.DefaultPasswordResetProvider"}}

    def media_streams(self, item):
        m, iid = self.media, item["Id"]
        v = m["video"]
        streams = [{"Codec": v["codec"], "TimeBase": "1/1000", "VideoRange": "SDR", "VideoRangeType": "SDR",
                    "DisplayTitle": "720p %s SDR" % v["codec"].upper(), "IsInterlaced": False, "IsAVC": v["codec"] == "h264",
                    "BitRate": v["bitrate"], "BitDepth": 8, "RefFrames": 1, "IsDefault": True, "IsForced": False,
                    "Height": v["height"], "Width": v["width"], "AverageFrameRate": v["fps"], "RealFrameRate": v["fps"],
                    "Profile": "Main" if v["codec"] == "h264" else "Simple Profile", "Type": "Video",
                    "AspectRatio": "16:9", "Index": 0, "IsExternal": False, "IsTextSubtitleStream": False,
                    "SupportsExternalStream": False, "PixelFormat": "yuv420p", "Level": 40}]
        for k, a in enumerate(m["audio"]):
            streams.append({"Codec": a["codec"], "Language": a["language"], "Title": a["title"],
                            "DisplayTitle": "%s - %s - Stereo%s" % (a["title"], a["codec"].upper(), " - Default" if k == 0 else ""),
                            "ChannelLayout": "stereo", "BitRate": a["bitrate"], "Channels": a["channels"],
                            "SampleRate": 48000, "IsDefault": k == 0, "IsForced": False, "Type": "Audio",
                            "Index": 1 + k, "IsExternal": False, "IsTextSubtitleStream": False,
                            "SupportsExternalStream": False, "Level": 0})
        base = 1 + len(m["audio"])
        for k, s in enumerate(m["subtitles"]):
            # the server burns a subtitle in ("Encode") when the client cannot show it: picking it restarts the stream
            encode = self.encode_subtitle and k == len(m["subtitles"]) - 1
            streams.append({"Codec": s["codec"], "Language": s["language"], "Title": s["title"],
                            "DisplayTitle": "%s - %s" % (s["title"], s["codec"].upper()), "IsDefault": False,
                            "IsForced": False, "IsHearingImpaired": False, "Type": "Subtitle", "Index": base + k,
                            "IsExternal": False, "IsTextSubtitleStream": True, "SupportsExternalStream": True,
                            "DeliveryMethod": "Encode" if encode else "Embed", "LocalizedUndefined": "Undefined",
                            "LocalizedDefault": "Default", "LocalizedForced": "Forced", "Level": 0})
        ext = m["external_subtitle"]
        index = base + len(m["subtitles"])
        streams.append({"Codec": ext["codec"], "Language": ext["language"], "Title": ext["title"],
                        "DisplayTitle": "%s - %s - External" % (ext["title"], ext["codec"].upper()), "IsDefault": False,
                        "IsForced": False, "IsHearingImpaired": False, "Type": "Subtitle", "Index": index,
                        "IsExternal": True, "IsTextSubtitleStream": True, "SupportsExternalStream": True,
                        "DeliveryMethod": "External", "IsExternalUrl": False,
                        "DeliveryUrl": "/Videos/%s/%s/Subtitles/%d/0/Stream.srt" % (iid, iid, index),
                        "Path": self.lib.path(item)[:-4] + ".fr.srt", "Level": 0})
        return streams

    @staticmethod
    def silo_source_id(iid):
        """Silo gives each version its own media-source id, 32 lowercase hex (jellycompat-api.md 477-493)."""
        return hashlib.md5(("ffh-silo-source:" + iid).encode()).hexdigest()

    def silo_resolve(self, path):
        """The silo profile: a media-source id where an item id belongs is the item that owns the file (contract 485-488)."""
        if not self.silo or not HEX32.search(path):
            return path
        n = len(self.lib.items)
        if self._src_map[0] != n:
            self._src_map = (n, {self.silo_source_id(i): i for i, v in self.lib.items.items() if v["kind"] in ("movie", "episode")})
        known = self._src_map[1]
        return HEX32.sub(lambda m: known.get(m.group(0), m.group(0)), path)

    def media_source(self, item, audio=None, subtitle=None):
        iid = item["Id"]
        sid = self.silo_source_id(iid) if self.silo else iid
        return {"Protocol": "File", "Id": sid, "Path": ("/silo/%s.mkv" % sid) if self.silo else self.lib.path(item),
                "Type": "Default", "Container": "mkv",
                "Size": self.media["size"], "Name": ("1080p H264" if self.silo else item["Name"]), "IsRemote": False, "ETag": library._tag(iid, "src")[:32],
                "RunTimeTicks": self.lib.runtime, "ReadAtNativeFramerate": False, "IgnoreDts": False,
                "IgnoreIndex": False, "GenPtsInput": False, "SupportsTranscoding": True, "SupportsDirectStream": True,
                "SupportsDirectPlay": True, "IsInfiniteStream": False, "UseMostCompatibleTranscodingProfile": False,
                "RequiresOpening": False, "RequiresClosing": False, "RequiresLooping": False, "SupportsProbing": True,
                "VideoType": "VideoFile", "MediaStreams": self.media_streams(item), "MediaAttachments": [],
                "Formats": [], "Bitrate": self.media["video"]["bitrate"] + sum(a["bitrate"] for a in self.media["audio"]),
                "RequiredHttpHeaders": {}, "TranscodingSubProtocol": "http", "HasSegments": True,
                "DefaultAudioStreamIndex": 1 if audio is None else audio,
                "DefaultSubtitleStreamIndex": -1 if subtitle is None else subtitle}

    def trickplay(self, item):
        t = self.media.get("trickplay") or {}
        if not t.get("ok"):
            return None
        return {item["Id"]: {str(t["width"]): {"Width": t["width"], "Height": t["height"], "TileWidth": t["tile"],
                                               "TileHeight": t["tile"], "ThumbnailCount": t["thumbnails"],
                                               "Interval": t["interval_ms"], "Bandwidth": 2_000_000}}}

    def detail(self, item):
        d = self.lib.dto(item, detail=True)
        if item["kind"] in ("movie", "episode"):
            source = self.media_source(item)
            if self.silo:
                d["Path"] = source["Path"]
            d["MediaSources"] = [source]
            d["MediaStreams"] = source["MediaStreams"]
            tp = self.trickplay(item)
            if tp:
                d["Trickplay"] = tp
        return d

    def photo(self, item, kind):
        """FAKESERVER_PHOTO_DIR=<folder of .jpg>: photographic art (the JPEG as it is, one per item) for Primary, Backdrop and Thumb, so
        the UI can be judged on real pictures (faces, scenes) instead of the generated colour blocks. None when unset."""
        folder = os.environ.get("FAKESERVER_PHOTO_DIR")
        if imagegen.ART:   # Nixie 1.4.0: the flat art (FAKESERVER_ART) wins
            return None
        # UXCAP (the library and collections review's captures): FAKESERVER_PHOTO_KINDS limits the photos to some image types (e.g. Backdrop,Thumb)
        kinds = [k.strip() for k in os.environ.get("FAKESERVER_PHOTO_KINDS", "Primary,Backdrop,Thumb").split(",") if k.strip()]
        if not folder or kind not in ("Primary", "Backdrop", "Thumb") or kind not in kinds:
            return None
        files = sorted(f for f in os.listdir(folder) if f.lower().endswith((".jpg", ".jpeg")))
        if not files:
            return None
        pick = files[int(hashlib.md5(item["Id"].encode()).hexdigest(), 16) % len(files)]
        with open(os.path.join(folder, pick), "rb") as f:
            return f.read()

    def image(self, item, kind, index, query):
        def num(key):
            v = query.get(key)
            try:
                return int(float(v[0])) if v else None
            except ValueError:
                return None
        bw, bh = BASE_SIZES.get((item["kind"], kind)) or BASE_SIZES.get((None, kind)) or (1000, 1500)
        scale = 1.0
        fw, fh = num("fillwidth"), num("fillheight")
        mw, mh = num("maxwidth") or num("width"), num("maxheight") or num("height")
        if fw or fh:
            scale = max((fw or 0) / bw, (fh or 0) / bh)
        elif mw or mh:
            scale = min((mw or bw) / bw, (mh or bh) / bh)
        scale = min(1.0, scale) if scale > 0 else 1.0
        w, h = max(1, round(bw * scale)), max(1, round(bh * scale))
        key = (item["Id"], kind, index, w, h, imagegen.ART)
        with self.lock:
            data = self.image_cache.get(key)
            if data is not None:
                self.image_cache.move_to_end(key)
                return data
        title, sub = item["Name"], ""
        if item["kind"] in ("movie", "series"):
            sub = "%d - %s" % (item["year"], item["rating"])
        elif item["kind"] == "season":
            title, sub = self.lib.items[item["series"]]["Name"], item["Name"]
        elif item["kind"] == "episode":
            sub = "S%02dE%02d - %s" % (item["parent_index"], item["index"], self.lib.items[item["series"]]["Name"])
        elif item["kind"] == "view":
            sub = "Library"
        elif item["kind"] == "boxset":   # UXCAP
            sub = "Collection"
        if kind == "Chapter":
            sub = "Chapter %d" % ((index or 0) + 1)
        elif kind in ("Backdrop", "Thumb", "Banner", "Art"):
            sub = kind.upper()
        if imagegen.ART == "detail" and kind != "Logo":   # the overlap hunt's art: a checker whose hue is the picture's kind
            hue = "Backdrop" if kind in ("Backdrop", "Art", "Banner") else "Chapter" if kind == "Chapter" else \
                "Still" if kind == "Thumb" or item["kind"] in ("episode", "view") else "Primary"
            data = imagegen.render_detail(hue, item.get("tone") or imagegen.tone_of(item["Id"]), w, h)
        else:
            data = imagegen.render(item["Id"] + kind, title, sub, w, h, alpha=kind == "Logo")
        with self.lock:
            self.image_cache[key] = data
            while len(self.image_cache) > 600:
                self.image_cache.popitem(last=False)
        return data

    def subtitle_text(self, index, fmt):
        key = (index, fmt)
        if key in self._srt:
            return self._srt[key]
        m = self.media
        base = 1 + len(m["audio"])
        seconds = m["seconds"]
        if index == base + len(m["subtitles"]):
            with open(m["external_subtitle"]["path"], encoding="utf-8") as f:
                text = f.read()
        elif base <= index < base + len(m["subtitles"]):
            k = index - base
            text = media_mod.srt(media_mod.subtitle_cues(["[English]", "[Espanol]"][k] if k < 2 else "[Sub]", seconds,
                                                         every=4.0 if k == 0 else 5.0))
        else:
            return None
        if fmt == "vtt":
            text = "WEBVTT\n\n" + re.sub(r"(\d\d:\d\d:\d\d),(\d\d\d)", r"\1.\2", text)
        self._srt[key] = text
        return text

    def push_user_data(self, uid, items):
        if not items:
            return
        msg = {"MessageType": "UserDataChanged", "MessageId": uuid.uuid4().hex,
               "Data": {"UserId": uid, "UserDataList": [self.lib.user_data(i) for i in items]}}
        for ws in list(self.sockets):
            if ws.user_id == uid:
                ws.send_json(msg)

    def push_play(self, ids):
        """1.22: another device's "Play on" this client, as Jellyfin sends it over the client's socket (PlayNow, from the start).
        How many sockets took it."""
        msg = {"MessageType": "Play", "MessageId": uuid.uuid4().hex,
               "Data": {"ItemIds": list(ids), "PlayCommand": "PlayNow", "StartPositionTicks": 0}}
        sent = 0
        for ws in list(self.sockets):
            ws.send_json(msg)
            sent += 1
        return sent

    # ------------------------------------------------------------------ HTTP
    def _handler(self):
        outer = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"
            server_version = "Kestrel"
            sys_version = ""

            def log_message(self, *args):
                pass

            def setup(self):
                super().setup()
                self.connection.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)

            # every method goes through _dispatch
            def do_GET(self):
                self._dispatch("GET")

            def do_HEAD(self):
                self._dispatch("HEAD")

            def do_POST(self):
                self._dispatch("POST")

            def do_DELETE(self):
                self._dispatch("DELETE")

            def do_PUT(self):
                self._dispatch("PUT")

            def do_OPTIONS(self):
                self._dispatch("OPTIONS")

            def _dispatch(self, method):
                t0 = time.perf_counter()
                self.arrived = outer.arrive()   # 1.12.2
                parsed = urllib.parse.urlsplit(self.path)
                path = urllib.parse.unquote(parsed.path)
                raw_query = urllib.parse.parse_qs(parsed.query, keep_blank_values=True)
                self.q = {k.lower(): v for k, v in raw_query.items()}
                self.q_raw = raw_query   # Nixie 1.11 (S8): Silo's own API reads its query keys case-sensitively
                self.method = method
                self.status, self.sent, self.route, self.pattern, self.unhandled = 0, 0, None, None, False
                self.extra = None
                self.compat = None
                if outer.silo_native:   # Nixie 1.11 (S8): the zero-Jellyfin counter counts a request when it arrives (a held /socket too)
                    self.compat = silonative.count_compat(outer, self, path)
                self.body_bytes = b""
                if method in ("POST", "PUT", "DELETE"):
                    n = int(self.headers.get("Content-Length") or 0)
                    self.body_bytes = self.rfile.read(n) if n else b""
                # 1.5 qacheck: the forms Jellyfin 12 reads (strict), or every form (legacy): auth_token
                token, self.auth_form, self.client = auth_token(self.headers, self.q, outer.auth)
                self.token_given = bool(token)
                self.uid = outer.tokens.get(token) if token else None
                delay = 0.0
                fault = None
                if not path.lower().startswith("/__harness/"):
                    rule = outer.delay_for(path, urllib.parse.unquote(parsed.query))
                    if rule == "hang":
                        delay = -1.0
                    elif isinstance(rule, str):
                        fault = rule        # status:NNN or empty (rule_value)
                    else:
                        delay = max(0.0, float(rule) + (random.uniform(-outer.jitter, outer.jitter) if outer.jitter else 0))
                try:
                    if delay < 0:
                        self.route = "hang"
                        time.sleep(3600)
                        return
                    if delay:
                        time.sleep(delay / 1000.0)
                    if fault:
                        self._fault(fault, path)
                        return
                    self._route(method, path)
                except (ConnectionError, OSError):
                    self.close_connection = True
                except Exception as ex:  # a bug here must not take the server down
                    if not self.status:
                        self._json(500, {"error": type(ex).__name__})
                    print("fakeserver: %s %s failed: %r" % (method, path, ex), file=sys.stderr)
                finally:
                    entry = {"t": round(time.time(), 4), "n": self.arrived, "method": method, "path": path, "query": self._redacted(),
                             "status": self.status, "bytes": self.sent, "ms": round((time.perf_counter() - t0) * 1000, 1),
                             "delay_ms": round(delay, 1), "client": self.client, "ua": self.headers.get("User-Agent") or "",
                             "auth": self.uid is not None, "route": self.route, "auth_form": self.auth_form}
                    if self.unhandled:
                        entry["unhandled"] = True
                        entry["pattern"] = re.sub(r"[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}",
                                                  "{id}", path)
                    if self.extra:
                        entry["report"] = self.extra
                    if outer.silo_native:   # Nixie 1.11 (S8): the counted request's kind and a native one's acting profile
                        silonative.annotate(outer, self, path, entry)
                    outer.record(entry)

            def _redacted(self):
                return {k: (["<redacted>"] if k.lower() in SECRET_KEYS else v) for k, v in self.q.items()}

            # ---------------- responses
            def _send(self, code, body=b"", ctype=None, headers=None):
                # Nixie 1.16 (optimization): FAKESERVER_TINY_IMAGES=1 answers every picture with a 1 x 1 PNG, to tell what the pictures
                # cost in memory from what the rest of a page costs (docs/OPTIMIZATION.md 3d)
                if ctype in ("image/png", "image/jpeg") and os.environ.get("FAKESERVER_TINY_IMAGES") == "1" and code == 200 and body:
                    body, ctype = TINY_PNG, "image/png"
                self.status = code
                self.send_response(code)
                if ctype:
                    self.send_header("Content-Type", ctype)
                for k, v in (headers or {}).items():
                    self.send_header(k, v)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                if self.method != "HEAD" and body:
                    self.wfile.write(body)
                self.sent = len(body)

            def _json(self, code, obj):
                if obj is None:
                    return self._send(code)
                return self._send(code, json.dumps(obj).encode("utf-8"), "application/json; charset=utf-8")

            def _fault(self, fault, path):
                """A rule's injected answer: status:NNN (that status, at once) or empty (200, no items: an empty
                library; /Items/Latest answers a list, everything else an item page)."""
                self.route = "fault:" + fault
                if fault == "empty":
                    empty = [] if path.lower().rstrip("/").endswith("/latest") else \
                        {"Items": [], "TotalRecordCount": 0, "StartIndex": 0}
                    return self._json(200, empty)
                code, *opts = fault.split(":", 1)[1].split(";")
                if not opts:
                    return self._json(int(code), {"error": "injected by the harness"})
                # 1.9.1 (silo): status:NNN;retry-after=N;count=M: the listener's error envelope with Retry-After (and, on a 429,
                # the X-RateLimit-* headers), as jellycompat-api.md 1006-1008
                after = next((o.split("=")[1] for o in opts if o.startswith("retry-after=")), None)
                return self._error(int(code), after, "injected by the harness")

            def _error(self, code, retry_after=None, message="", name=None):
                """The Silo listener's error envelope {"Error", "Message"}; Retry-After when given; a 429 carries X-RateLimit-*."""
                name = name or {400: "BadRequest", 401: "Unauthorized", 403: "Forbidden", 404: "NotFound", 409: "Conflict",
                                413: "PayloadTooLarge", 429: "TooManyRequests", 503: "ServiceUnavailable"}.get(code, "Error")
                headers = {}
                if retry_after is not None:
                    headers["Retry-After"] = str(retry_after)
                if code == 429:
                    headers.update({"X-RateLimit-Limit": "120", "X-RateLimit-Remaining": "0",
                                    "X-RateLimit-Reset": str(int(retry_after or 1))})
                return self._send(code, json.dumps({"Error": name, "Message": message}).encode("utf-8"),
                                  "application/json; charset=utf-8", headers)

            def _body(self):
                try:
                    return json.loads(self.body_bytes) if self.body_bytes else {}
                except ValueError:
                    return {}

            def _one(self, key, default=None):
                v = self.q.get(key.lower())
                return v[0] if v else default

            def _need_auth(self):
                if self.uid is None:
                    self._json(401, None)
                    return False
                return True

            # ---------------- routing
            def _route(self, method, path):
                if silonative.is_native(outer, self.headers) and not path.lower().startswith("/__harness/"):
                    return silonative.handle(outer, self, method, path)   # 1.9.1 (silo 2a): Silo's own address
                if outer.silo and not path.lower().startswith("/__harness/"):
                    path = outer.silo_resolve(path)
                p = path.rstrip("/") or "/"
                low = p.lower()
                ID = r"([0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})"
                U = r"(?:/users/" + ID + r")?"

                def match(rx):
                    return re.fullmatch(rx, low)

                # harness control (the server listens on 127.0.0.1 only)
                if low.startswith("/__harness/"):
                    self.route = "harness"
                    return self._harness(method, low)
                # public
                if low == "/system/info/public":
                    self.route = "public-info"
                    return self._json(200, {"LocalAddress": outer.url, "ServerName": "Harness Jellyfin (fake)",
                                            "Version": outer.version, "ProductName": "Jellyfin Server",
                                            "OperatingSystem": "", "Id": outer.server_id,
                                            "StartupWizardCompleted": True})
                if low == "/system/ping":
                    self.route = "ping"
                    return self._send(200, b'"Jellyfin Server"', "application/json")
                if low == "/users/authenticatebyname" and method == "POST":
                    self.route = "authenticate"
                    return self._authenticate()
                if low == "/users/public":
                    self.route = "users-public"
                    return self._json(200, [])
                if low == "/quickconnect/enabled":
                    self.route = "quickconnect"
                    return self._json(200, True)
                if low == "/quickconnect/initiate" and method in ("POST", "GET"):
                    self.route = "quickconnect"
                    return self._quick_initiate()
                if low == "/quickconnect/connect":
                    self.route = "quickconnect"
                    entry = outer.quick_get(self._one("secret") or "")
                    return self._json(200, self._quick_dto(entry)) if entry else self._json(404, None)
                if low == "/users/authenticatewithquickconnect" and method == "POST":
                    self.route = "authenticate"
                    with outer.lock:
                        entry = outer.quick_get(str(self._body().get("Secret") or ""))
                        if entry and entry["user"] and not outer.silo:
                            del outer.quick[entry["secret"]]   # one sign-in per approved code
                    if outer.silo:
                        # jellycompat-api.md 898: the same secret again gives the same session; one not approved is 404
                        if not entry or not entry["user"]:
                            return self._error(404, None, "No approved Quick Connect request.")
                        if "session" not in entry:
                            entry["session"] = self._session(entry["user"])
                        return self._json(200, entry["session"])
                    if not entry or not entry["user"]:
                        return self._send(401, b"Error processing request.", "text/plain")
                    return self._signed_in(entry["user"])
                if low == "/quickconnect/authorize" and method == "POST":
                    # a signed-in user approves the code another device shows (Nixie: Settings > Other devices >
                    # Quick Connect), as jellyfin does: true, or 404 for a code that is not waiting
                    self.route = "quickconnect"
                    if not self._need_auth():
                        return
                    code = self._one("code") or ""
                    if outer.silo:
                        # jellycompat-api.md 896: an API key is refused, an unknown code is 404, one already approved 409,
                        # a spent budget 429 with Retry-After (userId of another user: 403, above)
                        if self.auth_form == "apikey":
                            return self._error(401, None, "An API key can't approve a Quick Connect request.")
                        asked = self._one("userId")
                        if asked and library.norm_id(asked) != library.norm_id(self.uid):
                            return self._error(403, None, "Only your own account can approve a request.")
                        budget = outer.silo.get("authorize_budget") or 0
                        with outer.lock:
                            entry = next((e for e in outer.quick.values() if e["code"] == code), None)
                            if budget and outer.silo_authorized >= budget:
                                return self._error(429, 60, "Too many Quick Connect approvals.")
                            if entry and entry["user"]:
                                return self._error(409, None, "That code is already approved.")
                            if entry:
                                entry["user"] = self.uid
                                outer.silo_authorized += 1
                        return self._json(200, True) if entry else self._error(404, None, "No such code.")
                    with outer.lock:
                        entry = next((e for e in outer.quick.values() if e["code"] == code), None)
                        if entry:
                            entry["user"] = self.uid
                    return self._json(200, True) if entry else self._json(404, None)
                if low.startswith("/quickconnect/"):
                    self.route = "quickconnect"
                    return self._json(401, None)
                if low == "/branding/configuration" or low == "/system/configuration/branding":
                    self.route = "branding"
                    return self._json(200, {"LoginDisclaimer": "", "CustomCss": "", "SplashscreenEnabled": True})
                if low in ("/branding/css", "/branding/css.css"):
                    self.route = "branding"
                    return self._send(200, b"", "text/css")
                if low == "/branding/splashscreen":
                    self.route = "image"
                    data = imagegen.render("splash", "Harness Jellyfin", "fake server - test data", 1920, 1080)
                    return self._send(200, data, "image/png")
                # 1.5 qacheck: what needs a token is what Jellyfin asks one for (10.11.11 and 12.4.0, measured
                # 2026-11-20, tools\qa-servers\live-auth.ps1): images, a static stream and a subtitle file answer
                # without one; trickplay (401) and the socket (403) refuse it. The token, when given, is read in the
                # mode's forms (auth_token). A fake stricter than the server would hide nothing and break runs.
                mm = match(r"/items/" + ID + r"/images/([a-z]+)(?:/(\d+))?")
                if mm and method in ("GET", "HEAD"):
                    self.route = "image"
                    item = outer.lib.get(mm.group(1))
                    if not item:
                        return self._json(404, None)
                    kind = mm.group(2).capitalize()
                    # 1.22: pictures that don't come (/__harness/pictures): a server too busy, and titles whose file is gone
                    if outer.pictures_fail:
                        return self._json(503, None)
                    if outer.pictures_missing and outer.pictures_missing.search(item.get("Name") or ""):
                        return self._json(404, None)
                    if kind in (item.get("omit") or ()):   # the overlap hunt: a picture the item doesn't have is a 404, as Jellyfin's
                        return self._json(404, None)
                    # repo polish (showcase): a showcase item's own file, or 404: never a generated picture
                    if "art" in item:
                        path = showcase_mod.art_file(item, kind)
                        if not path:
                            return self._json(404, None)
                        with open(path, "rb") as f:
                            data = f.read()
                        return self._send(200, data, showcase_mod.content_type(path),
                                          {"Cache-Control": "public, max-age=31536000", "ETag": '"%s"' % library._tag(item["Id"], kind)})
                    photo = outer.photo(item, kind)
                    data = photo or outer.image(item, kind, int(mm.group(3)) if mm.group(3) else None, self.q)
                    return self._send(200, data, "image/jpeg" if photo else "image/png", {"Cache-Control": "public, max-age=31536000",
                                                               "ETag": '"%s"' % library._tag(item["Id"], kind)})
                mm = match(r"/videos/" + ID + r"/(?:stream|stream\.[a-z0-9]+)") or match(r"/items/" + ID + r"/download")
                if mm and method in ("GET", "HEAD"):
                    self.route = "stream"
                    return self._file(outer.media["path"], "video/x-matroska")
                mm = match(r"/videos/" + ID + r"/" + ID + r"/subtitles/(\d+)(?:/\d+)?/stream\.([a-z]+)")
                if mm:
                    self.route = "subtitles"
                    text = outer.subtitle_text(int(mm.group(3)), mm.group(4))
                    if text is None:
                        return self._json(404, None)
                    return self._send(200, text.encode("utf-8"), "text/vtt" if mm.group(4) == "vtt" else "application/x-subrip")
                # 1.21 (the player's Subtitle tools): the server's subtitle search, worst match first, so the order shown is Nixie's
                mm = match(r"/items/" + ID + r"/remotesearch/subtitles/([a-z]{3})")
                if mm and method == "GET":
                    self.route = "subtitle-search"
                    if not self._need_auth():
                        return
                    lang = mm.group(2)
                    return self._json(200, [
                        {"Id": "fake_machine", "Name": "Machine translated", "ProviderName": "Open Subtitles", "Format": "srt",
                         "ThreeLetterISOLanguageName": lang, "DownloadCount": 90210, "AiTranslated": True},
                        {"Id": "fake_plain", "Name": "Another release 25 fps", "ProviderName": "Open Subtitles", "Format": "srt",
                         "ThreeLetterISOLanguageName": lang, "DownloadCount": 1200, "FrameRate": 25.0},
                        {"Id": "fake_hash", "Name": "Made for this file", "ProviderName": "Open Subtitles", "Format": "srt",
                         "ThreeLetterISOLanguageName": lang, "DownloadCount": 12, "IsHashMatch": True}])
                mm = match(r"/videos/" + ID + r"/trickplay/(\d+)/(\d+)\.jpg")
                if mm:
                    self.route = "trickplay"
                    if not self._need_auth():
                        return
                    t = outer.media.get("trickplay") or {}
                    sheet = os.path.join(t.get("dir", ""), "%s.jpg" % mm.group(3))
                    if str(t.get("width")) != mm.group(2) or not os.path.exists(sheet):
                        return self._json(404, None)
                    with open(sheet, "rb") as f:
                        return self._send(200, f.read(), "image/jpeg")
                if low == "/socket":
                    self.route = "websocket"
                    return self._websocket()

                # everything else needs a token
                if not self._need_auth():
                    self.route = "unauthorized"
                    return
                if outer.silo:
                    if any(low == r.rstrip("/") or low.startswith(r if r.endswith("/") else r + "/") for r in SILO_REFUSED) \
                            and low != "/syncplay/list":
                        self.route = "silo-refused"
                        return self._error(404, None, "Not served by this server.")
                    if re.fullmatch(r"/sessions/[0-9a-f]{32}/(?:playing(?:/.*)?|message|command(?:/.*)?)", low):
                        self.route = "silo-refused"
                        return self._error(404, None, "Remote control is not available.")
                    if any(low.startswith(SILO_ROUTES[k]) for k in outer.silo.get("refuse") or [] if k in SILO_ROUTES):
                        self.route = "silo-refused"
                        return self._error(404, None, "Not served by this server.")
                if admin.route(self, outer, method, p, low):   # Nixie 1.2.0: admin.py (logged to <out>/admin.jsonl)
                    return
                # 1.6.1 (the 1.6 review): another user's userId is refused (403), as Jellyfin refuses it to a user who is
                # not an administrator. Nixie asks only for its own user's items: a request naming another user (a stale
                # user after a switch) is a bug the fake must not hide. The admin pages (admin.py, above) keep theirs.
                asked = self._one("userId")
                if asked and library.norm_id(asked) != library.norm_id(self.uid):
                    self.route = "another-user"
                    return self._send(403, b"Forbidden", "text/plain")
                lib = outer.lib
                if low == "/system/info":
                    self.route = "system-info"
                    return self._json(200, {"ServerName": "Harness Jellyfin (fake)", "Version": outer.version,
                                            "Id": outer.server_id, "OperatingSystem": "Windows", "HasPendingRestart": False,
                                            "IsShuttingDown": False, "SupportsLibraryMonitor": True,
                                            "WebSocketPortNumber": outer.port, "CanSelfRestart": False,
                                            "CanLaunchWebBrowser": False, "HasUpdateAvailable": False,
                                            "TranscodingTempPath": "", "LogPath": "", "InternalMetadataPath": "",
                                            "CachePath": "", "ProgramDataPath": "", "ItemsByNamePath": "",
                                            "WebPath": "", "EncoderLocation": "System", "SystemArchitecture": "X64",
                                            "LocalAddress": outer.url, "StartupWizardCompleted": True,
                                            "ProductName": "Jellyfin Server", "CompletedInstallations": [],
                                            **({"CastReceiverApplications": []} if outer.silo else {})})
                if low == "/system/endpoint":
                    self.route = "endpoint"
                    return self._json(200, {"IsLocal": True, "IsInNetwork": True})
                if low == "/system/info/storage":
                    self.route = "storage"
                    return self._json(200, {"ProgramDataFolder": {"Path": "", "FreeSpace": 0, "UsedSpace": 0},
                                            "Libraries": []})
                if low == "/system/configuration":
                    self.route = "configuration"
                    if method == "POST":
                        return self._send(204)
                    return self._json(200, {"EnableMetrics": False, "ServerName": "Harness Jellyfin (fake)",
                                            "UICulture": "en-US", "MinResumePct": int(outer.lib.min_resume_pct) or 5, "MaxResumePct": 90,
                                            "MinResumeDurationSeconds": 300, "LibraryMonitorDelay": 60,
                                            "EnableFolderView": False, "IsStartupWizardCompleted": True,
                                            "TrickplayOptions": {"Interval": 10000, "WidthResolutions": [320],
                                                                 "TileWidth": 10, "TileHeight": 10}})
                if match(r"/system/configuration/[a-z]+"):
                    self.route = "configuration"
                    return self._send(204) if method == "POST" else self._json(200, {})
                if low == "/system/activitylog/entries":
                    self.route = "activity"
                    return self._json(200, {"Items": [], "TotalRecordCount": 0, "StartIndex": 0})
                if low == "/playback/bitratetest":
                    self.route = "bitrate-test"
                    return self._send(200, b"\0" * min(int(self._one("size", "500000")), 10_000_000),
                                      "application/octet-stream")
                if low == "/getutctime":
                    self.route = "utc"
                    now = datetime.datetime.now(datetime.timezone.utc).isoformat()
                    return self._json(200, {"RequestReceptionTime": now, "ResponseTransmissionTime": now})
                if low == "/users/me":
                    self.route = "users-me"
                    return self._json(200, outer.user_dto(self.uid))
                if low == "/users":
                    self.route = "users"
                    return self._json(200, [outer.user_dto(u) for u in outer.users])
                # Nixie 1.14.5 (KNOWN-ISSUES 1.12.5 item 5): a user's Playback settings saved, as Jellyfin 10.9 and later take them
                # (POST /Users/Configuration?userId=, the older /Users/{id}/Configuration too): kept, and in the user's dto after;
                # 404 before, so no check could turn autoplay off on Jellyfin
                mm = match(r"/users/" + ID + r"/configuration")
                if (low == "/users/configuration" or mm) and method == "POST":
                    self.route = "user-configuration"
                    uid = library.norm_id(mm.group(1)) if mm else library.norm_id(self._one("userid") or self.uid or "")
                    try:
                        body = json.loads(self.body_bytes.decode("utf-8") or "{}")
                    except (ValueError, UnicodeDecodeError):
                        return self._json(400, None)
                    if uid not in outer.users or not isinstance(body, dict):
                        return self._json(404 if uid not in outer.users else 400, None)
                    with outer.lock:
                        outer.user_config.setdefault(uid, {}).update(body)
                    return self._send(204)
                mm = match(r"/users/" + ID)
                if mm and method == "GET":
                    self.route = "user"
                    uid = library.norm_id(mm.group(1))
                    return self._json(200, outer.user_dto(uid)) if uid in outer.users else self._json(404, None)
                if low in ("/userviews", "/library/mediafolders") or match(r"/users/" + ID + r"/views"):
                    self.route = "views"
                    return self._json(200, lib.query({}))
                if low == "/library/virtualfolders" and method == "GET":
                    self.route = "virtual-folders"
                    return self._json(200, [{"Name": lib.items[v]["Name"], "Locations": ["/media/" + lib.items[v]["Name"].lower()],
                                             "CollectionType": lib.items[v]["collection"], "ItemId": v,
                                             "LibraryOptions": {}, "RefreshStatus": "Idle"} for v in lib.views])
                if low == "/useritems/resume" or match(r"/users/" + ID + r"/items/resume"):
                    self.route = "resume"
                    return self._json(200, lib.resume(int(self._one("limit", "12")), parent=self._one("parentid"),
                                                      start=int(self._one("startindex", "0"))))   # 1.13 (F5): See all's pages
                if low == "/items/latest" or match(r"/users/" + ID + r"/items/latest"):
                    self.route = "latest"
                    fields = {f.strip().lower() for v in self.q.get("fields", []) for f in v.split(",")}
                    return self._json(200, lib.latest(self._one("parentid"), int(self._one("limit", "16")), fields))
                if low in ("/items/filters", "/items/filters2"):
                    self.route = "filters"
                    f = lib.filters(self._one("parentid"))
                    if low.endswith("2"):
                        f = {"Genres": [{"Name": g, "Id": library._id("genre", g)} for g in f["Genres"]],
                             "Tags": f["Tags"]}
                    return self._json(200, f)
                if low == "/items" or match(r"/users/" + ID + r"/items"):
                    self.route = "items"
                    # 1.5 season: only the image types asked for (Library.keep_image_types)
                    try:
                        found = lib.query(self.q, outer.silo)
                    except library.Refused as ex:
                        return self._error(ex.status, None, "Query option not supported.")
                    for d in (found.get("Items") or []) if isinstance(found, dict) else []:
                        library.Library.keep_image_types(d, self.q)
                        if outer.silo and "Tags" in d:
                            d["Tags"] = []   # tag facets are outside Silo's subset: an empty array on lists
                    return self._json(200, found)
                # 1.5 search: the other search shapes (library.py hints/persons, search.py); an empty hints term is a 400
                if low == "/search/hints":
                    self.route = "search-hints"
                    found = lib.hints(self.q)
                    if found is None:
                        return self._send(400, b"Value cannot be null. (Parameter 'SearchTerm')", "text/plain")
                    return self._json(200, found)
                if low == "/persons":
                    self.route = "persons"
                    return self._json(200, lib.persons(self.q, (outer.silo or {}).get("cap")))
                if low == "/shows/nextup":
                    self.route = "nextup"
                    return self._json(200, lib.next_up(int(self._one("limit", "24")), self._one("seriesid"),
                                                       rewatching=str(self._one("enablerewatching", "")).lower() == "true",
                                                       start=int(self._one("startindex", "0"))))   # 1.13 (F5): See all's pages
                if low == "/shows/upcoming":   # Nixie 1.21 (calendar)
                    self.route = "upcoming"
                    return self._json(200, lib.upcoming(lib.int_of(self._one("limit"), 100)))
                mm = match(r"/shows/" + ID + r"/seasons")
                if mm:
                    self.route = "seasons"
                    return self._json(200, lib.seasons(mm.group(1)))
                mm = match(r"/shows/" + ID + r"/episodes")
                if mm:
                    self.route = "episodes"
                    page = lib.episodes(mm.group(1), self._one("seasonid"), int(self._one("startindex", "0")),
                                        lib.int_of(self._one("limit"), None), (outer.silo or {}).get("cap"))
                    # 1.10 (silo, B3): Fields=MediaSources gives each episode its versions (their ids, paths and lengths)
                    if "mediasources" in {f.lower() for v in self.q.get("fields", []) for f in v.split(",")}:
                        for d in page.get("Items", []):
                            ep = lib.get(d["Id"])
                            if ep:
                                d["MediaSources"] = [outer.media_source(ep)]
                                d["Path"] = d["MediaSources"][0]["Path"]
                    return self._json(200, page)
                mm = match(r"/(?:items|movies|shows)/" + ID + r"/similar")
                if mm:
                    self.route = "similar"
                    limit = int(self._one("limit", "12"))
                    return self._json(200, lib.similar(mm.group(1), min(limit, outer.silo["cap"]) if outer.silo else limit))
                mm = match(r"/mediasegments/" + ID)
                if mm:
                    self.route = "segments"
                    item = lib.get(mm.group(1))
                    segs = lib.segments(item) if item else []
                    if outer.silo_native and item:   # 1.10 (silo, B3): Silo's layer serves its own markers (seen on the QA server)
                        segs = silonative.layer_segments(outer, item)
                    if os.environ.get("FAKESERVER_NO_SEGMENTS"):
                        segs = []      # a server without Intro Skipper: Skip intro then comes from the file's chapters
                    types = {t.lower() for v in self.q.get("includesegmenttypes", []) for t in v.split(",") if t}
                    if types:
                        segs = [s for s in segs if s["Type"].lower() in types]
                    return self._json(200, {"Items": segs, "TotalRecordCount": len(segs), "StartIndex": 0})
                mm = match(r"/items/" + ID + r"/playbackinfo")
                if mm:
                    self.route = "playbackinfo"
                    return self._playback_info(mm.group(1))
                mm = match(r"/items/" + ID + r"/images")
                if mm:
                    self.route = "image-list"
                    item = lib.get(mm.group(1))
                    if not item:
                        return self._json(404, None)
                    tags = lib.image_tags(item)
                    infos = [{"ImageType": k, "ImageTag": v, "Height": BASE_SIZES.get((item["kind"], k), BASE_SIZES[(None, k)])[1],
                              "Width": BASE_SIZES.get((item["kind"], k), BASE_SIZES[(None, k)])[0]} for k, v in tags.items()]
                    return self._json(200, infos)
                mm = match(r"/items/" + ID + r"/ancestors")
                if mm:
                    self.route = "ancestors"
                    item = lib.get(mm.group(1))
                    chain, cur = [], item
                    while cur and cur.get("parent"):
                        cur = lib.items.get(cur["parent"])
                        if cur:
                            chain.append(lib.dto(cur))
                    return self._json(200, chain)
                # Nixie 1.4.0: the collections an item is in (Jellyfin 10.11), and a playlist's items in its own order
                mm = match(r"/items/" + ID + r"/collections")
                if mm:
                    self.route = "item-collections"
                    found = [lib.dto(c) for c in lib.collections_of(library.norm_id(mm.group(1)))]
                    return self._json(200, {"Items": found, "TotalRecordCount": len(found), "StartIndex": 0})
                mm = match(r"/playlists/" + ID + r"/items")
                if mm:
                    self.route = "playlist-items"
                    found = [lib.dto(lib.items[c]) for c in lib.children.get(library.norm_id(mm.group(1)), [])]
                    return self._json(200, {"Items": found, "TotalRecordCount": len(found), "StartIndex": 0})
                mm = match(U + r"/items/" + ID + r"/(intros)") or match(U + r"/items/" + ID + r"/(specialfeatures|localtrailers|externalidinfos)")
                if mm:
                    self.route = "extras"
                    return self._json(200, {"Items": [], "TotalRecordCount": 0, "StartIndex": 0}
                                      if mm.group(3) == "intros" else [])
                mm = match(r"/items/" + ID + r"/thememedia")
                if mm:
                    self.route = "extras"
                    empty = {"Items": [], "TotalRecordCount": 0, "StartIndex": 0, "OwnerId": mm.group(1)}
                    return self._json(200, {"ThemeVideosResult": empty, "ThemeSongsResult": empty,
                                            "SoundtrackSongsResult": empty})
                mm = match(r"/items/" + ID) or match(r"/users/" + ID + r"/items/" + ID)
                if mm:
                    item_id = mm.group(mm.lastindex)
                    item = lib.get(item_id)
                    if method == "POST":
                        self.route = "item-update"
                        return self._send(204)
                    self.route = "item"
                    return self._json(200, outer.detail(item)) if item else self._json(404, None)
                mm = match(r"/items/" + ID + r"/refresh")
                if mm:
                    self.route = "item-update"
                    return self._send(204)
                mm = match(r"(?:/userfavoriteitems|/users/" + ID + r"/favoriteitems)/" + ID)
                if mm:
                    self.route = "favorite"
                    item = lib.set_favorite(mm.group(mm.lastindex), method == "POST")
                    if not item:
                        return self._json(404, None)
                    outer.push_user_data(self.uid, [item])
                    return self._json(200, lib.user_data(item))
                mm = match(r"(?:/userplayeditems|/users/" + ID + r"/playeditems)/" + ID)
                if mm:
                    self.route = "played"
                    item = lib.set_played(mm.group(mm.lastindex), method == "POST")
                    if not item:
                        return self._json(404, None)
                    outer.push_user_data(self.uid, [item])
                    return self._json(200, lib.user_data(item))
                mm = match(r"(?:/useritems|/users/" + ID + r"/items)/" + ID + r"/userdata")
                if mm:
                    self.route = "user-data"
                    item = lib.get(mm.group(mm.lastindex))
                    if not item:
                        return self._json(404, None)
                    if method == "POST":
                        body = self._body()
                        if outer.silo and body.get("Rating") is not None:   # jellycompat-api.md 102-103
                            return self._error(400, None, "Rating is not supported.")
                        if "Played" in body and body["Played"] is not None:
                            item = lib.set_played(item["Id"], bool(body["Played"])) or item
                        if "IsFavorite" in body and body["IsFavorite"] is not None:
                            item = lib.set_favorite(item["Id"], bool(body["IsFavorite"])) or item
                        if "PlaybackPositionTicks" in body and body["PlaybackPositionTicks"] is not None:
                            item = lib.set_position(item["Id"], body["PlaybackPositionTicks"]) or item
                        outer.push_user_data(self.uid, [item])
                    return self._json(200, lib.user_data(item))
                # 1.6 collections: "Save as playlist": POST /Playlists (any signed-in user may), the ids in the body (or the
                # query, as older clients send them); the playlist is the user's own, in the order sent
                if low == "/playlists" and method == "POST":
                    self.route = "playlist-create"
                    if outer.refuse_playlists:
                        return self._json(outer.refuse_playlists, None)
                    body = self._body()
                    ids = body.get("Ids") or [x for v in self.q.get("ids", []) for x in v.split(",") if x]
                    # an empty name is made too, as 10.11.11 and 12.4.0 make it (live-save-playlist.ps1)
                    name = str(body.get("Name") or self._one("name", "") or "").strip()
                    # as 10.11.11 and 12.4.0: a playlist whose IsPublic is left out is public (every account sees it)
                    public = body.get("IsPublic", True) is not False
                    return self._json(200, {"Id": lib.create_playlist(name, [library.norm_id(i) for i in ids], public)})
                # 1.6 collections: GET /Playlists/{id}: who sees a playlist (Jellyfin 10.9+'s PlaylistDto)
                mm = match(r"/playlists/" + ID)
                if mm and method == "GET":
                    self.route = "playlist"
                    item = lib.items.get(library.norm_id(mm.group(1)))
                    if not item or not item.get("playlist"):
                        return self._json(404, None)
                    return self._json(200, {"OpenAccess": bool(item.get("public", False)), "Shares": [],
                                            "ItemIds": list(lib.children.get(item["Id"], []))})
                if low.startswith("/user_usage_stats/"):
                    # the Playback Reporting plugin's API: a server without the plugin answers 404, as this one does
                    self.route = "plugin-absent"
                    return self._json(404, None)
                if low.startswith("/sessions/playing"):
                    return self._report(low)
                if low in ("/sessions/capabilities/full", "/sessions/capabilities"):
                    self.route = "capabilities"
                    if outer.silo and len(self.body_bytes) > 256 * 1024:   # jellycompat-api.md 588-605
                        return self._error(413, None, "The device profile is too large.")
                    return self._send(204)
                if low == "/sessions/logout":
                    self.route = "logout"
                    token = self._token_value()
                    with outer.lock:
                        outer.tokens.pop(token, None)
                        outer.token_device.pop(token, None)
                        ended = [ws for ws in outer.sockets if token and ws.token == token]
                    # Nixie 1.12.2 (sess): as Jellyfin, the ended session's socket closes (its WebSocketController goes with the
                    # session), so a client that keeps it dials again, and is refused (403): the owner's 1.12.0 log showed those dials
                    for ws in ended:
                        ws.close()
                    return self._send(204)
                if low == "/sessions":
                    self.route = "sessions"
                    return self._json(200, outer.other_sessions())   # 1.21: none unless the harness says so
                if low == "/videos/activeencodings":
                    self.route = "active-encodings"
                    return self._send(204)
                if match(r"/displaypreferences/[^/]+"):
                    self.route = "display-preferences"
                    if method == "POST":
                        return self._send(204)
                    return self._json(200, {"Id": p.rsplit("/", 1)[1], "SortBy": "SortName", "RememberIndexing": False,
                                            "PrimaryImageHeight": 250, "PrimaryImageWidth": 250, "CustomPrefs": {},
                                            "ScrollDirection": "Horizontal", "ShowBackdrop": True, "RememberSorting": False,
                                            "SortOrder": "Ascending", "ShowSidebar": False, "Client": self._one("client", "emby")})
                if low in ("/plugins", "/packages", "/scheduledtasks", "/syncplay/list", "/localization/cultures",
                           "/localization/countries", "/localization/parentalratings", "/localization/options",
                           "/livetv/channels", "/devices", "/auth/keys"):
                    self.route = "lists"
                    if low in ("/devices", "/auth/keys"):
                        return self._json(200, {"Items": [], "TotalRecordCount": 0, "StartIndex": 0})
                    return self._json(200, [])
                if low in ("/genres", "/studios", "/persons", "/musicgenres", "/artists"):
                    self.route = "names"
                    return self._json(200, {"Items": [], "TotalRecordCount": 0, "StartIndex": 0})
                if low == "/environment/directorycontents":
                    # the server's folders, for the dashboard's folder picker: /media/<library>/A..C; anything else none
                    self.route = "directory"
                    return self._json(200, directory_contents(self._one("path", "/"), [lib.items[v]["Name"] for v in lib.views]))
                self.route = "unhandled"
                self.unhandled = True
                return self._json(404, None)

            def _token_value(self):
                return auth_token(self.headers, self.q, outer.auth)[0]

            def _device_id(self):
                """1.5.1 fixes (BH-150-M2): the DeviceId of the request's Authorization header ("" without one)."""
                m = re.search(r'DeviceId="([^"]*)"', self.headers.get("Authorization") or "")
                return urllib.parse.unquote(m.group(1)) if m else ""

            # ---------------- handlers
            def _harness(self, method, low):
                if low == "/__harness/fixture":
                    return self._json(200, dict(outer.lib.showcase(), server=outer.url, username=outer.creds["username"],
                                                counts=outer.lib.counts()))
                # repo polish: the showcase library's credits and problems ({"on": false} when FAKESERVER_SHOWCASE is unset)
                if low == "/__harness/showcase":
                    return self._json(200, showcase_mod.report(outer.lib))
                # 1.5 search: {"mode": "stock" | "loose"}: how search matches from now on (search.py)
                if low == "/__harness/search" and method == "POST":
                    body = self._body()
                    if "mode" in body:
                        outer.lib.search = library.search_mod.Search(str(body["mode"]))
                    return self._json(200, {"mode": outer.lib.search.mode})
                if low == "/__harness/mark":
                    # 1.12.2: this request's own arrival number: every request after it has a larger "n" (drive.ps1's Get-Mark)
                    return self._json(200, {"n": self.arrived})
                if low == "/__harness/newest":
                    # Nixie 1.12.3: a library's newest titles by name, as the server orders Date added, newest first (?view=Archive&n=6),
                    # for the gate's kept-sort check: what the user should see first
                    view = (self.q.get("view") or [""])[0]
                    n = library.Library.int_of((self.q.get("n") or ["6"])[0], 6)
                    vid = next((v for v in outer.lib.views if outer.lib.items[v]["Name"] == view), None)
                    if vid is None:
                        return self._json(404, {"error": "no library named %r" % view})
                    pool = [i for i in outer.lib.descendants(vid) if i["kind"] in ("movie", "series")]
                    pool = outer.lib.sort(pool, ["DateCreated", "SortName"], "Descending,Ascending")
                    return self._json(200, {"names": [i["Name"] for i in pool[:max(0, n)]]})
                if low == "/__harness/summary":
                    outer.write_summary()
                    return self._json(200, outer.summary())
                if low == "/__harness/latency" and method == "POST":
                    body = self._body()
                    if "default" in body:
                        outer.latency = float(body["default"])
                    if "rules" in body:
                        outer.rules = [(re.compile(r, re.I), rule_value(ms)) for r, ms in body["rules"]]
                    if "jitter" in body:
                        outer.jitter = float(body["jitter"])
                    return self._json(200, outer.summary()["latency"])
                if low == "/__harness/pictures" and method == "POST":
                    # 1.22: {"fail": true}: every picture answers 503 until {"fail": false}; {"missing": "regex"}: those titles' always 404
                    body = self._body()
                    if "fail" in body:
                        outer.pictures_fail = bool(body["fail"])
                    if "missing" in body:
                        outer.pictures_missing = re.compile(body["missing"], re.I) if body["missing"] else None
                    return self._json(200, {"fail": outer.pictures_fail, "missing": outer.pictures_missing.pattern if outer.pictures_missing else ""})
                if low == "/__harness/streams" and method == "POST":
                    # {"encode_subtitle": true}: the last embedded subtitle is burnt in by the server ("Encode"), so a
                    # client that picks it renegotiates the stream (with a PlaybackInfo rule: a track change that fails)
                    body = self._body()
                    if "encode_subtitle" in body:
                        outer.encode_subtitle = bool(body["encode_subtitle"])
                    # 1.24: {"stall_after": bytes}: each media answer sends that much, then nothing more, with its connection open: a stream that
                    # stops coming (0: as it was; an answer that stands still goes on)
                    if "stall_after" in body:
                        outer.stall_after = int(body["stall_after"])
                    return self._json(200, {"encode_subtitle": outer.encode_subtitle, "stall_after": outer.stall_after})
                if low == "/__harness/segments" and method == "POST":
                    # {"outro_seconds": 120}: the end credits run that long, to the end (40 s by default): credits that
                    # start before 90 % of the item, where Jellyfin's own played mark does not reach
                    body = self._body()
                    if "outro_seconds" in body:
                        outer.lib.outro_seconds = float(body["outro_seconds"])
                    # Nixie 1.26.1: {"outro_after": 30}: a scene of 30 s after the credits (Silo's own marker too)
                    if "outro_after" in body:
                        outer.lib.outro_after = float(body["outro_after"])
                    return self._json(200, {"outro_seconds": outer.lib.outro_seconds, "outro_after": outer.lib.outro_after})
                # 1.7 keyless: the outside sources a harness run's app asks (NIXIE_OUTSIDE_BASE): /__harness/outside/<host>/... (outside.py)
                if low.startswith(outside_mod.PREFIX) and outer.outside.handle(
                        self, method, urllib.parse.unquote(urllib.parse.urlsplit(self.path).path)):
                    return
                # 1.5 updater: GitHub's latest-release API, the installer and its .sha256, and their settings (release.py)
                if low.startswith("/__harness/release") and outer.release.handle(
                        self, method, urllib.parse.unquote(urllib.parse.urlsplit(self.path).path)):
                    return
                if low.startswith("/__harness/trailer/") and method in ("GET", "HEAD"):
                    # Nixie 1.3.1: the stand-in for YouTube's embed page (NIXIE_TRAILER_EMBED_BASE points the app here):
                    # a still "trailer" card, nothing fetched from anywhere; 1.4.0: it answers the wrapper as the mode says
                    self.extra = {"referer": self.headers.get("Referer") or "", "dest": self.headers.get("Sec-Fetch-Dest") or "",
                                  "site": self.headers.get("Sec-Fetch-Site") or "", "mode": outer.trailer_mode}
                    return self._send(200, trailer_page(urllib.parse.unquote(self.path.split("?", 1)[0].rstrip("/").rsplit("/", 1)[-1]),
                                                        outer.trailer_mode, outer.trailer_slow), "text/html; charset=utf-8")
                if low == "/__harness/trailer-slow" and method in ("GET", "HEAD"):
                    # Nixie 1.4.0: the stand-in's slow image (its page's load waits for it)
                    time.sleep(min(30, max(0, outer.trailer_slow)))
                    return self._send(200, TRANSPARENT_GIF, "image/gif")
                if low == "/__harness/trailer-seen" and method in ("GET", "HEAD"):
                    # Nixie 1.4.0: the stand-in found its mark from an earlier load (the web view kept its storage)
                    return self._send(204)
                if low == "/__harness/trailer" and method in ("GET", "POST"):
                    # Nixie 1.4.0: how the stand-in answers ("mode": TRAILER_MODES) and the showcase movie's trailer link
                    # ("url": a web address, "" back to the harness's YouTube id; the live check's real ids, another site)
                    body = self._body() if method == "POST" else {}
                    if body.get("mode") in TRAILER_MODES:
                        outer.trailer_mode = body["mode"]
                    if isinstance(body.get("slow"), (int, float)):
                        outer.trailer_slow = max(0, min(30, int(body["slow"])))
                    if "url" in body:
                        url = str(body.get("url") or "")
                        outer.lib.trailer_url = url if re.match(r"^https?://[^\s\"<>]+$", url) else None
                    if isinstance(body.get("none"), bool):   # 1.10 trailer: the showcase movie lists no trailer at all
                        outer.lib.trailer_none = body["none"]
                    return self._json(200, {"mode": outer.trailer_mode, "url": outer.lib.trailer_url, "slow": outer.trailer_slow,
                                            "none": outer.lib.trailer_none})
                if low == "/__harness/played" and method == "POST":
                    # sg-cw: {"series": id, "played": true}: the test user marks a whole series (or any item) watched or not,
                    # as from another device (clients hear UserDataChanged); answers its episodes for the driver
                    body = self._body()
                    item = outer.lib.set_played(str(body.get("series") or body.get("id") or ""), bool(body.get("played", True)))
                    if not item:
                        return self._json(404, {"error": "no such item"})
                    if body.get("days_ago") is not None:   # Nixie 1.26.1
                        outer.lib.set_played_days_ago(item, float(body["days_ago"]))
                    name = outer.creds["username"].lower()
                    uid = next((u for u, v in outer.users.items() if v["name"].lower() == name), None)
                    eps = outer.lib.episodes_of(item["Id"]) if item["kind"] == "series" else []
                    outer.push_user_data(uid, [item] + eps)
                    return self._json(200, {"episodes": [{"id": e["Id"], "name": e["Name"], "season": e["parent_index"],
                                                          "index": e["index"], "runtime": outer.lib.runtime / 1e7}
                                                         for e in eps]})
                # Nixie 1.26.1: {"min_pct": 20}: a play stopped under that share of the title loses its place, as on Jellyfin (0: kept)
                if low == "/__harness/resume" and method == "POST":
                    outer.lib.min_resume_pct = float(self._body().get("min_pct") or 0)
                    return self._json(200, {"min_pct": outer.lib.min_resume_pct})
                # Nixie 1.26 (Start over): {"series": id}: what the test user's episodes of a series are at
                if low == "/__harness/userdata" and method == "POST":
                    eps = outer.lib.episodes_of((outer.lib.get(str(self._body().get("series") or "")) or {}).get("Id"))
                    return self._json(200, {"episodes": [{"id": e["Id"], "season": e["parent_index"], "index": e["index"],
                                                          "played": bool((outer.lib.user.get(e["Id"]) or {}).get("played")),
                                                          "position": int((outer.lib.user.get(e["Id"]) or {}).get("position") or 0)}
                                                         for e in eps]})
                # Nixie 1.12.2 (F1): {"id": item, "seconds": s}: the test user's resume point, as from another device a moment ago
                # (its last-played date now, so it leads Continue watching; clients hear UserDataChanged); 0 takes it out
                if low == "/__harness/position" and method == "POST":
                    body = self._body()
                    item = outer.lib.get(str(body.get("id") or ""))
                    if not item or item["kind"] not in ("movie", "episode"):
                        return self._json(404, {"error": "no such film or episode"})
                    ticks = max(0, int(float(body.get("seconds") or 0) * 10_000_000))
                    outer.lib.report(item["Id"], ticks)
                    name = outer.creds["username"].lower()
                    uid = next((u for u, v in outer.users.items() if v["name"].lower() == name), None)
                    outer.push_user_data(uid, [item])
                    return self._json(200, {"id": item["Id"], "name": item["Name"], "position_ticks": ticks,
                                            "runtime_seconds": outer.lib.runtime / 1e7})
                # Nixie 1.21 (what's new): {"sessions": [{"device": "Living room TV", "id": item, "seconds": 600, "paused": false}]}: what the
                # test user's other devices play from now on ([]: nothing); GET answers it and the fixture's dated titles
                if low == "/__harness/sessions":
                    if method == "POST":
                        wanted = self._body().get("sessions") or []
                        if any(not outer.lib.get(str(s.get("id") or "")) for s in wanted):
                            return self._json(404, {"error": "no such item"})
                        outer.playing_elsewhere = wanted
                    return self._json(200, {"sessions": outer.playing_elsewhere, "whats_new": outer.lib.whats_new})
                # 1.6 collections: {"refuse": 403|401|500|0}: "Save as playlist" is refused with that status from now on (0: made)
                if low == "/__harness/playlists" and method == "POST":
                    outer.refuse_playlists = int(self._body().get("refuse") or 0)
                    return self._json(200, {"refuse": outer.refuse_playlists})
                # Nixie 1.9.1 (silo): {"delta": "honour"|"ignore"|"refuse", "playback": "ok"|"unavailable"|"unavailable200"|"nocompat",
                # "temp_password": [name], "locked": [name], "busy": N, "cap": N, "refuse": [route], ...}: the silo profile's modes
                if low == "/__harness/silo":
                    if not outer.silo:
                        return self._json(404, {"error": "the silo profile is not on (--profile silo)"})
                    if method == "POST":
                        body = self._body()
                        bad = [k for k in body if k not in SILO_DEFAULTS]
                        if bad:
                            return self._json(400, {"error": "unknown setting", "settings": sorted(SILO_DEFAULTS), "got": bad})
                        if silo_choice_error(body):   # 1.12.2
                            return self._json(400, {"error": silo_choice_error(body)})
                        if body.get("native_delivery", "original_http") not in NATIVE_DELIVERIES:   # 1.11 (S8)
                            return self._json(400, {"error": "native_delivery is " + " | ".join(NATIVE_DELIVERIES)})
                        if body.get("native_art_host", "signed") not in ("signed", "outside"):   # 1.12.1
                            return self._json(400, {"error": "native_art_host is signed | outside"})
                        if not stream_fault_ok(body.get("native_stream_fault")):   # devlogs (stall watch)
                            return self._json(400, {"error": "native_stream_fault is null or {kind: silent | close, at_s, for_s}"})
                        if body.get("delta", "ignore") not in ("honour", "ignore", "refuse") or \
                                body.get("playback", "ok") not in ("ok", "unavailable", "unavailable200", "nocompat"):
                            return self._json(400, {"error": "delta is honour|ignore|refuse; playback is ok|unavailable|unavailable200|nocompat"})
                        outer.silo.update(body)
                        if "lock_after" in body or "locked" in body:
                            outer.silo_fails.clear()
                    return self._json(200, outer.silo)
                if low == "/__harness/lag" and method == "POST":
                    # sg-cw: {"stopped_ms": N}: Stopped reports are answered at once and applied N ms later (0: at once)
                    outer.stopped_lag = max(0.0, float(self._body().get("stopped_ms") or 0) / 1000.0)
                    return self._json(200, {"stopped_ms": int(outer.stopped_lag * 1000)})
                # 1.5.1 fixes (BH-150-M2): the test user's sessions end on the server, or another copy signs in
                if low == "/__harness/revoke" and method == "POST":
                    body = self._body()
                    uid = outer.uid_of(body.get("user"))
                    device = body.get("device")
                    with outer.lock:
                        ended = [t for t, u in outer.tokens.items()
                                 if u == uid and (device is None or outer.token_device.get(t, ("", ""))[0] == device)]
                        for t in ended:
                            outer.tokens.pop(t, None)
                            outer.token_device.pop(t, None)
                    return self._json(200, {"ended": len(ended)})
                if low == "/__harness/signin" and method == "POST":
                    device = str(self._body().get("device") or "")
                    if not device:
                        return self._json(400, {"error": "a device id is needed"})
                    ended = outer.sessions_on(outer.user_id, device)
                    outer.sign_in(outer.uid_of(None), device, "Nixie harness (another copy)")
                    return self._json(200, {"device": device, "ended": ended})
                if low == "/__harness/devices":
                    with outer.lock:
                        seen = sorted({(d, c, outer.users[u]["name"]) for t, u in outer.tokens.items()
                                       for d, c in [outer.token_device.get(t, ("", ""))]})
                    return self._json(200, [{"device": d, "client": c, "user": n} for d, c, n in seen])
                # Nixie 1.11 (S8): the silo-native profile's zero-Jellyfin counter (GET; POST {"reset": true}) and its native state
                # (GET: sessions, plays, sockets, quota, bursts, events; POST: {"end_session": id | "all"} as an administrator,
                # {"expire_tokens": true}, {"mark": {"content_id", "played" | "favorite", "profile"}} as Silo's own web app would)
                if low in ("/__harness/silo-compat", "/__harness/silo-native"):
                    if not outer.silo_native:
                        return self._json(404, {"error": "the silo-native profile is not on (--profile silo-native)"})
                    body = self._body() if method == "POST" else {}
                    if low == "/__harness/silo-compat":
                        if body.get("reset"):
                            silonative.compat_reset(outer)
                        since = self._one("since")
                        try:
                            since = None if since in (None, "") else float(since)
                        except ValueError:
                            return self._json(400, {"error": "since is an epoch time (seconds)"})
                        return self._json(200, silonative.compat_summary(outer, since))
                    return self._json(200, silonative.harness(outer, body))
                if low == "/__harness/silo-played":
                    # Nixie 1.10 (silo, B2): the names of the titles the test user played (a film played, a show with an episode
                    # played), for a run's check that a taste cluster is named only by them; and the recommendations' rows' sizes
                    names = sorted({outer.lib.items[i]["Name"] for i in silonative._played(outer) if i in outer.lib.items})
                    return self._json(200, {"names": names, "count": len(names)})
                if low == "/__harness/remote-play" and method == "POST":
                    # Nixie 1.22: {"id": item id}: another device tells every connected client to play it now
                    item = str(self._body().get("id") or "")
                    if item not in outer.lib.items:
                        return self._json(400, {"error": "id is an item's id"})
                    return self._json(200, {"sockets": outer.push_play([item])})
                if low == "/__harness/shutdown" and method == "POST":
                    self._json(200, {"ok": True})
                    outer.stop()
                    return
                if low == "/__harness/quickconnect":
                    with outer.lock:
                        waiting = [{"code": e["code"], "client": e["client"], "approved": bool(e["user"])}
                                   for e in outer.quick.values()]
                    return self._json(200, waiting)
                if low == "/__harness/quickconnect/approve" and method == "POST":
                    # as the user would on another device: approve the code the client shows, for the test user
                    # (or {"user": "<the second test user's name>"})
                    body = self._body()
                    code, name = str(body.get("code") or ""), (body.get("user") or outer.creds["username"]).lower()
                    uid = next((u for u, v in outer.users.items() if v["name"].lower() == name), None)
                    with outer.lock:
                        entry = next((e for e in outer.quick.values() if e["code"] == code), None)
                        if entry and uid:
                            entry["user"] = uid
                    if not entry or not uid:
                        return self._json(404, {"error": "no such code waiting" if not entry else "no such user"})
                    return self._json(200, {"code": code, "user": outer.users[uid]["name"]})
                if low == "/__harness/art" and method == "POST":
                    # Nixie 1.4.0 (the contrast floor): every image white or black from now on ("": the items' own art)
                    try:
                        return self._json(200, {"art": imagegen.set_art(str(self._body().get("art") or ""))})
                    except ValueError as e:
                        return self._json(400, {"error": str(e)})
                if low == "/__harness/libraries" and method == "POST":
                    # the libraries change on the server: {"rename": {"Shows": "Television Shows"}, "add": ["Concerts"]};
                    # every connected client hears LibraryChanged, as from Jellyfin, so it reads its views again
                    body = self._body()
                    with outer.lock:
                        renamed = outer.lib.rename_views(body.get("rename") or {})
                        added = outer.lib.add_views([str(n) for n in body.get("add") or []])
                        sockets = list(outer.sockets)
                    message = {"MessageType": "LibraryChanged", "MessageId": uuid.uuid4().hex,
                               "Data": {"FoldersAddedTo": [], "FoldersRemovedFrom": [], "ItemsAdded": added,
                                        "ItemsRemoved": [], "ItemsUpdated": renamed, "CollectionFolders": added + renamed}}
                    for ws in sockets:
                        try:
                            ws.send_json(message)
                        except (ConnectionError, OSError):
                            pass
                    return self._json(200, {"views": [outer.lib.items[v]["Name"] for v in outer.lib.views],
                                            "told": len(sockets)})
                if low == "/__harness/seasons" and method == "POST":
                    # Nixie 1.23.7: a show gains or loses seasons on the server, as a scan does: {"series": id, "add": [0],
                    # "remove": [0]} (season numbers; 0 is Specials); every connected client hears LibraryChanged
                    body = self._body()
                    with outer.lock:
                        changed = outer.lib.change_seasons(str(body.get("series") or ""), body.get("add") or [], body.get("remove") or [])
                        sockets = list(outer.sockets)
                    if changed is None:
                        return self._json(404, {"error": "no such series"})
                    added, removed = changed
                    message = {"MessageType": "LibraryChanged", "MessageId": uuid.uuid4().hex,
                               "Data": {"FoldersAddedTo": [], "FoldersRemovedFrom": [], "ItemsAdded": added,
                                        "ItemsRemoved": removed, "ItemsUpdated": [], "CollectionFolders": []}}
                    for ws in sockets:
                        try:
                            ws.send_json(message)
                        except (ConnectionError, OSError):
                            pass
                    return self._json(200, {"added": added, "removed": removed, "told": len(sockets)})
                if low == "/__harness/titles" and method == "POST":
                    # Nixie 1.8.1 (BH-175-q4): films added and titles removed on the server, as a scan does: {"add": [{"name",
                    # "library", "collection"}], "remove": ["name"]}; the added are saved now (MinDateLastSaved finds them),
                    # and every connected client hears LibraryChanged
                    body = self._body()
                    with outer.lock:
                        added = outer.lib.add_titles([t for t in body.get("add") or [] if isinstance(t, dict)])
                        removed = outer.lib.remove_titles(body.get("remove") or [])
                        sockets = list(outer.sockets)
                    message = {"MessageType": "LibraryChanged", "MessageId": uuid.uuid4().hex,
                               "Data": {"FoldersAddedTo": [], "FoldersRemovedFrom": [], "ItemsAdded": added,
                                        "ItemsRemoved": removed, "ItemsUpdated": [], "CollectionFolders": []}}
                    if outer.silo_native:   # Nixie 1.11 (S8): and the native socket's catalog.item.changed
                        silonative.titles_changed(outer, added, removed)
                    for ws in sockets:
                        try:
                            ws.send_json(message)
                        except (ConnectionError, OSError):
                            pass
                    return self._json(200, {"added": added, "removed": removed, "told": len(sockets)})
                return self._json(404, None)

            def _quick_dto(self, entry):
                return {"Authenticated": bool(entry["user"]), "Secret": entry["secret"], "Code": entry["code"],
                        "DeviceId": entry["device_id"], "DeviceName": entry["device"], "AppName": entry["client"],
                        "AppVersion": entry["version"], "DateAdded": entry["added"]}

            def _quick_initiate(self):
                # 1.5 qacheck: X-Emby-Authorization only on a legacy server (Jellyfin 12 does not read it)
                auth = self.headers.get("Authorization") or \
                    (self.headers.get("X-Emby-Authorization") if outer.auth == AUTH_LEGACY else "") or ""

                def field(name):
                    m = re.search(name + r'="([^"]*)"', auth)
                    return m.group(1) if m else ""
                with outer.lock:
                    codes = {e["code"] for e in outer.quick.values()}
                    # silo: six digits with no leading zero, a 64-character upper-case hex secret (jellycompat-api.md 894)
                    make = (lambda: str(100000 + secrets.randbelow(900000))) if outer.silo else \
                        (lambda: "%06d" % secrets.randbelow(1_000_000))
                    code = make()
                    while code in codes:
                        code = make()
                    entry = {"secret": secrets.token_hex(32).upper() if outer.silo else secrets.token_hex(32), "code": code, "user": None, "client": self.client,
                             "device": field("Device"), "device_id": field("DeviceId"), "version": field("Version"),
                             "added": library.iso(datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None))}
                    outer.quick[entry["secret"]] = entry
                return self._json(200, self._quick_dto(entry))

            def _authenticate(self):
                if outer.silo:
                    answered = self._silo_signin_gate()
                    if answered:
                        return
                body = self._body()
                name, pw = body.get("Username") or "", body.get("Pw") or ""
                if outer.silo:
                    name = name.split("#", 1)[0]   # username#profile: the account is the part before the #
                uid = next((u for u, v in outer.users.items() if v["name"].lower() == name.lower()), None)
                if uid is None or not secrets.compare_digest(outer.users[uid]["password"], pw):
                    if outer.silo:
                        with outer.lock:
                            outer.silo_fails[name.lower()] += 1
                        return self._error(401, None, "Wrong username or password.")
                    return self._send(401, b"Error processing request.", "text/plain")
                return self._signed_in(uid)

            def _silo_signin_gate(self):
                """AuthenticateByName's refusals on Silo (jellycompat-api.md 972-984, 843-846): 413 over 64 KiB, 503 when too
                busy to check a password, 429 for a locked name (15 min), 401 with a message for a temporary password.
                True when it has answered."""
                s = outer.silo
                if len(self.body_bytes) > 64 * 1024:
                    self._error(413, None, "The body is too large.")
                    return True
                body = self._body()
                name = str(body.get("Username") or "").split("#", 1)[0].lower()
                if s.get("busy", 0) > 0:
                    s["busy"] -= 1
                    self._error(503, 1, "The server is too busy to check the password.")
                    return True
                locked = name in [n.lower() for n in s.get("locked") or []] or \
                    (s.get("lock_after") and outer.silo_fails[name] >= s["lock_after"])
                if locked:
                    self._error(429, 900, "Too many sign-in attempts for this name.")
                    return True
                if name in [n.lower() for n in s.get("temp_password") or []]:
                    self._error(401, None, "This account has a temporary password. Sign in to Silo first to change it.")
                    return True
                return False

            def _signed_in(self, uid):
                return self._json(200, self._session(uid))

            def _session(self, uid):
                device = self._device_id()
                token = outer.sign_in(uid, device, self.client)
                self.extra = {"device": device}   # 1.5.1 fixes: which device signed in (logged; never the token)
                session = {"Id": uuid.uuid4().hex, "UserId": uid, "UserName": outer.users[uid]["name"],
                           "Client": self.client, "DeviceName": "", "DeviceId": device, "ApplicationVersion": "",
                           "IsActive": True, "SupportsMediaControl": False, "SupportsRemoteControl": False,
                           "PlayableMediaTypes": [], "ServerId": outer.server_id,
                           "LastActivityDate": library.iso(datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None))}
                return {"User": outer.user_dto(uid), "SessionInfo": session, "AccessToken": token,
                        "ServerId": outer.server_id}

            def _playback_info(self, item_id):
                item = outer.lib.get(item_id)
                if not item or item["kind"] not in ("movie", "episode"):
                    return self._json(404, None)
                body = self._body() if self.method == "POST" else {}

                def pick(key):
                    v = body.get(key)
                    if v is None:
                        v = self._one(key)
                    try:
                        return None if v is None else int(v)
                    except (TypeError, ValueError):
                        return None
                silo = outer.silo
                mode = silo["playback"] if silo and silo.get("playback_item") in ("", item["Id"], None) else "ok"
                delay = float((silo or {}).get("playback_delay_ms") or 0) / 1000.0
                if delay > 0:
                    time.sleep(min(delay, 30.0))   # 1.14.5: at most 30 s (the request's own thread)
                if mode == "unavailable":   # the status for PlaybackInfo is not stated in the contract (452-455)
                    return self._error(400, None, "Playback is unavailable under this account's stream limit.", "PlaybackUnavailable")
                if mode in ("unavailable200", "nocompat"):
                    return self._json(200, {"MediaSources": [], "PlaySessionId": uuid.uuid4().hex,
                                            "ErrorCode": "PlaybackUnavailable" if mode == "unavailable200" else "NoCompatibleStream"})
                session = uuid.uuid4().hex
                with outer.lock:
                    outer.sessions.append(session)
                self.extra = {"item": item["Id"], "play_session": session}
                return self._json(200, {"MediaSources": [outer.media_source(item, pick("AudioStreamIndex"),
                                                                            pick("SubtitleStreamIndex"))],
                                        "PlaySessionId": session})

            def _report(self, low):
                kind = {"/sessions/playing": "Playing", "/sessions/playing/progress": "Progress",
                        "/sessions/playing/stopped": "Stopped", "/sessions/playing/ping": "Ping"}.get(low)
                self.route = "report-" + (kind or "?").lower()
                body = self._body()
                item_id = library.norm_id(str(body.get("ItemId") or self._one("itemid") or ""))
                position = body.get("PositionTicks")
                entry = {"kind": kind, "item": item_id, "position": position, "play_session": body.get("PlaySessionId"),
                         "paused": body.get("IsPaused"), "failed": body.get("Failed"),
                         "audio": body.get("AudioStreamIndex"), "subtitle": body.get("SubtitleStreamIndex"),
                         "client": self.client}
                self.extra = entry
                with outer.lock:
                    outer.reports.append(dict(entry, t=round(time.time(), 3)))
                if kind in ("Playing", "Progress", "Stopped") and item_id:
                    uid = self.uid

                    def apply():
                        item = outer.lib.report(item_id, position, stopped=kind == "Stopped")
                        if item and kind != "Progress":
                            outer.push_user_data(uid, [item])
                    # sg-cw: a server that has not caught up with a Stopped report when it is asked again
                    if kind == "Stopped" and outer.stopped_lag > 0:
                        timer = threading.Timer(outer.stopped_lag, apply)
                        timer.daemon = True
                        timer.start()
                    else:
                        apply()
                return self._send(204)

            def _file(self, path, ctype):
                size = os.path.getsize(path)
                start, end, code = 0, size - 1, 200
                rng = self.headers.get("Range")
                if rng:
                    m = re.match(r"bytes=(\d*)-(\d*)", rng)
                    if m:
                        if m.group(1):
                            start = int(m.group(1))
                            if m.group(2):
                                end = min(int(m.group(2)), size - 1)
                        elif m.group(2):
                            start = max(0, size - int(m.group(2)))
                        code = 206
                if start >= size:
                    self.status = 416
                    self.send_response(416)
                    self.send_header("Content-Range", "bytes */%d" % size)
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
                length = end - start + 1
                self.status = code
                self.send_response(code)
                self.send_header("Content-Type", ctype)
                self.send_header("Accept-Ranges", "bytes")
                self.send_header("Content-Length", str(length))
                if code == 206:
                    self.send_header("Content-Range", "bytes %d-%d/%d" % (start, end, size))
                self.end_headers()
                if self.method == "HEAD":
                    return
                with open(path, "rb") as f:
                    f.seek(start)
                    left = length
                    while left > 0:
                        while outer.stall_after and ctype.startswith("video") and length - left >= outer.stall_after:
                            time.sleep(0.2)
                        chunk = f.read(min(262144, left))
                        if not chunk:
                            break
                        self.wfile.write(chunk)
                        self.sent += len(chunk)
                        left -= len(chunk)

            def _websocket(self):
                if self.uid is None:
                    return self._json(403, None)       # as Jellyfin answers a socket without a token
                key = self.headers.get("Sec-WebSocket-Key")
                if not key or "websocket" not in (self.headers.get("Upgrade") or "").lower():
                    return self._json(400, None)
                accept = base64.b64encode(hashlib.sha1((key + WS_GUID).encode()).digest()).decode()
                self.status = 101
                self.send_response(101)
                self.send_header("Upgrade", "websocket")
                self.send_header("Connection", "Upgrade")
                self.send_header("Sec-WebSocket-Accept", accept)
                self.end_headers()
                self.wfile.flush()
                ws = WebSocket(self.connection, self.rfile, self.uid, self._token_value())
                outer.sockets.append(ws)
                try:
                    ws.send_json({"MessageType": "ForceKeepAlive", "MessageId": uuid.uuid4().hex, "Data": 60})
                    while True:
                        opcode, payload = ws.read()
                        if opcode is None or opcode == 8:
                            ws.send_frame(8, b"")
                            break
                        if opcode == 9:
                            ws.send_frame(10, payload)
                        elif opcode == 1:
                            try:
                                msg = json.loads(payload)
                            except ValueError:
                                continue
                            if msg.get("MessageType") == "KeepAlive":
                                ws.send_json({"MessageType": "KeepAlive", "MessageId": uuid.uuid4().hex})
                except (ConnectionError, OSError):
                    pass
                finally:
                    if ws in outer.sockets:
                        outer.sockets.remove(ws)
                    self.close_connection = True

        return Handler


class WebSocket:
    """The server side of one RFC 6455 connection (text frames, ping/pong, close)."""

    def __init__(self, conn, rfile, user_id, token=None):
        self.conn, self.rfile, self.user_id = conn, rfile, user_id
        self.token = token   # Nixie 1.12.2 (sess): the session it belongs to (a sign-out closes it); never logged
        self.closed = False  # closed by the server (its reader may wait for the client's answer a while)
        self.lock = threading.Lock()

    def close(self):
        """Nixie 1.12.2 (sess): the server ends the connection (1000, normal closure), as Jellyfin does when its session ends."""
        self.closed = True
        self.send_frame(8, struct.pack(">H", 1000))
        try:
            self.conn.shutdown(socket.SHUT_RDWR)
        except OSError:
            pass

    def _exact(self, n):
        data = b""
        while len(data) < n:
            chunk = self.rfile.read(n - len(data))
            if not chunk:
                raise ConnectionError("closed")
            data += chunk
        return data

    def read(self):
        try:
            b1, b2 = self._exact(2)
        except ConnectionError:
            return None, b""
        opcode, length = b1 & 0x0F, b2 & 0x7F
        if length == 126:
            length = struct.unpack(">H", self._exact(2))[0]
        elif length == 127:
            length = struct.unpack(">Q", self._exact(8))[0]
        mask = self._exact(4) if b2 & 0x80 else None
        payload = self._exact(length)
        if mask:
            payload = bytes(c ^ mask[i % 4] for i, c in enumerate(payload))
        return opcode, payload

    def send_frame(self, opcode, payload):
        n = len(payload)
        header = bytes([0x80 | opcode]) + (bytes([n]) if n < 126 else
                                           (bytes([126]) + struct.pack(">H", n) if n < 65536 else
                                            bytes([127]) + struct.pack(">Q", n)))
        try:
            with self.lock:
                self.conn.sendall(header + payload)
        except OSError:
            pass

    def send_json(self, obj):
        self.send_frame(1, json.dumps(obj).encode("utf-8"))


def directory_contents(path, libraries):
    """The fake server's folder tree (GET /Environment/DirectoryContents): / holds media, /media one folder per library,
    each of those the folders A, B and C (which are empty). Jellyfin's FileSystemEntryInfo, folders only."""
    parts = [p for p in (path or "/").replace("\\", "/").split("/") if p]
    if not parts:
        names = ["media"]
    elif parts == ["media"]:
        names = [n.lower() for n in libraries]
    elif len(parts) == 2 and parts[0] == "media" and parts[1] in [n.lower() for n in libraries]:
        names = ["A", "B", "C"]
    else:
        names = []
    base = "/" + "/".join(parts)
    return [{"Name": n, "Path": (base.rstrip("/") + "/" + n), "Type": "Directory"} for n in names]


def load_credentials(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", required=True, help="request log, summary and ready file go here")
    ap.add_argument("--media", required=True, help="folder with media.py's build (media.json, test.mkv, ...)")
    ap.add_argument("--mpv", help="build the media into --media first when it is missing (mpv.exe)")
    ap.add_argument("--media-seconds", type=int, default=600)
    ap.add_argument("--port", type=int, default=0)
    ap.add_argument("--latency", type=float, default=0.0, help="ms added to every request")
    ap.add_argument("--latency-rule", action="append", default=[], metavar="REGEX=MS",
                    help="ms (or 'hang', 'status:NNN', 'empty') for paths matching REGEX; first match wins")
    ap.add_argument("--jitter", type=float, default=0.0, help="+/- ms of random jitter")
    ap.add_argument("--credentials", default=os.path.join(HERE, "credentials.json"))
    ap.add_argument("--ready-file", help="written with {url, port, pid} once listening")
    ap.add_argument("--seed", type=int, default=20261115)
    ap.add_argument("--not-admin", action="store_true", help="the test user is not an administrator")
    # 1.5 qacheck (BH-140X-m4)
    ap.add_argument("--auth", choices=[AUTH_STRICT, AUTH_LEGACY], default=AUTH_STRICT,
                    help="strict (default): only the token forms Jellyfin 12 reads, and version 12.4.0; legacy: every form, 10.11.11")
    ap.add_argument("--profile", choices=[PROFILE_JELLYFIN, PROFILE_SILO, PROFILE_SILO_NATIVE], default=PROFILE_JELLYFIN,
                    help="jellyfin (default), or silo: answers as a Silo server's Jellyfin API does (version 12.1.0, 1,000-row cap, "
                         "no playlists or devices, Quick Connect shapes, media-source ids of their own; jellycompat-api.md)")
    a = ap.parse_args(argv)
    meta_path = os.path.join(a.media, "media.json")
    if not os.path.exists(meta_path):
        if not a.mpv:
            ap.error("%s is missing; pass --mpv to build it" % meta_path)
        media_mod.build(a.mpv, os.path.abspath(a.media), a.media_seconds)
    with open(meta_path, encoding="utf-8") as f:
        meta = json.load(f)
    rules = []
    for r in a.latency_rule:
        rx, _, ms = r.rpartition("=")
        try:
            rules.append((rx, rule_value(ms)))
        except ValueError as ex:
            ap.error("--latency-rule %s: %s" % (r, ex))
    srv = Server(os.path.abspath(a.out), meta, load_credentials(a.credentials), a.latency, rules, a.jitter, a.port,
                 a.seed, admin=not a.not_admin, auth=a.auth, profile=a.profile)
    if a.ready_file:
        tmp = a.ready_file + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump({"url": srv.url, "port": srv.port, "pid": os.getpid()}, f)
        os.replace(tmp, a.ready_file)
    print("READY %s" % srv.url, flush=True)
    try:
        srv.serve()
    except KeyboardInterrupt:
        pass
    finally:
        srv.write_summary()
    return 0


if __name__ == "__main__":
    sys.exit(main())
