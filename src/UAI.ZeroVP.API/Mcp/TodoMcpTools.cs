using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using UAI.ZeroVP.API.Filtering;
using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Logging;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.Mcp;

/// <summary>
/// Read-only MCP tools that expose the ToDo queries to MCP clients (MCP Inspector, Copilot, Gemini, ...).
/// <para>
/// The tools are a thin layer over the existing <see cref="ITodoRepository"/>: they read exactly the
/// same data as the REST API and never change it. No other data store is involved.
/// </para>
/// <para>
/// Every tool returns the same JSON shape as the REST API (<c>TodoItemDto</c>, camelCase property names,
/// enums as strings), so a client sees identical tasks regardless of the protocol it uses.
/// </para>
/// <para>
/// In the shared mode a corrupted storage file (event 4009) or a lock held too long by another instance
/// (event 4010) makes a tool fail with a short error message (no file path), the same way the REST API
/// answers <c>503</c>; the details go to the log.
/// </para>
/// <para>
/// There is no authentication or authorization. The tools are meant for local development and
/// classroom exercises with test data only - see <c>docs/mcp.md</c>.
/// </para>
/// </summary>
[McpServerToolType]
public sealed class TodoMcpTools
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly ITodoRepository _repository;
    private readonly ILogger<TodoMcpTools> _logger;

    /// <summary>Creates the tools with dependencies from the DI container.</summary>
    public TodoMcpTools(ITodoRepository repository, ILogger<TodoMcpTools> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _logger = logger;
    }

    /// <summary>Lists tasks, optionally filtered by completion status and owner.</summary>
    /// <param name="isCompleted"><c>true</c> = completed tasks only, <c>false</c> = open tasks only, omitted = both.</param>
    /// <param name="userId">Owner of the tasks (case-insensitive); omitted, empty or whitespace-only = tasks of all users.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>A JSON array of tasks, ordered by priority (high first) and then by creation time.</returns>
    /// <exception cref="McpException">The task storage is corrupted.</exception>
    [McpServerTool(Name = "list_todos", ReadOnly = true, OpenWorld = false)]
    [Description("Lists to-do tasks as a JSON array, ordered by priority (high first) and then by creation time. " +
                 "Both filters are optional and can be combined; a filter that is omitted is not applied. " +
                 "An empty or whitespace-only userId counts as omitted (tasks of all users). " +
                 "Returns an empty array when no task matches.")]
    public async Task<string> ListTodosAsync(
        [Description("true = only completed tasks, false = only open (not completed) tasks. Omit to get both.")]
        bool? isCompleted = null,
        [Description("Return only the tasks owned by this user ID (case-insensitive), for example 'anna'. Omit it, or pass an empty string, to get the tasks of all users.")]
        string? userId = null,
        CancellationToken cancellationToken = default)
    {
        var items = await ReadStorageAsync(
            () => _repository.GetAllAsync(TodoQueryMapper.Create(isCompleted, UserIdFilter.FromOptionalArgument(userId)), cancellationToken));

        return JsonSerializer.Serialize(items.Select(item => item.ToDto()).ToList(), JsonOptions);
    }

    /// <summary>Returns one task by its identifier.</summary>
    /// <param name="id">Task identifier (a GUID).</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The task as a JSON object.</returns>
    /// <exception cref="McpException">The identifier is not a GUID, no such task exists or the task storage is corrupted.</exception>
    [McpServerTool(Name = "get_todo", ReadOnly = true, OpenWorld = false)]
    [Description("Returns one to-do task as a JSON object, looked up by its ID. " +
                 "Fails with an error when the ID is not a valid GUID or no task has that ID.")]
    public async Task<string> GetTodoAsync(
        [Description("The task ID: a GUID such as '3fa85f64-5717-4562-b3fc-2c963f66afa6'.")]
        string id,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(id, out var todoId))
        {
            throw new McpException($"'{id}' is not a valid task ID. A GUID is expected.");
        }

        var item = await ReadStorageAsync(() => _repository.GetByIdAsync(todoId, cancellationToken));

        if (item is null)
        {
            throw new McpException($"Task '{todoId}' was not found.");
        }

        return JsonSerializer.Serialize(item.ToDto(), JsonOptions);
    }

    /// <summary>
    /// Runs a repository read and turns <see cref="TodoStorageCorruptedException"/> and
    /// <see cref="TodoStorageLockTimeoutException"/> into an MCP tool error
    /// without the file path, logged like <c>TodoStorageExceptionFilter</c> does for the REST API.
    /// </summary>
    private async Task<T> ReadStorageAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (TodoStorageCorruptedException exception)
        {
            _logger.LogError(PersistenceLogEvents.StorageCorrupted, exception, "{Message}", exception.Message);

            throw new McpException(
                "Task storage is corrupted, so tasks cannot be read until an administrator repairs or removes the storage file. See the application log for details.");
        }
        catch (TodoStorageLockTimeoutException exception)
        {
            _logger.LogWarning(PersistenceLogEvents.StorageLockTimedOut, exception, "{Message}", exception.Message);

            throw new McpException("Task storage is locked by another request or instance for too long. Retry the call later.");
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        // The same settings the REST API uses: web defaults (camelCase) and enums written as strings.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());

        return options;
    }
}
