# Friend inbox and link site (1.21 design, idea: nothing built or deployed)

One page. Source: the 2026-12-20, 5:40 PM roadmap entry. Nothing here touches a Cloudflare account until the maintainer says so.

## Goal
1. Add a friend by link instead of a pasted code.
2. Suggestions and watch invites reach a friend's Home row without both people being online.
3. A free static site for the download page, what's new, the roadmap, and invite-link landing pages.

## Pieces
| Piece | Cloudflare product | Free-plan limit that matters |
|---|---|---|
| Site, landing pages | Pages, on a free `pages.dev` address (no domain bought) | 500 builds a month |
| Relay Worker (HTTP API) | Workers | 100,000 requests a day |
| Inbox storage | D1 | 5 million row reads and 100,000 row writes a day, 5 GB |

## Add by link
- The friend code (public key plus name) becomes `https://<site>.pages.dev/f#<code>`. The code sits after `#`, so the server never receives it.
- The page offers "Open in Nixie" (`nixie://friend?code=...`, handler registered by the installer) and a download link if Nixie is absent.
- Nixie shows "Add Sam?". After one accept on each side the friendship is mutual. The existing signature check from WATCH-TOGETHER.md applies.

## Inbox API (Worker)
- `PUT /box/<recipientKeyHash>`: body is one sealed pack (max 4 KB). The pack is encrypted to the recipient's key (X25519 + AES-GCM) and signed by the sender, so only the recipient can read it and the server holds only ciphertext.
- `GET /box/<keyHash>?since=<id>`: the recipient lists packs. The request is signed with the recipient's key, with a timestamp and nonce, so strangers cannot read or delete.
- `DELETE /box/<keyHash>/<id>`: after read. Anything else is deleted after 30 days.
- Limits: 50 packs per box, 20 writes an hour per sender key, 4 KB per pack. A write needs a pack signed by a key the recipient has added (the Worker cannot check this, so Nixie drops unknown senders on open).

## D1 schema
`pack(id INTEGER PK, box TEXT, body BLOB, created INTEGER)` with an index on `(box, id)`. No names, titles, accounts or IPs are stored. Worker logs are off.

## Free-plan budget
Assume 1,000 users. Poll every 15 minutes while Nixie runs, one indexed read per poll (about 1 row read when empty): 1,000 x 96 = 96,000 requests a day, under the 100,000 Worker limit but close. Default: poll every 30 minutes and on app start, giving about 48,000 a day. Writes are a few per user a day, far under 100,000. Unmeasured: the numbers above are arithmetic, not a test. Measure on a throwaway account before shipping.

## Privacy line (opt-in, off by default)
"Friend inbox lets friends send you suggestions while you are offline. The server can see that one key wrote to another key and when, but not names, titles or what was sent. Packs are deleted after 30 days or when you read them."
Add this to PRIVACY.md when the feature ships.

## Secrets and account steps (for the maintainer, later)
1. Create a free Cloudflare account; no card.
2. Create a D1 database and a Pages project; deploy the Worker with `wrangler`.
3. No API keys go in the repo. The Worker needs no secret: packs are sealed by Nixie. Deploy tokens live only on the maintainer's PC.

## Decisions taken (defaults, override any)
- `pages.dev` address, not a bought domain.
- Opt-in wording above.
- 30-minute poll.

## Not in 1.21 unless added
Push notifications, accounts, read receipts, anything on the server that names a person or title.

## Tests when built
Worker: seal and open round trip, forged sender dropped, oversize and rate-limit refusals, expiry sweep. Nixie: link parse, "Add Sam?" flow, poll backoff (design rule 5), off by default.

