# Watch together (1.19, Beta): the direct link's security model

Two ways in: a Jellyfin SyncPlay group (same server; the server is the authority) and the direct link (any two servers; this page). The research
note with the options is `docs\research_notes\watch-together-upnp.md` on main.

What a peer can and can't do, and what is not promised:

- **Who made an invite.** The host signs the invite (address, port, secret, expiry, name) with the friend key from the Friends page and puts the
  friend code in it. The guest checks the signature and then looks the key up among the friends it added: a match shows that friend's name as the
  one who made the invite; anything else (unsigned, altered, signed by someone not added) is shown as "an unknown host", and the name typed
  inside the invite is not shown at all.
- **Both sides prove the secret.** The guest answers the host's nonce with an HMAC (bound to both nonces); the host answers the guest's with its
  own HMAC. A stand-in on the path that never saw the invite can't do either.
- **After the hello every line is sealed:** `counter.mac.json`, an HMAC-SHA256 under a key per direction derived from the secret and both nonces,
  and the counter must rise. A stranger on the path can't make the other side pause, seek or change speed, nor replay an old line.
- **Not promised:** the lines are not encrypted (position, pause state, speed and a title id are readable on the path), and a path attacker can
  cut the link. Use a VPN (Tailscale) for privacy; the sealing is for integrity.
- **A stranger at the port** (the router option makes it reachable from the internet): at most 8 are talked to at once, each has 5 s to say a
  good hello, a line is cut off at 4 KB while it is read, a link that goes quiet for 45 s is dropped, nothing a peer sends can throw past its own
  connection, and the port closes (and the router mapping with it) as soon as the one friend is in, or when the invite's 30 minutes run out. The
  host listens on the address typed when it is one of this PC's own, and on every address only when it is not.
- **Numbers from a peer** are type-checked and range-checked before any arithmetic; anything out of range is ignored, and whatever else goes wrong
  ends the party with "something went wrong" instead of the app.
- **The router port** (Mono.Nat, off by default): one conversation with the router at a time; a close made for an earlier party never takes down the
  next party's mapping; a close the router refuses is tried once more, and the note file stays until it works (the next start retries); the mapping
  is asked for again every hour (a lease is two hours); the router at this PC's default gateway is preferred to any other device that answers.
- **SyncPlay with mpv's own controls:** a SyncPlay group's commands run through Nixie's player controls. With "Player controls: mpv" chosen they are
  not applied (the page still reports Ready and pings).
- **The friend key:** a friend id is 128 bits (32 hex characters). A damaged `social.json` is kept beside itself (`.damaged-<time>`), never
  silently replaced; when the key can't be read back, Friends says once that the friend code changed.
