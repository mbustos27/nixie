# Friend inbox and link site (1.21: in the app on `main`; the site and the relay are online, and no release uses the relay yet)

One page. Source: the 2026-12-20, 5:40 PM roadmap entry. Nothing here touches a Cloudflare account until the maintainer says so.

## Goal
1. Add a friend by link instead of a pasted code.
2. Suggestions and watch invites reach a friend's Home row without both people being online.
3. A free static site for the download page, what's new, the roadmap, and invite-link landing pages.

## Pieces
| Piece | Cloudflare product | Free-plan limit that matters |
|---|---|---|
| Site, landing pages | Pages, on a free `pages.dev` address (no domain bought) | 500 builds a month |
| Relay Worker (HTTP and websocket) | Workers | 100,000 requests a day |
| One box per key: its packs, its owner's sockets | Durable Objects, SQLite-backed (the kind the free plan has) | 100,000 requests, 13,000 GB-s, 5 million row reads and 100,000 row writes a day; 5 GB |

## Add by link
- The friend code (public key plus name) becomes `https://<site>.pages.dev/f#<code>`. The code sits after `#`, so the server never receives it.
- The page offers "Open in Nixie" (`nixie://friend?code=...`, handler registered by the installer) and a download link if Nixie is absent.
- Nixie shows "Add Sam?". After one accept on each side the friendship is mutual. The existing signature check from WATCH-TOGETHER.md applies.

## Inbox API (Worker)
Every request is signed: Ed25519 over `nixie-inbox-v1`, the host, the method, the path with its query, the timestamp and the body's SHA-256 in hex (one per line), in `X-Key`, `X-Ts` and `X-Sig`; 5 minutes of clock skew at most. No nonce: a write or a socket request works once, because the box remembers its hash for those minutes (a copy gets 401).
- `PUT /box/<recipientKeyHash>`: body is one sealed pack (max 16 KB), a suggestion or a watch code. The pack is encrypted to the recipient's key (X25519 + AES-GCM) and signed by the sender, so only the recipient can read it. Text that isn't in a sealed pack's alphabet is refused.
- `GET /box/<keyHash>?since=<id>`: the owner lists packs, 50 at a time. Nixie starts from 0 every time: what it read is deleted, and `InboxSeen` drops a repeat.
- `GET /box/<keyHash>/live?since=<id>`: the owner's websocket. The signature is over this path, so one made for a listing opens no socket. Nixie follows no redirect.
- `DELETE /box/<keyHash>/<id>`: after read. Anything else is deleted after 30 days.
- Limits: 200 packs and 4 sockets per box (the oldest socket closes with 4001), 120 writes an hour per sender key (429 with Retry-After). In one box, one sender gets 40 packs a day and one network address (an IPv6 /64) 60, by UTC day; past that, 429 with no Retry-After, as for a full box, so Nixie goes on sending to others. An address gets about 300 requests a minute (`[[ratelimits]]` in `wrangler.toml`). The Worker can't tell friends from strangers, so Nixie drops unknown senders on open.

### The socket
| From | Frame | When |
|---|---|---|
| Relay | `{"t":"hello","waiting":n}` | once, first |
| Relay | `{"t":"pack","id":n,"body":"NXS1..."}` | each pack after `since`, then each new one as it is written |
| Relay | `{"t":"nudge","what":"slot"}` | something else of this key's changed (for other features on the relay); a fixed word, never data |
| Nixie | `{"t":"read","id":n}` | after a pack is taken in; the relay deletes it |

A pack is stored and pushed in one uninterrupted step, so none falls between the backlog and the live pushes. The relay doesn't tell a sender whether the friend is connected.

### Delivery in Nixie
- `InboxLive` keeps the socket open. When it ends, Nixie reads the box at once, then every 30 seconds until the socket is back (up to 5 minutes apart when the reads fail too). It dials again after 1, 2, 4 and up to 60 seconds; 5 minutes after a refusal.
- Behind an open socket the box is still read every 30 minutes, in case a push was lost. A pack that comes both ways counts once.
- What the user sends goes out at once, also while another friend's box is full. A 5xx or no network keeps it queued.
- The queue has an end (1.23): at most 50 packs wait for one friend, and the oldest goes when a 51st comes. A watch invite or answer leaves the queue when it has run out.
- The app stops it for sleep, offline and close, and starts it again on wake (design rule 5).

