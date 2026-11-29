# `/issue-to-pr` end-to-end verification

This record closes the last acceptance criterion of #68 (`0VP-T4-F02`): evidence
of one verified, unattended run through all four stages
(`Architect/Planner -> C# Implementer -> QA/Self-Healing -> Release/PR`).

## Run

| Item | Value |
|------|-------|
| Target issue | #101 `0VP-T4-E2E Add todo statistics endpoint` (created for this check) |
| Resulting PR | [#108](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/108) `feat: add todo statistics endpoint (#101)` |
| Starting point | `main` at `b334a2c`, clean working tree |
| Command | `claude --settings <settings> -p "/issue-to-pr #101" --output-format stream-json --verbose` |
| Tool | Claude Code 2.1.332 (non-interactive `-p` mode), .NET SDK 10.0.404 |
| Started / finished | 2026-11-29 21:10:54 / 21:17:26 +01:00 (6 min 32 s) |
| PR created at | 2026-11-29 20:17:08Z (from GitHub via `gh pr view`) |
| Orchestrator turns | 8 |
| Human input during the run | none (no prompt answered, no tool call approved by hand) |
| Transcript | [`docs/benchmark/transcripts/e2e-issue-101/`](benchmark/transcripts/e2e-issue-101/) |

The pre-flight checklist in [`benchmark/unattended-run.md`](benchmark/unattended-run.md)
was done before the start: clean tree, `bash scripts/sync-claude-skills.sh --check`
exit 0, `gh auth status` OK, #101 open, branch name `feat/t3-101-*` free locally
and on `origin`, `main` pulled with `--ff-only`.

`<settings>` was a copy of `.claude/issue-to-pr.settings.json` with the same
permissions and commit/PR attribution turned off. This PR adds the attribution
setting to `.claude/issue-to-pr.settings.json` itself (see [Findings](#findings)),
so the copy is no longer needed.

In the transcript, local paths are replaced by `<repo>`, `<home>`, `<run-dir>`
and `<project>`. Nothing else was changed.

## Stage by stage

| # | Stage | Subagent | Tool calls | Result |
|---|-------|----------|-----------:|--------|
| 1 | Plan | `architect-planner` | 8 | Parsed #101, created and checked out `feat/t3-101-0vp-t4-e2e-add-todo-statistics-endpoint`. Flagged that the README criterion is outside Stage 2's write scope; the orchestrator routed it to Stage 4. |
| 2 | Implement | `csharp-implementer` | 44 | `TodoStatsDto`, `ITodoRepository.GetStatisticsAsync` in both repositories, `GET /api/todos/stats` with the shared `userId` normalization; unit tests for both repositories and an API test. Added the new member to the `VanishingRepository` test fake. Build and `dotnet format --verify-no-changes` pass. Commits `c315103`, `9d81cf5`. |
| 3 | Verify & self-heal | `qa-self-healing` | 13 | `dotnet test UAI.ZeroVP.sln --configuration Release --filter "Category!=Performance"`: 421/421 passed, 0 of 4 repair attempts used, no commits. |
| 4 | Release | `release-pr` | 12 | Added the endpoint row to the README table (`28f9256`), `git diff --check origin/main...HEAD` clean, pushed the branch, opened #108 with `Closes #101`. |

The orchestrator itself made 4 `Agent` calls and 3 `Bash` calls.

## Result

- All four stages returned `status: ok`. The run ended with `subtype: success`.
- CI on #108: `build-and-test`, `security-scan` and `skills-sync-check` are green.
- All three commits are authored by the configured git identity. The PR body has
  no tool attribution.
- All acceptance criteria of #101 are covered by the PR: endpoint, `userId`
  filtering (unknown user returns zeros), counting in the repositories, no
  conflict with `{id:guid}`, tests for every implementation and the endpoint,
  README entry.
- As #101 asks, #108 is reviewed and then closed **without merging**.

## Findings

1. **Compound shell commands are denied.** 8 tool calls were denied by the
   allow-list. All of them chained commands with `;`, `&&` or `|`, or used
   commands that are not on the list (`echo`, `grep`, `cat`, `ls`,
   `git -C`). In `-p` mode a denied call is not prompted. Each time the
   subagent retried with a single allowed command, so the run was not blocked,
   only slowed down. Possible follow-up: tell the subagents in
   `rules/repo-conventions.md` to run one command per call.
2. **Stage 3 could not capture the `dotnet test` exit code.** Both attempts
   (`...; echo "EXIT=$?"` and a `| tail` pipe) were denied, so the stage ran
   the plain command and read the counts from the runner summary. The
   orchestrator confirmed the result from the TRX `ResultSummary`
   (421 executed, 421 passed, 0 failed).
3. **The orchestrator cannot read the PR back.** Its final
   `gh pr view 108` check was denied, so the PR details in the final report
   come from Stage 4's report. The command is read-only, but it is not part of
   any per-stage allow-list in `agents/*.md` §2, so this PR does not add it to
   the settings file. That would have to change the documented allow-lists
   first.
4. **Attribution was not configured.** `.claude/issue-to-pr.settings.json` did
   not turn off the default commit trailer and PR footer that Claude Code adds.
   A run that follows `unattended-run.md` would have added them to every
   commit and PR. This PR adds `"includeCoAuthoredBy": false` and
   `"attribution": { "commit": "", "pr": "" }`.
5. **Transcript location.** `unattended-run.md` §2 writes the transcript into
   `docs/benchmark/transcripts/...` during the run. Stage 1 treats untracked
   files as a dirty tree (`ERR_DIRTY_WORKING_TREE`), so the transcript has to
   be written outside the repository and copied in afterwards, as was done
   here.
