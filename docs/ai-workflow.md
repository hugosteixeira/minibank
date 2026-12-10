# How AI agents built MiniBank

[README (English)](../README.md) · [README (Português)](../README.pt-BR.md)

This page shows the AI use in this project: which agent did what in each pull request, and what a
human-in-the-loop check caught. The [prompt log](prompts) has one structured, synthetic prompt per
step: context, task, constraints and done-when. It is not a chat transcript.

## The agents

| Agent | Kind | Defined in | Job |
|---|---|---|---|
| Claude Code | Orchestrator (Claude Opus) | [`CLAUDE.md`](../CLAUDE.md) | Plans, settles open spec questions, writes the money path, runs every check, merges |
| `spec-writer` | Claude subagent (Sonnet) | [`.claude/agents/spec-writer.md`](../.claude/agents/spec-writer.md) | Turns an issue and the decisions taken into `docs/specs/NN-*.md`, listing open questions |
| `test-writer` | Claude subagent / Codex | [`.claude/agents/test-writer.md`](../.claude/agents/test-writer.md) | Writes unit and integration tests from the spec, not from the implementation |
| `money-reviewer` | Claude subagent | [`.claude/agents/money-reviewer.md`](../.claude/agents/money-reviewer.md) | Read-only hunt for ways to create, lose or double-move money, and for tests that would miss it |
| Codex CLI | Second model (OpenAI) | [`AGENTS.md`](../AGENTS.md) | `workspace-write`: writes tests or a whole feature in parallel. `read-only`: reviews every PR before merge |

Skills in [`.claude/skills`](../.claude/skills):

- [`new-feature`](../.claude/skills/new-feature/SKILL.md): the full 10-step loop, summarized below.
- `money-operation`: the checklist for anything that changes a balance.
- `ef-migration`: how to add and check a migration.

## The standard feature loop

Feature PRs followed it, with the variations noted per PR (the web app in #11, and the CI rule
added after #7).

1. Issue, then a spec (`spec-writer`). Claude Code answers the spec's open questions in the spec itself.
2. Branch `feat/<issue>-<name>`.
3. Implementation and tests in parallel, by different agents, each working from the spec.
4. Local checks:
   - Release build with `-warnaserror`.
   - Migration drift check.
   - The suite run 3 times to catch flaky tests.
   - A docker compose smoke test.
5. `money-reviewer` for anything touching money; findings fixed before the PR.
6. A prompt log entry and a PR description: what changed, how it was tested, AI usage.
7. Codex read-only review. Its findings go on the PR as a table, each one fixed, declined with a
   reason, or tracked as an issue.
8. CI green on the head commit (`gh pr checks`, nothing pending), then a squash merge.

## Per pull request

### #7 Foundation

- Claude Code wrote the solution, domain, `DbContext`, migration, compose and CI. Codex wrote the 23 domain unit tests.
- Codex's review asked for changes:
  - The concurrency test did not assert the rollback.
  - The compose ports were bound to all interfaces.
  - An unused `TimeProvider` was registered.

  All three were fixed.
- **Process correction:** the PR was merged while the CI run for the fix commit was still pending.
  Both runs passed, but the rule "green on the head commit" was added to `CLAUDE.md`.

### #8 Auth, accounts, deposits, withdrawals, statement

- `spec-writer` drafted spec 01, and `test-writer` wrote 52 integration tests.
- Those tests found a real problem: 4 of 20 parallel deposits got 409 after 5 retries. The retry
  became 10 attempts with exponential jitter (ADR 0002 updated), and the suite passed 5 runs in a row.
- `money-reviewer` found a login timing leak (unknown emails answered faster). The fix verifies
  against a dummy hash.
- Codex's review found three problems. All were fixed:
  - Offset overflow on huge statement pages.
  - A 500 on emails over 254 characters.
  - No rate limit on login.

  Idempotency was deferred by design to #9.

### #9 Transfers and Idempotency-Key

- Claude Code wrote the domain, the idempotency filter and the endpoint, while Codex wrote the tests in parallel.
- Claude Code caught that `jsonb` reorders keys, so replays would not be byte-identical. The column became `text`.
- `money-reviewer` found no money bugs but three test gaps that would let real bugs pass:
  - Concurrency tests that only checked totals.
  - A unique-violation path that was almost never reached.
  - No test for a key reused across endpoints.

  All three got tests. The forced race was checked by mutation: removing the `catch` fails it.
- Codex's review found a real race: a duplicate that read the account after the winner committed
  answered 422 instead of replaying. Fix: look the key up after reading the accounts.

### #10 Transactional outbox, RabbitMQ, notifications

- Codex flagged two bugs while writing the tests:
  - A confirmed publish to an exchange with no queue bound yet is dropped, and the row was still marked processed.
  - Two concurrent "mark as read" calls could overwrite `read_at`.
- `money-reviewer` found that the workers' `OperationCanceledException` filter would let a client
  timeout stop the whole API host. It also asked for `mandatory` publishing, backoff, poison-message
  handling and more tests.
- Codex's review found three more problems:
  - The compose file made the API wait for RabbitMQ.
  - The topology was not redeclared after an unroutable publish.
  - A connection could leak.
- CI caught a flaky test that local runs missed. An auto-deleted queue is removed asynchronously,
  and a publish routed to it meanwhile is nacked.

### #11 Next.js PWA web app

- Claude Code wrote spec 04. Codex built the whole frontend: BFF, screens, PWA, tests, Dockerfile, CI job.
- Claude Code's browser check against the full stack showed unstyled pages. The Tailwind loader rule had been dropped from `next.config.ts`. Lint, tests and build all passed with it missing.
- Codex's review (a fresh read-only session) found these problems, all fixed:
  - A password could reach the URL before hydration.
  - The BFF accepted cross-origin mutations.

  The service worker also stopped precaching `/`. The shared auth rate limit was tracked as #12.

## What this shows

- **Two models review each other.** Codex reviewed Claude's code and Claude reviewed Codex's.
  The most serious bugs were found by the model that did not write the code.
- **Specs before code** let tests and implementation be written in parallel by different agents
  without one copying the other's assumptions.
- **Agents verify, a human-in-the-loop step decides.** Every finding was fixed, declined with a
  reason, or turned into an issue, and the decision is on the PR.
- **Local green is not enough.** CI caught a race that local runs missed. A real browser caught
  what lint, tests and build all passed.
