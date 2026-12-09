using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UAI.ZeroVP.API.Controllers;
using UAI.ZeroVP.Data.Abstractions;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.Data.InMemory;
using UAI.ZeroVP.DTO;
using UAI.ZeroVP.Tests.Helpers;

namespace UAI.ZeroVP.Tests;

public class TodosControllerUpdateTests
{
    private readonly InMemoryTodoRepository _repository =
        new(new InMemoryTodoOptions { SeedSampleData = false });

    private TodosController CreateController(ITodoRepository? repository = null, ILogger<TodosController>? logger = null) =>
        new(repository ?? _repository, TimeProvider.System, logger ?? NullLogger<TodosController>.Instance)
        {
            ProblemDetailsFactory = new TestProblemDetailsFactory()
        };

    private static TodoItem CreateItem(string title, bool isCompleted = false) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        CreatedAtUtc = DateTimeOffset.UtcNow,
        IsCompleted = isCompleted,
        CompletedAtUtc = isCompleted ? DateTimeOffset.UtcNow : null
    };

    [Fact]
    public async Task Update_ExistingTask_ReturnsOkWithChangedValues()
    {
        var item = await _repository.AddAsync(CreateItem("Old"));
        var request = new UpdateTodoItemRequest
        {
            Title = "  New  ",
            Description = "Details",
            Priority = TodoPriority.High,
            IsCompleted = true,
            Version = item.Version
        };

        var result = await CreateController().Update(item.Id, request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<TodoItemDto>(ok.Value);
        Assert.Equal("New", dto.Title);
        Assert.Equal("Details", dto.Description);
        Assert.Equal(TodoPriority.High, dto.Priority);
        Assert.True(dto.IsCompleted);
        Assert.NotNull(dto.CompletedAtUtc);
        // The repository owns the increment (architecture.md §4.1): the response reflects it.
        Assert.Equal(item.Version + 1, dto.Version);
    }

    [Fact]
    public async Task Update_ExistingTask_PersistsChangeInRepository()
    {
        var item = await _repository.AddAsync(CreateItem("Old"));

        await CreateController().Update(
            item.Id,
            new UpdateTodoItemRequest { Title = "New", Version = item.Version },
            CancellationToken.None);

        var stored = await _repository.GetByIdAsync(item.Id);
        Assert.Equal("New", stored!.Title);
    }

    [Fact]
    public async Task Update_WithDueAtUtc_NormalizesToUtcAndPersists()
    {
        var item = await _repository.AddAsync(CreateItem("Old"));
        var dueAtUtc = new DateTimeOffset(2026, 1, 22, 11, 30, 0, TimeSpan.FromHours(2));

        var result = await CreateController().Update(
            item.Id,
            new UpdateTodoItemRequest { Title = "New", Version = item.Version, DueAtUtc = dueAtUtc },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<TodoItemDto>(ok.Value);
        var expectedUtc = new DateTimeOffset(2026, 1, 22, 9, 30, 0, TimeSpan.Zero);
        Assert.Equal(expectedUtc, dto.DueAtUtc);
        Assert.Equal(expectedUtc, (await _repository.GetByIdAsync(item.Id))!.DueAtUtc);
    }

    [Fact]
    public async Task Update_WithOmittedDueAtUtc_ClearsExistingDueDate()
    {
        var dueAtUtc = new DateTimeOffset(2026, 1, 22, 9, 30, 0, TimeSpan.Zero);
        var existingItem = CreateItem("Old");
        existingItem.DueAtUtc = dueAtUtc;
        var item = await _repository.AddAsync(existingItem);

        var result = await CreateController().Update(
            item.Id,
            new UpdateTodoItemRequest { Title = "New", Version = item.Version },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<TodoItemDto>(ok.Value);
        Assert.Null(dto.DueAtUtc);
        Assert.Null((await _repository.GetByIdAsync(item.Id))!.DueAtUtc);
    }

    [Fact]
    public async Task Update_StaleVersion_Returns409AndDoesNotChangeTheStoredTask()
    {
        var item = await _repository.AddAsync(CreateItem("Old"));
        var request = new UpdateTodoItemRequest { Title = "New", Version = item.Version + 1 };

        var result = await CreateController().Update(item.Id, request, CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(409, problem.StatusCode);
        var stored = await _repository.GetByIdAsync(item.Id);
        Assert.Equal("Old", stored!.Title);
    }

    [Fact]
    public async Task Update_WhenAnotherRequestCompletesTheSameTaskInBetween_Returns409InsteadOfSilentlyOverwriting()
    {
        // Regression test for 0VP-T4-F13: Update used to do GetByIdAsync -> mutate -> UpdateAsync
        // as two separate repository calls, so a PUT racing a POST /complete on the same task could
        // read before the other wrote and then silently discard its change on write
        // ("last write wins"). The gate deterministically reproduces exactly that window: Update
        // reads the task, Complete then runs to completion on the same (still version-1) task, and
        // only then is Update allowed to write - with optimistic concurrency (architecture.md §4.1)
        // its now-stale expected version must make that write a 409, not a silent overwrite of
        // Complete's change.
        var item = await _repository.AddAsync(CreateItem("Race"));
        var gate = new ReadGateRepository(_repository);
        var slowController = CreateController(gate);
        var updateRequest = new UpdateTodoItemRequest { Title = "Race", Description = "from update", Version = item.Version };

        var slowUpdate = slowController.Update(item.Id, updateRequest, CancellationToken.None);
        await gate.WaitUntilReadStartedAsync();

        var completeResult = await CreateController().Complete(item.Id, CancellationToken.None);
        Assert.IsType<OkObjectResult>(completeResult.Result);

        gate.ReleaseRead();
        var updateResult = await slowUpdate;

        var problem = Assert.IsType<ObjectResult>(updateResult.Result);
        Assert.Equal(409, problem.StatusCode);

        // Complete's change survives untouched; Update's never got applied.
        var stored = await _repository.GetByIdAsync(item.Id);
        Assert.True(stored!.IsCompleted);
        Assert.Equal("Race", stored.Title);
    }

    [Fact]
    public async Task Update_UnknownId_Returns404()
    {
        var result = await CreateController().Update(
            Guid.NewGuid(), new UpdateTodoItemRequest { Title = "A", Version = 1 }, CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(404, problem.StatusCode);
    }

    [Fact]
    public async Task Create_WhenRepositoryReportsDuplicateId_Returns409ProblemDetails()
    {
        var repository = new DuplicateAddRepository(_repository);
        var result = await CreateController(repository).Create(
            new CreateTodoItemRequest { Title = "Duplicate" },
            CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(409, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("Task already exists", details.Title);
        Assert.NotNull(repository.LastDuplicateId);
        Assert.Equal($"Task '{repository.LastDuplicateId!.Value}' already exists.", details.Detail);
    }

    [Fact]
    public async Task CreateWeekly_WhenRepositoryReportsDuplicateId_Returns409ProblemDetails()
    {
        var repository = new DuplicateAddRepository(_repository);
        var result = await CreateController(repository).CreateWeekly(
            new CreateWeeklyTodoItemsRequest
            {
                Title = "Duplicate",
                FirstDueAtUtc = new DateTimeOffset(2026, 2, 2, 9, 0, 0, TimeSpan.Zero),
                RepeatCount = 2
            },
            CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(409, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("Task already exists", details.Title);
        Assert.NotNull(repository.LastDuplicateId);
        Assert.Equal($"Task '{repository.LastDuplicateId!.Value}' already exists.", details.Detail);
    }

    [Fact]
    public async Task Update_TaskDisappearsBeforeSave_Returns404()
    {
        var item = CreateItem("Vanishing");
        var controller = CreateController(new VanishingRepository(item));

        var result = await controller.Update(
            item.Id, new UpdateTodoItemRequest { Title = "A", Version = item.Version }, CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(404, problem.StatusCode);
    }

    [Fact]
    public async Task Complete_UnknownId_Returns404()
    {
        var result = await CreateController().Complete(Guid.NewGuid(), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(404, problem.StatusCode);
    }

    [Fact]
    public async Task Complete_AlreadyCompletedTask_ReturnsUnchangedTaskWithoutAttemptingUpdate()
    {
        var completedAtUtc = DateTimeOffset.Parse("2026-01-02T03:04:05Z");
        var updatedAtUtc = DateTimeOffset.Parse("2026-01-03T04:05:06Z");
        var item = CreateItem("Already done", isCompleted: true);
        item.CompletedAtUtc = completedAtUtc;
        item.UpdatedAtUtc = updatedAtUtc;
        item.Version = 7;
        var storedItem = await _repository.AddAsync(item);
        var conflictRepository = new FixedUpdateOutcomeRepository(_repository);

        var result = await CreateController(conflictRepository).Complete(storedItem.Id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<TodoItemDto>(ok.Value);
        Assert.True(dto.IsCompleted);
        Assert.Equal(completedAtUtc, dto.CompletedAtUtc);
        Assert.Equal(storedItem.Version, dto.Version);
        Assert.Equal(0, conflictRepository.UpdateCallCount);

        var persisted = await _repository.GetByIdAsync(storedItem.Id);
        Assert.Equal(completedAtUtc, persisted!.CompletedAtUtc);
        Assert.Equal(updatedAtUtc, persisted.UpdatedAtUtc);
        Assert.Equal(storedItem.Version, persisted.Version);
    }

    [Fact]
    public async Task Complete_WhenAnotherRequestCompletesTheSameTaskInBetween_Returns409()
    {
        // Same deterministic race as the test above, but both sides are POST /complete (no request
        // body to carry a version explicitly - per architecture.md §4.1 point 6, Complete reads the
        // current version itself). The second call to actually write must see a stale expected
        // version and get 409, not silently "complete" again on top of what the first already did.
        var item = await _repository.AddAsync(CreateItem("Old"));
        var gate = new ReadGateRepository(_repository);
        var slowController = CreateController(gate);

        var slowComplete = slowController.Complete(item.Id, CancellationToken.None);
        await gate.WaitUntilReadStartedAsync();

        var fastResult = await CreateController().Complete(item.Id, CancellationToken.None);
        Assert.IsType<OkObjectResult>(fastResult.Result);

        gate.ReleaseRead();
        var slowResult = await slowComplete;

        var problem = Assert.IsType<ObjectResult>(slowResult.Result);
        Assert.Equal(409, problem.StatusCode);

        var stored = await _repository.GetByIdAsync(item.Id);
        Assert.Equal(item.Version + 1, stored!.Version);
        Assert.True(stored.IsCompleted);
    }

    [Fact]
    public async Task Update_VersionExhausted_Returns409ProblemDetailsAndLogsWarning()
    {
        var item = await _repository.AddAsync(CreateItem("Version capped"));
        var logger = new TestLogger<TodosController>();
        var repository = new FixedUpdateOutcomeRepository(_repository, TodoUpdateOutcome.VersionExhausted);

        var result = await CreateController(repository, logger).Update(
            item.Id,
            new UpdateTodoItemRequest { Title = "Changed", Version = item.Version },
            CancellationToken.None);

        AssertVersionLimitProblem(result.Result, logger);
        Assert.Equal("Version capped", (await _repository.GetByIdAsync(item.Id))!.Title);
    }

    [Fact]
    public async Task Complete_VersionExhausted_Returns409ProblemDetailsAndLogsWarning()
    {
        var item = await _repository.AddAsync(CreateItem("Version capped"));
        var logger = new TestLogger<TodosController>();
        var repository = new FixedUpdateOutcomeRepository(_repository, TodoUpdateOutcome.VersionExhausted);

        var result = await CreateController(repository, logger).Complete(item.Id, CancellationToken.None);

        AssertVersionLimitProblem(result.Result, logger);
        Assert.False((await _repository.GetByIdAsync(item.Id))!.IsCompleted);
    }

    private static void AssertVersionLimitProblem(IActionResult? result, TestLogger<TodosController> logger)
    {
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(409, problem.StatusCode);
        Assert.Equal("Version limit reached", Assert.IsType<ProblemDetails>(problem.Value).Title);
        Assert.Contains(logger.Logs, entry =>
            entry.Level == LogLevel.Warning &&
            entry.Message.Contains("version limit reached", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A repository wrapper that returns a fixed outcome (a version conflict by default) whenever the
    /// controller attempts an update, without changing the stored task.
    /// </summary>
    private sealed class FixedUpdateOutcomeRepository : ITodoRepository
    {
        private readonly ITodoRepository _inner;
        private readonly TodoUpdateOutcome _outcome;

        public FixedUpdateOutcomeRepository(ITodoRepository inner, TodoUpdateOutcome? outcome = null)
        {
            _inner = inner;
            _outcome = outcome ?? TodoUpdateOutcome.VersionConflict;
        }

        public int UpdateCallCount { get; private set; }

        public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default) =>
            _inner.GetAllAsync(isCompleted, userId, cancellationToken);

        public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default) =>
            _inner.GetOverdueAsync(asOfUtc, userId, cancellationToken);

        public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            _inner.GetByIdAsync(id, cancellationToken);

        public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default) =>
            _inner.AddAsync(item, cancellationToken);

        public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default) =>
            _inner.AddRangeAsync(items, cancellationToken);

        public Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default)
        {
            UpdateCallCount++;

            return Task.FromResult(_outcome);
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            _inner.DeleteAsync(id, cancellationToken);

        public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
            _inner.CountAsync(cancellationToken);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task GetAll_WithCompletionFilter_ReturnsOnlyMatchingTasks(bool filter, int expectedCount)
    {
        await _repository.AddAsync(CreateItem("Done", isCompleted: true));
        await _repository.AddAsync(CreateItem("Open 1"));
        await _repository.AddAsync(CreateItem("Open 2"));

        var result = await CreateController().GetAll(filter, null, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var list = Assert.IsAssignableFrom<IReadOnlyList<TodoItemDto>>(ok.Value);
        Assert.Equal(expectedCount, list.Count);
    }

    /// <summary>
    /// A wrapper around the real repository that pauses <see cref="GetByIdAsync"/> immediately after
    /// reading until the test calls <see cref="ReleaseRead"/>. This deterministically reproduces
    /// (without relying on thread timing) the exact window between read and write where a concurrent
    /// change could previously be silently overwritten (0VP-T4-F13).
    /// </summary>
    private sealed class ReadGateRepository : ITodoRepository
    {
        private readonly ITodoRepository _inner;
        private readonly TaskCompletionSource _readStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ReadGateRepository(ITodoRepository inner) => _inner = inner;

        public Task WaitUntilReadStartedAsync() => _readStarted.Task;

        public void ReleaseRead() => _releaseRead.TrySetResult();

        public async Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            var result = await _inner.GetByIdAsync(id, cancellationToken);
            _readStarted.TrySetResult();
            await _releaseRead.Task;

            return result;
        }

        public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default) =>
            _inner.GetAllAsync(isCompleted, userId, cancellationToken);

        public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default) =>
            _inner.GetOverdueAsync(asOfUtc, userId, cancellationToken);

        public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default) =>
            _inner.AddAsync(item, cancellationToken);

        public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default) =>
            _inner.AddRangeAsync(items, cancellationToken);

        public Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default) =>
            _inner.UpdateAsync(item, expectedVersion, cancellationToken);

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            _inner.DeleteAsync(id, cancellationToken);

        public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
            _inner.CountAsync(cancellationToken);
    }

    /// <summary>A repository that finds a task but fails to save it, as if it had been deleted in the meantime.</summary>
    private sealed class VanishingRepository : ITodoRepository
    {
        private readonly TodoItem _item;

        public VanishingRepository(TodoItem item) => _item = item;

        public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TodoItem>>(new[] { _item });

        public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TodoItem>>(Array.Empty<TodoItem>());

        public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<TodoItem?>(_item.Clone());

        public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default) =>
            Task.FromResult(item);

        public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TodoItem>>(items.ToList());

        public Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default) =>
            Task.FromResult(TodoUpdateOutcome.NotFound);

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(1);
    }

    private sealed class DuplicateAddRepository : ITodoRepository
    {
        private readonly ITodoRepository _inner;

        public DuplicateAddRepository(ITodoRepository inner) => _inner = inner;

        public Guid? LastDuplicateId { get; private set; }

        public Task<IReadOnlyList<TodoItem>> GetAllAsync(bool? isCompleted = null, string? userId = null, CancellationToken cancellationToken = default) =>
            _inner.GetAllAsync(isCompleted, userId, cancellationToken);

        public Task<IReadOnlyList<TodoItem>> GetOverdueAsync(DateTimeOffset asOfUtc, string? userId = null, CancellationToken cancellationToken = default) =>
            _inner.GetOverdueAsync(asOfUtc, userId, cancellationToken);

        public Task<TodoItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            _inner.GetByIdAsync(id, cancellationToken);

        public Task<TodoItem> AddAsync(TodoItem item, CancellationToken cancellationToken = default)
        {
            LastDuplicateId = item.Id;
            return Task.FromException<TodoItem>(new TodoAlreadyExistsException(item.Id));
        }

        public Task<IReadOnlyList<TodoItem>> AddRangeAsync(IEnumerable<TodoItem> items, CancellationToken cancellationToken = default)
        {
            LastDuplicateId = items.First().Id;
            return Task.FromException<IReadOnlyList<TodoItem>>(new TodoAlreadyExistsException(LastDuplicateId.Value));
        }

        public Task<TodoUpdateOutcome> UpdateAsync(TodoItem item, int expectedVersion, CancellationToken cancellationToken = default) =>
            _inner.UpdateAsync(item, expectedVersion, cancellationToken);

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            _inner.DeleteAsync(id, cancellationToken);

        public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
            _inner.CountAsync(cancellationToken);
    }
}
