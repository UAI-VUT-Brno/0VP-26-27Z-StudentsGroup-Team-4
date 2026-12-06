using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Data.InMemory;

/// <summary>Sample tasks used to seed the repository on first startup.</summary>
internal static class TodoSampleData
{
    /// <summary>Creates sample tasks relative to the specified timestamp.</summary>
    internal static IReadOnlyList<TodoItem> Create(DateTimeOffset now) =>
    [
        Item("Prepare sample API", "Three projects: DTO, Data, and API.", TodoPriority.High, isCompleted: true, now.AddDays(-2), "anna"),
        Item("Write Dockerfile", "Build a multi-stage image with the SDK and runtime images.", TodoPriority.High, isCompleted: false, now.AddDays(-1), "anna"),
        Item("Try Docker Compose", "Run the API with two replicas.", TodoPriority.Normal, isCompleted: false, now.AddHours(-3), "petr"),
        Item("Remove unused images", "docker image prune", TodoPriority.Low, isCompleted: false, now.AddMinutes(-30), "petr")
    ];

    private static TodoItem Item(string title, string description, TodoPriority priority, bool isCompleted, DateTimeOffset createdAtUtc, string? userId) =>
        new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Description = description,
            Priority = priority,
            IsCompleted = isCompleted,
            CreatedAtUtc = createdAtUtc,
            CompletedAtUtc = isCompleted ? createdAtUtc.AddHours(1) : null,
            UpdatedAtUtc = createdAtUtc,
            UserId = userId
        };
}