## Storage
Each box is its own small SQLite database: `pack(id, body, created)`; `rate(hour, n)`, how many packs that key wrote this hour; `used(request, until)`, the hashes of its requests from the last minutes; and `origin(day, mark, n)` with `salt(day, value)`, today's packs counted by sender and by address. A mark is a hash with the box's salt of that day; both are deleted when the day is over. No key, name, title, account or IP is stored in clear, and a pack's row doesn't say which mark it came from. An alarm deletes what is 30 days old, and a box with nothing left never wakes. Worker logs are off.

## Free-plan budget
Two people use this, so the budget isn't a limit; the arithmetic, from Cloudflare's published prices (not measured):
- An open socket is one request to open. Pushes and pings are free, and an idle box hibernates, which costs no duration.
- One PC with the socket down all day polls 2,880 times. Each poll is one Worker request and one box request, against 100,000 a day of each.
- One pack is about 5 box requests and a dozen row writes (counted from the code).
- Past the daily limit the relay answers 503. Nixie keeps its queue and tries again.

## Privacy line (opt-in, off by default)
The switch is called **Friends** (docs/FEATURES.md). By it: `FriendsSwitch.ShortText`, with `FriendsSwitch.DetailsText` under Details; the invite screen's **Turn on Friends** is the same switch with the same words. "Add Sam?" shows `FriendsSwitch.DetailsText`.
PRIVACY.md has the long form. The app says it by the switch, and in "Add Sam?" when the yes would turn the inbox on.

