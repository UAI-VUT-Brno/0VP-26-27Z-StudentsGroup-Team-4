using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;

namespace UAI.ZeroVP.Tests;

public class InMemoryTodoRepositoryStatisticsTests
{
    private static readonly DateTimeOffset Created = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    private static InMemoryTodoRepository CreateEmptyRepository() =>
        new(new InMemoryTodoOptions { SeedSampleData = false });

    private static TodoItem CreateItem(string title, string? userId = null, bool isCompleted = false) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        CreatedAtUtc = Created,
        IsCompleted = isCompleted,
        UserId = userId
    };

    [Fact]
    public async Task GetStatisticsAsync_EmptyRepository_ReturnsZeros()
    {
        var repository = CreateEmptyRepository();

        var statistics = await repository.GetStatisticsAsync();

        Assert.Equal(0, statistics.Total);
        Assert.Equal(0, statistics.Completed);
        Assert.Equal(0, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_WithoutUserId_CountsAllTasks()
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem("Anna done", userId: "anna", isCompleted: true));
        await repository.AddAsync(CreateItem("Anna open", userId: "anna"));
        await repository.AddAsync(CreateItem("Petr done", userId: "petr", isCompleted: true));
        await repository.AddAsync(CreateItem("Nobody open"));

        var statistics = await repository.GetStatisticsAsync();

        Assert.Equal(4, statistics.Total);
        Assert.Equal(2, statistics.Completed);
        Assert.Equal(2, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_WithUserId_CountsOnlyThatUsersTasks()
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem("Anna done", userId: "anna", isCompleted: true));
        await repository.AddAsync(CreateItem("Anna open 1", userId: "anna"));
        await repository.AddAsync(CreateItem("Anna open 2", userId: "anna"));
        await repository.AddAsync(CreateItem("Petr done", userId: "petr", isCompleted: true));
        await repository.AddAsync(CreateItem("Nobody open"));

        var statistics = await repository.GetStatisticsAsync(userId: "anna");

        Assert.Equal(3, statistics.Total);
        Assert.Equal(1, statistics.Completed);
        Assert.Equal(2, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_UserIdFilterIgnoresCase()
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem("A", userId: "Anna@Example.com", isCompleted: true));

        var statistics = await repository.GetStatisticsAsync(userId: "anna@example.com");

        Assert.Equal(1, statistics.Total);
        Assert.Equal(1, statistics.Completed);
        Assert.Equal(0, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_UnknownUserId_ReturnsZeros()
    {
        var repository = CreateEmptyRepository();
        await repository.AddAsync(CreateItem("A", userId: "anna"));

        var statistics = await repository.GetStatisticsAsync(userId: "nobody");

        Assert.Equal(0, statistics.Total);
        Assert.Equal(0, statistics.Completed);
        Assert.Equal(0, statistics.Open);
    }

    [Fact]
    public async Task GetStatisticsAsync_ReflectsCompletionChange()
    {
        var repository = CreateEmptyRepository();
        var item = await repository.AddAsync(CreateItem("A"));

        item.IsCompleted = true;
        await repository.UpdateAsync(item);
        var statistics = await repository.GetStatisticsAsync();

        Assert.Equal(1, statistics.Total);
        Assert.Equal(1, statistics.Completed);
        Assert.Equal(0, statistics.Open);
    }
}
