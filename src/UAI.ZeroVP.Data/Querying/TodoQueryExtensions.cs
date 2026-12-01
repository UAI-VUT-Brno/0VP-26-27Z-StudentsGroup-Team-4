using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Querying;

/// <summary>
/// The single implementation of the filtering and ordering rules for task queries, shared by
/// <c>InMemoryTodoRepository</c> and <c>SharedJsonFileTodoRepository</c>.
/// </summary>
internal static class TodoQueryExtensions
{
    /// <summary>
    /// All tasks, optionally filtered by completion state and owner (case-insensitive), ordered by
    /// priority (high first), then creation time, then due date. Returns defensive copies.
    /// </summary>
    internal static IReadOnlyList<TodoItem> QueryAll(this IEnumerable<TodoItem> items, bool? isCompleted, string? userId) =>
        items
            .Where(item => isCompleted is null || item.IsCompleted == isCompleted)
            .WhereOwnedBy(userId)
            .OrderByDescending(item => item.Priority)
            .ThenBy(item => item.CreatedAtUtc)
            .ThenBy(item => item.DueAtUtc)
            .Select(item => item.Clone())
            .ToList();

    /// <summary>
    /// Open tasks whose due date is before <paramref name="asOfUtc"/>, optionally filtered by owner,
    /// ordered by due date, then priority (high first). Returns defensive copies.
    /// </summary>
    internal static IReadOnlyList<TodoItem> QueryOverdue(this IEnumerable<TodoItem> items, DateTimeOffset asOfUtc, string? userId) =>
        items
            .Where(item => !item.IsCompleted && item.DueAtUtc is { } dueAtUtc && dueAtUtc < asOfUtc)
            .WhereOwnedBy(userId)
            .OrderBy(item => item.DueAtUtc)
            .ThenByDescending(item => item.Priority)
            .Select(item => item.Clone())
            .ToList();

    private static IEnumerable<TodoItem> WhereOwnedBy(this IEnumerable<TodoItem> items, string? userId) =>
        userId is null
            ? items
            : items.Where(item => string.Equals(item.UserId, userId, StringComparison.OrdinalIgnoreCase));
}
