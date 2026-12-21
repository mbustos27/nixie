# Nixie's documents

Every document in the repository, by subject. New here? Start with [What Nixie does](FEATURES.md).

## Using Nixie

- [FEATURES.md](FEATURES.md): what the app does, up to 1.20.
- [SHORTCUTS.md](SHORTCUTS.md): the keyboard and mouse shortcuts.
- [WATCH-TOGETHER.md](WATCH-TOGETHER.md): what a Watch together invite and the direct link protect, and what they don't.
- [CHANGELOG.md](../CHANGELOG.md): what changed in each release, and what is merged but not released.
- [SECURITY-REVIEW.md](SECURITY-REVIEW.md): the 2026-12-21 review of the friend inbox and the direct link: what was fixed, what is open.
- [PRIVACY.md](../PRIVACY.md): what leaves your PC, and where it goes.
- [SECURITY.md](../SECURITY.md): how to report a security problem.

## Plans and status

- [ROADMAP.md](ROADMAP.md): what is planned, built and released, newest entry first, with the release rules.
- [ROADMAP-ARCHIVE.md](ROADMAP-ARCHIVE.md): the roadmap's older entries.
- [KNOWN-ISSUES.md](KNOWN-ISSUES.md): what is open, accepted or not verified, and the fix queue.
- [FRIEND-INBOX.md](FRIEND-INBOX.md): the design of the friend inbox and link site (both are online; no release uses the relay yet).

## How it works

- [BRIDGE.md](BRIDGE.md): the protocol between the UI and the playback backend; the contract both sides are tested against.
- [SILO-NATIVE.md](SILO-NATIVE.md): how Nixie talks to Silo's own API.
- [SILO-PLAYBACK.md](SILO-PLAYBACK.md): playback on Silo.
- [JOURNAL.md](JOURNAL.md): the TV journal as built.
- [OPTIMIZATION.md](OPTIMIZATION.md): memory measurements, and what Rust would and wouldn't help.
- [backend/docs/bridge.md](../backend/docs/bridge.md): the backend's side of the bridge.
  [backend/STARTHERE.md](../backend/STARTHERE.md) leads to the backend's other documents, most of them from upstream.

## Design

- [DESIGN-RULES.md](DESIGN-RULES.md): what every change is checked against; each rule comes from a real bug.
- [design/DESIGN.md](design/DESIGN.md): the visual rules (glass, tokens, motion).
- [design/DESIGN-RESEARCH.md](design/DESIGN-RESEARCH.md): the research behind them.
- [brand/README.md](brand/README.md): the logo, the banner and the palette.

## Contributing, testing and releasing

- [CONTRIBUTING.md](../CONTRIBUTING.md): how to contribute. [AGENTS.md](../AGENTS.md) is the guide for AI coding agents.
- [tools/README.md](../tools/README.md): the test harnesses.
- [tools/gate/README.md](../tools/gate/README.md): the basics gate, which every release must pass.
- [QA-SERVERS.md](QA-SERVERS.md): the local Jellyfin test servers.
- [RELEASE.md](RELEASE.md): how a release is built, verified and published.
- [UPSTREAM.md](UPSTREAM.md): the upstream commits Nixie is built from, and how to merge from them.
- [tools/collections/README.md](../tools/collections/README.md): the category catalog and its census.
- [site/README.md](../site/README.md): the public site (download, what's new, roadmap, friend invites) and its tests; online at [nixie-app.pages.dev](https://nixie-app.pages.dev).
- [tools/friend-inbox/README.md](../tools/friend-inbox/README.md): the friend inbox relay draft and its tests.

## Research notes

Kept as they were written, so older names (Seaglass, FluentFin MPV) and plans in them can be out of date.

- Player: [embedding mpv in WinUI](research/winui-mpv-embed.md), [player controls](research/player-controls.md),
  [smooth full screen](research/fullscreen-smoothness.md), [intro and credits sources](research/intro-sources.md)
- Library: [search](research/search.md), [smart collections' data](research/smart-collections-data.md),
  [the TV journal](research/journal-research.md), [Jellyseerr's calls](research/jellyseerr-calls.md)
- Speed and size: [the UI](research/perf-ui.md), [the backend](research/perf-backend.md),
  [the package](research/slim-package.md)
- [UX review](research/ux-review.md)
