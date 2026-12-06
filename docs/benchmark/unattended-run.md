# Unattended Run Transcript (Standalone Deliverable)

Issue: #56 (0VP-T4-20). This is deliverable 1 of the issue. It is **separate
from the benchmark**: one complete execution of `/issue-to-pr #<n>`, end to
end, without human intervention, ending in a merged or verified pull request.
It is archived as its own artifact and is not one of the four benchmark runs.

## 1. Pre-flight checklist

Do all of this **before** starting the recording. Anything that needs a human
during the run invalidates it.

| # | Check | How |
|---|-------|-----|
| 1 | The final-newline cleanup is merged | `tail -c1 <file> \| xxd` is `0a` for the three files listed in `methodology.md` section 3 |
| 2 | Working tree is clean | `git status --porcelain` prints **nothing**. Stage 1 treats untracked files as dirty (`ERR_DIRTY_WORKING_TREE`) |
| 3 | The skill and its subagents are discoverable by Claude Code and VS Code Copilot | `bash scripts/sync-claude-skills.sh --check` (or `scripts/sync-claude-skills.ps1 -Check`) exits `0` (verifies `.claude/skills/`, `.github/skills/`, and `.claude/agents/`) |
| 4 | The generated copies do not make the tree dirty | The copies under `.claude/` and `.github/skills/` are committed; after the check of row 3, `git status --porcelain` is still empty |
| 5 | The subagents can be launched | Their `tools:` frontmatter includes both Claude Code tool names (`Read, Bash`, ...) and VS Code Copilot aliases (`read, search, edit, execute`) |
| 6 | Permissions are pre-approved | **Claude Code:** pass `--settings .claude/issue-to-pr.settings.json` (in `-p` mode anything not allowed is denied, never prompted). **VS Code Copilot:** use Agent mode with tool/terminal auto-approval enabled (e.g., Autopilot / Allow-all or `chat.tools.global.autoApprove`). VS Code does **not** enforce `.claude/issue-to-pr.settings.json`'s deny-list (`git push --force`, `gh pr merge`, `git reset`, `Edit(.github/**)`, etc.) — only prompt-level §2 allow-lists remain, so run unattended VS Code sessions only on throwaway/demo issues and keep `main` protected with GitHub branch protection |
| 7 | GitHub access works non-interactively | `gh auth status` succeeds; the token can push branches and open PRs |
| 8 | The target issue is open and structured | Goal, requirements and acceptance criteria sections; not a closed issue (closed issues trigger a confirmation prompt) |
| 9 | The target branch name is free | `git branch --list feat/t3-<n>-*` is empty locally and on `origin` |
| 10 | Starting point is `main` and up to date | `git switch main && git pull --ff-only` |

## 2. Recording

Write temporary recording files **outside** the repository while the run is in
progress, and copy the archive into `docs/benchmark/transcripts/` afterwards —
Stage 1 treats untracked files in the working tree as `ERR_DIRTY_WORKING_TREE`.

### Option A — Claude Code (CLI `-p` mode)

Verify the flag names with `claude --help` for the installed version.

```powershell
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$outDir = Join-Path $env:TEMP "unattended-run-$stamp"
New-Item -ItemType Directory -Path $outDir | Out-Null
Get-Date -Format "o" | Set-Content "$outDir/started-at.txt"
claude --settings .claude/issue-to-pr.settings.json -p "/issue-to-pr #<n>" `
    --output-format stream-json --verbose |
    Tee-Object -FilePath "$outDir/transcript.jsonl"
Get-Date -Format "o" | Set-Content "$outDir/finished-at.txt"
```

After the run, redact any secrets (`gitleaks`) and copy `$outDir` into
`docs/benchmark/transcripts/unattended-run-$stamp/`.

### Option B — GitHub Copilot in VS Code (Agent mode)

1. Run the pre-flight checklist (§1), confirm `gh auth status`, and verify in
   VS Code Chat (`Ctrl+Alt+I`, **Agent** mode) that `/issue-to-pr` appears in the
   slash-command menu (run `Developer: Reload Window` after pulling/syncing skill
   changes).
2. Enable unattended permissions for the run (either switch permissions to
   Autopilot / Allow all for the session, or configure VS Code workspace/user
   auto-approve settings for file edits and terminal commands). Because this
   disables interactive tool prompts and VS Code does not enforce the
   `.claude/issue-to-pr.settings.json` deny-list, only use unattended VS Code
   runs on throwaway/demo issues and keep `main` protected via branch protection.
3. Initialize a temp folder outside the repo and record `started-at.txt`:

   ```powershell
   $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
   $outDir = Join-Path $env:TEMP "unattended-run-$stamp"
   New-Item -ItemType Directory -Path $outDir | Out-Null
   Get-Date -Format "o" | Set-Content "$outDir/started-at.txt"
   ```

4. Submit `/issue-to-pr #<n>` in VS Code Chat and wait without intervening until
   Stage 4 reports the PR URL.
