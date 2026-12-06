using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Data.Querying;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Process-local in-memory task repository with optional JSON file persistence.
/// </summary>
/// <remarks>
/// In-memory CRUD operations intentionally return already-completed, faulted, or canceled <see cref="Task"/>
/// instances directly (without wrapping synchronous dictionary work in <c>Task.Run</c>) to avoid
/// unnecessary thread-pool scheduling overhead.
/// </remarks>
public sealed class InMemoryTodoRepository : ITodoRepository, IDisposable
{
    private readonly ConcurrentDictionary<Guid, TodoItem> _items = new();
    private readonly object _itemsLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly IFileStorage _fileStorage;
    private readonly JsonPersistenceOptions _persistenceOptions;
    private readonly ILogger<InMemoryTodoRepository> _logger;
    private readonly bool _seedSampleData;

    // Set when the file could not be read on startup, or is corrupted and could not be backed up:
    // the file on disk is then the only copy of the data and SaveAsync must not overwrite it
    // (recovery is only possible manually from that file).
    private volatile bool _saveSuspended;

    // Serializes SaveAsync: the early save on shutdown and the final one may overlap, and each save
    // must write a complete snapshot taken after the previous save finished.
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    private static JsonSerializerOptions JsonOptions => TodoJson.Options;

    /// <summary>
    /// Initializes a new instance of the repository.
    /// </summary>
    public InMemoryTodoRepository(
        InMemoryTodoOptions? options = null,
        TimeProvider? timeProvider = null,
        IFileStorage? fileStorage = null,
        JsonPersistenceOptions? persistenceOptions = null,
        ILogger<InMemoryTodoRepository>? logger = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fileStorage = fileStorage ?? new PhysicalFileStorage();
        _persistenceOptions = persistenceOptions ?? new JsonPersistenceOptions { Enabled = false };
        _logger = logger ?? NullLogger<InMemoryTodoRepository>.Instance;
        _seedSampleData = options?.SeedSampleData ?? true;

        if (_seedSampleData && !_persistenceOptions.Enabled)
        {
            Seed();
        }
    }

