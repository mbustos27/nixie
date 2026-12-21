// An identity and a signed request, as Nixie makes them.
import { bytesToB64u, keyHash } from '../src/worker.js';

export async function identity() {
  const kp = await crypto.subtle.generateKey({ name: 'Ed25519' }, true, ['sign', 'verify']);
  const pub = new Uint8Array(await crypto.subtle.exportKey('raw', kp.publicKey));
  return { kp, b64: bytesToB64u(pub), hash: await keyHash(pub) };
}

export async function signed(id, method, path, ts, { body = '', host = 'x.example' } = {}) {
  const enc = new TextEncoder();
  const text = ['nixie-inbox-v1', host, method, path, ts, await keyHash(enc.encode(body))].join('\n');
  const sig = new Uint8Array(await crypto.subtle.sign('Ed25519', id.kp.privateKey, enc.encode(text)));
  return { 'X-Key': id.b64, 'X-Ts': String(ts), 'X-Sig': bytesToB64u(sig) };
}
