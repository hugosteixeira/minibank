# Spec 02: Transfers and idempotency

## Status

accepted (drafted by the `spec-writer` agent, reviewed by Claude Code)

## Goal

A signed-in person sends money to another account by its number, and can safely retry any
money-moving request (deposit, withdrawal, transfer) after a timeout without moving money twice.

## API contract

Money is `amountCents: long`. Errors are problem details (`code` extension for business errors).
Auth as in spec 01 (`401` without a valid token).

**POST /accounts/me/transfers** `{ toAccountNumber: string, amountCents: long, description?: string }`
- `201 {transferId: guid, balanceCents: long, entry}`. `entry` is the caller's `TransferOut` ledger entry (same shape as spec 01, `amountCents` negative); `balanceCents` is the sender's balance after.
- `400` blank `toAccountNumber` or `description` longer than 140 chars.
- `404` `account_not_found` (caller has no account). `404` `destination_not_found` (no account has that number).
- `422` `same_account` (destination is the caller's own). `422` `invalid_amount`. `422` `insufficient_funds`.
- `409` `concurrency_conflict` after the retries of ADR 0002.

**Idempotency** applies to deposits, withdrawals and transfers through an endpoint filter `.WithIdempotency()`.
- Header `Idempotency-Key`, optional, 1 to 100 visible ASCII characters (`0x21`-`0x7E`). Malformed gives `400`. Without it the request is not idempotent.
- Replay of a stored request: the stored status code and body, plus header `Idempotent-Replayed: true`.
- Same key, different request: `422` `idempotency_key_reused`.

## Rules

1. A transfer changes both accounts in one `SaveChangesAsync` inside `MoneyRetry`: `Debit(TransferOut)` on the sender, `Credit(TransferIn)` on the receiver, both entries carry the same `TransferId`, and a `transfers` row (`id`, `from_account_id`, `to_account_id`, `amount_cents`, `description`, `created_at`) is inserted. `xmin` protects both account rows; no lock ordering is needed.
2. The sender is always the caller's account (from the token). The receiver is found by `toAccountNumber`. Amount and funds checks stay in the domain; `same_account` is checked before any change.
3. Table `idempotency_records`: PK (`user_id`, `key`), `request_hash` (SHA-256 of method + route pattern + the bound request re-serialized as canonical JSON), `status_code`, `response_body` (text, so a replay is byte-identical), `created_at`. Keys are scoped per user.
4. Before the handler runs, if a record exists for (user, key): same hash replays the stored response without touching money; different hash gives `422 idempotency_key_reused`.
5. The record is written in the same `SaveChangesAsync` as the money change. The response is fully known before saving because ids and timestamps are generated in code. So money never moves without the key being stored.
6. If the save fails with a unique violation on the idempotency PK (a concurrent duplicate committed first), discard the attempt (`ChangeTracker.Clear`) and replay the winner's stored response.
7. Failed requests (4xx, 409, 5xx) store nothing, so the client can retry with the same key. That is safe because they wrote nothing.
8. Total money across all accounts is unchanged by any set of transfers; no balance is ever negative; `balance == sum(ledger)` still holds for both accounts.

## Edge cases

- Concurrency: transfers in both directions between two accounts, and many senders into one receiver, conflict on `xmin` and retry; none may lose or create money.
- Ten parallel requests with the same key: exactly one ledger change, all ten get identical status and body (nine carry `Idempotent-Replayed: true`).
- Same key by two users: independent keys, independent records.
- Same key and same body after a `422` or `409`: runs again (nothing was stored).
- Boundaries: amount 0, negative and `MaxAmountCents + 1` give `422`; transferring the whole balance is allowed; `description` of exactly 140 chars is accepted, 141 gives `400`.
- The key is compared as an exact string. The hash covers the bound request, so whitespace or property order in the JSON does not matter.

## Test plan

- Unit: `Debit(TransferOut)` plus `Credit(TransferIn)` with a shared `TransferId` keeps total money constant.
- Integration: transfer happy path: 201, both balances and both ledger entries correct, same `TransferId`, `transfers` row present.
- Integration: unknown destination gives 404 `destination_not_found`; own number gives 422 `same_account`; caller without account gives 404 `account_not_found`; nothing written in each case.
- Integration: amount 0 / max + 1 give 422 `invalid_amount`; above balance gives 422 `insufficient_funds` and writes nothing; description 141 chars gives 400.
- Integration: concurrent transfers in both directions between two accounts: total money constant, no negative balance, `balance == sum(ledger)` on both.
- Integration: concurrent transfers from many senders into one receiver keep total money constant.
- Integration: 10 parallel requests with the same key (transfer and deposit): exactly one ledger change, identical responses.
- Integration: replay after success returns the stored status and body with `Idempotent-Replayed: true` and moves no money.
- Integration: same key with a different body gives 422 `idempotency_key_reused`.
- Integration: the same key used by two different users is independent.
- Integration: a failed request (insufficient funds) with a key stores nothing; the same key succeeds after a deposit.
- Integration: key with a space, non-ASCII, empty or over 100 chars gives 400; a request without a key is not deduplicated.
- Integration: the idempotency record and the money change commit together (no record for a failed save).

## Out of scope

Expiry and cleanup of `idempotency_keys` (rows live forever in v1; a TTL job is a later issue),
notifications and the outbox (spec 03), scheduled or recurring transfers, transfer limits beyond
`MaxAmountCents`, fees, reversing a transfer, a transfers list endpoint (the statement already shows the entries).

## Decisions on the draft's open questions

- Ledger descriptions name the counterpart: `Transfer to 12345678` on the sender and
  `Transfer from 87654321` on the receiver, followed by `: <description>` when one is given.
  To fit the 140-char column, the request `description` is limited to **100** characters
  (101 gives `400`; this replaces the 140/141 boundary above).
- `description` is trimmed; blank counts as absent.
- `toAccountNumber` is not format-checked: blank gives `400`, any other unknown value gives `404`.
- No "in progress" state: a concurrent duplicate either replays the winner's stored response or
  runs again after the winner failed. **Each retry attempt re-reads the idempotency record
  first**, because a duplicate usually loses on the account's `xmin` (409 path, retried) before it
  reaches the idempotency primary key.
- The hash covers the request as sent, before trimming: a retry that changes only whitespace inside a value (`"x "` vs `"x"`) gets `422`. Accepted: a client retrying sends the same request.
