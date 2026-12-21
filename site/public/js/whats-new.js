import { compareVersions, day, getReleases } from "./releases.js";
import { render } from "./markdown.js";

const status = document.getElementById("releases-status");
const list = document.getElementById("releases");
const older = document.getElementById("older");
const saved = new Set(Array.from(list.querySelectorAll("[data-version]"), (e) => e.dataset.version));
const newestSaved = [...saved].sort(compareVersions).at(-1);

const link = (release) => {
	const a = document.createElement("a");
	a.href = `https://github.com/mbustos27/nixie/releases/tag/v${release.version}`;
	a.textContent = "Release files on GitHub";
	const p = document.createElement("p");
	p.append(a);
	return p;
};

try {
	const releases = (await getReleases()).toSorted((a, b) => compareVersions(b.version, a.version));
	const fresh = [];
	for (const release of releases) {
		if (saved.has(release.version)) {
			continue;
		}
		const isNew = compareVersions(release.version, newestSaved) > 0;
		const box = document.createElement(isNew ? "article" : "details");
		box.className = "panel release";
		box.dataset.version = release.version;
		const title = document.createElement(isNew ? "h2" : "summary");
		title.textContent = `Nixie ${release.version}`;
		const when = document.createElement("time");
		when.dateTime = release.at;
		when.textContent = day(release.at);
		if (isNew) {
			const p = document.createElement("p");
			p.className = "meta";
			p.append(when);
			box.append(title, p);
		} else {
			title.append(" ", when);
			box.append(title);
		}
		box.append(render(release.body), link(release));
		if (isNew) {
			fresh.push(box);
		} else {
			older.append(box);
		}
	}
	list.prepend(...fresh);
	document.getElementById("older-section").hidden = !older.children.length;
	status.textContent = "Up to date with GitHub.";
} catch {
	status.textContent = "Couldn't reach GitHub, so this is the copy saved with this page.";
}
