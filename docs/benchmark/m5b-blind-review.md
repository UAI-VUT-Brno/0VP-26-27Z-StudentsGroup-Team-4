# M5b: blind rubric review of the four benchmark diffs

Part of the benchmark ([`methodology.md`](methodology.md) section 4, M5b).
Issue #56, follow-up #67. The per-criterion scores are in the `M5` section of
each `runs/<run-id>/run-record.md`.

## 1. Procedure

- Two reviewers, Rostislav (Reviewer 1) and Vojtěch (Reviewer 2), scored
  the final diff of each run independently. Reviewer 1 wrote his review
  himself.
- The diffs were taken from the pull requests (`gh pr diff`), which contain
  neither branch names nor commit messages, and were labelled `A` to `D` in a
  random order. The key was applied after both reviews were finished.
- Scale and criteria as in the methodology: 0 (violated), 1 (partly), 2 (fully
  met) for each of five criteria, maximum 10, based on
  `skills/issue-to-pr/rules/architecture.md` (sections 2-6) and
  `repo-conventions.md`.
- Where the totals differ by at most 2 points, the agreed value is the mean of
  the two reviewers. Diff A differs by 4 points and was resolved by discussion
  (section 3).

## 2. Key and totals

| Label | Run | PR | Reviewer 1 | Reviewer 2 | Agreed | Agreed without Minimality (max 8) | Difference |
|-------|-----|----|:---:|:---:|:---:|:---:|:---:|
| A | `h-autonomous` | #114 | 4 | 8 | 6 | 6 | 4 |
| B | `s-copilot` | #66 | 9 | 9 | 9 | 8 | 0 |
| C | `s-autonomous` | #107 | 8 | 7 | 7.5 | 7.5 | 1 |
| D | `h-copilot` | #92 | 10 | 9 | 9.5 | 7.5 | 1 |

## 3. Diff A: agreed values

The reviewers scored 1 on four criteria (Reviewer 1) and 2 on the same
criteria (Reviewer 2). The agreed values and the reasons:

| Criterion | Agreed | Reason |
|-----------|:---:|--------|
| Layers and repository contract | 2 | The direction DTO -> Data -> API is respected and `Clone()` is updated. The missing `required` and the unchanged `AddSeedItem` follow from the optional `userId`, which the issue text allows (it only says that the identifier is a string for now) and which the original solution (PR #24) also chose. It is not a layering defect. |
| API conventions and `ProblemDetails` | 1 | No input constraint on `userId` (empty and whitespace values are accepted) and `UAI.ZeroVP.API.http` was not updated. Partly met, because the optional design makes validation less necessary. |
| Idiomatic C# | 2 | The reformatting of 14 existing test files comes from the formatting commit of the starting state (see the run record), not from the pipeline, so it is not scored against the run. English XML comments in otherwise Czech-commented files are a minor inconsistency. |
| Tests cover acceptance criteria | 1 | The tests are not weakened and cover `Clone()`, `ToEntity()`, `ApplyTo()` and controller create and update. Missing: a dedicated `ToDto` test for `UserId` and a controller-level test that `PUT` without `UserId` keeps the value. |
| Minimality and commit hygiene | 0 | Both reviewers scored 0 (tool setup files in the diff and a stray `README.md` line). See section 5. |

Total 6, which equals the mean of the two reviewers (4 and 8).

## 4. Reviewer 1: written justification (condensed)

- **A** (`h-autonomous`): `UserId` is not `required` and the seed items were not
  updated; no input constraints and no `.http` update; reformatting of 14
  existing test files; the diff has 46 files and 7,492 lines, of which about
  6,930 lines are tool setup files; stray `Documentation: skipped` line in
  `README.md`.
- **B** (`s-copilot`): both repository implementations updated, correct route
  and `ProblemDetails`, `TimeProvider`, thorough unit and API tests. Minor:
  `asOfUtc` without an offset is not rejected with 400. The diff contains
  benchmark records and a change of the metrics script.
- **C** (`s-autonomous`): same quality as B with an explicit strict parsing of
  `asOfUtc` (400 for a value without an offset). Minor: `.http` not updated;
  the HTTP tests do not cover the boundary and the priority tie-break. The diff
  contains about 20 files of tool setup and the stray `README.md` line.
- **D** (`h-copilot`): `required string UserId` in the entity,
  `[Required(AllowEmptyStrings = false)]` on the create request, seed item
  updated, mapper and tests complete; 436 lines in 20 related files.

## 5. Limits of the review

- **The blinding is incomplete.** The diffs of A and C contain tool setup files
  (`.claude/`, `.github/`, `skills/issue-to-pr/`) and a stray `README.md` line
  that point to the autonomous workflow. The reviewers had possibly seen parts
  of the run records beforehand (for example during the review of PR #115). The
  team judges the effect to be small, but it cannot be measured.
- **Minimality measures the scope of the pull request, not the approach.** The
  scores 0, 1, 0, 2 of both reviewers follow the setup files and benchmark
  records in the diffs, which come from the benchmark setup. The totals without
  this criterion (maximum 8) are given in section 2 and in the technical
  report.
- Two reviewers and four diffs: the scores are indicative only.
