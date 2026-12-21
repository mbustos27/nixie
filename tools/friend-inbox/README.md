# Friend inbox relay (1.21 draft, not deployed)

A Cloudflare Worker plus D1 that holds sealed packs addressed to a key hash. Design: [docs/FRIEND-INBOX.md](../../docs/FRIEND-INBOX.md).
Nothing here is deployed, and no Cloudflare account or secret is used.

- `src/worker.js`: `PUT /box/<hash>` (signed by the sender), `GET /box/<hash>?since=<id>` and `DELETE /box/<hash>/<id>` (signed by the owner), and a daily sweep.
- Requests carry `X-Key` (Ed25519 public key, base64url), `X-Ts` (ms) and `X-Sig` over `nixie-inbox-v1`, the host, the method, the path with its query, the timestamp and the body's SHA-256 (hex), one per line. A box name is the SHA-256 of its owner's key.
- Limits: 4 KB a pack, 50 packs a box, 20 writes an hour per sender key, 30 days, clock skew 5 minutes.
- `schema.sql`, `wrangler.toml` (placeholder database id).

Run the tests (Node 20 or later; they use an in-memory stand-in for D1, so they do not exercise real D1):

    cd tools/friend-inbox
    npm test

Not verified: real D1 and Workers runtime behavior, the Nixie client side (sealing, link handler, polling), a replay of a signed GET within 5 minutes (it returns only ciphertext). Open findings: [docs/SECURITY-REVIEW.md](../../docs/SECURITY-REVIEW.md).
