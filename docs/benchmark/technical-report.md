# Technical Report: Autonomous Issue-to-PR Workflow vs Interactive Copilot

Issues: #56 (0VP-T4-20) and #67 (0VP-T4-F01). Repository: `UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4`.

> **Status of this document.** Complete. Sections 1-3 describe the implemented
> workflow, sections 4-6 report the measured results. Every number comes from
> the run records in `docs/benchmark/runs/` or from the blind review in
> [`m5b-blind-review.md`](m5b-blind-review.md); nothing is estimated except
> where a value is labelled as an estimate.

## 1. Goal and scope

The team built `/issue-to-pr`, a skill that turns a GitHub issue into an
opened pull request without a human hand-off. This report evaluates that
autonomous workflow against GitHub Copilot used interactively in VS Code, on
two issues: the confirmed historical issue 0VP-T3-10 / 0VP-T3-13 (issue H) and
one newly assigned synthetic issue (issue S, [`synthetic-issue.md`](synthetic-issue.md)).

Five metrics are compared: Total Time to PR, Human Interventions, First-Attempt
Pass Rate, Self-Healing Efficiency, and C# Code Quality and Style (including
`.editorconfig` adherence). Definitions and measurement rules are in
[`methodology.md`](methodology.md) section 4. The standalone unattended-run
transcript is a separate artifact (see [`unattended-run.md`](unattended-run.md))
and is not part of the benchmark numbers.

## 2. Architectural design

### 2.1 Pipeline

`/issue-to-pr <ref>` is handled by an orchestrator (`skills/issue-to-pr/SKILL.md`)
that does only two things: parse and validate the issue reference, and hand
control to four subagents in a fixed order.

```text
/issue-to-pr <ref>
   |  parse + validate (number > 0, right repo, issue exists)
   v
Stage 1  Architect/Planner   read issue, parse plan, create branch
   v
Stage 2  C# Implementer      code bottom-up (DTO -> Data -> API -> tests), commit
   v
Stage 3  QA/Self-Healing     dotnet test, bounded repair loop, one commit per repair
   v
Stage 4  Release/PR          sync documentation, whitespace gate, push, open PR
```

Each stage returns a structured result with `status: ok | failed`. A `failed`
status stops the pipeline at that stage and surfaces the reason; the
orchestrator never skips a stage and never fabricates a successful result.

### 2.2 Stage responsibilities and tool scopes

| Stage | Agent | May write | Notable tools | Forbidden |
|-------|-------|-----------|---------------|-----------|
| 1 | Architect/Planner | git metadata only (one new branch) | `gh issue view`, `git status`, `git checkout -b` | any file edit, push, PR |
| 2 | C# Implementer | `src/`, `tests/` | file edit, `dotnet build`, `dotnet format --include <own files>`, `git add <explicit paths>`, `git commit` | running the test suite, branch changes, push, `gh` |
| 3 | QA/Self-Healing | `src/`, `tests/` | `dotnet test`, `dotnet format --include <own files>`, path-scoped `git commit` | branch changes, history rewriting, push, `gh`, edits outside `src/` and `tests/` |
| 4 | Release/PR | `docs/` and `README.md` only | `git diff --check origin/main...HEAD`, `git push --set-upstream origin <branch>`, `gh pr create` | any `dotnet` command, opening files under `src/` or `tests/` (code is seen only as diff output), force push, other `gh` commands |

### 2.3 Design principles

- **Least privilege per stage.** Every agent file has a strict allow-list table.
  Anything outside it ends the stage with `ERR_TOOL_OUT_OF_SCOPE` instead of
  a workaround ("fail closed"). The allow-list is prompt-level; the agent files
  also show an equivalent permission configuration for hard enforcement.
- **Single source of truth.** Branch names, commit format and PR format live
  only in `rules/repo-conventions.md`; layer rules and the definition of done
  live in `rules/architecture.md`. Agents reference these files and never
  define divergent variants. `skills/` is the source; `.claude/skills/` is a
  generated copy kept in sync by `scripts/sync-claude-skills.ps1`.
- **Lazy context loading.** Only `SKILL.md` is always loaded. Subagent prompts,
  rules and prompt fragments are read by the stage that needs them, which
  keeps each stage's context small and focused.
