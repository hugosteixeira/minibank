# Prompt log

A record of what was asked of the AI agents in this project and what they did, step by step.

These are **synthetic prompts**: rewritten from the real conversation into a clean, reusable form
(context, task, constraints, done when). They are not verbatim copies of chat messages. Each
file also says which agents, skills and tools were used, what the AI produced, and what a human
decided or corrected.

One file per step, numbered in order. Every pull request adds or updates the file for its step.

| # | Step | PR |
|---|---|---|
| [000](000-project-plan.md) | Choose the project and plan it spec-first | (initial commit) |
| [001](001-foundation.md) | Foundation: solution, domain, database, docker-compose, CI | #7 |
| [002](002-accounts.md) | Auth, accounts, deposit, withdraw and statement | #8 |
| [003](003-transfers-idempotency.md) | Transfers and Idempotency-Key | #9 |
| [004](004-outbox-notifications.md) | Transactional outbox, RabbitMQ and notifications | #10 |
| [005](005-web-app.md) | Next.js PWA web app | #11 |
| [006](006-readme-and-ai-workflow.md) | README (EN/PT) and AI workflow | (this PR) |

## Template

```markdown
# NNN: <step name>

## Prompt

**Role:** …
**Context:** …
**Task:** …
**Constraints:** …
**Done when:** …

## What the AI did

- …

## Agents, skills and tools

- …

## Human decisions and corrections

- …
```
