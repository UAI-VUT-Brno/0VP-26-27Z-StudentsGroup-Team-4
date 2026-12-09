# UAI.ZeroVP - Sample ToDo API for Teaching Docker

A lightweight REST API for managing ToDo tasks, split across three .NET 10 projects.
It serves as the baseline application for follow-up containerization lessons.

## Repository structure

```text
UAI.ZeroVP.sln                 solution (stays at repository root)
src/                           application source code
├─ UAI.ZeroVP.DTO/             API contracts
├─ UAI.ZeroVP.Data/            entity, repositories, and JSON persistence
└─ UAI.ZeroVP.API/             web API, controllers, mapping, logging, MCP
tests/UAI.ZeroVP.Tests/        unit, integration, and performance tests
docs/                          documentation (architecture, logging, MCP, CI, benchmark)
scripts/                       multi-instance launcher, security scan, skill sync
SOUL.md                        AI agent identity and rules (references rules/, no duplication)
skills/issue-to-pr/            AI agent /issue-to-pr (source of truth; synced to .claude/ and .github/skills/)
skills/review-pr/              AI agent /review-pr - C# PR reviewer (source of truth; synced to .claude/ and .github/skills/)
nginx/                         reverse-proxy configuration for docker-compose
Dockerfile, docker-compose.yml containerization setup
```

