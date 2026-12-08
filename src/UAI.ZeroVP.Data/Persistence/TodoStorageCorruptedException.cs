namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Thrown when the task storage file exists but its content cannot be used: invalid JSON, a JSON
/// <c>null</c> instead of an array, or a task that breaks an invariant (missing required field,
/// empty identifier or title, version lower than 1, duplicate identifier).
/// The file is never modified in this case, so it can be inspected and repaired by hand.
/// At startup the exception stops the application; in shared mode at runtime the API answers
/// <c>503 Service Unavailable</c>.
/// </summary>
public sealed class TodoStorageCorruptedException : Exception
{
    /// <summary>Creates the exception for the given file and reason.</summary>
    /// <param name="filePath">Path of the corrupted file.</param>
    /// <param name="reason">Human-readable description of what is wrong with the content.</param>
    /// <param name="innerException">The parser error, if there is one.</param>
    public TodoStorageCorruptedException(string filePath, string reason, Exception? innerException = null)
        : base(
            $"Task storage file '{filePath}' is corrupted: {reason} The file was left unchanged; repair or remove it and start the application again.",
            innerException)
    {
        FilePath = filePath;
        Reason = reason;
    }

    /// <summary>Path of the corrupted file.</summary>
    public string FilePath { get; }

    /// <summary>Description of what is wrong with the content.</summary>
    public string Reason { get; }
}
