// Nixie friend inbox relay (1.21 draft; design in docs/FRIEND-INBOX.md). Stores only sealed packs addressed to a key hash.
// Requests are signed with Ed25519: PUT by the sender, GET and DELETE by the box's owner.
// The entry point is index.js: workerd refuses to start a Worker whose entry module exports plain values, as this one does.
// Signed text: METHOD "\n" path "\n" timestamp(ms). Headers: X-Key (base64url public key), X-Ts, X-Sig (base64url).

export const MAX_PACK = 4096;
export const MAX_PER_BOX = 50;
export const MAX_WRITES_PER_HOUR = 20;
export const MAX_AGE_MS = 30 * 24 * 3600 * 1000;
export const CLOCK_SKEW_MS = 5 * 60 * 1000;
export const LIST_LIMIT = 50;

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

export function json(status, obj) {
  return new Response(JSON.stringify(obj), { status, headers: { 'content-type': 'application/json', 'cache-control': 'no-store' } });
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

const HASH = /^[0-9a-f]{64}$/;

export async function handle(request, env, now = Date.now()) {
  const url = new URL(request.url);
  const m = /^\/box\/([0-9a-f]{64})(?:\/(\d{1,15}))?$/.exec(url.pathname);
  if (!m) return json(404, { error: 'not found' });
  const [, box, idStr] = m;
  const db = env.DB;

  if (request.method === 'PUT' && !idStr) {
    const a = await authenticate(request, now);
    if (a instanceof Response) return a;
    const body = await request.text();
    if (body.length === 0) return json(400, { error: 'empty' });
    if (body.length > MAX_PACK) return json(413, { error: 'too large' });
    const hour = Math.floor(now / 3600000);
    const r = await db.prepare('SELECT n FROM rate WHERE sender = ? AND hour = ?').bind(a.hash, hour).first();
    if (r && r.n >= MAX_WRITES_PER_HOUR) return json(429, { error: 'slow down' });
    const c = await db.prepare('SELECT COUNT(*) AS n FROM pack WHERE box = ?').bind(box).first();
    if (c.n >= MAX_PER_BOX) return json(429, { error: 'box full' });
    await db.prepare('INSERT INTO rate (sender, hour, n) VALUES (?, ?, 1) ON CONFLICT(sender, hour) DO UPDATE SET n = n + 1').bind(a.hash, hour).run();
    const res = await db.prepare('INSERT INTO pack (box, body, created) VALUES (?, ?, ?)').bind(box, body, now).run();
    return json(201, { id: res.meta.last_row_id });
  }

  if (request.method === 'GET' && !idStr) {
    const a = await authenticate(request, now);
    if (a instanceof Response) return a;
    if (a.hash !== box) return json(403, { error: 'not your box' });
    const since = Number(url.searchParams.get('since') ?? 0);
    if (!Number.isInteger(since) || since < 0) return json(400, { error: 'since' });
    const rows = await db.prepare('SELECT id, body, created FROM pack WHERE box = ? AND id > ? AND created > ? ORDER BY id LIMIT ?')
      .bind(box, since, now - MAX_AGE_MS, LIST_LIMIT).all();
    return json(200, { packs: rows.results });
  }

  if (request.method === 'DELETE' && idStr) {
    const a = await authenticate(request, now);
    if (a instanceof Response) return a;
    if (a.hash !== box) return json(403, { error: 'not your box' });
    await db.prepare('DELETE FROM pack WHERE box = ? AND id = ?').bind(box, Number(idStr)).run();
    return json(200, { ok: true });
  }

  return json(405, { error: 'method' });
}

export async function sweep(env, now = Date.now()) {
  await env.DB.prepare('DELETE FROM pack WHERE created <= ?').bind(now - MAX_AGE_MS).run();
  await env.DB.prepare('DELETE FROM rate WHERE hour < ?').bind(Math.floor(now / 3600000) - 1).run();
}
