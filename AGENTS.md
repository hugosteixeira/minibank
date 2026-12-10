# AGENTS.md

Instructions for AI coding agents (Codex, Copilot, Cursor and others) live in
[`CLAUDE.md`](CLAUDE.md). Follow the money rules and the workflow there.

When asked to review a pull request, check in this order:

1. Money rules in `CLAUDE.md` (cents, ledger in the same transaction, no negative balance,
   optimistic concurrency, idempotency).
2. Bugs and security issues (authorization: a user may only touch their own account).
3. Missing tests for new behaviour.
4. Simplification: code that can be deleted.

Report each finding as `path:line: severity: problem. fix.` Read only; do not edit files.
