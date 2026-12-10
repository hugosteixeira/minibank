# MiniBank: instructions for AI coding agents

This file is read by Claude Code. Other agents (Codex, Copilot, Cursor) read the same rules from
`AGENTS.md`. Humans: see `README.md` and `docs/ai-workflow.md`.

## What this is

A digital bank API (ASP.NET Core 10 + EF Core + PostgreSQL + RabbitMQ) and an installable web app
(Next.js PWA). It is a portfolio project: correctness under concurrency matters more than features.

## Layout

- `backend/src/MiniBank.Domain`: entities and business rules. No EF, no ASP.NET, no I/O.
- `backend/src/MiniBank.Api`: HTTP endpoints, auth, EF Core (`Data/`), messaging (`Messaging/`).
- `backend/tests/MiniBank.UnitTests`: pure domain tests.
- `backend/tests/MiniBank.IntegrationTests`: real PostgreSQL and RabbitMQ through Testcontainers.
- `frontend/`: Next.js app (App Router, TypeScript), installable as a PWA.
- `docs/specs/`: one spec per feature, written and reviewed **before** the code.
- `docs/adr/`: architecture decisions.
- `.claude/skills/`: repeatable procedures (new feature, money operation, EF migration).
- `.claude/agents/`: specialised subagents (spec writer, test writer, money reviewer).
- `docs/prompts/`: prompt log, one synthetic prompt per step (see its README).

## Money rules (never break these)

- Amounts are `long` cents. Never `double`/`float`. Never `decimal` in the database.
- A balance changes only together with a `LedgerEntry` row, in the same transaction.
- `Account.Balance` must equal the sum of its ledger entries. Tests check this.
- A balance never goes below zero.
- Concurrent writes to an account are protected by optimistic concurrency (PostgreSQL `xmin`).
- Every money-moving `POST` accepts an `Idempotency-Key` header.

## Workflow

1. Every change starts from a GitHub issue. Features get a spec in `docs/specs/` first
   (`spec-writer` agent, `new-feature` skill).
2. One branch and one pull request per issue: `feat/<n>-short-name`, `fix/<n>-...`, `docs/...`.
3. Write or update tests in the same PR (`test-writer` agent). New money logic needs an
   integration test (`money-operation` skill).
4. Before opening the PR, run the `money-reviewer` agent on the diff when it touches money.
5. CI must be green on the head commit (`gh pr checks <n>` shows every check passed, none
   pending) before merging. Before merge, Codex reviews the PR diff; its findings are posted on the PR
   and addressed in a follow-up commit or answered.
6. Every PR adds or updates its step in `docs/prompts/`: a synthetic, well-structured prompt
   (role, context, task, constraints, done when) that describes the work, plus what the AI did
   and what humans decided. Rewrite the request; never paste chat messages verbatim.
7. Squash merge. The PR description says what changed, how it was tested, and what the AI did.

## Commands

```bash
dotnet test backend/MiniBank.slnx          # needs Docker for integration tests
docker compose up --build                   # API on :8080, web on :3000
cd frontend && npm run lint && npm run build
```

## Don'ts

- Don't commit secrets. Local secrets come from `docker-compose.yml` defaults or user secrets.
- Don't add a package to save a few lines.
- Don't catch exceptions just to log them; let the problem-details handler answer.
