# Spec 03: Transactional outbox and transfer notifications

## Status

accepted (drafted by the `spec-writer` agent, reviewed by Claude Code). See ADR 0003.

## Goal

When someone sends me money, I get a notification in the app shortly after, even if the message
broker was down at that moment. No transfer ever depends on the broker, and no event is lost.

## API contract

Money is `amountCents: long`. Errors are problem details. Both endpoints require auth (`401` without a valid token).

**GET /notifications?unreadOnly=false&page=1&pageSize=20**
- `200 { items: [{ id: guid, type: string, title: string, body: string, amountCents: long, createdAt: datetime, readAt: datetime|null }], page: int, pageSize: int, totalCount: int }`, newest first (`created_at` desc, `id` desc), only the caller's notifications. `unreadOnly=true` keeps rows with `readAt == null`; `totalCount` counts the filtered set.
- `400` validation problem if `page < 1` or `pageSize` is outside 1 to 100 (same rule as the statement).

**POST /notifications/{id}/read** (no body)
- `204` marks it read. Already read: `204`, `readAt` keeps its first value.
- `404` `notification_not_found` if the id does not exist or belongs to another user (same answer, no leak).

## Rules

1. **Outbox table** `outbox_messages`: `id` (uuid, also the RabbitMQ message id), `type` (string, e.g. `TransferCompleted`), `payload` (text, JSON), `occurred_at`, `processed_at` (null until published), `attempts` (int), `last_error` (text, nullable). Partial index on `occurred_at` where `processed_at is null`.
2. The transfer endpoint adds one `TransferCompleted` row in the SAME `SaveChangesAsync` as the transfer, ledger entries and idempotency record. Payload: `transferId`, `fromAccountId`, `toAccountId`, `toUserId`, `fromAccountNumber`, `amountCents`, `description`, `occurredAt`. A failed transfer or an idempotent replay writes nothing, so it adds no row.
3. **OutboxPublisher** (`BackgroundService`): every `Outbox:PollInterval` (default 1 s), in one transaction it selects up to 100 rows with `processed_at is null` ordered by `occurred_at` using `FOR UPDATE SKIP LOCKED`. For each it publishes to topic exchange `minibank.events`, routing key = `type`, persistent, message id = row `id`, content type `application/json`, and waits for the publisher confirm; then sets `processed_at`. On failure it increments `attempts`, stores `last_error` and leaves the row for the next poll. `SKIP LOCKED` makes several API instances safe.
4. Delivery is at-least-once: a crash between confirm and commit republishes the row. Consumers deduplicate by message id (rule 7).
5. **NotificationConsumer** (`BackgroundService`, same API process in v1): durable queue `minibank.notifications` bound to `TransferCompleted` on `minibank.events`, prefetch 10, manual ack after the DB commit.
6. Error handling: a malformed message (invalid JSON or missing fields) is logged and acked (poison message dropped). A database error nacks with `requeue=true`.
7. **Table `notifications`**: `id`, `user_id`, `message_id` (unique), `type`, `title`, `body`, `amount_cents`, `created_at`, `read_at` (null). A duplicate delivery hits the unique violation on `message_id` and is acked without a second row.
8. Content: `title` = "Money received"; `body` = "You received R$ X,YY from account NNNNNNNN", plus ": description" when the transfer has one. The amount is formatted pt-BR style (comma for cents, dot for thousands, e.g. `R$ 1.234,56`) from cents with integer math (`/ 100`, `% 100`), never floating point. The notification goes to `toUserId` only; the sender gets none.
9. **Infra**: RabbitMQ connects through `ConnectionStrings:RabbitMq` (amqp URI); compose already runs `rabbitmq:4-management`. With RabbitMQ down, the API starts and serves money endpoints; publisher and consumer retry the connection with backoff and log. `/health` stays `200` (readiness per dependency is out of scope).
10. Settings `Outbox:Enabled` and `Notifications:Enabled` (default `true`) turn the workers off, so tests can run without them.

## Edge cases

- Broker down: the transfer returns `201`, the row stays unprocessed (`attempts` grows), and it is published after the broker returns.
- Crash after confirm, before commit: same message id is published again; the consumer stores one notification.
- Several API instances: each row is published by one instance at a time (`SKIP LOCKED`).
- Order: rows are published by `occurred_at`; strict ordering across instances or retries is not guaranteed and not needed.
- Unread filter with no unread items: `200` with empty `items` and `totalCount` 0. Page beyond the end: empty `items`.
- `POST .../read` with a malformed guid: `404` from routing or `notification_not_found`, never `500`.

## Test plan

- Integration: a successful transfer writes exactly one `TransferCompleted` outbox row, in the same commit as the transfer, with the payload fields above.
- Integration: a failed transfer (insufficient funds, unknown destination) writes no outbox row.
- Integration: an idempotent replay of a transfer writes no second outbox row.
- Integration (Testcontainers RabbitMQ): the publisher publishes the row and sets `processed_at` after the confirm; the message has the row id as message id, persistent, routing key `TransferCompleted`.
- Integration: full path, transfer then `GET /notifications` as the receiver shows the notification within a timeout (poll, no fixed sleep); title, body and `amountCents` are correct.
- Integration: the sender's `GET /notifications` stays empty.
- Integration: the same message id delivered twice stores one notification.
- Integration: a malformed message is acked and stores nothing.
- Integration: `unreadOnly`, paging, ordering newest first and `400` on bad paging.
- Integration: `POST /notifications/{id}/read` gives `204`, sets `readAt`; a second call keeps the first `readAt`.
- Integration: user A gets `404` marking user B's notification and does not see it in the list.
- Integration: broker down, transfer still `201` and the row stays unprocessed with `attempts > 0`. Done at unit level with a fake publisher that fails then succeeds (stopping and restarting a container is too slow); the real broker path is covered by the Testcontainers tests above.
- Unit: amount formatting from cents (`0`, `5`, `100`, `123456`, `100000000`) gives the expected pt-BR text.

## Out of scope

Email or push delivery, notification preferences, outbox cleanup or retention, dead-letter exchange, a separate worker process, readiness per dependency, mark-all-read, notifying the sender, other event types.

## Open questions

None. Backoff for broker reconnection is an implementation detail (suggested: start 1 s, double, cap 30 s).
