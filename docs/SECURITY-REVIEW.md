# Security review: friend inbox and Direct link (2026-12-21)

What was read: the relay Worker (`tools/friend-inbox/`), the inbox client (`ui/FluentFin.Core/Social/Inbox/`), the invite page
(`site/public/f.html`), and Watch together's direct link with its STUN, invite and router-port code (`DirectLink.cs`,
`PortOpening.cs`, `Social/Punch/`). By reading and by unit tests, in the cloud: no deployed Worker, no real D1, no Windows run, no
real router. It is a review by an AI agent, not an outside audit.

The inbox and the site are not deployed and the app doesn't call the inbox yet, so its findings reached nobody. The Direct link
findings are in the published 1.20.0.

## Fixed

Each has a test that fails with its fix taken out.

| Severity | What was wrong | Now |
|---|---|---|
| Medium | Relay: the signature covered method, path and time only. Whoever caught a request could change its body or query within 5 minutes, or use it at another relay. | It covers the host, the query and the body's SHA-256 |
| Medium | Relay: limits were read, then written. Requests sent together all passed: 35 of 35 writes against a limit of 20. | One SQL statement checks and writes; also run on real SQLite |
| Medium | Client: one friend's full box stopped every other send **and** all reading, and backed off to 6 hours. Anyone who knows a friend's address can fill their box. | Its packs wait; the rest goes on at the normal pace. Sending stops after 3 busy boxes |
| Medium | Client: the relay could deliver a pack again at any time. | `InboxSeen` refuses a repeat, a pack over 31 days old or dated a day ahead. Whoever wires the poller must save `Entries` |
| Medium | Client: a small-order Ed25519 key was a valid address. Anyone can sign as such a "friend", and sealing to one has no secret. | Only prime-order keys are read or sealed to |
| Medium | Rows: the sender's key was in clear in each pack, so the table said who wrote to whom for 30 days. | The key and signature are inside the ciphertext |
| Low | Client: answers had no size or row limit, redirects were followed with the signed headers, and plain http was accepted. | 512 KB, 50 rows and 30 s; no redirects; https only (http for loopback) |
| Low | Client: a 4 KB pack could unpack to an id of over 40,000 characters, which would be stored. | At most 64 characters |
| Low | Relay: an upload was read whole before its size was checked, and the size was counted in characters, not bytes. | Cut off past 4,096 bytes; printable ASCII only |
| Low | Relay: expired packs counted toward a full box until the daily sweep. | Only live packs count |
| Low | Direct link: a made-up invite could name any expiry, so the guest's PC kept probing up to 8 addresses of the maker's choice until Leave. | Never longer than an invite's 10 minutes and 40 s |
| Low | Direct link (TCP): one stranger with 8 silent connections kept the friend out. | At most 4 of the 8 from one address |
| Low | Router port: if the friend was in before the router answered, the port stayed open until the party ended. | It closes once the router has answered |
| Info | Direct link: half a surrogate pair in a message threw. The callers caught it, so only that connection dropped. | Read as no text |
| Info | Settings said only an invite lists this PC's addresses. The answer does too. | Both are named (words only, no test) |

`wrangler.toml` also turns request logs off, as the design says: an address in a log names a box.

## Open

| Severity | Where | What | What it would take |
|---|---|---|---|
| Medium | `tools/friend-inbox/src/worker.js:88` | Sender keys are free, so the hourly limit stops nobody determined. Whoever has a person's address can fill their 50 places for up to 30 days, or use up the free plan's daily writes. | Before deploying: Cloudflare rate limiting by IP address, or a write token per friend, which only friends hold |
| Low | `tools/friend-inbox/src/worker.js:55` | A caught PUT can be sent again unchanged for 5 minutes. The client drops the copy, but it takes a place in the box. | A unique hash per pack in D1 |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxPoller.cs:202` | Packs leave the relay before the caller has saved them. Closing Nixie in the middle of a poll can lose some. | Save first, then delete |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxPoller.cs:157` | A 5xx from the relay drops the waiting pack as if it had been refused. | Tell 4xx from 5xx |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxPoller.cs:201` | One huge id from the relay, or a relay started over with a new table, and no later pack is read. | Drop `since`: read packs are deleted and `InboxSeen` drops repeats |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxRequests.cs:101` | A link's name is whatever its maker typed: "Add Sam?" doesn't prove it is Sam. | Show a short key fingerprint in that dialog when it is built |
| Low | `ui/FluentFin.Core/Social/DirectLink.cs:719`, `ui/FluentFin.Core/Social/Punch/PunchService.cs:164` | Joining connects to, or probes, the address in the invite (this PC and the home network included) before the friend sees who signed it. Nothing is sent on TCP until the other side speaks the protocol. | Show the signer or "Unknown host" and ask first |
| Info | `ui/FluentFin.Core/Social/DirectLink.cs:158` | The names in the TCP hello and answer aren't covered by the proof, so somebody on the path can change the name shown. | Put the name in the proof (both sides must update) |
| Info | `ui/FluentFin.Core/Social/Punch/Stun.cs:52` | STUN answers aren't authenticated. Somebody on the path can put a wrong public address in an invite, which then fails. | Inherent in public STUN |
| Info | `tools/friend-inbox/schema.sql:10` | The rate table keeps a hash of each sender's key for up to about a day, and the running relay sees who writes to whom. | Said in the planned privacy line; keep it there |
| Info | `ui/FluentFin.Core/Social/Inbox/SealedPack.cs` | No forward secrecy: whoever gets a person's inbox key can open old packs they kept. | Accepted for title suggestions |

## Found sound

- **Keys and nonces:** each pack has its own one-use X25519 key, and so its own AES key. The direct link has a key for each
  direction, a fresh secret per invite and counters that only rise, also after a change of address.
- **Signature malleability:** a changed signature or base64 tail can't pass as a new pack, since repeats are told by sender and id.
  Packs, requests and invites sign different texts.
- **Decompression:** stops at 48 KB. A pack that unpacks to 4 MB is dropped (now tested).
- **Links:** both parsers take only a whole code. The page writes the name as text, has a strict content policy, reaches no other
  host, keeps the code after `#`, and its redirects are fixed addresses, so there is no open redirect.
- **STUN:** lengths, family, source and transaction id are checked. Addresses in a direct invite can't be loopback, multicast,
  link-local or port 0, and are at most 8.
- **Logs:** durations, statuses and counts; no names, keys, boxes or addresses.
