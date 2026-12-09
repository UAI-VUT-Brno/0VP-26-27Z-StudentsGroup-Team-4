using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.Logging;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Process-local task repository that keeps all tasks in memory and, when
/// <see cref="JsonPersistenceOptions.Enabled"/> is set, loads them from a JSON file on startup
/// (<see cref="LoadAsync"/>) and writes a snapshot back on shutdown (<see cref="SaveAsync"/>).
/// Changes made between the two are kept only in memory, so a crash or a forced kill loses them;
/// use <see cref="SharedJsonFileTodoRepository"/> when every change must reach the disk immediately.
/// </summary>
/// <remarks>
/// <para>
/// Thread safety: every access to the tasks happens under one lock, so each operation is atomic.
/// Stored instances are never modified in place - an update replaces the instance - and callers only
/// ever get copies, so a copy can safely be made after the lock is released.
/// </para>
/// <para>
/// CRUD operations intentionally return already-completed, faulted, or canceled <see cref="Task"/>
/// instances directly (without wrapping synchronous dictionary work in <c>Task.Run</c>) to avoid
/// unnecessary thread-pool scheduling overhead. Invalid arguments are thrown synchronously.
/// </para>
/// </remarks>
public sealed class InMemoryTodoRepository : ITodoRepository, IDisposable
{
    private readonly Dictionary<Guid, TodoItem> _items = [];
    private readonly Lock _itemsLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly IFileStorage _fileStorage;
    private readonly JsonPersistenceOptions _persistenceOptions;
    private readonly ILogger<InMemoryTodoRepository> _logger;
    private readonly bool _seedSampleData;

    // Serializes LoadAsync and SaveAsync, so a save never writes a snapshot taken while a load is
    // replacing the tasks, and each save writes a snapshot taken after the previous one finished.
    private readonly SemaphoreSlim _persistenceGate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the repository. All parameters are optional so tests can create
    /// the repository directly; the application always passes them from dependency injection.
    /// </summary>
    /// <param name="options">Store options; <c>null</c> uses the defaults of <see cref="InMemoryTodoOptions"/>.</param>
    /// <param name="timeProvider">Clock for sample data; <c>null</c> uses <see cref="TimeProvider.System"/>.</param>
    /// <param name="fileStorage">File access; <c>null</c> uses the real disk (<see cref="PhysicalFileStorage"/>).</param>
    /// <param name="persistenceOptions">
    /// File persistence; <c>null</c> turns persistence off (unlike <c>new JsonPersistenceOptions()</c>,
    /// whose <see cref="JsonPersistenceOptions.Enabled"/> defaults to <c>true</c>).
    /// </param>
    /// <param name="logger">Logger; <c>null</c> logs nothing.</param>
    /// <remarks>
    /// With persistence off, sample data (if enabled) is added here. With persistence on, the data
    /// comes from <see cref="LoadAsync"/>, which adds sample data only when the file does not exist yet.
    /// </remarks>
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
        _seedSampleData = (options ?? new InMemoryTodoOptions()).SeedSampleData;

        // No other thread can see the instance yet, so the lock is not needed here.
        if (_seedSampleData && !_persistenceOptions.Enabled)
        {
            AddSampleDataLocked();
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetAllAsync(TodoQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.Values.QueryAll(query));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(OverdueTodoQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
        }

        lock (_itemsLock)
        {
            return Task.FromResult(_items.Values.QueryOverdue(query));
        }
    }

