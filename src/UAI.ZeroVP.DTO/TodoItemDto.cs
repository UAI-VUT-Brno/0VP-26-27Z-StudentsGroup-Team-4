namespace UAI.ZeroVP.DTO;

/// <summary>
/// A task as returned by the API to the client.
/// Deliberately omits internal entity fields (such as <c>UpdatedAtUtc</c>) -
/// that is the main reason the DTO exists as a separate layer.
/// </summary>
public sealed record TodoItemDto
{
    /// <summary>Unique task identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Short task title.</summary>
    public required string Title { get; init; }

    /// <summary>Optional detailed description.</summary>
    public string? Description { get; init; }

    /// <summary>Task priority.</summary>
    public TodoPriority Priority { get; init; }

    /// <summary>Whether the task is completed.</summary>
    public bool IsCompleted { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Completion timestamp (UTC), or <c>null</c> if the task is not completed.</summary>
    public DateTimeOffset? CompletedAtUtc { get; init; }

    /// <summary>Identifier of the user who owns the task, or <c>null</c>.</summary>
    public string? UserId { get; init; }

    /// <summary>Due date and time (UTC), or <c>null</c> if the task has no due date.</summary>
    public DateTimeOffset? DueAtUtc { get; init; }

    /// <summary>
    /// Record version for optimistic concurrency. Echo this value back on <c>PUT</c>
    /// (see <see cref="UpdateTodoItemRequest.Version"/>); if someone else changed the task in
    /// the meantime, the API returns <c>409 Conflict</c> instead of silently overwriting it.
    /// </summary>
    public required int Version { get; init; }
}
