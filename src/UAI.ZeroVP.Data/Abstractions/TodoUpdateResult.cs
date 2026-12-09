namespace UAI.ZeroVP.Data.Abstractions;

/// <summary>
/// Outcome of an optimistic-concurrency update (<see cref="ITodoRepository.UpdateAsync(UAI.ZeroVP.Data.Entities.TodoItem, int, System.Threading.CancellationToken)"/>).
/// Unlike a bare <c>bool</c>, it distinguishes why a write did not happen - a missing record
/// versus a version conflict - so the caller (API layer) can map them to different status codes
/// (404 vs. 409).
/// </summary>
public enum TodoUpdateResult
{
    /// <summary>The task was updated and its version incremented by one.</summary>
    Updated,

    /// <summary>No task with the given identifier exists.</summary>
    NotFound,

    /// <summary>The stored version differs from the expected one; nothing was changed.</summary>
    VersionConflict,

    /// <summary>The stored version reached <see cref="int.MaxValue"/> and cannot be incremented; nothing was changed.</summary>
    VersionExhausted
}
