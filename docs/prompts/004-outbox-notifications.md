# 004: Transactional outbox, RabbitMQ and notifications

## Prompt

**Role:** Claude Code as orchestrator and implementer, with subagents and Codex.
**Context:** Transfers and idempotency are merged (#9). ADR 0003 chose a transactional outbox over
publishing to RabbitMQ inside the request.
**Task:** When a transfer commits, the receiver gets a notification, even if the broker was down at
that moment (issue #4).
**Constraints:** The event row is written in the same `SaveChangesAsync` as the transfer. Publishing
uses publisher confirms and `FOR UPDATE SKIP LOCKED`, so several API instances are safe. The consumer
acks only after its commit and deduplicates by message id (at-least-once delivery). The API keeps
moving money with RabbitMQ down. No floating point when formatting money.
**Done when:** The full path (transfer, outbox, RabbitMQ, consumer, `GET /notifications`) is covered by
an integration test against real containers, duplicates and poison messages are handled, and the
reviews are addressed with CI green.

## What the AI did

- `spec-writer` drafted `docs/specs/03-notifications.md` from the decisions above and settled the
  details left open (poison message acked and logged, pt-BR amount format, 404 code, ordering).
- Claude Code wrote the outbox (`OutboxMessage`, `OutboxProcessor`, `OutboxPublisher`), the RabbitMQ
  connection and confirming publisher, the notification handler, consumer and endpoints,
  `Money.FormatBrl`, the migration, and split the test host into `MiniBankFactory` (workers off) and
  `MessagingFactory` (RabbitMQ container, workers on).
- Codex (`workspace-write`, acting as `test-writer`) wrote the unit and integration tests from the spec.

## Agents, skills and tools

- `spec-writer` (Claude subagent, Sonnet): spec draft.
- Codex CLI (`codex exec --sandbox workspace-write`): tests.
- `money-reviewer` (Claude subagent): review before the PR.
- Codex CLI (`--sandbox read-only`): PR review before merge.
- Testcontainers PostgreSQL and RabbitMQ.

## Human decisions and corrections

- Workers are off in the default test host: otherwise the background publisher would race the
  test that drives `OutboxProcessor` with a fake publisher, and every existing test would pay for
  a RabbitMQ container.
- The publisher stops at the first failure in a batch instead of trying the other 99 rows: when
  the broker is down they would all fail, and stopping keeps the order.
- Codex, while writing the tests, flagged two real bugs: a confirmed publish to an exchange with
  no queue bound yet is dropped (the consumer declared the queue, so an early event could be lost
  and still marked processed), and two concurrent "mark as read" calls could overwrite the first
  `read_at`. Fixes: the connection declares the whole topology before anything is published, and
  `read` is one conditional `UPDATE ... WHERE read_at IS NULL`.
- `money-reviewer` found no lost or duplicated events, and one major issue: the workers filtered
  `OperationCanceledException`, so a client timeout (not a shutdown) could escape a
  `BackgroundService` and stop the whole API. Fixed by filtering on the service's own token. Also
  fixed: `mandatory: true` so an unroutable publish fails instead of being confirmed, backoff
  (doubling to 30 s) while the broker is down, poison database errors (FK, data) are dropped
  instead of requeued forever, an error log when a row keeps failing. New tests: one outbox row per
  committed transfer through the retry and idempotency paths, `long.MinValue`/`MaxValue`
  formatting, and the API serving money with the workers on and RabbitMQ unreachable.
- Manual check with docker compose: RabbitMQ stopped, transfer `201`, no notification; RabbitMQ
  started, the notification arrived about 12 s later (backoff); normal delivery took ~0.4 s.
- Codex's PR review: the compose file made the API wait for a healthy RabbitMQ, which contradicted
  "starts with the broker down" (dependency removed, checked by starting only postgres and api);
  an unroutable publish now makes the connection redeclare the topology before the retry; a
  connection whose setup fails is disposed; requeues pause 1 s; the consumer validates every
  required event field (missing JSON fields deserialize to defaults); the duplicate-delivery test
  waits for a marker message instead of a fixed delay.
- CI caught a flaky test the local runs missed: an exclusive auto-delete observer queue is removed asynchronously when its connection closes, and a publish routed to it meanwhile is nacked by the broker. The test now deletes the queue explicitly. The production publisher already treats a nack as a failure (the row stays pending and is retried).
