using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace UAI.ZeroVP.API.ModelBinding;

/// <summary>Binds an optional user identifier, preserving an explicitly empty query value.</summary>
public sealed class UserIdQueryModelBinder : IModelBinder
{
    /// <summary>Binds a query value as null, empty, or a trimmed user identifier.</summary>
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
        bindingContext.Result = ModelBindingResult.Success(
            string.IsNullOrEmpty(value) ? string.Empty : value.Trim());

        return Task.CompletedTask;
    }
}
