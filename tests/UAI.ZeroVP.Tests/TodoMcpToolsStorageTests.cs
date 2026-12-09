using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using UAI.ZeroVP.API.Mcp;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Tests.Helpers;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>MCP tools on top of a corrupted shared storage file.</summary>
public sealed class TodoMcpToolsStorageTests : IDisposable
{
    private const string Corrupted = "<<<not json>>>";

    private readonly TempDir _temp = new();
    private readonly TestLogger<TodoMcpTools> _logger = new();
    private readonly SharedJsonFileTodoRepository _repository;

    public TodoMcpToolsStorageTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DataFile)!);
        File.WriteAllText(DataFile, Corrupted);
        _repository = new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions { Enabled = true, Shared = true, FilePath = DataFile });
    }

    private string DataFile => Path.Combine(_temp.FullPath, "shared", "todos.json");

    public void Dispose()
    {
        _repository.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task ListTodos_WhenStorageIsCorrupted_FailsWithMessageWithoutPathAndLogsIt()
    {
        var tools = new TodoMcpTools(_repository, _logger);

        var exception = await Assert.ThrowsAsync<McpException>(() => tools.ListTodosAsync());

        AssertCorruptedStorageError(exception);
    }

    [Fact]
    public async Task GetTodo_WhenStorageIsCorrupted_FailsWithMessageWithoutPathAndLogsIt()
    {
        var tools = new TodoMcpTools(_repository, _logger);

        var exception = await Assert.ThrowsAsync<McpException>(() => tools.GetTodoAsync(Guid.NewGuid().ToString()));

        AssertCorruptedStorageError(exception);
    }

    [Fact]
    public async Task ListTodos_WhenTheLockIsHeldTooLong_FailsWithRetryMessageWithoutPathAndLogsIt()
    {
        var lockedFile = Path.Combine(_temp.FullPath, "locked", "todos.json");
        Directory.CreateDirectory(Path.GetDirectoryName(lockedFile)!);
        using var repository = new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions { Enabled = true, Shared = true, FilePath = lockedFile, LockTimeoutMilliseconds = 100 });
        using var held = new FileStream(lockedFile + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var tools = new TodoMcpTools(repository, _logger);

        var exception = await Assert.ThrowsAsync<McpException>(() => tools.ListTodosAsync());

        Assert.StartsWith("Task storage is locked", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_temp.FullPath, exception.Message, StringComparison.OrdinalIgnoreCase);
        var entry = Assert.Single(_logger.Logs);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsType<TodoStorageLockTimeoutException>(entry.Exception);
    }

    private void AssertCorruptedStorageError(McpException exception)
    {
        Assert.StartsWith("Task storage is corrupted", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_temp.FullPath, exception.Message, StringComparison.OrdinalIgnoreCase);

        var entry = Assert.Single(_logger.Logs);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.IsType<TodoStorageCorruptedException>(entry.Exception);
        Assert.Equal(Corrupted, File.ReadAllText(DataFile));
    }
}
