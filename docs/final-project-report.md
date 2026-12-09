# Final Project & Team Contribution Report (`UAI.ZeroVP`)

> **Course:** 0VP (Team 4) · **Repository:** `UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4` · **Baseline `main`:** `cf39ac7` · **Tracking Issue:** `#141` (`0VP-T4-R12`)

This report summarizes the final architecture, runtime behavior, quality gates, complete Git/GitHub contribution history (explicitly separating human engineering from AI agent runs), and architectural trade-off rationale for `UAI.ZeroVP`.

---

## 1. Repository Structure Overview

`UAI.ZeroVP` is a `.NET 10` ToDo REST API with optional JSON file persistence, multi-instance load-balanced deployment behind Nginx, structured JSONL logging, an optional local read-only Model Context Protocol (MCP) endpoint, and an integrated DevSecOps + AI-agent tooling workflow.

```text
UAI.ZeroVP.sln                      Solution root (builds both locally and in Docker)
├── Directory.Build.props           Shared .NET analyzer, warning, and C# build settings
├── Dockerfile & docker-compose.yml Multi-stage container build + Compose stack (`storage`, scalable `api`, Nginx `gateway`)
├── .dockerignore & .editorconfig   Docker context exclusions & cross-OS formatting rules
├── .gitleaks.toml                  Secret-scan rules and narrow false-positive allowlist
├── nginx/default.conf              Reverse-proxy container config load-balancing across all `api` replicas
├── src/
│   ├── UAI.ZeroVP.DTO/             API contracts (8 .cs files, 446 LOC)
│   ├── UAI.ZeroVP.Data/            Domain entity, query helpers, dual repositories (24 .cs files, 1869 LOC)
│   └── UAI.ZeroVP.API/             Controllers, binders, mappers, logging, MCP, hosted lifecycle (29 .cs files, 2997 LOC)
├── tests/UAI.ZeroVP.Tests/         Unit, HTTP API, concurrency, logging, MCP, Compose & perf tests (68 .cs files, 10819 LOC)
├── scripts/                        Local multi-instance runners, security scan, skill sync, text-format check
├── skills/                         Source of truth for /issue-to-pr and /review-pr AI skills + SOUL.md
├── .claude/ & .github/skills/      Synced agent copies (27 files, CI-checked against skills/)
├── .github/workflows/              ci.yml (build/test/format/sync/security) & performance.yml
└── docs/                           Architecture, logging, MCP, CI, recurring tasks, benchmark & transcripts
```

### 1.1 Codebase Size Context

Compared to minimal ToDo API implementations, this repository contains more tracked files (`252` on `origin/main` prior to this report) and raw lines for three transparent, non-code-bloat reasons:

1. **Test-heavy C# codebase (`67.1%` tests):** Production code is compact (`61` `.cs` files / `5312` lines across `DTO`, `Data`, and `API`). By contrast, `tests/UAI.ZeroVP.Tests/` comprises `68` `.cs` files (`10819` lines) covering edge-case validation, concurrency and file locking, crash-safe atomic writes and corrupted-file handling, log-injection defense, multi-process startup, MCP, static Compose checks, and `< 500 ms` performance benchmarks.
2. **Archived raw AI execution transcripts (`47` files):** Under `docs/benchmark/transcripts/`, the team preserved complete JSON/JSONL audit logs from controlled benchmark runs (`e2e-issue-101`, `unattended-run-*`) and the 12 post-benchmark remediation runs (`issue-126` to `issue-137`) — accounting for ~70k lines of JSON audit artifacts outside `src/`.
3. **Deterministic AI skill mirrors (`27` files):** `skills/` is mirrored into `.claude/` and `.github/skills/` by `scripts/sync-claude-skills.*` and enforced by CI (`skills-sync-check`), rather than duplicating logic inside production `.NET` code.

---

## 2. How the API Works & Purpose

### 2.1 Architecture, Layering & Request Lifecycle

Dependencies form a strict unidirectional chain:

`UAI.ZeroVP.DTO` $\rightarrow$ `UAI.ZeroVP.Data` $\rightarrow$ `UAI.ZeroVP.API`

Controllers depend only on `ITodoRepository` and DTO contracts, keeping storage and persistence details isolated behind dependency injection (`AddTodoData`). Filters cross the repository boundary as explicit query objects (`TodoQuery`, `OverdueTodoQuery`, `TodoCompletionStatus`, built by `TodoQueryMapper`) instead of loose nullable arguments.

