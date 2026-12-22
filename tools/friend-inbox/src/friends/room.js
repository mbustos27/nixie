// Watch together through the relay (docs/FRIEND-INBOX.md): one Durable Object per room passes sealed frames between two sockets.
// It reads none of them. The Worker hands it only checked requests.
import { authenticate, json } from '../worker.js';

export const MAX_FRAME = 4096;
export const FRAME_BURST = 40;
export const FRAMES_PER_SECOND = 10;
// What one room passes in its life: a 3-hour film is about 3,300 frames (docs/FRIEND-INBOX.md, "Budget"). Without it, one pair of sockets at full speed
// could use up most of the free plan's day.
export const MAX_ROOM_FRAMES = 40000;
export const ROOM_LIFE_MS = 12 * 3600 * 1000;

const PEER = '{"r":"peer"}';
const GONE = '{"r":"gone"}';
const other = (side) => (side === 'host' ? 'guest' : 'host');

/** Answers a /room request (checked here, then handed to the room's object), or null when the path isn't one. */
export async function roomRoutes(request, env, now) {
  const { pathname } = new URL(request.url);
  if (!pathname.startsWith('/room/')) return null;
  const m = /^\/room\/([0-9a-f]{64})\/(host|guest)$/.exec(pathname);
  if (!m) return json(404, { error: 'not found' });
  if (request.method !== 'GET') return json(405, { error: 'method' });
  if (request.headers.get('Upgrade')?.toLowerCase() !== 'websocket') return json(426, { error: 'websocket only' });
  const who = await authenticate(request, now);
  if (who instanceof Response) return who;

  const headers = new Headers(request.headers);
  headers.set('X-Side', m[2]);
  headers.set('X-Who', who.hash); // set here, over anything the client sent
  headers.set('X-Once', who.request.id);
  return env.ROOMS.get(env.ROOMS.idFromName(m[1])).fetch(new Request(request, { headers }));
}

export class WatchRoom {
  constructor(ctx) {
    this.ctx = ctx;
  }

  async fetch(request) {
    const side = request.headers.get('X-Side'), who = request.headers.get('X-Who');
    const { storage } = this.ctx;
    if ((await this.passed()) >= MAX_ROOM_FRAMES) return json(410, { error: 'room used up' });
    const owner = await storage.get(side);
    if (owner && owner !== who) return json(409, { error: 'side taken' });
    if ((await storage.get(other(side))) === who) return json(409, { error: 'both sides' });
    const once = `once:${request.headers.get('X-Once')}`; // a copy of this request must not push out the socket it made
    if (await storage.get(once)) return json(401, { error: 'used' });
    await storage.put(once, true);
    if (!owner) await storage.put(side, who);
    if ((await storage.getAlarm()) === null) await storage.setAlarm(Date.now() + ROOM_LIFE_MS);

    const { 0: client, 1: server } = new WebSocketPair();
    const before = this.ctx.getWebSockets(side);
    this.ctx.acceptWebSocket(server, [side]);
    server.serializeAttachment({ side, left: FRAME_BURST, at: Date.now(), n: 0 });
    for (const old of before) this.shut(old, 4000, 'replaced');

    const peer = this.peerOf(side);
    if (peer) {
      this.send(peer, PEER);
      this.send(server, PEER);
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  // Frames so far: each open socket counts its own beside it (kept through hibernation, and no row is written per frame); closed ones are in storage.
  async passed() {
    const open = this.ctx.getWebSockets().map((ws) => ws.deserializeAttachment()).filter((s) => !s.over);
    return open.reduce((sum, s) => sum + s.n, (await this.ctx.storage.get('frames')) ?? 0);
  }

  async webSocketMessage(ws, message) {
    const state = ws.deserializeAttachment();
    if (typeof message !== 'string' || message.length > MAX_FRAME) return this.leave(ws, 1009, 'frame');

    const now = Date.now();
    const left = Math.min(FRAME_BURST, state.left + ((now - state.at) / 1000) * FRAMES_PER_SECOND) - 1;
    if (left < 0) return this.leave(ws, 1008, 'too fast');
    const n = state.n + 1;
    ws.serializeAttachment({ ...state, left, at: now, n });
    if (n % 500 === 0 && (await this.passed()) >= MAX_ROOM_FRAMES) {
      for (const open of this.ctx.getWebSockets()) this.shut(open, 4004, 'room used up');
      return undefined;
    }

    // a client's own "peer" or "gone" must never look like the relay's: sealed frames never start with a brace
    if (message.startsWith('{')) return undefined;
    const peer = this.peerOf(state.side);
    if (peer) this.send(peer, message);
    return undefined;
  }

  webSocketClose(ws, code) {
    this.leave(ws, code === 1005 || code === 1006 ? 1000 : code, 'bye');
  }

  webSocketError(ws) {
    this.leave(ws, 1011, 'error');
  }

  async alarm() {
    for (const ws of this.ctx.getWebSockets()) this.shut(ws, 1001, 'room over', false); // its count goes with the rest
    await this.ctx.storage.deleteAll();
  }

  /** Closes a socket and tells the other side, unless a newer socket already took this side over. */
  leave(ws, code, reason) {
    const { side, over } = ws.deserializeAttachment();
    this.shut(ws, code, reason);
    if (over || this.peerOf(other(side))) return;
    const peer = this.peerOf(side);
    if (peer) this.send(peer, GONE);
  }

  peerOf(side) {
    return this.ctx.getWebSockets(other(side)).find((ws) => ws.readyState === 1 && !ws.deserializeAttachment().over);
  }

  /** Marks the socket as over first: a closing one can still be listed. */
  shut(ws, code, reason, counts = true) {
    const state = ws.deserializeAttachment();
    if (!state.over) {
      ws.serializeAttachment({ ...state, over: true });
      if (counts && state.n > 0) this.ctx.waitUntil(this.count(state.n));
    }
    try {
      ws.close(code, reason);
    } catch {
      // already closed, or a code that can't be sent back
    }
  }

  count(frames) {
    return this.ctx.storage.transaction(async (tx) => tx.put('frames', ((await tx.get('frames')) ?? 0) + frames));
  }

  send(ws, text) {
    try {
      ws.send(text);
    } catch {
      // it closed in between: its own close handler tells the rest
    }
  }
}
