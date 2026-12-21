# Friend inbox relay (1.21 draft, not deployed)

A Cloudflare Worker that holds sealed packs addressed to a key hash and pushes them to their owner. Design, limits and the socket's
frames: [docs/FRIEND-INBOX.md](../../docs/FRIEND-INBOX.md). Nothing here is deployed yet, and no account id or secret belongs in this folder.

- `src/worker.js`: the HTTP side: checks signatures, `PUT`, `GET` and `DELETE` on `/box/<hash>`, and `/box/<hash>/live` for the socket.
- `src/box.js`: one box: its packs, its owner's sockets, its owner's writes this hour, and the 30-day sweep.
- `src/friends/`: friend sync (the design's second half): `slots.js`, the latest sealed value per writer, in the same box; `room.js`, the
  `WatchRoom` object that passes a watch party's sealed frames when a direct link can't be made.
- `src/index.js`: the entry point: the `InboxBox` Durable Object around `box.js`. The only file that needs Cloudflare's runtime.
- `wrangler.toml`: two bindings (`BOX`, `ROOMS`) and two migrations. There is nothing to fill in.

Run the tests (Node 22.19 or later):

    cd tools/friend-inbox
    npm ci
    npm test                # the logic, on Node's own SQLite (needs no npm ci)
    npm run test:runtime    # the same Worker in workerd, Cloudflare's runtime, on loopback

`npm run relay` serves it on `http://127.0.0.1:8787` for the opt-in Core test (`NIXIE_INBOX_RELAY`).

## Deploy it (the maintainer)

[.github/workflows/cloudflare.yml](../../.github/workflows/cloudflare.yml) runs both test suites and a build, then `wrangler deploy`. The
one-time steps (a token, two repository secrets, a dry run, the first run) are in [site/README.md](../../site/README.md#put-it-online-the-maintainer-once).

- **Not yet, for the relay:** anyone with a person's address can fill their box ([SECURITY-REVIEW.md](../../docs/SECURITY-REVIEW.md), the open Medium).
  Until that is settled, pick **site** alone.
- The first deploy is a run started by hand with **Dry run** off; pick **relay** to leave the site alone. Later pushes to `main` update it.
- There is no database to create: the Durable Object class is made by the `[[migrations]]` part of `wrangler.toml`, which goes up with the
  Worker. Never edit a migration that was deployed; add a new one (`v2`) under it. A change that deletes a class deletes its boxes.
- The token needs Workers Scripts: Edit. It needs nothing for D1 or Durable Objects.
- A deploy closes open sockets; Nixie reads the box at once and connects again.

Not verified: Cloudflare's own network (a deploy, the free plan's counters, sockets across a deploy), and the 30-day alarm firing on
its own (the tests call it). A signed request can be replayed for 5 minutes by whoever holds a copy of it: a listing or a socket gives
only ciphertext, and a repeated PUT stores the pack again (Nixie drops the copy). Findings: [docs/SECURITY-REVIEW.md](../../docs/SECURITY-REVIEW.md).
