namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Thrown in the shared mode when an operation could not get exclusive access to the shared task file
/// within <see cref="JsonPersistenceOptions.LockTimeoutMilliseconds"/>: another instance held the file
/// lock, or earlier requests of this instance were still queued in front of it. The storage is busy, not broken: the
/// same request can succeed when retried, so the REST API answers <c>503 Service Unavailable</c>.
/// Derives from <see cref="TimeoutException"/>, so callers that handle timeouts in general still catch it.
/// </summary>
public sealed class TodoStorageLockTimeoutException : TimeoutException
{
    /// <summary>Creates the exception for the given lock file and timeout.</summary>
    /// <param name="lockPath">Path of the lock file that could not be acquired.</param>
    /// <param name="timeoutMilliseconds">How long the repository waited, in milliseconds.</param>
    /// <param name="innerException">The last sharing violation reported by the file system.</param>
    public TodoStorageLockTimeoutException(string lockPath, int timeoutMilliseconds, Exception? innerException = null)
        : base($"Timed out after {timeoutMilliseconds} ms waiting for exclusive access to '{lockPath}'.", innerException)
    {
        LockPath = lockPath;
        TimeoutMilliseconds = timeoutMilliseconds;
    }

    /// <summary>Path of the lock file that could not be acquired.</summary>
    public string LockPath { get; }

    /// <summary>How long the repository waited, in milliseconds.</summary>
    public int TimeoutMilliseconds { get; }
}
