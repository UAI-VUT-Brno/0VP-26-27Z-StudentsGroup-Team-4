using System.Text.Json;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.Data.Persistence;
using UAI.ZeroVP.Data.Querying;
using UAI.ZeroVP.Tests.Logging;

namespace UAI.ZeroVP.Tests;

/// <summary>
/// Rules of <see cref="ITodoRepository"/> that both implementations must follow in the same way:
/// version and identity invariants, argument validation and the meaning of an empty owner filter.
/// </summary>
public sealed class TodoRepositoryContractTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    public static TheoryData<string> Implementations => new() { "in-memory", "shared" };

    private ITodoRepository Create(string implementation) => implementation switch
    {
        "in-memory" => new InMemoryTodoRepository(new InMemoryTodoOptions { SeedSampleData = false }),
        "shared" => new SharedJsonFileTodoRepository(
            new JsonPersistenceOptions
            {
                Enabled = true,
                Shared = true,
                FilePath = Path.Combine(_temp.FullPath, "todos.json")
            },
            new InMemoryTodoOptions { SeedSampleData = false }),
        _ => throw new ArgumentOutOfRangeException(nameof(implementation))
    };

    private static ITodoRepository CreateWithFile(string implementation, string filePath)
    {
        var todoOptions = new InMemoryTodoOptions { SeedSampleData = false };
        var persistence = new JsonPersistenceOptions
        {
            Enabled = true,
            Shared = implementation == "shared",
            FilePath = filePath
        };

        return implementation switch
        {
            "in-memory" => new InMemoryTodoRepository(todoOptions, persistenceOptions: persistence),
            "shared" => new SharedJsonFileTodoRepository(persistence, todoOptions),
            _ => throw new ArgumentOutOfRangeException(nameof(implementation))
        };
    }

    private static TodoItem NewItem(string title = "Task", int version = 1, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = title,
        CreatedAtUtc = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
        Version = version
    };

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task AddAsync_StoresANewTaskAtVersionOne_WhateverVersionTheCallerSends(string implementation)
    {
        var repository = Create(implementation);

        var stored = await repository.AddAsync(NewItem(version: 7));

        Assert.Equal(1, stored.Version);
        Assert.Equal(1, (await repository.GetByIdAsync(stored.Id))!.Version);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task AddRangeAsync_StoresEveryTaskAtVersionOne(string implementation)
    {
        var repository = Create(implementation);

        var stored = await repository.AddRangeAsync([NewItem("a", version: 0), NewItem("b", version: 5)]);

        Assert.All(stored, item => Assert.Equal(1, item.Version));
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task AddAsync_WithEmptyId_ThrowsSynchronouslyAndStoresNothing(string implementation)
    {
        var repository = Create(implementation);

        Assert.Throws<ArgumentException>(() => { _ = repository.AddAsync(NewItem(id: Guid.Empty)); });
        Assert.Equal(0, await repository.CountAsync());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task AddRangeAsync_WithTheSameIdTwiceInTheBatch_ThrowsArgumentExceptionNotAlreadyExists(string implementation)
    {
        var repository = Create(implementation);
        var id = Guid.NewGuid();

        var exception = Assert.Throws<ArgumentException>(() => { _ = repository.AddRangeAsync([NewItem("a", id: id), NewItem("b", id: id)]); });

        Assert.Contains("more than once", exception.Message);
        Assert.Equal(0, await repository.CountAsync());
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public void InvalidArguments_AreThrownSynchronously(string implementation)
    {
        var repository = Create(implementation);

        Assert.Throws<ArgumentNullException>(() => { _ = repository.AddAsync(null!); });
        Assert.Throws<ArgumentNullException>(() => { _ = repository.AddRangeAsync(null!); });
        Assert.Throws<ArgumentException>(() => { _ = repository.AddRangeAsync([null!]); });
        Assert.Throws<ArgumentNullException>(() => { _ = repository.UpdateAsync(null!, expectedVersion: 1); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = repository.UpdateAsync(NewItem(), expectedVersion: 0); });
        Assert.Throws<ArgumentNullException>(() => { _ = repository.GetAllAsync(null!); });
        Assert.Throws<ArgumentNullException>(() => { _ = repository.GetOverdueAsync(null!); });
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task UpdateAsync_ReturnsTheStoredTask_AndKeepsTheOriginalCreationTime(string implementation)
    {
        var repository = Create(implementation);
        var item = await repository.AddAsync(NewItem("Before"));
        var replacement = new TodoItem
        {
            Id = item.Id,
            Title = "After",
            CreatedAtUtc = item.CreatedAtUtc.AddYears(-10),
            Version = 99
        };

        var outcome = await repository.UpdateAsync(replacement, item.Version);

        Assert.Equal(TodoUpdateResult.Updated, outcome.Result);
        Assert.NotNull(outcome.Item);
        Assert.Equal("After", outcome.Item!.Title);
        Assert.Equal(2, outcome.Item.Version);
        Assert.Equal(item.CreatedAtUtc, outcome.Item.CreatedAtUtc);

        var stored = await repository.GetByIdAsync(item.Id);
        Assert.Equal(item.CreatedAtUtc, stored!.CreatedAtUtc);
        Assert.Equal(2, stored.Version);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task UpdateAsync_WithoutSuccess_ReturnsNoTask(string implementation)
    {
        var repository = Create(implementation);
        var item = await repository.AddAsync(NewItem());

        var conflict = await repository.UpdateAsync(item, item.Version + 1);
        var missing = await repository.UpdateAsync(NewItem(), expectedVersion: 1);

        Assert.Equal(TodoUpdateResult.VersionConflict, conflict.Result);
        Assert.Null(conflict.Item);
        Assert.Equal(TodoUpdateResult.NotFound, missing.Result);
        Assert.Null(missing.Item);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task UpdateAsync_AtMaximumVersion_ReturnsVersionExhaustedAndKeepsTheFileReadable(string implementation)
    {
        // A task can only reach int.MaxValue through the storage file; incrementing it would overflow
        // to a negative version that the file reader rejects as corrupted on the next start.
        var filePath = Path.Combine(_temp.FullPath, "todos.json");
        var item = NewItem("Maximum version", version: int.MaxValue);
        await File.WriteAllTextAsync(filePath, JsonSerializer.Serialize(new[] { item }, TodoJson.Options));
        var repository = CreateWithFile(implementation, filePath);
        await repository.LoadAsync();

        var outcome = await repository.UpdateAsync(NewItem("Changed", id: item.Id), int.MaxValue);
        await repository.SaveAsync();

        Assert.Equal(TodoUpdateResult.VersionExhausted, outcome.Result);
        Assert.Null(outcome.Item);
        var stored = await repository.GetByIdAsync(item.Id);
        Assert.Equal("Maximum version", stored!.Title);
        Assert.Equal(int.MaxValue, stored.Version);

        var reloaded = CreateWithFile(implementation, filePath);
        await reloaded.LoadAsync();
        Assert.Equal(int.MaxValue, (await reloaded.GetByIdAsync(item.Id))!.Version);
    }

    [Theory]
    [MemberData(nameof(Implementations))]
    public async Task EmptyUserIdFilter_ReturnsOnlyTasksWithoutAnOwner(string implementation)
    {
        var repository = Create(implementation);
        var owned = NewItem("owned");
        owned.UserId = "anna";
        var unowned = NewItem("unowned");
        await repository.AddRangeAsync([owned, unowned]);

        var all = await repository.GetAllAsync(new TodoQuery(UserId: ""));

        var single = Assert.Single(all);
        Assert.Equal(unowned.Id, single.Id);
    }
}
