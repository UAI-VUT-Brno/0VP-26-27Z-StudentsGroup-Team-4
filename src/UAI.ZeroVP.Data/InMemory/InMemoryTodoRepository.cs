using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Data.InMemory;

/// <summary>
/// Úložiště úkolů v operační paměti procesu s volitelnou persistencí do JSON souboru.
/// </summary>
public sealed class InMemoryTodoRepository : ITodoRepository, IDisposable
{
    private readonly ConcurrentDictionary<Guid, TodoItem> _items = new();
    private readonly TimeProvider _timeProvider;
    private readonly IFileStorage _fileStorage;
    private readonly JsonPersistenceOptions _persistenceOptions;
    private readonly ILogger<InMemoryTodoRepository> _logger;

    // Nastaví se, když soubor při startu nešel přečíst, nebo je poškozený a nepodařilo se ho
    // zazálohovat: pak je soubor na disku jedinou kopií dat a SaveAsync ho nesmí přepsat
    // (data by šla obnovit jen ručně z něj).
    private volatile bool _saveSuspended;

    // Serializes SaveAsync: the early save on shutdown and the final one may overlap, and each save
    // must write a complete snapshot taken after the previous save finished.
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    private static JsonSerializerOptions JsonOptions => TodoJson.Options;

    /// <summary>
    /// Inicializuje instanci repozitáře.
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

        if (options?.SeedSampleData ?? true)
        {
            Seed();
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<TodoItem> result = _items.Values
            .Where(item => isCompleted is null || item.IsCompleted == isCompleted)
            .Where(item => userId is null || string.Equals(item.UserId, userId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Priority)
            .ThenBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.DueAtUtc)
            .Select(item => item.Clone())
            .ToList();

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<TodoItem> result = _items.Values
            .Where(item => !item.IsCompleted && item.DueAtUtc is { } dueAtUtc && dueAtUtc < asOfUtc)
            .Where(item => userId is null || string.Equals(item.UserId, userId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.DueAtUtc)
            .ThenByDescending(item => item.Priority)
            .Select(item => item.Clone())
            .ToList();

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(_items.TryGetValue(id, out var item) ? item.Clone() : null);
    }

    /// <inheritdoc />
    public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        var stored = item.Clone();
        if (!_items.TryAdd(stored.Id, stored))
        {
            throw new InvalidOperationException($"Úkol s identifikátorem {stored.Id} již existuje.");
        }

        return Task.FromResult(stored.Clone());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        cancellationToken.ThrowIfCancellationRequested();

        var toStore = items
            .Select(item => (item ?? throw new ArgumentException("The batch must not contain null items.", nameof(items))).Clone())
            .ToList();

        var added = new List<TodoItem>(toStore.Count);
        foreach (var item in toStore)
        {
            if (!_items.TryAdd(item.Id, item))
            {
                foreach (var addedItem in added)
                {
                    _items.TryRemove(new KeyValuePair<Guid, TodoItem>(addedItem.Id, addedItem));
                }

                throw new InvalidOperationException($"A task with id {item.Id} already exists.");
            }

            added.Add(item);
        }

        IReadOnlyList<TodoItem> result = toStore.Select(item => item.Clone()).ToList();

        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<TodoUpdateResult> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        while (true)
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

            // Compare-and-swap against the exact instance just read: if it still matches what is
            // stored, the version check above is still valid and the write lands atomically. If
            // another writer replaced it in between, TryUpdate fails and the loop re-checks the
            // version against the now-current value instead of silently overwriting it
            // ("last write wins", see issue 0VP-T4-F13).
            if (_items.TryUpdate(item.Id, replacement, existing))
            {
                return Task.FromResult(TodoUpdateResult.Updated);
            }
        }
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(_items.TryRemove(id, out _));
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(_items.Count);
    }

    /// <inheritdoc />
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!_persistenceOptions.Enabled)
        {
            return;
        }

        var path = _persistenceOptions.FilePath;

        if (!_fileStorage.FileExists(path))
        {
            // Ukázková data (SeedSampleData) už jsou v paměti z konstruktoru – hláška musí říct, kolik jich je.
            if (_items.IsEmpty)
            {
                _logger.LogInformation("Persistent task storage file '{FilePath}' was not found. Initializing with empty state.", path);
            }
            else
            {
                _logger.LogInformation(
                    "Persistent task storage file '{FilePath}' was not found. Starting with {Count} sample task(s); the file is created on shutdown.",
                    path,
                    _items.Count);
            }

            return;
        }

        try
        {
            var json = await _fileStorage.ReadAllTextAsync(path, cancellationToken);
            if (string.IsNullOrWhiteSpace(json))
            {
                _logger.LogWarning("Persistent task storage file '{FilePath}' is empty. Initializing with empty state.", path);
                _items.Clear();
                return;
            }

            var loadedTasks = JsonSerializer.Deserialize<List<TodoItem?>>(json, JsonOptions);
            _items.Clear();

            var skipped = 0;

            foreach (var task in loadedTasks ?? [])
            {
                // Prázdná položka (null) v poli se přeskočí, ostatní úkoly ze souboru zůstanou.
                if (task is null)
                {
                    skipped++;
                    continue;
                }

                _items[task.Id] = task;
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
        catch (JsonException ex)
        {
            // Bez zálohy by uložení při ukončení přepsalo jediný (možná opravitelný) soubor s daty.
            var backup = BackupCorruptedFile(path);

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

            _items.Clear();
        }
        catch (Exception ex)
        {
            // Soubor nejde přečíst (zamčený jiným procesem nebo antivirem, odepřený přístup),
            // ale na disku je nejspíš v pořádku. Uložení při ukončení by ho přepsalo prázdným
            // stavem, proto se ukládání zablokuje stejně jako u poškozeného souboru bez zálohy.
            _saveSuspended = true;
            _logger.LogError(
                ex,
                "Unexpected error occurred while loading persistent storage file '{FilePath}'. Starting empty; changes will not be saved, so the file stays untouched.",
                path);
            _items.Clear();
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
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

        await _saveGate.WaitAsync(cancellationToken);

        try
        {
            // The snapshot is taken inside the gate, so a later save always writes newer data.
            var taskList = _items.Values
                .OrderBy(i => i.CreatedAtUtc)
                .ToList();

            var json = JsonSerializer.Serialize(taskList, JsonOptions);
            await _fileStorage.WriteAllTextAsync(path, json, cancellationToken);

            _logger.LogInformation("Successfully saved {Count} task(s) to persistent storage '{FilePath}'.", taskList.Count, path);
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

    // Zkopíruje poškozený soubor vedle originálu (stejný tvar názvu jako sdílený režim:
    // <soubor>.corrupt-<UTC čas>). Vrátí cestu ke kopii, nebo null, když se kopie nepovedla.
    private string? BackupCorruptedFile(string path)
    {
        var backup = string.Create(
            CultureInfo.InvariantCulture,
            $"{path}.corrupt-{_timeProvider.GetUtcNow():yyyyMMddHHmmssfff}");

        try
        {
            _fileStorage.Copy(path, backup);
            return backup;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not back up the corrupted persistent storage file '{FilePath}' to '{BackupPath}'.", path, backup);
            return null;
        }
    }

    private void Seed()
    {
        foreach (var item in TodoSampleData.Create(_timeProvider.GetUtcNow()))
        {
            _items[item.Id] = item;
        }
    }
}
