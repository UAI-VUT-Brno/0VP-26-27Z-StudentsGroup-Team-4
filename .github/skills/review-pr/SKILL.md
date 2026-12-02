---
name: review-pr
disable-model-invocation: true
description: >
  Reviews an already-open pull request in this repository for code quality,
  layering and test coverage, and posts exactly one structured review comment
  on it. Triggered by the /review-pr slash command. Parses and validates the
  PR reference supplied by the user using the same accepted forms as
  /issue-to-pr, then hands control to the csharp-reviewer subagent. Read-only
  on the repository and on git: it never edits a file, never commits, never
  pushes, and never changes the PR's review/merge state. Its only write
  action is one `gh pr comment`.
---

# /review-pr — Orchestrator Skill

## 1. Purpose

This skill is the entry point for reviewing a pull request in
`UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4` with an AI agent before a human
does. It does not implement the review itself — it **parses the PR
reference, validates it, and hands control to the `csharp-reviewer`
subagent**, which does the actual reading and reporting (§4 of
`agents/csharp-reviewer.md`).

Before reading anything else, read `SOUL.md` (repository root) in full — it
defines the identity, review boundaries and severity levels this skill and
its subagent operate under, by reference to
`skills/issue-to-pr/rules/architecture.md` and
`skills/issue-to-pr/rules/repo-conventions.md`. This file does not repeat
those rules.

## 2. Directory layout

```text
skills/review-pr/
├── SKILL.md                 # this file — orchestrator & routing logic
└── agents/
    └── csharp-reviewer.md    # the reviewer subagent: procedure, tool scope, report format
```

## 3. Command syntax

```text
/review-pr <pr-reference>
```

`<pr-reference>` MUST be one of the following forms — the same accepted
forms as `/issue-to-pr` (`skills/issue-to-pr/SKILL.md` §3), so a user does
not have to remember two different conventions:

| Form | Example |
|---|---|
| Bare number | `108` |
| Hash-prefixed | `#108` |
| Markdown link | `[#108](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/108)` |
| Full GitHub URL | `https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/108` |

## 4. Input parsing & validation algorithm

Identical extraction rules to `skills/issue-to-pr/SKILL.md` §4 steps 1–7
(strip whitespace; markdown link; full URL; hash-prefixed; bare number;
no-match; positive-integer check), with `pullNumber` in place of
`issueNumber`, and one different final step:

8. **Existence check** — confirm the PR exists via `gh pr view <pullNumber>`
   (read-only). If it does not exist, fail with `ERR_PR_NOT_FOUND` and post
   **no comment**. Unlike `/issue-to-pr`, a closed or merged PR is not an
   error by itself — reviewing a merged PR is occasionally useful — but the
   reviewer notes the PR's state in its report (§5 of
   `agents/csharp-reviewer.md`).

### Reference parsing examples

| Input | Result |
|---|---|
| `108` | `pullNumber = 108` |
| `#108` | `pullNumber = 108` |
| `[#108](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/108)` | `pullNumber = 108` |
| `https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/pull/108` | `pullNumber = 108` |
| `https://github.com/some-other-org/other-repo/pull/108` | fails: `ERR_WRONG_REPO` |
| `0`, `#0`, `.../pull/0` | fails: `ERR_INVALID_REFERENCE` |
| `108 109` | fails: `ERR_INVALID_REFERENCE` |
| `abc`, empty string | fails: `ERR_INVALID_REFERENCE` |
| `999999` (no such PR) | fails: `ERR_PR_NOT_FOUND` |

In every failure case, the orchestrator stops **before** invoking the
subagent. No `gh pr comment` is ever issued for an invalid or non-existent
reference.

## 5. Procedure

1. Parse and validate `<pr-reference>` per §4. On failure, report the error
   code and stop.
2. Read `SOUL.md` and, per its §2, `skills/issue-to-pr/rules/architecture.md`,
   `skills/issue-to-pr/rules/repo-conventions.md` and `.editorconfig`.
3. Invoke `csharp-reviewer` (`agents/csharp-reviewer.md`) with `pullNumber`:
   - In **Claude Code**, spawn the `csharp-reviewer` subagent.
   - In **GitHub Copilot** (or any client where a subagent lacks shell / `gh`
     access — see `SOUL.md` §5), do **not** spawn a subagent; read
     `agents/csharp-reviewer.md` directly in the current session and execute
     its §4 procedure yourself within its §2 allow-list.
   It fetches the PR, reviews it, and returns a structured result (`status:
   ok` or `status: failed`) — see that file §6 for the contract.
