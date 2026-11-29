using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>
/// Statistics of the shared JSON file storage: counts are computed from the file, so a task
/// written through one repository instance is counted by another one.
/// </summary>
public sealed class SharedJsonFileTodoRepositoryStatisticsTests : IDisposable
{
    private readonly TempDir _temp = new();

    private string FilePath => Path.Combine(_temp.FullPath, "data", "todos.json");

    public void Dispose() => _temp.Dispose();

    private SharedJsonFileTodoRepository Create() =>
        new(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = FilePath
            },
            new InMemoryTodoOptions { SeedSampleData = false },
            TimeProvider.System);

    private static TodoItem NewItem(string title, string? userId = null, bool isCompleted = false) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        CreatedAtUtc = DateTimeOffset.UtcNow,
        UserId = userId,
        IsCompleted = isCompleted
    };

    [Fact]
    public async Task GetStatisticsAsync_MissingFile_ReturnsZeros()
    {
        using var repository = Create();

        var statistics = await repository.GetStatisticsAsync();

        Assert.Equal(0, statistics.Total);
        Assert.Equal(0, statistics.Completed);
        Assert.Equal(0, statistics.Open);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task GetStatisticsAsync_WithoutUserId_CountsAllTasks()
    {
        using var repository = Create();
        await repository.AddAsync(NewItem("Anna done", userId: "anna", isCompleted: true));
        await repository.AddAsync(NewItem("Anna open", userId: "anna"));
        await repository.AddAsync(NewItem("Petr done", userId: "petr", isCompleted: true));
        await repository.AddAsync(NewItem("Nobody open"));

        var statistics = await repository.GetStatisticsAsync();

        Assert.Equal(4, statistics.Total);
        Assert.Equal(2, statistics.Completed);
        Assert.Equal(2, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_WithUserId_CountsOnlyThatUsersTasks()
    {
        using var repository = Create();
        await repository.AddAsync(NewItem("Anna done", userId: "anna", isCompleted: true));
        await repository.AddAsync(NewItem("Anna open 1", userId: "anna"));
        await repository.AddAsync(NewItem("Anna open 2", userId: "anna"));
        await repository.AddAsync(NewItem("Petr done", userId: "petr", isCompleted: true));
        await repository.AddAsync(NewItem("Nobody open"));

        var statistics = await repository.GetStatisticsAsync(userId: "anna");

        Assert.Equal(3, statistics.Total);
        Assert.Equal(1, statistics.Completed);
        Assert.Equal(2, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_UserIdFilterIgnoresCase()
    {
        using var repository = Create();
        await repository.AddAsync(NewItem("A", userId: "Anna@Example.com", isCompleted: true));

        var statistics = await repository.GetStatisticsAsync(userId: "anna@example.com");

        Assert.Equal(1, statistics.Total);
        Assert.Equal(1, statistics.Completed);
        Assert.Equal(0, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_UnknownUserId_ReturnsZeros()
    {
        using var repository = Create();
        await repository.AddAsync(NewItem("A", userId: "anna"));

        var statistics = await repository.GetStatisticsAsync(userId: "nobody");

        Assert.Equal(0, statistics.Total);
        Assert.Equal(0, statistics.Completed);
        Assert.Equal(0, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_CountsTasksWrittenThroughAnotherRepository()
    {
        using var writer = Create();
        using var reader = Create();
        await writer.AddAsync(NewItem("Done", isCompleted: true));
        await writer.AddAsync(NewItem("Open"));

        var statistics = await reader.GetStatisticsAsync();

        Assert.Equal(2, statistics.Total);
        Assert.Equal(1, statistics.Completed);
        Assert.Equal(1, statistics.Open);
    }
}
