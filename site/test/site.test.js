// The lint: what every page must hold, checked on the files themselves.
import assert from "node:assert/strict";
import { existsSync, readFileSync, readdirSync } from "node:fs";
import { join } from "node:path";
import test from "node:test";
import { ROOT, parseHeaders, parseRedirects } from "./serve.js";

const read = (path) => readFileSync(join(ROOT, path), "utf8");
const pages = readdirSync(ROOT).filter((f) => f.endsWith(".html"));
const html = Object.fromEntries(pages.map((p) => [p, read(p)]));
const css = read("css/site.css");
const redirects = parseRedirects(read("_redirects"));
const all = (text, pattern) => [...text.matchAll(pattern)].map((m) => m[1]);

const resolves = (path) => {
	const clean = path.split(/[?#]/)[0];
	return clean === "/" || redirects.some((r) => r.from === clean) || existsSync(join(ROOT, clean)) || existsSync(join(ROOT, `${clean}.html`));
};

test("every page: language, title, description, one h1, main, and nothing inline", () => {
	assert.deepEqual(pages.sort(), ["404.html", "f.html", "index.html", "roadmap.html", "whats-new.html"]);
	for (const [name, text] of Object.entries(html)) {
		assert.match(text, /^<!DOCTYPE html>\n<html lang="en-US"/, name);
		assert.match(text, /<title>[^<]{5,60}<\/title>/, name);
		assert.match(text, /<meta name="description" content="[^"]{10,170}">/, name);
		assert.match(text, /<meta name="viewport" content="width=device-width, initial-scale=1">/, name);
		assert.match(text, /<main id="main"/, name);
		// The invite page has one for each state, one shown at a time.
		assert.equal(all(text, /<(h1)[ >]/g).length, name === "f.html" ? 2 : 1, name);
		assert.doesNotMatch(text, /<style|\sstyle=|\son[a-z]+=|<script(?![^>]*\ssrc=)/, `${name}: the content policy blocks inline code`);
		assert.doesNotMatch(text, /src="https?:/, `${name}: nothing loads from another site`);
		const ids = all(text, /\sid="([^"]+)"/g);
		assert.equal(new Set(ids).size, ids.length, `${name}: ids are unique`);
		for (const id of all(text, /\s(?:for|aria-labelledby|aria-describedby)="([^"]+)"/g)) {
			assert.ok(ids.includes(id), `${name}: ${id}`);
		}
		for (const img of text.match(/<img[^>]*>/g)) {
			assert.match(img, /\salt="/, `${name}: ${img}`);
			assert.match(img, /\swidth="\d+" height="\d+"/, `${name}: ${img} keeps its place while it loads`);
		}
	}
});

test("elements are closed in order", () => {
	const empty = new Set(["meta", "link", "img", "input", "br"]);
	for (const [name, text] of Object.entries(html)) {
		const open = [];
		for (const [, end, tag] of text.matchAll(/<(\/?)([a-z][a-z0-9]*)(?:\s[^>]*)?>/g)) {
			if (end) {
				assert.equal(open.pop(), tag, name);
			} else if (!empty.has(tag)) {
				open.push(tag);
			}
		}
		assert.deepEqual(open, [], name);
	}
});

test("links and files resolve; the header and footer are the same everywhere", () => {
	const part = (text, tag) => text.match(new RegExp(`<${tag}[ >][\\s\\S]*</${tag}>`))[0].replace(' aria-current="page"', "");
	for (const [name, text] of Object.entries(html)) {
		for (const path of all(text, /\s(?:href|src)="(\/[^"]*)"/g)) {
			assert.ok(resolves(path), `${name}: ${path}`);
		}
		assert.equal(part(text, "header"), part(html["index.html"], "header"), name);
		assert.equal(part(text, "footer"), part(html["index.html"], "footer"), name);
	}
	for (const path of all(css, /url\("([^"]+)"\)/g)) {
		assert.ok(resolves(path), path);
	}
	for (const path of all(read("sw.js").match(/PAGES = \[([\s\S]*?)\]/)[1], /"([^"]+)"/g)) {
		assert.ok(resolves(path), `sw.js: ${path}`);
	}
});

