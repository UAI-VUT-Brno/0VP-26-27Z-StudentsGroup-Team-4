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

    [Fact]
    public void Create_PassesUserIdThrough()
    {
        var query = TodoQueryMapper.Create(isCompleted: null, userId: "anna");

        Assert.Equal("anna", query.UserId);
    }
}
