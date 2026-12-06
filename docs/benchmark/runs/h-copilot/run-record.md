# Run record: h-copilot

Definitions of all metrics are in
[`methodology.md`](../../methodology.md).

## Setup

| Field | Value |
|-------|-------|
| Run id | `h-copilot` |
| Approach | B (interactive Copilot) |
| Issue | H: 0VP-T4-10 "Add user identification to tasks without authentication", https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/15 (#15), exact text in [`issue.md`](issue.md) |
| Starting commit | `eab5cac68639a4c3fe48520c7e8a1bbf91ae5b51` (branch `benchmark/baseline-h`, first parent of the merge of PR #24, i.e. the repository right before the original solution) |
| Run branch and PR | `benchmark/h-copilot`, PR #92 into `benchmark/baseline-h` (closed without merging) |
| Tool and model | VS Code 1.146.0, GitHub Copilot v0.74.0, model setting `copilot fusion - standard`, Agent mode. The model reported as used in this run was GPT-6 (the `s-copilot` run used Claude Sonnet 5.5, confirmed by the operator). |
| Operator | Alexandr Hemala |
| Deviations from the methodology | See the list below. |

Deviations:

- The starting commit is not the tip of `main`: reverting the original
  solution on a recent commit conflicted in most files, so the baseline is the
  state right before PR #24 (methodology section 2.1, fallback).
- The prompt was the issue text only, without an introductory sentence, as in
  the `s-copilot` run.
- Commits were made manually by the operator after the run (three commits
  within two seconds); the PR was opened manually.
- `scripts/collect-run-metrics.ps1` does not exist at the starting commit. It
  was copied from the branch of the fix for #74 only to collect the metrics and
  removed afterwards.
- The baseline has no `.gitattributes`, so line endings and encoding of the
  files follow the operator's checkout settings (see M5a).
- Between the passing verification and the PR the operator asked a separate AI
  chat assistant (Claude) which git commands to use for the commits and the PR.
  The assistant was not used for the implementation. The same was done in the
  `s-copilot` run, so the effect on M1 is comparable between the two Copilot
  runs, but it is not part of the autonomous workflow.

## M1 - Total Time to PR

| Field | Value |
|-------|-------|
| Started at | 2026-11-22 15:30 +01:00 |
| PR created at | 2026-11-22 15:55:47 +01:00 (14:55:47Z, from GitHub via `gh pr view`) |
| Total time to PR | 00:25:47 |
| Active human time (approach B) | under 1 minute (operator estimate, not measured; see the note below the table) |
| PR | https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/92 (#92) |

Note on active human time: the value is the operator's recollection, not a
measurement. It covers the time spent typing, reviewing and fixing, excluding
waiting for the model and excluding the conversation with the external chat
assistant. That assistant supplied the git commands and the text of the pull
request after the passing verification. The conversation is not counted as
active human time, but it is part of the total time in M1.
## M2 - Human Interventions

| # | Time | Category | What happened |
|---|------|----------|---------------|
| 1 | 15:32 | Answer | Copilot asked whether `UserId` is required on creation; the operator answered "Yes" |
| 2 | 15:33 | Approval | Approval of a tool call (test) |
| 3 | 15:33 | Approval | Approval of a tool call (test) |
| 4 | 15:34 | Approval | Approval of a tool call (test) |

Total: `4` (1 answer, 3 approvals).

## M3 - First-Attempt Pass Rate

| Field | Value |
|-------|-------|
| First verification passed | yes (15:35) |
| Compile errors | 0 |
| Failed tests | 0 |

Source: operator notes for the first verification. The script confirms the
final state: build exit code 0, test exit code 0, 85 tests total, 85 passed,
0 failed.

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

M5a (from `metrics.json`, collected on commit `b73981a`, base
`benchmark/baseline-h`):

| Field | Value |
|-------|-------|
| Files checked / clean | `20 / 6` |
| `FINALNEWLINE` / `ENDOFLINE` / `CHARSET` / `WHITESPACE` violations | `13 / 177 / 13 / 0` |
| `dotnet format --verify-no-changes` | fail (exit code 2): `WHITESPACE` 36, `FINALNEWLINE` 13, `CHARSET` 13 |

Baseline for comparison: `dotnet format --verify-no-changes` run on the
starting commit (`benchmark/baseline-h`) reports `WHITESPACE` 35,
`FINALNEWLINE` 15 and `CHARSET` 15.

| `dotnet format` diagnostics | Baseline | After the run |
|-----------------------------|:--------:|:-------------:|
| `WHITESPACE` | 35 | 36 |
| `FINALNEWLINE` | 15 | 13 |
| `CHARSET` | 15 | 13 |

How to read these numbers:

- All six changed files under `src/` are clean.
- Almost all findings are inherited: the starting commit already had 15 files
  without final newline and BOM, and 35 indentation findings. After the run
  there are 13 and 36. Two files lost their findings (the reason was not
  examined) and the `WHITESPACE` count rose by one. The counts are per
  finding and lines shift when code is inserted, so the single additional
  finding cannot be attributed to a specific line without a per-file
  comparison.
- The 177 `ENDOFLINE` findings are all in `README.md`: the working-tree file
  has CRLF line endings while the checker expects LF for `*.md`. `dotnet format`
  does not check Markdown and reports no `ENDOFLINE` finding. The baseline has
  no `.gitattributes`: `git ls-files --eol README.md` reports `i/lf w/crlf
  attr/` (LF in the repository, CRLF in the working tree, no attribute), so
  this is an effect of the checkout settings, not of the change.
- The `WHITESPACE` count of the script (trailing whitespace) is 0; the
  `WHITESPACE` diagnostics of `dotnet format` are indentation findings that the
  script does not check.

M5b (blind rubric, 0-2 per criterion), blind label `D`. Reviewer 1: Rostislav, Reviewer 2: Vojtěch.
The totals of the two reviewers differ by 1 point(s) (at most 2), so the agreed value is the mean of the two reviewers; details in [`m5b-blind-review.md`](../../m5b-blind-review.md).

| Criterion | Reviewer 1 | Reviewer 2 | Agreed |
|-----------|:---:|:---:|:---:|
| Layers and repository contract | 2 | 2 | 2 |
| API conventions and `ProblemDetails` | 2 | 1 | 1.5 |
| Idiomatic C# | 2 | 2 | 2 |
| Tests cover acceptance criteria | 2 | 2 | 2 |
| Minimality and commit hygiene | 2 | 2 | 2 |
| **Total (max 10)** | 10 | 9 | 9.5 |

Agreed total without the Minimality criterion (max 8): 7.5. Scored on the diff of PR #92: 436 lines in 20 related files, no unrelated files.

## Observations

- Copilot asked one clarifying question at 15:32 and the operator answered that
  `UserId` is required on creation. The issue text does not say this, and the
  original solution (PR #24) made `userId` optional. The answer therefore
  steered the design; take this into account in the rubric.
- The issue text is only two sentences without goal, requirements or
  acceptance criteria. The run shows how Copilot handles an underspecified
  issue (compare with the autonomous workflow, which warns
  `NO_STRUCTURED_SECTIONS_FOUND`).
- The model setting `copilot fusion - standard` chooses the underlying model by
  itself: this run used GPT-6, while the `s-copilot` run used Claude Sonnet 5.5
  (confirmed by the operator). The two Copilot runs are therefore not
  comparable on the model; mention this in the threats to validity.
- No repair was needed: the first verification passed and the final state has
  85 of 85 tests green.
- The time between the passing verification (15:35) and the commits (15:50) was
  not logged in detail; it is part of M1. It includes reviewing the diff,
  running `dotnet format --verify-no-changes`, asking the chat assistant for
  the commit and PR commands and preparing the commits.
- The three commits are `feat:`, `test:` and `docs:` with subjects referring to
  `#15`.
