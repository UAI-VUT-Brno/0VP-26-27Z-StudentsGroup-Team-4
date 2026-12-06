using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using System.Linq;

namespace UAI.ZeroVP.Tests;

public class InMemoryTodoRepositoryWriteTests
{
    private static InMemoryTodoRepository CreateEmptyRepository() =>
        new(new InMemoryTodoOptions { SeedSampleData = false });

    private static TodoItem CreateItem(string title = "Before") => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        CreatedAtUtc = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task UpdateAsync_ExistingTaskWithMatchingVersion_SucceedsStoresChangeAndIncrementsVersion()
    {
        var repository = CreateEmptyRepository();
        var item = await repository.AddAsync(CreateItem());
        var changed = item.Clone();
        changed.Title = "After";

        var result = await repository.UpdateAsync(changed, item.Version);

        Assert.Equal(TodoUpdateResult.Updated, result);
        var stored = await repository.GetByIdAsync(item.Id);
        Assert.Equal("After", stored!.Title);
        Assert.Equal(item.Version + 1, stored.Version);
    }

    [Fact]
    public async Task UpdateAsync_StaleVersion_ReturnsVersionConflictAndDoesNotChangeTheStoredTask()
    {
        // Regression test for 0VP-T4-F13: a write built from a version the caller no longer holds
        // must be rejected, not silently applied on top of whatever is stored now.
        var repository = CreateEmptyRepository();
        var item = await repository.AddAsync(CreateItem());
        var changed = item.Clone();
        changed.Title = "After";

        var result = await repository.UpdateAsync(changed, item.Version + 1);

        Assert.Equal(TodoUpdateResult.VersionConflict, result);
        var stored = await repository.GetByIdAsync(item.Id);
        Assert.Equal("Before", stored!.Title);
        Assert.Equal(item.Version, stored.Version);
    }

    [Fact]
    public async Task UpdateAsync_UnknownTask_ReturnsNotFound()
    {
        var repository = CreateEmptyRepository();

        var result = await repository.UpdateAsync(CreateItem(), expectedVersion: 1);

        Assert.Equal(TodoUpdateResult.NotFound, result);
        Assert.Equal(0, await repository.CountAsync());
    }

    [Fact]
    public async Task UpdateAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        var repository = CreateEmptyRepository();
        var item = await repository.AddAsync(CreateItem());
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.UpdateAsync(item, item.Version, cancellationSource.Token));
    }

    [Fact]
    public async Task UpdateAsync_ConcurrentWritersRetryingOnConflict_LoseNoIncrement()
    {
        // Regression test for 0VP-T4-F13: before this fix, a stale read-modify-write could
        // silently overwrite a concurrent change. Many writers hammering the same task, each
        // retrying its own increment on VersionConflict (exactly what a well-behaved client does),
        // must not lose a single one.
        const int writerCount = 8;
        const int incrementsPerWriter = 50;

        var repository = CreateEmptyRepository();
        var item = await repository.AddAsync(CreateItem());

        await Task.WhenAll(Enumerable.Range(0, writerCount).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < incrementsPerWriter; i++)
            {
                TodoUpdateResult result;
                do
                {
                    var current = (await repository.GetByIdAsync(item.Id))!;
                    var next = current.Clone();
                    next.Description = (int.Parse(current.Description ?? "0") + 1).ToString();

                    result = await repository.UpdateAsync(next, current.Version);
                }
                while (result == TodoUpdateResult.VersionConflict);
            }
        })));

        var stored = await repository.GetByIdAsync(item.Id);
        Assert.Equal(writerCount * incrementsPerWriter, int.Parse(stored!.Description!));
    }

    [Fact]
    public async Task AddAsync_DuplicateId_Throws()
    {
        var repository = CreateEmptyRepository();
        var item = CreateItem();
        await repository.AddAsync(item);

        Task<TodoItem>? task = null;
        var call = Record.Exception(() =>
        {
            task = repository.AddAsync(item);
        });

        Assert.Null(call);
        await Assert.ThrowsAsync<TodoAlreadyExistsException>(() => task!);
    }

    [Fact]
    public async Task AddAsync_Null_Throws()
    {
        var repository = CreateEmptyRepository();

        Task<TodoItem>? task = null;
        var call = Record.Exception(() =>
        {
            task = repository.AddAsync(null!);
        });

        Assert.Null(call);
        await Assert.ThrowsAsync<ArgumentNullException>(() => task!);
    }

    [Fact]
    public async Task AddRangeAsync_NullInputs_ReturnFaultedTasks()
    {
        var repository = CreateEmptyRepository();

        var nullCollectionTask = repository.AddRangeAsync(null!);
        var nullItemTask = repository.AddRangeAsync([null!]);

        Assert.True(nullCollectionTask.IsFaulted);
        Assert.True(nullItemTask.IsFaulted);
        await Assert.ThrowsAsync<ArgumentNullException>(() => nullCollectionTask);
        await Assert.ThrowsAsync<ArgumentException>(() => nullItemTask);
    }

    [Fact]
    public async Task AddAndAddRange_WhenPreCancelled_ReturnCanceledTasks()
    {
        var repository = CreateEmptyRepository();
        using var cancellationSource = new CancellationTokenSource();
        await cancellationSource.CancelAsync();

        var addTask = repository.AddAsync(CreateItem(), cancellationSource.Token);
        var addRangeTask = repository.AddRangeAsync([CreateItem()], cancellationSource.Token);

        Assert.True(addTask.IsCanceled);
        Assert.True(addRangeTask.IsCanceled);
        Assert.Equal(0, await repository.CountAsync());
    }

    [Fact]
    public async Task UpdateAsync_Null_ReturnsFaultedTask()
    {
        var repository = CreateEmptyRepository();

        var updateTask = repository.UpdateAsync(null!, expectedVersion: 1);

        Assert.True(updateTask.IsFaulted);
        await Assert.ThrowsAsync<ArgumentNullException>(() => updateTask);
    }
}
