namespace UAI.ZeroVP.Data.Querying;

/// <summary>
/// Completion-state criterion of a task query. It replaces a nullable <c>bool</c>, whose
/// <c>null</c> meant "do not filter" - a meaning that was invisible at the call site.
/// </summary>
public enum TodoCompletionStatus
{
    /// <summary>Completed and open tasks alike (no filtering by completion state).</summary>
    All,

    /// <summary>Only completed tasks.</summary>
    Completed,

    /// <summary>Only open (not completed) tasks.</summary>
    Incomplete,
}
