import assert from "node:assert/strict";
import test from "node:test";
import { plan } from "./plan.js";

const answer = (status, ...codes) => async () => new Response(JSON.stringify({ errors: codes.map((code) => ({ code })) }), { status });
const online = answer(200);
const missing = { pages: answer(404, 8000007), worker: answer(404, 10007) };
const push = { byHand: false, dryRun: true, onMain: true, token: "t", account: "a" };
const real = { ...push, byHand: true, dryRun: false };
const dry = { ...push, byHand: true };
const never = async () => assert.fail("asked Cloudflare");

for (const kind of ["pages", "worker"]) {
	const act = async (how, get) => (await plan(kind, "x", { ...how, get })).action;

	test(`${kind}: a push updates what is online and never creates`, async () => {
		assert.equal(await act(push, online), "update");
		assert.equal(await act(push, missing[kind]), "none");
	});

	test(`${kind}: a real run by hand creates, then updates; a dry run does neither`, async () => {
		assert.equal(await act(real, missing[kind]), "create");
		assert.equal(await act(real, online), "update");
		assert.equal(await act(dry, missing[kind]), "none");
		assert.equal(await act(dry, online), "none");
	});

	test(`${kind}: without both secrets nothing is asked, and only a real run by hand fails`, async () => {
		for (const gone of [{ token: "" }, { account: "" }]) {
			assert.equal(await act({ ...push, ...gone }, never), "none");
			assert.equal(await act({ ...dry, ...gone }, never), "none");
			await assert.rejects(act({ ...real, ...gone }, never), /repository secrets/);
		}
	});

	test(`${kind}: a refused token, a wrong account or an outage is an error, not "missing"`, async () => {
		for (const get of [answer(403, 10000), answer(404, 7003), answer(404), answer(400, 7003), async () => new Response("<html>", { status: 502 })]) {
			await assert.rejects(act(real, get), /Check the token/);
			await assert.rejects(act(push, get), /Check the token/);
		}
	});

	test(`${kind}: another branch can only have a dry run`, async () => {
		await assert.rejects(act({ ...real, onMain: false }, never), /Only main/);
		assert.equal(await act({ ...dry, onMain: false }, online), "none");
	});
}
