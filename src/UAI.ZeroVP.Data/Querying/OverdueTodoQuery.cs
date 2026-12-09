namespace UAI.ZeroVP.Data.Querying;

/// <summary>
/// Criteria for listing overdue tasks (<see cref="Abstractions.ITodoRepository"/>).
/// </summary>
/// <param name="AsOfUtc">Reference point in time; an open task is overdue when it is due strictly before it.</param>
/// <param name="UserId">Owner of the tasks (case-insensitive); <c>null</c> means tasks of all users, an empty string means tasks without an owner.</param>
public sealed record OverdueTodoQuery(DateTimeOffset AsOfUtc, string? UserId = null);
