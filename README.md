<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/brand/banner-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="docs/brand/banner-light.svg">
  <img alt="Nixie: a Windows Jellyfin and Silo client with mpv playback and four themes"
    src="docs/brand/banner-dark.svg" width="100%">
</picture>

<p>
  <a href="https://github.com/mbustos27/nixie/releases/latest"><img alt="Latest release"
    src="https://img.shields.io/github/v/release/mbustos27/nixie?style=flat-square&label=release&labelColor=1A0710&color=BC1E47"></a>
  <a href="https://github.com/mbustos27/nixie/blob/main/LICENSE"><img alt="License: GPL-3.0"
    src="https://img.shields.io/github/license/mbustos27/nixie?style=flat-square&label=license&labelColor=1A0710&color=BC1E47"></a>
  <a href="https://github.com/mbustos27/nixie#download"><img alt="Platform: Windows 10 and 11"
    src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-BC1E47?style=flat-square&labelColor=1A0710"></a>
  <a href="#works-with-silo"><img alt="Silo: native, since Nixie 1.11"
    src="https://img.shields.io/badge/Silo-native-BC1E47?style=flat-square&labelColor=1A0710"></a>
</p>

**Nixie is a Windows app for the Jellyfin or Silo server you use: browse in four glassy themes, and play in mpv in its
own window.** On a Silo server it speaks Silo's own API, with no Jellyfin address needed; on a Jellyfin server it works
as it always has.

## Works with Silo

Since 1.11, Nixie works natively with Silo servers, beside Jellyfin:

- **Sign in at the Silo server's own address**, for example `https://silo.example.com`: with a password, a code you
  approve on another device, or a profile (PIN profiles too). "Who's watching?" switches profiles without signing in
  again.
- **Everything after that runs on Silo's own API:** Home, libraries, search, the item pages, collections, playback and
  progress. Nixie never asks for a Jellyfin address.
- **What you had carries over:** the library index, the Journal, learned skips and saved collections keep working.
- **Silo's own extras, since 1.12:** your ratings synced with Silo both ways, a watchlist row and filter, Save as a
  Silo collection, Silo's seasonal picks in the holiday rows, and Hide from Next up with Undo.
- **Jellyfin servers work as before,** and so does a Silo server added by its Jellyfin-compatible address.

Checked on a local Silo test server. What's still open on Silo is in [docs/KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md).
Nixie is an independent app: it is not made, endorsed or certified by Silo's developers.

## Download

