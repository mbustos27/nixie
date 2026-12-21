// A tiny in-memory stand-in for the D1 calls the Worker makes. It matches the Worker's exact SQL strings, so a changed query fails the tests loudly.
// With `ms`, an answer takes that long to come back, as D1's do, so requests sent together overlap.
export function fakeDb(ms = 0) {
  const sent = async (v) => { if (ms) await new Promise((r) => setTimeout(r, ms)); return v; };
  const packs = []; const rate = new Map(); let seq = 0;
  const q = (sql) => sql.replace(/\s+/g, ' ').trim();
  function run(sql, a) {
    sql = q(sql);
    if (sql === 'INSERT INTO rate (sender, hour, n) VALUES (?, ?, 1) ON CONFLICT(sender, hour) DO UPDATE SET n = n + 1 WHERE n < ? RETURNING n') {
      const k = a[0] + '|' + a[1], n = (rate.get(k) ?? 0) + 1;
      if (rate.has(k) && rate.get(k) >= a[2]) return { first: null };
      rate.set(k, n); return { first: { n } };
    }
    if (sql === 'INSERT INTO pack (box, body, created) SELECT ?, ?, ? WHERE (SELECT COUNT(*) FROM pack WHERE box = ? AND created > ?) < ? RETURNING id') {
      if (packs.filter((p) => p.box === a[3] && p.created > a[4]).length >= a[5]) return { first: null };
      const id = ++seq; packs.push({ id, box: a[0], body: a[1], created: a[2] }); return { first: { id } };
    }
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
        first: () => sent(run(sql, a).first ?? null),
        all: () => sent(run(sql, a).all),
        run: () => sent(run(sql, a)),
      }) };
    },
  };
}
