// An identity and a signed request, as Nixie makes them.
import { bytesToB64u, keyHash } from '../src/worker.js';

export async function identity() {
  const kp = await crypto.subtle.generateKey({ name: 'Ed25519' }, true, ['sign', 'verify']);
  const pub = new Uint8Array(await crypto.subtle.exportKey('raw', kp.publicKey));
  return { kp, b64: bytesToB64u(pub), hash: await keyHash(pub) };
}

export async function signed(id, method, path, ts) {
  const text = new TextEncoder().encode(`${method}\n${path.split('?')[0]}\n${ts}`);
  const sig = new Uint8Array(await crypto.subtle.sign('Ed25519', id.kp.privateKey, text));
  return { 'X-Key': id.b64, 'X-Ts': String(ts), 'X-Sig': bytesToB64u(sig) };
}
