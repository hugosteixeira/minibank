# 002: Auth, accounts, deposit, withdraw and statement

Issue: #2 · Spec: [`docs/specs/01-accounts.md`](../specs/01-accounts.md)

## Prompt

**Role:** Senior .NET backend engineer leading a small team of AI agents.

**Context:** The foundation (domain, PostgreSQL, CI) is merged. Customers cannot do anything yet.
ADR 0001 (cents and ledger) and ADR 0002 (optimistic concurrency) apply.

**Task:**
1. Have the `spec-writer` agent draft spec 01 from issue #2, with these decisions fixed: JWT
   bearer (60 min, HS256, key from configuration), ASP.NET Core Identity's password hasher, one
   account per user addressed as "me", deposits and withdrawals in cents, a paginated statement.
   Review the draft and settle its open questions.
2. In parallel: the `test-writer` agent writes the integration tests from the spec's test plan,
   while the implementer writes the endpoints. Neither touches the other's files.
3. Run the tests, fix what they find, and have the `money-reviewer` agent check the diff.
4. Open the pull request; Codex reviews it before merge.

**Constraints:** money changes only through `Account.Credit/Debit`, saved in one
`SaveChangesAsync` with the ledger entry, inside the concurrency retry; login must not reveal
whether an email exists; no signing key in the repository except clearly local-only values in
`docker-compose.yml` and the tests.

**Done when:** every bullet of the spec's test plan has a passing integration test, the
concurrency tests pass repeatedly, and CI is green.

## What the AI did

- `spec-writer` (Claude Sonnet subagent) drafted spec 01 and listed three open questions
  (response of `POST /accounts`, enum serialization, invalid paging); Claude Code accepted its
  assumptions and marked the spec accepted.
- `test-writer` (Claude Sonnet subagent) wrote 52 integration tests and the `ApiClient` helpers,
  including races: 10 parallel registrations of one email, 10 parallel account openings,
  20 parallel deposits, 30 parallel withdrawals and 40 mixed operations.
- Claude Code implemented auth, accounts, deposit, withdraw, statement and `MoneyRetry`.
- The first test run found two problems:
  - a real one: with 20 parallel deposits on one account, 4 requests ran out of the 5 retry
    attempts and got 409. The retry was raised to 10 attempts with capped exponential backoff and
    full jitter, ADR 0002 was updated, and the suite passed 5 times in a row;
  - a test bug: comparing raw 401 bodies failed because each body has its own `traceId`.
- `money-reviewer` (Claude subagent) found no critical money bug and raised three minor points,
  all fixed: the spec still said "5 retries"; no test forced the retry to give up (added
  `MoneyRetryTests`, which bumps `xmin` on every attempt and asserts nothing was written); and
  login answered faster for an unknown email than for a wrong password, which leaks which emails
  exist (now it always runs the password hash check against a dummy hash).
- The CI-equivalent build (`-warnaserror`) caught a high-severity advisory in a transitive package
  (`Microsoft.Bcl.Cryptography` 10.0.2 via `JwtBearer`), now pinned to a patched version, and a
  redundant package reference. `dotnet ef` then broke because the API now requires a JWT key at
  startup; a design-time `DbContext` factory fixed it.
- A smoke test of the compose stack found that host port 5432 was taken by a local PostgreSQL;
  the published port moved to 5433.
- Codex (read-only) reviewed the pull request and asked for changes. Fixed: statement offset
  overflow on huge pages, 500 on emails over 254 characters, no rate limit on login, JWT tests
  that varied more than one thing at a time. Deferred by design: idempotent replay (the next PR,
  #3). Accepted: the fixed JWT key in the local-only compose file.

## Agents, skills and tools

| Agent | Role in this step |
|---|---|
| Claude Code (Claude Opus 5.5) | Orchestration, implementation, fixes, verification |
| `spec-writer` subagent (Claude Sonnet) | Spec 01 draft |
| `test-writer` subagent (Claude Sonnet) | Integration tests, written in parallel with the code |
| `money-reviewer` subagent (Claude Opus) | Money-safety review of the diff |
| Codex (`codex exec`, read-only) | Pull request review before merge |

Skills followed: `new-feature`, `money-operation`.

## Human decisions and corrections

- Asked for several agents to be used and recorded, with Codex among them.
- Process lesson (from PR #7): the merge happened while CI on the last commit was still running.
  Both runs turned out green, but from now on `gh pr checks` must show every check passed on the
  head commit before merging.
