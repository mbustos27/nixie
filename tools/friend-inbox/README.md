# Friend inbox relay (1.21 draft; online since 2026-12-21, no Nixie uses it yet)

A Cloudflare Worker that holds sealed packs addressed to a key hash and pushes them to their owner. Design, limits and the socket's
frames: [docs/FRIEND-INBOX.md](../../docs/FRIEND-INBOX.md). No account id or secret belongs in this folder.

- `src/worker.js`: the HTTP side: checks signatures, `PUT`, `GET` and `DELETE` on `/box/<hash>`, and `/box/<hash>/live` for the socket.
- `src/box.js`: one box: its packs, its owner's sockets, its owner's writes this hour, today's packs by sender and address, and the sweeps.
- `src/bytes.js`: base64url and the key hash, for both.
- `src/friends/`: friend sync (the design's second half): `slots.js`, the latest sealed value per writer, in the same box; `room.js`, the
  `WatchRoom` object that passes a watch party's sealed frames when a direct link can't be made.
- `src/index.js`: the entry point: the `InboxBox` Durable Object around `box.js`. The only file that needs Cloudflare's runtime.
- `wrangler.toml`: the boxes (`BOX`), the rooms (`ROOMS`), the limit by address (`BY_ADDRESS`) and two migrations. There is nothing to fill in.

Run the tests (Node 22.19 or later):

    cd tools/friend-inbox
    npm ci
    npm test                # the logic, on Node's own SQLite (needs no npm ci)
    npm run test:runtime    # the same Worker in workerd, Cloudflare's runtime, on loopback

`npm run relay` serves it on `http://127.0.0.1:8787` for the opt-in Core test (`NIXIE_INBOX_RELAY`).

## Deploy it (the maintainer)

The finding that held it back (anyone with a person's address could fill their inbox) is fixed; what stays open is in
[docs/SECURITY-REVIEW.md](../../docs/SECURITY-REVIEW.md). The setup below was done on 2026-12-21; an update is step 3 alone.

[.github/workflows/cloudflare.yml](../../.github/workflows/cloudflare.yml) runs both test suites and a build on every push that touches this
folder, and never deploys from a push. After the setup in
[site/README.md](../../site/README.md#put-it-online-the-maintainer-once):

1. Add **Account, Workers Scripts, Edit** to the token. Cloudflare is renaming it: if it isn't listed, choose Workers with Admin (Editor
   can't create a Worker the first time). It needs nothing for D1 or Durable Objects.
2. Open [Workers & Pages](https://dash.cloudflare.com/?to=/:account/workers-and-pages) and pick a `workers.dev` name if it asks.
   It is part of the relay's public address. It can be renamed there later, which changes the address. The workflow's log hides it.
3. Run the workflow with **Also deploy the relay** on, first as a dry run, then with **Dry run** off. Every later update is the same run.
   It ends with `test/smoke.js`: PUT, GET, DELETE, the socket and four refusals on the live relay, with keys made for that run only.

- There is no database to create: the Durable Object class is made by the `[[migrations]]` part of `wrangler.toml`, which goes up with the
  Worker. Never edit a migration that was deployed; add a new one (`v2`) under it. A change that deletes a class deletes its boxes.
- A deploy closes open sockets; Nixie reads the box at once and connects again.

Verified live on 2026-12-21: a deploy and `test/smoke.js`. Not verified: the free plan's counters, sockets across a deploy, the alarm firing on
its own (the tests call it), and how exactly Cloudflare counts `BY_ADDRESS` (each of its locations counts by itself). Findings:
[docs/SECURITY-REVIEW.md](../../docs/SECURITY-REVIEW.md).
