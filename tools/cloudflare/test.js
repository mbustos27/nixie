import assert from "node:assert/strict";
import test from "node:test";
import { accountName, plan } from "./plan.js";

const answer = (status, ...codes) => async () => new Response(JSON.stringify({ errors: codes.map((code) => ({ code })) }), { status });
const online = answer(200);
const missing = { pages: answer(404, 8000007), worker: answer(404, 10007) };
const push = { byHand: false, dryRun: true, onMain: true, token: "t", account: "a" };
const real = { ...push, byHand: true, dryRun: false, relay: true };
const dry = { ...real, dryRun: true };
const never = async () => assert.fail("asked Cloudflare");

for (const kind of ["pages", "worker"]) {
	const act = async (how, get) => (await plan(kind, "x", { ...how, get })).action;

	test(`${kind}: a real run by hand creates, then updates; a dry run does neither`, async () => {
		assert.equal(await act(real, missing[kind]), "create");
		assert.equal(await act(real, online), "update");
		assert.equal(await act(dry, missing[kind]), "none");
		assert.equal(await act(dry, online), "none");
	});

	test(`${kind}: without both secrets nothing is asked, and only a real run by hand fails`, async () => {
		for (const gone of [{ token: "" }, { account: "" }]) {
			assert.equal(await act({ ...dry, ...gone }, never), "none");
			await assert.rejects(act({ ...real, ...gone }, never), /repository secrets/);
		}
	});

	test(`${kind}: a refused token, a wrong account or an outage is an error, not "missing"`, async () => {
		for (const get of [answer(403, 10000), answer(404, 7003), answer(404), answer(400, 7003), async () => new Response("<html>", { status: 502 })]) {
			await assert.rejects(act(real, get), /Check the token/);
		}
	});

	test(`${kind}: another branch can only have a dry run`, async () => {
		await assert.rejects(act({ ...real, onMain: false }, never), /Only main/);
		assert.equal(await act({ ...dry, onMain: false }, online), "none");
	});
}

test("the site: a push updates it once it is online and never creates it", async () => {
	assert.equal((await plan("pages", "x", { ...push, get: online })).action, "update");
	assert.equal((await plan("pages", "x", { ...push, get: missing.pages })).action, "none");
	assert.equal((await plan("pages", "x", { ...push, token: "", get: never })).action, "none");
	await assert.rejects(plan("pages", "x", { ...push, get: answer(403, 10000) }), /Check the token/);
});

test("the relay: a push never deploys it, and by hand only with its own box ticked", async () => {
	for (const how of [push, { ...push, relay: true }, { ...real, relay: false }, { ...real, relay: undefined }, { ...dry, relay: false }]) {
		assert.equal((await plan("worker", "x", { ...how, get: never })).action, "none");
	}
});

test("the site doesn't need the relay's box", async () => {
	assert.equal((await plan("pages", "x", { ...real, relay: false, get: missing.pages })).action, "create");
});

test("the relay is asked about where a token without the Workers permission is refused", async () => {
	const urls = [];
	await plan("worker", "x", { ...dry, get: async (url) => (urls.push(url), online()) });
	assert.deepEqual(urls, ["https://api.cloudflare.com/client/v4/accounts/a/workers/scripts/x/deployments"]);
});

test("the account's workers.dev name is read so the log can hide it; without one the run stops", async () => {
	const get = (body, status = 200) => async () => new Response(JSON.stringify(body), { status });
	assert.equal(await accountName({ token: "t", account: "a", get: get({ result: { subdomain: "some-name" } }) }), "some-name");
	await assert.rejects(accountName({ token: "t", account: "a", get: get({ errors: [{ code: 10007 }] }, 404) }), /workers\.dev name/);
});
