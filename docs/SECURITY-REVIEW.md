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
| Medium | Client: the relay could deliver a pack or a watch code again under a new id, at any time. | Each sealing carries a signed time. `InboxSeen` refuses a repeat, one over 31 days old and one dated a day ahead. Whoever wires the poller must save `Entries` |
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

## Open

| Severity | Where | What | What it would take |
|---|---|---|---|
| Medium | `tools/friend-inbox/src/worker.js:85` | Sender keys are free, so the hourly limit stops nobody determined. Whoever has a person's address can fill their 200 places for up to 30 days, or use up the free plan's daily requests. | Before deploying: Cloudflare rate limiting by IP address, or a write token per friend, which only friends hold |
| Low | `tools/friend-inbox/src/worker.js:47` | A caught request can be sent again unchanged for 5 minutes. A PUT takes another place in the box (the client drops the copy); a socket gets only ciphertext, but can mark packs read and push out the owner's oldest socket. TLS has to be broken first. | Remember signatures for 5 minutes in the box |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxLive.cs:262` | If saving a pack throws, it is logged and still deleted from the relay, so it is lost. | Keep it on the relay when `received` throws |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxPoller.cs:240` | One huge id from the relay, and no later pack is read, also after a restart. | Drop `since`: read packs are deleted and `InboxSeen` drops repeats |
| Low | `ui/FluentFin.Core/Social/Inbox/InboxRequests.cs:104` | A link's name is whatever its maker typed: "Add Sam?" doesn't prove it is Sam. | Show a short key fingerprint in that dialog when it is built |
| Low | `ui/FluentFin.Core/Social/DirectLink.cs:719`, `ui/FluentFin.Core/Social/Punch/PunchService.cs:164` | Joining connects to, or probes, the address in the invite (this PC and the home network included) before the friend sees who signed it. A watch code from the inbox will do the same if it joins by itself. Nothing is sent on TCP until the other side speaks the protocol. | Show the signer or "Unknown host" and ask first |
| Info | `ui/FluentFin.Core/Social/DirectLink.cs:158` | The names in the TCP hello and answer aren't covered by the proof, so somebody on the path can change the name shown. | Put the name in the proof (both sides must update) |
| Info | `ui/FluentFin.Core/Social/Punch/Stun.cs:52` | STUN answers aren't authenticated. Somebody on the path can put a wrong public address in an invite, which then fails. | Inherent in public STUN |
| Info | `tools/friend-inbox/src/worker.js:87` | The running relay sees which key writes to which and when, and when a person is connected. | Said in the planned privacy line; keep it there |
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
