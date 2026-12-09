# Backend unit tests

Location: `tests/UAI.ZeroVP.Tests` (xUnit, .NET 10).

Run all tests from the repository root:

    dotnet test

This also runs the load tests (`FullApiPerformanceTests`, 2500 concurrent requests per endpoint). To run the same set as CI (everything except `Category=Performance`):

    dotnet test --filter "Category!=Performance"

On Windows, set `$env:Logging__EventLog__LogLevel__Default = 'None'` first: otherwise `JsonPersistenceHealthCheckTests` can fail with `ObjectDisposedException` from the Windows EventLog provider during host shutdown (Linux CI is not affected; see [docs/final-project-report.md](../../docs/final-project-report.md)).

| File | What it tests | How |
|---|---|---|
| TodoItemTests | `TodoItem.Clone()` | Clone has equal values but is an independent object |
| TodoQueryMapperTests | `TodoQueryMapper` | `isCompleted` flag to `TodoCompletionStatus`; `userId` passed through unchanged (`null`, empty, value) |
| TodoMapperTests, TodoMapperCompletionTests, TodoMapperApplyToTests | Mapping request to entity, completion state, applying updates | Direct calls of static mapper methods; checks trimming, blank description becomes null, `CompletedAtUtc` rules |
| InMemoryTodoRepositoryTests, ...SeedTests, ...QueryTests, ...WriteTests | In-memory repository | Real repository without seed data; add, get, update, delete, sorting, filtering, copies, duplicate id, null argument, pre-cancelled token |
| DataRegistrationTests | DI registration `AddTodoData` | Small `ServiceCollection`; singleton, options, disabled seed |
| RequestValidationTests, RequestValidationBoundaryTests | Validation attributes of request DTOs | `Validator.TryValidateObject`; title 200 characters, description 1000 characters, empty title, invalid priority |
| TodosControllerTests, TodosControllerUpdateTests, InfoControllerTests | API controllers | Controller is called as a normal class (no HTTP server); checks the result type (Ok, Created, NoContent, 404, 409 for a conflict or an exhausted version) and its content |
| TodoMapperDueDateTests | `DueAtUtc` in mapping | `ToDto` copies it, `ToEntity` without a due date leaves it empty, `ApplyTo` clears it when omitted and normalizes it to UTC, `SetCompletionState` keeps it |
| InMemoryTodoRepositoryAddRangeTests | `AddRangeAsync` and its all-or-nothing contract | Real repository; order, copies, due dates, duplicate id inside the batch, id already stored (rollback), null item, concurrent readers never see a partial batch, sort order of one sequence |
| WeeklyRequestValidationTests | Validation of `CreateWeeklyTodoItemsRequest` | `Validator.TryValidateObject`; `repeatCount` 0/1/52/53, missing first due date, title/description limits, last occurrence beyond the supported date range |
| TodoMapperWeeklyTests | Weekly date calculation in `ToEntities` | Direct calls; occurrence count, exactly 7 days apart, month/year/leap-day/DST boundaries, UTC normalization, copied fields, every occurrence starts incomplete |
| TodosControllerWeeklyTests | `POST /api/todos/repeat` action | Controller as a normal class with a fixed clock; 201, occurrences, persistence, independence of occurrences, log event |
| InstanceIdentityTests | Instance id and port from configuration | `ConfigurationBuilder` with in-memory values; explicit id, default `{MachineName}-{port}`, `urls` / `http_ports` / Kestrel endpoint, no hardcoded port, port 0, address parsing |
| InfoControllerTests (instance part) | `instanceId`, `urls`, `port` in `GET /api/info` | Controller as a normal class with a fake `IServer`; real vs. configured address, two instances differ |
| InstanceInfoApiTests | Several instances side by side | Two `WebApplicationFactory` hosts with different id/port; `/api/info` fields (new and existing), separate log files, default log file name unchanged |
| SharedJsonFileTodoRepositoryTests | Shared JSON file storage | Several repositories on one temp file: visibility of add/update/delete, atomic batch, seeding once, corrupted or empty file (every operation throws, the file is never overwritten, usable again after repair), 6 x 20 concurrent writers lose nothing, lock timeout, lock released |
| SharedStorageRegistrationTests | Which repository DI registers | Snapshot by default, shared with `Shared=true`, disabled persistence wins, options built lazily, storage descriptor |
| TestHostPersistenceIsolationTests | Test host switches persistence off itself | `WebApplicationFactory` with `DisableJsonPersistence()` (`TestHostBuilderExtensions`); `/api/info` reports in-memory, non-persistent storage. The API no longer detects the test runner, so every test host that is not about persistence must call this extension |
| SharedStorageApiTests | Two API hosts, one shared file | Create on A -> read on B, update/delete visibility, 80 simultaneous POSTs to both hosts, seeding once, restart keeps data, `/api/info` `storage`, corrupted file: `503` at run time, startup fails at start, file unchanged |
| InstanceStartupTests | Real Kestrel on port 0 | 6 hosts started at once get different real ports, each answers on its own address |
| MultiProcessInstanceTests (`Category=MultiProcess`) | Real OS processes | Concurrent startup on port 0, create on A -> read on B, 60 simultaneous POSTs across 3 processes (no lost data, no file-in-use errors, valid JSON), restart keeps data, corrupted or empty file stops the process with exit code 1 in both modes (file unchanged) |
| McpServerIntegrationTests, McpDisabledByDefaultTests (`Category=Mcp`) | MCP server at `/mcp` | Real API process on a free local port with 120 tasks and the official MCP client over HTTP: lists the tools, calls `list_todos` (no filter, `isCompleted`, `userId`, both, unknown user) and `get_todo` (found, same as REST, unknown ID, invalid ID); `/mcp` answers 404 unless `Mcp:Enabled=true` |
| ResponseContentTypeApiTests | Media types of API responses | `WebApplicationFactory`; successful `GET /api/todos`, `/api/todos/overdue`, `/api/info` -> `application/json`; `404` and an invalid `asOfUtc` -> `application/problem+json` (guards against a controller-level `[Produces]` turning errors into plain JSON) |
| SharedStorageFileHealthCheckTests | `SharedStorageFileHealthCheck` (shared-mode part of `GET /health`) | Real repository on a temp file; not shared, missing file and file with no tasks -> healthy (no file is created); invalid JSON, `null`, empty file or invalid record -> unhealthy without leaking the path, file unchanged; held lock (lock timeout, or the check's own 3 s wait limit) -> degraded without leaking the path, answers before the lock timeout; cancellation |
| TodoMcpToolsStorageTests | MCP tools when storage fails | `TodoMcpTools` called as a normal class on a temp file; corrupted file or held lock -> `McpException` with a short message without the path, one log entry (Error / Warning) with the original exception, file unchanged |
| LogFileNamingTests, JsonFileLoggerProviderInstanceTests | Log file naming per instance | File name with/without instance id, sanitizing, two providers in one folder write two files, retention never deletes another instance's files |
| WeeklyTodosApiTests | `POST /api/todos/repeat` over HTTP | `WebApplicationFactory`; JSON binding and the standard 400 response for 16 invalid bodies, no task created |
| UserIdFilterTests | `UserIdFilter.FromOptionalArgument` (MCP) | Blank means no filter, values are trimmed |
| InMemoryTodoRepositoryUserTests | `userId` on the in-memory repository | Real repository; `AddAsync` persists `userId`, stores `null` when omitted |
| TodosControllerUserTests | `userId` filter on `GetAll` | Controller as a normal class; returns only the matching user's tasks |
| TodosOverdueApiTests | `GET /api/todos/overdue` over HTTP | `WebApplicationFactory`; filtering and ordering, `userId` (padded/empty/whitespace), `asOfUtc` validation (missing offset, empty, trailing newline, unescaped `+`, ten fractional digits), explicit offset accepted |
| TodosUserFilterApiTests | `GET /api/todos?userId=...` over HTTP | `WebApplicationFactory`; "My Tasks" view end to end - query binding, filtering, combination with `isCompleted`, data isolation between users |
| PhysicalFileStorageTests | `PhysicalFileStorage.WriteAllTextAsync` (0VP-T4-F12) | Replaces the target file atomically; an interrupted or concurrent save never leaves a partially written or temporary file |
| TodoPersistenceUnitTests | `TodoPersistenceHostedService` and JSON (de)serialization | Fake file storage; load/save round-trip, missing file, corrupted file (invalid JSON or record, duplicate id, empty file: exception, file unchanged), stable save order, null entries, seeding, shutdown save, concurrent saves are serialized |
| TodoPersistenceIntegrationTests | File persistence end to end | Real file storage on a temp path; save and reload across instances, file created on first save |
| DockerComposeStaticConfigurationTests | `docker-compose.yml` static check (0VP-T4-F10) | Parses the file without Docker; fails unless the effective `Mcp__Enabled` of the `api` service is `false` |
| DockerComposeMcpBehaviorTests | `docker-compose.yml` environment at runtime | Starts the real app with the `api` service's environment from the compose file; `/mcp` answers 404, REST API keeps working, negative control without `Mcp__Enabled` proves the test can fail |
| AsOfUtcModelBinderTests | `AsOfUtcModelBinder` (`?asOfUtc=`) | Direct binder calls; omitted value, explicit offsets (`Z`, `z`, `±HH:mm`), up to 9 fractional digits, rejection of empty and offsetless values |
| UserIdQueryModelBinderTests | `UserIdQueryModelBinder` (`?userId=`) | Direct binder calls; omitted value is `null`, empty value is an empty string, present value is trimmed |
| ExplicitOffsetDateTimeOffsetJsonConverterTests | `ExplicitOffsetDateTimeOffsetJsonConverter` | JSON (de)serialization; timestamps without an explicit UTC/offset suffix are rejected |
| TodosUpdateDueAtUtcApiTests | `PUT /api/todos/{id}` and `dueAtUtc` over HTTP | `WebApplicationFactory`; offsetless value -> 400, non-zero offset normalized to UTC, omitted or `null` clears the due date |
| JsonPersistenceHealthCheckTests | `GET /health` persistence probe | Healthy without leaving a probe file; inaccessible directory -> unhealthy without leaking the path; cancellation |
| OptionsValidationStartupTests | Startup validation of configuration options | Invalid and boundary numeric options, blank paths for enabled file options, default Development configuration |
| StorageInfoDtoTests | `StorageInfoDto` | Structural record equality |
| InMemoryTodoRepositoryPersistenceTests | `InMemoryTodoRepository.LoadAsync` | Missing directory/file with and without seed data, deferred seeding, cancellation |
| TodoPersistenceHostedServiceTests | `TodoPersistenceHostedService` | Flush on success, shutdown timeout, non-cancellation errors, skipped flush for disabled/shared persistence, no shutdown save after a failed load |
| TodoRepositoryContractTests | Both repositories against the same rules | Version 1 on add, empty id, duplicate id in a batch, argument errors thrown synchronously, update keeps `CreatedAtUtc` and returns the stored task, `VersionExhausted` at `int.MaxValue` (file stays readable), null query, empty `userId` filter |
| JsonFileLoggerProviderTests, JsonFileLoggerProviderBackpressureTests, JsonLogEntryFormatterTests, LogSanitizerTests | JSONL file logger | Entry format and sanitization, bounded queue with counted drops, flush on dispose |
| RequestLoggingMiddlewareTests, ApplicationLifecycleLoggingTests, FileLoggingEnabledOverrideTests | Request and lifecycle logging | Success, client and server errors, excluded paths, unhandled exceptions, start/stop events, `FileLogging:Enabled` override |
| TitleLogInjectionTests | Log injection defense (CWE-117) | Line breaks in a title (`POST /api/todos` and `/repeat`) cannot forge log lines |

Tests follow the Arrange-Act-Assert pattern. They need no database, network or Docker (except `DockerComposeMcpBehaviorTests`/`DockerComposeStaticConfigurationTests`, which read `docker-compose.yml` but do not start Docker).
`Program.cs` (application startup) is covered indirectly by every test that boots the app through `WebApplicationFactory<Program>` (e.g. `InstanceInfoApiTests`, `SharedStorageApiTests`, `WeeklyTodosApiTests`, `TodosOverdueApiTests`, `TodosUserFilterApiTests`) and directly by `InstanceStartupTests` and `MultiProcessInstanceTests`, which start the real Kestrel host.

# Performance & Load Testing

The project includes tests (`FullApiPerformanceTests.cs`) that verify whether every API endpoint meets the maximum response time requirement of 500 ms. These tests use `WebApplicationFactory` and run in-memory, which means they measure the performance of the application code without network latency or real database delays. The results therefore do not cover the full deployment (e.g. a Docker container behind a reverse proxy).

## What is tested

All endpoints are covered:

| Method | Endpoint |
|---|---|
| GET | `/api/info` |
| GET | `/api/todos` |
| GET | `/api/todos/overdue` |
| GET | `/api/todos/{id}` |
| POST | `/api/todos` |
| POST | `/api/todos/repeat` |
| PUT | `/api/todos/{id}` |
| POST | `/api/todos/{id}/complete` |
| DELETE | `/api/todos/{id}` |

Each endpoint is tested in two ways:

- **Single user:** one request after a warm-up request.
- **Multi-user:** 2500 concurrent requests. The assertion is made on the slowest request.

## How the tests work

- Only the request itself is measured. Preparing test data and cleanup are not included in the measured time.
- Endpoints with `{id}` get a freshly created todo for every simulated user, so concurrent PUT, complete or DELETE requests do not collide on the same item.
- After each test, the todos created by the test are deleted, so the tests do not affect each other (the application instance is shared within the test class).
- The application runs with its normal logging configuration, including the console logger.

## Running the tests

Run from the repository root (the folder with `UAI.ZeroVP.sln`):

    dotnet test --logger "console;verbosity=detailed" --filter "FullyQualifiedName~FullApiPerformanceTests"

To save the results to a file, use the TRX logger:

    dotnet test --logger "console;verbosity=detailed" --logger "trx;LogFileName=results.trx" --filter "FullyQualifiedName~FullApiPerformanceTests"

The file is saved to `tests/UAI.ZeroVP.Tests/TestResults/`.

Note: do not redirect the console output (`> file.txt`) when running the load tests. The application writes a log line for every request to the console, and slow console output can delay responses and make the tests fail on the 500 ms limit.

### Performance test configuration

Performance tests run against the in-memory test server with the `Production`
configuration. JSON persistence is disabled, so the shared storage file used by
Docker is not measured.
