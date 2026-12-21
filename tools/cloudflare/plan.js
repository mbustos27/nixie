// Decides what .github/workflows/cloudflare.yml may do with one target: node plan.js <pages|worker> <name>.
// It only reads from Cloudflare. The rule it keeps: a push updates the site once it is online, and only a run started by hand puts it there first.
// The relay goes up only from a run started by hand with its own box ticked, never from a push: docs/SECURITY-REVIEW.md says what is open.
import { appendFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

const KINDS = {
	pages: { what: "Pages project", path: (name) => `pages/projects/${name}`, missing: [8000007] },
	// Not workers/services: that one answers "no such Worker" to a token that has no Workers permission at all.
	worker: { what: "Worker", path: (name) => `workers/scripts/${name}/deployments`, missing: [10007, 10090] },
};

// Only Cloudflare's own codes for "no such project" and "no such Worker" (the ones wrangler goes by) count as missing. A refused token or a wrong account id stops the run.
export async function isOnline(kind, name, { token, account, base = "https://api.cloudflare.com/client/v4", get = fetch }) {
	const { what, path, missing } = KINDS[kind];
	const response = await get(`${base}/accounts/${account}/${path(name)}`, { headers: { authorization: `Bearer ${token}` }, signal: AbortSignal.timeout(30_000) });
	if (response.ok) {
		return true;
	}
	const codes = ((await response.json().catch(() => null))?.errors ?? []).map((e) => e.code);
	if (codes.some((code) => missing.includes(code))) {
		return false;
	}
	throw new Error(`Cloudflare didn't say whether the ${what} ${name} exists (HTTP ${response.status}, code ${codes.join(", ") || "none"}). Check the token's permissions and the account id.`);
}

// The account's workers.dev name can be a person's name, and this repository's logs are public: the runner hides it once it is told.
export async function accountName({ token, account, base = "https://api.cloudflare.com/client/v4", get = fetch }) {
	const response = await get(`${base}/accounts/${account}/workers/subdomain`, { headers: { authorization: `Bearer ${token}` }, signal: AbortSignal.timeout(30_000) });
	const name = (await response.json().catch(() => null))?.result?.subdomain;
	if (!response.ok || !name) {
		throw new Error("The account has no workers.dev name yet, or the token can't read it. Pick one in Cloudflare under Workers & Pages.");
	}
	return name;
}

export async function plan(kind, name, { byHand, dryRun, relay, onMain, token, account, ...rest }) {
	const { what } = KINDS[kind];
	if (kind === "worker" && !(byHand && relay === true)) {
		return { action: "none", why: `Tests only: the relay is deployed only by hand, with "Also deploy the relay" ticked.` };
	}
	const wanted = !byHand || !dryRun;
	if (wanted && !onMain) {
		throw new Error("Only main is deployed. Run it on main, or as a dry run.");
	}
	if (!token || !account) {
		if (byHand && wanted) {
			throw new Error("Add the repository secrets CLOUDFLARE_API_TOKEN and CLOUDFLARE_ACCOUNT_ID first (site/README.md).");
		}
		return { action: "none", why: `Tests only: the Cloudflare secrets aren't set, so nothing was asked about ${name}.` };
	}
	const online = await isOnline(kind, name, { token, account, ...rest });
	if (!wanted) {
		return { action: "none", why: `Dry run: a real run would ${online ? "update" : "create"} the ${what} ${name}. Nothing was changed.` };
	}
	if (!online && !byHand) {
		return { action: "none", why: `The ${what} ${name} isn't online yet. The first deploy is a run started by hand, with dry run off.` };
	}
	return { action: online ? "update" : "create", why: `${online ? "Updating" : "Creating"} the ${what} ${name}.` };
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
	const env = process.env;
	try {
		const { action, why } = await plan(process.argv[2], process.argv[3], {
			byHand: env.GITHUB_EVENT_NAME === "workflow_dispatch",
			dryRun: env.DRY_RUN !== "false",
			relay: env.RELAY === "true",
			onMain: env.GITHUB_REF === "refs/heads/main",
			token: env.CLOUDFLARE_API_TOKEN,
			account: env.CLOUDFLARE_ACCOUNT_ID,
		});
		if (process.argv[2] === "worker" && action !== "none") {
			console.log(`::add-mask::${await accountName({ token: env.CLOUDFLARE_API_TOKEN, account: env.CLOUDFLARE_ACCOUNT_ID })}`);
		}
		console.log(`::notice::${why}`);
		appendFileSync(env.GITHUB_OUTPUT, `action=${action}\n`);
		appendFileSync(env.GITHUB_STEP_SUMMARY, `${why}\n`);
	} catch (error) {
		console.log(`::error::${error.message}`);
		process.exitCode = 1;
	}
}
