# Architecture overview

UAI.ZeroVP is a small ToDo REST API on ASP.NET Core (.NET 10). This page
describes how the code is split into projects, how a request travels through
the application, where the data lives, and how several instances share it.
Details of individual features are in the linked documents.

## Projects and layers

```mermaid
flowchart LR
    DTO["UAI.ZeroVP.DTO<br/>API contract"]
    Data["UAI.ZeroVP.Data<br/>entity, repositories, persistence"]
    API["UAI.ZeroVP.API<br/>controllers, mapping, hosting"]
    Tests["UAI.ZeroVP.Tests<br/>unit and integration tests"]
    Data --> DTO
    API --> DTO
    API --> Data
    Tests --> API
```

The arrows point from a project to the projects it references (the test project
references the API project and reaches the others through it). The chain
**DTO → Data → API** is one-way: the contract knows nothing about storage, and
storage knows nothing about HTTP.

| Project | Folder | Contents |
|---|---|---|
| `UAI.ZeroVP.DTO` | `src/UAI.ZeroVP.DTO/` | Request and response types: `TodoItemDto`, `CreateTodoItemRequest`, `CreateWeeklyTodoItemsRequest`, `UpdateTodoItemRequest`, `InstanceInfoDto`, `StorageInfoDto`, enum `TodoPriority`. Validation attributes live here. |
| `UAI.ZeroVP.Data` | `src/UAI.ZeroVP.Data/` | Entity `TodoItem`, interface `ITodoRepository`, the two implementations `InMemoryTodoRepository` and `SharedJsonFileTodoRepository`, file access (`IFileStorage`, `PhysicalFileStorage`), JSON format (`TodoJson`), sample data, options and DI registration (`AddTodoData`). |
| `UAI.ZeroVP.API` | `src/UAI.ZeroVP.API/` | `TodosController`, `InfoController`, entity ↔ DTO mapping (`TodoMapper`), `TodoPersistenceHostedService`, instance identity, file logging and request logging middleware, MCP server, OpenAPI and Swagger setup in `Program.cs`. |
| `UAI.ZeroVP.Tests` | `tests/UAI.ZeroVP.Tests/` | xUnit tests: repositories, mapping, controllers, API over `WebApplicationFactory`, persistence, logging, MCP, Docker Compose configuration, performance. See [README_TESTS.md](../tests/UAI.ZeroVP.Tests/README_TESTS.md). |

Rules that keep the layers apart:

- Controllers work only with `ITodoRepository`, never with a concrete
  repository class, and never return the `TodoItem` entity. Every response
  goes through `TodoMapper` to a DTO.
- Filtering and sorting happen in the repository, not in the controller. The controller and the MCP
  tools describe what they want with `TodoQuery` / `OverdueTodoQuery` (`Data/Querying`); `TodoQueryMapper`
  turns the optional `isCompleted` flag of the public contracts into `TodoCompletionStatus`. A `null`
  `UserId` means every owner, an empty string tasks without an owner.
- The data layer has no reference to ASP.NET Core.

## Request flow

```mermaid
flowchart LR
    Client --> EH["UseExceptionHandler<br/>500 as ProblemDetails"]
    EH --> RL["UseRequestLogging<br/>one log entry per request"]
    RL --> SC["UseStatusCodePages"]
    SC --> C["TodosController /<br/>InfoController"]
    C --> M["TodoMapper"]
    C --> R["ITodoRepository"]
    R --> F[("todos.json")]
```

1. The exception handler turns unhandled exceptions into `500` responses in
   the `ProblemDetails` format (RFC 9457).
2. The request logging middleware writes one structured entry per request
   (method, path, status code, duration). See [logging.md](logging.md).
3. `[ApiController]` validates the request body against the DTO attributes
   and returns `400` with `ValidationProblemDetails` on failure.
4. The controller calls the repository and maps the result to a DTO.
   A missing task returns `404` with `ProblemDetails`.

Besides the controllers, `Program.cs` maps `/health` (health check),
`/openapi/v1.json` and `/swagger` (when Swagger is enabled), `/mcp` (when MCP is
enabled) and a redirect from `/`.

## Storage

`AddTodoData` registers one `ITodoRepository` singleton. Which
implementation is used depends on the `JsonPersistence` configuration section:

| `JsonPersistence:Enabled` | `JsonPersistence:Shared` | Repository | Behavior |
|---|---|---|---|
| `false` | any | `InMemoryTodoRepository` | Data lives only in process memory and is lost on restart. |
| `true` | `false` (default) | `InMemoryTodoRepository` | Data lives in memory. `TodoPersistenceHostedService` loads `todos.json` at startup and saves it on shutdown. |
| `true` | `true` | `SharedJsonFileTodoRepository` | The file is the single source of truth. Every operation takes a file lock (`todos.json.lock`), reads the file, applies the change and writes it back. |

