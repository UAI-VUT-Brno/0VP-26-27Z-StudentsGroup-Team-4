using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using UAI.ZeroVP.API.ModelBinding;

namespace UAI.ZeroVP.Tests;

public sealed class AsOfUtcModelBinderTests
{
    [Fact]
    public async Task BindModelAsync_OmittedValue_SucceedsWithNull()
    {
        var bindingContext = CreateBindingContext(null);

        await new AsOfUtcModelBinder().BindModelAsync(bindingContext);

        Assert.True(bindingContext.Result.IsModelSet);
        Assert.Null(bindingContext.Result.Model);
        Assert.Empty(bindingContext.ModelState);
    }

    [Theory]
    [InlineData("2026-11-18T10:00:00Z")]
    [InlineData("2026-11-18T10:00:00z")]
    [InlineData("2026-11-18T10:00:00+00:00")]
    [InlineData("2026-11-18T12:00:00+02:00")]
    [InlineData("2026-11-18T12:00:00+0200")]
    [InlineData("2026-11-18T12:00+02:00")]
    public async Task BindModelAsync_ValidExplicitOffset_SucceedsWithUtcValue(string value)
    {
        var bindingContext = CreateBindingContext(value);

        await new AsOfUtcModelBinder().BindModelAsync(bindingContext);

        Assert.True(bindingContext.Result.IsModelSet);
        Assert.Equal(
            new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero),
            Assert.IsType<DateTimeOffset>(bindingContext.Result.Model));
        Assert.Empty(bindingContext.ModelState["asOfUtc"]!.Errors);
    }

    [Theory]
    [InlineData("2026-11-18T10:00:00.12345678Z")]
    [InlineData("2026-11-18T10:00:00.123456789Z")]
    [InlineData("2026-11-18T10:00:00.123456789z")]
    [InlineData("2026-11-18T12:00:00.123456789+02:00")]
    [InlineData("2026-11-18T12:00:00.123456789+0200")]
    public async Task BindModelAsync_EightOrNineFractionalDigits_TruncatesToSevenDigitsAndNormalizesToUtc(string value)
    {
        var bindingContext = CreateBindingContext(value);

        await new AsOfUtcModelBinder().BindModelAsync(bindingContext);

        Assert.True(bindingContext.Result.IsModelSet);
        Assert.Equal(
            new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero).AddTicks(1_234_567),
            Assert.IsType<DateTimeOffset>(bindingContext.Result.Model));
        Assert.Empty(bindingContext.ModelState["asOfUtc"]!.Errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-11-18T10:00:00")]
    [InlineData("2026-11-18T10:00:00Z\n")]
    [InlineData("2026-11-18T10:00:00Z ")]
    [InlineData(" 2026-11-18T10:00:00Z")]
    [InlineData("2026-11-18T10:00:00+25:00")]
    [InlineData("2026-11-18T10:00:00 02:00")]
    [InlineData("2026-11-18T10:00:00.1234567890Z")]
    public async Task BindModelAsync_InvalidValue_FailsAndAddsModelError(string value)
    {
        var bindingContext = CreateBindingContext(value);

        await new AsOfUtcModelBinder().BindModelAsync(bindingContext);

        Assert.False(bindingContext.Result.IsModelSet);
        Assert.False(bindingContext.ModelState.IsValid);
        Assert.Contains("asOfUtc", bindingContext.ModelState.Keys);
    }

    private static ModelBindingContext CreateBindingContext(string? value)
    {
        var values = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        if (value is not null)
        {
            values.Add("asOfUtc", new StringValues(value));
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
            new EmptyModelMetadataProvider().GetMetadataForType(typeof(DateTimeOffset?)),
            bindingInfo: null,
            modelName: "asOfUtc");
    }
}
