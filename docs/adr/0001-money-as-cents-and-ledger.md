# ADR 0001: Money as integer cents, balance backed by a ledger

Status: accepted

## Context

Binary floating point cannot represent most decimal amounts (0.1 + 0.2 != 0.3). A balance stored
alone gives no way to audit how it got there.

## Decision

- Store and transmit amounts as `long` cents (`amountCents`). Formatting to "R$ 12,34" is a UI concern.
- Keep `Account.Balance` (denormalized, for fast reads) **and** an append-only `LedgerEntry` table.
  Every balance change inserts a ledger entry with the signed amount and the balance after it,
  in the same database transaction.

## Consequences

- The invariant `balance == sum(ledger)` is checkable in tests and in production.
- The API contract is unambiguous (no decimal separators, no locale issues).
- `long` cents caps a balance at about 92 quadrillion reais, which is enough.