**Exposed Endpoints:**
- `GET /api/todos` — optional `isCompleted` and `userId` filters; deterministic sort order: `Priority` descending $\rightarrow$ `CreatedAtUtc` ascending $\rightarrow$ `DueAtUtc` ascending $\rightarrow$ `Id`.
- `GET /api/todos/{id:guid}` — retrieves a single task or uniform `404 ProblemDetails`.
- `GET /api/todos/overdue` — returns incomplete tasks with `DueAtUtc` earlier than `asOfUtc` (defaults to current UTC time), sorted by `DueAtUtc` ascending $\rightarrow$ `Priority` descending.
- `POST /api/todos` — creates a task (`201 Created` + `Location` header).
- `POST /api/todos/repeat` — creates `1..52` weekly recurring tasks (`WeeklyTodoGroup` metadata/validation via `CreateWeeklyTodoItemsRequest`).
- `PUT /api/todos/{id:guid}` — full replacement update enforcing optimistic concurrency (`version` mismatch returns `409 Conflict` `ProblemDetails`).
- `POST /api/todos/{id:guid}/complete` — idempotent completion transition (if already completed, returns current state unchanged; if open, reads current `version` and passes it to `UpdateAsync`, returning `409 Conflict` on concurrent edits).
- `DELETE /api/todos/{id:guid}` — deletes a task (`204 No Content` / `404 Not Found`).
- `GET /api/info` — returns `InstanceInfoDto` (`machineName`, `environment`, `version`, `utcNow`, monotonic `uptime`, `todoCount`, `instanceId`, `urls`, `port`, and `storage` descriptor).
- `GET /health` — runs `JsonPersistenceDirectoryHealthCheck` and, in shared mode, `SharedStorageFileHealthCheck` (a corrupted shared file is `Unhealthy`; a merely busy file lock is `Degraded` after at most 3 s); `200 Healthy` / `200 Degraded` or `503 ServiceUnavailable` without leaking host filesystem paths.
- `POST /mcp` — optional read-only MCP endpoint (`list_todos`, `get_todo`), enabled only when `Mcp:Enabled=true`.
- `/swagger` & `/openapi/v1.json` — OpenAPI 3 specification and Swagger UI (enabled in `Development` or via `Swagger:Enabled=true`).

**Boundary Validation & Strict Binding:**
- `ExplicitOffsetDateTimeOffsetJsonConverter` rejects JSON timestamps missing an explicit UTC/offset suffix (`Z`, `z`, `+HH:mm`, `-HH:mm`) so server-local timezone assumptions never corrupt deadlines.
- `AsOfUtcModelBinder` parses `?asOfUtc=` with explicit offset support (up to 9 fractional second digits) and rejects invalid, empty, or offsetless values with `400 Bad Request`.
- `UserIdQueryModelBinder` trims non-empty `userId` query values and maps `?userId=` explicitly to `string.Empty` (distinguishing "unassigned tasks" from "all tasks" when omitted).

### 2.2 Dual Persistence Modes, Concurrency & Shutdown Safety

`AddTodoData` selects between two `ITodoRepository` implementations based on `JsonPersistence`:

1. **`InMemoryTodoRepository` (default / single-instance mode):**
   - Stores tasks in a `Dictionary<Guid, TodoItem>` guarded by a `Lock` (atomic `AddRangeAsync` batch inserts, optimistic `version` checks, and one-time sample seeding) and a `SemaphoreSlim` that serializes loading and saving the JSON file.
   - `TodoPersistenceHostedService` loads persisted tasks on `StartAsync` and performs a single final flush in `StopAsync` bounded by an independent 5-second `CancellationTokenSource` (avoiding premature cancellation from an expired host shutdown token).
   - If `todos.json` is corrupted (invalid JSON, an invalid record, or an empty / whitespace-only file — the application always writes at least `[]`, so an empty file means it was truncated from outside), `TodoStorageCorruptedException` stops the startup with exit code `1`, the file name and the reason; the file is left unchanged (no `.corrupt-*` copy is created) and the shutdown save is skipped.
2. **`SharedJsonFileTodoRepository` (shared cross-process / Docker Compose mode):**
   - Activated via `JsonPersistence:Shared=true` (enabled for all `api` replicas in `docker-compose.yml`, and by `scripts/run-instances.*` for local instances `api-1`, `api-2`, ...).
   - Coordinates multi-process reads/writes via `SemaphoreSlim _gate` and an OS-level exclusive lock file (`FileShare.None`) with bounded retry/backoff. A corrupted or empty file makes every operation throw `TodoStorageCorruptedException` (HTTP `503`) without touching the file; both repositories validate the file through the same `TodoFileReader`, so snapshot and shared mode accept exactly the same content.
   - `TodoPersistenceHostedService.StopAsync` skips redundant shutdown flushes when `_storageDescriptor` reports `Persistent == false` or `Shared == true`.

