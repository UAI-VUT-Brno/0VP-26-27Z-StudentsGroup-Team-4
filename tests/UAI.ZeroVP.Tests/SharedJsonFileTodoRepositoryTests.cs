using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>
/// Shared JSON file storage: several repository instances (standing in for several API instances)
/// work on one file. Every change must be visible to the others and concurrent writes must not lose
/// or corrupt data.
/// </summary>
public sealed class SharedJsonFileTodoRepositoryTests : IDisposable
{
    private readonly TempDir _temp = new();

    private string FilePath => Path.Combine(_temp.FullPath, "data", "todos.json");

    public void Dispose() => _temp.Dispose();

    private SharedJsonFileTodoRepository Create(
        bool seed = false,
        ILogger<SharedJsonFileTodoRepository>? logger = null,
        int lockTimeoutMilliseconds = 10_000,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null) =>
        new(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = FilePath,
                LockTimeoutMilliseconds = lockTimeoutMilliseconds
            },
            new InMemoryTodoOptions { SeedSampleData = seed },
            timeProvider ?? TimeProvider.System,
            logger,
            fileStorage);

    private static TodoItem NewItem(
        string title,
        string? userId = null,
        bool isCompleted = false,
        DateTimeOffset? dueAtUtc = null,
        TodoPriority priority = TodoPriority.Normal) =>
        new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UserId = userId,
            IsCompleted = isCompleted,
            DueAtUtc = dueAtUtc,
            Priority = priority
        };

    private int TasksInFile() => JsonDocument.Parse(File.ReadAllText(FilePath)).RootElement.GetArrayLength();

    [Fact]
    public async Task TaskAddedThroughOneRepository_IsVisibleThroughAnother()
    {
        var a = Create();
        var b = Create();
        var item = NewItem("created on A");

        await a.AddAsync(item);

        var found = await b.GetByIdAsync(item.Id);
        Assert.NotNull(found);
        Assert.Equal("created on A", found!.Title);
        Assert.Equal(1, await b.CountAsync());
    }

    [Fact]
    public async Task UpdateAndDelete_AreVisibleThroughAnotherRepository()
    {
        var a = Create();
        var b = Create();
        var item = NewItem("original");
        await a.AddAsync(item);

        var changed = item.Clone();
        changed.Title = "changed on A";
        changed.IsCompleted = true;
        Assert.Equal(TodoUpdateResult.Updated, await a.UpdateAsync(changed, item.Version));

        var afterUpdate = await b.GetByIdAsync(item.Id);
        Assert.Equal("changed on A", afterUpdate!.Title);
        Assert.True(afterUpdate.IsCompleted);
        Assert.Equal(item.Version + 1, afterUpdate.Version);

        Assert.True(await b.DeleteAsync(item.Id));
        Assert.Null(await a.GetByIdAsync(item.Id));
        Assert.Equal(0, await a.CountAsync());
    }

    [Fact]
    public async Task UpdateAndDelete_OfUnknownTask_ReturnFalse()
    {
        var repository = Create();

        Assert.Equal(TodoUpdateResult.NotFound, await repository.UpdateAsync(NewItem("ghost"), expectedVersion: 1));
        Assert.False(await repository.DeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task UpdateAsync_StaleVersion_ReturnsVersionConflictAndDoesNotChangeTheStoredTask()
    {
        // Regression test for 0VP-T4-F13: a write built from a version the caller no longer holds
        // must be rejected, not silently applied over whatever another instance already wrote.
        var repository = Create();
        var item = await repository.AddAsync(NewItem("original"));

        var changed = item.Clone();
        changed.Title = "changed";

        var result = await repository.UpdateAsync(changed, item.Version + 1);

        Assert.Equal(TodoUpdateResult.VersionConflict, result);
        var stored = await repository.GetByIdAsync(item.Id);
        Assert.Equal("original", stored!.Title);
        Assert.Equal(item.Version, stored.Version);
    }

    [Fact]
    public async Task GetAll_FiltersByCompletionAndUser_LikeTheInMemoryRepository()
    {
        var repository = Create();
        await repository.AddAsync(NewItem("anna open", "anna"));
        await repository.AddAsync(NewItem("anna done", "ANNA", isCompleted: true));
        await repository.AddAsync(NewItem("petr open", "petr"));

        Assert.Equal(3, (await repository.GetAllAsync()).Count);
        Assert.Equal(2, (await repository.GetAllAsync(userId: "anna")).Count);
        Assert.Single(await repository.GetAllAsync(isCompleted: true, userId: "anna"));
        Assert.Equal(2, (await repository.GetAllAsync(isCompleted: false)).Count);
    }

    [Fact]
    public async Task GetOverdue_FiltersByUserAndStrictDueDate_AndOrdersByDueDateThenPriority()
    {
        var repository = Create();
        var asOfUtc = new DateTimeOffset(2026, 1, 16, 12, 0, 0, TimeSpan.Zero);
        await repository.AddAsync(NewItem("later", "anna", dueAtUtc: asOfUtc.AddSeconds(-1)));
        await repository.AddAsync(NewItem("earlier low", "anna", dueAtUtc: asOfUtc.AddSeconds(-2), priority: TodoPriority.Low));
        await repository.AddAsync(NewItem("earlier high", "ANNA", dueAtUtc: asOfUtc.AddSeconds(-2), priority: TodoPriority.High));
        await repository.AddAsync(NewItem("exactly due", "anna", dueAtUtc: asOfUtc));
        await repository.AddAsync(NewItem("completed", "anna", isCompleted: true, dueAtUtc: asOfUtc.AddDays(-1)));
        await repository.AddAsync(NewItem("no due date", "anna"));
        await repository.AddAsync(NewItem("other user", "petr", dueAtUtc: asOfUtc.AddDays(-1)));

        var result = await repository.GetOverdueAsync(asOfUtc, "anna");

        Assert.Equal(new[] { "earlier high", "earlier low", "later" }, result.Select(item => item.Title));
    }

    [Fact]
    public async Task Add_WithExistingId_Throws_AndLeavesTheFileUnchanged()
    {
        var repository = Create();
        var item = NewItem("one");
        await repository.AddAsync(item);

        await Assert.ThrowsAsync<TodoAlreadyExistsException>(() => repository.AddAsync(item));

        Assert.Equal(1, TasksInFile());
    }

    [Fact]
    public async Task AddRange_IsAtomic_WhenOneIdAlreadyExists()
    {
        var repository = Create();
        var existing = NewItem("existing");
        await repository.AddAsync(existing);

        var batch = new[] { NewItem("new 1"), existing, NewItem("new 2") };

        await Assert.ThrowsAsync<TodoAlreadyExistsException>(() => repository.AddRangeAsync(batch));

        Assert.Equal(1, await repository.CountAsync());
        Assert.Equal(1, TasksInFile());
    }

    [Fact]
    public async Task AddRange_StoresTheWholeBatch()
    {
        var a = Create();
        var b = Create();

        var stored = await a.AddRangeAsync(new[] { NewItem("1"), NewItem("2"), NewItem("3") });

        Assert.Equal(3, stored.Count);
        Assert.Equal(3, await b.CountAsync());
    }

    [Fact]
    public async Task InvalidNullInputs_ReturnFaultedTasks()
    {
        var repository = Create();

        var addTask = repository.AddAsync(null!);
        var addRangeTask = repository.AddRangeAsync(null!);
        var addRangeItemTask = repository.AddRangeAsync([null!]);
        var updateTask = repository.UpdateAsync(null!, expectedVersion: 1);

        Assert.True(addTask.IsFaulted);
        Assert.True(addRangeTask.IsFaulted);
        Assert.True(addRangeItemTask.IsFaulted);
        Assert.True(updateTask.IsFaulted);
        await Assert.ThrowsAsync<ArgumentNullException>(() => addTask);
        await Assert.ThrowsAsync<ArgumentNullException>(() => addRangeTask);
        await Assert.ThrowsAsync<ArgumentException>(() => addRangeItemTask);
        await Assert.ThrowsAsync<ArgumentNullException>(() => updateTask);
    }

    [Fact]
    public async Task MissingFile_StartsEmpty_AndReadingDoesNotCreateIt()
    {
        var repository = Create();

        Assert.Equal(0, await repository.CountAsync());
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task RepositoryUsesInjectedFileStorageForReadsAndWrites()
    {
        var storage = new RecordingFileStorage();
        var repository = Create(fileStorage: storage);

        await repository.AddAsync(NewItem("stored through abstraction"));
        Assert.Equal(1, await repository.CountAsync());

        Assert.Equal(2, storage.ReadCount);
        Assert.Equal(1, storage.WriteCount);
        Assert.True(storage.LastFlushToDisk);
    }

    [Fact]
    public async Task CorruptedFile_IsBackedUpThroughInjectedFileStorage()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, "<<<not json>>>");
        var storage = new RecordingFileStorage();

        Assert.Equal(0, await Create(fileStorage: storage).CountAsync());

        Assert.Equal(1, storage.CopyCount);
    }

    [Fact]
    public async Task CorruptedFile_WhenBackupIsCancelled_IsBackedUpByTheNextOperation()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, "<<<not json>>>");
        var storage = new RecordingFileStorage { CancelNextCopy = true };
        var repository = Create(fileStorage: storage);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.CountAsync());
        await repository.AddAsync(NewItem("after cancelled backup"));

        Assert.Equal(2, storage.CopyCount);
        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "todos.json.corrupt-*"));
        Assert.Equal("<<<not json>>>", await File.ReadAllTextAsync(backup));
    }

    [Fact]
    public async Task CorruptedFile_WhenBackupFails_LogsOriginalErrorBacksOffAllowsReadsAndRecovers()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        const string corruptedContent = "<<<not json>>>";
        await File.WriteAllTextAsync(FilePath, corruptedContent);
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));
        var logger = new ListLogger();
        var storage = new RecordingFileStorage
        {
            CopyFailure = new UnauthorizedAccessException("Access denied.")
        };
        var repository = Create(logger: logger, fileStorage: storage, timeProvider: time);

        Assert.Equal(0, await repository.CountAsync());
        Assert.Empty(await repository.GetAllAsync());
        Assert.Null(await repository.GetByIdAsync(Guid.NewGuid()));

        var exception = await Assert.ThrowsAsync<IOException>(() => repository.AddAsync(NewItem("must not be lost")));
        Assert.Contains("writes are suspended", exception.Message);
        Assert.Equal(corruptedContent, await File.ReadAllTextAsync(FilePath));
        Assert.Equal(0, storage.WriteCount);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "todos.json.corrupt-*"));

        // Repeated reads and failed writes during the backoff interval must not spam logs or copy retries,
        // and the original JsonException must still be logged once even when backup failed.
        Assert.Equal(1, storage.CopyCount);
        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<JsonException>(error.Exception);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);

        storage.CopyFailure = null;
        time.Set(time.GetUtcNow().AddSeconds(31));
        await repository.AddAsync(NewItem("recovered after backup becomes writable"));

        Assert.Equal(2, storage.CopyCount);
        Assert.Equal(1, await repository.CountAsync());
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "todos.json.corrupt-*"));
    }

    [Fact]
    public async Task CorruptedFile_WhenDeterministicBackupIsTruncated_OverwritesItWithCompleteCopy()
    {
        var directory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);
        const string corruptedContent = "<<<not json>>>";
        await File.WriteAllTextAsync(FilePath, corruptedContent);
        var stamp = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(corruptedContent)));
        var backupPath = $"{FilePath}.corrupt-{stamp}";
        await File.WriteAllTextAsync(backupPath, "<<<not");

        Assert.Equal(0, await Create().CountAsync());

        Assert.Equal(corruptedContent, await File.ReadAllTextAsync(backupPath));
    }

    [Fact]
    public async Task CorruptedFile_ReadByMultipleRepositories_UsesOneBackupWithoutOverwritingIt()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        const string corruptedContent = "<<<not json>>>";
        await File.WriteAllTextAsync(FilePath, corruptedContent);

        Assert.Equal(0, await Create().CountAsync());
        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "todos.json.corrupt-*"));
        var originalBackupTime = File.GetLastWriteTimeUtc(backup);
        Assert.Equal(0, await Create().CountAsync());

        Assert.Equal(backup, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "todos.json.corrupt-*")));
        Assert.Equal(originalBackupTime, File.GetLastWriteTimeUtc(backup));
        Assert.Equal(corruptedContent, await File.ReadAllTextAsync(backup));
    }

    [Fact]
    public async Task FileWithUtf8Bom_IsLoaded()
    {
        await Create().AddAsync(NewItem("with BOM"));
        var json = await File.ReadAllBytesAsync(FilePath);
        await File.WriteAllBytesAsync(FilePath, [0xEF, 0xBB, 0xBF, .. json]);

        var item = Assert.Single(await Create().GetAllAsync());

        Assert.Equal("with BOM", item.Title);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, " \t\r\n")]
    [InlineData(true, "")]
    [InlineData(true, " \r\n")]
    public async Task BlankFile_IsNotReportedAsCorrupted(bool withBom, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        byte[] bom = withBom ? [0xEF, 0xBB, 0xBF] : [];
        await File.WriteAllBytesAsync(FilePath, [.. bom, .. System.Text.Encoding.UTF8.GetBytes(content)]);
        var storage = new RecordingFileStorage();

        Assert.Equal(0, await Create(fileStorage: storage).CountAsync());

        Assert.Equal(0, storage.CopyCount);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("x", 1)]
    public async Task LongWhitespaceFile_IsCheckedToTheEnd(string suffix, int expectedBackups)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, new string(' ', 10_000) + suffix);
        var storage = new RecordingFileStorage();

        Assert.Equal(0, await Create(fileStorage: storage).CountAsync());

        Assert.Equal(expectedBackups, storage.CopyCount);
    }

    [Fact]
    public async Task Load_WhenFileIsMissing_AndSeedingIsOn_CreatesSeededFile()
    {
        var repository = Create(seed: true);

        await repository.LoadAsync();

        Assert.True(File.Exists(FilePath));
        Assert.Equal(4, await repository.CountAsync());
    }

    [Fact]
    public async Task Load_ByManyInstancesStartingAtOnce_SeedsOnlyOnce()
    {
        var repositories = Enumerable.Range(0, 5).Select(_ => Create(seed: true)).ToList();

        await Task.WhenAll(repositories.Select(repository => Task.Run(() => repository.LoadAsync())));

        foreach (var repository in repositories)
        {
            Assert.Equal(4, await repository.CountAsync());
        }

        Assert.Equal(4, TasksInFile());
    }

    [Fact]
    public async Task Load_WhenFileIsMissing_AndSeedingIsOff_StartsEmpty()
    {
        var repository = Create(seed: false);

        await repository.LoadAsync();

        Assert.Equal(0, await repository.CountAsync());
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task Load_WhenFileExists_KeepsItsContent_AndDoesNotSeed()
    {
        await Create().AddAsync(NewItem("existing"));

        var second = Create(seed: true);
        await second.LoadAsync();

        Assert.Equal(1, await second.CountAsync());
    }

    [Fact]
    public async Task EmptyFile_IsTreatedAsNoTasks()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, "   ");

        Assert.Equal(0, await Create().CountAsync());
    }

    [Fact]
    public async Task CorruptedFile_StartsEmpty_LogsOnce_KeepsABackup_AndRecoversOnNextWrite()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, "<<<not json>>>");
        var logger = new ListLogger();
        var repository = Create(logger: logger);

        Assert.Equal(0, await repository.CountAsync());
        Assert.Equal(0, await repository.CountAsync());

        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("corrupted", error.Message);

        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "todos.json.corrupt-*"));
        Assert.Equal("<<<not json>>>", await File.ReadAllTextAsync(backup));

        await repository.AddAsync(NewItem("after corruption"));

        Assert.Equal(1, TasksInFile());
        Assert.Equal(1, await Create().CountAsync());
    }

    [Fact]
    public async Task ConcurrentWritesFromManyRepositories_LoseNothing_AndLeaveValidJson()
    {
        const int repositoryCount = 6;
        const int writesPerRepository = 20;

        var ids = new ConcurrentBag<Guid>();
        var repositories = Enumerable.Range(0, repositoryCount).Select(_ => Create()).ToList();

        await Task.WhenAll(repositories.Select(repository => Task.Run(async () =>
        {
            for (var i = 0; i < writesPerRepository; i++)
            {
                var item = NewItem($"task-{i}");
                await repository.AddAsync(item);
                ids.Add(item.Id);
            }
        })));

        var all = await Create().GetAllAsync();

        Assert.Equal(repositoryCount * writesPerRepository, all.Count);
        Assert.Equal(ids.Count, all.Select(item => item.Id).Distinct().Count());
        Assert.Equal(repositoryCount * writesPerRepository, TasksInFile());
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "*.tmp"));
    }

    [Fact]
    public async Task ConcurrentReadModifyWrite_OnTheSameTask_NeverCorruptsTheFile()
    {
        var seed = Create();
        var item = NewItem("contended");
        await seed.AddAsync(item);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(n => Task.Run(async () =>
        {
            var repository = Create();

            for (var i = 0; i < 15; i++)
            {
                TodoUpdateResult result;
                do
                {
                    var copy = (await repository.GetByIdAsync(item.Id))!;
                    copy.Title = $"writer-{n}-{i}";
                    result = await repository.UpdateAsync(copy, copy.Version);
                }
                while (result == TodoUpdateResult.VersionConflict);
            }
        })));

        Assert.Equal(1, TasksInFile());
        Assert.StartsWith("writer-", (await Create().GetByIdAsync(item.Id))!.Title);
    }

    [Fact]
    public async Task UpdateAsync_ConcurrentWritersFromManyRepositoriesRetryingOnConflict_LoseNoIncrement()
    {
        // Regression test for 0VP-T4-F13: the old GetByIdAsync -> mutate -> UpdateAsync controller
        // pattern is two separate repository calls, so a concurrent writer (even from another
        // instance sharing the same file) can read in between and silently overwrite the result.
        // With optimistic concurrency every writer retries its own increment on VersionConflict
        // (exactly what a well-behaved client does) and none of it is lost, even across several
        // repository instances sharing one file.
        const int writerCount = 6;
        const int incrementsPerWriter = 15;

        var seed = Create();
        var item = NewItem("contended-counter");
        item.Description = "0";
        await seed.AddAsync(item);

        await Task.WhenAll(Enumerable.Range(0, writerCount).Select(_ => Task.Run(async () =>
        {
            var repository = Create();

            for (var i = 0; i < incrementsPerWriter; i++)
            {
                TodoUpdateResult result;
                do
                {
                    var current = (await repository.GetByIdAsync(item.Id))!;
                    var next = current.Clone();
                    next.Description = (int.Parse(current.Description ?? "0") + 1).ToString();

                    result = await repository.UpdateAsync(next, current.Version);
                }
                while (result == TodoUpdateResult.VersionConflict);
            }
        })));

        Assert.Equal(1, TasksInFile());
        var stored = await Create().GetByIdAsync(item.Id);
        Assert.Equal(writerCount * incrementsPerWriter, int.Parse(stored!.Description!));
    }

    [Fact]
    public async Task WhenAnotherProcessHoldsTheLock_TheOperationTimesOutInsteadOfHanging()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        using var held = new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var repository = Create(lockTimeoutMilliseconds: 150);

        await Assert.ThrowsAsync<TimeoutException>(() => repository.CountAsync());
    }

    [Fact]
    public async Task AcquireFileLock_WhenAccessIsDenied_FailsWithoutRetrying()
    {
        var openAttempts = 0;
        using var repository = new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = FilePath,
                LockTimeoutMilliseconds = 10_000
            },
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            null,
            null,
            _ =>
            {
                openAttempts++;
                throw new UnauthorizedAccessException("Access denied.");
            });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => repository.CountAsync());

        Assert.Equal(1, openAttempts);
    }

    [Fact]
    public async Task AcquireFileLock_WhenDirectoryIsMissing_FailsWithoutRetrying()
    {
        var openAttempts = 0;
        using var repository = new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = FilePath,
                LockTimeoutMilliseconds = 10_000
            },
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            null,
            null,
            _ =>
            {
                openAttempts++;
                throw new DirectoryNotFoundException("Directory not found.");
            });

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => repository.CountAsync());

        Assert.Equal(1, openAttempts);
    }

    [Fact]
    public async Task AcquireFileLock_WhenPermanentIOExceptionOccurs_FailsWithoutRetrying()
    {
        var openAttempts = 0;
        using var repository = new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = FilePath,
                LockTimeoutMilliseconds = 10_000
            },
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            null,
            null,
            _ =>
            {
                openAttempts++;
                throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
            });

        await Assert.ThrowsAsync<IOException>(() => repository.CountAsync());

        Assert.Equal(1, openAttempts);
    }

    [Fact]
    public async Task AcquireFileLock_WhenContentionResolvesOnRetry_Succeeds()
    {
        var openAttempts = 0;
        var lockDirectory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(lockDirectory);

        using var repository = new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = FilePath,
                LockTimeoutMilliseconds = 5_000
            },
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            null,
            null,
            lockPath =>
            {
                openAttempts++;
                if (openAttempts == 1)
                {
                    throw new IOException("The process cannot access the file.", unchecked((int)0x80070020));
                }

                return new FileStream(
                    lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.Asynchronous);
            });

        Assert.Equal(0, await repository.CountAsync());
        Assert.Equal(2, openAttempts);
    }

    [Fact]
    public async Task LockIsReleased_AfterEveryOperation_EvenWhenItFails()
    {
        var repository = Create();
        var item = NewItem("one");
        await repository.AddAsync(item);
        await Assert.ThrowsAsync<TodoAlreadyExistsException>(() => repository.AddAsync(item));

        // If the lock leaked, opening the lock file exclusively would fail.
        using var probe = new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.NotNull(probe);
    }

    [Fact]
    public async Task Save_IsANoOp_BecauseEveryChangeIsWrittenImmediately()
    {
        var repository = Create();

        await repository.SaveAsync();

        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task Save_WhenCancelled_ReturnsCancelledTask()
    {
        var repository = Create();
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        var saveTask = repository.SaveAsync(cancellationSource.Token);

        Assert.True(saveTask.IsCanceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saveTask);
    }

    [Fact]
    public async Task FileFormat_IsReadableByTheSnapshotRepository()
    {
        var item = NewItem("portable", "anna");
        await Create().AddAsync(item);

        var snapshot = new InMemoryTodoRepository(
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System,
            new PhysicalFileStorage(),
            new JsonPersistenceOptions { Enabled = true, FilePath = FilePath });
        await snapshot.LoadAsync();

        var loaded = Assert.Single(await snapshot.GetAllAsync());
        Assert.Equal(item.Id, loaded.Id);
        Assert.Equal("anna", loaded.UserId);
    }

    private sealed class ListLogger : ILogger<SharedJsonFileTodoRepository>
    {
        private readonly object _lock = new();
        private readonly List<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

        public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
        {
            get
            {
                lock (_lock)
                {
                    return _entries.ToList();
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_lock)
            {
                _entries.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }

    private sealed class RecordingFileStorage : IFileStorage
    {
        private readonly PhysicalFileStorage _physical = new();

        public int ReadCount { get; private set; }

        public int WriteCount { get; private set; }

        public int CopyCount { get; private set; }

        public bool? LastFlushToDisk { get; private set; }

        public bool CancelNextCopy { get; set; }

        public Exception? CopyFailure { get; set; }

        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            return _physical.ReadAllTextAsync(path, cancellationToken);
        }

        public Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            return _physical.OpenReadAsync(path, cancellationToken);
        }

        public Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default)
        {
            WriteCount++;
            return _physical.WriteAllTextAsync(path, content, cancellationToken);
        }

        public Task WriteAllTextAsync(
            string path,
            string content,
            bool flushToDisk,
            CancellationToken cancellationToken = default)
        {
            WriteCount++;
            LastFlushToDisk = flushToDisk;
            return _physical.WriteAllTextAsync(path, content, flushToDisk, cancellationToken);
        }

        public Task CopyAsync(
            string sourcePath,
            string destinationPath,
            bool overwrite,
            CancellationToken cancellationToken = default)
        {
            CopyCount++;

            if (CancelNextCopy)
            {
                CancelNextCopy = false;
                return Task.FromException(new OperationCanceledException());
            }

            if (CopyFailure is not null)
            {
                return Task.FromException(CopyFailure);
            }

            return _physical.CopyAsync(sourcePath, destinationPath, overwrite, cancellationToken);
        }
    }
}
