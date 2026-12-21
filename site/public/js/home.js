import { compareVersions, day, downloads, getReleases, megabytes } from "./releases.js";

function tubes(version) {
	const tubes = document.getElementById("tubes");
	tubes.replaceChildren(...Array.from(version, (c) => {
		const tube = document.createElement("span");
		tube.className = c === "." ? "tube dot" : "tube";
		tube.textContent = c;
		return tube;
	}));
	document.getElementById("version").textContent = version;
}

function link(id, asset) {
	const a = document.getElementById(id);
	if (asset) {
		a.href = asset.url;
	}
	return a;
}

try {
	const releases = await getReleases();
	const newest = releases.reduce((a, b) => (compareVersions(a.version, b.version) >= 0 ? a : b));
	const files = downloads(newest);
	if (files.msi && files.zip) {
		tubes(newest.version);
		link("get-msi", files.msi);
		link("get-zip", files.zip);
		link("msi-hash", files.msiHash);
		link("zip-hash", files.zipHash);
		document.getElementById("msi-size").textContent = megabytes(files.msi.size);
		document.getElementById("zip-size").textContent = megabytes(files.zip.size);
		document.getElementById("hash-file").textContent = files.msi.name;
		document.getElementById("released").textContent = day(newest.at);
	}
} catch {
	// The page already says what it knew when it was made, and its links open GitHub's latest release.
}
