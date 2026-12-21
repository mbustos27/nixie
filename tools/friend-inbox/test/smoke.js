// A quick check of a running relay: node test/smoke.js <address, or wrangler's output file>. The workflow runs it right after a deploy.
// Its keys are made on the spot and never kept, so it can only touch the boxes of those keys, and it leaves them empty.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { identity, signed } from './signing.js';

const said = process.argv[2];
const base = new URL(/^https?:/.test(said) ? said : readFileSync(said, 'utf8').trim().split('\n').map((line) => JSON.parse(line))
  .find((entry) => entry.type === 'deploy').targets.find((target) => target.startsWith('https://')));
const friend = await identity(), owner = await identity(), box = `/box/${owner.hash}`;

const headers = (id, method, path, body) => signed(id, method, path, String(Date.now()), { body, host: base.host });
const send = (method, path, body, head) => fetch(new URL(path, base), { method, body, headers: head, redirect: 'error', signal: AbortSignal.timeout(15000) });
const call = async (id, method, path, body) => send(method, path, body, await headers(id, method, path, body));
const packs = async () => (await (await call(owner, 'GET', box)).json()).packs.map((p) => p.body);
const step = (what) => console.log(`ok: ${what}`);

// A new workers.dev address takes a while to answer.
const until = Date.now() + 240_000;
for (;;) {
  const answer = await call(owner, 'GET', box).then((r) => r.status, (error) => error.cause?.code ?? error.name);
  if (answer === 200) break;
  if (Date.now() > until) throw new Error(`the relay didn't answer in 4 minutes (last: ${answer})`);
  await new Promise((r) => setTimeout(r, 5000));
}
step('it answers, and a new box can be read by its owner');

const head = await headers(friend, 'PUT', box, 'one');
const put = await send('PUT', box, 'one', head);
assert.equal(put.status, 201);
assert.deepEqual(await packs(), ['one']);
step('PUT stores a pack and GET lists it');

assert.equal((await send('PUT', box, 'one', head)).status, 401);
assert.equal((await send('PUT', box, 'other', await headers(friend, 'PUT', box, 'one'))).status, 401);
assert.equal((await send('GET', box)).status, 401);
assert.equal((await call(friend, 'GET', box)).status, 403);
step('a copy, a changed body, no signature and another key are refused');

const live = `${box}/live?since=0`;
const socket = new WebSocket(new URL(live, base).href.replace(/^http/, 'ws'), { headers: await headers(owner, 'GET', live) });
const frames = [], waiting = [];
socket.addEventListener('message', (m) => { const frame = JSON.parse(m.data); waiting.length ? waiting.shift()(frame) : frames.push(frame); });
const next = () => (frames.length ? Promise.resolve(frames.shift()) : new Promise((ok, no) => {
  const late = setTimeout(() => no(new Error('no frame in 15 s')), 15000);
  waiting.push((frame) => { clearTimeout(late); ok(frame); });
}));
assert.deepEqual(await next(), { t: 'hello', waiting: 1 });
assert.equal((await next()).body, 'one');
const sent = Date.now();
const [, pushed] = await Promise.all([call(friend, 'PUT', box, 'two'), next()]);
assert.equal(pushed.body, 'two');
step(`the websocket gets what waited, then a push (${Date.now() - sent} ms from the PUT)`);

socket.send(JSON.stringify({ t: 'read', id: pushed.id }));
for (let i = 0; i < 20 && (await packs()).length > 1; i++) await new Promise((r) => setTimeout(r, 250));
assert.equal((await call(owner, 'DELETE', `${box}/${(await put.json()).id}`)).status, 200);
assert.deepEqual(await packs(), []);
step('a read frame and DELETE empty the box');
socket.close(1000);
