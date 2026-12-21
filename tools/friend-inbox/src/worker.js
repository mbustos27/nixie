// Nixie friend inbox relay (1.21 draft; design in docs/FRIEND-INBOX.md). Holds only sealed text addressed to a key hash, one Durable
// Object per box (box.js), and pushes it to the owner's open socket. Requests are signed with Ed25519: PUT by the sender; GET, DELETE
// and the socket by the box's owner. Signed text: METHOD "\n" path "\n" timestamp(ms). Headers: X-Key (base64url public key), X-Ts, X-Sig.

export const MAX_PACK = 16384;
export const CLOCK_SKEW_MS = 5 * 60 * 1000;
const SEALED = /^[A-Za-z0-9._-]+$/; // what a sealed pack is made of: anything readable is refused

const enc = new TextEncoder();

export function b64uToBytes(s) {
  const p = s.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (s.length % 4)) % 4);
  return Uint8Array.from(atob(p), (c) => c.charCodeAt(0));
}
export function bytesToB64u(b) {
  return btoa(String.fromCharCode(...b)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
export async function keyHash(pubBytes) {
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', pubBytes));
  return [...d].map((x) => x.toString(16).padStart(2, '0')).join('');
}

export function json(status, obj, headers = {}) {
  return new Response(JSON.stringify(obj), { status, headers: { 'content-type': 'application/json', 'cache-control': 'no-store', ...headers } });
}

// Returns { hash } for a good signature, or a Response to send back.
export async function authenticate(request, now) {
  const k = request.headers.get('X-Key'), ts = request.headers.get('X-Ts'), sig = request.headers.get('X-Sig');
  if (!k || !ts || !sig) return json(401, { error: 'unsigned' });
  const t = Number(ts);
  if (!Number.isFinite(t) || Math.abs(now - t) > CLOCK_SKEW_MS) return json(401, { error: 'clock' });
  try {
    const pub = b64uToBytes(k);
    if (pub.length !== 32) return json(401, { error: 'key' });
    const key = await crypto.subtle.importKey('raw', pub, { name: 'Ed25519' }, false, ['verify']);
    const path = new URL(request.url).pathname;
    const ok = await crypto.subtle.verify('Ed25519', key, b64uToBytes(sig), enc.encode(`${request.method}\n${path}\n${ts}`));
    if (!ok) return json(401, { error: 'signature' });
    return { hash: await keyHash(pub) };
  } catch {
    return json(401, { error: 'signature' });
  }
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

  const who = await authenticate(request, now);
  if (who instanceof Response) return who;

  if (put) {
    if (Number(request.headers.get('content-length') ?? 0) > MAX_PACK) return json(413, { error: 'too large' });
    const body = await request.text();
    if (body.length === 0) return json(400, { error: 'empty' });
    if (body.length > MAX_PACK) return json(413, { error: 'too large' });
    if (!SEALED.test(body)) return json(400, { error: 'not sealed' });
    const turn = await boxOf(who.hash).takeWrite(now);
    if (!turn.ok) return json(429, { error: 'slow down' }, { 'retry-after': String(turn.wait) });
    const kept = await boxOf(box).put(body, now);
    return kept.full ? json(429, { error: 'box full' }) : json(201, { id: kept.id });
  }

  if (who.hash !== box) return json(403, { error: 'not your box' });
  if (remove) {
    await boxOf(box).remove(Number(rest));
    return json(200, { ok: true });
  }

  const since = Number(url.searchParams.get('since') ?? 0);
  if (!Number.isSafeInteger(since) || since < 0) return json(400, { error: 'since' });
  if (live) return boxOf(box).fetch(new Request(`https://box/live?since=${since}`, { headers: { Upgrade: 'websocket' } }));
  return json(200, { packs: await boxOf(box).list(since, now) });
}
