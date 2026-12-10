---
name: new-feature
description: Use when starting any new feature or behaviour change in MiniBank, from a GitHub issue to a merged pull request. Covers spec, branch, tests, PR description and review steps.
---

# New feature workflow

Follow these steps in order. Do not write production code before step 3 is done.

1. **Issue.** Make sure a GitHub issue exists (`gh issue view <n>`). If not, create one with
   `gh issue create` stating the problem and "done when …" criteria.
2. **Spec.** Ask the `spec-writer` agent to draft `docs/specs/NN-<name>.md` from the issue.
   Read it, fix it, and keep it short: goal, API contract (request, response, status codes),
   rules, edge cases, test plan. Commit it first.
3. **Branch.** `git switch -c feat/<issue>-<short-name>` from an up-to-date `main`.
4. **Tests first.** Ask the `test-writer` agent for failing tests that encode the spec's test plan.
   Run them and see them fail for the right reason.
5. **Code.** Write the smallest change that makes the tests pass. If the feature moves money,
   follow the `money-operation` skill. If it changes the schema, follow the `ef-migration` skill.
6. **Verify.** `dotnet test backend/MiniBank.slnx` (Docker running) and, for frontend changes,
   `npm run lint && npm run build` in `frontend/`.
7. **Self-review.** If the diff touches money, run the `money-reviewer` agent on
   `git diff main...HEAD` and fix every confirmed finding.
8. **Prompt log.** Add `docs/prompts/NNN-<step>.md` from the template in `docs/prompts/README.md`
   and a row in its table: a rewritten, structured prompt for the work (not the chat text),
   what the AI did, which agents and skills were used, and what a human decided or corrected.
9. **Pull request.** Push and open it with `gh pr create`, linking the issue (`Closes #<n>`).
   The description has three sections: *What changed*, *How it was tested*, *AI usage*
   (which agent or skill did what, and what a human corrected).
10. **Merge gate.** CI green, then Codex review of the diff posted as a PR comment, findings
   addressed, then squash merge.
