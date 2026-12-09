namespace UAI.ZeroVP.Data.Querying;

/// <summary>
/// Criteria for listing tasks (<see cref="Abstractions.ITodoRepository"/>). Every criterion is optional and
/// its default value means "do not filter by it". A new criterion is added here as another property,
/// without changing the repository interface or its implementations.
/// </summary>
/// <param name="Status">Completion-state criterion.</param>
/// <param name="UserId">Owner of the tasks (case-insensitive); <c>null</c> means tasks of all users, an empty string means tasks without an owner.</param>
public sealed record TodoQuery(TodoCompletionStatus Status = TodoCompletionStatus.All, string? UserId = null)
{
    /// <summary>Query without any criterion: every task of every user.</summary>
    public static TodoQuery All { get; } = new();
}
