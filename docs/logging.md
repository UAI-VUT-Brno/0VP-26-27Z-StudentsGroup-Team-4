# Application Logging

The API persists structured logs covering **application start and shutdown**, **every HTTP request**,
and **errors**. Each entry captures a UTC timestamp, event identifier, outcome (`result`), and any error details.

## Overview: mechanism and storage

| Aspect | Behavior |
|---|---|
| **Provider** | Standard `Microsoft.Extensions.Logging` (`ILogger`) + custom `JsonFileLoggerProvider` (zero extra logging NuGet packages). |
| **Format** | JSON Lines - one JSON object per line, UTF-8 without BOM, `\n` line endings. |
| **Storage** | Daily files under `logs/` (relative to application root): `zerovp-yyyyMMdd.log` (UTC date), or `zerovp-{instanceId}-yyyyMMdd.log` when `FileLogging__IncludeInstanceId=true`. |
| **Retention** | Keeps the 14 newest files (`RetainedFileCount`); older files are pruned upon daily rollover. |
| **Console** | Remains enabled unchanged (`docker logs` continues working). |

File writes run asynchronously over a bounded background queue so slow disk I/O does not block HTTP responses.
Write failures (full disk, missing permissions) are reported to `stderr` without crashing the API.

Implementation lives under `src/UAI.ZeroVP.API/Logging/` and integrates in `Program.cs` via `AddApplicationLogging`,
`UseRequestLogging`, and managed lifecycle logging around host start/stop.

### Log file locations

| Execution mode | Log directory |
|---|---|
| `dotnet run --project src/UAI.ZeroVP.API` | `src/UAI.ZeroVP.API/logs/` |
| Docker container | `/app/logs/` (inside the container) |

