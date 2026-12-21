// A local stand-in for Cloudflare Pages, enough to look at the site and test it: clean addresses, _headers, _redirects and 404.html.
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, join, normalize } from "node:path";
import { fileURLToPath } from "node:url";

export const ROOT = fileURLToPath(new URL("../public/", import.meta.url));
const TYPES = {
	".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".svg": "image/svg+xml",
	".png": "image/png", ".webp": "image/webp", ".ttf": "font/ttf", ".txt": "text/plain; charset=utf-8", ".webmanifest": "application/manifest+json",
};

export function parseHeaders(text) {
	const rules = [];
	for (const line of text.split("\n")) {
		if (!line.trim() || line.startsWith("#")) {
			continue;
		}
		if (/^\s/.test(line)) {
			const at = line.indexOf(":");
			rules.at(-1).headers.push([line.slice(0, at).trim(), line.slice(at + 1).trim()]);
		} else {
			rules.push({ path: line.trim(), headers: [] });
		}
	}
	return rules;
}

export const parseRedirects = (text) => text.split("\n").filter((l) => l.trim() && !l.startsWith("#")).map((l) => {
	const [from, to, status] = l.trim().split(/\s+/);
	return { from, to, status: Number(status) };
});

const matches = (rule, path) => (rule.endsWith("*") ? path.startsWith(rule.slice(0, -1)) : rule === path);
const read = (path) => readFile(join(ROOT, path)).catch(() => null);

export async function start(port = 0) {
	const headers = parseHeaders(await readFile(join(ROOT, "_headers"), "utf8"));
	const redirects = parseRedirects(await readFile(join(ROOT, "_redirects"), "utf8"));
	const server = createServer(async (request, response) => {
		const path = normalize(decodeURIComponent(new URL(request.url, "http://x").pathname)).replaceAll("\\", "/");
		const redirect = redirects.find((r) => r.from === path);
		if (redirect) {
			response.writeHead(redirect.status, { Location: redirect.to }).end();
			return;
		}
		if (path.endsWith(".html")) {
			response.writeHead(308, { Location: path.replace(/(index)?\.html$/, "") || "/" }).end();
			return;
		}
		const hidden = path === "/_headers" || path === "/_redirects";
		const file = path === "/" ? "index.html" : extname(path) ? path : `${path}.html`;
		let body = hidden ? null : await read(file);
		const status = body ? 200 : 404;
		body ??= await read("404.html");
		for (const rule of headers.filter((r) => matches(r.path, path))) {
			for (const [name, value] of rule.headers) {
				const already = response.getHeader(name);
				response.setHeader(name, already ? `${already}, ${value}` : value);
			}
		}
		response.writeHead(status, { "Content-Type": TYPES[status === 404 ? ".html" : extname(file)] ?? "application/octet-stream" }).end(body);
	});
	await new Promise((resolve) => server.listen(port, "127.0.0.1", resolve));
	return { origin: `http://127.0.0.1:${server.address().port}`, close: () => { server.closeAllConnections(); server.close(); } };
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
	const { origin } = await start(Number(process.argv[2] ?? 8788));
	console.log(origin);
}
