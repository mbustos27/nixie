// Nixie friend inbox relay (1.21 draft; design in docs/FRIEND-INBOX.md). Stores only sealed packs addressed to a key hash.
// Requests are signed with Ed25519: PUT by the sender, GET and DELETE by the box's owner.
// Signed text, one per line: "nixie-inbox-v1", host, METHOD, path with its query, timestamp (ms), SHA-256 of the body (hex). So a signature
// is good for this relay, this request and this body only. Headers: X-Key (base64url public key), X-Ts, X-Sig (base64url).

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

function json(status, obj) {
  return new Response(JSON.stringify(obj), { status, headers: { 'content-type': 'application/json', 'cache-control': 'no-store' } });
}

// The body's bytes, or null once it passes MAX_PACK bytes: a big upload is dropped as it arrives, never held whole.
async function readBody(request) {
  if (Number(request.headers.get('Content-Length') ?? 0) > MAX_PACK) return null;
  if (!request.body) return new Uint8Array(0);
  const reader = request.body.getReader(), chunks = [];
  let size = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    size += value.byteLength;
    if (size > MAX_PACK) { await reader.cancel(); return null; }
    chunks.push(value);
  }
  const all = new Uint8Array(size);
  let at = 0;
  for (const c of chunks) { all.set(c, at); at += c.byteLength; }
  return all;
}

// Returns { hash } for a good signature, or a Response to send back.
async function authenticate(request, now, body = new Uint8Array(0)) {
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
    return { hash: await keyHash(pub) };
  } catch {
    return json(401, { error: 'signature' });
  }
}

export async function handle(request, env, now = Date.now()) {
  const url = new URL(request.url);
  const m = /^\/box\/([0-9a-f]{64})(?:\/(\d{1,15}))?$/.exec(url.pathname);
  if (!m) return json(404, { error: 'not found' });
  const [, box, idStr] = m;
  const db = env.DB;

  if (request.method === 'PUT' && !idStr) {
    const bytes = await readBody(request);
    if (bytes === null) return json(413, { error: 'too large' });
    const a = await authenticate(request, now, bytes);
    if (a instanceof Response) return a;
    if (bytes.length === 0) return json(400, { error: 'empty' });
    // a sealed pack is base64url text; anything else would grow when listed as JSON
    if (bytes.some((x) => x < 0x21 || x > 0x7e)) return json(400, { error: 'body' });
    const body = new TextDecoder().decode(bytes);
    // Both limits are checked by the statement that writes, so requests sent at the same moment can't all pass a check made before.
    const hour = Math.floor(now / 3600000);
    const r = await db.prepare('INSERT INTO rate (sender, hour, n) VALUES (?, ?, 1) ON CONFLICT(sender, hour) DO UPDATE SET n = n + 1 WHERE n < ? RETURNING n')
      .bind(a.hash, hour, MAX_WRITES_PER_HOUR).first();
    if (!r) return json(429, { error: 'slow down' });
    const res = await db.prepare('INSERT INTO pack (box, body, created) SELECT ?, ?, ? WHERE (SELECT COUNT(*) FROM pack WHERE box = ? AND created > ?) < ? RETURNING id')
      .bind(box, body, now, box, now - MAX_AGE_MS, MAX_PER_BOX).first();
    if (!res) return json(429, { error: 'box full' });
    return json(201, { id: res.id });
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

export default {
  fetch: (request, env) => handle(request, env),
  scheduled: (_event, env, ctx) => ctx.waitUntil(sweep(env)),
};