> **Docker and persistence.** Log files belong to the container filesystem lifecycle and disappear on `docker rm`
> or `docker compose down` unless mounted to a volume (unlike task data stored via `JsonPersistence`, see
> [Data storage](../README.md#data-storage) on the `todo-data` volume). To persist logs across container replacements:
>
> ```bash
> docker run -v zerovp-logs:/var/log/zerovp -e FileLogging__Directory=/var/log/zerovp ...
> ```
>
> Ensure the non-root container user has write permissions to the target directory.

## Configuration

Configured in `appsettings.json` (or overridden via environment variables with `__` separators):

```jsonc
"FileLogging": {
  "Enabled": true,          // FileLogging__Enabled=false disables file output
  "Directory": "logs",      // relative (to app root) or absolute path
  "FileNamePrefix": "zerovp",
  "IncludeInstanceId": false, // true adds Instance:Id to the filename (see below)
  "RetainedFileCount": 14   // 0 disables retention pruning
},
"RequestLogging": {
  "ExcludedPaths": [ "/health" ]   // avoids flooding logs with the Docker Compose healthcheck probes
},
"Logging": {
  "JsonFile": {
    "LogLevel": { "Default": "Information", "Microsoft": "Warning", "System": "Warning" }
  }
}
```

Minimum log levels for file output follow `Logging:JsonFile:LogLevel` independently of console filtering;
framework messages (`Microsoft.*`, `System.*`) are capped at `Warning` to avoid duplicating lifecycle entries.

### Multiple instances on one host

Running multiple instances pointing to the same `logs/` directory would interleave lines if they wrote to the same
file. Setting `FileLogging:IncludeInstanceId` (`FileLogging__IncludeInstanceId=true`) isolates log files per instance:

| Setting | Filename |
|---|---|
| `false` (default) | `zerovp-20261007.log` - single-instance behavior |
| `true` | `zerovp-api-1-20261007.log` - includes `Instance__Id` (defaults to `{MachineName}-{port}`) |

Characters outside `A-Z a-z 0-9 . _ -` in `Instance:Id` are replaced with `_` and truncated to 80 characters.
Retention prunes only files matching the **current instance's** prefix (`zerovp-api-1-*` never deletes `zerovp-api-2-*`).
`scripts/run-instances.ps1` and `.sh` enable this flag automatically; see [Multiple instances on localhost](../README.md#multiple-instances-on-localhost).

## Record structure

Every line serializes the following fields in a fixed order:

| Field | Type | Description |
|---|---|---|
| `timestamp` | string | UTC event time in ISO 8601 format with milliseconds (`2026-10-07T10:15:40.502Z`). |
| `level` | string | `Information`, `Warning`, `Error`, `Critical` (or `Debug`/`Trace` if configured). |
| `eventId` | number | Numeric event ID (see catalog below); `0` for unscoped framework entries. |
| `event` | string \| null | Event name (e.g., `RequestCompleted`), or `null` when no event ID is present. |
| `result` | string | `Success`, `Failure`, or `Cancelled` (client aborted request). |
| `message` | string | Human-readable message. |
| `error` | string \| null | Error summary (`ExceptionType: message` or e.g. `HTTP 404 Not Found`), or `null` on success. |
| `category` | string | Logger category / source class name. |
| `properties` | object | Structured event properties (omitted when empty). |
| `exception` | string | Full exception details including stack trace (present only when an exception occurred). |

Inside `properties`, finite `float` values serialize as JSON numbers and `DateTimeOffset` values serialize as
ISO 8601 round-trip (`"O"`) strings.

**How `result` is determined:** request logs set `Success` for HTTP status `< 400`, `Cancelled` for client aborts,
and `Failure` otherwise. Other entries derive `Failure` when an exception is attached or `level >= Error`.

## Event catalog

| `eventId` | `event` | Level | Trigger | `properties` |
|---|---|---|---|---|
| 1000 | `ApplicationStarting` | Information | Host built and starting up. | `Environment`, `Version` |
| 1001 | `ApplicationStarted` | Information | Server bound and accepting requests. | `Urls` |
| 1002 | `ApplicationStopping` | Information | Shutdown signal received (`Ctrl+C`, `SIGTERM`, `docker stop`). | - |
| 1003 | `ApplicationStopped` | Information | Application stopped cleanly. | - |
| 1004 | `ApplicationFailed` | Critical | Startup or host loop threw an unhandled error (exit code `1`). | - (`exception` attached) |
| 1005 | `LogEntriesDropped` | Warning | Background queue reached capacity (slow/full disk); logged after the next flushed batch and to `stderr`. | `DroppedCount` |
| 2000 | `RequestCompleted` | Information / Warning / Error | Request completed (`< 400` Information, `4xx` Warning, `5xx` Error). | `Method`, `Path`, `Route`, `StatusCode`, `DurationMs`, `TraceId` |
| 2001 | `RequestFailed` | Error | Unhandled exception during request (client receives HTTP `500`). | same as `2000` |
| 2002 | `RequestAborted` | Warning | Client disconnected before response completion (`result` = `Cancelled`). | same as `2000` |
| 3000 | `TodoCreated` | Information | Task created. | `TodoId`, `Title` |
| 3001 | `TodoDeleted` | Information | Task deleted. | `TodoId` |
| 3002 | `WeeklyTodosCreated` | Information | Weekly task sequence created (`POST /api/todos/repeat`). | `Count`, `Title`, `FirstDueAtUtc`, `LastDueAtUtc` |
| 3003 | `TodoUpdateConflict` | Warning | `PUT` or `POST /complete` hit a stale `version`, or the task's version reached its maximum value (`409 Conflict`). | `TodoId`, `ExpectedVersion` |
| 3004 | `TodoUpdated` | Information | Task updated by `PUT`. | `Operation`, `TodoId`, `Version` |
| 3005 | `TodoCompleted` | Information | Open task completed by `POST /complete` (an already-completed task is not logged again). | `Operation`, `TodoId`, `Version` |
| 4000 | `StorageLoading` | Information | Loading tasks at startup (skipped when persistence is off). | - |
| 4001 | `StorageLoaded` | Information | Tasks loaded from the file (in-memory mode) or the shared file checked at startup. | `Count`, `FilePath` |
| 4002 | `StorageFileMissing` | Information | The task file does not exist yet; the app starts empty or with sample data. | `FilePath`, `Count` (sample tasks) |
| 4003 | - | - | Retired (was `StorageFileEmpty`): an empty task file is now corrupted, like invalid JSON (`1004 ApplicationFailed` at startup, `4009 StorageCorrupted` in the shared mode at run time). | - |
| 4004 | `StorageNullEntriesSkipped` | Warning | `null` entries in the JSON array were skipped. | `FilePath`, `SkippedCount` |
| 4005 | `StorageSaving` | Information | Host is stopping; the final snapshot save starts (in-memory mode only). | - |
| 4006 | `StorageSaved` | Information | Snapshot written to the file. | `Count`, `FilePath` |
| 4007 | `StorageSaveFailed` | Error | The final save failed; changes since startup are lost. | - (`exception` attached) |
| 4008 | `StorageSaveTimedOut` | Warning | The final save did not finish within the shutdown timeout. | `TimeoutSeconds` |
| 4009 | `StorageCorrupted` | Error | Shared mode: the file became corrupted while running; the REST request got `503` or the MCP tool returned an error. | `Message` (`exception` attached) |
| 4010 | `StorageLockTimedOut` | Warning | Shared mode: the request did not get exclusive access to the file within `LockTimeoutMilliseconds` (another instance held the file lock, or earlier requests of the same instance were still queued); the REST request got `503` with `Retry-After: 1` or the MCP tool returned an error. Retrying can succeed. | `Message` (`exception` attached) |

`TraceId` matches ASP.NET Core `HttpContext.TraceIdentifier`, and `Route` records the route template
(`api/todos/{id:guid}`) so entries aggregate cleanly per endpoint.

Events `4xxx` are defined in the data layer (`UAI.ZeroVP.Data.Logging.PersistenceLogEvents`) because the
repositories log them too. A corrupted file at startup is not a separate event: the startup fails and the
error is logged as `1004 ApplicationFailed` with a `TodoStorageCorruptedException` naming the file and the reason.

### Intentionally excluded & sanitized data

Query strings, request headers, request bodies, and client IP addresses are omitted for privacy.
Note that event `3000` and `3002` intentionally include user-supplied `Title`.

JSON string values are automatically JSON-escaped against log forging. For plain-text console output,
`LogSanitizer.ForLog` escapes control characters and invisible format characters such as U+202E (`\r`, `\n`, `\t`, and `\uXXXX`) in `Title` (`3000`, `3002`)
and decoded request `Path` values (`2000`-`2002`, where `%0D%0A` decodes to CRLF) while leaving stored task data unchanged.

The whole Unicode *Format* category is escaped, so legitimate invisible characters are escaped as well: for example the zero-width joiner U+200D inside an emoji sequence or the soft hyphen U+00AD appear in the log as `\u200d` / `\u00ad`. The stored task title and the API responses are not affected, only the log text.

## Examples

Each log entry sits on a single line in `.log` files; examples below match the JSON structure:

**Application startup**

```json
{"timestamp":"2026-10-07T10:15:02.114Z","level":"Information","eventId":1000,"event":"ApplicationStarting","result":"Success","message":"Application is starting (environment Development, version 1.0.0).","error":null,"category":"UAI.ZeroVP.API.Logging.ApplicationLifecycleLogger","properties":{"Environment":"Development","Version":"1.0.0"}}
{"timestamp":"2026-10-07T10:15:02.531Z","level":"Information","eventId":1001,"event":"ApplicationStarted","result":"Success","message":"Application started and is listening on http://localhost:5258.","error":null,"category":"UAI.ZeroVP.API.Logging.ApplicationLifecycleLogger","properties":{"Urls":"http://localhost:5258"}}
```

**Successful request** - `GET /api/todos`

```json
{"timestamp":"2026-10-07T10:15:40.502Z","level":"Information","eventId":2000,"event":"RequestCompleted","result":"Success","message":"HTTP GET /api/todos -> 200 in 4.3 ms","error":null,"category":"UAI.ZeroVP.API.Logging.RequestLoggingMiddleware","properties":{"Method":"GET","Path":"/api/todos","Route":"api/todos","StatusCode":200,"DurationMs":4.3,"TraceId":"0HNG3K2P1QJ7M:00000001"}}
```

**Task created** - business event + request event

```json
{"timestamp":"2026-10-07T10:16:11.870Z","level":"Information","eventId":3000,"event":"TodoCreated","result":"Success","message":"Created task 5b1c9f0e-2d7a-4c1e-9a52-7f3e8d6b4a10 (Write a Dockerfile).","error":null,"category":"UAI.ZeroVP.API.Controllers.TodosController","properties":{"TodoId":"5b1c9f0e-2d7a-4c1e-9a52-7f3e8d6b4a10","Title":"Write a Dockerfile"}}
{"timestamp":"2026-10-07T10:16:11.874Z","level":"Information","eventId":2000,"event":"RequestCompleted","result":"Success","message":"HTTP POST /api/todos -> 201 in 6.8 ms","error":null,"category":"UAI.ZeroVP.API.Logging.RequestLoggingMiddleware","properties":{"Method":"POST","Path":"/api/todos","Route":"api/todos","StatusCode":201,"DurationMs":6.8,"TraceId":"0HNG3K2P1QJ7M:00000002"}}
```

**Client error** - missing task (`result` = `Failure`)

```json
{"timestamp":"2026-10-07T10:17:05.219Z","level":"Warning","eventId":2000,"event":"RequestCompleted","result":"Failure","message":"HTTP GET /api/todos/00000000-0000-0000-0000-000000000001 -> 404 in 1.8 ms","error":"HTTP 404 Not Found","category":"UAI.ZeroVP.API.Logging.RequestLoggingMiddleware","properties":{"Method":"GET","Path":"/api/todos/00000000-0000-0000-0000-000000000001","Route":"api/todos/{id:guid}","StatusCode":404,"DurationMs":1.8,"TraceId":"0HNG3K2P1QJ7M:00000003"}}
```

**Server error** - unhandled exception (`exception` truncated)

```json
{"timestamp":"2026-10-07T10:18:30.044Z","level":"Error","eventId":2001,"event":"RequestFailed","result":"Failure","message":"HTTP GET /api/info -> 500 in 12.4 ms","error":"InvalidOperationException: Something went wrong.","category":"UAI.ZeroVP.API.Logging.RequestLoggingMiddleware","properties":{"Method":"GET","Path":"/api/info","Route":"api/info","StatusCode":500,"DurationMs":12.4,"TraceId":"0HNG3K2P1QJ7M:00000004"},"exception":"System.InvalidOperationException: Something went wrong.\n   at UAI.ZeroVP.API.Controllers.InfoController.Get(CancellationToken cancellationToken) in ...\n   ..."}
```

**Application shutdown** (`Ctrl+C` / `docker stop`)

```json
{"timestamp":"2026-10-07T11:02:57.310Z","level":"Information","eventId":1002,"event":"ApplicationStopping","result":"Success","message":"Application is stopping.","error":null,"category":"UAI.ZeroVP.API.Logging.ApplicationLifecycleLogger"}
{"timestamp":"2026-10-07T11:02:57.352Z","level":"Information","eventId":1003,"event":"ApplicationStopped","result":"Success","message":"Application stopped.","error":null,"category":"UAI.ZeroVP.API.Logging.ApplicationLifecycleLogger"}
```

**Startup failure** - port already in use

```json
{"timestamp":"2026-10-07T11:05:12.906Z","level":"Critical","eventId":1004,"event":"ApplicationFailed","result":"Failure","message":"Application terminated with an unexpected error.","error":"IOException: Failed to bind to address http://localhost:5258: address already in use.","category":"UAI.ZeroVP.API.Logging.ApplicationLifecycleLogger","exception":"System.IO.IOException: Failed to bind to address http://localhost:5258: address already in use.\n   ..."}
```

## Querying logs

```bash
# Live tail
tail -f src/UAI.ZeroVP.API/logs/zerovp-*.log

# Failures only (jq)
jq -c 'select(.result == "Failure")' logs/zerovp-20261007.log

# Slowest requests
jq -s -c '[.[] | select(.eventId == 2000)] | sort_by(-.properties.DurationMs) | .[:10][] | {path: .properties.Path, ms: .properties.DurationMs}' logs/*.log

# Startup and shutdown history
jq -c 'select(.eventId >= 1000 and .eventId < 2000) | {timestamp, event, result}' logs/*.log
```

## Tests

Automated logging tests live in `tests/UAI.ZeroVP.Tests/Logging/`:

```bash
dotnet test tests/UAI.ZeroVP.Tests
```

| Test class | Verified behavior |
|---|---|
| `JsonFileLoggerProviderTests` | Required fields, UTC timestamps, UTF-8 characters, `result` derivation, exception fields, log-injection protection, ordering, concurrent multi-thread writes, midnight rollover, retention, unwritable-directory resilience |
| `RequestLoggingMiddlewareTests` | 2xx/4xx/5xx logging, exception capture and rethrow, aborted requests, `Route` capture, excluded paths, query string omission, CR/LF path escaping |
| `LogFileNamingTests`, `JsonFileLoggerProviderInstanceTests` | Instance ID filename suffixing, filename sanitization, isolation across two instances, per-instance retention |
| `ApplicationLifecycleLoggingTests` | Full host lifecycle (`ApplicationStarting` -> `Started` -> requests -> `Stopping` -> `Stopped`) and startup failure (`ApplicationFailed`) |
| `LogSanitizerTests`, `TitleLogInjectionTests` | Control-character escaping in `Title` for `POST /api/todos` and `POST /api/todos/repeat` while keeping stored task titles intact |
| `JsonFileLoggerProviderBackpressureTests` | Bounded queue drop accounting and `LogEntriesDropped` emission (every entry is either persisted or counted) |
| `FileLoggingEnabledOverrideTests` | Overriding `FileLogging:Enabled` via `ConfigureAppConfiguration` (`false` = no files created, `true` = files created) |

## Limitations

- Abrupt process termination (`kill -9`, `docker kill`, power loss) bypasses `ApplicationStopping`/`ApplicationStopped`.
  An unclosed `ApplicationStarting` entry indicates an unclean exit.
- Multiple replicas writing to the **same** log file on a shared volume would interleave lines; give each replica its
  own directory or enable `FileLogging__IncludeInstanceId=true` + `Instance__Id`, or collect `stdout` via Docker.
- When the bounded queue (default 10,000 entries) fills up because disk I/O stalls, newest records are dropped and
  counted in `LogEntriesDropped` (`1005`) plus `stderr`. Unflushed entries beyond the 5-second shutdown drain budget
  are also reported to `stderr`.
