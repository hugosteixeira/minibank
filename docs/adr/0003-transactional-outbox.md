# ADR 0003: Transactional outbox for domain events

Status: accepted

## Context

After a transfer commits, the receiver must be notified through RabbitMQ. Publishing inside the
request is unsafe: the broker can be down (event lost after commit), or the publish can succeed
and the commit fail (event for something that never happened).

## Decision

Write the event to an `outbox_messages` table in the same transaction as the transfer.
A background service reads unprocessed rows in order, publishes them to the `minibank.events`
topic exchange with publisher confirms, and marks them processed. Consumers must be idempotent,
because a crash between publish and mark means the message is delivered again (at-least-once).

## Consequences

- No event is lost while the database is up; the broker can be down for a while.
- Delivery is at-least-once: the notification consumer deduplicates by message id.
- Events are delayed by the polling interval (1 s by default).
