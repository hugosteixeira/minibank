# Spec 01: Auth, accounts, deposit, withdraw, statement

## Status

accepted (drafted by the `spec-writer` agent, reviewed by Claude Code)

## Goal

A person registers, signs in, opens their account, deposits and withdraws money, and reads
their balance and a paginated statement. Nobody can see or move another person's money.

## API contract

Money is `amountCents: long`. Errors are problem details (`code` extension for business errors).
All endpoints except `/auth/*` require `Authorization: Bearer <accessToken>`; without a valid
token they answer `401`.

**POST /auth/register** `{ email: string, name: string, password: string }`
- `201 {userId: guid}`. `400` invalid body (blank or malformed email, blank name, password under 8 chars). `409` email already registered.

**POST /auth/login** `{ email: string, password: string }`
- `200 {accessToken: string, expiresAt: datetime}`. `401` unknown email or wrong password (same generic message).

**POST /accounts** (no body)
- `201 {id, number, balanceCents, ownerName}`. `409` the caller already has an account.

**GET /accounts/me**
- `200 {id: guid, number: string, balanceCents: long, ownerName: string}`. `404` the caller has no account.

**POST /accounts/me/deposits** and **POST /accounts/me/withdrawals** `{ amountCents: long }`
- Optional header `Idempotency-Key` (accepted here, behaviour defined in spec 02).
- `200 {balanceCents: long, entry: {id, type, amountCents, balanceAfterCents, description, createdAt}}`.
- `404` no account. `422` `invalid_amount` (outside 1..`Money.MaxAmountCents`). `422` `insufficient_funds` (withdrawal only).
- `409` `concurrency_conflict` after the retries of ADR 0002 are exhausted.

**GET /accounts/me/statement?page=1&pageSize=20**
- `200 {items: [{id, type, amountCents, balanceAfterCents, description, createdAt}], page, pageSize, totalCount}`, newest first. `pageSize` max 100.
- `400` page < 1, or pageSize < 1 or > 100. `404` no account.

## Rules

1. JWT bearer, HS256, 60 minutes. The signing key comes from configuration, never from source.
2. Passwords are hashed with ASP.NET Core Identity's `PasswordHasher`. Minimum 8 characters. The hash never leaves the API.
3. Email is trimmed and lowercased (as `User.Create` does) and unique.
4. Login failure never reveals whether the email exists.
5. One account per user. The number is a random 8-digit string, unique; regenerate on collision.
6. Endpoints act only on the caller's account (user id from the token). No account id is taken from the client, so there is no way to address another user's account.
7. Deposit and withdrawal call `Account.Deposit` / `Account.Withdraw` and save the balance and the ledger entry in one transaction (ADR 0001). Amount and funds checks live in the domain.
8. Concurrent writes use `xmin` with the bounded retry of ADR 0002, then `409`.
9. Statement orders by `createdAt` descending, ties broken by `id`, and reflects entries written by any operation.

## Edge cases

- Concurrency: 20 parallel deposits of 100 leave the balance at exactly the sum; parallel withdrawals never push the balance below zero.
- Registering the same email twice at once: the unique index decides; the loser gets `409`.
- Opening an account twice at once: the unique index on `user_id` decides; the loser gets `409`.
- Amount boundaries: 0, negative and `MaxAmountCents + 1` give `422`; 1 and `MaxAmountCents` are accepted. Withdrawing exactly the balance is allowed (balance 0).
- Expired or malformed token gives `401`. Statement of an account with no entries returns an empty `items` and `totalCount` 0. A page past the end returns empty `items`.

## Test plan

- Unit: `Account.Deposit` / `Withdraw` update balance and return the signed entry with `BalanceAfterCents`.
- Unit: amount validation (0, negative, max, max + 1) and insufficient funds.
- Integration: register then login returns a token that opens `/accounts/me`.
- Integration: duplicate email gives 409; wrong password and unknown email both give 401 with the same body.
- Integration: password shorter than 8 gives 400.
- Integration: protected endpoints give 401 without a token.
- Integration: open account gives 201 with an 8-digit number; second open gives 409; `GET /accounts/me` gives 404 before opening.
- Integration: deposit then withdraw; balance equals the sum of ledger entries.
- Integration: withdrawal above balance gives 422 `insufficient_funds` and writes no entry.
- Integration: concurrent withdrawals never leave a negative balance and the ledger sum equals the balance.
- Integration: statement pagination, ordering newest first, `pageSize` over 100 gives 400.
- Integration: user B never sees user A's balance or entries (each only gets their own).

## Out of scope

Transfers and idempotent replay (spec 02), notifications (spec 03), web UI (spec 04), refresh
tokens, password reset, email verification, closing an account, multiple accounts per user.

## Decisions on the draft's open questions

- `POST /accounts` returns the same shape as `GET /accounts/me`.
- `entry.type` is serialized as the enum name (`Deposit`, `Withdrawal`, `TransferIn`, `TransferOut`).
- An invalid `page` or `pageSize` returns `400`; values are never clamped silently.
