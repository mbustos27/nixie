// Friend sync: everything the relay does besides the inbox. The Worker (src/index.js) asks here first.
import { slotRoutes } from './slots.js';
import { roomRoutes } from './room.js';

export const friendRoutes = async (request, env, now = Date.now()) =>
  (await slotRoutes(request, env, now)) ?? roomRoutes(request, env, now);
