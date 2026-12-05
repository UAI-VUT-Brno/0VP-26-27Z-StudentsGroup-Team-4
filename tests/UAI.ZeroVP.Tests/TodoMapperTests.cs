using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Entities;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Tests;

public class TodoMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ToEntity_TrimsTitle()
    {
        var request = new CreateTodoItemRequest { Title = "  Write test  " };

        var entity = request.ToEntity(Now);

        Assert.Equal("Write test", entity.Title);
    }

    [Fact]
    public void ToDto_NullEntity_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((TodoItem)null!).ToDto());
    }

    [Fact]
    public void ToEntity_NullRequest_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((CreateTodoItemRequest)null!).ToEntity(Now));
    }

    [Fact]
    public void ApplyTo_NullRequest_ThrowsArgumentNullException()
    {
        var entity = new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = Now };

        Assert.Throws<ArgumentNullException>(() => ((UpdateTodoItemRequest)null!).ApplyTo(entity, Now));
    }

    [Fact]
    public void ApplyTo_NullEntity_ThrowsArgumentNullException()
    {
        var request = new UpdateTodoItemRequest { Title = "A" };

        Assert.Throws<ArgumentNullException>(() => request.ApplyTo(null!, Now));
    }

    [Fact]
    public void SetCompletionState_NullEntity_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((TodoItem)null!).SetCompletionState(true, Now));
    }

    [Fact]
    public void ToEntity_BlankDescription_BecomesNull()
    {
        var request = new CreateTodoItemRequest { Title = "A", Description = "   " };

        var entity = request.ToEntity(Now);

        Assert.Null(entity.Description);
    }

    [Fact]
    public void ToEntity_NewTask_IsNotCompleted()
    {
        var request = new CreateTodoItemRequest { Title = "A" };

        var entity = request.ToEntity(Now);

        Assert.False(entity.IsCompleted);
        Assert.Null(entity.CompletedAtUtc);
        Assert.Equal(Now, entity.CreatedAtUtc);
    }

    [Fact]
    public void SetCompletionState_Completing_SetsCompletedAt()
    {
        var entity = new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = Now };

        entity.SetCompletionState(isCompleted: true, Now);

        Assert.True(entity.IsCompleted);
        Assert.Equal(Now, entity.CompletedAtUtc);
    }

    [Fact]
    public void ToEntity_CopiesTrimmedUserId()
    {
        var request = new CreateTodoItemRequest { Title = "A", UserId = "  anna  " };

        var entity = request.ToEntity(Now);

        Assert.Equal("anna", entity.UserId);
    }

    [Fact]
    public void ToEntity_BlankUserId_BecomesNull()
    {
        var request = new CreateTodoItemRequest { Title = "A", UserId = "   " };

        var entity = request.ToEntity(Now);

        Assert.Null(entity.UserId);
    }

    [Fact]
    public void ToDto_CopiesUserId()
    {
        var entity = new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = Now, UserId = "anna" };

        var dto = entity.ToDto();

        Assert.Equal("anna", dto.UserId);
    }

    [Fact]
    public void ApplyTo_ChangesUserId()
    {
        var entity = new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = Now, UserId = "anna" };
        var request = new UpdateTodoItemRequest { Title = "A", UserId = "petr" };

        request.ApplyTo(entity, Now);

        Assert.Equal("petr", entity.UserId);
    }

    [Fact]
    public void ApplyTo_MissingUserId_ClearsUserId()
    {
        // PUT is a full update: an omitted UserId unassigns the task instead of keeping the
        // old value (0VP-T4-F13).
        var entity = new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = Now, UserId = "anna" };
        var request = new UpdateTodoItemRequest { Title = "A" };

        request.ApplyTo(entity, Now);

        Assert.Null(entity.UserId);
    }

    [Fact]
    public void ApplyTo_BlankUserId_ClearsUserId()
    {
        var entity = new TodoItem { Id = Guid.NewGuid(), Title = "A", CreatedAtUtc = Now, UserId = "anna" };
        var request = new UpdateTodoItemRequest { Title = "A", UserId = "   " };

        request.ApplyTo(entity, Now);

        Assert.Null(entity.UserId);
    }
}
