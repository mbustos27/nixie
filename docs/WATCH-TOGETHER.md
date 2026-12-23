# Watch together (1.19, Beta): the direct link's security model

Two ways in: a Jellyfin SyncPlay group (same server; the server is the authority) and the direct link (any two servers; this page). The research
note with the options is `docs\research_notes\watch-together-upnp.md` on main.

What a peer can and can't do, and what is not promised:

- **Who made an invite.** The host signs the invite (address, port, secret, expiry, name) with the friend key from the Friends page and puts the
  friend code in it. The guest checks the signature and then looks the key up among the friends it added: a match shows that friend's name as the
  one who made the invite; anything else (unsigned, altered, signed by someone not added) is shown as "an unknown host", and the name typed
  inside the invite is not shown at all. After 1.20.0, Nixie asks before joining an unknown host ("Join anyway"): joining connects to the address in
  the invite.
- **The names shown are checked** (after 1.20.0): the guest's comes with an HMAC of its own, the host's from the invite. A 1.20.0 guest sends no such HMAC and shows as
  "A friend"; both versions still connect to each other.
- **Both sides prove the secret.** The guest answers the host's nonce with an HMAC (bound to both nonces); the host answers the guest's with its
  own HMAC. A stand-in on the path that never saw the invite can't do either.
- **After the hello every line is sealed:** `counter.mac.json`, an HMAC-SHA256 under a key per direction derived from the secret and both nonces,
  and the counter must rise. A stranger on the path can't make the other side pause, seek or change speed, nor replay an old line.
- **Not promised:** the lines are not encrypted (position, pause state, speed and a title id are readable on the path), and a path attacker can
  cut the link. Use a VPN (Tailscale) for privacy; the sealing is for integrity.
- **A stranger at the port** (the router option makes it reachable from the internet): at most 8 are talked to at once (4 from one address), each has 5 s to say a
  good hello, a line is cut off at 4 KB while it is read, a link that goes quiet for 45 s is dropped, nothing a peer sends can throw past its own
  connection, and the port closes (and the router mapping with it) as soon as the one friend is in, or when the invite's 30 minutes run out. The
  host listens on the address typed when it is one of this PC's own, and on every address only when it is not.
- **Numbers from a peer** are type-checked and range-checked before any arithmetic; anything out of range is ignored, and whatever else goes wrong
  ends the party with "something went wrong" instead of the app.
- **The router port** (Mono.Nat, off by default): one conversation with the router at a time; a close made for an earlier party never takes down the
  next party's mapping; a close the router refuses is tried once more, and the note file stays until it works (the next start retries); the mapping
  is asked for again every hour (a lease is two hours); the router at this PC's default gateway is preferred to any other device that answers.
  A router that opens another port than the one asked for (NAT-PMP allows it) is taken at its word (1.21.1): the invite names that port, unless its address is this PC's own (LAN, VPN: nothing goes through the router there), and the screen
  says to copy the invite again if it was already sent.
- **SyncPlay with mpv's own controls:** a SyncPlay group's commands run through Nixie's player controls. With "Player controls: mpv" chosen they are
  not applied (the page still reports Ready and pings).
- **The friend key:** a friend id is 128 bits (32 hex characters). A damaged `social.json` is kept beside itself (`.damaged-<time>`), never
  silently replaced; when the key can't be read back, Friends says once that the friend code changed.

# Direct link without a forwarded port (1.20, hole punching)

Settings > Other devices > **Direct link (advanced)**, off by default. Turn it on and the invite screen offers **Make a direct invite (no port
needed)**. No address or port is typed, nothing is forwarded, no VPN and no account: the host sends an invite, the friend sends an answer back, and
the two PCs open a path through their routers at the same time ("hole punching").

## What is contacted

- **A STUN server sees this PC's IP address and port.** Nixie asks one question ("what address do you see me at?", a 20-byte RFC 8489 Binding
  Request) from the same UDP socket the link will use, because a router's mapping is per socket. The list is in Settings, pre-filled with
  `stun.l.google.com:19302` and `stun.cloudflare.com:3478`, at most four, editable, with a Defaults button. Nothing else is sent to them.
