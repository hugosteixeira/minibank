# 003: Transfers and Idempotency-Key

## Prompt

**Role:** Claude Code as orchestrator and implementer of the money path, with subagents and Codex.
**Context:** Accounts, deposits, withdrawals and the statement are merged (#8). Codex's review of #8
flagged that a client retrying a deposit after a lost response could move money twice. ADR 0002
(optimistic concurrency with `xmin` and `MoneyRetry`) is in place.
**Task:** Let a customer send money to another account by number, and make every money-moving POST
safe to retry with an `Idempotency-Key` header (issue #3).
**Constraints:** Spec first. Both accounts, both ledger entries, the transfer row and the
idempotency record commit in one `SaveChangesAsync`. No locks, no "in progress" state. Keys are
scoped per user. Failed requests store nothing. Money stays in `long` cents.
**Done when:** Concurrent transfers keep total money constant, parallel duplicates with one key
move money once and get identical responses, the money-reviewer and Codex reviews are addressed
and CI is green.

## What the AI did

- `spec-writer` drafted `docs/specs/02-transfers.md` from the decisions above and listed four
  open questions. Claude Code answered them in the spec (counterpart number in the ledger
  description, description limited to 100 chars, no number-format check, re-read the key on every
  retry attempt) and switched the request hash from raw body to canonical JSON of the bound request.
- Claude Code wrote `Transfer.Execute` in the domain (debit first so a failed rule changes nothing),
  the `IdempotencyFilter` / `IdempotencyContext` pair, the `/accounts/me/transfers` endpoint, the
  `transfers` and `idempotency_records` tables and their migration.
- Codex (`workspace-write`, acting as `test-writer`) wrote the unit and integration tests from the
  spec in parallel, without touching `backend/src`.

## Agents, skills and tools

- `spec-writer` (Claude subagent, Sonnet): spec draft.
- Codex CLI (`codex exec --sandbox workspace-write`): tests, in parallel with the implementation.
- `money-reviewer` (Claude subagent): review of the money path before the PR.
- Codex CLI (`--sandbox read-only`): PR review before merge.
- Skills: `money-operation`, `ef-migration`, `new-feature`.

## Human decisions and corrections

- Idempotency was deferred from #8 to this PR on purpose, so the replay could be written in the
  same transaction as the money change instead of being bolted on.
- The first Codex run failed: Windows PowerShell 5.1 split the prompt at its inner double quotes.
  Fixed by passing the prompt on stdin (`Get-Content prompt.txt -Raw | codex exec ... -`).
- Claude Code caught that a `jsonb` column reorders keys, so a replay would not be byte-identical;
  `response_body` became `text` and the migration was regenerated.
- Codex's tests expected `400` for an empty key, but `HttpClient` drops a header with an empty
  value, so the server never sees it. The case was removed with a comment instead of bending the API.
- `money-reviewer` found no way to create, lose or double-move money, and three test gaps that
  would let real bugs pass: concurrent tests only checked totals (a transfer that commits but
  answers 409 still conserves money), the unique-violation replay path was almost never reached,
  and a key reused on another endpoint with the same body was untested. All three got tests; the
  forced unique-violation test was checked by mutation (removing the `catch` makes it fail).
  Minor fixes: hash the route pattern instead of the raw path, compare replays byte for byte,
  align the table name in the spec. Accepted and documented: the hash is taken before trimming.
- Codex's PR review found a real race the tests had missed: a duplicate that checked the key
  before the winner committed, then read the account after it, saw the drained balance and
  answered `422` instead of replaying. Fix: look the key up **after** reading the accounts, so a
  winner committed before that read is always visible (and one committed after it makes the
  duplicate fail on `xmin` and retry). The new parallel full-balance test did not reproduce the
  race by timing; the fix rests on the read order, which is written down in the code.
