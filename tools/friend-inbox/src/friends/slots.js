// Friend sync slots (docs/FRIEND-INBOX.md): the latest sealed value per (writer, tag) in one box, written only by keys the box's owner let in.
// Slots lives in the box's own Durable Object (index.js), so a write and the nudge that follows can't be apart. slotRoutes is the HTTP side.
import { authenticate, json, readBody } from '../worker.js';

export { MAX_PACK as MAX_SLOT } from '../worker.js';
export const MAX_GRANTS = 16;
export const MAX_SLOTS_PER_WRITER = 32;
export const MAX_SLOT_WRITES_PER_HOUR = 240;
export const MIN_TTL_S = 60;
export const MAX_TTL_S = 30 * 24 * 3600;
export const SLOT_PAGE = 50;

const HOUR = 3600 * 1000;
const SEALED = /^[A-Za-z0-9._-]+$/;

export class Slots {
  constructor(ctx, box) {
    this.sql = ctx.storage.sql;
    this.box = box;
    this.sql.exec('CREATE TABLE IF NOT EXISTS slot_grant (writer TEXT PRIMARY KEY) WITHOUT ROWID');
    // A write replaces the row, so it gets a new, higher id: that id is the reader's cursor.
    this.sql.exec(`CREATE TABLE IF NOT EXISTS slot (id INTEGER PRIMARY KEY AUTOINCREMENT, writer TEXT NOT NULL, tag TEXT NOT NULL, body TEXT NOT NULL,
      updated INTEGER NOT NULL, expires INTEGER NOT NULL, UNIQUE (writer, tag))`);
    this.sql.exec('CREATE TABLE IF NOT EXISTS slot_rate (writer TEXT NOT NULL, hour INTEGER NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (writer, hour)) WITHOUT ROWID');
  }

  // False for a copy of a signed change that was made already: an old grant or value must not come back. Nothing is kept for a key that wasn't let in.
  async once(who, owners, request, now) {
    if (!owners && this.count('SELECT COUNT(*) AS n FROM slot_grant WHERE writer = ?', who) === 0) return true; // it can change nothing
    return this.box.first(now, request);
  }

  // False when the box has let in as many keys as it may.
  grant(writer) {
    if (this.count('SELECT COUNT(*) AS n FROM slot_grant WHERE writer <> ?', writer) >= MAX_GRANTS) return false;
    this.sql.exec('INSERT OR IGNORE INTO slot_grant (writer) VALUES (?)', writer);
    return true;
  }

  revoke(writer) {
    this.sql.exec('DELETE FROM slot_grant WHERE writer = ?', writer);
    this.sql.exec('DELETE FROM slot WHERE writer = ?', writer);
  }

  // { id }, or { status, error, wait? } when it isn't taken.
  async write({ writer, tag, seconds, body }, now) {
    if (this.count('SELECT COUNT(*) AS n FROM slot_grant WHERE writer = ?', writer) === 0) return { status: 403, error: 'not let in' };
    const hour = Math.floor(now / HOUR);
    if (this.count('SELECT COUNT(*) AS n FROM slot_rate WHERE writer = ? AND hour = ? AND n >= ?', writer, hour, MAX_SLOT_WRITES_PER_HOUR) > 0) {
      return { status: 429, error: 'slow down', wait: Math.ceil(((hour + 1) * HOUR - now) / 1000) };
    }
    if (this.count('SELECT COUNT(*) AS n FROM slot WHERE writer = ? AND tag <> ? AND expires > ?', writer, tag, now) >= MAX_SLOTS_PER_WRITER) {
      return { status: 409, error: 'too many slots' };
    }
    this.sql.exec('INSERT INTO slot_rate (writer, hour, n) VALUES (?, ?, 1) ON CONFLICT(writer, hour) DO UPDATE SET n = n + 1', writer, hour);
    const { id } = this.sql.exec('INSERT OR REPLACE INTO slot (writer, tag, body, updated, expires) VALUES (?, ?, ?, ?, ?) RETURNING id', writer, tag, body, now, now + seconds * 1000).one();
    this.box.nudge('slot');
    await this.box.wakeBy(now + 24 * HOUR); // once a day is enough: a read leaves out what has run out
    return { id };
  }

