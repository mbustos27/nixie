# Nixie's site (Cloudflare Pages, not deployed)

The download page, What's new, the public roadmap and the friend-invite page (`/f`) from [docs/FRIEND-INBOX.md](../docs/FRIEND-INBOX.md).
Plain HTML, CSS and JavaScript in `public/`, with no build step. Nothing here is deployed yet, and no account id or token
belongs in this folder.

| Path | What |
|---|---|
| `public/` | Everything that is served. `_headers` holds the content policy, `_redirects` the short links (`/download`, `/tv`, `/source`) |
| `public/js/friend-code.js` | Reads `NXI1-` and `NXF1-` codes by the rules of `ui/FluentFin.Core/Social`. Change both together |
| `public/sw.js` | Keeps a copy for offline: the network first, the copy only without one. Never the part after `#` |
| `test/` | The lint and unit tests, a local stand-in for Pages, and the browser checks |
| `wrangler.toml` | The project name, `nixie-app`, and the folder to serve; no account id or token |

## Look at it and test it (Node 22)

    cd site
    npm start               # http://127.0.0.1:8788
    npm test                # pages, links, contrast, shapes, words, codes, release notes: nothing to install
    npm run test:browser    # needs Playwright with Chromium; add a folder to save screenshots

`SITE_ORIGIN=http://127.0.0.1:8788` runs the browser checks against `npx wrangler pages dev` (it needs no account).

## What asks whom

Download and What's new read the public release list from `api.github.com` in the visitor's browser, at most every 10 minutes. Each page
holds a saved copy and works without it. The invite page's policy blocks every request it could make from script, and the code after `#`
is never sent, logged or stored. There are no cookies, analytics or outside fonts.

## With each release

The pages find a new release by themselves. By hand: the saved copies in `index.html` and `whats-new.html`, `roadmap.html` with
`docs/ROADMAP.md`, and the invite page's "Nixie 1.20 doesn't open links yet" once a release registers `nixie://`.

## Put it online (the maintainer, once)

GitHub Actions deploys this site and the friend inbox relay ([.github/workflows/cloudflare.yml](../.github/workflows/cloudflare.yml)).
There is no database to create and no id to paste into a file.

1. **Open Workers & Pages** in the [Cloudflare dashboard](https://dash.cloudflare.com/?to=/:account/workers-and-pages). If it asks for a
   `workers.dev` name, pick one: the relay's address is under it. Copy the **Account ID** shown there.
2. **[Create a token](https://dash.cloudflare.com/profile/api-tokens):** Create Token, Custom token, with these two permissions, on this
   one account, and nothing else:

   | Scope | Permission | Level |
   |---|---|---|
   | Account | Cloudflare Pages | Edit |
   | Account | Workers Scripts | Edit |

   Cloudflare is renaming the second one. If Workers Scripts isn't listed, choose Workers with Admin: Editor can't create the relay the
   first time, only update it. The relay's Durable Objects need no permission of their own, and D1 isn't used.
3. **Add two [repository secrets](https://github.com/mbustos27/nixie/settings/secrets/actions):** `CLOUDFLARE_API_TOKEN` and
   `CLOUDFLARE_ACCOUNT_ID`. Never put either in a file, an issue or a chat.
4. **Try it:** [Actions, Cloudflare](https://github.com/mbustos27/nixie/actions/workflows/cloudflare.yml), Run workflow, with **Dry run** on.
   It runs the tests, checks the token and says what a real run would do.
5. **Go online:** run it again with **Dry run** off. The log ends with each address. If `nixie-app.pages.dev` is taken, Cloudflare adds
   a few characters to the address.

After that, a push to `main` that changes `site/`, `tools/friend-inbox/`, `tools/cloudflare/` or the workflow tests and updates both. A push
never puts something online for the first time, and without the secrets it only runs the tests. To deploy just one, pick it under
**What to deploy**. To stop, delete the two secrets; what is online stays until it is deleted in Cloudflare.

The rules are in [tools/cloudflare/plan.js](../tools/cloudflare/plan.js) (`npm test` there); wrangler's version is pinned next to it. The
workflow runs `npm test` here, not the browser checks: run those by hand before a change to a page.