Always build the application **from the repository root** - both `dotnet build` and `docker build`.
Docker hands-on case studies live on a separate `case-study` branch
(see [Docker learning materials](#docker-learning-materials)).

| Project | Type | Contents | Dependencies |
|---|---|---|---|
| `UAI.ZeroVP.DTO` | Class library | API contracts - `TodoItemDto`, `CreateTodoItemRequest`, `CreateWeeklyTodoItemsRequest`, `UpdateTodoItemRequest`, `InstanceInfoDto`, `StorageInfoDto`, enum `TodoPriority` | none |
| `UAI.ZeroVP.Data` | Class library | `TodoItem` entity, `ITodoRepository` abstraction, `InMemoryTodoRepository` (memory + startup/shutdown file load/save) and `SharedJsonFileTodoRepository` (shared multi-instance JSON file), file access (`IFileStorage`), sample data, DI registration | `DTO` |
| `UAI.ZeroVP.API` | ASP.NET Core Web API | Controllers, entity <-> DTO mapping, `TodoPersistenceHostedService`, instance identity, file logging, MCP server, OpenAPI/Swagger, middleware pipeline | `DTO`, `Data` |
| `UAI.ZeroVP.Tests` | xUnit | Unit, integration, and performance tests, see [README_TESTS.md](tests/UAI.ZeroVP.Tests/README_TESTS.md) | `API` |

Dependencies form a strict one-way chain: **DTO -> Data -> API**. Controllers depend only on
`ITodoRepository`, so swapping storage implementations does not touch controller code.
See [docs/architecture.md](docs/architecture.md) for layers, request flow, storage selection, and multi-instance architecture.

## Documentation

| Topic | Location |
|---|---|
| Architecture | [docs/architecture.md](docs/architecture.md) |
| Running and endpoints | [Running](#running), [Endpoints](#endpoints) |
| OpenAPI / Swagger | [Swagger](#swagger) - live at `/swagger` and `/openapi/v1.json` |
| Data storage and persistence | [Data storage](#data-storage) |
| Multiple instances on localhost | [Multiple instances on localhost](#multiple-instances-on-localhost) |
| Docker and Docker Compose | [Running with Docker](#running-with-docker) |
| Tests | [tests/UAI.ZeroVP.Tests/README_TESTS.md](tests/UAI.ZeroVP.Tests/README_TESTS.md) |
| Logging | [docs/logging.md](docs/logging.md) |
| MCP server | [docs/mcp.md](docs/mcp.md) |
| Weekly recurring tasks | [docs/weekly-recurring-todos.md](docs/weekly-recurring-todos.md) |
| CI pipeline and security scan | [docs/ci-pipeline.md](docs/ci-pipeline.md), [Security scanning](#security-scanning) |
| AI agent `/issue-to-pr` | [skills/issue-to-pr/SKILL.md](skills/issue-to-pr/SKILL.md), [docs/benchmark/](docs/benchmark/) |
| `/issue-to-pr` evaluation & remediation runs | [docs/issue-to-pr.md](docs/issue-to-pr.md) |
| AI agent identity and rules | [SOUL.md](SOUL.md) |
| AI agent `/review-pr` (C# reviewer) | [skills/review-pr/SKILL.md](skills/review-pr/SKILL.md), [skills/review-pr/agents/csharp-reviewer.md](skills/review-pr/agents/csharp-reviewer.md) |
| Final project & contribution report | [docs/final-project-report.md](docs/final-project-report.md) |

## Data storage

Data lives in a process-local in-memory repository (a `Dictionary` guarded by a lock), backed by JSON file
persistence (`JsonPersistence`) by default. On startup, tasks are loaded from the file; on graceful
shutdown, they are persisted back (`TodoPersistenceHostedService`). Writes are atomic: content is
written to a unique temporary file in the same directory and then replaces `todos.json`, so crashes
or concurrent saves never leave a half-written file.

On disk, `todos.json` uses `TodoJson.Options` serialization with `PascalCase` property names and
string enum values (unlike the HTTP API and MCP, which serialize as `camelCase`).

### Persistence configuration

Disk persistence is configured under the `JsonPersistence` section:

```jsonc
// appsettings.json
"JsonPersistence": {
  "Enabled": true,
  "FilePath": "data/todos.json"
}
```

- `Enabled` (`bool`, default `true`) - enables or disables disk persistence.
- `FilePath` (`string`, default `data/todos.json`) - relative or absolute path to the JSON file.
- `Shared` (`bool`, default `false`) - shared mode for concurrent instances; see [Shared storage](#shared-storage).
- `LockTimeoutMilliseconds` (`int`, default `10000`) - maximum wait time for acquiring the file lock in shared mode.

Settings can be overridden via environment variables (`__` separates sections):

```bash
JsonPersistence__Enabled=true
JsonPersistence__FilePath=data/todos.json
```

Startup behavior in default (non-shared) in-memory mode:

- a missing file is not an error: the app starts with sample data (`Todo__SeedSampleData=true`) or empty
  and creates the file on shutdown; logs record the actual in-memory task count;
- an empty file (only whitespace) is corrupted, not "no tasks": the app always writes at least `[]` (atomically),
  so an empty file was truncated or replaced from outside and may have held tasks; the startup stops as below;
- `null` entries inside the JSON array are skipped with a warning while valid tasks are loaded;
- a corrupted file (invalid JSON, `null` instead of an array, a task without id or title, a version below 1,
  an unknown priority or the same id twice) **stops the startup** with an error saying which file is corrupted
  and why. The file is left exactly as it is (no backup copy, no overwrite); repair or remove it and start again
  (see [Repairing a corrupted task file](#repairing-a-corrupted-task-file));
- an unreadable file (locked by another process or access denied) also stops the startup and is never overwritten.

The in-memory snapshot is written only when the application shuts down gracefully. A crash or `docker kill`
loses changes made since the start; use the shared mode (`JsonPersistence__Shared=true`) when every change must be
on disk immediately. In the shared mode a file that becomes corrupted while the app is running makes the task
endpoints answer `503 Service Unavailable` and `GET /health` reports `Unhealthy` until the file is repaired;
the file is never overwritten.

A relative `JsonPersistence:FilePath` is resolved against the application's content root (the project folder
with `dotnet run`, `/app` in the container), the same way as the log directory.

### Shared storage

In non-shared mode each process keeps data in memory and saves on shutdown, so two instances sharing
one file would overwrite each other. For concurrent instances, **shared mode** (`JsonPersistence__Shared=true`)
makes the **JSON file the single source of truth**:

- every read and write acquires a short-lived cross-process lock (`todos.json.lock`, paired with an in-process
  semaphore), reads the latest file content, applies any change, and writes to a temporary file that **atomically
  replaces** `todos.json` (`FileOptions.WriteThrough` when flushing durability is required);
- concurrent writes across instances are **serialized**: no update is lost and transient lock contention retries
  with short backoff up to `LockTimeoutMilliseconds` (must be greater than zero; only checked in the shared mode)
  before failing. The limit covers the whole wait, including the queue of requests inside one instance. The request then gets `503 Service Unavailable` with `Retry-After: 1` (event `4010 StorageLockTimedOut`).
  Permanent path/permission errors (e.g., `UnauthorizedAccessException` or `DirectoryNotFoundException`) fail
  immediately without waiting;
- nothing extra is flushed at shutdown because every mutation is already persisted;
- when multiple instances start simultaneously without an existing file, only the first seeds sample tasks;
- when the shared file is corrupted, the application does not start; if it becomes corrupted while running,
  task endpoints answer `503 Service Unavailable` (event `4009 StorageCorrupted`) and the file is **never overwritten
  or copied**. `GET /health` then reports `Unhealthy` (`503`), so Docker marks the replicas unhealthy too.
  Repair or remove the file and the next request works again. A merely busy lock is different: `GET /health` waits
  at most 3 s for it (below the 4 s timeout of the container probe) and then reports `Degraded` (`200`), so a
  temporary wait never marks a replica unhealthy;
- when JSON persistence is enabled, `GET /health` verifies write accessibility in the persistence directory and,
  in the shared mode, that the shared file can be read and contains valid tasks (a missing file is fine; an empty one is corrupted).

```bash
JsonPersistence__Enabled=true
JsonPersistence__Shared=true
JsonPersistence__FilePath=/absolute/path/data/todos.json   # identical path across all instances, preferably absolute
```

`scripts/run-instances.ps1` and `.sh` configure this automatically (`<repo>/data/todos.json`, overridable via
`-DataFile` / `DATA_FILE`). The file schema is identical between shared and non-shared modes.

Limitations: OS lock contention handling targets Windows, Linux, and macOS `.NET` semantics on local disks.
Network shares (NFS/SMB) may report different errno values and cannot be relied upon for cross-host file locking;
multi-host deployments should use a real database.

`GET /api/info` exposes the active storage configuration (without secrets):

```json
"storage": { "type": "SharedJsonFile", "persistent": true, "shared": true, "location": "/repo/data/todos.json" }
```

`type` is `InMemory`, `JsonFile` (single instance), or `SharedJsonFile`. Instances with the same `location` and
`shared: true` observe the same data. The endpoint has no authentication, so the absolute `location` is shown only
when `Info:ExposeStorageLocation` is `true` (`Info__ExposeStorageLocation=true`); it defaults to `true` in the
Development environment (`dotnet run`, `run-instances`, `docker-compose.yml`) and to `false` elsewhere, where
`location` is `null`.

### Startup behavior and seeding

When the application starts without an existing persistence file, four sample tasks are seeded if
`Todo:SeedSampleData` is enabled (one of them is already overdue, so `GET /api/todos/overdue` has something to
show). When a persisted file already exists, only the loaded tasks are used and no sample data is added.

Seeding is **off** by default (`appsettings.json`) and **on** in the Development environment
(`appsettings.Development.json`); Docker Compose sets `Todo__SeedSampleData=true` explicitly.

Disable sample seeding via configuration or environment variable:

```jsonc
// appsettings.Development.json
"Todo": { "SeedSampleData": false }
```

or `Todo__SeedSampleData=false`.

### Repairing a corrupted task file

The application never changes a corrupted `todos.json`, so nothing is lost, but someone has to fix it by hand.

**Where to find the reason.** At startup the error is logged as `1004 ApplicationFailed` (console and log file,
in Docker `docker compose logs api`); in the shared mode at run time as `4009 StorageCorrupted`. The message names
the file, the position of the bad task in the array (index from 0), its id and what is wrong, for example:

```text
Task storage file '/data/todos.json' is corrupted: the task at index 2 (id 5b0c...) has an empty title.
```

**What to fix.** Property names in the file are `PascalCase` (`Id`, `Title`, `Priority`, ...):

| Message says | Fix |
|---|---|
| not a valid array of tasks | Fix the JSON syntax (missing comma, bracket, quote) or a value of the wrong type. A missing required property (`Id`, `Title`, `CreatedAtUtc`) or an unknown `Priority` name is reported here too. |
| contains JSON null instead of an array | Replace `null` with `[]` (no tasks). |
| is empty | Restore the tasks from a copy, or write `[]` for no tasks. |
| has an empty id / the same id as an earlier task | Delete the task, or give it a new GUID. |
| has an empty title | Fill in `Title`. |
| has unknown priority | Use `Low`, `Normal` or `High`. |
| has version N, but versions start at 1 | Set `Version` to `1` or more (a missing `Version` is read as `1`). |

**Starting over** is also an option: delete the file (sample data is created again when `Todo:SeedSampleData`
is on), or write `[]` into it for no tasks. Keep a copy if the tasks matter.

**Where the file is.** With `dotnet run` it is `src/UAI.ZeroVP.API/data/todos.json`, with the helper scripts
`<repo>/data/todos.json`. In Docker it lives in the volume `todo-data`; copy it out, edit it and copy it back
(the `chown` gives it back to the application user, `docker compose cp` stores it as `root`):

```bash
docker compose cp storage:/data/todos.json ./todos.json
# edit ./todos.json
docker compose cp ./todos.json storage:/data/todos.json
docker compose exec storage chown 1654:1654 /data/todos.json
```

The shared mode reads the file on every request, so the API works again right away. Replicas that failed to
start are restarted by Docker (`restart: unless-stopped`); without Docker, start the application again.

## Running

```bash
dotnet run --project src/UAI.ZeroVP.API
```

The API listens on `http://localhost:5258`. `/` redirects to Swagger UI (or `/api/todos` when Swagger is disabled).
No port is hardcoded in application code; URLs are controlled entirely by configuration
(see [Multiple instances on localhost](#multiple-instances-on-localhost)).

## Endpoints

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/todos` | List tasks; optional filters `?isCompleted=true\|false` and `?userId=anna` |
| `GET` | `/api/todos/overdue` | Incomplete tasks due before current UTC time; optional `?asOfUtc=2026-11-18T10:00:00Z` (ISO 8601 with explicit offset `Z` or `±HH:MM`, otherwise `400`; encode `+` as `%2B` in URLs because unencoded `+` decodes as space and returns `400`) and `?userId=anna`; ordered by due date ascending, then priority descending |
| `GET` | `/api/todos/{id}` | Get task by ID |
| `POST` | `/api/todos` | Create task, optionally with `dueAtUtc` (explicit offset `Z` or `±HH:MM`, normalized to UTC) -> `201 Created` + `Location` header; duplicate ID -> `409 ProblemDetails` |
| `POST` | `/api/todos/repeat` | Create a weekly sequence of tasks (`repeatCount` + 1 items, 7 days apart) -> `201 Created` + task list, see [docs/weekly-recurring-todos.md](docs/weekly-recurring-todos.md); duplicate ID -> `409 ProblemDetails` |
| `PUT` | `/api/todos/{id}` | Full update including optional `dueAtUtc` (omitted or `null` clears due date; non-null requires explicit offset `Z` or `±HH:MM`); requires `version` (optimistic concurrency) -> `400`/`409` on validation/conflict |
| `POST` | `/api/todos/{id}/complete` | Mark task completed (idempotent if already completed; enforces optimistic concurrency on open tasks) |
| `DELETE` | `/api/todos/{id}` | Delete task -> `204 No Content` |
| `GET` | `/api/info` | Instance identity (`instanceId`, `urls`, `port`), active `storage`, machine name, environment, uptime, task count |
| `GET` | `/health` | Health probe - verifies write capability in the persistence directory when JSON persistence is enabled and, in the shared mode, that the shared file is valid; used by `docker-compose.yml` |
| `GET` | `/swagger` | Interactive Swagger UI |
| `GET` | `/openapi/v1.json` | Machine-readable OpenAPI 3.1 document |

Error responses use `ProblemDetails` (RFC 9457). Sample requests are included in `src/UAI.ZeroVP.API/UAI.ZeroVP.API.http`.

## Multiple instances on localhost

Multiple API instances can run side by side. Each instance gets its **own port**, a distinct **instance ID**,
its **own log file**, and shares **one JSON storage file** so tasks created on one instance are immediately visible
everywhere else (see [Shared storage](#shared-storage)).

### Running with helper scripts

```bash
# Linux / macOS / Git Bash: 3 instances on ports 5258, 5259, 5260
bash scripts/run-instances.sh 3 5258
```

```powershell
# Windows (PowerShell): equivalent
powershell -ExecutionPolicy Bypass -File scripts/run-instances.ps1 -Count 3 -BasePort 5258
```

The script builds the project once, launches `N` processes on consecutive ports, and terminates all of them on Ctrl+C.
Each instance receives `--urls`, an instance ID `api-1`, `api-2`, ... (`Instance__Id`), its own log file
(`FileLogging__IncludeInstanceId=true`), and the shared data path (`JsonPersistence__Shared=true`, `JsonPersistence__FilePath`).

| Setting | `run-instances.sh` | `run-instances.ps1` | Default |
|---|---|---|---|
| Instance count | 1st argument | `-Count` | `3` |
| First port | 2nd argument | `-BasePort` | `5258` |
| Instance ID prefix | `ID_PREFIX=node` | `-IdPrefix node` | `api` |
| Environment | `ASPNETCORE_ENVIRONMENT=Production` | `-EnvironmentName Production` | `Development` |
| Shared data file | `DATA_FILE=/path/todos.json` | `-DataFile` | `<repo>/data/todos.json` |
| Skip build | `NO_BUILD=1` | `-NoBuild` | builds first |

### Running manually

Pass the port via `--urls` (or `ASPNETCORE_URLS` / `urls`) in separate terminals. Start the second instance only after
the first build finishes, and pass distinct instance IDs and log settings alongside the **same shared data file**:

```bash
export JsonPersistence__Enabled=true JsonPersistence__Shared=true
export JsonPersistence__FilePath=/absolute/path/data/todos.json

Instance__Id=api-1 FileLogging__IncludeInstanceId=true \
  dotnet run --project src/UAI.ZeroVP.API --no-launch-profile --urls http://localhost:5258
Instance__Id=api-2 FileLogging__IncludeInstanceId=true \
  dotnet run --project src/UAI.ZeroVP.API --no-launch-profile --urls http://localhost:5259
```

Using port `0` (`--urls http://127.0.0.1:0`) lets the OS pick a free port; the assigned port appears in `/api/info` and
the console `ApplicationStarted` event.

### Identifying instances

1. **`GET /api/info`** returns `instanceId`, `urls`, `port`, `storage`, `machineName`, `environment`, `version`,
   `utcNow`, `uptime`, and `todoCount`:

   ```bash
   curl http://localhost:5258/api/info   # "instanceId": "api-1", "port": 5258, "storage": {...}
   curl http://localhost:5259/api/info   # "instanceId": "api-2", "port": 5259, same "storage.location"
   ```

2. **Log files** - `src/UAI.ZeroVP.API/logs/zerovp-api-1-yyyyMMdd.log`, `zerovp-api-2-yyyyMMdd.log`, ...
3. **Console** - `ApplicationStarted` logs the bound listening URLs.

### Verifying shared data

```bash
# Create task via instance 1 ...
curl -X POST http://localhost:5258/api/todos -H "Content-Type: application/json" -d '{"title":"From the first instance"}'
# ... and read it via instance 2
curl http://localhost:5259/api/todos
```

### Instance ID and port settings

| Setting | Configured via | Default |
|---|---|---|
| Port / address | `--urls`, `ASPNETCORE_URLS`, `urls` (`ASPNETCORE_HTTP_PORTS`, `Kestrel:Endpoints`) | `http://localhost:5258` with `launchSettings.json`, otherwise Kestrel default `5000` |
| Instance ID | `Instance__Id` (`Instance:Id` in `appsettings.json`) | `{MachineName}-{port}` (uses process ID if port is `0`) |
| Instance ID in log filename | `FileLogging__IncludeInstanceId=true` | `false` (`zerovp-yyyyMMdd.log`) |

When enabled, log filenames become `zerovp-{instanceId}-yyyyMMdd.log`. Characters invalid in filenames are sanitized to
`_`. Log retention (`RetainedFileCount`) removes old files belonging only to the **same instance**.

## Logging

The application writes structured JSON Lines logs for lifecycle events (`ApplicationStarting` / `Stopped` / `Failed`),
HTTP requests, and errors to daily files `logs/zerovp-yyyyMMdd.log` (or `zerovp-{instanceId}-yyyyMMdd.log` when
`FileLogging__IncludeInstanceId=true`; see [Multiple instances on localhost](#multiple-instances-on-localhost)).
Full schema, event catalog, and examples are in [docs/logging.md](docs/logging.md).
Log properties write finite `float` values as JSON numbers and `DateTimeOffset` values as ISO 8601 strings.

## MCP server (read-only, local development only)

The API can expose ToDo queries to MCP clients (MCP Inspector, GitHub Copilot, Gemini) at `/mcp`
with two read-only tools, `list_todos` and `get_todo`. They use the existing `ITodoRepository`; the REST API is unchanged.

**The endpoint has no authentication and is not safe to expose publicly.** It is served only when
`Mcp:Enabled` is `true`: `appsettings.Development.json` turns it on and `appsettings.json` keeps it
off by default. `docker-compose.yml` runs the `api` service with `ASPNETCORE_ENVIRONMENT=Development`,
so it sets `Mcp__Enabled=false` explicitly for that service - without it, every replica behind nginx
would expose `/mcp` on the published gateway port. Tools, manual testing with MCP Inspector, and client
configuration are in [docs/mcp.md](docs/mcp.md).

## Swagger

The OpenAPI document is generated by .NET 10 built-in OpenAPI support (`Microsoft.AspNetCore.OpenApi`)
and exposed at `/openapi/v1.json`. `Swashbuckle.AspNetCore.SwaggerUI` serves only the interactive UI at
`/swagger` - no second document generator is used.

Operation and schema descriptions come from XML documentation comments (`<GenerateDocumentationFile>` is
enabled in all three source projects). Swagger is enabled in `Development` and disabled in `Production`,
controllable via config or environment variable:

```jsonc
// appsettings.json
"Swagger": { "Enabled": true }
```

```bash
ASPNETCORE_ENVIRONMENT=Production Swagger__Enabled=true dotnet UAI.ZeroVP.API.dll
```

### What the OpenAPI documentation covers

| Status | Meaning | Response schema | Where |
|---|---|---|---|
| `200` / `201` / `204` | success | `TodoItemDto`, array of `TodoItemDto`, `InstanceInfoDto`, or empty body (`204`) | per endpoint |
| `400` | invalid input (body validation, missing/invalid `version`, invalid `isCompleted`, missing offset or bad format in `asOfUtc`/`dueAtUtc`/`firstDueAtUtc`) | `ValidationProblemDetails` | `POST`, `PUT`, `GET /api/todos`, `GET /api/todos/overdue`, `POST /api/todos/repeat` |
| `404` | task with `id` does not exist | `ProblemDetails` | endpoints taking `{id}` |
| `409` | state conflict: stored `version` differs from requested version (optimistic concurrency), the task's `version` reached its maximum value (`2147483647`), or duplicate task ID on create | `ProblemDetails` | `PUT`, `POST /api/todos/{id}/complete`, `POST /api/todos`, `POST /api/todos/repeat` |
| `500` | unhandled server error | `ProblemDetails` | all endpoints |

`priority` is serialized as a string (`Low`, `Normal`, `High`). OpenAPI schemas carry example values used by
Swagger UI.

A task can carry an optional `userId` (any string up to 200 characters, e.g., username or email) as a future
authentication placeholder. Filtering with `?userId=` is case-insensitive; an empty `?userId=` returns only tasks without an owner. Sending `userId` more than once returns `400`.
`PUT` performs a full replacement: omitted or empty `userId` clears assignment (`null`), and omitted or `null`
`dueAtUtc` clears the due date (provided `dueAtUtc` and `firstDueAtUtc` in `POST /api/todos/repeat` require
an explicit `Z` or `±HH:MM` offset and normalize to UTC). `POST /api/todos` accepts the same optional `dueAtUtc`.

#### Optimistic concurrency (`version`)

Every task carries a numeric `version` returned by `TodoItemDto` (starts at `1` on creation and increments by `1` on
every state-changing `PUT`/`complete`). `PUT /api/todos/{id}` requires `version` (`400` if missing or non-positive);
`POST /api/todos/{id}/complete` reads the current item and compares its version atomically in the repository.
Concurrent updates from a stale read return `409 Conflict` without modifying data, preventing silent last-write-wins overwrites.

1. Start the API: `dotnet run --project src/UAI.ZeroVP.API`.
2. Open interactive docs: `http://localhost:5258/swagger`.
3. Machine-readable spec (OpenAPI 3.1): `http://localhost:5258/openapi/v1.json`.

### Quick test

```bash
curl http://localhost:5258/api/todos
curl -X POST http://localhost:5258/api/todos \
  -H "Content-Type: application/json" \
  -d '{"title":"Write a Dockerfile","priority":"High"}'
curl "http://localhost:5258/api/todos?userId=anna"
curl -X POST http://localhost:5258/api/todos -H "Content-Type: application/json" -d '{"title":"Task for Anna","userId":"anna"}'
curl http://localhost:5258/api/info
```

## Security scanning

The repository includes automated security checks (vulnerable packages, static analyzers, secret detection).
Run locally via `powershell -ExecutionPolicy Bypass -File scripts/security-scan.ps1`; in GitHub Actions this runs
as the `security-scan` job. Details are in [docs/ci-pipeline.md](docs/ci-pipeline.md).

## Encoding note

C# source files are stored as **UTF-8 with BOM** (`charset = utf-8-bom` in `.editorconfig`). The compiler reads UTF-8
without a BOM too; the BOM is a team convention so that older editors and tools do not guess the system code page. Markdown files use UTF-8 without BOM and LF line endings.

### Git blame without formatting commits

Bulk formatting commits are listed in `.git-blame-ignore-revs`. GitHub ignores them automatically; locally run:

```bash
git config blame.ignoreRevsFile .git-blame-ignore-revs
```

## Docker learning materials

Three independent Docker case studies (each containing five exercises with student prompts and commented solutions)
are built on top of this application, progressing from Case Study A to C on the separate **`case-study`** branch
(`git switch case-study`):

| Case study | Level | Topic |
|---|---|---|
| [A - Dockerfile layering](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/tree/case-study/case-study-a-dockerfile) | Beginner | Progressive Dockerfile optimization from 1.34 GB down to a hardened 352 MB image |
| [B - Tooling and workflows](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/tree/case-study/case-study-b-tooling) | Intermediate | Container lifecycle, diagnosing broken containers, image layers, registries |
| [C - Application configuration](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-4/tree/case-study/case-study-c-configuration) | Advanced | One image across environments: env vars, config files, source precedence, secrets |

Case study materials and repository documentation are written in **English**. Always build from the repository root
on `case-study` using `-f`:

```bash
docker build -f case-study-a-dockerfile/02-multi-stage-build/Dockerfile -t zerovp:a02 .
```

Per-example `.dockerignore` files sit alongside their Dockerfiles as `<dockerfile-name>.dockerignore` because all examples
share one build context (in regular single-Dockerfile projects, `.dockerignore` belongs at the repository root).

## Running with Docker

The target containerized deployment runs **multiple API replicas sharing one storage volume** behind nginx (`Dockerfile`,
`.dockerignore`, `docker-compose.yml`, and `nginx/default.conf`). GitHub Actions CI runs without Docker and does not
build container images.

```text
client ──> gateway (nginx, port 5258) ──> api x N (replicas, internal port 8080 only)
                                              │
                                              └──> storage (volume todo-data, file /data/todos.json)
```

| Service | Role |
|---|---|
| `storage` | Owns the named volume `todo-data` with the shared JSON file; prepares volume permissions and reports `healthy` |
| `api` | API service scaled via `--scale api=N`; waits for healthy `storage`; exposes no direct host port |
| `gateway` | nginx reverse proxy and sole host entry point (`http://localhost:5258`), load-balancing across replicas after `api` passes health checks |

Storage uses [shared JSON mode](#shared-storage) (`JsonPersistence__Shared=true`, `JsonPersistence__FilePath=/data/todos.json`),
so tasks persist across API restarts and container recreations.

### Starting and scaling

```bash
# Build image and start 3 API replicas, storage, and nginx gateway
docker compose up --build -d --scale api=3

# Verify status (storage, api x 3, and gateway should be "healthy")
docker compose ps

# Scale dynamically while running (nginx discovers updated replicas automatically)
docker compose up -d --scale api=5 --no-recreate
docker compose up -d --scale api=2 --no-recreate
```

Override the host gateway port via `GATEWAY_PORT` (default `5258`), e.g. `GATEWAY_PORT=8081 docker compose up -d --scale api=3`.

### Verifying distinct replicas

Each replica returns its unique `instanceId` (container hostname + port, e.g., `3f9c1a2b7d10-8080`) in `GET /api/info`,
and nginx sets `X-Upstream-Addr`:

```bash
for i in 1 2 3 4 5 6; do curl -s http://localhost:5258/api/info | grep -o '"instanceId":"[^"]*"'; done
curl -si http://localhost:5258/api/info | grep -i x-upstream-addr
```

All replicas report `"type":"SharedJsonFile"`, `"shared":true`, `"location":"/data/todos.json"`.

### Verifying shared data

```bash
# Create a task via the gateway (handled by any replica) ...
curl -X POST http://localhost:5258/api/todos -H "Content-Type: application/json" \
  -d '{"title":"Task from the first replica"}'

# ... visible through every subsequent request regardless of replica
for i in 1 2 3 4 5 6; do curl -s http://localhost:5258/api/todos | grep -c "Task from the first replica"; done
```

Each line should print `1`.

### Verifying persistence across restarts

```bash
docker compose restart api                              # restart replicas
docker compose up -d --force-recreate --scale api=3 api # recreate replicas
curl -s http://localhost:5258/api/todos                 # tasks remain intact
```

### Viewing logs

Each replica writes its own log file `/app/logs/zerovp-<instanceId>-yyyyMMdd.log` (`FileLogging__IncludeInstanceId=true`):

```bash
docker compose logs api            # all replicas
docker compose logs -f api         # follow
docker compose logs gateway        # nginx access log
```

### Cleanup

```bash
docker compose down        # stop and remove containers; todo-data volume persists
docker compose down -v     # also remove todo-data volume (next startup seeds sample tasks)
```

### Configuration

Settings are passed via environment variables in `docker-compose.yml`:

| Variable | Meaning |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | ASP.NET Core hosting environment |
| `Swagger__Enabled` | Enables Swagger UI (`http://localhost:5258/swagger`) |
| `Todo__SeedSampleData` | Seeds sample tasks when no data file exists yet (only the first concurrent replica writes them) |
| `JsonPersistence__Enabled`, `JsonPersistence__Shared`, `JsonPersistence__FilePath` | Shared storage path inside `todo-data`, identical across all replicas |
| `FileLogging__Directory`, `FileLogging__IncludeInstanceId` | Log folder and per-replica filename suffix |
| `Instance__Id` | Optional fixed instance ID; defaults to `{container-hostname}-{port}` |
| `Mcp__Enabled` | Controls the unauthenticated `/mcp` endpoint; explicitly pinned to `false` in `docker-compose.yml` because `ASPNETCORE_ENVIRONMENT=Development` would otherwise enable `Mcp:Enabled` from `appsettings.Development.json` - **do not remove this override**, see [docs/mcp.md](docs/mcp.md#turning-it-on-and-off) |

Containers run as a non-root user listening on port `8080`. Health checks query `/health` via a built-in helper binary
because the runtime image does not install `curl`.

### Limitations

File locking works reliably only on a single-host local volume (see [Shared storage](#shared-storage)). Do not use
Windows/macOS bind-mounted host shares or NFS/SMB; multi-host production deployments require a database.

`docker compose restart api` restarts **all `api` replicas simultaneously**, so nginx briefly returns `502 Bad Gateway`
until at least one replica passes its health check again. For zero-downtime restarts, restart containers individually
(`docker restart <container-name-or-id>`) or use an orchestrator with rolling updates (Kubernetes, Docker Swarm).