- **The invite lists this PC's network addresses** (every adapter that is up: home network, a VPN such as Tailscale, WSL/Hyper-V), so the friend's PC can
  probe them. Whoever holds the invite can read them; send it only to the friend. The settings card says so.
- With the switch **off** nothing is contacted, a direct invite someone sends you is refused with a line that says to turn it on, and turning it off
  stops a "Test my connection", an address lookup, an invite waiting for an answer and a friend who is still connecting (a link that is already up is
  left alone). Nothing in the app text sends anyone to a server's dashboard: the failure lines say what to do on this PC.
- **Test my connection** asks two servers from one socket: the same address and port from both is an easy router (an ordinary friend should be able to
  connect; one on a mobile hotspot or carrier network may not); a different port for each is a hard one (use the same server's Watch together); no answer at all is a network that blocks the traffic;
  one answer only, a private or shared "public" address (a carrier network or a VPN) and "no server could be looked up" (this PC may be offline) have
  their own lines. It reports whether a global IPv6 address answered too. It cannot see a carrier-grade NAT that is not on this PC's path: the
  "hard" result is the usual sign of one.

## The two codes

- **Invite** `NXW1-...` (the 1.19 invite, version 2): up to 8 candidate addresses (the public one a STUN server saw, this PC's own network
  addresses, a global IPv6 one), the 16-byte one-time secret, 10 minutes (not 30: the address is only good while the router keeps its mapping), and
  the host's friend signature, which now covers the addresses. The plain `h`/`p` is a placeholder with port 1: Nixie 1.19 refuses it at once ("That isn't a watch invite") instead of dialing a UDP port over TCP and telling the friend to check a VPN. The host's screen says the friend needs Nixie 1.20 or newer.
- **Answer** `NXA1-...`: the friend's candidates, a 16-byte nonce and a name, with an HMAC-SHA256 under the invite's secret. One answer is taken per
  invite. The addresses are read as a stranger's even after the MAC holds.
- **Every address from outside is filtered** before anything is sent to it: no loopback, "any", multicast, broadcast, link-local, reserved or port 0;
  at most 8; each once. A probe is a 42-byte datagram, so a code cannot be used to aim traffic at something.

## The path

- Both ends send a probe to every candidate every 100 ms. The host tries for 12 s, up to 3 times, as soon as the answer is in; the friend starts when
  the answer is made and tries gently (every 250 ms, then once a second after 30 s) until the invite has run out (10 minutes, plus the host's own tries), so it is still there when the host has pasted the answer. If it runs out the friend is told so in words ("your friend didn't paste your answer in time, or a network blocks direct links"). The path is fixed by
  the first datagram that opens and proves the friend: an ack of one of OUR probes, or any good frame from them. From then on that address is spoken to; a good frame from another address moves the path there (as WireGuard does), so two sides that found different
  paths meet on one, and a router that changes its mapping is followed. A symmetric router against a FULL-cone router works; against a port-restricted
  cone (most home routers) or another symmetric one it does not (no port spraying in 1.20). The friend's own addresses do not share the all-sources
  read limit with strangers, so a flood from other ports can't shut the friend out.
- **IPv6** candidates travel with the IPv4 ones, from the same dual-stack socket. When both sides have a global IPv6 address the link goes direct
  over it, even behind hard IPv4 routers.
- A keepalive every 15 s keeps the mapping open; 45 s of silence ends the link; leaving sends a goodbye (twice) so the friend is told at once. While an
  invite waits the host asks the first STUN server every 15 s and ends the invite ("this PC's network address changed") when the answer moves.

## What protects the link

- **Every datagram is AES-256-GCM** (`ver | type | counter(8) | ciphertext | tag(16)`, header authenticated). The keys are one per direction,
  derived with HKDF-SHA256 (an HMAC construction) from the invite's secret and the friend's nonce. The GCM nonce is the counter, which only rises on
  this side, so a nonce is never used twice under a key; the other side keeps a 64-wide sliding window, so a copy is refused and a late datagram is not.
  The position, pause state, speed and title id are encrypted, not only authenticated. (The 1.19 TCP link still seals its lines with HMAC and does not
  encrypt them: changing it would change a wire format that shipped.)
- **No reply to anything that does not open.** A datagram that is too short, too long, from another session or altered is dropped without a word, so
  there is nothing to reflect. A probe's ack is the same size as the probe, so nothing is amplified. A copy of a good probe sent from another address
  gets no reply (the counter was seen).
- **Reading is limited:** 40 datagrams a second from one source (two addresses of one friend on the same network honestly make 20), 400 in all; the
  table of sources holds 64.
- **STUN answers** are accepted only from the server that was asked, with the transaction id and the magic cookie of the question, under 548 bytes,
  with consistent lengths; an answer that names loopback, "any", multicast or link-local is thrown away. At most 10 questions wait per server, repeated
  with a growing wait (250 ms, doubling, at most 7 sends).
- **Not promised:** a path attacker can cut the link or see that two addresses talk and how much. The friend is whoever holds the invite and the
  answer; the host's signature tells the friend WHO made the invite only for a friend they added.

## What you see on Windows

The first time Nixie opens its UDP socket for this, Windows Defender Firewall may ask "Allow Nixie to communicate on these networks?" (Private and
Public). The probes go out first, which opens the firewall's reply path for the friend's address; the prompt matters when the friend's router answers
from a different port than the one it was told. Allow on **Private** networks is enough at home; on a public network choose what you are
comfortable with. **Not verified on a clean Windows 11 install:** the wording and when it appears have not been seen on a fresh PC. If it is refused,
the direct link may fail with the usual line and the same server's Watch together still works.

## When it fails

Both people see one line: "Could not connect directly. One of your networks blocks direct links. Try again, use the same server's Watch together, or
join over a VPN." Success is an estimate, not a number we measured: pairs of home routers usually work; two hard routers, a carrier network and a
VPN's exit address usually do not. No relay is built into 1.20, and no "relay address" setting was added.

## Tests

`ui\FluentFin.Core.Tests\Punch\`: the STUN codec against every hostile answer, the cipher (every byte, replays, reordering, sizes), two peers through
fake full-cone, port-restricted and symmetric routers (loopback and a made-up internet, `PunchTestKit.cs`), junk, reflection, replay, rate limits,
the whole flow through `WatchTogetherSession`, the Settings card, "Test my connection" for each result, and an opt-in live check of the two default
servers (`NIXIE_LIVE_STUN=1`).

# One-click invites (1.23)

For two people who have added each other with the friend inbox on. Nothing is copied, pasted or typed, and no address or port is shown.

## What a person does

1. **Host:** Watch together (the player's menu or **W**, a title's menu, a friend's row on the Friends page) → pick a friend (one friend: already
   picked; a friend's row: that friend) → **Invite**. The line says "Waiting for Sam to join…".
2. **Friend:** a card at the bottom of the window, "Sam invites you to watch together", with **Join** and **Not now**. Nothing is joined before
   Join. Over a film or on the sign-in screen the card waits, as a friend request does; one that ran out behind a film is said once afterwards.
3. After Join both lines say "Watching with …" and one more line says how the party travels: directly between the two PCs, or through Nixie's relay.
   The player's top bar has a chip, "Watching with Sam", with **Leave**; Leave ends the party and the film goes on. Each side is told why a party
   ended.
4. If the host started from a title (or from the player), the invite names it by its shared ids (TMDB, IMDb, TVDB), never by its name. The friend's
   Nixie looks it up in its own library under that profile's own limits: found, Join opens its page; not found, the card says "The title they picked
   wasn't found on the server you use. You can still join." The title is not named to a profile that may not see it.

5. **Remove** on the Friends page, for the friend an invite is out to or a party is on with (from either side): the invite is taken back, so their
   card goes, and the party ends. This PC reads "The watch party ended: you removed Sam from your friends."; the friend reads that the other left,
   never that they were removed. An Undo of the Remove brings the friend back, not the party.
   **The friend inbox turned off** (Settings, or the Friends page) does the same before it closes: an invite that is out is taken back ("The
   invite to Sam was taken back: you turned the friend inbox off."), and a party started with a friend's name ends ("The watch party ended:
   you turned the friend inbox off."; the friend reads that the other left). The switch waits two seconds at most for that word to go. A party
   made under Connect another way that doesn't use the relay goes on.
   **Standby** ends the party first and lets the inbox's connection go after, so the word that an invite is off is sent before the PC sleeps.
6. With friend status on (FRIEND-INBOX.md), the party's film is a film like any other: a friend set to "What I'm watching" reads "Watching" and
   the title, one set to "Online status" reads Online, and nobody but the invited friend learns of the party.

Everything the screen had before 1.23 (an address and a port, a direct invite, pasted codes, Send through the inbox) is under **Connect another way**,
closed, and works as it did. During a party started with a friend's name the section is not shown (that party has no code for a person to handle);
it is back after Leave.

## How the two PCs connect

Chosen by Nixie, in this order:

| The host's Direct link | The friend's Direct link | What happens |
|---|---|---|
| on | on | A direct link is tried (the 1.20 punch; the answer code travels back through the inbox and is taken by itself). If it can't be made, both go to the relay's room without a press. |
| on | off | The friend's Nixie makes no answer and looks up no address of its own. It tells the host's ("I come through the room") and both meet in the room. |
| off | either | The invite is for the room only. No address of either PC is looked up, and no STUN server is asked. |

SyncPlay is not part of this: it is a separate entry (the server's groups), as before.

**The relay is on while the friend inbox is on**, and off with it. 1.21 and 1.22 built the room but never gave it to the app's party, so no release
before 1.23 could use it. A hidden setting, `WatchRelay` (default true), turns the room off while keeping the inbox; then a party needs a direct link.

## What travels, and what changed on the wire

- **The invite:** the same `NXW1-` code, sealed for the friend as a kind-2 pack, as 1.21's "Send". Two optional fields were added, outside the signed
  bytes and left out when unused, so every invite 1.22 could read is written byte for byte as 1.22 wrote it:
  - `t`: the title's ids (`m;tmdb:603,imdb:tt0133093`, or `e;<episode ids>;<series ids>;<season>;<episode>`), at most 200 characters of
    letters, digits and `:,;-_`.
  - `m` = `room`: an invite for the relay's room only. Its host is `relay.invalid`, its port is 1 and it has no candidates, which Nixie 1.19 to 1.22
    read as "isn't a watch invite": an older Nixie can't dial anything because of it.
- **The answer:** the same `NXA1-` code as a kind-2 pack. The host's Nixie takes the one from the friend it invited, for the invite that is out, and
  drops the rest.
- **A note (new, kind 4):** `{"w":"no"|"room"|"off","i":"<32 hex>","v":1}`, sealed like any pack. `no`: Not now. `room`: the friend comes through
  the room. `off`: the host took the invite back. `i` is a hash of the invite's secret, so a note is only about the invite both hold. Nixie 1.21 and
  1.22 open kinds 1 to 3 and drop anything else, so they ignore a note.
- **A friend on 1.22** gets a 1.23 direct invite as before (filled in under Join; they press Join and Send), and the host's side still needs no paste.
  A room-only invite is of no use to them: the host then uses **Connect another way**.
- **A goodbye in the room (new):** a relayed party had none: the room's own "gone" is the relay's word and ends nothing, so the one left behind
  waited out 45 seconds of silence. Leave (and closing Nixie) now sends `{"t":"bye"}` under the party's keys, like every frame, and the other side
  is told at once: "The watch party ended: Sam left." A Nixie without it ignores the frame and waits out the silence, as before.
- No change to the relay (`tools/friend-inbox`): the room, its limits and its two words are 1.21's.

## After the review (1.23)

- **A one-click direct invite carries a mark** (`"m":"one"`, unsigned, written for no other invite). Only an invite with the mark is joined through
  the room when the friend's Direct link is off, and only such an invite falls back to the room after a failed punch (both ends check it). A direct
  invite made by hand, or by Nixie 1.22, behaves as in 1.22: "Turn on Direct link…" at once, and 1.22's line after a failed punch.
- **A card is for a friend on both sides.** Somebody added here who hasn't added this PC back can still send an invite; theirs is said and filled
  in under "Connect another way", as 1.22 did. One invite waits per friend, the oldest first.
- **A card is only for an invite Nixie connects by itself:** the relay's room, or a direct link between the two PCs. An invite that names an
  address its maker typed never gets a card, also from a friend on both sides, and Join dials no such address (it could name this PC or a
  device on its network, and that link is not encrypted). It is said and filled in under "Connect another way". While such an invite is in the box, a
  friend's or a pasted one, a line above Join says where it connects and who sees this PC's IP address: "This invite connects directly to
  <host>:<port>, not through the relay. Sam will see your IP address." (`WatchTogetherViewModel.AddressLine`; "Whoever made it" for a pasted
  one). Every host gets the line, loopback and a home network's too. It is Join's help text as well, so Narrator reads it on the button.
- **The title is looked up as the user who is signed in.** After a switch of user or server the lookup is made again; nothing found as somebody
  else is shown or opened. Join doesn't wait for the lookup; the title opens when it is found (8 s at most).
- **A guest who pressed Join is told when the host is gone:** the host's "off" ends the wait in words. When both invite each other, one invite
  goes on (the keys' order decides, the same on both PCs); the other host's Nixie takes its own back and keeps the card.
- **Closing Nixie** leaves the party and takes an invite back before the inbox is closed (2 s at most).
- **An invite with no address** (Direct link off) says on its waiting and ran-out lines that it needs Nixie 1.23 or newer on the friend's PC, and
  names "Connect another way".
- **An invite the relay hasn't taken yet** says so after 2 s instead of "Waiting for … to join". The inbox tries again about a minute after a failure.
- **The relay's paragraph** has two forms, one per Direct link setting.
- **Leave** never waits for the room's socket: the goodbye is sent behind it.

## What the relay sees of a relayed party

From the code (`RelayRoom`, `RelaySocket`, `RelayCipher`):

- **It sees:** a room id (SHA-256 over a label and the invite's secret, so only the two can name it), the two inbox keys' ids that opened it (the
  request is signed), when, how many frames and how big (frames are not padded, and a change is sent at once, so the moments of a pause or a seek show
  as traffic), and, as Cloudflare does for any request, the two IP addresses.
- **It can't read or change:** the position, pause state, speed, the title's id, the names and the clock pings. The hello is AES-256-GCM under a key
  made from the invite's secret; every later frame is AES-256-GCM under per-direction keys made from that secret and both sides' nonces, with a
  counter, so a frame can't be replayed, reordered or forged. The invite's secret reaches the friend sealed to their inbox key; the relay never has it.
- **It sees of the invite itself:** a sealed pack from one key to another, in 256-byte steps, like any suggestion.

The invite screen says this in one paragraph where an invite is made or answered. With the inbox off, the screen says what turning it on does (the
inbox's own text) beside the switch, and nothing is contacted until it is on.

## Tests

- `WatchFlowTests` (Core): two PCs in one process, each with its own inbox, party and flow, through a stand-in relay and room: Invite to in step with
  Direct link off; a direct link that works; one that fails and falls back; a friend with Direct link off; the answer taken with the host's screen
  open and closed; Not now; an invite that ran out; one from a friend removed since; one taken back; one during a film; a title this library lacks;
  a friend on 1.22; the pasted way beside it; the wire as 1.22 wrote it; the note; the title's ids; the chip; the screen's states.
- `WatchOneClickWiringTests` (app): the party has the relay, the screen keeps the older ways whole, the card, the chip, the rows.
- Off-screen, the real app against the Worker's code on this PC (its room too) and a friend played by `WatchHarnessPeer`:
  `tools\ui-harness\watchflow\run.ps1 -Exe <Nixie.exe> -Out <scratch> -Python <python.exe>`, in each theme.
