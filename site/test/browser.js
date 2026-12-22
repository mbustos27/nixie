// The site in a real browser, over test/serve.js: `node test/browser.js [folder for screenshots]`. Needs Playwright with Chromium.
// SITE_ORIGIN=http://127.0.0.1:8788 checks a running `wrangler pages dev public` instead. GitHub's answer is always a stand-in.
import assert from "node:assert/strict";
import { randomBytes } from "node:crypto";
import { mkdirSync } from "node:fs";
import { createRequire } from "node:module";
import { join } from "node:path";
import { start } from "./serve.js";

const { chromium } = createRequire(import.meta.url)("playwright");
const shots = process.argv[2];
if (shots) {
	mkdirSync(shots, { recursive: true });
}
const local = process.env.SITE_ORIGIN ? { origin: process.env.SITE_ORIGIN, close() {} } : await start();
const browser = await chromium.launch();
const code = (prefix, name, size) => {
	const bytes = Buffer.from(name);
	return prefix + Buffer.concat([Buffer.from([bytes.length]), bytes, randomBytes(size)]).toString("base64url");
};
const files = (v) => ["msi", "msi.sha256", "zip", "zip.sha256"].map((e) => ({
	name: `Nixie-${v}-win-x64.${e}`, size: e === "msi" ? 191e6 : 240e6, browser_download_url: `https://github.com/mbustos27/nixie/releases/download/v${v}/Nixie-${v}-win-x64.${e}`,
}));
const release = (v, body) => ({ tag_name: `v${v}`, draft: false, prerelease: false, published_at: "2027-01-05T20:00:00Z", body, assets: files(v) });
const RELEASES = [release("1.22.0", "New.\n\n- **Bold** `code`\n- <img src=x onerror=alert(1)>"), release("1.20.0", "Known"), release("1.14.5", "- Old one")];

async function visit(path, { github = RELEASES, theme, sw = "block", ...options } = {}) {
	const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: "dark", serviceWorkers: sw, ...options });
	const seen = { errors: [], requests: [] };
	if (theme) {
		await context.addInitScript((t) => localStorage.setItem("nixie-theme", t), theme);
	}
	await context.route("https://api.github.com/**", (route) => (github ? route.fulfill({ json: github, headers: { "access-control-allow-origin": "*" } }) : route.abort()));
	const page = await context.newPage();
	page.on("pageerror", (e) => seen.errors.push(String(e)));
	page.on("console", (m) => /Content Security Policy|Refused/.test(m.text()) && seen.errors.push(m.text()));
	page.on("request", (r) => seen.requests.push(r.url()));
	await page.goto(local.origin + path, { waitUntil: "networkidle" });
	return { page, context, seen };
}

