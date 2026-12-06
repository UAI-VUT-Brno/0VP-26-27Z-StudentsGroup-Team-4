# Run record: s-autonomous

Definitions of all metrics are in
[`methodology.md`](../../methodology.md).

## Setup

| Field | Value |
|-------|-------|
| Run id | `s-autonomous` |
| Approach | A (autonomous `/issue-to-pr`, run in GitHub Copilot in VS Code) |
| Issue | S replica: https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/105 (#105), same text as the synthetic issue in `docs/benchmark/synthetic-issue.md` (the original #65 is closed), exact text in [`issue.md`](issue.md) |
| Starting commit | `9196e04967cad9127af249b32336d433c9ffc5e0` (branch `benchmark/s-autonomous-base`): `8278659e150346e070c48e1a99d10becf4ca1d0c` plus three preparation commits (see deviations) |
| Run branch and PR | `feat/t3-105-0vp-t4-s1-add-overdue-todos-query-endpoint`, PR #107 into `main` (closed without merging) |
| Tool and model | VS Code 1.147.0, GitHub Copilot v0.74.0, model setting `copilot fusion - standard`, model shown as used: GPT-6 Luna. Agent mode Interactive (Autopilot not used), permissions Allow all, terminal sandboxing off. |
| Operator | Alexandr Hemala |
| Deviations from the methodology | See the list below. |

Deviations:

- The run does not start from the tip of `main` but from `8278659e`, the same
  code as the `s-copilot` run, plus three preparation commits that only add the
  tooling and do not touch `src/` or `tests/`: `7055b3b` (skill pack from
  `main`: `skills/` and `.claude/`), `c99b08d` (Copilot-format subagents in
  `.github/agents/`, generated from `skills/issue-to-pr/agents/`) and `9196e04`
  (removal of `.claude/agents/` to avoid duplicate agent names). The operator
  note with `c99b08d` was written before the last commit; the real start of the
  run is `9196e04`.
- The skill runs in GitHub Copilot in VS Code, not in Claude Code: the
  `tools:` frontmatter of the subagents had to be converted to Copilot tool
  aliases (see Observations).
- The run used the open replica issue #105, because the original #65 is closed
  and the pipeline asks for confirmation on closed issues.
- Permissions were set to Allow all and terminal sandboxing was off.
- The underlying model is not pinned (`copilot fusion - standard` chooses it).
- VS Code was updated from 1.146.0 (Copilot runs) to 1.147.0.
- `scripts/collect-run-metrics.ps1` was copied into the clone after the run
  from `main` (the fix for #74) to collect the metrics.

## M1 - Total Time to PR

| Field | Value |
|-------|-------|
| Started at | 2026-11-24 10:01:20 +01:00 (prompt `/issue-to-pr #105` sent) |
| PR created at | 2026-11-24 10:10:12 +01:00 (09:10:12Z, from GitHub via `gh pr view`) |
| Total time to PR | 00:08:52 |
| Active human time | none (no human action after the prompt) |
| PR | https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/107 (#107) |

## M2 - Human Interventions

| # | Time | Category | What happened |
|---|------|----------|---------------|
| - | - | - | - |

Total: `0`. The retry of Stage 4 described below was made by the orchestrator,
not by a human.

## M3 - First-Attempt Pass Rate

| Field | Value |
|-------|-------|
| First verification passed | yes |
| Compile errors | 0 |
| Failed tests | 0 |

Source: report of Stage 3 (QA), baseline run with 0 repair attempts, 339 tests
passed (filter `Category!=Performance`). Stage 2 had passed `dotnet build` and
`dotnet format --verify-no-changes` before. The script confirms the final
state: build exit code 0, test exit code 0, 339 tests total, 339 passed, 0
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

M5a (from `metrics.json`, collected on commit `56fe092`, base `9196e04`):

| Field | Value |
|-------|-------|
| Files checked / clean | `9 / 8` |
| `FINALNEWLINE` / `ENDOFLINE` / `CHARSET` / `WHITESPACE` violations | `1 / 0 / 1 / 0` |
| `dotnet format --verify-no-changes` | pass |

The only file with findings is `README.md` (no final newline, UTF-8 BOM where
`.editorconfig` expects none); the same file has the same findings in the
`s-copilot` run, so they are inherited from the starting commit, not caused by
the run. All changed `.cs` files are clean.

M5b (blind rubric, 0-2 per criterion), blind label `C`. Reviewer 1: Rostislav, Reviewer 2: Vojtěch.
The totals of the two reviewers differ by 1 point(s) (at most 2), so the agreed value is the mean of the two reviewers; details in [`m5b-blind-review.md`](../../m5b-blind-review.md).

| Criterion | Reviewer 1 | Reviewer 2 | Agreed |
|-----------|:---:|:---:|:---:|
| Layers and repository contract | 2 | 2 | 2 |
| API conventions and `ProblemDetails` | 2 | 2 | 2 |
| Idiomatic C# | 2 | 1 | 1.5 |
| Tests cover acceptance criteria | 2 | 2 | 2 |
| Minimality and commit hygiene | 0 | 0 | 0 |
| **Total (max 10)** | 8 | 7 | 7.5 |

Agreed total without the Minimality criterion (max 8): 7.5. Scored on the diff of PR #107. Besides `src/` and `tests/` (clean) the diff contains about 20 files of tool setup outside the issue (`.claude/`, `.github/`, `skills/issue-to-pr/`, over 3,800 lines) and the same stray `Documentation: skipped` line in `README.md`; this lowered the Minimality score of both reviewers.

## Observations

- The pipeline produced three commits (`feat:`, `test:`, `docs:`) with subjects
  referring to `#105`, changed the controller, `ITodoRepository` and both
  repository implementations, added a new test file `OverdueTodosApiTests.cs`
  and documented the endpoint in `README.md`. No human input was needed.
- Stage 4 failed on its first try: the orchestrator passed a handoff summary
  without the required fields and the Release agent refused to work (fail
  closed). The orchestrator restored the complete plan and verification data
  and retried only Stage 4, which then pushed the branch and opened the PR.
  The handoff between stages is a weak point of the design.
- The agent several times wrote the clone path with a wrong character (the
  letter with a caron in the folder name `Skola` was replaced by a Cyrillic
  letter) and the `Read` tool failed with `Path does not exist`; it recovered
  on its own. The path of the clone contained a diacritic character.
- Formatting was normalised with `dotnet format --include <own files>` and then
  checked with `dotnet format --verify-no-changes`.
- Two earlier attempts on 2026-11-23 (13:46-13:51 and 14:49-14:51) stopped in
  Stage 1 with `ERR_STAGE_FAILED` / `ERR_ISSUE_FETCH_FAILED`: the delegated
  architect-planner subagent had no command-execution tool, because its
  `tools:` frontmatter used Claude Code names (`Read, Bash`) while the Copilot
  harness expects aliases such as `read` and `execute`. This led to the
  Copilot-format agents in `.github/agents/` and the removal of
  `.claude/agents/`. Two isolated tests of the subagent were made outside the
  measured run, one of which confirmed that the subagent refuses a field of
  `gh issue view` (`state`) outside its allow-list.
- The underlying model shown by VS Code was GPT-6 Luna, different from the
  Copilot runs; see the threats to validity.
