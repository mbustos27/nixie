# Friend inbox and link site (1.21 design, idea: client core and relay draft on main, nothing deployed)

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
- `GET /box/<keyHash>?since=<id>`: the recipient lists packs. The request is signed with the recipient's key, with a timestamp (refused when more than 5 minutes off; there is no nonce), so strangers cannot read or delete.
- `DELETE /box/<keyHash>/<id>`: after read. Anything else is deleted after 30 days.
- Limits: 50 packs per box, 20 writes an hour per sender key, 4 KB per pack. A write needs a pack signed by a key the recipient has added (the Worker cannot check this, so Nixie drops unknown senders on open).

## D1 schema
`pack(id INTEGER PK, box TEXT, body TEXT, created INTEGER)` with an index on `(box, id)`, and `rate(sender TEXT, hour INTEGER, n INTEGER)`, which counts writes per hour by the hash of the sender's key. No names, titles, accounts or IPs are stored. Worker logs are off.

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
`ui/FluentFin.Core/Social/Inbox/`: `InboxIdentity` and `InboxAddress` (`NXI1-` code, one Ed25519 key; the box is the SHA-256 of it), `SealedPack` (`NXS1.` text: one-use X25519 key, nonce, tag, and the ciphertext holding the sender's key, their signature and the Brotli pack), `InboxRequests` and `FriendLink` (signing as the Worker checks it; `nixie://friend?code=` and `/f#code`), `InboxClient` (put, list, delete), `InboxSchedule` and `InboxPoller` (30 minutes, backoff to 6 hours, one batched poll), `InboxSeen` (drops a pack that comes back; its entries must be saved with `Since`). Review: [SECURITY-REVIEW.md](SECURITY-REVIEW.md); its open Medium (a stranger can fill a box) comes before any deploy. Still to do: Settings switch, "Add Sam?", the installer's link handler, the Home row, key storage, PRIVACY.md.

## Site (built 2026-12-21, not deployed)
`site/`: download, what's new, roadmap and the `/f` page, which reads `NXI1-` and `NXF1-` codes. Until a release registers `nixie://`, it tells people to copy an `NXF1-` code into Friends; 1.20 can't read an `NXI1-` one. Its name is `nixie-app` (`nixie-app.pages.dev`; not checked that it is free). Steps to deploy: [site/README.md](../site/README.md).
