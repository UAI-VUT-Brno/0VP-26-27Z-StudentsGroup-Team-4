namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// Catalog of event identifiers written by the application to the log.
/// <para>
/// Numeric ranges: 1xxx = application lifecycle and logging infrastructure, 2xxx = HTTP requests,
/// 3xxx = task operations, 4xxx = task persistence (defined in the data layer,
/// <see cref="UAI.ZeroVP.Data.Logging.PersistenceLogEvents"/>). Numbers are part of the documentation
/// (docs/logging.md), so do not change existing ones - add new events with a new ID.
/// </para>
/// </summary>
public static class LogEvents
{
    // --- 1xxx: application lifecycle and logging infrastructure --------------

    /// <summary>The application has been built and is starting.</summary>
    public static readonly EventId ApplicationStarting = new(1000, nameof(ApplicationStarting));

    /// <summary>The server is listening and accepting requests.</summary>
    public static readonly EventId ApplicationStarted = new(1001, nameof(ApplicationStarted));

    /// <summary>Shutdown was requested (Ctrl+C, SIGTERM, docker stop) - the application is stopping.</summary>
    public static readonly EventId ApplicationStopping = new(1002, nameof(ApplicationStopping));

    /// <summary>The application stopped gracefully.</summary>
    public static readonly EventId ApplicationStopped = new(1003, nameof(ApplicationStopped));

    /// <summary>Application startup or execution terminated with an unhandled error.</summary>
    public static readonly EventId ApplicationFailed = new(1004, nameof(ApplicationFailed));

    /// <summary>The file-log queue was full and entries were dropped (includes dropped count).</summary>
    public static readonly EventId LogEntriesDropped = new(1005, nameof(LogEntriesDropped));

    // --- 2xxx: HTTP requests -----------------------------------------------

    /// <summary>Request was processed and a response was sent (success or error status code).</summary>
    public static readonly EventId RequestCompleted = new(2000, nameof(RequestCompleted));

    /// <summary>Request processing failed with an unhandled exception (HTTP 500).</summary>
    public static readonly EventId RequestFailed = new(2001, nameof(RequestFailed));

    /// <summary>Client aborted the request before processing completed.</summary>
    public static readonly EventId RequestAborted = new(2002, nameof(RequestAborted));

    // --- 3xxx: task operations ---------------------------------------------

    /// <summary>A new task was created.</summary>
    public static readonly EventId TodoCreated = new(3000, nameof(TodoCreated));

    /// <summary>A task was deleted.</summary>
    public static readonly EventId TodoDeleted = new(3001, nameof(TodoDeleted));

    /// <summary>A weekly sequence of tasks was created (POST /api/todos/repeat).</summary>
    public static readonly EventId WeeklyTodosCreated = new(3002, nameof(WeeklyTodosCreated));

    /// <summary>Updating or completing a task resulted in a version conflict (409).</summary>
    public static readonly EventId TodoUpdateConflict = new(3003, nameof(TodoUpdateConflict));

    /// <summary>A task was updated (PUT /api/todos/{id}).</summary>
    public static readonly EventId TodoUpdated = new(3004, nameof(TodoUpdated));

    /// <summary>An open task was completed (POST /api/todos/{id}/complete).</summary>
    public static readonly EventId TodoCompleted = new(3005, nameof(TodoCompleted));
}