**Windows 10 or 11 (x64).** The [latest release](https://github.com/mbustos27/nixie/releases/latest) has two files:

- **`Nixie-<version>-win-x64.msi`** installs Nixie for your Windows user, with no administrator rights, and adds it
  to the Start menu. Settings → Apps uninstalls it.
- **`Nixie-<version>-win-x64.zip`** is portable: unzip it anywhere and run `Nixie.exe` at the top of the folder.

Nothing else needs installing: .NET, the playback backend and libmpv are inside. Nixie isn't code-signed, so Windows
SmartScreen asks the first time (**More info → Run anyway**). Your settings and data go to `%LOCALAPPDATA%\Nixie`.
What's new: [CHANGELOG.md](CHANGELOG.md).
Watching on a TV instead? See [Nixie on your TV](#nixie-on-your-tv).

**Servers:** Jellyfin, and Silo natively since 1.11 ([Works with Silo](#works-with-silo)).

## The four themes

<table>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/home-drive-in.webp">
        <img src="docs/screenshots/thumbs/home-drive-in.webp"
        alt="Home in the Drive-in theme: Charade on a drive-in screen at dusk under a striped sun, an Up next
        marquee board with The Beverly Hillbillies, and Continue watching below">
      </a><br><b>Drive-in</b>, the default
    </td>
    <td width="50%">
      <a href="docs/screenshots/home-cinematic.webp">
        <img src="docs/screenshots/thumbs/home-cinematic.webp"
        alt="Home in the Cinematic theme: a still from Night of the Living Dead fills the window behind its
        title, with the Up next row of wide stills below">
      </a><br><b>Cinematic</b>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/home-editorial.webp">
        <img src="docs/screenshots/thumbs/home-editorial.webp"
        alt="Home in the Editorial theme: Charade as tonight's pick, a numbered Up next list, genre tabs and a
        row of film posters">
      </a><br><b>Editorial</b>
    </td>
    <td width="50%">
      <a href="docs/screenshots/home-classic.webp">
        <img src="docs/screenshots/thumbs/home-classic.webp"
        alt="Home in the Classic theme: The Beverly Hillbillies as the hero, with Continue watching and Up next
        below">
      </a><br><b>Classic</b>
    </td>
  </tr>
</table>

## Why Nixie

- **Four themes, switched at once.** Drive-in (nixie-tube numbers and marquee boards at dusk), Cinematic, Editorial and
  Classic each lay out Home, the item pages and the player's controls their own way. Your place is kept.
- **mpv inside the window.** jellyfin-mpv-shim's engine chooses direct play or a transcode, picks the tracks, shows
  trickplay, and reports to the server as one session.
- **Skips that learn.** Skip intro and credits, "Skip this every episode?" when a show repeats a part, and online intro
  lookups if you turn them on.
- **Mini player and chapters.** Press **P** for a small window that stays on top. Drive-in and Editorial show the chapters.
- **Watch together (beta).** Press **W** and send a friend an invite: pause, play and seek stay in step. The Friends page
  also sends and shows suggestions.
- **"Still watching?"** asks after 3 episodes in a row, or 2.5 hours without a press.
- **A memory limit you set,** and a smaller video buffer if you want one.
- **Tonight's pick.** The Collections page opens on one title you haven't watched, new each day, with more rows below.
- **Collections made for you, learning from what you watch.** The server's collections and playlists, and Nixie's own,
  all made on this PC; nothing about your library leaves it.
  - **More like** rows for what you've been watching.
  - **Categories:** named categories of films and shows, such as "Crime Dramas from the 1970s". A Categories row picks
    about 12 for the week from what you watch, and each names up to two of your titles inside.
  - **A weekly Spotlight** drawn from the directors, actors and studios nearest what you've played.
  - **Franchises** ordered by where you are in them, plus awards, "Acclaimed, not seen yet" and "Under 90 minutes".
  - Every tile says why it's there. A collection's order can be reversed. A library's filters add its decades, genre
    mixes and countries.
  - Big servers are read gently: the whole library at most once a day, and only what changed otherwise.
- **A TV diary.** Episodes are logged when you finish them, with half-star ratings and reviews, kept on your PC.
- **Keyboard, mouse and Narrator.** Shortcuts everywhere (press **?** for the list), back and forward on mouse buttons
  4 and 5, and every card and button read by name.
- **Private by default.** No account, analytics or telemetry. Online lookups stay off until you turn them on, except
  Trailer: pressing it on a title the server has no trailer for asks TMDb (**Settings → Playback** turns that off), and
  two public lists, TMDb's export files and Wikidata: the same download for everyone (**Settings** turns them off).

Everything it does: [docs/FEATURES.md](docs/FEATURES.md). Every key: [docs/SHORTCUTS.md](docs/SHORTCUTS.md).

## More screenshots

<table>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/movie.webp">
        <img src="docs/screenshots/thumbs/movie.webp"
        alt="Charade's page in the Drive-in theme: its title on a marquee board, Resume, Play from start and
        Trailer, the time left in nixie tubes, and its cast">
      </a><br>A film's page
    </td>
    <td width="50%">
      <a href="docs/screenshots/series.webp">
        <img src="docs/screenshots/thumbs/series.webp"
        alt="The Beverly Hillbillies in the Drive-in theme: the series on a marquee board, and its season's
        episodes on a showtimes board, the next one marked Up next">
      </a><br>A series
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/player-stats.webp">
        <img src="docs/screenshots/thumbs/player-stats.webp"
        alt="The player with Playback stats open over an episode of The Beverly Hillbillies: direct play, H264,
        1280 by 720, mpv 0.42">
      </a><br>The player, with Playback stats
    </td>
    <td width="50%">
      <a href="docs/screenshots/skip-question.webp">
        <img src="docs/screenshots/thumbs/skip-question.webp"
        alt="The player asking “Skip this every episode?” about a part of The Beverly Hillbillies, with Yes, Not
        now and Never for this show">
      </a><br>"Skip this every episode?"
    </td>
  </tr>
  <tr>
    <td width="50%">
      <a href="docs/screenshots/collections.webp">
        <img src="docs/screenshots/thumbs/collections.webp"
        alt="The Collections page: the server's collections, Blender open movies and Silent era, and Nixie's own
        picks, such as Under 90 minutes">
      </a><br>Collections
    </td>
    <td width="50%">
      <a href="docs/screenshots/settings-lists.webp">
        <img src="docs/screenshots/thumbs/settings-lists.webp"
        alt="Settings at Look up lists online: TMDb names, Wikidata awards and genres, Trakt and TMDb trending,
        each off until you turn it on">
      </a><br>Settings: Look up lists online
    </td>
  </tr>
</table>

Taken off-screen by [tools/ui-harness/gallery.ps1](tools/ui-harness/gallery.ps1) against a test server with
public-domain and Creative Commons films (credits below).

## Nixie on your TV

[Nixie for TV](https://github.com/mbustos27/nixie-tv) is a separate app for Android TV and Google TV, and it works with
Jellyfin and Silo servers too. It brings the Drive-in, Cinematic and Editorial themes to the big screen, with a player
built for the remote, and is based on [Glacier](https://github.com/Glacier-Jellyfin/glacier-androidtv).

To install it, open Downloader on the TV and enter **`6673217`**, or type `is.gd/nixietv`. Its releases, source and
issues live in [mbustos27/nixie-tv](https://github.com/mbustos27/nixie-tv).

## What's next

Coming, nothing dated yet:

- **Merged, not released (for 1.21):** Subtitle tools in the player (sync by ear, fix a file that drifts, find other subtitles on
  Jellyfin), your Silo profile's settings in Nixie's Settings, a connection-speed check, shuffle, a release calendar and On your
  other devices.
- **Planned for Silo:** more of the profile's settings, and notifications.
- **Nixie for TV 1.5:** For you on Silo (built, not released).
- **Idea:** add a friend by link, and suggestions that arrive on their own (off by default).

Released, newest first:

- **1.20.1** (December 21, 2026): Watch together keeps both players in step, Silo posters are back where they were blank, and
  the mini player leaves nothing over the video.
- **1.20** (December 20, 2026): memory limit, mini player, chapters, Friends, Watch together, and a direct link that needs
  no router setting.
- **Nixie for TV 1.4.1** (December 20, 2026): two fixes to "Still watching?" and the seek preview.
- **1.16** (December 20, 2026): Tonight's pick on the Collections page, and your Silo Favorites kept whole on Home.
- **Nixie for TV 1.4** (December 19, 2026): "Still watching?", Silo's seek previews, and a smoother Home on 2 GB boxes.

For dates, see [What's Next for Nixie](https://claude.ai/artifact/3yHm5yJ1yyETe52qbJQDt5), updated with every release.
The full working notes are in [docs/ROADMAP.md](docs/ROADMAP.md).

## Outside services

What Nixie sends to GitHub for update checks, to YouTube for trailers, to TMDB to find a trailer the server doesn't list
(only when you press Trailer; **Settings → Playback → Look up trailers on TMDb** turns it off), and to Trakt, TMDB and
the other outside list sources (TMDb's export files and Wikidata on by default, the rest off until you turn them on) is
in [PRIVACY.md](PRIVACY.md). So is what Watch together sends, and the public servers its Direct link asks (off by default).

Nixie uses Trakt but is not endorsed or certified by Trakt.

Nixie uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.

## Build from source

You need Windows 10 or 11 (x64), the .NET 10 SDK and Python 3.14:

```powershell
winget install Microsoft.DotNet.SDK.10
winget install Python.Python.3.14
```

Then, in the repository folder:

```powershell
py -3.14 -m venv backend\.venv
backend\.venv\Scripts\pip install -e backend[all]
.\run-dev.ps1            # build and launch
```

To play video, a source build needs **one** of these:

- **libmpv**, for Nixie's own player controls (the default). The quickest way is to copy the release zip's
  `app\libmpv\` folder into `vendor\libmpv\msys2-20261116-mpv-0.42.0-2\`. To build that folder yourself with MSYS2,
  see [vendor/libmpv/VENDORED.md](vendor/libmpv/VENDORED.md).
- **mpv**, for mpv's own controls: `winget install mpv-player.mpv-CI.MSVC`. Without libmpv, Nixie switches to these
  controls by itself and says so.

`.\run-dev.ps1 -SelfTest` plays mpv's test pattern inside the player page, with no server needed.

`run-dev.ps1` keeps the dev build's settings, sign-ins, logs and journal in its own folder, `%LOCALAPPDATA%\Nixie-dev`
(`-DataDir <folder>` for another, `-SharedData` for the installed copy's), so it never touches an installed Nixie's.
`Nixie.exe` started any other way uses `%LOCALAPPDATA%\Nixie`, the installed copy's folder, unless it is started with
`Nixie.exe --data-dir <folder>`.

### Detailed logs

A detailed log adds Debug lines: each server request by its path, status, time and size (never its query, headers or
body), each page shown, each key or click that acts, mpv's `v` messages (with no link's query and no header's value),
and the backend at DEBUG. Each line also ends with the class that wrote it and its thread (` {JellyfinClient t7}`).
Every run, detailed or not, starts its log with a `[run]` line: the version, the log level and why, the Windows build,
the display and the themes.

Every run also says two kinds of stop, at Warning:

- `[freeze]` (the app's log): the window didn't answer for a second or more. The line gives how long, the .NET GC's pause
  and collections over it, the memory, the CPU, and the page, the last key or click, the video's state and the work the
  window was doing. One still going at 5 s is said then too. A sleep or standby is never one, and with a debugger attached
  (a break) it is a Debug line. A detailed log adds the shorter hitches (250 ms to 1 s) at Debug.
- `[stall]` (`mpv-backend.log`): playback stopped moving for 2 s or more while it should play. The line gives its kind:
  waiting on the stream, a stuck picture (the sound going on) or a decoder or output hang (the cache full). It also gives
  the cache's state, the frames and the stream's warnings in that play (mpv reads ahead, so a broken connection is often
  logged well before the stop). One still going at 15 s is said then too. Its end (at Information) says how long it
  lasted, and what was done in the minute after it (pause, seek, stop, play again) and whether playback moved again. A
  seek that hasn't finished after 15 s is one too (mpv waits on a silent connection for ever), with its end when it lands.

Neither names a title or anything the server named.

It is on in a dev build (`run-dev.ps1`, Debug), with `--data-dir` or `FLUENTFIN_MPV_DATA_DIR`, with **Settings → About →
Detailed logs**, or with the user environment variable `NIXIE_LOG_LEVEL`:

- `debug`: the detailed log, in any build, release included;
- `verbose`: that and Verbose lines;
- `info`: the usual log, even in a dev build.

While `NIXIE_LOG_LEVEL` is set, the switch shows its choice and can't change it.

The files are in `%LOCALAPPDATA%\Nixie\Logs`, or `<data folder>\Logs`:

- `log<date>.txt`: the app's. A new file each day and at 50 MB, whenever detailed logs are turned on; 34 are kept.
- `mpv-backend.log`: the backend's. The last five runs are kept as `.1` to `.5`, each at most 50 MB.

In use, the two grow by about 5 MB an hour, so a day of a few hours' use costs 10 to 20 MB. All of it stays under
about 2 GB, and nothing is sent anywhere. No line holds a token or a password, but a log names
the server you use and what you watched: never share one with a server's name or address in it.

## Development

Every document, by subject: [docs/README.md](docs/README.md).

- [docs/BRIDGE.md](docs/BRIDGE.md): the protocol between the UI and the backend. This is the contract both sides are
  tested against.
- [docs/UPSTREAM.md](docs/UPSTREAM.md): the upstream commits this is built from, and how to pull updates.
- [docs/KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md): what is open, accepted or not yet verified.
- [docs/JOURNAL.md](docs/JOURNAL.md): the TV journal's design.
- [docs/design/DESIGN.md](docs/design/DESIGN.md): the glass design rules (tokens, glass modes, motion).
- [docs/brand/README.md](docs/brand/README.md): the banner, the social preview and the palette.
- [docs/DESIGN-RULES.md](docs/DESIGN-RULES.md): what every change and bug hunt looks for (speed on big servers,
  standby, device facts, the way up from any page).
- [docs/SHORTCUTS.md](docs/SHORTCUTS.md): every keyboard and mouse shortcut.
- [docs/RELEASE.md](docs/RELEASE.md): how a release is built, verified and published.
- [tools/README.md](tools/README.md): the test harnesses:
  - the off-screen backend suite
  - the bridge smoke test
  - the end-to-end harness against the real backend
  - a fake Jellyfin server
  - an off-screen runner that drives the real app on a hidden desktop and saves screenshots and accessibility scans

Tests: `ui\FluentFin.Core.Tests` and `ui\FluentFin.Tests` (build with `-p:Platform=x64`), and the Python suite under
`backend\tests`.

## About the name

*Nixie, formerly Seaglass and FluentFin MPV.* It is named for the 1950s nixie tube, whose digits glow neon
orange-pink. The repository was `mbustos27/fluentfin-mpv` until 1.7.0; GitHub sends the old links here, and the old
names stay in the history.

Coming from Seaglass 1.1.x or FluentFin MPV 1.0.x: installing the Nixie `.msi` replaces it (pin Nixie to the taskbar
again if you had pinned the old one). The first start copies your old data folder (`%LOCALAPPDATA%\Seaglass`, or
`%LOCALAPPDATA%\FluentFinMpv` when the Seaglass one holds no settings) to `%LOCALAPPDATA%\Nixie` and leaves the old
one in place. Your saved servers and sign-ins come along: the server knows this PC as the same device.

## About the project

Nixie combines [FluentFin](https://github.com/insomniachi/FluentFin)'s WinUI 3 interface with
[jellyfin-mpv-shim](https://github.com/jellyfin/jellyfin-mpv-shim) as its playback engine: you browse in Nixie, and
video plays in mpv inside Nixie's own window. The server sees a single session, Nixie's.

This is a personal project. It is not affiliated with FluentFin, Jellyfin, Silo or mpv. It is tested by automated
suites against a fake server and a local Silo test server, and in daily use against a real Jellyfin server;
[docs/KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md) says what is still unverified.

## Credits and license

GPL-3.0. FluentFin (`ui/`) is GPLv3 (see `ui/LICENSE.txt`), and jellyfin-mpv-shim (`backend/`) is GPLv3 (see
`backend/LICENSE.md` for its own history and credits). The combined work is distributed under the GNU General Public
License v3; see [LICENSE](LICENSE).

Credit for the original projects goes to their authors: FluentFin by insomniachi, and jellyfin-mpv-shim by the
Jellyfin project and its contributors. With mpv's controls, the bar is [uosc](https://github.com/tomasklaen/uosc)
(LGPL-2.1).
The wordmark is set in Monoton by Vernon Adams (SIL Open Font License 1.1).

### The screenshots' films

The screenshots' test library, [tools/ui-harness/fakeserver/showcase](tools/ui-harness/fakeserver/showcase), holds
public-domain films and the Blender Foundation's Creative Commons films, with overviews of our own. A licence covers
the picture; the titles' logos and trademarks on the posters are not covered by it.

<details>
<summary>All 21 files, with their authors, licences and sources</summary>

- **The Beverly Hillbillies (1962)**, episode 1, "The Clampetts Strike Oil": CBS. Public domain (PD-US-not renewed).
  Changes: a frame, cut to 16:9, at its own size (320 x 180) for the episode's still; the test library's player plays
  ten minutes of it, re-encoded without sound, never committed.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Beverly_Hillbillies_Episode_01_The_Clampetts_Strike_Oil.ogv)
- **The Beverly Hillbillies (1962)**, press photo: CBS Television. Public domain (PD-US-no notice). Changes: reduced
  to 600 px wide; for the backdrop, reduced to 1080 px high, in the middle of a dark 1920 x 1080 frame.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Donna_Douglas_in_%22Beverly_Hillbillies%22_%281963_Press_photo%29.jpg)
- **The Cabinet of Dr. Caligari (1920)**, poster: Atelier Ledl Bernhard. Public domain (PD-old-80-expired). Changes:
  reduced to 600 px wide; a copy reduced to cover 640 x 360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Das_Cabinet_des_Dr._Caligari.JPG)
- **Charade (1963)**, still: Stanley Donen. Public domain (PD-US-not renewed). Changes: cut to 16:9, enlarged to 1920
  x 1080.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Charade_1963_Audrey_Hepburn_and_Cary_Grant.jpg)
- **Charade (1963)**, poster: Universal Pictures. Public domain (PD-US-not renewed). Changes: reduced to 600 px wide.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Charade_%281963_poster%29.jpg)
- **The General (1926)**, still: Buster Keaton Productions. Public domain (PD-1923). Changes: cut to 16:9, reduced to
  1920 x 1080.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Buster_Keaton_drives_a_two-man,_railroad_handcar_in_The_General.jpg)
- **The General (1926)**, poster: United Artists. Public domain (PD-1923). Changes: reduced to 600 px wide.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:The_General_%281926%29_-_Movie_Poster_2.png)
- **His Girl Friday (1940)**, poster: Columbia Pictures. Public domain (PD-US-not renewed). Changes: reduced to 600 px
  wide; a copy reduced to cover 640 x 360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:His_Girl_Friday_%281940_poster%29_crop.jpg)
- **The Kid (1921)**, poster: First National. Public domain (PD-1923, PD-scan). Changes: reduced to 600 px wide; a
  copy reduced to cover 640 x 360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:The_Kid_%281921%29_poster.jpg)
- **Metropolis (1927)**, poster: Boris Bilinsky. Public domain (PD-Art / PD-old-70). Changes: reduced to 600 px wide;
  a copy reduced to cover 640 x 360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Boris_Bilinski_-_Filmplakat_f%C3%BCr_Metropolis_restored.jpg)
- **Night of the Living Dead (1968)**, still: George A. Romero. Public domain (PD-US-no notice). Changes: cut to 16:9,
  enlarged to 1920 x 1080.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Night_of_the_Living_Dead_%281968%29_Title_Screen.png)
- **Night of the Living Dead (1968)**, poster: author unknown. Public domain (PD-US-no notice). Changes: reduced to
  600 px wide.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Night_Of_The_Living_Dead_%281968%29_-_Poster.jpg)
- **Plan 9 from Outer Space (1957)**, poster: Distributors Corp. of America. Public domain (PD-US-not renewed).
  Changes: reduced to 600 px wide; a copy reduced to cover 640 x 360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Plan_9_Alternative_poster.jpg)
- **Sherlock Jr. (1924)**, poster: author unknown. Public domain (PD-1923). Changes: reduced to 600 px wide; a copy
  reduced to cover 640 x 360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Sherlock_jr_poster.jpg)
- **A Trip to the Moon (1902)**, still: Georges Méliès. Public domain (PD-old-80-expired). Changes: cut to 16:9,
  reduced to 1920 x 1080.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Melies_color_Voyage_dans_la_lune.jpg)
- **A Trip to the Moon (1902)**, poster: Georges Méliès (sketch for the poster). Public domain (PD-old-70-expired).
  Changes: reduced to 600 px wide.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Voyage_dans_la_Lune_affiche.jpg)
- **Big Buck Bunny (2008)**, poster: (c) copyright 2008, Blender Foundation / www.bigbuckbunny.org. [CC BY
  3.0](https://creativecommons.org/licenses/by/3.0/). Changes: reduced to 600 px wide; a copy reduced to cover 640 x
  360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Big_buck_bunny_poster_big.jpg)
- **Sintel (2010)**, poster: © copyright Blender Foundation | durian.blender.org. [CC BY
  3.0](https://creativecommons.org/licenses/by/3.0/). Changes: reduced to 600 px wide; a copy reduced to cover 640 x
  360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Sintel_poster.jpg)
- **Spring (2019)**, poster: © Blender Foundation | cloud.blender.org/spring. [CC BY
  4.0](https://creativecommons.org/licenses/by/4.0/). Changes: reduced to 600 px wide; a copy reduced to cover 640 x
  360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Spring2019PillarPosterBlender.jpg)
- **Sprite Fright (2021)**, poster: (CC) Blender Foundation | studio.blender.org. [CC BY
  4.0](https://creativecommons.org/licenses/by/4.0/). Changes: reduced to 600 px wide; a copy reduced to cover 640 x
  360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Sprite_Fright-movie_poster.jpg)
- **Tears of Steel (2012)**, poster: (CC) Blender Foundation | mango.blender.org. [CC BY
  3.0](https://creativecommons.org/licenses/by/3.0/). Changes: reduced to 600 px wide; a copy reduced to cover 640 x
  360 (16:9) and blurred, as a backdrop.
  [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Tos-poster.png)

</details>
