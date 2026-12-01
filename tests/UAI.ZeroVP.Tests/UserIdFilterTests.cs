using Microsoft.AspNetCore.Http;
using UAI.ZeroVP.API.Filtering;

namespace UAI.ZeroVP.Tests;

public class UserIdFilterTests
{
    private static HttpRequest RequestWithQuery(string queryString)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(queryString);

        return context.Request;
    }

    [Fact]
    public void FromQuery_KeyAbsent_ReturnsNull() =>
        Assert.Null(UserIdFilter.FromQuery(null, RequestWithQuery(string.Empty)));

    [Fact]
    public void FromQuery_NoRequest_ReturnsNull() =>
        Assert.Null(UserIdFilter.FromQuery(null, null));

    [Fact]
    public void FromQuery_KeyPresentButEmpty_ReturnsEmptyString() =>
        Assert.Equal(string.Empty, UserIdFilter.FromQuery(null, RequestWithQuery("?userId=")));

    [Theory]
    [InlineData(" ", "")]
    [InlineData("anna", "anna")]
    [InlineData("  anna  ", "anna")]
    public void FromQuery_Value_IsTrimmed(string value, string expected) =>
        Assert.Equal(expected, UserIdFilter.FromQuery(value, RequestWithQuery("?userId=" + Uri.EscapeDataString(value))));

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
