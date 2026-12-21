// Stand-ins for what box.js uses of a Durable Object: its SQLite (node's own, so the SQL really runs), its alarm and its sockets.
// test/runtime.test.js runs the same Worker in Cloudflare's own runtime.
import { DatabaseSync } from 'node:sqlite';
import { Box } from '../src/box.js';

function fakeCtx() {
  const db = new DatabaseSync(':memory:');
  const sockets = [];
  const ctx = {
    alarmAt: null,
    storage: {
      sql: {
        exec(sql, ...args) {
          const rows = db.prepare(sql).all(...args).map((r) => ({ ...r }));
          return { toArray: () => rows, one: () => { if (rows.length !== 1) throw new Error(`one() of ${rows.length}`); return rows[0]; } };
        },
      },
      getAlarm: async () => ctx.alarmAt,
      setAlarm: async (at) => { ctx.alarmAt = at; },
    },
    acceptWebSocket: (ws) => { sockets.push(ws); },
    getWebSockets: () => sockets.filter((s) => !s.closed),
  };
  return ctx;
}

export function fakeBoxes() {
  const boxes = new Map();
  const at = (name) => { if (!boxes.has(name)) boxes.set(name, new Box(fakeCtx())); return boxes.get(name); };
  return { at, idFromName: (name) => name, get: at, packs: (name) => at(name).sql.exec('SELECT * FROM pack ORDER BY id').toArray() };
}

export function fakeSocket() {
  let kept = null;
  return {
    sent: [], closed: null,
    send(text) { this.sent.push(JSON.parse(text)); },
    close(code, reason) { this.closed = { code, reason }; },
    serializeAttachment: (v) => { kept = structuredClone(v); },
    deserializeAttachment: () => kept,
  };
}
