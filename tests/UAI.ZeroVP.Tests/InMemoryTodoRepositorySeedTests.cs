using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.Tests;

public class InMemoryTodoRepositorySeedTests
{
    [Fact]
    public async Task Constructor_DefaultOptions_SeedsFourSampleTasks()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions());

        Assert.Equal(4, await repository.CountAsync());
    }

    [Fact]
    public async Task Constructor_SeedDisabled_StartsEmpty()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = false });

        Assert.Equal(0, await repository.CountAsync());
        Assert.Empty(await repository.GetAllAsync(TodoQuery.All));
    }

    [Fact]
    public async Task Seed_ContainsExactlyOneCompletedTask()
    {
        var repository = new InMemoryTodoRepository(new InMemoryTodoOptions());

        var completed = await repository.GetAllAsync(new TodoQuery(TodoCompletionStatus.Completed));

        var item = Assert.Single(completed);
        Assert.NotNull(item.CompletedAtUtc);
    }
}