## Client core (built 2026-12-21, cloud tests only)
`ui/FluentFin.Core/Social/Inbox/`: `InboxIdentity` and `InboxAddress` (`NXI1-` code, one Ed25519 key; the box is the SHA-256 of it), `SealedPack` (`NXS1.` text: sender key, one-use X25519 key, nonce, tag, Brotli ciphertext, sender signature over all of it plus the recipient's key), `InboxRequests` and `FriendLink` (signing as the Worker checks it; `nixie://friend?code=` and `/f#code`), `InboxClient` (put, list, delete), `InboxSchedule` and `InboxPoller` (30 minutes, backoff to 6 hours, one batched poll). Still to do: Settings switch, "Add Sam?", the installer's link handler, the Home row, key storage, PRIVACY.md.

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

## Slots (D1, `src/friends/slots.js`)
A slot is one sealed value, at (box, writer, tag). Writing it again replaces it.

| Request | Signed by | Does |
|---|---|---|
| `PUT /grant/<box>/<writer>` | the box's owner | lets one key write slots here (at most 16) |
| `DELETE /grant/<box>/<writer>` | the owner | takes that back and deletes everything that key left here |
| `PUT /slot/<box>/<tag>/<ttl>` | the writer | stores a sealed value for `ttl` seconds (60 s to 30 days), at most 16 KB, 32 slots per writer, 600 writes an hour per writer |
| `DELETE /slot/<box>/<tag>` | the writer | takes one back |
| `GET /slot/<box>?since=<id>` | the owner | what changed after `id` (50 a page), with the relay's clock |
| `DELETE /me/<box>` | the owner | turning it off: grants, slots here, slots this key wrote anywhere, and waiting packs, all deleted |

- **Grants:** the inbox lets any key write and Nixie drops strangers on opening. State is written far more often, so here the relay refuses a key
  the owner hasn't let in (403) and a stranger can't fill a box.
- **Tags are opaque:** HMAC-SHA256 of the kind, the list's id and the recipient, under the writer's private seed, cut to 32 hex characters.
- **The time limit is in the path** because the path is what the signature covers.

## The sealed value (`NXT1.`)
The inbox pack's envelope (one-use X25519 key, HKDF, AES-GCM, Brotli, the writer's Ed25519 signature that also covers the recipient) with its own
version byte and HKDF label, so a pack can't be read as state or the other way round. The plain text is padded to 256-byte steps. Inside: the kind
(`watch`, `presence`, `list`), an id, the writer's clock and the value. **A value not newer than the last one read from that writer is ignored**,
so a relay that plays back an old one changes nothing.

## Shared lists
Each member publishes their whole copy; copies merge by title, newest edit wins, removals are kept as marks for 180 days so an old copy can't bring a
title back. An edit is always stamped later than everything it has seen, so a slow clock doesn't lose. Edits stamped over a day ahead are ignored. A vote counts only from
the person who signed the copy it is in. At most 100 titles. A list from a friend waits as an invitation until it is accepted.

## Watch together fallback (Durable Object, `src/friends/room.js`)
- **When:** only for a direct (punched) invite that ended in "couldn't connect", and only when both people turned the relay on. Both already hold the
  invite's 16-byte secret, so nothing new is exchanged.
- **The room:** `GET /room/<id>/host` or `/guest`, a WebSocket with the usual signed headers. The id is SHA-256 over a label and the secret, so only the two can name it.
  The first key to take a side keeps it (another gets 409); two sockets, no more.
- **End to end:** a hello each way (sealed with a key from the secret, carrying a fresh nonce and the name), then a key per direction from the secret
  and both nonces, AES-GCM with a rising counter. The direct link only signs its lines; here they are encrypted, because a third party carries them.
- **The relay adds two words of its own:** `peer` (the other side is there) and `gone`. They are not trusted for anything but starting the hello and
  a 45-second wait for a friend to come back.
- **Limits:** 4 KB a frame, a burst of 40 and then 10 frames a second, 12 hours a room. Then the object deletes its storage.
- An unchanged position goes out every 5 seconds instead of every second; a pause, a jump or a new title goes at once.

## What the relay can see
Which key let which key in, who wrote to whom, when, how big (in 256-byte steps) and for how long it is kept, and that two keys shared a room and
when. A short time limit written every two minutes looks like presence, so **the relay can tell when someone is online**. Cloudflare also sees IP
addresses, as it does for any site. It can't see names, titles, positions, list contents or votes, and it can't forge any of them. It can withhold or delay.

Opt-in line: "Friend sync keeps your other devices and the friends you pick up to date on what you're watching. The relay sees which keys talk, when and from which
address, never names or titles. Turning it off deletes what it holds." Add it to PRIVACY.md when the feature ships.

## Budget (free plan, checked 2026-12-21)
Limits: Workers 100,000 requests a day; Durable Objects 100,000 requests and 13,000 GB-s a day, incoming socket messages counted 20 to 1, SQLite-backed objects only
([pricing](https://developers.cloudflare.com/durable-objects/platform/pricing/)); D1 as above. The numbers below are arithmetic, not a measurement.
- **Asking:** every 30 seconds while Nixie is in front or playing, every 5 minutes behind, none asleep. A device in front 8 hours a day makes about 1,150
  requests; 4 devices about 4,600. The limit is near 85 such devices. Past about 40, go back to a slow poll plus push.
- **Writing:** one per person on a play, pause or stop, and every 2 minutes while online.
- **A 3-hour film over the relay:** about 3,300 frames, 165 billed requests, and about 1,350 GB-s because the object stays awake: about 9 films a day.

## Not in this layer
Screens, settings switches, key storage, PRIVACY.md, a chat, read receipts, more than two in a room, a deployment.
The same Core can feed the TV app only after a Kotlin port; TV gets it with the desktop release that ships the screens.
