# MiniBank

[![CI](https://github.com/hugosteixeira/minibank/actions/workflows/ci.yml/badge.svg)](https://github.com/hugosteixeira/minibank/actions/workflows/ci.yml)

**English** · [Português](README.pt-BR.md)

A small digital bank: an ASP.NET Core 10 API that moves money correctly under concurrency, retries
and broker outages, plus an installable Next.js web app. It was built in public with AI agents,
one spec and one reviewed pull request at a time. The [prompt log](docs/prompts) and the
[AI workflow](docs/ai-workflow.md) record what each agent did and what was corrected.

## The problem

The bugs that matter in a bank are the ones interviews ask about:

| Problem | What goes wrong | How MiniBank handles it |
|---|---|---|
| **Concurrency** | Two withdrawals read the same balance and both succeed | Optimistic concurrency on PostgreSQL `xmin`, retried with jittered backoff ([ADR 0002](docs/adr/0002-optimistic-concurrency.md)); a check constraint keeps balances non-negative |
| **Retries** | A client times out, retries, and pays twice | Optional `Idempotency-Key` on deposits, withdrawals and transfers. A successful response is stored **in the same transaction** as the money change; the same key with the same request replays its status and byte-identical body, and failures store nothing, so they can be retried ([spec 02](docs/specs/02-transfers.md)) |
| **Lost events** | The transfer commits but the broker is down, so the notification is lost | Transactional outbox, publisher confirms, at-least-once delivery, consumer deduplicates by message id ([ADR 0003](docs/adr/0003-transactional-outbox.md)) |
| **Money as float** | `0.1 + 0.2` | Integer cents: `long` in the API; the web app parses input to integer cents with string operations, never floats. Every balance change has a ledger entry, and `balance == sum(ledger)` is tested ([ADR 0001](docs/adr/0001-money-as-cents-and-ledger.md)) |

## Architecture

```mermaid
flowchart LR
  B[Browser / installed PWA] -->|cookie session| W[Next.js BFF :3000]
  W -->|Bearer JWT, Idempotency-Key| A[ASP.NET Core API :8080]
  A -->|one transaction: accounts, ledger, transfer,<br/>idempotency record, outbox row| P[(PostgreSQL)]
  O[Outbox publisher] -->|SKIP LOCKED batches| P
  O -->|publisher confirms| R[[RabbitMQ<br/>minibank.events]]
  R --> C[Notification consumer]
  C -->|dedupe by message id, ack after commit| P
```

- **API** (`backend/`): Minimal APIs, EF Core 10 + Npgsql, JWT auth, ProblemDetails with
  business error `code`s, OpenAPI with Scalar at `/docs`, rate-limited `/auth` (login and registration).
- **Messaging**: the outbox publisher and the notification consumer are `BackgroundService`s in the
  API process. The API starts and moves money with RabbitMQ down.
- **Web** (`frontend/`): Next.js 16 App Router as a backend for frontend. The JWT stays in an
  `httpOnly` cookie and never reaches JavaScript. The app is mobile-first and installable as a PWA.

## Stack

C# / .NET 10 · ASP.NET Core · EF Core · PostgreSQL 17 · RabbitMQ 4 · xUnit · Testcontainers ·
Next.js 16 · TypeScript · Tailwind v4 · Docker Compose · GitHub Actions

## Run it

Requirements: Docker.

```bash
docker compose up --build
```

- Web app: http://localhost:3000. Sign up two users and open an account for each. Deposit as the
  first, transfer to the second user's account number, then sign in as the second to see the
  notification.
- API docs (Scalar): http://localhost:8080/docs
- RabbitMQ management: http://localhost:15672 (guest / guest)

The compose file uses a JWT signing key named `local-development-only…`. Any real deployment must
set `Jwt__SigningKey` (32+ characters); the API refuses to start without one.

## Tests

Requirements: .NET 10 SDK, Node.js 24 with npm, and Docker for the integration tests.

```bash
dotnet test backend/MiniBank.slnx           # needs Docker: Testcontainers starts PostgreSQL and RabbitMQ
cd frontend && npm ci && npm test && npm run lint && npm run build
```

- 42 unit and 108 integration tests against a real PostgreSQL container (the messaging tests also
  start RabbitMQ), plus 4 web unit tests in 2 files.
- The tests cover concurrent transfers in both directions with money conserved, 20 parallel
  duplicates with one idempotency key moving money once, and the race on the key's primary key
  forced deterministically (checked by mutation).
- They also cover the full transfer → outbox → RabbitMQ → consumer → `GET /notifications` path,
  and the API serving money with the broker unreachable.

CI runs on every pull request:

- Release build with warnings as errors, plus a migration drift check.
- All tests.
- Web lint, tests and build.
- Docker image builds.

## How it was built

Features followed this standard loop (the web app, #11, was the exception: Claude wrote the spec and
Codex wrote both the code and its tests). It is written down in [CLAUDE.md](CLAUDE.md),
[AGENTS.md](AGENTS.md) and the `new-feature` skill:

1. **Issue → spec.** A `spec-writer` subagent drafts `docs/specs/NN-*.md`; Claude Code settles the open questions.
2. **Implementation and tests in parallel.** Claude Code writes the money path while Codex writes the tests from the spec, or the reverse (Codex built the web app).
3. **`money-reviewer`.** A Claude subagent hunts for ways to create, lose or double-move money.
4. **Codex review.** A read-only Codex review runs before merge. Its findings are posted on the PR and fixed or answered.
5. **Green CI** on the head commit, then a squash merge.

Reviews found real bugs:

- A duplicate request answered 422 instead of replaying (#9).
- A client timeout could stop the whole API host (#10).
- An event published before its queue existed was silently dropped (#10).
- A login form leaked the password into the URL before hydration (#11).

The browser check caught missing Tailwind output that lint, tests and build all passed. Details per
PR: [docs/ai-workflow.md](docs/ai-workflow.md).

| Step | PR |
|---|---|
| Foundation: domain, database, compose, CI | [#7](https://github.com/hugosteixeira/minibank/pull/7) |
| Auth, accounts, deposit, withdraw, statement | [#8](https://github.com/hugosteixeira/minibank/pull/8) |
| Transfers and Idempotency-Key | [#9](https://github.com/hugosteixeira/minibank/pull/9) |
| Transactional outbox, RabbitMQ, notifications | [#10](https://github.com/hugosteixeira/minibank/pull/10) |
| Next.js PWA web app | [#11](https://github.com/hugosteixeira/minibank/pull/11) |

## Known limits

- Rate limiting on `/auth` is per connection IP. Behind the web app every user shares one quota
  ([#12](https://github.com/hugosteixeira/minibank/issues/12)).
- No refresh tokens: the session lasts 60 minutes.
- No outbox or idempotency-key retention job.
- No dead-letter exchange: a message that never publishes blocks the ones after it, and the API logs an error.

## License

[MIT](LICENSE)
