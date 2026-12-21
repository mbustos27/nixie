// One inbox box: the logic of the Durable Object in index.js, free of Cloudflare imports so Node can test it (test/fakes.js).
// A box is named by the SHA-256 of its owner's key. It holds the packs waiting for that owner, the owner's open sockets, and how
// much that same key has written this hour (a sender's count lives in the sender's own box, so no table names who wrote to whom).
// Every change and the push that follows it run without an await between them, so a pack can't fall between a socket's backlog and its live pushes.

export const MAX_PER_BOX = 200;
export const MAX_WRITES_PER_HOUR = 120;
export const MAX_AGE_MS = 30 * 24 * 3600 * 1000;
export const LIST_LIMIT = 50;
export const MAX_SOCKETS = 4;
const HOUR = 3600 * 1000;
const MAX_FRAME = 200;

// Close codes a client can tell apart (4000 to 4999 are an application's own).
export const CLOSE_REPLACED = 4001;
export const CLOSE_BAD_FRAME = 1008;

export class Box {
  constructor(ctx) {
    this.ctx = ctx;
    this.sql = ctx.storage.sql;
    // AUTOINCREMENT, and rows deleted one by one rather than the storage cleared: an id is never given twice, so a client's "since" stays true.
    this.sql.exec('CREATE TABLE IF NOT EXISTS pack (id INTEGER PRIMARY KEY AUTOINCREMENT, body TEXT NOT NULL, created INTEGER NOT NULL)');
    this.sql.exec('CREATE TABLE IF NOT EXISTS rate (hour INTEGER PRIMARY KEY, n INTEGER NOT NULL)');
  }

  // Counts one write by this box's owner. { ok } or { wait } in seconds until the next hour.
  async takeWrite(now) {
    const hour = Math.floor(now / HOUR);
    const n = this.sql.exec('SELECT n FROM rate WHERE hour = ?', hour).toArray()[0]?.n ?? 0;
    if (n >= MAX_WRITES_PER_HOUR) return { ok: false, wait: Math.ceil(((hour + 1) * HOUR - now) / 1000) };
    this.sql.exec('DELETE FROM rate WHERE hour < ?', hour);
    this.sql.exec('INSERT INTO rate (hour, n) VALUES (?, 1) ON CONFLICT(hour) DO UPDATE SET n = n + 1', hour);
    await this.wakeBy(now + 2 * HOUR);
    return { ok: true };
  }

  // Keeps a pack and pushes it to every open socket. { id } or { full: true }.
  async put(body, now) {
    this.sql.exec('DELETE FROM pack WHERE created <= ?', now - MAX_AGE_MS);
    if (this.sql.exec('SELECT COUNT(*) AS n FROM pack').one().n >= MAX_PER_BOX) return { full: true };
    const { id } = this.sql.exec('INSERT INTO pack (body, created) VALUES (?, ?) RETURNING id', body, now).one();
    for (const ws of this.ctx.getWebSockets()) this.push(ws, { t: 'pack', id, body });
    await this.wakeBy(now + MAX_AGE_MS);
    return { id };
  }

  list(since, now, limit = LIST_LIMIT) {
    return this.sql.exec('SELECT id, body, created FROM pack WHERE id > ? AND created > ? ORDER BY id LIMIT ?', since, now - MAX_AGE_MS, limit).toArray();
  }

  remove(id) {
    this.sql.exec('DELETE FROM pack WHERE id = ?', id);
  }

  // Takes the owner's new socket (index.js made the pair, worker.js checked the signature): hello, then all that waits, then pushes from put().
  join(ws, since, now) {
    const open = this.ctx.getWebSockets();
    this.ctx.acceptWebSocket(ws);
    // a PC that lost its network leaves sockets behind that look open: the oldest go first
    const openedAt = (s) => s.deserializeAttachment()?.at ?? 0;
    open.sort((a, b) => openedAt(a) - openedAt(b));
    for (const old of open.slice(0, Math.max(0, open.length - MAX_SOCKETS + 1))) this.close(old, CLOSE_REPLACED, 'replaced');
    ws.serializeAttachment({ at: now });
    const rows = this.list(since, now, MAX_PER_BOX);
    this.push(ws, { t: 'hello', waiting: rows.length });
    for (const { id, body } of rows) this.push(ws, { t: 'pack', id, body });
  }

  // Tells the owner's open sockets that something of theirs changed elsewhere (a slot, a room): `what` is a fixed word, never data. Kept nowhere.
  nudge(what) {
    for (const ws of this.ctx.getWebSockets()) this.push(ws, { t: 'nudge', what });
  }

  // The one thing a client says: {"t":"read","id":N}, the DELETE of the socket. Only the owner has a socket here.
  message(ws, text) {
    let m = null;
    try { m = typeof text === 'string' && text.length <= MAX_FRAME ? JSON.parse(text) : null; } catch { /* closed below */ }
    if (m?.t === 'read' && Number.isSafeInteger(m.id) && m.id > 0) return this.remove(m.id);
    this.close(ws, CLOSE_BAD_FRAME, 'frame');
  }

  // Sweeps what is past its time, and sleeps until the next thing that will be (`also`: when friends/slots.js wants to look again).
  async alarm(now, also = Infinity) {
    this.sql.exec('DELETE FROM pack WHERE created <= ?', now - MAX_AGE_MS);
    this.sql.exec('DELETE FROM rate WHERE hour < ?', Math.floor(now / HOUR));
    const oldest = this.sql.exec('SELECT MIN(created) AS at FROM pack').one().at;
    const counting = this.sql.exec('SELECT COUNT(*) AS n FROM rate').one().n > 0;
    const next = Math.min(oldest === null ? Infinity : oldest + MAX_AGE_MS, counting ? now + HOUR : Infinity, also);
    if (next !== Infinity) await this.ctx.storage.setAlarm(next);
  }

  async wakeBy(at) {
    const set = await this.ctx.storage.getAlarm();
    if (set === null || set > at) await this.ctx.storage.setAlarm(at);
  }

  push(ws, frame) {
    try { ws.send(JSON.stringify(frame)); } catch { /* a socket on its way out: the pack waits for the next one */ }
  }

  close(ws, code, reason) {
    try { ws.close(code, reason); } catch { /* already closed */ }
  }
}
