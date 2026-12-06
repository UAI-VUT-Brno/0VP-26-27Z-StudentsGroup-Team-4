using Microsoft.Extensions.Logging;
using UAI.ZeroVP.API.HostedServices;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.Tests;

public sealed class TodoPersistenceHostedServiceTests
{
    [Fact]
    public async Task StopAsync_WhenSaveExceedsShutdownTimeout_LogsWarningAndCompletesWithoutThrowing()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"zerovp-hosted-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var dataFile = Path.Combine(tempDirectory, "todos.json");
            var storage = new DelayedSaveFileStorage(TimeSpan.FromSeconds(10));
            using var repository = new InMemoryTodoRepository(
                new InMemoryTodoOptions { SeedSampleData = false },
                TimeProvider.System,
                storage,
                new JsonPersistenceOptions { Enabled = true, FilePath = dataFile });

            await repository.AddAsync(new TodoItem
            {
                Id = Guid.NewGuid(),
                Title = "Pending task",
                CreatedAtUtc = DateTimeOffset.UtcNow
            });

            var logger = new RecordingLogger();
            var descriptor = new TodoStorageDescriptor(
                TodoStorageDescriptor.JsonFile,
                Persistent: true,
                Shared: false,
                Location: dataFile);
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
                logger.Entries,
                entry => entry.Level == LogLevel.Warning &&
                         entry.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task StopAsync_WhenSaveThrowsUnrelatedOperationCanceledException_Rethrows()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"zerovp-hosted-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var dataFile = Path.Combine(tempDirectory, "todos.json");
            var storage = new DelayedSaveFileStorage(
                TimeSpan.Zero,
                writeFailure: new OperationCanceledException("Unrelated cancellation."));
            using var repository = new InMemoryTodoRepository(
                new InMemoryTodoOptions { SeedSampleData = false },
                TimeProvider.System,
                storage,
                new JsonPersistenceOptions { Enabled = true, FilePath = dataFile });

            var logger = new RecordingLogger();
            var descriptor = new TodoStorageDescriptor(
                TodoStorageDescriptor.JsonFile,
                Persistent: true,
                Shared: false,
                Location: dataFile);
            var service = new TodoPersistenceHostedService(
                repository,
                logger,
                descriptor,
                shutdownPersistenceTimeout: TimeSpan.FromSeconds(5));

            await Assert.ThrowsAsync<OperationCanceledException>(() => service.StopAsync(CancellationToken.None));
            Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void Constructor_NonPositiveShutdownTimeout_ThrowsArgumentOutOfRangeException(int milliseconds)
    {
        using var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = false });
        var logger = new RecordingLogger();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TodoPersistenceHostedService(
                repository,
                logger,
                shutdownPersistenceTimeout: TimeSpan.FromMilliseconds(milliseconds)));
    }

    private sealed class DelayedSaveFileStorage(TimeSpan writeDelay, Exception? writeFailure = null) : IFileStorage
    {
        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) =>
            Task.FromException<string>(new FileNotFoundException("Missing file.", path));

        public async Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default)
        {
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

        public Task CopyAsync(string sourcePath, string destinationPath, bool overwrite, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingLogger : ILogger<TodoPersistenceHostedService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
