# Security review: friend inbox and Direct link (2026-12-21)

What was read: the relay Worker (`tools/friend-inbox/`, the Durable Object version with the websocket), the inbox client
(`ui/FluentFin.Core/Social/Inbox/`), the invite page (`site/public/f.html`), and Watch together's direct link with its STUN, invite
and router-port code (`DirectLink.cs`, `PortOpening.cs`, `Social/Punch/`). By reading and by tests in the cloud: the client also ran
against the Worker in Cloudflare's runtime on loopback. Not covered: a deployed Worker, a Windows run, a real router. It is a review
by an AI agent, not an outside audit.

At the time of the review the inbox and the site were not deployed (the site went online later that day, 2:17 PM PT) and the app doesn't call the inbox yet, so its findings reached nobody. The Direct link
findings are in the published 1.20.0.

## Fixed

Each has a test that fails with its fix taken out.

| Severity | What was wrong | Now |
|---|---|---|
| Medium | Relay: the signature covered method, path and time only. Whoever caught a request could change its body or query within 5 minutes, or use it at another relay. | It covers the host, the query and the body's SHA-256 |
| Medium | Client: one friend's full box stopped every other send. Anyone who knows a friend's address can fill their box. | Its packs wait, tried again up to 5 minutes apart; everything else goes out at once |
| Medium | Client: the relay could deliver a pack or a watch code again under a new id, at any time. | Each sealing carries a signed time. `InboxSeen` refuses a repeat, one over 31 days old and one dated a day ahead. The app saves `Entries` after each arrival (1.21) |
| Medium | Client: a small-order Ed25519 key was a valid address. Anyone can sign as such a "friend", and sealing to one has no secret. | Only prime-order keys are read or sealed to |
| Medium | Rows: the sender's key was in clear in each pack, so a stored box said who had written to it. | The key and signature are inside the ciphertext |
| Low | Client: answers had no size or row limit. Redirects were followed with the signed headers, also by the websocket (50 of them). Plain http was accepted. | 1 MB, 50 rows and 30 s; no redirects; https only (http for loopback) |
| Low | Client: a small pack could unpack to an id of over 40,000 characters, which would be stored. | At most 64 characters |
| Low | Relay: an upload with no stated length was read whole before its size was checked. | Cut off past 16,384 bytes |
| Low | Client: a relay asking to wait for more than 49 days ended the push loop until Nixie restarted. | Never longer than 6 hours |
| Low | Direct link: a made-up invite could name any expiry, so the guest's PC kept probing up to 8 addresses of the maker's choice until Leave. | Never longer than an invite's 10 minutes and 40 s |
| Low | Direct link (TCP): one stranger with 8 silent connections kept the friend out. | At most 4 of the 8 from one address |
| Low | Router port: if the friend was in before the router answered, the port stayed open until the party ended. | It closes once the router has answered |
| Info | Direct link: half a surrogate pair in a message threw. The callers caught it, so only that connection dropped. | Read as no text |
| Info | Settings said only an invite lists this PC's addresses. The answer does too. | Both are named (words only, no test) |

The first draft of the relay (on D1) read its limits and then wrote, so 35 of 35 writes sent together passed a limit of 20. The
Durable Object version counts and writes in one step; a test now holds it to that.

## Fixed later the same day

These were open in the first version of this page. Each fix has a test that fails without it.

| Severity | What was wrong | Now |
|---|---|---|
| Medium | Relay: sender keys are free, so whoever had a person's address could fill their 200 places for up to 30 days. | One sender can put 40 packs a day in one box, and one network address (an IPv6 /64) 60, whatever keys it makes. Before that, an address gets 300 requests a minute (`wrangler.toml`) |
| Low | Relay: a caught request could be sent again unchanged for 5 minutes. | A write or a socket request works once, friend sync's too. A repeated listing or delete changes nothing, and gives only ciphertext |
| Low | Client: a pack whose save failed was deleted from the relay, and lost. | It stays there and comes with the next read; packs behind it are read too |
| Low | Client: one huge id from the relay, and no later pack was read. | Nixie keeps no last id. It asks for the whole box; `InboxSeen` drops repeats |
| Low | Client: a link's name is whatever its maker typed. | `LinkedPerson.Fingerprint`: 16 letters and digits from the key. "Add Sam?" shows it (built for 1.21) |
| Low | Watch together: joining connected to the address in an invite before anyone saw who had signed it. | Nixie asks first unless an added friend's key signed it. A code from the inbox is only filled in; one an added friend sealed joins without the question |
| Info | Watch together (TCP): somebody on the path could change the names shown. | The guest's name has a proof. The host's comes from the invite. A guest on 1.20.0 shows as "A friend" |

## Open

Nothing here blocks deploying the relay. Friend sync (`src/friends/`, `Social/Sync`, `Social/Relay`) came after this review: only its replays and the
limit by address were looked at.

| Severity | Where | What | What it would take |
|---|---|---|---|
| Low | `tools/friend-inbox/src/box.js`, `put` | Three addresses together, or one over three days, can still fill the 160 places strangers can take in the box of somebody who is away. Since 1.21.1 the last 40 are kept for keys the owner let in, which only friend sync does today: with the inbox alone, a full box still shuts friends out. Many addresses can use up the free plan's 100,000 requests a day; then the relay answers 503 until the next day, and Nixie keeps its queue. | Telling the relay who is a friend from the inbox too (it would then hold that list, a privacy decision for the maintainer), or a domain of ours with a Cloudflare rate limiting rule in front |
| Info | `ui/FluentFin.Core/Social/Punch/Stun.cs` | STUN answers aren't authenticated. Somebody on the path can put a wrong public address in an invite, which then fails. | Inherent in public STUN |
| Info | `tools/friend-inbox/src/worker.js` | The running relay sees which key writes to which and when, and when a person is connected. A box also keeps, for the day, counts by sender and address under salted marks. Whoever copied the storage that day could test a key or an address they guess. | Said in PRIVACY.md; keep it there |
| Info | `ui/FluentFin.Core/Social/Inbox/SealedPack.cs` | No forward secrecy: whoever gets a person's inbox key can open old packs they kept. | Accepted for title suggestions |

## Found sound

- **Keys and nonces:** each pack has its own one-use X25519 key, and so its own AES key. The direct link has a key for each
  direction, a fresh secret per invite and counters that only rise, also after a change of address.
- **Signature malleability:** a changed signature or base64 tail can't pass as a new pack: a repeat is told by the signed one-use key.
  Packs, requests and invites sign different texts.
- **Decompression:** stops at 48 KB. A pack that unpacks to 4 MB is dropped (now tested).
- **Limits and sockets:** the counts can't be raced. A frame is at most 64 KB for Nixie and 200 characters for the relay, a box
  has at most 4 sockets, and a listing's signature opens no socket.
- **Links:** both parsers take only a whole code. The page writes the name as text, has a strict content policy, reaches no other
  host, keeps the code after `#`, and its redirects are fixed addresses, so there is no open redirect.
- **STUN:** lengths, family, source and transaction id are checked. Addresses in a direct invite can't be loopback, multicast,
  link-local or port 0, and are at most 8.
- **Logs:** durations, statuses and counts; no names, keys, boxes or addresses.