  takeBack(writer, tag) {
    this.sql.exec('DELETE FROM slot WHERE writer = ? AND tag = ?', writer, tag);
  }

  list(since, now) {
    return this.sql.exec('SELECT id, body, updated, expires FROM slot WHERE id > ? AND expires > ? ORDER BY id LIMIT ?', since, now, SLOT_PAGE).toArray();
  }

  // The owner turned it off. Rows go one by one, not the storage, so ids are never given twice.
  wipe() {
    for (const table of ['slot_grant', 'slot', 'slot_rate', 'pack', 'origin', 'salt']) this.sql.exec(`DELETE FROM ${table}`);
  }

  // Deletes what has run out; when to look again, or Infinity.
  sweep(now) {
    this.sql.exec('DELETE FROM slot WHERE expires <= ?', now);
    this.sql.exec('DELETE FROM slot_rate WHERE hour < ?', Math.floor(now / HOUR));
    return this.count('SELECT (SELECT COUNT(*) FROM slot) + (SELECT COUNT(*) FROM slot_rate) AS n') > 0 ? now + 24 * HOUR : Infinity;
  }

  count(sql, ...args) {
    return this.sql.exec(sql, ...args).one().n;
  }
}

/** Answers a /grant, /slot or /me request, or null when the path is none of them. */
export async function slotRoutes(request, env, now) {
  const url = new URL(request.url);
  const part = url.pathname.split('/');
  const [, area, box, third, ttl] = part;
  if (!['grant', 'slot', 'me'].includes(area)) return null;
  const shape = { grant: /^[0-9a-f]{64}$/, slot: /^[0-9a-f]{32}$/ }[area];
  if (!/^[0-9a-f]{64}$/.test(box ?? '') || (part.length > 3 && !shape?.test(third))) return json(404, { error: 'not found' });

  const call = `${request.method} ${area} ${part.length}`;
  const owners = ['PUT grant 4', 'DELETE grant 4', 'DELETE me 3', 'GET slot 3'].includes(call);
  if (!owners && !['PUT slot 5', 'DELETE slot 4'].includes(call)) return json(405, { error: 'method' });

  const bytes = call === 'PUT slot 5' ? await readBody(request) : undefined;
  if (bytes === null) return json(413, { error: 'too large' });
  const who = await authenticate(request, now, bytes);
  if (who instanceof Response) return who;
  if (owners && who.hash !== box) return json(403, { error: 'not your box' });
  const slots = env.BOX.get(env.BOX.idFromName(box));

  if (request.method !== 'GET' && !(await slots.slotsOnce(who.hash, owners, who.request, now))) return json(401, { error: 'used' });

  switch (call) {
    case 'PUT grant 4':
      return (await slots.grantSlots(third)) ? json(200, { ok: true }) : json(409, { error: 'too many grants' });
    case 'DELETE grant 4':
      await slots.revokeSlots(third);
      return json(200, { ok: true });
    case 'DELETE me 3':
      await slots.wipe();
      return json(200, { ok: true });
    case 'DELETE slot 4':
      await slots.takeBackSlot(who.hash, third);
      return json(200, { ok: true });
    case 'GET slot 3': {
      const since = Number(url.searchParams.get('since') ?? 0);
      if (!Number.isSafeInteger(since) || since < 0) return json(400, { error: 'since' });
      const rows = await slots.listSlots(since, now);
      return json(200, { now, more: rows.length === SLOT_PAGE, slots: rows });
    }
    default: {
      const seconds = /^\d{1,7}$/.test(ttl) ? Number(ttl) : 0;
      if (seconds < MIN_TTL_S || seconds > MAX_TTL_S) return json(400, { error: 'ttl' });
      const body = new TextDecoder().decode(bytes);
      if (!SEALED.test(body)) return json(400, { error: 'not sealed' });
      const kept = await slots.writeSlot({ writer: who.hash, tag: third, seconds, body }, now);
      return kept.id ? json(201, { id: kept.id }) : json(kept.status, { error: kept.error }, kept.wait ? { 'retry-after': String(kept.wait) } : {});
    }
  }
}
