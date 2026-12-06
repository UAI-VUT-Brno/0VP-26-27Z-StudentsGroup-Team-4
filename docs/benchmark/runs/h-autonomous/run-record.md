# Run record: h-autonomous

Definitions of all metrics are in
[`methodology.md`](../../methodology.md).

## Setup

| Field | Value |
|-------|-------|
| Run id | `h-autonomous` |
| Approach | A (autonomous `/issue-to-pr`, run in GitHub Copilot in VS Code) |
| Issue | H replica: https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/106 (#106), same text as the historical issue 0VP-T4-10 (#15, closed), exact text in [`issue.md`](issue.md) |
| Starting commit | `70714000ace2cefd618a89fc3a3419b0c747e1ea` (branch `benchmark/h-autonomous-base`): `eab5cac68639a4c3fe48520c7e8a1bbf91ae5b51` (branch `benchmark/baseline-h`, the state right before PR #24) plus three preparation commits (see deviations) |
| Run branch and PR | `feat/t3-106-0vp-t4-10-add-user-identification-to-tas` (the slug is cut by the pipeline), PR #114 into `main` (closed without merging) |
| Tool and model | VS Code 1.148.0, GitHub Copilot v0.74.0, model setting `copilot fusion - standard`, model shown as used: GPT-6 Luna. Agent mode Interactive (Autopilot not used), permissions Allow all, terminal sandboxing off. |
| Operator | Alexandr Hemala |
| Deviations from the methodology | See the list below. |

Deviations:

- The starting commit is not the tip of `main`: reverting the original
  solution on a recent commit conflicted in most files, so the baseline is the
  state right before PR #24 (methodology section 2.1, fallback).
- Three preparation commits on top of the baseline, none of them changes
  application logic: the skill pack from `main` (`skills/`, `.claude/` without
  `.claude/agents/`), the Copilot-format subagents in `.github/agents/` and a
  formatting commit. The formatting commit (`dotnet format`, only whitespace,
  line endings and encoding of existing `.cs` files) was added because Stage 2
  refuses to work on a baseline that fails `dotnet format --verify-no-changes`
  (`ERR_BASELINE_NOT_CLEAN`). The `h-copilot` run started from the
  unformatted baseline, so the two H runs differ in this respect.
- The skill runs in GitHub Copilot in VS Code, not in Claude Code.
- The run used the open replica issue #106, because the original #15 is closed.
- Permissions were set to Allow all and terminal sandboxing was off.
- The underlying model is not pinned (`copilot fusion - standard` chooses it).
- `scripts/collect-run-metrics.ps1` does not exist at the starting commit. It
  was copied into the clone after the run from `main` to collect the metrics.

## M1 - Total Time to PR

| Field | Value |
|-------|-------|
| Started at | 2026-11-30 15:47:15 +01:00 (prompt `/issue-to-pr #106` sent) |
| PR created at | 2026-11-30 15:54:27 +01:00 (14:54:27Z, from GitHub via `gh pr view`) |
| Total time to PR | 00:07:12 |
| Active human time | none (no human action after the prompt) |
| PR | https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/114 (#114) |

## M2 - Human Interventions

| # | Time | Category | What happened |
|---|------|----------|---------------|
| - | - | - | - |

Total: `0`. The restart of Stage 2 described below was made by the
orchestrator, not by a human.

## M3 - First-Attempt Pass Rate

| Field | Value |
|-------|-------|
| First verification passed | yes |
| Compile errors | 0 |
| Failed tests | 0 |

Source: report of Stage 3 (QA), baseline run with 0 repair attempts, 85 tests
passed (filter `Category!=Performance`). Stage 2 had passed `dotnet build` and
`dotnet format --verify-no-changes` before. The script confirms the final
state: build exit code 0, test exit code 0, 85 tests total, 85 passed, 0
failed.

## M4 - Self-Healing Efficiency

| Field | Value |
|-------|-------|
| Distinct failures in the first verification (F0) | 0 |
| Repair cycles (R) | 0 |
| Efficiency (F0 / R) | n/a (nothing to repair) |
| Regression introduced by a repair | no |
| Forbidden shortcut used | no |

| Cycle | Fingerprints before | Change made | Fingerprints after |
|-------|---------------------|-------------|--------------------|
| - | - | - | - |

## M5 - C# Code Quality and Style

M5a (from `metrics.json`, collected on commit `7d32b7e`, base `70714000`):

| Field | Value |
|-------|-------|
| Files checked / clean | `11 / 10` |
| `FINALNEWLINE` / `ENDOFLINE` / `CHARSET` / `WHITESPACE` violations | `0 / 178 / 0 / 0` |
| `dotnet format --verify-no-changes` | pass |

How to read these numbers:

- All changed `.cs` files are clean.
- The 178 `ENDOFLINE` findings are all in `README.md`: the working-tree file
  has CRLF line endings while the checker expects LF for `*.md`. The baseline
  has no `.gitattributes`: `git ls-files --eol README.md` reports `i/lf w/crlf
  attr/` (LF in the repository, CRLF in the working tree, no attribute), the
  same effect of the checkout settings as in the `h-copilot` run (177 findings
  there), not an effect of the change.
- The `FINALNEWLINE` and `CHARSET` counts are 0 because of the formatting
  commit in the starting state. In `h-copilot` the 13 + 13 findings of that
  kind were inherited from the unformatted baseline. The two H runs must
  therefore be compared on findings added by the run, not on the totals.

M5b (blind rubric, 0-2 per criterion), blind label `A`. Reviewer 1: Rostislav, Reviewer 2: Vojtěch.
The totals of the two reviewers differ by 4 points (more than 2), so the agreed values were set after discussion; the reasons are in [`m5b-blind-review.md`](../../m5b-blind-review.md).

| Criterion | Reviewer 1 | Reviewer 2 | Agreed |
|-----------|:---:|:---:|:---:|
| Layers and repository contract | 1 | 2 | 2 |
| API conventions and `ProblemDetails` | 1 | 2 | 1 |
| Idiomatic C# | 1 | 2 | 2 |
| Tests cover acceptance criteria | 1 | 2 | 1 |
| Minimality and commit hygiene | 0 | 0 | 0 |
| **Total (max 10)** | 4 | 8 | 6 |

Agreed total without the Minimality criterion (max 8): 6. Scored on the diff of PR #114. That diff contains the preparation commits of the starting state (skill pack, Copilot subagents, formatting commit), so the reformatting of 14 existing test files is consistent with the formatting commit described in the Setup section and is not work of the pipeline. Reviewer 1 also noted a stray `Documentation: skipped - no public contract or configuration change` line in `README.md`.

## Observations

- The pipeline produced three commits (`feat:`, `test:`, `docs:`) with subjects
  referring to `#106`. It changed the entity, the three DTOs and the mapper,
  five test files and `README.md`. The issue text has only two sentences and no
  sections; the pipeline chose an optional `userId` (as the original solution
  did), while Copilot asked in the `h-copilot` run whether it is required and
  was told that it is.
- Stage 2 stopped on its first try without changes: the orchestrator asked it
  to read a generated agent file outside its scope. The orchestrator restarted
  Stage 2 under the same custom agent with its built-in instructions, and the
  second try implemented the change. No human was involved.
- The description of the pull request contains gaps that the pipeline admits:
  "build status not provided", "`dotnet format --verify-no-changes` status not
  provided" and "attempt limit not provided". The handoff of the verification
  summary between the stages is incomplete; the same weak point made Stage 4
  fail once in the `s-autonomous` run.
- Earlier attempts that do not count as runs, all failed closed:
  - 2026-11-24 10:53: started in the wrong clone, where the feature already
    exists; Stage 2 made no commits and Stage 4 stopped.
  - 2026-11-24 12:23: wrong clone again, Stage 1 stopped because the branch
    existed (`ERR_STAGE_FAILED`).
  - 2026-11-27 14:21: `ERR_TOOL_OUT_OF_SCOPE`, Stage 2 could not read the
    agent and rule files with its restricted scope.
  - 2026-11-27 15:00: `ERR_BASELINE_NOT_CLEAN`, `dotnet format
    --verify-no-changes` failed on the unformatted baseline; this led to the
    formatting commit.
  - A further start is noted at 2026-11-27 14:04 (from an earlier state of the
    clone); its result was not recorded.
- The underlying model shown by VS Code was GPT-6 Luna, the same as in the
  `s-autonomous` run and different from the `s-copilot` run.
