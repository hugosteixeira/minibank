# 000: Choose the project and plan it spec-first

## Prompt

**Role:** Senior .NET engineer and technical mentor.

**Context:** A .NET developer (7+ years, desktop C#/WPF today, also ASP.NET Core and Next.js) is
applying for backend .NET roles and wants a public portfolio project that shows how they use AI
agents to build software. The app itself does not need AI features, and there is no paid LLM API
key available.

**Task:**
1. Propose a project close to what .NET backend interviews ask for in take-home tests.
2. Design it so the hard interview topics are solved on purpose: concurrent writes, retried
   requests, events lost between commit and publish, and floating point money.
3. Set up the repository so the AI-assisted process is visible: agent rules, reusable skills,
   specialised subagents, specs and architecture decisions before any code, and one issue and one
   pull request per feature.

**Constraints:**
- Backend in C#/.NET 10 (ASP.NET Core, EF Core, PostgreSQL, RabbitMQ); web app in Next.js,
  installable as a PWA.
- Public repository on GitHub with the pull request flow visible.
- No secrets in the repository.

**Done when:** the repository has `CLAUDE.md`/`AGENTS.md`, an overview spec, ADRs for the key
decisions, Claude Code skills and subagents, and one GitHub issue per planned pull request.

## What the AI did

- Compared the usual take-home formats and the follow-up questions interviewers ask, and proposed
  a digital bank API ("MiniBank") that covers them.
- Wrote `docs/specs/00-overview.md` with scope, the problem/solution table and the delivery plan.
- Wrote three ADRs: money as `long` cents backed by a ledger, optimistic concurrency on
  PostgreSQL `xmin`, and a transactional outbox for events.
- Wrote `CLAUDE.md` (money rules, workflow, commands) and `AGENTS.md` (review checklist for other
  agents such as Codex).
- Created skills `new-feature`, `money-operation`, `ef-migration` and subagents `spec-writer`,
  `test-writer`, `money-reviewer` under `.claude/`.
- Created the public repository, labels and issues #1 to #6.

## Agents, skills and tools

- Claude Code (Claude Opus 5.5) for design and writing; `gh` CLI for the repository and issues.

## Human decisions and corrections

- Dropped a first idea (a RAG app calling the Claude API) because it needs a paid API key, and
  asked for a project where AI is used to build the app instead.
- Chose the bank domain and Next.js for the web app.
- Chose GitHub over the self-hosted Forgejo so the pull request flow is public.
- Asked for Claude Code skills and agents in the repository, and for this prompt log.