    /// <inheritdoc />
    /// <remarks>This in-memory query returns an already-completed task by design.</remarks>
    public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.Values.QueryAll(isCompleted, userId));
        }
    }

    /// <inheritdoc />
    /// <remarks>This in-memory query returns an already-completed task by design.</remarks>
    public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.Values.QueryOverdue(asOfUtc, userId));
        }
    }

    /// <inheritdoc />
    /// <remarks>This in-memory lookup returns an already-completed task by design.</remarks>
    public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TodoItem?>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.TryGetValue(id, out var item) ? item.Clone() : null);
        }
    }

    /// <inheritdoc />
    public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return Task.FromException<TodoItem>(new ArgumentNullException(nameof(item)));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TodoItem>(cancellationToken);
        }

        var stored = item.Clone();
        lock (_itemsLock)
        {
            if (!_items.TryAdd(stored.Id, stored))
            {
                return Task.FromException<TodoItem>(
                    new TodoAlreadyExistsException(stored.Id));
            }
        }

        return Task.FromResult(stored.Clone());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default)
    {
        if (items is null)
        {
            return Task.FromException<IReadOnlyList<TodoItem>>(new ArgumentNullException(nameof(items)));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
        }

        List<TodoItem> toStore;
        try
        {
            toStore = [];
            foreach (var item in items)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
                }

                if (item is null)
                {
                    return Task.FromException<IReadOnlyList<TodoItem>>(
                        new ArgumentException("The batch must not contain null items.", nameof(items)));
                }

                toStore.Add(item.Clone());
            }
        }
        catch (OperationCanceledException exception)
        {
            var token = exception.CancellationToken.IsCancellationRequested
                ? exception.CancellationToken
                : cancellationToken.IsCancellationRequested
                    ? cancellationToken
                    : new CancellationToken(canceled: true);
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(token);
        }
        catch (Exception exception)
        {
            return Task.FromException<IReadOnlyList<TodoItem>>(exception);
        }

        lock (_itemsLock)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
            }

            var seenIds = new HashSet<Guid>();
            foreach (var item in toStore)
            {
                if (_items.ContainsKey(item.Id) || !seenIds.Add(item.Id))
                {
                    return Task.FromException<IReadOnlyList<TodoItem>>(
                        new TodoAlreadyExistsException(item.Id));
                }
            }

            foreach (var item in toStore)
            {
                _items.TryAdd(item.Id, item);
            }
        }

        IReadOnlyList<TodoItem> result = toStore.Select(item => item.Clone()).ToList();

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<TodoUpdateResult> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return Task.FromException<TodoUpdateResult>(new ArgumentNullException(nameof(item)));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TodoUpdateResult>(cancellationToken);
        }

        lock (_itemsLock)
        {
            if (!_items.TryGetValue(item.Id, out var existing))
            {
                return Task.FromResult(TodoUpdateResult.NotFound);
            }

            if (existing.Version != expectedVersion)
            {
                return Task.FromResult(TodoUpdateResult.VersionConflict);
            }

            var replacement = item.Clone();
            replacement.Version = expectedVersion + 1;
            _items[item.Id] = replacement;

            return Task.FromResult(TodoUpdateResult.Updated);
        }
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<bool>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.TryRemove(id, out _));
        }
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<int>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.Count);
        }
    }

    /// <inheritdoc />
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_persistenceOptions.Enabled)
        {
            return;
        }

        var path = _persistenceOptions.FilePath;

        try
        {
            var json = await _fileStorage.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                _logger.LogWarning("Persistent task storage file '{FilePath}' is empty. Initializing with empty state.", path);
                lock (_itemsLock)
                {
                    _items.Clear();
                }

                return;
            }

            var loadedTasks = JsonSerializer.Deserialize<List<TodoItem?>>(json, JsonOptions);
            var skipped = 0;
            lock (_itemsLock)
            {
                _items.Clear();

                foreach (var task in loadedTasks ?? [])
                {
                    // Skip null entries in the JSON array while keeping all valid tasks.
                    if (task is null)
                    {
                        skipped++;
                        continue;
                    }

                    _items[task.Id] = task;
                }
            }

            if (skipped > 0)
            {
                _logger.LogWarning(
                    "Persistent storage file '{FilePath}' contains {SkippedCount} empty (null) entries; they were skipped.",
                    path,
                    skipped);
            }

            _logger.LogInformation("Successfully initialized {Count} task(s) from persistent storage '{FilePath}'.", _items.Count, path);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (FileNotFoundException)
        {
            LogMissingPersistenceFile(path);
            return;
        }
        catch (DirectoryNotFoundException)
        {
            LogMissingPersistenceFile(path);
            return;
        }
        catch (JsonException ex)
        {
            // Without a backup, saving on shutdown would overwrite the only (potentially recoverable) data file.
            var backup = await BackupCorruptedFileAsync(path, cancellationToken).ConfigureAwait(false);

            if (backup is not null)
            {
                _logger.LogError(
                    ex,
                    "Persistent storage file '{FilePath}' contains corrupted JSON. A copy was saved to '{BackupPath}'. Starting with an empty state.",
                    path,
                    backup);
            }
            else
            {
                _saveSuspended = true;
                _logger.LogError(
                    ex,
                    "Persistent storage file '{FilePath}' contains corrupted JSON and could not be backed up. Starting with an empty state; changes will not be saved, so the file stays untouched for manual recovery.",
                    path);
            }

            lock (_itemsLock)
            {
                _items.Clear();
            }
        }
        catch (Exception ex)
        {
            // The file cannot be read (locked by another process or antivirus, or access denied),
            // but on disk it is likely intact. Saving on shutdown would overwrite it with an empty
            // state, so saving is suspended just like for an unbacked-up corrupted file.
            _saveSuspended = true;
            _logger.LogError(
                ex,
                "Unexpected error occurred while loading persistent storage file '{FilePath}'. Starting empty; changes will not be saved, so the file stays untouched.",
                path);
            lock (_itemsLock)
            {
                _items.Clear();
            }
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_persistenceOptions.Enabled)
        {
            return;
        }

        var path = _persistenceOptions.FilePath;

        if (_saveSuspended)
        {
            _logger.LogError(
                "Tasks were not saved: persistent storage file '{FilePath}' could not be loaded safely at startup (unreadable, or corrupted without a backup), so it is kept unchanged for manual recovery.",
                path);
            return;
        }

        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // The snapshot is taken inside the gate, so a later save always writes newer data.
            List<TodoItem> taskList;
            lock (_itemsLock)
            {
                taskList = _items.Values
                    .OrderBy(i => i.CreatedAtUtc)
                    .Select(item => item.Clone())
                    .ToList();
            }

            var json = JsonSerializer.Serialize(taskList, JsonOptions);
            await _fileStorage.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Successfully saved {Count} task(s) to persistent storage '{FilePath}'.", taskList.Count, path);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save tasks to persistent storage file '{FilePath}'.", path);
            throw;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    /// <summary>Releases the <see cref="SemaphoreSlim"/> that serializes <see cref="SaveAsync"/>.</summary>
    public void Dispose() => _saveGate.Dispose();

    // Copies the corrupted file next to the original (using the same naming pattern as shared mode:
    // <file>.corrupt-<UTC timestamp>). Returns the backup path, or null if copying failed.
    private async Task<string?> BackupCorruptedFileAsync(string path, CancellationToken cancellationToken)
    {
        var backup = string.Create(
            CultureInfo.InvariantCulture,
            $"{path}.corrupt-{_timeProvider.GetUtcNow():yyyyMMddHHmmssfff}");

        try
        {
            await _fileStorage.CopyAsync(path, backup, overwrite: false, cancellationToken).ConfigureAwait(false);
            return backup;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not back up the corrupted persistent storage file '{FilePath}' to '{BackupPath}'.", path, backup);
            return null;
        }
    }

    private void LogMissingPersistenceFile(string path)
    {
        int itemCount;
        var seeded = false;
        lock (_itemsLock)
        {
            if (_items.IsEmpty && _seedSampleData && _persistenceOptions.Enabled)
            {
                SeedLocked();
                seeded = true;
            }

            itemCount = _items.Count;
        }

        if (itemCount == 0)
        {
            _logger.LogInformation("Persistent task storage file '{FilePath}' was not found. Initializing with empty state.", path);
        }
        else if (seeded)
        {
            _logger.LogInformation(
                "Persistent task storage file '{FilePath}' was not found. Starting with {Count} sample task(s); the file is created on shutdown.",
                path,
                itemCount);
        }
        else
        {
            _logger.LogInformation(
                "Persistent task storage file '{FilePath}' was not found. Keeping {Count} existing task(s) in memory.",
                path,
                itemCount);
        }
    }

    private void Seed()
    {
        lock (_itemsLock)
        {
            if (_items.IsEmpty)
            {
                SeedLocked();
            }
        }
    }

    private void SeedLocked()
    {
        foreach (var item in TodoSampleData.Create(_timeProvider.GetUtcNow()))
        {
            _items[item.Id] = item;
        }
    }
}
