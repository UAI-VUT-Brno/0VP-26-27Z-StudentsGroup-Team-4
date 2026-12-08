using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using UAI.ZeroVP.Data.Logging;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.ErrorHandling;

/// <summary>
/// Turns <see cref="TodoStorageCorruptedException"/> thrown by a controller into
/// <c>503 Service Unavailable</c>. It can happen only in shared mode, where the file is read on every
/// request and another process may have damaged it; the snapshot mode refuses to start instead.
/// The response does not reveal the file path; the log entry has all details.
/// </summary>
public sealed class TodoStorageExceptionFilter : IExceptionFilter
{
    private readonly ProblemDetailsFactory _problemDetailsFactory;
    private readonly ILogger<TodoStorageExceptionFilter> _logger;

    /// <summary>Creates the filter with dependencies from the DI container.</summary>
    public TodoStorageExceptionFilter(ProblemDetailsFactory problemDetailsFactory, ILogger<TodoStorageExceptionFilter> logger)
    {
        _problemDetailsFactory = problemDetailsFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not TodoStorageCorruptedException exception)
        {
            return;
        }

        _logger.LogError(PersistenceLogEvents.StorageCorrupted, exception, "{Message}", exception.Message);

        var problem = _problemDetailsFactory.CreateProblemDetails(
            context.HttpContext,
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Task storage is corrupted",
            detail: "The task storage file is corrupted, so tasks cannot be read or changed until an administrator repairs or removes it. See the application log for details.");

        context.Result = new ObjectResult(problem) { StatusCode = StatusCodes.Status503ServiceUnavailable };
        context.ExceptionHandled = true;
    }
}
