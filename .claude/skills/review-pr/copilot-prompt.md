---
mode: 'agent'
description: 'Review a pull request of this repository for code quality, layering and test coverage, and post one structured review comment on it.'
---
You are running the `/review-pr` command for the repository currently open
in this workspace (`UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4`).

Do not improvise a procedure. Read, in this order, from the repository root
of the current workspace:

1. `SOUL.md`
2. `skills/review-pr/SKILL.md`
3. `skills/review-pr/agents/csharp-reviewer.md`
4. The files those two reference: `skills/issue-to-pr/rules/architecture.md`,
   `skills/issue-to-pr/rules/repo-conventions.md`, `.editorconfig`.

Then follow `skills/review-pr/SKILL.md` and
`skills/review-pr/agents/csharp-reviewer.md` exactly, using your terminal
tool to run the `gh` and `git` commands they specify (`gh pr view`,
`gh pr diff`, and exactly one `gh pr comment` at the end — never
`gh pr review`, never a file edit, never a commit). The pull request
reference is: ${input:pullReference:PR number, e.g. 108}.

This file only locates the command for GitHub Copilot; it is generated from
`skills/review-pr/copilot-prompt.md` by `scripts/sync-claude-skills.sh` /
`scripts/sync-claude-skills.ps1` and must not be edited by hand (see
`SOUL.md` §5). It intentionally does not restate the procedure, the tool
allow-list, the severity levels, or the report format — those live only in
the files listed above, which Claude Code's `/review-pr` reads too, so both
tools follow the same rules.
