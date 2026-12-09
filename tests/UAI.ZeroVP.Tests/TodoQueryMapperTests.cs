using UAI.ZeroVP.API.Mapping;
using UAI.ZeroVP.Data.Querying;

namespace UAI.ZeroVP.Tests;

public class TodoQueryMapperTests
{
    [Theory]
    [InlineData(null, TodoCompletionStatus.All)]
    [InlineData(true, TodoCompletionStatus.Completed)]
    [InlineData(false, TodoCompletionStatus.Incomplete)]
    public void Create_TranslatesCompletionFlagToStatus(bool? isCompleted, TodoCompletionStatus expected)
    {
        var query = TodoQueryMapper.Create(isCompleted, userId: null);

        Assert.Equal(expected, query.Status);
    }

    [Theory]
    [InlineData("anna")]
    [InlineData("")]
    [InlineData(null)]
    public void Create_PassesUserIdThroughUnchanged(string? userId)
    {
        // "" must survive: it selects tasks without an owner, unlike null (every owner).
        var query = TodoQueryMapper.Create(isCompleted: null, userId);

        Assert.Equal(userId, query.UserId);
    }
}
