using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace UAI.ZeroVP.API.ModelBinding;

/// <summary>Binds an optional user identifier, preserving an explicitly empty query value.</summary>
public sealed class UserIdQueryModelBinder : IModelBinder
{
    private const string MultipleValuesMessage =
        "The 'userId' filter accepts a single value; it was sent more than once.";

    /// <summary>
    /// Binds a query value as null, empty, or a trimmed user identifier. A parameter sent more than once
    /// (<c>?userId=a&amp;userId=b</c>) is rejected instead of silently using only the first value.
    /// </summary>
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

        if (valueResult.Length > 1)
        {
            bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, MultipleValuesMessage);
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        var value = valueResult.FirstValue;
        bindingContext.Result = ModelBindingResult.Success(
            string.IsNullOrEmpty(value) ? string.Empty : value.Trim());

        return Task.CompletedTask;
    }
}
