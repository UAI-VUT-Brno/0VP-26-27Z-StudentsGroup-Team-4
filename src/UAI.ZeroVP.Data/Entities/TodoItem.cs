using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Data.Entities;

/// <summary>
/// Task entity as stored by the data layer. This is a plain C# object, not an ORM entity,
/// and is not intended for ORM proxying; it remains sealed by design.
/// Unlike <see cref="TodoItemDto"/>, it also includes internal fields such as <see cref="UpdatedAtUtc"/>,
/// which are never exposed outside the API.
/// </summary>
public sealed class TodoItem
{
    /// <summary>Unique task identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Short task title.</summary>
    public required string Title { get; set; }

    /// <summary>Optional detailed description.</summary>
    public string? Description { get; set; }

    /// <summary>Task priority.</summary>
    public TodoPriority Priority { get; set; } = TodoPriority.Normal;

    /// <summary>Whether the task is completed.</summary>
    public bool IsCompleted { get; set; }

    /// <summary>Creation timestamp (UTC).</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Completion timestamp (UTC), or <c>null</c> if the task is not completed.</summary>
    public DateTimeOffset? CompletedAtUtc { get; set; }

    /// <summary>
    /// Optional due date and time (UTC). <c>null</c> means the task has no due date.
    /// </summary>
    public DateTimeOffset? DueAtUtc { get; set; }

    /// <summary>Internal audit timestamp - last modification of the record. Not exposed in DTOs.</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>Identifier of the user who owns the task (plain string for now, without authentication).</summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Record version for optimistic concurrency
    /// (<c>skills/issue-to-pr/rules/architecture.md</c>, section 4.1). The repository sets it:
    /// a new task always starts at version 1 and every successful <c>UpdateAsync</c> increments it,
    /// whatever value the caller passes. Older records stored without this field are read from file
    /// as version 1 (the default value below).
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// Creates a deep copy of the entity. The repositories use it so callers cannot
    /// accidentally mutate stored state outside the repository (a database store achieves the same
    /// by mapping rows).
    /// </summary>
    public TodoItem Clone() => CopyWith(CreatedAtUtc, Version);

    /// <summary>Copies the entity with a different creation time and version (used by the repositories).</summary>
    internal TodoItem CopyWith(DateTimeOffset createdAtUtc, int version) => new()
    {
        Id = Id,
        Title = Title,
        Description = Description,
        Priority = Priority,
        IsCompleted = IsCompleted,
        CreatedAtUtc = createdAtUtc,
        CompletedAtUtc = CompletedAtUtc,
        DueAtUtc = DueAtUtc,
        UpdatedAtUtc = UpdatedAtUtc,
        UserId = UserId,
        Version = version
    };
}
