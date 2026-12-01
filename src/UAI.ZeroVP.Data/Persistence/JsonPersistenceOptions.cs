namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Configuration options for the JSON file persistence layer.
/// </summary>
public sealed class JsonPersistenceOptions
{
    /// <summary>Configuration section name in application settings.</summary>
    public const string SectionName = "JsonPersistence";

    /// <summary>Whether saving to disk and loading from disk is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Path to the JSON file where tasks are saved and loaded.</summary>
    public string FilePath { get; set; } = "data/todos.json";

    /// <summary>
    /// Shared mode: the file is the single source of truth for multiple concurrent instances (processes).
    /// Each operation locks the file, reads it, applies the change, and atomically replaces it so changes
    /// from one instance are immediately visible to all others. Default <c>false</c> = snapshot behavior
    /// (load on startup, save on shutdown). Enabled via <c>JsonPersistence__Shared=true</c>; all instances
    /// must point to the same <see cref="FilePath"/>.
    /// </summary>
    public bool Shared { get; set; }

    /// <summary>Maximum time (ms) in shared mode to wait for a file lock held by another instance.</summary>
    public int LockTimeoutMilliseconds { get; set; } = 10_000;
}
