using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using UAI.ZeroVP.API.ModelBinding;

namespace UAI.ZeroVP.Tests;

public sealed class UserIdQueryModelBinderTests
{
    [Fact]
    public async Task BindModelAsync_OmittedValue_SucceedsWithNull()
    {
        var bindingContext = CreateBindingContext(null);

        await new UserIdQueryModelBinder().BindModelAsync(bindingContext);

        Assert.True(bindingContext.Result.IsModelSet);
        Assert.Null(bindingContext.Result.Model);
    }

    [Fact]
    public async Task BindModelAsync_EmptyValue_SucceedsWithEmptyString()
    {
        var bindingContext = CreateBindingContext(string.Empty);

        await new UserIdQueryModelBinder().BindModelAsync(bindingContext);

        Assert.True(bindingContext.Result.IsModelSet);
        Assert.Equal(string.Empty, bindingContext.Result.Model);
    }

    [Theory]
    [InlineData("  anna  ", "anna")]
    [InlineData("   ", "")]
    public async Task BindModelAsync_PresentValue_IsTrimmed(string value, string expected)
    {
        var bindingContext = CreateBindingContext(value);

        await new UserIdQueryModelBinder().BindModelAsync(bindingContext);

        Assert.True(bindingContext.Result.IsModelSet);
        Assert.Equal(expected, bindingContext.Result.Model);
    }

    private static ModelBindingContext CreateBindingContext(string? value)
    {
        var values = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        if (value is not null)
        {
            values.Add("userId", new StringValues(value));
        }

        var httpContext = new DefaultHttpContext();
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor(), new ModelStateDictionary());
        var valueProvider = new QueryStringValueProvider(
            BindingSource.Query,
            new QueryCollection(values),
            CultureInfo.InvariantCulture);

        return DefaultModelBindingContext.CreateBindingContext(
            actionContext,
            valueProvider,
            new EmptyModelMetadataProvider().GetMetadataForType(typeof(string)),
            bindingInfo: null,
            modelName: "userId");
    }
}
