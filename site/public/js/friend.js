import { nixieLink, pageLink, parseCode, parseFragment } from "./friend-code.js";

const $ = (id) => document.getElementById(id);

async function copy(text, status, done) {
	try {
		await navigator.clipboard.writeText(text);
		status.textContent = done;
	} catch {
		status.textContent = "This browser didn't allow copying. Select the text and press Ctrl+C.";
	}
}

function show() {
	const hash = location.hash;
	const person = parseFragment(hash);
	$("invite").hidden = !person;
	$("broken").hidden = Boolean(person) || hash.length < 2;
	$("make").hidden = Boolean(person);
	$("copy-status").textContent = "";
	if (!person) {
		document.title = "Friend invites - Nixie";
		return;
	}
	// textContent only: the name is whatever the link says.
	$("who").textContent = person.name;
	$("code").value = person.code;
	$("open").href = nixieLink(person.code);
	$("how-friend").hidden = person.kind !== "friend";
	$("how-inbox").hidden = person.kind !== "inbox";
	document.title = `${person.name} invited you - Nixie`;
}

$("copy").addEventListener("click", () => copy($("code").value, $("copy-status"), "Copied. Now paste it in Nixie."));
$("code").addEventListener("focus", () => $("code").select());

$("own-code").addEventListener("input", () => {
	const text = $("own-code").value;
	const me = parseCode(text);
	$("own-link").value = me ? pageLink(location.origin, me.code) : "";
	$("own-result").hidden = !me;
	const wrong = text.trim() !== "" && !me;
	$("own-code").setAttribute("aria-invalid", String(wrong));
	$("own-status").textContent = wrong ? "That isn't a whole friend code. It starts with NXF1- and is one long line." : "";
});
$("own-link").addEventListener("focus", () => $("own-link").select());
$("own-copy").addEventListener("click", () => copy($("own-link").value, $("own-status"), "Copied. Send it to your friend."));

$("not-windows").hidden = /Windows/.test(navigator.userAgent);
addEventListener("hashchange", show);
show();
