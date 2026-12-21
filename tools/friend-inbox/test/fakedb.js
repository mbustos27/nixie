// A tiny in-memory stand-in for the D1 calls the Worker makes. It matches the Worker's exact SQL strings, so a changed query fails the tests loudly.
export function fakeDb() {
  const packs = []; const rate = new Map(); let seq = 0;
  const q = (sql) => sql.replace(/\s+/g, ' ').trim();
  function run(sql, a) {
    sql = q(sql);
    if (sql.startsWith('SELECT n FROM rate')) { const v = rate.get(a[0] + '|' + a[1]); return { first: v === undefined ? null : { n: v } }; }
    if (sql.startsWith('SELECT COUNT(*)')) return { first: { n: packs.filter((p) => p.box === a[0]).length } };
    if (sql.startsWith('INSERT INTO rate')) { const k = a[0] + '|' + a[1]; rate.set(k, (rate.get(k) ?? 0) + 1); return {}; }
    if (sql.startsWith('INSERT INTO pack')) { const id = ++seq; packs.push({ id, box: a[0], body: a[1], created: a[2] }); return { meta: { last_row_id: id } }; }
    if (sql.startsWith('SELECT id, body, created')) {
      const r = packs.filter((p) => p.box === a[0] && p.id > a[1] && p.created > a[2]).sort((x, y) => x.id - y.id).slice(0, a[3]);
      return { all: { results: r.map(({ id, body, created }) => ({ id, body, created })) } };
    }
    if (sql.startsWith('DELETE FROM pack WHERE box')) { const i = packs.findIndex((p) => p.box === a[0] && p.id === a[1]); if (i >= 0) packs.splice(i, 1); return {}; }
    if (sql.startsWith('DELETE FROM pack WHERE created')) { for (let i = packs.length - 1; i >= 0; i--) if (packs[i].created <= a[0]) packs.splice(i, 1); return {}; }
    if (sql.startsWith('DELETE FROM rate')) { for (const k of [...rate.keys()]) if (Number(k.split('|')[1]) < a[0]) rate.delete(k); return {}; }
    throw new Error('unexpected SQL: ' + sql);
  }
  return {
    packs, rate,
    prepare(sql) {
      return { bind: (...a) => ({
        first: async () => run(sql, a).first ?? null,
        all: async () => run(sql, a).all,
        run: async () => run(sql, a),
      }) };
    },
  };
}
