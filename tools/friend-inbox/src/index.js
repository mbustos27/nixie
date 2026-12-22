// The Worker's entry: the Durable Object class around box.js, and the HTTP handler in worker.js. Only this file needs Cloudflare's runtime.
import { DurableObject } from 'cloudflare:workers';
import { Box } from './box.js';
import { friendRoutes } from './friends/index.js';
import { Slots } from './friends/slots.js';
import { handle, json, tooMany } from './worker.js';

export { WatchRoom } from './friends/room.js';

export class InboxBox extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.box = new Box(ctx);
    this.slots = new Slots(ctx, this.box);
  }

  takeWrite(now, request) { return this.box.takeWrite(now, request); }
  first(now, request) { return this.box.first(now, request); }
  put(body, now, sender, address) { return this.box.put(body, now, sender, address, this.slots.letIn(sender)); }
  list(since, now) { return this.box.list(since, now); }
  nudge(what) { this.box.nudge(what); }
  remove(id) { this.box.remove(id); }

  slotsOnce(who, owners, request, now) { return this.slots.once(who, owners, request, now); }
  grantSlots(writer) { return this.slots.grant(writer); }
  revokeSlots(writer) { this.slots.revoke(writer); }
  writeSlot(slot, now) { return this.slots.write(slot, now); }
  takeBackSlot(writer, tag) { this.slots.takeBack(writer, tag); }
  listSlots(since, now) { return this.slots.list(since, now); }
  wipe() { this.slots.wipe(); }

  // Only worker.js reaches this, after the owner's signature held. The socket hibernates: an idle one costs no duration.
  fetch(request) {
    const { 0: client, 1: server } = new WebSocketPair();
    this.box.join(server, Number(new URL(request.url).searchParams.get('since')), Date.now());
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(ws, text) { this.box.message(ws, text); }
  webSocketError(ws) { this.box.close(ws, 1011, 'error'); }
  alarm() { const now = Date.now(); return this.box.alarm(now, this.slots.sweep(now)); }
}

export default {
  async fetch(request, env) {
    try {
      return (await tooMany(request, env)) ?? (await friendRoutes(request, env)) ?? (await handle(request, env));
    } catch {
      return json(503, { error: 'try later' }); // the free plan's day is used up, or a box is restarting; nothing about the request is said or logged
    }
  },
};
