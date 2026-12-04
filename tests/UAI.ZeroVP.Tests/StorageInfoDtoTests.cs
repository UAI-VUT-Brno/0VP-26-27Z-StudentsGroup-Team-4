using UAI.ZeroVP.DTO;

namespace UAI.ZeroVP.Tests;

public sealed class StorageInfoDtoTests
{
    [Fact]
    public void StorageInfoDto_UsesStructuralRecordEquality()
    {
        var first = new StorageInfoDto
        {
            Type = "JsonFile",
            Persistent = true,
            Shared = false,
            Location = "/data/todos.json"
        };
        var equivalent = new StorageInfoDto
        {
            Type = "JsonFile",
            Persistent = true,
            Shared = false,
            Location = "/data/todos.json"
        };

        Assert.Equal(first, equivalent);
    }
}
