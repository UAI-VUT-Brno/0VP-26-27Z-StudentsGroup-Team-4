using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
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
/// Does not require <see cref="LoadAsync"/> or <see cref="SaveAsync"/> to function; shutdown persistence
/// is unnecessary because every change is written immediately.
/// </summary>
public sealed class SharedJsonFileTodoRepository : ITodoRepository, IDisposable
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly TimeSpan FailedBackupRetryInterval = TimeSpan.FromSeconds(30);

    private readonly string _filePath;
    private readonly string _lockPath;
    private readonly JsonPersistenceOptions _options;
    private readonly InMemoryTodoOptions _todoOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SharedJsonFileTodoRepository> _logger;
    private readonly IFileStorage _fileStorage;
    private readonly Func<string, FileStream> _openLockFile;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _reportedCorruptionStamp;
    private string? _failedBackupStamp;
    private Exception? _lastBackupFailure;
    private DateTimeOffset _nextBackupRetryAtUtc;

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
    public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<IReadOnlyList<TodoItem>>(
            (items, _) => (items.Values.QueryAll(isCompleted, userId), false),
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<IReadOnlyList<TodoItem>>(
            (items, _) => (items.Values.QueryOverdue(asOfUtc, userId), false),
            cancellationToken);

    /// <inheritdoc />
    public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        ExecuteAsync<TodoItem?>(
            (items, _) => (items.TryGetValue(id, out var item) ? item.Clone() : null, false),
            cancellationToken);

    /// <inheritdoc />
    public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return Task.FromException<TodoItem>(new ArgumentNullException(nameof(item)));
        }

        var stored = item.Clone();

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
        if (items is null)
        {
            return Task.FromException<IReadOnlyList<TodoItem>>(new ArgumentNullException(nameof(items)));
        }

        List<TodoItem> toStore = [];
        foreach (var item in items)
        {
            if (item is null)
            {
                return Task.FromException<IReadOnlyList<TodoItem>>(
                    new ArgumentException("The batch must not contain null items.", nameof(items)));
            }

            toStore.Add(item.Clone());
        }

        return ExecuteAsync<IReadOnlyList<TodoItem>>(
            (existing, _) =>
            {
                // The batch is atomic: check every ID before adding any item.
                var seen = new HashSet<Guid>();

                foreach (var item in toStore)
                {
                    if (existing.ContainsKey(item.Id) || !seen.Add(item.Id))
                    {
                        throw new TodoAlreadyExistsException(item.Id);
                    }
                }

                foreach (var item in toStore)
                {
                    existing[item.Id] = item;
                }

                return (toStore.Select(item => item.Clone()).ToList(), true);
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
    public Task<TodoUpdateResult> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return Task.FromException<TodoUpdateResult>(new ArgumentNullException(nameof(item)));
        }

        return ExecuteAsync<TodoUpdateResult>(
            (items, _) =>
            {
                if (!items.TryGetValue(item.Id, out var existing))
                {
                    return (TodoUpdateResult.NotFound, false);
                }

                if (existing.Version != expectedVersion)
                {
                    return (TodoUpdateResult.VersionConflict, false);
                }

                var replacement = item.Clone();
                replacement.Version = expectedVersion + 1;
                items[item.Id] = replacement;

                return (TodoUpdateResult.Updated, true);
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
    /// Initializes the shared file on instance startup: if it does not exist, creates it with sample data
    /// (when <see cref="InMemoryTodoOptions.SeedSampleData"/> is enabled). When multiple instances start
    /// concurrently, only the first one seeds it; the others see the existing file.
    /// </summary>
    public Task LoadAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            (items, fileExists) =>
            {
                if (fileExists)
                {
                    _logger.LogInformation("Shared task storage '{FilePath}' is in use ({Count} task(s)).", _filePath, items.Count);

                    return (items.Count, false);
                }

                if (!_todoOptions.SeedSampleData)
                {
                    _logger.LogInformation("Shared task storage file '{FilePath}' was not found. Starting with an empty state.", _filePath);

                    return (0, false);
                }

                foreach (var sample in TodoSampleData.Create(_timeProvider.GetUtcNow()))
                {
                    items[sample.Id] = sample;
                }

                _logger.LogInformation("Shared task storage file '{FilePath}' was not found. Created it with {Count} sample task(s).", _filePath, items.Count);

                return (items.Count, true);
            },
            cancellationToken);

    /// <summary>No-op: shared mode persists every change immediately.</summary>
    public Task SaveAsync(CancellationToken cancellationToken = default) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;

    /// <summary>Releases the <see cref="SemaphoreSlim"/> used to serialize operations within the process.</summary>
    public void Dispose() => _gate.Dispose();

    private async Task<T> ExecuteAsync<T>(
        Func<Dictionary<Guid, TodoItem>, bool, (T Result, bool Changed)> operation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);

            var (items, fileExists, backupFailure) = await ReadItemsAsync(cancellationToken).ConfigureAwait(false);
            var (result, changed) = operation(items, fileExists);

            if (changed)
            {
                if (backupFailure is not null)
                {
                    throw new IOException(
                        "The corrupted task storage file could not be backed up; writes are suspended.",
                        backupFailure);
                }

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
    /// another process, retries with exponential backoff up to <see cref="JsonPersistenceOptions.LockTimeoutMilliseconds"/>.
    /// </summary>
    private async Task<FileStream> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var timeout = TimeSpan.FromMilliseconds(_options.LockTimeoutMilliseconds);
        var waited = Stopwatch.StartNew();
        var delayMilliseconds = 2;

        while (true)
        {
            try
            {
                return _openLockFile(_lockPath);
            }
            catch (IOException exception) when (IsLockContention(exception))
            {
                if (waited.Elapsed >= timeout)
                {
                    throw new TimeoutException(
                        $"Timed out after {_options.LockTimeoutMilliseconds} ms waiting for exclusive access to '{_lockPath}'.",
                        exception);
                }
            }

            await Task.Delay(delayMilliseconds + RandomNumberGenerator.GetInt32(0, 5), cancellationToken).ConfigureAwait(false);
            delayMilliseconds = Math.Min(delayMilliseconds * 2, 50);
        }
    }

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

    private async Task<(Dictionary<Guid, TodoItem> Items, bool FileExists, Exception? BackupFailure)> ReadItemsAsync(CancellationToken cancellationToken)
    {
        var items = new Dictionary<Guid, TodoItem>();

        Stream stream;
        try
        {
            stream = await _fileStorage.OpenReadAsync(_filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return (items, false, null);
        }
        catch (DirectoryNotFoundException)
        {
            return (items, false, null);
        }

        Exception? backupFailure = null;

        await using (stream.ConfigureAwait(false))
        {
            try
            {
                var loaded = await JsonSerializer.DeserializeAsync<List<TodoItem>>(
                    stream,
                    TodoJson.Options,
                    cancellationToken).ConfigureAwait(false);

                foreach (var item in loaded ?? [])
                {
                    if (item is not null)
                    {
                        items[item.Id] = item;
                    }
                }
            }
            catch (JsonException exception)
            {
                // An empty or whitespace-only file is not valid JSON, but it means "no tasks" rather than corruption.
                if (!await IsBlankAsync(cancellationToken).ConfigureAwait(false))
                {
                    backupFailure = await ReportCorruptionAsync(exception, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return (items, true, backupFailure);
    }

    /// <summary>
    /// Checks in chunks whether the file contains nothing but an optional UTF-8 BOM and JSON whitespace.
    /// The file is reopened, so the storage does not have to provide seekable streams.
    /// </summary>
    private async Task<bool> IsBlankAsync(CancellationToken cancellationToken)
    {
        var stream = await _fileStorage.OpenReadAsync(_filePath, cancellationToken).ConfigureAwait(false);

        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[4096];
            var count = await stream.ReadAtLeastAsync(buffer, Utf8Bom.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            var offset = buffer.AsSpan(0, count).StartsWith(Utf8Bom) ? Utf8Bom.Length : 0;

            while (count > 0)
            {
                if (buffer.AsSpan(offset, count - offset).IndexOfAnyExcept(" \t\r\n"u8) >= 0)
                {
                    return false;
                }

                offset = 0;
                count = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
    }

    private async Task<Exception?> ReportCorruptionAsync(JsonException exception, CancellationToken cancellationToken)
    {
        string stamp;
        try
        {
            await using var stream = await _fileStorage.OpenReadAsync(_filePath, cancellationToken).ConfigureAwait(false);
            stamp = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            stamp = $"{exception.LineNumber}-{exception.BytePositionInLine}";
        }

        // Report and back up a corrupted file only once rather than on every read.
        if (_reportedCorruptionStamp == stamp)
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        if (_failedBackupStamp == stamp && _lastBackupFailure is not null && now < _nextBackupRetryAtUtc)
        {
            return _lastBackupFailure;
        }

        var backup = $"{_filePath}.corrupt-{stamp}";

        try
        {
            try
            {
                await _fileStorage.CopyAsync(_filePath, backup, overwrite: false, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException copyAttemptException)
            {
                // A replica may already have preserved the same corrupted bytes, or a crash
                // may have left a truncated deterministic backup behind.
                string existingStamp;
                try
                {
                    await using var existingBackup = await _fileStorage.OpenReadAsync(backup, cancellationToken).ConfigureAwait(false);
                    existingStamp = Convert.ToHexString(await SHA256.HashDataAsync(existingBackup, cancellationToken).ConfigureAwait(false));
                }
                catch (FileNotFoundException)
                {
                    ExceptionDispatchInfo.Capture(copyAttemptException).Throw();
                    throw;
                }

                if (!string.Equals(existingStamp, stamp, StringComparison.Ordinal))
                {
                    await _fileStorage.CopyAsync(_filePath, backup, overwrite: true, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception copyException) when (copyException is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogError(
                exception,
                "Shared storage file '{FilePath}' contains corrupted JSON and could not be backed up to '{BackupPath}'. Starting with an empty state; writes are suspended until backup succeeds.",
                _filePath,
                backup);
            _logger.LogWarning(copyException, "Could not back up the corrupted file '{FilePath}'.", _filePath);
            _reportedCorruptionStamp = null;
            _failedBackupStamp = stamp;
            _lastBackupFailure = copyException;
            _nextBackupRetryAtUtc = now + FailedBackupRetryInterval;
            return copyException;
        }

        _logger.LogError(
            exception,
            "Shared storage file '{FilePath}' contains corrupted JSON. Starting with an empty state; a copy was preserved at '{BackupPath}'.",
            _filePath,
            backup);

        // Remember the file only after the backup attempt: a failed or cancelled copy must be retried by the next operation.
        _reportedCorruptionStamp = stamp;
        _failedBackupStamp = null;
        _lastBackupFailure = null;
        _nextBackupRetryAtUtc = default;
        return null;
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
        _reportedCorruptionStamp = null;
        _failedBackupStamp = null;
        _lastBackupFailure = null;
        _nextBackupRetryAtUtc = default;
    }
}
