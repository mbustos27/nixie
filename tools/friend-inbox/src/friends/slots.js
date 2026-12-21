// Friend sync slots (docs/FRIEND-INBOX.md): the latest sealed value per (box, writer, tag), written only by keys the box's owner let in.
import { authenticate, json } from '../worker.js';

export const MAX_SLOT = 16384;
export const MAX_GRANTS = 16;
export const MAX_SLOTS_PER_WRITER = 32;
export const MAX_SLOT_WRITES_PER_HOUR = 600;
export const MIN_TTL_S = 60;
export const MAX_TTL_S = 30 * 24 * 3600;
export const SLOT_PAGE = 50;

const HOUR_MS = 3600000;

/** Answers a /grant, /slot or /me request, or null when the path is none of them. */
export async function slotRoutes(request, env, now) {
  const url = new URL(request.url);
  const part = url.pathname.split('/');
  const [, area, box] = part;
  if (!['grant', 'slot', 'me'].includes(area)) return null;
  if (!/^[0-9a-f]{64}$/.test(box ?? '')) return json(404, { error: 'not found' });

  const who = await authenticate(request, now);
  if (who instanceof Response) return who;
  const mine = who.hash === box;
  const db = env.DB;
  const is = (method, length) => request.method === method && part.length === length;

  if (area === 'grant') {
    const writer = part[3];
    if (part.length !== 4 || !/^[0-9a-f]{64}$/.test(writer)) return json(404, { error: 'not found' });
    if (!mine) return json(403, { error: 'not your box' });
    if (is('PUT', 4)) return grant(db, box, writer);
    if (is('DELETE', 4)) {
      await db.batch([
        db.prepare('DELETE FROM slot_grant WHERE box = ? AND writer = ?').bind(box, writer),
        db.prepare('DELETE FROM slot WHERE box = ? AND writer = ?').bind(box, writer),
      ]);
      return json(200, { ok: true });
    }
    return json(405, { error: 'method' });
  }

  if (area === 'me') {
    if (!is('DELETE', 3)) return json(405, { error: 'method' });
    if (!mine) return json(403, { error: 'not your box' });
    await db.batch([
      db.prepare('DELETE FROM slot_grant WHERE box = ?').bind(box),
      db.prepare('DELETE FROM slot WHERE box = ?').bind(box),
      db.prepare('DELETE FROM slot WHERE writer = ?').bind(box),
      db.prepare('DELETE FROM pack WHERE box = ?').bind(box),
    ]);
    return json(200, { ok: true });
  }

  if (is('GET', 3)) {
    if (!mine) return json(403, { error: 'not your box' });
    return list(db, box, url.searchParams.get('since') ?? '0', now);
  }

  const tag = part[3];
  if (!/^[0-9a-f]{32}$/.test(tag ?? '')) return json(404, { error: 'not found' });
  if (is('PUT', 5)) return write(db, { box, writer: who.hash, tag, ttl: part[4] }, request, now);
  if (is('DELETE', 4)) {
    await db.prepare('DELETE FROM slot WHERE box = ? AND writer = ? AND tag = ?').bind(box, who.hash, tag).run();
    return json(200, { ok: true });
  }
  return json(405, { error: 'method' });
}

async function grant(db, box, writer) {
  const others = await db.prepare('SELECT COUNT(*) AS n FROM slot_grant WHERE box = ? AND writer <> ?').bind(box, writer).first();
  if (others.n >= MAX_GRANTS) return json(409, { error: 'too many grants' });
  await db.prepare('INSERT OR IGNORE INTO slot_grant (box, writer) VALUES (?, ?)').bind(box, writer).run();
  return json(200, { ok: true });
}

async function list(db, box, sinceText, now) {
  const since = Number(sinceText);
  if (!Number.isSafeInteger(since) || since < 0) return json(400, { error: 'since' });
  const rows = await db.prepare('SELECT id, body, updated, expires FROM slot WHERE box = ? AND id > ? AND expires > ? ORDER BY id LIMIT ?')
    .bind(box, since, now, SLOT_PAGE).all();
  return json(200, { now, more: rows.results.length === SLOT_PAGE, slots: rows.results });
}

async function write(db, { box, writer, tag, ttl }, request, now) {
  const seconds = /^\d{1,7}$/.test(ttl) ? Number(ttl) : 0;
  if (seconds < MIN_TTL_S || seconds > MAX_TTL_S) return json(400, { error: 'ttl' });
  if (Number(request.headers.get('content-length') ?? 0) > MAX_SLOT) return json(413, { error: 'too large' });

  const allowed = await db.prepare('SELECT 1 AS ok FROM slot_grant WHERE box = ? AND writer = ?').bind(box, writer).first();
  if (!allowed) return json(403, { error: 'not let in' });

  const body = await request.text();
  if (body.length === 0) return json(400, { error: 'empty' });
  if (body.length > MAX_SLOT) return json(413, { error: 'too large' });
  if (!/^[\w.-]+$/.test(body)) return json(400, { error: 'not a sealed value' });

  const hour = Math.floor(now / HOUR_MS);
  const rate = await db.prepare('INSERT INTO slot_rate (writer, hour, n) VALUES (?, ?, 1) ON CONFLICT(writer, hour) DO UPDATE SET n = n + 1 RETURNING n')
    .bind(writer, hour).first();
  if (rate.n > MAX_SLOT_WRITES_PER_HOUR) return json(429, { error: 'slow down' });

  // expired rows don't count: the sweep is only once a day
  const others = await db.prepare('SELECT COUNT(*) AS n FROM slot WHERE box = ? AND writer = ? AND tag <> ? AND expires > ?').bind(box, writer, tag, now).first();
  if (others.n >= MAX_SLOTS_PER_WRITER) return json(429, { error: 'too many slots' });

  const row = await db.prepare('INSERT OR REPLACE INTO slot (box, writer, tag, body, updated, expires) VALUES (?, ?, ?, ?, ?, ?) RETURNING id')
    .bind(box, writer, tag, body, now, now + seconds * 1000).first();
  return json(201, { id: row.id });
}

export async function sweepSlots(env, now = Date.now()) {
  await env.DB.batch([
    env.DB.prepare('DELETE FROM slot WHERE expires <= ?').bind(now),
    env.DB.prepare('DELETE FROM slot_rate WHERE hour < ?').bind(Math.floor(now / HOUR_MS) - 1),
  ]);
}
