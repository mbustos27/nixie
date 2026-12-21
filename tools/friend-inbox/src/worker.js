// Nixie friend inbox relay (1.21 draft; design in docs/FRIEND-INBOX.md). Holds only sealed text addressed to a key hash, one Durable
// Object per box (box.js), and pushes it to the owner's open socket. Requests are signed with Ed25519: PUT by the sender; GET, DELETE
// and the socket by the box's owner. Signed text, one per line: "nixie-inbox-v1", host, METHOD, path with its query, timestamp (ms), SHA-256
// of the body (hex): good for this relay, this request and this body only. Headers: X-Key (base64url public key), X-Ts, X-Sig.

import { b64uToBytes, bytesToB64u, keyHash } from './bytes.js';

export { b64uToBytes, bytesToB64u, keyHash };

export const MAX_PACK = 16384;
export const CLOCK_SKEW_MS = 5 * 60 * 1000;
const SEALED = /^[A-Za-z0-9._-]+$/; // what a sealed pack is made of: anything readable is refused

const enc = new TextEncoder();

export function json(status, obj, headers = {}) {
  return new Response(JSON.stringify(obj), { status, headers: { 'content-type': 'application/json', 'cache-control': 'no-store', ...headers } });
}

// The body's bytes, or null past MAX_PACK: a big upload is dropped as it arrives, never held whole.
export async function readBody(request) {
  if (Number(request.headers.get('content-length') ?? 0) > MAX_PACK) return null;
  if (!request.body) return new Uint8Array(0);
  const reader = request.body.getReader(), all = new Uint8Array(MAX_PACK);
  for (let size = 0; ;) {
    const { done, value } = await reader.read();
    if (done) return all.subarray(0, size);
    if (size + value.byteLength > MAX_PACK) { await reader.cancel(); return null; }
    all.set(value, size);
    size += value.byteLength;
  }
}

// Returns { hash, request } for a good signature, or a Response to send back. `request` tells a copy: its id is over the key and the signed
// text (not the headers, whose base64 can be written in more than one way), and past `until` the clock check refuses the copy by itself.
export async function authenticate(request, now, body = new Uint8Array(0)) {
  const k = request.headers.get('X-Key'), ts = request.headers.get('X-Ts'), sig = request.headers.get('X-Sig');
  if (!k || !ts || !sig) return json(401, { error: 'unsigned' });
  const t = Number(ts);
  if (!Number.isFinite(t) || Math.abs(now - t) > CLOCK_SKEW_MS) return json(401, { error: 'clock' });
  try {
    const pub = b64uToBytes(k);
    if (pub.length !== 32) return json(401, { error: 'key' });
    const key = await crypto.subtle.importKey('raw', pub, { name: 'Ed25519' }, false, ['verify']);
    const url = new URL(request.url);
    const text = ['nixie-inbox-v1', url.host, request.method, url.pathname + url.search, ts, await keyHash(body)].join('\n');
    const ok = await crypto.subtle.verify('Ed25519', key, b64uToBytes(sig), enc.encode(text));
    if (!ok) return json(401, { error: 'signature' });
    const hash = await keyHash(pub);
    return { hash, request: { id: await keyHash(enc.encode(hash + '\n' + text)), until: t + CLOCK_SKEW_MS + 60 * 1000 } };
  } catch {
    return json(401, { error: 'signature' });
  }
}

// Whose connection a request came over: Cloudflare sets this header itself, a client can't. A home or a server gets a whole IPv6 /64, so
// that counts as one address. Null off Cloudflare (tests), where only the limits by key hold.
export function addressOf(request) {
  const ip = request.headers.get('CF-Connecting-IP');
  if (!ip?.includes(':')) return ip || null;
  const [head, tail] = ip.toLowerCase().split('::').map((side) => side.split(':').filter(Boolean));
  const all = tail ? [...head, ...Array(Math.max(0, 8 - head.length - tail.length)).fill('0'), ...tail] : head;
  return all.slice(0, 4).map((group) => parseInt(group, 16).toString(16)).join(':') + '::/64';
}

// wrangler.toml's [[ratelimits]], for every path (index.js asks first): a refusal, or null. It comes before the body, the signature and any
// box, so a flood from one address costs as little as it can.
export async function tooMany(request, env) {
  const address = addressOf(request);
  if (!address || !env.BY_ADDRESS || (await env.BY_ADDRESS.limit({ key: address })).success) return null;
  return json(429, { error: 'slow down' }, { 'retry-after': '60' });
}

export async function handle(request, env, now = Date.now()) {
  const url = new URL(request.url);
  const m = /^\/box\/([0-9a-f]{64})(?:\/(live|\d{1,15}))?$/.exec(url.pathname);
  if (!m) return json(404, { error: 'not found' });
  const [, box, rest] = m;
  const boxOf = (hash) => env.BOX.get(env.BOX.idFromName(hash));

  const put = request.method === 'PUT' && !rest;
  const list = request.method === 'GET' && !rest;
  const live = request.method === 'GET' && rest === 'live';
  const remove = request.method === 'DELETE' && rest && rest !== 'live';
  if (!put && !list && !live && !remove) return json(405, { error: 'method' });
  if (live && request.headers.get('Upgrade')?.toLowerCase() !== 'websocket') return json(426, { error: 'websocket only' }, { upgrade: 'websocket' });

  const bytes = put ? await readBody(request) : undefined;
  if (bytes === null) return json(413, { error: 'too large' });
  const who = await authenticate(request, now, bytes);
  if (who instanceof Response) return who;

  if (put) {
    const body = new TextDecoder().decode(bytes);
    if (body.length === 0) return json(400, { error: 'empty' });
    if (!SEALED.test(body)) return json(400, { error: 'not sealed' });
    const turn = await boxOf(who.hash).takeWrite(now, who.request);
    if (turn.again) return json(401, { error: 'used' });
    if (!turn.ok) return json(429, { error: 'slow down' }, { 'retry-after': String(turn.wait) });
    const kept = await boxOf(box).put(body, now, who.hash, addressOf(request));
    // no Retry-After: it tells Nixie that only this box is shut, so what is for other friends still goes out
    return kept.full ? json(429, { error: 'box full' }) : json(201, { id: kept.id });
  }

  if (who.hash !== box) return json(403, { error: 'not your box' });
  if (remove) {
    await boxOf(box).remove(Number(rest));
    return json(200, { ok: true });
  }

  const since = Number(url.searchParams.get('since') ?? 0);
  if (!Number.isSafeInteger(since) || since < 0) return json(400, { error: 'since' });
  if (live && !(await boxOf(box).first(now, who.request))) return json(401, { error: 'used' });
  if (live) return boxOf(box).fetch(new Request(`https://box/live?since=${since}`, { headers: { Upgrade: 'websocket' } }));
  return json(200, { packs: await boxOf(box).list(since, now) });
}
