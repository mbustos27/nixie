import { test } from 'node:test';
import assert from 'node:assert/strict';
import { friendRoutes } from '../src/friends/index.js';
import { MAX_PER_BOX, KEPT_FOR_FRIENDS } from '../src/box.js';
import { MAX_GRANTS, MAX_SLOT, MAX_SLOTS_PER_WRITER, MAX_SLOT_WRITES_PER_HOUR, SLOT_PAGE } from '../src/friends/slots.js';
import { fakeBoxes, fakeSocket } from './fakes.js';
import { identity, signed } from './signing.js';

const NOW = 1_800_000_000_000;
const tag = (n) => n.toString(16).padStart(32, '0');

async function setup() {
  const env = { BOX: fakeBoxes() };
  const [sam, alex, eve] = await Promise.all([identity(), identity(), identity()]);
  let tick = 0; // no two requests are signed in the same millisecond
  const call = async (who, method, path, { body, now = NOW } = {}) => {
    const r = await friendRoutes(new Request('https://x.example' + path, { method, body, headers: await signed(who, method, path, now + tick++, { body }) }), env, now);
    return { status: r.status, ...(await r.json()) };
  };
  const put = (who, box, n, body, { ttl = 3600, now } = {}) => call(who, 'PUT', `/slot/${box.hash}/${tag(n)}/${ttl}`, { body, now });
  const read = (who, since = 0, now = NOW) => call(who, 'GET', `/slot/${who.hash}?since=${since}`, { now });
  const letIn = (owner, writer) => call(owner, 'PUT', `/grant/${owner.hash}/${writer.hash}`);
  const rows = (who, sql, ...args) => env.BOX.at(who.hash).sql.exec(sql, ...args).toArray();
  return { env, sam, alex, eve, call, put, read, letIn, rows };
}

test('only a key the owner let in can write; the owner reads it with the relay clock', async () => {
  const { sam, alex, eve, put, read, letIn } = await setup();
  assert.equal((await put(alex, sam, 1, 'NXT1.a')).status, 403);
  assert.equal((await letIn(sam, alex)).status, 200);
  assert.equal((await put(alex, sam, 1, 'NXT1.a')).status, 201);
  assert.equal((await put(eve, sam, 1, 'NXT1.e')).status, 403);
  const got = await read(sam);
  assert.equal(got.now, NOW);
  assert.equal(got.more, false);
  assert.deepEqual(got.slots.map((s) => [s.body, s.updated, s.expires]), [['NXT1.a', NOW, NOW + 3600_000]]);
});

test('a new value replaces the old one and shows up after the reader\'s cursor', async () => {
  const { sam, alex, put, read, letIn, rows } = await setup();
  await letIn(sam, alex);
  await put(alex, sam, 1, 'one');
  await put(alex, sam, 2, 'two');
  const cursor = (await read(sam)).slots.at(-1).id;
  assert.deepEqual((await read(sam, cursor)).slots, []);
  await put(alex, sam, 1, 'one-b');
  assert.deepEqual((await read(sam, cursor)).slots.map((s) => s.body), ['one-b']);
  assert.equal(rows(sam, 'SELECT id FROM slot').length, 2);
});

test('only the owner reads a box, lets keys in, or wipes it', async () => {
  const { sam, alex, call } = await setup();
  assert.equal((await call(alex, 'GET', `/slot/${sam.hash}`)).status, 403);
  assert.equal((await call(alex, 'PUT', `/grant/${sam.hash}/${alex.hash}`)).status, 403);
  assert.equal((await call(alex, 'DELETE', `/grant/${sam.hash}/${alex.hash}`)).status, 403);
  assert.equal((await call(alex, 'DELETE', `/me/${sam.hash}`)).status, 403);
});

test('an unsigned or stale request is refused', async () => {
  const { env, sam } = await setup();
  const url = `https://x.example/slot/${sam.hash}`;
  assert.equal((await friendRoutes(new Request(url), env, NOW)).status, 401);
  assert.equal((await friendRoutes(new Request(url, { headers: await signed(sam, 'GET', `/slot/${sam.hash}`, NOW - 6 * 60000) }), env, NOW)).status, 401);
});

