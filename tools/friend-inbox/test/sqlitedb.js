// D1's calls over Node's own SQLite, running the real schema.sql: the queries are really parsed and run (fakedb.js only compares their text).
import { DatabaseSync } from 'node:sqlite';
import { readFileSync } from 'node:fs';

export function sqliteDb() {
  const db = new DatabaseSync(':memory:');
  db.exec(readFileSync(new URL('../schema.sql', import.meta.url), 'utf8'));
  return {
    raw: db,
    prepare(sql) {
      const statement = db.prepare(sql);
      return { bind: (...a) => ({
        first: async () => statement.get(...a) ?? null,
        all: async () => ({ results: statement.all(...a) }),
        run: async () => ({ meta: { last_row_id: Number(statement.run(...a).lastInsertRowid) } }),
      }) };
    },
    async batch(list) {
      db.exec('BEGIN');
      const out = [];
      for (const s of list) out.push(await s.run());
      db.exec('COMMIT');
      return out;
    },
  };
}
