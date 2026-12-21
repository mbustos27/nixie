# Nixie's site (Cloudflare Pages, not deployed)

The download page, What's new, the public roadmap and the friend-invite page (`/f`) from [docs/FRIEND-INBOX.md](../docs/FRIEND-INBOX.md).
Plain HTML, CSS and JavaScript in `public/`, with no build step. Nothing here is deployed, and no Cloudflare account or token is used.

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

## To put it online (the maintainer)

1. Make a free Cloudflare account (no card). The site becomes `nixie-app.pages.dev`; if that name is taken, change it in `wrangler.toml`.
2. `npx wrangler login`, then `npx wrangler pages deploy` in this folder.
