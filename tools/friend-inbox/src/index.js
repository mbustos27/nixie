// The Worker's entry point. It exports handlers and Durable Object classes only: workerd won't start with anything else exported here.
import { handle, sweep } from './worker.js';
import { friendRoutes, sweepSlots, WatchRoom } from './friends/index.js';

export { WatchRoom };

export default {
  fetch: async (request, env) => (await friendRoutes(request, env)) ?? handle(request, env),
  scheduled: (_event, env, ctx) => ctx.waitUntil(Promise.all([sweep(env), sweepSlots(env)])),
};
