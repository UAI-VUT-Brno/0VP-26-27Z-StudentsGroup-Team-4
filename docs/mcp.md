# MCP server (read-only)

The API contains a small [Model Context Protocol](https://modelcontextprotocol.io/) server that lets
MCP clients (MCP Inspector, GitHub Copilot, Gemini, ...) query the ToDo list. It is a classroom exercise
that shows how existing data can be exposed to AI tools - it is **not** a production feature.

> **WARNING - local development only.**
> The MCP endpoint has **no authentication and no authorization**. Anyone who can reach it can read
> the tasks of **all** users. It is **not safe to expose publicly** and must only be used on a local
> machine with test data. That is why it is switched **off** unless you turn it on explicitly (see below).

## What it offers

The server uses the official [C# MCP SDK](https://github.com/modelcontextprotocol/csharp-sdk)
(`ModelContextProtocol.AspNetCore`) and the Streamable HTTP transport. It runs inside the existing API
process at the route `/mcp`. The tools use the existing `ITodoRepository`: there is no second data
store and the REST API is unchanged.

| Tool | Arguments | Result |
|---|---|---|
| `list_todos` | `isCompleted` (boolean, optional), `userId` (string, optional) | JSON array of tasks, ordered by priority (high first), then by creation time |
| `get_todo` | `id` (GUID string, required) | JSON object with one task; a tool error when the ID is invalid or no such task exists |

- Both tools are **read-only**: no tool creates, changes or deletes a task, and they are announced to
  clients with the MCP `readOnlyHint` annotation.
- `list_todos` filters are optional and can be combined. An omitted filter is not applied. `userId` is
  case-insensitive, like in `GET /api/todos?userId=...`. A filter that matches nothing returns `[]`.
- `list_todos` treats an empty or whitespace-only `userId` as **not provided** (tasks of all users), because
  MCP clients often send `""` for an unset optional parameter. This differs from REST, where an explicitly
  empty `?userId=` returns only tasks without an owner. MCP uses `UserIdFilter.FromOptionalArgument`, REST uses
  `UserIdQueryModelBinder` (both in `src/UAI.ZeroVP.API`).
- Tasks have the same JSON shape as in the REST API (`TodoItemDto`: camelCase names, `priority` as a string).
- In the shared mode a storage file that became corrupted while the app runs makes both tools fail with the
  tool error "Task storage is corrupted ..." (no file path), the MCP counterpart of the REST `503`. The details
  are logged as event `4009 StorageCorrupted`. When another instance holds the file lock longer than
  `LockTimeoutMilliseconds`, the tools fail with "Task storage is locked by another instance ..." (event
  `4010 StorageLockTimedOut`); retrying the call can succeed.

Example result of `get_todo`:

```json
{
  "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "title": "Write a Dockerfile",
  "description": "Prepare a Dockerfile for the ToDo API.",
  "priority": "High",
  "isCompleted": false,
  "createdAtUtc": "2026-11-06T08:18:26+00:00",
  "completedAtUtc": null,
  "userId": "anna",
  "dueAtUtc": null,
  "version": 1
}
```

### Tools only: no resources, no prompts

The server registers only the two tools above (`WithTools<TodoMcpTools>()` in
`src/UAI.ZeroVP.API/Mcp/TodoMcpServerExtensions.cs`). It exposes **no MCP resources** and
**no MCP prompts**, so MCP Inspector and other clients list none. Tasks are read only through
`list_todos` and `get_todo`.

## Turning it on and off

The endpoint is mapped only when the setting `Mcp:Enabled` is `true`.

| Environment | `Mcp:Enabled` | Where it comes from |
|---|---|---|
| Development (`dotnet run`, launch profiles `http` / `https`) | `true` | `appsettings.Development.json` |
| Production (no `ASPNETCORE_ENVIRONMENT` override) | `false` | `appsettings.json` |
| `docker-compose.yml` (`api` service) | `false` | explicit `Mcp__Enabled=false` in `docker-compose.yml`, **not** `appsettings.json` |

You can override it with an environment variable, for example `Mcp__Enabled=true` (or `false` to turn it
off in Development). When the endpoint is enabled, the application writes a warning to the log at
startup. When it is disabled, `/mcp` answers `404` like any unknown route.

> **Why `docker-compose.yml` needs its own explicit override.** `docker-compose.yml` sets
> `ASPNETCORE_ENVIRONMENT=Development` on the `api` service (Swagger and sample data are switched on
> there by their own variables, `Swagger__Enabled=true` and `Todo__SeedSampleData=true`). That means `appsettings.Development.json` - not
> `appsettings.json` - applies, and it turns `Mcp:Enabled` **on**. Without an explicit
> `Mcp__Enabled=false` in `docker-compose.yml`, every `api` replica behind `nginx` would serve the
> unauthenticated `/mcp` endpoint on the published gateway port. `docker-compose.yml` therefore sets
> `Mcp__Enabled=false` itself; do not remove that line.
>
> To opt in locally for testing (for example with MCP Inspector against the Compose stack), add
> `Mcp__Enabled=true` back to the `api` service's `environment:` in your own copy of
> `docker-compose.yml` (or an override file) - never in a shared/committed config, and never on a
> deployment reachable from outside your machine.

## Run it locally

```powershell
dotnet run --project src/UAI.ZeroVP.API --launch-profile http
```

The MCP endpoint is then at `http://localhost:5258/mcp`. In Development the application seeds sample
tasks (`Todo:SeedSampleData`), so there is something to list.

> **No sample data shown?** Seeding only happens when the data file does not exist yet. If
> `data/todos.json` already exists from an earlier run (with different, or no, matching tasks),
> seeding is skipped and `list_todos` / `get_todo` only see what is already in that file. Delete or
> rename `data/todos.json` (or point `JsonPersistence__FilePath` at a fresh path) before starting if
> you want the sample tasks back.

## Manual check with MCP Inspector

[MCP Inspector](https://github.com/modelcontextprotocol/inspector) needs Node.js.

1. Start the API as shown above.
2. Start the Inspector: `npx @modelcontextprotocol/inspector`
3. In the Inspector set **Transport Type** to `Streamable HTTP` and **URL** to `http://localhost:5258/mcp`, then click **Connect**.
4. Open the **Tools** tab and click **List Tools**: `list_todos` and `get_todo` appear.
5. Run `list_todos` without arguments, then with `isCompleted = false` and with `userId = anna`.
6. Copy an `id` from the result and run `get_todo` with it. Then run `get_todo` with a random GUID and see the error.

## Use it from Copilot or Gemini

Start the API first. The exact configuration depends on the version of the client, so check its documentation if a setting differs.

**GitHub Copilot in VS Code** - create `.vscode/mcp.json`, start the server from the file, then use Agent mode:

```json
{
  "servers": {
    "todo-api": {
      "type": "http",
      "url": "http://localhost:5258/mcp"
    }
  }
}
```

> **Newer Copilot versions.** Recent GitHub Copilot releases look for a workspace-level `.mcp.json`
> at the repository root instead of (or in addition to) `.vscode/mcp.json`; check Copilot's own docs
> for the exact file your installed version expects. `.mcp.json` is listed in this repository's
> `.gitignore`, since it is a local dev convenience file and not something the project configures
> centrally - if your client created it, it will not show up as an untracked change to commit.

**Gemini CLI** - add the server with `gemini mcp add --transport http todo-api http://localhost:5258/mcp`
or put it into `~/.gemini/settings.json`:

```json
{
  "mcpServers": {
    "todo-api": {
      "httpUrl": "http://localhost:5258/mcp"
    }
  }
}
```

Then ask for example: *"List my open tasks for user anna"* or *"Show the task with ID ..."*.
The client should call `list_todos` / `get_todo`.

## Automated tests

`McpServerIntegrationTests` starts the real API as a separate process on a free local port, fills it with
120 tasks through the REST API, connects with the official MCP client over HTTP, lists the tools and calls
each of them (all filters, a missing task, an invalid ID). `McpDisabledByDefaultTests` checks that `/mcp`
does not exist when `Mcp:Enabled` is not set.

`DockerComposeStaticConfigurationTests` reads `docker-compose.yml` itself and fails if the effective
`Mcp__Enabled` value of the `api` service (see above; a later duplicate entry wins, quotes are ignored)
is not `false`, without needing Docker. `DockerComposeMcpBehaviorTests` starts the real API with the
environment variables read from that same `api` service (except container paths such as
`JsonPersistence__*` and `FileLogging__*`) and checks that `/mcp` answers `404` while the REST API keeps
working. A negative control runs the same environment without `Mcp__Enabled` and expects `/mcp` *not*
to answer `404`, which proves the test can fail. Together they are the regression test for 0VP-T4-F10.
The parser does not follow `env_file:`, `docker-compose.override.yml` or `${...}` substitution.

```powershell
dotnet test --filter "Category=Mcp"
```

The API must be built first (a normal `dotnet build` or `dotnet test` does that).

## Limits

- No authentication, no authorization, no per-user isolation - see the warning at the top.
- Read-only on purpose: writing tools would need authorization and a stricter input validation.
- `list_todos` returns all matching tasks without paging; it is meant for test data of a reasonable size.
- The server is stateless: each request stands on its own and the server never calls the client back.
- `list_todos`'s optional arguments (`isCompleted`, `userId`) are exposed in their JSON input schema as
  nullable types, e.g. `"type": ["boolean", "null"]` / `"type": ["string", "null"]`, to represent "may be
  omitted". This is valid JSON Schema, but some stricter MCP clients (older tooling that assumes
  OpenAPI-3.0-style single-type schemas) emit a portability warning or reject the type array outright.
  If you hit this with a given client, check whether it supports a newer JSON Schema draft or has a
  compatibility flag; it does not affect the SDK-generated schema correctness itself.
