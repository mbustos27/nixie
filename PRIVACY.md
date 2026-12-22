# Nixie's privacy policy

*Last updated for Nixie 1.20 (December 2026).*

Nixie is a free, open-source (GPL-3.0) Windows app for watching films and shows from a Jellyfin or Silo server. It has no account of its own, no
analytics, no telemetry and no crash reporting. **Nixie collects nothing about you.** What it keeps, it keeps on your PC,
in Nixie's data folder (`%LOCALAPPDATA%\Nixie`), and on the server you use.

## What leaves your PC, and where it goes

- **The Jellyfin or Silo server you use.** Nixie signs in to the server you choose and plays from it. The
  server belongs to whoever runs it; Nixie sends nothing about it anywhere else.
- **GitHub, for updates** (on by default; **Settings → Updates → Check for updates** turns it off). Nixie asks GitHub for
  the latest Nixie release when it opens, every 4 hours while it stays open, and when you come back to it after an hour or
  more. When there is a newer one, an installed copy downloads its installer and checksum from GitHub (github.com hands the
  download to GitHub's file host, `release-assets.githubusercontent.com`) in the background; a portable copy only opens
  the release page. Nothing else is sent to GitHub for updates.
- **YouTube, for trailers**, when you play one.
- **TMDb, for trailers the server doesn't list** (on by default; **Settings → Playback → Look up trailers on TMDb** turns
  it off). Only when you press Trailer on a film or show that the server gives no trailer for, Nixie asks TMDb
  (`api.themoviedb.org`) for the title and its videos. It sends the title's TMDb ID, whether it's a film or a show, and
  the languages it looks for (Windows' display language, then English, then the title's original language), with Nixie's
  TMDb key in the request's `Authorization` header (your own token only if this copy of Nixie has no key or TMDb refused
  it). Nothing is sent when a page shows the Trailer button. Nixie keeps TMDb's answer in memory for up to a day and
  forgets it when it closes. The trailer it finds plays from YouTube, as above.
- **Look up intros online** (off until you turn it on, in Settings or on the player's one-time offer on an episode with
  no intro times): TheIntroDB, AniSkip and arm.haglund.dev get the show's public id, the season, the episode and its
  length. Nothing else.