test('the time limit and the value are covered by the signature', async () => {
  const { env, sam, alex, letIn } = await setup();
  await letIn(sam, alex);
  const headers = await signed(alex, 'PUT', `/slot/${sam.hash}/${tag(1)}/60`, NOW, { body: 'a' });
  const r = await friendRoutes(new Request(`https://x.example/slot/${sam.hash}/${tag(1)}/2592000`, { method: 'PUT', body: 'a', headers }), env, NOW);
  assert.equal(r.status, 401);
  const other = await friendRoutes(new Request(`https://x.example/slot/${sam.hash}/${tag(1)}/60`, { method: 'PUT', body: 'b', headers }), env, NOW);
  assert.equal(other.status, 401);
});

test('a slot is gone from reads once its time is up, and from the table after the sweep', async () => {
  const { env, sam, alex, put, read, letIn, rows } = await setup();
  await letIn(sam, alex);
  await put(alex, sam, 1, 'short', { ttl: 60 });
  await put(alex, sam, 2, 'long', { ttl: 7200 });
  const later = NOW + 10 * 60000; // past the minutes a copied request is remembered
  assert.deepEqual((await read(sam, 0, later)).slots.map((s) => s.body), ['long']);
  const box = env.BOX.at(sam.hash);
  assert.equal(box.ctx.alarmAt, NOW + 2 * 3600_000); // the remembered requests go first
  await box.alarm(later, box.slots.sweep(later));
  assert.deepEqual(rows(sam, 'SELECT body FROM slot').map((r) => r.body), ['long']);
  assert.equal(box.ctx.alarmAt, later + 24 * 3600_000); // looks again while something is left
  assert.equal(box.slots.sweep(later + 48 * 3600_000), Infinity);
});

test('taking a grant back deletes what that key left here, and it can no longer write', async () => {
  const { sam, alex, eve, call, put, read, letIn } = await setup();
  await letIn(sam, alex);
  await letIn(sam, eve);
  await put(alex, sam, 1, 'a');
  await put(eve, sam, 1, 'e');
  await call(sam, 'DELETE', `/grant/${sam.hash}/${alex.hash}`);
  assert.deepEqual((await read(sam)).slots.map((s) => s.body), ['e']);
  assert.equal((await put(alex, sam, 1, 'a')).status, 403);
});

test('a writer takes back only its own slot', async () => {
  const { sam, alex, eve, call, put, read, letIn } = await setup();
  await letIn(sam, alex);
  await letIn(sam, eve);
  await put(alex, sam, 1, 'a');
  await put(eve, sam, 1, 'e');
  assert.equal((await call(alex, 'DELETE', `/slot/${sam.hash}/${tag(1)}`)).status, 200);
  assert.deepEqual((await read(sam)).slots.map((s) => s.body), ['e']);
});

test('turning it off deletes the grants, slots and packs of this box and of no other', async () => {
  const { env, sam, alex, call, put, read, letIn } = await setup();
  await letIn(sam, alex);
  await letIn(alex, sam);
  await put(alex, sam, 1, 'to-sam');
  await put(sam, alex, 1, 'from-sam');
  for (const box of [sam.hash, alex.hash]) await env.BOX.at(box).put('p', NOW);
  assert.equal((await call(sam, 'DELETE', `/me/${sam.hash}`)).status, 200);
  assert.deepEqual((await read(sam)).slots, []);
  assert.deepEqual((await read(alex)).slots.map((s) => s.body), ['from-sam']);
  assert.equal((await put(alex, sam, 1, 'again')).status, 403);
  assert.deepEqual([env.BOX.packs(sam.hash).length, env.BOX.packs(alex.hash).length], [0, 1]);
});

test('limits: size, characters, time, grants, slots per writer and writes an hour', async () => {
  const { sam, alex, call, put, letIn, rows } = await setup();
  await letIn(sam, alex);
  assert.equal((await put(alex, sam, 1, 'x'.repeat(MAX_SLOT))).status, 201);
  assert.equal((await put(alex, sam, 1, 'x'.repeat(MAX_SLOT + 1))).status, 413);
  assert.equal((await put(alex, sam, 1, '')).status, 400);
  assert.equal((await put(alex, sam, 1, '{"title":"plain"}')).status, 400);
  assert.equal((await put(alex, sam, 1, 'x', { ttl: 59 })).status, 400);
  assert.equal((await put(alex, sam, 1, 'x', { ttl: 2592001 })).status, 400);

  for (let i = 1; i < MAX_GRANTS; i++) assert.equal((await call(sam, 'PUT', `/grant/${sam.hash}/${i.toString(16).padStart(64, '0')}`)).status, 200);
  assert.equal((await call(sam, 'PUT', `/grant/${sam.hash}/${'f'.repeat(64)}`)).status, 409);
  assert.equal((await letIn(sam, alex)).status, 200); // already in: not one more

  for (let i = 2; i <= MAX_SLOTS_PER_WRITER; i++) assert.equal((await put(alex, sam, i, 'x')).status, 201);
  assert.equal((await put(alex, sam, 99, 'x')).status, 409);
  assert.equal((await put(alex, sam, 5, 'y')).status, 201); // replacing is fine

  rows(sam, 'UPDATE slot_rate SET n = ?', MAX_SLOT_WRITES_PER_HOUR);
  assert.equal((await put(alex, sam, 5, 'z')).status, 429);
  assert.equal((await put(alex, sam, 5, 'z', { now: NOW + 3600_000 })).status, 201);
});

