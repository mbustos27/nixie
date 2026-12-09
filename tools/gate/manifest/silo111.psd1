# The basics gate (Nixie 1.11, "Silo, fully native", stream S8): the release gate's Silo-native profile (briefs\silo\native-desktop-plan.md,
# "Testing"): on a native Silo server Nixie uses only Silo's own API, so every job ends with the zero-Jellyfin check (Test-SiloZeroCompat,
# checks\silo111-common.ps1: no request to Silo's Jellyfin layer in the whole run, no Jellyfin path asked of Silo's own address after the
# sign-in). Against the fake server's silo-native profile only (NIXIE_FAKE_PROFILE=silo-native; its native API: fakeserver\silonative*.py),
# never a real server and never the local Silo QA server.
# ON IN RELEASE RUNS since 1.11's b2 (S10, 2026-12-03): every entry was Tier = 'held' until 1.11's streams merged; each has passed
# on the release candidate's build in two runs, and tools\gate\timings.json has their run times.
# One theme a job, the four over the set. Each job: -Before checks\2-silo111-add.ps1 (Add server at Silo's own address, signed in natively,
# GATE_SILO_MODE password | code), -Then checks\8-silo111-native.ps1 with GATE_SILO111 naming the case. The Jellyfin jobs stay as they are
# (the other manifests).
@{ Checks = @(
    @{
        Id = 'silo111-add-password'; Class = 1; Owner = 'silo111'
        What = 'Add server at Silo''s own address, signed in natively by password with Remember me, never asked to use Silo''s Jellyfin address; Home shows Silo''s home sections; no Silo token in the clear; a restart opens Home signed in with no sign-in again; no Jellyfin-layer request in the whole run'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; GATE_SILO111 = 'add' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 signs in natively but reads everything through the layer: the zero-Jellyfin check fails (and its panel asks Use this address)'
    }
    @{
        Id = 'silo111-add-code'; Class = 1; Owner = 'silo111'
        What = 'Add server at Silo''s own address by Use a code instead (the code read digit by digit, approved on another device), Home with its rows, a restart signed in with no sign-in again; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'code'; GATE_SILO111 = 'add' }
        Themes = @('DriveIn'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; as silo111-add-password'
    }
    @{
        # 1.11 (S10, b2; the owner's b1 test: their Silo's own address, typed, never opened Silo's sign-in)
        Id = 'silo111-add-slow'; Class = 1; Owner = 'silo111'
        What = 'Add server at Silo''s own address while Silo''s system/info takes 12 s to answer: its page (clearly Silo''s) opens Silo''s sign-in without waiting for it, never "a web page"; signed in by password, Home, a restart signed in; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO_MODE = 'password'; GATE_SILO111 = 'add'; GATE_SILO_SLOW_INFO = '12000' }
        Themes = @('Editorial'); Sizes = 'none'; Minutes = 6
        Fails173 = 'revert-run on 1.11 b1''s code (ec9aeea9, 5/8): the system/info check shared the page''s 10 s and ran out, so the page showed 1.9.1''s "This is a Silo server''s own address ... ask the server''s owner" and no Silo sign-in opened (the owner''s b1 test)'
    }
    @{
        Id = 'silo111-pin'; Class = 1; Owner = 'silo111'
        What = 'A household with a PIN profile: switched to it by its PIN (one check, never retried), its own reads carry its proof (none refused profile_verification_required), Home shows its rows; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_profiles": "pin"}'; GATE_SILO111 = 'pin' }
        Themes = @('Cinematic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 has no profile switch (B9 is 1.11)'
    }
    @{
        Id = 'silo111-browse'; Class = 4; Owner = 'silo111'
        What = 'Home''s rows; Movies (320 titles) paged past its first page: End puts the keyboard on its last title; the letter M jumps to an M title; the filters read Silo''s facets; a search finds the showcase film; every read native (catalog, browse, filters, search); no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'browse' }
        Themes = @('Editorial', 'Cinematic'); Sizes = 'none'; Minutes = 12   # 1.12.2: Cinematic's library and stage are its own
        Fails173 = 'not revert-run; 1.10 browses through the layer (/Items): no native-browse or native-search read, and the zero-Jellyfin check fails'
    }
    @{
        Id = 'silo111-pages'; Class = 5; Owner = 'silo111'
        What = 'The film page, a cast member''s page, the show and season pages and an episode''s page, each read natively (catalog/items, people, seasons, a season''s episodes); no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'pages' }
        Themes = @('Classic', 'Cinematic'); Sizes = 'none'; Minutes = 12   # 1.12.2: Cinematic's item pages are its own
        Fails173 = 'not revert-run; 1.10 reads pages through the layer'
    }
    @{
        Id = 'silo111-marks'; Class = 5; Owner = 'silo111'
        What = 'The app listens on Silo''s events socket; Watched on the film page is one native mark and the button follows; Favourite is one native write; a film put in progress in Silo''s own web app shows in Home''s Continue watching, and its mark there comes over the socket and Home takes it out (S10: Home follows, as on Jellyfin, where an open item page doesn''t); no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'marks' }
        Themes = @('DriveIn', 'Cinematic'); Sizes = 'none'; Minutes = 10   # 1.12.2: Cinematic's item pages are its own
        Fails173 = 'not revert-run; 1.10 marks through the layer (/UserPlayedItems) and has no native socket (B10 is 1.11)'
    }
    @{
        Id = 'silo111-play-direct'; Class = 6; Owner = 'silo111'
        What = 'Play a film Silo plays as it is (original_http): the video shows from the plan''s own URL (its signed st, no token added), progress every few seconds with a rising sequence, a seek, the Back key leaves with one stop at the spot; no PlaybackInfo, no Sessions report, no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "original_http"}'; GATE_SILO111 = 'play' }
        Themes = @('Cinematic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 plays through the layer (PlaybackInfo, /Sessions/Playing): no native start, and the zero-Jellyfin check fails'
    }
    @{
        Id = 'silo111-play-remux'; Class = 6; Owner = 'silo111'
        What = 'As silo111-play-direct, on a progressive remux (server_remux_progressive: one forward-only stream from its start whatever the Range)'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_remux_progressive"}'; GATE_SILO111 = 'play' }
        Themes = @('Editorial'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; as silo111-play-direct'
    }
    @{
        Id = 'silo111-play-hls'; Class = 6; Owner = 'silo111'
        What = 'As silo111-play-direct, on an HLS remux (server_remux_hls: the plan''s master.m3u8, its media playlist and segments, each by its signed st)'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_remux_hls"}'; GATE_SILO111 = 'play' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; as silo111-play-direct'
    }
    @{
        Id = 'silo111-play-transcode'; Class = 6; Owner = 'silo111'
        What = 'As silo111-play-direct, on a transcode (server_transcode_hls)'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_transcode_hls"}'; GATE_SILO111 = 'play' }
        Themes = @('DriveIn'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; as silo111-play-direct'
    }
    @{
        # (S10, b2 gate fix) Dev, as playback-basics: the bars come up on the harness's pointer move over the video, the dev build's hook
        Id = 'silo111-tracks'; Class = 6; Owner = 'silo111'; Dev = $true
        What = 'On a transcode, the player''s Audio > Japanese and Quality > 480p, reached as playback-basics reaches them (the bars up by a pointer move, through the dev build''s hook): each a replan (track_change, quality_change) and the video goes on; one stop at the spot; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_transcode_hls"}'; GATE_SILO111 = 'tracks' }
        Themes = @('Cinematic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 renegotiates through PlaybackInfo'
    }
    @{
        Id = 'silo111-next'; Class = 6; Owner = 'silo111'
        What = 'Season 1''s first episode plays natively; the Next media key starts the second after one stop for the first; one stop for the second at the spot; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'next' }
        Themes = @('Editorial'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 reads the next episode through the layer (Shows/{id}/Episodes)'
    }
    @{
        Id = 'silo111-refresh'; Class = 6; Owner = 'silo111'
        What = 'An access token of 60 s expires mid-play: refreshed (the refresh token rotating), progress goes on after the first token''s end, one stop at the spot; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_token_ttl": 60}'; GATE_SILO111 = 'refresh' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 12
        Fails173 = 'not revert-run; 1.10 plays through the layer'
    }
    @{
        # 1.11.1: a stream link that runs out (docs\BRIDGE.md section 7): on HLS every segment asks with the plan's st
        Id = 'silo111-link'; Class = 6; Owner = 'silo111'
        What = 'A stream link of 100 s (HLS: every segment asks with it): before it runs out the item restarts at its spot on a new plan (refresh_stream, a seek_reanchor replan of the same session), and the play goes on past the first link''s end with no expired link asked, no new start, one stop at the spot; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_remux_hls", "native_st_ttl": 100}'; GATE_SILO111 = 'link' }
        Themes = @('Editorial'); Sizes = 'none'; Minutes = 12
        Fails173 = 'not revert-run; 1.11.0 never makes the link new: no re-anchor, and the first check fails (by the 1.11.1 branch with refresh_stream answered unknown_cmd)'
    }
    @{
        # 1.11.2 (Dev, as silo111-tracks): Silo takes a mid-play change, and the player can't load its new stream
        Id = 'silo111-replan-lost'; Class = 6; Owner = 'silo111'; Dev = $true
        What = 'On a transcode, Audio > Japanese: Silo takes the replan, but the player can''t load its new stream: Nixie stops the session itself (mpv sends nothing after an aborted load), exactly one DELETE at the last spot Silo took, none more after Back, no new start; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_transcode_hls", "native_replan_media_fails": true}'; GATE_SILO111 = 'lost' }
        Themes = @('Cinematic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run here; 1.11.1 leaves the session open: no stop until Silo ends it 45 s later, and the first check fails'
    }
    @{
        # 1.11.2 (Dev, as silo111-tracks: the bars up by the dev build's pointer hook): a mid-play change Silo refuses
        Id = 'silo111-replan-refused'; Class = 6; Owner = 'silo111'; Dev = $true
        What = 'On a transcode, Audio > Japanese asks a replan Silo refuses (a terminal decision): the video goes on in the same session with progress, no new start and no stop until the Back key, which sends exactly one DELETE at the spot; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "server_transcode_hls", "native_replan_terminal": "burn_in_unavailable"}'; GATE_SILO111 = 'refused' }
        Themes = @('DriveIn'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.11.1 had no refused replan on the fake (native_replan_terminal is 1.11.2)'
    }
    @{
        Id = 'silo111-refusal'; Class = 6; Owner = 'silo111'
        What = 'Play on a film Silo can''t play (a terminal decision): words that say why, never "Jellyfin", Go back returns to the film''s page; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_delivery": "terminal"}'; GATE_SILO111 = 'refusal' }
        Themes = @('DriveIn'); Sizes = 'none'; Minutes = 8
        Fails173 = 'not revert-run; 1.10 asks PlaybackInfo through the layer'
    }
    @{
        Id = 'silo111-upgrade'; Class = 8; Owner = 'silo111'
        What = 'Silo answers 426 client_upgrade_required after the sign-in: R, and Nixie asks to be updated, in words, never "Jellyfin"; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'upgrade' }
        Themes = @('Cinematic'); Sizes = 'none'; Minutes = 8
        Fails173 = 'not revert-run; 1.10 never reads client_upgrade_required'
    }
    @{
        Id = 'silo111-burst'; Class = 4; Owner = 'silo111'
        What = 'Silo answers the catalog 429 with Retry-After 3 s twice: Movies shows its titles once they''re past, and no request came before its Retry-After ended; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'burst' }
        Themes = @('Editorial'); Sizes = 'none'; Minutes = 8
        Fails173 = 'not revert-run; 1.10 browses through the layer'
    }
    @{
        Id = 'silo111-images'; Class = 4; Owner = 'silo111'
        What = 'Signed artwork that lives 40 s: after it expired, Movies and Home again read every picture with a new signature, none left broken; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_art_ttl": 40}'; GATE_SILO111 = 'images' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 builds image paths on the layer (/Items/{id}/Images)'
    }
    @{
        # 1.11 (S9): the saved Home after a restart, past every signature's life
        Id = 'silo111-images-saved'; Class = 4; Owner = 'silo111'
        What = 'Signed artwork that lives 40 s: Home shows its pictures; after every signature expired, a restart with Silo''s Home and catalog answers held 20 s: the saved Home''s cards show the same pictures at once (Nixie''s own cache), no picture link asked, none broken; no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_art_ttl": 40}'; GATE_SILO111 = 'images-saved' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 10
        Fails173 = 'not revert-run; 1.10 builds image paths on the layer (/Items/{id}/Images)'
    }
    @{
        # 1.12.1: the owner's 1.12.0 Home was every poster blank: their Silo hands its pictures out unsigned on TMDb's and TVDB's own
        # hosts, and the fake signed every one on its own address. Classic (Sx-Cards' cards) and DriveIn (the owner's theme)
        Id = 'silo111-images-outside'; Class = 4; Owner = 'silo111'
        What = 'Silo hands its pictures out unsigned, an item''s on another host (TMDb''s shape, the fake''s second port) and a collection''s on its own: every card in view on Home and in Movies shows its picture; every picture asked of the other host went with no token, cookie or Silo header (x-silo-* and x-profile-* by prefix, 1.12.2) and was answered, each saying Nixie''s own User-Agent (1.12.2); no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; FAKESERVER_SILO = '{"native_art_host": "outside"}'; GATE_SILO111 = 'images-outside' }
        Themes = @('Classic', 'DriveIn'); Sizes = 'none'; Minutes = 8
        Fails173 = '1.12.0 (its revert check): every card blank on Home and in Movies, no picture asked of the other host, an item read again for each (the keeper took each unsigned URL for a saved address to sign again)'
    }
    @{
        # 1.11 (S9, the review): the heroes fade in on ImageOpened; a Silo picture is filled after it is attached (SetSourceAsync)
        Id = 'silo111-images-heroes'; Class = 4; Owner = 'silo111'; Dev = $true
        What = 'Home''s hero shows its backdrop faded in to opaque, and its item''s page (by More info) its hero''s backdrop, opaque (Silo''s pictures, filled after they are attached; read through the dev build''s hook); no Jellyfin-layer request'
        Kind = 'then'; Before = 'tools\gate\checks\2-silo111-add.ps1'; Then = 'tools\gate\checks\8-silo111-native.ps1'; Steps = 'wait:1'; SignIn = 'quickconnect'; Settings = @()
        Env = @{ NIXIE_FAKE_PROFILE = 'silo-native'; GATE_SILO111 = 'images-heroes' }
        Themes = @('Classic'); Sizes = 'none'; Minutes = 6
        Fails173 = 'not revert-run; 1.10 builds image paths on the layer (/Items/{id}/Images)'
    }
) }
