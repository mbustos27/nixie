import { test } from 'node:test';
import assert from 'node:assert/strict';
import { handle, sweep, keyHash, bytesToB64u, MAX_PACK, MAX_PER_BOX, MAX_WRITES_PER_HOUR, MAX_AGE_MS } from '../src/worker.js';
import { fakeDb } from './fakedb.js';

const NOW = 1_800_000_000_000;
const enc = new TextEncoder();

async function identity() {
  const kp = await crypto.subtle.generateKey({ name: 'Ed25519' }, true, ['sign', 'verify']);
  const pub = new Uint8Array(await crypto.subtle.exportKey('raw', kp.publicKey));
  return { kp, pub, b64: bytesToB64u(pub), hash: await keyHash(pub) };
}
async function req(id, method, path, { body, ts = NOW, tamper } = {}) {
  const sig = new Uint8Array(await crypto.subtle.sign('Ed25519', id.kp.privateKey, enc.encode(`${method}\n${path.split('?')[0]}\n${ts}`)));
  if (tamper) sig[0] ^= 1;
  return new Request('https://x.example' + path, { method, body, headers: { 'X-Key': id.b64, 'X-Ts': String(ts), 'X-Sig': bytesToB64u(sig) } });
}
const env = () => ({ DB: fakeDb() });

test('a sealed pack goes in from a sender and comes out for the owner, who can delete it', async () => {
  const e = env(), alice = await identity(), bob = await identity();
  const put = await handle(await req(alice, 'PUT', `/box/${bob.hash}`, { body: 'sealed-1' }), e, NOW);
  assert.equal(put.status, 201);
  const { id } = await put.json();
  const list = await (await handle(await req(bob, 'GET', `/box/${bob.hash}`), e, NOW)).json();
  assert.deepEqual(list.packs.map((p) => [p.id, p.body]), [[id, 'sealed-1']]);
  assert.equal((await handle(await req(bob, 'DELETE', `/box/${bob.hash}/${id}`), e, NOW)).status, 200);
  assert.equal((await (await handle(await req(bob, 'GET', `/box/${bob.hash}`), e, NOW)).json()).packs.length, 0);
});

test('only the owner can list or delete: another key gets 403', async () => {
  const e = env(), alice = await identity(), bob = await identity();
  await handle(await req(alice, 'PUT', `/box/${bob.hash}`, { body: 'x' }), e, NOW);
  assert.equal((await handle(await req(alice, 'GET', `/box/${bob.hash}`), e, NOW)).status, 403);
  assert.equal((await handle(await req(alice, 'DELETE', `/box/${bob.hash}/1`), e, NOW)).status, 403);
  assert.equal(e.DB.packs.length, 1);
});

test('unsigned, forged, wrong-path and stale requests are refused with 401', async () => {
  const e = env(), a = await identity(), b = await identity();
  assert.equal((await handle(new Request(`https://x.example/box/${b.hash}`, { method: 'GET' }), e, NOW)).status, 401);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x', tamper: true }), e, NOW)).status, 401);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x', ts: NOW - 6 * 60000 }), e, NOW)).status, 401);
  const other = await req(a, 'PUT', `/box/${a.hash}`, { body: 'x' }); // signed for another path, sent to bob's box
  const moved = new Request(`https://x.example/box/${b.hash}`, { method: 'PUT', body: 'x', headers: other.headers });
  assert.equal((await handle(moved, e, NOW)).status, 401);
  assert.equal(e.DB.packs.length, 0);
});

test('a pack over 4 KB gets 413 and an empty one 400; exactly 4 KB is accepted', async () => {
  const e = env(), a = await identity(), b = await identity();
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x'.repeat(MAX_PACK + 1) }), e, NOW)).status, 413);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: '' }), e, NOW)).status, 400);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x'.repeat(MAX_PACK) }), e, NOW)).status, 201);
});

test('a sender is held to 20 writes an hour, then free again the next hour', async () => {
  const e = env(), a = await identity();
  for (let i = 0; i < MAX_WRITES_PER_HOUR; i++) {
    const b = await identity(); // a different box each time, so only the sender limit can stop it
    assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW)).status, 201);
  }
  const b = await identity();
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW)).status, 429);
  const later = NOW + 3600000;
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x', ts: later }), e, later)).status, 201);
});

test('a box holds at most 50 packs, however many senders write', async () => {
  const e = env(), b = await identity();
  for (let i = 0; i < MAX_PER_BOX; i++) {
    const s = await identity();
    assert.equal((await handle(await req(s, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW)).status, 201);
  }
  const s = await identity();
  assert.equal((await handle(await req(s, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW)).status, 429);
});

test('GET honors since and hides packs older than 30 days even before the sweep runs', async () => {
  const e = env(), a = await identity(), b = await identity();
  const old = NOW - MAX_AGE_MS - 1000;
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'old', ts: old }), e, old);
  const i2 = (await (await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'new1' }), e, NOW)).json()).id;
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'new2' }), e, NOW);
  let l = await (await handle(await req(b, 'GET', `/box/${b.hash}`), e, NOW)).json();
  assert.deepEqual(l.packs.map((p) => p.body), ['new1', 'new2']);
  l = await (await handle(await req(b, 'GET', `/box/${b.hash}?since=${i2}`), e, NOW)).json();
  assert.deepEqual(l.packs.map((p) => p.body), ['new2']);
  assert.equal((await handle(await req(b, 'GET', `/box/${b.hash}?since=-1`), e, NOW)).status, 400);
});

test('the daily sweep deletes packs past 30 days and stale rate rows, and keeps the rest', async () => {
  const e = env(), a = await identity(), b = await identity();
  const old = NOW - MAX_AGE_MS - 1000;
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'old', ts: old }), e, old);
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'fresh' }), e, NOW);
  await sweep(e, NOW);
  assert.deepEqual(e.DB.packs.map((p) => p.body), ['fresh']);
  assert.equal(e.DB.rate.size, 1);
});

test('the server stores no sender, name, title or address: a pack row holds only box, body and time', async () => {
  const e = env(), a = await identity(), b = await identity();
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'sealed' }), e, NOW);
  assert.deepEqual(Object.keys(e.DB.packs[0]).sort(), ['body', 'box', 'created', 'id']);
});

test('unknown paths are 404 and wrong methods 405', async () => {
  const e = env(), a = await identity();
  assert.equal((await handle(new Request('https://x.example/'), e, NOW)).status, 404);
  assert.equal((await handle(new Request('https://x.example/box/zz'), e, NOW)).status, 404);
  assert.equal((await handle(await req(a, 'POST', `/box/${a.hash}`), e, NOW)).status, 405);
});
