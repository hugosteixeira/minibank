# ADR 0002: Optimistic concurrency with PostgreSQL xmin

Status: accepted

## Context

Two requests can read the same balance, both pass the "enough funds" check and both debit,
leaving a negative balance (lost update).

## Options

1. `SELECT ... FOR UPDATE` (pessimistic lock): simple, but needs raw SQL and a consistent lock
   order to avoid deadlocks in transfers.
2. `SERIALIZABLE` isolation: correct, but every conflict surfaces as a generic serialization error.
3. Optimistic concurrency: EF Core compares a row version on `UPDATE`; on conflict it throws
   `DbUpdateConcurrencyException`, and we retry the whole operation a few times.

## Decision

Option 3, using PostgreSQL's system column `xmin` as the concurrency token (no extra column).
Money operations run inside a retry loop (up to 10 attempts, exponential backoff with full
jitter capped at 200 ms). The first version used 5 attempts with a linear backoff; the integration
test with 20 parallel deposits on one account got 409 on 4 of them, so the limit was raised. If every attempt
conflicts, the API answers `409 Conflict` and the client may retry with the same idempotency key.

## Consequences

- No deadlocks and no raw SQL.
- Under heavy contention on one account, some requests return 409 instead of waiting.
- An integration test fires concurrent transfers and checks that no balance goes negative and the
  total money in the system is unchanged.
