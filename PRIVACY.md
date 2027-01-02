# Nixie's privacy policy

*Last updated for Nixie 1.26 (January 2027).*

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
- **Friends** (the friend inbox from 1.21 and friend status from 1.23, one switch for both; off until you turn it on, on the
  **Friends** page, in **Settings → Other devices**, or when you say yes to a friend's link): lets friends send you suggestions
  and watch invites while you are offline, and shows where friends are when they share it. The same small server also carries
  a watch party that can't connect directly. See "Friend inbox, friend status and the relay room" below.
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
- **Friend codes** (1.19). With Friends off, Nixie sends nothing: a friend code or a suggestion is text that you copy and give to your friend
  yourself. A friend code holds the name you chose and a public key. A suggestion holds the titles you picked, their public
  ids and your note. Friends, suggestions and your key are kept on this PC, the key encrypted for your Windows account.
- **Friend status** (1.23; on and off with **Friends**). It shows friends you pick that you are online, or what you're watching.
  Each new friend's card asks what they see; they get **Nothing** until you answer. See "Friend status" below.
- **Watch together** (1.19, beta), only when you start or join a party. While it runs, your friend's PC gets the name on
  your Friends page, the position, whether the video is paused, the speed and the title's public ids (for an episode, also its
  show's, with the season and episode number). It also gets what you do to the video (pause, play, move) and whether your side
  is watching it, loading it, can't play it or is watching something else, never what else. When your friend starts a title,
  Nixie looks for it in the library on the server you use and starts it there.
  - **With one click, with Friends on** (1.23). You pick a friend and press Invite; they press Join. The invite is
    a deliberate act: it carries the public ids of the title you picked (no name, no server) to that one friend, sealed so
    that only their Nixie can read it. The two PCs then connect directly if both have Direct link on and it works, and
    otherwise meet in a **relay room** on the friend inbox's server, where everything sent is encrypted between the two
    PCs. The screen says which of the two it is. See "The relay room" below.
  - **Through the Jellyfin server's SyncPlay,** these go through that server, under your account name there.
  - **With an invite and an address you type** (under **Connect another way**), the two PCs talk directly, not through the
    relay, so each sees the other's IP address. This link is signed but not encrypted: someone on the network path could
    read what is sent. When an invite of this kind is in the box, also one a friend sent you, Nixie shows where it connects
    and that your friend will see your IP address, before you press Join. It never joins one by itself.
  - **Open a router port for Watch together** (off by default) asks only your own router.
- **Direct link** (1.20; off until you turn it on, in **Settings → Other devices**). To find out how your friend can reach
  this PC, Nixie asks public STUN servers what address they see. They are Google's (`stun.l.google.com`) and Cloudflare's
  (`stun.cloudflare.com`) unless you edit the list. Nixie asks when you make or answer a direct invite (from 1.23 also
  when you invite a friend with one click, or join theirs, while the switch is on), every 15 seconds while an invite
  waits, and when you press **Test my connection**. They see your IP address and port, and are sent nothing about you,
  the server or what you watch.
  - **The codes you exchange** list this PC's network addresses, home network and VPN included, so give them only to your
    friend. With a one-click invite Nixie sends them for you, sealed, to that friend only.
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

## Friend inbox, friend status and the relay room

*The friend inbox is from 1.21; friend status and the relay room are from 1.23. No Nixie before 1.21 contacts this server.*

**Off until you turn it on.** One switch, **Friends**, turns on the friend inbox and friend status together. An update never turns
it on: someone who had the friend inbox on and friend status off keeps that, and the Friends page offers **Turn on friend
status**. The friend inbox lets friends send you suggestions and watch invites while you are offline. While it is on, Nixie keeps
a connection open to a small server run for Nixie (a Cloudflare Worker), and when that fails it asks every 30 seconds whether
anything arrived. While it is off, Nixie never contacts that server: no status is shared and no relay room is used.

- **What is sent:**
  - Suggestions, watch invites and "I added you" notes, each encrypted on your PC so that only that friend's Nixie can read it.
  - Invite notes (1.23), encrypted the same way: a short word to the friend about one watch invite. It says that you can't
    join right now, that you took your invite back, or that you'll meet them in the relay room.
  - Permission grants and sealed statuses, only with Friend status on (below).
  - The list you keep with a friend, encrypted the same way, for that friend alone (below).
  - Messages about a title you and a friend watch only together (1.26), encrypted the same way (below).
  - Room traffic, only during a watch party that goes through the relay (below).
  - Your inbox's public key, the time and a signature on every request; and your IP address, which Cloudflare sees.
- **What the server can see:** which key wrote to which key, when, about how long the message is, and
  when your Nixie is connected. It can't see names, titles or notes. Nixie never sends it the media server's address or
  your account. What you watch passes through it only when you choose to send it (a suggestion, a watch invite, a title
  you add to a list with a friend or ask to watch only together, or "What I'm watching" for a friend you picked), and always sealed, so the server can't read it.
- **What it keeps about keys:** to stop floods, each inbox counts the day's messages by sender and by network address. It
  keeps those counts under scrambled marks, not the key or address, and deletes them when the day is over. Friend status
  and relay rooms are kept differently: there the server stores key ids as they are (a key id is the fingerprint of a
  public key, the same id an inbox is addressed by). It stores which keys you let in, which key left each sealed status
  or list and how many it wrote this hour, and which two keys took the two sides of a room. It stores no name, title, account or IP
  address that it can read.
- **How long it stays:**
  - A message is deleted when your Nixie has read it and saved it, or after 30 days.
  - A sealed status is handed out for 15 minutes at most (an "offline" for 1 minute), and the server deletes it within
    about a day after that.
  - Your sealed copy of a list with a friend stays while you both keep the list, renewed about every 15 days. It is deleted when you
    leave the list, remove the friend or turn Friends off, or 30 days after your Nixie last wrote it.
  - The keys you let in stay until you take them back: by removing that friend, or by turning Friends off. Taking a key back also deletes what it left for you.
  - A relay room, with the two key ids it remembers, is deleted 12 hours after it was opened. It stores nothing of what
    passes through it.
- **What stays on your PC:** your inbox's private key (encrypted for your Windows account), the names and public keys
  of the people you added, removed, turned down or haven't answered, what you chose to share with each friend, which
  friends you have answered that question for, and the lists you keep with friends or are asked to keep (titles, who
  added each and when), and what you and a friend watch only together (the title, who it is with, and who said what and
  when). Nixie keeps one copy of each of the last two files beside it. A damaged file is
  kept under another name (`.unreadable-`).
- **Your friend link** holds the name you chose and your public key. Whoever has the link can ask to be added, so send
  it only to friends. Nobody is added until you say yes. In a web link, that part comes after the `#`, which browsers
  don't send to the site.

### Friend status

*From 1.23.* Friend status is off until you turn it on, and goes on and off with **Friends**. Turning it on shares nothing by itself.

- **Turned on,** Nixie lets each friend's key (16 at most) leave a sealed status for you on the friend inbox's server,
  and the server sees that: these are the permission grants.
- **A friend sees your status only if you choose it** on their card: **Nothing**, **Online status**, or **What I'm watching**.
  The card asks once, with nothing marked, and until you answer that friend sees nothing. You can change it there at any time.
  If you turn Friends off and on again, what you had chosen for each friend counts again. Nixie says so where you turn it
  on: on the Friends page, in Settings, in the invite screen, and when you add a friend from their link.
- **Online status** says online or away. **What I'm watching** adds the title that plays, by its public ids. It is
  sealed for that one friend, so it passes through the server unreadable. Nixie sends no playback position and no watch history.
- **What the server sees:** which keys share and when, and about how long each sealed status is. So it can tell when your
  Nixie is open. It can't read the status, a name or a title.
- **A profile with an age limit never sends a title** in friend status: friends see "Watching", without the title. If
  Nixie can't tell whether a profile has an age limit, it sends no title until it can. This rule is about friend status
  only: a Watch together invite is something you send yourself, and it does carry the title's public ids to the friend you invite.
- **Taking it back:** choosing Nothing, removing a friend or turning Friends off tells your friend's Nixie that you
  are offline. The server stops handing that out within a minute and deletes it within about a day. If you turn
  Friends off while this PC is offline, Nixie can't take it back then; it does the next time Friends is on.

### Our list

A list of films and shows you keep with one friend. Nothing is sent until you add a title to it, or say yes to a friend's list.

- **What your friend gets:** the title's name, year and public ids, that you added it, and when. When you remove a title, its public ids
  and when it was removed. Not what you watched, not your status, and not whether the title is in your library.
- **Your friend is asked once.** Until they say yes, nothing of theirs is on it. If you say no to a list, your friend isn't told.
- **Adding is something you send yourself,** like a suggestion, so it works from a profile with an age limit too. What such a profile
  sees of the list is held to its limit: a title is named only when the server shows it to that profile.
- **Leaving** deletes the list on this PC and your copy on the server, where a short sealed note that you left takes its place for
  30 days at most. Your friend keeps the titles on their own PC; nobody can take those back.
- **What the server sees:** which key wrote to which, when, and about how long the list is. It can't read a title, or tell what the list is.

### Watched only together

*From 1.26.* You and a friend can agree that a film or show plays only when you watch it together. Nothing is sent until you ask a
friend, or a friend asks you. From then on your two copies of Nixie keep each other up to date by themselves.

- **What your friend gets:** the title's name, year and public ids, and what you said about it and when: that you ask, say yes or no,
  take it back, or want to end it. Also that a message of theirs arrived. When you remove the friend or the agreement ends, their Nixie is told that it is over.
- **Pressing Play tells your friend nothing.** They hear from you only when you press Invite, as with any watch invite.
- **What the server sees:** one more sealed message, like the others. It can't read the title, or tell what the message is about.

### The relay room

*From 1.23, for Watch together.* When a party you started or joined with one click can't connect directly, or one of you
has Direct link off, the two PCs meet in a room on the friend inbox's server. It is used only while Friends is on.

- **What the relay sees:** the room's id (a fingerprint of the invite's secret, which only the two of you hold), the two
  key ids, when messages pass, how big each one is, and both IP addresses.
- **What it can't read or change:** the title, the position, whether the video is paused, the speed, what each side is doing and both names.
  They are encrypted between the two PCs with AES-256-GCM, under keys made from the invite's secret, which the relay
  never gets.
- **A typed-address invite never uses the room.** It connects the two PCs directly, as said under Watch together above,
  and shows your IP address to that friend.

## How to stop

Turn the source off in **Settings → Look up lists online**. Nixie stops asking it at once and stops showing its rows;
turning Trakt or TMDb trending off also deletes the lists Nixie saved from it. **Remove** next to the TMDb token forgets
your token, and **Remove** next to the MDBList key forgets that key. The other switches above (updates, intros, trailers
from TMDb, Friends, the router port and Direct link) work the same way. Turning Friends off keeps your key and
your friends on this PC, and what friends sent you waits on its server until you turn it on again, or 30 days; it also takes back
your friend status, your copies of the lists you keep with friends and the keys you let in, takes back a watch invite that is still out, and ends a watch party that was started
with one click. **Nothing** on a friend's card stops sharing with that one friend. **Leave** ends a watch party. Turning Direct link off leaves a link that is already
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
