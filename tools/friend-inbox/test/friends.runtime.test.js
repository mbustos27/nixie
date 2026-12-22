// Slots and rooms of the whole Worker in Cloudflare's own runtime on this PC (runtime.js).
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { WebSocket } from 'ws'; // comes with miniflare; a real socket to the local port, as Nixie opens one
import { start } from './runtime.js';
import { identity, signed } from './signing.js';
import { FRAME_BURST, MAX_FRAME, MAX_ROOM_FRAMES, WatchRoom } from '../src/friends/room.js';

let mf;
const wait = (ms) => new Promise((r) => setTimeout(r, ms));

before(async () => { ({ mf } = await start()); });
after(() => mf.dispose());

const call = async (who, method, path, body) =>
  mf.dispatchFetch('https://x.example' + path, { method, body, headers: await signed(who, method, path, Date.now(), { body }) });

let rooms = 0;
const newRoom = () => (++rooms).toString(16).padStart(64, '0');

async function join(who, room, side) {
  const path = `/room/${room}/${side}`;
  const url = new URL(path, await mf.ready);
  url.protocol = 'ws:';
  const ws = new WebSocket(url, { headers: await signed(who, 'GET', path, Date.now(), { host: url.host }) });
  const got = [];
  let closed = null;
  ws.on('message', (data) => got.push(String(data)));
  ws.on('close', (code) => { closed = code; });
  const until = async (done) => { for (let i = 0; i < 100 && !done(); i++) await wait(20); };
  const status = await new Promise((resolve, reject) => {
    ws.on('open', () => resolve(101));
    ws.on('unexpected-response', (_request, response) => resolve(response.statusCode));
    ws.on('error', reject);
  });
  return {
    status, got, ws,
    until: async (n) => { await until(() => got.length >= n); return got; },
    untilClosed: async () => { await until(() => closed !== null); return closed; },
  };
}

test('slots in the real storage: write, replace, read, take back, turn off', async () => {
  const sam = await identity(), alex = await identity(), tag = 'a'.repeat(32);
  assert.equal((await call(alex, 'PUT', `/box/${sam.hash}`, 'pack')).status, 201);
  assert.equal((await call(alex, 'PUT', `/slot/${sam.hash}/${tag}/60`, 'one')).status, 403);
  assert.equal((await call(sam, 'PUT', `/grant/${sam.hash}/${alex.hash}`)).status, 200);
  const first = await (await call(alex, 'PUT', `/slot/${sam.hash}/${tag}/60`, 'one')).json();
  const second = await (await call(alex, 'PUT', `/slot/${sam.hash}/${tag}/60`, 'two')).json();
  assert.ok(second.id > first.id);
  const read = await (await call(sam, 'GET', `/slot/${sam.hash}?since=${first.id}`)).json();
  assert.deepEqual(read.slots.map((s) => s.body), ['two']);
  assert.equal((await call(sam, 'DELETE', `/me/${sam.hash}`)).status, 200);
  assert.deepEqual((await (await call(sam, 'GET', `/slot/${sam.hash}`)).json()).slots, []);
  assert.deepEqual((await (await call(sam, 'GET', `/box/${sam.hash}`)).json()).packs, []);
});

test('a room passes frames both ways, tells of the peer, and says when it is gone', async () => {
  const sam = await identity(), alex = await identity(), room = newRoom();
  const host = await join(sam, room, 'host');
  host.ws.send('lost'); // nobody there yet
  await wait(50);
  const guest = await join(alex, room, 'guest');
  await host.until(1);
  host.ws.send('S.1.x');
  guest.ws.send('S.1.y');
  assert.deepEqual(await host.until(2), ['{"r":"peer"}', 'S.1.y']);
  assert.deepEqual(await guest.until(2), ['{"r":"peer"}', 'S.1.x']);
  guest.ws.close(1000, 'bye');
  assert.equal((await host.until(3))[2], '{"r":"gone"}');
});

test('a side belongs to the first key that takes it; one key cannot take both', async () => {
  const sam = await identity(), alex = await identity(), eve = await identity(), room = newRoom();
  await join(sam, room, 'host');
  assert.equal((await join(eve, room, 'host')).status, 409);
  assert.equal((await join(sam, room, 'guest')).status, 409);
  assert.equal((await join(alex, room, 'guest')).status, 101);
});

