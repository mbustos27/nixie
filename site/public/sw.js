// The network first, always; the kept copy only when there is no network. So a deploy shows at once and nothing goes stale.
const CACHE = "nixie-site-1";
const PAGES = [
	"/", "/whats-new", "/roadmap", "/f", "/css/site.css", "/js/theme.js", "/js/offline.js", "/js/home.js", "/js/whats-new.js",
	"/js/releases.js", "/js/markdown.js", "/js/friend.js", "/js/friend-code.js", "/fonts/Monoton-Regular.ttf", "/img/dusk.svg",
	"/img/noon.svg", "/img/hills-dark.svg", "/img/hills-light.svg", "/img/Nixie-32.png", "/img/Nixie-128.png",
];

self.addEventListener("install", (event) => {
	event.waitUntil(caches.open(CACHE).then((cache) => cache.addAll(PAGES)).then(() => self.skipWaiting()));
});

self.addEventListener("activate", (event) => {
	event.waitUntil(
		caches.keys()
			.then((names) => Promise.all(names.filter((name) => name !== CACHE).map((name) => caches.delete(name))))
			.then(() => self.clients.claim()),
	);
});

self.addEventListener("fetch", (event) => {
	const url = new URL(event.request.url);
	if (event.request.method !== "GET" || url.origin !== location.origin) {
		return;
	}
	// The path alone is the key: an invite's code (after #) must never be written to disk by this site.
	const key = url.pathname;
	event.respondWith(
		fetch(event.request).then((response) => {
			if (response.ok && response.type === "basic" && !response.redirected) {
				const copy = response.clone();
				event.waitUntil(caches.open(CACHE).then((cache) => cache.put(key, copy)).catch(() => {}));
			}
			return response;
		}).catch(async () => (await caches.match(key)) ?? Response.error()),
	);
});
