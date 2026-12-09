using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Rules that every <see cref="ITodoRepository"/> enforces when it stores a task, so both
/// implementations behave the same and the caller cannot break the version or identity invariants.
/// </summary>
internal static class TodoRepositoryRules
{
    /// <summary>Returns the copy to store for a new task: always version 1.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The task has an empty identifier.</exception>
    internal static TodoItem PrepareNew(TodoItem item, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(item, parameterName);

        if (item.Id == Guid.Empty)
        {
            throw new ArgumentException("A task must have a non-empty id.", parameterName);
        }

        return item.CopyWith(item.CreatedAtUtc, version: 1);
    }

    /// <summary>
    /// Returns the copies to store for a new batch. The batch is materialized before the repository
    /// takes any lock, and an identifier repeated inside the batch is a caller error, not a conflict
    /// with stored data.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The batch contains a <c>null</c> item, an empty identifier or a repeated identifier.</exception>
    internal static List<TodoItem> PrepareNewBatch(IEnumerable<TodoItem> items, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(items, parameterName);

        var prepared = new List<TodoItem>();
        var ids = new HashSet<Guid>();

        foreach (var item in items)
        {
            if (item is null)
            {
                throw new ArgumentException("The batch must not contain null items.", parameterName);
            }

            var stored = PrepareNew(item, parameterName);
            if (!ids.Add(stored.Id))
            {
                throw new ArgumentException($"The batch contains task id {stored.Id} more than once.", parameterName);
            }

            prepared.Add(stored);
        }

        return prepared;
    }

    /// <summary>Validates the arguments of <see cref="ITodoRepository.UpdateAsync"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedVersion"/> is lower than 1.</exception>
    internal static void ValidateUpdate(TodoItem item, int expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedVersion, 1);
    }

    /// <summary>
    /// Whether the stored version can no longer be incremented. Checked before
    /// <see cref="PrepareReplacement"/>, which would otherwise overflow to a negative version that the
    /// storage file reader rejects as corrupted.
    /// </summary>
    internal static bool IsVersionExhausted(TodoItem existing) => existing.Version == int.MaxValue;

    /// <summary>
    /// Returns the copy that replaces <paramref name="existing"/>: the caller's fields, but the creation
    /// time of the stored record (it never changes) and the next version.
    /// </summary>
    internal static TodoItem PrepareReplacement(TodoItem existing, TodoItem item) =>
        item.CopyWith(existing.CreatedAtUtc, existing.Version + 1);
}
