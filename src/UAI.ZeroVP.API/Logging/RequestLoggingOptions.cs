using System.ComponentModel.DataAnnotations;

namespace UAI.ZeroVP.API.Logging;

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
