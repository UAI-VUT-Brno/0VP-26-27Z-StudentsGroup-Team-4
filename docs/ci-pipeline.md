# CI Pipeline and Security Scanning (DevSecOps)

The repository uses GitHub Actions (`.github/workflows/ci.yml`), running on `push` to `main`, `feature/**`,
`feat/**`, `fix/**`, and `perf/**` as well as on pull requests targeting `main`. The `perf/**` branch prefix
is an organizational branch convention alongside `feature/**` and `fix/**` that runs the standard `build-and-test`
suite rather than the manual performance workflow. CI consists of three parallel jobs:

| Job | Purpose |
|---|---|
| `build-and-test` | Restores dependencies, validates `.editorconfig` conformance (`dotnet format --verify-no-changes` for C#, `scripts/verify-text-format.ps1` for all other text files), builds in `Release`, and runs all tests excluding `Category=Performance`. |
| `skills-sync-check` | Verifies, for every skill found in `skills/*/`, that the generated copies under `.claude/skills/`, `.claude/agents/`, and `.github/skills/` match the source of truth in `skills/` (`bash scripts/sync-claude-skills.sh <skill> --check`), and that `.claude/agents/` contains no orphaned agent files whose source was deleted from `skills/*/agents/`. Any edit under `skills/` must be accompanied by re-running the sync script (it also removes orphaned agents). |
| `security-scan` | Security gate executing `scripts/security-scan.ps1`; any finding fails the job. |

All workflow jobs declare least-privilege permissions (`contents: read`).

## Performance tests

Tests marked `[Trait("Category", "Performance")]` (`FullApiPerformanceTests`) are excluded from automatic
`push`/`pull_request` runs via `Category!=Performance`. They run manually via `.github/workflows/performance.yml`
(**Actions -> Performance -> Run workflow**, `workflow_dispatch`), which runs only `Category=Performance` tests and
uploads results as a workflow artifact.

## Security checks

`scripts/security-scan.ps1` executes three security controls identically locally and in CI so results stay aligned:

### 1. Vulnerable NuGet packages
- Configured in `Directory.Build.props` (`NuGetAudit`, `NuGetAuditMode=all`, warnings `NU1901`-`NU1904` elevated to errors).
- Audits both direct and transitive dependencies; `dotnet restore` and `dotnet build` fail immediately on findings.
- The script also prints a summary table via `dotnet list package --vulnerable`.

### 2. Static code analysis (Roslyn analyzers)
- Configured via `Directory.Build.props` (`EnableNETAnalyzers`) and `.editorconfig` (`dotnet_analyzer_diagnostic.category-Security.severity = error`).
- All `Security`-category diagnostics (such as `CA5351` for weak cryptographic algorithms) are compile errors.

### 3. Secret detection (Gitleaks)
- Scans both source files and full Git history (`fetch-depth: 0` in CI).
- Configured in `.gitleaks.toml` extending default rules (`useDefault = true`) with a narrow allowlist that only permits the single fake token used by the request-logging test (everything else under `tests/` is scanned).
- In CI, a pinned gitleaks release is verified by SHA-256 checksum and executed with `-RequireGitleaks`, failing if the binary is unavailable.

## Formatting checks

The `Verify formatting` step runs `dotnet format UAI.ZeroVP.sln --verify-no-changes`, failing whenever C# files violate
`.editorconfig` (UTF-8 BOM, CRLF, indentation, trailing whitespace, or missing final newline). Line endings across
operating systems are aligned via `.gitattributes`.

The `Verify formatting of non-C# text files` step runs `scripts/verify-text-format.ps1`, because `dotnet format` only
validates C# files. For every tracked Markdown, YAML, JSON, shell/PowerShell, TOML, `.conf`, `.props`, `.csproj`,
`Dockerfile`, `.dockerignore`, and similar file it checks UTF-8 without BOM, the line endings required by
`.editorconfig` (LF or CRLF), a final newline, and trailing whitespace. Solution files and verbatim recordings under
`docs/benchmark/transcripts/` are not checked.

Fix formatting issues locally from a clean tree with `dotnet format UAI.ZeroVP.sln` (C#) and by correcting the files
reported by `powershell -ExecutionPolicy Bypass -File scripts/verify-text-format.ps1`, then inspect `git diff`.

## Dependencies: alerts instead of automatic PRs

Dependabot **does not open branches or pull requests**; dependency upgrades are reviewed and applied intentionally.

### Dependabot configuration
- `.github/dependabot.yml` sets `open-pull-requests-limit: 0` for NuGet and GitHub Actions.
- **Dependabot security updates** (including grouped updates) are disabled in *Settings -> Advanced Security*.
- **Dependabot alerts** remain enabled under *Security -> Dependabot* as advisory signals without pushing branches.

### Inspecting outdated and vulnerable packages

```powershell
dotnet list package --outdated
dotnet list package --vulnerable --include-transitive
```

### Updating a package manually

1. Review the alert under *Security -> Dependabot* or the CLI output above (check major-version breaking changes).
2. Create a short-lived branch (e.g., `fix/update-<package>`).
3. Update the reference: `dotnet add <project> package <Package> --version <version>`.
4. Run `dotnet build`, `dotnet test`, and `scripts/security-scan.ps1`.
5. Open a pull request into `main`, wait for green CI, merge, and delete the branch.

## Running locally

1. Install gitleaks: `winget install gitleaks` (open a new terminal afterward).
2. From the repository root run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts/security-scan.ps1
   ```
3. Result: `SECURITY SCAN: OK` (exit code `0`) or `SECURITY SCAN: FAILED` (exit code `1`). If gitleaks is not installed
   locally, secret scanning is skipped with an explicit warning unless `-RequireGitleaks` is passed.

## Handling findings

- **Vulnerable package:** upgrade to the patched version shown in the advisory using the manual update workflow above.
- **Analyzer error `CAxxxx`:** resolve the finding following the diagnostic documentation URL.
- **Leaked secret:** treat the credential as compromised, rotate/revoke it immediately, and then scrub it from repository history.

## Required merge gate

GitHub branch protection on `main` enforces `security-scan` as a required status check so pull requests with
findings cannot be merged.
