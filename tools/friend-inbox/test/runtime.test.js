import { describe, test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { keyHash, bytesToB64u } from '../src/worker.js';
import { start } from './runtime.js';

let relay;
before(async () => { relay = await start(); });
after(async () => { await relay.mf.dispose(); });

async function identity() {
  const kp = await crypto.subtle.generateKey({ name: 'Ed25519' }, true, ['sign', 'verify']);
  const pub = new Uint8Array(await crypto.subtle.exportKey('raw', kp.publicKey));
  return { kp, b64: bytesToB64u(pub), hash: await keyHash(pub) };
}
async function call(id, method, path, body, more = {}) {
  const ts = String(Date.now());
  const text = ['nixie-inbox-v1', relay.url.host, method, path, ts, await keyHash(new TextEncoder().encode(body ?? ''))].join('\n');
  const sig = new Uint8Array(await crypto.subtle.sign('Ed25519', id.kp.privateKey, new TextEncoder().encode(text)));
  return relay.mf.dispatchFetch(new URL(path, relay.url), { method, body, headers: { 'X-Key': id.b64, 'X-Ts': ts, 'X-Sig': bytesToB64u(sig), ...more } });
}
async function live(id, since = 0) {
  const r = await call(id, 'GET', `/box/${id.hash}/live?since=${since}`, undefined, { Upgrade: 'websocket' });
  assert.equal(r.status, 101);
  const ws = r.webSocket, frames = [], waiting = [];
  ws.addEventListener('message', (m) => { const f = JSON.parse(m.data); const w = waiting.shift(); if (w) w(f); else frames.push(f); });
  ws.accept();
  return { ws, next: () => (frames.length ? Promise.resolve(frames.shift()) : new Promise((ok, no) => {
    const late = setTimeout(() => no(new Error('no frame in 5 s')), 5000);
    waiting.push((f) => { clearTimeout(late); ok(f); });
  })) };
}
const listed = async (id) => (await (await call(id, 'GET', `/box/${id.hash}`)).json()).packs.map((p) => p.body);

describe('real runtime', { concurrency: true }, () => {
test('put, list and delete over HTTP', async () => {
  const a = await identity(), b = await identity();
  const put = await call(a, 'PUT', `/box/${b.hash}`, 'sealed-1');
  assert.equal(put.status, 201);
  assert.deepEqual(await listed(b), ['sealed-1']);
  assert.equal((await call(b, 'DELETE', `/box/${b.hash}/${(await put.json()).id}`)).status, 200);
  assert.deepEqual(await listed(b), []);
  assert.equal((await call(a, 'GET', `/box/${b.hash}`)).status, 403);
});

test('a socket gets what waited, then a push, and a read deletes it', async () => {
  const a = await identity(), b = await identity();
  await call(a, 'PUT', `/box/${b.hash}`, 'before');
  const s = await live(b);
  assert.deepEqual(await s.next(), { t: 'hello', waiting: 1 });
  assert.equal((await s.next()).body, 'before');
  const [, pushed] = await Promise.all([call(a, 'PUT', `/box/${b.hash}`, 'after'), s.next()]);
  assert.equal(pushed.body, 'after');
  s.ws.send(JSON.stringify({ t: 'read', id: pushed.id }));
  for (let i = 0; i < 50 && (await listed(b)).length > 1; i++) await new Promise((r) => setTimeout(r, 20));
  assert.deepEqual(await listed(b), ['before']);
  s.ws.close(1000);
});

test('a fifth socket replaces the oldest, and another key gets no socket', async () => {
  const a = await identity(), b = await identity();
  const first = await live(b);
  const closed = new Promise((ok) => first.ws.addEventListener('close', (e) => ok(e.code)));
  for (let i = 0; i < 4; i++) { await new Promise((r) => setTimeout(r, 5)); await live(b); }
  assert.equal(await closed, 4001);
  assert.equal((await call(a, 'GET', `/box/${b.hash}/live`, undefined, { Upgrade: 'websocket' })).status, 403);
});

test('a copy of a write is refused by the real runtime', async () => {
  const a = await identity(), b = await identity(), path = `/box/${b.hash}`, ts = String(Date.now());
  const text = ['nixie-inbox-v1', relay.url.host, 'PUT', path, ts, await keyHash(new TextEncoder().encode('x'))].join('\n');
  const sig = bytesToB64u(new Uint8Array(await crypto.subtle.sign('Ed25519', a.kp.privateKey, new TextEncoder().encode(text))));
  const send = () => relay.mf.dispatchFetch(new URL(path, relay.url), { method: 'PUT', body: 'x', headers: { 'X-Key': a.b64, 'X-Ts': ts, 'X-Sig': sig } });
  assert.deepEqual([(await send()).status, (await send()).status], [201, 401]);
  assert.deepEqual(await listed(b), ['x']);
});

test('an idle socket still gets a push after its box hibernated', async () => {
  const a = await identity(), b = await identity(), s = await live(b);
  await s.next();
  await new Promise((r) => setTimeout(r, 12000)); // workerd hibernates a box about 10 s after its last event
  const [, pushed] = await Promise.all([call(a, 'PUT', `/box/${b.hash}`, 'late'), s.next()]);
  assert.equal(pushed.body, 'late');
});
});

// on its own: 1,400 requests at once would disturb the tests above
test('the address limit of wrangler.toml is bound: a flood from one address gets 429, another address does not', async () => {
  const from = (ip, path = '/box/') => relay.mf.dispatchFetch(new URL(path + '0'.repeat(64), relay.url), { headers: { 'CF-Connecting-IP': ip } }).then(async (r) => { await r.arrayBuffer(); return r.status; });
  const got = await Promise.all(Array.from({ length: 700 }, () => from('203.0.113.7'))); // 700: the minute may turn over in the middle
  assert.ok(got.includes(401) && got.includes(429), JSON.stringify([...new Set(got)]));
  assert.equal(await from('198.51.100.9'), 401);
  const slots = await Promise.all(Array.from({ length: 700 }, () => from('203.0.113.8', '/slot/'))); // friend sync's paths too
  assert.ok(slots.includes(429));
});
