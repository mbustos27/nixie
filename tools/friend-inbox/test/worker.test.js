import { test } from 'node:test';
import assert from 'node:assert/strict';
import { handle, keyHash, bytesToB64u, MAX_PACK } from '../src/worker.js';
import { MAX_PER_BOX, MAX_WRITES_PER_HOUR, MAX_AGE_MS, MAX_SOCKETS, CLOSE_REPLACED, CLOSE_BAD_FRAME } from '../src/box.js';
import { fakeBoxes, fakeSocket } from './fakes.js';

const NOW = 1_800_000_000_000;
const enc = new TextEncoder();

async function identity() {
  const kp = await crypto.subtle.generateKey({ name: 'Ed25519' }, true, ['sign', 'verify']);
  const pub = new Uint8Array(await crypto.subtle.exportKey('raw', kp.publicKey));
  return { kp, pub, b64: bytesToB64u(pub), hash: await keyHash(pub) };
}
async function req(id, method, path, { body, ts = NOW, tamper } = {}) {
  const text = ['nixie-inbox-v1', 'x.example', method, path, ts, await keyHash(enc.encode(body ?? ''))].join('\n');
  const sig = new Uint8Array(await crypto.subtle.sign('Ed25519', id.kp.privateKey, enc.encode(text)));
  if (tamper) sig[0] ^= 1;
  return new Request('https://x.example' + path, { method, body, headers: { 'X-Key': id.b64, 'X-Ts': String(ts), 'X-Sig': bytesToB64u(sig) } });
}
const env = () => ({ BOX: fakeBoxes() });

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
  assert.equal(e.BOX.packs(bob.hash).length, 1);
});

test('unsigned, forged, wrong-path and stale requests are refused with 401', async () => {
  const e = env(), a = await identity(), b = await identity();
  assert.equal((await handle(new Request(`https://x.example/box/${b.hash}`, { method: 'GET' }), e, NOW)).status, 401);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x', tamper: true }), e, NOW)).status, 401);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x', ts: NOW - 6 * 60000 }), e, NOW)).status, 401);
  const other = await req(a, 'PUT', `/box/${a.hash}`, { body: 'x' }); // signed for another path, sent to bob's box
  const moved = new Request(`https://x.example/box/${b.hash}`, { method: 'PUT', body: 'x', headers: other.headers });
  assert.equal((await handle(moved, e, NOW)).status, 401);
  assert.equal(e.BOX.packs(b.hash).length, 0);
});

test('a pack over 16 KB gets 413, an empty or readable one 400; exactly 16 KB is accepted', async () => {
  const e = env(), a = await identity(), b = await identity();
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x'.repeat(MAX_PACK + 1) }), e, NOW)).status, 413);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: '' }), e, NOW)).status, 400);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: '{"title":"A film"}' }), e, NOW)).status, 400);
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x'.repeat(MAX_PACK) }), e, NOW)).status, 201);
});

test('a sender is held to 120 writes an hour, told how long to wait, then free again the next hour', async () => {
  const e = env(), a = await identity();
  for (let i = 0; i < MAX_WRITES_PER_HOUR; i++) {
    const b = await identity(); // a different box each time, so only the sender limit can stop it
    assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW)).status, 201);
  }
  const b = await identity();
  const refused = await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW);
  assert.equal(refused.status, 429);
  assert.equal(Number(refused.headers.get('retry-after')), 3600 - (NOW / 1000) % 3600);
  const later = NOW + 3600000;
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x', ts: later }), e, later)).status, 201);
});

test('a box holds at most 200 packs, however many senders write', async () => {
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

test('the alarm deletes packs past 30 days and old counts, then sleeps until the next one is due', async () => {
  const e = env(), a = await identity(), b = await identity();
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'first' }), e, NOW);
  const later = NOW + 1000 * 3600;
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'second', ts: later }), e, later);
  const box = e.BOX.at(b.hash);
  assert.equal(box.ctx.alarmAt, NOW + MAX_AGE_MS); // set by the first pack, not pushed back by the second
  await box.alarm(NOW + MAX_AGE_MS);
  assert.deepEqual(e.BOX.packs(b.hash).map((p) => p.body), ['second']);
  assert.equal(box.ctx.alarmAt, later + MAX_AGE_MS);
  box.ctx.alarmAt = null;
  await box.alarm(later + MAX_AGE_MS);
  assert.equal(e.BOX.packs(b.hash).length, 0);
  assert.equal(box.ctx.alarmAt, null); // nothing left: the box never wakes on its own again
  const id = (await box.put('third', later)).id;
  assert.equal(id, 3); // ids go on after a sweep, so a client's "since" can't hide a new pack
});

test('the server stores no sender, name, title or address: a pack row holds only id, body and time', async () => {
  const e = env(), a = await identity(), b = await identity();
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'sealed' }), e, NOW);
  assert.deepEqual(Object.keys(e.BOX.packs(b.hash)[0]).sort(), ['body', 'created', 'id']);
});

// ---- the socket
test('a socket gets hello, what waited after since, then each new pack as it is written', async () => {
  const e = env(), a = await identity(), b = await identity();
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'one' }), e, NOW);
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'two' }), e, NOW);
  const box = e.BOX.at(b.hash), ws = fakeSocket();
  box.join(ws, 1, NOW);
  assert.deepEqual(ws.sent, [{ t: 'hello', waiting: 1 }, { t: 'pack', id: 2, body: 'two' }]);
  await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'three' }), e, NOW);
  assert.deepEqual(ws.sent.at(-1), { t: 'pack', id: 3, body: 'three' });
  box.nudge('slot');
  assert.deepEqual(ws.sent.at(-1), { t: 'nudge', what: 'slot' });
  box.message(ws, '{"t":"read","id":3}');
  assert.deepEqual(e.BOX.packs(b.hash).map((p) => p.id), [1, 2]);
});

