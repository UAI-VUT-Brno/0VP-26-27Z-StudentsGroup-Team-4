using Microsoft.Extensions.Logging;
using UAI.ZeroVP.API.HostedServices;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Tests.Helpers;

namespace UAI.ZeroVP.Tests;

public sealed class TodoPersistenceHostedServiceTests
{
    private const string VirtualDataFile = "virtual/todos.json";

    [Fact]
    public async Task StopAsync_WhenSaveExceedsShutdownTimeout_LogsWarningAndCompletesWithoutThrowing()
    {
        var storage = new FakeFileStorage(TimeSpan.FromSeconds(10));
        using var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = VirtualDataFile });

        await repository.AddAsync(new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Pending task",
            CreatedAtUtc = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero)
        });

        var logger = new TestLogger<TodoPersistenceHostedService>();
        var descriptor = new TodoStorageDescriptor(
            TodoStorageDescriptor.JsonFile,
            Persistent: true,
            Shared: false,
            Location: VirtualDataFile);
        var service = new TodoPersistenceHostedService(
            repository,
            logger,
            descriptor,
            shutdownPersistenceTimeout: TimeSpan.FromMilliseconds(50));

        using var hostCts = new CancellationTokenSource();
        hostCts.Cancel();

        var stopException = await Record.ExceptionAsync(() => service.StopAsync(hostCts.Token));

        Assert.Null(stopException);
        Assert.Contains(
            logger.Logs,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StopAsync_WhenSaveThrowsUnrelatedOperationCanceledException_Rethrows()
    {
        var storage = new FakeFileStorage(
            TimeSpan.Zero,
            writeFailure: new OperationCanceledException("Unrelated cancellation."));
        using var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = VirtualDataFile });

        var logger = new TestLogger<TodoPersistenceHostedService>();
        var descriptor = new TodoStorageDescriptor(
            TodoStorageDescriptor.JsonFile,
            Persistent: true,
            Shared: false,
            Location: VirtualDataFile);
        var service = new TodoPersistenceHostedService(
            repository,
            logger,
            descriptor,
            shutdownPersistenceTimeout: TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.StopAsync(CancellationToken.None));
        Assert.DoesNotContain(logger.Logs, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task StopAsync_WhenSaveThrowsNonCancellationException_LogsErrorAndCompletesWithoutThrowing()
    {
        var storage = new FakeFileStorage(
            TimeSpan.Zero,
            writeFailure: new IOException("Disk full."));
        using var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = VirtualDataFile });

        var logger = new TestLogger<TodoPersistenceHostedService>();
        var descriptor = new TodoStorageDescriptor(
            TodoStorageDescriptor.JsonFile,
            Persistent: true,
            Shared: false,
            Location: VirtualDataFile);
        var service = new TodoPersistenceHostedService(
            repository,
            logger,
            descriptor,
            shutdownPersistenceTimeout: TimeSpan.FromSeconds(5));

        var stopException = await Record.ExceptionAsync(() => service.StopAsync(CancellationToken.None));

        Assert.Null(stopException);
        Assert.Contains(
            logger.Logs,
            entry => entry.Level == LogLevel.Error && entry.Exception is IOException);
    }

    [Fact]
    public async Task StartAsync_WithCorruptedFile_Throws_AndStopAsyncDoesNotOverwriteTheFile()
    {
        var storage = new FakeFileStorage(TimeSpan.Zero, fileContent: "<<<not json>>>");
        using var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = true },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = VirtualDataFile });
        var service = new TodoPersistenceHostedService(repository, new TestLogger<TodoPersistenceHostedService>());

        await Assert.ThrowsAsync<TodoStorageCorruptedException>(() => service.StartAsync(CancellationToken.None));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(0, storage.WriteCount);
    }

    [Fact]
    public async Task StopAsync_WhenSaveSucceeds_FlushesRepositoryAndLogsInformation()
    {
        var storage = new FakeFileStorage(TimeSpan.Zero);
        using var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = VirtualDataFile });

        await repository.AddAsync(new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Flush on shutdown",
            CreatedAtUtc = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero)
        });

        var logger = new TestLogger<TodoPersistenceHostedService>();
        var descriptor = new TodoStorageDescriptor(
            TodoStorageDescriptor.JsonFile,
            Persistent: true,
            Shared: false,
            Location: VirtualDataFile);
        var service = new TodoPersistenceHostedService(
            repository,
            logger,
            descriptor,
            shutdownPersistenceTimeout: TimeSpan.FromSeconds(5));

        await service.StopAsync(CancellationToken.None);

        Assert.Equal(1, storage.WriteCount);
        Assert.Contains(
            logger.Logs,
            entry => entry.Level == LogLevel.Information &&
                     entry.Message.Contains("Saving tasks to persistent storage", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(logger.Logs, entry => entry.Level >= LogLevel.Warning);
    }

    [Theory]
    [InlineData(TodoStorageDescriptor.InMemory, false, false)]
    [InlineData(TodoStorageDescriptor.SharedJsonFile, true, true)]
    public async Task StopAsync_WhenPersistenceDisabledOrShared_SkipsShutdownFlush(
        string storageType,
        bool persistent,
        bool shared)
    {
        var storage = new FakeFileStorage(TimeSpan.Zero);
        using var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = VirtualDataFile });

        var logger = new TestLogger<TodoPersistenceHostedService>();
        var descriptor = new TodoStorageDescriptor(
            storageType,
            Persistent: persistent,
            Shared: shared,
            Location: persistent ? VirtualDataFile : null);
        var service = new TodoPersistenceHostedService(
            repository,
            logger,
            descriptor,
            shutdownPersistenceTimeout: TimeSpan.FromSeconds(5));

        await service.StopAsync(CancellationToken.None);

        Assert.Equal(0, storage.WriteCount);
        Assert.Empty(logger.Logs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void Constructor_NonPositiveShutdownTimeout_ThrowsArgumentOutOfRangeException(int milliseconds)
    {
        using var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = false });
        var logger = new TestLogger<TodoPersistenceHostedService>();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TodoPersistenceHostedService(
                repository,
                logger,
                shutdownPersistenceTimeout: TimeSpan.FromMilliseconds(milliseconds)));
    }

    private sealed class FakeFileStorage(TimeSpan writeDelay, Exception? writeFailure = null, string? fileContent = null) : IFileStorage
    {
        public int WriteCount { get; private set; }

        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) =>
            fileContent is null
                ? Task.FromException<string>(new FileNotFoundException("Missing file.", path))
                : Task.FromResult(fileContent);

        public async Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default)
        {
            WriteCount++;

            if (writeFailure is not null)
            {
                throw writeFailure;
            }

            await Task.Delay(writeDelay, cancellationToken);
        }

        public Task WriteAllTextAsync(
            string path,
            string content,
            bool flushToDisk,
            CancellationToken cancellationToken = default) =>
            WriteAllTextAsync(path, content, cancellationToken);
    }
}
