using System.ComponentModel.DataAnnotations;

namespace UAI.ZeroVP.Data.Persistence;

/// <summary>
/// Configuration options for the JSON file persistence layer.
/// </summary>
public sealed class JsonPersistenceOptions : IValidatableObject
{
    /// <summary>Configuration section name in application settings.</summary>
    public const string SectionName = "JsonPersistence";

    /// <summary>Whether saving to disk and loading from disk is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Path to the JSON file where tasks are saved and loaded. The data layer resolves a relative path
    /// against the current working directory; the API resolves it against the content root first
    /// (in <c>Program.cs</c>), so every consumer of these options sees the same absolute path.
    /// </summary>
    public string FilePath { get; set; } = "data/todos.json";

    /// <summary>
    /// Shared mode: the file is the single source of truth for multiple concurrent instances (processes).
    /// Each operation locks the file, reads it, applies the change, and atomically replaces it so changes
    /// from one instance are immediately visible to all others. Default <c>false</c> = snapshot behavior
    /// (load on startup, save on shutdown). Enabled via <c>JsonPersistence__Shared=true</c>; all instances
    /// must point to the same <see cref="FilePath"/>.
    /// </summary>
    public bool Shared { get; set; }

    /// <summary>
    /// Maximum time (ms) in shared mode to wait for a file lock held by another instance. Must be greater
    /// than zero when <see cref="Shared"/> is on; the snapshot mode never takes the lock and ignores it.
    /// </summary>
    public int LockTimeoutMilliseconds { get; set; } = 10_000;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Enabled && string.IsNullOrWhiteSpace(FilePath))
        {
            yield return new ValidationResult(
                "A persistence file path is required when JSON persistence is enabled.",
                [nameof(FilePath)]);
        }

        if (Enabled && Shared && LockTimeoutMilliseconds < 1)
        {
            yield return new ValidationResult(
                "Lock timeout must be greater than zero.",
                [nameof(LockTimeoutMilliseconds)]);
        }
    }
}
