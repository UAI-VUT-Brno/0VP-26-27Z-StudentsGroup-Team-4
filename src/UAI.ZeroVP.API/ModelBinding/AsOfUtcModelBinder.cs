using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace UAI.ZeroVP.API.ModelBinding;

/// <summary>Binds an optional ISO 8601 timestamp that must include an explicit offset (<c>Z</c> or <c>±HH:MM</c>).</summary>
public sealed class AsOfUtcModelBinder : IModelBinder
{
    private const string InvalidValueMessage =
        "The 'asOfUtc' value must be a valid ISO 8601 date and time with an explicit offset ('Z' or '+/-HH:MM'), e.g. '2026-11-18T10:00:00Z'.";

    private static readonly string[] DateTimeFormats = CreateDateTimeFormats();

    /// <summary>Binds the query value or records a model-state error for an invalid value.</summary>
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var valueResult = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (valueResult == ValueProviderResult.None)
        {
            bindingContext.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, valueResult);
        var value = valueResult.FirstValue;
        if (!string.IsNullOrEmpty(value) &&
            TryParseExplicitOffset(value, out var parsedValue))
        {
            bindingContext.Result = ModelBindingResult.Success(parsedValue.ToUniversalTime());
            return Task.CompletedTask;
        }

        bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, InvalidValueMessage);
        bindingContext.Result = ModelBindingResult.Failed();
        return Task.CompletedTask;
    }

    private static bool TryParseExplicitOffset(string value, out DateTimeOffset result)
    {
        var normalizedValue = TrimExcessFractionalSeconds(NormalizeExplicitOffset(value));
        return DateTimeOffset.TryParseExact(
            normalizedValue,
            DateTimeFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out result);
    }

    private static string NormalizeExplicitOffset(string value)
    {
        if (value[^1] is 'Z' or 'z')
        {
            return string.Concat(value.AsSpan(0, value.Length - 1), "+00:00");
        }

        if (value.Length >= 5 &&
            value[^5] is '+' or '-' &&
            char.IsAsciiDigit(value[^4]) &&
            char.IsAsciiDigit(value[^3]) &&
            char.IsAsciiDigit(value[^2]) &&
            char.IsAsciiDigit(value[^1]))
        {
            return string.Concat(value.AsSpan(0, value.Length - 2), ":", value.AsSpan(value.Length - 2));
        }

        return value;
    }

    private static string TrimExcessFractionalSeconds(string value)
    {
        if (value.Length < 8)
        {
            return value;
        }

        var offsetIndex = value.Length - 6;
        if (value[offsetIndex] is not ('+' or '-') || value[offsetIndex + 3] != ':')
        {
            return value;
        }

        var dotIndex = value.LastIndexOf('.', offsetIndex - 1);
        if (dotIndex < 0)
        {
            return value;
        }

        var fractionalLength = offsetIndex - dotIndex - 1;
        if (fractionalLength is not (8 or 9))
        {
            return value;
        }

        for (var i = dotIndex + 1; i < offsetIndex; i++)
        {
            if (!char.IsAsciiDigit(value[i]))
            {
                return value;
            }
        }

        return string.Concat(value.AsSpan(0, dotIndex + 8), value.AsSpan(offsetIndex));
    }

    private static string[] CreateDateTimeFormats()
    {
        var dateTimeParts = new[]
        {
            "yyyy-MM-dd'T'HH:mm",
            "yyyy-MM-dd'T'HH:mm:ss",
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"
        };
        var offsetParts = new[] { "zzz" };
        return dateTimeParts
            .SelectMany(dateTimePart => offsetParts.Select(offsetPart => dateTimePart + offsetPart))
            .ToArray();
    }
}
