using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.Tests;

public class InMemoryTodoRepositoryTests
{
    private static InMemoryTodoRepository CreateEmptyRepository() =>
        new(new InMemoryTodoOptions { SeedSampleData = false });

    private static TodoItem CreateItem() => new()
    {
        Id = Guid.NewGuid(),
        Title = "Test",
        CreatedAtUtc = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task AddAsync_ThenGetById_ReturnsTheSameTask()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem();

        await repository.AddAsync(item);
        var loaded = await repository.GetByIdAsync(item.Id);

        Assert.NotNull(loaded);
        Assert.Equal("Test", loaded.Title);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        var repository = CreateEmptyRepository();

        var loaded = await repository.GetByIdAsync(Guid.NewGuid());

        Assert.Null(loaded);
    }

    [Fact]
    public async Task DeleteAsync_ExistingTask_ReturnsTrueAndRemovesIt()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem();
        await repository.AddAsync(item);

        var deleted = await repository.DeleteAsync(item.Id);

        Assert.True(deleted);
        Assert.Equal(0, await repository.CountAsync());
    }

    [Fact]
    public async Task DeleteAsync_UnknownId_ReturnsFalse()
    {
        var repository = CreateEmptyRepository();

        var deleted = await repository.DeleteAsync(Guid.NewGuid());

        Assert.False(deleted);
    }

    [Fact]
    public async Task ReadAndDeleteOperations_WhenPreCancelled_ReturnCanceledTasks()
    {
        var repository = CreateEmptyRepository();
        using var cancellationSource = new CancellationTokenSource();
        await cancellationSource.CancelAsync();

        var getAllTask = repository.GetAllAsync(TodoQuery.All, cancellationSource.Token);
        var getOverdueTask = repository.GetOverdueAsync(new OverdueTodoQuery(DateTimeOffset.UtcNow), cancellationSource.Token);
        var getByIdTask = repository.GetByIdAsync(Guid.NewGuid(), cancellationSource.Token);
        var deleteTask = repository.DeleteAsync(Guid.NewGuid(), cancellationSource.Token);
        var countTask = repository.CountAsync(cancellationSource.Token);

        Assert.True(getAllTask.IsCanceled);
        Assert.True(getOverdueTask.IsCanceled);
        Assert.True(getByIdTask.IsCanceled);
        Assert.True(deleteTask.IsCanceled);
        Assert.True(countTask.IsCanceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => getAllTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => getOverdueTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => getByIdTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deleteTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => countTask);
    }
}