- **Layered quality gates.** Normalise (`dotnet format --include <own files>`),
  build, verify formatting (`--verify-no-changes`), run the CI test command
  (`--filter "Category!=Performance"`), then a whitespace gate over the whole
  branch (`git diff --check origin/main...HEAD`) before anything is pushed.
  The gates mirror the CI workflow, so a green run here predicts a green CI.
- **Auditable history.** The Implementer commits production code and tests
  separately; QA commits each repair on its own; Release commits documentation
  separately. Staging always uses explicit paths (never `git add .` or `commit -a`),
  and history is never rewritten, so a failed or surprising change can be traced
  to the stage and attempt that made it.

## 3. Prompt engineering and failure-handling techniques

| Technique | Where | Why it helps |
|-----------|-------|--------------|
| Locale-independent parsing: only exit codes, diagnostic ids, file paths and TRX fields are used; message text is never parsed | `prompts/failure-parsing.md` section 1 | .NET tools print in the system language (for example Czech), so keywords such as "Failed" are unreliable |
| Failure fingerprints `<id or test FQN> \| <file>` without line numbers | `failure-parsing.md` section 4 | Lets the agent tell "fixed", "new" and "unchanged after my fix" apart even when a fix shifts line numbers |
| Progress check between attempts: an unchanged fingerprint means the last fix did not work and must not be repeated | `qa-self-healing.md` step 3 | Prevents repeating the same failed repair until the budget is gone |
| Bounded repair loop: at most 4 QA repair attempts, at most 3 attempts per build or format failure in the Implementer | agent files | Guarantees termination and a complete failure report instead of an endless loop |
| One root cause per attempt, smallest possible change, fix compile errors before test failures in cascade order | `qa-self-healing.md` step 4, `failure-parsing.md` section 2.5 | Keeps repairs reviewable and avoids fixing symptoms of a cascade |
| Explicit list of forbidden shortcuts: skipping or deleting tests, weakening assertions, suppressing diagnostics, blanket `try/catch`, sleeps, project-file edits | `qa-self-healing.md` step 4 | Counters the most likely way an LLM "turns the build green" without fixing anything |
| Exception type to first hypothesis table | `failure-parsing.md` section 3.2 | Gives the model a prior for where the defect usually is (production code or test) |
| Early exit on out-of-scope failures (`NU####`, `MSB####`, environment errors such as a port in use) without consuming a repair attempt | `qa-self-healing.md` step 3 | Separates code defects from environment problems that no code change can fix |
| Zero discovered tests is a failure, not a pass (`ERR_NO_TESTS_RUN`) | `qa-self-healing.md` step 2 | Closes the "nothing ran, so nothing failed" loophole |
| Safe-start checks (right branch, clean index) before every stage | all agents, step 1 or 2 | Detects stale state from an earlier run; agents cannot unstage or switch branches, so they stop and report |
| Documentation-sync decision table with a skip path: only public contract, configuration or workflow changes trigger a doc edit, and only facts visible in the diff may be written | `release-pr.md` steps 2-3 | Prevents invented documentation and needless churn |
| Range-based whitespace gate `git diff --check origin/main...HEAD` | `release-pr.md` step 4 | A bare `git diff --check` only inspects uncommitted changes and would pass on a committed branch |
| Structured output contracts with stable error codes (`ERR_*`) and a final report that is always produced | all agents, section 5-6 | Makes failures machine-readable for the orchestrator and easy to analyse in this benchmark |

## 4. Benchmark results

All values come from `docs/benchmark/runs/<run-id>/run-record.md` and
`metrics.json`. One run per cell: indicative, not statistical. Both autonomous
runs executed `/issue-to-pr` in GitHub Copilot in VS Code, not in Claude Code,
and the underlying model was not pinned (section 4.4 and
[`methodology.md`](methodology.md) section 9).

### 4.1 Runs compared

