// Reads what a Nixie invite link carries. The same rules as ui/FluentFin.Core/Social (FriendCode.cs, Inbox/InboxIdentity.cs):
// "NXI1-" is a friend inbox address (name and Ed25519 key), "NXF1-" the friend code Nixie has had since 1.20 (name and P-256 key).
// Nixie checks the key itself again when it opens the code; here a code only has to be whole.
const KINDS = {
	"NXI1-": { kind: "inbox", key: 32, max: 300 },
	"NXF1-": { kind: "friend", key: 64, max: 400 },
};
const MAX_NAME = 32;

function decodeBase64Url(text) {
	if (!/^[A-Za-z0-9_-]+$/.test(text)) {
		return null;
	}
	try {
		return Uint8Array.from(atob(text.replaceAll("-", "+").replaceAll("_", "/")), (c) => c.charCodeAt(0));
	} catch {
		return null;
	}
}

/** A name without control, bidi, zero-width, private or unassigned characters, at most 32 UTF-16 units of whole letters. */
export function cleanName(name) {
	const text = name.replace(/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\p{Co}\p{Cn}]/gu, "").trim();
	if (text.length <= MAX_NAME) {
		return text;
	}
	let cut = "";
	const letters = "Segmenter" in Intl
		? Array.from(new Intl.Segmenter("en", { granularity: "grapheme" }).segment(text), (s) => s.segment)
		: Array.from(text);
	for (const letter of letters) {
		if (cut.length + letter.length > MAX_NAME) {
			break;
		}
		cut += letter;
	}
	return cut.trimEnd();
}

/** @returns {{kind: "inbox"|"friend", name: string, code: string}|null} null for anything that isn't a whole code; never throws. */
export function parseCode(input) {
	if (typeof input !== "string" || input.length > 1000) {
		return null;
	}
	const code = input.replace(/\s/g, "");
	const rule = KINDS[code.slice(0, 5)];
	if (!rule || code.length > rule.max) {
		return null;
	}
	const bytes = decodeBase64Url(code.slice(5));
	if (!bytes || bytes[0] === 0 || bytes[0] > MAX_NAME * 4 || bytes.length !== 1 + bytes[0] + rule.key) {
		return null;
	}
	let name;
	try {
		name = cleanName(new TextDecoder("utf-8", { fatal: true }).decode(bytes.subarray(1, 1 + bytes[0])));
	} catch {
		return null;
	}
	return name ? { kind: rule.kind, name, code } : null;
}

/** The code in a page address's fragment ("#NXI1-..."), or null. */
export function parseFragment(hash) {
	try {
		return parseCode(decodeURIComponent(hash.replace(/^#/, "")));
	} catch {
		return null;
	}
}

export const nixieLink = (code) => `nixie://friend?code=${encodeURIComponent(code)}`;
export const pageLink = (origin, code) => `${origin}/f#${code}`;
