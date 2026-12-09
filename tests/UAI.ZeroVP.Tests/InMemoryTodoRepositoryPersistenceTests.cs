using System.Text.Json;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.Tests;

public sealed class InMemoryTodoRepositoryPersistenceTests
{
    [Fact]
    public async Task LoadAsync_WhenDirectoryDoesNotExist_WithSeedData_LogsMissingFileAndKeepsSeedTasks()
    {
        const string path = "missing-dir/todos.json";
        var storage = new InMemoryFileStorage(path, "[]")
        {
            ReadFailure = new DirectoryNotFoundException("Directory not found.")
        };
        var logger = new RecordingLogger<InMemoryTodoRepository>();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = true },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = path },
            logger);

        await repository.LoadAsync();
        await repository.SaveAsync();

        Assert.Equal(4, await repository.CountAsync());
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Information && entry.Message.Contains("was not found"));
        var persisted = JsonSerializer.Deserialize<TodoItem[]>(storage.Files[path], TodoJson.Options);
        Assert.NotNull(persisted);
        Assert.Equal(4, persisted!.Length);
    }

    [Fact]
    public async Task LoadAsync_WhenDirectoryDoesNotExist_WithoutSeedData_SavesEmptyArray()
    {
        const string path = "missing-dir/todos.json";
        var storage = new InMemoryFileStorage(path, "[123]")
        {
            ReadFailure = new DirectoryNotFoundException("Directory not found.")
        };
        var logger = new RecordingLogger<InMemoryTodoRepository>();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = path },
            logger);

        await repository.LoadAsync();
        await repository.SaveAsync();

        Assert.Equal(0, await repository.CountAsync());
        var persisted = JsonSerializer.Deserialize<TodoItem[]>(storage.Files[path], TodoJson.Options);
        Assert.NotNull(persisted);
        Assert.Empty(persisted!);
    }

    [Fact]
    public async Task Constructor_WithPersistenceEnabled_DefersSeedingUntilLoadedDataIsKnown()
    {
        const string path = "todos.json";
        var storedItem = new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Persisted task",
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var storage = new InMemoryFileStorage(path, JsonSerializer.Serialize(new[] { storedItem }));
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = true },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = path });

        Assert.Equal(0, await repository.CountAsync());

        await repository.LoadAsync();

        Assert.Equal(1, await repository.CountAsync());
        Assert.Equal("Persisted task", (await repository.GetByIdAsync(storedItem.Id))!.Title);
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class InMemoryFileStorage(string path, string content) : IFileStorage
    {
        public Dictionary<string, string> Files { get; } = new() { [path] = content };

        public Exception? ReadFailure { get; set; }

        public Task<string> ReadAllTextAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ReadFailure is not null)
            {
                return Task.FromException<string>(ReadFailure);
            }

            return Task.FromResult(Files[filePath]);
        }

        public Task WriteAllTextAsync(string filePath, string fileContent, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Files[filePath] = fileContent;
            return Task.CompletedTask;
        }

        public Task WriteAllTextAsync(string filePath, string fileContent, bool flushToDisk, CancellationToken cancellationToken = default) =>
            WriteAllTextAsync(filePath, fileContent, cancellationToken);
    }
}
