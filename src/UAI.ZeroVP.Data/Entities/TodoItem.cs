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
    /// Record version for optimistic concurrency (<c>architecture.md</c> section 4.1). A new task
    /// starts at version 1; incrementing it is the sole responsibility of the repository on a
    /// successful <c>UpdateAsync</c>, never the mapping layer or caller. Older records stored without
    /// this field are read from file as version 1 (the default value below).
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// Creates a deep copy of the entity. The in-memory repository uses it so callers cannot
    /// accidentally mutate stored state outside the repository (a database store achieves the same
    /// by mapping rows).
    /// </summary>
    public TodoItem Clone() => new()
    {
        Id = Id,
        Title = Title,
        Description = Description,
        Priority = Priority,
        IsCompleted = IsCompleted,
        CreatedAtUtc = CreatedAtUtc,
        CompletedAtUtc = CompletedAtUtc,
        DueAtUtc = DueAtUtc,
        UpdatedAtUtc = UpdatedAtUtc,
        UserId = UserId,
        Version = Version
    };
}
