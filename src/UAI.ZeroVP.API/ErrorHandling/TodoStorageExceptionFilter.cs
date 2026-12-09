using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using UAI.ZeroVP.Data.Logging;
using UAI.ZeroVP.Data.Persistence;

namespace UAI.ZeroVP.API.ErrorHandling;

/// <summary>
/// Turns storage failures thrown by a controller into <c>503 Service Unavailable</c>. Both can happen
/// only in shared mode, where the file is read on every request:
/// <list type="bullet">
/// <item><see cref="TodoStorageCorruptedException"/>: another process damaged the file (the snapshot
/// mode refuses to start instead);</item>
/// <item><see cref="TodoStorageLockTimeoutException"/>: the file lock (or the queue of requests in this instance) was busy longer than the
/// lock timeout. The storage is busy, not broken, so the response carries a <c>Retry-After</c> header.</item>
/// </list>
/// The response does not reveal the file path; the log entry has all details.
/// </summary>
public sealed class TodoStorageExceptionFilter : IExceptionFilter
{
    /// <summary>Seconds a client is asked to wait before retrying after a lock timeout.</summary>
    internal const int LockTimeoutRetryAfterSeconds = 1;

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
        switch (context.Exception)
        {
            case TodoStorageCorruptedException corrupted:
                _logger.LogError(PersistenceLogEvents.StorageCorrupted, corrupted, "{Message}", corrupted.Message);
                SetServiceUnavailable(
                    context,
                    title: "Task storage is corrupted",
                    detail: "The task storage file is corrupted, so tasks cannot be read or changed until an administrator repairs or removes it. See the application log for details.");
                break;

            case TodoStorageLockTimeoutException lockTimeout:
                _logger.LogWarning(PersistenceLogEvents.StorageLockTimedOut, lockTimeout, "{Message}", lockTimeout.Message);
                SetServiceUnavailable(
                    context,
                    title: "Task storage is busy",
                    detail: "The task storage is locked by another request or instance for too long. Retry the request later.");
                context.HttpContext.Response.Headers.RetryAfter = LockTimeoutRetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                break;
        }
    }

    private void SetServiceUnavailable(ExceptionContext context, string title, string detail)
    {
        var problem = _problemDetailsFactory.CreateProblemDetails(
            context.HttpContext,
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: title,
            detail: detail);

        context.Result = new ObjectResult(problem) { StatusCode = StatusCodes.Status503ServiceUnavailable };
        context.ExceptionHandled = true;
    }
}
