using UAI.ZeroVP.Data.Entities;

namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Result of <see cref="ITodoRepository.UpdateAsync(TodoItem, int, CancellationToken)"/>: what happened,
/// and on success a copy of the task exactly as it was stored (including the new version), so the caller
/// never has to work out the stored state itself.
/// </summary>
/// <param name="Result">What happened.</param>
/// <param name="Item">The stored task when <paramref name="Result"/> is <see cref="TodoUpdateResult.Updated"/>; otherwise <c>null</c>.</param>
public readonly record struct TodoUpdateOutcome(TodoUpdateResult Result, TodoItem? Item)
{
    /// <summary>The task was stored; <paramref name="item"/> is a copy of the stored state.</summary>
    public static TodoUpdateOutcome Updated(TodoItem item) => new(TodoUpdateResult.Updated, item);

    /// <summary>No task with the given identifier exists.</summary>
    public static TodoUpdateOutcome NotFound { get; } = new(TodoUpdateResult.NotFound, null);

    /// <summary>The stored version differs from the expected one; nothing was changed.</summary>
    public static TodoUpdateOutcome VersionConflict { get; } = new(TodoUpdateResult.VersionConflict, null);

    /// <summary>The stored version reached <see cref="int.MaxValue"/> and cannot be incremented; nothing was changed.</summary>
    public static TodoUpdateOutcome VersionExhausted { get; } = new(TodoUpdateResult.VersionExhausted, null);
}
