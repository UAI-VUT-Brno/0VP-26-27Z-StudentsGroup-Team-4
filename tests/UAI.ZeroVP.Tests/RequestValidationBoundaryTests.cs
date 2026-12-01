using System.ComponentModel.DataAnnotations;
using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Tests;

public class RequestValidationBoundaryTests
{
    private static bool IsValid(object model) =>
        Validator.TryValidateObject(model, new ValidationContext(model), new List<ValidationResult>(), validateAllProperties: true);

    [Fact]
    public void CreateRequest_ValidRequest_IsValid()
    {
        var request = new CreateTodoItemRequest { Title = "OK", Description = "Some text", Priority = TodoPriority.High };

        Assert.True(IsValid(request));
    }

    [Fact]
    public void CreateRequest_WhitespaceTitle_IsInvalid()
    {
        var request = new CreateTodoItemRequest { Title = "   " };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void CreateRequest_Title200Characters_IsValid()
    {
        var request = new CreateTodoItemRequest { Title = new string('a', 200) };

        Assert.True(IsValid(request));
    }

    [Fact]
    public void CreateRequest_DescriptionLongerThan1000Characters_IsInvalid()
    {
        var request = new CreateTodoItemRequest { Title = "A", Description = new string('b', 1001) };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void CreateRequest_UndefinedPriority_IsInvalid()
    {
        var request = new CreateTodoItemRequest { Title = "A", Priority = (TodoPriority)99 };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void UpdateRequest_EmptyTitle_IsInvalid()
    {
        var request = new UpdateTodoItemRequest { Title = "", Version = 1 };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void UpdateRequest_MissingVersion_IsInvalid()
    {
        // Required so a client that forgot to echo it back gets 400, not a skipped check (0VP-T4-F13).
        var request = new UpdateTodoItemRequest { Title = "A" };

        Assert.False(IsValid(request));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void UpdateRequest_NonPositiveVersion_IsInvalid(int version)
    {
        var request = new UpdateTodoItemRequest { Title = "A", Version = version };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void UpdateRequest_PositiveVersion_IsValid()
    {
        var request = new UpdateTodoItemRequest { Title = "A", Version = 1 };

        Assert.True(IsValid(request));
    }

    [Fact]
    public void CreateRequest_UserId200Characters_IsValid()
    {
        var request = new CreateTodoItemRequest { Title = "A", UserId = new string('u', 200) };

        Assert.True(IsValid(request));
    }

    [Fact]
    public void CreateRequest_UserIdLongerThan200Characters_IsInvalid()
    {
        var request = new CreateTodoItemRequest { Title = "A", UserId = new string('u', 201) };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void UpdateRequest_UserIdLongerThan200Characters_IsInvalid()
    {
        var request = new UpdateTodoItemRequest { Title = "A", UserId = new string('u', 201), Version = 1 };

        Assert.False(IsValid(request));
    }

    [Fact]
    public void UpdateRequest_UserId200Characters_IsValid()
    {
        var request = new UpdateTodoItemRequest { Title = "A", UserId = new string('u', 200), Version = 1 };

        Assert.True(IsValid(request));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UpdateRequest_BlankOrWhitespaceUserId_IsValid(string userId)
    {
        // Unlike Title, UserId has no [Required]: a blank value passes validation here and is
        // normalized later by TodoMapper.ApplyTo, which clears the stored UserId for a missing
        // or blank value rather than keeping the old one - PUT is a full update (0VP-T4-F13).
        var request = new UpdateTodoItemRequest { Title = "A", UserId = userId, Version = 1 };

        Assert.True(IsValid(request));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateRequest_BlankOrWhitespaceUserId_IsValid(string userId)
    {
        var request = new CreateTodoItemRequest { Title = "A", UserId = userId };

        Assert.True(IsValid(request));
    }
}