test('coming back replaces the old socket, starts the hello again and never says gone', async () => {
  const sam = await identity(), alex = await identity(), room = newRoom();
  const host = await join(sam, room, 'host');
  const old = await join(alex, room, 'guest');
  await host.until(1);
  const back = await join(alex, room, 'guest');
  for (let i = 0; i < 100 && old.ws.readyState === WebSocket.OPEN; i++) await wait(20);
  assert.notEqual(old.ws.readyState, WebSocket.OPEN); // its 'close' event waits for the local runtime to drop the TCP connection
  await wait(100);
  assert.deepEqual(host.got, ['{"r":"peer"}', '{"r":"peer"}']);
  host.ws.send('S.1.z');
  assert.deepEqual(await back.until(2), ['{"r":"peer"}', 'S.1.z']);
});

test('a client cannot speak as the relay, send a big frame, or flood', async () => {
  const sam = await identity(), alex = await identity(), room = newRoom();
  const host = await join(sam, room, 'host');
  let guest = await join(alex, room, 'guest');
  guest.ws.send('{"r":"gone"}');
  guest.ws.send('S.after');
  assert.deepEqual(await host.until(2), ['{"r":"peer"}', 'S.after']);
  guest.ws.send('x'.repeat(MAX_FRAME + 1));
  assert.equal(await guest.untilClosed(), 1009);
  guest = await join(alex, room, 'guest');
  for (let i = 0; i < FRAME_BURST * 2; i++) guest.ws.send('S.' + i);
  assert.equal(await guest.untilClosed(), 1008);
});

test('a room needs a signature, a WebSocket and a whole id', async () => {
  const sam = await identity(), room = newRoom();
  assert.equal((await mf.dispatchFetch(`https://x.example/room/${room}/host`, { headers: { Upgrade: 'websocket' } })).status, 401);
  assert.equal((await call(sam, 'GET', `/room/${room}/host`)).status, 426);
  assert.equal((await call(sam, 'GET', '/room/abc/host')).status, 404);
});

test('a copy of a room request is refused, and the socket it made stays', async () => {
  const sam = await identity(), path = `/room/${newRoom()}/host`;
  const headers = { ...await signed(sam, 'GET', path, Date.now()), Upgrade: 'websocket' };
  const open = () => mf.dispatchFetch('https://x.example' + path, { headers });
  const first = await open();
  assert.equal(first.status, 101);
  let closed = false;
  first.webSocket.addEventListener('close', () => { closed = true; });
  first.webSocket.accept();
  assert.equal((await open()).status, 401);
  await wait(100);
  assert.equal(closed, false);
  first.webSocket.close(1000);
});

// The object by itself, with a clock that runs: 40,000 frames through real sockets take over an hour at the rate it allows.
test('a room passes only so many frames, however often its sockets are opened again', async () => {
  const kept = new Map(), sockets = [];
  const storage = { get: async (k) => kept.get(k), put: async (k, v) => { kept.set(k, v); }, transaction: (body) => body(storage) };
  const waits = [];
  const room = new WatchRoom({ storage, getWebSockets: (side) => sockets.filter((s) => !side || s.side === side), waitUntil: (p) => waits.push(p) });
  const open = (side) => {
    let state = { side, left: FRAME_BURST, at: 0, n: 0 };
    const ws = { side, readyState: 1, sent: 0, send() { this.sent++; }, close(code) { this.readyState = 3; this.code = code; },
      serializeAttachment(s) { state = structuredClone(s); }, deserializeAttachment: () => state };
    sockets.push(ws);
    return ws;
  };
  const real = Date.now;
  let clock = 0;
  Date.now = () => (clock += 1000);
  try {
    const host = open('host');
    let guest = open('guest'), sent = 0;
    for (; sent < MAX_ROOM_FRAMES * 2 && guest.readyState === 1; sent++) {
      await room.webSocketMessage(guest, 'S.' + sent);
      if (sent === 1200) { room.webSocketClose(guest, 1000); guest = open('guest'); }
    }
    await Promise.all(waits);
    assert.ok(sent >= MAX_ROOM_FRAMES && sent <= MAX_ROOM_FRAMES + 500, `${sent} frames`);
    assert.deepEqual([host.code, guest.code], [4004, 4004]);
    const again = await room.fetch(new Request('https://x.example/', { headers: { 'X-Side': 'host', 'X-Who': 'x' } }));
    assert.equal(again.status, 410);
  } finally {
    Date.now = real;
  }
});
