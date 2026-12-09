using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Task repository contract.
/// </summary>
/// <remarks>
/// Every method returns copies, never the stored instances. Callers rely on this: the API reads a task,
/// changes the returned object and passes it to <see cref="UpdateAsync"/>, which must still compare the
/// version against the unchanged stored record. An implementation that returned stored instances would
/// let such a change bypass the version check.
/// </remarks>
public interface ITodoRepository
{
    /// <summary>
    /// Returns tasks matching <paramref name="query"/> (completion state and owner; see
    /// <see cref="TodoQuery"/>, <see cref="TodoQuery.All"/> for no filter). <see cref="TodoQuery.UserId"/>
    /// <c>null</c> means "every owner"; an empty string means "tasks without an owner".
    /// Returns copies; changing them does not change the stored tasks.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <c>null</c>.</exception>
    Task<IReadOnlyList<TodoItem>> GetAllAsync(TodoQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns open tasks whose due date is before <see cref="OverdueTodoQuery.AsOfUtc"/>, optionally
    /// filtered by owner (same meaning of <see cref="OverdueTodoQuery.UserId"/> as in <see cref="GetAllAsync"/>).
    /// Returns copies.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <c>null</c>.</exception>
    Task<IReadOnlyList<TodoItem>> GetOverdueAsync(OverdueTodoQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a copy of the task with the given identifier, or <c>null</c> if it does not exist.
    /// The caller may change the copy and pass it to <see cref="UpdateAsync"/>.
    /// </summary>
    Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a new task (with the identifier chosen by the caller) and returns a copy of the stored state.
    /// The repository always stores a new task at version 1.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The task has an empty identifier.</exception>
    /// <exception cref="TodoAlreadyExistsException">A task with the same identifier is already stored (the returned task faults).</exception>
    Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a batch of new tasks as one atomic operation: either all of them are stored (each at
    /// version 1), or none. An empty batch stores nothing and returns an empty list.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The batch contains a <c>null</c> item, an empty identifier or the same identifier twice.</exception>
    /// <exception cref="TodoAlreadyExistsException">A task with one of the identifiers is already stored (the returned task faults).</exception>
    Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default);

    /// <summary>
    /// Overwrites an existing task, but only if <paramref name="expectedVersion"/> matches
    /// the version currently stored in the repository (optimistic concurrency,
    /// <c>skills/issue-to-pr/rules/architecture.md</c>, section 4.1). The caller sends the version it
    /// last read - it never chooses the new version, which is assigned by the repository after a
    /// successful write (<c>expectedVersion + 1</c>). The version check and write execute as one atomic
    /// step, so a concurrent change between read and write results in
    /// <see cref="TodoUpdateResult.VersionConflict"/> rather than a silent "last write wins" overwrite
    /// (see issue 0VP-T4-F13). <see cref="TodoItem.CreatedAtUtc"/> of the stored record never changes.
    /// </summary>
    /// <param name="item">
    /// Task in the desired final state. Its <see cref="TodoItem.Version"/> and
    /// <see cref="TodoItem.CreatedAtUtc"/> are ignored.
    /// </param>
    /// <param name="expectedVersion">Version last read by the caller and unchanged since (at least 1).</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>
    /// <see cref="TodoUpdateResult.Updated"/> with a copy of the stored task, <see cref="TodoUpdateResult.NotFound"/>
    /// if no task with the given <see cref="TodoItem.Id"/> exists, <see cref="TodoUpdateResult.VersionConflict"/>
    /// if the stored version differs from <paramref name="expectedVersion"/>, or
    /// <see cref="TodoUpdateResult.VersionExhausted"/> if the stored version is <see cref="int.MaxValue"/> and
    /// cannot be incremented (in both cases nothing was changed).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedVersion"/> is lower than 1.</exception>
    Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Deletes a task. Returns <c>false</c> if the record does not exist.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Number of tasks in the repository.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Prepares the storage on startup (called once by the hosting layer before requests are served).
    /// Implementations that keep nothing outside memory do nothing.
    /// </summary>
    /// <exception cref="Persistence.TodoStorageCorruptedException">The storage file exists but its content cannot be used.</exception>
    Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Writes in-memory state to durable storage on shutdown. Implementations that persist every
    /// change immediately (or nothing at all) do nothing.
    /// </summary>
    Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