4. On `status: ok`, the subagent has already posted the one review comment;
   report its summary and the comment URL to the user.
5. On `status: failed`, the subagent has posted **no** comment; report the
   reason to the user. Do not retry automatically.

## 6. Error handling (orchestrator-level)

| Code | Meaning | Behavior |
|---|---|---|
| `ERR_INVALID_REFERENCE` | Argument matched none of the accepted forms, or the number is not greater than 0. | Stop before invoking the subagent; show accepted formats from §3. |
| `ERR_WRONG_REPO` | URL form pointed at a different owner/repo. | Stop before invoking the subagent. |
| `ERR_PR_NOT_FOUND` | Parsed `pullNumber` does not exist in the repo. | Stop before invoking the subagent. |
| `ERR_REVIEW_FAILED` | The subagent reported `status: failed` (see its own error table). | Report the subagent's reason; no comment was posted. |

The orchestrator never fabricates a review result and never posts a comment
on behalf of a subagent that did not run to completion.

## 7. Tool-permission model (overview)

Same principles as `skills/issue-to-pr/SKILL.md` §7 (least privilege per
stage, no implicit escalation, scoped access, auditability, fail closed),
specialized for a single, read-mostly stage:

1. The orchestrator itself only needs read access to this repository and to
   `gh pr view` for the existence check in §4 step 8 — it never writes
   anything.
2. The `csharp-reviewer` subagent's concrete tool allow-list (read-only
   repository/PR access plus exactly one `gh pr comment`) is owned by
   `agents/csharp-reviewer.md` §2, not duplicated here.
3. Both the orchestrator and the subagent require the GitHub CLI (`gh`),
   authenticated against this repository, to be available in the running
   environment (local machine, CI runner, or Copilot/Claude Code sandbox).
   If `gh` is not authenticated, stop with `ERR_TOOL_UNAVAILABLE` rather than
   attempting a workaround.

For an unattended Claude Code run, these limits are enforced for the whole
session by `.claude/review-pr.settings.json`:

    claude --settings .claude/review-pr.settings.json -p "/review-pr #<n>"

This mirrors `.claude/issue-to-pr.settings.json` (the command passes
`gh pr comment <pullNumber> --body-file - <<'EOF'` so no temporary file
needs `Write`). Like `.claude/issue-to-pr.settings.json`, it lives directly
under `.claude/` rather than `.claude/skills/review-pr/` so interactive
sessions are not restricted and `scripts/sync-claude-skills.*` checks stay
unaffected.

## 8. Command registration

This skill lives in `skills/review-pr/` as the single source of truth. Two
generated, committed copies make the `/review-pr` command discoverable,
produced by the same sync scripts used for `/issue-to-pr`:

```bash
# Bash (Linux / macOS / Git Bash / CI)
bash scripts/sync-claude-skills.sh review-pr           # sync
bash scripts/sync-claude-skills.sh review-pr --check    # verify only

# PowerShell (Windows)
powershell -ExecutionPolicy Bypass -File scripts/sync-claude-skills.ps1 -Skill review-pr          # sync
powershell -ExecutionPolicy Bypass -File scripts/sync-claude-skills.ps1 -Skill review-pr -Check    # verify only
```

This generates and verifies **all three**:

- `.claude/skills/review-pr/` (whole directory copy) and
  `.claude/agents/csharp-reviewer.md`, so Claude Code discovers `/review-pr`
  and its subagent after `git pull`;
- `.github/skills/review-pr/` (whole directory copy, same content), so
  GitHub Copilot's Agent Skills runtime (VS Code, Copilot CLI, the Copilot
  app) discovers the same command as `/review-pr` after `git pull`. See
  `SOUL.md` §5 for why this is a verbatim copy rather than an adapted file —
  `.claude/skills/` and `.github/skills/` are just the two roots each tool's
  Agent Skills implementation expects.

CI job `skills-sync-check` (`.github/workflows/ci.yml`) runs the `--check`
form for both `issue-to-pr` and `review-pr` and fails the build if any
generated copy has drifted from `skills/`. After any change under
`skills/review-pr/`, run the sync script and commit the result together with
the source change — never edit a generated copy by hand.

## 9. Out of scope for this skill

- The reviewer's detailed procedure, tool allow-list, report format and
  worked example — owned by `agents/csharp-reviewer.md`.
- Acting on the review (fixing findings, re-requesting review, merging) —
  always a human decision; no agent in this repository is authorized to make
  it (see `SOUL.md` §3).
