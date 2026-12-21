# Friend inbox and link site (1.21: the relay and the client core are built; nothing is deployed)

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
"Friend inbox lets friends send you suggestions while you are offline. The server can see that one key wrote to another key and when, and when your Nixie is connected, but not names, titles or what was sent. Packs are deleted after 30 days or when you read them."
PRIVACY.md has the long form, marked as planned; take the mark off when the feature ships.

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
- `FriendInboxTests` and `FriendInboxLiveTests` in Core. One is opt-in: Nixie's real socket against the real Worker, on loopback (`npm run relay`, then `NIXIE_INBOX_RELAY=http://127.0.0.1:8787`).
- `FriendRequestsTests`: adding a friend, both sides. Still to write, with the screens: the dialog, off by default.

## Client core (built 2026-12-21, cloud tests only)
`ui/FluentFin.Core/Social/Inbox/`: `InboxIdentity` and `InboxAddress` (`NXI1-` code, one Ed25519 key; the box is the SHA-256 of it), `SealedPack` (`NXS1.` text: kind, one-use X25519 key, nonce, tag, and the ciphertext holding the sender's key, their signature, the time it was sealed and the Brotli content), `InboxRequests` and `FriendLink` (signing as the Worker checks it; `nixie://friend?code=` and `/f#code`), `InboxClient` (put, list, delete), `InboxSchedule` and `InboxPoller` (the queue out, the box in), `InboxSocket` (the websocket, behind `IInboxSocket`) and `InboxLive` (the two together). `SealedPack` also carries watch codes: an invite, or the answer to a direct one. `InboxSeen` drops a pack that comes again; its entries must be saved. A pack whose save throws stays on the relay and comes again. Review: [SECURITY-REVIEW.md](SECURITY-REVIEW.md). Still to do: Settings switch, the "Add Sam?" dialog, the installer's link handler, the Home row, the DPAPI store.

## Adding a friend (built 2026-12-21, cloud tests only)
`FriendRequests` holds who is added; `IInboxStore` keeps the key and that list (an in-memory fake in the tests; the app's DPAPI store is still to do).
1. Bob opens Sam's link: `Ask` gives "Add Sam?". His yes puts Sam at Waiting, and a `FriendHello` (sealed like a pack, kind 3) goes to Sam's box.
2. Sam's Nixie lists Bob in `Asking`: "Add Bob?". Sam's yes makes it Mutual there and sends a hello back, which makes it Mutual at Bob's. An answer never asks for another.
3. Suggestions go to Mutual friends only (`CanSuggestTo`): anyone else's Nixie would drop them unread.
- The dialog must show the link's `Fingerprint` (anyone can type a name), and Settings this PC's own, so two friends can compare them.
- A hello is dated by its sealing, and one not newer than the last from that person is ignored, so the relay can't replay an old one.
- At most 10 people can ask at once (`AskMissed` says someone was dropped; opening their link still adds them). A decline is silent and lasts.
- A hello goes out at once while `InboxLive` runs. A friend's full box holds back only what is for that friend.
- Whoever starts the poller passes it `FriendRequests.Seen()`, and calls `Keep(poller)` after each arrival and on close.

## Site (built 2026-12-21, not deployed)
`site/`: download, what's new, roadmap and the `/f` page, which reads `NXI1-` and `NXF1-` codes. Until a release registers `nixie://`, it tells people to copy an `NXF1-` code into Friends; 1.20 can't read an `NXI1-` one. Its name is `nixie-app` (`nixie-app.pages.dev`; not checked that it is free). Steps to deploy: [site/README.md](../site/README.md).
