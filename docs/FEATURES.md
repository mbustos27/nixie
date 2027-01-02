# What Nixie does

Everything Nixie adds to [FluentFin](https://github.com/insomniachi/FluentFin)'s interface and
[jellyfin-mpv-shim](https://github.com/jellyfin/jellyfin-mpv-shim)'s playback, moved here from the README. What
changed in each version is in [CHANGELOG.md](../CHANGELOG.md); every key is in [SHORTCUTS.md](SHORTCUTS.md).

- **Four layouts to choose from** (1.3.0), in Settings → Appearance, switched at once with your place kept:
  **Drive-in** (the default for new installs: a drive-in at dusk with nixie-tube numbers and marquee boards),
  **Cinematic** (the artwork first: a full-window hero, 16:9 stills, a floating glass bar), **Editorial** (a
  magazine for a big library: big type, more titles per screen, details that open in place) and **Classic** (the 1.2
  layout, where upgrades start). Each lays out Home, the series, season, film and episode pages, Library, the
  player's controls and the sign-in screen its own way.
- **The desert-sunset look.** Deep plum glass with a hot-pink accent (pale peach and crimson in the light theme) on
  the top bar, search, menus, tooltips, dialogs and page sections, over a dusk scene of a striped sun and desert
  hills; the app's name glows like a nixie tube on the sign-in card. Posters and artwork stay solid. Settings →
  Appearance → Glass: **Automatic** (follows Windows' transparency, animation and high-contrast settings), **Full**,
  **Reduced** (no motion) or **Solid** (no translucency). One set of buttons (six kinds, two sizes) everywhere. The
  design and the research behind it: [docs/design/DESIGN.md](design/DESIGN.md).
- **Palettes for each theme** (1.14), in Settings → Appearance → Palette: four looks for a theme's backgrounds,
  panels, glass and borders, its own first. Classic: Plum, Charcoal, OLED black, Slate. Drive-in: Sunset, Dusk,
  Diner, Midnight. Cinematic: Velvet, Noir, Sepia, Steel. Editorial: Rose, Paper, Ink, Graphite. Each has a light
  side too, every text keeps its contrast, each theme keeps its own pick, and the accent color works with all of
  them. Posters, pictures and the player stay as they are.
- **A top bar, no side rail.** Home, your libraries and the libraries you add are tabs in the window's one
  bar, with search and the Account menu (where Settings and the Journal are). A narrow window folds the tabs into one menu.
- **Home, item pages and the player, redesigned.**
  - **Home:** a hero of up to five items new to you that never autoplays trailers, poster rows whose cards lift on
    hover, and a Continue watching row you can clean up (remove an item with Undo, or hide what you have not played
    for a month or more). 1.14: one "New films" and one "New shows" row, the newest of every film or show library
    together, newest first, a show by its newest episode and a title in two libraries once (See all lists all of
    them; a library of another kind keeps its own "New in" row, and Settings > Home > "A New in row for each
    library" brings one per library back). The best Made by Nixie row made
    from what you watched comes right after Continue watching and Up next (one made while Home is open moves there on
    the next visit, so no row jumps), and its first title you haven't seen is the hero's first slide (Drive-in: after
    the title under way; Editorial: when its hero isn't resuming one), saying why ("Made by Nixie · More like Heat").
    On Silo the profile's layout there wins: Silo's own Recently added row, where it is on Home, stands for New films
    and New shows (they show when it isn't there), the New rows come in its order, the row from what you watched leads only
    where the profile puts Because you watched above the rows under it, and Silo's rows take places of Home's Nixie rows
    (the row from what you watched keeps its own).
  - **Libraries:** one scrolling grid with Sort (it says its direction in words), Filter (check boxes with counts),
    a one-click Unwatched switch, a row of the filters on with their crosses, an A–Z jump, type-to-jump and small,
    medium or large posters or a list (1.4.0: the same in every layout). Each library keeps its sort, view and filters
    on this PC, after a restart too (the filters since 1.13).
  - **Collections and playlists** (1.4.0): a page of their own in every layout, in the collection's or playlist's
    own order, with Play or Resume on the first unwatched, Shuffle and Hide watched; a film's page says which
    collections it is part of. A direction button next to Order (1.8) reverses whichever order is chosen ("Newest
    first" or "Oldest first", "A to Z" or "Z to A"), on the Collections page's See all too, and is kept through Back,
    Forward and R.
  - **Item pages:** a full-width backdrop with the title's logo, info chips (year, rating, runtime, resolution, HDR,
    audio), and Play as the one highlighted action.
  - **The player's own controls:** on a dark gradient, with Skip intro/credits, Previous and Next, a Next episode
    countdown near the end, speed (0.5–2×), subtitle timing, and a subtitle **Text size** slider (50–200 %,
    remembered).
- **Around the video** (1.15 to 1.20), with Nixie's own controls.
  - **Previews on the seek bar** (1.15): point at the bar or drag it to see the time, with a picture when the server has
    one. **Settings → Playback → Make previews when the server has none** (off by default) makes them on this PC for Jellyfin
    files that play directly, over a second connection to the server.
  - **"Still watching?"** (1.15): after 3 episodes in a row, or 2.5 hours without a press, Nixie asks before the next
    episode. **Ask if I'm still watching** turns it off.
  - **Mini player** (1.18): **P**, or **Mini player** beside Full screen, makes the video a small window that stays on top of
    your other apps. Drag it by its top edge, or drag any side to resize it (1.21); it keeps the video's shape. **T** goes through
    Small, Medium, Large and your own size, and **Settings → Playback → Mini player size** picks the one it opens at. Esc, B, P, F
    or **Back to full** bring the big window back as it was.
  - **Chapters** (1.18), from Jellyfin or Silo: Drive-in's seek bar has a bulb for each, lit once you pass it, and Editorial
    lists them while the video is paused (click or Enter to jump).
- **What's new** (1.21).
  - **Shuffle:** in a show's or a season's menu, and in the toolbar of a film or show library. It plays what you haven't
    watched, up to 100 titles, without two episodes of one show in a row while another show is left. A library of shows
    takes up to 8 of its shows each time.
  - **Calendar**, in the Account menu: what came out in the last 14 days and what comes in the next 60, by day. A season out
    at once is one line, and a title the library doesn't have yet says so. On Silo it shows films only.
  - **On your other devices:** a row on Home with what you play on each of your other devices. **Continue here** starts it
    at the same place; the other device keeps playing. The row is read again every 30 seconds while Home is on screen.
    Jellyfin only.
- **Start over** (1.26): in the menu of a show's page, and in a season's menu, to watch it again. Every episode of it
  is unwatched and its resume points are gone; **Undo** is there for 30 seconds, in the notice and in the same menu, and puts back
  what each episode was at. An episode you watch in between stays watched. An Undo cut off when Nixie closes is finished at the
  next start. On Silo, Undo brings back watched marks and resume
  points, not play dates or counts.
- **Friends and Watch together** (1.19, beta).
  - **Friends**, a tab in the top bar that says how many things wait there. One switch, off by default, turns it on, on the
    page or in **Settings → Other devices**; a line beside it says what its server can see, and **Details** has the rest.
    What it contacts: [PRIVACY.md](../PRIVACY.md).
  - **Friends' cards:** each friend's initial, name, and Online, Away or Watching, with the picture, title and episode of
    what they watch when they share it. **Watch together**, **Suggest** (find a title by typing, add a note) and a **…** menu
    with **Remove**, which has an Undo. One or two friends are large, with the title's wide
    picture behind them while they watch; more stand in columns. In a wide window what friends sent is beside them.
  - **Adding:** **Add a friend** opens one panel: your name, your link to copy, and a box for a friend's link or code. A
    friend's link asks "Add Sam?" and shows their key, and it takes a yes on each side. People asking to be added are
    cards at the top. The 1.19 code is under **More options**.
  - **Suggestions** come in on their own, also after you were away. On the page each title is a poster with its sender and their
    note under it, **Play** on it, or a line that it isn't in this library; Home shows the ones this library has as **Suggested by friends**.
    A title's menu has **Suggest to a friend**.
  - **Our list:** films and shows you and a friend both want to see. **Add to our list** is in a title's menu and on a suggestion;
    your friend is asked once and says yes, and then you both change it. Each poster says who added it, or that it isn't in this
    library, and has **Watch together** (a film) and **Remove**, with an Undo. It is kept while one of you is away. With more than one
    friend, each has a list of their own. **Leave this list** is in its **...** menu.
  - **What a friend sees of you:** a new friend's card asks once, with nothing marked: Nothing, Online status, or What I'm
    watching. Until you answer they see nothing, and the choice stays on the card, to change at any time. A title is named only when it has an
    id every server shares, and on your side only as far as the profile's age limit goes. No position and no history are
    shared, and at most 16 friends. Choosing Nothing, removing the friend, or turning Friends off takes it back from the
    server. Sleep, going offline and closing Nixie stop it.
  - **Watch together:** **W**, the player's More menu, a title's menu or the Friends page starts a party or joins one from an
    invite. Pause, play and seek stay in step. An invite is signed, works once and runs out after 30 minutes. On Jellyfin a
    party can use the server's SyncPlay groups instead. With mpv's own controls, a party's commands aren't applied.
  - **One-click invites** (1.23), with Friends on: pick a friend and press **Invite**; each friend's card on the
    Friends page has **Watch together** too, in front of its **...** menu. Removing a friend takes back an invite that is out
    to them and ends a party with them, and so does turning Friends off. Your friend gets a card with **Join** and **Not now**, and nothing is joined before
    Join. Nothing is copied or pasted, and Nixie picks the connection: directly between the two PCs when Direct link is on
    and works, else through Nixie's relay, which can't read what is sent. An invite made from a title or the player opens
    that title for your friend when their library has it. The player shows who you watch with, and **Leave**. The
    address, port and pasted codes are under **Connect another way**. More: [WATCH-TOGETHER.md](WATCH-TOGETHER.md).
  - **Direct link** (1.20), in **Settings → Other devices → Friends, advanced**, off by default: you send an invite, your friend sends back an
    answer code, and the two PCs connect through both routers with no port to open. The link is encrypted, the invite lasts 10
    minutes, and both need Nixie 1.20. Some networks block it; **Test my connection** says what to expect. What it contacts:
    [PRIVACY.md](../PRIVACY.md). What it protects: [WATCH-TOGETHER.md](WATCH-TOGETHER.md).
- **Skipping** (1.1 to 1.6).
  - Skip intro and Skip credits come from the server's segments, from the file's chapters (Intro, Opening, Recap,
    Credits, Ending…) when the server has none, from an intro you skipped by hand earlier in the season, and, if you
    turn it on, from **Settings → Look up intros online** (TheIntroDB and AniSkip get the show's public id, the
    season, the episode and its length).
  - **Skip the parts a show repeats** (1.6): Shift+S marks the part you just jumped over, and Nixie offers "Skip
    extra" there in every episode of the show. Skip the same part in two episodes and Nixie asks "Skip this every
    episode?". The skip lands on the cut: the nearest black frame or silence within a few seconds.
  - **Settings → Playback** has "Learn skips from my seeks", "When a show has a skip rule" (a button, or skipped by
    itself) and the list of skip rules, with Forget for each rule, each show, and all.
- **Collections made by Nixie** (1.6; fewer and better in 1.7.3; picked for the week in 1.8), from the server's
  libraries, on this PC (nothing is sent anywhere): franchises (two or more films TMDb puts in one collection),
  keywords, "Acclaimed, not seen yet" (the best 20 titles you haven't watched, weighted by how much backs each rating),
  "Under 90 minutes" (films of 60 to 90 minutes you haven't watched, best first), shows you left over a month ago, and
  Halloween or Christmas in season. A title counts once however many files or libraries hold it. There are no
  collections of directors, actors, studios, networks, decades, countries or genre pairs; a library's filters keep its
  decades, genre mixes and countries. They share one Collections page with the server's collections and playlists, open
  like any other, and **Save as playlist** copies one to the server as a private playlist when you press it.
  - **Tonight's pick** (1.16) opens the Collections page: one title you haven't watched, with Play, Details and Another, and
    rows of more unwatched titles below, new each day. On Silo they follow the episodes you watched and how lately.
  - **This week** (1.8): ten collections or fewer, first under Made by Nixie, picked so that no two are near copies,
    none is too small or too broad and no kind takes more than two. The same all day; some turn each day, themes each
    week. Home shows two of them (three with Settings > Collections > Made by Nixie on Home > "A third row of picks";
    "This week's picks" turns them off there), then Unfinished series: since 1.13 the one made from what you watched
    first, after Up next, the others after New films and New shows. A category joins them when what you watched
    points at it (1.13).
  - **Picks tied to what you finished** (1.8): a film, show or anime you finished (a show at 90 % of its episodes) or
    made a favorite brings "Next in <franchise>" (from the next film), "More like <title>" (titles that share its rarer
    traits, not just a genre) and "More from <person>" (its director or one of its three leads, with five or more
    titles here you haven't seen). Each holds for three days; with nothing finished, none show. Each kind has its
    switch in Settings > Collections > Made by Nixie collections; with More from and Spotlight off, Nixie doesn't read
    the titles' people.
  - **The weekly Spotlight** (1.8): from Monday to Sunday, one director, lead actor or studio with a house style (Studio
    Ghibli, Pixar, A24 and 27 more) with well-rated titles on the server, five or more of them not watched, the best of
    those first.
  - **Every tile says why it's there** (1.8): one or two facts, how many titles are here and how many you haven't
    watched, and an end date when there is one ("TMDb keyword “heist” · 5 films, none watched"). With Wikidata's awards
    on, up to two award badges ("Best Picture winner"). Narrator reads all of it. A pin that has moved on (last week's
    Spotlight) stays in Saved, made again where Nixie can, or marked "Ended" with a way to unpin it.
- **Collections 2: Made by Nixie learns from what you watch** (1.9):
  - **More like, for what you're watching:** one row for each show you watched 3 or more episodes of, or finished, in
    the last 30 days, and each film you finished, newest first, up to six. Titles count as alike only when they share
    more than a studio or network, and the reason says what they share.
  - **Categories:** named categories of films and shows ("Crime Dramas from the 1970s", "BBC Sitcoms Made Since 2000").
    They're made on this PC from the server's genres, networks, decades, countries and keywords, and for shows from what
    each summary says. Summaries are read once, on this PC.
    - The Collections page's **Categories** row picks about 12 for the week from what you watch. Each names up to two
      of your titles inside. A category made of a genre, a network or a decade alone shows only with two or more of
      your titles inside. Up to six of your categories stay from week to week.
    - **See all** shows the categories your watching supports, plus one to explore, best fit first and the same all
      week; A to Z is a click away.
    - Holiday categories show only in their season: Christmas from November 20, Thanksgiving from November 1.
    - **Settings > Collections > Categories** turns them off, which also stops the summary reading and deletes what it
      found.
  - **The weekly Spotlight follows your taste:** drawn from the directors, actors and studios nearest what you've
    played, and none comes back within 8 weeks.
  - **Franchises** open on the ones in progress, then the ones you haven't started, then the ones you finished.
  - **Fairer rankings:** brand-new titles and concert films no longer lead Acclaimed on a handful of ratings, and shows
    aren't ranked below films for having no critics' ratings.
  - **Big servers:** Nixie reads the whole library of a server at most once a day; other starts, and R, read only what
    changed (13 requests where it made about 200 on a server of 190,000 titles).
  - **Scrolling:** the Collections page moves a full step per wheel notch at any speed, and Page Down works.
- **Discover** (1.7): **Settings → Look up lists online**. 1.13: TMDb's names and Wikidata on from the start (said once
  on Home, with Turn off); Trakt and TMDb trending off until you turn them on, there or on the Collections page. Award winners and
  finer genres from Wikidata, franchise names from TMDb, and what's trending on Trakt and TMDb, each matched to your
  libraries on this PC: an Awards row and Trending, Popular, Most anticipated and Box office rows on the Collections
  page, and "Trending on this server" on Home (1.8; it was "Trending in your library"). Each source has a "What is
  sent" card: a request for a public list, the same for everyone, with Nixie's name and version; never the server you
  use, your account, libraries or what you watch. Details: [PRIVACY.md](../PRIVACY.md).
  - **Three more lists for Home** (1.19), each off until you turn it on: what airs this week (TVmaze), trending anime
    (AniList), and a list of your own from MDBList, with your own key. Home shows one row, from the first list that has
    titles in this library.
- **The way up from an episode** (1.7): an episode shows its show and its season over its title ("Shows › What We Do
  in the Shadows › Season 3"), each a button that opens that page, and a season shows its show, in every theme and
  however you got there.
- **Mouse and keyboard.**
  - Mouse buttons 4 and 5, Alt+←/→ and the keyboard's Back and Forward keys go back and forward between pages.
  - Back to a page you just left (1.7.5) shows it as it was, at once: its items, how far down it was, the card you left
    from, its Order and Hide watched. A title you marked watched or a favorite meanwhile shows so, and the page checks
    the server behind it only when something may have changed (search results too; a library waits for R). A big
    library left before all its titles came reads on from where it stopped. R still loads it again.
  - Shortcuts everywhere: search (Ctrl+F or /), Settings (Ctrl+,), and the usual player keys (Space/K, J/L, ←/→, M,
    C, V, B, F, 0–9 and more).
  - Recent searches (1.13): click into the empty search box, or press Down in it, for your last eight searches on this
    server, with **Clear recent searches** under them. They stay on this PC.
  - A gamepad (1.12.2, 1.13): A, B, Y and Menu (and X while a notice offers Undo) do what the footer's hints say on
    every browsing page; the hints show while you use the gamepad and go at the next mouse move or key. In the player (1.22), X turns subtitles
    on or off, as C does.
  - Press **?** or **F1** (or Settings → About → Keyboard shortcuts) for the full list, or see
    [docs/SHORTCUTS.md](SHORTCUTS.md).
- **mpv playback through jellyfin-mpv-shim.** The player is "mpv" (the default). The shim runs headless in a *bridge
  mode*. It takes care of PlaybackInfo and the transcode decision, track selection, trickplay and skip-intro, and
  reports progress to the server. FluentFin talks to it over a stdio JSON-lines protocol
  ([docs/BRIDGE.md](BRIDGE.md)), and mpv draws inside FluentFin's player page.
- **A polished mpv bar.** By default the bar is [uosc](https://github.com/tomasklaen/uosc) in FluentFin's look, with
  the shim's own bar as the fallback. It shows the series and episode title, fills the seek bar in your accent
  color with trickplay previews, offers previous, next and a Skip Intro button, keeps subtitles above the bar,
  takes FluentFin's keys (k, j/l, arrows, s, Shift+N/P), and the mouse wheel changes the volume.
- **Nixie's own player controls (the default).** With Settings → Playback → Player controls → Nixie, libmpv renders
  in-process into a WinUI composition swap chain, and Nixie draws its own controls over the video: seek, play/pause,
  ±10/30 s, Skip intro/credits (button and S key), next episode, volume, audio and subtitle menus (with text size),
  full screen, and auto-hide. This mode needs libmpv: the release includes it, and a source build needs it in
  `vendor\libmpv` (see `vendor/libmpv/VENDORED.md`). When libmpv cannot load, Nixie falls back to mpv's controls and
  says so.
  - **Subtitle timing** (1.2; one name, a 1 s step and Reset timing in every theme since 1.22): in Audio and subtitles,
    "0.1 s" and "1 s" earlier or later (Z and X; with Shift, a second), shown in words ("1.5 s later"), and Reset timing.
  - **Sync subtitles and Find subtitles** (1.21; named so since 1.22, they were one "Subtitle tools" button): each opens
    the panel over the video at its part.
    - **Sync subtitles:** press "I hear it" as a line is said and "I see it" as the same line shows, in either order; or press
      "I hear it" and pick the line from the list. Reset timing takes it back.
    - **A file that drifts:** sync two lines 10 minutes or more apart. When the file was made for another frame rate
      (23.976, 24 or 25), the subtitles follow the video to the end.
    - **Find subtitles:** the server's own search, best match first. A Jellyfin account needs leave to manage
      subtitles; on Silo it says "Not available on Silo". A subtitle found is there the next time you play the title.
    - The timing lasts for the title and track playing. Picture subtitles (PGS, DVD) have no list of lines, but the two
      buttons work.
  - **Settings → Playback → In the player** (1.13) has a switch for each thing these controls do by themselves, all on
    by default: a double click on the video for full screen (off, it counts as one click), a click on the video to
    pause or play (off, it only shows the controls), the mouse wheel for the volume (the one switch that also reaches
    Windows Media Player), the controls hiding while playing (after 2, 3, 5 or 10 seconds; off, they stay on screen: the
    gamepad's B hides them only once the D-pad has moved onto them, and otherwise does what it always does, leaving full
    screen and then the player) and the mouse pointer hiding with them. F, Space, K, the arrows and the buttons work
    either way.
- **A TV journal.** A Serializd-style diary of what you watched, kept locally in SQLite, one journal per server and
  user.
  - Episodes are logged automatically when they're watched to the end, and synced from Jellyfin's played state (with
    exact dates when the Playback Reporting plugin is installed).
  - Each entry can have a half-star rating, a review and a rewatch flag.
  - You can filter entries and export them to CSV or JSON, and Undo a delete (1.19).
  - Ratings are sent to Jellyfin only if you turn that on.
- **Home shows what it has at once.** The libraries list is cached per session, rows are requested in parallel with a
  placeholder each, and the last Home page is saved and shown at once on the next start while the rest fills in as it
  arrives. On a first start, Home's first Made by Nixie row comes from the first titles the index reads, about a second
  after Home opens on a library of 25,000 titles (1.8), and the rows from the whole library take its place.
- **Clearer states.** A loading screen with Cancel, plus error and empty states with Try again on Home, libraries,
  item pages, Search and the server page.
- **Updates, checked on by default** (1.5). Nixie asks GitHub only for its latest release: when it opens, every 4
  hours while it stays open, and when you come back to it after an hour or more away. An installed copy downloads a
  new version in the background (not on a metered connection) and checks it against its `.sha256` and the digest
  GitHub keeps; **Restart to update** installs it quietly and opens Nixie again on the page you were on, and
  **Install when I close Nixie** does it as you close. A portable copy shows each new version with a link to its
  release page. **Settings → Updates** names every step as it happens, and its **Check for updates** turns the
  checks off.
- **Settings in titled groups,** Appearance first and About last, with **Find a setting** (1.13) at the top: type a
  word and only the settings that have it show. Since 1.23 Home's switches have a group of their own (**Settings → Home**:
  hiding old Continue watching items, shows you're rewatching, a New in row for each library, the letter keys), Playback
  starts with the quality and keeps everything about skipping under one **Skipping** heading, Find a setting also reads the
  switches inside Collections' lists ("Spotlight", "Franchises") and opens the list it found one in, and SyncPlay says it
  isn't available on Silo. Audio and subtitle language are your Jellyfin user
  settings. On Silo (1.21) each says where its value comes from: this PC, your Silo profile or the default; a change stays on
  this PC until **Save to Silo profile**. The skip prompt and wheel volume are kept on this PC. **Settings → About** has the version and the
  license, Keyboard shortcuts, Report a problem and Contribute; **Settings → Integrations** opens Jellyseerr.
- **Server administration that asks first.** Restart, Shut down and every delete ask by name before they act.
- **Item menus that only offer what works.** The More menu lists only entries that do something; the editing tools
  (metadata, images, identify, refresh) are shown to server administrators only. **Delete** asks first and names the
  item, and removing a server or a saved sign-in names it too; Cancel is the default.
- **Keyboard and screen-reader work.**
  - Rows, season pages' episode lists and library grids are one Tab stop each, and Tab comes back to the card or
    episode you left; the arrow keys, Home/End (and PageUp/PageDown in a grid) move inside them, and Up/Down leave
    them for what is above or below.
  - 1.7.4: every row reaches its last card: with the mouse over a row, arrows show at its ends (each only while there
    is more that way); Shift+wheel, a tilt wheel, a touchpad's sideways swipe and a drag move it, and so does the plain
    wheel once the page can't scroll further. A gamepad's D-pad moves along it and its shoulder buttons page it. Cast &
    crew is a row of keyboard stops too, each name kept within its photo (the whole of it in the tooltip and Narrator).
  - An episode is one stop: Enter plays it, and the Menu key or Shift+F10 opens its menu.
  - Narrator reads each card by name with its place ("12 of 320"), each episode as "S1 E4 Title, watched", every
    icon button has a name, and an item page's title logo is read as its heading.
  - Item pages offer "Resume at…" and "Play from start".
  - Long text wraps, with Show more.
  - Colors follow high-contrast themes.
- **Check speed** (1.21), in **Settings → Playback**: measures the connection to the server for up to 12 seconds and suggests a
  quality. It changes nothing until you press **Use at home** or **Use away**.
- **Memory you can limit** (1.17), in **Settings → Memory**. **Memory limit** is the size Nixie tidies up to: Auto (an eighth of
  this PC's memory, from 512 MB to 2 GB), 512 MB, 1 GB, 2 GB or No limit. It is a goal: nothing is closed or paused to meet it.
  **Video buffer** keeps up to 150 MB of the video ahead, or 75 MB with Small, from the next video on. With 25,000 titles,
  Nixie idles at about 233 MB (1.15.1; it was 451 MB).
- **Report a problem** (1.15), in **Settings → About**: opens the form on GitHub with the Nixie, Windows and server versions
  filled in. **Save a log for this report** makes a copy without addresses, names or tokens. Nothing is sent for you.
- **Sign-out feedback.** Signing out shows progress, playback stops cleanly first, and nothing can start playing
  during a sign-out.
- **Less waiting at start and at the first Play.**
  - The window appears before the automatic sign-in finishes and says "Signing in to …".
  - The mpv backend starts when you first open an item page (1.15.1), so Play has less to wait for. With mpv's controls the
    backend also opens mpv ahead of time. With Nixie's own controls (the default), the in-app mpv starts at the first
    Play.
  - The Flyleaf engine and the Windows player's codec check run only when those players are used.
  - Start-up and play timings are written to the log as `[perf]` lines.