| Run id | Issue | Approach | Tool and model | PR |
|--------|-------|----------|----------------|----|
| `h-copilot` | H: 0VP-T4-10 (#15) | B, interactive Copilot | VS Code 1.146.0, Copilot Agent mode, GPT-6 | #92 |
| `h-autonomous` | H replica (#106) | A, `/issue-to-pr` | VS Code 1.148.0, Copilot Agent mode, Allow all, GPT-6 Luna | #114 |
| `s-copilot` | S: overdue todos (#65) | B, interactive Copilot | VS Code 1.146.0, Copilot Agent mode, Claude Sonnet 5.5 | #66 |
| `s-autonomous` | S replica (#105) | A, `/issue-to-pr` | VS Code 1.147.0, Copilot Agent mode, Allow all, GPT-6 Luna | #107 |

### 4.2 Results

| Metric | H / Copilot | H / Autonomous | S / Copilot | S / Autonomous |
|--------|-------------|----------------|-------------|----------------|
| M1 Total Time to PR | 00:25:47 | 00:07:12 | 00:23:07 | 00:08:52 |
| M1 active human time (B) | under 1 min (estimate) | none | under 1 min (estimate) | none |
| M2 Human Interventions | 4 (1 answer, 3 approvals) | 0 | 6 (approvals) | 0 |
| M3 First-Attempt Pass | yes | yes | yes | yes |
| M4 Self-Healing (`F0 / R`) | n/a (F0 = 0) | n/a (F0 = 0) | n/a (F0 = 0) | n/a (F0 = 0) |
| M5a violations FINALNEWLINE / ENDOFLINE / CHARSET / WHITESPACE | 13 / 177 / 13 / 0 | 0 / 178 / 0 / 0 | 1 / 0 / 1 / 0 | 1 / 0 / 1 / 0 |
| M5a files clean / checked | 6 / 20 | 10 / 11 | 9 / 10 | 8 / 9 |
| M5a `dotnet format --verify-no-changes` | fail (inherited findings) | pass | pass | pass |
| M5b blind rubric, agreed (max 10) | 9.5 | 6 | 9 | 7.5 |
| M5b without Minimality (max 8) | 7.5 | 6 | 8 | 7.5 |
| Tests green at the end | 85 / 85 | 85 / 85 | 338 / 338 | 339 / 339 |

Per approach: the first-attempt pass rate is 2/2 for Copilot and 2/2 for the
autonomous workflow. Copilot needed 10 interventions in total (9 approvals and
1 answer), the autonomous workflow none.

### 4.3 Interpretation

**Time.** The autonomous runs reached a PR in 7 and 9 minutes, the Copilot runs
in 26 and 23 minutes. The gap is real but largely structural. In `h-copilot`
the first verification passed five minutes after the start; the record
attributes the time until the commits at 15:50 to reviewing the diff, a
`dotnet format` check, asking an external chat assistant for the git commands
and the PR text, and preparing the commits, and the PR followed at 15:55. In
`s-copilot` all six approvals fall into the first four minutes of a 23-minute
run. The pipeline performs the commit and PR steps itself. The operator
estimates the active human time of both Copilot runs at under one minute, so
M1 mostly measures how the PR is prepared, not how fast the code is written.

**Interventions.** Nine of the ten Copilot interventions were tool-call
approvals. The one answer (whether `UserId` is required) steered the design.
The autonomous runs needed none, but that is partly a result of the Allow-all
setting, not only of the workflow. For the unstructured issue H (two
sentences) the autonomous workflow did not ask and chose an optional `userId`,
as the original solution did.

**Self-healing.** Not exercised. All four first verifications were green
(M3 = 4/4), so `F0 = 0` and `R = 0` everywhere, and the three demo runs in
[`../issue-to-pr.md`](../issue-to-pr.md) also needed 0 of 4 repairs. This report
makes no claim about convergence, repair cost or forbidden shortcuts. The only
recoveries seen happened at orchestration level: a restart of Stage 2
(`h-autonomous`) and a retry of Stage 4 (`s-autonomous`), both made by the
orchestrator.

**Style.** Every changed `.cs` file was clean in all four runs. The remaining
M5a findings are inherited from the baseline (`FINALNEWLINE` and `CHARSET` in
`README.md` and in the unformatted H baseline) or are a CRLF checkout artifact
(`ENDOFLINE` 177 and 178 in `README.md`). `h-copilot` fails `dotnet format` on
findings that are almost all inherited (baseline 35 / 15 / 15, after the run
36 / 13 / 13; the one extra whitespace finding was not traced). On S, Copilot
without the rule files also passed, so the data do not show that the explicit
rules improved `.editorconfig` adherence.

The agreed M5b scores are 9.5 (`h-copilot`), 9 (`s-copilot`), 7.5
(`s-autonomous`) and 6 (`h-autonomous`). The Minimality criterion mostly
reflects the scope of the PR diff (tool setup files in the autonomous diffs,
benchmark records in `s-copilot`), so the scores without it are given as well.
Without it the approaches are practically equal on S (8 against
7.5), while on H the autonomous run is lower (6 against
7.5): it chose an optional `userId` without input constraints, did not
update `UAI.ZeroVP.API.http`, and its tests lack a `ToDto` test and a test that
`PUT` keeps the `UserId`. With one run per cell this can be noise or a
consequence of the underspecified issue; the data cannot separate the two.

### 4.4 Threats to validity

Details are in [`methodology.md`](methodology.md) section 9 and
[`m5b-blind-review.md`](m5b-blind-review.md) section 5.

- One run per cell and two issues: no statistical claim.
- The model is confounded with the approach and differs between the two
  Copilot runs (Claude Sonnet 5.5, GPT-6, GPT-6 Luna).
- The starting states differ: the autonomous runs have three preparation
  commits, and `h-autonomous` additionally a formatting commit.
- The autonomous runs used Allow all in VS Code, where the deny-list of the
  settings file is not enforced. Earlier failed attempts of the autonomous runs
  are not part of M1.
- The Copilot runs include an external chat assistant for the git commands and
  the PR text; the active human time is an estimate.
- All four runs were operated by the same person.
- The blind review is incomplete: the autonomous diffs contain setup files
  that reveal the approach, and the reviewers possibly had partial prior knowledge of the runs.

## 5. Edge cases, failure modes and model limitations

### 5.1 Designed failure modes

These are handled by the specification (design analysis, not observed behaviour).

| Situation | Detection | Behaviour |
|-----------|-----------|-----------|
| Malformed reference, `0`, two numbers | Orchestrator input rules | `ERR_INVALID_REFERENCE`, nothing starts |
| URL of another repository | Orchestrator, owner/repo compare | `ERR_WRONG_REPO`, the number is not used silently |
| Issue missing / already closed | Orchestrator existence check | `ERR_ISSUE_NOT_FOUND` / explicit confirmation requested |
| Dirty working tree or existing branch | Stage 1 `git status --porcelain`, `git branch --list` | `ERR_DIRTY_WORKING_TREE` / `ERR_BRANCH_ALREADY_EXISTS`, no branch created |
| Issue without structured sections | Stage 1 parser | Goal taken from the whole body, warning `NO_STRUCTURED_SECTIONS_FOUND`, stage continues |
| Build or format check keeps failing | Stage 2, 3 attempts | `ERR_BUILD_FAILED` / `ERR_FORMAT_CHECK_FAILED`, nothing committed |
| Tests fail after 4 repairs | Stage 3 | Stops, lists every unresolved failure; nothing is pushed |
| Port in use, process start timeout (`Category=MultiProcess` tests) | Stage 3 failure parsing | `ERR_OUT_OF_SCOPE_FAILURE`, no attempt consumed |
| No tests discovered | Stage 3 | `ERR_NO_TESTS_RUN` |
| Whitespace errors outside `README.md` and `docs/` | Stage 4 whitespace gate | `ERR_DIFF_CHECK_FAILED`, nothing pushed |

### 5.2 Weak points found by analysing the design

These are risks identified from the specification and the repository state. They
should be confirmed or refuted by the runs.

- **Prompt-level enforcement.** The `tools:` lines and allow-list tables are
  instructions, not a sandbox. Without the client permission configuration a
  model can still call a forbidden command.
- **Green does not mean complete.** Performance tests are excluded from the
  loop (same filter as CI), so a green Stage 3 says nothing about them.
- **Fixing the test instead of the code.** The rules allow editing a defective
  test, which is exactly the shortcut the loop must not abuse. The
  forbidden-shortcuts list mitigates this but relies on the model's judgement.
- **Final-newline blind spot.** `git diff --check` does not report a missing
  final newline, so the Release stage's whitespace gate cannot catch it. Three
  files under `skills/issue-to-pr/` had this defect (cleaned before the
  benchmark). The Implementer's `dotnet format` normalisation covers `src/` and
  `tests/` only.
- **Prompts to a human inside an "autonomous" run.** A closed issue triggers a
  confirmation request; an unregistered skill or subagent (open items in
  `SKILL.md` section 8) or an untracked `.claude/` copy (treated as a dirty tree
  by Stage 1) stops the pipeline before any work happens.
- **Documentation language and style.** The Release agent keeps the language of
  the file it edits, while the team convention for new documents is English;
  mixed-language diffs are possible.
- **Stale copies.** `.claude/skills/` is generated; editing it by hand or
  forgetting to sync makes the run use outdated prompts.

### 5.3 Observed failures and model limitations

Every row was seen in a recorded run or pull request; nothing is generalised
from a single occurrence.

| Run | Stage | Symptom | Root cause | Resolution / mitigation | Designed or new failure mode |
|-----|-------|---------|------------|-------------------------|------------------------------|
| `h-autonomous` | 2 | Stage 2 stopped on its first try without changes | The orchestrator asked it to read a generated agent file outside its allow-list | The orchestrator restarted Stage 2 under the same agent; no human involved | Fail-closed behaviour as designed; the orchestrator instruction is new |
| `h-autonomous` | 4 | The PR description admits gaps ("build status not provided", "attempt limit not provided") | Incomplete hand-off of the verification summary between stages | Not repaired in the run; the PR was created | New |
| `s-autonomous` | 4 | Stage 4 refused to work on its first try | The orchestrator passed a summary without the required fields | The orchestrator restored the plan and verification data and retried Stage 4 only | Fail-closed as designed; the incomplete hand-off is new |
| `s-autonomous` | 2-4 | `Read` failed repeatedly with "Path does not exist" | A letter with a caron in the clone path was written as a Cyrillic look-alike | Recovered on its own | New (model limitation) |
| `h-autonomous`, `s-autonomous` | 4 | A stray `Documentation: skipped - no public contract or configuration change` line in `README.md` (reported by Reviewer 1 for diffs A and C) | Not analysed; it looks like the skip-path text of the Release stage written into the file | Not resolved in the runs | New |
| Earlier attempts of `h-autonomous` (not counted as runs) | 1-2 | Failed closed: wrong clone (twice, the second time with an existing branch), `ERR_TOOL_OUT_OF_SCOPE`, `ERR_BASELINE_NOT_CLEAN` | Operator errors; Stage 2 refuses a baseline that fails `dotnet format --verify-no-changes` | A formatting commit was added to the starting state | Designed (`ERR_BASELINE_NOT_CLEAN`, existing branch) |
| Earlier attempts of `s-autonomous` (not counted) | 1 | `ERR_ISSUE_FETCH_FAILED` | The subagent had no command tool: `tools:` used Claude Code names (`Read, Bash`), Copilot expects aliases | Copilot-format agents in the starting state, unified later in #120 | New (portability) |
| `s-copilot`, `h-copilot` | - | Commit subjects with the literal `#<n>` (`s-copilot`); commits and PR made by hand with an external assistant | Operator mistake and manual workflow of approach B | Subjects reworded before the review | Operator error, not of the tool |
| Demo runs #101, #121, #122 (see [`../issue-to-pr.md`](../issue-to-pr.md) section 4.2) | 2-4 | Eight chained shell commands denied in Claude Code `-p` mode; a `Co-authored-by` trailer in one Copilot run; `?` instead of non-ASCII characters in `gh pr create` and `gh pr comment` bodies on Windows PowerShell | Commands outside the allow-list; no trailer rule in `repo-conventions.md`; console encoding | Attribution setting fixed in #109; the rest see section 6 | New |

Status of the weak points from section 5.2:

| Weak point | Evidence from the runs | Status |
|------------|------------------------|--------|
| Prompt-level enforcement | VS Code does not enforce the deny-list and the autonomous runs used Allow all. No forbidden command was observed; an isolated subagent test refused a field outside its allow-list | Confirmed as a risk, not triggered |
| Green does not mean complete | Performance tests stay excluded as designed; nothing observed | Not tested |
| Fixing the test instead of the code | No repair happened | Not tested |
| Final-newline blind spot | The runs changed `README.md`, which lacked a final newline, and neither gate reported it (the same inherited finding is in `s-copilot`); fixed in the repository by #81 | Confirmed |
| Prompts to a human inside an autonomous run | Unregistered or mis-typed subagents stopped earlier attempts before any work; no confirmation prompt, because the replica issues were open | Confirmed (setup failures) |
| Documentation language and style | Not assessed beyond the stray `README.md` line | Not tested |
| Stale copies | Rule files were read from two or three copies in the demo runs; no outdated-copy failure was recorded | Partly observed |

## 6. Conclusions and follow-ups

**What the data support.**

- In the tested configuration the autonomous workflow produced a PR on both
  issues without any human action after the prompt, in 7 and 9 minutes against
  23 and 26 minutes for interactive Copilot, with a green first verification in
  all four runs. Three further unattended runs (#101, #121, #122) repeated this
  with 0 interventions and green CI; `/review-pr` approved #123 and #124 and
  #108 was verified manually.
- Changed C# files were `.editorconfig`-clean in all four runs; the remaining
  findings are inherited or caused by checkout settings.

**What the data do not support.**

- Any statement about self-healing efficiency: it was never triggered.
- A ranking of code quality: M5b is mixed (Copilot higher on H, equal on S
  without Minimality), based on one run per cell, different models and
  different starting states.
- An explanation of the time gap beyond the PR-preparation step, or a claim
  that the rule files improved style.
- Anything about Claude Code in the benchmark: only the E2E run #101 used it,
  outside the benchmark.

**Changes suggested by the observations.**

1. Validate the required fields of the hand-off before starting Stage 4
   (`h-autonomous`, `s-autonomous`).
2. Never write the skip-path text of the Release stage into project files
   (diffs A and C).
3. For issues without structure, state the assumptions (for example optional
   or required `userId`) in the PR body.
4. One command per shell call, UTF-8 temp files for `gh --body-file`, and no
   `Co-authored-by` trailer (#101, #123, #124).
5. Read the rule files from a single copy and keep both Claude Code names and
   Copilot aliases in `tools:`.
6. Consider the `.http` file in the implementer checklist when an endpoint
   changes (a single observation in `h-autonomous`).

**Open items.**

- Hard enforcement of the permission deny-list in VS Code; branch protection on
  `main` (#85) is the main safeguard.
- Evaluate self-healing with injected faults in a separate, clearly labelled
  experiment, and repeat the benchmark with a pinned model and more than one
  run per cell.
- Subagent registration, the committed `.claude/` and `.github/skills/` copies
  and the CI check of the synchronised copies were completed in #68 and #103.

## Appendix: reproduction

```text
docs/benchmark/methodology.md       definitions and procedure
docs/benchmark/synthetic-issue.md   text of issue S
docs/benchmark/unattended-run.md    standalone transcript, pre-flight checklist
docs/benchmark/transcripts/         archived unattended runs
docs/benchmark/m5b-blind-review.md  blind rubric review of the four diffs
scripts/collect-run-metrics.ps1     objective metrics of a finished run
docs/benchmark/runs/<run-id>/       per-run records and metrics.json
```

## Appendix: Post-Benchmark Production Remediation (`#126`–`#137`)

After the 4-cell benchmark (`#67`), the team applied `/issue-to-pr` and `/review-pr` sequentially across the
post-benchmark remediation backlog (`#126`–`#137`). Those runs are documented separately in
[`docs/issue-to-pr.md`](../issue-to-pr.md#5-post-benchmark-remediation-runs-126137) and archived under
`docs/benchmark/transcripts/remediation/` without altering the controlled `#67` benchmark tables, metrics, or `M5b` scores above.

> For the full project architecture, API overview, human vs. agent Git/PR attribution, and defense Q&A, see [../final-project-report.md](../final-project-report.md).
