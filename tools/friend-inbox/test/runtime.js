// The Worker in Cloudflare's own runtime (workerd, through Miniflare), on this PC only: loopback, no account, nothing deployed.
// `node test/runtime.js` serves it until stopped, for the opt-in Core test (FriendInboxLiveTests).
import { Miniflare, convertV4MiniflareOptions } from 'miniflare';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const src = (name) => ({ type: 'ESModule', path: name, contents: readFileSync(fileURLToPath(new URL('../src/' + name, import.meta.url)), 'utf8') });
const toml = readFileSync(fileURLToPath(new URL('../wrangler.toml', import.meta.url)), 'utf8');
const date = /^compatibility_date = "(.+)"$/m.exec(toml)[1];

export async function start(port = 0) {
  const mf = new Miniflare(convertV4MiniflareOptions({
    modules: [src('index.js'), src('box.js'), src('worker.js'), src('bytes.js'),
      src('friends/index.js'), src('friends/slots.js'), src('friends/room.js')],
    modulesRoot: '/', compatibilityDate: date, host: '127.0.0.1', port, cf: false,
    durableObjects: { BOX: { className: 'InboxBox', useSQLite: true }, ROOMS: { className: 'WatchRoom', useSQLite: true } },
    ratelimits: { BY_ADDRESS: { namespace_id: '2101', simple: { limit: Number(/^ *limit = (\d+)$/m.exec(toml)[1]), period: 60 } } },
  }));
  return { mf, url: await mf.ready };
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const { url } = await start(Number(process.env.PORT ?? 8787));
  console.log(`relay on ${url}`);
}
