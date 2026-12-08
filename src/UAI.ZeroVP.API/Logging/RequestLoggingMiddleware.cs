using System.Globalization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Logs every HTTP request except the paths in <see cref="RequestLoggingOptions.ExcludedPaths"/>
/// (by default <c>/health</c>): method, path, status code, elapsed duration,
/// and result (<c>Success</c>, <c>Failure</c>, or <c>Cancelled</c>).
/// <para>
/// This middleware must be registered <b>after</b> <c>UseExceptionHandler()</c> so it observes
/// unhandled exceptions before the handler converts them into a 500 response and logs them
/// along with the error details.
/// </para>
/// <para>
/// Query strings, headers, request bodies, and client IP addresses are intentionally omitted -
/// they may contain personal or sensitive data.
/// </para>
/// </summary>
public sealed class RequestLoggingMiddleware
{
    private const int ClientClosedRequest = 499;

    private readonly RequestDelegate _next;
    private readonly ILogger<RequestLoggingMiddleware> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly PathString[] _excludedPaths;

    /// <summary>Creates the middleware with dependencies from the DI container.</summary>
    public RequestLoggingMiddleware(
        RequestDelegate next,
        ILogger<RequestLoggingMiddleware> logger,
        IOptions<RequestLoggingOptions> options,
        TimeProvider timeProvider)
    {
        _next = next;
        _logger = logger;
        _timeProvider = timeProvider;
        _excludedPaths = options.Value.ExcludedPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => new PathString(path.StartsWith('/') ? path : "/" + path))
            .ToArray();
    }

    /// <summary>Processes an HTTP request and logs its outcome.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        if (IsExcluded(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var startTimestamp = _timeProvider.GetTimestamp();

        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected. Not an application error, so log as a warning.
            Write(context, startTimestamp, ClientClosedRequest, LogLevel.Warning, LogEvents.RequestAborted,
                result: "Cancelled", error: "Client cancelled the request before completion.", exception: null);
            throw;
        }
        catch (Exception exception)
        {
            // UseExceptionHandler higher in the pipeline turns the exception into a 500 response, unless
            // the response has already started: then the client keeps the status it has already received.
            var failedStatusCode = context.Response.HasStarted
                ? context.Response.StatusCode
                : StatusCodes.Status500InternalServerError;
            Write(context, startTimestamp, failedStatusCode, LogLevel.Error, LogEvents.RequestFailed,
                result: "Failure", error: null, exception: exception);
            throw;
        }

        var statusCode = context.Response.StatusCode;
        var level = statusCode >= 500 ? LogLevel.Error
            : statusCode >= 400 ? LogLevel.Warning
            : LogLevel.Information;
        var error = statusCode >= 400
            ? $"HTTP {statusCode} {ReasonPhrases.GetReasonPhrase(statusCode)}"
            : null;

        Write(context, startTimestamp, statusCode, level, LogEvents.RequestCompleted,
            result: error is null ? "Success" : "Failure", error: error, exception: null);
    }

    private bool IsExcluded(PathString path)
    {
        foreach (var excluded in _excludedPaths)
        {
            if (path.StartsWithSegments(excluded))
            {
                return true;
            }
        }

        return false;
    }

    private void Write(
        HttpContext context,
        long startTimestamp,
        int statusCode,
        LogLevel level,
        EventId eventId,
        string result,
        string? error,
        Exception? exception)
    {
        if (!_logger.IsEnabled(level))
        {
            return;
        }

        var durationMs = Math.Round(_timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds, 1);
        var method = context.Request.Method;
        // ASP.NET Core decodes %0D%0A in the path into literal CR LF; without sanitization the
        // path could forge a new line in plain-text logs (CWE-117).
        var path = LogSanitizer.ForLog(context.Request.Path.Value) ?? "/";
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;

        var message = string.Create(CultureInfo.InvariantCulture,
            $"HTTP {method} {path} -> {statusCode} in {durationMs:0.0} ms");

        KeyValuePair<string, object?>[] state =
        [
            new("Result", result),
            new("Error", error),
            new("Method", method),
            new("Path", path),
            new("Route", route),
            new("StatusCode", statusCode),
            new("DurationMs", durationMs),
            new("TraceId", context.TraceIdentifier)
        ];

        _logger.Log(level, eventId, state, exception, (_, _) => message);
    }
}