## Secrets and account steps (for the maintainer)
1. The account exists (2026-12-21). The steps, in order, are in [site/README.md](../site/README.md#put-it-online-the-maintainer-once): a token, two repository secrets, a dry run, then the site.
2. GitHub Actions creates the Pages project. It deploys the Worker only when asked by hand, and nothing needs it before a Nixie uses it ([steps](../tools/friend-inbox/README.md)). The Durable Objects come with it: there is no database to create and no id to fill in.
3. No API keys go in the repo. The Worker needs no secret: packs are sealed by Nixie. The deploy token lives only in GitHub's repository secrets.

## Decisions taken (defaults, override any)
- `pages.dev` address, not a bought domain.
- Opt-in wording above.
- Push by websocket, with a 30-second poll while it is down (2026-12-21, in place of a 30-minute poll).
- Durable Objects hold the packs, not D1: one place stores and pushes, so the two can't disagree.

## Not in 1.21 unless added
Windows notifications while Nixie is closed, accounts, read receipts, anything on the server that names a person or title.

## Tests
- `tools/friend-inbox`: `npm test` (the Worker and box logic on Node's SQLite), `npm run test:runtime` (the same Worker in Cloudflare's own runtime, on this PC).
- `FriendInboxTests` and `FriendInboxLiveTests` in Core. `LiveInboxRelayTests` is opt-in: Nixie's real socket against the real Worker, on loopback (`npm run relay`, then `NIXIE_INBOX_RELAY=http://127.0.0.1:8787`).
- `FriendRequestsTests`: adding a friend, both sides. `FriendInboxAppTests`: the inbox as the app runs it (off, sleep, two PCs from a link to a suggestion, the file). `StartArgumentsTests`: links.
- The app itself, off-screen: `tools/ui-harness/inbox/run.ps1` (the gate's `inbox121`, and `.github/workflows/friend-inbox-app.yml` in the four themes), with a relay on the same PC.

## Client core (built 2026-12-21, cloud tests only)
`ui/FluentFin.Core/Social/Inbox/`: `InboxIdentity` and `InboxAddress` (`NXI1-` code, one Ed25519 key; the box is the SHA-256 of it), `SealedPack` (`NXS1.` text: kind, one-use X25519 key, nonce, tag, and the ciphertext holding the sender's key, their signature, the time it was sealed and the Brotli content), `InboxRequests` and `FriendLink` (signing as the Worker checks it; `nixie://friend?code=` and `/f#code`), `InboxClient` (put, list, delete), `InboxSchedule` and `InboxPoller` (the queue out, the box in), `InboxSocket` (the websocket, behind `IInboxSocket`) and `InboxLive` (the two together). `SealedPack` also carries watch codes: an invite, or the answer to a direct one. `InboxSeen` drops a pack that comes again; its entries must be saved. A pack whose save throws stays on the relay and comes again. Review: [SECURITY-REVIEW.md](SECURITY-REVIEW.md).

## Adding a friend (built 2026-12-21, cloud tests only)
`FriendRequests` holds who is added; `IInboxStore` keeps the key and that list (`FileInboxStore`: `inbox.json`, the key encrypted with DPAPI; a file that can't be read is never written over).
- **A damaged file (1.21.1):** each write reaches the disk before it takes the old file's place, and the file before it stays as `inbox.json.bak`. A damaged `inbox.json` is set aside (`inbox.json.unreadable-<time>`) and the copy is used. With no good copy the inbox stays off, and Settings offers **Make a new key**: a new link, and friends must add you again. A file that is only in use or not allowed is left alone and read again every 15 seconds: no new key is offered for it.
1. Bob opens Sam's link: `Ask` gives "Add Sam?". His yes puts Sam at Waiting, and a `FriendHello` (sealed like a pack, kind 3) goes to Sam's box.
2. Sam's Nixie lists Bob in `Asking`: "Add Bob?". Sam's yes makes it Mutual there and sends a hello back, which makes it Mutual at Bob's. An answer never asks for another.
3. Suggestions go to Mutual friends only (`CanSuggestTo`): anyone else's Nixie would drop them unread.
- The dialog must show the link's `Fingerprint` (anyone can type a name), and Settings this PC's own, so two friends can compare them.
- A hello is dated by its sealing, and one not newer than the last from that person is ignored, so the relay can't replay an old one.
- At most 10 people can ask at once (`AskMissed` says someone was dropped; opening their link still adds them). A decline is silent and lasts.
- A link is read to the letter (1.21.1): `nixie://friend?code=`, Nixie's own site with `/f#`, or the bare code, and nothing else in it. A code pasted with line breaks or spaces in it is joined first.
- A hello goes out at once while `InboxLive` runs. A friend's full box holds back only what is for that friend.
- Whoever starts the poller passes it `FriendRequests.Seen()`, and calls `Keep(poller)` after each arrival and on close.

## In the app (built 2026-12-21)
- **`FriendInbox`** runs it: off until the switch, held by sleep and offline, closed with Nixie. Off, no key is made and nothing is contacted. One window per data folder has it (`inbox.lock`); another says so, and has it by itself within 15 seconds of the first one closing (1.21.1).
- **`nixie://` links:** the installer registers the scheme for this Windows user, as `Nixie.exe --link "<link>"`. Any web page can write one, so nothing after `--link` counts as an argument (`StartArguments`), and all a link does is ask "Add Sam?". A Nixie that already runs on the same data folder gets it (Windows App SDK's redirection), also one that comes while Nixie is still starting. A second window of that folder gets the links when the first closes (1.21.1). The portable zip registers nothing.
- **"Add Sam?"** shows the key, and Enter is the no. If the inbox is off, the yes turns it on, and the question says what the relay sees.
- **Watch codes** are only filled in; Join and Connect stay the user's. A code from an added friend's sealed pack joins without a second question, as long as that friend is still added when Join is pressed. Any other text in the box is asked about, as before.
- **The relay's address** is a setting with no screen (`FriendInboxRelay`), so a test names its own.

**When the release ships:** change `site/public/f.html`, which says no Nixie opens these links yet, and the Site part below. The site deploys from `main`, so not before.

## Site (online since 2026-12-21)
`site/`: download, what's new, roadmap and the `/f` page, which reads `NXI1-` and `NXF1-` codes. Until a release registers `nixie://`, it tells people to copy an `NXF1-` code into Friends; 1.20 can't read an `NXI1-` one. Its address is [nixie-app.pages.dev](https://nixie-app.pages.dev). Steps to deploy: [site/README.md](../site/README.md).

# Friend sync: the next layer (built 2026-12-21 in Core and the Worker; not deployed, no screens)

The inbox above carries messages. This layer carries **state**: the latest value replaces the one before it. It is sized for the handful of
people who use Nixie today, so it asks the relay often; "Budget" says where that stops working. Everything is off until turned on, and turned on
per person.

## What it does
1. **Your own devices:** what you're watching and where you stopped, across servers (Silo on one PC, Jellyfin on another). Nixie offers "Resume at
   43:10 from Laptop"; it never writes a position to a server by itself.
2. **Friends:** the same for a friend you chose to share with, and only the titles and positions, by TMDb, IMDb or TheTVDB id.
3. **Presence:** online, or watching a title (paused or playing). A friend who only gets presence sees "Online", never the title.
4. **Shared watchlists:** both people edit one list, offline too, and vote; a title everyone voted for is a match.
5. **Watch together through the relay:** when the direct link can't be punched, the same party goes on over a relayed, encrypted socket.

## One key per device
A second PC of yours is another inbox address you add and mark as yours. No secret is copied between devices, a lost PC is removed like a friend,
and the relay can't tell your own devices from friends.

## Slots (`src/friends/slots.js`)
A slot is one sealed value in a box, at (writer, tag). Writing it again replaces it. Slots live in the box's own Durable Object, beside its packs, so
there is still no database to set up, and each write also nudges the owner's open socket (`"what":"slot"`).

| Request | Signed by | Does |
|---|---|---|
| `PUT /grant/<box>/<writer>` | the box's owner | lets one key write slots here (at most 16) |
| `DELETE /grant/<box>/<writer>` | the owner | takes that back and deletes everything that key left here |
| `PUT /slot/<box>/<tag>/<ttl>` | the writer | stores a sealed value for `ttl` seconds (60 s to 30 days), at most 16 KB, 32 slots and 240 writes an hour per writer |
| `DELETE /slot/<box>/<tag>` | the writer | takes one back |
| `GET /slot/<box>?since=<id>` | the owner | what changed after `id` (50 a page), with the relay's clock |
| `DELETE /me/<box>` | the owner | deletes this box's grants, slots and waiting packs. The Worker has it; Nixie 1.23 never calls it: turning Friend status or the inbox off takes back what this PC wrote in other boxes and revokes each grant (which deletes what that key left here), and waiting packs stay their 30 days |

- **Grants:** the inbox lets any key write and Nixie drops strangers on opening. State is written far more often, so here the relay refuses a key
  the owner hasn't let in (403) and a stranger can't fill a box.
- **A change works once:** a copy of a signed grant, value or removal gets 401, so an old one can't come back. Opening a room's socket too.
- **Tags are opaque:** HMAC-SHA256 of the kind, the list's id and the recipient, under the writer's private seed, cut to 32 hex characters.
- **The time limit is in the path,** which the signature covers, as it does the host and the sealed body.

## The sealed value (`NXT1.`)
The inbox pack's envelope (`SealedEnvelope`: the writer's key, signature and signed time are inside the ciphertext) with its own kind byte, HKDF label
and signed text, so a pack can't be read as state or the other way round. The plain text is padded to 256-byte steps. Inside: the kind
(`watch`, `presence`, `list`), an id, the writer's clock and the value. **A value not newer than the last one read from that writer is ignored**,
so a relay that plays back an old one changes nothing. A presence is good for at most 25 minutes after its signed time, so the relay can't keep someone online.

## Shared lists
Each member publishes their whole copy; copies merge by title, newest edit wins, removals are kept as marks for 180 days so an old copy can't bring a
title back. An edit is always stamped later than everything it has seen, so a slow clock doesn't lose. Edits stamped over a day ahead are ignored. A vote counts only from
the person who signed the copy it is in. At most 100 titles. A list from a friend waits as an invitation until it is accepted.

### Our list (the app, `OurList.cs`, `FriendPresence.Lists.cs`)
- **One list for each two friends.** Its id is SHA-256 over a label and both box ids, sorted, so both PCs name the same list with nothing said
  between them: two people who each begin one while the other is away have one list. The Friends page shows no other list.
- **Asked once.** The first title added sends the friend a copy; they see "Sam wants to keep a list with you" with the number of titles, and
  nothing goes back until they say yes (or add a title themselves). The question is kept in their file until it is
  answered, also over Friends off and on or a removed friend put back. A no is kept on their PC (`l.At`, the question's own time) and isn't told.
- **Two fields more in a copy,** which Nixie 1.21 to 1.23 leave alone: `s`, when somebody last asked for the list, and `l`, "I left", with
  `na` as the time. A copy asked for no later than a no or a leave is dropped, so neither an old copy nor the friend's next change asks again.
- **Leaving** puts "I left" in the slot of this PC's copy for 30 days at most, so none of its titles are left on the relay. The friend's page
  says so, keeps its titles and sends nothing more; adding a title there asks again, once.
- **It is not status.** A list goes to its friend whatever they may see of the status, and holds only titles, who added each and when. It does
  need Friends on. Off, the relay's copy is taken back and the list stays in `friend-status.json` (`Lists`, `Left`, `Asked`), as the choices do.
- **Two clocks.** A leave counts by the list's own times (`na` against `s`), a day ahead at most, never by when the value was written: the
  leaver's clock can be behind the one that asked.
- **100 titles.** Adding stops there; two copies that hold more together keep the 100 newest on both PCs, and the page says so on a full list.
- **16 places in a box:** friends who get a status first, then those with a list, then by name.
- **Size:** a full list of long names can pass the 16 KB of one value. The copy sent then leaves out the oldest titles; a missing title is never a
  removal, and every removal goes.
- **Age limit:** a title is named here by the suggestions' rule (`SuggestionNames`). Adding one is the person's own act for one friend, as a
  suggestion or an invite is, so it goes from any profile; it can only be done with a title that profile sees.
- **A friend on 1.23** takes the value as an invitation no screen shows: here the list waits, and everything else works. With friend status off
  there, the write is turned away and tried again at the pace below.

### Watched only together (1.26, `Locks/`, pack kind 5)
A word about one lock, sealed and signed like any pack, for one friend. The relay needs nothing new: it sees one more pack. Nixie before 1.26 drops kind 5 unread. WATCH-TOGETHER.md says what a lock is.

Each side has one **word** for each lock and a **counter** for it. A pack carries the sender's word as it is now, never a change, so only the newest counts. A lost, doubled, late or overtaken pack does no harm.

| Key | | |
|---|---|---|
| `i` | text | the lock's id, 32 hex digits, made by who asked |
| `t` | object | the title as in a suggestion: `k` ("movie" or "show"), `n`, `y`, and at least one of `tmdb`, `imdb`, `tvdb` |
| `w` | text | the word, below |
| `q` | number | the sender's counter: one more for each new word; 0 with "got" only |
| `a` | number | the newest `q` of the other side's the sender has seen |
| `at` | number | when it was said, Unix milliseconds |
| `v` | number | 1. Anything else is dropped |
| `r` | 1 or absent | the sender hasn't seen that this word arrived: answer with your own word as it is |
| `e` | number or absent | the newest "end" of the other side's the sender said no to, by its `q` |
| `d` | list or absent | friend ids of the sender's other devices, 8 at most: a party with one of them is a party with the sender. A PC sends none yet |

| `w` | Says |
|---|---|
| `got` | nothing yet; the question came |
| `ask` | asks |
| `yes` | yes to an "ask" |
| `no` | no to an "ask" (last word) |
| `back` | the "ask" is taken back (last word) |
| `end` | asks to end it, or says yes to the other's "end" |
| `keep` | no to the other's "end" (with `e`), or the own "end" taken back |
| `over` | ended by one: no answer for 3 days, no friends any more, or a lock this device knows nothing of (last word) |

**In** is ask, yes, keep and end. **Where it stands**, worked out from the two newest words in this order:
1. Either is "over": ended.
2. Either is "no" or "back": nothing is agreed.
3. Only mine is in: asked. Only theirs is in: a question here.
4. Both are in: **locked**. An "end" counts while its `q` is above the other side's `e`. Both "end" count: ended. One counts: still locked, and asked to end.

**Taking a word in:** drop it unless `q` is above the newest seen from that friend for that lock (or the same with a later `at`: an older copy of their file counted to it again), or when their last word was "no", "back" or "over". `e` is taken only as far as your own counter goes. Save before you let the relay forget the pack. Answer when `r` is 1.

**A device that lost its file, or got an older copy of it back,** shows in the counters. Nobody is left locked alone:
- `a` is above your own `q`: they have seen more than you know of. Say your word again with `q` = `a` + 1. If you have said nothing (your word is "got"), say "over" with `a` + 1.
- A new `q` with an `a` below what you knew they had seen: theirs is the older copy. Send your word again.
- A new word after their own last word, and it is no last word: say "over", unless you have.
- A question from a friend about what is already locked with them: send the old lock's word again. If they have lost it, they end it, and the question shows.

**Sending:** the newest word, once. With no `a` that reaches your `q`, again after 3 days.

**Both ask at the same moment** (two ids, one friend, the same title): the smaller id stays. Who made the larger one says "back" to it and "yes" to the smaller.

**An unknown id:** "ask" with `a` 0 makes a question. "ask" with a higher `a`, "yes", "keep", "end" and "got" are answered with "over" and `q` = `a` + 1. Anything else is dropped.

**A friend's word is a stranger's:** 4,096 bytes at most, counters up to 1,000,000, 20 open questions and 200 locks for one friend. The sender is who sealed the pack, never a field.

Sam asks, Alex says yes, Sam asks to end it, Alex says no:
```json
{"i":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","t":{"k":"show","n":"Example Show","y":2020,"tmdb":"1001","tvdb":"2002"},"w":"ask","q":1,"a":0,"at":1700000000000,"v":1,"r":1}
{"i":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","t":{"k":"show","n":"Example Show","y":2020,"tmdb":"1001","tvdb":"2002"},"w":"yes","q":1,"a":1,"at":1700000060000,"v":1,"r":1}
{"i":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","t":{"k":"show","n":"Example Show","y":2020,"tmdb":"1001","tvdb":"2002"},"w":"end","q":2,"a":1,"at":1700600000000,"v":1,"r":1}
{"i":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","t":{"k":"show","n":"Example Show","y":2020,"tmdb":"1001","tvdb":"2002"},"w":"keep","q":2,"a":2,"at":1700600060000,"v":1,"r":1,"e":2}
```

**Nixie TV** has its own key, so a friend's lock doesn't reach it by itself yet. Two things are missing: the PC passing its locks to the person's own devices (`SyncContact.IsMine`), and `d` filled in so that a party on the TV counts for the friend. The reader's side of `d` is built and tested.

## Watch together fallback (Durable Object, `src/friends/room.js`)
- **When (1.23):** for a one-click invite only. At once when either person has Direct link off (the invite then names the room and no address), or after
  a one-click direct invite ended in "couldn't connect". Never for an invite made by hand under "Connect another way". Only while the friend inbox is
  on (the setting `WatchRelay`, on by default, has no screen). Both already hold the invite's 16-byte secret, so nothing new is exchanged.
- **The room:** `GET /room/<id>/host` or `/guest`, a WebSocket with the usual signed headers. The id is SHA-256 over a label and the secret, so only the two can name it.
  The first key to take a side keeps it (another gets 409); two sockets, no more.
- **End to end:** a hello each way (sealed with a key from the secret, carrying a fresh nonce and the name), then a key per direction from the secret
  and both nonces, AES-GCM with a rising counter. The direct link only signs its lines; here they are encrypted, because a third party carries them.
- **The relay adds two words of its own:** `peer` (the other side is there) and `gone`. They are not trusted for anything but starting the hello and
  a 45-second wait for a friend to come back, and (after 1.23.11) for the line "Reconnecting to Sam." meanwhile: `gone` still ends nothing.
- **Limits:** 4 KB a frame, a burst of 40 and then 10 frames a second, 12 hours a room. Then the object deletes its storage.
- An unchanged position goes out every 5 seconds instead of every second; a pause, a jump or a new title goes at once.
- After 1.23.11 either side may lead, so either side sends the position, and both send a short "this is me" every 5 seconds and the pauses and jumps they ask
  for (WATCH-TOGETHER.md, "On the wire"). All of it is sealed as before; the Worker is unchanged.

## Tests
`npm test` (slots on Node's SQLite), `npm run test:runtime` (slots and rooms in Cloudflare's runtime on this PC), `FriendSyncTests` and `WatchRelayTests` in Core. Two
more in Core are opt-in (`NIXIE_INBOX_RELAY`, as above): two devices syncing, and two ends meeting in a room, through the real Worker.

## What the relay can see
Which key let which key in, who wrote to whom, when, how big (in 256-byte steps) and for how long it is kept, and that two keys shared a room and
when. A short time limit written every two minutes looks like presence, so **the relay can tell when someone is online**. Cloudflare also sees IP
addresses, as it does for any site. It can't see names, titles, positions, list contents or votes, and it can't forge any of them. It can withhold or delay.

Opt-in line: "Friend sync keeps your other devices and the friends you pick up to date on what you're watching. The relay sees which keys talk, when and from which
address, never names or titles. Turning it off deletes what it holds." Add it to PRIVACY.md when the feature ships.

## Friend status in the app (built 2026-12-22, Nixie 1.23)
`FriendPresence` runs `FriendSync` for presence alone, beside the friend inbox (same key, same relay, the inbox's socket for the nudges).
- **Off until the person turns it on.** One switch, Friends (`FriendsSwitch`), writes both settings, `FriendInbox` and `FriendStatus` (default off);
  they stay two underneath, so what was chosen before is kept: with the inbox on and status off the switch reads on, nothing of status is
  sent (no `PUT /grant`, no slot call, no file), and the Friends page offers "Turn on friend status". Off, the inbox closes first, which takes back
  what was shared, and then status goes off. Turned on, each mutual friend's key is let in, which the relay sees: the Details by the switch
  say so before it is turned on. The relay takes 16 keys a box, so status works with 16 friends: those shared with first, then those with a list, then by name.
- **Sharing is per friend and Nothing by default:** Nothing, Online status, What I'm watching, three buttons always on the friend's card
  with one sentence under them. It asks once, with nothing marked. That it was asked is in `friends-asked.json` (friends' ids; lost, the card asks again and shares nothing). The choices are in
  `friend-status.json` in Nixie's data folder with what the relay holds, so it can be taken back after a restart. No key is in it.
- **The file is never written over unread** (`FileStatusStore`). In use: friend status and the lists wait and it is tried again (2 seconds, up to a
  minute); nobody sees a status meanwhile. Damaged: it is moved aside and its copy (`.bak`, always of the last save, so nothing taken back returns)
  is used; one damaged list is taken from the copy when that is of the very same save, else it costs that list alone. Both damaged: both start empty, and the page
  says so until the person has chosen again (`FriendPresence.FileNotice`). From a newer Nixie (`Format`): it stays, nothing is saved, and the page says to update.
- **Turned on again with choices from before,** every way to turn it on says that they count again (`FriendsSwitch.SaysWhenOn`), and the Details
  beside it say so before (`FriendsSwitch.Details`).
- **What is said:** Online while Nixie is in front or something plays, Away after 5 minutes behind, and for "What I'm watching" the title that
  plays: a film by its own shared ids, an episode by its show's with the season and episode numbers. Nothing without such an id is named. Playing
  and paused read the same. **No position** (it would be a write a second) and **no watch history** go out.
- **Showing a friend's title** follows the suggestions' age-limit rule (`SuggestionNames`): with a limit, only a title the server shows that
  profile is named, by the server's own name for it; otherwise the card says "Watching".
- **Taking it back:** choosing Nothing writes "offline" in the old value's place, kept one minute, so the friend's Nixie stops saying Online at
  once. Removing a friend does the same first, and then revokes their grant. Turning Friend status or the inbox off says "offline" to
  everyone shared with and revokes every grant, which deletes what friends left in this box.
- **What the relay still holds after that:** a value past its time is no longer handed out (`list` leaves it out), and the Worker's sweep
  deletes the row up to about a day later (`slots.js`, `sweep`, once in 24 hours). So the sealed "offline" stops being served within a
  minute and is gone from the relay within about a day. The app's text says that, not "a minute later the server holds none of it".
- **Switched off with no line:** when the inbox is switched off and the relay can't be reached, the grants and values can't be taken back
  then. They are kept in `friend-status.json` and taken back the next time the inbox is on (also with Friend status off by then). They are
  not retried while the inbox is off: off means not one request. Until then the relay still lets those friends' keys write to this box,
  nothing reads what they write, and this PC's own values run out by themselves in 15 minutes at most.
- **A friend who doesn't let this PC in** (an older Nixie, Friend status off there, or 16 friends already): the write is turned away, the
  card says "Shared once Sam's Nixie allows it." ("Sam can see when you're online." only once it is in their box), and it is tried again after 20 seconds, 2 minutes, then every 10 minutes, and from the
  fifth try once an hour. Something of theirs arriving here ends the wait, and the waits start over: any copy of a shared list (it is written when it changed,
  or when Friends came on again there), and of their status the first one since a write last got in. A 429's wait is never shortened. A step lets
  friends in before it writes to them (1.25.1), so what they answer at once isn't turned away.
- **Unread when Friends goes off (1.25.2):** revoking a grant deletes what that friend left in the box, and their Nixie takes it for delivered. So a
  step that shuts somebody out reads the box once first, for 2 seconds at most. A read that fails or takes longer is given up: they are shut out
  all the same, and what was unread is lost here. Who gets what is asked again after it. Nothing is read when Nixie only takes back what an
  earlier run left, and nothing is taken in from a friend who was removed for good, until they are added again. For what still slips
  through, a friend's copy of a shared list that lacks a title or a removal sent to them makes this PC write its copy once more, at most once an
  hour until a copy of theirs has it all. Nothing is written while Friends is off.
- **A profile with an age limit never sends a title:** "What I'm watching" then says that something is watched, without the title, and
  the menu says so. A profile switch drops the title that was read for the profile before. The answer has three values: no limit, a
  limit, can't be told. It is asked when status comes on and for each title. The age-limit text shows only for a known limit; while it
  can't be told nothing is said about limits, no title goes, and it is asked again every 30 seconds while a title waits (also with the
  push connected, when a step otherwise comes every 90 seconds). On native Silo,
  "last known to have no limit" counts for sending only from an answer in this run (`SuggestionNames.MaySendTitlesAsync`), not from what
  the saved index was read under.
- **The relay out of reach:** the card says "Not shared right now: Nixie can't reach its server for friends." while the last step
  failed or the inbox has no connection. A box's own "slow down" (429) is kept apart from a turned-away write's wait: choosing again
  never shortens it. With nobody shared with, the moment of "away" runs no step.
- **Away** also when nobody has touched the PC for 5 minutes with Nixie in front (Windows' last-input time, or Nixie's own for a gamepad);
  a film that plays is never away.
- **Sleep, offline, another window holding the inbox, close:** the loop stops with the inbox (`FriendInbox.State`), after one "offline" when there
  is still a line; it starts again with it. Not one request while stopped.
- **Pace:** with the socket up and nobody shared with, the box is read on a nudge, when the Friends page opens, and every 15 minutes; sharing renews every 2 minutes in front.
- **Not checked against the deployed Worker:** the slot routes are in `tools/friend-inbox` and tested on this PC. A relay without them answers
  404 and status stays empty; the inbox itself is not affected.
- **Privacy text:** PRIVACY.md, "Friend status" and "The relay room" (1.23), and on the Friends page `FriendsSwitch.ShortText` by the switch, and `DetailsText`,
  `FriendsViewModel.SharingText` and `TitleIdsText` under the page's one Details.

## Budget (free plan, checked 2026-12-21)
Limits: Workers 100,000 requests a day; Durable Objects 100,000 requests and 13,000 GB-s a day, incoming socket messages counted 20 to 1, SQLite-backed objects only
([pricing](https://developers.cloudflare.com/durable-objects/platform/pricing/)). The numbers below are arithmetic, not a measurement.
- **Asking:** with the inbox's socket open the relay says when a slot changed. Nixie still runs a step every 90 seconds in front (presence has to be renewed),
  every 30 without the socket, every 5 minutes behind, none asleep. In front 8 hours a day without the socket, one device makes about 1,150 requests; the
  limit is near 85 such devices.
- **Writing:** one per person on a play, pause or stop, and every 2 minutes while online.
- **A 3-hour film over the relay:** about 3,300 frames, 165 billed requests, and about 1,350 GB-s because the object stays awake: about 9 films a day.

## Not in this layer
Screens, settings switches, key storage, PRIVACY.md, a chat, read receipts, more than two in a room, a deployment.
The same Core can feed the TV app only after a Kotlin port; TV gets it with the desktop release that ships the screens.
