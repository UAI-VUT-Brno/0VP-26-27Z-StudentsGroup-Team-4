using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Task repository contract.
/// </summary>
public interface ITodoRepository
{
    /// <summary>Returns all tasks, optionally filtered by completion state and user.</summary>
    Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default);

    /// <summary>Returns open tasks whose due date is before the specified time, optionally filtered by user.</summary>
    Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default);

    /// <summary>Returns a task by its identifier, or <c>null</c> if it does not exist.</summary>
    Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Stores a new task and returns its resulting state including the assigned <c>Id</c>.</summary>
    Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default);

    /// <summary>Stores a batch of tasks as an atomic operation.</summary>
    Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default);

    /// <summary>
    /// Overwrites an existing task, but only if <paramref name="expectedVersion"/> matches
    /// the version currently stored in the repository (optimistic concurrency, <c>architecture.md</c> section 4.1).
    /// The caller sends the version it last read - it never chooses the new version, which is
    /// assigned by the repository after a successful write (<c>expectedVersion + 1</c>). The version
    /// check and write execute as one atomic step, so a concurrent change between read and write
    /// results in <see cref="TodoUpdateResult.VersionConflict"/> rather than a silent "last write
    /// wins" overwrite (see issue 0VP-T4-F13).
    /// </summary>
    /// <param name="item">
    /// Task in the desired final state. Its <see cref="TodoItem.Version"/> is ignored -
    /// the mapping layer does not copy it here; the new version is assigned exclusively by the repository.
    /// </param>
    /// <param name="expectedVersion">Version last read by the caller and unchanged since.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>
    /// <see cref="TodoUpdateResult.Updated"/> after a successful write (the stored record's version is then
    /// <c>expectedVersion + 1</c>), <see cref="TodoUpdateResult.NotFound"/> if no task with the given
    /// <see cref="TodoItem.Id"/> exists, or <see cref="TodoUpdateResult.VersionConflict"/> if the stored
    /// version differs from <paramref name="expectedVersion"/> (nothing was changed).
    /// </returns>
    Task<TodoUpdateResult> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Deletes a task. Returns <c>false</c> if the record does not exist.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Number of tasks in the repository.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>Loads tasks from the persistent JSON file.</summary>
    Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Saves tasks to the persistent JSON file.</summary>
    Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
