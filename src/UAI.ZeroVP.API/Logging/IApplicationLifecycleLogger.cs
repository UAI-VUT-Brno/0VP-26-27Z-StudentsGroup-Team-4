namespace UAI.ZeroVP.API.Logging;

/// <summary>Logs application lifecycle events.</summary>
public interface IApplicationLifecycleLogger
{
    /// <summary>Logs the startup event and subscribes to the remaining lifecycle events.</summary>
    void LogStarting();

    /// <summary>Logs an unexpected startup or execution failure.</summary>
    /// <param name="exception">The exception that caused the application to fail.</param>
    void LogFailed(Exception exception);
}
