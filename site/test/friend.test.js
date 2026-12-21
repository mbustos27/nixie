import assert from "node:assert/strict";
import { generateKeyPairSync, randomBytes } from "node:crypto";
import test from "node:test";
import { cleanName, nixieLink, pageLink, parseCode, parseFragment } from "../public/js/friend-code.js";

// Written as InboxAddress.ToCode and Friend.ToCode write them: name length, name, key.
export const encode = (prefix, name, key) => {
	const bytes = Buffer.from(name, "utf8");
	return prefix + Buffer.concat([Buffer.from([bytes.length]), bytes, key]).toString("base64url");
};
const ed = () => Buffer.from(generateKeyPairSync("ed25519").publicKey.export({ format: "jwk" }).x, "base64url");
const p256 = () => randomBytes(64);

test("reads both kinds of code, with the name", () => {
	const inbox = encode("NXI1-", "Sam", ed());
	const friend = encode("NXF1-", "Zoë 🎬", p256());
	assert.deepEqual(parseCode(inbox), { kind: "inbox", name: "Sam", code: inbox });
	assert.deepEqual(parseCode(friend), { kind: "friend", name: "Zoë 🎬", code: friend });
});

test("a link survives the round trip the app makes", () => {
	const code = encode("NXI1-", "Sam", ed());
	const page = new URL(pageLink("https://example.pages.dev", code));
	assert.equal(page.pathname, "/f");
	assert.equal(page.search, "");
	assert.equal(parseFragment(page.hash).code, code);
	assert.equal(parseFragment(`#${encodeURIComponent(code)}`).code, code);
	const app = new URL(nixieLink(code));
	assert.equal(app.protocol, "nixie:");
	assert.equal(app.host, "friend");
	assert.equal(app.searchParams.get("code"), code);
});

test("spaces and line breaks from a chat app are forgiven", () => {
	const code = encode("NXF1-", "Sam", p256());
	assert.equal(parseCode(` ${code.slice(0, 30)}\n${code.slice(30)} `).code, code);
});

test("anything else is refused, and nothing throws", () => {
	const code = encode("NXI1-", "Sam", ed());
	const bad = [
		"", "#", "#%", "#%E0%A4%A", "junk", "NXI1-", code.slice(0, -4), `${code}AAAA`, code.replace("NXI1", "NXF1"), code.toLowerCase(),
		`${code.slice(0, 20)}"><img src=x>`, "javascript:alert(1)", encode("NXI1-", "", ed()), encode("NXI1-", "\u202e\u200b", ed()),
		`NXI1-${Buffer.concat([Buffer.from([2, 0xff, 0xfe]), ed()]).toString("base64url")}`, "NXI1-".padEnd(5000, "A"),
	];
	for (const text of bad) {
		assert.equal(parseFragment(text.startsWith("#") ? text : `#${text}`), null, text.slice(0, 60));
	}
	assert.equal(parseCode(undefined), null);
});

test("a name can't hide or reorder text, and is cut to whole letters", () => {
	assert.equal(cleanName(" S\u202eam\u200b\u0000 "), "Sam");
	assert.equal(cleanName("a".repeat(40)).length, 32);
	assert.equal(cleanName(`${"a".repeat(31)}👩‍🚀`), "a".repeat(31));
});