    /// <inheritdoc />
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
        var stored = TodoRepositoryRules.PrepareNew(item, nameof(item));

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TodoItem>(cancellationToken);
        }

        lock (_itemsLock)
        {
            if (!_items.TryAdd(stored.Id, stored))
            {
                return Task.FromException<TodoItem>(new TodoAlreadyExistsException(stored.Id));
            }
        }

        return Task.FromResult(stored.Clone());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default)
    {
        var toStore = TodoRepositoryRules.PrepareNewBatch(items, nameof(items));

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyList<TodoItem>>(cancellationToken);
        }

        lock (_itemsLock)
        {
            // The batch is atomic: check every identifier before adding any task.
            foreach (var item in toStore)
            {
                if (_items.ContainsKey(item.Id))
                {
                    return Task.FromException<IReadOnlyList<TodoItem>>(new TodoAlreadyExistsException(item.Id));
                }
            }

            foreach (var item in toStore)
            {
                _items.Add(item.Id, item);
            }
        }

        IReadOnlyList<TodoItem> result = toStore.ConvertAll(item => item.Clone());

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default)
    {
        TodoRepositoryRules.ValidateUpdate(item, expectedVersion);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TodoUpdateOutcome>(cancellationToken);
        }

        TodoItem replacement;
        lock (_itemsLock)
        {
            if (!_items.TryGetValue(item.Id, out var existing))
            {
                return Task.FromResult(TodoUpdateOutcome.NotFound);
            }

            if (existing.Version != expectedVersion)
            {
                return Task.FromResult(TodoUpdateOutcome.VersionConflict);
            }

            if (TodoRepositoryRules.IsVersionExhausted(existing))
            {
                return Task.FromResult(TodoUpdateOutcome.VersionExhausted);
            }

            replacement = TodoRepositoryRules.PrepareReplacement(existing, item);
            _items[item.Id] = replacement;
        }

        return Task.FromResult(TodoUpdateOutcome.Updated(replacement.Clone()));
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
            return Task.FromResult(_items.Remove(id));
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

    /// <summary>
    /// Replaces the tasks in memory with the content of the persistence file (does nothing when
    /// persistence is off):
    /// <list type="bullet">
    /// <item>file missing: sample data when <see cref="InMemoryTodoOptions.SeedSampleData"/> is on, otherwise no tasks,</item>
    /// <item>file empty or whitespace only: no tasks (logged as a warning),</item>
    /// <item><c>null</c> entries in the array: skipped (logged as a warning),</item>
    /// <item>
    /// content that is not a valid array of valid tasks: throws <see cref="TodoStorageCorruptedException"/>
    /// and leaves both the file and the tasks in memory unchanged. The hosting layer calls this method
    /// on startup, so the application does not start and the file is never overwritten.
    /// </item>
    /// </list>
    /// Other read errors (for example access denied) are not handled either and stop the startup.
    /// </summary>
    /// <exception cref="TodoStorageCorruptedException">The file exists but its content cannot be used.</exception>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_persistenceOptions.Enabled)
        {
            return;
        }

        var path = _persistenceOptions.FilePath;

        await _persistenceGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var content = await TodoFileReader.ReadAsync(_fileStorage, path, cancellationToken).ConfigureAwait(false);

            if (content is null)
            {
                ReplaceWithSampleDataOrNothing(path);
                return;
            }

            lock (_itemsLock)
            {
                _items.Clear();
                foreach (var item in content.Items)
                {
                    _items.Add(item.Id, item);
                }
            }

            if (content.IsBlank)
            {
                _logger.LogWarning(
                    PersistenceLogEvents.StorageFileEmpty,
                    "Persistent storage file '{FilePath}' is empty. Starting with no tasks.",
                    path);
                return;
            }

            if (content.SkippedNullEntries > 0)
            {
                _logger.LogWarning(
                    PersistenceLogEvents.StorageNullEntriesSkipped,
                    "Persistent storage file '{FilePath}' contains {SkippedCount} empty (null) entries; they were skipped.",
                    path,
                    content.SkippedNullEntries);
            }

            _logger.LogInformation(
                PersistenceLogEvents.StorageLoaded,
                "Loaded {Count} task(s) from persistent storage file '{FilePath}'.",
                content.Items.Count,
                path);
        }
        finally
        {
            _persistenceGate.Release();
        }
    }

    /// <summary>
    /// Writes all tasks to the persistence file, ordered by creation time and identifier (the same
    /// order as the shared mode), replacing the file atomically. Does nothing when persistence is off.
    /// A failure is not logged here; it propagates to the caller.
    /// </summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_persistenceOptions.Enabled)
        {
            return;
        }

        var path = _persistenceOptions.FilePath;

        await _persistenceGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // Stored instances are never modified in place, so the snapshot does not need copies.
            List<TodoItem> snapshot;
            lock (_itemsLock)
            {
                snapshot = _items.Values
                    .OrderBy(item => item.CreatedAtUtc)
                    .ThenBy(item => item.Id)
                    .ToList();
            }

            var json = JsonSerializer.Serialize(snapshot, TodoJson.Options);
            await _fileStorage.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation(
                PersistenceLogEvents.StorageSaved,
                "Saved {Count} task(s) to persistent storage file '{FilePath}'.",
                snapshot.Count,
                path);
        }
        finally
        {
            _persistenceGate.Release();
        }
    }

    /// <summary>
    /// Releases the <see cref="SemaphoreSlim"/> that serializes <see cref="LoadAsync"/> and <see cref="SaveAsync"/>.
    /// Call it only after both have completed; the dependency injection container does so on shutdown.
    /// </summary>
    public void Dispose() => _persistenceGate.Dispose();

    private void ReplaceWithSampleDataOrNothing(string path)
    {
        int count;
        lock (_itemsLock)
        {
            _items.Clear();
            if (_seedSampleData)
            {
                AddSampleDataLocked();
            }

            count = _items.Count;
        }

        if (count == 0)
        {
            _logger.LogInformation(
                PersistenceLogEvents.StorageFileMissing,
                "Persistent storage file '{FilePath}' was not found. Starting with no tasks; the file is created on shutdown.",
                path);
        }
        else
        {
            _logger.LogInformation(
                PersistenceLogEvents.StorageFileMissing,
                "Persistent storage file '{FilePath}' was not found. Starting with {Count} sample task(s); the file is created on shutdown.",
                path,
                count);
        }
    }

    // The "Locked" suffix means the caller must hold _itemsLock (or be the constructor).
    private void AddSampleDataLocked()
    {
        foreach (var item in TodoSampleData.Create(_timeProvider.GetUtcNow()))
        {
            _items[item.Id] = item;
        }
    }
}
