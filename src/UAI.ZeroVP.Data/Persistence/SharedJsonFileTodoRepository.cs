using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Logging;
using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Task repository whose single source of truth is a JSON file shared across multiple API instances
/// (and multiple processes). Each operation proceeds as follows:
/// <list type="number">
/// <item>acquires the <c>{file}.lock</c> file lock (plus an in-process <see cref="SemaphoreSlim"/>),</item>
/// <item>reads the current content from the file,</item>
/// <item>executes the operation and writes the updated content to a temporary file that atomically replaces the original.</item>
/// </list>
/// As a result, a task created by one instance is immediately visible to all others, concurrent writes
/// are serialized (no lost or corrupted data), and a crash mid-write never leaves a partially written file.
/// The file content is validated on every read exactly as in the snapshot mode (<see cref="TodoFileReader"/>);
/// if it is corrupted, every operation throws <see cref="TodoStorageCorruptedException"/> and the file is
/// never overwritten. <see cref="LoadAsync"/> only prepares the file on startup; <see cref="SaveAsync"/>
/// does nothing because every change is written immediately.
/// </summary>
public sealed class SharedJsonFileTodoRepository : ITodoRepository, IDisposable
{
    private readonly string _filePath;
    private readonly string _lockPath;
    private readonly JsonPersistenceOptions _options;
    private readonly InMemoryTodoOptions _todoOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SharedJsonFileTodoRepository> _logger;
    private readonly IFileStorage _fileStorage;
    private readonly Func<string, FileStream> _openLockFile;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Creates a repository backed by the file specified in <see cref="JsonPersistenceOptions.FilePath"/>.</summary>
    public SharedJsonFileTodoRepository(
        JsonPersistenceOptions options,
        InMemoryTodoOptions? todoOptions = null,
        TimeProvider? timeProvider = null,
        ILogger<SharedJsonFileTodoRepository>? logger = null,
        IFileStorage? fileStorage = null)
        : this(options, todoOptions, timeProvider, logger, fileStorage, OpenLockFile)
    {
    }