test('a full page says there is more, and the cursor walks through all of it', async () => {
  const { sam, read, rows } = await setup();
  for (let i = 0; i < SLOT_PAGE + 3; i++) rows(sam, 'INSERT INTO slot (writer, tag, body, updated, expires) VALUES (?, ?, ?, ?, ?)', 'w', tag(i), 'b' + i, NOW, NOW + 1000);
  const first = await read(sam);
  assert.equal(first.more, true);
  const second = await read(sam, first.slots.at(-1).id);
  assert.equal(second.more, false);
  assert.equal(new Set([...first.slots, ...second.slots].map((s) => s.body)).size, SLOT_PAGE + 3);
});

test('a slot row holds no names or addresses, and the inbox still gets its own paths', async () => {
  const { env, sam, alex, put, letIn, rows } = await setup();
  await letIn(sam, alex);
  await put(alex, sam, 1, 'a');
  assert.deepEqual(Object.keys(rows(sam, 'SELECT * FROM slot')[0]), ['id', 'writer', 'tag', 'body', 'updated', 'expires']);
  assert.equal(await friendRoutes(new Request(`https://x.example/box/${sam.hash}`), env, NOW), null);
  assert.equal((await friendRoutes(new Request('https://x.example/slot/zz'), env, NOW)).status, 404);
});

test('a write wakes the owner\'s open sockets with a word, never the value', async () => {
  const { env, sam, alex, put, letIn } = await setup();
  await letIn(sam, alex);
  const ws = fakeSocket();
  env.BOX.at(sam.hash).join(ws, 0, NOW);
  await put(alex, sam, 1, 'secret');
  assert.deepEqual(ws.sent, [{ t: 'hello', waiting: 0 }, { t: 'nudge', what: 'slot' }]);
});

test('a copy of a signed change is refused: an old grant, value or removal does not come back', async () => {
  const { env, sam, alex, call, read } = await setup();
  const make = async (who, method, path, ts, body) => new Request('https://x.example' + path, { method, body, headers: await signed(who, method, path, ts, { body }) });
  const send = async (r) => (await friendRoutes(r.clone(), env, NOW)).status;
  const grant = await make(sam, 'PUT', `/grant/${sam.hash}/${alex.hash}`, NOW - 1);
  const value = await make(alex, 'PUT', `/slot/${sam.hash}/${tag(1)}/3600`, NOW - 1, 'old');
  const removal = await make(alex, 'DELETE', `/slot/${sam.hash}/${tag(1)}`, NOW - 1);
  assert.deepEqual([await send(grant), await send(value), await send(removal)], [200, 201, 200]);
  await call(alex, 'PUT', `/slot/${sam.hash}/${tag(1)}/3600`, { body: 'new' });
  assert.deepEqual([await send(value), await send(removal)], [401, 401]);
  assert.deepEqual((await read(sam)).slots.map((s) => s.body), ['new']);
  await call(sam, 'DELETE', `/grant/${sam.hash}/${alex.hash}`);
  assert.equal(await send(grant), 401);
  assert.equal((await call(alex, 'PUT', `/slot/${sam.hash}/${tag(1)}/3600`, { body: 'again' })).status, 403);
});

test('a box strangers filled still takes a pack from a key its owner let in', async () => {
  const { env, sam, alex, letIn } = await setup();
  await letIn(sam, alex);
  const box = env.BOX.at(sam.hash);
  for (let i = 0; i < MAX_PER_BOX - KEPT_FOR_FRIENDS; i++) await box.put('x', NOW, 'stranger' + i, null);
  assert.deepEqual(await box.put('x', NOW, 'one more', null), { full: true });
  assert.ok((await box.put('y', NOW, alex.hash, null)).id > 0);
});
