// Bytes as text, and the hash that names a key's box. Shared by worker.js and box.js.

export function b64uToBytes(s) {
  const p = s.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (s.length % 4)) % 4);
  return Uint8Array.from(atob(p), (c) => c.charCodeAt(0));
}
export function bytesToB64u(b) {
  return btoa(String.fromCharCode(...b)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
export async function keyHash(pubBytes) {
  const d = new Uint8Array(await crypto.subtle.digest('SHA-256', pubBytes));
  return [...d].map((x) => x.toString(16).padStart(2, '0')).join('');
}
