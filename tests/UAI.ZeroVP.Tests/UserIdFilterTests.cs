using UAI.ZeroVP.API.Filtering;

namespace UAI.ZeroVP.Tests;

public class UserIdFilterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void FromOptionalArgument_NullOrBlank_MeansNoFilter(string? value) =>
        Assert.Null(UserIdFilter.FromOptionalArgument(value));

    [Theory]
    [InlineData("anna", "anna")]
    [InlineData("  anna  ", "anna")]
    public void FromOptionalArgument_Value_IsTrimmed(string value, string expected) =>
        Assert.Equal(expected, UserIdFilter.FromOptionalArgument(value));
}
