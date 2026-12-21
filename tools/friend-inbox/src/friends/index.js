// Friend sync: everything the Worker does besides the inbox. src/index.js asks here first.
import { slotRoutes, sweepSlots } from './slots.js';
import { roomRoutes, WatchRoom } from './room.js';

export { sweepSlots, WatchRoom };

export const friendRoutes = async (request, env, now = Date.now()) =>
  (await slotRoutes(request, env, now)) ?? roomRoutes(request, env, now);
