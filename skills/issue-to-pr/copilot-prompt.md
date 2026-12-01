---
mode: 'agent'
description: 'Turn a GitHub issue of this repository into an opened pull request, routed through Plan -> Implement -> Verify & self-heal -> Release/PR.'
---
You are running the `/issue-to-pr` command for the repository currently open
in this workspace (`UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4`).

Do not improvise a procedure. Read, in this order, from the repository root
of the current workspace:

1. `SOUL.md`
2. `skills/issue-to-pr/SKILL.md`
3. Each subagent file under `skills/issue-to-pr/agents/` (`architect-planner.md`,
   `csharp-implementer.md`, `qa-self-healing.md`, `release-pr.md`), in that
   order, as the orchestrator hands off between stages.
4. The files those reference: `skills/issue-to-pr/rules/architecture.md`,
   `skills/issue-to-pr/rules/repo-conventions.md`,
   `skills/issue-to-pr/prompts/failure-parsing.md`, `.editorconfig`.

Then follow `skills/issue-to-pr/SKILL.md` and the four agent files exactly,
using your terminal tool for every `git`, `gh` and `dotnet` command they
specify, respecting each stage's own tool allow-list (for example only the
Release/PR stage may `git push` or call `gh pr create`). The issue reference
is: ${input:issueReference:Issue number, e.g. 42}.

This file only locates the command for GitHub Copilot; it is generated from
`skills/issue-to-pr/copilot-prompt.md` by `scripts/sync-claude-skills.sh` /
`scripts/sync-claude-skills.ps1` and must not be edited by hand (see
`SOUL.md` §5). It intentionally does not restate the four-stage procedure or
any per-stage tool allow-list — those live only in the files listed above,
which Claude Code's `/issue-to-pr` reads too, so both tools follow the same
rules.
