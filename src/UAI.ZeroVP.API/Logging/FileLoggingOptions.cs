using System.ComponentModel.DataAnnotations;

namespace UAI.ZeroVP.API.Logging;

/// <summary>
/// File logging configuration. Bound from the <c>FileLogging</c> section;
/// in containers it can be overridden via environment variables, e.g. <c>FileLogging__Directory=/var/log/zerovp</c>.
/// </summary>
public sealed class FileLoggingOptions : IValidatableObject
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "FileLogging";

    /// <summary>Enables or disables writing logs to disk (console logging stays active).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Directory for log files. A relative path is resolved against the application content root
    /// (the API project directory under <c>dotnet run</c>, or <c>/app</c> in the container).
    /// </summary>
    public string Directory { get; set; } = "logs";

    /// <summary>Prefix of the log file name; the resulting name is <c>{prefix}-yyyyMMdd.log</c> (UTC date).</summary>
    public string FileNamePrefix { get; set; } = "zerovp";

    /// <summary>
    /// Includes the instance ID (<c>Instance:Id</c>) in the log file name: <c>{prefix}-{instanceId}-yyyyMMdd.log</c>.
    /// Enable when running multiple instances concurrently so each writes to its own file.
    /// Default <c>false</c> = original name without instance ID. <c>scripts/run-instances</c> enables this automatically.
    /// </summary>
    public bool IncludeInstanceId { get; set; }

    /// <summary>Number of most recent daily files to keep; older files are deleted. 0 = keep all files.</summary>
    [Range(0, int.MaxValue, ErrorMessage = "Retained file count must be zero or greater.")]
    public int RetainedFileCount { get; set; } = 14;

    /// <summary>
    /// Maximum number of log entries waiting to be written to disk. When full
    /// (unresponsive disk), newest entries are dropped so the application does not block requests.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "Queue capacity must be greater than zero.")]
    public int QueueCapacity { get; set; } = 10_000;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enabled)
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(Directory))
        {
            yield return new ValidationResult(
                "A log directory is required when file logging is enabled.",
                [nameof(Directory)]);
        }

        if (string.IsNullOrWhiteSpace(FileNamePrefix))
        {
            yield return new ValidationResult(
                "A log file name prefix is required when file logging is enabled.",
                [nameof(FileNamePrefix)]);
        }
    }
}

/// <summary>HTTP request logging options (section <c>RequestLogging</c>).</summary>
public sealed class RequestLoggingOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "RequestLogging";

    /// <summary>
    /// Path prefixes excluded from request logging (matched by leading path segments).
    /// The default in <c>appsettings.json</c> skips <c>/health</c>, which the health check in
    /// <c>docker-compose.yml</c> calls every few seconds and would otherwise flood the log.
    /// </summary>
    [Required(ErrorMessage = "Excluded paths must not be null.")]
    public List<string> ExcludedPaths { get; set; } = [];
}
