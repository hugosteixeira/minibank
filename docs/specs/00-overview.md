# Spec 00: MiniBank overview

Status: accepted

## Goal

A small digital bank that is safe under the failures interviewers ask about: concurrent requests,
retried requests, crashes between "save" and "publish", and rounding.

## Users can

1. Register and sign in (JWT).
2. Open a checking account (one per user in v1) and see its balance.
3. Deposit and withdraw.
4. Transfer to another account by account number.
5. See a paginated statement.
6. Get notified when they receive a transfer.

## Hard problems and the chosen solution

| Problem | Solution | Spec / ADR |
|---|---|---|
| Two transfers hit the same account at the same time | Optimistic concurrency on `xmin` + bounded retry | ADR 0002 |
| A client retries a request after a timeout | `Idempotency-Key` header; replay the stored response | spec 02 |
| Balance drifts from history | Ledger of signed entries written in the same transaction as the balance | ADR 0001 |
| Event lost if the broker is down after commit | Transactional outbox, published by a background worker | ADR 0003 |
| Floating point money | `long` cents end to end; the API takes and returns cents | ADR 0001 |

## Out of scope (v1)

Pix, cards, KYC, multiple currencies, multiple accounts per user, refresh tokens, paid hosting.

## Delivery plan (one issue and one PR each)

1. Foundation: solution, domain model, database, docker-compose, CI.
2. Auth, accounts, deposit, withdraw, statement (spec 01).
3. Transfers with concurrency control and idempotency (spec 02).
4. Outbox, RabbitMQ and notifications (spec 03).
5. Web app, Next.js PWA (spec 04).
6. Documentation: README (PT/EN) and the AI workflow write-up.
