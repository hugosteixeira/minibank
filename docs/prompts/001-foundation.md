# 001: Foundation (solution, domain, database, docker-compose, CI)

Issue: #1

## Prompt

**Role:** Senior .NET backend engineer.

**Context:** MiniBank has an approved overview spec and ADRs (`docs/specs/00-overview.md`,
`docs/adr/`). No code exists yet. Later PRs add auth, transfers, messaging and a web app.

**Task:** Create the backend skeleton that every later feature builds on:
1. A .NET 10 solution with `MiniBank.Domain`, `MiniBank.Api`, `MiniBank.UnitTests` and
   `MiniBank.IntegrationTests`.
2. Domain model for users, accounts and ledger entries, enforcing ADR 0001 in code: amounts in
   `long` cents, balance changes only through `Credit`/`Debit`, each returning a ledger entry.
3. EF Core on PostgreSQL with snake_case names, the first migration, a database check constraint
   against negative balances, and `xmin` as the concurrency token (ADR 0002).
4. Problem-details error handling (business rule: 422, concurrency conflict: 409), OpenAPI docs
   and a health check.
5. `docker compose up` running PostgreSQL, RabbitMQ and the API.
6. GitHub Actions: build with warnings as errors, check that migrations match the model, run all
   tests, build the images.

**Constraints:** no endpoints that move money yet; pinned package versions; no secrets beyond
local-only compose defaults; integration tests must use a real PostgreSQL (Testcontainers),
not an in-memory provider.

**Done when:** unit and integration tests pass locally and in CI, and the compose stack answers
`/health` and `/docs`.

## What the AI did

- Claude Code scaffolded the solution, wrote the domain, `DbContext`, migration, error handler,
  Dockerfile, compose file and CI workflow.
- Claude Code wrote the integration tests that prove the database rules: migrations apply cleanly,
  the check constraint rejects a negative balance written directly, and a stale update raises
  `DbUpdateConcurrencyException` through `xmin`.
- Codex, acting as the `test-writer` agent (`.claude/agents/test-writer.md`), wrote the 23 domain
  unit tests in parallel, limited to `backend/tests/MiniBank.UnitTests`.
- Claude Code reviewed Codex's tests, ran the full suite in Release with warnings as errors, and
  ran the compose stack to check `/health` and `/docs`.

## Agents, skills and tools

| Agent | Role in this step |
|---|---|
| Claude Code (Claude Opus 5.5) | Implementation, integration tests, verification |
| Codex (`codex exec`, workspace-write sandbox) | Domain unit tests, following the `test-writer` agent |
| Codex (`codex exec`, read-only sandbox) | Pull request review before merge |

Skills followed: `ef-migration` (migration created and checked with `has-pending-model-changes`).

## Human decisions and corrections

- Asked for this prompt log, written as structured prompts instead of copied chat messages.
- Asked for Codex to be used alongside Claude Code, and for the use of several agents to be recorded.