- **Look up lists online** (1.13: TMDb's export files and Wikidata on by default, with no key and the same files for
  everyone, and Home says so once with Turn off; Trakt and TMDb trending off until you turn them on, in Settings or on
  the Collections page's offer): see below.
- **Friend inbox** (from 1.21, off until you turn it on, in **Settings → Other devices** or when you say yes to a friend's
  link): lets friends send you suggestions and watch invites while you are offline. See "Friend inbox" below.
- **Jellyseerr**, only if you set up your own Jellyseerr server in **Settings → Integrations**, and only when you open its
  page there. Nixie then talks to that address only: it signs in there with your Jellyfin user name and password (saved
  on this PC, encrypted for your Windows account), reads and approves or declines the requests on it, and reads the
  details of a requested film or show. Its posters come through your Jellyseerr's own image proxy, which fetches them
  from TMDb for you; Nixie doesn't ask TMDb for them.

- **TVmaze, AniList and MDBList** (1.19; each off until you turn it on, in **Settings → Look up lists online**), at most
  once a day while on. None is told which server you use or what is in your library; matching is done on your PC, and the
  lists are kept in memory only.
  - **Airing this week (TVmaze)** asks `api.tvmaze.com` for the same schedule everyone gets.
  - **Trending anime (AniList)** asks `graphql.anilist.co` for trending anime, and `raw.githubusercontent.com` for a public
    file that matches anime ids.
  - **Your MDBList list** asks `api.mdblist.com` for the list you name, with your own MDBList key. MDBList takes the key in
    the request's address, so MDBList can tell the request is yours. Nixie stores the key encrypted for your Windows account
    and masks it in its logs; **Remove** forgets it.
- **Friends** (1.19). With the friend inbox off, Nixie sends nothing: a friend code or a suggestion is text that you copy and give to your friend
  yourself. A friend code holds the name you chose and a public key. A suggestion holds the titles you picked, their public
  ids and your note. Friends, suggestions and your key are kept on this PC, the key encrypted for your Windows account.
- **Watch together** (1.19, beta), only when you start or join a party. While it runs, your friend's PC gets the name on
  your Friends page, the position, whether the video is paused, the speed and the title's public id.
  - **Through the Jellyfin server's SyncPlay,** these go through that server, under your account name there.
  - **With an invite and an address you type,** the two PCs talk directly, so each sees the other's IP address. This link is
    signed but not encrypted: someone on the network path could read what is sent.
  - **Open a router port for Watch together** (off by default) asks only your own router.
- **Direct link** (1.20; off until you turn it on, in **Settings → Other devices**). To find out how your friend can reach
  this PC, Nixie asks public STUN servers what address they see. They are Google's (`stun.l.google.com`) and Cloudflare's
  (`stun.cloudflare.com`) unless you edit the list. Nixie asks when you make or answer a direct invite, every 15 seconds
  while an invite waits, and when you press **Test my connection**. They see your IP address and port, and are sent nothing
  about you, the server or what you watch.
  - **The codes you exchange** list this PC's network addresses, home network and VPN included, so give them only to your friend.
  - **The link itself** goes straight between the two PCs and is encrypted. While the switch is off, nothing is contacted.

Every service you reach sees your PC's IP address. That can't be avoided, and services keep it in their logs by their own
rules.

## Look up lists online

These sources give Nixie public lists: trending titles, award winners, finer genres and franchise names. Nixie
downloads each **whole public list**, the same list everyone gets, and matches it against your library **on your PC**.

**What is sent:** the list's fixed address (the same for every Nixie user), a User-Agent naming Nixie, its version and
its GitHub page, the key the source needs (below), and your IP address.

**What is never sent:** a title, an id or a name from your library, how many titles you have, anything you watched, the
server's address, or your account. Which lists Nixie asks for, and when, depends only on the switches that are on,
never on what is in your library.

| Source | What Nixie reads | Key sent | Nixie's own copy (public lists, not your data) |
|---|---|---|---|
| **Trakt** (`api.trakt.tv`) | Trending, popular and most anticipated films and shows, and the US box office | Nixie's own Trakt Client ID, which identifies the app, not you | Nixie keeps its own copy of these public lists. Refreshed every 6 hours (the box office daily, and after its Monday update); the last copy is used for up to 24 hours if Trakt can't be reached. |
| **TMDb trending** (`api.themoviedb.org`) | Trending films and shows this week | Nixie's own TMDb key (or yours, if you enter one) | Nixie keeps its own copy of these public lists. Refreshed daily; the last copy is used for up to 7 days if TMDb can't be reached. |
| **TMDb export files** (`files.tmdb.org`) | Franchise (collection) names and keyword names | None | Nixie keeps its own copy of these public lists. Refreshed weekly; the last copy is used for up to 6 months if TMDb can't be reached. |
| **Wikidata** (`query.wikidata.org`, or the endpoint you choose) | Award winners and nominees, and finer genres | None | Nixie keeps its own copy of these public lists. Refreshed weekly; the last copy is used for up to 60 days if Wikidata can't be reached. |

Settings' "What is sent" card for each source says the same. Nixie never shows a copy past its limit, and deletes it then
(when it next reads it, and at every start).

- **No sign-in, ever.** Nixie never signs you in to Trakt, never asks for a Trakt account, and never sends Trakt what you
  watch. Nixie uses Trakt but is not endorsed or certified by Trakt.
- **No pictures from TMDb or Trakt.** Nixie matches the lists only; every poster you see comes from the server you use.
- **TMDb's key.** Nixie's own TMDb key is built into the release, so TMDb trending works without one of yours. If you
  enter your own token in Settings, Nixie uses it instead; it is stored encrypted with Windows (DPAPI), so only your
  Windows account on this PC can read it. Either is sent only to `api.themoviedb.org`, in the request's `Authorization`
  header: never in an address, and never written to a log.
- **What matched** (which of your titles are on a list) is worked out on your PC, kept for that server and user only, and
  forgotten when you sign out.
- Nixie's logs stay on your PC. They never contain a TMDb key or token, or Nixie's Trakt Client ID. **Settings → About →
  Detailed logs** keeps a fuller log, on this PC too: each request to the server by its path only, never its query,
  headers or body (README, "Detailed logs").

## Friend inbox

*From 1.21. No earlier Nixie contacts this server.*

**Off until you turn it on.** Friend inbox lets friends send you suggestions and watch invites while you are offline. While it is on, Nixie keeps
a connection open to a small server run for Nixie (a Cloudflare Worker), and when that fails it asks every 30 seconds whether
anything arrived. While it is off, Nixie never contacts that server.

- **What is sent:** suggestions, watch invites and "I added you" notes, each encrypted on your PC so that only that friend's
  Nixie can read it; your inbox's public key, the time and a signature on every request; and your IP address, which
  Cloudflare sees.
- **What the server can see:** which key wrote to which key, when, about how long the message is, and
  when your Nixie is connected. It can't see
  names, titles or notes. To stop floods, each inbox counts the day's messages by sender and by network address. It keeps
  the counts under scrambled marks, not the key or address, and deletes them when the day is over. Nixie never sends it the media server's address, your account or what you watch.
- **How long it stays:** a message is deleted when your Nixie has read it and saved it, or after 30 days.
- **What stays on your PC:** your inbox's private key (encrypted for your Windows account) and the names and public keys
  of the people you added, removed, turned down or haven't answered.
- **Your friend link** holds the name you chose and your public key. Whoever has the link can ask to be added, so send
  it only to friends. Nobody is added until you say yes. In a web link, that part comes after the `#`, which browsers
  don't send to the site.

## How to stop

Turn the source off in **Settings → Look up lists online**. Nixie stops asking it at once and stops showing its rows;
turning Trakt or TMDb trending off also deletes the lists Nixie saved from it. **Remove** next to the TMDb token forgets
your token, and **Remove** next to the MDBList key forgets that key. The other switches above (updates, intros, trailers
from TMDb, the friend inbox, the router port and Direct link) work the same way. Turning the friend inbox off keeps your key and
your friends on this PC, and what friends sent you waits on its server until you turn it on again, or 30 days; turning Direct link off leaves a link that is already
connected, which ends when you leave the party. Nixie talks to your Jellyseerr only while you
use its page.

## How to delete what is kept

- Nixie's copies of the public lists hold nothing about you, and they age out on their own: at most 24 hours for Trakt,
  7 days for TMDb trending, 60 days for Wikidata and 6 months for TMDb's export files.
- To remove everything Nixie keeps on your PC at once (saved lists, settings, saved sign-ins, the TV journal), close
  Nixie and delete the folder `%LOCALAPPDATA%\Nixie`. Uninstalling Nixie (Settings → Apps in Windows) removes the
  program but leaves that folder, so delete it as well.
- What the server keeps (watch history, favorites, ratings you choose to send) is on that server, and its owner
  can remove it.

## Questions

Nixie is a personal project. Ask, or report a privacy problem, in the repository's issues:
<https://github.com/mbustos27/nixie/issues>.
