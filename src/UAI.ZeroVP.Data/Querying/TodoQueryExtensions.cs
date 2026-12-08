using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Querying;

/// <summary>
/// The single implementation of the filtering and ordering rules for task queries, shared by
/// <c>InMemoryTodoRepository</c> and <c>SharedJsonFileTodoRepository</c>.
/// </summary>
internal static class TodoQueryExtensions
{
    /// <summary>
    /// All tasks, optionally filtered by completion state and owner (see <see cref="WhereOwnedBy"/>),
    /// ordered by priority (high first), then creation time, then due date, then identifier
    /// (a stable final key for tasks created together). Returns defensive copies.
    /// </summary>
    internal static IReadOnlyList<TodoItem> QueryAll(this IEnumerable<TodoItem> items, bool? isCompleted, string? userId) =>
        items
            .Where(item => isCompleted is null || item.IsCompleted == isCompleted)
            .WhereOwnedBy(userId)
            .OrderByDescending(item => item.Priority)
            .ThenBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.DueAtUtc)
            .ThenBy(item => item.Id)
            .Select(item => item.Clone())
            .ToList();

    /// <summary>
    /// Open tasks whose due date is before <paramref name="asOfUtc"/>, optionally filtered by owner,
    /// ordered by due date, then priority (high first), then creation time, then identifier.
    /// Returns defensive copies.
    /// </summary>
    internal static IReadOnlyList<TodoItem> QueryOverdue(this IEnumerable<TodoItem> items, DateTimeOffset asOfUtc, string? userId) =>
        items
            .Where(item => !item.IsCompleted && item.DueAtUtc is { } dueAtUtc && dueAtUtc < asOfUtc)
            .WhereOwnedBy(userId)
            .OrderBy(item => item.DueAtUtc)
            .ThenByDescending(item => item.Priority)
            .ThenBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.Id)
            .Select(item => item.Clone())
            .ToList();

    /// <summary>
    /// Owner filter: <c>null</c> = every owner, empty string = tasks without an owner
    /// (stored with <see cref="TodoItem.UserId"/> <c>null</c>), anything else = that owner (case-insensitive).
    /// </summary>
    private static IEnumerable<TodoItem> WhereOwnedBy(this IEnumerable<TodoItem> items, string? userId) =>
        userId switch
        {
            null => items,
            "" => items.Where(item => string.IsNullOrEmpty(item.UserId)),
            _ => items.Where(item => string.Equals(item.UserId, userId, StringComparison.OrdinalIgnoreCase))
        };
}