    internal SharedJsonFileTodoRepository(
        JsonPersistenceOptions options,
        InMemoryTodoOptions? todoOptions,
        TimeProvider? timeProvider,
        ILogger<SharedJsonFileTodoRepository>? logger,
        IFileStorage? fileStorage,
        Func<string, FileStream> openLockFile)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _todoOptions = todoOptions ?? new InMemoryTodoOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<SharedJsonFileTodoRepository>.Instance;
        _fileStorage = fileStorage ?? new PhysicalFileStorage();
        _openLockFile = openLockFile ?? throw new ArgumentNullException(nameof(openLockFile));
        _filePath = Path.GetFullPath(options.FilePath);
        _lockPath = _filePath + ".lock";
    }

    /// <summary>Full path to the shared file.</summary>
    public string FilePath => _filePath;

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetAllAsync(TodoQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        return ExecuteAsync<IReadOnlyList<TodoItem>>(
            (items, _) => (items.Values.QueryAll(query), false),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(OverdueTodoQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        return ExecuteAsync<IReadOnlyList<TodoItem>>(
            (items, _) => (items.Values.QueryOverdue(query), false),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        ExecuteAsync<TodoItem?>(
            (items, _) => (items.TryGetValue(id, out var item) ? item.Clone() : null, false),
            cancellationToken);

    /// <inheritdoc />
    public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        var stored = TodoRepositoryRules.PrepareNew(item, nameof(item));

        return ExecuteAsync(
            (items, _) =>
            {
                if (!items.TryAdd(stored.Id, stored))
                {
                    throw new TodoAlreadyExistsException(stored.Id);
                }

                return (stored.Clone(), true);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default)
    {
        var toStore = TodoRepositoryRules.PrepareNewBatch(items, nameof(items));

        if (toStore.Count == 0)
        {
            // Nothing to store, so there is no reason to lock and rewrite the file.
            return cancellationToken.IsCancellationRequested
                ? Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken)
                : Task.FromResult<IReadOnlyList<TodoItem>>([]);
        }

        return ExecuteAsync<IReadOnlyList<TodoItem>>(
            (existing, _) =>
            {
                // The batch is atomic: check every identifier before adding any task.
                foreach (var item in toStore)
                {
                    if (existing.ContainsKey(item.Id))
                    {
                        throw new TodoAlreadyExistsException(item.Id);
                    }
                }

                foreach (var item in toStore)
                {
                    existing.Add(item.Id, item);
                }

                return (toStore.ConvertAll(item => item.Clone()), true);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The version check and the write happen inside one <see cref="ExecuteAsync{T}"/> call, under
    /// the same process-wide gate and file lock as every other operation here, so a concurrent
    /// <c>PUT</c>/<c>complete</c> for the same task (even from another instance) cannot read the
    /// file in between and silently overwrite this one's result - it instead sees a stale
    /// <paramref name="expectedVersion"/> and gets <see cref="TodoUpdateResult.VersionConflict"/>
    /// (issue 0VP-T4-F13).
    /// </remarks>
    public Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default)
    {
        TodoRepositoryRules.ValidateUpdate(item, expectedVersion);

        return ExecuteAsync(
            (items, _) =>
            {
                if (!items.TryGetValue(item.Id, out var existing))
                {
                    return (TodoUpdateOutcome.NotFound, false);
                }

                if (existing.Version != expectedVersion)
                {
                    return (TodoUpdateOutcome.VersionConflict, false);
                }

                if (TodoRepositoryRules.IsVersionExhausted(existing))
                {
                    return (TodoUpdateOutcome.VersionExhausted, false);
                }

                var replacement = TodoRepositoryRules.PrepareReplacement(existing, item);
                items[item.Id] = replacement;

                return (TodoUpdateOutcome.Updated(replacement.Clone()), true);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            (items, _) =>
            {
                var removed = items.Remove(id);

                return (removed, removed);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync((items, _) => (items.Count, false), cancellationToken);

    /// <summary>
    /// Prepares the shared file on instance startup: if it does not exist, creates it with sample data
    /// (when <see cref="InMemoryTodoOptions.SeedSampleData"/> is enabled). When multiple instances start
    /// concurrently, only the first one seeds it; the others see the existing file.
    /// </summary>
    /// <exception cref="TodoStorageCorruptedException">The file exists but its content cannot be used.</exception>
    public Task LoadAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            (items, file) =>
            {
                if (file.IsBlank)
                {
                    _logger.LogWarning(
                        PersistenceLogEvents.StorageFileEmpty,
                        "Shared storage file '{FilePath}' is empty. Starting with no tasks.",
                        _filePath);

                    return (0, false);
                }

                if (file.Exists)
                {
                    if (file.SkippedNullEntries > 0)
                    {
                        _logger.LogWarning(
                            PersistenceLogEvents.StorageNullEntriesSkipped,
                            "Shared storage file '{FilePath}' contains {SkippedCount} empty (null) entries; they are skipped and removed on the next write.",
                            _filePath,
                            file.SkippedNullEntries);
                    }

                    _logger.LogInformation(
                        PersistenceLogEvents.StorageLoaded,
                        "Shared storage file '{FilePath}' is in use ({Count} task(s)).",
                        _filePath,
                        items.Count);

                    return (items.Count, false);
                }

                if (!_todoOptions.SeedSampleData)
                {
                    _logger.LogInformation(
                        PersistenceLogEvents.StorageFileMissing,
                        "Shared storage file '{FilePath}' was not found. It is created on the first write.",
                        _filePath);

                    return (0, false);
                }

                foreach (var sample in TodoSampleData.Create(_timeProvider.GetUtcNow()))
                {
                    items[sample.Id] = sample;
                }

                _logger.LogInformation(
                    PersistenceLogEvents.StorageFileMissing,
                    "Shared storage file '{FilePath}' was not found. Created it with {Count} sample task(s).",
                    _filePath,
                    items.Count);

                return (items.Count, true);
            },
            cancellationToken);

    /// <summary>
    /// Reads and validates the shared file under the same locks as every other operation, without
    /// changing it. A missing or empty file is valid. Used by the health check, so a file that becomes
    /// corrupted while the application runs is reported as unhealthy.
    /// </summary>
    /// <exception cref="TodoStorageCorruptedException">The file exists but its content cannot be used.</exception>
    /// <exception cref="TodoStorageLockTimeoutException">The file lock (another instance, or the queue of requests in this one) stayed busy longer than <see cref="JsonPersistenceOptions.LockTimeoutMilliseconds"/>.</exception>
    public Task VerifyFileAsync(CancellationToken cancellationToken = default) =>
        // ExecuteAsync reads and validates the file; the operation itself has no result (true is a
        // placeholder) and changes nothing (false), so the file is not rewritten.
        ExecuteAsync((_, _) => (true, false), cancellationToken);

    /// <summary>No-op: shared mode persists every change immediately.</summary>
    public Task SaveAsync(CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;

    /// <summary>Releases the <see cref="SemaphoreSlim"/> used to serialize operations within the process.</summary>
    public void Dispose() => _gate.Dispose();

    private async Task<T> ExecuteAsync<T>(
        Func<Dictionary<Guid, TodoItem>, SharedFileState, (T Result, bool Changed)> operation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // One deadline for both locks: waiting behind other requests of this process counts against
        // LockTimeoutMilliseconds too, so a long in-process queue ends with a lock timeout (503)
        // instead of an unbounded wait.
        var timeout = TimeSpan.FromMilliseconds(_options.LockTimeoutMilliseconds);
        var startedAt = _timeProvider.GetTimestamp();

        if (!await _gate.WaitAsync(timeout, cancellationToken).ConfigureAwait(false))
        {
            throw new TodoStorageLockTimeoutException(_lockPath, _options.LockTimeoutMilliseconds);
        }

        try
        {
            using var fileLock = await AcquireFileLockAsync(startedAt, timeout, cancellationToken).ConfigureAwait(false);

            // Throws TodoStorageCorruptedException before the operation runs, so a corrupted file is never overwritten.
            var content = await TodoFileReader.ReadAsync(_fileStorage, _filePath, cancellationToken).ConfigureAwait(false);
            var items = content?.Items.ToDictionary(item => item.Id) ?? [];

            var fileState = new SharedFileState(content is not null, content?.IsBlank ?? false, content?.SkippedNullEntries ?? 0);
            var (result, changed) = operation(items, fileState);

            if (changed)
            {
                await WriteItemsAsync(items.Values, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Acquires an exclusive lock via the <c>.lock</c> file (<see cref="FileShare.None"/>). When held by
    /// another process, retries with exponential backoff until <paramref name="timeout"/> has elapsed since
    /// <paramref name="startedAt"/> (the start of the whole operation, including the in-process wait).
    /// </summary>
    private async Task<FileStream> AcquireFileLockAsync(long startedAt, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var delayMilliseconds = 2;

        while (true)
        {
            try
            {
                return _openLockFile(_lockPath);
            }
            catch (IOException exception) when (IsLockContention(exception))
            {
                if (_timeProvider.GetElapsedTime(startedAt) >= timeout)
                {
                    throw new TodoStorageLockTimeoutException(_lockPath, _options.LockTimeoutMilliseconds, exception);
                }
            }

            await Task.Delay(delayMilliseconds + RandomNumberGenerator.GetInt32(0, 5), cancellationToken).ConfigureAwait(false);
            delayMilliseconds = Math.Min(delayMilliseconds * 2, 50);
        }
    }

    // True only when another process holds the lock file, which is worth retrying. The exact type check is
    // deliberate: subclasses such as FileNotFoundException, DirectoryNotFoundException or PathTooLongException
    // are permanent errors and must fail at once instead of waiting for the lock timeout.
    private static bool IsLockContention(IOException exception)
    {
        if (exception.GetType() != typeof(IOException))
        {
            return false;
        }

        const int sharingViolation = unchecked((int)0x80070020);
        const int lockViolation = unchecked((int)0x80070021);
        const int posixWouldBlockLinux = 11;
        const int posixWouldBlockBsd = 35;

        return exception.HResult is sharingViolation or lockViolation or posixWouldBlockLinux or posixWouldBlockBsd;
    }

    private static FileStream OpenLockFile(string path) =>
        new(
            path,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.Asynchronous);

    private async Task WriteItemsAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(
            items.OrderBy(item => item.CreatedAtUtc).ThenBy(item => item.Id).ToList(),
            TodoJson.Options);

        await _fileStorage.WriteAllTextAsync(
            _filePath,
            json,
            flushToDisk: true,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the operation needs to know about the file besides its tasks.</summary>
    /// <param name="Exists">The file existed when it was read.</param>
    /// <param name="IsBlank">The file existed but was empty or contained only whitespace.</param>
    /// <param name="SkippedNullEntries">Number of <c>null</c> entries that were skipped while reading.</param>
    private readonly record struct SharedFileState(bool Exists, bool IsBlank, int SkippedNullEntries);
}