All writes to `todos.json` are atomic: content is written to a unique temporary file in
the same directory (`PhysicalFileStorage` pairs `FileOptions.Asynchronous` with
`FileOptions.WriteThrough` when flush-to-disk durability is enabled, trading extra write-through
overhead for crash durability) and then replaces the original. Both repositories read the file
through `TodoFileReader`: a corrupted file (invalid JSON, `null` instead of an array, a task without
id or title, a version below 1, an unknown priority, a repeated id) throws
`TodoStorageCorruptedException` and the file is never modified or copied. At startup that stops the
application (`TodoPersistenceHostedService` also skips the shutdown save after a failed load); in
`SharedJsonFile` mode at run time the API answers `503` (`TodoStorageExceptionFilter`) until the
file is repaired. The in-memory snapshot is written only on a graceful shutdown. When JSON persistence
is enabled, `/health` (`JsonPersistenceDirectoryHealthCheck`) verifies directory write permissions; in
`SharedJsonFile` mode `SharedStorageFileHealthCheck` also reads the shared file under the file lock and
reports `Unhealthy` when it is corrupted, so the health state matches the `503` answers of the API.
When the file lock is merely busy, the check waits at most 3 s (below the 4 s timeout of the container
probe) and reports `Degraded`, which keeps `/health` at `200`: a temporary wait is not a reason to restart
or drop a replica.
Cross-process lock-contention codes match Windows, Linux, and macOS `.NET` behavior, whereas NFS/SMB
shares may surface distinct errno codes and are unsupported for shared file locking.
Configuration, seeding, and startup behavior are described in the [README](../README.md#data-storage).

`ITodoRepository.UpdateAsync(item, expectedVersion)` writes a task only if
`expectedVersion` still matches the version currently stored (optimistic
concurrency, §4.1 of `skills/issue-to-pr/rules/architecture.md`); `TodosController`
uses it for `Update` and `Complete`. The version check and the write happen as
one atomic step in both repositories (under a lock around the in-memory
dictionary for `InMemoryTodoRepository`, inside the existing file lock for
`SharedJsonFileTodoRepository`). The repository alone computes the new version and
keeps `CreatedAtUtc`, and returns the stored task in `TodoUpdateOutcome`; the
argument rules are shared by both implementations (`TodoRepositoryRules`). A concurrent request for the same
task that read before this one wrote gets `TodoUpdateResult.VersionConflict`
(the API turns that into `409 Conflict`) instead of silently discarding the
change with a stale, last-write-wins overwrite (see issue `0VP-T4-F13`).
A task whose stored version is `int.MaxValue` gets `TodoUpdateResult.VersionExhausted`
(also `409`): incrementing it would overflow to a negative version that the file
reader rejects as corrupted on the next start.

## Several instances

Each instance has an identity (`InstanceIdentity`): the ID comes from
`Instance:Id`, or is derived from the machine name and port. `GET /api/info`
returns it together with the storage in use, so a client can see which instance
answered.

- **Localhost:** `scripts/run-instances.sh` / `run-instances.ps1` start
  several instances on consecutive ports with a shared `todos.json`.
  See the [README](../README.md#multiple-instances-on-localhost).
- **Docker Compose:** `docker-compose.yml` runs a `storage` service that owns
  the `todo-data` volume, `api` replicas (one by default, three with
  `docker compose up --scale api=3`) that all use
  `/data/todos.json` in shared mode, and an nginx `gateway` that load-balances
  requests on port `5258` and retries a different replica on connection errors.
  See the [README](../README.md#running-with-docker).

```mermaid
flowchart LR
    Client -- ":5258" --> GW["gateway<br/>nginx"]
    GW --> A1["api 1"]
    GW --> A2["api 2"]
    GW --> A3["api 3"]
    A1 & A2 & A3 --> V[("todo-data volume<br/>/data/todos.json")]
```

Each replica writes its own log file (`zerovp-<instanceId>-yyyyMMdd.log`), so
log files never collide.

## Cross-cutting features

| Feature | Where | Documentation |
|---|---|---|
| OpenAPI and Swagger UI | `Program.cs` (`AddOpenApi`, schema and document transformers), XML comments in all projects | [README – Swagger](../README.md#swagger) |
| File logging | `src/UAI.ZeroVP.API/Logging/` | [logging.md](logging.md) |
| MCP server (read-only) | `src/UAI.ZeroVP.API/Mcp/` | [mcp.md](mcp.md) |
| Weekly recurring tasks | `TodosController.CreateWeekly`, `TodoMapper` | [weekly-recurring-todos.md](weekly-recurring-todos.md) |
| CI and security scanning | `.github/workflows/`, `scripts/security-scan.ps1` | [ci-pipeline.md](ci-pipeline.md) |
| AI agents (`/issue-to-pr`) | `skills/issue-to-pr/`, generated copy in `.claude/` | [SKILL.md](../skills/issue-to-pr/SKILL.md) |
