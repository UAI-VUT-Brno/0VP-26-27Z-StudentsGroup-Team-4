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
        var storage = new AsyncBackupFileStorage(path, "[]")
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
        var storage = new AsyncBackupFileStorage(path, "[123]")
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
        var storage = new AsyncBackupFileStorage(path, JsonSerializer.Serialize(new[] { storedItem }));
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

    [Fact]
    public async Task LoadAsync_WithCorruptedJson_AwaitsAsynchronousBackupCopy()
    {
        const string path = "todos.json";
        const string corruptedJson = "{ invalid";
        var storage = new AsyncBackupFileStorage(path, corruptedJson);
        storage.CopyDelay = TimeSpan.FromMilliseconds(50);
        var repository = CreateRepository(storage, path);

        await repository.LoadAsync();

        Assert.True(storage.CopyCompleted);
        var backup = Assert.Single(storage.Files, file => file.Key.StartsWith($"{path}.corrupt-", StringComparison.Ordinal));
        Assert.Equal(corruptedJson, backup.Value);
    }

    [Fact]
    public async Task LoadAsync_WhenBackupCopyIsCancelled_PropagatesCancellation()
    {
        const string path = "todos.json";
        var storage = new AsyncBackupFileStorage(path, "{ invalid");
        storage.WaitForCopyCancellation = true;
        var repository = CreateRepository(storage, path);
        using var cancellationSource = new CancellationTokenSource();

        var loading = repository.LoadAsync(cancellationSource.Token);
        await storage.CopyStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellationSource.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
    }

    private static InMemoryTodoRepository CreateRepository(AsyncBackupFileStorage storage, string path) =>
        new(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = path });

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

    private sealed class AsyncBackupFileStorage(string path, string content) : IFileStorage
    {
        public Dictionary<string, string> Files { get; } = new() { [path] = content };

        public Exception? ReadFailure { get; set; }

        public TaskCompletionSource CopyStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TimeSpan CopyDelay { get; set; }

        public bool WaitForCopyCancellation { get; set; }

        public bool CopyCompleted { get; private set; }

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

        public async Task CopyAsync(
            string sourcePath,
            string destinationPath,
            bool overwrite,
            CancellationToken cancellationToken = default)
        {
            CopyStarted.TrySetResult();

            if (WaitForCopyCancellation)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            else if (CopyDelay > TimeSpan.Zero)
            {
                await Task.Delay(CopyDelay, cancellationToken);
            }

            if (!overwrite && Files.ContainsKey(destinationPath))
            {
                throw new IOException("Destination already exists.");
            }

            Files[destinationPath] = Files[sourcePath];
            CopyCompleted = true;
        }
    }
}