5. Capture `finished-at.txt` (`Get-Date -Format "o" | Set-Content "$outDir/finished-at.txt"`),
   export the chat session via Command Palette **`Chat: Export Chat...`** to
   `"$outDir/transcript.json"`, and copy `$outDir` into `docs/benchmark/transcripts/`.

Alternatives if export is unavailable: record the terminal session with
`Start-Transcript`, or a screen recording of the whole run (keep the clock
visible). A recording must start before the command is typed and end after the
PR URL is shown.

## 3. What the archive must contain

`docs/benchmark/transcripts/unattended-run-<timestamp>/`:

| File | Content |
|------|---------|
| `transcript.jsonl` (or `.json` / `.log` / `.mp4`) | The complete, unedited execution record |
| `README.md` | Filled from the template below |
| `started-at.txt`, `finished-at.txt` | Timestamps with time zone |

README template:

```markdown
# Unattended run <timestamp>

- Command: `/issue-to-pr #<n>`
- Issue: <link>
- Pull request: <link>, state: <merged | open, CI green>
- Commits on the PR branch: <count>, listed with `git log --oneline`
- Tool / version / model: <...>
- Duration: <hh:mm:ss>
- Human interventions during the run: 0
- Redactions applied: <none | describe>

## Verification

- [ ] The transcript starts at the command and ends at the final report of the Release/PR stage
- [ ] No prompt was answered and no tool call was approved by hand
- [ ] No file was edited and no command was run outside the pipeline
- [ ] The PR exists, `Closes #<n>` is in its body, CI (`build-and-test`) is green
- [ ] The PR is merged, or a reviewer has verified it and noted the result here
```

## 4. After the run

- Search the transcript for secrets (tokens, keys) and redact them before
  committing; the repository is scanned with gitleaks (`.gitleaks.toml`).
- Commit the archive on its own, separate from the benchmark runs, for
  example `docs: archive unattended run transcript (#56)`.
- If the run **failed** or needed a human, keep the transcript, record the
  reason in the report (failure-mode analysis) and repeat the run from the
  checklist. Only a clean run satisfies the acceptance criterion.

## 5. Archived runs

The standalone deliverable of this document is archived in
[`transcripts/`](transcripts/). The two benchmark pipeline executions
(`#105` -> PR #107 and `#106` -> PR #114) belong to the benchmark and are
recorded under [`runs/`](runs/), not here.

| Archive | Command | Tool and model | Result | Role |
|---------|---------|----------------|--------|------|
| [`unattended-run-20261202-133552/`](transcripts/unattended-run-20261202-133552/) | `/issue-to-pr #121` | VS Code Copilot Agent mode, `gpt-6-luna` | PR #123, CI 6/6 green, `/review-pr` verdict approve, closed without merging, 00:06:14, 0 interventions, 432/432 tests | **Deliverable 1 of #56** (first clean run, verified PR) |
| [`unattended-run-20261202-163221/`](transcripts/unattended-run-20261202-163221/) | `/issue-to-pr #122` | VS Code Copilot Agent mode, `gpt-6-luna` | PR #124, CI 6/6 green, `/review-pr` verdict approve, closed without merging, 00:08:55, 0 interventions, 430/430 tests | Second clean run, supporting evidence |
| [`e2e-issue-101/`](transcripts/e2e-issue-101/) | `/issue-to-pr #101` | Claude Code `2.1.332`, `claude-opus-5-5`, `-p` mode with the settings file | PR #108, CI green, manually verified, closed without merging, 00:06:32, 421/421 tests | Earlier end-to-end verification in Claude Code. It had denied commands and used a temporary settings copy (fixed in PR #109), so it is kept as a verification record and not as the clean-run deliverable. See [`../issue-to-pr-e2e-verification.md`](../issue-to-pr-e2e-verification.md) and [`../issue-to-pr.md`](../issue-to-pr.md) |

Both clean runs follow the verification checklist of section 3; the filled
checklist is in the `README.md` of each archive.
