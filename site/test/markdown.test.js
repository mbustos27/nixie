import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { parseBlocks, parseInline } from "../public/js/markdown.js";
import { compareVersions, downloads } from "../public/js/releases.js";

test("bullets keep their wrapped lines, and a blank line ends them", () => {
	assert.deepEqual(parseBlocks("Lead\r\nmore\n\n- **One.** a\n  b\n- Two\n\nAfter"), [
		{ type: "paragraph", text: "Lead more" },
		{ type: "list", items: [{ text: "**One.** a b" }, { text: "Two" }] },
		{ type: "paragraph", text: "After" },
	]);
});

test("bold, code and https links only", () => {
	assert.deepEqual(parseInline("**`P`** and [x](https://a.b/c) [y](javascript:z)"), [
		{ type: "strong", children: [{ type: "code", text: "P" }] },
		{ type: "text", text: " and " },
		{ type: "link", text: "x", href: "https://a.b/c" },
		{ type: "text", text: " [y](javascript:z)" },
	]);
	assert.deepEqual(parseInline("<img src=x onerror=alert(1)>"), [{ type: "text", text: "<img src=x onerror=alert(1)>" }]);
});

test("the real changelog leaves no loose bullets or bold marks at the start of a line", () => {
	const changelog = readFileSync(new URL("../../CHANGELOG.md", import.meta.url), "utf8").split(/^## /m)[1];
	const blocks = parseBlocks(changelog);
	assert.ok(blocks.some((b) => b.type === "list" && b.items.length >= 4));
	assert.ok(blocks.every((b) => b.type === "list" || !/^[-*] /.test(b.text)));
});

test("versions sort as numbers, and only this repository's files are offered", () => {
	assert.deepEqual(["1.9.1", "1.20.0", "1.16.0"].sort(compareVersions), ["1.9.1", "1.16.0", "1.20.0"]);
	const file = (name, host = "https://github.com/mbustos27/nixie/releases/download/v1.2.0/") => ({ name, size: 1, url: host + name });
	const found = downloads({ version: "1.2.0", assets: [
		file("Seaglass-1.2.0-win-x64.msi"), file("Nixie-1.2.0-win-x64.msi"), file("Nixie-1.2.0-win-x64.zip", "https://evil.example/"),
	] });
	assert.equal(found.msi.name, "Nixie-1.2.0-win-x64.msi");
	assert.equal(found.zip, null);
});
