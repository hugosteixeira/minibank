# 005: Next.js PWA web app

## Prompt

**Role:** Claude Code writes the spec and verifies; Codex implements the whole frontend.
**Context:** The API is complete (#7 to #10): auth, accounts, deposits, withdrawals, transfers with
`Idempotency-Key`, statement and notifications.
**Task:** A web app customers can install on the phone: sign up, sign in, open the account, see the
balance, deposit, withdraw, transfer, statement and notifications (issue #5).
**Constraints:** The browser never holds the JWT (a backend-for-frontend keeps it in an `httpOnly`
cookie and forwards an allow-list of routes). No floating point for money. One `Idempotency-Key`
per user action, reused on retries and double clicks. The client never computes a balance. No
runtime dependencies beyond what `create-next-app` installs. UI in Portuguese, code in English.
**Done when:** Lint, unit tests and the production build pass in CI; `docker compose up` serves the
app on :3000; a real two-user flow works in a browser.

## What the AI did

- Claude Code wrote `docs/specs/04-web-app.md` directly (the decisions were already settled).
- Codex (`workspace-write`, network enabled for `npm`) scaffolded Next.js 16.5 with
  `create-next-app`, then wrote the BFF route handlers, the screens, `lib/money.ts`
  (string-based parsing to integer cents), the idempotency-key rule and hook, the manifest,
  generated icons with a dependency-free PNG encoder, the service worker, the offline page,
  `node --test` unit tests, the Dockerfile, the compose service and the CI job.
- Claude Code reviewed the BFF and verified the app end to end in a browser against the full
  docker compose stack: sign-up, sign-in, open account, deposit `1.234,56`, a **double click** on
  Transfer moved money once, the receiver got the notification, "Saldo insuficiente" shown for an
  overdraft, the mobile layout at 375 px, the manifest, and that the session cookie is invisible to
  JavaScript.

## Agents, skills and tools

- Codex CLI (`codex exec --sandbox workspace-write -c sandbox_workspace_write.network_access=true`):
  implementation.
- Claude Code built-in browser: end-to-end check.
- A Claude reviewer subagent and Codex (read-only) reviewed the PR.

## Human decisions and corrections

- Tailwind classes were in the markup but no utility CSS was generated (1 KB of CSS): while removing
  the boilerplate, the Turbopack loader rule for `@tailwindcss/turbopack` had been dropped from
  `next.config.ts`. Claude Code found it in the Next 16.5 docs shipped in `node_modules` and
  restored it (9.5 KB of CSS, layout fixed). Codex's own checks passed because lint, tests and build
  do not look at styles: only the browser check caught it.
- Service worker registration could not be verified: the app's embedded browser refuses to
  register any service worker. The script is valid and served with the right headers; Codex
  checked its caching rules against a stub. Installation should be checked in Chrome.
- Codex's PR review asked for changes. Fixed: the login/sign-up form had no `method`, so before hydration a submit would be a GET with the password in the URL (now `method="post"`); the BFF now rejects mutations whose `Origin` is not the app itself (`SameSite=Lax` still allows sibling origins on the same site), checked with `curl` (403) and from the browser (200); the service worker no longer precaches `/`. Declined: a claimed Int64 decoding failure (`JSON.parse` does not throw on large integers and amounts stay far below 2^53). Tracked as https://github.com/hugosteixeira/minibank/issues/12: the API's per-IP auth rate limit is shared by every user behind the BFF.
