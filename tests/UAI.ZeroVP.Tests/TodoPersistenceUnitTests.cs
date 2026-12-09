using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.API.HostedServices;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Data.Querying;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Helpers;

namespace UAI.ZeroVP.Tests;

public class TodoPersistenceUnitTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class FakeFileStorage : IFileStorage
    {
        public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? LastWrittenPath { get; private set; }
        public string? LastWrittenContent { get; private set; }
        public int WriteCount { get; private set; }

        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ReadFailure is not null)
            {
                throw ReadFailure;
            }

            if (Files.TryGetValue(path, out var content))
            {
                return Task.FromResult(content);
            }
            throw new FileNotFoundException("File not found", path);
        }

        /// <summary>When set, every write waits this long, so overlapping saves become visible.</summary>
        public TimeSpan WriteDelay { get; set; }

        /// <summary>The highest number of writes that were in progress at the same time.</summary>
        public int MaxConcurrentWrites { get; private set; }

        private int _activeWrites;

        public async Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default)
        {
            var active = Interlocked.Increment(ref _activeWrites);
            lock (Files)
            {
                MaxConcurrentWrites = Math.Max(MaxConcurrentWrites, active);
            }

            try
            {
                if (WriteDelay > TimeSpan.Zero)
                {
                    await Task.Delay(WriteDelay, cancellationToken);
                }

                lock (Files)
                {
                    Files[path] = content;
                    LastWrittenPath = path;
                    LastWrittenContent = content;
                    WriteCount++;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeWrites);
            }
        }

        public Task WriteAllTextAsync(string path, string content, bool flushToDisk, CancellationToken cancellationToken = default) =>
            WriteAllTextAsync(path, content, cancellationToken);

        /// <summary>When set, <see cref="ReadAllTextAsync"/> throws it (simulates a locked or unreadable file).</summary>
        public Exception? ReadFailure { get; set; }

    }

    [Fact]
    public async Task Serialization_And_Deserialization_ShouldPreserveDataAccurately()
    {
        var fakeStorage = new FakeFileStorage();
        var persistenceOptions = new JsonPersistenceOptions { Enabled = true, FilePath = "test/todos.json" };
        var repoSave = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions);

        var task1 = new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Task 1",
            Description = "Full field check",
            Priority = TodoPriority.High,
            IsCompleted = true,
            CreatedAtUtc = new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero),
            CompletedAtUtc = new DateTimeOffset(2026, 1, 10, 11, 0, 0, TimeSpan.Zero),
            DueAtUtc = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero),
            UpdatedAtUtc = new DateTimeOffset(2026, 1, 10, 11, 0, 0, TimeSpan.Zero),
            UserId = "anna"
        };
        var task2 = new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Task 2",
            Description = "Nullable fields check",
            Priority = TodoPriority.Low,
            IsCompleted = false,
            CreatedAtUtc = new DateTimeOffset(2026, 1, 11, 8, 30, 0, TimeSpan.Zero),
            CompletedAtUtc = null,
            DueAtUtc = null,
            UpdatedAtUtc = new DateTimeOffset(2026, 1, 11, 8, 30, 0, TimeSpan.Zero),
            UserId = "petr"
        };

        await repoSave.AddAsync(task1);
        await repoSave.AddAsync(task2);
        await repoSave.SaveAsync();

        var repoLoad = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions);

        await repoLoad.LoadAsync();
        var loaded = await repoLoad.GetAllAsync(TodoQuery.All);

        Assert.Equal(2, loaded.Count);

        var loaded1 = loaded.Single(t => t.Id == task1.Id);
        Assert.Equal(task1.Title, loaded1.Title);
        Assert.Equal(task1.Description, loaded1.Description);
        Assert.Equal(task1.Priority, loaded1.Priority);
        Assert.Equal(task1.IsCompleted, loaded1.IsCompleted);
        Assert.Equal(task1.CreatedAtUtc, loaded1.CreatedAtUtc);
        Assert.Equal(task1.CompletedAtUtc, loaded1.CompletedAtUtc);
        Assert.Equal(task1.DueAtUtc, loaded1.DueAtUtc);
        Assert.Equal(task1.UpdatedAtUtc, loaded1.UpdatedAtUtc);
        Assert.Equal(task1.UserId, loaded1.UserId);

        var loaded2 = loaded.Single(t => t.Id == task2.Id);
        Assert.Equal(task2.Title, loaded2.Title);
        Assert.Equal(task2.Description, loaded2.Description);
        Assert.Equal(task2.Priority, loaded2.Priority);
        Assert.Equal(task2.IsCompleted, loaded2.IsCompleted);
        Assert.Equal(task2.CreatedAtUtc, loaded2.CreatedAtUtc);
        Assert.Equal(task2.CompletedAtUtc, loaded2.CompletedAtUtc);
        Assert.Equal(task2.DueAtUtc, loaded2.DueAtUtc);
        Assert.Equal(task2.UpdatedAtUtc, loaded2.UpdatedAtUtc);
        Assert.Equal(task2.UserId, loaded2.UserId);
    }

    [Fact]
    public async Task SeedSampleData_WhenFileMissing_SeedStays_WhenFileExists_SeedIsOverwritten()
    {
        var fakeStorage = new FakeFileStorage();
        var persistenceOptions = new JsonPersistenceOptions { Enabled = true, FilePath = "test/seed_test.json" };

        var repoMissing = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = true },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions);

        Assert.Equal(0, await repoMissing.CountAsync());
        await repoMissing.LoadAsync();
        Assert.Equal(4, await repoMissing.CountAsync());

        var persistedId = Guid.NewGuid();
        var fileJson = @"[
            {
                ""Id"": """ + persistedId + @""",
                ""Title"": ""Persisted Task"",
                ""Priority"": ""High"",
                ""IsCompleted"": false,
                ""CreatedAtUtc"": ""2026-01-01T00:00:00Z""
            }
        ]";
        fakeStorage.Files[persistenceOptions.FilePath] = fileJson;

        var repoExisting = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = true },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions);

        Assert.Equal(0, await repoExisting.CountAsync());
        await repoExisting.LoadAsync();

        var loaded = await repoExisting.GetAllAsync(TodoQuery.All);
        Assert.Single(loaded);
        Assert.Equal(persistedId, loaded[0].Id);
        Assert.Equal("Persisted Task", loaded[0].Title);
    }

    [Fact]
    public async Task LoadAsync_WithValidJson_ShouldPopulateRepositoryState()
    {
        var fakeStorage = new FakeFileStorage();
        var persistenceOptions = new JsonPersistenceOptions { Enabled = true, FilePath = "test/todos.json" };
        var logger = new TestLogger<InMemoryTodoRepository>();

        var expectedId = Guid.NewGuid();
        var validJson = @"[
            {
                ""Id"": """ + expectedId + @""",
                ""Title"": ""Persisted Item"",
                ""Description"": ""From JSON"",
                ""Priority"": ""High"",
                ""IsCompleted"": false,
                ""CreatedAtUtc"": ""2026-01-01T12:00:00Z"",
                ""UserId"": ""test-user""
            }
        ]";

        fakeStorage.Files[persistenceOptions.FilePath] = validJson;

        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions,
            logger);

        await repository.LoadAsync();

        var tasks = await repository.GetAllAsync(TodoQuery.All);
        Assert.Single(tasks);
        Assert.Equal(expectedId, tasks[0].Id);
        Assert.Equal("Persisted Item", tasks[0].Title);
        Assert.Equal("test-user", tasks[0].UserId);
    }

    [Fact]
    public async Task LoadAsync_WhenFileDoesNotExist_ShouldInitializeEmptyWithoutException()
    {
        var fakeStorage = new FakeFileStorage();
        var persistenceOptions = new JsonPersistenceOptions { Enabled = true, FilePath = "test/nonexistent.json" };
        var logger = new TestLogger<InMemoryTodoRepository>();

        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions,
            logger);

        var ex = await Record.ExceptionAsync(() => repository.LoadAsync());

        Assert.Null(ex);
        Assert.Equal(0, await repository.CountAsync());
        Assert.Contains(logger.Logs, l => l.Level == LogLevel.Information && l.Message.Contains("was not found"));
    }

    [Fact]
    public async Task LoadAsync_WhenCancelled_PreservesExistingRepositoryState()
    {
        const string path = "data/cancelled-load.json";
        var storage = new FakeFileStorage();
        storage.Files[path] = "[]";
        var repository = CreateRepository(storage, path, new TestLogger<InMemoryTodoRepository>());
        var existing = await repository.AddAsync(new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Keep this task",
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.LoadAsync(cancellationSource.Token));

        var stored = Assert.Single(await repository.GetAllAsync(TodoQuery.All));
        Assert.Equal(existing.Id, stored.Id);
        await repository.SaveAsync();
        Assert.Equal(1, storage.WriteCount);
    }

    [Fact]
    public async Task LoadAsync_WhenReadIsCancelled_PropagatesCancellationWithoutSuspendingSaves()
    {
        const string path = "data/read-cancelled-load.json";
        var storage = new FakeFileStorage
        {
            ReadFailure = new OperationCanceledException("Simulated read cancellation")
        };
        storage.Files[path] = "[]";
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = CreateRepository(storage, path, logger);
        var existing = await repository.AddAsync(new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Keep this task",
            CreatedAtUtc = DateTimeOffset.UtcNow
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.LoadAsync(CancellationToken.None));

        var stored = Assert.Single(await repository.GetAllAsync(TodoQuery.All));
        Assert.Equal(existing.Id, stored.Id);
        await repository.SaveAsync();
        Assert.Equal(1, storage.WriteCount);
        Assert.DoesNotContain(logger.Logs, log => log.Level == LogLevel.Error);
    }
    // --- 0VP-T4-F11: corrupted file, null entries, missing-file log ---------------------

    private const string CorruptedContent = "{ corrupted invalid json content [[[";

    private static InMemoryTodoRepository CreateRepository(
        FakeFileStorage storage,
        string filePath,
        TestLogger<InMemoryTodoRepository> logger,
        bool seed = false,
        TimeProvider? time = null) =>
        new(
            new InMemoryTodoOptions { SeedSampleData = seed },
            time ?? TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = filePath },
            logger);

    [Fact]
    public async Task LoadAsync_WithNullEntries_KeepsTheValidTasks()
    {
        const string path = "data/todos.json";
        var validId = Guid.NewGuid();
        var storage = new FakeFileStorage();
        storage.Files[path] = @"[
            null,
            { ""Id"": """ + validId + @""", ""Title"": ""Valid task"", ""Priority"": ""High"", ""CreatedAtUtc"": ""2026-01-01T00:00:00Z"" },
            null
        ]";
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = CreateRepository(storage, path, logger);

        await repository.LoadAsync();

        var task = Assert.Single(await repository.GetAllAsync(TodoQuery.All));
        Assert.Equal(validId, task.Id);
        Assert.Contains(logger.Logs, log => log.Level == LogLevel.Warning && log.Message.Contains("2 empty (null) entries"));
        Assert.DoesNotContain(logger.Logs, log => log.Level == LogLevel.Error);
    }

    [Fact]
    public async Task LoadAsync_WithOnlyANullEntry_StartsEmptyWithoutAnError()
    {
        const string path = "data/todos.json";
        var storage = new FakeFileStorage();
        storage.Files[path] = "[null]";
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = CreateRepository(storage, path, logger, seed: true);

        await repository.LoadAsync();

        Assert.Equal(0, await repository.CountAsync());
        Assert.DoesNotContain(logger.Logs, log => log.Level == LogLevel.Error);
    }

    public static TheoryData<string, string> CorruptedFiles => new()
    {
        { CorruptedContent, "not a valid array of tasks" },
        { "null", "JSON null" },
        { """[{ "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "CreatedAtUtc": "2026-01-01T00:00:00Z" }]""", "not a valid array of tasks" },
        { """[{ "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "Title": null, "CreatedAtUtc": "2026-01-01T00:00:00Z" }]""", "not a valid array of tasks" },
        { """[{ "Id": "00000000-0000-0000-0000-000000000000", "Title": "x", "CreatedAtUtc": "2026-01-01T00:00:00Z" }]""", "empty id" },
        { """[{ "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "Title": " ", "CreatedAtUtc": "2026-01-01T00:00:00Z" }]""", "empty title" },
        { """[{ "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "Title": "x", "CreatedAtUtc": "2026-01-01T00:00:00Z", "Version": 0 }]""", "version 0" },
        { """[{ "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "Title": "x", "CreatedAtUtc": "2026-01-01T00:00:00Z", "Priority": 99 }]""", "unknown priority 99" },
        {
            """[{ "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "Title": "a", "CreatedAtUtc": "2026-01-01T00:00:00Z" }, { "Id": "6f1c1e8e-3c4b-4f43-9d8e-0d6f1d5f3a11", "Title": "b", "CreatedAtUtc": "2026-01-01T00:00:00Z" }]""",
            "same id as an earlier task"
        }
    };

    [Theory]
    [MemberData(nameof(CorruptedFiles))]
    public async Task LoadAsync_WithCorruptedFile_Throws_AndLeavesTheFileAndTheTasksUnchanged(string content, string expectedReason)
    {
        const string path = "data/todos.json";
        var storage = new FakeFileStorage();
        storage.Files[path] = content;
        var repository = CreateRepository(storage, path, new TestLogger<InMemoryTodoRepository>(), seed: true);

        var exception = await Assert.ThrowsAsync<TodoStorageCorruptedException>(() => repository.LoadAsync());

        Assert.Equal(path, exception.FilePath);
        Assert.Contains(expectedReason, exception.Message);
        Assert.Contains("left unchanged", exception.Message);
        Assert.Equal(content, storage.Files[path]);
        Assert.Single(storage.Files);
        Assert.Equal(0, storage.WriteCount);
        Assert.Equal(0, await repository.CountAsync());
    }

    [Fact]
    public async Task LoadAsync_WhenTheFileCannotBeRead_PropagatesTheError()
    {
        const string path = "data/todos.json";
        var storage = new FakeFileStorage { ReadFailure = new UnauthorizedAccessException("Access denied.") };
        storage.Files[path] = "[]";
        var repository = CreateRepository(storage, path, new TestLogger<InMemoryTodoRepository>());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => repository.LoadAsync());
        Assert.Equal(0, storage.WriteCount);
    }

    [Fact]
    public async Task LoadAsync_EmptyFile_StartsWithNoTasks_EvenWithSeedingOn_AndWarns()
    {
        const string path = "data/todos.json";
        var storage = new FakeFileStorage();
        storage.Files[path] = "  \t\r\n ";
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = CreateRepository(storage, path, logger, seed: true);

        await repository.LoadAsync();

        Assert.Equal(0, await repository.CountAsync());
        Assert.Contains(logger.Logs, log => log.Level == LogLevel.Warning && log.Message.Contains("is empty"));
    }

    [Fact]
    public async Task SaveAsync_TasksCreatedTogether_AreWrittenInTheSameOrderEveryTime()
    {
        const string path = "data/todos.json";
        var created = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var storage = new FakeFileStorage();
        var repository = CreateRepository(storage, path, new TestLogger<InMemoryTodoRepository>());
        var batch = Enumerable.Range(0, 20)
            .Select(index => new TodoItem { Id = Guid.NewGuid(), Title = $"Occurrence {index}", CreatedAtUtc = created })
            .ToList();
        await repository.AddRangeAsync(batch);

        await repository.SaveAsync();
        var first = storage.Files[path];
        await repository.LoadAsync();
        await repository.SaveAsync();

        Assert.Equal(first, storage.Files[path]);
        var ids = System.Text.Json.JsonDocument.Parse(first).RootElement.EnumerateArray()
            .Select(element => element.GetProperty("Id").GetGuid())
            .ToList();
        Assert.Equal(ids.Order().ToList(), ids);
    }

    [Fact]
    public async Task SaveAsync_KeepsDiacriticsReadable()
    {
        const string path = "data/todos.json";
        var storage = new FakeFileStorage();
        var repository = CreateRepository(storage, path, new TestLogger<InMemoryTodoRepository>());
        await repository.AddAsync(new TodoItem { Id = Guid.NewGuid(), Title = "Připravit ukázkové API", CreatedAtUtc = DateTimeOffset.UtcNow });

        await repository.SaveAsync();

        Assert.Contains("Připravit ukázkové API", storage.Files[path]);
    }

    [Fact]
    public async Task LoadAsync_WhenFileIsMissing_WithSeedData_LogsTheSeededCount()
    {
        var storage = new FakeFileStorage();
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = CreateRepository(storage, "data/missing.json", logger, seed: true);

        await repository.LoadAsync();

        Assert.Equal(4, await repository.CountAsync());
        var message = Assert.Single(logger.Logs, log => log.Message.Contains("was not found")).Message;
        Assert.Contains("4 sample task(s)", message);
        Assert.DoesNotContain("empty state", message);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // --- 0VP-T4-F12: serialized saves, async shutdown hooks ---------------------------

    [Fact]
    public async Task SaveAsync_ConcurrentCalls_AreSerialized_AndTheLastWriteHasTheNewestData()
    {
        var storage = new FakeFileStorage { WriteDelay = TimeSpan.FromMilliseconds(20) };
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = "test/concurrent_save.json" },
            new TestLogger<InMemoryTodoRepository>());

        var saves = Enumerable.Range(0, 8).Select(_ => Task.Run(() => repository.SaveAsync())).ToList();
        await repository.AddAsync(new TodoItem { Id = Guid.NewGuid(), Title = "Added during the saves", CreatedAtUtc = DateTimeOffset.UtcNow });
        await repository.SaveAsync();
        await Task.WhenAll(saves);

        Assert.Equal(1, storage.MaxConcurrentWrites);
        Assert.Equal(9, storage.WriteCount);
        var saved = JsonSerializer.Deserialize<List<TodoItem>>(storage.LastWrittenContent!, JsonOptions)!;
        Assert.Contains(saved, task => task.Title == "Added during the saves");
    }

    [Fact]
    public async Task RealHost_StopAsync_RunsOneFinalSave()
    {
        var storage = new FakeFileStorage();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = "test/real_host.json" },
            new TestLogger<InMemoryTodoRepository>());

        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<UAI.ZeroVP.Data.Abstractions.ITodoRepository>(repository);
                services.AddHostedService<TodoPersistenceHostedService>();
            })
            .Build();

        await host.StartAsync();
        await repository.AddAsync(new TodoItem { Id = Guid.NewGuid(), Title = "Saved on shutdown", CreatedAtUtc = DateTimeOffset.UtcNow });
        await host.StopAsync();

        // The final flush runs once, after the host has drained in-flight requests.
        Assert.Equal(1, storage.WriteCount);
        var saved = JsonSerializer.Deserialize<List<TodoItem>>(storage.LastWrittenContent!, JsonOptions)!;
        Assert.Single(saved, task => task.Title == "Saved on shutdown");
    }

    [Fact]
    public async Task StopAsync_WhenHostTokenIsCancelled_StillFlushesPersistence()
    {
        var storage = new FakeFileStorage();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = "test/cancelled_stop.json" },
            new TestLogger<InMemoryTodoRepository>());
        var hostedService = new TodoPersistenceHostedService(repository, new TestLogger<TodoPersistenceHostedService>());
        await repository.AddAsync(new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Persist during shutdown",
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await hostedService.StopAsync(cancellationSource.Token);

        Assert.Equal(1, storage.WriteCount);
    }

    [Fact]
    public async Task InMemorySaveAsync_WhenCancelled_PropagatesCancellationWithoutLoggingFailure()
    {
        var storage = new FakeFileStorage();
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = "test/cancelled_save.json" },
            logger);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.SaveAsync(cancellationSource.Token));

        Assert.Equal(0, storage.WriteCount);
        Assert.DoesNotContain(logger.Logs, log => log.Level == LogLevel.Error && log.Message.Contains("Failed to save"));
    }

    [Fact]
    public async Task InMemorySaveAsync_WhenWriteIsCancelledInProgress_PropagatesCancellationWithoutLoggingFailure()
    {
        var storage = new FakeFileStorage { WriteDelay = TimeSpan.FromSeconds(5) };
        var logger = new TestLogger<InMemoryTodoRepository>();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = "test/in_progress_cancelled_save.json" },
            logger);
        await repository.AddAsync(new TodoItem
        {
            Id = Guid.NewGuid(),
            Title = "Task in flight",
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.SaveAsync(cancellationSource.Token));

        Assert.Equal(0, storage.WriteCount);
        Assert.DoesNotContain(logger.Logs, log => log.Level == LogLevel.Error);
    }

    [Fact]
    public async Task StopAsync_WhenStorageIsShared_SkipsShutdownFlushAndPersistingLog()
    {
        var storage = new FakeFileStorage();
        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            storage,
            new JsonPersistenceOptions { Enabled = true, FilePath = "test/shared_skip.json" },
            new TestLogger<InMemoryTodoRepository>());
        var logger = new TestLogger<TodoPersistenceHostedService>();
        var descriptor = new TodoStorageDescriptor(
            TodoStorageDescriptor.SharedJsonFile,
            Persistent: true,
            Shared: true,
            Location: "test/shared_skip.json");
        var hostedService = new TodoPersistenceHostedService(repository, logger, descriptor);

        await hostedService.StopAsync(CancellationToken.None);

        Assert.Equal(0, storage.WriteCount);
        Assert.DoesNotContain(logger.Logs, log => log.Message.Contains("Persisting final tasks"));
    }
    [Fact]
    public async Task Shutdown_StopAsync_ShouldTriggerSaveWithAllCurrentTasks()
    {
        var fakeStorage = new FakeFileStorage();
        var persistenceOptions = new JsonPersistenceOptions { Enabled = true, FilePath = "test/shutdown_stopasync.json" };
        var repoLogger = new TestLogger<InMemoryTodoRepository>();
        var serviceLogger = new TestLogger<TodoPersistenceHostedService>();

        var repository = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            fakeStorage,
            persistenceOptions,
            repoLogger);

        var hostedService = new TodoPersistenceHostedService(repository, serviceLogger);

        await hostedService.StartAsync(CancellationToken.None);

        var task1 = new TodoItem { Id = Guid.NewGuid(), Title = "Task One", Priority = TodoPriority.Low, CreatedAtUtc = DateTimeOffset.UtcNow };
        var task2 = new TodoItem { Id = Guid.NewGuid(), Title = "Task Two", Priority = TodoPriority.High, CreatedAtUtc = DateTimeOffset.UtcNow };
        await repository.AddAsync(task1);
        await repository.AddAsync(task2);

        await hostedService.StopAsync(CancellationToken.None);

        Assert.True(fakeStorage.WriteCount >= 1);
        Assert.Equal(persistenceOptions.FilePath, fakeStorage.LastWrittenPath);

        var savedTasks = JsonSerializer.Deserialize<List<TodoItem>>(fakeStorage.LastWrittenContent!, JsonOptions);
        Assert.NotNull(savedTasks);
        Assert.Equal(2, savedTasks.Count);
        Assert.Contains(savedTasks, t => t.Id == task1.Id && t.Title == "Task One");
        Assert.Contains(savedTasks, t => t.Id == task2.Id && t.Title == "Task Two");
    }
}
