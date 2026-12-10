# 006: README (EN/PT) and AI workflow

## Prompt

**Role:** Claude Code as author.
**Context:** The API and the web app are merged (#7 to #11); every PR has a prompt log entry and a
Codex review comment.
**Task:** Explain the project to a recruiter or reviewer in English and Portuguese, and document how
the agents were used per PR (issue #6).
**Constraints:** Only claims that the repository proves (test counts from the last CI run, bugs
named in PR comments and prompt logs). Known limits stated, not hidden. No secrets.
**Done when:** `README.md`, `README.pt-BR.md` and `docs/ai-workflow.md` exist, link to each other and
to the evidence, and CI is green.

## What the AI did

- Wrote both READMEs (problem table, architecture diagram in Mermaid, stack, how to run, tests,
  how it was built, known limits) and `docs/ai-workflow.md` (agents, the loop, per-PR findings).
- Reused facts from the prompt log entries 000 to 005 and the review comments on #7 to #11.

## Agents, skills and tools

- Claude Code wrote the docs. Codex (read-only) checked every claim against the repository and
  found 19 precision problems, all fixed: the idempotency key is optional and only successes are
  stored, the web app has no C# `long`, the run walkthrough needs two accounts, toolchain
  prerequisites, web test counts, the #11 exception to the standard loop, missing links and a
  step count that did not match.

## Human decisions and corrections

- The README leads with the problems a bank must get right (concurrency, retries, lost events,
  money as float), because that is what the project is meant to demonstrate in interviews.
