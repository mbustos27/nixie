// The published releases, read from GitHub in the visitor's browser. Pages show their saved copy first and work without this.
const URL_ = "https://api.github.com/repos/mbustos27/nixie/releases?per_page=30";
const KEEP_MS = 10 * 60 * 1000; // GitHub allows 60 unsigned requests an hour from one address
const KEY = "nixie-releases";

export async function getReleases() {
	try {
		const kept = JSON.parse(sessionStorage.getItem(KEY));
		if (Date.now() - kept.at < KEEP_MS) {
			return kept.releases;
		}
	} catch {
		// Nothing kept, or storage is blocked.
	}
	const response = await fetch(URL_, {
		headers: { Accept: "application/vnd.github+json" },
		signal: AbortSignal.timeout(8000),
	});
	if (!response.ok) {
		throw new Error(`GitHub answered ${response.status}`);
	}
	const releases = (await response.json())
		.filter((r) => !r.draft && !r.prerelease && /^v\d+(\.\d+)+$/.test(r.tag_name))
		.map((r) => ({
			version: r.tag_name.slice(1),
			at: r.published_at,
			body: r.body ?? "",
			assets: r.assets.map((a) => ({ name: a.name, size: a.size, url: a.browser_download_url })),
		}));
	if (!releases.length) {
		throw new Error("GitHub listed no releases");
	}
	try {
		sessionStorage.setItem(KEY, JSON.stringify({ at: Date.now(), releases }));
	} catch {
		// Too big or blocked: the next page asks again.
	}
	return releases;
}

export const compareVersions = (a, b) => {
	const [x, y] = [a, b].map((v) => v.split(".").map(Number));
	for (let i = 0; i < Math.max(x.length, y.length); i++) {
		if ((x[i] ?? 0) !== (y[i] ?? 0)) {
			return (x[i] ?? 0) - (y[i] ?? 0);
		}
	}
	return 0;
};

/** The installer, the zip and their checksums of one release; null for one that isn't attached. */
export function downloads(release) {
	const find = (end) => release.assets.find((a) => a.name === `Nixie-${release.version}-win-x64.${end}`
		&& a.url.startsWith("https://github.com/mbustos27/nixie/releases/download/")) ?? null;
	return { msi: find("msi"), zip: find("zip"), msiHash: find("msi.sha256"), zipHash: find("zip.sha256") };
}

export const day = (iso) => new Date(iso).toLocaleDateString("en-US", { month: "long", day: "numeric", year: "numeric" });
export const megabytes = (bytes) => `${Math.round(bytes / 1e6)} MB`;
