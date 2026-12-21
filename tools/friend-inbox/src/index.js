// The Worker's entry: the Durable Object class around box.js, and the HTTP handler in worker.js. Only this file needs Cloudflare's runtime.
import { DurableObject } from 'cloudflare:workers';
import { Box } from './box.js';
import { handle, json } from './worker.js';

export class InboxBox extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.box = new Box(ctx);
  }

  takeWrite(now, request) { return this.box.takeWrite(now, request); }
  first(now, request) { return this.box.first(now, request); }
  put(body, now, sender, address) { return this.box.put(body, now, sender, address); }
  list(since, now) { return this.box.list(since, now); }
  nudge(what) { this.box.nudge(what); }
  remove(id) { this.box.remove(id); }

  // Only worker.js reaches this, after the owner's signature held. The socket hibernates: an idle one costs no duration.
  fetch(request) {
    const { 0: client, 1: server } = new WebSocketPair();
    this.box.join(server, Number(new URL(request.url).searchParams.get('since')), Date.now());
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(ws, text) { this.box.message(ws, text); }
  webSocketError(ws) { this.box.close(ws, 1011, 'error'); }
  alarm() { return this.box.alarm(Date.now()); }
}

export default {
  async fetch(request, env) {
    try {
      return await handle(request, env);
    } catch {
      return json(503, { error: 'try later' }); // the free plan's day is used up, or a box is restarting; nothing about the request is said or logged
    }
  },
};