const checks = {
	async "download page: GitHub's newest release fills in the links"() {
		const { page, seen } = await visit("/");
		assert.match(await page.getAttribute("#get-msi", "href"), /v1\.21\.0\/Nixie-1\.21\.0-win-x64\.msi$/);
		assert.equal(await page.textContent("#version"), "1.22.0");
		assert.equal(await page.textContent("#msi-size"), "191 MB");
		assert.deepEqual(seen.errors, []);
	},
	async "download page: with GitHub away, the saved words and GitHub's own latest link stay"() {
		const { page, seen } = await visit("/", { github: null });
		assert.equal(await page.getAttribute("#get-msi", "href"), "https://github.com/mbustos27/nixie/releases/latest");
		assert.equal(await page.textContent("#version"), "1.21.1");
		assert.deepEqual(seen.errors, []);
	},
	async "download page: without JavaScript"() {
		const { page } = await visit("/", { javaScriptEnabled: false });
		assert.equal(await page.locator("#get-msi").isVisible(), true);
		assert.equal(await page.locator(".themes").isVisible(), false);
	},
	async "what's new: newer on top, saved ones once, older folded, markup shown as text"() {
		const { page, seen } = await visit("/whats-new");
		assert.deepEqual(await page.locator("[data-version]").evaluateAll((e) => e.map((x) => `${x.localName} ${x.dataset.version}`)),
			["article 1.22.0", "article 1.21.1", "article 1.21.0", "article 1.20.1", "article 1.20.0", "article 1.16.0", "article 1.15.1", "details 1.14.5"]);
		assert.equal(await page.locator("#releases img").count(), 0);
		assert.deepEqual(seen.errors, []);
	},
	async "what's new: GitHub away"() {
		const { page } = await visit("/whats-new", { github: null });
		assert.match(await page.textContent("#releases-status"), /Couldn't reach GitHub/);
		assert.equal(await page.locator("#older-section").isVisible(), false);
	},
	async "a theme picked by keyboard is kept on the next page, before the first paint"() {
		const { page } = await visit("/");
		await page.keyboard.press("Tab");
		assert.equal(await page.evaluate(() => document.activeElement.className), "skip");
		await page.getByRole("button", { name: "Editorial", exact: true }).focus();
		await page.keyboard.press("Enter");
		await page.waitForFunction(() => document.documentElement.dataset.theme === "editorial");
		assert.equal(await page.locator('button[data-set-theme="editorial"][aria-pressed="true"]').count(), 2);
		await page.goto(`${local.origin}/roadmap`, { waitUntil: "commit" });
		await page.waitForSelector("h1");
		assert.equal(await page.evaluate(() => document.documentElement.dataset.theme), "editorial");
	},
	async "invite: names the friend, opens Nixie, and sends the code nowhere"() {
		const invite = code("NXF1-", "Sam <b>", 64);
		const { page, seen } = await visit(`/f#${invite}`);
		assert.equal(await page.textContent("#who"), "Sam <b>");
		assert.equal(await page.getAttribute("#open", "href"), `nixie://friend?code=${invite}`);
		assert.equal(await page.locator("#how-friend").isVisible(), true);
		assert.equal(await page.locator("#how-inbox").isVisible(), false);
		assert.equal(await page.locator("#broken, #make").filter({ visible: true }).count(), 0);
		assert.ok(seen.requests.every((url) => url.startsWith(local.origin) && !url.split("#")[0].includes(invite.slice(5, 20))), seen.requests.join("\n"));
		assert.equal(await page.evaluate(() => fetch("https://api.github.com/").then(() => "sent", () => "blocked")), "blocked");
		assert.equal(await page.evaluate(() => JSON.stringify([localStorage, sessionStorage])), "[{},{}]");
		// Another invite in the same tab.
		await page.evaluate((next) => { location.hash = next; }, code("NXI1-", "Ana", 32));
		await page.waitForFunction(() => document.getElementById("who").textContent === "Ana");
		assert.equal(await page.locator("#how-inbox").isVisible(), true);
	},
	async "invite: copy puts the code on the clipboard"() {
		const invite = code("NXF1-", "Sam", 64);
		const { page } = await visit(`/f#${invite}`, { permissions: ["clipboard-read", "clipboard-write"] });
		await page.click("#copy");
		await page.waitForFunction(() => document.getElementById("copy-status").textContent.startsWith("Copied"));
		assert.equal(await page.evaluate(() => navigator.clipboard.readText()), invite);
	},
	async "invite: a cut link says so, and offers no button"() {
		const { page } = await visit(`/f#${code("NXI1-", "Sam", 32).slice(0, -6)}`);
		assert.equal(await page.locator("#broken").isVisible(), true);
		assert.equal(await page.locator("#open").isVisible(), false);
	},
	async "invite: a pasted friend code becomes a link this page opens"() {
		const { page } = await visit("/f");
		assert.equal(await page.locator("#broken, #invite").filter({ visible: true }).count(), 0);
		await page.fill("#own-code", "nope");
		assert.match(await page.textContent("#own-status"), /whole friend code/);
		const mine = code("NXF1-", "Me", 64);
		await page.fill("#own-code", mine);
		assert.equal(await page.inputValue("#own-link"), `${local.origin}/f#${mine}`);
	},
	async "nothing spills sideways at 320, 360, 768 and 1920 wide, in any theme"() {
		const { page } = await visit("/");
		for (const path of ["/", "/whats-new", "/roadmap", `/f#${code("NXF1-", "W".repeat(32), 64)}`, "/f"]) {
			await page.goto("about:blank");
			await page.goto(local.origin + path, { waitUntil: "networkidle" });
			for (const width of [320, 360, 768, 1920]) {
				await page.setViewportSize({ width, height: 800 });
				for (const theme of ["drive-in", "cinematic", "editorial", "classic"]) {
					const wide = await page.evaluate((t) => {
						document.documentElement.dataset.theme = t;
						return document.documentElement.scrollWidth - document.documentElement.clientWidth;
					}, theme);
					assert.ok(wide <= 0, `${path.slice(0, 12)} ${theme} at ${width}: ${wide} px too wide`);
				}
			}
		}
	},
	async "offline: a page seen before still opens, and no invite code was kept"() {
		const invite = code("NXI1-", "Sam", 32);
		const { page, context } = await visit("/", { sw: "allow" });
		await page.evaluate(() => navigator.serviceWorker.ready);
		await page.waitForFunction(() => navigator.serviceWorker.controller);
		await page.goto(`${local.origin}/f#${invite}`, { waitUntil: "networkidle" });
		const keys = await page.evaluate(async () => (await Promise.all((await caches.keys()).map(async (n) => (await (await caches.open(n)).keys()).map((r) => r.url)))).flat());
		assert.ok(keys.length > 10 && keys.every((k) => !k.includes("NXI1")), keys.join("\n"));
		await context.setOffline(true);
		await page.goto(`${local.origin}/roadmap`);
		assert.equal(await page.textContent("h1"), "Roadmap");
		await page.goto(`${local.origin}/f#${invite}`);
		assert.equal(await page.textContent("#who"), "Sam");
	},
	async "an unknown address gets the 404 page"() {
		const { page } = await visit("/nope");
		assert.equal(await page.textContent("h1"), "Not on the schedule");
	},
};

let failed = 0;
await Promise.all(Object.entries(checks).map(async ([name, check]) => {
	try {
		await check();
		console.log(`ok   ${name}`);
	} catch (error) {
		failed++;
		console.log(`FAIL ${name}\n     ${error.message}`);
	}
}));

if (shots) {
	const saved = { github: null, deviceScaleFactor: 2 };
	const invite = `/f#${code("NXF1-", "Sam", 64)}`;
	const wanted = [
		...["drive-in", "cinematic", "editorial", "classic"].flatMap((theme) => ["dark", "light"].map((colorScheme) => [`home-${theme}-${colorScheme}`, "/", { theme, colorScheme }])),
		["roadmap", "/roadmap", { theme: "drive-in" }], ["roadmap-editorial", "/roadmap", { theme: "editorial" }], ["whats-new", "/whats-new", { theme: "cinematic" }], ["invite", invite, {}],
		["invite-light-classic", invite, { theme: "classic", colorScheme: "light" }], ["invite-make", "/f", {}],
		["home-phone", "/", { viewport: { width: 390, height: 844 } }], ["invite-phone", invite, { viewport: { width: 390, height: 844 } }],
	];
	for (const [name, path, options] of wanted) {
		const { page, context } = await visit(path, { ...saved, ...options });
		await page.screenshot({ path: join(shots, `${name}.png`) });
		await context.close();
	}
}
await browser.close();
local.close();
console.log(failed ? `${failed} failed` : `all ${Object.keys(checks).length} passed`);
process.exitCode = failed ? 1 : 0;
