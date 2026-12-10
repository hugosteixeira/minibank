---
name: money-operation
description: Use when adding or changing any MiniBank endpoint or service that changes an account balance (deposit, withdrawal, transfer, fee, reversal). A checklist that keeps balances, ledger, concurrency and idempotency correct.
---

# Money operation checklist

A balance change that skips one of these items is a bug, even if the tests pass.

## Contract

- [ ] Amount is `long amountCents`, validated `> 0` and below the configured maximum.
- [ ] The endpoint requires auth and checks the account belongs to the caller (404, not 403,
      for someone else's account, so account numbers cannot be probed).
- [ ] The endpoint is wrapped by the idempotency filter (`.WithIdempotency()`), so a repeated
      `Idempotency-Key` replays the first response.

## Write path

- [ ] Load the affected accounts with tracking, change them through domain methods
      (`Account.Deposit`, `Account.Withdraw`), never by assigning `Balance`.
- [ ] Each domain method returns the `LedgerEntry` to add; add it to the same `DbContext`.
- [ ] One `SaveChangesAsync` per attempt, so balance, ledger (and outbox, when there is an event)
      commit together.
- [ ] Run the whole attempt inside `MoneyRetry.ExecuteAsync`, which retries on
      `DbUpdateConcurrencyException` with a fresh `DbContext` state, and maps exhaustion to 409.
- [ ] Insufficient funds is a domain error mapped to 422 with a problem-details body.

## Tests (integration, Testcontainers)

- [ ] Happy path: balances and ledger rows are right; `balance == sum(ledger)` for each account.
- [ ] Insufficient funds: 422 and nothing written.
- [ ] Same `Idempotency-Key` twice: one ledger entry, identical responses.
- [ ] Concurrency: N parallel requests on the same account never drive it negative, and the
      total money across accounts is unchanged (for transfers).
- [ ] Someone else's account: 404 and nothing written.