Both modes persist through `IFileStorage` / `PhysicalFileStorage.WriteAllTextAsync`, which writes to a unique temporary file in the target directory with `FileOptions.WriteThrough` and atomically replaces `todos.json`. Disk persistence uses `TodoJson.Options` (`PascalCase` properties + string enums), while HTTP/MCP uses standard `camelCase`.

### 2.3 Multi-Instance Scaling, Observability, MCP & DevSecOps CI

- **Multi-Instance & Reverse Proxy:** `InstanceIdentity` derives `{MachineName}-{port}` (falling back to PID when port `0` is bound or explicit `Instance:Id`). `docker-compose.yml` defines three services: `storage` (prepares the shared `todo-data` volume), a scalable `api` service (`docker compose up --scale api=N`; replicas listen on internal port `8080` only and share the volume) and an Nginx `gateway` (`nginx/default.conf`; container port `80`, published on host port `5258` via `GATEWAY_PORT`). Nginx re-resolves the `api` service name through Docker DNS (`resolver 127.0.0.11`), so requests are distributed across the replica addresses and added or removed replicas are picked up without restarting Nginx. Local multi-instance runs without Docker (`scripts/run-instances.*`) use the instance IDs `api-1`, `api-2`, ...
- **Custom Structured JSONL Logging:** `JsonFileLoggerProvider` batches log entries asynchronously via a bounded `Channel<string>` with backpressure drop tracking, deterministic per-instance log naming (`LogFileNaming`), 14-day file retention, and CWE-117 control-character sanitization (`LogSanitizer`). `RequestLoggingMiddleware` and `ApplicationLifecycleLogger` log structured HTTP/lifecycle events while excluding `/health` noise by default.
- **MCP Safety:** `appsettings.Development.json` turns `Mcp:Enabled` on for local tooling, whereas `appsettings.json` keeps it `false` and `docker-compose.yml` explicitly sets `Mcp__Enabled=false` so `ASPNETCORE_ENVIRONMENT=Development` in containers never exposes unauthenticated `/mcp`.
- **CI/CD Quality Gates (`.github/workflows/ci.yml`):**
  1. `build-and-test`: `dotnet restore`, `dotnet format UAI.ZeroVP.sln --verify-no-changes --no-restore`, `Release` build, `dotnet test --filter "Category!=Performance"`, plus `scripts/verify-text-format.ps1` (enforcing `.editorconfig` UTF-8/LF/CRLF/final-newline rules on non-C# text files).
  2. `skills-sync-check`: verifies `skills/` matches `.claude/` and `.github/skills/` with zero orphaned agents.
  3. `security-scan`: runs `scripts/security-scan.ps1 -RequireGitleaks` (`dotnet list package --vulnerable --include-transitive` + `gitleaks` full-history secret scan).
  4. *(separate workflow, not part of `ci.yml`)* `performance.yml`: manual-only (`workflow_dispatch`) workflow running `FullApiPerformanceTests` (verifying `< 500 ms` response targets).

### 2.4 Audit Remediation Summary (Before vs. After)

| Area | Earlier Baseline / Audit Finding | Final State on `main` |
|---|---|---|
| Request & Query Binding | Direct `Request?.Query` parsing in controller (`asOfUtc`), optional `PUT` due-date gaps, missing `null` body guards, loose `bool? isCompleted` passed through the data layer | Dedicated `AsOfUtcModelBinder` (up to 9 fractional digits), `ExplicitOffsetDateTimeOffsetJsonConverter` (`Z`/`z`/offset), explicit `TodoQuery` / `OverdueTodoQuery` objects on `ITodoRepository`, `UserIdQueryModelBinder`; a missing body or `version` on `PUT` is rejected by `[ApiController]` + `[Required]` on `UpdateTodoItemRequest.Version` (no duplicate guards in the controller) |
| Concurrency & Atomicity | Non-atomic batch seeding/inserts, LWW race in `Complete`, blocking `.Wait()` / sync I/O in async paths | `lock (_itemsLock)` atomic batches, optimistic `version` `409 Conflict` across `PUT` and `POST /complete`, a task whose `version` reached `int.MaxValue` is rejected with `409` (`VersionExhausted`, checked in `TodoRepositoryRules` for both repositories) instead of overflowing into a negative version, true async `IFileStorage` with `FileOptions.WriteThrough` |
| Shared Storage & Shutdown | Unbounded or host-token-aborted shutdown flush; risk of overwriting corrupted JSON if backup failed | Independent 5 s shutdown persistence timeout; skipped flush for `Shared` mode; fail-fast on a corrupted or empty file (startup stops, `503` in shared mode, the file is never overwritten, no `.corrupt-*` copy); `/health` dir probe and shared file validation |
| Observability & Security | Dropped log entries under retry not preserved; unauthenticated MCP exposure risk in Compose | Pending log entries retained until flush; CWE-117 `LogSanitizer`; explicit `Mcp__Enabled=false` in `docker-compose.yml`; non-root container UID `1654` with volume `chown -R` |
| Tooling & Hygiene | Mixed Czech/English strings, `.editorconfig` drift, missing non-C# checks, agent permission/encoding bugs | 100% English `src/`, `tests/`, and `docs/`; `verify-text-format.ps1` in CI (the Docker build enforces the `.editorconfig` security analyzers); UTF-8 PowerShell agent guards; orphan-agent check in `sync-claude-skills.*` |

### 2.5 Testing Strategy, Live Code Coverage & Verification Commands

Live code coverage across production assemblies (`UAI.ZeroVP.DTO`, `UAI.ZeroVP.Data`, `UAI.ZeroVP.API`; `60` classes across `55` files with sequence points, `5,204` total lines), aggregated from Cobertura (`coverlet.collector`) via `ReportGenerator` (excluding test assemblies and Roslyn `OpenApiXmlCommentSupport` generated sources):

| Assembly | Line Coverage | Branch Coverage | Key Highlights |
|---|---|---|---|
| `UAI.ZeroVP.DTO` | **95.5%** (`107` / `112`) | **95.4%** (`42` / `44`) | `ExplicitOffsetDateTimeOffsetJsonConverter` **100% / 100%**; `CreateWeeklyTodoItemsRequest` **100%** line |
| `UAI.ZeroVP.Data` | **97.3%** (`1,008` / `1,035`) | **96.5%** (`309` / `320`) | `SharedJsonFileTodoRepository` **95.7% / 95.9%**; `InMemoryTodoRepository` **99.0% / 98.5%**; `PhysicalFileStorage` **100% / 80.0%**; `TodoFileReader` **100% / 100%**; `TodoQueryExtensions` **96.7% / 97.0%** |
| `UAI.ZeroVP.API` | **90.0%** (`1,327` / `1,474`) | **91.1%** (`413` / `453`) | `TodosController` **99.1% / 91.3%**; `TodoPersistenceHostedService`, `TodoMcpTools`, `TodoQueryMapper` **100% / 100%**; `InstanceIdentity` **94.6% / 94.6%**; `AsOfUtcModelBinder` **94.3% / 95.8%**; `JsonFileLoggerProvider` **86.0% / 91.9%**; `SharedStorageFileHealthCheck` **72.7% / 100%**; `Program` **49.1% / 53.3%** (`85` uncovered lines, mostly Swagger/OpenAPI schema examples & CLI shutdown wait) |
| **Solution Total (`src/`)** | **93.1%** (`2,442` / `2,621`) | **93.5%** (`764` / `817`) | `630 / 630` non-performance CI tests passing (`FullApiPerformanceTests` runs separately via `performance.yml`) |

*Coverage tooling note:* the Cobertura collector and `ReportGenerator` are not part of the repository (no coverage package in `UAI.ZeroVP.Tests.csproj` and no coverage step in CI). The figures above come from a local measurement run with external tooling (9 Dec 2026, integrated branch before the merge to `main`) and are not reproduced by CI. `McpServerIntegrationTests` start the API as a separate OS process, which the collector does not instrument, so `TodoMcpTools` is covered only through the in-process tests (`TodoMcpToolsStorageTests`).

*Performance workflow note:* `FullApiPerformanceTests` (2500 concurrent requests per endpoint, limit 500 ms) are timing-sensitive. On the shared GitHub-hosted runner, manual `performance.yml` runs of the 18 cases ended with one failing case each time, on different endpoints (`POST /api/todos/{id}/complete` at 508 ms, `POST /api/todos/repeat` at 682 ms), while the other 17 passed; on a slower local machine 9 of 18 exceeded the limit. The tests run in-memory and are therefore a regression guard, not a guarantee for every environment.

**Quick Local Verification Commands:**

```powershell
# 1. Restore, format, Release build, and CI test suite (Windows: disable EventLog provider to avoid Host.DisposeAsync race)
$env:Logging__EventLog__LogLevel__Default = 'None'
dotnet restore UAI.ZeroVP.sln
dotnet format UAI.ZeroVP.sln --verify-no-changes --no-restore
dotnet build UAI.ZeroVP.sln --configuration Release --no-restore
dotnet test UAI.ZeroVP.sln --configuration Release --no-build --filter "Category!=Performance"

# 2. Non-C# text formatting, AI skill mirror sync, and security scan
pwsh -File scripts/verify-text-format.ps1
pwsh -File scripts/sync-claude-skills.ps1 -Skill issue-to-pr -Check
pwsh -File scripts/sync-claude-skills.ps1 -Skill review-pr -Check
pwsh -File scripts/security-scan.ps1
```

> *Windows local-test note:* On Windows hosts, `WebApplication.CreateBuilder` registers `EventLogLoggerProvider` (`Warning+`). During `JsonPersistenceHealthCheckTests.HealthEndpoint_WhenPersistenceDirectoryIsInaccessible_ReturnsUnhealthyWithoutPath`, intentional shutdown save failure calls `_logger.LogError(...)` while `WebApplicationFactory.DisposeAsync()` tears down services, which can throw `ObjectDisposedException` on `EventLogInternal`. Linux CI (`ubuntu-latest`) has no Windows EventLog provider and passes `630/630` cleanly; setting `Logging__EventLog__LogLevel__Default=None` aligns local Windows runs with CI.

### 2.6 Known Scope & Conscious Boundaries

- **No authentication/authorization:** User filtering (`userId`) is lightweight client-supplied identification per the course specification (`0VP-T4-10`/`11`); `/mcp` is strictly read-only and disabled outside local `Development`.
- **Single-host / shared-volume persistence:** JSON persistence (`InMemoryTodoRepository` / `SharedJsonFileTodoRepository`) targets course containerization labs rather than multi-node distributed RDBMS clustering.
- **In-memory performance harness:** `FullApiPerformanceTests` uses `WebApplicationFactory` (measuring application serialization/repository latency `< 500 ms` without external network overhead); container-level validation runs via `docker compose`.

---

## 3. Complete Development History & Attribution Report (Human vs. Agents)

All numbers below are derived directly from `git log main --no-merges --numstat`, `git log main --merges --first-parent`, `gh pr list --state all`, and `gh issue list --state all` at baseline `main` (`cf39ac7`).

### 3.1 Per-Contributor & Human vs. Agent Attribution Matrix

Every team member actively contributed across the entire semester. Differences in raw commit and line counts reflect **subsystem complexity and role specialization** rather than unequal participation:
- **`Rosta2gomntn` (Rostislav Černý — Team Lead):** Led core API/repository architecture, multi-instance scaling, Docker/Compose setup, `/issue-to-pr` orchestration, and post-audit code remediations; also executed the `12` autonomous `/issue-to-pr` remediation runs under his GitHub account while reviewing, fixing follow-ups, and guiding merges.
- **`FelingerV` (Vojtěch Felinger):** Authored core features and deep test suites (unit tests, security scanning, user identification & `"My Tasks"`, `ExplicitOffsetDateTimeOffsetJsonConverter` & `DueAtUtc` validation, MCP server, Docker/CI `.editorconfig` enforcement) and served as the **primary peer-review gatekeeper** (`57` formal human review events across `43` PRs).
- **`hemalexandr` (Alexandr Hemala):** Authored persistent structured JSONL logging, persistent JSON storage & weekly recurring tasks, `scripts/collect-run-metrics.ps1`, benchmark methodology & M5b blind-review report (`docs/benchmark/technical-report.md`, `m5b-blind-review.md`), and empirical Copilot benchmark runs (`s-copilot` PR `#66`).

| Contributor / Execution Mode | Commits (`main`) | Files Touched (Raw / Core) | Raw LOC (`+` / `-`) | Core LOC (`+` / `-`)* | Merged PRs | Primary Ownership & Scope |
|---|---|---|---|---|---|---|
| **Rostislav Černý (`Rosta2gomntn`) — Human** | **104** | 221 / 148 | +83,694 / -2,994 | **+10,519 / -2,558** | **30** | Architecture, perf `<500 ms`, CI setup, multi-instance & Docker, `/issue-to-pr` design, QA/audit fixes (`F03–F18`, follow-up fixes `#154`, `#157`, `#158`), English docs & transcript archive (`#160`), `5` review-fix commits on `feat/t3-*` branches (`43e2bcd`, `ef1b68e`, `2968ea5`, `21ebcde`, `97f3271`) |
| **Copilot via `Rosta2gomntn` — Autonomous `/issue-to-pr`** | **50** | 84 / 77 | +4,096 / -1,391 | **+3,563 / -873** | **12** | Autonomous stage commits (`Implementer`, `QA`, `Release`) across the 12 merged `feat/t3-*` remediation PRs (`#143`–`#151`, `#153`, `#155`, `#159`) orchestrated and verified by `Rosta2gomntn` |
| *Subtotal (`Rosta2gomntn`, incl. 1 `Rostislav Černý` commit)* | *154* | *238 / 165* | *+87,790 / -4,385* | *+14,082 / -3,431* | *42* | *Combined account total (`104` human + `50` autonomous agent commits)* |
| **Vojtěch Felinger (`FelingerV`) — Human** | **77** | 119 / 102 | +9,331 / -725 | **+5,529 / -658** | **18** | Backend unit tests, security scanning (`gitleaks` + `dotnet list package`), `userId` & `"My Tasks"`, `DueAtUtc` validation, MCP server, `SOUL.md` & `/review-pr` reviewer agent (`#119`), `F08`/`F10`/`F17`/`F19`, Docker/CI `.editorconfig` & `verify-text-format.ps1` (`#161`), primary peer reviewer (`57` reviews) |
| **Alexandr Hemala (`hemalexandr`) — Human** | **40** | 78 / 78 | +8,164 / -1,138 | **+8,164 / -1,138** | **9** | Persistent JSONL logging (`JsonFileLoggerProvider`, `RequestLoggingMiddleware`), `InMemoryTodoRepository` JSON persistence, weekly recurring tasks, benchmark methodology, `collect-run-metrics.ps1`, M5b blind review & `technical-report.md` (`#64`, `#156`) |
| **Copilot via `hemalexandr` — Interactive (`#65`/`#66`)** | **3** | 10 / 10 | +205 / -4 | **+205 / -4** | **1** | Interactive VS Code Copilot benchmark run `s-copilot` (`73c1f00`, `2bbc118`, `9641d29`) for overdue todos (`#65` / PR `#66`), supervised by `hemalexandr` |
| *Subtotal (`hemalexandr`)* | *43* | *82 / 82* | *+8,369 / -1,142* | *+8,369 / -1,142* | *10* | *Combined account total (`40` human + `3` interactive Copilot commits)* |
| `dependabot[bot]` | 1 | 1 / 1 | +2 / -2 | +2 / -2 | 1 | Automated `actions/setup-dotnet` bump (`#26`, immediately reverted in `#34` and locked to recommend-only in `#36`) |
| **Starter Template Baseline** | 2 | 46 / 46 | +1,188 / -24 | +1,188 / -24 | — | Initial course repository baseline (`fdc9455`, `9c728cf`; `1` additional branch `origin/case-study` holds Docker lab materials) |
| **Total (`main` @ `cf39ac7`)** | **277** | **315 / 239** | **+106,680 / -6,278** | **+29,170 / -5,257** | **71** | **76 issues total (`75` closed prior to `#141`), 85 PRs (`71` merged, `14` closed)** |

*\*Core LOC excludes archived raw LLM transcripts (`docs/benchmark/transcripts/**`) and auto-generated skill mirrors (`.claude/**` and `.github/skills/**`).*

### 3.2 Pull Requests, Human Reviews & Automated `/review-pr` Activity

- **Pull Requests (`85` total):** `71` merged into `main`, `14` closed without merge:
  - `7` auto-opened Dependabot PRs (`#27`–`#33`) closed after switching Dependabot to recommend-only (`#35`/`#36`).
  - `4` controlled benchmark / synthetic comparison PRs (`#90`, `#92` `h-copilot`, `#107` `s-autonomous`, `#114` `h-autonomous`) intentionally closed after metric collection.
  - `2` `/issue-to-pr` demo verification PRs (`#123`, `#124`) and `1` E2E verification PR (`#108`) intentionally closed after archiving transcripts.
- **Human Formal GitHub Reviews (`98` review events across `76` reviewer–PR pairs):**
  - `FelingerV`: **57** human reviews on **43** PRs (`42 APPROVED`, `10 CHANGES_REQUESTED`, `4 DISMISSED`, `1 COMMENTED`).
  - `Rosta2gomntn`: **35** human reviews on **28** PRs (`28 APPROVED`, `5 CHANGES_REQUESTED`, `2 DISMISSED`).
  - `hemalexandr`: **6** human reviews on **5** PRs (`5 APPROVED`, `1 COMMENTED`).
- **Automated `/review-pr` Runs (`32` runs across `21` PRs):**
  - `29` structured AI Code Review issue comments across `20` PRs triggered during remediation and feature verification.
  - `3` formal PR review events on `#119` posted while validating the `/review-pr` agent itself (under `FelingerV`'s account).
- **Commit Attribution Hygiene:** `0` AI `Co-authored-by:` commit trailers (explicitly prohibited by `.claude/issue-to-pr.settings.json` and `skills/issue-to-pr/rules/repo-conventions.md`); `1` historical human `Co-authored-by` trailer appears on the starter baseline.

### 3.3 Cross-Review & Merge Discipline (`Author != Merger`)

Out of **71 merged PRs**, **60 PRs (84.5%)** were merged by a **different** team member than the PR author (`mergedBy`: `Rosta2gomntn`: `37`, `FelingerV`: `33`, `hemalexandr`: `1`). The remaining `11` PRs (`#8`, `#11`, `#36`, `#43`, `#44`, `#47`, `#48`, `#66`, `#89`, `#142`, `#155`) all received documented peer review / approval prior to merge.

### 3.4 AI Agent Contributions vs. Controlled Benchmark & Remediation Runs

| AI Workflow / Mode | Runs / PRs | Outcome | Human Role |
|---|---|---|---|
| **Interactive VS Code Copilot (`h-copilot` `#92`, `s-copilot` `#66`)** | 2 controlled runs | `#66` merged (`overdue`), `#92` closed (benchmark) | Answered design clarification, approved tool calls, prepared commits/PR |
| **Autonomous `/issue-to-pr` Benchmark & Demos (`#107`, `#108`, `#114`, `#123`, `#124`)** | 5 unmerged test PRs | Intentionally closed after recording telemetry | Configured isolated branches, collected `run-record.md` & `metrics.json` |
| **Autonomous `/issue-to-pr` Remediation (`#126`–`#137` $\rightarrow$ PRs `#143`–`#151`, `#153`, `#155`, `#159`)** | **12 merged PRs** (`50` stage commits) | Merged to `main` after review & follow-ups | Triggered runs, reviewed diffs, fixed subtle follow-ups (`#154`, `#157`, `#158`), archived sanitized transcripts |
| **Automated `/review-pr` Reviewer (`skills/review-pr`)** | **32 runs** on `21` PRs | Caught edge-case bugs & style issues early | Triggered reviews, verified findings against real code, merged after human approval |

### 3.5 Chronological Development Phases (Phases 1–7)

1. **Phase 1 & 2 — Starter Baseline & Core API Foundations (Sep 22 – Oct 26, 2026):**
   - Course tasks `#1`–`#10` (PRs `#3`, `#4`, `#7`, `#8`, `#11`, `#41`): xUnit suite, persistent JSONL logging, `< 500 ms` performance optimization, OpenAPI/Swagger documentation, GitHub Actions CI pipeline, and weekly recurring task creation.
2. **Phase 3 — Scaling, Persistence, Multi-User Filtering & Docker (Oct 21 – Oct 31, 2026):**
   - Course tasks `#12`–`#23` & `#37`–`#40` (PRs `#24`, `#25`, `#42`–`#48`): Gitleaks & NuGet vulnerability scanning, JSON persistence, multi-instance execution + shared storage, lightweight `userId` + `"My Tasks"`, dedicated test suites, `Dockerfile` + Nginx Compose stack.
3. **Phase 3b — Pre-Agent Stabilization & Tooling Fixes (Oct 25 – Nov 9, 2026):**
   - Before starting the agentic workflow, the team ran a dedicated stabilization/tooling fix round: reverted Dependabot auto-update PR `#26` via `#34`, locked `.github/dependabot.yml` to recommend-only (`#35` / PR `#36`), and shipped the read-only MCP endpoint (`#49` / PR `#50`).
4. **Phase 4 — `/issue-to-pr` Agent Pipeline & Benchmark (Nov 13 – Nov 19, 2026):**
   - Built the 4-stage `/issue-to-pr` skill (`#51`–`#63`, PRs `#58`–`#63`), automated metrics script (`#64`), and executed the Copilot vs. Autonomous benchmark (`#65`/`#66`, `#67` setup).
5. **Phase 5 — QA Audit Stabilization (`F01`–`F19`) & `/review-pr` Agent (Nov 21 – Dec 3, 2026):**
   - Resolved 18 audit stabilization issues (`F02`–`F19`, PRs `#86`–`#118`: strict `asOfUtc` validation, `TestHostBuilderExtensions`, atomic saves, log injection, Compose MCP hardening, E2E/demo runs `#107`–`#124`, evaluation report `#125`), and introduced `SOUL.md` + `/review-pr` (`#119`, `#120`).
6. **Phase 6 — Deep Remediation Waves (`R1a`–`R11`) & Final Benchmark Report (Dec 4 – Dec 6, 2026):**
   - Hardened `/issue-to-pr` tooling (`#142`), executed 12 autonomous remediation runs (`#143`–`#155`, `#159`) plus human deep-review hardening PRs (`#152`, `#154`, `#157`, `#158`), completed M5b blind review & `technical-report.md` (`#156`), and unified all documentation to English while archiving redacted transcripts (`#160`).
7. **Phase 7 — Final Infrastructure Hardening & Final Project Report (Dec 7, 2026):**
   - Enforced `.editorconfig` in CI (`scripts/verify-text-format.ps1`) and the Docker build (`.editorconfig` security analyzers), hardened Compose volume permissions (`chown -R`), and added orphan-agent checks (`#161`), followed by this consolidated final report (`#141`).

---

## 4. Defense & Architectural Rationale (Q&A)

### Q1: Why does `nginx/` sit at the repository root?
`nginx/` holds the Compose reverse-proxy configuration (`nginx/default.conf`) mounted directly into the `gateway` container via `./nginx/default.conf:/etc/nginx/conf.d/default.conf:ro` in `docker-compose.yml`. Keeping `nginx/` at the root alongside `Dockerfile`, `docker-compose.yml`, and `.dockerignore` groups deployment infrastructure together at the build-context boundary, while `.dockerignore` excludes `nginx/` and `docker-compose*.yml` from the API image context so gateway configuration edits never invalidate `.NET` Docker build layers.

### Q2: Why build a custom `JsonFileLoggerProvider` instead of adding Serilog or NLog?
Zero extra logging NuGet dependencies keep the container image lean, deterministic, and vulnerability-clean (`dotnet list package --vulnerable`). The custom provider gives exact control over CWE-117 log sanitization (`LogSanitizer`), bounded `Channel<string>` non-blocking queues with explicit drop counters, deterministic per-instance `.jsonl` file names (`LogFileNaming`), and strict queue flush on `DisposeAsync()`.

### Q3: Why JSON file persistence + file locking (`SharedJsonFileTodoRepository`) instead of PostgreSQL, SQLite, or EF Core?
The course focus is containerization, multi-instance stateless/shared-volume topologies, and clean abstractions rather than external database administration. Hiding persistence behind `ITodoRepository` lets the API run with zero DB containers while still demonstrating atomic temp-file writes (`FileOptions.WriteThrough`), cross-process exclusive file locking (`FileShare.None`), fail-fast detection of a corrupted file, and optimistic concurrency — and swaps cleanly to an RDBMS implementation in DI without touching controllers.

### Q4: Why does `InMemoryTodoRepository` return `Task.FromResult` instead of offloading work with `Task.Run`?
Wrapping fast in-memory dictionary lookups inside `Task.Run` wastes ASP.NET Core thread-pool threads and introduces unnecessary context-switching under load. Keeping `ITodoRepository` asynchronous allows `SharedJsonFileTodoRepository` and future database repositories to perform genuine async I/O (`await`), while `InMemoryTodoRepository` completes synchronously without thread-pool starvation.

### Q5: Why use strict custom UTC-offset binding (`AsOfUtcModelBinder` & `ExplicitOffsetDateTimeOffsetJsonConverter`) instead of plain `DateTimeOffset?`?
Default `DateTimeOffset` binding silently assumes the server's local timezone when an offset is omitted, causing subtle drift across developer laptops (CET/CEST) and Linux containers (UTC). Rejecting offsetless inputs and supporting explicit offsets (`Z`, `z`, `+HH:mm`, up to 9 fractional digits on queries) guarantees unambiguous UTC comparisons for `overdue` and `dueAtUtc` endpoints.

### Q6: Why keep `sealed` on DTO `record`s and concrete classes while abstracting services with interfaces?
Replaceable architectural boundaries (`ITodoRepository`, `IFileStorage`, `IInstanceIdentity`, `IApplicationLifecycleLogger`) use interfaces so implementations swap freely in DI and unit tests. Leaf classes (`DTO` records, controllers, binders, middleware, repository implementations) are `sealed` to prevent unintended inheritance hierarchies, preserve record equality semantics, and enable JIT devirtualization.

### Q7: Why split `DTO` / `Data` / `API`, force `Mcp__Enabled=false` in `docker-compose.yml`, and sync `skills/` into `.claude/` & `.github/skills/`?
- **Three-project split:** Enforces `DTO -> Data -> API` at compile time so domain/storage code cannot reference ASP.NET Core HTTP types, while external clients or future workers can reference `DTO` alone.
- **`Mcp__Enabled=false` in Compose:** Prevents `ASPNETCORE_ENVIRONMENT=Development` (used for Swagger demos) from accidentally enabling unauthenticated `POST /mcp` in Docker containers via `appsettings.Development.json`.
- **Synced `skills/` mirrors:** Keeps one canonical prompt/rule source in `skills/` while satisfying the exact discovery directories expected by Claude Code (`.claude/`) and GitHub Copilot (`.github/skills/`), guarded automatically by CI (`skills-sync-check`).
