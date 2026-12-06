# `/issue-to-pr` Workflow & Evaluation Report

Issue: [#113](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/113) (`0VP-T4-24`).
Repository: `UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4`.

This document describes the `/issue-to-pr` autonomous workflow and the companion `/review-pr` C# reviewer, lists the exact prompts and rule files, summarizes three unattended demo runs with archived transcripts and PR links, and evaluates what worked, what failed, and what required manual fixes.

> Note: Benchmark comparisons against interactive Copilot (`h-autonomous`, `h-copilot`, `s-autonomous`, `s-copilot`) are tracked separately under [#56](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/56) / [#67](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/67) in [`docs/benchmark/technical-report.md`](benchmark/technical-report.md).

## 1. Workflow

### 1.1 Orchestration & Four Stages

`/issue-to-pr <issue-reference>` is driven by a thin orchestrator ([`skills/issue-to-pr/SKILL.md`](../skills/issue-to-pr/SKILL.md)). The orchestrator parses and validates the issue reference (`42`, `#42`, markdown link, or full GitHub issue/PR URL matching this repository), verifies that the issue exists via `gh issue view`, and delegates sequentially to four scoped subagents:

```text
/issue-to-pr <ref>
   |  parse + validate issueNumber (> 0, right repo, open issue)
   v
Stage 1: Architect / Planner   -> read issue, check clean tree & free branch,
   |                              create feat/t3-<n>-<slug>, output structured plan
   v
Stage 2: C# Implementer        -> check clean dotnet format baseline, edit src/ & tests/
   |                              (DTO -> Data -> API -> tests), format, build, commit feat:/fix: + test:
   v
Stage 3: QA / Self-Healing     -> run dotnet test (Category!=Performance), parse TRX/diagnostics,
   |                              up to 4 bounded repair commits if failing
   v
Stage 4: Release / PR          -> inspect origin/main...HEAD diff, update README.md/docs/ if needed,
   |                              run git diff --check, push branch, open PR with Closes #<n>
   v
Optional Review: /review-pr #<pr> -> read-only C# Reviewer posts one structured PR comment
```

### 1.2 Hand-Over & Failure Policy

- **Sequential fail-closed execution:** Each stage returns a structured result with `status: ok | failed`. On `failed`, the orchestrator halts immediately (`ERR_STAGE_FAILED`) and surfaces the subagent's reason without guessing or skipping stages.
- **Per-stage data hand-off:** Stage 1 passes `{ goal, requirements, acceptanceCriteria, affectedProjects, warnings }` to Stage 2; Stage 2 passes modified files, commit SHAs, build/format verification, and any out-of-scope doc warnings to Stage 3; Stage 4 receives the combined summaries of Stages 1-3 plus `issueWasClosed` so it can cross-check acceptance criteria against the actual branch diff (`origin/main...HEAD`) and open the PR.
- **Scoped write isolation:** Stage 1 writes only git branch metadata (`git checkout -b`). Stages 2 and 3 may only edit `src/` and `tests/`. Stage 4 may only edit `README.md` and `docs/`, ensuring documentation updates (such as adding a new endpoint to `README.md`) are routed to Stage 4 and committed separately as `docs:`.

### 1.3 Reviewer Step (`/review-pr`)

After a pull request is opened, [`/review-pr <pr-reference>`](../skills/review-pr/SKILL.md) invokes the read-only [`csharp-reviewer`](../skills/review-pr/agents/csharp-reviewer.md) subagent:

1. Reads [`SOUL.md`](../SOUL.md), [`architecture.md`](../skills/issue-to-pr/rules/architecture.md), [`repo-conventions.md`](../skills/issue-to-pr/rules/repo-conventions.md), and [`.editorconfig`](../.editorconfig).
2. Fetches `gh pr view` and `gh pr diff`, plus surrounding un-diffed context (`ITodoRepository`, implementations, `TodoMapper`, tests).
3. Evaluates code quality, layering (`DTO -> Data -> API`, `ProblemDetails`), and test coverage.
4. Posts **exactly one** structured comment (`gh pr comment <pr> --body-file <tmp>`) with severity levels (`blocking`, `major`, `minor`, `nit`) and verdict (`changes-requested` iff at least one `blocking` finding exists; otherwise `approve`). Per `SOUL.md` section 3, the reviewer never edits files, commits, pushes, or changes GitHub PR review/merge state.

### 1.4 How to Run It

#### Prerequisites

1. Clean, up-to-date `main`: `git switch main && git pull --ff-only`, with `git status --porcelain` empty (Stage 1 aborts with `ERR_DIRTY_WORKING_TREE` on untracked files).
2. Synchronized skill copies: `powershell -ExecutionPolicy Bypass -File scripts/sync-claude-skills.ps1 -Check` (or `bash scripts/sync-claude-skills.sh --check`) exits `0`.
3. Authenticated GitHub CLI: `gh auth status` succeeds with push and PR permissions.
4. Installed .NET 10 SDK (`dotnet --version` matches `10.0.x` in `.github/workflows/ci.yml`).
5. Target GitHub issue is open (closed issues trigger an interactive confirmation prompt) and no `feat/t3-<n>-*` branch exists locally or on `origin`.

#### Running in Claude Code (Unattended CLI)

Use the dedicated unattended settings file [`.claude/issue-to-pr.settings.json`](../.claude/issue-to-pr.settings.json), which grants the union of per-stage allow-lists, denies destructive git/GitHub/config actions, and disables commit/PR attribution:

```powershell
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$outDir = Join-Path $env:TEMP "unattended-run-$stamp"
New-Item -ItemType Directory -Path $outDir | Out-Null
Get-Date -Format "o" | Set-Content (Join-Path $outDir "started-at.txt")
claude --settings .claude/issue-to-pr.settings.json -p "/issue-to-pr #<n>" `
    --output-format stream-json --verbose |
    Tee-Object -FilePath (Join-Path $outDir "transcript.jsonl")
Get-Date -Format "o" | Set-Content (Join-Path $outDir "finished-at.txt")
```

> Write transcripts outside the repository (e.g., `$env:TEMP` or `/tmp`) while the pipeline runs so Stage 1 does not fail with `ERR_DIRTY_WORKING_TREE`.

#### Running in VS Code (GitHub Copilot Agent Mode)

VS Code discovers `/issue-to-pr` via `.github/skills/issue-to-pr/SKILL.md` and subagents via `.claude/agents/*.md` (added in [#103](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/103) / PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120)):

1. Start a fresh chat window after pulling so VS Code reloads `.github/skills/` and `.claude/agents/`.
2. For unattended execution, enable auto-approve for terminal/file tools (see [`docs/benchmark/unattended-run.md`](benchmark/unattended-run.md)); otherwise tool calls wait for manual clicks.
3. Run `/issue-to-pr #<n>`, then export the chat transcript to `$env:TEMP\unattended-run-<stamp>\transcript.json`.
4. Review the resulting PR with `/review-pr #<pr>`.

## 2. Prompts & Rule Inventory

| Purpose | Authoritative Source (`skills/` / root) | Synchronized Tool Copies | Loaded By |
|---|---|---|---|
| Shared identity, rule references, review boundaries, tone | [`SOUL.md`](../SOUL.md) | -- | All agents & `/review-pr` |
| `/issue-to-pr` orchestrator & reference parser | [`skills/issue-to-pr/SKILL.md`](../skills/issue-to-pr/SKILL.md) | `.claude/skills/issue-to-pr/SKILL.md`, `.github/skills/issue-to-pr/SKILL.md` | Orchestrator |
| Stage 1: Architect / Planner | [`skills/issue-to-pr/agents/architect-planner.md`](../skills/issue-to-pr/agents/architect-planner.md) | `.claude/agents/architect-planner.md`, `.claude/skills/...`, `.github/skills/...` | Stage 1 subagent |
| Stage 2: C# Implementer | [`skills/issue-to-pr/agents/csharp-implementer.md`](../skills/issue-to-pr/agents/csharp-implementer.md) | `.claude/agents/csharp-implementer.md`, `.claude/skills/...`, `.github/skills/...` | Stage 2 subagent |
| Stage 3: QA / Self-Healing | [`skills/issue-to-pr/agents/qa-self-healing.md`](../skills/issue-to-pr/agents/qa-self-healing.md) | `.claude/agents/qa-self-healing.md`, `.claude/skills/...`, `.github/skills/...` | Stage 3 subagent |
| Stage 4: Release / PR | [`skills/issue-to-pr/agents/release-pr.md`](../skills/issue-to-pr/agents/release-pr.md) | `.claude/agents/release-pr.md`, `.claude/skills/...`, `.github/skills/...` | Stage 4 subagent |
| Layering, optimistic concurrency, `ProblemDetails`, `.editorconfig` gate | [`skills/issue-to-pr/rules/architecture.md`](../skills/issue-to-pr/rules/architecture.md) | `.claude/skills/issue-to-pr/rules/architecture.md`, `.github/skills/...` | Stages 1-3 & Reviewer |
| Branch, commit, PR conventions | [`skills/issue-to-pr/rules/repo-conventions.md`](../skills/issue-to-pr/rules/repo-conventions.md) | `.claude/skills/issue-to-pr/rules/repo-conventions.md`, `.github/skills/...` | All stages & Reviewer |
| Locale-independent TRX/diagnostic parsing & heuristics | [`skills/issue-to-pr/prompts/failure-parsing.md`](../skills/issue-to-pr/prompts/failure-parsing.md) | `.claude/skills/issue-to-pr/prompts/failure-parsing.md`, `.github/skills/...` | Stage 3 subagent |
| `/review-pr` orchestrator | [`skills/review-pr/SKILL.md`](../skills/review-pr/SKILL.md) | `.claude/skills/review-pr/SKILL.md`, `.github/skills/review-pr/SKILL.md` | Reviewer orchestrator |
| C# Reviewer subagent | [`skills/review-pr/agents/csharp-reviewer.md`](../skills/review-pr/agents/csharp-reviewer.md) | `.claude/agents/csharp-reviewer.md`, `.claude/skills/...`, `.github/skills/...` | `/review-pr` subagent |
| Unattended Claude Code permissions | [`.claude/issue-to-pr.settings.json`](../.claude/issue-to-pr.settings.json) | -- | `claude --settings ... -p` |

Commands used in the demo runs:
- `/issue-to-pr #101`, `/issue-to-pr #121`, `/issue-to-pr #122`
- `/review-pr #123`, `/review-pr #124`

Sync between `skills/`, `.claude/`, and `.github/skills/` is maintained by `scripts/sync-claude-skills.ps1` / `.sh` and enforced on every PR by the CI job `skills-sync-check` ([`.github/workflows/ci.yml`](../.github/workflows/ci.yml)).

## 3. Demo Runs

All three demo runs executed unattended (0 human interventions during execution) and created PRs verified by CI (`build-and-test`, `security-scan`, `skills-sync-check`), then closed without merging as planned for verification/demo issues.

| Run | Issue | Tool / Model | PR & Commits | C# Reviewer (`/review-pr`) | Duration | Test Result | Outcome & Transcript |
|---|---|---|---|---|---|---|---|
| E2E (`#101`) | [#101](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/101) `Add todo statistics endpoint` (feature) | Claude Code `2.1.332` (`claude-opus-5-5`) | [#108](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/108) (`c315103`, `9d81cf5`, `28f9256`) | n/a (ran before `/review-pr` [#112](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/112) merged; manually verified before closing) | `00:06:32` (`21:10:54`-`21:17:26 +01:00`) | `421/421` passed (`0/4` repairs) | CI green; closed without merging (`2026-11-29T22:00:18Z`). Transcript: [`e2e-issue-101/`](benchmark/transcripts/e2e-issue-101/) |
| Demo-1 (`#121`) | [#121](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/121) `Add endpoint to reopen a completed task` (feature) | VS Code Copilot Agent (`gpt-6-luna`, `3.3` credits) | [#123](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/123) (`dde3fea`, `cbf6991`, `a652fc5`) | [PR #123 review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/123#issuecomment-7350331263) (`Verdict: approve`, `No findings.`) | `00:06:14` (`13:35:52`-`13:42:06 +01:00`; `314.1 s` agent elapsed) | `432/432` passed (`0/4` repairs) | CI 6/6 green; closed without merging (`2026-12-02T15:32:11Z`). Transcript: [`unattended-run-20261202-133552/`](benchmark/transcripts/unattended-run-20261202-133552/) |
| Demo-2 (`#122`) | [#122](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/122) `Avoid spurious version bump when completing an already completed task` (bug fix) | VS Code Copilot Agent (`gpt-6-luna`, `3.9` credits) | [#124](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/124) (`86689f9`, `6e19d4e`, `2968cca`) | [PR #124 review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/124#issuecomment-7350931683) (`Verdict: approve`, `No findings.`) | `00:08:55` (`16:32:21`-`16:41:16 +01:00`; `463.9 s` agent elapsed) | `430/430` passed (`0/4` repairs) | CI 6/6 green; closed without merging (`2026-12-02T15:49:31Z`). Transcript: [`unattended-run-20261202-163221/`](benchmark/transcripts/unattended-run-20261202-163221/) |

*Note on test totals:* Run `#121` ran on top of PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120) and added reopen tests (`432`); Run `#122` branched from merged `main` (`d401d58`, without `#123`) and added idempotency tests (`430`). Additional `/issue-to-pr` executions from the benchmark track (`#105 -> #107` in [`s-autonomous`](benchmark/runs/s-autonomous/run-record.md) and `#106 -> #114` in [`h-autonomous`](benchmark/runs/h-autonomous/run-record.md)) are recorded under `docs/benchmark/runs/`.

## 4. Evaluation

### 4.1 What Worked Well

1. **Reliable unattended end-to-end execution across both runtimes:** All three demo runs (`#101 -> #108`, `#121 -> #123`, `#122 -> #124`) completed Stages 1-4 in `6-9` minutes with `0` human interventions, `0/4` QA repair attempts, green `dotnet format --verify-no-changes` and `git diff --check`, and green CI.
2. **Clean scope isolation and cross-stage documentation routing:** In all three runs (`e2e-issue-101/transcript.jsonl`, `unattended-run-20261202-133552/transcript.json`, `unattended-run-20261202-163221/transcript.json`), Stage 1 detected that `README.md` updates were outside Stage 2's `src/`/`tests/` write scope and routed them to Stage 4, producing cleanly separated `feat:`/`fix:`, `test:`, and `docs:` commits.
3. **Architecture & convention adherence:** In `#101` (`TodosController` -> `ITodoRepository.GetStatisticsAsync` implemented in both `InMemoryTodoRepository` and `SharedJsonFileTodoRepository`), `#121` (`POST /api/todos/{id}/reopen` with optimistic concurrency `404`/`409` `ProblemDetails`), and `#122` (idempotent `Complete` preserving `Version` and timestamps while keeping optimistic concurrency for open tasks), both implementers and `/review-pr` enforced `architecture.md` and `.editorconfig`.
4. **Autonomous recovery on minor path misses:** In `#121` (`unattended-run-20261202-133552/transcript.json`), Stage 2 initially attempted to read `src/UAI.ZeroVP.Data/Entities/TodoUpdateResult.cs`, immediately used `rg` to locate `src/UAI.ZeroVP.Data/Abstractions/TodoUpdateResult.cs`, and continued without human help.
5. **Non-intrusive C# PR review (`/review-pr`):** Both [`#123` review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/123#issuecomment-7350331263) and [`#124` review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/124#issuecomment-7350931683) verified layering, concurrency handling, and tests, posted a single structured summary, and left zero edits or GitHub review states.

### 4.2 What Failed & What Required Manual Fixes

Every item below is backed by a recorded transcript or PR:

1. **Chained shell commands denied in Claude Code `-p` mode (`e2e-issue-101/transcript.jsonl`, [`issue-to-pr-e2e-verification.md`](issue-to-pr-e2e-verification.md)):** Eight Bash calls were denied because subagents used `;`, `&&`, `|`, or unlisted utilities (`echo`, `grep`, `cat`, `ls`, `git -C`). Stage 3 failed twice to capture `dotnet test` exit status via `; echo "EXIT=$?"` and `| tail` before running the plain command and checking the `.trx` file, and the orchestrator's final `gh pr view 108` read-back was denied.
2. **Missing commit/PR attribution opt-out (`e2e-issue-101`, fixed in PR [#109](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/109) / inconsistent trailer in PR [#124](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/124)):** During `#101`, `.claude/issue-to-pr.settings.json` did not disable Claude Code attribution, requiring a temporary settings copy until PR [#109](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/109) committed `"includeCoAuthoredBy": false` and `"attribution": { "commit": "", "pr": "" }`. In VS Code Copilot run `#122` (`unattended-run-20261202-163221/transcript.json`), Stage 2 still explicitly added `-m "Co-authored-by: OpenAI <noreply@openai.com>"` to commits `86689f9` and `6e19d4e`, whereas `#121` (`dde3fea`, `cbf6991`) did not.
3. **In-repo transcript creation triggered `ERR_DIRTY_WORKING_TREE` (`docs/benchmark/unattended-run.md`, fixed in PR [#109](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/109) and PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120)):** Recording directly into `docs/benchmark/transcripts/` causes Stage 1's clean-tree check to abort. Manual workaround (now documented in `unattended-run.md`): record to `$env:TEMP` / `/tmp`, then copy and redact paths afterwards.
4. **VS Code Copilot skill & subagent discovery required dedicated migration (PR [#107](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/107), PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120)):** Prior to `#103` / PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120), early VS Code runs (`s-autonomous`, PR [#107](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/107)) failed twice in Stage 1 (`ERR_ISSUE_FETCH_FAILED`) because `tools:` used Claude names (`Read, Bash`) and needed temporary `.github/agents/` copies. PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120) unified discovery via `.github/skills/` + `.claude/agents/` synced by `scripts/sync-claude-skills.*`, plus documented chat reload and auto-approve requirements.
5. **Stale GitHub PR `baseSha` on stacked branches (PR [#123](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/123) vs PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120)):** Because `#121` was branched from `#103`'s unmerged branch (`6388c29`), merging PR [#120](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/120) (`d401d58`) left PR `#123` showing 29 changed files (`baseSha: 8b1df1e`) instead of 3. *Manual fix:* bouncing `gh pr edit 123 --base case-study` and back to `--base main` refreshed GitHub's `baseSha` to `d401d58` and narrowed the diff to 3 files (`README.md`, `TodosController.cs`, `TodosControllerUpdateTests.cs`).
6. **Windows PowerShell UTF-8 mangling in `gh pr create` / `gh pr comment` (PR [#124](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/124) body, [`#123` review](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/123#issuecomment-7350331263), [`#124` review](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/124#issuecomment-7350931683)):** Under Windows PowerShell default console encoding, non-ASCII characters piped to `gh` turned into `?` (e.g., `optimistick? soub??nost` in PR `#124` Notes, `AI Code Review ? PR #123` and `SOUL.md ?3` in both `/review-pr` comments).
7. **Redundant multi-copy rule reads in VS Code Copilot (`unattended-run-20261202-133552/transcript.json`, `unattended-run-20261202-163221/transcript.json`):** Because `rules/` is mirrored across `skills/`, `.claude/skills/`, and `.github/skills/`, Stage 2 read the same `architecture.md` and `repo-conventions.md` files from two or three copies in the same run.
8. **Baseline formatting and stage-handoff strictness (PR [#107](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/107), PR [#114](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/114)):** Earlier benchmark runs showed Stage 2 halting on unformatted baselines (`ERR_BASELINE_NOT_CLEAN`) and Stage 4 rejecting an incomplete Stage 1-3 summary (`s-autonomous` retried Stage 4 automatically once the full handoff payload was restored).

### 4.3 Lessons Learned & Possible Improvements

- **Keep `skills/` as the single editable source of truth with CI sync checks:** Maintaining identical copies under `.claude/skills/` and `.github/skills/` via `scripts/sync-claude-skills.*` and `skills-sync-check` lets both Claude Code and VS Code Copilot share one workflow without prompt drift, though future updates should instruct subagents to read `rules/` only from `skills/issue-to-pr/rules/` to avoid duplicate reads.
- **Add explicit single-command & UTF-8 CLI rules for Windows:** Updating `skills/issue-to-pr/rules/repo-conventions.md`, `release-pr.md`, and `csharp-reviewer.md` to require one command per Bash/PowerShell call (no `;`, `&&`, or pipes) and explicit `[System.Text.UTF8Encoding]::new($false)` temp files for `gh pr create --body-file` / `gh pr comment --body-file` would eliminate the Claude Code denials seen in `#101` and the `?` encoding corruption seen in `#123`/`#124`.
- **Standardize commit trailer policy across tools:** Explicitly forbidding `Co-authored-by:` trailers in `repo-conventions.md` section 2 (matching `.claude/issue-to-pr.settings.json`) prevents Copilot subagents from adding inconsistent attribution like in `#122`.
- **Always branch from merged `main`:** Running `/issue-to-pr` only after prerequisite PRs land on `main` avoids stale PR `baseSha` diffs like `#123` experienced after `#120` merged.
- **Permit read-only `gh pr view` in orchestrator settings:** Adding read-only `gh pr view` to `.claude/issue-to-pr.settings.json` (or confirming its output cleanly in Stage 4) avoids the final orchestrator denial observed in `#101`.

## 5. Post-Benchmark Remediation Runs (`#126`–`#137`)
 
Following the controlled 4-cell benchmark (`#67`), the team applied `/issue-to-pr` (VS Code Copilot Agent mode) and `/review-pr` sequentially to the post-benchmark C# and test remediation backlog. Raw transcripts are archived separately under `docs/benchmark/transcripts/remediation/` so the controlled `#67` benchmark metrics remain untouched.
 
| Wave | Issue | PR & Commits | C# Reviewer (`/review-pr`) | Duration | Test Result | Outcome & Transcript |
|---|---|---|---|---|---|---|
| Wave 1 | [#126](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/126) `0VP-T4-R1a` (`asOfUtc`/`userId` model binders) | [#143](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/143) (`370c9b8`..`4685ede`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/143#issuecomment-7415615254) (`approve`; 1 `major` on 8–9 fractional digits) | `00:09:00` (`2026-12-04 15:56:22`–`16:05:22 +01:00`) | `441 passed` | Follow-up precision fix added; merged (`2026-12-05T09:54:02Z`). Transcript: `remediation/issue-126/` |
| Wave 1 | [#128](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/128) `0VP-T4-R2` (Cancellation in persistence) | [#144](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/144) (`880107d`..`82a9378`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/144#issuecomment-7415949876) (`approve`; 2 `major` on shutdown timeout & early flush) | `00:05:32` (`2026-12-04 16:21:29`–`16:27:01 +01:00`) | `437 passed` | In-flight cancellation tests & 10 s timeout added; merged (`2026-12-05T10:15:44Z`). Transcript: `remediation/issue-128/` |
| Wave 1 | [#129](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/129) `0VP-T4-R3a` (Async JSONL logging) | [#145](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/145) (`d98f5c4`..`e0f1e3b`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/145#issuecomment-7416898441) (`approve`) | `00:06:41` (`2026-12-04 16:31:35`–`16:38:17 +01:00`) | `433 passed` | Bounded pending retry refined; merged (`2026-12-05T10:22:46Z`). Transcript: `remediation/issue-129/` |
| Wave 1 | [#134](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/134) `0VP-T4-R5` (Startup timestamp uptime) | [#146](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/146) (`90cef71`..`16e6753`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/146#issuecomment-7417324296) (`approve`, `No findings.`) | `00:04:46` (`2026-12-04 17:14:16`–`17:19:03 +01:00`) | `433 passed` | Merged (`2026-12-05T13:44:17Z`). Transcript: `remediation/issue-134/` |
| Wave 2 | [#127](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/127) `0VP-T4-R1b` (Null guards & 404 metadata) | [#147](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/147) (`61c40f7`..`92c7562`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/147#issuecomment-7436701328) (`approve`; 1 `major` on `Create(null)`) | `00:04:04` (`2026-12-05 11:40:58`–`11:45:02 +01:00`) | `477 passed` | Added `Create` null guard + test; merged (`2026-12-05T13:50:53Z`). Transcript: `remediation/issue-127/` |
| Wave 2 | [#130](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/130) `0VP-T4-R3b` (Async `IFileStorage`) | [#148](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/148) (`053bd3a`..`ef1b68e`) | [initial](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/148#issuecomment-7436875255) / [re-review](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/148#issuecomment-7436969169) (`changes-requested`) | `00:04:53` (`2026-12-05 11:53:49`–`11:58:43 +01:00`) | `474 passed` | Switched to `FileOptions.WriteThrough` + root-path/cleanup fixes; merged (`2026-12-05T14:18:08Z`). Transcript: `remediation/issue-130/` |
| Wave 2 | [#136](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/136) `0VP-T4-R7` (Options `ValidateOnStart`) | [#149](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/149) (`632ac1c`, `8c14ee1`) | [initial](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/149#issuecomment-7437243325) (`changes-requested`) → [re-review](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/149#issuecomment-7437288430) (`approve`, `No findings.`) | `00:12:41` (`2026-12-05 12:16:44`–`12:29:25 +01:00`) | Passed after fix | Stage 2 hit missing `Microsoft.Extensions.Options` package (`CS0234`, out of Stage 2 scope); package + startup tests added manually; merged (`2026-12-05T14:06:01Z`). Transcript: `remediation/issue-136/` |
| Wave 3 | [#135](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/135) `0VP-T4-R6` (`DueAtUtc` on `PUT` + offsets) | [#150](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/150) (`2b3ca2e`..`2968ea5`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/150#issuecomment-7439534538) (`approve`; 1 `minor` test summary) | `00:12:04` (`2026-12-05 15:09:49`–`15:21:54 +01:00`) | `496 passed` | Stage 3 halted on read-only `dotnet format --verify-no-changes` scope rule; docs/PR/minor fix completed manually. Transcript: `remediation/issue-135/` |
| Wave 3 | [#131](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/131) `0VP-T4-R3c` (Async streams in `SharedJsonFileTodoRepository`) | [#151](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/151) (`1821bde`, `8dea5c9`) | [review comment](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/151#issuecomment-7439830477) (`approve`, `No findings.`) | `00:05:38` (`2026-12-05 15:26:42`–`15:32:20 +01:00`) | `504 passed` | Stage 3 halted on read-only `dotnet format --verify-no-changes` scope rule; PR opened manually (rule fixed in [#152](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/152)). Transcript: `remediation/issue-131/` |
| Wave 3 | [#132](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/132) `0VP-T4-R3d` (Atomic `InMemoryTodoRepository` & `Task` semantics) | [#153](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/153) (`d39f356`..`97fd519`) | [initial](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/153#issuecomment-7439958906) → [final](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/153#issuecomment-7440194382) (`approve`, `No findings.`) | `00:06:40` (`2026-12-05 15:44:21`–`15:51:01 +01:00`) | `502 passed` | Stage 3 halted on same `dotnet format` scope rule; PR + 3 review follow-up fixes (reader overlap, atomic seed check, enumeration cancellation) completed. Transcript: `remediation/issue-132/` |
| Wave 4 | [#133](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/133) `0VP-T4-R4` (Shared JSON hardening: corruption preservation, backup dedup, fail-fast access denial, health check, duplicate-ID handling) | [#155](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/155) (`f3b7bbc`, `ff29ff0`, `9bc0cd9`) | *TBD — pending `/review-pr`* | `00:05:51` (`2026-12-06 10:54:13`–`11:00:04 +01:00`) | `541 passed` | `dotnet format`/build verified; branch pushed, PR opened (`Closes #133`). *TBD — merge timestamp after review & merge.* Transcript: `remediation/issue-133/` |
| Wave 5 | [#137](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/issues/137) `0VP-T4-R8` (Standardize source/test text to English) | [#159](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/159) (`92080bf`, `3a4ea34`) | *TBD — pending `/review-pr`* | `00:11:35` (`2026-12-06 19:54:00`–`20:05:35 +01:00`) | `584 passed` | Czech source & test text translated to English; branch pushed, PR opened (`Closes #137`). *TBD — merge timestamp after review & merge.* Transcript: `remediation/issue-137/` |
 
### Additional Manual & Pipeline Follow-Up PRs
- **[#142](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/142) (`#139` / `0VP-T4-R10`):** Tightened agent tool rules, permissions, `.trx` grep parsing, and UTF-8 CLI handling prior to Wave 1 (`merged 2026-12-04T14:47:47Z`).
- **[#152](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/152):** Allowed read-only `dotnet format UAI.ZeroVP.sln --verify-no-changes` in Stage 3 (`qa-self-healing.md`) after `#135`, `#131`, and `#132` halted on `ERR_TOOL_OUT_OF_SCOPE`.
- **[#154](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/154):** Addressed non-blocking human review follow-ups from `#144`, `#146`, and `#149` (shutdown persistence timeout logging, eager `IInstanceIdentity` startup resolution, boundary & `appsettings.json` startup tests).

### 5.1 Additional Manual & Pipeline Follow-Up PRs

- **[#142](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/142) (`#139` / `0VP-T4-R10`):** Tightened agent rules, tool permissions, `.trx` grep parsing, and PowerShell UTF-8 CLI handling prior to Wave 1 (merged `2026-12-04T14:47:47Z`).
- **[#152](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/152):** Allowed read-only `dotnet format UAI.ZeroVP.sln --verify-no-changes` in Stage 3 (`qa-self-healing.md`) after `#135`, `#131`, and `#132` halted on `ERR_TOOL_OUT_OF_SCOPE` (merged `2026-12-05T21:04:05Z`).
- **[#154](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/154):** Addressed non-blocking human review follow-ups from `#144`, `#146`, and `#149` - bounded shutdown flush timeout logging, eager `IInstanceIdentity` resolution, and startup options tests (merged `2026-12-06T09:17:13Z`).
- **[#157](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/157):** Addressed persistence/reliability follow-ups from `#148`, `#151`, `#153`, and `#155` - corruption backup failure logging and bounded backoff, stack-trace preservation, and lock-contention/batch concurrency tests (merged `2026-12-06T16:21:53Z`).
- **[#158](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/158):** Addressed API/converter/startup test follow-ups from `#147`, `#150`, and `#154` - null-body helper extraction, lowercase `z` offset support, and startup assertion strengthening (merged `2026-12-06T16:28:26Z`).

### 5.2 Key Operational Findings from Production Remediation

1. **Why `/review-pr` remains separate and read-only outside the `/issue-to-pr` commit loop (`SOUL.md` §3):** Keeping code generation (`/issue-to-pr`) decoupled from read-only review (`/review-pr`) and human merge decisions avoids self-certifying feedback loops and infinite auto-fix churn on non-blocking style nits. `/review-pr` evaluates the finished PR diff against `architecture.md` cleanly and leaves targeted follow-ups to the team.
2. **Fail-closed tool boundaries behave safely in practice:** When tasks crossed into `.csproj` NuGet changes (`#136` `CS0234`) or hit an overly narrow Stage 3 format allow-list (`#135`, `#131`, `#132`), agents halted with structured errors (`ERR_TOOL_OUT_OF_SCOPE`) instead of loosening constraints or rewriting project files silently - enabling a permanent workflow fix (`#152`).
3. **AI review + human review are complementary:** `/review-pr` consistently caught binding layer/async/coverage gaps (`#143` precision, `#148` sync copy I/O, `#149` formatting, `#155` sync health check and missing weekly 409 test), while human reviewers caught subtle concurrency/timeout edge cases and prioritized which follow-ups merited dedicated PRs (`#154`, `#157`, `#158`).