test("words: US English, sentence case, and never 'your server'", () => {
	for (const [name, text] of Object.entries(html)) {
		const words = text.replace(/<[^>]+>/g, " ").replace(/\s+/g, " ");
		assert.doesNotMatch(words, /\b(colour|favourite|licence|minimis|centre)|your server|—/i, name);
	}
});

test("shapes: radii are the app's, so no capsules", () => {
	for (const radius of all(css, /border-radius:\s*([^;]+);/g)) {
		if (radius === "inherit") {
			continue;
		}
		for (const part of radius.split(" ")) {
			assert.match(part, /^(\d+px|0)$/, radius);
			assert.ok(parseInt(part, 10) <= 12, radius);
		}
	}
});

test("the content policy, and the invite page reaching nobody", () => {
	const rules = parseHeaders(read("_headers"));
	const of = (path) => rules.find((r) => r.path === path).headers.filter(([n]) => n === "Content-Security-Policy").map(([, v]) => v);
	assert.match(of("/*")[0], /default-src 'none'/);
	assert.doesNotMatch(of("/*")[0], /unsafe-|\*/);
	assert.deepEqual(of("/f"), ["connect-src 'none'"]);
	for (const file of ["js/friend.js", "js/friend-code.js"]) {
		assert.doesNotMatch(read(file), /\bfetch\(|XMLHttpRequest|sendBeacon|innerHTML|localStorage|sessionStorage/, file);
	}
});

test("wrangler.toml names the project and holds no account or secret", () => {
	const toml = readFileSync(new URL("../wrangler.toml", import.meta.url), "utf8");
	assert.match(toml, /^name = "nixie-app"$/m);
	assert.match(toml, /^pages_build_output_dir = "\.\/public"$/m);
	assert.doesNotMatch(toml, /^\s*(account_id|api_token|database_id)\s*=/m);
});

// Contrast, from the colors in the style sheet: 4.5:1 for text on the ground and on a panel, over every color of the scene on the invite page.
const luminance = (hex) => {
	const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255).map((c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4));
	return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const contrast = (a, b) => {
	const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p);
	return (x + 0.05) / (y + 0.05);
};
const over = (top, bottom, alpha) => `#${[1, 3, 5].map((i) => Math.round(parseInt(top.slice(i, i + 2), 16) * alpha
	+ parseInt(bottom.slice(i, i + 2), 16) * (1 - alpha)).toString(16).padStart(2, "0")).join("")}`;

test("text keeps 4.5:1 in dark and light", () => {
	const [dark, light] = all(css, /:root \{([^}]*--ground[^}]*)\}/g)
		.map((block) => Object.fromEntries([...block.matchAll(/--([\w-]+):\s*([^;]+);/g)].map((m) => [m[1], m[2]])));
	for (const [name, t] of Object.entries({ dark, light: { ...dark, ...light } })) {
		const alpha = parseInt(t["panel-alpha"], 10) / 100;
		// The invite page's glass (90%) sits on the whole scene.
		const scene = read(name === "dark" ? "img/dusk.svg" : "img/noon.svg").match(/#[0-9A-F]{6}/g);
		const grounds = [t.ground, over(t.panel, t.ground, alpha), ...scene.map((c) => over(t.panel, c, 0.9))];
		const inset = (ground) => over(t.inset.slice(0, 7), ground, parseInt(t.inset.slice(7), 16) / 255);
		for (const ground of [...grounds, ...grounds.map(inset)]) {
			for (const ink of ["text", "text-2", "kicker", "link"]) {
				const ratio = contrast(t[ink], ground);
				assert.ok(ratio >= 4.5, `${name}: ${ink} on ${ground} is ${ratio.toFixed(2)}`);
			}
		}
		assert.ok(contrast(t["on-accent"], t.accent) >= 4.5, `${name}: the main button`);
	}
});