test('a socket that fails to send does not lose the pack or stop the others', async () => {
  const e = env(), a = await identity(), b = await identity();
  const box = e.BOX.at(b.hash), dead = fakeSocket(), good = fakeSocket();
  box.join(dead, 0, NOW); box.join(good, 0, NOW + 1);
  dead.send = () => { throw new Error('gone'); };
  assert.equal((await handle(await req(a, 'PUT', `/box/${b.hash}`, { body: 'x' }), e, NOW)).status, 201);
  assert.equal(good.sent.at(-1).body, 'x');
  assert.equal(e.BOX.packs(b.hash).length, 1);
});

test('a box keeps the four newest sockets; a frame that is not a read closes its socket', async () => {
  const e = env(), b = await identity(), box = e.BOX.at(b.hash);
  const all = Array.from({ length: MAX_SOCKETS + 1 }, (_, i) => { const ws = fakeSocket(); box.join(ws, 0, NOW + i); return ws; });
  assert.deepEqual(all.map((w) => w.closed?.code), [CLOSE_REPLACED, undefined, undefined, undefined, undefined]);
  for (const [i, bad] of ['junk', '{"t":"read","id":"1 OR 1"}', new ArrayBuffer(4), '{"t":"read","id":1}' + ' '.repeat(300)].entries()) {
    box.message(all[i + 1], bad);
    assert.equal(all[i + 1].closed.code, CLOSE_BAD_FRAME);
  }
});

test('the live path needs a websocket, and the signature of the owner for that path', async () => {
  const e = env(), a = await identity(), b = await identity();
  const path = `/box/${b.hash}/live`;
  const up = async (id, signed = path) => { const r = await req(id, 'GET', signed); const h = new Headers(r.headers); h.set('Upgrade', 'websocket'); return new Request('https://x.example' + path, { headers: h }); };
  assert.equal((await handle(await req(b, 'GET', path), e, NOW)).status, 426);
  assert.equal((await handle(await up(a), e, NOW)).status, 403);
  assert.equal((await handle(await up(b, `/box/${b.hash}`), e, NOW)).status, 401); // a listing's signature opens no socket
  assert.equal((await handle(await req(b, 'DELETE', path), e, NOW)).status, 405);
});

test('unknown paths are 404 and wrong methods 405', async () => {
  const e = env(), a = await identity();
  assert.equal((await handle(new Request('https://x.example/'), e, NOW)).status, 404);
  assert.equal((await handle(new Request('https://x.example/box/zz'), e, NOW)).status, 404);
  assert.equal((await handle(await req(a, 'POST', `/box/${a.hash}`), e, NOW)).status, 405);
});

// ---- the 2026-12-21 security review (docs/SECURITY-REVIEW.md)
test('a signature covers the body: the same headers with another body are refused', async () => {
  const e = env(), a = await identity(), b = await identity();
  const good = await req(a, 'PUT', `/box/${b.hash}`, { body: 'x' });
  assert.equal((await handle(new Request(good.url, { method: 'PUT', body: 'y', headers: good.headers }), e, NOW)).status, 401);
  assert.equal(e.BOX.packs(b.hash).length, 0);
});

test('a signature covers the query and the relay: neither can be changed', async () => {
  const e = env(), a = await identity(), { headers } = await req(a, 'GET', `/box/${a.hash}?since=5`);
  const as = async (url) => (await handle(new Request(url, { headers }), e, NOW)).status;
  assert.equal(await as(`https://x.example/box/${a.hash}?since=5`), 200);
  assert.equal(await as(`https://x.example/box/${a.hash}?since=0`), 401);
  assert.equal(await as(`https://other.example/box/${a.hash}?since=5`), 401);
});

test('a big upload is stopped as it arrives, not read whole', async () => {
  const e = env(), a = await identity(), signed = await req(a, 'PUT', `/box/${a.hash}`, { body: 'x' });
  let sent = 0;
  const body = new ReadableStream({ pull(c) { sent += 1024; if (sent > 1024 * 1024) c.close(); else c.enqueue(new Uint8Array(1024).fill(97)); } });
  const r = await handle(new Request(signed.url, { method: 'PUT', body, duplex: 'half', headers: { 'X-Key': a.b64, 'X-Ts': String(NOW), 'X-Sig': signed.headers.get('X-Sig') } }), e, NOW);
  assert.equal(r.status, 413);
  assert.ok(sent < 64 * 1024, `read ${sent} bytes`);
});

test('writes sent at the same moment pass neither limit', async () => {
  const e = env(), a = await identity(), b = await identity();
  const same = await Promise.all(Array.from({ length: MAX_WRITES_PER_HOUR + 15 }, () => req(a, 'PUT', `/box/${b.hash}`, { body: 'x' })));
  const got = await Promise.all(same.map((r) => handle(r, e, NOW)));
  assert.equal(got.filter((r) => r.status === 201).length, MAX_WRITES_PER_HOUR);
  const others = await Promise.all(Array.from({ length: MAX_PER_BOX }, async () => req(await identity(), 'PUT', `/box/${b.hash}`, { body: 'x' })));
  await Promise.all(others.map((r) => handle(r, e, NOW)));
  assert.equal(e.BOX.packs(b.hash).length, MAX_PER_BOX);
});
