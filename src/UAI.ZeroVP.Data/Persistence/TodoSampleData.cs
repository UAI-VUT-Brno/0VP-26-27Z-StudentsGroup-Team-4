using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Sample tasks used to seed the repository on first startup. One open task is already overdue and
/// another one is due soon, so <c>GET /api/todos/overdue</c> has something to show on a fresh instance.
/// </summary>
internal static class TodoSampleData
{
    /// <summary>Creates sample tasks relative to the specified timestamp.</summary>
    internal static IReadOnlyList<TodoItem> Create(DateTimeOffset now) =>
    [
        Item("Prepare sample API", "Three projects: DTO, Data, and API.", TodoPriority.High, isCompleted: true, now.AddDays(-2), dueAtUtc: null, "anna"),
        Item("Write Dockerfile", "Build a multi-stage image with the SDK and runtime images.", TodoPriority.High, isCompleted: false, now.AddDays(-1), dueAtUtc: now.AddHours(-2), "anna"),
        Item("Try Docker Compose", "Run the API with two replicas.", TodoPriority.Normal, isCompleted: false, now.AddHours(-3), dueAtUtc: now.AddDays(2), "petr"),
        Item("Remove unused images", "docker image prune", TodoPriority.Low, isCompleted: false, now.AddMinutes(-30), dueAtUtc: null, "petr")
    ];

    private static TodoItem Item(
        string title,
        string description,
        TodoPriority priority,
        bool isCompleted,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? dueAtUtc,
        string? userId)
    {
        DateTimeOffset? completedAtUtc = isCompleted ? createdAtUtc.AddHours(1) : null;

        return new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Description = description,
            Priority = priority,
            IsCompleted = isCompleted,
            CreatedAtUtc = createdAtUtc,
            CompletedAtUtc = completedAtUtc,
            DueAtUtc = dueAtUtc,
            UpdatedAtUtc = completedAtUtc ?? createdAtUtc,
            UserId = userId
        };
    }
}
